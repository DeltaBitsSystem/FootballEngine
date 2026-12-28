namespace FootballEngine.Core.Match

/// What a player believes about where everyone is. PlayerPerception refreshes it with what each man sees; a decision
/// is then taken in the world he believes in, so every judgement (a lane, a race, a shot) is as good as his sight of
/// it, and none of them has to know that sight is limited.
module PlayerMentalMap =

    let mapOf (world: World) (side: ClubSide) : MentalMap =
        if side = ClubSide.Home then
            world.Cognition.HomeMap
        else
            world.Cognition.AwayMap

    /// How well a player reads the pitch, 0 to 1.
    let readingSkill (cfg: PerceptionConfig) (profile: PlayerProfile) : float =
        MatchMath.clamp01 (
            ((float profile.Vision + float profile.Anticipation) * 0.5 - cfg.SkillFloor)
            / cfg.SkillSpan
        )

    /// Ticks between two looks round.
    let scanPeriod (cfg: PerceptionConfig) (skill: float) (cognitive: float) (pressureLoad: float) : int =
        let elite, poor = float cfg.ScanPeriodElite, float cfg.ScanPeriodPoor

        int (
            (poor + (elite - poor) * skill)
            * (1.0
               + cfg.ScanPressureDelay * pressureLoad
               + cfg.ScanFatigueDelay * (1.0 - cognitive))
        )

    /// Stores one row's bodies from `frame`, which start at `first`: those the viewer sees now replace what he
    /// remembered, the others stay as they were.
    let private look
        (cfg: PerceptionConfig)
        (map: MentalMap)
        (row: int)
        (first: int)
        (frame: TeamFrame)
        (self: int)
        (x: float32)
        (y: float32)
        (faceX: float32)
        (faceY: float32)
        (coneCos: float32)
        (scans: bool)
        (errorShare: float32)
        (viewerKey: uint64)
        (tick: int)
        =
        let felt = float32 cfg.FeltRadius
        let feltSquared = felt * felt
        let slots = MatchWorld.activeSlots frame
        let posX, posY = frame.PosX, frame.PosY
        let velX, velY = frame.VelX, frame.VelY

        for i = 0 to slots.Length - 1 do
            let other = slots.[i]

            if other <> self then
                let dx = posX.[other] - x
                let dy = posY.[other] - y
                let squared = dx * dx + dy * dy
                let ahead = faceX * dx + faceY * dy

                // ahead >= cos * distance without the root: squaring is only safe once the signs are known.
                let inCone =
                    if coneCos >= 0.0f then
                        ahead >= 0.0f && ahead * ahead >= coneCos * coneCos * squared
                    else
                        ahead >= 0.0f || ahead * ahead <= coneCos * coneCos * squared

                if scans || inCone || squared <= feltSquared then
                    let index = row + first + other
                    let key = Agency.mix viewerKey (uint64 (first + other))
                    let error = errorShare * sqrt squared
                    map.X.[index] <- posX.[other] + error * float32 (Agency.signed key 1UL)
                    map.Y.[index] <- posY.[other] + error * float32 (Agency.signed key 2UL)
                    map.Vx.[index] <- velX.[other]
                    map.Vy.[index] <- velY.[other]
                    map.SeenAt.[index] <- tick

    /// Brings one player's memory up to date with what he sees this tick.
    let refresh
        (cfg: PerceptionConfig)
        (map: MentalMap)
        (own: TeamFrame)
        (opponents: TeamFrame)
        (profile: PlayerProfile)
        (slot: int)
        (coneCos: float)
        (cognitive: float)
        (pressureLoad: float)
        (tick: int<subtick>)
        : unit =
        map.Ensure(own.SlotCount, opponents.SlotCount)
        let tick = int tick
        let skill = readingSkill cfg profile
        let last = map.LastScan.[slot]
        let scans = last < 0 || tick - last >= scanPeriod cfg skill cognitive pressureLoad

        if scans then
            map.LastScan.[slot] <- tick

        let row = slot * map.Stride
        let facing = float own.BodyFacing.[slot]
        let faceX, faceY = float32 (cos facing), float32 (sin facing)
        let x, y = own.PosX.[slot], own.PosY.[slot]
        let cone = float32 coneCos
        let errorShare = float32 (cfg.ErrorShare * (1.0 - skill * cognitive))

        let viewerKey =
            Agency.mix (uint64 (uint32 (Agency.ownerKey profile.Id))) (uint64 (tick / int cfg.ErrorHold))

        look cfg map row 0 own slot x y faceX faceY cone scans errorShare viewerKey tick
        look cfg map row map.OwnCount opponents -1 x y faceX faceY cone scans errorShare viewerKey tick

    /// Where the viewer believes a body is now: where he last saw it, carried on along its run for as long as he
    /// trusts the memory. `first` is 0 for a team-mate and OwnCount for an opponent. Before his first look there is
    /// nothing to remember, and the body stands where it is.
    let believedAt
        (cfg: PerceptionConfig)
        (map: MentalMap)
        (viewer: int)
        (first: int)
        (frame: TeamFrame)
        (other: int)
        (tick: int<subtick>)
        : struct (float32 * float32) =
        let index = viewer * map.Stride + first + other

        if index >= map.SeenAt.Length || map.SeenAt.[index] < 0 then
            struct (frame.PosX.[other], frame.PosY.[other])
        else
            let age =
                float32 (int tick - map.SeenAt.[index])
                / float32 SimulationClock.defaultClock.SubTicksPerSecond

            let run = min age (float32 cfg.MemoryRun)
            struct (map.X.[index] + map.Vx.[index] * run, map.Y.[index] + map.Vy.[index] * run)

    let private believe
        (cfg: PerceptionConfig)
        (map: MentalMap)
        (viewer: int)
        (first: int)
        (self: int)
        (tick: int<subtick>)
        (real: TeamFrame)
        (believed: TeamFrame)
        =
        let slots = MatchWorld.activeSlots real

        let memory =
            int (float cfg.MemoryRun * float SimulationClock.defaultClock.SubTicksPerSecond)

        for i = 0 to slots.Length - 1 do
            let other = slots.[i]
            let index = viewer * map.Stride + first + other

            if other = self || index >= map.SeenAt.Length || map.SeenAt.[index] < 0 then
                believed.PosX.[other] <- real.PosX.[other]
                believed.PosY.[other] <- real.PosY.[other]
                believed.VelX.[other] <- real.VelX.[other]
                believed.VelY.[other] <- real.VelY.[other]
            else
                let struct (x, y) = believedAt cfg map viewer first real other tick
                // A run he has stopped trusting is over: he does not expect the body to move on.
                let running = int tick - map.SeenAt.[index] <= memory
                believed.PosX.[other] <- x
                believed.PosY.[other] <- y
                believed.VelX.[other] <- if running then map.Vx.[index] else 0.0f
                believed.VelY.[other] <- if running then map.Vy.[index] else 0.0f

    /// The world as the player in `viewer` believes it to be: himself, the ball and every plan as they are, the other
    /// bodies where he remembers them. One world is reused per match, so it is good until the next call.
    let believedWorld (ctx: MatchContext) (world: World) (side: ClubSide) (viewer: int) (tick: int<subtick>) : World =
        let cognition = world.Cognition
        let home, away = world.Home.Frame, world.Away.Frame

        let ownBodies (frame: TeamFrame) =
            { frame with
                PosX = Array.copy frame.PosX
                PosY = Array.copy frame.PosY
                VelX = Array.copy frame.VelX
                VelY = Array.copy frame.VelY }

        let shared =
            match cognition.BelievedFrom with
            | ValueSome(struct (h, a)) -> obj.ReferenceEquals(h, home) && obj.ReferenceEquals(a, away)
            | ValueNone -> false

        let believed =
            match cognition.Believed with
            | ValueSome believed when shared -> believed
            | _ ->
                let fresh =
                    { world with
                        Home =
                            { world.Home with
                                Frame = ownBodies home }
                        Away =
                            { world.Away with
                                Frame = ownBodies away } }

                cognition.Believed <- ValueSome fresh
                cognition.BelievedFrom <- ValueSome(struct (home, away))
                fresh

        believed.State <- world.State
        CognitionView.shareTeam world.Home believed.Home
        CognitionView.shareTeam world.Away believed.Away

        let map = mapOf world side

        let own, opponents =
            MatchWorld.team world side, MatchWorld.team world (MatchWorld.oppOf side)

        let cfg = ctx.Config.Perception
        believe cfg map viewer 0 viewer tick own.Frame (MatchWorld.team believed side).Frame

        believe
            cfg
            map
            viewer
            map.OwnCount
            -1
            tick
            opponents.Frame
            (MatchWorld.team believed (MatchWorld.oppOf side)).Frame

        believed
