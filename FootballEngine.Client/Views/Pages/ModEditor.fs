namespace FootballEngine.Views

open System
open System.Text.RegularExpressions
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.ModEditorTypes
open FootballEngine.Views.Ui
open Fenix.Icons

module ModEditorView =

    let private tr (key: TranslationKey) = Localization.resolve key []

    let private trp (key: TranslationKey) (parameters: (string * string) list) = Localization.resolve key parameters

    let private countOf (n: int) (one: TranslationKey) (many: TranslationKey) =
        trp (if n = 1 then one else many) [ "count", string n ]

    // ─── Option lists ─────────────────────────────────────────────────────────

    // Stored values stay the package's English tokens; only the label follows the language.
    let private positions =
        [ "GK"
          "DC"
          "DL"
          "DR"
          "WBL"
          "WBR"
          "DM"
          "MC"
          "ML"
          "MR"
          "AML"
          "AMR"
          "AMC"
          "ST" ]

    let private feet () =
        [ "Auto", tr TranslationKey.ModEditorFootAuto
          "Right", tr TranslationKey.ModEditorFootRight
          "Left", tr TranslationKey.ModEditorFootLeft
          "Both", tr TranslationKey.ModEditorFootBoth ]

    let private patterns () =
        [ Plain, tr TranslationKey.ModEditorPatternPlain
          Stripes, tr TranslationKey.ModEditorPatternStripes
          Hoops, tr TranslationKey.ModEditorPatternHoops
          Halves, tr TranslationKey.ModEditorPatternHalves
          Sash, tr TranslationKey.ModEditorPatternSash ]

    let private legOptions () =
        [ "SingleLeg", tr TranslationKey.ModEditorLegSingle
          "TwoLegs", tr TranslationKey.ModEditorLegTwo ]

    let private tieResolutions () =
        [ "ExtraTimeThenPenalties", tr TranslationKey.ModEditorTieExtraTime
          "PenaltiesOnly", tr TranslationKey.ModEditorTiePenalties
          "ReplayAtNeutral", tr TranslationKey.ModEditorTieReplay
          "AwayGoals", tr TranslationKey.ModEditorTieAwayGoals ]

    /// The code a mod stores, beside the continent a reader knows it by.
    let private confederations () =
        [ UEFA; CONMEBOL; CONCACAF; CAF; AFC; OFC ]
        |> List.map (fun confederation ->
            DomainEncoders.confederationToString confederation, Formatters.confederationName confederation)

    // Quick picks cover the colours most real kits use; the hex field stays for anything else.
    let private swatches =
        [ "#FFFFFF"
          "#111111"
          "#E2353B"
          "#8B1E3F"
          "#F28C28"
          "#FFD100"
          "#009639"
          "#0B5D3B"
          "#6CACE4"
          "#0033A0"
          "#5B2C83"
          "#9AA3AE" ]

    // Canonical values per tier sit inside the ranges the label reads back, so a picked tier shows as picked.
    let private reputationTiers () =
        [ 2000, tr TranslationKey.ModEditorTierModest
          4000, tr TranslationKey.ModEditorTierEstablished
          6000, tr TranslationKey.ModEditorTierNational
          7500, tr TranslationKey.ModEditorTierContinental
          9000, tr TranslationKey.ModEditorTierGiant ]

    let private tierOf (reputation: int) =
        match reputation with
        | r when r >= 8500 -> 9000
        | r when r >= 7000 -> 7500
        | r when r >= 5000 -> 6000
        | r when r >= 3000 -> 4000
        | _ -> 2000

    /// Squad line of a position: goalkeeper, defence, midfield, attack.
    let private lineOf (position: string) =
        match position with
        | "GK" -> 0
        | "DC"
        | "DL"
        | "DR"
        | "WBL"
        | "WBR" -> 1
        | "ST" -> 3
        | _ -> 2

    // Info has no palette role of its own, so the secondary accent stands in for it.
    let private lines () =
        [ tr TranslationKey.ModEditorLineGoalkeeper, Palette.warning
          tr TranslationKey.ModEditorLineDefence, Palette.accentAlt
          tr TranslationKey.ModEditorLineMidfield, Palette.success
          tr TranslationKey.ModEditorLineAttack, Palette.danger ]

    let private isHexColor (value: string) =
        not (isNull value) && Regex.IsMatch(value, "^#[0-9A-Fa-f]{6}$")

    let private kitOf (club: ClubEntryDto) : ClubKit =
        match club.Kit with
        | Some kit when isHexColor kit.Primary && isHexColor kit.Secondary ->
            { Primary = kit.Primary
              Secondary = kit.Secondary
              Trim =
                kit.Trim
                |> Option.filter isHexColor
                |> Option.defaultWith (fun () -> ClubKit.defaultTrim kit.Primary kit.Secondary)
              Pattern =
                match kit.Pattern with
                | "Stripes" -> Stripes
                | "Hoops" -> Hoops
                | "Halves" -> Halves
                | "Sash" -> Sash
                | _ -> Plain }
        | _ -> ClubIdentity.generatedKit club.Name

    let private kitDtoOf (kit: ClubKit) : ClubKitDto =
        { Primary = kit.Primary
          Secondary = kit.Secondary
          Trim = Some kit.Trim
          Pattern = string kit.Pattern }

    let private leagueName (country: CountryDataDto) (level: int) =
        country.LeagueNames
        |> List.tryItem level
        |> Option.defaultWith (fun () -> trp TranslationKey.ModEditorDivisionName [ "n", string (level + 1) ])

    let private newCountryCode (countries: Map<string, CountryDataDto>) =
        [ for first in 'A' .. 'Z' do
              for second in 'A' .. 'Z' do
                  yield $"N{first}{second}" ]
        |> List.tryFind (fun code -> not (countries |> Map.containsKey code))
        |> Option.defaultValue "ZZZ"

    // ─── Building blocks ──────────────────────────────────────────────────────

    let private hint (text: string) : Element =
        Ui.body 11.5f Palette.textMuted text [ textWrap true ]

    let private caption (text: string) : Element =
        Label.overline text [ foreground Palette.textSub ]

    let private sectionTitle (title: string) (detail: string) : Element =
        vstack
            [ gap 2f; widthFill ]
            [ Ui.bold 16f Palette.textMain title []
              if detail <> "" then
                  hint detail ]

    let private field (labelText: string) (input: Element) : Element =
        vstack [ widthFill; gap 4f ] [ caption labelText; input ]

    let private fieldWithHint (labelText: string) (help: string) (input: Element) : Element =
        vstack [ widthFill; gap 4f ] [ caption labelText; input; hint help ]

    /// Columns share one row; a fixed cell keeps its width, a flex cell takes its weight of what is left.
    let private fixedCell (cellWidth: float32) (content: Element) : Element =
        vstack [ width cellWidth; shrink 0f ] [ content ]

    let private flexCell (weight: float32) (content: Element) : Element =
        vstack [ flex weight; minWidth 0f ] [ content ]

    let private row (spacing: float32) (cells: Element list) : Element =
        hstack [ widthFill; gap spacing; align Align.Start ] cells

    let private textInput (value: string) (placeholder: string) (onChange: string -> unit) : Element =
        TextInput.create value placeholder [ widthFill; height 36f ] onChange

    let private intInput
        (value: int)
        (minimum: int)
        (maximum: int)
        (props: Prop list)
        (onChange: int -> unit)
        : Element =
        NumberInput.createInt value minimum maximum 1 ([ widthFill ] @ props) (fun parsed ->
            if parsed <> value then
                onChange parsed)

    /// Options are (stored value, label); the dropdown shows labels and reports the stored value back.
    let private select (items: (string * string) list) (selected: string) (onChange: string -> unit) : Element =
        let choices = items |> List.map (fun (value, labelText) -> labelText, value)
        ComboBox.create choices (Some selected) "" [ widthFill; height 36f ] onChange

    let private plainSelect (items: string list) (selected: string) (onChange: string -> unit) : Element =
        select (items |> List.map (fun item -> item, item)) selected onChange

    let private iconButton (kind: IconKind) (tip: string) (isEnabled: bool) (action: unit -> unit) : Element =
        hstack
            ([ width 34f
               height 34f
               cornerRadius 6f
               border (stroke Palette.border)
               align Align.Center
               justify Justify.Center
               tooltip tip ]
             @ (if isEnabled then
                    [ cursor Fenix.Platform.Cursor.Hand; onClick action ]
                else
                    [ enabled false ]))
            [ UiIcons.draw kind 16f (if isEnabled then Palette.textSub else Palette.textDim) ]

    let private removeButton (tip: string) (action: unit -> unit) : Element =
        hstack
            [ width 32f
              height 32f
              align Align.Center
              justify Justify.Center
              tooltip tip
              cursor Fenix.Platform.Cursor.Hand
              onClick action ]
            [ UiIcons.draw IconKind.X 15f Palette.danger ]

    let private smallAddButton (tip: string) (action: unit -> unit) : Element =
        hstack
            [ width 24f
              height 24f
              align Align.Center
              justify Justify.Center
              tooltip tip
              cursor Fenix.Platform.Cursor.Hand
              onClick action ]
            [ UiIcons.draw IconKind.Plus 14f Palette.accent ]

    let private pill (labelText: string) (isActive: bool) (action: unit -> unit) : Element =
        hstack
            [ height 28f
              paddingHorizontal 14f
              cornerRadius 999f
              align Align.Center
              alignSelf Align.Start
              background (
                  fill (
                      if isActive then
                          Palette.accent.WithOpacity 0.14f
                      else
                          Color.Transparent
                  )
              )
              border (
                  stroke (
                      if isActive then
                          Palette.accent.WithOpacity 0.47f
                      else
                          Palette.border
                  )
              )
              cursor Fenix.Platform.Cursor.Hand
              onClick action ]
            [ Ui.label
                  (if isActive then
                       Palette.bodyBold 12f Palette.accent
                   else
                       Palette.body 12f Palette.textSub)
                  labelText
                  [] ]

    /// A full-width row button used by every list in the editor, so selection looks the same everywhere.
    let private rowButton
        (isActive: bool)
        (horizontal: float32)
        (vertical: float32)
        (content: Element)
        action
        : Element =
        hstack
            [ widthFill
              paddingHorizontal horizontal
              paddingVertical vertical
              cornerRadius 6f
              align Align.Center
              background (
                  fill (
                      if isActive then
                          Palette.accent.WithOpacity 0.12f
                      else
                          Color.Transparent
                  )
              )
              cursor Fenix.Platform.Cursor.Hand
              onClick action ]
            [ content ]

    let private countText (text: string) (isActive: bool) : Element =
        Ui.label
            (Palette.bodyBold 10.5f (if isActive then Palette.accent else Palette.textFaint))
            text
            [ alignSelf Align.Center ]

    let private groupCaption (text: string) (action: Element option) : Element =
        hstack
            [ widthFill
              align Align.Center
              paddingLeft 8f
              paddingRight 4f
              paddingTop 14f
              paddingBottom 4f ]
            [ Ui.label (Palette.bodyBold 10f Palette.textFaint) (text.ToUpperInvariant()) [ flex 1f; textMaxLines 1 ]
              match action with
              | Some view -> view
              | None -> () ]

    let private chipOf (labelText: string) (color: Color) : Element =
        Badge.color color (labelText.ToUpperInvariant()) []

    let private actionButton (isPrimary: bool) (labelText: string) (icon: IconKind option) (action: unit -> unit) =
        if isPrimary then
            Button.create ButtonVariant.Primary (Ui.buttonIcon icon) labelText [ onClick action ]
        else
            Button.create ButtonVariant.Secondary (Ui.buttonIcon icon) labelText [ onClick action ]

    let private lineBadge (position: string) : Element =
        let labelText, color = lines () |> List.item (lineOf position)

        // A plain box, not the kit chip: the chip's padding would cut a three-letter label in 40 px.
        fixedCell
            40f
            (hstack
                [ width 36f
                  height 22f
                  cornerRadius 4f
                  align Align.Center
                  justify Justify.Center
                  background (fill (color.WithOpacity 0.15f)) ]
                [ Ui.label (Palette.bodyBold 9.5f color) labelText [ textAlign TextAlign.Center ] ])

    /// The scroll area every tab shares, so each one scrolls on its own and keeps the same padding.
    let private scrollArea (horizontal: float32) (vertical: float32) (children: Element list) : Element =
        ScrollContainer.create
            [ widthFill; heightFill; flex 1f ]
            [ vstack [ widthFill; gap 14f; paddingHorizontal horizontal; paddingVertical vertical ] children ]

    let private checkRow (icon: IconKind) (color: Color) (title: string) (detail: string) : Element =
        hstack
            [ widthFill; gap 12f; align Align.Start ]
            [ UiIcons.draw icon 18f color
              vstack
                  [ gap 2f; flex 1f ]
                  [ Ui.bold 13f Palette.textMain title []
                    if detail <> "" then
                        hint detail ] ]

    let private openSection (state: ModEditorState) (dispatch: Msg -> unit) (code: string) (subTab: ModEditorSubTab) =
        dispatch (ModEditorMsg(SetTab ModEditorTab.World))

        if state.SelectedCountryCode <> Some code then
            dispatch (ModEditorMsg(SelectCountry(Some code)))

        dispatch (ModEditorMsg(SetSubTab subTab))

    // ─── Start: library ───────────────────────────────────────────────────────

    let private actionCard
        (icon: IconKind)
        (title: string)
        (description: string)
        (isPrimary: bool)
        (isEnabled: bool)
        (action: unit -> unit)
        : Element =
        hstack
            ([ widthFill
               height 128f
               padding 18f
               cornerRadius 10f
               align Align.Start
               background (
                   fill (
                       if isPrimary then
                           Palette.accent.WithOpacity 0.12f
                       else
                           Palette.bgCard
                   )
               )
               border (
                   stroke (
                       if isPrimary then
                           Palette.accent.WithOpacity 0.47f
                       else
                           Palette.border
                   )
               ) ]
             @ (if isEnabled then
                    [ cursor Fenix.Platform.Cursor.Hand; onClick action ]
                else
                    [ enabled false ]))
            [ vstack
                  [ widthFill; gap 8f ]
                  [ UiIcons.draw icon 24f Palette.accent
                    Ui.label (Palette.bodyBold 15f Palette.textMain) title []
                    Ui.label (Palette.body 11f Palette.textMuted) description [ textWrap true ] ] ]

    let private librarySummary (entry: LibraryEntry) =
        if entry.Countries = 0 then
            trp TranslationKey.ModEditorSummaryCompetitions [ "count", string entry.Competitions ]
        else
            // A zero player count is the normal case for generated squads and only adds noise.
            [ trp TranslationKey.ModEditorSummaryClubs [ "count", string entry.Clubs ]
              if entry.Countries > 1 then
                  trp TranslationKey.ModEditorSummaryCountries [ "count", string entry.Countries ]
              if entry.Players > 0 then
                  trp TranslationKey.ModEditorSummaryPlayers [ "count", string entry.Players ]
              if entry.Competitions > 0 then
                  trp TranslationKey.ModEditorSummaryCups [ "count", string entry.Competitions ] ]
            |> String.concat " · "

    /// The whole tile is the action: one click opens the package, with the verb shown on the tile itself.
    let private libraryTile (entry: LibraryEntry) (verb: string) (action: unit -> unit) : Element =
        let code =
            match entry.CountryNames with
            | [ (code, _) ] -> code
            | _ when entry.Countries = 0 -> "INT"
            | _ -> "MOD"

        hstack
            [ widthFill
              paddingHorizontal 14f
              paddingVertical 12f
              gap 12f
              cornerRadius 10f
              align Align.Center
              background (fill Palette.bgCard)
              border (stroke Palette.border)
              tooltip $"{entry.ModId} · v{entry.Version}"
              cursor Fenix.Platform.Cursor.Hand
              onClick action ]
            [ hstack
                  [ width 42f
                    height 42f
                    shrink 0f
                    cornerRadius 6f
                    align Align.Center
                    justify Justify.Center
                    background (fill Palette.bgElevated) ]
                  [ Ui.label (Palette.bodyBold 11f Palette.accent) code [ textAlign TextAlign.Center ] ]
              vstack
                  [ gap 2f; flex 1f; minWidth 0f ]
                  [ Ui.label (Palette.bodyBold 14f Palette.textMain) entry.Title [ textMaxLines 1 ]
                    Ui.label (Palette.body 11f Palette.textMuted) (librarySummary entry) [ textMaxLines 1 ]
                    Ui.label (Palette.bodyBold 11f Palette.accent) verb [] ] ]

    let private librarySection (title: string) (detail: string) (tiles: Element list) (empty: string) : Element =
        vstack
            [ gap 10f; widthFill ]
            [ sectionTitle title detail
              if tiles.IsEmpty then
                  if empty <> "" then
                      hint empty
              else
                  Ui.cards 240f tiles ]

    let private startView (state: ModEditorState) (dispatch: Msg -> unit) : Element =
        let userMods = state.Library |> List.filter (fun entry -> not entry.IsBuiltin)
        let baseWorld = state.Library |> List.filter _.IsBuiltin

        vstack
            [ widthFill; gap 28f ]
            [ vstack
                  [ gap 4f; widthFill ]
                  [ Ui.label (Palette.display 26f Palette.textMain) (tr TranslationKey.ModEditorWorkshopTitle) []
                    hint (tr TranslationKey.ModEditorWorkshopIntro) ]

              match state.LibraryError with
              | Some error -> Banner.create Tone.Warning (UiIcons.glyph IconKind.AlertTriangle) error "" []
              | None -> ()

              Ui.cards
                  260f
                  [ if state.HasDraft then
                        actionCard
                            IconKind.FilePencil
                            (tr TranslationKey.ModEditorResumeTitle)
                            (tr TranslationKey.ModEditorResumeDescription)
                            true
                            true
                            (fun () -> dispatch (ModEditorMsg ResumeDraft))
                    actionCard
                        IconKind.Plus
                        (tr TranslationKey.ModEditorNewWorldTitle)
                        (tr TranslationKey.ModEditorNewWorldDescription)
                        false
                        (not state.HasDraft)
                        (fun () -> dispatch (ModEditorMsg NewMod)) ]

              librarySection
                  (tr TranslationKey.ModEditorYourModsTitle)
                  (tr TranslationKey.ModEditorYourModsDetail)
                  [ for entry in userMods ->
                        libraryTile entry (tr TranslationKey.ModEditorEditVerb) (fun () ->
                            dispatch (ModEditorMsg(OpenPackage(entry.Path, false)))) ]
                  (tr TranslationKey.ModEditorNoModsYet)

              librarySection
                  (tr TranslationKey.ModEditorBaseCopyTitle)
                  (tr TranslationKey.ModEditorBaseCopyDetail)
                  [ for entry in baseWorld ->
                        libraryTile entry (tr TranslationKey.ModEditorBaseCopyVerb) (fun () ->
                            dispatch (ModEditorMsg(OpenPackage(entry.Path, true)))) ]
                  "" ]

    // ─── Header and navigation ────────────────────────────────────────────────

    let private statusOf (state: ModEditorState) : string * Color =
        match state.PublishStatus with
        | Published _ when not state.IsDirty -> tr TranslationKey.ModEditorStatusPublished, Palette.success
        | PublishFailed _ -> tr TranslationKey.ModEditorStatusPublishFailed, Palette.danger
        | _ when state.IsDirty -> tr TranslationKey.ModEditorStatusDraft, Palette.warning
        | _ -> tr TranslationKey.ModEditorStatusNoChanges, Palette.textMuted

    let private header (state: ModEditorState) (dispatch: Msg -> unit) : Element =
        let manifest = state.Document.Manifest
        let status, statusColor = statusOf state
        let errors = if state.Validated then state.Errors.Length else 0

        let title =
            if String.IsNullOrWhiteSpace manifest.Name then
                tr TranslationKey.ModEditorUntitledMod
            else
                manifest.Name

        hstack
            [ widthFill
              align Align.Center
              shrink 0f
              paddingHorizontal 16f
              paddingVertical 10f
              background (fill Palette.bgSidebar)
              borderBottom (stroke Palette.border) ]
            [ hstack
                  [ gap 10f; align Align.Center; flex 1f ]
                  [ Button.create
                        ButtonVariant.Secondary
                        (Ui.buttonIcon (Some IconKind.ArrowLeft))
                        (tr TranslationKey.ModEditorLibrary)
                        [ onClick (fun () -> dispatch (ModEditorMsg CloseDocument)) ]
                    Ui.label (Palette.body 16f Palette.textFaint) "/" []
                    vstack
                        [ gap 1f ]
                        [ Ui.label (Palette.bodyBold 16f Palette.textMain) title [ textMaxLines 1 ]
                          Ui.label (Palette.body 10f Palette.textDim) $"{manifest.Id} · v{manifest.Version}" [] ]
                    Badge.color statusColor (status.ToUpperInvariant()) [] ]
              hstack
                  [ gap 6f; shrink 0f; align Align.Center ]
                  [ iconButton
                        IconKind.ArrowBackUp
                        (tr TranslationKey.ModEditorUndo)
                        (not state.Past.IsEmpty)
                        (fun () -> dispatch (ModEditorMsg UndoMod))
                    iconButton
                        IconKind.ArrowForwardUp
                        (tr TranslationKey.ModEditorRedo)
                        (not state.Future.IsEmpty)
                        (fun () -> dispatch (ModEditorMsg RedoMod))
                    hstack [ width 6f ] []
                    hstack
                        [ height 40f
                          paddingHorizontal 14f
                          gap 6f
                          cornerRadius 8f
                          align Align.Center
                          background (fill Palette.accent)
                          cursor Fenix.Platform.Cursor.Hand
                          onClick (fun () -> dispatch (ModEditorMsg(SetTab ModEditorTab.Publish))) ]
                        [ UiIcons.draw IconKind.Upload 14f Palette.onAccent
                          Ui.label (Palette.bodyBold 12f Palette.onAccent) (tr TranslationKey.ModEditorPublish) []
                          if errors > 0 then
                              hstack
                                  [ background (fill Palette.danger)
                                    cornerRadius 999f
                                    paddingHorizontal 6f
                                    height 16f
                                    align Align.Center ]
                                  [ Ui.label (Palette.bodyBold 10f Palette.textMain) (string errors) [] ] ] ] ]

    let private navItem (isActive: bool) (icon: IconKind) (labelText: string) (count: string) (action: unit -> unit) =
        rowButton
            isActive
            10f
            8f
            (hstack
                [ widthFill; gap 10f; align Align.Center ]
                [ UiIcons.draw icon 15f (if isActive then Palette.accent else Palette.textSub)
                  Ui.label
                      (if isActive then
                           Palette.bodyBold 13f Palette.accent
                       else
                           Palette.body 13f Palette.textMain)
                      labelText
                      [ flex 1f; textMaxLines 1 ]
                  if count <> "" then
                      countText count isActive ])
            action

    let private countryItem (state: ModEditorState) (dispatch: Msg -> unit) (country: CountryDataDto) : Element =
        let code = country.Country.Code

        let isOpen =
            state.SelectedCountryCode = Some code && state.ActiveTab = ModEditorTab.World

        let isOverride = state.Document.Sources |> Map.containsKey code

        let section (subTab: ModEditorSubTab) (labelText: string) (count: string) : Element =
            let isActive = isOpen && state.ActiveSubTab = subTab

            rowButton
                isActive
                10f
                6f
                (hstack
                    [ widthFill; gap 6f; align Align.Center ]
                    [ Ui.label
                          (if isActive then
                               Palette.bodyBold 12f Palette.accent
                           else
                               Palette.body 12f Palette.textSub)
                          labelText
                          [ flex 1f; textMaxLines 1 ]
                      if count <> "" then
                          countText count isActive ])
                (fun () -> openSection state dispatch code subTab)

        vstack
            [ widthFill; gap 1f ]
            [ rowButton
                  false
                  10f
                  7f
                  (hstack
                      [ widthFill; gap 8f; align Align.Center ]
                      [ UiIcons.draw
                            (if isOpen then
                                 IconKind.ChevronDown
                             else
                                 IconKind.ChevronRight)
                            13f
                            Palette.textFaint
                        Ui.label (Palette.bodyBold 11f Palette.accent) code []
                        Ui.label
                            (Palette.bodyBold 13f Palette.textMain)
                            country.Country.Name
                            [ flex 1f; textMaxLines 1 ]
                        if isOverride then
                            hstack
                                [ tooltip (tr TranslationKey.ModEditorBaseCopyTip) ]
                                [ UiIcons.draw IconKind.FilePencil 13f Palette.textFaint ] ])
                  (fun () ->
                      if isOpen then
                          dispatch (ModEditorMsg(SelectCountry None))
                      else
                          openSection state dispatch code state.ActiveSubTab)
              if isOpen then
                  hstack
                      [ widthFill; paddingLeft 17f; paddingBottom 6f ]
                      [ vstack
                            [ widthFill; gap 1f; paddingLeft 6f; borderLeft (stroke Palette.border) ]
                            [ section
                                  ModEditorSubTab.Clubs
                                  (tr TranslationKey.ModEditorClubs)
                                  (string country.Clubs.Length)
                              section
                                  ModEditorSubTab.Leagues
                                  (tr TranslationKey.ModEditorLeagues)
                                  (string country.LeagueNames.Length)
                              section
                                  ModEditorSubTab.Cups
                                  (tr TranslationKey.ModEditorCups)
                                  (string country.Cups.Length)
                              section ModEditorSubTab.NamePool (tr TranslationKey.ModEditorNames) ""
                              section ModEditorSubTab.General (tr TranslationKey.ModEditorCountry) "" ] ] ]

    /// One outline for the whole mod: countries expand into their sections, so there is a single place to navigate.
    let private outline (state: ModEditorState) (dispatch: Msg -> unit) : Element =
        let importable =
            state.Library
            |> List.collect (fun entry ->
                entry.CountryNames
                |> List.filter (fun (code, _) -> not (state.Document.Countries |> Map.containsKey code))
                |> List.map (fun (code, name) ->
                    trp TranslationKey.ModEditorImportLabel [ "code", code; "name", name; "mod", entry.Title ],
                    (entry.Path, code)))

        let importControl: Element list =
            if importable.IsEmpty then
                []
            else
                let placeholder = tr TranslationKey.ModEditorImportPlaceholder

                [ ComboBox.create importable None placeholder [ widthFill; paddingTop 6f ] (fun (path, code) ->
                      dispatch (ModEditorMsg(ImportCountry(path, code)))) ]

        let addCountry =
            smallAddButton (tr TranslationKey.ModEditorNewCountry) (fun () ->
                let code = newCountryCode state.Document.Countries

                dispatch (
                    ModEditorMsg(
                        AddCountry(UpdateModEditor.createEmptyCountry code (tr TranslationKey.ModEditorNewCountry))
                    )
                )

                openSection state dispatch code ModEditorSubTab.General)

        vstack
            [ width 236f
              heightFill
              shrink 0f
              background (fill Palette.bgSidebar)
              borderRight (stroke Palette.border) ]
            [ ScrollContainer.create
                  [ widthFill; heightFill; flex 1f ]
                  [ vstack
                        [ widthFill; gap 1f; padding 10f ]
                        ([ navItem
                               (state.ActiveTab = ModEditorTab.Details)
                               IconKind.InfoCircle
                               (tr TranslationKey.ModEditorModDetails)
                               ""
                               (fun () -> dispatch (ModEditorMsg(SetTab ModEditorTab.Details)))
                           groupCaption (tr TranslationKey.ModEditorCountries) (Some addCountry) ]
                         @ (if state.Document.Countries.IsEmpty then
                                [ Ui.body
                                      11f
                                      Palette.textMuted
                                      (tr TranslationKey.ModEditorNoCountries)
                                      [ textWrap true; paddingHorizontal 8f; paddingBottom 6f ] ]
                            else
                                [])
                         @ [ for country in state.Document.Countries.Values -> countryItem state dispatch country ]
                         @ importControl
                         @ [ groupCaption (tr TranslationKey.ModEditorTournaments) None
                             navItem
                                 (state.ActiveTab = ModEditorTab.International)
                                 IconKind.TrophyFilled
                                 (tr TranslationKey.ModEditorInternational)
                                 (string state.Document.InternationalComps.Length)
                                 (fun () -> dispatch (ModEditorMsg(SetTab ModEditorTab.International))) ]) ] ]

    // ─── Details ──────────────────────────────────────────────────────────────

    let private detailsTab (state: ModEditorState) (dispatch: Msg -> unit) : Element =
        let manifest = state.Document.Manifest

        let edit fieldName (updater: ModManifestDto -> ModManifestDto) =
            dispatch (ModEditorMsg(UpdateManifest(fieldName, updater)))

        // Commas and line breaks both separate entries, so a list typed on one line reads the same as one per line.
        let splitList (text: string) =
            text.Split([| '\n'; '\r'; ',' |], StringSplitOptions.RemoveEmptyEntries)
            |> Array.map _.Trim()
            |> Array.filter ((<>) "")
            |> Array.distinct
            |> Array.toList

        scrollArea
            28f
            24f
            [ sectionTitle (tr TranslationKey.ModEditorModDetails) (tr TranslationKey.ModEditorDetailsIntro)
              Card.create
                  [ widthFill; gap 12f; padding 16f ]
                  [ row
                        16f
                        [ flexCell
                              1f
                              (field
                                  (tr TranslationKey.ModEditorName)
                                  (textInput manifest.Name (tr TranslationKey.ModEditorWorldPlaceholder) (fun value ->
                                      edit "name" (fun m -> { m with Name = value }))))
                          flexCell
                              1f
                              (field
                                  (tr TranslationKey.ModEditorAuthor)
                                  (textInput
                                      manifest.Author
                                      (tr TranslationKey.ModEditorAuthorPlaceholder)
                                      (fun value -> edit "author" (fun m -> { m with Author = value })))) ]
                    row
                        16f
                        [ flexCell
                              1f
                              (fieldWithHint
                                  (tr TranslationKey.ModEditorPackageId)
                                  (tr TranslationKey.ModEditorPackageIdHelp)
                                  (textInput manifest.Id "community.my-world" (fun value ->
                                      edit "id" (fun m -> { m with Id = value.Trim() }))))
                          flexCell
                              1f
                              (fieldWithHint
                                  (tr TranslationKey.ModEditorVersion)
                                  (tr TranslationKey.ModEditorVersionHelp)
                                  (textInput manifest.Version "1.0.0" (fun value ->
                                      edit "version" (fun m -> { m with Version = value.Trim() })))) ]
                    field
                        (tr TranslationKey.ModEditorDescription)
                        (TextArea.create manifest.Description "" [ widthFill; height 78f ] (fun value ->
                            edit "description" (fun m -> { m with Description = value }))) ]
              Expander.keyed
                  "modeditor.advanced"
                  false
                  (tr TranslationKey.ModEditorAdvancedOptions)
                  (Card.create
                      [ widthFill; gap 12f; padding 16f ]
                      [ fieldWithHint
                            (tr TranslationKey.ModEditorLoadPriority)
                            (tr TranslationKey.ModEditorLoadPriorityHelp)
                            (intInput manifest.Priority 0 10000 [ width 160f ] (fun value ->
                                edit "priority" (fun m -> { m with Priority = value })))
                        fieldWithHint
                            (tr TranslationKey.ModEditorExtraDependencies)
                            (tr TranslationKey.ModEditorExtraDependenciesHelp)
                            (textInput (String.concat ", " manifest.Dependencies) "" (fun text ->
                                edit "dependencies" (fun m -> { m with Dependencies = splitList text }))) ])
                  [ widthFill ] ]

    // ─── World: country sections ──────────────────────────────────────────────

    /// A country's culture as the editor shows it; an absent one is the neutral culture the loader would read.
    let private cultureOf (country: CountryDataDto) : PlayingCultureDto =
        match country.Culture |> Option.filter (fun c -> not (isNull (box c))) with
        | Some culture -> culture
        | None -> FootballEngine.Data.JsonConverters.cultureToDto PlayingCulture.neutral

    let private cultureEditor (country: CountryDataDto) edit : Element =
        let culture = cultureOf country

        let weights =
            if isNull (box culture.Philosophies) then
                Map.empty
            else
                culture.Philosophies

        let setCulture (change: PlayingCultureDto -> PlayingCultureDto) (c: CountryDataDto) =
            { c with
                Culture = Some(change (cultureOf c)) }

        let weightField (philosophy: Philosophy) : Element =
            let current =
                weights |> Map.tryFind (Philosophy.code philosophy) |> Option.defaultValue 0

            field
                (tr (TacticsText.philosophy philosophy))
                (select [ for w in 0..5 -> string w, string w ] (string current) (fun value ->
                    edit
                        $"culture:{Philosophy.code philosophy}"
                        (setCulture (fun c ->
                            { c with
                                Philosophies =
                                    (if isNull (box c.Philosophies) then
                                         Map.empty
                                     else
                                         c.Philosophies)
                                    |> Map.add (Philosophy.code philosophy) (int value) }))))

        let shiftField (labelText: string) (current: int) (change: int -> PlayingCultureDto -> PlayingCultureDto) =
            field
                labelText
                (select
                    [ for v in -PlayingCulture.MaxShift .. PlayingCulture.MaxShift -> sprintf "%+d" v, sprintf "%+d" v ]
                    (sprintf "%+d" current)
                    (fun value -> edit $"culture:{labelText}" (setCulture (change (int value)))))

        vstack
            [ widthFill; gap 12f ]
            [ sectionTitle (tr TranslationKey.ModEditorFootballCulture) (tr TranslationKey.ModEditorFootballCultureHelp)
              row 12f [ for philosophy in Philosophy.all -> flexCell 1f (weightField philosophy) ]
              row
                  12f
                  [ flexCell
                        1f
                        (shiftField (tr TranslationKey.ModEditorTechnique) culture.Technique (fun v c ->
                            { c with Technique = v }))
                    flexCell
                        1f
                        (shiftField (tr TranslationKey.ModEditorPhysique) culture.Physique (fun v c ->
                            { c with Physique = v }))
                    flexCell
                        1f
                        (shiftField (tr TranslationKey.ModEditorPace) culture.Pace (fun v c -> { c with Pace = v }))
                    flexCell
                        1f
                        (shiftField (tr TranslationKey.ModEditorDefending) culture.Defending (fun v c ->
                            { c with Defending = v })) ] ]

    let private generalSection (state: ModEditorState) (country: CountryDataDto) (dispatch: Msg -> unit) : Element =
        let code = country.Country.Code
        let isOverride = state.Document.Sources |> Map.containsKey code

        let edit fieldName updater =
            dispatch (ModEditorMsg(EditCountry(code, fieldName, updater)))

        vstack
            [ widthFill; gap 14f ]
            [ Card.create
                  [ widthFill; gap 12f; padding 16f ]
                  [ row
                        16f
                        [ flexCell
                              2f
                              (field
                                  (tr TranslationKey.ModEditorName)
                                  (textInput country.Country.Name "" (fun value ->
                                      edit "name" (fun c ->
                                          { c with
                                              Country = { c.Country with Name = value } }))))
                          flexCell
                              1f
                              (fieldWithHint
                                  (tr TranslationKey.ModEditorCode)
                                  (if isOverride then
                                       tr TranslationKey.ModEditorCodeFixedHelp
                                   else
                                       tr TranslationKey.ModEditorCodeHelp)
                                  (TextInput.create
                                      code
                                      ""
                                      [ widthFill
                                        height 36f
                                        if isOverride then
                                            enabled false ]
                                      (fun value ->
                                          let value = value.Trim().ToUpperInvariant()

                                          if value.Length = 3 && not isOverride then
                                              edit "code" (fun c ->
                                                  { c with
                                                      Country = { c.Country with Code = value } }))))
                          flexCell
                              1f
                              (field
                                  (tr TranslationKey.ModEditorConfederation)
                                  (select (confederations ()) country.Country.Confederation (fun value ->
                                      edit "confederation" (fun c ->
                                          { c with
                                              Country = { c.Country with Confederation = value } })))) ] ]
              Card.create [ widthFill; gap 12f; padding 16f ] [ cultureEditor country edit ]
              // Removal sits apart from the fields so it is never hit by accident while editing them.
              Card.create
                  [ widthFill; gap 12f; padding 16f ]
                  [ row
                        16f
                        [ flexCell
                              1f
                              (vstack
                                  [ gap 2f ]
                                  [ Ui.bold 13f Palette.textMain (tr TranslationKey.ModEditorRemoveCountryTitle) []
                                    hint (
                                        if isOverride then
                                            tr TranslationKey.ModEditorRemoveCountryOverride
                                        else
                                            tr TranslationKey.ModEditorRemoveCountryNew
                                    ) ])
                          fixedCell
                              200f
                              (Button.create
                                  ButtonVariant.Secondary
                                  (Ui.buttonIcon (Some IconKind.Trash))
                                  (tr TranslationKey.ModEditorRemoveCountry)
                                  [ onClick (fun () -> dispatch (ModEditorMsg(RemoveCountry code))) ]) ] ] ]

    let private leaguesSection (country: CountryDataDto) (dispatch: Msg -> unit) : Element =
        let code = country.Country.Code

        let update updater =
            dispatch (ModEditorMsg(UpdateCountry(code, updater)))

        let edit index fieldName updater =
            dispatch (ModEditorMsg(EditCountry(code, $"league:{index}:{fieldName}", updater)))

        let setRule index (updater: LeagueRulesDto -> LeagueRulesDto) (c: CountryDataDto) =
            { c with
                LeagueRules =
                    c.LeagueRules
                    |> List.mapi (fun j rule -> if j = index then updater rule else rule) }

        let removeAt index (values: 'a list) =
            values |> List.indexed |> List.filter (fun (j, _) -> j <> index) |> List.map snd

        vstack
            [ widthFill; gap 8f ]
            [ hint (tr TranslationKey.ModEditorPyramidHelp)
              row
                  12f
                  [ fixedCell 40f (caption (tr TranslationKey.ModEditorLevel))
                    flexCell 1f (caption (tr TranslationKey.ModEditorLeague))
                    fixedCell 96f (caption (tr TranslationKey.ModEditorWinPoints))
                    fixedCell 96f (caption (tr TranslationKey.ModEditorDrawPoints))
                    fixedCell 80f (caption (tr TranslationKey.ModEditorClubsHeader))
                    fixedCell 32f (Ui.label (Palette.body 10f Palette.textFaint) "" []) ]
              for index in 0 .. country.LeagueNames.Length - 1 do
                  let rule =
                      country.LeagueRules
                      |> List.tryItem index
                      |> Option.defaultWith (fun () -> UpdateModEditor.createEmptyLeague "")

                  let clubs =
                      country.Clubs
                      |> List.filter (fun club -> club.LeagueLevel = index)
                      |> List.length

                  hstack
                      [ widthFill
                        paddingHorizontal 16f
                        paddingVertical 10f
                        cornerRadius 8f
                        gap 12f
                        align Align.Center
                        background (fill Palette.bgCard)
                        border (stroke Palette.border) ]
                      [ fixedCell
                            40f
                            (hstack
                                [ width 30f
                                  height 30f
                                  cornerRadius 999f
                                  align Align.Center
                                  justify Justify.Center
                                  background (
                                      fill (
                                          if index = 0 then
                                              Palette.accent.WithOpacity 0.12f
                                          else
                                              Palette.bgElevated
                                      )
                                  ) ]
                                [ Ui.label
                                      (Palette.bodyBold 12f (if index = 0 then Palette.accent else Palette.textSub))
                                      (string (index + 1))
                                      [ textAlign TextAlign.Center ] ])
                        flexCell
                            1f
                            (textInput country.LeagueNames.[index] "" (fun value ->
                                edit index "name" (fun c ->
                                    { c with
                                        LeagueNames =
                                            c.LeagueNames |> List.mapi (fun j n -> if j = index then value else n) })))
                        fixedCell
                            96f
                            (intInput rule.PointsForWin 0 10 [] (fun value ->
                                edit index "win" (setRule index (fun r -> { r with PointsForWin = value }))))
                        fixedCell
                            96f
                            (intInput rule.PointsForDraw 0 10 [] (fun value ->
                                edit index "draw" (setRule index (fun r -> { r with PointsForDraw = value }))))
                        fixedCell
                            80f
                            (Ui.label
                                (Palette.bodyBold 15f (if clubs = 0 then Palette.warning else Palette.textMain))
                                (string clubs)
                                [])
                        fixedCell
                            32f
                            (removeButton (tr TranslationKey.ModEditorRemoveLeague) (fun () ->
                                update (fun c ->
                                    { c with
                                        LeagueNames = removeAt index c.LeagueNames
                                        LeagueRules = removeAt index c.LeagueRules }))) ]
              hstack
                  [ gap 10f; align Align.Start ]
                  [ actionButton true (tr TranslationKey.ModEditorAddDivision) (Some IconKind.Plus) (fun () ->
                        update (fun c ->
                            let name =
                                trp TranslationKey.ModEditorDivisionName [ "n", string (c.LeagueNames.Length + 1) ]

                            { c with
                                LeagueNames = c.LeagueNames @ [ name ]
                                LeagueRules = c.LeagueRules @ [ UpdateModEditor.createEmptyLeague name ] })) ] ]

    // ─── World: clubs and players ─────────────────────────────────────────────

    let private addClub (country: CountryDataDto) (level: int) (dispatch: Msg -> unit) =
        dispatch (
            ModEditorMsg(
                UpdateCountry(
                    country.Country.Code,
                    fun c ->
                        { c with
                            Clubs =
                                c.Clubs
                                @ [ UpdateModEditor.createEmptyClub (tr TranslationKey.ModEditorNewClub) level ] }
                )
            )
        )

        dispatch (ModEditorMsg(SelectEditorClub(Some country.Clubs.Length)))

    let private clubList (state: ModEditorState) (country: CountryDataDto) (dispatch: Msg -> unit) : Element =
        let query = state.SearchQuery.Trim().ToLowerInvariant()

        let clubButton (index: int) (club: ClubEntryDto) : Element =
            let isSelected = state.SelectedClubIndex = Some index

            rowButton
                isSelected
                8f
                6f
                (hstack
                    [ widthFill; gap 9f; align Align.Center ]
                    [ Ui.crest (kitOf club) 20f
                      Ui.label
                          (if isSelected then
                               Palette.bodyBold 13f Palette.accent
                           else
                               Palette.body 13f Palette.textMain)
                          club.Name
                          [ flex 1f; textMaxLines 1 ]
                      if not club.Players.IsEmpty then
                          hstack
                              [ tooltip (tr TranslationKey.ModEditorDefinedPlayers) ]
                              [ countText (string club.Players.Length) isSelected ] ])
                (fun () -> dispatch (ModEditorMsg(SelectEditorClub(Some index))))

        let levels =
            country.Clubs
            |> List.map _.LeagueLevel
            |> List.append [ 0 .. country.LeagueNames.Length - 1 ]
            |> List.distinct
            |> List.sort

        vstack
            [ width 270f
              heightFill
              shrink 0f
              background (fill Palette.bgSubtle)
              borderRight (stroke Palette.border) ]
            [ hstack
                  [ widthFill; paddingHorizontal 10f; paddingTop 10f; shrink 0f ]
                  [ TextInput.create
                        state.SearchQuery
                        (tr TranslationKey.ModEditorSearchClub)
                        [ widthFill; height 34f ]
                        (fun text -> dispatch (ModEditorMsg(SearchMod text))) ]
              ScrollContainer.create
                  [ widthFill; heightFill; flex 1f ]
                  [ vstack
                        [ widthFill; gap 1f; paddingHorizontal 6f; paddingBottom 12f ]
                        [ for level in levels do
                              let clubs =
                                  country.Clubs
                                  |> List.indexed
                                  |> List.filter (fun (_, club) ->
                                      club.LeagueLevel = level
                                      && (query = "" || club.Name.ToLowerInvariant().Contains query))

                              let divisionText = leagueName country level

                              groupCaption
                                  $"{divisionText} · {clubs.Length}"
                                  (Some(
                                      smallAddButton
                                          (trp TranslationKey.ModEditorNewClubIn [ "division", divisionText ])
                                          (fun () -> addClub country level dispatch)
                                  ))

                              if clubs.IsEmpty && query = "" then
                                  Ui.label
                                      (Palette.body 11f Palette.textFaint)
                                      (tr TranslationKey.ModEditorNoClubsHint)
                                      [ paddingLeft 10f; paddingBottom 4f ]
                              else
                                  for index, club in clubs do
                                      clubButton index club ] ] ]

    let private swatchButton (color: string) (isSelected: bool) (action: unit -> unit) : Element =
        hstack
            [ width 22f
              height 22f
              shrink 0f
              cornerRadius 4f
              background (fill (Palette.color color))
              border (stroke (if isSelected then Palette.accent else Palette.borderLight))
              tooltip color
              cursor Fenix.Platform.Cursor.Hand
              onClick action ]
            []

    let private kitEditor (club: ClubEntryDto) (edit: string -> (ClubEntryDto -> ClubEntryDto) -> unit) : Element =
        let kit = kitOf club

        let setKit fieldName (updater: ClubKitDto -> ClubKitDto) =
            edit fieldName (fun c ->
                { c with
                    Kit = Some(updater (kitDtoOf (kitOf c))) })

        let colorRow
            fieldName
            (labelText: string)
            (value: string)
            (apply: string -> ClubKitDto -> ClubKitDto)
            : Element =
            vstack
                [ gap 6f; widthFill ]
                [ caption labelText
                  // Wrapping keeps the hex field whole when the swatches fill the row.
                  hstack
                      [ gap 6f; align Align.Center; wrap Wrap.Wrap; widthFill ]
                      [ for swatch in swatches do
                            swatchButton
                                swatch
                                (String.Equals(swatch, value, StringComparison.OrdinalIgnoreCase))
                                (fun () -> setKit fieldName (apply swatch))
                        TextInput.create value "#RRGGBB" [ width 110f; height 34f ] (fun text ->
                            let text = text.Trim()
                            let text = if text.StartsWith "#" then text else "#" + text

                            if isHexColor text then
                                setKit fieldName (apply (text.ToUpperInvariant()))) ] ]

        let patternButton (pattern: KitPattern, labelText: string) : Element =
            let isActive = kit.Pattern = pattern

            vstack
                [ width 96f
                  paddingHorizontal 10f
                  paddingVertical 6f
                  gap 4f
                  align Align.Center
                  cornerRadius 8f
                  background (
                      fill (
                          if isActive then
                              Palette.accent.WithOpacity 0.12f
                          else
                              Color.Transparent
                      )
                  )
                  border (
                      stroke (
                          if isActive then
                              Palette.accent.WithOpacity 0.47f
                          else
                              Palette.border
                      )
                  )
                  cursor Fenix.Platform.Cursor.Hand
                  onClick (fun () -> setKit "kit-pattern" (fun k -> { k with Pattern = string pattern })) ]
                [ Ui.shirt { kit with Pattern = pattern } None 34f
                  Ui.label
                      (if isActive then
                           Palette.bodyBold 11f Palette.accent
                       else
                           Palette.body 11f Palette.textSub)
                      labelText
                      [ textAlign TextAlign.Center ] ]

        vstack
            [ widthFill; gap 14f ]
            [ sectionTitle
                  (tr TranslationKey.ModEditorKit)
                  (if club.Kit.IsNone then
                       tr TranslationKey.ModEditorKitAutoHelp
                   else
                       "")
              row
                  16f
                  [ flexCell
                        1f
                        (colorRow "kit-primary" (tr TranslationKey.ModEditorMainColour) kit.Primary (fun value k ->
                            { k with Primary = value }))
                    flexCell
                        1f
                        (colorRow
                            "kit-secondary"
                            (tr TranslationKey.ModEditorSecondColour)
                            kit.Secondary
                            (fun value k -> { k with Secondary = value })) ]
              vstack
                  [ widthFill; gap 6f ]
                  [ caption (tr TranslationKey.ModEditorPattern)
                    hstack [ gap 8f; wrap Wrap.Wrap ] [ for option in patterns () -> patternButton option ] ] ]

    /// Players are edited in place; the table columns are fixed so the header and every row line up.
    let private playerTable
        (state: ModEditorState)
        (code: string)
        (club: ClubEntryDto)
        (edit: string -> (ClubEntryDto -> ClubEntryDto) -> unit)
        (update: (ClubEntryDto -> ClubEntryDto) -> unit)
        (dispatch: Msg -> unit)
        : Element =
        let query = state.PlayerQuery.Trim().ToLowerInvariant()

        let setPlayer index (updater: PlayerEntryDto -> PlayerEntryDto) (c: ClubEntryDto) =
            { c with
                Players = c.Players |> List.mapi (fun j p -> if j = index then updater p else p) }

        let editPlayer index fieldName updater =
            edit $"player:{index}:{fieldName}" (setPlayer index updater)

        let ratingInput (value: int) (onChange: int -> unit) : Element =
            let color =
                match value with
                | v when v >= 80 -> Palette.success
                | v when v >= 65 -> Palette.textMain
                | _ -> Palette.textMuted

            intInput value 1 100 [ width 56f; textStyle (Palette.bodyBold 12f color) ] onChange

        let playerRow (index: int) (player: PlayerEntryDto) : Element =
            hstack
                [ widthFill
                  paddingVertical 5f
                  gap 8f
                  align Align.Center
                  borderBottom (stroke Palette.border) ]
                [ lineBadge player.Position
                  flexCell
                      3f
                      (textInput player.Name (tr TranslationKey.ModEditorFullName) (fun value ->
                          editPlayer index "name" (fun p -> { p with Name = value })))
                  fixedCell
                      84f
                      (plainSelect positions player.Position (fun value ->
                          editPlayer index "position" (fun p -> { p with Position = value })))
                  fixedCell
                      56f
                      (intInput player.Age 15 45 [] (fun value ->
                          editPlayer index "age" (fun p -> { p with Age = value })))
                  fixedCell
                      56f
                      (ratingInput player.Rating (fun value ->
                          editPlayer index "rating" (fun p ->
                              { p with
                                  Rating = value
                                  Potential = max value p.Potential })))
                  fixedCell
                      74f
                      (ratingInput player.Potential (fun value ->
                          editPlayer index "potential" (fun p ->
                              { p with
                                  Potential = max value p.Rating })))
                  fixedCell
                      116f
                      (select (feet ()) (player.PreferredFoot |> Option.defaultValue "Auto") (fun value ->
                          editPlayer index "foot" (fun p ->
                              { p with
                                  PreferredFoot = (if value = "Auto" then None else Some value) })))
                  fixedCell
                      60f
                      (TextInput.create
                          (player.Nationality |> Option.defaultValue "")
                          code
                          [ widthFill; height 36f ]
                          (fun value ->
                              let value = value.Trim().ToUpperInvariant()

                              editPlayer index "nationality" (fun p ->
                                  { p with
                                      Nationality = (if value = "" then None else Some value) })))
                  fixedCell
                      32f
                      (removeButton (tr TranslationKey.ModEditorRemovePlayer) (fun () ->
                          update (fun c ->
                              { c with
                                  Players =
                                      c.Players
                                      |> List.indexed
                                      |> List.filter (fun (j, _) -> j <> index)
                                      |> List.map snd }))) ]

        let visible =
            club.Players
            |> List.indexed
            |> List.filter (fun (_, player) -> query = "" || player.Name.ToLowerInvariant().Contains query)

        let lineCounts =
            lines ()
            |> List.mapi (fun line (labelText, color) ->
                let count =
                    club.Players |> List.filter (fun p -> lineOf p.Position = line) |> List.length

                chipOf $"{labelText} {count}" (if count = 0 then Palette.textFaint else color))

        vstack
            [ widthFill; gap 10f ]
            [ hstack
                  [ widthFill; gap 8f; align Align.Start ]
                  [ vstack
                        [ widthFill; gap 6f; flex 1f ]
                        [ sectionTitle
                              (tr TranslationKey.ModEditorSquad)
                              (trp TranslationKey.ModEditorSquadDefined [ "count", string club.Players.Length ])
                          hstack [ gap 6f; wrap Wrap.Wrap ] lineCounts ]
                    if club.Players.Length > 6 then
                        TextInput.create
                            state.PlayerQuery
                            (tr TranslationKey.ModEditorSearchPlayer)
                            [ width 180f; height 34f ]
                            (fun text -> dispatch (ModEditorMsg(SearchPlayers text)))
                    actionButton true (tr TranslationKey.ModEditorPlayer) (Some IconKind.Plus) (fun () ->
                        let missing =
                            positions
                            |> List.tryFind (fun position ->
                                not (club.Players |> List.exists (fun p -> p.Position = position)))
                            |> Option.defaultValue "MC"

                        update (fun c ->
                            { c with
                                Players =
                                    c.Players
                                    @ [ UpdateModEditor.createEmptyPlayer
                                            (tr TranslationKey.ModEditorNewPlayer)
                                            missing ] })) ]
              if not club.Players.IsEmpty then
                  row
                      12f
                      [ fixedCell 40f (Ui.label (Palette.body 10f Palette.textFaint) "" [])
                        flexCell 3f (caption (tr TranslationKey.ModEditorNameHeader))
                        fixedCell 84f (caption (tr TranslationKey.ModEditorPos))
                        fixedCell 56f (caption (tr TranslationKey.ModEditorAge))
                        fixedCell 56f (caption (tr TranslationKey.ModEditorRating))
                        fixedCell 74f (caption (tr TranslationKey.ModEditorPotential))
                        fixedCell 116f (caption (tr TranslationKey.ModEditorFoot))
                        fixedCell 60f (caption (tr TranslationKey.ModEditorNat))
                        fixedCell 32f (Ui.label (Palette.body 10f Palette.textFaint) "" []) ]
              for index, player in visible do
                  playerRow index player

              Expander.keyed
                  "modeditor.paste-squad"
                  false
                  (tr TranslationKey.ModEditorPasteSquad)
                  (vstack
                      [ widthFill; gap 8f; paddingTop 6f ]
                      [ hint (tr TranslationKey.ModEditorPasteHelp)
                        TextArea.create
                            state.SquadPaste
                            (tr TranslationKey.ModEditorPastePlaceholder)
                            [ widthFill; height 110f ]
                            (fun text -> dispatch (ModEditorMsg(SetSquadPaste text)))
                        hstack
                            [ gap 10f; align Align.Center ]
                            [ actionButton true (tr TranslationKey.ModEditorAddToSquad) (Some IconKind.Plus) (fun () ->
                                  dispatch (
                                      ModEditorMsg(ImportSquad(code, state.SelectedClubIndex |> Option.defaultValue 0))
                                  ))
                              match state.SquadPasteReport with
                              | Some report ->
                                  Ui.label
                                      (Palette.body 11f Palette.textMuted)
                                      (trp TranslationKey.ModEditorPasteReport [ "report", report ])
                                      []
                              | None -> () ] ])
                  [ widthFill ] ]

    let private clubEditor
        (country: CountryDataDto)
        (index: int)
        (club: ClubEntryDto)
        (state: ModEditorState)
        (dispatch: Msg -> unit)
        : Element =
        let code = country.Country.Code

        let setClub (updater: ClubEntryDto -> ClubEntryDto) (c: CountryDataDto) =
            { c with
                Clubs = c.Clubs |> List.mapi (fun j cl -> if j = index then updater cl else cl) }

        let edit fieldName updater =
            dispatch (ModEditorMsg(EditCountry(code, $"club:{index}:{fieldName}", setClub updater)))

        let update updater =
            dispatch (ModEditorMsg(UpdateCountry(code, setClub updater)))

        let divisions =
            [ 0 .. max (country.LeagueNames.Length - 1) club.LeagueLevel ]
            |> List.map (fun level -> leagueName country level)

        let reputationPill (value: int option) (labelText: string) : Element =
            let isActive =
                match club.Reputation, value with
                | None, None -> true
                | Some current, Some tier -> tierOf current = tier
                | _ -> false

            pill labelText isActive (fun () -> edit "reputation" (fun c -> { c with Reputation = value }))

        let identityPill (value: Philosophy option) (labelText: string) : Element =
            let current = club.Identity |> Option.bind Philosophy.tryParse

            pill labelText (current = value) (fun () ->
                edit "identity" (fun c ->
                    { c with
                        Identity = value |> Option.map Philosophy.code }))

        vstack
            [ widthFill; gap 14f ]
            [ Card.create
                  [ widthFill; gap 12f; padding 16f ]
                  [ hstack
                        [ widthFill; gap 20f; align Align.Start ]
                        [ Ui.crest (kitOf club) 104f
                          vstack
                              [ widthFill; gap 12f; flex 1f ]
                              [ row
                                    16f
                                    [ flexCell
                                          2f
                                          (field
                                              (tr TranslationKey.ModEditorName)
                                              (textInput club.Name "" (fun value ->
                                                  edit "name" (fun c -> { c with Name = value }))))
                                      flexCell
                                          1f
                                          (field
                                              (tr TranslationKey.ModEditorDivision)
                                              (plainSelect divisions (leagueName country club.LeagueLevel) (fun value ->
                                                  match divisions |> List.tryFindIndex ((=) value) with
                                                  | Some level ->
                                                      edit "division" (fun c -> { c with LeagueLevel = level })
                                                  | None -> ()))) ]
                                vstack
                                    [ widthFill; gap 6f ]
                                    [ caption (tr TranslationKey.ModEditorReputation)
                                      hstack
                                          [ widthFill; gap 6f; wrap Wrap.Wrap ]
                                          [ reputationPill None (tr TranslationKey.ModEditorAutomatic)
                                            for value, labelText in reputationTiers () do
                                                reputationPill (Some value) labelText ]
                                      hint (
                                          if club.Reputation.IsNone then
                                              tr TranslationKey.ModEditorReputationAuto
                                          else
                                              tr TranslationKey.ModEditorReputationManual
                                      ) ]
                                vstack
                                    [ widthFill; gap 6f ]
                                    [ caption (tr TranslationKey.ModEditorIdentity)
                                      hstack
                                          [ widthFill; gap 6f; wrap Wrap.Wrap ]
                                          [ identityPill None (tr TranslationKey.ModEditorNone)
                                            for philosophy in Philosophy.all do
                                                identityPill (Some philosophy) (tr (TacticsText.philosophy philosophy)) ]
                                      hint (tr TranslationKey.ModEditorIdentityHelp) ] ]
                          iconButton IconKind.Trash (tr TranslationKey.ModEditorDeleteClub) true (fun () ->
                              dispatch (ModEditorMsg(SelectEditorClub None))

                              dispatch (
                                  ModEditorMsg(
                                      UpdateCountry(
                                          code,
                                          fun c ->
                                              { c with
                                                  Clubs =
                                                      c.Clubs
                                                      |> List.indexed
                                                      |> List.filter (fun (j, _) -> j <> index)
                                                      |> List.map snd }
                                      )
                                  )
                              )) ] ]
              Card.create [ widthFill; gap 12f; padding 16f ] [ kitEditor club edit ]
              Card.create [ widthFill; gap 12f; padding 16f ] [ playerTable state code club edit update dispatch ] ]

    let private cupsSection (country: CountryDataDto) (dispatch: Msg -> unit) : Element =
        let code = country.Country.Code

        // Knockout cups are the common case and get plain controls; any other format string written
        // by hand stays editable as text instead of being silently rewritten.
        let knockout (format: string) =
            let m = Regex.Match(format, "^SK:(SingleLeg|TwoLegs):(\\w+)$")

            if m.Success then
                Some(m.Groups.[1].Value, m.Groups.[2].Value)
            else
                None

        vstack
            [ widthFill; gap 10f ]
            [ hint (tr TranslationKey.ModEditorCupsHelp)
              for index in 0 .. country.Cups.Length - 1 do
                  let cup = country.Cups.[index]

                  let editCup updater =
                      dispatch (ModEditorMsg(UpdateCup(code, index, updater)))

                  Card.create
                      [ widthFill; gap 12f; padding 16f ]
                      [ hstack
                            [ widthFill; gap 12f; align Align.Start ]
                            [ flexCell
                                  1f
                                  (match knockout cup.Format with
                                   | Some(legs, resolution) ->
                                       row
                                           16f
                                           [ flexCell
                                                 2f
                                                 (field
                                                     (tr TranslationKey.ModEditorCup)
                                                     (textInput cup.Name "" (fun value ->
                                                         editCup (fun c -> { c with Name = value }))))
                                             flexCell
                                                 1f
                                                 (field
                                                     (tr TranslationKey.ModEditorTies)
                                                     (select (legOptions ()) legs (fun value ->
                                                         editCup (fun c ->
                                                             { c with
                                                                 Format = $"SK:{value}:{resolution}" }))))
                                             flexCell
                                                 1f
                                                 (field
                                                     (tr TranslationKey.ModEditorIfLevel)
                                                     (select (tieResolutions ()) resolution (fun value ->
                                                         editCup (fun c -> { c with Format = $"SK:{legs}:{value}" })))) ]
                                   | None ->
                                       row
                                           16f
                                           [ flexCell
                                                 2f
                                                 (field
                                                     (tr TranslationKey.ModEditorCup)
                                                     (textInput cup.Name "" (fun value ->
                                                         editCup (fun c -> { c with Name = value }))))
                                             flexCell
                                                 2f
                                                 (fieldWithHint
                                                     (tr TranslationKey.ModEditorFormat)
                                                     (tr TranslationKey.ModEditorFormatHelp)
                                                     (textInput cup.Format "" (fun value ->
                                                         editCup (fun c -> { c with Format = value })))) ])
                              removeButton (tr TranslationKey.ModEditorRemoveCup) (fun () ->
                                  dispatch (ModEditorMsg(RemoveCup(code, index)))) ] ]
              hstack
                  [ gap 10f; align Align.Start ]
                  [ actionButton true (tr TranslationKey.ModEditorAddCup) (Some IconKind.Plus) (fun () ->
                        dispatch (
                            ModEditorMsg(
                                AddCup(
                                    code,
                                    { Name = tr TranslationKey.ModEditorDefaultCupName
                                      Format = "SK:SingleLeg:ExtraTimeThenPenalties" }
                                )
                            )
                        )) ] ]

    let private namesSection (country: CountryDataDto) (dispatch: Msg -> unit) : Element =
        let code = country.Country.Code

        let entries (text: string) =
            text.Split([| '\n'; '\r'; ',' |], StringSplitOptions.RemoveEmptyEntries)
            |> Array.map _.Trim()
            |> Array.filter ((<>) "")
            |> Array.toList

        let column
            (fieldName: string)
            (title: string)
            (values: string list)
            (apply: string list -> NamePoolDto -> NamePoolDto)
            =
            Card.create
                [ widthFill; gap 12f; padding 16f ]
                [ sectionTitle $"{title} · {values.Length}" ""
                  TextArea.create (String.concat "\n" values) "" [ widthFill; height 180f ] (fun text ->
                      dispatch (
                          ModEditorMsg(
                              EditCountry(
                                  code,
                                  fieldName,
                                  fun c ->
                                      { c with
                                          Names = apply (entries text) c.Names }
                              )
                          )
                      )) ]

        vstack
            [ widthFill; gap 10f ]
            [ hint (tr TranslationKey.ModEditorNamesHelp)
              row
                  16f
                  [ flexCell
                        1f
                        (column
                            "first-names"
                            (tr TranslationKey.ModEditorFirstNames)
                            country.Names.FirstNames
                            (fun names pool -> { pool with FirstNames = names }))
                    flexCell
                        1f
                        (column
                            "last-names"
                            (tr TranslationKey.ModEditorLastNames)
                            country.Names.LastNames
                            (fun names pool -> { pool with LastNames = names })) ] ]

    let private countryHeader (state: ModEditorState) (country: CountryDataDto) : Element =
        let source = state.Document.Sources |> Map.tryFind country.Country.Code
        let players = country.Clubs |> List.sumBy _.Players.Length

        let section =
            match state.ActiveSubTab with
            | ModEditorSubTab.Clubs -> tr TranslationKey.ModEditorClubs
            | ModEditorSubTab.Leagues -> tr TranslationKey.ModEditorLeagues
            | ModEditorSubTab.Cups -> tr TranslationKey.ModEditorCups
            | ModEditorSubTab.NamePool -> tr TranslationKey.ModEditorNames
            | ModEditorSubTab.General -> tr TranslationKey.ModEditorCountry

        let summary =
            [ countOf
                  country.LeagueNames.Length
                  TranslationKey.ModEditorDivisionOne
                  TranslationKey.ModEditorDivisionMany
              countOf country.Clubs.Length TranslationKey.ModEditorClubOne TranslationKey.ModEditorClubMany
              countOf players TranslationKey.ModEditorDefinedPlayerOne TranslationKey.ModEditorDefinedPlayerMany
              countOf country.Cups.Length TranslationKey.ModEditorCupOne TranslationKey.ModEditorCupMany ]
            |> String.concat " · "

        hstack
            [ widthFill
              align Align.Center
              shrink 0f
              paddingHorizontal 24f
              paddingVertical 14f
              borderBottom (stroke Palette.border) ]
            [ vstack
                  [ gap 2f; flex 1f ]
                  [ hstack
                        [ gap 8f; align Align.Center ]
                        [ Ui.label (Palette.display 18f Palette.textMain) country.Country.Name []
                          Ui.label (Palette.display 18f Palette.textFaint) $"› {section}" [] ]
                    hint summary ]
              match source with
              | Some source -> chipOf (trp TranslationKey.ModEditorCopyOf [ "mod", source.ModId ]) Palette.accentAlt
              | None -> () ]

    let private worldTab (state: ModEditorState) (dispatch: Msg -> unit) : Element =
        let selected =
            state.SelectedCountryCode
            |> Option.bind (fun code -> state.Document.Countries |> Map.tryFind code)

        match selected with
        | None ->
            scrollArea
                28f
                24f
                [ EmptyState.create
                      (UiIcons.glyph IconKind.Home)
                      (tr TranslationKey.ModEditorPickCountry)
                      (tr TranslationKey.ModEditorPickCountryHelp)
                      [] ]
        | Some country ->
            let body: Element =
                match state.ActiveSubTab with
                | ModEditorSubTab.Clubs ->
                    let club =
                        state.SelectedClubIndex
                        |> Option.bind (fun index ->
                            country.Clubs |> List.tryItem index |> Option.map (fun club -> index, club))

                    hstack
                        [ widthFill; heightFill; flex 1f; align Align.Start ]
                        [ clubList state country dispatch
                          match club with
                          | Some(index, club) -> scrollArea 24f 20f [ clubEditor country index club state dispatch ]
                          | None ->
                              scrollArea
                                  24f
                                  20f
                                  [ EmptyState.create
                                        (UiIcons.glyph IconKind.SoccerField)
                                        (tr TranslationKey.ModEditorPickClub)
                                        (tr TranslationKey.ModEditorPickClubHelp)
                                        [] ] ]
                | ModEditorSubTab.Leagues -> scrollArea 24f 20f [ leaguesSection country dispatch ]
                | ModEditorSubTab.Cups -> scrollArea 24f 20f [ cupsSection country dispatch ]
                | ModEditorSubTab.NamePool -> scrollArea 24f 20f [ namesSection country dispatch ]
                | ModEditorSubTab.General -> scrollArea 24f 20f [ generalSection state country dispatch ]

            vstack [ widthFill; heightFill; flex 1f ] [ countryHeader state country; body ]

    // ─── International ────────────────────────────────────────────────────────

    let private internationalTab (state: ModEditorState) (dispatch: Msg -> unit) : Element =
        let comps = state.Document.InternationalComps

        scrollArea
            28f
            24f
            [ sectionTitle
                  (tr TranslationKey.ModEditorInternationalTitle)
                  (tr TranslationKey.ModEditorInternationalHelp)
              for index in 0 .. comps.Length - 1 do
                  let comp = comps.[index]

                  let edit updater =
                      dispatch (ModEditorMsg(UpdateInternationalComp(index, updater)))

                  Card.create
                      [ widthFill; gap 12f; padding 16f ]
                      [ hstack
                            [ widthFill; gap 12f; align Align.Start ]
                            [ flexCell
                                  1f
                                  (row
                                      16f
                                      [ flexCell
                                            2f
                                            (field
                                                (tr TranslationKey.ModEditorName)
                                                (textInput comp.Name "" (fun value ->
                                                    edit (fun c -> { c with Name = value }))))
                                        flexCell
                                            1f
                                            (field
                                                (tr TranslationKey.ModEditorConfederation)
                                                (select
                                                    (confederations ())
                                                    (comp.Confederation |> Option.defaultValue "UEFA")
                                                    (fun value -> edit (fun c -> { c with Confederation = Some value }))))
                                        flexCell
                                            2f
                                            (field
                                                (tr TranslationKey.ModEditorFormat)
                                                (textInput comp.Format "" (fun value ->
                                                    edit (fun c -> { c with Format = value })))) ])
                              removeButton (tr TranslationKey.ModEditorRemove) (fun () ->
                                  dispatch (ModEditorMsg(RemoveInternationalComp index))) ] ]
              hstack
                  [ gap 10f; align Align.Start ]
                  [ actionButton true (tr TranslationKey.ModEditorAddCompetition) (Some IconKind.Plus) (fun () ->
                        dispatch (
                            ModEditorMsg(
                                AddInternationalComp
                                    { Name = tr TranslationKey.ModEditorDefaultCompName
                                      Confederation = Some "UEFA"
                                      Format = "SK:TwoLegs:ExtraTimeThenPenalties"
                                      Qualification = [] }
                            )
                        )) ] ]

    // ─── Publish ──────────────────────────────────────────────────────────────

    let private diagnosticTarget (state: ModEditorState) (diagnostic: ModDiagnostic) =
        let text =
            [ diagnostic.EntityId; diagnostic.JsonPath; diagnostic.RelativePath ]
            |> List.choose id
            |> String.concat " "

        let countryMatch = Regex.Match(text, "country[/-]([a-zA-Z0-9]+)")

        let code =
            if countryMatch.Success then
                state.Document.Countries
                |> Map.tryFindKey (fun key _ ->
                    String.Equals(key, countryMatch.Groups.[1].Value, StringComparison.OrdinalIgnoreCase))
            else
                None

        let clubMatch = Regex.Match(text, "Clubs/(\\d+)")

        let club =
            if clubMatch.Success then
                Some(int clubMatch.Groups.[1].Value)
            else
                None

        code |> Option.map (fun code -> code, club)

    let private diagnosticCard (state: ModEditorState) (diagnostic: ModDiagnostic) (dispatch: Msg -> unit) : Element =
        let target = diagnosticTarget state diagnostic

        let location =
            [ diagnostic.JsonPath; diagnostic.EntityId ]
            |> List.choose id
            |> String.concat " · "

        hstack
            [ widthFill
              gap 12f
              padding 14f
              cornerRadius 8f
              align Align.Center
              background (fill (Palette.danger.WithOpacity 0.08f))
              border (stroke (Palette.danger.WithOpacity 0.4f)) ]
            [ vstack
                  [ gap 3f; flex 1f ]
                  [ Ui.label (Palette.bodyBold 13f Palette.textMain) diagnostic.Message [ textWrap true ]
                    if diagnostic.SuggestedAction <> "" then
                        hint diagnostic.SuggestedAction
                    if location <> "" then
                        Ui.label (Palette.body 10f Palette.textDim) location [ textWrap true ] ]
              match target with
              | Some(code, club) ->
                  Button.create
                      ButtonVariant.Secondary
                      (Ui.buttonIcon (Some IconKind.ArrowRight))
                      (tr TranslationKey.ModEditorGo)
                      [ onClick (fun () ->
                            dispatch (ModEditorMsg(SetTab ModEditorTab.World))
                            dispatch (ModEditorMsg(SelectCountry(Some code)))

                            match club with
                            | Some index ->
                                dispatch (ModEditorMsg(SetSubTab ModEditorSubTab.Clubs))
                                dispatch (ModEditorMsg(SelectEditorClub(Some index)))
                            | None -> dispatch (ModEditorMsg(SetSubTab ModEditorSubTab.General))) ]
              | None -> () ]

    let private publishTab (state: ModEditorState) (dispatch: Msg -> unit) : Element =
        let document = state.Document
        let manifest = document.Manifest
        let clubs = document.Countries.Values |> Seq.sumBy _.Clubs.Length

        let players =
            document.Countries.Values
            |> Seq.sumBy (fun country -> country.Clubs |> List.sumBy _.Players.Length)

        let overrides = document.Sources.Count + document.CompetitionSources.Count
        let canPublish = state.Validated && state.Errors.IsEmpty

        let detailsReady =
            [ manifest.Name; manifest.Id; manifest.Version ]
            |> List.forall (String.IsNullOrWhiteSpace >> not)

        let nothingToPublish =
            document.Countries.IsEmpty && document.InternationalComps.IsEmpty

        let outcome: Element option =
            match state.PublishStatus with
            | Published(path, true) when not state.IsDirty ->
                Some(
                    Banner.create
                        Tone.Success
                        (UiIcons.glyph IconKind.CircleCheckFilled)
                        (trp TranslationKey.ModEditorPublishedEnabled [ "file", IO.Path.GetFileName path ])
                        ""
                        []
                )
            | Published(path, false) when not state.IsDirty ->
                Some(
                    Banner.create
                        Tone.Success
                        (UiIcons.glyph IconKind.CircleCheckFilled)
                        (trp TranslationKey.ModEditorPublishedDisabled [ "file", IO.Path.GetFileName path ])
                        ""
                        []
                )
            | PublishFailed error ->
                Some(Banner.create Tone.Danger (UiIcons.glyph IconKind.AlertCircleFilled) error "" [])
            | _ -> None

        let publishButton (labelText: string) (isPrimary: bool) (enable: bool) : Element =
            let publishProps =
                if canPublish then
                    [ onClick (fun () -> dispatch (ModEditorMsg(PublishMod enable))) ]
                else
                    [ disabledBecause "" ]

            if isPrimary then
                Button.primary labelText publishProps
            else
                Button.secondary labelText publishProps

        vstack
            [ widthFill; gap 14f ]
            [ sectionTitle (tr TranslationKey.ModEditorPublish) (tr TranslationKey.ModEditorPublishIntro)
              match outcome with
              | Some banner -> banner
              | None -> ()
              Card.create
                  [ widthFill; gap 12f; padding 16f ]
                  [ if detailsReady then
                        checkRow
                            IconKind.CircleCheckFilled
                            Palette.success
                            (tr TranslationKey.ModEditorDetailsComplete)
                            $"{manifest.Name} · {manifest.Id} · v{manifest.Version}"
                    else
                        checkRow
                            IconKind.AlertTriangle
                            Palette.warning
                            (tr TranslationKey.ModEditorDetailsMissing)
                            (tr TranslationKey.ModEditorDetailsMissingHelp)
                    checkRow
                        (if nothingToPublish then
                             IconKind.AlertTriangle
                         else
                             IconKind.CircleCheckFilled)
                        (if nothingToPublish then
                             Palette.warning
                         else
                             Palette.success)
                        (tr TranslationKey.ModEditorContent)
                        ([ countOf
                               document.Countries.Count
                               TranslationKey.ModEditorCountryOne
                               TranslationKey.ModEditorCountryMany
                           countOf clubs TranslationKey.ModEditorClubOne TranslationKey.ModEditorClubMany
                           countOf players TranslationKey.ModEditorPlayerOne TranslationKey.ModEditorPlayerMany
                           countOf
                               document.InternationalComps.Length
                               TranslationKey.ModEditorCompetitionOne
                               TranslationKey.ModEditorCompetitionMany
                           countOf overrides TranslationKey.ModEditorBaseCopyOne TranslationKey.ModEditorBaseCopyMany ]
                         |> String.concat " · ")
                    if not state.Validated then
                        checkRow IconKind.ClockHour4 Palette.textMuted (tr TranslationKey.ModEditorChecking) ""
                    elif state.Errors.IsEmpty then
                        checkRow
                            IconKind.CircleCheckFilled
                            Palette.success
                            (tr TranslationKey.ModEditorLoadsClean)
                            (tr TranslationKey.ModEditorLoadsCleanHelp)
                    else
                        checkRow
                            IconKind.AlertCircleFilled
                            Palette.danger
                            (countOf
                                state.Errors.Length
                                TranslationKey.ModEditorIssueOne
                                TranslationKey.ModEditorIssueMany)
                            (tr TranslationKey.ModEditorIssuesHelp)

                        vstack
                            [ widthFill; gap 8f; paddingLeft 30f ]
                            [ for diagnostic in state.Errors do
                                  diagnosticCard state diagnostic dispatch ] ]
              Card.create
                  [ widthFill; gap 12f; padding 16f ]
                  [ hstack
                        [ widthFill; gap 16f; align Align.Center ]
                        [ vstack
                              [ gap 3f; flex 1f ]
                              [ Ui.bold 14f Palette.textMain (ModEditorPackage.fileNameFor manifest) []
                                hint (tr TranslationKey.ModEditorPublishAndPlayHelp) ]
                          hstack
                              [ gap 8f; align Align.Center; shrink 0f ]
                              [ publishButton (tr TranslationKey.ModEditorPublishOnly) false false
                                publishButton (tr TranslationKey.ModEditorPublishAndPlay) true true ] ] ] ]

    // ─── Root ─────────────────────────────────────────────────────────────────

    let view (state: State) (dispatch: Msg -> unit) : Element =
        let editor = state.ModEditor

        if not editor.HasDocument || editor.ActiveTab = ModEditorTab.Start then
            vstack
                [ widthFill; heightFill ]
                [ hstack
                      [ widthFill
                        align Align.Center
                        shrink 0f
                        paddingHorizontal 20f
                        paddingVertical 10f
                        background (fill Palette.bgSidebar)
                        borderBottom (stroke Palette.border) ]
                      [ Button.create
                            ButtonVariant.Secondary
                            (Ui.buttonIcon (Some IconKind.ArrowLeft))
                            (tr TranslationKey.ModEditorMainMenu)
                            [ onClick (fun () -> dispatch GoBack) ] ]
                  scrollArea 32f 28f [ startView editor dispatch ] ]
        else
            let content: Element =
                match editor.ActiveTab with
                | ModEditorTab.World -> worldTab editor dispatch
                | ModEditorTab.International -> internationalTab editor dispatch
                | ModEditorTab.Publish -> scrollArea 28f 24f [ publishTab editor dispatch ]
                | _ -> detailsTab editor dispatch

            vstack
                [ widthFill; heightFill ]
                [ header editor dispatch
                  hstack
                      [ widthFill; heightFill; flex 1f; align Align.Start ]
                      [ outline editor dispatch
                        vstack [ widthFill; heightFill; flex 1f; minWidth 0f ] [ content ] ] ]
