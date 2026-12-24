namespace FootballEngine.Domain

open FootballEngine

type ContractOption =
    | PlayerOption of System.DateTime * Money
    | ClubOption of System.DateTime * Money
    | BuyOption of System.DateTime * Money

type ContractClause =
    | ReleaseClause of Money
    | SellOnPercentage of decimal
    | RecallFromLoan of System.DateTime

type MarketContract =
    { Id: ContractId
      Employer: ClubId
      Player: PlayerId
      Starts: System.DateTime
      Ends: System.DateTime
      Salary: Money
      Bonuses: Money
      Role: ContractRole
      MinutesPromised: int
      Options: ContractOption list
      Clauses: ContractClause list }

type LoanAgreement =
    { Player: PlayerId
      Origin: ClubId
      Destination: ClubId
      Starts: System.DateTime
      Ends: System.DateTime
      WageShareOrigin: decimal
      WageShareDestination: decimal
      BuyOption: Money option
      RecallDate: System.DateTime option }

type RegistrationStatus =
    | Unregistered
    | Eligible
    | Registered
    | RegistrationBlocked of string

type TransferReason =
    | TransferWindowClosed
    | InsufficientFunds
    | WageCapacityExceeded
    | PlayerRejectedMinutes
    | PlayerRejectedProject
    | SellerRejectedPrice
    | PlayerAlreadyCommitted
    | RegistrationInvalid of string
    | InvalidOperation of string

type MarketEvent =
    | ScoutAssigned of ScoutingAssignmentId * string
    | ReportReady of ScoutingAssignmentId * string
    | ContractRenewed of ContractId * string
    | PlayerPromoted of PlayerId * string
    | LoanEnded of PlayerId * string

/// A player in the last months of his contract who has agreed to join `Club` for free when it ends.
type PreContract =
    { Club: ClubId
      Salary: Money
      Years: int
      Signed: System.DateTime }

type MarketState =
    {
        Contracts: Map<ContractId, MarketContract>
        Loans: Map<PlayerId, LoanAgreement>
        /// Free moves agreed for the next season, applied at the roll before contracts expire.
        PreContracts: Map<PlayerId, PreContract>
        Assignments: Map<ScoutingAssignmentId, ScoutingAssignment>
        Knowledge: Map<PlayerId, PlayerKnowledge>
        Shortlists: Map<ClubId, PlayerId list>
        Registrations: Map<PlayerId, RegistrationStatus>
        Events: MarketEvent list
        /// Newest first. Pruned at the season roll, so it holds this season and the one before.
        Completed: CompletedTransfer list
        NextContractId: int
        /// Rounds of talks already played on a window's last day; zero on every other day.
        DeadlineRounds: int
    }

module MarketState =
    let empty =
        { Contracts = Map.empty
          Loans = Map.empty
          PreContracts = Map.empty
          Assignments = Map.empty
          Knowledge = Map.empty
          Shortlists = Map.empty
          Registrations = Map.empty
          Events = []
          Completed = []
          NextContractId = 1
          DeadlineRounds = 0 }

    /// The window summaries read only the window that shut last, so the season that just rolled in and the one before
    /// it are all the record has to keep.
    let pruneCompleted (season: int) (state: MarketState) : MarketState =
        let keepFrom = System.DateTime(season - 1, 7, 1)

        { state with
            Completed = state.Completed |> List.filter (fun transfer -> transfer.Date >= keepFrom) }
