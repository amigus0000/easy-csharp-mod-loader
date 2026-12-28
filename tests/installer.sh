#!/usr/bin/env bash
# Tests install.sh on small stand-ins for the game. Run release.sh first.
#   GAME   folder of the Linux version, for its two real lists      SHELL_UNDER_TEST   the shell to run install.sh with (sh)
set -u
cd "$(dirname "$0")/.."
GAME="${GAME:-$HOME/.local/share/Steam/steamapps/common/People Playground}"
SH="${SHELL_UNDER_TEST:-sh}"
work="$(mktemp -d)"; pass=0; bad=0
port=$((20000 + RANDOM % 20000))
python3 -I -m http.server $port --bind 127.0.0.1 --directory release >/dev/null 2>&1 & server=$!
trap 'kill $server 2>/dev/null; rm -rf "$work"' EXIT
for _ in $(seq 50); do curl -s -o /dev/null "http://127.0.0.1:$port/" && break; sleep .1; done
export EASYMODLOADER_FROM="http://127.0.0.1:$port" LANG=C.UTF-8 LC_ALL=
VERSION="$(sed -n 's/.* Version = "\([0-9.]*\)".*/\1/p' src/loader/Loader.cs)"
ENTRY='"assemblyName":"EasyModLoader.Boot"'

check() { if "${@:2}"; then pass=$((pass + 1)); else bad=$((bad + 1)); echo "FAIL: $1"; fi; }
not() { ! "$@"; }
game() { # game <folder>: a stand-in with the real lists, without a loader
    mkdir -p "$1/People Playground_Data/Managed" "$1/Mods/Mine" && echo x > "$1/Mods/Mine/mod.json"
    python3 -I - "$GAME/People Playground_Data" "$1/People Playground_Data" <<'P'
import json, sys
drop = ("PpgLinuxLoader", "EasyModLoader.Boot")
a = json.load(open(sys.argv[1] + "/ScriptingAssemblies.json")); keep = [i for i, n in enumerate(a["names"]) if n[:-4] not in drop]
open(sys.argv[2] + "/ScriptingAssemblies.json", "w").write(json.dumps({"names": [a["names"][i] for i in keep], "types": [a["types"][i] for i in keep]}, separators=(",", ":")))
r = json.load(open(sys.argv[1] + "/RuntimeInitializeOnLoads.json")); r["root"] = [e for e in r["root"] if e["assemblyName"] not in drop]
open(sys.argv[2] + "/RuntimeInitializeOnLoads.json", "w").write(json.dumps(r, separators=(",", ":")))
P
}
lists() { cat "$1/People Playground_Data/ScriptingAssemblies.json" "$1/People Playground_Data/RuntimeInitializeOnLoads.json" | sha256sum; }
valid() { # both lists are JSON, as many names as types, one entry each
    python3 -I - "$1/People Playground_Data" <<'P'
import json, sys
a = json.load(open(sys.argv[1] + "/ScriptingAssemblies.json")); r = json.load(open(sys.argv[1] + "/RuntimeInitializeOnLoads.json"))["root"]
i = [k for k, n in enumerate(a["names"]) if n == "EasyModLoader.Boot.dll"]
sys.exit(not (len(a["names"]) == len(a["types"]) and len(i) == 1 and a["types"][i[0]] == 16 and sum(e["assemblyName"] == "EasyModLoader.Boot" for e in r) == 1))
P
}
installer() { env HOME="$home" $SH "$work/install.sh" "$@"; }
cp install/install.sh "$work/"

# one command, the game in the usual place and a second one in another library
home="$work/home"; one="$home/.local/share/Steam/steamapps/common/People Playground"; two="$work/other disk/steamapps/common/People Playground"
game "$one"; game "$two"; before="$(lists "$one")"
printf '"libraryfolders"\n{\n\t"0"\n\t{\n\t\t"path"\t\t"%s"\n\t}\n\t"1"\n\t{\n\t\t"path"\t\t"%s"\n\t}\n}\n' "$home/.local/share/Steam" "$work/other disk" > "$home/.local/share/Steam/steamapps/libraryfolders.vdf"
out="$(env HOME="$home" $SH < "$work/install.sh" 2>&1)"; code=$?
check "one command installs" [ $code = 0 ]
check "it says so" grep -q "Easy C# Mod Loader $VERSION is installed" <<< "$out"
check "it shows the launch options" grep -q 'launch "$@"' <<< "$out"
for g in "$one" "$two"; do
    check "lists are right in $g" valid "$g"
    check "the loader is there" [ -f "$g/EasyModLoader/$VERSION/complete" ]
    check "the starter is in place" cmp -s "$g/EasyModLoader/EasyModLoader.Boot.dll" "$g/People Playground_Data/Managed/EasyModLoader.Boot.dll"
done
check "status is fine" installer status >/dev/null
sum="$(lists "$one")"; installer >/dev/null 2>&1
check "installing twice changes nothing" [ "$(lists "$one")" = "$sum" ]
check "Russian on a Russian system" grep -q 'установлен' <<< "$(env LANG=ru_RU.UTF-8 HOME="$home" $SH "$work/install.sh" --game "$one" 2>&1)"

# an update of the game brings new lists
game "$one"
check "status sees the update" not installer status --game "$one" >/dev/null
option="$(sed -n "s/^OPTION='\(.*\)'\$/\1/p" install/install.sh | sed "s/'\\\\''/'/g")"
line="${option/\%command\%/$SH -c \'echo started \"\$0\" > \"$work/started\"\' \"a b\"}"
(cd "$one" && env HOME="$home" bash -c "$line")
check "the launch options start the game with its arguments" [ "$(cat "$work/started" 2>/dev/null)" = "started a b" ]
check "and repair the loader" valid "$one"
check "quickly, when nothing is wrong" [ "$( { cd "$one"; TIMEFORMAT=%R; time env HOME="$home" bash -c "$line"; } 2>&1 | awk '{ print ($1 < 1.5) }')" = 1 ]
mv "$one/EasyModLoader" "$work/gone"; rm "$work/started"; (cd "$one" && bash -c "$line")
check "the game starts without the loader too" [ -f "$work/started" ]
mv "$work/gone" "$one/EasyModLoader"
game "$one"; $SH "$one/EasyModLoader/install.sh" --game "$one" >/dev/null 2>&1
check "the copy in the game repairs without the internet" valid "$one"

# taking it out
installer uninstall >/dev/null 2>&1
check "lists are byte for byte the old ones" [ "$(lists "$one")" = "$before" ]
check "nothing is left" [ ! -e "$one/EasyModLoader" -a ! -e "$one/People Playground_Data/Managed/EasyModLoader.Boot.dll" ]
check "mods stay" [ -f "$one/Mods/Mine/mod.json" ]
check "no leftovers" [ -z "$(find "$one" -name '*.tmp' -o -name '*.new')" ]

# the loader before this one
old="$work/old/People Playground"; game "$old"
python3 -I - "$old/People Playground_Data" <<'P'
import json, sys
d = sys.argv[1]; a = json.load(open(d + "/ScriptingAssemblies.json")); a["names"].append("PpgLinuxLoader.dll"); a["types"].append(16)
r = json.load(open(d + "/RuntimeInitializeOnLoads.json")); r["root"].append({"assemblyName": "PpgLinuxLoader", "nameSpace": "PpgLinuxLoader", "className": "Entry", "methodName": "Init", "loadTypes": 1, "isUnityClass": False})
json.dump(a, open(d + "/ScriptingAssemblies.json", "w"), separators=(",", ":")); json.dump(r, open(d + "/RuntimeInitializeOnLoads.json", "w"), separators=(",", ":"))
P
mkdir "$old/LinuxLoader"; touch "$old/People Playground_Data/Managed/PpgLinuxLoader.dll" "$old/People Playground_Data/ScriptingAssemblies.json.before-linuxloader"
printf '{\n  "ShowWorkshopMods": true,\n  "Enabled": [\n    "UltimateLogic",\n    "workshop/5"\n  ],\n  "Trusted": [\n    "abc"\n  ]\n}' > "$old/LinuxLoader/settings.json"
out="$(installer --game "$old" 2>&1)"
check "the old loader is gone" [ ! -e "$old/LinuxLoader" -a ! -e "$old/People Playground_Data/Managed/PpgLinuxLoader.dll" ]
check "also from the lists" not grep -q PpgLinuxLoader "$old/People Playground_Data/ScriptingAssemblies.json" "$old/People Playground_Data/RuntimeInitializeOnLoads.json"
check "the new one is in place" valid "$old"
check "enabled mods are kept, trust is not" [ "$(python3 -I -c 'import json,sys; print(json.load(open(sys.argv[1])))' "$old/EasyModLoader/settings.json")" = "{'Enabled': ['UltimateLogic', 'workshop/5']}" ]
check "it tells about the launch options" grep -q 'line of the old loader' <<< "$out"

# things that go wrong
win="$work/win/People Playground"; game "$win"; mkdir "$win/MonoBleedingEdge"
check "Windows version is refused" grep -q 'Windows version' <<< "$(installer --game "$win" 2>&1)"
odd="$work/odd/People Playground"; game "$odd"; printf '{\n"names":["a.dll"],\n"types":[2]\n}' > "$odd/People Playground_Data/ScriptingAssemblies.json"; sum="$(lists "$odd")"
check "an unknown list is refused" grep -q 'not supported yet' <<< "$(installer --game "$odd" 2>&1)"
check "and left alone" [ "$(lists "$odd")" = "$sum" ]
check "no game" grep -q 'was not found' <<< "$(env HOME="$work/nobody" $SH "$work/install.sh" 2>&1)"
check "no internet" grep -q 'try again later' <<< "$(EASYMODLOADER_FROM=http://127.0.0.1:1 installer --game "$two" 2>&1)"
sleep 60 & sleeper=$!; mkdir -p "$two"; cp "$(command -v sleep)" "$two/game"; "$two/game" 30 & running=$!
sleep .3; check "a running game is noticed" grep -q 'close the game' <<< "$(installer --game "$two" 2>&1)"
kill $sleeper $running 2>/dev/null; wait $sleeper $running 2>/dev/null

echo "$pass passed, $bad failed ($SH)"; [ $bad = 0 ]
