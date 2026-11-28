namespace FootballEngine.Domain

open FootballEngine
open System

module WorldNews =

    let private clubName (state: GameState) clubId =
        state.Clubs
        |> Map.tryFind clubId
        |> Option.map _.Name
        |> Option.defaultValue $"Club {ClubId.value clubId}"

    let private message date subject body =
        Inbox.create date "Competition desk" subject body InboxMessageCategory.BoardUpdate false

    /// Only the user's own club reaches the inbox; every other title, promotion or relegation is news (SeasonCeremony).
    /// Every text contains the season and entity IDs so it can be traced back to the record.
    let deriveSeasonMessages (state: GameState) (record: SeasonRecord) : InboxMessage list =
        let titleMessages =
            record.Winners
            |> List.filter (fun (_, clubId) -> clubId = state.UserClubId)
            |> List.choose (fun (competitionId, clubId) ->
                state.Competitions
                |> Map.tryFind competitionId
                |> Option.map (fun comp ->
                    message
                        record.CompletedOn
                        $"{comp.Name}: campeón"
                        $"Temporada {record.Season}: {clubName state clubId} (club:{ClubId.value clubId}) ganó {comp.Name} (competición:{CompetitionId.value competitionId})."))

        let movementMessages =
            [ yield!
                  record.Promoted
                  |> List.filter (fun id -> id = state.UserClubId)
                  |> List.map (fun id ->
                      message
                          record.CompletedOn
                          "Ascenso confirmado"
                          $"Temporada {record.Season}: {clubName state id} (club:{ClubId.value id}) ascendió según la clasificación final.")
              yield!
                  record.Relegated
                  |> List.filter (fun id -> id = state.UserClubId)
                  |> List.map (fun id ->
                      message
                          record.CompletedOn
                          "Descenso confirmado"
                          $"Temporada {record.Season}: {clubName state id} (club:{ClubId.value id}) descendió según la clasificación final.") ]

        titleMessages @ movementMessages

    let publishSeasonMessages (state: GameState) (record: SeasonRecord) : GameState =
        deriveSeasonMessages state record
        |> List.fold (fun acc msg -> GameState.addInboxMessage msg acc) state
