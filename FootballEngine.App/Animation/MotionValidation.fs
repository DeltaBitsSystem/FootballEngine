namespace FootballEngine.Client.Animation

open FootballEngine

open System
open System.Numerics
open FootballEngine.Core.Match

module MotionValidation =
    let private vector = MotionContract.vector

    let private segment (curve: MotionSegment) =
        Single.IsFinite curve.Start
        && Single.IsFinite curve.Finish
        && curve.Finish > curve.Start
        && vector curve.From
        && vector curve.Target
        && vector curve.FromVelocity
        && vector curve.TargetVelocity
        && Single.IsFinite curve.Clearance
        && curve.Clearance >= 0.0f
        && curve.Clearance <= 1.0f

    let foot (plan: FootPlan) =
        int plan.Phase >= 0
        && int plan.Phase <= 3
        && vector plan.Anchor
        && Single.IsFinite plan.ReleaseAt
        && segment plan.Segment

    let private overlay (value: FootOverlay) =
        segment value.Preparation
        && segment value.Recovery
        && Single.IsFinite value.PreparationSocketStart
        && value.PreparationSocketStart >= 0.0f
        && value.PreparationSocketStart <= 1.0f
        && Single.IsFinite value.RecoverySocketStart
        && value.RecoverySocketStart >= 0.0f
        && value.RecoverySocketStart <= 1.0f
        && Single.IsFinite value.PreparationSocketVelocity
        && Single.IsFinite value.RecoverySocketVelocity
        && Single.IsFinite value.Power
        && value.Power >= 0.0f
        && (not value.Active || value.TaskId > 0UL)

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
        && foot value.Left
        && foot value.Right
        && overlay value.LeftOverlay
        && overlay value.RightOverlay
        && hands value.Hands
        && body value.Body
        && vector value.Acceleration
        && vector value.Lean
        && Single.IsFinite value.Gaze.X
        && Single.IsFinite value.Gaze.Y
        && value.Tick >= 0
        && value.Seed = seed
