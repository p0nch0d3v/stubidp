# Task09 — ArtifactResolve SOAP endpoint

## Goal and scope

Implement the SOAP ArtifactResolve POST endpoint using Sustainsys pending artifacts and preserve the legacy response envelope and content-type quirk.

## Implementation

Add `POST /ArtifactResolve` and `POST /{idpId:guid}/ArtifactResolve` in `Endpoints/ArtifactResolveEndpoints.cs`. Read the XML request body with `XDocument`/`XElement` using `Saml2Namespaces.SoapEnvelope` and `Saml2Namespaces.Saml2P`; extract Artifact and ArtifactResolve `ID`. Decode Base64, then call `Saml2ArtifactBinding.PendingMessages.TryRemove(binaryArtifact, out message)`. Missing/invalid artifacts should produce HTTP 500 to match the legacy thrown failure — log the failure first with `ILogger` scoped to the artifact/request ID, without logging message payloads.

Serialize `message.ToXml()`. If `message.SigningCertificate` exists, parse to `XmlDocument`, sign with `XmlHelpers.Sign(cert, true)`, then use the signed outer XML. Build the ArtifactResponse with a new `Saml2Id`, request ID as `InResponseTo`, UTC issue instant via `ToSaml2DateTimeString`, success status, and message XML exactly in the legacy response structure. Use invariant formatting and preserve its issuer literal (`https://idp.example.com`) unless compatibility testing identifies a later intentional migration requirement. Do not normalize/reformat the embedded SAML XML.

Before: MVC loads `Request.InputStream`, consumes the static pending dictionary and returns `Content(response)` with default `text/html; charset=utf-8`. After: minimal API performs those steps and explicitly returns the same legacy content type.

```csharp
return Results.Content(envelope, "text/html; charset=utf-8", Encoding.UTF8);
```

Keep response construction in `Services/ArtifactResponseBuilder.cs` (or equivalent) so signed and unsigned branches are unit-testable independently of Kestrel.

## Test phase

Unit tests in `Services/ArtifactResponseBuilderTests.cs`: assert envelope names/namespaces, fresh response ID, requested `InResponseTo`, SAML timestamp form, embedded message XML, and signing branch adds a valid XML signature when a certificate is set.

Integration tests in `Endpoints/ArtifactResolveTests.cs`: seed `PendingMessages` with a known artifact and an `ISaml2Message`/real bound message, POST SOAP envelope, assert 200 + `text/html; charset=utf-8` + valid ArtifactResponse containing the message XML; POST unknown artifact and assert 500. Repeat route shape with GUID. Ensure tests remove pending items after execution to avoid shared static-state leakage.

Run `dotnet test new/StubIdp.slnx`.

## Before/after and test sketches

```csharp
// Before (MVC reads InputStream and returns Content(response))
var request = XElement.Load(Request.InputStream);
return Content(response);

// After (new/src/Sustainsys.Saml2.StubIdp/Endpoints)
var request = await XDocument.LoadAsync(HttpContext.Request.Body, LoadOptions.None, ct);
return Results.Content(envelope, "text/html; charset=utf-8", Encoding.UTF8);
```

Package pins: no new package; XML/signing APIs come from .NET 10 and Sustainsys.Saml2 2.11.0.

```csharp
// Unit
var xml = builder.Create(message, requestId);
Assert.Contains($"InResponseTo=\"{requestId}\"", xml);

// Integration
using var response = await client.PostAsync("/ArtifactResolve", new StringContent(soap, Encoding.UTF8, "text/xml"));
Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType); // media type only; legacy charset is asserted separately if needed
Assert.Contains("ArtifactResponse", await response.Content.ReadAsStringAsync());
```

## Status

✅ **done** — build 0 errors (only the accepted transitive NuGet advisories), **168/168 unit + 67/67 integration** tests green (8 new unit + 4 new integration).

### As-built

- **`new/src/Sustainsys.Saml2.StubIdp/Services/ArtifactResponseBuilder.cs`** — the response construction, kept out of the HTTP pipeline so the signed and unsigned branches are unit-testable independently of Kestrel. `Create(ISaml2Message message, string requestId)`:
  - serializes `message.ToXml()`; when `message.SigningCertificate` is non-null it parses via `XmlHelpers.XmlDocumentFromString`, signs with `xmlDoc.Sign(cert, true)` (the exact legacy call) and uses `xmlDoc.OuterXml`;
  - wraps the result with `string.Format(CultureInfo.InvariantCulture, ResponseFormatString, new Saml2Id().Value, requestId, DateTime.UtcNow.ToSaml2DateTimeString(), xml)`, where `ResponseFormatString` is the legacy verbatim envelope (SOAP `Envelope`/`Body` → protocol `ArtifactResponse` with `xmlns=""urn:oasis:names:tc:SAML:2.0:assertion""` as the default namespace, `InResponseTo =`/`IssueInstant =` attribute spacing preserved, the `https://idp.example.com` issuer literal and the success `StatusCode`). The embedded message XML is inserted at `{3}` verbatim — never normalized or reformatted.
- **`new/src/Sustainsys.Saml2.StubIdp/Endpoints/ArtifactResolveEndpoints.cs`** — `MapArtifactResolveEndpoints(this IEndpointRouteBuilder)` maps both `POST` routes (named-IdP `/{idpId:guid}/ArtifactResolve` first, then the default `/ArtifactResolve`). The handler reads the body with `XDocument.LoadAsync(context.Request.Body, LoadOptions.None, ct)`, extracts the Artifact text and the `ArtifactResolve` `ID` through `Saml2Namespaces.SoapEnvelope`/`Saml2Namespaces.Saml2P`, decodes Base64 and calls `Saml2ArtifactBinding.PendingMessages.TryRemove(binaryArtifact, out message)`. On success it returns `Results.Content(builder.Create(message!, requestId), "text/html; charset=utf-8", Encoding.UTF8)` (the legacy `Content(...)` default content type, emitted exactly once — `Results.Content` does not re-append the charset). Every failure path (unreadable XML, missing request ID/artifact, invalid Base64, unknown artifact) logs a `LogWarning` scoped to the request ID/artifact — never the message payload — and returns HTTP 500 (see deviations).
- **`Program.cs`** — `app.MapArtifactResolveEndpoints()` after `app.MapCurrentConfigurationEndpoints()`; **`Services/StubIdpServiceCollectionExtensions.cs`** — `ArtifactResponseBuilder` registered as a singleton (stateless, no dependencies).
- **Tests**:
  - `Services/ArtifactResponseBuilderTests.cs` (new, 8 cases): envelope names/namespaces (SOAP `Envelope` wrapping a protocol `ArtifactResponse` with the assertion default namespace, fixed `Issuer` literal and success `StatusCode`), fresh non-empty response ID (two builds differ), `InResponseTo` echo, `IssueInstant` SAML timestamp form (`^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$` plus a near-now range), verbatim embedded message XML, no `Signature` when unsigned, and the signing branch — a `Saml2LogoutResponse` with the bundled signing certificate embeds an enveloped `ds:Signature` (RSA-SHA256, `Reference` URI `#<message ID>`, matching `X509Certificate`) that is verified valid via `SignedXmlWithIdFix.CheckSignature(cert, verifySignatureOnly: true)`, plus null-argument guards.
  - `Endpoints/ArtifactResolveTests.cs` (new, `WebApplicationFactory<Program>`, 4 cases): a 2-route theory seeds `PendingMessages` with a known artifact + real `Saml2LogoutResponse` and asserts 200, `text/html` + `utf-8`, a well-formed envelope whose `InResponseTo` echoes the request ID and whose body contains the exact `message.ToXml()`; a 2-route theory asserts an unknown artifact → 500. Seeded items are removed in a `finally` (and each test uses a fresh random artifact) to avoid shared static-state leakage.

### As-built deviations

- **Status-code pages vs. POST 500:** the pre-existing Task01 `UseStatusCodePagesWithReExecute("/not-found")` re-executes any empty-body 4xx/5xx. Task08's GET-based 500 re-execution happens to keep status 500 (it renders the NotFound page body); a **POST** re-execution to `/not-found` surfaces as **400 Bad Request** instead. To match the legacy thrown-failure 500 exactly, the endpoint disables `IStatusCodePagesFeature` (`.Enabled = false`) before returning the empty 500, so the client receives a plain 500 with no HTML body.
- **Logger category:** the endpoints class is `static`, so `ILogger<ArtifactResolveEndpoints>` is not a legal type argument. `ILoggerFactory` is injected instead and a category logger is created with the literal name `"Sustainsys.Saml2.StubIdp.Endpoints.ArtifactResolveEndpoints"`, preserving a meaningful structured-log category.
- **No new package:** XML (`XDocument`/`XmlConvert`), signing (`XmlHelpers`/`SignedXml`) and `Saml2Id` all come from the .NET 10 shared framework and the pinned `Sustainsys.Saml2` 2.11.0 / transitive `Microsoft.IdentityModel.Tokens.Saml2`, as specified.

### Carry-overs

- **Task15**: the full route matrix should include both `ArtifactResolve` shapes; the end-to-end artifact round trip (create a `Saml2ArtifactBinding` artifact, POST the SOAP resolve, assert the message round-trips) is deferred there. This task already covers the success/500 status, the exact `text/html; charset=utf-8` content type and the signed/unsigned envelope construction.
- **Task16**: nothing new to document beyond the existing accepted NU1903/NU1904 advisories.
