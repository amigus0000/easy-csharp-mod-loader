#!/usr/bin/env bash
# Downloads the libraries the loader brings along into libs/: the official files from nuget.org and GitHub.
# Only needed to build it from source. The checksums make sure that these are the files it was tested with.
set -euo pipefail
cd "$(dirname "$0")"
packages='
Microsoft.CodeAnalysis.Common 5.0.0 83800bbc148dc8712649bd65e5316d596ef31248919a1a8bc785d666ef6caf65
Microsoft.CodeAnalysis.CSharp 5.0.0 72d042910185a47ff14f9ad1137c626eef58c4f0f5d3c46e0b86b8676e64a06f
Mono.Cecil 0.11.6 d2a23832aaa948ba9a01acc42b5726e34c5f995958f1b30d45c0e7c70b3a72d5
System.Buffers 4.5.1 c30b3dd2c7e2f4cee4b823d692fd42118309b42ab1f5007f923d329a5b0d6b12
System.Collections.Immutable 9.0.0 fbaab954c7a87396e6e1616ca15ea705703d755e696bf3b8c96fa039d8bcc9a7
System.Memory 4.5.5 10f43da352a29fb2b3188e4edd4dcf5100194c8b526e4f61fe2e2b5623775a22
System.Numerics.Vectors 4.5.0 a9d49320581fda1b4f4be6212c68c01a22cdf228026099c20a8eabefcf90f9cf
System.Reflection.Metadata 9.0.0 6af1166dc0a1ed7829b127ac9d1dff4a0c568bfe82e4ec6347cf497ff49f4634
System.Runtime.CompilerServices.Unsafe 6.0.0 6c41b53e70e9eee298cff3a02ce5acdd15b04125589be0273f0566026720a762
System.Text.Encoding.CodePages 7.0.0 782293570ba60f4e7564472825c0d54469c8180b04bcaa5f1f7c9d2a5b87c66a
System.Threading.Tasks.Extensions 4.5.4 a304a963cc0796c5179f9c6b7d8022bbce3b2fa7c029eb6196f631f7b462d678
'
DOORSTOP=https://github.com/NeighTools/UnityDoorstop
mkdir -p libs/downloads

fetch() { # fetch <file> <address> <sha256>: what is here already is not downloaded again
    echo "$3  $1" | sha256sum -c --status 2>/dev/null && return
    curl -fsSL --retry 3 -o "$1" "$2"
    echo "$3  $1" | sha256sum -c --quiet
}

jobs=()
while read -r name version sum; do
    [ -n "$name" ] || continue
    lower="$(printf %s "$name" | tr '[:upper:]' '[:lower:]')"
    fetch "libs/downloads/$name.nupkg" "https://api.nuget.org/v3-flatcontainer/$lower/$version/$lower.$version.nupkg" "$sum" & jobs+=($!)
done <<< "$packages"
fetch libs/downloads/doorstop.zip "$DOORSTOP/releases/download/v4.6.0/doorstop_win_release_4.6.0.zip" d423e73e4a92cb168565ac53031f04082daa17133057e53c24343d580c260b25 & jobs+=($!)
curl -fsSL --retry 3 -o libs/UnityDoorstop-LGPL-2.1.txt "$DOORSTOP/raw/v4.6.0/LICENSE" & jobs+=($!)
for job in "${jobs[@]}"; do wait "$job"; done

python3 -I - libs <<'P'
import glob, os, sys, zipfile
for package in glob.glob(sys.argv[1] + "/downloads/*"):
    with zipfile.ZipFile(package) as z:
        for name in z.namelist():
            folder, file = os.path.split(name)
            wanted = folder == "lib/netstandard2.0" and file.endswith(".dll") and file not in ("Mono.Cecil.Mdb.dll", "Mono.Cecil.Pdb.dll", "Mono.Cecil.Rocks.dll")
            if wanted or name == "x64/winhttp.dll":
                open(os.path.join(sys.argv[1], file), "wb").write(z.read(name))
P
ls -l libs
