# AGENTS.md — MudAdmin.Net 后端

本文件是 `backend/` 的代码代理入口，面向在本目录新增、修改、裁剪后端代码的代理。内容以当前真实代码、`MudAdmin.slnx`、`tests/` 与 `tools/` 脚本为准；根 `AGENTS.md` 只保留跨端路由和硬约束摘要。与 `backend/README.md` 或过程文档冲突时，以代码、项目图与自动化门禁为准。

## 1. 阅读路由

| 改动范围 | 必读 |
| --- | --- |
| 任意后端代码 | 本文件；再按能力域读 `docs/需求说明-01` ~ `06` |
| 新增/裁剪模块 | §5 模块范式 + `modules/Demo` 样板 + §4 依赖矩阵 |
| 领域 / 应用 / 持久化 | §4 分层、§6 CQRS 与事件、§7 持久化 |
| 控制器 / 鉴权 / 请求管道 | §8 组合根、§9 API 层、§10 横切能力 |
| 新增配置键 / 部署形态 | §11 配置治理 + `backend/config.manifest.json` |
| 菜单 / 字典 / 参数 / 演示数据 | §12 种子治理 + `docs/需求说明-01-系统基础设施.md` |
| 调度 / 执行端 | §8 宿主、§10.3 调度 + `docs/需求说明-01-系统基础设施.md` |
| 工作流 / 文档 / AI / 知识库 | `docs/需求说明-03-工作流.md` / `04-文档管理.md` / `05-AI.md` / `06-AI知识库.md` |
| 测试与门禁 | §13 测试与门禁；改动完成后必须跑对应门禁 |
| 表结构与字段 | `EntityMappings.*.cs` / `IEntityMappingContributor`；业务表由 CodeFirst 同步，Quartz DDL 仅在 `db/quartz/` |

## 2. 定位与项目地图

Java RuoYi-Vue-Plus 6.x 的 .NET 10/11 重写版，采用 DDD + CQRS（Mediator）+ FreeSql。后端为单解决方案 `MudAdmin.slnx`，当前共 **46 个项目**：

| 目录 | 数量 | 项目 |
| --- | --- | --- |
| `framework/` | 17 | `SharedKernel`、`Api.Contracts`、`Domain`、`Application`、`Infrastructure.Abstractions`；适配器 `Persistence.FreeSql`、`Caching.Redis`、`Documents`、`Identity`、`AI`、`Platform`、`Platform.Scheduling`、`Platform.Storage`、`Http.Outbound`；宿主共享 `Hosting`；种子 `Seeding`；安装向导 `Install` |
| `modules/` | 15（5 × 3） | `Demo`、`Workflow`、`DocumentLibrary`、`AIKnowledge`（程序集前缀 `MudAdmin.Modules.AiKnowledge`）、`AiOrchestration`（程序集前缀 `MudAdmin.Modules.AiOrchestration`）；每个模块固定 `Api` / `Core` / `Jobs` 三项目 |
| `hosts/` | 5 | Web 宿主 `MudAdmin.Api`；执行端 `MudAdmin.JobWorker`、`MudAdmin.AiWorker`（项目/程序集 `MudAdmin.AIWorker`）、合并执行端 `MudAdmin.Worker`；本地编排 `MudAdmin.AppHost` |
| `tests/` | 9 | `ArchTests`、`ContractTests`、`UnitTests`、`IntegrationTests`；模块测试 `MudAdmin.Modules.{Demo,Workflow,DocumentLibrary,AiKnowledge,AiOrchestration}.Tests` |

其他目录：

- `framework/` 下 17 个项目即框架与适配器全集，不得回退到 `backend/src/`（`DirectoryLayoutArchitectureTests`）。
- `db/quartz/` 仅存放 Quartz 多方言结构 DDL（mysql/oracle/postgres/sqlite/sqlserver），`db/` 下不得出现其他 SQL（`SeedDataArchitectureTests`）。
- `config.manifest.json` 为配置键治理清单；`appsettings.Shared.json` 为四运行宿主共享配置。
- `tools/`：`gate.ps1`、`contract-gate.ps1`、`coverage-report.ps1`、`comment-audit.ps1`、`coverage-thresholds.json`、`coverage.runsettings`，以及 `SeedDiff`、`SeedSmoke`、`GenCompileSmoke`、`AiVectorProviderSmoke`。
- `docs/contracts/*.json` 为前后端共享夹具，由测试从仓库根加载，**不得移动、改名或删除**。

## 3. 技术栈与基线

- 目标框架 `net10.0;net11.0`，`Directory.Build.props` / `Directory.Packages.props` 统包版本（CPM）；`csproj` 只写无版本 `<PackageReference>`。
- Mediator 源生成走 CQRS；FluentValidation 做用例校验；FreeSql 做 ORM 与 CodeFirst；Quartz 做调度；Redis 做缓存/分布式锁/发布订阅/限流/调度实例注册；OpenTelemetry + Serilog 做可观测性。
- 所有生产代码通过 `TimeProvider` 获取时间；统一 UTC 持久化基准。
- 代码风格：file-scoped namespace、`sealed`、Command/Query 用 `sealed record` 主构造函数；注释、日志、用户可见错误文案用中文。

## 4. 分层与依赖边界

### 4.1 分层职责

- `MudAdmin.SharedKernel`：值对象/实体基类、领域事件、`AggregateEvents`、属性（`[CalendarDate]`、`[Translation]`、`[Sensitive]`、`[SkipInbox]`、`[JobExecutor]`、`[EncryptField]`）、通用常量、异常；禁止依赖业务程序集与 Web 框架（`DependencyTests`）。
- `MudAdmin.Domain`：系统/工具/AI 领域模型与领域服务；禁止依赖基础设施、契约与技术实现库，禁止包含仓储与读模型端口（`DependencyTests`）。
- `MudAdmin.Api.Contracts`：DTO、命令/查询协议、集成事件、权限码、端口契约（含 `INonTransactionalCommand`、`ICompensatingCommand`、`IUnitOfWork`、`IPushSessionManager`、`IConnectionSwappedHandler` 等）；不得依赖基础设施（`DependencyTests`）。
- `MudAdmin.Application`：用例 Handler、验证器、领域服务编排与端口；不得出现 `IQueryHandler` / FreeSql `ISelect` 等 ORM 类型，不得包含查询处理器（`DependencyTests`）。
- `MudAdmin.Infrastructure.Abstractions`：持久化/调度/安全/文本/翻译/读模型等抽象；仅允许数据权限扩展触达 ORM（`InfrastructureBoundaryTests`）。
- 适配器项目（`Persistence.FreeSql`、`Caching.Redis`、`Documents`、`Identity`、`AI`、`Platform*`）：实现端口与横切能力；持久化适配器不得依赖其他适配器与组合根（`DependencyTests`）；基础设施层不得依赖 MVC 与宿主管道（`DependencyTests`）。
- `MudAdmin.Hosting`：宿主共享基础设施装配（`AddMudAdminWorkerInfrastructure`）、配置加载/自检、可观测性、端口兜底；**执行端不得自带端口兜底 stub**（`ExecutionEndReferenceArchitectureTests`）。
- 核心程序集（`SharedKernel` / `Domain` / `Application`）不得依赖 `modules/*`（`DependencyTests`）；模块不得依赖核心业务层、其他模块或宿主；模块间只经 Contracts 集成事件通信，禁止跨模块直写表。

### 4.2 模块依赖矩阵

- `Core` 仅可引用 `SharedKernel`、`Api.Contracts`、`Infrastructure.Abstractions`（`AIKnowledge.Core` 额外引用 `Microsoft.Extensions.Http`、`Microsoft.Extensions.Diagnostics.HealthChecks`、`Npgsql`；`Workflow.Core` 引用 `Microsoft.Extensions.Http`）。
- `Api` 仅引用同模块 `Core`，带 `Microsoft.AspNetCore.App` FrameworkReference；`Jobs` 仅引用同模块 `Core`（`AIKnowledge.Jobs` 额外引用 `Microsoft.Extensions.Hosting.Abstractions`）。
- 模块只能引用批准的程序集，引用的包必须登记；模块源码不得引用组合根命名空间（`InfrastructureBoundaryTests`）。
- 已登记的项目引用与包矩阵以 `tests/MudAdmin.ArchTests/Layering/InfrastructureBoundaryTests.cs` 为准；新增依赖先过该门禁再补文档。
- `DateTime.Now` / `DateTime.Today` / `DateTimeOffset.Now` 在生产代码禁止（`DateTimeArchitectureTests`）；`ModuleAssemblies` 或 `Api` 程序集的装配只允许宿主组合根。

## 5. 模块范式

`modules/Demo` 为新模块样板。模块固定三项目、共享 `RootNamespace = MudAdmin.Modules.{Module}`（`AIKnowledge` 为 `MudAdmin.Modules.AiKnowledge`）：

| 项目 | 职责 | 入口 |
| --- | --- | --- |
| `modules/{Module}/Core` | 按需包含 `Application/`、`Domain/`、`Dtos/`、`Events/`、`Install/`、`Persistence/`、`ReadModels/` 等目录（`Workflow` 另有 `Ai/`，`Demo` 另有 `Notifications/`） | `{Module}Module.Assembly` 与 `AddMudAdmin{Module}Module` |
| `modules/{Module}/Api` | `Controllers/` | `{Module}ApiModule.Assembly` |
| `modules/{Module}/Jobs` | `[JobExecutor]` 执行器与 Jobs 模块 | `{Module}JobsModule.Assembly` |

现有模块：
- `Demo`：模块样板。
- `Workflow`：流程定义/实例/任务、AI 编排集成、`EventTimerJob` / `RetentionCleanJob` / `TriggerJob`。
- `DocumentLibrary`：文档、分类、标签、授权、分享、回收站与清理任务。
- `AIKnowledge`：知识库（聚合实体 `AiKnowledgeBase`，表 `ai_knowledge`）、索引分发/构建、向量同步与删除。
- `AiOrchestration`：AI 声明式编排（图编译、DAG 运行、检查点、事件回放与回归评测）。

接线方式：宿主 `Program.cs` 或组合根将模块 `Core` 程序集加入 `ModuleAssemblies` 清单（实体映射、Mediator、调度、ApplicationPart 共用），再调用 `AddMudAdmin{Module}Module(configuration)` 注册模块私有服务；`Api` 程序集通过 `AddApplicationPart` 接入控制器，`Jobs` 程序集按执行端切片加入调度清单。`Jobs` 程序集不得定义消息与 Handler（`EventOwnershipArchitectureTests`）。模块必需有配套测试工程（`TestSuiteManifestArchitectureTests`）。

## 6. CQRS、事务与事件

### 6.1 请求管道

`ApplicationExtensions.AddMudAdminApplication(registerValidators = true)` 注册 Mediator 与验证器/行为：先注册 `ValidationBehavior<,>`，再注册外层 `CompensationBehavior<,>` 与内层 `TransactionPipelineBehavior<,>`（用例级顺序 Validation → Compensation → Transaction → Handler）；执行端均传 `registerValidators: false`。实际行为以 `MudAdmin.Application/Behaviors/` 为准。

- **事务命令**：所有 `ICommand` 默认由 `TransactionPipelineBehavior` 开启数据库事务，仅显式实现 `INonTransactionalCommand`（`MudAdmin.Api.Contracts.Commands`）的命令跳过（只允许纯内存或外部 I/O 用途）。行为对事务命令执行 `BeginAsync` → `next` → `CommitAsync`（均由 `IUnitOfWork` 端口执行）；异常时调用 `RollbackAsync` 回滚（回滚失败仅记录日志，不覆盖原异常，见 `TransactionPipelineBehavior.cs`）。`ICommand<>` 具体类型必须在 `tests/MudAdmin.ArchTests/CommandTransactionInventory.json` 的 `Commands` 中登记 `Category`（`Transactional`/`PureMemory`/`ExternalIo`/`PerItemTransaction`）与 `Reason`，`INonTransactionalCommand` 实现集合必须与非 `Transactional` 条目精确一致，旧 `ITransactionalCommand` 类型禁止残留（`CommandTransactionInventoryTests`）。事务作用域内禁止对同一 UoW 并发执行数据库写入（`FreeSqlUnitOfWork` 抛 `ConcurrentUowUsageException`，批量写入需串行 `await`）。
- **失败补偿**：实现 `ICompensatingCommand` 的命令在事务行为抛出异常并完成回滚后，由外层 `CompensationBehavior` 调用 `CompensateAsync(CancellationToken.None)`；补偿失败只记录日志、不替换原始异常（见 `CompensationBehavior.cs`）。补偿不是开事务的前提，纯数据库写入命令无需实现。
- **查询处理器**：只能放在 `ReadModels`（系统在 `MudAdmin.Persistence.FreeSql/ReadModels`，模块在 `{Module}/Core/ReadModels`）；`Application` 命名空间不得出现 `IQueryHandler` 与 FreeSql `ISelect` 签名（`DependencyTests`）。
- **控制器**：不得依赖 FreeSql；控制器动作必须显式返回 `R<T>`（文件下载与 SSE 豁免）并显式标注权限（`DependencyTests`、`AuthorizationArchitectureTests`）。
- **仓储**：领域层不得含仓储端口，端口定义在应用层、由基础设施实现；仓储实现不得构造注入 `IUnitOfWork`（`TransactionArchitectureTests`、`DependencyTests`）。

### 6.2 工作单元与领域事件

- `FreeSqlUnitOfWork` 基于 Scoped `UnitOfWorkManager`，支持嵌套深度计数：仅根提交真正 `Commit`，内层提交为语义空操作。
- 领域事件登记经 `AggregateEvents` 环境槽：保存后调用 `AggregateEvents.MarkSaved(entity)`；根提交前将事件写入发件箱（与业务同事务），提交后立即派发并标记；失败保留 `Pending` 由中继重试。
- 禁止用 `IAdo.Transaction(Action)` 包裹异步代码（线程本地事务在 async 续体丢失，人工检查 + 既有 `TransactionArchitectureTests`）。
- 领域事件命名以 `Event` 结尾，且每个领域事件必须有消费者（`DependencyTests`）。
- 领域事件/消息消费者必须遵循 `EventOwnershipArchitectureTests`：同一通知消费者不得在 JobWorker / AIWorker 重复注册；执行端白名单内定义的领域事件在 Api 侧必须有 Handler；`Jobs` 程序集不得定义消息与 Handler。

### 6.3 Outbox / Inbox

- `OutboxDispatcher` 负责立即派发与中继：均以 `status + next_attempt_at + locked_until` 条件 UPDATE 做行级租约抢占；**无消费者时不抢占/释放租约并保留 Pending** 留给其他实例；坏 JSON 或类型缺失直接死信；处理顺序为 `OutboxMessageContext.BeginScope(id)` → `publisher.Publish(domainEvent)` → 若实现 `IIntegrationEvent` 且注册了 `IIntegrationEventTransport` 则发送 → 仅当本进程有 `DomainEventObserved` 消费者时发观察通知 → 标记 `Published`。失败按指数退避，达到上限转 `Dead`。
- `DomainEventOutboxOptions.RelayEnabled=false` 时中继停跑，但立即派发仍工作；Api 开启中继，四执行端经 `AddMudAdminWorkerInfrastructure(..., registerOutboxRelay: false)` 关闭中继（Api 独占中继）。
- `OutboxDispatcher` / `OutboxCleaner` 为 Scoped，`DomainEventOutboxRelay` 为 HostedService；Outbox/Inbox 表由 CodeFirst 自动同步。默认立即派发超时 30 秒。
- 当前 `DomainEventObserved` 消费者：`WorkflowTriggerEventObserver`（最终由 `WorkflowTriggerDispatcher` 处理）。
- `IdempotentNotificationPublisher` 仅在顶层 Outbox 派发启用 Inbox：逐 Handler 在事务内 `IsProcessedAsync` → `TryBeginAsync` 登记 `EventInbox` → `Handle` → Commit；异常回滚并抛出由 Outbox 重试；无消息环境或消费者内部发布时退化为顺序调用。
- `[SkipInbox]` 用于纯日志/外部 I/O 消费者（直接执行但 `EnterConsumer()`，需自行保证幂等）。当前 3 处：`Platform/Notifications/OperLogNotificationHandler.cs`、`LoginInfoNotificationHandler.cs`、`SysClientPolicyChangedNotificationHandler.cs`；新增前确认确无副作用。

## 7. 持久化（FreeSql）

- 使用 FreeSql CodeFirst 同步业务表；实体映射必须显式声明：`EntityMappings.*.cs` 或模块 `IEntityMappingContributor`，声明表名、主键、列名；重复映射在装配期失败；计算属性必须显式忽略（`DependencyTests`）。
- 实体映射贡献者拆分完整、设备列长唯一（`DependencyTests`）。
- 分页排序必须经 `OrderByMapper` 白名单，禁止把前端字符串直接当列名（人工检查 + 单测覆盖）。
- Update/Delete 必须叠加 `ApplyDataPermissionAsync`，不可见行等价于不存在（防 IDOR，人工检查 + 集成测试）。
- 带 `Version` 乐观锁且用显式 `.Set` 的仓储必须覆盖映射声明全部业务字段（审计列除外）；`ImmutableFields` 豁免须与实体 XML 语义一致（`CasUpdateFieldCoverageArchitectureTests`）。
- 禁止泛型仓储 `IBaseRepository` / `BaseRepository` / `DbContext` / `DbContextScopedFreeSql` / `FreeSql.DbContext`；禁止 `IDbTransaction` 出现在持久化签名（`TransactionArchitectureTests`）；keyed 原始 `IFreeSql` 白名单当前为空。
- 禁止把外部 `ISelect<T>` 或 `Expression<Func<T,bool>>` 嵌入另一个查询的 `Any()`（FreeSql 别名绑定会静默返回空集），须在同一条 lambda 内联重建子查询（人工检查）。
- 通过默认 Scoped `IFreeSql` 参与当前事务，业务代码零 `IUnitOfWork` 构造注入；`IUnitOfWork` 仅由行为使用。
- 查询区间使用半开 `[begin, end)` 与 `QueryDateRange`；日历日期在实体与读模型 DTO 上标 `[CalendarDate]`（人工检查 + `DateTimeArchitectureTests`）。
- 超过 JS 安全整数的 `long` 对外必须是字符串，HTTP 与 SSE/Redis 旁路均需遵守；表示层统一 `LongToStringConverter`（`JsonSerializationArchitectureTests`）。

## 8. DI 与组合根

### 8.1 宿主与装配入口

| 宿主 | 角色与装配 |
| --- | --- |
| `hosts/MudAdmin.Api` | Web 宿主。`Program.cs` 加载配置 → `ConfigConsistencyValidator.ValidateOrThrow(hostRole: "api")` → `ValidateScopes=true`/`ValidateOnBuild=true` → Serilog（`logs/api-.log`、`logs/api-error-.log`）→ MVC 全局过滤器 + 5 个模块 `AddApplicationPart` → OpenAPI（全量 `v1` + 6 分组）→ `AddExceptionHandler<GlobalExceptionHandler>` → `AddMudAdminApiComposition` → Authentication/Authorization/Json/WebPipeline/SensitiveTerms/Captcha → Kestrel 上传上限 → 校验 `IdempotentNotificationPublisher` 已注册 → `ValidateDiInvariants()`。 |
| `hosts/MudAdmin.JobWorker` | 瘦执行端。直接装配 Mediator（`WorkflowModule`、`DocumentLibraryModule`，`registerValidators:false`）、单调度 runtime `("Scheduling", "SchedulingSlices:Job")`（含 `SchedulingExtensions`、`Program`、`DocumentLibraryJobs`、`WorkflowJobs`）；额外 `AddMudAdminAiKnowledgeDocumentReaders()` 只读引用适配器；`AiAssetSeedBundle.Empty`；不装配 Identity/Documents/AI/Platform/Install/Seeding；Serilog `logs/worker*.log`。 |
| `hosts/MudAdmin.AiWorker` | AI 执行端。Mediator 仅 `AiKnowledgeModule`（`registerValidators:false`）；单调度 runtime `("Scheduling", "SchedulingSlices:Ai")`（含 `AiKnowledgeJobsModule`、`AiAgentRunExecutor`）；额外装配 `AddMudAdminAiKnowledgeIndexDispatcher()`、`AddMudAdminAiEmbedding`、`AddMudAdminDocuments`、`AddMudAdminMediaRefs`、`AddMudAdminExternalDocumentParsers(...)`；Serilog `logs/aiworker*.log`。 |
| `hosts/MudAdmin.Worker` | 合并执行端。`AddMudAdminWorkerComposition(configuration, executorRuntimes)` 进程内跑两套隔离调度器：`("Scheduling", "SchedulingSlices:Job", [SchedulingExtensions, Program, DocumentLibraryJobs, WorkflowJobs])` 与 `("SchedulingAi", "SchedulingSlices:Ai", [AiKnowledgeJobsModule.Assembly, typeof(AiAgentRunExecutor).Assembly])`；装配 DocumentLibrary/Workflow/AiKnowledge Core+Jobs、IndexDispatcher、AiEmbedding、Documents、基础设施、存储、可观测性；Mediator 含三模块；`AiAssetSeedBundle.Empty`；Serilog `logs/worker-merged*.log`。 |
| `hosts/MudAdmin.AppHost` | Aspire 本地编排。`--LocalDependencies true` 仅拉起 Api（Local 环境、关闭验证码）；默认编排 MySQL 8.4 / Redis 7.4 / RabbitMQ 4.1；`WorkerTopology=merged` 启动 `MudAdmin.Worker`，否则分别启动 JobWorker 与 AIWorker。 |

四运行宿主共同点：加载 `appsettings.Shared.json` + 安装期配置；启动自检；DI 校验 `ValidateScopes=true` + `ValidateOnBuild=true`；检查 `IdempotentNotificationPublisher` 已注册；经 `AddMudAdminWorkerInfrastructure(..., registerOutboxRelay: false)` 关闭 Outbox 中继；调用 `AddMudAdminStorage`、`AddMudAdminObservability`、`AddMudAdminSchedulingMulti`（Api 为 `AddMudAdminSchedulingMirror`）。Api 使用 `AddMudAdminInfrastructure`（含 Identity、Platform 其余能力与安装种子），Documents/AI 仍显式装配。

### 8.2 组合根与 DI 硬约束

- Web 组合根固定在 `hosts/MudAdmin.Api/Composition/ApiCompositionExtensions.cs` 与 `WebInfrastructureExtensions.cs`；合并执行端固定在 `hosts/MudAdmin.Worker/Composition/WorkerCompositionExtensions.cs`；载荷装配的 `Program.cs` 也是 `EventOwnershipArchitectureTests` 解析来源。
- 真实实现覆盖 Null 兜底必须 `RemoveAll<T>() + Add...`（或确认唯一 `Replace`），禁止追加第二个同服务类型描述符并依赖注册顺序（`HostCompositionGuard` / `HostCompositionDiTests`）。
- 单例不得解析作用域服务；`INotificationPublisher` 必须 Scoped；`IConnectionSwappedHandler` 必须 Singleton（`HostCompositionGuard` / `HostCompositionDiTests`）。`SseSessionManager` 为单例并注册为 `IConnectionSwappedHandler`，同时作为 HostedService 仅在推送启用时注册。
- 宿主配置启动自检在 `ValidateOrThrow` 中完成；`ConfigConsistencyValidator.Rules` 顺序由快照测试守护，新增规则必须登记并实现 `IConfigConsistencyRule`。
- `IServiceProvider` 构造注入只允许白名单类型，且白名单不得指向已删除/改名类型（`ServiceProviderInjectionArchitectureTests`）；禁止服务定位器与运行态可变字段（`GodClassArchitectureTests`，AI 编排另有 `AiChatArchitectureTests`）。
- 新增/裁剪宿主、执行端切片或组合根时，同步更新根 `AGENTS.md` 与本文件；`ConfigConsumptionArchitectureTests` 与 `SchedulingConfigArchitectureTests` 会校验配置与切片一致性。

## 9. API 层与请求管道

### 9.1 请求管道顺序

`hosts/MudAdmin.Api/Program.cs` 中中间件顺序如下（调整前确认鉴权、CORS、限流与 SSE 的先后依赖）：

1. 配置加载与 `ConfigConsistencyValidator.ValidateOrThrow`
2. Serilog
3. `UseForwardedHeaders`（仅 `Web:KnownProxies` 非空；先清空默认网段）
4. OpenAPI / Scalar（仅 Local / Development，匿名）
5. `UseExceptionHandler`（`GlobalExceptionHandler`）
6. `AccessLogMiddleware`（访问日志完成摘要，早于下游各短路分支）
7. `UseHttpsRedirection`（`Web:HttpsRedirection` 开关）
8. `UseResponseCompression`
9. CORS（`Cors:Enabled` 开关）
10. `UseRouting`（`InstallGateMiddleware` 位于其后，见 `Program.cs`）
11. `UseApiCrypto`
12. `UseMudAdminXss`
13. `UseRequestLocalization`（`Localization:Enabled` 开关）
14. 私有文档路径 404 分支（`Oss:PublicBase + "/" + DocumentFileStore.PrivateObjectPrefix`）
15. `UseStaticFiles`（文件提供器 `Oss:RootPath`，请求路径 `Oss:PublicBase`）
16. `UseAuthentication`
17. `UseMudAdminClientIdCheck`
18. `UseAuthorization`
19. `UseMudAdminCurrentUserScope`
20. `UseMudAdminRateLimit`
21. `RepeatSubmitMiddleware`
22. `OperLogMiddleware`
23. `UseMudAdminSensitiveTerms`
24. `MapControllers`（四个模块控制器经 ApplicationPart）
25. `MapMudAdminMcp().RequireAuthorization()`
26. `/health`（匿名、不触库）+ `/health/ready`（ready tag）

访问日志统一由 `AccessLogMiddleware` 每请求输出一条 Information 完成摘要（方法、路径、HTTP 状态码、耗时、客户端 IP、用户名及 `OperLogConstants.ErrorItemKey` 业务错误标记），豁免 `/health*`、`/openapi*`、`/scalar*` 与 `Oss:PublicBase` 静态目录；TraceId 由全局 `TraceIdEnricher` 注入并经输出模板渲染（见 §10.6），Web 宿主禁止改用 `UseSerilogRequestLogging` / `EnrichDiagnosticContext`。操作审计仍由 `OperLogMiddleware` 落库，职责与访问日志分离。

Kestrel 上传上限取 `Oss.MaxFileSize`、`DocumentLibrary.MaxUploadBytes`、`Ai:Rag.MaxDocumentBytes` 较大值 + 1MB；任一 ≤ 0 即不限。

### 9.2 控制器与契约

- 控制器显式返回 `R<T>`（文件下载与 SSE 端点豁免）；授权过滤器内禁止抛异常，走 `context.Result = ObjectResult(R.Fail(...))`。全局过滤器：`GlobalExceptionFilter`、`PermissionAuthorizationFilter`、`TranslationResultFilter`。
- 新增控制器必须属于 OpenAPI 6 分组之一：`auth` / `system` / `resource` / `workflow` / `document` / `tool`（`hosts/MudAdmin.Api/OpenApi/OpenApiGroupExtensions.cs`）；`ContractTests` 校验 6 分组路径并集等于全量 `v1` 且不漏控制器。保持全量 `v1` 文档供契约基线与前端抓取。
- 动作级权限：控制器动作必须显式声明权限或落入仅登录白名单；`[AllowAnonymous]` 与权限特性不可共存（`AuthorizationArchitectureTests`、`DependencyTests`、`PermissionCatalogTests`）。
- 操作日志：所有写操作（POST/PUT/PATCH/DELETE）必须动作级 `[OperLog]` 并显式声明 `BusinessType` 与 `Action`；业务查询 GET/HEAD 也必须动作级声明（查询用 `BusinessType.Other` + 精确 `Action`）；类级标注不满足；GET 写操作按查询门禁校验。豁免白名单在 `OperLogDeclarationArchitectureTests.Exemptions`，新增豁免须同步方案文档。入口票据审计不得采集票据或令牌，设备推送令牌审计不得采集请求或响应。
- OpenAPI `ContractTests` 同时守护黄金报文（`golden-payloads.json`）、权限目录基线（`permissions.baseline.json`）、权限依赖（`permission-dependencies.json`）、种子权限覆盖与字典枚举对账、MCP 工具源、AI 运行时注册、SSE 装配与调度 AI 端点。
- 请求/响应 JSON 表示层管线由宿主 `MudAdminJsonOptions` 注入，含 `LongToStringConverter` 与字典键驼峰；详见 §14.2。

## 10. 横切能力

### 10.1 鉴权与会话

- 认证管道与 JWT 事件在 `hosts/MudAdmin.Api/Authentication/AuthenticationExtensions.cs`；登录策略实现于 `MudAdmin.Identity/Authentication`（密码、短信、邮箱、社交、小程序等），令牌签发/会话管理在 `MudAdmin.Identity`。
- 访问令牌走 `Authorization` 请求头，不走 URL；`clientid` 通过 `UseMudAdminClientIdCheck` 校验。
- 多标签会话撤销经 `UserSessionManager.RevokeByTokenAsync` 完成（撤销令牌 + 清理 refresh + 发布一次 `session-revoked` 广播）；客户端收到 `revoked` 才登出，`kicked` 仅停本页推送。
- 超管判定只允许两份声明、文档标签过滤只在可见性组合器、Token 计数只走 `TokenCounter`、AI 回复 JSON 提取只走提取器（`SingleImplementationArchitectureTests`）。

### 10.2 SSE 推送

- 配置节 `Message`（`PushOptions`）：`Enabled`（默认 true）、`HeartbeatIntervalSeconds`（60）、`MaxConnectionsPerUser`（10）、`RevalidateOnHeartbeat`（true）、`RevalidateIntervalSeconds`（300）。
- 端点 `GET /resource/message`（`SseController`，`[SseEndpoint]`、`[SkipXss]`、`[RateLimit]`、`[Authorize]`、`[ClientAccess("admin,biz","pc,app")]`）：令牌取 `Authorization` 头；`connectionId` 为 Query 标识，规整为 `[A-Za-z0-9_-]{1,64}`，缺省退化为按令牌登记；`/resource/message/close` 已下线。
- `SseSessionManager`：单例 + HostedService + `IConnectionSwappedHandler`；按 `(userId, connectionId)` 登记，同标识重连替换旧连接（旧连接收 `kicked`），不同标识并存，超上限淘汰最早连接（`too-many-connections`）；订阅 Redis 主题 `global:message`、`session-revoked`、字典变更主题（`CacheConstants.SysDictChangedTopic`）；`PeriodicTimer` 发送注释帧 `: heartbeat` 并按配置复验会话；Redis 连接热替换后经 `IConnectionSwappedHandler` 重订阅。
- 线协议：业务帧 `[id: messageId]event: message`（`data.messageId` 字符串、`timestamp` 数字）；控制帧 `event: kicked` / `event: revoked`（data `{"reason":"..."}`）；建连注释帧 `: connected`。
- `Message:Enabled=false` 时不订阅、不跑心跳、`IPushSessionManager` 保持 Null，端点抛 `ServiceException("推送功能未启用")`。主题未就绪或发布失败时降级为本节点投递并记 Warning，异常不外抛（消息已落库）。

### 10.3 调度与执行端

- 切片清单来自 `appsettings.Shared.json` 的 `SchedulingSlices:{Job|Ai}:Jobs`，必须非空且指向真实 `[JobExecutor]`、Cron 合法；Demo 执行器不得进入切片；Job/Ai 不得共享执行器（`SchedulingConfigArchitectureTests`）。
- FreeSql 与 Quartz 方言驱动统一（`MySqlConnector` / `SqliteCore`），禁用旧 `FreeSql.Provider.MySql` / `SQLite` / `System.Data.SQLite`。
- 仅清理/回收类执行器可标 `CustomSchedulable=true`（内部执行器与 Demo 不可开放）；开放自定义调度必须声明合法 `ParamsSchema`；`aiAgentRun` 自动运行触发器不得进切片清单。
- `AiAgentRunExecutor` 必须由执行端装配；Api 固定 `Scheduling:ManageOnly=true`，不启动调度触发器，经 `AddMudAdminSchedulingMirror(configuration, "mudadmin-ai", "QRTZ_AI_")` 只读镜像 AiWorker 调度器，`AggregatingJobScheduler` 跨调度器聚合与路由。`ProviderInstanceHeartbeat` 在 Redis 注册表下按切片注册，role 默认 `worker` 或配置的 `ai-worker`。
- `MudAdminJob`（`Infrastructure.Abstractions`）+ `[JobExecutor]`（Contracts）+ 语义接口；`MudAdminJob.Execute` 最终写入 `sys_job_log`，`JobAuditTriggerListener` 补 misfire 记录。
- 调度 AI 工具全部经 `AiToolDescriptors.Business` 登记、需授权、只在内部业务清单登记（不暴露 MCP），禁止 `AddScoped<AIFunction>`；授权过滤必须先于单轮工具数预算（`AiToolCatalog.FilterAsync`）。
- Quartz 存储配置只在 `Framework/MudAdmin.Platform.Scheduling/Composition/QuartzStoreConfigurator.cs`（`SingleImplementationArchitectureTests`）。

### 10.4 AI 与知识库

- AI 用例层不得把可选端口声明为可空或保留缺失分支；Null 实现就位且必须失败的场景抛业务异常（`AiAssetOptionalPortNullArchitectureTests`）。
- 编排类显式构造依赖受限（`Turns` 依赖 ≤ 11、`Chat` ≤ 4、无默认值/可空）；Chat/Tools 生产代码禁服务定位；写命令与关键调用单一实现点；MAF 类型只在执行器与工厂；旧入口类名清除；技能工具描述符显式要求授权；技能资源读取不落盘（`AiChatArchitectureTests`）。
- 旧多智能体与专家路由符号不得回流（`AiOrchestrationArchitectureTests`）。
- 知识库聚合实体为 `AiKnowledgeBase`（表名 `ai_knowledge` 不变）；索引/向量任务只在执行端（JobWorker/AiWorker/Worker）运行；Web 宿主在 `ManageOnly=false` 时才注册 IndexDispatcher，并镜像 AI 调度器。
- 文档处理与解析适配在 `MudAdmin.Documents`；JobWorker 只经 `AddMudAdminAiKnowledgeDocumentReaders()` 读取知识库文档引用，不引入完整 Documents 适配器。

### 10.5 工作流模块结构

- 工作流模块单文件 ≤ 600 行，超限白名单只减不增；`WorkflowEngine.cs` ≤ 300 行且只能做委派门面，不得含流程控制结构；表单用例不得注入 `WorkflowEngine` 具体类型；单文件 Handler 数与单方法有效行数受白名单约束（`WorkflowStructureArchitectureTests`）。
- 生产代码、前端与文件名不得残留上游自有标识（如旧流程引擎名与旧路由运行时框架值），溯源注释除外（`WorkflowNamingArchitectureTests`）。

### 10.6 可观测性

- **单一注册表**：自定义 Meter / ActivitySource 名称必须集中在 `MudAdmin.SharedKernel/Diagnostics/TelemetryNames.cs`；生产代码禁止以字面量 `new Meter("...")` / `new ActivitySource("...")` 构造，各指标类的 `MeterName` 只能引用注册表成员。新增指标先登记再埋点，否则不会被订阅（`Observability/ObservabilityArchitectureTests`）。
- **统一订阅**：`AddMudAdminObservability` 按 `TelemetryNames.Meters` / `ActivitySources` 全量 `AddMeter` / `AddSource`；未登记的仪器静默不采集。ASP.NET Core / HTTP / Runtime 内置埋点由宿主回调追加；Web 请求链路的 ASP.NET Core 源经宿主注入，不在基础设施层写死。
- **配置 fail-fast**：`ObservabilityOptions` 只在 `Enabled=true` 时要求 OTLP 端点为绝对 http/https URI，非法端点在注册期抛 `InvalidOperationException`（错误文案含配置键与环境变量键）；`ObservabilityOptionsValidator` 注册 `ValidateOnStart`，禁用时不阻断。
- **日志装配**：四宿主统一调用 `AddMudAdminSerilogLogging(filePrefix)`，内部先 `ClearProviders()` 再以 `SerilogLoggerFactory` 顶替 `ILoggerFactory`；级别经 `LoggingLevelBridge` 从 `Logging:LogLevel` 映射（默认 `Default=Information`、`Microsoft.AspNetCore=Warning`），并统一附加 `TraceIdEnricher` 与显式 `outputTemplate`（含 `{TraceId}`，默认模板不渲染自定义属性，缺省配置会导致 TraceId 只进属性不落文本）。文件 sink 按天 + 单卷 100MB 双滚动（`rollOnFileSizeLimit=true`）、`retainedFileTimeLimit=30 天`（不设 `retainedFileCountLimit`，避免同日多卷挤占配额），另设 `*-error-*.log`（Error 起）。TraceId 只由全局富化器提供，禁止引入 `UseSerilogRequestLogging` 或 `EnrichDiagnosticContext`（`Observability/ObservabilityArchitectureTests`）；访问摘要统一走 `AccessLogMiddleware`（见 §9.1）。
- **工作流失败语义**：`WorkflowTelemetry.StartActivity` 的入口必须配对异常边界 `MarkFailed`；业务异常标 `Error` 并原样抛出，用户/宿主取消（`OperationCanceledException` 且令牌已请求取消）保持 `Unset`。触发器执行另产生 `workflow.trigger.execute`，结果标签闭合为 `success` / `ignored` / `failed`。
- 时间基准沿用 `TimeProvider`（UTC），指标只记计数与耗时，不携带业务字段值与异常消息。

## 11. 配置治理

### 11.1 读取与分层

- 只允许 `Configure<T>` + `IOptions<T>`，或启动期一次性 `GetSection(...).Get<T>()`；新增配置节必须同时新增 Options 类与校验器。裸读 `configuration["Section:Key"]`、`GetValue`、`.GetSection("X")["Y"]` 只允许 4 个白名单文件：`MudAdmin.Hosting/Configuration/Consistency/ConfigCheckContext.cs`、`MudAdmin.Hosting/Configuration/ConfigFileExtensions.cs`、`MudAdmin.Install/Probing/InstallSpecNormalizer.cs`、`MudAdmin.Install/Execution/InstallConfigPublisher.cs`（`ConfigConsumptionArchitectureTests`，扫描 `framework`、`modules`、四个运行宿主，不含 AppHost）。
- 加载顺序（`ConfigFileExtensions`）：`appsettings.Shared.json` → 可选 `appsettings.Shared.{Env}.json` → 宿主 `appsettings.json` → `{Env}` → `appsettings.Install.json` → 环境变量；共享文件定位优先 `BaseDirectory` 再内容根/当前目录，最多回溯 6 层；仓库根存在 `appsettings.Shared.Development.json`。
- 跨宿主公共键只写 `backend/appsettings.Shared.json`（JSONC 注释）；宿主 `appsettings.json` 只放差异键。仅共享可声明的节：`Outbox`、`Display`、`Retention`、`Outbound`、`SchedulingSlices`、`Oss` 以及嵌套共享节 `Scheduling:Broadcast`；宿主差异键白名单：`Observability:ServiceName`、`Mqtt:ClientId|Subscriptions`、`Scheduling:InstanceId|SchedulerName|TablePrefix|ManageOnly|InstanceRole`；宿主不得声明 `Scheduling:Jobs` 或 `SchedulingAi:Jobs`；共享环境覆盖的键不得出现在宿主基线（`ConfigConsumptionArchitectureTests`）。Worker 额外声明 `SchedulingAi:UseAdoStore=true`，Api 声明 `Scheduling:ManageOnly=true`。
- 修改共享文件需同步 `config.manifest.json`（version 2）：逐文件 `path`、`role`（`shared` / `base`）、`entries`；正向覆盖每个叶子键（框架节白名单：`Logging`、`AllowedHosts`、`ConnectionStrings`、`Kestrel`、`Serilog`）；反向校验登记键真实存在（支持 `dynamic` 前缀）；`base` 文件每条须有 `consumer`；每条须 `level: decision | wiring`，`wiring` 的 `consumer` 文本必须含「禁止修改」（`ConfigManifestArchitectureTests`）。

### 11.2 启动自检与密钥

- 跨键一致性统一加在 `ConfigConsistencyValidator`（`Error` 拒绝启动 / `Warning` 打日志），单节自洽用对应 Options Validator（`SchedulingOptionsValidator`、`RetentionOptionsValidator`、`OutboundPolicyOptionsValidator`、`ObservabilityOptionsValidator` 等 `ValidateOnStart`），不要散落成各处 `LogWarning`；`Observability:Enabled=true` 时 OTLP 端点必须为绝对 http/https URI，注册期 fail-fast。
- 强配置：`Encryption:Enabled=true` 缺 Password 拒绝启动；`Sms:Enabled=true` 无可用配置拒绝启动；`Deployment:Profile` 支持 `Single`（默认）/ `ApiOnly` / `Cluster` / `Demo`，`Cluster` 必须有 AdoStore + Redis + RabbitMQ，否则拒绝启动。
- 密钥只走部署注入：`Jwt__IssuerSigningKey`（≥32 字节）、`Encryption__Password`、`ApiDecrypt__PrivateKey`；仓库内不得出现可用密钥，也不存在关闭校验的开关（后端 ArchTests 与前端 `pnpm check:secrets` 共同守护）。
- 所有出站白名单与公网校验必须经 `OutboundPolicyGuard`；白名单成员只允许出现在声明与唯一判定点，业务代码禁止自建白名单读取（`OutboundPolicyArchitectureTests`）。

## 12. 种子数据治理

- **单一来源**：菜单/字典/参数只允许以 C# 类实例声明（核心 `MudAdmin.Seeding/InstallSeedData.cs`，模块实现 `IInstallSeedContributor`）；禁止新增 `db/seeds/*.sql` 或任何可执行种子 SQL（`SeedDataArchitectureTests`）。
- **声明与落库分离**：`InstallSeedCatalog` 收集核心与已启用模块的 `SeedBundle`，由 `MudAdmin.Seeding` 统一执行落库、补缺与校验（`InstallSeedWriter` / `ModuleSeedSynchronizer` / `StartupDataSynchronizer`）；`Seeds:AutoSync`、`Seeds:DisableOrphanedMenus` 在 Api 配置中控制。
- **ID 段**（`InstallSeedIdRanges`）：新模块菜单 `>= 1761400000000020000`（`ModuleMenuStart`）、字典 `>= 1761602000000000000`（`ModuleDictStart`）、参数 `>= 1761700000000000100`（`ModuleConfigStart`）；沿用既有段的模块通过 `IInstallSeedContributor.IdRange` 自声明，未登记告警、越界由 `InstallSeedValidator` 拦截。演示数据使用专用段 `1761900000000000000` 起。
- **演示数据**：演示种子必须带 `Demo` 标记（`MenuSeed` / `DictTypeSeed` / `DictDataSeed` / `DeptSeed` / `PostSeed` 等）；落库入口只有安装向导勾选与管理端 `POST /system/module-seed/demo-data`。运行期自动补种 `ModuleSeedSyncOptions.RunDemoData` 恒为 `false`，**永不复活用户已删除的演示数据**；`DemoDataSeeder` / `DemoDataService` / `DemoSiteGuardHostedService` 协同守护。
- **菜单 i18n**：种子菜单 `I18nKey` 必须与前端 `zh-CN` / `en-US` 语言包双向一致，静态路由白名单除外（`MenuI18nSeedArchitectureTests`）。
- **边界**：`Install` 只允许 Api 与测试引用，Seeding/Install 不引 Api/Modules/MVC，Seeding 只引矩阵内程序集，禁直调 BCrypt 走 `IPasswordVerifier`，旧 `MudAdmin.Infrastructure` 不得复活，程序集名与 `RootNamespace` 一致，工具（`SeedDiff` / `SeedSmoke`）只引 Seeding + Persistence.FreeSql 且不得引 Install，Web 装配单一来源，`InternalsVisibleTo` 只允许 Install → `MudAdmin.UnitTests`，Install 不得传递引用 Identity/Platform（`InstallSeedingBoundaryTests`）。
- **对账与冒烟**：`tools/SeedDiff` 输出只读差异报告；`tools/SeedSmoke` 在一次性空库执行两遍种子同步验证幂等（需指定 provider 与连接串，不属于默认 Fast 门禁，使用 `gate.ps1 -IncludeSeedSmoke`）。

## 13. 测试体系与交付门禁

### 13.1 测试工程与分层

- `MudAdmin.ArchTests`：纯源码/反射架构门禁，不依赖数据库。
- `MudAdmin.ContractTests`：OpenAPI schema 基线、6 分组并集、黄金报文、权限目录与依赖、种子/字典对账、MCP、AI 运行时注册、SSE 装配、调度 AI 端点。
- `MudAdmin.UnitTests`：纯单元测试；`MudAdmin.IntegrationTests`：按主题分目录（`Ai`、`Api`、`Auth`、`Business`、`Dispose`、`Install`、`Messaging`、`Sensitive`、`Sse`、`Transactions`、`Translation`、`TreeImport`、`Web`、`Workers`、`Workflow`），按 xUnit Trait 分层：`Category=Component`（离线）、`Category=E2E`（Full）、`Performance`（Nightly）；外部依赖标 `Requires=Redis|MySQL|Docker|Qdrant|S3`。
- 集成测试类必须声明 `Category` 标签；缺环境必须 `Skip.If(...)` 显式跳过，**禁止 `if (!ready) return;` 冒充通过**。
- 测试工程与 `MudAdmin.slnx` 的 `tests` 节点双向一致；每个业务模块必须有配套测试工程（`TestSuiteManifestArchitectureTests`，`gate.ps1` 自动发现 `tests/**/*.csproj` 并排除 `TestKit`）。
- 执行端启动冒烟（`JobWorkerDiSmokeTests`、`AiWorkerDiSmokeTests`、`MergedWorkerDiSmokeTests`）以 `ApplicationStarted` 注册的 `StartupLog.HostStarted` 为启动完成判据。

### 13.2 命令

在 `backend/` 下执行：

```powershell
./tools/gate.ps1                                  # Fast：构建 + 全部测试 + Category=Component
./tools/gate.ps1 -Coverage                        # Fast + 覆盖率采集与阈值校验
./tools/gate.ps1 -Profile Full                    # 发布前：追加 Category=E2E + 覆盖率 + GenCompileSmoke
./tools/gate.ps1 -Profile Full -IncludeSeedSmoke  # 追加种子幂等冒烟（一次性测试库）
./tools/gate.ps1 -Profile Nightly -AllFrameworks  # 夜间：Performance + net10.0/net11.0 双 TFM
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests --filter "FullyQualifiedName~XxxTests"
./tools/contract-gate.ps1                         # ContractTests + ArchTests
./tools/contract-gate.ps1 -UpdateBaseline         # 重写契约基线，人工审查 diff 后提交
dotnet run --project hosts/MudAdmin.Api           # http://localhost:5000
dotnet run --project hosts/MudAdmin.JobWorker
dotnet run --project hosts/MudAdmin.AiWorker
dotnet run --project hosts/MudAdmin.Worker
dotnet run --project hosts/MudAdmin.AppHost
```

`gate.ps1` 参数：`-Profile Fast|Full|Nightly`、`-Framework`（默认 `net10.0`）、`-AllFrameworks`、`-Coverage` / `-NoCoverage`、`-SkipIntegration`、`-IncludeGenSmoke` / `-SkipGenSmoke`、`-IncludeSeedSmoke`。覆盖率阈值在 `tools/coverage-thresholds.json`（棘轮，只升不降），当前行覆盖率下限：`MudAdmin.Application` 58、`MudAdmin.Domain` 73、`MudAdmin.Identity` 82、`MudAdmin.Hosting` 41、`MudAdmin.Persistence.FreeSql` 44、`MudAdmin.Platform` 42、`MudAdmin.Documents` 39、`MudAdmin.Api.Contracts` 61、`MudAdmin.SharedKernel` 42、`MudAdmin.Caching.Redis` 54、`MudAdmin.Modules.DocumentLibrary` 63、`MudAdmin.Modules.AiKnowledge` 68、`MudAdmin.Modules.Demo` 24。Fast 默认关闭覆盖率采集，Full/Nightly 默认开启；`GenCompileSmoke` 在 Full/Nightly 默认执行，可用 `-SkipGenSmoke` 跳过。

### 13.3 架构门禁速查

| 门禁文件 | 主要约束 |
| --- | --- |
| `Layering/DependencyTests` | 契约/应用/领域/共享内核依赖方向；应用层禁 ORM 与查询处理器；领域事件必须有消费者；仓储端口在应用层；控制器不依赖 FreeSql、显式返回 `R<T>`、显式权限；实体映射显式完整；集成事件传输在基础设施层 |
| `Layering/InfrastructureBoundaryTests` | 模块引用矩阵与包登记；宿主不得直接使用 `IFreeSql`；核心与模块不引适配器；厂商包只在唯一宿主；模块不引组合根 |
| `Layering/ExecutionEndReferenceArchitectureTests` | 执行端引用面禁 Web/重适配器；三拆后只引 Core/Jobs 不引 `*.Api`；执行端不得自带端口兜底 stub（白名单来自宿主 `Program.cs`） |
| `Layering/DirectoryLayoutArchitectureTests` | 禁止 `backend/src`、框架目录约定、模板不生成旧 `src` 引用 |
| `Layering/LayeringTests` | 程序集分层与命名空间边界 |
| `Persistence/TransactionArchitectureTests` | 原始 keyed `IFreeSql` 白名单为空；持久化签名禁 `IDbTransaction`；禁泛型仓储/DbContext 类型；仓储不注入 `IUnitOfWork` |
| `Persistence/EventOwnershipArchitectureTests` | 通知消费者不跨执行端重复；执行端白名单领域事件 Api 侧有 Handler；`Jobs` 不定义消息与 Handler；白名单解析自宿主 `Program.cs` 的 `options.Assemblies` |
| `Mediator/MediatorAssemblyClosureArchitectureTests` | 四宿主的 `options.Assemblies` 闭包须覆盖其处理器消费的全部消息（请求/命令/查询/流式/通知）所在程序集；Api 闭包还须精确等于「含 Handler 程序集 ∪ 被消费消息程序集」并与 `MediatorAssemblyMarkers` 逐项一致（消息不入扫描集时源生成器不生成注册与发送/发布代码，跨程序集通知尤其会静默短路） |
| `Persistence/CasUpdateFieldCoverageArchitectureTests` | 乐观锁显式 `.Set` 覆盖全部业务字段；`ImmutableFields` 豁免与实体 XML 一致 |
| `Seeding/SeedDataArchitectureTests` | 无 `db/seeds`；`db/` 下只允许 `db/quartz/` 的 `.sql` |
| `Seeding/InstallSeedingBoundaryTests` | Install/Seeding/工具/测试装配边界（G1~G11） |
| `Seeding/MenuI18nSeedArchitectureTests` | 种子菜单 `I18nKey` 与前端语言包双向一致 |
| `Config/ConfigConsumptionArchitectureTests` | 裸读白名单；共享节/宿主差异键白名单；共享环境覆盖不得泄漏进宿主基线 |
| `Config/ConfigManifestArchitectureTests` | 配置清单双向覆盖、`consumer`、`level` 与 `wiring` 约束 |
| `Config/OutboundPolicyArchitectureTests` | 出站白名单只在声明与 `OutboundPolicyGuard` |
| `Config/SchedulingConfigArchitectureTests` | 切片清单、Cron、Demo 隔离、方言驱动、自定义调度 `ParamsSchema`、AI 工具权限与登记、`AiAgentRunExecutor` 装配 |
| `Observability/ObservabilityArchitectureTests` | 禁字面量构造 Meter/ActivitySource；`MeterName` 必须引用注册表；注册表取值固定；Web 宿主禁用 `UseSerilogRequestLogging`/`EnrichDiagnosticContext`（访问日志走 `AccessLogMiddleware`）；工作流 Activity 入口必须配对失败标记 |
| `Api/AuthorizationArchitectureTests` | `[AllowAnonymous]` 与权限特性不可共存 |
| `Api/OperLogDeclarationArchitectureTests` | 写操作与业务查询动作级 `[OperLog]`；豁免白名单 |
| `Conventions/DateTimeArchitectureTests` | 生产代码禁 `DateTime.Now`/`Today`/`DateTimeOffset.Now`，允许 `UtcNow`/`GetUtcNow` |
| `Conventions/JsonSerializationArchitectureTests` | 禁止直接 `new JsonSerializerOptions`；构造/序列化白名单；三档 camelCase 与 `DictionaryKeyPolicy=null`；表示层 `LongToStringConverter` |
| `Conventions/TranslationArchitectureTests` | `[Translation]` 字典标签须声明字典类型、来源/目标有效、类型键有实现并重写批量方法 |
| `Conventions/MirrorFieldConsistencyArchitectureTests` | 登记镜像对字段集合一致 |
| `SourceHygiene/SingleImplementationArchitectureTests` | Quartz 存储配置、超管判定、文档标签过滤、Token 计数、AI JSON 提取单一实现点 |
| `SourceHygiene/BrandNamingArchitectureTests` | 无旧品牌残留；工程名 MudAdmin 前缀 |
| `SourceHygiene/CommentHygieneArchitectureTests` | 注释门禁 G-1~G-5（见 §14.3） |
| `SourceHygiene/IdentifierNamingArchitectureTests` | 常量/`static readonly` 非私有字段/枚举成员 PascalCase，禁 SCREAMING_SNAKE；私有 `_camelCase` 允许 |
| `SourceHygiene/UsingAliasArchitectureTests` | 后端零 `using` / `global using` 类型别名；领域类型不得与模块命名空间段同名；扫描文件数自检 |
| `SourceHygiene/GodClassArchitectureTests` | 安装/文档/缓存/工作流/知识库/系统应用与宿主切片构造依赖预算、有效代码行预算、新增类型必须登记、禁服务定位与运行态可变字段 |
| `Workflow/WorkflowStructureArchitectureTests` | 工作流文件 ≤ 600 行白名单只减不增；`WorkflowEngine.cs` ≤ 300 行且无流程控制；表单用例不注入 `WorkflowEngine`；Handler/方法长度预算 |
| `Workflow/WorkflowNamingArchitectureTests` | 无上游自有标识残留（溯源注释除外） |
| `Ai/AiChatArchitectureTests` | 编排构造依赖预算、禁服务定位、单一实现点、MAF 类型边界、旧入口清除、技能工具授权、资源不落盘 |
| `Ai/AiOrchestrationArchitectureTests` | 旧多智能体与专家路由符号不得回流 |
| `Ai/AiAssetOptionalPortNullArchitectureTests` | 可选端口不得可空/保留缺失分支；Null 实现就位；必须失败场景抛业务异常 |
| `ServiceProviderInjectionArchitectureTests` | `IServiceProvider` 构造注入白名单且不指向已删除类型 |
| `TestSuiteManifestArchitectureTests` | 测试工程与 `slnx` 双向一致；模块配套测试；集成测试声明 `Category` |

## 14. 工程约定

### 14.1 日志

- 只用 `[LoggerMessage]` 源生成（CA1848 / LOGGEN 门禁），宿主类声明 `partial` 并内置 `private static partial class Log`；禁止直接调用 `logger.LogXxx(...)`。
- 日志级别：异常/失败路径 `Error` 或 `Warning`，正常流程需要审计的信息走 `Information`；日志中不得输出令牌、密码、密钥与敏感字段。

### 14.2 JSON

- 禁止直接 `new JsonSerializerOptions(...)`（`JsonSerializationArchitectureTests`）；构造白名单 3 个文件：`JsonDefaults.cs`、`MudAdminJsonOptions.cs`、`InstallConfigWriter.cs`。
- 统一使用 `JsonDefaults.Web` / `Storage` / `LocalFile`；表示层配置由 `MudAdminJsonOptions` 注入。三档均为 camelCase 且 `DictionaryKeyPolicy=null`；Web/Storage 忽略 null，Storage 与 Web 的差异以源码为准；LocalFile 使用缩进 + `UnsafeRelaxedJsonEscaping`。
- 序列化调用白名单 7 个文件（含 `McpEndpoint.cs`、`WorkflowJson.cs`、`AiChatController.cs`、`AiAgentController.cs` 等），新增直接调用先审视是否应走统一配置。

### 14.3 命名与注释

- 常量（`const` / `static readonly` 非私有字段）与枚举成员一律 PascalCase，禁止 Java 源端 SCREAMING_SNAKE；私有 `_camelCase` `static readonly` 允许；导入源端常量只改符号名，缓存键/状态值/字典类型等值保持原样（`CA1707` + `IdentifierNamingArchitectureTests`）。
- 禁止 `using X = Y;` 与 `global using X = Y;` 类型别名，零豁免（`UsingAliasArchitectureTests`）；第三方同名冲突用使用点全限定名，嵌套类型用 `using static` 导入；领域类型不得与所属模块命名空间段同名（如知识库聚合为 `AiKnowledgeBase`）。
- 注释门禁（`CommentHygieneArchitectureTests`，扫描 `framework` / `modules` / `hosts` / `tests` / `tools`，跳过 `bin`/`obj` 与测试自身，原始字符串 `"""` 内整行不计）：
  - G-1：禁止工单号/里程碑号/章节号（`BUG-\d+`、`PRD-\d+`、`迭代 [A-Z]`、`M\d-\d+`、`§\s*\d`）。
  - G-2：禁止装饰线（`// ——`、`// ===`、`// ***`）。
  - G-3a：连续 `//` 不超过 6 行；G-3b：连续 `///` 不超过 15 行。
  - G-4：单文件含 `docs/` 的注释不超过 2 处，且只出现在文件头或类型级 `<summary>`。
  - G-5：注释行不超过 140 字符（含缩进）。
- 注释只写「不看会写错」的非显然约束，禁止复述本文件已有规则；`docs/` 引用仅用于溯源与需求基线，不堆叠文档路径。`./tools/comment-audit.ps1` 可离线审计注释度量。

### 14.4 其他

- 不得顺手修无关 warning、无关格式或无关重构扩大 diff；修改引入的新门禁项必须归零。
- 异步方法使用 `CancellationToken` 透传；禁止同步阻塞异步（`.Result` / `.Wait()`）；后台循环与 HostedService 需可被 `IHostApplicationLifetime` 优雅停止。
- 单元测试与集成测试遵循 Arrange/Act/Assert；新增架构门禁时同步更新本文件 §13.3 与根 `AGENTS.md`（如涉及跨端约束）。
- 纯文档/需求变更不触发代码门禁时，仍应核对本文件与 `docs/需求说明-0X-*.md` 的一致性。

## 15. 文档索引与已知漂移

- 需求基线：`docs/需求说明-01-系统基础设施.md`（基础设施/配置/种子/调度/推送）、`02-组织机构权限架构.md`、`03-工作流.md`、`04-文档管理.md`、`05-AI.md`、`06-AI知识库.md`。
- 运维与治理：`docs/系统部署运维手册-v1.0.md`、`docs/字典消费方索引.md`、`docs/兼容登记.md`。
- 共享契约夹具：`docs/contracts/*.json`（不得移动/改名/删除）。
- 过程方案与审查结论已融入各需求说明主内容；`docs/blueprint/` 等蓝图与运维文档不替代需求基线。
- **已知漂移**：`backend/README.md` 仍写“27 个项目 / framework 12 / 仅 3 个宿主 / 旧适配器结构”，且缺少合并执行端 `MudAdmin.Worker`；以本文件、`MudAdmin.slnx`、`tests/` 与 `tools/` 为准。修改 README 前先确认不扩大无关 diff。
