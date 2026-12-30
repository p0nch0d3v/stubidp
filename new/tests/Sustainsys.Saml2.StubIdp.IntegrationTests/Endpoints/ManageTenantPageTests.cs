using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sustainsys.Saml2.StubIdp.Services;

namespace Sustainsys.Saml2.StubIdp.IntegrationTests.Endpoints;

/// <summary>
/// Integration tests for the Manage tenant page (Task14): the named-IdP and legacy query-string
/// routes render the tenant JSON in the editor (existing tenant → its file content, new tenant →
/// the template derived from <c>default.json</c>); a route without a tenant shows the actionable
/// validation state; and saving through the component's validator/store seam makes the tenant
/// observable from the <c>Manage/CurrentConfiguration</c> endpoint with an updated ETag. Each
/// test host uses an isolated temporary data directory.
/// </summary>
public class ManageTenantPageTests : IClassFixture<ManageTenantPageTests.ManageTenantFactory>
{
    private const string TenantId = "2273dd5a-8e86-4abc-9078-236215f06c0e";

    private readonly ManageTenantFactory factory;
    private readonly HttpClient client;

    /// <summary>
    /// Initializes a new instance of the <see cref="ManageTenantPageTests"/> class.
    /// </summary>
    /// <param name="factory">The test host factory with an isolated data directory.</param>
    public ManageTenantPageTests(ManageTenantFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        this.factory = factory;
        client = factory.CreateClient();
    }

    /// <summary>
    /// Verifies that GET on the named-IdP manage route returns 200 and the tenant's JSON is
    /// present in the editor.
    /// </summary>
    [Fact]
    public async Task Get_existing_tenant_returns_json()
    {
        using var response = await client.GetAsync($"/{TenantId}/Manage");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Idp Tenant Config", html);
        Assert.Contains("This is my custom IDP description", html);
        // The about column shows the entity id and manage URLs rooted at the tenant.
        Assert.Contains($"/{TenantId}/Metadata", html);
        Assert.Contains($"/{TenantId}/Manage", html);
    }

    /// <summary>
    /// Verifies the legacy default-route/query-string form <c>/Manage?idpId=…</c> renders the
    /// tenant's JSON.
    /// </summary>
    [Fact]
    public async Task Get_query_string_manage_renders_tenant_json()
    {
        using var response = await client.GetAsync($"/Manage?idpId={TenantId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("This is my custom IDP description", await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// Verifies that a new tenant (no file) shows the placeholder template derived from
    /// <c>default.json</c>.
    /// </summary>
    [Fact]
    public async Task Get_new_tenant_shows_template()
    {
        using var response = await client.GetAsync($"/{Guid.NewGuid():D}/Manage");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("http://www.example.com/Saml2/Acs (optional, you may remove this line)", html);
        Assert.Contains("http://www.example.com/Saml2 (optional, but usually a good idea to set to Entity ID of SP)", html);
    }

    /// <summary>
    /// Verifies that a manage route without any tenant GUID shows the actionable validation
    /// state instead of an unsafe default write.
    /// </summary>
    [Fact]
    public async Task Get_manage_without_tenant_shows_actionable_state()
    {
        using var response = await client.GetAsync("/Manage");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("No tenant selected.", html);
        Assert.Contains("Create a new IDP tenant", html);
    }

    /// <summary>
    /// Verifies the save flow through the component's validator/store seam: a saved tenant
    /// becomes observable from <c>Manage/CurrentConfiguration</c> with the normalized JSON and
    /// an updated (uppercase-MD5) ETag.
    /// </summary>
    [Fact]
    public async Task Saved_tenant_is_observable_via_current_configuration_with_updated_etag()
    {
        var tenantId = Guid.NewGuid();
        var store = factory.Services.GetRequiredService<ITenantConfigurationStore>();
        var validator = factory.Services.GetRequiredService<TenantConfigurationValidator>();

        const string initialJson = """{ "UserList": [], "IdpDescription": "first" }""";
        var initial = validator.Validate(initialJson);
        Assert.True(initial.IsValid);

        var saved = await store.SaveAsync(tenantId, initial.NormalizedJson);

        using (var first = await client.GetAsync($"/{tenantId:D}/Manage/CurrentConfiguration"))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Equal(saved.JsonData, await first.Content.ReadAsStringAsync());
            Assert.Equal("\"" + ExpectedETag(saved.JsonData) + "\"", first.Headers.ETag!.Tag);
        }

        const string updatedJson = """{ "UserList": [], "IdpDescription": "second" }""";
        var updated = validator.Validate(updatedJson);
        Assert.True(updated.IsValid);
        var reSaved = await store.SaveAsync(tenantId, updated.NormalizedJson);

        using (var second = await client.GetAsync($"/{tenantId:D}/Manage/CurrentConfiguration"))
        {
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            Assert.Equal(reSaved.JsonData, await second.Content.ReadAsStringAsync());
            Assert.Equal("\"" + ExpectedETag(reSaved.JsonData) + "\"", second.Headers.ETag!.Tag);
        }
    }

    private static string ExpectedETag(string json) =>
        Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(json)));

    /// <summary>
    /// A <see cref="WebApplicationFactory{TEntryPoint}"/> whose tenant data directory is a
    /// unique temporary directory seeded with the bundled <c>default.json</c> and sample tenant
    /// files, cleaned up when the factory is disposed.
    /// </summary>
    public sealed class ManageTenantFactory : WebApplicationFactory<Program>
    {
        private readonly string dataDirectory = Path.Combine(Path.GetTempPath(), "stubidp-manage-" + Guid.NewGuid().ToString("N"));

        /// <summary>
        /// Initializes a new instance of the <see cref="ManageTenantFactory"/> class and seeds
        /// the temporary data directory.
        /// </summary>
        public ManageTenantFactory()
        {
            Directory.CreateDirectory(dataDirectory);
            var source = Path.Combine(AppContext.BaseDirectory, "App_Data");
            File.Copy(Path.Combine(source, "default.json"), Path.Combine(dataDirectory, "default.json"));
            File.Copy(
                Path.Combine(source, $"{TenantId}.json"),
                Path.Combine(dataDirectory, $"{TenantId}.json"));
        }

        /// <inheritdoc/>
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((context, configuration) =>
                configuration.AddInMemoryCollection(
                    new Dictionary<string, string?> { ["StubIdp:DataPath"] = dataDirectory }));
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                try
                {
                    Directory.Delete(dataDirectory, recursive: true);
                }
                catch (IOException)
                {
                    // Best effort cleanup of temporary test data.
                }
            }
        }
    }
}
