# Task10 — Layout, shared components, and static assets

## Goal and scope

Port the MVC shared layout and static assets to Blazor, replacing Less/jQuery-era helpers with CSS and small vanilla JavaScript.

## Implementation

1. Implement `Components/Layout/MainLayout.razor` and update `Components/App.razor` / router to provide navbar, tenant-aware navigation, page heading, footer, and page body. Keep the Google Analytics snippet only if the legacy layout contains it; make its enablement configurable as planned.
2. Port shared view partials to `Components/Shared/AboutCard.razor` and `MetadataLinks.razor`. Pass tenant GUID and URLs via parameters/resolver; tenant-specific links/menu must only render when `idpId` exists.
3. Convert `Content/Site.less` into plain CSS at `wwwroot/css/site.css`; copy `Content/Sustainsys.png` to `wwwroot/Sustainsys.png`. Add `wwwroot/js/site.js` for show/hide details and remember-user cookie read/write via `document.cookie`; no jQuery dependency.
4. Add `libman.json` with pinned normalize.css library and target `wwwroot/lib/normalize/`; restore using `libman restore` and verify the exact served path. Add Microsoft.Web.LibraryManager.Cli 3.0.114 as a local or documented dotnet tool. Do not reintroduce Select2, jQuery, ICanHaz, or js.cookie; Task11 replaces those UI features.
5. Reference site CSS, normalize CSS, and JS in the host document in deterministic order.

Before: `_Layout.cshtml` bundles Less, jQuery, Select2, and scripts; shared partials use MVC route helpers. After: Razor layout/components with normal static links and injected/resolved tenant URLs.

## Test phase

Add bUnit tests for `MainLayout` tenant navigation (no tenant menu without idpId; correct named route when supplied) and `AboutCard` metadata links from a stub URL resolver. Add integration tests asserting `/css/site.css`, `/lib/normalize/normalize.css`, `/js/site.js`, and `/Sustainsys.png` return 200 with appropriate CSS/JS/image content types. Run LibMan restore and `dotnet test new/StubIdp.slnx`.

## Output checklist

- No runtime references to Less, jQuery, Select2, or MVC partials remain.
- Static assets are rooted under `wwwroot` and resolve with the tested paths.

## Before/after and test sketches

```html
<!-- Before (MVC layout) -->
@Styles.Render("~/Content/css") @Scripts.Render("~/bundles/jquery")

<!-- After (new/src/Sustainsys.Saml2.StubIdp/Components/App.razor host document) -->
<link rel="stylesheet" href="/lib/normalize/normalize.css" />
<link rel="stylesheet" href="/css/site.css" />
<script src="/js/site.js"></script>
```

Package pins: `Microsoft.Web.LibraryManager.Cli` 3.0.114; no Select2/jQuery packages. Other project/test versions remain those pinned in Task01.

```csharp
// Unit (bUnit)
var cut = RenderComponent<MainLayout>(p => p.Add(x => x.IdpId, tenantId));
Assert.Contains($"/{tenantId:D}/Manage", cut.Markup);

// Integration
using var response = await client.GetAsync("/css/site.css");
Assert.Equal(HttpStatusCode.OK, response.StatusCode);
Assert.Equal("text/css", response.Content.Headers.ContentType!.MediaType);
```

## Status

✅ **done** — build 0 errors (only the accepted transitive NuGet advisories), **184/184 unit + 72/72 integration** tests green (16 new unit + 5 new integration). LibMan restore verified: `dotnet tool restore && dotnet tool run libman restore` from the repository root.

### As-built

- **`Components/Layout/MainLayout.razor`** — port of `Views/Shared/_Layout.cshtml`. Navbar markup, link texts and dropdown structure preserved. `[Parameter] Guid? IdpId` drives the tenant-aware links; when not supplied it falls back to the `idpId` value of the cascaded `RouteData` (the legacy ambient `ViewContext.RouteData.Values["idpId"]`). **Correction (Task11):** `RouteView` does **not** cascade `RouteData` itself — the running app never supplied it until Task11 wrapped the `RouteView` in `Routes.razor` with an explicit `<CascadingValue Value="routeData">`; the bUnit case below passed because it cascaded the value manually. The Tenant dropdown's Home/Manage items (the only `dropdown-item` links) render only when a GUID exists; "Create New" always points at a fresh `Guid.NewGuid()` tenant. All action links carry the `/{guid}` prefix on named routes (legacy ambient route values); the top-level Home link stays at `/` (legacy `Request.ApplicationPath` never includes the GUID). Page heading (legacy `ViewBag.Title`): a `Title` parameter renders `<div class="page-heading">` when set; otherwise a `<SectionOutlet SectionName="page-heading" />` lets pages supply the heading, and nothing renders when neither is present (legacy Home sets no title). The GA snippet is kept (the legacy layout contains it) and gated on the new `StubIdpOptions.GoogleAnalyticsEnabled` (`StubIdp:GoogleAnalyticsEnabled`, default `true` for legacy parity; tracking ID `UA-46788957-1` stays literal). The template's `#blazor-error-ui` block is retained (Blazor infrastructure). **No footer** — the legacy layout has none (confirmed with the repository owner).
- **`Components/Shared/AboutCard.razor` + `MetadataLinks.razor`** — ports of `_About.cshtml` / `_MetadataLink.cshtml`. Both inject the scoped `StubIdpUrlResolver`; hrefs are rooted at `Resolver.RootUrl.PathAndQuery` (reflects the ambient tenant GUID segment), and the first metadata link's text is `Resolver.MetadataUrl.PathAndQuery` exactly as the legacy partial. Warning panel, link texts and the GitHub link preserved.
- **`wwwroot/css/site.css`** — complete plain-CSS conversion of `Content/Site.less`: dotless variables inlined (`#4D4D4D`, `#5F5F5F`, `#29ABE2`, `#339CC9`), nesting expanded, rule order and declarations preserved — including the legacy `open>a:hover` selector typo and the `.select2` rules (inert CSS selectors from the Less file; no Select2 library is reintroduced). The navbar logo URL is re-rooted to `url("../Sustainsys.png")` (legacy: `/Content/Sustainsys.png` next to the Less file; now `/Sustainsys.png`).
- **`wwwroot/Sustainsys.png`** — copied byte-identically from `legacy/.../Content/Sustainsys.png` (MD5 `e17d33552c858deecb829a82b3add85f`).
- **`wwwroot/js/site.js`** — vanilla helpers, no jQuery: `showDetails(show)` (legacy `.show-details`/`.hide-details` toggling), `readRememberedUser()` / `rememberUser(userId)` via `document.cookie` (cookie `stubIdp.username`, 365-day expiry; the legacy js.cookie `path: ''` is reproduced by omitting the path attribute so the browser default-path scopes one cookie per named sub-IDP), exposed as `window.stubIdp` for Task11. Delegated `.show-details` click handler as the legacy `$("body").on("click", ...)`. Also provides the navbar dropdown/collapse toggling previously done by Bootstrap 3's jQuery plugin (owner-approved, see deviations).
- **`libman.json` (repository root) + `.config/dotnet-tools.json`** — `Microsoft.Web.LibraryManager.Cli` **3.0.114** local tool manifest; cdnjs `normalize@3.0.2` (the legacy `packages.config` pin) → `new/src/Sustainsys.Saml2.StubIdp/wwwroot/lib/normalize/` (`normalize.css` + `normalize.min.css`). The restored `normalize.css` is byte-identical to `legacy/.../Content/normalize.css` (MD5 `7caceed677229c6cc84aa3f4754ff3a4`). The restored files are committed so `dotnet test` is green without a prior restore; Task16 wires `libman restore` into the build.
- **`Components/App.razor`** — legacy head preserved (charset/viewport/X-UA-Compatible, title `Sustainsys.Saml2 Stub Idp`, description, Bootstrap **3.3.7** CDN CSS with integrity hash, Titillium Web font). Deterministic asset order: `app.css` (template Blazor validation/error styles, loaded first so the legacy port wins on conflicts) → `/lib/normalize/normalize.css` → `/css/site.css` → scoped styles bundle; `/js/site.js` before `blazor.web.js` in the body. Blazor infrastructure kept (`base`, `ResourcePreloader`, `ImportMap`, `HeadOutlet`, `Routes`, `ReconnectModal`). The local Bootstrap 5 reference and the jQuery-dependent popper/Bootstrap-3 scripts are removed.
- **Template cleanup within scope** — `NavMenu.razor` + `NavMenu.razor.css` deleted (replaced by the ported navbar); `MainLayout.razor.css` trimmed to the `#blazor-error-ui` styles. `_Imports.razor` gained the `Sections`/`Options`/`Shared`/`Configuration`/`Services` usings.
- **`Configuration/StubIdpOptions.cs` + `appsettings.json`** — `GoogleAnalyticsEnabled` (bool, default `true`) added to the `StubIdp` section; no validator change needed.
- **Tests**:
  - `Components/Layout/MainLayoutTests.cs` (new, 13 bUnit cases): no tenant menu without `idpId` (only "Create New", no `dropdown-item`); tenant Home/Manage on named routes; GUID prefix on all action links; default-route targets; top-level Home stays `/`; fresh-GUID "Create New"; cascaded `RouteData` drives the menu; `Title` renders the heading / no title renders none; `SectionContent` supplies the heading; GA snippet present by default and absent when disabled; body + navbar shell render.
  - `Components/Shared/AboutCardTests.cs` (new, 3 bUnit cases): default and named-route links resolved through a stub URL resolver (real `StubIdpUrlResolver` over a stubbed `IHttpContextAccessor` with `DefaultHttpContext`, the same pattern as the service tests), metadata link text = resolver path-and-query, warning panel and browser-friendly texts preserved.
  - `Infrastructure/StaticAssetsTests.cs` (new, `WebApplicationFactory<Program>`, 5 cases): `/css/site.css` + `/lib/normalize/normalize.css` → 200 `text/css`, `/js/site.js` → 200 `text/javascript`, `/Sustainsys.png` → 200 `image/png`; host document references normalize → site.css → site.js in order and renders the ported navbar.

### As-built deviations

- **bUnit API:** the pinned bUnit **2.11.3** marks `TestContext`/`RenderComponent<T>` (the names used in the plan's sketches) obsolete — `RenderComponent` is an obsolete-*error*. The tests use the current `BunitContext` + `Render<T>` API. Also, bUnit locks service registration after the first render, so each test renders exactly once (the GA/heading cases are split into separate facts).
- **Navbar interactivity:** the legacy dropdowns/collapse come from Bootstrap 3.3.7's JavaScript, which requires jQuery — banned by this task. With the repository owner's approval, `site.js` carries a small vanilla toggle (delegated `data-toggle="dropdown"`/`data-toggle="collapse"` handling, Bootstrap-3-style `.open`/`.in` classes and `aria-expanded`); the Bootstrap 3.3.7 **CSS** CDN link is kept for styling parity and the popper/Bootstrap JS CDN references are dropped.
- **Footer:** step 1 lists a footer, but the legacy `_Layout.cshtml` has none; per the owner's decision (legacy parity, same rule as the GA snippet) no footer is rendered.
- **GA default:** enabled by default because the legacy layout always renders the snippet; configuration can disable it.
- **`.select2` CSS rules:** kept as part of the faithful `Site.less` conversion (they are dead selectors, not a library reference); Task11 may drop them when it replaces the Select2 UI.

### Carry-overs

- **Task11**: compose `AboutCard` on the Home page **outside** the interactive island — `AboutCard`/`MetadataLinks` inject the scoped `StubIdpUrlResolver`, which requires an active `HttpContext` (static SSR). Wire the `window.stubIdp` helpers (`showDetails`, `readRememberedUser`, `rememberUser`) into `AssertionForm`; the remember-user cookie name/expiry/per-tenant path semantics are already implemented in `site.js`. Legacy Home sets no `ViewBag.Title`, so no page heading on `/`.
- **Tasks12/13/14**: supply the legacy `ViewBag.Title` headings through `<SectionContent SectionName="page-heading"><div class="page-heading">…</div></SectionContent>` (the outlet renders nothing without content): `"Single Logout"` (all three logout views), `"Disovery Service"` (**legacy typo — preserve**), `"Manage Idp Tenant"`. Task14 also renders `MetadataLinks` on the Manage page.
- **Task15**: once Home exists, the route matrix can assert the named-GUID layout rendering (tenant navbar links) in addition to the endpoint matrix.
- **Task16**: the Task01 template Bootstrap 5 assets under `wwwroot/lib/bootstrap/` are now **unreferenced** (App.razor uses the legacy Bootstrap 3.3.7 CDN CSS) — remove them with the other template leftovers; `app.css` is still referenced (Blazor `EditForm` validation/error styles) and stays. Wire `libman restore` into the build (the restored normalize files are committed, so a clean checkout builds and tests green either way).
