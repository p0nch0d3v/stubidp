using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Sustainsys.Saml2.StubIdp.Components.Layout;
using Sustainsys.Saml2.StubIdp.Configuration;

namespace Sustainsys.Saml2.StubIdp.Tests.Components.Layout;

/// <summary>
/// bUnit tests for <see cref="MainLayout"/>: the port of the legacy
/// <c>Views/Shared/_Layout.cshtml</c> navbar, tenant-aware navigation, page heading and the
/// configurable Google Analytics snippet (Task10).
/// </summary>
public class MainLayoutTests : BunitContext
{
    private static readonly Guid TenantId = new("2273dd5a-8e86-4abc-9078-236215f06c0e");

    /// <summary>
    /// Verifies that without a tenant GUID the Tenant dropdown only offers "Create New":
    /// the legacy conditional Home/Manage items (the only <c>dropdown-item</c> links) are
    /// not rendered.
    /// </summary>
    [Fact]
    public void Default_route_renders_no_tenant_menu()
    {
        var cut = RenderLayout();

        Assert.DoesNotContain("dropdown-item", cut.Markup);

        var manageLinks = cut.FindAll("a")
            .Where(a => a.GetAttribute("href")?.EndsWith("/Manage", StringComparison.Ordinal) == true)
            .ToList();
        var createNew = Assert.Single(manageLinks);
        Assert.Equal("Create New", createNew.TextContent);
    }

    /// <summary>
    /// Verifies that a supplied tenant GUID renders the conditional tenant Home/Manage
    /// items on the named-IdP routes.
    /// </summary>
    [Fact]
    public void Named_tenant_renders_tenant_menu()
    {
        var cut = RenderLayout(idpId: TenantId);

        Assert.Contains($"/{TenantId:D}/Manage", cut.Markup);

        var tenantItems = cut.FindAll("a.dropdown-item");
        Assert.Equal(2, tenantItems.Count);
        Assert.Equal("Home", tenantItems[0].TextContent);
        Assert.Equal($"/{TenantId:D}/", tenantItems[0].GetAttribute("href"));
        Assert.Equal("Manage", tenantItems[1].TextContent);
        Assert.Equal($"/{TenantId:D}/Manage", tenantItems[1].GetAttribute("href"));
    }

    /// <summary>
    /// Verifies that on a named-IdP route every action link carries the tenant GUID
    /// segment (legacy ambient route values in <c>Html.ActionLink</c>).
    /// </summary>
    [Fact]
    public void Named_tenant_prefixes_all_action_links()
    {
        var cut = RenderLayout(idpId: TenantId);

        AssertLink(cut, "Single Idp", $"/{TenantId:D}/Metadata/BrowserFriendly");
        AssertLink(cut, "Federation", $"/{TenantId:D}/Federation/BrowserFriendly");
        AssertLink(cut, "Single Sign On", $"/{TenantId:D}/");
        AssertLink(cut, "Single Logout", $"/{TenantId:D}/Logout");
        AssertLink(cut, "Discovery Service", $"/{TenantId:D}/DiscoveryService");
    }

    /// <summary>
    /// Verifies the default-route link targets, including the top-level Home link which
    /// stays at the application root (legacy <c>Request.ApplicationPath</c>) even on
    /// named-IdP routes.
    /// </summary>
    [Fact]
    public void Default_route_links_are_rooted()
    {
        var cut = RenderLayout();

        AssertLink(cut, "Home", "/");
        AssertLink(cut, "Single Idp", "/Metadata/BrowserFriendly");
        AssertLink(cut, "Federation", "/Federation/BrowserFriendly");
        AssertLink(cut, "Single Sign On", "/");
        AssertLink(cut, "Single Logout", "/Logout");
        AssertLink(cut, "Discovery Service", "/DiscoveryService");
    }

    /// <summary>
    /// Verifies that the top-level Home link remains the application root on a named-IdP
    /// route (legacy <c>Request.ApplicationPath</c> does not include the GUID segment).
    /// </summary>
    [Fact]
    public void Named_tenant_keeps_top_level_home_at_root()
    {
        var cut = RenderLayout(idpId: TenantId);

        var home = cut.FindAll("a").First(a => a.TextContent == "Home");
        Assert.Equal("/", home.GetAttribute("href"));
    }

    /// <summary>
    /// Verifies that "Create New" always points at a fresh tenant GUID, distinct from the
    /// current tenant (legacy <c>Guid.NewGuid()</c>).
    /// </summary>
    [Fact]
    public void CreateNew_uses_fresh_guid()
    {
        var cut = RenderLayout(idpId: TenantId);

        var createNew = cut.FindAll("a").Single(a => a.TextContent == "Create New");
        var href = createNew.GetAttribute("href");
        Assert.NotNull(href);
        Assert.Matches("^/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/Manage$", href);
        Assert.NotEqual($"/{TenantId:D}/Manage", href);
    }

    /// <summary>
    /// Verifies that the layout picks up the tenant GUID from the cascaded route data when
    /// no explicit parameter is supplied (the running-app path: the router's layout view
    /// cascades <see cref="RouteData"/>).
    /// </summary>
    [Fact]
    public void RouteData_idpId_drives_tenant_menu()
    {
        Services.AddSingleton<IOptions<StubIdpOptions>>(Options.Create(new StubIdpOptions()));
        var routeData = new RouteData(typeof(MainLayout), new Dictionary<string, object?>
        {
            ["idpId"] = TenantId.ToString(),
        });

        var cut = Render<MainLayout>(p => p
            .AddCascadingValue(routeData)
            .Add(x => x.Body, (RenderFragment)(b => b.AddContent(0, "page body"))));

        Assert.Contains($"/{TenantId:D}/Manage", cut.Markup);
        Assert.Equal(2, cut.FindAll("a.dropdown-item").Count);
    }

    /// <summary>
    /// Verifies that a non-null title renders the page heading (legacy
    /// <c>ViewBag.Title</c>).
    /// </summary>
    [Fact]
    public void Title_renders_page_heading()
    {
        var cut = RenderLayout(title: "Single Logout");

        Assert.Equal("Single Logout", cut.Find(".page-heading").TextContent);
    }

    /// <summary>
    /// Verifies that no page heading renders without a title (legacy Home sets none).
    /// </summary>
    [Fact]
    public void No_title_renders_no_page_heading()
    {
        var cut = RenderLayout();

        Assert.Empty(cut.FindAll(".page-heading"));
    }

    /// <summary>
    /// Verifies that a page can supply the heading through the <c>page-heading</c> section
    /// outlet when no title parameter is set.
    /// </summary>
    [Fact]
    public void SectionContent_supplies_page_heading()
    {
        Services.AddSingleton<IOptions<StubIdpOptions>>(Options.Create(new StubIdpOptions()));

        var cut = Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(b =>
        {
            b.OpenComponent<SectionContent>(0);
            b.AddComponentParameter(1, nameof(SectionContent.SectionName), "page-heading");
            b.AddComponentParameter(2, nameof(SectionContent.ChildContent), (RenderFragment)(cb =>
            {
                cb.OpenElement(0, "div");
                cb.AddAttribute(1, "class", "page-heading");
                cb.AddContent(2, "Manage Idp Tenant");
                cb.CloseElement();
            }));
            b.CloseComponent();
        })));

        Assert.Equal("Manage Idp Tenant", cut.Find(".page-heading").TextContent);
    }

    /// <summary>
    /// Verifies that the legacy Google Analytics snippet renders by default.
    /// </summary>
    [Fact]
    public void GoogleAnalytics_enabled_renders_snippet()
    {
        var cut = RenderLayout();

        Assert.Contains("www.google-analytics.com/analytics.js", cut.Markup);
        Assert.Contains("UA-46788957-1", cut.Markup);
    }

    /// <summary>
    /// Verifies that the Google Analytics snippet is omitted when disabled through
    /// configuration.
    /// </summary>
    [Fact]
    public void GoogleAnalytics_disabled_omits_snippet()
    {
        var cut = RenderLayout(googleAnalyticsEnabled: false);

        Assert.DoesNotContain("google-analytics", cut.Markup);
        Assert.DoesNotContain("UA-46788957-1", cut.Markup);
    }

    /// <summary>
    /// Verifies that the layout renders the page body and the legacy navbar shell.
    /// </summary>
    [Fact]
    public void Body_and_navbar_shell_are_rendered()
    {
        var cut = RenderLayout();

        Assert.Contains("page body", cut.Markup);
        Assert.NotNull(cut.Find(".navbar-sustainsys"));
        Assert.NotNull(cut.Find("a[href='https://sustainsys.com']"));
    }

    private IRenderedComponent<MainLayout> RenderLayout(
        Guid? idpId = null, string? title = null, bool googleAnalyticsEnabled = true)
    {
        Services.AddSingleton<IOptions<StubIdpOptions>>(Options.Create(new StubIdpOptions
        {
            GoogleAnalyticsEnabled = googleAnalyticsEnabled,
        }));

        return Render<MainLayout>(p =>
        {
            p.Add(x => x.Body, (RenderFragment)(b => b.AddContent(0, "page body")));
            if (idpId is not null)
            {
                p.Add(x => x.IdpId, idpId);
            }
            if (title is not null)
            {
                p.Add(x => x.Title, title);
            }
        });
    }

    private static void AssertLink(IRenderedComponent<MainLayout> cut, string text, string href)
    {
        var link = cut.FindAll("a").Single(a => a.TextContent == text);
        Assert.Equal(href, link.GetAttribute("href"));
    }
}