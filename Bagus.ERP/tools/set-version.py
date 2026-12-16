"""Sets the version everywhere it is written down. Usage: python tools/set-version.py 0.2.0"""
import glob, pathlib, re, sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
new = sys.argv[1]
old = re.search(r"<Version>(.+?)</Version>", (ROOT / "Directory.Build.props").read_text("utf8"))[1]
files = ["Directory.Build.props", "deploy/helm/bagus-erp/Chart.yaml", "sdk/java/pom.xml", "sdk/js/package.json", "sdk/python/pyproject.toml"]
files += [str(pathlib.Path(p).relative_to(ROOT)) for p in glob.glob(str(ROOT / "templates/content/*/*.csproj"))]
files += [str(p.relative_to(ROOT)) for p in (ROOT / "src").rglob("*Module.cs") if "obj" not in p.parts]
for name in files:
    path = ROOT / name
    text = path.read_bytes().decode("utf8")
    if old in text:
        path.write_bytes(text.replace(old, new).encode("utf8")); print(f"{name}: {text.count(old)}")
