namespace FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.World.Pulse

/// A demo career a few seasons in with its people: open promises, players with a past, an answer that came back and
/// the press telling it. `--shots-people <kind>` leaves a decision of that kind open in the inbox, so each question
/// and what is known of its answers can be looked at.
module PeopleDemo =

    let private engine = WorldEngineConfig.defaults

    let private kindsOf (gs: GameState) : (string * SituationKind) list =
        let squad = GameState.getUserSquad gs |> PlayerStories.bySkill
        let at i = squad[i].Id

        let youth =
            GameState.getSquad gs.UserClubId gs |> List.minBy (Player.age gs.CurrentDate)

        let rival =
            gs.Clubs.Values
            |> Seq.filter (fun c -> c.Id <> gs.UserClubId && c.Kind = ClubKind.Professional)
            |> Seq.maxBy (fun c -> c.Reputation, c.Id)

        let soon = gs.CurrentDate.AddDays 5.0

        [ "wage", SituationKind.WageDemand(at 5)
          "leave", SituationKind.FamilyLeave(at 7)
          "tip", SituationKind.JournalistTip(rival.Id, soon)
          "board", SituationKind.BoardOffer gs.UserClubId
          "youth", SituationKind.YouthPlea youth.Id
          "minutes", SituationKind.PlayingTimeDemand(at 12)
          "star", SituationKind.StarWantsMove(at 0, rival.Id)
          "called", SituationKind.MovePromiseCalled(at 0, rival.Id)
          "quarrel", SituationKind.TeammatesFallOut(at 2, at 4)
          "idol", SituationKind.IdolFarewell(at 6)
          "homesick", SituationKind.HomesickForeigner(at 8)
          "mentor", SituationKind.VeteranMentor(at 3, youth.Id)
          "want", SituationKind.SupportersWant(at 13)
          "against", SituationKind.SupportersAgainst(at 9)
          "sale", SituationKind.BoardNeedsSale(gs.UserClubId, at 4)
          "derby", SituationKind.RivalTalks(rival.Id, soon)
          "trial", SituationKind.TrialRequest(at 10)
          "staff", SituationKind.StaffRequest(at 11)
          "split", SituationKind.DressingRoomSplit [ at 0; at 1; at 2 ]
          "stay", SituationKind.ContractTalks gs.UserClubId
          "rest", SituationKind.ClubWantsRest(at 0, rival.Id)
          "callup", SituationKind.AsksForCallUp(at 3)
          "country", SituationKind.CountryWants youth.Id ]

    let names (gs: GameState) = kindsOf gs |> List.map fst

    let private raise' (kind: SituationKind) (created: DateTime) (gs: GameState) : Situation * GameState =
        let messageId, gs =
            GameState.postInboxMessage
                (Inbox.create created InboxContent.Decision InboxMessageCategory.Situation true)
                gs

        let id, gs = GameState.nextSituationId gs

        let situation =
            { Id = id
              Kind = kind
              Season = gs.Season
              Created = created
              Expires = created.AddDays(float engine.Situations.ExpiryDays)
              MessageId = messageId
              Options = SituationRules.optionsFor kind
              Default = SituationRules.defaultFor kind
              Resolved = None
              ResolvedOn = None
              FollowUp = None }

        situation,
        { gs with
            Situations = situation :: gs.Situations }

    /// The manager after a few seasons: things he did, on their dates, and what the record makes of them. The name
    /// "unemployed" as the open decision takes his club away, so the job offers can be looked at.
    let private career (gs: GameState) : GameState =
        let today = gs.CurrentDate
        let config = engine.Character
        let squad = GameState.getUserSquad gs |> PlayerStories.bySkill
        let ago (years: float) = today.AddDays(-365.0 * years)

        let bigger =
            gs.Clubs.Values
            |> Seq.filter (fun c -> c.Id <> gs.UserClubId && c.Kind = ClubKind.Professional)
            |> Seq.sortByDescending (fun c -> c.Reputation, c.Id)
            |> Seq.truncate 6
            |> List.ofSeq

        let deeds =
            [ for i in 0..15 ->
                  2.8 - 0.17 * float i, ManagerDeedKind.DebutOfYoungster squad[squad.Length - 1 - i % 12].Id
              for i, club in List.indexed bigger -> 2.5 - 0.4 * float i, ManagerDeedKind.BeatStronger club.Id
              for i in 0..13 ->
                  2.6 - 0.18 * float i,
                  ManagerDeedKind.HandledPeople(
                      if i % 2 = 0 then
                          SituationKind.PlayingTimeDemand squad[i].Id
                      else
                          SituationKind.TeammatesFallOut(squad[i].Id, squad[i + 1].Id)
                  )
              yield 0.6, ManagerDeedKind.SoldWell(squad[3].Id, 18_500_000m<eur>)
              yield 0.5, ManagerDeedKind.SigningGrew squad[4].Id ]
            |> List.sortByDescending fst

        let taught =
            deeds
            |> List.fold (fun state (years, deed) -> ManagerAbilities.learn config (ago years) deed state) gs

        let met: Map<StaffId, RivalRecord> =
            [ for i, club in List.indexed bigger do
                  match GameState.headCoach club.Id gs with
                  | Some coach ->
                      coach.Id,
                      { Played = 6 - i / 2
                        Won = 1 + i % 3
                        Drawn = 1
                        Lost = 4 - i / 2 - i % 3 |> max 0
                        GoalsFor = 6
                        GoalsAgainst = 8
                        LastMargin = 1
                        LastMet = ago 0.1 }
                  | None -> () ]
            |> Map.ofList

        let known =
            match GameState.userManager taught with
            | Some user ->
                taught
                |> GameState.updateStaff
                    { user with
                        Mind = { user.Mind with Rivals = met } }
            | None -> taught

        let shaped =
            { known with
                Manager =
                    { known.Manager with
                        Shapes =
                            [ { Season = gs.Season
                                Matches = Map.ofList [ F433, 74; F442, 4 ] } ] } }

        let home = gs.Clubs[gs.UserClubId].Nationality

        let struct (reviewed, _, _) =
            shaped
            |> ProjectStories.ensureProject engine.Economy engine.Rivalry
            |> ManagerStanding.move config home 900
            |> ManagerTraits.review config

        CareerGoals.daily config WorldPulseConfig.defaults true [] reviewed

    /// The career with its people. An unknown kind leaves the first of the list open.
    let furnish (openKind: string) (gs: GameState) : GameState =
        let kinds = kindsOf gs

        let kind name =
            kinds |> List.find (fst >> (=) name) |> snd

        let today = gs.CurrentDate

        let answered name choice (state: GameState) =
            let situation, state = raise' (kind name) (today.AddDays -3.0) state

            Situations.answer engine WorldPulseConfig.defaults situation.Id choice state
            |> Result.defaultValue state

        let remember (years: float) memory player state =
            ManagerTrust.remember engine.Memory (today.AddDays(-365.0 * years)) memory player state

        let squad = GameState.getUserSquad gs
        let first = squad.Head.Id

        let former =
            gs.Players.Values
            |> Seq.filter (fun p -> (Player.contractOf p).IsSome && Player.clubOf p <> Some gs.UserClubId)
            |> Seq.maxBy (fun p -> p.CurrentSkill, p.Id)

        let history (state: GameState) =
            state
            |> remember 6.0 ManagerMemoryKind.GaveDebut first
            |> remember 3.2 ManagerMemoryKind.TrophyTogether first
            |> remember 1.1 ManagerMemoryKind.RefusedLeave first
            |> remember 0.4 ManagerMemoryKind.PromiseKept first
            |> remember 4.0 ManagerMemoryKind.LetGoForFree former.Id

        let withPromises =
            gs
            |> career
            |> history
            |> answered "minutes" SituationChoice.PromisePlayingTime
            |> answered "star" SituationChoice.PromiseMoveNextSummer
            |> answered "wage" SituationChoice.PromiseNextSummer
            |> answered "sale" SituationChoice.AskForTime

        let memory = ManagerTrust.memoriesOf withPromises former.Id |> List.head

        let playsFor = Player.clubOf former |> Option.defaultValue gs.UserClubId
        let newsId, withPromises = GameState.nextNewsId withPromises

        let told =
            { withPromises with
                News =
                    { Id = newsId
                      Date = today
                      Kind = NewsKind.SettlesScore(former.Id, playsFor, true, true, memory)
                      Importance = NewsImportance.Headline
                      Scope = NewsScope.UserClub
                      Clubs = [ playsFor; gs.UserClubId ]
                      Players = [ former.Id ] }
                    :: withPromises.News }
            |> GameState.addInboxMessage (
                Inbox.create
                    today
                    (InboxContent.SituationOutcome(
                        kind "quarrel",
                        SituationChoice.SitThemDown,
                        today.AddDays -35.0,
                        SituationResult.WentWell
                    ))
                    InboxMessageCategory.Situation
                    false
            )

        let asked =
            kinds
            |> List.tryFind (fst >> (=) openKind)
            |> Option.defaultValue kinds.Head
            |> snd

        if openKind = "unemployed" then
            Career.resign today gs.UserStaffId told
            |> JobMarket.refresh engine.Character WorldPulseConfig.defaults true today
        else
            raise' asked today told |> snd
