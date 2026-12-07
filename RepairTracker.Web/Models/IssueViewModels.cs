using RepairTracker.Domain;

namespace RepairTracker.Web.Models;

// One property the tenant lives in, with its issues
public record HomeIssues(Property Property, List<Issue> Issues);

public record IssueDetailsViewModel(Issue Issue, string Address, string ReportedByEmail);