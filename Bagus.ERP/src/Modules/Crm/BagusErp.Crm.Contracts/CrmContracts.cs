namespace BagusErp.Crm.Contracts;

public interface ITicketService
{
    /// <summary>Opens a ticket unless an open one with the same source exists, and returns its id.</summary>
    Task<Guid> OpenAsync(string subject, string description, string source, CancellationToken ct = default);
}
