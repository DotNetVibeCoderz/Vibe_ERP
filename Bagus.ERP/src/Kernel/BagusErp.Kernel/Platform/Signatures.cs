using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Email;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Reporting;
using BagusErp.Kernel.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ValidationException = BagusErp.Abstractions.ValidationException;

namespace BagusErp.Kernel.Platform;

public enum SignatureState { Waiting, Signed, Declined }

/// <summary>
/// A request to sign a document through a link. What was signed is proven by a hash of the document as the signer saw it, the drawn
/// signature, the time and the address it came from. It is an electronic signature, not a certified one (PSrE).
/// </summary>
[ErpType("signature-requests", "Signature requests", ReadOnly = true, Icon = "Draw")]
public sealed class SignatureRequest : MasterEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    [Field("Document type", Order = 1, List = true), MaxLength(64)] public string TypeKey { get; set; } = "";
    public Guid DocumentId { get; set; }
    [Field("Document", Order = 2, List = true), MaxLength(64)] public string DocumentNo { get; set; } = "";
    [Field("Signer", Order = 3, List = true), MaxLength(128)] public string SignerName { get; set; } = "";
    [Field("Signer e-mail", Order = 4), MaxLength(256)] public string? SignerEmail { get; set; }
    [Field("State", Order = 5, List = true)] public SignatureState State { get; set; }
    [Field("Valid until", Order = 6, List = true)] public DateOnly ValidUntil { get; set; }
    [Field("Signed at", Order = 7, List = true)] public DateTime? SignedAt { get; set; }
    [Field("Signed as", Order = 8), MaxLength(128)] public string? SignedName { get; set; }
    [Field("From address", Order = 9), MaxLength(64)] public string? SignedFrom { get; set; }
    [Field("Document hash (SHA-256)", Order = 10), MaxLength(64)] public string DocumentHash { get; set; } = "";
    public string? SignatureImage { get; set; }
    [MaxLength(64)] public string Token { get; set; } = "";
    public Guid RequestedBy { get; set; }
}

public sealed record SignatureInfo(Guid Id, string Link);

public sealed class SignatureService(ErpDbContext db, ErpContext ctx, TypeRegistry types, PrintService printing, IConfiguration config, IEnumerable<IEmailSender> senders)
{
    public const string Create = "platform.signature-requests.create";

    public static string Hash(PrintModel m) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { m.Title, m.Number, Fields = m.Fields.Select(f => new[] { f.Label, f.Text }), m.Rows, Totals = m.Totals.Select(f => new[] { f.Label, f.Text }) })));

    public async Task<SignatureInfo> RequestAsync(string key, Guid id, string signer, string? email, int days = 14, CancellationToken ct = default)
    {
        ctx.Require(Create);
        var type = types.Get(key);
        ctx.Require(type.Permission("read"));
        if (string.IsNullOrWhiteSpace(signer) || days is < 1 or > 90) throw new ValidationException("Give the signer's name and 1 to 90 days.");
        var model = await printing.ModelAsync(key, id, ct);
        var r = new SignatureRequest
        {
            Code = $"SIG-{SequentialId.Next():N}"[..20], Name = $"{model.Number} · {signer.Trim()}", TypeKey = key, DocumentId = id, DocumentNo = model.Number, SignerName = signer.Trim(), SignerEmail = email?.Trim(),
            ValidUntil = ctx.Today.AddDays(days), DocumentHash = Hash(model), Token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24)), RequestedBy = ctx.UserId
        };
        db.Add(r);
        await db.SaveChangesAsync(ct);
        var link = $"{(config["App:BaseUrl"] ?? "").TrimEnd('/')}/api/v1/sign/{r.Token}";
        if (!string.IsNullOrWhiteSpace(r.SignerEmail) && senders.FirstOrDefault() is { } mail)
            await mail.SendAsync(new EmailMessage([r.SignerEmail], $"{model.Company.Name}: {model.Title} {model.Number}", $"{r.SignerName},\n\n{model.Company.Name} asks you to sign {model.Title} {model.Number}:\n{link}\n\nThe link works until {r.ValidUntil:dd MMM yyyy}."), ct);
        return new(r.Id, link);
    }
}

/// <summary>The public side: the page the signer opens and the signature it sends.</summary>
public sealed class SignaturePages(ErpScopeFactory scopes)
{
    private async Task<SignatureRequest?> FindAsync(string token, CancellationToken ct)
    {
        if (token.Length != 48) return null;
        await using var scope = scopes.CreateSystem();
        return await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<SignatureRequest>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(r => r.Token == token && r.Active, ct);
    }

    /// <summary>Reads the document with no more rights than reading its type: fields behind other permissions stay hidden.</summary>
    private AsyncServiceScope ScopeFor(SignatureRequest r, TypeRegistry types) =>
        scopes.Create(new ErpContext { TenantId = r.TenantId, CompanyId = r.CompanyId, UserId = r.RequestedBy, UserName = "signer", DisplayName = r.SignerName, Permissions = [types.Get(r.TypeKey).Permission("read")] });

    public async Task<IResult> PageAsync(string token, HttpContext http, CancellationToken ct)
    {
        if (await FindAsync(token, ct) is not { } r) return Results.NotFound();
        var types = http.RequestServices.GetRequiredService<TypeRegistry>();
        await using var scope = ScopeFor(r, types);
        var m = await scope.ServiceProvider.GetRequiredService<PrintService>().ModelAsync(r.TypeKey, r.DocumentId, ct);
        var l = scope.ServiceProvider.GetRequiredService<Localization.Localizer>();
        static string H(string? s) => WebUtility.HtmlEncode(s ?? "");
        var changed = SignatureService.Hash(m) != r.DocumentHash;
        var state = r.State switch
        {
            SignatureState.Signed => $"<p class=\"ok\">Ditandatangani · Signed: {H(r.SignedName)}, {r.SignedAt:dd MMM yyyy HH:mm} UTC</p>",
            SignatureState.Declined => "<p class=\"bad\">Ditolak · Declined</p>",
            _ when changed => "<p class=\"bad\">Dokumen berubah setelah permintaan dikirim · The document changed after the request was sent.</p>",
            _ when DateOnly.FromDateTime(DateTime.UtcNow) > r.ValidUntil => "<p class=\"bad\">Tautan kedaluwarsa · The link has expired.</p>",
            _ => $"""
                <form method="post" id="sign"><label>Nama lengkap · Full name<input name="name" required maxlength="128" value="{H(r.SignerName)}"></label>
                <p>Tanda tangan di kotak · Sign in the box</p><canvas id="pad" width="560" height="180"></canvas><input type="hidden" name="image" id="image">
                <p><button type="button" id="clear">Hapus · Clear</button> <button type="submit" name="decision" value="sign" class="main">Tanda tangani · Sign</button> <button type="submit" name="decision" value="decline">Tolak · Decline</button></p></form>
                """
        };
        var html = $$"""
            <!doctype html><html lang="id"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; script-src 'self'; img-src data:; form-action 'self'"><title>{{H(m.Number)}}</title>
            <style>body{font:15px/1.5 system-ui,sans-serif;margin:0;background:#f3f5fa;color:#16203a}main{max-width:760px;margin:24px auto;background:#fff;padding:28px;border-top:6px solid #16254a}table{width:100%;border-collapse:collapse}td,th{padding:6px;border-bottom:1px solid #dde3ef;text-align:left}.n{text-align:right}canvas{border:1px dashed #55617d;max-width:100%;touch-action:none;background:#fff}input{display:block;width:100%;padding:8px;margin:4px 0 12px}button{padding:10px 16px}.main{background:#2b59c3;color:#fff;border:0}.ok{color:#1b7f5c;font-weight:700}.bad{color:#b3261e;font-weight:700}small{color:#55617d}</style></head>
            <body><main><h2>{{H(m.Company.Name)}}</h2><h1>{{H(m.Title)}} {{H(m.Number)}}</h1>
            <table>{{string.Concat(m.Fields.Select(f => $"<tr><th>{H(f.Label)}</th><td>{H(f.Text)}</td></tr>"))}}</table><br>
            <table><tr>{{string.Concat(m.Columns.Select(c => $"<th class=\"{(c.Numeric ? "n" : "")}\">{H(l[c.Label])}</th>"))}}</tr>{{string.Concat(m.Rows.Select(row => "<tr>" + string.Concat(row.Select((v, i) => $"<td class=\"{(m.Columns[i].Numeric ? "n" : "")}\">{H(v)}</td>")) + "</tr>"))}}</table>
            <table>{{string.Concat(m.Totals.Select(f => $"<tr><td class=\"n\">{H(f.Label)}</td><td class=\"n\"><b>{H(f.Text)}</b></td></tr>"))}}</table>
            <h3>{{H(r.SignerName)}}</h3>{{state}}<p><small>SHA-256 {{r.DocumentHash}}</small></p></main><script src="/sign/sign.js"></script></body></html>
            """;
        return Results.Content(html, "text/html; charset=utf-8");
    }

    public async Task<IResult> SubmitAsync(string token, HttpContext http, CancellationToken ct)
    {
        if (await FindAsync(token, ct) is not { State: SignatureState.Waiting } found) return Results.NotFound();
        var form = await http.Request.ReadFormAsync(ct);
        var name = form["name"].ToString().Trim();
        var image = form["image"].ToString();
        var sign = form["decision"].ToString() == "sign";
        if (sign && (name.Length is 0 or > 128 || !image.StartsWith("data:image/png;base64,", StringComparison.Ordinal) || image.Length > 300_000)) return Results.BadRequest("Give your name and draw your signature.");
        var types = http.RequestServices.GetRequiredService<TypeRegistry>();
        PrintModel m;
        await using (var reader = ScopeFor(found, types)) m = await reader.ServiceProvider.GetRequiredService<PrintService>().ModelAsync(found.TypeKey, found.DocumentId, ct);
        if (SignatureService.Hash(m) != found.DocumentHash || DateOnly.FromDateTime(DateTime.UtcNow) > found.ValidUntil) return Results.Redirect($"/api/v1/sign/{token}");
        await using var scope = scopes.CreateSystem(found.TenantId, found.CompanyId);
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var r = await db.Set<SignatureRequest>().FirstAsync(x => x.Id == found.Id, ct);
        if (r.State != SignatureState.Waiting) return Results.Redirect($"/api/v1/sign/{token}");
        (r.State, r.SignedAt, r.SignedName, r.SignedFrom) = (sign ? SignatureState.Signed : SignatureState.Declined, DateTime.UtcNow, sign ? name : null, http.Connection.RemoteIpAddress?.ToString());
        r.SignatureImage = sign ? image : null;
        Notifications.Add(db, r.RequestedBy, $"{r.DocumentNo}: {(sign ? "signed by" : "declined by")} {r.SignerName}", $"/m/signature-requests/{r.Id}");
        await db.SaveChangesAsync(ct);
        return Results.Redirect($"/api/v1/sign/{token}");
    }
}
