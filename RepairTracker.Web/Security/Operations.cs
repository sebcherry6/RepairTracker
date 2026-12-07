using Microsoft.AspNetCore.Authorization.Infrastructure;

namespace RepairTracker.Web.Security;

// The things the authorisation handlers decide on. Pages ask e.g. "can this user ViewIssue on this issue?"
public static class Operations
{
    public static readonly OperationAuthorizationRequirement ReportIssue = new() { Name = nameof(ReportIssue) };
    public static readonly OperationAuthorizationRequirement ViewIssue = new() { Name = nameof(ViewIssue) };
}