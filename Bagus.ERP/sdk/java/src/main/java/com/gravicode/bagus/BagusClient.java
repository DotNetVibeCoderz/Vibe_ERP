package com.gravicode.bagus;

import java.io.IOException;
import java.net.URI;
import java.net.URLDecoder;
import java.net.URLEncoder;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.nio.charset.StandardCharsets;
import java.time.Duration;
import java.time.Instant;
import java.time.LocalDate;
import java.util.ArrayList;
import java.util.Iterator;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.NoSuchElementException;
import java.util.Set;
import java.util.UUID;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Client for the Bagus ERP API. Thread-safe; keep one instance. Records are maps with the API's field names. */
public final class BagusClient {
    private static final Set<Integer> RETRY = Set.of(429, 502, 503, 504);
    private static final Pattern NAME = Pattern.compile("filename\\*=UTF-8''([^;]+)|filename=\"?([^\";]+)", Pattern.CASE_INSENSITIVE);

    private final String base;
    private final Map<String, Object> login;
    private final HttpClient http;
    private final int maxRetries = 3;
    private String token;
    private Instant expires = Instant.MIN;

    /** An exported file. */
    public record File(String name, String contentType, byte[] data) { }
    /** One page of records. {@code nextCursor} is null on the last page. */
    public record Page(List<Map<String, Object>> items, String nextCursor) { }
    /** Options for lists. Null fields are ignored. */
    public record Query(String search, LocalDate from, LocalDate to, Map<String, ?> filters, Integer take, String cursor) {
        public static Query search(String text) { return new Query(text, null, null, null, null, null); }
        public static Query where(Map<String, ?> filters) { return new Query(null, null, null, filters, null, null); }
        public static Query all() { return search(null); }
    }

    private BagusClient(String baseUrl, Map<String, Object> login, String token) {
        this.base = baseUrl.replaceAll("/+$", "");
        this.login = login;
        this.token = token;
        this.http = HttpClient.newBuilder().connectTimeout(Duration.ofSeconds(20)).build();
    }

    /** For integrations. Create a client under Administration, Users and roles. */
    public static BagusClient withClient(String baseUrl, String clientId, String clientSecret) { return new BagusClient(baseUrl, map("grantType", "client_credentials", "clientId", clientId, "clientSecret", clientSecret), null); }
    /** For personal scripts. */
    public static BagusClient withPassword(String baseUrl, String userName, String password) { return new BagusClient(baseUrl, map("grantType", "password", "userName", userName, "password", password), null); }
    /** Uses a token you already have. It is not renewed. */
    public static BagusClient withToken(String baseUrl, String token) { return new BagusClient(baseUrl, null, token); }

    /** Builds a record: {@code map("code", "C-1", "name", "Toko")}. Null values are allowed. */
    public static Map<String, Object> map(Object... pairs) {
        Map<String, Object> m = new LinkedHashMap<>();
        for (int i = 0; i < pairs.length; i += 2) m.put((String) pairs[i], pairs[i + 1]);
        return m;
    }

    @SuppressWarnings("unchecked")
    public Page list(String type, Query q) {
        Map<String, Object> p = map("search", q.search(), "from", q.from(), "to", q.to(), "take", q.take(), "cursor", q.cursor());
        if (q.filters() != null) q.filters().forEach((k, v) -> p.put("f." + k, v));
        Map<String, Object> r = request("GET", type + query(p), null);
        return new Page((List<Map<String, Object>>) (List<?>) r.get("items"), (String) r.get("nextCursor"));
    }

    /** Reads every page as you iterate. */
    public Iterable<Map<String, Object>> all(String type, Query q) {
        return () -> new Iterator<>() {
            private Page page = list(type, new Query(q.search(), q.from(), q.to(), q.filters(), 200, q.cursor()));
            private int i;
            @Override public boolean hasNext() {
                while (i >= page.items().size() && page.nextCursor() != null) { page = list(type, new Query(q.search(), q.from(), q.to(), q.filters(), 200, page.nextCursor())); i = 0; }
                return i < page.items().size();
            }
            @Override public Map<String, Object> next() { if (!hasNext()) throw new NoSuchElementException(); return page.items().get(i++); }
        };
    }

    public Map<String, Object> get(String type, String id) { return request("GET", type + "/" + id, null); }
    /** Creates a record or a draft document. */
    public Map<String, Object> create(String type, Map<String, ?> record) { return request("POST", type, record); }
    /** Send the record's "version" to detect changes made by others. */
    public Map<String, Object> update(String type, String id, Map<String, ?> record) { return request("PUT", type + "/" + id, record); }
    /** Retires master data. Documents are cancelled instead. */
    public void deactivate(String type, String id) { request("DELETE", type + "/" + id, null); }
    /** Runs submit, approve, reject, post or cancel. {@code reason} may be null. */
    public Map<String, Object> act(String type, String id, String action, String reason) { return request("POST", type + "/" + id + "/" + action, map("reason", reason)); }
    /** Creates the next document as a draft, for example an invoice from a delivery. */
    public Map<String, Object> convert(String type, String id, String target) { return request("POST", type + "/" + id + "/convert/" + target, null); }

    public File export(String type, String format) { return file(type + "/export" + query(map("format", format))); }

    /** Imports .xlsx or .csv. Either every row is saved or none. The result lists the errors, if any. */
    public Map<String, Object> importFile(String type, String fileName, byte[] data, boolean dryRun) {
        String b = UUID.randomUUID().toString();
        byte[] head = ("--" + b + "\r\nContent-Disposition: form-data; name=\"file\"; filename=\"" + fileName.replaceAll("[\r\n\"]", "_") + "\"\r\nContent-Type: application/octet-stream\r\n\r\n").getBytes(StandardCharsets.UTF_8);
        byte[] tail = ("\r\n--" + b + "--\r\n").getBytes(StandardCharsets.UTF_8);
        byte[] body = new byte[head.length + data.length + tail.length];
        System.arraycopy(head, 0, body, 0, head.length);
        System.arraycopy(data, 0, body, head.length, data.length);
        System.arraycopy(tail, 0, body, head.length + data.length, tail.length);
        HttpResponse<byte[]> r = send("POST", type + "/import?dryRun=" + dryRun, body, "multipart/form-data; boundary=" + b, true);
        Map<String, Object> result = Json.object(text(r));
        if (!result.containsKey("errors")) throw error(r);
        return result;
    }

    public Map<String, Object> report(String key, LocalDate from, LocalDate to) { return request("GET", "reports/" + key + query(map("from", from, "to", to)), null); }
    public File exportReport(String key, String format, LocalDate from, LocalDate to) { return file("reports/" + key + "/export" + query(map("format", format, "from", from, "to", to))); }
    public Map<String, Object> dashboard(String key, LocalDate from, LocalDate to) { return request("GET", "dashboards/" + key + query(map("from", from, "to", to)), null); }
    public File exportDashboard(String key, String format, LocalDate from, LocalDate to) { return file("dashboards/" + key + "/export" + query(map("format", format, "from", from, "to", to))); }

    /** Calls a function of the ERP or of a plugin. The result is a map, a list, a simple value or null. */
    public Object call(String function, Map<String, ?> input) {
        HttpResponse<byte[]> r = send("POST", "functions/" + URLEncoder.encode(function, StandardCharsets.UTF_8), Json.write(input).getBytes(StandardCharsets.UTF_8), "application/json", false);
        return r.body().length == 0 ? null : Json.parse(text(r));
    }

    /** Any other endpoint under /api/v1 that answers with an object. */
    public Map<String, Object> request(String method, String path, Map<String, ?> body) {
        HttpResponse<byte[]> r = send(method, path, body == null ? null : Json.write(body).getBytes(StandardCharsets.UTF_8), "application/json", false);
        return r.body().length == 0 ? Map.of() : Json.object(text(r));
    }

    private static String text(HttpResponse<byte[]> r) { return new String(r.body(), StandardCharsets.UTF_8); }

    private File file(String path) {
        HttpResponse<byte[]> r = send("GET", path, null, null, false);
        Matcher m = NAME.matcher(r.headers().firstValue("Content-Disposition").orElse(""));
        String name = "export";
        while (m.find()) { if (m.group(1) != null) { name = URLDecoder.decode(m.group(1), StandardCharsets.UTF_8); break; } name = m.group(2); }
        return new File(name, r.headers().firstValue("Content-Type").orElse(""), r.body());
    }

    private static String query(Map<String, ?> q) {
        List<String> parts = new ArrayList<>();
        q.forEach((k, v) -> { if (v != null && !v.toString().isEmpty()) parts.add(k + "=" + URLEncoder.encode(v.toString(), StandardCharsets.UTF_8)); });
        return parts.isEmpty() ? "" : "?" + String.join("&", parts);
    }

    private HttpResponse<byte[]> send(String method, String path, byte[] body, String contentType, boolean acceptInvalid) {
        // Every POST carries a key, so a retry after a lost response cannot create a second record.
        String key = method.equals("POST") ? UUID.randomUUID().toString() : null;
        boolean renewed = false;
        for (int attempt = 0; ; attempt++) {
            HttpRequest.Builder b = HttpRequest.newBuilder(URI.create(base + "/api/v1/" + path)).timeout(Duration.ofSeconds(60)).header("Authorization", "Bearer " + auth())
                .method(method, body == null ? HttpRequest.BodyPublishers.noBody() : HttpRequest.BodyPublishers.ofByteArray(body));
            if (key != null) b.header("Idempotency-Key", key);
            if (body != null) b.header("Content-Type", contentType);
            long wait = 250L << attempt;
            try {
                HttpResponse<byte[]> r = http.send(b.build(), HttpResponse.BodyHandlers.ofByteArray());
                int s = r.statusCode();
                if (s < 300 || (acceptInvalid && s == 422)) return r;
                if (s == 401 && !renewed && login != null) { renewed = true; attempt--; synchronized (this) { expires = Instant.MIN; } continue; }
                if (!RETRY.contains(s) || attempt >= maxRetries) throw error(r);
                wait = r.headers().firstValue("Retry-After").filter(x -> x.matches("\\d{1,4}")).map(x -> Long.parseLong(x) * 1000).orElse(wait);
            } catch (IOException e) {
                if (attempt >= maxRetries) throw new BagusException(0, "network", String.valueOf(e.getMessage()), null);
            } catch (InterruptedException e) { throw interrupted(); }
            try { Thread.sleep(wait); } catch (InterruptedException e) { throw interrupted(); }
        }
    }

    private static BagusException interrupted() { Thread.currentThread().interrupt(); return new BagusException(0, "interrupted", "The call was interrupted.", null); }

    private static BagusException error(HttpResponse<byte[]> r) {
        Map<String, Object> p = Map.of();
        try { p = Json.object(text(r)); } catch (RuntimeException e) { /* not a JSON answer */ }
        return new BagusException(r.statusCode(), String.valueOf(p.getOrDefault("title", "http_error")), String.valueOf(p.getOrDefault("detail", "The server answered " + r.statusCode() + ".")), (String) p.get("traceId"));
    }

    private synchronized String auth() {
        if (login == null || Instant.now().isBefore(expires)) return token;
        try {
            HttpResponse<byte[]> r = http.send(HttpRequest.newBuilder(URI.create(base + "/api/token")).timeout(Duration.ofSeconds(30)).header("Content-Type", "application/json").POST(HttpRequest.BodyPublishers.ofString(Json.write(login))).build(), HttpResponse.BodyHandlers.ofByteArray());
            if (r.statusCode() == 429) throw new BagusException(429, "too_many_requests", "Too many sign-ins. Wait a minute and try again.", null);
            if (r.statusCode() != 200) throw new BagusException(r.statusCode(), "unauthorized", "Sign-in failed. Check the credentials.", null);
            Map<String, Object> t = Json.object(text(r));
            expires = Instant.now().plusSeconds(((Number) t.get("expiresIn")).longValue() - 60);
            return token = (String) t.get("accessToken");
        } catch (IOException e) { throw new BagusException(0, "network", String.valueOf(e.getMessage()), null); } catch (InterruptedException e) { throw interrupted(); }
    }
}
