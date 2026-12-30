namespace Sustainsys.Saml2.StubIdp.Services;

/// <summary>
/// Registration helpers for the stub identity provider core services.
/// </summary>
public static class StubIdpServiceCollectionExtensions
{
    /// <summary>
    /// Registers the core services of the stub identity provider:
    /// <see cref="CertificateService"/> (singleton, owns the signing certificates),
    /// <see cref="StubIdpUrlResolver"/> (scoped, requires an active request),
    /// <see cref="MetadataService"/> (scoped, builds the metadata descriptors),
    /// <see cref="ArtifactResponseBuilder"/> (singleton, builds ArtifactResponse envelopes),
    /// <see cref="ITenantConfigurationStore"/> (singleton) and
    /// <see cref="TenantConfigurationValidator"/> (singleton, validates tenant JSON against the
    /// configuration schema), plus the <see cref="IHttpContextAccessor"/> the URL resolver
    /// depends on.
    /// </summary>
    /// <param name="services">The service collection to add the services to.</param>
    /// <returns>The same <paramref name="services"/> instance, to allow chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is
    /// <see langword="null"/>.</exception>
    public static IServiceCollection AddStubIdpCoreServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddHttpContextAccessor();
        services.AddSingleton<CertificateService>();
        services.AddScoped<StubIdpUrlResolver>();
        services.AddScoped<MetadataService>();
        services.AddSingleton<ArtifactResponseBuilder>();
        services.AddSingleton<ITenantConfigurationStore, TenantConfigurationStore>();
        services.AddSingleton<TenantConfigurationValidator>();

        return services;
    }
}
