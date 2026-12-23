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
        | ManagerShift.DropOff -> TranslationKey.ShiftDropOff
        | ManagerShift.GoLong -> TranslationKey.ShiftGoLong
        | ManagerShift.GuardFlanks -> TranslationKey.ShiftGuardFlanks
        | ManagerShift.StretchPlay -> TranslationKey.ShiftStretchPlay
        | ManagerShift.AttackBehind -> TranslationKey.ShiftAttackBehind
        | ManagerShift.PlayOverPress -> TranslationKey.ShiftPlayOverPress
        | ManagerShift.OpenBlock -> TranslationKey.ShiftOpenBlock
        | ManagerShift.GuardDepth -> TranslationKey.ShiftGuardDepth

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
        | MatchCause.SubstituteDecided(side, who, scored, assisted) ->
            tr
                TranslationKey.CauseSubstitute
                [ "team", team side
                  "player", player who
                  "goals", goals scored
                  "assists", assists assisted ]
        | MatchCause.WingCrosses(side, scored) ->
            tr TranslationKey.CauseWing [ "team", team side; "goals", goals scored ]
