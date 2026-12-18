module FootballEngine.Client.Tests.EntityLinkTests

open Expecto
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Layout
open FootballEngine
open FootballEngine.Views

let private measure (content: string) (style: TextStyle) : TextMetrics =
    { Width = float32 content.Length * style.Size * 0.6f
      Height = style.Size
      Baseline = style.Size * 0.8f }

let private widthOf (content: string) (style: TextStyle) = (measure content style).Width

let tests =
    testList
        "EntityLink"
        [ test "a flexed link leaves the text beside it its full width" {
              let role = "Head Coach"
              let roleStyle = Palette.body 11.5f Palette.textMuted

              let row =
                  hstack
                      [ width 600f; gap 8f ]
                      [ Ui.staffLink
                            "Dante Acosta"
                            (StaffId 1)
                            (Palette.bodyBold 12.5f Palette.textMain)
                            ignore
                            [ flex 1f ]
                        Ui.label roleStyle role [] ]

              let layout =
                  ToLayout.toLayoutNode measure row
                  |> LayoutCompute.compute { Width = 600f; Height = 40f }

              let link = layout.Children[0].Rect
              let label = layout.Children[1].Rect

              Expect.isGreaterThanOrEqual label.Width (widthOf role roleStyle - 0.5f) "the role is not elided"
              Expect.floatClose Accuracy.medium (float (link.Width + label.Width + 8f)) 600.0 "the link takes the rest"
          } ]
