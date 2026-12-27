#!/usr/bin/env bash
set -euo pipefail

fork_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$fork_root"
dotnet build MapifyBezierCurves/MapifyBezierCurves.csproj -c Release -p:IsEditor=true "$@"
dotnet build MapifyEditor/MapifyEditor.csproj -c Release -p:IsEditor=true "$@"
dotnet build Mapify/Mapify.csproj -c Release -p:IsEditor=false "$@"

python3 - <<'PY'
import json
from pathlib import Path
import shutil

root = Path.cwd()
info = json.loads((root / 'info.json').read_text(encoding='utf-8-sig'))
runtime = root / 'build/runtime'
for name in ['info.json', 'LICENSE', 'locale.csv']:
    shutil.copy2(root / name, runtime / name)
version = (root / 'PackageBuilder/Assets/Mapify/version.txt').read_text(encoding='utf-8').splitlines()[0]
if version != info['Version']:
    raise SystemExit('The editor and runtime version numbers differ.')
shutil.copy2(root / 'CHANGES.md', runtime / 'CHANGES.md')
print(f"Staged Mapify {info['Version']} in {runtime}; installed mods were not changed.")
PY
