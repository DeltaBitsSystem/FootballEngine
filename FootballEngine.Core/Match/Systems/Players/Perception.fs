namespace FootballEngine.Core.Match

/// What each player is allowed to know before deciding: who they can see, how
/// pressed they are, which lanes are open and which receivers can see the
/// carrier. Everything downstream is gated by this — a player cannot react to
/// what perception says he does not see. Also refreshes cognitive vitality and
/// decays R6 memory in batch so streaks fade on a schedule.
module PlayerPerception =

    let private pressRadius = 3.5

    type private OppPosScratch() =
        member val X = Array.create<float32> 16 1e9f
        member val Y = Array.create<float32> 16 1e9f

    let private oppPosScratch =
        new System.Threading.ThreadLocal<OppPosScratch>(fun () -> OppPosScratch())

    /// R6: exponentially decay each player's memory mods every interval.
    let private decayMemoryBatch
        (ctx: MatchContext)
        (world: World)
        (tick: int<subtick>)
        (interval: int<subtick>)
        : unit =
        let decay = float ctx.Config.Actions.MemoryMentalDecay

        let decayTeam side =
            let team = MatchWorld.team world side

            for slot in MatchWorld.activeSlots team.Frame do
                let mem = team.Memory.[slot]

                if tick - mem.LastMemoryDecayTick >= interval then
                    let elapsed = float (tick - mem.LastMemoryDecayTick) / float interval
                    let factor = decay ** elapsed

                    team.Memory.[slot] <-
                        { mem with
                            PassFailMod = mem.PassFailMod * factor
                            PassSuccessMod = mem.PassSuccessMod * factor
                            DuelFailMod = mem.DuelFailMod * factor
                            DuelSuccessMod = mem.DuelSuccessMod * factor
                            ShotSuccessMod = mem.ShotSuccessMod * factor
                            StreakMod = mem.StreakMod * factor
                            LastMemoryDecayTick = tick }

        decayTeam ClubSide.Home
        decayTeam ClubSide.Away

    /// Geometry behind lane-clear: distance from a point to the segment a→b
    /// and whether the projection lies inside it. An opponent only blocks a
    /// pass when he is near the segment itself — someone beyond its ends is
    /// irrelevant.
    let private offsetSquaredFromSegment
        (ax: float)
        (ay: float)
        (bx: float)
        (by: float)
        (px: float)
        (py: float)
        : struct (float * bool) =
        let dx = bx - ax
        let dy = by - ay
        let len2 = dx * dx + dy * dy

        if len2 < 1.0e-9 then
            struct ((px - ax) * (px - ax) + (py - ay) * (py - ay), true)
        else
            let t = ((px - ax) * dx + (py - ay) * dy) / len2
            let clamped = MatchMath.clamp 0.0 1.0 t
            let cx = ax + clamped * dx
            let cy = ay + clamped * dy
            struct ((px - cx) * (px - cx) + (py - cy) * (py - cy), t > 0.1 && t < 0.9)

    /// R3 — build the physical and cognitive perception frame for one team.
    let private perceiveTeam (ctx: MatchContext) (world: World) (side: ClubSide) : unit =
        let team = MatchWorld.team world side
        let frame = team.Frame
        let map = PlayerMentalMap.mapOf world side
        let aCfg = ctx.Config.Actions
        let radius = float aCfg.PerceptionRadius

        let carrier =
            match MatchWorld.ballCarrier ctx world with
            | ValueSome(struct (carrierSide, slot, _)) when carrierSide = side -> Some slot
            | _ -> None

        let receiverSlot =
            match world.State.Ball.Control with
            | BallControl.Receiving(recvSide, recvPid, _) when recvSide = side -> MatchWorld.slotIndex ctx side recvPid
            | _ -> -1

        let oppFrame = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
        let opponents = MatchWorld.activeSlots oppFrame
        let pressRadiusSquared = pressRadius * pressRadius
        let nearRadiusSquared = 7.0 * 7.0

        let iCfg = ctx.Config.Intelligence
        let activeSlots = MatchWorld.activeSlots frame
        let closeVoiceRadiusSq = 10.0 * 10.0
        let oppScr = oppPosScratch.Value
        let oppX32 = oppScr.X
        let oppY32 = oppScr.Y
        let oppPosX = oppFrame.PosX
        let oppPosY = oppFrame.PosY
        let oppCount = opponents.Length

        for oi = 0 to oppCount - 1 do
            let s = opponents.[oi]
            oppX32[oi] <- oppPosX.[s]
            oppY32[oi] <- oppPosY.[s]

        for oi = oppCount to oppX32.Length - 1 do
            oppX32[oi] <- 1e9f
            oppY32[oi] <- 1e9f

        let posX = frame.PosX
        let posY = frame.PosY
        let bodyFacing = frame.BodyFacing
        let conditions = frame.Condition
        let cognitiveArr = frame.Cognitive

        for slot in activeSlots do
            let p = MatchWorld.profileOf ctx side slot
            let r = radius + float (p.Anticipation - 60.0f) * 0.2

            let x32 = posX.[slot]
            let y32 = posY.[slot]
            let x = float x32
            let y = float y32
            let facing = float bodyFacing.[slot]
            let faceX, faceY = cos facing, sin facing
            let visionRadiusSquared = r * r

            let struct (visible, near, pressing) =
                SimdKernels.countWithinRadii32
                    oppCount
                    oppX32
                    oppY32
                    x32
                    y32
                    (float32 visionRadiusSquared)
                    (float32 nearRadiusSquared)
                    (float32 pressRadiusSquared)

            let cond = float conditions.[slot]

            let cognitive =
                aCfg.CognitiveFatigueFloor
                + (1.0 - aCfg.CognitiveFatigueFloor)
                  * MatchMath.sigmoid aCfg.CognitiveFatigueSteepness (cond - aCfg.CognitiveFatigueMidpoint)

            cognitiveArr.[slot] <- float32 cognitive

            let isCarrier =
                match carrier with
                | Some cSlot -> cSlot = slot
                | None -> false

            // Directional vision cone: skill widens peripheral awareness; pressure and fatigue create tunnel vision.
            let visionSkill = PlayerMentalMap.readingSkill ctx.Config.Perception p

            let composureFactor = MatchMath.clamp01 (float p.Composure / 100.0)

            let pressureLoad =
                MatchMath.clamp01 (float pressing * 0.5) * (1.0 - 0.4 * composureFactor)

            let fatigueLoad = 1.0 - cognitive

            let tunnelNarrow =
                1.0
                - iCfg.TunnelVisionPenalty
                  * MatchMath.clamp01 (pressureLoad * 0.65 + fatigueLoad * 0.35)

            let halfAngle =
                MatchMath.clamp
                    0.35
                    System.Math.PI
                    ((iCfg.VisionHalfAngleBase + iCfg.VisionSkillSpread * visionSkill) * tunnelNarrow)

            let coneCos = cos halfAngle
            frame.VisionConeCos.[slot] <- float32 coneCos

            // Spatial scan freshness: a man nobody presses looks around and refreshes his mental map, the man on the ball
            // less often than the rest; under pressure he looks up less and the map fades unless he reads the game well.
            PlayerMentalMap.refresh
                ctx.Config.Perception
                map
                frame
                oppFrame
                p
                slot
                coneCos
                cognitive
                pressureLoad
                world.State.Tick

            // Spatial scan freshness: unpressed off-ball players shoulder-check and refresh their mental map;
            // ball focus and direct pressure let that memory decay over ~2-3 seconds.
            let prevScan = float frame.ScanFreshness.[slot]

            let nextScan =
                let looks = if isCarrier then iCfg.CarrierScanShare else 1.0
                let seen = looks * iCfg.ScanBuildRate * (0.6 + 0.8 * visionSkill)

                if pressing = 0 then
                    MatchMath.clamp01 (prevScan + seen)
                else
                    let lost = iCfg.ScanDecayRate * (1.0 + 0.5 * float pressing)
                    MatchMath.clamp01 (prevScan + iCfg.PressedScanShare * seen - lost)

            frame.ScanFreshness.[slot] <- float32 nextScan

            // Blind-side press: an opponent pressing from outside the vision cone when scan memory is stale.
            let mutable blindSide = false

            if pressing > 0 && nextScan < 0.45 then
                for opponentSlot in opponents do
                    if not blindSide then
                        let dx = float oppFrame.PosX.[opponentSlot] - x
                        let dy = float oppFrame.PosY.[opponentSlot] - y
                        let dSq = dx * dx + dy * dy

                        if dSq > 1e-6 && dSq <= pressRadiusSquared then
                            let dot = (faceX * dx + faceY * dy) / sqrt dSq

                            if dot < coneCos then
                                blindSide <- true

            frame.BlindSidePress.[slot] <- blindSide

            // Perceived teammates bitmask: inside directional cone, within voice range (10 m), or held in fresh scan.
            let mutable perceivedMask = 0UL

            if nextScan >= 0.45 then
                for tm in activeSlots do
                    if tm < 64 then
                        perceivedMask <- perceivedMask ||| (1UL <<< tm)
            else
                for tm in activeSlots do
                    if tm < 64 then
                        if tm = slot then
                            perceivedMask <- perceivedMask ||| (1UL <<< tm)
                        else
                            let dx = float frame.PosX.[tm] - x
                            let dy = float frame.PosY.[tm] - y
                            let dSq = dx * dx + dy * dy

                            if dSq <= closeVoiceRadiusSq then
                                perceivedMask <- perceivedMask ||| (1UL <<< tm)
                            elif dSq > 1e-6 then
                                let dot = (faceX * dx + faceY * dy) / sqrt dSq

                                if dot >= coneCos then
                                    perceivedMask <- perceivedMask ||| (1UL <<< tm)

            frame.PerceivedTeammates.[slot] <- perceivedMask
            frame.VisibilityOpp.[slot] <- visible
            frame.VisibilityTm.[slot] <- perceivedMask <> 0UL
            frame.OppsNear.[slot] <- near
            frame.PressCount.[slot] <- pressing

            // Pre-reception planning (ideal observer -> Anticipation/Composure/ScanFreshness degradation):
            // While the pass is in flight, an aware receiver decides whether to lay off first-time, turn into open
            // space on the first touch, or shield the ball; low anticipation degrades to a plain stop-and-trap.
            if slot = receiverSlot then
                let readiness =
                    (float p.Anticipation * 0.60
                     + float p.DecisionMaking * 0.25
                     + float p.Composure * 0.15)
                    * (0.65 + 0.35 * nextScan)
                    * cognitive

                if readiness < iCfg.PreReceptionMinAnticipation then
                    frame.ReceptionPlan.[slot] <- ReceptionIntent.PlainTrap
                else
                    let isComboLink =
                        match team.Attack.Combination with
                        | Some combo when combo.LinkSlot = slot -> true
                        | _ -> false

                    if isComboLink then
                        frame.ReceptionPlan.[slot] <- ReceptionIntent.OneTouchLayoff
                    elif pressing > 0 || blindSide then
                        // Under tight pressure: lay off first-time if a perceived open teammate is nearby, else shield.
                        let mutable hasLayoffTarget = false

                        for tm in activeSlots do
                            if not hasLayoffTarget && tm <> slot && tm <> 0 && tm < 64 then
                                if ((perceivedMask >>> tm) &&& 1UL) = 1UL then
                                    let dtx = float frame.PosX.[tm] - x
                                    let dty = float frame.PosY.[tm] - y

                                    if dtx * dtx + dty * dty <= 18.0 * 18.0 then
                                        hasLayoffTarget <- true

                        frame.ReceptionPlan.[slot] <-
                            if hasLayoffTarget then
                                ReceptionIntent.OneTouchLayoff
                            else
                                ReceptionIntent.ShieldHold
                    else
                        let dir = MatchMath.goalDirection side

                        let aheadX =
                            MatchMath.clamp (-float Pitch.HalfLength) (float Pitch.HalfLength) (x + dir * 4.5)

                        let spaceAhead =
                            SpatialControl.controlAt ctx world side -1 (aheadX * 1.0<meter>) (y * 1.0<meter>)

                        frame.ReceptionPlan.[slot] <-
                            if spaceAhead >= 0.58 then
                                ReceptionIntent.TurnIntoSpace
                            else
                                ReceptionIntent.PlainTrap
            elif not isCarrier then
                frame.ReceptionPlan.[slot] <- ReceptionIntent.PlainTrap

        // On-pitch verbal communication: unpressed vocal teammates (high Leadership/Teamwork) or the goalkeeper
        // within CalloutRadius shout "man on", cancelling blind-side press and partially refreshing spatial scan.
        let calloutRadiusSq = float iCfg.CalloutRadius * float iCfg.CalloutRadius

        for slot in activeSlots do
            frame.CalloutActive.[slot] <- false

            if frame.BlindSidePress.[slot] then
                let sx = float frame.PosX.[slot]
                let sy = float frame.PosY.[slot]
                let mutable warned = false

                for tm in activeSlots do
                    if not warned && tm <> slot && frame.PressCount.[tm] = 0 then
                        let dx = float frame.PosX.[tm] - sx
                        let dy = float frame.PosY.[tm] - sy

                        if dx * dx + dy * dy <= calloutRadiusSq then
                            let tmProfile = MatchWorld.profileOf ctx side tm
                            let gkBonus = if tm = 0 then 8.0 else 0.0

                            let voice =
                                float tmProfile.Personality.Leadership * 100.0 * 0.60
                                + float tmProfile.Teamwork * 0.40
                                + gkBonus

                            if voice >= iCfg.LeadershipCalloutThreshold then
                                warned <- true

                if warned then
                    frame.BlindSidePress.[slot] <- false
                    frame.CalloutActive.[slot] <- true
                    frame.ScanFreshness.[slot] <- min 1.0f (frame.ScanFreshness.[slot] + 0.15f)

        // Lane and cone geometry are relative to the ball carrier.
        match carrier with
        | Some cSlot when MatchWorld.isActive frame cSlot ->
            let cx = float frame.PosX.[cSlot]
            let cy = float frame.PosY.[cSlot]

            // The lanes are the carrier's own read: a body he has not seen does not close one for him.
            let pCfg = ctx.Config.Perception
            let tick = world.State.Tick

            for slot in MatchWorld.activeSlots frame do
                if slot <> cSlot && slot <> 0 then
                    let struct (believedX, believedY) =
                        PlayerMentalMap.believedAt pCfg map cSlot 0 frame slot tick

                    let tx = float believedX
                    let ty = float believedY

                    // A single opponent on the segment does not kill a lane —
                    // the pass can still beat him — but two bodies make a wall.
                    let mutable blockers = 0

                    let mutable opponentIndex = 0
                    let blockRadiusSquared = float aCfg.LaneClearBlockRadius ** 2.0

                    while opponentIndex < opponents.Length && blockers < 2 do
                        let opp = opponents.[opponentIndex]

                        let struct (oppX, oppY) =
                            PlayerMentalMap.believedAt pCfg map cSlot map.OwnCount oppFrame opp tick

                        let ox = float oppX
                        let oy = float oppY
                        let struct (offsetSquared, inside) = offsetSquaredFromSegment cx cy tx ty ox oy

                        if inside && offsetSquared < blockRadiusSquared then
                            blockers <- blockers + 1

                        opponentIndex <- opponentIndex + 1

                    frame.LaneClear.[slot] <- blockers < 2

                    // R3 — a receiver who cannot see the carrier cannot react
                    // to the ball; the cone is that visibility check.
                    if slot = 0 then
                        frame.FaceCone.[slot] <- true
                    else
                        let vx = float frame.VelX.[slot]
                        let vy = float frame.VelY.[slot]
                        let speed = sqrt (vx * vx + vy * vy)

                        let dirX =
                            if speed > 0.5 then
                                vx / speed
                            else
                                float (MatchMath.goalDirection side)

                        let dirY = if speed > 0.5 then vy / speed else 0.0

                        let dx = cx - float frame.PosX.[slot]
                        let dy = cy - float frame.PosY.[slot]
                        let d = sqrt (dx * dx + dy * dy)

                        if d < 0.001 then
                            frame.FaceCone.[slot] <- true
                        else
                            let dot = (dirX * dx + dirY * dy) / d
                            frame.FaceCone.[slot] <- dot > cos (float aCfg.PerceptionConeAngle * 0.5)
                else
                    frame.LaneClear.[slot] <- true
                    frame.FaceCone.[slot] <- true
        | _ -> ()

    let step: SystemStep =
        fun ctx rng world _ ->
            let tick = world.State.Tick
            MatchWorld.bothTeams world (fun side -> perceiveTeam ctx.Ctx world side)
            decayMemoryBatch ctx.Ctx world tick 12000<subtick>
            rng
