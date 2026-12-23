namespace FootballEngine.Client.Animation

open FootballEngine

open System
open System.Numerics
open FootballEngine.Core.Match

module MotionValidation =
    let private vector = MotionContract.vector

    let private hands (value: HandOverlay) =
        not value.Active
        || (value.TaskId > 0UL
            && Single.IsFinite value.Start
            && Single.IsFinite value.Commit
            && Single.IsFinite value.Finish
            && value.Start <= value.Commit
            && value.Commit < value.Finish
            && vector value.Ball)

    let private body (value: BodyOverlay) =
        not value.Active
        || (value.TaskId > 0UL
            && value.Kind >= BodyKind.Fall
            && value.Kind <= BodyKind.Slide
            && Single.IsFinite value.Start
            && Single.IsFinite value.Ground
            && Single.IsFinite value.Finish
            && value.Start <= value.Ground
            && value.Ground <= value.Finish
            && Single.IsFinite value.Direction.X
            && Single.IsFinite value.Direction.Y
            && abs (value.Direction.Length() - 1.0f) < 1e-3f)

    let plan (value: ActorPlan) =
        let (PlayerId identity) = value.Root.Actor

        let seed =
            uint64 (uint32 identity) * 0x9E3779B97F4A7C15UL + uint64 value.Root.Generation

        MotionContract.root value.Root
        && hands value.Hands
        && body value.Body
        && Single.IsFinite value.Gaze.X
        && Single.IsFinite value.Gaze.Y
        && value.Tick >= 0
        && value.Seed = seed
