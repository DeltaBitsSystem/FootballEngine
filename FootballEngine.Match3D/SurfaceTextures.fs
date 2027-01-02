namespace FootballEngine.Client.Match3D

open System.IO
open Fenix.Engine.Core

/// The three textures of a surface, as `fenix textures` leaves them for the card.
type SurfaceTextures =
    {
        Color: TextureData
        /// The normal in red, green and blue and the roughness in alpha.
        Relief: TextureData
        /// Occlusion, roughness, and metal or, on the turf, the height of the canopy.
        Surface: TextureData
    }

module SurfaceTextures =
    let load (path: string) : Result<SurfaceTextures, string> =
        match TextureFile.load path with
        | Error error -> Error(AssetError.describe error)
        | Ok textures ->
            match Map.tryFind "color" textures, Map.tryFind "relief" textures, Map.tryFind "surface" textures with
            | Some color, Some relief, Some surface ->
                Ok
                    { Color = color
                      Relief = relief
                      Surface = surface }
            | _ -> Error $"{Path.GetFileName path} does not hold a colour, a relief and a surface."
