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
        AnchorIntervalTicks: int
        CrossfadeTicks: int
        /// Normalised cost a candidate must save over continuing before the pose jumps to it.
        SwitchMargin: float32
        InertialHalfLife: float32
        LockReleaseFrames: float32
        LockEngageFrames: float32
        /// Separation between anchor and captured sole at which a stance starts yielding, and is fully released.
        LockSlipStart: float32
        LockSlipEnd: float32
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
        OverlayBlendSeconds: float32
        /// Distance from full leg extension at which the reach starts easing toward the limit.
        SoftReach: float32
        /// The same easing for a planted foot. It never reaches zero: an anchor at the edge of reach would otherwise
        /// snap the knee straight as the lock engages, yet the most it can cost the anchor is ~37 % of this.
        LockedSoftReach: float32
        /// How much the thigh's hinge adds to the captured knee bend when aiming an IK knee, per metre of stature.
        KneeFacingWeight: float32
        /// Families the locomotion search may enter; kicks and reaches are action clips, not gait.
        Families: string[]
        /// Families whose clips are scanned for strikes the viewer can play in place of a leg-only swing.
        StrikeFamilies: string[]
        /// Sole speed (m/s) a swing must peak above, with the other foot planted, to count as a strike.
        StrikeMinFootSpeed: float32
        /// Shortest gap between two strikes of the same foot; closer peaks are one swing measured twice.
        StrikeSeparationSeconds: float32
        /// Capture played before the contact frame (approach and backswing) and after it (follow-through).
        StrikeLeadSeconds: float32
        StrikeFollowSeconds: float32
        /// Sole height (m) above which a peak is not a ball strike: at contact, and anywhere in the swing.
        StrikeMaxContactHeight: float32
        StrikeMaxSwingHeight: float32
        /// Action families also played reflected, so either foot has the same repertoire.
        MirrorFamilies: string[]
        /// Families whose clips mark the frame a foot meets a received ball (contact bits 2 and 3).
        ReceptionFamilies: string[]
        /// Largest gap (m/s) between a reception clip's approach and the receiver's speed for it to be played; a
        /// receiver further off keeps his gait and only the foot reaches.
        ReceptionMaxSpeedMismatch: float32
        /// Ball speed per unit of sole speed at contact; turns Core's strike power into the swing to look for.
        StrikeBallPerFootSpeed: float32
        /// Cost of a capture approach one m/s off Core's speed, against one m/s of swing speed.
        StrikeApproachWeight: float32
        /// Time-warp an action may take to land its contact frame on Core's commit.
        StrikeMinRate: float32
        StrikeMaxRate: float32
        /// Pitch (radians) below which a planted foot lies flat, and above which it keeps its captured heel strike or
        /// toe-off; between the two the kept share eases in.
        StanceFlatPitch: float32
        StanceRollPitch: float32
        /// Seconds of capture the pelvis lift that stands planted soles on the grass is averaged over.
        GroundLiftSeconds: float32
        /// Most the pelvis drops (m at standard stature) so a planted foot reaches the grass within its soft reach.
        StanceMaxDrop: float32
        /// Seconds over which that drop follows a stance in and out.
        StanceDropRampSeconds: float32
        /// Most a planted foot rolls onto its ball or heel (radians) when the leg cannot reach the grass with it flat.
        HeelRiseMax: float32
        /// Toe-out range (radians) of a planted foot while the player stands, and the turn rate (rad/s) by which a
        /// pivot frees it.
        StandingToeOutMin: float32
        StandingToeOutMax: float32
        StandingTurnRate: float32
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
        AlertChestPitch: float32
        AlertArmLift: float32
        /// Living idle ("free-roam" wait at kickoff and off-ball): per-player desynchronised lateral pelvis weight
        /// shift (m), fore-aft foot stagger (m), torso stance yaw (rad) and pitch-scanning head yaw (rad).
        IdleWeightSway: float32
        IdleStanceStagger: float32
        IdleTorsoYaw: float32
        IdleHeadScanYaw: float32
    }

/// One strike found in the capture: its contact frame is the swing foot's peak speed with the other foot planted,
/// which is where a kick meets the ball. Entry and Exit bound the approach and the follow-through inside the clip.
/// An authored reception is held the same way, at the touch frame its clip marks.
[<Struct>]
type MotionStrike =
    { Family: MotionFamily
      Clip: int
      Entry: int
      Contact: int
      Exit: int
      Foot: int
      FootSpeed: float32 }

[<Struct>]
type MatchedPose =
    {
        Clip: int
        Frame: float32
        PlaybackRate: float32
        LeftLock: float32
        RightLock: float32
        /// How much of the body's weight each foot carried in the solve, 0 in the air to 1 planted.
        LeftGround: float32
        RightGround: float32
        Switched: bool
        LeftResidual: MotionResidual voption
        RightResidual: MotionResidual voption
    }

module MatchingConfig =
    // 128-tick motion checkpoints must start a fresh search chain, or a recovered window disagrees with live play.
    let private checkpointTicks = 128

    let defaultConfig =
        { SearchIntervalTicks = 4
          AnchorIntervalTicks = 64
          CrossfadeTicks = 16
          SwitchMargin = 0.15f
          // ~0.1 s hides a switch inside one footfall without smearing the next one.
          InertialHalfLife = 0.1f
          LockReleaseFrames = 6.0f
          // Short enough that a sprint stance (~8 capture frames) still spends most of its time fully planted.
          LockEngageFrames = 3.0f
          // Holding a foot the capture has carried a hand-width away stretches the leg past its reach; yielding
          // there is a visible slide of millimetres per frame instead of a knee locked straight.
          LockSlipStart = 0.07f
          LockSlipEnd = 0.18f
          // Beyond ±25 % a time-warped stride stops reading as the captured gait.
          MinPlaybackRate = 0.8f
          MaxPlaybackRate = 1.25f
          TrajectoryWeight = 1.0f
          FacingWeight = 1.5f
          FootPositionWeight = 0.75f
          FootVelocityWeight = 1.0f
          PelvisVelocityWeight = 1.0f
          PhaseWeight = 2.0f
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
          OverlayBlendSeconds = 0.12f
          SoftReach = 0.04f
          LockedSoftReach = 0.012f
          // As much as a 10 degree knee bend on a 0.44 m thigh (7.6 cm), at standard stature: a bent leg keeps its
          // captured plane, and a straight one, which has none, keeps facing where its thigh faces.
          KneeFacingWeight = 0.042f
          Families = [| "locomotion"; "walking"; "footwork" |]
          StrikeFamilies = [| "kick" |]
          // A side-foot pass swings the sole at ~5 m/s; walking swing peaks near 3 m/s, so this separates the two.
          StrikeMinFootSpeed = 4.5f
          // Shorter than a real double kick takes to reload the leg, longer than one swing's speed wobble.
          StrikeSeparationSeconds = 0.6f
          // About two steps of approach and the backswing; the follow-through settles in under half a second.
          StrikeLeadSeconds = 0.6f
          StrikeFollowSeconds = 0.45f
          // A ball sits 0.11 m up; a volley still meets it below the knee. Martial-arts front kicks in the capture
          // pass the speed test with the sole at hip height and have to be told apart.
          StrikeMaxContactHeight = 0.3f
          StrikeMaxSwingHeight = 0.9f
          // The capture's footballers kick almost only with the right foot.
          MirrorFamilies = [| "kick"; "receive" |]
          ReceptionFamilies = [| "receive" |]
          // The authored receptions are 3 and 5.5 m/s runs. One m/s either way is what the strike warp and the foot
          // lock absorb; a walking receiver played at a jog's stride would slide his planted foot.
          ReceptionMaxSpeedMismatch = 1.0f
          // A struck ball leaves faster than the boot: ~1.2-1.4 for an instep drive, near 1 for a side-foot pass.
          StrikeBallPerFootSpeed = 1.3f
          // An approach at the wrong speed slides the support foot; a swing at the wrong speed only reads as effort.
          StrikeApproachWeight = 2.0f
          // A kick read at ±40 % still reads as the same kick; beyond it the backswing visibly lunges or drags.
          StrikeMinRate = 0.6f
          StrikeMaxRate = 1.4f
          // Capture noise tilts a planted CMU foot by up to 10 degrees; a heel strike or toe-off is well past 20.
          StanceFlatPitch = 0.17f
          StanceRollPitch = 0.35f
          // About one stride: CMU leaves one foot's floor a centimetre or two off the other's, and a shorter window
          // would bob the body at every step to follow it; the leg solve plants each foot exactly.
          GroundLiftSeconds = 0.5f
          // Half a centimetre takes up what the soft reach gives away without moving the body visibly. Larger caps
          // followed each stance into a tall walk's long reach and shook the pelvis: 1.5 cm by 5 to 7 g, 5 cm by
          // 20 to 36 g. Past it the foot rolls onto its ball or heel instead (HeelRiseMax).
          StanceMaxDrop = 0.005f
          // About a quarter of a walking step: following a lock's three-frame ramp, the drop jumped as a walk
          // changed feet.
          StanceDropRampSeconds = 0.15f
          // A walker's heel is up about 30 degrees by toe-off and his toes about as far at heel strike; a stance
          // foot past the leg's reach rolls as far before the soft reach lets it fall short.
          HeelRiseMax = 0.5f
          // Standing at ease the feet turn out 5 to 10 degrees each; the capture's idle stood them at 13 and 17.
          StandingToeOutMin = 0.087f
          StandingToeOutMax = 0.17f
          // A turn on the spot faster than this is a pivot, whose feet point where the turn takes them.
          StandingTurnRate = 0.5f
          // A foot within 3 cm of the grass is about to carry weight or has just left it: a sole rolled onto its edge
          // there reads as a twisted ankle. By 10 cm it swings freely, and the capture's roll is the swing's own.
          FlatFootHeight = 0.03f
          FreeFootHeight = 0.10f
          // One boot width plus clearance with a wide fore-aft ramp: prevents boot crossover smoothly without joint pops.
          MinFootSeparation = 0.12f
          FootSeparationWindowZ = 0.44f
          FootSeparationWindowY = 0.24f
          // Balanced shoulder-width base and subtle relaxed-ready elbow bend (~7 deg) when standing still in live play.
          AlertStanceWidth = 0.24f
          AlertChestPitch = 0.0f
          AlertArmLift = 0.05f
          // Desynchronised living idle so 22 players at kickoff never freeze as cloned statues: gentle weight shift
          // (~2.8 cm), staggered natural foot base (~7.5 cm), slight personal torso turn (~8 deg) and head scan (~17 deg).
          IdleWeightSway = 0.028f
          IdleStanceStagger = 0.075f
          IdleTorsoYaw = 0.14f
          IdleHeadScanYaw = 0.30f }

    let validate (config: MatchingConfig) =
        let positive values =
            values |> Array.forall (fun value -> Single.IsFinite value && value > 0.0f)

        if
            config.SearchIntervalTicks < 1
            || config.AnchorIntervalTicks % config.SearchIntervalTicks <> 0
            || checkpointTicks % config.AnchorIntervalTicks <> 0
            || config.CrossfadeTicks % config.SearchIntervalTicks <> 0
            || config.CrossfadeTicks < config.SearchIntervalTicks
            || config.CrossfadeTicks > config.AnchorIntervalTicks
        then
            Error "matching intervals must nest: search divides crossfade and anchor, anchor divides the checkpoint"
        elif
            not (
                positive
                    [| config.SwitchMargin
                       config.InertialHalfLife
                       config.LockReleaseFrames
                       config.LockEngageFrames
                       config.LockSlipStart
                       config.MinPlaybackRate
                       config.MaxPlaybackRate
                       config.OverlayBlendSeconds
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
                Single.IsFinite config.AlertChestPitch
                && config.AlertChestPitch >= 0.0f
                && config.AlertChestPitch <= 0.3f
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
            || not (
                Single.IsFinite config.IdleHeadScanYaw
                && config.IdleHeadScanYaw >= 0.0f
                && config.IdleHeadScanYaw <= 0.7f
            )
            || config.LockedSoftReach > config.SoftReach
            || config.MinPlaybackRate > 1.0f
            || config.MaxPlaybackRate < 1.0f
        then
            Error "matching timings and playback limits must be positive, with 1.0 inside the playback range"
        elif
            not (
                [| config.TrajectoryWeight
                   config.FacingWeight
                   config.FootPositionWeight
                   config.FootVelocityWeight
                   config.PelvisVelocityWeight
                   config.PhaseWeight
                   config.CyclingSpeed |]
                |> Array.forall (fun value -> Single.IsFinite value && value >= 0.0f)
            )
            || config.MinimumJumpFrames < 0
            || config.HeadroomFrames < 1
            || config.LockSlipEnd <= config.LockSlipStart
            || config.Families.Length = 0
            || not (
                Single.IsFinite config.StrikeApproachWeight
                && config.StrikeApproachWeight >= 0.0f
            )
            || config.StrikeMinRate > 1.0f
            || config.StrikeMaxRate < 1.0f
            || not (
                positive
                    [| config.StrikeMinFootSpeed
                       config.StrikeBallPerFootSpeed
                       config.StrikeMinRate
                       config.StrikeMaxRate
                       config.StrikeMaxContactHeight
                       config.StrikeMaxSwingHeight
                       config.StrikeSeparationSeconds
                       config.StrikeLeadSeconds
                       config.StrikeFollowSeconds
                       config.ReceptionMaxSpeedMismatch
                       config.StanceRollPitch
                       config.GroundLiftSeconds
                       config.StanceMaxDrop
                       config.StanceDropRampSeconds
                       config.HeelRiseMax
                       config.StandingToeOutMax
                       config.StandingTurnRate
                       config.FreeFootHeight |]
            )
            || not (Single.IsFinite config.StanceFlatPitch && config.StanceFlatPitch >= 0.0f)
            || config.StanceRollPitch <= config.StanceFlatPitch
            || not (Single.IsFinite config.StandingToeOutMin && config.StandingToeOutMin >= 0.0f)
            || config.StandingToeOutMax < config.StandingToeOutMin
            || not (Single.IsFinite config.FlatFootHeight && config.FlatFootHeight >= 0.0f)
            || config.FreeFootHeight <= config.FlatFootHeight
        then
            Error
                "matching weights must be finite and non-negative, with at least one family and positive strike limits"
        else
            Ok config
