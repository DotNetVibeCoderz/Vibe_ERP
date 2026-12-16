#!/usr/bin/env bash
# Builds the files of a GitHub release that are not NuGet packages: the host for "bagus dev" and the SDKs for other languages.
# Usage: bash tools/pack-release.sh <output folder>   (needs dotnet, npm, python and a JDK)
set -euo pipefail
cd "$(dirname "$0")/.."
out=$(mkdir -p "$1" && cd "$1" && pwd)
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

(cd sdk/js && npm pack --silent --pack-destination "$out" > /dev/null)
python -m pip wheel --quiet --no-deps -w "$out" sdk/python
mkdir "$work/classes"
javac --release 17 -d "$work/classes" $(find sdk/java/src/main -name '*.java')
jar --create --file "$out/bagus-erp-$version.jar" -C "$work/classes" .

dotnet publish src/Host/BagusErp.Web -c Release -o "$work/host" --nologo -v quiet
python - "$work/host" "$out/bagus-erp-host-$version.zip" <<'PY'
import pathlib, sys, zipfile
root = pathlib.Path(sys.argv[1])
with zipfile.ZipFile(sys.argv[2], "w", zipfile.ZIP_DEFLATED) as z:
    for f in sorted(root.rglob("*")):
        if f.is_file() and "App_Data" not in f.parts: z.write(f, f.relative_to(root))
PY
ls -l "$out"
