"""Sets the version everywhere it is written down. Usage: python tools/set-version.py 0.2.0"""
import pathlib, re, sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
new = sys.argv[1]
old = re.search(r"<Version>(.+?)</Version>", (ROOT / "Directory.Build.props").read_text("utf8"))[1]
files = ["Directory.Build.props", "deploy/helm/bagus-erp/Chart.yaml", "sdk/java/pom.xml", "sdk/js/package.json", "sdk/python/pyproject.toml", "sdk/rust/Cargo.toml"]
files += [str(p.relative_to(ROOT)) for p in (ROOT / "templates/content").rglob("*") if p.is_file() and not {"bin", "obj", "node_modules"} & set(p.parts)]
files += [str(p.relative_to(ROOT)) for p in (ROOT / "src").rglob("*Module.cs") if "obj" not in p.parts]
for name in files:
    path = ROOT / name
    text = path.read_bytes().decode("utf8")
    if old in text:
        path.write_bytes(text.replace(old, new).encode("utf8")); print(f"{name}: {text.count(old)}")
