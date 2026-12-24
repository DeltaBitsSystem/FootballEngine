namespace FootballEngine.Client.Match3D

open System.Numerics
open FootballEngine.Client.Animation

/// A point under a boot: the skin joint that carries it and where it sits in the rest pose.
[<Struct>]
type SolePoint = { Joint: int; Rest: Vector3 }

/// Where everybody's boots are this frame. The grass darkens around them, which is what tells the eye that a player
/// in the shade of the stand touches the ground.
module GroundContact =
    /// Heel and ball of the left boot, then of the right.
    let pointsPerActor = 4
    let count = SceneRoot.paletteSlots * pointsPerActor

    let soles (rig: RigDefinition) =
        [| for leg in [ rig.LeftLeg; rig.RightLeg ] do
               let joint = System.Array.IndexOf(rig.JointNodes, leg.End)
               let mutable rest = Matrix4x4.Identity

               if joint >= 0 && Matrix4x4.Invert(rig.InverseBind[joint], &rest) then
                   for point in [ leg.Socket; leg.BallSocket ] do
                       { Joint = joint
                         Rest = Vector3.Transform(point, rest) } |]

    let private rootOf slot =
        if slot < SceneRoot.officialPalette then
            slot
        else
            SceneRoot.officialFirst + slot - SceneRoot.officialPalette

    let packInto
        (contacts: Vector4[])
        (soles: SolePoint[])
        (palettes: Matrix4x4[])
        (jointCount: int)
        (roots: Matrix4x4[])
        =
        if soles.Length = pointsPerActor then
            for slot = 0 to SceneRoot.paletteSlots - 1 do
                let root = roots[rootOf slot]

                for index = 0 to pointsPerActor - 1 do
                    let sole = soles[index]
                    let local = Vector3.Transform(sole.Rest, palettes[slot * jointCount + sole.Joint])
                    contacts[slot * pointsPerActor + index] <- Vector4(Vector3.Transform(local, root), 0.0f)
