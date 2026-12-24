# Updating the README's media

Everything the README shows comes from `scripts/media.fsx`. This page says which command makes each picture, how long it takes and what to check before publishing, so a refresh is a few commands rather than an investigation. The script's header lists every option.

All captures run inside a headless KWin (`kwin_wayland --virtual`), so they never touch the desktop and can render above the screen's resolution. Large scratch files go under `artifacts/media`, which is ignored. The machine needs `kwin_wayland`, `ffmpeg` and an authenticated `gh`.

## What makes what

| README content | Files | Command | Time on the author's machine |
|---|---|---|---|
| Top clip and "How a goal is built" | `docs/media/clips`, silent previews | `goals`; `upload` only to publish the full MP4s with sound | about 2 minutes per take |
| The ground (stadium and goal net) | `docs/media/match/stadium.webp`, `detail.webp` | `ground` | about 2 minutes |
| The match for the shop page, 1920x1080 | `artifacts/media/store` (not committed) | `store` | about 2 minutes |
| The trailer for the shop page, 1080p60 with sound | `artifacts/media/publish/trailer.mp4` (not committed), from `docs/media/store/trailer.json` | `film`, then `shots` and `covers` if they are missing, then `trailer` | about 11 minutes to film, 1 to cut |
| The cover scene, one render per shape of picture | `artifacts/media/covers` (not committed), from `Tools/KeyArt/author_keyart.py` | `covers [layout]...` | a few minutes per picture |
| Covers, library pictures and icons for the shop page | `artifacts/media/capsules` (not committed); `FootballEngine.Client/Assets/icon.png` and `icon.ico` | `capsules`, after `covers` | seconds |
| A week at the club | `docs/media/ui/*.webp` | `shots` | a few minutes |
| Goal list with seeds | `docs/media/CATALOG.md`, `docs/media/clips/*.webp` | written by `goals` and `doc` | seconds |

## Videos

```bash
dotnet fsi scripts/media.fsx goals 6                  # search 48 seeds, record the best six goals twice
dotnet fsi scripts/media.fsx upload goal-01-reading goal-05 goal-05-reading goal-02 goal-02-reading
```

1. `goals` ranks every goal of the demo fixture with `GoalCatalog`, records the best ones as played and with the play reading, and writes 1080p60 MP4s under GitHub's 10 MB attachment limit to `artifacts/media/publish/`. To record one goal again, `clip <seed> <second>` takes the seed and second from `docs/media/CATALOG.md`.
2. Watch the MP4s before publishing. A clip that starts too late in the move gets a longer `--lead`.
3. `upload` attaches the MP4s to issue 7 with `gh issue comment --attach` and prints one `user-attachments` link per file, in the order given. No browser and no manual step are needed.
4. Put each link on its own line in README.md, where the old one was. GitHub plays a bare attachment link as a video. An MP4 committed to the repository does not play in the README; it shows as a link.
5. Commit README.md and push.

## The trailer

`docs/media/store/trailer.json` holds both halves of it. `shots` are the takes: a match seed, the second of the goal, the seconds to film before and after, and a lens. With the subject `follow` the lens travels with the ball; with `watch` it stands in one place and turns to it. Both are eased, so a touch of the ball does not jerk the picture. `cuts` is the edit: which part of each take, which still, for how long and with which words.

The music is made by `Tools/KeyArt/author_score.py` at 120 beats a minute, so a bar lasts two seconds. Start the cuts and place the goals on whole bars. The sound of the match is the game's own, kept frame by frame while the take is filmed.

## Stills of the ground

```bash
dotnet fsi scripts/media.fsx ground
```

The cameras are fixed in `docs/media/match/cameras.json`: seed, match second, eye, target and field of view, in pitch metres. Keep them when refreshing the pictures, so the new still frames the same view as the old one, and change them only when the framing itself should change. Each still is rendered at 5120x2880 and downscaled to 2560x1440; at native size the crowd and the net alias and the picture looks pixelated. The right 360 px of the render are the strip the viewer keeps for its side panel and are cropped away.

To compare a new still with the published one:

```bash
git show HEAD:docs/media/match/stadium.webp > /tmp/old.webp
ffmpeg -i docs/media/match/stadium.webp -i /tmp/old.webp -lavfi ssim -f null - 2>&1 | grep -o 'All:[0-9.]*'
```

A score near 1 means the same picture. A low score from an unchanged camera means the scene changed (engine, crowd, stadium), which is the point of a refresh, so look at both images side by side.

## Screens of the career

```bash
dotnet fsi scripts/media.fsx shots
```

This renders every page of a demo career in English, 45 days into the season, at 1600x900 drawn at twice the density, into `artifacts/media/shots/`. Compare them with `docs/media/ui/` and copy the ones that changed. The match page is left out: its pictures come from the clips.

## Checks before pushing

* Look at every new image or video at its real size. A successful run proves nothing about framing or sharpness.
* Keep what a picture shows unless the change is the point: same camera, same page, same moment.
* Captions in README.md describe what the picture shows; fix any number or claim the new picture no longer supports.

## Stills for the shop page

```bash
dotnet fsi scripts/media.fsx store
```

The cameras are in `docs/media/store/cameras.json`, in the same format. A shot may name a `subject`, `ball` or a kind of player: its eye and target are then measured from there, so a goal found with `catalog` is framed without knowing where on the pitch it was scored. `second` takes fractions, and `night` and `rain` set the sky. The pictures show the clubs of the built-in world by name. The squad, tactics, transfers and board screens are added from the last `shots` run.
