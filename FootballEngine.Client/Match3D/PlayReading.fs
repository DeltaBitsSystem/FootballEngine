namespace FootballEngine.Client.Match3D

open FootballEngine
open FootballEngine.Core.Match

/// One completed pass of the move in progress, in the order it was played. The overlay links the two players where
/// they are now; the spots it was played between are the fallback for a player no longer on the pitch.
type ReadingPass =
    {
        Order: int
        Passer: PlayerId
        Receiver: PlayerId option
        FromX: float
        FromY: float
        ToX: float
        ToY: float
        /// Seconds since the pass arrived; older passes fade.
        Age: float
    }

/// A pass struck and not yet arrived. The engine reports a pass when it arrives, so this is read from the strike to
/// show the ball's path the moment it leaves the foot.
type ReadingFlight =
    { Passer: PlayerId
      Home: bool
      FromX: float
      FromY: float
      Age: float }

/// What the attacking side is trying together, as the team system announced it.
type ReadingPattern =
    {
        Home: bool
        Pattern: AttackPattern
        Stage: AttackStage
        /// Set once the episode ended; the caption stays a moment to show how.
        Ended: AttackEnd option
        Age: float
    }

/// What the side that just lost the ball decided to do about it.
type ReadingTransition =
    { Home: bool
      Mode: TransitionMode
      Reason: TransitionReason option
      Presser: PlayerId option
      Cover: PlayerId option
      Ended: TransitionEnd option
      Age: float }

type ReadingRegainKind =
    | RegainInterception
    | RegainTackle

/// A player who just won the ball for his side.
type ReadingRegain =
    { Player: PlayerId
      Kind: ReadingRegainKind
      Age: float }

/// The play as the engine decided it, derived from published events only. The viewer draws it; nothing here feeds
/// back into the match.
type PlayReadingView =
    { MoveHome: bool option
      Passes: ReadingPass list
      Flight: ReadingFlight option
      Pattern: ReadingPattern option
      Transition: ReadingTransition option
      Regain: ReadingRegain option }

module PlayReading =

    /// Events older than this cannot shape what is on screen: a move, an episode or a transition is over by then.
    let windowSeconds = PresentationHistory.eventSeconds

    /// The move in progress shows at most this many passes; earlier ones are history the eye cannot hold.
    let maxPasses = 8

    /// An ended pattern, a finished transition or a regain stays on screen this long so it can be read.
    let lingerSeconds = 2.5

    /// A pass this old leaves the screen even if the move goes on, so the arrows follow the ball.
    let passLifeSeconds = 14.0

    /// A strike with no arrival after this long was not a pass that will be reported (out of play, a shot reread).
    let flightSeconds = 4.0

    let empty =
        { MoveHome = None
          Passes = []
          Flight = None
          Pattern = None
          Transition = None
          Regain = None }

    /// `events` are the published events in any order; `isHome` tells a player's side from the frame. Only events at
    /// or before `renderTick` are read, so a match simulated ahead of the picture never shows the future.
    let view (isHome: PlayerId -> bool option) (events: MatchEvent seq) (renderTick: float) : PlayReadingView =
        let ticksPerSecond = float SimulationClock.defaultClock.SubTicksPerSecond
        let from = renderTick - windowSeconds * ticksPerSecond

        let age (tick: int<subtick>) =
            (renderTick - float tick) / ticksPerSecond

        let ordered =
            events
            |> Seq.filter (fun e -> float e.Tick <= renderTick && float e.Tick >= from)
            |> Seq.sortBy _.Tick
            |> Seq.toArray

        let mutable moveHome: bool option = None
        let mutable passes: ReadingPass list = []
        let mutable flight: ReadingFlight option = None
        let mutable pattern: ReadingPattern option = None
        let mutable episodes: Map<ClubSide * uint64, AttackPattern> = Map.empty
        let mutable transition: ReadingTransition option = None
        let mutable regain: ReadingRegain option = None

        let startMove home =
            if moveHome <> Some home then
                moveHome <- Some home
                passes <- []

        for e in ordered do
            match e.Data with
            | EventData.Possession(side, _) ->
                startMove (side = ClubSide.Home)
                // The other side has the ball: whatever was in the air was intercepted.
                flight <- flight |> Option.filter (fun f -> f.Home = (side = ClubSide.Home))
            | EventData.Pass(passer, receiver, _, _, completed, fx, fy, tx, ty) ->
                flight <- None

                match isHome passer with
                | Some home when completed ->
                    startMove home

                    passes <-
                        { Order = 0
                          Passer = passer
                          Receiver = receiver
                          FromX = float fx
                          FromY = float fy
                          ToX = float tx
                          ToY = float ty
                          Age = age e.Tick }
                        :: passes
                | _ -> ()
            | EventData.FootContact(player, _, FootTouchKind.Kick strike, x, y, _) ->
                flight <-
                    match strike, isHome player with
                    | (StrikeKind.Pass | StrikeKind.Cross), Some home ->
                        Some
                            { Passer = player
                              Home = home
                              FromX = float x
                              FromY = float y
                              Age = age e.Tick }
                    | _ -> None

                // A header or clearance of the other side breaks the move, as the goal catalogue reads it too.
                match isHome player, moveHome with
                | Some home, Some current when home <> current ->
                    moveHome <- None
                    passes <- []
                | _ -> ()
            | EventData.RestartPlanned plan when plan.Kind = SetPieceKind.KickOff ->
                moveHome <- None
                passes <- []
            | EventData.CollectiveAttack(side, episode, AttackChange.Started started) ->
                episodes <- Map.add (side, episode) started episodes

                pattern <-
                    Some
                        { Home = side = ClubSide.Home
                          Pattern = started
                          Stage = AttackStage.Preparing
                          Ended = None
                          Age = age e.Tick }
            | EventData.CollectiveAttack(side, episode, AttackChange.Advanced(stage, _)) ->
                match Map.tryFind (side, episode) episodes with
                | Some known ->
                    pattern <-
                        Some
                            { Home = side = ClubSide.Home
                              Pattern = known
                              Stage = stage
                              Ended = None
                              Age = age e.Tick }
                | None -> ()
            | EventData.CollectiveAttack(side, episode, AttackChange.Ended(ending, _, _)) ->
                match pattern, Map.tryFind (side, episode) episodes with
                | Some current, Some known when
                    current.Pattern = known
                    && current.Home = (side = ClubSide.Home)
                    && current.Ended <> Some AttackEnd.Completed
                    ->
                    pattern <-
                        Some
                            { current with
                                Ended = Some ending
                                Age = age e.Tick }
                | _ -> ()
            | EventData.DefensiveTransition(side, _, TransitionChange.Lost) ->
                transition <-
                    Some
                        { Home = side = ClubSide.Home
                          Mode = TransitionMode.Assessing
                          Reason = None
                          Presser = None
                          Cover = None
                          Ended = None
                          Age = age e.Tick }
            | EventData.DefensiveTransition(side, _, TransitionChange.ModeSelected(mode, reason)) ->
                transition <-
                    transition
                    |> Option.filter (fun t -> t.Home = (side = ClubSide.Home))
                    |> Option.map (fun t ->
                        { t with
                            Mode = mode
                            Reason = Some reason
                            Age = age e.Tick })
            | EventData.DefensiveTransition(side, _, TransitionChange.Handoff(first, cover)) ->
                transition <-
                    transition
                    |> Option.filter (fun t -> t.Home = (side = ClubSide.Home))
                    |> Option.map (fun t ->
                        { t with
                            Presser = first
                            Cover = cover })
            | EventData.DefensiveTransition(side, _, TransitionChange.Finished ending) ->
                transition <-
                    transition
                    |> Option.filter (fun t -> t.Home = (side = ClubSide.Home))
                    |> Option.map (fun t ->
                        { t with
                            Ended = Some ending
                            Age = age e.Tick })
            | EventData.Goal(side, _, _, _) ->
                // The engine closes the episode as the ball goes dead; a goal by the attacking side is its outcome.
                pattern <-
                    pattern
                    |> Option.map (fun p ->
                        if p.Home = (side = ClubSide.Home) then
                            { p with
                                Ended = Some AttackEnd.Completed
                                Age = age e.Tick }
                        else
                            p)

                transition <- None
            | EventData.Interception(interceptor, _) ->
                regain <-
                    Some
                        { Player = interceptor
                          Kind = RegainInterception
                          Age = age e.Tick }
            | EventData.Tackle(winner, _) ->
                regain <-
                    Some
                        { Player = winner
                          Kind = RegainTackle
                          Age = age e.Tick }
            | _ -> ()

        let lingering (ended: bool) (eventAge: float) = not ended || eventAge <= lingerSeconds

        let passes =
            passes
            |> List.rev
            |> List.mapi (fun i pass -> { pass with Order = i + 1 })
            |> List.filter (fun pass -> pass.Age <= passLifeSeconds)
            |> fun shown -> List.skip (max 0 (shown.Length - maxPasses)) shown

        { MoveHome = moveHome
          Passes = passes
          Flight = flight |> Option.filter (fun f -> f.Age <= flightSeconds)
          Pattern = pattern |> Option.filter (fun p -> lingering p.Ended.IsSome p.Age)
          Transition =
            transition
            |> Option.filter (fun t -> lingering t.Ended.IsSome t.Age)
            // An interrupted transition is noise: play stopped, nobody decided anything.
            |> Option.filter (fun t -> t.Ended <> Some TransitionEnd.Interrupted)
          Regain = regain |> Option.filter (fun r -> r.Age <= lingerSeconds) }

    /// The deepest outfield players of a side, ordered across the pitch: its back line as the frame places it.
    let backLine (frame: FootballEngine.Client.Views.Components.RenderFrame) (home: bool) (count: int) =
        frame.Players
        |> Array.filter (fun p -> p.IsHome = home && not p.IsSidelined)
        // Home defends the goal at -X, so its deepest players have the lowest X; the keeper is left out.
        |> Array.sortBy (fun p -> if home then p.Position.X else -p.Position.X)
        |> Array.skip 1
        |> Array.truncate count
        |> Array.sortBy _.Position.Y
