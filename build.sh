#!/usr/bin/env bash
# Builds the loader into dist/, laid out as in the game's folder.
#   GAME   folder of People Playground (either version); its libraries are only referred to, never copied
#   CSC    a command that runs a C# compiler, for example: dotnet /usr/share/dotnet/sdk/10.0.100/Roslyn/bincore/csc.dll
set -euo pipefail
cd "$(dirname "$0")"
GAME="${GAME:-$HOME/.local/share/Steam/steamapps/common/People Playground}"
CSC="${CSC:?set CSC to a command that runs a C# compiler}"
M="$GAME/People Playground_Data/Managed"
[ -f "$M/Assembly-CSharp.dll" ] || { echo "GAME is not the folder of People Playground: $GAME" >&2; exit 1; }
[ -f libs/Mono.Cecil.dll ] || ./get-libs.sh
VERSION="$(sed -n 's/.* Version = "\([0-9.]*\)".*/\1/p' src/loader/Loader.cs)"
OUT="dist/EasyModLoader/$VERSION"
rm -rf dist && mkdir -p "$OUT/lib"

csc() { $CSC -nologo -noconfig -nostdlib -optimize+ -deterministic+ -langversion:9 -warn:4 -nowarn:0612,0618,1701,1702 "-pathmap:$PWD=/_" \
    "-r:$M/mscorlib.dll" "-r:$M/System.dll" "-r:$M/System.Core.dll" "-r:$M/netstandard.dll" "$@"; }

unity=(); for f in "$M"/UnityEngine*.dll; do unity+=("-r:$f"); done
csc -target:library -out:dist/EasyModLoader/EasyModLoader.Boot.dll "-r:$M/UnityEngine.CoreModule.dll" src/boot/*.cs
csc -target:library -out:"$OUT/EasyModLoader.dll" -resource:src/loader/Security/policy.txt,policy.txt -resource:keys/update-key.xml,update-key.xml "${unity[@]}" \
    "-r:$M/System.IO.Compression.dll" "-r:$M/Assembly-CSharp.dll" "-r:$M/Assembly-CSharp-firstpass.dll" "-r:$M/ModModels.dll" "-r:$M/Newtonsoft.Json.dll" "-r:$M/Unity.TextMeshPro.dll" \
    src/loader/*.cs src/loader/Security/*.cs
csc -target:library -out:"$OUT/EasyModLoader.Check.dll" "-r:$OUT/EasyModLoader.dll" "-r:$M/Assembly-CSharp.dll" "-r:$M/UnityEngine.CoreModule.dll" \
    -r:libs/Microsoft.CodeAnalysis.dll -r:libs/Microsoft.CodeAnalysis.CSharp.dll -r:libs/System.Collections.Immutable.dll -r:libs/System.Reflection.Metadata.dll \
    -r:libs/System.Memory.dll -r:libs/Mono.Cecil.dll src/check/*.cs
cp libs/*.dll "$OUT/lib/" && rm "$OUT/lib/winhttp.dll"
[ -f art/icon.png ] && cp art/icon.png "$OUT/"
echo -n "$VERSION" > "$OUT/complete"
echo "built $VERSION: $(du -sh "$OUT" | cut -f1)"
