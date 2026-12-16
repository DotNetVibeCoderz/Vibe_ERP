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

    public bool Can(string permission) => IsSystem || Permissions.Any(p => Matches(p, permission));

    public void Require(string permission)
    {
        if (!Can(permission)) throw new ForbiddenException($"Permission '{permission}' is required.");
    }

    public void CopyFrom(ErpContext o)
    {
        TenantId = o.TenantId; CompanyId = o.CompanyId; BranchId = o.BranchId; UserId = o.UserId; UserName = o.UserName;
        DisplayName = o.DisplayName; Permissions = o.Permissions; RoleIds = o.RoleIds; ApprovalLimit = o.ApprovalLimit;
        IsSystem = o.IsSystem; Channel = o.Channel;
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
