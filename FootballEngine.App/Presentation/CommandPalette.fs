namespace FootballEngine

open System
open System.Globalization
open System.Text
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Routing
open FootballEngine.Settings

/// Pure fuzzy-indexed Universal Command Palette (`Ctrl+K` / `Ctrl+F`).
/// Indexes Players, Clubs, Competitions, Staff, Inbox messages, Pages, and instant Actions
/// (theme switching, density toggle, sidebar toggle, language, advance, save, shortcuts).
module CommandPalette =

    [<RequireQualifiedAccess>]
    type CommandCategory =
        | Recent
        | Action
        | Page
        | Player
        | Club
        | Competition
        | Staff
        | Inbox

    type CommandItem =
        { Id: string
          Category: CommandCategory
          Title: string
          Subtitle: string
          Badge: string option
          ShortcutHint: string option
          Action: CommandAction
          Score: int }

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let categoryLabel (category: CommandCategory) : string =
        match category with
        | CommandCategory.Recent -> es' "Recientes" "Recent"
        | CommandCategory.Action -> es' "Acciones" "Actions"
        | CommandCategory.Page -> es' "Pantallas" "Pages"
        | CommandCategory.Player -> es' "Jugadores" "Players"
        | CommandCategory.Club -> es' "Clubes" "Clubs"
        | CommandCategory.Competition -> es' "Competiciones" "Competitions"
        | CommandCategory.Staff -> es' "Personal" "Staff"
        | CommandCategory.Inbox -> es' "Bandeja" "Inbox"

    /// Strips diacritics and folds to lowercase so "martinez" matches "Martínez" and "fc barca" matches "FC Barcelona".
    let normalize (value: string) : string =
        if String.IsNullOrWhiteSpace value then
            ""
        else
            let formD = value.Trim().Normalize(NormalizationForm.FormD)
            let sb = StringBuilder(formD.Length)

            for ch in formD do
                if CharUnicodeInfo.GetUnicodeCategory ch <> UnicodeCategory.NonSpacingMark then
                    sb.Append(Char.ToLowerInvariant ch) |> ignore

            sb.ToString()

    /// Scores how well `normalizedQuery` matches `candidate`. Returns `None` when it does not match.
    let fuzzyScore (normalizedQuery: string) (candidate: string) : int option =
        if normalizedQuery = "" then
            Some 0
        else
            let text = normalize candidate

            if text = "" then
                None
            elif text = normalizedQuery then
                Some 1200
            elif text.StartsWith(normalizedQuery, StringComparison.Ordinal) then
                Some(1000 - min 150 (text.Length - normalizedQuery.Length))
            else
                let idx = text.IndexOf(normalizedQuery, StringComparison.Ordinal)

                if idx >= 0 then
                    let boundary =
                        idx = 0 || text[idx - 1] = ' ' || text[idx - 1] = '-' || text[idx - 1] = '/'

                    let baseScore = if boundary then 820 else 580
                    Some(baseScore - min 120 idx)
                else
                    // Ordered subsequence match across all query tokens (supports multi-word like "arg bar").
                    let tokens = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries)

                    let matchToken (tok: string) =
                        let tIdx = text.IndexOf(tok, StringComparison.Ordinal)

                        if tIdx >= 0 then
                            let boundary =
                                tIdx = 0 || text[tIdx - 1] = ' ' || text[tIdx - 1] = '-' || text[tIdx - 1] = '/'

                            Some(if boundary then 320 else 210)
                        else
                            let mutable qi = 0
                            let mutable ti = 0
                            let mutable consecutive = 0
                            let mutable bonus = 0

                            while qi < tok.Length && ti < text.Length do
                                if tok[qi] = text[ti] then
                                    qi <- qi + 1
                                    consecutive <- consecutive + 1

                                    if ti = 0 || text[ti - 1] = ' ' then
                                        bonus <- bonus + 28

                                    bonus <- bonus + consecutive * 12
                                else
                                    consecutive <- 0

                                ti <- ti + 1

                            if qi = tok.Length then Some(100 + min 180 bonus) else None

                    let mutable total = 0
                    let mutable ok = true

                    for tok in tokens do
                        if ok then
                            match matchToken tok with
                            | Some s -> total <- total + s
                            | None -> ok <- false

                    if ok then Some total else None

    let private actionItems (state: State) : (string * CommandItem) list =
        let look = state.Settings.Appearance

        let nextDensity =
            if look.Density = UiDensity.Compact then
                UiDensity.Comfortable
            else
                UiDensity.Compact

        let densityTitle =
            if nextDensity = UiDensity.Compact then
                es' "Cambiar a densidad compacta" "Switch to compact density"
            else
                es' "Cambiar a densidad cómoda" "Switch to comfortable density"

        let sidebarTitle =
            if state.SidebarCollapsed then
                es' "Expandir barra lateral" "Expand sidebar"
            else
                es' "Plegar barra lateral" "Collapse sidebar"

        let item id title subtitle keywords badge shortcutHint action =
            let searchText = $"{title} {subtitle} {keywords}"

            searchText,
            { Id = id
              Category = CommandCategory.Action
              Title = title
              Subtitle = subtitle
              Badge = badge
              ShortcutHint = shortcutHint
              Action = action
              Score = 0 }

        [ item
              "action.advance"
              (es' "Avanzar al próximo evento" "Advance to next event")
              (es' "Continúa la carrera hasta el siguiente partido o aviso" "Continue career to the next match or event")
              "continue next day play avanzar seguir partido"
              None
              (Some "Ctrl+Enter")
              CommandAdvance
          item
              "action.save"
              (es' "Guardar carrera" "Save career")
              (es' "Guarda el progreso actual en el archivo activo" "Save current progress to the active slot")
              "save guardar disco"
              None
              (Some "Ctrl+S")
              CommandSave
          item
              "action.sidebar"
              sidebarTitle
              (es' "Alterna entre barra completa e íconos compactos" "Toggle between full sidebar and icon rail")
              "sidebar menu panel barra lateral plegar"
              None
              (Some "Ctrl+B")
              CommandToggleSidebar
          item
              "action.density"
              densityTitle
              (es'
                  "Ajusta la altura de filas y espaciado en tablas y listas"
                  "Adjust row height and spacing across tables and lists")
              "density compact comfortable densidad compacta comoda"
              None
              None
              (CommandSetDensity nextDensity)
          item
              "action.shortcuts"
              (es' "Ver atajos de teclado" "Show keyboard shortcuts")
              (es' "Lista completa de navegación rápida y teclas" "Full reference of shortcuts and navigation keys")
              "help shortcuts keys atajos teclado ayuda"
              None
              (Some "Shift+?")
              CommandOpenShortcutsHelp
          item
              "action.theme.night"
              (es' "Tema: Stadium Night" "Theme: Stadium Night")
              (es' "Oscuro clásico — obsidiana y oro" "Classic dark — obsidian & gold")
              "theme tema oscuro dark stadium night gold oro"
              (if look.Theme = ThemePreset.StadiumNight then
                   Some(es' "Activo" "Active")
               else
                   None)
              None
              (CommandSetTheme ThemePreset.StadiumNight)
          item
              "action.theme.slate"
              (es' "Tema: Tactical Slate" "Theme: Tactical Slate")
              (es' "Oscuro analítico — índigo grafito y cian" "Analytical dark — graphite indigo & cyan")
              "theme tema oscuro dark tactical slate cyan azul"
              (if look.Theme = ThemePreset.TacticalSlate then
                   Some(es' "Activo" "Active")
               else
                   None)
              None
              (CommandSetTheme ThemePreset.TacticalSlate)
          item
              "action.theme.pitch"
              (es' "Tema: Floodlit Pitch" "Theme: Floodlit Pitch")
              (es' "Oscuro de estadio — verde profundo y lima" "Stadium turf dark — deep forest & lime")
              "theme tema oscuro dark floodlit pitch green verde cesped"
              (if look.Theme = ThemePreset.FloodlitPitch then
                   Some(es' "Activo" "Active")
               else
                   None)
              None
              (CommandSetTheme ThemePreset.FloodlitPitch)
          item
              "action.theme.paper"
              (es' "Tema: Matchday Paper" "Theme: Matchday Paper")
              (es' "Claro editorial — papel marfil y azul marino" "Editorial light — warm ivory & navy")
              "theme tema claro light matchday paper editorial dia"
              (if look.Theme = ThemePreset.MatchdayPaper then
                   Some(es' "Activo" "Active")
               else
                   None)
              None
              (CommandSetTheme ThemePreset.MatchdayPaper)
          item
              "action.theme.studio"
              (es' "Tema: Studio Light" "Theme: Studio Light")
              (es' "Claro moderno — alabastro limpio y esmeralda" "Clean light — cool alabaster & emerald")
              "theme tema claro light studio white blanco"
              (if look.Theme = ThemePreset.StudioLight then
                   Some(es' "Activo" "Active")
               else
                   None)
              None
              (CommandSetTheme ThemePreset.StudioLight)
          item
              "action.theme.club"
              (es' "Tema: Colores del club" "Theme: Club Adaptive")
              (es'
                  "Paleta OKLCH dinámica derivada de tu club actual"
                  "Dynamic OKLCH palette derived from your managed club")
              "theme tema club adaptive camiseta dinamico"
              (if look.Theme = ThemePreset.ClubAdaptive then
                   Some(es' "Activo" "Active")
               else
                   None)
              None
              (CommandSetTheme ThemePreset.ClubAdaptive)
          item
              "action.highcontrast"
              (if look.HighContrast then
                   es' "Desactivar alto contraste" "Disable high contrast"
               else
                   es' "Activar alto contraste" "Enable high contrast")
              (es' "Refuerza bordes y legibilidad de texto" "Strengthen borders and text legibility")
              "contrast contraste accesibilidad accessibility"
              None
              None
              CommandToggleHighContrast
          item
              "action.lang.es"
              "Idioma: Español"
              (es' "Cambia la interfaz al español" "Switch interface language to Spanish")
              "language idioma espanol spanish es"
              (if look.Language = "es" then Some "ES" else None)
              None
              (CommandSetLanguage "es")
          item
              "action.lang.en"
              "Language: English"
              (es' "Cambia la interfaz al inglés" "Switch interface language to English")
              "language idioma english ingles en"
              (if look.Language = "en" then Some "EN" else None)
              None
              (CommandSetLanguage "en") ]

    let private pageItems (state: State) : (string * CommandItem) list =
        let tr key = Localization.resolve key []

        let employed, gsOpt =
            match state.Mode with
            | InGame(gs, Employed _) -> true, Some gs
            | InGame(gs, NotEmployed) -> false, Some gs
            | _ -> false, None

        let national = gsOpt |> Option.exists (fun gs -> (NationalSquad.managed gs).IsSome)

        let entry id title keywords shortcutHint (route: Route) =
            if Route.canNavigate employed route then
                Some(
                    $"{title} {keywords}",
                    { Id = id
                      Category = CommandCategory.Page
                      Title = title
                      Subtitle = es' "Ir a pantalla" "Go to page"
                      Badge = None
                      ShortcutHint = shortcutHint
                      Action = CommandNavigate route
                      Score = 0 }
                )
            else
                None

        [ yield entry "page.home" (tr TranslationKey.Today) "home hoy inicio dashboard" (Some "Alt+1") Route.Home
          yield
              entry
                  "page.inbox"
                  (tr TranslationKey.Inbox)
                  "inbox bandeja mensajes correos mail"
                  (Some "Alt+2")
                  (Route.Inbox(InboxRoute None))
          yield entry "page.news" (tr TranslationKey.News) "news noticias prensa mundo" None Route.News
          yield entry "page.career" (tr TranslationKey.Career) "career carrera manager perfil" None Route.Career
          if not national then
              yield
                  entry
                      "page.squad"
                      (tr TranslationKey.Squad)
                      "squad plantilla jugadores equipo"
                      (Some "Alt+3")
                      (Route.Squad SquadRoute.All)
          yield
              entry
                  "page.tactics"
                  (tr TranslationKey.Tactics)
                  "tactics tactica formacion alineacion"
                  (Some "Alt+4")
                  (Route.Tactics TacticsRoute.Overview)
          if not national then
              yield
                  entry
                      "page.training"
                      (tr TranslationKey.Training)
                      "training entrenamiento carga"
                      (Some "Alt+5")
                      (Route.Training TrainingRoute.Overview)

              yield
                  entry
                      "page.academy"
                      (tr TranslationKey.Academy)
                      "academy cantera juveniles inferiores"
                      None
                      Route.Academy
          if national then
              yield
                  entry
                      "page.national"
                      (tr TranslationKey.NationalSquad)
                      "national seleccion convocatoria"
                      None
                      Route.NationalSquad
          yield
              entry
                  "page.calendar"
                  (tr TranslationKey.Calendar)
                  "calendar calendario partidos fixtures"
                  (Some "Alt+6")
                  Route.Calendar
          match gsOpt |> Option.bind CareerFlow.lastResult with
          | Some(matchId, _) ->
              yield
                  entry
                      "page.lastmatch"
                      (tr TranslationKey.LastMatch)
                      "last match ultimo partido postmatch resumen"
                      None
                      (Route.Match(matchId, MatchPhase.Postmatch))
          | None -> ()
          if not national then
              yield
                  entry
                      "page.transfers"
                      (tr TranslationKey.Transfers)
                      "transfers mercado fichajes ofertas"
                      (Some "Alt+7")
                      (Route.Transfers TransferRoute.Market)

              yield
                  entry
                      "page.scouting"
                      (tr TranslationKey.Scouting)
                      "scouting ojeo reportes ojeadores"
                      (Some "Alt+8")
                      (Route.Scouting ScoutingRoute.Overview)

              yield
                  entry
                      "page.finances"
                      (tr TranslationKey.Finances)
                      "finances finanzas presupuesto caja"
                      (Some "Alt+9")
                      (Route.Finances FinanceRoute.Overview)
          yield entry "page.board" (tr TranslationKey.Board) "board directiva hinchada objetivos" None Route.Board
          yield entry "page.world" (tr TranslationKey.NewsFilterWorld) "world mundo paises ligas" None Route.World
          yield
              entry
                  "page.settings"
                  (tr TranslationKey.Settings)
                  "settings ajustes configuracion tema colores"
                  None
                  Route.Settings ]
        |> List.choose id

    let private worldMatches (normalizedQuery: string) (gs: GameState) : CommandItem list =
        let results = ResizeArray<CommandItem>()

        let countryLabel (code: CountryCode) =
            gs.Countries
            |> Map.tryFind code
            |> Option.map (fun (c: CountryData) -> Formatters.countryName c.Country.Name)
            |> Option.defaultValue code

        // 1. Clubs
        for KeyValue(clubId, club) in gs.Clubs do
            match fuzzyScore normalizedQuery club.Name with
            | Some score ->
                let boost = if clubId = gs.UserClubId then 120 else 0

                results.Add
                    { Id = $"club.{let (ClubId n) = clubId in n}"
                      Category = CommandCategory.Club
                      Title = club.Name
                      Subtitle = countryLabel club.Nationality
                      Badge = Some(es' "Club" "Club")
                      ShortcutHint = None
                      Action = CommandNavigate(Route.Club clubId)
                      Score = score + boost + (club.Reputation / 250) }
            | None -> ()

        // 2. Competitions
        for KeyValue(compId, comp) in gs.Competitions do
            match fuzzyScore normalizedQuery comp.Name with
            | Some score ->
                let subtitle =
                    comp.Country
                    |> Option.map countryLabel
                    |> Option.defaultValue (es' "Internacional" "International")

                results.Add
                    { Id = $"comp.{let (CompetitionId n) = compId in n}"
                      Category = CommandCategory.Competition
                      Title = comp.Name
                      Subtitle = subtitle
                      Badge = Some(es' "Liga" "Comp")
                      ShortcutHint = None
                      Action = CommandNavigate(Route.Competition compId)
                      Score = score + 60 }
            | None -> ()

        // 3. Players (prioritize user club & high-profile players)
        for KeyValue(playerId, player) in gs.Players do
            match fuzzyScore normalizedQuery player.Name with
            | Some score ->
                let clubText =
                    match Player.clubOf player with
                    | Some cid -> Formatters.clubName gs cid
                    | None -> es' "Agente libre" "Free agent"

                let userBoost = if Player.clubOf player = Some gs.UserClubId then 140 else 0

                let age = Player.age gs.CurrentDate player

                results.Add
                    { Id = $"player.{let (PlayerId n) = playerId in n}"
                      Category = CommandCategory.Player
                      Title = player.Name
                      Subtitle = $"{clubText} · {age}"
                      Badge = Some(string player.Position)
                      ShortcutHint = None
                      Action = CommandNavigate(Route.Player playerId)
                      Score = score + userBoost + (player.CurrentSkill / 4) }
            | None -> ()

        // 4. Staff
        for KeyValue(staffId, staff) in gs.Staff do
            match fuzzyScore normalizedQuery staff.Name with
            | Some score ->
                let clubText =
                    Staff.clubId staff
                    |> Option.map (Formatters.clubName gs)
                    |> Option.defaultValue (es' "Libre" "Free")

                results.Add
                    { Id = $"staff.{let (StaffId n) = staffId in n}"
                      Category = CommandCategory.Staff
                      Title = staff.Name
                      Subtitle = clubText
                      Badge = Some(es' "Staff" "Staff")
                      ShortcutHint = None
                      Action = CommandNavigate(Route.Staff staffId)
                      Score = score }
            | None -> ()

        // 5. Recent inbox messages (top 40)
        for msg in gs.Inbox |> List.truncate 40 do
            let struct (_, subject, _) = InboxText.text gs msg

            match fuzzyScore normalizedQuery subject with
            | Some score ->
                results.Add
                    { Id = $"inbox.{let (MessageId n) = msg.Id in n}"
                      Category = CommandCategory.Inbox
                      Title = subject
                      Subtitle = Formatters.dayDate msg.Date
                      Badge = if not msg.IsRead then Some(es' "Nuevo" "Unread") else None
                      ShortcutHint = None
                      Action = CommandNavigate(Route.Inbox(InboxRoute(Some msg.Id)))
                      Score = score + 30 }
            | None -> ()

        results |> Seq.sortByDescending _.Score |> Seq.truncate 10 |> Seq.toList

    /// Returns up to 14 ranked results for the current palette query and state.
    let search (state: State) : CommandItem list =
        let normalizedQuery = normalize state.CommandPalette.Query
        let actions = actionItems state
        let pages = pageItems state
        let allStatic = actions @ pages

        if normalizedQuery = "" then
            let byId = allStatic |> List.map (fun (_, item) -> item.Id, item) |> Map.ofList

            let recents =
                state.CommandPalette.RecentIds
                |> List.choose (fun id ->
                    byId
                    |> Map.tryFind id
                    |> Option.map (fun item ->
                        { item with
                            Category = CommandCategory.Recent }))
                |> List.truncate 4

            let recentIds = recents |> List.map _.Id |> Set.ofList

            let featuredActions =
                actions
                |> List.map snd
                |> List.filter (fun item -> not (recentIds.Contains item.Id))
                |> List.truncate 6

            let featuredPages =
                pages
                |> List.map snd
                |> List.filter (fun item -> not (recentIds.Contains item.Id))
                |> List.truncate 6

            (recents @ featuredActions @ featuredPages) |> List.truncate 14
        else
            let staticMatches =
                allStatic
                |> List.choose (fun (searchText, item) ->
                    fuzzyScore normalizedQuery searchText
                    |> Option.map (fun score -> { item with Score = score + 90 }))

            let entityMatches =
                match state.Mode with
                | InGame(gs, _) -> worldMatches normalizedQuery gs
                | _ -> []

            (staticMatches @ entityMatches)
            |> List.sortByDescending _.Score
            |> List.truncate 14
