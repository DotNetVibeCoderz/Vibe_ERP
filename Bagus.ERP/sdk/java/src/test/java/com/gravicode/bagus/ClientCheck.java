package com.gravicode.bagus;

import static com.gravicode.bagus.BagusClient.map;

import com.sun.net.httpserver.HttpServer;
import java.net.InetSocketAddress;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Map;

/** Plain main program, so it needs no test library. Set BAGUS_URL to include the round trip against a demo server. */
public final class ClientCheck {
    private static void check(boolean ok, String what) { if (!ok) throw new AssertionError(what); System.out.println("ok   " + what); }

    public static void main(String[] args) throws Exception {
        String text = "{\"a\":[1,2.50,-32,true,null,\"\\u0041\\n\\\"x\"],\"b\":{}}";
        check(Json.parse(Json.write(Json.parse(text))).equals(Json.parse(text)), "json round trip");
        try { Json.parse("{\"a\":1} x"); check(false, "json rejects trailing text"); } catch (IllegalArgumentException e) { check(true, "json rejects trailing text"); }
        retry();
        String url = System.getenv("BAGUS_URL");
        if (url != null) live(url); else System.out.println("skip live test: set BAGUS_URL");
    }

    private static void retry() throws Exception {
        List<String> keys = new ArrayList<>();
        int[] tokens = {0};
        HttpServer s = HttpServer.create(new InetSocketAddress("127.0.0.1", 0), 0);
        s.createContext("/", x -> {
            x.getRequestBody().readAllBytes();
            boolean token = x.getRequestURI().getPath().equals("/api/token");
            if (token) tokens[0]++; else keys.add(x.getRequestHeaders().getFirst("Idempotency-Key"));
            byte[] b = (token ? "{\"accessToken\":\"t\",\"expiresIn\":3600}" : "{\"id\":\"1\"}").getBytes(StandardCharsets.UTF_8);
            x.sendResponseHeaders(token ? 200 : new int[] {503, 401, 201}[keys.size() - 1], b.length);
            x.getResponseBody().write(b);
            x.close();
        });
        s.start();
        Object id = BagusClient.withPassword("http://127.0.0.1:" + s.getAddress().getPort(), "a", "b").create("partners", map()).get("id");
        s.stop(0);
        check("1".equals(id) && keys.size() == 3 && new HashSet<>(keys).size() == 1 && tokens[0] == 2, "retry keeps the key and renews the token");
    }

    private static void live(String url) {
        BagusClient c = BagusClient.withPassword(url, "admin", "Demo12345!");
        String code = "JV-" + System.currentTimeMillis();
        Map<String, Object> p = c.create("partners", map("code", code, "name", "Dari Java", "isCustomer", true));
        String id = (String) p.get("id");
        check("Diubah".equals(c.update("partners", id, map("name", "Diubah", "version", p.get("version"))).get("name")), "update");
        try { c.update("partners", id, map("name", "x", "version", p.get("version"))); check(false, "conflict"); } catch (BagusException e) { check(e.status() == 409 && e.code().equals("conflict"), "conflict"); }
        check(c.list("partners", BagusClient.Query.where(Map.of("code", code))).items().size() == 1, "filter");
        int n = 0;
        for (Map<String, Object> j : c.all("journals", BagusClient.Query.all())) n++;
        check(n > 250, "all pages");
        Object item = c.list("items", BagusClient.Query.search("TG-001")).items().get(0).get("id");
        Map<String, Object> so = c.create("sales-orders", map("partnerId", id, "lines", List.of(map("itemId", item, "qty", 1))));
        check(!"Draft".equals(c.act("sales-orders", (String) so.get("id"), "submit", null).get("status")), "submit");
        check(Boolean.FALSE.equals(c.importFile("partners", "p.csv", ("code,name\n" + code + "-2,Impor\n").getBytes(StandardCharsets.UTF_8), true).get("applied")), "import dry run");
        check(!((List<?>) c.importFile("partners", "p.csv", "code,name\n,Tanpa kode\n".getBytes(StandardCharsets.UTF_8), false).get("errors")).isEmpty(), "import errors");
        check(new String(c.exportDashboard("executive", "pdf", null, null).data(), 0, 4, StandardCharsets.ISO_8859_1).equals("%PDF"), "dashboard pdf");
        check(((Map<?, ?>) c.call("inventory-stock-on-hand", map("itemCode", "TG-001"))).get("qty") instanceof Number, "function");
        check(!((List<?>) c.report("trial-balance", null, null).get("rows")).isEmpty(), "report");
        c.deactivate("partners", id);
    }
}
