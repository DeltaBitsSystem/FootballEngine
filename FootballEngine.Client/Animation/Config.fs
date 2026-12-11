namespace FootballEngine.Client.Animation

open System

/// One held shape of the get-up: the body's topple angle toward the push, and the hip and knee flexion in radians.
/// The legs are set by their own angles rather than folding with the topple, so the thighs can stay on the pitch
/// while the chest rises, or stand vertical under hips held over the knees.
[<Struct>]
type GetUpPose =
    { Pitch: float32
      Hip: float32
      Knee: float32 }

[<Struct>]
type AnimationConfig =
    {
        Version: int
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
        /// How far a foot may turn against its shin from the bind (radians): flexion about the ankle's hinge, turn
        /// about the shin's long axis and roll about the foot's own length, each its own way.
        AnkleDorsiflexion: float32
        AnklePlantarflexion: float32
        AnkleToeOut: float32
        AnkleToeIn: float32
        AnkleInversion: float32
        AnkleEversion: float32
        /// Share of each ankle range, at its end, over which the limit eases in instead of stopping the foot dead.
        AnkleSoftBand: float32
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
        /// The get-up in four stages, as shares of FallGetUpSeconds: the push off the pitch ends at the first share,
        /// the legs tucked under the body at the second, the crouch over the feet at the third, and he stands at the end.
        FallPushUpShare: float32
        FallTuckShare: float32
        FallCrouchShare: float32
        /// Prone: on straight arms with the toes on the pitch, then on hands and knees.
        FallPushUpPose: GetUpPose
        FallKneelPose: GetUpPose
        /// Supine: sitting up on the hands with the legs along the pitch, then with the feet drawn in to the hips.
        FallSitUpPose: GetUpPose
        FallSitTuckPose: GetUpPose
        /// Both rise through the same crouch over the feet; a supine body rolls forward into it, against the push.
        FallCrouchPose: GetUpPose
        /// A prone hand pushes from this far ahead of its shoulder; a supine hand from this far behind it.
        FallSupportReach: float32
        FallSitUpBack: float32
        StaggerPitch: float32
        /// Body contacts: chest lean (radians) into the other player, the turn that leads with the near shoulder,
        /// the hip drop (metres at 1.8 m stature) and how far the near hand goes out toward him.
        BracePitch: float32
        BraceTwist: float32
        BraceDrop: float32
        BraceArmReach: float32
        /// The near hand sits this far below its shoulder: an arm bar, not a stiff arm.
        BraceHandDrop: float32
        /// Standing tackle: chest lean over the lunging leg and hip drop.
        LungePitch: float32
        LungeDrop: float32
        /// Sliding tackle: how far the chest leans back, how far the hips drop (metres at 1.8 m stature), how far
        /// behind the hip the trailing foot tucks, and how far behind the shoulder the trailing hand meets the pitch.
        SlidePitch: float32
        SlideDrop: float32
        SlideTuckBack: float32
        SlideHandBack: float32
        /// Share of the leg's length the leading leg of a slide reaches with: nearly straight, never locked.
        SlideLegExtension: float32
        /// Seconds a slider takes from sitting on the pitch to his run, at the end of the time Core keeps him down.
        SlideGetUpSeconds: float32
        /// Shortest time a body contact or tackle takes to build up in the body, in seconds.
        ContactRampSeconds: float32
        /// Goalkeeper dive: horizontal topple angle (radians), leg flexions while stretched, get-up duration (s),
        /// horizontal reach threshold (m) above which a keeper dives rather than catching upright, and half-spacing between palms (m).
        DivePitch: float32
        DiveHipFlex: float32
        DiveKneeFlex: float32
        DiveGetUpSeconds: float32
        DiveMinReachMeters: float32
        KeeperHandSpacing: float32
        /// Header: backward arch (radians) before contact and forward snap (radians) through the ball.
        HeaderCockPitch: float32
        HeaderStrikePitch: float32
        /// Landing from a jump: hip drop (metres at 1.8 m stature) and absorption duration (s).
        LandingDrop: float32
        LandingDurationSeconds: float32
    }

module AnimationConfig =
    let defaultConfig =
        { Version = 4
          TickSeconds =
            1.0f
            / float32 FootballEngine.Core.Match.SimulationClock.defaultClock.SubTicksPerSecond
          WindowTicks = 256
          // Historical playback needs forward headroom, not a second complete live window. Motion matching inside a
          // recovered window extrapolates its trajectory past this headroom rather than doubling the state budget.
          RecoveryWindowTicks = 32
          // Twenty-two players and the three officials, who move through the same boundary.
          MaxActors = 25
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
          // A loaded ankle passes 35 degrees of dorsiflexion in a lunge and a jog's mid-stance reaches 25: with the
          // soft band starting at 70 % of the limit, a 30 degree limit lifted planted heels 2 cm mid-stance. Past 40 the
          // foot folds onto the shin, as the authored swing did at 73.
          AnkleDorsiflexion = 0.70f
          // Toe-off and a pointed instep reach about 50 degrees of plantar flexion.
          AnklePlantarflexion = 0.87f
          // The tibia's own outward torsion, 15 to 25 degrees, and the foot's joints point the toes out of the knee's
          // plane by up to about 35 degrees, and barely in: a foot turned in against its knee reads as pigeon-toed, so
          // a turn comes from the hip and knee instead. A 20 degree limit pulled the captured jog's feet, which stand
          // 18 out of the knee, a few degrees in.
          AnkleToeOut = 0.61f
          AnkleToeIn = 0.035f
          // The subtalar joint and the forefoot invert about 25 degrees and evert about 20, enough for a sole flat
          // under a stance as wide as the capture's idle; a hard cut leans the shin further and the sole rolls onto
          // its edge for the rest, as a real one does.
          AnkleInversion = 0.44f
          AnkleEversion = 0.35f
          // The last 30 % of each range eases in, so a foot meeting its limit decelerates instead of stopping.
          AnkleSoftBand = 0.3f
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
          // Pushing up, tucking the legs and standing takes about a second and a half. The rise ends with Core's task,
          // so it begins in Core's time on the ground (at least a second) before Core's 0.9 s GetUpSeconds.
          FallGetUpSeconds = 1.5f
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
          // Over half the rise is spent on the pitch, the hands bearing weight; the last quarter is the stand itself.
          FallPushUpShare = 0.3f
          FallTuckShare = 0.55f
          FallCrouchShare = 0.75f
          // 69 degrees: the chest is high enough for straight arms to reach the pitch while the toes stay on it.
          FallPushUpPose =
            { Pitch = 1.2f
              Hip = 0.0f
              Knee = 0.0f }
          // A flat back over vertical thighs and shins along the pitch: the hip flexion cancels the topple, the knee
          // is a right angle.
          FallKneelPose =
            { Pitch = 1.25f
              Hip = 1.25f
              Knee = 1.5708f }
          // 43 degrees back, with the hip flexed by as much so the legs stay along the pitch.
          FallSitUpPose =
            { Pitch = 0.75f
              Hip = 0.75f
              Knee = 0.0f }
          // Knees up and heels drawn to the hips: the shape a seated player rocks forward from onto his feet.
          FallSitTuckPose =
            { Pitch = 0.85f
              Hip = 1.6f
              Knee = 2.8f }
          // Thighs near level and the chest 34 degrees forward over the feet: the crouch a player stands out of.
          FallCrouchPose =
            { Pitch = 0.6f
              Hip = 2.1f
              Knee = 2.1f }
          FallSupportReach = 0.15f
          FallSitUpBack = 0.3f
          // 13 degrees: a stagger is a visible lean against the push, small enough that the feet stay planted.
          StaggerPitch = 0.2269f
          // 15 degrees: enough to read as weight put into the other player, little enough to keep the feet under him.
          BracePitch = 0.2618f
          // 23 degrees: the near shoulder leads; a full side-on turn would show the back to the ball.
          BraceTwist = 0.4f
          // A few centimetres lower is a stronger base; more would read as a crouch rather than a challenge.
          BraceDrop = 0.06f
          // About half an arm: the forearm holds the opponent off without reaching for his shirt.
          BraceArmReach = 0.35f
          BraceHandDrop = 0.2f
          // 20 degrees over the lunging leg; the reach comes mostly from the leg and the dropped hips.
          LungePitch = 0.35f
          LungeDrop = 0.12f
          // 40 degrees back: down on the hip with the chest still up to see the ball.
          SlidePitch = 0.7f
          // From standing hip height to a few hand widths off the pitch: the slider sits on the trailing leg.
          SlideDrop = 0.6f
          // The trailing foot folds in just behind its hip, so the shin lies under the thigh.
          SlideTuckBack = 0.15f
          // The trailing hand takes weight a little behind its shoulder, the way a seated player props himself.
          SlideHandBack = 0.1f
          SlideLegExtension = 0.95f
          // Quicker than the get-up from a fall: he is already sitting on one tucked leg with a hand down, so he
          // pushes once and is up. Easing the whole time down out instead slowly stood him up while still gliding.
          SlideGetUpSeconds = 0.8f
          // Core announces a contain one subtick ahead; a lean and a hip drop built in 25 ms read as a joint popping.
          // A fifth of a second is a quick human weight shift, and the peak then lands just after the contact.
          ContactRampSeconds = 0.2f
          // 81 degrees: stretched nearly flat toward the post without burying the face in the pitch.
          DivePitch = 1.42f
          // Extended athletic dive legs, unlike a crumpled fall.
          DiveHipFlex = 0.15f
          DiveKneeFlex = 0.25f
          DiveGetUpSeconds = 0.85f
          // Shots within 65 cm of the keeper's centre are gathered on his feet; wider shots draw a dive.
          DiveMinReachMeters = 0.65f
          // Half a ball's width between the palms around the ball centre.
          KeeperHandSpacing = 0.10f
          // 18 degrees back to load the neck and torso, then 26 degrees forward into the ball at contact.
          HeaderCockPitch = 0.314f
          HeaderStrikePitch = 0.454f
          // 14 cm absorption crouch over a quarter of a second when touching down from a jump.
          LandingDrop = 0.14f
          LandingDurationSeconds = 0.25f }

    // A pitch past a right angle would bury the head, and a joint folded past 165 degrees passes through the limb.
    let private getUpPose (pose: GetUpPose) =
        Single.IsFinite pose.Pitch
        && Single.IsFinite pose.Hip
        && Single.IsFinite pose.Knee
        && abs pose.Pitch < MathF.PI * 0.5f
        && pose.Hip >= 0.0f
        && pose.Hip <= 2.88f
        && pose.Knee >= 0.0f
        && pose.Knee <= 2.88f

    let validate config =
        if
            config.Version <> 4
            || config.WindowTicks < 128
            || config.WindowTicks > 256
            || config.RecoveryWindowTicks < 16
            || config.RecoveryWindowTicks > 128
            || config.MaxActors < 25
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
                && Single.IsFinite config.AnkleDorsiflexion
                && Single.IsFinite config.AnklePlantarflexion
                && Single.IsFinite config.AnkleToeOut
                && Single.IsFinite config.AnkleToeIn
                && Single.IsFinite config.AnkleInversion
                && Single.IsFinite config.AnkleEversion
                && Single.IsFinite config.AnkleSoftBand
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
                && Single.IsFinite config.FallPushUpShare
                && Single.IsFinite config.FallTuckShare
                && Single.IsFinite config.FallCrouchShare
                && Single.IsFinite config.FallSupportReach
                && Single.IsFinite config.FallSitUpBack
                && Single.IsFinite config.StaggerPitch
                && Single.IsFinite config.BracePitch
                && Single.IsFinite config.BraceTwist
                && Single.IsFinite config.BraceDrop
                && Single.IsFinite config.BraceArmReach
                && Single.IsFinite config.BraceHandDrop
                && Single.IsFinite config.LungePitch
                && Single.IsFinite config.LungeDrop
                && Single.IsFinite config.SlidePitch
                && Single.IsFinite config.SlideDrop
                && Single.IsFinite config.SlideTuckBack
                && Single.IsFinite config.SlideHandBack
                && Single.IsFinite config.SlideLegExtension
                && Single.IsFinite config.SlideGetUpSeconds
                && Single.IsFinite config.ContactRampSeconds
                && Single.IsFinite config.DivePitch
                && Single.IsFinite config.DiveHipFlex
                && Single.IsFinite config.DiveKneeFlex
                && Single.IsFinite config.DiveGetUpSeconds
                && Single.IsFinite config.DiveMinReachMeters
                && Single.IsFinite config.KeeperHandSpacing
                && Single.IsFinite config.HeaderCockPitch
                && Single.IsFinite config.HeaderStrikePitch
                && Single.IsFinite config.LandingDrop
                && Single.IsFinite config.LandingDurationSeconds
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
            || [| config.AnkleDorsiflexion
                  config.AnklePlantarflexion
                  config.AnkleToeOut
                  config.AnkleToeIn
                  config.AnkleInversion
                  config.AnkleEversion |]
               |> Array.exists (fun limit -> limit <= 0.0f || limit >= MathF.PI * 0.5f)
            || config.AnkleSoftBand < 0.0f
            || config.AnkleSoftBand >= 1.0f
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
            || config.FallPushUpShare <= 0.0f
            || config.FallTuckShare <= config.FallPushUpShare
            || config.FallCrouchShare <= config.FallTuckShare
            || config.FallCrouchShare >= 1.0f
            || not (getUpPose config.FallPushUpPose)
            || not (getUpPose config.FallKneelPose)
            || not (getUpPose config.FallSitUpPose)
            || not (getUpPose config.FallSitTuckPose)
            || not (getUpPose config.FallCrouchPose)
            || config.FallSupportReach < 0.0f
            || config.FallSupportReach > 0.6f
            || config.FallSitUpBack < 0.0f
            || config.FallSitUpBack > 0.6f
            || config.StaggerPitch < 0.0f
            || config.StaggerPitch >= MathF.PI * 0.5f
            // Leans past 45 degrees would topple a standing player; drops past 25 cm fold the knee through the thigh.
            || config.BracePitch < 0.0f
            || config.BracePitch > MathF.PI * 0.25f
            || config.LungePitch < 0.0f
            || config.LungePitch > MathF.PI * 0.25f
            || config.BraceTwist < 0.0f
            || config.BraceTwist > MathF.PI * 0.5f
            || config.BraceDrop < 0.0f
            || config.BraceDrop > 0.25f
            || config.LungeDrop < 0.0f
            || config.LungeDrop > 0.25f
            || config.BraceArmReach < 0.0f
            || config.BraceArmReach > 0.7f
            || config.BraceHandDrop < 0.0f
            || config.BraceHandDrop > 0.5f
            || config.SlidePitch <= 0.0f
            || config.SlidePitch >= MathF.PI * 0.5f
            // A drop past 80 cm would put the hips under the pitch; tucks and props past 40 cm leave the body.
            || config.SlideDrop < 0.0f
            || config.SlideDrop > 0.8f
            || config.SlideTuckBack < 0.0f
            || config.SlideTuckBack > 0.4f
            || config.SlideHandBack < 0.0f
            || config.SlideHandBack > 0.4f
            || config.SlideLegExtension <= 0.5f
            || config.SlideLegExtension > 1.0f
            || config.SlideGetUpSeconds <= 0.0f
            || config.ContactRampSeconds < 0.0f
            || config.ContactRampSeconds > 1.0f
            || config.DivePitch <= 0.0f
            || config.DivePitch >= MathF.PI * 0.5f
            || config.DiveHipFlex < 0.0f
            || config.DiveHipFlex > 1.5f
            || config.DiveKneeFlex < 0.0f
            || config.DiveKneeFlex > 2.0f
            || config.DiveGetUpSeconds <= 0.0f
            || config.DiveMinReachMeters < 0.0f
            || config.DiveMinReachMeters > 2.0f
            || config.KeeperHandSpacing <= 0.0f
            || config.KeeperHandSpacing > 0.3f
            || config.HeaderCockPitch < 0.0f
            || config.HeaderCockPitch > MathF.PI * 0.3f
            || config.HeaderStrikePitch < 0.0f
            || config.HeaderStrikePitch > MathF.PI * 0.35f
            || config.LandingDrop < 0.0f
            || config.LandingDrop > 0.35f
            || config.LandingDurationSeconds <= 0.0f
            || config.LandingDurationSeconds > 1.0f
        then
            Error "invalid animation timing or geometry"
        else
            Ok()
