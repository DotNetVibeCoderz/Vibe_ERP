using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Kernel.Platform;

public sealed class Tenant : Entity
{
    [MaxLength(64)] public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Active { get; set; } = true;
}

[ErpType("companies", "Companies", Icon = "Business")]
public sealed class Company : MasterEntity
{
    [Field("Base currency", Order = 1, List = true, Required = true), MaxLength(3)] public string Currency { get; set; } = "IDR";
    [Field("Tax ID (NPWP)", Order = 2, List = true), MaxLength(32)] public string? TaxId { get; set; }
    [Field("Address", Order = 3, Multiline = true)] public string? Address { get; set; }
    [Field("City", Order = 4)] public string? City { get; set; }
    [Field("Phone", Order = 5)] public string? Phone { get; set; }
    [Field("Email", Order = 6)] public string? Email { get; set; }
    /// <summary>IANA name. Decides which day it is and how times are shown.</summary>
    [Field("Time zone (e.g. Asia/Makassar)", Order = 7, Required = true), MaxLength(64)] public string TimeZone { get; set; } = ErpClock.DefaultTimeZone;
}

public sealed class CompanyRule : IRecordRule
{
    public Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var zone = ((Company)record).TimeZone;
        return ErpClock.IsValid(zone) ? Task.CompletedTask : throw new BagusErp.Abstractions.ValidationException($"'{zone}' is not a known time zone. Use a name such as Asia/Jakarta, Asia/Makassar or Asia/Jayapura.");
    }
}

[ErpType("branches", "Branches", Icon = "Store")]
public sealed class Branch : MasterEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    [Field("City", Order = 1, List = true)] public string? City { get; set; }
    [Field("Address", Order = 2, Multiline = true)] public string? Address { get; set; }
}

[ErpType("partners", "Business partners", Icon = "Handshake")]
public sealed class Partner : MasterEntity
{
    [Field("Customer", Order = 1, List = true)] public bool IsCustomer { get; set; } = true;
    [Field("Vendor", Order = 2, List = true)] public bool IsVendor { get; set; }
    [Field("Tax ID (NPWP)", Order = 3), MaxLength(32)] public string? TaxId { get; set; }
    [Field("Address", Order = 4, Multiline = true)] public string? Address { get; set; }
    [Field("City", Order = 5, List = true)] public string? City { get; set; }
    [Field("Phone", Order = 6)] public string? Phone { get; set; }
    [Field("Email", Order = 7, List = true)] public string? Email { get; set; }
    [Field("Payment terms (days)", Order = 8)] public int PaymentTermDays { get; set; } = 30;
    /// <summary>Instalments; when set, it replaces the number of days.</summary>
    [Field("Payment term", Order = 8, Ref = "payment-terms")] public Guid? PaymentTermId { get; set; }
    /// <summary>E-mails this customer about late invoices, when reminders are switched on.</summary>
    [Field("Send payment reminders", Order = 9)] public bool SendReminders { get; set; } = true;
    [Field("Sales territory", Order = 14, Ref = "territories")] public Guid? TerritoryId { get; set; }
    /// <summary>Agreed to receive e-mail campaigns. Each campaign mail can take it back.</summary>
    [Field("Accepts newsletters", Order = 15)] public bool Newsletter { get; set; }
    /// <summary>Zero means no limit.</summary>
    [Field("Credit limit", Order = 9)] public decimal CreditLimit { get; set; }
    /// <summary>Set when this partner is another company of the group. Consolidation uses it to find what must be eliminated.</summary>
    [Field("Company in the group", Order = 10, Ref = "companies")] public Guid? GroupCompanyId { get; set; }
    [Field("Bank", Order = 11), MaxLength(64)] public string? BankName { get; set; }
    [Field("Bank account number", Order = 12), MaxLength(64)] public string? BankAccountNo { get; set; }
    [Field("Account holder", Order = 13), MaxLength(128)] public string? BankAccountName { get; set; }
}

[ErpType("currencies", "Currencies", Icon = "AttachMoney")]
public sealed class Currency : MasterEntity
{
    [Field("Symbol", Order = 1, List = true), MaxLength(8)] public string Symbol { get; set; } = "";
    /// <summary>Latest rate to the base currency, offered as default on new documents.</summary>
    [Field("Rate to base", Order = 2, List = true), Precision(19, 8)] public decimal Rate { get; set; } = 1;
}

public sealed class User : AuditableEntity
{
    [MaxLength(128)] public string UserName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    [MaxLength(256)] public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public bool Active { get; set; } = true;
    public Guid DefaultCompanyId { get; set; }
    /// <summary>When set, the user only sees documents of this branch.</summary>
    public Guid? BranchId { get; set; }
    /// <summary>A customer or supplier who signs in to the portal and sees only what belongs to this partner.</summary>
    public Guid? PartnerId { get; set; }
    public int FailedLogins { get; set; }
    public DateTime? LockedUntil { get; set; }
    /// <summary>Changes whenever sessions must be revoked.</summary>
    [MaxLength(64)] public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    [MaxLength(8)] public string Culture { get; set; } = "id";
    public List<Guid> RoleIds { get; set; } = [];
    /// <summary>Encrypted authenticator secret; null when the second factor is off.</summary>
    public string? MfaSecret { get; set; }
    /// <summary>Time step of the last accepted code, so a code cannot be used twice.</summary>
    public long MfaLastStep { get; set; }
    /// <summary>Hashes of unused recovery codes.</summary>
    public List<string> MfaRecovery { get; set; } = [];
    /// <summary>"issuer|subject" at the identity provider, set on the first single sign-on.</summary>
    [MaxLength(400)] public string? ExternalId { get; set; }
    public bool EmailNotifications { get; set; } = true;
    /// <summary>Companies the user may switch to. Empty means all.</summary>
    public List<Guid> CompanyIds { get; set; } = [];
    /// <summary>Gets the tasks of workflows that ask for "manager".</summary>
    public Guid? ManagerId { get; set; }
}

public sealed class Role : AuditableEntity
{
    [MaxLength(128)] public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> Permissions { get; set; } = [];
    public decimal? ApprovalLimit { get; set; }
}

/// <summary>Machine client that exchanges its secret for a bearer token.</summary>
public sealed class ApiClient : AuditableEntity
{
    [MaxLength(64)] public string ClientId { get; set; } = "";
    public string Name { get; set; } = "";
    public string SecretHash { get; set; } = "";
    public Guid RoleId { get; set; }
    public Guid CompanyId { get; set; }
    public bool Active { get; set; } = true;
}

/// <summary>Setting with scope and effective date. The narrowest scope and latest date win.</summary>
public sealed class Parameter : AuditableEntity
{
    [MaxLength(128)] public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public Guid? CompanyId { get; set; }
    public Guid? UserId { get; set; }
    public DateOnly EffectiveFrom { get; set; } = new(2000, 1, 1);
}

public sealed class NumberSequence : TenantEntity
{
    public Guid CompanyId { get; set; }
    [MaxLength(64)] public string Key { get; set; } = "";
    [MaxLength(16)] public string Period { get; set; } = "";
    public long LastNumber { get; set; }
}

/// <summary>Append-only change log. A background job seals entries into a hash chain.</summary>
public sealed class AuditEntry : TenantEntity
{
    [MaxLength(128)] public string EntityType { get; set; } = "";
    public Guid EntityId { get; set; }
    [MaxLength(16)] public string Action { get; set; } = "";
    public string Changes { get; set; } = "{}";
    [MaxLength(128)] public string UserName { get; set; } = "";
    [MaxLength(32)] public string Channel { get; set; } = "";
    public DateTime At { get; set; }
    public long? Sequence { get; set; }
    [MaxLength(64)] public string? Hash { get; set; }
}

public enum OutboxStatus { Pending, Done, DeadLetter }

public sealed class OutboxMessage : TenantEntity
{
    public Guid CompanyId { get; set; }
    [MaxLength(128)] public string Type { get; set; } = "";
    public string Payload { get; set; } = "{}";
    public DateTime OccurredAt { get; set; }
    public OutboxStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTime AvailableAt { get; set; }
    /// <summary>Number of workflows that led to this event.</summary>
    public int Depth { get; set; }
    public string? Error { get; set; }
}

[ErpType("webhooks", "Webhooks", Icon = "Webhook")]
public sealed class WebhookSubscription : MasterEntity
{
    [Field("URL", Order = 1, List = true, Required = true)] public string Url { get; set; } = "";
    /// <summary>Event name; a trailing * matches any suffix.</summary>
    [Field("Event (e.g. sales-invoices.posted or *)", Order = 2, List = true, Required = true), MaxLength(128)] public string EventPattern { get; set; } = "*";
    [Field("Secret", Order = 3, Required = true, Permission = "platform.webhooks.update")] public string Secret { get; set; } = "";
}

public sealed class Notification : TenantEntity
{
    public Guid UserId { get; set; }
    public string Title { get; set; } = "";
    public string? Href { get; set; }
    public DateTime At { get; set; }
    public bool Read { get; set; }
    public DateTime? EmailedAt { get; set; }
}

/// <summary>Discussion entry on any record.</summary>
public sealed class Comment : TenantEntity
{
    [MaxLength(64)] public string TypeKey { get; set; } = "";
    public Guid RecordId { get; set; }
    public string Text { get; set; } = "";
    public string Author { get; set; } = "";
    public DateTime At { get; set; }
}

public sealed class Attachment : TenantEntity
{
    [MaxLength(64)] public string TypeKey { get; set; } = "";
    public Guid RecordId { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public string StorageKey { get; set; } = "";
    public string UploadedBy { get; set; } = "";
    public DateTime At { get; set; }
}

/// <summary>Documents at or above the amount need approval by the role, level by level.</summary>
[ErpType("approval-rules", "Approval rules", Icon = "Rule")]
public sealed class ApprovalRule : MasterEntity
{
    [Field("Document type", Order = 1, List = true, Required = true), MaxLength(64)] public string DocumentType { get; set; } = "";
    [Field("Minimum amount", Order = 2, List = true)] public decimal MinAmount { get; set; }
    [Field("Level", Order = 3, List = true)] public int Level { get; set; } = 1;
    [Field("Role", Order = 4, List = true, Required = true), MaxLength(128)] public string RoleName { get; set; } = "";
}

public enum ApprovalState { Pending, Approved, Rejected, Void }

public sealed class ApprovalTask : TenantEntity
{
    public Guid CompanyId { get; set; }
    [MaxLength(64)] public string TypeKey { get; set; } = "";
    public Guid DocumentId { get; set; }
    public string DocNo { get; set; } = "";
    public decimal Amount { get; set; }
    public int Level { get; set; }
    public Guid RoleId { get; set; }
    public string RoleName { get; set; } = "";
    public ApprovalState State { get; set; }
    public string RequestedBy { get; set; } = "";
    public string? DecidedBy { get; set; }
    public string? Comment { get; set; }
    public DateTime At { get; set; }
    public DateTime? DecidedAt { get; set; }
}

/// <summary>User-defined entity. Its records live in <see cref="DynamicRecord"/>.</summary>
public sealed class EntityDefinition : AuditableEntity
{
    [MaxLength(64)] public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>JSON array of <see cref="Metadata.DynamicField"/>.</summary>
    public string Fields { get; set; } = "[]";
    /// <summary>Boolean expression that must be true to save.</summary>
    public string? Validation { get; set; }
    public string? ValidationMessage { get; set; }
}

public sealed class DynamicRecord : AuditableEntity
{
    [MaxLength(64)] public string EntityKey { get; set; } = "";
    public string Data { get; set; } = "{}";
}

/// <summary>Extra field on a built-in type.</summary>
public sealed class CustomField : AuditableEntity
{
    [MaxLength(64)] public string TypeKey { get; set; } = "";
    /// <summary>JSON of one <see cref="Metadata.DynamicField"/>.</summary>
    public string Definition { get; set; } = "{}";
}

public sealed class ReportDefinition : AuditableEntity
{
    public string Name { get; set; } = "";
    /// <summary>JSON of <see cref="Reporting.ReportSpec"/>.</summary>
    public string Spec { get; set; } = "{}";
}

public sealed class DashboardDefinition : AuditableEntity
{
    public string Name { get; set; } = "";
    /// <summary>JSON array of <see cref="Reporting.WidgetSpec"/>.</summary>
    public string Widgets { get; set; } = "[]";
}

public sealed class IdempotencyRecord : TenantEntity
{
    [MaxLength(200)] public string Key { get; set; } = "";
    [MaxLength(64)] public string RequestHash { get; set; } = "";
    /// <summary>Zero while the first request is still running.</summary>
    public int StatusCode { get; set; }
    public string? Response { get; set; }
    public DateTime At { get; set; }
}

/// <summary>Tenant override of a translated text.</summary>
public sealed class Translation : TenantEntity
{
    [MaxLength(8)] public string Culture { get; set; } = "";
    [MaxLength(400)] public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}
