# Task08 — Current-configuration JSON endpoint

## Goal and scope

Expose tenant configuration with legacy ETag/304 behavior and gzip/deflate response compression.

## Implementation

1. Register `AddResponseCompression` with `EnableForHttps = true` and gzip/deflate providers; call `UseResponseCompression()` before endpoint execution.
2. Map `GET /Manage/CurrentConfiguration` and `GET /{idpId:guid}/Manage/CurrentConfiguration`. Missing `idpId` uses the legacy default GUID. Retrieve the tenant from `ITenantConfigurationStore`; missing file returns 500 with legacy-compatible message.
3. Return exact JSON string as `application/json`; set quoted/valid ETag using the store's uppercase MD5 ETag value and private cache semantics (`Cache-Control: private`). If `If-None-Match` exactly matches the emitted ETag, return 304 with no body. Preserve the legacy equality behavior unless HTTP parsing requirements force weak/list handling; cover exact legacy case.

Before: `[Compress]` filters MVC output and `TestETag` compares header strings. After: response-compression middleware handles negotiated encodings and a minimal API handler implements ETag/304 before writing content.

```csharp
if (Request.Headers.IfNoneMatch.Any(value => value == quotedETag))
    return Results.StatusCode(StatusCodes.Status304NotModified);
Response.Headers.ETag = quotedETag;
Response.Headers.CacheControl = "private";
return Results.Text(configuration.JsonData, "application/json", Encoding.UTF8);
```

Set ETag formatting once and use the identical value for response and comparison. Return 304 before serialization/body output.

## Test phase

Integration tests in `Endpoints/CurrentConfigurationTests.cs` assert:

- Default and named routes return 200, `application/json`, body equal to tenant JSON, ETag present, and `Cache-Control: private`.
- Re-request with returned `If-None-Match` gives 304 and empty body.
- Request with `Accept-Encoding: gzip` receives `Content-Encoding: gzip` and decompresses to the exact JSON.
- Unknown tenant GUID returns 500.

Run `dotnet test new/StubIdp.slnx`; verify compression is activated for endpoint responses and is not double-applied.

## Before/after and test sketches

```csharp
// Before (MVC filter + BaseController helper)
[Compress]
return TestETag(fileData.JsonData, fileData.ETag, "application/json");

// After (new/src/Sustainsys.Saml2.StubIdp/Endpoints)
if (Request.Headers.IfNoneMatch.Contains(etag)) return Results.StatusCode(304);
Response.Headers.ETag = etag;
return Results.Text(json, "application/json", Encoding.UTF8);
```

Package pins: no new package; response compression is provided by the ASP.NET Core 10 shared framework. Existing production package pins stay unchanged.

```csharp
// Unit
Assert.Equal(ETagFor(json), store.Get(defaultTenantId)!.ETag);

// Integration
var first = await client.GetAsync("/Manage/CurrentConfiguration");
var secondRequest = new HttpRequestMessage(HttpMethod.Get, "/Manage/CurrentConfiguration");
secondRequest.Headers.IfNoneMatch.Add(first.Headers.ETag!);
using var second = await client.SendAsync(secondRequest);
Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
```

## Status

✅ **done** — build 0 errors (only the accepted transitive NuGet advisories), **160/160 unit + 63/63 integration** tests green (3 new unit + 9 new integration).

### As-built

- **`new/src/Sustainsys.Saml2.StubIdp/Endpoints/CurrentConfigurationEndpoints.cs`** — `MapCurrentConfigurationEndpoints(this IEndpointRouteBuilder)` maps both routes: the more-specific named-IdP route `/{idpId:guid}/Manage/CurrentConfiguration` registered before the default `/Manage/CurrentConfiguration`, which resolves `store.DefaultTenantId` (the legacy `idpId.GetValueOrDefault(defaultIdpGuid)`). The handler awaits `store.GetConfigurationAsync(idpId, context.RequestAborted)`:
  - `null` → the legacy reason phrase `"Internal server error, no IDP configured"` is set on `IHttpResponseFeature.ReasonPhrase` and `Results.StatusCode(500)` is returned (see deviations);
  - otherwise one quoted ETag value (`"\"" + configuration.ETag + "\""`, the store's uppercase MD5) is used for **both** the `If-None-Match` comparison and the response header. Exact string equality per `StringValues` element (`Request.Headers.IfNoneMatch.Any(value => value == quotedETag)`) → `Results.StatusCode(304)` **before** any header/body output; no match → `ETag` + `Cache-Control: private` headers and `Results.Text(configuration.JsonData, "application/json", Encoding.UTF8)` (`application/json; charset=utf-8`, like the legacy `ContentResult`).
- **`new/src/Sustainsys.Saml2.StubIdp/Services/DeflateCompressionProvider.cs`** — minimal in-project `ICompressionProvider` port of the built-in `DeflateCompressionProvider` **removed from the ASP.NET Core 10 shared framework** (see deviations). `EncodingName = "deflate"`, `SupportsFlush = true`, `CreateStream` → `new DeflateStream(outputStream, CompressionLevel.Optimal, leaveOpen: true)` with an `ArgumentNullException` guard. Shared-framework APIs only; no new package.
- **`Program.cs`** — `builder.Services.AddResponseCompression(options => { options.EnableForHttps = true; options.Providers.Add<GzipCompressionProvider>(); options.Providers.Add<DeflateCompressionProvider>(); })` (the default MIME-type list already includes `application/json`); `app.UseResponseCompression()` after `UseHttpsRedirection()` and before antiforgery/endpoints; `app.MapCurrentConfigurationEndpoints()` after `app.MapCertificateEndpoints()`.
- **Tests**:
  - `Endpoints/CurrentConfigurationTests.cs` (new, plain `WebApplicationFactory<Program>`, 9 cases): a 2-route theory asserting 200, `application/json` + `utf-8`, body equal to the exact tenant file (`default.json` / `2273dd5a-….json` read from the content root), a strong quoted ETag equal to the uppercase MD5 of that JSON, and `Cache-Control: private`; a 2-route theory echoing the returned ETag via `IfNoneMatch.Add(first.Headers.ETag!)` → 304 + empty body; a 4-case theory (`gzip`/`deflate` × both routes) asserting exactly one `Content-Encoding` value (compression not double-applied) and that decompressing once yields the exact tenant JSON; a fact asserting unknown-GUID → 500 with the legacy reason phrase.
  - `Services/DeflateCompressionProviderTests.cs` (new, 3 cases): encoding token + flush support, deflate round-trip with `leaveOpen` semantics, null-output-stream guard.
  - The task's unit sketch (`ETagFor(json) == store.Get(defaultTenantId).ETag`) was already covered by Task03's `TenantConfigurationStoreTests.Default_tenant_reads_default_json`; no duplicate test added.

### As-built deviations

- **Deflate provider removed in .NET 10:** the task assumed the shared framework supplies gzip **and** deflate providers. In ASP.NET Core 10 the built-in `DeflateCompressionProvider` no longer exists (the docs list `deflate` as unsupported; the unconfigured defaults are now Zstandard/Brotli/Gzip). To implement the specified gzip/deflate set without new packages, the removed provider was ported in-project as `Services/DeflateCompressionProvider.cs` and registered explicitly. With explicit providers registered, `br`/`zstd` are not negotiated.
- **Quoted ETag (per the task's explicit instruction):** the legacy `TestETag` emitted the raw unquoted MD5 hex (`Response.Cache.SetETag`) and compared raw header strings. The task specifies a quoted/valid ETag and identical value for emission and comparison, so the endpoint emits `"<MD5>"` and compares exactly against that quoted form; clients echo the quoted tag, preserving the 304 round trip. Comma-separated `If-None-Match` lists are split by `StringValues` (the HTTP-parsing-forced list handling); each element is compared with exact ordinal equality — no weak-comparison semantics.
- **500 message as reason phrase:** the legacy `HttpStatusCodeResult(500, "Internal server error, no IDP configured")` carried the message as the HTTP status description. ASP.NET Core exposes this via `IHttpResponseFeature.ReasonPhrase`; TestServer propagates it to the client (asserted in the integration test), while Kestrel always sends the standard reason phrase for the status code. The pre-existing Task01 `UseStatusCodePagesWithReExecute("/not-found")` re-executes the empty-body 500 through the NotFound page, so the final 500 carries that HTML body while keeping status 500 and the reason phrase; the task's test phase only asserts the status.
- **304 carries no cache headers:** like the legacy `HttpStatusCodeResult(NotModified)`, the 304 is returned before the `ETag`/`Cache-Control` headers are set.
- **Negotiation order:** gzip is registered before deflate, so `Accept-Encoding: gzip, deflate` selects gzip (the legacy `CompressAttribute` preferred deflate). The task explicitly delegates encoding negotiation to the middleware; single-encoding requests are unaffected.

### Carry-overs

- **Task11**: the legacy `ViewIndex.js` user picker fetches `urlStart + "Manage/CurrentConfiguration"`; both route shapes now exist. The Blazor picker replaces the fetch, but the endpoint stays for route parity.
- **Task14**: `ITenantConfigurationStore.SaveAsync` replaces the cached value, so a saved tenant's new ETag is immediately observable through this endpoint (store-level behavior already tested in Task03).
- **Task15**: the route matrix should include both `CurrentConfiguration` shapes; the ETag/304 round trip and compression are covered by this task's tests.
- **Task16**: document the in-project `DeflateCompressionProvider` port (framework removal) alongside the accepted NU1903/NU1904 advisories; nothing new to resolve.
