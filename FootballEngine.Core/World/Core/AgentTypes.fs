namespace FootballEngine.World

open FootballEngine

open FootballEngine.Domain

type AgentId =
    | ClubAgentId of ClubId
    | ManagerAgentId of ClubId

type AgentView =
    /// A club as its board sees it: the club and its place in its league table, if it plays in one.
    | ClubView of club: Club * leagueRank: int option
    | ManagerView of clubId: ClubId * targets: TransferTarget list

type Intent<'T> =
    { AgentId: AgentId
      Payload: 'T
      Priority: int }

type Agent<'Intent> =
    { Id: AgentId
      Project: GameState -> AgentView
      Decide: AgentView -> Intent<'Intent> list }

type PhaseTag =
    | Finance
    | Match
    | Transfer
    | Development
    | Youth
    | Season

type WorldPhaseTag =
    | ExtractDueWork
    | ApplyEffectiveRecords
    | PrepareDay
    | ResolveFixtures
    | ConfirmResults
    | SettleObligations
    | ResolveDecisions
    | CloseDay

[<Struct>]
type ScheduledWorkId = ScheduledWorkId of uint64

type ScheduledWorkKind =
    | DueCommand of CommandId
    | TrainingSession
    | CompetitionClosure
    | ObligationSettlement

type ScheduledWork =
    { Id: ScheduledWorkId
      EffectiveDate: System.DateTime
      Phase: WorldPhaseTag
      Kind: ScheduledWorkKind
      TargetId: AgentId option }

type WorldPhaseTrace =
    { Phase: WorldPhaseTag
      Date: System.DateTime
      RevisionBefore: uint64
      RevisionAfter: uint64 }

type WorldPhase =
    { Tag: PhaseTag
      Run: WorldClock -> GameState -> GameState }

and WorldClock =
    { Revision: uint64
      ScheduledWork: ScheduledWork list
      ConsumedWork: Set<ScheduledWorkId>
      PhaseHistory: WorldPhaseTrace list
      MatchExecutions: Map<MatchId, FootballEngine.Core.Match.MatchInput * FootballEngine.Core.Match.MatchCommand list> }

module AgentTypes =
    /// Every agent of the phase decides on the state the phase starts from; the supervisor then settles their intents.
    let mkPhase
        (agents: Agent<'Intent> list)
        (supervisor: GameState -> Intent<'Intent> list -> GameState)
        (tag: PhaseTag)
        : WorldPhase =
        { Tag = tag
          Run =
            fun _clock state ->
                agents
                |> Array.ofList
                |> Array.Parallel.map (fun agent -> agent.Project state |> agent.Decide)
                |> Array.toList
                |> List.concat
                |> supervisor state }
