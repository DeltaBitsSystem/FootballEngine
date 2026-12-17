namespace FootballEngine

open System.Globalization
open FootballEngine.AppTypes
open FootballEngine.Routing

/// The pure parts of the old CareerJourney view that the shell and the pages share: what the
/// primary action says and whether it can run. The visuals live in the Fenix screens.
module CareerJourneyText =

    let private tr key = Localization.resolve key []

    let private date (value: System.DateTime) =
        let culture =
            CultureInfo.GetCultureInfo(
                if Localization.active () = Locale.Es then
                    "es-AR"
                else
                    "en-GB"
            )

        value.ToString("ddd dd MMM", culture)

    let continueLabel (state: State) =
        match CareerFlow.continuation state with
        | CareerFlow.PrepareMatch _ -> tr TranslationKey.PrepareNextMatch
        | CareerFlow.ReturnToMatch(_, MatchPhase.Postmatch) -> tr TranslationKey.MatchPostMatch
        | CareerFlow.ReturnToMatch _ -> tr TranslationKey.MatchResume
        | CareerFlow.AdvanceDay tomorrow -> Localization.resolve TranslationKey.ContinueToDate [ "date", date tomorrow ]
        | CareerFlow.Working -> tr TranslationKey.JourneyWorking
        | CareerFlow.Unavailable -> tr TranslationKey.Continue

    let canContinue (state: State) =
        match CareerFlow.continuation state with
        | CareerFlow.Working
        | CareerFlow.Unavailable -> false
        | _ -> true
