using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using RepairTracker.Domain;
using RepairTracker.Web.Data;
using RepairTracker.Web.Security;
using System.ComponentModel;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace RepairTracker.Tests;

// Shared bits for tests that act like a real user in a browser
public static partial class TestBrowser
{
    public const string Password = "purple kettle morning";

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();

    // Loads a form to get an anti-forgery token, then posts the fields with it.
    // The token belongs to the user, not the form, so it can be sent to a different URL.
    public static async Task<HttpResponseMessage> PostFormAsync(
        this HttpClient browser, string formUrl, string postUrl, Dictionary<string, string> fields)
    {
        var page = await browser.GetStringAsync(formUrl);
        fields["__RequestVerificationToken"] = TokenPattern().Match(page).Groups[1].Value;
        return await browser.PostAsync(postUrl, new FormUrlEncodedContent(fields));
    }

    // Registers a fresh landlord through the real form. The client keeps the sign-in cookie.
    public static async Task<(HttpClient Browser, string UserId)> RegisterLandlordAsync(this TestApp app)
    {
        var browser = app.CreateBrowser();
        var email = $"landlord-{Guid.NewGuid():N}@example.test";

        var response = await browser.PostFormAsync("/Auth/Register", "/Auth/Register", new()
        {
            ["Email"] = email,
            ["Password"] = Password,
            ["ConfirmPassword"] = Password
        });
        response.EnsureRedirect();

        return (browser, await app.UserIdForAsync(email));
    }

    public static async Task<string> UserIdForAsync(this TestApp app, string email)
    {
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var user = await users.FindByEmailAsync(email);
        return user!.Id;
    }

    // Puts a property straight into the database, skipping the UI, to set up a test quickly
    public static async Task<Guid> AddPropertyAsync(this TestApp app, string landlordId, string nickname)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var property = new Property
        {
            Id = Guid.NewGuid(),
            LandlordId = landlordId,
            AddressLine1 = "1 Test Street",
            Town = "Edinburgh",
            Postcode = "EH1 1YZ",
            Nickname = nickname,
            CreatedAtUtc = DateTime.UtcNow
        };
        db.Properties.Add(property);
        await db.SaveChangesAsync();
        return property.Id;
    }
 // Creates an invite straight in the database and returns the raw token, like the link would carry.
// A negative expiresInDays gives an invite that has already expired.
public static async Task<string> AddInviteAsync(this TestApp app, Guid propertyId, string landlordId, int expiresInDays = 7)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var token = InviteTokens.Create();
        var now = DateTime.UtcNow;

        db.Invitations.Add(new Invitation
        {
            Id = Guid.NewGuid(),
            TokenHash = InviteTokens.Hash(token),
            Role = Roles.Tenant,
            PropertyId = propertyId,
            CreatedById = landlordId,
            CreatedAtUtc = now.AddDays(expiresInDays - 7),
            ExpiresAtUtc = now.AddDays(expiresInDays)
        });
        await db.SaveChangesAsync();
        return token;
    }

    // Fills in the accept form like a brand new visitor. The anti-forgery token comes from the
    // sign-in page, because a used or expired invite has no form to take one from.
    public static Task<HttpResponseMessage> AcceptInviteAsync(
        this HttpClient browser, string token, string email, Dictionary<string, string>? extraFields = null)
    {
        var fields = new Dictionary<string, string>
        {
            ["Token"] = token,
            ["Email"] = email,
            ["Password"] = Password,
            ["ConfirmPassword"] = Password
        };
        foreach (var (key, value) in extraFields ?? [])
            fields[key] = value;

        return browser.PostFormAsync("/Auth/Login", "/Invites/Accept", fields);
    }

    // A tenant who moved in a month ago, set up directly so tests can try ending the tenancy
    public static async Task<Guid> AddTenancyAsync(this TestApp app, Guid propertyId)
    {
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var email = $"tenant-{Guid.NewGuid():N}@example.test";
        var tenant = new IdentityUser { UserName = email, Email = email };
        await users.CreateAsync(tenant, Password);
        await users.AddToRoleAsync(tenant, Roles.Tenant);

        var tenancy = new Tenancy
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            TenantId = tenant.Id,
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-30)
        };
        db.Tenancies.Add(tenancy);
        await db.SaveChangesAsync();
        return tenancy.Id;
    }
    // A tenant living at the property, already signed in, so tests can act as them
    public static async Task<(HttpClient Browser, string UserId, Guid TenancyId)> SignInNewTenantAsync(
        this TestApp app, Guid propertyId)
    {
        var tenancyId = await app.AddTenancyAsync(propertyId);

        string email;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            var tenantId = await db.Tenancies.Where(t => t.Id == tenancyId).Select(t => t.TenantId).SingleAsync();
            email = (await users.FindByIdAsync(tenantId))!.Email!;
        }

        var browser = app.CreateBrowser();
        var signIn = await browser.PostFormAsync("/Auth/Login", "/Auth/Login", new()
        {
            ["Email"] = email,
            ["Password"] = Password
        });
        signIn.EnsureRedirect();

        return (browser, await app.UserIdForAsync(email), tenancyId);
    }

    // Ends a tenancy through the domain class, so the same rules apply as in the app
    public static async Task EndTenancyAsync(this TestApp app, Guid tenancyId, DateOnly lastDay)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenancy = await db.Tenancies.SingleAsync(t => t.Id == tenancyId);
        tenancy.End(lastDay);
        await db.SaveChangesAsync();
    }

    // An issue put straight into the database, for tests about who can see it
    public static async Task<Guid> AddIssueAsync(this TestApp app, Guid propertyId, string reportedById, string title)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var issue = Issue.Report(propertyId, reportedById, title, "Test description", IssuePriority.Normal, DateTime.UtcNow);
        db.Issues.Add(issue);
        await db.SaveChangesAsync();
        return issue.Id;
    }

    public static void EnsureRedirect(this HttpResponseMessage response) =>
        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
}