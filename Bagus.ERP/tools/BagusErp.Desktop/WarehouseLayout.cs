using System.Numerics;
using System.Text.Json.Nodes;

namespace BagusErp.Desktop;

public sealed record Bin(string Code, int X, int Y, int Z, string? Item, decimal Qty, decimal Capacity)
{
    public double Fill => Capacity > 0 ? (double)Math.Min(1, Qty / Capacity) : 0;
    public override string ToString() => $"{Code,-9} {(Item is { Length: > 24 } i ? i[..23] + "…" : Item ?? "–"),-25} {Qty,5:N0}/{Capacity:N0}";
}

/// <summary>Where racks, shelves and boxes go, and their colours; the same layout as the 3D warehouse of the web app. Free of any renderer, so it can be tested.</summary>
public static class WarehouseLayout
{
    public const float Gx = 2.6f, Gz = 1.5f, Gy = 1.15f, W = 1.3f, H = .95f, D = 1.2f;

    public static List<Bin> Read(JsonObject scene) => [.. (scene["bins"] as JsonArray ?? []).OfType<JsonObject>().Select(b => new Bin(
        b["code"]!.ToString(), (int)b["x"]!, (int)b["y"]!, (int)b["z"]!, b["item"]?.ToString(), (decimal)b["qty"]!, (decimal)b["capacity"]!))];

    /// <summary>Centre of the box of a bin and its height, which shows how full it is.</summary>
    public static (Vector3 Centre, float Height) Box(Bin b)
    {
        var height = Math.Max(.04f, H * (float)b.Fill);
        return (new Vector3(b.X * Gx, b.Y * Gy + .1f + height / 2, b.Z * Gz), height);
    }

    /// <summary>Light blue when empty, through the brand blue, to indigo when full; in sRGB.</summary>
    public static Vector3 Colour(double fill)
    {
        Vector3 low = new(0xCF / 255f, 0xDA / 255f, 0xF5 / 255f), mid = new(0x2B / 255f, 0x59 / 255f, 0xC3 / 255f), high = new(0x16 / 255f, 0x25 / 255f, 0x4A / 255f);
        var f = (float)Math.Clamp(fill, 0, 1);
        return f < .5f ? Vector3.Lerp(low, mid, f * 2) : Vector3.Lerp(mid, high, (f - .5f) * 2);
    }

    public static Vector4 Linear(Vector3 srgb) => new(MathF.Pow(srgb.X, 2.2f), MathF.Pow(srgb.Y, 2.2f), MathF.Pow(srgb.Z, 2.2f), 1);

    public static (Vector3 Min, Vector3 Max) Bounds(IReadOnlyList<Bin> bins)
    {
        int mx = bins.Count == 0 ? 0 : bins.Max(b => b.X), my = bins.Count == 0 ? 0 : bins.Max(b => b.Y), mz = bins.Count == 0 ? 0 : bins.Max(b => b.Z);
        return (new Vector3(-W, 0, -D), new Vector3(mx * Gx + W, (my + 1) * Gy + .2f, mz * Gz + D));
    }

    /// <summary>A small warehouse to show without a server.</summary>
    public static List<Bin> Sample()
    {
        var r = new Random(4);
        return [.. from x in Enumerable.Range(0, 5) from y in Enumerable.Range(0, 3) from z in Enumerable.Range(0, 6)
                   let cap = 100m let qty = (decimal)Math.Round(r.NextDouble() * 110)
                   select new Bin($"R{x + 1}-{y + 1}-{z + 1:00}", x, y, z, qty > 0 ? $"Barang {x * 18 + y * 6 + z + 1}" : null, Math.Min(qty, cap), cap)];
    }
}
