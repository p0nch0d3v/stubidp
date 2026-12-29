using Sustainsys.Saml2.StubIdp.Models;

namespace Sustainsys.Saml2.StubIdp.Services;

/// <summary>
/// Builds the discovery service form model from the current request, the manual equivalent of
/// the legacy MVC model binding of <c>DiscoveryServiceController.Index(DiscoveryServiceModel)</c>
/// (Task13). The constructor defaults (<c>returnIDParam=entityID</c>,
/// <c>SelectedIdp</c> = the resolved metadata URL) come from
/// <see cref="DiscoveryServiceModel.Create(StubIdpUrlResolver)"/>; a request value binds only
/// when its key is present, and an empty value binds as <see langword="null"/> (the MVC
/// empty-string-to-null conversion), overriding the default.
/// </summary>
public static class DiscoveryServiceModelFactory
{
    /// <summary>
    /// Creates the model for a GET request, binding the protocol fields from the query string
    /// (the legacy GET value provider).
    /// </summary>
    /// <param name="context">The current request context.</param>
    /// <param name="urlResolver">The URL resolver supplying the selected-IdP default.</param>
    /// <returns>The bound <see cref="DiscoveryServiceModel"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> or
    /// <paramref name="urlResolver"/> is <see langword="null"/>.</exception>
    public static DiscoveryServiceModel CreateFromQuery(
        HttpContext context, StubIdpUrlResolver urlResolver)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(urlResolver);

        var model = DiscoveryServiceModel.Create(urlResolver);
        Bind(model, context.Request.Query, form: null);
        return model;
    }

    /// <summary>
    /// Creates the model for a POST request, binding the protocol fields from the posted form
    /// with the query string as fallback (the legacy MVC value-provider order: form before
    /// query string).
    /// </summary>
    /// <param name="context">The current request context.</param>
    /// <param name="form">The posted form collection.</param>
    /// <param name="urlResolver">The URL resolver supplying the selected-IdP default.</param>
    /// <returns>The bound <see cref="DiscoveryServiceModel"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/>,
    /// <paramref name="form"/> or <paramref name="urlResolver"/> is
    /// <see langword="null"/>.</exception>
    public static DiscoveryServiceModel CreateFromForm(
        HttpContext context, IFormCollection form, StubIdpUrlResolver urlResolver)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(urlResolver);

        var model = DiscoveryServiceModel.Create(urlResolver);
        Bind(model, context.Request.Query, form);
        return model;
    }

    private static void Bind(
        DiscoveryServiceModel model, IQueryCollection query, IFormCollection? form)
    {
        if (TryGetValue(query, form, "entityID", out var entityId))
        {
            model.entityID = entityId;
        }

        if (TryGetValue(query, form, "return", out var returnValue))
        {
            model.@return = returnValue;
        }

        if (TryGetValue(query, form, "returnIDParam", out var returnIdParam))
        {
            model.returnIDParam = returnIdParam;
        }

        if (TryGetValue(query, form, "SelectedIdp", out var selectedIdp))
        {
            model.SelectedIdp = selectedIdp;
        }

        if (TryGetValue(query, form, "isPassive", out var isPassive))
        {
            // MVC bound an unparseable or empty boolean as false (the model-binding error was
            // ignored by the controller, which only tested the value).
            model.isPassive = bool.TryParse(isPassive, out var parsed) && parsed;
        }
    }

    private static bool TryGetValue(
        IQueryCollection query, IFormCollection? form, string key, out string? value)
    {
        // Both collections are case-insensitive, like the MVC value providers. A present key
        // binds even when its value is empty (empty string → null); an absent key keeps the
        // constructor default.
        if (form is not null && form.ContainsKey(key))
        {
            value = NullIfEmpty(form[key]);
            return true;
        }

        if (query.ContainsKey(key))
        {
            value = NullIfEmpty(query[key]);
            return true;
        }

        value = null;
        return false;
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrEmpty(value) ? null : value;
}