using System.Numerics;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using BagusErp.Client;
using ThreeNet;
using ThreeNet.Avalonia;

namespace BagusErp.Desktop;

public sealed partial class MainWindow : Window
{
    private BagusClient? _erp;
    private List<Bin> _bins = [];
    private readonly Dictionary<string, Node> _boxes = [];
    private Scene? _scene;
    private OrbitController? _orbit;
    private static readonly Vector4 Highlight = WarehouseLayout.Linear(new Vector3(0.788f, 0.467f, 0.169f));
    private (Material Material, Vector4 Colour)? _highlight;
    private bool _syncing;

    public MainWindow()
    {
        InitializeComponent();
        View.RenderFailed += (_, message) => { NoGpu.Text = "3D cannot be shown on this computer: " + message; NoGpu.IsVisible = true; Legend.IsVisible = false; };
        if (Environment.GetEnvironmentVariable("BAGUS_DESKTOP_SAMPLE") is { Length: > 0 }) Show(WarehouseLayout.Sample(), "Sample warehouse");
        // A wall screen in the warehouse signs in by itself: BAGUS_URL, BAGUS_USER and BAGUS_PASSWORD.
        if (Environment.GetEnvironmentVariable("BAGUS_URL") is { Length: > 0 } url && Environment.GetEnvironmentVariable("BAGUS_USER") is { Length: > 0 } user)
        {
            (Server.Text, User.Text, Password.Text) = (url, user, Environment.GetEnvironmentVariable("BAGUS_PASSWORD"));
            Opened += (_, _) => SignInClick(this, new RoutedEventArgs());
        }
    }

    private async void SignInClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            SignIn.IsEnabled = false;
            Status.Text = "Signing in…";
            _erp?.Dispose();
            _erp = new BagusClient(new BagusOptions { BaseUrl = new Uri(Server.Text!.TrimEnd('/') + "/"), UserName = User.Text, Password = Password.Text });
            var page = await _erp.ListAsync("warehouses");
            Warehouses.ItemsSource = page.Items.Select(w => new Choice(w["id"]!.ToString(), $"{w["code"]} · {w["name"]}")).ToList();
            Warehouses.IsEnabled = true;
            Warehouses.SelectedIndex = 0;
            Status.Text = $"Signed in to {Server.Text}.";
        }
        catch (Exception x) when (x is BagusException or HttpRequestException or UriFormatException or InvalidOperationException) { Status.Text = "Could not sign in: " + x.Message; }
        finally { SignIn.IsEnabled = true; }
    }

    private void SampleClick(object? sender, RoutedEventArgs e) => Show(WarehouseLayout.Sample(), "Sample warehouse");

    private async void WarehouseChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_erp is null || Warehouses.SelectedItem is not Choice w) return;
        try
        {
            Status.Text = "Reading the racks…";
            var scene = (JsonObject)await _erp.JsonAsync(HttpMethod.Get, $"visual3d/warehouses/{w.Id}", null);
            Show(WarehouseLayout.Read(scene), scene["warehouse"]?.ToString() ?? w.Text);
            Status.Text = $"{_bins.Count} bins, read at {DateTime.Now:HH:mm}.";
        }
        catch (Exception x) when (x is BagusException or HttpRequestException) { Status.Text = "Could not read the warehouse: " + x.Message; }
    }

    private void Show(List<Bin> bins, string title)
    {
        _bins = bins;
        Heading.Text = title;
        var used = bins.Count(b => b.Qty > 0);
        Summary.Text = bins.Count == 0 ? "This warehouse has no bins yet." : $"{bins.Count} bins, {used} in use, {bins.Sum(b => b.Qty) / Math.Max(1, bins.Sum(b => b.Capacity)):P0} full.";
        Bins.ItemsSource = bins.OrderBy(b => b.Code, StringComparer.Ordinal).ToList();
        Detail.IsVisible = false;
        Build(bins);
    }

    private void Build(List<Bin> bins)
    {
        _orbit?.Dispose();
        var old = _scene;
        _boxes.Clear();
        _highlight = null;
        var scene = new Scene();
        var env = scene.Environment;
        var dark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        env.Background = WarehouseLayout.Linear(dark ? new Vector3(0.078f, 0.110f, 0.180f) : new Vector3(0.953f, 0.961f, 0.980f));
        env.AmbientIntensity = 0.35f;
        scene.Environment = env;
        scene.AddLight(Light.Hemisphere(new Vector3(1, 1, 1), new Vector3(0.72f, 0.76f, 0.85f), 0.9f));
        var (min, max) = WarehouseLayout.Bounds(bins);
        var centre = (min + max) / 2;
        var sun = scene.AddLight(Light.Directional(new Vector3(1, 0.95f, 0.88f), 2.1f));
        sun.Position = centre + new Vector3(10, 22, 8);
        sun.LookAt(centre);

        var cube = scene.CreateBoxGeometry(1, 1, 1);
        Material Paint(Vector3 srgb, float roughness = .75f) => scene.CreateMaterial(WarehouseLayout.Linear(srgb), 0, roughness);
        Node Block(Material m, Vector3 at, Vector3 size, string? name = null) { var n = scene.AddMesh(cube, m, null, name ?? ""); n.Position = at; n.Scale = size; return n; }

        var floor = Paint(dark ? new Vector3(0.110f, 0.153f, 0.251f) : new Vector3(0.875f, 0.898f, 0.941f), .95f);
        Block(floor, new Vector3(centre.X, -.03f, centre.Z), new Vector3(max.X - min.X + 6, .06f, max.Z - min.Z + 5));
        var steel = Paint(new Vector3(0.62f, 0.33f, 0.10f), .6f);
        var shelf = Paint(new Vector3(0.561f, 0.612f, 0.722f), .7f);
        int mx = bins.Count == 0 ? 0 : bins.Max(b => b.X), my = bins.Count == 0 ? 0 : bins.Max(b => b.Y), mz = bins.Count == 0 ? 0 : bins.Max(b => b.Z);
        float height = (my + 1) * WarehouseLayout.Gy + .1f, depth = (mz + 1) * WarehouseLayout.Gz;
        for (var x = 0; x <= mx; x++)
        {
            for (var z = 0; z <= mz + 1; z++)
                foreach (var side in new[] { -1, 1 })
                    Block(steel, new Vector3(x * WarehouseLayout.Gx + side * (WarehouseLayout.W / 2 + .08f), height / 2, z * WarehouseLayout.Gz - WarehouseLayout.Gz / 2), new Vector3(.07f, height, .07f));
            for (var y = 0; y <= my; y++)
                Block(shelf, new Vector3(x * WarehouseLayout.Gx, y * WarehouseLayout.Gy + .07f, (depth - WarehouseLayout.Gz) / 2), new Vector3(WarehouseLayout.W + .2f, .05f, depth));
        }
        foreach (var b in bins)
        {
            var (at, h) = WarehouseLayout.Box(b);
            _boxes[b.Code] = Block(Paint(WarehouseLayout.Colour(b.Fill)), at, new Vector3(WarehouseLayout.W - .12f, h, WarehouseLayout.D), b.Code);
        }
        var camera = scene.AddCamera(Camera.Perspective(42f.ToRadians()), centre + new Vector3(8, 7, 12));
        View.Scene = scene;
        View.Camera = camera;
        foreach (var (code, node) in _boxes) View.Interaction?.OnClick(node, _ => Pick(code, fromScene: true));
        _orbit = new OrbitController(View, camera) { Target = centre with { Y = 1.2f }, MinDistance = 3, MaxDistance = 60 };
        _orbit.FrameBounds(new BoundingBox(min, max), 1.15f);
        // From the front corner and above, like someone on a mezzanine.
        (_orbit.Yaw, _orbit.Pitch, _orbit.Distance) = (0.6f, 0.62f, Math.Max(_orbit.Distance * 1.5f, Vector3.Distance(min, max) * 1.1f));
        _orbit.Apply();
        _scene = scene;
        old?.Dispose();
    }

    private void BinChanged(object? sender, SelectionChangedEventArgs e) { if (!_syncing && Bins.SelectedItem is Bin b) Pick(b.Code, fromScene: false); }

    private void Pick(string code, bool fromScene)
    {
        if (_bins.FirstOrDefault(x => x.Code == code) is not { } b) return;
        if (_highlight is { } h) h.Material.BaseColor = h.Colour;
        if (_boxes.TryGetValue(code, out var node) && node.Material is { } m) { _highlight = (m, m.BaseColor); m.BaseColor = Highlight; }
        (DetailCode.Text, DetailItem.Text, DetailQty.Text) = (b.Code, b.Item ?? "Unassigned", $"{b.Qty:N0} of {b.Capacity:N0} · {b.Fill:P0} full");
        Detail.IsVisible = true;
        if (fromScene) { _syncing = true; Bins.SelectedItem = (Bins.ItemsSource as IEnumerable<Bin>)?.FirstOrDefault(x => x.Code == code); Bins.ScrollIntoView(Bins.SelectedItem!); _syncing = false; }
    }

    private sealed record Choice(string Id, string Text) { public override string ToString() => Text; }
}
