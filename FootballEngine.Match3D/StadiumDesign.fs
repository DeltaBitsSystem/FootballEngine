namespace FootballEngine.Client.Match3D

open FootballEngine.Domain

/// How a roof reaches the front row without a column in anyone's view.
type RoofSystem =
    /// Tapered girders cantilevered from two rows of columns behind the seats.
    | Girders
    /// One long truss between two pylons carries the roof's front half. It needs open corners for the pylons.
    | Goalpost
    /// Masts behind the stand hold the roof's front up with cables and are tied back to the ground.
    | Masts
    /// A folded skin between an outer compression ring and an inner tension ring. It needs a closed ring of stands.
    | Membrane

type SeatColours =
    | Solid
    | Tiered
    | Blocks

/// What the region's walls are made of.
type Masonry =
    | RedBrick
    | BuffBrick
    | UmberBrick
    | Render

type SteelTone =
    | WhiteSteel
    | DarkSteel
    | ClubSteel

/// A ground's personality. It depends on the design seed alone, never on size, so a stadium stays recognisable as
/// it grows.
type StadiumDesign =
    {
        Envelope: Envelope
        Roof: RoofSystem
        Steel: SteelTone
        Masonry: Masonry
        SeatColours: SeatColours
        /// Distance between structural axes along the front. Columns, rakers, roof frames and facade bays share it.
        Bay: float
        /// Depth of the gallery between the last row and the facade.
        Gallery: float
        StairTowers: bool
        /// How far the middle of the skin swells beyond its foot and crown.
        Belly: float
        /// Rise and fall of the facade's crown round the ground.
        Wave: float
    }

module StadiumDesign =
    let private pick (options: 'T list) (unit: float) =
        options[min (options.Length - 1) (int (unit * float options.Length))]

    let ofSeed (seed: int) : StadiumDesign =
        // Core asks questions 1 to 20 of the same seed.
        let ask question = Stadium.draw seed (20 + question)

        let envelope = Stadium.envelope seed

        // A structure and its skin come from one drawing board: masonry carries trusses, glass carries cables.
        let roof =
            match envelope with
            | BrickAndSheet -> pick [ Goalpost; Goalpost; Girders ] (ask 1)
            | OpenFrame -> pick [ Girders; Masts; Membrane ] (ask 1)
            | Arcade -> pick [ Girders; Goalpost ] (ask 1)
            | Fins
            | Louvres
            | Lattice -> pick [ Membrane; Masts; Girders ] (ask 1)

        let modern = envelope = Fins || envelope = Louvres || envelope = Lattice

        { Envelope = envelope
          Roof = roof
          Steel = pick [ WhiteSteel; DarkSteel; ClubSteel ] (ask 2)
          Masonry = pick [ RedBrick; BuffBrick; UmberBrick; Render ] (ask 10)
          SeatColours = pick [ Solid; Tiered; Blocks ] (ask 3)
          Bay = 7.2 + 1.8 * ask 4
          Gallery = 3.6 + 2.4 * ask 5
          StairTowers = not modern && ask 6 < 0.6
          Belly = if modern then 0.6 + 2.2 * ask 7 else 0.0
          Wave = if modern && ask 8 < 0.6 then 1.0 + 1.6 * ask 9 else 0.0 }

    /// The roof a ground can carry today: pylons need open corners, and a tension ring needs a closed ring of stands
    /// that all stand equally high.
    let roofOn (design: StadiumDesign) (plan: StadiumPlan) =
        let level =
            [ plan.Opposite; plan.Left; plan.Right ]
            |> List.forall (fun works -> works.Phase = plan.Main.Phase && works.Roofed)

        match design.Roof with
        | Goalpost when plan.CornersClosed -> Girders
        | Membrane when not (plan.CornersClosed && level) -> Masts
        | roof -> roof
