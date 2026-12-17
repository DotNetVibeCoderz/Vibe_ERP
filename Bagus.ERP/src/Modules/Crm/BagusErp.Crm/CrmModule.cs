using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Crm.Contracts;
using BagusErp.Crm.Domain;
using BagusErp.Kernel;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Reporting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Crm;

public sealed class TimesheetHandler : DocumentHandler<Timesheet>
{
    protected override Task BeforeSaveAsync(Timesheet t, CancellationToken ct)
    {
        if (t.Lines.Any(l => l.Hours is <= 0 or > 24)) throw new ValidationException("Hours must be between 0 and 24.");
        t.TotalHours = t.Lines.Sum(l => l.Hours);
        return Task.CompletedTask;
    }

    protected override Task ValidateAsync(Timesheet t, CancellationToken ct) => t.Lines.Count == 0 ? throw new ValidationException("Add at least one line.") : Task.CompletedTask;
    protected override Task CancelAsync(Timesheet t, CancellationToken ct) => t.Billed ? throw new BusinessRuleException($"{t.DocNo} is already billed.") : Task.CompletedTask;
}

public sealed class CrmService(ErpDbContext db, ErpContext ctx, EntityService entities) : ITicketService
{
    public async Task<Guid> OpenAsync(string subject, string description, string source, CancellationToken ct = default)
    {
        if (await db.Set<Ticket>().AsNoTracking().Where(t => t.Source == source && t.Status != TicketStatus.Closed).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct) is { } open) return open;
        return (Guid)(await entities.SaveAsync("tickets", null, new JsonObject { ["name"] = subject, ["description"] = description, ["source"] = source, ["priority"] = "High" }, null, ct))["id"]!;
    }

    public async Task MoveAsync(Guid leadId, LeadStage stage, CancellationToken ct = default)
    {
        ctx.Require("crm.leads.update");
        var lead = await db.Set<Lead>().FirstOrDefaultAsync(l => l.Id == leadId, ct) ?? throw new NotFoundException("Lead was not found.");
        lead.Stage = stage;
        lead.Probability = stage switch { LeadStage.New => 10, LeadStage.Qualified => 30, LeadStage.Proposal => 50, LeadStage.Negotiation => 75, LeadStage.Won => 100, _ => 0 };
        if (stage == LeadStage.Won && lead.PartnerId is null)
        {
            var partner = new Partner { Code = lead.Code, Name = lead.CompanyName ?? lead.Name, Email = lead.Email, Phone = lead.Phone, IsCustomer = true };
            db.Add(partner);
            lead.PartnerId = partner.Id;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<DashboardModel> DashboardAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        ctx.Require("crm.reports.read");
        var leads = await db.Set<Lead>().AsNoTracking().Where(l => l.Active).Select(l => new { l.Stage, l.Amount, l.Probability, l.Source }).ToListAsync(ct);
        var tickets = await db.Set<Ticket>().AsNoTracking().Where(t => t.Active).GroupBy(t => t.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var open = leads.Where(l => l.Stage is not (LeadStage.Won or LeadStage.Lost)).ToArray();
        int won = leads.Count(l => l.Stage == LeadStage.Won), lost = leads.Count(l => l.Stage == LeadStage.Lost);
        LeadStage[] stages = [LeadStage.New, LeadStage.Qualified, LeadStage.Proposal, LeadStage.Negotiation, LeadStage.Won];
        var projects = await db.Set<Project>().AsNoTracking().Where(p => p.Active).ToListAsync(ct);
        var tasks = await db.Set<ProjectTask>().AsNoTracking().Where(t => t.Active).GroupBy(t => new { t.ProjectId, Done = t.State == TaskState.Done }).Select(g => new { g.Key.ProjectId, g.Key.Done, Count = g.Count() }).ToListAsync(ct);
        return new DashboardModel("CRM and projects", from, to,
            [new("Open pipeline", open.Sum(l => l.Amount), Href: "/crm/pipeline"), new("Weighted pipeline", open.Sum(l => l.Amount * l.Probability / 100), Href: "/crm/pipeline"), new("Win rate", won + lost == 0 ? 0 : (decimal)won / (won + lost), "P1"), new("Open tickets", tickets.Where(t => t.Key != TicketStatus.Closed).Sum(t => t.Count), Href: "/m/tickets")],
            [new("Pipeline by stage", ChartKind.Column, [.. stages.Select(s => s.ToString())], [new("Expected value", [.. stages.Select(s => leads.Where(l => l.Stage == s).Sum(l => l.Amount))])], "/crm/pipeline"),
             new("Tickets by status", ChartKind.Pie, [.. tickets.Select(t => t.Key.ToString())], [new("Tickets", [.. tickets.Select(t => (decimal)t.Count)])], "/m/tickets")],
            [new("Projects", [new("Project", "Project"), new("End", "End"), new("Budget", "Budget", true), new("Progress", "Progress %", true)],
                [.. projects.Select(p => { int done = tasks.Where(t => t.ProjectId == p.Id && t.Done).Sum(t => t.Count), all = tasks.Where(t => t.ProjectId == p.Id).Sum(t => t.Count); return new object?[] { p.Name, p.End, p.Budget, all == 0 ? 0m : Money.Round(100m * done / all, 0) }; })])]);
    }
}

public sealed record MoveRequest(LeadStage Stage);

public sealed class CrmModule : IErpModule
{
    public ModuleManifest Manifest { get; } = new("crm", "CRM and projects", "0.8.0") { Icon = "Groups", Order = 70 };

    /// <summary>Bills hours at the project rate. The invoice type belongs to Sales, so it is created through the type registry.</summary>
    private static async Task<Document> BillAsync(IServiceProvider sp, Document doc, CancellationToken ct)
    {
        var t = (Timesheet)doc;
        if (t.Billed) throw new BusinessRuleException($"{t.DocNo} is already billed.");
        var project = await sp.GetRequiredService<ErpDbContext>().Set<Project>().AsNoTracking().FirstAsync(p => p.Id == t.ProjectId, ct);
        if (project.PartnerId is not { } partner || project.HourlyRate <= 0) throw new BusinessRuleException($"{project.Name} needs a customer and a billing rate.");
        var invoice = (TradeDocument)Activator.CreateInstance(sp.GetRequiredService<TypeRegistry>().Get("sales-invoices").ClrType)!;
        invoice.PartnerId = partner;
        invoice.Reference = t.DocNo;
        invoice.Lines.AddRange(t.Lines.OrderBy(l => l.Date).Select(l => new TradeLine { Description = $"{project.Name} · {l.Date:dd/MM/yyyy} · {l.Description}", Qty = l.Hours, UnitPrice = project.HourlyRate, TaxCode = project.TaxCode }));
        t.Billed = true;
        return invoice;
    }

    public void ConfigureServices(IServiceCollection s, IConfiguration config)
    {
        s.AddFunction<WhatsAppFunction>();
        s.AddSingleton<Unsubscribe>().AddSingleton<MarketingPages>().AddDocumentHandler<Campaign, CampaignHandler>().AddRecordRule<Survey, SurveyRule>().AddScoped<SurveyQueries>();
        s.AddReport<SurveyQueries>("survey-results", "Survey results", "crm.reports.read", (r, f, t, c) => r.ResultsAsync(f, t, c));
        s.AddRecordRule<Ticket, TicketRule>().AddRecordRule<Appointment, AppointmentRule>().AddDocumentHandler<ServiceVisit, ServiceVisitHandler>().AddScoped<ServiceQueries>();
        s.AddReport<ServiceQueries>("service-levels", "Service levels reached", "crm.reports.read", (r, f, t, c) => r.LevelsAsync(f, t, c));
        s.AddReport<ServiceQueries>("staff-load", "Planned hours per person", "crm.reports.read", (r, f, _, c) => r.LoadAsync(f, c));
        s.AddDocumentHandler<Timesheet, TimesheetHandler>().AddScoped<CrmService>().AddScoped<ITicketService>(sp => sp.GetRequiredService<CrmService>());
        s.AddSingleton(new DocumentConversion("timesheets", "sales-invoices", "Create invoice", BillAsync));
        s.AddDashboard<CrmService>("crm", "CRM and projects", "crm.reports.read", 70, (r, f, t, c) => r.DashboardAsync(f, t, c));
    }

    public void ConfigureModel(ModelBuilder m)
    {
        m.Entity<Ticket>().HasIndex(t => new { t.TenantId, t.Source });
        m.Entity<ProjectTask>().HasIndex(t => t.ProjectId);
    }

    public void MapEndpoints(IEndpointRouteBuilder r)
    {
        r.MapPost("/leads/{id:guid}/move", async (CrmService s, Guid id, MoveRequest body, CancellationToken ct) => { await s.MoveAsync(id, body.Stage, ct); return Results.NoContent(); }).WithTags("Leads and opportunities").WithSummary("Move a lead to another stage");
        // Public: people outside answer surveys and leave the newsletter. The token is the key.
        r.MapGet("/survey/{token}", (MarketingPages p, string token, CancellationToken ct) => p.SurveyPageAsync(token, ct)).AllowAnonymous().RequireRateLimiting("login").ExcludeFromDescription();
        r.MapPost("/survey/{token}", (MarketingPages p, string token, HttpRequest request, CancellationToken ct) => p.SurveyAnswerAsync(token, request, ct)).AllowAnonymous().RequireRateLimiting("login").ExcludeFromDescription();
        r.MapGet("/unsubscribe/{token}", (MarketingPages p, string token, CancellationToken ct) => p.UnsubscribeAsync(token, ct)).AllowAnonymous().RequireRateLimiting("login").ExcludeFromDescription();
    }

    public void ContributeUi(IUiRegistry ui)
    {
        ui.AddMenu(new("crm", "Pipeline", "/crm/pipeline", "ViewKanban", "crm.leads.read", 5));
        ui.AddMenu(new("crm", "Project timeline", "/crm/timeline", "ViewTimeline", "crm.project-tasks.read", 6));
    }
}
