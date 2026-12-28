using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc.Testing;
using Sustainsys.Saml2.Metadata;
using Sustainsys.Saml2.Saml2P;
using Sustainsys.Saml2.WebSso;

namespace Sustainsys.Saml2.StubIdp.IntegrationTests.Endpoints;

/// <summary>
/// Integration tests for the home page and the SSO protocol POST endpoints (Task11): the
/// GET page on both route shapes, Redirect- and POST-binding AuthnRequest receive pre-fill,
/// valid response emission (302 redirect / auto-post HTML) and invalid-form validation
/// re-render. SAML messages are built and decoded with the actual Sustainsys binding APIs;
/// assertions avoid the generated message IDs except where the pre-fill echoes them.
/// </summary>
public class HomeEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string TenantId = "2273dd5a-8e86-4abc-9078-236215f06c0e";
    private const string AcsUrl = "https://sp.example.com/SAML2/Acs";
    private const string SpEntityId = "https://sp.example.com";

    private readonly HttpClient client;

    /// <summary>
    /// Initializes a new instance of the <see cref="HomeEndpointTests"/> class.
    /// </summary>
    /// <param name="factory">The test host factory for the StubIdp application.</param>
    public HomeEndpointTests(WebApplicationFactory<Program> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        // Redirect-binding responses 302 to the external SP ACS URL; following it would
        // leave the test host. Inspect the Location instead.
        client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    /// <summary>
    /// Verifies that GET on both route shapes returns 200 with the assertion form page.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/")]
    [InlineData("/{0}")]
    public async Task Get_home_returns_success(string routeTemplate)
    {
        using var response = await client.GetAsync(FormatRoute(routeTemplate));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Send SAML2 Response", html);
        if (routeTemplate == "/")
        {
            Assert.Contains("SAML2 stub: be whoever you want to be", html);
        }
    }

    /// <summary>
    /// Verifies that the named-IdP GET applies the tenant configuration: the custom
    /// description replaces the default tagline.
    /// </summary>
    [Fact]
    public async Task Get_named_tenant_applies_tenant_description()
    {
        using var response = await client.GetAsync($"/{TenantId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("This is my custom IDP description", html);
        // The layout's tenant menu reflects the ambient idpId route value (Task10 fallback,
        // cascaded through Routes.razor).
        Assert.Contains($"/{TenantId}/Manage", html);
        Assert.Contains("dropdown-item", html);
    }

    /// <summary>
    /// Verifies that a GET carrying a deflated Redirect-binding SAMLRequest pre-fills
    /// InResponseTo, the request's ACS URL, RelayState and the issuer audience, and shows
    /// the pretty AuthnRequest XML.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/")]
    [InlineData("/{0}")]
    public async Task Get_with_redirect_authnrequest_prefills_form(string routeTemplate)
    {
        var route = FormatRoute(routeTemplate);
        var request = CreateAuthnRequest(new Uri($"http://localhost{route}"));
        var location = Saml2Binding.Get(Saml2BindingType.HttpRedirect).Bind(request).Location!;

        using var response = await client.GetAsync(location.PathAndQuery);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains(request.Id.Value, html);
        Assert.Contains(AcsUrl, html);
        Assert.Contains(request.RelayState, html);
        Assert.Contains(SpEntityId, html);
        Assert.Contains("AuthnRequest", html);
    }

    /// <summary>
    /// Verifies that a POST form carrying a POST-binding SAMLRequest returns 200 with the
    /// pre-filled page (InResponseTo, ACS, RelayState, issuer audience).
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/")]
    [InlineData("/{0}")]
    public async Task Post_samlrequest_returns_prefilled_page(string routeTemplate)
    {
        var route = FormatRoute(routeTemplate);
        var request = CreateAuthnRequest(new Uri($"http://localhost{route}"));
        var autoPost = Saml2Binding.Get(Saml2BindingType.HttpPost).Bind(request);
        var fields = ExtractPostBindingFields(autoPost.Content!);

        using var response = await client.PostAsync(route, new FormUrlEncodedContent(fields));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains(request.Id.Value, html);
        Assert.Contains(AcsUrl, html);
        Assert.Contains(request.RelayState, html);
        Assert.Contains(SpEntityId, html);
    }

    /// <summary>
    /// Verifies the legacy POST receive order on a named tenant: the tenant configuration is
    /// applied after the received request, so the custom description is shown.
    /// </summary>
    [Fact]
    public async Task Post_samlrequest_on_named_tenant_applies_tenant_configuration()
    {
        var request = CreateAuthnRequest(new Uri($"http://localhost/{TenantId}"));
        var autoPost = Saml2Binding.Get(Saml2BindingType.HttpPost).Bind(request);
        var fields = ExtractPostBindingFields(autoPost.Content!);

        using var response = await client.PostAsync($"/{TenantId}", new FormUrlEncodedContent(fields));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("This is my custom IDP description", await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// Verifies that a valid redirect-binding response POST returns 302 with the
    /// library-generated Location: the ACS URL carrying SAMLResponse and RelayState, whose
    /// inflated payload is a Response destined for the ACS.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/")]
    [InlineData("/{0}")]
    public async Task Valid_redirect_response_post_returns_302_with_samlresponse(string routeTemplate)
    {
        using var response = await client.PostAsync(
            FormatRoute(routeTemplate), new FormUrlEncodedContent(CreateResponseForm("HttpRedirect")));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.StartsWith(AcsUrl, location.OriginalString);
        Assert.Contains("SAMLResponse=", location.OriginalString);
        Assert.Contains("RelayState=" + Uri.EscapeDataString("relay-state"), location.OriginalString);

        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(location.Query);
        var responseXml = InflateRedirectPayload(query["SAMLResponse"]!);
        var root = XDocument.Parse(responseXml).Root!;
        Assert.Equal("Response", root.Name.LocalName);
        Assert.Equal(AcsUrl, root.Attribute("Destination")?.Value);
        Assert.Equal("id1234567890", root.Attribute("InResponseTo")?.Value);
    }

    /// <summary>
    /// Verifies that a valid POST-binding response returns the library-generated auto-post
    /// HTML whose form action is the ACS URL and whose SAMLResponse field decodes to a
    /// Response destined for the ACS.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/")]
    [InlineData("/{0}")]
    public async Task Valid_post_response_returns_autopost_html(string routeTemplate)
    {
        using var response = await client.PostAsync(
            FormatRoute(routeTemplate), new FormUrlEncodedContent(CreateResponseForm("HttpPost")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);

        // The library's auto-post HTML is not strict XML (unclosed meta tag); extract the
        // form action and the SAMLResponse field without rewriting the payload.
        var html = await response.Content.ReadAsStringAsync();
        var formAction = Regex.Match(html, "<form action=\"([^\"]+)\"").Groups[1].Value;
        Assert.Equal(AcsUrl, formAction);

        var samlResponse = ExtractPostBindingFields(html)["SAMLResponse"];
        var responseXml = Encoding.UTF8.GetString(Convert.FromBase64String(samlResponse));
        var root = XDocument.Parse(responseXml).Root!;
        Assert.Equal("Response", root.Name.LocalName);
        Assert.Equal(AcsUrl, root.Attribute("Destination")?.Value);
    }

    /// <summary>
    /// Verifies that an invalid response form (missing required NameId) returns 200 with the
    /// DataAnnotations validation text instead of emitting a response.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/")]
    [InlineData("/{0}")]
    public async Task Invalid_response_post_returns_validation_text(string routeTemplate)
    {
        var fields = CreateResponseForm("HttpPost");
        fields["AssertionModel.NameId"] = string.Empty;

        using var response = await client.PostAsync(
            FormatRoute(routeTemplate), new FormUrlEncodedContent(fields));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("The Subject NameId field is required.", html);
        Assert.Contains("Send SAML2 Response", html);
    }

    /// <summary>
    /// Verifies that a POST with no assertion fields at all re-renders the page with the
    /// configuration defaults (legacy null-model recreation) rather than failing.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/")]
    [InlineData("/{0}")]
    public async Task Empty_response_post_rerenders_defaults(string routeTemplate)
    {
        using var response = await client.PostAsync(
            FormatRoute(routeTemplate), new FormUrlEncodedContent(new Dictionary<string, string>()));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Send SAML2 Response", html);
        Assert.Contains(AcsUrl, html);
    }

    private static Saml2AuthenticationRequest CreateAuthnRequest(Uri destination) => new()
    {
        Issuer = new EntityId(SpEntityId),
        AssertionConsumerServiceUrl = new Uri(AcsUrl),
        DestinationUrl = destination,
    };

    private static Dictionary<string, string> CreateResponseForm(string responseBinding) => new()
    {
        ["AssertionModel.AssertionConsumerServiceUrl"] = AcsUrl,
        ["AssertionModel.NameId"] = "JohnDoe",
        ["AssertionModel.Audience"] = SpEntityId,
        ["AssertionModel.InResponseTo"] = "id1234567890",
        ["AssertionModel.RelayState"] = "relay-state",
        ["AssertionModel.SessionIndex"] = "42",
        ["AssertionModel.ResponseBinding"] = responseBinding,
        ["AssertionModel.AttributeStatements[0].Type"] = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role",
        ["AssertionModel.AttributeStatements[0].Value"] = "Administrator",
    };

    private static Dictionary<string, string> ExtractPostBindingFields(string autoPostHtml)
    {
        // The library's auto-post HTML is not strict XML (unclosed meta tag); read the
        // hidden inputs with a regex. The SAMLRequest input spans two lines.
        return Regex.Matches(autoPostHtml, "<input type=\"hidden\" name=\"([^\"]+)\"\\s+value=\"([^\"]*)\"\\s*/>")
            .ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value);
    }

    private static string InflateRedirectPayload(string encoded)
    {
        using var compressed = new MemoryStream(Convert.FromBase64String(encoded));
        using var deflate = new DeflateStream(compressed, CompressionMode.Decompress);
        using var reader = new StreamReader(deflate, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static string FormatRoute(string routeTemplate) =>
        routeTemplate.Replace("{0}", TenantId, StringComparison.Ordinal);
}
