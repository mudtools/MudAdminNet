# ADR-0003：契约归属与 BuildingBlocks 边界

- 状态：Accepted
- 日期：2026-12-24

## 1. 四类契约各归其位（不共享巨型 `Api.Contracts`）

| 契约类别 | 物理位置 | 说明 |
|---|---|---|
| API Request / Response DTO | `{Context}.Application/Features/{UseCase}/` | 与使用该 DTO 的 Command/Query/Handler 同目录，语义化命名（如 `CreateUserRequest`、`UserDetailResponse`），Controller 直接复用；`Api` 只放 Controller 与 MVC 装配 |
| 跨上下文同步消息（Command/Query record） | **处理方（Provider）** `{Context}.Contracts/`（或 `Messages/` 子目录） | 仅放纯数据 record，实现 `Mediator.ICommand`/`ICommand<TResult>`/`IQuery<TResult>`；Handler 在处理方 `Application` |
| 集成事件（Integration Event） | **发布方（Publisher）** `{Context}.Contracts/IntegrationEvents/` | 实现 `IIntegrationEvent`（L0 `Messaging.Abstractions`）+ `Mediator.INotification`；命名 `XxxIntegratedEvent` 或团队统一后缀（不与上下文内部 `...Event` 领域事件混淆） |
| 跨上下文 SPI 接口 | **契约消费/定义方** `Contracts`（如 `IAiToolActionExecutor`、`IAiToolSource` 放 `AiGovernance.Contracts`，`IAiToolInvoker` 放 `AiOrchestration.Contracts`） | 接口与实现类均须 `public`；方法参数/返回值只用原始类型、L0 技术 DTO 或本 `Contracts` 纯 DTO，禁止出现 `Domain` 实体、仓储接口或 FreeSql 类型 |

**唯一跨上下文 ProjectReference 规则**：L2 的任何项目若要引用另一个上下文，**只允许 `ProjectReference` 对方的 `{Context}.Contracts`**（例如 `AiOrchestration.Application` → `AiGovernance.Contracts`），禁止引用对方的 `Domain`、`Application`、`Infrastructure`、`Api`、`Jobs`。`Domain` 项目本身不引用其他上下文任何项目。

**Contracts 依赖 DAG（禁止环，由 ArchTests 拓扑排序校验）**：

- `AiGovernance.Contracts`：不引用任何其他上下文 `Contracts`（工具 SPI 基接口与**工具 SPI 闭包 DTO** 放这里：`IAiToolSource`、`AiToolSourceContext`、`AiToolFunction`、`AiToolDescriptor`、`AiTurnToolScope`、`AiSubAgentCallContext`、`IAiSubAgentInvoker`、`AiToolProposalState`、`AiPublishedAgent`、`AiAgentSkillsConfig`、`AiAgentKnowledgeConfig`、`AiRetrievalModes`、`AiAgenticDepths`——它们被 `IAiToolSource` 签名直接引用，必须与接口同程序集；`AiOrchestration.Application` 直接消费这些 DTO/接口）。
- `Platform.Contracts`：不引用其他上下文 `Contracts`。
- `Workflow.Contracts`：不引用其他上下文 `Contracts`。
- `Documents.Contracts`：不引用其他上下文 `Contracts`（跨上下文文档查询若需其他契约则放 L0 纯 DTO 或避免反向边）。
- `Identity.Contracts → Platform.Contracts`（读取 `sys_config` 参数类查询，如初始密码）。
- `AiKnowledge.Contracts → AiGovernance.Contracts, Platform.Contracts`（配额/用量与技术工具 SPI 引用；知识文件元数据/OSS 配置只读查询经 Platform.Contracts）。
- `AiOrchestration.Contracts → AiGovernance.Contracts, AiKnowledge.Contracts`（编排中技能快照、知识库检索契约引用）。
- `AiConversation.Contracts → AiGovernance.Contracts, AiOrchestration.Contracts, AiKnowledge.Contracts`（对话调工具目录/模型治理/知识检索契约）。

**Application / Infrastructure / Api / Jobs 级跨上下文引用边**同样纳入 `ContextDependencyGraphArchitectureTests` 白名单（只能指向对方 `*.Contracts`，未登记边即红）。必含边：`Documents/Platform/Workflow/AiKnowledge/AiGovernance.Application → AiGovernance.Contracts`（前四者实现 `IAiToolSource`/`IAiToolActionExecutor` 并 `TryAddEnumerable` 注册；AiGovernance 为提供方自身）；`AiOrchestration.Application → Workflow.Contracts`（审批节点同步 `StartProcessCommand` 与订阅 `TaskCompletedIntegrationEvent`）；`AiKnowledge.Application → Platform.Contracts`（文件元数据/OSS 配置只读查询）。所有消息 record/集成事件必须定义在**提供方** `Contracts`，消费方 `Application` 仅引用对方 `Contracts`。

- 运行时跨上下文调用不得引用对方 `Application` 里的本地 Command record——被跨上下文调用的消息 record 必须上移到提供方 `Contracts`。`Workflow` 启动审批需同步拿流程实例 ID 时，`AiOrchestration` 使用 `Workflow.Contracts` 的同步 `StartProcessCommand`（经 Mediator 在当前进程调用）；审批完成回调使用 `Workflow.Contracts` 的 `TaskCompletedIntegrationEvent`，由 `AiOrchestration` 订阅，**`Workflow` 绝不引用 `AiOrchestration.Contracts`**，保持单向 DAG。

**Mediator 3.0.2 源生成器约束**：
- `options.Assemblies` 在编译期解析，值必须是 `typeof(...)` 编译期常量集合（不能是 `static readonly` 字段/变量，也不能传 `Assembly[]`；元素为 `AssemblyReference`，仅接受 `typeof(T)`）。
- 源生成器只扫描 `options.Assemblies` 列出的程序集寻找**消息与 Handler**：2.0 消息 record 在提供方 `*.Contracts`、Handler 在 `*.Application`，因此宿主 `options.Assemblies` 必须同时包含所需上下文的 `Application` **与** `Contracts` 程序集标记（否则提供方 Handler 不生成注册，或跨上下文消息不被发现）。
- 各宿主允许的 Mediator 程序集矩阵与"编译期字面量 vs 测试读取双源一致"校验见 ADR-0005。

## 2. L0 BuildingBlocks 五个项目的严格边界

L0 共 5 个项目，全部零业务实体、零业务枚举、零业务 DTO、零 FreeSql，只允许引用 BCL 与最小纯抽象 NuGet（`MudAdmin.SharedKernel` 迁移后按需保留现有纯技术包，但不得新增 ORM/Web 框架依赖）：

| 程序集（目录） | 允许内容 | 禁止 / 迁出项 |
|---|---|---|
| `MudAdmin.SharedKernel` | 实体/值对象/聚合根基类、`IAggregateRoot` 标记、`AggregateEvents`/`AggregateEventRegistry`/`IDomainEvent` 契约、`DomainException`、`Email`/`PhoneNumber` 等纯通用值对象原语、`[CalendarDate]`/`[Sensitive]`/`[Translation]` 等无依赖标记特性、`JsonDefaults` 纯序列化配置、`R<T>`/`PagedResult<T>`/`PageQuery` 通用响应分页原语、`TelemetryNames` 纯名称常量注册表（L0/L1/L2 共用 Meter/ActivitySource 名）、纯字符串/日期工具 | 业务常量（`SystemConstants`/`OperLogConstants` → 所属上下文）、30 个业务/基础设施 `Options`（→ 各上下文或对应 L1 适配器）、`Numbering` 业务编号规则（→ `Platform` 上下文）、NPOI/Excel 实现（→ L1 `DocumentProcessing`，L0 只留 `IExcelReader`/`IExcelWriter` 接口）、依赖 MVC/`HttpContext` 的过滤器与中间件（→ L3 `Hosting`/宿主） |
| `MudAdmin.Cqrs` | `Logging/Validation/Compensation/Transaction` 管道行为、`INonTransactionalCommand`、`ICompensatingCommand`、管道标记 | 自定义 `ICommand`/`IQuery` 平行接口；引用 FreeSql |
| `MudAdmin.Persistence.Abstractions` | `IUnitOfWork`（含 `Depth`/`IsRollbackOnly`）、`TransactionAbortedException`（`InnerException` 为业务根因）、`ITransactionState`（只读事务状态端口）、`ISchemaProvisioner`（数据库/调度表 DDL 执行与探测，由 L1 引擎实现）、ORM 无关实体映射契约 `IEntityMappingContributor`/`IEntityMappingContext`/`IEntityMappingBuilder<T>`/`IEntityPropertyBuilder`（L1 引擎实现 `IEntityMappingContext`，L2 `Infrastructure` 实现贡献者）、通用分页查询参数、纯 `Expression` 组合辅助（`PredicateCombinator` 等）、`ISeedDataAccess` 及 `MenuSeed`/`DictTypeSeed`/`DictDataSeed`/`ConfigSeed`/`ModuleSeedData`/`SeedIdRange`/`SeedBundle`/`IInstallSeedContributor` 等**纯 C# record 种子声明契约** | FreeSql NuGet 包、`ISelect<T>`、`IFreeSql`、`IAdo`、Quartz 包、`Microsoft.ML.Tokenizers` 包 |
| `MudAdmin.Messaging.Abstractions` | `IIntegrationEvent` 标记、`IIntegrationEventTransport`、`IBroadcastBus`、`IPushSessionManager`（SSE 会话端口）、事务内 Outbox 入队端口 | 引用 RabbitMQ/Redis 客户端包、引用业务 DTO |
| `MudAdmin.Platform.Abstractions` | 纯技术横切端口与**技术 DTO**（参数/返回值不得含任何上下文业务 VO/实体/枚举）：`ICurrentUserContext`（当前用户标识/部门标识/是否系统管理员等原始类型属性）；`ICache`/`IAtomicScript`（Lua 原子脚本）/`IDistributedLock`/`IRateLimiter`；`IObjectStorage`；`IDocumentTextExtractor`/`IDocumentOcrEngine`/`IDocumentLayoutAnalyzer`/`IPdfGenerator`/`IPrintRenderer`/`IExcelReader`/`IExcelWriter`/`IRemoteFileParser`；`ISmsSender`/`IEmailSender`/`IPushSender`；`ITranslationService`/`ITranslationProvider` 及抽象基类/公共记录（`TranslationProviderBase`/`IdLookupTranslationProvider`/`TranslationIds`/`TranslationCacheOptions`，`TypeKey` 字符串分发）；`IIoTBrokerClient`/`IIpRegionSearcher`；`IJobScheduler` 与 **Quartz-free 任务契约**：`[JobExecutor]`、`MudAdminJobBase`（`ExecuteAsync(JobRunContext, ct)`）、`JobRunContext`、`JobExecutionResult`、`IJobRetryPolicy`、`IJobLogWriter`、上下文键常量、`StaticSharding`（L1 `Scheduling.Quartz` 提供 `QuartzJobAdapter : IJob` 适配，L2 `Jobs` 不引 Quartz）；AI 技术 `IVectorStore`/`IEmbeddingProvider`/`IAiModelRegistry`（模型连接配置技术 DTO）/`ITokenCounter`/`IAiReplyJsonExtractor`/`ICodeSandbox`/`IWebSearchProvider`/`IMcpProbePort`（原始传输/URL/headers/超时参数，返回 L0 技术探针 DTO）/`IGuardedAiFunctionFactory`（返回 `Microsoft.Extensions.AI.AIFunction`）；问题文本匹配正则模式常量（`QuestionTextPatterns` 纯模式串，供 AiKnowledge 分块与 AiConversation 推荐共用）；出站安全策略校验器 `OutboundPolicyGuard`（纯白名单/公网校验逻辑 + 纯技术 Options 注入，所有业务出站白名单唯一入口） | 业务 DTO 如 `SysAiMcpServerProbeVo`（由 AiGovernance Application 把 L0 技术探针 DTO 映射成它）、`DataScope` 业务规则实体、业务上下文仓储接口、资源授权实体 `ResourceGrant` |

> **L0 包白名单（逐项目常量登记，由 `BuildingBlocksBoundaryArchitectureTests` 断言精确相等，新增须走评审改常量与 `Directory.Packages.props`）**：
> - `MudAdmin.SharedKernel`：`Mediator.Abstractions`（含 `[CalendarDate]`/`[Sensitive]`/`[Translation]`/`[SkipInbox]` 标记特性、`AggregateEventRegistry`/`AggregateEvents`/`IAggregateRoot`/`IDomainEvent`）。
> - `MudAdmin.Cqrs`：`Mediator.Abstractions`、`Microsoft.Extensions.DependencyInjection.Abstractions`、`Microsoft.Extensions.Logging.Abstractions`。
> - `MudAdmin.Persistence.Abstractions`：无第三方包（仅 BCL；`Expression` 属 BCL）。
> - `MudAdmin.Messaging.Abstractions`：`Mediator.Abstractions`、`Microsoft.Extensions.DependencyInjection.Abstractions`（如需）。
> - `MudAdmin.Platform.Abstractions`：`Microsoft.Extensions.AI.Abstractions`、`Microsoft.Extensions.DependencyInjection.Abstractions`、`Microsoft.Extensions.Logging.Abstractions`、`Microsoft.Extensions.Options`（Options 绑定所需时）。
>
> **CPM 依赖**：`backend/Directory.Packages.props` 须补登 `Microsoft.Extensions.AI.Abstractions`（与 `Microsoft.Extensions.AI` 同版本，按 TFM 条件组 net10.0=10.11.1 / net11.0=11.0.1 登记），否则 CPM 下直接 `PackageReference` 会还原失败。

> 上下文自身的仓储接口 `I{Aggregate}Repository` 与单用例读端口 `I{UseCase}Reader` 是**本上下文内部端口**，放在 `{Context}.Application`（`Features/{UseCase}` 或 `Ports/`），不进 L0，也不进 `Contracts`（跨上下文读数据优先用 `{Context}.Contracts` 的 `Query` record）。

## 3. `Infrastructure.Abstractions` 与 `Api.Contracts` 的解散与端口去重

- 1.0 `MudAdmin.Infrastructure.Abstractions` 在 Phase 1 剥离 `FreeSql`/`Quartz`/`Microsoft.ML.Tokenizers` 包引用，内容按 ADR-0000 §八 映射表拆入上述 L0 项目、L1 引擎与 `Identity` 上下文；该程序集在 Phase 1 不再保留同名接口定义（`IUnitOfWork`、`IInstallSeedContributor`、`ISeedDataAccess`、`IEntityMappingContributor`、`ITranslationProvider` 等一律"移到 L0 并在同一提交把 1.0 全部引用改名/改命名空间，原定义立即删除"），Phase 3 仅删除已无引用的空壳 csproj。
- **单一定义切换纪律**：L1 只允许引用 L0，不能引用旧 `Api.Contracts`/`Infrastructure.Abstractions`；**禁止**在 L0 与旧程序集各留一份同名 `IUnitOfWork` 或让 L1 实现旧接口桥接。Phase 1 切引擎的同次提交内：① 把 `IUnitOfWork` 定稿到 L0 `Persistence.Abstractions`；② L1 `Persistence.FreeSql` 实现 L0 接口；③ 1.0 `TransactionPipelineBehavior`/`IdempotentNotificationPublisher`/种子与调度相关调用改引 L0 接口并删除旧定义；④ 1.0 旧 `framework/MudAdmin.Persistence.FreeSql` 仅保留业务仓储/读模型/映射（作为过渡 legacy 适配器临时引用 L1 引擎，登记豁免，Phase 2 逐上下文拆走、Phase 3 清空删除）。`IMcpServerProbe`/`IOssProviderResolver`/`IOssStorageProvider` 等旧端口同名合并到 L0 `IMcpProbePort`/`IObjectStorage`，不另造第二套。
- `MudAdmin.Api.Contracts` 按 ADR-0000 §八 映射表逐域拆入各 `{Context}.Contracts`、`Application/Features` 或 L0 技术端口，Phase 3 清零删除。

## 4. 权限码与 DI 注册约定

- **权限码**：由后端权限目录统一扫描生成，集中产物 `permissions.baseline.json` 路径不变，前端 `pnpm gen:permissions` 输入不变。Controller 权限特性声明在本上下文的 `Api` 程序集上（权限码字面量或本上下文 `Contracts/Permissions` 常量），授权过滤器/策略实现由 `Identity` 提供并在 L3 注册为框架 Filter/Policy，各上下文 `Api` 不反向依赖 `Identity.Infrastructure`；`PermissionCatalogTests` 反射扫描宿主全部已注册 `ApplicationPart` 的 Controller 收集权限码，无跨上下文权限常量程序集耦合。
- **DI 覆盖与聚合规则**：
  - 单实现端口覆盖 Null 兜底：必须 `RemoveAll<T>() + Add...` 或唯一 `Replace`，**禁止靠 `TryAdd` 注册先后顺序赌覆盖**。
  - 多实现集合端口（`IEnumerable<T>`，如 `IAiToolActionExecutor`、`ITranslationProvider`、`IAiAgentPublishRule`、`IAiToolSource`）：由各上下文/模块用 `TryAddEnumerable` 注册，聚合方注入 `IEnumerable<T>`；缺失某实现自然表现为集合为空或对应键未注册，**不给必需业务依赖写 `= null` 默认可空参数**（如 `DocumentToolActionExecutor` 去掉可空 `IDocumentDraftWriter?`，改为直接依赖本上下文文档草稿端口，Documents 未装配时该 `ToolKey` 不在执行器字典中，由 Handler 既有"该提案类型的执行器未启用"分支返回可读错误）。
  - 可选横切能力提供显式 Null 实现（如禁用 MQ 时由 L3 显式注册 `NullIntegrationEventTransport`）。
  - 跨 L1 边界实现的端口必须 `public`；生命周期遵循 `INotificationPublisher` Scoped、`IConnectionSwappedHandler` Singleton、单例禁止注入 Scoped（`HostCompositionGuard`）。

## 5. 接口契约与 OpenAPI 兼容

- 前端通过 HTTP/OpenAPI 基线与后端交互。`frontend/scripts/check-api-drift.mjs` 把前端静态请求端点（HTTP method + path）与 `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json` 比对；`gen-permissions.mjs` 读取固定路径的 `permissions.baseline.json`。
- **锁定位置**：`MudAdmin.ContractTests` 工程名与 `backend/tests/MudAdmin.ContractTests/Baselines/` 目录在全部迁移阶段保持不变，禁止移动/改名，以保护前端门禁硬编码路径。
- OpenAPI 6 分组（`auth`/`system`/`resource`/`workflow`/`document`/`tool`）由 `OpenApiGroupExtensions` **按路由前缀映射**，与 Controller 所在程序集无关；只要路由不变，6 分组并集等于全量 `v1` 的门禁继续通过，`ContractTests` 发现 Controller 的方式改为读取宿主的显式 `ApplicationPart` 程序集清单（而非只扫 `MudAdmin.Api` 本程序集）。
- DTO C# 类名语义化（去 `Bo`/`Vo`）会改变 OpenAPI schema 组件名（`components.schemas` 键名）：对外 JSON 字段名、路由、HTTP 状态码语义、权限码必须保持不变（用 `[JsonPropertyName]` 或既有命名策略锁定字段名）；组件名 diff 逐 Phase 生成基线 diff 由人工审查后提交，**禁止未经 diff 审查直接跑 `-UpdateBaseline`**。

## 门禁

- `BuildingBlocksBoundaryArchitectureTests`：L0 五个程序集不得引用任何 `Contexts.*`、`SharedInfra.*`、FreeSql、Quartz、AspNetCore.Mvc；包白名单精确相等。
- `ContextDependencyGraphArchitectureTests`：`Contracts` 不得引用 `Domain`/`Application`/`Infrastructure`、不得含 FreeSql；跨上下文 `Contracts` 引用图无环且命中白名单；跨上下文类型引用扫描确保 L2 只触达对方 `.Contracts` 命名空间/程序集。
- 迁移期间权限目录、种子菜单 `I18nKey` 与前端语言包同步（`MenuI18nSeedArchitectureTests`）规则全部保留。

## 关联

- ADR-0001（上下文四层+Contracts 结构）、ADR-0002（CQRS 消息与事务）、ADR-0004（持久化与种子数据访问）、ADR-0005（权限/OpenAPI/契约测试细节）。
