package app;

import com.gravicode.bagus.BagusClient;

final class Erp {
    static final BagusClient CLIENT = BagusClient.withClient(setting("BAGUS_URL"), setting("BAGUS_CLIENT_ID"), setting("BAGUS_CLIENT_SECRET"));

    private Erp() { }

    private static String setting(String name) {
        String value = System.getenv(name);
        if (value == null || value.isEmpty()) throw new IllegalStateException("Set " + name + ".");
        return value;
    }
}
