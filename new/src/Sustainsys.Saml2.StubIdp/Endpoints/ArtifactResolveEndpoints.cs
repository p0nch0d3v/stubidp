using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.AspNetCore.Diagnostics;
using Sustainsys.Saml2;
using Sustainsys.Saml2.StubIdp.Services;
using Sustainsys.Saml2.WebSso;

namespace Sustainsys.Saml2.StubIdp.Endpoints;

/// <summary>
/// The SOAP ArtifactResolve endpoint. Port of the legacy <c>ArtifactResolveController</c>
/// (<c>legacy/Sustainsys.Saml2.StubIdp/Controllers/ArtifactResolveController.cs</c>): the
/// incoming SOAP envelope is parsed for the Artifact and the ArtifactResolve request ID, the
/// artifact is decoded and removed from <see cref="Saml2ArtifactBinding.PendingMessages"/>, and
/// the resolved message is embedded in an ArtifactResponse envelope. Unknown or invalid
/// artifacts yield HTTP 500, matching the legacy thrown failure, and the response is returned
/// with the legacy <c>Content(...)</c> default content type <c>text/html; charset=utf-8</c>.
/// </summary>
/// <remarks>
/// Every endpoint exists in two shapes: the default route and the named-IdP route prefixed
/// with the tenant GUID (<c>/{idpId:guid}</c>). The GUID segment is accepted for route parity
/// and does not affect artifact resolution.
/// </remarks>
public static class ArtifactResolveEndpoints
{
    private const string ResponseContentType = "text/html; charset=utf-8";
    private const string LogCategory = "Sustainsys.Saml2.StubIdp.Endpoints.ArtifactResolveEndpoints";

    /// <summary>
    /// Maps the artifact resolution endpoints: <c>POST /ArtifactResolve</c> and the named-IdP
    /// route <c>POST /{idpId:guid}/ArtifactResolve</c>.
    /// </summary>
    /// <param name="app">The endpoint route builder to map the endpoints on.</param>
    /// <returns>The same <paramref name="app"/> instance, to allow chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is
    /// <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapArtifactResolveEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // The more-specific named-IdP route is registered before the default route. The idpId
        // route parameter is bound by the guid constraint but is not used by the endpoint: the
        // artifact is resolved from the static pending-message dictionary, as in the legacy
        // controller.
        app.MapPost("/{idpId:guid}/ArtifactResolve", (Guid idpId, ArtifactResponseBuilder builder, HttpContext context, ILoggerFactory loggerFactory) =>
            ResolveArtifactAsync(builder, context, loggerFactory.CreateLogger(LogCategory)));
        app.MapPost("/ArtifactResolve", (ArtifactResponseBuilder builder, HttpContext context, ILoggerFactory loggerFactory) =>
            ResolveArtifactAsync(builder, context, loggerFactory.CreateLogger(LogCategory)));

        return app;
    }

    private static async Task<IResult> ResolveArtifactAsync(
        ArtifactResponseBuilder builder,
        HttpContext context,
        ILogger logger)
    {
        var cancellationToken = context.RequestAborted;

        XDocument request;
        try
        {
            request = await XDocument.LoadAsync(context.Request.Body, LoadOptions.None, cancellationToken);
        }
        catch (XmlException ex)
        {
            logger.LogWarning(ex, "Failed to read the ArtifactResolve SOAP request body.");
            return InternalServerError(context);
        }

        var artifactResolve = request.Root?
            .Element(Saml2Namespaces.SoapEnvelope + "Body")?
            .Element(Saml2Namespaces.Saml2P + "ArtifactResolve");

        var requestId = artifactResolve?.Attribute("ID")?.Value;
        var artifact = artifactResolve?.Element(Saml2Namespaces.Saml2P + "Artifact")?.Value;

        if (requestId is null || artifact is null)
        {
            logger.LogWarning("Malformed ArtifactResolve SOAP request: missing request ID or artifact.");
            return InternalServerError(context);
        }

        byte[] binaryArtifact;
        try
        {
            binaryArtifact = Convert.FromBase64String(artifact);
        }
        catch (FormatException ex)
        {
            logger.LogWarning(ex, "Invalid artifact {Artifact} in ArtifactResolve request {RequestId}.", artifact, requestId);
            return InternalServerError(context);
        }

        if (!Saml2ArtifactBinding.PendingMessages.TryRemove(binaryArtifact, out var message))
        {
            // Legacy parity: the controller threw InvalidOperationException("Unknown artifact"),
            // which MVC surfaced as HTTP 500. The failure is logged without the message payload.
            logger.LogWarning("Unknown artifact {Artifact} in ArtifactResolve request {RequestId}.", artifact, requestId);
            return InternalServerError(context);
        }

        var envelope = builder.Create(message!, requestId);
        return Results.Content(envelope, ResponseContentType, Encoding.UTF8);
    }

    private static IResult InternalServerError(HttpContext context)
    {
        // Legacy parity: the failure surfaced as a plain 500, not an HTML status-code page. The
        // StatusCodePages middleware would otherwise re-execute this empty 500 response, so the
        // feature is disabled for this request.
        if (context.Features.Get<IStatusCodePagesFeature>() is { } statusCodePages)
        {
            statusCodePages.Enabled = false;
        }

        return Results.StatusCode(StatusCodes.Status500InternalServerError);
    }
}
