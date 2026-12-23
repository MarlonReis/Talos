#!/usr/bin/env bash
# The Linux and macOS counterpart of Verify.cmd. It builds every project, including the Windows ones against the official targeting packs,
# and runs, measures and mutates the portable part. Modes that drive Windows applications stop with a clear message.
set -euo pipefail
cd "$(dirname "$0")"
mode="${1:-test}"
case "$mode" in
  test|quality|pack|templates|all|release) ;;
  *) echo "Usage: ./verify.sh [test|quality|pack|templates|all|release]"; exit 2 ;;
esac
if ! command -v dotnet >/dev/null 2>&1; then
  echo "Install the Microsoft .NET 10 SDK and open a new terminal."
  exit 1
fi
need_locks=0
for dir in src tests examples tools; do
  for project in "$dir"/TalosStep*/; do
    name="$(basename "$project")"
    if [ -f "$project$name.csproj" ] && [ ! -f "${project}packages.lock.json" ]; then need_locks=1; fi
  done
done
if [ "$need_locks" = 1 ]; then
  echo "Creating package locks. Review the inventory before using these locks in CI."
  dotnet run --project tools/TalosStep.Build -c Release -- bootstrap
fi
exec dotnet run --project tools/TalosStep.Build -c Release -- "$mode"
