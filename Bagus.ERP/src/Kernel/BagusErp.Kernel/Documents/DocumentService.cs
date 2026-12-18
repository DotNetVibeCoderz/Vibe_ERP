using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Email;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BagusErp.Kernel.Documents;

/// <summary>
/// The single state machine behind every document. Each call is one transaction: status, journals, stock, approvals,
/// audit and outbox events are committed together or not at all.
/// </summary>
public sealed class DocumentService(ErpDbContext db, ErpContext ctx, TypeRegistry types, RecordBinder binder, EntityService entities,
    NumberingService numbers, ParameterService parameters, IEnumerable<DocumentConversion> conversions, IServiceProvider sp)
{
    private IDocumentHandler? Handler(ErpTypeDescriptor type) => sp.GetKeyedService<IDocumentHandler>(type.ClrType);

    private ErpTypeDescriptor DocumentType(string key)
    {
        var type = types.Get(key);
        return type.IsDocument ? type : throw new ValidationException($"'{key}' is not a document type.");
    }

    public async Task<JsonObject> CreateAsync(string key, JsonObject input, CancellationToken ct = default)
    {
        var type = DocumentType(key);
        if (type.Meta.ReadOnly) throw new BusinessRuleException($"{type.Meta.Title} cannot be edited directly.");
        ctx.Require(type.Permission("create"));
        var doc = (Document)Activator.CreateInstance(type.ClrType)!;
        doc.Date = ctx.Today;
        await binder.ApplyAsync(type, doc, input, ct);
        await InsertAsync(doc, ct);
        return binder.ToJson(type, doc);
    }

    /// <summary>Creates a draft of a type owned by another module, as a step of a use case that has its own permission.</summary>
    public async Task<Document> CreateStepAsync(string key, JsonObject input, CancellationToken ct = default)
    {
        var type = DocumentType(key);
        var doc = (Document)Activator.CreateInstance(type.ClrType)!;
        doc.Date = ctx.Today;
        await binder.ApplyAsync(type, doc, input, ct);
        await InsertAsync(doc, ct);
        return doc;
    }

    /// <summary>Saves a new draft built in code. The caller is responsible for the permission check.</summary>
    public Task InsertAsync(Document doc, CancellationToken ct = default) => db.InTransactionAsync(async () =>
    {
        var type = types.Get(doc.GetType());
        doc.CompanyId = ctx.CompanyId;
        doc.BranchId ??= ctx.BranchId;
        doc.CreatedByUserId = ctx.UserId;
        Renumber(type, doc);
        if (Handler(type) is { } h) await h.BeforeSaveAsync(doc, ct);
        doc.DocNo = await numbers.NextAsync(type.Key, type.Meta.Prefix, doc.Date, ct);
        db.Add(doc);
        await db.SaveChangesAsync(ct);
    }, ct);

    public async Task<JsonObject> UpdateAsync(string key, Guid id, JsonObject input, int? version = null, CancellationToken ct = default)
    {
        var type = DocumentType(key);
        ctx.Require(type.Permission("update"));
        var doc = (Document)await entities.LoadAsync(type, id, ct);
        if (doc.Status != DocumentStatus.Draft) throw new BusinessRuleException($"{doc.DocNo} is {doc.Status} and can no longer be edited.");
        EntityService.CheckVersion(doc, version);
        await binder.ApplyAsync(type, doc, input, ct);
        Renumber(type, doc);
        if (Handler(type) is { } h) await h.BeforeSaveAsync(doc, ct);
        await db.SaveChangesAsync(ct);
        return binder.ToJson(type, doc);
    }

    private static void Renumber(ErpTypeDescriptor type, Document doc)
    {
        if (type.LinesProperty?.GetValue(doc) is not System.Collections.IEnumerable lines) return;
        var no = 0;
        foreach (DocumentLine l in lines) l.LineNo = ++no;
    }

    public async Task<JsonObject> TransitionAsync(string key, Guid id, DocumentAction action, string? reason = null, CancellationToken ct = default)
    {
        var type = DocumentType(key);
        ctx.Require(type.Permission(action == DocumentAction.Reject ? "approve" : action.ToString().ToLowerInvariant()));
        var doc = (Document)await entities.LoadAsync(type, id, ct);
        await ApplyAsync(doc, action, reason, ct);
        return binder.ToJson(type, doc);
    }

    /// <summary>Submits, and then posts when no approval is pending. Used by flows that complete in one step, such as POS.</summary>
    public async Task SubmitAndPostAsync(Document doc, CancellationToken ct = default)
    {
        await ApplyAsync(doc, DocumentAction.Submit, null, ct);
        if (doc.Status != DocumentStatus.Approved) throw new BusinessRuleException($"{doc.DocNo} needs approval before it can be posted.");
        await ApplyAsync(doc, DocumentAction.Post, null, ct);
    }

    public Task ApplyAsync(Document doc, DocumentAction action, string? reason = null, CancellationToken ct = default) => db.InTransactionAsync(async () =>
    {
        var type = types.Get(doc.GetType());
        var handler = Handler(type);
        switch (action)
        {
            case DocumentAction.Submit:
                Expect(doc, DocumentStatus.Draft);
                if (handler is not null) await handler.ValidateAsync(doc, ct);
                doc.Status = await RequestApprovalAsync(type, doc, ct) ? DocumentStatus.Submitted : DocumentStatus.Approved;
                break;
            case DocumentAction.Approve:
                Expect(doc, DocumentStatus.Submitted);
                if (await DecideAsync(doc, ApprovalState.Approved, reason, ct)) doc.Status = DocumentStatus.Approved;
                break;
            case DocumentAction.Reject:
                Expect(doc, DocumentStatus.Submitted);
                if (string.IsNullOrWhiteSpace(reason)) throw new ValidationException("Give a reason.");
                await DecideAsync(doc, ApprovalState.Rejected, reason, ct);
                doc.Status = DocumentStatus.Draft;
                break;
            case DocumentAction.Post:
                Expect(doc, DocumentStatus.Approved);
                if (handler is not null) await handler.PostAsync(doc, ct);
                doc.Status = DocumentStatus.Posted;
                doc.PostedAt = DateTime.UtcNow;
                doc.PostedBy = ctx.UserName;
                break;
            case DocumentAction.Cancel:
                if (doc.Status == DocumentStatus.Cancelled) throw new BusinessRuleException($"{doc.DocNo} is already cancelled.");
                if (string.IsNullOrWhiteSpace(reason)) throw new ValidationException("Give a reason.");
                if (doc.Status == DocumentStatus.Posted && handler is not null) await handler.CancelAsync(doc, ct);
                await VoidTasksAsync(doc.Id, ct);
                doc.Status = DocumentStatus.Cancelled;
                doc.CancelledAt = DateTime.UtcNow;
                doc.CancelReason = reason;
                break;
        }
        var verb = action == DocumentAction.Reject ? "rejected" : doc.Status.ToString().ToLowerInvariant();
        db.Publish($"{type.Key}.{verb}", new DocumentEvent(type.Key, doc.Id, doc.DocNo, doc.Date, doc.Status.ToString(), doc.ApprovalAmount, ctx.UserName));
        await db.SaveChangesAsync(ct);
    }, ct);

    private static void Expect(Document doc, DocumentStatus status)
    {
        if (doc.Status != status) throw new BusinessRuleException($"{doc.DocNo} is {doc.Status}; this action needs status {status}.");
    }

    /// <summary>Opens approval tasks. Returns false when no rule applies.</summary>
    private async Task<bool> RequestApprovalAsync(ErpTypeDescriptor type, Document doc, CancellationToken ct)
    {
        var amount = doc.ApprovalAmount;
        var rules = await db.Set<ApprovalRule>().AsNoTracking().Where(r => r.Active && r.DocumentType == type.Key && r.MinAmount <= amount).OrderBy(r => r.Level).ToListAsync(ct);
        foreach (var r in rules)
        {
            var role = await db.Set<Role>().AsNoTracking().FirstOrDefaultAsync(x => x.Name == r.RoleName, ct) ?? throw new BusinessRuleException($"Approval rule {r.Code} names an unknown role '{r.RoleName}'.");
            db.Add(new ApprovalTask
            {
                CompanyId = doc.CompanyId, TypeKey = type.Key, DocumentId = doc.Id, DocNo = doc.DocNo, Amount = amount, Level = r.Level,
                RoleId = role.Id, RoleName = role.Name, RequestedBy = ctx.UserName, At = DateTime.UtcNow
            });
            var roleId = role.Id;
            // Roles are filtered here: MySQL can evaluate JSON_TABLE over an outer column in a subquery before the row is read.
            var approvers = (await db.Set<User>().AsNoTracking().Where(u => u.Active && u.Id != ctx.UserId).Select(u => new { u.Id, u.RoleIds }).ToListAsync(ct))
                .Where(u => u.RoleIds.Contains(roleId)).Select(u => u.Id).ToList();
            foreach (var u in approvers)
                Notifications.Add(db, u, $"{doc.DocNo} · {amount:N0}", $"/d/{type.Key}/{doc.Id}");
        }
        return rules.Count > 0;
    }

    /// <summary>Decides the lowest open level. Returns true when every level is approved.</summary>
    private async Task<bool> DecideAsync(Document doc, ApprovalState decision, string? comment, CancellationToken ct)
    {
        var open = await db.Set<ApprovalTask>().Where(t => t.DocumentId == doc.Id && t.State == ApprovalState.Pending).OrderBy(t => t.Level).ToListAsync(ct);
        if (open.Count == 0) return true;
        var level = open[0].Level;
        var mine = open.FirstOrDefault(t => t.Level == level && (ctx.IsSystem || ctx.RoleIds.Contains(t.RoleId)))
            ?? throw new ForbiddenException($"Approval level {level} of {doc.DocNo} belongs to role {open[0].RoleName}.");
        if (decision == ApprovalState.Approved && !ctx.IsSystem)
        {
            if (doc.CreatedByUserId == ctx.UserId && !await parameters.GetBoolAsync("workflow.allow-self-approval", false, ct))
                throw new ForbiddenException("You cannot approve a document you created.");
            if (ctx.ApprovalLimit is { } limit && doc.ApprovalAmount > limit) throw new ForbiddenException($"The amount is above your approval limit of {limit:N0}.");
        }
        mine.State = decision;
        mine.DecidedBy = ctx.UserName;
        mine.DecidedAt = DateTime.UtcNow;
        mine.Comment = comment;
        if (decision == ApprovalState.Rejected)
        {
            foreach (var t in open.Where(t => t != mine)) t.State = ApprovalState.Void;
            Notifications.Add(db, doc.CreatedByUserId, $"{doc.DocNo}: {comment}", $"/d/{types.Get(doc.GetType()).Key}/{doc.Id}");
        }
        return open.All(t => t.State != ApprovalState.Pending);
    }

    private async Task VoidTasksAsync(Guid documentId, CancellationToken ct)
    {
        foreach (var t in await db.Set<ApprovalTask>().Where(t => t.DocumentId == documentId && t.State == ApprovalState.Pending).ToListAsync(ct)) t.State = ApprovalState.Void;
    }

    public IEnumerable<DocumentConversion> ConversionsFrom(string key) => conversions.Where(c => c.From == key && types.Find(c.To) is { } t && ctx.Can(t.Permission("create")));

    /// <summary>Creates the follow-up document as a draft and returns it.</summary>
    public async Task<JsonObject> ConvertAsync(string from, Guid id, string to, CancellationToken ct = default)
    {
        var source = DocumentType(from);
        var target = DocumentType(to);
        ctx.Require(source.Permission("read"));
        ctx.Require(target.Permission("create"));
        var conversion = conversions.FirstOrDefault(c => c.From == from && c.To == to) ?? throw new NotFoundException($"{from} cannot be turned into {to}.");
        var doc = (Document)await entities.LoadAsync(source, id, ct);
        if (doc.Status != DocumentStatus.Posted) throw new BusinessRuleException($"Post {doc.DocNo} first.");
        var result = await conversion.Convert(sp, doc, ct);
        result.Date = ctx.Today;
        result.SourceType = from;
        result.SourceId = id;
        await InsertAsync(result, ct);
        return binder.ToJson(target, result);
    }

    public async Task<List<ApprovalTask>> MyApprovalsAsync(CancellationToken ct = default)
    {
        var roles = ctx.RoleIds.ToArray();
        var company = ctx.CompanyId;
        var open = await db.Set<ApprovalTask>().AsNoTracking().Where(t => t.State == ApprovalState.Pending && t.CompanyId == company && roles.Contains(t.RoleId)).OrderBy(t => t.At).ToListAsync(ct);
        var ids = open.Select(t => t.DocumentId).ToArray();
        var lower = await db.Set<ApprovalTask>().AsNoTracking().Where(t => t.State == ApprovalState.Pending && ids.Contains(t.DocumentId)).Select(t => new { t.DocumentId, t.Level }).ToListAsync(ct);
        return open.Where(t => lower.All(l => l.DocumentId != t.DocumentId || l.Level >= t.Level)).ToList();
    }
}
