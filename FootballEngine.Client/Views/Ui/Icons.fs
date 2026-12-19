namespace FootballEngine.Views

open System.Collections.Generic
open Fenix.Core
open Fenix.Dsl
open Fenix.Controls
open Fenix.Dsl.Props
open FootballEngine

module UiIcons =

    let private cache = Dictionary<IconKind, IconGlyph>()

    let glyph (kind: IconKind) : IconGlyph =
        lock cache (fun () ->
            match cache.TryGetValue kind with
            | true, glyph -> glyph
            | _ ->
                let glyph =
                    if IconData.filled kind then
                        Icon.ofSvgFilled (string kind) (IconData.paths kind)
                    else
                        Icon.ofSvg (string kind) (IconData.paths kind)

                cache[kind] <- glyph
                glyph)

    let draw (kind: IconKind) (size: float32) (color: Color) : Element =
        Icon.view (glyph kind) [ width size; height size; shrink 0f; foreground color ]
