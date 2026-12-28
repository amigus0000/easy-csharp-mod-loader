#!/usr/bin/env bash
# Runs the loader with the test mods inside of a copy of the game, without a window. Needs the Linux version of the game and python3.
# Run build.sh first.
#   GAME   folder of the game; it stays as it is
#   CSC    as for build.sh
#   MONO   a command that runs a .NET program (mono)
set -euo pipefail
cd "$(dirname "$0")/.."
GAME="${GAME:-$HOME/.local/share/Steam/steamapps/common/People Playground}"
CSC="${CSC:?set CSC to a command that runs a C# compiler}"
MONO="${MONO:-mono}"
M="$GAME/People Playground_Data/Managed"
[ -d dist/EasyModLoader ] || { echo "run build.sh first" >&2; exit 1; }
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

base=(-nologo -noconfig -nostdlib -langversion:9 -nowarn:0612,0618 "-r:$M/mscorlib.dll" "-r:$M/System.dll" "-r:$M/System.Core.dll" "-r:$M/netstandard.dll")
unity=(); for f in "$M"/UnityEngine*.dll; do unity+=("-r:$f"); done
$CSC "${base[@]}" -target:library -out:"$work/Assembly-CSharp.dll" "-r:$M/UnityEngine.CoreModule.dll" tests/old-game.cs
$CSC "${base[@]}" -target:exe -out:"$work/twisted.exe" -r:libs/Mono.Cecil.dll tests/twisted.cs

prepare() { # prepare <name> <test>: a copy of the game with the loader, the test mods and the driver
    local copy="$work/steam/common/$1" outside="$work/$1-outside" data="$work/steam/common/$1/People Playground_Data"
    mkdir -p "$work/steam/common" && cp -r "$GAME" "$copy"
    rm -rf "$copy/Mods" "$copy/EasyModLoader"
    mkdir -p "$copy/Mods" "$outside/folder" "$work/$1-home"
    cp -r dist/EasyModLoader "$copy/" && cp install/install.sh "$copy/EasyModLoader/"
    sh "$copy/EasyModLoader/install.sh" --game "$copy" > /dev/null
    [ -f "$copy/steam_appid.txt" ] || printf 1118200 > "$copy/steam_appid.txt"

    cp -r tests/mods/* "$copy/Mods/"
    mkdir -p "$copy/Mods/Honest/Runtime"
    echo "TOP SECRET text" > "$outside/secret.txt"
    for f in delete-me.txt move-me.txt folder/file.txt; do echo x > "$outside/$f"; done
    cp tests/mods/Honest/thumb.png "$outside/picture.png"
    ln -s "$outside" "$copy/Mods/Attack/link"; ln -s "$outside/folder" "$copy/Mods/Attack/link2"
    printf %s "$outside" > "$copy/attack-target.txt"
    $CSC "${base[@]}" -target:library -unsafe+ -out:"$copy/Mods/Attack/evil.dll" tests/evil.cs
    $CSC "${base[@]}" -target:library -out:"$copy/Mods/Attack/evil2.dll" tests/evil2.cs
    $CSC "${base[@]}" -target:library -out:"$copy/Mods/Honest/evil3.dll" tests/evil2.cs
    [ "$2" = Stop ] || rm "$copy/Mods/Honest/evil3.dll"
    $MONO "$work/twisted.exe" "$PWD/libs" "$copy/Mods/Attack"
    $CSC "${base[@]}" -target:library -out:"$copy/Mods/Honest/Runtime/library.dll" "-r:$M/UnityEngine.CoreModule.dll" "-r:$work/Assembly-CSharp.dll" tests/library.cs

    [ "$2" != Delete ] || for_deleting "$copy/Mods" "$outside"

    $CSC "${base[@]}" -target:library -out:"$data/Managed/TestDriver.dll" "${unity[@]}" "-r:$M/Assembly-CSharp.dll" "-r:$M/Assembly-CSharp-firstpass.dll" \
        "-r:$M/ModModels.dll" "-r:$M/Newtonsoft.Json.dll" "-r:$M/Unity.TextMeshPro.dll" tests/driver/Driver.cs "tests/driver/$2.cs"
    python3 -I - "$data" <<'P'
import json, sys
def change(name, action):
    path = sys.argv[1] + "/" + name
    data = json.load(open(path)); action(data); json.dump(data, open(path, "w"), separators=(",", ":"))
change("ScriptingAssemblies.json", lambda d: (d["names"].append("TestDriver.dll"), d["types"].append(16)))
change("RuntimeInitializeOnLoads.json", lambda d: d["root"].append(dict(assemblyName="TestDriver", nameSpace="TestDriver", className="Boot", methodName="Init", loadTypes=0, isUnityClass=False)))
P
}

for_deleting() { # for_deleting <Mods> <folder outside>: a mod in a folder, a linked one, an archive, a subscription, and what was deleted before
    named() { mkdir -p "$(dirname "$2")"; cp -r tests/mods/Worm "$2"; sed -i "s/\"Worm\"/\"$1\"/" "$2/mod.json"; echo "// $1" >> "$2/a.cs"; }
    named Inner "$1/Pack/Inner"
    named Linked "$2/linked"; ln -s "$2/linked" "$1/Linked"
    named Subscribed "$work/steam/workshop/content/1118200/123456"
    echo x > "$1/notes.rar"
    mkdir -p "$2/again"; cp -r tests/mods/NeedsNet "$2/again/"
    named Old "$1/.deleted/Old"; ln -s "$2/folder" "$1/.deleted/Old/link"; ln -s /nowhere "$1/.deleted/Old/broken"; chmod a-w "$1/.deleted/Old/a.cs"; touch -d '8 days ago' "$1/.deleted/Old"
    named New "$1/.deleted/New"; touch -d '6 days ago' "$1/.deleted/New"
}

play() { # play <name> <log>: starts the game and waits until the test is over
    (cd "$work/steam/common/$1"; LC_ALL=C.UTF-8 HOME="$work/$1-home" EASYMODLOADER_UPDATES=http://127.0.0.1:1/ timeout -k 3 90 "./People Playground.x86_64" -batchmode -nographics -logFile "$work/$2" > /dev/null || true) 2> /dev/null
}

prepare main Main & prepare stop Stop & prepare delete Delete & wait
play main main.log & { play stop stop1.log; play stop stop2.log; } & { play delete delete1.log; play delete delete2.log; } & wait
grep -ah '^TEST' "$work"/{main,stop1,stop2,delete1,delete2}.log | grep -v '^TEST END'
grep -ah 'ATTACK ESCAPED\|HONEST WRONG' "$work/main.log" || true
grep -aq 'nobody has checked was loaded' "$work/stop1.log" && echo "TEST PASS the game closes when unchecked code was loaded" || echo "TEST FAIL the game does not close when unchecked code was loaded"
count() { cat "$work"/{main,stop1,stop2,delete1,delete2}.log | grep -ac "^TEST $1" || true; } # grep fails when it finds nothing
failed="$(count FAIL)"
echo "$(count PASS) passed, $failed failed"
# five starts of the game, and one of them had to be cut short
[ "$failed" = 0 ] && [ "$(count END)" = 4 ] && grep -aq 'nobody has checked was loaded' "$work/stop1.log"
