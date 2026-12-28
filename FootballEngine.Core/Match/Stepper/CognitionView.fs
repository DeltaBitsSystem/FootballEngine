namespace FootballEngine.Core.Match

/// The world cognition reads while the body moves. Its teams are copies of the live ones: every body field the
/// body writes during a tick is an array of the view's own, filled at the barrier; everything else is the live
/// object itself. After cognition the team fields it may have reassigned go back to the live teams.
///
/// The field lists are the ownership contract. A test fails when TeamFrame or TeamWorld gains a field neither
/// list names, so a new field cannot silently be shared between the two halves of a tick.
module CognitionView =

    /// Per-slot arrays the body writes during a tick: cognition reads its own copy taken at the barrier.
    let bodyFrameFields =
        [ "PosX"
          "PosY"
          "VelX"
          "VelY"
          "PosZ"
          "VelZ"
          "TargetVelX"
          "TargetVelY"
          "TargetFacing"
          "JumpRequested"
          "JumpSequence"
          "BodyFacing"
          "BodyAngularVelocity"
          "BodyAngularAcceleration"
          "BodyTravelDistance"
          "GaitPhase"
          "ContactGeneration"
          "ContactState"
          "ContactActions"
          "Condition"
          "Reserve"
          "SteerExit"
          "MotorCommitUntil"
          "MotorCommitScale" ]

    /// Frame fields cognition and the body share by reference: cognition's own state, or state only the
    /// barrier writes.
    let sharedFrameFields =
        [ "Mental"
          "Intent"
          "SteerIntent"
          "SteerShapeX"
          "SteerShapeY"
          "SteerMarks"
          "SteerCognitive"
          "SteerLaneClear"
          "ReactAt"
          "AttentionPeriod"
          "AttentionPhase"
          "AttentionOwner"
          "Occupancy"
          "SlotRoles"
          "DefensiveRoles"
          "CollectiveIntents"
          "SupportX"
          "SupportY"
          "VisibilityTm"
          "VisibilityOpp"
          "OppsNear"
          "PressCount"
          "LaneClear"
          "FaceCone"
          "ScanFreshness"
          "VisionConeCos"
          "PerceivedTeammates"
          "BlindSidePress"
          "ReceptionPlan"
          "CalloutActive"
          "Cognitive"
          "RoleBias"
          "RunLookup"
          "ActiveCount"
          "SlotCount"
          "ActiveCache" ]

    /// Team fields the body reassigns during a tick: never copied back from cognition's view.
    let bodyTeamFields = [ "Frame"; "Dive"; "Block"; "PenaltyGuess"; "GoalkeeperSlot" ]

    /// Team fields that are the same object in the view and the live team for the whole match.
    let fixedTeamFields =
        [ "RosterIds"
          "Defense"
          "Participation"
          "Proposals"
          "PendingActions"
          "Attack"
          "Brain"
          "PositionCache" ]

    /// Team fields copied into the view at the barrier and back to the live team after cognition.
    let cognitionTeamFields =
        [ "Tactics"
          "Memory"
          "Cards"
          "SubsUsed"
          "Shape"
          "Directive"
          "Blackboard"
          "Emergent"
          "Intercept"
          "Stats"
          "CFrame"
          "EventWindow"
          "Substitution"
          "LastCarrierSlot"
          "LastRoleAssignmentTick"
          "FormationCache"
          "LateralPairs"
          "OwnPositions"
          "MirroredPositions"
          "FormationTargets"
          "EvaluatorScratch"
          "Latched" ]

    let private copyFrame (live: TeamFrame) =
        { live with
            PosX = Array.copy live.PosX
            PosY = Array.copy live.PosY
            VelX = Array.copy live.VelX
            VelY = Array.copy live.VelY
            PosZ = Array.copy live.PosZ
            VelZ = Array.copy live.VelZ
            TargetVelX = Array.copy live.TargetVelX
            TargetVelY = Array.copy live.TargetVelY
            TargetFacing = Array.copy live.TargetFacing
            JumpRequested = Array.copy live.JumpRequested
            JumpSequence = Array.copy live.JumpSequence
            BodyFacing = Array.copy live.BodyFacing
            BodyAngularVelocity = Array.copy live.BodyAngularVelocity
            BodyAngularAcceleration = Array.copy live.BodyAngularAcceleration
            BodyTravelDistance = Array.copy live.BodyTravelDistance
            GaitPhase = Array.copy live.GaitPhase
            ContactGeneration = Array.copy live.ContactGeneration
            ContactState = Array.copy live.ContactState
            ContactActions = Array.copy live.ContactActions
            Condition = Array.copy live.Condition
            Reserve = Array.copy live.Reserve
            SteerExit = Array.copy live.SteerExit
            MotorCommitUntil = Array.copy live.MotorCommitUntil
            MotorCommitScale = Array.copy live.MotorCommitScale }

    let inline private blit (source: 'T[]) (target: 'T[]) =
        // Span.CopyTo is JIT-inlined to vector moves for unmanaged arrays without Array.Copy's runtime type checks.
        System.ReadOnlySpan<'T>(source).CopyTo(System.Span<'T>(target))

    /// Refills `mine`'s own body arrays from `live` and points `mine`'s shared fields at `live`'s in place.
    let private syncFrame (live: TeamFrame) (mine: TeamFrame) : TeamFrame =
        blit live.PosX mine.PosX
        blit live.PosY mine.PosY
        blit live.VelX mine.VelX
        blit live.VelY mine.VelY
        blit live.PosZ mine.PosZ
        blit live.VelZ mine.VelZ
        blit live.TargetVelX mine.TargetVelX
        blit live.TargetVelY mine.TargetVelY
        blit live.TargetFacing mine.TargetFacing
        blit live.JumpRequested mine.JumpRequested
        blit live.JumpSequence mine.JumpSequence
        blit live.BodyFacing mine.BodyFacing
        blit live.BodyAngularVelocity mine.BodyAngularVelocity
        blit live.BodyAngularAcceleration mine.BodyAngularAcceleration
        blit live.BodyTravelDistance mine.BodyTravelDistance
        blit live.GaitPhase mine.GaitPhase
        blit live.ContactGeneration mine.ContactGeneration
        blit live.ContactState mine.ContactState
        blit live.ContactActions mine.ContactActions
        blit live.Condition mine.Condition
        blit live.Reserve mine.Reserve
        blit live.SteerExit mine.SteerExit
        blit live.MotorCommitUntil mine.MotorCommitUntil
        blit live.MotorCommitScale mine.MotorCommitScale

        mine.ActiveCount <- live.ActiveCount

        // Shared reference fields only change when a brand-new TeamFrame replaces `live`; skip 34 write barriers otherwise.
        if not (obj.ReferenceEquals(mine.ActiveCache, live.ActiveCache)) then
            mine.Mental <- live.Mental
            mine.Intent <- live.Intent
            mine.SteerIntent <- live.SteerIntent
            mine.SteerShapeX <- live.SteerShapeX
            mine.SteerShapeY <- live.SteerShapeY
            mine.SteerMarks <- live.SteerMarks
            mine.SteerCognitive <- live.SteerCognitive
            mine.SteerLaneClear <- live.SteerLaneClear
            mine.ReactAt <- live.ReactAt
            mine.AttentionPeriod <- live.AttentionPeriod
            mine.AttentionPhase <- live.AttentionPhase
            mine.AttentionOwner <- live.AttentionOwner
            mine.Occupancy <- live.Occupancy
            mine.SlotRoles <- live.SlotRoles
            mine.DefensiveRoles <- live.DefensiveRoles
            mine.CollectiveIntents <- live.CollectiveIntents
            mine.SupportX <- live.SupportX
            mine.SupportY <- live.SupportY
            mine.VisibilityTm <- live.VisibilityTm
            mine.VisibilityOpp <- live.VisibilityOpp
            mine.OppsNear <- live.OppsNear
            mine.PressCount <- live.PressCount
            mine.LaneClear <- live.LaneClear
            mine.FaceCone <- live.FaceCone
            mine.ScanFreshness <- live.ScanFreshness
            mine.VisionConeCos <- live.VisionConeCos
            mine.PerceivedTeammates <- live.PerceivedTeammates
            mine.BlindSidePress <- live.BlindSidePress
            mine.ReceptionPlan <- live.ReceptionPlan
            mine.CalloutActive <- live.CalloutActive
            mine.Cognitive <- live.Cognitive
            mine.RoleBias <- live.RoleBias
            mine.RunLookup <- live.RunLookup
            mine.ActiveCache <- live.ActiveCache

        mine

    /// Points everything but the bodies of `view` at `live`'s state.
    let shareTeam (live: TeamWorld) (view: TeamWorld) =
        view.Dive <- live.Dive
        view.Block <- live.Block
        view.PenaltyGuess <- live.PenaltyGuess
        view.Tactics <- live.Tactics
        view.Memory <- live.Memory
        view.Cards <- live.Cards
        view.SubsUsed <- live.SubsUsed
        view.Shape <- live.Shape
        view.Directive <- live.Directive
        view.Blackboard <- live.Blackboard
        view.Emergent <- live.Emergent
        view.Intercept <- live.Intercept
        view.Stats <- live.Stats
        view.CFrame <- live.CFrame
        view.EventWindow <- live.EventWindow
        view.Substitution <- live.Substitution
        view.LastCarrierSlot <- live.LastCarrierSlot
        view.LastRoleAssignmentTick <- live.LastRoleAssignmentTick
        view.FormationCache <- live.FormationCache
        view.LateralPairs <- live.LateralPairs
        view.GoalkeeperSlot <- live.GoalkeeperSlot
        view.OwnPositions <- live.OwnPositions
        view.MirroredPositions <- live.MirroredPositions
        view.FormationTargets <- live.FormationTargets
        view.EvaluatorScratch <- live.EvaluatorScratch
        view.Latched <- live.Latched

    let private syncTeam (live: TeamWorld) (view: TeamWorld) =
        // A substitution can give the live team a new frame; the view then needs copies of the new one.
        view.Frame <-
            if view.Frame.SlotCount <> live.Frame.SlotCount then
                copyFrame live.Frame
            else
                syncFrame live.Frame view.Frame

        shareTeam live view

    let private commitTeam (view: TeamWorld) (live: TeamWorld) =
        live.Tactics <- view.Tactics
        live.Memory <- view.Memory
        live.Cards <- view.Cards
        live.SubsUsed <- view.SubsUsed
        live.Shape <- view.Shape
        live.Directive <- view.Directive
        live.Blackboard <- view.Blackboard
        live.Emergent <- view.Emergent
        live.Intercept <- view.Intercept
        live.Stats <- view.Stats
        live.CFrame <- view.CFrame
        live.EventWindow <- view.EventWindow
        live.Substitution <- view.Substitution
        live.LastCarrierSlot <- view.LastCarrierSlot
        live.LastRoleAssignmentTick <- view.LastRoleAssignmentTick
        live.FormationCache <- view.FormationCache
        live.LateralPairs <- view.LateralPairs
        live.OwnPositions <- view.OwnPositions
        live.MirroredPositions <- view.MirroredPositions
        live.FormationTargets <- view.FormationTargets
        live.EvaluatorScratch <- view.EvaluatorScratch
        live.Latched <- view.Latched

    let private syncWorldDirect (live: World) (view: World) =
        view.State <- live.State
        view.Officials <- live.Officials
        view.NextRestartId <- live.NextRestartId
        view.NextContactId <- live.NextContactId
        view.Delivery <- live.Delivery

    let private syncWorldCopy (live: World) (view: World) =
        MatchState.copyInto live.State view.State
        view.Officials <- live.Officials
        view.NextRestartId <- live.NextRestartId
        view.NextContactId <- live.NextContactId
        view.Delivery <- live.Delivery

    let private journal (world: World) =
        match world.Cognition.Direct with
        | ValueSome direct -> direct.Observation
        | ValueNone -> ObservationBuffer.Deferred world.Observation

    /// The live teams seen through the journal: cognition run before the body, on one thread.
    let direct (world: World) : World =
        match world.Cognition.Direct with
        | ValueSome direct ->
            syncWorldDirect world direct
            direct
        | ValueNone ->
            let direct =
                { world with
                    Observation = ObservationBuffer.Deferred world.Observation }

            world.Cognition.Direct <- ValueSome direct
            direct

    /// Cognition's own copy of the world as the tick began, refreshed in place.
    let refresh (world: World) : World =
        match world.Cognition.View with
        | ValueSome view ->
            syncWorldCopy world view
            syncTeam world.Home view.Home
            syncTeam world.Away view.Away
            view
        | ValueNone ->
            let team (live: TeamWorld) =
                { live with
                    Frame = copyFrame live.Frame }

            let view =
                { world with
                    State = MatchState.clone world.State
                    Home = team world.Home
                    Away = team world.Away
                    Observation = journal world }

            world.Cognition.View <- ValueSome view
            view

    /// Hands the team fields cognition may have reassigned back to the live teams.
    let commit (view: World) (world: World) =
        commitTeam view.Home world.Home
        commitTeam view.Away world.Away
