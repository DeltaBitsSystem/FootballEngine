namespace FootballEngine.Core.Tests.Systems.Team

open Expecto
open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// Two defenders guard zones either side of the pitch's centre line, 30 m from their goal; one opponent striker
/// moves. Positions are in the defending side's attacking frame: own goal at x = -52.5.
module MarkingTests =

    let private cfg = BalanceConfig.defaultConfig.Positioning

    // The two-defender scenes test whom a marker follows; with a spare man one of the two would mark nobody.
    let private followCfg = { cfg with ManToManSpareMen = 0 }
    let private left, right, striker = 3, 4, 9

    type private Scene =
        { Frame: TeamFrame
          OpponentFrame: TeamFrame
          Anchors: PositionPoint[]
          Positions: PositionPoint[]
          Opponents: PositionPoint[] }

    let private scene () =
        let world = TestBuilders.minimalWorld ()
        let frame = (MatchWorld.team world ClubSide.Home).Frame
        let opponentFrame = (MatchWorld.team world ClubSide.Away).Frame
        let far = FPoint.ofXY 40.0 0.0
        let anchors = Array.create frame.SlotCount far
        anchors[left] <- FPoint.ofXY -22.5 -12.0
        anchors[right] <- FPoint.ofXY -22.5 12.0

        { Frame = frame
          OpponentFrame = opponentFrame
          Anchors = anchors
          Positions = Array.copy anchors
          Opponents = Array.create opponentFrame.SlotCount far }

    /// Who marks the striker after one update from `previous`, as the defender slot or -1.
    let private markerUnder tight (marking: Marking) (s: Scene) (strikerAt: PositionPoint) (previous: int[]) =
        s.Opponents[striker] <- strikerAt

        let marked =
            DefensiveShape.assign
                followCfg
                marking
                tight
                s.Frame
                s.Anchors
                s.Positions
                previous
                [| left; right |]
                s.OpponentFrame
                s.Opponents
                [| striker |]
                -1
                0.0
                0.0

        if marked[left] = striker then left
        elif marked[right] = striker then right
        else -1

    let private markerOf = markerUnder 0UL

    let private markedBy (s: Scene) defender =
        Array.init s.Frame.SlotCount (fun slot -> if slot = defender then striker else -1)

    let private noMarks (s: Scene) = Array.create s.Frame.SlotCount -1

    let tests =
        testList
            "Marking"
            [ test "a zonal side hands a man over when he walks into the next zone" {
                  let s = scene ()
                  let first = markerOf Marking.Zonal s (FPoint.ofXY -20.0 -10.0) (noMarks s)
                  Expect.equal first left "the man in the left zone is the left defender's"
                  let next = markerOf Marking.Zonal s (FPoint.ofXY -20.0 10.0) (markedBy s left)
                  Expect.equal next right "in the right zone he is the right defender's"
              }

              test "a man-marking side keeps its man when he walks into the next zone" {
                  let s = scene ()
                  let first = markerOf Marking.ManToMan s (FPoint.ofXY -20.0 -10.0) (noMarks s)
                  Expect.equal first left "the nearest man takes him"
                  let next = markerOf Marking.ManToMan s (FPoint.ofXY -20.0 10.0) (markedBy s left)
                  Expect.equal next left "his marker follows him across"
              }

              test "a man-marker takes a man far from any zone and behind the ball" {
                  let s = scene ()
                  // Upfield of both zones, 58 m from the goal he defends.
                  let deep = FPoint.ofXY 5.0 -5.0
                  Expect.equal (markerOf Marking.Zonal s deep (noMarks s)) -1 "no zone reaches him"
                  Expect.equal (markerOf Marking.ManToMan s deep (noMarks s)) left "the nearest man goes with him"

                  Expect.equal
                      (markerOf Marking.ManToMan s (FPoint.ofXY 20.0 -5.0) (markedBy s left))
                      -1
                      "but nobody follows him to the other half and leaves the shape"
              }

              test "a mixed side holds its man in the box and hands him over outside it" {
                  let s = scene ()
                  // 12 m from goal: inside MixedManRange.
                  let boxLeft, boxRight = FPoint.ofXY -41.0 -5.0, FPoint.ofXY -41.0 5.0
                  Expect.equal (markerOf Marking.Mixed s boxLeft (markedBy s left)) left "assigned to the left"
                  Expect.equal (markerOf Marking.Mixed s boxRight (markedBy s left)) left "held across in the box"
                  // 32 m from goal: outside it.
                  let outRight = FPoint.ofXY -20.0 10.0
                  Expect.equal (markerOf Marking.Mixed s outRight (markedBy s left)) right "handed over outside the box"
              }

              test "a man-marking side leaves its deepest defender free to sweep, and only him" {
                  let world = TestBuilders.minimalWorld ()
                  let frame = (MatchWorld.team world ClubSide.Home).Frame
                  let opponentFrame = (MatchWorld.team world ClubSide.Away).Frame
                  let sweeper, forward = 2, 8
                  let anchors = Array.create frame.SlotCount (FPoint.ofXY 40.0 0.0)
                  anchors[sweeper] <- FPoint.ofXY -40.0 0.0
                  anchors[left] <- FPoint.ofXY -25.0 -10.0
                  anchors[right] <- FPoint.ofXY -25.0 10.0
                  let opponents = Array.create opponentFrame.SlotCount (FPoint.ofXY 40.0 0.0)
                  // The forward stands at the sweeper's spot: nearest to him, so only the spare rule keeps him free.
                  opponents[forward] <- FPoint.ofXY -38.0 0.0
                  opponents[striker] <- FPoint.ofXY -25.0 -8.0
                  opponents[10] <- FPoint.ofXY -25.0 8.0

                  let assign spare =
                      DefensiveShape.assign
                          { cfg with ManToManSpareMen = spare }
                          Marking.ManToMan
                          0UL
                          frame
                          anchors
                          (Array.copy anchors)
                          (Array.create frame.SlotCount -1)
                          [| sweeper; left; right |]
                          opponentFrame
                          opponents
                          [| forward; striker; 10 |]
                          -1
                          0.0
                          0.0
                      |> Array.copy

                  let withSpare = assign 1
                  Expect.equal withSpare[sweeper] -1 "the deepest defender marks nobody"
                  Expect.isTrue (withSpare[left] >= 0 && withSpare[right] >= 0) "the others still take men"
                  let without = assign 0
                  Expect.equal without[sweeper] forward "without a spare the deepest takes the man beside him"
              }

              test "a man held on to is marked tighter than a man in a zone" {
                  let opponent = FPoint.ofXY -30.0 0.0

                  let gapOf tight =
                      let spot = DefensiveShape.markPoint cfg tight opponent -10.0 0.0
                      sqrt ((spot.X - opponent.X) ** 2.0 + (spot.Y - opponent.Y) ** 2.0)

                  Expect.isLessThan (gapOf true) (gapOf false) "man-marking stands closer"

                  Expect.isTrue
                      (DefensiveShape.holdsMan cfg Marking.ManToMan opponent)
                      "man-to-man holds a man near its goal"

                  Expect.isFalse (DefensiveShape.holdsMan cfg Marking.Zonal opponent) "zonal never holds"
              }

              test "a side told to defend deep still walks up behind its own attack" {
                  let world = TestBuilders.minimalWorld ()
                  let frame = (MatchWorld.team world ClubSide.Home).Frame
                  let active = MatchWorld.activeSlots frame

                  let lastLine lineHeight =
                      let targets =
                          Array.init frame.SlotCount (fun slot -> FPoint.ofXY (float slot * 4.0 - 30.0) 0.0)

                      AttackingShape.blockInto cfg frame active lineHeight 40.0 35.0 targets

                      active
                      |> Array.filter (fun slot -> frame.SlotRoles[slot] <> SlotRole.Goalkeeper)
                      |> Array.map (fun slot -> targets[slot].X)
                      |> Array.min

                  let ordinary = lastLine (float cfg.OrdinaryLine)
                  let deep = lastLine (float cfg.OrdinaryLine - 14.0)
                  Expect.isLessThan deep ordinary "the order still shows"
                  Expect.isGreaterThan deep (ordinary - 7.0) "but less than half of it holds with the ball"
              }

              test "a man under a tight-mark order is marked wherever he is, even by a zonal side" {
                  let world = scene ()
                  let away = FPoint.ofXY 10.0 25.0
                  let nobody = Array.create world.Frame.SlotCount -1
                  Expect.equal (markerOf Marking.Zonal world away nobody) -1 "a zonal side leaves a man that far away"

                  Expect.notEqual
                      (markerUnder (1UL <<< striker) Marking.Zonal world away nobody)
                      -1
                      "the order gives him a marker"

                  Expect.equal
                      (markerUnder (1UL <<< 8) Marking.Zonal world away nobody)
                      -1
                      "an order about somebody else changes nothing for him"
              } ]
