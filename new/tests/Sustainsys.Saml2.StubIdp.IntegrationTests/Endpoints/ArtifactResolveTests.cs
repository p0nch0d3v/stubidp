using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.Tokens.Saml2;
using Sustainsys.Saml2;
using Sustainsys.Saml2.Metadata;
using Sustainsys.Saml2.Saml2P;
using Sustainsys.Saml2.WebSso;

namespace Sustainsys.Saml2.StubIdp.IntegrationTests.Endpoints;

/// <summary>
/// Integration tests for the SOAP ArtifactResolve endpoint (Task09): the default and
/// named-IdP routes resolve an artifact from the static pending-message dictionary and return
/// the embedded message inside an ArtifactResponse envelope with the legacy
/// <c>text/html; charset=utf-8</c> content type; an unknown artifact yields HTTP 500.
/// </summary>
public class ArtifactResolveTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string TenantId = "2273dd5a-8e86-4abc-9078-236215f06c0e";
    private const string RequestId = "_integration-request-id";

    private readonly HttpClient client;

    /// <summary>
    /// Initializes a new instance of the <see cref="ArtifactResolveTests"/> class.
    /// </summary>
    /// <param name="factory">The test host factory for the StubIdp application.</param>
    public ArtifactResolveTests(WebApplicationFactory<Program> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        client = factory.CreateClient();
    }

    /// <summary>
    /// Verifies that the default and named-IdP artifact routes resolve a seeded artifact and
    /// return HTTP 200 with the legacy media type and a valid ArtifactResponse envelope whose
    /// <c>InResponseTo</c> echoes the request ID and whose body embeds the resolved message XML.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/ArtifactResolve")]
    [InlineData("/{0}/ArtifactResolve")]
    public async Task ArtifactResolve_returns_the_message_as_artifact_response(string routeTemplate)
    {
        var artifact = NewArtifact();
        var message = CreateMessage();
        Saml2ArtifactBinding.PendingMessages[artifact] = message;
        try
        {
            var soap = BuildSoapRequest(Convert.ToBase64String(artifact), RequestId);

            using var response = await client.PostAsync(
                FormatRoute(routeTemplate),
                new StringContent(soap, Encoding.UTF8, "text/xml"));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
            Assert.Equal("utf-8", response.Content.Headers.ContentType!.CharSet);

            var body = await response.Content.ReadAsStringAsync();
            Assert.Contains("ArtifactResponse", body);
            Assert.Contains(message.ToXml(), body);

            var root = XDocument.Parse(body).Root!;
            var artifactResponse = root.Element(Saml2Namespaces.SoapEnvelope + "Body")!
                .Element(Saml2Namespaces.Saml2P + "ArtifactResponse")!;
            Assert.Equal(RequestId, artifactResponse.Attribute("InResponseTo")!.Value);
        }
        finally
        {
            Saml2ArtifactBinding.PendingMessages.TryRemove(artifact, out _);
        }
    }

    /// <summary>
    /// Verifies the legacy failure behavior: an artifact that is not pending yields HTTP 500.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/ArtifactResolve")]
    [InlineData("/{0}/ArtifactResolve")]
    public async Task Unknown_artifact_returns_500(string routeTemplate)
    {
        var soap = BuildSoapRequest(Convert.ToBase64String(NewArtifact()), RequestId);

        using var response = await client.PostAsync(
            FormatRoute(routeTemplate),
            new StringContent(soap, Encoding.UTF8, "text/xml"));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    private static Saml2LogoutResponse CreateMessage() =>
        new(Saml2StatusCode.Success)
        {
            InResponseTo = new Saml2Id("_integration-message-id"),
            Issuer = new EntityId("https://idp.example.com/integration"),
        };

    private static byte[] NewArtifact() =>
        Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray();

    private static string BuildSoapRequest(string artifact, string requestId) =>
        new XDocument(
            new XElement(
                Saml2Namespaces.SoapEnvelope + "Envelope",
                new XElement(
                    Saml2Namespaces.SoapEnvelope + "Body",
                    new XElement(
                        Saml2Namespaces.Saml2P + "ArtifactResolve",
                        new XAttribute("ID", requestId),
                        new XElement(Saml2Namespaces.Saml2P + "Artifact", artifact)))))
            .ToString(SaveOptions.DisableFormatting);

    private static string FormatRoute(string routeTemplate) =>
        string.Format(CultureInfo.InvariantCulture, routeTemplate, TenantId);
}
