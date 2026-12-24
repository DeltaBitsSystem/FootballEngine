namespace FootballEngine.Views

open Fenix.Dsl
open Fenix.Dsl.Props
open FootballEngine
open FootballEngine.Domain
open FootballEngine.Views.Ui

/// Whether the eleven can play and in what state it arrives: the same words on the day's page and before kickoff.
module LineupStatus =

    // The rest of the names are one click away on the tactics board.
    let private namesShown = 4

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private elevenLines (gs: GameState) : Element list =
        let tr key = Localization.resolve key []
        let readiness = CareerFlow.lineupReadiness gs
        let empty = max readiness.EmptySlots (11 - readiness.SlotCount)

        let warning (text: string) =
            Ui.body 13f Palette.warning text [ textWrap true; widthFill ]

        [ Ui.body
              16f
              (if readiness.IsReady then
                   Palette.textMain
               else
                   Palette.warning)
              (tr (
                  if readiness.IsReady then
                      TranslationKey.LineupReady
                  else
                      TranslationKey.LineupNeedsAttention
              ))
              []
          Ui.body
              13f
              Palette.textSub
              (Localization.resolve
                  TranslationKey.LineupCount
                  [ "count", string (readiness.SlotCount - readiness.EmptySlots) ])
              []
          if empty > 0 then
              warning (Localization.resolve TranslationKey.LineupEmpty [ "count", string empty ])
          if not readiness.UnavailableStarters.IsEmpty then
              warning (
                  Localization.resolve
                      TranslationKey.LineupUnavailable
                      [ "names", String.concat ", " readiness.UnavailableStarters ]
              )
          if readiness.HasDuplicates then
              warning (tr TranslationKey.LineupDuplicates)
          if not readiness.TiredStarters.IsEmpty then
              let names =
                  readiness.TiredStarters
                  |> List.truncate namesShown
                  |> List.map (fun (name, condition) -> $"{name} {condition}%%")
                  |> String.concat ", "

              warning (
                  Localization.resolve
                      TranslationKey.LineupTired
                      [ "count", string readiness.TiredStarters.Length; "names", names ]
              ) ]

    /// A national squad between windows has no eleven to review, so nothing is missing from it.
    let lines (gs: GameState) : Element list =
        match NationalSquad.managed gs with
        | Some(team, _) when team.Squad.IsEmpty ->
            [ Ui.body
                  14f
                  Palette.textSub
                  (es'
                      "Tu plantel se junta cuando abre la próxima fecha internacional. Mientras tanto, la lista es tuya."
                      "Your squad gathers when the next international window opens. Until then, the list is yours.")
                  [ textWrap true; widthFill ] ]
        | _ -> elevenLines gs
