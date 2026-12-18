namespace FootballEngine.Client.Animation

open System
open System.Numerics
open FootballEngine.Core.Match

/// Spatial and temporal contact warping for ball strikes, receptions, and headers.
/// Ensures the effector lands on the exact ball contact point within anatomical reach
/// without knee hyperextension or single-frame snaps.
module MotionWarping =

    let inline private smoothstep (x: float32) =
        let u = Math.Clamp(x, 0.0f, 1.0f)
        u * u * (3.0f - 2.0f * u)

    /// Clamps `target` in actor-local space to the anatomical reach of `leg` (98.5% of upper + lower),
    /// preserving the reach direction from the hip so two-bone IK never hyperextends.
    let clampReachable (world: Matrix4x4[]) (leg: RigLimb) (stature: float32) (target: Vector3) : Vector3 =
        let hip = world[leg.Upper].Translation
        let knee = world[leg.Lower].Translation
        let ankle = world[leg.End].Translation
        let upper = Vector3.Distance(hip, knee)
        let lower = Vector3.Distance(knee, ankle)
        let socket = Vector3.TransformNormal(leg.Socket, world[leg.End])
        let desiredAnkle = target - socket
        let delta = desiredAnkle - hip
        let dist = delta.Length()
        let maxReach = (upper + lower) * 0.985f - 0.005f * stature

        if dist > maxReach && dist > 1e-5f then
            hip + delta * (maxReach / dist) + socket
        else
            target

    /// Computes a C2-continuous contact warp weight around `overlay.Preparation.Finish` (commit tick)
    /// for strikes and receptions, and warps `target` smoothly toward the actor-local ball contact point.
    let warpFootTarget
        (config: AnimationConfig)
        (time: float32)
        (overlay: FootOverlay)
        (rootPosition: Vector3)
        (facing: float32)
        (world: Matrix4x4[])
        (leg: RigLimb)
        (stature: float32)
        (target: Vector3)
        (taskWeight: float32)
        : Vector3 =
        if
            not overlay.Active
            || taskWeight <= 0.0f
            || (overlay.Family <> MotionFamily.FootStrike
                && overlay.Family <> MotionFamily.Reception)
        then
            target
        else
            let commit = overlay.Preparation.Finish
            let leadTicks = 0.22f / config.TickSeconds
            let followTicks = 0.15f / config.TickSeconds

            let warpWeight =
                if time < commit - leadTicks || time > commit + followTicks then
                    0.0f
                elif time <= commit then
                    smoothstep ((time - (commit - leadTicks)) / max 1e-4f leadTicks)
                else
                    1.0f - smoothstep ((time - commit) / max 1e-4f followTicks)

            let localBall =
                MotionInput.localPoint rootPosition facing overlay.Preparation.Target

            let blended = Vector3.Lerp(target, localBall, warpWeight * taskWeight * 0.35f)
            clampReachable world leg stature blended
