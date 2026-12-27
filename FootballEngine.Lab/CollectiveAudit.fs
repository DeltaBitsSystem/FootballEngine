namespace FootballEngine.Lab

open System
open FootballEngine
open FootballEngine.Domain
open FootballEngine.Core.Match

/// Measures collective play, decision tempo, ball contestation, pressing (PPDA),
/// line-breaking penetration (Packing, xT added), spatial structure (inter-line
/// spacing, widths, rest defense), and shooting quality at 40 Hz.
module CollectiveAudit =

    type CollectiveMetrics =
        { Matches: int
          BallInPlayPct: float
          AvgHoldSec: float
          PassesPerPossession: float
          PassToDribbleRatio: float
          MultiPassPossessionPct: float
          AvgOpenPassOptions: float
          ProgressivePossessionPct: float
          Ppda: float
          LineBreakingPassesPerMatch: float
          PackedDefendersPerMatch: float
          XtAddedPerMatch: float
          FinalThirdSharePct: float
          TransitionVelocityMs: float
          CounterPressLatencySec: float
          InterLineSpacingM: float
          DefBlockWidthM: float
          AttBlockWidthM: float
          BlockCompactnessM: float
          RestDefenseBalance: float
          PassNetworkEntropy: float
          CounterAttacksPerMatch: float
          CounterShotsPerMatch: float
          ChallengesPerMatch: float
          ContestRatePct: float
          SwarmRatePct: float
          ShotsPerMatch: float
          OnTargetPct: float
          InsideBoxShotPct: float
          AvgShotXg: float
          MedianShotDistM: float
          GoalsPerMatch: float
          FoulsPerMatch: float }

    let neutralPersonality: BehaviorProfile =
        { Composure = 50.0f
          Aggression = 50.0f
          RiskTaking = 50.0f
          Flair = 50.0f
          Leadership = 50.0f
          Consistency = 50.0f }

    let flattenProfile (skill: float32) (p: PlayerProfile) : PlayerProfile =
        { p with
            Pace = skill
            Strength = skill
            Stamina = skill
            Agility = skill
            Vision = skill
            Passing = skill
            Finishing = skill
            Crossing = skill
            Dribbling = skill
            Tackling = skill
            Marking = skill
            Positioning = skill
            Anticipation = skill
            Composure = skill
            Aggression = skill
            Flair = skill
            Teamwork = skill
            DecisionMaking = skill
            Personality = neutralPersonality
            Heading = skill
            JumpingReach = skill
            FreeKick = skill
            Penalty = skill
            LongShots = skill
            Kicking = skill
            Handling = skill
            AerialReach = skill }

    let flattenLineup (skill: float32) (lineup: Lineup) : Lineup =
        { lineup with
            Profiles = lineup.Profiles |> Array.map (flattenProfile skill) }

    /// Builds a symmetric mirror context from `baseCtx` where both sides have flat `skill`,
    /// identical tactics, and zero home advantage.
    let mirrorContext (flatSkill: float32) (baseCtx: MatchContext) : MatchContext =
        let homeLineup = flattenLineup flatSkill baseCtx.HomeLineup

        let awayProfiles =
            homeLineup.Profiles
            |> Array.mapi (fun i p -> { p with Id = PlayerId(200000 + i) })

        let awayLineup =
            { homeLineup with
                Profiles = awayProfiles }

        let neutralAdv: HomeAdvantageConfig =
            { CrowdSupport = 0.0f
              Familiarity = 1.0f }

        let homeClub =
            { baseCtx.HomeClub with
                HomeAdvantage = neutralAdv
                AttackPrior = Map.empty
                Manager =
                    { baseCtx.HomeClub.Manager with
                        Autonomous = false } }

        let awayClub =
            { homeClub with
                Id = baseCtx.AwayClub.Id
                Name = baseCtx.AwayClub.Name }

        { baseCtx with
            HomeClub = homeClub
            AwayClub = awayClub
            HomeLineup = homeLineup
            AwayLineup = awayLineup
            HomeParticipants = MatchLineupBoundary.fromLineup homeLineup
            AwayParticipants = MatchLineupBoundary.fromLineup awayLineup }

    let private isChallengeKind =
        function
        | ContactActionKind.ContactStandingTackle
        | ContactActionKind.ContactSlidingTackle
        | ContactActionKind.ContactShoulderChallenge -> true
        | _ -> false

    let private teamEntropy (counts: int[]) : float =
        let mutable total = 0

        for c in counts do
            total <- total + c

        if total <= 0 then
            0.0
        else
            let mutable h = 0.0

            for c in counts do
                if c > 0 then
                    let p = float c / float total
                    h <- h - p * log p

            h / log (float (max 2 counts.Length))

    /// Evaluates one context with per-tick 40 Hz tracking and event-level observation.
    let observeContext (ctx: MatchContext) (seed: uint64) : CollectiveMetrics =
        let mutable totalTicks = 0
        let mutable liveTicks = 0
        let mutable carrierTicks = 0
        let mutable finalThirdTicks = 0
        let mutable holdCount = 0
        let mutable currentHoldTicks = 0
        let mutable holdTicksTotal = 0
        let mutable lastCarrier = PlayerId -1

        let mutable possessions = 0
        let mutable currentPossPasses = 0
        let mutable totalPossPasses = 0
        let mutable multiPassPossessions = 0
        let mutable progressivePossessions = 0
        let mutable currentPossStartX = 0.0
        let mutable currentPossMaxX = 0.0
        let mutable currentPossMax5sX = 0.0
        let mutable currentPossSide: ClubSide option = None
        let mutable currentPossStartTick = 0<subtick>
        let mutable currentPossCounterEligible = false
        let mutable currentPossCounterEntered = false
        let mutable currentPossCounterShot = false

        let mutable transVelSum = 0.0
        let mutable transVelCount = 0

        let mutable awaitingCounterPress = false
        let mutable counterPressDefSide = ClubSide.Home
        let mutable counterPressStartTick = 0<subtick>
        let mutable counterPressLatSum = 0.0
        let mutable counterPressCount = 0

        let mutable restDefSum = 0.0
        let mutable restDefCount = 0

        let mutable counterAttacks = 0
        let mutable counterShots = 0

        let mutable passEvents = 0
        let mutable dribbleEvents = 0
        let mutable challenges = 0
        let mutable fouls = 0

        let mutable ppdaOppPasses = 0
        let mutable ppdaDefActions = 0
        let mutable lineBreakingPasses = 0
        let mutable packedDefenders = 0
        let mutable xtAdded = 0.0

        let homePassCounts = Array.zeroCreate<int> 11
        let awayPassCounts = Array.zeroCreate<int> 11

        let mutable openPassOptionsSum = 0.0
        let mutable nearDefenderTicks = 0
        let mutable contestedTicks = 0
        let mutable swarmTicks = 0

        let mutable blockCompactSum = 0.0
        let mutable blockCompactSamples = 0
        let mutable interLineSum = 0.0
        let mutable interLineSamples = 0
        let mutable defWidthSum = 0.0
        let mutable attWidthSum = 0.0
        let mutable widthSamples = 0

        let mutable shots = 0
        let mutable onTarget = 0
        let mutable insideBoxShots = 0
        let mutable shotXgSum = 0.0
        let mutable goals = 0
        let shotDists = ResizeArray<float>()

        let defXScratch = Array.zeroCreate<float> 10

        let closePossession (endTick: int<subtick>) =
            if currentPossSide.IsSome then
                possessions <- possessions + 1
                totalPossPasses <- totalPossPasses + currentPossPasses

                if currentPossPasses >= 3 then
                    multiPassPossessions <- multiPassPossessions + 1

                if currentPossMaxX - currentPossStartX >= 15.0 then
                    progressivePossessions <- progressivePossessions + 1

                let elapsed5s = min 5.0 (max 0.25 (float (endTick - currentPossStartTick) / 40.0))
                let delta5s = max 0.0 (currentPossMax5sX - currentPossStartX)
                transVelSum <- transVelSum + delta5s / elapsed5s
                transVelCount <- transVelCount + 1

                if currentPossCounterEntered then
                    counterAttacks <- counterAttacks + 1

                if currentPossCounterShot then
                    counterShots <- counterShots + 1

            currentPossPasses <- 0
            currentPossSide <- None
            currentPossCounterEligible <- false
            currentPossCounterEntered <- false
            currentPossCounterShot <- false

        let finishHold () =
            if lastCarrier <> PlayerId -1 then
                holdTicksTotal <- holdTicksTotal + currentHoldTicks
                holdCount <- holdCount + 1
                lastCarrier <- PlayerId -1
                currentHoldTicks <- 0

        let inPressZone (attSide: ClubSide) (x: float<meter>) =
            // Attacking side's own 60%: from own goal (-52.5) up to +10.5 in opponent half.
            float x * MatchMath.goalDirection attSide < 10.5

        let observe (world: World) (events: MatchEvent seq) =
            totalTicks <- totalTicks + 1

            if world.State.Flow = MatchFlow.Live then
                liveTicks <- liveTicks + 1

            for ev in events do
                match ev.Data with
                | EventData.Pass(passer, _, _, _, completed, fromX, fromY, toX, toY) ->
                    passEvents <- passEvents + 1

                    match MatchWorld.sideOfPlayer ctx passer with
                    | ValueSome side ->
                        let pSlot = MatchWorld.slotIndex ctx side passer

                        if pSlot >= 0 && pSlot < 11 then
                            if side = ClubSide.Home then
                                homePassCounts[pSlot] <- homePassCounts[pSlot] + 1
                            else
                                awayPassCounts[pSlot] <- awayPassCounts[pSlot] + 1

                        if inPressZone side fromX then
                            ppdaOppPasses <- ppdaOppPasses + 1

                        if completed then
                            currentPossPasses <- currentPossPasses + 1
                            let dir = MatchMath.goalDirection side
                            let fx = float fromX * dir
                            let tx = float toX * dir

                            let dxT =
                                DecisionValue.threat
                                    ctx.Config.ExpectedValue
                                    side
                                    toX
                                    toY
                                    (DecisionValue.coverAhead world side toX)
                                - DecisionValue.threat
                                    ctx.Config.ExpectedValue
                                    side
                                    fromX
                                    fromY
                                    (DecisionValue.coverAhead world side fromX)

                            if dxT > 0.0 then
                                xtAdded <- xtAdded + dxT

                            if tx - fx >= 5.0 then
                                let defFrame = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
                                let mutable packed = 0

                                for oSlot in MatchWorld.activeSlots defFrame do
                                    if not (MatchWorld.profileOf ctx (MatchWorld.oppOf side) oSlot).IsGK then
                                        let ox = float defFrame.PosX[oSlot] * dir

                                        if ox > fx && ox < tx then
                                            packed <- packed + 1

                                packedDefenders <- packedDefenders + packed

                                if packed >= 2 then
                                    lineBreakingPasses <- lineBreakingPasses + 1
                    | ValueNone -> ()
                | EventData.Dribble _ -> dribbleEvents <- dribbleEvents + 1
                | EventData.Tackle(winner, _) ->
                    challenges <- challenges + 1

                    match MatchWorld.sideOfPlayer ctx winner with
                    | ValueSome defSide when inPressZone (MatchWorld.oppOf defSide) world.State.Ball.Position.X ->
                        ppdaDefActions <- ppdaDefActions + 1
                    | _ -> ()
                | EventData.Interception(interceptor, _) ->
                    match MatchWorld.sideOfPlayer ctx interceptor with
                    | ValueSome defSide when inPressZone (MatchWorld.oppOf defSide) world.State.Ball.Position.X ->
                        ppdaDefActions <- ppdaDefActions + 1
                    | _ -> ()
                | EventData.Foul(fouler, _, _, _, _) ->
                    fouls <- fouls + 1

                    match MatchWorld.sideOfPlayer ctx fouler with
                    | ValueSome defSide when inPressZone (MatchWorld.oppOf defSide) world.State.Ball.Position.X ->
                        ppdaDefActions <- ppdaDefActions + 1
                    | _ -> ()
                | EventData.PhysicalContact record ->
                    match record.ActionKind with
                    | ValueSome(ContactActionKind.ContactShoulderChallenge) ->
                        challenges <- challenges + 1

                        match MatchWorld.sideOfPlayer ctx record.Actor with
                        | ValueSome defSide when inPressZone (MatchWorld.oppOf defSide) world.State.Ball.Position.X ->
                            ppdaDefActions <- ppdaDefActions + 1
                        | _ -> ()
                    | _ -> ()
                | EventData.Shot(shooter, result, xg, _, sx, sy) ->
                    shots <- shots + 1
                    shotXgSum <- shotXgSum + xg

                    match result with
                    | ShotResult.OnTarget _ -> onTarget <- onTarget + 1
                    | _ -> ()

                    let sideOpt = MatchWorld.sideOfPlayer ctx shooter

                    match sideOpt with
                    | ValueSome side ->
                        shotDists.Add(MatchMath.distanceToGoal side sx sy)
                        let goalX = float (MatchMath.goalX side)

                        if abs (goalX - float sx) <= 16.5 && abs (float sy) <= 20.16 then
                            insideBoxShots <- insideBoxShots + 1
                    | ValueNone -> ()

                    if
                        currentPossCounterEligible
                        && not currentPossCounterShot
                        && world.State.Tick - currentPossStartTick <= 320<subtick>
                    then
                        currentPossCounterShot <- true
                | EventData.Goal _ -> goals <- goals + 1
                | EventData.Possession(side, _) ->
                    let dir = MatchMath.goalDirection side
                    let bx = float world.State.Ball.Position.X * dir

                    if currentPossSide <> Some side then
                        match currentPossSide with
                        | Some prevSide ->
                            // Turnover in prevSide's attacking half: record Rest Defense balance and start counter-press timer.
                            let prevDir = MatchMath.goalDirection prevSide
                            let prevBx = float world.State.Ball.Position.X * prevDir

                            if prevBx > 0.0 then
                                let prevFrame = (MatchWorld.team world prevSide).Frame
                                let newFrame = (MatchWorld.team world side).Frame
                                let mutable ownBehind = 0
                                let mutable oppAhead = 0

                                for s in MatchWorld.activeSlots prevFrame do
                                    if not (MatchWorld.profileOf ctx prevSide s).IsGK then
                                        if float prevFrame.PosX[s] * prevDir < prevBx then
                                            ownBehind <- ownBehind + 1

                                for s in MatchWorld.activeSlots newFrame do
                                    if not (MatchWorld.profileOf ctx side s).IsGK then
                                        if float newFrame.PosX[s] * prevDir >= prevBx - 5.0 then
                                            oppAhead <- oppAhead + 1

                                restDefSum <- restDefSum + float (ownBehind - oppAhead)
                                restDefCount <- restDefCount + 1
                                awaitingCounterPress <- true
                                counterPressDefSide <- prevSide
                                counterPressStartTick <- world.State.Tick
                        | None -> ()

                        closePossession world.State.Tick
                        currentPossSide <- Some side
                        currentPossStartX <- bx
                        currentPossMaxX <- bx
                        currentPossMax5sX <- bx
                        currentPossStartTick <- world.State.Tick
                        currentPossCounterEligible <- bx < -5.0
                | _ -> ()

            if world.State.Flow = MatchFlow.Live then
                match world.State.Ball.Control with
                | BallControl.Controlled(side, pid) ->
                    if pid = lastCarrier then
                        currentHoldTicks <- currentHoldTicks + 1
                    else
                        finishHold ()
                        lastCarrier <- pid
                        currentHoldTicks <- 1

                    let dir = MatchMath.goalDirection side
                    let bx = float world.State.Ball.Position.X * dir

                    if bx > currentPossMaxX then
                        currentPossMaxX <- bx

                    if
                        world.State.Tick - currentPossStartTick <= 200<subtick>
                        && bx > currentPossMax5sX
                    then
                        currentPossMax5sX <- bx

                    if bx >= 17.5 then
                        finalThirdTicks <- finalThirdTicks + 1

                    if
                        currentPossCounterEligible
                        && not currentPossCounterEntered
                        && world.State.Tick - currentPossStartTick <= 320<subtick>
                        && bx >= 17.5
                    then
                        currentPossCounterEntered <- true

                    let attTeam = MatchWorld.team world side
                    let defTeam = MatchWorld.team world (MatchWorld.oppOf side)
                    let carrierSlot = MatchWorld.slotIndex ctx side pid

                    if carrierSlot >= 0 then
                        carrierTicks <- carrierTicks + 1
                        let cx = float attTeam.Frame.PosX[carrierSlot]
                        let cy = float attTeam.Frame.PosY[carrierSlot]

                        if awaitingCounterPress && MatchWorld.oppOf side = counterPressDefSide then
                            let elapsedSec = float (world.State.Tick - counterPressStartTick) / 40.0
                            let mutable minD2 = Double.MaxValue

                            for oSlot in MatchWorld.activeSlots defTeam.Frame do
                                if not (MatchWorld.profileOf ctx counterPressDefSide oSlot).IsGK then
                                    let ox = float defTeam.Frame.PosX[oSlot]
                                    let oy = float defTeam.Frame.PosY[oSlot]
                                    let d2 = (ox - cx) * (ox - cx) + (oy - cy) * (oy - cy)

                                    if d2 < minD2 then
                                        minD2 <- d2

                            if minD2 <= 9.0 || elapsedSec >= 6.0 then
                                counterPressLatSum <- counterPressLatSum + min 6.0 elapsedSec
                                counterPressCount <- counterPressCount + 1
                                awaitingCounterPress <- false

                        // Open pass options (within 28 m, no opponent within 3.5 m of lane).
                        let mutable openOpts = 0

                        for tSlot in MatchWorld.activeSlots attTeam.Frame do
                            if tSlot <> carrierSlot && not (MatchWorld.profileOf ctx side tSlot).IsGK then
                                let tx = float attTeam.Frame.PosX[tSlot]
                                let ty = float attTeam.Frame.PosY[tSlot]
                                let dx = tx - cx
                                let dy = ty - cy
                                let lenSq = dx * dx + dy * dy

                                if lenSq >= 9.0 && lenSq <= 784.0 then
                                    let mutable blocked = false

                                    for oSlot in MatchWorld.activeSlots defTeam.Frame do
                                        if not blocked then
                                            let ox = float defTeam.Frame.PosX[oSlot] - cx
                                            let oy = float defTeam.Frame.PosY[oSlot] - cy
                                            let frac = max 0.0 (min 1.0 ((ox * dx + oy * dy) / lenSq))
                                            let ex = ox - frac * dx
                                            let ey = oy - frac * dy

                                            if ex * ex + ey * ey < 12.25 then
                                                blocked <- true

                                    if not blocked then
                                        openOpts <- openOpts + 1

                        openPassOptionsSum <- openPassOptionsSum + float openOpts

                        let mutable within25 = false
                        let mutable within35Count = 0
                        let mutable activeChallenge = false
                        let mutable minDefX = Double.MaxValue
                        let mutable maxDefX = -Double.MaxValue
                        let mutable minDefY = Double.MaxValue
                        let mutable maxDefY = -Double.MaxValue
                        let mutable defOutCount = 0
                        let defDir = -dir

                        for oSlot in MatchWorld.activeSlots defTeam.Frame do
                            let ox = float defTeam.Frame.PosX[oSlot]
                            let oy = float defTeam.Frame.PosY[oSlot]
                            let dSq = (ox - cx) * (ox - cx) + (oy - cy) * (oy - cy)

                            if dSq <= 6.25 then
                                within25 <- true

                            if dSq <= 12.25 then
                                within35Count <- within35Count + 1

                            match defTeam.Frame.ContactActions[oSlot] with
                            | ValueSome a when isChallengeKind a.Kind -> activeChallenge <- true
                            | _ -> ()

                            if not (MatchWorld.profileOf ctx (MatchWorld.oppOf side) oSlot).IsGK then
                                if ox < minDefX then
                                    minDefX <- ox

                                if ox > maxDefX then
                                    maxDefX <- ox

                                if oy < minDefY then
                                    minDefY <- oy

                                if oy > maxDefY then
                                    maxDefY <- oy

                                if defOutCount < defXScratch.Length then
                                    defXScratch[defOutCount] <- ox * defDir
                                    defOutCount <- defOutCount + 1

                        let mutable minAttY = Double.MaxValue
                        let mutable maxAttY = -Double.MaxValue

                        for tSlot in MatchWorld.activeSlots attTeam.Frame do
                            if not (MatchWorld.profileOf ctx side tSlot).IsGK then
                                let ty = float attTeam.Frame.PosY[tSlot]

                                if ty < minAttY then
                                    minAttY <- ty

                                if ty > maxAttY then
                                    maxAttY <- ty

                        if within25 then
                            nearDefenderTicks <- nearDefenderTicks + 1

                            if activeChallenge then
                                contestedTicks <- contestedTicks + 1

                        if within35Count >= 3 then
                            swarmTicks <- swarmTicks + 1

                        if maxDefX > minDefX then
                            blockCompactSum <- blockCompactSum + (maxDefX - minDefX)
                            blockCompactSamples <- blockCompactSamples + 1

                        if maxDefY > minDefY && maxAttY > minAttY then
                            defWidthSum <- defWidthSum + (maxDefY - minDefY)
                            attWidthSum <- attWidthSum + (maxAttY - minAttY)
                            widthSamples <- widthSamples + 1

                        if defOutCount >= 8 then
                            Array.Sort(defXScratch, 0, defOutCount)

                            let backLine =
                                (defXScratch[0] + defXScratch[1] + defXScratch[2] + defXScratch[3]) * 0.25

                            let midLine =
                                (defXScratch[4] + defXScratch[5] + defXScratch[6] + defXScratch[7]) * 0.25

                            interLineSum <- interLineSum + max 0.0 (midLine - backLine)
                            interLineSamples <- interLineSamples + 1
                | _ -> finishHold ()
            else
                finishHold ()

        let finalWorld = SimulatorRunner.runContextObserved ctx seed observe
        finishHold ()
        closePossession finalWorld.State.Tick

        let poss = max 1 possessions
        let cTicks = max 1 carrierTicks
        let hCount = max 1 holdCount
        let nShots = max 1 shots

        let medianDist =
            if shotDists.Count = 0 then
                0.0
            else
                let arr = shotDists.ToArray()
                Array.Sort arr
                arr[arr.Length / 2]

        { Matches = 1
          BallInPlayPct = 100.0 * float liveTicks / float (max 1 totalTicks)
          AvgHoldSec = float holdTicksTotal / float hCount / 40.0
          PassesPerPossession = float totalPossPasses / float poss
          PassToDribbleRatio = float passEvents / float (max 1 dribbleEvents)
          MultiPassPossessionPct = 100.0 * float multiPassPossessions / float poss
          AvgOpenPassOptions = openPassOptionsSum / float cTicks
          ProgressivePossessionPct = 100.0 * float progressivePossessions / float poss
          Ppda = float ppdaOppPasses / float (max 1 ppdaDefActions)
          LineBreakingPassesPerMatch = float lineBreakingPasses
          PackedDefendersPerMatch = float packedDefenders
          XtAddedPerMatch = xtAdded
          FinalThirdSharePct = 100.0 * float finalThirdTicks / float cTicks
          TransitionVelocityMs = transVelSum / float (max 1 transVelCount)
          CounterPressLatencySec =
            if counterPressCount > 0 then
                counterPressLatSum / float counterPressCount
            else
                0.0
          InterLineSpacingM =
            if interLineSamples > 0 then
                interLineSum / float interLineSamples
            else
                0.0
          DefBlockWidthM =
            if widthSamples > 0 then
                defWidthSum / float widthSamples
            else
                0.0
          AttBlockWidthM =
            if widthSamples > 0 then
                attWidthSum / float widthSamples
            else
                0.0
          BlockCompactnessM =
            if blockCompactSamples > 0 then
                blockCompactSum / float blockCompactSamples
            else
                0.0
          RestDefenseBalance =
            if restDefCount > 0 then
                restDefSum / float restDefCount
            else
                0.0
          PassNetworkEntropy = (teamEntropy homePassCounts + teamEntropy awayPassCounts) * 0.5
          CounterAttacksPerMatch = float counterAttacks
          CounterShotsPerMatch = float counterShots
          ChallengesPerMatch = float challenges
          ContestRatePct =
            if nearDefenderTicks > 0 then
                100.0 * float contestedTicks / float nearDefenderTicks
            else
                0.0
          SwarmRatePct = 100.0 * float swarmTicks / float cTicks
          ShotsPerMatch = float shots
          OnTargetPct = 100.0 * float onTarget / float nShots
          InsideBoxShotPct = 100.0 * float insideBoxShots / float nShots
          AvgShotXg = shotXgSum / float nShots
          MedianShotDistM = medianDist
          GoalsPerMatch = float goals
          FoulsPerMatch = float fouls }

    let aggregate (items: CollectiveMetrics[]) : CollectiveMetrics =
        let n = float (max 1 items.Length)
        let avg f = (items |> Array.sumBy f) / n

        { Matches = items.Length
          BallInPlayPct = avg _.BallInPlayPct
          AvgHoldSec = avg _.AvgHoldSec
          PassesPerPossession = avg _.PassesPerPossession
          PassToDribbleRatio = avg _.PassToDribbleRatio
          MultiPassPossessionPct = avg _.MultiPassPossessionPct
          AvgOpenPassOptions = avg _.AvgOpenPassOptions
          ProgressivePossessionPct = avg _.ProgressivePossessionPct
          Ppda = avg _.Ppda
          LineBreakingPassesPerMatch = avg _.LineBreakingPassesPerMatch
          PackedDefendersPerMatch = avg _.PackedDefendersPerMatch
          XtAddedPerMatch = avg _.XtAddedPerMatch
          FinalThirdSharePct = avg _.FinalThirdSharePct
          TransitionVelocityMs = avg _.TransitionVelocityMs
          CounterPressLatencySec = avg _.CounterPressLatencySec
          InterLineSpacingM = avg _.InterLineSpacingM
          DefBlockWidthM = avg _.DefBlockWidthM
          AttBlockWidthM = avg _.AttBlockWidthM
          BlockCompactnessM = avg _.BlockCompactnessM
          RestDefenseBalance = avg _.RestDefenseBalance
          PassNetworkEntropy = avg _.PassNetworkEntropy
          CounterAttacksPerMatch = avg _.CounterAttacksPerMatch
          CounterShotsPerMatch = avg _.CounterShotsPerMatch
          ChallengesPerMatch = avg _.ChallengesPerMatch
          ContestRatePct = avg _.ContestRatePct
          SwarmRatePct = avg _.SwarmRatePct
          ShotsPerMatch = avg _.ShotsPerMatch
          OnTargetPct = avg _.OnTargetPct
          InsideBoxShotPct = avg _.InsideBoxShotPct
          AvgShotXg = avg _.AvgShotXg
          MedianShotDistM = avg _.MedianShotDistM
          GoalsPerMatch = avg _.GoalsPerMatch
          FoulsPerMatch = avg _.FoulsPerMatch }

    let measure
        (mirror: bool)
        (flatSkill: float32)
        (cfg: BalanceConfig)
        (seedBase: uint64)
        (n: int)
        : CollectiveMetrics =
        let seeds = [| for i in 0 .. n - 1 -> seedBase + uint64 i * 1013UL |]

        seeds
        |> Array.Parallel.map (fun seed ->
            let baseCtx = SimulatorRunner.corpusContext cfg seed
            let ctx = if mirror then mirrorContext flatSkill baseCtx else baseCtx
            observeContext ctx seed)
        |> aggregate

    type private Band = float * float

    type private ProBands =
        { AvgHoldSec: Band
          PassesPerPossession: Band
          PassToDribbleRatio: Band
          MultiPassPossessionPct: Band
          AvgOpenPassOptions: Band
          ProgressivePossessionPct: Band
          Ppda: Band
          LineBreakingPassesPerMatch: Band
          PackedDefendersPerMatch: Band
          XtAddedPerMatch: Band
          FinalThirdSharePct: Band
          TransitionVelocityMs: Band
          CounterPressLatencySec: Band
          InterLineSpacingM: Band
          DefBlockWidthM: Band
          AttBlockWidthM: Band
          BlockCompactnessM: Band
          RestDefenseBalance: Band
          PassNetworkEntropy: Band
          ContestRatePct: Band
          SwarmRatePct: Band
          ShotsPerMatch: Band
          OnTargetPct: Band
          InsideBoxShotPct: Band
          AvgShotXg: Band
          MedianShotDistM: Band
          GoalsPerMatch: Band
          FoulsPerMatch: Band }

    let private proBands: ProBands =
        { AvgHoldSec = (0.35, 1.15)
          PassesPerPossession = (2.40, 5.50)
          PassToDribbleRatio = (3.00, 10.00)
          MultiPassPossessionPct = (22.0, 55.0)
          AvgOpenPassOptions = (1.80, 4.20)
          ProgressivePossessionPct = (22.0, 50.0)
          Ppda = (7.0, 14.0)
          LineBreakingPassesPerMatch = (18.0, 42.0)
          PackedDefendersPerMatch = (80.0, 180.0)
          XtAddedPerMatch = (1.20, 3.20)
          FinalThirdSharePct = (26.0, 46.0)
          TransitionVelocityMs = (1.30, 2.80)
          CounterPressLatencySec = (1.20, 3.20)
          InterLineSpacingM = (8.0, 15.0)
          DefBlockWidthM = (28.0, 42.0)
          AttBlockWidthM = (44.0, 62.0)
          BlockCompactnessM = (26.0, 42.0)
          RestDefenseBalance = (0.8, 3.0)
          PassNetworkEntropy = (0.88, 0.99)
          ContestRatePct = (15.0, 50.0)
          SwarmRatePct = (0.0, 8.0)
          ShotsPerMatch = (20.0, 34.0)
          OnTargetPct = (32.0, 48.0)
          InsideBoxShotPct = (55.0, 82.0)
          AvgShotXg = (0.08, 0.16)
          MedianShotDistM = (14.0, 20.0)
          GoalsPerMatch = (2.2, 3.6)
          FoulsPerMatch = (16.0, 28.0) }

    let private bandScore (value: float) ((lo, hi): Band) : float =
        if value >= lo && value <= hi then
            1.0
        elif value < lo then
            max 0.0 (1.0 - (lo - value) / max 0.1 (hi - lo))
        else
            max 0.0 (1.0 - (value - hi) / max 0.1 (hi - lo))

    let private bandTag (value: float) ((lo, hi): Band) : string =
        if value < lo then "LOW"
        elif value > hi then "HIGH"
        else "OK"

    let score (m: CollectiveMetrics) : float =
        let p = proBands

        let parts =
            [ 1.3, bandScore m.AvgHoldSec p.AvgHoldSec
              1.4, bandScore m.PassesPerPossession p.PassesPerPossession
              1.4, bandScore m.PassToDribbleRatio p.PassToDribbleRatio
              1.2, bandScore m.MultiPassPossessionPct p.MultiPassPossessionPct
              1.2, bandScore m.AvgOpenPassOptions p.AvgOpenPassOptions
              1.1, bandScore m.ProgressivePossessionPct p.ProgressivePossessionPct
              1.3, bandScore m.Ppda p.Ppda
              1.4, bandScore m.LineBreakingPassesPerMatch p.LineBreakingPassesPerMatch
              1.2, bandScore m.PackedDefendersPerMatch p.PackedDefendersPerMatch
              1.3, bandScore m.XtAddedPerMatch p.XtAddedPerMatch
              1.1, bandScore m.FinalThirdSharePct p.FinalThirdSharePct
              1.2, bandScore m.TransitionVelocityMs p.TransitionVelocityMs
              1.2, bandScore m.CounterPressLatencySec p.CounterPressLatencySec
              1.2, bandScore m.InterLineSpacingM p.InterLineSpacingM
              1.0, bandScore m.DefBlockWidthM p.DefBlockWidthM
              1.0, bandScore m.AttBlockWidthM p.AttBlockWidthM
              1.0, bandScore m.BlockCompactnessM p.BlockCompactnessM
              1.2, bandScore m.RestDefenseBalance p.RestDefenseBalance
              1.1, bandScore m.PassNetworkEntropy p.PassNetworkEntropy
              1.3, bandScore m.ContestRatePct p.ContestRatePct
              1.1, bandScore m.SwarmRatePct p.SwarmRatePct
              1.1, bandScore m.ShotsPerMatch p.ShotsPerMatch
              1.3, bandScore m.OnTargetPct p.OnTargetPct
              1.0, bandScore m.InsideBoxShotPct p.InsideBoxShotPct
              1.1, bandScore m.AvgShotXg p.AvgShotXg
              1.0, bandScore m.MedianShotDistM p.MedianShotDistM
              1.1, bandScore m.GoalsPerMatch p.GoalsPerMatch
              1.1, bandScore m.FoulsPerMatch p.FoulsPerMatch ]

        let wSum = parts |> List.sumBy fst
        let weighted = parts |> List.sumBy (fun (w, s) -> w * s)
        100.0 * weighted / wSum

    let private row (label: string) (v: float) (fmt: string) (band: Band) =
        let (lo, hi) = band
        let tag = bandTag v band
        let valStr = v.ToString(fmt, Globalization.CultureInfo.InvariantCulture)
        let loStr = lo.ToString(fmt, Globalization.CultureInfo.InvariantCulture)
        let hiStr = hi.ToString(fmt, Globalization.CultureInfo.InvariantCulture)
        printfn "  %-26s %7s   [%s..%s] %s" label valStr loStr hiStr tag

    let run (mirror: bool) (flatSkill: float32) (cfg: BalanceConfig) (seedBase: uint64) (n: int) : float =
        let p = proBands
        let m = measure mirror flatSkill cfg seedBase n
        let s = score m

        let mode =
            if mirror then
                sprintf "mirror flat=%.0f" flatSkill
            else
                "corpus"

        printfn
            "== CollectiveAudit (%s, %d matches, seedBase=%d, ball-in-play %.1f%%) =="
            mode
            n
            seedBase
            m.BallInPlayPct

        printfn "-- Tempo & Circulation --"
        row "avg hold time (s)" m.AvgHoldSec "0.00" p.AvgHoldSec
        row "passes / possession" m.PassesPerPossession "0.00" p.PassesPerPossession
        row "pass / dribble ratio" m.PassToDribbleRatio "0.00" p.PassToDribbleRatio
        row "3+ pass possessions (%)" m.MultiPassPossessionPct "0.0" p.MultiPassPossessionPct
        row "open pass options" m.AvgOpenPassOptions "0.00" p.AvgOpenPassOptions
        row "pass network entropy" m.PassNetworkEntropy "0.00" p.PassNetworkEntropy
        printfn "-- Penetration & Threat --"
        row "line-breaking passes" m.LineBreakingPassesPerMatch "0.0" p.LineBreakingPassesPerMatch
        row "packed defenders" m.PackedDefendersPerMatch "0.0" p.PackedDefendersPerMatch
        row "xT added / match" m.XtAddedPerMatch "0.00" p.XtAddedPerMatch
        row "progressive poss (%)" m.ProgressivePossessionPct "0.0" p.ProgressivePossessionPct
        row "final-third share (%)" m.FinalThirdSharePct "0.0" p.FinalThirdSharePct
        printfn "-- Pressing & Transitions --"
        row "PPDA" m.Ppda "0.0" p.Ppda
        row "transition vel (m/s)" m.TransitionVelocityMs "0.00" p.TransitionVelocityMs
        row "counter-press lat (s)" m.CounterPressLatencySec "0.00" p.CounterPressLatencySec
        row "contest rate (<2.5m %)" m.ContestRatePct "0.0" p.ContestRatePct
        row "fouls / match" m.FoulsPerMatch "0.0" p.FoulsPerMatch
        printfn "-- Spatial Structure & Rest Defense --"
        row "inter-line spacing (m)" m.InterLineSpacingM "0.0" p.InterLineSpacingM
        row "def block width (m)" m.DefBlockWidthM "0.0" p.DefBlockWidthM
        row "att block width (m)" m.AttBlockWidthM "0.0" p.AttBlockWidthM
        row "block compactness (m)" m.BlockCompactnessM "0.0" p.BlockCompactnessM
        row "rest defense balance" m.RestDefenseBalance "0.00" p.RestDefenseBalance
        row "swarm rate (>=3 def %)" m.SwarmRatePct "0.0" p.SwarmRatePct
        printfn "-- Shooting & Finishing --"
        row "shots / match" m.ShotsPerMatch "0.0" p.ShotsPerMatch
        row "on target (%)" m.OnTargetPct "0.0" p.OnTargetPct
        row "inside box (%)" m.InsideBoxShotPct "0.0" p.InsideBoxShotPct
        row "avg xG / shot" m.AvgShotXg "0.000" p.AvgShotXg
        row "median shot dist (m)" m.MedianShotDistM "0.0" p.MedianShotDistM
        row "goals / match" m.GoalsPerMatch "0.00" p.GoalsPerMatch
        printfn "  pro collective score:    %6.1f / 100" s
        s

    /// Measures the tactical fingerprint of each Philosophy on identical flat-70 squads.
    let philosophyAudit (cfg: BalanceConfig) (seedBase: uint64) (n: int) : unit =
        let seeds = [| for i in 0 .. n - 1 -> seedBase + uint64 i * 1013UL |]

        let rows =
            Philosophy.all
            |> List.map (fun phil ->
                let tactics =
                    TacticsConfig.ofInstructions (string (Philosophy.formation phil)) (Philosophy.instructions phil)

                let metrics =
                    seeds
                    |> Array.Parallel.map (fun seed ->
                        let mirror = mirrorContext 70.0f (SimulatorRunner.corpusContext cfg seed)

                        let ctx =
                            { mirror with
                                HomeClub =
                                    { mirror.HomeClub with
                                        BaseTactics = tactics }
                                AwayClub =
                                    { mirror.AwayClub with
                                        BaseTactics = tactics } }

                        observeContext ctx seed)
                    |> aggregate

                phil, metrics)
            |> Map.ofList

        printfn "== PhilosophyAudit (mirror flat=70, %d matches per philosophy, seedBase=%d) ==" n seedBase

        printfn
            "  %-11s  PPDA  Hold(s)  Pass/P  LBP   TransV  CP-Lat  Gap(m)  Compact  RestDef  Shots  Goals"
            "Philosophy"

        for phil in Philosophy.all do
            let m = rows[phil]

            printfn
                "  %-11s  %4.1f   %5.2f    %4.2f  %4.1f   %5.2f   %5.2f   %5.1f    %5.1f    %5.2f   %4.1f   %4.2f"
                (sprintf "%A" phil)
                m.Ppda
                m.AvgHoldSec
                m.PassesPerPossession
                m.LineBreakingPassesPerMatch
                m.TransitionVelocityMs
                m.CounterPressLatencySec
                m.InterLineSpacingM
                m.BlockCompactnessM
                m.RestDefenseBalance
                m.ShotsPerMatch
                m.GoalsPerMatch

        let pressing = rows[Philosophy.Pressing]
        let fortress = rows[Philosophy.Fortress]
        let possession = rows[Philosophy.Possession]
        let direct = rows[Philosophy.Direct]
        let counter = rows[Philosophy.Counter]
        printfn ""
        printfn "Tactical signature checks:"

        printfn
            "  Pressing PPDA (%.1f) < Fortress PPDA (%.1f): %s"
            pressing.Ppda
            fortress.Ppda
            (if pressing.Ppda < fortress.Ppda then "OK" else "FAIL")

        printfn
            "  Possession Pass/P (%.2f) > Direct Pass/P (%.2f): %s"
            possession.PassesPerPossession
            direct.PassesPerPossession
            (if possession.PassesPerPossession > direct.PassesPerPossession then
                 "OK"
             else
                 "FAIL")

        printfn
            "  Counter/Direct TransV (%.2f / %.2f) vs Possession (%.2f): %s"
            counter.TransitionVelocityMs
            direct.TransitionVelocityMs
            possession.TransitionVelocityMs
            (if max counter.TransitionVelocityMs direct.TransitionVelocityMs > possession.TransitionVelocityMs then
                 "OK"
             else
                 "WARN")

        printfn
            "  Fortress Compactness (%.1f m) <= Pressing (%.1f m): %s"
            fortress.BlockCompactnessM
            pressing.BlockCompactnessM
            (if fortress.BlockCompactnessM <= pressing.BlockCompactnessM then
                 "OK"
             else
                 "WARN")
