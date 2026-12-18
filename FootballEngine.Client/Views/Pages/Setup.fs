namespace FootballEngine.Views

open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Settings
open FootballEngine.Routing
open FootballEngine.Views.Ui

module SetupView =

    let private flagCode (flagEmoji: string option) (countryCode: string) : string =
        let decodeEmoji (value: string) =
            let scalars = value.EnumerateRunes() |> Seq.map _.Value |> Seq.toArray

            if
                scalars.Length = 2
                && scalars.[0] >= 0x1F1E6
                && scalars.[0] <= 0x1F1FF
                && scalars.[1] >= 0x1F1E6
                && scalars.[1] <= 0x1F1FF
            then
                let first = char (int 'a' + (scalars.[0] - 0x1F1E6))
                let second = char (int 'a' + (scalars.[1] - 0x1F1E6))
                Some($"{first}{second}")
            elif scalars.Length >= 5 && scalars.[0] = 0x1F3F4 then
                let tag =
                    scalars
                    |> Array.skip 1
                    |> Array.takeWhile (fun v -> v >= 0xE0061 && v <= 0xE007A)
                    |> Array.map (fun v -> char (int 'a' + (v - 0xE0061)))
                    |> System.String

                match tag with
                | "gbeng" -> Some "gb-eng"
                | "gbsct" -> Some "gb-sct"
                | "gbwls" -> Some "gb-wls"
                | _ -> None
            else
                None

        match flagEmoji |> Option.bind decodeEmoji with
        | Some iso -> iso
        | None ->
            match countryCode.Trim().ToUpperInvariant() with
            | "ARG" -> "ar"
            | "AUS" -> "au"
            | "BRA" -> "br"
            | "CHI" -> "cl"
            | "CHN" -> "cn"
            | "COL" -> "co"
            | "CRC" -> "cr"
            | "EGY" -> "eg"
            | "ENG" -> "gb-eng"
            | "ESP" -> "es"
            | "FIJ" -> "fj"
            | "FRA" -> "fr"
            | "GER" -> "de"
            | "GHA" -> "gh"
            | "GUA" -> "gt"
            | "HON" -> "hn"
            | "ITA" -> "it"
            | "JPN" -> "jp"
            | "KOR" -> "kr"
            | "KSA" -> "sa"
            | "MAR" -> "ma"
            | "MEX" -> "mx"
            | "NGA" -> "ng"
            | "NZL" -> "nz"
            | "PNG" -> "pg"
            | "RSA" -> "za"
            | "SCO" -> "gb-sct"
            | "SOL" -> "sb"
            | "URU" -> "uy"
            | "USA" -> "us"
            | "VAN" -> "vu"
            | "WAL" -> "gb-wls"
            | other when other.Length = 2 -> other.ToLowerInvariant()
            | other -> other.ToLowerInvariant()

    let private tr key = Localization.resolve key []

    let private send (message: SetupMsg) (dispatch: Msg -> unit) = dispatch (AppMsgs.Msg.SetupMsg message)

    /// The countries of the resolved data snapshot, as the choosing screens see them.
    let private materializedCountries (state: State) : CountryData list =
        match state.ResolvedData with
        | None -> []
        | Some resolved ->
            match ResolvedWorldData.materialize resolved with
            | Result.Ok world -> world.Countries
            | Result.Error _ -> []

    let private selectedCountryData (state: State) : CountryData option =
        state.Setup.SelectedCountry
        |> Option.bind (fun code ->
            materializedCountries state
            |> List.tryFind (fun country -> country.Country.Code = code))

    let private styleLabel (style: TeamEmphasis) : string =
        match style with
        | EmHighPress -> tr TranslationKey.SetupStyleHighPress
        | EmPossession -> tr TranslationKey.SetupStylePossession
        | EmAttack -> tr TranslationKey.SetupStyleAttack
        | EmDefense -> tr TranslationKey.SetupStyleDefense
        | EmSetPieces -> tr TranslationKey.SetupStyleSetPieces
        | EmRecovery -> tr TranslationKey.SetupStyleRecovery

    let private difficultyLabel (difficulty: DifficultyPreset option) : string =
        match difficulty with
        | None -> tr TranslationKey.SetupDifficultyDefault
        | Some DifficultyPreset.Classic -> tr TranslationKey.SetupDifficultyClassic
        | Some DifficultyPreset.Realistic -> tr TranslationKey.SetupDifficultyRealistic
        | Some DifficultyPreset.Arcade -> tr TranslationKey.SetupDifficultyArcade
        | Some DifficultyPreset.Custom -> tr TranslationKey.SetupDifficultyCustom

    /// The page sits on the background and scrolls as one column, centred, as the original did.
    let private shell (content: Element list) : Element =
        ScrollContainer.create
            (Palette.uiTheme ())
            [ widthFill; heightFill; background (fill Palette.bgMain) ]
            [ vstack
                  [ widthFill
                    maxWidth 1040f
                    alignSelf Align.Center
                    padding 32f
                    paddingTop 44f
                    gap 28f ]
                  ([ vstack
                         [ gap 6f; alignSelf Align.Center; align Align.Center ]
                         [ displayColor (tr TranslationKey.AppTitle) 44.0 Palette.textMain []
                           hstack
                               [ width 48f
                                 height 2f
                                 alignSelf Align.Center
                                 background (fill Palette.accent) ]
                               []
                           Ui.eyebrowColor (tr TranslationKey.SetupEyebrow) Palette.textMuted [] ] ]
                   @ content) ]

    let private stepDivider (labelText: string) : Element =
        hstack
            [ widthFill; gap 12f; align Align.Center ]
            [ hstack [ height 1f; flex 1f; background (fill Palette.border) ] []
              Ui.eyebrowColor labelText Palette.textMuted [] ]

    let private heading (title: string) (description: string) : Element =
        vstack
            [ gap 6f ]
            [ label (Palette.display 26f Palette.textMain) title []
              Ui.body 13f Palette.textMuted description [ textWrap true ] ]

    let private navRow
        (backStep: SetupStep option)
        (next: (string * SetupMsg) option)
        (dispatch: Msg -> unit)
        : Element =
        hstack
            [ widthFill; gap 10f; paddingTop 8f; align Align.Center ]
            [ match backStep with
              | Some step ->
                  Ui.ghostButton (tr TranslationKey.Back) (Some IconKind.ArrowLeft) (fun () ->
                      send (SetupMsg.GoToStep step) dispatch)
              | None ->
                  Ui.ghostButton (tr TranslationKey.Cancel) (Some IconKind.Close) (fun () ->
                      send SetupMsg.CancelSetup dispatch)
              hstack [ flex 1f ] []
              match next with
              | Some(labelText, message) ->
                  Ui.primaryButton labelText (Some IconKind.ArrowRight) (fun () -> send message dispatch)
              | None -> () ]

    // ---- Main menu -------------------------------------------------------------------------------

    let private menuCard (icon: IconKind) (title: string) (description: string) (action: unit -> unit) : Element =
        Ui.card
            [ flex 1f
              padding 30f
              gap 10f
              align Align.Center
              cursor Fenix.Platform.Cursor.Hand
              onClick action ]
            [ UiIcons.draw icon 40f Palette.textMain
              Ui.displayColor title 26.0 Palette.accent [ textAlign TextAlign.Center ]
              label (Palette.body 12f Palette.textMuted) description [ textAlign TextAlign.Center; textWrap true ] ]

    let private mainMenu (state: State) (dispatch: Msg -> unit) : Element =
        vstack
            [ widthFill; gap 18f ]
            [ stepDivider (tr TranslationKey.SetupStepStart)
              heading (tr TranslationKey.SetupStartTitle) (tr TranslationKey.SetupStartSub)
              if not state.ModLoadErrors.IsEmpty then
                  Ui.banner
                      Ui.BannerLevel.Error
                      (tr TranslationKey.SetupWorldNotReady)
                      (String.concat " · " state.ModLoadErrors)
                      IconKind.AlertCircleOutline
              hstack
                  [ widthFill; gap 12f ]
                  [ menuCard
                        IconKind.PlayCircleOutline
                        (tr TranslationKey.NewCareer)
                        (tr TranslationKey.SetupNewCareerSub)
                        (fun () -> send (SetupMsg.GoToStep SetupStep.CountrySelection) dispatch)
                    menuCard
                        IconKind.FolderOutline
                        (tr TranslationKey.LoadGame)
                        (tr TranslationKey.SetupLoadGameSub)
                        (fun () -> send SetupMsg.OpenLoadGame dispatch)
                    menuCard
                        IconKind.FileDocumentEditOutline
                        (tr TranslationKey.SetupModEditor)
                        (tr TranslationKey.SetupModEditorSub)
                        (fun () -> dispatch (Navigate Route.ModEditor)) ] ]

    // ---- Country and league ----------------------------------------------------------------------

    /// One country as a card: the flag, the name and the league status, with the two actions the original offered.
    let private countryCard (state: State) (country: CountryData) (dispatch: Msg -> unit) : Element =
        let code = country.Country.Code
        let isPrimary = state.Setup.SelectedCountry = Some code
        let isSecondary = state.Setup.SecondaryCountries |> List.contains code

        let statusKey, statusColor =
            if isPrimary then
                TranslationKey.SetupPrimaryLeague, Palette.accent
            elif isSecondary then
                TranslationKey.SetupSimulated, Palette.accentAlt
            else
                TranslationKey.SetupNotActive, Palette.textMuted

        let borderStyle =
            let base' =
                Palette.stroke (
                    if isPrimary then Palette.accent
                    elif isSecondary then Palette.accentAlt
                    else Palette.border
                )

            { base' with
                Width = (if isPrimary || isSecondary then 2f else 1f) }

        let mainButton =
            if isPrimary then
                Ui.primaryButton (tr TranslationKey.SetupMainChosen) None ignore
            else
                Ui.secondaryButton (tr TranslationKey.SetupSetMain) None (fun () ->
                    send (SetupMsg.SelectPrimaryCountry code) dispatch)

        let secondaryButton =
            if isPrimary then
                Ui.secondaryButtonWithState (tr TranslationKey.SetupAddSimulated) None (ControlState.Disabled "") ignore
            elif isSecondary then
                Ui.secondaryButton (tr TranslationKey.SetupRemoveSimulated) None (fun () ->
                    send (SetupMsg.ToggleSecondaryCountry code) dispatch)
            else
                Ui.secondaryButton (tr TranslationKey.SetupAddSimulated) None (fun () ->
                    send (SetupMsg.ToggleSecondaryCountry code) dispatch)

        Ui.card
            [ flex 1f; padding 15f; gap 0f; border borderStyle ]
            [ hstack
                  [ widthFill; gap 14f; align Align.Center ]
                  [ Flag.create (flagCode country.Country.Flag country.Country.Code) [ width 36f ]
                    vstack
                        [ gap 3f; flex 1f ]
                        [ label (Palette.bodyBold 16f Palette.textMain) country.Country.Name [ textMaxLines 1 ]
                          Ui.eyebrowColor (tr statusKey) statusColor [] ]
                    vstack [ gap 6f; shrink 0f; width 150f ] [ mainButton; secondaryButton ] ] ]

    let private countryRows (state: State) (countries: CountryData list) (dispatch: Msg -> unit) : Element =
        let pairs =
            countries
            |> List.chunkBySize 2
            |> List.map (fun pair ->
                hstack
                    [ widthFill; gap 12f; align Align.Start ]
                    [ for country in pair -> countryCard state country dispatch ])

        vstack [ widthFill; gap 12f ] pairs

    /// A confederation's header. Its countries sit below while the group is open; a search opens every match.
    let private confederationGroup
        (state: State)
        (confederation: string)
        (countries: CountryData list)
        (searching: bool)
        (dispatch: Msg -> unit)
        : Element =
        let expanded =
            searching || List.contains confederation state.Setup.ExpandedConfederations

        let clubs = countries |> List.sumBy (fun country -> country.Clubs.Length)

        let summary =
            Localization.resolve
                TranslationKey.SetupConfederationSummary
                [ "countries", string countries.Length; "clubs", string clubs ]

        vstack
            [ widthFill; gap 12f ]
            [ hstack
                  [ widthFill
                    gap 10f
                    align Align.Center
                    cursor (
                        if searching then
                            Fenix.Platform.Cursor.Default
                        else
                            Fenix.Platform.Cursor.Hand
                    )
                    onClick (fun () ->
                        if not searching then
                            send (SetupMsg.ToggleConfederation confederation) dispatch) ]
                  [ UiIcons.draw
                        (if expanded then
                             IconKind.ChevronDown
                         else
                             IconKind.ChevronRight)
                        16f
                        Palette.textMuted
                    label (Palette.display 18f Palette.textMain) (confederation.ToUpperInvariant()) []
                    label (Palette.body 12f Palette.textMuted) summary [ textMaxLines 1 ] ]
              if expanded then
                  countryRows state (countries |> List.sortBy _.Country.Name) dispatch ]

    let private countryGroups (state: State) (dispatch: Msg -> unit) : Element =
        let query = state.Setup.CountrySearch.Trim().ToLowerInvariant()
        let searching = query <> ""

        let groups =
            materializedCountries state
            |> List.filter (fun country ->
                query = ""
                || country.Country.Name.ToLowerInvariant().Contains query
                || country.Country.Code.ToLowerInvariant().Contains query)
            |> List.groupBy (fun country -> DomainEncoders.confederationToString country.Country.Confederation)
            |> List.sortBy fst

        vstack
            [ widthFill; gap 14f ]
            [ TextInput.create
                  (Palette.uiTheme ())
                  state.Setup.CountrySearch
                  (tr TranslationKey.SetupCountrySearch)
                  [ widthFill; height 42f ]
                  (fun text -> send (SetupMsg.SearchCountries text) dispatch)
              if groups.IsEmpty then
                  Ui.card
                      [ widthFill ]
                      [ Ui.emptyState
                            IconKind.Magnify
                            (tr TranslationKey.SetupNoCountryMatch)
                            (tr TranslationKey.SetupNoCountryMatchSub) ]
              else
                  vstack
                      [ widthFill; gap 20f ]
                      [ for confederation, countries in groups ->
                            confederationGroup state confederation countries searching dispatch ] ]

    let private leagueChoices (state: State) (dispatch: Msg -> unit) : Element =
        let body =
            match selectedCountryData state with
            | None -> label (Palette.body 13f Palette.textMuted) (tr TranslationKey.SetupPickCountryFirst) []
            | Some country ->
                let choices =
                    country.LeagueNames
                    |> List.mapi (fun level name ->
                        let count =
                            country.Clubs
                            |> List.filter (fun club -> club.LeagueLevel = level)
                            |> List.length

                        level, name, count)
                    |> List.filter (fun (_, _, count) -> count > 0)

                vstack
                    [ widthFill; gap 8f ]
                    [ for level, name, clubCount in choices do
                          let selected = state.Setup.SelectedLeagueLevel = Some level

                          hstack
                              [ widthFill
                                paddingHorizontal 14f
                                paddingVertical 11f
                                gap 10f
                                align Align.Center
                                cornerRadius 8f
                                background (
                                    fill (
                                        if selected then
                                            Palette.accent.WithOpacity 0.12f
                                        else
                                            Palette.bgElevated
                                    )
                                )
                                border (stroke (if selected then Palette.accent else Palette.borderStrong))
                                cursor Fenix.Platform.Cursor.Hand
                                onClick (fun () -> send (SetupMsg.SelectLeague level) dispatch) ]
                              [ label
                                    (Palette.bodyBold 13.5f (if selected then Palette.accent else Palette.textMain))
                                    $"{level + 1}. {name}"
                                    [ flex 1f; textMaxLines 1 ]
                                label
                                    (Palette.body 12f Palette.textMuted)
                                    (Localization.resolve TranslationKey.SetupClubCount [ "count", string clubCount ])
                                    [] ] ]

        Ui.card
            [ widthFill; padding 14f; gap 10f ]
            [ Ui.eyebrowColor (tr TranslationKey.SetupLeagueHeading) Palette.textDim []
              body ]

    // ---- Manager ---------------------------------------------------------------------------------

    let private styleChoice (state: State) (style: TeamEmphasis) (dispatch: Msg -> unit) : Element =
        let selected = state.Setup.ManagementStyle = Some style

        hstack
            [ flex 1f
              height 48f
              align Align.Center
              justify Justify.Center
              cornerRadius 8f
              background (
                  fill (
                      if selected then
                          Palette.accent.WithOpacity 0.12f
                      else
                          Palette.bgCard
                  )
              )
              border (stroke (if selected then Palette.accent else Palette.border))
              cursor Fenix.Platform.Cursor.Hand
              onClick (fun () -> send (SetupMsg.SelectManagementStyle style) dispatch) ]
            [ label
                  (Palette.bodyBold 13f (if selected then Palette.accent else Palette.textMain))
                  (styleLabel style)
                  [ textAlign TextAlign.Center; textMaxLines 1 ] ]

    let private styleGrid (state: State) (dispatch: Msg -> unit) : Element =
        let styles =
            [ EmPossession; EmHighPress; EmAttack; EmDefense; EmSetPieces; EmRecovery ]

        vstack
            [ widthFill; gap 10f ]
            [ for row in styles |> List.chunkBySize 3 ->
                  hstack [ widthFill; gap 10f ] [ for style in row -> styleChoice state style dispatch ] ]

    // ---- Club ------------------------------------------------------------------------------------

    let private clubRow (index: int) (club: ClubEntry) (selected: bool) (dispatch: Msg -> unit) : Element =
        hstack
            [ widthFill
              height 46f
              paddingRight 16f
              gap 12f
              align Align.Center
              background (
                  fill (
                      if selected then
                          Palette.accent.WithOpacity 0.12f
                      else
                          Color.Transparent
                  )
              )
              borderBottom (stroke Palette.border)
              cursor Fenix.Platform.Cursor.Hand
              onClick (fun () -> send (SetupMsg.SelectClub club.Name) dispatch) ]
            [ hstack
                  [ width 3f
                    height 46f
                    background (fill (if selected then Palette.accent else Color.Transparent)) ]
                  []
              label (Palette.body 12f Palette.textMuted) (string (index + 1)) [ width 26f; textAlign TextAlign.Right ]
              label
                  (Palette.bodyBold 14f (if selected then Palette.accent else Palette.textMain))
                  club.Name
                  [ flex 1f; textMaxLines 1 ]
              label
                  (Palette.body 12f Palette.textMuted)
                  (club.Reputation
                   |> Option.map string
                   |> Option.defaultValue (tr TranslationKey.SetupUnrated))
                  [ textAlign TextAlign.Right ] ]

    let private clubList (state: State) (dispatch: Msg -> unit) : Element =
        match selectedCountryData state, state.Setup.SelectedLeagueLevel with
        | Some country, Some level ->
            let clubs =
                country.Clubs
                |> List.filter (fun club -> club.LeagueLevel = level)
                |> List.sortByDescending (fun club -> club.Reputation |> Option.defaultValue 0)

            Ui.card
                [ widthFill; overflow Overflow.Hidden ]
                [ ScrollContainer.create
                      (Palette.uiTheme ())
                      [ widthFill; height 430f ]
                      [ vstack
                            [ widthFill ]
                            [ for index, club in List.indexed clubs ->
                                  clubRow index club (state.Setup.SelectedClubName = Some club.Name) dispatch ] ] ]
        | _ ->
            Ui.card
                [ widthFill; padding 18f ]
                [ label (Palette.body 13f Palette.textMuted) (tr TranslationKey.SetupPickLeagueFirst) [] ]

    // ---- Options and summary ---------------------------------------------------------------------

    let private difficultyChoice
        (state: State)
        (difficulty: DifficultyPreset option)
        (dispatch: Msg -> unit)
        : Element =
        let selected = state.Setup.Difficulty = difficulty

        hstack
            [ flex 1f
              height 48f
              align Align.Center
              justify Justify.Center
              cornerRadius 8f
              background (
                  fill (
                      if selected then
                          Palette.accent.WithOpacity 0.12f
                      else
                          Palette.bgCard
                  )
              )
              border (stroke (if selected then Palette.accent else Palette.border))
              cursor Fenix.Platform.Cursor.Hand
              onClick (fun () -> send (SetupMsg.SelectDifficulty difficulty) dispatch) ]
            [ label
                  (Palette.bodyBold 13f (if selected then Palette.accent else Palette.textMain))
                  (difficultyLabel difficulty)
                  [ textAlign TextAlign.Center; textMaxLines 1 ] ]

    let private difficultyGrid (state: State) (dispatch: Msg -> unit) : Element =
        let choices =
            [ None
              Some DifficultyPreset.Classic
              Some DifficultyPreset.Realistic
              Some DifficultyPreset.Arcade ]

        vstack
            [ widthFill; gap 10f ]
            [ for row in choices |> List.chunkBySize 2 ->
                  hstack [ widthFill; gap 10f ] [ for difficulty in row -> difficultyChoice state difficulty dispatch ] ]

    let private summaryRow (labelText: string) (value: string) : Element =
        hstack
            [ widthFill; gap 16f; align Align.Start ]
            [ label (Palette.body 12f Palette.textMuted) labelText [ width 160f ]
              label (Palette.bodyBold 13f Palette.textMain) value [ flex 1f; textWrap true ] ]

    // ---- Load game -------------------------------------------------------------------------------

    let private loadStatusLabel (status: SaveSlotStatus) : string * Color =
        match status with
        | CompatibleSlot -> tr TranslationKey.SetupCompatible, Palette.success
        | IncompatibleSlot(expected, actual) ->
            Localization.resolve
                TranslationKey.SetupIncompatible
                [ "expected", string expected; "actual", string actual ],
            Palette.warning
        | CorruptSlot _ -> tr TranslationKey.SetupCorrupt, Palette.danger

    let private loadErrorText (error: LoadError) : string =
        match error with
        | Missing slot -> Localization.resolve TranslationKey.SetupErrMissing [ "slot", slot ]
        | Incompatible(slot, expected, actual) ->
            Localization.resolve
                TranslationKey.SetupErrIncompatible
                [ "slot", slot; "expected", string expected; "actual", string actual ]
        | Corrupt(slot, details) ->
            Localization.resolve TranslationKey.SetupErrCorrupt [ "slot", slot; "details", details ]

    let private slotRow (slot: SaveSlotInfo) (dispatch: Msg -> unit) : Element =
        let managerName =
            slot.ManagerName |> Option.defaultValue (tr TranslationKey.SetupUnknownManager)

        let gameDate =
            slot.GameDate
            |> Option.map Formatters.fullDate
            |> Option.defaultValue (tr TranslationKey.SetupNoGameDate)

        let statusText, statusColor = loadStatusLabel slot.Status

        hstack
            [ widthFill
              paddingHorizontal 16f
              paddingVertical 12f
              gap 16f
              align Align.Center
              cornerRadius 8f
              background (fill Palette.bgCard)
              border (stroke Palette.border)
              cursor Fenix.Platform.Cursor.Hand
              onClick (fun () -> dispatch (PersistenceMsg(PersistenceMsg.LoadSlot slot.SlotId))) ]
            [ vstack
                  [ gap 3f; flex 1f ]
                  [ label
                        (Palette.bodyBold 14f Palette.textMain)
                        (slot.ClubName |> Option.defaultValue (tr TranslationKey.SetupUnknownClub))
                        [ textMaxLines 1 ]
                    label (Palette.body 12f Palette.textMuted) $"{managerName}  |  {gameDate}" [ textMaxLines 1 ] ]
              vstack
                  [ gap 3f; align Align.End; shrink 0f ]
                  [ label (Palette.bodyBold 12.5f statusColor) statusText [ textAlign TextAlign.Right ]
                    label
                        (Palette.body 11f Palette.textDim)
                        (slot.LastWrittenUtc.ToLocalTime().ToString("dd MMM yyyy HH:mm", Localization.culture ()))
                        [ textAlign TextAlign.Right ] ] ]

    let private loadBody (state: State) (dispatch: Msg -> unit) : Element =
        match state.Setup.LoadState with
        | LoadingSlots _ ->
            hstack
                [ gap 12f; align Align.Center ]
                [ UiIcons.draw IconKind.Refresh 22f Palette.accent
                  label (Palette.body 14f Palette.textMuted) (tr TranslationKey.SetupReadingSlots) [] ]
        | SlotsLoadFailed message ->
            vstack
                [ gap 12f ]
                [ label (Palette.body 13f Palette.danger) message [ textWrap true ]
                  Ui.primaryButton (tr TranslationKey.SetupRetry) (Some IconKind.Refresh) (fun () ->
                      dispatch (SetupMsg OpenLoadGame)) ]
        | LoadingSlot(slot, _) ->
            label
                (Palette.body 14f Palette.textMuted)
                (Localization.resolve TranslationKey.SetupLoadingSlot [ "slot", slot ])
                []
        | LoadFailed(slot, error) ->
            vstack
                [ gap 12f ]
                [ label (Palette.bodyBold 16f Palette.danger) (tr TranslationKey.SetupLoadFailed) []
                  label (Palette.body 13f Palette.textMuted) (loadErrorText error) [ textWrap true ]
                  hstack
                      [ gap 8f ]
                      [ Ui.primaryButton (tr TranslationKey.SetupRetry) (Some IconKind.Refresh) (fun () ->
                            dispatch (PersistenceMsg(PersistenceMsg.LoadSlot slot)))
                        Ui.ghostButton (tr TranslationKey.SetupBackToMenu) (Some IconKind.ArrowLeft) (fun () ->
                            dispatch (SetupMsg CloseLoadGame)) ] ]
        | LoadClosed -> label (Palette.body 14f Palette.textMuted) "" []
        | SlotsReady slots ->
            if slots.IsEmpty then
                vstack
                    [ gap 12f ]
                    [ label (Palette.body 14f Palette.textMuted) (tr TranslationKey.NoSaveSlots) []
                      label (Palette.body 12.5f Palette.textDim) (tr TranslationKey.SetupNoSlotsHint) [ textWrap true ] ]
            else
                vstack [ widthFill; gap 8f ] [ for slot in slots -> slotRow slot dispatch ]

    // ---- The steps -------------------------------------------------------------------------------

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Setup.Step with
        | MainMenu -> shell [ mainMenu state dispatch ]
        | CountrySelection ->
            shell
                [ stepDivider (tr TranslationKey.SetupStepCountry)
                  heading (tr TranslationKey.SetupCountryTitle) (tr TranslationKey.SetupCountrySub)
                  countryGroups state dispatch
                  leagueChoices state dispatch
                  navRow
                      (Some MainMenu)
                      (if state.Setup.SelectedLeagueLevel.IsSome then
                           Some(tr TranslationKey.SetupManagerDetails, SetupMsg.GoToStep SetupStep.ManagerNaming)
                       else
                           None)
                      dispatch ]
        | ManagerNaming ->
            shell
                [ stepDivider (tr TranslationKey.SetupStepManager)
                  heading (tr TranslationKey.SetupManagerTitle) (tr TranslationKey.SetupManagerSub)
                  Ui.card
                      [ widthFill; padding 18f; gap 10f ]
                      [ Ui.eyebrowColor (tr TranslationKey.SetupManagerName) Palette.textDim []
                        TextInput.create
                            (Palette.uiTheme ())
                            state.Setup.ManagerName
                            (tr TranslationKey.SetupManagerName)
                            [ widthFill; height 42f ]
                            (fun name -> send (SetupMsg.UpdateManagerName name) dispatch) ]
                  Ui.card
                      [ widthFill; padding 18f; gap 10f ]
                      [ Ui.eyebrowColor (tr TranslationKey.SetupManagementStyle) Palette.textDim []
                        styleGrid state dispatch ]
                  navRow
                      (Some CountrySelection)
                      (if state.Setup.ManagerName.Trim().Length >= 2 then
                           Some(tr TranslationKey.SetupChooseClub, SetupMsg.GoToStep SetupStep.ClubSelection)
                       else
                           None)
                      dispatch ]
        | ClubSelection ->
            shell
                [ stepDivider (tr TranslationKey.SetupStepClub)
                  heading (tr TranslationKey.SetupClubTitle) (tr TranslationKey.SetupClubSub)
                  clubList state dispatch
                  navRow
                      (Some ManagerNaming)
                      (if state.Setup.SelectedClubName.IsSome then
                           Some(tr TranslationKey.SetupOptionalSettings, SetupMsg.GoToStep SetupStep.OptionalSettings)
                       else
                           None)
                      dispatch ]
        | OptionalSettings ->
            shell
                [ stepDivider (tr TranslationKey.SetupStepOptions)
                  heading (tr TranslationKey.SetupOptionsTitle) (tr TranslationKey.SetupOptionsSub)
                  Ui.card
                      [ widthFill; padding 18f; gap 10f ]
                      [ Ui.eyebrowColor (tr TranslationKey.SetupDifficulty) Palette.textDim []
                        difficultyGrid state dispatch ]
                  match selectedCountryData state with
                  | Some country ->
                      Ui.card
                          [ widthFill; padding 18f; gap 8f ]
                          [ Ui.eyebrowColor (tr TranslationKey.SetupDataRules) Palette.textDim []
                            label
                                (Palette.body 13f Palette.textMain)
                                (Localization.resolve
                                    TranslationKey.SetupDataFacts
                                    [ "country", country.Country.Name
                                      "leagues", string country.LeagueNames.Length
                                      "clubs", string country.Clubs.Length
                                      "rules", string country.LeagueRules.Length ])
                                [ textWrap true ]
                            label
                                (Palette.body 12f Palette.textMuted)
                                (tr TranslationKey.SetupDataReadOnly)
                                [ textWrap true ] ]
                  | None -> ()
                  navRow
                      (Some ClubSelection)
                      (Some(tr TranslationKey.SetupReviewCareer, SetupMsg.GoToStep SetupStep.Summary))
                      dispatch ]
        | Summary ->
            let countryName =
                selectedCountryData state
                |> Option.map (fun country -> country.Country.Name)
                |> Option.defaultValue (tr TranslationKey.SetupNotSelected)

            let leagueName =
                match selectedCountryData state, state.Setup.SelectedLeagueLevel with
                | Some country, Some level ->
                    country.LeagueNames
                    |> List.tryItem level
                    |> Option.defaultValue (tr TranslationKey.SetupNotSelected)
                | _ -> tr TranslationKey.SetupNotSelected

            let managerName =
                if state.Setup.ManagerName.Trim().Length = 0 then
                    tr TranslationKey.SetupNotSelected
                else
                    state.Setup.ManagerName.Trim()

            shell
                [ stepDivider (tr TranslationKey.SetupStepSummary)
                  heading (tr TranslationKey.SetupSummaryTitle) (tr TranslationKey.SetupSummarySub)
                  Ui.card
                      [ widthFill; padding 18f; gap 12f ]
                      [ summaryRow (tr TranslationKey.SetupSummaryCountry) countryName
                        summaryRow (tr TranslationKey.SetupSummaryLeague) leagueName
                        summaryRow (tr TranslationKey.SetupSummaryManager) managerName
                        summaryRow
                            (tr TranslationKey.SetupSummaryStyle)
                            (state.Setup.ManagementStyle
                             |> Option.map styleLabel
                             |> Option.defaultValue (tr TranslationKey.SetupDefault))
                        summaryRow
                            (tr TranslationKey.SetupSummaryClub)
                            (state.Setup.SelectedClubName
                             |> Option.defaultValue (tr TranslationKey.SetupNotSelected))
                        summaryRow (tr TranslationKey.SetupDifficulty) (difficultyLabel state.Setup.Difficulty) ]
                  navRow
                      (Some OptionalSettings)
                      (Some(tr TranslationKey.SetupCreateCareer, SetupMsg.StartNewGame))
                      dispatch ]
        | LoadGame ->
            shell
                [ stepDivider (tr TranslationKey.SetupStepLoad)
                  heading (tr TranslationKey.SetupLoadTitle) (tr TranslationKey.SetupLoadSub)
                  Ui.card
                      [ widthFill; padding 18f; gap 12f ]
                      [ Ui.eyebrowColor (tr TranslationKey.SetupSavedCareers) Palette.textDim []
                        loadBody state dispatch ]
                  navRow None None dispatch ]
