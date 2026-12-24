# Task07 — Certificate download endpoint

## Goal and scope

Port the public signing certificate download as `.cer` bytes, selecting the correct certificate by request host.

## Implementation

Add `GET /Certificate` and `GET /{idpId:guid}/Certificate` in `Endpoints/CertificateEndpoints.cs` (or endpoint registration). Select the same host-specific certificate as `CertificateService`, export only `X509ContentType.Cert`, and set `Content-Disposition: attachment` with the legacy filename for the selected certificate. Preserve response media type `text/plain` and exact DER certificate bytes. The endpoint must not return a PFX/private key.

Before: MVC `CertificateController.Index` selects a `.cer` file based on host. After: minimal API uses `CertificateService` and the request host; named GUID is accepted for route parity and does not affect host choice.

```csharp
var cert = certificateService.GetSigningCertificate(context);
var bytes = cert.Export(X509ContentType.Cert);
return Results.File(bytes, "text/plain", downloadName: selectedFileName);
```

Check ASP.NET Core's resulting `Content-Disposition` filename semantics; if the framework emits a different filename than legacy, set the header explicitly and test it.

## Test phase

Add integration tests for default and named endpoint variants. Assert status 200, `Content-Type` starts with `text/plain`, disposition is attachment with expected `.cer` filename, and response bytes equal the configured `.cer` file/public certificate export. Set `Host: stubidp.kentor.se` and assert selected bytes match `Kentor.AuthServices.StubIdp.cer`; test a normal host selects `stubidp.sustainsys.com.cer`.

Run `dotnet test new/StubIdp.slnx`. Check no test response or static asset exposes a private key.

## Before/after and test sketches

```csharp
// Before (MVC serves the selected .cer asset)
return File(certPath, "text/plain", Path.GetFileName(certPath));

// After (new/src/Sustainsys.Saml2.StubIdp/Endpoints)
var certificate = certificateService.GetSigningCertificate(context);
return Results.File(certificate.Export(X509ContentType.Cert), "text/plain", fileName);
```

Package pins: no package additions; use .NET 10 X509 APIs and existing Task01 test dependencies.

```csharp
// Unit
Assert.Equal(X509ContentType.Cert, X509Certificate2.GetCertContentType(bytes));

// Integration
using var response = await client.GetAsync("/Certificate");
Assert.Equal("attachment", response.Content.Headers.ContentDisposition!.DispositionType);
Assert.Equal(expectedDer, await response.Content.ReadAsByteArrayAsync());
```

## Status

✅ **done** — build 0 errors (only the accepted transitive NuGet advisories), **157/157 unit + 54/54 integration** tests green (4 new unit + 4 new integration).

### As-built

- **`new/src/Sustainsys.Saml2.StubIdp/Endpoints/CertificateEndpoints.cs`** — `MapCertificateEndpoints(this IEndpointRouteBuilder)` maps both routes: the more-specific named-IdP route `/{idpId:guid}/Certificate` registered before the default `/Certificate`. The handler calls `certificateService.GetSigningCertificate(context)`, exports `X509ContentType.Cert` (DER, no private key), and returns `Results.File(bytes, "text/plain", fileName)` — the framework emits `Content-Disposition: attachment; filename=<name>` for these ASCII names, matching the legacy `ContentDisposition.ToString()` output, so no explicit header is needed. The `Guid idpId` parameter is bound but unused (route parity only; selection is host-based, as in the legacy controller).
- **`CertificateService`** — gained `GetSigningCertificateFileName(HttpContext)`, which returns the legacy `.cer` download name for the selected certificate by reusing the existing private `Select(context)` (single source of truth for host→certificate). The name is stored on the private `LoadedCertificate` record and derived in `Load` via `Path.ChangeExtension(Path.GetFileName(path), ".cer")`, reproducing `stubidp.sustainsys.com.cer` (default) and `Kentor.AuthServices.StubIdp.cer` (legacy host) exactly from the configured `.pfx` file names.
- **`Program.cs`** — `app.MapCertificateEndpoints()` between `app.MapMetadataEndpoints()` and `app.MapRazorComponents<App>()`.
- **Tests**:
  - `Services/CertificateServiceTests.cs` — 4-case theory `File_name_tracks_the_selected_certificate` (default hosts → `stubidp.sustainsys.com.cer`, `stubidp.kentor.se` and uppercase → `Kentor.AuthServices.StubIdp.cer`), plus the null-context guard extended to the new method.
  - `Endpoints/CertificateEndpointsTests.cs` (new, plain `WebApplicationFactory<Program>` with bundled test certs) — a 2-route default theory and a 2-route legacy-host theory. Each asserts 200, `Content-Type` media type `text/plain`, `Content-Disposition` `attachment` with the expected filename, `X509Certificate2.GetCertContentType(bytes) == X509ContentType.Cert` (no private key), and byte equality with the selected certificate's DER (`X509CertificateLoader.LoadCertificateFromFile(...).RawData`). The legacy-host theory sets `request.Headers.Host = "stubidp.kentor.se"` to exercise host-based selection.

### As-built deviations

- The `Content-Disposition` header is produced by `Results.File(..., downloadName)` rather than set explicitly: for the legacy ASCII `.cer` names the framework emits exactly `attachment; filename=<name>`, verified by the integration tests asserting the parsed disposition type and filename. No explicit-header override was required.
- The sketch's `selectedFileName` is supplied by `GetSigningCertificateFileName(context)` rather than a separate host check in the endpoint, keeping the host→certificate mapping in one place.

### Carry-overs

- **Kentor PEM vs DER (documented legacy quirk):** `legacy/.../App_Data/Kentor.AuthServices.StubIdp.cer` is PEM-encoded (base64 text, 1155 bytes) while `stubidp.sustainsys.com.cer` is DER (537 bytes). Per the task's explicit `Export(X509ContentType.Cert)` instruction, the endpoint now returns DER for **both** hosts, so the Kentor host's body changes from legacy PEM text to DER binary. The public key is byte-identical (thumbprints already asserted in Task03); this is a deliberate normalization, not a key change. Confirmed with the owner before implementation.
- **Task15**: cryptographic signature verification against the `/Certificate` download (inflate/decode `SAMLResponse` → verify XML signature) should compare against DER bytes, as the endpoint no longer serves the raw PEM file for the Kentor host.
- **Task16**: nothing new — the same accepted NU1903 (`Newtonsoft.Json` 10.0.1, `Microsoft.Extensions.Validation` 10.0.10) and NU1904 (`System.Drawing.Common` 4.7.0) advisories apply.
