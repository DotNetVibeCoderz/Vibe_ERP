#!/usr/bin/env bash
# Builds the files of a GitHub release that are not NuGet packages: the host for "bagus dev", the SDKs for other languages, the VS Code
# extension, the web gallery, the sample plugin with its catalogue, and Bagus App Generator, the desktop gallery and the desktop app
# for Windows, macOS and Linux.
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
cp deploy/install/install-* "$out/"
(cd sdk/rust && cargo package --quiet --allow-dirty --no-verify && cp "target/package/bagus-erp-$version.crate" "$out/")
mkdir "$work/classes"
javac --release 17 -d "$work/classes" $(find sdk/java/src/main -name '*.java')
jar --create --file "$out/bagus-erp-$version.jar" -C "$work/classes" .

dotnet publish src/Host/BagusErp.Web -c Release -o "$work/host" --nologo -v quiet
zipdir "$work/host" "$out/bagus-erp-host-$version.zip"

dotnet publish tools/BagusErp.Gallery.Web -c Release -o "$work/gallery-web" --nologo -v quiet
zipdir "$work/gallery-web" "$out/bagus-erp-gallery-web-$version.zip"

# The sample plugin and the catalogue that offers it (Plugins:Catalog defaults to the plugins.json of the latest release).
dotnet build samples/BagusErp.Plugin.Loyalty -c Release -o "$work/loyalty-build" --nologo -v quiet
mkdir "$work/loyalty" && cp "$work/loyalty-build"/BagusErp.Plugin.Loyalty.dll "$work/loyalty-build"/BagusErp.Plugin.Loyalty.deps.json "$work/loyalty/"
zipdir "$work/loyalty" "$out/bagus-erp-plugin-loyalty-$version.zip"
python - "$out" "$version" "$work/loyalty/BagusErp.Plugin.Loyalty.dll" <<'PY2'
import hashlib, json, pathlib, sys
out, version, dll = pathlib.Path(sys.argv[1]), sys.argv[2], pathlib.Path(sys.argv[3])
zip_file = out / f"bagus-erp-plugin-loyalty-{version}.zip"
h = lambda p: hashlib.sha256(p.read_bytes()).hexdigest()
entry = {"name": "BagusErp.Plugin.Loyalty", "version": version, "description": "Points for customers on every posted sales invoice",
         "author": "Gravicode Studios", "license": "MIT",
         "url": f"https://github.com/DotNetVibeCoderz/Vibe_ERP/releases/download/bagus-erp-v{version}/{zip_file.name}",
         "zipSha256": h(zip_file), "dllSha256": h(dll)}
(out / "plugins.json").write_text(json.dumps([entry], indent=2) + "\n")
PY2

(cd extensions/vscode && npm ci --silent --no-audit --no-fund && node build.mjs --production && npx --no-install vsce package --no-dependencies -o "$out/bagus-erp-vscode-$version.vsix" > /dev/null)

if [ "${2:-}" != "--quick" ]; then
  # Self-contained, so nobody needs to install .NET first.
  for rid in win-x64 linux-x64 osx-arm64; do
    for app in BagusAppGen:bagus-app-generator BagusErp.Gallery.Desktop:bagus-erp-gallery BagusErp.Desktop:bagus-erp-desktop; do
      name=${app##*:}
      dotnet publish "tools/${app%%:*}" -c Release -r "$rid" --self-contained -o "$work/$rid-$name" --nologo -v quiet
      zipdir "$work/$rid-$name" "$out/$name-$version-$rid.zip"
    done
  done
fi
ls -l "$out"
