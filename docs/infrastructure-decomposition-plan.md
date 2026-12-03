# 基础设施解耦与适配器拆分方案（infrastructure-decomposition-plan）

- 版本：v1.3（2026-11-23 评审版；在 v1.2 文档能力归并基础上，补齐跨适配器环路的消解、包矩阵勘误与四维评审结论）
- 状态：**未落地**（目标架构与执行步骤已确定，代码按 §10 实施；模块当前仍整包引用 `RuoYi.Infrastructure`）
- 适用范围：`backend/src/RuoYi.Infrastructure`、`backend/hosts/RuoYi.Api`、`backend/workers/RuoYi.JobWorker`、`backend/modules/*`、`backend/tests/*`
- 上位约定：`backend/AGENTS.md`（分层 / CQRS / 门禁硬约束）；冲突时以本文对"程序集边界"的细则为准
- 关联文档：`module-refactor-plan.md`（**废止**其 §2.2 "模块允许引用 Infrastructure"）、`layering-refactor-plan.md` §11（拆分就绪）、`aggregate-event-registry-plan.md`（`AggregateEvents` 上移）、`excel-import-export-remediation-plan.md`（Excel 替换边界）
- 一句话：把 207 个文件、44 个 NuGet 包的 `RuoYi.Infrastructure` 收敛为 **1 个模块可引用的抽象程序集 + 6 个宿主独占适配器 + 1 个组合根（吸收 Install/Observability）**，模块只保留 FreeSql 与 Quartz 两个必要 SDK。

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
| 消息 | `Scheduling`（Rabbit 广播）、`Messaging` | RabbitMQ.Client；DotNetCore.CAP 系列（当前零消费） |
| 认证身份 | `Identity`、`Security`、`Social` | JWT、BCrypt、BouncyCastle、IdGen |
| Excel | `Excel` | NPOI |
| 对象存储 | `Storage` | AWSSDK.S3 |
| 集成 | `Integration` | MQTTnet、IP2Region.Net |
| AI | `Ai` | Microsoft.Agents.AI(.Workflows)、Microsoft.Extensions.AI(.OpenAI)、OpenAI、ModelContextProtocol.Core |
| 可观测 | `Observability` | OpenTelemetry（6 个包）、Serilog |
| 通知 | `Notifications` | SMTP/SMS（BCL） |
| 序列化 / 翻译 / 加密 | `Serialization` | BouncyCastle（加密），缓存走契约 |

**零消费的死包共 6 个**：`Elastic.Clients.Elasticsearch`、`Microsoft.IO.RecyclableMemoryStream`、`DotNetCore.CAP`、`DotNetCore.CAP.RabbitMQ`、`DotNetCore.CAP.MySql`（CAP 传输至今仍是 `NullIntegrationEventTransport` 空实现）。拆分时直接删除，不随适配器迁移。

### 1.2 Workflow 取证

`RuoYi.Modules.Workflow` 对基础设施的全部依赖只有 6 个类型：

| 模块内使用点 | 类型 | 该类型的真实依赖 |
|---|---|---|
| `Persistence/FlowCategoryRepository.cs`、`FlowDefinitionRepository.cs`、`FlowSpelRepository.cs`、`TestLeaveRepository.cs`、`Application/FlowFormCommands.cs` | `AggregateEvents.MarkSaved` | AsyncLocal + `IAggregateRoot`，**零基础设施依赖** |
| `Persistence/FlowFormRepository.cs`、`ReadModels/FlowDefinitionQueryHandlers.cs`、`FlowEventQueryHandlers.cs`、`FlowSpelQueryHandlers.cs`、`TestLeaveQueryHandlers.cs` | `OrderByMapper.Map<T>` | 反射 + Contracts，**零基础设施依赖** |
| `Persistence/WorkflowEntityMappings.cs` | `IEntityMappingContributor`、`IEntityMappingContext.Map` | FreeSql（仅宿主适配器） |
| `Install/WorkflowInstallSeedContributor.cs`、`WorkflowModule.cs` | `IInstallSeedContributor`、`ISeedDataAccess` | 纯声明记录 + 端口落库 |
| `Jobs/WorkflowEventTimerJob.cs` | `RuoYiJob` 基类 | Quartz + FreeSql + `RuoYi.Domain.System.SysJobLog` |
| `Persistence/FlowCategoryNameTranslationProvider.cs` | `IdLookupTranslationProvider` | `ICacheStore`（契约）+ 缓存选项 |

`RuoYi.Modules.Demo` 的额外依赖仅 `ApplyDataPermissionAsync`（FreeSql + `Domain.Shared.DataScopeType`）。

### 1.3 由此产生的四类问题

1. **面引用换来整包依赖**：模块只写了一句 `using RuoYi.Infrastructure.Persistence`，编译产物却要解析 Redis、NPOI、AWSSDK.S3、MQTTnet、OpenAI/MAF/MCP、RabbitMQ、OpenTelemetry 等全部包。模块的构建时间、漏洞扫描面、发布体积全部被无关技术栈牵引。
2. **模块公共 API 泄漏实现**：`FlowCategoryNameTranslationProvider : IdLookupTranslationProvider`、`WorkflowEventTimerJob : RuoYiJob` 让模块类型签名直接绑定基础设施实现；`RuoYiJob` 内部 `IFreeSql.Insert(SysJobLog)` 更把调度基类焊死在 ORM 与系统聚合上。
3. **实现不可替换**：换 Redis、换 NPOI、换对象存储都要修改 `RuoYi.Infrastructure` 内部并全量重编译所有模块；第三方包升级同样波及全部模块的构建与测试。
4. **门禁粒度不足**：现有 `ArchTests` 只校验类型/命名空间的层间依赖，不校验"哪个程序集允许引用哪个包族"；"Redis 只在缓存适配器出现"这类约束没有任何机器守护。

### 1.4 为什么会走到这里

`docs/module-refactor-plan.md` §2.2 明确写着：

> 模块 **允许** 引用：SharedKernel、Api.Contracts、Infrastructure……模块引用 Infrastructure 是**有意决策**：模块是最外层叶子，需要 `RuoYiJob` 等适配基件。

该决策在"模块化"阶段是合理的（先让模块独立成程序集），但它把"模块需要的编程模型/SPI"与"宿主需要的全部适配器实现"放进了同一个程序集，于是模块化完成后，耦合从"层次"转移到了"程序集"。同文档 `D7` 又写明"不做 Persistence 独立程序集"，而 `DependencyTests.持久化层不得依赖身份通知与序列化` 的注释写着"保证未来可整体平移为独立程序集"——说明拆分条件当时未命中，现在已由 Workflow 的实际问题触发。

---

## 2. 根因分析

| # | 根因 | 表现 |
|---|---|---|
| R1 | **缺少"模块可引用面"概念** | SPI（映射贡献点、安装种子、Job 基类、翻译基类）与实现（Redis/NPOI/AI）同处一个程序集，模块只能整包引用 |
| R2 | **按"目录"而非"可替换边界"组织代码** | 22 个目录混在 1 个项目里，目录之间没有编译期隔离，任何目录都能引用任何包 |
| R3 | **组合根与实现耦合** | `AddRuoYiInfrastructure` 在 300 行内注册 40+ 服务，适配器没有自己的 `AddRuoYiXxx`，无法单独装配/替换 |
| R4 | **契约上移不彻底** | `AggregateEvents`、`OrderByMapper`、`DataScopeType` 本身零基础设施依赖，却留在 Infrastructure / Domain，逼模块向下引用 |
| R5 | **基类承载了实现细节** | `RuoYiJob` 直接依赖 `IFreeSql` 与 `SysJobLog`，基类无法脱离持久化 |
| R6 | **门禁只到类型层** | 没有"程序集-包族"白名单，包泄漏无法被 ArchTests 拦截 |

---

## 3. 设计目标与粒度决策

### 3.1 目标

| 编号 | 目标 | 验收方式 |
|---|---|---|
| G1 | 模块只依赖 1 个薄抽象程序集，不依赖任何适配器 | 模块程序集引用白名单门禁 |
| G2 | 可替换技术族独占程序集（ORM、缓存、文档、身份、AI、运行时平台） | 适配器依赖矩阵门禁 |
| G3 | 组合根只做编排与宿主级启动件（Install/Observability） | `InfrastructureExtensions` 审查 |
| G4 | 模块公共类型签名不出现适配器类型 | 模块引用矩阵（间接即可判定） |
| G5 | 纯结构重构，零行为变化 | OpenAPI schema diff + 黄金报文 + 全量测试 |
| G6 | 死包清零、包只出现在允许项目 | `dotnet list package --include-transitive` 对比 |

### 3.2 原则

1. **依赖倒置**：模块依赖抽象（1 个 SPI 程序集），适配器在宿主侧装配。
2. **一个适配器 = 一个可替换的技术族**：替换 Redis 只换 `RuoYi.Caching.Redis`；替换 Excel/Word/PDF 引擎只换 `RuoYi.Documents` 内对应 Provider，模块零改动。
3. **抽象层单一入口**：模块只认 `RuoYi.Infrastructure.Abstractions`，不再为 4 个 SPI 维护 4 个引用。
4. **不做过渡层**：项目未发布，类型直接搬迁、不留 `TypeForwardedTo`/别名/旧命名空间垫片；编译器负责暴露所有漏改。
5. **组合根只编排**：`AddRuoYiInfrastructure` 按顺序调用各 `AddRuoYiXxx`，具体注册留在适配器。

### 3.3 粒度评估：为什么是 1 抽象 + 6 实现

v1.0 的"4 薄程序集 + 13 适配器"按**依赖闭包**拆，虽然边界纯粹，但项目数与代码量不成比例：

- 4 个薄程序集合计约 15 个类型，却要 4 个项目与 4 套门禁；
- 13 个适配器平均约 15 个文件/项目，其中 `Storage` 仅 3 个文件、`Observability` 仅 2 个文件；
- 模块本来就要用 FreeSql 写仓储、用 Quartz 写 Job，"抽象层合并后多带 Quartz"对模块没有实际成本。

因此 v1.1 的收敛依据是**替换轴 + 依赖重量 + 变更频率**，而不是目录形状：

| 判断维度 | 结论 |
|---|---|
| 抽象层 | 4 个 SPI 的消费者完全一致（模块），依赖只多 FreeSql/Quartz → **合并为 1 个** |
| 必须独立 | ORM（所有适配器的数据基座）、Redis（点名替换轴）、文档能力（Excel/Word/PDF，点名替换轴）、Identity（安全审计面）、Ai（重依赖、可裁剪） |
| 可以合并 | 调度、消息、集成、对象存储、通知、序列化都是"宿主级常驻运行时/集成能力"，且只依赖 Contracts/Domain/Persistence → **合并为 `RuoYi.Platform`** |
| 移入组合根 | Observability（2 个文件、宿主级横切）、Install（编排本来就依赖多数适配器） |

### 3.4 不可合并的硬边界

1. **抽象层不能合进 `Api.Contracts`**：Contracts 的零厂商包门禁禁止 FreeSql / Quartz。
2. **抽象层不能合进 `SharedKernel`**：SharedKernel 零 ORM，且被 Domain 引用。
3. **`Caching.Redis` / `Documents` 不能合进 `Persistence.FreeSql`**：否则 Redis/文档引擎回到"所有人被迫依赖"，替换轴失效。
4. **`Identity` 不并入 `Platform`**：认证/会话是高审计面，独立项目便于审查 diff 与权限边界。
5. **`Ai` 不并入 `Platform`**：依赖树最大、使用率最低，独立才能"删一个 ProjectReference 即裁剪"。

### 3.5 跨适配器环路的消解（评审补充）

按 §4.2 切线后会出现 5 条反向边，必须先用端口/上移消解，否则组合根与适配器成环：

| 反向边（现值） | 成因 | 消解 |
|---|---|---|
| `Persistence → Infrastructure` | `DomainEventOutboxRelay` 直接读组合根的 `InstallStateStore` | `Contracts/Persistence/IInstallStateReader`（`Task<bool> IsInstalledAsync(ct)`）；组合根实现并转发给 `InstallStateStore`，中继按可选端口降级 |
| `Persistence → Platform` | `FreeSqlConfigurator` 注册 `NullIntegrationEventTransport` | 空传输注册移入 `AddRuoYiPlatform`；持久化只依赖 Contracts 端口 |
| `Persistence → Ai` | `ReadModels/Ai` 的用量看板复用 Ai 内的 `AiUsageWindows` | 将 `ReadModels/Ai` 归入 `Persistence.FreeSql.ReadModels/Ai`；`AiUsageWindows` 上移 `Application.Ai`（窗口口径共用）；`Ai` 不依赖 FreeSql |
| `Identity → Platform` | `LoginUserBuilder` 注入 `IIpLocationService` | 端口上移 `Contracts/Integration/IIpLocationService`，实现留 `Platform`；Identity/Platform 均只依赖端口 |
| `Identity → Infrastructure` | `SecretGovernance` 使用 `HostEnvironmentNames` | 纯常量与判定函数上移 `SharedKernel.Constants`；组合根与适配器共用 |

组合根对适配器只保留单向引用；`InstallService.Quartz` 依赖 `Platform.QuartzSchemaInitializer` 属组合根 → 适配器的合法方向。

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
          ┌───────────────────┴────────────────────┐
          │ RuoYi.Infrastructure.Abstractions      │  ← 模块唯一新增引用
          │ 映射 SPI / OrderByMapper / 数据权限      │
          │ RuoYiJob / 安装种子契约 / 翻译基类        │
          └───────────────────┬────────────────────┘
                              │ 仅宿主（Api / JobWorker / 测试组合根）引用
     ┌────────────────────────┴─────────────────────────────┐
     │ 适配器（6）                                            │
     │  Persistence.FreeSql     Caching.Redis                │
     │  Documents               Identity                     │
     │  Ai                      Platform                      │
     │  （Platform = 调度/消息/集成/存储/通知/序列化）          │
     └────────────────────────┬─────────────────────────────┘
          RuoYi.Infrastructure（组合根 + Install + Observability + 空实现）
```

### 4.2 程序集清单

| 程序集 | 位置 | 职责 | 允许依赖 |
|---|---|---|---|
| `RuoYi.SharedKernel` | `src/` | 领域原语 + 新增 `DataScopeType`、`AggregateEvents`/`AggregateEventRegistry`、`RuoYiMetrics` | 不变（BCL + Mediator.Abstractions） |
| `RuoYi.Api.Contracts` | `src/` | 新增 `IJobLogWriter`/`JobLogEntry`、`IIpLocationService`、`IInstallStateReader` 端口；其余不变 | 不变（零基础设施包） |
| `RuoYi.Domain` | `src/` | 系统域聚合 | 不变 |
| `RuoYi.Application` | `src/` | 系统用例 + 管道 | 不变 |
| `RuoYi.Infrastructure.Abstractions` | `src/`（新） | **模块 SPI 合集**：`IEntityMappingContributor`、`EntityMappings`（Map/Register/Validate/ConfiguredTypes）、`OrderByMapper`、`ApplyDataPermissionAsync`/`ApplyDeptDataPermissionAsync`、`RuoYiJob`、JobDataMap 键常量、`StaticSharding`、`IInstallSeedContributor` + 种子 record + `InstallSeedMetadata`/`InstallSeedIdRanges`、`TranslationProviderBase`/`IdLookupTranslationProvider`/`TranslationCacheOptions` | SharedKernel、Api.Contracts；包仅 FreeSql 核心、Quartz、Mediator.Abstractions、Logging/Options 抽象 |
| `RuoYi.Persistence.FreeSql` | `src/`（新） | FreeSqlConfigurator、UnitOfWork、Outbox/Inbox、Snowflake、ReadOnlyDatabase、系统仓储、系统实体映射、ReadModels、Directories、Dictionaries、DataScopeService、DatabaseHealthCheck、安装期建连（`InstallDatabaseFactory`） | SharedKernel、Api.Contracts、Abstractions、Domain、Application |
| `RuoYi.Caching.Redis` | `src/`（新） | RedisService/Connection/PubSub/RateLimiter/CacheAdmin、HybridCache、DistributedLock、RedisHealthCheck、安装期探测（`RedisProbe`） | SharedKernel、Api.Contracts |
| `RuoYi.Documents` | `src/`（新） | **文档能力统一入口**：`Excel/`（NPOI 导出/导入/格式化）、`Pdf/`（PDFsharp-MigraDoc 表格导出/字体解析）、`Common/`（取值/列宽/文件名时区共享）、`Word/`（预留） | SharedKernel、Api.Contracts |
| `RuoYi.Identity` | `src/`（新） | Token/JWT、UserSession、LoginUserBuilder、密码、登录策略、Social/OAuth2 | SharedKernel、Api.Contracts、Application |
| `RuoYi.Ai` | `src/`（新） | MAF/OpenAI/MCP、模型注册表（AI 用量/偏好/读模型在 Persistence） | SharedKernel、Api.Contracts、Domain、Application |
| `RuoYi.Platform` | `src/`（新） | **运行时平台**：Quartz 执行器/监听器/AdoStore/`SysJobLogWriter`、RabbitMq 广播与集成事件传输、MQTT、IP 归属地、Workflow 回调、对象存储、邮件/短信与通知消费者、字段加密与翻译服务；Mqtt/RabbitMq 健康检查 | SharedKernel、Api.Contracts、Domain、Application、Abstractions |
| `RuoYi.Infrastructure` | `src/`（原位瘦身） | **组合根**：`AddRuoYiInfrastructure` 编排、`Configuration/*`、`Context.NullClientInfo`、`Push.NullPushSessionManager`、`Install/*`、`Observability/*` | Persistence.FreeSql、Caching.Redis、Identity、Platform（Ai/Documents 由 Web 宿主装配）+ SharedKernel、Api.Contracts、Domain、Application、Abstractions |

> `RuoYi.Platform` 是"运行时 + 集成"的合并体（约 56 个文件、8+ 厂商包）。这是为控制项目数做的显式取舍；拆分阈值见 §11 与附录 A。

### 4.3 模块可引用面（白名单）

模块程序集（`RuoYi.Modules.*`）**只允许**引用：

- `RuoYi.SharedKernel`
- `RuoYi.Api.Contracts`
- `RuoYi.Infrastructure.Abstractions`
- 第三方：`Mediator.Abstractions`、`FluentValidation`、`FluentValidation.DependencyInjectionExtensions`、`FrameworkReference Microsoft.AspNetCore.App`

**禁止**引用任何适配器与 `RuoYi.Infrastructure`。模块测试项目与示例模块同规则；测试需要真实适配器时，显式引用具体适配器，而不是引用组合根。

### 4.4 模块 API 前后对比（以 Workflow 为例）

| 模块代码 | 现在 | 目标 |
|---|---|---|
| `WorkflowEventTimerJob : RuoYiJob` | `RuoYi.Infrastructure.Scheduling.RuoYiJob`（Quartz + FreeSql + Domain） | `RuoYi.Infrastructure.Abstractions.RuoYiJob`（Quartz + Contracts） |
| `FlowCategoryNameTranslationProvider : IdLookupTranslationProvider` | `RuoYi.Infrastructure.Serialization.Translation.Providers` | `RuoYi.Infrastructure.Abstractions.IdLookupTranslationProvider` |
| `WorkflowEntityMappings : IEntityMappingContributor` | `RuoYi.Infrastructure.Persistence.EntityMappings` | `RuoYi.Infrastructure.Abstractions` |
| `AggregateEvents.MarkSaved(...)` | `RuoYi.Infrastructure.Persistence` | `RuoYi.SharedKernel.Domain` |
| `OrderByMapper.Map<T>(...)` | `RuoYi.Infrastructure.ReadModels` | `RuoYi.Infrastructure.Abstractions` |
| `IInstallSeedContributor` | `RuoYi.Infrastructure.Install` | `RuoYi.Infrastructure.Abstractions` |
| `ApplyDataPermissionAsync(...)`（Demo） | `RuoYi.Infrastructure.Persistence.DataPermission` | `RuoYi.Infrastructure.Abstractions` |

Workflow 的可传递依赖将从"44 个包"收缩为 **FreeSql 核心 + Quartz**；Redis、NPOI、AWSSDK、MQTTnet、OpenAI/MAF/MCP、RabbitMQ、OpenTelemetry 全部移出模块依赖图。

### 4.5 文档能力边界（`RuoYi.Documents`）

`RuoYi.Documents` **不是 Excel 专用程序集**，而是全部文档操作基础设施的统一落点：

```
RuoYi.Documents/
├── Excel/      # NPOI 实现：Exporter/Importer/ColumnMap/日期与格式化
├── Pdf/        # PDFsharp-MigraDoc：Exporter/FontResolver（A4 表格、表头重复、页码；Fonts/ 内置 Noto Sans SC）
├── Common/     # Excel/PDF 共享：取值、字典、展示时区、列宽估算、导出文件名时间戳
└── Word/       # 预留：Docx 渲染/模板/变量替换（引擎按需选择 OpenXml 等）
```

规则：

1. **新增文档格式不新建程序集**：Excel 契约在 `RuoYi.Api.Contracts/Documents/Excel/`；PDF 在 `Api.Contracts/Documents/Pdf/` 增加 `IPdfExporter`。新增 Word 等格式时按同一规则增加端口（如 `IWordExporter`、`IDocumentConverter`），在 `RuoYi.Documents/{Format}/` 增加 Provider，DI 仍在 `AddRuoYiDocuments` 内注册。
2. **契约按格式分层（PDF 已落地）**：`Api.Contracts/Documents/` 是文档契约根目录，共用端口 `IExportNaming` 在根部；
   Excel 专属 `ExcelFile`/`IExcelExporter`/`IExcelImporter` 在 `Documents/Excel/`；PDF 专属 `IPdfExporter`/`PdfFile` 在 `Documents/Pdf/`，
   控制器用 `PdfFile.ContentType`/`FileName` 统一下载出口。
   未引入 `DocumentFile`：两种格式的 MIME 与扩展名都是编译期常量，泛化后仍需按格式分支，且会失去类型约束；
   等出现第三种格式或动态格式列表时再评估。
3. **引擎隔离**：NPOI、OpenXml、PDF 引擎等第三方类型只允许出现在 `RuoYi.Documents` 内部，禁止泄漏到 Contracts、SharedKernel 或模块；替换 Excel 引擎只改 `Excel/` 子目录，替换 PDF 引擎只改 `Pdf/` 子目录。
4. **何时才拆**：仅当某文档引擎引入原生依赖（需独立容器镜像）、许可证冲突、或需要独立部署/独立版本节奏时，才把该格式拆为 `RuoYi.Documents.{Format}`；否则一律留在同一程序集。
5. **配置**：`ExcelOptions`（行数/体积闸门）保留；PDF 已新增 `PdfOptions`（行数/字体/版式）；Word 需要独立闸门时按同一方式新增 Options，均由 `AddRuoYiDocuments` 绑定。

---

## 5. 类型归位清单

### 5.1 上移 SharedKernel

| 类型 | 现位置 | 目标 | 理由 |
|---|---|---|---|
| `DataScopeType`、`DataScopeTypeExtensions` | `Domain/Shared` | `SharedKernel/Domain`（命名空间 `RuoYi.SharedKernel.Domain`） | 纯枚举 + 纯函数；Domain、Persistence、模块共用，放 SharedKernel 才能让模块用数据权限而不引用 Domain |
| `AggregateEvents`、`AggregateEventRegistry` | `Infrastructure/Persistence`、`Persistence/UnitOfWork` | `SharedKernel/Domain` | AsyncLocal 环境注册表只依赖 `IAggregateRoot`/`IDomainEvent`，是领域事件原语 |
| `AggregateEventMetrics` 的计数 | `Infrastructure/Persistence`（`RuoYi.Persistence` Meter） | `SharedKernel/Diagnostics/RuoYiMetrics`（`System.Diagnostics.Metrics`，BCL） | 注册表在 SharedKernel，计数不能反向依赖适配器；Meter 名保持 `RuoYi.Persistence`，Observability 只负责导出 |

> `AggregateEventRegistry.Install/Restore/Track` 的 `internal` 可见性改为 `public`（或 `InternalsVisibleTo` 组合根），因为事务适配器位于另一个程序集。

### 5.2 新增 Contracts 端口

| 类型 | 位置 | 签名要点 |
|---|---|---|
| `IJobLogWriter` | `Api.Contracts/Scheduling` | `Task WriteAsync(JobLogEntry entry, CancellationToken ct)`；`JobLogEntry` 为纯 record（JobName/JobGroup/ExecutorName/JobParams/Status/Message/ExceptionInfo/StartTime/StopTime/CostTime） |

`RuoYiJob` 改造后：

```csharp
// 目标：RuoYi.Infrastructure.Abstractions
public abstract partial class RuoYiJob(
    ILogger logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter) : IJob
{
    // Execute(...) 构造 JobLogEntry 后交给 IJobLogWriter，不再出现 IFreeSql / SysJobLog
}
```

`SysJobLogWriter : IJobLogWriter` 留在 `RuoYi.Platform`（依赖 `IFreeSql` + `SysJobLog`），保留"落库失败只记错误、不影响任务结果"的语义。
迁移面：Demo 的 12 个 Job 与 Workflow 的 `WorkflowEventTimerJob` 构造参数由 `IFreeSql` 改为 `IJobLogWriter`
（不再为写调度日志而注入 ORM），模块 Job 自身需要 ORM 时仍可显式注入 `IFreeSql`。

### 5.3 `RuoYi.Infrastructure.Abstractions` 的合并内容

命名空间统一为 `RuoYi.Infrastructure.Abstractions`（目录按 `Persistence/`、`Scheduling/`、`Install/`、`Translation/` 分区），内容：

- **Persistence SPI**：`IEntityMappingContributor`、`EntityMappings`（`Map<T>`/`Register`/`Validate`/`ConfiguredTypes`/`IgnoredProperties`/`ConfigureEntityMappings`）、`OrderByMapper`、`DataPermissionExtensions`
- **Scheduling SPI**：`RuoYiJob`、`StaticSharding`、`ExecutorNameKey`/`JobParamsKey`/`WfContextKey`/`MaxRetryTimesKey`/`RetryIntervalKey`/`BroadcastDeliveredKey`、`ParseWfContext`/`UpdatePersistedWfContextAsync`
- **Install SPI**：`IInstallSeedContributor`、`ModuleSeedData`、`SeedIdRange`、`SeedBundle`、各 `*Seed` record、`InstallSeedMetadata.SeedVersion`、`InstallSeedIdRanges`
- **Translation SPI**：`TranslationProviderBase`、`IdLookupTranslationProvider`、`TranslationCacheOptions`

**映射状态跨程序集的关键改造**：`EntityMappings` 现为 `static partial`，partial 不能跨程序集。拆分后 Abstractions 只保留"状态 + API"，`ConfigureSystem/ConfigureOutbox/ConfigureInbox` 改为 `RuoYi.Persistence.FreeSql` 内的 `IEntityMappingContributor` 实现；`ConfigureEntityMappings` 入参由"仅模块程序集"改为"核心映射程序集 + 模块程序集"（核心在前），由组合根传入，保持"配置完成即 Validate、漏配即启动失败"的语义不变。

**准入规则**：本程序集只放"模块实现纵向切片必需的 SPI、纯 record/enum、无 I/O 基类"；不得放仓储、读模型、系统服务、配置绑定实现。它是模块 SDK，不是新的 Infrastructure。

### 5.4 健康检查归位

| 检查 | 现位置 | 目标 | 注册方 |
|---|---|---|---|
| `DatabaseHealthCheck` | `Infrastructure/Health` | `RuoYi.Persistence.FreeSql` | `AddRuoYiPersistence` |
| `RedisHealthCheck` | `Infrastructure/Health` | `RuoYi.Caching.Redis` | `AddRuoYiRedis` |
| `MqttHealthCheck` | `Infrastructure/Health` | `RuoYi.Platform` | `AddRuoYiPlatform` |
| `RabbitMqHealthCheck` | `Infrastructure/Health` | `RuoYi.Platform` | `AddRuoYiPlatform` |

组合根不再 `new` 具体检查类型，只调用各适配器扩展；`tags: ["ready"]` 语义不变，Api 侧 `MapHealthChecks` 零改动。

### 5.5 组合根吸收的内容

| 类型 | 去向 | 理由 |
|---|---|---|
| `Install/*`（InstallService、SeedCatalog/Validator/Writer、ModuleSeed*、InstallStateStore、InstallService.Quartz） | `RuoYi.Infrastructure`（组合根） | 安装编排天然依赖多数适配器；放组合根可少一个项目 |
| `Observability/*` | `RuoYi.Infrastructure`（组合根） | 仅 2 个文件，OTel 是宿主级横切；`Program.cs` 直接引用 |
| `NullClientInfo`、`NullPushSessionManager` | `RuoYi.Infrastructure`（组合根） | 非 Web 宿主的兜底，无外部依赖 |
| `NullIntegrationEventTransport` | `RuoYi.Platform` | 传输族的零行为实现 |
| `ConfigConsistencyValidator`、`ConfigFileExtensions`、`HostEnvironmentNames` | `RuoYi.Infrastructure`（组合根） | 双宿主共用，跨全部配置键 |

---

## 6. 目录 → 程序集映射（全量）

| 现目录 / 文件 | 去向 | 说明 |
|---|---|---|
| `Persistence/EntityMappings/IEntityMappingContributor.cs` | `Infrastructure.Abstractions` | SPI；最终落为 `Persistence/EntityMappingAbstractions.cs`（仅接口，无 ORM 类型） |
| `Persistence/EntityMappings/EntityMappings.cs`（公共状态/Map/Validate） | `Persistence.FreeSql` | 注册表/自检与 FreeSql 适配留在持久化适配器（更名 `FreeSqlEntityMappings`） |
| `Persistence/DataPermission/DataPermissionExtensions.cs` | `Infrastructure.Abstractions` | 依赖上移后的 `DataScopeType` |
| `ReadModels/OrderByMapper.cs` | `Infrastructure.Abstractions` | 纯工具 |
| `Scheduling/Semantics/StaticSharding.cs` | `Infrastructure.Abstractions` | 模块静态分片 Job 使用的纯函数 |
| `Scheduling/RuoYiJob.cs` | `Infrastructure.Abstractions` | 构造改 `IJobLogWriter` |
| `Install/IInstallSeedContributor.cs` + 种子 record / ID 段 | `Infrastructure.Abstractions` | 声明与落库分离：契约改收 `ISeedDataAccess`，FreeSql 实现留在组合根；核心 `InstallSeedData` 继续持有种子清单 |
| `Serialization/Translation/Providers/{TranslationProviderBase,IdLookupTranslationProvider}.cs`、`TranslationCacheOptions.cs` | `Infrastructure.Abstractions` | 模块继承用 |
| `Configuration/HostEnvironmentNames.cs` | `SharedKernel.Constants` | 纯常量与判定，Identity 与组合根共用 |
| `Persistence`（其余：FreeSqlConfigurator、UoW、Outbox、Inbox、Snowflake、ReadOnlyDatabase、Repositories、DataPermission 实现、系统映射） | `Persistence.FreeSql` | |
| `ReadModels/*`（含 `ReadModels/Ai`） | `Persistence.FreeSql` | System/Monitor/Tool/Auth/Ai 读模型 |
| `Directories`、`Dictionaries` | `Persistence.FreeSql` | |
| `Caching`、`Health/RedisHealthCheck.cs` | `Caching.Redis` | |
| `Identity`、`Security`、`Social` | `Identity` | |
| `Excel` | `Documents/Excel` | NPOI 导出/导入/命名 |
| `Word`（未来） | `Documents/Word` | 预留：Docx 渲染/模板/转换 |
| `Pdf`（已落地） | `Documents/Pdf` | PDFsharp-MigraDoc 表格导出、字体解析；`Common/` 共享取值 |
| `Ai` | `Ai` | AI 运行时（模型注册表/会话/工具）；读模型随 Persistence |
| `Integration/IpLocation/IIpLocationService.cs` | `Api.Contracts/Integration` | 端口；Identity 与 Platform 只依赖契约 |
| `Integration/IpLocation`（其余） | `Platform` | 实现 |
| `Scheduling`（其余：注册表、Bootstrap、监听器、心跳、AdoStore、`QuartzSchemaInitializer`、重试实现、Rabbit 广播） | `Platform` | 运行时平台；`db/quartz/*.sql` 的 `EmbeddedResource` 随 `QuartzSchemaInitializer` 一并迁入 |
| `Scheduling/JobLogCleanJob.cs`、`JobAuditTriggerListener.cs` | `Platform` | 依赖 Domain 的 JobLog 聚合 |
| `Messaging` | `Platform` | 空传输实现 |
| `Integration/IpLocation`、`Integration/Mqtt`、`Integration/Workflow` | `Platform` | 出站集成 |
| `Storage` | `Platform` | 对象存储 |
| `Notifications`、`Notifications/Sms` | `Platform` | 邮件/短信/事件消费者 |
| `Serialization`（Encryption、TranslationService、内置 Provider） | `Platform` | 加密与翻译实现 |
| `Health/MqttHealthCheck.cs`、`Health/RabbitMqHealthCheck.cs` | `Platform` | |
| `Health/DatabaseHealthCheck.cs` | `Persistence.FreeSql` | |
| `Observability` | `Infrastructure` | 组合根横切 |
| `Install`（其余：InstallService、SeedCatalog/Validator/Writer、ModuleSeed*、InstallStateStore、InstallService.Quartz） | `Infrastructure` | 组合根编排 |
| `Configuration`、`Context`、`Push`、`InfrastructureExtensions.cs` | `Infrastructure` | 组合根 |
| `PackageReference: Elastic.Clients.Elasticsearch`、`Microsoft.IO.RecyclableMemoryStream`、`DotNetCore.CAP*`（4 个） | **删除** | 全仓零消费 |

---

## 7. 程序集-包边界矩阵

### 7.1 RuoYi 程序集依赖矩阵

| 程序集 | 允许引用的 RuoYi 程序集 |
|---|---|
| `RuoYi.Infrastructure.Abstractions` | SharedKernel、Api.Contracts |
| `RuoYi.Persistence.FreeSql` | SharedKernel、Api.Contracts、Domain、Application、Abstractions |
| `RuoYi.Caching.Redis` | SharedKernel、Api.Contracts |
| `RuoYi.Documents` | SharedKernel、Api.Contracts |
| `RuoYi.Identity` | SharedKernel、Api.Contracts、Application |
| `RuoYi.Ai` | SharedKernel、Api.Contracts、Domain、Application |
| `RuoYi.Platform` | SharedKernel、Api.Contracts、Domain、Application、Abstractions、Persistence.FreeSql |
| `RuoYi.Infrastructure`（组合根） | Persistence.FreeSql、Caching.Redis、Identity、Platform + SharedKernel、Api.Contracts、Domain、Application、Abstractions |
| `RuoYi.Modules.*` | 见 §4.3 白名单 |

约束：除 `Persistence.FreeSql` 作为数据基座外，适配器之间不得互相引用（`Platform` 对 `Persistence.FreeSql` 的依赖是调度/通知落库的必要依赖，已在门禁 `InfrastructureBoundaryTests.AdapterReferences` 显式登记；`Ai` 不依赖 FreeSql/Persistence，数据面在 Persistence、窗口计算在 Application）。

### 7.2 第三方包唯一宿主

| 包族 | 唯一允许的程序集 |
|---|---|
| FreeSql、FreeSql.* Provider | `Persistence.FreeSql`；`FreeSql` 核心另允许 `Infrastructure.Abstractions`（仅 `DataPermissionExtensions` 的 `ISelect` 扩展签名）、`Platform`（Quartz 基建与 JobLogWriter）与组合根（事务/注册装配）；映射/种子 SPI 已 ORM 无关，`Identity` 只经 `ILoginUserStore` 契约访问登录数据 |
| StackExchange.Redis、DistributedLock.Redis | `Caching.Redis`（安装期 Redis 探测也在该适配器内） |
| Microsoft.Extensions.Caching.Hybrid | `Caching.Redis`、`Persistence.FreeSql`（数据权限部门子树二级缓存）、`RuoYi.Api`（宿主缓存装配） |
| NPOI、DocumentFormat.OpenXml、`PDFsharp-MigraDoc 6.2.4`（MIT；6.5.0 起 AGPL-3.0，禁止升级） | `Documents`（仅此程序集；引擎类型不得外泄） |
| JWT、BCrypt | `Identity` |
| IdGen | `Persistence.FreeSql`（雪花主键） |
| MAF、Microsoft.Extensions.AI、OpenAI、MCP | `Ai`；`Microsoft.Extensions.AI` 与 `ModelContextProtocol` 另允许 `RuoYi.Api`（宿主内 MCP 服务端） |
| Quartz | `Platform`；另允许 `Infrastructure.Abstractions`（`IJob` 基类）与 `RuoYi.JobWorker`（宿主调度接线/序列化） |
| Microsoft.Data.Sqlite、RabbitMQ.Client、MQTTnet、IP2Region.Net、AWSSDK.S3、BouncyCastle | `Platform` |
| Microsoft.Extensions.Http、Microsoft.Extensions.Http.Resilience | `Identity`（社交登录出站）、`Platform`（工作流回调/短信出站）、`Ai`（模型端点） |
| OpenTelemetry、Serilog、Microsoft.Extensions.Configuration.Json | 组合根；`OpenTelemetry`/`Serilog` 另允许 `RuoYi.Api`、`RuoYi.JobWorker`、`RuoYi.Gateway`（宿主与网关自持管线） |
| Microsoft.Extensions.Diagnostics.HealthChecks | `Persistence.FreeSql`、`Caching.Redis`、`Platform` |
| Mediator.Abstractions | `SharedKernel`、`Api.Contracts`、`Application`、`Domain`、`Infrastructure.Abstractions`、`Persistence.FreeSql`（Inbox/Outbox）、`Identity`、`Ai`、`Platform`（通知消费者）、`Modules.*` |
| Microsoft.Extensions.Logging.Abstractions、Options、DI.Abstractions | 全部项目（框架抽象，不作为厂商包门禁对象） |
| Elastic.Clients.Elasticsearch、RecyclableMemoryStream、DotNetCore.CAP* | **删除** |

> 安装期建连下沉（P2）：`Persistence.FreeSql.Install.InstallDatabaseFactory` 负责按方言创建探测/安装实例，`Caching.Redis.RedisProbe` 负责缓存探测；组合根只保留 `FreeSql` 核心包，不再持有 Provider、`StackExchange.Redis`、`Microsoft.Data.Sqlite`。

---

## 8. 架构门禁设计（`RuoYi.ArchTests`）

### 8.1 新增门禁

1. **`模块只能引用批准的程序集`**
   - 对象：`DependencyTests.ModuleAssemblies`。
   - 规则：`module.GetReferencedAssemblies()` 的 `RuoYi.*` 集合 ⊆ {SharedKernel, Api.Contracts, Infrastructure.Abstractions}；出现适配器或 `RuoYi.Infrastructure` 即失败。
2. **`适配器依赖矩阵`**
   - 对象：§4.2 的 6 个适配器 + 组合根。
   - 规则：`GetReferencedAssemblies()` 同时满足 §7.1 的 RuoYi 允许集与 §7.2 的包族允许集。
   - 实现建议：以 `(程序集名 → 允许的 RuoYi 引用集合, 允许的包名前缀集合)` 字典驱动，避免逐个手写测试。
3. **`适配器不得被核心程序集与模块引用`**
   - 对象：`SharedKernel`/`Contracts`/`Domain`/`Application`/`Modules.*`。
   - 规则：引用的程序集名不得命中适配器集合（`RuoYi.Persistence.FreeSql`、`RuoYi.Caching.Redis`、`RuoYi.Documents`、`RuoYi.Identity`、`RuoYi.Ai`、`RuoYi.Platform`）；`RuoYi.Infrastructure.Abstractions` 不受此限。
4. **`死包与包族唯一宿主`**
   - 读取各 csproj 的 `PackageReference`，与 §7.2 对照；6 个死包出现在任何 csproj 即失败。
5. **`模块命名空间回归`**
   - 模块源码出现 `RuoYi.Infrastructure.`（含 `using`、别名、全名引用）即失败；只允许 `RuoYi.Infrastructure.Abstractions.`。
6. **`门禁实现方式`**
   - 程序集级：`Assembly.GetReferencedAssemblies()` 判 `RuoYi.*` 与适配器集合；
   - 包级：由测试项目定位 `backend/` 根并解析 csproj（与 `SeedDataArchitectureTests` 同一取证方式），
     按 §7.2 的"包前缀 → 允许程序集"字典断言；框架抽象包（Logging/Options/DI.Abstractions）跳过。

### 8.2 改造既有门禁

| 现有门禁 | 改造 |
|---|---|
| `DependencyTests.应用层读侧实现必须在 Infrastructure.ReadModels` | 目标改为 `RuoYi.Persistence.FreeSql.ReadModels`；AI 读模型归 `RuoYi.Ai.ReadModels`（模型注册表内聚） |
| `DependencyTests.所有领域实体必须显式配置映射` / `实体映射必须声明表名主键与列名` / `映射忽略属性必须有效` | `BuildMappedFreeSql()` 的 `ConfigureEntityMappings` 调用改为传入"核心映射程序集（Persistence.FreeSql）+ 模块程序集"；`EntityMappings` 类型 using 改为 `RuoYi.Infrastructure.Abstractions` |
| `DependencyTests.持久化层不得依赖身份通知与序列化` | 该规则并入 §8.1-2 的适配器矩阵（项目级已保证） |
| `DependencyTests.集成事件传输实现必须位于基础设施层` | 命名空间改为 `RuoYi.Platform.Messaging`，程序集改为 `RuoYi.Platform` |
| `LayeringTests` 的 `Assembly Infrastructure` 常量 | 指向 `RuoYi.Infrastructure`（组合根），层间规则不变 |
| `SeedDataArchitectureTests` | 种子契约命名空间改为 `RuoYi.Infrastructure.Abstractions`，`db/seeds` 禁令不变 |
| `TranslationArchitectureTests` | 翻译基类位置改为 `RuoYi.Infrastructure.Abstractions` |
| `ConfigConsumptionArchitectureTests` / `config.manifest.json` | consumer 名称改为新程序集，白名单文件路径不变 |
| `InternalsVisibleTo` | 种子内部定义 → `RuoYi.Infrastructure.Abstractions`；Observability 钩子 → `RuoYi.Infrastructure`；模块测试按需显式引用具体适配器 |

---

## 9. 组合根改造

`RuoYi.Infrastructure/InfrastructureExtensions.cs` 只保留编排：

```csharp
public static IServiceCollection AddRuoYiInfrastructure(
    this IServiceCollection services, IConfiguration configuration, Assembly[]? moduleAssemblies = null)
{
    services.TryAddSingleton(TimeProvider.System);
    services.Configure<DisplayOptions>(...);
    services.Configure<WebOptions>(...);
    services.Configure<SeedsOptions>(...);

    // 仅读取开关决定加密 AOP 挂载；选项绑定与 Validate 归 Platform 适配器
    var encryption = configuration.GetSection("Encryption").Get<EncryptionOptions>() ?? new();

    services.AddRuoYiPersistence(configuration, moduleAssemblies,
        encryption.Enabled ? (fsql, sp) => EncryptFieldAop.Register(fsql, sp.GetRequiredService<EncryptorManager>()) : null);
    services.AddRuoYiRedis(configuration);
    services.AddRuoYiDocuments(configuration);
    services.AddRuoYiIdentity(configuration);
    services.AddRuoYiAi(configuration);
    services.AddRuoYiPlatform(configuration);

    // 分组兜底（无 Web 上下文 / 无 Redis / 无 SSE 宿主）
    services.TryAddSingleton<IClientInfo, NullClientInfo>();
    services.TryAddSingleton<IPushSessionManager, NullPushSessionManager>();
    services.AddScoped<IMessageService, SysMessageService>();
    return services;
}
```

`AddRuoYiInstall` / `AddRuoYiObservability` 仍由宿主显式调用（安装向导与可观测性依赖宿主内容根/服务名）。

保持不变：

- 两个宿主的调用形式与 `AddRuoYiInfrastructure(config, moduleAssemblies)` 签名；
- **调度仍由宿主显式调用** `AddRuoYiScheduling(config, executorAssemblies)`（实现落在 `RuoYi.Platform`），组合根不重复注册；
- 模块装配扩展 `AddRuoYi{Module}Module(IServiceCollection)`；
- `moduleAssemblies` 透传链（映射扫描 / 调度扫描 / 安装种子扫描）；
- 配置加载顺序（`ConfigFileExtensions`）与 `ConfigConsistencyValidator`。

`IBroadcastRouter` 的实现由组合根按 `Scheduling:Broadcast` 开关择一注册：关闭 → `RuoYi.Platform` 的 `InProcessBroadcastRouter`，
开启 → `RuoYi.Platform` 的 `RabbitMqBroadcastRouter`（同一程序集内两个实现，选择逻辑留在组合根，避免双注册导致多播重复）。

---

## 10. 实施步骤

> 全程单分支、无过渡层；每步结束必须 `dotnet build` + `ArchTests` 通过后再进入下一步。

| 步 | 内容 | 验证 | 状态 |
|---|---|---|---|
| S1 | **骨架**：新建 1 个抽象程序集 + 6 个适配器 csproj，加入 `RuoYi.Net.slnx`；`Directory.Packages.props` 同步删除 6 个死包的版本条目 | `dotnet restore` + `build`（空项目） | 已完成（2026-11-23） |
| S2 | **上移公共原语**：`DataScopeType`/Extensions → SharedKernel；`AggregateEvents`/Registry/Metrics → SharedKernel；`HostEnvironmentNames` → SharedKernel；新增 `IIpLocationService`/`IInstallStateReader`/`IJobLogWriter`/`JobLogEntry`；改造 `RuoYiJob` | `build` + `ArchTests`（层间门禁先行） | 已完成（2026-11-23） |
| S3 | **抽抽象程序集**：按 §6 搬 4 类 SPI 文件、namespace 统一为 `RuoYi.Infrastructure.Abstractions`；`EntityMappings` 拆"状态/API + 系统映射贡献者"；同步模块 `using` | `build` + `ArchTests` + `Modules.Demo.Tests` + `Modules.Workflow.Tests` | 已完成（2026-11-23） |
| S4 | **模块切换 + 白名单门禁**：Workflow/Demo 及模块测试移除 `RuoYi.Infrastructure`，改为 §4.3 白名单；新增 §8.1-1/5 门禁 | 全量测试；`dotnet list package --include-transitive` 记录包面收缩 | 已完成（2026-11-23） |
| S5 | **抽适配器**（先叶子后基础）：Documents → Caching.Redis → Ai → Identity → Persistence.FreeSql → Platform；每步拆 `AddRuoYiXxx` 并从组合根移除注册 | 每步 `build` + `ArchTests`；S5 结束全量测试 | 已完成（2026-11-23） |
| S6 | **组合根收口**：`InfrastructureExtensions` 只保留 §9 编排；`Install`/`Observability` 迁入组合根；4 个健康检查归位；空实现归位 | 全量测试 + `/health/ready` 手工冒烟 | 已完成（2026-11-23） |
| S7 | **门禁与文档**：落地 §8 全部新门禁；`config.manifest.json` 同步；更新 `backend/AGENTS.md`、`module-refactor-plan.md` 修订记录；其余历史计划文档追加修订指针 | 门禁全绿 + 文档逐项核对 | 已完成（2026-11-23） |

交付价值分两段：S1–S4 解决模块"整包引用 44 个包"的实证问题（模块包面收缩、编译隔离、包面门禁）；
S5–S6 是宿主侧可替换性与组合根收口。两段都按"每步可构建、门禁全绿"推进，不做跨步半成品。

---

## 11. 风险与对策

| 风险 | 对策 |
|---|---|
| 200+ 文件 namespace 迁移遗漏 | 命名空间 = 程序集名；机械替换后以编译器为准（无垫片，漏改即编译错误）；每步只搬一个技术族 |
| `RuoYi.Platform` 体积膨胀（约 60 文件 / 8 个厂商包） | 设拆分阈值：超过 80 个文件或需要独立部署时，把 `Scheduling` / `Messaging` 拆回独立程序集（见附录 A）；日常用命名空间与包矩阵守住内部边界 |
| 抽象程序集长成"第二基础设施" | §5.3 准入规则 + §8.1-2 包白名单：只允许 FreeSql 核心、Quartz、Logging.Abstractions |
| 适配器互相引用形成新耦合 | §7.1 矩阵 + §8.1-2 门禁；除 `Persistence.FreeSql` 基座外一律红 |
| `AggregateEventRegistry` 跨程序集可见性变化 | `Install/Restore/Track` 提升为 `public` 或精确 `InternalsVisibleTo`；`AggregateEvents` 签名不变，仓储零改动 |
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
3. 模块程序集的可传递包中不再出现：StackExchange.Redis、NPOI、AWSSDK.S3、MQTTnet、Microsoft.Agents.*、Microsoft.Extensions.AI、OpenAI、ModelContextProtocol、RabbitMQ.Client、OpenTelemetry；仅保留 FreeSql 与 Quartz。
4. 模块源码 `using RuoYi.Infrastructure` 为 0；新增白名单门禁可拦截回归。
5. `RuoYi.Infrastructure` 只包含组合根、配置校验、Install、Observability 与两个空实现；不承载 Redis/NPOI/AWS/MQTT/AI 等适配包。
6. OpenAPI schema diff 与黄金报文零变更（纯结构重构，无行为变化）。
7. 每个适配器都有独立 `AddRuoYiXxx`，替换实现只需替换该项目引用与一行装配调用。
8. 模块可传递包面（`dotnet list package --include-transitive`）只保留 FreeSql 与 Quartz 及其传递依赖；
   StackExchange.Redis / NPOI / AWSSDK / MQTTnet / MAF / OpenAI / MCP / RabbitMQ / OpenTelemetry 全部消失。

---

## 13. 影响面清单

| 区域 | 受影响内容 |
|---|---|
| `backend/src/RuoYi.Infrastructure` | 207 个文件迁出，仅留组合根/配置/Install/Observability/空实现；44 个包下放，删除 6 个死包 |
| `backend/src/RuoYi.SharedKernel` | 新增 `DataScopeType`、`AggregateEvents`/Registry、`RuoYiMetrics` |
| `backend/src/RuoYi.Api.Contracts` | 新增 `IJobLogWriter`/`JobLogEntry`、`IIpLocationService`、`IInstallStateReader`；文档契约收敛到 `Documents/Excel`、`Documents/Pdf` 与根部 `IExportNaming`（见 §4.5） |
| `backend/modules/RuoYi.Modules.Demo` | 移除 Infrastructure 引用；映射/排序/数据权限/Job 基类改用 `Infrastructure.Abstractions` |
| `backend/modules/RuoYi.Modules.Workflow` | 同上（6 处类型引用） |
| `backend/hosts/RuoYi.Api` / `backend/workers/RuoYi.JobWorker` | 保持 `AddRuoYiInfrastructure` 与 `AddRuoYiScheduling` 调用；如直接使用某适配器类型则改用对应程序集 |
| `backend/tests/RuoYi.ArchTests` | 新增 5 条门禁（`InfrastructureBoundaryTests`），改造 9 处既有断言 |
| `backend/tests/RuoYi.Modules.*.Tests` | 直接引用所需适配器（Sqlite Provider 等） |
| `backend/appsettings*.json` / `config.manifest.json` | 无配置键变化；manifest 的 consumer 名称更新 |
| `docs/module-refactor-plan.md` | 废止 §2.2"模块允许引用 Infrastructure"，§D3/§D6/§5 引用面同步 |
| `backend/AGENTS.md` | 解决方案结构、分层表、模块范式的引用面、文档索引 |

---

## 14. 与既有决策的关系

1. **废止** `module-refactor-plan.md` §2.2 "模块允许引用 Infrastructure"；模块改为只引用 §4.3 白名单。
2. **推进** `module-refactor-plan.md` §D7 "不做 Persistence 独立程序集"——本文将其提前为
   `RuoYi.Infrastructure.Abstractions`（含 Persistence SPI）+ `RuoYi.Persistence.FreeSql` 两级。
3. **保持** `DependencyTests.持久化层不得依赖身份通知与序列化` 的意图，守护手段从"命名空间断言"升级为"程序集-包矩阵"。
4. **不改** `aggregate-event-registry-plan.md` 的干涉语义（仓储零 `IUnitOfWork`、根提交后派发），只把 `AggregateEvents` 门面搬到 SharedKernel。
5. **不改** Excel 的行为与线协议；实现收敛到 `RuoYi.Documents/Excel`，契约在 `Api.Contracts/Documents/Excel`；
   PDF 按格式在 `Api.Contracts/Documents/Pdf` 提供 `IPdfExporter`/`PdfFile`，共用 `Api.Contracts/Documents/IExportNaming`，未提前泛化 `DocumentFile`；Word 落地时同规则。
6. **其余历史计划文档**：`aggregate-event-registry-plan.md`、`dotnet10-migration-plan.md`、`module-seed-refactor-plan.md`、
   `transaction-refactor-plan.md`、`translation-remediation-plan.md` 中"模块已引用 Infrastructure"的表述属于历史快照；
   S7 统一追加修订指针（指向本文），不重写历史结论。

---

## 15. 开放问题（不影响本次定稿）

1. **`RuoYi.Infrastructure` 是否保留名称**：保留可复用现有 ArchTests 锚点与文档引用；若后续希望更中性，可改名 `RuoYi.Composition`，本次不做。
2. **安装种子/映射契约去 FreeSql（已完成）**：`IInstallSeedContributor.SeedAsync` 改为 `ISeedDataAccess`，模块映射改为 `IEntityMappingContext`，抽象程序集不再向模块暴露 ORM 类型。`FreeSql` 包仍保留在 `Infrastructure.Abstractions`，仅因模块读模型所需的 `DataPermissionExtensions`（`ISelect` 扩展）属于 FreeSql-typed 能力；彻底移除需先改造模块读模型的查询抽象。
3. **Elasticsearch 能力**：当前包无消费点，已列为删除；若后续引入检索能力，应新建 `RuoYi.Search.Elasticsearch` 适配器，而不是回填到 Platform。

## 16. 评审结论（2026-11-23）

| 视角 | 结论 | 处置 |
|---|---|---|
| 产品 | 问题真实：模块为 6 个 SPI 类型拖入 44 个包；方案必要：不拆分则模块化只完成"程序集化"，没有"依赖隔离"；本次是纯结构重构，无用户可见行为变化 | S1–S4 优先交付模块包面收缩；S5–S6 为宿主可替换性收益 |
| 架构 | 目标依赖图可闭环；5 条反向边已逐条消解（§3.5）；`Platform` 是显式取舍，保留拆分阈值；契约层不提前泛化 `DocumentFile` | §3.5/§4.5/§7.2 已修订 |
| 资深 | 无隐藏重复实现；三处纠正：`IdGen` 随雪花主键归 `Persistence.FreeSql`（不是 Identity）、`HybridCache` 需同时允许 `Persistence.FreeSql`、`JobExecutorAttribute` 留在 SharedKernel | §7.2 已勘误 |
| 质量 | 可落地：程序集引用门禁 + csproj 包矩阵 + 映射贡献者门禁 + ContractTests 黄金报文 + 离线集成 + `/health/ready` 冒烟；裁剪演练在拆分后重跑一次 | 验收见 §12；门禁见 §8 |

### 修订记录

| 版本 | 日期 | 变更 |
|---|---|---|
| v1.3 | 2026-11-23 | 四维评审：新增 §3.5 五条反向边消解；修正 `ReadModels/Ai` 归属矛盾、`IdGen`/`HybridCache`/`Http.Resilience` 包宿主、`JobExecutorAttribute` 位置；撤回契约层 `DocumentFile` 提前泛化；新增 §16 评审结论与执行状态列。 |
| v1.4 | 2026-11-23 | S1–S7 全部落地：1 抽象 + 6 适配器 + 组合根拆分完成，模块引用面收敛为 `RuoYi.Infrastructure.Abstractions`；§7.1/§7.2 按实际引用与包宿主（`Platform`→Application、FreeSql/Quartz/Serilog 多宿主）校正；新增 `InfrastructureBoundaryTests` 5 条门禁（矩阵、反向引用、包唯一宿主、死包、命名空间回归）；§10 状态全部置为完成。 |
| v1.5 | 2026-11-23 | 文档契约目录收敛：`Api.Contracts/Excel` 迁入 `Api.Contracts/Documents/Excel`，PDF 契约迁入 `Documents/Pdf`，共用文件名端口重命名为 `IExportNaming` 并落在 `Documents/` 根部；§4.5 规则与 §14 关系同步修正。 |

---

## 附录 A：粒度取舍与拆分阈值

| 方案 | 程序集数 | 优点 | 缺点 |
|---|---|---|---|
| v1.0：4 抽象 + 13 适配器 | 18 | 边界最纯、最小特权 | 项目数与代码量不匹配、门禁与文档成本高 |
| **v1.1：1 抽象 + 6 实现（本文）** | **10** | 模块引用面最简；保留 ORM/Redis/文档 三个硬替换轴 | `Platform` 偏大（约 60 文件） |
| 激进：1 抽象 + 3 实现 | 6 | 项目最少 | 会把 Redis/文档 或 Identity/AI 合并，破坏替换轴与裁剪能力 |

**文档能力拆分阈值**（`RuoYi.Documents` 内部再拆）：仅当某引擎引入原生依赖（需独立容器镜像）、许可证冲突、或需要独立部署/独立版本节奏时，拆为 `RuoYi.Documents.{Format}`；其余情况保持单程序集、按格式目录隔离。

**Platform 何时再拆**（满足任一即拆）：

1. 文件数 > 80，或单个程序集的包族 > 8 个；
2. 调度、消息、存储、通知中任一需要独立部署/独立版本节奏；
3. 该程序集开始被模块直接引用（门禁已阻止，出现即说明分层退化）；
4. 单次构建时间或测试反馈时间成为瓶颈。

拆分时优先把 `Scheduling` 与 `Messaging` 拆出，因为二者依赖最独立、替换诉求最高。