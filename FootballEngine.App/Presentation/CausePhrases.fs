namespace FootballEngine

open FootballEngine.Core.Match
open FootballEngine.Domain

/// One sentence per cause, said from the manager's side of the match. The match on `MatchCause` has no
/// wildcard so a new cause cannot reach the page without its sentence.
module CausePhrases =

    let private tr key parameters = Localization.resolve key parameters

    let private counted one many (count: int) =
        if count = 1 then
            tr one []
        else
            tr many [ "count", string count ]

    let private goals =
        counted TranslationKey.CauseGoalsOne TranslationKey.CauseGoalsMany

    let private shots =
        counted TranslationKey.CauseShotsOne TranslationKey.CauseShotsMany

    let private assists =
        counted TranslationKey.CauseAssistsOne TranslationKey.CauseAssistsMany

    let private shift =
        function
        | ManagerShift.ChaseGame -> TranslationKey.ShiftChaseGame
        | ManagerShift.AllOut -> TranslationKey.ShiftAllOut
        | ManagerShift.ProtectLead -> TranslationKey.ShiftProtectLead
        | ManagerShift.WeatherStorm -> TranslationKey.ShiftWeatherStorm
        | ManagerShift.TakeInitiative -> TranslationKey.ShiftTakeInitiative
        | ManagerShift.BackToPlan -> TranslationKey.ShiftBackToPlan
        | ManagerShift.RedCardReshape -> TranslationKey.ShiftRedCardReshape

    let private answer =
        function
        | ManagerAnswer.AttackTiredDefender -> TranslationKey.AnswerAttackTiredDefender
        | ManagerAnswer.AttackBeatenDefender -> TranslationKey.AnswerAttackBeatenDefender
        | ManagerAnswer.OverTheTop -> TranslationKey.AnswerOverTheTop
        | ManagerAnswer.StretchDeepBlock -> TranslationKey.AnswerStretchDeepBlock
        | ManagerAnswer.DropLine -> TranslationKey.AnswerDropLine
        | ManagerAnswer.GoLonger -> TranslationKey.AnswerGoLonger
        | ManagerAnswer.ShieldFlank -> TranslationKey.AnswerShieldFlank
        | ManagerAnswer.CommitForward -> TranslationKey.AnswerCommitForward

    /// The manager's own side reads as "your team"; the other side, or both when he did not play, by club name.
    let private team (gs: GameState) (fixture: MatchFixture) (side: FootballEngine.Core.Match.ClubSide) =
        let clubId =
            if side = FootballEngine.Core.Match.ClubSide.Home then
                fixture.HomeClubId
            else
                fixture.AwayClubId

        if clubId = gs.UserClubId then
            tr TranslationKey.CauseYourTeam []
        else
            gs.Clubs |> Map.tryFind clubId |> Option.map _.Name |> Option.defaultValue ""

    let private player (gs: GameState) (id: PlayerId) =
        GameState.playerName gs id |> Option.defaultValue (string (int id))

    let sentence (gs: GameState) (fixture: MatchFixture) (clock: ReportClock) (cause: MatchCause) : string =
        let team = team gs fixture
        let player = player gs

        match cause with
        | MatchCause.TiredAndKept(side, who, tiredAt, conceded) ->
            tr
                TranslationKey.CauseTired
                [ "team", team side
                  "player", player who
                  "minute", MatchReport.minuteLabel clock tiredAt
                  "goals", goals conceded ]
        | MatchCause.SquadFatigue(side, players, firstAt, conceded) ->
            let names =
                match players |> List.map player with
                | [ a; b ] ->
                    if Localization.active () = Locale.Es then
                        $"{a} y {b}"
                    else
                        $"{a} and {b}"
                | a :: b :: rest ->
                    if Localization.active () = Locale.Es then
                        $"{a}, {b} y {rest.Length} más"
                    else
                        $"{a}, {b} and {rest.Length} more"
                | single -> String.concat ", " single

            tr
                TranslationKey.CauseSquadFatigue
                [ "team", team side
                  "minute", MatchReport.minuteLabel clock firstAt
                  "players", names
                  "goals", goals conceded ]
        | MatchCause.BeatenAndKept(side, who, beatenAt, conceded) ->
            tr
                TranslationKey.CauseBeaten
                [ "team", team side
                  "player", player who
                  "minute", MatchReport.minuteLabel clock beatenAt
                  "goals", goals conceded ]
        | MatchCause.Finishing(side, scored, xG) ->
            tr
                (if float scored > xG then
                     TranslationKey.CauseClinical
                 else
                     TranslationKey.CauseWasteful)
                [ "team", team side; "goals", goals scored; "xg", xG.ToString("0.0") ]
        | MatchCause.Woodwork(side, count) ->
            tr TranslationKey.CauseWoodwork [ "team", team side; "shots", shots count ]
        | MatchCause.SetPieceGoals(side, scored) ->
            tr TranslationKey.CauseSetPieces [ "team", team side; "goals", goals scored ]
        | MatchCause.ManDown(side, who, conceded) ->
            tr TranslationKey.CauseManDown [ "team", team side; "player", player who; "goals", goals conceded ]
        | MatchCause.PlanChange(side, change, scored) ->
            tr
                TranslationKey.CausePlanChange
                [ "team", team side; "shift", tr (shift change) []; "goals", goals scored ]
        | MatchCause.RivalRead(side, change, target, scored) ->
            let name = target |> Option.map player |> Option.defaultValue ""

            tr
                TranslationKey.CauseRivalRead
                [ "team", team side
                  "answer", tr (answer change) [ "name", name ]
                  "goals", goals scored ]
        | MatchCause.SubstituteDecided(side, who, scored, assisted) ->
            let contribution =
                match scored > 0, assisted > 0 with
                | true, true ->
                    if Localization.active () = Locale.Es then
                        $"{goals scored} y {assists assisted}"
                    else
                        $"{goals scored} and {assists assisted}"
                | true, false -> goals scored
                | false, _ -> assists assisted

            if Localization.active () = Locale.Es then
                $"{player who} entró desde el banco y fue decisivo para {team side}: {contribution}."
            else
                $"{player who} came off the bench and decided it for {team side}: {contribution}."
        | MatchCause.WingCrosses(side, scored) ->
            tr TranslationKey.CauseWing [ "team", team side; "goals", goals scored ]

    /// What the manager can do about it next time; None when the cause went his way or nothing he decides changes it.
    let advice (userSide: FootballEngine.Core.Match.ClubSide) (cause: MatchCause) : string option =
        let ifSo condition key =
            if condition then Some(tr key []) else None

        match cause with
        | MatchCause.TiredAndKept(side, _, _, _) -> ifSo (side = userSide) TranslationKey.AdviceTired
        | MatchCause.SquadFatigue(side, _, _, _) -> ifSo (side = userSide) TranslationKey.AdviceSquadFatigue
        | MatchCause.BeatenAndKept(side, _, _, _) -> ifSo (side = userSide) TranslationKey.AdviceBeaten
        | MatchCause.Finishing(side, scored, xG) ->
            ifSo (side = userSide && float scored < xG) TranslationKey.AdviceWasteful
        | MatchCause.Woodwork _ -> None
        | MatchCause.SetPieceGoals(side, _) -> ifSo (side <> userSide) TranslationKey.AdviceSetPieces
        | MatchCause.ManDown(side, _, _) -> ifSo (side = userSide) TranslationKey.AdviceManDown
        | MatchCause.PlanChange(side, _, _)
        | MatchCause.RivalRead(side, _, _, _) -> ifSo (side <> userSide) TranslationKey.AdviceRivalPlan
        | MatchCause.SubstituteDecided _ -> None
        | MatchCause.WingCrosses(side, _) -> ifSo (side <> userSide) TranslationKey.AdviceWing
