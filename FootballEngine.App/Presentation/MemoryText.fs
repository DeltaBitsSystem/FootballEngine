namespace FootballEngine

open System
open FootballEngine.Domain

/// What players remember of the user's manager, in words. The profile speaks to him; the press speaks about him.
module MemoryText =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    /// Each act said to the manager and of him in Spanish, and once in English, where the verb is the same for both.
    let private phrases (kind: ManagerMemoryKind) : struct (string * string * string) =
        match kind with
        | ManagerMemoryKind.PromiseKept ->
            struct ("le cumpliste lo que le prometiste", "le cumplió lo que le prometió", "kept a promise to him")
        | ManagerMemoryKind.PromiseBroken ->
            struct ("le prometiste algo y no cumpliste", "le prometió algo y no cumplió", "broke a promise to him")
        | ManagerMemoryKind.GaveDebut -> struct ("lo hiciste debutar", "lo hizo debutar", "gave him his debut")
        | ManagerMemoryKind.RenewedInDoubt ->
            struct ("le renovaste cuando no sabía si seguía",
                    "le renovó cuando no sabía si seguía",
                    "renewed his contract when it was in doubt")
        | ManagerMemoryKind.SoldAgainstWill ->
            struct ("lo vendiste cuando quería quedarse",
                    "lo vendió cuando quería quedarse",
                    "sold him when he wanted to stay")
        | ManagerMemoryKind.LetGoForFree ->
            struct ("dejaste que se fuera libre", "dejó que se fuera libre", "let him leave for free")
        | ManagerMemoryKind.ReleasedYoung ->
            struct ("lo dejaste libre cuando era juvenil",
                    "lo dejó libre cuando era juvenil",
                    "released him as a youngster")
        | ManagerMemoryKind.RefusedLeave ->
            struct ("le negaste unos días con su familia",
                    "le negó unos días con su familia",
                    "refused him a week with his family")
        | ManagerMemoryKind.GrantedLeave ->
            struct ("le diste unos días con su familia",
                    "le dio unos días con su familia",
                    "gave him a week with his family")
        | ManagerMemoryKind.TrophyTogether ->
            struct ("ganaste un título con él", "ganó un título con él", "won a trophy with him")
        | ManagerMemoryKind.PromotionTogether ->
            struct ("lograste un ascenso con él", "logró un ascenso con él", "won promotion with him")
        | ManagerMemoryKind.LeftOut ->
            struct ("lo dejaste mucho tiempo afuera del equipo",
                    "lo dejó mucho tiempo afuera del equipo",
                    "left him out of the side for a long spell")
        | ManagerMemoryKind.BlockedMove ->
            struct ("no lo dejaste irse a un club más grande",
                    "no lo dejó irse a un club más grande",
                    "stopped his move to a bigger club")
        | ManagerMemoryKind.AllowedMove ->
            struct ("lo dejaste buscar otro club", "lo dejó buscar otro club", "let him look for another club")
        | ManagerMemoryKind.GoodFarewell ->
            struct ("le diste la despedida que quería",
                    "le dio la despedida que quería",
                    "gave him the farewell he wanted")
        | ManagerMemoryKind.DeniedFarewell ->
            struct ("le negaste una despedida", "le negó una despedida", "denied him a farewell")
        | ManagerMemoryKind.StoodByHim ->
            struct ("lo bancaste cuando lo necesitaba",
                    "lo bancó cuando lo necesitaba",
                    "stood by him when he needed it")
        | ManagerMemoryKind.TurnedOnHim -> struct ("le diste la espalda", "le dio la espalda", "gave up on him")
        | ManagerMemoryKind.HelpedSettle ->
            struct ("lo ayudaste a adaptarse", "lo ayudó a adaptarse", "helped him settle")
        | ManagerMemoryKind.SecondChance ->
            struct ("le diste otra oportunidad", "le dio otra oportunidad", "gave him a second chance")
        | ManagerMemoryKind.FirstCallUp ->
            struct ("lo convocaste por primera vez a la selección",
                    "lo convocó por primera vez a la selección",
                    "gave him his first call-up")
        | ManagerMemoryKind.MissedTournament ->
            struct ("lo dejaste afuera de un torneo con la selección",
                    "lo dejó afuera de un torneo con la selección",
                    "left him out of a tournament squad")

    /// "Le prometiste algo y no cumpliste." / "You broke a promise to him."
    let said (kind: ManagerMemoryKind) : string =
        let struct (es, _, en) = phrases kind

        es' ($"{Char.ToUpperInvariant es[0]}{es.Substring 1}.") $"You {en}."

    /// The act as the press tells it, after the manager's name: "le prometió algo y no cumplió".
    let told (kind: ManagerMemoryKind) : struct (string * string) =
        let struct (_, es, en) = phrases kind
        struct (es, en)

    /// "junio de 2031" / "June 2031".
    let monthOf (date: DateTime) : string =
        date.ToString(es' "MMMM 'de' yyyy" "MMMM yyyy", Localization.culture ())

    /// Where trust stands, in words. The number is the game's own; what the manager can tell is how he is treated.
    let feeling (config: ManagerMemoryConfig) (trust: int) : string =
        if trust >= config.StrongTrust * 2 then
            es' "Iría con vos a cualquier lado." "He would follow you anywhere."
        elif trust >= config.StrongTrust then
            es' "Confía en vos." "He trusts you."
        elif trust > 0 then
            es' "Tiene un buen recuerdo tuyo." "He thinks well of you."
        elif trust = 0 then
            es' "Ni a favor ni en contra." "He has no strong view of you."
        elif trust > -config.StrongTrust then
            es' "Algo le quedó en la cabeza." "Something still bothers him."
        elif trust >= config.RefuseRenewBelow then
            es' "No confía en vos." "He does not trust you."
        else
            es' "No quiere volver a trabajar con vos." "He does not want to work with you again."
