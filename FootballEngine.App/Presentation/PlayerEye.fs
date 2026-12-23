namespace FootballEngine

open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.World.Supervisors

/// The one door every screen uses to read a player, so no page can show a rating the manager has no way to know.
module PlayerEye =

    // Difficulty does not touch the scouting rules, so any save reads the same ones.
    let private rules = lazy ((CareerBalance.forSave None).World.Engine)

    // Reading the staff once per world keeps a list of a hundred players cheap; the world is immutable, so the
    // reference is a sound key.
    let mutable private cache: (GameState * (Player -> PlayerSight)) option = None

    let scoutingRules () : ScoutingConfig = rules.Force().Scouting

    let reader (gs: GameState) : Player -> PlayerSight =
        match cache with
        | Some(known, read) when obj.ReferenceEquals(known, gs) -> read
        | _ ->
            let read = PlayerSight.reader (rules.Force()) gs
            cache <- Some(gs, read)
            read

    /// "174" when it is known, "160 a 176" when it is a judgement.
    let range (value: int * int) : string =
        let low, high = value

        if low = high then
            string low
        else
            Localization.resolveVariant
                "range"
                "{low} a {high}"
                "{low} to {high}"
                [ "low", string low; "high", string high ]

    /// The wage the user's club would offer him, read off what the manager believes of him.
    let wage (club: Club) (sight: PlayerSight) : Money =
        PlayerSight.wage (rules.Force()) club sight

    /// The terms the user's club may sign a free agent on, or why it may not.
    let freeAgent (gs: GameState) (player: Player) : Result<FreeAgentTerms, FreeAgentRefusal> =
        FreeAgency.agree (rules.Force()) gs gs.UserClubId player

    let potential (sight: PlayerSight) : string =
        sight.Potential |> Option.map range |> Option.defaultValue "?"

    /// A price read off a guess is a guess too, and says so.
    let worth (sight: PlayerSight) : string =
        let price = Formatters.money (PlayerSight.worth sight)

        if PlayerSight.isExact sight.Skill then
            price
        else
            $"~{price}"

    let source (sight: PlayerSight) : string =
        match sight.Source with
        | SightSource.OwnSquad -> Localization.resolve TranslationKey.SightOwn []
        | SightSource.Report confidence ->
            Localization.resolve
                TranslationKey.SightReport
                [ "confidence", string (int (System.Math.Round(confidence * 100.0))) ]
        | SightSource.Hearsay -> Localization.resolve TranslationKey.SightHearsay []

    /// The error of each attribute hangs on its slot, so the groups are listed here once for every page: the same
    /// attribute read in two places with two errors would give its real value away.
    let private group (sight: PlayerSight) (slot: int) (rows: (TranslationKey * int) list) =
        rows
        |> List.mapi (fun index (key, value) ->
            Localization.resolve key [], PlayerSight.attribute sight (slot + index) value)

    let goalkeeping (sight: PlayerSight) : (string * (int * int)) list =
        let p = sight.Player

        group
            sight
            0
            [ TranslationKey.AttrReflexes, p.Goalkeeping.Reflexes
              TranslationKey.AttrHandling, p.Goalkeeping.Handling
              TranslationKey.AttrKicking, p.Goalkeeping.Kicking
              TranslationKey.AttrOneOnOne, p.Goalkeeping.OneOnOne
              TranslationKey.AttrAerialReach, p.Goalkeeping.AerialReach ]

    let technical (sight: PlayerSight) : (string * (int * int)) list =
        let p = sight.Player

        group
            sight
            0
            [ TranslationKey.AttrFinishing, p.Technical.Finishing
              TranslationKey.AttrDribbling, p.Technical.Dribbling
              TranslationKey.AttrPassing, p.Technical.Passing
              TranslationKey.AttrBallControl, p.Technical.BallControl
              TranslationKey.AttrTackling, p.Technical.Tackling
              TranslationKey.AttrMarking, p.Technical.Marking
              TranslationKey.AttrCrossing, p.Technical.Crossing
              TranslationKey.AttrHeading, p.Technical.Heading ]

    let physical (sight: PlayerSight) : (string * (int * int)) list =
        let p = sight.Player

        group
            sight
            10
            [ TranslationKey.AttrAcceleration, p.Physical.Acceleration
              TranslationKey.AttrPace, p.Physical.Pace
              TranslationKey.AttrAgility, p.Physical.Agility
              TranslationKey.AttrBalance, p.Physical.Balance
              TranslationKey.AttrJumpingReach, p.Physical.JumpingReach
              TranslationKey.AttrStamina, p.Physical.Stamina
              TranslationKey.AttrStrength, p.Physical.Strength ]

    let mental (sight: PlayerSight) : (string * (int * int)) list =
        let p = sight.Player

        group
            sight
            20
            [ TranslationKey.AttrVision, p.Mental.Vision
              TranslationKey.AttrComposure, p.Mental.Composure
              TranslationKey.AttrPositioning, p.Mental.Positioning
              TranslationKey.AttrWorkRate, p.Mental.WorkRate
              TranslationKey.AttrConcentration, p.Mental.Concentration
              TranslationKey.AttrBravery, p.Mental.Bravery
              TranslationKey.AttrLeadership, p.Mental.Leadership ]
