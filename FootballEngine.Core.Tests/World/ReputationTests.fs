namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.Core.Tests.Infrastructure
open FootballEngine.World
open FootballEngine.World.Phases
open FootballEngine.World.Pulse

/// Reputation that moves with results and awards, boards that judge by expectation, and administration for clubs that
/// stay insolvent at a month end.
module ReputationTests =

    let private config = WorldEngineConfig.defaults
    let private reputation = config.Reputation
    let private pulse = WorldPulseConfig.defaults
    let private firstDay = WorldGenerationTests.startDate.Date

    /// The shipped test world's leagues are small, so a case that needs a deep table gets its top league rebuilt with
    /// twenty clubs. One real club (the first that is not the user's, so it keeps its head coach) is the top of the table;
    /// the other nineteen are clones without staff, with reputations spread below it.
    let private deepLeague (gs: GameState) : GameState =
        let comp =
            gs.Competitions
            |> Map.values
            |> Seq.filter (fun c ->
                match c.Type with
                | NationalLeague(LeagueLevel 0, _) -> true
                | _ -> false)
            |> Seq.maxBy _.ClubIds.Length

        let real =
            comp.ClubIds
            |> List.find (fun id -> id <> gs.UserClubId)
            |> fun id -> gs.Clubs[id]

        let top =
            { real with
                Reputation = 9000
                Board = { Patience = 50; Ambition = 50 } }

        let clones =
            [ for i in 1..19 ->
                  let id = 800_000 + i

                  id,
                  { real with
                      Id = (ClubId id)
                      Name = $"Club {i}"
                      Reputation = 9000 - i * 400
                      Squad = []
                      StaffIds = []
                      Board = { Patience = 50; Ambition = 50 } } ]

        { gs with
            Clubs =
                clones
                |> List.fold (fun m (id, c) -> Map.add (ClubId id) c m) (Map.add top.Id top gs.Clubs)
            Competitions =
                gs.Competitions
                |> Map.add
                    comp.Id
                    { comp with
                        ClubIds = top.Id :: (clones |> List.map (fst >> ClubId))
                        Standings = Map.empty } }

    let private generated () =
        WorldGenerationTests.generate 0xC02UL [] |> deepLeague

    /// The largest top-division league, so a case can name the eleventh of its clubs.
    let private topLeague (gs: GameState) : Competition =
        gs.Competitions
        |> Map.values
        |> Seq.filter (fun c ->
            match c.Type with
            | NationalLeague(LeagueLevel 0, _) -> true
            | _ -> false)
        |> Seq.maxBy _.ClubIds.Length

    /// A finished table in the given order: every club has played a full season, the first has the most points.
    let private table (order: ClubId list) (comp: Competition) : Competition =
        let standings =
            order
            |> List.mapi (fun i id ->
                id,
                { ClubId = id
                  Played = 38
                  Won = 0
                  Drawn = 0
                  Lost = 0
                  GoalsFor = 0
                  GoalsAgainst = 0
                  Points = 200 - i * 3 })
            |> Map.ofList

        { comp with Standings = standings }

    let private withTable (leagueId: CompetitionId) (order: ClubId list) (gs: GameState) : GameState =
        { gs with
            Competitions = gs.Competitions |> Map.add leagueId (table order gs.Competitions[leagueId]) }

    let private setClub (id: ClubId) (f: Club -> Club) (gs: GameState) : GameState =
        { gs with
            Clubs = gs.Clubs |> Map.add id (f gs.Clubs[id]) }

    let private noRecord: SeasonRecord =
        { Season = 2034
          CompetitionIds = []
          Winners = []
          Promoted = []
          Relegated = []
          CompletedOn = firstDay }

    let private clubRepOf (id: ClubId) (gs: GameState) = gs.Clubs[id].Reputation

    /// Ranks the league's clubs by reputation, so a test can name the club that finishes where its reputation does not.
    let private expectedOrderOf (gs: GameState) (comp: Competition) =
        Reputation.expectedOrder gs.Clubs comp.ClubIds

    let private clubRepChanged (before: GameState) (after: GameState) (id: ClubId) =
        clubRepOf id before <> clubRepOf id after

    // ---- club reputation at the roll ---------------------------------------------------------------------

    let private clubTests =
        testList
            "club reputation"
            [ testCase "a club that finishes ten places above its reputation rank gains"
              <| fun _ ->
                  let gs = generated ()
                  let comp = topLeague gs
                  let order = expectedOrderOf gs comp
                  let climber = order[10]

                  // The climber takes the title from rank eleven; every other club keeps its expected order.
                  let finishing = climber :: (order |> List.filter ((<>) climber))
                  let played = withTable comp.Id finishing gs

                  let after = Reputation.applyClubs reputation played noRecord played

                  // Rank beaten is 10 and the title adds 400, so the gain is far above the reversion's pull.
                  let gain = clubRepOf climber after - clubRepOf climber played
                  Expect.isGreaterThan gain 600 "ten places of over-performance and a title"

              testCase "a relegated club loses, and a club that collapses loses more than one that drops a place"
              <| fun _ ->
                  let gs = generated ()
                  let comp = topLeague gs
                  let order = expectedOrderOf gs comp
                  let faller = order[0]
                  let last = order |> List.rev |> List.head

                  let finishing = (order |> List.filter ((<>) faller)) @ [ faller ]
                  let played = withTable comp.Id finishing gs
                  let record = { noRecord with Relegated = [ faller ] }
                  let after = Reputation.applyClubs reputation played record played

                  Expect.isLessThan (clubRepOf faller after) (clubRepOf faller played) "relegation costs reputation"

                  let collapse =
                      Reputation.seasonDelta reputation 0 9000 (-(order.Length - 1)) 0 false false

                  let slip = Reputation.seasonDelta reputation 0 9000 (-1) 0 false false
                  Expect.isLessThan collapse slip "a collapse costs more than a one-place slip"
                  Expect.notEqual last faller "the two clubs are different"

              testCase "a relegation penalty is bounded by its config value, the rest of the delta being reversion"
              <| fun _ ->
                  let delta = Reputation.seasonDelta reputation 0 6000 0 0 false true
                  Expect.equal delta (-reputation.RelegationPenalty) "at the level anchor only the penalty remains"

              testCase "mean reversion pulls an outlier toward its level anchor over twenty seasons without results"
              <| fun _ ->
                  let step level rep =
                      rep + Reputation.seasonDelta reputation level rep 0 0 false false

                  let run level start =
                      List.init 20 id |> List.fold (fun rep _ -> step level rep) start

                  let high = run 0 9500
                  let anchorHigh = Reputation.anchorOf reputation 0

                  Expect.isLessThan
                      (abs (high - anchorHigh))
                      (abs (9500 - anchorHigh) / 2)
                      "high outlier pulled in half"

                  Expect.isGreaterThan high anchorHigh "still above the anchor: reversion is slow, not instant"

                  let low = run 2 800
                  let anchorLow = Reputation.anchorOf reputation 2
                  Expect.isGreaterThan low 800 "low outlier rises"
                  Expect.isLessThan (abs (low - anchorLow)) (abs (800 - anchorLow)) "and comes nearer its anchor"

              testCase "a club outside every league is pulled by the last anchor, never by a rank"
              <| fun _ ->
                  let gs = generated ()
                  let outsider = gs.Clubs |> Map.toSeq |> Seq.head |> fst
                  let stripped = { gs with Competitions = Map.empty }

                  let after = Reputation.applyClubs reputation stripped noRecord stripped
                  let anchor = Reputation.anchorOf reputation Int32.MaxValue
                  let before = clubRepOf outsider stripped

                  let expected =
                      before
                      + int (
                          Math.Round(reputation.MeanReversion * float (anchor - before), MidpointRounding.AwayFromZero)
                      )

                  Expect.equal
                      (clubRepOf outsider after)
                      (Math.Clamp(expected, reputation.MinClubReputation, reputation.MaxClubReputation))
                      "last anchor" ]

    // ---- player reputation -------------------------------------------------------------------------------

    let private playerTests =
        testList
            "player reputation"
            [ testCase "a player with an award season gains more than an identical player without one"
              <| fun _ ->
                  let gs = generated ()
                  let ids = gs.Players |> Map.toList |> List.map fst |> List.truncate 2
                  let a, b = ids[0], ids[1]

                  let same (gs: GameState) =
                      gs.Players
                      |> Map.map (fun id p ->
                          if id = a || id = b then
                              { p with
                                  CurrentSkill = 80
                                  Reputation = 300
                                  Affiliation = FreeAgent }
                          else
                              p)

                  let level = { gs with Players = same gs }

                  let after = Reputation.applyPlayers reputation Map.empty (Map.ofList [ a, 1 ]) level

                  let withAward = after.Players[a].Reputation
                  let withoutAward = after.Players[b].Reputation
                  Expect.isGreaterThan withAward withoutAward "the award adds to the target"

                  // Targets: skill 80 gives 400, and the award adds 300. Blend 0.35 from reputation 300 toward each target.
                  Expect.equal withAward (300 + int (Math.Round(0.35 * float (400 + 300 - 300)))) "award target 700"
                  Expect.equal withoutAward 335 "skill target 400 only"

              testCase "appearances and goals add to a player's target"
              <| fun _ ->
                  let target = Reputation.playerTarget reputation 80 30 10 0
                  Expect.equal target (5 * 80 + 2 * 30 + 6 * 10) "skill, appearances and goals"
                  Expect.isGreaterThan (Reputation.playerTarget reputation 80 30 10 1) target "an award adds to it" ]

    // ---- boards ------------------------------------------------------------------------------------------

    let private objectiveTests =
        testList
            "board objectives"
            [ testCase "the biggest club of a league gets a title objective with ambition 60 and a top-four one with 20"
              <| fun _ ->
                  let gs = generated ()
                  let comp = topLeague gs
                  let biggest = expectedOrderOf gs comp |> List.head

                  let ambitious =
                      setClub
                          biggest
                          (fun c ->
                              { c with
                                  Board = { c.Board with Ambition = 60 } })
                          gs

                  let set = Reputation.setObjectives config.Board ambitious

                  Expect.equal
                      set.Clubs[biggest].BoardObjective
                      (LeagueObjective WinLeague)
                      "ambition 60 wins the title"

                  Expect.equal set.Clubs[biggest].ObjectiveExpectedRank 1 "the expectation is recorded"

                  let modest =
                      setClub
                          biggest
                          (fun c ->
                              { c with
                                  Board = { c.Board with Ambition = 20 } })
                          gs

                  let set2 = Reputation.setObjectives config.Board modest

                  Expect.equal
                      set2.Clubs[biggest].BoardObjective
                      (LeagueObjective TopFour)
                      "ambition 20 aims at the top four"

              testCase "a title is never the objective of a club that is not expected to win the league"
              <| fun _ ->
                  let ambitious = { config.Board with AmbitionLift = 10 }

                  for rank in [ 2; 3; 4 ] do
                      Expect.notEqual
                          (Reputation.objectiveFor ambitious 0 3 20 rank 100)
                          (LeagueObjective WinLeague)
                          $"rank {rank} cannot be a title objective"

              testCase "ambition lifts or lowers one step, and the gate keeps a title out of low ambition"
              <| fun _ ->
                  let board = config.Board

                  let at rank ambition =
                      Reputation.objectiveFor board 0 3 20 rank ambition

                  // Rank six of twenty is in the top half; a lift reaches the top four, a lowering the mid-table.
                  Expect.equal (at 6 board.AmbitionLift) (LeagueObjective TopFour) "lift from the top half"
                  Expect.equal (at 6 board.AmbitionLower) (LeagueObjective MidTable) "lowered from the top half"
                  Expect.equal (at 1 40) (LeagueObjective TopFour) "rank one without the gate is a top-four aim"

              testCase "a lower division club expected to finish near the promotion line is set for promotion"
              <| fun _ ->
                  Expect.equal
                      (Reputation.objectiveFor config.Board 1 3 20 4 50)
                      BoardObjective.Promotion
                      "rank four with three promotion places is inside the margin"

                  Expect.equal
                      (Reputation.objectiveFor config.Board 1 3 20 12 50)
                      (LeagueObjective MidTable)
                      "rank twelve of twenty is mid-table"

              testCase "the objective is set from expectation, not from last season's table"
              <| fun _ ->
                  let gs = generated ()
                  let comp = topLeague gs
                  let order = expectedOrderOf gs comp
                  let strong = order[0]
                  // The strongest club finished last last season; its expectation still sets the new objective.
                  let lastSeason = withTable comp.Id (List.rev order) gs
                  let set = Reputation.setObjectives config.Board lastSeason
                  Expect.equal set.Clubs[strong].ObjectiveExpectedRank 1 "expectation, not the table" ]

    // ---- patience ----------------------------------------------------------------------------------------

    let private patienceTests =
        testList
            "board patience"
            [ testCase "patience moves the sacking line and the games a board waits, centred on 50"
              <| fun _ ->
                  let gs = generated ()
                  let club = gs.Clubs |> Map.toList |> List.head |> snd

                  let withPatience p =
                      { club with
                          Board = { club.Board with Patience = p } }

                  Expect.equal
                      (Pressure.sackLine BoardConfig.defaults pulse (withPatience 50))
                      pulse.SackThreshold
                      "neutral line"

                  Expect.equal
                      (Pressure.sackLine BoardConfig.defaults pulse (withPatience 100))
                      (pulse.SackThreshold - 10)
                      "patient line lower"

                  Expect.equal
                      (Pressure.sackLine BoardConfig.defaults pulse (withPatience 0))
                      (pulse.SackThreshold + 10)
                      "demanding line higher"

                  Expect.equal
                      (Pressure.matchesBeforeSack BoardConfig.defaults pulse (withPatience 50))
                      pulse.MinMatchesBeforeSack
                      "neutral wait"

                  Expect.isGreaterThan
                      (Pressure.matchesBeforeSack BoardConfig.defaults pulse (withPatience 100))
                      (Pressure.matchesBeforeSack BoardConfig.defaults pulse (withPatience 0))
                      "patient waits longer"

                  Expect.equal
                      (Pressure.ultimatumLine BoardConfig.defaults pulse (withPatience 100))
                      (pulse.UltimatumThreshold - 10)
                      "the user's ultimatum line moves with patience too"

              testCase "in the same losing sequence a patient board sacks later than a demanding one"
              <| fun _ ->
                  let gs0 = generated ()
                  let comp = topLeague gs0
                  let order = expectedOrderOf gs0 comp
                  let strong = order |> List.find (fun id -> id <> gs0.UserClubId)

                  let weak =
                      order |> List.rev |> List.find (fun id -> id <> gs0.UserClubId && id <> strong)

                  let neutral =
                      setClub
                          strong
                          (fun c ->
                              { c with
                                  Board = { Patience = 50; Ambition = 50 } })
                          gs0

                  let withPatience p =
                      neutral
                      |> setClub strong (fun c ->
                          { c with
                              Board = { c.Board with Patience = p } })

                  let coach (gs: GameState) =
                      GameState.headCoach strong gs |> Option.map _.Id

                  // The same defeats, one more each step: the first step at which the club's coach is replaced.
                  let sackedAt (start: GameState) =
                      [ 1..40 ]
                      |> List.tryFind (fun k ->
                          let fixtures =
                              [ for i in 0 .. k - 1 ->
                                    910_000 + i,
                                    { Id = MatchId(910_000 + i)
                                      CompetitionId = comp.Id
                                      Round = None
                                      HomeClubId = strong
                                      AwayClubId = weak
                                      ScheduledDate = firstDay.AddDays(float (i + 1))
                                      Played = true
                                      HomeScore = Some 0
                                      AwayScore = Some 3
                                      Events = []
                                      Review = None
                                      Plans = None } ]

                          let withMatches =
                              { start with
                                  Competitions =
                                      start.Competitions
                                      |> Map.add
                                          comp.Id
                                          { start.Competitions[comp.Id] with
                                              Fixtures =
                                                  fixtures
                                                  |> List.fold (fun m (id, f) -> Map.add (MatchId id) f m) Map.empty } }

                          let after = PulseRun.runWith [] pulse (firstDay.AddDays(float (k + 1))) withMatches

                          coach after <> coach start)

                  let patient = sackedAt (withPatience 100)
                  let demanding = sackedAt (withPatience 0)

                  Expect.isSome patient "the patient board eventually sacks"
                  Expect.isSome demanding "the demanding board sacks"
                  Expect.isGreaterThan patient.Value demanding.Value "patience delays the sacking" ]

    // ---- administration ----------------------------------------------------------------------------------

    let private month = DateTime(2034, 10, 31)

    /// Strips every club's cash below the insolvency line and sets the club's money to `cash`.
    let private setCash (clubId: ClubId) (cash: Money) (gs: GameState) =
        setClub
            clubId
            (fun c ->
                { c with
                    Finance = { c.Finance with Cash = cash } })
            gs

    let private aiClub (gs: GameState) =
        gs.Clubs
        |> Map.toList
        |> List.map fst
        |> List.find (fun id -> id <> gs.UserClubId)

    let private insolventCash (gs: GameState) (clubId: ClubId) : Money =
        -(decimal config.InsolvencyWageYears * Administration.annualBill gs clubId)
        - 1m<eur>

    let private administrationTests =
        testList
            "administration"
            [ testCase
                  "an insolvent club at a month end enters administration once, loses points, and is solvent after the takeover"
              <| fun _ ->
                  let gs0 = generated ()
                  let clubId = aiClub gs0

                  let inLeague =
                      gs0.Competitions.Values
                      |> Seq.exists (fun c ->
                          List.contains clubId c.ClubIds
                          && (match c.Type with
                              | NationalLeague _ -> true
                              | _ -> false))

                  let standingPoints (gs: GameState) =
                      gs.Competitions.Values
                      |> Seq.collect (fun c -> c.Standings.Values)
                      |> Seq.filter (fun st -> st.ClubId = clubId)
                      |> Seq.sumBy _.Points

                  let insolvent = setCash clubId (insolventCash gs0 clubId) gs0
                  let atMonthEnd = { insolvent with CurrentDate = month }

                  Expect.isTrue
                      (Administration.isInsolvent config atMonthEnd clubId atMonthEnd.Clubs[clubId])
                      "insolvent before"

                  let entered = Administration.apply config pulse atMonthEnd
                  let club = entered.Clubs[clubId]

                  Expect.equal club.LastAdministration (Some month) "the club entered administration"

                  Expect.isFalse
                      (Administration.isInsolvent config entered clubId club)
                      "the takeover restored solvency"

                  Expect.isGreaterThanOrEqual
                      club.Finance.Cash
                      club.Finance.BoardPolicy.MinimumCashReserve
                      "reserve restored"

                  Expect.equal club.BoardConfidence pulse.InitialBoardConfidence "board confidence reset"
                  Expect.equal club.ManagerSince (Some month) "the coach's job security restarts"

                  let docked =
                      if inLeague then
                          -config.Board.AdministrationPointDeduction
                      else
                          0

                  Expect.equal (standingPoints entered) docked "points docked in the open table"

                  // The next month end, still insolvent, is inside the cooldown of the same season.
                  let nextMonthEnd = DateTime(2034, 11, 30)

                  let again =
                      setCash
                          clubId
                          (insolventCash entered clubId)
                          { entered with
                              CurrentDate = nextMonthEnd }

                  let second = Administration.apply config pulse again

                  Expect.equal
                      second.Clubs[clubId].LastAdministration
                      (Some month)
                      "not entered again inside the cooldown"

                  Expect.equal (standingPoints second) docked "points docked once"

              testCase "a strained club, below zero but above the insolvency line, does not enter administration"
              <| fun _ ->
                  let gs0 = generated ()
                  let clubId = aiClub gs0
                  let strained = setCash clubId -1m<eur> { gs0 with CurrentDate = month }
                  let after = Administration.apply config pulse strained
                  Expect.isNone after.Clubs[clubId].LastAdministration "strained is not insolvent"

                  Expect.isFalse
                      (Administration.isInsolvent config after clubId after.Clubs[clubId])
                      "still above the line"

              testCase "administration caps the wage bill and cuts contracts above the wage ceiling"
              <| fun _ ->
                  let gs0 = generated ()
                  let clubId = aiClub gs0

                  let player =
                      gs0.Players.Values
                      |> Seq.find (fun p ->
                          match p.Affiliation with
                          | Contracted(c, _) -> c = clubId
                          | _ -> false)

                  let contract =
                      match player.Affiliation with
                      | Contracted(_, c) -> c
                      | _ -> failtest "the chosen player is under contract"

                  let ceiling =
                      decimal config.Board.AdministrationWageCeiling
                      * Wages.at gs0.Clubs[clubId] player.CurrentSkill

                  let overpaid =
                      { gs0 with
                          Players =
                              gs0.Players
                              |> Map.add
                                  player.Id
                                  { player with
                                      Affiliation = Contracted(clubId, { contract with Salary = ceiling * 5m }) } }

                  let insolvent =
                      setCash clubId (insolventCash overpaid clubId) { overpaid with CurrentDate = month }

                  let after = Administration.apply config pulse insolvent

                  match after.Players[player.Id].Affiliation with
                  | Contracted(_, contract) ->
                      Expect.equal contract.Salary ceiling "salary cut to the ceiling"

                      Expect.equal
                          after.Players[player.Id].Mood.Unrest
                          (Some UnrestReason.ContractStalled)
                          "cut player has a grievance"
                  | _ -> failtest "the player stays under contract"

              testCase "an administered club below the squad floor signs back up to it with no wage room"
              <| fun _ ->
                  let gs0 = generated ()
                  let clubId = aiClub gs0
                  let squad = GameState.getSquad clubId gs0
                  let kept = squad |> List.truncate 16
                  let released = squad |> List.skip 16

                  let trimmed =
                      { gs0 with
                          Players =
                              released
                              |> List.fold
                                  (fun m p ->
                                      Map.add
                                          p.Id
                                          { p with
                                              Affiliation = FreeAgent
                                              Status = Available }
                                          m)
                                  gs0.Players
                          Clubs =
                              gs0.Clubs
                              |> Map.map (fun id c ->
                                  if id = clubId then
                                      { c with Squad = kept |> List.map _.Id }
                                  else
                                      c) }

                  let insolvent =
                      setCash clubId (insolventCash trimmed clubId) { trimmed with CurrentDate = month }

                  let administered = Administration.apply config pulse insolvent
                  Expect.isSome administered.Clubs[clubId].LastAdministration "the club is in administration"

                  // No wage room: the budget is gone, so only the squad floor can bring in players.
                  let noRoom =
                      { administered with
                          Clubs =
                              administered.Clubs
                              |> Map.map (fun id c ->
                                  if id = clubId then
                                      { c with
                                          Finance =
                                              { c.Finance with
                                                  WageBudget = 0m<eur>
                                                  WageCommitment = 5_000_000m<eur> } }
                                  else
                                      c) }

                  let monday =
                      [ 0..13 ]
                      |> List.map (fun i -> DateTime(2034, 11, 1).AddDays(float i))
                      |> List.find (fun d -> d.DayOfWeek = DayOfWeek.Monday)

                  let onMonday = { noRoom with CurrentDate = monday }
                  let after = SquadUpkeep.run (WorldTestContext.withEngine config onMonday) onMonday

                  Expect.isGreaterThanOrEqual
                      (GameState.getSquad clubId after).Length
                      config.MinSquad
                      "signed to the floor"

              testCase "the administration threshold is the one the world invariants report"
              <| fun _ ->
                  let gs0 = generated ()
                  let clubId = aiClub gs0
                  let insolvent = setCash clubId (insolventCash gs0 clubId) gs0

                  let invariant =
                      WorldInvariants.check config insolvent
                      |> List.exists (fun v -> v.Code = "INSOLVENT" && v.Entity = $"club:{int clubId}")

                  Expect.equal
                      (Administration.isInsolvent config insolvent clubId insolvent.Clubs[clubId])
                      invariant
                      "same line" ]

    // ---- configuration -----------------------------------------------------------------------------------

    let private configTests =
        testList
            "reputation configuration"
            [ testCase "the shipped reputation and board configuration validates"
              <| fun _ -> Expect.isEmpty (WorldEngineConfig.validate config) "valid world engine"

              testCase "generated boards stay on the 0..100 scale and are the same in every generation of a seed"
              <| fun _ ->
                  let a = generated ()
                  let b = generated ()

                  for club in a.Clubs.Values do
                      Expect.isTrue (club.Board.Patience >= 0 && club.Board.Patience <= 100) "patience range"
                      Expect.isTrue (club.Board.Ambition >= 0 && club.Board.Ambition <= 100) "ambition range"
                      Expect.equal club.Board b.Clubs[club.Id].Board "stable across generations"

              testCase "reputation of a club stays inside the club bounds after a roll"
              <| fun _ ->
                  let gs = generated ()
                  let after = Reputation.applyClubs reputation gs noRecord gs

                  for club in after.Clubs.Values do
                      Expect.isTrue
                          (club.Reputation >= reputation.MinClubReputation
                           && club.Reputation <= reputation.MaxClubReputation)
                          "club bounds" ]

    let tests =
        testList
            "reputation"
            [ clubTests
              playerTests
              objectiveTests
              patienceTests
              administrationTests
              configTests ]
