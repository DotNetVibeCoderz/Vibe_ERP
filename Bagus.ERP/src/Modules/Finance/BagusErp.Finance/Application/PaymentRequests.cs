using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Finance.Application;

/// <param name="Token">The secret of the request; services that need an order number use it, so their confirmation finds the request.</param>
public sealed record PaymentLinkInfo(Guid RequestId, string Number, string InvoiceNo, string Currency, decimal Amount, string Customer, string? Email, string ReturnUrl, string? Token = null);
/// <summary>A genuine confirmation. An amount of 0 means the service reported something other than a payment (pending, expired), which is acknowledged and not booked.</summary>
public sealed record GatewayPayment(string Token, decimal Amount, string Reference);

/// <summary>A payment service such as a card or QRIS provider. Plugins add them; Bagus ERP itself has only <see cref="SignedCallbackGateway"/>.</summary>
public interface IPaymentGateway
{
    string Code { get; }
    /// <summary>The page of the service where the customer pays, or null to show the page of Bagus ERP.</summary>
    Task<string?> CreateLinkAsync(PaymentLinkInfo info, CancellationToken ct);
    /// <summary>Reads a confirmation the service sent. Returns null when it is not genuine or not a payment.</summary>
    Task<GatewayPayment?> ReadCallbackAsync(HttpRequest request, CancellationToken ct);
}

/// <summary>
/// Confirmations signed with the secret <c>Payments:Secret</c>: the header <c>X-Signature</c> is the hex HMAC-SHA256 of the body
/// <c>{"token": "...", "amount": 100000, "reference": "..."}</c>. A small bridge to any provider can send these.
/// </summary>
public sealed class SignedCallbackGateway(IConfiguration config) : IPaymentGateway
{
    public string Code => "signed";
    public Task<string?> CreateLinkAsync(PaymentLinkInfo info, CancellationToken ct) => Task.FromResult<string?>(null);

    public static string Sign(string secret, string body) => Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body)));

    public async Task<GatewayPayment?> ReadCallbackAsync(HttpRequest request, CancellationToken ct)
    {
        if (config["Payments:Secret"] is not { Length: >= 16 } secret) return null;
        using var reader = new StreamReader(request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(ct);
        if (body.Length > 10_000) return null;
        var given = request.Headers["X-Signature"].ToString();
        var wanted = Sign(secret, body);
        if (given.Length != wanted.Length || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(given), Encoding.ASCII.GetBytes(wanted))) return null;
        var o = JsonNode.Parse(body) as JsonObject;
        return o?["token"]?.GetValue<string>() is { Length: > 0 } token && o["amount"]?.GetValue<decimal>() is > 0 and var amount ? new(token, amount, o["reference"]?.ToString() ?? "") : null;
    }
}

public sealed class PaymentRequestHandler(ErpDbContext db, IEnumerable<IPaymentGateway> gateways, IConfiguration config) : DocumentHandler<PaymentRequest>
{
    private async Task<OpenItem> ItemAsync(PaymentRequest r, CancellationToken ct)
    {
        var id = r.OpenItemId;
        var item = await db.Set<OpenItem>().AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw new ValidationException("The invoice was not found.");
        return item.Kind == OpenItemKind.Receivable && item.Active ? item : throw new BusinessRuleException($"{item.Code} is not an open receivable.");
    }

    protected override async Task BeforeSaveAsync(PaymentRequest r, CancellationToken ct)
    {
        var item = await ItemAsync(r, ct);
        if (r.Amount <= 0) r.Amount = item.Amount - item.Paid;
        r.Gateway = string.IsNullOrWhiteSpace(r.Gateway) ? "transfer" : r.Gateway.Trim().ToLowerInvariant();
    }

    protected override async Task ValidateAsync(PaymentRequest r, CancellationToken ct)
    {
        var item = await ItemAsync(r, ct);
        if (r.Amount > item.Amount - item.Paid) throw new BusinessRuleException($"Only {item.Amount - item.Paid:N0} of {item.Code} is open.");
        if (r.Gateway != "transfer" && gateways.All(g => g.Code != r.Gateway)) throw new ValidationException($"There is no payment service '{r.Gateway}'.");
    }

    protected override async Task PostAsync(PaymentRequest r, CancellationToken ct)
    {
        var item = await ItemAsync(r, ct);
        r.Token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        var own = $"{(config["App:BaseUrl"] ?? "").TrimEnd('/')}/api/v1/pay/{r.Token}";
        var partner = await db.Set<Partner>().AsNoTracking().FirstAsync(p => p.Id == item.PartnerId, ct);
        r.Link = gateways.FirstOrDefault(g => g.Code == r.Gateway) is { } gateway
            ? await gateway.CreateLinkAsync(new(r.Id, r.DocNo, item.Code, item.Currency, r.Amount, partner.Name, partner.Email, own, r.Token), ct) ?? own
            : own;
    }

    protected override Task CancelAsync(PaymentRequest r, CancellationToken ct) => r.Paid > 0 ? throw new BusinessRuleException($"{r.DocNo} is paid. Cancel the receipt {r.PaymentNo} instead.") : Task.CompletedTask;
}

/// <summary>The public side: the page a customer opens, and the confirmation that books the money.</summary>
public sealed class PaymentLinks(ErpScopeFactory scopes, IEnumerable<IPaymentGateway> gateways)
{
    private async Task<PaymentRequest?> FindAsync(string token, CancellationToken ct)
    {
        if (token.Length is < 30 or > 48 || !token.All(char.IsAsciiHexDigitLower)) return null;
        await using var scope = scopes.CreateSystem();
        var requests = scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<PaymentRequest>().IgnoreQueryFilters().AsNoTracking().Where(r => r.Status == DocumentStatus.Posted);
        // Services with short order numbers (DOKU takes 30 characters) send the start of the token: 120 random bits, still unguessable.
        return token.Length == 48
            ? await requests.FirstOrDefaultAsync(r => r.Token == token, ct)
            : await requests.Where(r => r.Token!.StartsWith(token)).Take(2).ToListAsync(ct) is [var only] ? only : null;
    }

    public async Task<IResult> PageAsync(string token, CancellationToken ct)
    {
        if (await FindAsync(token, ct) is not { } r) return Results.NotFound();
        await using var scope = scopes.CreateSystem(r.TenantId, r.CompanyId);
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<ErpDbContext>();
        var item = await db.Set<OpenItem>().AsNoTracking().FirstAsync(i => i.Id == r.OpenItemId, ct);
        var company = await db.Set<Company>().AsNoTracking().FirstAsync(c => c.Id == r.CompanyId, ct);
        var account = await db.Set<Account>().AsNoTracking().Where(a => a.Id == r.AccountId).Select(a => a.Name).FirstAsync(ct);
        var how = await sp.GetRequiredService<ParameterService>().GetAsync("finance.transfer-instructions", null, ct);
        static string H(string? s) => WebUtility.HtmlEncode(s ?? "");
        var paid = r.Paid >= r.Amount;
        var html = $$"""
            <!doctype html><html lang="id"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'"><title>{{H(company.Name)}}</title>
            <style>body{font:16px/1.5 system-ui,sans-serif;margin:0;background:#f3f5fa;color:#16203a}main{max-width:480px;margin:40px auto;background:#fff;border-radius:10px;padding:28px;border-top:6px solid #16254a}h1{font-size:1.2rem;margin:0 0 4px}.big{font-size:2rem;font-weight:700;margin:16px 0}.ok{color:#1b7f5c;font-weight:700}pre{white-space:pre-wrap;font:inherit;background:#f3f5fa;padding:12px;border-radius:8px}small{color:#55617d}</style></head>
            <body><main><h1>{{H(company.Name)}}</h1><small>{{H(item.Code)}} · {{H(r.DocNo)}}</small>
            <div class="big">{{H(item.Currency)}} {{r.Amount - r.Paid:N0}}</div>
            {{(paid ? "<p class=\"ok\">Lunas · Paid. Terima kasih.</p>" : $"<p>Transfer ke · Transfer to: <b>{H(account)}</b></p><pre>{H(how ?? "")}</pre><p><small>Cantumkan {H(r.DocNo)} sebagai berita transfer · Mention {H(r.DocNo)} with the transfer.</small></p>")}}
            </main></body></html>
            """;
        return Results.Content(html, "text/html; charset=utf-8");
    }

    public async Task<IResult> CallbackAsync(string gatewayCode, HttpRequest request, CancellationToken ct)
    {
        if (gateways.FirstOrDefault(g => g.Code == gatewayCode) is not { } gateway || await gateway.ReadCallbackAsync(request, ct) is not { } paid) return Results.Unauthorized();
        // Genuine but not a payment, such as pending or expired: answered, so the service stops repeating it, and nothing is booked.
        if (paid.Amount <= 0) return Results.Ok(new { receipt = (string?)null });
        return Results.Ok(new { receipt = await ConfirmAsync(paid, ct) });
    }

    /// <summary>Books a confirmed payment once; a repeated confirmation returns the same receipt.</summary>
    public async Task<string?> ConfirmAsync(GatewayPayment paid, CancellationToken ct)
    {
        if (await FindAsync(paid.Token, ct) is not { } found) return null;
        await using var scope = scopes.CreateSystem(found.TenantId, found.CompanyId);
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<ErpDbContext>();
        return await db.InTransactionAsync(async () =>
        {
            var r = await db.Set<PaymentRequest>().FirstAsync(x => x.Id == found.Id, ct);
            if (r.PaymentNo is not null) return r.PaymentNo;
            var item = await db.Set<OpenItem>().AsNoTracking().FirstAsync(i => i.Id == r.OpenItemId, ct);
            var documents = sp.GetRequiredService<DocumentService>();
            var payment = await documents.CreateStepAsync("payments", new JsonObject
            {
                ["direction"] = "Receive", ["partnerId"] = item.PartnerId, ["accountId"] = r.AccountId, ["currency"] = item.Currency, ["exchangeRate"] = item.ExchangeRate, ["amount"] = paid.Amount,
                ["reference"] = $"{r.DocNo} {paid.Reference}".Trim(), ["lines"] = new JsonArray(new JsonObject { ["openItemId"] = item.Id, ["amount"] = Math.Min(paid.Amount, item.Amount - item.Paid) })
            }, ct);
            await documents.SubmitAndPostAsync(payment, ct);
            (r.Paid, r.PaymentNo) = (paid.Amount, payment.DocNo);
            await db.SaveChangesAsync(ct);
            return r.PaymentNo;
        }, ct);
    }
}
