namespace RepairTracker.Domain;

public enum IssuePriority
{
    Low,
    Normal,
    // No heating, no water, a leak, anything unsafe
    Urgent
}