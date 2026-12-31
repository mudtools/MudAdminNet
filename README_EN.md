# MudAdmin.Net

[简体中文](README.md) | **English**

[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![.NET 10/11](https://img.shields.io/badge/.NET-10%20%2F%2011-512BD4)](https://dotnet.microsoft.com/)
[![Vue 3](https://img.shields.io/badge/Vue-3.5-42b883)](https://vuejs.org/)
[![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20Linux%20%7C%20Docker-lightgrey)](#deployment)
[![PRs Welcome](https://img.shields.io/badge/PRs-welcome-brightgreen.svg)](#contributing)

**One .NET foundation, three clients, AI-native.** Built on a unified identity, permission and business foundation, it ships governed agent orchestration, traceable RAG knowledge, workflow and a document center — an enterprise application platform for single-organization private deployment.

- 🧠 **AI-native**: governed agent orchestration + traceable RAG knowledge; AI write actions always "propose + confirm", keeping humans in the loop.
- 🧩 **One foundation, three clients**: admin console / business workbench / mobile app share the twelve `@mud/*` packages, unifying request, session, permissions and UI.
- 🔒 **Private & auditable**: field-level encryption, row-level grants and full audit; fully on .NET with no Java dual stack or routing gateway.
- ⚙️ **Engineering-grade foundation**: DDD + CQRS + FreeSql, multi-dialect database, multi-executor scheduling, Outbox / Inbox and automated quality gates.

> **🚀 Live demo: [demo.mudtools.cn](https://demo.mudtools.cn/)** — no deployment needed; try all three clients: admin `/admin/` · business `/biz/` · mobile H5 `/m/`

<details>
<summary>📖 Overview & reading guide</summary>

Originating as a **.NET 10/11 + Vue 3** rewrite of the Java project [RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus) 6.x, MudAdmin.Net has evolved into an **AI-native enterprise application platform** for single-organization private deployment: built on unified identity, permissions and business foundation, centered on governed agent orchestration and traceable RAG knowledge, with workflow, document center and three client apps included. AI write actions always require an explicit proposal and human confirmation (see [docs/产品概览.md](docs/产品概览.md)).

The backend follows a **DDD + CQRS (Mediator) + FreeSql** layered architecture. The frontend is a **pnpm workspace** rooted at `frontend/`: the admin console evolves from **bell-plus / Vben 5.7**, alongside a business workbench and a Vant + Capacitor mobile app, with twelve shared packages unifying request, session, storage, UI, AI, document and tooling capabilities. The project is **fully implemented on .NET** — there is no Java dual stack and no routing gateway.

> Read [AGENTS.md](AGENTS.md) before changing code (hard constraints, commands, reading routes); backend layering / CQRS / transaction details live in [backend/AGENTS.md](backend/AGENTS.md), frontend in [frontend/README.md](frontend/README.md).

</details>

<details>
<summary>🧭 Table of contents</summary>

- [Why MudAdmin.Net](#why-mudadminnet)
- [Capabilities](#capabilities)
- [Screenshots](#screenshots)
- [Tech stack](#tech-stack)
- [Repository layout](#repository-layout)
- [Requirements](#requirements)
- [Quick start](#quick-start)
- [Tests and gates](#tests-and-gates)
- [Deployment](#deployment)
- [Configuration governance](#configuration-governance)
- [Documentation](#documentation)
- [Open source acknowledgements](#open-source-acknowledgements)
- [Contributing](#contributing)
- [Conventions](#conventions)

</details>

---

## Why MudAdmin.Net

| Dimension | Typical RuoYi-Vue-Plus style admin | MudAdmin.Net |
| --- | --- | --- |
| Stack | Java monolith | **.NET 10/11 end-to-end** (DDD + CQRS + FreeSql), no Java dual stack |
| AI | Integrate on your own | **Governed agent orchestration** + multi-model / tool authorization / two-way MCP; write actions always "propose + confirm" |
| Knowledge base | None | **Traceable RAG**: multi-format extraction, hybrid retrieval, reranking, citation traceback, row-level grants |
| Delivery | A single admin console | **One foundation, three clients**: admin / business workbench / mobile |
| Business | Basic CRUD | Workflow, document center, online forms, code generation and bill numbering out of the box |
| Privacy | Relies on external services | **Fully private**: field-level encryption, unified audit, no outbound by default |

> In short: to ship a "private + AI-native + three-client" enterprise platform on .NET, MudAdmin.Net gives you the foundation, the AI and the business capabilities all at once.

---

## Capabilities

![System functional architecture: one platform, three delivery channels](images/system-functional-architecture.png)

The architecture is organized in five layers — **delivery entrances** (admin console / business workbench / mobile app, sharing the twelve `@mud/*` packages), **AI capabilities** and **business applications** (modules enabled on demand), plus **platform services** and the **foundation** (mandatory base capabilities) — unified across identity, permissions, messaging and audit.

**Business applications** (modules enabled on demand)

| Area | Summary |
| --- | --- |
| Workflow | warm-flow approval semantics ported to native .NET: designer, online forms, SpEL, approve / return / reject / delegate / countersign / add approvers / timeout auto-approval, connectors & triggers |
| AI chat | Microsoft Agent Framework (Agent + Workflows) + two-way MCP; multi-model registry, agent versions, prompt center, tool authorization, skill packages, session history & multimodal attachments, usage quotas |
| AI long-term memory | Per-user long-term memory (preferences / facts / tasks): type & keyword retrieval, quotas, expiry cleanup |
| AI knowledge base | Full RAG pipeline: multi-format import & text extraction (incl. OCR), multi-strategy chunking, hybrid vector + keyword retrieval, reranking & citation traceback, row-level grants, cross-base operations |
| Document center | Categories / tags, favorites & recent, recycle bin, sharing & anonymous access, Office / PDF preview, access statistics, document-level grants |
| Business apps & entrances | App catalog and "My Apps", menu domains (admin / business · app), publish / offline lifecycle, mobile entries trimmed by authorization |

**Platform services** (shipped with the base platform)

| Area | Summary |
| --- | --- |
| Authentication & sessions | JWT + Redis session double check, single-use refresh rotation, captcha / SMS / email codes, social sign-in; the session is cleared only when invalidated |
| Organization & permissions | Users / roles / departments / posts / menus / clients / dictionaries / parameters; six data scopes, batch role membership, import / export |
| Unified resource grants | One table carrying row-level grants for documents, workflow initiation scope and AI knowledge bases, additive over data scope; server-issued descriptors, shared `ResourceGrantEditor` on the frontend |
| Security & compliance | Field-level AES / SM4 / RSA / SM2 encryption and request decryption, sensitive-term rules, rate limiting, full login & operation audit trails |
| Internationalization | Menu `i18n_key` + vue-i18n packs on all three clients; server Messages and language negotiation; response translation fields backfilled by type |
| Monitoring & operations | Server / cache / online users / login logs / operation logs / scheduled jobs & job logs |
| Scheduling | Quartz multi-executor, two physically isolated scheduler tables, RabbitMQ cross-instance broadcast, heartbeat & exponential-backoff retry |
| Messaging | SSE + Redis Pub/Sub cross-node broadcast, multi-tab coexistence, in-app messages & announcements; `kicked` stops only the current tab, `revoked` signs out |
| Object storage & document processing | Local disk fallback + S3-compatible storage, presigned private downloads; NPOI / PDFsharp / PdfPig / PaddleOCR import, export and recognition |
| Code generation | Import a table schema and generate entities / DTOs / commands & queries / repositories & mappings / controllers following the module convention; the output compiles |
| Bill numbering | Template DSL + atomic database sequence allocation and server-side preview, shared by online forms, business modules and code generation |

**Foundation**

| Area | Summary |
| --- | --- |
| Installation wizard | First launch opens `/install`: environment pre-checks → create schema → CodeFirst tables → core & module seeds → administrator → config persisted; the API hot-reloads connection settings |
| Module seeds & demo data | C# seeds are the single source and modules declare their own ID ranges; reconciliation fills gaps without overwriting; demo data is written explicitly and never revived at runtime |
| Data consistency & events | DDD aggregates + CQRS transaction pipeline, aggregate events, domain event Outbox / Inbox, cross-process integration events |
| Integrations | MQTT client, offline IP geolocation database, SMS / email sending |
| Observability & deployment | OpenTelemetry + Serilog (`TraceId`); Single / ApiOnly / Cluster profiles, Aspire local orchestration |
| Three-client frontend | Admin console / business workbench / mobile app; twelve shared packages unify requests, SSE, sessions, storage, UI, workflow, AI and document capabilities |

---

## Screenshots

The following screenshots are captured from the **admin console** runtime, grouped by feature. The business workbench and mobile UI can be tried directly in the [live demo](https://demo.mudtools.cn/).

### Sign-in and dashboard

|                        Sign-in                         |                        Dashboard                        |                               Preferences                                |
| :----------------------------------------------------: | :-----------------------------------------------------: | :----------------------------------------------------------------------: |
| <img src="images/login.png" alt="Sign-in" width="300"> | <img src="images/home.png" alt="Dashboard" width="300"> | <img src="images/Preferences_Setting.png" alt="Preferences" width="300"> |

### Organization and permissions

|                        Users                        |                        Roles                        |                        Departments                        |
| :-------------------------------------------------: | :-------------------------------------------------: | :-------------------------------------------------------: |
| <img src="images/user.png" alt="Users" width="300"> | <img src="images/role.png" alt="Roles" width="300"> | <img src="images/dept.png" alt="Departments" width="300"> |

|                        Posts                        |                        Menus                        |                        Dictionaries                        |
| :-------------------------------------------------: | :-------------------------------------------------: | :--------------------------------------------------------: |
| <img src="images/post.png" alt="Posts" width="300"> | <img src="images/menu.png" alt="Menus" width="300"> | <img src="images/dict.png" alt="Dictionaries" width="300"> |

### Scheduling and workflow

|                          Jobs                           |                               Workflow definition                                |
| :-----------------------------------------------------: | :------------------------------------------------------------------------------: |
| <img src="images/scheduler.png" alt="Jobs" width="300"> | <img src="images/workflow_definition.png" alt="Workflow definition" width="300"> |

### AI chat and model management

|                          AI chat                           |                             Conversation                              |
| :--------------------------------------------------------: | :-------------------------------------------------------------------: |
| <img src="images/assistant.png" alt="AI chat" width="300"> | <img src="images/assistant-dialog.png" alt="Conversation" width="300"> |

|                         AI models                          |                           Model editor                            |
| :--------------------------------------------------------: | :---------------------------------------------------------------: |
| <img src="images/aimodel.png" alt="AI models" width="300"> | <img src="images/aimodeledit.png" alt="Model editor" width="300"> |

### AI agents and tools

|                           AI agents                            |                             Agent chat                              |
| :------------------------------------------------------------: | :-----------------------------------------------------------------: |
| <img src="images/ai-agentpng.png" alt="AI agents" width="300"> | <img src="images/assistant_agent.png" alt="Agent chat" width="300"> |

|                          AI tool authorization                          |                          Usage analytics                          |
| :---------------------------------------------------------------------: | :---------------------------------------------------------------: |
| <img src="images/ai-tools.png" alt="AI tool authorization" width="300"> | <img src="images/ai-usage.png" alt="Usage analytics" width="300"> |

### AI knowledge base

|                            Knowledge bases                            |                                Knowledge documents                                 |                                    Chunk viewer                                     |
| :-------------------------------------------------------------------: | :--------------------------------------------------------------------------------: | :---------------------------------------------------------------------------------: |
| <img src="images/ai-knowledge.png" alt="Knowledge bases" width="300"> | <img src="images/ai-knowledge-document.png" alt="Knowledge documents" width="300"> | <img src="images/ai-knowledge-document-section.png" alt="Chunk viewer" width="300"> |

|                                   Documents & indexing                                    |
| :---------------------------------------------------------------------------------------: |
| <img src="images/ai-knowledge-document-index.png" alt="Documents & indexing" width="300"> |

### Document center

|                          Document list                           |                              Document preview                               |
| :--------------------------------------------------------------: | :-------------------------------------------------------------------------: |
| <img src="images/documents.png" alt="Document list" width="300"> | <img src="images/documents_preview.png" alt="Document preview" width="300"> |

---

## Tech stack

### Backend

| Area                    | Choice                                                                                                                                                  |
| ----------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Language / runtime      | C# / .NET 10/11 (multi-target `net10.0;net11.0`)                                                                                                        |
| ORM                     | FreeSql 3.5.312 (MySQL / PostgreSQL / SQL Server / Oracle / SQLite, explicit entity mappings, CodeFirst schema sync)                                    |
| CQRS / events           | Mediator 3.0.2 (source-generated handler discovery)                                                                                                     |
| Cache / distributed     | Redis (SE.Redis 3.4.35) + HybridCache 10.11.1 (net11: 11.0.1) + DistributedLock.Redis 1.1.1                                                             |
| Authentication          | JWT + Redis session + BCrypt.Net-Next 4.2.1 + BouncyCastle 2.7.0 (Chinese national cryptography)                                                        |
| Scheduling              | Quartz.NET 4.7.3 (net10) / 4.8.1 (net11)                                                                                                                |
| Messaging               | In-house Outbox / Inbox + RabbitMQ.Client 7.2.2 (scheduler cross-instance broadcast / integration event extension point)                                |
| Push                    | SSE + Redis Pub/Sub                                                                                                                                     |
| Validation              | FluentValidation 12.2.0 (use-case pipeline)                                                                                                             |
| Storage                 | AWSSDK.S3 4.1.0.1 (local disk fallback)                                                                                                                 |
| Documents / OCR         | NPOI 2.8.1 / PDFsharp-MigraDoc 6.2.4 / PdfPig 0.1.16 / SimdPaddleOCR 3.0.0 / SkiaSharp 3.119.4                                                          |
| AI / MCP                | Microsoft.Agents.AI 1.28.0 + Microsoft.Extensions.AI 10.11.1 (net11: 11.0.1) + MCP C# SDK 2.4.0 + OpenAI SDK 2.15.0                                     |
| Vectors / reranking     | BuiltIn in-process cosine / PostgreSQL pgvector (Npgsql 5.0.18) / Qdrant; Microsoft.ML.Tokenizers 3.0.0 (OCR runs on a pure C# kernel, no ONNX Runtime) |
| Integrations            | MQTTnet 5.2.0.1603 / IP2Region.Net 3.0.2 / AlibabaCloud.OpenApiUtil 1.1.4                                                                               |
| Logging / observability | Serilog 4.4.1 + OpenTelemetry 1.21.0                                                                                                                    |
| API docs                | Microsoft.AspNetCore.OpenApi 10.0.15 + Scalar 3.0.0                                                                                                     |
| Testing                 | xunit 2.9.3 + Testcontainers 4.17.0 + NetArchTest 1.3.2 + NSubstitute 6.2.0 + Respawn 7.0.0                                                             |
| Dev orchestration       | Aspire 13.6.5                                                                                                                                           |

### Frontend

The workspace contains three applications and twelve shared packages:

- `@mud/admin-web`: the admin console, evolved from [bell-plus](https://gitee.com/dapppp/bell-plus), aimed at system administrators.
- `@mud/biz-web`: the business workbench, reusing PC shared UI, workflow, AI and document capabilities.
- `@mud/mobile-app`: the mobile app, built with Vant + Capacitor and shipped as both H5 and native assets.
- `@mud/contracts`, `@mud/core`, `@mud/foundation`, `@mud/stores`, `@mud/styles`, `@mud/ui`, `@mud/shell`, `@mud/workflow`, `@mud/ai`, `@mud/documents`, `@mud/markdown`, `@mud/selectors`: contracts, HTTP/SSE/session, crypto and i18n data, state, styles, UI, layout, workflow, AI views and logic, document API/preview/sharing, Markdown rendering pipeline, and generic selector logic. Per-package responsibilities are documented in [frontend/README.md](frontend/README.md) §Shared packages.

bell-plus itself is a single-repository refactor of [Vben 5.7](https://github.com/vbenjs/vue-vben-admin) under the MIT license. See "Upstream and credits" in [frontend/admin/README.md](frontend/admin/README.md).

| Area              | Choice                                                                                               |
| ----------------- | ---------------------------------------------------------------------------------------------------- |
| Framework         | Vue 3.5.46 + Vue Router 5.5.1 + Pinia 4.1.0 (PC); vue-router on mobile                               |
| Build             | Vite 8.3.8 (rolldown) + TypeScript 6.0.3                                                             |
| PC components     | antdv-next 1.8.2 + @antdv-next/icons 1.1.2                                                           |
| Mobile components | Vant 4.10.2 + Capacitor 8.6.3                                                                        |
| Styling           | Tailwind CSS 4.3.3 (CSS-first `@theme`) + Sass 1.108.2                                               |
| Requests          | Shared `@mud/core` runtime: alova 3.5.3 + axios 1.19.0 adapter                                       |
| PC tables         | vxe-table 4.20.9 + vxe-pc-ui 4.16.25                                                                 |
| Form designer     | form-create-antd-designer-next 3.5.5 + @form-create/antdv-next 3.3.6                                 |
| Charts / editor   | echarts 6.1.0 / @tiptap 3.30.1                                                                       |
| Document preview  | @vue-office/docx 1.6.3 / @vue-office/excel 1.7.14 / @vue-office/pdf 2.0.10 / @file-viewer/pptx 3.3.7 |
| i18n              | vue-i18n 11.4.23                                                                                     |
| Testing           | Vitest 5.1.1 (happy-dom 21.0.4) + @vue/test-utils 2.6.0                                              |
| Package manager   | pnpm 12.21.0 (`frontend/` workspace root, lockfile not committed)                                    |

---

## Repository layout

```
mudadmin/
├── backend/                            # .NET solution MudAdmin.slnx (41 projects)
│   ├── framework/                      # Shared framework and adapters (16 projects)
│   │   ├── MudAdmin.SharedKernel/         # Domain primitives, R<T>/PageResult, marker attributes, Options (no Web/ORM dependencies)
│   │   ├── MudAdmin.Api.Contracts/        # Cross-module contracts: DTOs / ports / integration events / scheduling abstractions
│   │   ├── MudAdmin.Domain/               # System domain aggregates (System / Tool / Shared)
│   │   ├── MudAdmin.Application/          # Use cases: Command / Query / Handler / pipeline behaviors
│   │   ├── MudAdmin.Infrastructure.Abstractions/ # Abstractions modules may reference (mapping SPI / job base classes / install seeds)
│   │   ├── MudAdmin.Hosting/              # Shared host kernel: configuration / context / permissions / push / serialization / observability
│   │   ├── MudAdmin.Documents/            # Document capabilities: Excel / PDF / printing / text extraction / OCR
│   │   ├── MudAdmin.Persistence.FreeSql/  # FreeSql persistence, Outbox / Inbox, read models, unified resource grants
│   │   ├── MudAdmin.Caching.Redis/        # Redis cache, sessions and message bus
│   │   ├── MudAdmin.Identity/             # Sign-in, tokens, key governance, social login
│   │   ├── MudAdmin.Platform/             # Platform integrations: notifications / MQTT / crypto / IP geolocation / health checks
│   │   ├── MudAdmin.Platform.Scheduling/  # Scheduling adapter: Quartz composition / execution / broadcast / health checks
│   │   ├── MudAdmin.Platform.Storage/     # Object storage adapter: local disk + S3 compatible
│   │   ├── MudAdmin.AI/                   # Microsoft Agent Framework + M.E.AI + MCP + reranking
│   │   ├── MudAdmin.Seeding/              # Seed engine: declaration / validation / persistence / reconciliation / demo data
│   │   └── MudAdmin.Install/              # Installation wizard: wizard / probes / config writing / state / hot reload
│   ├── modules/                        # Vertical slices: every module has fixed Api / Core / Jobs segments (12 projects)
│   │   ├── Demo/                          # Reference module (copy this pattern for new modules)
│   │   ├── Workflow/                      # Workflow (warm-flow port)
│   │   ├── DocumentLibrary/               # Document center
│   │   └── AIKnowledge/                   # AI knowledge base and RAG retrieval
│   ├── hosts/                          # 5 hosts
│   │   ├── MudAdmin.Api/                  # Thin host: controllers + filters + middleware + JSON pipeline + composition root
│   │   ├── MudAdmin.JobWorker/            # Quartz executor host (mudadmin / QRTZ_)
│   │   ├── MudAdmin.AIWorker/             # AI indexing executor host (mudadmin-ai / QRTZ_AI_)
│   │   ├── MudAdmin.Worker/               # Merged executor: all scheduling slices in one process
│   │   └── MudAdmin.AppHost/              # Aspire dev orchestration (MySQL / Redis / RabbitMQ + three hosts)
│   ├── tests/                          # 8 test projects: Arch / Contract / Unit / Integration + 4 module test suites
│   ├── tools/                          # gate.ps1 / contract-gate.ps1 / coverage-* + SeedDiff / SeedSmoke / GenCompileSmoke / AiVectorProviderSmoke
│   ├── appsettings.Shared.json         # Cross-host shared configuration
│   ├── appsettings.Shared.Development.json # Development overrides (not shipped in release artifacts)
│   └── config.manifest.json            # Configuration manifest (per-key registration + level classification)
├── frontend/                           # pnpm workspace root, home of root scripts and the catalog
│   ├── admin/                          # Admin console @mud/admin-web (evolved from bell-plus / Vben 5.7)
│   ├── home/                           # Business workbench @mud/biz-web
│   ├── app/                            # Mobile app @mud/mobile-app (Vant + Capacitor)
│   ├── packages/                       # contracts core foundation stores styles ui shell workflow ai documents markdown selectors
│   ├── internal/                       # Workspace-internal ESLint / Stylelint / TypeScript / Vite configuration
│   └── scripts/                        # Gate scripts + deploy/ (Dockerfile / nginx.conf)
├── db/quartz/                          # Quartz DDL for five dialects (mysql / oracle / postgres / sqlite / sqlserver)
├── docs/                               # Requirements 01~06 (by capability, appendices carry the former process-design notes) + blueprint / contracts
├── images/                             # README screenshots
└── .github/workflows/                  # backend-gate / frontend-gate / nightly / docker-images
```

Layer dependencies and assembly boundaries are enforced by `backend/tests/MudAdmin.ArchTests` — violations fail the build. The full dependency graph and "what each assembly must not reference" live in [backend/README.md](backend/README.md) §Solution structure. In one sentence: **modules may only reference `SharedKernel` / `Api.Contracts` / `Infrastructure.Abstractions`**, never adapters, the composition root or other modules; cross-module communication goes through Contracts integration events only.

---

## Requirements

| Dependency     | Version                                                                                                      | Required |
| -------------- | ------------------------------------------------------------------------------------------------------------ | -------- |
| .NET SDK       | .NET 10 (multi-target `net10.0;net11.0`; building `net11.0` needs the .NET 11 SDK)                           | Required |
| Node.js        | `^22.18.0 \|\| ^24.0.0`                                                                                      | Required |
| pnpm           | `>= 11` (pinned to `pnpm@12.21.0`)                                                                           | Required |
| Database       | MySQL 8.x / PostgreSQL / SQL Server / Oracle / SQLite, any one (Aspire uses MySQL 8.4)                       | Required |
| Redis          | 7.x (Aspire uses 7.4)                                                                                        | Required |
| Docker Desktop | Optional (Aspire dependency bring-up / full integration tests / local image builds)                          | Optional |
| RabbitMQ       | Optional (scheduler cross-instance broadcast)                                                                | Optional |
| pgvector       | Optional (external vector store for the AI knowledge base; BuiltIn is the default, Qdrant is also supported) | Optional |

> **Database and cache connections are not pre-configured.** The first launch opens the installation wizard (`/install`), which probes connectivity for the selected dialect (MySQL / PostgreSQL / SQL Server / Oracle / SQLite) and writes `appsettings.Install.json` into the API content root; alternatively `FreeSql__ConnectionString` / `Redis__Configuration` can be supplied through environment variables.
> JobWorker / AiWorker do not take part in installation and expose no installation entry point: they only read the same-named file **under their own content root** (a configuration snapshot produced by installation and distributed by the deployer) or environment variables injected by orchestration. They never read the API's private file. See "Quick start" and the executor deployment notes in [backend/README.md](backend/README.md).
> Business schema is synchronized automatically by FreeSql CodeFirst (`UseAutoSyncStructure(true)`) from explicit entity mappings. The repository's `db/` directory contains **only** Quartz DDL — no business DDL.

---

## Quick start

Pick the shortest path for your goal:

| Path | For | Entry |
| --- | --- | --- |
| 🚀 Live demo | Evaluate quickly at zero cost | Open [demo.mudtools.cn](https://demo.mudtools.cn/), no deployment |
| 🐳 One-command bring-up (Docker) | Fast local trial | `dotnet run --project hosts/MudAdmin.AppHost` (see "1. Bring up dependencies" below) |
| 💻 Source development | Extension / contribution | "2. Start the backend" → "4. Start the frontend" below |

### 1. Bring up dependencies (recommended, requires Docker)

Run from `backend/`. Aspire starts MySQL 8.4 / Redis 7.4 / RabbitMQ 4.1 and orchestrates the API, JobWorker and AiWorker:

```powershell
dotnet run --project hosts/MudAdmin.AppHost
```

### 2. Start the backend

```powershell
dotnet build MudAdmin.slnx
dotnet run --project hosts/MudAdmin.Api          # http://localhost:5000
dotnet run --project hosts/MudAdmin.JobWorker    # Quartz executor (system / business jobs)
dotnet run --project hosts/MudAdmin.AIWorker     # AI knowledge indexing executor
dotnet run --project hosts/MudAdmin.Worker       # merged executor (all slices in one process)
```

All four hosts load configuration in the same order (shared baseline → shared environment overrides → host baseline → host environment overrides → install file → environment variables), but they **do not share files**: each host reads only the `appsettings.Install.json` under its own content root (a distributed snapshot of the same connection settings), or environment variables injected at deployment time. In single-node mode the API hot-reloads connection settings after installation; executors still need a restart.

**Executor (JobWorker / AiWorker / Worker) deployment notes**: none of them exposes `/install` and none needs to run the installer. Connection settings come from the API installation output; pick one of the following:

- **Local publish debugging**: copy `appsettings.Install.json` from the API directory into each executor directory (one snapshot each) and start with `DOTNET_ENVIRONMENT=Development` (or the equivalent `Local`); `run.workers.ps1` (`run.workers.bat`) automates the copy and interactively starts the executors in merged or split shape. Cross-host development overrides (development encryption password, `Scheduling:UseAdoStore=true`, `Oss:RootPath`) come from the repository's `appsettings.Shared.Development.json`; `appsettings.Local.json` has been removed.
- **Aspire dev orchestration**: the AppHost's `WithReference` injects connection environment variables into every host, so no file copying is needed.
- **Production / cluster**: inject `FreeSql__ConnectionString` / `Redis__Configuration` through container orchestration or a secret manager; cross-process file sharing is not allowed.

The two standalone executors use distinct `Scheduling:SchedulerName` / `TablePrefix` values that match the DDL scripts (JobWorker = `mudadmin` / `QRTZ_`, AiWorker = `mudadmin-ai` / `QRTZ_AI_`). AiWorker additionally needs the same absolute `Oss:RootPath` as the API and JobWorker (knowledge indexing reads original files). The job list lives only in `SchedulingSlices:{Job|Ai}:Jobs` in `appsettings.Shared.json`; a host only declares which slice it runs, and a missing or empty slice refuses to start.

Executors do not issue tokens and do not need `Jwt:IssuerSigningKey`; however, shared configuration enables field encryption globally, so every host must supply `Encryption:Password` (a development password locally, `Encryption__Password` in production) or the startup self-check refuses to start.

### 3. First-run installation wizard

Open <http://localhost:5000/install>:

1. Pre-check database and cache connectivity;
2. Enter database / vector store / Redis / administrator account details (the vector store can be BuiltIn / PgVector / Qdrant; for PgVector only the target database extension is checked, not installed);
3. Create the schema and write seed data (core `InstallSeedData` plus each module's `IInstallSeedContributor`);
4. Persist `appsettings.Install.json`; the API hot-reloads and database / cache connections take effect. The vector store is a startup snapshot and requires restarting the API and executors.

The admin console also exposes `POST /system/module-seed/sync` for runtime seed reconciliation (page `system/module-seed`); demo data can only be written through the installation wizard or `POST /system/module-seed/demo-data`.

### 4. Start the frontend

Install from the `frontend/` workspace root; the three applications use separate commands and ports:

```powershell
pnpm install
pnpm dev:admin  # admin console, http://localhost:5666
pnpm dev:biz    # business workbench, http://localhost:5667
pnpm dev:app    # mobile H5, http://localhost:5668
```

The three applications can be started independently; in development they all proxy the `/dev-api` prefix to `http://127.0.0.1:5000` (the app can override it with `VITE_DEV_API_PROXY`). Production H5 base paths are `/admin/`, `/biz/` and `/m/`.

Build the admin console, business workbench and mobile H5:

```powershell
pnpm build:admin
pnpm build:biz
pnpm build:app:h5
```

Native builds require a full HTTPS API base URL and output to `frontend/app/dist/app`:

```powershell
$env:VITE_API_BASE_URL = 'https://api.example.com'
pnpm build:app:native
pnpm cap:sync        # sync into an existing Capacitor native project
```

`build:app:native` and `cap:sync` only produce assets and sync the project; they are not equivalent to installing on a device, signing, permissions or end-to-end acceptance.

---

## Tests and gates

### Backend

Run from `backend/`. **One command runs every gate** (`Fast` profile = build + all test projects + `Category=Component` offline integration):

```powershell
./tools/gate.ps1                  # Fast: mandatory before delivery
./tools/gate.ps1 -Coverage        # Fast + coverage threshold check (ratchet, see tools/coverage-thresholds.json)
./tools/gate.ps1 -Profile Full    # pre-release: + Category=E2E + coverage + code generation smoke
./tools/gate.ps1 -Profile Nightly # full run + performance cases (both TFMs)
./tools/gate.ps1 -IncludeSeedSmoke            # additionally run the seed idempotency smoke (needs a throwaway test database)
./tools/gate.ps1 -NoCoverage -SkipIntegration # troubleshooting only
```

Test projects are discovered by scanning `tests/**/*.csproj`, so a new test project is always executed and the list is not maintained by hand. To run a single suite:

```powershell
dotnet test tests/MudAdmin.ArchTests          # layering / dependencies / config manifest / transactions / naming gates
dotnet test tests/MudAdmin.ContractTests      # OpenAPI schema diff + golden payloads + permission catalog baseline
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
```

- The full `MudAdmin.IntegrationTests` suite needs Docker; `TransactionScopeTests` can point at a local database through the `MUDADMIN_TEST_MYSQL` environment variable; RabbitMQ cases are skipped automatically when Docker is unavailable (skips are reported, never faked as passes).
- Update contract baselines with `./tools/contract-gate.ps1 -UpdateBaseline` and review before committing.
- Seed reconciliation and smoke: `tools/SeedDiff` (read-only diff report), `tools/SeedSmoke` (idempotency against a throwaway database); vector store providers can be smoke-tested with `tools/AiVectorProviderSmoke`.

### Frontend

Run from the `frontend/` workspace root:

```powershell
pnpm check             # boundaries / duplicates / API drift / permissions / secrets / i18n / i18n namespaces
pnpm lint              # check + prettier + eslint + stylelint
pnpm format            # auto-fix
pnpm typecheck         # recursive check across all packages
pnpm test:unit         # check + gate script self-tests + per-package unit tests
pnpm gate              # full delivery gate: check / typecheck / lint / unit tests / three builds / size / artifacts
pnpm check:boundaries  # shared package and app dependency boundaries only
pnpm check:size        # artifact size budget
pnpm check:artifacts   # build artifact integrity
```

### CI

`.github/workflows/` mirrors the local gates:

| Workflow        | Trigger                                                         | Content                                                                                           |
| --------------- | --------------------------------------------------------------- | ------------------------------------------------------------------------------------------------- |
| `backend-gate`  | push / PR (`backend/**`, `docs/contracts/**`)                   | `gate.ps1` Fast profile                                                                           |
| `frontend-gate` | push / PR (`frontend/**`, contract baselines) + weekly schedule | `lint && typecheck && test:unit`; the scheduled run adds `pnpm gate`                              |
| `nightly`       | daily schedule / manual                                         | `gate.ps1 -Profile Nightly` (Redis from a service container, MySQL / RabbitMQ via Testcontainers) |
| `docker-images` | `v*` tags / manual                                              | Builds the API, JobWorker and frontend nginx static-site images (optional push to GHCR)           |

---

## Deployment

| Form          | Description                                                                                                                                                                                                                                                                                                                                                                                                                 |
| ------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Local publish | `scripts/backend-publish.ps1` (`scripts/backend-publish.bat` is a one-line launcher accepting both `/switch` and `-Switch` styles) publishes the backend and `scripts/backend-run-api.ps1` (`scripts/backend-run-api.bat`) starts the API; `scripts/backend-run-workers.ps1` (`scripts/backend-run-workers.bat`) interactively picks an executor shape (merged `mergedworker`, or split `jobworker` + `aiworker`) and starts it, copying `appsettings.Install.json` and `install-state.json` into each executor directory beforehand; frontend bundling uses `scripts/frontend-build-package.ps1` (`scripts/frontend-build-package.bat`) |
| Containers    | `backend/hosts/MudAdmin.Api/Dockerfile`, `backend/hosts/MudAdmin.JobWorker/Dockerfile` (SDK publish → aspnet runtime); the frontend static site uses `frontend/scripts/deploy/Dockerfile` + `nginx.conf`                                                                                                                                                                                                                    |
| Orchestration | `Deployment:Profile` selects the topology: `Single` (all-in-one) / `ApiOnly` (no executors) / `Cluster` (AdoStore + Redis instance registration + RabbitMQ broadcast all required, otherwise startup is refused)                                                                                                                                                                                                            |

Secrets are injected at deployment time only: `Jwt__IssuerSigningKey` (≥32 bytes), `Encryption__Password`, `ApiDecrypt__PrivateKey`. The repository contains no usable secrets and offers no switch to disable validation. Operational details are in [docs/系统部署运维手册-v1.0.md](docs/系统部署运维手册-v1.0.md) (Chinese).

---

## Configuration governance

- **Configuration manifest**: `backend/config.manifest.json` registers every configuration leaf key and its consumers, classified by `level: decision|wiring` (`wiring` entries are marked "do not modify"). `ArchTests.ConfigManifestArchitectureTests` validates both directions — unregistered keys, registered-but-missing keys and missing `level` all fail the test.
- **Shared configuration**: `backend/appsettings.Shared.json` holds cross-host keys (`Outbox` / `Display` / `Observability` / `Mqtt` / `Retention` / `Outbound` / `Oss` / shared `Scheduling` entries / `SchedulingSlices`); host files only carry deltas. Development overrides live in `appsettings.Shared.Development.json` and are not shipped in release artifacts.
- **Load order**: shared baseline → `appsettings.Shared.{Env}.json` → host `appsettings.json` → host `appsettings.{Env}.json` → `appsettings.Install.json` → environment variables.
- **Startup self-checks**: `ConfigConsistencyValidator` (cross-key consistency; `Error` refuses startup, `Warning` logs and continues) plus `SchedulingOptionsValidator` / `RetentionOptionsValidator` / `OutboundPolicyOptionsValidator` (per-section consistency with `ValidateOnStart` refusing startup), executed by all four hosts.
- **Outbound policy**: the three-state `Outbound` setting (`Disabled` / `PublicOnly` / `AllowList`) is decided solely by `OutboundPolicyGuard` (shared by workflow connectors, form remote data sources and AI remote file parsing); the allow-list may only be non-empty under `AllowList`, and `*.example.com` matches subdomains only while bare domains match exactly.
- **Key governance**: production values for the JWT signing key, field encryption password and API decryption private key are always injected at deployment time; the repository only keeps local development sample keys.
- **AI vector store**: `Ai:VectorStore:Provider` supports `BuiltIn` (default, zero-dependency fallback for small datasets) / `PgVector` / `Qdrant`; external connection details are injected at deployment time only.
- **Executor configuration**: JobWorker / AiWorker / Worker do not participate in installation and only read `appsettings.Install.json` under their own content root or environment variables; `Install:ConfigFile` must not point at the API directory.

---

## Documentation

| Document                                                                             | Description                                                                                                             |
| ------------------------------------------------------------------------------------ | ----------------------------------------------------------------------------------------------------------------------- |
| [AGENTS.md](AGENTS.md)                                                               | Hard constraints, commands and reading routes (read before changing code)                                               |
| [backend/AGENTS.md](backend/AGENTS.md)                                               | Backend layering, CQRS, transactions, events, module conventions                                                        |
| [backend/README.md](backend/README.md)                                               | Backend solution structure, request pipeline, deployment profiles, executor config distribution                         |
| [frontend/README.md](frontend/README.md)                                             | Three applications, twelve shared packages, environment variables, frontend gates                                       |
| [CHANGELOG_EN.md](CHANGELOG_EN.md)                                                   | Release history (Keep a Changelog)                                                                                      |
| [docs/需求说明-01-系统基础设施.md](docs/需求说明-01-系统基础设施.md)                 | Installation / configuration / transactions / events / auditing / scheduling / push / seeding / three-client foundation |
| [docs/需求说明-02-组织机构权限架构.md](docs/需求说明-02-组织机构权限架构.md)         | Organization directory, authentication sessions, functional permissions, data scope, resource grants                    |
| [docs/需求说明-03-工作流.md](docs/需求说明-03-工作流.md)                             | Process design, online forms, approval and routing, integrations                                                        |
| [docs/需求说明-04-文档管理.md](docs/需求说明-04-文档管理.md)                         | Document lifecycle, categories and tags, sharing and grants, recycle bin, statistics                                    |
| [docs/需求说明-05-AI.md](docs/需求说明-05-AI.md)                                     | Chat, agents, model configuration, tools and MCP, quotas and usage                                                      |
| [docs/需求说明-06-AI知识库.md](docs/需求说明-06-AI知识库.md)                         | Knowledge base governance, indexing and retrieval, citations, permissions, agent integration                            |
| [docs/系统部署运维手册-v1.0.md](docs/系统部署运维手册-v1.0.md)                       | Deployment topology, configuration injection, upgrades and troubleshooting                                              |
| [docs/blueprint/system-blueprint-prd.html](docs/blueprint/system-blueprint-prd.html) | System blueprint PRD                                                                                                    |
| [docs/contracts/](docs/contracts/)                                                   | Shared frontend/backend contract fixtures (unit tests load them from this path — **do not move or delete**)             |
| [frontend/admin/README.md](frontend/admin/README.md)                                 | Admin console notes and upstream credits                                                                                |

Requirements documents define _what to build and how it is accepted_ only; engineering conventions such as layering, CQRS and gates are governed by the two `AGENTS.md` files and must not be duplicated in both places.

---

## Open source acknowledgements

This repository builds on the following open source projects as behavioural references or core dependencies. Many thanks to their maintainers.

| Layer                  | Project                                                                               | Notes                                                                                              |
| ---------------------- | ------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------- |
| Backend origin         | [RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus) (6.x)                      | The Java origin of this backend; the reference for features and API compatibility                  |
| ORM engine             | [FreeSql](https://github.com/2881099/FreeSql) (3.5.312, MIT)                          | Data access and ORM kernel: entity mappings, CodeFirst schema creation, paging                     |
| CQRS mediator          | [Mediator](https://github.com/martinothamar/Mediator) (3.0.2, MIT)                    | Source-generated handlers with transaction / validation pipelines                                  |
| Scheduling             | [Quartz.NET](https://www.quartz-scheduler.net/) (4.7.3 / 4.8.1, Apache-2.0)           | AdoJobStore persistence, multiple executors, sharding                                              |
| AI agents              | [Microsoft.Agents.AI](https://github.com/microsoft/agent-framework) (1.28.0, MIT)     | Agent runtime and workflow orchestration                                                           |
| MCP                    | [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk) (2.4.0, Apache-2.0)  | MCP server and client (tool interop)                                                               |
| Cache and locks        | [StackExchange.Redis](https://github.com/seredis/StackExchange.Redis) (3.4.35, MIT)   | Sessions, cache and cross-node SSE broadcast                                                       |
| Message queue          | [RabbitMQ.Client](https://www.rabbitmq.com/dotnet.html) (7.2.2, Apache-2.0 / MPL-2.0) | Outbox / integration event delivery across processes                                               |
| Logging                | [Serilog](https://serilog.net/) (4.4.1, Apache-2.0)                                   | Structured logging with TraceId enrichment                                                         |
| Observability          | [OpenTelemetry .NET](https://opentelemetry.io/) (1.21.0, Apache-2.0)                  | Distributed tracing and runtime metrics export                                                     |
| Office documents       | [NPOI](https://github.com/nissl-lab/npoi) (2.8.1, Apache-2.0)                         | Excel / Word import and export                                                                     |
| PDF processing         | [PdfPig](https://github.com/UglyToad/PdfPig) / [PDFsharp](https://docs.pdfsharp.net)  | PDF extraction and generation (0.1.16 / 6.2.4, Apache-2.0 / MIT)                                   |
| Workflow engine        | [warm-flow](https://gitee.com/dromara/warm-flow)                                      | Semantic reference for the workflow module: approval semantics, node model, designer HTTP contract |
| Frontend origin        | [bell-plus](https://gitee.com/dapppp/bell-plus) (by [dap](https://gitee.com/dapppp))  | Direct upstream of the admin console: single-repo vben5.7 + antdv-next, MIT                        |
| Frontend root upstream | [vue-vben-admin](https://github.com/vbenjs/vue-vben-admin) (Vben 5.7)                 | Upstream of bell-plus, MIT                                                                         |
| Frontend framework     | [Vue](https://github.com/vuejs/core) (3.5.46, MIT)                                    | Shared view framework and reactivity kernel for all three clients                                  |
| Build tooling          | [Vite](https://github.com/vitejs/vite) (8.3.8, MIT)                                   | Dev server and production builds                                                                   |
| UI components          | [antdv-next](https://github.com/antdv-next/antdv-next) (1.8.2, MIT)                   | Component system for the admin console and business workbench                                      |
| Mobile UI              | [Vant](https://github.com/youzan/vant) (4.10.2, MIT)                                  | Mobile components for the app                                                                      |
| Mobile runtime         | [Capacitor](https://github.com/ionic-team/capacitor) (8.6.3, MIT)                     | Dual output: H5 and native bundles                                                                 |
| Charts                 | [ECharts](https://github.com/apache/echarts) (6.1.0, Apache-2.0)                      | Monitoring and statistics visualisation                                                            |
| Data tables            | [vxe-table](https://github.com/x-extends/vxe-table) (4.20.9, MIT)                     | Admin lists, tree tables and virtual scrolling                                                     |
| OCR                    | [PaddleOCR](https://github.com/PaddlePaddle/PaddleOCR)                                | Source of the image recognition capability used in text extraction                                 |
| OCR runtime            | [Sdcb.SimdPaddleOCR](https://www.nuget.org/packages/Sdcb.SimdPaddleOCR)               | Pure C# inference for PaddleOCR models on .NET (3.0.0, Apache-2.0)                                 |

- **Workflow**: `modules/Workflow` ports warm-flow's approval semantics and designer contract to .NET on its own
  (corresponding to upstream `ruoyi-workflow` + warm-flow 2.1.1). The runtime uses a lightweight token model and an explicit approval chain covering approve / return / reject / withdraw / take back / jump-to / delegate / terminate /
  countersign / vote-sign / assign / add or remove approvers / exclusive and parallel gateways / timeout auto-approval; the designer follows the warm-flow UI HTTP contract. See [docs/需求说明-03-工作流.md](docs/需求说明-03-工作流.md).
- `frontend/admin/` keeps the upstream `LICENSE` (MIT, `Copyright (c) 2024-present, Vben`) and `changelog.md`;
  detailed change history is in [frontend/admin/changelog.md](frontend/admin/changelog.md).
- License terms of each upstream project are governed by the `LICENSE` in its own repository; modifications made here are copyright of this project's maintainers.
- This repository itself is released under the **MIT** license (see [LICENSE](LICENSE)); upstream copyright and license notices are collected in [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES).

---

## Contributing

- **Feedback & suggestions**: issues and pull requests are welcome.
- **Release history**: see [CHANGELOG_EN.md](CHANGELOG_EN.md).
- **Product roadmap**: see [docs/产品概览.md](docs/产品概览.md).
- **Before submitting**: read the hard constraints and gates in [AGENTS.md](AGENTS.md).

---

## Conventions

- Comments, logs and user-facing error messages are written in Chinese; logging always uses `[LoggerMessage]` source generation.
- Package versions are declared only in `backend/Directory.Packages.props` (CPM) and csproj files use versionless `<PackageReference>`; the single source of truth for the version number is `<Version>` in `backend/Directory.Build.props`.
- Frontend dependencies are added or upgraded from the `frontend/` root with `pnpm add -w`, with versions written into `catalog:` in `frontend/pnpm-workspace.yaml`; the lockfile is git-ignored.
- Frontend requests are always created by `frontend/packages/core/src/runtime/http.ts` (alova + axios adapter with JWT, API decryption and 401 handling); the admin console uses `runtime.http` from `@/runtime`, and API modules live in each client's `src/api/`.
- Access tokens are isolated per client namespace by `@mud/core`'s `RuntimeSession`; the admin console and business workbench rotate tokens through `createTokenRefresher` (single-flight with Web Locks + BroadcastChannel across tabs), while the app disables runtime refresh and manages a one-shot rotation in `frontend/app/src/session/controller.ts`. SSE tokens travel in the `Authorization` header, never in the URL.
- The three clientIds are `mud-admin-2026`, `mud-biz-2026` and `mud-app-2026`; behaviour mapping for platform-level error codes is maintained only in `@mud/core`'s `createPlatformErrorHandler`.
- Business code must not use `DateTime.Now` / `DateTimeOffset.Now`; inject `TimeProvider` instead. Persistence is UTC-based, and calendar dates stay floating via `[CalendarDate]`.
- Local gates mirror CI: run `./tools/gate.ps1` for the backend before and after delivery (`-Profile Full` before release), and `lint` + `typecheck` + `test:unit` for the frontend (run `pnpm gate` when build artifacts or dependency boundaries change).
