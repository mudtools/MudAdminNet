# ADR-0006：横切能力与平台适配器的归属与治理

- 状态：Accepted
- 日期：2026-12-24

## 1. L0~L3 模型与硬规则

- **L0 `BuildingBlocks`（5 个项目）**：纯端口、纯技术 DTO、纯技术 Options/常量/标记特性（接口清单见 ADR-0003 §2），零业务实体、零 FreeSql。
- **L1 `SharedInfrastructure`（14 个项目，程序集 `MudAdmin.SharedInfra.*`）**：纯技术适配器实现与共享引擎。
- **L2 `Contexts`（8 个上下文）**：业务语义、聚合、业务通知消费者、业务工具与业务 `[JobExecutor]`。L2 任何项目**只依赖 L0 端口**，绝不 `ProjectReference` L1。
- **L3 `Hosts` + 组合侧库**：`MudAdmin.Hosting`（宿主共享组合库，L3，放 `src/Hosts/Hosting/`）、`MudAdmin.Install`（安装包，L3，放 `src/Hosts/Install/`）与各宿主进程（`Api`/`JobWorker`/`AiWorker`/`Worker`/`AppHost`）。

四条铁律：
1. **L1 只依赖 L0**（+ 自身技术 NuGet），不引用任何 `Contexts.*`、`Hosts.*`，且 **14 个 L1 项目之间互不 `ProjectReference`**。两个 L1 都需要同一外部客户端（如 Redis `IConnectionMultiplexer`）时，双方 csproj 各自引用 `StackExchange.Redis` NuGet 包，由 **L3 组合根注册唯一 `IConnectionMultiplexer` Singleton** 注入两边构造函数。
2. **业务语义不在 L1**：L1 内不得出现业务聚合实体、业务通知 Handler、业务 `SysJob` 管理 CRUD、业务权限判断、业务 VO（如 `SysAiMcpServerProbeVo`）。端口签名只用原始类型或 L0 技术 DTO。
3. **跨 L1 或跨 L2/L1 实现的端口接口必须 `public`**；单实现覆盖走 `RemoveAll<T>()+Add...` 或 `Replace`，集合端口走 `TryAddEnumerable`，由 L3 显式注册 Null 兜底（不靠 `TryAdd` 顺序）。
4. **共享准入门槛**：某能力被 ≥2 个上下文或 ≥2 个宿主（含共享持久化引擎这种全宿主底座）实际使用才进 L1；若仅一个上下文使用，实现放该上下文 `Infrastructure`，通过 L0 或本上下文 `Application` 端口暴露。新增 L1 项目须在 PR 中列出"使用方清单"。

## 2. L1 十四适配器完整归属矩阵

| L1 适配器（csproj/程序集后缀 `MudAdmin.SharedInfra.{X}`） | L0 端口（`MudAdmin.Platform.Abstractions` 或 `Persistence.Abstractions` 等） | 1.0 来源（精确到目录/文件） | 装配扩展与说明 |
|---|---|---|---|
| `Persistence.FreeSql` | `IUnitOfWork`（含 `Depth`/`IsRollbackOnly`）、`ITransactionState`、`IEntityMappingContext` 实现（消费 L0 `IEntityMappingContributor` DSL）、`ISchemaProvisioner`、`ISeedDataAccess`、`IDataScopeRuleProvider` 消费（Outbox 发布端口 `IOutboxWriter` 在 `Messaging.Abstractions`） | `Persistence.FreeSql` 引擎部分（`FreeSqlConfigurator`、`FreeSqlUnitOfWork`、Scoped `IFreeSql` DispatchProxy 代理、UoW/Outbox/Inbox、`FreeSqlEntityMappingContext`、`FreeSqlTransactionState`、DataScope、`OrderByMapper`）+ `Seeding` 中 `FreeSqlSeedDataAccess`；`AggregateEventRegistry` 留在 L0 `SharedKernel` 仅消费 | `AddSharedFreeSqlPersistence()`；全局唯一根 `IFreeSql` 与 Scoped 代理；Outbox 稳定事件类型键 + Inbox `[InboxHandler]` 键 + Relay 角色配置（见 ADR-0004 §2） |
| `Caching.Redis` | `ICache`、`IAtomicScript`（Lua 原子脚本）、`IDistributedLock`、`IRateLimiter`（连接热替换实现） | `Caching.Redis` 14 文件（Pub/Sub 广播通道部分归 `Messaging`，共用 L3 注入的 `IConnectionMultiplexer`） | `AddRedisCaching()`；`IConnectionSwappedHandler` 注册 Singleton |
| `Messaging` | `IBroadcastBus`、`IIntegrationEventTransport`、`IPushSessionManager`（SSE 会话管理端口） | `Platform.Messaging`（RabbitMQ 传输）、`Platform/Messaging/NullIntegrationEventTransport.cs`、`Scheduling.Broadcast`（广播 Pub/Sub 部分）、SSE `SseSessionManager`（Redis Pub/Sub 会话广播实现） | `AddMessaging()`；MQ 未启用时 L3 显式注册 `NullIntegrationEventTransport`；`IPushSessionManager` 为 **Singleton + HostedService** 生命周期，`IConnectionSwappedHandler` 为 Singleton，由 L3 注册并通过 `HostCompositionGuard` 校验。SSE 端点 `/resource/message` 放 `Platform.Api`，只调 L0 `IPushSessionManager` |
| `Storage` | `IObjectStorage`（本地/S3 读写、预签名等纯存储操作） | `Platform.Storage` 中本地与 S3 客户端实现（9 文件中的纯存储部分） | `AddObjectStorage()`；`SysOssConfig`/`SysClientOss` 业务实体、仓储、OSS 配置管理用例归 **`Platform` 上下文**（其 `Infrastructure` 读配置后把存储参数传给 L1 工厂或经 L0 端口解析 Bucket） |
| `DocumentProcessing` | `IDocumentTextExtractor`、`IPdfGenerator`、`IPrintRenderer`、`IExcelReader`、`IExcelWriter`、`IRemoteFileParser`（不含 OCR 重型接口强制实现） | `MudAdmin.Documents` 中纯文本/PDF/Excel/打印抽取与生成部分；`SharedKernel/Excel` 实现；`MudAdmin.AI/Tools/AiRemoteFileParser.cs`；视觉解析纯 PDF 光栅化/图像技术处理 | `AddDocumentProcessing()`；**csproj 不引 `Sdcb.SimdPaddleOCR` 与 `Models.*` 包**；必须为 `IDocumentOcrEngine`/`IDocumentLayoutAnalyzer` 注册**显式 Disabled 实现**（未装配 OCR 时调用抛可读业务异常，保证轻量宿主 `ValidateOnBuild` 不失败且无静默降级）；`IRemoteFileParser` 内部出站请求必须先过 L0 `OutboundPolicyGuard`，禁止自建白名单 |
| `DocumentProcessing.Ocr` | `IDocumentOcrEngine`、`IDocumentLayoutAnalyzer`、表格/OCR 技术端口 | `MudAdmin.Documents` 中 `PaddleOcrEngine`、版面/表格模型推理代码 + csproj 的 `Sdcb.SimdPaddleOCR`、9 个 `Models.*` 包及 Skia 原生运行时 | `AddDocumentProcessingOcr()`；**独立 csproj 是硬要求**（见 §3.1）；注册时对 `IDocumentOcrEngine`/`IDocumentLayoutAnalyzer` 用 `RemoveAll<T>()+Add` 覆盖 Disabled/Null 实现，确保容器描述符唯一 |
| `Integration` | `IIoTBrokerClient`、`IIpRegionSearcher` | `Platform.Integration/Mqtt`、`Platform.Integration/IpLocation` | `AddIntegration()`；纯协议连接与地址解析，不含租户/部门业务映射 |
| `Notifications` | `ISmsSender`、`IEmailSender`、`IPushSender`（纯发送通道接口，入参为手机号/邮箱/Token/标题/正文等原始字符串或 L0 消息体 record） | `Platform.Notifications` 中 `Sms/`、`Email/`、`Push/`（APNs/FCM 客户端）目录 | `AddNotifications()`；**日志类业务通知 Handler（`OperLogNotificationHandler`、`LoginInfoNotificationHandler`，均带 `[SkipInbox]` 旁路日志语义）移出到 `Platform.Application`**；`SysClientPolicyChangedNotificationHandler` 归 **`Identity.Application`**（见 §3.3） |
| `Translation` | `ITranslationService` 的实现（`TranslationService` 调度器）；`ITranslationProvider` 接口与抽象基类放 **L0** | `Platform.Serialization.Translation` 中的 `TranslationService` 分发与缓存编排部分（**不注入 `IFreeSql`**） | `AddTranslation()` 注册 L0 `ITranslationService`；5 个业务 Provider 按 §3.4 放到各上下文 `Infrastructure` 实现 L0 `ITranslationProvider` 并由 L3 `TryAddEnumerable` 汇入 |
| `Scheduling.Quartz` | `IJobScheduler`（调度注册/暂停/触发等纯调度操作） | `Platform.Scheduling` 中 Quartz 多调度器封装、广播、心跳、清理引擎 Job、`JobAuditTriggerListener`、`QuartzSchemaInitializer` 外壳（DDL 经 L0 `ISchemaProvisioner` 委托给 L1 引擎，自身零 FreeSql）；`QuartzJobAdapter : Quartz.IJob`（唯一持有 `IJobExecutionContext`/`JobDataMap`，映射为 L0 `JobRunContext` 并驱动 L0 `MudAdminJobBase`/`IJobRetryPolicy`/`IJobLogWriter`） | `AddQuartzScheduling()`；引擎内部维护 Job（心跳/清理）用 Quartz `IJob` 实现，**不含 Mediator Handler 与业务 `[JobExecutor]` 执行体**；业务 `[JobExecutor]` 类型在 L2 各上下文 `Jobs` 只实现 L0 `Platform.Abstractions.Scheduling` 的 Quartz-free 基类/接口并由本适配器按名发现执行；`SysJob`/`SysJobLog` 业务与调度 AI 工具归 `Platform` 上下文（见 §3.2） |
| `Ai.Providers` | `IVectorStore`、`IEmbeddingProvider`、`IAiModelRegistry`（模型配置技术 DTO）、聊天/重排模型调用端口、`IMcpProbePort`（MCP 探针端口，入参为传输类型/URL/Headers/超时等原始技术参数，返回 L0 `McpProbeResult` 技术 DTO）、`IWebSearchProvider`、MCP 工具连接工厂技术端口 | `MudAdmin.AI/Models`（OpenAI Chat/Embedding/Rerank、模型注册表/探针）、`MudAdmin.AI/Information`（Web 搜索实现）、`MudAdmin.AI/McpServerProbe.cs`、MCP 协议客户端/传输连接工厂、`modules/AIKnowledge` 中 Qdrant/PgVector/BuiltIn **向量库客户端实现**（统一并入，消除两套向量栈） | `AddAiProviders()`；**不含** `DistributedEmbeddingCache`（归 `Ai.Tooling`）、**不含** `Runtime(McpDirectory)` 业务目录查询逻辑（归 AiOrchestration 读 `AiGovernance.Contracts`）；业务侧把 L0 探针 DTO 映射为 `SysAiMcpServerProbeVo` 在 `AiGovernance.Application` 完成 |
| `Ai.Tooling` | `ITokenCounter`、`IAiReplyJsonExtractor`、`ICodeSandbox`、`IGuardedAiFunctionFactory`（方法返回 `Microsoft.Extensions.AI.AIFunction`）、Embedding 缓存技术接口（或直接复用 `ICache` 组合） | `MudAdmin.AI/Usage/AiTokenCounter.cs`（仅这 1 个 Usage 文件）、`Serialization/AiJsonReplyExtractor.cs`、`Sandbox/LocalCodeExecutionSandbox.cs`、`Tools/GuardedAIFunction.cs`、`Caching/DistributedEmbeddingCache.cs` | `AddAiTooling()`；csproj 只引 `Microsoft.Extensions.AI.Abstractions` 抽象包（L2 消费 `AIFunction` 也只引该抽象包，不引 L1 项目）；`GuardedAIFunction` **只在此定义一次**，任何上下文不复制；工具 SPI 闭包 DTO 在 L0，不在本适配器 |
| `Http.Outbound` | `IOutboundHttpClient`（按 `ClientKey` 取预设策略发送）、`IOutboundHttpMessageHandlerFactory`（为 L1 内 SDK 提供统一 policy handler） | `Hosts/MudAdmin.Api` 与 L1 中零散的 `IHttpClientFactory`/resilience 配置；社交 OAuth、Workflow 连接器、Webhook、远程文件抓取、Web 搜索等出站需求统一收口 | `AddOutboundHttp()`；全解决方案唯一引用 `Microsoft.Extensions.Http`/`Microsoft.Extensions.Http.Resilience` 并创建 `HttpClient` 的位置；内置 `OutboundPolicyGuard` 校验（白名单/公网 IP/SSRF，禁私网重定向）、超时、重试/熔断、响应体上限；L2 不得 `new HttpClient`，L1 SDK 需 handler 时注入 `IOutboundHttpMessageHandlerFactory` |
| `Seeding` | `ISeedDataAccess` 消费方、`IInstallSeedContributor` 声明契约在 L0 `Persistence.Abstractions` | `Seeding` 19 文件中的纯编排/校验/幂等/演示数据控制部分：`InstallSeedCatalog`、`InstallSeedWriter`（改为只调 `ISeedDataAccess`）、`ModuleSeedSynchronizer`、`StartupDataSynchronizer`、`InstallSeedValidator`、`DemoDataSeeder` 等（**剔除 `FreeSqlSeedDataAccess`**）；`ModuleSeedService`/`DemoDataService` 接口与实现归本适配器 | `AddSeedingEngine()`；程序集零 `using FreeSql`、零 `Contexts.*` 引用；L3 收集各上下文 `Infrastructure/Seeding` 通过 DI 注册的 `IEnumerable<IInstallSeedContributor>` 传入执行；模块启用判定改为「`MudAdmin.Contexts.{Context}.*` 程序集已加载 + `Modules:{Name}:Enabled`」，不再反射 `MudAdmin.Modules.*`；保留 `InstallSeedIdRanges`、`Demo` 标记、运行期 `RunDemoData=false`、`ContextModuleMap` 模块编码不变 |

## 3. 关键边界规则

### 3.1 OCR / 原生模型必须靠 csproj 物理隔离，DI 开关不够

- .NET NuGet 的 native/model 资产（ONNX 模型、运行时 `.so`/`.dll`）会在构建/publish 时随**包引用传递链自动拷贝**到输出目录，即使 `AddDocumentProcessingOcr()` 没在 DI 里注册，只要 `MudAdmin.Api` 传递引用了含 9 个 `Models.*` 包的 csproj，发布包体积就会膨胀且可能加载失败。
- 因此拆成 `DocumentProcessing`（轻量）与 `DocumentProcessing.Ocr`（重量）两个独立 L1 项目。默认 `MudAdmin.Api`、`JobWorker`（无 OCR 任务切片时）的依赖闭包不含 `DocumentProcessing.Ocr`；`AiWorker`/`Worker` 在配置显式启用在线 OCR 切片时装配它（若 Api 开启在线预览 OCR，走远程 OCR 服务或明确审批后的例外装配）。
- **轻量宿主的 DI 闭环**：Api 虽不引 Ocr 项目，但仍会按 Mediator 程序集清单加载 `AiKnowledge`/`AiOrchestration` 等 `Application`；若其中存在构造函数直接依赖 `IDocumentOcrEngine`/`IDocumentLayoutAnalyzer` 的 Handler，`ValidateOnBuild=true` 会因缺注册直接启动失败。因此：① `AddDocumentProcessing()`（每个 Web/Worker 宿主都必需的轻量装配）必须为 `IDocumentOcrEngine`/`IDocumentLayoutAnalyzer` 注册显式 Disabled 实现（抛含"当前宿主未启用 OCR 能力，请在启用 OCR 的执行端运行"语义的业务异常，绝不静态返回空结果或 null）；② `AddDocumentProcessingOcr()` 用 `RemoveAll<T>()+Add` 覆盖为真实 `PaddleOcrEngine`/版面分析实现，保持单描述符；③ OCR 重活执行器/Job 放 Worker 侧装配切片，Api 的 Handler 构造函数不得把 OCR 端口作为可空参数或 `= null` 默认值（违反 `AiAssetOptionalPortNullArchitectureTests`）。
- 门禁（ADR-0005 §4.4）：解析 `project.assets.json` 依赖闭包 + `dotnet publish` 产物文件检查双保险 + 轻量宿主 `ValidateOnBuild` 通过且 Disabled 端口调用抛出可读异常。视觉模型转录的业务提示词与知识库规则在 `AiKnowledge`/`AiConversation`，纯 PDF 转图像与 OCR 推理调用通过 L0 端口组合。

### 3.2 调度能力四分（引擎 vs 业务 vs Jobs vs AI 工具）

1. **Quartz 引擎**（Scheduler 封装、广播、心跳、清理、触发监听、`IJobScheduler` 实现、`QuartzJobAdapter : IJob`）→ L1 `Scheduling.Quartz`。
2. **`SysJob` / `SysJobLog` 业务实体、仓储、CRUD/监控查询、调度管理 Controller、`IJobLogWriter` 实现** → **`Platform` 上下文**（Domain/Application/Infrastructure/Api），调度管理 Controller 从宿主迁入 `Platform.Api`。
3. **业务 `[JobExecutor]` 执行器** → 所属业务上下文的 `Jobs` 项目（只引用 L0 `Platform.Abstractions.Scheduling` 的 `MudAdminJobBase`/`IJobExecutor`/`[JobExecutor]`/`JobRunContext` 等 Quartz-free 任务契约与本上下文 `Application`，薄壳调用本上下文 Command，如知识库索引任务归 `AiKnowledge.Jobs`、清理业务数据 Job 归对应上下文 `Jobs`）。Quartz 无关的基类逻辑（参数读取、DAG `wfContext` 透传、重试循环、`JobRunContext` 适配）在 L0 `MudAdminJobBase`；`IJobExecutionContext`/`JobDataMap` 到 `JobRunContext` 的字段映射、Quartz 触发与取消语义只在 L1 `QuartzJobAdapter`；终态落库经 L0 `IJobLogWriter`（`Platform.Infrastructure` 实现写 `sys_job_log`）。`SchedulingConfigArchitectureTests` 断言 `Jobs` 程序集零 `Quartz` 引用且 `[JobExecutor]` 类型基类/接口在 L0。
4. **调度 AI 业务工具**（`Platform.Scheduling/Ai` 的 `SchedulingAiToolService`、`SchedulingToolSource`，以及 `Application/Ai/SchedulingToolActionExecutors.cs` 中 4 个 `Scheduling*ActionExecutor`）→ **全部归 `Platform` 上下文 `Application`**（`Features/SchedulingTools` 或 `Features/Job*` 用例目录）。工具源接口实现 `AiGovernance.Contracts` 的 `IAiToolSource`，动作执行器实现 `AiGovernance.Contracts` 的 `IAiToolActionExecutor`，通过 `TryAddEnumerable` 汇入工具集合。保留「授权过滤先于单轮工具数预算」规则；`SchedulingConfigArchitectureTests` 同步断言其命名空间/程序集归属。

### 3.3 通知业务消费者归 Platform / Identity 上下文

`OperLogNotificationHandler.cs`、`LoginInfoNotificationHandler.cs` 含系统日志业务语义，**从 L1 `Notifications` 移到 `Platform.Application`**（通知消费者目录），经平台内部日志存储端口（实现于 `Platform.Infrastructure`）与 L0 `IIpRegionSearcher` 端口落 `sys_oper_log`/`sys_login_info`，不直接依赖具体发送器实现。`SysClientPolicyChangedNotificationHandler.cs` 处理 `SysClientPolicyChangedEvent` 并调用 `IClientPolicyCacheInvalidator` 失效客户端策略缓存——`SysClient` 属 Identity、缓存属认证会话体系，且 Platform 不得反向引用 `Identity.Contracts`（DAG：`Identity.Contracts → Platform.Contracts` 单向），故该 Handler **迁入 `Identity.Application`**（`IClientPolicyCacheInvalidator` 端口在 `Identity.Application`，实现在 `Identity.Infrastructure`），并保留 `[SkipInbox]` 幂等旁路语义。需要发通知的其他上下文（如 Workflow 审批待办）通过发布到 `Platform.Contracts` 约定的集成事件由 Platform 消费者订阅发送，不允许各上下文直接拼装业务模板直写通知业务表。

### 3.4 翻译：调度器在 L1，五个数据 Provider 在上下文

- L0 `Platform.Abstractions` 定义 `ITranslationProvider`（`TypeKey` 字符串标识 + 按主键集合批量翻译方法）与抽象基类；L1 `Translation` 只实现 `TranslationService`（按 `TypeKey` 路由到对应 `ITranslationProvider`、做结果缓存编排），自身**零 FreeSql**。
- 5 个 Provider 实现统一移到各上下文 `Infrastructure`（实现 L0 `ITranslationProvider`），内部用本上下文仓储/Scoped `IFreeSql` 查询，自动加入当前 UoW：
  - `DictTranslationProvider` → `Platform.Infrastructure`
  - `OssUrlTranslationProvider` → `Platform.Infrastructure`
  - `DeptNameTranslationProvider` → `Identity.Infrastructure`
  - `NicknameTranslationProvider` → `Identity.Infrastructure`
  - `UserNameTranslationProvider` → `Identity.Infrastructure`
- 各上下文 `Infrastructure` 的 `Add{Context}Infrastructure` 中用 `TryAddEnumerable` 注册为 `ITranslationProvider`（与上下文内依赖生命周期一致用 Scoped）；需要 `[Translation]` 序列化转换器的宿主在 L3 装配序列化扩展（特性标记留 L0）。

### 3.5 种子与安装：L1 纯引擎、L3 安装包、上下文声明

- 种子声明契约（`IInstallSeedContributor`、`ModuleSeedData`、`MenuSeed`/`DictTypeSeed`/`DictDataSeed`/`ConfigSeed`/`SeedIdRange`、`SeedBundle` 等纯 record）放 L0 `Persistence.Abstractions`，**统一沿用 1.0 真实接口名与返回类型 `IInstallSeedContributor.GetSeedData() → ModuleSeedData`**（不另造第二个接口）。
- 种子声明类放各上下文 `Infrastructure/Seeding/`，声明数据（菜单/字典/参数/角色权限等纯数据），不直接执行 SQL；L1 `Seeding` 负责校验、ID 段检查、补缺与幂等写入，通过 L0 `ISeedDataAccess` 落库（由 L1 `Persistence.FreeSql` 的 `FreeSqlSeedDataAccess` 实现）。
- `MudAdmin.Install` 安装向导是 **L3 组合侧包**（放 `backend/src/Hosts/Install/`，csproj/程序集 `MudAdmin.Install`），只被 `MudAdmin.Api` 与安装测试引用，不列入 L1（满足 `InstallSeedingBoundaryTests` 与 ADR-0005 矩阵）。它引用 L0 和 L1 `Seeding`/配置探测所需技术包，上下文 `IInstallSeedContributor` 由宿主 DI 注入。`InstallSpecNormalizer.cs`/`InstallConfigPublisher.cs` 移动后同步更新 `ConfigConsumptionArchitectureTests.RawReadWhitelist` 中的相对路径（仍保持全仓仅 4 个裸读白名单文件）。

### 3.6 `MudAdmin.Hosting` 组合库与 `SharedKernel` 剩余项

- `MudAdmin.Hosting`（L3 组合库，程序集 `MudAdmin.Hosting`）：承载 `ConfigConsistencyValidator` 与跨键自检规则、`AddMudAdminObservability`（Meter/ActivitySource 全量订阅、OTLP 绝对 URI 注册期 fail-fast 校验 `ObservabilityOptionsValidator`）、`AddMudAdminSerilogLogging`（`ClearProviders` + `TraceIdEnricher` + 显式 `{TraceId}` 模板 + 按天/100MB 双滚动 30 天）、`MudAdminJsonOptions` 表示层 JSON 配置、`AccessLogMiddleware`（Web 宿主访问日志统一入口，禁用 `UseSerilogRequestLogging`）、全部宿主级中间件/Filter/OpenAPI 分组/异常映射/翻译与敏感词序列化管线（原 Api 宿主 61 文件清单见 ADR-0000 §九）、共享认证与授权 Filter 装配辅助；业务相关调用一律经 L0 端口（`IPermissionChecker`/`IClientPolicyProvider`/`ISensitiveTermFilter`/`IOperLogDispatcher`/`IInstallStateProvider` 等）。
- `TelemetryNames` 是纯名称常量，放 **L0 `MudAdmin.SharedKernel` 的 `MudAdmin.SharedKernel.Diagnostics` 命名空间**（保证 L0/L1/L2 记录指标时不引用 L3 `Hosting`），`ObservabilityArchitectureTests` 扫描所有程序集禁止字面量 `new Meter(`/`new ActivitySource(` 及字面量名称参数。
- `MudAdmin.Hosting` 引用 L0+L1（读配置自检与装配），**禁止引用任何 `Contexts.*`**；各上下文自己的配置自检规则（如上下文 Options 合法性）放各上下文 `Options` Validator 并在 `Add{Context}Application` 注册，跨键一致性风险由 `Hosting` 的 `ConfigConsistencyValidator` 统一裁决。
- `Web`/`Security` 中依赖 `HttpContext`/MVC 的过滤器、XSS/ApiCrypto/限流/RepeatSubmit 等中间件实现：需要被多宿主共享的放 `MudAdmin.Hosting`（L3，可引 ASP.NET Core 框架）或 L3 `MudAdmin.Api` 管道内（其用到的 Redis 限流/存储能力注入 L0 端口）；**特性标记本身**（如 `[Sensitive]`、`[RateLimit]` 标记类）放 L0 或对应上下文。敏感词过滤业务词库（`SensitiveTerm`）归 `Platform` 上下文，中间件经 L0/端口调用过滤服务，不把词库查询写进 L0。

## 4. 安全原语与出站策略

- `OutboundPolicyGuard`：纯出站白名单与公网 IP/SSRF 校验器，放 **L0 `MudAdmin.Platform.Abstractions`**（只含纯校验逻辑与纯技术 Options 类，不引 HTTP 客户端实现）；所有业务出站统一注入 L0 `IOutboundHttpClient`（实现于 L1 `Http.Outbound`），由适配器 pipeline 强制执行 `OutboundPolicyGuard`、超时、重试/熔断、响应体上限与禁止私网重定向；L1 内使用 SDK 自带客户端时从 `IOutboundHttpMessageHandlerFactory` 取 handler；L2 禁止 `new HttpClient`/`IHttpClientFactory`/自建白名单，`OutboundPolicyArchitectureTests` 与 `LayerPackageArchitectureTests` 共同守护。
- BCrypt、令牌散列等纯算法辅助类：仅 `Identity` 使用的放 `Identity.Infrastructure`（包白名单登记）；JWT 签名/令牌生命周期业务策略在 `Identity.Application`/`Infrastructure`；验证码绘图（`SkiaSharp`）在 `Identity.Infrastructure`，经 `Identity.Application/Ports/ICaptchaGenerator` 暴露，宿主不再持有绘图实现。
- `MudAdmin.Hosting` 的 Web 横切（原 Api 宿主 61 个非 Controller 文件，逐文件归属见 ADR-0000 §九）只经 L0 端口调用业务：`IPermissionChecker`、`IAiToolActionPermissionChecker`、`IClientPolicyProvider`、`ISensitiveTermFilter`、`IOperLogDispatcher`、`IInstallStateProvider`、`IInstallService`，实现位于 `Identity.Infrastructure`/`Platform.Infrastructure`/`AiGovernance.Infrastructure`/`MudAdmin.Install`，由宿主注册；`Hosting` 仍**禁止引用 `Contexts.*`**。

## 门禁

- `SharedInfrastructureBoundaryArchitectureTests`：L1 边界（14 适配器数量与白名单）、业务 Handler 归属与 L1 零互引。
- `PersistenceBoundaryArchitectureTests`：FreeSql 白名单。
- `LayerPackageArchitectureTests`：全项目包白名单（含仅 `Http.Outbound` 可用 HTTP 实现包、仅 `Identity.Infrastructure` 可用 BCrypt/Jwt/SkiaSharp）。
- `HostClosureArchitectureTests`：宿主引用与跨上下文调用闭包（ADR-0005 §1）。
- OCR 依赖闭包与发布产物裁剪、轻量宿主 `ValidateOnBuild` 断言（ADR-0005 §4.4）。
- `SchedulingConfigArchitectureTests`：`Jobs` 程序集零 Quartz 引用、`[JobExecutor]` 基类来自 L0、名称显式稳定且唯一、切片配置指向真实类型。
- `OutboundPolicyArchitectureTests` / `ObservabilityArchitectureTests`（含新增 Outbox/事务/OCR 指标名登记）。
- `InstallSeedingBoundaryTests`：`Install` 仅被 Api 与安装测试引用；`ModuleSeedService`/`DemoDataService` 只在 L1 `Seeding` 实现，模块启用不再反射 `Modules.*`。

## 关联

- [ADR-0001](./0001-modular-monolith-context-layering.md)、[ADR-0003](./0003-contract-ownership-and-building-blocks.md)、[ADR-0004](./0004-persistence-freesql-isolation.md)、[ADR-0005](./0005-architecture-gates-rewrite.md)、[ADR-0007](./0007-ai-subsystem-migration.md)、[phase-0-task-list](./phase-0-task-list.md)。
