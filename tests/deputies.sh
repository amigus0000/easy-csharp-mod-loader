#!/usr/bin/env bash
# To be run when the game has changed: shows functions of the game that could do for a mod what the sandbox does not let it do
# itself, as far as nobody has looked at them yet. Each new line needs a decision:
#   - it is harmless: add the line to deputies.txt
#   - it is not: add a rule to src/loader/Security/policy.txt, build again, and the line is gone
#   GAME   folder of the game
#   CSC    as for build.sh
#   MONO   a command that runs a .NET program (mono)
set -euo pipefail
cd "$(dirname "$0")/.."
GAME="${GAME:-$HOME/.local/share/Steam/steamapps/common/People Playground}"
CSC="${CSC:?set CSC to a command that runs a C# compiler}"
MONO="${MONO:-mono}"
M="$GAME/People Playground_Data/Managed"
built=(dist/EasyModLoader/*/complete); version="$(dirname "${built[0]}")"
work="$(mktemp -d)"; trap 'rm -rf "$work"' EXIT
$CSC -nologo -noconfig -nostdlib -langversion:9 -out:"$work/deputies.exe" "-r:$M/mscorlib.dll" "-r:$M/System.dll" "-r:$M/System.Core.dll" "-r:$M/netstandard.dll" \
    "-r:$version/EasyModLoader.dll" "-r:$version/lib/Mono.Cecil.dll" tests/deputies.cs
$MONO "$work/deputies.exe" "$PWD/$version" "$M" | LC_ALL=C sort -u > "$work/list"
new="$(LC_ALL=C comm -23 "$work/list" <(grep -v '^#' tests/deputies.txt | LC_ALL=C sort -u))"
[ -z "$new" ] && echo "nothing new among $(wc -l < "$work/list") functions" || { echo "$new"; exit 1; }
