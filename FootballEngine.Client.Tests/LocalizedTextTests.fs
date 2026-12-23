module FootballEngine.Client.Tests.LocalizedTextTests

open System
open Expecto
open FSharp.Reflection
open FootballEngine
open FootballEngine.Domain

let private inLocale locale action =
    let before = Localization.active ()

    try
        Localization.setActive locale
        action ()
    finally
        Localization.setActive before

let private boardOffer () =
    let message =
        Inbox.create (DateTime(2026, 8, 15)) InboxContent.Decision InboxMessageCategory.Situation true

    let messageId, gs = GameState.postInboxMessage message NewsPageTests.emptyState
    let situationId, gs = GameState.nextSituationId gs

    let situation =
        { Id = situationId
          Kind = SituationKind.BoardOffer(ClubId 1)
          Season = 2026
          Created = gs.CurrentDate
          Expires = gs.CurrentDate.AddDays 7.0
          MessageId = messageId
          Options = SituationRules.optionsFor (SituationKind.BoardOffer(ClubId 1))
          Default = SituationRules.defaultFor (SituationKind.BoardOffer(ClubId 1))
          Resolved = None
          ResolvedOn = None
          FollowUp = None }

    let gs = { gs with Situations = [ situation ] }
    gs, gs.Inbox |> List.find (fun m -> m.Id = messageId)

/// One message of every kind, about a player and a club that exist in the fixture.
let private everyContent (player: PlayerId) (club: ClubId) (competition: CompetitionId) : InboxContent list =
    [ InboxContent.Injury(player, Moderate, 3)
      InboxContent.SeasonStart 2026
      InboxContent.TrainingWeek([ player, 2 ], [ player, Minor, 1 ])
      InboxContent.SeasonDevelopment(2026, [ player, 4 ])
      InboxContent.Title(competition, 2026)
      InboxContent.Promotion(club, 2026)
      InboxContent.ProjectMoment
          { Date = DateTime(2026, 9, 1)
            Season = 2026
            Club = club
            Kind = MomentKind.GiantSlain(ClubId 2) }
      InboxContent.StadiumOpened(club, StadiumWork.CloseCorners, 31000)
      InboxContent.SeasonChapter(club, 2026)
      InboxContent.Relegation(club, 2026)
      InboxContent.ScoutingReport(player, (60, 70), (70, 85), 64, true)
      InboxContent.JobOffer club
      InboxContent.NationalSquad club
      InboxContent.IncomingBid(club, player, Money.ofDecimal 1_200_000m)
      InboxContent.ContractRunningOut player
      InboxContent.TransferRequest player
      InboxContent.Retirement(player, 36)
      InboxContent.Award(AwardKind.TopScorer, Some player, None, competition)
      InboxContent.BoardConcern
      InboxContent.BoardUltimatum
      InboxContent.Dismissed
      InboxContent.SituationOutcome(
          SituationKind.WageDemand player,
          SituationChoice.PromiseNextSummer,
          DateTime(2026, 9, 1),
          SituationResult.WentBadly
      ) ]

/// One situation of every kind, about people and clubs that exist in the fixture.
let private everySituation (a: PlayerId) (b: PlayerId) (club: ClubId) : SituationKind list =
    let day = DateTime(2026, 9, 12)

    [ SituationKind.WageDemand a
      SituationKind.FamilyLeave a
      SituationKind.JournalistTip(club, day)
      SituationKind.BoardOffer club
      SituationKind.YouthPlea a
      SituationKind.PlayingTimeDemand a
      SituationKind.StarWantsMove(a, club)
      SituationKind.MovePromiseCalled(a, club)
      SituationKind.TeammatesFallOut(a, b)
      SituationKind.IdolFarewell a
      SituationKind.HomesickForeigner a
      SituationKind.VeteranMentor(a, b)
      SituationKind.SupportersWant a
      SituationKind.SupportersAgainst a
      SituationKind.BoardNeedsSale(club, a)
      SituationKind.RivalTalks(club, day)
      SituationKind.TrialRequest a
      SituationKind.StaffRequest a
      SituationKind.DressingRoomSplit [ a; b ] ]

/// The locale is process state, so these run one at a time.
let tests =
    testSequenced
    <| testList
        "Localized text"
        [ test "dates, ages, wages and feet read in Spanish in a Spanish career" {
              inLocale Locale.Es (fun () ->
                  let date = DateTime(2026, 8, 15)
                  Expect.isFalse ((Formatters.shortDate date).Contains "Aug") "the month is Spanish"
                  Expect.isFalse ((Formatters.dayDate date).Contains "Sat") "the weekday is Spanish"
                  Expect.equal (Formatters.years 26) "26 años" "an age"
                  Expect.isTrue ((Formatters.salary (Money.ofDecimal 64_000m)).EndsWith "/sem") "a weekly wage"
                  Expect.equal (Formatters.foot PreferredFoot.Right) "Diestro" "the strong foot")
          }

          test "the same values read in English in an English career" {
              inLocale Locale.En (fun () ->
                  let date = DateTime(2026, 8, 15)
                  Expect.stringContains (Formatters.shortDate date) "Aug" "the month is English"
                  Expect.equal (Formatters.years 26) "26y" "an age"
                  Expect.isTrue ((Formatters.salary (Money.ofDecimal 64_000m)).EndsWith "/wk") "a weekly wage")
          }

          test "a situation's inbox message reads in the career's language, not the words it was posted with" {
              let gs, message = boardOffer ()

              inLocale Locale.Es (fun () ->
                  let struct (sender, subject, body) = InboxText.text gs message
                  Expect.equal sender "Directiva" "the sender"
                  Expect.isFalse (subject.Contains "Board") "the subject is Spanish"
                  Expect.isFalse (body.Contains "board") "the body is Spanish")

              inLocale Locale.En (fun () ->
                  let struct (sender, _, _) = InboxText.text gs message
                  Expect.equal sender "Board" "the sender in English")
          }
          test "every decision, answer, known cost and ending is phrased in both languages, without a tuteo" {
              let gs = NewsPageTests.emptyState
              let kinds = everySituation (PlayerId 1) (PlayerId 2) (ClubId 1)

              Expect.equal
                  kinds.Length
                  (FSharpType.GetUnionCases typeof<SituationKind>).Length
                  "the list names every kind of decision"

              let tuteo =
                  System.Text.RegularExpressions.Regex(@"\b(tienes|puedes|quieres|eres|ti|prometiste tú|tú)\b")

              let bothWays (what: string) (read: unit -> string) =
                  let es = inLocale Locale.Es read
                  let en = inLocale Locale.En read
                  Expect.isNotEmpty (es.Trim()) $"{what} says something"
                  Expect.notEqual es en $"{what} is phrased twice"
                  Expect.isFalse (tuteo.IsMatch es) $"{what} speaks to the manager as vos: {es}"

              for kind in kinds do
                  bothWays $"{kind}" (fun () ->
                      let struct (subject, body) = SituationText.question gs kind
                      subject + body)

                  for option in SituationRules.optionsFor kind do
                      bothWays $"{option}" (fun () ->
                          let label = SituationText.choice option
                          // The answer buttons are 240 px wide; a longer label is cut on the smallest window.
                          Expect.isLessThanOrEqual label.Length 27 $"\"{label}\" fits its button"
                          label)

                      bothWays $"what is known of {option}" (fun () ->
                          SituationText.consequence WorldEngineConfig.defaults WorldPulseConfig.defaults gs kind option)

                      for result in [ SituationResult.WentWell; SituationResult.WentBadly ] do
                          bothWays $"{kind} after {option}" (fun () ->
                              let struct (subject, body) =
                                  SituationText.outcome gs kind option (DateTime(2026, 9, 1)) result

                              subject + body)
          }
          test "every act a player remembers is said to the manager and told of him, in both languages" {
              for case in FSharpType.GetUnionCases typeof<ManagerMemoryKind> do
                  let kind = FSharpValue.MakeUnion(case, [||]) :?> ManagerMemoryKind
                  let struct (toldEs, toldEn) = MemoryText.told kind
                  let saidEs = inLocale Locale.Es (fun () -> MemoryText.said kind)
                  Expect.notEqual toldEs toldEn $"{kind} in two languages"
                  Expect.isFalse (saidEs.ToLowerInvariant().Contains toldEs) $"{kind} is not said as it is told"
          }
          test "every message the world can post is phrased in both languages" {
              let gs = NewsPageTests.emptyState
              let player = PlayerId 1
              let club = ClubId 1
              let contents = everyContent player club (CompetitionId 1)

              let phrased =
                  contents
                  |> List.map (fun content -> (FSharpValue.GetUnionFields(content, typeof<InboxContent>) |> fst).Name)
                  |> Set.ofList

              let unphrased =
                  FSharpType.GetUnionCases typeof<InboxContent>
                  |> Array.map _.Name
                  |> Set.ofArray
                  |> Set.filter (fun name -> not (phrased.Contains name))

              Expect.equal
                  unphrased
                  (Set.ofList [ "Decision"; "Recorded" ])
                  "only the situation and stored text cases are left out"

              for content in contents do
                  let message =
                      Inbox.create gs.CurrentDate content InboxMessageCategory.BoardUpdate false

                  let es = inLocale Locale.Es (fun () -> InboxText.text gs message)
                  let en = inLocale Locale.En (fun () -> InboxText.text gs message)
                  let struct (esFrom, esSubject, esBody) = es
                  let struct (_, enSubject, enBody) = en
                  Expect.isNotEmpty esFrom $"{content} names a sender"
                  Expect.isNotEmpty esBody $"{content} has a body"

                  Expect.notEqual
                      (esSubject, esBody)
                      (enSubject, enBody)
                      $"{content} reads differently in each language"
          }

          test "every ledger account and cause is named in both languages" {
              for case in FSharpType.GetUnionCases typeof<LedgerItem> do
                  let item = FSharpValue.MakeUnion(case, [||]) :?> LedgerItem
                  let es = inLocale Locale.Es (fun () -> LedgerText.cause (LedgerCause.Paid item))
                  let en = inLocale Locale.En (fun () -> LedgerText.cause (LedgerCause.Paid item))
                  Expect.notEqual es en $"{item} is translated"

              let built = LedgerCause.Construction(Facility.Academy, 2)

              Expect.equal
                  (inLocale Locale.Es (fun () -> LedgerText.cause built))
                  "Obra: cantera, nivel 2"
                  "a construction line"
          } ]
