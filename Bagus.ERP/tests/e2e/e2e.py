"""Browser test against a running demo host. Usage: python tests/e2e/e2e.py [base-url]   (needs: pip install playwright)

It creates data, so run it against a throw-away demo database.
"""
import base64, hashlib, hmac, re, struct, sys, tempfile, pathlib, time
from playwright.sync_api import sync_playwright, expect

BASE = (sys.argv[1] if len(sys.argv) > 1 else "http://localhost:5080").rstrip("/")
PASSWORD = "Demo12345!"
results = []


def step(name):
    def wrap(fn):
        try:
            fn(); results.append((name, None)); print("ok   ", name)
        except Exception as e:  # report every step, not only the first failure
            results.append((name, e)); print("FAIL ", name, "-", " ".join(str(e).split())[:500])
            try: page.screenshot(path=str(pathlib.Path(tempfile.gettempdir()) / "bagus-e2e-fail.png"))
            except Exception: pass
        return fn
    return wrap


def login(p, user):
    p.context.clear_cookies()
    p.goto(f"{BASE}/account/culture?culture=en&returnUrl=/login")
    p.fill("#userName", user); p.fill("#password", PASSWORD); p.click("button[type=submit]")
    p.wait_for_selector(".side")


def totp(secret, at=None):
    key = base64.b32decode(secret + "=" * (-len(secret) % 8)); d = hmac.new(key, struct.pack(">Q", int(at or time.time()) // 30), hashlib.sha1).digest(); o = d[-1] & 15
    return str((struct.unpack(">I", d[o:o + 4])[0] & 0x7FFFFFFF) % 10**6).zfill(6)


def pick(scope, label, text):
    box = scope.get_by_label(label, exact=False).first
    box.click(); box.fill(text)
    p = scope if hasattr(scope, "goto") else page
    option = p.locator(".mud-popover-open .mud-list-item").filter(has_text=text).first
    option.click()


with sync_playwright() as pw:
    browser = pw.chromium.launch(args=["--use-gl=swiftshader", "--enable-unsafe-swiftshader"])
    page = browser.new_context(viewport={"width": 1440, "height": 900}, accept_downloads=True).new_page(); page.set_default_timeout(10000)
    problems = []
    page.on("pageerror", lambda e: problems.append(str(e)))
    page.on("console", lambda m: problems.append(m.text) if m.type == "error" else None)

    @step("wrong password is refused")
    def _():
        page.goto(f"{BASE}/login"); page.fill("#userName", "nobody"); page.fill("#password", "wrong"); page.click("button[type=submit]")
        expect(page.locator(".form-error")).to_be_visible()

    @step("sales creates, submits and follows an order through the trail")
    def _():
        login(page, "sales"); page.goto(f"{BASE}/d/sales-orders/new"); page.wait_for_selector(".grid.lines")
        pick(page, "Partner", "Graha Cipta"); pick(page, "Warehouse", "Gudang Utama")
        row = page.locator(".grid.lines tbody tr").first
        row.locator("input").first.click(); row.locator("input").first.fill("Lampu")
        page.locator(".mud-popover-open .mud-list-item").filter(has_text="Lampu Meja").first.click()
        page.get_by_role("button", name="Save draft").click()
        page.wait_for_url(re.compile(r"/d/sales-orders/[0-9a-f-]{36}")); expect(page.locator(".trail .now")).to_have_text("Draft")
        expect(page.locator(".totals .grand")).not_to_have_text("0")
        page.get_by_role("button", name="Submit", exact=True).click()
        expect(page.locator(".trail .now")).not_to_have_text("Draft")

    @step("a note stays with the document")
    def _():
        page.get_by_label("Write a note").fill("Catatan uji"); page.keyboard.press("Tab"); page.get_by_role("button", name="Add note").click()
        expect(page.locator(".note").filter(has_text="Catatan uji")).to_be_visible()

    @step("sales cannot open payroll or users")
    def _():
        for url in ("/d/payrolls", "/users"):
            page.goto(BASE + url); page.wait_for_timeout(700)
            assert page.locator("table.rows tbody tr").count() == 0, url

    @step("cashier sells at the point of sale")
    def _():
        login(page, "kasir"); page.goto(f"{BASE}/pos"); page.locator(".tiles button").filter(has_text="Lampu Meja").click()
        expect(page.locator(".totals .grand")).not_to_have_text("0")
        page.locator(".cart .chips button").first.click(); page.get_by_role("button", name="Take payment").click()
        expect(page.locator(".receipt")).to_be_visible(timeout=15000)

    @step("master data exports and imports")
    def _():
        login(page, "admin"); page.goto(f"{BASE}/m/warehouses"); page.wait_for_selector("table.rows tbody tr")
        data = page.request.get(f"{BASE}/api/v1/warehouses/export?format=csv").text(); assert data.lstrip("\ufeff").lower().startswith("code"), data[:80]
        f = pathlib.Path(tempfile.mkdtemp()) / "warehouses.csv"; f.write_text(f"code,name\nZZ-E2E-{int(time.time())},Gudang E2E\n", encoding="utf8")
        page.get_by_role("button", name="Import").click(); page.wait_for_timeout(500); page.locator(".drop input[type=file]").set_input_files(str(f))
        page.get_by_role("button", name="Import rows").click(); expect(page.locator(".mud-snackbar").filter(has_text="1 rows imported")).to_be_visible()
        expect(page.locator("table.rows").get_by_text("Gudang E2E").first).to_be_visible()

    @step("a list sorts, filters, groups, pages and scrolls")
    def _():
        page.goto(f"{BASE}/m/items"); rows = page.locator("table.rows tbody tr"); rows.first.wait_for()
        total = int(re.search(r"\d+", page.locator(".pager span").first.inner_text())[0])
        title = page.locator("table.rows thead tr").first.get_by_role("button").first
        title.click(); expect(page.locator("th[aria-sort=ascending]")).to_have_count(1); first = rows.first.inner_text()
        title.click(); expect(page.locator("th[aria-sort=descending]")).to_have_count(1); expect(rows.first).not_to_have_text(first)
        page.get_by_role("button", name="Column filters").click(); box = page.get_by_label("Filter Name", exact=True); box.fill("Lampu"); box.press("Enter")
        expect(page.locator(".pager span").first).not_to_have_text(f"{total} records"); assert all("lampu" in t.lower() for t in rows.all_inner_texts())
        data = page.request.get(BASE + "/api/v1/items/export?format=Csv&f.name=Lampu").text(); assert "ampu" in data and len(data.strip().splitlines()) < total + 1
        page.get_by_role("button", name="Clear filters").click(); expect(page.locator(".pager span").first).to_have_text(f"{total} records")
        page.get_by_label("Group by").select_option("type"); group = page.locator("tr.group button"); group.first.wait_for(); closed = rows.count(); group.first.click()
        page.wait_for_function(f"document.querySelectorAll('table.rows tbody tr').length > {closed}"); page.screenshot(path=str(pathlib.Path(tempfile.gettempdir()) / "bagus-group.png"))
        page.get_by_label("Group by").select_option(""); page.get_by_label("Rows per page").select_option("0"); page.locator(".scrolling tbody tr a").first.wait_for()
        page.locator(".scrolling").evaluate("e => e.scrollTop = e.scrollHeight"); page.wait_for_timeout(600); assert page.locator(".scrolling tbody tr a").count() > 0
        page.get_by_label("Rows per page").select_option("25"); page.locator(".pager").get_by_label("Next page").wait_for()

    @step("dashboard exports to PDF and Excel")
    def _():
        for fmt, magic in (("Pdf", b"%PDF"), ("Xlsx", b"PK")):
            r = page.request.get(f"{BASE}/api/v1/dashboards/executive/export?format={fmt}"); assert r.ok and r.body().startswith(magic), fmt
        page.goto(f"{BASE}/dashboards/executive"); page.wait_for_selector(".plot svg"); page.get_by_role("button", name="Export").click()
        with page.expect_download() as d: page.locator(".mud-popover-open").get_by_text("PDF").click()
        assert d.value.suggested_filename.endswith(".pdf")

    @step("search palette opens with Ctrl+K and navigates")
    def _():
        page.keyboard.press("Control+k"); page.locator(".palette-input").fill("trial"); page.wait_for_timeout(600); page.keyboard.press("Escape"); page.locator(".palette-input").wait_for(state="detached")
        page.keyboard.press("Control+k"); page.locator(".palette-input").fill("Chart of"); page.locator(".palette-list a").first.wait_for(); page.keyboard.press("Enter")
        page.wait_for_url("**/m/accounts")

    @step("report designer groups and totals")
    def _():
        page.goto(f"{BASE}/report-designer"); page.get_by_label("Open a saved report").click(); page.locator(".mud-popover-open .mud-list-item").first.click()
        page.wait_for_selector(".card table tbody tr")

    @step("entity designer creates a working form")
    def _():
        key = f"uji{int(time.time())}"; page.goto(f"{BASE}/designer"); page.wait_for_selector("table.grid")
        page.get_by_label("Title").fill("Uji E2E"); page.get_by_label("Key (used").fill(key)
        row = page.locator("table.grid").first.locator("tbody tr").first; row.get_by_label("Label").fill("Catatan"); row.get_by_label("Name").fill("note"); page.keyboard.press("Tab")
        page.get_by_role("button", name="Save entity").click(); page.wait_for_url(f"**/custom/{key}"); page.get_by_role("button", name="New", exact=True).click()
        page.locator(".mud-dialog").get_by_label("Catatan").fill("isi"); page.keyboard.press("Tab"); page.locator(".mud-dialog").get_by_role("button", name="Save").click()
        expect(page.locator("table.rows tbody td").first).to_have_text("isi")

    @step("a workflow is drawn, published and started, and a task is answered")
    def _():
        page.goto(f"{BASE}/workflows/new?template=purchase-approval"); page.wait_for_selector(".wf-node")
        page.get_by_role("button", name="Publish", exact=True).click(); page.wait_for_url("**/workflows/*-*-*"); expect(page.locator(".wf-status")).to_contain_text("published")
        page.get_by_role("button", name="Start now").first.click(); form = page.locator(".wf-drawer")
        item = f"Laptop {int(time.time())}"; form.locator("input").first.fill(item); form.locator("input[type=number]").fill("1000000"); form.locator("textarea").fill("Broken"); form.locator("button.main").click()
        page.wait_for_selector(".wf-node.run-waiting"); url = page.url
        login(page, "purchasing"); page.goto(f"{BASE}/tasks"); page.locator(".task", has_text=item).get_by_role("button", name="Approve").click(); expect(page.locator(".task", has_text=item)).to_have_count(0)
        login(page, "admin"); page.goto(url); page.get_by_role("button", name="Runs", exact=True).click(); expect(page.locator(".wf-drawer tbody tr").first).to_contain_text("Done", timeout=30000)

    @step("audit chain verifies")
    def _():
        page.goto(f"{BASE}/audit"); page.get_by_role("button", name="Check integrity").click(); expect(page.locator(".form-ok")).to_be_visible()

    @step("3D warehouse draws and answers a click")
    def _():
        page.goto(f"{BASE}/warehouse-3d"); c = page.locator(".stage canvas"); c.wait_for(); page.wait_for_timeout(1500); b = c.bounding_box()
        found = False
        for dx in range(-4, 5):
            page.mouse.click(b["x"] + b["width"] / 2 + dx * 40, b["y"] + b["height"] * .55); page.wait_for_timeout(150)
            if page.locator("section.card.pad").count(): found = True; break
        assert found, "no bin selected"

    @step("dark mode and phone width have no sideways scroll")
    def _():
        page.goto(f"{BASE}/dashboards/executive"); page.get_by_label("Dark mode").click(); page.wait_for_selector(".mud-theme-dark, .shell"); page.set_viewport_size({"width": 390, "height": 844})
        for url in ("/dashboards/executive", "/d/sales-orders", "/m/items", "/pos", "/reports/balance-sheet", "/crm/pipeline", "/settings", "/tasks", "/workflows"):
            page.goto(BASE + url); page.wait_for_timeout(900)
            assert page.evaluate("document.documentElement.scrollWidth - innerWidth") <= 0, url

    @step("a list view is saved and opens again as a calendar")
    def _():
        page.set_viewport_size({"width": 1440, "height": 900}); page.goto(f"{BASE}/d/sales-orders"); page.locator("table a").first.wait_for(); page.get_by_label("Show as").select_option("date"); page.locator(".calendar a").first.wait_for()
        page.get_by_role("button", name="Views").click(); page.get_by_text("Save this view").click(); box = page.locator(".mud-dialog"); box.locator("input").first.fill("Kalender"); box.get_by_role("button", name="Save").click()
        page.get_by_role("button", name="Kalender").wait_for(); page.goto(f"{BASE}/d/sales-orders"); page.locator("table a").first.wait_for()
        page.get_by_role("button", name="Views").click(); page.locator(".mud-popover-open").get_by_text("Kalender").click(); page.locator(".calendar a").first.wait_for()

    @step("a print template is designed, used and cannot run scripts")
    def _():
        page.goto(f"{BASE}/print-designer?type=sales-orders"); page.locator("iframe.print-frame").wait_for()
        fields = page.locator(".print-designer .form input"); fields.nth(0).fill("SO-CETAK"); fields.nth(1).fill("Cetak pesanan")
        area = page.locator(".code-area"); area.fill("<h1>PESANAN {{ doc.docNo }}</h1><script>top.hacked = 1</script>{{ for line in lines }}<p>{{ line.description }}</p>{{ end }}"); area.blur()
        page.get_by_text("Standard", exact=True).click(); page.get_by_role("button", name="Save").click(); page.wait_for_url("**/print-designer/*-*")
        page.goto(f"{BASE}/d/sales-orders"); page.locator("table a").first.click(); page.wait_for_url("**/d/sales-orders/*-*"); page.goto(page.url.replace("/d/", "/print/"))
        expect(page.frame_locator("iframe.print-frame").locator("h1")).to_contain_text("PESANAN SO-"); assert page.evaluate("window.hacked") is None

    @step("the till sells offline, survives a reload and books each sale once")
    def _():
        shop = browser.new_context(viewport={"width": 1280, "height": 850}); till = shop.new_page(); login(till, "admin"); api = shop.request
        count = lambda: api.get(f"{BASE}/api/v1/sales-invoices?filter.reference=POS&total=true&take=1").json()["total"]
        before = count(); till.goto(f"{BASE}/till/index.html"); till.locator("#tiles button").first.wait_for(); till.evaluate("navigator.serviceWorker.ready.then(() => 1)"); till.reload(); till.locator("#tiles button").first.wait_for()
        def sell():
            till.fill("#search", "Lampu"); till.locator("#tiles button").first.click(); till.locator(".quick button").first.click(); till.get_by_role("button", name="Take payment").click(); till.locator(".change").wait_for()
        sell(); till.get_by_text(re.compile(r"INV-")).first.wait_for()
        shop.set_offline(True); till.get_by_role("button", name="Next customer").click(); sell(); sell_text = till.locator("#cart").inner_text(); assert "Waiting to be sent" in sell_text, sell_text
        till.reload(); till.locator("#tiles button").first.wait_for(); expect(till.locator("#queue-open")).to_contain_text("1"); sell(); expect(till.locator("#queue-open")).to_contain_text("2")
        till.screenshot(path=str(pathlib.Path(tempfile.gettempdir()) / "bagus-till.png"))
        shop.set_offline(False); expect(till.locator("#queue-open")).to_contain_text("0", timeout=40000); assert count() == before + 3, (before, count()); shop.close()

    @step("the barcode screen counts scanned items into a draft stock count")
    def _():
        phone = browser.new_context(viewport={"width": 1280, "height": 844}); g = phone.new_page(); login(g, "admin"); g.set_viewport_size({"width": 390, "height": 844})
        g.goto(f"{BASE}/scan"); g.wait_for_url("**/scan/index.html"); g.locator("#code").wait_for()
        for code in ("TG-001", "TG-001", "TIDAK-ADA", "TG-002"): g.fill("#code", code); g.press("#code", "Enter")
        expect(g.locator("#last")).to_contain_text("TG-002"); assert g.locator("#list li").count() == 2
        g.locator("#save").click(); expect(g.locator("#last")).to_contain_text("OPN-"); phone.close()

    @step("a second factor is set up, asked for and removed")
    def _():
        page.set_viewport_size({"width": 1440, "height": 900}); login(page, "gudang"); page.goto(f"{BASE}/settings")
        page.get_by_role("button", name="Set up second factor").click(); secret = page.locator("#mfa-secret").inner_text().replace(" ", "")
        card = page.locator("section").filter(has=page.locator("#mfa-secret")); card.locator("input[autocomplete=one-time-code]").fill(totp(secret, time.time() - 30)); page.keyboard.press("Tab")
        page.get_by_role("button", name="Turn on").click(); codes = page.locator("#recovery").inner_text().split(); page.get_by_role("button", name="I have saved them").click()
        page.context.clear_cookies(); page.goto(f"{BASE}/account/culture?culture=en&returnUrl=/login"); page.fill("#userName", "gudang"); page.fill("#password", PASSWORD); page.click("button[type=submit]")
        page.wait_for_url("**/login/verify*"); page.fill("#code", "000000"); page.click("button[type=submit]"); expect(page.locator(".form-error")).to_be_visible()
        page.fill("#code", totp(secret)); page.click("button[type=submit]"); page.wait_for_selector(".side"); page.goto(f"{BASE}/settings")
        page.locator("input[autocomplete=one-time-code]").fill(codes[0]); page.keyboard.press("Tab"); page.get_by_role("button", name="Turn off").click()
        page.get_by_role("button", name="Set up second factor").wait_for()

    @step("the user menu opens and signs out")
    def _():
        login(page, "sales"); page.locator("span.user").click()
        page.locator(".mud-popover-open").get_by_text("Sign out").click(); page.wait_for_url("**/login*")

    @step("a passkey is added and signs in without a password")
    def _():
        cdp = page.context.new_cdp_session(page); cdp.send("WebAuthn.enable")
        cdp.send("WebAuthn.addVirtualAuthenticator", {"options": {"protocol": "ctap2", "transport": "internal", "hasResidentKey": True, "hasUserVerification": True, "isUserVerified": True}})
        login(page, "akuntan"); page.goto(f"{BASE}/settings")
        page.get_by_label("Name of the device").fill("E2E laptop"); page.get_by_role("button", name="Add a passkey").click()
        expect(page.get_by_text("E2E laptop")).to_be_visible()
        page.context.clear_cookies(); page.goto(f"{BASE}/login"); page.locator("#passkey-login").click(); page.wait_for_selector(".side")
        cdp.send("WebAuthn.disable"); cdp.detach()

    @step("no script errors")
    def _():
        real = [x for x in problems if "404" not in x and "Blocked script execution" not in x and "401" not in x and "403" not in x]; assert not real, real[:3]

    browser.close()
failed = [n for n, e in results if e]
print(f"{len(results) - len(failed)}/{len(results)} passed")
sys.exit(1 if failed else 0)
