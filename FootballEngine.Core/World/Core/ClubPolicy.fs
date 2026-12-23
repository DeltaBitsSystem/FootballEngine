namespace FootballEngine.World

open System
open FootballEngine
open FootballEngine.Domain

/// What a club's identity makes it do: how its board splits the season's money, what it asks for its players and
/// which coach it wants. Pure functions of the club and the rules, shared by the economy, the market and the coaching
/// carousel, so each identity rule has exactly one home.
module ClubPolicy =

    // Identity patience and board ambition are both on the 0..100 scale.
    let private percentScale = 100.0

    // The middle of the ambition scale: a board neither bold nor cautious.
    let private neutralAmbition = 50.0

    let profile (config: IdentityConfig) (model: ClubModel) : ClubModelProfile =
        match model with
        | YouthDeveloper -> config.YouthDeveloper
        | WinNow -> config.WinNow
        | SmartValue -> config.SmartValue
        | LocalCore -> config.LocalCore
        | Balanced -> config.Balanced

    let profileOf (config: IdentityConfig) (club: Club) : ClubModelProfile = profile config club.Identity.Model

    /// The identity of a club nobody has read yet: Balanced, with the philosophy of its mod entry.
    let neutral (config: IdentityConfig) (philosophy: Philosophy option) : ClubIdentity =
        { Model = Balanced
          Philosophy = philosophy
          Patience = config.Balanced.Patience }

    /// A stateless uniform draw in [0, 1) for one key and one salt (SplitMix64). It reads no generation stream, so adding
    /// a draw leaves every other generated value of a seeded world unchanged.
    let private uniform (key: uint64) (salt: uint64) : float =
        let mutable z =
            key * 0x9E3779B97F4A7C15UL + salt * 0xBF58476D1CE4E5B9UL + 0x94D049BB133111EBUL

        z <- (z ^^^ (z >>> 30)) * 0xBF58476D1CE4E5B9UL
        z <- (z ^^^ (z >>> 27)) * 0x94D049BB133111EBUL
        z <- z ^^^ (z >>> 31)
        float (z >>> 11) / 9007199254740992.0

    // Salt of the draw that decides whether a club of a developing culture makes its academy its model.
    let private youthCultureSalt = 0x1D3A7UL

    /// The model a club's facts point to, read in order of how strongly each fact binds: a big club with money chases
    /// trophies; a strong academy, or a developing culture, builds on youth; a small club lives on its own country; a
    /// club poorer than its name buys cheap and sells high; the rest are Balanced.
    let modelFor (config: IdentityConfig) (cultureTechnique: int) (wealthEdge: float) (club: Club) : ClubModel =
        if
            club.Reputation >= config.WinNowReputation
            && wealthEdge >= -config.WinNowMaxWealthDeficit
        then
            WinNow
        elif club.AcademyQuality >= config.YouthAcademyQuality then
            YouthDeveloper
        elif
            cultureTechnique >= config.YouthCultureTechnique
            && club.Reputation < config.WinNowReputation
            && uniform (uint64 (int club.Id)) youthCultureSalt < config.YouthCultureShare
        then
            YouthDeveloper
        elif club.Reputation < config.LocalCoreReputation then
            LocalCore
        elif wealthEdge <= -config.SmartValueWealthGap then
            SmartValue
        else
            Balanced

    /// Each professional club's wealth edge: its cash rank minus its reputation rank among the clubs of its country,
    /// both as shares of that country (0 the poorest or least known, 1 the richest or best known). Positive means
    /// richer than its name; a country of one club has an edge of 0.
    let wealthEdges (clubs: Club seq) : Map<ClubId, float> =
        clubs
        |> Seq.filter (fun c -> c.Kind = ClubKind.Professional)
        |> Seq.groupBy _.Nationality
        |> Seq.collect (fun (_, members) ->
            let members = Array.ofSeq members

            if members.Length < 2 then
                members |> Seq.map (fun c -> c.Id, 0.0)
            else
                let top = float (members.Length - 1)

                let rankBy (key: Club -> decimal) =
                    members
                    |> Array.sortBy (fun c -> key c, c.Id)
                    |> Array.mapi (fun i c -> c.Id, float i / top)
                    |> Map.ofArray

                let cash = rankBy (fun c -> Money.toDecimal c.Finance.Cash)
                let fame = rankBy (fun c -> decimal c.Reputation)
                members |> Seq.map (fun c -> c.Id, cash[c.Id] - fame[c.Id]))
        |> Map.ofSeq

    let private techniqueOf (countries: Map<CountryCode, CountryData>) (club: Club) : int =
        countries
        |> Map.tryFind club.Nationality
        |> Option.map _.Culture.Technique
        |> Option.defaultValue 0

    /// The identity of `club` read again from what it is now, against the other clubs of its country in `clubs`. Its
    /// playing philosophy stays: new owners change how a club spends, not the football its people grew up with.
    let reread
        (config: IdentityConfig)
        (countries: Map<CountryCode, CountryData>)
        (clubs: Map<ClubId, Club>)
        (club: Club)
        : ClubIdentity =
        let peers =
            clubs.Values
            |> Seq.filter (fun c -> c.Nationality = club.Nationality && c.Id <> club.Id)
            |> Seq.append [ club ]

        let edge = wealthEdges peers |> Map.tryFind club.Id |> Option.defaultValue 0.0
        let model = modelFor config (techniqueOf countries club) edge club

        { club.Identity with
            Model = model
            Patience = (profile config model).Patience }

    /// Reads the identity of every professional club from what it is now: reputation, cash against its peers, academy
    /// and country. National teams keep theirs. Run when a world is generated, after the academies are hidden.
    let assignAll
        (config: IdentityConfig)
        (countries: Map<CountryCode, CountryData>)
        (clubs: Map<ClubId, Club>)
        : Map<ClubId, Club> =
        let edges = wealthEdges clubs.Values

        clubs
        |> Map.map (fun clubId club ->
            match club.Kind with
            | ClubKind.NationalTeam _ -> club
            | ClubKind.Professional ->
                let technique = techniqueOf countries club

                let edge = edges |> Map.tryFind clubId |> Option.defaultValue 0.0
                let model = modelFor config technique edge club

                { club with
                    Identity =
                        { club.Identity with
                            Model = model
                            Patience = (profile config model).Patience } })

    /// The season budget the club's model makes of the economy's plan: transfers and wages scaled by its shares, and
    /// its infrastructure share of the season's expected revenue. A club in crisis cannot spend above the plan.
    let shapeBudget
        (config: IdentityConfig)
        (club: Club)
        (inCrisis: bool)
        (expectedRevenue: Money)
        (planned: SeasonBudget)
        : SeasonBudget =
        let p = profileOf config club

        let share (value: float) =
            decimal (if inCrisis then min 1.0 value else value)

        { Transfers = planned.Transfers * share p.TransferShare
          Wages = planned.Wages * share p.WageShare
          Infrastructure =
            if inCrisis then
                Money.zero
            else
                max Money.zero expectedRevenue * decimal p.InfrastructureShare }

    /// The price `seller` asks for `player`, ranked `rank` in its squad (0 the best): the market's ask shaped by the
    /// club's model. A starter of a model that protects starters costs at least StarterReleaseMultiple times his value,
    /// and a player of the club's own country costs HomegrownMultiple more. A listed player or a club in crisis protects
    /// no one: the market's discounted ask stands.
    let askingPrice
        (market: MarketConfig)
        (config: IdentityConfig)
        (seller: Club)
        (rank: int)
        (player: Player)
        : Money =
        let p = profileOf config seller
        let inCrisis = Finance.inCrisis seller.Finance
        let marketAsk = TransferNegotiation.askingPrice market inCrisis rank player

        if inCrisis || player.Mood.TransferListed then
            marketAsk
        else
            let shaped = marketAsk * decimal p.SellMargin

            let homegrown =
                if player.Nationality = seller.Nationality then
                    shaped * decimal p.HomegrownMultiple
                else
                    shaped

            if rank < market.ImportantSellRank && p.StarterReleaseMultiple > 0.0 then
                max homegrown (Player.playerValue player.CurrentSkill * decimal p.StarterReleaseMultiple)
            else
                homegrown

    // Salt of the haggling draw, so it repeats no other draw made for the same player.
    let private haggleSalt = 0x4A661EUL

    /// Bargaining luck in the price of one player in one season: the same for everybody who asks, so a refused bid does
    /// not become a better price by asking again.
    let private haggle (market: MarketConfig) (executionSeed: uint64) (season: int) (player: PlayerId) : float =
        let draw =
            uniform (executionSeed ^^^ (uint64 (int player) <<< 20) ^^^ uint64 season) haggleSalt

        1.0 + market.HaggleSpread * (2.0 * draw - 1.0)

    /// How dear players are this season: the transfer money the boards approved against the wage money they approved. A
    /// season in which every club has money to spend is one in which every seller knows it.
    let heat (market: MarketConfig) (clubs: Map<ClubId, Club>) : float =
        let transfers, wages =
            clubs
            |> Map.fold
                (fun (transfers, wages) _ club ->
                    match club.Kind with
                    | ClubKind.Professional ->
                        transfers + Money.toFloat club.Finance.BoardPolicy.TransferApprovalLimit,
                        wages + Money.toFloat club.Finance.BoardPolicy.WageApprovalLimit
                    | ClubKind.NationalTeam _ -> transfers, wages)
                (0.0, 0.0)

        if wages <= 0.0 then
            1.0
        else
            Math.Clamp(
                (transfers / wages / market.HeatNormalShare) ** market.HeatElasticity,
                market.HeatMin,
                market.HeatMax
            )

    /// What `seller` wants for `player` before it knows who is asking: its own asking price, in the season's market, with
    /// the bargaining luck of the player. A seller that cannot meet its wages gives some of it up.
    let marketPrice
        (market: MarketConfig)
        (config: IdentityConfig)
        (heat: float)
        (gs: GameState)
        (seller: Club)
        (rank: int)
        (player: Player)
        : Money =
        let strained =
            if seller.Finance.WageCommitment > seller.Finance.WageBudget then
                market.StrainedPriceDiscount
            else
                1.0

        askingPrice market config seller rank player
        * decimal (heat * strained * haggle market gs.ExecutionSeed gs.Season player.Id)

    /// What the same seller asks `buyer`: a club to whom the fee is small change pays up to RichBuyerPremium more. The
    /// price is a whole number of cents, since the ledger posts it.
    let priceFor (market: MarketConfig) (buyer: Club) (price: Money) : Money =
        let known =
            Money.toFloat (TransferNegotiation.purseOf buyer) * market.RichBuyerFeeShare

        let ease =
            if known <= 0.0 then
                0.0
            else
                Math.Clamp(1.0 - Money.toFloat price / known, 0.0, 1.0)

        Money.ofDecimal (Decimal.Round(Money.toDecimal price * decimal (1.0 + market.RichBuyerPremium * ease), 2))

    /// The most `club` pays over the going price for a player who improves its team: its model's UpgradePremium, more
    /// with an ambitious board and less with a cautious one.
    let upgradePremium (config: IdentityConfig) (club: Club) : float =
        (profileOf config club).UpgradePremium * float club.Board.Ambition
        / neutralAmbition

    /// The seller's board gives the coach back its model's share of a fee, unless the money is needed to clear a debt.
    let reinvestSale (config: IdentityConfig) (sellerId: ClubId) (fee: Money) (gs: GameState) : GameState =
        { gs with
            Clubs =
                gs.Clubs
                |> Map.change
                    sellerId
                    (Option.map (fun seller ->
                        let share = fee * decimal (profileOf config seller).SaleReinvestShare

                        let released =
                            Money.ofDecimal (
                                Decimal.Round(Money.toDecimal (min share (max Money.zero seller.Finance.Cash)), 2)
                            )

                        { seller with
                            Finance =
                                { seller.Finance with
                                    TransferBudget = seller.Finance.TransferBudget + released } })) }

    /// The share of his next sale a player sold by `seller` at `age` leaves to it; 0 when its model writes none or he
    /// is past the age at which a sell-on is a bet on growth.
    let sellOnShare (config: IdentityConfig) (seller: Club) (age: int) : float =
        if age <= config.SellOnMaxAge then
            (profileOf config seller).SellOnShare
        else
            0.0

    /// How much `club` wants `coach` as its head coach: his ability and reputation, whether he plays the club's
    /// football (worth more to a patient club, which gives him time to build it), and how well his ambition matches
    /// the board's. Higher is better; the scale only orders candidates.
    let coachFit (config: IdentityConfig) (people: PeopleConfig) (club: Club) (coach: Staff) : float =
        let ability =
            float (Staff.effectiveAbility { coach with Role = HeadCoach })
            / config.CoachAbilityScale

        let reputation = float coach.Reputation / config.CoachReputationScale

        let philosophy =
            if club.Identity.Philosophy = Some coach.Mind.Philosophy then
                float club.Identity.Patience / percentScale
            else
                0.0

        let coachAmbition =
            Math.Clamp(float coach.Mind.Pride / people.CoachAmbitionScale, 0.0, 1.0)

        let ambitionMatch =
            1.0 - abs (coachAmbition - float club.Board.Ambition / percentScale)

        config.CoachAbilityWeight * ability
        + config.CoachReputationWeight * reputation
        + config.CoachPhilosophyWeight * philosophy
        + config.CoachAmbitionWeight * ambitionMatch

    /// How an AI coach of `club` rates `player` for a place in the team: his skill, and for a young player a share of
    /// the potential he has yet to reach, the share the club's patience allows. No place is reserved for youth; a
    /// patient club gives a promising player the benefit of the doubt over a slightly better one.
    let selectionScore (config: IdentityConfig) (date: DateTime) (club: Club) (player: Player) : float =
        let untapped = max 0 (player.PotentialSkill - player.CurrentSkill)

        let credit =
            if Player.age date player <= config.YoungPlayerMaxAge then
                config.YouthPotentialWeight
                * (float club.Identity.Patience / percentScale)
                * float untapped
            else
                0.0

        float player.CurrentSkill + credit

    /// The share of the promotion bar `club` asks of a prospect: a patient club asks less.
    let promotionBarShare (config: IdentityConfig) (club: Club) : float =
        1.0
        - config.YouthPromotionLeniency * (float club.Identity.Patience / percentScale)
