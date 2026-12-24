namespace FootballEngine.Client.Match3D

open System.Numerics
open FootballEngine.Core.Match


/// The light a match is played in, made from the authored clear day and the weather the engine drew for the fixture.
module MatchSky =
    // The corner lamp whose shadows are drawn sharp. Low enough to throw a shadow a man's height long, high enough to
    // clear the roofs. The other three are in EnvironmentLighting.wgsl.
    let private lampDirection = Vector3.Normalize(Vector3(-0.62f, 0.62f, 0.48f))

    // Four lamps light the grass a little more than the sun does at the same exposure: against dark stands a pitch lit
    // exactly like the day read as a dull evening. A touch cooler than daylight.
    let private lampRadiance = Vector3(1.14f, 1.20f, 1.28f)

    // Rain clouds let through a trace of a sun: enough to model a face, too little for a shadow with an edge.
    let private cloudedSun = 0.16f

    // An overcast sky is brighter than a blue one, and a camera opens its iris under it by most of a stop.
    let private cloudedSky = 1.75f

    let ofEnvironment (day: SunState) (environment: MatchEnvironment) : SunState =
        let raining = environment.Moisture >= MatchEnvironment.Raining
        let wet = if raining then 1.0f else 0.0f

        // A drizzle and a downpour both read as rain on a screen, so the lightest starts well above nothing.
        let rain =
            if raining then
                0.35f + 0.65f * float32 environment.Moisture
            else
                0.0f

        let sky =
            { day with
                Cloud = wet
                Wet = wet
                Rain = rain }

        if environment.Night then
            { sky with
                Direction = lampDirection
                Radiance = lampRadiance
                Night = 1.0f }
        elif raining then
            { sky with
                Radiance = day.Radiance * cloudedSun
                EnvironmentIntensity = day.EnvironmentIntensity * cloudedSky }
        else
            sky

    /// The fixture's own weather, or the one a capture run asked for.
    let shown (environment: MatchEnvironment) =
        match ViewerDiagnostics.skyPin () with
        | ValueNone -> environment
        | ValueSome(struct (night, rain)) ->
            { environment with
                Night = night
                Moisture = if rain then 0.8 else 0.0 }
