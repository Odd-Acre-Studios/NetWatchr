#!/usr/bin/env bash
#
# Clean, rebuild, and run the .NET app (NetWatchr.exe). Arguments after the configuration go
# to the app.
# Usage:  ./scripts/run.sh [Debug|Release] [app args...]
#
set -euo pipefail

CONFIGURATION="${1:-Debug}"
if [[ "$CONFIGURATION" != "Debug" && "$CONFIGURATION" != "Release" ]]; then
    echo "error: configuration must be 'Debug' or 'Release', got '$CONFIGURATION'" >&2
    exit 1
fi
shift || true

# Run from the repo root regardless of where the script was invoked.
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR/.."

step() { printf '\n==> %s\n' "$1"; }

step "Cleaning"
dotnet clean NetWatchr.slnx --configuration "$CONFIGURATION"

step "Building"
dotnet build NetWatchr.slnx --configuration "$CONFIGURATION"

step "Running NetWatchr  (Ctrl+C to stop)"
# --no-build: run exactly what was just built, with no implicit rebuild.
dotnet run --project Src/NetWatchr.App --configuration "$CONFIGURATION" --no-build -- "$@"
