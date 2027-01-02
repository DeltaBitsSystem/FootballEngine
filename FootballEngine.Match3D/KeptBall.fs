namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open FootballEngine
open FootballEngine.Client.Views.Components

/// A ball a goalkeeper has caught, where the viewer draws it. Core keeps it at his centre, while his body is still lying
/// where the dive took him or on its way back, so it is drawn between his hands, and carried over to Core's ball when he
/// lets it go.
[<Sealed>]
type KeptBall() =
    /// Longest step (s) of a match watched as it runs; anything else is a seek, which nothing is carried across.
    let longestStep = 0.25
    /// Speed (m/s) and longest time (s) it is carried at between Core's ball and his hands.
    let carrySpeed = 6.0f
    let longestCarry = 0.35f
    /// Time (s) his arms take to close round it, and to open.
    let armSeconds = 0.3

    let mutable clock = Double.NaN
    let mutable held = false
    let mutable keeper: PlayerId voption = ValueNone
    let mutable arms = 0.0
    let mutable shown = Vector3.Zero
    let mutable from = Vector3.Zero
    let mutable since = 0.0
    let mutable seconds = 0.0f

    let mutable continuous = false

    static member Centre(ball: RenderBall) =
        Vector3(float32 ball.Position.X, float32 (ball.Radius + ball.Height), -float32 ball.Position.Y)

    /// Before the poses of a frame: who has it, and how far his arms have closed.
    member _.Begin(frame: RenderFrame) =
        let step = frame.TimeSeconds - clock
        continuous <- step >= 0.0 && step <= longestStep

        if frame.Ball.Held then
            keeper <-
                frame.Players
                |> Array.tryFind _.HasBall
                |> Option.toValueOption
                |> ValueOption.map _.Id

        let closed = if frame.Ball.Held then 1.0 else 0.0

        arms <-
            if continuous then
                arms + Math.Clamp(closed - arms, -step / armSeconds, step / armSeconds)
            else
                closed

        clock <- frame.TimeSeconds

    /// How far this player's arms are round the ball, 0 to 1.
    member _.Arms(player: PlayerId) =
        if keeper = ValueSome player then float32 arms else 0.0f

    /// After the poses: where the ball is drawn, given the point between the keeper's hands.
    member _.Place(frame: RenderFrame, hands: PlayerId -> Vector3 voption) : Vector3 =
        let core = KeptBall.Centre frame.Ball

        let target =
            if frame.Ball.Held then
                keeper |> ValueOption.bind hands |> ValueOption.defaultValue core
            else
                core

        if not continuous then
            seconds <- 0.0f
        elif held <> frame.Ball.Held then
            from <- shown
            since <- frame.TimeSeconds
            seconds <- min longestCarry (Vector3.Distance(from, target) / carrySpeed)

        held <- frame.Ball.Held
        let gone = float32 (frame.TimeSeconds - since)

        shown <-
            if gone >= seconds then
                target
            else
                Vector3.Lerp(from, target, gone / seconds)

        shown
