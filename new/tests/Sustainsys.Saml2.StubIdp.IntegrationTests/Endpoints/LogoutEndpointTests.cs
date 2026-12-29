using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Tokens.Saml2;
using Sustainsys.Saml2.Metadata;
using Sustainsys.Saml2.Saml2P;
using Sustainsys.Saml2.WebSso;

namespace Sustainsys.Saml2.StubIdp.IntegrationTests.Endpoints;

/// <summary>
/// Integration tests for the logout flow (Task12): the static-SSR receive page on both route
/// shapes (redirect-binding LogoutRequest → respond panel, LogoutResponse → received panel,
/// and POST-binding message forms served by the minimal-API receive routes), the two
/// protocol-emission POST endpoints (302 with <c>SAMLRequest</c> /
/// <c>SAMLResponse</c> + <c>RelayState</c> in <c>Location</c>), and the legacy unknown-message
/// failure (500). Messages are built and encoded with the actual Sustainsys binding APIs.
/// </summary>
public class LogoutEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string TenantId = "2273dd5a-8e86-4abc-9078-236215f06c0e";
    private const string SpEntityId = "https://sp.example.com";
    private const string SpLogoutUrl = "https://sp.example.com/SAML2/Logout";
    private const string SuccessStatus = "urn:oasis:names:tc:SAML:2.0:status:Success";

    private readonly HttpClient client;

    /// <summary>
    /// Initializes a new instance of the <see cref="LogoutEndpointTests"/> class.
    /// </summary>
    /// <param name="factory">The test host factory for the StubIdp application.</param>
    public LogoutEndpointTests(WebApplicationFactory<Program> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        // Redirect-binding emissions 302 to the external SP logout URL; following them would
        // leave the test host. Inspect the Location instead.
        client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    /// <summary>
    /// Verifies that GET on both route shapes with no message returns 200 with the
    /// initiate-logout form.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Logout")]
    [InlineData("/{0}/Logout")]
    public async Task Get_logout_returns_initiate_form(string routeTemplate)
    {
        using var response = await client.GetAsync(FormatRoute(routeTemplate));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Initiate Single Logout", html);
        Assert.Contains("Single Logout", html);
    }

    /// <summary>
    /// Verifies that a redirect-binding LogoutRequest received on both route shapes displays
    /// the request's InResponseTo and the resolved response destination (issuer + "/Logout").
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Logout")]
    [InlineData("/{0}/Logout")]
    public async Task Get_with_logout_request_displays_in_response_to(string routeTemplate)
    {
        var route = FormatRoute(routeTemplate);
        var request = CreateLogoutRequest(new Uri($"http://localhost{route}"));
        var location = Saml2Binding.Get(Saml2BindingType.HttpRedirect).Bind(request).Location!;

        using var response = await client.GetAsync(location.PathAndQuery);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Respond to Single Logout Request", html);
        Assert.Contains(request.Id.Value, html);
        Assert.Contains($"{SpEntityId}/Logout", html);
    }

    /// <summary>
    /// Verifies that a redirect-binding LogoutRequest <b>without</b> a RelayState parameter
    /// (a common real-world SP shape) still renders the respond panel on both route shapes.
    /// The URL is rebuilt with only <c>SAMLRequest</c> because the NuGet binding always appends
    /// a RelayState (generating a random one when null), which would mask this receive path.
    /// Regression guard: reading <c>Request.Form</c> on a GET without a form content type
    /// threw <see cref="InvalidOperationException"/> and produced a 500.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Logout")]
    [InlineData("/{0}/Logout")]
    public async Task Get_with_logout_request_without_relay_state_displays_respond_panel(string routeTemplate)
    {
        var route = FormatRoute(routeTemplate);
        var request = CreateLogoutRequest(new Uri($"http://localhost{route}"));
        var location = Saml2Binding.Get(Saml2BindingType.HttpRedirect).Bind(request).Location!;
        var samlRequest = QueryHelpers.ParseQuery(location.Query)["SAMLRequest"].ToString();

        using var response = await client.GetAsync(
            $"{route}?SAMLRequest={Uri.EscapeDataString(samlRequest)}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Respond to Single Logout Request", html);
        Assert.Contains(request.Id.Value, html);
    }

    /// <summary>
    /// Verifies that a redirect-binding LogoutResponse received on both route shapes displays
    /// the success status.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Logout")]
    [InlineData("/{0}/Logout")]
    public async Task Get_with_logout_response_displays_success_status(string routeTemplate)
    {
        var route = FormatRoute(routeTemplate);
        var responseMessage = CreateLogoutResponse(new Uri($"http://localhost{route}"));
        var location = Saml2Binding.Get(Saml2BindingType.HttpRedirect).Bind(responseMessage).Location!;

        using var response = await client.GetAsync(location.PathAndQuery);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Received Single Logout Response", html);
        Assert.Contains(SuccessStatus, html);
    }

    /// <summary>
    /// Verifies that POST InitiateLogout on both route shapes returns 302 with a
    /// <c>SAMLRequest</c> in the Location.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Logout/InitiateLogout")]
    [InlineData("/{0}/Logout/InitiateLogout")]
    public async Task Post_initiate_logout_returns_302_with_samlrequest(string routeTemplate)
    {
        var form = new Dictionary<string, string>
        {
            ["NameId"] = "JohnDoe",
            ["SessionIndex"] = "42",
            ["DestinationUrl"] = SpLogoutUrl,
        };

        using var response = await client.PostAsync(
            FormatRoute(routeTemplate), new FormUrlEncodedContent(form));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Contains("SAMLRequest=", response.Headers.Location!.OriginalString);
    }

    /// <summary>
    /// Verifies that POST RespondToLogoutRequest on both route shapes returns 302 with
    /// <c>SAMLResponse</c> and <c>RelayState</c> in the Location.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Logout/RespondToLogoutRequest")]
    [InlineData("/{0}/Logout/RespondToLogoutRequest")]
    public async Task Post_respond_to_logout_request_returns_302_with_samlresponse_and_relaystate(string routeTemplate)
    {
        var form = new Dictionary<string, string>
        {
            ["InResponseTo"] = "id1234567890abcdef",
            ["RelayState"] = "relay-state",
            ["DestinationUrl"] = SpLogoutUrl,
        };

        using var response = await client.PostAsync(
            FormatRoute(routeTemplate), new FormUrlEncodedContent(form));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.Contains("SAMLResponse=", location);
        Assert.Contains("RelayState=" + Uri.EscapeDataString("relay-state"), location);
    }

    /// <summary>
    /// Verifies the legacy failure behavior: a valid SAML message that is neither a
    /// LogoutRequest nor a LogoutResponse yields HTTP 500.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Logout")]
    [InlineData("/{0}/Logout")]
    public async Task Unknown_message_returns_500(string routeTemplate)
    {
        var route = FormatRoute(routeTemplate);
        var authnRequest = new Saml2AuthenticationRequest
        {
            Issuer = new EntityId(SpEntityId),
            AssertionConsumerServiceUrl = new Uri(SpLogoutUrl),
            DestinationUrl = new Uri($"http://localhost{route}"),
        };
        var location = Saml2Binding.Get(Saml2BindingType.HttpRedirect).Bind(authnRequest).Location!;

        using var response = await client.GetAsync(location.PathAndQuery);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    /// <summary>
    /// Verifies that a POST-binding LogoutRequest (a <c>SAMLRequest</c> form field, the shape
    /// external SPs POST) renders the respond panel on both route shapes instead of being
    /// rejected by antiforgery, and echoes the form RelayState. Regression guard for the
    /// antiforgery 400 on the razor page POST endpoint.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Logout")]
    [InlineData("/{0}/Logout")]
    public async Task Post_binding_logout_request_displays_respond_panel(string routeTemplate)
    {
        var route = FormatRoute(routeTemplate);
        var request = CreateLogoutRequest(new Uri($"http://localhost{route}"));
        var form = CreatePostBindingForm(request, "SAMLRequest");
        form["RelayState"] = "post-binding-relay";

        using var response = await client.PostAsync(route, new FormUrlEncodedContent(form));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Respond to Single Logout Request", html);
        Assert.Contains(request.Id.Value, html);
        Assert.Contains("post-binding-relay", html);
    }

    /// <summary>
    /// Verifies that a POST-binding LogoutResponse (a <c>SAMLResponse</c> form field) renders
    /// the received-response panel with the success status on both route shapes.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Logout")]
    [InlineData("/{0}/Logout")]
    public async Task Post_binding_logout_response_displays_success_status(string routeTemplate)
    {
        var route = FormatRoute(routeTemplate);
        var responseMessage = CreateLogoutResponse(new Uri($"http://localhost{route}"));
        var form = CreatePostBindingForm(responseMessage, "SAMLResponse");

        using var response = await client.PostAsync(route, new FormUrlEncodedContent(form));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Received Single Logout Response", html);
        Assert.Contains(SuccessStatus, html);
    }

    /// <summary>
    /// Verifies the legacy POST Index parity: a POST with no SAML message renders the
    /// initiate-logout form (the legacy action accepted POST without a message), rather than
    /// an antiforgery 400.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Logout")]
    [InlineData("/{0}/Logout")]
    public async Task Post_without_saml_message_returns_initiate_form(string routeTemplate)
    {
        using var response = await client.PostAsync(
            FormatRoute(routeTemplate),
            new FormUrlEncodedContent(new Dictionary<string, string> { ["foo"] = "bar" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Initiate Single Logout", html);
    }

    /// <summary>
    /// Builds the form fields of a POST-binding message by extracting the library-serialized
    /// base64 payload from the auto-post HTML the POST binding emits (no hand re-encoding).
    /// </summary>
    private static Dictionary<string, string> CreatePostBindingForm(
        ISaml2Message message, string messageName)
    {
        var result = Saml2Binding.Get(Saml2BindingType.HttpPost).Bind(message);
        var match = Regex.Match(
            result.Content!, $@"name=""{messageName}""[^>]*value=""([^""]+)""");

        Assert.True(match.Success, $"The POST binding HTML has no {messageName} field.");
        return new Dictionary<string, string> { [messageName] = match.Groups[1].Value };
    }

    private static Saml2LogoutRequest CreateLogoutRequest(Uri destination) => new()
    {
        Issuer = new EntityId(SpEntityId),
        DestinationUrl = destination,
        NameId = new Saml2NameIdentifier("JohnDoe"),
        SessionIndex = "42",
    };

    private static Saml2LogoutResponse CreateLogoutResponse(Uri destination) =>
        new(Saml2StatusCode.Success)
        {
            Issuer = new EntityId(SpEntityId),
            DestinationUrl = destination,
            InResponseTo = new Saml2Id("_integration-logout-response-id"),
        };

    private static string FormatRoute(string routeTemplate) =>
        routeTemplate.Replace("{0}", TenantId, StringComparison.Ordinal);
}
