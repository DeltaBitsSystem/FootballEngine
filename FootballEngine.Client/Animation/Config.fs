namespace FootballEngine.Client.Animation

open System

[<Struct>]
type AnimationConfig =
    { Version: int
      TickSeconds: float32
      WindowTicks: int
      RecoveryWindowTicks: int
      MaxActors: int
      TasksPerActor: int
      StepWidth: float32
      StepReach: float32
      SwingSeconds: float32
      MinSwingSeconds: float32
      SwingSpeedFactor: float32
      StepTrigger: float32
      StepSpeedTrigger: float32
      StepLeadSeconds: float32
      RunFlightSpeed: float32
      RunFlightOverlapSeconds: float32
      MaxLegLeadFraction: float32
      RetargetDistance: float32
      ArmSwing: float32
      ArmBendSpeed: float32
      ArmIdleFlex: float32
      ArmRunFlex: float32
      ArmSwingFlexLimit: float32
      FootSwingPitch: float32
      PivotSensitivity: float32
      PivotTriggerMinimumRatio: float32
      PelvisMaxDrop: float32
      Clearance: float32
      LeanSeconds: float32
      MaxLean: float32
      MaxGazeYaw: float32
      MaxGazePitch: float32
      GazeNearDistance: float32
      NeckShare: float32
      MaxNeckYaw: float32
      MaxNeckPitch: float32
      GazeRate: float32
      HandBlendSeconds: float32
      ThrowLoadingHold: float32
      ThrowHoldUp: float32
      ThrowHoldBack: float32
      ThrowReleaseUp: float32
      ThrowReleaseForward: float32
      ThrowFollowForward: float32
      ThrowFollowDown: float32
      ThrowHandSpacing: float32
      ThrowLoadingArch: float32
      ThrowReleaseLean: float32
      FallToGroundSeconds: float32
      FallGetUpSeconds: float32
      FallClampAngle: float32
      FallPronePitch: float32
      FallSupinePitch: float32
      FallYawLimit: float32
      FallProneThreshold: float32
      FallLegBuckleShare: float32
      FallHipFlex: float32
      FallKneeFlex: float32
      FallArmReach: float32
      FallArmSpread: float32
      FallHandFloor: float32
      FallSupinePivotBack: float32
      StaggerPitch: float32 }

module AnimationConfig =
    let defaultConfig =
        { Version = 3
          TickSeconds =
            1.0f
            / float32 FootballEngine.Core.Match.SimulationClock.defaultClock.SubTicksPerSecond
          WindowTicks = 256
          // Historical playback needs forward headroom, not a second complete live window. Motion matching inside a
          // recovered window extrapolates its trajectory past this headroom rather than doubling the state budget.
          RecoveryWindowTicks = 32
          MaxActors = 22
          TasksPerActor = 4
          StepWidth = 0.12f
          StepReach = 0.62f
          SwingSeconds = 0.38f
          MinSwingSeconds = 0.14f
          SwingSpeedFactor = 0.35f
          StepTrigger = 0.12f
          StepSpeedTrigger = 0.015f
          StepLeadSeconds = 0.10f
          RunFlightSpeed = 3.6f
          RunFlightOverlapSeconds = 0.035f
          MaxLegLeadFraction = 0.50f
          RetargetDistance = 0.08f
          ArmSwing = 0.90f
          ArmBendSpeed = 0.20f
          ArmIdleFlex = 0.24f
          ArmRunFlex = 1.50f
          ArmSwingFlexLimit = 0.45f
          FootSwingPitch = 0.40f
          PivotSensitivity = 0.045f
          PivotTriggerMinimumRatio = 0.4f
          PelvisMaxDrop = 0.08f
          Clearance = 0.12f
          LeanSeconds = 0.18f
          MaxLean = 0.22f
          MaxGazeYaw = 0.85f
          MaxGazePitch = 0.30f
          GazeNearDistance = 3.0f
          NeckShare = 0.45f
          MaxNeckYaw = 0.38f
          MaxNeckPitch = 0.18f
          GazeRate = 3.5f
          // About half a running arm cycle: the arms recover into the swing instead of snapping back to it.
          HandBlendSeconds = 0.30f
          // The hands reach the held ball before the release starts, so the release accelerates from a pose
          // rather than jumping from the wind-up to the release point at the commit tick.
          ThrowLoadingHold = 0.70f
          // The ball is carried just above the crown so the wind-up reads as holding the ball, not the forehead.
          ThrowHoldUp = 0.12f
          // Loaded arms go behind the head; a shallower load leaves no visible wind-up.
          ThrowHoldBack = 0.22f
          // Released straight above the forehead, the arms fully extended overhead as in a two-handed throw.
          ThrowReleaseUp = 0.22f
          // The ball leaves slightly ahead of the head, so it travels forward rather than over the thrower's crown.
          ThrowReleaseForward = 0.25f
          // The follow-through extends the arms out in front of the chest; a shorter reach leaves the hands tucked in.
          ThrowFollowForward = 0.45f
          // The follow-through ends slightly below chest centre, where a completed throw leaves the hands.
          ThrowFollowDown = 0.05f
          // A ball is about 0.22 m across; each hand sits 0.12 m from its centre so the palms clear its surface.
          ThrowHandSpacing = 0.12f
          // 12 degrees: enough back arch for the loaded arms to clear the head, small enough to keep the chest upright.
          ThrowLoadingArch = 0.2094f
          // 15 degrees: the forward drive through the release, kept modest because the feet stay planted.
          ThrowReleaseLean = 0.2618f
          // Matches the Core fall timing: the body reaches the ground this long after the contact.
          FallToGroundSeconds = 0.45f
          // Matches Core's GetUpSeconds; the rise is the last part of the task, so the body is back on its feet at its end.
          FallGetUpSeconds = 0.9f
          // The toes are carried clear of the pitch only once the topple is well under way: a clamp from the first
          // subtick would lift the whole body and the head would rise before it fell. 30 degrees is the angle at
          // which the lift is complete and the toes are on the pitch.
          FallClampAngle = 0.5236f
          // 85 degrees prone: the body lies on its front with the hips a few degrees off the ground.
          FallPronePitch = 1.4835f
          // 80 degrees supine: a backward fall stops a little earlier because the head rests on the pitch first.
          FallSupinePitch = 1.3963f
          // 45 degrees: a fall turns the body toward the push, but a larger turn would read as a spin.
          FallYawLimit = 0.7854f
          // A push within about 107 degrees of the facing lands the body face down; beyond it the body falls on its back.
          FallProneThreshold = -0.3f
          // Knees buckle in the first half of the topple, before the body has tipped far enough to fall.
          FallLegBuckleShare = 0.5f
          // 30 degrees of hip flexion: the legs fold under the falling pelvis without the thighs leaving the topple.
          FallHipFlex = 0.5236f
          // 50 degrees of knee flexion: the shins fold back so the feet trail the knees to the ground.
          FallKneeFlex = 0.8727f
          // 0.45 m: the prone hands land ahead of the shoulders, about where an outstretched arm meets the pitch.
          FallArmReach = 0.45f
          // 0.5 m: supine hands land out to the sides, clear of the torso so the body does not roll onto them.
          FallArmSpread = 0.5f
          // A hand flat on the pitch sits about its own thickness above it; the arms are solved to this height.
          FallHandFloor = 0.06f
          // A supine body starts with its head a few centimetres behind the root along the push, so a pivot at the
          // root would lift the head before it fell. Shifting the pivot back by this much keeps the head falling
          // from the contact, the same as the prone topple.
          FallSupinePivotBack = 0.06f
          // 13 degrees: a stagger is a visible lean against the push, small enough that the feet stay planted.
          StaggerPitch = 0.2269f }

    let validate config =
        if
            config.Version <> 3
            || config.WindowTicks < 128
            || config.WindowTicks > 256
            || config.RecoveryWindowTicks < 16
            || config.RecoveryWindowTicks > 128
            || config.MaxActors < 22
            || config.MaxActors > 64
            || config.TasksPerActor < 2
            || config.TasksPerActor > 4
        then
            Error "unsupported animation capacity or version"
        elif
            not (Single.IsFinite config.TickSeconds)
            || not (
                Single.IsFinite config.StepWidth
                && Single.IsFinite config.StepReach
                && Single.IsFinite config.SwingSeconds
                && Single.IsFinite config.MinSwingSeconds
                && Single.IsFinite config.SwingSpeedFactor
                && Single.IsFinite config.StepTrigger
                && Single.IsFinite config.StepSpeedTrigger
                && Single.IsFinite config.StepLeadSeconds
                && Single.IsFinite config.RunFlightSpeed
                && Single.IsFinite config.RunFlightOverlapSeconds
                && Single.IsFinite config.MaxLegLeadFraction
                && Single.IsFinite config.RetargetDistance
                && Single.IsFinite config.ArmSwing
                && Single.IsFinite config.ArmBendSpeed
                && Single.IsFinite config.ArmIdleFlex
                && Single.IsFinite config.ArmRunFlex
                && Single.IsFinite config.ArmSwingFlexLimit
                && Single.IsFinite config.FootSwingPitch
                && Single.IsFinite config.PivotSensitivity
                && Single.IsFinite config.PivotTriggerMinimumRatio
                && Single.IsFinite config.PelvisMaxDrop
                && Single.IsFinite config.Clearance
                && Single.IsFinite config.LeanSeconds
                && Single.IsFinite config.MaxLean
                && Single.IsFinite config.MaxGazeYaw
                && Single.IsFinite config.MaxGazePitch
                && Single.IsFinite config.GazeNearDistance
                && Single.IsFinite config.NeckShare
                && Single.IsFinite config.MaxNeckYaw
                && Single.IsFinite config.MaxNeckPitch
                && Single.IsFinite config.GazeRate
                && Single.IsFinite config.HandBlendSeconds
                && Single.IsFinite config.ThrowLoadingHold
                && Single.IsFinite config.ThrowHoldUp
                && Single.IsFinite config.ThrowHoldBack
                && Single.IsFinite config.ThrowReleaseUp
                && Single.IsFinite config.ThrowReleaseForward
                && Single.IsFinite config.ThrowFollowForward
                && Single.IsFinite config.ThrowFollowDown
                && Single.IsFinite config.ThrowHandSpacing
                && Single.IsFinite config.ThrowLoadingArch
                && Single.IsFinite config.ThrowReleaseLean
                && Single.IsFinite config.FallToGroundSeconds
                && Single.IsFinite config.FallGetUpSeconds
                && Single.IsFinite config.FallClampAngle
                && Single.IsFinite config.FallPronePitch
                && Single.IsFinite config.FallSupinePitch
                && Single.IsFinite config.FallYawLimit
                && Single.IsFinite config.FallProneThreshold
                && Single.IsFinite config.FallLegBuckleShare
                && Single.IsFinite config.FallHipFlex
                && Single.IsFinite config.FallKneeFlex
                && Single.IsFinite config.FallArmReach
                && Single.IsFinite config.FallArmSpread
                && Single.IsFinite config.FallHandFloor
                && Single.IsFinite config.FallSupinePivotBack
                && Single.IsFinite config.StaggerPitch
            )
            || config.TickSeconds <= 0.0f
            || config.StepWidth <= 0.0f
            || config.StepReach <= config.StepWidth
            || config.SwingSeconds <= config.TickSeconds
            || config.MinSwingSeconds < config.TickSeconds
            || config.MinSwingSeconds > config.SwingSeconds
            || config.SwingSpeedFactor < 0.0f
            || config.StepTrigger <= 0.0f
            || config.StepSpeedTrigger < 0.0f
            || config.StepLeadSeconds < 0.0f
            || config.RunFlightSpeed <= 0.0f
            || config.RunFlightOverlapSeconds < 0.0f
            || config.RunFlightOverlapSeconds >= config.MinSwingSeconds
            || config.MaxLegLeadFraction <= 0.0f
            || config.MaxLegLeadFraction > 1.0f
            || config.RetargetDistance <= 0.0f
            || config.ArmSwing < 0.0f
            || config.ArmBendSpeed <= 0.0f
            || config.ArmIdleFlex <= 0.0f
            || config.ArmRunFlex <= config.ArmIdleFlex
            || config.ArmRunFlex >= MathF.PI
            || config.ArmSwingFlexLimit <= 0.0f
            || config.ArmSwingFlexLimit > 0.5f
            || config.FootSwingPitch < 0.0f
            || config.FootSwingPitch > 0.5f
            || config.PivotSensitivity < 0.0f
            || config.PivotTriggerMinimumRatio <= 0.0f
            || config.PivotTriggerMinimumRatio > 1.0f
            || config.PelvisMaxDrop < 0.0f
            || config.PelvisMaxDrop > 0.2f
            || config.LeanSeconds <= 0.0f
            || config.Clearance < 0.0f
            || config.Clearance > 1.0f
            || config.MaxLean <= 0.0f
            || config.MaxLean >= MathF.PI * 0.5f
            || config.MaxGazeYaw <= 0.0f
            || config.MaxGazeYaw >= MathF.PI
            || config.MaxGazePitch <= 0.0f
            || config.MaxGazePitch >= MathF.PI * 0.5f
            || config.GazeNearDistance <= 0.0f
            || config.NeckShare <= 0.0f
            || config.NeckShare >= 1.0f
            || config.MaxNeckYaw <= 0.0f
            || config.MaxNeckYaw > config.MaxGazeYaw
            || config.MaxNeckPitch <= 0.0f
            || config.MaxNeckPitch > config.MaxGazePitch
            || config.GazeRate <= 0.0f
            || config.HandBlendSeconds < config.TickSeconds
            || config.ThrowLoadingHold <= 0.0f
            || config.ThrowLoadingHold > 1.0f
            || config.ThrowHoldUp < 0.0f
            || config.ThrowHoldUp > 1.0f
            || config.ThrowHoldBack < 0.0f
            || config.ThrowHoldBack > 1.0f
            || config.ThrowReleaseUp < 0.0f
            || config.ThrowReleaseUp > 1.0f
            || config.ThrowReleaseForward < 0.0f
            || config.ThrowReleaseForward > 1.0f
            || config.ThrowFollowForward < 0.0f
            || config.ThrowFollowForward > 1.0f
            || config.ThrowFollowDown < 0.0f
            || config.ThrowFollowDown > 1.0f
            || config.ThrowHandSpacing < 0.0f
            || config.ThrowHandSpacing > 0.5f
            || config.ThrowLoadingArch < 0.0f
            || config.ThrowLoadingArch >= MathF.PI * 0.5f
            || config.ThrowReleaseLean < 0.0f
            || config.ThrowReleaseLean >= MathF.PI * 0.5f
            || config.FallToGroundSeconds <= 0.0f
            || config.FallGetUpSeconds <= 0.0f
            || config.FallClampAngle <= 0.0f
            || config.FallClampAngle >= MathF.PI * 0.5f
            || config.FallPronePitch <= 0.0f
            || config.FallPronePitch >= MathF.PI * 0.5f
            || config.FallSupinePitch <= 0.0f
            || config.FallSupinePitch >= MathF.PI * 0.5f
            || config.FallYawLimit < 0.0f
            || config.FallYawLimit >= MathF.PI * 0.5f
            || config.FallProneThreshold < -1.0f
            || config.FallProneThreshold > 1.0f
            || config.FallLegBuckleShare <= 0.0f
            || config.FallLegBuckleShare > 1.0f
            || config.FallHipFlex < 0.0f
            || config.FallHipFlex >= MathF.PI * 0.5f
            || config.FallKneeFlex < 0.0f
            || config.FallKneeFlex >= MathF.PI * 0.5f
            || config.FallArmReach < 0.0f
            || config.FallArmReach > 1.0f
            || config.FallArmSpread < 0.0f
            || config.FallArmSpread > 1.0f
            || config.FallHandFloor < 0.0f
            || config.FallHandFloor > 0.3f
            || config.FallSupinePivotBack < 0.0f
            || config.FallSupinePivotBack > 0.2f
            || config.StaggerPitch < 0.0f
            || config.StaggerPitch >= MathF.PI * 0.5f
        then
            Error "invalid animation timing or geometry"
        else
            Ok()
