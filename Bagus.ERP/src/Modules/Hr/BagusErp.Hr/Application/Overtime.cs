using BagusErp.Abstractions;
using BagusErp.Hr.Domain;

namespace BagusErp.Hr.Application;

public sealed class OvertimeHandler : DocumentHandler<OvertimeRequest>
{
    protected override Task ValidateAsync(OvertimeRequest o, CancellationToken ct) =>
        o.Hours is <= 0 or > 12 ? throw new ValidationException("Overtime is more than zero and at most twelve hours a day.") : Task.CompletedTask;
}
