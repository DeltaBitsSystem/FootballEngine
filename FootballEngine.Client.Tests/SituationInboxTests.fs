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

    let messageId, withMessage =
        GameState.postInboxMessage
            (Inbox.create gs.CurrentDate InboxContent.Decision InboxMessageCategory.Situation true)
            gs

    let kind = SituationKind.WageDemand pid
    let situationId, withMessage = GameState.nextSituationId withMessage

    let situation: Situation =
        { Id = situationId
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
            Situations = [ situation ] }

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

          testCase "an open situation, its follow-up and all that is known of the manager survive a save and load"
          <| fun _ ->
              let _, game, situation = withOpenSituation ()

              let withFollowUp =
                  { game with
                      Situations =
                          [ { situation with
                                FollowUp = Some(PromiseDue((PlayerId 1), 2027, DateTime(2028, 7, 1))) } ]
                      Manager =
                          { Points = Map.ofList [ ManagerAbility.YouthDevelopment, 2 ]
                            Deeds =
                              [ { Date = DateTime(2027, 3, 1)
                                  Club = ClubId 1
                                  Kind = ManagerDeedKind.SoldWell(PlayerId 1, Money.ofDecimal 2_000_000m) }
                                { Date = DateTime(2027, 2, 1)
                                  Club = ClubId 1
                                  Kind = ManagerDeedKind.HandledPeople situation.Kind } ]
                            Shapes =
                              [ { Season = 2026
                                  Matches = Map.ofList [ Formation.F442, 30; Formation.F433, 4 ] } ]
                            Traits = Map.ofList [ ManagerTrait.KeepsHisWord, DateTime(2027, 1, 4) ]
                            Regard = Map.ofList [ "ARG", 300; "ESP", -120 ]
                            Goals =
                              [ { Kind = CareerGoalKind.BestFinish(ClubId 1, 3)
                                  Set = DateTime(2026, 8, 3)
                                  From = 9 } ]
                            Reached =
                              [ { Kind = CareerGoalKind.BeatRival(StaffId 4)
                                  On = DateTime(2027, 4, 4)
                                  Club = ClubId 1 } ] } }

              let json = FootballEngine.Database.JsonCodec.serialize withFollowUp
              let loaded = FootballEngine.Database.JsonCodec.deserialize<GameState> json

              Expect.equal loaded.Situations withFollowUp.Situations "the situation round-trips with its follow-up"
              Expect.equal loaded.Manager withFollowUp.Manager "abilities, traits, standing and goals round-trip"
              Expect.equal loaded.Inbox withFollowUp.Inbox "the situation's message round-trips"

          testCase "what players remember, every kind of follow-up and a manager's listing survive a save and load"
          <| fun _ ->
              let _, game, situation = withOpenSituation ()
              let a, b, club = PlayerId 1, PlayerId 2, game.UserClubId
              let due = DateTime(2027, 3, 1)
              let pid = (GameState.getUserSquad game |> List.head).Id

              let followUps =
                  [ PromiseDue(a, 2027, due)
                    TipLeaks due
                    LeaveEnds(a, due)
                    PlayingTimePromiseDue(a, 12, due)
                    MovePromised(a, club, due)
                    BlockedMoveDue(a, due)
                    FeudDue(a, b, due)
                    FarewellDue(a, 140, due)
                    SettlingDue(a, due)
                    MentoringDue(a, b, due)
                    SupportersDue(a, 3, due)
                    BoardSaleDue(club, a, due)
                    DerbyDue(club, due, due)
                    TrialDue(a, due)
                    SplitDue([ a; b ], due)
                    RestDue(a, due)
                    CallUpDue(a, 5, due) ]

              Expect.equal
                  followUps.Length
                  (FSharp.Reflection.FSharpType.GetUnionCases typeof<SituationFollowUp>).Length
                  "the list names every follow-up"

              let kinds =
                  FSharp.Reflection.FSharpType.GetUnionCases typeof<ManagerMemoryKind>
                  |> Array.map (fun case -> FSharp.Reflection.FSharpValue.MakeUnion(case, [||]) :?> ManagerMemoryKind)
                  |> List.ofArray

              let full =
                  { game with
                      Situations =
                          followUps
                          |> List.map (fun f ->
                              { situation with
                                  Kind = SituationKind.DressingRoomSplit [ a; b ]
                                  Resolved = Some SituationChoice.HoldMeeting
                                  ResolvedOn = Some due
                                  FollowUp = Some f })
                      ManagerMemories =
                          Map.ofList
                              [ pid,
                                kinds
                                |> List.map (fun kind ->
                                    { Date = due
                                      Club = club
                                      Kind = kind
                                      Weight = -7 }) ] }
                  |> FootballEngine.World.Pulse.SituationTerms.list pid
                  |> GameState.addInboxMessage (
                      Inbox.create
                          due
                          (InboxContent.SituationOutcome(
                              SituationKind.TeammatesFallOut(a, b),
                              SituationChoice.SitThemDown,
                              due,
                              SituationResult.WentWell
                          ))
                          InboxMessageCategory.Situation
                          false
                  )

              let loaded =
                  full
                  |> FootballEngine.Database.JsonCodec.serialize
                  |> FootballEngine.Database.JsonCodec.deserialize<GameState>

              Expect.equal loaded.Situations full.Situations "every follow-up"
              Expect.equal loaded.ManagerMemories full.ManagerMemories "every kind of memory"
              Expect.equal loaded.Inbox full.Inbox "the message that tells how it went"
              Expect.isTrue loaded.Players[pid].Mood.ClubListed "the listing"

          testCase "renewing from the squad page signs the terms the page shows"
          <| fun _ ->
              let state, game, _ = withOpenSituation ()

              // A contract in its last season, at a club with room for it.
              let pid = (GameState.getUserSquad game |> List.item 1).Id

              let expiring =
                  { game with
                      Players =
                          game.Players
                          |> Map.change
                              pid
                              (Option.map (fun p ->
                                  match p.Affiliation with
                                  | Contracted(club, contract) ->
                                      { p with
                                          Affiliation =
                                              Contracted(
                                                  club,
                                                  { contract with
                                                      ExpiryYear = game.Season }
                                              ) }
                                  | _ -> p))
                      Clubs =
                          game.Clubs
                          |> Map.change
                              game.UserClubId
                              (Option.map (fun c ->
                                  { c with
                                      Finance =
                                          { c.Finance with
                                              WageBudget = Money.ofDecimal 900_000_000m } })) }

              let terms =
                  match Renewals.terms WorldEngineConfig.defaults expiring pid with
                  | Ok terms -> terms
                  | Error reason -> failtestf "he refused: %A" reason

              let next, _ =
                  AppState.update
                      (SquadMsg(SquadMsg.RenewContract pid))
                      { state with
                          Mode = InGame(expiring, managerEmployment expiring) }

              match next.Mode with
              | InGame(after, _) ->
                  let contract = (Player.contractOf after.Players[pid]).Value
                  Expect.equal (contract.Salary, contract.ExpiryYear) (terms.Salary, terms.ExpiryYear) "the same terms"
              | other -> failtestf "expected the career to stay in game, got %A" other

          testCase "the academy page signs a boy, and lets one go only after asking"
          <| fun _ ->
              let state, game, _ = withOpenSituation ()

              let boys =
                  GameState.getUserSquad game |> List.filter (Prospects.isOf game.UserClubId)

              let signed, leaving = boys[0].Id, boys[1].Id

              let rich =
                  { game with
                      Clubs =
                          game.Clubs
                          |> Map.change
                              game.UserClubId
                              (Option.map (fun c ->
                                  { c with
                                      Finance =
                                          { c.Finance with
                                              WageBudget = Money.ofDecimal 900_000_000m } })) }

              let send msg state =
                  AppState.update (AcademyMsg msg) state |> fst

              let gameOf (state: State) =
                  match state.Mode with
                  | InGame(gs, _) -> gs
                  | other -> failtestf "expected the career to stay in game, got %A" other

              let start =
                  { state with
                      Mode = InGame(rich, managerEmployment rich) }

              let afterSigning = send (AcademyMsg.Promote signed) start
              Expect.isSome (Player.contractOf (gameOf afterSigning).Players[signed]) "he has a contract"

              let asked = send (AcademyMsg.ConsiderRelease(Some leaving)) afterSigning
              Expect.equal asked.ProspectToRelease (Some leaving) "the page asks first"

              Expect.isTrue
                  (Prospects.isOf game.UserClubId (gameOf asked).Players[leaving])
                  "nothing happens while it asks"

              let gone = send (AcademyMsg.Release leaving) asked
              Expect.equal (gameOf gone).Players[leaving].Affiliation FreeAgent "he left"
              Expect.isNone gone.ProspectToRelease "and the question is closed"

              let again = send (AcademyMsg.Promote signed) gone
              Expect.isGreaterThan again.Notifications.Length gone.Notifications.Length "a refusal is explained"

          testCase "an answer the club cannot pay for is explained and stays open"
          <| fun _ ->
              let state, game, situation = withOpenSituation ()
              let pid = (GameState.getUserSquad game |> List.head).Id
              let kind = SituationKind.HomesickForeigner pid

              let broke =
                  { game with
                      Situations =
                          [ { situation with
                                Kind = kind
                                Options = SituationRules.optionsFor kind } ]
                      Clubs =
                          game.Clubs
                          |> Map.change
                              game.UserClubId
                              (Option.map (fun c ->
                                  { c with
                                      Finance = { c.Finance with Cash = Money.zero } })) }

              let next, _ =
                  AppState.update
                      (InboxMsg(AnswerSituation(situation.Id, SituationChoice.PayForSettling)))
                      { state with
                          Mode = InGame(broke, managerEmployment broke) }

              match next.Mode with
              | InGame(after, _) ->
                  Expect.isTrue (SituationRules.isOpen after.Situations.Head) "another answer can still be given"

                  Expect.equal
                      next.Notifications.Head.Body
                      (SituationText.refusal SituationRefusal.NotEnoughMoney)
                      "and the reason is the money"
              | other -> failtestf "expected the career to stay in game, got %A" other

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
