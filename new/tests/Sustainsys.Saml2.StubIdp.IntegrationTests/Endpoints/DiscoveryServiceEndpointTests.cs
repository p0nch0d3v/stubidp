using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;

namespace Sustainsys.Saml2.StubIdp.IntegrationTests.Endpoints;

/// <summary>
/// Integration tests for the discovery service (Task13): the ordinary-GET form on both route
/// shapes, the passive-GET and POST redirect branches (302) with the exact legacy raw-string
/// <c>Location</c> composition — <c>?</c> versus <c>&amp;</c> delimiter, no encoding or
/// normalization of the consumer-supplied return URL — and the protocol defaults
/// (<c>returnIDParam=entityID</c>, <c>SelectedIdp</c> = the resolved metadata URL, tenant GUID
/// segment on named routes).
/// </summary>
public class DiscoveryServiceEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string TenantId = "2273dd5a-8e86-4abc-9078-236215f06c0e";

    private readonly HttpClient client;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscoveryServiceEndpointTests"/> class.
    /// </summary>
    /// <param name="factory">The test host factory for the StubIdp application.</param>
    public DiscoveryServiceEndpointTests(WebApplicationFactory<Program> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        // The redirect branches 302 to the external SP return URL; following them would leave
        // the test host. Inspect the Location instead.
        client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    /// <summary>
    /// Verifies that an ordinary GET on both route shapes returns 200 with the discovery form
    /// and the protocol defaults (returnIDParam=entityID, SelectedIdp=metadata URL).
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/DiscoveryService")]
    [InlineData("/{0}/DiscoveryService")]
    public async Task Get_discovery_service_returns_form(string routeTemplate)
    {
        using var response = await client.GetAsync(FormatRoute(routeTemplate));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Send Discovery Service Response", html);
        Assert.Contains("name=\"return\"", html);
        Assert.Contains("name=\"returnIDParam\"", html);
        Assert.Contains("name=\"SelectedIdp\"", html);
        Assert.Contains("value=\"entityID\"", html);
        Assert.Contains("Redirect back to SP", html);

        var prefix = NamedPrefix(routeTemplate);
        Assert.Contains($"value=\"{client.BaseAddress}{prefix}Metadata\"", html);
        Assert.Contains($"action=\"/{prefix}DiscoveryService\"", html);
    }

    /// <summary>
    /// Verifies that a passive GET on both route shapes returns 302 to the return URL with
    /// <c>?entityID=</c> and the resolved metadata URL (the task's exact query shape), asserted
    /// both as the raw Location string and as the decoded parameter value.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/DiscoveryService")]
    [InlineData("/{0}/DiscoveryService")]
    public async Task Get_passive_redirects_with_question_mark_delimiter(string routeTemplate)
    {
        var route = FormatRoute(routeTemplate);

        using var response = await client.GetAsync(
            $"{route}?isPassive=true&return=https%3A%2F%2Fsp.example%2Fdiscovery");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.Contains("?entityID=", location.OriginalString);

        var metadataUrl = $"{client.BaseAddress}{NamedPrefix(routeTemplate)}Metadata";
        Assert.Equal($"https://sp.example/discovery?entityID={metadataUrl}", location.OriginalString);
        Assert.Equal(metadataUrl, QueryHelpers.ParseQuery(location.Query)["entityID"].ToString());
    }

    /// <summary>
    /// Verifies that a passive GET whose return URL already contains a query appends
    /// <c>&amp;entityID=</c> rather than a second <c>?</c>, on both route shapes.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/DiscoveryService")]
    [InlineData("/{0}/DiscoveryService")]
    public async Task Get_passive_with_query_in_return_uses_ampersand(string routeTemplate)
    {
        var route = FormatRoute(routeTemplate);

        using var response = await client.GetAsync(
            $"{route}?isPassive=true&return=https%3A%2F%2Fsp.example%2Fdiscovery%3Fsession%3Dabc");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.Contains("&entityID=", location);
        Assert.Equal(
            $"https://sp.example/discovery?session=abc&entityID={client.BaseAddress}{NamedPrefix(routeTemplate)}Metadata",
            location);
    }

    /// <summary>
    /// Verifies that a passive GET honors a consumer-supplied returnIDParam and SelectedIdp
    /// verbatim in the composed Location.
    /// </summary>
    [Fact]
    public async Task Get_passive_honors_custom_return_id_param_and_selected_idp()
    {
        using var response = await client.GetAsync(
            "/DiscoveryService?isPassive=true"
                + "&return=https%3A%2F%2Fsp.example%2Fdiscovery"
                + "&returnIDParam=selectedIdp"
                + "&SelectedIdp=https%3A%2F%2Fother.example%2FMetadata");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(
            "https://sp.example/discovery?selectedIdp=https://other.example/Metadata",
            response.Headers.Location!.OriginalString);
    }

    /// <summary>
    /// Verifies that a non-passive GET renders the form instead of redirecting.
    /// </summary>
    [Fact]
    public async Task Get_non_passive_returns_form()
    {
        using var response = await client.GetAsync(
            "/DiscoveryService?isPassive=false&return=https%3A%2F%2Fsp.example%2Fdiscovery");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Send Discovery Service Response", html);
        Assert.Contains("value=\"https://sp.example/discovery\"", html);
    }

    /// <summary>
    /// Verifies that POST on both route shapes returns 302 with the composed Location
    /// (explicit form values, <c>?</c> delimiter).
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/DiscoveryService")]
    [InlineData("/{0}/DiscoveryService")]
    public async Task Post_redirects_on_both_routes(string routeTemplate)
    {
        var metadataUrl = $"{client.BaseAddress}{NamedPrefix(routeTemplate)}Metadata";
        var form = new Dictionary<string, string>
        {
            ["entityID"] = "https://sp.example",
            ["return"] = "https://sp.example/discovery",
            ["returnIDParam"] = "entityID",
            ["SelectedIdp"] = metadataUrl,
        };

        using var response = await client.PostAsync(
            FormatRoute(routeTemplate), new FormUrlEncodedContent(form));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(
            $"https://sp.example/discovery?entityID={metadataUrl}",
            response.Headers.Location!.OriginalString);
    }

    /// <summary>
    /// Verifies that POST with only a return URL applies the protocol defaults
    /// (returnIDParam=entityID, SelectedIdp=resolved metadata URL including the tenant GUID on
    /// named routes) and uses <c>&amp;entityID=</c> when the return URL already has a query.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/DiscoveryService")]
    [InlineData("/{0}/DiscoveryService")]
    public async Task Post_with_query_in_return_uses_ampersand_and_defaults(string routeTemplate)
    {
        var form = new Dictionary<string, string>
        {
            ["return"] = "https://sp.example/discovery?session=abc",
        };

        using var response = await client.PostAsync(
            FormatRoute(routeTemplate), new FormUrlEncodedContent(form));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.Contains("&entityID=", location);
        Assert.Equal(
            $"https://sp.example/discovery?session=abc&entityID={client.BaseAddress}{NamedPrefix(routeTemplate)}Metadata",
            location);
    }

    /// <summary>
    /// Verifies the legacy MVC value-provider order on POST: a form value wins over a
    /// query-string value of the same name.
    /// </summary>
    [Fact]
    public async Task Post_form_value_wins_over_query()
    {
        var form = new Dictionary<string, string>
        {
            ["return"] = "https://form.example/discovery",
        };

        using var response = await client.PostAsync(
            "/DiscoveryService?return=https%3A%2F%2Fquery.example%2Fdiscovery",
            new FormUrlEncodedContent(form));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(
            $"https://form.example/discovery?entityID={client.BaseAddress}Metadata",
            response.Headers.Location!.OriginalString);
    }

    /// <summary>
    /// Verifies that the passive GET preserves the consumer-supplied return URL byte-for-byte:
    /// an uppercase host and a percent-encoded unreserved character (%7E) must not be
    /// normalized/decoded away (the regression guard against Uri-based redirect composition).
    /// </summary>
    [Fact]
    public async Task Get_passive_preserves_raw_return_url()
    {
        using var response = await client.GetAsync(
            "/DiscoveryService?isPassive=true&return=https%3A%2F%2FSP.example%2Fdiscovery%3Fx%3D%257E");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(
            $"https://SP.example/discovery?x=%7E&entityID={client.BaseAddress}Metadata",
            response.Headers.Location!.OriginalString);
    }

    /// <summary>
    /// Verifies that POST preserves the consumer-supplied return URL byte-for-byte as well.
    /// </summary>
    [Fact]
    public async Task Post_preserves_raw_return_url()
    {
        var form = new Dictionary<string, string>
        {
            ["return"] = "https://SP.example/discovery?x=%7E",
        };

        using var response = await client.PostAsync(
            "/DiscoveryService", new FormUrlEncodedContent(form));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(
            $"https://SP.example/discovery?x=%7E&entityID={client.BaseAddress}Metadata",
            response.Headers.Location!.OriginalString);
    }

    private static string FormatRoute(string routeTemplate) =>
        string.Format(CultureInfo.InvariantCulture, routeTemplate, TenantId);

    private static string NamedPrefix(string routeTemplate) =>
        routeTemplate.Contains("{0}", StringComparison.Ordinal) ? TenantId + "/" : string.Empty;
}