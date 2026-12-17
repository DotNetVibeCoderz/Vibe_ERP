using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;

namespace BagusErp.Crm.Domain;

/// <summary>How fast tickets of a priority are answered and solved, in calendar hours. One for a customer beats the general one.</summary>
[ErpType("service-levels", "Service levels", Icon = "Speed")]
public sealed class ServiceLevel : MasterEntity
{
    [Field("Priority", Order = 1, List = true)] public TicketPriority Priority { get; set; }
    [Field("Customer", Order = 2, List = true, Ref = "partners")] public Guid? PartnerId { get; set; }
    [Field("Answer within (hours)", Order = 3, List = true)] public decimal RespondHours { get; set; } = 4;
    [Field("Solve within (hours)", Order = 4, List = true)] public decimal ResolveHours { get; set; } = 24;
}

public enum AppointmentStatus { Planned, Done, Cancelled }

/// <summary>A meeting or visit at a time, for one person. A person cannot be in two places at once.</summary>
[ErpType("appointments", "Appointments", Icon = "Event")]
public sealed class Appointment : MasterEntity
{
    [Field("Date", Order = 1, List = true, Required = true)] public DateOnly Date { get; set; } = ErpClock.DefaultToday;
    [Field("Starts", Order = 2, List = true, Required = true), MaxLength(5)] public string Starts { get; set; } = "09:00";
    [Field("Minutes", Order = 3, List = true)] public int Minutes { get; set; } = 60;
    [Field("With", Order = 4, List = true, Required = true), MaxLength(128)] public string Person { get; set; } = "";
    [Field("Customer", Order = 5, List = true, Ref = "partners")] public Guid? PartnerId { get; set; }
    [Field("Ticket", Order = 6, Ref = "tickets")] public Guid? TicketId { get; set; }
    [Field("Status", Order = 7, List = true)] public AppointmentStatus Status { get; set; }
    [Field("Where", Order = 8), MaxLength(256)] public string? Location { get; set; }
}

/// <summary>Work done at the customer's site. Posting it can close the ticket it answers.</summary>
[ErpType("service-visits", "Service visits", Prefix = "SV", Icon = "Engineering")]
public sealed class ServiceVisit : Document
{
    [Field("Customer", Order = 1, List = true, Required = true, Ref = "partners")] public Guid PartnerId { get; set; }
    [Field("Ticket", Order = 2, List = true, Ref = "tickets")] public Guid? TicketId { get; set; }
    [Field("Technician", Order = 3, List = true, Required = true), MaxLength(128)] public string Technician { get; set; } = "";
    [Field("Hours", Order = 4, List = true)] public decimal Hours { get; set; }
    [Field("Work done", Order = 5, Required = true, Multiline = true)] public string WorkDone { get; set; } = "";
    [Field("Closes the ticket", Order = 6)] public bool CloseTicket { get; set; } = true;
}
