# How a match looks and sounds alive

The match engine decides everything that happens. The viewer turns what the engine publishes into bodies that move, a ball that rolls and sounds. This guide says who decides what, where each part lives and how to check it.

## Who decides what

The engine owns where every player is, how fast he goes, which way he faces, when a boot meets the ball and where the ball is. The viewer owns joints and sounds. Apart from a kick's half step, a goalkeeper's dive and a fall, all below, it never moves a player from where the engine put him, never delays a kick and never changes a result. A match gives the same event hash whether or not anybody watches it.

The live viewer shows the match one second behind the engine. That second lets a player prepare a kick the viewer already knows about, so the foot arrives when the ball leaves.

## Bodies

| Part | File in `FootballEngine.App/Animation/` | What it does |
|---|---|---|
| Plan | `ActorPlanner.fs`, `TaskPlanner.fs` | What each player is doing at a tick: his root, his gaze and the touches he is about to make |
| Pose | `MotionMatching.fs` | Picks the stretch of the motion database closest to what the engine asks for; the database holds 60 poses a second |
| Feet | `Footwork.fs` | A foot that lands stays exactly where it landed until it leaves |
| Weight and gaze | `MotionBiomechanics.fs` | Leans the body with its acceleration, turns head and shoulders towards what he looks at |
| Contacts | `BodyFall.fs` | Staggers, slides and the arm that holds a rival off |

The engine publishes two things only for the viewer. `Match/Simulator/Attention.fs` says where each player looks: at the ball, over a shoulder, at the nearest rival or up the pitch when he carries it. `GuardConfig` says when a defender or a keeper goes low and ready. Neither draws from a random stream of the match.

The engine lets a man strike the ball whichever way he faces: on 2026-12-24, over 113 kicks of four matches, half of them left at more than 80 degrees from his chest. So the viewer has him set himself first. Over the last half second before the touch he turns to the line the ball will leave on and moves up to 40 cm, so that it lies where the clip's boot meets it, and half a second later he is back on the engine's root. `MotionMatching.fs` picks one of 39 kicks by the speed of the ball and by the side and pace he arrives from: a pass with the side of the foot, a driven one, or a shot with the instep. The `Address*` and `Strike*` values of `MotionMatchingConfig.fs` hold the times and limits.

A goalkeeper's dive is the viewer's own flight. The engine commits his gloves to a point about 0.6 seconds ahead and leaves him almost where he stood, so the viewer picks the nearest of 24 authored dives, mirrored for the other side, turns it to the ball and carries him along it: a step, a push-off, a free fall at real gravity, a landing on his side. Up again he goes back to where the engine has him at a jog. For those three or four seconds he can be drawn up to about 2.5 metres from the engine's position. Nothing in the match reads the drawn one.

A fall is authored too: forward onto the hands, onto the side, or back onto the seat. The viewer picks the one nearest the push, turns him the rest of the way and starts it on the tick of the contact. The engine still carries him while he goes over; he lies until it lets him up, which after an injury can be a minute, and then gets up over two seconds: hands and knees, one foot under him, a hand on that thigh, the back last. If the engine moves him before he is quite straight, the rest becomes a step. There are three falls, so two men who go down together can fall alike.

A goal is felt by everybody on the pitch. The engine already sends the scorer to the corner, his side after him and the other side back; `Celebration.fs` gives each man a gesture over his run or his stand: arms out, a finger to the stand, fists, applause and a hand on the scorer's shoulder, or hands on the head, the hips and the face. Which one, when he starts and how fast he does it come from the player and the goal, so a replay shows the same and the match's random streams are not read. In about three goals of five the men round the scorer jump together.

A player with nothing to do stands up straight: legs almost straight, weight on one leg and then the other, hands at his sides or on his hips. Each man keeps his own timing. When he defends he goes back to a ready crouch. `CarriageConfig` in `FootballEngine.App/Animation/Carriage.fs` holds the angles and times.

Turning has a cost in the engine itself: a player at a sprint cannot turn as fast as one who stands, so he brakes before a sharp turn. That does change play, and `MovementConfig` in `BalanceConfig.fs` holds the rates.

The motion database, `motion-db.bin`, mixes motion capture with clips keyed for this project: runs, walks, sideways and backward steps, turns, starts, stops, guards, kicks and keeper footwork. `FootballEngine.Client/Assets/MatchViewer/LICENSES.md` lists which is which.

## The ball

A carrier in open space knocks the ball ahead and lets it run for two or three strides, depending on his speed and on the room around him (`BalanceConfig.Ball.Carry*`). Near a rival he touches it at every step.

A ball out of play used to jump to the restart spot. Now it rolls on, and comes back along `Match/BallReturn.fs`. Only the viewer sees that path: for the rules, the ball is already at the spot.

Whoever takes a long goal kick or free kick stands back from the ball and runs up to it.

## Sounds

`FootballEngine.App/Audio/` holds three parts:

* `SoundBank.fs` makes every sound from noise and vibrating modes when the first match opens. There are no recordings. It takes about half a second on the development machine, on another thread.
* `MatchCues.fs` listens to the frames the viewer draws and says what is heard between two of them: a touch, a kick, a header, gloves, a bounce, a post, the net, the whistle, a goal, a chance that goes wide. A jump to another moment is silent.
* `MatchSound.fs` plays those cues from where they happen on the pitch, and moves the crowd between a murmur and a roar as the ball nears a goal.

Fenix does the mixing and talks to the sound card (`Fenix.Platform.AudioMixer`, `Fenix.Platform.Sdl.SdlAudioOutput`). A computer without a sound card plays the match in silence. Volume and crowd have their own settings.

## Checking it

```bash
dotnet build Tools/MatchViewer3D/StadiumRendererProbe.fsproj -c Release
dotnet Tools/MatchViewer3D/bin/Release/net11.0/StadiumRendererProbe.dll --motion-audit <folder> <from second> <seconds> <seed>
python3 Tools/MatchViewer3D/motion_audit_report.py <folder> [<folder> ...]
```

The audit poses every player of a stretch of real play at 60 frames a second and writes one row per pose, touch and ball frame. The report needs NumPy and says how often joints jump, how far planted feet slide, how the body leans and how often players look round. For three stretches of 90 seconds (seeds 1, 2 and 3) on 2026-12-22 it read 404,925 poses: 0.78 joint jumps per thousand poses and planted feet still in 95 to 97 % of frames.

A number does not replace looking. `FootballEngine.Client --viewer-scenes <folder> --viewer-motion <recipe.json>` writes consecutive frames of the ball, the carrier or any player from a camera that follows him. A recipe is a list of sequences:

```json
{"sequences": [{"name": "carry", "second": 63, "subject": "carrier", "eye": [3.2, 1.6, 4.4],
                "target": [0, 0.8, 0], "fov": 42, "frames": 16, "fps": 8}]}
```

## What is missing

* The eyes do not move on their own: the player rig has no eye bones, so a glance is the head and the shoulders.
* The engine chooses where the ball is struck. When that is more than 40 cm from where a man could kick it, his leg reaches for the rest and his hips sink.
* A ball taken down and struck by the same foot within a quarter of a second leaves no time for a backswing, and the knee jerks. It was 2 kicks in 113.
* Nobody has judged the sounds with a panel of listeners. The tests check that they are whole, never clip and loop without a seam.
* A shot the engine tells of less than about 0.3 seconds ahead leaves a goalkeeper no time to get off the ground, and he is still going down when the ball passes him.
* The viewer does not put a caught ball in a diver's gloves: it is drawn where the engine has it, which is nearer his feet.
* Players take a goal with their arms, heads and trunks only: nobody slides on his knees or embraces another man, and nobody protests a decision to the referee.
