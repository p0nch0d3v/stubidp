using Microsoft.AspNetCore.ResponseCompression;
using Sustainsys.Saml2.StubIdp.Components;
using Sustainsys.Saml2.StubIdp.Configuration;
using Sustainsys.Saml2.StubIdp.Endpoints;
using Sustainsys.Saml2.StubIdp.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddStubIdpOptions(builder.Configuration);
builder.Services.AddStubIdpCoreServices();

// Replaces the legacy CompressAttribute (Task08): gzip/deflate response compression for
// negotiated Accept-Encoding requests, including HTTPS. The default MIME types already
// cover application/json. The built-in DeflateCompressionProvider was removed from the
// ASP.NET Core 10 shared framework, so the in-project port is registered instead.
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<GzipCompressionProvider>();
    options.Providers.Add<DeflateCompressionProvider>();
});

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

// Must run before the endpoints so it can wrap the response body (Task08).
app.UseResponseCompression();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapMetadataEndpoints();
app.MapCertificateEndpoints();
app.MapCurrentConfigurationEndpoints();
app.MapArtifactResolveEndpoints();
// SSO protocol POST endpoints (Task11): no antiforgery metadata — external SPs POST directly.
app.MapHomeEndpoints();
// Logout protocol POST endpoints (Task12): no antiforgery metadata — the static forms and
// external SPs POST directly.
app.MapLogoutEndpoints();
// Discovery Service split (Task13): GET isPassive=true and every POST redirect through the
// minimal endpoints (exact legacy raw-string Location — NavigationManager would normalize the
// consumer-supplied return URL through Uri.AbsoluteUri); ordinary GET re-renders the static-SSR
// DiscoveryService page, which owns the form. No antiforgery metadata — the legacy form posted
// without a token. The BlazorDisableThrowNavigationException flag is not depended on.
app.MapDiscoveryServiceEndpoints();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

/// <summary>
/// Entry point type for the StubIdp application. Declared explicitly so that
/// <c>WebApplicationFactory&lt;Program&gt;</c> in the integration test project can
/// reference the top-level statement program class.
/// </summary>
public partial class Program { }
