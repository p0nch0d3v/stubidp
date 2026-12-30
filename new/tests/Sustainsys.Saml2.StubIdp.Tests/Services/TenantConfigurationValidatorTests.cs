using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Sustainsys.Saml2.StubIdp.Services;

namespace Sustainsys.Saml2.StubIdp.Tests.Services;

/// <summary>
/// Tests for <see cref="TenantConfigurationValidator"/> (Task14): the JSON syntax + schema
/// validation of the manage page. Valid tenant documents (the bundled default and sample
/// tenants) are accepted and normalized to indented JSON; malformed JSON is reported with the
/// legacy <c>"Invalid Json"</c> message; a JSON object that does not match the
/// <c>IdpConfigurationSchema.json</c> schema with <c>"Json does not match schema. …"</c>;
/// <see cref="TenantConfigurationValidator.BuildTemplate"/> applies the legacy placeholder
/// values to <c>default.json</c>. The schema is replicated to a temporary directory and served
/// to the validator through a mocked <see cref="IWebHostEnvironment"/>.
/// </summary>
public class TenantConfigurationValidatorTests : IDisposable
{
    private const string Schema = """
        {
          "type": "object",
          "additionalProperties": false,
          "properties": {
            "DefaultAssertionConsumerServiceUrl": { "type": ["string", "null"] },
            "DefaultAudience": { "type": ["string", "null"] },
            "IdpDescription": { "type": ["string", "null"] },
            "HideDetails": { "type": ["boolean", "null"] },
            "UserList": {
              "type": ["array", "null"],
              "items": {
                "type": ["object", "null"],
                "additionalProperties": false,
                "properties": {
                  "DisplayName": { "type": ["string", "null"] },
                  "Description": { "type": ["string", "null"] },
                  "Assertion": {
                    "type": ["object", "null"],
                    "properties": {
                      "NameId": { "type": ["string", "null"] },
                      "AttributeStatements": {
                        "type": ["array", "null"],
                        "items": {
                          "type": ["object", "null"],
                          "properties": {
                            "Type": { "type": "string" },
                            "Value": { "type": "string" }
                          },
                          "required": ["Type", "Value"]
                        }
                      }
                    },
                    "required": ["NameId"]
                  }
                },
                "required": ["DisplayName", "Assertion"]
              }
            }
          },
          "required": ["UserList"]
        }
        """;

    private readonly string webRootPath = Path.Combine(Path.GetTempPath(), "stubidp-validator-" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Initializes a new instance of the <see cref="TenantConfigurationValidatorTests"/> class
    /// and writes the tenant configuration schema into the temporary web root.
    /// </summary>
    public TenantConfigurationValidatorTests()
    {
        var schemaDirectory = Path.Combine(webRootPath, "Content");
        Directory.CreateDirectory(schemaDirectory);
        File.WriteAllText(Path.Combine(schemaDirectory, "IdpConfigurationSchema.json"), Schema);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        try
        {
            Directory.Delete(webRootPath, recursive: true);
        }
        catch (IOException)
        {
            // Best effort cleanup of temporary test data.
        }

        GC.SuppressFinalize(this);
    }

    private TenantConfigurationValidator CreateValidator()
    {
        var environment = new Mock<IWebHostEnvironment>();
        environment.Setup(e => e.WebRootPath).Returns(webRootPath);
        return new TenantConfigurationValidator(environment.Object, NullLogger<TenantConfigurationValidator>.Instance);
    }

    private static string DefaultTenantJson =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "App_Data", "default.json"));

    private static string SampleTenantJson =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "App_Data", "2273dd5a-8e86-4abc-9078-236215f06c0e.json"));

    /// <summary>
    /// Verifies that the bundled default tenant configuration validates and normalizes to
    /// indented JSON (the task assertion: the default tenant is accepted).
    /// </summary>
    [Fact]
    public void Default_tenant_json_is_valid_and_normalized()
    {
        var result = CreateValidator().Validate(DefaultTenantJson);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
        Assert.Contains("\n  \"", result.NormalizedJson);
        Assert.Contains("\"UserList\": [", result.NormalizedJson);
    }

    /// <summary>
    /// Verifies that the bundled sample tenant configuration validates (the task assertion with
    /// <c>File.ReadAllText(sampleTenantPath)</c>).
    /// </summary>
    [Fact]
    public void Sample_tenant_json_is_valid()
    {
        var result = CreateValidator().Validate(SampleTenantJson);

        Assert.True(result.IsValid);
        Assert.Equal(string.Empty, result.ErrorMessage ?? string.Empty);
    }

    /// <summary>
    /// Verifies that malformed JSON is reported with the legacy <c>"Invalid Json"</c> message.
    /// </summary>
    [Fact]
    public void Malformed_json_is_reported_as_invalid_json()
    {
        var result = CreateValidator().Validate("{ not json");

        Assert.False(result.IsValid);
        Assert.Equal(TenantConfigurationValidator.InvalidJsonMessage, result.ErrorMessage);
    }

    /// <summary>
    /// Verifies that a JSON object that does not match the schema is reported with the legacy
    /// <c>"Json does not match schema. "</c> prefix.
    /// </summary>
    [Fact]
    public void Schema_violation_is_reported_with_schema_prefix()
    {
        var result = CreateValidator().Validate("""{ "IdpDescription": "missing required UserList" }""");

        Assert.False(result.IsValid);
        Assert.NotNull(result.ErrorMessage);
        Assert.StartsWith(TenantConfigurationValidator.SchemaFailureMessagePrefix, result.ErrorMessage, StringComparison.Ordinal);
        Assert.NotEqual(TenantConfigurationValidator.SchemaFailureMessagePrefix, result.ErrorMessage);
    }

    /// <summary>
    /// Verifies legacy <c>JObject.Parse</c> parity: a syntactically valid non-object root (an
    /// array) is reported as <c>"Invalid Json"</c> rather than a schema failure.
    /// </summary>
    [Fact]
    public void Non_object_root_is_reported_as_invalid_json()
    {
        var result = CreateValidator().Validate("[1,2,3]");

        Assert.False(result.IsValid);
        Assert.Equal(TenantConfigurationValidator.InvalidJsonMessage, result.ErrorMessage);
    }

    /// <summary>
    /// Verifies that a schema-invalid additional property (the schema disallows unknown
    /// top-level properties) is rejected.
    /// </summary>
    [Fact]
    public void Unknown_property_is_rejected()
    {
        var result = CreateValidator().Validate("""{ "UserList": [], "UnknownProperty": true }""");

        Assert.False(result.IsValid);
        Assert.StartsWith(TenantConfigurationValidator.SchemaFailureMessagePrefix, result.ErrorMessage!, StringComparison.Ordinal);
    }

    /// <summary>
    /// Verifies that the template builder applies the three legacy placeholder values to the
    /// default tenant configuration and returns indented JSON.
    /// </summary>
    [Fact]
    public void BuildTemplate_applies_legacy_placeholders()
    {
        var template = TenantConfigurationValidator.BuildTemplate(DefaultTenantJson);

        Assert.Contains("http://www.example.com/Saml2/Acs (optional, you may remove this line)", template);
        Assert.Contains("http://www.example.com/Saml2 (optional, but usually a good idea to set to Entity ID of SP)", template);
        Assert.Contains("This is my custom IDP description", template);
        Assert.Contains("\n  \"", template);

        // The template must itself be schema-valid (so a fresh tenant can be saved as-is).
        Assert.True(CreateValidator().Validate(template).IsValid);
    }

    /// <summary>
    /// Verifies the null-argument guard on <see cref="TenantConfigurationValidator.Validate"/>.
    /// </summary>
    [Fact]
    public void Validate_throws_for_null_json()
    {
        Assert.Throws<ArgumentNullException>(() => CreateValidator().Validate(null!));
    }

    /// <summary>
    /// Verifies the null-argument guard on
    /// <see cref="TenantConfigurationValidator.BuildTemplate"/>.
    /// </summary>
    [Fact]
    public void BuildTemplate_throws_for_null_default_json()
    {
        Assert.Throws<ArgumentNullException>(() => TenantConfigurationValidator.BuildTemplate(null!));
    }

    /// <summary>
    /// Verifies the null-argument guards on the constructor.
    /// </summary>
    [Fact]
    public void Constructor_throws_for_null_arguments()
    {
        var environment = new Mock<IWebHostEnvironment>().Object;
        Assert.Throws<ArgumentNullException>(() => new TenantConfigurationValidator(null!, NullLogger<TenantConfigurationValidator>.Instance));
        Assert.Throws<ArgumentNullException>(() => new TenantConfigurationValidator(environment, null!));
    }
}
