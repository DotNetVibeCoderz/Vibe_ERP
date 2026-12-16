using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;

namespace BagusErp.Finance.Application;

public sealed record BalanceQuestion(Guid PartnerId);
public sealed record BalanceAnswer(decimal Receivable, decimal ReceivableOverdue, decimal Payable, decimal PayableOverdue);

public sealed class PartnerBalanceFunction(IFinanceQueries finance, ErpContext ctx) : ErpFunction<BalanceQuestion, BalanceAnswer>
{
    public override string Key => "finance-partner-balance";
    public override string Title => "Partner balance";
    public override string Description => "What a business partner owes and is owed today in base currency, with the part that is past its due date.";
    public override string Permission => "finance.reports.read";
    public override bool ReadOnly => true;

    protected override async Task<BalanceAnswer> RunAsync(BalanceQuestion q, CancellationToken ct)
    {
        async Task<(decimal Total, decimal Late)> Of(OpenItemKind kind) => (await finance.AgingAsync(kind, ctx.Today, ct)).Where(r => r.PartnerId == q.PartnerId).Select(r => (r.Total, r.Total - r.Current)).FirstOrDefault();
        var (ar, ap) = (await Of(OpenItemKind.Receivable), await Of(OpenItemKind.Payable));
        return new(ar.Total, ar.Late, ap.Total, ap.Late);
    }
}
