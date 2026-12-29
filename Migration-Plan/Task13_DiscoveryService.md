# Task13 — Discovery Service

## Goal and scope

Port Discovery Service UI and its redirect behavior, preserving URL composition (`?` versus `&`) and both route shapes.

## Implementation

Create `Components/Pages/DiscoveryService.razor` for `/DiscoveryService` and `/{idpId:guid}/DiscoveryService`. Bind `DiscoveryServiceModel` fields from query on GET: `isPassive`, `return`, `returnIDParam`, and `SelectedIdp`. Defaults are `returnIDParam=entityID` and `SelectedIdp` equal to the resolved metadata URL. Display entity ID and form controls on ordinary GET.

For GET `isPassive=true` and all POSTs, redirect to the `return` value with `returnIDParam=SelectedIdp`; append `&` when `return` already contains `?`, otherwise append `?`. Preserve the legacy string-composition behavior and do not silently normalize/encode away the consumer's supplied return URL. Choose a minimal API redirect endpoint for POST/passive branches if needed to guarantee exact status and Location; keep the page component responsible for the normal GET form. Document this split next to endpoint registration. If implementing static SSR redirect via `NavigationManager`, catch/allow its `NavigationException` only in the framework-supported SSR flow.

Before: MVC `DiscoveryServiceController.Index` checks `isPassive || POST`, composes delimiter, then redirects; ordinary GET returns the view. After: static SSR component handles ordinary GET while a minimal endpoint or documented static SSR redirect handles both redirect branches.

## Test phase

Add bUnit tests for the default form, entity ID display, and default `returnIDParam`/`SelectedIdp`. Integration tests assert:

- GET `/DiscoveryService` returns 200 and form.
- GET `?isPassive=true&return=https%3A%2F%2Fsp.example%2Fdiscovery` returns 302 with `Location` containing `?entityID=` and selected metadata URL.
- POST to default and named routes returns 302; a `return` URL already containing a query uses `&entityID=` rather than a second `?`.

Run `dotnet test new/StubIdp.slnx`; assert decoded Location parameters and also the raw delimiter behavior required for compatibility.

## Before/after and test sketches

```csharp
// Before (MVC controller composes redirect string)
var delimiter = model.return.Contains("?") ? "&" : "?";
return Redirect($"{model.return}{delimiter}{model.returnIDParam}={model.SelectedIdp}");

// After (new/src/Sustainsys.Saml2.StubIdp/Endpoints or SSR redirect handler)
var delimiter = returnUrl.Contains('?') ? "&" : "?";
return Results.Redirect($"{returnUrl}{delimiter}{returnIdParam}={selectedIdp}");
```

Package pins: no additional packages; use `bUnit` 2.11.3 for component tests and existing xUnit 2.9.3 / MVC.Testing 10.0.12 pins.

```csharp
// Unit/component
var cut = RenderComponent<DiscoveryService>(p => p.Add(x => x.Model, model));
Assert.Contains("entityID", cut.Markup);

// Integration
using var response = await client.GetAsync("/DiscoveryService?isPassive=true&return=https%3A%2F%2Fsp.example%2Fdiscovery");
Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
Assert.Contains("?entityID=", response.Headers.Location!.OriginalString);
```

## Status

✅ **done** — build 0 errors (only the accepted transitive NuGet advisories), **214/214 unit + 123/123 integration** tests green (13 new factory unit + 4 new bUnit + 15 new integration).

### As-built

- **`Components/Pages/DiscoveryService.razor`** — static SSR at `/DiscoveryService` and `/{idpId:guid}/DiscoveryService`, `@layout MainLayout`, the heading supplied through `<SectionContent SectionName="page-heading">` with the **legacy `ViewBag.Title` spelling preserved verbatim: `"Disovery Service"`** (the typo is externally visible). Port of `Views/DiscoveryService/Index.cshtml`: the intro paragraph with the OASIS idp-discovery-protocol PDF link, the SP entity ID **displayed as text** (legacy `Html.DisplayFor`, not an input — it is never posted back), the `return` / `returnIDParam` / `SelectedIdp` text inputs with the legacy field names, ids, labels (`SP Entity ID`, `Return URL to SP`, `Return ID Param`, `Entity ID of Selected Idp`) and `col-md-8 form-control` classes, the `id="submit"` "Redirect back to SP" button, and `AboutCard` after the card inside the `<div class="container">`. A **plain static `<form method="post">`** (no `EditForm`, no antiforgery — hard rule 4, the Task12 pattern) whose action is `StubIdpUrlResolver.RootUrl.PathAndQuery + "DiscoveryService"` (legacy `Html.BeginForm()` posts to the current URL; the tenant GUID segment is preserved on named routes). `[Parameter] DiscoveryServiceModel? Model` is supplied by the GET endpoint; when null the page binds the fields itself from the cascaded `HttpContext` query through the factory. The `IdpId` route parameter is declared (the Task11/Task12 router requirement). The legacy `ValidationMessageFor` spans are dropped with the jQuery validation stack (Task10 decision, same as the Task12 panels); the legacy controller never checked `ModelState` anyway.
- **`Services/DiscoveryServiceModelFactory.cs`** — the manual equivalent of the legacy MVC model binding, shared by the page and the endpoints (the `HomePageModelFactory` pattern). `CreateFromQuery` (GET) and `CreateFromForm` (POST, form-before-query — the MVC value-provider order) start from `DiscoveryServiceModel.Create(urlResolver)` (defaults `returnIDParam=entityID`, `SelectedIdp` = resolved metadata URL) and override a field **only when its key is present**; a present-but-empty value binds as null (the MVC empty-string-to-null conversion, overriding the default), an absent key keeps the default. Both collections are case-insensitive like the MVC value providers. `isPassive` binds via `bool.TryParse` (unparseable/empty → false — the legacy controller ignored the binding error and only tested the value). Null-argument guards on both public methods.
- **`Endpoints/DiscoveryServiceEndpoints.cs`** — `GET/POST /{idpId:guid}/DiscoveryService` (named first) and `GET/POST /DiscoveryService`, all with route `Order = -1` so they win over the razor page endpoints (the Task11/Task12 pattern), **no antiforgery metadata** (the legacy discovery form posted without a token; external consumers POST directly). GET binds from the query: `isPassive` → the composed redirect, otherwise `RazorComponentResult<DiscoveryService>` with the bound `Model` (the page component stays responsible for the ordinary-GET form). POST reads the form manually (`ReadFormAsync`, `HasFormContentType`-guarded), binds form-with-query-fallback and **always** redirects (legacy parity — no `ModelState` check). The composition is the legacy raw string concatenation: `return + (return.Contains('?') ? "&" : "?") + returnIDParam + "=" + SelectedIdp`, returned via `Results.Redirect(...)` (302, `Location` byte-for-byte, no encoding/normalization). A null `return` throws `NullReferenceException` → 500, exactly like the legacy controller.
- **`Program.cs`** — `app.MapDiscoveryServiceEndpoints()` after `MapLogoutEndpoints()`, with the split documented next to the registration (redirect branches in the minimal endpoints for the exact raw `Location`; ordinary GET re-renders the page; no `NavigationManager`/`BlazorDisableThrowNavigationException` dependency).
- **Tests**:
  - `Services/DiscoveryServiceModelFactoryTests.cs` (new, 13 unit cases): empty query keeps the protocol defaults; named-route `SelectedIdp` default carries the tenant GUID; all five fields bind from the query; present-but-empty values bind null over the defaults; `isPassive` parsing theory (`true`/`True` → true, `false`/`yes`/empty → false); form wins over query with query fallback; empty form value → null; null-argument validation of both factory methods.
  - `Components/Pages/DiscoveryServiceTests.cs` (new, 4 bUnit cases, `BunitContext`): default form (defaults in the `#returnIDParam`/`#SelectedIdp` inputs, legacy labels, `method="post"` action `/DiscoveryService`, submit button text); entity ID displayed as text in the label's form group and **not** an input; named route roots the form action and `SelectedIdp` at the tenant; with no supplied model the page binds the fields from the cascaded `HttpContext` query (`AddCascadingValue(context)`). Stub `IHttpContextAccessor`/`StubIdpUrlResolver` pair per test (the `AboutCard`/logout-panel pattern).
  - `Endpoints/DiscoveryServiceEndpointTests.cs` (new, 15 integration cases, `WebApplicationFactory<Program>` with `AllowAutoRedirect = false`): ordinary GET both shapes → 200 form with defaults and tenant-rooted action; passive GET both shapes with the task's exact query (`?isPassive=true&return=https%3A%2F%2Fsp.example%2Fdiscovery`) → 302, `Location` asserted as the **exact raw string** `https://sp.example/discovery?entityID={metadataUrl}` and as the decoded `entityID` parameter (`QueryHelpers.ParseQuery`); passive GET with a query already in `return` → `&entityID=` (no second `?`); passive GET honors custom `returnIDParam`/`SelectedIdp` verbatim; `isPassive=false` → 200 form; POST both shapes → 302 exact composed `Location`; POST with only `return` (query already present) → `&entityID=` plus the defaults incl. the tenant GUID in `SelectedIdp` on named routes; POST form value wins over query; passive GET and POST preserve an uppercase host and `%7E` in the return URL byte-for-byte (the regression guard against Uri-based normalization).

### As-built deviations / notes

- **Minimal-endpoint variant chosen for both redirect branches; `BlazorDisableThrowNavigationException` stays `true` (Task01 carry-over closed).** Verified against the .NET 10 source (`RemoteNavigationManager.NavigateToCore`): during static SSR **both** the `NavigationException` path and the flag-disabled `_onNavigateTo` path pass the target through `ToAbsoluteUri(uri).AbsoluteUri` — `System.Uri` normalization (percent-decoding of unreserved octets, host/scheme lowercasing, …) that would silently rewrite the consumer-supplied return URL, which the task explicitly forbids. `Results.Redirect(rawString)` writes the `Location` header byte-for-byte with status 302 (the Task04/Task12 precedent), so the redirect branches live in the minimal endpoints and the flag is not depended on; no csproj change was needed.
- **Ordinary GET is a layout-wrapped fragment, not the full document.** Because routing cannot branch on the query string, the `Order = -1` GET endpoint serves *all* GETs: passive → 302, ordinary → `RazorComponentResult<DiscoveryService>` with the bound model. `RazorComponentResult` honors `@layout` (navbar renders) but not the `App.razor` document shell, and cascades no `RouteData` — the same consequences Task11 recorded for its POST re-renders (no `<head>` CSS links, no tenant navbar menu on the re-rendered named-route page). The page component still owns the form; the task's GET gate (200 + form) passes.
- **Legacy quirks preserved:** the `"Disovery Service"` heading typo; `entityID` display-only (never posted back); no server-side validation on POST (the legacy controller never checked `ModelState`); a missing/null `return` on a redirect branch throws → 500 like the legacy `model.@return.Contains("?")`.
- **Razor verbatim-identifier property access** (`Model.@return`) is written with explicit expressions (`value="@(Model.@return)"`) so the C# `@return` identifier parses cleanly in markup.

### Carry-overs

- **Task14**: none new — the `BlazorDisableThrowNavigationException` decision is closed (kept `true`); the interactive Manage page does not depend on it.
- **Task15**: the route matrix can assert `/DiscoveryService` and `/{guid}/DiscoveryService`: ordinary GET → 200 `text/html` with the form fields (note the fragment re-render — assert the form, not the document shell), passive GET → 302, POST → 302. The raw `Location` composition (`?` vs `&`, no normalization) is already locked by the Task13 integration tests.
- **Task16**: accepted NU1903/NU1904 advisories unchanged; document that the csproj keeps `BlazorDisableThrowNavigationException=true` because no surface depends on `NavigationManager` static-SSR redirects (all protocol redirects are minimal endpoints).
