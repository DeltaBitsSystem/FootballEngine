# Documentation

What is in this folder and which documents describe the game as it is today.

## Guides

These describe the current game and code. When they disagree with the code, the guide is wrong and gets fixed.

| Document | What it covers |
|---|---|
| [ARCHITECTURE_VISION.md](ARCHITECTURE_VISION.md) | What we are building, why it is built this way, and how far each area has got |
| [TESTING.md](TESTING.md) | The test runner and how to run each tier |
| [CALIBRATION.md](CALIBRATION.md) | How the match engine's numbers are set, refitted and checked |
| [MATCH_VIEWER_LIFE.md](MATCH_VIEWER_LIFE.md) | How the viewer turns a match into moving bodies, a rolling ball and sounds |
| [PERSISTENCE.md](PERSISTENCE.md) | How careers are saved, checked and loaded |
| [RELEASING.md](RELEASING.md) | Versioning rules and how releases are cut and published |
| [WRITING.md](WRITING.md) | How we write these docs |
| [../CONTRIBUTING.md](../CONTRIBUTING.md) | How the code is organised and where a change belongs |
| [../ROADMAP.md](../ROADMAP.md) | What comes next |

## Design

Decisions about how the game works and looks.

| Document | What it covers |
|---|---|
| [design/UX_LOOP_AND_CAUSES.md](design/UX_LOOP_AND_CAUSES.md) | The navigation around the weekly loop and the post-match causes |
| [art/ART_DIRECTION.md](art/ART_DIRECTION.md) | The visual reference every asset is judged against |
| [art/ASSET_WORKFLOW.md](art/ASSET_WORKFLOW.md) | How an asset is made, measured and reviewed |
| [art/ASSET_RUBRIC.md](art/ASSET_RUBRIC.md) | The scoring used in asset reviews |

## Plans and evidence

`plans/` holds the plans written before a piece of work, and `evidence/` the measurements and reports written after it. They are records: they explain how something was decided and checked, but they describe the code at the time they were written, and several were replaced or abandoned. Check a plan's status line and the code before relying on it.

`reviews/` holds one-off reviews, and `media/` the images and clips used by the README.
