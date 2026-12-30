namespace FootballEngine.Core.Match

/// Config sanity checks. The engine must never run with a self-contradictory
/// config: an invalid search budget would silently corrupt every decision,
/// and an invalid weights file should be loud, not silently ignored.
module ConfigValidation =

    let validatePlanner (p: PlannerConfig) : string list =
        [ if p.MaxChainLength < 1 || p.MaxChainLength > 16 then
              yield "Planner.MaxChainLength must be in [1, 16]"
          if p.MaxEvaluateLimit < 1 || p.MaxEvaluateLimit > 4096 then
              yield "Planner.MaxEvaluateLimit must be in [1, 4096]"
          if p.DeliberationTime < 0<subtick> || p.DeliberationTime > 40<subtick> then
              yield "Planner.DeliberationTime must be in [0, 40] subticks" ]

    let validateExpectedValue (e: ExpectedValueConfig) : string list =
        [ for name, value, low, high in
              [ "ThreatPeak", e.ThreatPeak, 0.0, 1.0
                "ThreatDecay", float e.ThreatDecay, 1.0, 100.0
                "ThreatWidthPower", e.ThreatWidthPower, 0.0, 6.0
                "ThreatFloor", e.ThreatFloor, 0.0, 0.1
                "ThreatOpen", e.ThreatOpen, -3.0, 3.0
                "ThreatGoalSide", e.ThreatGoalSide, 0.0, 1.0
                "ThreatPressed", e.ThreatPressed, 0.0, 5.0
                "ThreatHeld", e.ThreatHeld, 0.0, 5.0
                "ThreatSettleTime", float e.ThreatSettleTime, 0.5, 30.0
                "PassMarginScale", e.PassMarginScale, 0.5, 40.0
                "PassCompletionCeiling", e.PassCompletionCeiling, 0.3, 1.0
                "PassCompletionFloor", e.PassCompletionFloor, 0.0, 0.95
                "PassAirShare", e.PassAirShare, 0.0, 1.0
                "PassSkillSteps", e.PassSkillSteps, 0.0, 40.0
                "PassMarginStart", e.PassMarginStart, -10.0, 10.0
                "CarryAdvance", float e.CarryAdvance, 0.5, 20.0
                "CarryKeepBase", e.CarryKeepBase, 0.0, 1.0
                "CarrySkillWeight", e.CarrySkillWeight, 0.0, 0.05
                "CarryPressurePenalty", e.CarryPressurePenalty, 0.0, 1.0
                "CarryCrowdPower", e.CarryCrowdPower, 0.0, 1.0
                "PressureRadius", float e.PressureRadius, 0.5, 15.0
                "ShotChanceScale", e.ShotChanceScale, 0.0, 3.0
                "ShotChanceAnglePower", e.ShotChanceAnglePower, 0.1, 6.0
                "ShotReach", float e.ShotReach, 2.0, 200.0
                "ShotFinishingFloor", e.ShotFinishingFloor, 0.0, 1.0
                "ShotPressureShare", e.ShotPressureShare, 0.0, 1.0
                "ShotPressureRadius", float e.ShotPressureRadius, 0.5, 20.0
                "ShotBlockShare", e.ShotBlockShare, 0.0, 1.0
                "ShotBlockBodyWidth", float e.ShotBlockBodyWidth, 0.0, 3.0
                "ShotTurnShare", e.ShotTurnShare, 0.0, 1.0
                "ShotFollowUp", e.ShotFollowUp, 0.0, 0.1
                "ShotMinimumChance", e.ShotMinimumChance, 0.0, 0.2
                "CarryBlockPenalty", e.CarryBlockPenalty, 0.0, 1.0
                "CarryBlockRange", float e.CarryBlockRange, 1.0, 40.0
                "CrossBaseSuccess", e.CrossBaseSuccess, 0.0, 1.0
                "HeaderConversion", e.HeaderConversion, 0.0, 1.0
                "CrossRetention", e.CrossRetention, 0.0, 1.0
                "ClearConcession", e.ClearConcession, 0.0, 1.0
                "LossFloor", e.LossFloor, 0.0, 0.5
                "LossNear", e.LossNear, 0.0, 1.0
                "LossRange", float e.LossRange, 0.5, 30.0
                "LossReach", float e.LossReach, 5.0, 60.0
                "SupportRelief", e.SupportRelief, 0.0, 1.0
                "SupportDistance", float e.SupportDistance, 0.0, 40.0
                "StyleValue", e.StyleValue, 0.0, 1.0
                "Temperature", e.Temperature, 0.0001, 1.0
                "ChainFinishing", e.ChainFinishing, 0.0, 100.0
                "ChainPassing", e.ChainPassing, 0.0, 100.0
                "ChainClosingSpeed", float e.ChainClosingSpeed, 0.0, 12.0
                "StylePhasePenalty", e.StylePhasePenalty, -5.0, 5.0
                "StyleTeamwork", e.StyleTeamwork, -5.0, 5.0
                "StyleConcentration", e.StyleConcentration, -5.0, 5.0
                "StyleConsistency", e.StyleConsistency, -5.0, 5.0
                "StyleShotBravery", e.StyleShotBravery, -5.0, 5.0
                "StyleFlair", e.StyleFlair, -5.0, 5.0
                "StyleCrossWidth", e.StyleCrossWidth, -5.0, 5.0
                "StyleFlankFocus", e.StyleFlankFocus, 0.0, 5.0
                "StyleCarryBravery", e.StyleCarryBravery, -5.0, 5.0
                "StyleCarryTempo", e.StyleCarryTempo, -5.0, 5.0
                "OffsideReadMargin", float e.OffsideReadMargin, 0.0, 5.0 ] do
              if not (System.Double.IsFinite value) || value < low || value > high then
                  yield $"ExpectedValue.{name} must be in [{low}, {high}]"
          if e.PassCompletionFloor >= e.PassCompletionCeiling then
              yield "ExpectedValue.PassCompletionFloor must be below PassCompletionCeiling"
          if e.ShotPressureCount < 1 || e.ShotPressureCount > 10 then
              yield "ExpectedValue.ShotPressureCount must be in [1, 10]"
          if e.PassMinimumMargin < -40 || e.PassMinimumMargin > 0 then
              yield "ExpectedValue.PassMinimumMargin must be in [-40, 0]" ]

    let validateGaze (g: GazeConfig) : string list =
        [ if
              g.GlanceShortest < 1<subtick>
              || g.GlanceLongest < g.GlanceShortest
              || g.GlanceWindow <= g.GlanceLongest
          then
              yield "Gaze glances must last at least a tick, shortest to longest, inside GlanceWindow"
          for name, value, low, high in
              [ "GlanceShare", g.GlanceShare, 0.0, 1.0
                "GlanceShareReceiver", g.GlanceShareReceiver, 0.0, 1.0
                "GlanceShareCarrier", g.GlanceShareCarrier, 0.0, 1.0
                "GlanceVisionSpread", g.GlanceVisionSpread, 0.0, 1.0
                "ReceiverRange", float g.ReceiverRange, 0.0, 100.0
                "BallNear", float g.BallNear, 0.0, 10.0
                "BallArrives", float g.BallArrives, 0.0, 3.0
                "OpponentRange", float g.OpponentRange, 0.0, 100.0
                "OpponentAngle", g.OpponentAngle, 0.0, 3.1416
                "ShoulderAngle", g.ShoulderAngle, 0.0, 3.1416
                "CarrierAhead", float g.CarrierAhead, 1.0, 100.0 ] do
              if not (value >= low && value <= high) then
                  yield $"Gaze.{name} must be in [{low}, {high}]" ]

    let validateGuard (g: GuardConfig) : string list =
        [ for name, value, high in
              [ "KeeperRange", float g.KeeperRange, 120.0
                "DefenderRange", float g.DefenderRange, 30.0
                "TopSpeed", float g.TopSpeed, 12.0 ] do
              if not (value >= 0.0 && value <= high) then
                  yield $"Guard.{name} must be in [0, {high}]" ]

    let validateBallReturn (b: BallReturnConfig) : string list =
        [ for name, value, low, high in
              [ "RunOnSeconds", float b.RunOnSeconds, 0.05, 5.0
                "RunOn", float b.RunOn, 0.0, 20.0
                "Speed", float b.Speed, 1.0, 40.0
                "ShortestSeconds", float b.ShortestSeconds, 0.05, 5.0
                "LongestSeconds", float b.LongestSeconds, float b.ShortestSeconds, 5.0
                "RollRange", float b.RollRange, 0.0, 120.0
                "LobRatio", b.LobRatio, 0.0, 1.0
                "Range", float b.Range, 0.0, 200.0 ] do
              if not (value >= low && value <= high) then
                  yield $"BallReturn.{name} must be in [{low}, {high}]" ]

    let validatePerception (p: PerceptionConfig) : string list =
        [ if p.SkillFloor < 0.0 || p.SkillFloor > 90.0 then
              yield "Perception.SkillFloor must be in [0, 90]"
          if p.SkillSpan < 1.0 || p.SkillSpan > 99.0 then
              yield "Perception.SkillSpan must be in [1, 99]"
          if p.FeltRadius < 0.0<meter> || p.FeltRadius > 10.0<meter> then
              yield "Perception.FeltRadius must be in [0, 10] m"
          if
              p.ScanPeriodElite < 1<subtick>
              || p.ScanPeriodPoor < p.ScanPeriodElite
              || p.ScanPeriodPoor > 1200<subtick>
          then
              yield "Perception scan periods must satisfy 1 <= Elite <= Poor <= 1200 ticks"
          if p.ScanPressureDelay < 0.0 || p.ScanPressureDelay > 5.0 then
              yield "Perception.ScanPressureDelay must be in [0, 5]"
          if p.ScanFatigueDelay < 0.0 || p.ScanFatigueDelay > 5.0 then
              yield "Perception.ScanFatigueDelay must be in [0, 5]"
          if p.ErrorShare < 0.0 || p.ErrorShare > 0.5 then
              yield "Perception.ErrorShare must be in [0, 0.5]"
          if p.ErrorHold < 1<subtick> || p.ErrorHold > 1200<subtick> then
              yield "Perception.ErrorHold must be in [1, 1200] ticks"
          if p.MemoryRun < 0.0<second> || p.MemoryRun > 5.0<second> then
              yield "Perception.MemoryRun must be in [0, 5] s"
          if p.MisreadGap <= 0.0<meter> || p.MisreadGap > 20.0<meter> then
              yield "Perception.MisreadGap must be in (0, 20] m" ]

    let validateAgency (a: AgencyConfig) : string list =
        let seconds =
            [ "ReactionBase", a.ReactionBase, 0.05<second>, 0.5<second>
              "ReactionBehind", a.ReactionBehind, 0.0<second>, 1.0<second>
              "ReactionDistance", a.ReactionDistance, 0.0<second>, 1.0<second>
              "ReactionMax", a.ReactionMax, 0.2<second>, 2.0<second>
              "WrongFootSeconds", a.WrongFootSeconds, 0.0<second>, 1.0<second>
              "KickCommitSeconds", a.KickCommitSeconds, 0.0<second>, 0.6<second>
              "ReceiveCommitSeconds", a.ReceiveCommitSeconds, 0.0<second>, 0.6<second> ]

        let shares =
            [ "ReactionAnticipationSpread", a.ReactionAnticipationSpread, 0.0, 0.6
              "ReactionFatigueSpread", a.ReactionFatigueSpread, 0.0, 1.5
              "ReactionJitter", a.ReactionJitter, 0.0, 0.5
              "WrongFootAngle", a.WrongFootAngle, 0.8, 3.1416
              "WrongFootScale", a.WrongFootScale, 0.05, 1.0
              "KickCommitScale", a.KickCommitScale, 0.05, 1.0
              "ReceiveCommitScale", a.ReceiveCommitScale, 0.05, 1.0
              "EstimateErrorShare", a.EstimateErrorShare, 0.0, 0.4 ]

        [ for name, value, low, high in seconds do
              if not (value >= low && value <= high) then
                  yield $"Agency.{name} must be in [{float low}, {float high}] s"
          for name, value, low, high in shares do
              if not (value >= low && value <= high) then
                  yield $"Agency.{name} must be in [{low}, {high}]"
          if a.ReactionMax < a.ReactionBase then
              yield "Agency.ReactionMax must not be below ReactionBase"
          if a.ReactionFarDistance <= 0.0<meter> then
              yield "Agency.ReactionFarDistance must be positive"
          if
              a.AttentionPeriodElite < 1<subtick>
              || a.AttentionPeriodPoor < a.AttentionPeriodElite
          then
              yield "Agency.AttentionPeriodElite must be at least 1 and AttentionPeriodPoor not below it"
          if a.WrongFootSpeed <= 0.0<meterPerSecond> then
              yield "Agency.WrongFootSpeed must be positive"
          if
              a.EstimateSpeedReference <= 0.0<meterPerSecond>
              || a.EstimateMaxError < 0.0<meter>
          then
              yield "Agency.EstimateSpeedReference must be positive and EstimateMaxError non-negative" ]

    let validateQuickMatch (q: QuickMatchConfig) : string list =
        let roles (name: string) (w: QuickRoleWeights) =
            let all =
                [ w.Keeper
                  w.CentreBack
                  w.Fullback
                  w.Holding
                  w.Central
                  w.Playmaker
                  w.Wide
                  w.Forward ]

            [ if all |> List.exists (fun v -> not (System.Double.IsFinite v) || v < 0.0) then
                  yield $"QuickMatch.{name} weights must be finite and non-negative"
              if List.sum all <= 0.0 then
                  yield $"QuickMatch.{name} needs a positive weight" ]

        [ if not (q.GoalsPerTeam > 0.0 && q.GoalsPerTeam < 10.0) then
              yield "QuickMatch.GoalsPerTeam must be in (0, 10)"
          if not (abs q.HomeAdvantage <= 1.0) then
              yield "QuickMatch.HomeAdvantage must be in [-1, 1]"
          if not (q.StrengthSensitivity >= 0.0 && q.StrengthSensitivity <= 0.5) then
              yield "QuickMatch.StrengthSensitivity must be in [0, 0.5]"
          if not (q.ConditionSensitivity >= 0.0 && q.ConditionSensitivity <= 5.0) then
              yield "QuickMatch.ConditionSensitivity must be in [0, 5]"
          for name, row in
              [ "Possession", q.StyleEdges.Possession
                "Pressing", q.StyleEdges.Pressing
                "Counter", q.StyleEdges.Counter
                "Direct", q.StyleEdges.Direct
                "Fortress", q.StyleEdges.Fortress
                "Fluid", q.StyleEdges.Fluid ] do
              for value in
                  [ row.Possession
                    row.Pressing
                    row.Counter
                    row.Direct
                    row.Fortress
                    row.Fluid ] do
                  if not (abs value <= 1.0) then
                      yield $"QuickMatch.StyleEdges.{name} must hold values in [-1, 1]"
          if not (q.AssistedShare >= 0.0 && q.AssistedShare <= 1.0) then
              yield "QuickMatch.AssistedShare must be in [0, 1]"
          for name, rate in
              [ "YellowsPerTeam", q.YellowsPerTeam
                "RedsPerTeam", q.RedsPerTeam
                "FoulsPerTeam", q.FoulsPerTeam
                "InjuriesPerTeam", q.InjuriesPerTeam
                "SubstitutionsPerTeam", q.SubstitutionsPerTeam
                "CalmFoulShare", q.CalmFoulShare
                "RobustInjuryShare", q.RobustInjuryShare ] do
              if not (rate >= 0.0 && rate < 100.0) then
                  yield $"QuickMatch.{name} must be in [0, 100)"
          if q.FirstSubstitutionMinute < 1 || q.FirstSubstitutionMinute > 89 then
              yield "QuickMatch.FirstSubstitutionMinute must be in [1, 89]"
          yield! roles "ScorerByRole" q.ScorerByRole
          yield! roles "AssistByRole" q.AssistByRole ]

    let validateScout (c: ScoutConfig) : string list =
        [ if c.MemoryHalfLifeDays <= 0.0 then
              yield "Scout.MemoryHalfLifeDays must be > 0"
          if c.MinConfidenceToReport <= 0.0 || c.MinConfidenceToReport > 1.0 then
              yield "Scout.MinConfidenceToReport must be in (0, 1]"
          if c.AiReportNoise < 0.0 then
              yield "Scout.AiReportNoise must be >= 0"
          if c.NoiseByAbility < 0.0 then
              yield "Scout.NoiseByAbility must be >= 0"
          if c.RivalPruneAfterDays <= 0.0 then
              yield "Scout.RivalPruneAfterDays must be > 0"
          if c.ConfidenceMatches <= 0.0 then
              yield "Scout.ConfidenceMatches must be > 0"
          if c.ShortPassMaxMeters <= 0.0<meter> then
              yield "Scout.ShortPassMaxMeters must be > 0"
          if c.LongPassMinMeters <= 0.0<meter> then
              yield "Scout.LongPassMinMeters must be > 0"
          if c.NearShotMaxMeters <= 0.0<meter> then
              yield "Scout.NearShotMaxMeters must be > 0"
          if c.AreaShotMaxMeters <= 0.0<meter> then
              yield "Scout.AreaShotMaxMeters must be > 0"
          if c.ShortPassMaxMeters >= c.LongPassMinMeters then
              yield "Scout.ShortPassMaxMeters must be < LongPassMinMeters"
          if c.NearShotMaxMeters >= c.AreaShotMaxMeters then
              yield "Scout.NearShotMaxMeters must be < AreaShotMaxMeters" ]

    let validateCounter (c: CounterConfig) : string list =
        [ if c.MaxSideBias < 0.0 then
              yield "Counter.MaxSideBias must be >= 0"
          if c.BiasScale < 0.0 then
              yield "Counter.BiasScale must be >= 0"
          if c.MaxPressBoost < 0.0 then
              yield "Counter.MaxPressBoost must be >= 0"
          if c.MaxLineDrop < 0.0 then
              yield "Counter.MaxLineDrop must be >= 0"
          if c.MaxWidthTighten < 0.0 then
              yield "Counter.MaxWidthTighten must be >= 0"
          if c.MaxTempoShift < 0.0 then
              yield "Counter.MaxTempoShift must be >= 0"
          if c.MaxDirectnessShift < 0.0 then
              yield "Counter.MaxDirectnessShift must be >= 0"
          if c.SignatureChangePenalty <= 0.0 || c.SignatureChangePenalty > 1.0 then
              yield "Counter.SignatureChangePenalty must be in (0, 1]" ]

    let validateRivalManager (c: RivalManagerConfig) : string list =
        let ranged (name: string) (value: float) (low: float) (high: float) =
            if not (System.Double.IsFinite value) || value < low || value > high then
                [ $"RivalManager.{name} must be in [{low}, {high}]" ]
            else
                []

        let ranged' (name: string) (value: int) (low: int) (high: int) =
            ranged name (float value) (float low) (float high)

        let shift (name: string) (v: FootballEngine.Domain.InstructionShift) =
            [ for field, value in
                  [ "Mentality", v.Mentality
                    "DefensiveLine", v.DefensiveLine
                    "PressingIntensity", v.PressingIntensity
                    "Width", v.Width
                    "Tempo", v.Tempo
                    "Directness", v.Directness
                    "PressTriggerZone", v.PressTriggerZone ] do
                  yield! ranged' $"{name}.{field}" value -4 4 ]

        List.concat
            [ ranged' "StudyWindow" c.StudyWindow 1 100
              ranged "StudyRate" c.StudyRate 0.01 5.0
              ranged "ThreatPpgFloor" c.ThreatPpgFloor 0.0 2.9
              ranged "StrengthNoise" c.StrengthNoise 0.0 100.0
              ranged "UnderdogGap" c.UnderdogGap 0.0 200.0
              ranged "CounterThreatMin" c.CounterThreatMin 0.0 1.0
              ranged' "CopyImitationMin" c.CopyImitationMin 1 20
              ranged "CopySuitabilityMin" c.CopySuitabilityMin 0.0 1.0
              ranged' "RevengePrideMin" c.RevengePrideMin 1 20
              ranged' "HumiliationMargin" c.HumiliationMargin 1 20
              ranged "FormationSuitabilityMin" c.FormationSuitabilityMin 0.0 1.0
              ranged "CounterMaxSteps" c.CounterMaxSteps 0.0 4.0
              ranged "CounterFormationIntensity" c.CounterFormationIntensity 0.0 1.0
              ranged "CentreHeavyShare" c.CentreHeavyShare 0.0 1.0
              ranged "WideHeavyShare" c.WideHeavyShare 0.0 1.0
              ranged "DirectLongPassShare" c.DirectLongPassShare 0.0 1.0
              ranged "PossessionShortPassShare" c.PossessionShortPassShare 0.0 1.0
              ranged' "PressAnswerBoldness" c.PressAnswerBoldness 1 20
              shift "RevengeShift" c.RevengeShift
              shift "UnderdogCautiousShift" c.UnderdogCautiousShift
              shift "UnderdogBoldShift" c.UnderdogBoldShift
              ranged' "UnderdogBoldnessPivot" c.UnderdogBoldnessPivot 1 20
              ranged "RotationWeight" c.RotationWeight 0.0 2.0
              ranged' "ReviewIntervalMin" c.ReviewIntervalMin 1 30
              ranged "MaxReactionDelayMin" c.MaxReactionDelayMin 0.0 30.0
              ranged "TemperamentHaste" c.TemperamentHaste 0.0 1.0
              ranged' "MinMinutesBetweenMoves" c.MinMinutesBetweenMoves 0 45
              ranged' "HotheadMinutesBetweenMoves" c.HotheadMinutesBetweenMoves 0 c.MinMinutesBetweenMoves
              ranged "ReadNoise" c.ReadNoise 0.0 5.0
              ranged "MomentumEpsilon" c.MomentumEpsilon 0.001 5.0
              ranged "MomentumHalfLifeMin" c.MomentumHalfLifeMin 1.0 90.0
              ranged' "ReadSettleMinute" c.ReadSettleMinute 0 90
              ranged "StormMomentum" c.StormMomentum 0.0 1.0
              ranged "InitiativeMomentum" c.InitiativeMomentum 0.0 1.0
              ranged' "ChaseMinuteBold" c.ChaseMinuteBold 1 120
              ranged' "ChaseMinuteCautious" c.ChaseMinuteCautious c.ChaseMinuteBold 120
              ranged' "AllOutMinute" c.AllOutMinute 1 120
              ranged "AllOutBoldness" c.AllOutBoldness 0.0 1.0
              ranged' "ProtectMinuteCautious" c.ProtectMinuteCautious 1 c.ProtectMinuteBold
              ranged' "ProtectMinuteBold" c.ProtectMinuteBold 1 120
              ranged "ParkBusBoldness" c.ParkBusBoldness 0.0 1.0
              ranged "InitiativeBoldness" c.InitiativeBoldness 0.0 1.0
              ranged "SmartChangeReadingMin" c.SmartChangeReadingMin 0.0 1.0
              ranged' "CardRiskMinute" c.CardRiskMinute 1 120
              ranged "HotheadTemperament" c.HotheadTemperament 0.0 1.0
              ranged' "HotheadHalfTimeChanges" c.HotheadHalfTimeChanges 0 5
              ranged "ChaseMentalityShift" c.ChaseMentalityShift 0.0 1.0
              ranged "AllOutMentalityShift" c.AllOutMentalityShift 0.0 1.0
              ranged "ProtectMentalityDrop" c.ProtectMentalityDrop 0.0 1.0
              ranged "StormMentalityDrop" c.StormMentalityDrop 0.0 1.0
              ranged "InitiativeMentalityShift" c.InitiativeMentalityShift 0.0 1.0
              ranged "RedCardMentalityDrop" c.RedCardMentalityDrop 0.0 1.0
              ranged "AttackLineShift" c.AttackLineShift 0.0 20.0
              ranged "DefendLineShift" c.DefendLineShift 0.0 20.0
              ranged "AnswerReadingMin" c.AnswerReadingMin 0.0 1.0
              ranged' "AnswerMinutesFlexible" c.AnswerMinutesFlexible 1 90
              ranged' "AnswerMinutesStubborn" c.AnswerMinutesStubborn c.AnswerMinutesFlexible 90
              ranged "AnswerBoldness" c.AnswerBoldness 0.0 1.0
              ranged "WideDefenderOffset" (float c.WideDefenderOffset) 0.0 34.0
              ranged "LineChangeSeen" (float c.LineChangeSeen) 1.0 40.0
              ranged "AnswerLineShift" c.AnswerLineShift 0.0 20.0
              ranged "AnswerDirectnessShift" c.AnswerDirectnessShift 0.0 1.0
              ranged "AnswerTempoShift" c.AnswerTempoShift 0.0 1.0
              ranged "AnswerWidthShift" c.AnswerWidthShift 0.0 1.0
              ranged "AnswerPressShift" c.AnswerPressShift 0.0 1.0
              ranged "AnswerMentalityShift" c.AnswerMentalityShift 0.0 1.0
              ranged' "RunnerMinute" c.RunnerMinute 1 120
              ranged "CoachStrengthPoints" c.CoachStrengthPoints 0.0 20.0
              ranged' "CoachPeakEndAge" c.CoachPeakEndAge 30 80
              ranged "CoachGrowthRate" c.CoachGrowthRate 0.0 1.0
              ranged' "CoachDeclinePerYear" c.CoachDeclinePerYear 0 20
              ranged' "CoachSkillFloor" c.CoachSkillFloor 1 200
              ranged "StyleEvidencePrior" c.StyleEvidencePrior 1.0 500.0
              ranged "StyleJudgementNoise" c.StyleJudgementNoise 0.0 3.0
              ranged "StyleSwitchRate" c.StyleSwitchRate 0.0 10.0
              ranged' "RivalMemoryYears" c.RivalMemoryYears 1 50 ]

    let validateTransfer (c: TransferConfig) : string list =
        [ if c.BenchWarmerAgeMin < 0 then
              yield "Transfer.BenchWarmerAgeMin must be >= 0"
          if c.MinMatchesForSquadPlayer < 0 then
              yield "Transfer.MinMatchesForSquadPlayer must be >= 0"
          if c.MaxOver25BenchWarmers < 0 then
              yield "Transfer.MaxOver25BenchWarmers must be >= 0"
          if c.OverpayTolerance < 0.0m then
              yield "Transfer.OverpayTolerance must be >= 0" ]

    let validateTraining (c: TrainingConfig) : string list =
        [ if
              c.AgeMultU18 < 0.0
              || c.AgeMultU21 < 0.0
              || c.AgeMultU25 < 0.0
              || c.AgeMultU28 < 0.0
          then
              yield "Training.AgeMult* must be >= 0"
          if c.DeclineStartAge < 25 || c.DeclineStartAge > 40 then
              yield "Training.DeclineStartAge must be in [25, 40]"
          if c.DeclineChance < 0.0 || c.DeclineChance > 1.0 then
              yield "Training.DeclineChance must be in [0, 1]"
          for name, value in
              [ "DeclineChancePerYear", c.DeclineChancePerYear
                "DevelopRate", c.DevelopRate
                "PerformRate", c.PerformRate
                "RhythmGrowth", c.RhythmGrowth
                "RhythmDecay", c.RhythmDecay ] do
              if value < 0.0 || value > 1.0 then
                  yield $"Training.{name} must be in [0, 1]"
          if c.TiltBonus < 0.0 || c.TiltBonus > 1.0 then
              yield "Training.TiltBonus must be in [0, 1]"
          if c.TiredConditionThreshold < 0 || c.TiredConditionThreshold > 100 then
              yield "Training.TiredConditionThreshold must be in [0, 100]"
          if c.TiredGrowthPenalty < 0.0 || c.TiredGrowthPenalty > 1.0 then
              yield "Training.TiredGrowthPenalty must be in [0, 1]"
          if
              c.DevelopConditionCost < 0
              || c.PerformConditionGain < 0
              || c.RestConditionGain < 0
          then
              yield "Training plan condition deltas must be >= 0 (costs are subtracted)"
          if c.RehabConditionGain < 0 then
              yield "Training.RehabConditionGain must be >= 0"
          if c.DevelopInjuryAdd < 0.0 then
              yield "Training.DevelopInjuryAdd must be >= 0"
          if c.DevelopFitnessGain < 0 || c.PerformFitnessGain < 0 || c.RestFitnessLoss < 0 then
              yield "Training plan fitness deltas must be >= 0 (losses are subtracted)"
          if c.BaseInjuryRisk < 0.0 || c.BaseInjuryRisk > 1.0 then
              yield "Training.BaseInjuryRisk must be in [0, 1]"
          if c.TiredInjuryScale < 0.0 || c.TiredInjuryScale > 1.0 then
              yield "Training.TiredInjuryScale must be in [0, 1]"
          if c.ReadinessConditionWeight < 0.0 || c.ReadinessConditionWeight > 1.0 then
              yield "Training.ReadinessConditionWeight must be in [0, 1]"
          if c.ReadinessFloor < 0.0 || c.ReadinessFloor > 1.0 then
              yield "Training.ReadinessFloor must be in [0, 1]"
          if c.MoraleEffect < 0.0 || c.MoraleEffect > 0.5 then
              yield "Training.MoraleEffect must be in [0, 0.5]"
          if c.NeutralMorale < 0 || c.NeutralMorale > 100 then
              yield "Training.NeutralMorale must be in [0, 100]"
          if c.PostMatchStaminaRelief < 0.0 || c.PostMatchStaminaRelief > 1.0 then
              yield "Training.PostMatchStaminaRelief must be in [0, 1]"
          if
              c.PostMatchConditionCost < 0
              || c.PostMatchFitnessGain < 0
              || c.IdleFitnessLoss < 0
          then
              yield "Training post-match deltas must be >= 0"
          if c.WeeklyConditionRecovery < 0 then
              yield "Training.WeeklyConditionRecovery must be >= 0"
          if c.RecoveryConditionGain < 0 then
              yield "Training.RecoveryConditionGain must be >= 0"
          if c.CoachGrowthInfluence < 0.0 || c.CoachGrowthInfluence > 1.0 then
              yield "Training.CoachGrowthInfluence must be in [0, 1]"
          if c.YouthCoachBonus < 0.0 || c.YouthCoachBonus > 1.0 then
              yield "Training.YouthCoachBonus must be in [0, 1]"
          if c.PhysioInjuryReduction < 0.0 || c.PhysioInjuryReduction > 0.05 then
              yield "Training.PhysioInjuryReduction must be in [0, 0.05]" ]

    let validateTactics (c: TacticalTradeoffConfig) : string list =
        [ if c.GradeAThreshold <= c.GradeBThreshold then
              yield "Tactics.GradeAThreshold must be > GradeBThreshold"
          if c.GradeBThreshold <= c.GradeCThreshold then
              yield "Tactics.GradeBThreshold must be > GradeCThreshold"
          if c.GradeCThreshold <= c.GradeDThreshold then
              yield "Tactics.GradeCThreshold must be > GradeDThreshold"
          if c.PressHighConditionCost < 0.0 then
              yield "Tactics.PressHighConditionCost must be >= 0"
          if c.PressHighInjuryRisk < 0.0 then
              yield "Tactics.PressHighInjuryRisk must be >= 0"
          if c.DefensiveLineHighSprintCost < 0.0 then
              yield "Tactics.DefensiveLineHighSprintCost must be >= 0"
          if not (c.TempoPassSpeed >= 0.0 && c.TempoPassSpeed <= 0.5) then
              yield "Tactics.TempoPassSpeed must be in [0, 0.5]"
          if not (c.TempoSupportEffort >= 0.0 && c.TempoSupportEffort <= 0.6) then
              yield "Tactics.TempoSupportEffort must be in [0, 0.6]" ]

    let validateBall (b: BallConfig) : string list =
        [ // Gravity 9.81 is earth g — 0 would float forever, >20 is 2g and drops like stone
          for name, value in
              [ "Gravity", float b.Gravity
                "BounceRestitution", b.BounceRestitution
                "BounceFriction", b.BounceFriction
                "StopSpeedCutoff", float b.StopSpeedCutoff
                "SpinDecay", b.SpinDecay ] do
              if not (System.Double.IsFinite value) then
                  yield $"Ball.{name} must be finite"
          for name, value in [ "WindX", float b.WindX; "WindY", float b.WindY ] do
              if not (System.Double.IsFinite value) || abs value > 25.0 then
                  yield $"Ball.{name} must be finite and within 25 m/s"
          if b.InertiaRatio > 1.0 then
              yield "Ball.InertiaRatio must be <= 1"
          if
              b.Gravity < 0.0<meterPerSecondSquared>
              || b.Gravity > 20.0<meterPerSecondSquared>
          then
              yield "Ball.Gravity must be in [0, 20] m/s²"
          for name, value in
              [ "AirDensity", b.AirDensity
                "Mass", b.Mass
                "DragSupercritical", b.DragSupercritical
                "DragCrisisSpeed", float b.DragCrisisSpeed
                "DragCrisisWidth", float b.DragCrisisWidth
                "LiftSlope", b.LiftSlope
                "MaxLift", b.MaxLift ] do
              if not (System.Double.IsFinite value) || value <= 0.0 then
                  yield $"Ball.{name} must be finite and > 0"
          // The crisis lowers drag; a supercritical Cd above the subcritical one would invert the physics.
          if
              not (System.Double.IsFinite b.DragSubcritical)
              || b.DragSubcritical < b.DragSupercritical
              || b.DragSubcritical > 1.5
          then
              yield "Ball.DragSubcritical must be finite, >= DragSupercritical and <= 1.5"
          if b.MaxLift > 1.0 then
              yield "Ball.MaxLift must be <= 1"
          for name, value in
              [ "WoodworkRestitution", b.WoodworkRestitution
                "WoodworkFriction", b.WoodworkFriction
                "NetRestitution", b.NetRestitution
                "NetFriction", b.NetFriction ] do
              if not (System.Double.IsFinite value) || value < 0.0 || value > 1.0 then
                  yield $"Ball.{name} must be finite and in [0, 1]"
          for name, value in
              [ "Radius", float b.Radius
                "InertiaRatio", b.InertiaRatio
                "FootReach", float b.FootReach
                "FootContactHeight", float b.FootContactHeight
                "CarryOffset", float b.CarryOffset
                "CarryMaxSpeed", float b.CarryMaxSpeed ] do
              if not (System.Double.IsFinite value) || value <= 0.0 then
                  yield $"Ball.{name} must be finite and > 0"
          for name, value in
              [ "SlipFriction", b.SlipFriction
                "RollingResistance", b.RollingResistance
                "CarryTechniqueError", b.CarryTechniqueError
                "PassRollingSpinRatio", b.PassRollingSpinRatio ] do
              if not (System.Double.IsFinite value) || value < 0.0 || value > 1.0 then
                  yield $"Ball.{name} must be finite and in [0, 1]"
          if
              b.KickWindup <= 0<subtick>
              || b.KickRecovery <= 0<subtick>
              || b.CarryTouchInterval <= 0<subtick>
              || b.CarryRunSteps < 1
              || b.CarrySprintSteps < b.CarryRunSteps
              || b.CarryRunSpeed < 0.0<meterPerSecond>
              || b.CarrySprintSpeed < b.CarryRunSpeed
              || b.CarryRunRoom < 0.0<meter>
              || b.CarrySprintRoom < b.CarryRunRoom
              || b.CarryTurnRate < 0.0
          then
              yield "Ball contact durations must be > 0"
          if not (b.CarryLeash >= b.FootReach && b.CarryLeash <= 5.0<meter>) then
              yield "Ball.CarryLeash must be between FootReach and 5 m"
          if b.FootReach <= b.Radius || b.CarryOffset >= b.FootReach then
              yield "Ball contact geometry must keep the carry offset inside foot reach"
          if
              b.VolleyContactHeight < b.FootContactHeight
              || b.VolleyContactHeight > 1.5<meter>
          then
              yield "Ball.VolleyContactHeight must be in [FootContactHeight, 1.5] m"
          // BounceRestitution >1 would create energy on bounce, <0 would invert
          if b.BounceRestitution < 0.0 || b.BounceRestitution > 1.0 then
              yield "Ball.BounceRestitution must be in [0, 1]"
          if b.BounceFriction < 0.0 || b.BounceFriction > 1.0 then
              yield "Ball.BounceFriction must be in [0, 1]"
          // StopSpeedCutoff >5 would snap ball while visibly moving, <0 never stops
          if
              b.StopSpeedCutoff < 0.0<meterPerSecond>
              || b.StopSpeedCutoff > 5.0<meterPerSecond>
          then
              yield "Ball.StopSpeedCutoff must be in [0, 5] m/s"
          if b.SpinDecay < 0.0 || b.SpinDecay > 1.0 then
              yield "Ball.SpinDecay must be in [0, 1]"
          // ReceptionGrace 20 subticks is 0.5s at 40Hz — beyond that too forgiving
          if b.ReceptionGrace < 0<subtick> || b.ReceptionGrace > 20<subtick> then
              yield "Ball.ReceptionGrace must be in [0, 20] subticks" ]

    let validateGait (g: GaitConfig) : string list =
        [ // Human cadence spans roughly 1-5 steps per second from walk to sprint.
          if g.StepFrequencyBase < 0.5 || g.StepFrequencyBase > 3.0 then
              yield "Gait.StepFrequencyBase must be in [0.5, 3] Hz"
          if g.StepFrequencyPerSpeed < 0.0 || g.StepFrequencyPerSpeed > 1.0 then
              yield "Gait.StepFrequencyPerSpeed must be in [0, 1] Hz per m/s"
          if g.StepFrequencyMax < g.StepFrequencyBase || g.StepFrequencyMax > 6.0 then
              yield "Gait.StepFrequencyMax must be in [StepFrequencyBase, 6] Hz"
          if g.ReferenceLegLength < 0.6<meter> || g.ReferenceLegLength > 1.2<meter> then
              yield "Gait.ReferenceLegLength must be in [0.6, 1.2] m"
          if g.StandingSpeed < 0.0<meterPerSecond> || g.StandingSpeed > 1.0<meterPerSecond> then
              yield "Gait.StandingSpeed must be in [0, 1] m/s"
          // A half cycle is one step: the touch must fall inside the support foot's own step.
          if g.CarryTouchPhase < 0.0 || g.CarryTouchPhase >= 0.5 then
              yield "Gait.CarryTouchPhase must be in [0, 0.5)"
          // The swing cannot start before the touching foot's own stance has ended, nor after the contact.
          if g.CarrySwingLead <= 0.0 || g.CarrySwingLead > 0.5 then
              yield "Gait.CarrySwingLead must be in (0, 0.5]" ]

    let validateStrikeTechnique (t: StrikeTechniqueConfig) : string list =
        [ for name, s in [ "Inside", t.Inside; "Instep", t.Instep; "Outside", t.Outside ] do
              // More than ~0.2 rad (11 degrees) at no technique is a miskick, not a surface.
              if s.Spread < 0.0 || s.Spread > 0.2 then
                  yield $"StrikeTechnique.{name}.Spread must be in [0, 0.2] rad"
              // 2 rad/s per m/s is ~5 rev/s on a 15 m/s ball, the top of a curled free kick.
              if s.SideSpinPerSpeed < 0.0 || s.SideSpinPerSpeed > 2.0 then
                  yield $"StrikeTechnique.{name}.SideSpinPerSpeed must be in [0, 2] rad/s per m/s"
          if t.OutsideAngle <= 0.0 || t.OutsideAngle >= System.Math.PI / 2.0 then
              yield "StrikeTechnique.OutsideAngle must be in (0, pi/2) rad"
          if t.InstepSpeed <= 0.0<meterPerSecond> || t.InstepSpeed > 40.0<meterPerSecond> then
              yield "StrikeTechnique.InstepSpeed must be in (0, 40] m/s"
          if t.TechniqueShare < 0.0 || t.TechniqueShare > 1.0 then
              yield "StrikeTechnique.TechniqueShare must be in [0, 1]"
          if t.PressureRadius < 0.0<meter> || t.PressureRadius > 10.0<meter> then
              yield "StrikeTechnique.PressureRadius must be in [0, 10] m"
          if t.PressureSpreadPerOpponent < 0.0 || t.PressureSpreadPerOpponent > 2.0 then
              yield "StrikeTechnique.PressureSpreadPerOpponent must be in [0, 2]"
          if t.ComposureShield < 0.0 || t.ComposureShield > 1.0 then
              yield "StrikeTechnique.ComposureShield must be in [0, 1]"
          if t.OffBalanceSpread < 1.0 || t.OffBalanceSpread > 5.0 then
              yield "StrikeTechnique.OffBalanceSpread must be in [1, 5]"
          if not (t.TurnFree >= 0.0 && t.TurnFree < System.Math.PI) then
              yield "StrikeTechnique.TurnFree must be in [0, pi) rad"
          if not (t.TurnSpread >= 0.0 && t.TurnSpread <= 10.0) then
              yield "StrikeTechnique.TurnSpread must be in [0, 10]"
          if not (t.TurnSpeedCost >= 0.0 && t.TurnSpeedCost <= 0.9) then
              yield "StrikeTechnique.TurnSpeedCost must be in [0, 0.9]" ]

    let validateSwing (w: SwingConfig) : string list =
        [ for name, s in [ "Instep", w.Instep; "Inside", w.Inside; "Outside", w.Outside; "Head", w.Head ] do
              if s.EffectiveMass < 0.5<kilogram> || s.EffectiveMass > 20.0<kilogram> then
                  yield $"Swing.{name}.EffectiveMass must be in [0.5, 20] kg"

              if s.Restitution < 0.0 || s.Restitution > 1.0 then
                  yield $"Swing.{name}.Restitution must be in [0, 1]"

              if s.MaxSpeed < 1.0<meterPerSecond> || s.MaxSpeed > 40.0<meterPerSecond> then
                  yield $"Swing.{name}.MaxSpeed must be in [1, 40] m/s"
          if w.Friction < 0.0 || w.Friction > 1.5 then
              yield "Swing.Friction must be in [0, 1.5]"
          if w.SpeedBase <= 0.0 || w.SpeedBase > 1.5 then
              yield "Swing.SpeedBase must be in (0, 1.5]"
          if w.SpeedPerStrength < 0.0 || w.SpeedPerStrength > 0.01 then
              yield "Swing.SpeedPerStrength must be in [0, 0.01]"
          if w.SpeedPerTechnique < 0.0 || w.SpeedPerTechnique > 0.01 then
              yield "Swing.SpeedPerTechnique must be in [0, 0.01]"
          if w.OffBalanceSpeed <= 0.0 || w.OffBalanceSpeed > 1.0 then
              yield "Swing.OffBalanceSpeed must be in (0, 1]"
          if w.MaxOffset < 0.0 || w.MaxOffset > 0.9 then
              yield "Swing.MaxOffset must be in [0, 0.9]"
          if w.SpeedErrorTechnique < 0.0 || w.SpeedErrorTechnique > 0.3 then
              yield "Swing.SpeedErrorTechnique must be in [0, 0.3]"
          if w.SpeedErrorOffBalance < 0.0 || w.SpeedErrorOffBalance > 0.3 then
              yield "Swing.SpeedErrorOffBalance must be in [0, 0.3]"
          if w.VerticalRatio < 0.0 || w.VerticalRatio > 2.0 then
              yield "Swing.VerticalRatio must be in [0, 2]" ]

    let validateMovement (m: MovementConfig) : string list =
        [ if m.CarryEffort < 0.0 || m.CarryEffort > 1.0 then
              yield "Movement.CarryEffort must be in [0, 1]"

          if m.CarryOpenEffort < m.CarryEffort || m.CarryOpenEffort > 1.0 then
              yield "Movement.CarryOpenEffort must be in [CarryEffort, 1]"

          if m.CarryOpenRoom <= m.CloseControlDistance || m.CarryOpenRoom > 60.0<meter> then
              yield "Movement.CarryOpenRoom must be above CloseControlDistance and at most 60 m"

          for name, value in
              [ "AttackShapeEffort", m.AttackShapeEffort
                "BreakShapeEffort", m.BreakShapeEffort
                "DefendShapeEffort", m.DefendShapeEffort
                "RetreatShapeEffort", m.RetreatShapeEffort ] do
              if not (value >= 0.0 && value <= 1.0) then
                  yield $"Movement.{name} must be in [0, 1]"
          // Sprint 12 m/s is Bolt, 5 is jogging — outside not football
          if m.SprintSpeed < 5.0<meterPerSecond> || m.SprintSpeed > 12.0<meterPerSecond> then
              yield "Movement.SprintSpeed must be in [5, 12] m/s"
          if m.JogSpeed < 2.0<meterPerSecond> || m.JogSpeed > 8.0<meterPerSecond> then
              yield "Movement.JogSpeed must be in [2, 8] m/s"
          if m.WalkSpeed < 0.5<meterPerSecond> || m.WalkSpeed > 3.0<meterPerSecond> then
              yield "Movement.WalkSpeed must be in [0.5, 3] m/s"
          // Walk < Jog < Sprint is the speed invariant — otherwise gait collapses
          if m.JogSpeed >= m.SprintSpeed then
              yield "Movement.JogSpeed must be < SprintSpeed"
          if m.WalkSpeed >= m.JogSpeed then
              yield "Movement.WalkSpeed must be < JogSpeed"
          if m.SprintTau < 0.3<second> || m.SprintTau > 3.0<second> then
              yield "Movement.SprintTau must be in [0.3, 3] s"
          if m.PacePerPoint < 0.0 || m.PacePerPoint > 0.02 then
              yield "Movement.PacePerPoint must be in [0, 0.02]"
          if m.AgilityPerPoint < 0.0 || m.AgilityPerPoint > 0.02 then
              yield "Movement.AgilityPerPoint must be in [0, 0.02]"
          if m.StudFriction < 0.3 || m.StudFriction > 1.5 then
              yield "Movement.StudFriction must be in [0.3, 1.5]"
          if m.BrakeTauShare < 0.1 || m.BrakeTauShare > 1.0 then
              yield "Movement.BrakeTauShare must be in [0.1, 1]"
          if
              m.StepAcceleration < 0.0<meterPerSecondSquared>
              || m.StepAcceleration > 8.0<meterPerSecondSquared>
          then
              yield "Movement.StepAcceleration must be in [0, 8] m/s²"
          if m.BrakeStepShare < 0.0 || m.BrakeStepShare > 1.0 then
              yield "Movement.BrakeStepShare must be in [0, 1]"
          if m.SeparationRadius < 0.5<meter> || m.SeparationRadius > 5.0<meter> then
              yield "Movement.SeparationRadius must be in [0.5, 5] m"
          if
              not (
                  m.SprintTurnRate >= 0.5<radianPerSecond>
                  && m.StandingTurnRate >= m.SprintTurnRate
                  && m.StandingTurnRate <= 12.0<radianPerSecond>
              )
          then
              yield "Movement turn rates must be in [0.5, 12] rad/s, the sprinting one the slower"
          if
              not (System.Double.IsFinite(float m.TurningAcceleration))
              || m.TurningAcceleration < 1.0<radianPerSecondSquared>
              || m.TurningAcceleration > 100.0<radianPerSecondSquared>
          then
              yield "Movement.TurningAcceleration must be in [1, 100] rad/s²"
          if
              not (System.Double.IsFinite(float m.FacingIntentDistance))
              || m.FacingIntentDistance < 0.05<meter>
              || m.FacingIntentDistance > 2.0<meter>
          then
              yield "Movement.FacingIntentDistance must be finite and in [0.05, 2] metres"

          if m.JockeyDistance < m.FacingIntentDistance || m.JockeyDistance > 10.0<meter> then
              yield "Movement.JockeyDistance must be at least Movement.FacingIntentDistance and at most 10 metres"

          if
              not (System.Double.IsFinite(float m.OffBallWatchDistance))
              || m.OffBallWatchDistance < m.FacingIntentDistance
              || m.OffBallWatchDistance > 10.0<meter>
          then
              yield "Movement.OffBallWatchDistance must be finite and in [FacingIntentDistance, 10] metres"

          if
              not (System.Double.IsFinite(float m.CloseControlDistance))
              || m.CloseControlDistance <= 0.0<meter>
              || m.CloseControlDistance > 10.0<meter>
          then
              yield "Movement.CloseControlDistance must be finite and in (0, 10] m"

          if
              not (System.Double.IsFinite(float m.CloseControlSpeed))
              || m.CloseControlSpeed < 1.0<meterPerSecond>
              || m.CloseControlSpeed > m.JogSpeed
          then
              yield "Movement.CloseControlSpeed must be finite, at least 1 m/s and no faster than JogSpeed"

          if
              not (System.Double.IsFinite(float m.BackpedalSpeed))
              || m.BackpedalSpeed < 1.0<meterPerSecond>
              || m.BackpedalSpeed > m.SidestepSpeed
          then
              yield "Movement.BackpedalSpeed must be finite, at least 1 m/s and no faster than SidestepSpeed"

          if
              not (System.Double.IsFinite(float m.SidestepSpeed))
              || m.SidestepSpeed > m.SprintSpeed
          then
              yield "Movement.SidestepSpeed must be finite and no faster than SprintSpeed"
          if
              not (System.Double.IsFinite(float m.StandingHeight))
              || m.StandingHeight < 1.0<meter>
              || m.StandingHeight > 2.5<meter>
          then
              yield "Movement.StandingHeight must be finite and in [1, 2.5] metres"
          if
              not (System.Double.IsFinite(float m.JumpSpeed))
              || m.JumpSpeed < 1.0<meterPerSecond>
              || m.JumpSpeed > 5.0<meterPerSecond>
          then
              yield "Movement.JumpSpeed must be finite and in [1, 5] m/s"
          // Smoothing outside [0,1] overshoots or inverts interpolation
          if
              m.ConditionForceLoss < 0.0
              || m.ReserveForceLoss < 0.0
              || m.ConditionForceLoss + m.ReserveForceLoss > 0.7
          then
              yield "Movement.ConditionForceLoss and ReserveForceLoss must be non-negative and sum to at most 0.7"
          if m.CriticalSpeed < 2.0<meterPerSecond> || m.CriticalSpeed > 8.0<meterPerSecond> then
              yield "Movement.CriticalSpeed must be in [2, 8] m/s"
          if m.ReserveDistance < 20.0<meter> || m.ReserveDistance > 1000.0<meter> then
              yield "Movement.ReserveDistance must be in [20, 1000] m"
          if m.ReserveRefillSeconds < 1.0<second> || m.ReserveRefillSeconds > 600.0<second> then
              yield "Movement.ReserveRefillSeconds must be in [1, 600] s"
          if m.StaminaDrainGain < 0.0 || m.StaminaDrainGain > 1.5 then
              yield "Movement.StaminaDrainGain must be in [0, 1.5]"
          // ConditionDecay >0.01 would drain fully in 100s, <0 would heal while sprinting
          if m.ConditionDecayPerSecond < 0.0 || m.ConditionDecayPerSecond > 0.01 then
              yield "Movement.ConditionDecayPerSecond must be in [0, 0.01]"

          if
              m.ConditionEffortSpeed <= 0.0<meterPerSecond>
              || m.ConditionEffortSpeed > m.SprintSpeed
          then
              yield "Movement.ConditionEffortSpeed must be in (0, SprintSpeed]"

          if m.ConditionEffortExponent < 1.0 || m.ConditionEffortExponent > 4.0 then
              yield "Movement.ConditionEffortExponent must be in [1, 4]"

          if m.ConditionEffortFloor < 0.0 || m.ConditionEffortFloor > 1.0 then
              yield "Movement.ConditionEffortFloor must be in [0, 1]"
          if m.RecoveryPerSecond < 0.0 || m.RecoveryPerSecond > 0.1 then
              yield "Movement.RecoveryPerSecond must be in [0, 0.1]"
          if m.FatigueSignalCondition <= 0.0 || m.FatigueSignalCondition >= 1.0 then
              yield "Movement.FatigueSignalCondition must be in (0, 1)"
          if m.ReactiveRadius < 0.5<meter> || m.ReactiveRadius > 10.0<meter> then
              yield "Movement.ReactiveRadius must be in [0.5, 10] m"

          if m.PaceEaseDistance <= m.ReactiveRadius || m.PaceEaseDistance > 50.0<meter> then
              yield "Movement.PaceEaseDistance must be in (ReactiveRadius, 50] m"
          if m.DutyEaseDistance <= m.ReactiveRadius || m.DutyEaseDistance > 50.0<meter> then
              yield "Movement.DutyEaseDistance must be in (ReactiveRadius, 50] m"

          if m.WalkSpeed <= 0.0<meterPerSecond> || m.WalkSpeed >= m.JogSpeed then
              yield "Movement.WalkSpeed must be in (0, JogSpeed)"
          if m.SetPieceAvoidRadius < 0.5<meter> || m.SetPieceAvoidRadius > 5.0<meter> then
              yield "Movement.SetPieceAvoidRadius must be in [0.5, 5] m"

          if m.DownedBodyClearance < 0.5<meter> || m.DownedBodyClearance > 3.0<meter> then
              yield "Movement.DownedBodyClearance must be in [0.5, 3] m"

          if m.CarrierBodyClearance < 0.3<meter> || m.CarrierBodyClearance > 2.0<meter> then
              yield "Movement.CarrierBodyClearance must be in [0.3, 2] m"

          if m.SetPieceIdleSway < 0.0<meter> || m.SetPieceIdleSway > 2.0<meter> then
              yield "Movement.SetPieceIdleSway must be in [0, 2] m"

          if m.SetPieceIdlePeriod < 2.0<second> || m.SetPieceIdlePeriod > 30.0<second> then
              yield "Movement.SetPieceIdlePeriod must be in [2, 30] s"
          if m.CommittedRunDuration < 1<subtick> || m.CommittedRunDuration > 2000<subtick> then
              yield "Movement.CommittedRunDuration must be in [1, 2000] subticks" ]

    let validateContact (c: ContactConfig) : string list =
        [ if c.BodyRadiusFallback < 0.2<meter> || c.BodyRadiusFallback > 0.6<meter> then
              yield "Contact.BodyRadiusFallback must be in [0.2, 0.6] m"
          if
              not (System.Double.IsFinite c.BodyRadiusScale)
              || c.BodyRadiusScale < 0.2
              || c.BodyRadiusScale > 0.8
          then
              yield "Contact.BodyRadiusScale must be finite and in [0.2, 0.8]"
          if
              not (System.Double.IsFinite c.CapsuleLowerHeightRatio)
              || not (System.Double.IsFinite c.CapsuleUpperHeightRatio)
              || c.CapsuleLowerHeightRatio < 0.0
              || c.CapsuleUpperHeightRatio > 1.0
              || c.CapsuleLowerHeightRatio >= c.CapsuleUpperHeightRatio
          then
              yield "Contact capsule height ratios must be finite, ordered and within [0, 1]"
          if c.HeadRadius <= 0.0<meter> || c.HeadRadius > 0.3<meter> then
              yield "Contact.HeadRadius must be in (0, 0.3] m"
          if c.LegRadius <= 0.0<meter> || c.LegRadius > 0.3<meter> then
              yield "Contact.LegRadius must be in (0, 0.3] m"
          if c.FootRadius <= 0.0<meter> || c.FootRadius > 0.3<meter> then
              yield "Contact.FootRadius must be in (0, 0.3] m"
          if c.StrikeSeparation < 0<subtick> || c.StrikeSeparation > 20<subtick> then
              yield "Contact.StrikeSeparation must be in [0, 20] subticks"
          if c.HandRadius <= 0.0<meter> || c.HandRadius > 0.25<meter> then
              yield "Contact.HandRadius must be in (0, 0.25] m"
          if
              not (System.Double.IsFinite(float c.FallbackMass))
              || c.FallbackMass < 40.0<kilogram>
              || c.FallbackMass > 150.0<kilogram>
          then
              yield "Contact.FallbackMass must be finite and in [40, 150] kg"
          if
              not (System.Double.IsFinite(float c.BallMass))
              || c.BallMass < 0.2<kilogram>
              || c.BallMass > 0.6<kilogram>
          then
              yield "Contact.BallMass must be finite and in [0.2, 0.6] kg"
          if
              not (System.Double.IsFinite c.BodyRestitution)
              || c.BodyRestitution < 0.0
              || c.BodyRestitution > 0.2
          then
              yield "Contact.BodyRestitution must be finite and in [0, 0.2]"
          if
              not (System.Double.IsFinite c.BodyFriction)
              || c.BodyFriction < 0.0
              || c.BodyFriction > 1.0
          then
              yield "Contact.BodyFriction must be finite and in [0, 1]"
          for name, surface in
              [ "BallFoot", c.BallFoot
                "BallLeg", c.BallLeg
                "BallTorso", c.BallTorso
                "BallHead", c.BallHead ] do
              if
                  not (System.Double.IsFinite surface.Restitution)
                  || surface.Restitution < 0.0
                  || surface.Restitution > 1.0
              then
                  yield $"Contact.{name}.Restitution must be finite and in [0, 1]"

              if
                  not (System.Double.IsFinite surface.Friction)
                  || surface.Friction < 0.0
                  || surface.Friction > 1.5
              then
                  yield $"Contact.{name}.Friction must be finite and in [0, 1.5]"

              if
                  not (System.Double.IsFinite(float surface.MaxGive))
                  || surface.MaxGive < 0.0<meterPerSecond>
                  || surface.MaxGive > 15.0<meterPerSecond>
              then
                  yield $"Contact.{name}.MaxGive must be finite and in [0, 15] m/s"

          if
              not (System.Double.IsFinite(float c.BallControlSpeed))
              || c.BallControlSpeed < 0.0<meterPerSecond>
              || c.BallControlSpeed > 8.0<meterPerSecond>
          then
              yield "Contact.BallControlSpeed must be finite and in [0, 8] m/s"
          if
              not (System.Double.IsFinite(float c.ShotCushionSpeed))
              || c.ShotCushionSpeed < c.BallControlSpeed
              || c.ShotCushionSpeed > 40.0<meterPerSecond>
          then
              yield "Contact.ShotCushionSpeed must be finite and in [BallControlSpeed, 40] m/s"
          if
              not (System.Double.IsFinite c.ShotBlockRestitution)
              || c.ShotBlockRestitution < 0.0
              || c.ShotBlockRestitution > 1.0
          then
              yield "Contact.ShotBlockRestitution must be finite and in [0, 1]"

          if c.OwnGoalTrapRange < 0.0<meter> || c.OwnGoalTrapRange > 52.5<meter> then
              yield "Contact.OwnGoalTrapRange must be in [0, 52.5] m"
          if c.TrapMiss < 0.0 || c.TrapMiss > 1.0 then
              yield "Contact.TrapMiss must be in [0, 1]"
          if c.OffBalanceTrapMiss < 1.0 || c.OffBalanceTrapMiss > 4.0 then
              yield "Contact.OffBalanceTrapMiss must be in [1, 4]"
          if
              not (System.Double.IsFinite c.SupportedInverseMassScale)
              || c.SupportedInverseMassScale < 0.05
              || c.SupportedInverseMassScale > 1.0
          then
              yield "Contact.SupportedInverseMassScale must be finite and in [0.05, 1]"
          if
              not (System.Double.IsFinite c.AirborneInverseMassScale)
              || c.AirborneInverseMassScale < 0.5
              || c.AirborneInverseMassScale > 2.0
          then
              yield "Contact.AirborneInverseMassScale must be finite and in [0.5, 2]"
          if
              not (System.Double.IsFinite c.StabilityRecoveryPerSecond)
              || c.StabilityRecoveryPerSecond < 0.0
              || c.StabilityRecoveryPerSecond > 5.0
          then
              yield "Contact.StabilityRecoveryPerSecond must be finite and in [0, 5]"
          if
              not (System.Double.IsFinite c.ComHeightShare)
              || c.ComHeightShare < 0.3
              || c.ComHeightShare > 0.8
          then
              yield "Contact.ComHeightShare must be finite and in [0.3, 0.8]"
          if
              not (System.Double.IsFinite c.ComPushShare)
              || c.ComPushShare <= 0.0
              || c.ComPushShare > 1.0
          then
              yield "Contact.ComPushShare must be finite and in (0, 1]"
          if
              not (System.Double.IsFinite(float c.SupportBase))
              || c.SupportBase <= 0.0<meter>
              || c.SupportBase > 1.0<meter>
          then
              yield "Contact.SupportBase must be finite and in (0, 1] m"
          if
              not (System.Double.IsFinite c.RunningBaseShare)
              || c.RunningBaseShare <= 0.0
              || c.RunningBaseShare > 1.0
          then
              yield "Contact.RunningBaseShare must be finite and in (0, 1]"
          if
              not (System.Double.IsFinite(float c.SingleSupportSpeed))
              || c.SingleSupportSpeed <= 0.0<meterPerSecond>
          then
              yield "Contact.SingleSupportSpeed must be finite and positive"
          if
              not (System.Double.IsFinite(float c.StepReach))
              || c.StepReach < 0.0<meter>
              || c.StepReach > 1.5<meter>
          then
              yield "Contact.StepReach must be finite and in [0, 1.5] m"
          if
              not (System.Double.IsFinite c.RecoverStabilityThreshold)
              || c.RecoverStabilityThreshold <= 0.0
              || c.RecoverStabilityThreshold > 1.0
          then
              yield "Contact.RecoverStabilityThreshold must be finite and in (0, 1]"
          if
              not (System.Double.IsFinite c.StaggerAccelerationScale)
              || c.StaggerAccelerationScale < 0.0
              || c.StaggerAccelerationScale > 1.0
          then
              yield "Contact.StaggerAccelerationScale must be finite and in [0, 1]"
          if
              not (System.Double.IsFinite c.FallingAccelerationScale)
              || c.FallingAccelerationScale < 0.0
              || c.FallingAccelerationScale > 1.0
          then
              yield "Contact.FallingAccelerationScale must be finite and in [0, 1]"

          if c.FallToGroundSeconds <= 0.0<second> || c.FallToGroundSeconds > 2.0<second> then
              yield "Contact.FallToGroundSeconds must be in (0, 2] s"

          if
              c.GroundSecondsMin < 0.0<second>
              || c.GroundSecondsMax < c.GroundSecondsMin
              || c.GroundSecondsMax > 10.0<second>
          then
              yield "Contact.GroundSecondsMin/Max must satisfy 0 <= min <= max <= 10 s"

          if
              c.GroundRecklessExtra < 0.0<second>
              || c.GroundExcessiveExtra < c.GroundRecklessExtra
          then
              yield "Contact.GroundRecklessExtra must be >= 0 and GroundExcessiveExtra >= it"

          if c.GetUpSeconds <= 0.0<second> || c.GetUpSeconds > 5.0<second> then
              yield "Contact.GetUpSeconds must be in (0, 5] s"

          if c.StaggerSeconds <= 0.0<second> || c.StaggerSeconds > 3.0<second> then
              yield "Contact.StaggerSeconds must be in (0, 3] s"

          if not (c.FallInjuryPerEnergy >= 0.0 && c.FallInjuryPerEnergy <= 1.0) then
              yield "Contact.FallInjuryPerEnergy must be in [0, 1]"

          if not (c.FallInjurySevereShare >= 0.0 && c.FallInjurySevereShare <= 1.0) then
              yield "Contact.FallInjurySevereShare must be in [0, 1]"
          if
              not (System.Double.IsFinite c.PositionCorrectionPercent)
              || c.PositionCorrectionPercent < 0.0
              || c.PositionCorrectionPercent > 0.8
          then
              yield "Contact.PositionCorrectionPercent must be finite and in [0, 0.8]"
          if
              c.MaximumPositionCorrection <= 0.0<meter>
              || c.MaximumPositionCorrection > 0.05<meter>
          then
              yield "Contact.MaximumPositionCorrection must be in (0, 0.05] m"
          if c.VelocitySlop < 0.0<meterPerSecond> || c.VelocitySlop > 0.5<meterPerSecond> then
              yield "Contact.VelocitySlop must be in [0, 0.5] m/s"
          if
              not (System.Double.IsFinite c.ToiTolerance)
              || c.ToiTolerance <= 0.0
              || c.ToiTolerance > 0.001
          then
              yield "Contact.ToiTolerance must be finite and in (0, 0.001]"
          if
              not (System.Double.IsFinite c.SimultaneousTolerance)
              || c.SimultaneousTolerance <= 0.0
              || c.SimultaneousTolerance > 0.01
          then
              yield "Contact.SimultaneousTolerance must be finite and in (0, 0.01]"
          if c.MaximumImpactIterations < 1 || c.MaximumImpactIterations > 64 then
              yield "Contact.MaximumImpactIterations must be in [1, 64]"
          if c.CurvedPathSegments < 1 || c.CurvedPathSegments > 16 then
              yield "Contact.CurvedPathSegments must be in [1, 16]" ]

    let validateKeeper (k: KeeperConfig) : string list =
        [ for name, value, minimum, maximum in
              [ "ReactionBase", float k.ReactionBase, 0.05, 1.0
                "ReactionSkill", float k.ReactionSkill, 0.0, float k.ReactionBase
                "ArmReach", float k.ArmReach, 0.3, 1.2
                "BodyBlockHalfWidth", float k.BodyBlockHalfWidth, 0.1, 1.0
                "SmotherReach", float k.SmotherReach, 0.0, 3.0
                "LooseBallGatherSpeed", float k.LooseBallGatherSpeed, 0.0, 30.0
                "DiveSetup", float k.DiveSetup, 0.0, 0.5
                "DiveSpeed", float k.DiveSpeed, 0.5, 8.0
                "MaxDive", float k.MaxDive, 0.0, 2.5
                "HandRadius", float k.HandRadius, 0.05, 0.3
                "PushOffError", k.PushOffError, 0.0, 0.3
                "StepSpeed", float k.StepSpeed, 0.0, 6.0
                "GoalboundDistance", float k.GoalboundDistance, 0.0, 60.0
                "HandCorrection", float k.HandCorrection, 0.05, 10.0
                "CatchSpeed", float k.CatchSpeed, 0.0, 45.0
                "ParryRestitution", k.ParryRestitution, 0.0, 1.0
                "ParryTurnAtStretch", k.ParryTurnAtStretch, 0.0, 1.2
                "HoldSeconds", float k.HoldSeconds, 0.0, 6.0 ] do
              if not (System.Double.IsFinite value) || value < minimum || value > maximum then
                  yield $"Keeper.{name} must be finite and in [{minimum}, {maximum}]"
          if k.HandWindow < 0<subtick> || k.HandWindow > 10<subtick> then
              yield "Keeper.HandWindow must be in [0, 10] subticks" ]

    let validateContactAction (c: ContactActionConfig) : string list =
        let durations =
            [ c.ContainPreparation
              c.ShieldPreparation
              c.ShoulderPreparation
              c.StandingTacklePreparation
              c.SlidingTacklePreparation
              c.TrapPreparation
              c.StrikePreparation
              c.HeaderPreparation ]

        [ if
              durations
              |> List.exists (fun duration -> duration < 1<subtick> || duration > 80<subtick>)
          then
              yield "ContactAction preparation durations must be in [1, 80] subticks"
          if c.RecoveryDuration < 1<subtick> || c.RecoveryDuration > 400<subtick> then
              yield "ContactAction.RecoveryDuration must be in [1, 400] subticks"

          if c.SlideGroundDuration < 1<subtick> || c.SlideGroundDuration > 400<subtick> then
              yield "ContactAction.SlideGroundDuration must be in [1, 400] subticks"
          if c.CommittedDuration < 1<subtick> || c.CommittedDuration > 80<subtick> then
              yield "ContactAction.CommittedDuration must be in [1, 80] subticks"
          if c.TrapHoldLimit < c.CommittedDuration || c.TrapHoldLimit > 200<subtick> then
              yield "ContactAction.TrapHoldLimit must be in [CommittedDuration, 200] subticks"
          if c.FootReach <= 0.0<meter> || c.FootReach > 1.2<meter> then
              yield "ContactAction.FootReach must be in (0, 1.2] m"
          if c.SlidingReach <= c.FootReach || c.SlidingReach > 2.5<meter> then
              yield "ContactAction.SlidingReach must exceed FootReach and be at most 2.5 m"
          if
              c.ReceptionTargetTolerance < 0.0<meter>
              || c.ReceptionTargetTolerance > 5.0<meter>
          then
              yield "ContactAction.ReceptionTargetTolerance must be in [0, 5] m"
          if c.TackleBodyClearance < 0.0<meter> || c.TackleBodyClearance > 1.0<meter> then
              yield "ContactAction.TackleBodyClearance must be in [0, 1] m"
          if c.LooseTouchDistance < 0.0<meter> || c.LooseTouchDistance > 2.0<meter> then
              yield "ContactAction.LooseTouchDistance must be in [0, 2] m"
          if
              c.RunningCarrierSpeed < 0.0<meterPerSecond>
              || c.RunningCarrierSpeed > 10.0<meterPerSecond>
          then
              yield "ContactAction.RunningCarrierSpeed must be in [0, 10] m/s"
          if not (c.BehindCarrierCosine >= 0.0 && c.BehindCarrierCosine <= 1.0) then
              yield "ContactAction.BehindCarrierCosine must be in [0, 1]"
          if c.HeadReach <= 0.0<meter> || c.HeadReach > 1.0<meter> then
              yield "ContactAction.HeadReach must be in (0, 1] m"
          if
              not (System.Double.IsFinite(float c.MaximumReorientation))
              || c.MaximumReorientation < 0.0<radian>
              || c.MaximumReorientation > 3.1416<radian>
          then
              yield "ContactAction.MaximumReorientation must be finite and in [0, pi]"
          if c.ExecutionErrorScale < 0.0<meter> || c.ExecutionErrorScale > 0.5<meter> then
              yield "ContactAction.ExecutionErrorScale must be in [0, 0.5] m"
          if c.MaximumExecutionError < 0.0<meter> || c.MaximumExecutionError > 1.0<meter> then
              yield "ContactAction.MaximumExecutionError must be in [0, 1] m"
          if
              c.NewImpactThreshold < 0.0<meterPerSecond>
              || c.NewImpactThreshold > 5.0<meterPerSecond>
          then
              yield "ContactAction.NewImpactThreshold must be in [0, 5] m/s"
          if
              c.CarelessRelativeSpeed <= 0.0<meterPerSecond>
              || c.RecklessRelativeSpeed <= c.CarelessRelativeSpeed
              || c.ExcessiveRelativeSpeed <= c.RecklessRelativeSpeed
          then
              yield "ContactAction foul speed thresholds must be positive and strictly ordered"
          if
              c.TripCarelessSpeed < 0.0<meterPerSecond>
              || c.TripCarelessSpeed > c.CarelessRelativeSpeed
          then
              yield "ContactAction.TripCarelessSpeed must be in [0, CarelessRelativeSpeed]"
          if
              c.DangerousBallFirstSpeed < c.RecklessRelativeSpeed
              || c.DangerousBallFirstSpeed > c.ExcessiveRelativeSpeed
          then
              yield "ContactAction.DangerousBallFirstSpeed must be between reckless and excessive thresholds"
          if
              c.ChargeCarelessSpeed <= 0.0<meterPerSecond>
              || c.ChargeCarelessSpeed > c.RecklessRelativeSpeed
          then
              yield "ContactAction.ChargeCarelessSpeed must be positive and not above the reckless threshold"
          for name, value, minimum, maximum in
              [ "BlockReactionBase", float c.BlockReactionBase, 0.0, 1.0
                "BlockReactionSkill", float c.BlockReactionSkill, 0.0, 1.0
                "BlockReach", float c.BlockReach, 0.0, 2.0
                "BlockHeight", float c.BlockHeight, 0.0, 2.5
                "BlockError", float c.BlockError, 0.0, 1.0
                "BlockLookahead", float c.BlockLookahead, 0.0, 2.0 ] do
              if not (System.Double.IsFinite value) || value < minimum || value > maximum then
                  yield $"ContactAction.{name} must be finite and in [{minimum}, {maximum}]"
          if c.BlockReactionSkill > c.BlockReactionBase then
              yield "ContactAction.BlockReactionSkill must not exceed BlockReactionBase"
          if c.BlockWindow < 0<subtick> || c.BlockWindow > 10<subtick> then
              yield "ContactAction.BlockWindow must be in [0, 10] subticks" ]

    let validateAerial (a: AerialConfig) : string list =
        let positive (name: string) (value: float) (maximum: float) =
            if not (System.Double.IsFinite value) || value <= 0.0 || value > maximum then
                Some $"Aerial.{name} must be finite and in (0, {maximum}]"
            else
                None

        let probability (name: string) (value: float) =
            if not (System.Double.IsFinite value) || value < 0.0 || value > 1.0 then
                Some $"Aerial.{name} must be finite and in [0, 1]"
            else
                None

        let ordered (name: string) (low: float) (high: float) =
            if low > high then
                Some $"Aerial.{name} low bound must not exceed the high bound"
            else
                None

        [ positive "HeadReach" (float a.HeadReach) 1.0
          positive "JumpReachBase" (float a.JumpReachBase) 1.0
          positive "JumpReachGain" (float a.JumpReachGain) 1.0
          positive "AerialPaceBase" (float a.AerialPaceBase) 15.0
          positive "AerialPaceGain" (float a.AerialPaceGain) 15.0
          positive "PredictionHorizon" (float a.PredictionHorizon) 3.0
          positive "ReadHorizon" (float a.ReadHorizon) 8.0
          positive "ReadHeight" (float a.ReadHeight) 4.0
          probability "ClaimRunShare" a.ClaimRunShare
          positive "ContestRadius" (float a.ContestRadius) 30.0
          positive "ContestWindow" (float a.ContestWindow) 1.0
          positive "KeeperClaimNoise" a.KeeperClaimNoise 50.0
          positive "JumpTimingError" (float a.JumpTimingError) 0.5
          positive "StrengthSeconds" (float a.StrengthSeconds) 0.5
          positive "RunUpSeconds" (float a.RunUpSeconds) 0.5
          positive "RunUpFullPace" (float a.RunUpFullPace) 12.0
          positive "ReachSecondsMax" (float a.ReachSecondsMax) 0.5
          positive "HeaderShotRange" (float a.HeaderShotRange) 30.0
          positive "HeaderGoalVisibleY" (float a.HeaderGoalVisibleY) 20.0
          positive "HeaderErrorBase" a.HeaderErrorBase 1.0
          positive "HeaderErrorSkill" a.HeaderErrorSkill 1.0
          positive "HeaderSpeedBase" (float a.HeaderSpeedBase) 40.0
          positive "HeaderSpeedHeading" (float a.HeaderSpeedHeading) 40.0
          positive "FlickDistance" (float a.FlickDistance) (float Pitch.HalfLength)
          positive "KnockDownDistance" (float a.KnockDownDistance) (float Pitch.PenaltyAreaDepth)
          positive "KnockDownSpeed" (float a.KnockDownSpeed) (float a.HeaderPassSpeedMax)
          probability "HeadBandLowRatio" a.HeadBandLowRatio
          probability "JumpCommitRatio" a.JumpCommitRatio
          probability "KeeperCatchChance" a.KeeperCatchChance
          probability "AerialFoulChance" a.AerialFoulChance
          probability "AerialFoulRecklessShare" a.AerialFoulRecklessShare
          probability "HeaderIncomingShare" a.HeaderIncomingShare
          positive "ClearanceTurnError" a.ClearanceTurnError 5.0
          positive "ClearanceErrorBase" a.ClearanceErrorBase 5.0
          positive "HeaderTurnError" a.HeaderTurnError 5.0
          positive "HeaderContestError" a.HeaderContestError 5.0
          ordered "HeaderAimHeight" (float a.HeaderAimHeightLow) (float a.HeaderAimHeightHigh)
          ordered "ClearanceDistance" (float a.ClearanceMinDistance) (float a.ClearanceMaxDistance)
          ordered "ClearanceArrival" (float a.ClearanceArrivalMin) (float a.ClearanceArrivalMax)
          ordered "ClearanceSpeed" (float a.ClearanceSpeedMin) (float a.ClearanceSpeedMax)
          ordered "HeaderPassDistance" (float a.HeaderPassMinDistance) (float a.HeaderPassMaxDistance)
          ordered "HeaderPassSpeed" (float a.HeaderPassSpeedMin) (float a.HeaderPassSpeedMax)
          if
              not (System.Double.IsFinite(float a.OwnBoxSetSeconds))
              || a.OwnBoxSetSeconds < 0.0<second>
              || a.OwnBoxSetSeconds > 1.0<second>
              || not (System.Double.IsFinite(float a.OwnHalfSetSeconds))
              || a.OwnHalfSetSeconds < 0.0<second>
              || a.OwnHalfSetSeconds > 1.0<second>
          then
              Some "Aerial.OwnBoxSetSeconds and OwnHalfSetSeconds must be finite and in [0, 1] s"
          if
              not (System.Double.IsFinite a.KeeperClaimFloor)
              || a.KeeperClaimFloor < 0.0
              || a.KeeperClaimFloor > 100.0
          then
              Some "Aerial.KeeperClaimFloor must be finite and in [0, 100]"
          if float a.HeaderAimHeightHigh > float Pitch.GoalHeight then
              Some "Aerial.HeaderAimHeightHigh must stay under the crossbar" ]
        |> List.choose id

    let validateActions (a: ActionsConfig) : string list =
        [ if a.PassBaseQuality < 0.0 || a.PassBaseQuality > 1.0 then
              yield "Actions.PassBaseQuality must be in [0, 1]"
          // >0.1 per meter would make 10m pass impossible
          if a.PassDistancePenaltyPerMeter < 0.0 || a.PassDistancePenaltyPerMeter > 0.1 then
              yield "Actions.PassDistancePenaltyPerMeter must be in [0, 0.1]"
          if a.PassLongThreshold < 5.0<meter> || a.PassLongThreshold > 50.0<meter> then
              yield "Actions.PassLongThreshold must be in [5, 50] m"
          if
              not (System.Double.IsFinite(float a.MaxPassExecutionDistance))
              || a.MaxPassExecutionDistance <= 0.0<meter>
          then
              yield "Actions.MaxPassExecutionDistance must be finite and positive"

          if
              not (System.Double.IsFinite(float a.PassOwnGoalAreaOverrun))
              || a.PassOwnGoalAreaOverrun < 0.0<meter>
          then
              yield "Actions.PassOwnGoalAreaOverrun must be finite and non-negative"

          if not (a.PassOwnLineOverrun >= 0.0<meter> && a.PassOwnLineOverrun <= 50.0<meter>) then
              yield "Actions.PassOwnLineOverrun must be in [0, 50] m"

          if not (a.BackPassPostMargin >= 0.0<meter> && a.BackPassPostMargin <= 10.0<meter>) then
              yield "Actions.BackPassPostMargin must be in [0, 10] m"

          if
              not (
                  a.ClearBehindDistance >= 0.0<meter>
                  && a.ClearBehindDistance <= Pitch.PenaltyAreaDepth
              )
          then
              yield "Actions.ClearBehindDistance must be in [0, penalty area depth]"

          if not (a.ClearBehindOvershoot > 0.0<meter> && a.ClearBehindOvershoot <= 30.0<meter>) then
              yield "Actions.ClearBehindOvershoot must be in (0, 30] m"

          if
              a.LoftedPassMinDistance <= 0.0<meter>
              || a.LoftedPassDistance < a.LoftedPassMinDistance
              || a.LoftedPassDistance > a.MaxPassExecutionDistance
          then
              yield "Actions.LoftedPassMinDistance/LoftedPassDistance must satisfy 0 < min <= distance <= max pass"

          for name, value, high in
              [ "ThroughBallBand", a.ThroughBallBand, 15.0<meter>
                "ThroughBallDepth", a.ThroughBallDepth, 30.0<meter>
                "ThroughBallKeeperGap", a.ThroughBallKeeperGap, 40.0<meter>
                "ThroughBallMinRun", a.ThroughBallMinRun, 20.0<meter> ] do
              if value < 0.0<meter> || value > high then
                  yield $"Actions.{name} must be in [0, {float high}] m"

          if
              a.FootClearanceMinDistance <= 0.0<meter>
              || a.FootClearanceMaxDistance < a.FootClearanceMinDistance
              || a.FootClearanceMaxDistance > 100.0<meter>
          then
              yield "Actions.FootClearanceMinDistance/MaxDistance must satisfy 0 < min <= max <= 100 m"

          if
              a.FootClearanceLateralShift < 0.0<meter>
              || a.FootClearanceLateralShift > 34.0<meter>
          then
              yield "Actions.FootClearanceLateralShift must be in [0, 34] m"

          if
              a.FootClearanceArrivalMin < 0.0<meter>
              || a.FootClearanceArrivalMax < a.FootClearanceArrivalMin
              || a.FootClearanceArrivalMax > 5.0<meter>
          then
              yield "Actions.FootClearanceArrivalMin/Max must satisfy 0 <= min <= max <= 5 m"

          if
              a.FootClearanceSpeedMin <= 0.0<meterPerSecond>
              || a.FootClearanceSpeedMax < a.FootClearanceSpeedMin
              || a.FootClearanceSpeedMax > 40.0<meterPerSecond>
          then
              yield "Actions.FootClearanceSpeedMin/Max must satisfy 0 < min <= max <= 40 m/s"

          if
              a.FirstTimeClearanceRange < 0.0<meter>
              || a.FirstTimeClearanceRange > 40.0<meter>
          then
              yield "Actions.FirstTimeClearanceRange must be in [0, 40] m"

          if
              a.FirstTimeClearancePressure < 0.0<meter>
              || a.FirstTimeClearancePressure > 10.0<meter>
          then
              yield "Actions.FirstTimeClearancePressure must be in [0, 10] m"

          for name, value in
              [ "FirstTimeClearanceErrorBase", a.FirstTimeClearanceErrorBase
                "FirstTimeClearanceErrorSkill", a.FirstTimeClearanceErrorSkill
                "FirstTimeClearanceTurnError", a.FirstTimeClearanceTurnError ] do
              if not (System.Double.IsFinite value) || value < 0.0 || value > 3.0 then
                  yield $"Actions.{name} must be finite and in [0, 3]"

          if a.LoftedPassLaneRadius < 0.0<meter> || a.LoftedPassLaneRadius > 5.0<meter> then
              yield "Actions.LoftedPassLaneRadius must be in [0, 5] m"

          if
              a.LoftedPassSpeedMin <= 0.0<meterPerSecond>
              || a.LoftedPassSpeedMax < a.LoftedPassSpeedMin
              || a.LoftedPassSpeedMax > 40.0<meterPerSecond>
          then
              yield "Actions.LoftedPassSpeedMin/Max must satisfy 0 < min <= max <= 40 m/s"

          if a.LoftedPassContestSteps < 0 || a.LoftedPassContestSteps > 200 then
              yield "Actions.LoftedPassContestSteps must be in [0, 200]"

          if a.LoftedPassArrivalHeight < 0.0<meter> || a.LoftedPassArrivalHeight > 2.5<meter> then
              yield "Actions.LoftedPassArrivalHeight must be in [0, 2.5] m"
          if a.PassVisionWeight < 0.0 || a.PassVisionWeight > 1.0 then
              yield "Actions.PassVisionWeight must be in [0, 1]"
          if a.PassTechnicalWeight < 0.0 || a.PassTechnicalWeight > 1.0 then
              yield "Actions.PassTechnicalWeight must be in [0, 1]"
          if a.PassJitterBase < 0.0 || a.PassJitterBase > 1.0 then
              yield "Actions.PassJitterBase must be in [0, 1]"
          if
              a.PassArrivalSpeed < 1.0<meterPerSecond>
              || a.PassArrivalSpeed > 20.0<meterPerSecond>
          then
              yield "Actions.PassArrivalSpeed must be in [1, 20] m/s"
          // AngleSpread >2 rad would wrap around, <0 would invert
          for name, value, maximum in
              [ "ShotErrorBase", a.ShotErrorBase, 0.5
                "ShotErrorSkill", a.ShotErrorSkill, 0.5
                "ShotVerticalErrorRatio", a.ShotVerticalErrorRatio, 2.0
                "ShotPostMargin", float a.ShotPostMargin, float Pitch.GoalHalfWidth ] do
              if not (System.Double.IsFinite value) || value < 0.0 || value > maximum then
                  yield $"Actions.{name} must be finite and in [0, {maximum}]"
          // Beyond ~12 rev/s no foot can spin a ball; above that the curl would be fiction.
          if
              not (System.Double.IsFinite(float a.ShotCurlSpin))
              || a.ShotCurlSpin < 0.0<radianPerSecond>
              || a.ShotCurlSpin > 75.0<radianPerSecond>
          then
              yield "Actions.ShotCurlSpin must be in [0, 75] rad/s"
          // The fastest strikes on record are ~38 m/s; a slower base than a jog could not reach goal from range.
          if
              not (System.Double.IsFinite(float a.ShotSpeedBase))
              || a.ShotSpeedBase < 8.0<meterPerSecond>
              || a.ShotSpeedBase > 38.0<meterPerSecond>
          then
              yield "Actions.ShotSpeedBase must be in [8, 38] m/s"
          if
              not (System.Double.IsFinite(float a.ShotSpeedStrength))
              || a.ShotSpeedStrength < 0.0<meterPerSecond>
              || a.ShotSpeedStrength > 15.0<meterPerSecond>
          then
              yield "Actions.ShotSpeedStrength must be in [0, 15] m/s"
          if
              not (System.Double.IsFinite a.ShotPlacementSpeedCost)
              || a.ShotPlacementSpeedCost < 0.0
              || a.ShotPlacementSpeedCost > 0.8
          then
              yield "Actions.ShotPlacementSpeedCost must be in [0, 0.8]"

          if
              a.ShotSideFootDistance <= 0.0<meter>
              || a.ShotInstepDistance <= a.ShotSideFootDistance
          then
              yield "Actions.ShotSideFootDistance must be > 0 and below Actions.ShotInstepDistance"

          if
              a.ShotPlacementFloor < 0.0
              || a.ShotPlacementFloor > 1.0
              || a.ShotRangePlacementFloor < 0.0
              || a.ShotRangePlacementFloor > 1.0
          then
              yield "Actions.ShotPlacementFloor and Actions.ShotRangePlacementFloor must be in [0, 1]"

          if
              not (System.Double.IsFinite a.ShotPressureError)
              || a.ShotPressureError < 0.0
              || a.ShotPressureError > 1.0
          then
              yield "Actions.ShotPressureError must be in [0, 1]"
          if not (a.ShotRangeError >= 0.0 && a.ShotRangeError <= 10.0) then
              yield "Actions.ShotRangeError must be in [0, 10]"
          for name, value, minimum, maximum in
              [ "ShotMisHitBase", a.ShotMisHitBase, 0.0, 1.0
                "ShotMisHitSkill", a.ShotMisHitSkill, 0.0, 1.0
                "ShotMisHitPressure", a.ShotMisHitPressure, 0.0, 1.0
                "ShotMisHitSpread", a.ShotMisHitSpread, 1.0, 10.0
                "ShotMisHitPace", a.ShotMisHitPace, 0.2, 1.0
                "ShotMisHitLift", a.ShotMisHitLift, 0.0, 0.5 ] do
              if not (System.Double.IsFinite value) || value < minimum || value > maximum then
                  yield $"Actions.{name} must be finite and in [{minimum}, {maximum}]"
          if
              not (System.Double.IsFinite(float a.CrossArrivalHeight))
              || a.CrossArrivalHeight < 0.0<meter>
              || a.CrossArrivalHeight > 2.2<meter>
          then
              yield "Actions.CrossArrivalHeight must be in [0, 2.2] m"
          if a.CrossMinWidth < 0.0<meter> || a.CrossMinWidth > 34.0<meter> then
              yield "Actions.CrossMinWidth must be in [0, 34] m"
          if a.CrossMaxDepth < 5.0<meter> || a.CrossMaxDepth > 52.5<meter> then
              yield "Actions.CrossMaxDepth must be in [5, 52.5] m"
          if
              a.CrossZoneNear < 0.0<meter>
              || a.CrossZoneFar < a.CrossZoneNear
              || a.CrossZoneFar > 20.0<meter>
          then
              yield "Actions.CrossZoneNear/Far must be a band inside [0, 20] m"
          if a.CrossZoneHalfWidth < 0.0<meter> || a.CrossZoneHalfWidth > 20.0<meter> then
              yield "Actions.CrossZoneHalfWidth must be in [0, 20] m"
          if a.CrossTargetSkillWeight < 0.0<meter> || a.CrossTargetSkillWeight > 20.0<meter> then
              yield "Actions.CrossTargetSkillWeight must be in [0, 20] m"
          if a.CrossQualitySkillGain < 0.0 || a.CrossQualitySkillGain > 0.05 then
              yield "Actions.CrossQualitySkillGain must be in [0, 0.05]"
          if a.CrossQualityBonus < -1.0 || a.CrossQualityBonus > 1.0 then
              yield "Actions.CrossQualityBonus must be in [-1, 1]"
          if
              a.CrossSpeedBase < 0.0<meterPerSecond>
              || a.CrossSpeedPerMeter < 0.0
              || a.CrossSpeedPerMeter > 2.0
              || a.CrossSpeedMin <= 0.0<meterPerSecond>
              || a.CrossSpeedMax < a.CrossSpeedMin
              || a.CrossSpeedMax > 40.0<meterPerSecond>
          then
              yield "Actions.CrossSpeed must be a band inside (0, 40] m/s with a non-negative base and gain below 2"
          if
              a.CrossBackspin < 0.0<radianPerSecond>
              || a.CrossBackspin > 20.0<radianPerSecond>
              || abs a.CrossSideSpinPerMeter > 1.0
          then
              yield "Actions.CrossBackspin must be in [0, 20] rad/s and CrossSideSpinPerMeter within 1"
          if a.CrossTargetRadius < 1.0<meter> || a.CrossTargetRadius > 30.0<meter> then
              yield "Actions.CrossTargetRadius must be in [1, 30] m"
          if
              a.GkDistributionPressureRadius < 1.0<meter>
              || a.GkDistributionPressureRadius > 30.0<meter>
          then
              yield "Actions.GkDistributionPressureRadius must be in [1, 30] m"
          if a.DribbleBaseSuccess < 0.0 || a.DribbleBaseSuccess > 1.0 then
              yield "Actions.DribbleBaseSuccess must be in [0, 1]"
          if a.TackleBaseSuccess < 0.0 || a.TackleBaseSuccess > 1.0 then
              yield "Actions.TackleBaseSuccess must be in [0, 1]"
          // Temperature 0 would div/0, >5 flattens decisions to random
          if a.DecisionSoftmaxTemperature < 0.1 || a.DecisionSoftmaxTemperature > 5.0 then
              yield "Actions.DecisionSoftmaxTemperature must be in [0.1, 5]"
          if a.PerceptionConeAngle < 0.0 || a.PerceptionConeAngle > 6.2832 then
              yield "Actions.PerceptionConeAngle must be in [0, 2 pi]"
          if a.LaneClearBlockRadius < 0.5<meter> || a.LaneClearBlockRadius > 10.0<meter> then
              yield "Actions.LaneClearBlockRadius must be in [0.5, 10] m"
          if a.CognitiveFatigueMidpoint <= 0.0 || a.CognitiveFatigueMidpoint >= 1.0 then
              yield "Actions.CognitiveFatigueMidpoint must be in (0, 1)"
          if a.CognitiveFatigueSteepness < 0.1 || a.CognitiveFatigueSteepness > 10.0 then
              yield "Actions.CognitiveFatigueSteepness must be in [0.1, 10]"
          if a.CognitiveFatigueFloor < 0.0 || a.CognitiveFatigueFloor > 1.0 then
              yield "Actions.CognitiveFatigueFloor must be in [0, 1]"
          if a.MemoryPassFailWeight < 0.0 || a.MemoryPassFailWeight > 1.0 then
              yield "Actions.MemoryPassFailWeight must be in [0, 1]"
          if a.MemoryDuelWeight < 0.0 || a.MemoryDuelWeight > 1.0 then
              yield "Actions.MemoryDuelWeight must be in [0, 1]"
          // Decay >1 would amplify memory, <0 would invert
          if a.MemoryMentalDecay < 0.0 || a.MemoryMentalDecay > 1.0 then
              yield "Actions.MemoryMentalDecay must be in [0, 1]"
          if a.ReflexDecisionRadius <= 0.0<meter> then
              yield "Actions.ReflexDecisionRadius must be positive" ]

    let private inUnit (name: string) (v: float) : string list =
        if v < 0.0 || v > 1.0 then
            [ $"{name} must be in [0, 1]" ]
        else
            []

    let private inMeters (name: string) (lo: float) (hi: float) (v: float<meter>) : string list =
        if float v < lo || float v > hi then
            [ $"{name} must be in [{lo}, {hi}] m" ]
        else
            []

    let private validateSetPieceTakers (t: SetPieceTakerConfig) : string list =
        let weightSums (name: string) (weights: float list) =
            if abs (List.sum weights - 1.0) > 1e-9 then
                [ $"SetPiece.Takers.{name} weights must sum to 1" ]
            else
                []

        [ yield! inUnit "SetPiece.Takers.PenaltyTakingWeight" t.PenaltyTakingWeight
          yield! inUnit "SetPiece.Takers.PenaltyComposureWeight" t.PenaltyComposureWeight
          yield! inUnit "SetPiece.Takers.PenaltyFinishingWeight" t.PenaltyFinishingWeight
          yield! inUnit "SetPiece.Takers.DirectFreeKickTechniqueWeight" t.DirectFreeKickTechniqueWeight
          yield! inUnit "SetPiece.Takers.DirectFreeKickLongShotsWeight" t.DirectFreeKickLongShotsWeight
          yield! inUnit "SetPiece.Takers.CornerCrossingWeight" t.CornerCrossingWeight
          yield! inUnit "SetPiece.Takers.CornerFreeKickWeight" t.CornerFreeKickWeight
          yield! weightSums "Penalty" [ t.PenaltyTakingWeight; t.PenaltyComposureWeight; t.PenaltyFinishingWeight ]
          yield! inMeters "SetPiece.Takers.ThrowInFlankReach" 0.0 40.0 t.ThrowInFlankReach
          yield! weightSums "DirectFreeKick" [ t.DirectFreeKickTechniqueWeight; t.DirectFreeKickLongShotsWeight ]
          yield! weightSums "Corner" [ t.CornerCrossingWeight; t.CornerFreeKickWeight ] ]

    let private validateSetPieceLayout (l: SetPieceLayoutConfig) : string list =
        [ yield! inMeters "SetPiece.Layout.ThrowInTakerBeyondLine" 0.0 1.0 l.ThrowInTakerBeyondLine
          yield! inMeters "SetPiece.Layout.ThrowInDownLineAhead" 0.0 20.0 l.ThrowInDownLineAhead
          yield! inMeters "SetPiece.Layout.ThrowInDownLineInset" 0.0 33.0 l.ThrowInDownLineInset
          yield! inMeters "SetPiece.Layout.ThrowInInfieldAhead" 0.0 20.0 l.ThrowInInfieldAhead
          yield! inMeters "SetPiece.Layout.ThrowInInfieldInset" 0.0 33.0 l.ThrowInInfieldInset
          yield! inMeters "SetPiece.Layout.ThrowInBackBehind" 0.0 20.0 l.ThrowInBackBehind
          yield! inMeters "SetPiece.Layout.ThrowInBackInset" 0.0 33.0 l.ThrowInBackInset
          yield! inMeters "SetPiece.Layout.ThrowInPressureRadius" 0.0 15.0 l.ThrowInPressureRadius
          yield! inMeters "SetPiece.Layout.ThrowInMarkerDistance" 0.0 5.0 l.ThrowInMarkerDistance
          yield! inMeters "SetPiece.Layout.ThrowInOpponentInset" 0.0 5.0 l.ThrowInOpponentInset
          yield! inMeters "SetPiece.Layout.ThrowInCheckRunDistance" 0.0 10.0 l.ThrowInCheckRunDistance
          yield! inMeters "SetPiece.Layout.ThrowInMaxOptionWalk" 0.0 40.0 l.ThrowInMaxOptionWalk
          yield! inMeters "SetPiece.Layout.KickOffReceiverDepth" 0.0 20.0 l.KickOffReceiverDepth
          yield! inMeters "SetPiece.Layout.KickOffHalfMargin" 0.0 5.0 l.KickOffHalfMargin
          yield! inMeters "SetPiece.Layout.GoalKickCentreBackDepth" 0.0 30.0 l.GoalKickCentreBackDepth
          yield! inMeters "SetPiece.Layout.GoalKickCentreBackWidth" 0.0 33.0 l.GoalKickCentreBackWidth
          yield! inMeters "SetPiece.Layout.GoalKickMidfieldDepth" 0.0 40.0 l.GoalKickMidfieldDepth
          yield! inMeters "SetPiece.Layout.GoalKickFullBackDepth" 0.0 50.0 l.GoalKickFullBackDepth
          yield! inMeters "SetPiece.Layout.GoalKickFullBackWidth" 0.0 33.0 l.GoalKickFullBackWidth
          yield! inMeters "SetPiece.Layout.GoalKickPressDepth" 0.0 40.0 l.GoalKickPressDepth
          yield! inMeters "SetPiece.Layout.GoalKickPressWidth" 0.0 33.0 l.GoalKickPressWidth
          yield! inMeters "SetPiece.Layout.GoalKickShortRadius" 0.0 30.0 l.GoalKickShortRadius
          if l.GoalKickShortMaxPressers < 0 || l.GoalKickShortMaxPressers > 10 then
              yield "SetPiece.Layout.GoalKickShortMaxPressers must be in [0, 10]"

          if not (l.GoalKickLongShare >= 0.0 && l.GoalKickLongShare <= 1.0) then
              yield "SetPiece.Layout.GoalKickLongShare must be in [0, 1]"

          if not (l.GoalKickLongShareDirectness >= 0.0 && l.GoalKickLongShareDirectness <= 4.0) then
              yield "SetPiece.Layout.GoalKickLongShareDirectness must be in [0, 4]"

          if l.GoalKickLongLineGap < 0.0<meter> || l.GoalKickLongLineGap > 20.0<meter> then
              yield "SetPiece.Layout.GoalKickLongLineGap must be in [0, 20] m"

          if l.GoalKickLongMarkGap < 0.0<meter> || l.GoalKickLongMarkGap > 5.0<meter> then
              yield "SetPiece.Layout.GoalKickLongMarkGap must be in [0, 5] m"
          yield! inMeters "SetPiece.Layout.GoalKickLongDepth" 0.0 70.0 l.GoalKickLongDepth
          yield! inMeters "SetPiece.Layout.GoalKickLongMaxWidth" 0.0 33.0 l.GoalKickLongMaxWidth
          yield! inUnit "SetPiece.Layout.AerialHeadingWeight" l.AerialHeadingWeight
          yield! inUnit "SetPiece.Layout.AerialJumpWeight" l.AerialJumpWeight
          yield! inUnit "SetPiece.Layout.AerialStrengthWeight" l.AerialStrengthWeight
          if abs (l.AerialHeadingWeight + l.AerialJumpWeight + l.AerialStrengthWeight - 1.0) > 1e-9 then
              yield "SetPiece.Layout aerial weights must sum to 1"
          yield! inMeters "SetPiece.Layout.PenaltyArcMargin" 0.0 5.0 l.PenaltyArcMargin
          yield! inMeters "SetPiece.Layout.PenaltyRunUpDepth" 0.0 10.0 l.PenaltyRunUpDepth
          yield! inMeters "SetPiece.Layout.PenaltyRunUpWidth" 0.0 5.0 l.PenaltyRunUpWidth
          yield! inMeters "SetPiece.Layout.DirectFreeKickRunUpDepth" 0.0 10.0 l.DirectFreeKickRunUpDepth
          yield! inMeters "SetPiece.Layout.DirectFreeKickRunUpWidth" 0.0 5.0 l.DirectFreeKickRunUpWidth
          yield! inMeters "SetPiece.Layout.LongKickDistance" 0.0 100.0 l.LongKickDistance
          yield! inMeters "SetPiece.Layout.LongKickRunUpDepth" 0.0 10.0 l.LongKickRunUpDepth
          yield! inMeters "SetPiece.Layout.LongKickRunUpWidth" 0.0 5.0 l.LongKickRunUpWidth
          yield! inMeters "SetPiece.Layout.DroppedBallStandoff" 0.3 3.0 l.DroppedBallStandoff
          yield! inMeters "SetPiece.Layout.PenaltyArcMaxWidth" 0.0 33.0 l.PenaltyArcMaxWidth
          // The ring must stay inside the 9.15 m centre circle.
          yield! inMeters "SetPiece.Layout.ShootoutCircleRadius" 1.0 9.0 l.ShootoutCircleRadius
          yield! inMeters "SetPiece.Layout.ShootoutKeeperLineOffset" 0.0 10.0 l.ShootoutKeeperLineOffset
          if l.PenaltyRestDefenders < 0 || l.PenaltyRestDefenders > 5 then
              yield "SetPiece.Layout.PenaltyRestDefenders must be in [0, 5]"
          if l.CornerRunners < 1 || l.CornerRunners > 4 then
              yield "SetPiece.Layout.CornerRunners must be in [1, 4]"
          if l.CornerLateRunners < l.CornerRunners || l.CornerLateRunners > 5 then
              yield "SetPiece.Layout.CornerLateRunners must be in [CornerRunners, 5]"
          let shares = [ l.CornerNearPostShare; l.CornerCentreShare; l.CornerFarPostShare ]

          if not (List.forall (fun share -> share >= 0.0) shares && List.sum shares <= 1.0) then
              yield "SetPiece.Layout corner delivery shares must be >= 0 and add up to at most 1"

          if l.CornerLateMinute < 0<matchMin> || l.CornerLateMinute > 120<matchMin> then
              yield "SetPiece.Layout.CornerLateMinute must be in [0, 120] min"

          if l.CrossedWallPlayers < 0 || l.CrossedWallPlayers > 5 then
              yield "SetPiece.Layout.CrossedWallPlayers must be in [0, 5]"

          if l.CrossRunners < 1 || l.CrossRunners > 4 then
              yield "SetPiece.Layout.CrossRunners must be in [1, 4]"

          if l.RestDefenceCount < 0 || l.RestDefenceCount > 4 then
              yield "SetPiece.Layout.RestDefenceCount must be in [0, 4]"

          if l.CornerZonalCount < 0 || l.CornerZonalCount > 5 then
              yield "SetPiece.Layout.CornerZonalCount must be in [0, 5]"

          if l.CornerSecondBallCount < 0 || l.CornerSecondBallCount > 4 then
              yield "SetPiece.Layout.CornerSecondBallCount must be in [0, 4]"

          if l.BoxRunnerCount < 0 || l.BoxRunnerCount > 5 then
              yield "SetPiece.Layout.BoxRunnerCount must be in [0, 5]"

          for name, count in
              [ "CornerFullZonalCount", l.CornerFullZonalCount
                "CornerFullZonalMarkers", l.CornerFullZonalMarkers
                "CornerManMarkZonalCount", l.CornerManMarkZonalCount
                "CornerStayForwardZonalCount", l.CornerStayForwardZonalCount
                "StayForwardCount", l.StayForwardCount ] do
              if count < 0 || count > 10 then
                  yield $"SetPiece.Layout.{name} must be in [0, 10]"

          if l.WallKeptFree < 0 || l.WallKeptFree > 5 then
              yield "SetPiece.Layout.WallKeptFree must be in [0, 5]"

          if l.WallCentralNear < l.WallCentralMid || l.WallCentralMid < l.WallCentralFar then
              yield "SetPiece.Layout central wall sizes must step down with distance"

          if l.WallHalfWideNear < l.WallHalfWideFar || l.WallWideNear < l.WallWideFar then
              yield "SetPiece.Layout wide wall sizes must step down with distance"

          for name, count in
              [ "WallCentralNear", l.WallCentralNear
                "WallCentralMid", l.WallCentralMid
                "WallCentralFar", l.WallCentralFar
                "WallHalfWideNear", l.WallHalfWideNear
                "WallHalfWideFar", l.WallHalfWideFar
                "WallWideNear", l.WallWideNear
                "WallWideFar", l.WallWideFar ] do
              if count < 0 || count > 10 then
                  yield $"SetPiece.Layout.{name} must be in [0, 10]"

          if l.ShortPassCandidates < 1 || l.ShortPassCandidates > 10 then
              yield "SetPiece.Layout.ShortPassCandidates must be in [1, 10]"

          yield! inMeters "SetPiece.Layout.ShortPassMinDistance" 0.0 40.0 l.ShortPassMinDistance
          yield! inMeters "SetPiece.Layout.ShortPassMaxDistance" 0.0 60.0 l.ShortPassMaxDistance

          if l.ShortPassMinDistance > l.ShortPassMaxDistance then
              yield "SetPiece.Layout.ShortPassMinDistance must not exceed ShortPassMaxDistance"

          if l.CrossLineMinDepth > l.CrossLineMaxDepth then
              yield "SetPiece.Layout.CrossLineMinDepth must not exceed CrossLineMaxDepth"

          if l.WallNearRange > l.WallMidRange then
              yield "SetPiece.Layout.WallNearRange must not exceed WallMidRange"

          yield! inUnit "SetPiece.Layout.DirectKeeperFarPost" l.DirectKeeperFarPost
          yield! inUnit "SetPiece.Layout.MarkerPaceShare" l.MarkerPaceShare

          for name, value, lo, hi in
              [ "CornerRunnerStartDepth", l.CornerRunnerStartDepth, 0.0, 16.5
                "RunnerStartSpread", l.RunnerStartSpread, 0.0, 20.0
                "CornerSpotRunDepth", l.CornerSpotRunDepth, 0.0, 16.5
                "CornerFarPostRunDepth", l.CornerFarPostRunDepth, 0.0, 16.5
                "CornerFarPostRunWidth", l.CornerFarPostRunWidth, 0.0, 7.0
                "CornerNearPostRunDepth", l.CornerNearPostRunDepth, 0.0, 16.5
                "CornerNearPostRunWidth", l.CornerNearPostRunWidth, 0.0, 7.0
                "CornerCentreRunDepth", l.CornerCentreRunDepth, 0.0, 16.5
                "CornerCentreRunWidth", l.CornerCentreRunWidth, 0.0, 7.0
                "CornerFarEdgeRunDepth", l.CornerFarEdgeRunDepth, 0.0, 16.5
                "CornerFarEdgeRunWidth", l.CornerFarEdgeRunWidth, 0.0, 9.16
                "CornerSecondBallDepth", l.CornerSecondBallDepth, 0.0, 30.0
                "CornerSecondBallWidth", l.CornerSecondBallWidth, 0.0, 20.16
                "CornerShortDepth", l.CornerShortDepth, 0.0, 10.0
                "CornerShortInset", l.CornerShortInset, 0.0, 34.0
                "CornerSupportDepth", l.CornerSupportDepth, 0.0, 52.5
                "SupportWidth", l.SupportWidth, 0.0, 34.0
                "CornerKeeperDepth", l.CornerKeeperDepth, 0.0, 3.0
                "CornerKeeperFarPost", l.CornerKeeperFarPost, 0.0, 3.66
                "CornerZonalDepth", l.CornerZonalDepth, 0.0, 16.5
                "CornerZonalWidth", l.CornerZonalWidth, 0.0, 9.16
                "CornerFullZonalWidth", l.CornerFullZonalWidth, 0.0, 9.16
                "CornerPostGuardDepth", l.CornerPostGuardDepth, 0.0, 6.0
                "CornerPostGuardWidth", l.CornerPostGuardWidth, 0.0, 7.0
                "CornerEdgeGuardDepth", l.CornerEdgeGuardDepth, 0.0, 30.0
                "CounterDepth", l.CounterDepth, 0.0, 52.5
                "CounterWidth", l.CounterWidth, 0.0, 34.0
                "MarkerGoalSideDepth", l.MarkerGoalSideDepth, 0.0, 5.0
                "RestDefenceDepth", l.RestDefenceDepth, 0.0, 52.5
                "RestDefenceWidth", l.RestDefenceWidth, 0.0, 34.0
                "LeftoverMinDepth", l.LeftoverMinDepth, 0.0, 52.5
                "LeftoverMaxDepth", l.LeftoverMaxDepth, 0.0, 52.5
                "CrossLineMinDepth", l.CrossLineMinDepth, 0.0, 30.0
                "CrossLineMaxDepth", l.CrossLineMaxDepth, 0.0, 30.0
                "CrossLineMargin", l.CrossLineMargin, 0.0, 10.0
                "CrossKeeperDepth", l.CrossKeeperDepth, 0.0, 11.0
                "CrossKeeperFarPost", l.CrossKeeperFarPost, 0.0, 3.66
                "DefenceLineSpread", l.DefenceLineSpread, 0.0, 34.0
                "CrossSpotRunDepth", l.CrossSpotRunDepth, 0.0, 16.5
                "CrossFarPostRunDepth", l.CrossFarPostRunDepth, 0.0, 16.5
                "CrossFarPostRunWidth", l.CrossFarPostRunWidth, 0.0, 7.0
                "CrossNearPostRunDepth", l.CrossNearPostRunDepth, 0.0, 16.5
                "CrossNearPostRunWidth", l.CrossNearPostRunWidth, 0.0, 7.0
                "CrossCentreRunDepth", l.CrossCentreRunDepth, 0.0, 16.5
                "WallSpacing", l.WallSpacing, 0.3, 1.0
                "WallCentralWidth", l.WallCentralWidth, 0.0, 34.0
                "WallWideWidth", l.WallWideWidth, 0.0, 34.0
                "WallNearRange", l.WallNearRange, 0.0, 50.0
                "WallMidRange", l.WallMidRange, 0.0, 50.0
                "DecoyBehindBall", l.DecoyBehindBall, 0.0, 5.0
                "DecoyLateral", l.DecoyLateral, 0.0, 5.0
                "WallEndOffset", l.WallEndOffset, 0.0, 5.0
                "BoxRunnerDepth", l.BoxRunnerDepth, 0.0, 16.5
                "BoxRunnerWidth", l.BoxRunnerWidth, 0.0, 9.16
                "BoxRunnerRunDepth", l.BoxRunnerRunDepth, 0.0, 16.5
                "DirectZonalDepth", l.DirectZonalDepth, 0.0, 30.0
                "ShortPassMinDistance", l.ShortPassMinDistance, 0.0, 40.0
                "ShortPassMaxDistance", l.ShortPassMaxDistance, 0.0, 60.0 ] do
              yield! inMeters $"SetPiece.Layout.{name}" lo hi value ]

    let private validateSetPieceTiming (s: SetPieceConfig) : string list =
        [ for name, value in
              [ "KickOffPrep", s.KickOffPrep
                "ThrowInPrep", s.ThrowInPrep
                "CornerPrep", s.CornerPrep
                "GoalKickPrep", s.GoalKickPrep
                "FreeKickPrep", s.FreeKickPrep
                "QuickFreeKickPrep", s.QuickFreeKickPrep
                "DirectFreeKickPrep", s.DirectFreeKickPrep
                "PenaltyPrep", s.PenaltyPrep
                "ShootoutKickPrep", s.ShootoutKickPrep
                "DroppedBallPrep", s.DroppedBallPrep ] do
              if value < 0.0<second> || value > 120.0<second> then
                  yield $"SetPiece.{name} must be in [0, 120] s"
          if s.PrepVariance < 0.0 || s.PrepVariance > 0.5 then
              yield "SetPiece.PrepVariance must be in [0, 0.5]"
          if s.PrepHurryScale < 0.4 || s.PrepHurryScale > 1.0 then
              yield "SetPiece.PrepHurryScale must be in [0.4, 1.0]"
          if s.PrepDelayScale < 1.0 || s.PrepDelayScale > 1.8 then
              yield "SetPiece.PrepDelayScale must be in [1.0, 1.8]"
          if
              s.RunnerStaggerMaxSeconds < 0.0<second>
              || s.RunnerStaggerMaxSeconds > 2.0<second>
          then
              yield "SetPiece.RunnerStaggerMaxSeconds must be in [0, 2] s"
          if
              s.MarkerReactionMinSeconds < 0.0<second>
              || s.MarkerReactionMaxSeconds < s.MarkerReactionMinSeconds
              || s.MarkerReactionMaxSeconds > 1.5<second>
          then
              yield "SetPiece.MarkerReactionMin/MaxSeconds must be a valid band in [0, 1.5] s"
          if s.LayoutOrganicJitter < 0.0<meter> || s.LayoutOrganicJitter > 2.0<meter> then
              yield "SetPiece.LayoutOrganicJitter must be in [0, 2] m"
          if s.MaxSetupExtraSeconds < 0.0<second> || s.MaxSetupExtraSeconds > 60.0<second> then
              yield "SetPiece.MaxSetupExtraSeconds must be in [0, 60] s"
          if s.RestartLawfulMaxWait < 0.0<second> || s.RestartLawfulMaxWait > 60.0<second> then
              yield "SetPiece.RestartLawfulMaxWait must be in [0, 60] s"
          if s.RestartLawTolerance < 0.0<meter> || s.RestartLawTolerance > 2.0<meter> then
              yield "SetPiece.RestartLawTolerance must be in [0, 2] m"
          if s.RestartLawLookahead < 0.0<second> || s.RestartLawLookahead > 2.0<second> then
              yield "SetPiece.RestartLawLookahead must be in [0, 2] s"
          if s.SettleTolerance <= 0.0<meter> || s.SettleTolerance > 5.0<meter> then
              yield "SetPiece.SettleTolerance must be in (0, 5] m"
          if s.ThrowInSettleRadius < 0.0<meter> || s.ThrowInSettleRadius > 60.0<meter> then
              yield "SetPiece.ThrowInSettleRadius must be in [0, 60] m"

          if s.ThrowInFreeDistance < 0.0<meter> || s.ThrowInFreeDistance > 20.0<meter> then
              yield "SetPiece.ThrowInFreeDistance must be in [0, 20] m"

          if
              s.ThrowInSettleSpeed <= 0.0<meterPerSecond>
              || s.ThrowInSettleSpeed > 10.0<meterPerSecond>
          then
              yield "SetPiece.ThrowInSettleSpeed must be in (0, 10] m/s"
          if s.ThrowInSwitchMargin < 0.0<meter> || s.ThrowInSwitchMargin > 20.0<meter> then
              yield "SetPiece.ThrowInSwitchMargin must be in [0, 20] m"
          if s.StallWindowSeconds <= 0.0<second> || s.StallWindowSeconds > 5.0<second> then
              yield "SetPiece.StallWindowSeconds must be in (0, 5] s"

          if s.StallDistance <= 0.0<meter> || s.StallDistance > s.SettleTolerance then
              yield "SetPiece.StallDistance must be in (0, SettleTolerance]"

          if
              s.ApproachTimeoutSeconds <= 0.0<second>
              || s.ApproachTimeoutSeconds > 30.0<second>
          then
              yield "SetPiece.ApproachTimeoutSeconds must be in (0, 30] s" ]

    let private validateSetPieceExecution (s: SetPieceConfig) : string list =
        [ if s.CrossArrivalMin <= 0.0<meter> || s.CrossArrivalMax < s.CrossArrivalMin then
              yield "SetPiece.CrossArrivalMin/Max must be a positive band"
          if
              s.CrossSpeedMin <= 0.0
              || s.CrossSpeedMax < s.CrossSpeedMin
              || s.CrossSpeedMax > 40.0
          then
              yield "SetPiece.CrossSpeedMin/Max must be a band inside (0, 40] m/s"
          if s.SetPieceCurlSpin < 0.0 || s.SetPieceCurlSpin > 40.0 then
              yield "SetPiece.SetPieceCurlSpin must be in [0, 40] rad/s"
          if s.ThrowInErrorBase < 0.0 || s.ThrowInErrorBase + s.ThrowInErrorSkill > 0.5 then
              yield "SetPiece.ThrowInError must be non-negative and below 50% of the distance"

          if s.CrossErrorBase < 0.0 || s.CrossErrorBase + s.CrossErrorSkill > 0.5 then
              yield "SetPiece.CrossError must be non-negative and below 50% of the distance"
          if s.WallTopHeight <= 0.0<meter> || s.WallTopHeight > 3.0<meter> then
              yield "SetPiece.WallTopHeight must be in (0, 3] m"
          if s.WallJumpHeight < 0.0<meter> || s.WallJumpHeight > 1.0<meter> then
              yield "SetPiece.WallJumpHeight must be in [0, 1] m"
          if
              s.DirectFreeKickSpeeds.Length = 0
              || s.DirectFreeKickSpeeds |> Array.exists (fun v -> v <= 0.0)
          then
              yield "SetPiece.DirectFreeKickSpeeds must be a non-empty list of positive speeds"
          if
              s.DirectFreeKickTopSpins.Length = 0
              || s.DirectFreeKickTopSpins |> Array.exists (fun v -> v < 0.0)
          then
              yield "SetPiece.DirectFreeKickTopSpins must be a non-empty list of non-negative spins"
          if
              s.DirectFreeKickAimMin <= 0.0<meter>
              || s.DirectFreeKickAimMax < s.DirectFreeKickAimMin
          then
              yield "SetPiece.DirectFreeKickAim Min/Max must be a positive band"
          if
              s.DirectFreeKickPostAimMin < 0.0<meter>
              || s.DirectFreeKickPostAimMax < s.DirectFreeKickPostAimMin
              || s.DirectFreeKickPostAimMax > 3.0<meter>
          then
              yield "SetPiece.DirectFreeKickPostAim Min/Max must be a band in [0, 3] m"

          if
              s.DirectFreeKickPostMargin < 0.0<meter>
              || s.DirectFreeKickPostMargin > 3.0<meter>
          then
              yield "SetPiece.DirectFreeKickPostMargin must be in [0, 3] m"
          if s.FreeKickErrorBase < 0.0 || s.FreeKickErrorBase + s.FreeKickErrorSkill > 0.5 then
              yield "SetPiece.FreeKickError must be non-negative and below 50% of the distance"
          yield! inUnit "SetPiece.PenaltySideChance" s.PenaltySideChance
          if 2.0 * s.PenaltySideChance > 1.0 then
              yield "SetPiece.PenaltySideChance must leave room for a centre kick (2 * side <= 1)"
          yield! inUnit "SetPiece.PenaltyLowChance" s.PenaltyLowChance
          if s.PenaltyPostMargin < 0.0<meter> || s.PenaltyPostMargin > 3.0<meter> then
              yield "SetPiece.PenaltyPostMargin must be in [0, 3] m"
          if s.PenaltyLowHeightMax <= 0.0<meter> || s.PenaltyLowHeightMax >= Pitch.GoalHeight then
              yield "SetPiece.PenaltyLowHeightMax must be in (0, GoalHeight) m"
          yield! inUnit "SetPiece.PenaltyExpectedGoal" s.PenaltyExpectedGoal
          if
              s.PenaltySpeedMin <= 0.0
              || s.PenaltySpeedMax < s.PenaltySpeedMin
              || s.PenaltySpeedMax > 40.0
          then
              yield "SetPiece.PenaltySpeed Min/Max must be a band inside (0, 40] m/s"
          if
              not (System.Double.IsFinite s.PenaltyPlacementSpeedCost)
              || s.PenaltyPlacementSpeedCost < 0.0
              || s.PenaltyPlacementSpeedCost > 0.5
          then
              yield "SetPiece.PenaltyPlacementSpeedCost must be in [0, 0.5]"
          if s.PenaltyErrorBase < 0.0 || s.PenaltyErrorBase + s.PenaltyErrorSkill > 0.5 then
              yield "SetPiece.PenaltyError must be non-negative and below 50% of the distance"
          yield! inUnit "SetPiece.PenaltyKeeperSideChance" s.PenaltyKeeperSideChance
          if 2.0 * s.PenaltyKeeperSideChance > 1.0 then
              yield "SetPiece.PenaltyKeeperSideChance must leave room for staying (2 * side <= 1)"
          yield! inUnit "SetPiece.PenaltyWrongSideReach" s.PenaltyWrongSideReach
          yield! inMeters "SetPiece.PenaltyEarlyStride" 0.0 2.0 s.PenaltyEarlyStride
          yield! inUnit "SetPiece.PenaltyKeeperDiveFraction" s.PenaltyKeeperDiveFraction
          if s.ThrowInWindUpSeconds < 0.0<second> || s.ThrowInWindUpSeconds > 5.0<second> then
              yield "SetPiece.ThrowInWindUpSeconds must be in [0, 5] s"
          if
              s.ThrowInFollowThroughSeconds < 0.0<second>
              || s.ThrowInFollowThroughSeconds > 5.0<second>
          then
              yield "SetPiece.ThrowInFollowThroughSeconds must be in [0, 5] s"
          if s.ThrowInHandHeight <= 0.0<meter> || s.ThrowInHandHeight > 3.0<meter> then
              yield "SetPiece.ThrowInHandHeight must be in (0, 3] m"
          if s.ThrowInArrivalMin < 0.0<meter> || s.ThrowInArrivalMax < s.ThrowInArrivalMin then
              yield "SetPiece.ThrowInArrivalMin/Max must be a band starting at or above 0"
          if s.ThrowInSpeedMin <= 0.0 || s.ThrowInSpeedMax < s.ThrowInSpeedMin then
              yield "SetPiece.ThrowInSpeedMin/Max must be a positive band"
          if s.ThrowInMaxSpeed < s.ThrowInSpeedMax || s.ThrowInMaxSpeed > 30.0 then
              yield "SetPiece.ThrowInMaxSpeed must be at least ThrowInSpeedMax and at most 30 m/s"
          if s.LongThrowDistance <= 0.0<meter> || s.LongThrowDistance > 70.0<meter> then
              yield "SetPiece.LongThrowDistance must be in (0, 70] m"
          if s.LongThrowMinStrength < 0 || s.LongThrowMinStrength > 100 then
              yield "SetPiece.LongThrowMinStrength must be in [0, 100]"
          if s.GoalKickArrivalMin < 0.0<meter> || s.GoalKickArrivalMax < s.GoalKickArrivalMin then
              yield "SetPiece.GoalKickArrivalMin/Max must be a band starting at or above 0"
          if
              s.GoalKickSpeedMin <= 0.0
              || s.GoalKickSpeedMax < s.GoalKickSpeedMin
              || s.GoalKickSpeedMax > 40.0
          then
              yield "SetPiece.GoalKickSpeedMin/Max must be a band inside (0, 40] m/s" ]

    let validateSetPiece (s: SetPieceConfig) : string list =
        [ yield! validateSetPieceTiming s
          yield! validateSetPieceExecution s
          if s.WallDistance < 5.0<meter> || s.WallDistance > 15.0<meter> then
              yield "SetPiece.WallDistance must be in [5, 15] m"
          if s.DirectFreeKickRange < 10.0<meter> || s.DirectFreeKickRange > 50.0<meter> then
              yield "SetPiece.DirectFreeKickRange must be in [10, 50] m"
          if s.DirectFreeKickLateral < 0.0<meter> || s.DirectFreeKickLateral > 34.0<meter> then
              yield "SetPiece.DirectFreeKickLateral must be in [0, 34] m"
          if s.IndirectCrossRange < 0.0<meter> || s.IndirectCrossRange > 50.0<meter> then
              yield "SetPiece.IndirectCrossRange must be in [0, 50] m"
          if
              s.CrossedFreeKickMaxDepth < 0.0<meter>
              || s.CrossedFreeKickMaxDepth > 52.5<meter>
          then
              yield "SetPiece.CrossedFreeKickMaxDepth must be in [0, 52.5] m"
          if
              s.CrossedFreeKickMinLateral < 0.0<meter>
              || s.CrossedFreeKickMinLateral > 34.0<meter>
          then
              yield "SetPiece.CrossedFreeKickMinLateral must be in [0, 34] m"
          if s.CornerShortChance < 0.0 || s.CornerShortChance > 1.0 then
              yield "SetPiece.CornerShortChance must be in [0, 1]"
          if s.CornerTakerOffset <= 0.0<meter> || s.CornerTakerOffset > 5.0<meter> then
              yield "SetPiece.CornerTakerOffset must be in (0, 5] m"
          if s.BallClearance < 1.0<meter> || s.BallClearance > s.WallDistance then
              yield "SetPiece.BallClearance must be in [1, WallDistance] m"
          if s.TargetTolerance <= 0.0<meter> then
              yield "SetPiece.TargetTolerance must be positive"
          if s.MaxTargetDistance <= 0.0<meter> then
              yield "SetPiece.MaxTargetDistance must be positive"
          if s.DroppedBallDistance < 1.0<meter> || s.DroppedBallDistance > 10.0<meter> then
              yield "SetPiece.DroppedBallDistance must be in [1, 10] m"

          if
              s.DroppedBallReleaseHeight < 0.3<meter>
              || s.DroppedBallReleaseHeight > 2.0<meter>
          then
              yield "SetPiece.DroppedBallReleaseHeight must be in [0.3, 2] m"

          if
              s.DroppedBallLiftSpeed < 0.2<meterPerSecond>
              || s.DroppedBallLiftSpeed > 10.0<meterPerSecond>
          then
              yield "SetPiece.DroppedBallLiftSpeed must be in [0.2, 10] m/s"
          yield! validateSetPieceTakers s.Takers
          yield! validateSetPieceLayout s.Layout ]

    let validateTeam (t: TeamConfig) : string list =
        [ if t.UtilityAttackingWeight < 0.0 || t.UtilityAttackingWeight > 5.0 then
              yield "Team.UtilityAttackingWeight must be in [0, 5]"
          // Hysteresis >1 would never switch directive, <0 would flicker
          if t.DirectiveHysteresis < 0.0 || t.DirectiveHysteresis > 1.0 then
              yield "Team.DirectiveHysteresis must be in [0, 1]"
          if t.TransitionWindow < 1<subtick> || t.TransitionWindow > 2000<subtick> then
              yield "Team.TransitionWindow must be in [1, 2000] subticks"

          if t.BreakWindow < t.TransitionWindow || t.BreakWindow > 2000<subtick> then
              yield "Team.BreakWindow must be in [TransitionWindow, 2000] subticks"

          // Emergent steps >0.5 would oscillate team shape each tick
          if t.EmergentCompactnessStep < 0.0 || t.EmergentCompactnessStep > 0.5 then
              yield "Team.EmergentCompactnessStep must be in [0, 0.5]"
          if t.EmergentPressingStep < 0.0 || t.EmergentPressingStep > 0.5 then
              yield "Team.EmergentPressingStep must be in [0, 0.5]"
          if t.EmergentWingplayStep < 0.0 || t.EmergentWingplayStep > 0.5 then
              yield "Team.EmergentWingplayStep must be in [0, 0.5]"
          if t.EmergentSpreadRange <= 0.0<meter> then
              yield "Team.EmergentSpreadRange must be > 0"
          if t.EmergentEventWindow <= 0<subtick> then
              yield "Team.EmergentEventWindow must be > 0"
          if t.EmergentPressPerDuel < 0.0 || t.EmergentPressPerDuel > 1.0 then
              yield "Team.EmergentPressPerDuel must be in [0, 1]"
          if t.EmergentWingPerCross < 0.0 || t.EmergentWingPerCross > 1.0 then
              yield "Team.EmergentWingPerCross must be in [0, 1]"
          if t.EmergentWidthWeight < 0.0 || t.EmergentWidthWeight > 1.0 then
              yield "Team.EmergentWidthWeight must be in [0, 1]"
          if t.EmergentChannelEdge <= 0.0<meter> then
              yield "Team.EmergentChannelEdge must be > 0"
          // Above 1 the corridor read would overshoot the sample it moves toward.
          if t.EmergentChannelSmoothing <= 0.0 || t.EmergentChannelSmoothing > 1.0 then
              yield "Team.EmergentChannelSmoothing must be in (0, 1]"

          if not (t.EmergentLineSmoothing > 0.0 && t.EmergentLineSmoothing <= 1.0) then
              yield "Team.EmergentLineSmoothing must be in (0, 1]"

          if
              not (
                  t.EmergentLineBallRange > 0.0<meter>
                  && t.EmergentLineBallRange <= Pitch.HalfLength
              )
          then
              yield "Team.EmergentLineBallRange must be in (0, half the pitch]"
          if t.EmergentPressThreshold < 0.0 || t.EmergentPressThreshold > 1.0 then
              yield "Team.EmergentPressThreshold must be in [0, 1]"
          if t.RoleBiasStrength < 0.0 || t.RoleBiasStrength > 1.0 then
              yield "Team.RoleBiasStrength must be in [0, 1]"
          if t.WinProbGoalDiffWeight < 0.0 || t.WinProbGoalDiffWeight > 2.0 then
              yield "Team.WinProbGoalDiffWeight must be in [0, 2]"
          if t.WinProbXgDiffWeight < 0.0 || t.WinProbXgDiffWeight > 2.0 then
              yield "Team.WinProbXgDiffWeight must be in [0, 2]"
          if t.WinProbMomentumWeight < 0.0 || t.WinProbMomentumWeight > 2.0 then
              yield "Team.WinProbMomentumWeight must be in [0, 2]"
          // Minute weight >0.1 would make minute dominate over goals
          if t.WinProbMinuteWeight < 0.0 || t.WinProbMinuteWeight > 0.1 then
              yield "Team.WinProbMinuteWeight must be in [0, 0.1]"
          if t.RiskLateMinute < 0<matchMin> || t.RiskLateMinute > 120<matchMin> then
              yield "Team.RiskLateMinute must be in [0, 120] min"
          if t.PatternCenterBias < 0.0 || t.PatternCenterBias > 1.0 then
              yield "Team.PatternCenterBias must be in [0, 1]"
          if t.PatternWingBias < 0.0 || t.PatternWingBias > 1.0 then
              yield "Team.PatternWingBias must be in [0, 1]"
          if t.TacticalFamiliarityGain < 0.0 || t.TacticalFamiliarityGain > 1.0 then
              yield "Team.TacticalFamiliarityGain must be in [0, 1]"
          if t.LooseBallCoverDistance < 2.0<meter> || t.LooseBallCoverDistance > 20.0<meter> then
              yield "Team.LooseBallCoverDistance must be in [2, 20] m"
          if t.WeakSideSeparation < 2.0<meter> || t.WeakSideSeparation > 30.0<meter> then
              yield "Team.WeakSideSeparation must be in [2, 30] m" ]

    let validatePositioning (p: PositioningConfig) : string list =
        [ if p.EvalTeammateWeight < 0.0 || p.EvalTeammateWeight > 1.0 then
              yield "Positioning.EvalTeammateWeight must be in [0, 1]"
          if p.EvalOpponentWeight < 0.0 || p.EvalOpponentWeight > 1.0 then
              yield "Positioning.EvalOpponentWeight must be in [0, 1]"
          if p.EvalGoalWeight < 0.0 || p.EvalGoalWeight > 1.0 then
              yield "Positioning.EvalGoalWeight must be in [0, 1]"
          if p.EvalSearchRadius < 0.5<meter> || p.EvalSearchRadius > 20.0<meter> then
              yield "Positioning.EvalSearchRadius must be in [0.5, 20] m"
          // Candidate 0 would evaluate none, >20 hurts perf
          if p.EvalCandidateCount < 1 || p.EvalCandidateCount > 20 then
              yield "Positioning.EvalCandidateCount must be in [1, 20]"
          if p.RefineGroups < 1 || p.RefineGroups > 11 then
              yield "Positioning.RefineGroups must be in [1, 11]"
          if p.EvalMinTeammateDist < 0.5<meter> || p.EvalMinTeammateDist > 20.0<meter> then
              yield "Positioning.EvalMinTeammateDist must be in [0.5, 20] m"
          if p.EvalOppOurWeight < 0.0 || p.EvalOppOurWeight > 1.0 then
              yield "Positioning.EvalOppOurWeight must be in [0, 1]"
          if p.MarkZoneRadius < 0.0<meter> || p.MarkZoneRadius > 40.0<meter> then
              yield "Positioning.MarkZoneRadius must be in [0, 40] m"
          if p.MarkDistance < 0.5<meter> || p.MarkDistance > 10.0<meter> then
              yield "Positioning.MarkDistance must be in [0.5, 10] m"
          if p.MarkSlackPerMeter < 0.0 || p.MarkSlackPerMeter > 0.5 then
              yield "Positioning.MarkSlackPerMeter must be in [0, 0.5]"
          if p.MarkBallSide < 0.0 || p.MarkBallSide > 1.0 then
              yield "Positioning.MarkBallSide must be in [0, 1]"
          if p.MarkBehindBall < 0.0<meter> || p.MarkBehindBall > 105.0<meter> then
              yield "Positioning.MarkBehindBall must be in [0, 105] m"
          if p.ManMarkDistance < 0.3<meter> || p.ManMarkDistance > p.MarkDistance then
              yield "Positioning.ManMarkDistance must be in [0.3 m, MarkDistance]"
          if p.ManMarkSlackPerMeter < 0.0 || p.ManMarkSlackPerMeter > p.MarkSlackPerMeter then
              yield "Positioning.ManMarkSlackPerMeter must be in [0, MarkSlackPerMeter]"
          if p.MixedManRange < 0.0<meter> || p.MixedManRange > 105.0<meter> then
              yield "Positioning.MixedManRange must be in [0, 105] m"

          if p.ManToManSpareMen < 0 || p.ManToManSpareMen > 3 then
              yield "Positioning.ManToManSpareMen must be in [0, 3]"

          if not (p.ManToManRange >= 0.0<meter> && p.ManToManRange <= 105.0<meter>) then
              yield "Positioning.ManToManRange must be in [0, 105] m"

          if p.BoxRunners < 0 || p.BoxRunners > 3 then
              yield "Positioning.BoxRunners must be in [0, 3]"

          if
              p.StrikerLineShare < 0.0
              || p.StrikerLineDirectness < 0.0
              || p.StrikerLineShare + p.StrikerLineDirectness > 1.0
          then
              yield "Positioning.StrikerLineShare and StrikerLineDirectness must be >= 0 with a sum of at most 1"
          if p.FreeBallPull < 0.0 || p.FreeBallPull > 1.0 then
              yield "Positioning.FreeBallPull must be in [0, 1]"
          if p.FreeBallStandoff < 0.0<meter> || p.FreeBallStandoff > 40.0<meter> then
              yield "Positioning.FreeBallStandoff must be in [0, 40] m"
          if p.FreeSearchRadius < p.EvalSearchRadius || p.FreeSearchRadius > 30.0<meter> then
              yield "Positioning.FreeSearchRadius must be in [EvalSearchRadius, 30] m"
          if p.BlockLength < 10.0<meter> || p.BlockLength > 105.0<meter> then
              yield "Positioning.BlockLength must be in [10, 105] m"
          if p.LineBallGap < 0.0<meter> || p.LineBallGap > 50.0<meter> then
              yield "Positioning.LineBallGap must be in [0, 50] m"
          if p.CompactionRange < 0.0<meter> || p.CompactionRange > 105.0<meter> then
              yield "Positioning.CompactionRange must be in [0, 105] m"
          if p.AttackLineGap < 0.0<meter> || p.AttackLineGap > 60.0<meter> then
              yield "Positioning.AttackLineGap must be in [0, 60] m"
          if
              p.AttackLineDeepest < p.OwnGoalStandoff
              || p.AttackLineDeepest > Pitch.HalfLength
          then
              yield "Positioning.AttackLineDeepest must be between OwnGoalStandoff and the halfway line"
          if p.AttackLinePush < 0.0<meter> || p.AttackLinePush > 50.0<meter> then
              yield "Positioning.AttackLinePush must be in [0, 50] m"

          if p.OrdinaryLine < 15.0<meter> || p.OrdinaryLine > 70.0<meter> then
              yield "Positioning.OrdinaryLine must be in [15, 70] m"

          if p.AttackLineShare < 0.0 || p.AttackLineShare > 1.0 then
              yield "Positioning.AttackLineShare must be in [0, 1]"
          if p.AttackBlockLength < p.BlockLength || p.AttackBlockLength > 105.0<meter> then
              yield "Positioning.AttackBlockLength must be in [BlockLength, 105] m"
          if p.LaneCompaction < 0.0 || p.LaneCompaction > 1.0 then
              yield "Positioning.LaneCompaction must be in [0, 1]"
          if p.LateralSwapThreshold < 0.1<meter> || p.LateralSwapThreshold > 10.0<meter> then
              yield "Positioning.LateralSwapThreshold must be in [0.1, 10] m"
          if p.TargetInset < 0.5<meter> || p.TargetInset > 8.0<meter> then
              yield "Positioning.TargetInset must be in [0.5, 8] m"
          if p.CarrySearchRadius < 1.0<meter> || p.CarrySearchRadius > 15.0<meter> then
              yield "Positioning.CarrySearchRadius must be in [1, 15] m"
          if p.SupportForwardDistance < 1.0<meter> || p.SupportForwardDistance > 12.0<meter> then
              yield "Positioning.SupportForwardDistance must be in [1, 12] m"
          if
              not (System.Double.IsFinite(float p.CarryCutInsideDepth))
              || p.CarryCutInsideDepth < 0.0<meter>
              || p.CarryCutInsideDepth > 20.0<meter>
          then
              yield "Positioning.CarryCutInsideDepth must be finite and in [0, 20] m"
          if p.SupportLateralDistance < 2.0<meter> || p.SupportLateralDistance > 20.0<meter> then
              yield "Positioning.SupportLateralDistance must be in [2, 20] m"
          if p.GkMaxAdvance < 0.0<meter> || p.GkMaxAdvance > 20.0<meter> then
              yield "Positioning.GkMaxAdvance must be in [0, 20] m"
          if
              not (System.Double.IsFinite p.GkDepthRatio)
              || p.GkDepthRatio < 0.0
              || p.GkDepthRatio > 1.0
          then
              yield "Positioning.GkDepthRatio must be finite and in [0, 1]"

          if
              not (System.Double.IsFinite(float p.GkRushDistance))
              || p.GkRushDistance < 0.0<meter>
          then
              yield "Positioning.GkRushDistance must be finite and non-negative"

          if
              not (System.Double.IsFinite(float p.OwnGoalStandoff))
              || p.OwnGoalStandoff < 0.0<meter>
              || p.OwnGoalStandoff > Pitch.PenaltyAreaDepth
          then
              yield "Positioning.OwnGoalStandoff must be in [0, penalty area depth]" ]

    let validateIntercept (c: InterceptConfig) : string list =
        [ // Control radius <0.5 would be feet only, >10 would be telekinesis
          if c.ControlRadius < 0.5<meter> || c.ControlRadius > 10.0<meter> then
              yield "Intercept.ControlRadius must be in [0.5, 10] m"
          // MaxSteps 0 would never intercept, >200 hurts perf per RoboCup table
          if c.MaxSteps < 1 || c.MaxSteps > 200 then
              yield "Intercept.MaxSteps must be in [1, 200]"
          if c.PassMaxSteps < c.MaxSteps || c.PassMaxSteps > 200 then
              yield "Intercept.PassMaxSteps must be in [MaxSteps, 200]"
          // Finer than 1 mm/s is memory for no accuracy; coarser than 0.1 m/s makes interpolation visible
          if
              c.RollTableResolution < 0.001<meterPerSecond>
              || c.RollTableResolution > 0.1<meterPerSecond>
          then
              yield "Intercept.RollTableResolution must be in [0.001, 0.1] m/s"
          // Zero would silently disable the table; the cap and the node budget bound its memory
          if
              c.RollTableMaxSpeed <= 0.0<meterPerSecond>
              || c.RollTableMaxSpeed > 100.0<meterPerSecond>
          then
              yield "Intercept.RollTableMaxSpeed must be in (0, 100] m/s"
          elif
              c.RollTableResolution >= 0.001<meterPerSecond>
              && (float c.RollTableMaxSpeed / float c.RollTableResolution + 1.0)
                 * float (c.PassMaxSteps + 1) > 1e7
          then
              yield
                  "Intercept roll table (RollTableMaxSpeed / RollTableResolution nodes x PassMaxSteps) must stay under 1e7 values" ]

    let validateSituation (c: SituationConfig) : string list =
        [ // LeadSteps negative would invert who leads, >10 would delay phase forever
          if c.LeadSteps < 0 || c.LeadSteps > 10 then
              yield "Situation.LeadSteps must be in [0, 10]" ]

    let validatePassIntercept (c: PassInterceptConfig) : string list =
        [ // Risk is step margin ball needs over interceptor — <-5 always safe, >10 impossible
          if c.BaseRisk < -5 || c.BaseRisk > 10 then
              yield "PassIntercept.BaseRisk must be in [-5, 10]"
          if c.OffsideCrossRisk < -5 || c.OffsideCrossRisk > 10 then
              yield "PassIntercept.OffsideCrossRisk must be in [-5, 10]" ]

    let validateReferee (r: RefereeConfig) : string list =
        [ if r.FoulMinorChance < 0.0 || r.FoulMinorChance > 1.0 then
              yield "Referee.FoulMinorChance must be in [0, 1]"
          if r.FoulTacticalChance < 0.0 || r.FoulTacticalChance > 1.0 then
              yield "Referee.FoulTacticalChance must be in [0, 1]"
          if r.FoulYellowWorthyChance < 0.0 || r.FoulYellowWorthyChance > 1.0 then
              yield "Referee.FoulYellowWorthyChance must be in [0, 1]"
          if r.FoulRedWorthyChance < 0.0 || r.FoulRedWorthyChance > 1.0 then
              yield "Referee.FoulRedWorthyChance must be in [0, 1]"
          // A harsher severity can never be sanctioned less often than a milder one.
          if
              r.FoulMinorChance > r.FoulTacticalChance
              || r.FoulTacticalChance > r.FoulYellowWorthyChance
          then
              yield "Referee foul sanction chances must not decrease with severity"
          // Offside margin >1m would forgive obvious offsides
          if r.VarOffsideMargin < 0.0<meter> || r.VarOffsideMargin > 1.0<meter> then
              yield "Referee.VarOffsideMargin must be in [0, 1] m"
          if r.AdvantageWindow < 1<subtick> || r.AdvantageWindow > 500<subtick> then
              yield "Referee.AdvantageWindow must be in [1, 500] subticks"
          if r.BookedLeniency < 0.0 || r.BookedLeniency > 1.0 then
              yield "Referee.BookedLeniency must be in [0, 1]"
          if r.BookedRecklessLeniency < 0.0 || r.BookedRecklessLeniency > 1.0 then
              yield "Referee.BookedRecklessLeniency must be in [0, 1]"
          if r.LastManFactor < 0.0 || r.LastManFactor > 1.0 then
              yield "Referee.LastManFactor must be in [0, 1]"
          if r.BoxContactAwardChance < 0.0 || r.BoxContactAwardChance > 1.0 then
              yield "Referee.BoxContactAwardChance must be in [0, 1]"

          if
              r.OfficialRunSpeed < 1.0<meterPerSecond>
              || r.OfficialRunSpeed > 10.0<meterPerSecond>
          then
              yield "Referee.OfficialRunSpeed must be in [1, 10] m/s"

          if
              r.OfficialAcceleration < 0.5<meterPerSecondSquared>
              || r.OfficialAcceleration > 10.0<meterPerSecondSquared>
          then
              yield "Referee.OfficialAcceleration must be in [0.5, 10] m/s2"


          if
              r.OfficialFacePlaySpeed < 0.0<meterPerSecond>
              || r.OfficialFacePlaySpeed > r.OfficialRunSpeed
          then
              yield "Referee.OfficialFacePlaySpeed must be in [0, OfficialRunSpeed]"

          if
              r.OfficialWalkSpeed < 0.5<meterPerSecond>
              || r.OfficialWalkSpeed > 10.0<meterPerSecond>
          then
              yield "Referee.OfficialWalkSpeed must be in [0.5, 10] m/s"

          for name, value in
              [ "RefereeTrailBehind", r.RefereeTrailBehind
                "RefereeTrailSide", r.RefereeTrailSide
                "RefereeRestartBehind", r.RefereeRestartBehind
                "RefereeRestartSide", r.RefereeRestartSide ] do
              if value < 0.0<meter> || value > 20.0<meter> then
                  yield sprintf "Referee.%s must be in [0, 20] m" name

          if r.RefereeDropReach < 0.2<meter> || r.RefereeDropReach > 1.5<meter> then
              yield "Referee.RefereeDropReach must be in [0.2, 1.5] m"

          if
              r.RefereeDropTolerance < 0.01<meter>
              || r.RefereeDropTolerance > r.RefereeDropReach
          then
              yield "Referee.RefereeDropTolerance must be in [0.01 m, RefereeDropReach]"

          if r.AssistantOutside < 0.5<meter> || r.AssistantOutside > 4.0<meter> then
              yield "Referee.AssistantOutside must be in [0.5, 4] m"

          if
              r.AssistantRestartClearance <= r.AssistantOutside
              || r.AssistantRestartClearance > 10.0<meter>
          then
              yield "Referee.AssistantRestartClearance must be in (AssistantOutside, 10] m" ]

    let validateManager (m: ManagerConfig) : string list =
        [ if m.MaxSubs < 0 || m.MaxSubs > 7 then
              yield "Manager.MaxSubs must be in [0, 7]"
          if m.FirstSubWindowMin < 0<matchMin> || m.FirstSubWindowMin > 120<matchMin> then
              yield "Manager.FirstSubWindowMin must be in [0, 120] min"
          if m.SecondSubWindowMin < 0<matchMin> || m.SecondSubWindowMin > 120<matchMin> then
              yield "Manager.SecondSubWindowMin must be in [0, 120] min"
          if m.ThirdSubWindowMin < 0<matchMin> || m.ThirdSubWindowMin > 120<matchMin> then
              yield "Manager.ThirdSubWindowMin must be in [0, 120] min"
          // Windows must be ordered — otherwise sub logic picks wrong window
          if m.FirstSubWindowMin >= m.SecondSubWindowMin then
              yield "Manager.FirstSubWindowMin must be < SecondSubWindowMin"
          if m.SecondSubWindowMin >= m.ThirdSubWindowMin then
              yield "Manager.SecondSubWindowMin must be < ThirdSubWindowMin"
          if m.DrawAttackingMinute < 0<matchMin> || m.DrawAttackingMinute > 120<matchMin> then
              yield "Manager.DrawAttackingMinute must be in [0, 120] min"
          if
              m.WinningDefensiveMinute < 0<matchMin>
              || m.WinningDefensiveMinute > 120<matchMin>
          then
              yield "Manager.WinningDefensiveMinute must be in [0, 120] min" ]

    let validateStoppageRoam (r: StoppageRoamConfig) (movement: MovementConfig) : string list =
        let ranged (name: string) (value: float) (minimum: float) (maximum: float) =
            if not (System.Double.IsFinite value) || value < minimum || value > maximum then
                Some $"StoppageRoam.{name} must be finite and in [{minimum}, {maximum}]"
            else
                None

        [ ranged "CelebrationSeconds" (float r.CelebrationSeconds) 0.0 60.0
          ranged "CelebrationRunSpeed" (float r.CelebrationRunSpeed) 0.5 (float movement.SprintSpeed)
          ranged "CelebrationMaxRun" (float r.CelebrationMaxRun) 0.0 (2.0 * float Pitch.HalfLength)
          ranged "CelebrationSpotInset" (float r.CelebrationSpotInset) 0.0 (float Pitch.HalfWidth)
          ranged "CelebrationJoinRadius" (float r.CelebrationJoinRadius) 0.0 (2.0 * float Pitch.HalfLength)
          ranged "CelebrationJoinSpeed" (float r.CelebrationJoinSpeed) 0.5 (float movement.SprintSpeed)
          ranged "CelebrationRingRadius" (float r.CelebrationRingRadius) 0.3 5.0
          ranged "ConcededStandSeconds" (float r.ConcededStandSeconds) 0.0 (float r.CelebrationSeconds)
          ranged "StrollSpeed" (float r.StrollSpeed) 0.3 (float movement.WalkSpeed)
          ranged "HurryMinute" (float r.HurryMinute) 0.0 130.0
          ranged "TimeWasteMinute" (float r.TimeWasteMinute) 0.0 130.0
          ranged "ArrivalMargin" (float r.ArrivalMargin) 0.0 30.0
          ranged "WaitDriftShare" r.WaitDriftShare 0.0 1.0
          ranged "ArrivalTolerance" (float r.ArrivalTolerance) 0.05 2.0
          ranged "SeparationRadius" (float r.SeparationRadius) 0.0 3.0
          ranged "SeparationSpeed" (float r.SeparationSpeed) 0.0 (float movement.JogSpeed)
          ranged "KickOffHalfMargin" (float r.KickOffHalfMargin) 0.0 10.0
          ranged "KickerBehindBall" (float r.KickerBehindBall) 0.1 5.0
          ranged "KeeperLineInset" (float r.KeeperLineInset) 0.0 5.0
          ranged "TurnSpeed" (float r.TurnSpeed) 0.0 (float movement.WalkSpeed) ]
        |> List.choose id

    let validateMatch (m: MatchConfig) : string list =
        [ if m.StoppageBasePerHalf < 0.0<second> || m.StoppageBasePerHalf > 300.0<second> then
              yield "Match.StoppageBasePerHalf must be in [0, 300] s"
          if m.StoppagePerGoal < 0.0<second> || m.StoppagePerGoal > 120.0<second> then
              yield "Match.StoppagePerGoal must be in [0, 120] s"
          if m.StoppagePerCard < 0.0<second> || m.StoppagePerCard > 120.0<second> then
              yield "Match.StoppagePerCard must be in [0, 120] s"
          if m.StoppagePerSub < 0.0<second> || m.StoppagePerSub > 120.0<second> then
              yield "Match.StoppagePerSub must be in [0, 120] s"
          if m.StoppagePerFoul < 0.0<second> || m.StoppagePerFoul > 30.0<second> then
              yield "Match.StoppagePerFoul must be in [0, 30] s"
          if m.StoppageMax < 0.0<second> || m.StoppageMax > 600.0<second> then
              yield "Match.StoppageMax must be in [0, 600] s"
          // Max must cover at least the base — otherwise stoppage is immediately capped
          if m.StoppageMax < m.StoppageBasePerHalf then
              yield "Match.StoppageMax must be >= StoppageBasePerHalf"
          if m.HalfTimeDuration < 60.0<second> || m.HalfTimeDuration > 1800.0<second> then
              yield "Match.HalfTimeDuration must be in [60, 1800] s"
          if m.GoalPauseDuration < 0.0<second> || m.GoalPauseDuration > 120.0<second> then
              yield "Match.GoalPauseDuration must be in [0, 120] s"
          if m.VarReviewDuration < 0.0<second> || m.VarReviewDuration > 60.0<second> then
              yield "Match.VarReviewDuration must be in [0, 60] s"
          if m.InjuryPauseDuration < 0.0<second> || m.InjuryPauseDuration > 300.0<second> then
              yield "Match.InjuryPauseDuration must be in [0, 300] s"
          if
              m.FullTimeReviewDuration < 0.0<second>
              || m.FullTimeReviewDuration > 30.0<second>
          then
              yield "Match.FullTimeReviewDuration must be in [0, 30] s"
          if
              m.ExtraTimePeriodDuration < 60.0<second>
              || m.ExtraTimePeriodDuration > 3600.0<second>
          then
              yield "Match.ExtraTimePeriodDuration must be in [60, 3600] s"

          if
              m.ExtraTimeBreakDuration < 0.0<second>
              || m.ExtraTimeBreakDuration > 600.0<second>
          then
              yield "Match.ExtraTimeBreakDuration must be in [0, 600] s"
          if m.ShootoutRounds < 3 || m.ShootoutRounds > 10 then
              yield "Match.ShootoutRounds must be in [3, 10]"
          if m.ShootoutKickInterval < 0.0<second> || m.ShootoutKickInterval > 60.0<second> then
              yield "Match.ShootoutKickInterval must be in [0, 60] s"
          if
              m.ShootoutDeadSpeed <= 0.0<meterPerSecond>
              || m.ShootoutDeadSpeed > 10.0<meterPerSecond>
          then
              yield "Match.ShootoutDeadSpeed must be in (0, 10] m/s"
          // Shorter than a second would rule out a slow kick still rolling towards the line.
          if
              m.ShootoutAttemptTimeout < 1.0<second>
              || m.ShootoutAttemptTimeout > 30.0<second>
          then
              yield "Match.ShootoutAttemptTimeout must be in [1, 30] s" ]

    let validateAll (config: BalanceConfig) : Result<unit, string list> =
        let attack = config.CollectiveAttack

        let attackErrors =
            [ if
                  not (System.Double.IsFinite config.Actions.PassArrivalSpeedGain)
                  || config.Actions.PassArrivalSpeedGain < 0.0
                  || config.Actions.PassArrivalSpeedGain > 0.5
              then
                  yield "Actions.PassArrivalSpeedGain must be finite and in [0, 0.5]"
              for name, value, maximum in
                  [ "SupportDepth", float attack.SupportDepth, 25.0
                    "SupportWidth", float attack.SupportWidth, 25.0
                    "RunDepth", float attack.RunDepth, 30.0
                    "SwitchWidth", float attack.SwitchWidth, float Pitch.HalfWidth
                    "SecurityDepth", float attack.SecurityDepth, 25.0
                    "OffsideMargin", float attack.OffsideMargin, 5.0
                    "MaxArrival", float attack.MaxArrival, 10.0
                    "LaneRadius", float attack.LaneRadius, 5.0
                    "SpaceScale", float attack.SpaceScale, 30.0
                    "PriorStrength", attack.PriorStrength, 100.0
                    "EvidenceCap", attack.EvidenceCap, 1000.0
                    "TerritoryBoundary", float attack.TerritoryBoundary, float Pitch.HalfLength
                    "AnticipationHorizon", float attack.AnticipationHorizon, 10.0
                    "MinimumDutySeparation", float attack.MinimumDutySeparation, 10.0
                    "PressureRadius", float attack.PressureRadius, 30.0 ] do
                  if not (System.Double.IsFinite value) || value <= 0.0 || value > maximum then
                      yield sprintf "CollectiveAttack.%s must be finite and in (0, %.2f]" name maximum
              for name, value in
                  [ "MinimumCondition", attack.MinimumCondition
                    "MinimumScore", attack.MinimumScore
                    "LearningWeight", attack.LearningWeight
                    "Exploration", attack.Exploration
                    "SeasonalRetention", attack.SeasonalRetention
                    "CooperationWeight", attack.CooperationWeight
                    "ProgressReward", attack.ProgressReward
                    "SpaceReward", attack.SpaceReward
                    "ConnectionReward", attack.ConnectionReward
                    "ThreatReward", attack.ThreatReward
                    "LossPenalty", attack.LossPenalty
                    "IdlePenalty", attack.IdlePenalty
                    "ExposurePenalty", attack.ExposurePenalty
                    "AnticipationConfidence", attack.AnticipationConfidence ] do
                  if not (System.Double.IsFinite value) || value < 0.0 || value > 1.0 then
                      yield sprintf "CollectiveAttack.%s must be finite and in [0, 1]" name
              for name, value in
                  [ "Duration", attack.Duration
                    "Recovery", attack.Recovery
                    "CounterHold", attack.CounterHold ] do
                  if value < 1<subtick> || value > 2400<subtick> then
                      yield sprintf "CollectiveAttack.%s must be in [1, 2400]" name
              if attack.CounterHold >= attack.Duration then
                  yield "CollectiveAttack.CounterHold must be shorter than Duration"
              if attack.PressureCount < 1 || attack.PressureCount > 10 then
                  yield "CollectiveAttack.PressureCount must be in [1, 10]"
              if config.Planner.BeamWidth < 1 || config.Planner.BeamWidth > 8 then
                  yield "Planner.BeamWidth must be in [1, 8]"
              for name, value, maximum in
                  [ "DribbleDuration", float config.Planner.DribbleDuration, 3.0
                    "MinimumPassDistance", float config.Planner.MinimumPassDistance, 5.0
                    "ShootingRange", float config.Planner.ShootingRange, float Pitch.HalfLength
                    "PassTableResolution", float config.Planner.PassTableResolution, 1.0 ] do
                  if not (System.Double.IsFinite value) || value <= 0.0 || value > maximum then
                      yield sprintf "Planner.%s must be finite and in (0, %.2f]" name maximum ]

        let transition = config.DefensiveTransition

        let transitionErrors =
            [ for name, value, maximum in
                  [ "BaseArrivalWindow", float transition.BaseArrivalWindow, 10.0
                    "PressArrivalExtension", float transition.PressArrivalExtension, 10.0
                    "LocalArrivalWindow", float transition.LocalArrivalWindow, 10.0
                    "CoverArrivalWindow", float transition.CoverArrivalWindow, 10.0
                    "HandoffAdvantage", float transition.HandoffAdvantage, 5.0
                    "ApproachOffset", float transition.ApproachOffset, float config.Ball.FootReach
                    "ContainDistance", float transition.ContainDistance, 5.0
                    "EngageSupportRadius", float transition.EngageSupportRadius, 30.0
                    "CarrierPrediction", float transition.CarrierPrediction, 2.0
                    "CoverDepth", float transition.CoverDepth, 20.0
                    "BeatenMargin", float transition.BeatenMargin, 10.0
                    "EscapeProgress", float transition.EscapeProgress, 30.0
                    "ThreatGoalDistance", float transition.ThreatGoalDistance, 60.0
                    "EngageGoalDistance", float transition.EngageGoalDistance, float Pitch.HalfLength
                    "CentralHalfWidth", float transition.CentralHalfWidth, float Pitch.HalfWidth
                    "DepthSafety", float transition.DepthSafety, 10.0
                    "DepthConeSlope", transition.DepthConeSlope, 5.0
                    "RetreatBallGap", float transition.RetreatBallGap, 30.0 ] do
                  if not (System.Double.IsFinite value) || value <= 0.0 || value > maximum then
                      yield sprintf "DefensiveTransition.%s must be finite and in (0, %.2f]" name maximum
              for name, value in
                  [ "MinimumPressIntensity", transition.MinimumPressIntensity
                    "MinimumPressCondition", transition.MinimumPressCondition
                    "ScreenFraction", transition.ScreenFraction ] do
                  if not (System.Double.IsFinite value) || value <= 0.0 || value > 1.0 then
                      yield sprintf "DefensiveTransition.%s must be finite and in (0, 1]" name
              for name, value in
                  [ "CoverEffort", transition.CoverEffort
                    "MarkEffort", transition.MarkEffort
                    "RecoveryEffort", transition.RecoveryEffort ] do
                  if not (System.Double.IsFinite value) || value <= 0.0 || value > 1.0 then
                      yield sprintf "DefensiveTransition.%s must be finite and in (0, 1]" name
              if transition.MaximumScreens < 0 || transition.MaximumScreens > 3 then
                  yield "DefensiveTransition.MaximumScreens must be in [0, 3]"
              if transition.PressExtraScreens < 0 || transition.PressExtraScreens > 4 then
                  yield "DefensiveTransition.PressExtraScreens must be in [0, 4]"

              if transition.EngageSupportCount < 0 || transition.EngageSupportCount > 10 then
                  yield "DefensiveTransition.EngageSupportCount must be in [0, 10]"
              if
                  transition.ReevaluateTicks < 1<tickDelta>
                  || transition.ReevaluateTicks > 40<tickDelta>
              then
                  yield "DefensiveTransition.ReevaluateTicks must be in [1, 40]"
              if
                  transition.Commitment < 1<subtick>
                  || transition.Commitment > transition.MaxPressDuration
              then
                  yield "DefensiveTransition.Commitment must be positive and <= MaxPressDuration"
              if
                  transition.MaxPressDuration < 1<subtick>
                  || transition.MaxPressDuration > 1200<subtick>
              then
                  yield "DefensiveTransition.MaxPressDuration must be in [1, 1200]"
              if transition.SettledStragglers < 0 || transition.SettledStragglers > 10 then
                  yield "DefensiveTransition.SettledStragglers must be in [0, 10]"

              if
                  transition.StabilizationHold < 1<subtick>
                  || transition.StabilizationHold > 400<subtick>
              then
                  yield "DefensiveTransition.StabilizationHold must be in [1, 400]"
              if transition.MinimumLocalPlayers < 3 || transition.MinimumLocalPlayers > 10 then
                  yield "DefensiveTransition.MinimumLocalPlayers must be in [3, 10]"
              if transition.LocalSurplus < 0 || transition.LocalSurplus > 5 then
                  yield "DefensiveTransition.LocalSurplus must be in [0, 5]" ]

        let errs =
            attackErrors
            @ transitionErrors
            @ validateBall config.Ball
            @ validateMovement config.Movement
            @ validateGait config.Gait
            @ validateStrikeTechnique config.StrikeTechnique
            @ validateSwing config.Swing
            @ validateContact config.Contact
            @ validateContactAction config.ContactAction
            @ validateKeeper config.Keeper
            @ validateAerial config.Aerial
            @ validateActions config.Actions
            @ validateSetPiece config.SetPiece
            @ validateTeam config.Team
            @ validatePositioning config.Positioning
            @ validateIntercept config.Intercept
            @ validateSituation config.Situation
            @ validatePassIntercept config.PassIntercept
            @ validateReferee config.Referee
            @ validateStoppageRoam config.StoppageRoam config.Movement
            @ validateManager config.Manager
            @ validateMatch config.Match
            @ validatePlanner config.Planner
            @ validateQuickMatch config.QuickMatch
            @ validateExpectedValue config.ExpectedValue
            @ validatePerception config.Perception
            @ validateAgency config.Agency
            @ validateGaze config.Gaze
            @ validateGuard config.Guard
            @ validateBallReturn config.BallReturn
            @ [ let i = config.Intelligence

                if i.ArrivalScaleSeconds <= 0.05<second> || i.ArrivalScaleSeconds > 3.0<second> then
                    yield "Intelligence.ArrivalScaleSeconds must be in (0.05, 3] s"

                if i.SpatialControlPassBonus < 0.0 || i.SpatialControlPassBonus > 1.0 then
                    yield "Intelligence.SpatialControlPassBonus must be in [0, 1]"

                if i.VisionHalfAngleBase < 0.4 || i.VisionHalfAngleBase > 3.14 then
                    yield "Intelligence.VisionHalfAngleBase must be in [0.4, 3.14] rad"

                if i.VisionSkillSpread < 0.0 || i.VisionSkillSpread > 1.5 then
                    yield "Intelligence.VisionSkillSpread must be in [0, 1.5] rad"

                if i.TunnelVisionPenalty < 0.0 || i.TunnelVisionPenalty > 0.85 then
                    yield "Intelligence.TunnelVisionPenalty must be in [0, 0.85]"

                if
                    i.ScanBuildRate <= 0.0
                    || i.ScanBuildRate > 1.0
                    || i.ScanDecayRate <= 0.0
                    || i.ScanDecayRate > 1.0
                then
                    yield "Intelligence.ScanBuildRate and ScanDecayRate must be in (0, 1]"

                if not (i.CarrierScanShare >= 0.0 && i.CarrierScanShare <= 1.0) then
                    yield "Intelligence.CarrierScanShare must be in [0, 1]"

                if not (i.PressedScanShare >= 0.0 && i.PressedScanShare <= 1.0) then
                    yield "Intelligence.PressedScanShare must be in [0, 1]"

                if i.FatigueCaution < 0.0 || i.FatigueCaution > 2.0 then
                    yield "Intelligence.FatigueCaution must be in [0, 2]"

                if i.BlindSidePenalty < 0.0 || i.BlindSidePenalty > 0.5 then
                    yield "Intelligence.BlindSidePenalty must be in [0, 0.5]"

                if i.CombinationPassBonus < 0.0 || i.CombinationPassBonus > 1.0 then
                    yield "Intelligence.CombinationPassBonus must be in [0, 1]"

                if
                    i.CombinationWindowTicks < 10<subtick>
                    || i.CombinationWindowTicks > 400<subtick>
                then
                    yield "Intelligence.CombinationWindowTicks must be in [10, 400] subticks"

                if
                    i.WallPassSpaceThreshold < 0.0
                    || i.WallPassSpaceThreshold > 1.0
                    || i.ThirdManSpaceThreshold < 0.0
                    || i.ThirdManSpaceThreshold > 1.0
                then
                    yield "Intelligence combination space thresholds must be in [0, 1]"

                if i.CoverShadowBlend < 0.0 || i.CoverShadowBlend > 1.0 then
                    yield "Intelligence.CoverShadowBlend must be in [0, 1]"

                if i.PressTriggerBoost < 0.0 || i.PressTriggerBoost > 1.0 then
                    yield "Intelligence.PressTriggerBoost must be in [0, 1]"

                if i.PressTriggerDuration < 10<subtick> || i.PressTriggerDuration > 400<subtick> then
                    yield "Intelligence.PressTriggerDuration must be in [10, 400] subticks"

                if i.BackLineShiftThreshold < 1.0<meter> || i.BackLineShiftThreshold > 25.0<meter> then
                    yield "Intelligence.BackLineShiftThreshold must be in [1, 25] m"

                if i.BackLineShiftFraction < 0.0 || i.BackLineShiftFraction > 1.0 then
                    yield "Intelligence.BackLineShiftFraction must be in [0, 1]"

                if i.DuelAdaptThreshold < 1 || i.DuelAdaptThreshold > 10 then
                    yield "Intelligence.DuelAdaptThreshold must be in [1, 10]"

                if i.DuelAdaptBonus < 0.0 || i.DuelAdaptBonus > 0.5 then
                    yield "Intelligence.DuelAdaptBonus must be in [0, 0.5]"

                if i.ArchetypeBiasStrength < 0.0 || i.ArchetypeBiasStrength > 1.0 then
                    yield "Intelligence.ArchetypeBiasStrength must be in [0, 1]"

                if i.DiagnosisHalfLife < 100<subtick> || i.DiagnosisHalfLife > 60000<subtick> then
                    yield "Intelligence.DiagnosisHalfLife must be in [100, 60000] subticks"

                for name, count in
                    [ "DiagnosisMinute", i.DiagnosisMinute
                      "StarvedPasses", i.StarvedPasses
                      "BeatenSignalTimes", i.BeatenSignalTimes ] do
                    if count < 1 || count > 200 then
                        yield $"Intelligence.{name} must be in [1, 200]"

                if not (i.ExposedLineHeight >= 15.0<meter> && i.ExposedLineHeight <= 70.0<meter>) then
                    yield "Intelligence.ExposedLineHeight must be in [15, 70] m"

                for name, count in
                    [ "ExposedShots", i.ExposedShots
                      "ChokedInterceptions", i.ChokedInterceptions
                      "OverrunCrosses", i.OverrunCrosses
                      "StarvedShots", i.StarvedShots ] do
                    if not (count > 0.0 && count <= 100.0) then
                        yield $"Intelligence.{name} must be in (0, 100]"

                for name, share in
                    [ "ChokedPressing", i.ChokedPressing
                      "OverrunChannelShare", i.OverrunChannelShare ] do
                    if not (share >= 0.0 && share <= 1.0) then
                        yield $"Intelligence.{name} must be in [0, 1]"

                if i.JudgmentNoiseScale < 0.0 || i.JudgmentNoiseScale > 2.0 then
                    yield "Intelligence.JudgmentNoiseScale must be in [0, 2]"

                if i.MisreadDuration < 1<subtick> || i.MisreadDuration > 400<subtick> then
                    yield "Intelligence.MisreadDuration must be in [1, 400] subticks"

                if i.LowComposureNoiseBoost < 0.0 || i.LowComposureNoiseBoost > 2.0 then
                    yield "Intelligence.LowComposureNoiseBoost must be in [0, 2]"

                if i.PreReceptionMinAnticipation < 0.0 || i.PreReceptionMinAnticipation > 100.0 then
                    yield "Intelligence.PreReceptionMinAnticipation must be in [0, 100]"

                if i.OneTouchLayoffBonus < 0.0 || i.OneTouchLayoffBonus > 1.0 then
                    yield "Intelligence.OneTouchLayoffBonus must be in [0, 1]"

                if i.OrientedTurnCarryBonus < 0.0 || i.OrientedTurnCarryBonus > 1.0 then
                    yield "Intelligence.OrientedTurnCarryBonus must be in [0, 1]"

                if not (i.CounterPassBonus >= 0.0 && i.CounterPassBonus <= 1.0) then
                    yield "Intelligence.CounterPassBonus must be in [0, 1]"

                if i.OffBallValueWeight < 0.0 || i.OffBallValueWeight > 2.0 then
                    yield "Intelligence.OffBallValueWeight must be in [0, 2]"

                if i.DecoyDragRadius < 1.0<meter> || i.DecoyDragRadius > 25.0<meter> then
                    yield "Intelligence.DecoyDragRadius must be in [1, 25] m"

                if i.CoverShadowEscapeWeight < 0.0 || i.CoverShadowEscapeWeight > 2.0 then
                    yield "Intelligence.CoverShadowEscapeWeight must be in [0, 2]"

                if i.RestDefenseMinDefenders < 1 || i.RestDefenseMinDefenders > 5 then
                    yield "Intelligence.RestDefenseMinDefenders must be in [1, 5]"

                if i.RotationSwapRadius < 4.0<meter> || i.RotationSwapRadius > 40.0<meter> then
                    yield "Intelligence.RotationSwapRadius must be in [4, 40] m"

                if i.CalloutRadius < 4.0<meter> || i.CalloutRadius > 50.0<meter> then
                    yield "Intelligence.CalloutRadius must be in [4, 50] m"

                if i.LeadershipCalloutThreshold < 0.0 || i.LeadershipCalloutThreshold > 100.0 then
                    yield "Intelligence.LeadershipCalloutThreshold must be in [0, 100]"

                if i.SweeperSweepMargin < 0.0<second> || i.SweeperSweepMargin > 2.0<second> then
                    yield "Intelligence.SweeperSweepMargin must be in [0, 2] s"

                if i.SweeperMaxRange < 5.0<meter> || i.SweeperMaxRange > 45.0<meter> then
                    yield "Intelligence.SweeperMaxRange must be in [5, 45] m" ]
            @ [ let m = config.Manager

                for name, value in
                    [ "Winning", m.ConditionThresholdWinning
                      "Drawing", m.ConditionThresholdDrawing
                      "Losing", m.ConditionThresholdLosing ] do
                    if not (System.Double.IsFinite value) || value < 0.0 || value > 1.0 then
                        yield $"Manager.ConditionThreshold{name} must be in [0, 1]"

                if
                    config.Match.EventWindowCapacity < 1
                    || config.Match.EventWindowCapacity > 100000
                then
                    yield "Match.EventWindowCapacity must be in [1, 100000]"

                if
                    config.Actions.PerceptionRadius <= 0.0<meter>
                    || config.Actions.PerceptionRadius > 105.0<meter>
                then
                    yield "Actions.PerceptionRadius must be in (0, 105] m" ]
            @ validateScout config.Scout
            @ validateCounter config.Counter
            @ validateRivalManager config.RivalManager
            @ validateTransfer config.Transfer
            @ FootballEngine.Domain.WorldConfig.validate config.World
            @ validateTactics config.TacticalTradeoffs
            @ validateTraining config.Training

        if List.isEmpty errs then Ok() else Error errs
