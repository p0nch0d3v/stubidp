using Bunit;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Sustainsys.Saml2.StubIdp.Components.Shared;
using Sustainsys.Saml2.StubIdp.Services;

namespace Sustainsys.Saml2.StubIdp.Tests.Components.Shared;

/// <summary>
/// bUnit tests for <see cref="AboutCard"/> (and the <see cref="MetadataLinks"/> partial it
/// hosts): the port of the legacy <c>Views/Shared/_About.cshtml</c> and
/// <c>_MetadataLink.cshtml</c>, with the links resolved through a stub URL resolver
/// (a real <see cref="StubIdpUrlResolver"/> over a stubbed <see cref="IHttpContextAccessor"/>,
/// the same pattern as the service tests).
/// </summary>
public class AboutCardTests : BunitContext
{
    private static readonly Guid TenantId = new("2273dd5a-8e86-4abc-9078-236215f06c0e");

    /// <summary>
    /// Verifies the default-route links of the about card and its metadata links partial.
    /// </summary>
    [Fact]
    public void Default_route_renders_rooted_links()
    {
        var cut = RenderAboutCard("/");

        Assert.Equal("About", cut.Find("h2").TextContent);
        AssertLink(cut, "this certificate", "/Certificate");
        AssertLink(cut, "single logout support", "/Logout");
        AssertLink(cut, "/Metadata", "/Metadata");
        AssertLink(cut, "federation metadata", "/Federation");
        AssertLink(cut, "stub idp discovery service", "/DiscoveryService");
        Assert.NotNull(cut.Find("a[href='/Metadata/BrowserFriendly']"));
        Assert.NotNull(cut.Find("a[href='/Federation/BrowserFriendly']"));
        Assert.NotNull(cut.Find("a[href='https://github.com/Sustainsys/Saml2']"));
    }

    /// <summary>
    /// Verifies that on a named-IdP route every link carries the tenant GUID segment and
    /// the metadata link text is the resolver's metadata URL path and query.
    /// </summary>
    [Fact]
    public void Named_tenant_prefixes_links_and_metadata_text()
    {
        var cut = RenderAboutCard($"/{TenantId:D}/");

        AssertLink(cut, "this certificate", $"/{TenantId:D}/Certificate");
        AssertLink(cut, "single logout support", $"/{TenantId:D}/Logout");
        AssertLink(cut, $"/{TenantId:D}/Metadata", $"/{TenantId:D}/Metadata");
        AssertLink(cut, "federation metadata", $"/{TenantId:D}/Federation");
        AssertLink(cut, "stub idp discovery service", $"/{TenantId:D}/DiscoveryService");
        Assert.NotNull(cut.Find($"a[href='/{TenantId:D}/Metadata/BrowserFriendly']"));
        Assert.NotNull(cut.Find($"a[href='/{TenantId:D}/Federation/BrowserFriendly']"));
    }

    /// <summary>
    /// Verifies the browser-friendly link texts and the warning panel carried over from
    /// the legacy partial.
    /// </summary>
    [Fact]
    public void Warning_panel_and_browser_friendly_texts_are_preserved()
    {
        var cut = RenderAboutCard("/");

        Assert.Equal("Warning", cut.Find(".panel-warning .panel-heading").TextContent.Trim());
        Assert.Contains(
            "Never trust the stub idp certificate in a production environment",
            cut.Find(".panel-warning .panel-body").TextContent);
        Assert.Equal(2, cut.FindAll("a").Count(a => a.TextContent == "browser friendly version"));
    }

    private IRenderedComponent<AboutCard> RenderAboutCard(string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost");
        context.Request.Path = path;

        Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = context });
        Services.AddScoped<StubIdpUrlResolver>();

        return Render<AboutCard>();
    }

    private static void AssertLink(IRenderedComponent<AboutCard> cut, string text, string href)
    {
        var link = cut.FindAll("a").Single(a => a.TextContent == text);
        Assert.Equal(href, link.GetAttribute("href"));
    }
}