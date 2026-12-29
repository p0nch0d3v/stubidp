using Microsoft.AspNetCore.Http;
using Sustainsys.Saml2.StubIdp.Services;

namespace Sustainsys.Saml2.StubIdp.Tests.Services;

/// <summary>
/// Tests for <see cref="DiscoveryServiceModelFactory"/> (Task13): the manual equivalent of the
/// legacy MVC model binding of <c>DiscoveryServiceController.Index</c> — constructor defaults,
/// query-string binding on GET, form-before-query binding on POST, the MVC empty-string-to-null
/// conversion and boolean parsing.
/// </summary>
public class DiscoveryServiceModelFactoryTests
{
    private const string TenantId = "2273dd5a-8e86-4abc-9078-236215f06c0e";

    /// <summary>
    /// Verifies that an empty query string keeps the protocol defaults:
    /// <c>returnIDParam=entityID</c> and <c>SelectedIdp</c> = the resolved metadata URL.
    /// </summary>
    [Fact]
    public void Empty_query_keeps_protocol_defaults()
    {
        var (context, resolver) = CreateRequest();

        var model = DiscoveryServiceModelFactory.CreateFromQuery(context, resolver);

        Assert.Equal("entityID", model.returnIDParam);
        Assert.Equal("https://localhost/Metadata", model.SelectedIdp);
        Assert.False(model.isPassive);
        Assert.Null(model.@return);
        Assert.Null(model.entityID);
    }

    /// <summary>
    /// Verifies that on a named-IdP route the selected-IdP default carries the tenant GUID
    /// segment (the resolver reflects it into the metadata URL).
    /// </summary>
    [Fact]
    public void Named_route_default_selected_idp_carries_tenant()
    {
        var (context, resolver) = CreateRequest(path: $"/{TenantId}/DiscoveryService");

        var model = DiscoveryServiceModelFactory.CreateFromQuery(context, resolver);

        Assert.Equal($"https://localhost/{TenantId}/Metadata", model.SelectedIdp);
    }

    /// <summary>
    /// Verifies that every protocol field binds from the query string.
    /// </summary>
    [Fact]
    public void Query_binds_all_protocol_fields()
    {
        var (context, resolver) = CreateRequest(
            query: "?entityID=https%3A%2F%2Fsp.example"
                + "&return=https%3A%2F%2Fsp.example%2Fdiscovery"
                + "&returnIDParam=customParam"
                + "&SelectedIdp=https%3A%2F%2Fother.example%2FMetadata"
                + "&isPassive=true");

        var model = DiscoveryServiceModelFactory.CreateFromQuery(context, resolver);

        Assert.Equal("https://sp.example", model.entityID);
        Assert.Equal("https://sp.example/discovery", model.@return);
        Assert.Equal("customParam", model.returnIDParam);
        Assert.Equal("https://other.example/Metadata", model.SelectedIdp);
        Assert.True(model.isPassive);
    }

    /// <summary>
    /// Verifies the MVC empty-string-to-null conversion: a present but empty value binds as
    /// null, overriding the constructor default (an absent key keeps it).
    /// </summary>
    [Fact]
    public void Empty_query_value_binds_null_overriding_default()
    {
        var (context, resolver) = CreateRequest(query: "?returnIDParam=&SelectedIdp=");

        var model = DiscoveryServiceModelFactory.CreateFromQuery(context, resolver);

        Assert.Null(model.returnIDParam);
        Assert.Null(model.SelectedIdp);
    }

    /// <summary>
    /// Verifies the boolean binding: only a parseable true activates the passive branch;
    /// false, unparseable and empty values stay false (the legacy controller ignored the
    /// model-binding error and only tested the value).
    /// </summary>
    /// <param name="rawValue">The raw <c>isPassive</c> query value.</param>
    /// <param name="expected">The expected bound value.</param>
    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    [InlineData("yes", false)]
    [InlineData("", false)]
    public void IsPassive_binds_as_boolean(string rawValue, bool expected)
    {
        var (context, resolver) = CreateRequest(query: $"?isPassive={rawValue}");

        var model = DiscoveryServiceModelFactory.CreateFromQuery(context, resolver);

        Assert.Equal(expected, model.isPassive);
    }

    /// <summary>
    /// Verifies the legacy MVC value-provider order on POST: form values win over query-string
    /// values, and the query string fills fields absent from the form.
    /// </summary>
    [Fact]
    public void Form_binds_and_wins_over_query()
    {
        var (context, resolver) = CreateRequest(
            query: "?return=https%3A%2F%2Fquery.example%2Fdiscovery&returnIDParam=fromQuery");
        var form = new FormCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>
        {
            ["return"] = "https://form.example/discovery",
            ["SelectedIdp"] = "https://form.example/Metadata",
        });

        var model = DiscoveryServiceModelFactory.CreateFromForm(context, form, resolver);

        Assert.Equal("https://form.example/discovery", model.@return);
        Assert.Equal("fromQuery", model.returnIDParam);
        Assert.Equal("https://form.example/Metadata", model.SelectedIdp);
    }

    /// <summary>
    /// Verifies the empty-string-to-null conversion on form values as well.
    /// </summary>
    [Fact]
    public void Empty_form_value_binds_null_overriding_default()
    {
        var (context, resolver) = CreateRequest();
        var form = new FormCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>
        {
            ["returnIDParam"] = string.Empty,
        });

        var model = DiscoveryServiceModelFactory.CreateFromForm(context, form, resolver);

        Assert.Null(model.returnIDParam);
        Assert.Equal("https://localhost/Metadata", model.SelectedIdp);
    }

    /// <summary>
    /// Verifies the null-parameter validation of <see cref="DiscoveryServiceModelFactory.CreateFromQuery"/>.
    /// </summary>
    [Fact]
    public void CreateFromQuery_rejects_null_arguments()
    {
        var (context, resolver) = CreateRequest();

        Assert.Throws<ArgumentNullException>(() => DiscoveryServiceModelFactory.CreateFromQuery(null!, resolver));
        Assert.Throws<ArgumentNullException>(() => DiscoveryServiceModelFactory.CreateFromQuery(context, null!));
    }

    /// <summary>
    /// Verifies the null-parameter validation of <see cref="DiscoveryServiceModelFactory.CreateFromForm"/>.
    /// </summary>
    [Fact]
    public void CreateFromForm_rejects_null_arguments()
    {
        var (context, resolver) = CreateRequest();
        var form = FormCollection.Empty;

        Assert.Throws<ArgumentNullException>(() => DiscoveryServiceModelFactory.CreateFromForm(null!, form, resolver));
        Assert.Throws<ArgumentNullException>(() => DiscoveryServiceModelFactory.CreateFromForm(context, null!, resolver));
        Assert.Throws<ArgumentNullException>(() => DiscoveryServiceModelFactory.CreateFromForm(context, form, null!));
    }

    private static (HttpContext Context, StubIdpUrlResolver Resolver) CreateRequest(
        string path = "/DiscoveryService", string query = "")
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost");
        context.Request.Path = path;
        context.Request.QueryString = new QueryString(query);

        var resolver = new StubIdpUrlResolver(new HttpContextAccessor { HttpContext = context });
        return (context, resolver);
    }
}