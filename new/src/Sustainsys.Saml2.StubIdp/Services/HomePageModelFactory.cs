using Sustainsys.Saml2.Saml2P;
using Sustainsys.Saml2.StubIdp.Configuration;
using Sustainsys.Saml2.StubIdp.Models;
using Sustainsys.Saml2.StubIdp.Saml;
using Sustainsys.Saml2.WebSso;

namespace Sustainsys.Saml2.StubIdp.Services;

/// <summary>
/// Builds the <see cref="HomePageModel"/> of the home page, porting the model-construction
/// logic of the legacy <c>HomeController</c>
/// (<c>legacy/Sustainsys.Saml2.StubIdp/Controllers/HomeController.cs</c>):
/// <c>ReadCustomIdpConfig</c> (tenant overrides) and <c>HandleReceivedAuthnReqest</c>
/// (unbinding an incoming AuthnRequest and pre-filling the assertion form).
/// </summary>
/// <remarks>
/// The legacy GET and POST flows apply the tenant configuration in a different order relative
/// to the received AuthnRequest, and both orders are preserved here: on GET the tenant
/// configuration is applied first and the AuthnRequest overrides it; on a POST-binding receive
/// the AuthnRequest is applied first and the tenant configuration overrides it.
/// </remarks>
public static class HomePageModelFactory
{
    /// <summary>
    /// Creates the home page model for a GET request: defaults from the application options,
    /// then the tenant configuration (legacy <c>ReadCustomIdpConfig</c>), then an incoming
    /// Redirect-binding AuthnRequest from the request query string (legacy
    /// <c>HandleReceivedAuthnReqest</c>).
    /// </summary>
    /// <param name="idpId">The tenant GUID of the named-IdP route, or <see langword="null"/>
    /// on the default route.</param>
    /// <param name="httpContext">The current request.</param>
    /// <param name="options">The application options supplying the form defaults.</param>
    /// <param name="store">The tenant configuration store.</param>
    /// <param name="cancellationToken">A token to cancel the tenant configuration read.</param>
    /// <returns>The populated home page model.</returns>
    /// <exception cref="ArgumentNullException">Any argument is <see langword="null"/>.</exception>
    public static async Task<HomePageModel> CreateAsync(
        Guid? idpId,
        HttpContext httpContext,
        StubIdpOptions options,
        ITenantConfigurationStore store,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(store);

        var model = new HomePageModel
        {
            AssertionModel = AssertionModel.Create(options),
        };

        await ApplyTenantConfigurationAsync(idpId, model, store, cancellationToken);

        // GET carries no form; the query string alone decides whether an AuthnRequest arrived.
        TryApplyReceivedAuthnRequest(model, httpContext.ToHttpRequestData());

        return model;
    }

    /// <summary>
    /// Creates the home page model for a received POST-binding AuthnRequest (legacy POST
    /// <c>Index</c> with a <c>SAMLRequest</c> form field): defaults from the application
    /// options, then the unbound AuthnRequest, then — only when a request was received — the
    /// tenant configuration, in the legacy POST order.
    /// </summary>
    /// <param name="idpId">The tenant GUID of the named-IdP route, or <see langword="null"/>
    /// on the default route.</param>
    /// <param name="httpContext">The current request, whose form carries the
    /// <c>SAMLRequest</c>.</param>
    /// <param name="options">The application options supplying the form defaults.</param>
    /// <param name="store">The tenant configuration store.</param>
    /// <param name="cancellationToken">A token to cancel the form and configuration reads.</param>
    /// <returns>The populated home page model.</returns>
    /// <exception cref="ArgumentNullException">Any argument is <see langword="null"/>.</exception>
    public static async Task<HomePageModel> CreateFromReceivedRequestAsync(
        Guid? idpId,
        HttpContext httpContext,
        StubIdpOptions options,
        ITenantConfigurationStore store,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(store);

        var model = new HomePageModel
        {
            AssertionModel = AssertionModel.Create(options),
        };

        var requestData = await httpContext.ToHttpRequestDataAsync(includeForm: true, cancellationToken);
        if (TryApplyReceivedAuthnRequest(model, requestData))
        {
            await ApplyTenantConfigurationAsync(idpId, model, store, cancellationToken);
        }

        return model;
    }

    /// <summary>
    /// Applies the tenant configuration to the model (legacy <c>ReadCustomIdpConfig</c>):
    /// the tenant ACS URL and audience override the defaults, the tenant description and
    /// hide-details flag are copied, and the NameId is reset so the user picker supplies it.
    /// Nothing is applied on the default route or for an unknown tenant.
    /// </summary>
    /// <param name="idpId">The tenant GUID, or <see langword="null"/> on the default route.</param>
    /// <param name="model">The model to apply the configuration to.</param>
    /// <param name="store">The tenant configuration store.</param>
    /// <param name="cancellationToken">A token to cancel the configuration read.</param>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> or
    /// <paramref name="store"/> is <see langword="null"/>.</exception>
    public static async Task ApplyTenantConfigurationAsync(
        Guid? idpId,
        HomePageModel model,
        ITenantConfigurationStore store,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(store);

        if (!idpId.HasValue)
        {
            return;
        }

        var configuration = await store.GetConfigurationAsync(idpId.Value, cancellationToken);
        if (configuration is null)
        {
            return;
        }

        var assertion = model.AssertionModel!;
        if (!string.IsNullOrEmpty(configuration.DefaultAssertionConsumerServiceUrl))
        {
            // Override default StubIdp Acs with Acs from IdpConfiguration.
            assertion.AssertionConsumerServiceUrl = configuration.DefaultAssertionConsumerServiceUrl;
        }

        // Legacy quirk preserved verbatim: the audience override is gated on the ACS URL
        // being set, not on the audience itself (legacy copy of the condition above).
        if (!string.IsNullOrEmpty(configuration.DefaultAssertionConsumerServiceUrl))
        {
            assertion.Audience = configuration.DefaultAudience;
        }

        model.CustomDescription = configuration.IdpDescription;
        assertion.NameId = null;
        model.HideDetails = configuration.HideDetails;
    }

    /// <summary>
    /// Unbinds an incoming AuthnRequest from the request data and pre-fills the assertion
    /// model (legacy <c>HandleReceivedAuthnReqest</c>): InResponseTo, the request's ACS URL
    /// override, RelayState, the issuer as audience, and the pretty-printed AuthnRequest XML.
    /// </summary>
    /// <param name="model">The model to pre-fill.</param>
    /// <param name="requestData">The current request as SAML request data.</param>
    /// <returns><see langword="true"/> when an AuthnRequest was received and applied;
    /// <see langword="false"/> when the request carries no SAML message.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> or
    /// <paramref name="requestData"/> is <see langword="null"/>.</exception>
    public static bool TryApplyReceivedAuthnRequest(HomePageModel model, HttpRequestData requestData)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(requestData);

        var binding = Saml2Binding.Get(requestData);
        if (binding is null)
        {
            return false;
        }

        var extractedMessage = binding.Unbind(requestData, null);

        var request = new Saml2AuthenticationRequest(
            extractedMessage.Data,
            extractedMessage.RelayState);

        var assertion = model.AssertionModel!;
        assertion.InResponseTo = request.Id.Value;
        if (request.AssertionConsumerServiceUrl != null)
        {
            assertion.AssertionConsumerServiceUrl = request.AssertionConsumerServiceUrl.ToString();
        }

        assertion.RelayState = extractedMessage.RelayState;
        assertion.Audience = request.Issuer.Id;
        assertion.AuthnRequestXml = extractedMessage.Data.PrettyPrint();

        // The legacy action cleared ModelState here: what arrived is a protocol message,
        // not a bound form model, so no form validation errors apply. The Blazor port never
        // binds the protocol message to the form model, so there is nothing to clear.
        return true;
    }
}
