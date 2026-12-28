#!/usr/bin/env bash
# Packs what build.sh made into release/, ready to be attached to a release on GitHub:
#   EasyModLoader-Setup.exe        installer for Windows
#   install.sh                     installer for Linux, gets the next file by itself
#   EasyModLoader-linux.tar.gz     what install.sh installs
#   EasyModLoader-<version>.zip    for updates, and for installing by hand on Windows
#   update.txt                     tells installed loaders about this version; signed
#
#   CSC         as for build.sh
#   FRAMEWORK   folder with the reference assemblies of .NET Framework 4.7.2, for the Windows installer
#   KEY         private key for the signature
set -euo pipefail
cd "$(dirname "$0")"
CSC="${CSC:?set CSC to a command that runs a C# compiler}"
FRAMEWORK="${FRAMEWORK:?set FRAMEWORK to the folder with the reference assemblies of .NET Framework 4.7.2}"
KEY="${KEY:-$HOME/.config/easy-csharp-mod-loader/update-key.pem}"
VERSION="$(sed -n 's/.* Version = "\([0-9.]*\)".*/\1/p' src/loader/Loader.cs)"
[ -f "dist/EasyModLoader/$VERSION/complete" ] || { echo "run build.sh first" >&2; exit 1; }
STAMP="${SOURCE_DATE_EPOCH:-$(date +%s)}"
rm -rf release && mkdir release
work="$(mktemp -d)"; trap 'rm -rf "$work"' EXIT

# the folder as it lies in the game
cp -r dist/EasyModLoader "$work/"
cp README.md README.ru.md LICENSE THIRD-PARTY-NOTICES.txt "$work/EasyModLoader/"
cp libs/UnityDoorstop-LGPL-2.1.txt "$work/EasyModLoader/"
cp install/install.sh "$work/EasyModLoader/" && chmod 755 "$work/EasyModLoader/install.sh"
tar -C "$work" --owner=0 --group=0 --numeric-owner --sort=name --mtime="@$STAMP" -czf release/EasyModLoader-linux.tar.gz EasyModLoader
cp install/install.sh release/

cp libs/winhttp.dll "$work/" && sed 's/$/\r/' install/doorstop_config.ini > "$work/doorstop_config.ini"
rm "$work/EasyModLoader/install.sh"
python3 -I - "$work" "release/EasyModLoader-$VERSION.zip" "$STAMP" <<'P'
import os, sys, time, zipfile
root, out, stamp = sys.argv[1], sys.argv[2], time.gmtime(int(sys.argv[3]))[:6]
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for folder, _, files in sorted(os.walk(root)):
        for name in sorted(files):
            path = os.path.join(folder, name)
            info = zipfile.ZipInfo(os.path.relpath(path, root), stamp)
            info.compress_type, info.external_attr = zipfile.ZIP_DEFLATED, 0o644 << 16
            z.writestr(info, open(path, "rb").read())
P

# the Windows installer carries the same package inside
echo -n "$VERSION" > "$work/version.txt"
sed "s/version=\"1.0.0.0\" name=/version=\"$VERSION.0\" name=/" src/setup/app.manifest > "$work/app.manifest"
echo "[assembly: System.Reflection.AssemblyVersion(\"$VERSION.0\")]" > "$work/Version.cs"
$CSC -nologo -noconfig -nostdlib -optimize+ -deterministic+ -langversion:9 -target:winexe -platform:anycpu "-pathmap:$PWD=/_,$work=/_" -out:release/EasyModLoader-Setup.exe \
    -win32icon:art/icon.ico "-win32manifest:$work/app.manifest" "-resource:release/EasyModLoader-$VERSION.zip,package.zip" "-resource:$work/version.txt,version.txt" -resource:art/setup.png,logo.png \
    "-r:$FRAMEWORK/mscorlib.dll" "-r:$FRAMEWORK/System.dll" "-r:$FRAMEWORK/System.Core.dll" "-r:$FRAMEWORK/System.Drawing.dll" "-r:$FRAMEWORK/System.Windows.Forms.dll" "-r:$FRAMEWORK/System.IO.Compression.dll" \
    src/setup/*.cs src/boot/GameFiles.cs "$work/Version.cs"

# the news for installed loaders: the signature on the first line, below it what it signs
sum="$(sha256sum "release/EasyModLoader-$VERSION.zip" | cut -d' ' -f1)"
printf '{\n  "version": "%s",\n  "package": "EasyModLoader-%s.zip",\n  "sha256": "%s"\n}\n' "$VERSION" "$VERSION" "$sum" > "$work/news"
{ openssl dgst -sha256 -sign "$KEY" "$work/news" | base64 -w0; echo; cat "$work/news"; } > release/update.txt
ls -l release
