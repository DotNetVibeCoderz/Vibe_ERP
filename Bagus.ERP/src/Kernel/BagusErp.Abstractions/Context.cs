using System.Runtime.CompilerServices;
using System.Text;

namespace BagusErp.Abstractions;

/// <summary>Who is acting, for which tenant and company. One instance per DI scope.</summary>
public sealed class ErpContext
{
    public Guid TenantId { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid UserId { get; set; }
    public string UserName { get; set; } = "anonymous";
    public string DisplayName { get; set; } = "";
    public IReadOnlyCollection<string> Permissions { get; set; } = [];
    public IReadOnlyCollection<Guid> RoleIds { get; set; } = [];
    /// <summary>Highest amount this user may approve; null means unlimited.</summary>
    public decimal? ApprovalLimit { get; set; } = 0;
    public bool IsSystem { get; set; }
    public string Channel { get; set; } = "system";
    /// <summary>The installation requires a second factor and this user has not set one up: no permissions until then.</summary>
    public bool MustEnrollMfa { get; set; }
    /// <summary>How many workflows led to this operation. Stops workflows that trigger each other for ever.</summary>
    public int EventDepth { get; set; }
    /// <summary>IANA time zone of the company.</summary>
    public string TimeZone { get; set; } = ErpClock.DefaultTimeZone;
    /// <summary>The date where the company is. At 06:00 in Jakarta it is still yesterday in UTC.</summary>
    public DateOnly Today => DateOnly.FromDateTime(ErpClock.ToLocal(DateTime.UtcNow, TimeZone));

    public bool Can(string permission) => IsSystem || Permissions.Any(p => Matches(p, permission));

    public void Require(string permission)
    {
        if (!Can(permission)) throw new ForbiddenException($"Permission '{permission}' is required.");
    }

    public void CopyFrom(ErpContext o)
    {
        TenantId = o.TenantId; CompanyId = o.CompanyId; BranchId = o.BranchId; UserId = o.UserId; UserName = o.UserName;
        DisplayName = o.DisplayName; Permissions = o.Permissions; RoleIds = o.RoleIds; ApprovalLimit = o.ApprovalLimit;
        IsSystem = o.IsSystem; Channel = o.Channel; TimeZone = o.TimeZone; MustEnrollMfa = o.MustEnrollMfa; EventDepth = o.EventDepth;
    }

    /// <summary>Segment-wise wildcard match. A trailing "*" matches everything that remains.</summary>
    public static bool Matches(string pattern, string permission)
    {
        var p = pattern.Split('.');
        var t = permission.Split('.');
        for (var i = 0; i < p.Length; i++)
        {
            if (p[i] == "*" && i == p.Length - 1) return t.Length > i;
            if (i >= t.Length || (p[i] != "*" && !p[i].Equals(t[i], StringComparison.OrdinalIgnoreCase))) return false;
        }
        return p.Length == t.Length;
    }
}

/// <summary>Timestamps are stored in UTC. Dates and displayed times follow the company's time zone.</summary>
public static class ErpClock
{
    public const string DefaultTimeZone = "Asia/Jakarta";
    /// <summary>Initial value of date fields; services replace it with the company's own date.</summary>
    public static DateOnly DefaultToday => DateOnly.FromDateTime(ToLocal(DateTime.UtcNow, DefaultTimeZone));

    public static bool IsValid(string? zone) => zone is not null && TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _);
    public static DateTime ToLocal(DateTime utc, string zone) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById(zone));
    public static DateTime ToUtc(DateTime local, string zone)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById(zone);
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(tz.IsInvalidTime(local) ? local.AddHours(1) : local, tz);
    }

    /// <summary>"16 Dec 2026 08:15 WIB". Zones without a common short name show their offset.</summary>
    public static string Show(DateTime utc, string zone)
    {
        var local = ToLocal(utc, zone);
        var name = zone switch { "Asia/Jakarta" or "Asia/Pontianak" => "WIB", "Asia/Makassar" => "WITA", "Asia/Jayapura" => "WIT", _ => null };
        if (name is null) { var o = TimeZoneInfo.FindSystemTimeZoneById(zone).GetUtcOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)); name = $"UTC{(o < TimeSpan.Zero ? "-" : "+")}{o:hh\\:mm}"; }
        return $"{local:dd MMM yyyy HH:mm} {name}";
    }
}

/// <summary>
/// Message that keeps its template and arguments apart, so "$"Item {code} is inactive"" can be translated as "Item {0} is inactive".
/// </summary>
[InterpolatedStringHandler]
public readonly struct ErpMessage
{
    private readonly StringBuilder? _format;
    private readonly List<object?>? _args;
    private readonly string? _text;

    public ErpMessage(int literalLength, int formattedCount)
    {
        _format = new StringBuilder(literalLength + formattedCount * 3);
        _args = new List<object?>(formattedCount);
        _text = null;
    }

    private ErpMessage(string text) { _text = text; _format = null; _args = null; }

    public void AppendLiteral(string s) => _format!.Append(s.Replace("{", "{{").Replace("}", "}}"));
    public void AppendFormatted<T>(T value) { _format!.Append('{').Append(_args!.Count).Append('}'); _args.Add(value); }
    public void AppendFormatted<T>(T value, string format) { _format!.Append('{').Append(_args!.Count).Append(':').Append(format).Append('}'); _args.Add(value); }

    public string Format => _text ?? _format!.ToString();
    public object?[] Args => _args?.ToArray() ?? [];
    public override string ToString() => _text ?? string.Format(_format!.ToString(), Args);
    public static implicit operator ErpMessage(string text) => new(text);
}

public abstract class ErpException(string code, ErpMessage message) : Exception(message.ToString())
{
    public string Code { get; } = code;
    /// <summary>Translation key.</summary>
    public string Format { get; } = message.Format;
    public object?[] Args { get; } = message.Args;
}
public sealed class ValidationException(ErpMessage message) : ErpException("validation", message);
public sealed class BusinessRuleException(ErpMessage message) : ErpException("business_rule", message);
public sealed class NotFoundException(ErpMessage message) : ErpException("not_found", message);
public sealed class ForbiddenException(ErpMessage message) : ErpException("forbidden", message);
public sealed class ConflictException(ErpMessage message) : ErpException("conflict", message);
