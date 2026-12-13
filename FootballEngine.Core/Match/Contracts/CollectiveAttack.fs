namespace FootballEngine.Core.Match

open FootballEngine

type AttackEstimate = FootballEngine.Domain.AttackEstimate

[<Struct>]
type AttackDuty =
    { Player: PlayerId
      Slot: int
      Target: Vec2 }

/// The fields rewritten on every tick the episode lives are mutable: the team attack system owns the episode and
/// updates it in place instead of copying the record each tick. Anything that must outlive a change copies it
/// (see `snapshot`).
type AttackEpisode =
    { Id: uint64
      Pattern: AttackPattern
      Context: int
      StartedAt: int<subtick>
      Deadline: int<subtick>
      Stage: AttackStage
      Carrier: PlayerId
      Owner: PlayerId
      mutable Link: AttackDuty
      mutable Runner: AttackDuty
      mutable Security: AttackDuty
      Origin: Vec2
      BaselineSpace: float
      Connections: int
      LastFact: EventId option
      Threat: float
      mutable OwnedPoint: Vec2
      mutable OwnedSpace: float
      mutable OwnedExposure: float
      FactTick: int<subtick>
      Tactics: TacticsConfig
      mutable BlockedSince: int<subtick> option }

[<Struct>]
type CombinationKind =
    | WallPass
    | ThirdManLayoff
    | PinOverlap

/// Short-lived 2- or 3-player micro-combination (1-2 wall pass, third-man layoff, or pin-and-overlap) armed by
/// TeamAttack from SpatialControl and executed cooperatively by Intent (runner movement) and Decision (pass bonus).
type CombinationPlay =
    { Kind: CombinationKind
      InitiatorSlot: int
      LinkSlot: int
      RunnerSlot: int
      RunnerPlayer: PlayerId
      Target: Vec2
      StartedAt: int<subtick>
      ExpiresAt: int<subtick>
      mutable PassSent: bool }

type CollectiveAttackState =
    { mutable Episode: AttackEpisode option
      mutable Combination: CombinationPlay option
      mutable Estimates: Map<int, AttackEstimate>
      mutable Evidence: Map<int, AttackEstimate>
      mutable NextId: uint64
      mutable AvailableAt: int<subtick> }

module CollectiveAttackState =
    let create prior =
        { Episode = None
          Combination = None
          Estimates = prior
          Evidence = Map.empty
          NextId = 1UL
          AvailableAt = 0<subtick> }

    let snapshot (state: CollectiveAttackState) =
        { state with
            Episode = state.Episode |> Option.map (fun episode -> { episode with Id = episode.Id })
            Combination = state.Combination |> Option.map (fun c -> { c with PassSent = c.PassSent }) }

    let patternIndex =
        function
        | ThirdMan -> 0
        | AttractSwitch -> 1
        | ExploitDepth -> 2
        | SecureProgression -> 3

    let key context pattern = context * 4 + patternIndex pattern

    let duty (state: CollectiveAttackState) player =
        state.Episode
        |> Option.bind (fun episode ->
            [ episode.Link; episode.Runner; episode.Security ]
            |> List.tryFind (fun duty -> duty.Player = player))
