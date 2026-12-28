namespace FootballEngine.World.Phases

open FootballEngine

open FootballEngine.Core.Match
open FootballEngine.Domain
open FsToolkit.ErrorHandling

/// Builds a MatchContext from the persisted game state. The only place the
/// World layer talks to the match engine.
module MatchContextBuilder =

    // Tactics-board slots are drawn with the team attacking up the screen: board X runs across the
    // pitch (0 = left touchline) and board Y runs down it (0 = rival goal, 1 = own goal). The engine's
    // team frame attacks +X with left at -Y, so board Y becomes pitch length and board X becomes width.
    // Base positions are the neutral shape with the ball on the centre spot, which the formation then
    // pulls toward the ball; the board's goalkeeper (Y 0.90) and striker (Y 0.15) rows land on that
    // block's own-box and just-past-halfway depths instead of spanning both goal lines.
    let private boardGoalkeeperRow = 0.90
    let private boardStrikerRow = 0.15
    let private neutralGoalkeeperDepth = -41.5<meter>
    let private neutralStrikerDepth = 6.0<meter>

    let private depthOf (boardY: float) : float<meter> =
        let t = (boardGoalkeeperRow - boardY) / (boardGoalkeeperRow - boardStrikerRow)
        neutralGoalkeeperDepth + t * (neutralStrikerDepth - neutralGoalkeeperDepth)

    let private widthOf (boardX: float) : float<meter> = (boardX - 0.5) * Pitch.Width

    let private readinessOf (t: TrainingConfig) (p: Player) : float32 =
        let w = float32 t.ReadinessConditionWeight

        let mixed =
            w * (float32 p.Fitness.Condition / 100.0f)
            + (1.0f - w) * (float32 p.Fitness.MatchFitness / 100.0f)

        float32 t.ReadinessFloor + (1.0f - float32 t.ReadinessFloor) * mixed

    let private moraleFactorOf (t: TrainingConfig) (p: Player) : float32 =
        float32 (1.0 + t.MoraleEffect * float (p.Mood.Morale - t.NeutralMorale) / 100.0)

    let private roleOfPosition (position: Position) : SlotRole =
        match position with
        | Position.GK -> SlotRole.Goalkeeper
        | Position.DC -> SlotRole.Defender
        | Position.DL
        | Position.DR
        | Position.WBL
        | Position.WBR -> SlotRole.FullBack
        | Position.DM -> SlotRole.DefensiveMid
        | Position.MC -> SlotRole.CenterMid
        | Position.AMC -> SlotRole.AttackingMid
        | Position.ML
        | Position.MR
        | Position.AML
        | Position.AMR -> SlotRole.Winger
        | Position.ST -> SlotRole.Striker

    // A club's players are the ones under contract to it. A national squad has no contracts: its players are the call-up
    // list of the window in progress, whatever club they are contracted to.
    let private eligibleForMatch (club: Club) (player: Player) : bool =
        let squadMember =
            match club.Kind with
            | ClubKind.NationalTeam _ -> List.contains player.Id club.Squad
            | ClubKind.Professional -> Player.clubOf player = Some club.Id

        squadMember && player.Status = Available

    let private lineupOf
        (gs: GameState)
        (clubId: ClubId)
        (training: TrainingConfig)
        : (FootballEngine.Core.Match.Lineup * MatchLineupBoundary) option =
        match GameState.getLineup clubId gs, gs.Clubs |> Map.tryFind clubId with
        | lineup, Some club ->
            match lineup with
            | None -> None
            | Some domainLineup ->
                let slots = domainLineup.Slots |> List.sortBy _.Index

                let starterData =
                    slots
                    |> List.choose (fun slot ->
                        slot.PlayerId
                        |> Option.bind (fun playerId ->
                            gs.Players |> Map.tryFind playerId |> Option.map (fun player -> slot, player)))

                let starterIds = starterData |> List.map (snd >> _.Id)

                let validStarters =
                    starterData.Length = 11
                    && starterIds |> List.distinct |> List.length = starterIds.Length
                    && starterData |> List.forall (snd >> eligibleForMatch club)

                if not validStarters then
                    None
                else
                    let starterSet = starterIds |> Set.ofList

                    let benchPlayers =
                        club.Squad
                        |> List.distinct
                        |> List.choose (fun playerId -> gs.Players |> Map.tryFind playerId)
                        |> List.filter (fun player ->
                            not (Set.contains player.Id starterSet) && eligibleForMatch club player)

                    // Profiles are large structs: each is written once into the slot array, starters then bench,
                    // instead of being copied through lists and an append.
                    let profiles =
                        Array.append
                            (starterData
                             |> Array.ofList
                             |> Array.map (fun (slot, player) -> Some slot.Role, player))
                            (benchPlayers |> Array.ofList |> Array.map (fun player -> None, player))
                        |> Array.map (fun (role, player) ->
                            let profile =
                                match role with
                                | Some role ->
                                    { Projection.toProfile player with
                                        Id = player.Id
                                        Role = roleOfPosition role }
                                | None -> Projection.toProfile player

                            profile
                            |> Projection.withReadiness (readinessOf training player)
                            |> Projection.withMorale (moraleFactorOf training player))

                    let starterPositions =
                        starterData
                        |> List.map (fun (slot, _) ->
                            { X = depthOf slot.Y
                              Y = widthOf slot.X
                              Z = 0.0<meter>
                              Vx = 0.0<meterPerSecond>
                              Vy = 0.0<meterPerSecond>
                              Vz = 0.0<meterPerSecond> })
                        |> Array.ofList

                    let benchPositions =
                        Array.create
                            benchPlayers.Length
                            { X = 0.0<meter>
                              Y = 0.0<meter>
                              Z = 0.0<meter>
                              Vx = 0.0<meterPerSecond>
                              Vy = 0.0<meterPerSecond>
                              Vz = 0.0<meterPerSecond> }

                    let lineup =
                        { Profiles = profiles
                          BasePositions = Array.append starterPositions benchPositions
                          SlotCount = profiles.Length
                          StarterCount = starterData.Length }

                    let roster =
                        club.Squad
                        |> List.distinct
                        |> List.choose (fun playerId -> gs.Players |> Map.tryFind playerId)

                    let roles =
                        roster
                        |> List.map (fun player -> player.Id, roleOfPosition player.Position)
                        |> Map.ofList

                    let eligibility =
                        roster
                        |> List.map (fun player -> player.Id, eligibleForMatch club player)
                        |> Map.ofList

                    let participantOf (profile: PlayerProfile) (condition: float32) =
                        { Id = profile.Id
                          Role = profile.Role
                          Eligible = true
                          InitialCondition = condition }

                    let starters =
                        starterData
                        |> List.mapi (fun index (_, player) ->
                            participantOf profiles.[index] (float32 player.Fitness.Condition / 100.0f))
                        |> Array.ofList

                    let substitutes =
                        benchPlayers
                        |> List.mapi (fun index player ->
                            participantOf
                                profiles.[starterData.Length + index]
                                (float32 player.Fitness.Condition / 100.0f))
                        |> Array.ofList

                    Some(
                        lineup,
                        { Starters = starters
                          Substitutes = substitutes
                          Eligibility = eligibility
                          Roles = roles }
                    )
        | _ -> None

    /// Slider units (ints 0..4) mean nothing to the engine; TacticsConfig.ofInstructions owns the conversion so the
    /// pre-match plan and a dial moved during the match land on the same values.
    /// A manager keeps his orders about players of other clubs for the next time he meets them; only those about the men
    /// this rival brings to the match go into it.
    let private tacticsOf (rivals: PlayerProfile[]) (lu: Lineup) : TacticsConfig =
        let plan = TacticalPlan.fromLineup lu

        TacticsConfig.ofInstructions
            (string plan.Formation)
            { plan.Instructions with
                Opposition =
                    plan.Instructions.Opposition
                    |> List.filter (fun instruction ->
                        rivals |> Array.exists (fun profile -> profile.Id = instruction.Rival)) }

    /// The signature is what the scouting memory keys its trust on: the same
    /// identity check CounterPlan.ofMemory runs, so both sides agree on what
    /// counts as "the rival changed".
    let private signatureOf (lu: Lineup) : string * TacticalInstructions =
        lu |> TacticalPlan.fromLineup |> TacticalPlan.signature

    /// The counter-planning injection seam: the club counters only rivals it
    /// has seen before, and a rival it has never met gets the club's own plan.
    /// `sharpness` is how well the coach turns what the club learned into a plan (adaptability x reading).
    let adjustTacticsBy
        (sharpness: float)
        (counterConfig: CounterConfig)
        (mem: Map<ClubId, OpponentMemory>)
        (opponent: ClubId)
        (opponentSignature: string * TacticalInstructions)
        (baseTactics: TacticsConfig)
        : TacticsConfig =
        match mem |> Map.tryFind opponent with
        | None -> baseTactics
        | Some memory ->
            CounterPlan.ofMemory counterConfig opponentSignature memory
            |> CounterPlan.scale sharpness
            |> CounterPlan.apply baseTactics

    /// A coach with full adaptability and reading counters at the configured strength.
    let adjustTactics = adjustTacticsBy 1.0

    let private managerOf (gs: GameState) (clubId: ClubId) (coach: Staff) : ManagerProfile =
        { Autonomous = GameState.managedClub gs <> Some clubId
          Reading = float32 (ManagerMind.reading coach)
          Boldness = float32 coach.Mind.Boldness / 20.0f
          Temperament = float32 coach.Mind.Temperament / 20.0f
          Adaptability = float32 coach.Mental.Adaptability / 20.0f }

    let private clubRef
        (counter: CounterConfig)
        (gs: GameState)
        (clubId: ClubId)
        (coach: Staff)
        (rivalId: ClubId)
        (rivals: PlayerProfile[])
        (rivalSignature: string * TacticalInstructions)
        (lu: Lineup)
        : ClubRef option =
        gs.Clubs
        |> Map.tryFind clubId
        |> Option.map (fun club ->
            let manager = managerOf gs clubId coach

            { Id = uint64 (int clubId)
              Name = club.Name
              // The counter leans on what the club already believes about this
              // specific rival; no memory means the club's own tactics stand.
              BaseTactics =
                adjustTacticsBy
                    (float manager.Adaptability * float manager.Reading)
                    counter
                    club.ScoutingMemory
                    rivalId
                    rivalSignature
                    (tacticsOf rivals lu)
              Chemistry = club.CoordinationMemory.PressingCoordination
              AttackPrior = club.CoordinationMemory.AttackLearning
              // Unfamiliar shapes execute the plan sloppily; drilled shapes snap.
              // New shapes start at 0.5, never zero — eleven professionals still know football.
              Familiarity =
                club.CoordinationMemory.TacticalFamiliarity
                |> Map.tryFind (string lu.Formation)
                |> Option.defaultValue 0.5
                |> float32
              HomeAdvantage =
                { CrowdSupport = 1.0f
                  Familiarity = 1.0f }
              Manager = manager })

    // A single-leg tie must produce a winner on the day, so it goes to extra time and penalties. Both legs of a two-legged
    // tie play regular time: whether the second leg needs extra time depends on a first-leg aggregate that is not known yet,
    // and CompetitionProgress decides a level tie from the aggregate, away goals or the shootout.
    let private tieResolutionOf (gs: GameState) (fixture: MatchFixture) : MatchTieResolution =
        if not (MatchFixture.isKnockout fixture) then
            MatchTieResolution.AllowDraw
        else
            let twoLegged =
                gs.Competitions
                |> Map.tryFind fixture.CompetitionId
                |> Option.exists (fun comp ->
                    comp.KnockoutTies.Values
                    |> Seq.exists (fun tie ->
                        (tie.Leg1FixtureId = Some fixture.Id || tie.Leg2FixtureId = Some fixture.Id)
                        && tie.Leg2FixtureId.IsSome))

            if twoLegged then
                MatchTieResolution.AllowDraw
            else
                MatchTieResolution.ExtraTimeThenPenalties

    /// Fixture identity splits one execution's stream without depending on worker order.
    let seedOf (executionSeed: uint64) (fixtureId: MatchId) : uint64 =
        MatchSeed.ofMatch (uint64 (int fixtureId)) 0UL executionSeed

    /// The pitch and weather a career fixture is played in: drawn from its match seed and calendar month.
    let environmentOf (gs: GameState) (fixture: MatchFixture) : MatchEnvironment =
        MatchEnvironment.draw (seedOf gs.ExecutionSeed fixture.Id) fixture.ScheduledDate.Month

    /// The context of a fixture played in `environment`; `build` is the career's, with the environment drawn.
    let buildIn
        (environment: MatchEnvironment)
        (gs: GameState)
        (fixture: MatchFixture)
        (config: BalanceConfig)
        : MatchContext option =
        option {
            let! hc = GameState.headCoach fixture.HomeClubId gs
            let! ac = GameState.headCoach fixture.AwayClubId gs
            let! hlu = GameState.getLineup fixture.HomeClubId gs
            let! alu = GameState.getLineup fixture.AwayClubId gs
            let! hl, hp = lineupOf gs fixture.HomeClubId config.Training
            let! al, ap = lineupOf gs fixture.AwayClubId config.Training

            let! homeClub =
                clubRef config.Counter gs fixture.HomeClubId hc fixture.AwayClubId al.Profiles (signatureOf alu) hlu

            let! awayClub =
                clubRef config.Counter gs fixture.AwayClubId ac fixture.HomeClubId hl.Profiles (signatureOf hlu) alu

            let substitutionRules =
                { MaxSubstitutions = config.Manager.MaxSubs
                  WindowStarts =
                    [| config.Manager.FirstSubWindowMin
                       config.Manager.SecondSubWindowMin
                       config.Manager.ThirdSubWindowMin |]
                  AllowExtraTime = true }

            return
                { HomeClub = homeClub
                  AwayClub = awayClub
                  HomeLineup = hl
                  AwayLineup = al
                  HomeParticipants = hp
                  AwayParticipants = ap
                  SubstitutionRules = substitutionRules
                  Config =
                    { config with
                        Ball = MatchEnvironment.ballConfig environment config.Ball }
                  Environment = environment
                  TieResolution = tieResolutionOf gs fixture }
        }

    let build (gs: GameState) (fixture: MatchFixture) (config: BalanceConfig) : MatchContext option =
        buildIn (environmentOf gs fixture) gs fixture config

    /// The plans both sides take onto the pitch, read from the same lineups the context is built from.
    let fieldedPlans (gs: GameState) (fixture: MatchFixture) : FieldedPlans option =
        option {
            let! home = GameState.getLineup fixture.HomeClubId gs
            let! away = GameState.getLineup fixture.AwayClubId gs

            return
                { Home = TacticalPlan.fromLineup home
                  Away = TacticalPlan.fromLineup away }
        }

    /// Injured player ids from the engine event stream.
    let injuredOf (events: MatchEvent list) : Set<PlayerId> =
        events
        |> List.choose (fun ev ->
            match ev.Data with
            | EventData.Injury(player, _) -> Some player
            | _ -> None)
        |> Set.ofList
