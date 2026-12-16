namespace BagusErp.Ai;

public sealed record Forecast(string Method, decimal[] Values, decimal BacktestError);

/// <summary>Small statistical models that run in process. Each one has to beat a naive baseline in a backtest to be used.</summary>
public static class Insights
{
    /// <summary>Chooses the method with the lowest error over the last quarter of the history.</summary>
    public static Forecast ForecastSeries(IReadOnlyList<decimal> history, int horizon)
    {
        if (history.Count == 0) return new("none", new decimal[horizon], 0);
        (string Name, Func<IReadOnlyList<decimal>, int, decimal[]> Run)[] methods =
        [
            ("average of 3", (h, n) => [.. Enumerable.Repeat(h.TakeLast(3).Average(), n)]),
            ("trend", Holt),
            ("seasonal", (h, n) => h.Count < 12 ? [.. Enumerable.Repeat(h[^1], n)] : [.. Enumerable.Range(0, n).Select(i => h[h.Count - 12 + i % 12])])
        ];
        var test = Math.Max(1, history.Count / 4);
        if (history.Count - test < 3) { var a = methods[0]; return new(a.Name, Clean(a.Run(history, horizon)), 0); }
        var train = history.Take(history.Count - test).ToArray();
        var best = methods.Select(m => (m, Error: m.Run(train, test).Zip(history.Skip(train.Length), (p, x) => Math.Abs(p - x)).Average())).MinBy(x => x.Error);
        return new(best.m.Name, Clean(best.m.Run(history, horizon)), best.Error);
    }

    private static decimal[] Clean(decimal[] v) => [.. v.Select(x => Math.Round(Math.Max(0, x), 2))];

    private static decimal[] Holt(IReadOnlyList<decimal> h, int n)
    {
        const decimal alpha = 0.5m, beta = 0.3m;
        decimal level = h[0], trend = h.Count > 1 ? h[1] - h[0] : 0;
        for (var i = 1; i < h.Count; i++)
        {
            var previous = level;
            level = alpha * h[i] + (1 - alpha) * (level + trend);
            trend = beta * (level - previous) + (1 - beta) * trend;
        }
        return [.. Enumerable.Range(1, n).Select(i => level + i * trend)];
    }

    /// <summary>Indexes whose value is far from the median, using the robust z-score (median absolute deviation).</summary>
    public static IEnumerable<(int Index, double Score)> Outliers(IReadOnlyList<decimal> values, double threshold = 3.5)
    {
        if (values.Count < 8) yield break;
        var median = Median(values.Select(v => (double)v));
        var mad = Median(values.Select(v => Math.Abs((double)v - median)));
        if (mad == 0) yield break;
        for (var i = 0; i < values.Count; i++)
        {
            var score = 0.6745 * ((double)values[i] - median) / mad;
            if (Math.Abs(score) > threshold) yield return (i, score);
        }
    }

    private static double Median(IEnumerable<double> values)
    {
        var s = values.Order().ToArray();
        return s.Length % 2 == 1 ? s[s.Length / 2] : (s[s.Length / 2 - 1] + s[s.Length / 2]) / 2;
    }

    /// <summary>Reorder point = expected use during lead time + safety stock at a 95% service level.</summary>
    public static decimal ReorderPoint(IReadOnlyList<decimal> monthlyUse, int leadTimeDays)
    {
        if (monthlyUse.Count == 0) return 0;
        var mean = (double)monthlyUse.Average();
        var deviation = Math.Sqrt(monthlyUse.Average(v => Math.Pow((double)v - mean, 2)));
        var months = leadTimeDays / 30.0;
        return (decimal)Math.Ceiling(mean * months + 1.645 * deviation * Math.Sqrt(months));
    }
}
