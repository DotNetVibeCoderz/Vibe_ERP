using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using BagusErp.Abstractions;
using BagusErp.Crm.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BagusErp.Crm;

/// <summary>Signed links to stop newsletters, so nobody can unsubscribe someone else by guessing.</summary>
public sealed class Unsubscribe(IDataProtectionProvider protection)
{
    private readonly ITimeLimitedDataProtector _p = protection.CreateProtector("bagus.unsubscribe").ToTimeLimitedDataProtector();
    public string Token(Guid tenant, Guid partner) => _p.Protect($"{tenant:N}:{partner:N}", TimeSpan.FromDays(365));
    public (Guid Tenant, Guid Partner)? Read(string token)
    {
        try { var parts = _p.Unprotect(token).Split(':'); return (Guid.Parse(parts[0]), Guid.Parse(parts[1])); }
        catch (CryptographicException) { return null; }
        catch (FormatException) { return null; }
    }
}

public sealed class CampaignHandler(ErpDbContext db, IEnumerable<IEmailSender> senders, Unsubscribe unsubscribe, IConfiguration config) : DocumentHandler<Campaign>
{
    public const int Max = 5000;

    protected override async Task ValidateAsync(Campaign c, CancellationToken ct)
    {
        if (senders.FirstOrDefault() is null) throw new BusinessRuleException("Email is not set up on this server.");
        if (await Audience(c).CountAsync(ct) is var n && n > Max) throw new BusinessRuleException($"{n} recipients; at most {Max} for one campaign.");
    }

    private IQueryable<Partner> Audience(Campaign c)
    {
        var q = db.Set<Partner>().AsNoTracking().Where(p => p.Active && p.Newsletter && p.Email != null && p.Email != "");
        if (c.CustomersOnly) q = q.Where(p => p.IsCustomer);
        if (!string.IsNullOrWhiteSpace(c.City)) { var city = c.City.Trim(); q = q.Where(p => p.City == city); }
        return q;
    }

    protected override async Task PostAsync(Campaign c, CancellationToken ct)
    {
        var mail = senders.First();
        var root = (config["App:BaseUrl"] ?? "").TrimEnd('/');
        foreach (var p in await Audience(c).Take(Max).ToListAsync(ct))
        {
            var link = $"{root}/api/v1/unsubscribe/{Uri.EscapeDataString(unsubscribe.Token(p.TenantId, p.Id))}";
            await mail.SendAsync(new EmailMessage([p.Email!], c.Subject, $"{c.Body}\n\n—\nBerhenti menerima email ini · Stop these e-mails: {link}"), ct);
            c.Sent++;
        }
    }
}

public sealed class SurveyRule(IConfiguration config) : IRecordRule
{
    public Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var s = (Survey)record;
        if (s.Lines.Count == 0) throw new ValidationException("Add at least one question.");
        if (s.Lines.Find(l => l.Kind == QuestionKind.Choice && string.IsNullOrWhiteSpace(l.Options)) is { } bare) throw new ValidationException($"Question {bare.LineNo} needs options.");
        if (s.Token.Length == 0) s.Token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        s.Link = $"{(config["App:BaseUrl"] ?? "").TrimEnd('/')}/api/v1/survey/{s.Token}";
        return Task.CompletedTask;
    }
}

/// <summary>The public pages: answering a survey and leaving the newsletter.</summary>
public sealed class MarketingPages(ErpScopeFactory scopes, Unsubscribe unsubscribe)
{
    private static string Page(string title, string body) => $$"""
        <!doctype html><html lang="id"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; form-action 'self'"><title>{{WebUtility.HtmlEncode(title)}}</title>
        <style>body{font:16px/1.5 system-ui,sans-serif;margin:0;background:#f3f5fa;color:#16203a}main{max-width:620px;margin:32px auto;background:#fff;padding:28px;border-top:6px solid #16254a}fieldset{border:0;padding:0;margin:0 0 18px}legend{font-weight:700;margin-bottom:6px}label{margin-right:12px}textarea,select{width:100%;padding:8px}button{padding:10px 18px;background:#2b59c3;color:#fff;border:0}</style></head><body><main>{{body}}</main></body></html>
        """;

    private async Task<Survey?> SurveyAsync(string token, CancellationToken ct)
    {
        if (token.Length != 48) return null;
        await using var scope = scopes.CreateSystem();
        return await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<Survey>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(s => s.Token == token && s.Active, ct);
    }

    public async Task<IResult> SurveyPageAsync(string token, CancellationToken ct)
    {
        if (await SurveyAsync(token, ct) is not { } s) return Results.NotFound();
        static string H(string? x) => WebUtility.HtmlEncode(x ?? "");
        var questions = string.Concat(s.Lines.OrderBy(l => l.LineNo).Select(q => $"<fieldset><legend>{H(q.Question)}</legend>" + (q.Kind switch
        {
            QuestionKind.Rating => string.Concat(Enumerable.Range(1, 5).Select(i => $"<label><input type=\"radio\" name=\"q{q.LineNo}\" value=\"{i}\"> {i}</label>")),
            QuestionKind.Choice => $"<select name=\"q{q.LineNo}\"><option></option>{string.Concat((q.Options ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(o => $"<option>{H(o)}</option>"))}</select>",
            _ => $"<textarea name=\"q{q.LineNo}\" rows=\"3\" maxlength=\"2000\"></textarea>"
        }) + "</fieldset>"));
        return Results.Content(Page(s.Name, $"<h1>{H(s.Name)}</h1><p>{H(s.Introduction)}</p><form method=\"post\">{questions}<button type=\"submit\">Kirim · Send</button></form>"), "text/html; charset=utf-8");
    }

    public async Task<IResult> SurveyAnswerAsync(string token, HttpRequest request, CancellationToken ct)
    {
        if (await SurveyAsync(token, ct) is not { } s) return Results.NotFound();
        var form = await request.ReadFormAsync(ct);
        var answers = new Dictionary<string, string>();
        foreach (var q in s.Lines)
        {
            var v = form[$"q{q.LineNo}"].ToString().Trim();
            if (v.Length == 0) continue;
            if (q.Kind == QuestionKind.Rating && v is not ("1" or "2" or "3" or "4" or "5")) return Results.BadRequest();
            if (q.Kind == QuestionKind.Choice && !(q.Options ?? "").Split(',', StringSplitOptions.TrimEntries).Contains(v)) return Results.BadRequest();
            answers[q.LineNo.ToString()] = v.Length > 2000 ? v[..2000] : v;
        }
        await using var scope = scopes.CreateSystem(s.TenantId, Guid.Empty);
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        db.Add(new SurveyResponse { TenantId = s.TenantId, Code = $"ANS-{SequentialId.Next():N}"[..20], Name = s.Name, SurveyId = s.Id, At = DateTime.UtcNow, Answers = JsonSerializer.Serialize(answers) });
        await db.SaveChangesAsync(ct);
        return Results.Content(Page(s.Name, "<h1>Terima kasih · Thank you</h1>"), "text/html; charset=utf-8");
    }

    public async Task<IResult> UnsubscribeAsync(string token, CancellationToken ct)
    {
        if (unsubscribe.Read(token) is not var (tenant, partner)) return Results.NotFound();
        await using var scope = scopes.CreateSystem(tenant, Guid.Empty);
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        if (await db.Set<Partner>().FirstOrDefaultAsync(p => p.Id == partner, ct) is { } p) { p.Newsletter = false; await db.SaveChangesAsync(ct); }
        return Results.Content(Page("Bagus ERP", "<h1>Anda tidak akan menerima email ini lagi · You will not receive these e-mails any more.</h1>"), "text/html; charset=utf-8");
    }
}

public sealed class SurveyQueries(ErpDbContext db, ErpContext ctx)
{
    /// <summary>Per question of each survey: answers, the average of ratings, and the most given option.</summary>
    public async Task<TableModel> ResultsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        // The days are the company's days; the times are stored in UTC.
        DateTime a = ErpClock.ToUtc(from.ToDateTime(default), ctx.TimeZone), b = ErpClock.ToUtc(to.AddDays(1).ToDateTime(default), ctx.TimeZone);
        var responses = await db.Set<SurveyResponse>().AsNoTracking().Where(r => r.At >= a && r.At < b).ToListAsync(ct);
        var ids = responses.Select(r => r.SurveyId).Distinct().ToArray();
        var surveys = await db.Set<Survey>().AsNoTracking().Where(s => ids.Contains(s.Id)).ToListAsync(ct);
        var rows = new List<object?[]>();
        foreach (var s in surveys.OrderBy(s => s.Name))
        {
            var given = responses.Where(r => r.SurveyId == s.Id).Select(r => JsonSerializer.Deserialize<Dictionary<string, string>>(r.Answers)!).ToList();
            foreach (var q in s.Lines.OrderBy(l => l.LineNo))
            {
                var vals = given.Select(g => g.GetValueOrDefault(q.LineNo.ToString())).OfType<string>().ToList();
                rows.Add([s.Name, q.Question, (decimal)vals.Count, q.Kind == QuestionKind.Rating && vals.Count > 0 ? Math.Round(vals.Average(v => decimal.Parse(v)), 2) : null, q.Kind == QuestionKind.Choice ? vals.GroupBy(v => v).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ({g.Count()})").FirstOrDefault() : null]);
            }
        }
        return new("", [new("Survey", "Survey"), new("Question", "Question"), new("Answers", "Answers", true), new("Average", "Average", true), new("Most chosen", "Most chosen")], rows);
    }
}
