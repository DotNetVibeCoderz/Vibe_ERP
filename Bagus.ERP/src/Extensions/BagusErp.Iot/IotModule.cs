using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Crm.Contracts;
using BagusErp.Kernel;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MQTTnet;
using MaxLengthAttribute = System.ComponentModel.DataAnnotations.MaxLengthAttribute;

namespace BagusErp.Iot;

[ErpType("devices", "IoT devices", Icon = "Sensors")]
public sealed class Device : MasterEntity
{
    [Field("Location", Order = 1, List = true)] public string? Location { get; set; }
    /// <summary>Device key. Sent as X-Device-Key over HTTP or as the last topic segment's "key" field over MQTT.</summary>
    [Field("Key", Order = 2, Permission = "iot.devices.update"), MaxLength(128)] public string Key { get; set; } = "";
    /// <summary>Alarm expression over the reading's fields, e.g. "temperature &gt; 8".</summary>
    [Field("Alarm rule", Order = 3)] public string? AlarmRule { get; set; }
    [Field("Last seen", Order = 4, List = true, ReadOnly = true)] public DateTime? LastSeen { get; set; }
    [Field("In alarm", Order = 5, List = true, ReadOnly = true)] public bool InAlarm { get; set; }
}

public sealed class Reading : TenantEntity
{
    public Guid DeviceId { get; set; }
    public DateTime At { get; set; }
    public string Data { get; set; } = "{}";
}

public sealed class DeviceRule : IRecordRule
{
    public Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var d = (Device)record;
        if (d.Key.Length == 0) d.Key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        else if (d.Key.Length < 16) throw new ValidationException("The device key needs at least 16 characters.");
        return Task.CompletedTask;
    }
}

/// <summary>Single entry point for telemetry from HTTP and MQTT. Opens one ticket per alarm episode.</summary>
public sealed class TelemetryService(ErpScopeFactory scopes, ILogger<TelemetryService> log)
{
    private const int MaxPayload = 8 * 1024;

    public async Task<bool> IngestAsync(string code, string key, string payload, CancellationToken ct = default)
    {
        if (payload.Length > MaxPayload || string.IsNullOrEmpty(key)) return false;
        Guid tenant, id;
        await using (var lookup = scopes.CreateSystem())
        {
            var candidates = await lookup.ServiceProvider.GetRequiredService<ErpDbContext>().Set<Device>().IgnoreQueryFilters().AsNoTracking().Where(d => d.Code == code && d.Active).Select(d => new { d.Id, d.TenantId, d.Key }).ToListAsync(ct);
            var match = candidates.Find(d => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(d.Key), Encoding.UTF8.GetBytes(key)));
            if (match is null) { log.LogWarning("Rejected telemetry for device {Code}", code); return false; }
            (tenant, id) = (match.TenantId, match.Id);
        }
        JsonObject data;
        try { data = JsonNode.Parse(payload) as JsonObject ?? throw new JsonException(); }
        catch (JsonException) { return false; }
        data.Remove("key");

        await using var scope = scopes.CreateSystem(tenant);
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var device = await db.Set<Device>().FirstAsync(d => d.Id == id, ct);
        db.Add(new Reading { DeviceId = id, At = DateTime.UtcNow, Data = data.ToJsonString() });
        var alarm = false;
        if (!string.IsNullOrWhiteSpace(device.AlarmRule))
        {
            try { alarm = Expressions.EvaluateBool(device.AlarmRule, RecordBinder.Variables([], data)); }
            catch (ValidationException e) { log.LogWarning("Alarm rule of {Code}: {Message}", code, e.Message); }
        }
        if (alarm != device.InAlarm)
        {
            device.InAlarm = alarm;
            device.LastSeen = DateTime.UtcNow;
            db.Publish(alarm ? "devices.alarm" : "devices.recovered", new { device.Code, device.Name, Reading = data });
            if (alarm) await scope.ServiceProvider.GetRequiredService<ITicketService>().OpenAsync($"{device.Name}: {device.AlarmRule}", data.ToJsonString(), $"iot:{device.Code}", ct);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            await db.SaveChangesAsync(ct);
            // Direct update: a heartbeat should not create an audit entry.
            await db.Set<Device>().Where(d => d.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastSeen, DateTime.UtcNow), ct);
        }
        return true;
    }
}

/// <summary>Subscribes to bagus/telemetry/{deviceCode}. The JSON payload carries the device key in "key".</summary>
public sealed class MqttGateway(TelemetryService telemetry, IConfiguration config, ILogger<MqttGateway> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var host = config["Iot:Mqtt:Host"];
        if (string.IsNullOrWhiteSpace(host)) return;
        using var client = new MqttClientFactory().CreateMqttClient();
        client.ApplicationMessageReceivedAsync += async e =>
        {
            try
            {
                var payload = Encoding.UTF8.GetString(e.ApplicationMessage.Payload.ToArray());
                var key = (JsonNode.Parse(payload) as JsonObject)?["key"]?.ToString() ?? "";
                await telemetry.IngestAsync(e.ApplicationMessage.Topic.Split('/')[^1], key, payload, ct);
            }
            catch (Exception x) when (x is not OperationCanceledException) { log.LogWarning(x, "Telemetry on {Topic} failed", e.ApplicationMessage.Topic); }
        };
        var builder = new MqttClientOptionsBuilder().WithTcpServer(host, config.GetValue("Iot:Mqtt:Port", 1883)).WithClientId("bagus-erp-" + Environment.MachineName).WithCleanSession(false);
        if (config["Iot:Mqtt:User"] is { Length: > 0 } user) builder.WithCredentials(user, config["Iot:Mqtt:Password"]);
        if (config.GetValue("Iot:Mqtt:Tls", false)) builder.WithTlsOptions(o => o.UseTls());
        var options = builder.Build();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!client.IsConnected)
                {
                    await client.ConnectAsync(options, ct);
                    await client.SubscribeAsync("bagus/telemetry/+", MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce, ct);
                    log.LogInformation("Connected to MQTT broker {Host}", host);
                }
            }
            catch (Exception x) when (x is not OperationCanceledException) { log.LogWarning("MQTT broker {Host} is not reachable: {Message}", host, x.Message); }
            await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}

public sealed record ReadingView(DateTime At, JsonObject Data);

public sealed class IotQueries(ErpDbContext db, ErpContext ctx)
{
    public async Task<List<ReadingView>> ReadingsAsync(Guid deviceId, int take = 120, CancellationToken ct = default)
    {
        ctx.Require("iot.devices.read");
        return [.. (await db.Set<Reading>().AsNoTracking().Where(r => r.DeviceId == deviceId).OrderByDescending(r => r.At).Take(Math.Clamp(take, 1, 1000)).ToListAsync(ct)).Select(r => new ReadingView(r.At, JsonNode.Parse(r.Data)!.AsObject())).Reverse()];
    }
}

public sealed class IotModule : IErpModule
{
    public ModuleManifest Manifest { get; } = new("iot", "Internet of things", "1.1.0", "crm") { Icon = "Sensors", Order = 100 };

    public void ConfigureServices(IServiceCollection s, IConfiguration config) =>
        s.AddRecordRule<Device, DeviceRule>().AddSingleton<TelemetryService>().AddScoped<IotQueries>().AddScoped<IotHistory>().AddSingleton<ReadingRollup>().AddSingleton<BagusErp.Kernel.Email.IScheduledJob>(sp => sp.GetRequiredService<ReadingRollup>()).AddHostedService<MqttGateway>();

    public void ConfigureModel(ModelBuilder m)
    {
        m.Entity<Reading>(b => { b.ToTable("readings"); b.HasIndex(x => new { x.TenantId, x.DeviceId, x.At }); b.HasIndex(x => x.At); });
        m.Entity<ReadingHour>(b => { b.ToTable("reading_hours"); b.HasIndex(x => new { x.TenantId, x.DeviceId, x.Field, x.Hour }).IsUnique(); });
        m.Entity<Device>().HasIndex(d => d.Code);
    }

    public void MapEndpoints(IEndpointRouteBuilder r)
    {
        // Devices authenticate with their own key instead of a user session.
        r.MapPost("/iot/telemetry/{code}", async (TelemetryService t, HttpRequest req, string code, JsonObject body, CancellationToken ct) =>
            await t.IngestAsync(code, req.Headers["X-Device-Key"].ToString(), body.ToJsonString(), ct) ? Results.Accepted() : Results.Unauthorized()).AllowAnonymous().WithTags("IoT").WithSummary("Send a reading with X-Device-Key");
        r.MapGet("/iot/devices/{id:guid}/readings", (IotQueries q, Guid id, int? take, CancellationToken ct) => q.ReadingsAsync(id, take ?? 120, ct)).WithTags("IoT");
        r.MapGet("/iot/devices/{id:guid}/hours", (IotHistory h, Guid id, string field, DateTime from, DateTime to, CancellationToken ct) => h.HoursAsync(id, field, from, to, ct)).WithTags("IoT").WithSummary("Average, lowest and highest value of a field per hour");
    }

    public void ContributeUi(IUiRegistry ui) => ui.AddMenu(new("iot", "Device monitor", "/iot", "MonitorHeart", "iot.devices.read", 5));
}
