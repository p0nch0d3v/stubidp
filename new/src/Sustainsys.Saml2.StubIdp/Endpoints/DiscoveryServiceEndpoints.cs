using Microsoft.AspNetCore.Http.HttpResults;
using Sustainsys.Saml2.StubIdp.Components.Pages;
using Sustainsys.Saml2.StubIdp.Models;
using Sustainsys.Saml2.StubIdp.Services;

namespace Sustainsys.Saml2.StubIdp.Endpoints;

/// <summary>
/// The discovery service redirect endpoints (Task13): <c>GET/POST /DiscoveryService</c> and
/// <c>GET/POST /{idpId:guid}/DiscoveryService</c>, the protocol half of the legacy
/// <c>DiscoveryServiceController.Index</c>. A GET with <c>isPassive=true</c> and every POST
/// redirect to the consumer-supplied <c>return</c> URL with
/// <c>returnIDParam=SelectedIdp</c> appended (302); an ordinary GET re-renders the static-SSR
/// <see cref="DiscoveryService"/> page, which owns the form.
/// </summary>
/// <remarks>
/// <para>
/// The redirect branches live here rather than in the page because the legacy redirect is a
/// raw string composition (<c>return + ("?" or "&amp;") + returnIDParam + "=" + SelectedIdp</c>)
/// that must reach the <c>Location</c> header byte-for-byte. <c>NavigationManager.NavigateTo</c>
/// during static SSR passes the URI through <c>Uri.AbsoluteUri</c>, which normalizes/encodes
/// the consumer-supplied return URL, so <see cref="Results.Redirect(string, bool, bool)"/> is
/// used instead to guarantee the exact status and <c>Location</c>. The
/// <c>BlazorDisableThrowNavigationException</c> project flag is therefore not depended on
/// (Task01 carry-over decision: it stays <c>true</c>).
/// </para>
/// <para>
/// These endpoints deliberately carry <b>no antiforgery metadata</b> (hard rule 4): the legacy
/// discovery form posted without a token and external consumers POST directly. The POST form
/// is read manually through <see cref="HttpRequest.ReadFormAsync"/>.
/// </para>
/// </remarks>
public static class DiscoveryServiceEndpoints
{
    /// <summary>
    /// Maps the discovery service endpoints: the named-IdP routes
    /// <c>GET/POST /{idpId:guid}/DiscoveryService</c> (registered first) and the default routes
    /// <c>GET/POST /DiscoveryService</c>. The GET routes bind the model from the query string
    /// and either redirect (passive) or re-render the <see cref="DiscoveryService"/> page with
    /// the bound model; the POST routes bind the posted form (query-string fallback, the legacy
    /// MVC value-provider order) and always redirect.
    /// </summary>
    /// <param name="app">The endpoint route builder to map the endpoints on.</param>
    /// <returns>The same <paramref name="app"/> instance, to allow chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is
    /// <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapDiscoveryServiceEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // The razor page endpoints for the same URLs also accept GET/POST; a lower route order
        // makes these endpoints win so the passive-GET branch can redirect with the exact
        // legacy Location and the POST branch never hits the page's antiforgery metadata
        // (hard rule 4). Ordinary GET re-renders the page component, which stays responsible
        // for the form (the Task11/Task12 RazorComponentResult pattern).
        app.MapGet("/{idpId:guid}/DiscoveryService", (
            Guid idpId,
            HttpContext context,
            StubIdpUrlResolver urlResolver) =>
            HandleGet(context, idpId, urlResolver))
            .Add(builder => ((RouteEndpointBuilder)builder).Order = -1);

        app.MapGet("/DiscoveryService", (
            HttpContext context,
            StubIdpUrlResolver urlResolver) =>
            HandleGet(context, null, urlResolver))
            .Add(builder => ((RouteEndpointBuilder)builder).Order = -1);

        // The idpId route parameter is constrained to a GUID and is not read directly: the
        // scoped StubIdpUrlResolver reflects it into the selected-IdP default from the request
        // path.
        app.MapPost("/{idpId:guid}/DiscoveryService", (
            HttpContext context,
            StubIdpUrlResolver urlResolver) =>
            HandlePostAsync(context, urlResolver))
            .Add(builder => ((RouteEndpointBuilder)builder).Order = -1);

        app.MapPost("/DiscoveryService", (
            HttpContext context,
            StubIdpUrlResolver urlResolver) =>
            HandlePostAsync(context, urlResolver))
            .Add(builder => ((RouteEndpointBuilder)builder).Order = -1);

        return app;
    }

    private static IResult HandleGet(
        HttpContext context, Guid? idpId, StubIdpUrlResolver urlResolver)
    {
        var model = DiscoveryServiceModelFactory.CreateFromQuery(context, urlResolver);

        return model.isPassive
            ? ComposeRedirect(model)
            : new RazorComponentResult<DiscoveryService>(new { IdpId = idpId, Model = model });
    }

    private static async Task<IResult> HandlePostAsync(
        HttpContext context, StubIdpUrlResolver urlResolver)
    {
        var form = context.Request.HasFormContentType
            ? await context.Request.ReadFormAsync(context.RequestAborted)
            : FormCollection.Empty;

        var model = DiscoveryServiceModelFactory.CreateFromForm(context, form, urlResolver);

        // Legacy parity: every POST redirects, regardless of model validation (the legacy
        // controller never checked ModelState).
        return ComposeRedirect(model);
    }

    /// <summary>
    /// The legacy redirect composition: <c>return + delimiter + returnIDParam + "=" +
    /// SelectedIdp</c>, where the delimiter is <c>&amp;</c> when <c>return</c> already contains
    /// a <c>?</c> and <c>?</c> otherwise. Raw concatenation — no encoding or normalization of
    /// the consumer-supplied return URL. A null <c>return</c> throws like the legacy
    /// controller (HTTP 500).
    /// </summary>
    private static IResult ComposeRedirect(DiscoveryServiceModel model)
    {
        var delimiter = model.@return!.Contains('?') ? "&" : "?";

        return Results.Redirect(
            $"{model.@return}{delimiter}{model.returnIDParam}={model.SelectedIdp}");
    }
}