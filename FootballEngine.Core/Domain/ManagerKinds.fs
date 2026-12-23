namespace FootballEngine.Domain

open FootballEngine

/// What the user's manager gets better at by doing it. Each has one effect the game reads, listed in ManagerAbilities.
[<RequireQualifiedAccess>]
type ManagerAbility =
    | ReadingTheGame
    | YouthDevelopment
    | ManManagement
    | Recruitment
    | Negotiation

/// What the manager is known for. A trait is read from how the career was played and is lost when that stops.
[<RequireQualifiedAccess>]
type ManagerTrait =
    | TrustsYoungsters
    | KeepsHisWord
    | BreaksHisWord
    | GiantKiller
    | BigSpender
    | Firefighter
    | Loyal
    | Wanderer
    | OneIdea
    | Reinventor
    | Winner

/// Something in the world that answers to what the manager is known for. The value that goes with it in a TraitEffect is
/// a share added to the plain figure, or the points named here.
[<RequireQualifiedAccess>]
type TraitChannel =
    /// How much a board in trouble wants him.
    | CrisisOffers
    /// How much a club above his standing wants him.
    | GiantOffers
    /// How much a club of another country wants him.
    | OffersAbroad
    /// Points added to a player's wish to join, on the scale of a move's appeal.
    | SigningAppeal
    /// The same, for players young enough for his way with youngsters to matter.
    | YoungSigningAppeal
    /// The wage his own players ask to renew.
    | RenewalWage
    /// What a promise of his is worth to the player who hears it.
    | PromiseWorth
    /// The price other clubs ask him for a player.
    | SellerPrice
    /// How fast the supporters lose patience after a bad result.
    | FansImpatience
    /// How fast the board loses confidence after a bad result.
    | BoardImpatience
    /// The chance that a rival coach comes with a plan made against him.
    | RivalPlans
    /// How often the squad's grievances reach him.
    | Grievances
    /// How often the academy's matters reach him.
    | AcademyMatters

/// One thing a trait changes. Every trait helps somewhere and costs somewhere.
type TraitEffect =
    { Trait: ManagerTrait
      Channel: TraitChannel
      Value: float }

module TraitEffect =

    /// Whether more of a channel is good for the manager.
    let private moreIsBetter (channel: TraitChannel) : bool =
        match channel with
        | TraitChannel.CrisisOffers
        | TraitChannel.GiantOffers
        | TraitChannel.OffersAbroad
        | TraitChannel.SigningAppeal
        | TraitChannel.YoungSigningAppeal
        | TraitChannel.PromiseWorth
        | TraitChannel.AcademyMatters -> true
        | TraitChannel.RenewalWage
        | TraitChannel.SellerPrice
        | TraitChannel.FansImpatience
        | TraitChannel.BoardImpatience
        | TraitChannel.RivalPlans
        | TraitChannel.Grievances -> false

    let helps (effect: TraitEffect) : bool =
        moreIsBetter effect.Channel = (effect.Value > 0.0)

/// Something the career proposes to the user, taken from where he stands today.
[<RequireQualifiedAccess>]
type CareerGoalKind =
    /// Finish higher than the club ever has with him.
    | BestFinish of club: ClubId * rank: int
    | WinPromotion of club: ClubId
    | WinLeague of club: ClubId
    /// Titles in this many different countries.
    | TitleCountries of count: int
    /// A player of his academy plays for a national team.
    | AcademyInternational of player: PlayerId
    /// Beat the coach who holds the record over him.
    | BeatRival of coach: StaffId
    /// Debuts given to academy players over the whole career.
    | AcademyDebuts of count: int
    /// Beat, with this club, the giant it has never beaten under him.
    | BeatGiant of club: ClubId * giant: ClubId
