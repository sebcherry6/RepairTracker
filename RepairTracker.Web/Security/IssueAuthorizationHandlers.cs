using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using RepairTracker.Domain;

namespace RepairTracker.Web.Security;

// Only a current tenant can report an issue on a property
public class ReportIssueHandler(PropertyAccess access)
    : AuthorizationHandler<OperationAuthorizationRequirement, Property>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, OperationAuthorizationRequirement requirement, Property property)
    {
        if (requirement.Name != Operations.ReportIssue.Name) return;

        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return;

        if (await access.IsCurrentTenantAsync(userId, property.Id))
            context.Succeed(requirement);
    }
}

// The property's landlord and its current tenants can see an issue. Contractors join in Milestone 6.
public class ViewIssueHandler(PropertyAccess access)
    : AuthorizationHandler<OperationAuthorizationRequirement, Issue>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, OperationAuthorizationRequirement requirement, Issue issue)
    {
        if (requirement.Name != Operations.ViewIssue.Name) return;

        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return;

        if (await access.IsLandlordAsync(userId, issue.PropertyId)
            || await access.IsCurrentTenantAsync(userId, issue.PropertyId))
            context.Succeed(requirement);
    }
}