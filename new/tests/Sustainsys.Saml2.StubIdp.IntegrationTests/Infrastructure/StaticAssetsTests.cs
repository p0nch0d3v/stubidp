using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Sustainsys.Saml2.StubIdp.IntegrationTests.Infrastructure;

/// <summary>
/// Tests that the Task10 static assets are served from <c>wwwroot</c> at the exact public
/// paths with the appropriate content types, and that the host document references them in
/// the deterministic order (normalize.css → site.css → site.js).
/// </summary>
public class StaticAssetsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient client;

    /// <summary>
    /// Initializes a new instance of the <see cref="StaticAssetsTests"/> class.
    /// </summary>
    /// <param name="factory">The test host factory for the StubIdp application.</param>
    public StaticAssetsTests(WebApplicationFactory<Program> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        client = factory.CreateClient();
    }

    /// <summary>
    /// Verifies that each static asset returns HTTP 200 with the expected content type.
    /// </summary>
    /// <param name="path">The public asset path.</param>
    /// <param name="expectedContentType">The expected response media type.</param>
    [Theory]
    [InlineData("/css/site.css", "text/css")]
    [InlineData("/lib/normalize/normalize.css", "text/css")]
    [InlineData("/js/site.js", "text/javascript")]
    [InlineData("/Sustainsys.png", "image/png")]
    public async Task Static_asset_is_served_with_expected_content_type(string path, string expectedContentType)
    {
        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expectedContentType, response.Content.Headers.ContentType!.MediaType);
    }

    /// <summary>
    /// Verifies that the home page host document references normalize.css before site.css
    /// before site.js and renders the ported navbar.
    /// </summary>
    [Fact]
    public async Task Host_document_references_assets_in_deterministic_order()
    {
        var html = await client.GetStringAsync("/");

        var normalize = html.IndexOf("/lib/normalize/normalize.css", StringComparison.Ordinal);
        var siteCss = html.IndexOf("/css/site.css", StringComparison.Ordinal);
        var siteJs = html.IndexOf("/js/site.js", StringComparison.Ordinal);

        Assert.True(normalize >= 0, "normalize.css is referenced");
        Assert.True(siteCss > normalize, "site.css is referenced after normalize.css");
        Assert.True(siteJs > siteCss, "site.js is referenced after site.css");
        Assert.Contains("navbar-sustainsys", html);
    }
}