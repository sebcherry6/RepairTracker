using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using RepairTracker.Domain;
using RepairTracker.Web.Data;
using RepairTracker.Web.Models;
using RepairTracker.Web.Security;

namespace RepairTracker.Web.Controllers;

// No role on the controller: the handlers in Security decide who can see or report what
public class IssuesController(
    AppDbContext db,
    UserManager<IdentityUser> users,
    IAuthorizationService authz,
    PropertyAccess access,
    TimeProvider clock) : Controller
{
    private string UserId => users.GetUserId(User)!;

    // The tenant's home page: each property they live in, with its issues
    [Authorize(Roles = Roles.Tenant)]
    [HttpGet]
    public async Task<IActionResult> MyHome()
    {
        var homes = await access.CurrentHomesOf(UserId).AsNoTracking().ToListAsync();
        var homeIds = homes.Select(h => h.Id).ToList();

        var issues = await db.Issues
            .AsNoTracking()
            .Where(i => homeIds.Contains(i.PropertyId))
            .OrderByDescending(i => i.ReportedAtUtc)
            .ToListAsync();

        var model = homes
            .Select(h => new HomeIssues(h, issues.Where(i => i.PropertyId == h.Id).ToList()))
            .ToList();

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Report(Guid propertyId)
    {
        var property = await db.Properties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == propertyId);
        if (property is null || !await CanAsync(property, Operations.ReportIssue)) return NotFound();

        ViewData["Address"] = AddressOf(property);
        return View(new ReportIssueInput { PropertyId = propertyId });
    }

    [HttpPost]
    public async Task<IActionResult> Report(ReportIssueInput input)
    {
        // Check again on the POST - the property id came from the form
        var property = await db.Properties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == input.PropertyId);
        if (property is null || !await CanAsync(property, Operations.ReportIssue)) return NotFound();

        if (!ModelState.IsValid)
        {
            ViewData["Address"] = AddressOf(property);
            return View(input);
        }

        var issue = Issue.Report(property.Id, UserId, input.Title, input.Description,
            input.Priority, clock.GetUtcNow().UtcDateTime);

        db.Issues.Add(issue);
        await db.SaveChangesAsync();

        TempData["Status"] = "Thanks, your landlord can now see this issue.";
        return RedirectToAction(nameof(Details), new { id = issue.Id });
    }

    [HttpGet]
    public async Task<IActionResult> Details(Guid id)
    {
        var issue = await db.Issues.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id);
        if (issue is null || !await CanAsync(issue, Operations.ViewIssue)) return NotFound();

        var property = await db.Properties.AsNoTracking().SingleAsync(p => p.Id == issue.PropertyId);
        var reporter = await users.FindByIdAsync(issue.ReportedById);

        return View(new IssueDetailsViewModel(issue, AddressOf(property), reporter?.Email ?? "a former user"));
    }

    // One question for every page: may this user do this operation to this record?
    private async Task<bool> CanAsync(object resource, Microsoft.AspNetCore.Authorization.Infrastructure.OperationAuthorizationRequirement operation) =>
        (await authz.AuthorizeAsync(User, resource, operation)).Succeeded;

    private static string AddressOf(Property p) => $"{p.AddressLine1}, {p.Town} {p.Postcode}";
    // Every issue across the landlord's properties, urgent first, then newest
    [Authorize(Roles = Roles.Landlord)]
    [HttpGet]
    public async Task<IActionResult> Index(Guid? propertyId, bool showClosed = false)
    {
        var myProperties = db.Properties.Where(p => p.LandlordId == UserId);

        // Joining to MyProperties means another landlord's issues can never appear,
        // even if someone puts their property id in the URL
        var query = db.Issues
            .AsNoTracking()
            .Join(myProperties, i => i.PropertyId, p => p.Id, (i, p) => new { Issue = i, Property = p });

        if (propertyId is { } id)
            query = query.Where(x => x.Property.Id == id);

        if (!showClosed)
            query = query.Where(x => x.Issue.Status != IssueStatus.Closed);

        var rows = await query
            // Priority is stored as text, so ORDER BY Priority would sort alphabetically. Spell the order out.
            .OrderBy(x => x.Issue.Priority == IssuePriority.Urgent ? 0
                        : x.Issue.Priority == IssuePriority.Normal ? 1 : 2)
            .ThenByDescending(x => x.Issue.ReportedAtUtc)
            .Select(x => new LandlordIssueRow(
                x.Issue.Id, x.Issue.Title, x.Issue.Priority, x.Issue.Status,
                x.Issue.ReportedAtUtc, x.Property.Id, x.Property.Nickname ?? x.Property.AddressLine1))
            .ToListAsync();

        var properties = await myProperties
            .AsNoTracking()
            .OrderBy(p => p.Nickname ?? p.AddressLine1)
            .Select(p => new SelectListItem(p.Nickname ?? p.AddressLine1, p.Id.ToString()))
            .ToListAsync();

        return View(new LandlordIssuesViewModel
        {
            Issues = rows,
            Properties = properties,
            PropertyId = propertyId,
            ShowClosed = showClosed
        });
    }
}