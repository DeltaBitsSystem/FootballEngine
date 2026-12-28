namespace FootballEngine.Core.Tests.Contracts

open FootballEngine

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Domain

/// Spec for the tactics overhaul: engine-scale counter-planning, the three
/// live-decision tradeoff knobs, role suitability/Quick Pick, tactical
/// familiarity validation and press-trigger-zone analysis. Every expectation
/// is hand-computed from the documented semantics, never copied from output.
module TacticsTests =

    let private engineTactics
        (line: float32)
        (press: float32)
        (width: float32)
        (tempo: float32)
        (directness: float32)
        : TacticsConfig =
        // Intensities run 0..1 with the line in meters, matching
        // MatchContextBuilder.tacticsOf output for mid sliders.
        { Formation = "4-3-3"
          DefensiveLine = line
          PressIntensity = press
          Width = width
          Tempo = tempo
          Directness = directness
          Mentality = 0.5f
          PressTriggerZone = 0.5f
          Marking = FootballEngine.Domain.TacticalInstructions.defaultInstructions.Marking
          Movement = FootballEngine.Domain.TacticalInstructions.defaultInstructions.Movement
          SetPieceAttack = FootballEngine.Domain.TacticalInstructions.defaultInstructions.SetPieceAttack
          SetPieceDefence = FootballEngine.Domain.TacticalInstructions.defaultInstructions.SetPieceDefence
          Opposition = FootballEngine.Domain.TacticalInstructions.defaultInstructions.Opposition }

    let private basePhysical =
        { Acceleration = 10
          Pace = 10
          Agility = 10
          Balance = 10
          JumpingReach = 10
          Stamina = 10
          Strength = 10 }

    let private baseTechnical =
        { Finishing = 10
          LongShots = 10
          Dribbling = 10
          BallControl = 10
          Passing = 10
          Crossing = 10
          Tackling = 10
          Marking = 10
          Heading = 10
          FreeKick = 10
          Penalty = 10 }

    let private baseMental =
        { Aggression = 10
          Composure = 10
          Vision = 10
          Positioning = 10
          Bravery = 10
          WorkRate = 10
          Concentration = 10
          Leadership = 10 }

    let private baseKeeping =
        { Reflexes = 4
          Handling = 4
          Kicking = 4
          OneOnOne = 4
          AerialReach = 4 }

    let private allPhysical v =
        { Acceleration = v
          Pace = v
          Agility = v
          Balance = v
          JumpingReach = v
          Stamina = v
          Strength = v }

    let private allTechnical v =
        { Finishing = v
          LongShots = v
          Dribbling = v
          BallControl = v
          Passing = v
          Crossing = v
          Tackling = v
          Marking = v
          Heading = v
          FreeKick = v
          Penalty = v }

    let private allMental v =
        { Aggression = v
          Composure = v
          Vision = v
          Positioning = v
          Bravery = v
          WorkRate = v
          Concentration = v
          Leadership = v }

    let private allKeeping v =
        { Reflexes = v
          Handling = v
          Kicking = v
          OneOnOne = v
          AerialReach = v }

    let private makePlayer
        (id: int)
        (pos: Position)
        (phys: PhysicalStats)
        (tech: TechnicalStats)
        (ment: MentalStats)
        (gk: GoalkeeperStats)
        : Player =
        { Id = (PlayerId id)
          History = []
          Kin = None
          Name = sprintf "Player %d" id
          Birthday = System.DateTime(1998, 1, 1)
          Nationality = "ARG"
          Position = pos
          PreferredFoot = Right
          Height = 180
          Weight = 75
          Look = FootballEngine.Domain.PlayerLook.derive LookProfile.neutral (PlayerId id)
          Physical = phys
          Technical = tech
          Mental = ment
          Goalkeeping = gk
          Fitness =
            { Condition = 100
              Fatigue = 0
              MatchFitness = 100
              RecentLoad = 0
              Rhythm = 50 }
          Mood =
            { Morale = 70
              Unrest = None
              BenchWeeks = 0
              UnrestWeeks = 0
              TransferListed = false
              ClubListed = false
              RecentEvents = [] }
          Status = Available
          CurrentSkill = 120
          PotentialSkill = 150
          Reputation = 50
          Affiliation = FreeAgent
          TrainingPlan = Perform
          ExperienceModifiers = ExperienceModifiers.defaultModifiers
          SeasonStartSkill = 0 }

    // A genuine finisher: elite finishing/pace, no defensive craft.
    let private striker =
        makePlayer
            9
            ST
            { basePhysical with
                Pace = 17
                Strength = 14 }
            { baseTechnical with
                Finishing = 18
                Heading = 14
                BallControl = 15
                LongShots = 15
                Marking = 6
                Tackling = 6 }
            { baseMental with
                Composure = 14
                Positioning = 14 }
            baseKeeping

    // A genuine keeper: elite shot-stopping, outfield attributes at base.
    let private keeper =
        makePlayer
            1
            GK
            basePhysical
            baseTechnical
            { baseMental with
                Positioning = 12
                Composure = 12 }
            { Reflexes = 18
              Handling = 18
              Kicking = 16
              OneOnOne = 18
              AerialReach = 18 }

    let private stopper =
        makePlayer
            4
            DC
            { basePhysical with
                Strength = 15
                Pace = 12 }
            { baseTechnical with
                Marking = 16
                Tackling = 16
                Heading = 14
                Finishing = 8 }
            { baseMental with Positioning = 14 }
            baseKeeping

    let private slot (idx: int) (role: Position) : LineupSlot =
        { Index = idx
          Role = role
          X = 0.5
          Y = 0.5
          PlayerId = None }

    let tacticalPlanTests =
        testList
            "FootballEngine.Core.Contracts.TacticalPlan"
            [ test "a lineup resolves one plan for simple and advanced consumers" {
                  let lineup =
                      { Formation = F433
                        Philosophy = Philosophy.Pressing
                        Instructions = Philosophy.instructions Philosophy.Pressing
                        Slots = [] }

                  let plan = TacticalPlan.fromLineup lineup

                  let changed =
                      TacticalPlan.withInstructions { plan.Instructions with Tempo = 4 } plan

                  Expect.equal
                      (TacticalPlan.signature plan)
                      ("F433", plan.Instructions)
                      "signature is from the shared plan"

                  Expect.equal changed.Formation plan.Formation "editing instructions preserves identity"
                  Expect.equal changed.Philosophy plan.Philosophy "editing instructions keeps the philosophy"
                  Expect.equal changed.Instructions.Tempo 4 "advanced edit updates the same plan"
              }

              test "every philosophy sets every dial inside its range and no two philosophies are the same plan" {
                  for philosophy in Philosophy.all do
                      let instructions = Philosophy.instructions philosophy

                      for instruction in TacticalInstructions.all do
                          let value = TacticalInstructions.get instruction instructions

                          Expect.isTrue
                              (value >= 0 && value <= TacticalInstructions.MaxLevel)
                              $"{philosophy} {instruction} = {value}"

                  let plans =
                      Philosophy.all
                      |> List.map (fun p -> Philosophy.formation p, Philosophy.instructions p)

                  Expect.equal (List.distinct plans).Length Philosophy.all.Length "each philosophy is its own plan"
              }

              test "set clamps a dial to its range and touches only that dial" {
                  let start = TacticalInstructions.defaultInstructions
                  let high = TacticalInstructions.set Instruction.Tempo 9 start
                  let low = TacticalInstructions.set Instruction.Tempo -3 start

                  Expect.equal high.Tempo TacticalInstructions.MaxLevel "above the range clamps to the top"
                  Expect.equal low.Tempo 0 "below the range clamps to zero"
                  Expect.equal { high with Tempo = start.Tempo } start "no other dial moved"
              }

              test "shift moves each dial by its delta and clamps at the ends" {
                  let start =
                      { TacticalInstructions.defaultInstructions with
                          Mentality = 4
                          DefensiveLine = 0
                          Width = 2 }

                  let shifted =
                      TacticalInstructions.shift
                          { TacticalInstructions.noShift with
                              Mentality = 2
                              DefensiveLine = -1
                              Width = 1 }
                          start

                  Expect.equal shifted.Mentality TacticalInstructions.MaxLevel "clamped at the top"
                  Expect.equal shifted.DefensiveLine 0 "clamped at zero"
                  Expect.equal shifted.Width 3 "moved by its delta"

                  Expect.equal
                      (TacticalInstructions.shift TacticalInstructions.noShift start)
                      start
                      "no shift is identity"
              }

              test "a playbook sets exactly its dials and keeps marking and movement" {
                  let start =
                      { Philosophy.instructions Philosophy.Fluid with
                          Marking = Marking.ManToMan }

                  for playbook in TacticalPlaybook.all do
                      let applied = TacticalPlaybook.apply playbook start
                      let values = TacticalPlaybook.values playbook

                      for instruction, value in values do
                          Expect.equal
                              (TacticalInstructions.get instruction applied)
                              value
                              $"{playbook} sets {instruction}"

                      for instruction in TacticalInstructions.all do
                          if not (values |> List.exists (fun (i, _) -> i = instruction)) then
                              Expect.equal
                                  (TacticalInstructions.get instruction applied)
                                  (TacticalInstructions.get instruction start)
                                  $"{playbook} leaves {instruction}"

                      Expect.equal applied.Marking start.Marking $"{playbook} keeps marking"
                      Expect.equal applied.Movement start.Movement $"{playbook} keeps movement"
              }

              test "playbook recommendations require known evidence" {
                  let unknown =
                      { IsLeading = false
                        IsTrailing = false
                        OpponentHasFastAttack = None
                        OpponentUsesLowBlock = None
                        TeamAverageStamina = None }

                  let known =
                      { unknown with
                          OpponentHasFastAttack = Some true }

                  for playbook in TacticalPlaybook.all do
                      Expect.isFalse
                          (TacticalPlaybook.recommended playbook unknown)
                          $"{playbook} is not recommended without evidence"

                  Expect.isTrue
                      (TacticalPlaybook.recommended TacticalPlaybook.ContainFastAttack known)
                      "known scouting can recommend containing a fast attack"

                  Expect.isTrue
                      (TacticalPlaybook.recommended TacticalPlaybook.ProtectLead { unknown with IsLeading = true })
                      "a known lead recommends protecting it"
              } ]

    let tacticsTests =
        testList
            "FootballEngine.Core.Contracts.Tactics"
            [ test "counter-plan deltas land in engine scales" {
                  let t =
                      CounterPlan.apply
                          (engineTactics 40.0f 0.5f 0.5f 0.5f 0.5f)
                          { Active = true
                            SideBias = 0.0
                            PressBoost = 0.4
                            LineDrop = 5.0
                            WidthTighten = 0.2
                            TempoShift = 0.2
                            DirectnessShift = 0.4 }

                  // boosts convert from slider units (/4); the line drop is already meters
                  Expect.floatClose Accuracy.medium (float t.PressIntensity) 0.6 "press boosted by boost/4"
                  Expect.floatClose Accuracy.medium (float t.DefensiveLine) 35.0 "line dropped in meters"
                  Expect.floatClose Accuracy.medium (float t.Width) 0.45 "width tightened by tighten/4"
                  Expect.floatClose Accuracy.medium (float t.Tempo) 0.45 "tempo lowered by shift/4"
                  Expect.floatClose Accuracy.medium (float t.Directness) 0.6 "directness raised by shift/4"
                  Expect.equal t.Formation "4-3-3" "formation unchanged"
                  Expect.equal t.Mentality 0.5f "counter never touches mentality"
                  Expect.equal t.PressTriggerZone 0.5f "counter never touches trigger zone"
              }

              test "counter-plan apply stays in engine range" {
                  let t =
                      CounterPlan.apply
                          (engineTactics 16.0f 0.9f 0.05f 0.05f 0.95f)
                          { Active = true
                            SideBias = 0.0
                            PressBoost = 1.0
                            LineDrop = 10.0
                            WidthTighten = 1.0
                            TempoShift = 1.0
                            DirectnessShift = 1.0 }

                  Expect.floatClose Accuracy.medium (float t.PressIntensity) 1.0 "press capped"
                  Expect.floatClose Accuracy.medium (float t.DefensiveLine) 15.0 "line floored at 15m"
                  Expect.floatClose Accuracy.medium (float t.Width) 0.0 "width floored"
                  Expect.floatClose Accuracy.medium (float t.Tempo) 0.0 "tempo floored"
                  Expect.floatClose Accuracy.medium (float t.Directness) 1.0 "directness capped"

                  for name, v in
                      [ "press", t.PressIntensity
                        "width", t.Width
                        "tempo", t.Tempo
                        "directness", t.Directness ] do
                      Expect.isTrue (v >= 0.0f && v <= 1.0f) (sprintf "%s stays in 0..1" name)

                  Expect.isTrue (t.DefensiveLine >= 15.0f) "line stays above the playable floor"
              }

              test "default tradeoffs carry the three live-decision knobs" {
                  let t = BalanceConfig.defaultTacticalTradeoffs
                  Expect.floatClose Accuracy.medium t.TempoCounterUrgencyShift 0.3 "counter urgency shift"
                  Expect.floatClose Accuracy.medium t.DirectnessLongBallUtility 0.05 "long-ball utility"
                  Expect.floatClose Accuracy.medium t.MentalityRiskThresholdShift 0.08 "risk threshold shift"
              }

              test "removed defensive-shape knobs are gone" {
                  let names = typeof<TacticalTradeoffConfig>.GetProperties() |> Array.map _.Name

                  for gone in
                      [ "DefensiveShapeManMarkingTightness"
                        "ManStaminaCost"
                        "ManFoulRisk"
                        "ZonalCompactness" ] do
                      Expect.isFalse
                          (names |> Array.exists (fun n -> n.Contains gone))
                          (sprintf "%s must not exist" gone)

                  for present in
                      [ "TempoCounterUrgencyShift"
                        "DirectnessLongBallUtility"
                        "MentalityRiskThresholdShift" ] do
                      Expect.isTrue (names |> Array.contains present) (sprintf "%s must exist" present)
              }

              test "striker rates higher at ST than at DC" {
                  let atStriker = TacticalSuitability.stars striker ST
                  let atCenterBack = TacticalSuitability.stars striker DC
                  Expect.isTrue (atStriker > atCenterBack) "finishing matters up front, not at the back"
                  Expect.isTrue (atStriker >= 0.0 && atStriker <= 5.0) "stars stay in 0..5"
              }

              test "keeper rates far higher in goal than outfield" {
                  let inGoal = TacticalSuitability.stars keeper GK
                  let atStriker = TacticalSuitability.stars keeper ST
                  let atCenterBack = TacticalSuitability.stars keeper DC
                  Expect.isTrue (inGoal > atStriker) "keeping attributes collapse outfield"
                  Expect.isTrue (inGoal > atCenterBack) "a keeper is no center back"
                  Expect.isTrue (inGoal >= 0.0 && inGoal <= 5.0) "stars stay in 0..5"
              }

              test "quick pick fills the GK slot with the keeper" {
                  let picks =
                      TacticalSuitability.quickPick [ slot 0 GK; slot 1 ST; slot 2 DC ] [ striker; keeper; stopper ]

                  Expect.equal picks.Count 3 "no slot empty when enough players"
                  Expect.equal picks.[0] keeper.Id "the keeper takes the gloves"
                  Expect.equal picks.[1] striker.Id "the finisher leads the line"
                  Expect.equal picks.[2] stopper.Id "the stopper covers the back"
              }

              test "quick pick is deterministic and degrades gracefully" {
                  let slots = [ slot 0 GK; slot 1 ST; slot 2 DC ]
                  let players = [ striker; keeper; stopper ]

                  Expect.equal
                      (TacticalSuitability.quickPick slots players)
                      (TacticalSuitability.quickPick slots players)
                      "same inputs give same map"

                  let short = TacticalSuitability.quickPick slots [ keeper ]
                  Expect.equal short.Count 1 "fewer players than slots fills what it can"
                  Expect.equal short.[0] keeper.Id "the lone keeper still takes the gloves"
              }

              test "familiarity keeps keepers in goal and outfielders out of it" {
                  Expect.equal (TacticalSuitability.familiarity GK GK) 1.0 "a keeper is at home in goal"
                  Expect.equal (TacticalSuitability.familiarity GK ST) 0.0 "a keeper is no striker"
                  Expect.equal (TacticalSuitability.familiarity DC GK) 0.0 "a center back is no keeper"
                  Expect.equal (TacticalSuitability.familiarity DC DC) 1.0 "his own position is whole"

                  Expect.isTrue
                      (TacticalSuitability.familiarity DC DM > TacticalSuitability.familiarity DC ST)
                      "a neighbouring role suits him better than one across the pitch"

                  Expect.isTrue
                      (TacticalSuitability.familiarity DR WBR > TacticalSuitability.familiarity DR MR)
                      "a full back steps up to wing back more easily than to the midfield line"
              }

              test "quick pick puts every man of a full squad in his own position" {
                  let slots = FormationData.getFormation F442

                  let natural =
                      slots
                      |> List.map (fun s ->
                          makePlayer
                              (10 + s.Index)
                              s.Role
                              (allPhysical 12)
                              (allTechnical 12)
                              (allMental 12)
                              baseKeeping)
                      |> List.map (fun p ->
                          if p.Position = GK then
                              { p with Goalkeeping = allKeeping 12 }
                          else
                              p)

                  // An elite keeper who is also strong, quick and composed: his outfield ratings alone would win slots.
                  let allRounder =
                      makePlayer 50 GK (allPhysical 17) (allTechnical 14) (allMental 17) (allKeeping 18)

                  let picks = TacticalSuitability.quickPick slots (natural @ [ allRounder ])
                  let byId = (allRounder :: natural) |> List.map (fun p -> p.Id, p) |> Map.ofList
                  Expect.equal picks.Count 11 "all eleven slots are filled"

                  for s in slots do
                      Expect.equal
                          byId.[picks.[s.Index]].Position
                          s.Role
                          (sprintf "slot %d plays a natural %A" s.Index s.Role)

                  let keeperSlot = slots |> List.find (fun s -> s.Role = GK)
                  Expect.equal picks.[keeperSlot.Index] allRounder.Id "the better keeper takes the gloves"
              }

              test "quick pick chooses the eleven as a whole, not slot by slot" {
                  let stopper =
                      makePlayer
                          60
                          DC
                          basePhysical
                          { baseTechnical with
                              Tackling = 18
                              Marking = 18 }
                          { baseMental with Positioning = 18 }
                          baseKeeping

                  let holder =
                      makePlayer 61 DM (allPhysical 9) (allTechnical 9) (allMental 9) baseKeeping

                  let picks =
                      TacticalSuitability.quickPick [ slot 0 DM; slot 1 DC ] [ stopper; holder ]

                  Expect.equal picks.[1] stopper.Id "the stopper stays at center back"
                  Expect.equal picks.[0] holder.Id "the holder sits in front of him"
              }

              test "an AI team sheet never sends its spare keeper outfield" {
                  let slots = FormationData.getFormation F442

                  // No natural wide midfielders, and two keepers rated above everyone else.
                  let squad =
                      [ for s in slots do
                            let role =
                                match s.Role with
                                | ML
                                | MR -> MC
                                | role -> role

                            { makePlayer (100 + s.Index) role basePhysical baseTechnical baseMental baseKeeping with
                                CurrentSkill = 100 }
                        { keeper with
                            Id = PlayerId 200
                            CurrentSkill = 160 } ]

                  let sheet = LineupOps.slotsBy (fun p -> float p.CurrentSkill) F442 squad
                  let byId = squad |> List.map (fun p -> p.Id, p) |> Map.ofList
                  Expect.isTrue (sheet |> List.forall _.PlayerId.IsSome) "the sheet is complete"

                  for s in sheet do
                      let p = byId.[s.PlayerId.Value]

                      Expect.equal
                          (p.Position = GK)
                          (s.Role = GK)
                          (sprintf "slot %d (%A) keeps keepers in goal only" s.Index s.Role)

                  let keeperSlot = sheet |> List.find (fun s -> s.Role = GK)
                  Expect.equal keeperSlot.PlayerId (Some(PlayerId 200)) "the better keeper starts"
              }

              test "familiarity memory starts empty and validates its gain" {
                  Expect.equal
                      CoordinationMemory.defaultMemory.TacticalFamiliarity
                      Map.empty
                      "new clubs start with no drilled shape"

                  Expect.isEmpty
                      (ConfigValidation.validateTeam BalanceConfig.defaultTeam)
                      "default team config validates clean"

                  Expect.isEmpty
                      (ConfigValidation.validateTactics BalanceConfig.defaultTacticalTradeoffs)
                      "default tactics validate clean"

                  Expect.isNonEmpty
                      (ConfigValidation.validateTeam
                          { BalanceConfig.defaultTeam with
                              TacticalFamiliarityGain = -0.1 })
                      "negative familiarity gain rejected"

                  Expect.isNonEmpty
                      (ConfigValidation.validateTeam
                          { BalanceConfig.defaultTeam with
                              TacticalFamiliarityGain = 1.5 })
                      "familiarity gain above one rejected"
              }

              test "press trigger zone analysis labels extremes and middle" {
                  let tradeoffs = BalanceConfig.defaultTacticalTradeoffs

                  let high =
                      TacticalStaffAnalysis.evaluateSingle tradeoffs [] None "PressTriggerZone" 4

                  let mid =
                      TacticalStaffAnalysis.evaluateSingle tradeoffs [] None "PressTriggerZone" 2

                  let low =
                      TacticalStaffAnalysis.evaluateSingle tradeoffs [] None "PressTriggerZone" 0

                  Expect.equal high.Label "High" "4 presses everywhere"
                  Expect.equal mid.Label "Balanced" "2 holds the middle third"
                  Expect.equal low.Label "Low" "0 drops into a block"
                  Expect.equal high.InstructionId "PressTriggerZone" "verdict carries its id"
              }

              test "orders and routines survive the binary record, whichever they are" {
                  for attack in AttackingRoutine.all do
                      for defence in DefendingRoutine.all do
                          let config =
                              { engineTactics 40.0f 0.5f 0.5f 0.5f 0.5f with
                                  SetPieceAttack = attack
                                  SetPieceDefence = defence
                                  Opposition =
                                      [ { Rival = PlayerId 7
                                          Order = OppositionOrder.TightMark }
                                        { Rival = PlayerId 9
                                          Order = OppositionOrder.PressHard } ] }

                          use stream = new System.IO.MemoryStream()
                          use writer = new System.IO.BinaryWriter(stream)
                          TacticsConfig.write writer config
                          writer.Flush()
                          stream.Position <- 0L
                          use reader = new System.IO.BinaryReader(stream)
                          Expect.equal (TacticsConfig.read reader) config "read back as written"
                          Expect.equal stream.Position stream.Length "nothing left over"
              }

              test "a live command changes its own part of the plan and keeps the rest" {
                  let plan = engineTactics 40.0f 0.5f 0.5f 0.5f 0.5f
                  let rival = PlayerId 7

                  let after payload plan =
                      FootballEngine.LiveMatch.LiveMatchCommand.retune payload plan
                      |> Option.defaultWith (fun () -> failtest "the command changes the plan")

                  let changed =
                      plan
                      |> after (
                          FootballEngine.LiveMatch.LiveMatchCommandPayload.SetAttackingRoutine AttackingRoutine.Short
                      )
                      |> after (
                          FootballEngine.LiveMatch.LiveMatchCommandPayload.SetDefendingRoutine DefendingRoutine.Zonal
                      )
                      |> after (
                          FootballEngine.LiveMatch.LiveMatchCommandPayload.SetOppositionOrder(
                              rival,
                              Some OppositionOrder.TightMark
                          )
                      )

                  Expect.equal
                      changed
                      { plan with
                          SetPieceAttack = AttackingRoutine.Short
                          SetPieceDefence = DefendingRoutine.Zonal
                          Opposition =
                              [ { Rival = rival
                                  Order = OppositionOrder.TightMark } ] }
                      "each command adds to what the earlier ones left"

                  Expect.equal
                      (after (FootballEngine.LiveMatch.LiveMatchCommandPayload.SetOppositionOrder(rival, None)) changed)
                          .Opposition
                      []
                      "an order is withdrawn during the match too"

                  Expect.isNone
                      (FootballEngine.LiveMatch.LiveMatchCommand.retune
                          FootballEngine.LiveMatch.LiveMatchCommandPayload.PauseMatch
                          plan)
                      "pausing is no change of plan"
              }

              test "one order per opponent, in the same order however they were given" {
                  let first, second = PlayerId 3, PlayerId 8

                  let give rival order orders =
                      TacticalInstructions.withOrder rival (Some order) orders

                  let oneWay =
                      []
                      |> give first OppositionOrder.TightMark
                      |> give second OppositionOrder.PressHard

                  let otherWay =
                      []
                      |> give second OppositionOrder.PressHard
                      |> give first OppositionOrder.TightMark

                  Expect.equal oneWay otherWay "equal orders make equal plans"

                  let changed = oneWay |> give first OppositionOrder.PressHard
                  Expect.hasLength changed 2 "a new order replaces the old one"

                  Expect.equal
                      (TacticalInstructions.orderAbout first changed)
                      (Some OppositionOrder.PressHard)
                      "with the new one"

                  Expect.equal
                      (changed
                       |> TacticalInstructions.withOrder first None
                       |> TacticalInstructions.orderAbout first)
                      None
                      "an order can be withdrawn"
              }

              test "a philosophy leaves set pieces and orders alone, and neither hides a plan from rivals" {
                  let mine =
                      { TacticalInstructions.defaultInstructions with
                          SetPieceAttack = AttackingRoutine.FarPost
                          SetPieceDefence = DefendingRoutine.Zonal
                          Opposition =
                              [ { Rival = PlayerId 4
                                  Order = OppositionOrder.TightMark } ] }

                  let adopted = Philosophy.adopt Philosophy.Pressing mine

                  Expect.equal
                      adopted
                      { Philosophy.instructions Philosophy.Pressing with
                          SetPieceAttack = mine.SetPieceAttack
                          SetPieceDefence = mine.SetPieceDefence
                          Opposition = mine.Opposition }
                      "open play changes and the rest stays"

                  let signatureOf instructions =
                      TacticalPlan.signature
                          { Formation = F442
                            Philosophy = Philosophy.Pressing
                            Instructions = instructions }

                  Expect.equal
                      (signatureOf mine)
                      (signatureOf TacticalInstructions.defaultInstructions)
                      "a rival that studied the side still knows it"
              } ]
