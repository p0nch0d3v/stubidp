# Task11 — Home page and SSO protocol endpoint

## Goal and scope

Implement home UI and SSO send/receive behavior while splitting interactive form submission from non-circuit protocol requests. External SP POSTs must not require antiforgery tokens.

## Implementation

### Page and interactive island

Create `Components/Pages/Home.razor` at `/` and `/{idpId:guid}` as static SSR. Construct `HomePageModel` from options, apply tenant config from `ITenantConfigurationStore` (ACS, audience, description, NameId reset, HideDetails), and unbind Redirect-binding AuthnRequest from request query using `HttpContext.ToHttpRequestData(...)`. Populate `InResponseTo`, ACS override, RelayState, issuer audience, and pretty AuthnRequest XML; clear model errors for inbound protocol messages. Render `AssertionForm.razor` as `@rendermode InteractiveServer`, plus details and `AboutCard`. Preserve the kentor.se migration and HTTP-to-HTTPS information banners' legacy conditions.

`AssertionForm.razor` uses `EditForm`, `DataAnnotationsValidator`, dynamic `AttributeStatementModel` rows (add/remove), and a tenant user picker using stored configuration. Selecting a user fills NameId and associated attributes. Use JS interop for remembered NameId cookie and optional `document.write` only for auto-post binding. Redirect binding navigates to the library-generated Location using `NavigationManager.NavigateTo(location, forceLoad: true)`. POST/Artifact binding writes the library-generated auto-submit HTML without rewriting its payload.

### Protocol POST endpoint

Map `POST /` and `POST /{idpId:guid}`. Read `Request.Form` manually; do not attach antiforgery middleware/metadata because external SAML SPs submit directly. If form contains `SAMLRequest`, unbind it as a POST-binding AuthnRequest and return `RazorComponentResult<Home>` with prefilled values. Otherwise bind fields to the form model, validate DataAnnotations server-side, and either return `binding.Bind(response).ToResult()` or a `RazorComponentResult<Home>` with errors. Make the Home component parameters/cascading values sufficient to render validation without relying on a live circuit.

Before: MVC GET and POST share `HomeController.Index`; POST model binding distinguishes SAML receive from response form. After: static SSR component handles GET, minimal POST endpoint explicitly branches on `SAMLRequest` and form validity.

## Test phase

Add bUnit tests for default/pre-filled fields, add/remove attribute statements, selecting a user, DataAnnotations validation preventing invalid submit, and HideDetails behavior. Integration tests:

- GET `/` and `/{guid}` return 200.
- GET with deflated Redirect `SAMLRequest` prefills InResponseTo, ACS, RelayState, audience.
- POST form containing `SAMLRequest` returns 200 and prefilled page.
- Valid redirect-binding response POST returns 302 and `Location` contains `SAMLResponse`.
- Valid POST-binding response returns auto-post HTML whose form action is the ACS URL and contains `SAMLResponse`.
- Invalid response form returns 200 with validation text; both route variants are exercised.

Use actual Sustainsys binding APIs to build/deflate requests and decode responses; avoid brittle assertions against generated IDs. Run `dotnet test new/StubIdp.slnx`.

## Before/after and test sketches

```csharp
// Before (MVC GET/POST share one controller action)
if (ModelState.IsValid) return binding.Bind(model.ToSaml2Response()).ToActionResult();
return View(model);

// After (new/src/Sustainsys.Saml2.StubIdp)
app.MapPost("/", HandleExternalSamlPost);
app.MapPost("/{idpId:guid}", HandleExternalSamlPost);
// HandleExternalSamlPost branches on form.ContainsKey("SAMLRequest"), then returns IResult or RazorComponentResult<Home>.
```

Package pins: `Sustainsys.Saml2` 2.11.0, `bUnit` 2.11.3, and integration `Microsoft.AspNetCore.Mvc.Testing` 10.0.12; remaining test versions are from Task01.

```csharp
// Unit/component
var cut = RenderComponent<AssertionForm>(p => p.Add(x => x.Model, prefillingModel));
Assert.Contains(prefillingModel.NameId, cut.Markup);

// Integration
using var response = await client.GetAsync("/");
Assert.Equal(HttpStatusCode.OK, response.StatusCode);
```

## Status

✅ **done** — build 0 errors (only the accepted transitive NuGet advisories), **194/194 unit + 88/88 integration** tests green (10 new bUnit + 16 new integration). Live Kestrel smoke check additionally verified: both banners' host/scheme conditions, the default-tenant user picker on `/`, `initially-hidden` + `display:none` details on the `HideDetails` tenant, the tenant navbar menu on named routes, the 302 redirect-binding `Location` (signed, `SAMLResponse` + `SigAlg` + `Signature`) and the POST-binding auto-post HTML (`text/html; charset=utf-8`, form action = ACS).

### As-built

- **`Components/Pages/Home.razor`** (replaces the Task01 placeholder) — static SSR at `/` and `/{idpId:guid}`, `@layout MainLayout`. Parameters: `IdpId` (route), `Model` (pre-built `HomePageModel` supplied by the POST endpoint; `null` on GET), `ValidationErrors` (invalid-POST errors). Cascaded `HttpContext` drives the GET flow and the banner conditions (`Request.Host.Host == "stubidp.kentor.se"`; `== "stubidp.sustainsys.com" && Scheme == "http"`), preserved verbatim including the legacy "accross" typo. GET builds the model through `HomePageModelFactory.CreateAsync` (options defaults → tenant config → Redirect-binding AuthnRequest from the query). The user-picker configuration is loaded for `IdpId ?? store.DefaultTenantId` — the legacy `ViewIndex.js` fetched `Manage/CurrentConfiguration`, whose default route resolves the default tenant — and the island's hide-details flag follows that configuration when present. Tagline, card, paragraphs and the fresh-GUID "create your own IDP tenant" link ported; `AboutCard` composed **outside** the island (Task10 carry-over). Legacy Home sets no `ViewBag.Title`, so no page heading.
- **`Components/Shared/AssertionForm.razor`** — the `InteractiveServer` island. `EditForm` + `DataAnnotationsValidator` over an `EditContext` created from the assertion model; `ValidationErrors` (keyed by legacy MVC field names, incl. `AssertionModel.AttributeStatements[i].Type/Value`) are seeded into a `ValidationMessageStore` in `OnInitialized`, so invalid-POST validation renders **without a live circuit** and forces the details visible (legacy `ViewIndex.js`). Dynamic attribute rows (add/remove buttons), tenant user picker (`select#userList`; selecting a user fills NameId, replaces the attribute rows and shows the description; the empty placeholder clears them), remembered-user restore on first render via `stubIdp.readRememberedUser`. Submit: `stubIdp.rememberUser(selectedUserId)` cookie, then `AssertionModel.ToSaml2Response(urlResolver, certificate)` — the circuit has no ambient `HttpContext`, so the request shape captured during prerendering (`RequestScheme/RequestHost/RequestPathBase/RequestPath` parameters) is rebuilt into a `DefaultHttpContext` for a `StubIdpUrlResolver` instance and the singleton `CertificateService`'s host-aware selection. Redirect/Artifact binding → `NavigationManager.NavigateTo(commandResult.Location.OriginalString, forceLoad: true)`; POST binding → `stubIdp.writeAutoPostForm(commandResult.Content)` — the library payload is never rewritten. Show Details toggles the row visibility and calls `stubIdp.showDetails(true)`. Inputs carry the legacy MVC field names (`AssertionModel.*`, indexed attribute rows) and ids (`AssertionModel_*`), so a native (non-circuit) form POST binds to the protocol endpoint.
- **`Services/HomePageModelFactory.cs`** — ports `HomeController.ReadCustomIdpConfig` + `HandleReceivedAuthnReqest` with explicit dependencies. Both legacy orders preserved: GET applies tenant config **before** the AuthnRequest (request overrides tenant); POST receive applies the AuthnRequest **before** tenant config (tenant overrides request), and only when a message was received. The legacy audience-override-gated-on-ACS-URL quirk is preserved verbatim. `ModelState.Clear()` has no port equivalent: the protocol message is never bound to the form model, so no form errors exist to clear.
- **`Endpoints/HomeEndpoints.cs`** — `POST /{idpId:guid}` (first) and `POST /`, **no antiforgery metadata** (external SPs POST directly; the middleware only validates opted-in endpoints). Manual `ReadFormAsync`; `form.ContainsKey("SAMLRequest")` → `CreateFromReceivedRequestAsync` → `RazorComponentResult<Home>` pre-filled; otherwise manual binding of the legacy MVC field names (indexed attribute rows via regex; empty strings → null as MVC does), `Validator.TryValidateObject` with `validateAllProperties` on the assertion plus per-row validation, valid → `Saml2Binding.Get(ResponseBinding).Bind(response).ToResult()`, invalid → recreate a null assertion from options (legacy parity) and `RazorComponentResult<Home>` with the errors. An unparseable `ResponseBinding` value blocks the submit like the legacy model-binding error. The endpoints carry route `Order = -1` because the razor page endpoints for the same URLs also accept POST (static-SSR form handling) — without it the request is an `AmbiguousMatchException`; GET keeps routing to the page.
- **`Models/TenantUserModel.cs` + `IdpConfigurationModel.UserList`** — the picker's data model (`DisplayName`, `Description`, `Assertion` reusing `AssertionModel`), parsed leniently from the tenant JSON (missing/non-array/invalid → empty), replacing the legacy JS consumption of the `CurrentConfiguration` JSON.
- **`wwwroot/js/site.js`** — added `stubIdp.writeAutoPostForm(html)` (`document.open/write/close`) for the POST-binding auto-submit; the Task10 helpers are wired as planned.
- **`Components/Routes.razor`** — **fix of a latent Task10 gap discovered here:** `RouteView` does *not* cascade `RouteData` (verified against the framework source), so `MainLayout`'s ambient-route-value fallback never received the `idpId` in the running app. The `RouteView` is now wrapped in `<CascadingValue Value="routeData">`; the named-route tenant navbar menu renders (asserted in the new integration test). Task10's as-built note corrected.
- **`Program.cs`** — `app.MapHomeEndpoints()` before `MapRazorComponents`; `_Imports.razor` gained the `Models` using.
- **Tests**:
  - `Components/Shared/AssertionFormTests.cs` (new, 10 bUnit cases, `BunitContext` + loose JS interop): default pre-filled fields (ACS/NameId/SessionIndex 42/binding radios); protocol pre-fill (InResponseTo/ACS/RelayState/audience/`pre.xml`); add/remove attribute rows; user selection fills NameId + 3 attribute rows + description; placeholder clears them; DataAnnotations validation blocks an invalid submit (required messages render, remember-user JS never invoked); server-side `ValidationErrors` render without a submit incl. row errors and force details visible; HideDetails hides rows (`initially-hidden` + `display:none`) and Show Details reveals them; without HideDetails rows start visible; remembered-user cookie restore.
  - `Endpoints/HomeEndpointTests.cs` (new, 16 integration cases, `WebApplicationFactory<Program>` with `AllowAutoRedirect = false`): GET 200 on both shapes; named-tenant description + tenant navbar menu; GET with a deflated Redirect-binding `SAMLRequest` (built via `Saml2Binding.Get(HttpRedirect).Bind`) prefills InResponseTo/ACS/RelayState/issuer on both shapes; POST-binding `SAMLRequest` (fields extracted from the library-generated auto-post HTML) → 200 pre-filled on both shapes + tenant config applied after receive on the named tenant; valid redirect-binding response POST → 302, `Location` = ACS + `SAMLResponse` + `RelayState`, inflated payload is a `Response` with the right `Destination`/`InResponseTo`; valid POST-binding response → auto-post HTML with form action = ACS and a decodable `SAMLResponse`; invalid form → 200 with "The Subject NameId field is required."; empty form → 200 with configuration defaults. Both route variants exercised throughout; no assertions against generated IDs except where the pre-fill echoes the request's own `Id`.

### As-built deviations / notes

- **POST re-render is a layout-wrapped HTML fragment.** `RazorComponentResult<Home>` honors the `@layout` directive (the navbar renders — verified live) but does not render the `App.razor` document shell, so the re-rendered page carries no `blazor.web.js` and its island cannot start a circuit. This is the task's prescribed design ("render validation without relying on a live circuit"); the form still works non-interactively: it renders `method="post" action="/"`, the legacy field names and an antiforgery token the protocol endpoint ignores, so a native POST submits back to the endpoint. Interactive submits happen on the GET-rendered page. The re-rendered layout also receives no cascaded `RouteData`, so the tenant navbar menu is absent on named-route POST re-renders (present on GET).
- **Route order:** the minimal POST endpoints need `Order = -1` to win over the razor page endpoints, which accept POST for static-SSR form handling (see as-built above).
- **Library auto-post HTML is not strict XML** (unclosed `<meta>` in the CSP head) — the tests extract the hidden fields/form action with regexes instead of an XML parser; the decoded SAML payloads are parsed as XML.
- **`InputRadio` binding** requires an `InputRadioGroup` (`@bind-Value` on the group, `Value` on each radio); the task sketch's standalone `@bind-Value` + `Value` combination is a Razor compile error.
- **bUnit JS interop** defaults to strict mode; the test class uses `JSRuntimeMode.Loose` with explicit setups where invocations are asserted.
- **Redirect-following:** the factory client is created with `AllowAutoRedirect = false` — the redirect-binding response 302s to the external SP ACS, which the test host cannot serve.

### Carry-overs

- **Task12**: the Logout receive page follows the same static-SSR + minimal-POST split; the `RouteData` cascade in `Routes.razor` is now in place for the layout's tenant menu. Supply the `"Single Logout"` heading via `SectionContent` (Task10 carry-over).
- **Task13**: the `BlazorDisableThrowNavigationException` decision (Task01 carry-over) is still open; the Home island navigates with `forceLoad: true`, which does not depend on it.
- **Task14**: `TenantUserModel`/`IdpConfigurationModel.UserList` now exist for the picker; the Manage page saves must keep the `UserList` shape intact (the store round-trips raw JSON, so it does).
- **Task15**: the route matrix can now assert the named-GUID tenant navbar on GET (fixed here). If the E2E suite exercises POST-binding receive → submit, note the fragment re-render: the submit leg must be a native form POST to the endpoint (legacy field names), not a circuit interaction.
- **Task16**: document the accepted NU1903/NU1904 advisories (unchanged); the `.select2` CSS rules remain inert (Task10 noted Task11 *may* drop them — kept, no functional impact).
