using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using Sustainsys.Saml2.StubIdp.Models;

namespace Sustainsys.Saml2.StubIdp.Services;

/// <summary>
/// Server-side validator for the tenant configuration JSON edited on the manage page. Port of
/// the JSON parse + JSON-Schema validation block in the legacy
/// <c>legacy/Sustainsys.Saml2.StubIdp/Controllers/ManageController.cs</c> POST action: invalid
/// JSON syntax is reported as <c>"Invalid Json"</c>, and JSON that does not match
/// <c>Content/IdpConfigurationSchema.json</c> as
/// <c>"Json does not match schema. …"</c> (the Newtonsoft/JSchema dependency is replaced by
/// <see cref="System.Text.Json"/> + JsonSchema.Net).
/// </summary>
public class TenantConfigurationValidator(IWebHostEnvironment webHostEnvironment, ILogger<TenantConfigurationValidator> logger)
{
    // Legacy parity with Newtonsoft Formatting.Indented: 2-space indentation and unescaped
    // non-ASCII characters, matching the storage service's on-disk normalization.
    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly EvaluationOptions SchemaEvaluationOptions = new()
    {
        OutputFormat = OutputFormat.List,
    };

    private readonly IWebHostEnvironment webHostEnvironment =
        webHostEnvironment ?? throw new ArgumentNullException(nameof(webHostEnvironment));

    private readonly ILogger<TenantConfigurationValidator> logger =
        logger ?? throw new ArgumentNullException(nameof(logger));

    private Lazy<JsonSchema>? schema;

    /// <summary>
    /// The message shown for JSON that cannot be parsed, verbatim from the legacy controller.
    /// </summary>
    public const string InvalidJsonMessage = "Invalid Json";

    /// <summary>
    /// The message prefix shown for JSON that is syntactically valid but does not match the
    /// tenant configuration schema, verbatim from the legacy controller.
    /// </summary>
    public const string SchemaFailureMessagePrefix = "Json does not match schema. ";

    /// <summary>
    /// Validates <paramref name="jsonData"/>: it must be a JSON object, and it must match the
    /// tenant configuration schema read from <c>Content/IdpConfigurationSchema.json</c>. On
    /// success the JSON is normalized to its indented on-disk representation.
    /// </summary>
    /// <param name="jsonData">The tenant configuration JSON to validate.</param>
    /// <returns>A result carrying the validation outcome, and the normalized JSON when valid.
    /// Never logs or otherwise stores the JSON payload itself.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="jsonData"/> is
    /// <see langword="null"/>.</exception>
    public TenantConfigurationValidationResult Validate(string jsonData)
    {
        ArgumentNullException.ThrowIfNull(jsonData);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(jsonData);
        }
        catch (JsonException)
        {
            LogOutcome(false);
            return TenantConfigurationValidationResult.Invalid(InvalidJsonMessage);
        }

        using (document)
        {
            // Legacy JObject.Parse parity: only a JSON object can be parsed; an array/scalar
            // root yields the same "Invalid Json" outcome as a syntax error.
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                LogOutcome(false);
                return TenantConfigurationValidationResult.Invalid(InvalidJsonMessage);
            }

            var results = Schema.Evaluate(document.RootElement, SchemaEvaluationOptions);
            if (!results.IsValid)
            {
                LogOutcome(false);
                return TenantConfigurationValidationResult.Invalid(
                    SchemaFailureMessagePrefix + string.Join(" ", CollectErrors(results)));
            }
        }

        LogOutcome(true);
        var normalized = JsonSerializer.Serialize(JsonNode.Parse(jsonData), IndentedJsonOptions);
        return TenantConfigurationValidationResult.Valid(normalized);
    }

    /// <summary>
    /// Builds the template displayed for a tenant without its own configuration file: the
    /// default tenant configuration with the three legacy placeholder values applied
    /// (<c>DefaultAssertionConsumerServiceUrl</c>, <c>DefaultAudience</c> and
    /// <c>IdpDescription</c>), serialized to indented JSON exactly like the legacy
    /// <c>ManageController</c> GET action.
    /// </summary>
    /// <param name="defaultJson">The content of the default tenant configuration
    /// (<c>default.json</c>).</param>
    /// <returns>The indented template JSON.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="defaultJson"/> is
    /// <see langword="null"/>.</exception>
    public static string BuildTemplate(string defaultJson)
    {
        ArgumentNullException.ThrowIfNull(defaultJson);

        var template = JsonNode.Parse(defaultJson) as JsonObject ?? new JsonObject();
        template[nameof(IdpConfigurationModel.DefaultAssertionConsumerServiceUrl)] =
            "http://www.example.com/Saml2/Acs (optional, you may remove this line)";
        template[nameof(IdpConfigurationModel.DefaultAudience)] =
            "http://www.example.com/Saml2 (optional, but usually a good idea to set to Entity ID of SP)";
        template[nameof(IdpConfigurationModel.IdpDescription)] = "This is my custom IDP description";

        return JsonSerializer.Serialize(template, IndentedJsonOptions);
    }

    private JsonSchema Schema => (schema ??= new Lazy<JsonSchema>(LoadSchema)).Value;

    private JsonSchema LoadSchema()
    {
        var schemaPath = Path.Combine(webHostEnvironment.WebRootPath, "Content", "IdpConfigurationSchema.json");
        logger.LogDebug("Loading tenant configuration schema from {SchemaPath}.", schemaPath);

        // JsonSchema.Net registers the compiled schema in the process-wide
        // SchemaRegistry.Global by default, which throws "Overwriting registered schemas is
        // not permitted" when the schema is loaded more than once (e.g. per test host). Build
        // against an isolated registry instead; the schema has no $id/$schema references, so
        // no meta-schema or cross-document fetch is needed.
        var buildOptions = new BuildOptions { SchemaRegistry = new SchemaRegistry() };
        return JsonSchema.FromFile(schemaPath, buildOptions);
    }

    private void LogOutcome(bool isValid)
    {
        logger.LogTrace("Tenant configuration validation outcome: {IsValid}.", isValid);
    }

    private static IEnumerable<string> CollectErrors(EvaluationResults results)
    {
        if (results.Errors is not null)
        {
            foreach (var message in results.Errors.Values)
            {
                yield return message;
            }
        }

        if (results.Details is not null)
        {
            foreach (var detail in results.Details)
            {
                foreach (var message in CollectErrors(detail))
                {
                    yield return message;
                }
            }
        }
    }
}
