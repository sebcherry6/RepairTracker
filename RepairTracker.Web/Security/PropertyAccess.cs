using Microsoft.EntityFrameworkCore;
using RepairTracker.Web.Data;
using RepairTracker.Domain;

namespace RepairTracker.Web.Security;

// Answers "how is this user connected to this property?" for the authorisation handlers
public class PropertyAccess(AppDbContext db, TimeProvider clock)
{
    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public Task<bool> IsLandlordAsync(string userId, Guid propertyId) =>
        db.Properties.AnyAsync(p => p.Id == propertyId && p.LandlordId == userId);

    // Properties this user lives in today. The one place the "current tenancy" rule is written for SQL.
    public IQueryable<Property> CurrentHomesOf(string userId)
    {
        var today = Today;

        return db.Tenancies
            .Where(t => t.TenantId == userId
                && t.StartDate <= today
                && (t.EndDate == null || t.EndDate >= today))
            .Join(db.Properties, t => t.PropertyId, p => p.Id, (t, p) => p)
            .Distinct();
    }

    public Task<bool> IsCurrentTenantAsync(string userId, Guid propertyId) =>
        CurrentHomesOf(userId).AnyAsync(p => p.Id == propertyId);
}