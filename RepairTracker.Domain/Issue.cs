namespace RepairTracker.Domain;

public class Issue
{
    // Every setter is private: the only way to make an issue is Report(), so the rules can't be skipped
    public Guid Id { get; private set; }
    public Guid PropertyId { get; private set; }
    public string ReportedById { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string Description { get; private set; } = "";
    public IssuePriority Priority { get; private set; }
    public IssueStatus Status { get; private set; }
    public DateTime ReportedAtUtc { get; private set; }

    // EF Core uses this when it loads issues from the database. Nothing else can call it.
    private Issue() { }

    public static Issue Report(
        Guid propertyId, string reportedById, string title, string description,
        IssuePriority priority, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("An issue needs a title.", nameof(title));
        if (string.IsNullOrWhiteSpace(description))
            throw new ArgumentException("An issue needs a description.", nameof(description));
        if (!Enum.IsDefined(priority))
            throw new ArgumentOutOfRangeException(nameof(priority));

        return new Issue
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ReportedById = reportedById,
            Title = title.Trim(),
            Description = description.Trim(),
            Priority = priority,
            Status = IssueStatus.Reported,
            ReportedAtUtc = nowUtc
        };
    }
}