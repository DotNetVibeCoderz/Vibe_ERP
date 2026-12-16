using System.Globalization;
using BagusErp.Abstractions;

namespace BagusErp.Kernel.Metadata;

/// <summary>
/// Small sandboxed expression language for rules and formulas. It can only read the variables it is given and call the
/// functions listed here: no reflection, files or network.
/// Example: <c>qty * price &gt; 1000000 and contains(city, "Jakarta")</c>
/// </summary>
public static class Expressions
{
    private const int MaxLength = 2000, MaxDepth = 64;

    public static object? Evaluate(string expression, IReadOnlyDictionary<string, object?> variables)
    {
        if (expression.Length > MaxLength) throw new ValidationException("Expression is too long.");
        var p = new Parser(expression, variables);
        var v = p.Or(0);
        p.ExpectEnd();
        return v;
    }

    /// <summary>Checks the syntax and the function names without values. <paramref name="known"/> limits the names that may be used.</summary>
    public static void Check(string expression, Func<string, bool>? known = null)
    {
        if (expression.Length > MaxLength) throw new ValidationException("Expression is too long.");
        var p = new Parser(expression, Empty, known ?? (_ => true));
        p.Or(0);
        p.ExpectEnd();
    }

    private static readonly Dictionary<string, object?> Empty = [];

    public static bool EvaluateBool(string expression, IReadOnlyDictionary<string, object?> variables) => Truthy(Evaluate(expression, variables));

    public static decimal ToNumber(object? v) => v switch
    {
        null => 0m,
        decimal d => d,
        bool b => b ? 1 : 0,
        string s => decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : throw new ValidationException($"'{s}' is not a number."),
        IConvertible c => Convert.ToDecimal(c, CultureInfo.InvariantCulture),
        _ => throw new ValidationException("Value is not a number.")
    };

    private static bool Truthy(object? v) => v switch { null => false, bool b => b, string s => s.Length > 0, _ => ToNumber(v) != 0 };

    private static bool Same(object? a, object? b) =>
        a is null || b is null ? a is null && b is null
        : a is string || b is string ? string.Equals(Text(a), Text(b), StringComparison.OrdinalIgnoreCase)
        : ToNumber(a) == ToNumber(b);

    private static string Text(object? v) => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";

    private sealed class Parser(string text, IReadOnlyDictionary<string, object?> vars, Func<string, bool>? check = null)
    {
        private static readonly string[] Comparisons = ["==", "!=", ">=", "<=", ">", "<", "="];
        private int _i;

        public object? Or(int depth)
        {
            if (depth > MaxDepth) throw new ValidationException("Expression is nested too deeply.");
            var v = And(depth);
            while (Word("or")) { var r = And(depth); v = Truthy(v) || Truthy(r); }
            return v;
        }

        private object? And(int depth)
        {
            var v = Not(depth);
            while (Word("and")) { var r = Not(depth); v = Truthy(v) && Truthy(r); }
            return v;
        }

        private object? Not(int depth)
        {
            var found = false; var negate = false;
            while (Word("not")) { negate = !negate; found = true; }
            var v = Compare(depth);
            return found ? Truthy(v) != negate : v;
        }

        private object? Compare(int depth)
        {
            var a = Sum(depth);
            foreach (var op in Comparisons)
            {
                if (!Symbol(op)) continue;
                var b = Sum(depth);
                if (check is not null) return null;
                if (op is "==" or "=") return Same(a, b);
                if (op == "!=") return !Same(a, b);
                var c = a is string x && b is string y ? string.CompareOrdinal(x, y) : ToNumber(a).CompareTo(ToNumber(b));
                return op switch { ">=" => c >= 0, "<=" => c <= 0, ">" => c > 0, _ => c < 0 };
            }
            return a;
        }

        private object? Sum(int depth)
        {
            var v = Product(depth);
            while (true)
            {
                if (Symbol("+")) { var r = Product(depth); v = check is not null ? null : v is string || r is string ? Text(v) + Text(r) : ToNumber(v) + ToNumber(r); }
                else if (Symbol("-")) { var r = Product(depth); v = check is not null ? null : ToNumber(v) - ToNumber(r); }
                else return v;
            }
        }

        private object? Product(int depth)
        {
            var v = Unary(depth);
            while (true)
            {
                if (Symbol("*")) { var r = Unary(depth); v = check is not null ? null : ToNumber(v) * ToNumber(r); }
                else if (Symbol("/")) { var r = Divisor(depth); v = check is not null ? null : ToNumber(v) / r; }
                else if (Symbol("%")) { var r = Divisor(depth); v = check is not null ? null : ToNumber(v) % r; }
                else return v;
            }
        }

        private decimal Divisor(int depth)
        {
            var u = Unary(depth);
            if (check is not null) return 1;
            var d = ToNumber(u);
            return d == 0 ? throw new ValidationException("Division by zero.") : d;
        }

        private object? Unary(int depth)
        {
            var negate = false;
            while (Symbol("-")) negate = !negate;
            var v = Atom(depth);
            return negate && check is null ? -ToNumber(v) : v;
        }

        private object? Atom(int depth)
        {
            Space();
            if (_i >= text.Length) throw new ValidationException("Expression ended unexpectedly.");
            var c = text[_i];
            if (c == '(') { _i++; var v = Or(depth + 1); Expect(")"); return v; }
            if (c is '"' or '\'')
            {
                var end = text.IndexOf(c, _i + 1);
                if (end < 0) throw new ValidationException("Text is not closed.");
                var t = text[(_i + 1)..end]; _i = end + 1; return t;
            }
            var start = _i;
            if (char.IsAsciiDigit(c))
            {
                while (_i < text.Length && (char.IsAsciiDigit(text[_i]) || text[_i] == '.')) _i++;
                return ToNumber(text[start.._i]);
            }
            while (_i < text.Length && (char.IsLetterOrDigit(text[_i]) || text[_i] == '_')) _i++;
            if (_i == start) throw new ValidationException($"Unexpected '{c}' at position {_i + 1}.");
            var name = text[start.._i];
            if (Symbol("(")) return Call(name, depth);
            return name.ToLowerInvariant() switch
            {
                "true" => true,
                "false" => false,
                "null" => null,
                _ when check is not null => check(name) ? null : throw new ValidationException($"Unknown name '{name}'."),
                _ => vars.TryGetValue(name, out var v) ? v : throw new ValidationException($"Unknown name '{name}'.")
            };
        }

        private object? Call(string name, int depth)
        {
            var args = new List<object?>();
            if (!Symbol(")"))
            {
                do args.Add(Or(depth + 1)); while (Symbol(","));
                Expect(")");
            }
            object? A(int i) => i < args.Count ? args[i] : throw new ValidationException($"{name}() needs more arguments.");
            return name.ToLowerInvariant() switch
            {
                "if" => Truthy(A(0)) ? A(1) : A(2),
                "min" => args.Min(ToNumber),
                "max" => args.Max(ToNumber),
                "abs" => Math.Abs(ToNumber(A(0))),
                "round" => Money.Round(ToNumber(A(0)), args.Count > 1 ? (int)ToNumber(A(1)) : 0),
                "len" => (decimal)Text(A(0)).Length,
                "lower" => Text(A(0)).ToLowerInvariant(),
                "upper" => Text(A(0)).ToUpperInvariant(),
                "contains" => Text(A(0)).Contains(Text(A(1)), StringComparison.OrdinalIgnoreCase),
                "empty" => A(0) is null or "",
                "today" => vars.GetValueOrDefault("today") ?? DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                "adddays" => Date(A(0)) is { } start ? start.AddDays((int)ToNumber(A(1))).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null,
                "days" => Date(A(1)) is { } last && Date(A(0)) is { } first ? (decimal)(last.DayNumber - first.DayNumber) : null,
                _ => throw new ValidationException($"Unknown function '{name}'.")
            };
        }

        private DateOnly? Date(object? v) => Text(v) is not { Length: > 0 } t || check is not null ? null
            : DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? DateOnly.FromDateTime(d) : throw new ValidationException($"'{t}' is not a date.");

        private void Space() { while (_i < text.Length && char.IsWhiteSpace(text[_i])) _i++; }

        private bool Symbol(string s)
        {
            Space();
            if (string.CompareOrdinal(text, _i, s, 0, s.Length) != 0) return false;
            _i += s.Length;
            return true;
        }

        private bool Word(string w)
        {
            Space();
            if (string.Compare(text, _i, w, 0, w.Length, StringComparison.OrdinalIgnoreCase) != 0) return false;
            var end = _i + w.Length;
            if (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_')) return false;
            _i = end;
            return true;
        }

        private void Expect(string s) { if (!Symbol(s)) throw new ValidationException($"Expected '{s}' at position {_i + 1}."); }
        public void ExpectEnd() { Space(); if (_i < text.Length) throw new ValidationException($"Unexpected '{text[_i]}' at position {_i + 1}."); }
    }
}
