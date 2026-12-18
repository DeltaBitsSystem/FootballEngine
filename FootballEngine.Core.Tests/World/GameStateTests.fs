namespace FootballEngine.Core.Tests.World

open FootballEngine

open Expecto
open FootballEngine.Domain

module GameStateTests =

    let private world = lazy (WorldGenerationTests.generate 0xA11UL [])

    let private fresh () : GameState =
        { world.Value with
            Ids = IdCounters.initial }

    /// One allocator per entity kind, each with the counter it advances, so every kind is held to the same contract.
    let private kinds: (string * (GameState -> int * GameState) * (GameState -> int)) list =
        [ "message", (fun gs -> GameState.nextMessageId gs |> fun (id, next) -> MessageId.value id, next), _.Ids.Message
          "negotiation",
          (fun gs -> GameState.nextNegotiationId gs |> fun (id, next) -> NegotiationId.value id, next),
          _.Ids.Negotiation
          "news", (fun gs -> GameState.nextNewsId gs |> fun (id, next) -> NewsId.value id, next), _.Ids.News
          "job offer",
          (fun gs -> GameState.nextJobOfferId gs |> fun (id, next) -> JobOfferId.value id, next),
          _.Ids.JobOffer
          "situation",
          (fun gs -> GameState.nextSituationId gs |> fun (id, next) -> SituationId.value id, next),
          _.Ids.Situation ]

    let private allocationTests =
        [ for name, allocate, counter in kinds ->
              testCase $"{name} ids are sequential from one and unique across allocations"
              <| fun _ ->
                  let gs = fresh ()
                  let first, afterFirst = allocate gs
                  let second, afterSecond = allocate afterFirst
                  Expect.equal first 1 "the first id is 1"
                  Expect.equal second 2 "the second id follows"
                  Expect.equal (counter afterSecond) 3 "the counter points at the next free id"

                  let untouched = { afterSecond with Ids = gs.Ids }
                  Expect.equal untouched gs "allocating changes the counters and nothing else" ]

    let private idTests =
        testList
            "ids"
            (allocationTests
             @ [ testCase "allocating one kind leaves the other counters alone"
                 <| fun _ ->
                     let _, next = GameState.nextNewsId (fresh ())
                     Expect.equal next.Ids { IdCounters.initial with News = 2 } "only the news counter moved"

                 testCase "inbox messages take consecutive ids and the posted id is the stored one"
                 <| fun _ ->
                     let gs = fresh ()

                     let message =
                         Inbox.create gs.CurrentDate InboxContent.BoardConcern InboxMessageCategory.BoardUpdate false

                     let firstId, afterFirst = GameState.postInboxMessage message gs
                     let afterSecond = GameState.addInboxMessage message afterFirst

                     Expect.equal firstId (MessageId 1) "the first message is 1"

                     Expect.equal
                         (afterSecond.Inbox |> List.map _.Id)
                         [ MessageId 2; MessageId 1 ]
                         "newest first, no reuse"

                     Expect.equal afterSecond.Ids.Message 3 "the counter moved past both" ])

    let private lineupTests =
        let sheetOf (clubId: ClubId) (gs: GameState) : Lineup =
            let current = (GameState.getLineup clubId gs).Value
            { current with Formation = F433 }

        let sheetFor (gs: GameState) : Lineup = sheetOf gs.UserClubId gs

        let withoutHeadCoach (clubId: ClubId) (gs: GameState) : GameState =
            let coach = (GameState.headCoach clubId gs).Value
            GameState.updateStaff { coach with Contract = None } gs

        testList
            "lineup"
            [ testCase "setLineup stores the sheet on the club and getLineup returns it"
              <| fun _ ->
                  let gs = fresh ()
                  let sheet = sheetFor gs
                  let after = GameState.setLineup gs.UserClubId (Some sheet) gs

                  Expect.equal (GameState.getLineup gs.UserClubId after) (Some sheet) "read back"
                  Expect.equal after.Clubs[gs.UserClubId].TeamSheet (Some sheet) "it lives on the club"
                  Expect.equal after.Staff gs.Staff "no coach carries it"

                  let cleared = GameState.setLineup gs.UserClubId None after
                  Expect.isNone (GameState.getLineup gs.UserClubId cleared) "None clears it"

              testCase "updateLineup edits the club's sheet"
              <| fun _ ->
                  let gs = fresh ()

                  let after =
                      GameState.updateLineup gs.UserClubId (Option.map (fun l -> { l with Formation = F433 })) gs

                  Expect.equal (GameState.getLineup gs.UserClubId after |> Option.map _.Formation) (Some F433) "edited"

              testCase "a club without a head coach has no lineup and ignores setLineup"
              <| fun _ ->
                  let start = fresh ()

                  // The user's club also seats the user's own manager as a head coach, so another club is used.
                  let club = start.Clubs.Keys |> Seq.find (fun id -> id <> start.UserClubId)
                  let sheet = sheetOf club start
                  let gs = withoutHeadCoach club start
                  Expect.isSome gs.Clubs[club].TeamSheet "the club still holds the old sheet"
                  Expect.isNone (GameState.getLineup club gs) "but nobody is there to field it"
                  Expect.equal (GameState.setLineup club (Some sheet) gs) gs "the call changes nothing"

              testCase "setLineup on one club leaves every other club's sheet alone"
              <| fun _ ->
                  let gs = fresh ()
                  let after = GameState.setLineup gs.UserClubId (Some(sheetFor gs)) gs

                  let others (state: GameState) =
                      state.Clubs |> Map.remove gs.UserClubId |> Map.map (fun _ c -> c.TeamSheet)

                  Expect.equal (others after) (others gs) "other sheets are unchanged" ]

    let tests = testList "GameState" [ idTests; lineupTests ]
