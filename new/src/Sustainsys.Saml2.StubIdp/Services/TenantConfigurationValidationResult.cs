namespace Sustainsys.Saml2.StubIdp.Services;

/// <summary>
/// The outcome of validating a tenant configuration document with
/// <see cref="TenantConfigurationValidator"/>.
/// </summary>
public sealed class TenantConfigurationValidationResult
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TenantConfigurationValidationResult"/> class.
    /// </summary>
    private TenantConfigurationValidationResult()
    {
    }

    /// <summary>
    /// Gets a value indicating whether the validated JSON matched the tenant configuration
    /// schema (and therefore parses as a JSON object).
    /// </summary>
    public bool IsValid { get; private init; }

    /// <summary>
    /// Gets the validation error message to display to the user (<c>"Invalid Json"</c> or
    /// <c>"Json does not match schema. …"</c>), or <see langword="null"/> when
    /// <see cref="IsValid"/> is <see langword="true"/>.
    /// </summary>
    public string? ErrorMessage { get; private init; }

    /// <summary>
    /// Gets the normalized (indented) JSON, populated only when <see cref="IsValid"/> is
    /// <see langword="true"/>.
    /// </summary>
    public string NormalizedJson { get; private init; } = string.Empty;

    /// <summary>
    /// Creates the result for a valid document, carrying the normalized JSON.
    /// </summary>
    /// <param name="normalizedJson">The normalized (indented) JSON.</param>
    /// <returns>A valid <see cref="TenantConfigurationValidationResult"/>.</returns>
    public static TenantConfigurationValidationResult Valid(string normalizedJson) =>
        new() { IsValid = true, NormalizedJson = normalizedJson };

    /// <summary>
    /// Creates the result for an invalid document, carrying the legacy error message.
    /// </summary>
    /// <param name="errorMessage">The error message (<c>"Invalid Json"</c> or
    /// <c>"Json does not match schema. …"</c>).</param>
    /// <returns>An invalid <see cref="TenantConfigurationValidationResult"/>.</returns>
    public static TenantConfigurationValidationResult Invalid(string errorMessage) =>
        new() { IsValid = false, ErrorMessage = errorMessage };
}
