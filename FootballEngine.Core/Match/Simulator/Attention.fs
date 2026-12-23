namespace FootballEngine.Core.Match

open FootballEngine

open System.Numerics

/// What an onlooker is to the ball: he has it, his side has it, or neither.
[<RequireQualifiedAccess>]
type Interest =
    | Carrier
    | TeamMate
    | Other

/// Where a man looks at a tick. A pure function of the tick and the play, drawn from no stream of the match: publishing
/// it can never change a result.
module Attention =
    // SplitMix64's finisher: neighbouring men and windows must not look round together.
    let private mix (x: uint64) =
        let x = (x ^^^ (x >>> 30)) * 0xBF58476D1CE4E5B9UL
        let x = (x ^^^ (x >>> 27)) * 0x94D049BB133111EBUL
        x ^^^ (x >>> 31)

    let private heading (angle: float32) =
        Vector2(float32 (cos (float angle)), float32 (sin (float angle)))

    let private unit (bits: uint64) = float (bits &&& 0xFFFFFUL) / 1048576.0

    /// The draw that decides the glance of this man at this tick, when he is within one: which way he turns comes of it.
    let glance (config: GazeConfig) (PlayerId actor) (tick: int<subtick>) (share: float) =
        let window = int config.GlanceWindow
        // Each man's windows start at their own moment.
        let phase = int (mix (uint64 (uint32 actor)) % uint64 window)
        let shifted = int tick + phase

        let bits =
            mix (uint64 (uint32 actor) * 0x9E3779B97F4A7C15UL + uint64 (shifted / window))

        if unit bits >= share then
            ValueNone
        else
            let shortest = int config.GlanceShortest

            let length =
                shortest
                + int ((bits >>> 20) % uint64 (int config.GlanceLongest - shortest + 1))

            let start = int ((bits >>> 32) % uint64 (window - length + 1))
            let at = shifted % window

            if at >= start && at < start + length then
                ValueSome bits
            else
                ValueNone

    /// Share of his windows with a glance, by what he is to the ball and how good his eyes are (0 to 1).
    let share (config: GazeConfig) interest (distance: float) (vision: float) =
        let share =
            match interest with
            | Interest.Carrier -> config.GlanceShareCarrier
            | Interest.TeamMate when distance <= float config.ReceiverRange -> config.GlanceShareReceiver
            | Interest.TeamMate
            | Interest.Other -> config.GlanceShare

        min 1.0 (share * (1.0 + config.GlanceVisionSpread * (2.0 * vision - 1.0)))

    /// The ball needs his eyes: it is at his feet's reach, or about to be.
    let private ballNear (config: GazeConfig) interest (position: Vector2) (ball: Vector2) (velocity: Vector2) =
        let gap = position - ball
        let distance = float (gap.Length())

        let closing =
            if distance > 1e-3 then
                float (Vector2.Dot(velocity, gap)) / distance
            else
                0.0

        interest <> Interest.Carrier
        && (distance <= float config.BallNear
            || closing * float config.BallArrives >= distance)

    /// The point a player looks at. `opponents` are the positions of the men on the pitch against him.
    let player
        (config: GazeConfig)
        actor
        tick
        interest
        (vision: float)
        (position: Vector2)
        (facing: float32)
        (ball: Vector3)
        (ballVelocity: Vector2)
        (opponents: System.ReadOnlySpan<Vector2>)
        =
        let toBall = Vector2(ball.X, ball.Y) - position
        let distance = float (toBall.Length())

        if ballNear config interest position (Vector2(ball.X, ball.Y)) ballVelocity then
            ball
        else
            match glance config actor tick (share config interest distance vision) with
            | ValueNone -> ball
            | ValueSome _ when interest = Interest.Carrier ->
                let ahead = position + heading facing * float32 config.CarrierAhead
                Vector3(ahead.X, ahead.Y, 1.5f)
            | ValueSome bits ->
                let bearing =
                    if distance > 1e-3 then
                        toBall / float32 distance
                    else
                        Vector2.UnitX

                let aside = float32 (cos config.OpponentAngle)
                let mutable nearest = float32 config.OpponentRange
                let mutable found = ValueNone

                for opponent in opponents do
                    let gap = opponent - position
                    let away = gap.Length()

                    if away < nearest && Vector2.Dot(gap, bearing) < aside * away then
                        nearest <- away
                        found <- ValueSome opponent

                match found with
                | ValueSome opponent -> Vector3(opponent.X, opponent.Y, 1.4f)
                | ValueNone ->
                    let side = if (bits >>> 60) &&& 1UL = 0UL then 1.0f else -1.0f
                    let over = position + heading (facing + side * float32 config.ShoulderAngle) * 10.0f
                    Vector3(over.X, over.Y, 1.4f)

    /// An assistant has the line to watch as well as the ball: he keeps looking along it, square to his touchline.
    let assistant (config: GazeConfig) actor tick (position: Vector2) (ball: Vector3) =
        match glance config actor tick config.GlanceShareReceiver with
        | ValueSome _ -> Vector3(position.X, 0.0f, 1.4f)
        | ValueNone -> ball
