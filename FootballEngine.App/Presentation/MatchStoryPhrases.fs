namespace FootballEngine

open FootballEngine.Core.Match
open FootballEngine.Domain

[<RequireQualifiedAccess>]
type GoalStepStage =
    | Context
    | Origin
    | Break
    | Finish

type GoalStepView =
    { Stage: GoalStepStage
      Label: string
      Text: string }

/// Turns per-goal causal chains (A -> B -> C -> D) and team assessments into crisp Spanish or English football prose.
/// Every match is exhaustive (no wildcards) so any new tactical step or insight gets its own phrasing.
module MatchStoryPhrases =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private player (gs: GameState) (id: PlayerId) =
        GameState.playerName gs id |> Option.defaultValue $"#{int id}"

    let private laneText (lane: PitchLane) =
        match lane with
        | PitchLane.LeftFlank -> es' "la banda izquierda" "the left flank"
        | PitchLane.RightFlank -> es' "la banda derecha" "the right flank"
        | PitchLane.Center -> es' "el carril central" "the center"

    let private zoneText (zone: ShotZone) =
        match zone with
        | ShotZone.SixYardBox -> es' "el área chica" "the six-yard box"
        | ShotZone.BoxCenter -> es' "el corazón del área" "the center of the box"
        | ShotZone.BoxWide -> es' "un costado del área" "an angle inside the box"
        | ShotZone.OutsideBox -> es' "afuera del área" "outside the box"

    let private setPieceText (kind: SetPieceKind) =
        match kind with
        | SetPieceKind.Corner -> es' "Córner" "Corner"
        | SetPieceKind.FreeKick -> es' "Tiro libre" "Free kick"
        | SetPieceKind.IndirectFreeKick -> es' "Tiro libre indirecto" "Indirect free kick"
        | SetPieceKind.Penalty -> es' "Penal" "Penalty"
        | SetPieceKind.ThrowIn -> es' "Lateral" "Throw-in"
        | SetPieceKind.GoalKick -> es' "Saque de arco" "Goal kick"
        | SetPieceKind.KickOff -> es' "Saque inicial" "Kick-off"
        | SetPieceKind.DroppedBall -> es' "Bote a tierra" "Dropped ball"

    let private routineText (routine: AttackingRoutine) =
        match routine with
        | AttackingRoutine.Mixed -> es' "al punto penal" "to the penalty spot"
        | AttackingRoutine.NearPost -> es' "al primer palo" "to the near post"
        | AttackingRoutine.FarPost -> es' "al segundo palo" "to the far post"
        | AttackingRoutine.Short -> es' "en corto" "played short"

    let private patternText (pattern: AttackPattern) =
        match pattern with
        | AttackPattern.ThirdMan -> es' "triangulación con tercer hombre" "third-man combination"
        | AttackPattern.AttractSwitch -> es' "cambio de frente tras atraer marca" "attract-and-switch move"
        | AttackPattern.ExploitDepth -> es' "ataque a la espalda de la línea" "depth run in behind"
        | AttackPattern.SecureProgression -> es' "progresión asociada" "controlled build-up"

    let private plural (count: int) (oneEs: string) (manyEs: string) (oneEn: string) (manyEn: string) =
        if count = 1 then
            es' $"1 {oneEs}" $"1 {oneEn}"
        else
            es' $"{count} {manyEs}" $"{count} {manyEn}"

    let private goalsWord n = plural n "gol" "goles" "goal" "goals"

    let private assistsWord n =
        plural n "asistencia" "asistencias" "assist" "assists"

    let private timesWord n = plural n "vez" "veces" "time" "times"

    let private redsWord n =
        plural n "expulsión" "expulsiones" "red card" "red cards"

    let private transitionReasonText (scoringTeam: string) (reason: TransitionReason option) =
        match reason with
        | Some TransitionReason.Outnumbered ->
            es'
                "La defensa quedó en inferioridad numérica en el retroceso"
                "The defence was caught outnumbered in transition"
        | Some TransitionReason.MissingCover ->
            es' "La zaga quedó sin cobertura en el repliegue" "The back line was caught without cover"
        | Some TransitionReason.DepthThreat ->
            es'
                $"{scoringTeam} atacó el espacio a la espalda de la última línea"
                $"{scoringTeam} attacked the space in behind the high line"
        | Some TransitionReason.PressureBroken ->
            es'
                "La presión tras pérdida fue superada y se abrió la cancha"
                "The counter-press was beaten, opening the pitch"
        | Some TransitionReason.ArrivalTooLate ->
            es' "La presión llegó tarde y dejó tiempo para pensar" "The press arrived late, leaving time on the ball"
        | Some TransitionReason.TacticalRestraint
        | Some TransitionReason.LocalAdvantage
        | Some TransitionReason.AwaitingAssessment
        | Some TransitionReason.PressWindowElapsed
        | None ->
            es'
                "Transición defensiva rota antes de acomodar líneas"
                "Defensive transition broke down before the shape set"

    let private answerText (gs: GameState) (scoringTeam: string) (answer: ManagerAnswer) (target: PlayerId option) =
        let name = target |> Option.map (player gs) |> Option.defaultValue ""

        match answer with
        | ManagerAnswer.AttackTiredDefender ->
            es'
                $"{scoringTeam} detectó el desgaste y cargó el juego sobre {name}"
                $"{scoringTeam} targeted exhausted {name}"
        | ManagerAnswer.AttackBeatenDefender ->
            es'
                $"{scoringTeam} insistió por el sector de {name}, superado en los duelos"
                $"{scoringTeam} kept targeting {name}, beaten in duels"
        | ManagerAnswer.OverTheTop ->
            es'
                $"{scoringTeam} ajustó para lanzar pelotas a la espalda de la línea adelantada"
                $"{scoringTeam} adjusted to play balls in behind the high line"
        | ManagerAnswer.StretchDeepBlock ->
            es'
                $"{scoringTeam} abrió la cancha para estirar el bloque bajo"
                $"{scoringTeam} stretched the deep block out wide"
        | ManagerAnswer.DropLine ->
            es'
                $"{scoringTeam} retrasó su línea y apostó a salir rápido"
                $"{scoringTeam} dropped its line to spring out quickly"
        | ManagerAnswer.GoLonger ->
            es' $"{scoringTeam} salteó la presión con envíos largos" $"{scoringTeam} bypassed the press by going longer"
        | ManagerAnswer.ShieldFlank ->
            es'
                $"{scoringTeam} cerró su banda débil y retomó el control"
                $"{scoringTeam} shielded its weak flank and regained control"
        | ManagerAnswer.CommitForward ->
            es'
                $"{scoringTeam} sumó gente en ataque para cargar el área"
                $"{scoringTeam} pushed extra numbers into the attack"

    let private shiftText (scoringTeam: string) (shift: ManagerShift) =
        match shift with
        | ManagerShift.ChaseGame ->
            es' $"{scoringTeam} adelantó líneas buscando el empate" $"{scoringTeam} pushed higher chasing the game"
        | ManagerShift.AllOut ->
            es' $"{scoringTeam} se volcó al ataque en busca del gol" $"{scoringTeam} went all-out in search of a goal"
        | ManagerShift.ProtectLead ->
            es'
                $"{scoringTeam} se ordenó para cuidar la ventaja y golpear de contra"
                $"{scoringTeam} set up to protect the lead and hit on the break"
        | ManagerShift.WeatherStorm ->
            es'
                $"{scoringTeam} se replegó para resistir el empuje rival"
                $"{scoringTeam} sat deep to weather the pressure"
        | ManagerShift.TakeInitiative ->
            es'
                $"{scoringTeam} tomó la iniciativa para asumir el protagonismo"
                $"{scoringTeam} took the initiative to force the tempo"
        | ManagerShift.BackToPlan ->
            es'
                $"{scoringTeam} volvió a su plan original con mayor control"
                $"{scoringTeam} returned to its original plan with composure"
        | ManagerShift.RedCardReshape ->
            es' $"{scoringTeam} reacomodó el dibujo tras la expulsión" $"{scoringTeam} reshaped after the red card"

    let private contextStep
        (gs: GameState)
        (clock: ReportClock)
        (scoringTeam: string)
        (ctx: GoalContext)
        : GoalStepView =
        let text =
            match ctx with
            | GoalContext.ConcedingManDown sent ->
                es'
                    $"El equipo que defendía jugaba con diez por la roja a {player gs sent}"
                    $"Defending side was down to ten after {player gs sent}'s red card"
            | GoalContext.RivalPlanApplied(answer, target) -> answerText gs scoringTeam answer target
            | GoalContext.ExhaustedDefenderExposed(defender, tiredAt, lane) ->
                let minLbl = MatchReport.minuteLabel clock tiredAt

                es'
                    $"{player gs defender} seguía agotado desde el {minLbl} y la jugada entró por su sector ({laneText lane})"
                    $"{player gs defender} was exhausted from {minLbl} and the move attacked his side ({laneText lane})"
            | GoalContext.BeatenDefenderExposed(defender, beatenAt, lane) ->
                let minLbl = MatchReport.minuteLabel clock beatenAt

                es'
                    $"{player gs defender} venía siendo superado desde el {minLbl} por {laneText lane}"
                    $"{player gs defender} had been repeatedly beaten since {minLbl} on {laneText lane}"
            | GoalContext.ManagerShiftActive shift -> shiftText scoringTeam shift

        { Stage = GoalStepStage.Context
          Label = es' "CONTEXTO" "CONTEXT"
          Text = text }

    let private originStep (gs: GameState) (origin: GoalOrigin) : GoalStepView =
        let text =
            match origin with
            | GoalOrigin.SetPiece(kind, routine, taker) ->
                let baseName = setPieceText kind

                let routinePart =
                    routine |> Option.map (fun r -> " " + routineText r) |> Option.defaultValue ""

                let takerPart =
                    taker
                    |> Option.map (fun p -> es' $" ejecutado por {player gs p}" $" taken by {player gs p}")
                    |> Option.defaultValue ""

                $"{baseName}{routinePart}{takerPart}"
            | GoalOrigin.HighTurnover(winner, loser, lane) ->
                match loser with
                | Some l ->
                    es'
                        $"Recuperación alta de {player gs winner} ante {player gs l} en {laneText lane}"
                        $"High regain by {player gs winner} off {player gs l} on {laneText lane}"
                | None ->
                    es'
                        $"Recuperación alta de {player gs winner} en campo rival ({laneText lane})"
                        $"High regain by {player gs winner} in the opposition half ({laneText lane})"
            | GoalOrigin.Turnover(winner, loser, lane) ->
                match loser with
                | Some l ->
                    es'
                        $"Robo de {player gs winner} sobre {player gs l} por {laneText lane}"
                        $"Turnover won by {player gs winner} off {player gs l} on {laneText lane}"
                | None ->
                    es'
                        $"Recuperación de {player gs winner} por {laneText lane}"
                        $"Ball won back by {player gs winner} on {laneText lane}"
            | GoalOrigin.CounterPressRegain lane ->
                es'
                    $"Presión tras pérdida recuperó la pelota al instante por {laneText lane}"
                    $"Immediate counter-press regain on {laneText lane}"
            | GoalOrigin.FastCounter(passes, lane) ->
                if passes >= 2 then
                    es'
                        $"Contragolpe vertical de {passes} pases lanzado por {laneText lane}"
                        $"Fast {passes}-pass counter-attack launched down {laneText lane}"
                else
                    es'
                        $"Salida rápida de contra desde campo propio por {laneText lane}"
                        $"Direct counter-attack from deep down {laneText lane}"
            | GoalOrigin.CollectiveMove(pattern, passes, lane) ->
                if passes >= 2 then
                    es'
                        $"Ataque colectivo ({patternText pattern}) hilvanado en {passes} pases por {laneText lane}"
                        $"Collective attack ({patternText pattern}) over {passes} passes via {laneText lane}"
                else
                    es'
                        $"Ataque colectivo ({patternText pattern}) por {laneText lane}"
                        $"Collective attack ({patternText pattern}) via {laneText lane}"
            | GoalOrigin.OpenBuildUp(passes, lane) ->
                es'
                    $"Posesión elaborada de {passes} pases progresando por {laneText lane}"
                    $"Open-play build-up of {passes} passes progressing through {laneText lane}"
            | GoalOrigin.SecondPhaseAfterClearance(clearer, priorPasses, lane) ->
                match clearer, priorPasses >= 2 with
                | Some def, true ->
                    es'
                        $"Despeje corto de {player gs def} tras una secuencia de {priorPasses} pases; la jugada siguió viva por {laneText lane}"
                        $"Half-clearance by {player gs def} after a {priorPasses}-pass move kept play alive on {laneText lane}"
                | Some def, false ->
                    es'
                        $"Despeje corto de {player gs def} que dejó la pelota viva por {laneText lane}"
                        $"Poor clearance by {player gs def} left the ball loose on {laneText lane}"
                | None, true ->
                    es'
                        $"Ataque sostenido ({priorPasses} pases) que continuó vivo tras un rechazo en {laneText lane}"
                        $"Sustained attack ({priorPasses} passes) kept alive after a deflection on {laneText lane}"
                | None, false ->
                    es'
                        $"Rechazo corto de la defensa que volvió a quedar en {laneText lane}"
                        $"Short defensive clearance dropped back into {laneText lane}"
            | GoalOrigin.SecondPhaseSetPiece kind ->
                let sp = (setPieceText kind).ToLowerInvariant()

                es'
                    $"Segunda jugada tras {sp} que la defensa no logró despejar"
                    $"Second phase after a {sp} that the defence failed to clear"
            | GoalOrigin.ReboundScramble lane ->
                es'
                    $"Rebote suelto tras un remate previo por {laneText lane}"
                    $"Loose rebound from an earlier attempt via {laneText lane}"
            | GoalOrigin.LooseBall lane ->
                es' $"Balón dividido ganado en {laneText lane}" $"Broken play won in {laneText lane}"

        { Stage = GoalStepStage.Origin
          Label = es' "ORIGEN" "ORIGIN"
          Text = text }

    let private breakStep (gs: GameState) (scoringTeam: string) (brk: GoalBreak) : GoalStepView =
        let text =
            match brk with
            | GoalBreak.TransitionBroken reason -> transitionReasonText scoringTeam reason
            | GoalBreak.DribbleElimination(dribbler, lane) ->
                es'
                    $"{player gs dribbler} eliminó a su marca con un regate por {laneText lane}"
                    $"{player gs dribbler} beat his marker with a dribble down {laneText lane}"
            | GoalBreak.LineBrokenByPass(passer, receiver, misreadBy) ->
                match receiver, misreadBy with
                | Some r, Some opp ->
                    es'
                        $"Pase filtrado de {player gs passer} hacia {player gs r} que descolocó a {player gs opp}"
                        $"Line-breaking pass by {player gs passer} to {player gs r}, catching {player gs opp} out"
                | None, Some opp ->
                    es'
                        $"Pase entre líneas de {player gs passer} que dejó mal parado a {player gs opp}"
                        $"Incisive pass by {player gs passer} that caught {player gs opp} out of position"
                | Some r, None ->
                    es'
                        $"Pase profundo de {player gs passer} rompiendo líneas hacia {player gs r}"
                        $"Penetrating pass from {player gs passer} breaking lines into {player gs r}"
                | None, None ->
                    es'
                        $"Envío vertical de {player gs passer} que rompió la defensa"
                        $"Vertical pass by {player gs passer} breaking the defensive line"
            | GoalBreak.WingDelivery(crosser, lane) ->
                es'
                    $"Centro al área de {player gs crosser} desde {laneText lane}"
                    $"Cross into the box by {player gs crosser} from {laneText lane}"
            | GoalBreak.AerialDominance(winner, loser) ->
                es'
                    $"{player gs winner} se impuso en el duelo aéreo frente a {player gs loser}"
                    $"{player gs winner} beat {player gs loser} in the aerial duel"
            | GoalBreak.KeeperRebound keeper ->
                es'
                    $"Rebote cedido por {player gs keeper} que quedó vivo en el área"
                    $"Rebound parried by {player gs keeper} left loose in the box"
            | GoalBreak.WoodworkRebound ->
                es'
                    "El remate previo dio en el palo y el rebote quedó servido"
                    "Previous strike came off the woodwork straight into the danger zone"

        { Stage = GoalStepStage.Break
          Label = es' "QUIEBRE" "BREAK"
          Text = text }

    let private finishStep (gs: GameState) (finish: GoalFinish) : GoalStepView =
        let formatStrike scorer assist zone (xG: float) isHeader isSub clinical =
            let who =
                scorer
                |> Option.map (player gs)
                |> Option.defaultValue (es' "El atacante" "The attacker")

            let subTag =
                if isSub then
                    es' " (ingresado desde el banco)" " (off the bench)"
                else
                    ""

            let action =
                if isHeader then
                    es' "Cabezazo" "Header"
                elif clinical then
                    es' "Definición clínica" "Clinical finish"
                else
                    es' "Remate" "Strike"

            let assistPart =
                assist
                |> Option.map (fun a -> es' $" tras asistencia de {player gs a}" $" assisted by {player gs a}")
                |> Option.defaultValue ""

            let xgText = xG.ToString("0.00")

            es'
                $"{action} de {who}{subTag} desde {zoneText zone}{assistPart} ({xgText} xG)"
                $"{action} by {who}{subTag} from {zoneText zone}{assistPart} ({xgText} xG)"

        let text =
            match finish with
            | GoalFinish.CleanStrike(scorer, assist, zone, xG, isHeader, isSub) ->
                formatStrike scorer assist zone xG isHeader isSub false
            | GoalFinish.ClinicalStrike(scorer, assist, zone, xG, isHeader, isSub) ->
                formatStrike scorer assist zone xG isHeader isSub true
            | GoalFinish.PenaltyStrike scorer ->
                let who =
                    scorer
                    |> Option.map (player gs)
                    |> Option.defaultValue (es' "El ejecutante" "The taker")

                es' $"Ejecución certera de penal de {who}" $"Clinical penalty conversion by {who}"
            | GoalFinish.CrossIntoNet(scorer, lane) ->
                let who =
                    scorer
                    |> Option.map (player gs)
                    |> Option.defaultValue (es' "El lanzador" "The crosser")

                es'
                    $"Centro cerrado de {who} desde {laneText lane} que sorprendió al arquero y se metió"
                    $"Whipped cross by {who} from {laneText lane} that beat the goalkeeper directly"
            | GoalFinish.ScrambleFinish(scorer, zone, isSub) ->
                let who =
                    scorer
                    |> Option.map (player gs)
                    |> Option.defaultValue (es' "El atacante" "The attacker")

                let subTag =
                    if isSub then
                        es' " (ingresado desde el banco)" " (off the bench)"
                    else
                        ""

                es'
                    $"{who}{subTag} aprovechó el balón suelto y la empujó desde {zoneText zone}"
                    $"{who}{subTag} reacted quickest to turn in the loose ball from {zoneText zone}"
            | GoalFinish.OwnGoalError defender ->
                es'
                    $"Gol en contra de {player gs defender} al intentar despejar"
                    $"Own goal by {player gs defender} under pressure"

        { Stage = GoalStepStage.Finish
          Label = es' "DEFINICIÓN" "FINISH"
          Text = text }

    /// Produces the ordered A -> B -> C -> D steps of one goal chain.
    let goalSteps (gs: GameState) (clock: ReportClock) (scoringTeam: string) (chain: GoalChain) : GoalStepView list =
        [ match chain.Context with
          | Some ctx -> yield contextStep gs clock scoringTeam ctx
          | None -> ()
          yield originStep gs chain.Origin
          for brk in chain.Breaks do
              yield breakStep gs scoringTeam brk
          yield finishStep gs chain.Finish ]

    let strengthText (item: TeamStrength) : string =
        match item with
        | TeamStrength.ChanceCreation(xG, onTarget, shots) ->
            let xgStr = xG.ToString("0.00")

            es'
                $"Generó peligro sostenido: {xgStr} xG con {onTarget} tiros al arco en {shots} intentos."
                $"Sustained threat: {xgStr} xG with {onTarget} shots on target from {shots} attempts."
        | TeamStrength.ClinicalFinishing(goals, xG) ->
            let xgStr = xG.ToString("0.00")

            es'
                $"Contundencia letal: convirtió {goalsWord goals} con solo {xgStr} xG."
                $"Clinical edge: scored {goalsWord goals} from just {xgStr} xG."
        | TeamStrength.PossessionControl(possPct, passAcc, collective) ->
            if collective >= 3 then
                es'
                    $"Manejó el ritmo ({possPct}%% posesión, {passAcc}%% pases) y completó {collective} ataques colectivos."
                    $"Controlled the tempo ({possPct}%% possession, {passAcc}%% passing) with {collective} completed team moves."
            else
                es'
                    $"Manejó la pelota con criterio: {possPct}%% de posesión y {passAcc}%% de precisión en pases."
                    $"Controlled possession cleanly: {possPct}%% share at {passAcc}%% pass accuracy."
        | TeamStrength.HighPressing(recoveries, highRegainGoals) ->
            if highRegainGoals >= 1 then
                es'
                    $"Presión agresiva: {recoveries} recuperaciones y {goalsWord highRegainGoals} tras robo alto."
                    $"Aggressive press: {recoveries} regains and {goalsWord highRegainGoals} straight from high turnovers."
            else
                es'
                    $"Trabajo defensivo activo: sumó {recoveries} recuperaciones entre quites e intercepciones."
                    $"Active ball winning: {recoveries} combined tackles and interceptions."
        | TeamStrength.LethalTransitions(counterGoals, breaks) ->
            match counterGoals > 0, breaks > 0 with
            | true, true ->
                es'
                    $"Letal en transiciones: rompió la presión {timesWord breaks} y marcó {goalsWord counterGoals} a campo abierto."
                    $"Lethal in transition: broke the press {timesWord breaks} and scored {goalsWord counterGoals} in open space."
            | true, false ->
                es'
                    $"Aprovechó los espacios en transición: marcó {goalsWord counterGoals} a campo abierto."
                    $"Exploited transition space: scored {goalsWord counterGoals} on the break."
            | false, _ ->
                es'
                    $"Salió rápido tras recuperar: superó la presión rival {timesWord breaks}."
                    $"Quick vertical outlets: broke the opposition press {timesWord breaks}."
        | TeamStrength.FlankThreat(lane, crosses, crossGoals) ->
            if crossGoals >= 1 then
                es'
                    $"Hizo daño por {laneText lane}: {crosses} centros y {goalsWord crossGoals} por esa vía."
                    $"Dangerous down {laneText lane}: {crosses} crosses and {goalsWord crossGoals} from deliveries."
            else
                es'
                    $"Desbordó seguido por {laneText lane}, cargando el área con {crosses} centros."
                    $"Consistent width down {laneText lane}, supplying {crosses} crosses into the box."
        | TeamStrength.SetPieceThreat(goals, corners) ->
            es'
                $"Sacó ventaja de la pelota parada: {goalsWord goals} en {corners} córners y faltas."
                $"Set-piece threat paid off: {goalsWord goals} across {corners} corners and free kicks."
        | TeamStrength.AerialControl(wonPct, won, total) ->
            es'
                $"Dominó el juego aéreo: ganó {won} de {total} duelos ({wonPct}%%)."
                $"Dominated in the air: won {won} of {total} aerial duels ({wonPct}%%)."
        | TeamStrength.KeeperWall(saves, prevented) ->
            let prevStr = prevented.ToString("0.00")

            es'
                $"El arquero sostuvo al equipo: {saves} atajadas (~{prevStr} goles evitados)."
                $"Goalkeeper stood tall: {saves} saves (~{prevStr} goals prevented)."
        | TeamStrength.BenchImpact(goals, assists) ->
            match goals > 0, assists > 0 with
            | true, true ->
                es'
                    $"Acertó con los cambios: el banco aportó {goalsWord goals} y {assistsWord assists}."
                    $"Impactful substitutions: the bench produced {goalsWord goals} and {assistsWord assists}."
            | true, false ->
                es'
                    $"Acertó con los cambios: el banco aportó {goalsWord goals}."
                    $"Impactful substitutions: the bench produced {goalsWord goals}."
            | false, _ ->
                es'
                    $"Acertó con los cambios: el banco aportó {assistsWord assists}."
                    $"Impactful substitutions: the bench produced {assistsWord assists}."
        | TeamStrength.SolidDefence(oppShots, oppXG) ->
            let xgStr = oppXG.ToString("0.00")

            es'
                $"Bloque sólido: limitó al rival a solo {oppShots} remates ({xgStr} xG)."
                $"Compact defensive block: restricted the opponent to {oppShots} shots ({xgStr} xG)."
        | TeamStrength.PhysicalEndurance rivalExhausted ->
            es'
                $"Sostuvo la intensidad los 90' mientras el rival terminó con {rivalExhausted} jugadores fundidos."
                $"Maintained intensity for 90' while the opponent finished with {rivalExhausted} exhausted players."

    let weaknessText (gs: GameState) (clock: ReportClock) (item: TeamWeakness) : string =
        match item with
        | TeamWeakness.BluntAttack(shots, onTarget, xG) ->
            let xgStr = xG.ToString("0.00")

            es'
                $"Poco peso ofensivo: apenas {shots} remates ({onTarget} al arco) y {xgStr} xG."
                $"Lacked attacking punch: only {shots} shots ({onTarget} on target) for {xgStr} xG."
        | TeamWeakness.WastefulFinishing(goals, xG) ->
            let xgStr = xG.ToString("0.00")

            es'
                $"Perdonó demasiado: generó {xgStr} xG pero solo convirtió {goals}."
                $"Wasteful in front of goal: created {xgStr} xG but scored only {goals}."
        | TeamWeakness.SloppyPassing(passAcc, turnovers) ->
            es'
                $"Impreciso en salida: {passAcc}%% en pases y {turnovers} pérdidas ante presión rival."
                $"Sloppy in possession: {passAcc}%% pass accuracy with {turnovers} turnovers."
        | TeamWeakness.TransitionVulnerability(broken, goals) ->
            match goals > 0, broken > 0 with
            | true, true ->
                es'
                    $"Sufrió al retroceder: le rompieron la presión {timesWord broken} y recibió {goalsWord goals} en transición."
                    $"Exposed in transition: press beaten {timesWord broken}, conceding {goalsWord goals} on the break."
            | true, false ->
                es'
                    $"Quedó mal parado en el retroceso y recibió {goalsWord goals} en transición."
                    $"Caught out in defensive transition, conceding {goalsWord goals} in open space."
            | false, _ ->
                es'
                    $"Quedó mal parado tras pérdida: le superaron la presión {timesWord broken}."
                    $"Caught out after losing the ball: counter-press beaten {timesWord broken}."
        | TeamWeakness.FlankExposed(lane, crosses, goals) ->
            if goals >= 1 then
                es'
                    $"Sufrió por {laneText lane}: permitió {crosses} centros y {goalsWord goals} desde ese costado."
                    $"Exposed on {laneText lane}: allowed {crosses} crosses and {goalsWord goals} from that wing."
            else
                es'
                    $"Concedió demasiados centros ({crosses}) por {laneText lane}."
                    $"Allowed too many crosses ({crosses}) down {laneText lane}."
        | TeamWeakness.SetPieceVulnerability conceded ->
            es'
                $"Fragilidad a balón parado: recibió {goalsWord conceded} de jugada detenida."
                $"Vulnerable at set pieces: conceded {goalsWord conceded} from dead balls."
        | TeamWeakness.AerialWeakness(wonPct, lost, total) ->
            es'
                $"Perdió por arriba: cedió {lost} de {total} duelos aéreos (solo {wonPct}%% ganados)."
                $"Beaten in the air: lost {lost} of {total} aerial duels ({wonPct}%% won)."
        | TeamWeakness.PhysicalCollapse(count, firstAt) ->
            let minLbl = MatchReport.minuteLabel clock firstAt

            es'
                $"Se cayó físicamente: {count} jugadores llegaron al límite (el primero en el {minLbl})."
                $"Faded physically: {count} players hit exhaustion (first at {minLbl})."
        | TeamWeakness.DisciplineCost(reds, yellows, fouls) ->
            if reds >= 1 then
                es'
                    $"Indisciplina determinante: {redsWord reds}, {yellows} amarillas y {fouls} faltas."
                    $"Costly discipline: {redsWord reds}, {yellows} yellows and {fouls} fouls."
            else
                es'
                    $"Demasiadas infracciones: {fouls} faltas y {yellows} amarillas que cortaron el ritmo."
                    $"Too many fouls: {fouls} conceded with {yellows} bookings disrupting the rhythm."
        | TeamWeakness.DefenderExposed(defender, beatenTimes) ->
            es'
                $"{player gs defender} quedó expuesto en el 1 contra 1 (superado {timesWord beatenTimes})."
                $"{player gs defender} was repeatedly exposed 1v1 (beaten {timesWord beatenTimes})."

    let goalsSectionTitle () =
        es' "Cómo llegaron los goles" "How the goals happened"

    let goalsEmptyText () =
        es' "Sin goles en el partido." "No goals were scored in this match."

    let balanceSectionTitle () =
        es' "Qué hizo bien y qué hizo mal cada equipo" "What each team did well and poorly"

    let didWellTitle () = es' "Qué hizo bien" "What worked"

    let didPoorlyTitle () = es' "Qué hizo mal" "What went wrong"

    let nothingStandout () =
        es' "Sin quiebres marcados en este rubro." "No standout issues in this area."
