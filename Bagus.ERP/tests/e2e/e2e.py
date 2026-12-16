"""Browser test against a running demo host. Usage: python tests/e2e/e2e.py [base-url]   (needs: pip install playwright)

It creates data, so run it against a throw-away demo database.
"""
import re, sys, tempfile, pathlib, time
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
        page.get_by_role("button", name="Import").click(); page.locator(".drop input[type=file]").set_input_files(str(f))
        page.get_by_role("button", name="Import rows").click(); expect(page.locator(".mud-snackbar").filter(has_text="1 rows imported")).to_be_visible()
        expect(page.locator("table.rows").get_by_text("Gudang E2E").first).to_be_visible()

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
        for url in ("/dashboards/executive", "/d/sales-orders", "/m/items", "/pos", "/reports/balance-sheet", "/crm/pipeline", "/settings"):
            page.goto(BASE + url); page.wait_for_timeout(900)
            assert page.evaluate("document.documentElement.scrollWidth - innerWidth") <= 0, url

    @step("no script errors")
    def _():
        real = [x for x in problems if "404" not in x and "401" not in x and "403" not in x]; assert not real, real[:3]

    browser.close()
failed = [n for n, e in results if e]
print(f"{len(results) - len(failed)}/{len(results)} passed")
sys.exit(1 if failed else 0)
