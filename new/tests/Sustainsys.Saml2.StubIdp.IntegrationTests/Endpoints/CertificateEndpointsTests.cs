using System.Globalization;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Sustainsys.Saml2.StubIdp.IntegrationTests.Endpoints;

/// <summary>
/// Integration tests for the certificate download endpoint (Task07): the default and
/// named-IdP routes return the public signing certificate selected for the request host as DER
/// bytes with the legacy <c>text/plain</c> media type and an <c>attachment</c> disposition
/// carrying the legacy <c>.cer</c> file name.
/// </summary>
public class CertificateEndpointsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string TenantId = "2273dd5a-8e86-4abc-9078-236215f06c0e";
    private const string CertificateContentType = "text/plain";
    private const string DefaultFileName = "stubidp.sustainsys.com.cer";
    private const string LegacyKentorFileName = "Kentor.AuthServices.StubIdp.cer";

    private readonly WebApplicationFactory<Program> factory;
    private readonly HttpClient client;

    /// <summary>
    /// Initializes a new instance of the <see cref="CertificateEndpointsTests"/> class.
    /// </summary>
    /// <param name="factory">The test host factory for the StubIdp application.</param>
    public CertificateEndpointsTests(WebApplicationFactory<Program> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        this.factory = factory;
        client = factory.CreateClient();
    }

    /// <summary>
    /// Verifies that the default and named-IdP certificate routes return HTTP 200 with the
    /// legacy media type and an attachment disposition naming the default certificate, and that
    /// the body is the DER export of the default certificate (no private key).
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Certificate")]
    [InlineData("/{0}/Certificate")]
    public async Task Certificate_routes_return_the_default_certificate(string routeTemplate)
    {
        using var response = await client.GetAsync(FormatRoute(routeTemplate));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(CertificateContentType, response.Content.Headers.ContentType!.MediaType);

        var disposition = response.Content.Headers.ContentDisposition!;
        Assert.Equal("attachment", disposition.DispositionType);
        Assert.Equal(DefaultFileName, disposition.FileName);

        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(X509ContentType.Cert, X509Certificate2.GetCertContentType(bytes));
        Assert.Equal(LoadCertificateDer(DefaultFileName), bytes);
    }

    /// <summary>
    /// Verifies that a request for the legacy host name selects the legacy Kentor certificate,
    /// preserving signature-validation compatibility for service providers configured against
    /// the old host. The named-IdP GUID segment does not change the host-based selection.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Certificate")]
    [InlineData("/{0}/Certificate")]
    public async Task Legacy_host_selects_the_legacy_kentor_certificate(string routeTemplate)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, FormatRoute(routeTemplate));
        request.Headers.Host = "stubidp.kentor.se";

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(CertificateContentType, response.Content.Headers.ContentType!.MediaType);

        var disposition = response.Content.Headers.ContentDisposition!;
        Assert.Equal("attachment", disposition.DispositionType);
        Assert.Equal(LegacyKentorFileName, disposition.FileName);

        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(X509ContentType.Cert, X509Certificate2.GetCertContentType(bytes));
        Assert.Equal(LoadCertificateDer(LegacyKentorFileName), bytes);
    }

    private static string FormatRoute(string routeTemplate) =>
        string.Format(CultureInfo.InvariantCulture, routeTemplate, TenantId);

    private byte[] LoadCertificateDer(string fileName)
    {
        var contentRootPath = factory.Services.GetRequiredService<IWebHostEnvironment>().ContentRootPath;
        using var certificate = X509CertificateLoader.LoadCertificateFromFile(
            Path.Combine(contentRootPath, "App_Data", fileName));
        return certificate.RawData;
    }
}
