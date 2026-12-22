namespace FootballEngine

open FootballEngine.Domain

/// The words of the club's books. Core records what money moved for as types; the client names it in the career's
/// language.
module LedgerText =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let facility (value: Facility) =
        match value with
        | Facility.Academy -> es' "cantera" "academy"
        | Facility.Training -> es' "centro de entrenamiento" "training ground"
        | Facility.Scouting -> es' "red de scouting" "scouting network"

    let item (value: LedgerItem) =
        match value with
        | LedgerItem.PlayerWages -> es' "Sueldos de jugadores" "Player wages"
        | LedgerItem.StaffWages -> es' "Sueldos del staff" "Staff wages"
        | LedgerItem.Facilities -> es' "Mantenimiento de instalaciones" "Facilities upkeep"
        | LedgerItem.Scouting -> es' "Encargo de scouting" "Scouting assignment"
        | LedgerItem.TransferFee -> es' "Traspaso" "Transfer fee"
        | LedgerItem.SellOn -> es' "Porcentaje de reventa" "Sell-on clause"
        | LedgerItem.Matchday -> es' "Recaudación" "Gate receipts"
        | LedgerItem.Broadcast -> es' "Derechos de TV" "Broadcast"
        | LedgerItem.Sponsorship -> es' "Patrocinio" "Sponsorship"
        | LedgerItem.CompetitionPrize -> es' "Premio de competición" "Competition prize"
        | LedgerItem.OwnerCapital -> es' "Capital de los dueños" "Owner capital"
        | LedgerItem.Dividend -> es' "Dividendo a los dueños" "Owner dividend"
        | LedgerItem.Infrastructure -> es' "Infraestructura" "Infrastructure"

    let cause (value: LedgerCause) =
        match value with
        | LedgerCause.Accrued what -> es' $"{item what}: devengado" $"{item what}: accrued"
        | LedgerCause.Paid what -> es' $"{item what}: pagado" $"{item what}: paid"
        | LedgerCause.Received what -> es' $"{item what}: cobrado" $"{item what}: received"
        | LedgerCause.Construction(what, level) ->
            es' $"Obra: {facility what}, nivel {level}" $"Construction: {facility what}, level {level}"
        | LedgerCause.StadiumWorks what -> es' $"Obra: {StadiumText.work what}" $"Construction: {StadiumText.work what}"

    let party (gs: GameState) (value: LedgerParty) =
        match value with
        | LedgerParty.Club id -> gs.Clubs |> Map.tryFind id |> Option.map _.Name |> Option.defaultValue "—"
        | LedgerParty.Squad -> es' "Plantel" "Squad"
        | LedgerParty.Staff -> es' "Staff" "Staff"
        | LedgerParty.Grounds -> es' "Instalaciones" "Grounds"
        | LedgerParty.ScoutingDepartment -> es' "Departamento de scouting" "Scouting department"
        | LedgerParty.Contractors -> es' "Contratistas" "Contractors"
        | LedgerParty.Owners -> es' "Dueños" "Owners"
