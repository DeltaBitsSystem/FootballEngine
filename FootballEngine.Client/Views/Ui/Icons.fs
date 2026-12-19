namespace FootballEngine.Views

open Fenix.Core
open Fenix.Controls
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Icons

module UiIcons =

    let glyph (kind: IconKind) : IconGlyph = Icons.glyph kind

    let draw (kind: IconKind) (size: float32) (color: Color) : Element =
        Icon.view (glyph kind) [ width size; height size; shrink 0f; foreground color ]
