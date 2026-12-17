using BagusErp.Iot;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

public sealed class IotHistoryFixture : ErpFixture
{
    protected override Dictionary<string, string?> Settings => new() { ["Iot:KeepRawDays"] = "2" };
}

/// <summary>Sensor data summed up per hour, and raw readings that are let go.</summary>
public class IotHistoryTests(IotHistoryFixture erp) : IClassFixture<IotHistoryFixture>
{
    [Fact]
    public async Task Finished_hours_are_summed_up_and_old_readings_removed()
    {
        var device = await erp.MasterAsync("devices", new { code = "COLD-1", name = "Ruang dingin" });
        var now = new DateTime(2026, 12, 17, 10, 20, 0, DateTimeKind.Utc);
        DateTime At(int daysAgo, int hour, int minute) => now.Date.AddDays(-daysAgo).AddHours(hour).AddMinutes(minute);
        await erp.As(erp.Admin, async sp =>
        {
            var db = sp.GetRequiredService<ErpDbContext>();
            foreach (var (at, temp) in new[] { (At(5, 8, 0), 4.0), (At(5, 8, 30), 6.0), (At(0, 9, 0), 2.0), (At(0, 9, 59), 3.0), (At(0, 10, 5), 9.0) })
                db.Add(new Reading { TenantId = erp.Admin.TenantId, DeviceId = device, At = at, Data = $$"""{"temp":{{temp.ToString(System.Globalization.CultureInfo.InvariantCulture)}},"door":{"open":1},"note":"ok"}""" });
            await db.SaveChangesAsync();
            return true;
        });
        var rollup = erp.Services.GetRequiredService<ReadingRollup>();
        Assert.Equal(4, await rollup.RollUpAsync(erp.Admin.TenantId, now)); // two hours, temp and door.open each; 10:00 is not finished
        Assert.Equal(0, await rollup.RollUpAsync(erp.Admin.TenantId, now));

        var hours = await erp.As(erp.Admin, sp => sp.GetRequiredService<IotHistory>().HoursAsync(device, "temp", now.AddDays(-7), now));
        Assert.Equal([(5.0, 4.0, 6.0, 2), (2.5, 2.0, 3.0, 2)], hours.Select(h => (h.Average, h.Min, h.Max, h.Count)));
        Assert.Single(await erp.As(erp.Admin, sp => sp.GetRequiredService<IotHistory>().HoursAsync(device, "door.open", now.AddDays(-1), now)));
        // Older than two days and summed up: gone. The unfinished hour stays raw.
        var left = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Reading>().Where(r => r.DeviceId == device).Select(r => r.At).ToListAsync());
        Assert.Equal(3, left.Count);
        Assert.DoesNotContain(left, a => a < now.AddDays(-2));
    }

    [Fact]
    public void Numbers_are_found_also_when_nested() =>
        Assert.Equal([("a", 1.5), ("b.c", 2.0)], ReadingRollup.Numbers("""{"a":1.5,"b":{"c":2,"d":"x"},"e":true}""").OrderBy(x => x.Field));
}
