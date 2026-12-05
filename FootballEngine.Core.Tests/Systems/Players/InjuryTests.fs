namespace FootballEngine.Core.Tests.Systems.Players

open FootballEngine

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// A fair challenge can end a player's match: play stops for him (Law 5), the bench replaces him, and the game
/// restarts with a dropped ball (Law 8.2) because nobody committed an offence.
module InjuryTests =

    let private unwrap result =
        match result with
        | Ok value -> value
        | Error error -> failtestf "unexpected error: %A" error

    let private session (seed: uint64) (chance: float) =
        let defaults = TestBuilders.defaultCtx ()

        let balance =
            { defaults.Config with
                Contact =
                    { defaults.Config.Contact with
                        FallInjuryChance = chance } }

        let input =
            { MatchId = seed
              // Seven on each bench, so a replacement is always possible within the substitution limit.
              Context =
                { defaults with
                    Config = balance
                    HomeLineup = TestBuilders.makeLineup 0 18
                    AwayLineup = TestBuilders.makeLineup 100 18 }
              Seed = seed
              EffectiveConfig = EffectiveConfig.fromBalance balance |> unwrap
              EngineVersion = "tests" }

        MatchSession.create Scheduler.systems input MatchRunMode.Fast |> unwrap

    let private playFor (minutes: int) (session: MatchSession) =
        let limit = minutes * 60 * 40 * 1<subtick>

        while session.World.State.Flow <> MatchFlow.MatchEnded
              && session.World.State.Tick < limit do
            MatchSession.advanceTo (session.World.State.Tick + 400<subtick>) session
            |> unwrap
            |> ignore

        List.ofSeq session.Events

    /// A session at the first injury of the first seed that produces one in `minutes`. An injury needs a fair fall
    /// against an opponent, which a given seed may not produce; the tests judge what follows the injury.
    let private injuredSession (minutes: int) =
        let limit = minutes * 60 * 40 * 1<subtick>

        let injured (session: MatchSession) =
            session.Events
            |> Seq.exists (fun ev ->
                match ev.Data with
                | EventData.Injury _ -> true
                | _ -> false)

        [ 9UL; 26UL; 41UL ]
        |> List.tryPick (fun seed ->
            let session = session seed 1.0

            while not (injured session)
                  && session.World.State.Flow <> MatchFlow.MatchEnded
                  && session.World.State.Tick < limit do
                MatchSession.advanceTo (session.World.State.Tick + 40<subtick>) session
                |> unwrap
                |> ignore

            if injured session then Some session else None)

    /// The seed, tick and player of the first major injury in `minutes` of any test seed whose events satisfy
    /// `accept`, for a test that judges one kind of injury; the test replays the seed to it.
    let private injuryWhere (minutes: int) (accept: MatchEvent list -> int<subtick> -> PlayerId -> bool) =
        [ 9UL; 26UL; 41UL ]
        |> List.tryPick (fun seed ->
            let mutable events = []
            let session = session seed 1.0
            let limit = minutes * 60 * 40 * 1<subtick>

            while session.World.State.Flow <> MatchFlow.MatchEnded
                  && session.World.State.Tick < limit do
                MatchSession.advanceTo (session.World.State.Tick + 400<subtick>) session
                |> unwrap
                |> ignore

            events <- List.ofSeq session.Events

            events
            |> List.tryPick (fun ev ->
                match ev.Data with
                | EventData.Injury(pid, severity) when severity >= 3 && accept events ev.Tick pid ->
                    Some(seed, ev.Tick, pid)
                | _ -> None))

    /// Whether `pid` committed a foul on `tick`: hurt in his own foul, he is followed by the free kick.
    let private committedFoul (events: MatchEvent list) (tick: int<subtick>) (pid: PlayerId) =
        events
        |> List.exists (fun ev ->
            ev.Tick = tick
            && match ev.Data with
               | EventData.Foul(fouler, _, _, _, _) -> fouler = pid
               | _ -> false)

    let private injuries (events: MatchEvent list) =
        events
        |> List.choose (fun ev ->
            match ev.Data with
            | EventData.Injury(pid, severity) -> Some(ev.Tick, pid, severity)
            | _ -> None)

    let tests =
        testList
            "FootballEngine.Core.Systems.Players.InjuryTests"
            [ testCase
                  "an injury follows a fair fall, stops play, is replaced and restarts with a dropped ball"
                  (fun _ ->
                      // A player hurt committing a foul restarts play with the free kick; that case has its own test.
                      let seed, injuryTick =
                          match injuryWhere 90 (fun events tick pid -> not (committedFoul events tick pid)) with
                          | Some(seed, tick, _) -> seed, tick
                          | None -> failtest "a certain injury on every fair fall produced none without a foul"

                      let session = session seed 1.0
                      let events = playFor 90 session

                      match injuries events |> List.filter (fun (tick, _, _) -> tick >= injuryTick) with
                      | [] -> failtest "the replayed seed has the injury"
                      | (tick, pid, severity) :: _ ->
                          let ctx = session.Input.Context

                          let fellFairly =
                              events
                              |> List.exists (fun ev ->
                                  ev.Tick = tick && ev.Data = EventData.PlayerDown(pid, ValueNone))

                          Expect.isTrue fellFairly "the injured player went down without a foul on the same tick"
                          Expect.isTrue (severity = 3 || severity = 4) "an injury that ends a match is major or severe"

                          let side =
                              match MatchWorld.sideOfPlayer ctx pid with
                              | ValueSome side -> side
                              | ValueNone -> failtest "the injured player belongs to a side"

                          let slot =
                              match MatchWorld.slotOf ctx side pid with
                              | ValueSome slot -> slot
                              | ValueNone -> failtest "the injured player has a slot"

                          Expect.notEqual
                              (MatchWorld.profileOf ctx side slot).Role
                              SlotRole.Goalkeeper
                              "keepers are not injured by falls"

                          let after = events |> List.filter (fun ev -> ev.Tick > tick)

                          let dropped =
                              after
                              |> List.tryPick (fun ev ->
                                  match ev.Data with
                                  | EventData.SetPieceAt(SetPieceKind.DroppedBall, _, _, _) -> Some ev.Tick
                                  | _ -> None)

                          let pause =
                              SimulationClock.secondsToSubTicks
                                  SimulationClock.defaultClock
                                  ctx.Config.Match.InjuryPauseDuration

                          match dropped with
                          | Some at ->
                              Expect.isGreaterThanOrEqual (at - tick) pause "the dropped ball waits for the pause"
                          | None -> failtest "play stopped for the injury never restarted with a dropped ball"

                          let replaced =
                              after
                              |> List.exists (fun ev ->
                                  match ev.Data with
                                  | EventData.SubstitutionApplied(out, _) -> out = pid
                                  | _ -> false)

                          Expect.isTrue replaced "the bench replaced the injured player"

                          let fouled =
                              events
                              |> List.exists (fun ev ->
                                  ev.Tick = tick
                                  && match ev.Data with
                                     | EventData.Foul(_, victim, _, _, _) -> victim = pid
                                     | _ -> false)

                          Expect.isFalse fouled "no foul is called for the challenge that injured him")

              testCase "a player hurt committing a foul stays down for the pause, then the free kick is taken" (fun _ ->
                  // The foul's free kick and his injury land on the same tick; the kick must wait for the pause
                  // instead of restarting play over the man on the ground, and the pause must end with it rather
                  // than with a dropped ball.
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  let fouler = ctx.HomeLineup.Profiles.[4].Id
                  let tick = world.State.Tick
                  Expect.equal world.State.Flow MatchFlow.Live "play is live when he fouls"

                  EventApply.apply
                      ctx
                      world
                      { Tick = tick
                        Data = EventData.Injury(fouler, 3) }

                  EventApply.apply
                      ctx
                      world
                      { Tick = tick
                        Data = EventData.SetPieceAt(SetPieceKind.FreeKick, ClubSide.Away, 10.0<meter>, 5.0<meter>) }

                  // A ball that rolls out during the stoppage was already dead: the first award stands.
                  EventApply.apply
                      ctx
                      world
                      { Tick = tick
                        Data = EventData.SetPieceAt(SetPieceKind.ThrowIn, ClubSide.Home, 0.0<meter>, 34.0<meter>) }

                  match world.State.Flow with
                  | MatchFlow.InjuryPause(remaining, down, ValueSome awarded) ->
                      Expect.isGreaterThan remaining 0<tickDelta> "the pause is running"
                      Expect.equal down (ValueSome fouler) "the pause is for him"
                      Expect.equal awarded.Kind SetPieceKind.FreeKick "the free kick waits for the pause"
                      Expect.equal awarded.Side ClubSide.Away "for the side he fouled"
                      Expect.equal (awarded.X, awarded.Y) (10.0<meter>, 5.0<meter>) "where he fouled"

                      let _, events =
                          Flow.tick
                              SimulationClock.defaultClock
                              ctx
                              world
                              tick
                              (MatchFlow.InjuryPause(1<tickDelta>, down, ValueSome awarded))

                      match events with
                      | [ { Data = EventData.SetPieceAt(SetPieceKind.FreeKick, ClubSide.Away, x, y) } ] ->
                          Expect.equal (x, y) (10.0<meter>, 5.0<meter>) "the free kick is taken where it was given"
                      | other -> failtestf "the pause ends with the free kick, not %A" other
                  | other -> failtestf "play is held for the injury with the free kick awarded, not %A" other)

              testCase "the injured player stays down where he fell until play restarts, then leaves" (fun _ ->
                  let seed, injuryTick =
                      match injuryWhere 90 (fun events tick pid -> not (committedFoul events tick pid)) with
                      | Some(seed, tick, _) -> seed, tick
                      | None -> failtest "no injury without a foul"

                  let session = session seed 1.0

                  let injuryOf () =
                      session.Events
                      |> Seq.tryPick (fun ev ->
                          match ev.Data with
                          | EventData.Injury(pid, _) when ev.Tick = injuryTick -> Some(ev.Tick, pid)
                          | _ -> None)

                  while (injuryOf ()).IsNone && session.World.State.Tick <= injuryTick + 400<subtick> do
                      MatchSession.advanceTo (session.World.State.Tick + 1<subtick>) session
                      |> unwrap
                      |> ignore

                  match injuryOf () with
                  | None -> failtest "no injury"
                  | Some(tick, pid) ->
                      let ctx = session.Input.Context
                      let side = MatchWorld.sideOfPlayer ctx pid |> ValueOption.defaultValue ClubSide.Home
                      let slot = MatchWorld.slotOf ctx side pid |> ValueOption.defaultValue -1

                      let frame () =
                          (MatchWorld.team session.World side).Frame

                      let active () =
                          match (frame ()).Occupancy.[slot] with
                          | OccupancyKind.Active _ -> true
                          | OccupancyKind.Sidelined _ -> false

                      let pause =
                          SimulationClock.secondsToSubTicks
                              SimulationClock.defaultClock
                              ctx.Config.Match.InjuryPauseDuration

                      MatchSession.advanceTo (tick + pause / 2) session |> unwrap |> ignore

                      match session.World.State.Flow with
                      | MatchFlow.InjuryPause(_, down, _) -> Expect.equal down (ValueSome pid) "the pause is for him"
                      | other -> failtestf "play is stopped for the injury, not %A" other

                      Expect.isTrue (active ()) "he is still on the pitch during the stoppage"

                      Expect.equal
                          (frame ()).ContactState.[slot].Status
                          BodyContactStatus.BodyFalling
                          "he is lying where he fell"

                      MatchSession.advanceTo (tick + pause + 40<subtick>) session |> unwrap |> ignore

                      let dropped =
                          session.Events
                          |> Seq.exists (fun ev ->
                              ev.Tick > tick
                              && match ev.Data with
                                 | EventData.SetPieceAt(SetPieceKind.DroppedBall, _, _, _) -> true
                                 | _ -> false)

                      Expect.isTrue dropped "play restarted with a dropped ball"
                      Expect.isFalse (active ()) "he is carried off as play restarts")

              testCase "nobody stands on an injured player while he lies on the pitch" (fun _ ->
                  // A player braking onto the edge of the clearance may overrun it by a stride's fraction, and one
                  // running past may brush it; staying there for a second sample is standing on him.
                  let clear =
                      float (TestBuilders.defaultCtx ()).Config.Movement.DownedBodyClearance - 0.3

                  let mutable lingering = []
                  let mutable observed = 0

                  for seed in [ 9UL; 26UL; 41UL ] do
                      let session = session seed 1.0
                      let ctx = session.Input.Context

                      let pause =
                          SimulationClock.secondsToSubTicks
                              SimulationClock.defaultClock
                              ctx.Config.Match.InjuryPauseDuration

                      // Players near the fall need a few seconds to walk clear; from then on the body is left alone.
                      let settledBelow = pause - 200<subtick>
                      let mutable near = Set.empty

                      while session.World.State.Flow <> MatchFlow.MatchEnded do
                          match session.World.State.Flow with
                          | MatchFlow.InjuryPause(remaining, ValueSome pid, _) when int remaining < int settledBelow ->
                              match MatchWorld.sideOfPlayer ctx pid with
                              | ValueSome side ->
                                  match MatchWorld.slotOf ctx side pid with
                                  | ValueSome slot ->
                                      observed <- observed + 1
                                      let mutable nowNear = Set.empty
                                      let body = (MatchWorld.team session.World side).Frame
                                      let bx = float body.PosX.[slot]
                                      let by = float body.PosY.[slot]

                                      for otherSide in MatchWorld.sides do
                                          let frame = (MatchWorld.team session.World otherSide).Frame

                                          for o in MatchWorld.activeSlots frame do
                                              // Only a player on his feet can stand on the body; the man who
                                              // went down with him in the challenge lies where he fell.
                                              if
                                                  (otherSide <> side || o <> slot)
                                                  && frame.ContactState.[o].Status <> BodyContactStatus.BodyFalling
                                              then
                                                  let dx = float frame.PosX.[o] - bx
                                                  let dy = float frame.PosY.[o] - by
                                                  let d = sqrt (dx * dx + dy * dy)

                                                  if d < clear then
                                                      nowNear <- nowNear.Add(otherSide, o)

                                                      if near.Contains(otherSide, o) then
                                                          lingering <-
                                                              (seed, otherSide, o, d, frame.SteerIntent.Kind.[o])
                                                              :: lingering

                                      near <- nowNear
                                  | ValueNone -> ()
                              | ValueNone -> ()
                          | _ -> near <- Set.empty

                          MatchSession.advanceTo (session.World.State.Tick + 40<subtick>) session
                          |> unwrap
                          |> ignore

                  Expect.isGreaterThan observed 0 "some injury stoppage was observed after the players settled"

                  Expect.isEmpty
                      lingering
                      (sprintf
                          "no player stays on the lying body for a second (seed, side, slot, distance, intent): %A"
                          lingering))

              testCase "a fall from a collision with a team-mate never stops play as an injury" (fun _ ->
                  let mutable injuries = 0
                  let mutable accidental = 0
                  let mutable wrong = []

                  for seed in [ 9UL; 26UL; 41UL ] do
                      let session = session seed 1.0
                      let ctx = session.Input.Context
                      let mutable cursor = 0

                      // Applying an injury releases the player's slot, so the contact state is recorded every tick
                      // instead of read back after the event. Every tick is kept, not the last: the event is read a
                      // tick later, and a rival can run into the man lying down in between.
                      let seen = System.Collections.Generic.HashSet<struct (PlayerId * int<subtick>)>()

                      let contactedAt pid tick = seen.Contains(struct (pid, tick))

                      // Stepped one subtick at a time, so the contact state read is the one of the tick that fell.
                      while session.World.State.Flow <> MatchFlow.MatchEnded do
                          MatchSession.advanceTo (session.World.State.Tick + 1<subtick>) session
                          |> unwrap
                          |> ignore

                          for side in MatchWorld.sides do
                              let team = MatchWorld.team session.World side
                              let lineup = MatchWorld.lineup ctx side

                              for slot in MatchWorld.activeSlots team.Frame do
                                  if slot < lineup.SlotCount then
                                      let at = team.Frame.ContactState.[slot].LastOpponentContactAt

                                      if at >= 0<subtick> then
                                          seen.Add(struct (team.RosterIds.[slot], at)) |> ignore

                          while cursor < session.Events.Count do
                              let ev = session.Events[cursor]

                              match ev.Data with
                              | EventData.Injury(pid, _) ->
                                  injuries <- injuries + 1

                                  if not (contactedAt pid ev.Tick) then
                                      wrong <- (seed, pid, ev.Tick) :: wrong
                              | EventData.PlayerDown(pid, ValueNone) when not (contactedAt pid ev.Tick) ->
                                  accidental <- accidental + 1
                              | _ -> ()

                              cursor <- cursor + 1

                  Expect.isGreaterThan injuries 0 "the corpus has injuries to judge"

                  Expect.isGreaterThan accidental 0 "players still go down in accidents, so the rule is not vacuous"

                  Expect.isEmpty
                      wrong
                      $"every injury came from a contact by an opponent on the tick he fell: %A{wrong}")

              testCase "with no injury chance a fair fall never ends a match" (fun _ ->
                  let events = session 9UL 0.0 |> playFor 30
                  Expect.isEmpty (injuries events) "no injuries"

                  let downs =
                      events
                      |> List.filter (fun ev ->
                          match ev.Data with
                          | EventData.PlayerDown(_, ValueNone) -> true
                          | _ -> false)

                  Expect.isNonEmpty downs "the control still has fair falls, so the first case is not vacuous")

              testCase "a replaced injured player restores the side to eleven" (fun _ ->
                  let session =
                      // A whole match: with carries that no longer run through defenders a fair fall is rarer, and
                      // the test seeds may not produce one in the first half hour.
                      match injuredSession 90 with
                      | Some session -> session
                      | None -> failtest "no injury"

                  let events = playFor 90 session

                  match injuries events with
                  | [] -> failtest "no injury"
                  | (_, pid, _) :: _ ->
                      let ctx = session.Input.Context

                      let side = MatchWorld.sideOfPlayer ctx pid |> ValueOption.defaultValue ClubSide.Home

                      let team = MatchWorld.team session.World side
                      let lineup = MatchWorld.lineup ctx side

                      let injuredOut =
                          [ for slot in 0 .. lineup.SlotCount - 1 do
                                match team.Frame.Occupancy.[slot] with
                                | OccupancyKind.Sidelined { Reason = PlayerOutReason.Injury } -> yield slot
                                | _ -> () ]

                      let reds =
                          [ for slot in 0 .. lineup.SlotCount - 1 do
                                match team.Frame.Occupancy.[slot] with
                                | OccupancyKind.Sidelined { Reason = PlayerOutReason.RedCard } -> yield slot
                                | _ -> () ]

                      let active = (MatchWorld.activeSlots team.Frame).Length

                      Expect.equal
                          (active + injuredOut.Length + reds.Length)
                          lineup.StarterCount
                          "every starting place is filled, or still waits for a substitute, or was lost to a red"

                      Expect.equal team.Frame.ActiveCount active "the active count matches the occupied slots") ]
