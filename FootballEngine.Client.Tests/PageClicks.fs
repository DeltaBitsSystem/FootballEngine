/// Clicks on a page the way the window does: the page is laid out and the press goes to whatever is under the pointer.
module FootballEngine.Client.Tests.PageClicks

open Expecto
open Fenix.Core
open Fenix.Dsl
open Fenix.Elmish
open Fenix.Layout

let measure (content: string) (style: TextStyle) : TextMetrics =
    { Width = float32 content.Length * style.Size * 0.6f
      Height = style.Size
      Baseline = style.Size * 0.8f }

let rec private centreOf (content: string) (element: Element) (result: LayoutResult) : Point option =
    if element.Text = Some content then
        Some
            { X = result.Rect.X + result.Rect.Width / 2f
              Y = result.Rect.Y + result.Rect.Height / 2f }
    else
        Seq.zip element.Children result.Children
        |> Seq.tryPick (fun (child, childResult) -> centreOf content child childResult)

/// Presses the middle of the first text that reads `content` on a page of `size`.
let click (size: Size) (page: Element) (content: string) =
    let page = ElementTree.prepare Theme.Default page
    let layout = ToLayout.toLayoutNode measure page |> LayoutCompute.compute size

    let point =
        centreOf content page layout
        |> Option.defaultWith (fun () -> failtest $"'{content}' is not on the page")

    match
        HitTest.findChain page layout point
        |> List.tryPick (fun element -> element.OnClick)
    with
    | Some press -> press ()
    | None -> failtest $"nothing answers a click on '{content}'"
