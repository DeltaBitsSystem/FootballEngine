# A5, first step: player contact in the body

Before this change the viewer drew only the receiving end of a physical contact: the player who was hit staggered
or fell. The player who made the contact showed nothing. Core published every contact action as one
`PhysicalContact` family, so a shoulder challenge, a shield and a sliding tackle all looked the same to the viewer. A
foot-effector contact sent the boot toward the ball's predicted point even when that point was more than a metre
away.

## What changed

**Core publishes what each contact is.** `ContactActionPlanner` maps each contact action to its own motion family:

| Contact action | Motion family | Effector | Point |
|---|---|---|---|
| Shoulder challenge | `Challenge` | Body | the challenged player |
| Shield | `Shield` | Body | the nearest opponent |
| Contain | `Contain` | Body | the carrier |
| Standing tackle | `Tackle` | Foot | the ball |
| Sliding tackle | `SlidingTackle` | Foot | the ball |
| Trap | `Trap` | Foot | the ball one subtick on |
| Strike | `FootStrike` | Foot | the ball |
| Header | `Header` | Head | the ball |

`PhysicalContact` is removed from `MotionFamily`. The point of a body contact is read from the world when the action
is prepared. Nothing in Core reads it back, and motion evidence is not in the event hash, so the hash is unchanged
(`da8ff226409d5dac`).

**The viewer gives each contact a body** (`TaskPlanner.sealBody`, `BodyFall`). A fall or stagger still outranks the
contact the player was making.

- **Brace** (challenge, shield, contain):
  - the chest leans into the other player by `BracePitch` and turns by up to `BraceTwist`, so the near shoulder leads;
  - the hips drop by `BraceDrop`;
  - the near hand goes out toward him as an arm bar.
- **Lunge** (standing tackle): the chest leans over the ball by `LungePitch` and the hips drop by `LungeDrop`, while
  the tackling boot keeps its target.
- **Slide** (sliding tackle): the hips drop as low as the leading leg needs to reach the ball nearly straight, never
  more than `SlideDrop`. The leading boot keeps its target on the ball. The trailing foot tucks in behind its hip with
  the knee turned outward, the chest leans back by `SlidePitch`, and the trailing hand props the body on the pitch.
- Every contact builds up over at least `ContactRampSeconds` and eases out through Core's recovery.
- Arm solves are blended joint by joint with the captured arm by the contact's weight, so the arm does not snap back
  when a contact ends.
- **Trap**: no foot task. The receiving touch comes from the ball system's own `Reception` evidence, which is timed
  to the real contact.

## Measurements

The corpus meter covers the first half of seed 1 (`matched-a5.json`, against `matched-a4.json`). The window
classification changed with the new families, so per-kind rows are not strictly like for like.

| | A4 | A5 |
|---|---|---|
| Maximum contact error | 2.45 m | 0.61 m |
| Tackle windows: contact error | 128 cm | 1 cm |
| Dribble windows: contact error | 129 cm | 3 cm |
| Reception windows: contact error | 176 cm | no foot contact sampled |
| Pops, all windows | 6 | 3 |
| Skate, all windows | 0.03 m | 0.06 m |

The first version of the brace popped 15 times in the tackle windows. The traced joints were the fingers at the end
of each shield. The cause was the arm solve stopping. Joint-by-joint blending and the minimum ramp brought the tackle
windows to 0 pops.

The remaining 0.61 m error is one carry touch. Core announces it one subtick ahead, with the ball 0.93 m from the
hip, beyond the leg's reach. That is a question of Core's carry reach, not of the animation.

The close-up capture of a duel in the demo career shows the challenge. The defender is side-on and low, with his
near arm on the carrier. The carrier widens his stance and opens his arms to shield the ball.

## Tests

In `FootballEngine.Client.Tests`, `FallPose`, on both the procedural and the matched pose paths:

- a shoulder challenge moves the head toward the other player and lowers the hips, and the feet stay planted;
- the near hand goes at least 10 cm further toward the other player;
- after its recovery a body contact leaves the base pose;
- a standing tackle drops the hips and moves the head over the ball;
- a sliding tackle sits the hips down at least 30 cm, puts the leading boot within 3 cm of the ball, keeps the head
  up, and nothing goes through the pitch.

In `contact ranking`: a fall outranks a challenge. Each family maps to its body, and a slide records its leading leg.

`ProceduralMotion` now runs standing and sliding tackles through the boot-contact test as well.

## What is missing

- Core keeps a sliding tackler down only until the action ends, 0.4 s after contact. The viewer follows Core, so the
  slide gets up faster than a player would. Making it longer is a Core balance change.
- A shield is re-announced every half second while it lasts, and each announcement leans in again. The body pumps
  rather than holding a steady lean.
- No sliding tackle or shoulder challenge happened in the demo match, so those two were checked in the tests and in
  the corpus meter but not in a close-up capture.
- Receptions still use locomotion plus IK, with no captured trap.
