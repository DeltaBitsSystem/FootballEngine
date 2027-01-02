namespace FootballEngine.Client.Animation

open FootballEngine

open System
open System.Collections.Generic
open System.Numerics
open FootballEngine.Core.Match

/// Presentation of retargeted capture on top of Core roots. Kept apart from AnimationConfig so the support planner's
/// identity hash, which keys motion checkpoints, does not change when only the mocap layer is retuned.
type MatchingConfig =
    {
        SearchIntervalTicks: int
        /// Ticks a chain started by a seek runs before the instant asked for, and the longest gap it plays through
        /// rather than starting again.
        WarmupTicks: int
        CatchUpTicks: int
        /// Normalised cost a candidate must save over continuing before the pose jumps to it.
        SwitchMargin: float32
        /// Extra saving a switch needs right after another, fading over the dwell: a clip is given a step to play.
        DwellMargin: float32
        DwellSeconds: float32
        /// Gap (cycles) between Core's stride and the capture's past which a clip may be left at once.
        DwellPhaseGap: float32
        InertialHalfLife: float32
        Footwork: FootworkConfig
        BallInteraction: BallInteractionConfig
        Posture: PostureConfig
        Carriage: CarriageConfig
        MinPlaybackRate: float32
        MaxPlaybackRate: float32
        TrajectoryWeight: float32
        FacingWeight: float32
        FootPositionWeight: float32
        FootVelocityWeight: float32
        PelvisVelocityWeight: float32
        /// Weight of Core's stride phase against the capture's, so the foot Core touches the ball with is the one
        /// swinging in the pose.
        PhaseWeight: float32
        /// Weight of a man's guard against the capture's: a goalkeeper set for a shot and a defender facing up the ball
        /// have repertoires of their own.
        GuardWeight: float32
        /// Seconds over which playback rate closes the gap between the capture's stride phase and Core's.
        PhaseLockSeconds: float32
        /// Root speed below which Core's stride clock holds, so phase says nothing about the legs.
        CyclingSpeed: float32
        /// Playback rate change allowed per second; a step change of rate is a step change of every joint's velocity.
        RateSlewPerSecond: float32
        /// Root speed from which playback follows Core's cadence instead of its speed.
        RunningSpeed: float32
        MinimumJumpFrames: int
        /// Capture a candidate must still have ahead of it, so continuing never runs out before the next search.
        HeadroomFrames: int
        /// Longest and shortest time (s) a foot takes over a ball it sees coming, and the time it takes to leave it.
        TouchLeadSeconds: float32
        TouchSwingSeconds: float32
        TouchRecoverSeconds: float32
        /// Height (m at standard stature) from the sole to the part of the boot that meets the ball.
        BootContactHeight: float32
        /// Distance (m at standard stature) from the middle of the sole to the boot's toe and to its side.
        BootLength: float32
        BootHalfWidth: float32
        /// Furthest (m at standard stature) the hips go after a ball the leg alone cannot reach.
        LungeReach: float32
        /// How long (s) before a body contact the arm starts out.
        BraceLeadSeconds: float32
        /// Distance from full leg extension at which the reach starts easing toward the limit.
        SoftReach: float32
        /// The same easing for a planted foot. It never reaches zero: a place at the edge of reach would otherwise
        /// snap the knee straight as the foot loads, yet the most it can cost the anchor is ~37 % of this.
        LockedSoftReach: float32
        /// How much the thigh's hinge adds to the captured knee bend when aiming an IK knee, per metre of stature.
        KneeFacingWeight: float32
        /// Families the locomotion search may enter; kicks and reaches are action clips, not gait.
        Families: string[]
        /// The searched families of a defender on guard and of a goalkeeper set for a shot.
        GuardFamily: string
        GoalkeeperFamily: string
        /// Family whose clips are kicks of the ball, played in place of a leg-only swing.
        StrikeFamily: string
        /// Family whose clips are a goalkeeper's dives, each marking the frame his gloves reach the ball.
        DiveFamily: string
        /// Family whose clips are falls, each marking the frame he is down at and the one he gets up from.
        FallFamily: string
        /// Most a dive's path is moved (m) to bring the gloves onto the ball; the arms reach for the rest.
        DiveMaxShift: float32
        /// Time (s) a diver takes to turn from the way Core has him facing to square to the ball's line.
        DiveTurnSeconds: float32
        /// Weight (m/rad) of that turn against the distance and height a dive misses by when one is chosen.
        DiveTurnWeight: float32
        /// Average speed (m/s) at which he goes back to where Core has him once he is up.
        DiveReturnSpeed: float32
        /// Time (s) either side of the ball over which his arms leave the clip to put the gloves on it.
        DiveHandSeconds: float32
        /// Time (s) for the clip's own legs to take over from the standing ones, and to give way to them again.
        DiveBlendSeconds: float32
        /// The last of a get-up, with his feet already under him, that gives way to a step once Core moves him.
        FallWalkOffSeconds: float32
        FallWalkOffSpeed: float32
        /// Capture played before the contact frame (approach and backswing) and after it (follow-through).
        StrikeLeadSeconds: float32
        StrikeFollowSeconds: float32
        /// Shortest notice a clip is entered with; a ball played sooner than that is a leg-only swing.
        StrikeMinLeadSeconds: float32
        /// A man about to kick turns to the ball's line and moves to where the clip has it: how long before the touch he
        /// is there, how long after it he stays, and how long he takes back to where Core has him.
        AddressSettleSeconds: float32
        AddressHoldSeconds: float32
        AddressReleaseSeconds: float32
        /// Furthest (radians) he turns and (m at standard stature) he moves for it, and how fast at most.
        AddressMaxTurn: float32
        AddressMaxShift: float32
        AddressTurnRate: float32
        AddressShiftRate: float32
        /// Action families also played reflected, so either foot has the same repertoire.
        MirrorFamilies: string[]
        /// Families whose clips mark the frame a foot meets a received ball (contact bits 2 and 3).
        ReceptionFamilies: string[]
        /// Largest gap (m/s) between a reception clip's approach and the receiver's speed for it to be played; a
        /// receiver further off keeps his gait and only the foot reaches.
        ReceptionMaxSpeedMismatch: float32
        /// Ball speed per unit of sole speed at contact; turns Core's strike power into the swing to look for.
        StrikeBallPerFootSpeed: float32
        /// How far (m/s of boot) a swing may be from the one asked for and still read as the same kick.
        StrikeSwingTolerance: float32
        /// Cost of an approach whose velocity is one m/s off Core's, against one m/s of swing speed.
        StrikeApproachWeight: float32
        /// Time-warp an action may take to land its contact frame on Core's commit.
        StrikeMinRate: float32
        StrikeMaxRate: float32
        /// Pitch (radians) of which a planted foot keeps half: a smaller one lies flat, and a heel strike or toe-off
        /// well past it stays as captured.
        StanceFlatPitch: float32
        /// Seconds of capture the pelvis lift that stands planted soles on the grass is averaged over.
        GroundLiftSeconds: float32
        /// Speed (m/s) up to which one foot is always down, and the speed at which the captured flight is a run's own.
        FlightFreeSpeed: float32
        FlightRunSpeed: float32
        /// Clearance (m at standard stature) left at any speed, so the correction eases in as a sole leaves the grass.
        FlightEase: float32
        /// Height difference (m at standard stature) over which the two soles share the part of the lower one.
        FlightBlend: float32
        /// Most the pelvis drops (m at standard stature) so a planted foot reaches the grass within its soft reach.
        StanceMaxDrop: float32
        /// Reach (m) a planted leg keeps in hand before the hips give way, and the half life they do it with.
        StanceSlack: float32
        StanceDropHalfLife: float32
        /// Most a planted foot rolls onto its ball or heel (radians) when the leg cannot reach the grass with it flat.
        HeelRiseMax: float32
        /// Toe-out range (radians) of a foot while the player stands.
        /// Most (rad) a foot of a man under way points in across his path.
        MovingToeInMax: float32
        StandingToeOutMin: float32
        StandingToeOutMax: float32
        /// Seconds he takes to pass between travelling and standing.
        StandingBlendSeconds: float32
        /// Height (m) of the lower end of the boot, and its speed over the pitch (m/s), under which the capture has a
        /// foot down.
        ContactHeight: float32
        ContactSpeed: float32
        /// Heights (m at standard stature) of a foot's lowest point below which it lies flat across its width, and
        /// above which it keeps its captured roll; between the two the levelling eases out.
        FlatFootHeight: float32
        FreeFootHeight: float32
        /// Minimum lateral gap (m at standard stature) kept between the two soles when they pass within the fore-aft
        /// and vertical collision windows, preventing boots and shins from crossing through each other on tight turns.
        MinFootSeparation: float32
        FootSeparationWindowZ: float32
        FootSeparationWindowY: float32
        /// Athletic ready stance when standing still on the pitch: balanced foot width, subtle forward chest pitch
        /// (radians) and slight forward hand lift (m at standard stature) so idle players look alert, not stiff.
        AlertStanceWidth: float32
        AlertArmLift: float32
        /// Living idle ("free-roam" wait at kickoff and off-ball): per-player desynchronised lateral pelvis weight
        /// shift (m), fore-aft foot stagger (m) and torso stance yaw (rad).
        IdleWeightSway: float32
        IdleStanceStagger: float32
        IdleTorsoYaw: float32
    }

/// One kick or reception, held at the touch frame its clip marks. Entry and Exit bound the approach and the
/// follow-through inside the clip.
[<Struct>]
type MotionStrike =
    {
        Family: MotionFamily
        Clip: int
        Entry: int
        Contact: int
        Exit: int
        /// Where a fall lies still until it is time to get up; the exit of every other clip.
        Rise: int
        Foot: int
        FootSpeed: float32
        /// Velocity (m/s) he arrives at the ball with, to his left and ahead as he faces at the touch; for a fall the way he goes over.
        Approach: System.Numerics.Vector2
        /// Where a dive's gloves are at the ball, from the man's root and facing there, on standard stature.
        Gloves: System.Numerics.Vector3
    }

[<Struct>]
type MatchedPose =
    {
        Clip: int
        Frame: float32
        PlaybackRate: float32
        /// How much of the body's weight each foot carried in the solve, 0 in the air to 1 planted.
        LeftGround: float32
        RightGround: float32
        Switched: bool
        LeftResidual: MotionResidual voption
        RightResidual: MotionResidual voption
        /// Where his body stands on the pitch: Core's root, unless a dive or a kick has it somewhere else.
        Place: System.Numerics.Vector3
        /// The point between his hands, in viewer space.
        Hands: System.Numerics.Vector3
    }

module MatchingConfig =
    let defaultConfig =
        { SearchIntervalTicks = 4
          // A second and a quarter: the offsets of the cold start are gone and both feet have landed since.
          WarmupTicks = 48
          CatchUpTicks = 128
          SwitchMargin = 1.5f
          DwellMargin = 10.0f
          // One walking step.
          DwellSeconds = 0.8f
          DwellPhaseGap = 0.12f
          // ~0.1 s hides a switch inside one footfall without smearing the next one.
          InertialHalfLife = 0.1f
          Footwork = FootworkConfig.defaultConfig
          BallInteraction = BallInteractionConfig.defaultConfig
          Posture = PostureConfig.defaultConfig
          Carriage = CarriageConfig.defaultConfig
          // Beyond ±25 % a time-warped stride stops reading as the captured gait.
          MinPlaybackRate = 0.8f
          MaxPlaybackRate = 1.25f
          TrajectoryWeight = 1.0f
          FacingWeight = 1.5f
          FootPositionWeight = 0.75f
          FootVelocityWeight = 1.0f
          PelvisVelocityWeight = 1.0f
          PhaseWeight = 2.0f
          GuardWeight = 0.8f
          // About one step: shorter would visibly speed the legs up and down, longer lets touches drift a step.
          PhaseLockSeconds = 0.3f
          // Core's GaitConfig.StandingSpeed; the viewer reads the same clock.
          CyclingSpeed = 0.3f
          // ±0.2 per search step: enough to follow a sprint start within half a second, too little to read as a jolt.
          RateSlewPerSecond = 2.0f
          // Walk-run transition of human gait.
          RunningSpeed = 2.5f
          MinimumJumpFrames = 20
          // Two search steps at the fastest playback rate (2 × 4 ticks × 1.5 frames × 1.25).
          HeadroomFrames = 16
          // A player shapes for a touch about two running steps' swing ahead; a planted foot has to leave by the shorter.
          TouchLeadSeconds = 0.4f
          TouchSwingSeconds = 0.22f
          TouchRecoverSeconds = 0.2f
          // Midway up the side of the boot, where the inside and the instep meet a ball on the ground.
          BootContactHeight = 0.05f
          BootLength = 0.13f
          BootHalfWidth = 0.045f
          LungeReach = 0.3f
          BraceLeadSeconds = 0.2f
          SoftReach = 0.04f
          LockedSoftReach = 0.012f
          // As much as a 10 degree knee bend on a 0.44 m thigh (7.6 cm), at standard stature: a bent leg keeps its
          // captured plane, and a straight one, which has none, keeps facing where its thigh faces.
          KneeFacingWeight = 0.042f
          Families = [| "locomotion"; "walking"; "footwork"; "guard"; "goalkeeper" |]
          GuardFamily = "guard"
          GoalkeeperFamily = "goalkeeper"
          StrikeFamily = "kick"
          DiveFamily = "dive"
          FallFamily = "fall"
          // The dives are 60 cm apart in distance, so half of that is the most one is out, and Core's keeper moves a step.
          DiveMaxShift = 0.6f
          // The step he takes before the push-off.
          DiveTurnSeconds = 0.3f
          // Turning a quarter round costs as much as missing by 30 cm: he may dive backwards, but not for nothing.
          DiveTurnWeight = 0.2f
          // Up again he runs back, at about 4 m/s in the middle: with the ball in his hands he is there to kick it.
          DiveReturnSpeed = 2.6f
          DiveHandSeconds = 0.16f
          DiveBlendSeconds = 0.12f
          // From 0.7 s before the end he is on both feet with a hand on his thigh; earlier he is still on a knee.
          FallWalkOffSeconds = 0.7f
          // Slower than this Core is only settling him, which a standing man does without taking a step.
          FallWalkOffSpeed = 0.8f
          // About two steps of approach and the backswing; the follow-through settles in under half a second.
          StrikeLeadSeconds = 0.6f
          StrikeFollowSeconds = 0.45f
          // Entered later than this the leg is already on its way back or through, and the body has to jump to it.
          StrikeMinLeadSeconds = 0.3f
          // The standing foot lands about an eighth of a second before the touch and has to land where it will stand.
          AddressSettleSeconds = 0.15f
          // The boot is through the ball and past it before he starts back.
          AddressHoldSeconds = 0.1f
          AddressReleaseSeconds = 0.5f
          // Core lets a man kick behind himself; past about 140 degrees he hooks the ball round rather than spin.
          AddressMaxTurn = 2.4f
          // Core meets the ball anywhere within a leg of the hips. More than this off his place he would brush past men
          // Core has clear of him; the leg reaches for the rest.
          AddressMaxShift = 0.4f
          // A sharp turn on the ball is about 360 degrees a second, and a side step about a metre and a half.
          AddressTurnRate = 6.5f
          AddressShiftRate = 1.5f
          // The capture's footballers kick almost only with the right foot.
          MirrorFamilies = [| "kick"; "receive"; "dive"; "fall" |]
          ReceptionFamilies = [| "receive" |]
          // The authored receptions are 3 and 5.5 m/s runs. One m/s either way is what the strike warp and the foot
          // lock absorb; a walking receiver played at a jog's stride would slide his planted foot.
          ReceptionMaxSpeedMismatch = 1.0f
          // The authored boots meet the ball at about 5, 9 and 15 m/s at the sole; at this ratio a ball under 11 m/s is
          // passed, one Core calls a side-foot strike (under 20) is driven with the side of the foot, and the rest is the instep.
          StrikeBallPerFootSpeed = 1.6f
          // Clips of one kind differ by about this between ways of arriving, and which way he comes shows far more.
          StrikeSwingTolerance = 1.5f
          // Every kind of kick has a clip for each way of arriving: this only chooses among them, and stays small enough
          // that a pass is not played as a shot for coming from the wrong side.
          StrikeApproachWeight = 0.5f
          // A kick read at ±40 % still reads as the same kick; beyond it the backswing visibly lunges or drags.
          StrikeMinRate = 0.6f
          StrikeMaxRate = 1.4f
          // Capture noise tilts a planted CMU foot by up to 10 degrees; a heel strike or toe-off is well past 20.
          StanceFlatPitch = 0.25f
          // About one stride: CMU leaves one foot's floor a centimetre or two off the other's, and a shorter window
          // would bob the body at every step to follow it; the leg solve plants each foot exactly.
          GroundLiftSeconds = 0.5f
          // People break from a walk into a run at about 2 m/s; below that both feet never leave the ground.
          // Past 3 m/s lowering the body between strides jolts the hips more than the flight it removes shows.
          FlightFreeSpeed = 1.8f
          FlightRunSpeed = 3.0f
          FlightEase = 0.006f
          // The soles cross at a relative 3 m/s, so a centimetre of blend spans the crossing's two or three frames.
          FlightBlend = 0.01f
          // What a cut's outside leg lacks at full lean. Past it the foot rolls onto its ball or heel (HeelRiseMax).
          StanceMaxDrop = 0.06f
          // The last centimetre before a leg is straight, where the solve is soft.
          StanceSlack = 0.02f
          // A step of the most it gives is then under 2 g at the hips.
          StanceDropHalfLife = 0.06f
          // A walker's heel is up about 30 degrees by toe-off and his toes about as far at heel strike; a stance
          // foot past the leg's reach rolls as far before the soft reach lets it fall short.
          HeelRiseMax = 0.5f
          // Standing at ease the feet turn out 5 to 10 degrees each; the capture's idle stood them at 13 and 17.
          // The noise of a capture's straight foot; more reads as pigeon toes.
          MovingToeInMax = 0.035f
          StandingToeOutMin = 0.087f
          StandingToeOutMax = 0.17f
          StandingBlendSeconds = 0.2f
          // Capture noise lifts a standing CMU sole by 2 cm and moves it by a few tenths of a metre per second; a
          // walking swing passes 1 m/s within 50 ms of leaving.
          ContactHeight = 0.035f
          ContactSpeed = 0.6f
          // A foot within 3 cm of the grass is about to carry weight or has just left it: a sole rolled onto its edge
          // there reads as a twisted ankle. By 10 cm it swings freely, and the capture's roll is the swing's own.
          FlatFootHeight = 0.03f
          FreeFootHeight = 0.10f
          // One boot width plus clearance with a wide fore-aft ramp: prevents boot crossover smoothly without joint pops.
          MinFootSeparation = 0.12f
          FootSeparationWindowZ = 0.44f
          FootSeparationWindowY = 0.24f
          // Feet under the shoulders and a subtle relaxed-ready elbow bend (~7 deg) when standing still in live play.
          AlertStanceWidth = 0.31f
          AlertArmLift = 0.05f
          // Desynchronised living idle so 22 players at kickoff never freeze as cloned statues: gentle weight shift
          // (~2.8 cm), staggered natural foot base (~7.5 cm), slight personal torso turn (~8 deg).
          IdleWeightSway = 0.028f
          IdleStanceStagger = 0.075f
          IdleTorsoYaw = 0.14f }

    let validate (config: MatchingConfig) =
        let positive values =
            values |> Array.forall (fun value -> Single.IsFinite value && value > 0.0f)

        if
            config.SearchIntervalTicks < 1
            || config.WarmupTicks < 0
            || config.CatchUpTicks < config.WarmupTicks + config.SearchIntervalTicks
        then
            Error "matching intervals must be positive, and a gap worth catching up longer than a cold start's warm-up"
        elif
            not (
                positive
                    [| config.SwitchMargin
                       config.InertialHalfLife
                       config.DwellSeconds
                       config.DwellPhaseGap
                       config.StandingBlendSeconds
                       config.ContactHeight
                       config.ContactSpeed
                       config.MinPlaybackRate
                       config.MaxPlaybackRate
                       config.TouchLeadSeconds
                       config.TouchSwingSeconds
                       config.TouchRecoverSeconds
                       config.BootContactHeight
                       config.BootLength
                       config.BootHalfWidth
                       config.LungeReach
                       config.BraceLeadSeconds
                       config.SoftReach
                       config.LockedSoftReach
                       config.KneeFacingWeight
                       config.PhaseLockSeconds
                       config.RateSlewPerSecond
                       config.RunningSpeed
                       config.MinFootSeparation
                       config.FootSeparationWindowZ
                       config.FootSeparationWindowY
                       config.AlertStanceWidth |]
            )
            || not (
                Single.IsFinite config.AlertArmLift
                && config.AlertArmLift >= 0.0f
                && config.AlertArmLift <= 0.25f
            )
            || not (
                Single.IsFinite config.IdleWeightSway
                && config.IdleWeightSway >= 0.0f
                && config.IdleWeightSway <= 0.08f
            )
            || not (
                Single.IsFinite config.IdleStanceStagger
                && config.IdleStanceStagger >= 0.0f
                && config.IdleStanceStagger <= 0.20f
            )
            || not (
                Single.IsFinite config.IdleTorsoYaw
                && config.IdleTorsoYaw >= 0.0f
                && config.IdleTorsoYaw <= 0.4f
            )
            || config.LockedSoftReach > config.SoftReach
            || config.MinPlaybackRate > 1.0f
            || config.MaxPlaybackRate < 1.0f
        then
            Error "matching timings and playback limits must be positive, with 1.0 inside the playback range"
        elif
            not (
                [| config.DwellMargin
                   config.TrajectoryWeight
                   config.FacingWeight
                   config.FootPositionWeight
                   config.FootVelocityWeight
                   config.PelvisVelocityWeight
                   config.PhaseWeight
                   config.GuardWeight
                   config.CyclingSpeed |]
                |> Array.forall (fun value -> Single.IsFinite value && value >= 0.0f)
            )
            || config.MinimumJumpFrames < 0
            || config.HeadroomFrames < 1
            || config.Families.Length = 0
            || not (
                Single.IsFinite config.StrikeApproachWeight
                && config.StrikeApproachWeight >= 0.0f
            )
            || config.StrikeMinRate > 1.0f
            || config.StrikeMaxRate < 1.0f
            || not (
                positive
                    [| config.StrikeBallPerFootSpeed
                       config.StrikeSwingTolerance
                       config.DiveMaxShift
                       config.DiveTurnSeconds
                       config.DiveTurnWeight
                       config.DiveReturnSpeed
                       config.DiveHandSeconds
                       config.DiveBlendSeconds
                       config.FallWalkOffSeconds
                       config.FallWalkOffSpeed
                       config.AddressSettleSeconds
                       config.AddressHoldSeconds
                       config.AddressReleaseSeconds
                       config.AddressMaxTurn
                       config.AddressMaxShift
                       config.AddressTurnRate
                       config.AddressShiftRate
                       config.StrikeMinRate
                       config.StrikeMaxRate
                       config.StrikeLeadSeconds
                       config.StrikeFollowSeconds
                       config.StrikeMinLeadSeconds
                       config.ReceptionMaxSpeedMismatch
                       config.GroundLiftSeconds
                       config.FlightFreeSpeed
                       config.FlightRunSpeed - config.FlightFreeSpeed
                       config.FlightEase
                       config.FlightBlend
                       config.StanceFlatPitch
                       config.StanceMaxDrop
                       config.StanceSlack
                       config.StanceDropHalfLife
                       config.HeelRiseMax
                       config.StandingToeOutMax
                       config.MovingToeInMax
                       config.FreeFootHeight |]
            )
            || not (Single.IsFinite config.StandingToeOutMin && config.StandingToeOutMin >= 0.0f)
            || config.StandingToeOutMax < config.StandingToeOutMin
            || not (Single.IsFinite config.FlatFootHeight && config.FlatFootHeight >= 0.0f)
            || config.FreeFootHeight <= config.FlatFootHeight
        then
            Error
                "matching weights must be finite and non-negative, with at least one family and positive strike limits"
        else
            FootworkConfig.validate config.Footwork
            |> Result.bind (fun _ -> BallInteractionConfig.validate config.BallInteraction)
            |> Result.bind (fun _ -> PostureConfig.validate config.Posture)
            |> Result.bind (fun _ -> CarriageConfig.validate config.Carriage)
            |> Result.map (fun _ -> config)
