namespace FootballEngine.World.Supervisors

open System
open FootballEngine
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Pulse

/// Where what the manager knows about a player comes from.
[<RequireQualifiedAccess>]
type SightSource =
    /// His own player, watched in training every day.
    | OwnSquad
    /// A scout's report, with the confidence it was filed at.
    | Report of confidence: float
    /// Reputation and highlights only.
    | Hearsay

/// What the manager can tell about one player. The world keeps exact ratings; nobody in the game reads them.
type PlayerSight =
    {
        Player: Player
        Source: SightSource
        Skill: int * int
        /// None when nobody has judged how far he can go.
        Potential: (int * int) option
        AttributeHalfWidth: int
        Seed: uint64
        /// What players cost this season against their value (ClubPolicy.heat): everybody in the business knows it.
        Heat: float
    }

module PlayerSight =

    let isExact (range: int * int) = fst range = snd range

    let middle (range: int * int) = (fst range + snd range) / 2

    /// The error is drawn once per player from the career's seed: looking twice shows the same doubt, so opening
    /// the page again cannot average the truth out.
    let private around (seed: uint64) (truth: int) (half: int) (floor: int) (ceiling: int) : int * int =
        let offset = int (Math.Round((2.0 * PulseRandom.roll seed - 1.0) * float half))
        max floor (truth + offset - half), min ceiling (truth + offset + half)

    let private bestPotentialJudge (game: GameState) =
        GameState.getStaff game.UserClubId game
        |> List.fold (fun best staff -> max best staff.Knowledge.JudgingPlayerPotential) 0

    /// `ownHalfWidth` is worked out once per squad by `reader`, since it only depends on the staff.
    let private read
        (cfg: ScoutingConfig)
        (heat: float)
        (ownHalfWidth: Lazy<int>)
        (game: GameState)
        (player: Player)
        : PlayerSight =
        let seed =
            PulseRandom.seedFor game.ExecutionSeed DateTime.UnixEpoch "sight" (int player.Id)

        if Player.clubOf player = Some game.UserClubId then
            let low, high =
                around
                    seed
                    player.PotentialSkill
                    (ScoutingSupervisor.ceilingHalfWidth cfg game.CurrentDate player (ownHalfWidth.Force()))
                    player.CurrentSkill
                    Player.maxSkill

            { Player = player
              Source = SightSource.OwnSquad
              Skill = player.CurrentSkill, player.CurrentSkill
              Potential = Some(low, high)
              AttributeHalfWidth = 0
              Seed = seed
              Heat = heat }
        else
            match game.Market.Knowledge |> Map.tryFind player.Id with
            | Some knowledge ->
                let doubt = 1.0 - knowledge.Confidence

                { Player = player
                  Source = SightSource.Report knowledge.Confidence
                  Skill = knowledge.CurrentSkillRange
                  Potential = Some knowledge.PotentialRange
                  AttributeHalfWidth = int (Math.Round(float cfg.HearsayAttributeHalfWidth * doubt))
                  Seed = seed
                  Heat = heat }
            | None ->
                { Player = player
                  Source = SightSource.Hearsay
                  Skill = around seed player.CurrentSkill cfg.HearsayHalfWidth 0 Player.maxSkill
                  Potential = None
                  AttributeHalfWidth = cfg.HearsayAttributeHalfWidth
                  Seed = seed
                  Heat = heat }

    /// A half width as an eye for players leaves it; a judgement never becomes a certainty.
    let private doubted (left: float) (half: int) : int =
        max 1 (int (Math.Round(float half * left, MidpointRounding.AwayFromZero)))

    /// Reads any player of the world as the manager sees him.
    let reader (engine: WorldEngineConfig) (game: GameState) : Player -> PlayerSight =
        let cfg = engine.Scouting
        let eye = ManagerAbilities.playerDoubt engine.Character game

        let ownHalfWidth =
            lazy
                (ScoutingSupervisor.halfWidth cfg (bestPotentialJudge game) cfg.OwnPlayerDays
                 |> doubted eye)

        // Reports are the scouts' work; what the manager judges himself is his own squad and the players he hears of.
        read
            { cfg with
                HearsayHalfWidth = doubted eye cfg.HearsayHalfWidth }
            (ClubPolicy.heat engine.Market game.Clubs)
            ownHalfWidth
            game

    /// One attribute as the manager sees it. `slot` tells the attributes of a player apart, so each has its own error.
    let attribute (sight: PlayerSight) (slot: int) (value: int) : int * int =
        if sight.AttributeHalfWidth = 0 then
            value, value
        else
            around (sight.Seed + uint64 (slot + 1)) value sight.AttributeHalfWidth 1 20

    /// The going price of the player the manager believes he is looking at.
    let worth (sight: PlayerSight) : Money =
        Money.ofDecimal (
            Decimal.Round(Money.toDecimal (Player.playerValue (middle sight.Skill)) * decimal sight.Heat, 2)
        )

    /// The wage `club` would offer the player the manager believes he is looking at.
    let wage (engine: WorldEngineConfig) (club: Club) (sight: PlayerSight) : Money =
        TransferNegotiation.offerSalaryFor
            engine.Market
            engine.People
            club
            { sight.Player with
                CurrentSkill = middle sight.Skill }
