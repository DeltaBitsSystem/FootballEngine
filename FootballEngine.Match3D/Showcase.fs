namespace FootballEngine.Client.Match3D

open System
open System.IO
open System.Text.Json
open FootballEngine
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.LiveMatch
open FootballEngine.Core.Match
open FootballEngine.Client.Animation
open FootballEngine.Client.Views.Components

/// Asset review: athletes dressed from appearance recipes stand side by side on the pitch of a live match, so they
/// are lit, shaded and animated by the real viewer. The row replaces the first home outfield starters in presentation
/// only; the match itself never sees it.
type Showcase =
    {
        Athletes: DressedAthlete[]
        /// Each recipe's own body: the pose is sized from it, so a recipe is drawn at its height, not its stand-in's.
        Bodies: PhysicalMorphology[]
        Names: string[]
        /// Pitch metres from the centre spot: x along the pitch, y across it towards the main stand.
        Centre: Vector2
        Spacing: float
        /// Radians in the frame's facing convention; pi/2 faces the main stand.
        Facing: float
    }

module Showcase =
    let private read (path: string) =
        try
            Ok(JsonDocument.Parse(File.ReadAllText path))
        with error ->
            Error $"{path}: {error.Message}"

    let private recipe
        (catalogue: DressCatalogue)
        (index: int)
        (path: string)
        : Result<string * DressedAthlete * PhysicalMorphology, string> =
        read path
        |> Result.bind (fun document ->
            use document = document

            match ResolvedWorldData.parseAppearanceRecipe (ContentId(Path.GetFileName path)) document.RootElement with
            | Error diagnostics ->
                diagnostics
                |> List.map (fun d -> $"{path}{defaultArg d.JsonPath String.Empty}: {d.Message} {d.SuggestedAction}")
                |> String.concat Environment.NewLine
                |> Error
            | Ok recipe ->
                // A recipe stands outside any world; its id only seeds what the recipe leaves out.
                let id = PlayerId(-1 - index)

                let look = PlayerLookEntry.resolve LookProfile.neutral id (Some recipe.Look)

                Ok(
                    recipe.Name,
                    { Id = id
                      Physique = recipe.Physique
                      Look = look
                      Outfit =
                        { MatchDress.outfit catalogue recipe.Kit with
                            Number = defaultArg look.ShirtNumber 0 } },
                    PhysicalMorphology.ofStature
                        (float32 recipe.Physique.HeightCm / 100.0f)
                        (float32 recipe.Physique.WeightKg)
                        ContactFoot.Right
                ))

    /// The showcase file: recipe paths (relative to the file), the row's placement and its shots (Shots.fs reads those).
    let load (catalogue: DressCatalogue) (path: string) : Result<Showcase, string> =
        read path
        |> Result.bind (fun document ->
            use document = document
            let root = document.RootElement
            let directory = Path.GetDirectoryName(Path.GetFullPath path)
            let row = root.GetProperty("row")

            let centre =
                row.GetProperty("centre").EnumerateArray()
                |> Seq.map _.GetDouble()
                |> Array.ofSeq

            let recipes =
                root.GetProperty("recipes").EnumerateArray()
                |> Seq.mapi (fun index entry -> recipe catalogue index (Path.Combine(directory, entry.GetString())))
                |> Array.ofSeq

            match
                recipes
                |> Array.choose (function
                    | Error e -> Some e
                    | Ok _ -> None)
            with
            | [||] when centre.Length = 2 ->
                let athletes =
                    recipes
                    |> Array.choose (function
                        | Ok a -> Some a
                        | Error _ -> None)

                Ok
                    { Athletes = athletes |> Array.map (fun (_, athlete, _) -> athlete)
                      Bodies = athletes |> Array.map (fun (_, _, body) -> body)
                      Names = athletes |> Array.map (fun (name, _, _) -> name)
                      Centre = { X = centre[0]; Y = centre[1] }
                      Spacing = row.GetProperty("spacing").GetDouble()
                      Facing = row.GetProperty("facing").GetDouble() }
            | [||] -> Error $"{path}: row.centre needs two numbers."
            | errors -> Error(String.concat Environment.NewLine errors))

    /// The home outfield starters the row replaces, in lineup order.
    let standIns (showcase: Showcase) (fixture: FixtureContext) : PlayerId[] =
        let lineup = fixture.HomeLineup

        lineup.Players
        |> Array.truncate lineup.StarterCount
        |> Array.filter (fun player -> not player.IsGoalkeeper)
        |> Array.truncate showcase.Athletes.Length
        |> Array.map _.Id

    let dress (showcase: Showcase) (fixture: FixtureContext) (dress: FixtureDress) : FixtureDress =
        let players =
            Array.zip (standIns showcase fixture) (Array.truncate (standIns showcase fixture).Length showcase.Athletes)
            |> Array.fold (fun players (id, athlete) -> Map.add id athlete players) dress.Players

        { dress with Players = players }

    /// Where the index-th of `count` athletes stands: the row is centred on the showcase's centre.
    let private place (showcase: Showcase) (count: int) (index: int) =
        showcase.Centre.X + (float index - 0.5 * float (count - 1)) * showcase.Spacing, showcase.Centre.Y

    /// Moves the stand-ins into the row, still and facing the same way, centred on the row's centre.
    let stand (showcase: Showcase) (fixture: FixtureContext) (frame: RenderFrame) : RenderFrame =
        let ids = standIns showcase fixture

        let players =
            frame.Players
            |> Array.map (fun player ->
                match Array.IndexOf(ids, player.Id) with
                | -1 -> player
                | index ->
                    let x, y = place showcase ids.Length index

                    { player with
                        Position = { X = x; Y = y }
                        Height = 0.0
                        VelocityZ = 0.0
                        Velocity = { X = 0.0; Y = 0.0 }
                        Acceleration = { X = 0.0; Y = 0.0 }
                        BodyFacing = showcase.Facing
                        AngularVelocity = 0.0
                        HasBall = false
                        IsSidelined = false })

        { frame with Players = players }

    /// The stand-ins' plans with each recipe's body standing still in the row: the feet are planted from the plan, so a
    /// plan left at the starter's own place would tear the legs away from the body `stand` moved.
    let motion (showcase: Showcase) (fixture: FixtureContext) (source: IMotionPlanSource) : IMotionPlanSource =
        let ids = standIns showcase fixture

        { new IMotionPlanSource with
            member _.TryCopyPlan(actor, time, plan) =
                if source.TryCopyPlan(actor, time, &plan) then
                    match Array.IndexOf(ids, actor) with
                    | -1 -> ()
                    | index ->
                        plan <-
                            { plan with
                                Root =
                                    { plan.Root with
                                        Position =
                                            (let x, y = place showcase ids.Length index
                                             System.Numerics.Vector3(float32 x, float32 y, 0.0f))
                                        Velocity = System.Numerics.Vector3.Zero
                                        Facing = float32 showcase.Facing
                                        AngularVelocity = 0.0f
                                        Morphology = showcase.Bodies[index] } }

                    true
                else
                    false

            member _.TryTouch(actor, leftFoot, after, until, touch) =
                Array.IndexOf(ids, actor) < 0
                && source.TryTouch(actor, leftFoot, after, until, &touch) }
