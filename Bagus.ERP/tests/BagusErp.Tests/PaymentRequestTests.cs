using System.Text;
using BagusErp.Abstractions;
using BagusErp.Finance.Application;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

public sealed class PaymentFixture : ErpFixture
{
    public const string Secret = "rahasia-uji-0123456789";
    protected override Dictionary<string, string?> Settings => new() { ["Payments:Secret"] = Secret, ["App:BaseUrl"] = "https://erp.contoh.example" };
}

/// <summary>Payment links and confirmations from a payment service.</summary>
public class PaymentRequestTests(PaymentFixture erp) : IClassFixture<PaymentFixture>
{
    private static DefaultHttpContext Request(string body, string? signature)
    {
        var http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        if (signature is not null) http.Request.Headers["X-Signature"] = signature;
        return http;
    }

    [Fact]
    public async Task A_link_is_paid_once_and_only_a_signed_confirmation_counts()
    {
        var bank = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Account>().Where(a => a.Code == "1120").Select(a => a.Id).FirstAsync());
        var invoice = await erp.PostAsync("sales-invoices", await erp.DraftAsync("sales-invoices", new { partnerId = erp.Customer, lines = new[] { new { description = "Jasa", qty = 1, unitPrice = 500_000 } } }));
        var item = await erp.Run<ISubledger, Guid?>(s => s.FindAsync("sales-invoices", invoice));
        await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("payment-requests", await erp.DraftAsync("payment-requests", new { openItemId = item, accountId = bank, amount = 900_000 })));
        var request = await erp.PostAsync("payment-requests", await erp.DraftAsync("payment-requests", new { openItemId = item, accountId = bank }));
        var link = (await erp.GetAsync("payment-requests", request))["link"]!.ToString();
        Assert.StartsWith("https://erp.contoh.example/api/v1/pay/", link);
        var token = link[^48..];

        var page = await erp.As(erp.Admin, async sp =>
        {
            var http = new DefaultHttpContext { RequestServices = sp };
            http.Response.Body = new MemoryStream();
            await (await sp.GetRequiredService<PaymentLinks>().PageAsync(token, CancellationToken.None)).ExecuteAsync(http);
            return Encoding.UTF8.GetString(((MemoryStream)http.Response.Body).ToArray());
        });
        Assert.Contains("500.000", page.Replace(",", "."));

        var gateway = new SignedCallbackGateway(erp.Services.GetRequiredService<IConfiguration>());
        var body = $$"""{"token":"{{token}}","amount":500000,"reference":"QRIS-1"}""";
        Assert.Null(await gateway.ReadCallbackAsync(Request(body, "00").Request, default));
        Assert.Null(await gateway.ReadCallbackAsync(Request(body.Replace("500000", "5"), SignedCallbackGateway.Sign(PaymentFixture.Secret, body)).Request, default));
        var paid = await gateway.ReadCallbackAsync(Request(body, SignedCallbackGateway.Sign(PaymentFixture.Secret, body)).Request, default);
        Assert.NotNull(paid);
        var links = erp.Services.GetRequiredService<PaymentLinks>();
        var receipt = await links.ConfirmAsync(paid!, default);
        Assert.Equal(receipt, await links.ConfirmAsync(paid!, default)); // a repeated confirmation books nothing more
        Assert.False((await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<OpenItem>().FirstAsync(i => i.Id == item))).Active);
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ActAsync("payment-requests", request, DocumentAction.Cancel, "salah"));
        Assert.Null(await links.ConfirmAsync(paid! with { Token = new string('0', 48) }, default));
    }
}
