namespace FootballEngine.Client.Animation

open System

[<Struct>]
type AnimationConfig =
    {
        Version: int
        TickSeconds: float32
        WindowTicks: int
        RecoveryWindowTicks: int
        MaxActors: int
        TasksPerActor: int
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
        MaxGazeYaw: float32
        MaxGazePitch: float32
        GazeNearDistance: float32
        GazeRate: float32
        HandBlendSeconds: float32
        ThrowLoadingHold: float32
        /// How far in front of the chest (m) the ball passes on its way up to a throw.
        ThrowLiftForward: float32
        ThrowHoldUp: float32
        ThrowHoldBack: float32
        ThrowReleaseUp: float32
        ThrowReleaseForward: float32
        ThrowFollowForward: float32
        ThrowFollowDown: float32
        ThrowHandSpacing: float32
        ThrowLoadingArch: float32
        ThrowReleaseLean: float32
        FallProneThreshold: float32
        FallHandFloor: float32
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
        /// Time an arm holding another player off stays out after the last contact.
        BraceHoldSeconds: float32
        /// Goalkeeper: least time (s) on the pitch after the ball that makes a save a dive, how far (m) the ball has to be
        /// for him to dive rather than catch it upright, and half the spacing between his palms (m).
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
          // Half before the instant sought, for the feet to settle over, and half after it, for the second the matcher
          // looks ahead.
          RecoveryWindowTicks = 128
          // Twenty-two players and the three officials, who move through the same boundary.
          MaxActors = 25
          TasksPerActor = 4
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
          // Neck and shoulders together look a little past square: the end of a check over the shoulder.
          MaxGazeYaw = 1.75f
          MaxGazePitch = 0.30f
          GazeNearDistance = 3.0f
          // Eyes and neck cross to a shoulder in a fifth of a second.
          GazeRate = 9.0f
          // About half a running arm cycle: the arms recover into the swing instead of snapping back to it.
          HandBlendSeconds = 0.30f
          // The hands reach the held ball before the release starts, so the release accelerates from a pose
          // rather than jumping from the wind-up to the release point at the commit tick.
          ThrowLoadingHold = 0.70f
          // An elbow's length in front of the chest, clear of the shoulders.
          ThrowLiftForward = 0.42f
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
          // A push within about 107 degrees of the facing lands the body face down; beyond it the body falls on its back.
          FallProneThreshold = -0.3f
          // A hand flat on the pitch sits about its own thickness above it; the arms are solved to this height.
          FallHandFloor = 0.06f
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
          // Core tells of a shield's contacts 0.45 s apart; shorter than that the arm would flap between them.
          BraceHoldSeconds = 0.35f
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
                Single.IsFinite config.PelvisMaxDrop
                && Single.IsFinite config.AnkleDorsiflexion
                && Single.IsFinite config.AnklePlantarflexion
                && Single.IsFinite config.AnkleToeOut
                && Single.IsFinite config.AnkleToeIn
                && Single.IsFinite config.AnkleInversion
                && Single.IsFinite config.AnkleEversion
                && Single.IsFinite config.AnkleSoftBand
                && Single.IsFinite config.MaxGazeYaw
                && Single.IsFinite config.MaxGazePitch
                && Single.IsFinite config.GazeNearDistance
                && Single.IsFinite config.GazeRate
                && Single.IsFinite config.HandBlendSeconds
                && Single.IsFinite config.ThrowLoadingHold
                && Single.IsFinite config.ThrowLiftForward
                && Single.IsFinite config.ThrowHoldUp
                && Single.IsFinite config.ThrowHoldBack
                && Single.IsFinite config.ThrowReleaseUp
                && Single.IsFinite config.ThrowReleaseForward
                && Single.IsFinite config.ThrowFollowForward
                && Single.IsFinite config.ThrowFollowDown
                && Single.IsFinite config.ThrowHandSpacing
                && Single.IsFinite config.ThrowLoadingArch
                && Single.IsFinite config.ThrowReleaseLean
                && Single.IsFinite config.FallProneThreshold
                && Single.IsFinite config.FallHandFloor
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
                && Single.IsFinite config.BraceHoldSeconds
                && Single.IsFinite config.DiveGetUpSeconds
                && Single.IsFinite config.DiveMinReachMeters
                && Single.IsFinite config.KeeperHandSpacing
                && Single.IsFinite config.HeaderCockPitch
                && Single.IsFinite config.HeaderStrikePitch
                && Single.IsFinite config.LandingDrop
                && Single.IsFinite config.LandingDurationSeconds
            )
            || config.TickSeconds <= 0.0f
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
            || config.MaxGazeYaw <= 0.0f
            || config.MaxGazeYaw >= MathF.PI
            || config.MaxGazePitch <= 0.0f
            || config.MaxGazePitch >= MathF.PI * 0.5f
            || config.GazeNearDistance <= 0.0f
            || config.GazeRate <= 0.0f
            || config.HandBlendSeconds < config.TickSeconds
            || config.ThrowLoadingHold <= 0.0f
            || config.ThrowLoadingHold > 1.0f
            || config.ThrowLiftForward < 0.0f
            || config.ThrowLiftForward > 1.0f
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
            || config.FallProneThreshold < -1.0f
            || config.FallProneThreshold > 1.0f
            || config.FallHandFloor < 0.0f
            || config.FallHandFloor > 0.3f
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
            || config.BraceHoldSeconds < 0.0f
            || config.BraceHoldSeconds > 2.0f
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
