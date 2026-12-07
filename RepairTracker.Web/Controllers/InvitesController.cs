using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RepairTracker.Domain;
using RepairTracker.Web.Data;
using RepairTracker.Web.Models;
using RepairTracker.Web.Security;

namespace RepairTracker.Web.Controllers;

[Authorize(Roles = Roles.Landlord)]
public class InvitesController(
    AppDbContext db,
    UserManager<IdentityUser> users,
    SignInManager<IdentityUser> signIn,
    TimeProvider clock) : Controller
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    [HttpPost]
    public async Task<IActionResult> CreateForTenant(Guid propertyId)
    {
        var landlordId = users.GetUserId(User)!;

        // Same ownership rule as the property pages - can't invite people into someone else's property
        var property = await db.Properties
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == propertyId && p.LandlordId == landlordId);
        if (property is null) return NotFound();

        var token = InviteTokens.Create();
        var now = clock.GetUtcNow().UtcDateTime;

        db.Invitations.Add(new Invitation
        {
            Id = Guid.NewGuid(),
            TokenHash = InviteTokens.Hash(token),
            Role = Roles.Tenant,
            PropertyId = property.Id,
            CreatedById = landlordId,
            CreatedAtUtc = now,
            ExpiresAtUtc = now + Lifetime
        });
        await db.SaveChangesAsync();

        var link = Url.Action(nameof(Accept), "Invites", new { token }, Request.Scheme)!;

        // Shown straight away rather than redirecting: the token isn't stored anywhere,
        // so this response is the only chance to see it
        return View("Created", new InviteCreatedViewModel(
            property.Nickname ?? property.AddressLine1, link, now + Lifetime));
    }

    private const string UnusableMessage =
    "This invite link isn't valid. It may have expired or already been used. Ask your landlord for a new one.";

    private const string SignedInMessage =
        "You're already signed in. Sign out, then open the invite link again to create your tenant account.";

    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> Accept(string? token)
    {
        if (User.Identity?.IsAuthenticated == true) return Unavailable(SignedInMessage);

        var found = await FindUsableInviteAsync(token);
        if (found is null) return Unavailable(UnusableMessage);

        ViewData["Address"] = AddressOf(found.Value.Property);
        return View(new AcceptInviteViewModel { Token = token! });
    }

    [AllowAnonymous]
    [HttpPost]
    public async Task<IActionResult> Accept(AcceptInviteViewModel model)
    {
        if (User.Identity?.IsAuthenticated == true) return Unavailable(SignedInMessage);

        // Check the invite again - the GET check doesn't protect the POST
        var found = await FindUsableInviteAsync(model.Token);
        if (found is null) return Unavailable(UnusableMessage);

        var (invite, property) = found.Value;
        ViewData["Address"] = AddressOf(property);

        if (!ModelState.IsValid) return View(ClearPasswords(model));

        var now = clock.GetUtcNow().UtcDateTime;
        var email = model.Email.Trim();
        var user = new IdentityUser { UserName = email, Email = email };

        // All or nothing: the account, role, tenancy and used invite are saved together or not at all
        await using var transaction = await db.Database.BeginTransactionAsync();

        var created = await users.CreateAsync(user, model.Password);
        if (!created.Succeeded)
        {
            foreach (var error in created.Errors)
                ModelState.AddModelError(string.Empty, error.Description);
            return View(ClearPasswords(model));
        }

        var addedRole = await users.AddToRoleAsync(user, Roles.Tenant);
        if (!addedRole.Succeeded)
        {
            // Shouldn't happen (the roles are seeded on startup), but never leave an account without a role.
            // Returning without CommitAsync rolls the new account back.
            ModelState.AddModelError(string.Empty, "Your account couldn't be set up. Please try again.");
            return View(ClearPasswords(model));
        }

        invite.MarkUsed(user.Id, now);
        db.Tenancies.Add(new Tenancy
        {
            Id = Guid.NewGuid(),
            PropertyId = property.Id,
            TenantId = user.Id,
            StartDate = DateOnly.FromDateTime(now)
        });

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone used this link a moment earlier. Leaving without CommitAsync
            // rolls back the transaction, including the account created above.
            return Unavailable(UnusableMessage);
        }

        await transaction.CommitAsync();

        await signIn.SignInAsync(user, isPersistent: false);
        return RedirectToAction("MyHome", "Issues");
    }

    // Finds a tenant invite that can still be used, plus its property. Null if there isn't one.
    private async Task<(Invitation Invite, Property Property)?> FindUsableInviteAsync(string? token)
    {
        // Real tokens are 43 characters, so anything empty or huge isn't worth hashing
        if (string.IsNullOrEmpty(token) || token.Length > 100) return null;

        var hash = InviteTokens.Hash(token);
        var invite = await db.Invitations.FirstOrDefaultAsync(i => i.TokenHash == hash);

        if (invite is null
            || !invite.IsUsable(clock.GetUtcNow().UtcDateTime)
            || invite.Role != Roles.Tenant
            || invite.PropertyId is null)
            return null;

        var property = await db.Properties.AsNoTracking().FirstAsync(p => p.Id == invite.PropertyId);
        return (invite, property);
    }

    // The tenant sees the real address, not the landlord's private nickname for the place
    private static string AddressOf(Property p) => $"{p.AddressLine1}, {p.Town} {p.Postcode}";

    private ViewResult Unavailable(string message)
    {
        ViewData["Message"] = message;
        return View("Unavailable");
    }

    private static AcceptInviteViewModel ClearPasswords(AcceptInviteViewModel model)
    {
        model.Password = "";
        model.ConfirmPassword = "";
        return model;
    }
}