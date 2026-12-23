namespace FootballEngine.Core.Match

open FootballEngine

/// How a player's legs move his body: the one model the integrator runs and every prediction of a run reads. Pace
/// sets the top speed and Agility the time constant `tau` of his run: he closes on the speed he wants as
/// `1 - exp(-t / tau)`, which at full effort is the force-velocity curve of a sprint. Braking and turning close faster,
/// and everything is bounded by what the studs hold on this turf. Every function is pure and allocation-free.
module Locomotion =

    let private gravity = 9.81

    /// Top running speed of this player.
    let topSpeed (movement: MovementConfig) (profile: PlayerProfile) =
        float movement.SprintSpeed
        * max 0.5 (1.0 + movement.PacePerPoint * (float profile.Pace - 60.0))

    /// Time constant of his sprint: the seconds his speed needs to cover 63% of the way to the top.
    let tau (movement: MovementConfig) (profile: PlayerProfile) =
        float movement.SprintTau
        * max 0.4 (1.0 - movement.AgilityPerPoint * (float profile.Agility - 60.0))

    /// Fastest a body going at `speed` turns: planted feet pivot, a sprinter can only bend his run.
    let turnLimit (movement: MovementConfig) (speed: float) =
        let standing = float movement.StandingTurnRate
        let share = min 1.0 (speed / float movement.SprintSpeed)
        standing + (float movement.SprintTurnRate - standing) * share

    /// Turning rate after `dt` of a body `error` radians short of where it wants to face: it picks speed up, holds it,
    /// and slows in time to stop there.
    let turnRate (movement: MovementConfig) (speed: float) (dt: float) (rate: float) (error: float) =
        if error = 0.0 && rate = 0.0 then
            0.0
        else
            let acceleration = float movement.TurningAcceleration
            // The fastest rate whole steps of `dt` can still brake from within the error; the continuous square root is
            // half a step too fast and swings past.
            let braking =
                acceleration
                * dt
                * (sqrt (0.25 + 2.0 * abs error / (acceleration * dt * dt)) - 0.5)

            let limit = min (turnLimit movement speed) braking
            let wanted = max -limit (min limit (error / dt))
            let change = acceleration * dt
            rate + max -change (min change (wanted - rate))

    /// The push of an average player's legs from rest: what predictions that do not know the runner assume.
    let averagePropulsion (movement: MovementConfig) =
        float movement.SprintSpeed / float movement.SprintTau

    /// The acceleration toward a speed `gap` away. A runner closes on the speed he wants with his time constant: at
    /// full effort, toward his top, this is his force-velocity curve; toward a jog it is the gentler push a jog takes.
    let inline approach (tau: float) (step: float) (gap: float) =
        if gap >= 0.0 then
            max (gap / tau) step
        else
            min (gap / tau) -step

    /// The largest horizontal acceleration the studs hold on a turf of this grip, braking and turning together.
    let grip (movement: MovementConfig) (turfGrip: float) =
        movement.StudFriction * gravity * turfGrip

    /// Distance covered in `seconds` from a standstill.
    let distanceFromRest (top: float) (tau: float) (seconds: float) =
        if seconds <= 0.0 then
            0.0
        else
            top * (seconds - tau * (1.0 - exp (-seconds / tau)))

    /// Distance covered in `seconds` from `speed` along the run: the speed closes on the top as from rest.
    let distanceFrom (top: float) (tau: float) (speed: float) (seconds: float) =
        if seconds <= 0.0 then
            0.0
        else
            let start = MatchMath.clamp 0.0 top speed
            top * seconds - (top - start) * tau * (1.0 - exp (-seconds / tau))

    /// Share of his fresh force a player has: his match condition and his fast reserve both take from it. A tired
    /// player's top falls with it and his time constant grows, so he accelerates and turns less, not only runs slower.
    let freshness (movement: MovementConfig) (condition: float32) (reserve: float32) =
        max
            0.3
            (1.0
             - movement.ConditionForceLoss * (1.0 - float condition)
             - movement.ReserveForceLoss * (1.0 - float reserve))

    /// Seconds to cover `distance` from `speed` along the run. Past a few time constants the run is at its top and
    /// the answer is closed; nearer, Newton steps from that guess converge in two or three, never more than four.
    let timeToCover (top: float) (tau: float) (speed: float) (distance: float) =
        if distance <= 0.0 then
            0.0
        else
            let top = max 1e-6 top
            let start = MatchMath.clamp 0.0 top speed
            let deficit = top - start
            let mutable t = (distance + deficit * tau) / top

            if t < 7.0 * tau then
                let mutable i = 0

                while i < 4 do
                    let fade = exp (-t / tau)
                    let error = top * t - deficit * tau * (1.0 - fade) - distance

                    if abs error < 1e-4 then
                        i <- 4
                    else
                        t <- max 0.0 (t - error / max 1e-6 (top - deficit * fade))
                        i <- i + 1

            t

/// How a player keeps his feet: one model for every push, landing and charge.
module Balance =

    /// A player's balance as an inverted pendulum. A push moves his centre of mass over his planted feet; with it
    /// moving, it is effectively `push / omega` further on, where omega is the toppling rate of a pendulum his height.
    /// Within his base he stands; beyond it he must step, and past what a step catches he falls. Returns the
    /// extrapolated offset, the edge of his base, and the furthest a step reaches.
    let ofBody (cfg: ContactConfig) (profile: PlayerProfile) speed perturbation =
        let omega =
            sqrt (9.81 / (cfg.ComHeightShare * max 1.0 (float profile.Morphology.Height)))

        let offset = cfg.ComPushShare * perturbation / omega

        let baseEdge =
            if speed >= float cfg.SingleSupportSpeed then
                float cfg.SupportBase * cfg.RunningBaseShare
            else
                float cfg.SupportBase

        let step =
            float cfg.StepReach
            * (1.0 + 0.6667 * MatchMath.clamp01 (float profile.Agility / 100.0))

        struct (offset, baseEdge, baseEdge + step)

    /// Share of his reach the centre of mass has left: 1 standing still and square, 0 as he goes over.
    let inline stability offset reach =
        MatchMath.clamp01 (1.0 - offset / max 1e-6 reach)
