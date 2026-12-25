using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Sustainsys.Saml2.StubIdp.IntegrationTests.Endpoints;

/// <summary>
/// Integration tests for the current-configuration JSON endpoint (Task08): the default and
/// named-IdP routes return the tenant's exact JSON as <c>application/json</c> with a quoted
/// uppercase-MD5 ETag and <c>Cache-Control: private</c>, an exactly matching
/// <c>If-None-Match</c> yields 304 without a body, negotiated <c>Accept-Encoding</c>
/// requests receive gzip/deflate-compressed JSON (applied exactly once), and an unknown
/// tenant GUID yields 500.
/// </summary>
public class CurrentConfigurationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string TenantId = "2273dd5a-8e86-4abc-9078-236215f06c0e";
    private const string JsonContentType = "application/json";

    private readonly WebApplicationFactory<Program> factory;
    private readonly HttpClient client;

    /// <summary>
    /// Initializes a new instance of the <see cref="CurrentConfigurationTests"/> class.
    /// </summary>
    /// <param name="factory">The test host factory for the StubIdp application.</param>
    public CurrentConfigurationTests(WebApplicationFactory<Program> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        this.factory = factory;
        client = factory.CreateClient();
    }

    /// <summary>
    /// Verifies that the default and named-IdP current-configuration routes return HTTP 200
    /// with the legacy media type, the exact tenant JSON file content as body, a strong
    /// quoted ETag equal to the uppercase MD5 of that JSON, and private cache semantics.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Manage/CurrentConfiguration")]
    [InlineData("/{0}/Manage/CurrentConfiguration")]
    public async Task CurrentConfiguration_routes_return_tenant_json_with_etag_and_private_cache(string routeTemplate)
    {
        using var response = await client.GetAsync(FormatRoute(routeTemplate));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonContentType, response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType!.CharSet);

        var json = LoadTenantJson(routeTemplate);
        Assert.Equal(json, await response.Content.ReadAsStringAsync());

        var etag = response.Headers.ETag;
        Assert.NotNull(etag);
        Assert.False(etag!.IsWeak);
        Assert.Equal("\"" + ExpectedETag(json) + "\"", etag.Tag);

        Assert.NotNull(response.Headers.CacheControl);
        Assert.True(response.Headers.CacheControl!.Private);
        Assert.Equal("private", response.Headers.CacheControl.ToString());
    }

    /// <summary>
    /// Verifies the legacy <c>TestETag</c> behavior: re-requesting with the returned ETag in
    /// <c>If-None-Match</c> yields 304 with an empty body.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    [Theory]
    [InlineData("/Manage/CurrentConfiguration")]
    [InlineData("/{0}/Manage/CurrentConfiguration")]
    public async Task Matching_if_none_match_returns_304_with_empty_body(string routeTemplate)
    {
        var route = FormatRoute(routeTemplate);
        using var first = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.NotNull(first.Headers.ETag);

        using var secondRequest = new HttpRequestMessage(HttpMethod.Get, route);
        secondRequest.Headers.IfNoneMatch.Add(first.Headers.ETag!);
        using var second = await client.SendAsync(secondRequest);

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
        Assert.Empty(await second.Content.ReadAsByteArrayAsync());
    }

    /// <summary>
    /// Verifies that the response-compression middleware (the legacy <c>[Compress]</c>
    /// replacement) compresses the endpoint response for negotiated gzip/deflate requests:
    /// exactly one <c>Content-Encoding</c> value is emitted (compression is not
    /// double-applied) and decompressing the body once yields the exact tenant JSON.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID placeholder
    /// on named-IdP routes.</param>
    /// <param name="encoding">The negotiated content encoding, <c>gzip</c> or
    /// <c>deflate</c>.</param>
    [Theory]
    [InlineData("/Manage/CurrentConfiguration", "gzip")]
    [InlineData("/{0}/Manage/CurrentConfiguration", "gzip")]
    [InlineData("/Manage/CurrentConfiguration", "deflate")]
    [InlineData("/{0}/Manage/CurrentConfiguration", "deflate")]
    public async Task Accept_encoding_returns_compressed_json(string routeTemplate, string encoding)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, FormatRoute(routeTemplate));
        request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue(encoding));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonContentType, response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(new[] { encoding }, response.Content.Headers.ContentEncoding);

        var compressed = await response.Content.ReadAsByteArrayAsync();
        using var input = new MemoryStream(compressed);
        using var decompressor = CreateDecompressionStream(input, encoding);
        using var output = new MemoryStream();
        await decompressor.CopyToAsync(output);

        Assert.Equal(LoadTenantJson(routeTemplate), Encoding.UTF8.GetString(output.ToArray()));
    }

    /// <summary>
    /// Verifies the legacy error behavior: a tenant GUID without a configuration file yields
    /// HTTP 500 carrying the legacy status description.
    /// </summary>
    [Fact]
    public async Task Unknown_tenant_returns_500()
    {
        using var response = await client.GetAsync($"/{Guid.NewGuid()}/Manage/CurrentConfiguration");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("Internal server error, no IDP configured", response.ReasonPhrase);
    }

    private static string FormatRoute(string routeTemplate) =>
        string.Format(CultureInfo.InvariantCulture, routeTemplate, TenantId);

    private static string ExpectedETag(string json) =>
        Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(json)));

    private static Stream CreateDecompressionStream(Stream input, string encoding) => encoding switch
    {
        "gzip" => new GZipStream(input, CompressionMode.Decompress),
        "deflate" => new DeflateStream(input, CompressionMode.Decompress),
        _ => throw new ArgumentOutOfRangeException(nameof(encoding), encoding, "Unknown content encoding."),
    };

    private string LoadTenantJson(string routeTemplate)
    {
        var fileName = routeTemplate.Contains("{0}", StringComparison.Ordinal)
            ? $"{TenantId}.json"
            : "default.json";
        var contentRootPath = factory.Services.GetRequiredService<IWebHostEnvironment>().ContentRootPath;
        return File.ReadAllText(Path.Combine(contentRootPath, "App_Data", fileName));
    }
}