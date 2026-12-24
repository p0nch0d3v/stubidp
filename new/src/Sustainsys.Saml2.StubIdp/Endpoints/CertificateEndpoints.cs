using System.Security.Cryptography.X509Certificates;
using Sustainsys.Saml2.StubIdp.Services;

namespace Sustainsys.Saml2.StubIdp.Endpoints;

/// <summary>
/// The signing certificate download endpoint. Port of the legacy <c>CertificateController</c>
/// (<c>legacy/Sustainsys.Saml2.StubIdp/Controllers/CertificateController.cs</c>): the public
/// signing certificate selected for the request host is exported as DER
/// (<see cref="X509ContentType.Cert"/>) and returned with the legacy <c>text/plain</c> media
/// type and an <c>attachment</c> content disposition carrying the legacy <c>.cer</c> file name.
/// </summary>
/// <remarks>
/// Every endpoint exists in two shapes: the default route and the named-IdP route prefixed
/// with the tenant GUID (<c>/{idpId:guid}</c>). The GUID segment is accepted for route parity
/// and does not affect the host-based certificate selection.
/// </remarks>
public static class CertificateEndpoints
{
    private const string CertificateContentType = "text/plain";

    /// <summary>
    /// Maps the certificate download endpoints: <c>GET /Certificate</c> and the named-IdP
    /// route <c>GET /{idpId:guid}/Certificate</c>.
    /// </summary>
    /// <param name="app">The endpoint route builder to map the endpoints on.</param>
    /// <returns>The same <paramref name="app"/> instance, to allow chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is
    /// <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapCertificateEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // The more-specific named-IdP route is registered before the default route. The idpId
        // route parameter is bound by the guid constraint but is not used by the endpoint: the
        // certificate is selected by request host, matching the legacy CertificateController.
        app.MapGet("/{idpId:guid}/Certificate", (Guid idpId, CertificateService certificateService, HttpContext context) =>
            CreateCertificateResult(certificateService, context));
        app.MapGet("/Certificate", (CertificateService certificateService, HttpContext context) =>
            CreateCertificateResult(certificateService, context));

        return app;
    }

    private static IResult CreateCertificateResult(CertificateService certificateService, HttpContext context)
    {
        var certificate = certificateService.GetSigningCertificate(context);
        var fileName = certificateService.GetSigningCertificateFileName(context);

        return Results.File(certificate.Export(X509ContentType.Cert), CertificateContentType, fileName);
    }
}
