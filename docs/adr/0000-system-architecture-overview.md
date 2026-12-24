# ADR-0000：系统整体架构总览（As-Is → To-Be）

- 状态：Accepted（评审修订版）
- 日期：2026-12-24
- 修订：2026-12-24（按架构评审结论统一修订）
- 定位：**顶层总纲**。本文给出 1.0 现状（As-Is）与 2.0 目标（To-Be）的完整系统架构全景——程序集地图、分层与依赖、运行/部署视图、数据流、上下文集、共享平台、依赖规则、以及 As-Is→To-Be 完整迁移映射。ADR-0001~0007 是本文各专题的展开细则；总纲矩阵与专题细则保持同一口径，如发现文字漂移，按 ADR 编号逐项对照修正而非以含糊优先级掩盖冲突。

---

## 第一部分：1.0 现状整体架构（As-Is）

### 1.1 程序集全景（`MudAdmin.slnx` 实测口径）

| 分类 | 数量 | 清单 |
|---|---|---|
| 宿主 Hosts | 5 | `MudAdmin.Api`、`MudAdmin.JobWorker`、`MudAdmin.AiWorker`、`MudAdmin.Worker`、`MudAdmin.AppHost` |
| 框架 Framework | 16（slnx 内） | 核心 5：`SharedKernel`/`Api.Contracts`/`Domain`/`Application`/`Infrastructure.Abstractions`；适配器 8：`Persistence.FreeSql`/`Caching.Redis`/`Documents`/`Identity`/`AI`/`Platform`/`Platform.Scheduling`/`Platform.Storage`；宿主与启动 3：`Hosting`/`Seeding`/`Install`（注：`framework/` 下另有仅含 `bin/obj` 残留的空目录 `MudAdmin.Infrastructure.Hosting`，无 csproj、不在 slnx，不计入） |
| 模块 Modules | 5 × 3 = 15 | `Demo`、`Workflow`、`DocumentLibrary`、`AIKnowledge`、`AiOrchestration`，每个含 `Api`/`Core`/`Jobs`（AIKnowledge 程序集名为 `MudAdmin.Modules.AiKnowledge.*`） |
| 测试 Tests | 9 | `ArchTests`/`ContractTests`/`UnitTests`/`IntegrationTests` + **5 个**模块测试（含 `MudAdmin.Modules.AiOrchestration.Tests`） |
| **合计** | **45 个 csproj** | 5 + 16 + 15 + 9 = 45（`TestKit` 等非测试工程若有另计，由 `TestSuiteManifestArchitectureTests` 精确核对） |

### 1.2 分层与依赖现状（实测 ProjectReference）

```mermaid
graph TD
    Api["MudAdmin.Api"] --> Modules["5 个模块的 Api/Core/Jobs"]
    Api --> Adapters["全部框架适配器"]
    Api --> Core["核心程序集"]
    PF["Persistence.FreeSql"] --> APP["Application"]
    PF --> DOM["Domain"]
    AI["MudAdmin.AI"] --> APP
    AI --> DOM
    P["Platform"] --> APP
    SCH["Platform.Scheduling"] --> APP
    STO["Platform.Storage"] --> APP
    PF --> DOM
    CR["Caching.Redis"] --> SK["SharedKernel"]
    CR --> CON["Api.Contracts"]
    HOST["Hosting"] --> PF
    HOST --> CR
    INST["Install"] --> Adapters
    MC["Module Core"] --> CON
    APP --> DOM
    APP --> CON
    DOM --> SK
    CON --> SK
```

**实测关键引用（As-Is）**：
- `Application → Domain, Api.Contracts, SharedKernel`；`Domain → SharedKernel`；`Api.Contracts → SharedKernel`；`Infrastructure.Abstractions → SharedKernel, Api.Contracts`（且 csproj 直接引 FreeSql/Quartz/Tokenizers 包）。
- `Persistence.FreeSql / AI / Platform / Platform.Scheduling / Platform.Storage → Domain, Application`（**适配器反依赖业务层**；`Caching.Redis` 是例外，只引用 `SharedKernel`/`Api.Contracts`，上图不做"适配器全部反依赖"的过度概括）。
- `Hosting → Persistence.FreeSql, Caching.Redis`（宿主共享层绑死具体适配器）。
- `Install → 几乎全部框架程序集`（超级组装者）；模块 `Core → Api.Contracts`（业务模块依赖 213 文件通用契约）；`MudAdmin.Api → 全部模块 Api/Core/Jobs`，并在自身工程内持有 46 个 `*Controller.cs`。

### 1.3 结构性缺陷（总览级，详见 README D1~D13）

| 位置 | 风险 | 决策（展开 ADR） |
|---|---|---|
| `Persistence.FreeSql`/`AI`/`Platform*` 的 csproj | 适配器反向依赖 `Application`/`Domain`，承载读模型与业务编排 | 读端口上移到 Application、FreeSql 实现落各上下文 `Infrastructure`；跨上下文通用技术能力抽 L0 端口 + L1 实现（ADR-0004/0006） |
| `Hosting` 的 csproj | 绑死具体持久化与缓存适配器 | 改为 L3 `MudAdmin.Hosting` 共享组合库（配置自检/可观测/序列化），可引 L0+L1，禁止引 `Contexts.*`（ADR-0006） |
| 模块 `*.Core` 与通用 `Api.Contracts` | 业务模块依赖 213 文件巨型契约，契约层无边界 | 每上下文自持 `Contracts` 项目 + 用例内 Request/Response DTO（ADR-0003） |
| `MudAdmin.Api` 的 csproj 与 Controllers | Web 宿主引用所有 Jobs、塞 46 个业务 Controller | Controller 迁入各上下文 `.Api`；Hosts 按能力矩阵引用上下文并裁剪 `Jobs`（ADR-0001/0006） |
| `Domain/System` + `Application/System` | 核心域寄生框架程序集，Dept/Post 与 User 强事务耦合 | 拆为 `Identity`（含 Dept/Post）与 `Platform` 两上下文（ADR-0001） |
| `MudAdmin.AI`（113）+ `Domain/AI` + `Application/Ai` | AI 横跨 8 处程序集、运行时与 Provider 混装 | 拆 4 个 AI 上下文 + `Ai.Providers`/`Ai.Tooling` L1 适配器（ADR-0007） |

### 1.4 运行时 / 部署视图（As-Is）

> 下图为按各宿主 csproj ProjectReference 与配置标注的依赖示意（外部中间件连接以代码实际配置为准的简化视图；`AiWorker` 未引用 `Platform` 项目，不再画 `AiWorker → MQTT/SMS` 直接引用边）。

```mermaid
graph LR
    subgraph EXT["外部依赖"]
        MySQL[("MySQL 8.4")] 
        Redis[("Redis 7.4")] 
        MQ[("RabbitMQ 4.1")]
        Qdrant[("向量库")] 
        OSS[("OSS S3/本地")] 
        MQTT[("MQTT")] 
        SMS["短信/邮件/APNs/FCM"]
    end
    subgraph PROC["进程"]
        ApiP["Api：HTTP/SSE/MCP，ManageOnly 镜像调度"]
        JobP["JobWorker：Quartz mudadmin / QRTZ_"]
        AiP["AiWorker：Quartz mudadmin-ai / QRTZ_AI_，重资源 OCR/向量"]
        WkP["Worker：合并双调度器"]
    end
    ApiP --> MySQL
    ApiP --> Redis
    ApiP --> MQ
    ApiP --> OSS
    JobP --> MySQL
    JobP --> Redis
    JobP --> MQ
    AiP --> MySQL
    AiP --> Redis
    AiP --> MQ
    AiP --> Qdrant
    AiP --> OSS
    WkP --> MySQL
    WkP --> Redis
    WkP --> MQ
    WkP --> Qdrant
    WkP --> OSS
    ApiP -. "经 Integration/Notifications 配置或扩展" .-> MQTT
    ApiP -. "经 Integration/Notifications 配置或扩展" .-> SMS
```

- **请求管道**（Api，26 步中间件）：配置自检 → Serilog → Exception → AccessLog → Https → CORS → Routing → ApiCrypto → Xss → Localization → Static → Auth → ClientId → Authorization → CurrentUser → RateLimit → RepeatSubmit → OperLog → SensitiveTerms → MapControllers → MCP → Health（具体注册顺序以 `Program.cs` 为准，迁移时原序保留在 L3 `Api` 组合根）。
- **CQRS 读写**：Controller → Mediator（Validation/Transaction 等行为 → Handler）；写走聚合+仓储+Outbox；读既有 `Persistence.FreeSql/ReadModels` 的 QueryHandler（方案 B），也有 Application 直用 FreeSql 的查询。
- **事件**：`AggregateEvents.MarkSaved` → UoW `Commit()` 前写 Outbox → 提交后 `CancellationToken.None` 立即派发 + Api 独占 Relay 租约重试 → Inbox 幂等消费；外部经 `IIntegrationEventTransport`（RabbitMQ/Null）。
- **推送/调度/AI**：SSE `/resource/message`（Redis Pub/Sub）；Quartz 双调度器 + 广播 + 心跳；AI 工具/编排/知识库/向量。

### 1.5 As-Is 一句话

**框架程序集里装业务、多数适配器反向依赖应用层、业务依赖巨型契约、核心域与 AI 子系统都不成模块**。

---

## 第二部分：2.0 目标整体形态（To-Be）

### 2.1 全景分层（L0~L3）

```mermaid
graph TD
    H["L3 宿主 Hosts（Api / JobWorker / AiWorker / Worker / AppHost）：按矩阵引用上下文与 L1，组合根装配"] --> L2
    H --> L1
    H --> HC["L3 共享组合库 Hosting（MudAdmin.Hosting）与安装包 Install（MudAdmin.Install）"]
    HC --> L1
    HC --> L0
    L2["L2 八个限界上下文（各含 Domain / Contracts / Application / Infrastructure / Api，按需 Jobs）"] --> L0
    L2 -. "跨上下文唯一允许引用对方 Contracts（DAG 无环）" .-> L2
    L1["L1 十三个共享适配器（MudAdmin.SharedInfra.*，含共享持久化引擎 Persistence.FreeSql）"] --> L0
    L0["L0 BuildingBlocks（SharedKernel / Cqrs / Persistence.Abstractions / Messaging.Abstractions / Platform.Abstractions）"]
```

依赖硬规则：
- **L0** 只依赖 BCL 与最小纯抽象包（`Mediator.Abstractions` 等）；L0 内部引用白名单：`Cqrs`→`SharedKernel`；`Persistence.Abstractions`→`SharedKernel`；`Messaging.Abstractions`→`SharedKernel`；`Platform.Abstractions`→`SharedKernel`；`SharedKernel` 不依赖其余 4 个 L0 项目（无环）。L0 禁止引用 L1/L2/L3 与 FreeSql/Quartz/MVC。
- **L1** 只依赖 L0（外加自身技术 NuGet，如 Redis 驱动、FreeSql 包、Quartz 包、OpenAI 包），**禁止引用 `Contexts.*`、`Hosts.*` 以及任何其他 L1 项目**（跨 L1 协作一律在 L3 用 L0 端口注入组合）。唯一细微说明：`Persistence.FreeSql` 不引用 `Seeding`，而是直接实现 L0 的 `ISeedDataAccess`，`Seeding` 引擎也只调 L0 接口，因此二者互不引用。
- **L2** 只依赖 L0 和本上下文各层（及白名单内其他上下文的 `.Contracts`）；**任何层都禁止 `ProjectReference` L1**；跨上下文禁止引用对方非 `Contracts` 程序集，禁止直写他上下文表。
- **L3** `Hosting` 组合库引用 L0+L1，不引用任何 `Contexts.*`；`Install` 包引用 L0 与所需 L1 引擎/配置能力，不引用上下文程序集（种子贡献者由 L3 宿主通过 DI `IEnumerable<IInstallSeedContributor>` 传入）。各宿主进程按能力矩阵引用 L0、所需 L1、所需上下文（Worker 不引用任何 `.Api`）。

### 2.2 完整目录与程序集地图（To-Be）

完整树见 [ADR-0001](./0001-modular-monolith-context-layering.md)「根目录与命名」一节。要点：

- 生产根 `backend/src/{BuildingBlocks,SharedInfrastructure,Contexts,Hosts}`（继承 `backend/Directory.Build.props` 与 CPM），测试根 `backend/tests/`。
- 上下文固定模板 5 个项目：`MudAdmin.Contexts.{C}.{Domain|Contracts|Application|Infrastructure|Api}`，有业务定时任务再加 `MudAdmin.Contexts.{C}.Jobs`（5 或 6 个项目/上下文）。`AssemblyName` == `RootNamespace` == csproj 文件名（去 `.csproj`）。
- L1 13 个项目：程序集统一 `MudAdmin.SharedInfra.{Adapter}`（`DocumentProcessing.Ocr` 等带点名称保持后缀一致）。
- L3 宿主：`MudAdmin.Api`、`MudAdmin.JobWorker`、`MudAdmin.AiWorker`、`MudAdmin.Worker`、`MudAdmin.AppHost` 名称不变；另有共享组合库 `MudAdmin.Hosting` 与安装包 `MudAdmin.Install`（放 `src/Hosts/` 下，逻辑层位 L3）。

### 2.3 上下文集与协作（L2）

| 上下文 | 核心聚合/职责 | 对外集成事件（定义于本上下文 `Contracts/IntegrationEvents/`，示例） | 主要消费方 |
|---|---|---|---|
| Identity | 用户/角色/权限/菜单/会话/认证/客户端/社交登录 + 部门/岗位/组织树 | `UserDisabledIntegrationEvent`、`UserRoleChangedIntegrationEvent`、`DeptChangedIntegrationEvent` | 会话刷新、缓存清理、审计、审批路由读模型 |
| Platform | 字典/参数/编号/通知业务/日志/敏感词/代码生成/OSS 配置与文件元数据/调度 `SysJob`/`SysJobLog` 业务 | `DictChangedIntegrationEvent`、`ConfigChangedIntegrationEvent`、`JobConfigChangedIntegrationEvent` | 各上下文缓存刷新、调度刷新 |
| Workflow | 流程定义/实例/任务/表单/委托/触发器 | `ProcessStartedIntegrationEvent`、`TaskCompletedIntegrationEvent` | AiOrchestration（审批节点完成回调）、通知 |
| Documents | 文档/分类/标签/授权/分享/回收站/上传队列 | `DocumentPurgedIntegrationEvent`、`DocumentImportedIntegrationEvent` | AiKnowledge 索引清理/重建 |
| AiGovernance | Agent/版本/引用/模型/Prompt/技能/MCP/数据源/工具授权与提案/配额策略分配与内核/用量 | `AgentPublishedIntegrationEvent`、`SkillVersionPublishedIntegrationEvent`、`ModelChangedIntegrationEvent`、`QuotaPolicyChangedIntegrationEvent` | AiConversation、AiOrchestration（清缓存/刷新运行时或会话额度状态） |
| AiConversation | 会话/轮次/压缩/记忆/反馈/推荐/用户 AI 偏好/上下文用量估算 | `QuotaExceededIntegrationEvent`、`FeedbackRecordedIntegrationEvent` | AiGovernance（用量/治理）、通知 |
| AiOrchestration | DSL 引擎/节点/Eval/Replay/Checkpoint/AgentTemplate/AgentRun 自动运行/工具目录运行时 | `AgentRunCompletedIntegrationEvent`、`AgentRunFailedIntegrationEvent` | 通知、审计、AiConversation（若订阅） |
| AiKnowledge | 知识库/索引/检索同步查询/向量同步/分块/ACL | `IndexRequestedIntegrationEvent`、`IndexCompletedIntegrationEvent` | 状态查询、通知、AiOrchestration 编排状态同步 |

**跨上下文协作三通道**（不允许其他私下通道）：
1. **同步查询与即时命令**：发送定义在**提供方 `Contracts`** 的 Mediator Command/Query（进程内 `ISender`；宿主 Mediator `options.Assemblies` 必须含提供方 `Application` 标记程序集）；或注入提供方 `Contracts` 中定义的 `public` SPI 接口（实现类在其他上下文或本上下文 `Infrastructure`/`Application`）。当前 UoW 活动时，经 Scoped `IFreeSql` 执行的 `IQuery` 复用同一连接与事务（read-your-own-writes），**绝不另开连接**。
2. **异步副作用/缓存失效/最终一致反应**：发布方 `Contracts` 中的集成事件经 L0 发布端口在**当前事务提交前写入 Outbox**，提交后由 `OutboxDispatcher` 进程内立即派发（消费者经 Inbox 幂等），外部订阅经 `IIntegrationEventTransport` 由 Outbox/Relay 传输；业务 Handler 不直接调用传输接口。
3. **聚合自包含**：禁止跨上下文直写他表，跨上下文聚合 ID 引用允许（存对方主键值，不加跨上下文外键联表写耦合）；上下文内部 `...Event` 领域事件只在本上下文消费，可通过本上下文消费者转换为集成事件发布。

### 2.4 共享平台适配器（L1）

13 个适配器完整能力矩阵、来源文件清点与端口对应见 [ADR-0006](./0006-cross-cutting-and-platform-adapters.md) 与 [ADR-0007](./0007-ai-subsystem-migration.md)。核心原则：**被 ≥2 上下文/宿主实际使用、单一职责、无业务聚合语义、只依赖 L0**。特别地，L1 `Persistence.FreeSql` 是**全局唯一进程级根 `IFreeSql` 与 UoW 引擎**，所有上下文的 `Infrastructure` 共享它注入的 Scoped `IFreeSql`，保证跨上下文同步调用与 Outbox 在同一事务内原子提交。

### 2.5 运行时 / 部署视图（To-Be）

保持多宿主切片，装配收敛为「`Add{Context}Application()` + `Add{Context}Infrastructure()`（上下文需要时）+ `Add{Context}Api()`（仅 Web 宿主）+ L1 `AddXxx()` 矩阵」：

| 宿主 | 引用的上下文项目 | L1 / 重资源装配要点 | Mediator / 调度 / Outbox |
|---|---|---|---|
| `MudAdmin.Api` | 按部署切片引用所需上下文 `Domain/Contracts/Application/Infrastructure/Api`（不引用 `Jobs` 除非切片声明） | 默认不引 `DocumentProcessing.Ocr` 与 OCR 模型包；装配 `Ai.Providers`（在线对话模型调用）、`Persistence.FreeSql`、Redis/MQ/Storage | `options.Assemblies` 显式含所引上下文 `Application` 标记；`DomainEventOutboxRelay` 唯一开启（租约）；Quartz ManageOnly 镜像（按 `Deployment:Profile`）；OpenAPI 6 分组按路由前缀 |
| `MudAdmin.JobWorker` | 引用调度切片 `SchedulingSlices:Job:Jobs` 指定的上下文 `Application/Infrastructure/Jobs` | 按任务需要装 Storage/DocumentProcessing（轻量）；不装在线对话重栈除非任务要求 | `options.Assemblies` 仅含本宿主 Handler 所在 `Application`（与 `SchedulingSlices` 配置一致）；不启 Outbox Relay（共享行由 Api Relay 兜底） |
| `MudAdmin.AiWorker` | 引用 AI 执行相关上下文 `AiOrchestration`/`AiKnowledge`（及依赖的 `Contracts`/需要的 `Application`）的 `Application/Infrastructure/Jobs` | 按需装 `DocumentProcessing` + 显式启用时装 `DocumentProcessing.Ocr`、`Ai.Providers`（模型/向量） | Quartz `mudadmin-ai`/`QRTZ_AI_`；只注册本切片 Handler（AiAgentRunExecutor 等 Worker 专属后台执行器按 1.0 语义留在对应 Worker/AiWorker 宿主） |
| `MudAdmin.Worker` | 合并 JobWorker 与 AiWorker 的切片上下文集合 | 进程内跑两套隔离调度器（`mudadmin` + `mudadmin-ai`），共享同一根业务 `IFreeSql`/UoW，Quartz 各自独立 Scheduler 实例与表前缀 | 两个调度器各用独立的 Mediator/JobFactory 容器子作用域或显式切片程序集清单，避免 Handler 串调度器；`SchedulingConfigArchitectureTests` 校验清单 |
| `MudAdmin.AppHost` | 不引用业务上下文（Aspire 编排） | 仅编排依赖声明 | 无 |

> `MudAdmin.Hosting` 提供公共中间件/序列化/可观测/配置自检组合函数；`MudAdmin.Install` 仅由 `Api`（及安装测试）引用。`ConfigConsistencyValidator` 放 `MudAdmin.Hosting`，所有宿主启动期运行。

### 2.6 数据流（To-Be）

- **命令流**：`Controller(Api) → ICommand → Logging → Validation → Compensation → Transaction(默认) → CommandHandler(Application) → Aggregate(Domain) → Repository(Infrastructure，Scoped IFreeSql 加入当前 UoW，AggregateEvents.MarkSaved) → 根 Commit 前 Outbox 同事务写入 → Commit → 提交后立即派发(CancellationToken.None) / Api 独占 Relay 租约重试 → Inbox 幂等消费 + 外部 IIntegrationEventTransport`。
- **查询流**：`Controller → IQuery → QueryHandler(Application，无 ORM，注入 I{UseCase}Reader) → {UseCase}Reader(Infrastructure，Scoped IFreeSql / 封装只读 Dapper SQL) → DTO`（不开新事务；在写事务内复用当前连接）。
- **事件流**：上下文内 `...Event`（`AggregateEvents` → Outbox）→ 上下文内 Handler；跨上下文集成事件（`Contracts`）→ 事务内 Outbox → 进程内 Inbox 消费 + 外部传输。
- **实时流**：SSE 端点（Platform.Api 消息推送端点）经 L0 `IPushSessionManager` → L1 `Messaging`（Redis Pub/Sub + 会话广播实现，Singleton + HostedService 由 L3 装配，满足 `IConnectionSwappedHandler` Singleton 规则）。
- **AI 流**：AiConversation/AiOrchestration 经 L0 `IAiModelRegistry`/`IVectorStore`/`IEmbeddingProvider`/`IGuardedAiFunctionFactory` 等调用 L1 `Ai.Providers`/`Ai.Tooling`，经对方 `Contracts` 调用知识检索/治理配额，经 `Workflow.Contracts` 与 `Workflow` 交互（ADR-0007）。

### 2.7 依赖规则矩阵（To-Be，即 ArchTests 断言来源）

| 依赖方 ↓ \ 被依赖方 → | L0 BuildingBlocks | L1 `SharedInfra.*` | L2 本上下文内层 | L2 其他上下文 | L3 `Hosting` / `Install` | L3 宿主进程项目 |
|---|---|---|---|---|---|---|
| L0 BuildingBlocks | ✓（仅限 §2.1 白名单 DAG） | ✗ | ✗ | ✗ | ✗ | ✗ |
| L1 `SharedInfra.*` | ✓（仅 L0） | ✗（L1 项目间互不 ProjectReference） | ✗ | ✗ | ✗ | ✗ |
| L2 `Domain` | ✓（仅 `SharedKernel`） | ✗ | ✓（仅 `Domain`） | ✗ | ✗ | ✗ |
| L2 `Contracts` | ✓ | ✗ | ✓（仅 `Contracts`） | ✓（仅对方 `.Contracts`，DAG 白名单无环） | ✗ | ✗ |
| L2 `Application` | ✓ | ✗ | ✓（`Domain`+`Contracts`+`Application`） | ✓（**仅对方 `.Contracts`**） | ✗ | ✗ |
| L2 `Infrastructure` | ✓ | ✗ | ✓（`Domain`+`Contracts`+`Application`） | ✓（仅对方 `.Contracts`，通常不需要） | ✗ | ✗ |
| L2 `Api` | ✓ | ✗ | ✓（`Application`+`Contracts`） | ✓（仅对方 `.Contracts`，通常只用本上下文） | ✗ | ✗ |
| L2 `Jobs` | ✓ | ✗ | ✓（`Application`+`Contracts`） | ✓（仅对方 `.Contracts`，优先只用本上下文） | ✗ | ✗ |
| L3 `Hosting` 组合库 | ✓ | ✓（按需要） | ✗ | ✗（禁止引 `Contexts.*`） | ✓（`Hosting` 内自洽） | ✗ |
| L3 `Install` 包 | ✓ | ✓（`Seeding` 等所需引擎） | ✗ | ✗（种子贡献者经 DI 注入） | ✓（可引 `Hosting`） | ✗ |
| L3 各宿主进程 | ✓ | ✓（按矩阵裁剪） | ✓（按 §2.5 矩阵，Worker 禁引 `.Api`） | 同左（宿主视角统一按矩阵） | ✓（`Install` 仅 Api） | ✗（宿主间不互相 ProjectReference，`Worker` 可复用 `Hosting` 组合方法） |

外部 NuGet：L0 仅 BCL + 最小纯抽象包（`Mediator.Abstractions` 等）；L1 可引各自技术包（Redis/FreeSql/Quartz/OpenAI/S3/Sdcb OCR 等）；L2 `Infrastructure` 只额外引 FreeSql（或 Dapper 等纯 SQL 微框架）与 EF Core **禁止引入**，其余 L2 层只引纯抽象包（如 FluentValidation、`Microsoft.Extensions.AI.Abstractions` 如 `AIFunction` 抽象所需，注意 `AIFunction` 来自 `Microsoft.Extensions.AI.Abstractions` 纯抽象包而非实现包）。HTTP MVC（`Microsoft.AspNetCore.App` FrameworkReference）只允许在 `Api` 与 `Hosts` 项目。

---

## 第三部分：As-Is → To-Be 迁移映射（无遗漏、无重复归属）

| 1.0 程序集 / 目录 / 能力 | 2.0 归宿 | 处理方式与说明 |
|---|---|---|
| `SharedKernel`（`framework/MudAdmin.SharedKernel`） | L0 `backend/src/BuildingBlocks/SharedKernel/MudAdmin.SharedKernel.csproj` | **Phase 0 原地 `git mv` 保留 AssemblyName 与现有命名空间**（类型标识不变、无双份同名类型），同步改 slnx 与全部 ProjectReference 路径；Phase 1 按目录去业务：`Constants`(17)、`Options`(30) 业务项→各上下文或对应 L1 适配器 Options；`Numbering`→`Platform` 上下文；`Excel`(6) 实现→L1 `DocumentProcessing`（L0 只留接口）；`Web`/`Security` 中标记特性（`[CalendarDate]`/`[Sensitive]`/`[Translation]` 等）留 L0，MVC/HttpContext 相关实现→L3 `Hosting`/宿主；`Attributes`(7)、`Domain`(22 基类)、`Exceptions`(10 纯技术基类，业务异常随上下文)、`Utils`(9 纯通用部分) 审查后留 L0；纯技术/安全 `OutboundPolicyGuard` 放 L0 `Platform.Abstractions` |
| `Api.Contracts`（213 文件，含 `Ai` 62、`Documents` 33） | 拆散：各上下文 `Contracts` + `Application/Features` Request/Response + L0 端口 + `Messaging.Abstractions` | API DTO→用例目录并改语义名；跨上下文 Command/Query→提供方 `Contracts`；集成事件→发布方 `Contracts/IntegrationEvents`；技术端口→L0；权限码常量按 ADR-0003 §4；Phase 3 删除空壳 `Api.Contracts.csproj` |
| `Domain`（`System` 与 `Tool`：`GenTable` 2 文件等） | `Identity.Domain` / `Platform.Domain`（`Tool`/`GenTable` 明确归 `Platform.Domain` 代码生成域，不再写"或独立"） | 按 8 上下文归属迁入（AI 部分见 ADR-0007） |
| `Application`（`System` 151 及其他非 AI） | `Identity.Application` / `Platform.Application`（含 `Features/Generator` 代码生成） | 首次迁移当步完成 `Features/{UseCase}` 切片与读端口拆分；`Application/Tool/Templates/GenTemplates.cs` 模板重写为 2.0 四层 + Features + 读端口 + `MudAdmin.*` 命名，配套 `GenCompileSmoke` 同步升级 |
| `Infrastructure.Abstractions` | L0 `Persistence.Abstractions` / `Messaging.Abstractions` / `Platform.Abstractions` | Phase 1 剥离 csproj 上 FreeSql、Quartz、`Microsoft.ML.Tokenizers` 包依赖；过渡期供 1.0 未迁移代码使用，Phase 3 删除 |
| `Persistence.FreeSql`（仓储 + `ReadModels` + UoW/Outbox/Inbox + `FreeSqlConfigurator`） | 拆两半：①引擎→L1 `MudAdmin.SharedInfra.Persistence.FreeSql`；②业务仓储与各业务 `QueryHandler`/`Reader`→各上下文 `Infrastructure` 与 `Application` | 引擎含单根 `IFreeSql`、`UnitOfWorkManager`、Scoped `IFreeSql` 代理、`FreeSqlUnitOfWork`（含 rollback-only 改造）、`AggregateEventRegistry`、Outbox/Inbox 实体与映射、`DomainEventOutboxWriter`/`OutboxDispatcher`/`DomainEventOutboxRelay`/`OutboxCleaner`/`EventInbox`/`IdempotentNotificationPublisher`、DataScope/`ApplyDataPermissionAsync` 扩展、`OrderByMapper`、映射聚合器、`ISchemaProvisioner`、`FreeSqlSeedDataAccess`（从 `Seeding` 迁入）；上下文仓储/读实现注入 Scoped `IFreeSql`（**仓储不构造注入 `IUnitOfWork`**，沿用 `TransactionArchitectureTests`），QueryHandler 本体在 `Application` |
| `Caching.Redis`（14 文件） | L1 `MudAdmin.SharedInfra.Caching.Redis` | 实现 L0 `ICache`/`IAtomicScript`（Lua 原子脚本，支撑配额预扣）/`IDistributedLock`/`IRateLimiter`；连接热替换 `IConnectionSwappedHandler` 保持 Singleton；Pub/Sub 广播部分若在此则拆到 `Messaging`（L1 间不互引，Redis 连接复用经 L3 共享 `IConnectionMultiplexer` 单例注册） |
| `Documents`（`framework/MudAdmin.Documents`，约 95 文件） | 拆两半：轻量 `DocumentProcessing` + 重量 `DocumentProcessing.Ocr`（均 L1） | 文本/PDF/Excel/打印/远程文件解析→`DocumentProcessing`（L0 端口）；OCR/版面/表格与 `Sdcb.SimdPaddleOCR` + 9 个 `Models.*` 包及 Skia 原生运行时→`DocumentProcessing.Ocr`；csproj 物理隔离，ArchTest 保证 Api 默认依赖图不含 `DocumentProcessing.Ocr` |
| `Identity`（框架适配器 `MudAdmin.Identity`） | `Identity.Application`/`Identity.Infrastructure`（认证策略、令牌、会话业务）+ L0/纯原语 | BCrypt 等纯算法原语放 `Identity.Infrastructure` 或纯工具类（无需为单上下文技术细节强塞 L0）；JWT/令牌签名配置 Options 放 `Identity.Application`/L3 配置绑定 |
| `Domain/AI`（26 实体） | 按 ADR-0007 精确分到 `AiGovernance.Domain`（含 `Agent*Ref` 引用实体与治理实体）、`AiConversation.Domain`（含 `UserPreference`）、`AiOrchestration.Domain`（含 `AgentRun`） | 消除 `UserPreference` 双属与 `AgentRun` 跨上下文不一致 |
| `Application/Ai`（60，含 `Usage` 与 `Automation`）与 `Application/System/Ai*`（48） | `AiGovernance.Application` / `AiConversation.Application` / `AiOrchestration.Application` | 含配额命令、工具提案 CAS 命令、技能包发布、`Automation`（`AiAgentRun` 命令）归 AiOrchestration 等，明细见 ADR-0007 §四 |
| `Api.Contracts/Ai`（62） | 四个 AI 上下文 `Contracts`（跨上下文部分）+ `Application/Features`（本地 API DTO）+ L0 技术端口 | 技术端口签名去业务 VO 化 |
| `framework/MudAdmin.AI`（113 文件） | 拆到 L1 `Ai.Providers`、`Ai.Tooling`、`DocumentProcessing` 与 4 个 AI 上下文的 `Application`/`Infrastructure` | 逐文件夹/文件精确映射见 ADR-0007（含根 4 文件与 `Tools` 34 文件全表，无"按用途归属"二义表述）；`GlobalUsings.cs` 随拆分消亡；巨型 `AddMudAdminAi` 拆解为各 L1 `AddAiProviders()`/`AddAiTooling()` 与各上下文 `Add{Context}...()` |
| `modules/AiOrchestration`（81 文件） | `AiOrchestration`（Domain/Application/Infrastructure/Api/Jobs + Contracts） | `Api`→`AiOrchestration.Api`，`Core` 拆 Domain/Application/Infrastructure，业务任务→`Jobs` |
| `modules/AIKnowledge`（174 文件） | `AiKnowledge` 上下文 + 向量库客户端后端归 L1 `Ai.Providers` | 上下文业务与索引/检索/同步编排归 `AiKnowledge`；Qdrant/PgVector/BuiltIn 向量存储客户端统一迁入 L1 `Ai.Providers` 实现 L0 `IVectorStore`（消除两套向量客户端栈） |
| `Platform`（框架 `MudAdmin.Platform`，32 文件） | L1 `Integration`（MQTT/IP）+ L1 `Notifications`（纯发送器）+ L1 `Translation`（调度器）+ **`Platform` 上下文 `Application`**（`OperLogNotificationHandler`、`LoginInfoNotificationHandler`、`SysClientPolicyChangedNotificationHandler` 业务通知消费者，以及 OSS/配置业务查询） | 业务通知消费者绝不留 L1；`NullIntegrationEventTransport` 归 L1 `Messaging`（L3 在 MQ 关闭时注册） |
| `Platform.Scheduling`（框架 57 文件 + `Ai/` 3 文件 + `Application/Ai/SchedulingToolActionExecutors.cs`） | 引擎→L1 `Scheduling.Quartz`；业务 `SysJob`/`SysJobLog` CRUD/监控查询、调度业务 `[JobExecutor]`、`Platform.Scheduling/Ai` 的 `SchedulingAiToolService`/`SchedulingToolSource` 与 4 个调度 `IAiToolActionExecutor`→**`Platform` 上下文（Application/Infrastructure/Jobs）** | 修正初稿把调度 AI 工具划给 AiOrchestration 的错误；`Scheduling.Quartz` 的 `QuartzSchemaInitializer` 通过 L0 `ISchemaProvisioner`（L1 引擎实现）执行 DDL，自身零 FreeSql；`SchedulingSlices` 配置与 `SchedulingConfigArchitectureTests` 同步校验真实 Jobs 类 |
| `Platform.Storage`（9 文件） | 本地/S3 存储客户端实现→L1 `Storage`；`SysOssConfig`/`SysClientOss` 业务实体、仓储、上传记录与业务查询→`Platform` 上下文 | `IObjectStorage` 端口在 L0；业务 `StoredFileReader`/OSS 配置读取归属 Platform，AiKnowledge 需要的知识文件元数据查询走 Platform.Contracts 或自身记录 + `IObjectStorage` |
| `Hosting` | L3 `MudAdmin.Hosting`（放 `src/Hosts/Hosting/`，逻辑层 L3） | 只放 `ConfigConsistencyValidator` 及规则、`AddMudAdminObservability`/Serilog 装配（`TelemetryNames` 常量在 L0 `SharedKernel.Diagnostics`）、`MudAdminJsonOptions`、公共 DI 守卫扩展；**不引用 `Contexts.*`**，不反向绑死单一适配器业务逻辑 |
| `Seeding`（19 文件） | 引擎→L1 `MudAdmin.SharedInfra.Seeding`；`FreeSqlSeedDataAccess`→L1 `Persistence.FreeSql`；种子声明→各上下文 `Infrastructure/Seeding/` | 种子契约 `IInstallSeedContributor`（统一用 1.0 真实接口名）、`SeedBundle`/`MenuSeed`/`DictTypeSeed` 与 `ISeedDataAccess` 放 L0 `Persistence.Abstractions`；`Seeding` 零 `using FreeSql`、零 `Contexts.*` 引用，L3 通过 DI 收集 `IEnumerable<IInstallSeedContributor>`；保留 `InstallSeedIdRanges` ID 段、`Demo` 标记、运行期 `RunDemoData=false` 永不复活已删演示数据 |
| `Install`（47 文件） | **L3 安装向导包 `MudAdmin.Install`**（放 `src/Hosts/Install/`，**不属于 L1**） | 仅 `MudAdmin.Api` 与安装相关测试引用（对齐 `InstallSeedingBoundaryTests`）；`InstallSpecNormalizer.cs`/`InstallConfigPublisher.cs` 移动后同步更新 `ConfigConsumptionArchitectureTests.RawReadWhitelist` 相对路径白名单（仍限原 4 文件） |
| `modules/Workflow` | `Workflow` 上下文（Domain/Contracts/Application/Infrastructure/Api/Jobs） | 模块内 `Ai/` 工作流业务工具归 `Workflow.Application`；对外暴露审批命令/事件契约在 `Workflow.Contracts` |
| `modules/DocumentLibrary` | `Documents` 上下文（Domain/Contracts/Application/Infrastructure/Api/Jobs） | 文档业务与文档 AI 工具（`DocumentToolSource` 权限门+ACL、`propose_document` 执行器）归 `Documents.Application` |
| `modules/Demo` | 以 `Identity` 样板替代；如需演示模块可最后按同模板迁 `Demo` 或删除 | Phase 5 前给出明确去留并同步 slnx 与种子贡献者；不再作为新模块模板，新模块模板改为上下文五/六项目模板 |
| `hosts/MudAdmin.Api` 中 46 个 `*Controller.cs` 与 Web 横切 | 业务 Controller → 所属上下文 `.Api`；宿主级中间件顺序、`Authentication/` 宿主适配、全局 Filter/OpenApi `OpenApiGroupExtensions`/健康检查/MCP HTTP 映射 → L3 `MudAdmin.Api` 与 `MudAdmin.Hosting` | 路由、HTTP 方法、权限码不变；SSE `/resource/message` 端点归 `Platform.Api`，`IPushSessionManager` 实现在 L1 `Messaging`；每个 `.Api` 暴露标记程序集，宿主用统一 `ContextApiMarkers` 同时注册 `ApplicationPart` 和 Mediator 扫描源（Controller 本身不注册 Mediator Handler） |
| 5 个宿主（`hosts/*`） | 迁至 `backend/src/Hosts/MudAdmin.{Api,JobWorker,AiWorker,Worker,AppHost}/`（保持原 AssemblyName） | `Program.cs` 用统一 `MediatorAssemblyMarkers` 静态数组（供 `AddMediator(options.Assemblies)` 与 `EventOwnershipArchitectureTests` 共同读取）与 `ApiApplicationParts` 数组（供 MVC 与 `PermissionCatalogTests` 共用） |
| 配置治理（`config.manifest.json`）与 `tools`/`db/quartz` | `backend/config.manifest.json` 留原位；`db/quartz` 仍是唯一允许 SQL 的目录；`tools/SeedDiff`/`SeedSmoke`/`GenCompileSmoke` 保留并更新路径解析 | `ConfigManifestArchitectureTests` 叶子键双向校验、`ConfigConsistencyValidator` 分级自检保留；新增配置节必须新增 Options 类，禁止裸读（白名单同步更新路径） |
| 测试（9 个测试 csproj、749 个测试 `.cs` 文件，`UnitTests` 379 文件） | 见 ADR-0005 §测试方案 | 按上下文测试工程 + 跨领域测试工程迁移；`ContractTests` 工程名与 `Baselines/` 路径不动；`TestSuiteManifestArchitectureTests` 更新 |

---

## 第四部分：与各 ADR 的关系

| 本文专题 | 展开 ADR |
|---|---|
| 上下文分层 + 目录命名 + 纵向切片 | [ADR-0001](./0001-modular-monolith-context-layering.md) |
| CQRS 分层 + 读端口 + 默认事务/补偿/rollback-only | [ADR-0002](./0002-cqrs-layering-and-transaction.md) |
| 契约归属 + Contracts DAG + L0 五项目边界 | [ADR-0003](./0003-contract-ownership-and-building-blocks.md) |
| FreeSql 隔离 + 共享持久化引擎 + EF Core 评估 | [ADR-0004](./0004-persistence-freesql-isolation.md) |
| 门禁重写 + 豁免棘轮 + 完整测试方案 | [ADR-0005](./0005-architecture-gates-rewrite.md) |
| 横切能力 + L1/L3 适配器与组合库归属 | [ADR-0006](./0006-cross-cutting-and-platform-adapters.md) |
| AI 子系统上下文与共享适配器逐文件拆分 | [ADR-0007](./0007-ai-subsystem-migration.md) |
| Phase 0 可执行任务 | [phase-0-task-list](./phase-0-task-list.md) |

## 第五部分：演进路径（与 README §五 一致）

`Phase 0 定基与 Identity 样板（原地移动 SharedKernel，其余 L0 立骨架，独立测试组合根运行时验证）` → `Phase 1 L0 去业务 + L1 共享持久化引擎落地并让 1.0 宿主切换回归 + UoW rollback-only 修复` → `Phase 2 非 AI 上下文与 L1 适配器迁移（首次迁移即完成切片/读端口/Controller 归位）` → `Phase 2.x AI 专项七步拆分` → `Phase 3 事务标记清理与过渡空壳删除` → `Phase 4 聚合边界与领域事件增强、映射/种子零非预期 Diff` → `Phase 5 宿主装配矩阵收口 + 门禁豁免清零并删机制 + 全量回归与 AGENTS 回写`。

每个阶段独立可构建、独立跑 `Category=Component` 测试、可经 git 标签回滚。重构窗口内 **1.0 未迁移代码继续运行原有 ArchTests/ContractTests**，不整体暂停旧门禁；仅对**已被 2.0 新规则替代的具体规则条目**登记带过期 Phase 的定点豁免（详见 ADR-0005 §2）。
