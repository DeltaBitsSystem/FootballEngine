namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Phases
open FootballEngine.World.Pulse
open FootballEngine.World.Supervisors
open FootballEngine.Core.Tests.Infrastructure

/// The user's manager as a person: what his deeds teach him, what he is known for, his name in each country and his goals.
module ManagerCharacterTests =

    let private engine = WorldEngineConfig.defaults
    let private config = engine.Character
    let private pulse = WorldPulseConfig.defaults

    let private career =
        lazy
            (let gs = WorldGenerationTests.generate 0xCA4EUL []

             ManagerCommands.startCareer gs.UserClubId None gs
             |> Result.defaultValue gs
             |> ProjectStories.ensureProject engine.Economy engine.Rivalry)

    let private world () = career.Force()

    let private withManager (change: ManagerCharacter -> ManagerCharacter) (gs: GameState) =
        { gs with Manager = change gs.Manager }

    let private withProject (change: ClubProject -> ClubProject) (gs: GameState) =
        ProjectStories.withProject (gs.Chronicle.Project |> Option.map change) gs

    let private withClub (id: ClubId) (change: Club -> Club) (gs: GameState) =
        { gs with
            Clubs = gs.Clubs |> Map.add id (change gs.Clubs[id]) }

    let private known (who: ManagerTrait) (gs: GameState) =
        gs
        |> withManager (fun m ->
            { m with
                Traits = Map.ofList [ who, gs.CurrentDate ] })

    let private atLevel (level: int) (ability: ManagerAbility) (gs: GameState) =
        let points =
            Seq.initInfinite id
            |> Seq.find (fun points -> (ManagerAbilities.standingOf config ability points).Level = level)

        gs
        |> withManager (fun m ->
            { m with
                Points = Map.ofList [ ability, points ] })

    let private yearsAgo (years: float) (gs: GameState) = gs.CurrentDate.AddDays(-365.25 * years)

    let private deeds (count: int) (years: float) (kind: ManagerDeedKind) (gs: GameState) =
        gs
        |> withManager (fun m ->
            { m with
                Deeds =
                    m.Deeds
                    @ List.replicate
                        count
                        { Date = yearsAgo years gs
                          Club = gs.UserClubId
                          Kind = kind } })

    let private squad (gs: GameState) =
        GameState.getUserSquad gs
        |> List.filter (fun p -> (Player.contractOf p).IsSome)
        |> List.sortBy _.Id

    let private otherClubs (gs: GameState) =
        gs.Clubs.Values
        |> Seq.filter (fun c -> c.Kind = ClubKind.Professional && c.Id <> gs.UserClubId)
        |> Seq.sortBy _.Id
        |> List.ofSeq

    // ---- abilities -----------------------------------------------------------------------------------------

    let private abilityTests =
        testList
            "Abilities"
            [ testCase "each level costs a step more than the one before, and the last one has no next"
              <| fun _ ->
                  let ability = ManagerAbility.YouthDevelopment

                  let at points =
                      ManagerAbilities.standingOf config ability points

                  let first = config.YouthPoints
                  let second = ManagerAbilities.pointsFrom config ability 2
                  Expect.isGreaterThan second first "a step more"
                  Expect.equal (at 0) { Level = 1; Have = 0; Need = first } "a newcomer"
                  Expect.equal (at (first - 1)).Level 1 "one short is not a level"

                  Expect.equal (at first) { Level = 2; Have = 0; Need = second } "the second level"

                  Expect.equal (at (first + second - 1)).Level 2 "the next asks for more"
                  Expect.equal (at (first + second)).Level 3 "and is reached"

                  Expect.equal
                      (at 100_000)
                      { Level = config.AbilityMaxLevel
                        Have = 0
                        Need = 0 }
                      "the top"

              testCase
                  "a deed is one point and one dated fact, and the message comes with the level, not with each point"
              <| fun _ ->
                  let gs = world ()
                  let kind = ManagerDeedKind.HandledPeople(SituationKind.BoardOffer gs.UserClubId)

                  let after =
                      [ 1 .. config.PeoplePoints ]
                      |> List.fold (fun state _ -> ManagerAbilities.learn config gs.CurrentDate kind state) gs

                  let raised (state: GameState) =
                      state.Inbox
                      |> List.choose (fun m ->
                          match m.Content with
                          | InboxContent.Character(CharacterNote.AbilityRaised(ability, level)) -> Some(ability, level)
                          | _ -> None)

                  Expect.equal (ManagerAbilities.level config after ManagerAbility.ManManagement) 2 "his level"
                  Expect.equal (raised after) [ ManagerAbility.ManManagement, 2 ] "told once"

                  Expect.equal
                      (ManagerAbilities.deedsOf after.Manager ManagerAbility.ManManagement).Length
                      config.PeoplePoints
                      "each with its evidence"

                  for ability in ManagerAbilities.all do
                      if ability <> ManagerAbility.ManManagement then
                          Expect.equal (ManagerAbilities.level config after ability) 1 $"{ability} is untouched"

              testCase "at the first level no ability changes anything"
              <| fun _ ->
                  let gs = world ()

                  for read in
                      [ ManagerAbilities.reportDoubt
                        ManagerAbilities.youthGrowth
                        ManagerAbilities.shield
                        ManagerAbilities.playerDoubt
                        ManagerAbilities.bargain ] do
                      Expect.equal (read config gs) 1.0 "the plain figure"

              testCase "youth development speeds up the training of his own youngsters and of nobody else"
              <| fun _ ->
                  let date = DateTime(2026, 8, 3)
                  let own, other = ClubId 1, ClubId 2

                  let aged (years: int) (p: Player) =
                      { p with
                          Birthday = date.AddYears(-years).AddDays -200.0
                          PotentialSkill = 180
                          TrainingPlan = Develop AttributeGroup.Technique }

                  // Twenty of each, so the difference is the rate and not one lucky week.
                  let make first club years =
                      [ first .. first + 19 ]
                      |> List.map (fun id -> WorldFixtures.mkPlayer id club Position.MC 90 1_000m<eur> |> aged years)

                  let young, grown, rivals = make 1 own 18, make 101 own 26, make 201 other 18

                  let manager =
                      { (world ()).Staff[(world ()).UserStaffId] with
                          Contract =
                              Some
                                  { ClubId = own
                                    Salary = 1_000m<eur>
                                    ExpiryYear = 2030 } }

                  let state =
                      { WorldFixtures.mkState
                            date
                            [ WorldFixtures.mkClub own 5000 1_000_000m<eur> (young @ grown |> List.map _.Id)
                              WorldFixtures.mkClub other 5000 1_000_000m<eur> (rivals |> List.map _.Id) ]
                            (young @ grown @ rivals)
                            [ manager ]
                            [] with
                          UserClubId = own
                          UserStaffId = manager.Id }

                  let trained level =
                      [ 0..29 ]
                      |> List.fold
                          (fun s week ->
                              TrainingPhaseEngine.applyWeekly
                                  WorldTestContext.balance.Training
                                  engine
                                  (date.AddDays(7.0 * float week))
                                  s)
                          (atLevel level ManagerAbility.YouthDevelopment state)

                  let total (players: Player list) (gs: GameState) =
                      players |> List.sumBy (fun p -> gs.Players[p.Id].CurrentSkill)

                  let plain, taught = trained 1, trained config.AbilityMaxLevel
                  Expect.isGreaterThan (total young taught) (total young plain) "his youngsters grow more"
                  Expect.equal (total grown taught) (total grown plain) "the grown men do not"
                  Expect.equal (total rivals taught) (total rivals plain) "nor do another club's youngsters"

              testCase "man management softens the anger an answer causes and never sweetens what an answer gives"
              <| fun _ ->
                  let gs = world ()
                  let pid = (squad gs).Head.Id

                  let gs =
                      GameState.updatePlayer
                          { gs.Players[pid] with
                              Mood =
                                  { gs.Players[pid].Mood with
                                      Morale = 60 } }
                          gs

                  let after level delta =
                      (atLevel level ManagerAbility.ManManagement gs
                       |> SituationTerms.moveMorale engine gs.CurrentDate MoraleCause.LeaveRefused delta pid)
                          .Players[pid]
                          .Mood.Morale

                  Expect.isGreaterThan (after config.AbilityMaxLevel -20) (after 1 -20) "he loses less"
                  Expect.isLessThan (after config.AbilityMaxLevel -20) 60 "but he does lose"
                  Expect.equal (after config.AbilityMaxLevel 10) (after 1 10) "a gain is the same"

              testCase "an eye for players narrows what he sees without losing the truth"
              <| fun _ ->
                  let gs = world ()
                  let plain = PlayerSight.reader engine gs

                  let sharp =
                      PlayerSight.reader engine (atLevel config.AbilityMaxLevel ManagerAbility.Recruitment gs)

                  let width (low: int, high: int) = high - low

                  let outsiders =
                      gs.Players.Values
                      |> Seq.filter (fun p -> Player.clubOf p <> Some gs.UserClubId && p.CurrentSkill > 60)
                      |> Seq.truncate 100
                      |> List.ofSeq

                  for p in outsiders do
                      let low, high = (sharp p).Skill
                      Expect.isLessThan (width (sharp p).Skill) (width (plain p).Skill) "a narrower guess"
                      Expect.isTrue (low <= p.CurrentSkill && p.CurrentSkill <= high) "the truth is still inside"

                  let mine = (squad gs).Head

                  Expect.isLessThan
                      (width (sharp mine).Potential.Value)
                      (width (plain mine).Potential.Value)
                      "and he judges his own better"

              testCase "negotiation takes its share off the wage his player asks to renew"
              <| fun _ ->
                  let gs = world ()
                  let skilled = atLevel config.AbilityMaxLevel ManagerAbility.Negotiation gs

                  let pid =
                      squad gs
                      |> List.find (fun p -> Renewals.terms engine gs p.Id |> Result.isOk)
                      |> _.Id

                  let asked state =
                      match Renewals.terms engine state pid with
                      | Ok terms -> Money.toFloat terms.Salary
                      | Error reason -> failtestf "refused: %A" reason

                  Expect.floatClose
                      Accuracy.low
                      (asked skilled / asked gs)
                      (ManagerAbilities.bargain config skilled)
                      "the wage he is asked"

                  Expect.isLessThan (asked skilled) (asked gs) "which is less" ]

    // ---- traits --------------------------------------------------------------------------------------------

    let private remembers (kind: ManagerMemoryKind) (count: int) (years: float) (gs: GameState) =
        let people = squad gs |> List.truncate count

        { gs with
            ManagerMemories =
                people
                |> List.fold
                    (fun memories p ->
                        let memory =
                            { Date = yearsAgo years gs
                              Club = gs.UserClubId
                              Kind = kind
                              Weight = ManagerMemory.weightOf engine.Memory kind }

                        memories
                        |> Map.change p.Id (fun known -> Some(memory :: Option.defaultValue [] known)))
                    gs.ManagerMemories }

    let private debut (gs: GameState) =
        ManagerDeedKind.DebutOfYoungster (squad gs).Head.Id

    let private summary (gs: GameState) (club: Club) : ProjectSummary =
        gs.Chronicle.Project.Value
        |> Chronicle.summarize gs.Season
        |> fun s ->
            { s with
                Club = club.Id
                ClubName = club.Name
                From = gs.Season - 1
                Until = gs.Season - 1
                Trophies = []
                RescuedFrom = None }

    let private withPast (past: ProjectSummary list) (gs: GameState) =
        { gs with
            Chronicle = { gs.Chronicle with Past = past } }

    /// A career of short stays: hired and gone `count` times before the club he has now.
    let private moves (count: int) (yearsPerStay: float) (gs: GameState) =
        let clubs = otherClubs gs |> List.truncate count
        let total = float count * yearsPerStay

        let events =
            clubs
            |> List.mapi (fun i club ->
                let from = yearsAgo (total - float i * yearsPerStay) gs

                [ ManagerHired(from, club.Id)
                  ManagerResigned(from.AddDays(yearsPerStay * 365.25 - 1.0), club.Id) ])
            |> List.concat

        { gs with
            CareerHistory = ManagerHired(gs.CurrentDate, gs.UserClubId) :: List.rev events }

    let private shaped (matches: (Formation * int) list) (gs: GameState) =
        gs
        |> withManager (fun m ->
            { m with
                Shapes =
                    [ { Season = gs.Season
                        Matches = Map.ofList matches } ] })

    let private bought (wageBudgets: float) (gs: GameState) =
        let club = gs.Clubs[gs.UserClubId]

        let fee =
            Money.toFloat club.Finance.WageBudget * wageBudgets
            |> decimal
            |> Money.ofDecimal

        { gs with
            Market =
                { gs.Market with
                    Completed =
                        [ { Player = (squad gs).Head.Id
                            From = Some (otherClubs gs).Head.Id
                            To = club.Id
                            Fee = fee
                            Date = gs.CurrentDate
                            Route = TransferPath.Negotiated } ] } }

    let private servedFor (years: float) (gs: GameState) =
        gs |> withProject (fun p -> { p with Started = yearsAgo years gs })

    let private rescued (from: int) (club: Club) (gs: GameState) =
        { summary gs club with
            RescuedFrom = Some from }

    /// For each trait: a history that earns it and one just like it that does not.
    let private histories: (ManagerTrait * string * (GameState -> GameState) * (GameState -> GameState)) list =
        [ ManagerTrait.TrustsYoungsters,
          "enough debuts, but too long ago",
          (fun gs -> deeds config.YoungsterDebuts 1.0 (debut gs) gs),
          (fun gs -> deeds config.YoungsterDebuts (float config.TraitYears + 0.5) (debut gs) gs)
          ManagerTrait.GiantKiller,
          "as many wins of another kind",
          (fun gs -> deeds config.GiantWins 1.0 (ManagerDeedKind.BeatStronger (otherClubs gs).Head.Id) gs),
          (fun gs -> deeds config.GiantWins 1.0 (debut gs) gs)
          ManagerTrait.KeepsHisWord,
          "promises kept beside almost as many broken",
          remembers ManagerMemoryKind.PromiseKept config.WordPromises 1.0,
          (remembers ManagerMemoryKind.PromiseKept config.WordPromises 1.0
           >> remembers ManagerMemoryKind.PromiseBroken (config.WordPromises - 1) 1.0)
          ManagerTrait.BreaksHisWord,
          "promises broken among many more kept",
          remembers ManagerMemoryKind.PromiseBroken config.WordPromises 1.0,
          (remembers ManagerMemoryKind.PromiseBroken config.WordPromises 1.0
           >> remembers ManagerMemoryKind.PromiseKept (config.WordPromises * 4) 1.0)
          ManagerTrait.BigSpender,
          "a fee within a normal season",
          bought (config.SpenderWageBudgets * 1.1),
          bought (config.SpenderWageBudgets * 0.5)
          ManagerTrait.Firefighter,
          "clubs taken in the middle of the table",
          (fun gs ->
              withPast
                  (otherClubs gs
                   |> List.truncate config.Rescues
                   |> List.map (fun c -> rescued 2 c gs))
                  gs),
          (fun gs ->
              withPast
                  (otherClubs gs
                   |> List.truncate config.Rescues
                   |> List.map (fun c -> rescued (config.RescuePlaces + 3) c gs))
                  gs)
          ManagerTrait.Loyal,
          "one year short",
          servedFor (float config.LoyalYears + 0.1),
          servedFor (float config.LoyalYears - 0.9)
          ManagerTrait.Wanderer,
          "the same clubs over many more years",
          moves (config.WandererClubs - 1) 1.0,
          moves (config.WandererClubs - 1) 6.0
          ManagerTrait.OneIdea,
          "the same share over a handful of matches",
          shaped [ Formation.F442, config.ShapeMatches; Formation.F433, 1 ],
          shaped [ Formation.F442, 5 ]
          ManagerTrait.Reinventor,
          "three shapes, two of them tried once",
          shaped
              [ Formation.F442, config.ShapeMatches / 2
                Formation.F433, config.ShapeMatches / 4
                Formation.F352, config.ShapeMatches / 3 ],
          shaped [ Formation.F442, config.ShapeMatches; Formation.F433, 1; Formation.F352, 1 ]
          ManagerTrait.Winner,
          "one trophy short",
          (fun gs ->
              withPast
                  [ { summary gs (otherClubs gs).Head with
                        Trophies = List.replicate config.WinnerTrophies "Cup" } ]
                  gs),
          (fun gs ->
              withPast
                  [ { summary gs (otherClubs gs).Head with
                        Trophies = List.replicate (config.WinnerTrophies - 1) "Cup" } ]
                  gs) ]

    let private earned (gs: GameState) =
        let struct (reviewed, _, _) = ManagerTraits.review config gs
        reviewed.Manager.Traits |> Map.keys |> Set.ofSeq

    let private traitTests =
        testList
            "Traits"
            [ testCase "there is a history for every trait, and a new manager is known for nothing"
              <| fun _ ->
                  Expect.equal
                      (histories |> List.map (fun (who, _, _, _) -> who) |> Set.ofList)
                      (Set.ofList ManagerTraits.all)
                      "every trait is covered"

                  Expect.isEmpty (earned (world ())) "nothing said of a newcomer"

              for who, near, yes, no in histories do
                  testCase $"{who} is earned by its history and not by {near}"
                  <| fun _ ->
                      let gs = world ()
                      Expect.contains (earned (yes gs)) who "earned"
                      Expect.isFalse ((earned (no gs)).Contains who) $"not earned by {near}"

              for who, near, _, no in histories do
                  if who <> ManagerTrait.OneIdea then
                      testCase $"{who} is lost when the record becomes {near}, or kept only by the margin"
                      <| fun _ ->
                          let gs = world () |> no |> known who
                          let reading = ManagerTraits.read config gs who
                          Expect.isFalse reading.Earns "it would not be earned today"
                          Expect.equal ((earned gs).Contains who) reading.Keeps "kept only while the margin holds"

              testCase "a trait survives a dip inside the margin and goes when the behaviour stops"
              <| fun _ ->
                  let gs = world () |> known ManagerTrait.TrustsYoungsters

                  let debuts count = deeds count 1.0 (debut gs) gs

                  let enough = int (ceil (config.TraitKeepShare * float config.YoungsterDebuts))

                  Expect.isTrue ((earned (debuts enough)).Contains ManagerTrait.TrustsYoungsters) "still known for it"

                  let struct (after, _, lost) = ManagerTraits.review config (debuts (enough - 1))
                  Expect.equal lost [ ManagerTrait.TrustsYoungsters ] "it is lost"
                  Expect.isFalse (after.Manager.Traits.ContainsKey ManagerTrait.TrustsYoungsters) "and gone"

              testCase "last season's spending is not forgotten before the new summer is over"
              <| fun _ ->
                  let gs = world () |> known ManagerTrait.BigSpender

                  let on (month: int) (day: int) =
                      earned
                          { gs with
                              CurrentDate = DateTime(gs.Season, month, day) }

                  Expect.isTrue ((on 7 5).Contains ManagerTrait.BigSpender) "a week into the season he has the name"
                  Expect.isFalse ((on 11 5).Contains ManagerTrait.BigSpender) "a summer without buying ends it"

              testCase "nobody can be known for keeping his word and for breaking it"
              <| fun _ ->
                  for kept in 0..12 do
                      for broken in 0..12 do
                          let gs =
                              world ()
                              |> remembers ManagerMemoryKind.PromiseKept kept 1.0
                              |> remembers ManagerMemoryKind.PromiseBroken broken 1.0

                          let found = earned gs

                          Expect.isFalse
                              (found.Contains ManagerTrait.KeepsHisWord
                               && found.Contains ManagerTrait.BreaksHisWord)
                              $"{kept} kept, {broken} broken"

              testCase "a table where a trait costs nothing, or helps nowhere, is refused"
              <| fun _ ->
                  Expect.isEmpty (ManagerCharacterConfig.validate config) "the shipped table"

                  for who in ManagerTraits.all do
                      for keep in [ TraitEffect.helps; TraitEffect.helps >> not ] do
                          let oneSided =
                              { config with
                                  TraitEffects = config.TraitEffects |> List.filter (fun e -> e.Trait <> who || keep e) }

                          Expect.isNonEmpty (ManagerCharacterConfig.validate oneSided) $"{who} with one side only" ]

    // ---- who reads the traits ------------------------------------------------------------------------------

    let private readerTests =
        testList
            "What traits change"
            [ testCase "the same wage demand is answered more cheaply by a man of his word than by one who breaks it"
              <| fun _ ->
                  let gs = world ()

                  let pid =
                      squad gs
                      |> List.find (fun p -> Renewals.terms engine gs p.Id |> Result.isOk)
                      |> _.Id

                  let asked state =
                      Renewals.terms engine state pid
                      |> Result.map (fun t -> Money.toFloat t.Salary)
                      |> Result.defaultValue nan

                  let honest, liar =
                      known ManagerTrait.KeepsHisWord gs, known ManagerTrait.BreaksHisWord gs

                  Expect.isLessThan (asked honest) (asked gs) "he signs for less"
                  Expect.isGreaterThan (asked liar) (asked gs) "and asks more of the other"

                  let worth = fun state -> ManagerTrust.promiseWorth engine state pid
                  Expect.isGreaterThan (worth honest) (worth gs) "his promise calms more"
                  Expect.isLessThan (worth liar) (worth gs) "the other's hardly at all"

              testCase "boards in trouble want the firefighter, bigger clubs the winner, and foreign ones the wanderer"
              <| fun _ ->
                  let gs = world ()
                  let club = (otherClubs gs).Head

                  let draw who shape =
                      let state = gs |> withClub club.Id shape |> who
                      JobMarket.draw config pulse state state.Clubs[club.Id]

                  let crisis c =
                      { c with
                          BoardConfidence = 5
                          Reputation = 100 }

                  let giant c =
                      { c with
                          BoardConfidence = 90
                          Reputation = 9900 }

                  let abroad c =
                      { c with
                          BoardConfidence = 90
                          Reputation = 100
                          Nationality = "XXX" }

                  for who, shape, plain in
                      [ ManagerTrait.Firefighter, crisis, giant
                        ManagerTrait.Winner, giant, crisis
                        ManagerTrait.Wanderer, abroad, crisis ] do
                      let drawn = draw (known who) shape
                      Expect.isGreaterThan drawn.Weight (draw id shape).Weight $"{who} is wanted there"
                      Expect.equal drawn.Because (Some who) "and that is the reason given"
                      Expect.isNone (draw (known who) plain).Because $"{who} is no reason elsewhere"

                  Expect.isLessThan
                      (draw (known ManagerTrait.Firefighter) giant).Weight
                      (draw id giant).Weight
                      "the firefighter costs himself the big clubs"

              testCase "players weigh what he is known for, and only his own club gains from it"
              <| fun _ ->
                  let gs = world ()

                  let aged (years: int) =
                      gs.Players.Values
                      |> Seq.find (fun p ->
                          Player.clubOf p <> Some gs.UserClubId
                          && (Player.age gs.CurrentDate p <= config.YoungAge) = (years <= config.YoungAge))
                      |> _.Id

                  let rapport state club player =
                      ManagerTrust.rapport engine state club player

                  let teacher = known ManagerTrait.TrustsYoungsters gs
                  Expect.isGreaterThan (rapport teacher gs.UserClubId (aged 18)) 0.0 "a youngster wants to come"
                  Expect.equal (rapport teacher gs.UserClubId (aged 28)) 0.0 "a grown man does not care"

                  Expect.isGreaterThan
                      (rapport (known ManagerTrait.Winner gs) gs.UserClubId (aged 28))
                      0.0
                      "everybody follows a winner"

                  Expect.equal
                      (rapport (known ManagerTrait.Winner gs) (otherClubs gs).Head.Id (aged 28))
                      0.0
                      "another club's coach is another man"

              testCase
                  "a defeat costs the giant killer more with his supporters and the loyal man less; a win is the same"
              <| fun _ ->
                  let gs = world ()
                  let club = gs.UserClubId
                  let rival = (otherClubs gs).Head

                  let competition =
                      gs.Competitions.Values |> Seq.find (fun c -> List.contains club c.ClubIds)

                  let gs =
                      gs
                      |> withClub club (fun c ->
                          { c with
                              FansMood = 60
                              BoardConfidence = 60 })

                  let played own other : MatchFacts.PlayedMatch =
                      { Id = MatchId 990_001
                        Competition = competition
                        Fixture =
                          { Id = MatchId 990_001
                            CompetitionId = competition.Id
                            Round = None
                            HomeClubId = club
                            AwayClubId = rival.Id
                            ScheduledDate = gs.CurrentDate
                            Played = true
                            HomeScore = Some own
                            AwayScore = Some other
                            Events = []
                            Review = None
                            Plans = None }
                        HomeGoals = own
                        AwayGoals = other }

                  let after own other state =
                      let next, _ = Pressure.apply engine pulse gs.CurrentDate [ played own other ] state
                      next.Clubs[club].FansMood, next.Clubs[club].BoardConfidence

                  let fans, board = after 0 4 gs
                  let loyal, _ = after 0 4 (known ManagerTrait.Loyal gs)
                  let killer, _ = after 0 4 (known ManagerTrait.GiantKiller gs)
                  let _, honest = after 0 4 (known ManagerTrait.KeepsHisWord gs)
                  Expect.isGreaterThan loyal fans "they forgive the loyal man"
                  Expect.isLessThan killer fans "they expect more of the giant killer"
                  Expect.isLessThan honest board "the board knows whose side the honest man takes"

                  for who in ManagerTraits.all do
                      Expect.equal (after 4 0 (known who gs)) (after 4 0 gs) $"a win is a win for {who}"

              testCase
                  "another club asks the big spender more and the good negotiator less, and an AI club the plain price"
              <| fun _ ->
                  // Inside the summer window, or the talks would not open.
                  let gs =
                      { world () with
                          CurrentDate = DateTime((world ()).CurrentDate.Year, 7, 20) }

                  let sellers = otherClubs gs

                  // A club with players to spare, and one it would sell only at its own figure.
                  let seller = sellers |> List.maxBy (fun c -> (GameState.getSquad c.Id gs).Length)

                  let player =
                      GameState.getSquad seller.Id gs
                      |> List.filter (fun p -> (Player.contractOf p).IsSome && p.Position <> GK)
                      |> List.sortByDescending _.CurrentSkill
                      |> List.item 3

                  // The least the seller says yes to, as a multiple of the player's value.
                  let askedOf (buyer: ClubId) (state: GameState) =
                      let accepts (ratio: float) =
                          let fee =
                              Money.toFloat (Player.playerValue player.CurrentSkill) * ratio
                              |> decimal
                              |> Money.ofDecimal

                          let bid =
                              WorldFixtures.negotiation
                                  1
                                  buyer
                                  seller.Id
                                  player.Id
                                  (OfferMade fee)
                                  (gs.CurrentDate.AddDays 30.0)

                          let rec wait days (s: GameState) =
                              match s.PendingNegotiations |> Map.tryFind bid.Id |> Option.map _.Stage with
                              | Some(OfferMade _) when days > 0 ->
                                  let next =
                                      { s with
                                          CurrentDate = s.CurrentDate.AddDays 1.0 }

                                  wait (days - 1) (TransferSupervisor.advance (WorldTestContext.at next) next)
                              | Some(AwaitingPlayerResponse _) -> true
                              | _ -> false

                          wait
                              14
                              { state with
                                  PendingNegotiations = Map.ofList [ bid.Id, bid ] }

                      [ 0.5..0.02..3.0 ] |> List.find accepts

                  let mine = gs.UserClubId

                  let rich state =
                      withClub
                          mine
                          (fun c ->
                              { c with
                                  Finance =
                                      { c.Finance with
                                          Cash = 900_000_000m<eur>
                                          TransferBudget = 900_000_000m<eur> } })
                          state

                  let gs = rich gs
                  let plain = askedOf mine gs

                  Expect.isGreaterThan
                      (askedOf mine (known ManagerTrait.BigSpender gs))
                      plain
                      "they see the money coming"

                  Expect.isLessThan
                      (askedOf mine (atLevel config.AbilityMaxLevel ManagerAbility.Negotiation gs))
                      plain
                      "he talks them down"

                  let stranger = (sellers |> List.find (fun c -> c.Id <> seller.Id)).Id

                  Expect.equal
                      (askedOf stranger (known ManagerTrait.BigSpender gs))
                      (askedOf stranger gs)
                      "another buyer pays the plain price"

              testCase "what he is known for brings its own matters to his door"
              <| fun _ ->
                  let gs = world ()
                  let clubId = gs.UserClubId

                  // Everybody benched and unhappy with his wage: grievances are there to be weighed.
                  let gs =
                      { gs with
                          Players =
                              gs.Players
                              |> Map.map (fun _ p ->
                                  if Player.clubOf p = Some clubId then
                                      { p with
                                          Mood =
                                              { p.Mood with
                                                  BenchWeeks = 60
                                                  Morale = 30 } }
                                  else
                                      p) }

                  let weight state =
                      let facts: SituationDetectors.Facts =
                          { Engine = engine
                            Pulse = pulse
                            Today = [ WeekStarts ]
                            Date = gs.CurrentDate
                            State = state
                            Club = gs.Clubs[clubId]
                            Squad = SituationTerms.userSquad state }

                      SituationDetectors.weighted facts
                      |> List.sumBy (fun (kind, weight) ->
                          match kind with
                          | SituationKind.PlayingTimeDemand _ -> weight
                          | _ -> 0.0)

                  Expect.isGreaterThan (weight gs) 0.0 "there is a grievance to weigh"

                  Expect.isGreaterThan
                      (weight (known ManagerTrait.BreaksHisWord gs))
                      (weight gs)
                      "a man who breaks his word hears more of them" ]

    // ---- standing by country -------------------------------------------------------------------------------

    let private standingTests =
        testList
            "Standing by country"
            [ testCase "a good season is worth all of it at home and a share of it abroad"
              <| fun _ ->
                  let gs = world ()
                  let home = (ManagerStanding.home gs).Value

                  let at state country =
                      ManagerStanding.inCountry config state country

                  let after = ManagerStanding.move config home 500 gs
                  Expect.equal (at after home - at gs home) 500 "at home"

                  Expect.equal
                      (at after "XXX" - at gs "XXX")
                      (int (round (500.0 * config.FameAbroadShare)))
                      "where they only heard of it"

              testCase "what he does abroad stays there when he comes back"
              <| fun _ ->
                  let gs = world ()
                  let home = (ManagerStanding.home gs).Value

                  let at state country =
                      ManagerStanding.inCountry config state country

                  let after =
                      gs
                      |> ManagerStanding.move config "XXX" 1000
                      |> ManagerStanding.move config home -400

                  Expect.equal (at after home - at gs home) (int (1000.0 * config.FameAbroadShare) - 400) "home"

                  Expect.equal
                      (at after "XXX" - at gs "XXX")
                      (1000 - int (400.0 * config.FameAbroadShare))
                      "abroad he keeps what he won"

              testCase "it never leaves its scale"
              <| fun _ ->
                  let gs = world ()
                  let home = (ManagerStanding.home gs).Value

                  let top =
                      [ 1..40 ] |> List.fold (fun s _ -> ManagerStanding.move config home 900 s) gs

                  let floor =
                      [ 1..40 ] |> List.fold (fun s _ -> ManagerStanding.move config home -900 s) gs

                  Expect.equal (ManagerStanding.inCountry config top home) config.ReputationMax "the top"
                  Expect.equal (ManagerStanding.inCountry config floor home) 0 "the floor"

              testCase "a board reads his name in its own country, so results at home do not open every door abroad"
              <| fun _ ->
                  let gs = world ()
                  let home = (ManagerStanding.home gs).Value

                  let near, far =
                      (otherClubs gs)[0],
                      { (otherClubs gs)[1] with
                          Nationality = "XXX" }

                  let after = ManagerStanding.move config home 900 gs

                  Expect.isGreaterThan
                      (ManagerStanding.at config after near - ManagerStanding.at config gs near)
                      (ManagerStanding.at config after far - ManagerStanding.at config gs far)
                      "the club next door moved more" ]

    // ---- goals ---------------------------------------------------------------------------------------------

    let private goalTests =
        testList
            "Career goals"
            [ testCase "a career opens with its three goals, each of its own kind, and the same day gives the same ones"
              <| fun _ ->
                  let gs = world ()
                  let first = (CareerGoals.daily config pulse true [] gs).Manager.Goals
                  Expect.equal first.Length config.OpenGoals "three"
                  Expect.equal (CareerGoals.daily config pulse true [] gs).Manager.Goals first "the same draw"

                  Expect.equal
                      (first
                       |> List.map (fun g -> (string g.Kind).Split(' ')[0])
                       |> List.distinct
                       |> List.length)
                      config.OpenGoals
                      "no kind twice"

                  let offered = CareerGoals.candidates config pulse gs
                  Expect.all first (fun g -> List.contains g.Kind offered) "all of them from his own state"

                  Expect.all
                      first
                      (fun g -> not (CareerGoals.isReached [] gs g) && CareerGoals.isAlive config gs g)
                      "none is already done"

              testCase "beating the coach who holds the record is a goal, and the win that settles it is a moment"
              <| fun _ ->
                  let gs = world ()

                  let coach =
                      gs.Staff.Values
                      |> Seq.find (fun s -> s.Role = HeadCoach && Staff.isEmployed s && s.Id <> gs.UserStaffId)
                      |> _.Id

                  let record won lost (state: GameState) =
                      let user = state.Staff[state.UserStaffId]

                      GameState.updateStaff
                          { user with
                              Mind =
                                  { user.Mind with
                                      Rivals =
                                          Map.ofList
                                              [ coach,
                                                { Played = won + lost
                                                  Won = won
                                                  Drawn = 0
                                                  Lost = lost
                                                  GoalsFor = won
                                                  GoalsAgainst = lost
                                                  LastMargin = 0
                                                  LastMet = state.CurrentDate } ] } }
                          state

                  let offered state =
                      CareerGoals.candidates config pulse state
                      |> List.contains (CareerGoalKind.BeatRival coach)

                  Expect.isTrue (offered (record 1 (1 + config.GoalRivalDeficit) gs)) "he holds the record"
                  Expect.isFalse (offered (record 1 config.GoalRivalDeficit gs)) "one behind is not a record"

                  let losing = record 1 4 gs
                  let goal = CareerGoals.propose losing (CareerGoalKind.BeatRival coach)

                  let open' = losing |> withManager (fun m -> { m with Goals = [ goal ] })

                  Expect.isFalse (CareerGoals.isReached [] (record 1 5 open') goal) "another defeat is no closer"

                  let after = CareerGoals.daily config pulse false [] (record 2 4 open')
                  Expect.equal (after.Manager.Reached |> List.map _.Kind) [ goal.Kind ] "reached"
                  Expect.isFalse (after.Manager.Goals |> List.contains goal) "and off the list"

                  Expect.isTrue
                      (after.Chronicle.Project.Value.Moments
                       |> List.exists (fun m -> m.Kind = MomentKind.GoalReached goal.Kind))
                      "it is part of his time at the club"

                  Expect.isTrue
                      (after.Inbox
                       |> List.exists (fun m -> m.Content = InboxContent.Character(CharacterNote.GoalReached goal.Kind)))
                      "and he is told"

                  let again = CareerGoals.daily config pulse false [] after
                  Expect.equal again.Manager.Reached.Length 1 "once"

              testCase "a goal of a club he has left goes without a word and another takes its place"
              <| fun _ ->
                  let gs = world ()
                  let elsewhere = (otherClubs gs).Head.Id
                  let goal = CareerGoals.propose gs (CareerGoalKind.WinPromotion elsewhere)

                  let after =
                      gs
                      |> withManager (fun m -> { m with Goals = [ goal ] })
                      |> CareerGoals.daily config pulse true []

                  Expect.isFalse (after.Manager.Goals |> List.contains goal) "gone"
                  Expect.equal after.Manager.Goals.Length config.OpenGoals "replaced"
                  Expect.isEmpty after.Manager.Reached "not as something he did"
                  Expect.equal after.Inbox gs.Inbox "and in silence"

              testCase "a title in a new country counts countries, not titles"
              <| fun _ ->
                  let gs = world ()
                  let clubs = otherClubs gs

                  let gs =
                      { gs with
                          Clubs =
                              gs.Clubs
                              |> Map.add clubs[0].Id { clubs[0] with Nationality = "AAA" }
                              |> Map.add clubs[1].Id { clubs[1] with Nationality = "BBB" } }

                  let won (club: Club) titles =
                      { summary gs club with
                          Trophies = List.replicate titles "Cup" }

                  let goal = CareerGoals.propose gs (CareerGoalKind.TitleCountries 2)
                  Expect.isFalse (CareerGoals.isReached [] (withPast [ won clubs[0] 5 ] gs) goal) "five in one country"

                  Expect.isTrue
                      (CareerGoals.isReached [] (withPast [ won clubs[0] 1; won clubs[1] 1 ] gs) goal)
                      "one in each of two" ]

    // ---- the manager's day ---------------------------------------------------------------------------------

    let private dayTests =
        testList
            "What a day teaches"
            [ testCase
                  "a debut, a good sale, a cheap signing and a signing that grew are one deed each; ordinary ones are none"
              <| fun _ ->
                  let gs = world ()
                  let club = gs.UserClubId
                  let players = squad gs

                  let youngster, sold, cheap, grown, ordinary =
                      players[0], players[1], players[2], players[3], players[4]

                  let from = (otherClubs gs).Head.Id

                  let spell youth skill =
                      [ { Club = club
                          From = gs.CurrentDate.AddDays 1.0
                          Until = None
                          Appearances = 1
                          Goals = 0
                          Youth = youth
                          SkillAtJoin = skill } ]

                  let deal (p: Player) source target ratio =
                      { Player = p.Id
                        From = Some source
                        To = target
                        Fee =
                          Money.toFloat (Player.playerValue p.CurrentSkill) * ratio
                          |> decimal
                          |> Money.ofDecimal
                        Date = gs.CurrentDate
                        Route = TransferPath.Negotiated }

                  let first (p: Player) =
                      { Player = p.Id
                        Matches = 1
                        GoalsAfter = 0
                        GoalsInMatch = 0 }

                  let state =
                      { gs with
                          Players =
                              gs.Players
                              |> Map.add
                                  youngster.Id
                                  { youngster with
                                      History = spell true 40 }
                              |> Map.add
                                  grown.Id
                                  { grown with
                                      History = spell false (grown.CurrentSkill - config.SigningGrowth) }
                              |> Map.add
                                  ordinary.Id
                                  { ordinary with
                                      History = spell false (ordinary.CurrentSkill - config.SigningGrowth + 1) }
                          PulseQueues =
                              { gs.PulseQueues with
                                  Appearances = [ first youngster; first ordinary ]
                                  Transfers =
                                      [ deal sold club from (config.SoldWellRatio + 0.05)
                                        deal cheap from club (config.BoughtWellRatio - 0.05)
                                        deal ordinary club from 1.0
                                        { deal ordinary club from 3.0 with
                                            Route = TransferPath.ReleaseClause } ] } }

                  let after =
                      CharacterStories.daily engine pulse [ WeekStarts ] [] gs.CurrentDate state

                  let kinds =
                      after.Manager.Deeds
                      |> List.map (fun d ->
                          match d.Kind with
                          | ManagerDeedKind.DebutOfYoungster p -> "debut", p
                          | ManagerDeedKind.SoldWell(p, _) -> "sold", p
                          | ManagerDeedKind.BoughtWell(p, _) -> "bought", p
                          | ManagerDeedKind.SigningGrew p -> "grew", p
                          | other -> failtestf "unexpected %A" other)
                      |> Set.ofList

                  Expect.equal
                      kinds
                      (Set.ofList [ "debut", youngster.Id; "sold", sold.Id; "bought", cheap.Id; "grew", grown.Id ])
                      "the four and nothing else"

                  let quiet =
                      { after with
                          PulseQueues = gs.PulseQueues }

                  Expect.equal
                      (CharacterStories.daily engine pulse [ WeekStarts ] [] gs.CurrentDate quiet).Manager.Deeds
                      after.Manager.Deeds
                      "a signing proves him right once"

              testCase "a manager without a club learns nothing from what his old one does"
              <| fun _ ->
                  let gs = world ()
                  let p = (squad gs).Head

                  let state =
                      { Career.resign gs.CurrentDate gs.UserStaffId gs with
                          Players =
                              gs.Players
                              |> Map.add
                                  p.Id
                                  { p with
                                      History =
                                          [ { Club = gs.UserClubId
                                              From = gs.CurrentDate
                                              Until = None
                                              Appearances = 1
                                              Goals = 0
                                              Youth = true
                                              SkillAtJoin = 40 } ] }
                          PulseQueues =
                              { gs.PulseQueues with
                                  Appearances =
                                      [ { Player = p.Id
                                          Matches = 1
                                          GoalsAfter = 0
                                          GoalsInMatch = 0 } ] } }

                  Expect.isEmpty
                      (CharacterStories.daily engine pulse [ WeekStarts ] [] gs.CurrentDate state).Manager.Deeds
                      "nothing"

              testCase "a new career leaves the club with one head coach: the user"
              <| fun _ ->
                  let gs = world ()

                  let coaches =
                      GameState.getStaff gs.UserClubId gs |> List.filter (fun s -> s.Role = HeadCoach)

                  Expect.equal (coaches |> List.map _.Id) [ gs.UserStaffId ] "one"

                  Expect.equal
                      (GameState.headCoach gs.UserClubId gs |> Option.map _.Id)
                      (Some gs.UserStaffId)
                      "so his record, his eye and his fame are his own" ]

    let tests =
        testList "Manager character" [ abilityTests; traitTests; readerTests; standingTests; goalTests; dayTests ]
