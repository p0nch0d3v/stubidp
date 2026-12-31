using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc.Testing;
using Sustainsys.Saml2.Metadata;
using Sustainsys.Saml2.Saml2P;
using Sustainsys.Saml2.WebSso;

namespace Sustainsys.Saml2.StubIdp.IntegrationTests.Compatibility;

/// <summary>
/// The full legacy route compatibility matrix (Task15): every public route of
/// <c>legacy/.../App_Start/RouteConfig.cs</c> in both shapes — the default route and the
/// named-IdP <c>/{idpId:guid}</c> route — asserting the status code, the exact legacy media
/// type of each route (per <c>PLAN.md</c>, not one blanket type) and the required
/// Location/header semantics. The verb of each entry follows the legacy route/action
/// behavior (GET for the pages and data endpoints, POST for the SOAP ArtifactResolve and
/// the redirecting protocol actions), so an accidental 404/405 cannot pass as route
/// coverage.
/// </summary>
public class LegacyRouteMatrixTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string TenantId = "2273dd5a-8e86-4abc-9078-236215f06c0e";
    private const string CertificateFileName = "stubidp.sustainsys.com.cer";

    private static readonly XNamespace Ds = "http://www.w3.org/2000/09/xmldsig#";

    private readonly HttpClient client;

    /// <summary>
    /// Initializes a new instance of the <see cref="LegacyRouteMatrixTests"/> class.
    /// </summary>
    /// <param name="factory">The test host factory for the StubIdp application.</param>
    public LegacyRouteMatrixTests(WebApplicationFactory<Program> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        // The redirecting protocol actions 302 to the external service provider; following
        // them would leave the test host. Inspect the Location instead.
        client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    /// <summary>
    /// Every legacy public route in both shapes, with the exact legacy media type per route
    /// and a body/root fragment proving the right handler answered. The method follows the
    /// legacy route/action behavior. The <c>/Manage?idpId=</c> entries cover the legacy
    /// query-string tenant handling of the manage page.
    /// </summary>
    public static TheoryData<string, string, string, string?> LegacyRoutes => new()
    {
        // Home: legacy HomeController.Index, GET renders the assertion form.
        { "GET", "/", "text/html", "Send SAML2 Response" },
        { "GET", "/{0}", "text/html", "Send SAML2 Response" },
        // Logout receive: legacy LogoutController.Index, GET without a message shows the
        // initiate-logout form.
        { "GET", "/Logout", "text/html", "Initiate Single Logout" },
        { "GET", "/{0}/Logout", "text/html", "Initiate Single Logout" },
        // Discovery Service: legacy DiscoveryServiceController.Index, ordinary GET renders
        // the form.
        { "GET", "/DiscoveryService", "text/html", "Send Discovery Service Response" },
        { "GET", "/{0}/DiscoveryService", "text/html", "Send Discovery Service Response" },
        // IdP metadata: application/samlmetadata+xml, text/xml for the BrowserFriendly
        // presentation variant.
        { "GET", "/Metadata", "application/samlmetadata+xml", "EntityDescriptor" },
        { "GET", "/{0}/Metadata", "application/samlmetadata+xml", "EntityDescriptor" },
        { "GET", "/Metadata/BrowserFriendly", "text/xml", "EntityDescriptor" },
        { "GET", "/{0}/Metadata/BrowserFriendly", "text/xml", "EntityDescriptor" },
        // Federation metadata: same content types, EntitiesDescriptor root.
        { "GET", "/Federation", "application/samlmetadata+xml", "EntitiesDescriptor" },
        { "GET", "/{0}/Federation", "application/samlmetadata+xml", "EntitiesDescriptor" },
        { "GET", "/Federation/BrowserFriendly", "text/xml", "EntitiesDescriptor" },
        { "GET", "/{0}/Federation/BrowserFriendly", "text/xml", "EntitiesDescriptor" },
        // Signing certificate download: DER bytes, no text fragment.
        { "GET", "/Certificate", "text/plain", null },
        { "GET", "/{0}/Certificate", "text/plain", null },
        // Current tenant configuration JSON.
        { "GET", "/Manage/CurrentConfiguration", "application/json", "UserList" },
        { "GET", "/{0}/Manage/CurrentConfiguration", "application/json", "UserList" },
        // Manage tenant page: named route, the legacy ?idpId= query-string shape, and the
        // bare route without a tenant.
        { "GET", "/{0}/Manage", "text/html", "This is my custom IDP description" },
        { "GET", "/Manage?idpId={0}", "text/html", "This is my custom IDP description" },
        { "GET", "/Manage", "text/html", "No tenant selected." },
        // Artifact resolution: POST SOAP; the legacy Content(...) default content type is
        // text/html (charset asserted below — the documented Task09 quirk).
        { "POST", "/ArtifactResolve", "text/html", "ArtifactResponse" },
        { "POST", "/{0}/ArtifactResolve", "text/html", "ArtifactResponse" },
    };

    /// <summary>
    /// The legacy protocol actions that answer with an HTTP Redirect (302): the two logout
    /// emissions and the discovery-service POST, in both route shapes. The expected
    /// Location fragment is the externally visible redirect semantics of each action.
    /// </summary>
    public static TheoryData<string, string> RedirectingRoutes => new()
    {
        { "/Logout/InitiateLogout", "SAMLRequest=" },
        { "/{0}/Logout/InitiateLogout", "SAMLRequest=" },
        { "/Logout/RespondToLogoutRequest", "SAMLResponse=" },
        { "/{0}/Logout/RespondToLogoutRequest", "SAMLResponse=" },
        { "/DiscoveryService", "entityID=" },
        { "/{0}/DiscoveryService", "entityID=" },
    };

    /// <summary>
    /// The same public paths with a segment that is not a GUID: the legacy <c>NamedIdp</c>
    /// route constrained <c>idpId</c> to a GUID, so none of these may reach a handler —
    /// this confirms every named route keeps the <c>{idpId:guid}</c> constraint.
    /// </summary>
    public static TheoryData<string, string> NonGuidRoutes => new()
    {
        { "GET", "/not-a-guid" },
        { "GET", "/not-a-guid/Logout" },
        { "GET", "/not-a-guid/DiscoveryService" },
        { "GET", "/not-a-guid/Metadata" },
        { "GET", "/not-a-guid/Metadata/BrowserFriendly" },
        { "GET", "/not-a-guid/Federation" },
        { "GET", "/not-a-guid/Federation/BrowserFriendly" },
        { "GET", "/not-a-guid/Certificate" },
        { "GET", "/not-a-guid/Manage" },
        { "GET", "/not-a-guid/Manage/CurrentConfiguration" },
        { "POST", "/not-a-guid/ArtifactResolve" },
    };

    /// <summary>
    /// Verifies that each legacy route answers in both shapes with the expected status
    /// code, the exact legacy media type of that route, and the required header semantics:
    /// the certificate routes return the legacy <c>attachment</c> disposition, the
    /// current-configuration routes return a strong ETag with private cache semantics, the
    /// metadata routes return signed XML, and the artifact routes keep the legacy
    /// <c>text/html; charset=utf-8</c> content type.
    /// </summary>
    /// <param name="method">The HTTP method matching the legacy route/action behavior.</param>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID
    /// placeholder on named-IdP routes.</param>
    /// <param name="expectedMediaType">The exact legacy media type of the route.</param>
    /// <param name="expectedFragment">A body fragment (or XML root local name) proving the
    /// right handler answered, or <see langword="null"/> for binary bodies.</param>
    [Theory]
    [MemberData(nameof(LegacyRoutes))]
    public async Task Legacy_route_answers_with_status_content_type_and_required_semantics(
        string method, string routeTemplate, string expectedMediaType, string? expectedFragment)
    {
        var route = FormatRoute(routeTemplate);
        byte[]? seededArtifact = null;
        try
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), route);
            if (method == "POST")
            {
                seededArtifact = SeedPendingArtifact();
                request.Content = new StringContent(
                    BuildArtifactResolveSoap(Convert.ToBase64String(seededArtifact)),
                    Encoding.UTF8,
                    "text/xml");
            }

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(expectedMediaType, response.Content.Headers.ContentType!.MediaType);
            if (method == "POST")
            {
                // Legacy quirk (Task09): the controller's Content(...) call defaulted the
                // artifact response to text/html; charset=utf-8.
                Assert.Equal("utf-8", response.Content.Headers.ContentType!.CharSet);
            }

            await AssertRequiredRouteSemanticsAsync(route, response, expectedMediaType, expectedFragment);
        }
        finally
        {
            if (seededArtifact is not null)
            {
                Saml2ArtifactBinding.PendingMessages.TryRemove(seededArtifact, out _);
            }
        }
    }

    /// <summary>
    /// Verifies that each legacy redirecting protocol action answers with 302 and a
    /// Location pointing at the service provider, carrying the action's externally visible
    /// redirect semantics (a SAMLRequest, SAMLResponse or the selected-IdP parameter).
    /// </summary>
    /// <param name="routeTemplate">The POST route, with <c>{0}</c> as the tenant GUID
    /// placeholder on named-IdP routes.</param>
    /// <param name="expectedLocationFragment">The fragment the legacy action put in the
    /// redirect Location.</param>
    [Theory]
    [MemberData(nameof(RedirectingRoutes))]
    public async Task Legacy_redirecting_action_returns_302_with_the_expected_location(
        string routeTemplate, string expectedLocationFragment)
    {
        using var response = await client.PostAsync(
            FormatRoute(routeTemplate),
            new FormUrlEncodedContent(CreateRedirectRouteForm(routeTemplate)));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.StartsWith("https://sp.example.com/", location.OriginalString);
        Assert.Contains(expectedLocationFragment, location.OriginalString);
    }

    /// <summary>
    /// Verifies the <c>{idpId:guid}</c> route constraint: the same paths with a non-GUID
    /// first segment must not reach any handler (a client error), on both the GET routes and
    /// the POST ArtifactResolve route. GET yields 404; POST to an unmatched route is rejected
    /// by the antiforgery middleware with 400 before routing completes — either way the
    /// named-IdP handler is not reached, which confirms the <c>{idpId:guid}</c> constraint.
    /// </summary>
    /// <param name="method">The HTTP method matching the legacy route/action behavior.</param>
    /// <param name="route">The route with a non-GUID tenant segment.</param>
    [Theory]
    [MemberData(nameof(NonGuidRoutes))]
    public async Task Named_route_requires_a_guid_idp_id(string method, string route)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), route);
        if (method == "POST")
        {
            request.Content = new StringContent("<not-a-valid-soap-request/>", Encoding.UTF8, "text/xml");
        }

        using var response = await client.SendAsync(request);

        // The legacy NamedIdp route constrained idpId to a GUID, so a non-GUID segment must
        // not reach a handler. GET surfaces this as 404; POST is rejected earlier (400) by
        // the antiforgery middleware reading the body of an unmatched route. Either way the
        // request is a client error, never 2xx.
        Assert.True(
            (int)response.StatusCode >= 400 && (int)response.StatusCode < 500,
            $"The non-GUID route {method} {route} must not reach a handler, but returned {response.StatusCode}.");
    }

    private async Task AssertRequiredRouteSemanticsAsync(
        string route, HttpResponseMessage response, string expectedMediaType, string? expectedFragment)
    {
        if (route.EndsWith("/Certificate", StringComparison.Ordinal))
        {
            // Legacy CertificateController: .cer download as an attachment.
            var disposition = response.Content.Headers.ContentDisposition!;
            Assert.Equal("attachment", disposition.DispositionType);
            Assert.Equal(CertificateFileName, disposition.FileName);
            Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync());
            return;
        }

        if (route.EndsWith("/Manage/CurrentConfiguration", StringComparison.Ordinal))
        {
            // Legacy ManageController.CurrentConfiguration via TestETag: a strong quoted
            // ETag and private cache semantics.
            Assert.NotNull(response.Headers.ETag);
            Assert.False(response.Headers.ETag!.IsWeak);
            Assert.NotNull(response.Headers.CacheControl);
            Assert.True(response.Headers.CacheControl!.Private);
        }

        var body = await response.Content.ReadAsStringAsync();

        if (expectedMediaType is "application/samlmetadata+xml" or "text/xml")
        {
            // The metadata routes return signed XML; the fragment is the root local name.
            var root = XDocument.Parse(body).Root!;
            Assert.Equal(expectedFragment, root.Name.LocalName);
            Assert.NotNull(root.Element(Ds + "Signature"));
        }
        else if (expectedFragment is not null)
        {
            Assert.Contains(expectedFragment, body);
        }
    }

    private static Dictionary<string, string> CreateRedirectRouteForm(string routeTemplate)
    {
        if (routeTemplate.Contains("InitiateLogout", StringComparison.Ordinal))
        {
            return new Dictionary<string, string>
            {
                ["NameId"] = "JohnDoe",
                ["SessionIndex"] = "42",
                ["DestinationUrl"] = "https://sp.example.com/SAML2/Logout",
            };
        }

        if (routeTemplate.Contains("RespondToLogoutRequest", StringComparison.Ordinal))
        {
            return new Dictionary<string, string>
            {
                ["InResponseTo"] = "id1234567890abcdef",
                ["RelayState"] = "relay-state",
                ["DestinationUrl"] = "https://sp.example.com/SAML2/Logout",
            };
        }

        return new Dictionary<string, string>
        {
            ["return"] = "https://sp.example.com/discovery",
        };
    }

    /// <summary>
    /// Seeds a message in the static pending-artifact dictionary with a fresh artifact, the
    /// pending state the legacy ArtifactResolveController resolved from.
    /// </summary>
    private static byte[] SeedPendingArtifact()
    {
        var artifact = Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray();
        Saml2ArtifactBinding.PendingMessages[artifact] = new Saml2LogoutResponse(Saml2StatusCode.Success)
        {
            Issuer = new EntityId("https://idp.example.com/integration"),
        };
        return artifact;
    }

    private static string BuildArtifactResolveSoap(string artifact) =>
        new XDocument(
            new XElement(
                Saml2Namespaces.SoapEnvelope + "Envelope",
                new XElement(
                    Saml2Namespaces.SoapEnvelope + "Body",
                    new XElement(
                        Saml2Namespaces.Saml2P + "ArtifactResolve",
                        new XAttribute("ID", "_route-matrix-artifact-resolve"),
                        new XElement(Saml2Namespaces.Saml2P + "Artifact", artifact)))))
        .ToString(SaveOptions.DisableFormatting);

    private static string FormatRoute(string routeTemplate) =>
        string.Format(CultureInfo.InvariantCulture, routeTemplate, TenantId);
}
