using BagusErp.Abstractions;

namespace BagusErp.Kernel.Reporting;

public delegate Task<TableModel> ReportQuery<in T>(T service, DateOnly from, DateOnly to, CancellationToken ct);
public delegate Task<DashboardModel> DashboardQuery<in T>(T service, DateOnly from, DateOnly to, CancellationToken ct);

public static class ReportRegistration
{
    private sealed class Report<T>(T service, string key, string title, string permission, ReportQuery<T> query) : IReportProvider
    {
        public string Key => key;
        public string Title => title;
        public string Permission => permission;
        public async Task<TableModel> BuildAsync(DateOnly from, DateOnly to, CancellationToken ct) => await query(service, from, to, ct) with { Title = title };
    }

    private sealed class Dashboard<T>(T service, string key, string title, string permission, int order, DashboardQuery<T> query) : IDashboardProvider
    {
        public string Key => key;
        public string Title => title;
        public string Permission => permission;
        public int Order => order;
        public Task<DashboardModel> BuildAsync(DateOnly from, DateOnly to, CancellationToken ct) => query(service, from, to, ct);
    }

    public static IServiceCollection AddReport<T>(this IServiceCollection s, string key, string title, string permission, ReportQuery<T> query) where T : notnull =>
        s.AddScoped<IReportProvider>(sp => new Report<T>(sp.GetRequiredService<T>(), key, title, permission, query));

    public static IServiceCollection AddDashboard<T>(this IServiceCollection s, string key, string title, string permission, int order, DashboardQuery<T> query) where T : notnull =>
        s.AddScoped<IDashboardProvider>(sp => new Dashboard<T>(sp.GetRequiredService<T>(), key, title, permission, order, query));
}
