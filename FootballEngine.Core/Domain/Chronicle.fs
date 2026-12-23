namespace FootballEngine.Domain

open System
open FootballEngine

/// Where a club stood at one point of the user's time there: its league and finish, its standing, its crowd and its
/// squad. The origin is taken the day the user arrives; a chapter is taken as each season closes.
type ClubSnapshot =
    {
        Season: int
        /// League level, 0 the top flight; empty for a club in no league.
        Level: int option
        League: string option
        Position: int option
        LeagueSize: int
        /// Clubs in the levels above the club's league plus its position: one number for "how high", 1 the best.
        OverallRank: int option
        Reputation: int
        AverageAttendance: int
        SquadValue: Money
        WageBill: Money
        BestPlayer: string option
        BestSkill: int
    }

/// A moment of the user's time at a club worth remembering. Each is recorded once: a giant is slain once, a
/// continental cup is debuted in once, and an attendance record is kept once per season.
[<RequireQualifiedAccess>]
type MomentKind =
    | Arrived
    | Promoted of level: int
    | Relegated of level: int
    | FirstTopFlightMatch
    | GiantSlain of opponent: ClubId
    | ContinentalDebut of competition: string
    | Trophy of competition: string
    | AttendanceRecord of attendance: int
    | LegendNamed of player: PlayerId * name: string
    /// The user turned down a bigger club to stay.
    | Stayed of suitor: ClubId * suitorName: string
    /// The user reached a goal his career had proposed.
    | GoalReached of goal: CareerGoalKind

type Moment =
    { Date: DateTime
      Season: int
      Club: ClubId
      Kind: MomentKind }

/// A player the club will remember from the user's time: long service, promotions or trophies won together.
type ClubLegend =
    { Player: PlayerId
      Name: string
      Joined: int
      Seasons: int
      Appearances: int
      Goals: int
      Promotions: int
      Trophies: int
      Academy: bool }

/// The club's bests during the user's time there.
type ClubRecords =
    {
        BestAttendance: int
        BestAttendanceDate: DateTime option
        /// Opponent, goals for, goals against and the date.
        BiggestWin: (ClubId * int * int * DateTime) option
        HighestLevel: int option
        /// Overall rank, level, position and season of the best finish.
        BestFinish: (int * int * int * int) option
        Unbeaten: int
        LongestUnbeaten: int
    }

module ClubRecords =
    let empty =
        { BestAttendance = 0
          BestAttendanceDate = None
          BiggestWin = None
          HighestLevel = None
          BestFinish = None
          Unbeaten = 0
          LongestUnbeaten = 0 }

/// The user's time at one club: what it was the day he arrived, what each season left, and what it will remember.
type ClubProject =
    {
        Club: ClubId
        ClubName: string
        Started: DateTime
        Origin: ClubSnapshot
        /// One per closed season, newest first.
        Chapters: ClubSnapshot list
        /// Newest first.
        Moments: Moment list
        Records: ClubRecords
        Legends: ClubLegend list
        /// Appearances and goals each player of the squad had for the club the day the user arrived: a legend is
        /// counted from there, not from before.
        Baseline: Map<PlayerId, int * int>
        /// Gate count of the season so far: the total crowd and the home matches it came from.
        SeasonCrowd: int64
        SeasonHomeMatches: int
    }

/// A closed project, kept for the manager's legacy after he leaves the club.
type ProjectSummary =
    {
        Club: ClubId
        ClubName: string
        From: int
        Until: int
        StartLevel: int option
        BestLevel: int option
        StartRank: int option
        BestRank: int option
        StartReputation: int
        EndReputation: int
        Promotions: int
        Trophies: string list
        Legends: int
        OffersDeclined: int
        /// See Chronicle.rescuedFrom.
        RescuedFrom: int option
    }

/// What the world remembers of the user's career: the project at his current club and every one before it.
type Chronicle =
    {
        Project: ClubProject option
        /// Newest first.
        Past: ProjectSummary list
    }

module Chronicle =
    let empty = { Project = None; Past = [] }

    let private count (predicate: MomentKind -> bool) (project: ClubProject) =
        project.Moments |> List.filter (fun m -> predicate m.Kind) |> List.length

    let promotions (project: ClubProject) =
        project
        |> count (function
            | MomentKind.Promoted _ -> true
            | _ -> false)

    let trophies (project: ClubProject) =
        project.Moments
        |> List.choose (fun m ->
            match m.Kind with
            | MomentKind.Trophy name -> Some name
            | _ -> None)
        |> List.rev

    let offersDeclined (project: ClubProject) =
        project
        |> count (function
            | MomentKind.Stayed _ -> true
            | _ -> false)

    /// The latest standing of a project: its newest chapter, or the origin before any season has closed.
    let latest (project: ClubProject) =
        project.Chapters |> List.tryHead |> Option.defaultValue project.Origin

    /// How many places from the bottom of its league the club was the day he took it, if he kept it up that season.
    let rescuedFrom (project: ClubProject) : int option =
        let origin = project.Origin

        let survived =
            not project.Chapters.IsEmpty
            && project.Moments
               |> List.forall (fun m ->
                   match m.Kind with
                   | MomentKind.Relegated _ -> m.Season <> origin.Season
                   | _ -> true)

        origin.Position
        |> Option.filter (fun _ -> survived)
        |> Option.map (fun position -> origin.LeagueSize - position + 1)

    let summarize (until: int) (project: ClubProject) : ProjectSummary =
        let snapshots = project.Origin :: project.Chapters

        let best (pick: ClubSnapshot -> int option) =
            snapshots |> List.choose pick |> List.sort |> List.tryHead

        { Club = project.Club
          ClubName = project.ClubName
          From = project.Origin.Season
          Until = until
          StartLevel = project.Origin.Level
          BestLevel = best _.Level
          StartRank = project.Origin.OverallRank
          BestRank = best _.OverallRank
          StartReputation = project.Origin.Reputation
          EndReputation = (latest project).Reputation
          Promotions = promotions project
          Trophies = trophies project
          Legends = project.Legends.Length
          OffersDeclined = offersDeclined project
          RescuedFrom = rescuedFrom project }

    /// The manager's legacy: every closed project and the current one, newest first.
    let legacy (season: int) (chronicle: Chronicle) : ProjectSummary list =
        match chronicle.Project with
        | Some project -> summarize season project :: chronicle.Past
        | None -> chronicle.Past
