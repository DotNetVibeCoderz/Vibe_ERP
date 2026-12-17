#!/usr/bin/env bash
# Builds the files of a GitHub release that are not NuGet packages: the host for "bagus dev", the SDKs for other languages, the VS Code
# extension, the web gallery, and Bagus App Generator and the desktop gallery for Windows, macOS and Linux.
# The Visual Studio extension needs Windows; the release workflow builds it there.
# Usage: bash tools/pack-release.sh <output folder> [--quick]   (needs dotnet, npm, python and a JDK; --quick leaves out the desktop apps)
set -euo pipefail
cd "$(dirname "$0")/.."
out=$(mkdir -p "$1" && cd "$1" && pwd)
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

# zipdir <folder> <zip file>: without local data and debug symbols. File modes are kept, so programs stay executable on macOS and Linux.
zipdir() {
  python - "$1" "$2" <<'PY'
import pathlib, sys, zipfile
root = pathlib.Path(sys.argv[1])
with zipfile.ZipFile(sys.argv[2], "w", zipfile.ZIP_DEFLATED) as z:
    for f in sorted(root.rglob("*")):
        if f.is_file() and "App_Data" not in f.parts and f.suffix != ".pdb": z.write(f, f.relative_to(root))
PY
}

(cd sdk/js && npm pack --silent --pack-destination "$out" > /dev/null)
python -m pip wheel --quiet --no-deps -w "$out" sdk/python
mkdir "$work/classes"
javac --release 17 -d "$work/classes" $(find sdk/java/src/main -name '*.java')
jar --create --file "$out/bagus-erp-$version.jar" -C "$work/classes" .

dotnet publish src/Host/BagusErp.Web -c Release -o "$work/host" --nologo -v quiet
zipdir "$work/host" "$out/bagus-erp-host-$version.zip"

dotnet publish tools/BagusErp.Gallery.Web -c Release -o "$work/gallery-web" --nologo -v quiet
zipdir "$work/gallery-web" "$out/bagus-erp-gallery-web-$version.zip"

(cd extensions/vscode && npm ci --silent --no-audit --no-fund && node build.mjs --production && npx --no-install vsce package --no-dependencies -o "$out/bagus-erp-vscode-$version.vsix" > /dev/null)

if [ "${2:-}" != "--quick" ]; then
  # Self-contained, so nobody needs to install .NET first.
  for rid in win-x64 linux-x64 osx-arm64; do
    for app in BagusAppGen:bagus-app-generator BagusErp.Gallery.Desktop:bagus-erp-gallery; do
      name=${app##*:}
      dotnet publish "tools/${app%%:*}" -c Release -r "$rid" --self-contained -o "$work/$rid-$name" --nologo -v quiet
      zipdir "$work/$rid-$name" "$out/$name-$version-$rid.zip"
    done
  done
fi
ls -l "$out"
