using Bunit;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Sustainsys.Saml2.StubIdp.Components.Logout;
using Sustainsys.Saml2.StubIdp.Models;
using Sustainsys.Saml2.StubIdp.Services;

namespace Sustainsys.Saml2.StubIdp.Tests.Components.Logout;

/// <summary>
/// bUnit tests for the three logout panels under <c>Components/Logout/</c> (Task12): the ports
/// of <c>Views/Logout/InitiateLogout.cshtml</c>, <c>RespondToLogout.cshtml</c> and
/// <c>ReceivedLogoutResponse.cshtml</c>. Each panel renders its supplied model values and roots
/// its form action / link at the request path (tenant GUID segment on named-IdP routes) via a
/// stub URL resolver, the same pattern as the <see cref="AboutCard"/> tests.
/// </summary>
public class LogoutComponentsTests : BunitContext
{
    /// <summary>
    /// Verifies that the initiate-logout form renders its NameId, session index and destination
    /// values and posts to the initiate-logout action.
    /// </summary>
    [Fact]
    public void InitiateLogoutForm_renders_supplied_values()
    {
        var model = new InitiateLogoutModel
        {
            NameId = "JohnDoe",
            SessionIndex = "42",
            DestinationUrl = new Uri("https://sp.example.com/SAML2/Logout"),
        };

        SetupServices();
        var cut = Render<InitiateLogoutForm>(p => p.Add(x => x.Model, model));

        Assert.Equal("JohnDoe", cut.Find("#NameId").GetAttribute("value"));
        Assert.Equal("42", cut.Find("#SessionIndex").GetAttribute("value"));
        Assert.Equal("https://sp.example.com/SAML2/Logout", cut.Find("#DestinationUrl").GetAttribute("value"));
        Assert.Contains("Initiate Single Logout", cut.Markup);
        Assert.Equal("/Logout/InitiateLogout", cut.Find("form").GetAttribute("action"));
    }

    /// <summary>
    /// Verifies that the respond-to-logout panel renders the InResponseTo, RelayState,
    /// destination and received request XML, and posts to the respond-to-logout action.
    /// </summary>
    [Fact]
    public void RespondToLogoutPanel_renders_supplied_values()
    {
        var model = new RespondToLogoutRequestModel
        {
            LogoutRequestXml = "<samlp:LogoutRequest ID=\"id1234567890\" />",
            InResponseTo = "id1234567890",
            RelayState = "relay-state-value",
            DestinationUrl = new Uri("https://sp.example.com/Logout"),
        };

        SetupServices();
        var cut = Render<RespondToLogoutPanel>(p => p.Add(x => x.Model, model));

        Assert.Equal("id1234567890", cut.Find("#InResponseTo").GetAttribute("value"));
        Assert.Equal("relay-state-value", cut.Find("#RelayState").GetAttribute("value"));
        Assert.Equal("https://sp.example.com/Logout", cut.Find("#DestinationUrl").GetAttribute("value"));
        Assert.Contains("LogoutRequest", cut.Find("pre.xml").TextContent);
        Assert.Contains("Respond to Single Logout Request", cut.Markup);
        Assert.Equal("/Logout/RespondToLogoutRequest", cut.Find("form").GetAttribute("action"));
    }

    /// <summary>
    /// Verifies that the received-logout-response panel renders the status and response XML and
    /// links "Logout again" back to the logout page.
    /// </summary>
    [Fact]
    public void ReceivedLogoutResponsePanel_renders_status_and_xml()
    {
        var model = new ResponseModel
        {
            Status = "urn:oasis:names:tc:SAML:2.0:status:Success",
            ResponseXml = "<samlp:LogoutResponse ID=\"id1234567890\" />",
        };

        SetupServices();
        var cut = Render<ReceivedLogoutResponsePanel>(p => p.Add(x => x.Model, model));

        Assert.Contains("urn:oasis:names:tc:SAML:2.0:status:Success", cut.Markup);
        Assert.Contains("LogoutResponse", cut.Find("pre.xml").TextContent);
        Assert.Contains("Received Single Logout Response", cut.Markup);
        Assert.Equal("/Logout", cut.Find("a").GetAttribute("href"));
    }

    private void SetupServices()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost");
        context.Request.Path = "/Logout";

        Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = context });
        Services.AddScoped<StubIdpUrlResolver>();
    }
}
