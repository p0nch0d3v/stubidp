# StubIdp (Sustainsys.Saml2.StubIdp)

**StubIdp** is a mock/stub SAML Identity Provider for testing single sign-on (SSO) flows,
manually forked from [Sustainsys/Saml2](https://github.com/Sustainsys/Saml2/) branch `v2`
(commit `d4c716f`).

The code under `src/` and `tests/` is a complete rewrite of the legacy ASP.NET MVC 5
(.NET Framework 4.7.2) application as a **.NET 10 Blazor Web App**. See
[`Migration-Plan/PLAN.md`](../Migration-Plan/PLAN.md) for the migration plan and task list.

## Repository layout

```
new/
  StubIdp.slnx
  src/Sustainsys.Saml2.StubIdp/            # Blazor Web App (net10.0)
    Configuration/                         # StubIdpOptions + validation
    Components/                            # pages, layout, shared AboutCard/MetadataLinks/AssertionForm/ManageTenantForm/logout panels
    Endpoints/                             # minimal APIs: metadata, federation, certificate, CurrentConfiguration, ArtifactResolve, Home, Logout, DiscoveryService
    Models/                                # assertion, logout, discovery, manage, metadata models
    Saml/                                  # HttpRequestData + CommandResult → IResult bridges
    Services/                              # certificate, URL resolver, tenant store, metadata, artifact, discovery factory
    App_Data/                              # tenant JSON + signing certificates (data files)
    wwwroot/                               # app.css, css/site.css, js/site.js, Content/IdpConfigurationSchema.json, lib/normalize/ (LibMan)
  tests/Sustainsys.Saml2.StubIdp.Tests/     # xUnit + Moq + bUnit (unit/component)
  tests/Sustainsys.Saml2.StubIdp.IntegrationTests/  # xUnit + WebApplicationFactory
```

## Prerequisites

- **.NET SDK 10** — see `.devcontainer/Dockerfile` at the repository root.

All commands below run from the **repository root** and use explicit `new/...` paths.

## Clean restore / build / test (the supported workflow)

```sh
# 1. Install the local LibraryManager tool (libman restore)
dotnet tool restore

# 2. Restore static assets (normalize.css via LibMan)
dotnet tool run libman restore

# 3. Restore NuGet packages
dotnet restore new/StubIdp.slnx

# 4. Build (no extra restore)
dotnet build new/StubIdp.slnx --no-restore

# 5. Run the full unit + integration suite (no extra build)
dotnet test new/StubIdp.slnx --no-build
```

Alternatively run the whole chain at once:

```sh
dotnet tool restore && dotnet tool run libman restore && dotnet restore new/StubIdp.slnx && dotnet test new/StubIdp.slnx
```

Run the app:

```sh
dotnet run --project new/src/Sustainsys.Saml2.StubIdp
```

### If LibMan were wired into the build

If the project build target were wired to run `libman restore`, `dotnet build
new/StubIdp.slnx` from a clean `wwwroot/lib` directory would restore the assets
automatically. Currently the manifest-driven restore is documented here as a required
setup step; the restored `normalize.css` files are also committed so `dotnet test` passes
even without a prior restore.

## URL / route map

Every public endpoint keeps both shapes — `/Metadata` and `/{guid}/Metadata` —
(GUID-constrained `{idpId}` route segment).

| Path | Purpose | Content type |
|------|---------|--------------|
| `/` | Home page (SAML SSO start) | text/html |
| `/{guid}/` | Home page for named tenant | text/html |
| `/Metadata` / `/{guid}/Metadata` | IdP metadata (signed XML) | `application/samlmetadata+xml` |
| `/Federation/BrowserFriendly` / `/{guid}/Federation/BrowserFriendly` | Federation metadata | `application/samlmetadata+xml` |
| `/Certificate` | Host-based DER certificate download | `text/plain`, `Content-Disposition: attachment` |
| `/Manage/CurrentConfiguration` | Tenant JSON configuration | `application/json`, ETag/304, gzip/deflate |
| `/ArtifactResolve` | ArtifactResolve SOAP endpoint | `text/html; charset=utf-8` |
| `/Home` (POST) | SAML SSO emit / receive | minimal API |
| `/Logout` / `/{guid}/Logout` | Single sign-out emit / receive | Minimal API / Blazor page |
| `/DiscoveryService` / `/{guid}/DiscoveryService` | Discovery Service | Blazor page / minimal API redirect |
| `/Content/IdpConfigurationSchema.json` | Tenant JSON schema | application/json |

## Tenant management workflow

- Per-tenant configuration lives in data files read from `DataPath` (default `App_Data`,
  relative to the app content root): `App_Data/default.json` for the default tenant and
  `App_Data/{guid}.json` for named tenants.
- The default tenant IDP is `e73d98ff-0f1c-4cc2-8808-6d1bf028a8a9`, served from
  `default.json`.
- Tenants are created/edited via the **Manage tenant** page (`/{guid}/Manage`), which posts
  through an InteractiveServer `EditForm` island. Saved files are persisted by
  `ITenantConfigurationStore`.
- The tenant JSON schema is served at `/Content/IdpConfigurationSchema.json` (legacy URL).

The bundled `.pfx` signing certificates are public test certificates with no password and
are committed so a fresh clone runs as-is. For a real certificate, supply its password
out-of-band — **never in `appsettings.json`** and never in the repo.

Certificate selection by host:

- Host `stubidp.kentor.se` → `App_Data/Kentor.AuthServices.StubIdp.pfx`
- Every other host → `App_Data/stubidp.sustainsys.com.pfx`

## Certificate passwords via user-secrets

Certificate passwords are private credentials: they live in dotnet user-secrets only,
never in `appsettings.json` or tracked config.

```sh
dotnet user-secrets --project new/src/Sustainsys.Saml2.StubIdp \
  set "StubIdp:Certificates:Default:Password" "<password>"
dotnet user-secrets --project new/src/Sustainsys.Saml2.StubIdp \
  set "StubIdp:Certificates:LegacyKentor:Password" "<password>"
```

Replace `<password>` with the actual certificate password (obtained out-of-band). Do not
document or check in passwords.

## Running tests

```sh
# Full suite (unit + integration) after a clean build
dotnet test new/StubIdp.slnx

# Unit/component suite only
dotnet test new/tests/Sustainsys.Saml2.StubIdp.Tests/Sustainsys.Saml2.StubIdp.Tests.csproj

# Integration suite only
dotnet test new/tests/Sustainsys.Saml2.StubIdp.IntegrationTests/Sustainsys.Saml2.StubIdp.IntegrationTests.csproj
```

Integration tests assert status codes, content types, ETag/304 semantics, redirect
`Location`, and the full default + named-GUID route matrix.

## Pinned package versions

| Package | Version | Project |
|---------|---------|---------|
| Sustainsys.Saml2 | 2.11.0 | src |
| JsonSchema.Net | 9.4.0 | src |
| Microsoft.Web.LibraryManager.Cli | 3.0.114 | dotnet tool (normalize.css via LibMan) |
| xunit | 2.9.3 | tests |
| xunit.runner.visualstudio | 4.0.0 | tests |
| Microsoft.NET.Test.Sdk | 18.10.1 | tests |
| coverlet.collector | 10.1.0 | tests |
| Moq | 4.21.0 | unit tests |
| bUnit | 2.11.3 | unit tests |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.12 | integration tests |

> **Known restore warnings:** `Sustainsys.Saml2` 2.11.0 transitively pulls
> `Newtonsoft.Json` 10.0.1 (NU1903) and `System.Drawing.Common` 4.7.0 (NU1904).
> Package versions are pinned by the migration plan, so these advisories are accepted as
> warnings and tracked in `Task16`.

## Legacy reference

- `legacy/` is read-only reference; never modify it.
- Legacy `lib/Select2`, `jQuery`, `ICanHaz`, `js.cookie` etc. were removed in migration;
  the vanilla `wwwroot/js/site.js` replaces them.

## License

See [`LICENSE`](../LICENSE).
