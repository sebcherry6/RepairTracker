using RepairTracker.Domain;

namespace RepairTracker.Tests;

public class IssueTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void New_issue_starts_as_reported_with_tidy_text()
    {
        var issue = Issue.Report(Guid.NewGuid(), "tenant-1", "  Boiler not working ", " No hot water since Monday. ",
            IssuePriority.Urgent, Now);

        Assert.Equal(IssueStatus.Reported, issue.Status);
        Assert.Equal("Boiler not working", issue.Title);
        Assert.Equal("No hot water since Monday.", issue.Description);
        Assert.Equal(Now, issue.ReportedAtUtc);
        Assert.NotEqual(Guid.Empty, issue.Id);
    }

    [Theory]
    [InlineData("", "Leaking tap")]
    [InlineData("   ", "Leaking tap")]
    [InlineData("Tap", "")]
    public void Blank_title_or_description_is_refused(string title, string description)
    {
        Assert.Throws<ArgumentException>(() =>
            Issue.Report(Guid.NewGuid(), "tenant-1", title, description, IssuePriority.Normal, Now));
    }

    [Fact]
    public void Made_up_priority_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Issue.Report(Guid.NewGuid(), "tenant-1", "Tap", "Dripping", (IssuePriority)99, Now));
    }
}