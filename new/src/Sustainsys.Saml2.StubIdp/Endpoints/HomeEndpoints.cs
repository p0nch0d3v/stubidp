using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using Sustainsys.Saml2.StubIdp.Components.Pages;
using Sustainsys.Saml2.StubIdp.Configuration;
using Sustainsys.Saml2.StubIdp.Models;
using Sustainsys.Saml2.StubIdp.Saml;
using Sustainsys.Saml2.StubIdp.Services;
using Sustainsys.Saml2.WebSso;

namespace Sustainsys.Saml2.StubIdp.Endpoints;

/// <summary>
/// The SSO protocol POST endpoints of the home page (Task11): <c>POST /</c> and
/// <c>POST /{idpId:guid}</c>, the non-circuit half of the legacy <c>HomeController.Index</c>
/// POST action. A form carrying <c>SAMLRequest</c> is a POST-binding AuthnRequest receive and
/// re-renders the pre-filled home page; any other form is the assertion response form, bound
/// and validated server-side, and either emits the bound SAML response (302 redirect or
/// auto-post HTML) or re-renders the home page with the validation errors.
/// </summary>
/// <remarks>
/// <para>
/// These endpoints deliberately carry <b>no antiforgery metadata</b>: external service
/// providers POST SAML protocol messages directly to them and cannot supply an antiforgery
/// token (hard rule 4). The form is read manually through <see cref="HttpRequest.ReadFormAsync"/>;
/// the antiforgery middleware only validates endpoints that opt in.
/// </para>
/// <para>
/// Interactive (circuit) submissions of the assertion form are handled by the
/// <c>AssertionForm</c> island instead; this endpoint serves non-circuit clients and protocol
/// receives.
/// </para>
/// </remarks>
public static class HomeEndpoints
{
    private static readonly Regex AttributeFieldRegex = new(
        @"^AssertionModel\.AttributeStatements\[(\d+)\]\.(Type|Value)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Maps the SSO POST endpoints: <c>POST /{idpId:guid}</c> (named-IdP route, registered
    /// first) and <c>POST /</c> (default route).
    /// </summary>
    /// <param name="app">The endpoint route builder to map the endpoints on.</param>
    /// <returns>The same <paramref name="app"/> instance, to allow chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is
    /// <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapHomeEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // The razor page endpoints for the same URLs also accept POST (static-SSR form
        // handling); a lower route order makes these protocol endpoints win for POST while
        // GET keeps routing to the page. No antiforgery metadata is attached (hard rule 4).
        app.MapPost("/{idpId:guid}", (
            Guid idpId,
            HttpContext context,
            ITenantConfigurationStore store,
            IOptions<StubIdpOptions> options,
            StubIdpUrlResolver urlResolver,
            CertificateService certificates) =>
            HandleExternalSamlPostAsync(context, idpId, store, options.Value, urlResolver, certificates))
            .Add(builder => ((RouteEndpointBuilder)builder).Order = -1);

        app.MapPost("/", (
            HttpContext context,
            ITenantConfigurationStore store,
            IOptions<StubIdpOptions> options,
            StubIdpUrlResolver urlResolver,
            CertificateService certificates) =>
            HandleExternalSamlPostAsync(context, null, store, options.Value, urlResolver, certificates))
            .Add(builder => ((RouteEndpointBuilder)builder).Order = -1);

        return app;
    }

    private static async Task<IResult> HandleExternalSamlPostAsync(
        HttpContext context,
        Guid? idpId,
        ITenantConfigurationStore store,
        StubIdpOptions options,
        StubIdpUrlResolver urlResolver,
        CertificateService certificates)
    {
        var form = context.Request.HasFormContentType
            ? await context.Request.ReadFormAsync(context.RequestAborted)
            : FormCollection.Empty;

        if (form.ContainsKey("SAMLRequest"))
        {
            // POST-binding AuthnRequest receive (legacy POST Index with a SAMLRequest form
            // field): pre-fill from the message, then apply the tenant configuration in the
            // legacy POST order, and re-render the home page.
            var receivedModel = await HomePageModelFactory.CreateFromReceivedRequestAsync(
                idpId, context, options, store, context.RequestAborted);

            return new RazorComponentResult<Home>(new { IdpId = idpId, Model = receivedModel });
        }

        var model = BindFormModel(form);
        var validationErrors = ValidateModel(model, form);

        if (validationErrors.Count == 0)
        {
            var response = model.AssertionModel!.ToSaml2Response(
                urlResolver, certificates.GetSigningCertificate(context));

            return Saml2Binding.Get(model.AssertionModel.ResponseBinding)
                .Bind(response)
                .ToResult();
        }

        // Legacy invalid-POST parity: recreate the assertion model from the configuration
        // when binding produced none, and re-render with the errors. No AuthnRequest is
        // present in this branch, so the tenant configuration is not re-applied (the legacy
        // action only applied it after a successful receive).
        model.AssertionModel ??= AssertionModel.Create(options);

        return new RazorComponentResult<Home>(new
        {
            IdpId = idpId,
            Model = model,
            ValidationErrors = validationErrors,
        });
    }

    /// <summary>
    /// Binds the legacy MVC form field names (<c>AssertionModel.NameId</c>,
    /// <c>AssertionModel.AttributeStatements[0].Type</c>, …) to the home page model, the
    /// manual equivalent of the legacy MVC model binding.
    /// </summary>
    private static HomePageModel BindFormModel(IFormCollection form)
    {
        var model = new HomePageModel();

        if (form.TryGetValue("CustomDescription", out var customDescription))
        {
            model.CustomDescription = NullIfEmpty(customDescription);
        }

        if (form.TryGetValue("HideDetails", out var hideDetails)
            && bool.TryParse(hideDetails, out var hideDetailsValue))
        {
            model.HideDetails = hideDetailsValue;
        }

        if (!form.Keys.Any(key => key.StartsWith("AssertionModel.", StringComparison.Ordinal)))
        {
            return model;
        }

        var assertion = new AssertionModel
        {
            AssertionConsumerServiceUrl = NullIfEmpty(form["AssertionModel.AssertionConsumerServiceUrl"]),
            RelayState = NullIfEmpty(form["AssertionModel.RelayState"]),
            NameId = NullIfEmpty(form["AssertionModel.NameId"]),
            Audience = NullIfEmpty(form["AssertionModel.Audience"]),
            InResponseTo = NullIfEmpty(form["AssertionModel.InResponseTo"]),
            AuthnRequestXml = NullIfEmpty(form["AssertionModel.AuthnRequestXml"]),
            SessionIndex = NullIfEmpty(form["AssertionModel.SessionIndex"]),
        };

        if (form.TryGetValue("AssertionModel.ResponseBinding", out var responseBinding)
            && Enum.TryParse<Saml2BindingType>(responseBinding, ignoreCase: true, out var binding))
        {
            assertion.ResponseBinding = binding;
        }

        // Attribute rows bind through their indexed field names; the legacy Index hidden
        // field only told the MVC binder which indices exist, scanning the keys directly
        // yields the same rows.
        var rows = new SortedDictionary<int, AttributeStatementModel>();
        foreach (var key in form.Keys)
        {
            var match = AttributeFieldRegex.Match(key);
            if (!match.Success)
            {
                continue;
            }

            var index = int.Parse(match.Groups[1].Value);
            if (!rows.TryGetValue(index, out var row))
            {
                row = new AttributeStatementModel();
                rows[index] = row;
            }

            var value = NullIfEmpty(form[key]);
            if (match.Groups[2].Value == "Type")
            {
                row.Type = value;
            }
            else
            {
                row.Value = value;
            }
        }

        if (rows.Count > 0)
        {
            assertion.AttributeStatements = rows.Values.ToList();
        }

        model.AssertionModel = assertion;
        return model;
    }

    /// <summary>
    /// Validates the bound model with its DataAnnotations (the server-side half of the legacy
    /// <c>ModelState.IsValid</c>), returning the errors keyed by the legacy MVC field names.
    /// </summary>
    private static Dictionary<string, string[]> ValidateModel(HomePageModel model, IFormCollection form)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        if (model.AssertionModel is null)
        {
            // HomePageModel.AssertionModel carries [Required].
            errors["AssertionModel"] = new List<string> { "The AssertionModel field is required." };
            return errors.ToDictionary(entry => entry.Key, entry => entry.Value.ToArray(), StringComparer.Ordinal);
        }

        var assertion = model.AssertionModel;

        var results = new List<ValidationResult>();
        Validator.TryValidateObject(
            assertion, new ValidationContext(assertion), results, validateAllProperties: true);
        AddResults(errors, "AssertionModel.", results);

        if (assertion.AttributeStatements != null)
        {
            var index = 0;
            foreach (var row in assertion.AttributeStatements)
            {
                var rowResults = new List<ValidationResult>();
                Validator.TryValidateObject(
                    row, new ValidationContext(row), rowResults, validateAllProperties: true);
                AddResults(errors, $"AssertionModel.AttributeStatements[{index}].", rowResults);
                index++;
            }
        }

        // An unparseable binding value was a MVC model-binding error; it blocks the submit
        // even though the form has no validation message slot for the radio group.
        if (form.TryGetValue("AssertionModel.ResponseBinding", out var responseBinding)
            && !Enum.TryParse<Saml2BindingType>(responseBinding, ignoreCase: true, out _))
        {
            AddError(errors, "AssertionModel.ResponseBinding",
                $"The value '{responseBinding}' is not valid for ResponseBinding.");
        }

        return errors.ToDictionary(entry => entry.Key, entry => entry.Value.ToArray(), StringComparer.Ordinal);
    }

    private static void AddResults(
        Dictionary<string, List<string>> errors, string prefix, List<ValidationResult> results)
    {
        foreach (var result in results)
        {
            var members = result.MemberNames.Any() ? result.MemberNames : new[] { string.Empty };
            foreach (var member in members)
            {
                AddError(errors, prefix + member, result.ErrorMessage ?? string.Empty);
            }
        }
    }

    private static void AddError(Dictionary<string, List<string>> errors, string key, string message)
    {
        if (!errors.TryGetValue(key, out var messages))
        {
            messages = new List<string>();
            errors[key] = messages;
        }

        messages.Add(message);
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrEmpty(value) ? null : value;
}
