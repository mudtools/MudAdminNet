# Changelog

[简体中文](CHANGELOG.md) | **English**

All notable changes to this project are documented in this file. This changelog describes functional changes for users; implementation details are governed by the actual code and architecture documentation.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the version number follows [Semantic Versioning](https://semver.org/).
The version number is authoritative in `<Version>` of `backend/Directory.Build.props` (the admin console "About" page displays it through `GET /system/about`).

## [1.0.3] - 2026-12-30

> A major capability upgrade after `1.0.2`, covering feature work from 2026-12-14 to 2026-12-29. The project is still unreleased and the entries below carry no external compatibility commitment.

### Added

**AI agent orchestration**

- Visual orchestration: build multi-agent automation on a canvas with nodes, edges, branches and subflows; floating toolbar, in-place copy/delete, undo toasts, and live highlighting of the node currently executing.
- Pause and resume: runs can suspend for human confirmation (e.g. approval-style nodes) and continue from the breakpoint; any node can be forked into a new branch for trial runs.
- Full audit trail and replay: every step of every run is recorded — browse the execution timeline, diff two runs, or replay deterministically from history for troubleshooting.
- Evaluation loop: build evaluation sets, batch-test agents with automatic scoring and reports, and see at a glance whether knowledge-base or flow adjustments actually improved answer quality.
- Runtime guardrails: automatic limits on steps, concurrency, wall clock and token spend per run, with retries, graded stopping and long-task correction.
- Four built-in orchestration templates, one click to apply as a draft.

**AI chat**

- Smarter answers: automatic multi-step retrieval with complexity-based depth budgets; complex questions are understood by intent first; answers carry sentence-level citations so claims are verifiable.
- More trustworthy answers: assertions without supporting evidence are filtered or rewritten automatically; like/dislike per message, with feedback analytics in the admin console.
- Better citations: section citations `[ID:n]`, anchors jumping straight to source text, bidirectional navigation between the citation list and body, and snippet copy from a hover card.
- Thinking visualization: Markdown and Mermaid rendering, toggleable at any time.
- Transparent usage: context consumption with a categorized detail panel, and a today's-quota label in the conversation header.
- More file types supported: PDF, email, Epub, HTML, JSONL and more; image attachments get smart cropping and visual descriptions; audio/video are politely rejected with a clear message.
- Skill system: attach skill packs to agents, with automatic diagnostics for missing tools, permissions or external services.
- Feature parity across admin console, business workbench and mobile app.

**AI knowledge base**

- More accurate knowledge: every entry requires verbatim source evidence before ingestion, with lenient / strict modes; graph merging never loses numbers, dates or units.
- Compilation governance: per-library compile switches, a compile health panel, auto-refreshing progress and drill-down into artifacts.
- OCR manual proofreading: review recognition results before publishing, with pagination, read markers, locked-block protection and smart paragraph merging.
- Chunk management: visual chunk management with deletion, detail views, overlap validation and chunking presets.
- Better retrieval: automatic synonym and simplified/traditional Chinese normalization, configurable retrieval caps, and improved keyword weighting.
- Quality regression: a new offline retrieval-evaluation script keeps the recall baseline upward-only — quality can only improve, never regress.

**Workflow**

- Easier form maintenance: a field-mapping side panel, a repair wizard for stale field references, and pre-start preview of form data.
- All three clients covered: initiate, fill and handle flows from admin console, workbench or mobile; duplicate submissions are prevented and mobile supports local drafts with legacy-draft confirmation.
- Better designer: simplified UI, streamlined condition and approval configuration, missing nodes marked directly on the canvas, and the property panel auto-opening on narrow screens.
- Admin UX fixes: rapid toggles and switching are no longer overwritten by stale data, load failures show clear errors, and the monitoring dashboard auto-refreshes every 30 seconds while pausing on hidden pages.

**Document center**

- Tree-structure bulk import across all three clients (departments, flow categories, document categories, etc.).
- More accurate PDF parsing: per-page adaptive processing, trusted-text preservation on mixed pages, automatic cross-page chapter merging; new HTML / JSONL support.
- The document preview component accepts custom raw-content readers.

**Platform capabilities**

- Unified outbound access control: workflow connectors, form remote option sources, AI remote files, external parsing and web search all go through one security policy — disabled by default, enabled explicitly.
- Easier operations: centralized log export, trace IDs and metrics on key paths, and end-to-end tracing for scheduled jobs.
- More reliable messaging: duplicate-proof notifications, reliable cross-service delivery, and transactional guarantees for business operations by default.

**UI and experience**

- Language switching on the login page; expired sessions renew automatically and replay the original request seamlessly.
- Online-user monitoring with auto-refresh, account-level force logout, and a confirmation guard before logging out this device.
- API encryption enabled by default in production for safer transport.
- New admin pages: orchestration canvas and evaluation, knowledge compile health, answer-feedback analytics, AI skill dependency diagnostics, and dictionary batch fetching.

**Quality assurance**

- Broader automated tests and architecture checks, including a new orchestration test suite and additional automated gates.
- 10 new architecture decision records so major technical choices are documented.

### Changed

- Workflow initiation is now a dedicated full-page form with a fixed bottom action bar for a more focused experience.
- The knowledge compilation format was upgraded; old artifacts are incompatible and libraries must be recompiled after upgrading.
- External parsing and web search are disabled by default; enable them in settings when needed.
- Role grants now auto-complete dependent permissions, avoiding broken features from missing grants.
- System configuration was further streamlined and consolidated, removing ineffective tuning keys.

### Removed

- Tokens are no longer accepted via URL query parameters (security).
- The right-side drawer workflow initiation mode (unified into the full-page form).
- The usage-help button and dialog on the code-generation page.

### Security

- Tokens no longer travel in URLs; API encryption is on by default and the decryption private key stays server-side only.
- Department self-authorization hardened; the installation wizard is available only in development, and business requests are blocked until installation completes.
- External parsing and web search are disabled by default and protected with outbound address validation against internal-network probing.
- Mobile session idle timeout tightened; authentication handles client disconnects correctly.

### Fixed

- Operation-log capture and failure determination are more accurate, with hardened async persistence and masking; login-log usernames and account unlock fixed.
- Tasks are no longer lost during graceful shutdown; scheduling logs are traceable.
- Grids fall back to the previous page after deleting the last row of the last page; scheduled-job table prefixes and SQLite full-text search fixed.
- Agent template saving and preview-dialog scrolling issues; dictionary fetch dead states and cache cleanup; hardcoded mobile copy moved to translations.

### Documentation

- `docs/adr/` gains 10 architecture decision records (system overview / modular monolith layering / CQRS and transactions / contract ownership / persistence isolation / gate rewrite / platform adapters / AI subsystem migration / pilot validation and follow-up plan).
- `docs/需求说明-01~06` synchronized with review conclusions, acceptance criteria and errata, with process proposals and code-review findings integrated into the main body of each document; README capability tables restructured with a new third-party notices file.

## [1.0.2] - 2026-12-13

First formal release: a full rewrite of [RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus) 6.x with an all-new backend and a three-client frontend.

> This file is written for the first time; changes across `1.0.0` ~ `1.0.2` are consolidated into this section. The "Changed" and "Removed" entries describe internal consolidation completed before release and do not imply any external compatibility commitment.

### Added

**Platform fundamentals**

- A complete system-management foundation: organizations, users, roles, menus, posts, dictionaries, parameters, announcements, operation and login logs, and more.
- Fine-grained permissions: functional permissions + data scopes (own department, department and below, etc.) + row-level resource grants (documents, workflow initiation scope and knowledge bases can all be granted per user).
- Multi-database support: MySQL / PostgreSQL / SQL Server / Oracle / SQLite, with schemas created and upgraded automatically.
- Installation wizard: step through database, cache and vector-store detection and initialization in the browser — no manual SQL required.
- Scheduled job management: visual job scheduling with multi-instance deployment and sharded execution.
- Real-time push: in-app messages arrive instantly, with multi-tab coexistence and secure session management.
- Supporting capabilities: API and field encryption, captchas, SMS, email, IP geolocation, MQTT integration and more.

**Business features**

- Workflow: a visual process designer, form design, approval handling, CC, triggers, webhooks and print templates — a complete flow capability set.
- Document center: upload and online preview (Office, PDF), categories and tags, recycle bin, sharing and public access, access statistics, and per-document grants.
- AI chat: connect multiple LLM providers, configure agents, prompts, tools and skill packs, session history, multimodal attachments, usage quotas and external tool protocols.
- AI knowledge base: the full pipeline from document import (including image OCR) → smart chunking → hybrid vector and keyword retrieval → answers citing source text; multiple vector storage options.
- Bill numbering rules and database-to-code generation.

**Multi-client products**

- Admin console: system management, organization and permissions, governance for every business module, monitoring and code generation.
- Business workbench: home, AI chat and knowledge consumption, documents, flow initiation and to-dos, messages and profile.
- Mobile app: dual H5 and native builds, complementing the PC clients.

**Deployment and security**

- Three deployment profiles: single machine / API-only / cluster.
- All secrets are injected at deployment time; the repository contains no usable secrets.
- Outbound request protection, data-permission enforcement, and safe transport of oversized identifiers.
- Dangerous configurations are rejected at startup with clear messages.

### Changed

- System configuration was significantly streamlined and consolidated (220 keys reduced to 152), removing tuning keys identical to defaults.
- Data retention is now uniformly expressed as "keep N days" with a global off switch, eliminating per-module inconsistencies.
- Captchas default to math-based types, and weak captcha settings refuse startup in production.
- Multiple development environment files were merged into one to lower maintenance cost.

### Removed

- Dead configuration keys removed (a never-effective font setting, address settings superseded by the deployment method, etc.).
- Separate local environment files removed; local development now uses the unified development configuration.

### Security

- Secrets are injected at deployment only; sample development keys never ship in release artifacts.
- Outbound requests are HTTPS-only with redirects, cookies and proxies disabled and target addresses validated, preventing server-side request forgery.
- Data modifications and deletions always enforce data permissions — invisible data is treated as non-existent.
- Identifiers beyond the frontend safe integer range are transported as strings to prevent precision loss.
- Dangerous defaults (internal message-queue addresses, outbound access without an allow-list, etc.) are rejected at startup.

### Documentation

- Requirement specs split into six capability documents; configuration governance conclusions are recorded in the infrastructure appendix.
- `AGENTS.md` / `backend/AGENTS.md` / `frontend/README.md` provide development constraints and reading routes.

[1.0.3]: https://gitee.com/mudtools/MudAdminNet/compare/v1.0.2...HEAD
[1.0.2]: https://gitee.com/mudtools/MudAdminNet/releases/tag/v1.0.2
