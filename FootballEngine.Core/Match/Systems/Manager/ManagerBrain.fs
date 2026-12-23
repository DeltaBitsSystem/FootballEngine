namespace FootballEngine.Core.Match

/// A change of plan by the other side, as a coach would name it from the bench.
[<Struct; RequireQualifiedAccess>]
type OpponentChange =
    | PushedUp
    | PressedHarder
    | SatBack
    | WentLong

/// What a rival manager sees when he looks at the match, already reduced to the numbers his decision needs.
[<Struct>]
type ManagerRead =
    {
        Minute: int
        /// Goals scored minus goals conceded by his side.
        ScoreDiff: int
        /// Share of the recent xG he created, -1 (all theirs) to 1 (all his), before his own misjudgement.
        Momentum: float
        MinutesSinceMove: int
        /// A goal or a red card since his last move.
        EventSinceMove: bool
        OwnRedSinceReview: bool
        Current: ManagerShift voption
        /// What is hurting his side, as the play shows it.
        Diagnosis: CausalDiagnosis
        /// What he makes of the other side's latest change of plan, once he has worked it out.
        Opponent: OpponentChange voption
    }

/// A rival manager's decision: the shift he announces, the directive that carries it and the changes that go with it.
[<Struct>]
type ManagerMove =
    {
        Shift: ManagerShift
        Directive: DirectiveKind
        /// Multiplies the tactical shift of the move: parking the bus asks for twice the retreat of defending.
        Intensity: float
        Intent: SubstitutionIntent
    }

/// The decision rules of a rival manager, free of any match state so they can be tested on a table of reads.
module ManagerBrain =

    let private clamp (lo: float) (hi: float) (v: float) = max lo (min hi v)

    let private lerp (a: float) (b: float) (t: float) = a + (b - a) * t

    /// Minutes between a goal, a red card or half-time and the review it causes: slow readers and calm coaches wait.
    let reactionDelayMinutes (cfg: RivalManagerConfig) (profile: ManagerProfile) : float =
        cfg.MaxReactionDelayMin
        * (1.0 - float profile.Reading)
        * (1.0 - float profile.Temperament * cfg.TemperamentHaste)

    /// Whole-minute review time: a review can only happen on a minute the coach can act in.
    let reviewMinuteAfter (cfg: RivalManagerConfig) (profile: ManagerProfile) (minute: int) : int =
        minute + int (ceil (reactionDelayMinutes cfg profile))

    /// Hotheads change the plan again sooner than calm coaches do.
    let minutesBetweenMoves (cfg: RivalManagerConfig) (profile: ManagerProfile) : int =
        int (
            round (
                lerp
                    (float cfg.MinMinutesBetweenMoves)
                    (float cfg.HotheadMinutesBetweenMoves)
                    (float profile.Temperament)
            )
        )

    /// Momentum from the decayed xG each side created; the epsilon keeps a quiet spell from reading as a siege.
    let momentum (cfg: RivalManagerConfig) (xgFor: float) (xgAgainst: float) : float =
        (xgFor - xgAgainst) / (xgFor + xgAgainst + cfg.MomentumEpsilon)

    let private move shift directive intensity intent : ManagerMove voption =
        ValueSome
            { Shift = shift
              Directive = directive
              Intensity = intensity
              Intent = intent }

    /// Minutes from the other side's change of plan to his answer: a hothead answers sooner, a poor reader later.
    let answerDelayMinutes (cfg: RivalManagerConfig) (profile: ManagerProfile) : float =
        lerp cfg.AnswerMinutesBlunt cfg.AnswerMinutesSharp (float profile.Reading)
        * (1.0 - float profile.Temperament * cfg.TemperamentHaste)

    /// Signed change of each dial a coach can name, on the engine's 0..1 scale.
    let private dialChanges (seen: TacticsConfig) (now: TacticsConfig) =
        let line = float (now.DefensiveLine - seen.DefensiveLine) / 40.0
        let mentality = float (now.Mentality - seen.Mentality)

        struct (line,
                float (now.PressIntensity - seen.PressIntensity),
                max -line -mentality,
                float (now.Directness - seen.Directness))

    let private largest struct (pushed, pressed, sat, long) : struct (OpponentChange * float) =
        let mutable best = struct (OpponentChange.PushedUp, pushed)

        for struct (change, size) in
            [| struct (OpponentChange.PressedHarder, pressed)
               struct (OpponentChange.SatBack, sat)
               struct (OpponentChange.WentLong, long) |] do
            let struct (_, top) = best

            if size > top then
                best <- struct (change, size)

        best

    /// Whether the other side's plan has moved enough since he last took it in for him to notice.
    let opponentChanged (cfg: RivalManagerConfig) (seen: TacticsConfig) (now: TacticsConfig) : bool =
        let struct (_, size) = largest (dialChanges seen now)
        size >= cfg.OpponentChangeMin

    /// The change he believes he saw. `noise` holds one standard-normal draw per dial; the worse he reads the game, the
    /// more they blur what changed.
    let readOpponent
        (cfg: RivalManagerConfig)
        (profile: ManagerProfile)
        (seen: TacticsConfig)
        (now: TacticsConfig)
        (struct (n1, n2, n3, n4): struct (float * float * float * float))
        : OpponentChange voption =
        let struct (pushed, pressed, sat, long) = dialChanges seen now
        let blur = cfg.AnswerNoise * (1.0 - float profile.Reading)

        let struct (change, size) =
            largest struct (pushed + n1 * blur, pressed + n2 * blur, sat + n3 * blur, long + n4 * blur)

        if size >= cfg.OpponentChangeMin then
            ValueSome change
        else
            ValueNone

    /// Shifts that correct or answer one thing. The score drives the others, and those come first.
    let isAdjustment (shift: ManagerShift) : bool =
        match shift with
        | ManagerShift.DropOff
        | ManagerShift.GoLong
        | ManagerShift.GuardFlanks
        | ManagerShift.StretchPlay
        | ManagerShift.AttackBehind
        | ManagerShift.PlayOverPress
        | ManagerShift.OpenBlock
        | ManagerShift.GuardDepth -> true
        | ManagerShift.ChaseGame
        | ManagerShift.AllOut
        | ManagerShift.ProtectLead
        | ManagerShift.WeatherStorm
        | ManagerShift.TakeInitiative
        | ManagerShift.BackToPlan
        | ManagerShift.RedCardReshape -> false

    /// The plan a shift makes of the starting one; always measured from it, so a chain of shifts never compounds.
    let shifted
        (cfg: RivalManagerConfig)
        (shift: ManagerShift)
        (intensity: float)
        (plan: TacticsConfig)
        : TacticsConfig =
        let dial (value: float32) delta =
            float32 (clamp 0.0 1.0 (float value + delta * intensity))

        let lineBy delta =
            float32 (clamp 15.0 70.0 (float plan.DefensiveLine + delta * intensity))

        let push mentality line =
            { plan with
                Mentality = dial plan.Mentality mentality
                DefensiveLine = lineBy line }

        let correction, answer = cfg.CorrectionShift, cfg.AnswerShift

        match shift with
        | ManagerShift.BackToPlan -> plan
        | ManagerShift.ChaseGame -> push cfg.ChaseMentalityShift cfg.AttackLineShift
        | ManagerShift.AllOut -> push cfg.AllOutMentalityShift cfg.AttackLineShift
        | ManagerShift.TakeInitiative -> push cfg.InitiativeMentalityShift cfg.AttackLineShift
        | ManagerShift.ProtectLead -> push -cfg.ProtectMentalityDrop -cfg.DefendLineShift
        | ManagerShift.WeatherStorm -> push -cfg.StormMentalityDrop -cfg.DefendLineShift
        | ManagerShift.RedCardReshape -> push -cfg.RedCardMentalityDrop -cfg.DefendLineShift
        | ManagerShift.DropOff
        | ManagerShift.GuardDepth -> push 0.0 -cfg.DefendLineShift
        | ManagerShift.GoLong ->
            { plan with
                Directness = dial plan.Directness correction
                Tempo = dial plan.Tempo correction }
        | ManagerShift.GuardFlanks ->
            { plan with
                Width = dial plan.Width -correction
                PressIntensity = dial plan.PressIntensity correction }
        | ManagerShift.StretchPlay ->
            { plan with
                Mentality = dial plan.Mentality correction
                Width = dial plan.Width correction }
        | ManagerShift.AttackBehind ->
            { plan with
                Directness = dial plan.Directness answer
                Tempo = dial plan.Tempo answer }
        | ManagerShift.PlayOverPress ->
            { plan with
                Directness = dial plan.Directness answer
                Width = dial plan.Width answer }
        | ManagerShift.OpenBlock ->
            { plan with
                Mentality = dial plan.Mentality answer
                Width = dial plan.Width answer }

    let private correctionFor (diagnosis: CausalDiagnosis) : ManagerShift voption =
        match diagnosis with
        | ExposedBehindLine -> ValueSome ManagerShift.DropOff
        | ChokedInBuildup -> ValueSome ManagerShift.GoLong
        | OverrunOnLeftFlank
        | OverrunOnRightFlank -> ValueSome ManagerShift.GuardFlanks
        | StarvedInBox -> ValueSome ManagerShift.StretchPlay
        | NoDiagnosis -> ValueNone

    let private answerTo (change: OpponentChange) : ManagerShift =
        match change with
        | OpponentChange.PushedUp -> ManagerShift.AttackBehind
        | OpponentChange.PressedHarder -> ManagerShift.PlayOverPress
        | OpponentChange.SatBack -> ManagerShift.OpenBlock
        | OpponentChange.WentLong -> ManagerShift.GuardDepth

    /// `noise` is a standard-normal draw: the coach misjudges the momentum by it, scaled by how badly he reads the game.
    let decide
        (cfg: RivalManagerConfig)
        (profile: ManagerProfile)
        (read: ManagerRead)
        (noise: float)
        : ManagerMove voption =
        let boldness = float profile.Boldness
        let reading = float profile.Reading

        let perceived =
            clamp -1.0 1.0 (read.Momentum + noise * cfg.ReadNoise * (1.0 - reading))

        let current = read.Current
        let isCurrent shift = ValueOption.contains shift current

        let chaseMinute =
            int (round (lerp (float cfg.ChaseMinuteCautious) (float cfg.ChaseMinuteBold) boldness))

        let protectMinute =
            int (round (lerp (float cfg.ProtectMinuteCautious) (float cfg.ProtectMinuteBold) boldness))

        let adjustable = current |> ValueOption.forall isAdjustment

        let answer =
            if adjustable then
                read.Opponent
                |> ValueOption.map answerTo
                |> ValueOption.filter (isCurrent >> not)
            else
                ValueNone

        let losing = read.ScoreDiff < 0
        let leading = read.ScoreDiff > 0

        if read.OwnRedSinceReview && not (isCurrent ManagerShift.RedCardReshape) then
            // A red card cannot wait for the pause between moves: ten men change shape now.
            move ManagerShift.RedCardReshape DirectiveKind.Defend 1.0 SubstitutionIntent.Defend
        elif
            read.MinutesSinceMove < minutesBetweenMoves cfg profile
            && not read.EventSinceMove
        then
            ValueNone
        elif
            losing
            && read.ScoreDiff >= -1
            && read.Minute >= cfg.AllOutMinute
            && boldness >= cfg.AllOutBoldness
            && not (isCurrent ManagerShift.AllOut)
        then
            move ManagerShift.AllOut DirectiveKind.Attack 1.0 SubstitutionIntent.Attack
        elif
            losing
            && read.Minute >= chaseMinute
            && not (isCurrent ManagerShift.ChaseGame)
            && not (isCurrent ManagerShift.AllOut)
        then
            move ManagerShift.ChaseGame DirectiveKind.Attack 1.0 SubstitutionIntent.Attack
        elif
            leading
            && read.Minute >= protectMinute
            && not (isCurrent ManagerShift.ProtectLead)
        then
            if boldness <= cfg.ParkBusBoldness then
                move ManagerShift.ProtectLead DirectiveKind.ParkTheBus 2.0 SubstitutionIntent.Defend
            else
                move ManagerShift.ProtectLead DirectiveKind.Defend 1.0 SubstitutionIntent.Defend
        elif answer.IsSome then
            move answer.Value DirectiveKind.Balanced 1.0 SubstitutionIntent.Keep
        elif
            read.Minute >= cfg.ReadSettleMinute
            && perceived <= -cfg.StormMomentum
            && not losing
            && not (isCurrent ManagerShift.WeatherStorm)
            && not (isCurrent ManagerShift.ProtectLead)
        then
            move ManagerShift.WeatherStorm DirectiveKind.Defend 1.0 SubstitutionIntent.Defend
        elif
            read.Minute >= cfg.ReadSettleMinute
            && perceived >= cfg.InitiativeMomentum
            && read.ScoreDiff = 0
            && boldness >= cfg.InitiativeBoldness
            && not (isCurrent ManagerShift.TakeInitiative)
        then
            move ManagerShift.TakeInitiative DirectiveKind.Attack 1.0 SubstitutionIntent.Attack
        else
            // The cause of the current shift is gone: the coach returns to the plan he started with.
            let causeGone =
                match current with
                | ValueSome ManagerShift.ChaseGame
                | ValueSome ManagerShift.AllOut -> not losing
                | ValueSome ManagerShift.ProtectLead -> not leading
                | ValueSome ManagerShift.WeatherStorm -> perceived > -cfg.StormMomentum * 0.5
                | ValueSome ManagerShift.TakeInitiative ->
                    read.ScoreDiff <> 0 || perceived < cfg.InitiativeMomentum * 0.5
                | ValueSome _
                | ValueNone -> false

            if causeGone then
                move ManagerShift.BackToPlan DirectiveKind.Balanced 0.0 SubstitutionIntent.Keep
            elif adjustable && reading >= cfg.DiagnosisReadingMin then
                match correctionFor read.Diagnosis with
                | ValueSome shift when not (isCurrent shift) ->
                    move shift DirectiveKind.Balanced 1.0 SubstitutionIntent.Keep
                | _ -> ValueNone
            else
                ValueNone
