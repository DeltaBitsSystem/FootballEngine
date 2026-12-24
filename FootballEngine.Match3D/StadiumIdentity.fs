namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open FootballEngine
open FootballEngine.Domain

/// What decides the home ground's look: what the club has built and its colours (linear RGB).
type StadiumIdentity =
    {
        Plan: StadiumPlan
        Primary: Vector3
        Secondary: Vector3
        /// Skin tone (from 0, lightest first) and hair colour of the people the stands are filled with.
        Locals: struct (int * HairColour)[]
    }

module StadiumIdentity =
    let private srgbChannel (value: int) =
        let c = float32 value / 255.0f

        if c <= 0.04045f then
            c / 12.92f
        else
            MathF.Pow((c + 0.055f) / 1.055f, 2.4f)

    /// Colours arrive as 0xAARRGGBB; a zero alpha byte means the club has no authored kit colour.
    let linearOfPacked (packed: uint32) (fallback: Vector3) =
        if packed >>> 24 = 0u then
            fallback
        else
            Vector3(
                srgbChannel (int ((packed >>> 16) &&& 0xFFu)),
                srgbChannel (int ((packed >>> 8) &&& 0xFFu)),
                srgbChannel (int (packed &&& 0xFFu))
            )

    /// The look-dev renders use this red and white, so an unbranded ground matches the reference images.
    let defaultPrimary = linearOfPacked 0xFFE2353Bu Vector3.One
    let defaultSecondary = Vector3.One

    /// Without a country to take after, the crowd is an even mix of everyone.
    let private anyone =
        [| for id in 1..200 -> PlayerLook.derive LookProfile.neutral (PlayerId id) |]

    let create plan primary secondary (locals: PlayerLook[]) =
        { Locals =
            (if locals.Length = 0 then anyone else locals)
            |> Array.map (fun look -> struct (look.SkinTone - PlayerLook.LightestSkin, look.HairColour))
          Plan = plan
          Primary = linearOfPacked primary defaultPrimary
          Secondary = linearOfPacked secondary defaultSecondary }

    let neutral = create (Stadium.forCapacity 0 30000) 0u 0u Array.empty

    let private luminance (colour: Vector3) =
        Vector3.Dot(colour, Vector3(0.2126f, 0.7152f, 0.0722f))

    let private paleLuminance = 0.7f
    /// Above this a light colour is a colour in its own right: a yellow club keeps yellow seats, cream still swaps.
    let private paleSaturation = 0.55f
    let private darkLuminance = 0.35f

    let private saturation (colour: Vector3) =
        let high = max colour.X (max colour.Y colour.Z)
        let low = min colour.X (min colour.Y colour.Z)
        if high > 0.0f then (high - low) / high else 0.0f

    /// A club in white does not sit its crowd on fifty thousand white seats: the mass takes the dark colour and the
    /// pale one becomes the accent. Anything less than a pale shirt over a dark second colour keeps the kit's order.
    let seatPalette (identity: StadiumIdentity) =
        if
            luminance identity.Primary > paleLuminance
            && saturation identity.Primary < paleSaturation
            && luminance identity.Secondary < darkLuminance
        then
            identity.Secondary, identity.Primary
        else
            identity.Primary, identity.Secondary
