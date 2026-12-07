using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RepairTracker.Domain;
using RepairTracker.Web.Data;
using RepairTracker.Web.Models;

namespace RepairTracker.Web.Controllers;

// Landlords only. Tenants and contractors get Access Denied here.
[Authorize(Roles = Roles.Landlord)]
public class PropertiesController(AppDbContext db, UserManager<IdentityUser> users, TimeProvider clock) : Controller
{
    // Signed-in user's id, straight from their auth cookie - never from the form
    private string LandlordId => users.GetUserId(User)!;
    // Today's date in UTC, from the injectable clock so tests can change it
    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    // Every query starts here, so a landlord can only ever touch their own rows
    private IQueryable<Property> MyProperties =>
        db.Properties.Where(p => p.LandlordId == LandlordId);

    [HttpGet]
    public async Task<IActionResult> Details(Guid id)
    {
        var property = await MyProperties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
        if (property is null) return NotFound();

        // Join to the users table so the page can show each tenant's email.
        // Sort before turning rows into TenancyRow - EF can't see inside a record's constructor to sort by it.
        var rows = await db.Tenancies
            .AsNoTracking()
            .Where(t => t.PropertyId == id)
            .Join(db.Users, t => t.TenantId, u => u.Id, (t, u) => new { Tenancy = t, u.Email })
            .OrderByDescending(x => x.Tenancy.StartDate)
            .Select(x => new TenancyRow(x.Tenancy.Id, x.Email!, x.Tenancy.StartDate, x.Tenancy.EndDate))
            .ToListAsync();

        // Same rule as Tenancy.IsCurrent: the end date is the last day, so it still counts
        var today = Today;
        bool isCurrent(TenancyRow r) => r.StartDate <= today && (r.EndDate is null || today <= r.EndDate);

        return View(new PropertyDetailsViewModel
        {
            Property = property,
            Current = rows.Where(isCurrent).ToList(),
            Past = rows.Where(r => !isCurrent(r)).ToList()
        });
    }

    [HttpPost]
    public async Task<IActionResult> EndTenancy(Guid tenancyId, DateOnly lastDay)
    {
        // Only finds the tenancy if it's at one of my properties - same ownership rule as everywhere else
        var tenancy = await db.Tenancies
            .Where(t => t.Id == tenancyId)
            .Join(MyProperties, t => t.PropertyId, p => p.Id, (t, p) => t)
            .FirstOrDefaultAsync();
        if (tenancy is null) return NotFound();

        try
        {
            tenancy.End(lastDay);
            await db.SaveChangesAsync();
            TempData["Status"] = $"Tenancy ends on {lastDay:dd/MM/yyyy}.";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // The domain class refused (ended already, or before it started) - show its reason
            TempData["Error"] = ex.Message;
        }

        return RedirectToAction(nameof(Details), new { id = tenancy.PropertyId });
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var properties = await MyProperties
            .AsNoTracking()
            .OrderBy(p => p.Nickname ?? p.AddressLine1)
            .ToListAsync();

        return View(properties);
    }

    [HttpGet]
    public IActionResult Create() => View(new PropertyInput());

    [HttpPost]
    public async Task<IActionResult> Create(PropertyInput input)
    {
        if (!ModelState.IsValid) return View(input);

        var property = new Property
        {
            Id = Guid.NewGuid(),
            LandlordId = LandlordId,
            CreatedAtUtc = DateTime.UtcNow
        };
        input.ApplyTo(property);

        db.Properties.Add(property);
        await db.SaveChangesAsync();

        TempData["Status"] = "Property added.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id)
    {
        var property = await MyProperties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);

        // Someone else's property looks exactly like one that doesn't exist
        if (property is null) return NotFound();

        ViewData["PropertyId"] = id;
        return View(PropertyInput.From(property));
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Guid id, PropertyInput input)
    {
        if (!ModelState.IsValid)
        {
            ViewData["PropertyId"] = id;
            return View(input);
        }

        // Load with the owner check again - the GET check doesn't protect the POST
        var property = await MyProperties.FirstOrDefaultAsync(p => p.Id == id);
        if (property is null) return NotFound();

        input.ApplyTo(property);
        await db.SaveChangesAsync();

        TempData["Status"] = "Changes saved.";
        return RedirectToAction(nameof(Index));
    }
}