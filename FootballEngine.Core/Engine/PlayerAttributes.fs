namespace FootballEngine.Domain

open FootballEngine
open FootballEngine.Stats

/// One attribute of a player, read and written by the same name.
type AttributeLens =
    { Get: Player -> int
      Set: int -> Player -> Player }

/// The attributes a skill rating stands for: the ones a generated player draws around it. Whatever moves a rating moves a
/// tenth of these per point, so a player plays like his number.
module PlayerAttributes =

    let private lens get set = { Get = get; Set = set }

    let private acceleration =
        lens _.Physical.Acceleration (fun v p ->
            { p with
                Physical = { p.Physical with Acceleration = v } })

    let private pace =
        lens _.Physical.Pace (fun v p ->
            { p with
                Physical = { p.Physical with Pace = v } })

    let private agility =
        lens _.Physical.Agility (fun v p ->
            { p with
                Physical = { p.Physical with Agility = v } })

    let private balance =
        lens _.Physical.Balance (fun v p ->
            { p with
                Physical = { p.Physical with Balance = v } })

    let private jumpingReach =
        lens _.Physical.JumpingReach (fun v p ->
            { p with
                Physical = { p.Physical with JumpingReach = v } })

    let private stamina =
        lens _.Physical.Stamina (fun v p ->
            { p with
                Physical = { p.Physical with Stamina = v } })

    let private strength =
        lens _.Physical.Strength (fun v p ->
            { p with
                Physical = { p.Physical with Strength = v } })

    let private finishing =
        lens _.Technical.Finishing (fun v p ->
            { p with
                Technical = { p.Technical with Finishing = v } })

    let private longShots =
        lens _.Technical.LongShots (fun v p ->
            { p with
                Technical = { p.Technical with LongShots = v } })

    let private dribbling =
        lens _.Technical.Dribbling (fun v p ->
            { p with
                Technical = { p.Technical with Dribbling = v } })

    let private ballControl =
        lens _.Technical.BallControl (fun v p ->
            { p with
                Technical = { p.Technical with BallControl = v } })

    let private passing =
        lens _.Technical.Passing (fun v p ->
            { p with
                Technical = { p.Technical with Passing = v } })

    let private crossing =
        lens _.Technical.Crossing (fun v p ->
            { p with
                Technical = { p.Technical with Crossing = v } })

    let private tackling =
        lens _.Technical.Tackling (fun v p ->
            { p with
                Technical = { p.Technical with Tackling = v } })

    let private marking =
        lens _.Technical.Marking (fun v p ->
            { p with
                Technical = { p.Technical with Marking = v } })

    let private heading =
        lens _.Technical.Heading (fun v p ->
            { p with
                Technical = { p.Technical with Heading = v } })

    let private composure =
        lens _.Mental.Composure (fun v p ->
            { p with
                Mental = { p.Mental with Composure = v } })

    let private vision =
        lens _.Mental.Vision (fun v p ->
            { p with
                Mental = { p.Mental with Vision = v } })

    let private positioning =
        lens _.Mental.Positioning (fun v p ->
            { p with
                Mental = { p.Mental with Positioning = v } })

    let private concentration =
        lens _.Mental.Concentration (fun v p ->
            { p with
                Mental = { p.Mental with Concentration = v } })

    let private reflexes =
        lens _.Goalkeeping.Reflexes (fun v p ->
            { p with
                Goalkeeping = { p.Goalkeeping with Reflexes = v } })

    let private handling =
        lens _.Goalkeeping.Handling (fun v p ->
            { p with
                Goalkeeping = { p.Goalkeeping with Handling = v } })

    let private kicking =
        lens _.Goalkeeping.Kicking (fun v p ->
            { p with
                Goalkeeping = { p.Goalkeeping with Kicking = v } })

    let private oneOnOne =
        lens _.Goalkeeping.OneOnOne (fun v p ->
            { p with
                Goalkeeping = { p.Goalkeeping with OneOnOne = v } })

    let private aerialReach =
        lens _.Goalkeeping.AerialReach (fun v p ->
            { p with
                Goalkeeping = { p.Goalkeeping with AerialReach = v } })

    let body = [ acceleration; pace; agility; balance; jumpingReach; stamina; strength ]

    let feet =
        [ finishing
          longShots
          dribbling
          ballControl
          passing
          crossing
          tackling
          marking
          heading ]

    let head = [ composure; vision; positioning; concentration ]

    let hands = [ reflexes; handling; kicking; oneOnOne; aerialReach ]

    let outfield = body @ feet @ head

    let keeper = hands @ outfield

    /// What a school of football asks of a boy above all.
    let taughtBy (idea: Philosophy) =
        match idea with
        | Philosophy.Possession -> [ passing; ballControl; vision; composure ]
        | Philosophy.Pressing -> [ stamina; acceleration; tackling; concentration ]
        | Philosophy.Counter -> [ pace; acceleration; dribbling; finishing ]
        | Philosophy.Direct -> [ strength; jumpingReach; heading; crossing ]
        | Philosophy.Fortress -> [ marking; tackling; positioning; strength ]
        | Philosophy.Fluid -> [ dribbling; passing; agility; longShots ]

    /// Moves one attribute of `lenses`, drawn at random among those that still can, by `step`.
    let moveAny (step: int) (lenses: AttributeLens list) (p: Player) : Player =
        let roll = rollProbability ()

        match
            lenses
            |> List.filter (fun lens ->
                let next = lens.Get p + step
                next >= 1 && next <= 20)
        with
        | [] -> p
        | movable ->
            let lens = movable[min (movable.Length - 1) (int (roll * float movable.Length))]
            lens.Set (lens.Get p + step) p

    /// Brings a boy up in a school of football: `points` more in each thing it asks for, taken from what it does not, so
    /// two academies of the same level turn out different players and not better ones.
    let school (points: int) (idea: Philosophy) (p: Player) : Player =
        let taught = taughtBy idea

        let raised =
            taught |> List.fold (fun q lens -> lens.Set (min 20 (lens.Get q + points)) q) p

        let gained = (taught |> List.sumBy (fun lens -> lens.Get raised - lens.Get p))

        let taughtNames =
            System.Collections.Generic.HashSet<AttributeLens>(taught, HashIdentity.Reference)

        let rest = outfield |> List.filter (taughtNames.Contains >> not)
        (raised, [ 1..gained ]) ||> List.fold (fun q _ -> moveAny -1 rest q)
