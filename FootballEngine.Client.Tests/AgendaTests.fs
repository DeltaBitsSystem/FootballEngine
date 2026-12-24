module FootballEngine.Client.Tests.AgendaTests

open System
open Expecto
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Routing

/// A quiet career: nobody asks for anything, no contract is ending and the board is content.
let private quiet () =
    let gs = TransferOffersTests.career ()

    let players =
        gs.Players
        |> Map.map (fun _ p ->
            match p.Affiliation with
            | Contracted(club, contract) ->
                { p with
                    Affiliation =
                        Contracted(
                            club,
                            { contract with
                                ExpiryYear = gs.Season + 3 }
                        ) }
            | _ -> p)

    { gs with
        Inbox = []
        Situations = []
        PendingNegotiations = Map.empty
        Players = players
        Clubs =
            gs.Clubs
            |> Map.change gs.UserClubId (Option.map (fun c -> { c with BoardConfidence = 80 })) }

let private tell content (gs: GameState) =
    GameState.addInboxMessage (Inbox.create gs.CurrentDate content InboxMessageCategory.Transfer true) gs

let private rivalOf (gs: GameState) =
    gs.Clubs.Values |> Seq.find (fun c -> c.Id <> gs.UserClubId) |> _.Id

let private beaten (days: float) (gs: GameState) =
    let player = GameState.getSquad (rivalOf gs) gs |> List.head
    tell (InboxContent.BidBeaten(rivalOf gs, player.Id, 1_000_000m<eur>, gs.CurrentDate.AddDays days)) gs

let private clausePaid (days: float) (gs: GameState) =
    let player = GameState.getSquad gs.UserClubId gs |> List.head
    tell (InboxContent.ClausePaid(rivalOf gs, player.Id, 1_000_000m<eur>, gs.CurrentDate.AddDays days)) gs

let private refused (gs: GameState) =
    let player = GameState.getSquad (rivalOf gs) gs |> List.head

    tell
        (InboxContent.TalksAnswer(
            rivalOf gs,
            player.Id,
            NegotiationStage.RejectedByClub(1_000_000m<eur>, ClubRefusal.FeeTooLow)
        ))
        gs

let private stateOf (gs: GameState) =
    { AppTypes.initialState () with
        Mode = InGame(gs, managerEmployment gs)
        IsProcessing = false }

let tests =
    testList
        "Agenda"
        [ testCase "a match just played is not the next one, though its result is still to be recorded"
          <| fun _ ->
              let gs = quiet ()

              match GameState.getUserNextFixture gs with
              | None -> failtest "the career has no fixtures"
              | Some(played, fixture) ->
                  match GameState.getUserFixtureAfter played gs with
                  | None -> failtest "the career has a single fixture"
                  | Some(next, after) ->
                      Expect.notEqual next played "another match"
                      Expect.isGreaterThanOrEqual after.ScheduledDate fixture.ScheduledDate "later on"

          testCase "every club's name can be read on its scarf"
          <| fun _ ->
              let gs = quiet ()

              for club in gs.Clubs.Values do
                  let ground, _, letters =
                      FootballEngine.Views.Ui.scarfColors (ClubIdentity.kitOf gs club.Id) 21f

                  Expect.isGreaterThanOrEqual (Fenix.Core.Contrast.ratio letters ground) 3.0 club.Name

          testCase "a quiet day has nothing on the list"
          <| fun _ -> Expect.isEmpty (Agenda.today (quiet ()) true) "nobody waits for him"

          testCase "what may cost a player comes before a chance that runs out sooner"
          <| fun _ ->
              let gs = quiet () |> beaten 1.0 |> clausePaid 3.0
              let matters = Agenda.today gs true
              Expect.equal (matters |> List.map _.Stakes) [ Stakes.APlayer; Stakes.AChance ] "worst to leave first"

          testCase "what runs out within days comes before something worse that has weeks"
          <| fun _ ->
              let gs = quiet () |> clausePaid 20.0 |> beaten 2.0

              Expect.equal
                  (Agenda.today gs true |> List.map _.Stakes)
                  [ Stakes.AChance; Stakes.APlayer ]
                  "the clock first"

          testCase "among equals the one that runs out sooner is first, and one without a date is last"
          <| fun _ ->
              let gs = quiet () |> refused |> beaten 5.0 |> beaten 2.0
              let day (offset: float) = Some(gs.CurrentDate.AddDays offset)
              Expect.equal (Agenda.today gs true |> List.map _.Due) [ day 2.0; day 5.0; None ] "by date"

          testCase "an answered message leaves the list"
          <| fun _ ->
              let gs = quiet () |> beaten 2.0

              let answered =
                  { gs with
                      Inbox = Inbox.markAsActionTaken gs.Inbox.Head.Id gs.Inbox }

              Expect.isEmpty (Agenda.today answered true) "done"

          testCase "an eleven with a hole matters when the match is close, and only then"
          <| fun _ ->
              let gs = quiet ()

              let kickoff =
                  match GameState.getUserNextFixture gs with
                  | Some(_, fixture) -> fixture.ScheduledDate.Date
                  | None -> failtest "the career should have a fixture"

              let on (days: float) =
                  { gs with
                      CurrentDate = kickoff.AddDays days }

              Expect.equal
                  (Agenda.today (on -1.0) false |> List.map _.Stakes)
                  [ Stakes.Everything ]
                  "the day before, first of all"

              Expect.isEmpty (Agenda.today (on -1.0) true) "nothing when it is complete"
              Expect.isEmpty (Agenda.today (on -10.0) false) "nor with ten days to go"

          testCase "a starter whose contract is ending is on the list while he would sign, and not once it is long"
          <| fun _ ->
              let gs = quiet ()

              let starter =
                  GameState.getLineup gs.UserClubId gs
                  |> Option.bind (fun l -> l.Slots |> List.tryPick _.PlayerId)
                  |> Option.defaultWith (fun () -> failtest "there should be a lineup")

              let ending =
                  { gs with
                      CurrentDate = DateTime(gs.Season + 1, 3, 1)
                      Players =
                          gs.Players
                          |> Map.change
                              starter
                              (Option.map (fun p ->
                                  match p.Affiliation with
                                  | Contracted(club, contract) ->
                                      { p with
                                          Affiliation = Contracted(club, { contract with ExpiryYear = gs.Season }) }
                                  | _ -> p)) }

              let withBudget budget =
                  { ending with
                      Clubs =
                          ending.Clubs
                          |> Map.change
                              gs.UserClubId
                              (Option.map (fun c ->
                                  { c with
                                      Finance = { c.Finance with WageBudget = budget } })) }

              let only budget =
                  match Agenda.today (withBudget budget) true with
                  | [ matter ] -> matter
                  | matters -> failtestf "one matter was expected, got %A" matters

              let affordable = only 900_000_000m<eur>
              Expect.equal affordable.Page (Route.Squad(SquadRoute.Detail starter)) "one click from renewing"

              Expect.notEqual
                  (only 0m<eur>).Otherwise
                  affordable.Otherwise
                  "and with no wage room it says what is in the way"

              Expect.isEmpty
                  (Agenda.today
                      { gs with
                          CurrentDate = ending.CurrentDate }
                      true)
                  "long contracts are no matter"

          testCase "an advance waits for what runs out tomorrow and not for what can wait"
          <| fun _ ->
              let goesOn (gs: GameState) =
                  let next, _ = AppState.update (SimMsg AdvanceToNextEvent) (stateOf gs)
                  next.IsProcessing

              Expect.isTrue (goesOn (quiet ())) "a quiet day"
              Expect.isTrue (goesOn (quiet () |> refused)) "a refusal has no date and stays on the list"
              Expect.isTrue (goesOn (quiet () |> clausePaid 3.0)) "days left"
              Expect.isFalse (goesOn (quiet () |> clausePaid 1.0)) "tomorrow it is too late"

          testCase "each last call is shown once, and going on from it lets it pass"
          <| fun _ ->
              // Runs a press of the button and the messages it asks for, up to the day it starts.
              let press (state: State) =
                  let next, command = AppState.update (SimMsg AdvanceToNextEvent) state

                  if next.IsProcessing then
                      next
                  else
                      let asked = ResizeArray<Msg>()
                      command |> List.iter (fun effect -> effect asked.Add)
                      asked |> Seq.fold (fun state msg -> AppState.update msg state |> fst) next

              let start = quiet () |> beaten 1.0 |> clausePaid 1.0 |> stateOf
              let first = press start
              let second = press first

              let shown =
                  [ first; second ]
                  |> List.map (fun state ->
                      match state.Navigation.Current with
                      | Route.Inbox(InboxRoute(Some id)) -> Some id
                      | _ -> None)

              Expect.isFalse second.IsProcessing "two messages, two stops"

              Expect.equal
                  shown
                  (Agenda.lastCalls (
                      match start.Mode with
                      | InGame(gs, _) -> gs
                      | _ -> quiet ()
                   )
                   |> List.map Some)
                  "both, the worse to lose first"

              Expect.isNone second.AdvanceTarget "nothing runs behind his back"
              Expect.isTrue (press second).IsProcessing "he has seen everything, so the day goes on" ]
