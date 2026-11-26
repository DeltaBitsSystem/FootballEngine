namespace FootballEngine.Core.Tests.Stepper

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// The keeper slot is what shots, saves and positioning read. It must name the keeper on the pitch, and move with
/// him when a substitute replaces him, so a dismissed or replaced keeper is never read as still in goal.
module GoalkeeperSlotTests =

    let private ctx16 =
        let lineup = TestBuilders.makeLineup 0 16

        { TestBuilders.defaultCtx () with
            HomeLineup = lineup
            HomeParticipants = MatchLineupBoundary.fromLineup lineup
            AwayLineup = TestBuilders.makeLineup 100 16
            AwayParticipants = MatchLineupBoundary.fromLineup (TestBuilders.makeLineup 100 16) }

    /// Slot 11 is a bench goalkeeper in makeLineup, so it is the substitute who takes over the goal.
    let private benchKeeper = 11

    let goalkeeperSlotTests =
        testList
            "FootballEngine.Core.Stepper.GoalkeeperSlotTests"
            [ testCase "each side's keeper slot is its starting goalkeeper at kick-off" (fun _ ->
                  let world = MatchFactory.create ctx16

                  Expect.equal world.Home.GoalkeeperSlot (Some 0) "home keeper is slot 0"
                  Expect.equal world.Away.GoalkeeperSlot (Some 0) "away keeper is slot 0")

              testCase "a keeper substitution moves the keeper slot to the substitute" (fun _ ->
                  let world = MatchFactory.create ctx16
                  let outgoing = ctx16.HomeLineup.Profiles.[0].Id
                  let incoming = ctx16.HomeLineup.Profiles.[benchKeeper].Id

                  EventApply.apply
                      ctx16
                      world
                      { Tick = 3600<subtick>
                        Data = EventData.SubstitutionApplied(outgoing, incoming) }

                  Expect.equal
                      world.Home.GoalkeeperSlot
                      (Some benchKeeper)
                      "the substitute in the keeper's shirt is the keeper now")

              testCase "a sent-off keeper leaves the keeper slot empty" (fun _ ->
                  let world = MatchFactory.create ctx16
                  let keeper = ctx16.HomeLineup.Profiles.[0].Id

                  EventApply.apply
                      ctx16
                      world
                      { Tick = 3600<subtick>
                        Data = EventData.RedCardIssued keeper }

                  Expect.isNone world.Home.GoalkeeperSlot "no goalkeeper is on the pitch for the home side"
                  Expect.equal world.Away.GoalkeeperSlot (Some 0) "the away keeper is untouched") ]
