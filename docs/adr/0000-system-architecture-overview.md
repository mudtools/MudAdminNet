# ADR-0000：系统整体架构总览（目标形态与归属映射）

- 状态：Accepted
- 日期：2026-12-24
- 定位：**顶层总纲**。给出 2.0 后端的完整目标架构——程序集地图、分层与依赖、上下文集、共享平台适配器、运行/部署视图、数据流、依赖规则矩阵，以及 1.0 → 2.0 完整归属映射。ADR-0001~0007 是各专题的展开细则，总纲矩阵与专题细则保持同一口径。

---

## 一、全景分层（L0~L3）

```mermaid
graph TD
    H["L3 宿主 Hosts（Api / JobWorker / AiWorker / Worker / AppHost）：按矩阵引用上下文与 L1，组合根装配"] --> L2
    H --> L1
    H --> HC["L3 共享组合库 Hosting（MudAdmin.Hosting）与安装包 Install（MudAdmin.Install）"]
    HC --> L1
    HC --> L0
    L2["L2 八个限界上下文（各含 Domain / Contracts / Application / Infrastructure / Api，按需 Jobs）"] --> L0
    L2 -. "跨上下文唯一允许引用对方 Contracts（DAG 无环）" .-> L2
    L1["L1 十四个共享适配器（MudAdmin.SharedInfra.*，含共享持久化引擎 Persistence.FreeSql 与统一出站 HTTP）"] --> L0
    L0["L0 BuildingBlocks（SharedKernel / Cqrs / Persistence.Abstractions / Messaging.Abstractions / Platform.Abstractions）"]
```

依赖硬规则：
- **L0** 只依赖 BCL 与最小纯抽象包（`Mediator.Abstractions` 等）；L0 内部引用白名单：`Cqrs`→`SharedKernel`；`Persistence.Abstractions`→`SharedKernel`；`Messaging.Abstractions`→`SharedKernel`；`Platform.Abstractions`→`SharedKernel`；`SharedKernel` 不依赖其余 4 个 L0 项目（无环）。L0 禁止引用 L1/L2/L3 与 FreeSql/Quartz/MVC。
- **L1** 只依赖 L0（外加自身技术 NuGet，如 Redis 驱动、FreeSql 包、Quartz 包、OpenAI 包），**禁止引用 `Contexts.*`、`Hosts.*` 以及任何其他 L1 项目**（跨 L1 协作一律在 L3 用 L0 端口注入组合）。唯一例外：`Persistence.FreeSql` 不引用 `Seeding`，而是直接实现 L0 的 `ISeedDataAccess`，`Seeding` 引擎也只调 L0 接口，因此二者互不引用。
- **L2** 只依赖 L0 和本上下文各层（及白名单内其他上下文的 `.Contracts`）；**任何层都禁止 `ProjectReference` L1**；跨上下文禁止引用对方非 `Contracts` 程序集，禁止直写他上下文表。
- **L3** `Hosting` 组合库引用 L0+L1，不引用任何 `Contexts.*`；`Install` 包引用 L0 与所需 L1 引擎/配置能力，不引用上下文程序集（种子贡献者由 L3 宿主通过 DI `IEnumerable<IInstallSeedContributor>` 传入）。各宿主进程按能力矩阵引用 L0、所需 L1、所需上下文（Worker 不引用任何 `.Api`）。

## 二、目录与程序集地图

完整树见 [ADR-0001](./0001-modular-monolith-context-layering.md)「根目录与命名」一节。要点：

- 生产根 `backend/src/{BuildingBlocks,SharedInfrastructure,Contexts,Hosts}`（继承 `backend/Directory.Build.props` 与 CPM），测试根 `backend/tests/`。
- 上下文固定模板 5 个项目：`MudAdmin.Contexts.{C}.{Domain|Contracts|Application|Infrastructure|Api}`，有业务定时任务再加 `MudAdmin.Contexts.{C}.Jobs`（5 或 6 个项目/上下文）。`AssemblyName` == `RootNamespace` == csproj 文件名（去 `.csproj`）。
- L1 14 个项目：程序集统一 `MudAdmin.SharedInfra.{Adapter}`（`DocumentProcessing.Ocr` 等带点名称保持后缀一致）；含统一出站 HTTP 适配器 `Http.Outbound`，全解决方案只有它引用 `Microsoft.Extensions.Http`/`Microsoft.Extensions.Http.Resilience`。
- L3 宿主：`MudAdmin.Api`、`MudAdmin.JobWorker`、`MudAdmin.AiWorker`、`MudAdmin.Worker`、`MudAdmin.AppHost`（1.0 `MudAdmin.AIWorker` 统一更名 `MudAdmin.AiWorker`，csproj/AssemblyName/RootNamespace 同名）；另有共享组合库 `MudAdmin.Hosting` 与安装包 `MudAdmin.Install`（放 `src/Hosts/` 下，逻辑层位 L3）。

## 三、上下文集与协作（L2）

| 上下文 | 核心聚合/职责 | 对外集成事件（定义于本上下文 `Contracts/IntegrationEvents/`，示例） | 主要消费方 |
|---|---|---|---|
| Identity | 用户/角色/权限/菜单/会话/认证/客户端/社交登录 + 部门/岗位/组织树 + 资源授权 | `UserDisabledIntegrationEvent`、`UserRoleChangedIntegrationEvent`、`DeptChangedIntegrationEvent` | 会话刷新、缓存清理、审计、审批路由读模型 |
| Platform | 字典/参数/编号/通知业务/日志/敏感词/代码生成/OSS 配置与文件元数据/调度 `SysJob`/`SysJobLog` 业务 | `DictChangedIntegrationEvent`、`ConfigChangedIntegrationEvent`、`JobConfigChangedIntegrationEvent` | 各上下文缓存刷新、调度刷新 |
| Workflow | 流程定义/实例/任务/表单/委托/触发器 | `ProcessStartedIntegrationEvent`、`TaskCompletedIntegrationEvent` | AiOrchestration（审批节点完成回调）、通知 |
| Documents | 文档/分类/标签/授权/分享/回收站/上传队列 | `DocumentPurgedIntegrationEvent`、`DocumentImportedIntegrationEvent` | AiKnowledge 索引清理/重建 |
| AiGovernance | Agent/版本/引用/模型/Prompt/技能/MCP/数据源/工具授权与提案/配额策略分配与内核/用量 | `AgentPublishedIntegrationEvent`、`SkillVersionPublishedIntegrationEvent`、`ModelChangedIntegrationEvent`、`QuotaPolicyChangedIntegrationEvent` | AiConversation、AiOrchestration（清缓存/刷新运行时或会话额度状态） |
| AiConversation | 会话/轮次/压缩/记忆/反馈/推荐/用户 AI 偏好/上下文用量估算 | `QuotaExceededIntegrationEvent`、`FeedbackRecordedIntegrationEvent` | AiGovernance（用量/治理）、通知 |
| AiOrchestration | DSL 引擎/节点/Eval/Replay/Checkpoint/AgentTemplate/AgentRun 自动运行/工具目录运行时 | `AgentRunCompletedIntegrationEvent`、`AgentRunFailedIntegrationEvent` | 通知、审计、AiConversation（若订阅） |
| AiKnowledge | 知识库/索引/检索同步查询/向量同步/分块/ACL | `IndexRequestedIntegrationEvent`、`IndexCompletedIntegrationEvent` | 状态查询、通知、AiOrchestration 编排状态同步 |

**跨上下文协作三通道**（不允许其他私下通道）：
1. **同步查询与即时命令**：发送定义在**提供方 `Contracts`** 的 Mediator Command/Query（进程内 `ISender`；宿主 `AddMediator` 的 `options.Assemblies` 必须以编译期 `typeof(...)` 常量同时包含处理方 `Application` 与相关 `Contracts` 程序集标记，规则见 ADR-0003 §1 / ADR-0005）；或注入 L0 技术 SPI（如 AI 工具 SPI `IAiToolSource`/`IAiToolActionExecutor` 定义在 `MudAdmin.Platform.Abstractions.AiTooling`）及提供方 `Contracts` 中定义的 `public` SPI 接口。跨上下文读数据**只允许**走提供方 `Contracts` 的批量查询（入参为 ID 集合/过滤条件，返回纯 DTO 字典或列表，由提供方内部应用 DataScope 与权限），或本地由集成事件维护的只读投影副本；**禁止**跨上下文 Join、子查询他上下文表或依赖其他上下文的数据库视图。当前 UoW 活动时，经 Scoped `IFreeSql` 执行的 `IQuery` 复用同一连接与事务（read-your-own-writes），**绝不另开连接**。
2. **异步副作用/缓存失效/最终一致反应**：发布方 `Contracts` 中的集成事件经 L0 发布端口在**当前事务提交前写入 Outbox**，提交后由 `OutboxDispatcher` 进程内立即派发（消费者经 Inbox 幂等），外部订阅经 `IIntegrationEventTransport` 由 Outbox/Relay 传输；业务 Handler 不直接调用传输接口。Outbox 事件类型持久化为稳定逻辑键 `{Context}.{EventName}.v{SchemaVersion}`（非 CLR 程序集限定名），消费者标识为显式 `[InboxHandler("...")]` 稳定键，二者跨程序集搬家/改名不变（细节见 ADR-0004 §2）。
3. **聚合自包含**：禁止跨上下文直写他表，跨上下文聚合 ID 引用允许（存对方主键值，不加跨上下文外键联表写耦合）；上下文内部 `...Event` 领域事件只在本上下文消费，可通过本上下文消费者转换为集成事件发布。资源授权与 DataScope 跨上下文判定一律经 `Identity.Contracts` 的批量授权 Query/SPI（单资源批量判定 + 列表过滤）或 L0 `IDataScopeRuleProvider` 端口完成，禁止各上下文自行拼装他上下文权限表规则。

## 四、共享平台适配器（L1）

14 个适配器完整能力矩阵、来源文件清点与端口对应见 [ADR-0006](./0006-cross-cutting-and-platform-adapters.md) 与 [ADR-0007](./0007-ai-subsystem-migration.md)。核心原则：**被 ≥2 上下文/宿主实际使用、单一职责、无业务聚合语义、只依赖 L0**。特别地，L1 `Persistence.FreeSql` 是**全局唯一进程级根 `IFreeSql` 与 UoW 引擎**，所有上下文的 `Infrastructure` 共享它注入的 Scoped `IFreeSql`，保证跨上下文同步调用与 Outbox 在同一事务内原子提交；L1 `Http.Outbound` 是**全解决方案唯一出站 HTTP 入口**，统一套用 `OutboundPolicyGuard`、超时/重试/熔断策略与响应体上限，L2 一律注入 L0 `IOutboundHttpClient`，禁止自建 `HttpClient`/`IHttpClientFactory`/白名单。

## 五、运行时 / 部署视图

保持多宿主切片，装配收敛为「`Add{Context}Application()` + `Add{Context}Infrastructure()` + `Add{Context}Api()`（仅 Web 宿主）/`Add{Context}Jobs()` + L1 `AddXxx()` 矩阵」。

**常驻核心上下文集 `Core` = `Identity` + `Platform` + `AiGovernance`**：所有运行宿主（`Api`/`JobWorker`/`AiWorker`/`Worker`）固定装配其 `Domain/Contracts/Application/Infrastructure`。任何被宿主内代码跨上下文同步调用的提供方上下文，必须同时装配其 `Application`（Handler）与 `Infrastructure`（仓储/Reader 实现）。

| 宿主 | 引用的上下文（`Domain/Contracts/Application/Infrastructure`） | L1 / 重资源装配要点 | Mediator / 调度 / Outbox |
|---|---|---|---|
| `MudAdmin.Api` | `Core` + `Workflow` + `Documents` + `AiConversation` + `AiOrchestration` + `AiKnowledge`（全部 8 个上下文）+ 各上下文 `.Api` | 默认不引 `DocumentProcessing.Ocr` 与 OCR 模型包；装配 `Persistence.FreeSql`、`Caching.Redis`、`Messaging`、`Storage`、`Http.Outbound`、`Integration`、`Notifications`、`Translation`、`Ai.Providers`、`Ai.Tooling`、`Scheduling.Quartz`（ManageOnly）；轻量 `AddDocumentProcessing()` 注册 Disabled OCR 端口 | `options.Assemblies` 编译期 `typeof` 列出 8 个上下文 `Application` 与 `Contracts` 标记；`Outbox:Relay:Mode=Primary`（默认开启 Relay）；Quartz `ManageOnly`；OpenAPI 6 分组按路由前缀 |
| `MudAdmin.JobWorker` | `Core` + `SchedulingSlices:Job` 声明上下文的 `Application/Infrastructure/Jobs`（默认切片 = `Platform` 及声明了 Job 的上下文） | 按任务装 `Storage`/`DocumentProcessing`（轻量）+ Disabled OCR；不装在线对话模型栈（除非任务声明） | `options.Assemblies` = `Core` + 切片上下文的 `Application`+`Contracts`（编译期字面量，与切片配置一致）；`Outbox:Relay:Mode=Disabled` |
| `MudAdmin.AiWorker` | `Core` + `Workflow` + `AiOrchestration` + `AiKnowledge`（`Application/Infrastructure`，后两者另含 `Jobs`）；`AiConversation` 仅在声明对话后台任务切片时加入 | 装 `Persistence.FreeSql`、`Http.Outbound`、`DocumentProcessing` + 显式启用时 `DocumentProcessing.Ocr`、`Ai.Providers`、`Ai.Tooling` | 只注册本切片 Handler（`AiAgentRunExecutor` 等后台执行器只注册在 Worker/AiWorker 切片）；`Outbox:Relay:Mode=Disabled`（`Failover` 可接管） |
| `MudAdmin.Worker` | `JobWorker` 切片上下文 ∪ `AiWorker` 上下文集合（去重） | 同两宿主并集；进程内跑两套隔离 Quartz（`mudadmin`/`mudadmin-ai`），共享同一根业务 `IFreeSql`/UoW，各自独立 Scheduler 与表前缀 | 每个调度器独立子作用域/程序集清单，避免 Handler 串台；`Outbox:Relay:Mode` 默认 `Disabled`，可配置 `Failover` |
| `MudAdmin.AppHost` | 不引用业务上下文 | 仅 Aspire 编排依赖声明 | 无 |

> `MudAdmin.Hosting` 提供公共中间件/序列化/可观测/配置自检组合函数；`MudAdmin.Install` 仅由 `Api`（及安装测试）引用。`ConfigConsistencyValidator` 放 `MudAdmin.Hosting`，所有宿主启动期运行。

**宿主裁剪四条硬规则**：
1. **Mediator 程序集闭包**：每个宿主 `options.Assemblies`（编译期 `typeof` 常量，见 ADR-0005）必须精确等于宿主所引上下文的 `Application` + `Contracts` 程序集标记集合（`Core` 永远在内；不列 `Jobs`/`Api`/`Domain`/`Infrastructure`）。
2. **同步调用提供方闭包**：凡宿主内某 Handler/Job/后台执行器发起跨上下文 `ISender` 调用，或注入提供方 `Contracts` SPI，提供方上下文的 `Application` 与 `Infrastructure` 及该提供方的传递闭包都必须在该宿主 csproj 引用内（例如 `AiOrchestration` 的审批节点发 `Workflow.Contracts.StartProcessCommand`，因此 `AiWorker`/`Worker` 必须同时装配 `Workflow` 的 `Application/Infrastructure`）。`HostClosureArchitectureTests` 扫描源码 `ISender.Send` 目标消息与 SPI 注入关系计算传递闭包，断言 `csproj 引用 ⊇ 闭包` 且 `MediatorAssemblyMarkers` 精确等于宿主引用的 `Application`+`Contracts` 集合；新增跨上下文调用同次补宿主引用与标记。
3. **Profile 只裁剪可选项，不裁剪闭包**：`Deployment:Profile` 只允许裁剪上下文 `.Api`、`.Jobs`、L1 可选适配器与重资源（`DocumentProcessing.Ocr`、`Ai.Providers`）；`Core` 与闭包必需的 `Application/Infrastructure` 永不裁剪。
4. **Optional 端口显式 Disabled + Outbox 消费者覆盖**：未装配的可选能力由轻量 `AddDocumentProcessing()` 注册显式 Disabled `IDocumentOcrEngine`/`IDocumentLayoutAnalyzer`（调用抛可读业务异常），`AddDocumentProcessingOcr()` 用 `RemoveAll+Add` 覆盖真实实现；禁止靠可空构造参数或 `= null` 默认值。`Outbox:Relay:Mode` 只允许部署清单中至少一个宿主为 `Primary`（启动期校验 + `OutboxRelayCoverageArchitectureTests` 断言每种集成/领域事件类型至少存在一个启用 Relay 的宿主注册了消费者）；本进程无消费者时 `OutboxDispatcher` 保持 `Pending` 交 Relay 兜底，多 Relay 副本经租约互斥。

## 六、数据流

- **命令流**：`Controller(Api) → ICommand → Logging → Validation → Compensation → Transaction(默认) → CommandHandler(Application) → Aggregate(Domain) → Repository(Infrastructure，Scoped IFreeSql 加入当前 UoW，AggregateEvents.MarkSaved) → 根 Commit 前 Outbox 同事务写入（稳定 EventType 键） → Commit → 提交后立即派发(CancellationToken.None) / 启用 Relay 的宿主（默认 Api，可配置 Failover）租约重试 → Inbox 幂等消费（`{HandlerId}:{EventId}`）+ 外部 IIntegrationEventTransport`。
- **查询流**：`Controller → IQuery → QueryHandler(Application，无 ORM，注入 I{UseCase}Reader) → {UseCase}Reader(Infrastructure，Scoped IFreeSql / 封装只读 Dapper SQL) → DTO`（不开新事务；在写事务内复用当前连接）。
- **事件流**：上下文内 `...Event`（`AggregateEvents` → Outbox）→ 上下文内 Handler；跨上下文集成事件（`Contracts`）→ 事务内 Outbox → 进程内 Inbox 消费 + 外部传输。
- **实时流**：SSE 端点（Platform.Api 消息推送端点）经 L0 `IPushSessionManager` → L1 `Messaging`（Redis Pub/Sub + 会话广播实现，Singleton + HostedService 由 L3 装配，满足 `IConnectionSwappedHandler` Singleton 规则）。
- **AI 流**：AiConversation/AiOrchestration 经 L0 `IAiModelRegistry`/`IVectorStore`/`IEmbeddingProvider`/`IGuardedAiFunctionFactory` 等调用 L1 `Ai.Providers`/`Ai.Tooling`，经对方 `Contracts` 调用知识检索/治理配额，经 `Workflow.Contracts` 与 `Workflow` 交互（ADR-0007）。

## 七、依赖规则矩阵（即 ArchTests 断言来源）

| 依赖方 ↓ \ 被依赖方 → | L0 BuildingBlocks | L1 `SharedInfra.*` | L2 本上下文内层 | L2 其他上下文 | L3 `Hosting` / `Install` | L3 宿主进程项目 |
|---|---|---|---|---|---|---|
| L0 BuildingBlocks | ✓（仅限 §一 白名单 DAG） | ✗ | ✗ | ✗ | ✗ | ✗ |
| L1 `SharedInfra.*` | ✓（仅 L0） | ✗（L1 项目间互不 ProjectReference） | ✗ | ✗ | ✗ | ✗ |
| L2 `Domain` | ✓（仅 `SharedKernel`） | ✗ | ✓（仅 `Domain`） | ✗ | ✗ | ✗ |
| L2 `Contracts` | ✓ | ✗ | ✓（仅 `Contracts`） | ✓（仅对方 `.Contracts`，DAG 白名单无环） | ✗ | ✗ |
| L2 `Application` | ✓ | ✗ | ✓（`Domain`+`Contracts`+`Application`） | ✓（**仅对方 `.Contracts`**） | ✗ | ✗ |
| L2 `Infrastructure` | ✓ | ✗ | ✓（`Domain`+`Contracts`+`Application`） | ✓（仅对方 `.Contracts`，通常不需要） | ✗ | ✗ |
| L2 `Api` | ✓ | ✗ | ✓（`Application`+`Contracts`） | ✓（仅对方 `.Contracts`，通常只用本上下文） | ✗ | ✗ |
| L2 `Jobs` | ✓ | ✗ | ✓（`Application`+`Contracts`） | ✓（仅对方 `.Contracts`，优先只用本上下文） | ✗ | ✗ |
| L3 `Hosting` 组合库 | ✓ | ✓（按需要） | ✗ | ✗（禁止引 `Contexts.*`） | ✓（`Hosting` 内自洽） | ✗ |
| L3 `Install` 包 | ✓ | ✓（`Seeding` 等所需引擎） | ✗ | ✗（种子贡献者经 DI 注入） | ✓（可引 `Hosting`） | ✗ |
| L3 各宿主进程 | ✓ | ✓（按矩阵裁剪） | ✓（按 §五 矩阵，Worker 禁引 `.Api`） | 同左（宿主视角统一按矩阵） | ✓（`Install` 仅 Api） | ✗（宿主间不互相 ProjectReference，`Worker` 可复用 `Hosting` 组合方法） |

外部 NuGet（逐层白名单，由 `LayerPackageArchitectureTests` 对每项目 csproj 精确相等断言，新增须改白名单常量并评审；明细表见 ADR-0003 §2.1）：L0 仅 BCL + 逐项目登记的最小纯抽象包；L1 各自技术包（每适配器显式登记：Redis/FreeSql/Quartz/OpenAI/S3/Sdcb OCR/Http.Resilience 等），**跨 L1 共享的客户端类型只能经 L3 注册同一单例**；L2 `Domain`/`Contracts` 零直接第三方包（仅经 L0 传递）；L2 `Application` 只允许 `Mediator.Abstractions`、`FluentValidation`、`Microsoft.Extensions.DependencyInjection.Abstractions`、`Microsoft.Extensions.Logging.Abstractions`、`Microsoft.Extensions.Options`、`Microsoft.Extensions.AI.Abstractions`；L2 `Infrastructure` 在 Application 白名单基础上只额外允许 FreeSql（或 Dapper）与**按上下文登记的少量专属技术包**（当前仅 `Identity.Infrastructure`：`BCrypt.Net-Next`、`System.IdentityModel.Tokens.Jwt`、`Microsoft.IdentityModel.Tokens`、`SkiaSharp`（验证码绘图）），**全 L2 禁止 `Microsoft.Extensions.Http`、`Microsoft.Extensions.Http.Resilience`、`Microsoft.EntityFrameworkCore`、`Npgsql`、`SkiaSharp`（Identity 除外）与 `Microsoft.Extensions.AI` 实现包**；所有 L2 出站 HTTP/WAF/模型调用分别经 L0 `IOutboundHttpClient`、`IWebSearchProvider`、`IChatModelClient` 等端口。L2 `Api` 只允许 `Microsoft.AspNetCore.App` FrameworkReference；L2 `Jobs` 不引 Quartz（Quartz 仅在 L1 `Scheduling.Quartz`，任务基类与 `[JobExecutor]` 契约在 L0，见 ADR-0006 §3.2）；HTTP MVC 只允许在 `Api` 与 `Hosts` 项目。

---

## 八、1.0 → 2.0 归属映射

| 1.0 程序集 / 目录 / 能力 | 2.0 归宿 | 处理方式与说明 |
|---|---|---|
| `SharedKernel`（`framework/MudAdmin.SharedKernel`） | L0 `backend/src/BuildingBlocks/SharedKernel/MudAdmin.SharedKernel.csproj` | **Phase 0 原地 `git mv` 保留 AssemblyName 与现有命名空间**（类型标识不变、无双份同名类型），同步改 slnx 与全部 ProjectReference 路径；Phase 1 按目录去业务：`Constants`(17)、`Options`(30) 业务项→各上下文或对应 L1 适配器 Options；`Numbering`→`Platform` 上下文；`Excel`(6) 实现→L1 `DocumentProcessing`（L0 只留接口）；`Web`/`Security` 中标记特性（`[CalendarDate]`/`[Sensitive]`/`[Translation]`/`[SkipInbox]` 等）留 L0，MVC/HttpContext 相关实现→L3 `Hosting`/宿主；`Attributes`(7)、`Domain`(22 基类，含 `AggregateEvents`/`AggregateEventRegistry`/`IAggregateRoot`/`IDomainEvent`)、`Exceptions`(10 纯技术基类，业务异常随上下文)、`Utils`(9 纯通用部分) 审查后留 L0；纯技术/安全 `OutboundPolicyGuard` 放 L0 `Platform.Abstractions` |
| `Api.Contracts`（213 文件，含 `Ai` 62、`Documents` 33） | 拆散：各上下文 `Contracts` + `Application/Features` Request/Response + L0 端口 + `Messaging.Abstractions` | API DTO→用例目录并改语义名；跨上下文 Command/Query→提供方 `Contracts`；集成事件→发布方 `Contracts/IntegrationEvents`；技术端口→L0；权限码常量按 ADR-0003 §4；Phase 3 删除空壳 `Api.Contracts.csproj` |
| `Domain`（`System` 与 `Tool`：`GenTable` 2 文件等） | `Identity.Domain` / `Platform.Domain`（`Tool`/`GenTable` 归 `Platform.Domain` 代码生成域） | 按 8 上下文归属迁入（AI 部分见 ADR-0007） |
| `Application`（`System` 151 及其他非 AI） | `Identity.Application` / `Platform.Application`（含 `Features/Generator` 代码生成） | 首次迁移当步完成 `Features/{UseCase}` 切片与读端口拆分；`Application/Tool/Templates/GenTemplates.cs` 模板重写为 2.0 四层 + Features + 读端口 + `MudAdmin.*` 命名，配套 `GenCompileSmoke` 同步升级。其余目录明确归属：`Application/Auth`(7)→`Identity.Application`；`Application/Monitor`(9)→`Platform.Application`；`Application/System/Ports`(43) 按所有者拆入各上下文 `Application/Ports`（AI 相关 `ISysAi*Repository`/`IAiAgent*`→AI 四上下文；`ISysDept/Post/User/Role/Menu/Client/Social/Dict/Config/BusinessApp/BillRule/SensitiveTerm/Message/Notice/Log/Job/Oss*`→Identity 或 Platform；`IMcpServerProbe`/`IOssProviderResolver`/`IOssStorageProvider` 合并进 L0 `IMcpProbePort`/`IObjectStorage` 端口）；`Application/Install/{IInstallService,IModuleSeedService,IDemoDataService}`→ L3 `MudAdmin.Install`（`IInstallService`）与 L1 `Seeding`（后 2 个由 `ModuleSeedService`/`DemoDataService` 同程序集实现，宿主级 Controller 经公开接口调用） |
| `Infrastructure.Abstractions`（19 文件） | 拆入 L0 `Persistence.Abstractions` / `Messaging.Abstractions` / `Platform.Abstractions` 与 L1 引擎/Identity 上下文；**Phase 1 一次性切换引用并删除旧定义，不保留同名双份接口**（过渡程序集壳只在未被替换的旧引用清空前存在） | 逐项落点：`Persistence/EntityMappingAbstractions.cs`（`IEntityMappingContributor`/`IEntityMappingContext`/`IEntityMappingBuilder<T>`/`IEntityPropertyBuilder`，ORM 无关）→ L0 `Persistence.Abstractions`；`Persistence/ITransactionState.cs`→ L0 `Persistence.Abstractions`（实现 `FreeSqlTransactionState` 在 L1 引擎）；`Persistence/DataPermission/*` 中 `ISelect<T>` 扩展→ L1 引擎，纯 `Expression` 组合辅助（`PredicateCombinator` 等）→ L0 `Persistence.Abstractions`；`ReadModels/OrderByMapper.cs`→ L1 引擎；`ResourceAuthorization/ResourceGrant.cs` 与 `Security/ResourceAccessContextFactory.cs`→ **`Identity` 上下文**（`ResourceGrant` 实体/映射/`ResourceGrantService` 与 `Identity.Infrastructure`；`IResourceAccessContextFactory` 对跨上下文暴露为 `Identity.Contracts` 只读授权判定 Query/SPI，Documents/Workflow/AiKnowledge 不直读实体）；`Scheduling/MudAdminJob.cs` 去 Quartz 化后与 `StaticSharding.cs` 及 `[JobExecutor]`/`IJobRetryPolicy`/`IJobLogWriter`/`JobRunContext`/`JobExecutionResult` 契约→ L0 `Platform.Abstractions.Scheduling`（Quartz `IJob` 适配器在 L1 `Scheduling.Quartz`，见 ADR-0006 §3.2）；`Text/TokenCounter.cs`→ L1 `Ai.Tooling`（作为 `ITokenCounter` 唯一实现的一部分，L2 分块经 L0 `ITokenCounter` 调用，不再直调静态类）；`Translation/{TranslationProviderBase,IdLookupTranslationProvider,TranslationIds,TranslationCacheOptions}.cs`→ L0 `Platform.Abstractions`；剥离 csproj 上 FreeSql/Quartz/`Microsoft.ML.Tokenizers` 包依赖 |
| `Persistence.FreeSql`（仓储 + `ReadModels` + UoW/Outbox/Inbox + `FreeSqlConfigurator`） | 拆两半：①引擎→L1 `MudAdmin.SharedInfra.Persistence.FreeSql`；②业务仓储与各业务 `QueryHandler`/`Reader`→各上下文 `Infrastructure` 与 `Application` | 引擎含单根 `IFreeSql`、`UnitOfWorkManager`、Scoped `IFreeSql` 代理、`FreeSqlUnitOfWork`（含 rollback-only 改造）、Outbox/Inbox 实体与映射、`DomainEventOutboxWriter`/`OutboxDispatcher`/`DomainEventOutboxRelay`/`OutboxCleaner`/`EventInbox`/`IdempotentNotificationPublisher`、`FreeSqlEntityMappingContext`（实现 L0 `IEntityMappingContext`，聚合各上下文 `IEntityMappingContributor`）、DataScope/`ApplyDataPermissionAsync` 扩展、`OrderByMapper`、`FreeSqlTransactionState`（实现 L0 `ITransactionState`）、`ISchemaProvisioner` 实现、`FreeSqlSeedDataAccess`（从 `Seeding` 迁入）；**`AggregateEventRegistry`/`AggregateEvents` 属 L0 `SharedKernel.Domain`，引擎只消费不复制**；上下文仓储/读实现注入 Scoped `IFreeSql`（**仓储不构造注入 `IUnitOfWork`**，沿用 `TransactionArchitectureTests`），QueryHandler 本体在 `Application` |
| `Caching.Redis`（14 文件） | L1 `MudAdmin.SharedInfra.Caching.Redis` | 实现 L0 `ICache`/`IAtomicScript`（Lua 原子脚本，支撑配额预扣）/`IDistributedLock`/`IRateLimiter`；连接热替换 `IConnectionSwappedHandler` 保持 Singleton；Pub/Sub 广播部分若在此则拆到 `Messaging`（L1 间不互引，Redis 连接复用经 L3 共享 `IConnectionMultiplexer` 单例注册） |
| `Documents`（`framework/MudAdmin.Documents`，约 95 文件） | 拆两半：轻量 `DocumentProcessing` + 重量 `DocumentProcessing.Ocr`（均 L1） | 文本/PDF/Excel/打印/远程文件解析→`DocumentProcessing`（L0 端口）；OCR/版面/表格与 `Sdcb.SimdPaddleOCR` + 9 个 `Models.*` 包及 Skia 原生运行时→`DocumentProcessing.Ocr`；csproj 物理隔离，ArchTest 保证 Api 默认依赖图不含 `DocumentProcessing.Ocr`；轻量 `AddDocumentProcessing()` 须为 OCR 端口注册显式 Disabled 实现（调用抛可读业务异常），`AddDocumentProcessingOcr()` 用 `RemoveAll+Add` 覆盖（ADR-0006 §3.1） |
| `Identity`（框架适配器 `MudAdmin.Identity` + 宿主 `Captcha/`） | `Identity.Application`/`Identity.Infrastructure`（认证策略、令牌、会话业务、客户端策略缓存失效、资源授权、验证码）+ L0/纯原语 | BCrypt、JWT 签名包放 `Identity.Infrastructure`（按白名单登记：`BCrypt.Net-Next`、`System.IdentityModel.Tokens.Jwt`、`Microsoft.IdentityModel.Tokens`）；验证码绘图（`SkiaSharp`，原宿主 `Captcha/CaptchaGenerator.cs`）→ `Identity.Infrastructure`，经 `Identity.Application/Ports/ICaptchaGenerator` 暴露，`Identity.Api` 只留 Controller；JWT/令牌签名配置 Options 放 `Identity.Application`/L3 配置绑定；`ResourceGrant`/`ResourceGrantService`/`EntityMappings.ResourceGrant`/`ResourceAccessContextFactory`（原 `Infrastructure.Abstractions`、`Persistence.FreeSql`）→ `Identity.Infrastructure`，跨上下文授权判定经 `Identity.Contracts` 批量只读 Query/SPI（`IResourceAccessEvaluator` 单资源批量判定 + `GetAuthorizedResourceIdsQuery` 列表过滤）；`SysClientPolicyChangedNotificationHandler` → `Identity.Application`；社交 OAuth 出站经 L0 `IOutboundHttpClient` |
| `Domain/AI`（26 实体） | 按 ADR-0007 精确分到 `AiGovernance.Domain`（含 `Agent*Ref` 引用实体与治理实体）、`AiConversation.Domain`（含 `UserPreference`）、`AiOrchestration.Domain`（含 `AgentRun`） | 实体归属唯一，无跨上下文重复实体 |
| `Application/Ai`（60，含 `Usage` 与 `Automation`）与 `Application/System/Ai*`（48） | `AiGovernance.Application` / `AiConversation.Application` / `AiOrchestration.Application` | 含配额命令、工具提案 CAS 命令、技能包发布、`Automation`（`AiAgentRun` 命令）归 AiOrchestration 等，明细见 ADR-0007 §5.1 |
| `Api.Contracts/Ai`（62） | 四个 AI 上下文 `Contracts`（跨上下文部分）+ `Application/Features`（本地 API DTO）+ L0 技术端口 | 技术端口签名去业务 VO 化 |
| `framework/MudAdmin.AI`（113 文件） | 拆到 L1 `Ai.Providers`、`Ai.Tooling`、`DocumentProcessing` 与 4 个 AI 上下文的 `Application`/`Infrastructure` | 逐文件夹/文件映射见 ADR-0007 §5.2（含根 4 文件与 `Tools` 34 文件全表）；`GlobalUsings.cs` 随拆分消亡；`AddMudAdminAi` 拆解为各 L1 `AddAiProviders()`/`AddAiTooling()` 与各上下文 `Add{Context}...()` |
| `modules/AiOrchestration`（81 文件） | `AiOrchestration`（Domain/Application/Infrastructure/Api/Jobs + Contracts） | `Api`→`AiOrchestration.Api`，`Core` 拆 Domain/Application/Infrastructure，业务任务→`Jobs` |
| `modules/AIKnowledge`（174 文件） | `AiKnowledge` 上下文 + 向量库客户端后端归 L1 `Ai.Providers` | 上下文业务与索引/检索/同步编排归 `AiKnowledge`；Qdrant/PgVector/BuiltIn 向量存储客户端统一迁入 L1 `Ai.Providers` 实现 L0 `IVectorStore` |
| `Platform`（框架 `MudAdmin.Platform`，32 文件） | L1 `Integration`（MQTT/IP）+ L1 `Notifications`（纯发送器）+ L1 `Translation`（调度器）+ **`Platform` 上下文 `Application`**（`OperLogNotificationHandler`、`LoginInfoNotificationHandler` 日志类业务通知消费者，以及 OSS/配置业务查询） | 业务通知消费者不留 L1；`NullIntegrationEventTransport` 归 L1 `Messaging`（L3 在 MQ 关闭时注册）；`SysClientPolicyChangedNotificationHandler` 归 **`Identity.Application`**（处理 `SysClient` 事件并失效客户端策略缓存，Platform 需要的用户/操作人信息一律取事件载荷或日志快照列，不跨上下文实时查 Identity 表） |
| `Platform.Scheduling`（框架 57 文件 + `Ai/` 3 文件 + `Application/Ai/SchedulingToolActionExecutors.cs`） | 引擎→L1 `Scheduling.Quartz`；业务 `SysJob`/`SysJobLog` CRUD/监控查询、调度业务 `[JobExecutor]` 执行实现（`IJobLogWriter` 实现在 `Platform.Infrastructure`）、`Platform.Scheduling/Ai` 的 `SchedulingAiToolService`/`SchedulingToolSource` 与 4 个调度 `IAiToolActionExecutor`→**`Platform` 上下文（Application/Infrastructure/Jobs）** | `Scheduling.Quartz` 的 `QuartzSchemaInitializer` 通过 L0 `ISchemaProvisioner`（L1 引擎实现）执行 DDL，自身零 FreeSql；**Quartz 解耦**：原 `Infrastructure.Abstractions/Scheduling/MudAdminJob`（`Quartz.IJob` 派生）拆为 L0 `Platform.Abstractions.Scheduling` 的 Quartz-free 任务基类/`JobRunContext`/`[JobExecutor]`/`IJobRetryPolicy`/`IJobLogWriter` 契约 + L1 `Scheduling.Quartz` 的 `QuartzJobAdapter : IJob`（把 `JobDataMap`/`IJobExecutionContext` 映射为 L0 `JobRunContext` 并驱动重试/终态落库），使 L2 `Jobs` 不引用 Quartz/L1 即可声明业务执行器；`SchedulingSlices` 配置与 `SchedulingConfigArchitectureTests` 同步校验真实 Jobs 类实现 L0 任务契约 |
| `Platform.Storage`（9 文件） | 本地/S3 存储客户端实现→L1 `Storage`；`SysOssConfig`/`SysClientOss` 业务实体、仓储、上传记录与业务查询→`Platform` 上下文 | `IObjectStorage` 端口在 L0；业务 `StoredFileReader`/OSS 配置读取归属 Platform，AiKnowledge 需要的知识文件元数据查询走 Platform.Contracts 或自身记录 + `IObjectStorage` |
| `Hosting` | L3 `MudAdmin.Hosting`（放 `src/Hosts/Hosting/`，逻辑层 L3） | 放 `ConfigConsistencyValidator` 及规则、`AddMudAdminObservability`/Serilog 装配（`TelemetryNames` 常量在 L0 `SharedKernel.Diagnostics`）、`MudAdminJsonOptions`、公共 Web 组合与管道顺序、全部宿主级中间件/过滤器/OpenAPI 分组/异常映射/翻译与敏感词序列化管线（原 `hosts/MudAdmin.Api` 61 个非 Controller 文件按 §九归属）、公共 DI 守卫扩展；依赖业务能力只经 L0 端口（`IPermissionChecker`/`IClientPolicyProvider`/`ISensitiveTermFilter`/`IOperLogDispatcher`/`IInstallStateProvider` 等），**不引用 `Contexts.*`** |
| `Seeding`（19 文件） | 引擎→L1 `MudAdmin.SharedInfra.Seeding`；`FreeSqlSeedDataAccess`→L1 `Persistence.FreeSql`；种子声明→各上下文 `Infrastructure/Seeding/` | 种子契约 `IInstallSeedContributor`、`SeedBundle`/`MenuSeed`/`DictTypeSeed` 与 `ISeedDataAccess` 放 L0 `Persistence.Abstractions`；`Seeding` 零 `using FreeSql`、零 `Contexts.*` 引用，L3 通过 DI 收集 `IEnumerable<IInstallSeedContributor>`；保留 `InstallSeedIdRanges` ID 段、`Demo` 标记、运行期 `RunDemoData=false` 永不复活已删演示数据。**模块启用判定**：原 `InstallSeedCatalog.IsModuleEnabled` 按程序集名 `MudAdmin.Modules.{Name}` 匹配改为按**上下文程序集前缀 `MudAdmin.Contexts.{Context}.*` 已加载 + 配置 `Modules:{Name}:Enabled`** 判定；`ModuleSeedService`/`DemoDataService` 接口与实现归 L1 `Seeding`，模块代码（DB 中已存的模块业务编码，如 `demo`、`workflow`、`doc`）保持不变，2.0 上下文名与模块编码映射表 `ContextModuleMap` 固定在 `Seeding` 内；`ModuleSeedService` 通过 L3 注入的 `IEnumerable<IInstallSeedContributor>` 与模块启用判定执行，不再反射扫描 `Modules.*` 程序集 |
| `Install`（47 文件） | **L3 安装向导包 `MudAdmin.Install`**（放 `src/Hosts/Install/`，**不属于 L1**） | 仅 `MudAdmin.Api` 与安装相关测试引用（对齐 `InstallSeedingBoundaryTests`）；`InstallSpecNormalizer.cs`/`InstallConfigPublisher.cs` 移动后同步更新 `ConfigConsumptionArchitectureTests.RawReadWhitelist` 相对路径白名单（仍限原 4 文件） |
| `modules/Workflow` | `Workflow` 上下文（Domain/Contracts/Application/Infrastructure/Api/Jobs） | 模块内 `Ai/` 工作流业务工具归 `Workflow.Application`；对外暴露审批命令/事件契约在 `Workflow.Contracts` |
| `modules/DocumentLibrary` | `Documents` 上下文（Domain/Contracts/Application/Infrastructure/Api/Jobs） | 文档业务与文档 AI 工具（`DocumentToolSource` 权限门+ACL、`propose_document` 执行器）归 `Documents.Application` |
| `modules/Demo` | 删除，不作为独立上下文迁入 2.0 | Phase 2a 随 Identity/Platform 迁移同步移除 `Demo` 代码、菜单/权限与种子贡献者，并从 `MudAdmin.slnx` 与模块测试工程移除；演示数据标记 `Demo` 保留给 Identity 样板种子；新扩展模块模板统一为 `MudAdmin.Contexts.{Name}` 五/六项目模板（`GenTemplates` 已改写） |
| `hosts/MudAdmin.Api` 中 46 个 `*Controller.cs` 与 Web 横切 | 业务 Controller → 所属上下文 `.Api`；宿主级中间件顺序、`Authentication/` 宿主适配、全局 Filter/OpenApi `OpenApiGroupExtensions`/健康检查/MCP HTTP 映射 → L3 `MudAdmin.Api` 与 `MudAdmin.Hosting` | 路由、HTTP 方法、权限码不变；SSE `/resource/message`（`SseController`）归 `Platform.Api`，`IPushSessionManager` 实现在 L1 `Messaging`；每个 `.Api` 暴露标记程序集，宿主用统一 `ContextApiMarkers` 同时注册 `ApplicationPart` 和 Mediator 扫描源（Controller 本身不注册 Mediator Handler）。**宿主级 Controller 白名单**（仅 4 个，依赖 L3/L1 宿主级服务，保留在 L3 `MudAdmin.Api/Controllers`，由 ArchTest 精确断言不多不少）：`InstallController`（`IInstallService`→L3 `Install`）、`ModuleSeedController`（`IModuleSeedService`/`IDemoDataService`→L1 `Seeding`）、`SysAboutController`（`IHostEnvironment`）、`ResourceAccessCatalogController`（`IResourceAccessCatalog`→L3 `Hosting`）；其余 42 个按归属迁各上下文 `.Api`（Auth/Captcha/System 用户角色菜单部门岗位客户端社交配置字典通知日志敏感词业务应用编号等→Identity/Platform，Monitor 监控/缓存/任务日志→Platform，Resource/OSS→Platform，Tool/Gen→Platform，Workflow→Workflow，Push/SSE→Platform，AI 12 个→按 ADR-0007 §5.3 分属四个 AI 上下文）；迁移台账须逐文件记录 46 个 Controller 的归属与去重核销。**非 Controller 的 61 个源文件**（`Ai/`、`Authentication/`、`Captcha/`、`Composition/`、`Context/`、`Filters/`、`Helpers/`、`Middleware/`、`OpenApi/`、`OperLog/`、`Pipeline/`、`Push/`、`Serialization/`）逐文件归属见 §九 |
| 5 个宿主（`hosts/*`） | 迁至 `backend/src/Hosts/MudAdmin.{Api,JobWorker,AiWorker,Worker,AppHost}/`；1.0 `MudAdmin.AIWorker` 统一更名 `MudAdmin.AiWorker`（csproj/AssemblyName/RootNamespace 同名，同步 `AppHost` 引用、`Dockerfile`、CI 矩阵与脚本） | `AddMediator(options => options.Assemblies = [typeof(XxxApplicationMarker), typeof(XxxContractsMarker), ...])` **必须写成编译期 `typeof` 常量字面量**（Mediator 3.0.2 源生成器编译期解析，不可传静态数组/变量）；另提供 `public static readonly Type[] MediatorAssemblyMarkers` 只供测试/架构门禁反射与源码解析结果比对，`ApiApplicationParts` 数组供 MVC 与 `PermissionCatalogTests` 共用（ADR-0005）。宿主引用集合与装配矩阵必须满足 §五 闭包规则 |
| 出站 HTTP 能力（社交 OAuth、Workflow 连接器/Webhook、远程文件抓取、Web 搜索） | L1 `Http.Outbound`（新增第 14 个适配器）实现 L0 `Platform.Abstractions` 的 `IOutboundHttpClient`（`SendAsync`，入参/出参为纯技术 DTO）与 `IOutboundHttpMessageHandlerFactory`；`OutboundPolicyGuard` 保留在 L0 | 全解决方案只有 `Http.Outbound` 引用 `Microsoft.Extensions.Http`/`Microsoft.Extensions.Http.Resilience` 并创建 `HttpClient`/`IHttpClientFactory`；L2 一律注入 L0 `IOutboundHttpClient`，L1 适配器需 SDK 自带 HttpClient 时从 `IOutboundHttpMessageHandlerFactory` 取预配置 handler；默认启用 SSRF 白名单+公网校验、超时、重试/熔断、响应体大小上限、禁止跨域重定向；L2 源码禁止 `new HttpClient`/`IHttpClientFactory` |
| 一次性数据迁移与回填脚本 | `db/migrations/2.0/*.sql` + `backend/tools/DataMigration` 运行器 | `db/` 下除 `db/quartz/` 与 `db/migrations/2.0/` 外禁止 SQL；迁移脚本幂等、带编号/前置备份/验证语句，由运行器按序执行并记入 `sys_migration_history`；作为 `SeedDataArchitectureTests` 的精确路径例外登记；Phase 4 表结构调整必须走此目录 |
| 配置治理（`config.manifest.json`）与 `tools`/`db/quartz` | `backend/config.manifest.json` 留原位；`db/quartz` 仍是唯一允许 SQL 的目录；`tools/SeedDiff`/`SeedSmoke`/`GenCompileSmoke` 保留并更新路径解析 | `ConfigManifestArchitectureTests` 叶子键双向校验、`ConfigConsistencyValidator` 分级自检保留；新增配置节必须新增 Options 类，禁止裸读（白名单同步更新路径） |
| 测试（9 个测试 csproj、749 个测试 `.cs` 文件，`UnitTests` 379 文件） | 见 ADR-0005 §4 | 按上下文测试工程 + 跨领域测试工程迁移；`ContractTests` 工程名与 `Baselines/` 路径不动；`TestSuiteManifestArchitectureTests` 更新 |

---

## 九、`MudAdmin.Api` 非 Controller 文件归属（61 文件全表）

| 文件（原 `hosts/MudAdmin.Api/` 下） | 2.0 归宿 | 说明 |
|---|---|---|
| `Ai/AiToolHandlers.cs`、`Ai/AiToolRegistration.cs` | `AiOrchestration.Application` | 工具处理与注册，引用 L0 `Platform.Abstractions.AiTooling`（工具 SPI），不引其他上下文 |
| `Ai/McpEndpoint.cs`、`Ai/McpSessionStore.cs`、`Ai/McpToolsetFactory.cs` | `AiOrchestration.Api`（HTTP 映射扩展 `MapMcpEndpoints()`）/ `AiOrchestration.Application`（会话与工具集装配） | 宿主只调用 `AiOrchestration.Api` 暴露的映射扩展 |
| `Ai/Automation/AiAgentRunEngine.cs`、`Ai/Automation/AiAgentRuntime.cs` | `AiOrchestration.Application` | 自动运行引擎只注册在 Worker/AiWorker 切片（由 `AiOrchestration.Jobs` 或宿主切片触发），Api 不注册 |
| `Authentication/AuthenticationExtensions.cs` | `Identity.Api`（`AddIdentityAuthentication()` 扩展） | 宿主 `Program.cs` 只调用扩展；L3 `Hosting` 不引 `Contexts.*` |
| `Captcha/CaptchaExtensions.cs` | `Identity.Api` | 注册验证码端口实现 |
| `Captcha/CaptchaGenerator.cs` | `Identity.Infrastructure`（`SkiaSharp` 白名单包，实现 `Identity.Application/Ports/ICaptchaGenerator`） | 图像生成属 Identity 基础设施能力 |
| `Composition/ApiCompositionExtensions.cs` | L3 `MudAdmin.Api` | 按 §五 矩阵重写 |
| `Composition/WebInfrastructureExtensions.cs` | L3 `MudAdmin.Hosting` | 公共 Web 组合与管道顺序 |
| `Context/HttpClientInfoAccessor.cs` | L3 `MudAdmin.Hosting` | L0 `ICurrentUserContext` 的 HTTP 实现 |
| `Filters/ExceptionResponseMapper.cs`、`Filters/GlobalExceptionHandler.cs`、`Filters/PermissionAuthorizationFilter.cs`、`Filters/RequireAiToolActionPermissionAttribute.cs`、`Filters/ResultFilters.cs` | L3 `MudAdmin.Hosting`；`RequireAiToolActionPermissionAttribute` 标记类 → L0 `Platform.Abstractions.AiTooling` | `ExceptionResponseMapper` 增加 `TransactionAbortedException`/`ConcurrentUowUsageException` 映射（ADR-0002 §7）；权限过滤经 L0 `IPermissionChecker`/`IAiToolActionPermissionChecker` 端口调用（实现于 `Identity.Infrastructure`/`AiGovernance.Infrastructure`，宿主注册） |
| `Helpers/EndpointMetadata.cs`、`HostEnvironmentExtensions.cs`、`OpenApi/OpenApiGroupExtensions.cs`、`Pipeline/ClientCheckOptions.cs`、`Pipeline/LanguageHeaderRequestCultureProvider.cs`、`Pipeline/WebPipelineExtensions.cs` | L3 `MudAdmin.Hosting`（`HostEnvironmentExtensions` 中仅安装使用的部分随 `MudAdmin.Install`） | 中间件顺序与 6 分组规则由 `OpenApiGroupExtensions` 统一 |
| `Middleware/AccessLogMiddleware.cs`、`CurrentUserScopeMiddleware.cs`、`InstallGateMiddleware.cs`、`XssMiddleware.cs` | L3 `MudAdmin.Hosting` | 安装门禁经 L0 `IInstallStateProvider`（`MudAdmin.Install` 实现）判断 |
| `Middleware/ApiCryptoMiddleware.cs`、`ClientIdCheckMiddleware.cs`、`ClientPolicyMatcher.cs`、`RateLimitMiddleware.cs`、`RepeatSubmitMiddleware.cs`、`OperLogMiddleware.cs` | L3 `MudAdmin.Hosting` | 缓存/限流/客户端策略/操作日志派发经 L0 端口 `ICache`/`IRateLimiter`/`IClientPolicyProvider`/`IOperLogDispatcher` 注入，Hosting 不引上下文 |
| `Middleware/SensitiveTermMiddleware.cs`、`SensitiveTermRequestRewriter.cs`、`SensitiveTermResponseRewriter.cs`、`Serialization/SensitiveTerms/*`（6 文件） | 中间件与 JSON 重写器 → L3 `MudAdmin.Hosting`；敏感词规则/缓存/匹配服务 → `Platform.Application`/`Platform.Infrastructure`，经 L0 `ISensitiveTermFilter` 端口暴露 | 词库业务数据归 Platform，不写进 L3 |
| `OperLog/IOperLogDispatcher.cs`、`OperLogDispatchService.cs`、`OperLogDispatcher.cs` | 接口 → L0 `Platform.Abstractions`；实现与落库 → `Platform.Application`/`Platform.Infrastructure` | 中间件只经 L0 端口派发 |
| `Push/LoginWelcomeNotifier.cs`、`Push/PushOptions.cs` | 登录欢迎通知业务 → `Platform.Application`；`PushOptions` → L1 `Messaging` Options | 业务通知消费者不进 L1 |
| `Push/SseClient.cs`、`Push/SseEndpointAttribute.cs`、`Push/SseSessionManager.cs` | `SseSessionManager` → L1 `Messaging`（实现 L0 `IPushSessionManager`，Singleton + HostedService）；`SseClient`/`SseEndpointAttribute` → `Platform.Api` 的 SSE 端点 | 端点 `/resource/message` 归 `Platform.Api` |
| `Serialization/Json/DateTimeFormatConverter.cs`、`Serialization/Json/MudAdminJsonOptions.cs`、`Serialization/Json/SensitiveConverter.cs`、`Serialization/SensitiveMasker.cs`、`Serialization/SerializationExtensions.cs`、`Serialization/TranslationResultFilter.cs`、`Serialization/Translation/TranslationMetrics.cs`、`Serialization/Translation/TranslationWalker.cs` | L3 `MudAdmin.Hosting`；`TranslationMetrics` 指标名 → L0 `SharedKernel.Diagnostics.TelemetryNames` | 翻译管线只调 L0 `ITranslationService`，不持 `IFreeSql` |
| `GlobalUsings.cs` | 删除不迁移 | 各程序集显式 `using` |
| `Program.cs` | L3 `MudAdmin.Api/Program.cs` | 按 §五 矩阵重写，保留中间件顺序与端点映射（含健康检查、MCP 映射调用、OpenAPI 分组） |

## 十、工程资产迁移清单（构建·容器·脚本·CI·运维）

| 资产 | 迁移动作与阶段 |
|---|---|
| `backend/hosts/*/Dockerfile`、`.dockerignore` | 随宿主迁至 `backend/src/Hosts/MudAdmin.{Api,JobWorker,AiWorker,Worker}/`；`publish` 路径改为 `src/Hosts/...`；OCR 原生依赖（Skia/ONNX 模型）只保留在启用 OCR 的 Worker 镜像；`THIRD-PARTY-NOTICES` 同步新增包（`Http.Outbound`/`SkiaSharp`/`BCrypt`/`Jwt` 等）（Phase 2 起随宿主迁移同步，Phase 5 收口） |
| `.github/workflows/{backend-gate,frontend-gate,nightly,docker-images}.yml` | paths 过滤纳入 `backend/src/**`；`docker-images` matrix 的 Dockerfile 上下文与项目路径改为 `src/Hosts/...`；`nightly` 仍覆盖 net10.0/net11.0 与覆盖率/注释报告（Phase 0 先改 workflow 兼容新旧路径，Phase 5 删除旧路径条目） |
| `backend/publish.ps1`、`run.ps1`、`run.workers.ps1`、`hosts/MudAdmin.AppHost/MudAdmin.AppHost.csproj` | 项目路径/`ProjectReference`/`DOTNET_PROJECT` 表全部改为 `src/Hosts/...`；`AIWorker` 名称统一为 `AiWorker`（Phase 0 随 SharedKernel 移动同次修 `ProjectReference`；宿主搬迁在 Phase 2/2.x 完成，期间两套路径并存但不得新增旧路径引用） |
| `appsettings.Shared.json` 的 `Link` 相对深度、`ip2region_v4.xdb` 的 `Content CopyToOutput`、`launchSettings.json` | 宿主从 `hosts/MudAdmin.*` 变为 `src/Hosts/MudAdmin.*` 后重算相对层数；`ConfigManifestArchitectureTests` 校验 `Link` 可解析；`ConfigConsumptionArchitectureTests` 扫描路径列表加入 `src/Hosts/*/appsettings*.json` |
| `backend/tools/{gate,contract-gate,coverage-report}.ps1`、`tools/coverage-thresholds.json`、`tools/test-coverage-map.json` | `coverage-report.ps1` 去掉 `framework/` 前缀特判，改为按 `test-coverage-map.json` 映射 1.0 源文件 → 2.0 程序集；`gate.ps1` 自动发现逻辑不变；`contract-gate.ps1` 同步新门禁工程名（Phase 2 首批 Controller 迁移前完成） |
| `backend/tools/{SeedDiff,SeedSmoke,GenCompileSmoke}`、`SeedData`/`Config` 门禁 | 改为从宿主 L3 Composition 收集 `IInstallSeedContributor`/`IEntityMappingContributor`；`GenCompileSmoke` 生成并编译 `MudAdmin.Contexts.{Name}` 五/六项目模板；`SeedDataArchitectureTests` 放行 `db/migrations/2.0/*.sql` 精确路径 |
| `backend/Directory.Build.props`、`Directory.Packages.props` | CPM 补登新增包版本（`Microsoft.Extensions.Http.Resilience`、`Microsoft.Extensions.AI.Abstractions`、`SkiaSharp` 等）；`MediatorEnableSourceGenerator` 默认仍为 `false`（仅 Hosts 与测试工程开启）；TFM 保持 `net10.0;net11.0` |
| `backend/MudAdmin.slnx` | 按 `src/{BuildingBlocks,SharedInfrastructure,Contexts,Hosts}`、`tests/` 重组解决方案文件夹；Phase 0 先加新工程，旧工程随迁移逐个移除 |
| `docs/` 部署运维手册与告警/仪表盘配置 | 日志 Category 命名空间、镜像名、新指标与死信/积压处置 runbook 与代码同 PR 更新（§十一-7） |

## 十一、兼容性与数据迁移（2.0 切换前后必须成立）

1. **Outbox 事件类型标识**：Outbox 行保存稳定逻辑键 `EventType`（形如 `identity.user.disabled.v1`，由事件类型上的 `[EventType("...")]` 显式声明，缺省由 `{Context}.{EventName}.v{SchemaVersion}` 生成）+ `Payload`（纯 JSON）+ `SchemaVersion` + `EventId`；不再写 `AssemblyQualifiedName`。引擎反序列化按逻辑键查注册表；未注册键进入 `DeadLetter`（带原因、不无限重试）；1.0 遗留行由 `LegacyEventTypeAliases`（引擎内只读映射文件）解析，每个上下文切换前必须用 `tools/OutboxDrain` 断言受影响事件类型 `Pending=0`，切换后无法映射的遗留行转死信并告警。
2. **Inbox 幂等键**：键 = `{HandlerId}:{EventId}`；每个通知消费者必须显式标注 `[InboxHandler("stable.id")]`（全局唯一，ArchTest 扫描校验），Handler 搬家/改名不改键。1.0 以 `Handler.FullName` 写入的 Inbox 行在配置 `Inbox:LegacyHandlerAliasUntil`（默认切换后 30 天）内按别名表命中，过期后删除别名；禁止继续用类型全名生成键。
3. **调度执行器名称**：`[JobExecutor("stableName")]` 名称显式声明为常量（各上下文 `JobExecutorNames`），`sys_job` 中已有执行器名（如 `aiAgentRun`）保持不变；改名必须在 `JobExecutorAliases` 登记别名且保留原名称解析；ArchTest 断言名称全局唯一、所有种子/现有 `sys_job` 名称可解析、禁止由类名推导。
4. **Quartz 广播 `JobDataMap`**：跨版本统一为带版本信封（`v`+`payload`），`QuartzJobAdapter` 缺省 `v` 时按 1.0 键读取；未知键记录 Warning 并跳过；契约测试覆盖新旧两种映射。
5. **HTTP 契约兼容**：路由、方法、权限码、对外 JSON 字段名与 `R` 结构不变；Controller 搬家导致的 `operationId` 变化记入 `openapi-operationid-map.json` 并经 diff 审查；黄金报文快照覆盖每个迁移 Controller（不只抽检）。
6. **认证与密钥**：JWT 签发/校验配置（issuer/audience/key/过期）随 `Identity` 迁移，算法与绑定不变以保证在途令牌有效；`EncryptionOptions`、安装密钥、验证码存储 Key 前缀保持不变；ApiCrypto/限流/防重提交中间件跨宿主行为一致（中间件走 `Hosting`，状态走 L0 端口）。
7. **可观测与告警**：日志 Category 变为 `MudAdmin.Contexts.*`/`MudAdmin.SharedInfra.*` 后，日志采集过滤、告警规则、仪表盘与 `docs/` 运维手册同 PR 更新；新增指标统一登记 `TelemetryNames`：`Outbox.Pending`、`Outbox.DeadLetter`、`Outbox.OldestPendingAgeSeconds`、`Outbox.RelayLease`、`Transaction.Aborted`、`Uow.ConcurrentUsage`、`DocumentProcessing.Ocr.Disabled`；运维 runbook 新增「Disabled OCR 调用」「事务中止/并发 UoW 误用」「Outbox 死信人工重放 `tools/OutboxReplay`」处置；告警阈值基线：Pending > 100 持续 5 分钟 Warn、最老 Pending > 10 分钟 Error、DeadLetter > 0 立即告警。

## 十二、与各 ADR 的关系

| 本文专题 | 展开 ADR |
|---|---|
| 上下文分层 + 目录命名 + 纵向切片 | [ADR-0001](./0001-modular-monolith-context-layering.md) |
| CQRS 分层 + 读端口 + 默认事务/补偿/rollback-only | [ADR-0002](./0002-cqrs-layering-and-transaction.md) |
| 契约归属 + Contracts DAG + L0 五项目边界 + 包白名单 | [ADR-0003](./0003-contract-ownership-and-building-blocks.md) |
| FreeSql 隔离 + 共享持久化引擎 + Outbox/Inbox 兼容 | [ADR-0004](./0004-persistence-freesql-isolation.md) |
| 门禁重写 + 豁免棘轮 + 测试验证方案 | [ADR-0005](./0005-architecture-gates-rewrite.md) |
| 横切能力 + L1/L3 适配器与组合库归属 | [ADR-0006](./0006-cross-cutting-and-platform-adapters.md) |
| AI 子系统上下文与共享适配器逐文件拆分 | [ADR-0007](./0007-ai-subsystem-migration.md) |
| Phase 0 可执行任务 | [phase-0-task-list](./phase-0-task-list.md) |

## 十三、演进路径与阶段门禁（与 README §五 一致）

`Phase 0 定基与 Identity 样板` → `Phase 1 L0 去业务 + L1 共享持久化引擎落地并让 1.0 宿主切换回归 + UoW rollback-only 修复` → `Phase 2a Identity/Platform 非 AI 核心 + 非 AI L1 适配器（含 Http.Outbound）` → `Phase 2b Workflow/Documents` → `Phase 2.x AI 专项七步拆分` → `Phase 3 事务标记清理与过渡空壳删除` → `Phase 4 聚合边界与领域事件增强、映射/种子零非预期 Diff` → `Phase 5 宿主装配矩阵收口 + 门禁豁免清零并删机制 + 全量回归与 AGENTS 回写`。

每个阶段独立可构建、独立跑 `Category=Component` 测试、可经 git 标签回滚。每个 Phase 与 2a/2b/2.x 每步的**量化退出判据**（缺一不进下一阶段）：
- `dotnet build MudAdmin.slnx` 与 `gate.ps1` Fast（含离线 Component）本地全绿；受影响宿主的 `ValidateOnBuild`/`ValidateScopes` 组合测试全绿；`HostClosureArchitectureTests` 通过。
- 迁移前后测试用例净减少 `= 0`（逐条书面批准的合并除外）；迁出 Controller 的路由/方法/权限码 diff `= 0`；OpenAPI 仅允许 schema 组件名独立评审后的 diff。
- `MigrationExemptions.json` 条数不高于上一阶段且无过期/死豁免；`OutboxDrain` 在切换点 `Pending=0`（或已完成事件类型别名登记）。
- Fast 门禁墙钟耗时不超过阶段前基线的 1.25 倍，宿主冷启动与工作集不超过 1.2 倍（超阈值须在阶段说明中记录原因与处置）。
- 回滚：每个阶段末打 `v2-{phase}-done` 标签；回滚以整阶段合并提交 revert 为主，禁止依赖跨阶段数据脚本逆向，数据脚本须自带前向幂等与备份说明。

重构窗口内 **1.0 未迁移代码继续运行原有 ArchTests/ContractTests**，不整体暂停旧门禁；仅对**已被 2.0 新规则替代的具体规则条目**登记带过期 Phase 的定点豁免（详见 ADR-0005 §2）。
