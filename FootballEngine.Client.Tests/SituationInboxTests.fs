module FootballEngine.Client.Tests.SituationInboxTests

open System
open Expecto
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.Routing
open FootballEngine.World.Pulse

let private career () =
    let country =
        """{"id":"test.jobs:country/tst","kind":"country","schema":1,"code":"TST","confederation":"UEFA","nameKey":"test.jobs:country/tst.name","domain":{"Country":{"Code":"TST","Name":"Testland","Confederation":"UEFA"},"Names":{"FirstNames":["Alex","Sam"],"LastNames":["Stone","River"]},"LeagueNames":["Test League"],"LeagueRules":[{"PointsForWin":3,"PointsForDraw":1,"Tiebreakers":["GD","GS"],"Promotion":[],"Relegation":[]}],"Clubs":[{"Name":"North FC","LeagueLevel":0,"Reputation":7000},{"Name":"South FC","LeagueLevel":0,"Reputation":6500},{"Name":"East FC","LeagueLevel":0,"Reputation":6000},{"Name":"West FC","LeagueLevel":0,"Reputation":6000}],"Cups":[]}}"""

    let package: ModPackage =
        { Manifest =
            { Id = ModId "test.jobs"
              Version = "1.0.0"
              Dependencies = []
              Priority = 0
              Before = []
              After = [] }
          PackageSha256 = "test-jobs"
          SportsContent = Map.ofList [ ContentId "test.jobs:country/tst", country ]
          Translations = Map.empty
          Assets = Map.empty
          Patches = [] }

    let resolved =
        match
            ModResolution.resolve
                [ { RelativePath = "test-jobs.femod"
                    Package = package } ]
        with
        | Ok value -> value
        | Error error -> failtestf "Cannot resolve career: %A" error

    match WorldGen.generateNewGame resolved 0xC02UL (DateTime(2026, 7, 1)) "TST" "Jobs Manager" [] with
    | Ok value -> value
    | Error error -> failtestf "Cannot generate career: %A" error

/// A generated career with one open wage demand, carried by the inbox message the pulse would have written.
let private withOpenSituation () =
    let gs = career ()
    let pid = (GameState.getUserSquad gs |> List.head).Id
    let messageId = gs.NextInboxId

    let withMessage =
        GameState.addInboxMessage
            (Inbox.create
                gs.CurrentDate
                "Squad management"
                "Wage demand"
                "A grievance."
                InboxMessageCategory.Situation
                true)
            gs

    let kind = SituationKind.WageDemand pid

    let situation: Situation =
        { Id = withMessage.NextSituationId
          Kind = kind
          Season = gs.Season
          Created = gs.CurrentDate
          Expires = gs.CurrentDate.AddDays 14.0
          MessageId = messageId
          Options = SituationRules.optionsFor kind
          Default = SituationRules.defaultFor kind
          Resolved = None
          ResolvedOn = None
          FollowUp = None }

    let game =
        { withMessage with
            Situations = [ situation ]
            NextSituationId = withMessage.NextSituationId + 1 }

    { AppTypes.initialState () with
        Mode = InGame(game, managerEmployment game)
        Navigation =
            { Current = Route.Inbox(InboxRoute None)
              Back = []
              Forward = [] } },
    game,
    situation

let tests =
    testList
        "Situation inbox"
        [ testCase "clicking an option answers the situation and marks its message acted on, once"
          <| fun _ ->
              let state, _, situation = withOpenSituation ()

              let answered, _ =
                  AppState.update (InboxMsg(AnswerSituation(situation.Id, SituationChoice.PromiseNextSummer))) state

              match answered.Mode with
              | InGame(after, _) ->
                  let closed = after.Situations |> List.find (fun s -> s.Id = situation.Id)
                  Expect.equal closed.Resolved (Some SituationChoice.PromiseNextSummer) "the chosen option is recorded"

                  let message = after.Inbox |> List.find (fun m -> m.Id = situation.MessageId)
                  Expect.equal message.ActionTaken (Some true) "the message is marked acted on"

                  // A second click on another option is ignored: the first answer stands.
                  let again, _ =
                      AppState.update (InboxMsg(AnswerSituation(situation.Id, SituationChoice.RefuseDemand))) answered

                  match again.Mode with
                  | InGame(twice, _) ->
                      let stillClosed = twice.Situations |> List.find (fun s -> s.Id = situation.Id)

                      Expect.equal
                          stillClosed.Resolved
                          (Some SituationChoice.PromiseNextSummer)
                          "a second answer is ignored"
                  | other -> failtestf "expected the career to stay in game, got %A" other
              | other -> failtestf "expected the career to stay in game, got %A" other

          testCase "an open situation, its follow-up and the manager's milestones survive a save and load"
          <| fun _ ->
              let _, game, situation = withOpenSituation ()

              let withFollowUp =
                  { game with
                      Situations =
                          [ { situation with
                                FollowUp = Some(PromiseDue((PlayerId 1), 2027, DateTime(2028, 7, 1))) } ]
                      ManagerMilestones = Map.ofList [ ManagerAbility.YouthDevelopment, 2 ] }

              let json = FootballEngine.Database.JsonCodec.serialize withFollowUp
              let loaded = FootballEngine.Database.JsonCodec.deserialize<GameState> json

              Expect.equal loaded.Situations withFollowUp.Situations "the situation round-trips with its follow-up"
              Expect.equal loaded.ManagerMilestones withFollowUp.ManagerMilestones "the milestones round-trip"
              Expect.equal loaded.Inbox withFollowUp.Inbox "the situation's message round-trips"

          testCase "an option the situation does not offer leaves the inbox as it was"
          <| fun _ ->
              let state, game, situation = withOpenSituation ()

              let next, _ =
                  AppState.update (InboxMsg(AnswerSituation(situation.Id, SituationChoice.KeepObjective))) state

              match next.Mode with
              | InGame(after, _) ->
                  Expect.equal after.Situations game.Situations "the situation is still open"

                  Expect.equal
                      (after.Inbox |> List.find (fun m -> m.Id = situation.MessageId)).ActionTaken
                      None
                      "the message is still waiting"
              | other -> failtestf "expected the career to stay in game, got %A" other ]
