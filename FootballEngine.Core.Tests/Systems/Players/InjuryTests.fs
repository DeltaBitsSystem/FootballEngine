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
                      let session =
                          match injuredSession 30 with
                          | Some session -> session
                          | None -> failtest "a certain injury on every fair fall produced none in thirty minutes"

                      let events = playFor 30 session

                      match injuries events with
                      | [] -> failtest "a certain injury on every fair fall produced none in thirty minutes"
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

                          let firstFoul =
                              events
                              |> List.exists (fun ev ->
                                  ev.Tick = tick
                                  && match ev.Data with
                                     | EventData.Foul _ -> true
                                     | _ -> false)

                          Expect.isFalse firstFoul "no foul is called for the challenge that injured him")

              testCase "the injured player stays down where he fell until play restarts, then leaves" (fun _ ->
                  let session =
                      match injuredSession 30 with
                      | Some session -> session
                      | None -> failtest "no injury"

                  let limit = 30 * 60 * 40 * 1<subtick>

                  let injuryOf () =
                      session.Events
                      |> Seq.tryPick (fun ev ->
                          match ev.Data with
                          | EventData.Injury(pid, _) -> Some(ev.Tick, pid)
                          | _ -> None)

                  while (injuryOf ()).IsNone && session.World.State.Tick < limit do
                      MatchSession.advanceTo (session.World.State.Tick + 40<subtick>) session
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
                      | MatchFlow.InjuryPause(_, down) -> Expect.equal down (ValueSome pid) "the pause is for him"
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
                          | MatchFlow.InjuryPause(remaining, ValueSome pid) when int remaining < int settledBelow ->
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
                      // instead of read back after the event.
                      let seen = System.Collections.Generic.Dictionary<PlayerId, int<subtick>>()

                      let lastOpponentContact pid =
                          match seen.TryGetValue pid with
                          | true, at -> at
                          | _ -> -1<subtick>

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
                                          seen[team.RosterIds.[slot]] <- at

                          while cursor < session.Events.Count do
                              let ev = session.Events[cursor]

                              match ev.Data with
                              | EventData.Injury(pid, _) ->
                                  injuries <- injuries + 1

                                  if lastOpponentContact pid <> ev.Tick then
                                      wrong <- (seed, pid, ev.Tick) :: wrong
                              | EventData.PlayerDown(pid, ValueNone) when lastOpponentContact pid <> ev.Tick ->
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
                      match injuredSession 30 with
                      | Some session -> session
                      | None -> failtest "no injury"

                  let events = playFor 30 session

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
