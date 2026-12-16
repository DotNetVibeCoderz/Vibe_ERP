using System.Globalization;

namespace BagusAppGen.Ai;

/// <summary>Arithmetic with + - * / % ^, parentheses and a few functions. Decimal where possible, so money adds up.</summary>
public sealed class Calculator
{
    private readonly string _s;
    private int _i, _depth;
    private Calculator(string s) => _s = s;

    public static decimal Evaluate(string expression)
    {
        if (expression.Length > 2000) throw new FormatException("The expression is too long.");
        var c = new Calculator(expression);
        var v = c.Sum();
        c.Space();
        return c._i == c._s.Length ? v : throw new FormatException($"Unexpected '{c._s[c._i]}' at position {c._i + 1}.");
    }

    private void Space() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }
    private bool Take(char c) { Space(); if (_i >= _s.Length || _s[_i] != c) return false; _i++; return true; }

    private decimal Sum() { var v = Product(); while (true) { if (Take('+')) v += Product(); else if (Take('-')) v -= Product(); else return v; } }
    private decimal Product() { var v = Unary(); while (true) { if (Take('*')) v *= Unary(); else if (Take('/')) v /= Unary(); else if (Take('%')) v %= Unary(); else return v; } }
    private decimal Unary() => Take('-') ? -Unary() : Take('+') ? Unary() : Power();
    private decimal Power()
    {
        var v = Atom();
        if (!Take('^')) return v;
        var e = Unary();
        if (e != decimal.Truncate(e) || Math.Abs(e) > 1000) return (decimal)Math.Pow((double)v, (double)e);
        var r = 1m;
        for (var n = 0; n < Math.Abs(e); n++) r *= v;
        return e < 0 ? 1 / r : r;
    }

    private decimal Atom()
    {
        if (++_depth > 200) throw new FormatException("The expression is nested too deeply.");
        try
        {
            if (Take('(')) { var v = Sum(); return Take(')') ? v : throw new FormatException("A ')' is missing."); }
            Space();
            var start = _i;
            if (_i < _s.Length && char.IsAsciiLetter(_s[_i]))
            {
                while (_i < _s.Length && char.IsAsciiLetterOrDigit(_s[_i])) _i++;
                return Call(_s[start.._i].ToLowerInvariant());
            }
            while (_i < _s.Length && (char.IsAsciiDigit(_s[_i]) || _s[_i] == '.')) _i++;
            return decimal.TryParse(_s[start.._i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : throw new FormatException($"A number is missing at position {start + 1}.");
        }
        finally { _depth--; }
    }

    private decimal Call(string name)
    {
        if (name == "pi") return (decimal)Math.PI;
        if (!Take('(')) throw new FormatException($"Unknown name '{name}'.");
        var a = new List<decimal> { Sum() };
        while (Take(',')) a.Add(Sum());
        if (!Take(')')) throw new FormatException("A ')' is missing.");
        return (name, a.Count) switch
        {
            ("sqrt", 1) => (decimal)Math.Sqrt((double)a[0]), ("abs", 1) => Math.Abs(a[0]), ("floor", 1) => Math.Floor(a[0]), ("ceil", 1) => Math.Ceiling(a[0]),
            ("round", 1) => Math.Round(a[0], MidpointRounding.AwayFromZero), ("round", 2) => Math.Round(a[0], (int)a[1], MidpointRounding.AwayFromZero),
            ("ln", 1) => (decimal)Math.Log((double)a[0]), ("log", 1) => (decimal)Math.Log10((double)a[0]), ("min", _) => a.Min(), ("max", _) => a.Max(), ("sum", _) => a.Sum(), ("avg", _) => a.Average(),
            _ => throw new FormatException($"Unknown function '{name}' with {a.Count} values.")
        };
    }
}
