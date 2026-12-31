#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
CONFIGURATION="${1:-Release}"
VERSION="$(tr -d '[:space:]' < "$ROOT/VERSION" 2>/dev/null || echo "0.1.0")"

echo "Building FootballEngine ${VERSION} (${CONFIGURATION})..."
dotnet build "$ROOT/FootballEngine.slnx" -c "$CONFIGURATION" --nologo
echo "Build complete."
