using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RepairTracker.Domain;
using RepairTracker.Web.Data;

namespace RepairTracker.Tests;

public class IssueFlowTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    // The report form's fields. Priority is a string so tests can send nonsense on purpose.
    private static Dictionary<string, string> IssueForm(Guid propertyId, string title, string priority = "Normal") => new()
    {
        ["PropertyId"] = propertyId.ToString(),
        ["Title"] = title,
        ["Description"] = "Water everywhere under the sink",
        ["Priority"] = priority
    };

    [Fact]
    public async Task Tenant_can_report_an_issue_for_their_home()
    {
        var landlord = await app.RegisterLandlordAsync();
        var home = await app.AddPropertyAsync(landlord.UserId, "Alpha Flat");
        var tenant = await app.SignInNewTenantAsync(home);

        var response = await tenant.Browser.PostFormAsync("/Issues/MyHome", "/Issues/Report",
            IssueForm(home, "Leaking sink", "Urgent"));
        response.EnsureRedirect();

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var issue = await db.Issues.AsNoTracking().SingleAsync(i => i.PropertyId == home);

        Assert.Equal("Leaking sink", issue.Title);
        Assert.Equal(tenant.UserId, issue.ReportedById);
        Assert.Equal(IssueStatus.Reported, issue.Status);
        Assert.Equal(IssuePriority.Urgent, issue.Priority);
    }

    [Fact]
    public async Task Tenant_cannot_report_for_a_property_they_dont_live_in()
    {
        var landlord = await app.RegisterLandlordAsync();
        var home = await app.AddPropertyAsync(landlord.UserId, "Alpha Flat");
        var elsewhere = await app.AddPropertyAsync(landlord.UserId, "Bravo House");
        var tenant = await app.SignInNewTenantAsync(home);

        var response = await tenant.Browser.PostFormAsync("/Issues/MyHome", "/Issues/Report",
            IssueForm(elsewhere, "Not my flat"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Issues.AnyAsync(i => i.PropertyId == elsewhere));
    }

    [Fact]
    public async Task Made_up_priority_is_a_validation_error_not_a_crash()
    {
        var landlord = await app.RegisterLandlordAsync();
        var home = await app.AddPropertyAsync(landlord.UserId, "Alpha Flat");
        var tenant = await app.SignInNewTenantAsync(home);

        var response = await tenant.Browser.PostFormAsync("/Issues/MyHome", "/Issues/Report",
            IssueForm(home, "Odd priority", "99"));

        // The form comes back with an error (200), rather than the error page (500)
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Issues.AnyAsync(i => i.PropertyId == home));
    }

    [Fact]
    public async Task Only_the_landlord_and_current_tenants_can_see_an_issue()
    {
        var alice = await app.RegisterLandlordAsync();
        var home = await app.AddPropertyAsync(alice.UserId, "Alpha Flat");
        var tenant = await app.SignInNewTenantAsync(home);
        var issueId = await app.AddIssueAsync(home, tenant.UserId, "Broken window");

        var bob = await app.RegisterLandlordAsync();
        var bobsHome = await app.AddPropertyAsync(bob.UserId, "Bravo House");
        var bobsTenant = await app.SignInNewTenantAsync(bobsHome);

        var url = $"/Issues/Details/{issueId}";
        Assert.Equal(HttpStatusCode.OK, (await alice.Browser.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await tenant.Browser.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.Browser.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bobsTenant.Browser.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Former_tenant_loses_access()
    {
        var landlord = await app.RegisterLandlordAsync();
        var home = await app.AddPropertyAsync(landlord.UserId, "Alpha Flat");
        var tenant = await app.SignInNewTenantAsync(home);
        var issueId = await app.AddIssueAsync(home, tenant.UserId, "Damp in bedroom");

        // Their last day was yesterday. Same signed-in browser - access is checked on every request,
        // so the change applies straight away without signing them out.
        await app.EndTenancyAsync(tenant.TenancyId, Today.AddDays(-1));

        Assert.Equal(HttpStatusCode.NotFound,
            (await tenant.Browser.GetAsync($"/Issues/Details/{issueId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await tenant.Browser.GetAsync($"/Issues/Report?propertyId={home}")).StatusCode);

        var myHome = await tenant.Browser.GetStringAsync("/Issues/MyHome");
        Assert.DoesNotContain("Damp in bedroom", myHome);
    }

    [Fact]
    public async Task Tenant_keeps_access_on_their_last_day()
    {
        var landlord = await app.RegisterLandlordAsync();
        var home = await app.AddPropertyAsync(landlord.UserId, "Alpha Flat");
        var tenant = await app.SignInNewTenantAsync(home);
        var issueId = await app.AddIssueAsync(home, tenant.UserId, "Loose handrail");

        await app.EndTenancyAsync(tenant.TenancyId, Today);

        Assert.Equal(HttpStatusCode.OK,
            (await tenant.Browser.GetAsync($"/Issues/Details/{issueId}")).StatusCode);
    }

    [Fact]
    public async Task Landlord_list_only_shows_their_own_issues()
    {
        var alice = await app.RegisterLandlordAsync();
        var aliceHome = await app.AddPropertyAsync(alice.UserId, "Alpha Flat");
        var aliceTenant = await app.SignInNewTenantAsync(aliceHome);
        await app.AddIssueAsync(aliceHome, aliceTenant.UserId, "Alpha tap");

        var bob = await app.RegisterLandlordAsync();
        var bobHome = await app.AddPropertyAsync(bob.UserId, "Bravo House");
        var bobTenant = await app.SignInNewTenantAsync(bobHome);
        await app.AddIssueAsync(bobHome, bobTenant.UserId, "Bravo boiler");

        var list = await alice.Browser.GetStringAsync("/Issues");
        Assert.Contains("Alpha tap", list);
        Assert.DoesNotContain("Bravo boiler", list);

        // Putting Bob's property in the URL still shows nothing of his
        var filtered = await alice.Browser.GetStringAsync($"/Issues?propertyId={bobHome}");
        Assert.DoesNotContain("Bravo boiler", filtered);
    }

    [Fact]
    public async Task Tenant_cannot_open_the_landlord_issue_list()
    {
        var landlord = await app.RegisterLandlordAsync();
        var home = await app.AddPropertyAsync(landlord.UserId, "Alpha Flat");
        var tenant = await app.SignInNewTenantAsync(home);

        var response = await tenant.Browser.GetAsync("/Issues");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/Auth/Login", response.Headers.Location!.PathAndQuery);
    }
}