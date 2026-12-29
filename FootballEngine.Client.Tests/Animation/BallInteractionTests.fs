namespace FootballEngine.Client.Tests.Animation

open System
open System.IO
open System.Numerics
open Expecto
open FootballEngine
open FootballEngine.Core.Match
open FootballEngine.Client.Animation
open FootballEngine.Client.Match3D

module BallInteractionTests =
    let private config = BallInteractionConfig.defaultConfig
    let private animation = AnimationConfig.defaultConfig
    let private matching = MatchingConfig.defaultConfig

    let private assetDirectory =
        Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer")

    let private loaded =
        lazy
            (let character =
                match CharacterAsset.load (Path.Combine(assetDirectory, "player.glb")) with
                | Ok value -> value
                | Error error -> failtestf "character failed validation: %s" error

             match MotionDatabase.load (Path.Combine(assetDirectory, "motion-db.bin")) with
             | Ok db -> character.Rig, db
             | Error error -> failtestf "motion database failed validation: %A" error)

    let private sampleTouch family surface leftFoot tick point centre incoming outgoing : BallTouch =
        { TaskId = uint64 tick
          Actor = PlayerId 10
          LeftFoot = leftFoot
          Family = family
          Surface = surface
          Tick = tick
          Point = point
          Centre = centre
          Incoming = incoming
          Outgoing = outgoing }

    let tests =
        testList
            "BallInteraction"
            [ testCase "Core selects realistic boot surfaces for sprint dribbles, cuts, stops and receptions" (fun _ ->
                  // Facing +X (0 rad): right foot outward is -Y, inward is +Y.
                  let sprintCarry =
                      BallFootContact.chooseCarrySurface ContactFoot.Right 0.0 3.2 0.0 4.0 -0.2

                  Expect.equal sprintCarry TouchSurface.Outside "running carry pushes with outside of forefoot"

                  let inwardCut =
                      BallFootContact.chooseCarrySurface ContactFoot.Right 0.0 3.0 0.0 2.0 2.2

                  Expect.equal inwardCut TouchSurface.Inside "cutting inward across the body uses inside of boot"

                  let dragBack =
                      BallFootContact.chooseCarrySurface ContactFoot.Right 0.0 3.0 0.0 -1.5 0.0

                  Expect.equal dragBack TouchSurface.Sole "reversing direction drags under the sole"

                  let deadStop =
                      BallFootContact.chooseReceiveSurface ContactFoot.Left 0.0 0.0 6.0 0.0 0.3 0.0

                  Expect.equal deadStop TouchSurface.Sole "killing a fast rolling pass traps under the sole"

                  let aerialTrap =
                      BallFootContact.chooseReceiveSurface ContactFoot.Left 0.0 0.55 6.0 0.0 1.5 0.0

                  Expect.equal aerialTrap TouchSurface.VolleyInside "high reception uses aerial inside surface")

              testCase
                  "three-phase kinematics gives C1 backswing, positive impact velocity and follow-through"
                  (fun _ ->
                      let dir = Vector3.UnitZ

                      let dribble =
                          sampleTouch
                              MotionFamily.Dribble
                              TouchSurface.Outside
                              false
                              100
                              (Vector3(0.0f, 0.11f, 0.35f))
                              (Vector3(0.0f, 0.11f, 0.46f))
                              (Vector3(0.0f, 0.0f, 3.0f))
                              (Vector3(0.0f, 0.0f, 4.5f))

                      let struct (atImpact, wImpact) =
                          BallInteraction.phaseKinematics config dribble TouchSurface.Outside 0.0f 1.0f dir

                      Expect.floatClose Accuracy.high (float (atImpact.Length())) 0.0 "exact contact at tau = 0"
                      Expect.floatClose Accuracy.high (float wImpact) 1.0 "full surface weight at contact"

                      let struct (pre, _) =
                          BallInteraction.phaseKinematics config dribble TouchSurface.Outside -0.08f 1.0f dir

                      let struct (post, _) =
                          BallInteraction.phaseKinematics config dribble TouchSurface.Outside 0.06f 1.0f dir

                      Expect.isLessThan pre.Z -0.015f "pre-swing pulls behind the ball before impact"
                      Expect.isGreaterThan post.Z 0.015f "follow-through carries forward past impact"
                      Expect.isGreaterThan post.Y 0.0f "follow-through lifts naturally"

                      // Finite-difference C1 velocity check across tau = 0.
                      let eps = 0.001f

                      let struct (minus, _) =
                          BallInteraction.phaseKinematics config dribble TouchSurface.Outside -eps 1.0f dir

                      let struct (plus, _) =
                          BallInteraction.phaseKinematics config dribble TouchSurface.Outside eps 1.0f dir

                      let vLeft = (atImpact.Z - minus.Z) / eps
                      let vRight = (plus.Z - atImpact.Z) / eps
                      Expect.isGreaterThan vLeft 1.0f "boot accelerates forward into the ball"

                      Expect.isLessThan
                          (abs (vLeft - vRight))
                          0.01f
                          $"velocity is C1 continuous at impact (left={vLeft:F4}, right={vRight:F4})")

              testCase "receptions cushion backward along incoming momentum and sole traps clear the ball" (fun _ ->
                  // Ball arrives traveling along -Z (towards the player).
                  let incoming = Vector3(0.0f, 0.0f, -8.0f)
                  let dir = Vector3.UnitZ

                  let receive =
                      sampleTouch
                          MotionFamily.Reception
                          TouchSurface.Inside
                          true
                          100
                          (Vector3(0.0f, 0.11f, 0.45f))
                          (Vector3(0.0f, 0.11f, 0.56f))
                          incoming
                          (Vector3(0.0f, 0.0f, 1.0f))

                  let struct (pre, _) =
                      BallInteraction.phaseKinematics config receive TouchSurface.Inside -0.08f 1.0f dir

                  let struct (post, _) =
                      BallInteraction.phaseKinematics config receive TouchSurface.Inside 0.07f 1.0f dir

                  Expect.isGreaterThan pre.Z 0.01f "receiving foot meets the incoming ball ahead of contact"
                  Expect.isLessThan post.Z -0.01f "receiving foot retreats after contact to cushion momentum"

                  let soleTouch =
                      { receive with
                          Family = MotionFamily.Dribble
                          Surface = TouchSurface.Sole }

                  let struct (approach, _) =
                      BallInteraction.phaseKinematics config soleTouch TouchSurface.Sole -0.10f 1.0f dir

                  Expect.isGreaterThan approach.Y 0.025f "sole trap arcs over the side of the ball on approach"

                  let soleTarget =
                      BallInteraction.bootSoleTarget
                          config
                          TouchSurface.Sole
                          false
                          1.0f
                          matching.BootLength
                          matching.BootHalfWidth
                          matching.BootContactHeight
                          0.0f
                          0.0f
                          (Vector3(0.0f, 0.11f, 0.45f))
                          (Vector3(0.0f, 0.11f, 0.56f))
                          dir

                  Expect.isGreaterThan soleTarget.Y 0.18f "sole target rests atop the ball crown without penetrating")

              testCase
                  "orientBoot shapes distinct anatomical orientations for Inside, Instep, Outside and Sole"
                  (fun _ ->
                      let dir = Vector3.UnitZ
                      let up = Vector3.UnitY

                      let struct (_, fwdInside) =
                          BallInteraction.orientBoot config TouchSurface.Inside true dir up dir 1.0f

                      let struct (_, fwdOutside) =
                          BallInteraction.orientBoot config TouchSurface.Outside true dir up dir 1.0f

                      let struct (_, fwdInstep) =
                          BallInteraction.orientBoot config TouchSurface.Instep true dir up dir 1.0f

                      let struct (_, fwdSole) =
                          BallInteraction.orientBoot config TouchSurface.Sole true dir up dir 1.0f

                      let yawInside = MathF.Atan2(fwdInside.X, fwdInside.Z)
                      let yawOutside = MathF.Atan2(fwdOutside.X, fwdOutside.Z)

                      Expect.isGreaterThan yawInside 0.7f "left Inside opens foot outward (> 40 deg)"
                      Expect.isLessThan yawOutside -0.2f "left Outside toes foot inward"
                      Expect.isLessThan fwdInstep.Y -0.35f "Instep locks toes downward in plantarflexion"
                      Expect.isGreaterThan fwdSole.Y 0.20f "Sole lifts toes in dorsiflexion over ball crown")

              testCase
                  "MotionMatcher shapes boot orientation, glance and sub-tick contact across dribble surfaces"
                  (fun _ ->
                      let rig, db = loaded.Force()

                      let runWithSurface surface =
                          let matcher =
                              match MotionMatcher.Create(db, rig, animation, matching) with
                              | Ok m -> m
                              | Error e -> failtestf "matcher failed: %s" e

                          let dt = animation.TickSeconds
                          let speed = 3.5f
                          let commit = 120
                          let actor = PlayerId 7

                          let rootAt tick : MotionRootSample =
                              let t = float32 tick * dt

                              let cycles =
                                  Gait.cyclesPerSecond
                                      BalanceConfig.defaultGait
                                      PhysicalMorphology.standard
                                      (float speed)

                              let phase = float32 (Gait.wrap (cycles * float t))

                              { Actor = actor
                                Generation = 0
                                Position = Vector3(speed * t, 0.0f, 0.0f)
                                Velocity = Vector3(speed, 0.0f, 0.0f)
                                Facing = 0.0f
                                AngularVelocity = 0.0f
                                Condition = 1.0f
                                GaitPhase = phase
                                Guard = GuardStance.Relaxed
                                AttentionTarget = ValueNone
                                Morphology = PhysicalMorphology.standard
                                Active = true }

                          let atCommit = MotionInput.vector (rootAt commit).Position
                          let ballCentre = atCommit + Vector3(0.42f, 0.11f, 0.10f)
                          let touchPoint = ballCentre - Vector3(0.11f, 0.0f, 0.0f)

                          let touch =
                              sampleTouch
                                  MotionFamily.Dribble
                                  surface
                                  false
                                  commit
                                  touchPoint
                                  ballCentre
                                  (Vector3(speed, 0.0f, 0.0f))
                                  (Vector3(speed + 0.8f, 0.0f, 0.0f))

                          let source =
                              { new IMotionPlanSource with
                                  member _.TryCopyPlan(_, time, plan) =
                                      plan <- ActorPlanner.initialize animation time.Tick (rootAt time.Tick)
                                      true

                                  member _.TryTouch(_, left, after, until, found) =
                                      if not left && touch.Tick > after && touch.Tick <= until then
                                          found <- touch
                                          true
                                      else
                                          false }

                          let scratch = PoseScratch rig
                          let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                          let mutable plan = ActorPlanner.initialize animation commit (rootAt commit)
                          let rootPos = atCommit
                          let facing = MotionInput.facing 0.0f

                          // Advance smoothly through approach to exact contact with sub-tick ball alignment.
                          for tick in commit - 16 .. commit do
                              let r = rootAt tick
                              plan <- ActorPlanner.initialize animation tick r

                              matcher.Evaluate(
                                  source,
                                  plan,
                                  { Tick = tick; Fraction = 0.0f },
                                  MotionInput.vector r.Position,
                                  facing,
                                  scratch,
                                  palette,
                                  0,
                                  ballWorld = ballCentre
                              )
                              |> ignore

                          let sole = FootContact.place rig.RightLeg scratch.World[rig.RightLeg.End] 1.0f
                          let soleWorld = Vector3.Transform(sole, Matrix4x4.CreateRotationY facing) + rootPos
                          let bootYaw = FootContact.yaw rig.RightLeg scratch.World[rig.RightLeg.End]
                          let headFwd = Vector3.TransformNormal(Vector3.UnitZ, scratch.World[rig.Head])
                          struct (soleWorld, touchPoint, bootYaw, headFwd.Y)

                      let struct (soleIn, ptIn, yawIn, headPitchIn) = runWithSurface TouchSurface.Inside
                      let struct (soleOut, ptOut, yawOut, _) = runWithSurface TouchSurface.Outside
                      let struct (soleTop, _, _, _) = runWithSurface TouchSurface.Sole

                      Expect.isLessThan (Vector3.Distance(soleIn, ptIn)) 0.13f "Inside dribble brings boot to the ball"

                      Expect.isLessThan
                          (Vector3.Distance(soleOut, ptOut))
                          0.17f
                          "Outside dribble brings boot flush to the ball without toe penetration"
                      // For right foot (side = -1): Inside turns foot more negative yaw (toe-out right) than Outside (toe-in left).
                      Expect.isLessThan
                          yawIn
                          (yawOut - 0.15f)
                          $"Inside yaw ({yawIn:F2}) turns out more than Outside ({yawOut:F2})"

                      Expect.isGreaterThan
                          soleTop.Y
                          (soleIn.Y + 0.05f)
                          "Sole touch elevates the boot onto the crown of the ball"

                      Expect.isLessThan headPitchIn 0.0f "player glances downward toward the ball at contact") ]
