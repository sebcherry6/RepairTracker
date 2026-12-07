using Microsoft.AspNetCore.Mvc.Rendering;
using RepairTracker.Domain;


namespace RepairTracker.Web.Models;

// One property the tenant lives in, with its issues
public record HomeIssues(Property Property, List<Issue> Issues);

public record IssueDetailsViewModel(Issue Issue, string Address, string ReportedByEmail);
// One line in the landlord's list: the issue plus which property it's at
public record LandlordIssueRow(
    Guid Id, string Title, IssuePriority Priority, IssueStatus Status,
    DateTime ReportedAtUtc, Guid PropertyId, string PropertyName);

public class LandlordIssuesViewModel
{
    public required List<LandlordIssueRow> Issues { get; init; }

    // For the "which property" filter dropdown
    public required List<SelectListItem> Properties { get; init; }

    public Guid? PropertyId { get; init; }
    public bool ShowClosed { get; init; }
}