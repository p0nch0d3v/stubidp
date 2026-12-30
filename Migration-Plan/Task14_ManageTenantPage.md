# Task14 — Manage tenant page

## Goal and scope

Implement the tenant JSON editor as an Interactive Server Blazor page; preserve tenant setup/edit behavior, validation, and store cache updates.

## Implementation

Create `Components/Pages/ManageTenant.razor` using `@rendermode InteractiveServer`. Support `/{idpId:guid}/Manage`; support `/Manage?idpId={guid}` for the legacy default-route/query form. If no valid tenant GUID is supplied, show an actionable validation state rather than attempting an unsafe default write. Reject edits to special default GUID `e73d98ff-0f1c-4cc2-8808-6d1bf028a8a9`.

On load, read existing `{guid}.json`; if absent, read `default.json`, parse JSON and apply exact legacy placeholders: `DefaultAssertionConsumerServiceUrl = "http://www.example.com/Saml2/Acs (optional, you may remove this line)"`, `DefaultAudience = "http://www.example.com/Saml2 (optional, but usually a good idea to set to Entity ID of SP)"`, and `IdpDescription = "This is my custom IDP description"`. Display/edit indented JSON in an `EditForm` textarea.

Implement `Services/TenantConfigurationValidator.cs` using `System.Text.Json` parse validation and JsonSchema.Net 9.4.0 against `Content/IdpConfigurationSchema.json`. Distinguish invalid syntax (`Invalid Json`) from schema failure (`Json does not match schema. ...`). On valid data, normalize to indented JSON, save via `ITenantConfigurationStore` (async `SaveAsync` with a `CancellationToken`), refresh cache, and show confirmation. Load template/tenant files with `File.ReadAllTextAsync`. Log save success/failure and validation outcomes with `ILogger<T>` scoped to the tenant GUID — never log the JSON payload itself. Render entity ID/manage URLs, GDPR explanation, schema link, and `MetadataLinks`.

Before: MVC GET creates a template or reads file; POST parses with Newtonsoft, validates JSchema, writes and updates static cache. After: interactive component calls a validator/store service and preserves corresponding messages and save behavior.

## Test phase

Unit tests for validator accept default/sample tenant JSON and reject malformed JSON and schema-invalid JSON. bUnit tests: missing tenant shows placeholder template; malformed JSON and schema errors appear; default GUID save rejected; valid save calls store and shows confirmation. Integration test GET existing tenant page returns 200 and JSON is present; save a new tenant through the component's form/test seam, then GET `/{guid}/Manage/CurrentConfiguration` and assert JSON plus updated ETag.

Run `dotnet test new/StubIdp.slnx`; use temporary test data path and clean it after each test.

## Before/after and test sketches

```csharp
// Before (MVC POST owns parsing, schema validation, file write, and cache update)
var json = JObject.Parse(model.JsonData);
System.IO.File.WriteAllText(fileName, json.ToString(Formatting.Indented));

// After (new/src/Sustainsys.Saml2.StubIdp/Services + Interactive Server component)
var result = validator.Validate(model.JsonData);
if (result.IsValid) await tenantStore.SaveAsync(idpId, result.NormalizedJson, cancellationToken);
```

Package pins: `JsonSchema.Net` 9.4.0 and `bUnit` 2.11.3; integration uses `Microsoft.AspNetCore.Mvc.Testing` 10.0.12. Other test package versions remain pinned in Task01.

```csharp
// Unit
Assert.True(validator.Validate(File.ReadAllText(sampleTenantPath)).IsValid);

// Integration
using var response = await client.GetAsync($"/{tenantId:D}/Manage/CurrentConfiguration");
Assert.Equal(HttpStatusCode.OK, response.StatusCode);
```

## Status

✅ **done** — build 0 errors (only the accepted transitive NuGet advisories), **230/230 unit + 128/128 integration** tests green (16 new unit + 6 new bUnit + 5 new integration).

### As-built

- **`Services/TenantConfigurationValidator.cs`** (+ **`TenantConfigurationValidationResult.cs`**) — the replacement for the Newtonsoft `JObject.Parse` + `JSchema.IsValid` + `Formatting.Indented` block in the legacy `ManageController` POST. `Validate(string)` parses with `System.Text.Json` (`JsonDocument.Parse`; a `JsonException` or a non-object root — legacy `JObject.Parse` parity — yields `"Invalid Json"`), evaluates the compiled schema (JsonSchema.Net 9.4.0) with `OutputFormat.List` and, on failure, returns `"Json does not match schema. "` + the space-joined leaf error messages from a recursive walk of `EvaluationResults.Details`. On success the JSON is normalized to indented JSON with the same `WriteIndented` + `UnsafeRelaxedJsonEscaping` options the storage service uses (so `NormalizedJson` and the store's on-disk representation are byte-identical). `BuildTemplate(defaultJson)` (static) parses `default.json` as a `JsonObject` and applies the three legacy placeholders (`DefaultAssertionConsumerServiceUrl`, `DefaultAudience`, `IdpDescription`) before re-serializing indented. The schema is loaded once (`Lazy<JsonSchema>`) from `IWebHostEnvironment.WebRootPath/Content/IdpConfigurationSchema.json` (the Task02 carry-over). The logger never receives the JSON payload or the schema error detail (only a trace-level valid/invalid flag).
- **`Components/Pages/ManageTenant.razor`** — static-SSR page at `/Manage` and `/{idpId:guid}/Manage`, `@layout MainLayout`, heading "Manage Idp Tenant" via `<SectionContent SectionName="page-heading">`. On load it resolves the tenant from the `{idpId:guid}` route segment or the legacy `?idpId=` query string (route first, then query — `Guid.TryParse`), then reads the tenant through `ITenantConfigurationStore` (`GetConfigurationAsync`); an existing file supplies its `JsonData`, a missing file falls back to `TenantConfigurationValidator.BuildTemplate(default.json)` read through `Store.GetConfigurationAsync(DefaultTenantId)`. With **no tenant GUID** it renders an actionable validation state ("No tenant selected." + a fresh `/{Guid.NewGuid():D}/Manage` link) instead of the legacy unsafe `Guid.Empty` write. The loaded state renders the left "Idp Tenant Config" card hosting the interactive island plus the right "About Idp Tenants" card (entity-id link, bookmark manage link, GDPR `panel-danger`, schema link `/Content/IdpConfigurationSchema.json`, and `MetadataLinks`), all rooted through the scoped `StubIdpUrlResolver`/`HttpContext` (named-route entity/manage URLs carry the GUID segment; the legacy query form keeps its un-segmented resolver URLs).
- **`Components/Shared/ManageTenantForm.razor`** — the **interactive island**, rendered by the page with `@rendermode="InteractiveServer"`, so the interactive subset (EditForm + save) is separated from the resolver-dependent static column exactly like Home/`AssertionForm` (Task11); the task's "`ManageTenant.razor` using `@rendermode InteractiveServer`" is realized as the island. `EditForm` + `DataAnnotationsValidator` + `InputTextArea` (`class="form-control" rows="30"`) + `ValidationMessage For="() => model.JsonData"` + `#submit` "Submit". `SubmitAsync` rejects `IdpId == Store.DefaultTenantId` (legacy "Can't update default model", no store call, warning logged); otherwise `Validator.Validate`, and on failure injects the legacy message into a `ValidationMessageStore` keyed on `JsonData` (`FieldIdentifier`) — no JSON is logged, only a syntax/schema outcome flag scoped to `{TenantId}`; on success `Store.SaveAsync(idpId, NormalizedJson)` refreshes the editor from `saved.JsonData` and shows an `alert-success` "Configuration saved."; a save exception logs the error (with the tenant GUID) and shows an `alert-danger`.
- **`Services/StubIdpServiceCollectionExtensions.cs`** — registers `TenantConfigurationValidator` as a singleton (it owns the lazily compiled schema for the application lifetime).
- **Tests**:
  - `Services/TenantConfigurationValidatorTests.cs` (new, 10 unit cases): default + sample tenant files validate and normalize indented; malformed JSON and a non-object root → `"Invalid Json"`; a missing-required `UserList` and an unknown property → the `"Json does not match schema. "` prefix; `BuildTemplate` applies the three placeholders and yields schema-valid, indented JSON; null-argument guards on `Validate`, `BuildTemplate` and the constructor. The schema is written to a temp web root (schema content replicated in the test because `wwwroot` is not copied to the test output).
  - `Components/Shared/ManageTenantFormTests.cs` (new, 6 bUnit cases, `BunitContext`): the template placeholders and an existing JSON are shown in the editor (read via the textarea's rendered `value`); malformed-JSON submit shows `"Invalid Json"`, schema-invalid submit shows `"Json does not match schema."` and both skip the store; the default GUID submit is rejected (store `Times.Never`); a valid submit saves once and shows "Configuration saved." with the normalized (newline-containing) JSON in the editor. `ITenantConfigurationStore` is mocked; the validator is real against a shared temp schema file.
  - `Endpoints/ManageTenantPageTests.cs` (new, 5 integration cases, a custom `WebApplicationFactory<Program>` whose `StubIdp:DataPath` points at an isolated temp directory seeded with `default.json` + the sample tenant, cleaned on dispose): GET `/{guid}/Manage` → 200 with the tenant JSON and tenant-rooted entity/manage URLs; GET `/Manage?idpId=` → 200 with the tenant JSON; GET a new tenant → 200 with the template placeholders; GET `/Manage` (no tenant) → 200 "No tenant selected."; the save seam (`validator.Validate` + `store.SaveAsync`) makes the tenant observable from `/{guid}/Manage/CurrentConfiguration` with the normalized JSON and an uppercase-MD5 ETag that updates on re-save.

### As-built deviations / notes

- **`ManageTenant.razor` is a static-SSR page hosting an `InteractiveServer` island (`ManageTenantForm`), not a page with `@rendermode` at the top.** The entity-id/manage links, GDPR panel, schema link and `MetadataLinks` resolve through the **scoped** `StubIdpUrlResolver`, which requires the static-SSR `HttpContext` (the Task10/11 split — `AboutCard`/`MetadataLinks` stay outside the interactive island). Putting `@rendermode="InteractiveServer"` on the whole page would render that column in the circuit, where `IHttpContextAccessor.HttpContext` is null and the resolver would throw on the post-save re-render. The interactive form is the island (same as `Home`/`AssertionForm`), so the task's interactive requirement is met without breaking the scoped link resolution.
- **`/Manage?idpId=` now saves to the query GUID.** The legacy `Html.BeginForm("Index","Manage")` on the query form posted to `/Manage` and lost the `idpId`, silently writing the empty GUID's file; the task explicitly requires supporting the legacy query form, so the page resolves the tenant from the query and the island saves under it. The entity-id/manage links in the About column still reflect the resolver's segment-based behavior (un-segmented on the query form), preserved as-is.
- **JsonSchema.Net global registry isolation.** `JsonSchema.FromText/FromFile` register the compiled schema in the process-wide `SchemaRegistry.Global`, which throws `"Overwriting registered schemas is not permitted"` on the second load (multiple test hosts; a host recycle). The validator builds against a fresh `BuildOptions { SchemaRegistry = new SchemaRegistry() }` so the schema is compiled per validator instance without polluting the global registry — production is unaffected (the validator is a singleton), the tests no longer collide. The schema carries no `$id`/`$schema`, so no meta-schema fetch is needed.
- **Legacy quirks preserved:** the two empty-GDPR text literals (`personal identiable` typo, `accross` is not on this page), the nested empty `<p></p>` before the entity-id paragraph, the `ViewBag.Title` "Manage Idp Tenant" heading, the `rows="30"` textarea size, and the exact editable field set (`JsonData` only). The legacy "Can't update default model" global error had no `ValidationSummary` in the view, so the default-GUID rejection is likewise silent (no store call, log-only).

### Carry-overs

- **Task15**: the route matrix can assert `/Manage` (no tenant → 200 actionable state, no JSON editor), `/Manage?idpId={guid}` and `/{guid}/Manage` (200 `text/html` with the tenant JSON / template), and the save-then-observe path (write via `ITenantConfigurationStore` → `GET /{guid}/Manage/CurrentConfiguration` with the updated uppercase-MD5 ETag). Note that a raw GET of the manage page returns a full document but the JSON sits inside a `<textarea>` (HTML-encoded `&quot;`/`&#xA;`), so assert substrings rather than the raw JSON bytes.
- **Task16**: nothing new for package/version pins (JsonSchema.Net 9.4.0 and bUnit 2.11.3 already pinned); document the `JsonSchema.Net` `SchemaRegistry` isolation note if the manage validator is ever profiled or split; the `BlazorDisableThrowNavigationException` flag remains unrelated to this page (all manage redirect-free, circuit-based).

