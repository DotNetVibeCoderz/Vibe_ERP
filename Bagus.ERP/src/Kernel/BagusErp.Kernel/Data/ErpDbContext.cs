using System.Linq.Expressions;
using System.Text.Json;
using BagusErp.Abstractions;
using BagusErp.Kernel.Extending;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BagusErp.Kernel.Data;

/// <summary>One context for all modules, so posting can span modules in a single database transaction.</summary>
public sealed class ErpDbContext(DbContextOptions<ErpDbContext> options, ModuleCatalog modules, TypeRegistry types, ErpContext ctx, ErpCache cache) : DbContext(options)
{
    public const string TenantFilter = "tenant", CompanyFilter = "company", BranchFilter = "branch";

    private readonly HashSet<string> _stale = [];
    private int _savepoints;

    public ErpContext Context => ctx;
    /// <summary>Today in the company's time zone.</summary>
    public DateOnly Today => ctx.Today;
    internal string ModelKey => modules.ModelKey;
    private Guid CurrentTenant => ctx.TenantId;
    private Guid CurrentCompany => ctx.CompanyId;
    private Guid? CurrentBranch => ctx.BranchId;

    protected override void ConfigureConventions(ModelConfigurationBuilder c)
    {
        // SQL Server sorts uniqueidentifier by its last bytes, so UUIDv7 keys would lose their time order (FIFO layers, cursors, clustered index).
        if (options.Extensions.Any(e => e.Info.IsDatabaseProvider && e.GetType().Name == "SqlServerOptionsExtension"))
            c.Properties<Guid>().HaveConversion<BigEndianGuidConverter>().HaveColumnType("binary(16)");
        c.Properties<decimal>().HavePrecision(19, 4);
        c.Properties<Enum>().HaveConversion<string>().HaveMaxLength(32);
        c.Properties<DateTime>().HaveConversion<UtcConverter>();
    }

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Tenant>(b => { b.ToTable("tenants"); b.HasIndex(x => x.Code).IsUnique(); });
        m.Entity<BagusErp.Kernel.Security.Passkey>(b => { b.ToTable("passkeys"); b.HasIndex(x => x.CredentialId).IsUnique(); b.HasIndex(x => x.UserId); });
        m.Entity<BagusErp.Kernel.Plugins.PluginMigrationRecord>(b => { b.ToTable("plugin_migrations"); b.HasIndex(x => x.MigrationId).IsUnique(); });
        m.Entity<User>(b => { b.ToTable("users"); b.HasIndex(x => x.UserName).IsUnique(); b.HasIndex(x => x.ExternalId).IsUnique(); });
        m.Entity<Role>(b => { b.ToTable("roles"); b.HasIndex(x => new { x.TenantId, x.Name }).IsUnique(); });
        m.Entity<ApiClient>(b => { b.ToTable("api_clients"); b.HasIndex(x => x.ClientId).IsUnique(); });
        m.Entity<Parameter>(b => { b.ToTable("parameters"); b.HasIndex(x => new { x.TenantId, x.Key }); });
        m.Entity<NumberSequence>(b => { b.ToTable("number_sequences"); b.HasIndex(x => new { x.TenantId, x.CompanyId, x.Key, x.Period }).IsUnique(); });
        m.Entity<AuditEntry>(b => { b.ToTable("audit_entries"); b.HasIndex(x => new { x.TenantId, x.EntityId }); b.HasIndex(x => new { x.TenantId, x.Sequence }); });
        m.Entity<OutboxMessage>(b => { b.ToTable("outbox"); b.HasIndex(x => new { x.Status, x.AvailableAt }); });
        m.Entity<WorkflowRun>(b => { b.ToTable("workflow_runs"); b.HasIndex(x => new { x.TenantId, x.WorkflowId, x.TriggerId }).IsUnique(); b.HasIndex(x => new { x.TenantId, x.RecordId }); b.HasIndex(x => x.ParentId); });
        m.Entity<WorkflowWait>(b => { b.ToTable("workflow_waits"); b.HasIndex(x => x.DueAt); b.HasIndex(x => new { x.TenantId, x.EventType }); b.HasIndex(x => x.RunId); });
        m.Entity<WorkflowTask>(b => { b.ToTable("workflow_tasks"); b.HasIndex(x => new { x.TenantId, x.Status }); b.HasIndex(x => x.RunId); b.HasIndex(x => x.WaitId); });
        m.Entity<WorkflowAssignment>(b => { b.ToTable("workflow_assignments"); b.HasIndex(x => new { x.TaskId, x.UserId }).IsUnique(); b.HasIndex(x => new { x.TenantId, x.UserId, x.AnsweredAt }); });
        m.Entity<SavedView>(b => { b.ToTable("saved_views"); b.HasIndex(x => new { x.TenantId, x.TypeKey, x.UserId }); });
        m.Entity<Notification>(b => { b.ToTable("notifications"); b.HasIndex(x => new { x.TenantId, x.UserId, x.Read }); });
        m.Entity<Comment>(b => { b.ToTable("comments"); b.HasIndex(x => new { x.TenantId, x.RecordId }); });
        m.Entity<Attachment>(b => { b.ToTable("attachments"); b.HasIndex(x => new { x.TenantId, x.RecordId }); });
        m.Entity<ApprovalTask>(b => { b.ToTable("approval_tasks"); b.HasIndex(x => new { x.TenantId, x.State, x.RoleId }); b.HasIndex(x => x.DocumentId); });
        m.Entity<EntityDefinition>(b => { b.ToTable("entity_definitions"); b.HasIndex(x => new { x.TenantId, x.Key }).IsUnique(); });
        m.Entity<DynamicRecord>(b => { b.ToTable("dynamic_records"); b.HasIndex(x => new { x.TenantId, x.EntityKey }); });
        m.Entity<CustomField>(b => { b.ToTable("custom_fields"); b.HasIndex(x => new { x.TenantId, x.TypeKey }); });
        m.Entity<ReportDefinition>().ToTable("report_definitions");
        m.Entity<DashboardDefinition>().ToTable("dashboard_definitions");
        m.Entity<IdempotencyRecord>(b => { b.ToTable("idempotency_records"); b.HasIndex(x => new { x.TenantId, x.Key }).IsUnique(); });
        m.Entity<Translation>(b => { b.ToTable("translations"); b.HasIndex(x => new { x.TenantId, x.Culture, x.Key }).IsUnique(); });

        foreach (var t in types.All) ConfigureErpType(m, t);
        foreach (var module in modules.Modules) module.ConfigureModel(m);

        foreach (var e in m.Model.GetEntityTypes().Where(e => !e.IsOwned()).ToList())
        {
            var b = m.Entity(e.ClrType);
            b.Property(nameof(Entity.Id)).ValueGeneratedNever();
            if (typeof(AuditableEntity).IsAssignableFrom(e.ClrType)) b.Property(nameof(AuditableEntity.Version)).IsConcurrencyToken();
            ApplyFilters(m, e.ClrType);
        }
    }

    private static void ConfigureErpType(ModelBuilder m, ErpTypeDescriptor t)
    {
        var table = t.Key.Replace('-', '_');
        var b = m.Entity(t.ClrType);
        b.ToTable(table);
        if (t.IsDocument)
        {
            b.HasIndex(nameof(ITenantOwned.TenantId), nameof(ICompanyOwned.CompanyId), nameof(Document.DocNo)).IsUnique();
            b.HasIndex(nameof(ITenantOwned.TenantId), nameof(ICompanyOwned.CompanyId), nameof(Document.Status), nameof(Document.Date));
            b.HasIndex(nameof(Document.SourceId));
            b.Ignore(nameof(Document.ApprovalAmount));
        }
        else if (typeof(MasterEntity).IsAssignableFrom(t.ClrType))
        {
            string[] key = typeof(ICompanyOwned).IsAssignableFrom(t.ClrType)
                ? [nameof(ITenantOwned.TenantId), nameof(ICompanyOwned.CompanyId), nameof(MasterEntity.Code)]
                : [nameof(ITenantOwned.TenantId), nameof(MasterEntity.Code)];
            b.HasIndex(key).IsUnique();
        }
        if (t.LineType is { } line)
        {
            // EF would overwrite the property with the id of the owner, without a word.
            if (line.GetProperty("DocumentId") is not null) throw new InvalidOperationException($"{line.Name}.DocumentId: this name is taken by the link from a line to its document. Choose another one.");
            b.OwnsMany(line, "Lines", o =>
            {
                o.ToTable(table + "_lines");
                o.WithOwner().HasForeignKey("DocumentId");
                o.HasKey(nameof(DocumentLine.Id));
                o.Property(nameof(DocumentLine.Id)).ValueGeneratedNever();
            });
        }
    }

    private void ApplyFilters(ModelBuilder m, Type type)
    {
        // Referencing the context instance lets EF re-evaluate the value for every query.
        var self = Expression.Constant(this);
        var e = Expression.Parameter(type, "e");
        var b = m.Entity(type);
        if (typeof(ITenantOwned).IsAssignableFrom(type))
            b.HasQueryFilter(TenantFilter, Expression.Lambda(Expression.Equal(
                Expression.Property(e, nameof(ITenantOwned.TenantId)), Expression.Property(self, nameof(CurrentTenant))), e));
        if (typeof(ICompanyOwned).IsAssignableFrom(type))
            b.HasQueryFilter(CompanyFilter, Expression.Lambda(Expression.Equal(
                Expression.Property(e, nameof(ICompanyOwned.CompanyId)), Expression.Property(self, nameof(CurrentCompany))), e));
        if (typeof(Document).IsAssignableFrom(type))
        {
            var current = Expression.Property(self, nameof(CurrentBranch));
            var branch = Expression.Property(e, nameof(Document.BranchId));
            var none = Expression.Constant(null, typeof(Guid?));
            b.HasQueryFilter(BranchFilter, Expression.Lambda(Expression.OrElse(Expression.Equal(current, none),
                Expression.OrElse(Expression.Equal(branch, none), Expression.Equal(branch, current))), e));
        }
    }

    /// <summary>Adds an event to the outbox. It is committed or rolled back with the current change.</summary>
    public void Publish(string type, object payload, int? depth = null) => Add(new OutboxMessage
    {
        TenantId = ctx.TenantId, CompanyId = ctx.CompanyId, Type = type, Payload = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web),
        OccurredAt = DateTime.UtcNow, AvailableAt = DateTime.UtcNow, Depth = depth ?? ctx.EventDepth
    });

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        ChangeTracker.DetectChanges();
        var now = DateTime.UtcNow;
        var entries = ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList();

        // A changed line must bump its document's version, otherwise two posters could both pass the quantity check.
        var touched = entries.Where(e => e.Metadata.IsOwned())
            .Select(e => e.Property("DocumentId").CurrentValue ?? e.Property("DocumentId").OriginalValue).OfType<Guid>().ToHashSet();
        if (touched.Count > 0)
        {
            foreach (var owner in ChangeTracker.Entries<AuditableEntity>().Where(e => e.State == EntityState.Unchanged && touched.Contains(e.Entity.Id)).ToList())
            {
                owner.Property(x => x.UpdatedAt).CurrentValue = now;
                entries.Add(owner);
            }
        }

        foreach (var e in entries)
        {
            if (e.Entity is ITenantOwned t)
            {
                if (e.State == EntityState.Added && t.TenantId == Guid.Empty) t.TenantId = ctx.TenantId;
                if (t.TenantId != ctx.TenantId && !ctx.IsSystem) throw new ForbiddenException("Record belongs to another tenant.");
            }
            if (e.State == EntityState.Added && e.Entity is ICompanyOwned c && c.CompanyId == Guid.Empty) c.CompanyId = ctx.CompanyId;
            if (e.State == EntityState.Deleted && e.Entity is AuditEntry or Document && e.State == EntityState.Deleted)
                throw new BusinessRuleException("Documents and audit entries cannot be deleted.");
            if (e.Entity is not AuditableEntity a) continue;
            if (e.State == EntityState.Added) { a.CreatedAt = now; a.CreatedBy = ctx.UserName; a.Version = 1; }
            else if (e.State == EntityState.Modified) { a.UpdatedAt = now; a.UpdatedBy = ctx.UserName; a.Version++; }
            Add(Audit(e, a, touched.Contains(a.Id), now));
        }
        if (cache.Enabled) foreach (var e in entries) _stale.Add(ErpCache.Tag(ctx.TenantId, e.Metadata.ClrType));
        var count = await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
        if (Database.CurrentTransaction is null) await InvalidateAsync();
        return count;
    }

    /// <summary>Runs after commit: dropping entries earlier would let another request cache the old values again.</summary>
    private async Task InvalidateAsync()
    {
        if (_stale.Count == 0) return;
        await cache.InvalidateAsync([.. _stale]);
        _stale.Clear();
    }

    private static readonly HashSet<string> NotAudited =
        [nameof(User.PasswordHash), nameof(User.SecurityStamp), nameof(User.MfaSecret), nameof(User.MfaLastStep), nameof(User.MfaRecovery), nameof(ApiClient.SecretHash), nameof(WebhookSubscription.Secret),
         nameof(AuditableEntity.Version), nameof(AuditableEntity.UpdatedAt), nameof(AuditableEntity.UpdatedBy), nameof(AuditableEntity.CreatedAt), nameof(AuditableEntity.CreatedBy), nameof(ITenantOwned.TenantId)];

    private AuditEntry Audit(EntityEntry e, AuditableEntity a, bool linesChanged, DateTime now)
    {
        var changes = new Dictionary<string, object?>();
        foreach (var p in e.Properties)
        {
            var name = p.Metadata.Name;
            if (NotAudited.Contains(name)) continue;
            if (e.State == EntityState.Added) { if (p.CurrentValue is not null) changes[name] = p.CurrentValue; }
            else if (e.State == EntityState.Modified && !Equals(p.OriginalValue, p.CurrentValue)) changes[name] = new[] { p.OriginalValue, p.CurrentValue };
        }
        if (linesChanged && types.All.FirstOrDefault(t => t.ClrType == e.Metadata.ClrType)?.LinesProperty?.GetValue(a) is { } lines) changes["Lines"] = lines;
        return new AuditEntry
        {
            TenantId = a.TenantId, EntityType = e.Metadata.ClrType.Name, EntityId = a.Id, UserName = ctx.UserName, Channel = ctx.Channel, At = now,
            Action = e.State switch { EntityState.Added => "create", EntityState.Deleted => "delete", _ => "update" },
            Changes = JsonSerializer.Serialize(changes, AuditJson)
        };
    }

    private static readonly JsonSerializerOptions AuditJson = new() { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    /// <summary>
    /// Runs the work in a transaction. Inside another transaction it uses a savepoint, so a failed step leaves nothing behind even when
    /// the caller catches the error and goes on. After a failure nothing is tracked any more: load again what you still need.
    /// </summary>
    public async Task<T> InTransactionAsync<T>(Func<Task<T>> work, CancellationToken ct = default)
    {
        if (Database.CurrentTransaction is { } outer)
        {
            var savepoint = $"sp{++_savepoints}";
            await outer.CreateSavepointAsync(savepoint, ct);
            try { return await work(); }
            catch
            {
                ChangeTracker.Clear();
                await outer.RollbackToSavepointAsync(savepoint, CancellationToken.None);
                throw;
            }
        }
        await using var tx = await Database.BeginTransactionAsync(ct);
        try
        {
            var result = await work();
            await tx.CommitAsync(ct);
            await InvalidateAsync();
            return result;
        }
        catch
        {
            ChangeTracker.Clear();
            _stale.Clear();
            throw;
        }
    }

    public Task InTransactionAsync(Func<Task> work, CancellationToken ct = default) =>
        InTransactionAsync(async () => { await work(); return true; }, ct);

    private sealed class BigEndianGuidConverter() : ValueConverter<Guid, byte[]>(v => v.ToByteArray(true), v => new Guid(v, true));

    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Utc ? v : DateTime.SpecifyKind(v, DateTimeKind.Utc), v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}

/// <summary>Modules in this installation, in dependency order.</summary>
public sealed class ModuleCatalog(IReadOnlyList<IErpModule> modules, IReadOnlySet<string>? plugins = null)
{
    /// <summary>Identifies this set of modules. Plugins change the model, so it must be part of EF's model cache key.</summary>
    internal string ModelKey { get; } = string.Join(',', modules.Select(m => m.GetType().TypeHandle.Value));

    public IReadOnlyList<IErpModule> Modules { get; } = modules;
    public bool IsPlugin(IErpModule m) => plugins?.Contains(m.Manifest.Id) == true;
}

/// <summary>EF caches one model per context type. Hosts with different modules in one process need a model each.</summary>
internal sealed class ErpModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime) => (context.GetType(), (context as ErpDbContext)?.ModelKey, designTime);
}
