#!/bin/sh
# Rebuild the ProAthlete character pack end to end in isolated Blender processes.
# Usage (repository root): sh Tools/MatchViewer3D/ProAthlete/build_all.sh [first-step]
# Steps: body sides kit styles uv folds paint pack shapes. FE_ASSET_ROOT selects the checkout that holds the staging folder.
set -e
HERE=$(dirname "$0")
STEP=${1:-body}
LOG=${TMPDIR:-/tmp}/proathlete-step.log
# The drape is solved by a cloth simulation no two runs repeat exactly, so the shipped body, kit and folds are kept in
# baked/. Starting after them on a fresh checkout restores them; 'shapes' also needs 'sides', which does repeat.
OUT=${FE_ASSET_ROOT:-$(cd "$HERE/../../.." && pwd)}/FootballEngine.Client/Assets/MatchViewer/PlayerBodyRework/${FE_ATHLETE_OUT:-Pro-Athlete}
case $STEP in
  styles|uv|folds|paint|pack|shapes)
    mkdir -p "$OUT"
    for f in "$HERE"/baked/*; do [ -e "$OUT/$(basename "$f")" ] || cp "$f" "$OUT/"; done ;;
esac
run() {
  # A failed stage must stop the chain: later stages would silently reuse stale inputs.
  # One thread: Blender cloth collision is nondeterministic when threaded, and the pack must rebuild bit-for-bit.
  if ! blender -b -t 1 --python-exit-code 1 --python "$HERE/$1" > "$LOG" 2>&1; then
    grep -E "Traceback|Error|File \"|assert" -A3 "$LOG" | head -20
    echo "FAILED $1"; exit 1
  fi
  grep -E "_BUILT" "$LOG" || true
}
started=0
for s in body sides kit styles uv folds paint pack shapes; do
  [ "$s" = "$STEP" ] && started=1
  [ $started = 1 ] || continue
  case $s in
    body) run build_body.py ;;
    sides)
      # Every end of every body axis, through the same steps as the base body; build_shapes.py packs them.
      for side in $(python3 -c "import json; print(*[f'{a}:{s}' for a in json.load(open('$HERE/shapes.json'))['axes'] for s in ('plus', 'minus')])"); do
        FE_ATHLETE_SHAPE=$side run build_body.py
      done ;;
    kit) run build_kit.py ;;
    styles) run build_hair_styles.py ;;
    uv) run build_uv.py ;;
    folds) run bake_folds.py ;;
    paint) python3 "$HERE/paint_atlas.py" ;;
    pack) run build_pack.py ;;
    shapes) python3 "$HERE/build_shapes.py" ;;
  esac
done
