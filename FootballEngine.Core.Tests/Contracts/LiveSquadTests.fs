namespace FootballEngine.Core.Tests.Contracts

open Expecto
open FootballEngine
open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.LiveMatch
open FootballEngine.Core.Tests.Infrastructure

/// The live match read model the manager decides from, and the tactical dials the live viewer moves.
module LiveSquadTests =
    let private unwrap result =
        match result with
        | Ok value -> value
        | Error error -> failtestf "unexpected error: %A" error

    let private session () =
        let context =
            { TestBuilders.defaultCtx () with
                HomeLineup = TestBuilders.makeLineup 0 16 }

        MatchSession.create
            Scheduler.systems
            { MatchId = 9UL
              Context = context
              Seed = 9UL
              EffectiveConfig = EffectiveConfig.defaultConfig
              EngineVersion = "tests" }
            MatchRunMode.Fast
        |> unwrap

    let private sideline (team: TeamWorld) slot reason =
        team.Frame.Occupancy.[slot] <-
            OccupancyKind.Sidelined
                { Id = team.RosterIds.[slot]
                  Reason = reason }

    let private player (squad: LiveSquad) (team: TeamWorld) slot =
        squad.Players |> Array.find (fun p -> p.Id = team.RosterIds.[slot])

    /// The engine values of the dials, in the order of TacticalInstructions.all.
    let private values (t: TacticsConfig) =
        [ t.Mentality
          t.DefensiveLine
          t.PressIntensity
          t.Width
          t.Tempo
          t.Directness
          t.PressTriggerZone ]

    let tests =
        testList
            "LiveSquad"
            [ testCase "the squad reports every player's status, condition and cards from the engine state" (fun _ ->
                  let session = session ()
                  let home = session.World.Home
                  let starters = session.Input.Context.HomeLineup.StarterCount
                  sideline home 0 PlayerOutReason.Injury
                  sideline home 1 PlayerOutReason.RedCard
                  sideline home 2 PlayerOutReason.Substituted
                  sideline home 3 PlayerOutReason.InjuredReplaced
                  // The first substitute came on for the starter in slot 2.
                  home.Frame.Occupancy.[starters] <- OccupancyKind.Active starters

                  home.Substitution <-
                      { home.Substitution with
                          UsedIncoming = Set.singleton home.RosterIds.[starters] }

                  home.SubsUsed <- 1
                  home.Frame.Condition.[4] <- 0.42f
                  home.Memory.[4].Yellows <- 1

                  let squad = LiveSquad.ofTeam starters home
                  let status slot = (player squad home slot).Status

                  Expect.equal squad.Players.Length home.RosterIds.Length "every rostered player is listed"
                  Expect.equal (status 0) Injured "an injured player waits for a replacement"
                  Expect.equal (status 1) SentOff "a red card sends the player off"
                  Expect.equal (status 2) SubstitutedOff "a starter taken off is substituted"
                  Expect.equal (status 3) InjuredOff "an injured player already replaced is off"
                  Expect.equal (status 4) OnPitch "an untouched starter is on the pitch"
                  Expect.equal (status starters) OnPitch "the substitute who came on is on the pitch"
                  Expect.isTrue (player squad home starters).UsedIncoming "and cannot come on again"
                  Expect.equal (status (starters + 1)) OnBench "an unused substitute is on the bench"
                  Expect.equal (player squad home 4).Condition 0.42f "condition is the engine's"
                  Expect.equal (player squad home 4).Yellows 1 "a booking is reported"
                  Expect.equal squad.SubstitutionsUsed 1 "substitutions used are the team's count"

                  Expect.equal
                      (squad.Players |> Array.filter (fun p -> p.Status = OnPitch) |> Array.length)
                      (home.Frame.Occupancy
                       |> Array.filter (fun o ->
                           match o with
                           | OccupancyKind.Active _ -> true
                           | _ -> false)
                       |> Array.length)
                      "players on the pitch are exactly the active slots")

              testCase "a change is offered only from the pitch or an injury to an unused substitute within the limit"
              <| fun _ ->
                  let session = session ()
                  let home = session.World.Home
                  let starters = session.Input.Context.HomeLineup.StarterCount
                  sideline home 0 PlayerOutReason.Injury
                  sideline home 1 PlayerOutReason.RedCard
                  let squad = LiveSquad.ofTeam starters home
                  let id slot = home.RosterIds.[slot]

                  let change outgoing incoming =
                      { Outgoing = id outgoing
                        Incoming = id incoming }

                  Expect.isTrue (LiveSquad.canSubstitute 5 squad (change 4 starters)) "a starter for a substitute"
                  Expect.isTrue (LiveSquad.canSubstitute 5 squad (change 0 starters)) "an injured player is replaced"
                  Expect.isFalse (LiveSquad.canSubstitute 5 squad (change 1 starters)) "a sent-off player cannot be"
                  Expect.isFalse (LiveSquad.canSubstitute 5 squad (change 4 5)) "a starter cannot come on"

                  Expect.isFalse
                      (LiveSquad.canSubstitute 5 squad (change starters (starters + 1)))
                      "a bench player cannot go off"

                  Expect.isFalse
                      (LiveSquad.canSubstitute 0 squad (change 4 starters))
                      "no change once the limit is reached"

                  let used =
                      { squad with
                          Players =
                              squad.Players
                              |> Array.map (fun p ->
                                  if p.Id = id starters then
                                      { p with UsedIncoming = true }
                                  else
                                      p) }

                  Expect.isFalse (LiveSquad.canSubstitute 5 used (change 4 starters)) "a used substitute cannot return"

              testCase "the manager can replace an injured player who is waiting for his substitute" (fun _ ->
                  let session = session ()
                  let home = session.World.Home
                  let starters = session.Input.Context.HomeLineup.StarterCount
                  sideline home 0 PlayerOutReason.Injury

                  let command outgoing =
                      { EffectiveTick = 0<subtick>
                        Sequence = 1UL
                        Revision = session.Input.EffectiveConfig.Revision
                        Manager = session.Input.Context.HomeClub.Id
                        Action = RequestSubstitution(outgoing, home.RosterIds.[starters]) }

                  Expect.isOk
                      (MatchSession.receive (command home.RosterIds.[0]) session)
                      "the injured player can go off"

                  sideline home 1 PlayerOutReason.RedCard

                  Expect.isError
                      (MatchSession.receive
                          { command home.RosterIds.[1] with
                              Sequence = 2UL }
                          session)
                      "a sent-off player cannot be replaced")

              testCase "a dial moves one value of the plan to its level and leaves every other value exact" (fun _ ->
                  let plan =
                      TacticsConfig.ofInstructions "F433" TacticalInstructions.defaultInstructions
                      // Counter planning leaves plans off the dial grid; those values must survive a dial change.
                      |> fun plan ->
                          { plan with
                              Width = 0.61f
                              DefensiveLine = 37.5f }

                  for instruction in TacticalInstructions.all do
                      for level in 0 .. TacticalInstructions.MaxLevel do
                          let moved = TacticsConfig.withLevel instruction level plan

                          Expect.equal
                              (TacticsConfig.level instruction moved)
                              level
                              $"{instruction} reads back {level}"

                          // Read field by field, so the check never trusts the function under test.
                          let unchanged =
                              List.zip TacticalInstructions.all (List.zip (values plan) (values moved))
                              |> List.filter (fun (other, _) -> other <> instruction)
                              |> List.forall (fun (_, (before, after)) -> before = after)

                          Expect.isTrue unchanged $"{instruction} leaves every other dial alone"
                          Expect.equal moved.Formation plan.Formation "the formation is kept"
                          Expect.equal moved.Marking plan.Marking "marking is kept"
                          Expect.equal moved.Movement plan.Movement "movement is kept"

                  Expect.equal
                      (TacticsConfig.withLevel Instruction.Tempo 9 plan).Tempo
                      1.0f
                      "a level is held to the range"

                  Expect.equal plan.Formation "F433" "the formation is kept"

                  Expect.equal
                      (TacticsConfig.ofInstructions "F433" TacticalInstructions.defaultInstructions).DefensiveLine
                      40.0f
                      "the middle line level is 40 m, as before the live viewer used it") ]
