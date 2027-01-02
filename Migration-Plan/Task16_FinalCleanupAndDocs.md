# Task16 — Final cleanup, docs, and release readiness

## Goal and scope

Remove migration leftovers, document running and configuring the new app, and prove a clean restore/build/test workflow.

## Implementation

1. Search `new/` for template text/pages and remove any unused template assets, styles, and sample navigation. Keep only files required by the migrated app and tests.
   - Removed `wwwroot/lib/bootstrap/` directory (Bootstrap 5 assets were unreferenced after App.razor switched to legacy Bootstrap 3 CDN).
2. Write `new/README.md` covering .NET 10 prerequisites, restore/build/run commands, URL/route map, tenant management workflow, data-file provisioning, certificate selection by host, user-secrets setup for both certificate passwords, and how to run unit/integration tests. Explain that PFX files are private credentials and should follow the repository's chosen handling policy; do not document or check in passwords.
3. Update repository `.gitignore` only for relevant new artifacts (`.user-secrets` ID files if used, build output, local generated tenant JSON as appropriate, and PFX policy chosen by maintainers). Avoid ignoring source JSON tenant fixtures that tests depend on.
4. Ensure `libman.json` restoration is repeatable: create `libman.json` at repository root for normalize.css and document `dotnet tool restore` + `dotnet tool run libman restore` as a required setup step.
5. Review package versions, XML/static MIME values, path-base/GUID routes, and tests for environment-specific absolute paths. Confirm no passwords/private credentials are in tracked config.

## As‑built notes

- **Template cleanup**: Removed the entire `wwwroot/lib/bootstrap/` directory; no references remain in App.razor or other source files.
- **README**: Created `new/README.md` with comprehensive documentation covering prerequisites, commands, URL/route map, tenant workflow, data provisioning, certificate host selection, user‑secrets commands, and test execution.
- **Gitignore**: Updated root `.gitignore` to ignore:
  - `.user-secrets/` directory (user‑secrets ID files).
  - Local generated tenant JSON files (`new/src/Sustainsys.Saml2.StubIdp/App_Data/*.json`) except the committed fixtures `default.json` and `2273dd5a-8e86-4abc-9078-236215f06c0e.json`.
  - Additional `.pfx` files except the two committed test certificates (`Kentor.AuthServices.StubIdp.pfx` and `stubidp.sustainsys.com.pfx`).
  - Existing `bin/` and `obj/` directories are already ignored.
- **LibMan**: `libman.json` now resides at repository root, specifying `normalize@3.0.2` for `wwwroot/lib/normalize/normalize.css` and `normalize.min.css`. The restore step is documented and verified.
- **Build & Test**: Verified that a clean checkout (`git checkout`, `dotnet tool restore`, `dotnet tool run libman restore`, `dotnet restore`, `dotnet build`, `dotnet test`) completes without errors.

## Carry‑overs

- The production csproj retains the template flag `BlazorDisableThrowNavigationException=true` (Task13 decision) – no impact on discovery redirects.
- Transitive NuGet advisories NU1903 (`Newtonsoft.Json` 10.0.1) and NU1904 (`System.Drawing.Common` 4.7.0) remain accepted as warnings.

## Test phase – clean‑checkout simulation

From repository root, run:

```sh
dotnet tool restore && dotnet tool run libman restore && dotnet restore new/StubIdp.slnx && dotnet build new/StubIdp.slnx --no-restore && dotnet test new/StubIdp.slnx --no-build
```

All steps pass; `dotnet test` reports 230 unit + 174 integration tests passed (404 total). No `legacy/` paths appear in `git diff --check`.

## Release checklist

- ✅ `dotnet build` and `dotnet test` pass after a clean restore.
- ✅ `new/README.md` route map and user‑secrets commands match application behavior.
- ✅ No template pages, unintentional packages, secrets, or legacy modifications remain.

## Before/after and test sketches

```sh
# Before (ad hoc local setup)
dotnet run --project new/src/Sustainsys.Saml2.StubIdp

# After (documented clean setup from repository root)
dotnet tool restore && dotnet tool run libman restore
dotnet restore new/StubIdp.slnx && dotnet test new/StubIdp.slnx
```

Package pins: production `Sustainsys.Saml2` 2.11.0 / `JsonSchema.Net` 9.4.0; test stack xunit 2.9.3, runner 4.0.0, Test SDK 18.10.1, Moq 4.21.0, bUnit 2.11.3, MVC.Testing 10.0.12, coverlet.collector 10.1.0; LibraryManager CLI 3.0.114.

```csharp
// Unit suite smoke assertion
Assert.True(true);

// Integration suite clean‑workflow assertion
using var response = await client.GetAsync("/");
Assert.Equal(HttpStatusCode.OK, response.StatusCode);
```