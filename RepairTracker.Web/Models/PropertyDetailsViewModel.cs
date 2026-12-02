using RepairTracker.Domain;

namespace RepairTracker.Web.Models;

// One line in the tenants table. Just what the page shows, not the whole entity.
public record TenancyRow(Guid Id, string TenantEmail, DateOnly StartDate, DateOnly? EndDate);

public class PropertyDetailsViewModel
{
    public required Property Property { get; init; }
    public required List<TenancyRow> Current { get; init; }
    public required List<TenancyRow> Past { get; init; }
}