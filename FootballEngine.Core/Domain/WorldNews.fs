namespace FootballEngine.Domain

open FootballEngine

module WorldNews =

    let private message date content =
        Inbox.create date content InboxMessageCategory.BoardUpdate false

    /// Only the user's own club reaches the inbox; every other title, promotion or relegation is news (SeasonCeremony).
    let deriveSeasonMessages (state: GameState) (record: SeasonRecord) : InboxMessage list =
        [ for competitionId, clubId in record.Winners do
              if clubId = state.UserClubId && state.Competitions.ContainsKey competitionId then
                  yield message record.CompletedOn (InboxContent.Title(competitionId, record.Season))
          for id in record.Promoted do
              if id = state.UserClubId then
                  yield message record.CompletedOn (InboxContent.Promotion(id, record.Season))
          for id in record.Relegated do
              if id = state.UserClubId then
                  yield message record.CompletedOn (InboxContent.Relegation(id, record.Season)) ]

    let publishSeasonMessages (state: GameState) (record: SeasonRecord) : GameState =
        deriveSeasonMessages state record
        |> List.fold (fun acc msg -> GameState.addInboxMessage msg acc) state
