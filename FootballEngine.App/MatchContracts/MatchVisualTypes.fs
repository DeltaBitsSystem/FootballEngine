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

[<Struct>]
type RestartPhaseVisual =
    | Awarded
    | Positioning
    | Authorized
    | AwaitingContact

[<Struct>]
type RestartRoleVisual =
    | NoRestartRole
    | Executor
    | Receiver
    | ShortOption
    | Wall
    | Runner
    | Marker
    | Zonal
    | SecondBall
    | Support
    | Goalkeeper
    | RestDefence

/// The active set-piece restart the match is preparing or executing.
[<Struct>]
type RenderRestart =
    { Id: uint64
      Kind: RestartVisual
      Phase: RestartPhaseVisual
      Home: bool
      Executor: PlayerId voption
      SinceSeconds: float
      Spot: Vector2 }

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
      IsSidelined: bool
      RestartRole: RestartRoleVisual }

type RenderBall =
    {
        Position: Vector2
        Velocity: Vector2
        VelocityZ: float
        Orientation: System.Numerics.Quaternion
        AngularVelocity: System.Numerics.Vector3
        Radius: float
        FootMotion: FootballEngine.Core.Match.FootMotion option
        /// A goalkeeper has it in his hands. Core then keeps it at his centre, which is not where he is seen to hold it.
        Held: bool
        Height: float
    }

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
        HomeColor: uint32
        AwayColor: uint32
        /// The clubs' own kits, which their badges are drawn from.
        HomeKit: FootballEngine.Domain.ClubKit
        AwayKit: FootballEngine.Domain.ClubKit
        /// Regulation broadcast clock (or shootout score), never raw simulation elapsed seconds.
        Clock: BroadcastClock
    }

/// The goal the players are celebrating or grieving: when they started on it, whose it is and who scored it.
[<Struct>]
type RenderGoal =
    { SinceSeconds: float
      Home: bool
      Scorer: PlayerId voption }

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
      Goal: RenderGoal voption
      Restart: RenderRestart voption
      HomeName: string
      AwayName: string
      CompetitionName: string option }

type MatchPitchBinding =
    { RuntimeId: MatchRuntimeId
      Fixture: FixtureContext
      HudStats: MatchHudStats }
