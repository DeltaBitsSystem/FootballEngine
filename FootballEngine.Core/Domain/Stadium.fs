namespace FootballEngine.Domain

open System
open FootballEngine

type StandSide =
    | MainStand
    | OppositeStand
    | LeftEnd
    | RightEnd

/// How far one stand has been built. Phases follow the ground's own section, so a later phase adds rows above the
/// ones already standing and never asks for them to be torn down.
type StandWorks = { Phase: int; Roofed: bool }

/// A club's ground as a building programme: the design it was born with and how much of it stands today. Capacity,
/// building costs and the match viewer's geometry all read this one value.
type StadiumPlan =
    {
        /// Fixes the architecture for the life of the ground. Only moving to a new stadium changes it.
        DesignSeed: int
        Main: StandWorks
        Opposite: StandWorks
        Left: StandWorks
        Right: StandWorks
        CornersClosed: bool
    }

/// Seating the finished ground would have, bottom tier first.
type StadiumSection =
    {
        TierRows: int list
        /// Plan radius of the front row round the pitch's corners, in metres.
        CornerRadius: float
        /// Every stand must have reached this phase before the corners between them can be closed.
        CornersFrom: int
        /// Ends are roofed from this phase; the two long stands are roofed earlier.
        EndsRoofedFrom: int
    }

/// What a passer-by sees between the ground and the roof.
type Envelope =
    /// The concrete frame left bare: columns, gallery parapets and outside stairs.
    | OpenFrame
    /// Brick with windows below, club-coloured sheet above.
    | BrickAndSheet
    /// Tall arches between piers under a cornice.
    | Arcade
    /// Vertical blades over dark glazing.
    | Fins
    /// Horizontal blades over dark glazing.
    | Louvres
    /// A steel diamond lattice over dark glazing.
    | Lattice

type StadiumWork =
    | ExtendStand of StandSide
    | RoofStand of StandSide
    | CloseCorners
    /// Leave for a ground of another design, built from nothing.
    | MoveTo of designSeed: int

type StadiumQuote =
    { Work: StadiumWork
      Result: StadiumPlan
      SeatsGained: int
      Cost: Money
      Days: int }

/// A paid work on its way: what the ground becomes on the day it opens.
type StadiumProject =
    { Work: StadiumWork
      Result: StadiumPlan
      Cost: Money
      Started: DateTime
      Opens: DateTime }

module Stadium =

    let pitchLength = 105.0
    let pitchWidth = 68.0
    /// From the touchline and the goal line to the first row: benches, boards and a run-off a player can stop in.
    let sideRunoff = 7.5
    let endRunoff = 9.0
    let seatPitch = 0.5
    let rowDepth = 0.8
    /// Seats between two aisles, and the seat pitches an aisle takes.
    let blockSeats = 14
    let aislePitches = 2
    let sides = [ MainStand; OppositeStand; RightEnd; LeftEnd ]

    // SplitMix64: one independent stream per question, so adding a design choice never reshuffles the others.
    let draw (seed: int) (question: int) : float =
        let state =
            uint64 (uint32 seed) * 0x9E3779B97F4A7C15UL
            + uint64 (uint32 question) * 0xD1B54A32D192ED03UL
            + 0x51A7UL

        let z1 = (state ^^^ (state >>> 30)) * 0xBF58476D1CE4E5B9UL
        let z2 = (z1 ^^^ (z1 >>> 27)) * 0x94D049BB133111EBUL
        float ((z2 ^^^ (z2 >>> 31)) >>> 11) / float (1UL <<< 53)

    /// How the ground meets the street: the first thing anyone recognises it by.
    let envelope (seed: int) : Envelope =
        let options = [| OpenFrame; BrickAndSheet; Arcade; Fins; Louvres; Lattice |]
        options[min (options.Length - 1) (int (draw seed 20 * float options.Length))]

    let private between low high (unit: float) =
        low + int (unit * float (high - low + 1))

    let section (seed: int) : StadiumSection =
        let ask = draw seed
        let lower = between 24 30 (ask 1)

        let upper =
            // Two deep tiers or three shorter ones: the first question a stadium's section answers.
            if ask 2 < 0.45 then
                [ between 27 35 (ask 3) ]
            else
                [ between 13 19 (ask 3); between 24 32 (ask 4) ]

        { TierRows = lower :: upper
          CornerRadius = 11.0 + 8.0 * ask 5
          CornersFrom = between 3 5 (ask 6)
          EndsRoofedFrom = between 3 4 (ask 7) }

    /// Phases 1 to 3 build the lower tier; each further tier takes two.
    let lastPhase (section: StadiumSection) = 1 + 2 * section.TierRows.Length

    /// Rows standing in each tier at a phase.
    let rowsAt (section: StadiumSection) (phase: int) : int list =
        match section.TierRows with
        | [] -> []
        | lower :: upper ->
            let first =
                match phase with
                | p when p <= 0 -> []
                | 1 -> [ 9 ]
                | 2 -> [ 16 ]
                | _ -> [ lower ]

            let rest =
                upper
                |> List.indexed
                |> List.choose (fun (i, rows) ->
                    match phase - (3 + 2 * i) with
                    | built when built <= 0 -> None
                    // Half a tier still needs enough rows to be worth its stairs and its concourse.
                    | 1 -> Some(max 8 (rows * 6 / 10))
                    | _ -> Some rows)

            first @ rest

    let works (plan: StadiumPlan) side =
        match side with
        | MainStand -> plan.Main
        | OppositeStand -> plan.Opposite
        | LeftEnd -> plan.Left
        | RightEnd -> plan.Right

    let private withWorks (plan: StadiumPlan) side value =
        match side with
        | MainStand -> { plan with Main = value }
        | OppositeStand -> { plan with Opposite = value }
        | LeftEnd -> { plan with Left = value }
        | RightEnd -> { plan with Right = value }

    /// A corner carries the section of its lower neighbour, so its rows always meet both stands.
    let cornerPhase (plan: StadiumPlan) a b =
        if plan.CornersClosed then
            min (works plan a).Phase (works plan b).Phase
        else
            0

    let cornerPairs =
        [ MainStand, RightEnd
          RightEnd, OppositeStand
          OppositeStand, LeftEnd
          LeftEnd, MainStand ]

    /// Length of a stand's front row. A stand of one short tier is a pavilion, not a wall along the whole pitch.
    let frontLength (section: StadiumSection) (plan: StadiumPlan) side =
        let full =
            match side with
            | MainStand
            | OppositeStand -> pitchLength + 2.0 * (endRunoff - section.CornerRadius)
            | LeftEnd
            | RightEnd -> pitchWidth + 2.0 * (sideRunoff - section.CornerRadius)

        if (works plan side).Phase <= 1 then
            full * 0.72
        elif plan.CornersClosed then
            full
        // With no corner to meet, a stand runs on past the goal line as far as its neighbour's sightlines allow.
        else
            full + section.CornerRadius * 0.8

    let private seatsAlong (metres: float) =
        metres / seatPitch * float blockSeats / float (blockSeats + aislePitches)

    /// Portals and the gangways that serve them take this share of a tier tall enough to have them.
    let private portalShare = 0.035
    let portalRows = 12

    /// Share of an upper tier's depth that may project over the tier below, and its ceiling in metres: further out,
    /// the last rows below lose the ball on a high cross.
    let overhangShare, overhangMost = 0.33, 7.0

    let private withoutPortals rows seats =
        if rows >= portalRows then
            seats * (1.0 - portalShare)
        else
            seats

    /// Seats of every tier of every stand and corner: the tier's place in the stack, its seats and whether a roof
    /// covers them.
    let private seating (plan: StadiumPlan) : (int * float * bool) list =
        let section = section plan.DesignSeed

        [ for side in sides do
              let works = works plan side
              let row = seatsAlong (frontLength section plan side)

              for tier, rows in List.indexed (rowsAt section works.Phase) do
                  tier, withoutPortals rows (float rows * row), works.Roofed

          for a, b in cornerPairs do
              let mutable front = 0.0

              for tier, rows in List.indexed (rowsAt section (cornerPhase plan a b)) do
                  let depth = float rows * rowDepth

                  if tier > 0 then
                      front <- front - min overhangMost (depth * overhangShare)

                  // Rows lengthen evenly towards the back, so the middle of the tier stands for all of them.
                  let middle = (section.CornerRadius + front + depth / 2.0) * Math.PI / 2.0
                  front <- front + depth

                  tier,
                  withoutPortals rows (float rows * seatsAlong middle),
                  (works plan a).Roofed && (works plan b).Roofed ]

    let capacity (plan: StadiumPlan) : int =
        seating plan |> List.sumBy (fun (_, seats, _) -> seats) |> Math.Round |> int

    /// What it would cost to build everything that stands. A work is priced as the difference it makes to this, so
    /// no order of works is cheaper than another.
    let private builtValue (config: StadiumConfig) (plan: StadiumPlan) : Money =
        seating plan
        |> List.sumBy (fun (tier, seats, roofed) ->
            let seat =
                config.SeatCostByTier |> List.item (min tier (config.SeatCostByTier.Length - 1))

            decimal seats * (seat + (if roofed then config.RoofCostPerSeat else Money.zero)))

    let private quote (config: StadiumConfig) (plan: StadiumPlan) (work: StadiumWork) (result: StadiumPlan) =
        let building =
            match work with
            | MoveTo _ -> builtValue config result + config.NewGroundCost
            | ExtendStand _
            | RoofStand _
            | CloseCorners -> builtValue config result - builtValue config plan + config.SiteCost

        // Contractors quote in round tens of thousands.
        let cost =
            Money.ofDecimal (Math.Round(Money.toDecimal building / 10_000m) * 10_000m)

        { Work = work
          Result = result
          SeatsGained = capacity result - capacity plan
          Cost = cost
          Days =
            config.SetupDays
            + int (config.DaysPerRootMillion * Math.Sqrt(Money.toFloat cost / 1_000_000.0)) }

    /// What a stand gains next, in the order an engineer allows: a roof only over a stand worth covering, corners
    /// only between stands that have all reached the height the design joins them at.
    let extensions (config: StadiumConfig) (plan: StadiumPlan) : StadiumQuote list =
        let section = section plan.DesignSeed

        let quote = quote config plan

        [ for side in sides do
              let now = works plan side

              if now.Phase < lastPhase section then
                  quote (ExtendStand side) (withWorks plan side { now with Phase = now.Phase + 1 })

              if not now.Roofed && now.Phase >= 2 then
                  quote (RoofStand side) (withWorks plan side { now with Roofed = true })

          if
              not plan.CornersClosed
              && sides
                 |> List.forall (fun side -> (works plan side).Phase >= section.CornersFrom)
          then
              quote CloseCorners { plan with CornersClosed = true } ]

    /// The ground a club of this size would have built over its history: the main stand leads, the ends follow one
    /// phase behind, roofs come with height and the corners close last.
    let forCapacity (seed: int) (seats: int) : StadiumPlan =
        let section = section seed

        let staged step =
            let phase lag =
                min (lastPhase section) (max 1 ((step - lag + 4) / 4))

            let main, opposite, right, left = phase 0, phase 1, phase 2, phase 3

            { DesignSeed = seed
              Main = { Phase = main; Roofed = true }
              Opposite =
                { Phase = opposite
                  Roofed = opposite >= 2 }
              Right =
                { Phase = right
                  Roofed = right >= section.EndsRoofedFrom }
              Left =
                { Phase = left
                  Roofed = left >= section.EndsRoofedFrom }
              CornersClosed = List.min [ main; opposite; right; left ] >= section.CornersFrom }

        Seq.init (4 * lastPhase section) staged
        |> Seq.minBy (fun plan -> abs (capacity plan - seats))

    /// Sketches the architects draw before they choose which ones to show.
    let private sketches = 24

    /// Designs for a new ground, no two with the same face. They depend on the ground being left, so the same offers
    /// stand until the club moves and every move brings designs it has never been shown.
    let newGrounds (config: StadiumConfig) (plan: StadiumPlan) : StadiumQuote list =
        let seats = int (float (capacity plan) * config.NewGroundGrowth)

        List.init sketches (fun sketch ->
            let seed =
                1 + int (draw plan.DesignSeed (100 + sketch) * float (Int32.MaxValue - 1))

            forCapacity seed seats)
        // Some designs cannot grow that far: those come last, the largest of them first.
        |> List.sortByDescending (fun result -> min seats (capacity result))
        |> List.distinctBy (fun result -> envelope result.DesignSeed)
        |> List.truncate config.NewGroundDesigns
        |> List.map (fun result -> quote config plan (MoveTo result.DesignSeed) result)
