namespace FootballEngine.Domain

open System
open FootballEngine

/// Something the user's manager did well enough to learn from. It is the evidence shown for his growth and his traits.
[<RequireQualifiedAccess>]
type ManagerDeedKind =
    /// Beat a club far bigger than his own.
    | BeatStronger of opponent: ClubId
    /// Gave a player of the club's own academy his first match.
    | DebutOfYoungster of player: PlayerId
    /// Left somebody better off with an answer, or saw an earlier answer turn out well.
    | HandledPeople of matter: SituationKind
    /// A player he signed is clearly better than the day he arrived.
    | SigningGrew of player: PlayerId
    | SoldWell of player: PlayerId * fee: Money
    | BoughtWell of player: PlayerId * fee: Money

type ManagerDeed =
    { Date: DateTime
      Club: ClubId
      Kind: ManagerDeedKind }

module ManagerDeed =

    /// The ability a deed teaches.
    let ability (kind: ManagerDeedKind) : ManagerAbility =
        match kind with
        | ManagerDeedKind.BeatStronger _ -> ManagerAbility.ReadingTheGame
        | ManagerDeedKind.DebutOfYoungster _ -> ManagerAbility.YouthDevelopment
        | ManagerDeedKind.HandledPeople _ -> ManagerAbility.ManManagement
        | ManagerDeedKind.SigningGrew _ -> ManagerAbility.Recruitment
        | ManagerDeedKind.SoldWell _
        | ManagerDeedKind.BoughtWell _ -> ManagerAbility.Negotiation

type CareerGoal =
    {
        Kind: CareerGoalKind
        Set: DateTime
        /// Where the figure stood the day the goal was set: wins over the rival, debuts, countries.
        From: int
    }

type ReachedGoal =
    { Kind: CareerGoalKind
      On: DateTime
      Club: ClubId }

/// Matches the user's club played in each shape in one season.
type ShapeSeason =
    { Season: int
      Matches: Map<Formation, int> }

/// The user's manager as a person: what he has learnt, what he is known for, how he stands in each country and what he
/// is after. It follows him from club to club.
type ManagerCharacter =
    {
        /// Points earned over the career. A level is read from them, so progress and level cannot disagree.
        Points: Map<ManagerAbility, int>
        /// The deeds that earned them, newest first, for as long as they are evidence of anything.
        Deeds: ManagerDeed list
        Shapes: ShapeSeason list
        /// What he is known for and since when.
        Traits: Map<ManagerTrait, DateTime>
        /// What his standing in a country has over his fame everywhere (Staff.Reputation), or lacks.
        Regard: Map<CountryCode, int>
        Goals: CareerGoal list
        /// Newest first.
        Reached: ReachedGoal list
    }

module ManagerCharacter =

    let newcomer: ManagerCharacter =
        { Points = Map.empty
          Deeds = []
          Shapes = []
          Traits = Map.empty
          Regard = Map.empty
          Goals = []
          Reached = [] }

/// News of the manager himself, told to him in the inbox.
[<RequireQualifiedAccess>]
type CharacterNote =
    | AbilityRaised of ability: ManagerAbility * level: int
    | TraitEarned of ManagerTrait
    | TraitLost of ManagerTrait
    | GoalReached of CareerGoalKind
