using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Sustainsys.Saml2.StubIdp.Components.Shared;
using Sustainsys.Saml2.StubIdp.Configuration;
using Sustainsys.Saml2.StubIdp.Models;
using Sustainsys.Saml2.StubIdp.Services;

namespace Sustainsys.Saml2.StubIdp.Tests.Components.Shared;

/// <summary>
/// bUnit tests for <see cref="AssertionForm"/> (Task11): the interactive island port of the
/// legacy assertion form (<c>Views/Home/Index.cshtml</c> + <c>Scripts/ViewIndex.js</c>) —
/// pre-filled fields, dynamic attribute rows, the tenant user picker, DataAnnotations
/// validation blocking invalid submits, and the hide-details behavior.
/// </summary>
public class AssertionFormTests : BunitContext
{
    private const string DefaultAcsUrl = "https://sp.example.com/SAML2/Acs";

    /// <summary>
    /// Initializes a new instance of the <see cref="AssertionFormTests"/> class with loose
    /// JS interop: the island's cookie/show-details helpers are no-ops unless a test plans
    /// them explicitly.
    /// </summary>
    public AssertionFormTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    /// <summary>
    /// Verifies that the form renders the option defaults: the configured ACS URL and
    /// NameId, and the legacy session index constant 42.
    /// </summary>
    [Fact]
    public void Default_model_renders_prefilled_fields()
    {
        var cut = RenderForm(CreateModel());

        Assert.Equal(DefaultAcsUrl, cut.Find("#AssertionModel_AssertionConsumerServiceUrl").GetAttribute("value"));
        Assert.Equal("JohnDoe", cut.Find("#AssertionModel_NameId").GetAttribute("value"));
        Assert.Equal("42", cut.Find("#AssertionModel_SessionIndex").GetAttribute("value"));
        Assert.Contains("Send response via", cut.Markup);
        Assert.Contains("Http POST Binding", cut.Markup);
        Assert.Contains("Artifact Binding over Http Redirect", cut.Markup);
    }

    /// <summary>
    /// Verifies that a model pre-filled from a received AuthnRequest renders InResponseTo,
    /// the ACS override, RelayState, the issuer audience and the pretty AuthnRequest XML.
    /// </summary>
    [Fact]
    public void Prefilled_protocol_values_are_rendered()
    {
        var model = CreateModel();
        model.AssertionModel!.InResponseTo = "id1234567890";
        model.AssertionModel.AssertionConsumerServiceUrl = "https://sp.example.com/custom/Acs";
        model.AssertionModel.RelayState = "relay-state-value";
        model.AssertionModel.Audience = "https://sp.example.com";
        model.AssertionModel.AuthnRequestXml = "<samlp:AuthnRequest ID=\"id1234567890\" />";

        var cut = RenderForm(model);

        Assert.Equal("id1234567890", cut.Find("#AssertionModel_InResponseTo").GetAttribute("value"));
        Assert.Equal("https://sp.example.com/custom/Acs", cut.Find("#AssertionModel_AssertionConsumerServiceUrl").GetAttribute("value"));
        Assert.Equal("relay-state-value", cut.Find("#AssertionModel_RelayState").GetAttribute("value"));
        Assert.Equal("https://sp.example.com", cut.Find("#AssertionModel_Audience").GetAttribute("value"));
        Assert.Contains("AuthnRequest", cut.Find("pre.xml").TextContent);
    }

    /// <summary>
    /// Verifies the dynamic attribute statement rows: the add button appends a row and each
    /// row's remove button removes it (legacy ICanHaz/mustache replacement).
    /// </summary>
    [Fact]
    public void Attribute_rows_can_be_added_and_removed()
    {
        var cut = RenderForm(CreateModel());

        Assert.Empty(cut.FindAll(".attribute-row"));

        cut.Find("#add-attribute").Click();
        cut.Find("#add-attribute").Click();
        Assert.Equal(2, cut.FindAll(".attribute-row").Count);

        cut.FindAll(".remove-attribute")[0].Click();
        Assert.Single(cut.FindAll(".attribute-row"));
    }

    /// <summary>
    /// Verifies that selecting a tenant user fills the NameId and replaces the attribute
    /// rows with the user's attributes, and shows the user description (legacy select2
    /// change handler).
    /// </summary>
    [Fact]
    public void Selecting_a_user_fills_nameid_and_attributes()
    {
        var cut = RenderForm(CreateModel(), users: CreateUsers());

        cut.Find("#userList").Change("AdminAlmighty");

        Assert.Equal("AdminAlmighty", cut.Find("#AssertionModel_NameId").GetAttribute("value"));
        Assert.Contains("Admin with super powers", cut.Find("#userDescription").TextContent);

        var rows = cut.FindAll(".attribute-row");
        Assert.Equal(3, rows.Count);
        Assert.Contains("Administrator", cut.Markup);
        Assert.Contains("SpecialPowers", cut.Markup);
        Assert.Contains("All of them", cut.Markup);
    }

    /// <summary>
    /// Verifies that selecting the empty placeholder clears the NameId and the attribute
    /// rows (legacy change handler with no matching user).
    /// </summary>
    [Fact]
    public void Selecting_the_placeholder_clears_nameid_and_attributes()
    {
        var cut = RenderForm(CreateModel(), users: CreateUsers());

        cut.Find("#userList").Change("AdminAlmighty");
        cut.Find("#userList").Change("");

        Assert.Equal(string.Empty, cut.Find("#AssertionModel_NameId").GetAttribute("value"));
        Assert.Empty(cut.FindAll(".attribute-row"));
    }

    /// <summary>
    /// Verifies that DataAnnotations validation blocks an invalid submit: the required
    /// NameId and ACS messages render and the submit handler (remember-user cookie JS
    /// interop) never runs.
    /// </summary>
    [Fact]
    public void Validation_prevents_invalid_submit()
    {
        var model = CreateModel();
        model.AssertionModel!.NameId = null;
        model.AssertionModel.AssertionConsumerServiceUrl = null;

        var rememberUser = JSInterop.SetupVoid("stubIdp.rememberUser", _ => true);

        var cut = RenderForm(model);
        cut.Find("#submit").Click();

        Assert.Contains("The Subject NameId field is required.", cut.Markup);
        Assert.Contains("The Assertion Consumer Service Url field is required.", cut.Markup);
        Assert.Empty(rememberUser.Invocations);
    }

    /// <summary>
    /// Verifies that server-side validation errors supplied as a parameter render without a
    /// submit (the invalid non-circuit POST re-render path), including attribute row errors,
    /// and force the details visible.
    /// </summary>
    [Fact]
    public void Server_side_validation_errors_render_without_submit()
    {
        var model = CreateModel();
        model.AssertionModel!.AttributeStatements = new List<AttributeStatementModel>
        {
            new() { Type = null, Value = null },
        };

        var errors = new Dictionary<string, string[]>
        {
            ["AssertionModel.NameId"] = new[] { "The Subject NameId field is required." },
            ["AssertionModel.AttributeStatements[0].Type"] = new[] { "The Type field is required." },
            ["AssertionModel.AttributeStatements[0].Value"] = new[] { "The Value field is required." },
        };

        var cut = RenderForm(model, hideDetails: true, validationErrors: errors);

        Assert.Contains("The Subject NameId field is required.", cut.Markup);
        Assert.Contains("The Type field is required.", cut.Markup);
        Assert.Contains("The Value field is required.", cut.Markup);
        // Validation errors force the details visible (legacy ViewIndex.js).
        Assert.DoesNotContain("display:none", cut.Find(".hide-details").GetAttribute("style") ?? string.Empty);
    }

    /// <summary>
    /// Verifies the hide-details behavior: with HideDetails the form carries the legacy
    /// <c>initially-hidden</c> class and the details rows are hidden; the Show Details button
    /// reveals them (legacy <c>showDetails(true)</c>).
    /// </summary>
    [Fact]
    public void HideDetails_hides_rows_and_show_details_reveals_them()
    {
        var cut = RenderForm(CreateModel(), hideDetails: true);

        Assert.Contains("initially-hidden", cut.Find("form").GetAttribute("class") ?? string.Empty);
        Assert.All(cut.FindAll(".hide-details"), element =>
            Assert.Equal("display:none", element.GetAttribute("style")));

        cut.Find(".show-details").Click();

        Assert.All(cut.FindAll(".hide-details"), element =>
            Assert.True(string.IsNullOrEmpty(element.GetAttribute("style"))));
    }

    /// <summary>
    /// Verifies that without HideDetails the details rows start visible and the form carries
    /// no <c>initially-hidden</c> class.
    /// </summary>
    [Fact]
    public void Without_HideDetails_rows_start_visible()
    {
        var cut = RenderForm(CreateModel(), hideDetails: false);

        Assert.DoesNotContain("initially-hidden", cut.Find("form").GetAttribute("class") ?? string.Empty);
        Assert.All(cut.FindAll(".hide-details"), element =>
            Assert.True(string.IsNullOrEmpty(element.GetAttribute("style"))));
    }

    /// <summary>
    /// Verifies the remembered-user cookie restore: when the JS helper returns a user id
    /// present in the tenant user list, the form re-selects that user on first render
    /// (legacy <c>restoreSelectedUser()</c>).
    /// </summary>
    [Fact]
    public void Remembered_user_is_restored_from_cookie()
    {
        JSInterop.Setup<string?>("stubIdp.readRememberedUser").SetResult("AdminAlmighty");

        var cut = RenderForm(CreateModel(), users: CreateUsers());

        Assert.Equal("AdminAlmighty", cut.Find("#AssertionModel_NameId").GetAttribute("value"));
        Assert.Equal(3, cut.FindAll(".attribute-row").Count);
    }

    private IRenderedComponent<AssertionForm> RenderForm(
        HomePageModel model,
        IReadOnlyList<TenantUserModel>? users = null,
        bool hideDetails = false,
        IReadOnlyDictionary<string, string[]>? validationErrors = null)
    {
        // The certificate service is injected by the island; it is only exercised on a
        // valid submit, but must resolve at render time. Use the bundled test certificates.
        var environment = new Mock<IHostEnvironment>();
        environment.Setup(e => e.ContentRootPath).Returns(AppContext.BaseDirectory);
        Services.AddSingleton(new CertificateService(
            Options.Create(new StubIdpOptions
            {
                DefaultAcsUrl = DefaultAcsUrl,
                DefaultNameId = "JohnDoe",
                DataPath = "App_Data",
                Certificates = new CertificatesOptions
                {
                    Default = new CertificateOptions { File = "App_Data/stubidp.sustainsys.com.pfx" },
                    LegacyKentor = new CertificateOptions
                    {
                        File = "App_Data/Kentor.AuthServices.StubIdp.pfx",
                        HostName = "stubidp.kentor.se",
                    },
                },
            }),
            environment.Object,
            NullLogger<CertificateService>.Instance));

        return Render<AssertionForm>(p =>
        {
            p.Add(x => x.Model, model);
            p.Add(x => x.Users, users ?? Array.Empty<TenantUserModel>());
            p.Add(x => x.HideDetails, hideDetails);
            if (validationErrors is not null)
            {
                p.Add(x => x.ValidationErrors, validationErrors);
            }
        });
    }

    private static HomePageModel CreateModel() => new()
    {
        AssertionModel = AssertionModel.Create(new StubIdpOptions
        {
            DefaultAcsUrl = DefaultAcsUrl,
            DefaultNameId = "JohnDoe",
        }),
    };

    private static IReadOnlyList<TenantUserModel> CreateUsers() => new[]
    {
        new TenantUserModel
        {
            DisplayName = "John Doe",
            Description = "Just a regular user",
            Assertion = new AssertionModel { NameId = "JohnDoe" },
        },
        new TenantUserModel
        {
            DisplayName = "Admin Almighty",
            Description = "Admin with super powers",
            Assertion = new AssertionModel
            {
                NameId = "AdminAlmighty",
                AttributeStatements = new List<AttributeStatementModel>
                {
                    new() { Type = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role", Value = "Administrator" },
                    new() { Type = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role", Value = "root" },
                    new() { Type = "SpecialPowers", Value = "All of them" },
                },
            },
        },
    };
}
