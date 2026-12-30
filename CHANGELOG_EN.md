# Changelog

[简体中文](CHANGELOG.md) | **English**

All notable changes to this project are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the version number follows [Semantic Versioning](https://semver.org/).
The version number is authoritative in `<Version>` of `backend/Directory.Build.props` (the admin console "About" page displays it through `GET /system/about`).

## [Unreleased]

> A major capability upgrade after `1.0.2`, covering commits from 2026-12-14 to 2026-12-29. The project is still unreleased and the entries below carry no external compatibility commitment; implementation details are governed by the actual code and gates.

### Added

**AI agent orchestration (new AiOrchestration module)**

- Declarative DAG orchestration: a lightweight graph executor with nodes, edges, branch gates, subgraph macros and join barriers; single-agent `config` and graph `graph` modes are decided by the published snapshot's `OrchestrationMode`, where config is the degenerate special case of graph.
- Visual orchestration canvas: topological layout, floating toolbar, in-place copy/delete for nodes and edges, delete undo toast, and streaming phase frames carrying `nodeId` to highlight the active node.
- Step-level checkpoints and interruption recovery: suspended to-dos with a resume channel, HITL proposal confirmation, fork from any non-suspended checkpoint, and run-state snapshot reads with controlled overwrite.
- Event sourcing and replay: append-only execution event log supporting replay timeline/diff and deterministic `recorded` replay (model/tool ports are replayable).
- Regression evaluation loop: evaluation sets, batch strategies (including citation focus), LLM-as-judge scoring, reports and a graph-benefit gate (multi-hop ratio / answer-quality lift / citation accuracy thresholds); evaluation endpoints and contract baselines added to the gates.
- Node components and parameters: basic / gate / human node families, grouped dynamic parameter forms with dedicated controls, parameter metadata contracts, and pre-publish checks over tool / model / knowledge assets.
- Runtime guardrails: node retries, per-run limits on node count / concurrency / loop iterations / wall clock / tokens, single-flight leases with timeout release, and long-task correction with graded stopping.
- Composable middlewares with ordered configuration; four built-in orchestration templates declared as seeds and applicable as drafts.

**AI chat and agents**

- Agentic multi-step retrieval: retrieval ledger, tiered depth budgets, forced first retrieval, intent judge (head exemption, per-call `intent`, model/tenant-isolated circuit breaking), evidence dedup, sentence-level citation attribution and Claim Filter (filtering/rewriting unsupported assertions).
- Model runtime: transient-error classification and retry, hard model-step cap, final-answer synthesis fallback, structured-output and reasoning-capability contract extensions, OpenAI official presets and protocol-dialect guardrails (multi-protocol adaptation is now data-driven).
- Answer feedback: backend contract / storage / query APIs, PC message action bar and feedback popover, mobile persistent action area, and admin feedback analysis tab.
- Context usage: model context-window token configuration, categorized usage persistence with a detail panel, and a today's-quota label in the conversation header.
- Citation experience: section citations `[ID:n]`, anchor jumps to source text, bidirectional navigation between the citation list and body, hover-card snippet copy; thinking rendered as Markdown (Mermaid toggleable).
- Parsing and multimodality: PDF extraction core module (garbled-text detection, layout analysis), email / Epub / HTML / JSONL parsing, decoupled multimodal crop images and visual descriptions, audio/video rejection messages; historical sessions can replay persisted thinking content.
- Skill system: two-layer skill/version model, metadata / resource tools / assembly budgets / dependency diagnostics (missing tools, permissions, MCP services); read-only and proposal tools for scheduling.
- Agent assets: knowledge, MCP, memory and run-record storage, asset read models, validation and version lifecycle commands; AI chat feature parity across the three clients.

**AI knowledge base**

- Claim compilation with verbatim evidence gates: atomic claim rows, `soft` / `strict` EvidenceGate, compile cache; graph semantic merge (similarity candidates + LLM batch adjudication + alias write-back, preserving numbers / dates / units).
- Compilation governance: per-library master switch (off by default) layered with global defaults and per-library overrides, compile health panel, aggregated read-only artifact endpoint with drill-down, and auto-refresh while compiling; settings support clearing per-library overrides and returning global defaults.
- OCR manual proofreading: draft publish flow, pagination / read markers / locked-block protection, smart paragraph merging.
- Chunking pipeline: deletion and detail drawer, overlap-length validation, unified effective source with placeholder-block guardrails, chunking presets; QA preset gated into blocks by content shape.
- Retrieval algorithms: IDF weighting in the lexical channel, traditional/simplified Chinese synonym normalization at query time, configurable retrieval caps with observable LIKE-fallback timeouts; built-in vector store scale threshold; three index-degradation metrics wired into ops diagnostics.
- Recall quality gate: `backend/tools/recall-eval.ps1` for offline evaluation with a ratcheting baseline (upward-only) and P95 scan noise tolerance; graph-benefit evaluation entry added to the knowledge workbench.

**Workflow**

- Field-mapping side panel and stale-field reference repair wizard; business-descriptor / shared-catalog reconciliation gate; pre-start preview query API.
- Three-client initiation and form filling: idempotency key and start receipt, expected handling version passthrough, hidden-field stripping on submit, mobile local drafts with legacy-draft pick-one confirmation; initiation unified into a full-page form with a fixed bottom action bar.
- Designer usability: simplified header/canvas, converged node palette, streamlined condition and approval configuration, missing-branch-node hints with canvas-visible errors, auto-opening the property panel on narrow screens, and runtime forms inheriting the host theme.
- Admin workflow UX fixes: request-sequence guards for modal and list loading so rapid open/switch actions are not overwritten by stale responses; inline errors when a modal fails to open and no false submit-failed toast on form validation failure; correct switch rollback when activating or suspending a definition fails; workflow monitoring dashboard with 30-second auto-refresh, pause on hidden page and snapshot retention after failures; fixed loss of selected copy recipients.

**Document center**

- Tree-structured bulk import across all three clients (departments / flow categories / document categories, etc.).
- Per-page adaptive PDF dispatch, trusted-text preservation on mixed pages, layout analysis and cross-page chapter merging; new HTML / JSONL extraction.
- Document preview component accepts injected custom raw-content readers; decoupled multimodal crop images and visual descriptions.

**Platform and infrastructure**

- `MudAdmin.Http.Outbound`: unified outbound port and single adapter shared by workflow connectors, form remote option sources, AI remote files, external parsers and web search under one policy.
- Observability: Serilog logs exported via OTLP, access-log middleware, improved file rolling; consolidated telemetry registry; scheduling trace propagation; indexing / vector-sync, first-token and memory-recall metrics.
- Messaging and transaction substrate: Inbox dedup key switched to stable handler keys plus startup self-checks and a one-shot migration tool; Outbox stable logical keys with tri-state relay roles; transactions now on by default with explicit opt-out via `INonTransactionalCommand` and a separate `ICompensatingCommand` behavior plus a full command-inventory gate; UoW rollback-only state machine and same-scope concurrency guard; explicit Mediator registration closure; entity-mapping registry moved to instance level and aggregated via DI.
- Engineering foundation: regexes use `GeneratedRegex` source generation; zero type-alias gate; PowerShell deployment scripts (`run.workers` / `publish` / three-client packaging); added `THIRD-PARTY-NOTICES`.

**Frontend and experience**

- Login page language switching and locale-pack linking; automatic request replay after a successful 401 refresh with framework error text hidden; production builds enable API encryption with an injected RSA public key; user selector disables inactive users and clears cache on logout.
- Online-user monitoring with auto-refresh, account-level force logout, current-session identification and local force-logout preemption.
- Admin console adds the orchestration canvas and evaluation pages, knowledge compile/health panels, answer-feedback analysis tab, AI skill dependency diagnostics, dictionary batch fetching and change broadcasting.

**Engineering and quality gates**

- Test projects 8 → 9 (new AiOrchestration module tests).
- Extended architecture gates: god-class and method-level budgets, complexity/line red lines, Turns dependencies, zero type aliases, full transaction-command inventory (`CommandTransactionInventory.json`), AI slices included.
- New ADR records in `docs/adr/` (0000–0009); new recall-evaluation regression gate script.

### Changed

- Transaction model inverted: the `ITransactionalCommand` marker was replaced by transaction-on-by-default plus explicit opt-out via `INonTransactionalCommand`, and compensation was extracted from the pipeline into a separate `CompensationBehavior`; opt-out commands are classified (pure memory / external I/O / per-item transaction) with an exact-set gate.
- The `Outbox:RelayEnabled` key was removed; relay roles became tri-state configuration with a new cross-host override gate.
- Observability adds `LogsToOtlp` / `LogsMinimumLevel`; the OTLP endpoint is still injected only via `OTEL_EXPORTER_OTLP_ENDPOINT`.
- Outbound policy allow-lists extended to external parsers (`AiParser`) and web search (`AiWebSearch`), both `Disabled` by default and ANDed with existing capability switches.
- AI domain entities moved to `MudAdmin.Domain.AI`; the `Ai` namespace segment normalized to `AI`; AIKnowledge / AiOrchestration split into function-oriented sub-namespaces.
- Session validation moved down to `IRequestUserResolver`; authorization composition split; login pipeline reworked (client-disconnect cancellation, Query token removal).
- Workflow initiation converged to a full-page form (a brief drawer experiment was reverted).
- Knowledge compilation digests bumped several times; old artifacts are incompatible and require full recompilation.
- Permission system review: role-menu grant dependency auto-completion; configuration-consistency startup validator.
- Frontend gate baselines (dependency boundaries, component budgets, dictionary governance, bundle size and artifacts) refreshed alongside the implementation.

### Removed

- `ITransactionalCommand` marker interface (superseded by transaction-by-default + `INonTransactionalCommand`).
- `Outbox:RelayEnabled` configuration key (relay roles are tri-state).
- Tokens passed via URL query strings and legacy password query parameters.
- Workflow draft invalidation field; right-side drawer initiation mode; debug login-user extension; code-generation usage button and dialog.
- Repository-wide file-scoped `using` type aliases.

### Security

- Authentication no longer accepts query-string tokens; the request-decryption private key stays server-side and production builds enable API encryption with an injected RSA public key.
- Department self-authorization hardening and selectable-scope corrections; install gating exempted only in `Development`, and business requests are short-circuited when not installed.
- Outbound SSRF protection extended to external parsers and web search, both `Disabled` by default and ANDed with capability switches.
- Mobile app session idle timeout tightened with fallback expiry checks; authentication handles client disconnects via cancellation.

### Fixed

- Operation-log capture surface and failure-determination criteria, async persistence and masking/truncation hardening; login-log usernames and account unlock; online users aggregated by account and device instance.
- Graceful shutdown no longer releases the connection pool before the Outbox relay polling stops; scheduling background logs carry TraceId.
- Grid last-page deletion now falls back to a re-query on empty pages; Quartz table-prefix case rewriting; SQLite full-text search table aliases.
- Agent template prefill no longer triggers autosave; preview dialog scrolling layout; frontend packaging entry resolution and icon validation.
- Dictionary dead-state fetching and registered-key protection, APP-side dictionary read allowance, cache cleanup after reseeding; hardcoded mobile copy moved to i18n keys.

### Documentation

- `docs/adr/` gains 10 architecture decision records (system overview / modular monolith layering / CQRS and transactions / contract ownership / persistence isolation / gate rewrite / platform adapters / AI subsystem migration / pilot validation and follow-up plan).
- `docs/需求说明-01~06` synchronized with review conclusions, acceptance criteria and errata, with process proposals and code-review findings integrated into the main body of each document; README capability tables restructured with a new third-party notices file.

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
