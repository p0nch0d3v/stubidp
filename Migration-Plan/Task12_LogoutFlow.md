# Task12 — Logout flow: receive, initiate, and respond

## Goal and scope

Port logout receive screens as static SSR and protocol emissions as minimal API endpoints, with both default and GUID-prefixed routes.

## Implementation

Create `Components/Pages/Logout.razor` for `/Logout` and `/{idpId:guid}/Logout`. Access the current `HttpContext` via cascading parameter and adapt it with `ToHttpRequestData`. When there is no SAML message, render `InitiateLogoutForm` with values bound from query fields (legacy `TryUpdateModel` behavior). For `LogoutRequest`, unbind and render `RespondToLogoutPanel` with pretty XML, InResponseTo, RelayState from query/form, and destination `new Uri(new Uri(issuer + "/"), "Logout")`. For `LogoutResponse`, render `ReceivedLogoutResponsePanel` with status and pretty XML. Unknown message XML must fail with HTTP 500 to preserve legacy behavior.

Create components under `Components/Logout/`. Keep all displayed XML encoded by Razor; do not use raw markup. Models remain DataAnnotations-compatible.

Map `POST /Logout/InitiateLogout`, `POST /{idpId:guid}/Logout/InitiateLogout`, `POST /Logout/RespondToLogoutRequest`, and `POST /{idpId:guid}/Logout/RespondToLogoutRequest`. Read and validate posted models, construct request/response with injected model services, bind using HttpRedirect, and return `CommandResult.ToResult()`.

Before: `LogoutController.Index` unbinds and selects one of three MVC views; separate POST actions call `.ToActionResult()`. After: one static SSR component selects one of three child panels and four minimal API routes emit Redirect binding responses.

## Test phase

Add bUnit tests verifying all three panels render their supplied values (InResponseTo, RelayState, DestinationUrl, status, and XML). Integration tests should generate real Redirect-binding messages:

- GET `/Logout?SAMLRequest=...` with LogoutRequest displays InResponseTo.
- GET with LogoutResponse displays success status.
- POST InitiateLogout returns 302 with `SAMLRequest` in Location.
- POST RespondToLogoutRequest returns 302 with `SAMLResponse` and `RelayState` in Location.
- Verify named GUID route variants and unknown XML -> 500.

Run `dotnet test new/StubIdp.slnx`; assert semantic query values rather than ordering except where legacy explicitly requires ordering.

## Before/after and test sketches

The snippet below is illustrative pseudo-code for panel selection; real rendering uses Razor
components rather than returned render values.

```csharp
// Before (MVC action returns a named view)
return View("RespondToLogout", model);

// After (new/src/Sustainsys.Saml2.StubIdp/Components/Pages/Logout.razor)
return messageName switch
{
    "LogoutRequest" => RenderRespondToLogout(model),
    "LogoutResponse" => RenderReceivedLogoutResponse(model),
    _ => throw new InvalidOperationException()
};
```

Package pins: no additional runtime packages; use Sustainsys.Saml2 2.11.0, bUnit 2.11.3, and the Task01 xUnit/integration test pins.

```csharp
// Unit/component
var cut = RenderComponent<RespondToLogoutPanel>(p => p.Add(x => x.Model, model));
Assert.Contains(model.InResponseTo, cut.Markup);

// Integration
using var response = await client.GetAsync("/Logout?SAMLResponse=" + encodedResponse);
Assert.Equal(HttpStatusCode.OK, response.StatusCode);
```

## Status

✅ **done** — build 0 errors (only the accepted transitive NuGet advisories), **197/197 unit + 108/108 integration** tests green (3 new bUnit + 20 new integration).

### As-built

- **`Components/Pages/Logout.razor`** — static SSR at `/Logout` and `/{idpId:guid}/Logout`, `@layout MainLayout`, the `"Single Logout"` heading supplied through `<SectionContent SectionName="page-heading">` (the Task10 carry-over). Cascaded `HttpContext` is adapted with `ToHttpRequestDataAsync(includeForm: true)` so both redirect-binding (query) and POST-binding (form) messages unbind; `Saml2Binding.Get` then selects the child panel. A private `LogoutState` enum drives a three-way `@if` (no message → `InitiateLogoutForm`, `LogoutRequest` → `RespondToLogoutPanel`, `LogoutResponse` → `ReceivedLogoutResponsePanel`). `LogoutRequest` → `Saml2LogoutRequest.FromXml` for `InResponseTo` and `new Uri(new Uri(issuer + "/"), "Logout")` for the destination, `RelayState` read as `Query["RelayState"] ?? Form["RelayState"]` (exact legacy order), with the form fallback guarded by `HasFormContentType` — System.Web's `Request.Form` returns an empty collection on a GET, while ASP.NET Core's `Request.Form` throws without a form content type (an unguarded read 500'd redirect-binding requests without a `RelayState` parameter), XML via `Data.PrettyPrint()`. `LogoutResponse` → status read from `Data["Status"]["StatusCode"].GetAttribute("Value")` and the pretty XML. **Unknown message** (any other `LocalName`) → `throw new InvalidOperationException()` → HTTP 500, preserving the legacy `default:` throw. The no-message branch pre-fills the initiate model from the query string only when query keys are present (legacy `TryUpdateModel` over `Request.QueryString`); `DestinationUrl` is parsed with `Uri.TryCreate` (the legacy `Uri` model binding). The `IdpId` route parameter is declared (see notes) and `AboutCard` is composed after the panel inside the `<div class="container">`, matching the legacy `[col-lg-8 card] + [_About]` layout.
- **`Components/Logout/InitiateLogoutForm.razor`** — port of `InitiateLogout.cshtml`: a **plain static `<form method="post">`** (no `EditForm`, no antiforgery — hard rule 4) posting to `<root>/Logout/InitiateLogout`, with the NameId / Session index / SP Single Logout Url text inputs carrying the legacy field names (`NameId`, `SessionIndex`, `DestinationUrl`). The action path is rooted at `StubIdpUrlResolver.RootUrl.PathAndQuery` so the tenant GUID segment is preserved on named routes.
- **`Components/Logout/RespondToLogoutPanel.razor`** — port of `RespondToLogout.cshtml`: the received request XML in a `<pre class="xml">` (Razor-encoded, not raw markup), plus InResponseTo / Relay State / SP Single Logout Url inputs, posting to `<root>/Logout/RespondToLogoutRequest`; the `LogoutRequestXml` is display-only (the legacy view had no hidden field for it).
- **`Components/Logout/ReceivedLogoutResponsePanel.razor`** — port of `ReceivedLogoutResponse.cshtml`: Response XML in a `<pre class="xml">`, the status value, and a "Logout again" link rooted at `<root>/Logout`.
- **`Endpoints/LogoutEndpoints.cs`** — the POST-binding receive routes `POST /{idpId:guid}/Logout` and `POST /Logout` (route `Order = -1` so they win over the razor page POST endpoints, the Task11 `HomeEndpoints` pattern) re-render `RazorComponentResult<Logout>`; the page itself unbinds the message from the cascaded `HttpContext`. Plus the emission routes `POST /{idpId:guid}/Logout/InitiateLogout` and `POST /{idpId:guid}/Logout/RespondToLogoutRequest` (named routes first) and the two default routes. **No antiforgery metadata** (external SPs / static forms POST directly). Manual `ReadFormAsync`; the initiate handler binds `InitiateLogoutModel` and the respond handler binds `RespondToLogoutRequestModel` (InResponseTo / RelayState / DestinationUrl only — the legacy view never posted the XML), then `ToLogoutRequest`/`ToLogoutResponse(urlResolver, certificates.GetSigningCertificate(context))`, `Saml2Binding.Get(HttpRedirect).Bind(...)` and `.ToResult()` (302). No `ModelState.IsValid` check — the legacy `LogoutController` actions never validated on POST; an empty/invalid form produces the same downstream null → 500 as legacy.
- **`Program.cs`** — `app.MapLogoutEndpoints()` before `MapRazorComponents`.
- **Tests**:
  - `Components/Logout/LogoutComponentsTests.cs` (new, 3 bUnit cases, `BunitContext`): each panel renders its supplied values — initiate form (NameId/SessionIndex/DestinationUrl + action `/Logout/InitiateLogout`), respond panel (InResponseTo/RelayState/DestinationUrl + `pre.xml` + action `/Logout/RespondToLogoutRequest`), received panel (status + `pre.xml` + "Logout again" link `/Logout`). A stub `IHttpContextAccessor`/`StubIdpUrlResolver` pair is registered per test, the `AboutCard` test pattern.
  - `Endpoints/LogoutEndpointTests.cs` (new, 20 integration cases, `WebApplicationFactory<Program>` with `AllowAutoRedirect = false`): GET both shapes with no message → 200 "Initiate Single Logout"; GET with a redirect-binding `LogoutRequest` (built via `Saml2Binding.Get(HttpRedirect).Bind`) → 200 shows InResponseTo and the resolved destination `{issuer}/Logout`; GET with a redirect-binding `LogoutRequest` whose URL carries **only** `SAMLRequest` (no `RelayState` — the NuGet binding always appends one, generating a random value when null, so the URL is rebuilt from the parsed `SAMLRequest` parameter) → 200 respond panel, guarding the `Request.Form`-on-GET regression; GET with a redirect-binding `LogoutResponse` → 200 shows `urn:oasis:names:tc:SAML:2.0:status:Success`; POST-binding `LogoutRequest` / `LogoutResponse` forms (the base64 payload extracted from the auto-post HTML of `Saml2Binding.Get(HttpPost).Bind`) → 200 respond / received panel, the request case echoing the form `RelayState`, guarding the antiforgery-400 regression on external POSTs; POST with no SAML message → 200 initiate form (legacy POST Index parity); POST InitiateLogout → 302 `Location` contains `SAMLRequest=`; POST RespondToLogoutRequest → 302 `Location` contains `SAMLResponse=` and `RelayState=`; a redirect-binding `AuthnRequest` (valid SAML, wrong type) → 500. All route variants exercised.

### As-built deviations / notes

- **The `IdpId` route parameter must be declared on the page even though the URL resolver reads the tenant segment from the request path.** With only the `@page "/{idpId:guid}/Logout"` directive and no matching `[Parameter]`, the Blazor router throws `InvalidOperationException` ("does not have a property matching the name 'idpId'") and the page 500s — the same requirement that put `IdpId` on `Home.razor` in Task11. `[Parameter] public Guid? IdpId { get; set; }` satisfies the router; it is otherwise unused.
- **Razor implicit-expression null-forgiving (`Model="@InitiateModel!"`) is a compile error** (RZ9986, "component attributes do not support complex content"); the null-forgiving is written with the explicit-expression form `Model="@(InitiateModel!)"`.
- **Plain static forms, not `EditForm`.** The legacy `Html.BeginForm` emits are plain `<form method="post">` that native-POST to the protocol endpoints; an `EditForm` would require a circuit (the panels are static SSR) or form binding in the page. The endpoints deliberately carry no antiforgery, so the native POST succeeds.
- **POST-binding receive needs the minimal-API POST routes, not just the page.** The razor page endpoints for `/Logout` carry antiforgery metadata, so `UseAntiforgery()` rejected an external SP's tokenless POST-binding message with a 400 before the page ran (hard rule 4). The `Order = -1` `POST /Logout` / `POST /{idpId:guid}/Logout` routes (the Task11 `HomeEndpoints` pattern) win for POST and re-render the page, which unbinds from the cascaded `HttpContext`; GET keeps routing to the page.
- **The `idpId` route segment is accepted on the POST endpoints for parity but unused** — the scoped `StubIdpUrlResolver` reflects it into the issuer from the request path, as the other endpoint mappers do.

### Carry-overs

- **Task13**: the `BlazorDisableThrowNavigationException` decision (Task01 carry-over) remains open; the logout flow emits redirects through the minimal endpoints, not `NavigationManager`, so it does not depend on it.
- **Task15**: the route matrix can now assert the logout route shapes (default + named-GUID) and the 500 on an unknown logout message. POST-binding logout receive is already covered by the Task12 integration tests: the native POST to `/Logout` is served by the minimal-API receive routes (no antiforgery), and the page reads the form via `ToHttpRequestDataAsync(includeForm: true)` — not a circuit interaction.
- **Task16**: accepted NU1903/NU1904 advisories unchanged.
