# ADR-0001：采用模块化单体 + 限界上下文四层 + 纵向切片

- 状态：Accepted（评审修订版）
- 日期：2026-12-24
- 修订：2026-12-24（按架构评审结论统一修订）
- 决策者：系统架构组

## 背景

1.0 将「系统管理域」与「业务模块」用两套规则实现：`Workflow/DocumentLibrary/AIKnowledge/AiOrchestration`（及 `Demo`）是独立三件套（`Api/Core/Jobs`），而 `System`（RBAC/菜单/部门/岗位/字典/配置/监控/消息/编号/存储/AI 治理）整块塞进 framework 的 `Domain`、`Application`、`Api.Contracts`、`Persistence.FreeSql` 四个通用程序集，46 个 `*Controller.cs` 又集中在 `hosts/MudAdmin.Api`。后果：

- 框架程序集无法"零业务"，不能干净复用；
- 聚合边界失真（非测试代码 47 个 `IAggregateRoot` 实现类）；
- 同一业务横跨多个通用程序集，改一处牵动全身；
- 新人无法用统一范式理解项目。

## 决策

采用 **模块化单体（Modular Monolith）**，以 **8 个限界上下文（Bounded Context）** 为强边界。每个上下文内部采用 **`Domain / Application / Infrastructure / Api` 四层 + `Contracts` 契约项目**，有业务定时任务的上下文另加 **`Jobs` 项目**；业务用例在 Application 内按 `Features/{UseCase}/` **纵向切片**组织。

### 上下文清单（8 个，固定）

1. `Identity`：认证、用户、角色、权限、菜单、会话、客户端、社交登录、部门/岗位/组织树。
2. `Platform`：字典、参数、编号、通知业务、日志、敏感词、代码生成（GenTable）、OSS 配置与文件元数据、定时任务与调度日志（`SysJob`/`SysJobLog`）及其业务工具。
3. `Workflow`：BPMN 式流程定义、实例、任务、表单、委托、触发器。
4. `Documents`：文档业务（不含 OCR 技术引擎）。
5. `AiGovernance`：AI 治理资产、配额与工具提案（详见 ADR-0007）。
6. `AiConversation`：AI 对话、记忆与偏好（详见 ADR-0007）。
7. `AiOrchestration`：AI DSL 编排、自动运行与工具目录运行时（详见 ADR-0007）。
8. `AiKnowledge`：知识库、索引与检索（详见 ADR-0007）。

**部门/岗位并入 `Identity` 而非独立上下文的理由**：1.0 `SysDept*` 本就在 `Application/System/Rbac/`；`AddSysUserCommandHandler`（`SysUserCommands.cs` L184-210）在同一事务内直接调用 `ISysDeptRepository`/`ISysPostReader`/`ISysConfigRepository`；`SysUserProfileQueryHandler.cs`（L29-33）对 `SysPost`/`SysUserPost` 做 `LeftJoin`。若拆成独立上下文，要么制造跨上下文联表违规，要么把一次用户写入拆成跨上下文最终一致事务，收益不抵复杂度。`Platform` 与 `Identity` 之间只允许经 `Platform.Contracts` 查询配置（如初始密码参数），`Platform` 不反向引用 `Identity` 契约，保证依赖无环。

### 根目录与命名（纳入 `backend/` 继承 TFM 与 CPM）

所有 2.0 生产代码放在 `backend/src/` 下，**自动继承** `backend/Directory.Build.props`（`TargetFrameworks: net10.0;net11.0`、分析器、`MediatorEnableSourceGenerator=false`）与 `backend/Directory.Packages.props`（CPM）。测试放在 `backend/tests/` 下（**不放 `backend/src/tests`**），解决方案文件仍为 `backend/MudAdmin.slnx`。

- **csproj 文件名、`AssemblyName`、`RootNamespace` 三者必须完全一致，且以 `MudAdmin.` 开头**（满足 `BrandNamingArchitectureTests` 与 `InstallSeedingBoundaryTests`）。
- 1.0 旧规则 `DirectoryLayoutArchitectureTests` 禁止整个 `backend/src` 目录，Phase 0 必须同次改写为：允许 `backend/src/{BuildingBlocks,SharedInfrastructure,Contexts,Hosts}`，继续禁止旧式 `backend/src/MudAdmin.*` 平铺路径。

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
│   ├── SharedInfrastructure/                      # L1（13 个项目，程序集 MudAdmin.SharedInfra.{Adapter}）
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

> 测试工程过渡安排：`MudAdmin.Architecture.Tests` 守护 2.0 目标边界；1.0 的 `MudAdmin.ArchTests` 在重构期继续守护未迁移代码。Phase 5 合并去重并只保留一套全局架构门禁（届时若保留 `MudAdmin.ArchTests` 名称亦可，但必须同步更新 `TestSuiteManifestArchitectureTests` 与本目录文档）。本系列文档统一以 `MudAdmin.Architecture.Tests` 指代 2.0 新门禁工程。

### 上下文内部各项目的职责与依赖（硬约束）

| 项目（命名空间后缀） | 内容 | 允许 ProjectReference / 包引用 | 禁止 |
|---|---|---|---|
| `Domain` | 聚合、实体、值对象、领域服务、领域事件（`...Event` 后缀） | 仅 L0 `MudAdmin.SharedKernel` | 仓储接口、ORM/FreeSql、其他上下文程序集 |
| `Contracts` | 跨上下文 `Command`/`Query` 消息 record、集成事件、`public` 跨上下文 SPI 接口（如 `IAiToolActionExecutor`）、必要共享只读契约 DTO | 仅 L0（`SharedKernel`/`Messaging.Abstractions` 等）及白名单内其他上下文 `.Contracts`（DAG 无环，见 ADR-0003） | 引用 `Domain` 实体、FreeSql、业务 Handler |
| `Application` | `Features/{UseCase}/`：本地或跨上下文 Command/Query（跨上下文消息 record 本体在 `Contracts`，此处放 Handler）、Handler、Validator、内部端口（仓储/`I{UseCase}Reader` 读端口）、API Request/Response DTO（与用例同目录） | 本上下文 `Domain`+`Contracts`；其他上下文 `.Contracts`（白名单内）；L0（`Cqrs`、`Persistence.Abstractions` 等）；`Mediator.Abstractions` | FreeSql（`using FreeSql`/`ISelect`/`IFreeSql`/`IAdo`）、L1 项目、其他上下文的 `Domain/Application/Infrastructure/Jobs/Api` |
| `Infrastructure` | 仓储实现、`{UseCase}Reader` 读端口 FreeSql 实现、`Persistence/EntityMappings.*`、`Persistence/Queries/`、`Seeding/`（`IInstallSeedContributor` 种子声明）、跨上下文 SPI 中属于持久化侧的实现 | 本上下文 `Domain`/`Application`/`Contracts`；FreeSql NuGet 包；L0 | L1 项目（L1 能力一律注入 L0 端口使用）、其他上下文 `Domain/Infrastructure`、自建 `FreeSqlBuilder` 新根实例 |
| `Api` | Controller（实现 `ISender` 调用）、上下文 MVC 配置、`public static Assembly Assembly` 标记 | 本上下文 `Application`（+`Contracts`）；ASP.NET Core MVC 框架引用 | 引用 `Infrastructure`、写业务逻辑、直接操作 FreeSql |
| `Jobs`（可选） | 业务定时任务 `[JobExecutor]` 薄壳，调用本上下文 Application 用例 | 本上下文 `Application` | 定义 Message/Handler（`EventOwnershipArchitectureTests` 语义保留）、引用其他上下文非 `Contracts` 程序集 |

**L0~L3 之间依赖矩阵**（与 ADR-0000 §2.7 完全一致）：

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

跨上下文同步调用的 Command/Query record 定义在**处理方上下文的 `Contracts`** 中，Handler 仍在处理方 `Application` 中实现；调用方 `Application` 引用对方 `Contracts` 并通过 `ISender` 发送（宿主 `AddMediator` 的 `options.Assemblies` 必须包含处理方 `Application` 程序集标记）。

## 理由

- **边界即程序集、程序集即门禁**：上下文程序集隔离，把 1.0「靠约定维持的边界」变成「靠编译期引用与 ArchTests 维持的边界」。
- **Contracts 独立成项目**：使 L2→L2 的唯一同步/事件契约引用（`*.Contracts`）不会顺带把对方 `Domain` 或 `Application` 拉进依赖图。
- **纵向切片降低改动面**：一个用例的增删集中在一个目录，消除 556 行单文件堆叠。
- **保留多宿主切片部署**：执行端只装自己运行的上下文与 L1 适配器，避免 Worker 加载 Web 控制器和 OCR 原生模型。

## 影响

- 正面：框架纯净化、聚合边界清晰、每上下文可独立测试与演进。
- 代价：Phase 2/2.x 涉及大量 `git mv` 与命名空间调整；跨程序集后原有 `internal` 辅助类（全仓 >500 处 `internal` 类型声明，如 `OrchestrationPublishRule`、`SkillFrontmatterParser`、`DocumentVisibilityQuery`）必须逐切片审计：要么移入唯一使用它的程序集，要么改为接口公开的 `public` 实现细节；**禁止用 `InternalsVisibleTo` 打通上下文之间或跨层边界**，`InternalsVisibleTo` 只允许指向本上下文对应的测试程序集。各 Handler/消息/SPI 实现类显式声明 `public`。
- 兼容：项目未发布，无需兼容老 API 的 C# DTO 类名，但**路由、HTTP 方法、权限码与对外 JSON 字段保持不变**（见 ADR-0003）。

## 关联

- ADR-0000（总览矩阵与迁移映射）、ADR-0002（CQRS 与事务）、ADR-0003（契约归属）、ADR-0004（持久化）、ADR-0005（门禁与测试）。
