# ADR-0001：模块化单体 + 限界上下文四层 + 纵向切片

- 状态：Accepted
- 日期：2026-12-24

## 决策

采用 **模块化单体（Modular Monolith）**，以 **8 个限界上下文（Bounded Context）** 为强边界。每个上下文内部采用 **`Domain / Application / Infrastructure / Api` 四层 + `Contracts` 契约项目**，有业务定时任务的上下文另加 **`Jobs` 项目**；业务用例在 Application 内按 `Features/{UseCase}/` **纵向切片**组织。

### 上下文清单（8 个，固定）

1. `Identity`：认证、用户、角色、权限、菜单、会话、客户端、社交登录、资源授权（`ResourceGrant` 与资源访问上下文判定）、部门/岗位/组织树。
2. `Platform`：字典、参数、编号、通知业务、日志、敏感词、代码生成（GenTable）、OSS 配置与文件元数据、定时任务与调度日志（`SysJob`/`SysJobLog`）及其业务工具。
3. `Workflow`：BPMN 式流程定义、实例、任务、表单、委托、触发器。
4. `Documents`：文档业务（不含 OCR 技术引擎）。
5. `AiGovernance`：AI 治理资产、配额与工具提案（详见 ADR-0007）。
6. `AiConversation`：AI 对话、记忆与偏好（详见 ADR-0007）。
7. `AiOrchestration`：AI DSL 编排、自动运行与工具目录运行时（详见 ADR-0007）。
8. `AiKnowledge`：知识库、索引与检索（详见 ADR-0007）。

**部门/岗位归 `Identity`**：与用户、角色、权限同属身份聚合边界，用户写入与用户画像查询在 `Identity` 内同一事务完成。`Platform` 与 `Identity` 之间只允许经 `Platform.Contracts` 查询配置（如初始密码参数），`Platform` 不反向引用 `Identity` 契约，保证依赖无环。

### 根目录与命名（纳入 `backend/` 继承 TFM 与 CPM）

所有 2.0 生产代码放在 `backend/src/` 下，**自动继承** `backend/Directory.Build.props`（`TargetFrameworks: net10.0;net11.0`、分析器、`MediatorEnableSourceGenerator=false`）与 `backend/Directory.Packages.props`（CPM）。测试放在 `backend/tests/` 下（**不放 `backend/src/tests`**），解决方案文件仍为 `backend/MudAdmin.slnx`。

- **csproj 文件名、`AssemblyName`、`RootNamespace` 三者必须完全一致，且以 `MudAdmin.` 开头**（满足 `BrandNamingArchitectureTests` 与 `InstallSeedingBoundaryTests`）。
- 目录布局只允许 `backend/src/{BuildingBlocks,SharedInfrastructure,Contexts,Hosts}` 四类根，禁止旧式 `backend/src/MudAdmin.*` 平铺路径（`DirectoryLayoutArchitectureTests`）。

```text
backend/
├── MudAdmin.slnx
├── src/
│   ├── BuildingBlocks/                            # L0（5 个项目）
│   │   ├── SharedKernel/MudAdmin.SharedKernel.csproj                # 由 1.0 git mv 原地移动
│   │   ├── Cqrs/MudAdmin.Cqrs.csproj
│   │   ├── Persistence.Abstractions/MudAdmin.Persistence.Abstractions.csproj
│   │   ├── Messaging.Abstractions/MudAdmin.Messaging.Abstractions.csproj
│   │   └── Platform.Abstractions/MudAdmin.Platform.Abstractions.csproj
│   ├── SharedInfrastructure/                      # L1（14 个项目，程序集 MudAdmin.SharedInfra.{Adapter}）
│   │   ├── Persistence.FreeSql/MudAdmin.SharedInfra.Persistence.FreeSql.csproj
│   │   ├── Caching.Redis/MudAdmin.SharedInfra.Caching.Redis.csproj
│   │   ├── Messaging/MudAdmin.SharedInfra.Messaging.csproj
│   │   ├── Storage/MudAdmin.SharedInfra.Storage.csproj
│   │   ├── DocumentProcessing/MudAdmin.SharedInfra.DocumentProcessing.csproj
│   │   ├── DocumentProcessing.Ocr/MudAdmin.SharedInfra.DocumentProcessing.Ocr.csproj
│   │   ├── Integration/MudAdmin.SharedInfra.Integration.csproj
│   │   ├── Notifications/MudAdmin.SharedInfra.Notifications.csproj
│   │   ├── Translation/MudAdmin.SharedInfra.Translation.csproj
│   │   ├── Scheduling.Quartz/MudAdmin.SharedInfra.Scheduling.Quartz.csproj
│   │   ├── Ai.Providers/MudAdmin.SharedInfra.Ai.Providers.csproj
│   │   ├── Ai.Tooling/MudAdmin.SharedInfra.Ai.Tooling.csproj
│   │   ├── Http.Outbound/MudAdmin.SharedInfra.Http.Outbound.csproj
│   │   └── Seeding/MudAdmin.SharedInfra.Seeding.csproj
│   ├── Contexts/
│   │   ├── Identity/
│   │   │   ├── Domain/MudAdmin.Contexts.Identity.Domain.csproj
│   │   │   ├── Contracts/MudAdmin.Contexts.Identity.Contracts.csproj
│   │   │   ├── Application/MudAdmin.Contexts.Identity.Application.csproj
│   │   │   ├── Infrastructure/MudAdmin.Contexts.Identity.Infrastructure.csproj
│   │   │   ├── Api/MudAdmin.Contexts.Identity.Api.csproj
│   │   │   └── Jobs/MudAdmin.Contexts.Identity.Jobs.csproj          # 有业务 Job 才有此项目
│   │   ├── Platform/ ...                                            # 同模板
│   │   ├── Workflow/ ... / Documents/ ...
│   │   └── AiGovernance/ AiConversation/ AiOrchestration/ AiKnowledge/（同模板）
│   └── Hosts/
│       ├── MudAdmin.Api/ MudAdmin.JobWorker/ MudAdmin.AiWorker/ MudAdmin.Worker/ MudAdmin.AppHost/
│       ├── Hosting/MudAdmin.Hosting.csproj                          # L3 共享组合库
│       └── Install/MudAdmin.Install.csproj                          # L3 安装向导包（仅 Api 与测试引用）
└── tests/
    ├── MudAdmin.Architecture.Tests/                                 # 2.0 目标架构门禁（与 1.0 MudAdmin.ArchTests 并行过渡）
    ├── MudAdmin.Contexts.Identity.Tests/                            # 按上下文组织测试工程
    └── MudAdmin.ContractTests/                                      # 保留原名与 Baselines 路径
```

> 门禁过渡：`MudAdmin.Architecture.Tests` 守护 2.0 目标边界；1.0 的 `MudAdmin.ArchTests` 在重构期继续守护未迁移代码。Phase 5 合并去重并只保留一套全局架构门禁（同步更新 `TestSuiteManifestArchitectureTests` 与本文档）。本文统一以 `MudAdmin.Architecture.Tests` 指代 2.0 新门禁工程。

### 上下文内部各项目的职责与依赖（硬约束）

| 项目（命名空间后缀） | 内容 | 允许 ProjectReference / 包引用 | 禁止 |
|---|---|---|---|
| `Domain` | 聚合、实体、值对象、领域服务、领域事件（`...Event` 后缀） | 仅 L0 `MudAdmin.SharedKernel` | 仓储接口、ORM/FreeSql、其他上下文程序集 |
| `Contracts` | 跨上下文 `Command`/`Query` 消息 record、集成事件、`public` 跨上下文 SPI 接口（非通用的上下文专属 SPI）、必要共享只读契约 DTO、**跨上下文批量只读查询（入参 ID 集合/过滤条件，返回纯 DTO 字典/列表）** | 仅 L0（`SharedKernel`/`Messaging.Abstractions` 等）及白名单内其他上下文 `.Contracts`（DAG 无环，见 ADR-0003） | 引用 `Domain` 实体、FreeSql、业务 Handler；通用 AI 工具 SPI 不放上下文（放 L0 `Platform.Abstractions.AiTooling`） |
| `Application` | `Features/{UseCase}/`：本地或跨上下文 Command/Query（跨上下文消息 record 本体在 `Contracts`，此处放 Handler）、Handler、Validator、内部端口（仓储/`I{UseCase}Reader` 读端口）、API Request/Response DTO（与用例同目录） | 本上下文 `Domain`+`Contracts`；其他上下文 `.Contracts`（白名单内）；L0（`Cqrs`、`Persistence.Abstractions`、`Platform.Abstractions`）；`Mediator.Abstractions` | FreeSql（`using FreeSql`/`ISelect`/`IFreeSql`/`IAdo`）、`new HttpClient`/`IHttpClientFactory`/`Microsoft.Extensions.Http`、L1 项目、其他上下文的 `Domain/Application/Infrastructure/Jobs/Api` |
| `Infrastructure` | 仓储实现、`{UseCase}Reader` 读端口 FreeSql 实现、`Persistence/EntityMappings.*`、`Persistence/Queries/`、`Seeding/`（`IInstallSeedContributor` 种子声明）、跨上下文 SPI 中属于持久化侧的实现、本上下文登记的技术适配（如 `Identity.Infrastructure` 的 BCrypt/JWT/SkiaSharp 验证码） | 本上下文 `Domain`/`Application`/`Contracts`；FreeSql NuGet 包；L0；**仅包白名单登记的上下文专属包（见 ADR-0003 §2.1）** | L1 项目（L1 能力一律注入 L0 端口使用）、`Microsoft.Extensions.Http`/`Microsoft.Extensions.Http.Resilience`/`Npgsql`/`Microsoft.Extensions.AI` 实现包、其他上下文 `Domain/Infrastructure`、自建 `FreeSqlBuilder` 新根实例、跨上下文 Join/读他上下文表 |
| `Api` | Controller（实现 `ISender` 调用）、上下文 MVC 配置、`public static Assembly Assembly` 标记 | 本上下文 `Application`（+`Contracts`）；ASP.NET Core MVC 框架引用 | 引用 `Infrastructure`、写业务逻辑、直接操作 FreeSql |
| `Jobs`（可选） | 业务定时任务执行器（实现 L0 `Platform.Abstractions.Scheduling` 的 Quartz-free 任务基类/`IJobExecutor` 契约，标注 `[JobExecutor]`），薄壳调用本上下文 Application 用例；不直接继承 `Quartz.IJob` | 本上下文 `Application`/`Contracts` + L0 | 定义 Message/Handler（`EventOwnershipArchitectureTests` 语义保留）、引用其他上下文非 `Contracts` 程序集、引用 Quartz NuGet 或任何 L1 项目（`Quartz.IJob` 适配由 L1 `Scheduling.Quartz` 的 `QuartzJobAdapter` 承担，见 ADR-0006 §3.2） |

**Jobs 与 Quartz 解耦（落地方案）**：`JobExecutorAttribute`、`IJobRetryPolicy`、`IJobLogWriter`、`JobExecutionResult`、`MudAdminJob`（原 `Infrastructure.Abstractions/Scheduling`、`Api.Contracts/Scheduling`）拆为 L0 `Platform.Abstractions.Scheduling` 的纯契约基类 `MudAdminJobBase`（`ExecuteAsync(JobRunContext, CancellationToken)`、重试/日志/上下文键常量，**零 Quartz 引用**，日志用 `ILogger` 抽象）；L1 `Scheduling.Quartz` 提供 `QuartzJobAdapter : Quartz.IJob`（唯一持有 `IJobExecutionContext`/`JobDataMap` 映射逻辑，按 `[JobExecutor]` 发现 L0 执行器并驱动重试/终态落库），`IJobLogWriter` 实现由 `Platform.Infrastructure` 经 L0 端口注入（`sys_job_log` 属 Platform 业务，不写进 L1 引擎）；各业务 `Jobs` 项目（Workflow/Documents/AiKnowledge/AiOrchestration/Platform 的引擎维护任务等）仅引用 L0 + 本上下文 `Application`。`SchedulingConfigArchitectureTests` 断言所有 `[JobExecutor]` 类型的基类/接口来自 L0 且 `Jobs` 程序集不含 `Quartz` 命名空间引用。

**L0~L3 之间依赖矩阵**（与 ADR-0000 §七 完全一致）：

- L2 任何项目**禁止 `ProjectReference` 任何 L1 项目**（`MudAdmin.SharedInfra.*`），也禁止引用 L3。`Infrastructure` 使用 FreeSql 通过 L1 引擎在 L3 注入的同一个 `IFreeSql`（Scoped 代理，自动加入当前 UoW）完成持久化。
- L3 Hosts **按需引用**上下文（引用哪些上下文由宿主能力矩阵决定，Worker 绝不引用任何 `.Api` 或加载 Web Controller），并引用 L0、所需 L1 与 `MudAdmin.Hosting`/`MudAdmin.Install`（按宿主职责）。

### 纵向切片（Features）

```text
Identity.Application/
  Features/
    CreateUser/
      CreateUserCommand.cs          # 若仅本上下文用例，record 定义于此
      CreateUserCommandHandler.cs
      CreateUserValidator.cs
      CreateUserRequest.cs          # API 入参 DTO，与用例同目录（无 Bo 后缀）
    GetUserDetail/
      GetUserDetailQuery.cs
      GetUserDetailHandler.cs       # 只依赖 IUserDetailReader 端口
      IUserDetailReader.cs          # 读端口（或放 Application/Ports，单用例优先就近）
      UserDetail.cs                 # 读模型 DTO，同时作为响应 DTO 或映射为 UserDetailResponse
    GetUserDetail 的 FreeSql 实现：Identity.Infrastructure/Persistence/Queries/GetUserDetailReader.cs
```

跨上下文同步调用的 Command/Query record 定义在**处理方上下文的 `Contracts`** 中，Handler 仍在处理方 `Application` 中实现；调用方 `Application` 引用对方 `Contracts` 并通过 `ISender` 发送。宿主 `AddMediator` 的 `options.Assemblies` 必须以编译期 `typeof(...)` 常量同时包含处理方 `Application` 与相关 `Contracts` 程序集标记（Mediator 3.0.2 源生成器在编译期解析，不可传 `static readonly` 数组/变量；见 ADR-0003 §1 / ADR-0005）。

## 约束

- **跨上下文读取**：只允许提供方 `Contracts` 的批量只读查询/SPI（由提供方应用 DataScope 与权限），或由集成事件维护的本地投影副本；**禁止**同库 Join、子查询、视图或其他形式直接读取他上下文表（`ContextDataOwnershipArchitectureTests` 按实体映射归属扫描原始 SQL 表名与跨上下文实体引用）。
- **包白名单**：每个项目 csproj 的 `PackageReference` 必须精确命中白名单（ADR-0003 §2.1，`LayerPackageArchitectureTests`）；新增依赖须同次更新白名单并评审，禁止各上下文自行引入 HTTP/ORM 客户端/模型 SDK。
- **出站 HTTP**：L2 一律注入 L0 `IOutboundHttpClient`（实现于 L1 `Http.Outbound`），禁止 `new HttpClient`/`IHttpClientFactory`。
- **可见性**：跨程序集后原有 `internal` 辅助类必须逐切片审计：要么移入唯一使用它的程序集，要么改为接口公开的 `public` 实现细节；**禁止用 `InternalsVisibleTo` 打通上下文之间或跨层边界**，`InternalsVisibleTo` 只允许指向本上下文对应的测试程序集。各 Handler/消息/SPI 实现类显式声明 `public`。
- **兼容**：项目未发布，无需兼容老 API 的 C# DTO 类名，但**路由、HTTP 方法、权限码与对外 JSON 字段保持不变**（见 ADR-0003）。
- **测试工程**：`MudAdmin.Architecture.Tests` 守护 2.0 目标边界；1.0 的 `MudAdmin.ArchTests` 在重构期继续守护未迁移代码；Phase 5 合并去重为单一全局架构门禁并同步 `TestSuiteManifestArchitectureTests`。

## 关联

- ADR-0000（总览矩阵与归属映射）、ADR-0002（CQRS 与事务）、ADR-0003（契约归属）、ADR-0004（持久化）、ADR-0005（门禁与测试）。
