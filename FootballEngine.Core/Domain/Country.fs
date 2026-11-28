namespace FootballEngine.Domain

type Confederation =
    | UEFA
    | CONMEBOL
    | CONCACAF
    | CAF
    | AFC
    | OFC

type Country =
    {
        Code: CountryCode
        Name: string
        Confederation: Confederation
        /// The emoji flag shown beside the name. Mods declare it, so a new country needs no code change; without one the
        /// screens show a neutral globe.
        Flag: string option
    }
