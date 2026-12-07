using Microsoft.EntityFrameworkCore;
using RepairTracker.Web.Data;

namespace RepairTracker.Web.Security;

// Answers "how is this user connected to this property?" for the authorisation handlers
public class PropertyAccess(AppDbContext db, TimeProvider clock)
{
    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public Task<bool> IsLandlordAsync(string userId, Guid propertyId) =>
        db.Properties.AnyAsync(p => p.Id == propertyId && p.LandlordId == userId);

    public Task<bool> IsCurrentTenantAsync(string userId, Guid propertyId)
    {
        var today = Today;

        // Same rule as Tenancy.IsCurrent, written out so SQL Server can run it
        return db.Tenancies.AnyAsync(t =>
            t.PropertyId == propertyId
            && t.TenantId == userId
            && t.StartDate <= today
            && (t.EndDate == null || t.EndDate >= today));
    }
}