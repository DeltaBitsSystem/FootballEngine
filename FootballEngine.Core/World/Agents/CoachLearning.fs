namespace FootballEngine.World.Agents

open FootballEngine
open FootballEngine.Core.Match
open FootballEngine.Domain

/// How ideas travel between coaches. At the season's end each one weighs what the meetings of the year say about every
/// way of playing against what his own country plays, and some change theirs. An idea that spreads meets its answer
/// more often, so its worth falls: fashions pass without a rule that ends them.
module CoachLearning =

    let private styles = Philosophy.all |> Array.ofList

    let private indexOf (p: Philosophy) = styles |> Array.findIndex ((=) p)

    let private benches (gs: GameState) =
        gs.Clubs.Values
        |> Seq.filter (fun club -> club.Kind = ClubKind.Professional)
        |> Seq.choose (fun club -> GameState.headCoach club.Id gs |> Option.map (fun coach -> club, coach))
        |> Array.ofSeq

    /// Goal difference per meeting of each style against each other over the last year, everywhere: every coach reads
    /// the same results. `StyleEvidencePrior` level meetings are assumed first, so one freak score teaches nothing.
    let private margins (cfg: RivalManagerConfig) (gs: GameState) (coaches: Staff[]) : float[,] =
        let goals = Array2D.zeroCreate<float> styles.Length styles.Length
        let met = Array2D.zeroCreate<float> styles.Length styles.Length
        let since = gs.CurrentDate.AddYears -1
        let byId = coaches |> Array.map (fun c -> c.Id, c) |> Map.ofArray

        for coach in coaches do
            let own = indexOf coach.Mind.Philosophy

            for KeyValue(rivalId, record) in coach.Mind.Rivals do
                match byId.TryFind rivalId with
                | Some rival when record.LastMet > since ->
                    let other = indexOf rival.Mind.Philosophy
                    goals[own, other] <- goals[own, other] + float record.LastMargin
                    met[own, other] <- met[own, other] + 1.0
                | _ -> ()

        Array2D.init styles.Length styles.Length (fun a b -> goals[a, b] / (met[a, b] + cfg.StyleEvidencePrior))

    /// Share of a country's coaches who play each style.
    let private shares (coaches: Staff[]) : float[] =
        let counts = Array.zeroCreate<float> styles.Length

        for coach in coaches do
            let i = indexOf coach.Mind.Philosophy
            counts[i] <- counts[i] + 1.0

        counts |> Array.map (fun n -> n / float (max 1 coaches.Length))

    /// The style this coach takes into the new season. A stubborn man keeps his whatever the table says; the worse he
    /// reads football, the more he misjudges what works.
    let private choose
        (cfg: RivalManagerConfig)
        (margins: float[,])
        (field: float[])
        (seed: uint64)
        (coach: Staff)
        : Philosophy =
        let mutable rng = Rng.ofSeed seed
        let blur = cfg.StyleJudgementNoise * (1.0 - ManagerMind.reading coach)

        let worth =
            styles
            |> Array.mapi (fun own _ ->
                let struct (noise, next) = Rng.normal 0.0 1.0 rng
                rng <- next

                (field
                 |> Array.mapi (fun rival share -> share * margins[own, rival])
                 |> Array.sum)
                + noise * blur)

        let struct (draw, _) = Rng.double rng
        let current = indexOf coach.Mind.Philosophy
        let best = worth |> Array.indexed |> Array.maxBy snd |> fst
        let gain = worth[best] - worth[current]

        let willing = float coach.Mental.Adaptability / 20.0 * ManagerMind.learning coach

        if best <> current && draw < min 1.0 (gain * cfg.StyleSwitchRate) * willing then
            styles[best]
        else
            coach.Mind.Philosophy

    /// Every head coach the user does not play as closes his year. One who changes his idea starts the season with it:
    /// his plan is rewritten, and the shape he used to insist on goes with the old one.
    let closeSeason (cfg: RivalManagerConfig) (gs: GameState) : GameState =
        let everyone = benches gs
        let margins = margins cfg gs (everyone |> Array.map snd)

        let fields =
            everyone
            |> Array.groupBy (fun (club, _) -> club.Nationality)
            |> Array.map (fun (country, sides) -> country, shares (sides |> Array.map snd))
            |> Map.ofArray

        let managed = GameState.managedClub gs

        (gs, everyone)
        ||> Array.fold (fun state (club, coach) ->
            if managed = Some club.Id then
                state
            else
                let seed =
                    MatchSeed.ofMatch (uint64 (int coach.Id)) (uint64 gs.Season) gs.ExecutionSeed

                let next = choose cfg margins fields[club.Nationality] seed coach

                if next = coach.Mind.Philosophy then
                    state
                else
                    let converted =
                        { coach with
                            Mind = { coach.Mind with Philosophy = next }
                            Attributes =
                                { coach.Attributes with
                                    Coaching =
                                        { coach.Attributes.Coaching with
                                            PreferredFormation = None } } }

                    let sheet =
                        club.TeamSheet
                        |> Option.map (fun lineup ->
                            { lineup with
                                Philosophy = next
                                Instructions = Philosophy.instructions next })

                    { GameState.updateStaff converted state with
                        Clubs = state.Clubs |> Map.add club.Id { club with TeamSheet = sheet } })
