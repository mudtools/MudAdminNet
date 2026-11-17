# AGENTS.md — RuoYi.Net backend

## Source of truth / project map

- This workspace is the .NET 10 backend of a Java **RuoYi-Vue-Plus → .NET** rewrite. Frontend lives in `../frontend`; architecture, contract, and milestone docs are `../docs/dotnet10-migration-plan.md` and `../docs/dotnet10-milestone-plan.md`. Code comments reference them as `docs §x`.
- The docs describe the target architecture; the code is only partially migrated. Trust `Program.cs`, csproj files, and actual source over prose.
- `RuoYi.Net.slnx` includes `src/*`, `gateways/*`, `workers/*`, and the Unit/Integration test projects. It does **not** include `tests/RuoYi.ArchTests` or `tools/Probe`.

## Commands

```powershell
# Build the application (fastest useful build)
dotnet build src/RuoYi.Api/RuoYi.Api.csproj

# Full solution (also builds tests; see current WIP note below)
dotnet build RuoYi.Net.slnx

# Unit tests, whole project or one test class
dotnet test tests/RuoYi.UnitTests/RuoYi.UnitTests.csproj
dotnet test tests/RuoYi.UnitTests/RuoYi.UnitTests.csproj --filter "FullyQualifiedName~BcryptCompatibilityTests"

# Integration tests (Testcontainers; Docker required once real container tests exist)
dotnet test tests/RuoYi.IntegrationTests/RuoYi.IntegrationTests.csproj

# Run hosts
dotnet run --project src/RuoYi.Api          # http://localhost:5082
dotnet run --project workers/RuoYi.JobWorker
dotnet run --project gateways/RuoYi.Gateway
```

- OpenAPI (`/openapi/v1.json`) and Scalar are mapped **only in Development**.
- `tests/RuoYi.IntegrationTests/DiSmokeTests.cs` is currently WIP and can break `dotnet build RuoYi.Net.slnx` with missing `AddRuoYi*`/`ClearProviders` extension methods. If that file is the only failure, build the project you changed instead of “fixing” unrelated test code.

## Architecture and wiring

- Dependency direction: `Api → Application → Domain ← Infrastructure`; `SharedKernel` is cross-cutting; `Api.Contracts` holds DTOs, `LoginUser`, events, and cross-module interfaces used by both Application and Infrastructure.
- `RuoYi.Api` is the only web host and one of only two hosts with `MediatorEnableSourceGenerator=true`. `RuoYi.JobWorker` is the other. **Only hosts may install `Mediator.SourceGenerator`**; other projects reference only `Mediator.Abstractions`.
- Host startup order in `src/RuoYi.Api/Program.cs` matters: `AddControllers` → `AddRuoYiApplication` → `AddMediator(ServiceLifetime.Scoped)` → `AddRuoYiInfrastructure` → `AddRuoYiJson`. `AddRuoYiJson` rewrites the MVC/HTTP JSON options, so call it last.
- Mediator **must be Scoped** (the default Singleton captures Scoped FreeSql/repositories/context); see `Program.cs`.
- `UseRuoYiInfrastructure()` order is Authentication → Authorization → CurrentUserScope. `CurrentUserContext` is `AsyncLocal`, populated by `JwtBearerEvents.OnTokenValidated`, and consumed by audit AOP and data permission — don't reorder or bypass it.
- `gateways/RuoYi.Gateway` and `workers/RuoYi.JobWorker` are scaffolds: the gateway only maps `/` to “Hello World” (YARP is referenced but not wired), and the worker only runs a timer placeholder (Quartz is referenced but not wired). Don't assume routing or scheduling exists.
- `tests/RuoYi.ArchTests` is referenced in `Directory.Build.props` comments but is **not in the solution and currently contains no test source**; architecture rules are not actually enforced yet.

## API contract quirks

- Controllers are thin: bind → `mediator.Send(...)` → return the POCO/`PageResult<T>`. `ResultWrapperFilter` wraps the result as `R<T>` (`code/msg/data`).
- Do not wrap manually unless intentional; values already of type `R<T>` are passed through.
- Error handling: throw `ServiceException` / `NotLoginException` / `NotPermissionException` / `NotRoleException`. `GlobalExceptionFilter` keeps HTTP 200 and puts the business code in `R.code`; 401 additionally sets the HTTP status to 401.
- Global JSON is camelCase (`JsonSerializerDefaults.Web`), nulls are omitted, `long`/`ulong` values serialize as strings (snowflake-ID safety), and dates use `yyyy-MM-dd HH:mm:ss`.
- Only fields with explicit `[JsonPropertyName]` use other casing — e.g. `LoginVo` uses `access_token` / `expire_in`. Preserve these annotations when editing DTOs.
- Authorization uses custom `[RequirePermission("system:user:list")]` / `[RequireRole(...)]` attributes checked by the globally registered filter. `[Authorize]` is still needed for authentication; do not add ASP.NET permission policies for these.
- `PageQuery` defaults to `PageSize = int.MaxValue` (query all rows). Always honor the incoming page fields in new list handlers.
- Response status codes live in `SharedKernel.Domain.HttpStatus` (including `WARN = 601`); use those constants rather than raw numbers.

## Persistence / FreeSql rules

- FreeSql runs with `UseAutoSyncStructure(false)`: the existing Java-owned schema is authoritative, this repo has **no migrations**, and table/column names are snake_case.
- New entities must be registered in `EntityModelMapper.Entities`; composite-key tables must also be added to `CompositeKeyTables`. Mapping is centralized because the Domain layer has no ORM dependency.
- Audit fields (`create_*` / `update_*`), snowflake IDs, and `del_flag` are handled by `AuditAop` / global filters. Don't set them manually in handlers.
- Logic delete works only for entities inheriting `LogicalDeleteEntity`. Raw SQL bypasses global filters and data permission — query-side code must use `ISelect` and `.ApplyDataPermission(...)`.
- `DataPermissionExtensions` supports the six `DataScopeType` modes; superadmin/unauthenticated callers are not filtered.

## Conventions and tooling

- Keep XML docs, log messages, and user-facing error text in Chinese, matching the existing code.
- Existing style: file-scoped namespaces, `sealed` classes, CQRS commands/queries as `sealed record`, handlers with primary constructors, explicit types/`var` avoided per `.editorconfig`.
- Package versions live **only** in `Directory.Packages.props` (central package management with transitive pinning). Add a `<PackageVersion>` there and use a versionless `<PackageReference>` in the csproj.
- Package versions are deliberately pinned (FreeSql 3.5.311, Mediator 3.0.2, xUnit 2.9.x); the migration docs require OpenAPI diff / Verify snapshots / integration regression before bumping them.
- `tools/Probe` is a scratch FreeSql probe outside the solution — do not treat it as production code or delete it without checking.
- Default `appsettings.json` points at MySQL (`127.0.0.1:3306`, database `ry-vue-plus`) and Redis (`127.0.0.1:6379`) and contains sample JWT/encryption keys. Real endpoints, credentials, and the existing schema are external prerequisites; there is no Docker Compose or secret-management setup in this workspace.
