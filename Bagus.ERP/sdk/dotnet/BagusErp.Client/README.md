# BagusErp.Client

.NET client for Bagus ERP. Targets .NET 8 and .NET 10, no dependencies.

```csharp
using var erp = new BagusClient(new() { BaseUrl = new("https://erp.example.com"), ClientId = id, ClientSecret = secret });
await foreach (var partner in erp.AllAsync("partners", new() { Search = "jakarta" })) Console.WriteLine(partner["name"]);
```

The client signs in and renews the token, repeats after network errors, and sends an idempotency key with every POST, so a repeat never creates a second record.

Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
