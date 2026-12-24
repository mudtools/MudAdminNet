# ADR-0006：横切能力与平台适配器的归属与治理

- 状态：Accepted（评审修订版）
- 日期：2026-12-24
- 修订：2026-12-24（按架构评审结论统一修订：13 个 L1 适配器 + L3 Hosting/Install、OCR csproj 物理隔离、业务通知与调度业务剥离）

## 背景

ADR-0001~0005 讲清了「业务上下文四层 + Contracts + CQRS + 持久化 + 门禁」，但对**横切/平台能力**（缓存、文档处理、OCR、存储、调度、推送、短信/邮件、翻译、MQTT、种子、安装、可观测性等）的精确落点若不锁死，极易出现两种失控：

- 把 OCR/短信/调度业务硬塞进某个业务上下文（跨上下文耦合）；
- 或者新建一个"L1 共享大杂烩"，把业务通知 Handler、`SysJob` CRUD、用户翻译 SQL 又混进基础设施层，重演 1.0 `Api.Contracts` 的悲剧。

1.0 现状散落问题：

| 现状位置 | 承载能力 | 问题 |
|---|---|---|
| `framework/MudAdmin.Documents`（约 95 文件，csproj 含 9 个 `Models.*` 包、`Sdcb.SimdPaddleOCR`、Skia 原生依赖） | 文本抽取、OCR、版面、表格、PDF、Excel、打印 | 技术能力与文档业务名字混淆；OCR 模型包靠 NuGet 内容资产自动拷贝到引用方发布目录，仅靠 DI 配置开关**挡不住发布产物膨胀** |
| `framework/MudAdmin.Caching.Redis`（14） | 缓存、Lua 原子脚本、分布式锁、Pub/Sub、限流、连接热替换 | 接口混在实现项目里，`IAtomicScript` 被配额预扣直接依赖却无处安放 |
| `framework/MudAdmin.Platform`（32） | MQTT、IP、短信/邮件/推送、翻译，以及 `OperLogNotificationHandler` 等业务通知消费者 | 技术适配器里混入业务通知逻辑；翻译 Provider 直查各业务表 |
| `framework/MudAdmin.Platform.Scheduling`（57）+ `Ai/`（3） | Quartz 引擎 + `SysJob`/`SysJobLog` 业务管理 + 调度 AI 工具 | 引擎、业务 CRUD、AI 工具三层混在一起 |
| `framework/MudAdmin.Platform.Storage`（9） | OSS 客户端 + `SysOssConfig`/`SysClientOss` 业务记录 | 存储 SDK 适配与 OSS 业务元数据管理未分离 |
| `framework/MudAdmin.Seeding`（19）/ `Install`（47） | 种子执行（含 `FreeSqlSeedDataAccess`）、安装向导（引用几乎全部框架程序集） | 种子引擎直接用 FreeSql；Install 是超级组装者，被误列为 L1 共享适配器 |

## 决策

### 1. L0~L3 模型与硬规则

- **L0 `BuildingBlocks`（5 个项目）**：纯端口、纯技术 DTO、纯技术 Options/常量/标记特性（接口清单见 ADR-0003 §2），零业务实体、零 FreeSql。
- **L1 `SharedInfrastructure`（13 个项目，程序集 `MudAdmin.SharedInfra.*`）**：纯技术适配器实现与共享引擎。
- **L2 `Contexts`（8 个上下文）**：业务语义、聚合、业务通知消费者、业务工具与业务 `[JobExecutor]`。L2 任何项目**只依赖 L0 端口**，绝不 `ProjectReference` L1。
- **L3 `Hosts` + 组合侧库**：`MudAdmin.Hosting`（宿主共享组合库，L3，放 `src/Hosts/Hosting/`）、`MudAdmin.Install`（安装包，L3，放 `src/Hosts/Install/`）与各宿主进程（`Api`/`JobWorker`/`AiWorker`/`Worker`/`AppHost`）。

四条铁律：
1. **L1 只依赖 L0**（+ 自身技术 NuGet），不引用任何 `Contexts.*`、`Hosts.*`，且 **13 个 L1 项目之间互不 `ProjectReference`**。两个 L1 都需要同一外部客户端（如 Redis `IConnectionMultiplexer`）时，双方 csproj 各自引用 `StackExchange.Redis` NuGet 包，由 **L3 组合根注册唯一 `IConnectionMultiplexer` Singleton** 注入两边构造函数。
2. **业务语义不在 L1**：L1 内不得出现业务聚合实体、业务通知 Handler、业务 `SysJob` 管理 CRUD、业务权限判断、业务 VO（如 `SysAiMcpServerProbeVo`）。端口签名只用原始类型或 L0 技术 DTO。
3. **跨 L1 或跨 L2/L1 实现的端口接口必须 `public`**；单实现覆盖走 `RemoveAll<T>()+Add...` 或 `Replace`，集合端口走 `TryAddEnumerable`，由 L3 显式注册 Null 兜底（不靠 `TryAdd` 顺序）。
4. **共享准入门槛**：某能力被 ≥2 个上下文或 ≥2 个宿主（含共享持久化引擎这种全宿主底座）实际使用才进 L1；若仅一个上下文使用，实现放该上下文 `Infrastructure`，通过 L0 或本上下文 `Application` 端口暴露。新增 L1 项目须在 PR 中列出"使用方清单"。

### 2. L1 十三适配器完整归属矩阵

| L1 适配器（csproj/程序集后缀 `MudAdmin.SharedInfra.{X}`） | L0 端口（`MudAdmin.Platform.Abstractions` 或 `Persistence.Abstractions` 等） | 1.0 来源（精确到目录/文件） | 装配扩展与说明 |
|---|---|---|---|
| `Persistence.FreeSql` | `IUnitOfWork`、`ISchemaProvisioner`、`ISeedDataAccess`（Outbox 发布端口接口放 `Messaging.Abstractions`） | `Persistence.FreeSql` 引擎部分（`FreeSqlConfigurator`、`FreeSqlUnitOfWork`、UoW/Outbox/Inbox、DataScope、`OrderByMapper`）+ `Seeding` 中 `FreeSqlSeedDataAccess` | `AddSharedFreeSqlPersistence()`；全局唯一根 `IFreeSql` 与 Scoped 代理；实现细节见 ADR-0004 §3 |
| `Caching.Redis` | `ICache`、`IAtomicScript`（Lua 原子脚本）、`IDistributedLock`、`IRateLimiter`（连接热替换实现） | `Caching.Redis` 14 文件（Pub/Sub 广播通道部分归 `Messaging`，共用 L3 注入的 `IConnectionMultiplexer`） | `AddRedisCaching()`；`IConnectionSwappedHandler` 注册 Singleton |
| `Messaging` | `IBroadcastBus`、`IIntegrationEventTransport`、`IPushSessionManager`（SSE 会话管理端口） | `Platform.Messaging`（RabbitMQ 传输）、`Platform/Messaging/NullIntegrationEventTransport.cs`、`Scheduling.Broadcast`（广播 Pub/Sub 部分）、SSE `SseSessionManager`（Redis Pub/Sub 会话广播实现） | `AddMessaging()`；MQ 未启用时 L3 显式注册 `NullIntegrationEventTransport`；`IPushSessionManager` 为 **Singleton + HostedService** 生命周期，`IConnectionSwappedHandler` 为 Singleton，由 L3 注册并通过 `HostCompositionGuard` 校验。SSE 端点 `/resource/message` 放 `Platform.Api`，只调 L0 `IPushSessionManager` |
| `Storage` | `IObjectStorage`（本地/S3 读写、预签名等纯存储操作） | `Platform.Storage` 中本地与 S3 客户端实现（9 文件中的纯存储部分） | `AddObjectStorage()`；`SysOssConfig`/`SysClientOss` 业务实体、仓储、OSS 配置管理用例归 **`Platform` 上下文**（其 `Infrastructure` 读配置后把存储参数传给 L1 工厂或经 L0 端口解析 Bucket） |
| `DocumentProcessing` | `IDocumentTextExtractor`、`IPdfGenerator`、`IPrintRenderer`、`IExcelReader`、`IExcelWriter`、`IRemoteFileParser`（不含 OCR 重型接口强制实现） | `MudAdmin.Documents` 中纯文本/PDF/Excel/打印抽取与生成部分；`SharedKernel/Excel` 实现；`MudAdmin.AI/Tools/AiRemoteFileParser.cs`（纯远程抓取+解析适配）；视觉解析纯 PDF 光栅化/图像技术处理 | `AddDocumentProcessing()`；**csproj 不引 `Sdcb.SimdPaddleOCR` 与 `Models.*` 包**；`IRemoteFileParser` 内部出站请求必须先过 L0 `OutboundPolicyGuard`，禁止自建白名单 |
| `DocumentProcessing.Ocr` | `IDocumentOcrEngine`、`IDocumentLayoutAnalyzer`、表格/OCR 技术端口 | `MudAdmin.Documents` 中 `PaddleOcrEngine`、版面/表格模型推理代码 + csproj 的 `Sdcb.SimdPaddleOCR`、9 个 `Models.*` 包及 Skia 原生运行时 | `AddDocumentProcessingOcr()`；**独立 csproj 是硬要求**（见 §3.1 原因） |
| `Integration` | `IIoTBrokerClient`、`IIpRegionSearcher` | `Platform.Integration/Mqtt`、`Platform.Integration/IpLocation` | `AddIntegration()`；纯协议连接与地址解析，不含租户/部门业务映射 |
| `Notifications` | `ISmsSender`、`IEmailSender`、`IPushSender`（纯发送通道接口，入参为手机号/邮箱/Token/标题/正文等原始字符串或 L0 消息体 record） | `Platform.Notifications` 中 `Sms/`、`Email/`、`Push/`（APNs/FCM 客户端）目录 | `AddNotifications()`；**三个业务通知 Handler 移出到 `Platform.Application`**（见 §3.3） |
| `Translation` | `ITranslationService` 的实现（`TranslationService` 调度器）；`ITranslationProvider` 接口与抽象基类放 **L0** | `Platform.Serialization.Translation` 中的 `TranslationService` 分发与缓存编排部分（**不注入 `IFreeSql`**） | `AddTranslation()` 注册 L0 `ITranslationService`；5 个业务 Provider 按 §3.4 放到各上下文 `Infrastructure` 实现 L0 `ITranslationProvider` 并由 L3 `TryAddEnumerable` 汇入 |
| `Scheduling.Quartz` | `IJobScheduler`（调度注册/暂停/触发等纯调度操作） | `Platform.Scheduling` 中 Quartz 多调度器封装、广播、心跳、清理引擎 Job、`JobAuditTriggerListener`、`QuartzSchemaInitializer` 外壳（DDL 经 L0 `ISchemaProvisioner` 委托给 L1 引擎，自身零 FreeSql） | `AddQuartzScheduling()`；引擎内部维护 Job（心跳/清理）用 Quartz `IJob` 实现，**不含 Mediator Handler 与业务 `[JobExecutor]`**；`SysJob`/`SysJobLog` 业务与调度 AI 工具归 `Platform` 上下文（见 §3.2） |
| `Ai.Providers` | `IVectorStore`、`IEmbeddingProvider`、`IAiModelRegistry`（模型配置技术 DTO）、聊天/重排模型调用端口、`IMcpProbePort`（MCP 探针端口，入参为传输类型/URL/Headers/超时等原始技术参数，返回 L0 `McpProbeResult` 技术 DTO）、`IWebSearchProvider`、MCP 工具连接工厂技术端口 | `MudAdmin.AI/Models`（OpenAI Chat/Embedding/Rerank、模型注册表/探针）、`MudAdmin.AI/Information`（Web 搜索实现）、`MudAdmin.AI/McpServerProbe.cs`、MCP 协议客户端/传输连接工厂、`modules/AIKnowledge` 中 Qdrant/PgVector/BuiltIn **向量库客户端实现**（统一并入，消除两套向量栈） | `AddAiProviders()`；**不含** `DistributedEmbeddingCache`（归 `Ai.Tooling`）、**不含** `Runtime(McpDirectory)` 业务目录查询逻辑（归 AiOrchestration 读 `AiGovernance.Contracts`）；业务侧把 L0 探针 DTO 映射为 `SysAiMcpServerProbeVo` 在 `AiGovernance.Application` 完成 |
| `Ai.Tooling` | `ITokenCounter`（或 `IAiTokenCounter` 统一命名一个接口）、`IAiReplyJsonExtractor`、`ICodeSandbox`、`IGuardedAiFunctionFactory`（方法返回 `Microsoft.Extensions.AI.AIFunction`）、Embedding 缓存技术接口（或直接复用 `ICache` 组合） | `MudAdmin.AI/Usage/AiTokenCounter.cs`（仅这 1 个 Usage 文件）、`Serialization/AiJsonReplyExtractor.cs`、`Sandbox/LocalCodeExecutionSandbox.cs`、`Tools/GuardedAIFunction.cs`、`Caching/DistributedEmbeddingCache.cs` | `AddAiTooling()`；csproj 只引 `Microsoft.Extensions.AI.Abstractions` 抽象包（L2 消费 `AIFunction` 也只引该抽象包，不引 L1 项目）；`GuardedAIFunction` **只在此定义一次**，任何上下文不复制 |
| `Seeding` | `ISeedDataAccess` 消费方、`IInstallSeedContributor` 声明契约在 L0 `Persistence.Abstractions` | `Seeding` 19 文件中的纯编排/校验/幂等/演示数据控制部分：`InstallSeedCatalog`、`InstallSeedWriter`（改为只调 `ISeedDataAccess`）、`ModuleSeedSynchronizer`、`StartupDataSynchronizer`、`InstallSeedValidator`、`DemoDataSeeder` 等（**剔除 `FreeSqlSeedDataAccess`**） | `AddSeedingEngine()`；程序集零 `using FreeSql`、零 `Contexts.*` 引用；L3 收集各上下文 `Infrastructure/Seeding` 通过 DI 注册的 `IEnumerable<IInstallSeedContributor>` 传入执行；保留 `InstallSeedIdRanges`、`Demo` 标记、运行期 `RunDemoData=false` |

### 3. 关键边界裁决（消除跨层与跨模块暗礁）

#### 3.1 OCR / 原生模型必须靠 csproj 物理隔离，DI 开关不够

- 原因：.NET NuGet 的 native/model 资产（ONNX 模型、运行时 `.so`/`.dll`）会在构建/publish 时随**包引用传递链自动拷贝**到输出目录，即使 `AddDocumentProcessingOcr()` 没在 DI 里注册，只要 `MudAdmin.Api` 传递引用了含 9 个 `Models.*` 包的 csproj，发布包体积就会膨胀且可能加载失败。
- 因此拆成 `DocumentProcessing`（轻量）与 `DocumentProcessing.Ocr`（重量）两个独立 L1 项目。默认 `MudAdmin.Api`、`JobWorker`（无 OCR 任务切片时）的依赖闭包不含 `DocumentProcessing.Ocr`；`AiWorker`/`Worker` 在配置显式启用在线 OCR 切片时装配它（若 Api 开启在线预览 OCR，走远程 OCR 服务或明确审批后的例外装配）。
- 门禁（ADR-0005 §4.4）：解析 `project.assets.json` 依赖闭包 + `dotnet publish` 产物文件检查双保险。视觉模型转录的业务提示词与知识库规则在 `AiKnowledge`/`AiConversation`，纯 PDF 转图像与 OCR 推理调用通过 L0 端口组合。

#### 3.2 调度能力四分（引擎 vs 业务 vs Jobs vs AI 工具）

1. **Quartz 引擎**（Scheduler 封装、广播、心跳、清理、触发监听、`IJobScheduler` 实现）→ L1 `Scheduling.Quartz`。
2. **`SysJob` / `SysJobLog` 业务实体、仓储、CRUD/监控查询、调度管理 Controller** → **`Platform` 上下文**（Domain/Application/Infrastructure/Api），调度管理 Controller 从宿主迁入 `Platform.Api`。
3. **业务 `[JobExecutor]`** → 所属业务上下文的 `Jobs` 项目（薄壳调用本上下文 Application Command，如清理业务数据 Job 归对应上下文 `Jobs`；调度管理自身触发的系统任务按任务业务归属落对应上下文 `Jobs`）。
4. **调度 AI 业务工具**（`Platform.Scheduling/Ai` 的 `SchedulingAiToolService`、`SchedulingToolSource`，以及 `Application/Ai/SchedulingToolActionExecutors.cs` 中 4 个 `Scheduling*ActionExecutor`）→ **全部归 `Platform` 上下文 `Application`**（`Features/SchedulingTools` 或 `Features/Job*` 用例目录）。工具源接口实现 `AiGovernance.Contracts` 的 `IAiToolSource`，动作执行器实现 `AiGovernance.Contracts` 的 `IAiToolActionExecutor`，通过 `TryAddEnumerable` 汇入工具集合。保留「授权过滤先于单轮工具数预算」规则。修正初稿将调度 AI 工具划归 `AiOrchestration` 的错误，相应更新 `SchedulingConfigArchitectureTests` 的命名空间/程序集断言。

#### 3.3 通知业务消费者归 Platform 上下文

`OperLogNotificationHandler.cs`、`LoginInfoNotificationHandler.cs`、`SysClientPolicyChangedNotificationHandler.cs` 含系统日志/登录策略业务语义，**从 L1 `Notifications` 移到 `Platform.Application`**（通知消费者目录），通过 L0 `ISmsSender`/`IEmailSender`/`IPushSender` 发送。需要发通知的其他上下文（如 Workflow 审批待办）通过发布集成事件到 `Platform.Contracts` 约定的通知触发事件，由 Platform 的消费者订阅并发送，绝不允许各上下文直接拼装业务模板直写通知业务表。

#### 3.4 翻译：调度器在 L1，五个数据 Provider 在上下文

- L0 `Platform.Abstractions` 定义 `ITranslationProvider`（`TypeKey` 字符串标识 + 按主键集合批量翻译方法）与抽象基类；L1 `Translation` 只实现 `TranslationService`（按 `TypeKey` 路由到对应 `ITranslationProvider`、做结果缓存编排），自身**零 FreeSql**。
- 5 个 Provider 实现统一移到各上下文 `Infrastructure`（实现 L0 `ITranslationProvider`），内部用本上下文仓储/Scoped `IFreeSql` 查询，自动加入当前 UoW：
  - `DictTranslationProvider` → `Platform.Infrastructure`
  - `OssUrlTranslationProvider` → `Platform.Infrastructure`
  - `DeptNameTranslationProvider` → `Identity.Infrastructure`
  - `NicknameTranslationProvider` → `Identity.Infrastructure`
  - `UserNameTranslationProvider` → `Identity.Infrastructure`
- 各上下文 `Infrastructure` 的 `Add{Context}Infrastructure` 中用 `TryAddEnumerable(ServiceDescriptor.Singleton/Scoped...)` 注册为 `ITranslationProvider`（与上下文内依赖生命周期一致用 Scoped）；需要 `[Translation]` 序列化转换器的宿主在 L3 装配序列化扩展（特性标记留 L0）。

#### 3.5 种子与安装：L1 纯引擎、L3 安装包、上下文声明

- 种子声明契约（`IInstallSeedContributor`、`SeedBundle`、`MenuSeed`/`DictTypeSeed`/`DictDataSeed` 等纯 record）放 L0 `Persistence.Abstractions`，**统一沿用 1.0 真实接口名 `IInstallSeedContributor`**（初稿写的 `ISeedContributor` 仅视为口头简称，代码里不另造第二个接口）。
- 种子声明类放各上下文 `Infrastructure/Seeding/`，声明数据（菜单/字典/参数/角色权限等纯数据），不直接执行 SQL；L1 `Seeding` 负责校验、ID 段检查、补缺与幂等写入，通过 L0 `ISeedDataAccess` 落库（由 L1 `Persistence.FreeSql` 的 `FreeSqlSeedDataAccess` 实现）。
- `MudAdmin.Install` 安装向导是 **L3 组合侧包**（放 `backend/src/Hosts/Install/`，csproj/程序集 `MudAdmin.Install`），只被 `MudAdmin.Api` 与安装测试引用，不列入 L1（满足 `InstallSeedingBoundaryTests` 与 ADR-0005 矩阵）。它引用 L0 和 L1 `Seeding`/配置探测所需技术包，上下文 `IInstallSeedContributor` 由宿主 DI 注入。`InstallSpecNormalizer.cs`/`InstallConfigPublisher.cs` 移动后同步更新 `ConfigConsumptionArchitectureTests.RawReadWhitelist` 中的相对路径（仍保持全仓仅 4 个裸读白名单文件）。

#### 3.6 `MudAdmin.Hosting` 组合库与 `SharedKernel` 剩余项

- `MudAdmin.Hosting`（L3 组合库，程序集 `MudAdmin.Hosting`）：承载 `ConfigConsistencyValidator` 与跨键自检规则、`AddMudAdminObservability`（Meter/ActivitySource 全量订阅、OTLP 绝对 URI 注册期 fail-fast 校验 `ObservabilityOptionsValidator`）、`AddMudAdminSerilogLogging`（`ClearProviders` + `TraceIdEnricher` + 显式 `{TraceId}` 模板 + 按天/100MB 双滚动 30 天）、`MudAdminJsonOptions` 表示层 JSON 配置、`AccessLogMiddleware`（Web 宿主访问日志统一入口，禁用 `UseSerilogRequestLogging`）、共享认证/授权 Filter 装配辅助。
- `TelemetryNames` 是纯名称常量，放 **L0 `MudAdmin.SharedKernel` 的 `MudAdmin.SharedKernel.Diagnostics` 命名空间**（保证 L0/L1/L2 记录指标时不引用 L3 `Hosting`），`ObservabilityArchitectureTests` 扫描所有程序集禁止字面量 `new Meter(`/`new ActivitySource(` 及字面量名称参数。
- `MudAdmin.Hosting` 引用 L0+L1（读配置自检与装配），**禁止引用任何 `Contexts.*`**；各上下文自己的配置自检规则（如上下文 Options 合法性）放各上下文 `Options` Validator 并在 `Add{Context}Application` 注册，跨键一致性风险由 `Hosting` 的 `ConfigConsistencyValidator` 通过读取配置节统一裁决。
- `Web`/`Security` 中依赖 `HttpContext`/MVC 的过滤器、XSS/ApiCrypto/限流/RepeatSubmit 等中间件实现：需要被多宿主共享的放 `MudAdmin.Hosting`（L3，可引 ASP.NET Core 框架）或保持 L3 `MudAdmin.Api` 管道内（其用到的 Redis 限流/存储能力注入 L0 端口）；**特性标记本身**（如 `[Sensitive]`、`[RateLimit]` 标记类）放 L0 或对应上下文。敏感词过滤业务词库（`SensitiveTerm`）归 `Platform` 上下文，中间件经 L0/端口调用过滤服务，不把词库查询写进 L0。

### 4. 安全原语与出站策略

- `OutboundPolicyGuard`：纯出站白名单与公网 IP/SSRF 校验器，放 **L0 `MudAdmin.Platform.Abstractions`**（只含纯校验逻辑与纯技术 Options 类，不引 HTTP 客户端实现）。所有业务与 L1 出站请求（远程文件抓取 `IRemoteFileParser`、Web 搜索 URL 校验、Webhook、SSRF 防护等）统一注入/调用它，`OutboundPolicyArchitectureTests` 继续守护禁止业务自建白名单配置读取。
- BCrypt、令牌散列等纯算法辅助类：仅 `Identity` 使用的放 `Identity.Infrastructure`（避免 L0 变成工具杂物间）；JWT 签名/令牌生命周期业务策略在 `Identity.Application`/`Infrastructure`。

## 影响

- 正面：L1 每个项目单一职责、无业务语义、无 L1 互引；OCR 重资源从物理依赖图上与 Api 切断；`Hosting`/`Install` 归位 L3 不再污染 L1。
- 代价：L1 拆为 13 个项目，需要在 L3 显式做各 `AddXxx()` 组合与 `IConnectionMultiplexer` 等基础客户端共享注册。
- 门禁（ADR-0005 §1 表 `SharedInfrastructureBoundaryArchitectureTests` 等）机器化保障 L1 边界、业务 Handler 归属、FreeSql 白名单与 OCR 包依赖裁剪。

## 关联

- [ADR-0001](./0001-modular-monolith-context-layering.md)、[ADR-0003](./0003-contract-ownership-and-building-blocks.md)、[ADR-0004](./0004-persistence-freesql-isolation.md)、[ADR-0005](./0005-architecture-gates-rewrite.md)、[ADR-0007](./0007-ai-subsystem-migration.md)、[phase-0-task-list](./phase-0-task-list.md)。
