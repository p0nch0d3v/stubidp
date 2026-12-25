using System.Text;
using Microsoft.AspNetCore.Http.Features;
using Sustainsys.Saml2.StubIdp.Services;

namespace Sustainsys.Saml2.StubIdp.Endpoints;

/// <summary>
/// The current-configuration JSON endpoint. Port of the legacy
/// <c>ManageController.CurrentConfiguration</c> action
/// (<c>legacy/Sustainsys.Saml2.StubIdp/Controllers/ManageController.cs</c>) together with
/// <c>BaseController.TestETag</c>: the tenant's exact JSON is returned as
/// <c>application/json</c> with a quoted ETag and private cache semantics, an exactly
/// matching <c>If-None-Match</c> request header yields 304 without a body, and a missing
/// tenant configuration yields 500. The legacy <c>[Compress]</c> filter is replaced by the
/// ASP.NET Core Response Compression middleware registered in <c>Program.cs</c>.
/// </summary>
/// <remarks>
/// Every endpoint exists in two shapes: the default route and the named-IdP route prefixed
/// with the tenant GUID (<c>/{idpId:guid}</c>). The default route uses the legacy default
/// tenant GUID, like the legacy action's <c>idpId.GetValueOrDefault(defaultIdpGuid)</c>.
/// </remarks>
public static class CurrentConfigurationEndpoints
{
    private const string JsonContentType = "application/json";
    private const string NoConfigurationReasonPhrase = "Internal server error, no IDP configured";

    /// <summary>
    /// Maps the current-configuration endpoints: <c>GET /Manage/CurrentConfiguration</c> and
    /// the named-IdP route <c>GET /{idpId:guid}/Manage/CurrentConfiguration</c>.
    /// </summary>
    /// <param name="app">The endpoint route builder to map the endpoints on.</param>
    /// <returns>The same <paramref name="app"/> instance, to allow chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is
    /// <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapCurrentConfigurationEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // The more-specific named-IdP route is registered before the default route. The
        // default route resolves the legacy default tenant GUID, matching the legacy
        // CurrentConfiguration(Guid? idpId) action's GetValueOrDefault(defaultIdpGuid).
        app.MapGet("/{idpId:guid}/Manage/CurrentConfiguration", (Guid idpId, ITenantConfigurationStore store, HttpContext context) =>
            CreateCurrentConfigurationResult(idpId, store, context));
        app.MapGet("/Manage/CurrentConfiguration", (ITenantConfigurationStore store, HttpContext context) =>
            CreateCurrentConfigurationResult(store.DefaultTenantId, store, context));

        return app;
    }

    private static async Task<IResult> CreateCurrentConfigurationResult(
        Guid idpId, ITenantConfigurationStore store, HttpContext context)
    {
        var configuration = await store.GetConfigurationAsync(idpId, context.RequestAborted);
        if (configuration is null)
        {
            // Legacy parity: HttpStatusCodeResult(500, "Internal server error, no IDP configured").
            // The message was the HTTP status description (reason phrase); ASP.NET Core exposes
            // it through IHttpResponseFeature. TestServer propagates it to the client, while
            // Kestrel always sends the standard reason phrase for the status code.
            context.Features.GetRequiredFeature<IHttpResponseFeature>().ReasonPhrase = NoConfigurationReasonPhrase;
            return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }

        // One quoted ETag value for both the response header and the If-None-Match comparison.
        // The legacy TestETag compared the raw header strings for exact equality; the same
        // exact equality is kept here against the quoted (HTTP-valid) form of the store's
        // uppercase MD5 ETag. StringValues splits comma-separated lists, so a list containing
        // the quoted ETag also matches.
        var quotedETag = "\"" + configuration.ETag + "\"";
        if (context.Request.Headers.IfNoneMatch.Any(value => value == quotedETag))
        {
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        context.Response.Headers.ETag = quotedETag;
        context.Response.Headers.CacheControl = "private";
        return Results.Text(configuration.JsonData, JsonContentType, Encoding.UTF8);
    }
}