namespace FootballEngine.Core.Tests.World

open FootballEngine

open Expecto
open FootballEngine.Domain

module ManagerCommandsTests =

    let private config = WorldEngineConfig.defaults
    let private world = lazy (WorldGenerationTests.generate 0xA11UL [])

    let private squad (gs: GameState) : Player list = Roster.squadOf gs.UserClubId gs

    let private outsider (gs: GameState) : Player =
        gs.Players
        |> Map.values
        |> Seq.find (fun p -> Player.clubOf p <> Some gs.UserClubId)

    let private expectRefused (gs: GameState) (command: ManagerCommand) (expected: ManagerError) =
        Expect.equal (ManagerCommands.handle config gs command) (Error expected) "the command is refused"
        Expect.equal (ManagerCommands.decide config gs command) (Error expected) "decide refuses it too"

    /// Players of the user's squad given a condition, so a rule reads a known value.
    let private withCondition (condition: int) (player: Player) (gs: GameState) : GameState =
        { gs with
            Players =
                gs.Players
                |> Map.add
                    player.Id
                    { player with
                        Fitness =
                            { player.Fitness with
                                Condition = condition }
                        TrainingPlan = Perform } }

    let private planOf (id: PlayerId) (gs: GameState) = gs.Players[id].TrainingPlan

    let private handled (gs: GameState) (command: ManagerCommand) : GameState =
        match ManagerCommands.handle config gs command with
        | Ok next -> next
        | Error error -> failtestf "command refused: %A" error

    let tests =
        testList
            "ManagerCommands"
            [ testCase "SetTrainingPlan changes only that player's plan"
              <| fun _ ->
                  let gs = world.Force()
                  let target = squad gs |> List.head
                  let next = handled gs (SetTrainingPlan(target.Id, Rest))
                  Expect.equal (planOf target.Id next) Rest "the plan is set"

                  for other in gs.Players.Values do
                      if other.Id <> target.Id then
                          Expect.equal next.Players[other.Id] gs.Players[other.Id] "nobody else changes"

              testCase "SetTrainingPlan refuses a player outside the squad and an unknown player"
              <| fun _ ->
                  let gs = world.Force()
                  expectRefused gs (SetTrainingPlan((outsider gs).Id, Rest)) NotInYourSquad
                  expectRefused gs (SetTrainingPlan(PlayerId -1, Rest)) ManagerError.UnknownPlayer

              testCase "SetTeamEmphasis stores the emphasis"
              <| fun _ ->
                  let gs = world.Force()

                  let other =
                      [ EmHighPress; EmPossession; EmAttack ] |> List.find ((<>) gs.TeamEmphasis)

                  Expect.equal (handled gs (SetTeamEmphasis other)).TeamEmphasis other "emphasis set"

              testCase "ApplyTrainingRule RestTired rests below the config threshold and not at it"
              <| fun _ ->
                  let gs = world.Force()
                  let a, b = (squad gs)[0], (squad gs)[1]
                  let threshold = config.RestBelowCondition

                  let prepared = gs |> withCondition (threshold - 1) a |> withCondition threshold b

                  let next = handled prepared (ApplyTrainingRule RestTired)
                  Expect.equal (planOf a.Id next) Rest "one below the threshold rests"
                  Expect.equal (planOf b.Id next) Perform "at the threshold keeps its plan"

                  let stricter =
                      { config with
                          RestBelowCondition = threshold + 1 }

                  match ManagerCommands.handle stricter prepared (ApplyTrainingRule RestTired) with
                  | Ok again -> Expect.equal (planOf b.Id again) Rest "raising the config value rests him too"
                  | Error error -> failtestf "refused: %A" error

              testCase "ApplyTrainingRule touches only the user's squad"
              <| fun _ ->
                  let gs = world.Force()
                  let foreign = outsider gs
                  let prepared = gs |> withCondition 1 foreign

                  let next = handled prepared (ApplyTrainingRule RestTired)

                  Expect.equal
                      next.Players[foreign.Id]
                      prepared.Players[foreign.Id]
                      "a player of another club is untouched"

                  let all = handled gs (ApplyTrainingRule AllPerform)

                  for p in squad all do
                      Expect.equal p.TrainingPlan Perform "everyone in the squad performs"

              testCase "ToggleShortlist adds then removes, and refuses an unknown player"
              <| fun _ ->
                  let gs = world.Force()
                  let target = (outsider gs).Id

                  let listed (s: GameState) =
                      s.Market.Shortlists |> Map.tryFind s.UserClubId |> Option.defaultValue []

                  let added = handled gs (ToggleShortlist target)
                  Expect.contains (listed added) target "added"
                  Expect.isFalse (List.contains target (listed (handled added (ToggleShortlist target)))) "removed"
                  expectRefused gs (ToggleShortlist(PlayerId -1)) ManagerError.UnknownPlayer

              testCase "AssignScouting charges the days once and keeps the scout busy; bad terms leave the state alone"
              <| fun _ ->
                  let gs = world.Force()

                  let scout =
                      GameState.getStaff gs.UserClubId gs
                      |> List.tryFind (fun s -> s.Role = Scout || s.Role = RecruitmentAnalyst)

                  let target = (outsider gs).Id

                  match scout with
                  | None -> failtest "the user's club has no scout"
                  | Some scout ->
                      let next = handled gs (AssignScouting(target, scout.Id, 14))
                      Expect.equal next.Market.Assignments.Count (gs.Market.Assignments.Count + 1) "one assignment"

                      let cash (state: GameState) = state.Clubs[gs.UserClubId].Finance.Cash

                      Expect.equal
                          (cash gs - cash next)
                          (WorldEngineConfig.defaults.Scouting.DailyCost * 14m)
                          "fourteen days are charged once"

                      expectRefused next (AssignScouting(target, scout.Id, 7)) ScoutBusy

                      let reported =
                          { next with
                              Market =
                                  { next.Market with
                                      Assignments =
                                          next.Market.Assignments
                                          |> Map.map (fun _ a -> { a with Status = AssignmentReady }) } }

                      Expect.isTrue (ManagerCommands.isScoutFree reported scout.Id) "free again once he reported"

                      expectRefused gs (AssignScouting(target, scout.Id, 0)) InvalidScoutingTerms
                      expectRefused gs (AssignScouting(PlayerId -1, scout.Id, 5)) ManagerError.UnknownPlayer
                      expectRefused gs (AssignScouting(target, StaffId -1, 5)) UnknownScout

              testCase "SetLineup stores the lineup in the head coach and refuses when there is none"
              <| fun _ ->
                  let gs = world.Force()
                  let lineup = GameState.getLineup gs.UserClubId gs
                  let cleared = handled gs (SetLineup None)
                  Expect.isNone (GameState.getLineup gs.UserClubId cleared) "lineup cleared"

                  Expect.equal
                      (GameState.getLineup gs.UserClubId (handled cleared (SetLineup lineup)))
                      lineup
                      "lineup restored"


                  let withoutCoach =
                      { gs with
                          Staff =
                              gs.Staff
                              |> Map.filter (fun _ st ->
                                  not (st.Role = HeadCoach && Staff.clubId st = Some gs.UserClubId)) }

                  expectRefused withoutCoach (SetLineup None) NoHeadCoach

              testCase "message commands mark read and action taken, and refuse an unknown message"
              <| fun _ ->
                  let gs = world.Force()

                  let message =
                      Inbox.create gs.CurrentDate InboxContent.BoardConcern InboxMessageCategory.Transfer true

                  let withMessage = GameState.addInboxMessage message gs
                  let id = withMessage.Inbox.Head.Id
                  let read = handled withMessage (MarkMessageRead id)
                  Expect.isTrue (read.Inbox |> List.find (fun m -> m.Id = id)).IsRead "read"
                  let taken = handled read (MarkMessageActionTaken id)
                  Expect.isSome (taken.Inbox |> List.find (fun m -> m.Id = id)).ActionTaken "action taken"
                  expectRefused withMessage (MarkMessageRead(MessageId -5)) UnknownMessage
                  expectRefused withMessage (MarkMessageActionTaken(MessageId -5)) UnknownMessage

              testCase "Transfer commands delegate to Transfers, and its refusal comes back wrapped"
              <| fun _ ->
                  let gs = world.Force()
                  let command = TransferCommand.Withdraw(NegotiationId -1)
                  expectRefused gs (ManagerCommand.Transfer command) (TransferRefused UnknownNegotiation)

                  Expect.equal
                      (Transfers.decide config.Market config.People gs command)
                      (Error UnknownNegotiation)
                      "same rule"

              testCase "startCareer puts the user and the manager's contract at the club"
              <| fun _ ->
                  let gs = world.Force()

                  let club =
                      gs.Clubs.Keys
                      |> Seq.find (fun id -> id <> gs.UserClubId && not (Club.isNationalTeam gs.Clubs[id]))

                  match ManagerCommands.startCareer club (Some EmDefense) gs with
                  | Error error -> failtestf "refused: %A" error
                  | Ok started ->
                      Expect.equal started.UserClubId club "user club"
                      Expect.equal (Staff.clubId started.Staff[gs.UserStaffId]) (Some club) "manager contract"

                  Expect.equal
                      (ManagerCommands.startCareer club None { gs with UserStaffId = StaffId -1 })
                      (Error ManagerNotFound)
                      "no manager, no career" ]
