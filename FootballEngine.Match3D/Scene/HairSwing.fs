namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open FootballEngine.Client.Animation

/// How far everybody's loose hair trails his head. One weight per athlete hangs from the back of the head on a spring and
/// drags through the air; the shader moves each hair vertex by its own share of that (`_SWING` in the pack).
module HairSwing =
    let count = SceneRoot.paletteSlots

    // Where a tied tail leaves the head and where its tip rests, on the unposed body.
    let private tie = Vector3(0.0f, 1.747f, -0.066f)
    let private tip = Vector3(0.0f, 1.63f, -0.14f)
    let private length = Vector3.Distance(tie, tip)

    // A 14 cm pendulum turns at about eight radians a second.
    let private stiffness = 65.0f
    // Under critical, so the tail swings back once or twice after a stop.
    let private damping = 5.0f
    // At a sprint the tip rides some seven centimetres up and back from where it hangs.
    let private airDrag = 1.1f
    // Forward of its rest there is a neck.
    let private neckRoom = 0.015f
    let private furthest = 0.12f
    // Stable for this spring, and fine enough for a head that bobs three times a second.
    let private step = 1.0f / 120.0f
    // Longer gaps and jumps are a seek or a replay cut: the hair starts again from rest.
    let private longestGap = 0.25
    let private furthestMove = 3.0f

    /// The nearest place the head allows: the hair keeps its length, stays out of the neck and never stands on end.
    let private held (anchor: Vector3) (rest: Vector3) (back: Vector3) (place: Vector3) =
        let reach = place - anchor

        let mutable offset =
            if reach.LengthSquared() > 1e-6f then
                anchor + Vector3.Normalize reach * length - rest
            else
                Vector3.Zero

        let behind = Vector3.Dot(offset, back)

        if behind < -neckRoom then
            offset <- offset - back * (behind + neckRoom)

        if offset.Length() > furthest then
            offset <- Vector3.Normalize offset * furthest

        rest + offset

    [<Struct>]
    type private Weight =
        { Place: Vector3
          Velocity: Vector3
          Rest: Vector3 }

    [<Sealed>]
    type Hair(rig: RigDefinition) =
        let head = Array.IndexOf(rig.JointNodes, rig.Head)
        let weights = Array.zeroCreate<Weight> count
        let offsets = Array.create count Vector4.Zero
        let mutable clock = nan

        /// World metres per palette slot, borrowed by the scene and rewritten every frame.
        member _.Offsets = offsets

        member _.Advance(roots: Matrix4x4[], palettes: Matrix4x4[], jointCount: int, seconds: float) =
            let gap = seconds - clock
            clock <- seconds

            // A paused match keeps the hair as it was.
            if head >= 0 && gap <> 0.0 then
                for slot = 0 to count - 1 do
                    let pose = palettes[slot * jointCount + head] * roots[SceneRoot.ofPalette slot]
                    let anchor = Vector3.Transform(tie, pose)
                    let rest = Vector3.Transform(tip, pose)
                    let before = weights[slot]

                    let follows =
                        gap > 0.0
                        && gap <= longestGap
                        && Vector3.Distance(rest, before.Rest) < furthestMove

                    if not follows then
                        weights[slot] <-
                            { Place = rest
                              Velocity = Vector3.Zero
                              Rest = rest }

                        offsets[slot] <- Vector4.Zero
                    else
                        let steps = max 1 (int (MathF.Ceiling(float32 gap / step)))
                        let dt = float32 gap / float32 steps
                        let carried = (rest - before.Rest) / float32 gap
                        let mutable place = before.Place
                        let mutable velocity = before.Velocity

                        let back = Vector3.Normalize(Vector3.TransformNormal(-Vector3.UnitZ, pose))

                        for index = 1 to steps do
                            let target = Vector3.Lerp(before.Rest, rest, float32 index / float32 steps)

                            // The pull is measured where the head was when the hair was: against the new place, a sprint's
                            // own six centimetres a step would cancel most of the drag.
                            let since = Vector3.Lerp(before.Rest, rest, float32 (index - 1) / float32 steps)

                            let pull =
                                stiffness * (since - place)
                                - damping * (velocity - carried)
                                - airDrag * velocity

                            velocity <- velocity + pull * dt
                            let free = place + velocity * dt
                            place <- held (target + anchor - rest) target back free
                            // What the head held back does not stay in the hair as speed.
                            velocity <- velocity + (place - free) / dt

                        weights[slot] <-
                            { Place = place
                              Velocity = velocity
                              Rest = rest }

                        offsets[slot] <- Vector4(place - rest, 0.0f)
