using BagusErp.Kernel.Email;
using BagusErp.Abstractions;
using BagusErp.Finance.Application;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel;
using BagusErp.Kernel.Reporting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Finance;

public sealed class FinanceModule : IErpModule
{
    public ModuleManifest Manifest { get; } = new("finance", "Finance", "1.2.0") { Icon = "AccountBalance", Order = 10 };

    public void ConfigureServices(IServiceCollection s, IConfiguration config)
    {
        s.AddDocumentHandler<VehicleLog, VehicleLogHandler>().AddScoped<FleetQueries>();
        s.AddReport<FleetQueries>("fleet-costs", "Vehicle costs", "finance.vehicles.read", (r, f, t, c) => r.CostsAsync(f, t, c));
        s.AddDocumentHandler<PaymentRequest, PaymentRequestHandler>().AddSingleton<IPaymentGateway, SignedCallbackGateway>().AddSingleton<PaymentLinks>();
        // Indonesian payment services, each only when its keys are set.
        s.AddHttpClient(Application.Gateways.GatewayBase.Client);
        if (config["Payments:Midtrans:ServerKey"] is { Length: > 0 }) s.AddSingleton<IPaymentGateway, Application.Gateways.MidtransGateway>();
        if (config["Payments:Xendit:SecretKey"] is { Length: > 0 }) s.AddSingleton<IPaymentGateway, Application.Gateways.XenditGateway>();
        if (config["Payments:Doku:ClientId"] is { Length: > 0 }) s.AddSingleton<IPaymentGateway, Application.Gateways.DokuGateway>();
        if (config["Payments:Duitku:MerchantCode"] is { Length: > 0 }) s.AddSingleton<IPaymentGateway, Application.Gateways.DuitkuGateway>();
        if (config["Payments:Ipaymu:Va"] is { Length: > 0 }) s.AddSingleton<IPaymentGateway, Application.Gateways.IpaymuGateway>();
        s.AddDocumentHandler<Loan, LoanHandler>().AddScoped<LoanService>();
        s.AddReport<LoanService>("shareholders", "Shareholder register", "finance.shareholders.read", (r, _, _, c) => r.RegisterAsync(c));
        s.AddReport<LoanService>("bank-guarantees", "Bank guarantees in force", "finance.bank-guarantees.read", (r, _, t, c) => r.GuaranteesAsync(t, c));
        s.AddScoped<ReminderService>().AddSingleton<IScheduledJob, ReminderJob>();
        s.AddScoped<Ledger>().AddScoped<ILedger>(sp => sp.GetRequiredService<Ledger>()).AddScoped<ISubledger, Subledger>().AddScoped<PeriodService>().AddScoped<DepreciationService>();
        s.AddScoped<TaxService>().AddScoped<ITaxCalculator>(sp => sp.GetRequiredService<TaxService>()).AddScoped<ITaxTables>(sp => sp.GetRequiredService<TaxService>());
        s.AddScoped<FinanceReports>().AddScoped<IFinanceQueries>(sp => sp.GetRequiredService<FinanceReports>()).AddScoped<IWithholdingQueries>(sp => sp.GetRequiredService<FinanceReports>()).AddScoped<ConsolidationService>();
        s.AddDocumentHandler<JournalEntry, JournalHandler>().AddDocumentHandler<Payment, PaymentHandler>().AddDocumentHandler<BankStatement, BankStatementHandler>().AddDocumentHandler<FxRevaluation, FxRevaluationHandler>();
        s.AddRecordRule<FixedAsset, AssetRule>().AddRecordRule<TaxRule, TaxRuleRule>().AddRecordRule<WithholdingSlip, WithholdingSlipRule>();
        const string read = "finance.reports.read";
        s.AddFunction<PartnerBalanceFunction>();
        s.AddReport<FinanceReports>("profit-loss", "Profit and loss", read, (r, f, t, c) => r.ProfitLossAsync(f, t, c));
        s.AddReport<FinanceReports>("balance-sheet", "Balance sheet", read, (r, f, t, c) => r.BalanceSheetAsync(f, t, c));
        s.AddReport<FinanceReports>("cash-flow", "Cash flow", read, (r, f, t, c) => r.CashFlowAsync(f, t, c));
        s.AddReport<FinanceReports>("equity-changes", "Changes in equity", read, (r, f, t, c) => r.EquityAsync(f, t, c));
        s.AddReport<FinanceReports>("trial-balance", "Trial balance", read, (r, f, t, c) => r.TrialBalanceAsync(f, t, c));
        s.AddReport<FinanceReports>("consolidated-trial-balance", "Consolidated trial balance", "finance.consolidation.read", (r, f, t, c) => r.ConsolidatedAsync(f, t, c));
        s.AddReport<FinanceReports>("consolidated-profit-loss", "Consolidated profit and loss", "finance.consolidation.read", (r, f, t, c) => r.ConsolidatedProfitLossAsync(f, t, c));
        s.AddReport<FinanceReports>("consolidated-balance-sheet", "Consolidated balance sheet", "finance.consolidation.read", (r, f, t, c) => r.ConsolidatedBalanceSheetAsync(f, t, c));
        s.AddReport<ConsolidationService>("intercompany", "Intercompany balances", "finance.consolidation.read", (r, f, t, c) => r.IntercompanyAsync(f, t, c));
        s.AddReport<FinanceReports>("withholding-tax", "Withholding tax", read, (r, f, t, c) => r.WithholdingAsync(f, t, c));
        s.AddReport<FinanceReports>("general-ledger", "General ledger", read, (r, f, t, c) => r.GeneralLedgerAsync(f, t, c));
        s.AddReport<FinanceReports>("ar-aging", "Receivables aging", read, (r, _, t, c) => r.AgingTableAsync(OpenItemKind.Receivable, t, c));
        s.AddReport<FinanceReports>("ap-aging", "Payables aging", read, (r, _, t, c) => r.AgingTableAsync(OpenItemKind.Payable, t, c));
        s.AddReport<FinanceReports>("fiscal-reconciliation", "Fiscal reconciliation", read, (r, f, t, c) => r.FiscalReconciliationAsync(f, t, c));
        s.AddReport<FinanceReports>("profit-loss-by-cost-center", "Profit and loss by cost center", read, (r, f, t, c) => r.ProfitLossByCostCenterAsync(f, t, c));
        s.AddReport<FinanceReports>("bank-transfers", "Payments to send to the bank", read, (r, f, t, c) => r.TransfersAsync(f, t, c));
        s.AddReport<FinanceReports>("budget-vs-actual", "Budget against actual", read, (r, f, t, c) => r.BudgetAsync(f, t, c));
        s.AddDashboard<FinanceReports>("finance", "Finance", read, 20, (r, f, t, c) => r.DashboardAsync(f, t, c));
    }

    public void ConfigureModel(ModelBuilder m)
    {
        m.Entity<FiscalPeriod>(b => { b.ToTable("fiscal_periods"); b.HasIndex(x => new { x.TenantId, x.CompanyId, x.Year, x.Month }).IsUnique(); });
        m.Entity<JournalEntry>(b => { b.HasIndex(x => new { x.TenantId, x.CompanyId, x.Date }); b.OwnsMany(x => x.Lines, l => l.HasIndex(x => x.AccountId)); });
        m.Entity<OpenItem>(b => { b.HasIndex(x => new { x.TenantId, x.CompanyId, x.Kind, x.Active }); b.HasIndex(x => x.DocId); });
        m.Entity<WithholdingSlip>().HasIndex(x => x.PaymentId);
    }

    public void MapEndpoints(IEndpointRouteBuilder r)
    {
        var g = r.MapGroup("/finance").WithTags("Finance");
        g.MapPost("/depreciation/{year:int}/{month:int}", async (DepreciationService s, int year, int month, CancellationToken ct) => new { Posted = await s.RunAsync(year, month, ct) }).WithSummary("Post depreciation up to a month");
        g.MapPost("/periods/{year:int}/{month:int}/close", async (PeriodService s, int year, int month, CancellationToken ct) => { await s.CloseAsync(year, month, ct); return Results.NoContent(); });
        g.MapPost("/periods/{year:int}/{month:int}/reopen", async (PeriodService s, int year, int month, CancellationToken ct) => { await s.ReopenAsync(year, month, ct); return Results.NoContent(); });
        // Public: the customer is not a user. The token is the only key, and the page shows nothing beyond the request.
        r.MapGet("/pay/{token}", (PaymentLinks s, string token, CancellationToken ct) => s.PageAsync(token, ct)).AllowAnonymous().RequireRateLimiting("login").ExcludeFromDescription();
        r.MapPost("/pay/callback/{gateway}", (PaymentLinks s, string gateway, HttpRequest request, CancellationToken ct) => s.CallbackAsync(gateway, request, ct)).AllowAnonymous().DisableAntiforgery().RequireRateLimiting("login").WithTags("Finance").WithSummary("Confirmation of a payment from a payment service");
        g.MapPost("/loans/{id:guid}/repay", async (LoanService s, Guid id, Guid accountId, DateOnly? date, CancellationToken ct) => new { Paid = await s.RepayAsync(id, accountId, date, ct) }).WithSummary("Pay the next instalment of a loan");
        g.MapPost("/consolidation/eliminations", async (ConsolidationService s, DateOnly from, DateOnly to, CancellationToken ct) => new { Journals = await s.ProposeAsync(from, to, ct) }).WithSummary("Draft journals that eliminate what the companies of the group owe and sold each other");
        g.MapGet("/tax/{code}", (ITaxCalculator t, ErpContext c, string code, decimal amount, DateOnly? date, CancellationToken ct) => t.CalculateAsync(code, amount, date ?? c.Today, "IDR", ct)).WithSummary("Calculate tax for an amount and date");
    }

    public void ContributeUi(IUiRegistry ui) => ui.AddMenu(new("finance", "Period closing", "/finance/periods", "EventBusy", "finance.periods.close", 90));
}
