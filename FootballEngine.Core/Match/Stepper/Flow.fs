namespace FootballEngine.Core.Match

/// Countdown machine. Pure: reads World, never mutates it. Expired flows freeze at 0
/// and wait for the EventApply of the event they just emitted.
module Flow =

    /// Whole ticks in `s` seconds of the clock; the match's pauses are all stated in seconds.
    let durationOf (clock: SimulationClock) (s: float<second>) : int<tickDelta> =
        int (round (float s * float clock.SubTicksPerSecond)) * 1<tickDelta>

    let tick
        (clock: SimulationClock)
        (ctx: MatchContext)
        (world: World)
        (tick: int<subtick>)
        (flow: MatchFlow)
        : MatchFlow * MatchEvent list =
        match flow with
        | MatchFlow.PreMatch ->
            flow,
            [ { Tick = tick
                Data = EventData.SetPiece(SetPieceKind.KickOff, ClubSide.Home) } ]
        | MatchFlow.Live -> flow, []
        | MatchFlow.Restart _ -> flow, []
        | MatchFlow.GoalPause(remaining, side, scorer) ->
            if remaining <= 1<tickDelta> then
                MatchFlow.GoalPause(0<tickDelta>, side, scorer),
                [ { Tick = tick
                    Data = EventData.SetPiece(SetPieceKind.KickOff, MatchWorld.oppOf side) } ]
            else
                MatchFlow.GoalPause(remaining - 1<tickDelta>, side, scorer), []
        | MatchFlow.VARReview(remaining, incident) ->
            if remaining <= 1<tickDelta> then
                MatchFlow.VARReview(0<tickDelta>, incident), []
            else
                MatchFlow.VARReview(remaining - 1<tickDelta>, incident), []
        | MatchFlow.InjuryPause(remaining, down, awarded) ->
            if remaining <= 1<tickDelta> then
                let restart =
                    match awarded with
                    | ValueSome award -> EventData.SetPieceAt(award.Kind, award.Side, award.X, award.Y)
                    | ValueNone ->
                        // Law 8.2: the ball is dropped where it was, to the side that last touched it.
                        let side =
                            match MatchWorld.lastTouchSide ctx world with
                            | ValueSome side -> side
                            | ValueNone -> world.State.LastAttackingClub |> Option.defaultValue ClubSide.Home

                        let ball = world.State.Ball.Position
                        EventData.SetPieceAt(SetPieceKind.DroppedBall, side, ball.X, ball.Y)

                MatchFlow.InjuryPause(0<tickDelta>, down, awarded), [ { Tick = tick; Data = restart } ]
            else
                MatchFlow.InjuryPause(remaining - 1<tickDelta>, down, awarded), []
        | MatchFlow.HalfTime(remaining) ->
            if remaining <= 1<tickDelta> then
                MatchFlow.HalfTime 0<tickDelta>,
                [ { Tick = tick
                    Data = EventData.SetPiece(SetPieceKind.KickOff, ClubSide.Away) } ]
            else
                MatchFlow.HalfTime(remaining - 1<tickDelta>), []
        | MatchFlow.ExtraTimeBreak(remaining) ->
            if remaining <= 1<tickDelta> then
                MatchFlow.ExtraTimeBreak 0<tickDelta>,
                [ { Tick = tick
                    Data = EventData.SetPiece(SetPieceKind.KickOff, ClubSide.Home) } ]
            else
                MatchFlow.ExtraTimeBreak(remaining - 1<tickDelta>), []
        | MatchFlow.FullTimeReview(remaining) ->
            if remaining <= 1<tickDelta> then
                MatchFlow.MatchEnded, []
            else
                MatchFlow.FullTimeReview(remaining - 1<tickDelta>), []
        | MatchFlow.Shootout -> flow, []
        | MatchFlow.MatchEnded -> flow, []
