namespace FootballEngine

open FootballEngine.Domain
open FootballEngine.World.Supervisors

/// How far a boy can go, as the staff see it.
[<RequireQualifiedAccess>]
type Expectation =
    | Star
    | Starter
    | Squad
    | Unlikely

/// The words for the academy: what it teaches, what the staff expect of a boy and what stands in his way.
module AcademyText =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let line (value: AcademyLine) =
        match value with
        | AcademyLine.Everywhere -> es' "Todos los puestos" "Every position"
        | AcademyLine.Defence -> es' "Defensores" "Defenders"
        | AcademyLine.Midfield -> es' "Volantes" "Midfielders"
        | AcademyLine.Attack -> es' "Delanteros" "Attackers"

    let idea (value: Philosophy option) =
        match value with
        | Some philosophy -> Localization.resolve (TacticsText.philosophy philosophy) []
        | None -> es' "Sin escuela" "No school"

    /// What a boy of this school does better than another, and that he pays for it.
    let teaches (value: Philosophy option) =
        match value with
        | None ->
            es' "Salen chicos completos, sin una marca propia." "Boys come out balanced, with no mark of their own."
        | Some Philosophy.Possession ->
            es'
                "Pase, control, visión y serenidad por encima del resto."
                "Passing, control, vision and composure above the rest."
        | Some Philosophy.Pressing ->
            es'
                "Resistencia, aceleración, quite y concentración por encima del resto."
                "Stamina, acceleration, tackling and concentration above the rest."
        | Some Philosophy.Counter ->
            es'
                "Velocidad, aceleración, gambeta y definición por encima del resto."
                "Pace, acceleration, dribbling and finishing above the rest."
        | Some Philosophy.Direct ->
            es'
                "Fuerza, salto, cabezazo y centros por encima del resto."
                "Strength, jumping, heading and crossing above the rest."
        | Some Philosophy.Fortress ->
            es'
                "Marca, quite, ubicación y fuerza por encima del resto."
                "Marking, tackling, positioning and strength above the rest."
        | Some Philosophy.Fluid ->
            es'
                "Gambeta, pase, agilidad y tiro de lejos por encima del resto."
                "Dribbling, passing, agility and long shots above the rest."

    let turning (share: float) =
        let tenths = int (System.Math.Round(share * 10.0))

        if tenths >= 10 then
            es' "La próxima camada sale entera de esta escuela." "The next intake belongs entirely to this school."
        elif tenths <= 0 then
            es'
                "La próxima camada todavía es de la escuela anterior."
                "The next intake still belongs to the old school."
        else
            es'
                $"En la próxima camada, unos {tenths} de cada 10 chicos ya son de esta escuela."
                $"About {tenths} in 10 boys of the next intake already belong to this school."

    /// How far the staff think he can go next to the players the club has, as sure as they are and no surer.
    let expectation (clubLevel: int) (sight: PlayerSight) : Expectation * string =
        let low, high = sight.Potential |> Option.defaultValue sight.Skill
        let middle = (low + high) / 2

        if low >= clubLevel + 15 then
            Expectation.Star, es' "Puede ser figura" "Could be a star"
        elif middle >= clubLevel then
            Expectation.Starter, es' "Puede ser titular" "Could be a starter"
        elif high >= clubLevel then
            Expectation.Squad, es' "Puede llegar al plantel" "Could make the squad"
        else
            Expectation.Unlikely, es' "Difícil que llegue" "Unlikely to make it"

    /// The relative who played before him, when the club knows the family.
    let family (gs: GameState) (player: Player) =
        let nameOf id =
            GameState.playerName gs id |> Option.defaultValue ""

        match player.Kin with
        | Some(Kinship.SonOf father) -> Some(es' $"Hijo de {nameOf father}" $"Son of {nameOf father}")
        | Some(Kinship.BrotherOf brother) -> Some(es' $"Hermano de {nameOf brother}" $"Brother of {nameOf brother}")
        | None -> None

    let loanRefusal (value: LoanRefusal) =
        match value with
        | LoanRefusal.NotUnderContract -> es' "Primero necesita contrato." "He needs a contract first."
        | LoanRefusal.AlreadyOnLoan -> es' "Ya está a préstamo." "He is already on loan."
        | LoanRefusal.WindowShut -> es' "El mercado está cerrado." "The transfer window is shut."
        | LoanRefusal.SquadTooThin -> es' "Sin él, el plantel queda corto." "Without him the squad is too thin."
        | LoanRefusal.NobodyWouldPlayHim ->
            es' "Ningún club le da más minutos que vos." "No club would play him more than you do."

    let refusal (error: ManagerError) =
        match error with
        | LoanRefused reason -> loanRefusal reason
        | PromotionRefused WageCapacityExceeded ->
            es' "No entra en el presupuesto de sueldos." "The wage budget has no room for him."
        | CallUpListFull ->
            es'
                "La lista ya tiene 23 nombres tuyos. Sacá a uno primero."
                "Your list already has 23 names. Take one off first."
        | SquadAlreadyGathered ->
            es'
                "El plantel ya está concentrado. La lista se abre cuando termine la fecha."
                "The squad is already together. The list opens again when the window ends."
        | _ -> es' "Ya no es posible." "It is no longer possible."
