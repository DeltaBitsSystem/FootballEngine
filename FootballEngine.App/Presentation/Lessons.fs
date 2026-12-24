namespace FootballEngine

open FootballEngine.Domain
open FootballEngine.Routing
open FootballEngine.Settings
open FootballEngine.World

/// One idea of the game, said where it matters and only until the manager has read it.
type Lesson =
    {
        /// Stored in the preferences, so it never changes once released.
        Id: string
        Title: string
        Text: string
    }

/// Learning by playing: there is no tutorial, only a few lines the first time a page asks for a decision.
module Lessons =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private lesson id title text = { Id = id; Title = title; Text = text }

    let private tired (gs: GameState) =
        GameState.getUserSquad gs
        |> List.exists (fun player -> player.Fitness.Condition < WorldEngineConfig.defaults.RestBelowCondition)

    /// What the page has to teach today. A lesson about tired legs waits until somebody is tired.
    let private taughtBy (gs: GameState) (route: Route) : Lesson option =
        match route with
        | Route.Home ->
            lesson
                "home"
                (es' "Tu día empieza acá" "Your day starts here")
                (es'
                    "Abajo está lo que te necesita, con lo que pasa si no hacés nada. El botón amarillo avanza los días y frena solo cuando hay algo para vos."
                    "Below is what needs you, with what happens if you do nothing. The yellow button lets the days pass and stops by itself when there is something for you.")
            |> Some
        | Route.Tactics _ ->
            lesson
                "tactics"
                (es' "El dibujo se aprende jugando" "A shape is learnt by playing it")
                (es'
                    "La familiaridad sube con cada partido en ese esquema. Cambiarlo sorprende al rival, pero al principio tu equipo se coordina peor."
                    "Familiarity rises with every match in that shape. Changing it surprises the rival, but at first your team coordinates worse.")
            |> Some
        | Route.Training _ when tired gs ->
            lesson
                "tired"
                (es' "Tenés jugadores cansados" "Some of your players are tired")
                (es'
                    "Un cansado corre menos, decide peor y se lesiona más. Ponelo a descansar acá, o dejalo afuera del próximo once."
                    "A tired player runs less, decides worse and gets hurt more. Rest him here, or leave him out of the next eleven.")
            |> Some
        | Route.Transfers _ ->
            lesson
                "transfers"
                (es' "Hay que convencer a dos" "There are two to convince")
                (es'
                    "Al club, con el precio. Al jugador, con el sueldo, los minutos, el nivel de tu club y tu nombre. Si dicen que no, te dicen por qué, y cada no les gasta la paciencia."
                    "The club, with the fee. The player, with the wage, the minutes, the standing of your club and your name. If they say no they tell you the reason, and every no costs patience.")
            |> Some
        | Route.Scouting _ ->
            lesson
                "scouting"
                (es' "Lo que ves de otros es una estimación" "What you see of others is an estimate")
                (es'
                    "Por eso el nivel es un rango. Un ojeador lo achica: cuanto mejor ojo y más días, más fino el informe."
                    "That is the reason for the ranges. A scout narrows them: the better his eye and the longer he looks, the finer the report.")
            |> Some
        | Route.Academy ->
            lesson
                "academy"
                (es' "Los pibes salen parecidos a tu escuela" "Boys come out like your school")
                (es'
                    "Elegí qué fútbol enseña y a quiénes busca. Llega una camada por año y cambiar de escuela lleva varias, así que es una apuesta larga."
                    "Choose the football it teaches and whom it looks for. One intake arrives a year and a change of school takes several, so it is a long bet.")
            |> Some
        | Route.Board ->
            lesson
                "board"
                (es' "Te miden contra el objetivo" "You are judged against the objective")
                (es'
                    "La confianza sube y baja con los resultados. Si cae demasiado llega un ultimátum, y si no lo cumplís perdés el puesto."
                    "Confidence rises and falls with results. If it falls too far an ultimatum comes, and failing it costs you the job.")
            |> Some
        | Route.Match(_, MatchPhase.Prematch) ->
            lesson
                "prematch"
                (es' "El otro técnico también te estudió" "The other coach studied you too")
                (es'
                    "Mirá cómo te va a jugar antes de confirmar el once. Durante el partido podés pausar y cambiar lo que no funcione."
                    "Look at how he will play you before confirming your eleven. During the match you can pause and change what is not working.")
            |> Some
        | Route.Match(_, MatchPhase.Postmatch) ->
            lesson
                "postmatch"
                (es' "Un resultado tiene causas" "A result has causes")
                (es'
                    "Acá está lo que lo decidió, sacado de lo que pasó en la cancha. Tocá una causa para ver la jugada."
                    "Here is what decided it, taken from what happened on the pitch. Click a cause to watch the play.")
            |> Some
        | _ -> None

    /// The lesson to show on this page, or none once it was read or lessons are off.
    let forPage (settings: LessonSettings) (gs: GameState) (route: Route) : Lesson option =
        if settings.Enabled then
            taughtBy gs route
            |> Option.filter (fun lesson -> not (List.contains lesson.Id settings.Read))
        else
            None

    let read (lesson: Lesson) (settings: GlobalSettings) : GlobalSettings =
        { settings with
            Lessons =
                { settings.Lessons with
                    Read = lesson.Id :: settings.Lessons.Read |> List.distinct } }

    /// Turning them back on starts them again: somebody who asks for lessons wants to see them.
    let turn (on: bool) (settings: GlobalSettings) : GlobalSettings =
        { settings with
            Lessons = { Enabled = on; Read = [] } }
