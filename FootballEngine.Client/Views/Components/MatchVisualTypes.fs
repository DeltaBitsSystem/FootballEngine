namespace FootballEngine.Client.Views.Components

open FootballEngine

open FootballEngine.Domain
open FootballEngine.AppTypes
open FootballEngine.LiveMatch

[<Struct>]
type Vector2 = { X: float; Y: float }

module Vector2 =
    let zero = { X = 0.0; Y = 0.0 }
    let inline create x y = { X = x; Y = y }
    let inline add a b = { X = a.X + b.X; Y = a.Y + b.Y }
    let inline scale s v = { X = v.X * s; Y = v.Y * s }
    let inline magnitude v = sqrt (v.X * v.X + v.Y * v.Y)

type PlayerVisualState =
    | Idle
    | Walking
    | Running
    | Sprinting
    | Kicking
    | Tackling

type RestartVisual =
    | KickOff
    | ThrowIn
    | Corner
    | GoalKick
    | FreeKick
    | Penalty
    | IndirectFreeKick
    | DroppedBall

type MatchSituation =
    | Live
    | Goal
    | VarReview
    /// Play stopped for an injury; the player lying down, when the snapshot names him.
    | Injury of down: PlayerId option
    | Restart of RestartVisual option
    | HalfTime
    | ExtraTimeBreak
    | FullTimeReview
    | Shootout
    | Ended

type OfficialSignal =
    | NoSignal
    | Whistle
    | RestartDirection of RestartVisual

type RenderPlayer =
    { Id: PlayerId
      Position: Vector2
      Height: float
      VelocityZ: float
      Velocity: Vector2
      Acceleration: Vector2
      BodyFacing: float
      AngularVelocity: float
      TravelDistance: float
      State: PlayerVisualState
      VisualSlot: int
      ShortName: string
      Condition: int
      IsHome: bool
      HasBall: bool
      IsSidelined: bool }

type RenderBall =
    { Position: Vector2
      Velocity: Vector2
      VelocityZ: float
      Orientation: System.Numerics.Quaternion
      AngularVelocity: System.Numerics.Vector3
      Radius: float
      FootMotion: FootballEngine.Core.Match.FootMotion option
      Height: float }

type RenderOfficial =
    {
        Position: Vector2
        /// Radians in the pitch frame, the same convention as a player's body facing.
        Facing: float
        Signal: OfficialSignal
        /// Pitch X direction (-1 or 1) a restart signal points, toward the goal the awarded side attacks; 0 without one.
        Points: float
        IsAssistant: bool
    }

[<Struct>]
type MatchHudStats =
    {
        HomeShortName: string
        AwayShortName: string
        Period: MatchPeriod
        HomePossession: int
        AwayPossession: int
        HomeShots: int
        AwayShots: int
        HomeOnTarget: int
        AwayOnTarget: int
        HomePasses: int
        AwayPasses: int
        HomeColor: uint32
        AwayColor: uint32
        /// Kicks scored by each side once a shootout has begun; the clock means nothing while the kicks are taken.
        ShootoutScore: (int * int) option
    }

type RenderFrame =
    { Players: RenderPlayer[]
      Ball: RenderBall
      Officials: RenderOfficial[]
      TimeSeconds: float
      HomeScore: int
      AwayScore: int
      AttackingClubId: ClubId option
      Momentum: float
      Situation: MatchSituation
      HomeName: string
      AwayName: string
      CompetitionName: string option }

type MatchPitchBinding =
    { RuntimeId: MatchRuntimeId
      Fixture: FixtureContext
      HudStats: MatchHudStats }
