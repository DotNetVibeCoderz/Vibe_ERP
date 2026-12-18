"""Takes the screenshots of docs/images from a running demo host, in English and Indonesian.

Usage: python tools/screenshots.py [base-url] [--only assistant,list] [--out docs/images]   (needs: pip install playwright; python -m playwright install chromium)

Start a fresh demo first (Demo:Enabled, sample data). The assistant picture is taken only when the host has an AI model set up
(Ai:Model and Ai:ApiKey or Ai:Endpoint); otherwise the old picture stays. The approvals picture is taken as the demo finance manager, who has a purchase order waiting.
"""
import argparse, pathlib, sys
from playwright.sync_api import sync_playwright

ap = argparse.ArgumentParser()
ap.add_argument("base", nargs="?", default="http://localhost:5080")
ap.add_argument("--only", default="", help="comma-separated picture names to take, such as assistant,list (default: all)")
ap.add_argument("--out", default=str(pathlib.Path(__file__).resolve().parent.parent / "docs" / "images"))
args = ap.parse_args()
BASE, OUT = args.base.rstrip("/"), pathlib.Path(args.out)
ONLY = [n.strip() for n in args.only.split(",") if n.strip()]


def wanted(name):
    return not ONLY or any(name.startswith(n) for n in ONLY)
OUT.mkdir(parents=True, exist_ok=True)
PASSWORD = "Demo12345!"
WORDS = {
    "en": {"filters": "Column filters", "group": "Group by", "category": "Category", "dark": "Dark mode", "add": "Add",
           "question": "Who were the top three customers this year? Show a table with their net sales and share of total sales."},
    "id": {"filters": "Filter kolom", "group": "Kelompokkan menurut", "category": "Kategori", "dark": "Mode gelap", "add": "Tambah",
           "question": "Siapa tiga pelanggan teratas tahun ini? Tampilkan tabel berisi penjualan bersih dan porsinya dari total penjualan."},
}
problems = []


def login(browser, culture, user="admin", **kw):
    page = browser.new_context(**kw).new_page()
    page.set_default_timeout(20000)
    page.on("pageerror", lambda e: problems.append(f"{page.url}: {e}"))
    page.goto(f"{BASE}/account/culture?culture={culture}&returnUrl=/login")
    page.fill("#userName", user); page.fill("#password", PASSWORD); page.click("button[type=submit]")
    page.wait_for_selector(".side", state="attached")
    return page


def theme(page, dark, label):
    """The theme is a saved preference of the user: set it to the one wanted, whatever an earlier run left."""
    page.wait_for_timeout(800)
    now = page.evaluate("getComputedStyle(document.documentElement).colorScheme.includes('dark')")
    if now != dark:
        page.get_by_label(label).first.click(); page.wait_for_timeout(600)


def save(page, name, wait=1200):
    if not wanted(name): return
    page.wait_for_timeout(wait)
    page.screenshot(path=str(OUT / f"{name}.png"))
    print("  ", name)


def open_page(page, url, first_record=False):
    page.goto(BASE + url); page.wait_for_selector("h1")
    if first_record:
        page.wait_for_selector("table.rows tbody a"); page.click("table.rows tbody a"); page.wait_for_selector(".side-panel")


def api(page, method, path, body=None):
    """Calls the REST API from the page, with its cookie and the header the CSRF guard asks of browsers."""
    return page.evaluate("""async ([m, p, b]) => {
        const r = await fetch(p, { method: m, headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'fetch' }, body: b ? JSON.stringify(b) : undefined });
        const t = await r.text(); return { status: r.status, body: t ? JSON.parse(t) : null };
    }""", [method, path, body])


def items_list(page, w):
    """Items, sorted by name, grouped by category, with the column filters open: what every list can do."""
    open_page(page, "/m/items"); page.wait_for_selector("table.rows tbody tr")
    page.locator("table.rows thead th").nth(1).get_by_role("button").first.click()
    page.wait_for_selector("th[aria-sort=ascending]")
    page.get_by_role("button", name=w["filters"]).click()
    group = page.get_by_label(w["group"])
    value = next(o.get_attribute("value") for o in group.locator("option").all() if w["category"] in o.inner_text())
    group.select_option(value)
    page.locator("tr.group button").first.wait_for()
    for b in page.locator("tr.group button").all()[:2]:
        b.click(); page.wait_for_timeout(400)


def till(browser, culture, w, name):
    page = login(browser, culture, viewport={"width": 1280, "height": 850})
    page.goto(f"{BASE}/till/index.html"); page.locator("#tiles button").first.wait_for()
    for item in ("Lampu", "Karpet"):
        page.fill("#search", item); page.locator("#tiles button").first.click()
    page.fill("#search", "")
    save(page, name, 800)
    page.context.close()


with sync_playwright() as pw:
    browser = pw.chromium.launch(args=["--use-gl=swiftshader", "--enable-unsafe-swiftshader"])
    desk = {"viewport": {"width": 1440, "height": 900}}
    for culture, w in WORDS.items():
        print(culture)
        page = login(browser, culture, **desk)
        theme(page, False, w["dark"])
        for url, name, first in [("/dashboards/executive", "dashboard", False), ("/d/sales-orders", "document", True), ("/pos", "pos", False),
                                 ("/reports/balance-sheet", "report", False), ("/crm/pipeline", "pipeline", False)]:
            open_page(page, url, first); save(page, f"{name}-{culture}")
        items_list(page, w); save(page, f"list-{culture}")
        open_page(page, "/warehouse-3d"); save(page, f"warehouse-{culture}", 3000)
        page.goto(BASE + "/assistant"); page.wait_for_selector("h1"); page.wait_for_timeout(800)
        box = page.locator(".chat-input textarea")
        if not wanted("assistant"): pass
        elif box.count() and box.is_enabled():
            box.fill(w["question"]); box.press("Enter")
            page.wait_for_selector("article.turn:not(.mine) .md", timeout=180000)
            save(page, f"assistant-{culture}", 800)
        else:
            print("   no AI model: assistant-%s.png kept" % culture)
        page.context.close()
        # The demo purchase order over 75 million waits for the finance manager.
        page = login(browser, culture, "finance", **desk)
        open_page(page, "/approvals"); page.wait_for_selector(".approval, .empty"); save(page, f"approvals-{culture}")
        page.context.close()
        till(browser, culture, w, f"till-{culture}")

    print("dark and print")
    dark = login(browser, "id", color_scheme="dark", **desk)
    theme(dark, True, WORDS["id"]["dark"])
    for url, name, first in [("/dashboards/executive", "dark-dashboard", False), ("/d/sales-orders", "dark-document", True)]:
        open_page(dark, url, first); save(dark, name)
    items_list(dark, WORDS["id"]); save(dark, "dark-list")
    theme(dark, False, WORDS["id"]["dark"])
    dark.context.close()
    page = login(browser, "id", **desk)
    invoice = api(page, "GET", "/api/v1/sales-invoices?take=1")["body"]["items"][0]["id"]
    page.goto(f"{BASE}/print/sales-invoices/{invoice}"); page.wait_for_selector("iframe.print-frame, header h1"); save(page, "print", 1500)
    page.context.close()

    print("phone")
    phone = login(browser, "id", viewport={"width": 390, "height": 844}, device_scale_factor=2, is_mobile=True, has_touch=True)
    for url, name, first in [("/dashboards/executive", "mobile-dashboard", False), ("/d/sales-orders", "mobile-document", True), ("/pos", "mobile-pos", False)]:
        open_page(phone, url, first); save(phone, name)
    browser.close()

if problems:
    print("Errors in the pages:", *problems, sep="\n  ")
    sys.exit(1)
