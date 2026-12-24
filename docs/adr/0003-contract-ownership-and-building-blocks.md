# ADR-0003：契约归属与 BuildingBlocks 边界

- 状态：Accepted（评审修订版）
- 日期：2026-12-24
- 修订：2026-12-24（按架构评审结论统一修订）

## 背景

1.0 的 `MudAdmin.Api.Contracts` 已达 **213 文件**，混装了 DTO/BO/VO、命令/查询协议、集成事件、端口契约、权限码与 `Scheduling/Documents/Push/Mqtt/Ai/Workflow` 各色抽象；`Commands/` 目录反而只剩 2 个 marker 接口。`Infrastructure.Abstractions` 也混入了 FreeSql 类型（`ISelect` 等）、Quartz 和 `Microsoft.ML.Tokenizers` 包引用。任何域都能往通用契约里塞东西，边界无从收敛。

## 决策

### 1. 四类契约各归其位（不共享巨型 `Api.Contracts`）

| 契约类别 | 物理位置 | 说明 |
|---|---|---|
| API Request / Response DTO | `{Context}.Application/Features/{UseCase}/` | 与使用该 DTO 的 Command/Query/Handler 同目录，语义化命名（如 `CreateUserRequest`、`UserDetailResponse`），Controller 直接复用。消除"放 Api 层还是 Application"的二义性：`Api` 只放 Controller 与 MVC 装配 |
| 跨上下文同步消息（Command/Query record） | **处理方（Provider）** `{Context}.Contracts/`（或 `Messages/` 子目录） | 仅放纯数据 record，实现 `Mediator.ICommand`/`ICommand<TResult>`/`IQuery<TResult>`；Handler 在处理方 `Application` |
| 集成事件（Integration Event） | **发布方（Publisher）** `{Context}.Contracts/IntegrationEvents/` | 实现 `IIntegrationEvent`（L0 `Messaging.Abstractions`）+ `Mediator.INotification`；命名 `XxxIntegratedEvent` 或团队统一后缀（不与上下文内部 `...Event` 领域事件混淆） |
| 跨上下文 SPI 接口 | **契约消费/定义方** `Contracts`（如 `IAiToolActionExecutor`、`IAiToolSource` 放 `AiGovernance.Contracts`，`IAiToolInvoker` 放 `AiOrchestration.Contracts`） | 接口与实现类均须 `public`；方法参数/返回值只用原始类型、L0 技术 DTO 或本 `Contracts` 纯 DTO，禁止出现 `Domain` 实体、仓储接口或 FreeSql 类型 |

**唯一跨上下文 ProjectReference 规则**：L2 的任何项目若要引用另一个上下文，**只允许 `ProjectReference` 对方的 `{Context}.Contracts`**（例如 `AiOrchestration.Application` → `AiGovernance.Contracts`），禁止引用对方的 `Domain`、`Application`、`Infrastructure`、`Api`、`Jobs`。`Domain` 项目本身不引用其他上下文任何项目。

**Contracts 依赖 DAG（禁止环，由 ArchTests 拓扑排序校验）**：

- `AiGovernance.Contracts`：不引用任何其他上下文 `Contracts`（工具 SPI 基接口放这里）。
- `Platform.Contracts`：不引用其他上下文 `Contracts`。
- `Workflow.Contracts`：不引用其他上下文 `Contracts`。
- `Documents.Contracts`：不引用其他上下文 `Contracts`（跨上下文文档查询若需其他契约则放 L0 纯 DTO 或避免反向边）。
- `Identity.Contracts → Platform.Contracts`（读取 `sys_config` 参数类查询，如初始密码）。
- `AiKnowledge.Contracts → AiGovernance.Contracts`（配额/用量与技术工具 SPI 引用）。
- `AiOrchestration.Contracts → AiGovernance.Contracts, AiKnowledge.Contracts`（编排中技能快照、知识库检索契约引用）。
- `AiConversation.Contracts → AiGovernance.Contracts, AiOrchestration.Contracts, AiKnowledge.Contracts`（对话调工具目录/模型治理/知识检索契约）。
- 运行时跨上下文调用若需引用**对方 `Application` 里的本地 Command record** 是不允许的——被跨上下文调用的消息 record 必须上移到提供方 `Contracts`。注意：`Workflow` 启动审批若 `AiOrchestration` 需立即拿流程实例 ID，使用 `Workflow.Contracts` 中的同步 `StartProcessCommand`（经 Mediator 在当前进程调用）；审批完成回调使用 `Workflow.Contracts` 的 `TaskCompleted` 集成事件，`AiOrchestration` 订阅它，而 **`Workflow` 绝不引用 `AiOrchestration.Contracts`**，从而保持单向 DAG。

> 说明：跨上下文同步调用通过进程内 `ISender` 发送处理方 `Contracts` 中的消息 record。宿主 `AddMediator` 的 `options.Assemblies` 必须包含处理方 `Application` 的程序集标记（否则源生成器不会为该 Handler 生成注册代码，运行期 `ISender` 找不到 Handler）。各宿主允许的 Mediator 程序集矩阵见 ADR-0005。

### 2. L0 BuildingBlocks 五个项目的严格边界

L0 共 5 个项目，全部零业务实体、零业务枚举、零业务 DTO、零 FreeSql，只允许引用 BCL 与最小纯抽象 NuGet（`Mediator.Abstractions` 等；`MudAdmin.SharedKernel` 迁移后按需保留现有纯技术包但不得新增 ORM/Web 框架依赖）：

| 程序集（目录） | 允许内容 | 明确禁止 / 迁出项 |
|---|---|---|
| `MudAdmin.SharedKernel` | 实体/值对象/聚合根基类、`IAggregateRoot` 标记、`AggregateEvents`/`IDomainEvent` 契约、`DomainException`、`Email`/`PhoneNumber` 等纯通用值对象原语、`[CalendarDate]`/`[Sensitive]`/`[Translation]` 等无依赖标记特性、`JsonDefaults` 纯序列化配置、`R<T>`/`PagedResult<T>`/`PageQuery` 通用响应分页原语、`TelemetryNames` 纯名称常量注册表（L0/L1/L2 共用 Meter/ActivitySource 名）、纯字符串/日期工具 | 业务常量（`SystemConstants`/`OperLogConstants` → 所属上下文）、30 个业务/基础设施 `Options`（→ 各上下文或对应 L1 适配器）、`Numbering` 业务编号规则（→ `Platform` 上下文）、NPOI/Excel 实现（→ L1 `DocumentProcessing`，L0 只留 `IExcelReader`/`IExcelWriter` 接口）、依赖 MVC/`HttpContext` 的过滤器与中间件（→ L3 Web 组合库/宿主） |
| `MudAdmin.Cqrs` | `Logging/Validation/Compensation/Transaction` 管道行为、`INonTransactionalCommand`、`ICompensatingCommand`、管道标记 | 自定义 `ICommand`/`IQuery` 平行接口；引用 FreeSql |
| `MudAdmin.Persistence.Abstractions` | `IUnitOfWork`、`ISchemaProvisioner`（数据库/调度表 DDL 执行与探测，由 L1 引擎实现）、通用分页查询参数、`ISeedDataAccess` 及 `MenuSeed`/`DictTypeSeed`/`DictDataSeed`/`DeptSeed`/`PostSeed`/`SeedBundle`/`IInstallSeedContributor` 等**纯 C# record 种子声明契约** | FreeSql NuGet 包、`ISelect<T>`、`IFreeSql`、`IAdo`、Quartz 包、`Microsoft.ML.Tokenizers` 包（当前挂在 1.0 `Infrastructure.Abstractions.csproj` 上，Phase 1 全部剥离） |
| `MudAdmin.Messaging.Abstractions` | `IIntegrationEvent` 标记、`IIntegrationEventTransport`、`IBroadcastBus`、`IPushSessionManager`（SSE 会话端口）、事务内 Outbox 入队端口 | 引用 RabbitMQ/Redis 客户端包、引用业务 DTO |
| `MudAdmin.Platform.Abstractions` | 纯技术横切端口与**技术 DTO**（参数/返回值不得含任何上下文业务 VO/实体/枚举）：技术上下文端口 `ICurrentUserContext`（当前用户标识/部门标识/是否系统管理员等原始类型属性，供数据权限与审计扩展在 Infrastructure 读取，不含业务实体）；缓存类 `ICache`/`IAtomicScript`（Lua 原子脚本，`AiQuotaReserver` 依赖）/`IDistributedLock`/`IRateLimiter`；存储 `IObjectStorage`；文档 `IDocumentTextExtractor`/`IDocumentOcrEngine`/`IDocumentLayoutAnalyzer`/`IPdfGenerator`/`IPrintRenderer`/`IExcelReader`/`IExcelWriter`/`IRemoteFileParser`；通知 `ISmsSender`/`IEmailSender`/`IPushSender`；翻译 `ITranslationService`/`ITranslationProvider`（基接口与抽象基类，`TypeKey` 字符串分发）；集成 `IIoTBrokerClient`/`IIpRegionSearcher`；调度 `IJobScheduler`；AI 技术 `IVectorStore`/`IEmbeddingProvider`/`IAiModelRegistry`（模型连接配置技术 DTO）/`ITokenCounter`/`IAiReplyJsonExtractor`/`ICodeSandbox`/`IWebSearchProvider`/`IMcpProbePort`（原始传输/URL/headers/超时参数，返回 L0 技术探针 DTO）/`IGuardedAiFunctionFactory`（返回 `Microsoft.Extensions.AI.AIFunction`）；问题文本匹配正则模式常量（`QuestionTextPatterns` 纯模式串，供 AiKnowledge 分块与 AiConversation 推荐共用）；出站安全策略校验器 `OutboundPolicyGuard`（纯白名单/公网校验逻辑 + 纯技术 Options 注入，所有业务出站白名单唯一入口） | 业务 DTO 如 `SysAiMcpServerProbeVo`（由 AiGovernance Application 把 L0 技术探针 DTO 映射成它）、`DataScope` 业务规则实体、业务上下文仓储接口 |

> 上下文自身的仓储接口 `I{Aggregate}Repository` 与单用例读端口 `I{UseCase}Reader` 是**本上下文内部端口**，放在 `{Context}.Application`（`Features/{UseCase}` 或 `Ports/`），不进 L0，也不进 `Contracts`（除非确为跨上下文 SPI，但跨上下文读数据优先用 `{Context}.Contracts` 的 `Query` record）。

### 3. `Infrastructure.Abstractions` 与 `Api.Contracts` 的解散与端口去重

- 1.0 `MudAdmin.Infrastructure.Abstractions` 在 Phase 1 剥离 `FreeSql`/`Quartz`/`Microsoft.ML.Tokenizers` 包引用，内容拆入上述 L0 项目；剩余被 1.0 未迁移代码引用的部分作为过渡程序集保留，Phase 3 清零删除。新旧同名概念（如 `IUnitOfWork`）迁移时整体切换命名空间，**禁止在 L0 与旧程序集各写一份互不兼容的同名接口并让同一实现被迫二选一**；过渡期由 L1 实现同时实现两端接口桥接或一次性改实现类接口列表，Phase 3 只留一套。
- `MudAdmin.Api.Contracts` 按第三部分映射表逐域拆入各 `{Context}.Contracts`、`Application/Features` 或 L0 技术端口，Phase 3 清零删除。

### 4. 权限码与 DI 注册约定

- **权限码**：仍由后端权限目录统一扫描生成，集中产物 `permissions.baseline.json` 路径不变，前端 `pnpm gen:permissions` 输入不变。Controller 权限特性声明在本上下文的 `Api` 程序集上（权限码字面量或本上下文 `Contracts/Permissions` 常量），授权过滤器/策略实现由 `Identity` 提供并在 L3 注册为框架 Filter/Policy，各上下文 `Api` 不反向依赖 `Identity.Infrastructure`；`PermissionCatalogTests` 反射扫描宿主全部已注册 `ApplicationPart` 的 Controller 收集权限码，无跨上下文权限常量程序集耦合。
- **DI 覆盖与聚合规则**（与根 AGENTS 对齐并修正 1.0 顺序隐患）：
  - 单实现端口覆盖 Null 兜底：必须 `RemoveAll<T>() + Add...` 或唯一 `Replace`，**禁止靠 `TryAdd` 注册先后顺序赌覆盖**（1.0 `ApiCompositionExtensions` L82 `IAiOrchestrationRunner` 顺序注释为反模式，迁移时清除）。
  - 多实现集合端口（`IEnumerable<T>`，如 `IAiToolActionExecutor`、`ITranslationProvider`、`IAiAgentPublishRule`、`IAiToolSource`）：由各上下文/模块用 `TryAddEnumerable` 注册，聚合方注入 `IEnumerable<T>`；缺失某实现自然表现为集合为空或对应键未注册，**不给必需业务依赖写 `= null` 默认可空参数**（如 `DocumentToolActionExecutor` 去掉可空 `IDocumentDraftWriter?`，改为直接依赖本上下文文档草稿端口，Documents 未装配时该 `ToolKey` 不在执行器字典中，由 Handler 既有"该提案类型的执行器未启用"分支返回可读错误）。
  - 可选横切能力提供显式 Null 实现（如禁用 MQ 时由 L3 显式注册 `NullIntegrationEventTransport`）。
  - 跨 L1 边界实现的端口必须 `public`；生命周期遵循 `INotificationPublisher` Scoped、`IConnectionSwappedHandler` Singleton、单例禁止注入 Scoped（`HostCompositionGuard`）。

### 5. 前端契约与 OpenAPI 兼容（修正初稿错误表述）

初稿"前端按上下文抓取 C# API 类型"不符合仓库实际机制，更正为：

- 前端通过 HTTP/OpenAPI 基线与后端交互，无按 C# 程序集抓类型的机制。`frontend/scripts/check-api-drift.mjs`（L292 附近）把前端静态请求端点（HTTP method + path）与 `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json` 比对；`gen-permissions.mjs` 读取固定路径的 `permissions.baseline.json`。
- **锁定位置**：`MudAdmin.ContractTests` 工程名与 `backend/tests/MudAdmin.ContractTests/Baselines/` 目录在全部迁移阶段保持不变，禁止移动/改名，以保护前端门禁硬编码路径。
- OpenAPI 6 分组（`auth`/`system`/`resource`/`workflow`/`document`/`tool`）由 `OpenApiGroupExtensions` **按路由前缀映射**，与 Controller 所在程序集无关；只要路由不变，6 分组并集等于全量 `v1` 的门禁继续通过，`ContractTests` 发现 Controller 的方式改为读取宿主的显式 `ApplicationPart` 程序集清单（而非只扫 `MudAdmin.Api` 本程序集）。
- DTO C# 类名语义化（去 `Bo`/`Vo`）会改变 OpenAPI schema 组件名（`components.schemas` 键名）：对外 JSON 字段名、路由、HTTP 状态码语义、权限码必须保持不变（用 `[JsonPropertyName]` 或既有命名策略锁定字段名）；组件名 diff 逐 Phase 生成基线 diff 由人工审查后提交，**禁止未经 diff 审查直接跑 `-UpdateBaseline`**。

## 理由

- 契约随所有者上下文自包含，跨上下文仅依赖薄 `Contracts` 程序集，且 Contracts 之间有显式无环 DAG。
- BuildingBlocks 纯技术化 + 零 FreeSql 抽象包，让 L0 可被所有层安全依赖而不形成循环或 ORM 渗透。

## 影响

- 门禁：`BuildingBlocks` 五个程序集不得引用任何 `Contexts.*`、`SharedInfra.*`、FreeSql、Quartz、AspNetCore.Mvc；`Contracts` 不得引用 `Domain`/`Application`/`Infrastructure`、不得含 FreeSql、跨上下文 `Contracts` 引用图必须无环且命中白名单；跨上下文类型引用扫描确保 L2 只触达对方 `.Contracts` 命名空间/程序集。
- 迁移期间权限目录、种子菜单 `I18nKey` 与前端语言包同步（`MenuI18nSeedArchitectureTests`）规则全部保留。

## 关联

- ADR-0001（上下文四层+Contracts 结构）、ADR-0002（CQRS 消息与事务）、ADR-0004（持久化与种子数据访问）、ADR-0005（权限/OpenAPI/契约测试细节）。
