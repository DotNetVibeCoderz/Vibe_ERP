"""Creates a project from every template, builds it and runs it against a local ERP.

Usage: python tests/templates.py --feed <NuGet folder> --files <output of tools/pack-release.sh> [--only web-go]
Both folders hold the version under test, so the templates are checked before that version is published.
Needs dotnet, node 22.18+, python, go and a JDK. The last check deploys the plugin template to the running ERP.
"""
import argparse, hashlib, hmac, json, os, pathlib, re, shutil, signal, subprocess, sys, tempfile, time, urllib.error, urllib.parse, urllib.request

a = argparse.ArgumentParser(); a.add_argument("--feed", required=True); a.add_argument("--files", required=True); a.add_argument("--only")
a = a.parse_args()
ROOT, FEED, FILES = pathlib.Path(__file__).resolve().parents[1], pathlib.Path(a.feed).resolve(), pathlib.Path(a.files).resolve()
VERSION = re.search(r"<Version>(.+?)</Version>", (ROOT / "Directory.Build.props").read_text("utf8"))[1]
WORK = pathlib.Path(tempfile.mkdtemp(prefix="bagus-templates-"))
URL, WIN, failed, children = "http://localhost:5080", os.name == "nt", [], []
(WORK / "nuget.config").write_text(f'<configuration><packageSources><clear /><add key="local" value="{FEED}" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources></configuration>')
packages = pathlib.Path(os.environ.get("NUGET_PACKAGES") or pathlib.Path.home() / ".nuget/packages")
for old in packages.glob(f"baguserp.*/{VERSION}"): shutil.rmtree(old)
CLI = ["dotnet", str(ROOT / "tools/BagusErp.Cli/bin/Debug/net10.0/bagus.dll")]
ADMIN = {**os.environ, "BAGUS_URL": URL, "BAGUS_USER": "admin", "BAGUS_PASSWORD": "Demo12345!", "PYTHONUTF8": "1"}
env = dict(ADMIN)


def run(command, folder, env=None, shell=False):
    r = subprocess.run(command, cwd=folder, env=env or ADMIN, shell=shell, capture_output=True, text=True, encoding="utf8", errors="replace", timeout=900)
    if r.returncode: raise RuntimeError(f"{command} ended with {r.returncode}\n{(r.stdout + r.stderr)[-3000:]}")
    return r.stdout


def start(command, folder, env, shell=False):
    p = subprocess.Popen(command, cwd=folder, env=env, shell=shell, stdout=open(WORK / "server.log", "a"), stderr=subprocess.STDOUT, start_new_session=not WIN)
    children.append(p); return p


def stop(p):
    if WIN: subprocess.run(["taskkill", "/F", "/T", "/PID", str(p.pid)], capture_output=True)
    elif p.poll() is None: os.killpg(p.pid, signal.SIGKILL)
    p.wait(30)


def wait(url, seconds=180):
    end = time.time() + seconds
    while True:
        try: return urllib.request.urlopen(url, timeout=5).read()
        except (OSError, urllib.error.URLError):
            if time.time() > end: raise RuntimeError(f"{url} did not answer\n" + (WORK / "server.log").read_text("utf8", "replace")[-3000:])
            time.sleep(1)


def check(name, fn):
    if a.only and a.only not in name: return
    t = time.time()
    try: fn(); print(f"ok    {name} ({time.time() - t:.0f} s)", flush=True)
    except Exception as e: failed.append(name); print(f"FAIL  {name}: {e}", flush=True)


def new(template, name, language=None):
    run(CLI + ["new", template, name] + (["-l", language] if language else []), WORK)
    folder = WORK / name
    for f in folder.rglob("*"):  # before a release, the files of this version are only here
        if f.is_file() and f.suffix in (".json", ".txt"):
            text = f.read_text("utf8"); url = f"https://github.com/DotNetVibeCoderz/Vibe_ERP/releases/download/bagus-erp-v{VERSION}/"
            if url in text: f.write_text(text.replace("bagus-erp @ " + url, FILES.as_posix() + "/").replace(url, ("file:" if f.name == "package.json" else FILES.as_uri() + "/") + (FILES.as_posix() + "/" if f.name == "package.json" else "")), "utf8")
    if language == "Go":
        run(["go", "mod", "edit", f"-replace=github.com/DotNetVibeCoderz/Vibe_ERP/Bagus.ERP/sdk/go={ROOT / 'sdk/go'}"], folder)
    return folder, json.loads((folder / "bagus.json").read_text("utf8"))


def job(template, language, name):
    def go():
        folder, c = new(template, name, language)
        run(CLI + ["build"], folder)
        out = run(CLI + ["run"], folder, env)
        assert "Total" in out, out
    return go


def web(language, name):
    def go():
        folder, c = new("web", name, language)
        run(CLI + ["build"], folder)
        p = start(CLI + ["run"], folder, {**env, "BAGUS_WEBHOOK_SECRET": "only-for-this-test", "PORT": "5090"})
        try:
            page = wait("http://localhost:5090/").decode()
            assert "Track your order" in page
            def ask(number, customer):
                fields = {"number": number, "customer": customer}
                if language == "C#": fields = {"Input.Number": number, "Input.Customer": customer, "_handler": "track", "__RequestVerificationToken": re.search(r'__RequestVerificationToken" value="([^"]+)', page)[1]}
                r = urllib.request.Request("http://localhost:5090/", urllib.parse.urlencode(fields).encode(), {"Cookie": cookie})
                return urllib.request.urlopen(r, timeout=30).read().decode()
            cookie = ""
            if language == "C#":
                with urllib.request.urlopen("http://localhost:5090/") as r: cookie, page = r.headers["Set-Cookie"].split(";")[0], r.read().decode()
            assert ORDER["status"] in ask(ORDER["docNo"], CUSTOMER), "the order was not found"
            assert "No order matches" in ask(ORDER["docNo"], "SOMEONE-ELSE"), "an order is shown to the wrong customer"
            body = json.dumps({"id": "1", "type": "test", "data": {}})
            def hook(secret):
                at = str(int(time.time())); s = "sha256=" + hmac.new(secret.encode(), f"{at}.{body}".encode(), hashlib.sha256).hexdigest()
                try: return urllib.request.urlopen(urllib.request.Request("http://localhost:5090/bagus", body.encode(), {"Content-Type": "application/json", "X-Bagus-Timestamp": at, "X-Bagus-Signature": s}), timeout=30).status
                except urllib.error.HTTPError as e: return e.code
            assert hook("only-for-this-test") == 200 and hook("wrong") == 401, "webhook signature"
        finally: stop(p)
    return go


def plugin():
    folder = WORK / "Acme.Fleet"
    run(CLI + ["test"], folder)
    run(CLI + ["plugin", "deploy"], folder)


def dotnet_new():
    home = {**ADMIN, "DOTNET_CLI_HOME": str(WORK / "home")}
    run(["dotnet", "new", "install", str(FEED / f"BagusErp.Templates.{VERSION}.nupkg")], WORK, home)
    run(["dotnet", "new", "bagus-plugin", "-n", "Other.Plugin"], WORK, home)
    folder = WORK / "Other.Plugin"
    for item, name in (("type", "Route"), ("function", "Distance"), ("handler", "OnInvoice"), ("webpart", "RouteCount"), ("page", "RoutePage"), ("workflow", "Remind")):
        run(["dotnet", "new", "bagus-" + item, "-n", name, "--module", "Other.Plugin", "-o", "Other.Plugin"], folder, home)
    run(["dotnet", "build"], folder)
    run(["dotnet", "new", "bagus-web", "-n", "OtherWeb"], WORK, home); run(["dotnet", "build"], WORK / "OtherWeb")


try:
    # The ERP runs with "bagus dev" inside the plugin, from the files of the release.
    if not a.only: check("dotnet new", dotnet_new)
    new("plugin", "Acme.Fleet")
    items = (("type", "Route"), ("function", "Distance"), ("handler", "OnInvoice"), ("webpart", "RouteCount"), ("page", "RoutePage"), ("workflow", "Remind"))
    for item, name in items: run(CLI + ["new", item, name], WORK / "Acme.Fleet")
    host = WORK / "host"; shutil.unpack_archive(FILES / f"bagus-erp-host-{VERSION}.zip", host)
    start(CLI + ["dev"], WORK / "Acme.Fleet", {**ADMIN, "BAGUS_HOST": str(host)})
    wait(URL + "/health/ready", 300)
    client = json.loads(run(CLI + ["client", "Templates", "--json"] + [x for p in ("sales.sales-orders.read", "sales.sales-invoices.read", "platform.partners.read", "inventory.reports.read") for x in ("--permission", p)], WORK))
    env = {k: v for k, v in ADMIN.items() if k not in ("BAGUS_USER", "BAGUS_PASSWORD")} | {"BAGUS_CLIENT_ID": client["clientId"], "BAGUS_CLIENT_SECRET": client["clientSecret"]}
    ORDER = json.loads(run(CLI + ["list", "sales-orders", "--take", "1", "--json"], WORK))[0]
    CUSTOMER = json.loads(run(CLI + ["get", "partners", ORDER["partnerId"]], WORK))["code"]

    for language in ("C#", "TypeScript", "Python", "Go", "Java"):
        tag = language.lower().replace("#", "sharp")
        check("job-" + tag, job("job", language, "Job" + tag))
        check("web-" + tag, web(language, "Web" + tag))
    for t in ("worker", "webhook", "host"): check(t, lambda t=t: run(["dotnet", "build"], new(t, "My" + t.title())[0]))
    check("plugin tests and deploy", plugin)
    def live():
        out = run(CLI + ["call", "acmefleet-pick-vehicle", "--data", '{"weightKg": 1}'], WORK); assert "freeKg" in out, out
        run(CLI + ["create", "acmefleet-vehicles", "--data", '{"code":"V1","name":"Truk","plateNumber":"B 1 XY","capacityKg":900}'], WORK)
        assert "B 1 XY" in run(CLI + ["call", "acmefleet-pick-vehicle", "--data", '{"weightKg": 800}'], WORK)
        assert "created" in run(CLI + ["workflow", "push", "workflows/new-vehicle.workflow.json"], WORK / "Acme.Fleet")
        assert "updated" in run(CLI + ["workflow", "push", "workflows/new-vehicle.workflow.json"], WORK / "Acme.Fleet")
        run(CLI + ["workflow", "pull", "-o", "pulled"], WORK); assert json.loads((WORK / "pulled/acmefleet-new-vehicle.workflow.json").read_text("utf8"))["steps"]
        assert "acmefleet" in run(CLI + ["status"], WORK)
    check("plugin in the running ERP", live)
finally:
    for p in children: stop(p)
    time.sleep(1); shutil.rmtree(WORK, ignore_errors=True)
print("\n" + (f"{len(failed)} failed: {', '.join(failed)}" if failed else "All templates work."))
sys.exit(1 if failed else 0)
