# 基础设施解耦与适配器拆分方案（infrastructure-decomposition-plan）

- 版本：v1.0（2026-11-23，设计定稿）
- 状态：**未落地**（目标架构与执行步骤已确定，代码按 §10 实施）
- 适用范围：`backend/src/RuoYi.Infrastructure`、`backend/src/RuoYi.Api`、`backend/workers/RuoYi.JobWorker`、`backend/modules/*`、`backend/tests/*`
- 上位约定：`backend/AGENTS.md`（分层 / CQRS / 门禁硬约束）；冲突时以本文对"程序集边界"的细则为准
- 关联文档：`module-refactor-plan.md`（**废止**其 §2.2 "模块允许引用 Infrastructure"）、`layering-refactor-plan.md` §11（拆分就绪）、`aggregate-event-registry-plan.md`（`AggregateEvents` 上移）、`excel-import-export-remediation-plan.md`（Excel 替换边界）
- 一句话：把 207 个文件、44 个 NuGet 包的 `RuoYi.Infrastructure` 拆成 **4 个模块可引用的薄 SPI 程序集 + 13 个宿主独占适配器 + 1 个纯组合根**，模块只保留 FreeSql 与 Quartz 两个必要 SDK。

---

## 1. 背景与问题定位

### 1.1 事实测量

| 指标 | 当前值 |
|---|---|
| 源文件（不含 `obj/bin`） | 207 个 `.cs`，约 1.10 MB |
| `PackageReference` | 44 个（含 5 个数据库 Provider） |
| 命名空间 | 42 个，全部挂在 `RuoYi.Infrastructure.*` 下 |
| 目录 | 22 个一级功能目录，横跨 12 类技术职责 |
| 直接引用方 | `RuoYi.Api`、`RuoYi.JobWorker`、`RuoYi.Modules.Demo`、`RuoYi.Modules.Workflow`、两个模块测试项目 |

职责分布：

| 职责族 | 目录 | 带入的第三方包 |
|---|---|---|
| ORM / 持久化 | `Persistence`、`ReadModels`、`Install` | FreeSql、FreeSql.DbContext、MySql/SqlServer/PostgreSQL/Oracle/Sqlite 五个 Provider |
| 缓存 / 分布式 | `Caching` | StackExchange.Redis、Microsoft.Extensions.Caching.Hybrid、DistributedLock.Redis |
| 调度 | `Scheduling` | Quartz、Microsoft.Data.Sqlite |
| 消息 | `Messaging`、`Scheduling`（广播） | RabbitMQ.Client、DotNetCore.CAP、CAP.RabbitMQ、CAP.MySql |
| 认证身份 | `Identity`、`Security`、`Social` | System.IdentityModel.Tokens.Jwt、BCrypt.Net-Next、BouncyCastle、IdGen |
| Excel | `Excel` | NPOI |
| 对象存储 | `Storage` | AWSSDK.S3 |
| 集成 | `Integration` | MQTTnet、IP2Region.Net |
| AI | `Ai` | Microsoft.Agents.AI(.Workflows)、Microsoft.Extensions.AI(.OpenAI)、OpenAI、ModelContextProtocol.Core |
| 可观测 | `Observability` | OpenTelemetry（6 个包）、Serilog |
| 通知 / 推送 | `Notifications`、`Push` | SMTP/SMS（BCL） |
| 序列化 / 翻译 / 加密 | `Serialization` | 复用加密、缓存包 |

另有 **2 个零消费的死包**：`Elastic.Clients.Elasticsearch`、`Microsoft.IO.RecyclableMemoryStream`（全仓无任何源码引用，拆分时直接删除，不随适配器迁移）。

### 1.2 Workflow 取证

`RuoYi.Modules.Workflow` 对基础设施的全部依赖只有 6 个类型：

| 模块内使用点 | 类型 | 该类型的真实依赖 |
|---|---|---|
| `Persistence/FlowCategoryRepository.cs`、`FlowDefinitionRepository.cs`、`FlowSpelRepository.cs`、`TestLeaveRepository.cs`、`Application/FlowFormCommands.cs` | `AggregateEvents.MarkSaved` | AsyncLocal + `IAggregateRoot`，**零基础设施依赖** |
| `Persistence/FlowFormRepository.cs`、`ReadModels/FlowDefinitionQueryHandlers.cs`、`FlowEventQueryHandlers.cs`、`FlowSpelQueryHandlers.cs`、`TestLeaveQueryHandlers.cs` | `OrderByMapper.Map<T>` | 反射 + Contracts，**零基础设施依赖** |
| `Persistence/WorkflowEntityMappings.cs` | `IEntityMappingContributor`、`EntityMappings.Map` | FreeSql |
| `Install/WorkflowInstallSeedContributor.cs`、`WorkflowModule.cs` | `IInstallSeedContributor` | 纯声明记录 + 一个 `IFreeSql` 落库方法 |
| `Jobs/WorkflowEventTimerJob.cs` | `RuoYiJob` 基类 | Quartz + FreeSql + `RuoYi.Domain.System.SysJobLog` |
| `Persistence/FlowCategoryNameTranslationProvider.cs` | `IdLookupTranslationProvider` | `ICacheStore`（契约）+ 缓存选项 |

`RuoYi.Modules.Demo` 的额外依赖仅 `ApplyDataPermissionAsync`（FreeSql + `Domain.Shared.DataScopeType`）。

### 1.3 由此产生的四类问题

1. **面引用换来整包依赖**：模块只写了一句 `using RuoYi.Infrastructure.Persistence`，编译产物却要解析 Redis、NPOI、AWSSDK.S3、MQTTnet、OpenAI/MAF/MCP、RabbitMQ/CAP、OpenTelemetry 等全部包。模块的构建时间、漏洞扫描面、发布体积全部被无关技术栈牵引。
2. **模块公共 API 泄漏实现**：`FlowCategoryNameTranslationProvider : IdLookupTranslationProvider`、`WorkflowEventTimerJob : RuoYiJob` 让模块类型签名直接绑定基础设施实现；`RuoYiJob` 内部 `IFreeSql.Insert(SysJobLog)` 更把调度基类焊死在 ORM 与系统聚合上。
3. **实现不可替换**：换 Redis、换 NPOI、换对象存储都要修改 `RuoYi.Infrastructure` 内部并全量重编译所有模块；第三方包升级（MQTT / CAP / OpenTelemetry）同样波及全部模块的构建与测试。
4. **门禁粒度不足**：现有 `ArchTests` 只校验类型/命名空间的层间依赖，不校验"哪个程序集允许引用哪个包族"。因此"Redis 只在缓存适配器出现"这类约束没有任何机器守护。

### 1.4 为什么会走到这里

`docs/module-refactor-plan.md` §2.2 明确写着：

> 模块 **允许** 引用：SharedKernel、Api.Contracts、Infrastructure……模块引用 Infrastructure 是**有意决策**：模块是最外层叶子，需要 `RuoYiJob` 等适配基件。

该决策在"模块化"阶段是合理的（先让模块独立成程序集），但它把"模块需要的编程模型/SPI"与"宿主需要的全部适配器实现"放进了同一个程序集，于是模块化完成后，耦合从"层次"转移到了"程序集"。同一份文档的 `D7 范围边界` 也写明"不做 Persistence 独立程序集"——`DependencyTests.持久化层不得依赖身份通知与序列化` 的注释则写着"保证未来可整体平移为独立程序集"，说明拆分条件当时未命中，现在已由 Workflow 的实际问题触发。

---

## 2. 根因分析

| # | 根因 | 表现 |
|---|---|---|
| R1 | **缺少"模块可引用面"概念** | SPI（映射贡献点、安装种子、Job 基类、翻译基类）与实现（Redis/NPOI/AI）同处一个程序集，模块只能整包引用 |
| R2 | **按"目录"而非"可替换边界"组织代码** | 24 个目录混在 1 个项目里，目录之间没有编译期隔离，任何目录都能引用任何包 |
| R3 | **组合根与实现耦合** | `AddRuoYiInfrastructure` 在 300 行内注册 40+ 服务，适配器没有自己的 `AddRuoYiXxx`，无法单独装配/替换 |
| R4 | **契约上移不彻底** | `AggregateEvents`、`OrderByMapper`、`DataScopeType` 本身零基础设施依赖，却留在 Infrastructure / Domain，逼模块向下引用 |
| R5 | **基类承载了实现细节** | `RuoYiJob` 直接依赖 `IFreeSql` 与 `SysJobLog`，基类无法脱离持久化 |
| R6 | **门禁只到类型层** | 没有"程序集-包族"白名单，包泄漏无法被 ArchTests 拦截 |

---

## 3. 设计目标与原则

### 3.1 目标

| 编号 | 目标 | 验收方式 |
|---|---|---|
| G1 | 模块只依赖"薄 SPI"，不依赖任何适配器 | 模块程序集引用白名单门禁 |
| G2 | 每个可替换技术族独占一个程序集（Redis、Excel、存储、消息、AI、调度、身份…） | 适配器依赖矩阵门禁 |
| G3 | 组合根只做编排，不包含实现 | `InfrastructureExtensions` 行数与注册项审查 |
| G4 | 模块公共类型签名不出现适配器类型 | 模块程序集引用矩阵（间接即可判定） |
| G5 | 纯结构重构，零行为变化 | OpenAPI schema diff + 黄金报文 + 全量测试 |
| G6 | 死包清零、包只出现在允许项目 | `dotnet list package --include-transitive` 对比 |

### 3.2 原则

1. **依赖倒置**：模块依赖抽象（SPI/Contracts），适配器在宿主侧装配。
2. **一个适配器 = 一个可替换的外部技术族**：替换 Redis 只需换 `RuoYi.Caching.Redis`，模块与 Contracts 零改动。
3. **命名空间 = 程序集名**：适配器不再共享 `RuoYi.Infrastructure.*` 前缀，避免"同一命名空间跨多个程序集"导致的隐式耦合与门禁误判。
4. **不做过渡层**：项目未发布，类型直接搬迁、不留 `TypeForwardedTo`/别名/旧命名空间垫片；编译器负责暴露所有漏改。
5. **组合根只编排**：`AddRuoYiInfrastructure` 只按顺序调用各 `AddRuoYiXxx`，具体注册留在适配器。

---

## 4. 目标架构

### 4.1 依赖图

```
                        RuoYi.SharedKernel
                       /        |          \
                Api.Contracts  Domain   （DataScopeType / AggregateEvents / 指标计数上移）
                       \        /
                       RuoYi.Application
                              │
     ┌────────────────────────┴─────────────────────────────┐
     │ 模块可引用薄程序集（无 Redis/NPOI/AWS/AI/MQ/CAP/OTel） │
     │  RuoYi.Persistence.Abstractions                       │
     │  RuoYi.Scheduling.Abstractions                        │
     │  RuoYi.Install.Abstractions                           │
     │  RuoYi.Translation                                    │
     └────────────────────────┬─────────────────────────────┘
                              │ 仅宿主（Api / JobWorker / 测试组合根）引用
     ┌────────────────────────┴─────────────────────────────┐
     │ 适配器                                                │
     │  Persistence.FreeSql   Caching.Redis   Identity       │
     │  Excel.Npoi            Storage         Notifications  │
     │  Messaging             Scheduling.Quartz              │
     │  Integration           Ai              Observability  │
     │  Serialization         Install                        │
     └────────────────────────┬─────────────────────────────┘
                 RuoYi.Infrastructure（纯组合根 + 配置校验 + 空实现）
```

### 4.2 程序集清单

| 程序集 | 位置 | 职责 | 允许依赖 |
|---|---|---|---|
| `RuoYi.SharedKernel` | `src/` | 领域原语 + 新增 `DataScopeType`、`AggregateEvents`/`AggregateEventRegistry`、`RuoYiMetrics` | 不变（BCL + Mediator.Abstractions） |
| `RuoYi.Api.Contracts` | `src/` | 新增 `IJobLogWriter` 端口；其余不变 | 不变（零基础设施包） |
| `RuoYi.Domain` | `src/` | 系统域聚合 | 不变 |
| `RuoYi.Application` | `src/` | 系统用例 + 管道 | 不变 |
| `RuoYi.Persistence.Abstractions` | `src/`（新） | `IEntityMappingContributor`、`EntityMappings`（Map/Validate/ConfiguredTypes）、`OrderByMapper`、`ApplyDataPermissionAsync` | FreeSql、Contracts、SharedKernel |
| `RuoYi.Scheduling.Abstractions` | `src/`（新） | `RuoYiJob` 基类、JobDataMap 键常量、重试包装 | Quartz、Contracts、SharedKernel |
| `RuoYi.Install.Abstractions` | `src/`（新） | `IInstallSeedContributor`、`ModuleSeedData`、`SeedIdRange`、`MenuSeed/DictTypeSeed/DictDataSeed/ConfigSeed`、版本与 ID 段常量 | FreeSql、SharedKernel |
| `RuoYi.Translation` | `src/`（新） | `TranslationProviderBase`、`IdLookupTranslationProvider`、`TranslationCacheOptions` | Contracts、SharedKernel、Logging.Abstractions |
| `RuoYi.Persistence.FreeSql` | `src/`（新） | FreeSqlConfigurator、UnitOfWork、Outbox/Inbox、Snowflake、ReadOnlyDatabase、系统仓储、系统实体映射、ReadModels、Directories、Dictionaries、DataScopeService、DatabaseHealthCheck | 薄程序集 + Domain/Application |
| `RuoYi.Caching.Redis` | `src/`（新） | RedisService/Connection/PubSub/RateLimiter/CacheAdmin、HybridCache、DistributedLock、RedisHealthCheck | Contracts、SharedKernel |
| `RuoYi.Identity` | `src/`（新） | Token/JWT、UserSession、LoginUserBuilder、密码、登录策略、Social/OAuth2 | Contracts、Domain、SharedKernel |
| `RuoYi.Excel.Npoi` | `src/`（新） | ExcelExporter/Importer/Naming/格式化 | Contracts、SharedKernel |
| `RuoYi.Storage` | `src/`（新） | Local/S3 OSS + ProviderResolver | Contracts、Domain、SharedKernel |
| `RuoYi.Notifications` | `src/`（新） | 邮件/短信/领域事件消费者 | Contracts、Domain、SharedKernel |
| `RuoYi.Messaging` | `src/`（新） | 集成事件传输（空实现/RabbitMQ/CAP）、RabbitMq 广播路由、RabbitMqHealthCheck | Contracts、SharedKernel |
| `RuoYi.Scheduling.Quartz` | `src/`（新） | 执行器注册表、Bootstrap、监听器、心跳、AdoStore 初始化、`SysJobLogWriter`、重试策略实现 | Contracts、Domain、SharedKernel、Persistence.FreeSql |
| `RuoYi.Integration` | `src/`（新） | Mqtt（含健康检查）、IpLocation、Workflow 回调 | Contracts、SharedKernel |
| `RuoYi.Ai` | `src/`（新） | MAF/OpenAI/MCP、模型注册表、用量与偏好存储、AI 读模型 | Contracts、Domain、SharedKernel、Persistence.FreeSql |
| `RuoYi.Observability` | `src/`（新） | OpenTelemetry 装配、`TraceIdEnricher`（指标计数已在 SharedKernel） | SharedKernel、Contracts |
| `RuoYi.Serialization` | `src/`（新） | 字段加密、翻译服务与内置 Provider | Contracts、SharedKernel、Domain |
| `RuoYi.Install` | `src/`（新） | 安装向导编排、种子目录/校验/落库/同步、Quartz 建表 | Domain、Contracts、Persistence.FreeSql、Caching.Redis、Scheduling.Quartz |
| `RuoYi.Infrastructure` | `src/`（原位瘦身） | 仅 `AddRuoYiInfrastructure` 编排、`Configuration/*`、`Context.NullClientInfo`、`Push.NullPushSessionManager` | 全部适配器 |

### 4.3 模块可引用面（白名单）

模块程序集（`RuoYi.Modules.*`）**只允许**引用：

- `RuoYi.SharedKernel`
- `RuoYi.Api.Contracts`
- `RuoYi.Persistence.Abstractions`
- `RuoYi.Scheduling.Abstractions`
- `RuoYi.Install.Abstractions`
- `RuoYi.Translation`
- 第三方：`Mediator.Abstractions`、`FluentValidation`、`FluentValidation.DependencyInjectionExtensions`、`FrameworkReference Microsoft.AspNetCore.App`

**禁止**引用任何适配器与 `RuoYi.Infrastructure`。模块测试项目与示例模块同规则；测试需要真实适配器时，显式引用具体适配器，而不是引用组合根。

### 4.4 模块 API 前后对比（以 Workflow 为例）

| 模块代码 | 现在 | 目标 |
|---|---|---|
| `WorkflowEventTimerJob : RuoYiJob` | `RuoYi.Infrastructure.Scheduling.RuoYiJob`（Quartz + FreeSql + Domain） | `RuoYi.Scheduling.RuoYiJob`（Quartz + Contracts） |
| `FlowCategoryNameTranslationProvider : IdLookupTranslationProvider` | `RuoYi.Infrastructure.Serialization.Translation.Providers` | `RuoYi.Translation` |
| `WorkflowEntityMappings : IEntityMappingContributor` | `RuoYi.Infrastructure.Persistence.EntityMappings` | `RuoYi.Persistence` |
| `AggregateEvents.MarkSaved(...)` | `RuoYi.Infrastructure.Persistence` | `RuoYi.SharedKernel.Domain` |
| `OrderByMapper.Map<T>(...)` | `RuoYi.Infrastructure.ReadModels` | `RuoYi.Persistence` |
| `IInstallSeedContributor` | `RuoYi.Infrastructure.Install` | `RuoYi.Install.Abstractions` |
| `ApplyDataPermissionAsync(...)`（Demo） | `RuoYi.Infrastructure.Persistence.DataPermission` | `RuoYi.Persistence` |

Workflow 的可传递依赖将从"44 个基础设施包"收缩为 **FreeSql 核心 + Quartz**；Redis、NPOI、AWSSDK、MQTTnet、OpenAI/MAF/MCP、RabbitMQ/CAP、OpenTelemetry 全部移出模块依赖图。

---

## 5. 类型归位清单

### 5.1 上移 SharedKernel

| 类型 | 现位置 | 目标 | 理由 |
|---|---|---|---|
| `DataScopeType`、`DataScopeTypeExtensions` | `Domain/Shared` | `SharedKernel/Domain`（命名空间 `RuoYi.SharedKernel.Domain`） | 纯枚举 + 纯函数；Domain、Contracts、Persistence、模块共用，放 SharedKernel 才能让模块用数据权限而不引用 Domain |
| `AggregateEvents`、`AggregateEventRegistry` | `Infrastructure/Persistence`、`Persistence/UnitOfWork` | `SharedKernel/Domain` | AsyncLocal 环境注册表只依赖 `IAggregateRoot`/`IDomainEvent`，是领域事件原语 |
| `AggregateEventMetrics` 的计数钩子 | `Infrastructure/Observability` | `SharedKernel/Diagnostics/RuoYiMetrics`（`System.Diagnostics.Metrics`，BCL） | 注册表在 SharedKernel，计数不能反向依赖 Observability；导出仍由 Observability 负责 |

> 注意：`AggregateEventRegistry.Install/Restore/Track` 的 `internal` 可见性改为 `public`（或 `InternalsVisibleTo` 组合根），因为事务适配器现在位于另一个程序集。

### 5.2 新增 Contracts 端口

| 类型 | 位置 | 签名要点 |
|---|---|---|
| `IJobLogWriter` | `Api.Contracts/Scheduling` | `Task WriteAsync(JobLogEntry entry, CancellationToken ct)`；`JobLogEntry` 为纯 record（JobName/JobGroup/ExecutorName/JobParams/Status/Message/ExceptionInfo/StartTime/StopTime/CostTime） |

`RuoYiJob` 改造后：

```csharp
// 目标：RuoYi.Scheduling.Abstractions
public abstract partial class RuoYiJob(
    ILogger logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter) : IJob
{
    // Execute(...) 构造 JobLogEntry 后交给 IJobLogWriter，不再出现 IFreeSql / SysJobLog
}
```

`SysJobLogWriter : IJobLogWriter` 留在 `RuoYi.Scheduling.Quartz`（依赖 `IFreeSql` + `SysJobLog`），并保留现有"落库失败只记错误、不影响任务结果"的语义。

### 5.3 新建薄程序集的内容

- `RuoYi.Persistence.Abstractions`
  - `IEntityMappingContributor { void Configure(IFreeSql fsql); }`
  - `EntityMappings`：`Map<T>`、`ConfigureEntityMappings(fsql, params Assembly[])`、`ConfiguredTypes`、`IgnoredProperties`、`Validate`
  - `OrderByMapper`
  - `DataPermissionExtensions`（依赖上移后的 `SharedKernel.Domain.DataScopeType`）
- `RuoYi.Scheduling.Abstractions`
  - `RuoYiJob`、`ExecutorNameKey`/`JobParamsKey`/`WfContextKey`/`MaxRetryTimesKey`/`RetryIntervalKey`/`BroadcastDeliveredKey`、`ParseWfContext`/`UpdatePersistedWfContextAsync`
- `RuoYi.Install.Abstractions`
  - `IInstallSeedContributor`、`ModuleSeedData`、`SeedIdRange`、`SeedBundle`、各 `*Seed` record、`InstallSeedData.SeedVersion`/`InstallSeedIdRanges`
  - 说明：`SeedAsync(IFreeSql fsql, ...)` 暂时保留，模块通过 `RuoYi.Persistence.Abstractions` 已有 FreeSql 依赖；后续若要把安装契约完全去 ORM，可改为 `ISeedDataWriter` 端口（本文不强制，见 §15）
- `RuoYi.Translation`
  - `TranslationProviderBase`、`IdLookupTranslationProvider`、`TranslationCacheOptions`

### 5.4 健康检查归位

| 检查 | 现位置 | 目标 | 注册方 |
|---|---|---|---|
| `DatabaseHealthCheck` | `Infrastructure/Health` | `RuoYi.Persistence.FreeSql` | `AddRuoYiPersistenceFreeSql` |
| `RedisHealthCheck` | `Infrastructure/Health` | `RuoYi.Caching.Redis` | `AddRuoYiRedis` |
| `MqttHealthCheck` | `Infrastructure/Health` | `RuoYi.Integration` | `AddRuoYiIntegration` |
| `RabbitMqHealthCheck` | `Infrastructure/Health` | `RuoYi.Messaging` | `AddRuoYiMessaging` |

组合根不再 `new` 具体检查类型，只调用各适配器扩展；`tags: ["ready"]` 语义保持不变，Api 侧 `MapHealthChecks` 零改动。

### 5.5 空实现与配置件归位

| 类型 | 去向 | 理由 |
|---|---|---|
| `NullClientInfo` | `RuoYi.Infrastructure`（组合根） | 非 Web 宿主的兜底，无外部依赖 |
| `NullPushSessionManager` | `RuoYi.Infrastructure`（组合根） | Api 组合根 Replace 为 SSE 实现，兜底留在最后装配层 |
| `NullIntegrationEventTransport` | `RuoYi.Messaging` | 传输族的零行为实现 |
| `ConfigConsistencyValidator`、`ConfigFileExtensions`、`HostEnvironmentNames` | `RuoYi.Infrastructure`（组合根） | 双宿主共用，跨全部配置键，不应绑定某个适配器 |

---

## 6. 目录 → 程序集映射（全量）

| 现目录 / 文件 | 去向 | 说明 |
|---|---|---|
| `Persistence/EntityMappings/IEntityMappingContributor.cs` | `RuoYi.Persistence.Abstractions` | SPI |
| `Persistence/EntityMappings/EntityMappings.cs`（公共入口/Map/Validate） | `RuoYi.Persistence.Abstractions` | 系统映射定义拆到 `Persistence.FreeSql` |
| `ReadModels/OrderByMapper.cs` | `RuoYi.Persistence.Abstractions` | 纯工具 |
| `Persistence/DataPermission/DataPermissionExtensions.cs` | `RuoYi.Persistence.Abstractions` | 依赖上移后的 `DataScopeType` |
| `Scheduling/RuoYiJob.cs` | `RuoYi.Scheduling.Abstractions` | 构造改 `IJobLogWriter` |
| `Install/IInstallSeedContributor.cs` + 种子 record / ID 段 | `RuoYi.Install.Abstractions` | 声明与落库分离 |
| `Serialization/Translation/Providers/TranslationProviderBase.cs`、`IdLookupTranslationProvider.cs`、`TranslationCacheOptions.cs` | `RuoYi.Translation` | 模块继承用 |
| `Persistence`（其余：FreeSqlConfigurator、UoW、Outbox、Inbox、Snowflake、ReadOnlyDatabase、Repositories、DataPermission 实现） | `RuoYi.Persistence.FreeSql` | |
| `ReadModels/*` | `RuoYi.Persistence.FreeSql` | 含 System/Monitor/Tool/Auth/Ai 读模型 |
| `Directories`、`Dictionaries` | `RuoYi.Persistence.FreeSql` | |
| `Caching` | `RuoYi.Caching.Redis` | |
| `Health/RedisHealthCheck.cs` | `RuoYi.Caching.Redis` | |
| `Identity`、`Security`、`Social` | `RuoYi.Identity` | |
| `Excel` | `RuoYi.Excel.Npoi` | |
| `Storage` | `RuoYi.Storage` | |
| `Notifications`、`Notifications/Sms` | `RuoYi.Notifications` | |
| `Messaging`、`Scheduling/RabbitMqBroadcastRouter.cs`、`Health/RabbitMqHealthCheck.cs` | `RuoYi.Messaging` | |
| `Scheduling`（其余：注册表、Bootstrap、监听器、心跳、AdoStore、重试实现） | `RuoYi.Scheduling.Quartz` | |
| `Scheduling/JobLogCleanJob.cs`、`JobAuditTriggerListener.cs` | `RuoYi.Scheduling.Quartz` | 依赖 Domain 的 JobLog 聚合，保留在适配器 |
| `Health/DatabaseHealthCheck.cs` | `RuoYi.Persistence.FreeSql` | |
| `Integration/IpLocation`、`Integration/Mqtt`、`Integration/Workflow` | `RuoYi.Integration` | |
| `Health/MqttHealthCheck.cs` | `RuoYi.Integration` | |
| `Ai`、`ReadModels/Ai` | `RuoYi.Ai` | |
| `Observability` | `RuoYi.Observability` | |
| `Serialization`（Encryption、TranslationService、内置 Provider） | `RuoYi.Serialization` | |
| `Install`（其余：InstallService、SeedCatalog/Validator/Writer、ModuleSeed*、InstallStateStore、Quartz schema） | `RuoYi.Install` | |
| `Configuration`、`Context`、`Push`、`InfrastructureExtensions.cs` | `RuoYi.Infrastructure` | 组合根 |
| `PackageReference: Elastic.Clients.Elasticsearch`、`Microsoft.IO.RecyclableMemoryStream` | **删除** | 全仓零消费 |

---

## 7. 程序集-包边界矩阵

### 7.1 RuoYi 程序集依赖矩阵

| 程序集 | 允许引用的 RuoYi 程序集 |
|---|---|
| `RuoYi.Persistence.Abstractions` | SharedKernel、Api.Contracts |
| `RuoYi.Scheduling.Abstractions` | SharedKernel、Api.Contracts |
| `RuoYi.Install.Abstractions` | SharedKernel |
| `RuoYi.Translation` | SharedKernel、Api.Contracts |
| `RuoYi.Persistence.FreeSql` | 上述 4 个薄程序集、Domain、Application |
| `RuoYi.Caching.Redis` | SharedKernel、Api.Contracts |
| `RuoYi.Identity` | SharedKernel、Api.Contracts、Domain |
| `RuoYi.Excel.Npoi` | SharedKernel、Api.Contracts |
| `RuoYi.Storage` | SharedKernel、Api.Contracts、Domain |
| `RuoYi.Notifications` | SharedKernel、Api.Contracts、Domain |
| `RuoYi.Messaging` | SharedKernel、Api.Contracts |
| `RuoYi.Scheduling.Quartz` | SharedKernel、Api.Contracts、Domain、Persistence.FreeSql |
| `RuoYi.Integration` | SharedKernel、Api.Contracts |
| `RuoYi.Ai` | SharedKernel、Api.Contracts、Domain、Persistence.FreeSql |
| `RuoYi.Observability` | SharedKernel、Api.Contracts |
| `RuoYi.Serialization` | SharedKernel、Api.Contracts、Domain |
| `RuoYi.Install` | SharedKernel、Api.Contracts、Domain、Persistence.FreeSql、Caching.Redis、Scheduling.Quartz |
| `RuoYi.Infrastructure`（组合根） | 全部适配器 + Application |
| `RuoYi.Modules.*` | 见 §4.3 白名单 |

约束：除 `Persistence.FreeSql` 作为数据基座外，适配器之间不得互相引用（`Install` 对 `Caching.Redis`/`Scheduling.Quartz` 的引用是安装编排的必要例外，需在门禁中显式登记）。

### 7.2 第三方包唯一宿主

| 包族 | 唯一允许的程序集 |
|---|---|
| FreeSql、FreeSql.* Provider | `RuoYi.Persistence.FreeSql`；`FreeSql` 核心另允许 `Persistence.Abstractions`、`Install.Abstractions`（SPI 签名需要） |
| StackExchange.Redis、DistributedLock.Redis、HybridCache | `RuoYi.Caching.Redis` |
| Quartz、Microsoft.Data.Sqlite | `RuoYi.Scheduling.Quartz`；`Quartz` 另允许 `Scheduling.Abstractions`（`IJob` 基类需要） |
| RabbitMQ.Client、DotNetCore.CAP.* | `RuoYi.Messaging` |
| JWT、BCrypt、BouncyCastle、IdGen | `RuoYi.Identity`；`BouncyCastle` 另允许 `Serialization`（加密） |
| NPOI | `RuoYi.Excel.Npoi` |
| AWSSDK.S3 | `RuoYi.Storage` |
| MQTTnet、IP2Region.Net | `RuoYi.Integration` |
| MAF、Microsoft.Extensions.AI、OpenAI、MCP | `RuoYi.Ai` |
| OpenTelemetry、Serilog | `RuoYi.Observability`（Serilog 抽象允许宿主与组合根） |
| Elastic.Clients.Elasticsearch、RecyclableMemoryStream | **删除** |

---

## 8. 架构门禁设计（`RuoYi.ArchTests`）

### 8.1 新增门禁

1. **`模块只能引用批准的程序集`**
   - 对象：`DependencyTests.ModuleAssemblies`。
   - 规则：`module.GetReferencedAssemblies()` 的 `RuoYi.*` 集合 ⊆ §4.3 白名单；出现适配器或 `RuoYi.Infrastructure` 即失败。
   - 失败信息：模块名 + 违规程序集名。
2. **`适配器依赖矩阵`**
   - 对象：§4.2 的 13 个适配器。
   - 规则：`GetReferencedAssemblies()` 同时满足 §7.1 的 RuoYi 允许集与 §7.2 的包族允许集。
   - 实现建议：以 `(程序集名 → 允许的 RuoYi 引用集合, 允许的包名前缀集合)` 字典驱动，避免 13 个手写测试。
3. **`适配器不得被核心程序集与模块引用`**
   - 对象：`SharedKernel`/`Contracts`/`Domain`/`Application`/`Modules.*`。
   - 规则：引用的程序集名不得以 `RuoYi.Persistence.`、`RuoYi.Caching.`、`RuoYi.Identity`、`RuoYi.Excel.`、`RuoYi.Storage`、`RuoYi.Notifications`、`RuoYi.Messaging`、`RuoYi.Scheduling.Quartz`、`RuoYi.Integration`、`RuoYi.Ai`、`RuoYi.Observability`、`RuoYi.Serialization`、`RuoYi.Install` 开头（`RuoYi.Install.Abstractions` 除外）。
4. **`死包与包族唯一宿主`**
   - 读取各 csproj 的 `PackageReference`，与 §7.2 对照；`Elastic.Clients.Elasticsearch`、`Microsoft.IO.RecyclableMemoryStream` 出现在任何 csproj 即失败。

### 8.2 改造既有门禁

| 现有门禁 | 改造 |
|---|---|
| `DependencyTests.应用层读侧实现必须在 Infrastructure.ReadModels` | 目标改为 `RuoYi.Persistence.FreeSql.ReadModels` |
| `DependencyTests.持久化层不得依赖身份通知与序列化` | 该规则并入 §8.1-2 的适配器矩阵（项目级已保证） |
| `DependencyTests.集成事件传输实现必须位于基础设施层` | 命名空间改为 `RuoYi.Messaging` |
| `LayeringTests` 的 `Assembly Infrastructure` 常量 | 指向 `RuoYi.Infrastructure`（组合根），层间规则不变 |
| `SeedDataArchitectureTests` | 种子契约命名空间改为 `RuoYi.Install.Abstractions`，`db/seeds` 禁令不变 |
| `TranslationArchitectureTests` | 翻译基类位置改为 `RuoYi.Translation` |
| `ConfigConsumptionArchitectureTests` / `config.manifest.json` | consumer 名称改为新程序集，白名单文件路径不变 |
| `InternalsVisibleTo` | 种子内部定义 → `RuoYi.Install.Abstractions`；Observability 钩子 → `RuoYi.Observability`；模块测试按需显式引用具体适配器 |

---

## 9. 组合根改造

`RuoYi.Infrastructure/InfrastructureExtensions.cs` 只保留编排：

```csharp
public static IServiceCollection AddRuoYiInfrastructure(
    this IServiceCollection services, IConfiguration configuration, Assembly[]? moduleAssemblies = null)
{
    services.TryAddSingleton(TimeProvider.System);

    services.AddRuoYiPersistenceFreeSql(configuration, moduleAssemblies);
    services.AddRuoYiRedis(configuration);
    services.AddRuoYiIdentity(configuration);
    services.AddRuoYiExcel(configuration);
    services.AddRuoYiStorage(configuration);
    services.AddRuoYiNotifications(configuration);
    services.AddRuoYiMessaging(configuration);
    services.AddRuoYiSchedulingQuartz(configuration, moduleAssemblies);
    services.AddRuoYiIntegration(configuration);
    services.AddRuoYiAi(configuration);
    services.AddRuoYiObservability(configuration);
    services.AddRuoYiSerialization(configuration);
    services.AddRuoYiInstall(configuration);

    // 分组兜底（无 Redis / 无 SSE 宿主）
    services.TryAddSingleton<IPushSessionManager, NullPushSessionManager>();
    return services;
}
```

保持不变：

- 两个宿主的调用形式与 `AddRuoYiInfrastructure(config, moduleAssemblies)` 签名；
- 模块装配扩展 `AddRuoYi{Module}Module(IServiceCollection)`；
- `moduleAssemblies` 透传链（映射扫描 / 调度扫描 / 安装种子扫描）；
- 配置加载顺序（`ConfigFileExtensions`）与 `ConfigConsistencyValidator`。

`IBroadcastRouter` 的实现由组合根按 `Scheduling:Broadcast` 开关择一注册：关闭 → `RuoYi.Scheduling.Quartz` 的
`InProcessBroadcastRouter`，开启 → `RuoYi.Messaging` 的 `RabbitMqBroadcastRouter`。两个适配器各自只注册自己的实现，
选择逻辑留在组合根，避免双注册导致多播重复。

---

## 10. 实施步骤

> 全程单分支、无过渡层；每步结束必须 `dotnet build` + `ArchTests` 通过后再进入下一步。

| 步 | 内容 | 验证 |
|---|---|---|
| S1 | **骨架**：新建 4 个薄程序集 + 13 个适配器 csproj，加入 `RuoYi.Net.slnx`；`Directory.Packages.props` 只增不删（包版本仍集中）；删除 2 个死包引用 | `dotnet restore` + `build`（空项目） |
| S2 | **上移公共原语**：`DataScopeType`/Extensions → SharedKernel；`AggregateEvents`/Registry/Metrics → SharedKernel；新增 `IJobLogWriter` 与 `JobLogEntry`；改造 `RuoYiJob` | `build` + `ArchTests`（层间门禁先行） |
| S3 | **抽 4 个薄程序集**：按 §6 搬文件、namespace 改为程序集名；`EntityMappings` 拆"SPI（Abstractions）+ 系统映射（Persistence.FreeSql）"；同步模块 `using` | `build` + `ArchTests` + `Modules.Demo.Tests` + `Modules.Workflow.Tests` |
| S4 | **模块切换 + 白名单门禁**：Workflow/Demo 及模块测试移除 `RuoYi.Infrastructure`，改为 §4.3 白名单；新增 §8.1-1 门禁 | 全量测试；`dotnet list package --include-transitive` 记录包面收缩 |
| S5 | **抽适配器**（先叶子后基础）：Excel.Npoi → Storage → Caching.Redis → Messaging → Observability → Integration → Ai → Notifications → Identity → Serialization → Scheduling.Quartz → Install → Persistence.FreeSql；每步拆 `AddRuoYiXxx` 并从组合根移除注册 | 每步 `build` + `ArchTests`；S5 结束全量测试 |
| S6 | **组合根与健康检查收口**：`InfrastructureExtensions` 只保留 §9 编排；4 个健康检查归位；空实现归位；配置校验器保留 | 全量测试 + `/health/ready` 手工冒烟 |
| S7 | **门禁与文档**：落地 §8 全部新门禁；`config.manifest.json` 同步；更新 `backend/AGENTS.md`、`module-refactor-plan.md` 修订记录；新增本文；其余历史计划文档追加修订指针 | 门禁全绿 + 文档逐项核对 |

---

## 11. 风险与对策

| 风险 | 对策 |
|---|---|
| 200+ 文件 namespace 迁移遗漏 | 命名空间 = 程序集名；机械替换后以编译器为准（无垫片，漏改即编译错误）；每步只搬一个技术族 |
| 适配器互相引用形成新耦合 | §7.1 矩阵 + §8.1-2 门禁；除 `Persistence.FreeSql` 基座与 `Install` 编排例外外一律红 |
| `AggregateEventRegistry` 跨程序集可见性变化 | `Install/Restore/Track` 提升为 `public` 或精确 `InternalsVisibleTo`；`AggregateEvents` 签名保持不变，仓储零改动 |
| `RuoYiJob` 改造影响两个模块的既有 Job | 基类构造变化由 DI 自动满足（`IJobLogWriter` 已注册）；`ExecuteCoreAsync` 签名不变，模块 Job 仅改 `using` |
| 读模型实现位置门禁失效 | 同步把门禁目标改为 `RuoYi.Persistence.FreeSql.ReadModels`，不留双实现 |
| 安装向导跨模块编排顺序变化 | `AddRuoYiInstall` 内部保持原注册顺序；种子扫描仍由组合根透传 `moduleAssemblies` |
| 测试项目与 `InternalsVisibleTo` 失效 | 每步迁移后立即编译；模块测试显式引用所需适配器（如 Sqlite Provider） |
| 包版本漂移 | 全部走 `Directory.Packages.props`；§8.1-4 门禁校验包只出现在允许项目 |
| 组合根调用顺序影响启动 | 保持原注册顺序（FreeSql → Redis → Identity → …），`TryAdd*` 语义不变 |

---

## 12. 验收标准

1. `dotnet build backend/RuoYi.Net.slnx` 0 error。
2. `RuoYi.ArchTests` / `RuoYi.ContractTests` / `RuoYi.UnitTests` / `RuoYi.Modules.Demo.Tests` / `RuoYi.Modules.Workflow.Tests` / 离线 `RuoYi.IntegrationTests` 全绿；`./tools/gate.ps1` 通过。
3. 模块程序集的可传递包中不再出现：StackExchange.Redis、NPOI、AWSSDK.S3、MQTTnet、Microsoft.Agents.*、Microsoft.Extensions.AI、OpenAI、ModelContextProtocol、RabbitMQ.Client、DotNetCore.CAP、OpenTelemetry；仅保留 FreeSql 与 Quartz。
4. 模块源码 `using RuoYi.Infrastructure` 为 0；新增白名单门禁可拦截回归。
5. `RuoYi.Infrastructure` 只包含组合根、配置校验、两个空实现；不承载任何厂商适配包（仅保留 `Microsoft.Extensions.*` 抽象与日志抽象）。
6. OpenAPI schema diff 与黄金报文零变更（纯结构重构，无行为变化）。
7. 每个适配器都有独立 `AddRuoYiXxx`，替换实现只需替换该项目引用与一行装配调用。

---

## 13. 影响面清单

| 区域 | 受影响内容 |
|---|---|
| `backend/src/RuoYi.Infrastructure` | 207 个文件迁出，仅留组合根/配置/空实现；44 个包下放到各适配器，删除 2 个死包 |
| `backend/src/RuoYi.SharedKernel` | 新增 `DataScopeType`、`AggregateEvents`/Registry、`RuoYiMetrics` |
| `backend/src/RuoYi.Api.Contracts` | 新增 `IJobLogWriter`/`JobLogEntry` |
| `backend/modules/RuoYi.Modules.Demo` | 移除 Infrastructure 引用；映射/排序/数据权限/Job 基类改用薄 SPI |
| `backend/modules/RuoYi.Modules.Workflow` | 同上（6 处类型引用） |
| `backend/src/RuoYi.Api` / `backend/workers/RuoYi.JobWorker` | 保持 `AddRuoYiInfrastructure` 调用；如直接使用某适配器类型则改用对应程序集 |
| `backend/tests/RuoYi.ArchTests` | 新增 4 条门禁，改造 7 处既有断言 |
| `backend/tests/RuoYi.Modules.*.Tests` | 直接引用所需适配器（Sqlite Provider 等） |
| `backend/appsettings*.json` / `config.manifest.json` | 无配置键变化；manifest 的 consumer 名称更新 |
| `docs/module-refactor-plan.md` | 废止 §2.2"模块允许引用 Infrastructure"，§D3/§D6/§5 引用面同步 |
| `backend/AGENTS.md` | 解决方案结构、分层表、模块范式的引用面、文档索引 |

---

## 14. 与既有决策的关系

1. **废止** `module-refactor-plan.md` §2.2 "模块允许引用 Infrastructure"；模块改为只引用 §4.3 白名单。
2. **推进** `module-refactor-plan.md` §D7 "不做 Persistence 独立程序集"——本文将其提前为 `Persistence.Abstractions` + `Persistence.FreeSql` 两级。
3. **保持** `DependencyTests.持久化层不得依赖身份通知与序列化` 的意图，但守护手段从"命名空间断言"升级为"程序集-包矩阵"。
4. **不改** `aggregate-event-registry-plan.md` 的干涉语义（仓储零 `IUnitOfWork`、根提交后派发），只把 `AggregateEvents` 门面搬到 SharedKernel。
5. **不改** `excel-import-export-remediation-plan.md` 的 Excel 契约与行为，只把 NPOI 实现收敛到 `RuoYi.Excel.Npoi`。
6. **其余历史计划文档**：`aggregate-event-registry-plan.md`、`dotnet10-migration-plan.md`、`module-seed-refactor-plan.md`、
   `transaction-refactor-plan.md`、`translation-remediation-plan.md` 中"模块已引用 Infrastructure"的表述属于历史快照；
   S7 统一追加修订指针（指向本文），不重写历史结论。

---

## 15. 开放问题（不影响本次定稿）

1. **`RuoYi.Infrastructure` 是否保留名称**：保留可复用现有 ArchTests 锚点与文档引用；若后续希望更中性，可改名 `RuoYi.Composition`，本次不做。
2. **安装种子契约是否彻底去 FreeSql**：`IInstallSeedContributor.SeedAsync(IFreeSql, ...)` 可改为 `ISeedDataWriter` 端口，让 `Install.Abstractions` 零 ORM 依赖；本次按"模块本就需要 FreeSql"保留现状。
3. **Elasticsearch 能力**：当前包无消费点，已列为删除；若后续引入检索能力，应新建 `RuoYi.Search.Elasticsearch` 适配器，而不是回填到 Integration。