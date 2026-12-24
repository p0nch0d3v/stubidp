# Task06 — Metadata & Federation endpoints

## Goal and scope

Expose signed IdP and federation metadata at both default and GUID-prefixed legacy-compatible routes.

## Implementation

In `Program.cs` or `Endpoints/MetadataEndpoints.cs`, map:

- `GET /Metadata` and `GET /{idpId:guid}/Metadata`
- `GET /Metadata/BrowserFriendly` and `GET /{idpId:guid}/Metadata/BrowserFriendly`
- `GET /Federation` and `GET /{idpId:guid}/Federation`
- `GET /Federation/BrowserFriendly` and `GET /{idpId:guid}/Federation/BrowserFriendly`

Use `MetadataService` and the URL resolver so named routes generate entity IDs and endpoint locations containing that same GUID segment. Serialize the descriptors to XML, sign with the selected certificate and `SignedXml.XmlDsigRSASHA256Url`, and return exact MIME values: `application/samlmetadata+xml` for regular endpoints, `text/xml` for BrowserFriendly endpoints. BrowserFriendly controls presentation/serialization only; it must still return valid signed metadata.

Before: controller actions return signed XML through MVC `Content(...)` and route generation. After: explicit minimal endpoint handlers return `Results.Text(xml, contentType, Encoding.UTF8)` (or a dedicated result that preserves XML declaration/encoding) and consume route `idpId` for URL generation.

Suggested endpoint grouping:

```csharp
app.MapGet("/{idpId:guid}/Metadata", (Guid idpId, ...) => ...);
app.MapGet("/Metadata", (...) => ...);
```

Register more-specific named routes and default routes explicitly; ensure no catch-all route shadows the endpoint handlers.

## Test phase

Add integration tests in `Endpoints/MetadataEndpointsTests.cs` using `WebApplicationFactory<Program>`:

- Each of the eight routes returns 200 and the exact content type.
- Parse each body as XML; verify `ds:Signature` exists and signature references the document ID/root as expected.
- IdP metadata has entity ID including the named GUID, SSO/SLO and Artifact endpoints, `CacheDuration`, and `validUntil`.
- Federation metadata includes `Sustainsys.Saml2.StubIdp Federation` and a child IdP descriptor.

Use a test certificate/configuration provisioned for the test host. Run `dotnet test new/StubIdp.slnx`.

## Before/after and test sketches

```csharp
// Before (controller action)
return Content(MetadataModel.CreateIdpMetadata().ToXmlString(), "application/samlmetadata+xml");

// After (new/src/Sustainsys.Saml2.StubIdp/Endpoints)
var xml = metadataService.CreateSignedIdpMetadata(idpId).ToXmlString();
return Results.Text(xml, "application/samlmetadata+xml", Encoding.UTF8);
```

Package pins: no additions; `Sustainsys.Saml2` 2.11.0 is the production API and test package versions are inherited from Task01.

```csharp
// Unit
Assert.Contains("SingleSignOnService", metadataXml);

// Integration
using var response = await client.GetAsync($"/{tenantId:D}/Metadata");
Assert.Equal("application/samlmetadata+xml", response.Content.Headers.ContentType!.MediaType);
Assert.Contains(tenantId.ToString("D"), await response.Content.ReadAsStringAsync());
```

## Status

✅ **done** — build 0 errors (only the accepted transitive NuGet advisories), **153/153 unit + 50/50 integration** tests green (16 new integration tests).

### As-built

- **`new/src/Sustainsys.Saml2.StubIdp/Endpoints/MetadataEndpoints.cs`** — `MapMetadataEndpoints(this IEndpointRouteBuilder)` maps all eight routes: the four more-specific named-IdP routes (`/{idpId:guid}/Metadata`, `/{idpId:guid}/Metadata/BrowserFriendly`, `/{idpId:guid}/Federation`, `/{idpId:guid}/Federation/BrowserFriendly`) registered before the four default routes. Handlers consume `MetadataService.CreateIdpMetadata()` / `CreateFederationMetadata()` (Task05) and sign with the exact legacy controller call `ToXmlString(certificateService.GetSigningCertificate(context), SignedXml.XmlDsigRSASHA256Url)`, returning `Results.Text(xml, contentType, Encoding.UTF8)`. Content types: `application/samlmetadata+xml` (regular) / `text/xml` (BrowserFriendly); `Results.Text` appends `; charset=utf-8` (legacy System.Web parity, same rule as Task04). BrowserFriendly differs only in the content type — the payload is the same signed metadata.
- The `Guid idpId` route parameter is bound per the task sketch; the GUID segment itself is consumed by `StubIdpUrlResolver` from the raw request path (Task03 design), so entity IDs and endpoint locations on named routes contain that same GUID segment without the handlers rebuilding any URLs.
- **`Program.cs`** — `app.MapMetadataEndpoints()` between `app.MapStaticAssets()` and `app.MapRazorComponents<App>()`. No catch-all route exists (the Razor pages are only `/`, `/Error`, `/not-found`), so nothing shadows the endpoint handlers.
- **Tests** — `new/tests/Sustainsys.Saml2.StubIdp.IntegrationTests/Endpoints/MetadataEndpointsTests.cs` (16 cases, plain `WebApplicationFactory<Program>` using the bundled test certificates/configuration provisioned for the test host):
  - an 8-route theory asserting 200 + exact media type + `charset=utf-8`, well-formed XML, an enveloped `ds:Signature` whose `Reference URI` is `#<root ID attribute>`, RSA-SHA256 `SignatureMethod`, and the embedded `ds:X509Certificate` equal to the provisioned default test certificate;
  - a 4-route IdP theory (regular + BrowserFriendly × default + named): entityID = resolved metadata URL including the GUID on named routes, 2×SSO + 2×SLO + Artifact (index 0, default) endpoint locations carrying the same segment, `cacheDuration="PT15M"`, `validUntil` in the +23h…+25h future range (Task05 wall-clock convention);
  - a 4-route federation theory: name `Sustainsys.Saml2.StubIdp Federation`, federation `PT15M`/`validUntil`, child IdP descriptor with GUID-aware entityID and no duplicated cache metadata.

### As-built deviations

- None from the task spec. The sketch's `CreateSignedIdpMetadata(idpId)` is illustrative; the actual Task05 API is unsigned `CreateIdpMetadata()`/`CreateFederationMetadata()` plus endpoint-side signing, exactly as the Task05 carry-over prescribed.
- Restore-time observation: an additional accepted transitive advisory NU1903 `Microsoft.Extensions.Validation` 10.0.10 (via `Microsoft.AspNetCore.Components.Forms` 10.0.10 from the pinned bUnit/test stack) surfaced in the build output. No packages were added or bumped (rule 6); it is accepted as a warning like the Task01 advisories.

### Carry-overs

- **Task07**: follow the `Endpoints/MetadataEndpoints.cs` pattern (a `Map…Endpoints` extension called from `Program.cs` before `MapRazorComponents`); host-based certificate selection is `certificateService.GetSigningCertificate(context)`, and the Task03 carry-over about `.cer` file selection still applies.
- **Task15**: the eight-route theory template in `MetadataEndpointsTests` is reusable for the route-compatibility matrix; signature verification here is structural (Reference URI → root ID, algorithm, embedded certificate) — cryptographic verification against the `/Certificate` download stays in Task15.
- **Task16**: document the NU1903 `Microsoft.Extensions.Validation` 10.0.10 advisory alongside NU1903 `Newtonsoft.Json` 10.0.1 and NU1904 `System.Drawing.Common` 4.7.0.
