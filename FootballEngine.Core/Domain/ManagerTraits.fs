namespace FootballEngine.Domain

open System
open FootballEngine

/// The time the user's manager spent at one club.
type ManagerStint =
    { Club: ClubId
      From: DateTime
      Until: DateTime option }

/// What the record says about one trait: the figure that earns it, the figure asked for, and whether it is enough to
/// earn the trait or, for a manager who has it, to keep it.
type TraitReading =
    {
        Trait: ManagerTrait
        Have: int
        Need: int
        /// The figure that speaks against it, where there is one: promises broken by a man of his word.
        Against: int
        Earns: bool
        Keeps: bool
    }

/// What the user's manager is known for. Every trait is read from the record of the career (his memories, his clubs,
/// his transfers, his deeds), so none can say something the record does not.
module ManagerTraits =

    let all =
        [ ManagerTrait.TrustsYoungsters
          ManagerTrait.KeepsHisWord
          ManagerTrait.BreaksHisWord
          ManagerTrait.GiantKiller
          ManagerTrait.BigSpender
          ManagerTrait.Firefighter
          ManagerTrait.Loyal
          ManagerTrait.Wanderer
          ManagerTrait.OneIdea
          ManagerTrait.Reinventor
          ManagerTrait.Winner ]

    let has (gs: GameState) (who: ManagerTrait) : bool = gs.Manager.Traits.ContainsKey who

    /// What the manager's traits add together to one channel, within TraitEffectMax either way.
    let pull (config: ManagerCharacterConfig) (channel: TraitChannel) (gs: GameState) : float =
        if gs.Manager.Traits.IsEmpty then
            0.0
        else
            config.TraitEffects
            |> List.sumBy (fun e ->
                if e.Channel = channel && has gs e.Trait then
                    e.Value
                else
                    0.0)
            |> max -config.TraitEffectMax
            |> min config.TraitEffectMax

    /// A plain figure as the channel leaves it. A share can empty the figure but never turn its sign.
    let scaled (config: ManagerCharacterConfig) (channel: TraitChannel) (gs: GameState) (plain: float) : float =
        plain * max 0.0 (1.0 + pull config channel gs)

    // ---- the record ----------------------------------------------------------------------------------------

    /// Every club he has run, oldest first. The club the career started at has no contract event of its own; its
    /// project says when it began.
    let stints (gs: GameState) : ManagerStint list =
        let began =
            match List.tryLast gs.Chronicle.Past, gs.Chronicle.Project with
            | Some first, _ -> DateTime(first.From, 7, 1)
            | None, Some project -> project.Started
            | None, None -> gs.CurrentDate

        let closed, open' =
            gs.CareerHistory
            |> List.rev
            |> List.fold
                (fun (closed, current: (ClubId * DateTime) option) event ->
                    let left (on: DateTime) (club: ClubId) =
                        let from =
                            match current with
                            | Some(at, from) when at = club -> from
                            | _ -> began

                        { Club = club
                          From = min from on
                          Until = Some on }
                        :: closed,
                        None

                    match event with
                    | ManagerHired(on, club) -> closed, Some(club, on)
                    | ManagerDismissed(on, club, _)
                    | ManagerResigned(on, club)
                    | ManagerContractEnded(on, club) -> left on club
                    | ObjectiveReviewed _ -> closed, current)
                ([], None)

        let current =
            match open', GameState.managedClub gs with
            | Some(club, from), Some now when club = now ->
                [ { Club = club
                    From = from
                    Until = None } ]
            | None, Some now when closed.IsEmpty ->
                [ { Club = now
                    From = began
                    Until = None } ]
            | _ -> []

        List.rev closed @ current

    let private yearsBack (gs: GameState) (years: int) = gs.CurrentDate.Date.AddYears(-years)

    let private deedsSince (gs: GameState) (years: int) (wanted: ManagerDeedKind -> bool) : int =
        let since = yearsBack gs years

        gs.Manager.Deeds
        |> List.filter (fun d -> d.Date.Date > since && wanted d.Kind)
        |> List.length

    /// Promises kept and broken lately, as the players he made them to remember them.
    let private promises (config: ManagerCharacterConfig) (gs: GameState) : struct (int * int) =
        let since = yearsBack gs config.TraitYears

        let count kind =
            gs.ManagerMemories.Values
            |> Seq.sumBy (fun memories ->
                memories
                |> List.filter (fun m -> m.Kind = kind && m.Date.Date > since)
                |> List.length)

        struct (count ManagerMemoryKind.PromiseKept, count ManagerMemoryKind.PromiseBroken)

    /// Fees his clubs paid while he ran them, this season and the last, which is what the market keeps.
    let private feesPaid (gs: GameState) : Money =
        let mine = stints gs

        gs.Market.Completed
        |> List.filter (fun t ->
            mine
            |> List.exists (fun s ->
                s.Club = t.To
                && t.Date.Date >= s.From.Date
                && s.Until |> Option.forall (fun until -> t.Date.Date <= until.Date)))
        |> List.sumBy _.Fee

    let private rescues (config: ManagerCharacterConfig) (gs: GameState) : int =
        let near (places: int option) =
            places |> Option.exists (fun p -> p <= config.RescuePlaces)

        let now =
            gs.Chronicle.Project
            |> Option.filter (Chronicle.rescuedFrom >> near)
            |> Option.toList
            |> List.length

        gs.Chronicle.Past
        |> List.filter (fun p -> near p.RescuedFrom && p.Until > gs.Season - config.RescueYears)
        |> List.length
        |> (+) now

    let private trophies (config: ManagerCharacterConfig) (gs: GameState) : int =
        let since = gs.Season - config.WinnerYears

        let now =
            gs.Chronicle.Project
            |> Option.map (fun project ->
                project.Moments
                |> List.filter (fun m ->
                    m.Season > since
                    && match m.Kind with
                       | MomentKind.Trophy _ -> true
                       | _ -> false)
                |> List.length)
            |> Option.defaultValue 0

        gs.Chronicle.Past
        |> List.filter (fun p -> p.Until > since)
        |> List.sumBy _.Trophies.Length
        |> (+) now

    /// Matches in each shape over the seasons a trait looks at, most used first.
    let shapes (config: ManagerCharacterConfig) (gs: GameState) : (Formation * int) list =
        gs.Manager.Shapes
        |> List.filter (fun s -> s.Season > gs.Season - config.TraitYears)
        |> List.collect (fun s -> Map.toList s.Matches)
        |> List.groupBy fst
        |> List.map (fun (shape, found) -> shape, found |> List.sumBy snd)
        |> List.sortBy (fun (shape, count) -> -count, string shape)

    // ---- the readings --------------------------------------------------------------------------------------

    /// The plain rule: enough of one thing earns it, and TraitKeepShare of that keeps it.
    let private counted (config: ManagerCharacterConfig) (who: ManagerTrait) (have: int) (need: int) : TraitReading =
        { Trait = who
          Have = have
          Need = need
          Against = 0
          Earns = have >= need
          Keeps = float have >= config.TraitKeepShare * float need }

    /// The oldest season leaves the count each summer, so a manager who has the name needs fewer matches to keep it.
    let private enoughToKeep (config: ManagerCharacterConfig) (matches: int) : bool =
        float matches >= config.TraitKeepShare * float config.ShapeMatches

    let private percent (share: float) = int (Math.Round(100.0 * share))

    let read (config: ManagerCharacterConfig) (gs: GameState) (who: ManagerTrait) : TraitReading =
        match who with
        | ManagerTrait.TrustsYoungsters ->
            let debuts =
                deedsSince gs config.TraitYears (function
                    | ManagerDeedKind.DebutOfYoungster _ -> true
                    | _ -> false)

            counted config who debuts config.YoungsterDebuts
        | ManagerTrait.GiantKiller ->
            let wins =
                deedsSince gs config.TraitYears (function
                    | ManagerDeedKind.BeatStronger _ -> true
                    | _ -> false)

            counted config who wins config.GiantWins
        | ManagerTrait.KeepsHisWord ->
            let struct (kept, broken) = promises config gs
            let plain = counted config who kept config.WordPromises

            { plain with
                Against = broken
                Earns = plain.Earns && float broken <= config.WordBrokenShare * float kept
                // One more broken promise is forgiven to a man who already has the name.
                Keeps =
                    plain.Keeps
                    && float broken <= config.WordBrokenShare / config.TraitKeepShare * float kept }
        | ManagerTrait.BreaksHisWord ->
            let struct (kept, broken) = promises config gs
            let plain = counted config who broken config.WordPromises

            { plain with
                Against = kept
                Earns =
                    plain.Earns
                    && float broken > config.WordBrokenShare / config.TraitKeepShare * float kept
                Keeps = plain.Keeps && float broken > config.WordBrokenShare * float kept }
        | ManagerTrait.BigSpender ->
            let budget =
                gs.Clubs
                |> Map.tryFind gs.UserClubId
                |> Option.map (fun c -> Money.toFloat c.Finance.WageBudget)
                |> Option.defaultValue 0.0

            let share =
                if budget <= 0.0 then
                    0.0
                else
                    Money.toFloat (feesPaid gs) / budget

            let plain = counted config who (percent share) (percent config.SpenderWageBudgets)

            // The market forgets a season the day the next one starts, before he has had a summer to spend in.
            let summerOpen =
                gs.CurrentDate.Date < DateTime(gs.Season, 7, 1).AddDays(float config.SpenderSummerDays)

            { plain with
                Keeps = plain.Keeps || summerOpen }
        | ManagerTrait.Firefighter -> counted config who (rescues config gs) config.Rescues
        | ManagerTrait.Loyal ->
            let years =
                stints gs
                |> List.tryFind (fun s -> s.Until.IsNone)
                |> Option.map (fun s -> int ((gs.CurrentDate - s.From).TotalDays / 365.25))
                |> Option.defaultValue 0

            // There is no half way: he is at the club or he left.
            { counted config who years config.LoyalYears with
                Keeps = years >= config.LoyalYears }
        | ManagerTrait.Wanderer ->
            let since = yearsBack gs config.WandererYears

            let taken =
                stints gs
                |> List.filter (fun s -> s.From.Date > since || s.Until |> Option.exists (fun until -> until > since))
                |> List.length

            counted config who taken config.WandererClubs
        | ManagerTrait.OneIdea ->
            let used = shapes config gs
            let total = used |> List.sumBy snd

            let share =
                match used with
                | (_, most) :: _ when total > 0 -> float most / float total
                | _ -> 0.0

            // What grows as the idea is given up is the share of the other shapes, so the margin is on that.
            let others = (1.0 - config.OneIdeaShare) / config.TraitKeepShare

            { Trait = who
              Have = percent share
              Need = percent config.OneIdeaShare
              Against = 0
              Earns = total >= config.ShapeMatches && share >= config.OneIdeaShare
              Keeps = enoughToKeep config total && 1.0 - share <= others }
        | ManagerTrait.Reinventor ->
            let used = shapes config gs
            let total = used |> List.sumBy snd

            let really =
                used
                |> List.filter (fun (_, count) -> float count >= config.ShapeUsedShare * float total)
                |> List.length

            let plain = counted config who really config.ReinventorShapes

            { plain with
                Earns = plain.Earns && total >= config.ShapeMatches
                Keeps = plain.Keeps && enoughToKeep config total }
        | ManagerTrait.Winner -> counted config who (trophies config gs) config.WinnerTrophies

    /// Brings the traits up to date with the record: what he has earned and what he no longer does, in a fixed order.
    let review
        (config: ManagerCharacterConfig)
        (gs: GameState)
        : struct (GameState * ManagerTrait list * ManagerTrait list) =
        let earned, lost =
            all
            |> List.fold
                (fun (earned, lost) who ->
                    let reading = read config gs who

                    match has gs who with
                    | true when not reading.Keeps -> earned, who :: lost
                    | false when reading.Earns -> who :: earned, lost
                    | _ -> earned, lost)
                ([], [])

        if earned.IsEmpty && lost.IsEmpty then
            struct (gs, [], [])
        else
            let kept =
                lost |> List.fold (fun traits who -> Map.remove who traits) gs.Manager.Traits

            let traits =
                earned |> List.fold (fun traits who -> Map.add who gs.CurrentDate traits) kept

            struct ({ gs with
                        Manager = { gs.Manager with Traits = traits } },
                    List.rev earned,
                    List.rev lost)
