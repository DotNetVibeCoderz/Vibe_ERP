package app;

import com.gravicode.bagus.BagusClient;
import com.gravicode.bagus.Json;
import com.sun.net.httpserver.HttpExchange;
import com.sun.net.httpserver.HttpServer;
import java.io.IOException;
import java.net.InetSocketAddress;
import java.net.URLDecoder;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.time.Instant;
import java.util.HashMap;
import java.util.HexFormat;
import java.util.Map;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.Executors;
import javax.crypto.Mac;
import javax.crypto.spec.SecretKeySpec;

/** A public order tracking page and a webhook receiver. */
public final class Main {
    private static final String PAGE = """
        <!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Track your order</title><style>body{font:16px/1.5 system-ui,sans-serif;max-width:34rem;margin:12vh auto;padding:0 1rem;color:#16203a}h1{font-size:1.5rem}form{display:grid;gap:.7rem}label{display:grid;gap:.2rem}input,button{font:inherit;padding:.6rem;border:1px solid #b9c2d6;border-radius:8px}button{background:#2b59c3;color:#fff;border:0}.result{margin-top:1.4rem;padding:1rem;border-radius:8px;background:#eef2fb}</style>
        <h1>Track your order</h1><form method="post"><label>Order number <input name="number" required maxlength="40"></label><label>Customer code <input name="customer" required maxlength="40"></label><button>Show status</button></form>@RESULT@</html>""";
    private static final String SECRET = System.getenv().getOrDefault("BAGUS_WEBHOOK_SECRET", "");
    // Deliveries are repeated after a failure. Store the ids in your database when this app has more than one instance.
    private static final Map<String, Instant> SEEN = new ConcurrentHashMap<>();

    public static void main(String[] args) throws IOException {
        int port = Integer.parseInt(System.getenv().getOrDefault("PORT", "5090"));
        HttpServer server = HttpServer.create(new InetSocketAddress("localhost", port), 0);
        server.setExecutor(Executors.newFixedThreadPool(8));
        server.createContext("/", Main::handle);
        server.start();
        System.out.println("http://localhost:" + port);
    }

    private static void handle(HttpExchange x) throws IOException {
        try {
            String path = x.getRequestURI().getPath();
            boolean post = x.getRequestMethod().equals("POST");
            if (path.equals("/bagus") && post) {
                reply(x, accept(read(x, 1_000_000), header(x, "X-Bagus-Timestamp"), header(x, "X-Bagus-Signature")) ? 200 : 401, "");
            } else if (!path.equals("/")) {
                reply(x, 404, "");
            } else {
                String result = "";
                if (post) {
                    Map<String, String> form = form(read(x, 2000));
                    Map<String, Object> order = findOrder(form.getOrDefault("number", "").trim(), form.getOrDefault("customer", "").trim());
                    result = "<p class=\"result\">" + (order == null ? "No order matches this number and customer code."
                        : "Order <b>" + escape(order.get("docNo")) + "</b> of " + escape(order.get("date")) + ": <b>" + escape(order.get("status")) + "</b>") + "</p>";
                }
                reply(x, 200, PAGE.replace("@RESULT@", result));
            }
        } catch (Exception e) {
            e.printStackTrace();
            reply(x, 500, "Something went wrong. Try again later.");
        } finally {
            x.close();
        }
    }

    /** Null when the number and the customer code do not belong together. Do not tell visitors which of the two was wrong. */
    private static Map<String, Object> findOrder(String number, String customer) {
        Map<String, Object> order = first("sales-orders", "docNo", number), partner = first("partners", "code", customer);
        return order != null && partner != null && partner.get("id").equals(order.get("partnerId")) ? order : null;
    }

    private static Map<String, Object> first(String type, String field, String value) {
        if (value.isEmpty()) return null;
        return Erp.CLIENT.list(type, new BagusClient.Query(null, null, null, Map.of(field, "=" + value), 5, null)).items().stream()
            .filter(r -> value.equalsIgnoreCase(String.valueOf(r.get(field)))).findFirst().orElse(null);
    }

    private static boolean accept(byte[] body, String timestamp, String signature) throws Exception {
        if (SECRET.isEmpty() || !timestamp.matches("\\d{1,12}") || Math.abs(Instant.now().getEpochSecond() - Long.parseLong(timestamp)) > 300) return false;
        Mac mac = Mac.getInstance("HmacSHA256");
        mac.init(new SecretKeySpec(SECRET.getBytes(StandardCharsets.UTF_8), "HmacSHA256"));
        mac.update((timestamp + ".").getBytes(StandardCharsets.UTF_8));
        String expected = "sha256=" + HexFormat.of().formatHex(mac.doFinal(body));
        if (!MessageDigest.isEqual(expected.getBytes(StandardCharsets.UTF_8), signature.getBytes(StandardCharsets.UTF_8))) return false;
        SEEN.values().removeIf(at -> at.isBefore(Instant.now().minusSeconds(3600)));
        Map<String, Object> event = Json.object(new String(body, StandardCharsets.UTF_8));
        if (SEEN.putIfAbsent(String.valueOf(event.get("id")), Instant.now()) == null) System.out.println(event.get("type") + " " + Json.write(event.get("data")));
        return true;
    }

    private static byte[] read(HttpExchange x, int limit) throws IOException {
        byte[] data = x.getRequestBody().readNBytes(limit + 1);
        if (data.length > limit) throw new IOException("Request is too large");
        return data;
    }

    private static Map<String, String> form(byte[] body) {
        Map<String, String> values = new HashMap<>();
        for (String pair : new String(body, StandardCharsets.UTF_8).split("&")) {
            String[] p = pair.split("=", 2);
            if (p.length == 2) values.put(URLDecoder.decode(p[0], StandardCharsets.UTF_8), URLDecoder.decode(p[1], StandardCharsets.UTF_8));
        }
        return values;
    }

    private static String header(HttpExchange x, String name) {
        String v = x.getRequestHeaders().getFirst(name);
        return v == null ? "" : v;
    }

    private static String escape(Object v) {
        return String.valueOf(v).replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;").replace("\"", "&quot;");
    }

    private static void reply(HttpExchange x, int status, String html) throws IOException {
        byte[] data = html.getBytes(StandardCharsets.UTF_8);
        x.getResponseHeaders().set("Content-Type", "text/html; charset=utf-8");
        x.sendResponseHeaders(status, data.length == 0 ? -1 : data.length);
        if (data.length > 0) x.getResponseBody().write(data);
    }
}
