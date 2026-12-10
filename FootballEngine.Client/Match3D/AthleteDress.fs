namespace FootballEngine.Client.Match3D

open System
open System.IO
open System.Numerics
open System.Text.Json
open FootballEngine.Domain

/// A beard style: the optional shell part, and where the painted shadow starts on the skin's beard rank.
type BeardRule =
    { Part: int
      Threshold: float32
      Shadow: float32 }

/// Shirt layout in the glTF bind pose, metres: patterns and numbers are placed in body space, so they follow the
/// cloth through every animation and stature.
type ShirtLayout =
    { TorsoAxisZ: float32
      SleeveFromX: float32
      StripeWidth: float32
      HoopHeight: float32
      SashHalfWidth: float32
      BandCentreY: float32
      BandHalfHeight: float32
      BackNumber: Vector3
      FrontNumber: Vector4
      DigitAdvance: float32 }

type OfficialLook =
    { Shirt: string
      Dark: string
      SkinTone: int
      Hair: HairStyle
      HairColour: HairColour
      Boots: string }

/// The appearance catalogue of the character pack: which part draws each style and the palettes the shader uses.
type DressCatalogue =
    {
        HairParts: Map<HairStyle, int>
        Beards: Map<BeardStyle, BeardRule>
        LongSleevePart: int
        BeardEdge: float32
        SkinTones: Vector3[]
        HairColours: Map<HairColour, Vector3>
        Builds: Map<BodyBuild, float32>
        GirthBand: Vector4
        /// Height the rig was authored at, and the scale range a player's height may stretch it to.
        StatureReferenceCm: float32
        StatureScale: float32 * float32
        FlushTint: Vector3
        /// The share of sunlight on skin returned red-shifted through a wrapped terminator, 0 to 1.
        SkinScatter: float32
        /// The strength of the grazing highlight that shows a haircut's locks, 0 to 1.
        HairSheen: float32
        /// The share of that highlight kept on the crown, which faces the sun: at full strength it read as bare scalp.
        HairCrownSheen: float32
        /// How far a painted beard covers the skin, 0 to 1: even a dense beard lets skin through between hairs.
        BeardCover: float32
        BrowStrength: float32
        Shirt: ShirtLayout
        /// Atlas UV origin and size of the first numeral cell, then columns, glyph width and height fractions.
        NumeralCell: Vector4
        NumeralGrid: Vector3
        ClashDistance: float32
        AlternateKits: (string * string)[]
        KeeperKits: (string * string)[]
        Officials: OfficialLook
    }

/// What one instance wears, in linear colour.
type AthleteOutfit =
    { Shirt: Vector3
      Secondary: Vector3
      Trim: Vector3
      Shorts: Vector3
      Socks: Vector3
      Pattern: KitPattern
      Number: int
      NumberFill: Vector3
      NumberOutline: Vector3 }

type DressedAthlete =
    { Look: PlayerLook
      HeightCm: int
      Outfit: AthleteOutfit }

module AthleteDress =
    /// Vectors of shared layout before the skin palette: numeral grid, shirt layout, beard edge, flush tint and skin
    /// scatter, girth band, hair sheen.
    [<Literal>]
    let LayoutVectors = 9

    /// Shared vectors before the slots: the layout, then the skin tones the crowd draws from.
    [<Literal>]
    let HeaderVectors = 19

    [<Literal>]
    let SlotVectors = 12

    let private invalid message = raise (InvalidDataException message)

    let private channel (text: string) index =
        float32 (Convert.ToInt32(text.Substring(1 + 2 * index, 2), 16)) / 255.0f

    let private decode (c: float32) =
        if c <= 0.04045f then
            c / 12.92f
        else
            MathF.Pow((c + 0.055f) / 1.055f, 2.4f)

    /// "#RRGGBB" in sRGB to linear light; anything else is an error the caller reports.
    let tryLinear (text: string) : Vector3 option =
        if PlayerLook.isColour text then
            Some(Vector3(decode (channel text 0), decode (channel text 1), decode (channel text 2)))
        else
            None

    let linear (text: string) =
        tryLinear text
        |> Option.defaultWith (fun () -> invalid $"'{text}' is not a #RRGGBB colour.")

    /// Perceptual-enough distance between two colours, on sRGB values from 0 to 1.
    let distance (a: string) (b: string) =
        match PlayerLook.isColour a, PlayerLook.isColour b with
        | true, true ->
            let d i = channel a i - channel b i
            MathF.Sqrt(d 0 * d 0 + d 1 * d 1 + d 2 * d 2)
        | _ -> 0.0f

    let private number (element: JsonElement) (name: string) = element.GetProperty(name).GetSingle()

    let private vector3 (element: JsonElement) =
        match element.EnumerateArray() |> Seq.map _.GetSingle() |> Seq.toArray with
        | [| x; y; z |] -> Vector3(x, y, z)
        | _ -> invalid "Expected three numbers."

    let private vector2 (element: JsonElement) =
        match element.EnumerateArray() |> Seq.map _.GetSingle() |> Seq.toArray with
        | [| x; y |] -> Vector2(x, y)
        | _ -> invalid "Expected two numbers."

    let private pairs (element: JsonElement) =
        element.EnumerateArray()
        |> Seq.map (fun pair ->
            match pair.EnumerateArray() |> Seq.map _.GetString() |> Seq.toArray with
            | [| a; b |] when PlayerLook.isColour a && PlayerLook.isColour b -> a, b
            | _ -> invalid "Kit pairs must be two #RRGGBB colours.")
        |> Seq.toArray

    /// Every id the domain can name must have a part or a palette entry: a look the pack cannot draw is rejected here,
    /// when the pack loads, never discovered on the pitch.
    let private complete (name: string) (all: 'T[]) (id: 'T -> string) (map: Map<string, 'V>) : Map<'T, 'V> =
        all
        |> Array.map (fun value ->
            match map |> Map.tryFind (id value) with
            | Some found -> value, found
            | None -> invalid $"The character pack has no {name} '{id value}'.")
        |> Map.ofArray

    let parse (appearance: JsonElement) (numerals: JsonElement) (atlasColumns: int) (atlasRows: int) : DressCatalogue =
        let runtime = appearance.GetProperty("runtime")

        let byId (element: JsonElement) (value: JsonElement -> 'V) =
            element.EnumerateArray()
            |> Seq.map (fun item -> item.GetProperty("id").GetString(), value item)
            |> Map.ofSeq

        let hair =
            byId (appearance.GetProperty("hair")) (fun item -> item.GetProperty("part").GetInt32())
            |> complete "hair style" PlayerLook.hairStyles PlayerLook.hairStyleId

        let beards =
            byId (appearance.GetProperty("beard")) (fun item ->
                { Part = item.GetProperty("part").GetInt32()
                  Threshold = number item "threshold"
                  Shadow = number item "shadow" })
            |> complete "beard style" PlayerLook.beardStyles PlayerLook.beardStyleId

        let sleeves =
            byId (appearance.GetProperty("sleeves")) (fun item -> item.GetProperty("part").GetInt32())
            |> complete "sleeve" [| ShortSleeves; LongSleeves |] PlayerLook.sleeveId

        let skins =
            runtime.GetProperty("skinTones").EnumerateArray()
            |> Seq.map (fun tone -> linear (tone.GetString()))
            |> Seq.toArray

        if skins.Length <> PlayerLook.DarkestSkin - PlayerLook.LightestSkin + 1 then
            invalid "The character pack needs one skin tone per step of the skin scale."

        let named (element: JsonElement) (value: JsonElement -> 'V) =
            element.EnumerateObject()
            |> Seq.map (fun p -> p.Name, value p.Value)
            |> Map.ofSeq

        let shirt = runtime.GetProperty("shirt")
        let back = shirt.GetProperty("backNumber")
        let front = shirt.GetProperty("frontNumber")
        let band = runtime.GetProperty("girthBand")

        let from, until =
            vector2 (band.GetProperty("from")), vector2 (band.GetProperty("to"))

        let stature = runtime.GetProperty("stature")

        if
            number stature "referenceCm" <= 0.0f
            || number stature "minScale" <= 0.0f
            || number stature "minScale" > number stature "maxScale"
        then
            invalid "The stature needs a positive reference and 0 < minScale <= maxScale."

        let skinScatter = number runtime "skinScatter"
        let hairSheen = number runtime "hairSheen"
        let hairCrownSheen = number runtime "hairCrownSheen"
        let beardCover = number runtime "beardCover"

        if
            [ skinScatter; hairSheen; hairCrownSheen; beardCover ]
            |> List.exists (fun share -> not (share >= 0.0f && share <= 1.0f))
        then
            invalid "The skin scatter, hair sheen, crown sheen and beard cover are shares, from 0 to 1."

        let officials = runtime.GetProperty("officials")

        let columns, rows =
            numerals.GetProperty("columns").GetInt32(), numerals.GetProperty("rows").GetInt32()

        if columns * rows < 10 then
            invalid "The numeral grid needs a cell per digit."

        let tile = numerals.GetProperty("tile").GetInt32()
        let tileWidth, tileHeight = 1.0f / float32 atlasColumns, 1.0f / float32 atlasRows

        let parseOrFail parse (text: string) =
            parse text
            |> Option.defaultWith (fun () -> invalid $"Unknown official look '{text}'.")

        { HairParts = hair
          Beards = beards
          LongSleevePart = sleeves[LongSleeves]
          BeardEdge = appearance.GetProperty("beardEdge").GetSingle()
          SkinTones = skins
          HairColours =
            named (runtime.GetProperty("hairColours")) (fun value -> linear (value.GetString()))
            |> complete "hair colour" PlayerLook.hairColours PlayerLook.hairColourId
          Builds =
            named (runtime.GetProperty("builds")) _.GetSingle()
            |> complete "build" PlayerLook.builds PlayerLook.buildId
          GirthBand = Vector4(from.X, from.Y, until.X, until.Y)
          StatureReferenceCm = number stature "referenceCm"
          StatureScale = number stature "minScale", number stature "maxScale"
          FlushTint = vector3 (runtime.GetProperty("flushTint"))
          SkinScatter = skinScatter
          HairSheen = hairSheen
          HairCrownSheen = hairCrownSheen
          BeardCover = beardCover
          BrowStrength = number runtime "browStrength"
          Shirt =
            { TorsoAxisZ = number shirt "torsoAxisZ"
              SleeveFromX = number shirt "sleeveFromX"
              StripeWidth = number shirt "stripeWidth"
              HoopHeight = number shirt "hoopHeight"
              SashHalfWidth = number shirt "sashHalfWidth"
              BandCentreY = number shirt "bandCentreY"
              BandHalfHeight = number shirt "bandHalfHeight"
              BackNumber = Vector3(number back "centreY", number back "height", number back "halfWidth")
              FrontNumber =
                Vector4(number front "centreX", number front "centreY", number front "height", number front "halfWidth")
              DigitAdvance = number shirt "digitAdvance" }
          NumeralCell =
            Vector4(
                float32 (tile % atlasColumns) * tileWidth,
                float32 (tile / atlasColumns) * tileHeight,
                tileWidth / float32 columns,
                tileHeight / float32 rows
            )
          NumeralGrid = Vector3(float32 columns, number numerals "glyphWidth", number numerals "glyphHeight")
          ClashDistance = number runtime "clashDistance"
          AlternateKits = pairs (runtime.GetProperty("alternateKits"))
          KeeperKits = pairs (runtime.GetProperty("keeperKits"))
          Officials =
            { Shirt = officials.GetProperty("shirt").GetString()
              Dark = officials.GetProperty("dark").GetString()
              SkinTone = officials.GetProperty("skinTone").GetInt32()
              Hair = parseOrFail PlayerLook.parseHairStyle (officials.GetProperty("hair").GetString())
              HairColour = parseOrFail PlayerLook.parseHairColour (officials.GetProperty("hairColour").GetString())
              Boots = officials.GetProperty("boots").GetString() } }

    let private patternCode =
        function
        | Plain -> 0.0f
        | Sash -> 1.0f
        | Stripes -> 2.0f
        | Hoops -> 3.0f
        | Band -> 4.0f
        | Halves -> 5.0f

    let header (catalogue: DressCatalogue) : Vector4[] =
        let shirt = catalogue.Shirt

        [| catalogue.NumeralCell
           Vector4(catalogue.NumeralGrid, shirt.DigitAdvance)
           Vector4(shirt.BackNumber, shirt.TorsoAxisZ)
           shirt.FrontNumber
           Vector4(shirt.StripeWidth, shirt.HoopHeight, shirt.SashHalfWidth, shirt.SleeveFromX)
           Vector4(shirt.BandCentreY, shirt.BandHalfHeight, catalogue.BeardEdge, catalogue.BrowStrength)
           Vector4(catalogue.FlushTint, catalogue.SkinScatter)
           catalogue.GirthBand
           Vector4(catalogue.HairSheen, catalogue.HairCrownSheen, catalogue.BeardCover, 0.0f)
           yield! catalogue.SkinTones |> Array.map (fun tone -> Vector4(tone, 1.0f)) |]

    let private colourOr (fallback: Vector3) (text: string) =
        tryLinear text |> Option.defaultValue fallback

    let statureScale (catalogue: DressCatalogue) (heightCm: int) =
        let low, high = catalogue.StatureScale
        Math.Clamp(float32 heightCm / catalogue.StatureReferenceCm, low, high)

    /// The optional parts this athlete draws, by the pack's ids: his haircut, the beard shell when his style has one
    /// and long sleeves. The renderer draws only these index ranges for him, so unchosen parts cost nothing.
    let parts (catalogue: DressCatalogue) (look: PlayerLook) : int[] =
        let sleeves =
            match look.Sleeves with
            | LongSleeves -> catalogue.LongSleevePart
            | ShortSleeves -> 0

        [| catalogue.HairParts[look.HairStyle]
           catalogue.Beards[look.BeardStyle].Part
           sleeves |]
        |> Array.filter (fun part -> part > 0)

    /// One slot's vectors. Slots without an athlete stay zero, which draws nothing optional and a black kit.
    let slot (catalogue: DressCatalogue) (athlete: DressedAthlete) : Vector4[] =
        let look, outfit = athlete.Look, athlete.Outfit

        let skin =
            catalogue.SkinTones[Math.Clamp(look.SkinTone, PlayerLook.LightestSkin, PlayerLook.DarkestSkin) - 1]

        let beard = catalogue.Beards[look.BeardStyle]

        [| Vector4(outfit.Shirt, patternCode outfit.Pattern)
           Vector4(outfit.Secondary, float32 outfit.Number)
           Vector4(outfit.Trim, 0.0f)
           Vector4(outfit.Shorts, 0.0f)
           Vector4(outfit.Socks, 0.0f)
           Vector4(skin, catalogue.Builds[look.Build])
           Vector4(catalogue.HairColours[look.HairColour], beard.Threshold)
           Vector4(colourOr Vector3.Zero look.BootColour, beard.Shadow)
           Vector4(colourOr Vector3.One look.BootAccent, 0.0f)
           Vector4(outfit.NumberFill, 0.0f)
           Vector4(outfit.NumberOutline, 0.0f)
           Vector4(statureScale catalogue athlete.HeightCm, 0.0f, 0.0f, 0.0f) |]

    /// The buffer layout and surface word as the scene shader compiles them in.
    let shaderConstants =
        $"const DRESS_HEADER: u32 = {HeaderVectors}u;\nconst DRESS_SLOT: u32 = {SlotVectors}u;\n"
        + $"const DRESS_SKIN_TONES: u32 = {LayoutVectors}u;\nconst MATERIAL_BITS: u32 = {AthleteMaterial.MaterialBits}u;\n"
        + $"const INWARD_FACE: u32 = {AthleteMaterial.InwardFace}u;\n"

    /// The whole buffer: the header, then one slot per scene root.
    let pack (catalogue: DressCatalogue) (slots: DressedAthlete voption[]) : Vector4[] =
        let packed = Array.zeroCreate<Vector4> (HeaderVectors + slots.Length * SlotVectors)
        let head = header catalogue
        Array.blit head 0 packed 0 head.Length

        slots
        |> Array.iteri (fun index athlete ->
            match athlete with
            | ValueSome athlete ->
                let vectors = slot catalogue athlete
                Array.blit vectors 0 packed (HeaderVectors + index * SlotVectors) SlotVectors
            | ValueNone -> ())

        packed
