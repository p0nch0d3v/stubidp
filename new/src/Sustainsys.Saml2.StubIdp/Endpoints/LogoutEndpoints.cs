using Microsoft.AspNetCore.Http.HttpResults;
using Sustainsys.Saml2.Saml2P;
using Sustainsys.Saml2.StubIdp.Components.Pages;
using Sustainsys.Saml2.StubIdp.Models;
using Sustainsys.Saml2.StubIdp.Saml;
using Sustainsys.Saml2.StubIdp.Services;
using Sustainsys.Saml2.WebSso;

namespace Sustainsys.Saml2.StubIdp.Endpoints;

/// <summary>
/// The logout protocol POST endpoints (Task12): the POST-binding receive routes
/// <c>POST /Logout</c> and <c>POST /{idpId:guid}/Logout</c>, and the emission routes
/// <c>POST /Logout/InitiateLogout</c> and <c>POST /Logout/RespondToLogoutRequest</c> (plus their
/// named-IdP GUID variants), the protocol half of the legacy <c>LogoutController</c>. The
/// receive routes re-render the static-SSR <see cref="Logout"/> page, which unbinds the message
/// from the cascaded <see cref="HttpContext"/>; each emission endpoint binds the posted form
/// model, builds the <see cref="Saml2LogoutRequest"/> /
/// <see cref="Saml2LogoutResponse"/> with the injected URL resolver and host-aware signing
/// certificate, binds it over HTTP Redirect and returns the resulting
/// <see cref="CommandResult"/> as an <see cref="IResult"/> (302 redirect).
/// </summary>
/// <remarks>
/// These endpoints deliberately carry <b>no antiforgery metadata</b> (hard rule 4): external
/// service providers POST binding messages and the static initiate/respond forms POST to them
/// without a token, and the emission response 302s to the external service provider. The
/// emission forms are read manually through <see cref="HttpRequest.ReadFormAsync"/>.
/// </remarks>
public static class LogoutEndpoints
{
    /// <summary>
    /// Maps the logout protocol POST endpoints: the POST-binding receive routes
    /// <c>POST /{idpId:guid}/Logout</c> and <c>POST /Logout</c>, and the named-IdP emission routes
    /// <c>POST /{idpId:guid}/Logout/InitiateLogout</c> and
    /// <c>POST /{idpId:guid}/Logout/RespondToLogoutRequest</c> (registered first) plus the
    /// default routes <c>POST /Logout/InitiateLogout</c> and
    /// <c>POST /Logout/RespondToLogoutRequest</c>.
    /// </summary>
    /// <param name="app">The endpoint route builder to map the endpoints on.</param>
    /// <returns>The same <paramref name="app"/> instance, to allow chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is
    /// <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapLogoutEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // POST-binding receive (legacy POST Index carrying a SAMLRequest/SAMLResponse form
        // field). The razor page endpoints for the same URLs also accept POST but carry
        // antiforgery metadata, which would reject an external SP's tokenless POST with a 400;
        // a lower route order makes these protocol endpoints win for POST while GET keeps
        // routing to the page. No antiforgery metadata is attached (hard rule 4). The page
        // itself unbinds the message from the cascaded HttpContext (ToHttpRequestDataAsync
        // reads the form), so the handler only re-renders it.
        app.MapPost("/{idpId:guid}/Logout", (Guid idpId) =>
            new RazorComponentResult<Logout>(new { IdpId = (Guid?)idpId }))
            .Add(builder => ((RouteEndpointBuilder)builder).Order = -1);

        app.MapPost("/Logout", () =>
            new RazorComponentResult<Logout>(new { IdpId = (Guid?)null }))
            .Add(builder => ((RouteEndpointBuilder)builder).Order = -1);

        // The more-specific named-IdP routes are registered before the default routes, as with
        // the other endpoint mappers. The idpId route parameter is constrained to a GUID and is
        // not read directly: the scoped StubIdpUrlResolver reflects it into the generated issuer
        // and destination URLs from the request path.
        app.MapPost("/{idpId:guid}/Logout/InitiateLogout", (
            HttpContext context,
            StubIdpUrlResolver urlResolver,
            CertificateService certificates) =>
            HandleInitiateLogoutAsync(context, urlResolver, certificates));

        app.MapPost("/Logout/InitiateLogout", (
            HttpContext context,
            StubIdpUrlResolver urlResolver,
            CertificateService certificates) =>
            HandleInitiateLogoutAsync(context, urlResolver, certificates));

        app.MapPost("/{idpId:guid}/Logout/RespondToLogoutRequest", (
            HttpContext context,
            StubIdpUrlResolver urlResolver,
            CertificateService certificates) =>
            HandleRespondToLogoutRequestAsync(context, urlResolver, certificates));

        app.MapPost("/Logout/RespondToLogoutRequest", (
            HttpContext context,
            StubIdpUrlResolver urlResolver,
            CertificateService certificates) =>
            HandleRespondToLogoutRequestAsync(context, urlResolver, certificates));

        return app;
    }

    private static async Task<IResult> HandleInitiateLogoutAsync(
        HttpContext context,
        StubIdpUrlResolver urlResolver,
        CertificateService certificates)
    {
        var form = await ReadFormAsync(context);

        var model = new InitiateLogoutModel
        {
            NameId = NullIfEmpty(form["NameId"]),
            SessionIndex = NullIfEmpty(form["SessionIndex"]),
            DestinationUrl = TryCreateUri(form["DestinationUrl"]),
        };

        var request = model.ToLogoutRequest(
            urlResolver, certificates.GetSigningCertificate(context));

        return Saml2Binding.Get(Saml2BindingType.HttpRedirect).Bind(request).ToResult();
    }

    private static async Task<IResult> HandleRespondToLogoutRequestAsync(
        HttpContext context,
        StubIdpUrlResolver urlResolver,
        CertificateService certificates)
    {
        var form = await ReadFormAsync(context);

        var model = new RespondToLogoutRequestModel
        {
            InResponseTo = NullIfEmpty(form["InResponseTo"]),
            RelayState = NullIfEmpty(form["RelayState"]),
            DestinationUrl = TryCreateUri(form["DestinationUrl"]),
        };

        var response = model.ToLogoutResponse(
            urlResolver, certificates.GetSigningCertificate(context));

        return Saml2Binding.Get(Saml2BindingType.HttpRedirect).Bind(response).ToResult();
    }

    private static async Task<IFormCollection> ReadFormAsync(HttpContext context) =>
        context.Request.HasFormContentType
            ? await context.Request.ReadFormAsync(context.RequestAborted)
            : FormCollection.Empty;

    private static Uri? TryCreateUri(string? value) =>
        !string.IsNullOrEmpty(value) && Uri.TryCreate(value, UriKind.Absolute, out var uri)
            ? uri
            : null;

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrEmpty(value) ? null : value;
}
