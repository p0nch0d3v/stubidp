using System.Security.Cryptography.Xml;
using System.Text;
using Sustainsys.Saml2.Metadata;
using Sustainsys.Saml2.StubIdp.Services;

namespace Sustainsys.Saml2.StubIdp.Endpoints;

/// <summary>
/// The IdP and federation metadata endpoints. Port of the legacy <c>MetadataController</c>
/// and <c>FederationController</c>
/// (<c>legacy/Sustainsys.Saml2.StubIdp/Controllers/MetadataController.cs</c> and
/// <c>FederationController.cs</c>): the descriptors built by <see cref="MetadataService"/>
/// are serialized to XML and signed with the certificate selected for the request host and
/// <see cref="SignedXml.XmlDsigRSASHA256Url"/>, the exact <c>ToXmlString</c> call the legacy
/// controller actions made.
/// </summary>
/// <remarks>
/// <para>
/// Every endpoint exists in two shapes: the default route and the named-IdP route prefixed
/// with the tenant GUID (<c>/{idpId:guid}</c>). The GUID segment is consumed by
/// <see cref="StubIdpUrlResolver"/> from the request path, so entity IDs and endpoint
/// locations generated on named routes contain that same GUID segment.
/// </para>
/// <para>
/// The BrowserFriendly variants control presentation only: they return the same signed
/// metadata with the content type <c>text/xml</c> instead of
/// <c>application/samlmetadata+xml</c>, so browsers render the XML instead of treating it as
/// a download.
/// </para>
/// </remarks>
public static class MetadataEndpoints
{
    private const string SamlMetadataContentType = "application/samlmetadata+xml";
    private const string BrowserFriendlyContentType = "text/xml";

    /// <summary>
    /// Maps the metadata and federation endpoints: <c>GET /Metadata</c>,
    /// <c>GET /Metadata/BrowserFriendly</c>, <c>GET /Federation</c> and
    /// <c>GET /Federation/BrowserFriendly</c>, each also under the named-IdP route prefix
    /// <c>/{idpId:guid}</c>.
    /// </summary>
    /// <param name="app">The endpoint route builder to map the endpoints on.</param>
    /// <returns>The same <paramref name="app"/> instance, to allow chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is
    /// <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapMetadataEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // The more-specific named-IdP routes are registered before the default routes. The
        // idpId route parameter is bound by the guid constraint; the URL resolver reflects
        // the raw GUID path segment into the generated entity IDs and endpoint locations.
        app.MapGet("/{idpId:guid}/Metadata", (Guid idpId, MetadataService metadataService, CertificateService certificateService, HttpContext context) =>
            CreateMetadataResult(metadataService.CreateIdpMetadata(), certificateService, context, SamlMetadataContentType));
        app.MapGet("/{idpId:guid}/Metadata/BrowserFriendly", (Guid idpId, MetadataService metadataService, CertificateService certificateService, HttpContext context) =>
            CreateMetadataResult(metadataService.CreateIdpMetadata(), certificateService, context, BrowserFriendlyContentType));
        app.MapGet("/{idpId:guid}/Federation", (Guid idpId, MetadataService metadataService, CertificateService certificateService, HttpContext context) =>
            CreateMetadataResult(metadataService.CreateFederationMetadata(), certificateService, context, SamlMetadataContentType));
        app.MapGet("/{idpId:guid}/Federation/BrowserFriendly", (Guid idpId, MetadataService metadataService, CertificateService certificateService, HttpContext context) =>
            CreateMetadataResult(metadataService.CreateFederationMetadata(), certificateService, context, BrowserFriendlyContentType));

        app.MapGet("/Metadata", (MetadataService metadataService, CertificateService certificateService, HttpContext context) =>
            CreateMetadataResult(metadataService.CreateIdpMetadata(), certificateService, context, SamlMetadataContentType));
        app.MapGet("/Metadata/BrowserFriendly", (MetadataService metadataService, CertificateService certificateService, HttpContext context) =>
            CreateMetadataResult(metadataService.CreateIdpMetadata(), certificateService, context, BrowserFriendlyContentType));
        app.MapGet("/Federation", (MetadataService metadataService, CertificateService certificateService, HttpContext context) =>
            CreateMetadataResult(metadataService.CreateFederationMetadata(), certificateService, context, SamlMetadataContentType));
        app.MapGet("/Federation/BrowserFriendly", (MetadataService metadataService, CertificateService certificateService, HttpContext context) =>
            CreateMetadataResult(metadataService.CreateFederationMetadata(), certificateService, context, BrowserFriendlyContentType));

        return app;
    }

    private static IResult CreateMetadataResult(
        MetadataBase metadata,
        CertificateService certificateService,
        HttpContext context,
        string contentType) =>
        Results.Text(
            metadata.ToXmlString(
                certificateService.GetSigningCertificate(context),
                SignedXml.XmlDsigRSASHA256Url),
            contentType,
            Encoding.UTF8);
}