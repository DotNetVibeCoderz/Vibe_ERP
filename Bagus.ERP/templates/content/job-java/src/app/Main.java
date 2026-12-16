package app;

import com.gravicode.bagus.BagusClient;
import java.time.LocalDate;
import java.util.Map;

/** Lists the posted sales invoices of the last 30 days. */
public final class Main {
    public static void main(String[] args) {
        LocalDate today = LocalDate.now();
        double total = 0;
        for (Map<String, Object> invoice : Erp.CLIENT.all("sales-invoices", new BagusClient.Query(null, today.minusDays(30), today, Map.of("status", "Posted"), null, null))) {
            double amount = ((Number) invoice.get("total")).doubleValue();
            total += amount;
            System.out.printf("%s  %s  %,18.2f%n", invoice.get("docNo"), invoice.get("date"), amount);
        }
        System.out.printf("Total: %,.2f%n", total);
    }
}
