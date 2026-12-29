using Bunit;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Sustainsys.Saml2.StubIdp.Components.Pages;
using Sustainsys.Saml2.StubIdp.Models;
using Sustainsys.Saml2.StubIdp.Services;

namespace Sustainsys.Saml2.StubIdp.Tests.Components.Pages;

/// <summary>
/// bUnit tests for <see cref="DiscoveryService"/> (Task13): the port of
/// <c>Views/DiscoveryService/Index.cshtml</c>. The ordinary-GET form renders the protocol
/// defaults (<c>returnIDParam=entityID</c>, <c>SelectedIdp</c> = the resolved metadata URL),
/// displays the SP entity ID as text (legacy <c>Html.DisplayFor</c>) and native-POSTs to the
/// current URL; with no supplied model the page binds the fields from the query string of the
/// cascaded <see cref="HttpContext"/>. The redirect branches are covered by the integration
/// tests (they never reach the form).
/// </summary>
public class DiscoveryServiceTests : BunitContext
{
    private static readonly Guid TenantId = new("2273dd5a-8e86-4abc-9078-236215f06c0e");

    /// <summary>
    /// Verifies the default form: the protocol defaults in the returnIDParam/SelectedIdp
    /// inputs, the legacy labels, the submit button and the form posting to the current URL.
    /// </summary>
    [Fact]
    public void Default_form_renders_protocol_defaults()
    {
        var context = SetupServices("/DiscoveryService");
        var model = DiscoveryServiceModel.Create(CreateResolver(context));

        var cut = Render<DiscoveryService>(p => p.Add(x => x.Model, model));

        Assert.Contains("entityID", cut.Markup);
        Assert.Contains("Send Discovery Service Response", cut.Markup);
        Assert.Equal("entityID", cut.Find("#returnIDParam").GetAttribute("value"));
        Assert.Equal("https://localhost/Metadata", cut.Find("#SelectedIdp").GetAttribute("value"));
        Assert.True(string.IsNullOrEmpty(cut.Find("#return").GetAttribute("value")));

        var form = cut.Find("form");
        Assert.Equal("post", form.GetAttribute("method"));
        Assert.Equal("/DiscoveryService", form.GetAttribute("action"));
        Assert.Equal("Redirect back to SP", cut.Find("#submit").TextContent);

        Assert.Equal("SP Entity ID", cut.Find("label[for='entityID']").TextContent);
        Assert.Equal("Return URL to SP", cut.Find("label[for='return']").TextContent);
        Assert.Equal("Return ID Param", cut.Find("label[for='returnIDParam']").TextContent);
        Assert.Equal("Entity ID of Selected Idp", cut.Find("label[for='SelectedIdp']").TextContent);
    }

    /// <summary>
    /// Verifies that the SP entity ID is displayed as text (legacy <c>Html.DisplayFor</c>),
    /// not rendered as an editable input.
    /// </summary>
    [Fact]
    public void Entity_id_is_displayed_as_text_not_input()
    {
        var context = SetupServices("/DiscoveryService");
        var model = DiscoveryServiceModel.Create(CreateResolver(context));
        model.entityID = "https://sp.example.com";

        var cut = Render<DiscoveryService>(p => p.Add(x => x.Model, model));

        var group = cut.Find("label[for='entityID']").ParentElement!;
        Assert.Contains("https://sp.example.com", group.TextContent);
        Assert.Empty(cut.FindAll("input[name='entityID']"));
    }

    /// <summary>
    /// Verifies that on a named-IdP route the form action and the selected-IdP default carry
    /// the tenant GUID segment.
    /// </summary>
    [Fact]
    public void Named_route_roots_form_and_selected_idp_at_tenant()
    {
        var context = SetupServices($"/{TenantId:D}/DiscoveryService");
        var model = DiscoveryServiceModel.Create(CreateResolver(context));

        var cut = Render<DiscoveryService>(p => p.Add(x => x.Model, model));

        Assert.Equal($"/{TenantId:D}/DiscoveryService", cut.Find("form").GetAttribute("action"));
        Assert.Equal(
            $"https://localhost/{TenantId:D}/Metadata",
            cut.Find("#SelectedIdp").GetAttribute("value"));
    }

    /// <summary>
    /// Verifies that with no supplied model the page binds the protocol fields from the query
    /// string of the cascaded HttpContext (the legacy GET model binding), overriding the
    /// defaults only for present keys.
    /// </summary>
    [Fact]
    public void Query_string_prefills_model_when_not_supplied()
    {
        var context = SetupServices(
            "/DiscoveryService",
            "?entityID=https%3A%2F%2Fsp.example"
                + "&return=https%3A%2F%2Fsp.example%2Fdiscovery"
                + "&returnIDParam=customParam"
                + "&SelectedIdp=https%3A%2F%2Fother.example%2FMetadata");

        var cut = Render<DiscoveryService>(p => p.AddCascadingValue(context));

        Assert.Equal("https://sp.example/discovery", cut.Find("#return").GetAttribute("value"));
        Assert.Equal("customParam", cut.Find("#returnIDParam").GetAttribute("value"));
        Assert.Equal("https://other.example/Metadata", cut.Find("#SelectedIdp").GetAttribute("value"));

        var group = cut.Find("label[for='entityID']").ParentElement!;
        Assert.Contains("https://sp.example", group.TextContent);
    }

    private HttpContext SetupServices(string path, string query = "")
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost");
        context.Request.Path = path;
        context.Request.QueryString = new QueryString(query);

        Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = context });
        Services.AddScoped<StubIdpUrlResolver>();
        return context;
    }

    private static StubIdpUrlResolver CreateResolver(HttpContext context) =>
        new(new HttpContextAccessor { HttpContext = context });
}