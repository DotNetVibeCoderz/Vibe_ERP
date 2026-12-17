using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using BagusErp.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Sales.Application;

/// <summary>
/// A shift is open while it is a draft. Closing it means entering the counted cash and posting: the difference with what the till should
/// hold goes to cash over and short.
/// </summary>
public sealed class CashierShiftHandler(ErpDbContext db, ILedger ledger) : DocumentHandler<CashierShift>
{
    public const string Required = "sales.pos.require-shift";

    /// <summary>Cash taken in at the point of sale during the shift.</summary>
    public static Task<decimal> TakenAsync(ErpDbContext db, Guid shift, CancellationToken ct) =>
        db.Set<SalesInvoice>().Where(i => i.ShiftId == shift && i.Status == DocumentStatus.Posted).SumAsync(i => i.Total, ct);

    protected override async Task BeforeSaveAsync(CashierShift s, CancellationToken ct)
    {
        if (s.Opening < 0 || s.Counted < 0) throw new ValidationException("The amount is not valid.");
        if (db.Entry(s).State == EntityState.Added && s.CreatedByUserId == Guid.Empty) s.CreatedByUserId = db.Context.UserId;
        s.Expected = s.Opening + await TakenAsync(db, s.Id, ct);
        s.Difference = s.Counted - s.Expected;
    }

    protected override async Task ValidateAsync(CashierShift s, CancellationToken ct)
    {
        if (s.CreatedByUserId != db.Context.UserId && !db.Context.Can("sales.cashier-shifts.approve")) throw new ForbiddenException("Only the cashier closes their own shift.");
        await BeforeSaveAsync(s, ct);
    }

    protected override async Task PostAsync(CashierShift s, CancellationToken ct)
    {
        s.ClosedAt = DateTime.UtcNow;
        if (s.Difference != 0)
            await ledger.PostAsync(new("cashier-shifts", s.Id, s.DocNo, s.Date, $"Cash count {s.DocNo}", [new("", s.Difference, AccountId: s.CashAccountId), new(AccountKeys.CashOverShort, -s.Difference)]), ct);
    }

    protected override Task CancelAsync(CashierShift s, CancellationToken ct) => ledger.ReverseAsync("cashier-shifts", s.Id, db.Today, ct);
}
