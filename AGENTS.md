# AGENTS.md — MudAdmin.Net

源于 Java RuoYi-Vue-Plus 6.x 的 **.NET 10/11 + Vue 3** 全量重写，已演进为面向单组织私有化部署的 **AI 原生企业应用平台**（受控智能体编排 + 可溯源 RAG 知识库 + 工作流 / 文档中心与三端应用）：后端采用 DDD + CQRS（Mediator）+ FreeSql，前端是以 `frontend/` 为根的 pnpm workspace（管理端 / 业务工作台 / 移动端 + 12 个 `@mud/*` 共享包）。项目由 .NET 全量承载，不保留 Java 双栈或分流网关。

本文件是仓库根目录的协作入口，面向代码代理提供项目定位、阅读路由、仓库结构、命令门禁与跨目录硬约束。后端细节以 `backend/AGENTS.md` 为准，前端细节以 `frontend/AGENTS.md` 为代理入口、`frontend/README.md` 与各端 README 为补充，需求基线以 `docs/需求说明-01` ~ `docs/需求说明-06` 为准。子文档与代码/自动化门禁不一致时，以实际代码和门禁测试为准，并在同次改动中修正文档。

## 1. 阅读路由

| 改动范围 | 必读 |
| --- | --- |
| 后端任意代码 | `backend/AGENTS.md`（分层 / CQRS / 事务 / 事件 / 管道 / 持久化），再按能力域读对应 `docs/需求说明-0X-*.md` |
| 新增或裁剪后端扩展模块 | `backend/AGENTS.md`「扩展模块范式」+ 照抄 `backend/modules/Demo` 的 `Api` / `Core` / `Jobs` 三段结构 |
| 前端共享包 `packages/*` | `frontend/AGENTS.md` + 本文件 §5 + `frontend/README.md`「共享包」「请求、会话与权限约定」「工程门禁」 |
| 前端 `admin` / `home` / `app` | `frontend/AGENTS.md` + 本文件 §5 + 该端 `README.md` + `frontend/README.md` 的共用约定 |
| 产品定位、应用场景与功能特点综述 | `docs/产品概览.md`（综述与索引，不替代需求基线与工程约束） |
| 能力需求与验收口径 | `docs/需求说明-01-系统基础设施.md` ~ `06-AI知识库.md`（过程方案与审查要点已融入各文档主内容）；需求说明不替代代码与门禁事实 |
| 表结构与字段 | 实体映射 `EntityMappings.*.cs` / `IEntityMappingContributor`；业务表由 CodeFirst 自动同步，Quartz 表 DDL 只在 `db/quartz/` |
| 种子数据 / 配置键 | §7 + `docs/需求说明-01-系统基础设施.md` 的种子与配置治理章节 |
| 工作流 / 文档 / AI / AI 知识库 | `docs/需求说明-03-工作流.md` / `04-文档管理.md` / `05-AI.md` / `06-AI知识库.md` |
| 前后端共享夹具 | `docs/contracts/*.json` 由测试从仓库根加载，**不得移动、改名或删除** |

## 2. 仓库地图

| 路径 | 当前职责 |
| --- | --- |
| `backend/framework/` | 17 个程序集：基础/核心 `SharedKernel`、`Api.Contracts`、`Domain`、`Application`、`Infrastructure.Abstractions`；适配器 `Persistence.FreeSql`、`Caching.Redis`、`Documents`、`Identity`、`AI`、`Platform`、`Platform.Scheduling`、`Platform.Storage`、`Http.Outbound`；宿主共享内核 `Hosting`；种子引擎 `Seeding`；安装向导 `Install` |
| `backend/modules/` | 5 个纵向切片模块：`Demo`（新模块样板）、`Workflow`、`DocumentLibrary`、`AIKnowledge`（程序集命名 `MudAdmin.Modules.AiKnowledge.*`）、`AiOrchestration`；每个模块固定 `Api` / `Core` / `Jobs` 三个项目 |
| `backend/hosts/` | 5 个宿主：`MudAdmin.Api`（Web 宿主）、`MudAdmin.JobWorker`（Quartz 执行端 `mudadmin`/`QRTZ_`）、`MudAdmin.AiWorker`（AI 索引执行端 `mudadmin-ai`/`QRTZ_AI_`）、`MudAdmin.Worker`（合并执行端，进程内跑两套隔离调度器）、`MudAdmin.AppHost`（Aspire 本地编排） |
| `backend/tests/` | 9 个测试项目：`ArchTests`、`ContractTests`、`UnitTests`、`IntegrationTests`，以及 `Demo` / `Workflow` / `DocumentLibrary` / `AiKnowledge` / `AiOrchestration` 5 个模块测试工程 |
| `backend/tools/` | `gate.ps1`、`contract-gate.ps1`、`coverage-report.ps1`、`comment-audit.ps1`、`SeedDiff`、`SeedSmoke`、`GenCompileSmoke`、`AiVectorProviderSmoke` 与覆盖率阈值配置 |
| `frontend/admin/` | `@mud/admin-web` 管理端（Vue 3 + antdv-next，开发端口 5666，生产基址 `/admin/`） |
| `frontend/home/` | `@mud/biz-web` 业务工作台（Vue 3 + antdv-next，开发端口 5667，生产基址 `/biz/`） |
| `frontend/app/` | `@mud/mobile-app` 移动端（Vue 3 + Vant + Capacitor，开发端口 5668，生产基址 `/m/`） |
| `frontend/AGENTS.md` | 前端代理入口：目录地图、命令门禁、应用约定与共享包边界硬约束 |
| `frontend/packages/` | 12 个共享包：`contracts`、`core`、`foundation`、`stores`、`styles`、`ui`、`shell`、`workflow`、`ai`、`documents`、`markdown`、`selectors` |
| `frontend/internal/` | 共享工程配置：`tsconfig`、`vite-config`、`lint-configs` |
| `frontend/scripts/` | workspace 门禁脚本与基线配置：边界、重复、API 漂移、权限、密钥、i18n、组件预算、字典硬编码/登记、体积与产物检查 |
| `docs/` | 6 篇能力域需求说明（已融入过程方案与审查结论）、`docs/contracts/` 共享夹具、`docs/adr/` 决策记录、`docs/blueprint/` 蓝图及部署运维手册 |
| `db/quartz/` | 仅 Quartz 多方言结构 DDL（mysql / oracle / postgres / sqlite / sqlserver）；`db/` 下不得出现其他 SQL |
| `.github/workflows/` | `backend-gate`、`frontend-gate`、`nightly`、`docker-images` |

## 3. 常用命令与交付门禁

### 后端（cwd = `backend/`）

```powershell
./tools/gate.ps1                                  # Fast 交付门禁：构建 + tests/**/*.csproj 全部测试 + 离线集成 Category=Component
./tools/gate.ps1 -Coverage                        # Fast + 覆盖率采集与阈值校验
./tools/gate.ps1 -Profile Full                    # 发布前：Category=E2E + 覆盖率 + GenCompileSmoke
./tools/gate.ps1 -Profile Nightly -AllFrameworks  # 夜间全量：性能用例 + net10.0/net11.0 双 TFM
./tools/gate.ps1 -IncludeSeedSmoke                # 追加种子幂等冒烟（需要一次性测试库）
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests --filter "FullyQualifiedName~XxxTests"
./tools/contract-gate.ps1                         # ContractTests（OpenAPI/黄金报文/权限基线）+ ArchTests
./tools/contract-gate.ps1 -UpdateBaseline         # 重写契约基线，人工审查 diff 后再提交
dotnet run --project hosts/MudAdmin.Api           # http://localhost:5000
dotnet run --project hosts/MudAdmin.JobWorker
dotnet run --project hosts/MudAdmin.AiWorker
dotnet run --project hosts/MudAdmin.Worker
dotnet run --project hosts/MudAdmin.AppHost       # Aspire 编排 Api、执行端与依赖
```

- 测试工程由 `gate.ps1` 扫描 `tests/**/*.csproj` 自动发现（排除 `TestKit`），新增测试工程无需改脚本；`TestSuiteManifestArchitectureTests` 反向校验工程与 `MudAdmin.slnx` 一致。
- 集成测试按 xUnit Trait 分层：`Category=Component`（离线）/ `Category=E2E`（Full）/ `Performance`（Nightly）；缺环境必须用 `Skip.If(...)` 显式跳过，**禁止 `if (!ready) return;` 冒充通过**。
- `./tools/contract-gate.ps1` 校验 OpenAPI schema 只允许新增、黄金报文快照与权限目录基线；前端 `pnpm check:api-drift` 读取该基线。

### 前端（cwd = `frontend/`）

```powershell
pnpm install
pnpm dev:admin        # 5666        pnpm dev:biz  # 5667        pnpm dev:app  # 5668
pnpm lint && pnpm typecheck && pnpm test:unit   # 交付门禁
pnpm gate             # 全量：上述检查 + 三端构建 + 体积/产物检查
pnpm --dir admin test:unit src/api/__tests__/auth.test.ts
```

- `pnpm lint` 已包含 `pnpm check`（边界 / 重复 / API 漂移 / 权限 / 密钥 / i18n / i18n 命名空间 / 组件预算 / 字典硬编码 / 字典登记），`pnpm test:unit` 包含 `pnpm check` + 门禁脚本自测 + 各包单测。
- `pnpm gate` 包含 `build:app:native`，执行前必须注入完整 HTTPS 地址的 `VITE_API_BASE_URL`。
- 新增/升级依赖使用 `pnpm add -w`，版本统一写 `frontend/pnpm-workspace.yaml` 的 `catalog:`，各 `package.json` 只引用 `catalog:`。

### CI

`.github/workflows/` 与本地门禁对应：`backend-gate` 跑 Fast 门禁；`frontend-gate` 在 push/PR 跑 `lint && typecheck && test:unit`，定时/手动追加 `pnpm gate`；`nightly` 跑 `gate.ps1 -Profile Nightly -AllFrameworks` 并上传覆盖率与只读注释度量报告；`docker-images` 构建 Api / JobWorker / 前端静态站镜像。**交付前仍必须在本地跑绿**，CI 只做复核。

## 4. 后端硬约束

- **分层与模块边界**：`modules/*` 只可引用 `SharedKernel`、`Api.Contracts`、`Infrastructure.Abstractions` 与同模块 `Core`，禁止引用适配器、`Hosting` 或宿主；核心程序集禁止引用 `MudAdmin.Modules.*`。违反由 `InfrastructureBoundaryTests` / `DependencyTests` 拦截。新增扩展模块按 `modules/Demo` 的 `Api` / `Core` / `Jobs` 三段组织，模块间只经 Contracts 集成事件通信，**禁止跨模块直接引用或直写他模块表**。
- **CQRS**：`ICommand` 命令默认由 `TransactionPipelineBehavior` 开启数据库事务（`BeginAsync`→`next`→`CommitAsync`，异常回滚；无需事务的命令实现 `INonTransactionalCommand` 退出，仅允许纯内存或外部 I/O 用途）；所有 `ICommand<>` 具体类型必须在 `backend/tests/MudAdmin.ArchTests/CommandTransactionInventory.json` 的 `Commands` 中登记 `Category`（`Transactional`/`PureMemory`/`ExternalIo`/`PerItemTransaction`）与 `Reason`，`INonTransactionalCommand` 实现集合必须与非 `Transactional` 条目精确一致，且旧 `ITransactionalCommand` 类型禁止残留（`CommandTransactionInventoryTests` 守护）。事务作用域内禁止对同一 UoW 并发执行 SQL（`FreeSqlUnitOfWork` 抛 `ConcurrentUowUsageException`）；Query Handler 只能位于 `ReadModels`（系统在 `Persistence.FreeSql/ReadModels`，模块在 `Core/ReadModels`），`Application` 命名空间禁止出现 `IQueryHandler` 与 FreeSql `ISelect` 签名。
- **事务与事件**：仓储不得构造注入 `IUnitOfWork`（`TransactionArchitectureTests`），保存后调用 `AggregateEvents.MarkSaved(entity)`；禁止用 `IAdo.Transaction(Action)` 包裹异步代码（线程本地事务在 async 续体丢失）。每个领域事件必须有消费者；纯日志/外部 I/O 消费者标 `[SkipInbox]` 并自行保证幂等；事件 Outbox/Inbox 语义见 `backend/AGENTS.md`。
- **时间**：生产代码禁止 `DateTime.Now` / `DateTime.Today` / `DateTimeOffset.Now`（`DateTimeArchitectureTests` 扫描源码），统一注入 `TimeProvider`；持久化基准为 UTC；日历日期在实体和读模型 DTO 上都标 `[CalendarDate]`；查询区间用半开 `[begin, end)` 与 `QueryDateRange`。
- **JSON**：禁止直接 `new JsonSerializerOptions(...)`（`JsonSerializationArchitectureTests`），统一用 `JsonDefaults.Web` / `Storage` / `LocalFile`，表示层配置由 `MudAdminJsonOptions` 注入；超过 JS 安全整数的 `long` 对外必须是字符串，HTTP 与 SSE/Redis 旁路都要遵守。
- **日志**：只用 `[LoggerMessage]` 源生成（CA1848 / LOGGEN 门禁），宿主类声明 `partial` 并内置 `private static partial class Log`；禁止直接调用 `logger.LogXxx(...)`。格式细节见 `backend/AGENTS.md`。
- **可观测**：自定义 Meter / ActivitySource 名称必须集中在 `SharedKernel/Diagnostics/TelemetryNames.cs`，生产代码禁止字面量构造，新增指标先登记再由 `AddMudAdminObservability` 全量订阅（`Observability/ObservabilityArchitectureTests`）；`Observability:Enabled=true` 时 OTLP 端点必须为绝对 http/https URI，注册期 fail-fast（`ObservabilityOptionsValidator`）；四宿主统一走 `AddMudAdminSerilogLogging(filePrefix)`（先 `ClearProviders()` 再注入 `TraceIdEnricher`，输出模板显式带 `{TraceId}`，文件按天 + 单卷 100MB 双滚动并保留 30 天）；Web 宿主访问日志统一由 `AccessLogMiddleware` 输出，禁止改用 `UseSerilogRequestLogging`/`EnrichDiagnosticContext`（`ObservabilityArchitectureTests`）；工作流 Activity 入口必须配对 `MarkFailed`，业务异常标 `Error`、主动取消保持 `Unset`。
- **命名**：常量（`const` / `static readonly`）与枚举成员一律 PascalCase，禁止 Java 源端 SCREAMING_SNAKE（`CA1707` + `IdentifierNamingArchitectureTests`）；导入源端常量只改符号名，缓存键 / 状态值 / 字典类型等值保持原样。禁止 `using` / `global using` 类型别名，领域类型不得与所属模块命名空间段同名；第三方同名冲突用使用点限定名，嵌套类型用 `using static`（`UsingAliasArchitectureTests`）。
- **持久化**：实体映射必须显式声明（`EntityMappings.*.cs` / `IEntityMappingContributor`），漏配启动即失败；分页排序必须经 `OrderByMapper` 白名单，禁止把前端字符串直接当列名；Update/Delete 必须叠加 `ApplyDataPermissionAsync`，不可见行等价于不存在（防 IDOR）；禁止把外部 `ISelect<T>` 或 `Expression<Func<T,bool>>` 嵌入另一个查询的 `Any()`（FreeSql 别名绑定会静默返回空集），须在同一条 lambda 内联重建子查询。
- **API 与鉴权**：Controller 显式返回 `R<T>`（文件下载与 SSE 端点豁免）；授权过滤器内禁止抛异常，走 `context.Result = ObjectResult(R.Fail(...))`；新增控制器必须落入 OpenAPI 6 分组之一（`auth` / `system` / `resource` / `workflow` / `document` / `tool`，`ContractTests` 校验各分组并集等于全量 `v1`）；写操作与业务 GET 都要动作级 `[OperLog]`（豁免项必须在白名单登记，`OperLogDeclarationArchitectureTests` 与模块测试守护）；控制器动作必须显式声明权限或落入仅登录白名单（`AuthorizationArchitectureTests` + `PermissionCatalogTests`）。
- **DI 与组合根**：真实实现覆盖 Null 兜底必须 `RemoveAll<T>() + Add...`（或确认唯一的 `Replace`），禁止追加第二个同服务类型描述符并依赖注册顺序；单例不得解析作用域服务，`INotificationPublisher` 必须 Scoped、`IConnectionSwappedHandler` 必须 Singleton（`HostCompositionGuard` / `HostCompositionDiTests` 守护）；宿主装配固定在 `hosts/MudAdmin.Api/Composition/ApiCompositionExtensions.cs` 与 `hosts/MudAdmin.Worker/Composition/WorkerCompositionExtensions.cs`。
- **依赖版本**：包版本只写在 `backend/Directory.Packages.props`（CPM），csproj 使用无版本 `<PackageReference>`。

## 5. 前端硬约束

- **请求与接口**：只走 `@mud/core` 的 `runtime.http`（实现位于 `packages/core/src/runtime/http.ts`），接口模块放各端 `src/api/`，禁止 `new axios` 或另起请求实例；前端静态端点必须存在于 OpenAPI 基线（`pnpm check:api-drift`）。
- **依赖边界**（`pnpm check:boundaries`，脚本 `frontend/scripts/check-boundaries.mjs`）：共享包禁止读取 `import.meta.env`、禁止使用应用别名 `@/`、禁止跨 owner 相对引用、禁止引用任何应用；应用之间禁止互相引用；共享包导入必须走声明的 `exports` 并在 `package.json` 声明依赖。APP（`@mud/mobile-app`）额外禁止依赖 PC 包：`antdv-next`、`@antdv-next/icons`、`@antdv-next/x-markdown`、`@mud/ui`、`@mud/shell`、`@mud/ai`、`@mud/ai/views`、`@mud/workflow/views`；APP 视图禁止 Tailwind 原子类（改用语义类 + `--mud-*` token）；`@mud/workflow/src/core` 禁止依赖 Vue / Pinia / Vant / antdv-next / Capacitor 等 UI 运行时；共享包禁止硬编码角色码（`superadmin` / 角色语境下的 `admin`）、`*:*:*` 通配符与业务路由字面量，改用 `@mud/foundation` 常量或路由表。
- **会话与续期**：401 只在无 `refresh_token` 或被服务端明确拒绝时清会话，网络 / 超时 / 5xx 一律保留会话并落到 `/500` 错误页（`isSessionInvalidError` 分流），**禁止写「任何失败都清会话」**；管理端与业务端由 `createTokenRefresher` 在请求前与 SSE 重连前按剩余有效期单飞轮换（Web Locks + BroadcastChannel 跨标签同步），401 先强制续期成功后重放原请求一次；APP 关闭运行时续期（`tokenRefresh: false`），由 `app/src/session/controller.ts` 管理一次性 refresh。
- **平台错误码**：`CLIENT_DISABLED` / `SESSION_REVOKED` / `VERSION_UNSUPPORTED` / `DOMAIN_MISMATCH` / `ENTRY_FORBIDDEN` 到 `clearSession` / `forbidden` / `maintenance` / `upgrade` / `stay` 的映射只在 `@mud/core` 的 `resolvePlatformError` 与 `createPlatformErrorHandler` 维护，端侧只注入清会话 / 403 / 提示动作。
- **SSE 与推送**：访问令牌走 `Authorization` 请求头，**不进 URL**；`clientid` / `connectionId` 走 Query；`kicked` 只停本页推送，不得触发登出，只有 `revoked` 才走登出；推送状态机统一在 `@mud/core` 的 `push-sync.ts`。
- **标识与存储**：三端 clientId 固定为 `mud-admin-2026` / `mud-biz-2026` / `mud-app-2026`；令牌存储键为 `mud:${namespace}:access-token` 等，使用 `@mud/core` 的 `RuntimeSession`，不要自造键名或绕过 namespace。
- **权限码**：`packages/foundation/src/core/constants/permission-codes.ts` 与 `permission-dependencies.ts` 由 `pnpm gen:permissions` 从后端契约基线生成，禁止手改；源码引用的权限码必须存在于基线（`pnpm check:permissions`）。后端新增权限后先更新 `backend/tests/MudAdmin.ContractTests/Baselines/permissions.baseline.json`，再重新生成。
- **字典与国际化**：新增/删除后端种子字典类型必须同步 `packages/foundation/src/core/constants/dict-enum.ts` 的 `DictEnum`（纯演示类型标 `Demo: true`；`pnpm check:dict-registry` 双向校验），消费方索引见 `docs/字典消费方索引.md`；新业务枚举必须走字典渲染，禁止新增硬编码选项数组/映射，确需豁免到 `frontend/scripts/dict-hardcode-allowlist.json` 登记理由（`pnpm check:dict-hardcode`）；用户可见文案走 vue-i18n 并按命名空间归属（`pnpm check:i18n` / `check:i18n-namespaces`），种子菜单 `I18nKey` 必须与前端语言包双向一致（`MenuI18nSeedArchitectureTests`）。
- **组件结构预算**：`frontend/scripts/component-budgets.json` 的受控目录内文件必须满足预算（默认 SFC 600 行 / `<script setup>` 250 行 / 子组件 500 行 / TS 350 行，或对应条目与基线），超限需拆分或按既有流程登记，`pnpm check:component-budgets` 守护。
- **自动刷新**：实时监控类页面必须声明刷新间隔、展示最后更新时间；被 `KeepAlive` 缓存的页面经 `onActivated/onDeactivated` 启停计时器并做首挂去重，轮询失败保留快照不中断盯守（人工检查 + 页面单测守护，细则见 `frontend/AGENTS.md`「实时刷新与页面生命周期」）。
- **重复代码与产物**：跨应用重复实现应收敛到共享包（`pnpm check:dup`）；构建产物与体积由 `pnpm check:size` / `pnpm check:artifacts` 检查（随 `pnpm gate` 执行）。

## 6. 通用工程约定

- 注释、日志、用户可见错误文案使用中文；代码风格沿用 file-scoped namespace、`sealed`、Command/Query 用 `sealed record` 与主构造函数。
- **注释门禁**（后端 `CommentHygieneArchitectureTests`）：禁止工单号/里程碑号/章节号（`BUG-\d+`、`PRD-\d+`、`迭代 [A-Z]`、`M\d-\d+`、`§\s*\d`，G-1）；禁止装饰线（`// ——`、`// ===`、`// ***`，G-2）；连续 `//` 不超过 6 行、连续 `///` 不超过 15 行（G-3a/G-3b）；单文件 `docs/` 引用不超过 2 处且只出现在文件头或类型级 `<summary>`（G-4）；注释行不超过 140 字符（G-5）。注释位置预算、契约层写法与上游溯源规则见 `backend/AGENTS.md`「工程约定 · 注释」及 PR 模板（人工检查）。注释只写「不看会写错」的非显然约束，禁止复述 `AGENTS.md` 已有规则。
- **出站策略**：所有出站白名单与公网校验必须经 `OutboundPolicyGuard`，业务代码禁止自建白名单读取（`OutboundPolicyArchitectureTests`）。
- 不顺手修无关 warning、无关格式或无关重构来扩大 diff；`dotnet build` 的既有 warning 是基线（`TreatWarningsAsErrors=false`），但修改引入的新门禁项仍需归零。
- 跳过用例必须 `Skip.If(...)` 显式跳过，禁止 `if (!ready) return;` 冒充通过。
- 交付定义：后端 `./tools/gate.ps1` 全绿（发布前 `-Profile Full`）；前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿，修改构建产物或依赖边界后追加 `pnpm gate`。

## 7. 种子数据与配置

### 种子数据

- **单一来源**：菜单/字典/参数只允许以 C# 类实例声明（核心 `MudAdmin.Seeding/InstallSeedData.cs`，模块实现 `IInstallSeedContributor`），禁止新增 `db/seeds/*.sql` 或任何可执行种子 SQL（`SeedDataArchitectureTests` 拦截；`db/` 下只允许 `db/quartz/` 的 Quartz 结构 DDL）。
- **声明与落库分离**：模块只声明数据，`InstallSeedCatalog` 收集核心与已启用模块的 `SeedBundle`，由 `MudAdmin.Seeding` 统一执行落库、补缺与校验（`InstallSeedWriter` / `ModuleSeedSynchronizer` / `StartupDataSynchronizer`）。
- **ID 段**：新模块菜单 `>= 1761400000000020000`、字典 `>= 1761602000000000000`、参数 `>= 1761700000000000100`（`InstallSeedIdRanges`）；沿用既有段的模块通过 `IInstallSeedContributor.IdRange` 自声明，未登记告警、越界由 `InstallSeedValidator` 拦截。
- **演示数据**：演示种子必须带 `Demo` 标记（`MenuSeed` / `DictTypeSeed` / `DictDataSeed` / `DeptSeed` / `PostSeed` 等），落库入口只有安装向导勾选与管理端 `POST /system/module-seed/demo-data`；运行期自动补种 `ModuleSeedSyncOptions.RunDemoData` 恒为 `false`，**永不复活用户已删除的演示数据**。演示数据使用专用 ID 段（`1761900000000000000` 起）。
- **对账与冒烟**：`tools/SeedDiff` 输出只读差异报告；`tools/SeedSmoke` 在一次性空库中执行两遍种子同步验证幂等（需指定 provider 与连接串，不属于默认 Fast 门禁）。

### 配置治理

- **配置清单**：新增/删除配置键必须同步 `backend/config.manifest.json` 并写清消费方与 `level`（`decision` / `wiring`；`wiring` 写明禁止修改），`ConfigManifestArchitectureTests` 双向校验叶子键与清单。
- **读取方式**：只允许 `Configure<T>` + `IOptions<T>`，或启动期一次性 `GetSection(...).Get<T>()`；`configuration["Section:Key"]` 等裸读仅限 `ConfigConsumptionArchitectureTests.RawReadWhitelist` 登记的 4 个文件（`Hosting/Configuration/Consistency/ConfigCheckContext.cs`、`Hosting/Configuration/ConfigFileExtensions.cs`、`Install/Probing/InstallSpecNormalizer.cs`、`Install/Execution/InstallConfigPublisher.cs`）。新增配置节必须同时新增 Options 类。
- **文件分层**：跨宿主公共键只写 `backend/appsettings.Shared.json`（及其可选环境覆盖），宿主 `appsettings.json` 只放差异键；配置加载顺序、任务清单与共享覆盖规则由 `ConfigConsumptionArchitectureTests` / `SchedulingConfigArchitectureTests` 等守护。
- **自检**：跨键一致性风险加在 `ConfigConsistencyValidator`（`Error` 拒绝启动 / `Warning` 打日志），单节自洽加对应 Options Validator，不要散落成各处 `LogWarning`。
- **部署形态**：`Deployment:Profile` 支持 `Single`（默认）/ `ApiOnly` / `Cluster` / `Demo`；`Cluster` 要求调度多实例三键齐备，否则启动自检拒绝。
- **密钥**：只走部署注入：`Jwt__IssuerSigningKey`（≥32 字节）、`Encryption__Password`、`ApiDecrypt__PrivateKey`；前端生产 secure store key 同样由部署注入。仓库内不得出现可用密钥，也不存在关闭校验的开关（后端 ArchTests 与前端 `pnpm check:secrets` 共同守护）。

## 8. 本文件的维护规则

- 只维护根目录级的定位、阅读路由、仓库结构、命令与跨目录硬约束；技术栈细节、完整目录树与单项架构说明留在 `backend/AGENTS.md` / `frontend/README.md` / 对应 README，避免重复漂移。
- 每条约束必须能回答「违反后哪个门禁会红」；确实没有自动化门禁的规则标注「人工检查」。
- 增删项目、模块、宿主、门禁脚本、CI 工作流或固化命令时，同次改动同步更新本文件的仓库地图与命令章节。
