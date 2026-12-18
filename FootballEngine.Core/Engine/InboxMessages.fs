namespace FootballEngine

open System
open FootballEngine.Domain

module InboxMessages =

    let private weeksOut (date: DateTime) (until: DateTime) =
        max 1 (int (until - date).TotalDays / 7)

    let generateWeeklyDevelopmentMessages
        (date: DateTime)
        (players: Player list)
        (prevSkills: Map<PlayerId, int>)
        (prevStatus: Map<PlayerId, PlayerStatus>)
        : InboxMessage list =
        let improved =
            players
            |> List.choose (fun p ->
                match p.Affiliation with
                | Contracted _ ->
                    match prevSkills.TryFind p.Id with
                    | Some prevSkill when p.CurrentSkill > prevSkill -> Some(p.Id, p.CurrentSkill - prevSkill)
                    | _ -> None
                | _ -> None)

        let newInjuries =
            players
            |> List.choose (fun p ->
                match p.Status with
                | Injured(severity, until) ->
                    match prevStatus.TryFind p.Id with
                    | Some(Injured _) -> None
                    | _ -> Some(p.Id, severity, weeksOut date until)
                | _ -> None)

        [ if not improved.IsEmpty || not newInjuries.IsEmpty then
              yield
                  Inbox.create
                      date
                      (InboxContent.TrainingWeek(improved, newInjuries))
                      InboxMessageCategory.Development
                      false ]

    let generateSeasonStartMessage (date: DateTime) (season: int) : InboxMessage =
        Inbox.create date (InboxContent.SeasonStart season) InboxMessageCategory.BoardUpdate false

    let generateInjuryMessage (date: DateTime) (player: Player) : InboxMessage option =
        match player.Status with
        | Injured(severity, until) ->
            Some(
                Inbox.create
                    date
                    (InboxContent.Injury(player.Id, severity, weeksOut date until))
                    InboxMessageCategory.InjuryMessage
                    true
            )
        | _ -> None
