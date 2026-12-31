# Task15 — Route compatibility matrix and SAML round-trip verification

## Goal and scope

Close route-coverage gaps against `legacy/.../App_Start/RouteConfig.cs`, then verify actual SSO and artifact round trips. Fix discovered mismatches in their implementation task, not by weakening assertions.

## Implementation

Create `tests/Sustainsys.Saml2.StubIdp.IntegrationTests/Compatibility/LegacyRouteMatrixTests.cs`. Enumerate default and named-GUID routes for `/`, `/Logout`, `/DiscoveryService`, `/Metadata`, `/Metadata/BrowserFriendly`, `/Federation`, `/Federation/BrowserFriendly`, `/Certificate`, `/Manage/CurrentConfiguration`, and `/Manage?idpId=...`; include POST `/ArtifactResolve` for both forms. Add `/Manage` query handling. For each, assert status, content type, and required Location/header semantics; use `GET` or `POST` according to legacy route/action behavior rather than accepting accidental 404/405.

Add `SsoRoundTripTests.cs`:

1. Create a Sustainsys `Saml2AuthenticationRequest`, bind it with Redirect, and GET the resulting URL from the test client.
2. Assert form prefill includes request ID and expected issuer/ACS.
3. Submit an assertion form with a chosen Redirect or POST binding. Decode/inflate returned SAMLResponse according to binding.
4. Parse response XML and verify signature against the public certificate returned by `/Certificate` (also exercise `/{guid}/Certificate` where applicable).
5. Verify `InResponseTo`, issuer, NameId, audience, and ACS.

Add artifact round-trip coverage: generate an artifact-bound response, obtain/retain the artifact in pending state, submit SOAP ArtifactResolve, and validate returned ArtifactResponse and embedded signed response. Isolate static `PendingMessages` entries and clear them in `finally`.

Example route matrix data:

```csharp
public static TheoryData<string, string> GetRoutes => new()
{
    { "GET", "/Metadata" },
    { "GET", $"/{TenantId:D}/Metadata" },
    { "GET", "/Federation/BrowserFriendly" },
    { "GET", $"/{TenantId:D}/Manage/CurrentConfiguration" },
};
```

Extend it to every route/action and assert MIME type per `PLAN.md` (not one blanket type).

## Test phase

The compatibility and end-to-end tests are the task output. Run `dotnet test new/StubIdp.slnx`; all routes and both round trips must pass with a clean test data directory. Confirm all named routes use `{idpId:guid}` and no changes were made under `legacy/`.

## Before/after and test sketches

```csharp
// Before (legacy MVC route definition)
routes.MapRoute("Default", "{controller}/{action}/{id}", defaults);

// After (new/src/Sustainsys.Saml2.StubIdp endpoint registrations)
app.MapGet("/Metadata", MetadataHandler);
app.MapGet("/{idpId:guid}/Metadata", NamedMetadataHandler);
```

Package pins: no package additions; use xunit 2.9.3, Microsoft.NET.Test.Sdk 18.10.1, MVC.Testing 10.0.12, and coverlet.collector 10.1.0 as pinned in Task01.

```csharp
// Unit/helper test
Assert.Equal($"/{tenantId:D}/Metadata", routeBuilder.BuildNamedMetadataPath(tenantId));

// Integration matrix example
using var response = await client.GetAsync($"/{tenantId:D}/Metadata");
Assert.Equal(HttpStatusCode.OK, response.StatusCode);
Assert.Equal("application/samlmetadata+xml", response.Content.Headers.ContentType!.MediaType);
```

## Status

✅ done — build 0 errors, 230/230 unit + 174/174 integration tests green (404 total).

The compatibility matrix (`LegacyRouteMatrixTests`) enumerates every legacy public route in both
shapes (`/` and `/{idpId:guid}`): `/`, `/Logout`, `/DiscoveryService`, `/Metadata`,
`/Metadata/BrowserFriendly`, `/Federation`, `/Federation/BrowserFriendly`, `/Certificate`,
`/Manage/CurrentConfiguration`, `/Manage` (+ `?idpId=`), `/{guid}` variants, and POST
`/ArtifactResolve`. Each asserts the exact legacy media type per route (per PLAN.md §1.2/§1.4,
not one blanket type) plus the required Location/header semantics, and confirms the
`{idpId:guid}` constraint keeps non-GUID segments from reaching any handler.

The end-to-end suite (`SsoRoundTripTests`) covers: Redirect-binding AuthnRequest → GET `/`
prefilled form → submit → decoded/inflated SAMLResponse → XML-signature verification against
the `/Certificate` download (exercising both default and named-GUID certificate routes);
`InResponseTo`, issuer (`saml:Issuer` namespace), NameId, audience, and ACS assertions; plus
an artifact round trip through Task09's ArtifactResolve endpoint with the static
`PendingMessages` dictionary cleared in `finally`.

## As-built notes

- Redirect-binding responses carry the signature in the query (`SigAlg`/`Signature`), not as
  an enveloped XML signature, so `VerifyResponseXmlSignature` (enveloped XML) only runs for
  the HTTP POST binding; `AssertRedirectBindingSignature` covers Redirect.
- The response's `<Issuer>` lives in the SAML assertion namespace (`urn:oasis...:assertion`),
  not the protocol namespace — `root.Element(Saml2 + "Issuer")`.
- POST to an unmatched non-GUID route is rejected by Blazor's antiforgery middleware with
  400 before routing completes (GET gives 404); both confirm the handler is never reached,
  which is what the `{idpId:guid}` constraint requires — the matrix asserts a client error
  (4xx), not specifically 404.
- The ArtifactResolve route is built as `route.TrimEnd('/') + "/ArtifactResolve"` so the
  default route (`/`) doesn't double-slash into `//ArtifactResolve`.

## Carry-over items (to Task16)

- None for production code. Task16 remains: final cleanup, docs, and release readiness
  (transitive NU1903/NU1904 advisories documented, libman restore wired into build, README
  for `new/`, `.gitignore` decisions).
