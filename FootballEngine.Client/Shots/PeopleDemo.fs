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
          "split", SituationKind.DressingRoomSplit [ at 0; at 1; at 2 ] ]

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

        raise' asked today told |> snd
