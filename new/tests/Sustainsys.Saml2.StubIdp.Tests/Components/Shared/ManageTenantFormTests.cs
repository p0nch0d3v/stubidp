using Bunit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Sustainsys.Saml2.StubIdp.Components.Shared;
using Sustainsys.Saml2.StubIdp.Models;
using Sustainsys.Saml2.StubIdp.Services;

namespace Sustainsys.Saml2.StubIdp.Tests.Components.Shared;

/// <summary>
/// bUnit tests for <see cref="ManageTenantForm"/> (Task14): the interactive island port of the
/// legacy <c>Views/Manage/Index.cshtml</c> form and the POST block of
/// <c>ManageController.Index</c>. The editor shows the supplied JSON (the tenant configuration
/// or the template built for a new tenant); an invalid-JSON submit shows <c>"Invalid Json"</c>,
/// a schema-invalid submit shows <c>"Json does not match schema."</c>, an edit of the default
/// tenant is rejected, and a valid submit saves through the store and shows the confirmation.
/// </summary>
public class ManageTenantFormTests : BunitContext
{
    private static readonly Guid DefaultTenantGuid = Guid.Parse("e73d98ff-0f1c-4cc2-8808-6d1bf028a8a9");
    private static readonly Guid TenantId = new("2273dd5a-8e86-4abc-9078-236215f06c0e");

    private const string ValidJson = """{ "UserList": [], "IdpDescription": "custom" }""";

    private const string SchemaJson =
        """{"type":"object","additionalProperties":false,"properties":{"DefaultAssertionConsumerServiceUrl":{"type":["string","null"]},"DefaultAudience":{"type":["string","null"]},"IdpDescription":{"type":["string","null"]},"HideDetails":{"type":["boolean","null"]},"UserList":{"type":["array","null"],"items":{"type":["object","null"]}}},"required":["UserList"]}""";

    private static readonly string SharedSchemaWebRoot = CreateSharedSchemaWebRoot();

    private readonly TenantConfigurationValidator validator;

    /// <summary>
    /// Initializes a new instance of the <see cref="ManageTenantFormTests"/> class and creates
    /// the real tenant-configuration validator against a shared temporary schema file.
    /// </summary>
    public ManageTenantFormTests()
    {
        var environment = new Mock<IWebHostEnvironment>();
        environment.Setup(e => e.WebRootPath).Returns(SharedSchemaWebRoot);
        validator = new TenantConfigurationValidator(environment.Object, NullLogger<TenantConfigurationValidator>.Instance);

        Services.AddSingleton<ILogger<ManageTenantForm>>(NullLogger<ManageTenantForm>.Instance);
        Services.AddSingleton(validator);
    }

    private static string CreateSharedSchemaWebRoot()
    {
        var webRootPath = Path.Combine(Path.GetTempPath(), "stubidp-form-schema");
        var schemaDirectory = Path.Combine(webRootPath, "Content");
        Directory.CreateDirectory(schemaDirectory);
        File.WriteAllText(Path.Combine(schemaDirectory, "IdpConfigurationSchema.json"), SchemaJson);
        return webRootPath;
    }

    /// <summary>
    /// Verifies that the template placeholders are shown when a new tenant has no existing
    /// configuration (the parent builds the template from <c>default.json</c> and supplies it
    /// as the initial JSON).
    /// </summary>
    [Fact]
    public void Template_placeholder_is_shown_when_no_configuration_exists()
    {
        var template = TenantConfigurationValidator.BuildTemplate(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "App_Data", "default.json")));

        var cut = RenderForm(TenantId, template);

        var textarea = cut.Find("textarea");
        Assert.Contains("http://www.example.com/Saml2/Acs (optional, you may remove this line)", textarea.GetAttribute("value"));
        Assert.Contains("This is my custom IDP description", textarea.GetAttribute("value"));
    }

    /// <summary>
    /// Verifies that an existing tenant's configuration is displayed in the editor.
    /// </summary>
    [Fact]
    public void Existing_configuration_is_displayed()
    {
        var cut = RenderForm(TenantId, ValidJson);

        Assert.Equal(ValidJson, cut.Find("textarea").GetAttribute("value"));
    }

    /// <summary>
    /// Verifies that submitting malformed JSON shows the legacy <c>"Invalid Json"</c> message
    /// and does not save.
    /// </summary>
    [Fact]
    public void Malformed_json_submit_shows_invalid_json()
    {
        var store = CreateStore();
        var cut = RenderForm(TenantId, string.Empty, store);

        cut.Find("textarea").Change("{ not json");
        cut.Find("#submit").Click();

        Assert.Contains(TenantConfigurationValidator.InvalidJsonMessage, cut.Markup);
        store.Verify(s => s.SaveAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Verifies that submitting schema-invalid JSON shows the legacy
    /// <c>"Json does not match schema."</c> message and does not save.
    /// </summary>
    [Fact]
    public void Schema_invalid_json_submit_shows_schema_error()
    {
        var store = CreateStore();
        var cut = RenderForm(TenantId, string.Empty, store);

        cut.Find("textarea").Change("""{ "IdpDescription": "missing required UserList" }""");
        cut.Find("#submit").Click();

        Assert.Contains(TenantConfigurationValidator.SchemaFailureMessagePrefix, cut.Markup);
        store.Verify(s => s.SaveAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Verifies that an edit of the special default tenant GUID is rejected without a store
    /// call (legacy <c>"Can't update default model"</c> behavior).
    /// </summary>
    [Fact]
    public void Default_tenant_save_is_rejected()
    {
        var store = CreateStore();
        var cut = RenderForm(DefaultTenantGuid, ValidJson, store);

        cut.Find("#submit").Click();

        store.Verify(s => s.SaveAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Verifies that a valid submit saves through the store, refreshes the editor with the
    /// normalized JSON and shows the confirmation.
    /// </summary>
    [Fact]
    public void Valid_submit_saves_and_shows_confirmation()
    {
        var store = CreateStore();
        var cut = RenderForm(TenantId, "   " + ValidJson + "   ", store);

        cut.Find("#submit").Click();

        store.Verify(
            s => s.SaveAsync(It.Is<Guid>(id => id == TenantId), It.Is<string>(json => json.Contains("IdpDescription")), It.IsAny<CancellationToken>()),
            Times.Once);
        Assert.Contains("Configuration saved.", cut.Markup);

        // The editor is refreshed with the store's normalized (indented) JSON.
        Assert.Contains("\n", cut.Find("textarea").GetAttribute("value"));
    }

    private static Mock<ITenantConfigurationStore> CreateStore()
    {
        var store = new Mock<ITenantConfigurationStore>();
        store.Setup(s => s.DefaultTenantId).Returns(DefaultTenantGuid);
        store.Setup(s => s.SaveAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((Guid id, string json, CancellationToken ct) => Task.FromResult(new IdpConfigurationModel(json)));
        return store;
    }

    private IRenderedComponent<ManageTenantForm> RenderForm(
        Guid idpId,
        string initialJson,
        Mock<ITenantConfigurationStore>? store = null)
    {
        Services.AddSingleton(store?.Object ?? CreateStore().Object);

        return Render<ManageTenantForm>(p =>
        {
            p.Add(x => x.IdpId, idpId);
            p.Add(x => x.InitialJson, initialJson);
        });
    }
}
