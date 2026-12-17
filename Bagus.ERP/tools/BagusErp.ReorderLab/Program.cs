// Reorder lab: does a learned ordering policy (tabular Q-learning) cost less than the reorder point with safety stock that Bagus ERP
// uses? Both face the same demand: four patterns, a fixed lead time, lost sales. The simple method only sees a year of history; the
// learner trains in the simulator itself, which is an advantage it would not have in practice. The learner is adopted only if it costs
// at least 5% less in every pattern on days it never trained on.
// Of the settings tried (discount 0.98 to 0.995, 3,000 to 20,000 runs, fixed or falling learning rate) these did best.
// Run: dotnet run --project tools/BagusErp.ReorderLab -c Release
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
// An item that costs Rp10,000, is held at 25% a year, earns Rp3,000 per unit sold, and costs Rp150,000 to order; it takes 5 days to arrive.
var p = new Costs(Holding: 10_000m * 0.25m / 365, Stockout: 3_000, Order: 150_000, LeadDays: 5);
var patterns = new (string Name, Func<int, Random, int> Demand)[]
{
    ("Steady", (_, r) => Sim.Poisson(r, 20)),
    ("Weekly season", (d, r) => Sim.Poisson(r, 20 * (1 + 0.6 * Math.Sin(2 * Math.PI * d / 7)))),
    ("Lumpy", (_, r) => r.NextDouble() < 0.7 ? 0 : Sim.Poisson(r, 65)),
    ("Growing", (d, r) => Sim.Poisson(r, 20 + 20.0 * (d % 730) / 730)),
};
Console.WriteLine("| Demand | Reorder point (cost/day) | Learned (cost/day) | Difference | Fill rate simple / learned |");
Console.WriteLine("| --- | ---: | ---: | ---: | --- |");
var wins = 0;
foreach (var (name, demand) in patterns)
{
    // A year of history for the simple method, as a buyer would have it.
    var history = Enumerable.Range(0, 365).Select(d => demand(d, new Random(1_000 + d))).ToArray();
    var simple = Policies.ReorderPoint(history, p, z: 1.65);
    var learner = new QLearner(Policies.Eoq(history.Average(), p), step: Math.Max(1, (int)Math.Round(history.Average() * p.LeadDays / 8)), seed: 7);
    learner.Train(demand, p, episodes: 3_000);
    var (a, fa) = Sim.Evaluate(simple, demand, p);
    var (b, fb) = Sim.Evaluate(learner.Act, demand, p);
    var diff = (b - a) / a;
    if (diff <= -0.05) wins++;
    Console.WriteLine($"| {name} | {a:N1} | {b:N1} | {diff:+0.0%;-0.0%} | {fa:P1} / {fb:P1} |");
}
Console.WriteLine();
Console.WriteLine(wins == patterns.Length
    ? "Decision: the learned policy wins in every pattern; it may be offered."
    : $"Decision: the learned policy wins in {wins} of {patterns.Length} patterns; the reorder point with safety stock stays.");

record Costs(decimal Holding, decimal Stockout, decimal Order, int LeadDays);

delegate int Policy(int day, int position, int onHand);

static class Sim
{
    public static int Poisson(Random r, double mean)
    {
        if (mean > 30) return Math.Max(0, (int)Math.Round(mean + Math.Sqrt(mean) * Normal(r)));
        double l = Math.Exp(-mean), k = 0, prod = r.NextDouble();
        while (prod > l) { k++; prod *= r.NextDouble(); }
        return (int)k;
    }
    public static double Normal(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());

    /// <summary>One run of <paramref name="days"/> days. Returns the cost per day and the share of demand served.</summary>
    public static (double Cost, double Fill) Run(Policy policy, Func<int, Random, int> demand, Costs c, Random r, int start, int days, Action<int, int, int, double, int, int>? learn = null)
    {
        var pipeline = new int[c.LeadDays + 1];
        int onHand = 40, served = 0, asked = 0;
        var cost = 0m;
        for (var d = start; d < start + days; d++)
        {
            onHand += pipeline[0];
            Array.Copy(pipeline, 1, pipeline, 0, c.LeadDays); pipeline[c.LeadDays] = 0;
            var position = onHand + pipeline.Sum();
            var order = policy(d, position, onHand);
            var dayCost = 0m;
            if (order > 0) { pipeline[c.LeadDays - 1] += order; dayCost += c.Order; }
            var want = demand(d, r);
            var sold = Math.Min(want, onHand);
            onHand -= sold; served += sold; asked += want;
            dayCost += c.Holding * onHand + c.Stockout * (want - sold);
            cost += dayCost;
            learn?.Invoke(d, position, order, (double)dayCost, onHand + pipeline.Sum(), onHand);
        }
        return ((double)cost / days, asked == 0 ? 1 : (double)served / asked);
    }

    /// <summary>Twenty years on seeds no policy saw, after the year of history.</summary>
    public static (double Cost, double Fill) Evaluate(Policy policy, Func<int, Random, int> demand, Costs c)
    {
        var runs = Enumerable.Range(0, 20).Select(i => Run(policy, demand, c, new Random(50_000 + i), 365, 365)).ToArray();
        return (runs.Average(x => x.Cost), runs.Average(x => x.Fill));
    }
}

static class Policies
{
    public static int Eoq(double mean, Costs c) => Math.Max(1, (int)Math.Round(Math.Sqrt(2 * mean * (double)c.Order / (double)c.Holding)));

    /// <summary>What Bagus ERP does: order the economic quantity when the stock position falls to the lead-time demand plus safety stock.</summary>
    public static Policy ReorderPoint(int[] history, Costs c, double z)
    {
        double mean = history.Average(), sd = Math.Sqrt(history.Average(x => (x - mean) * (x - mean)));
        var point = (int)Math.Ceiling(mean * c.LeadDays + z * sd * Math.Sqrt(c.LeadDays));
        var qty = Eoq(mean, c);
        return (_, position, _) => position <= point ? qty : 0;
    }
}

/// <summary>
/// Tabular Q-learning. State: the stock position in steps of an eighth of the lead-time demand, and the weekday. Action: order 0 to 2
/// times the economic quantity. Values start pessimistic, so an action that was never tried does not look best.
/// </summary>
sealed class QLearner(int eoq, int step, int seed)
{
    private const int Buckets = 48, Days = 7;
    private static readonly double[] Sizes = [0, 0.5, 1, 1.5, 2];
    private readonly double[,,] _q = Start();
    private static double[,,] Start() { var q = new double[Buckets, Days, Sizes.Length]; foreach (var i in Enumerable.Range(0, q.Length)) q[i / (Days * Sizes.Length), i / Sizes.Length % Days, i % Sizes.Length] = -500; return q; }
    private readonly Random _r = new(seed);
    private double _epsilon = 1;
    private int Bucket(int position) => Math.Clamp(position / step, 0, Buckets - 1);
    private int Best(int s, int w) { var a = 0; for (var i = 1; i < Sizes.Length; i++) if (_q[s, w, i] > _q[s, w, a]) a = i; return a; }

    public int Act(int day, int position, int onHand) => (int)Math.Round(Sizes[Best(Bucket(position), day % Days)] * eoq);

    public void Train(Func<int, Random, int> demand, Costs c, int episodes)
    {
        const double gamma = 0.98;
        for (var e = 0; e < episodes; e++)
        {
            _epsilon = Math.Max(0.02, 1 - e / (episodes * 0.8));
            const double alpha = 0.05;
            int lastS = -1, lastW = 0, lastA = 0; double lastCost = 0;
            var r = new Random(seed * 10_000 + e);
            int chosen = 0;
            Policy explore = (day, position, _) =>
            {
                int s = Bucket(position), w = day % Days;
                chosen = _r.NextDouble() < _epsilon ? _r.Next(Sizes.Length) : Best(s, w);
                if (lastS >= 0) _q[lastS, lastW, lastA] += alpha * (-lastCost / 1_000 + gamma * _q[s, w, Best(s, w)] - _q[lastS, lastW, lastA]);
                (lastS, lastW, lastA) = (s, w, chosen);
                return (int)Math.Round(Sizes[chosen] * eoq);
            };
            Sim.Run(explore, demand, c, r, 0, 365, (_, _, _, cost, _, _) => lastCost = cost);
        }
        _epsilon = 0;
    }
}
