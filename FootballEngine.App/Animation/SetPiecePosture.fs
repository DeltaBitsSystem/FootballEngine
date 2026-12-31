namespace FootballEngine.Client.Animation

open System
open FootballEngine
open FootballEngine.Client.Views.Components

/// Real-world football set-piece routines that replace static statues during stoppages and transitions.
[<Struct>]
type SetPieceRoutine =
    | NoRoutine
    /// Standing on one leg while pulling the opposite heel behind the glute to stretch the quadriceps.
    | QuadStretch
    /// Wide lateral lunge/drop with hands resting on the bent knee to loosen hips and groin.
    | GroinLungeStretch
    /// Dynamic trunk rotation with loose arms swinging across the body.
    | TorsoTwistStretch
    /// Rhythmic light athletic bounce on the toes with loose shaking arms to stay sharp.
    | ToeBounceWarmup
    /// Brief crouch reaching down to adjust shinpad/sock before standing back up.
    | PullSocksAdjust
    /// Short burst of chest-height motivational claps and encouraging head nod.
    | ClapEncourage
    /// Free-kick defensive wall: compact upright shoulders, elbows tucked, hands clasped protectively over the groin.
    | WallProtect
    /// Corner taker raising one or both arms overhead to signal delivery before the run-up.
    | CornerSignalRaise
    /// Throw-in taker holding the ball at chest/chin level and scanning left-right before the overhead throw.
    | ThrowInHoldAndScan
    /// Receiver or short option beckoning with an open raised hand while watching the taker.
    | CallForBall
    /// Goalkeeper or captain waving/pointing to align the wall, organize the box, or push the line up.
    | DirectTraffic
    /// Penalty, direct free-kick, or kickoff taker poised with deep visible breathing and calm scanning.
    | FocusedBreath
    /// Coiled low athletic box stance ready to burst or track a runner on corners and crossed free kicks.
    | BoxJostleReady
    /// Dedicated low crouched athletic goalkeeper set stance (knees bent, gloves poised forward, energetic bounce).
    | GoalkeeperSetReady

/// Per-player evaluated set-piece posture input for a single frame (zero heap allocations).
[<Struct>]
type SetPiecePose =
    {
        Routine: SetPieceRoutine
        Weight: float32
        PhaseSeconds: float32
        /// +1 for left-leading / left leg lifted, -1 for right-leading / right leg lifted.
        Side: float32
        Seed: uint64
    }

    static member None =
        { Routine = NoRoutine
          Weight = 0.0f
          PhaseSeconds = 0.0f
          Side = 1.0f
          Seed = 0UL }

type SetPiecePostureConfig =
    {
        /// Seconds to ease into a set-piece routine so players never snap from live play.
        EntryBlendSeconds: float32
        /// Seconds to release smoothly back to athletic readiness or locomotion.
        ReleaseBlendSeconds: float32
        /// Speed (m/s) at which stationary set-piece routines begin fading out into locomotion.
        MoveFadeStartSpeed: float32
        /// Speed (m/s) by which stationary set-piece routines have fully yielded to locomotion.
        MoveFadeEndSpeed: float32
        /// Maximum per-player stagger (seconds) before starting a routine after a stoppage begins.
        StartStaggerSeconds: float32
        /// Maximum vertical pelvis drop (m) for deep stretch / sock-adjust stances.
        MaxPelvisDrop: float32
    }

module SetPiecePostureConfig =
    let defaultConfig =
        { // Half a second lets arms and hips settle naturally into a stretch or wall stance without popping.
          EntryBlendSeconds = 0.55f
          // Quick enough that players are coiled and alert before the first stride after authorization.
          ReleaseBlendSeconds = 0.40f
          // Below 0.35 m/s a player is merely swaying on his mark; above 1.25 m/s he is walking/jogging away.
          MoveFadeStartSpeed = 0.35f
          MoveFadeEndSpeed = 1.25f
          // Staggering entries across 0.9 s keeps 22 players from starting stretches in lockstep.
          StartStaggerSeconds = 0.90f
          // Safely inside AnimationConfig.PelvisMaxDrop so foot IK keeps both boots cleanly grounded.
          MaxPelvisDrop = 0.16f }

    let validate (config: SetPiecePostureConfig) =
        let positive (v: float32) = Single.IsFinite v && v > 0.0f

        positive config.EntryBlendSeconds
        && positive config.ReleaseBlendSeconds
        && positive config.MoveFadeStartSpeed
        && config.MoveFadeEndSpeed > config.MoveFadeStartSpeed
        && Single.IsFinite config.StartStaggerSeconds
        && config.StartStaggerSeconds >= 0.0f
        && positive config.MaxPelvisDrop
        && config.MaxPelvisDrop <= 0.25f

/// Pure deterministic selection of natural human set-piece routines per player, role, and phase.
module SetPiecePosture =
    let private smooth (u: float32) =
        let u = Math.Clamp(u, 0.0f, 1.0f)
        u * u * (3.0f - 2.0f * u)

    let private hashOf (restartId: uint64) (PlayerId player) (salt: uint64) =
        let mutable h =
            restartId * 0x9E3779B97F4A7C15UL
            ^^^ uint64 (uint32 player) * 0xC2B2AE3D27D4EB4FUL
            ^^^ salt * 0x165667B19E3779F9UL

        h <- (h ^^^ (h >>> 30)) * 0xBF58476D1CE4E5B9UL
        h <- (h ^^^ (h >>> 27)) * 0x94D049BB133111EBUL
        h ^^^ (h >>> 31)

    let private unitOf (restartId: uint64) (player: PlayerId) (salt: uint64) =
        float32 ((hashOf restartId player salt) &&& 0xFFFFFFUL) / 16777215.0f

    /// Kickoff warm-up routine palette: a vivid mix of unmistakable athletic stretches (quad pull, deep groin lunge,
    /// hamstring/shin reach, wide arm-swing torso twist), light toe bounces, and motivational claps.
    let private kickOffWaitingPalette =
        [| QuadStretch
           GroinLungeStretch
           ToeBounceWarmup
           QuadStretch
           TorsoTwistStretch
           GroinLungeStretch
           PullSocksAdjust
           ClapEncourage
           QuadStretch
           ToeBounceWarmup
           GroinLungeStretch
           TorsoTwistStretch |]

    let private distantWaitingPalette =
        [| ToeBounceWarmup
           GroinLungeStretch
           TorsoTwistStretch
           ClapEncourage
           PullSocksAdjust
           QuadStretch
           BoxJostleReady
           FocusedBreath |]

    /// Selects the natural set-piece routine and smooth blend weight for one player at this instant.
    let select
        (config: SetPiecePostureConfig)
        (restart: RenderRestart)
        (player: RenderPlayer)
        (sinceSeconds: float32)
        (speed: float32)
        (distanceToSpot: float32)
        (ballHeight: float32)
        : SetPiecePose voption =
        let ownSide = player.IsHome = restart.Home

        let isExecutor =
            restart.Executor = ValueSome player.Id
            || player.RestartRole = RestartRoleVisual.Executor

        let u0 = unitOf restart.Id player.Id 1UL
        let u1 = unitOf restart.Id player.Id 2UL
        let u2 = unitOf restart.Id player.Id 3UL
        let seed = hashOf restart.Id player.Id 9UL
        let side = if u1 < 0.5f then 1.0f else -1.0f

        let moveKeep =
            1.0f
            - smooth (
                (speed - config.MoveFadeStartSpeed)
                / (config.MoveFadeEndSpeed - config.MoveFadeStartSpeed)
            )

        let inSetup =
            restart.Phase = RestartPhaseVisual.Awarded
            || restart.Phase = RestartPhaseVisual.Positioning

        let authorized =
            restart.Phase = RestartPhaseVisual.Authorized
            || restart.Phase = RestartPhaseVisual.AwaitingContact

        // Pick the authentic routine for this set-piece type, role, and phase.
        let routine, allowDuringAuthorized, maxDuration =
            match restart.Kind with
            | RestartVisual.KickOff ->
                if isExecutor then
                    FocusedBreath, true, 12.0f
                elif
                    player.RestartRole = RestartRoleVisual.Receiver
                    || player.RestartRole = RestartRoleVisual.ShortOption
                then
                    let r = if u0 < 0.55f then ToeBounceWarmup else FocusedBreath
                    r, true, 12.0f
                elif player.RestartRole = RestartRoleVisual.Goalkeeper then
                    let r = if u0 < 0.6f then GoalkeeperSetReady else ClapEncourage
                    r, true, 12.0f
                elif authorized then
                    // As the whistle approaches, stretching players settle cleanly into coiled alert readiness.
                    BoxJostleReady, true, 12.0f
                else
                    let idx =
                        int (u0 * float32 kickOffWaitingPalette.Length) % kickOffWaitingPalette.Length

                    let picked = kickOffWaitingPalette[idx]
                    // Keep warm-up stretches alive throughout Positioning (they release cleanly on Authorized or movement).
                    let dur =
                        match picked with
                        | QuadStretch -> 5.2f + 1.2f * u2
                        | PullSocksAdjust -> 4.2f + 1.0f * u2
                        | ClapEncourage -> 4.5f + 1.0f * u2
                        | _ -> 7.0f

                    picked, false, dur

            | RestartVisual.ThrowIn ->
                if isExecutor then
                    if distanceToSpot < 2.2f then
                        // Only mime chest ball-hold when the ball is actually held aloft in the thrower's hands.
                        if ballHeight >= 0.45f then
                            ThrowInHoldAndScan, true, 14.0f
                        else
                            FocusedBreath, false, 14.0f
                    else
                        NoRoutine, false, 0.0f
                elif
                    ownSide
                    && (player.RestartRole = RestartRoleVisual.Receiver
                        || player.RestartRole = RestartRoleVisual.ShortOption)
                then
                    CallForBall, false, 10.0f
                elif player.RestartRole = RestartRoleVisual.Marker then
                    BoxJostleReady, true, 12.0f
                elif distanceToSpot > 18.0f && inSetup then
                    let idx =
                        int (u0 * float32 distantWaitingPalette.Length) % distantWaitingPalette.Length

                    distantWaitingPalette[idx], false, 5.5f
                else
                    FocusedBreath, false, 10.0f

            | RestartVisual.Corner ->
                if isExecutor then
                    if inSetup then
                        // Corner taker raises arm(s) during the setup to signal the routine before running up.
                        CornerSignalRaise, false, 16.0f
                    else
                        NoRoutine, false, 0.0f
                elif player.RestartRole = RestartRoleVisual.Goalkeeper && not ownSide then
                    if inSetup && sinceSeconds < 9.0f then
                        DirectTraffic, false, 9.0f
                    else
                        GoalkeeperSetReady, true, 24.0f
                elif
                    player.RestartRole = RestartRoleVisual.Runner
                    || player.RestartRole = RestartRoleVisual.Marker
                    || player.RestartRole = RestartRoleVisual.Zonal
                    || player.RestartRole = RestartRoleVisual.Support
                then
                    if inSetup && u0 < 0.14f && sinceSeconds < 7.0f then
                        ClapEncourage, false, 4.0f
                    else
                        BoxJostleReady, true, 24.0f
                elif player.RestartRole = RestartRoleVisual.ShortOption && ownSide then
                    CallForBall, false, 14.0f
                elif player.RestartRole = RestartRoleVisual.RestDefence && inSetup then
                    let idx =
                        int (u0 * float32 distantWaitingPalette.Length) % distantWaitingPalette.Length

                    distantWaitingPalette[idx], false, 8.0f
                else
                    ToeBounceWarmup, true, 20.0f

            | RestartVisual.FreeKick
            | RestartVisual.IndirectFreeKick ->
                if player.RestartRole = RestartRoleVisual.Wall then
                    // Iconic hands-clasped defensive wall stays disciplined through authorization until the kick/jump.
                    WallProtect, true, 35.0f
                elif isExecutor then
                    if inSetup then
                        FocusedBreath, false, 30.0f
                    else
                        NoRoutine, false, 0.0f
                elif player.RestartRole = RestartRoleVisual.Goalkeeper && not ownSide then
                    if inSetup && sinceSeconds < 8.0f then
                        DirectTraffic, false, 8.0f
                    else
                        GoalkeeperSetReady, true, 35.0f
                elif
                    player.RestartRole = RestartRoleVisual.Runner
                    || player.RestartRole = RestartRoleVisual.Marker
                    || player.RestartRole = RestartRoleVisual.Zonal
                then
                    BoxJostleReady, true, 30.0f
                elif
                    ownSide
                    && (player.RestartRole = RestartRoleVisual.Receiver
                        || player.RestartRole = RestartRoleVisual.ShortOption)
                then
                    CallForBall, false, 14.0f
                elif distanceToSpot > 20.0f && inSetup then
                    let idx =
                        int (u0 * float32 distantWaitingPalette.Length) % distantWaitingPalette.Length

                    distantWaitingPalette[idx], false, 9.0f
                else if
                    // Reserve hands-on-hips for a small minority; most nearby players stay coiled & alert.
                    u0 < 0.18f
                then
                    FocusedBreath, false, 18.0f
                else
                    BoxJostleReady, true, 25.0f

            | RestartVisual.GoalKick ->
                if isExecutor then
                    if inSetup && sinceSeconds < 5.0f then
                        DirectTraffic, false, 5.0f
                    else
                        GoalkeeperSetReady, true, 18.0f
                elif ownSide && player.RestartRole = RestartRoleVisual.Receiver then
                    // Only the primary short receiver raises a hand to call for the ball (no synchronized 3-man waving).
                    CallForBall, false, 14.0f
                elif ownSide && player.RestartRole = RestartRoleVisual.Support then
                    let r = if u0 < 0.5f then ToeBounceWarmup else BoxJostleReady
                    r, false, 14.0f
                elif not ownSide && player.RestartRole = RestartRoleVisual.Marker then
                    ToeBounceWarmup, true, 16.0f
                elif inSetup then
                    let idx =
                        int (u0 * float32 distantWaitingPalette.Length) % distantWaitingPalette.Length

                    distantWaitingPalette[idx], false, 8.0f
                else
                    FocusedBreath, false, 12.0f

            | RestartVisual.Penalty ->
                if isExecutor then
                    if inSetup then
                        FocusedBreath, false, 35.0f
                    else
                        NoRoutine, false, 0.0f
                elif player.RestartRole = RestartRoleVisual.Goalkeeper && not ownSide then
                    // Iconic crouched athletic GK penalty stance with active bouncing gloves.
                    GoalkeeperSetReady, true, 45.0f
                elif player.RestartRole = RestartRoleVisual.Support then
                    // Penalty-arc players coiled sprinter-ready for a rebound.
                    BoxJostleReady, true, 45.0f
                elif inSetup then
                    let idx =
                        int (u0 * float32 distantWaitingPalette.Length) % distantWaitingPalette.Length

                    distantWaitingPalette[idx], false, 14.0f
                else
                    FocusedBreath, false, 30.0f

            | RestartVisual.DroppedBall ->
                if isExecutor then
                    FocusedBreath, true, 10.0f
                else
                    ToeBounceWarmup, true, 10.0f

        if routine = NoRoutine || (authorized && not allowDuringAuthorized) then
            ValueNone
        else
            let stagger =
                match routine with
                | WallProtect
                | ThrowInHoldAndScan
                | CornerSignalRaise -> 0.12f * u2
                | _ -> config.StartStaggerSeconds * u2

            let activeTime = sinceSeconds - stagger

            if activeTime <= 0.0f then
                ValueNone
            else
                let entry = smooth (activeTime / config.EntryBlendSeconds)

                let exit =
                    if maxDuration > 0.0f then
                        1.0f - smooth ((activeTime - maxDuration) / config.ReleaseBlendSeconds)
                    else
                        1.0f

                let moveWeight =
                    match routine with
                    | WallProtect ->
                        // Wall players only leave their clasped stance once they genuinely start moving (> 0.85 m/s).
                        1.0f - smooth ((speed - 0.85f) / 0.85f)
                    | GoalkeeperSetReady ->
                        // Goalkeepers keep their crouched ready stance with poised gloves through lateral line shuffles.
                        1.0f - smooth ((speed - 0.90f) / 0.90f)
                    | BoxJostleReady -> 1.0f - smooth ((speed - 0.65f) / 1.15f)
                    | _ -> moveKeep

                let weight = entry * exit * moveWeight

                if weight <= 0.005f then
                    ValueNone
                else
                    ValueSome
                        { Routine = routine
                          Weight = weight
                          PhaseSeconds = activeTime
                          Side = side
                          Seed = seed }
