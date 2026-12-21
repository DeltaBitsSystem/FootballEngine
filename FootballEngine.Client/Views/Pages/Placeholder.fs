namespace FootballEngine.Views

open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.Routing
open FootballEngine.Views.Ui

module Placeholder =

    let private title (route: Route) =
        match route with
        | Route.Loading -> "Cargando"
        | Route.Setup -> "Nueva carrera"
        | Route.Home -> "Hoy"
        | Route.Inbox _ -> "Bandeja"
        | Route.Squad _ -> "Plantilla"
        | Route.Tactics _ -> "Táctica"
        | Route.Training _ -> "Entrenamiento"
        | Route.Scouting _ -> "Scouting"
        | Route.Transfers _ -> "Transferencias"
        | Route.Finances _ -> "Finanzas"
        | Route.Calendar -> "Calendario"
        | Route.Match _ -> "Partido"
        | Route.Board -> "Directiva"
        | Route.News -> "Noticias"
        | Route.Settings _ -> "Ajustes"
        | Route.ModEditor -> "Editor de mods"
        | Route.World -> "Mundo"
        | Route.Country _ -> "País"
        | Route.Competition _ -> "Competición"
        | Route.Player _ -> "Jugador"
        | Route.Club _ -> "Club"
        | Route.Staff _ -> "Staff"

    let view (route: Route) (dispatch: Msg -> unit) : Element =
        Ui.scrollPage
            [ PageHeader.create (title route) (Some "Base Fenix · pantalla pendiente de port") [] []
              Card.create
                  [ widthFill; padding 28f; gap 12f ]
                  [ Label.overline "En port" [ textColor _.Dim ]
                    label
                        (Palette.body 13f Palette.textSub)
                        "El shell, el estado de la carrera, el guardado y el visor 3D ya corren sobre Fenix. Esta pantalla todavía no tiene su vista migrada; las sesiones de páginas la completan con los mismos datos de AppState."
                        [ textWrap true; width 760f ]
                    hstack
                        [ gap 10f; paddingTop 8f ]
                        [ Button.primary "IR A HOY" [ onClick (fun () -> dispatch (Navigate Route.Home)) ]
                          Button.secondary
                              "ABRIR BANDEJA"
                              [ onClick (fun () -> dispatch (Navigate(Route.Inbox(InboxRoute None)))) ] ] ] ]
