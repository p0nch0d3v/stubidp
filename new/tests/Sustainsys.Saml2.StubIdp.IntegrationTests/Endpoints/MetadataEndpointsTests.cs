using System.Globalization;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml.Linq;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Sustainsys.Saml2.StubIdp.IntegrationTests.Endpoints;

/// <summary>
/// Integration tests for the metadata and federation endpoints (Task06): the eight legacy
/// routes — the default and named-IdP shapes of <c>/Metadata</c>,
/// <c>/Metadata/BrowserFriendly</c>, <c>/Federation</c> and
/// <c>/Federation/BrowserFriendly</c> — return signed metadata XML with the exact legacy
/// content types. The hosted application uses the bundled test certificates and
/// configuration provisioned for the test host.
/// </summary>
public class MetadataEndpointsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string TenantId = "2273dd5a-8e86-4abc-9078-236215f06c0e";
    private const string SamlMetadataContentType = "application/samlmetadata+xml";
    private const string BrowserFriendlyContentType = "text/xml";
    private static readonly XNamespace Md = "urn:oasis:names:tc:SAML:2.0:metadata";
    private static readonly XNamespace Ds = "http://www.w3.org/2000/09/xmldsig#";

    private readonly WebApplicationFactory<Program> factory;
    private readonly HttpClient client;

    /// <summary>
    /// Initializes a new instance of the <see cref="MetadataEndpointsTests"/> class.
    /// </summary>
    /// <param name="factory">The test host factory for the StubIdp application.</param>
    public MetadataEndpointsTests(WebApplicationFactory<Program> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        this.factory = factory;
        client = factory.CreateClient();
    }

    /// <summary>
    /// Verifies that each of the eight metadata routes returns HTTP 200 with the exact
    /// legacy content type, and that the body is well-formed XML whose enveloped
    /// <c>ds:Signature</c> references the document root through its ID attribute, uses
    /// RSA-SHA256 and carries the default test certificate provisioned for the test host.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    /// <param name="expectedContentType">The exact legacy media type of the route.</param>
    [Theory]
    [InlineData("/Metadata", SamlMetadataContentType)]
    [InlineData("/{0}/Metadata", SamlMetadataContentType)]
    [InlineData("/Metadata/BrowserFriendly", BrowserFriendlyContentType)]
    [InlineData("/{0}/Metadata/BrowserFriendly", BrowserFriendlyContentType)]
    [InlineData("/Federation", SamlMetadataContentType)]
    [InlineData("/{0}/Federation", SamlMetadataContentType)]
    [InlineData("/Federation/BrowserFriendly", BrowserFriendlyContentType)]
    [InlineData("/{0}/Federation/BrowserFriendly", BrowserFriendlyContentType)]
    public async Task Metadata_routes_return_success_with_exact_content_type_and_signed_xml(
        string routeTemplate, string expectedContentType)
    {
        using var response = await client.GetAsync(FormatRoute(routeTemplate));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expectedContentType, response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType!.CharSet);

        var root = XDocument.Parse(await response.Content.ReadAsStringAsync()).Root!;

        // The enveloped signature covers the document root through its ID attribute.
        var id = root.Attribute("ID")?.Value;
        Assert.False(string.IsNullOrEmpty(id));

        var signature = root.Element(Ds + "Signature");
        Assert.NotNull(signature);

        var signedInfo = signature!.Element(Ds + "SignedInfo")!;
        Assert.Equal("#" + id, signedInfo.Element(Ds + "Reference")!.Attribute("URI")?.Value);
        Assert.Equal(
            SignedXml.XmlDsigRSASHA256Url,
            signedInfo.Element(Ds + "SignatureMethod")!.Attribute("Algorithm")?.Value);

        Assert.Equal(
            LoadDefaultTestCertificateBase64(),
            signature.Descendants(Ds + "X509Certificate").Single().Value);
    }

    /// <summary>
    /// Verifies the IdP metadata content on the default and named routes (regular and
    /// BrowserFriendly): the entity ID is the resolved metadata URL including the tenant
    /// GUID segment on named routes, the SSO/SLO/Artifact endpoint locations carry the same
    /// segment, and the 15-minute cache duration and one-day validity are present.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Metadata")]
    [InlineData("/{0}/Metadata")]
    [InlineData("/Metadata/BrowserFriendly")]
    [InlineData("/{0}/Metadata/BrowserFriendly")]
    public async Task Idp_metadata_contains_entity_id_endpoints_and_cache_metadata(string routeTemplate)
    {
        using var response = await client.GetAsync(FormatRoute(routeTemplate));

        var root = XDocument.Parse(await response.Content.ReadAsStringAsync()).Root!;
        Assert.Equal(Md + "EntityDescriptor", root.Name);

        var prefix = NamedPrefix(routeTemplate);
        Assert.Equal($"{client.BaseAddress}{prefix}Metadata", root.Attribute("entityID")?.Value);

        Assert.Equal("PT15M", root.Attribute("cacheDuration")?.Value);
        AssertValidUntil(root.Attribute("validUntil")?.Value);

        var ssoServices = root.Descendants(Md + "SingleSignOnService").ToList();
        Assert.Equal(2, ssoServices.Count);
        Assert.All(ssoServices, e => Assert.Equal($"{client.BaseAddress}{prefix}", e.Attribute("Location")?.Value));

        var sloServices = root.Descendants(Md + "SingleLogoutService").ToList();
        Assert.Equal(2, sloServices.Count);
        Assert.All(sloServices, e => Assert.Equal($"{client.BaseAddress}{prefix}Logout", e.Attribute("Location")?.Value));

        var artifact = root.Descendants(Md + "ArtifactResolutionService").Single();
        Assert.Equal("0", artifact.Attribute("index")?.Value);
        Assert.Equal("true", artifact.Attribute("isDefault")?.Value);
        Assert.Equal($"{client.BaseAddress}{prefix}ArtifactResolve", artifact.Attribute("Location")?.Value);
    }

    /// <summary>
    /// Verifies the federation metadata content on the default and named routes (regular
    /// and BrowserFriendly): the legacy federation name, the federation's own cache
    /// metadata, and a child IdP descriptor whose entity ID reflects the tenant GUID
    /// segment without duplicating the federation's cache metadata.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Federation")]
    [InlineData("/{0}/Federation")]
    [InlineData("/Federation/BrowserFriendly")]
    [InlineData("/{0}/Federation/BrowserFriendly")]
    public async Task Federation_metadata_contains_federation_name_and_child_idp_descriptor(string routeTemplate)
    {
        using var response = await client.GetAsync(FormatRoute(routeTemplate));

        var root = XDocument.Parse(await response.Content.ReadAsStringAsync()).Root!;
        Assert.Equal(Md + "EntitiesDescriptor", root.Name);
        Assert.Equal("Sustainsys.Saml2.StubIdp Federation", root.Attribute("Name")?.Value);
        Assert.Equal("PT15M", root.Attribute("cacheDuration")?.Value);
        AssertValidUntil(root.Attribute("validUntil")?.Value);

        var prefix = NamedPrefix(routeTemplate);
        var child = root.Elements(Md + "EntityDescriptor").Single();
        Assert.Equal($"{client.BaseAddress}{prefix}Metadata", child.Attribute("entityID")?.Value);
        Assert.Null(child.Attribute("cacheDuration"));
        Assert.Null(child.Attribute("validUntil"));
        Assert.NotEmpty(child.Descendants(Md + "SingleSignOnService"));
        Assert.NotEmpty(child.Descendants(Md + "SingleLogoutService"));
        Assert.NotEmpty(child.Descendants(Md + "ArtifactResolutionService"));
    }

    private static string FormatRoute(string routeTemplate) =>
        string.Format(CultureInfo.InvariantCulture, routeTemplate, TenantId);

    private static string NamedPrefix(string routeTemplate) =>
        routeTemplate.Contains("{0}", StringComparison.Ordinal) ? TenantId + "/" : string.Empty;

    private static void AssertValidUntil(string? value)
    {
        Assert.False(string.IsNullOrEmpty(value));

        // One-day validity, asserted against a future range so the test does not depend on
        // the exact wall clock (same convention as the Task05 MetadataService tests).
        var validUntil = DateTime.Parse(
            value!,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        Assert.InRange(validUntil, DateTime.UtcNow.AddHours(23), DateTime.UtcNow.AddHours(25));
    }

    private string LoadDefaultTestCertificateBase64()
    {
        var contentRootPath = factory.Services.GetRequiredService<IWebHostEnvironment>().ContentRootPath;
        using var certificate = X509CertificateLoader.LoadCertificateFromFile(
            Path.Combine(contentRootPath, "App_Data", "stubidp.sustainsys.com.cer"));
        return Convert.ToBase64String(certificate.RawData);
    }
}