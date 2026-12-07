namespace RepairTracker.Domain;

// Every new issue starts as Reported. The rules for moving between these come in Milestone 5.
public enum IssueStatus
{
    Reported,
    Assigned,
    InProgress,
    Resolved,
    Closed
}