using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RepairTracker.Domain;
using RepairTracker.Web.Data;
using RepairTracker.Web.Security;

namespace RepairTracker.Tests;

public class InviteTests(TestApp app) : IClassFixture<TestApp>
{
    // Part of the "unavailable" message. Avoids the apostrophe in "isn't", which the page HTML-encodes.
    private const string RejectedText = "expired or already been used";

    private static string NewEmail() => $"tenant-{Guid.NewGuid():N}@example.test";

    [Fact]
    public async Task Landlord_gets_a_link_and_only_its_hash_is_stored()
    {
        var landlord = await app.RegisterLandlordAsync();
        var property = await app.AddPropertyAsync(landlord.UserId, "Alpha Flat");

        var response = await landlord.Browser.PostFormAsync(
            "/Properties", $"/Invites/CreateForTenant?propertyId={property}", new());
        response.EnsureSuccessStatusCode();

        var page = await response.Content.ReadAsStringAsync();
        var token = Regex.Match(page, @"/Invites/Accept\?token=([A-Za-z0-9_-]+)").Groups[1].Value;
        Assert.NotEmpty(token);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var invite = await db.Invitations.AsNoTracking().SingleAsync(i => i.PropertyId == property);

        Assert.Equal(InviteTokens.Hash(token), invite.TokenHash);
        Assert.NotEqual(token, invite.TokenHash);
    }

    [Fact]
    public async Task Landlord_cannot_invite_to_another_landlords_property()
    {
        var alice = await app.RegisterLandlordAsync();
        var bob = await app.RegisterLandlordAsync();
        var alicesProperty = await app.AddPropertyAsync(alice.UserId, "Alpha Flat");

        var response = await bob.Browser.PostFormAsync(
            "/Properties", $"/Invites/CreateForTenant?propertyId={alicesProperty}", new());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Invitations.AnyAsync(i => i.PropertyId == alicesProperty));
    }

    [Fact]
    public async Task Accepting_an_invite_makes_a_tenant_with_a_tenancy()
    {
        var landlord = await app.RegisterLandlordAsync();
        var property = await app.AddPropertyAsync(landlord.UserId, "Alpha Flat");
        var token = await app.AddInviteAsync(property, landlord.UserId);
        var email = NewEmail();

        // Role=Landlord is a sneaky extra field. The form model has no Role, so it must be ignored.
        var response = await app.CreateBrowser().AcceptInviteAsync(token, email, new() { ["Role"] = Roles.Landlord });
        response.EnsureRedirect();

        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var tenant = await users.FindByEmailAsync(email);
        Assert.NotNull(tenant);
        Assert.True(await users.IsInRoleAsync(tenant, Roles.Tenant));
        Assert.False(await users.IsInRoleAsync(tenant, Roles.Landlord));

        var tenancy = await db.Tenancies.AsNoTracking().SingleAsync(t => t.TenantId == tenant.Id);
        Assert.Equal(property, tenancy.PropertyId);
        Assert.Null(tenancy.EndDate);

        var invite = await db.Invitations.AsNoTracking().SingleAsync(i => i.PropertyId == property);
        Assert.Equal(tenant.Id, invite.UsedById);
    }

    [Fact]
    public async Task Invite_cannot_be_used_twice()
    {
        var landlord = await app.RegisterLandlordAsync();
        var property = await app.AddPropertyAsync(landlord.UserId, "Alpha Flat");
        var token = await app.AddInviteAsync(property, landlord.UserId);

        var first = await app.CreateBrowser().AcceptInviteAsync(token, NewEmail());
        first.EnsureRedirect();

        var secondEmail = NewEmail();
        var second = await app.CreateBrowser().AcceptInviteAsync(token, secondEmail);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Contains(RejectedText, await second.Content.ReadAsStringAsync());

        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Null(await users.FindByEmailAsync(secondEmail));
        Assert.Equal(1, await db.Tenancies.CountAsync(t => t.PropertyId == property));
    }

    [Fact]
    public async Task Expired_invite_is_refused()
    {
        var landlord = await app.RegisterLandlordAsync();
        var property = await app.AddPropertyAsync(landlord.UserId, "Alpha Flat");
        var token = await app.AddInviteAsync(property, landlord.UserId, expiresInDays: -1);
        var browser = app.CreateBrowser();

        var page = await browser.GetStringAsync($"/Invites/Accept?token={token}");
        Assert.Contains(RejectedText, page);

        // Posting straight at it must not work either
        var email = NewEmail();
        await browser.AcceptInviteAsync(token, email);

        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        Assert.Null(await users.FindByEmailAsync(email));
    }

    [Fact]
    public async Task Landlord_can_end_their_own_tenancy()
    {
        var landlord = await app.RegisterLandlordAsync();
        var property = await app.AddPropertyAsync(landlord.UserId, "Alpha Flat");
        var tenancyId = await app.AddTenancyAsync(property);
        var lastDay = DateOnly.FromDateTime(DateTime.UtcNow);

        var response = await landlord.Browser.PostFormAsync("/Properties", "/Properties/EndTenancy", new()
        {
            ["tenancyId"] = tenancyId.ToString(),
            ["lastDay"] = lastDay.ToString("yyyy-MM-dd")
        });
        response.EnsureRedirect();
        // The details page lists the tenant (it also proves the tenants query runs)
        var details = await landlord.Browser.GetAsync($"/Properties/Details/{property}");
        details.EnsureSuccessStatusCode();

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Tenancies.AsNoTracking().SingleAsync(t => t.Id == tenancyId);
        Assert.Equal(lastDay, stored.EndDate);
    }

    [Fact]
    public async Task Landlord_cannot_end_another_landlords_tenancy()
    {
        var alice = await app.RegisterLandlordAsync();
        var bob = await app.RegisterLandlordAsync();
        var alicesProperty = await app.AddPropertyAsync(alice.UserId, "Alpha Flat");
        var tenancyId = await app.AddTenancyAsync(alicesProperty);

        var response = await bob.Browser.PostFormAsync("/Properties", "/Properties/EndTenancy", new()
        {
            ["tenancyId"] = tenancyId.ToString(),
            ["lastDay"] = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd")
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Tenancies.AsNoTracking().SingleAsync(t => t.Id == tenancyId);
        Assert.Null(stored.EndDate);
    }
}