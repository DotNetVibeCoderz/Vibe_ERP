"""BAGUS_URL=http://localhost:5080 python -m unittest discover -s tests"""
import http.server, json, os, threading, time, unittest
from bagus_erp import BagusClient, BagusError

URL = os.environ.get("BAGUS_URL")


class Live(unittest.TestCase):
    @unittest.skipUnless(URL, "set BAGUS_URL")
    def test_round_trip(self):
        c, code = BagusClient(URL, user_name="admin", password="Demo12345!"), f"PY-{int(time.time())}"
        p = c.create("partners", {"code": code, "name": "Dari Python", "isCustomer": True})
        self.assertEqual(c.update("partners", p["id"], {"name": "Diubah", "version": p["version"]})["name"], "Diubah")
        with self.assertRaises(BagusError) as e:
            c.update("partners", p["id"], {"name": "x", "version": p["version"]})
        self.assertEqual((e.exception.status, e.exception.code), (409, "conflict"))
        self.assertEqual(len(c.list("partners", filters={"code": code})["items"]), 1)
        self.assertGreater(sum(1 for _ in c.all("journals")), 250)
        item = c.list("items", search="TG-001")["items"][0]
        so = c.create("sales-orders", {"partnerId": p["id"], "lines": [{"itemId": item["id"], "qty": 1}]})
        self.assertNotEqual(c.act("sales-orders", so["id"], "submit")["status"], "Draft")
        self.assertFalse(c.import_("partners", "p.csv", f"code,name\n{code}-2,Impor\n".encode(), dry_run=True)["applied"])
        self.assertTrue(c.import_("partners", "p.csv", b"code,name\n,Tanpa kode\n")["errors"])
        self.assertTrue(c.export_dashboard("executive").data.startswith(b"%PDF"))
        self.assertGreaterEqual(c.call("inventory-stock-on-hand", {"itemCode": "TG-001"})["qty"], 0)
        self.assertGreater(len(c.report("trial-balance")["rows"]), 5)
        c.deactivate("partners", p["id"])


class Retry(unittest.TestCase):
    def test_same_key_and_new_token(self):
        seen = {"keys": [], "tokens": 0}

        class H(http.server.BaseHTTPRequestHandler):
            def do_POST(self):
                self.rfile.read(int(self.headers["Content-Length"]))
                if self.path == "/api/token":
                    seen["tokens"] += 1; return self.reply(200, {"accessToken": "t", "expiresIn": 3600})
                seen["keys"].append(self.headers["Idempotency-Key"])
                self.reply([503, 401, 201][len(seen["keys"]) - 1], {"id": "1"})
            def reply(self, status, body):
                b = json.dumps(body).encode(); self.send_response(status); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)
            def log_message(self, *a): pass
        s = http.server.ThreadingHTTPServer(("127.0.0.1", 0), H); threading.Thread(target=s.serve_forever, daemon=True).start()
        try:
            self.assertEqual(BagusClient(f"http://127.0.0.1:{s.server_port}", user_name="a", password="b").create("partners", {})["id"], "1")
        finally:
            s.shutdown(); s.server_close()
        self.assertEqual((len(seen["keys"]), len(set(seen["keys"])), seen["tokens"]), (3, 1, 2))


if __name__ == "__main__":
    unittest.main()
