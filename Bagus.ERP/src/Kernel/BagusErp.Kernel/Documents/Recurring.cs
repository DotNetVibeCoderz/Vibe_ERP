using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Email;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValidationException = BagusErp.Abstractions.ValidationException;

namespace BagusErp.Kernel.Documents;

public enum RepeatUnit { Days, Weeks, Months, Years }

/// <summary>Makes a copy of a document on a schedule: a monthly invoice of a subscription, rent, an accrual journal.</summary>
[ErpType("recurring-documents", "Recurring documents", Icon = "EventRepeat")]
public sealed class RecurringDocument : MasterEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    [Field("Document type", Order = 1, List = true, Required = true), MaxLength(64)] public string TypeKey { get; set; } = "";
    [Field("Copy of", Order = 2, Required = true, Hidden = true)] public Guid TemplateId { get; set; }
    [Field("Every", Order = 3, List = true)] public int Every { get; set; } = 1;
    [Field("Unit", Order = 4, List = true)] public RepeatUnit Unit { get; set; } = RepeatUnit.Months;
    [Field("Next date", Order = 5, List = true, Required = true)] public DateOnly NextDate { get; set; }
    /// <summary>The last copy is made on or before this day.</summary>
    [Field("Until", Order = 6, List = true)] public DateOnly? Until { get; set; }
    /// <summary>Posts each copy at once. Without it the copies wait as drafts.</summary>
    [Field("Post at once", Order = 7)] public bool Post { get; set; }
    [Field("Last made", Order = 8, List = true, ReadOnly = true), MaxLength(64)] public string? LastDocumentNo { get; set; }
    [Field("Problem", Order = 9, ReadOnly = true, Multiline = true)] public string? Problem { get; set; }
    public Guid OwnerId { get; set; }

    public DateOnly After(DateOnly d) => Unit switch { RepeatUnit.Days => d.AddDays(Every), RepeatUnit.Weeks => d.AddDays(7 * Every), RepeatUnit.Years => d.AddYears(Every), _ => d.AddMonths(Every) };
}

public sealed class RecurringRule(TypeRegistry types, ErpContext ctx) : IRecordRule
{
    public Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var r = (RecurringDocument)record;
        if (types.Find(r.TypeKey) is not { IsDocument: true } type) throw new ValidationException($"Unknown document type '{r.TypeKey}'.");
        ctx.Require(type.Permission("create"));
        if (r.Every is < 1 or > 366) throw new ValidationException("Repeat every 1 to 366 units.");
        if (r.OwnerId == Guid.Empty) r.OwnerId = ctx.UserId;
        if (r.Active) r.Problem = null; // switching it on again is the answer to a problem
        return Task.CompletedTask;
    }
}

/// <summary>Makes the copies that are due. A copy is made by the person who set up the schedule, with their rights of today.</summary>
public sealed class RecurringJob(ErpScopeFactory scopes, AuthService auth) : IScheduledJob
{
    private static readonly HashSet<string> Skip = ["docNo", "date", "status", "dueDate"];

    public async Task<int> RunAsync(DateTime now, CancellationToken ct)
    {
        List<RecurringDocument> due;
        await using (var scope = scopes.CreateSystem())
        {
            var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
            // A day ahead in UTC covers every time zone; the date of the company decides below.
            var horizon = DateOnly.FromDateTime(now).AddDays(1);
            due = await db.Set<RecurringDocument>().IgnoreQueryFilters().AsNoTracking().Where(r => r.Active && r.NextDate <= horizon).OrderBy(r => r.Id).Take(200).ToListAsync(ct);
        }
        var made = 0;
        foreach (var r in due) made += await MakeAsync(r, now, ct);
        return made;
    }

    private async Task<int> MakeAsync(RecurringDocument r, DateTime now, CancellationToken ct)
    {
        string? problem = null;
        string? number = null;
        var who = await auth.ContextOfAsync(r.OwnerId, r.CompanyId, ct);
        if (who is null) problem = "The person who set this up can no longer sign in.";
        else
        {
            await using var scope = scopes.Create(who);
            var sp = scope.ServiceProvider;
            var db = sp.GetRequiredService<ErpDbContext>();
            if (r.NextDate > db.Today) return 0;
            try
            {
                number = await db.InTransactionAsync(async () =>
                {
                    // Claim: with two workers only one moves the date.
                    var next = r.After(r.NextDate);
                    if (await db.Set<RecurringDocument>().Where(x => x.Id == r.Id && x.NextDate == r.NextDate && x.Active).ExecuteUpdateAsync(u => u.SetProperty(x => x.NextDate, next).SetProperty(x => x.Active, r.Until == null || next <= r.Until), ct) == 0) return null;
                    var types = sp.GetRequiredService<TypeRegistry>();
                    var type = types.Get(r.TypeKey);
                    var template = await sp.GetRequiredService<EntityService>().GetAsync(r.TypeKey, r.TemplateId, ct);
                    var input = Copy(type.Fields, template);
                    input["date"] = r.NextDate.ToString("yyyy-MM-dd");
                    if (type.LinesProperty is not null && template["lines"] is JsonArray lines) input["lines"] = new JsonArray([.. lines.Select(l => (JsonNode)Copy(type.LineFields, l!.AsObject()))]);
                    var documents = sp.GetRequiredService<DocumentService>();
                    var made = await documents.CreateAsync(r.TypeKey, input, ct);
                    var id = (Guid)made["id"]!;
                    if (r.Post)
                    {
                        var doc = (Document)await sp.GetRequiredService<EntityService>().LoadAsync(type, id, ct);
                        await documents.ApplyAsync(doc, DocumentAction.Submit, null, ct);
                        if (doc.Status == DocumentStatus.Approved) await documents.ApplyAsync(doc, DocumentAction.Post, null, ct);
                    }
                    await db.Set<RecurringDocument>().Where(x => x.Id == r.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.LastDocumentNo, (string)made["docNo"]!), ct);
                    return (string)made["docNo"]!;
                }, ct);
            }
            catch (Exception e) when (e is ErpException or DbUpdateException)
            {
                problem = e.Message;
            }
        }
        if (problem is null) return number is null ? 0 : 1;
        // A copy that cannot be made is not skipped quietly: the schedule stops and its owner hears why.
        await using (var scope = scopes.CreateSystem(r.TenantId, r.CompanyId))
        {
            var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
            var row = await db.Set<RecurringDocument>().FirstAsync(x => x.Id == r.Id, ct);
            (row.Active, row.Problem) = (false, problem.Length > 2000 ? problem[..2000] : problem);
            Notifications.Add(db, r.OwnerId, $"{r.Code}: {row.Problem}", $"/m/recurring-documents/{r.Id}");
            await db.SaveChangesAsync(ct);
        }
        return 0;
    }

    private static JsonObject Copy(FieldDescriptor[] fields, JsonObject from)
    {
        var o = new JsonObject();
        foreach (var f in fields.Where(f => !f.Meta.ReadOnly && !Skip.Contains(f.Name) && f.Name != "sourceLineId" && from.ContainsKey(f.Name))) o[f.Name] = from[f.Name]?.DeepClone();
        if (from["custom"] is JsonObject custom) o["custom"] = custom.DeepClone();
        return o;
    }
}
