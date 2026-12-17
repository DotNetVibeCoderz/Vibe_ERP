using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Metadata;
using Microsoft.EntityFrameworkCore;
using ValidationException = BagusErp.Abstractions.ValidationException;

namespace BagusErp.Kernel.Platform;

/// <summary>How a list was left: filters, order, grouping and whether it shows as a calendar.</summary>
public sealed record ViewState(string? Search = null, string? Status = null, Dictionary<string, string>? Filters = null, string? Sort = null, bool Desc = false, string? Group = null, string? Calendar = null);

/// <summary>A named list view of one person, or of everybody when it has no owner.</summary>
public sealed class SavedView : TenantEntity
{
    [MaxLength(64)] public string TypeKey { get; set; } = "";
    [MaxLength(128)] public string Name { get; set; } = "";
    public Guid? UserId { get; set; }
    public string State { get; set; } = "{}";
    /// <summary>Opens when its owner goes to the list. Shared views are never opened by themselves.</summary>
    public bool IsDefault { get; set; }
}

public sealed record ViewInfo(Guid Id, string Name, bool Shared, bool IsDefault, ViewState State);

public sealed class ViewService(ErpDbContext db, ErpContext ctx, TypeRegistry types)
{
    public const string Share = "platform.views.share";

    private IQueryable<SavedView> Mine(string key) { var me = ctx.UserId; return db.Set<SavedView>().Where(v => v.TypeKey == key && (v.UserId == me || v.UserId == null)); }

    public async Task<List<ViewInfo>> ListAsync(string key, CancellationToken ct = default)
    {
        ctx.Require(types.Get(key).Permission("read"));
        return [.. (await Mine(key).AsNoTracking().OrderBy(v => v.UserId == null).ThenBy(v => v.Name).ToListAsync(ct)).Select(v => new ViewInfo(v.Id, v.Name, v.UserId is null, v.IsDefault, JsonSerializer.Deserialize<ViewState>(v.State, RecordBinder.Json)!))];
    }

    /// <summary>Saving under a name that exists replaces that view.</summary>
    public async Task<Guid> SaveAsync(string key, string name, ViewState state, bool shared, bool isDefault, CancellationToken ct = default)
    {
        ctx.Require(types.Get(key).Permission("read"));
        if (shared) ctx.Require(Share);
        name = name.Trim();
        if (name.Length is 0 or > 128) throw new ValidationException("Give the view a name.");
        var json = JsonSerializer.Serialize(state, RecordBinder.Json);
        if (json.Length > 8000) throw new ValidationException("The view has too many filters.");
        Guid? owner = shared ? null : ctx.UserId;
        return await db.InTransactionAsync(async () =>
        {
            var v = await db.Set<SavedView>().FirstOrDefaultAsync(x => x.TypeKey == key && x.Name == name && x.UserId == owner, ct);
            if (v is null) db.Add(v = new SavedView { TypeKey = key, Name = name, UserId = owner });
            (v.State, v.IsDefault) = (json, isDefault && !shared);
            if (v.IsDefault) foreach (var other in await db.Set<SavedView>().Where(x => x.TypeKey == key && x.UserId == owner && x.IsDefault && x.Id != v.Id).ToListAsync(ct)) other.IsDefault = false;
            await db.SaveChangesAsync(ct);
            return v.Id;
        }, ct);
    }

    public async Task DeleteAsync(string key, Guid id, CancellationToken ct = default)
    {
        var v = await Mine(key).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Record was not found.");
        if (v.UserId is null) ctx.Require(Share);
        db.Remove(v);
        await db.SaveChangesAsync(ct);
    }
}
