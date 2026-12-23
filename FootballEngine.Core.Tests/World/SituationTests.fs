namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Agents
open FootballEngine.World.Phases
open FootballEngine.World.Pulse

module SituationTests =

    let private pulse = WorldPulseConfig.defaults
    let private engine = WorldEngineConfig.defaults
    let private config = engine.Situations
    let private day0 = WorldGenerationTests.startDate.Date
    let private weekStart = [ WeekStarts ]

    let private baseWorld () =
        WorldGenerationTests.generate 0x5170UL []

    let private withPlayer (pid: PlayerId) (update: Player -> Player) (gs: GameState) : GameState =
        GameState.updatePlayer (update gs.Players[pid]) gs

    let private withClub (clubId: ClubId) (update: Club -> Club) (gs: GameState) : GameState =
        { gs with
            Clubs = gs.Clubs |> Map.add clubId (update gs.Clubs[clubId]) }

    let private userSquadContracted (gs: GameState) : Player list =
        GameState.getUserSquad gs |> List.filter (fun p -> (Player.contractOf p).IsSome)

    /// Only the detector under test may fire: the squad is content, no fixtures are scheduled, no coach is new, and
    /// no prospect is near eighteen. Each test then opens exactly the condition it is about.
    let private isolate (gs: GameState) : GameState =
        let userClub = gs.UserClubId

        { gs with
            Players =
                gs.Players
                |> Map.map (fun _ p ->
                    { p with
                        Mood = { p.Mood with Morale = 80 }
                        Birthday =
                            match p.Affiliation with
                            | YouthProspect club when club = userClub -> DateTime(1990, 1, 1)
                            | _ -> p.Birthday })
            Competitions = gs.Competitions |> Map.map (fun _ c -> { c with Fixtures = Map.empty })
            Clubs = gs.Clubs |> Map.map (fun _ c -> { c with ManagerSince = None }) }

    let private kindsOf (gs: GameState) = gs.Situations |> List.map _.Kind

    let private raise (gs: GameState) : GameState =
        Situations.apply engine pulse weekStart [] day0 gs |> fst

    /// The user's best player, made a regular who has grown past the wage he signed for, or not, as the test needs.
    let private grownPlayer (riseBy: int) (salaryShare: float) (gs: GameState) : PlayerId * GameState =
        let target =
            userSquadContracted gs |> List.sortByDescending _.CurrentSkill |> List.head

        let skill = 190

        let salary =
            Money.ofDecimal (decimal (Money.toFloat (Player.playerSalary skill) * salaryShare))

        let gs =
            gs
            |> withPlayer target.Id (fun p ->
                { p with
                    CurrentSkill = skill
                    PotentialSkill = 200
                    Affiliation =
                        match p.Affiliation with
                        | Contracted(club, contract) -> Contracted(club, { contract with Salary = salary })
                        | other -> other
                    History =
                        p.History
                        |> List.map (fun s ->
                            if s.Until.IsNone then
                                { s with SkillAtJoin = skill - riseBy }
                            else
                                s) })

        target.Id, gs

    let private withFixture (fixtureId: MatchId) (home: ClubId) (away: ClubId) (date: DateTime) (gs: GameState) =
        let league =
            gs.Competitions.Values
            |> Seq.find (fun c ->
                match c.Type with
                | NationalLeague _ -> List.contains home c.ClubIds
                | _ -> false)

        let fixture =
            { Id = fixtureId
              CompetitionId = league.Id
              Round = None
              HomeClubId = home
              AwayClubId = away
              ScheduledDate = date
              Played = false
              HomeScore = None
              AwayScore = None
              Events = []
              Review = None
              Plans = None }

        { gs with
            Competitions =
                gs.Competitions
                |> Map.add
                    league.Id
                    { league with
                        Fixtures = league.Fixtures |> Map.add fixtureId fixture } }

    let private opponentOf (gs: GameState) : ClubId =
        let league =
            gs.Competitions.Values
            |> Seq.find (fun c ->
                match c.Type with
                | NationalLeague _ -> List.contains gs.UserClubId c.ClubIds
                | _ -> false)

        league.ClubIds |> List.find (fun id -> id <> gs.UserClubId)

    let private findKind (predicate: SituationKind -> bool) (gs: GameState) : Situation option =
        gs.Situations |> List.tryFind (fun s -> predicate s.Kind)

    let private isWage (pid: PlayerId) (kind: SituationKind) =
        match kind with
        | SituationKind.WageDemand p -> p = pid
        | _ -> false

    let private isLeave (pid: PlayerId) (kind: SituationKind) =
        match kind with
        | SituationKind.FamilyLeave p -> p = pid
        | _ -> false

    let private answer (situationId: SituationId) (choice: SituationChoice) (gs: GameState) : GameState =
        match Situations.answer engine pulse situationId choice gs with
        | Ok next -> next
        | Error reason -> failtest $"the answer was refused: {reason}"

    let tests =
        testList
            "Situations"
            [ testCase "a regular who outgrew his wage is offered a raise, and a near miss is not"
              <| fun _ ->
                  let gs = isolate (baseWorld ())
                  let pid, grown = grownPlayer 10 0.5 gs

                  Expect.isTrue
                      (kindsOf (raise grown) |> List.exists (isWage pid))
                      "ten points of growth at half the market wage"

                  let pid, smallRise = grownPlayer 7 0.5 gs
                  Expect.isFalse (kindsOf (raise smallRise) |> List.exists (isWage pid)) "seven points is not enough"

                  let pid, fairWage = grownPlayer 10 0.9 gs
                  Expect.isFalse (kindsOf (raise fairWage) |> List.exists (isWage pid)) "a wage near the market is fair"

              testCase "only a regular out of the side asks for minutes, and not again until the matter has rested"
              <| fun _ ->
                  let gs = isolate (baseWorld ())
                  let ranked = userSquadContracted gs |> List.sortByDescending _.CurrentSkill
                  let star, reserve = ranked.Head.Id, (List.last ranked).Id

                  let benched pid state =
                      state
                      |> withPlayer pid (fun p ->
                          { p with
                              Mood = { p.Mood with BenchWeeks = 3 } })

                  let asks pid (kinds: SituationKind list) =
                      kinds |> List.contains (SituationKind.PlayingTimeDemand pid)

                  Expect.isFalse
                      (asks reserve (kindsOf (raise (benched reserve gs))))
                      "the squad's last man is not a regular"

                  let first = raise (benched star gs)
                  Expect.isTrue (asks star (kindsOf first)) "a benched star asks for minutes"

                  let answered =
                      { first with
                          Situations =
                              first.Situations
                              |> List.map (fun s ->
                                  { s with
                                      Resolved = Some s.Default
                                      ResolvedOn = Some day0 }) }

                  let on (days: float) =
                      Situations.apply engine pulse weekStart [] (day0.AddDays days) answered
                      |> fst
                      |> fun state -> state.Situations |> List.filter SituationRules.isOpen |> List.map _.Kind

                  Expect.isFalse (asks star (on 14.0)) "two weeks later he does not ask again"
                  Expect.isTrue (asks star (on (float config.KindRestDays + 1.0))) "after the pause he may ask again"

              testCase "a player whose morale has fallen asks for leave, unless he is not low enough"
              <| fun _ ->
                  let gs = isolate (baseWorld ())
                  let pid = (userSquadContracted gs).Head.Id

                  let low =
                      gs
                      |> withPlayer pid (fun p ->
                          { p with
                              Mood = { p.Mood with Morale = 30 } })

                  Expect.isTrue (kindsOf (raise low) |> List.exists (isLeave pid)) "morale 30 asks"

                  let near =
                      gs
                      |> withPlayer pid (fun p ->
                          { p with
                              Mood = { p.Mood with Morale = 45 } })

                  Expect.isFalse (kindsOf (raise near) |> List.exists (isLeave pid)) "morale 45 does not"

                  // A league game is not a knockout tie, so it must not hold the leave back.
                  let leagueWeek =
                      gs
                      |> withFixture (MatchId 990_001) gs.UserClubId (opponentOf gs) (day0.AddDays 3.0)
                      |> withPlayer pid (fun p ->
                          { p with
                              Mood = { p.Mood with Morale = 30 } })

                  Expect.isTrue
                      (kindsOf (raise leagueWeek) |> List.exists (isLeave pid))
                      "a league game does not block leave"

              testCase "a journalist offers a tip about a coach who has just arrived, once a season"
              <| fun _ ->
                  let gs = isolate (baseWorld ())
                  let rival = opponentOf gs

                  let fresh =
                      gs
                      |> withFixture (MatchId 990_002) gs.UserClubId rival (day0.AddDays 5.0)
                      |> withClub rival (fun c ->
                          { c with
                              ManagerSince = Some(day0.AddDays -10.0) })

                  let tip =
                      raise fresh
                      |> findKind (function
                          | SituationKind.JournalistTip _ -> true
                          | _ -> false)

                  Expect.isSome tip "a coach ten days in charge is news"

                  let stale =
                      gs
                      |> withFixture (MatchId 990_002) gs.UserClubId rival (day0.AddDays 5.0)
                      |> withClub rival (fun c ->
                          { c with
                              ManagerSince = Some(day0.AddDays -60.0) })

                  Expect.isNone
                      (findKind
                          (function
                          | SituationKind.JournalistTip _ -> true
                          | _ -> false)
                          (raise stale))
                      "a coach sixty days in is not"

                  // A tip from earlier this season, long enough ago that the week's cap does not hide the answer.
                  let earlier =
                      { tip.Value with
                          Id = SituationId 999
                          Created = day0.AddDays -100.0
                          Resolved = Some SituationChoice.DeclineTip }

                  let already =
                      { fresh with
                          Situations = earlier :: fresh.Situations }

                  let raisedNow =
                      raise already
                      |> fun g -> g.Situations |> List.filter (fun s -> s.Id <> SituationId 999)

                  Expect.isTrue
                      (raisedNow
                       |> List.forall (fun s ->
                           match s.Kind with
                           | SituationKind.JournalistTip _ -> false
                           | _ -> true))
                      "one tip a season"

              testCase "a confident board offers money at the winter window, and a shaky one does not"
              <| fun _ ->
                  let gs = isolate (baseWorld ())

                  let confident =
                      gs |> withClub gs.UserClubId (fun c -> { c with BoardConfidence = 75 })

                  let winter = [ WindowOpens WindowKind.Winter ]
                  let offered = Situations.apply engine pulse winter [] day0 confident |> fst

                  Expect.isTrue
                      (kindsOf offered
                       |> List.exists (function
                           | SituationKind.BoardOffer _ -> true
                           | _ -> false))
                      "confidence 75 at the window"

                  let shaky = gs |> withClub gs.UserClubId (fun c -> { c with BoardConfidence = 60 })
                  let refused = Situations.apply engine pulse winter [] day0 shaky |> fst

                  Expect.isFalse
                      (kindsOf refused
                       |> List.exists (function
                           | SituationKind.BoardOffer _ -> true
                           | _ -> false))
                      "confidence 60 gets nothing"

                  let noWindow = Situations.apply engine pulse weekStart [] day0 confident |> fst

                  Expect.isFalse
                      (kindsOf noWindow
                       |> List.exists (function
                           | SituationKind.BoardOffer _ -> true
                           | _ -> false))
                      "no window, no offer"

              testCase
                  "a prospect turning eighteen this week needs a decision, and one turning eighteen next month does not"
              <| fun _ ->
                  let gs = isolate (baseWorld ())

                  let prospectId =
                      gs.Players.Values
                      |> Seq.find (fun p -> Player.clubOf p <> Some gs.UserClubId)
                      |> _.Id

                  let asProspect (birthday: DateTime) (g: GameState) =
                      g
                      |> withPlayer prospectId (fun p ->
                          { p with
                              Affiliation = YouthProspect gs.UserClubId
                              Birthday = birthday
                              PotentialSkill = 200 })

                  let due = gs |> asProspect (day0.AddYears(-18).AddDays(3.0))

                  Expect.isTrue
                      (kindsOf (raise due)
                       |> List.exists (function
                           | SituationKind.YouthPlea p -> p = prospectId
                           | _ -> false))
                      "turns eighteen in three days"

                  let later = gs |> asProspect (day0.AddYears(-18).AddDays(30.0))

                  Expect.isFalse
                      (kindsOf (raise later)
                       |> List.exists (function
                           | SituationKind.YouthPlea _ -> true
                           | _ -> false))
                      "turns eighteen in a month"

                  let isPlea = (=) (SituationKind.YouthPlea prospectId)
                  let older = gs |> asProspect (day0.AddYears(-19)) |> raise
                  Expect.isTrue (kindsOf older |> List.exists isPlea) "a year late he still needs an answer"

                  let again (season: int) =
                      let kept =
                          { older with
                              Season = season
                              Situations =
                                  older.Situations
                                  |> List.map (fun s ->
                                      { s with
                                          Resolved = Some SituationChoice.KeepInAcademy
                                          ResolvedOn = Some day0 }) }

                      Situations.apply engine pulse weekStart [] (day0.AddDays(float config.KindRestDays)) kept
                      |> fst
                      |> fun state -> state.Situations |> List.filter SituationRules.isOpen |> List.map _.Kind

                  Expect.isFalse (again older.Season |> List.exists isPlea) "one more year is one more year"
                  Expect.isTrue (again (older.Season + 1) |> List.exists isPlea) "and then he asks again"

              testCase "at most one situation is raised in a week, and the same seed raises the same one"
              <| fun _ ->
                  let gs = isolate (baseWorld ())
                  let squad = userSquadContracted gs |> List.map _.Id |> List.truncate 2

                  let tired =
                      squad
                      |> List.fold
                          (fun acc pid ->
                              acc
                              |> withPlayer pid (fun p ->
                                  { p with
                                      Mood = { p.Mood with Morale = 20 } }))
                          gs

                  let first = Situations.apply engine pulse weekStart [] day0 tired |> fst
                  Expect.equal first.Situations.Length 1 "one situation on the day"

                  let sameWeek =
                      Situations.apply engine pulse weekStart [] (day0.AddDays 1.0) first |> fst

                  Expect.equal sameWeek.Situations.Length 1 "the week's cap holds"

                  let again = Situations.apply engine pulse weekStart [] day0 tired |> fst
                  Expect.equal (kindsOf again) (kindsOf first) "deterministic for a seed"

              testCase "answering applies the consequence once, and a second answer is ignored"
              <| fun _ ->
                  let gs = isolate (baseWorld ())
                  let pid, grown = grownPlayer 10 0.5 gs
                  let raised = raise grown
                  let sit = raised.Situations |> List.find (fun s -> isWage pid s.Kind)

                  let once = answer sit.Id SituationChoice.RaiseSalary raised
                  let salaryAfter = (Player.contractOf once.Players[pid]).Value.Salary
                  Expect.equal salaryAfter (Player.playerSalary 190) "the wage is raised to the market"

                  let twice =
                      Situations.answer engine pulse sit.Id SituationChoice.RefuseDemand once
                      |> Result.defaultValue once

                  let answered = twice.Situations |> List.find (fun s -> s.Id = sit.Id)
                  Expect.equal answered.Resolved (Some SituationChoice.RaiseSalary) "the first answer stands"
                  Expect.equal twice.Players[pid].Mood.Morale once.Players[pid].Mood.Morale "no second consequence"

                  let answersMessage = twice.Inbox |> List.find (fun m -> m.Id = sit.MessageId)
                  Expect.equal answersMessage.ActionTaken (Some true) "the message is marked acted on"

              testCase "an answer the situation does not offer changes nothing"
              <| fun _ ->
                  let gs = isolate (baseWorld ())
                  let pid, grown = grownPlayer 10 0.5 gs
                  let raised = raise grown
                  let sit = raised.Situations |> List.find (fun s -> isWage pid s.Kind)

                  let refused =
                      Situations.answer engine pulse sit.Id SituationChoice.KeepObjective raised
                      |> Result.defaultValue raised

                  Expect.equal refused raised "a board answer to a wage demand is ignored"

              testCase "an accepted tip makes that opponent's preview certain for that match only"
              <| fun _ ->
                  let gs = isolate (baseWorld ())
                  let rival = opponentOf gs
                  let fixtureDate = day0.AddDays 5.0

                  let fresh =
                      gs
                      |> withFixture (MatchId 990_003) gs.UserClubId rival fixtureDate
                      |> withClub rival (fun c ->
                          { c with
                              ManagerSince = Some(day0.AddDays -10.0) })

                  let raised = raise fresh

                  let tip =
                      raised.Situations
                      |> List.find (fun s ->
                          match s.Kind with
                          | SituationKind.JournalistTip _ -> true
                          | _ -> false)

                  let accepted = answer tip.Id SituationChoice.AcceptTip raised
                  Expect.isTrue (Situations.tipCovers accepted rival fixtureDate) "the tipped match is certain"

                  Expect.isFalse
                      (Situations.tipCovers accepted rival (fixtureDate.AddDays 7.0))
                      "the next meeting is not"

                  let declined = answer tip.Id SituationChoice.DeclineTip raised
                  Expect.isFalse (Situations.tipCovers declined rival fixtureDate) "a declined tip covers nothing"

              testCase "an unanswered situation takes its default on the day it expires"
              <| fun _ ->
                  let gs = isolate (baseWorld ())
                  let pid, grown = grownPlayer 10 0.5 gs
                  let raised = raise grown
                  let sit = raised.Situations |> List.find (fun s -> isWage pid s.Kind)

                  let lapsed =
                      Situations.apply engine pulse [] [] (sit.Expires.AddDays 1.0) raised |> fst

                  let closed = lapsed.Situations |> List.find (fun s -> s.Id = sit.Id)
                  Expect.equal closed.Resolved (Some sit.Default) "the default applies"

                  Expect.equal
                      (lapsed.Inbox |> List.find (fun m -> m.Id = sit.MessageId)).ActionTaken
                      (Some true)
                      "the message closes"

              testCase "a promise is kept only if the contract was not renewed by next summer"
              <| fun _ ->
                  let gs = isolate (baseWorld ())
                  let pid, grown = grownPlayer 10 0.5 gs
                  let raised = raise grown
                  let sit = raised.Situations |> List.find (fun s -> isWage pid s.Kind)

                  let promised = answer sit.Id SituationChoice.PromiseNextSummer raised

                  let due = DateTime(gs.Season + 1, 7, 1)

                  let broken = Situations.apply engine pulse [] [] due promised |> fst

                  Expect.equal
                      broken.Players[pid].Mood.Unrest
                      (Some UnrestReason.ContractStalled)
                      "not renewed, the grievance comes back"

                  let renewed =
                      promised
                      |> withPlayer pid (fun p ->
                          { p with
                              Affiliation =
                                  match p.Affiliation with
                                  | Contracted(club, c) -> Contracted(club, { c with ExpiryYear = c.ExpiryYear + 2 })
                                  | other -> other })

                  let kept = Situations.apply engine pulse [] [] due renewed |> fst
                  Expect.equal kept.Players[pid].Mood.Unrest None "renewed, the promise holds"

              testCase "hidden academies are chosen by the seed, one per country, and stay inside the configured range"
              <| fun _ ->
                  let gs = baseWorld ()
                  let population = WorldEngineConfig.defaults.Population

                  let countries =
                      gs.Clubs.Values
                      |> Seq.filter (fun c -> c.Kind = ClubKind.Professional)
                      |> Seq.map _.Nationality
                      |> Seq.distinct
                      |> Seq.length

                  // The generated world has already hidden its academies; the same seed must hide them again identically.
                  let generatedHidden = gs.Clubs |> Map.filter (fun _ c -> c.AcademyQuality <> 1.0)
                  Expect.equal generatedHidden.Count countries "the generated world hides one academy per country"

                  let clean = gs.Clubs |> Map.map (fun _ c -> { c with AcademyQuality = 1.0 })
                  let hidden = Academy.hide population 0xA1UL clean
                  let again = Academy.hide population 0xA1UL clean
                  let changed = hidden |> Map.filter (fun _ c -> c.AcademyQuality <> 1.0)

                  Expect.equal changed.Count countries "one hidden academy per country"

                  Expect.equal
                      (hidden |> Map.map (fun _ c -> c.AcademyQuality))
                      (again |> Map.map (fun _ c -> c.AcademyQuality))
                      "the same seed hides the same"

                  for club in changed.Values do
                      Expect.isTrue
                          (club.AcademyQuality >= population.AcademyQualityMin
                           && club.AcademyQuality <= population.AcademyQualityMax)
                          "inside the range"

              testCase "a hidden academy produces a better intake than the same club without it, on the same seed"
              <| fun _ ->
                  let gs = baseWorld ()
                  let clubId = gs.UserClubId
                  let population = WorldEngineConfig.defaults.Population

                  let newest (g: GameState) =
                      g.Players.Values
                      |> Seq.filter (fun p -> p.Affiliation = YouthProspect clubId)
                      |> Seq.maxBy _.Id

                  let plain = gs |> withClub clubId (fun c -> { c with AcademyQuality = 1.0 })

                  let academy =
                      gs
                      |> withClub clubId (fun c ->
                          { c with
                              AcademyQuality = population.AcademyQualityMax })

                  let withoutSecret =
                      newest (YouthGen.generateOne population InfrastructureConfig.defaults clubId plain)

                  let withSecret =
                      newest (YouthGen.generateOne population InfrastructureConfig.defaults clubId academy)

                  Expect.isGreaterThan
                      withSecret.PotentialSkill
                      withoutSecret.PotentialSkill
                      "the hidden academy projects more potential"

                  Expect.equal withSecret.CurrentSkill withoutSecret.CurrentSkill "the skill draw is the same"

              testCase
                  "the academy stays unknown until a scouting report reveals it, and an ordinary one has nothing to reveal"
              <| fun _ ->
                  let gs = baseWorld ()
                  let clubId = gs.UserClubId
                  let population = WorldEngineConfig.defaults.Population

                  let hiddenState =
                      gs
                      |> withClub clubId (fun c ->
                          { c with
                              AcademyQuality = population.AcademyQualityMax })

                  let generated =
                      YouthGen.generateOne population InfrastructureConfig.defaults clubId hiddenState

                  let prospect =
                      generated.Players.Values
                      |> Seq.filter (fun p -> p.Affiliation = YouthProspect clubId)
                      |> Seq.maxBy _.Id

                  Expect.equal (Academy.view generated.Clubs[clubId]) AcademyView.Unknown "not revealed, nothing shown"

                  let report: RecruitmentReport =
                      { Assignment = ScoutingAssignmentId 1
                        Player = prospect.Id
                        Knowledge =
                          { Player = prospect.Id
                            CurrentSkillRange = prospect.CurrentSkill, prospect.CurrentSkill
                            PotentialRange = prospect.PotentialSkill, prospect.PotentialSkill
                            WageRange = 0m<eur>, 0m<eur>
                            Confidence = 0.5
                            ObservedOn = gs.CurrentDate
                            Sources = []
                            ReportKey = "test-report"
                            Evidence = [] }
                        Evidence = [] }

                  let revealed, enriched = Academy.revealFromReport generated report

                  Expect.equal
                      (Academy.view revealed.Clubs[clubId])
                      AcademyView.AboveAverage
                      "the report reveals the academy"

                  Expect.isNonEmpty enriched.Evidence "the report says so"

                  let ordinary = gs |> withClub clubId (fun c -> { c with AcademyQuality = 1.0 })

                  let plainProspect =
                      YouthGen.generateOne population InfrastructureConfig.defaults clubId ordinary

                  let plainId =
                      plainProspect.Players.Values
                      |> Seq.filter (fun p -> p.Affiliation = YouthProspect clubId)
                      |> Seq.maxBy _.Id
                      |> _.Id

                  let plainReport = { report with Player = plainId }
                  let untouched, _ = Academy.revealFromReport plainProspect plainReport
                  Expect.isFalse untouched.Clubs[clubId].AcademyRevealed "an ordinary academy is not a secret"

              testCase
                  "a debut from a revealed hidden academy in the top league is news, and a debut at the user's club trains youth"
              <| fun _ ->
                  let gs = isolate (baseWorld ())
                  let clubId = gs.UserClubId
                  let population = WorldEngineConfig.defaults.Population

                  let revealed =
                      gs
                      |> withClub clubId (fun c ->
                          { c with
                              AcademyQuality = population.AcademyQualityMax
                              AcademyRevealed = true })

                  let grown =
                      YouthGen.generateOne population InfrastructureConfig.defaults clubId revealed

                  let prospect =
                      grown.Players.Values
                      |> Seq.filter (fun p -> p.Affiliation = YouthProspect clubId)
                      |> Seq.maxBy _.Id
                  // A debut needs him in the squad, so he is promoted into the first team's contract list.
                  let debuted =
                      { grown with
                          PulseQueues =
                              { grown.PulseQueues with
                                  Appearances =
                                      [ { Player = prospect.Id
                                          Matches = 1
                                          GoalsAfter = 0
                                          GoalsInMatch = 0 } ] } }

                  let before =
                      debuted.Staff[debuted.UserStaffId].Attributes.Coaching.WorkingWithYoungsters

                  let next, news = Situations.apply engine pulse [] [] day0 debuted

                  let gem =
                      news
                      |> List.exists (fun (kind, _, _, _, _) ->
                          match kind with
                          | NewsKind.HiddenGem(pid, club) -> pid = prospect.Id && club = clubId
                          | _ -> false)

                  Expect.isTrue gem "a hidden gem is announced"

                  Expect.equal
                      (next.ManagerMilestones.TryFind ManagerAbility.YouthDevelopment)
                      (Some 1)
                      "the debut trains youth"

                  Expect.equal
                      next.Staff[next.UserStaffId].Attributes.Coaching.WorkingWithYoungsters
                      before
                      "milestones wait for the season roll"

              testCase "a season above the board's expectation raises the manager's reputation, and below it lowers it"
              <| fun _ ->
                  let gs = baseWorld ()
                  let userClub = gs.UserClubId

                  let league =
                      gs.Competitions.Values
                      |> Seq.find (fun c ->
                          match c.Type with
                          | NationalLeague _ -> List.contains userClub c.ClubIds
                          | _ -> false)

                  // The user's club is rigged either way: rated low and top of the table, or rated high and bottom.
                  let rig (userReputation: int) (userPoints: int) (g: GameState) =
                      let comp = g.Competitions[league.Id]
                      let others = comp.ClubIds |> List.filter (fun id -> id <> userClub)

                      let reputed: Map<ClubId, Club> =
                          others
                          |> List.fold
                              (fun (acc: Map<ClubId, Club>) id ->
                                  acc
                                  |> Map.add
                                      id
                                      { acc[id] with
                                          Reputation = 10000 - userReputation })
                              g.Clubs

                      let clubs: Map<ClubId, Club> =
                          reputed
                          |> Map.add
                              userClub
                              { reputed[userClub] with
                                  Reputation = userReputation }

                      let standings =
                          comp.ClubIds
                          |> List.map (fun id ->
                              id,
                              { ClubId = id
                                Played = 10
                                Won = 0
                                Drawn = 0
                                Lost = 0
                                GoalsFor = 0
                                GoalsAgainst = 0
                                Points = (if id = userClub then userPoints else 50) })
                          |> Map.ofList

                      { g with
                          Clubs = clubs
                          Competitions = g.Competitions |> Map.add league.Id { comp with Standings = standings } }

                  let above = gs |> rig 1000 100
                  let below = gs |> rig 9000 0
                  let before = gs.Staff[gs.UserStaffId].Reputation

                  let risen =
                      ManagerGrowth.closeSeason WorldEngineConfig.defaults.Reputation config above

                  let fallen =
                      ManagerGrowth.closeSeason WorldEngineConfig.defaults.Reputation config below

                  Expect.isGreaterThan risen.Staff[risen.UserStaffId].Reputation before "above expectation raises"
                  Expect.isLessThan fallen.Staff[fallen.UserStaffId].Reputation before "below expectation lowers"

              testCase "a levelled ability raises the attribute its hook reads, and only that one"
              <| fun _ ->
                  let gs = baseWorld ()
                  let staff = gs.Staff[gs.UserStaffId]

                  let trained =
                      { gs with
                          ManagerMilestones =
                              Map.ofList [ ManagerAbility.ReadingTheGame, 2; ManagerAbility.YouthDevelopment, 1 ] }
                      |> ManagerGrowth.closeSeason WorldEngineConfig.defaults.Reputation config

                  let after = trained.Staff[trained.UserStaffId]

                  Expect.equal
                      after.Mental.Adaptability
                      (min config.AbilityCap (staff.Mental.Adaptability + 1))
                      "reading the game levels"

                  Expect.equal
                      after.Attributes.Coaching.WorkingWithYoungsters
                      staff.Attributes.Coaching.WorkingWithYoungsters
                      "one ability a season"

                  Expect.equal
                      after.Mental.PeopleManagement
                      staff.Mental.PeopleManagement
                      "people management is untouched"

                  Expect.isEmpty (trained.ManagerMilestones |> Map.toList) "the season's milestones are spent"

              testCase "a youth-trained manager changes the coaching rating that training reads"
              <| fun _ ->
                  let gs = baseWorld ()
                  let clubId = gs.UserClubId

                  let coaches =
                      gs.Staff
                      |> Map.map (fun _ s ->
                          if s.Contract |> Option.exists (fun c -> c.ClubId = clubId) then
                              { s with
                                  Attributes =
                                      { s.Attributes with
                                          Coaching =
                                              { s.Attributes.Coaching with
                                                  WorkingWithYoungsters = 1 } } }
                          else
                              s)

                  let set15 =
                      { gs with
                          Staff =
                              coaches
                              |> Map.add
                                  gs.UserStaffId
                                  { coaches[gs.UserStaffId] with
                                      Attributes =
                                          { coaches[gs.UserStaffId].Attributes with
                                              Coaching =
                                                  { coaches[gs.UserStaffId].Attributes.Coaching with
                                                      WorkingWithYoungsters = 15 } } } }

                  let before = TrainingPhaseEngine.coachingOf set15 clubId

                  let trained =
                      { set15 with
                          ManagerMilestones = Map.ofList [ ManagerAbility.YouthDevelopment, 2 ] }
                      |> ManagerGrowth.closeSeason WorldEngineConfig.defaults.Reputation config

                  let after = TrainingPhaseEngine.coachingOf trained clubId
                  Expect.equal before.Youngsters 15 "the rating before growth"
                  Expect.equal after.Youngsters 16 "the rating the training hook reads grows by one" ]
