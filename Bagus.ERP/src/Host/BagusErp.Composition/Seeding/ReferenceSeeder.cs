using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;

namespace BagusErp.Composition.Seeding;

/// <summary>Roles, currencies and approval rules every new tenant starts with.</summary>
public sealed class ReferenceSeeder(ErpDbContext db, EntityService entities) : IDataSeeder
{
    public int Order => 0;

    public static readonly (string Name, string Description, decimal? Limit, string[] Permissions)[] Roles =
    [
        ("Administrator", "Full access", null, ["*"]),
        ("Director", "Reads everything and approves large documents", null, ["hr.self.use", "*.*.read", "*.*.approve", "*.*.export", "ai.*"]),
        ("Finance Manager", "Runs finance and approves journals and payroll", 5_000_000_000, ["hr.self.use", "finance.*", "indonesia.*", "ai.*", "*.*.export", "core.executive.read", "platform.partners.*", "platform.currencies.*", "platform.reports.update", "platform.audit.read", "sales.*.read", "purchasing.*.read", "inventory.*.read", "hr.payrolls.*", "hr.employees.read", "hr.salary.read", "hr.reports.read", "inventory.stock-counts.approve", "sales.credit-notes.*", "purchasing.debit-notes.*"]),
        ("Accountant", "Records journals, invoices and payments", 0, ["hr.self.use", "finance.accounts.*", "finance.journals.create", "finance.journals.update", "finance.journals.submit", "finance.journals.post", "finance.payments.*", "finance.bank-statements.*", "finance.*.read", "sales.sales-invoices.*", "sales.credit-notes.*", "purchasing.purchase-invoices.*", "purchasing.debit-notes.*", "platform.partners.read", "sales.*.read", "purchasing.*.read", "indonesia.*"]),
        ("Sales Manager", "Leads sales and approves large orders", 500_000_000, ["hr.self.use", "sales.*", "crm.*", "platform.partners.*", "inventory.*.read", "ai.assistant.use"]),
        ("Sales", "Quotations, orders and customers", 0, ["hr.self.use", "sales.quotations.*", "sales.sales-orders.create", "sales.sales-orders.update", "sales.sales-orders.submit", "sales.sales-orders.post", "sales.*.read", "crm.*", "platform.partners.read", "platform.partners.create", "platform.partners.update", "inventory.items.read", "inventory.reports.read", "ai.assistant.use"]),
        ("Purchasing", "Requisitions to purchase orders", 0, ["hr.self.use", "purchasing.*", "platform.partners.*", "inventory.*.read", "ai.assistant.use"]),
        ("Warehouse", "Receipts, deliveries and counts", 0, ["hr.self.use", "inventory.*", "purchasing.goods-receipts.*", "purchasing.purchase-returns.*", "purchasing.purchase-orders.read", "purchasing.purchase-requisitions.*", "sales.deliveries.*", "sales.sales-returns.*", "sales.sales-orders.read", "platform.partners.read", "iot.*.read"]),
        ("Production", "Work orders, planning and quality", 0, ["hr.self.use", "manufacturing.*", "inventory.*.read", "iot.*"]),
        ("HR Manager", "Employees, leave and payroll preparation", 0, ["hr.self.use", "hr.*"]),
        ("Cashier", "Point of sale", 0, ["hr.self.use", "sales.pos.sell", "inventory.items.read", "inventory.warehouses.read", "sales.sales-invoices.read"]),
        ("Auditor", "Reads everything, changes nothing", 0, ["*.*.read", "*.*.export"]),
        ("Customer portal", "A customer or supplier in the portal", 0, ["portal.use"])
    ];

    public async Task SeedReferenceAsync(CancellationToken ct)
    {
        foreach (var (name, description, limit, permissions) in Roles) db.Add(new Role { Name = name, Description = description, ApprovalLimit = limit, Permissions = [.. permissions] });
        foreach (var (code, name, symbol, rate) in new[] { ("IDR", "Rupiah", "Rp", 1m), ("USD", "US dollar", "$", 16_500m), ("EUR", "Euro", "€", 19_000m), ("SGD", "Singapore dollar", "S$", 12_700m) })
            db.Add(new Currency { Code = code, Name = name, Symbol = symbol, Rate = rate });
        db.Add(new Partner { Code = "WALKIN", Name = "Pelanggan umum", PaymentTermDays = 0 });
        await db.SaveChangesAsync(ct);
        foreach (var (code, type, min, level, role) in new[]
        {
            ("SO-1", "sales-orders", 100_000_000m, 1, "Sales Manager"), ("PO-1", "purchase-orders", 75_000_000m, 1, "Finance Manager"), ("PO-2", "purchase-orders", 250_000_000m, 2, "Director"), ("CN-1", "credit-notes", 10_000_000m, 1, "Finance Manager"), ("DN-1", "debit-notes", 10_000_000m, 1, "Finance Manager"), ("JV-1", "journals", 0m, 1, "Finance Manager"),
            ("PRL-1", "payrolls", 0m, 1, "Finance Manager"), ("LV-1", "leave-requests", 0m, 1, "HR Manager"), ("OPN-1", "stock-counts", 1_000_000m, 1, "Finance Manager")
        })
            await entities.SaveAsync("approval-rules", null, new JsonObject { ["code"] = code, ["name"] = $"{type} ≥ {min:N0}", ["documentType"] = type, ["minAmount"] = min, ["level"] = level, ["roleName"] = role }, null, ct);
    }
}
