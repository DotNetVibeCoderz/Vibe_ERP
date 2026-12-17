using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BagusErp.Abstractions;
using BagusErp.Kernel.Metadata;

namespace BagusErp.Kernel.Extending;

public enum WorkflowStepKind { Function, Create, Update, Act, Convert, Find, Set, Comment, Attach, Notify, Email, Task, Http, Event, Workflow, If, Switch, Parallel, Join, ForEach, Wait, Stop }
public enum FormFieldType { Text, LongText, Number, Date, YesNo, Choice }

/// <summary>A question to a person: in the start form of a manual workflow or in a task.</summary>
public sealed record FormField(string Name, string Label, FormFieldType Type = FormFieldType.Text, bool Required = false, string[]? Options = null);

/// <summary>
/// One step. Values in <see cref="Input"/> and <see cref="Target"/> may contain {field} and are an expression when they start with "=".
/// The result is available to later steps as name_field.
/// </summary>
/// <param name="Target">Function key, record type, people, event name, connection or workflow code, depending on the kind.</param>
/// <param name="When">Expression; the step is skipped when it is false.</param>
/// <param name="Retry">How often a call to the outside is repeated, with growing pauses, before it counts as failed.</param>
/// <param name="Sample">Result to use while trying the workflow, for steps that are not really carried out then.</param>
public sealed record WorkflowNode(string Id, WorkflowStepKind Kind, string Target = "", string? Name = null, string? When = null, JsonObject? Input = null, int Retry = 0, JsonObject? Sample = null, double X = 0, double Y = 0, string? Note = null)
{
    [JsonIgnore] public string Label => Name is { Length: > 0 } ? Name : $"{Kind} {Target}".Trim();
}

/// <param name="Port">Way out of the step: next, yes, no, a case, a choice, each, done, expired or error.</param>
public sealed record WorkflowLink(string From, string To, string Port = WorkflowDesign.Next);

public sealed record WorkflowIssue(string? Node, string Message, [property: JsonIgnore] ErpException? Cause = null);

/// <summary>Steps and the links between them. A plain list of steps is read as one straight line, which is handy in files written by hand.</summary>
public sealed partial record WorkflowDesign(WorkflowNode[] Nodes, WorkflowLink[] Links, FormField[]? Form = null)
{
    public const string Start = "start", Next = "next", Error = "error", Expired = "expired", Other = "other";
    public const int MaxNodes = 150;
    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9]{0,30}$")] public static partial Regex SimpleName();

    public static WorkflowDesign Parse(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            if (node is not JsonArray list) return Clean(node.Deserialize<WorkflowDesign>(RecordBinder.Json)!);
            var nodes = list.Select((s, i) =>
            {
                var o = s!.DeepClone().AsObject();
                o["id"] ??= "s" + (i + 1);
                (o["x"], o["y"]) = (0, 120 * (i + 1));
                return o.Deserialize<WorkflowNode>(RecordBinder.Json)!;
            }).ToArray();
            return Clean(new(nodes, [.. nodes.Select((n, i) => new WorkflowLink(i == 0 ? Start : nodes[i - 1].Id, n.Id))]));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NullReferenceException) { throw new ValidationException("The steps are not valid JSON."); }
    }

    /// <summary>A draft is the whole workflow with its steps, or only the steps.</summary>
    public static WorkflowDesign ParseDraft(string json)
    {
        try { return Parse(JsonNode.Parse(json) is JsonObject o && o["steps"] is { } steps ? steps is JsonValue v ? v.ToString() : steps.ToJsonString() : json); }
        catch (JsonException) { throw new ValidationException("The steps are not valid JSON."); }
    }

    private static WorkflowDesign Clean(WorkflowDesign d) => new([.. (d.Nodes ?? []).Select(n => n with { Target = (n.Target ?? "").Trim() })], [.. (d.Links ?? []).Select(l => l with { Port = string.IsNullOrEmpty(l.Port) ? Next : l.Port }).Distinct()], d.Form);

    public string ToJson() => JsonSerializer.Serialize(this, RecordBinder.Json);
    public WorkflowNode? Find(string id) => Nodes.FirstOrDefault(n => n.Id == id);
    public IEnumerable<WorkflowLink> From(string id, string port) => Links.Where(l => l.From == id && l.Port == port);

    /// <summary>The ways out of a step, without the error way that steps with an action have as well.</summary>
    public static string[] Ports(WorkflowNode n) => n.Kind switch
    {
        WorkflowStepKind.If => ["yes", "no"],
        WorkflowStepKind.Switch => [.. Texts(n.Input?["cases"]), Other],
        WorkflowStepKind.ForEach => ["each", "done"],
        WorkflowStepKind.Task => [.. Choices(n), Expired],
        WorkflowStepKind.Wait when n.Input?["event"] is not null => [Next, Expired],
        WorkflowStepKind.Stop => [],
        _ => [Next]
    };

    public static bool CanFail(WorkflowStepKind k) => k < WorkflowStepKind.If;
    public static string[] Choices(WorkflowNode n) => Texts(n.Input?["choices"]) is { Length: > 0 } c ? c : ["Done"];

    /// <summary>A JSON array or a text separated by commas.</summary>
    public static string[] Texts(JsonNode? n) => n is JsonArray a ? [.. a.Select(x => x?.ToString().Trim() ?? "").Where(x => x.Length > 0)] : (n?.ToString() ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    public static FormField[] Fields(JsonNode? n)
    {
        try { return n?.Deserialize<FormField[]>(RecordBinder.Json) ?? []; }
        catch (JsonException) { throw new ValidationException("The form is not valid."); }
    }

    [GeneratedRegex(@"^\s*(\d{1,5})\s*(minutes?|hours?|days?|weeks?|menit|jam|hari|minggu)\s*$", RegexOptions.IgnoreCase)] private static partial Regex Period();

    /// <summary>"30 minutes", "4 hours", "3 days" or "2 weeks", also in Indonesian.</summary>
    public static TimeSpan Duration(string? text)
    {
        var m = Period().Match(text ?? "");
        if (!m.Success) throw new ValidationException($"'{text}' is not a period. Write for example 3 days or 4 hours.");
        var n = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        var span = m.Groups[2].Value.ToLowerInvariant() switch { ['m', 'i', 'n', 'g', ..] => TimeSpan.FromDays(7 * n), ['m', ..] => TimeSpan.FromMinutes(n), "jam" or ['h', 'o', ..] => TimeSpan.FromHours(n), ['w', ..] => TimeSpan.FromDays(7 * n), _ => TimeSpan.FromDays(n) };
        return span <= TimeSpan.FromDays(800) ? span : throw new ValidationException("A period can be at most 800 days.");
    }

    /// <summary>Nodes that can be reached from each node, itself only when there is a way back.</summary>
    public Dictionary<string, HashSet<string>> Reach()
    {
        var next = Links.ToLookup(l => l.From, l => l.To);
        var all = new Dictionary<string, HashSet<string>>();
        foreach (var id in Nodes.Select(n => n.Id).Prepend(Start))
        {
            var seen = new HashSet<string>();
            var todo = new Stack<string>(next[id]);
            while (todo.TryPop(out var x)) if (seen.Add(x)) foreach (var y in next[x]) todo.Push(y);
            all[id] = seen;
        }
        return all;
    }

    /// <summary>Checks the answers to a form and gives them their type.</summary>
    public static JsonObject Answers(FormField[] form, JsonObject? input)
    {
        var result = new JsonObject();
        foreach (var f in form)
        {
            var text = input?[f.Name]?.ToString().Trim() ?? "";
            if (text.Length == 0) { if (f.Required) throw new ValidationException($"Fill in {f.Label}."); result[f.Name] = null; continue; }
            if (text.Length > 4000) throw new ValidationException($"{f.Label} is too long.");
            result[f.Name] = f.Type switch
            {
                FormFieldType.Number => decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : throw new ValidationException($"'{text}' is not a number."),
                FormFieldType.Date => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? text : throw new ValidationException($"'{text}' is not a date."),
                FormFieldType.YesNo => bool.TryParse(text, out var b) ? b : throw new ValidationException($"{f.Label} must be true or false."),
                FormFieldType.Choice => f.Options?.Contains(text) == true ? text : throw new ValidationException($"'{text}' is not one of the choices of {f.Label}."),
                _ => text
            };
        }
        return result;
    }
}

/// <summary>Finds mistakes in a design, for the designer and before it is published. The rights of the current person count.</summary>
public sealed partial class WorkflowChecker(ErpContext ctx, TypeRegistry types, FunctionService functions, IEnumerable<DocumentConversion> conversions)
{
    [GeneratedRegex("^[a-z0-9][a-z0-9.-]{0,90}$")] private static partial Regex EventName();
    [GeneratedRegex("^[a-zA-Z0-9_-]{1,40}$")] private static partial Regex NodeId();

    public List<WorkflowIssue> Check(WorkflowDesign d)
    {
        var issues = new List<WorkflowIssue>();
        void Add(string? node, ErpException e) => issues.Add(new(node, e.Message, e));
        void Try(string? node, Action check) { try { check(); } catch (ErpException e) { Add(node, e); } }
        if (d.Nodes.Length is 0 or > WorkflowDesign.MaxNodes) Add(null, new ValidationException($"A workflow needs 1 to {WorkflowDesign.MaxNodes} steps."));
        if (d.Nodes.GroupBy(n => n.Id).FirstOrDefault(g => g.Count() > 1) is { } twice) { Add(twice.Key, new ValidationException("Two steps have the same id.")); return issues; }
        Try(null, () => CheckForm(d.Form ?? []));
        var reach = d.Reach();
        foreach (var n in d.Nodes)
        {
            if (!NodeId().IsMatch(n.Id) || n.Id == WorkflowDesign.Start) Add(n.Id, new ValidationException("The id of a step may have letters, digits, - and _."));
            Try(n.Id, () => CheckNode(n));
            if (!reach[WorkflowDesign.Start].Contains(n.Id)) Add(n.Id, new ValidationException("This step is not connected to the start."));
            if (n.Kind == WorkflowStepKind.ForEach && reach[n.Id].Contains(n.Id)) Add(n.Id, new ValidationException("Do not lead the branch back to the loop: it continues by itself when the branch ends."));
            if (n.Kind == WorkflowStepKind.If && !d.From(n.Id, "yes").Any() && !d.From(n.Id, "no").Any()) Add(n.Id, new ValidationException("Connect at least one of the ways out."));
        }
        foreach (var l in d.Links)
        {
            if (d.Find(l.To) is null || l.From != WorkflowDesign.Start && d.Find(l.From) is null) { Add(null, new ValidationException("A connection leads to a step that does not exist.")); continue; }
            if (l.From == WorkflowDesign.Start ? l.Port != WorkflowDesign.Next : d.Find(l.From)! is var n && !WorkflowDesign.Ports(n).Contains(l.Port) && !(l.Port == WorkflowDesign.Error && WorkflowDesign.CanFail(n.Kind)))
                Add(l.From, new ValidationException($"This step has no way out '{l.Port}'."));
        }
        return issues;
    }

    private static void CheckForm(FormField[] form)
    {
        if (form.Length > 30) throw new ValidationException("A form can have at most 30 fields.");
        foreach (var f in form)
        {
            if (f.Name is null || !WorkflowDesign.SimpleName().IsMatch(f.Name)) throw new ValidationException($"'{f.Name}' is not a valid field name. Use letters and digits.");
            if (string.IsNullOrWhiteSpace(f.Label)) throw new ValidationException("Every field of a form needs a label.");
            if (f.Type == FormFieldType.Choice && f.Options is not { Length: > 0 }) throw new ValidationException($"{f.Label} needs choices.");
        }
        if (form.GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) throw new ValidationException("Two fields of a form have the same name.");
    }

    private static string Text(WorkflowNode s, string key) => s.Input?[key]?.ToString() ?? "";
    private static bool Open(string text) => text.Contains('{') || text.StartsWith('=');
    private static void Need(WorkflowNode s, string key, string message) { if (string.IsNullOrWhiteSpace(Text(s, key))) throw new ValidationException(message); }

    private void CheckNode(WorkflowNode s)
    {
        if (s.Name is { Length: > 0 } && !WorkflowDesign.SimpleName().IsMatch(s.Name)) throw new ValidationException($"'{s.Name}' is not a valid step name. Use letters and digits.");
        if (!string.IsNullOrWhiteSpace(s.When)) Expressions.Check(s.When);
        if (s.Target.StartsWith('=')) Expressions.Check(s.Target[1..]);
        if (s.Retry is < 0 or > 10) throw new ValidationException("A call can be repeated at most 10 times.");
        CheckValues(s.Input);
        switch (s.Kind)
        {
            case WorkflowStepKind.Function: ctx.Require((functions.Find(s.Target) ?? throw new ValidationException($"Unknown function '{s.Target}'.")).Permission); break;
            case WorkflowStepKind.Create: if (!s.Target.StartsWith("custom.")) CheckFields(s.Target, s.Input, "create"); else ctx.Require(s.Target + ".create"); break;
            case WorkflowStepKind.Update: if (s.Target.Length > 0) CheckFields(s.Target, s.Input, "update"); break;
            case WorkflowStepKind.Act: WorkflowEngine.Action(Text(s, "action")); break;
            case WorkflowStepKind.Convert:
                ctx.Require((types.Find(s.Target) ?? throw new ValidationException($"Unknown type '{s.Target}'.")).Permission("create"));
                if (conversions.All(c => c.To != s.Target)) throw new ValidationException($"No document can be turned into {s.Target}.");
                break;
            case WorkflowStepKind.Find: CheckFilter(types, ctx, s.Target, Text(s, "filter")); break;
            case WorkflowStepKind.Set: if (s.Input is not { Count: > 0 } || s.Input.Any(v => !WorkflowDesign.SimpleName().IsMatch(v.Key))) throw new ValidationException("Give at least one value, with a name of letters and digits."); break;
            case WorkflowStepKind.Comment: Need(s, "text", "Enter the text of the comment."); break;
            case WorkflowStepKind.Attach: Need(s, "report", "Choose a report."); CheckReport(s); break;
            case WorkflowStepKind.Notify: if (s.Target.Length == 0 || s.Input?["title"] is null) throw new ValidationException("A notification needs people and a title."); break;
            case WorkflowStepKind.Email:
                if (s.Target.Length == 0) throw new ValidationException("Enter the recipients."); Need(s, "subject", "Enter the subject."); Need(s, "body", "Enter the text of the email."); CheckReport(s); break;
            case WorkflowStepKind.Task:
                if (s.Target.Length == 0) throw new ValidationException("Choose who does the task."); Need(s, "title", "Enter the title of the task.");
                if (Text(s, "mode") is not ("" or "one" or "all")) throw new ValidationException("The task needs an answer of one or of all.");
                if (WorkflowDesign.Choices(s) is var c && (c.Length > 8 || c.Distinct().Count() != c.Length || c.Any(x => x.Length > 60 || x is WorkflowDesign.Expired or WorkflowDesign.Error))) throw new ValidationException("A task has 1 to 8 different choices.");
                foreach (var k in new[] { "within", "remind" }) if (Text(s, k) is { Length: > 0 } p && !Open(p)) WorkflowDesign.Duration(p);
                CheckForm(WorkflowDesign.Fields(s.Input?["form"]));
                break;
            case WorkflowStepKind.Http:
                if (s.Target.Length == 0) throw new ValidationException("Choose a connection."); ctx.Require(Connection.Use);
                if (Text(s, "method") is not ("" or "GET" or "POST" or "PUT" or "PATCH" or "DELETE")) throw new ValidationException("The method must be GET, POST, PUT, PATCH or DELETE.");
                break;
            case WorkflowStepKind.Event: if (!EventName().IsMatch(s.Target)) throw new ValidationException($"'{s.Target}' is not a valid event name."); break;
            case WorkflowStepKind.Workflow: if (s.Target.Length == 0) throw new ValidationException("Choose a workflow."); ctx.Require("platform.workflows.run"); break;
            case WorkflowStepKind.If: Need(s, "condition", "Enter the condition."); Expressions.Check(Text(s, "condition")); break;
            case WorkflowStepKind.Switch:
                Need(s, "value", "Enter the value to compare.");
                if (WorkflowDesign.Texts(s.Input?["cases"]) is var cases && (cases.Length is 0 or > 12 || cases.Distinct(StringComparer.OrdinalIgnoreCase).Count() != cases.Length)) throw new ValidationException("Give 1 to 12 different cases.");
                break;
            case WorkflowStepKind.ForEach: if (s.Target.Length == 0) throw new ValidationException("Enter the list to go through, for example lines or found_items."); break;
            case WorkflowStepKind.Wait:
                var (span, until, e) = (Text(s, "for"), Text(s, "until"), Text(s, "event"));
                if (e.Length > 0 ? until.Length > 0 || !EventName().IsMatch(e) : (span.Length > 0) == (until.Length > 0)) throw new ValidationException("Wait for a period, until a date or for an event.");
                if (span.Length > 0 && !Open(span)) WorkflowDesign.Duration(span);
                if (e.StartsWith("internal.")) throw new ValidationException("Internal events cannot start a workflow.");
                break;
        }
    }

    private static void CheckReport(WorkflowNode s)
    {
        if (Text(s, "format") is { Length: > 0 } f && !Enum.TryParse<Reporting.ExportFormat>(f, true, out _)) throw new ValidationException($"Unknown format '{f}'.");
        if (Text(s, "period") is { Length: > 0 } p && !Enum.TryParse<Email.SchedulePeriod>(p, true, out _)) throw new ValidationException($"Unknown period '{p}'.");
    }

    public static Dictionary<string, string> Filter(string? text) => (text ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(p => p.Split('=', 2)).GroupBy(p => p[0].Trim()).ToDictionary(g => g.Key, g => g.Last() is { Length: 2 } p ? p[1].Trim() : throw new ValidationException("Write the record filter as field=value; field=value."));

    public static void CheckFilter(TypeRegistry types, ErpContext ctx, string source, string? filter)
    {
        var type = types.Find(source) ?? throw new ValidationException($"Unknown type '{source}'.");
        ctx.Require(type.Permission("read"));
        foreach (var name in Filter(filter).Keys) if (type.Fields.All(f => f.Name != name)) throw new ValidationException($"Unknown field '{name}'.");
    }

    private void CheckFields(string key, JsonObject? input, string action)
    {
        var type = types.Find(key) ?? throw new ValidationException($"Unknown type '{key}'.");
        ctx.Require(type.Permission(action));
        foreach (var (name, _) in input ?? [])
            if (name is not ("id" or "lines" or "custom") && type.Fields.All(f => f.Name != name)) throw new ValidationException($"Unknown field '{name}'.");
    }

    private static void CheckValues(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o: foreach (var (_, v) in o) CheckValues(v); break;
            case JsonArray a: foreach (var v in a) CheckValues(v); break;
            case JsonValue v when v.GetValueKind() == JsonValueKind.String && v.ToString() is ['=', .. var expression]: Expressions.Check(expression); break;
        }
    }
}
