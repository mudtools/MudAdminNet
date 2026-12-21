# Changelog

[简体中文](CHANGELOG.md) | **English**

All notable changes to this project are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the version number follows [Semantic Versioning](https://semver.org/).
The version number is authoritative in `<Version>` of `backend/Directory.Build.props` (the admin console "About" page displays it through `GET /system/about`).

## [Unreleased]

## [1.0.2] - 2026-12-13

First formal release: a complete **.NET 10/11 + Vue 3** rewrite of [RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus) 6.x,
with a DDD + CQRS (Mediator) + FreeSql backend and a three-client pnpm workspace frontend (admin console / business workbench / mobile app).

> This file is written for the first time; changes across `1.0.0` ~ `1.0.2` are consolidated into this section. The "Changed" and "Removed" entries describe internal consolidation completed before release and do not imply any external compatibility commitment.

### Added

**Backend framework and platform capabilities**

- Layered skeleton: `SharedKernel` / `Api.Contracts` / `Domain` / `Application` / `Infrastructure.Abstractions` plus adapters; modules may reference only the first three, and the boundary is enforced by `ArchTests`.
- CQRS pipeline: Mediator source-generated handlers, transaction pipeline (`ITransactionalCommand`), FluentValidation use-case validation, operation logging and data-permission behaviours.
- Persistence: FreeSql CodeFirst schema sync with explicit entity mappings, read models, paging whitelist (`OrderByMapper`), and data permissions enforced on every Update/Delete.
- Transactional messaging: domain event Outbox (enqueued before commit) + Inbox idempotent deduplication (`sys_event_inbox`) + cross-process integration event extension points.
- Authentication and authorization: JWT + Redis session double check, single-use refresh rotation, BCrypt (compatible with existing hutool `$2a$` hashes), clientid validation, permission filter, cross-client authorization tickets.
- Unified resource grants: the single table `sys_resource_grant` carries row-level grants for documents, workflow initiation scope and AI knowledge bases (additive grants combined with data scope via OR).
- Installation wizard: `/install` probes database / cache / vector store → creates schema → writes seeds → persists `appsettings.Install.json` → hot reload; supports MySQL / PostgreSQL / SQL Server / Oracle / SQLite.
- Seed engine: declaration separated from persistence, module `IInstallSeedContributor`, demo data marked with `Demo` and reconciled idempotently.
- Object storage: local disk fallback + S3 compatible, multiple configuration sources and private download paths.
- Document processing: NPOI import/export, PDFsharp-MigraDoc PDF, print rendering, PdfPig text extraction, PaddleOCR image recognition (pure C# kernel, no ONNX Runtime).
- Field and API encryption: field-level AES / SM4 / RSA / SM2 + API-level RSA + AES request decryption.
- Integrations: MQTT client (MQTTnet), IP2Region offline geolocation, SMS and email verification codes.
- Observability: OpenTelemetry (AspNetCore / HTTP / Runtime) + Serilog + TraceId enrichment + liveness / readiness probes.
- Scheduling: Quartz multi-executor (API management side plus JobWorker / AiWorker executors on two physically isolated named schedulers), AdoJobStore, RabbitMQ cross-instance broadcast, sharding and MapReduce, plus the merged executor `MudAdmin.Worker`.
- Messaging: SSE long connections + Redis Pub/Sub cross-node broadcast, multi-tab coexistence, session revocation propagation, heartbeat revalidation.
- Code generation: import database schema → generate Domain / Application / Persistence / Controllers following the module convention; the output compiles.
- Bill numbering: template DSL + atomic database sequence allocation + server-side preview / explicit reset.

**Business modules**

- Workflow: warm-flow approval semantics and designer contract ported (categories / definitions / designer / forms / SpEL / approval / event waiting / CC / triggers / webhooks / print templates).
- Document center: card and list views, categories and tags, recycle bin, sharing and public access, access logs, statistics, document-level grants, Office and PDF preview in the browser.
- AI chat: Microsoft Agent Framework + MCP server/client, multi-model registry, agent versions, prompts, tool authorization, skill packages, session history, multimodal attachments, usage quotas, remote file parsing.
- AI knowledge base: full RAG pipeline (import and text extraction including OCR → multi-strategy chunking → hybrid vector and keyword retrieval → RRF fusion → reranking → citation traceback), quotas and resource grants; vector stores support BuiltIn / pgvector / Qdrant.

**Hosts and deployment**

- Four backend hosts: Api (thin host: controllers + filters + middleware + JSON pipeline), JobWorker, AiWorker, Worker (merged executor); AppHost (Aspire) brings up MySQL / Redis / RabbitMQ with one command.
- Deployment profiles `Deployment:Profile`: `Single` / `ApiOnly` / `Cluster` (released only when all three keys are present).
- Configuration governance: a single load chain of shared baseline → shared environment overrides → host baseline → host environment overrides → install file → environment variables; `config.manifest.json` registers every key and distinguishes `decision` / `wiring`.

**Frontend: three clients and shared packages**

- `@mud/admin-web` admin console (evolved from bell-plus / Vben 5.7): system management, organization and permissions, unified resource grants, business apps, bill rules, document center, AI governance (models / agents / prompts / tools / MCP / knowledge bases / usage), workflow, monitoring, code generation.
- `@mud/biz-web` business workbench: dashboard, AI chat and knowledge consumption, document center, workflow initiation and to-dos, messages, profile, business app entries.
- `@mud/mobile-app` mobile app (Vant + Capacitor): dual H5 and native output, AppId `net.mudadmin.app`.
- 12 shared packages: `contracts` / `core` / `foundation` / `stores` / `styles` / `ui` / `shell` / `workflow` / `ai` / `documents` / `markdown` / `selectors`; unified HTTP/SSE runtime, session refresh, platform error codes, document preview and Markdown rendering pipelines.

**Engineering and quality gates**

- 8 test projects: ArchTests (layering / dependencies / transactions / time / JSON / logging / naming / configuration / seeding), ContractTests, UnitTests, IntegrationTests plus 4 module test suites.
- `backend/tools/gate.ps1`: build + all test projects + offline integration; `-Profile Full` adds E2E, coverage thresholds and code generation smoke.
- Frontend gates: `pnpm lint && pnpm typecheck && pnpm test:unit`, plus boundary / duplicate / secret / API drift / artifact size checks.

### Changed

- Configuration baseline consolidation: leaf keys 220 → 152 (187 → 119 after deduplication); tuning keys identical to `Options` defaults were removed.
- Retention unified into `Retention:*Days` (9 entries, `≤0` = never purge, `>3650` refuses startup) instead of being scattered across `Scheduling` / `DocumentLibrary` / `Workflow` / `Ai`.
- Outbound policy unified into the three-state `Outbound` (`Disabled` / `PublicOnly` / `AllowList`), with all three call sites sharing `OutboundPolicyGuard`; allow-list matching unified to "`*.example.com` matches subdomains only, bare domains match exactly".
- Job lists unified into `SchedulingSlices:{Job|Ai}:Jobs` in `appsettings.Shared.json`; hosts only declare which slice they run, and a missing or empty slice refuses startup.
- Development configuration consolidated: three Development/Local pairs merged into `appsettings.Shared.Development.json`, with the load order "shared < shared environment < host baseline < host environment < install file < environment variables".
- Captcha baseline is `Type=math` / `NumberLength=2` / `CharLength=4`; a single-digit `math` captcha refuses startup in production, and out-of-range `NumberLength` or `CharLength<4` for non-`math` types also refuses startup.
- `Ai:RemoteFile` dropped its `Enabled` / `AllowedDomains` switches in favour of the single `Outbound:AiRemoteFile:Mode` (`Disabled` means the capability is off).
- `Workflow:FormData:ExportMaxRows` moved from raw configuration reads back into `WorkflowFormDataOptions`.

### Removed

- Dead keys: `Pdf:FontFamily` (never effective), `Urls` (superseded by `launchSettings.json` / `ASPNETCORE_URLS`), `Jwt:Issuer` / `Jwt:Audience` (class defaults), `Observability:OtlpEndpoint`, `FreeSql:SlaveConnectionString`, `Ai:VectorStore` connection keys, the `Sms` sample block, `Scheduling:Broadcast:HostName` (now injected at deployment).
- `appsettings.Local.json` (3 files) and the `local` profile in `launchSettings.json`; the `Local` environment name remains as an alias equivalent to `Development` (no separate Local files or configuration).

### Security

- Secrets are injected at deployment time only (`Jwt__IssuerSigningKey` ≥32 bytes, `Encryption__Password`, `ApiDecrypt__PrivateKey`); the repository contains no usable secrets, and sample development keys live only in `appsettings.Shared.Development.json`, which is not shipped in release artifacts.
- Outbound SSRF protection: HTTPS only, no redirects / cookies / proxies, connection pinned to the validated IP, public address validation, optional host allow-list.
- Data permissions and IDOR: Update/Delete always apply `ApplyDataPermissionAsync`, so invisible rows are treated as non-existent.
- Long IDs beyond the JavaScript safe integer range are always serialised as strings (both over HTTP and on the SSE/Redis side channel).
- Dangerous defaults are rejected at startup: empty or loopback RabbitMQ host, MQTT enabled without a host, SMS enabled without a usable account, `AllowList` without entries, out-of-range retention, invalid outbound mode, and invalid or incomplete field-encryption algorithm/key configuration.
- Failure messages do not leak internal network details; the request decryption private key is held only by the backend, while clients hold the paired public key.

### Documentation

- `docs/需求说明-01~06` split by capability; the validation conclusions and final implementation of the configuration governance work are recorded in Appendix F of `docs/需求说明-01-系统基础设施.md`; `docs/contracts/*.json` holds shared frontend/backend contract fixtures.
- `AGENTS.md` / `backend/AGENTS.md` / `frontend/README.md` provide hard constraints, commands and reading routes.

[Unreleased]: https://gitee.com/mudtools/MudAdminNet/compare/v1.0.2...HEAD
[1.0.2]: https://gitee.com/mudtools/MudAdminNet/releases/tag/v1.0.2
