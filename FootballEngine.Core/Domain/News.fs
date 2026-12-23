namespace FootballEngine.Domain

open FootballEngine

open System

[<RequireQualifiedAccess>]
type NewsScope =
    | UserClub
    | UserLeague
    | World

/// Declaration order is the ranking: comparison must order Minor below Headline.
[<RequireQualifiedAccess>]
type NewsImportance =
    | Minor
    | Notable
    | Major
    | Headline

[<RequireQualifiedAccess>]
type StreakKind =
    | Wins
    | Unbeaten
    | Winless
    | Losses

[<RequireQualifiedAccess>]
type FansMoodBand =
    | Furious
    | Restless
    | Content
    | Euphoric

[<RequireQualifiedAccess>]
type UnrestReason =
    | LackOfMinutes
    | ContractStalled
    | BiggerClubInterest

[<RequireQualifiedAccess>]
type MilestoneKind =
    | Debut
    | Appearances
    | Goals

[<RequireQualifiedAccess>]
type AwardKind =
    | TopScorer
    | PlayerOfSeason
    | YoungPlayer
    | ManagerOfSeason

/// A transfer window; the calendar names windows by these, and the market dates them.
[<RequireQualifiedAccess>]
type WindowKind =
    | Summer
    | Winter

[<RequireQualifiedAccess>]
type MatchOutcomeTag =
    | Won
    | Drawn
    | Lost

/// What brings a player who remembers the user's manager back into his path.
[<RequireQualifiedAccess>]
type MemoryOccasion =
    /// He plays for the next opponent.
    | Faces of opponent: ClubId
    | Bids
    | Signs

/// Whose family he comes from, when it is a football family. The relative may have left the player map: his name is then
/// in FormerPlayers.
[<RequireQualifiedAccess>]
type Kinship =
    | SonOf of PlayerId
    | BrotherOf of PlayerId

/// Structured facts only; the client owns every word shown to the player.
[<RequireQualifiedAccess>]
type NewsKind =
    | BigWin of winner: ClubId * loser: ClubId * goalsFor: int * goalsAgainst: int
    | Upset of underdog: ClubId * favourite: ClubId * goalsUnderdog: int * goalsFavourite: int
    | Streak of club: ClubId * kind: StreakKind * length: int
    | NewLeader of club: ClubId * competition: CompetitionId
    | Clasico of home: ClubId * away: ClubId
    | HatTrick of player: PlayerId * club: ClubId * goals: int
    | ScoringRun of player: PlayerId * matches: int
    | BoardUnrest of club: ClubId * confidence: int
    | FinancialCrisis of club: ClubId
    | ManagerSacked of club: ClubId * manager: StaffId * matchesInCharge: int
    | ManagerAppointed of club: ClubId * manager: StaffId
    | FansMood of club: ClubId * mood: FansMoodBand
    | TransferRequest of player: PlayerId * club: ClubId * reason: UnrestReason
    | ContractRunningOut of player: PlayerId * club: ClubId * monthsLeft: int
    | Milestone of player: PlayerId * kind: MilestoneKind * value: int
    | Breakout of player: PlayerId * club: ClubId
    | Retirement of player: PlayerId * age: int
    | Rumour of player: PlayerId * from: ClubId * interested: ClubId
    | TransferDone of player: PlayerId * from: ClubId option * toClub: ClubId * fee: Money
    /// A buyer paid the player's release clause, so his club could not refuse.
    | ReleaseClausePaid of player: PlayerId * from: ClubId * toClub: ClubId * fee: Money
    /// A player whose contract ran out joined the club he agreed a free move with in the spring.
    | PreContractMove of player: PlayerId * from: ClubId * toClub: ClubId
    | Award of kind: AwardKind * player: PlayerId option * staff: StaffId option * competition: CompetitionId
    | Promotion of club: ClubId * competition: CompetitionId
    | Relegation of club: ClubId * competition: CompetitionId
    | Champion of club: ClubId * competition: CompetitionId
    /// A club whose reputation rose by a title-sized amount in one roll; `delta` is the change in reputation points.
    | ClubRising of club: ClubId * delta: int
    /// A giant whose reputation fell by a title-sized amount in one roll (a bad season against the expectation it carries).
    | FallingGiant of club: ClubId * delta: int
    /// The board is alerted: the club's debt passed the first line of financial control.
    | FinanceAlert of club: ClubId
    /// The club's wage bill is frozen: no raise, renewal or signing may add to it.
    | WageCapImposed of club: ClubId
    /// The club may register no new players until its debt comes down.
    | RegistrationEmbargoed of club: ClubId
    /// The club's debt came down far enough that every financial control is lifted.
    | ControlsLifted of club: ClubId
    /// The club is insolvent at a month end and placed in administration.
    | Administration of club: ClubId
    /// A takeover that restored the club's cash reserve, the same day it enters administration.
    | Takeover of club: ClubId
    /// A bid lost to a rival's higher bid for the same player; `winner` is the club that took him on.
    | Outbid of loser: ClubId * winner: ClubId * player: PlayerId
    /// A surplus player released to the free-agent pool at the close of a window.
    | Released of player: PlayerId * club: ClubId
    /// A player of a club's first eleven refused the club's new terms (unrest or a request to leave) and became a free agent.
    | LeftOnFree of player: PlayerId * club: ClubId
    /// The window opens today; a story for the user's league, since every window is the league's business.
    | WindowOpened of window: WindowKind
    /// The day after a window shuts: its completed deals, and the biggest fee with the club that paid it.
    | DeadlineSummary of window: WindowKind * deals: int * biggestFee: Money * biggestBuyer: ClubId
    /// The league's first round: the favourites by strength, and where the user's club is expected to finish if it is in the league.
    | SeasonPreview of competition: CompetitionId * favourites: ClubId list * userRank: int option
    /// The last round of a league. `titleRace` is true when the top two were within the race margin before that round.
    | LeagueFinale of competition: CompetitionId * leader: ClubId * runnerUp: ClubId * titleRace: bool
    /// The day before a league round: its headline fixture (the highest combined reputation) with both clubs' table positions.
    | MatchdayPreview of
        competition: CompetitionId *
        home: ClubId *
        away: ClubId *
        homePosition: int *
        awayPosition: int
    /// The day after a league round: the club that moved furthest in the table (`places` positive is up), and the leader's lead.
    | RoundReview of competition: CompetitionId * mover: ClubId * places: int * leader: ClubId * leaderGap: int
    /// The midweek look at the table: the club's place and the rival it chases, the club directly above it or, when it leads,
    /// the club below. `gap` is the rival's points minus the club's, so a leader's gap is zero or negative.
    | TableWatch of competition: CompetitionId * club: ClubId * rival: ClubId * place: int * gap: int
    /// The build-up to a club's next round: its opponent with that opponent's place, and the points it took over its last
    /// `formMatches` league matches (zero matches when it has not played yet).
    | OpponentFocus of club: ClubId * opponent: ClubId * opponentPlace: int * formPoints: int * formMatches: int
    /// A player who had a home spell at a club (a youth spell or a long stay) signs for it again.
    | Homecoming of player: PlayerId * club: ClubId
    /// A player scores against a club he once called home; `scoredFor` is the club he scored for.
    | ReturnsToHaunt of player: PlayerId * scoredFor: ClubId * formerClub: ClubId
    /// A player with a strong memory of the user's manager crosses his path again; `memory` is the act he remembers.
    | RemembersManager of player: PlayerId * occasion: MemoryOccasion * memory: ManagerMemory
    /// He scores against the manager he remembers, or plays in the side that knocks him out.
    | SettlesScore of player: PlayerId * playsFor: ClubId * scored: bool * eliminated: bool * memory: ManagerMemory
    /// A head coach leaves one club for a bigger one after the sacking of the bigger club's coach.
    | CoachPoached of fromClub: ClubId * toClub: ClubId * coach: StaffId
    /// Two clubs' heat has crossed the rivalry threshold: they are now a rivalry, and their meetings are clasicos.
    | RivalryBorn of club: ClubId * rival: ClubId
    /// A player of the user's club is named to a national squad for an international window.
    | CallUp of player: PlayerId * team: ClubId
    /// A player wins his first cap for a national team.
    | FirstCap of player: PlayerId * team: ClubId
    /// A prospect from a hidden academy, revealed by a scouting report, makes his debut in a top-division league.
    | HiddenGem of player: PlayerId * club: ClubId
    /// The son or the brother of a man who played for a club makes his debut for it.
    | FamilyDebut of player: PlayerId * relative: Kinship * club: ClubId
    /// A top-ranked player of a club in the user's league is available again: his injury ended on this day.
    | InjuryReturn of player: PlayerId * club: ClubId
    /// The month's best scorer and assister in the user's league, by goals plus assists, with his totals.
    | PlayerOfMonth of player: PlayerId * club: ClubId * goals: int * assists: int
    /// The month's top club by points in the user's league, with the head coach who led it.
    | ManagerOfMonth of club: ClubId * manager: StaffId * points: int

[<Struct>]
type NewsId = NewsId of int

module NewsId =
    let value (NewsId v) = v

type NewsItem =
    { Id: NewsId
      Date: DateTime
      Kind: NewsKind
      Importance: NewsImportance
      Scope: NewsScope
      Clubs: ClubId list
      Players: PlayerId list }

/// One appearance, recorded where the experience counters change so milestones are exact rather than inferred.
type PlayerAppearance =
    {
        Player: PlayerId
        /// Career appearances after this match.
        Matches: int
        /// Career goals after this match.
        GoalsAfter: int
        GoalsInMatch: int
    }

/// A transfer that actually completed (money moved, affiliation changed); no other record of it survives.
/// How a completed move came about: a fee the seller accepted, a release clause it could not refuse, a free agent's
/// signing, or a free move a player agreed in the last months of his contract.
[<RequireQualifiedAccess>]
type TransferPath =
    | Negotiated
    | ReleaseClause
    | FreeAgent
    | PreContract

type CompletedTransfer =
    { Player: PlayerId
      From: ClubId option
      To: ClubId
      Fee: Money
      Date: DateTime
      Route: TransferPath }

/// Facts produced by the simulation that the pulse consumes exactly once.
type PulseQueues =
    {
        /// Newest first.
        Appearances: PlayerAppearance list
        /// Newest first.
        Transfers: CompletedTransfer list
        /// Negotiation ids already considered for rumours.
        NegotiationsSeen: Set<NegotiationId>
    }

module PulseQueues =

    let empty =
        { Appearances = []
          Transfers = []
          NegotiationsSeen = Set.empty }

    // The queues are lossless: the pulse drains them every day, so they hold at most one day of facts. A size cap
    // here once dropped the oldest appearances of any day with more of them than the cap, which a world of a few
    // dozen countries already reaches on a matchday, and the milestones those matches earned were never told.
    /// A batch of appearances, newest first, added ahead of the queue.
    let recordAppearances (newestFirst: PlayerAppearance list) (queues: PulseQueues) : PulseQueues =
        match newestFirst with
        | [] -> queues
        | _ ->
            { queues with
                Appearances = newestFirst @ queues.Appearances }

    let recordTransfer (transfer: CompletedTransfer) (queues: PulseQueues) : PulseQueues =
        { queues with
            Transfers = transfer :: queues.Transfers }
