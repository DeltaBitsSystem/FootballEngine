namespace FootballEngine.Core.Match

open FootballEngine

/// What the viewer shows between the whistle and the restart. The laws put the ball on its spot at once; on the pitch
/// it runs on, stops, and somebody plays it back. Nothing in the match reads this.
module BallReturn =
    [<Struct>]
    type Sample =
        {
            X: float
            Y: float
            Z: float
            Vx: float
            Vy: float
            Vz: float
            /// Metres rolled along a heading since the whistle, which turn the ball.
            Rolled: float
            HeadingX: float
            HeadingY: float
        }

    /// Three time constants leave a ball that slows by its own speed at a twentieth of it.
    let private settling = 3.0

    let private gravity = 9.81

    let plan
        (cfg: BallReturnConfig)
        (subTicksPerSecond: int)
        (position: Spatial)
        (spot: Vec2)
        tick
        : BallReturnPath voption =
        let x, y = float position.X, float position.Y
        let distance = MatchMath.dist position.X position.Y spot.X spot.Y

        if distance < 0.05 || distance > float cfg.Range then
            ValueNone
        else
            let perSecond = float subTicksPerSecond
            let vx, vy = float position.Vx, float position.Vy
            let speed = sqrt (vx * vx + vy * vy)
            let free = speed * float cfg.RunOnSeconds / settling

            let share =
                if free > float cfg.RunOn then
                    float cfg.RunOn / free
                else
                    1.0

            let run = float cfg.RunOnSeconds / settling * share
            let restX, restY = x + vx * run, y + vy * run

            let back = sqrt ((float spot.X - restX) ** 2.0 + (float spot.Y - restY) ** 2.0)

            let seconds =
                MatchMath.clamp (float cfg.ShortestSeconds) (float cfg.LongestSeconds) (back / float cfg.Speed)

            ValueSome
                { FromX = x
                  FromY = y
                  FromZ = float position.Z
                  RunX = vx * share
                  RunY = vy * share
                  Rise = float position.Vz
                  SpotX = float spot.X
                  SpotY = float spot.Y
                  Lob =
                    if back > float cfg.RollRange then
                        back * cfg.LobRatio
                    else
                        0.0
                  Since = tick
                  RunOnTicks = float cfg.RunOnSeconds * perSecond
                  BackTicks = seconds * perSecond
                  PerSecond = perSecond }

    let sample (motion: BallReturnPath) (tick: int<subtick>) : Sample voption =
        let elapsed = float (tick - motion.Since)

        if elapsed < 0.0 || elapsed >= motion.RunOnTicks + motion.BackTicks then
            ValueNone
        else
            let constant = motion.RunOnTicks / motion.PerSecond / settling

            let ran seconds =
                constant * (1.0 - exp (-seconds / constant))

            let speed = sqrt (motion.RunX * motion.RunX + motion.RunY * motion.RunY)

            if elapsed < motion.RunOnTicks then
                let time = elapsed / motion.PerSecond
                let along = ran time
                let slowed = exp (-time / constant)
                let z = motion.FromZ + motion.Rise * time - 0.5 * gravity * time * time
                let scale = if speed > 1e-6 then 1.0 / speed else 0.0

                ValueSome
                    { X = motion.FromX + motion.RunX * along
                      Y = motion.FromY + motion.RunY * along
                      Z = max 0.0 z
                      Vx = motion.RunX * slowed
                      Vy = motion.RunY * slowed
                      Vz = if z > 0.0 then motion.Rise - gravity * time else 0.0
                      Rolled = speed * along
                      HeadingX = motion.RunX * scale
                      HeadingY = motion.RunY * scale }
            else
                let whole = ran (motion.RunOnTicks / motion.PerSecond)
                let restX = motion.FromX + motion.RunX * whole
                let restY = motion.FromY + motion.RunY * whole
                let dx, dy = motion.SpotX - restX, motion.SpotY - restY
                let distance = max 1e-6 (sqrt (dx * dx + dy * dy))
                let seconds = motion.BackTicks / motion.PerSecond
                let share = (elapsed - motion.RunOnTicks) / motion.BackTicks
                let left = 1.0 - share
                // Played firmly and dying on the spot.
                let along = 1.0 - left * left
                let pace = 2.0 * left / seconds

                ValueSome
                    { X = restX + dx * along
                      Y = restY + dy * along
                      Z = 4.0 * motion.Lob * share * left
                      Vx = dx * pace
                      Vy = dy * pace
                      Vz = 4.0 * motion.Lob * (left - share) / seconds
                      Rolled = distance * along
                      HeadingX = dx / distance
                      HeadingY = dy / distance }
