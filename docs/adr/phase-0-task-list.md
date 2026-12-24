# Phase 0 任务清单（定基与范式样板）

- 状态：In Progress
- 目标：在不改动 1.0 生产宿主业务行为与主装配的前提下，立起 2.0 的**决策基线、L0 纯技术骨架、Identity 范式样板、2.0 目标门禁最小集**，并通过**独立测试组合根接真实 FreeSql UoW/Outbox + SQLite** 完成运行时验证，为后续迁移提供可抄写的模板与验收标准。

## 完成判据

1. ADR-0000~0007 与 README、本清单冻结并立基线，`git` 基线标签 `v2-phase0-start` 就位。
2. `MudAdmin.SharedKernel` 原地移动保留类型标识，其余 4 个 L0 骨架项目与 `Identity` 样板五项目（`Domain`/`Contracts`/`Application`/`Infrastructure`/`Api`）可构建。
3. Identity 样板的 `Category=Component` 集成测试在真实 SQLite + FreeSql UoW/Outbox 下通过，证明命令事务、默认 UoW 桥接、读端口、Outbox 入队/派发链路真实可运行。
4. 新 `MudAdmin.Architecture.Tests` 目标门禁最小集在 2.0 新代码上全绿，且每条规则有负向自测，豁免机制有棘轮自测；**1.0 旧 ArchTests 不整体暂停、继续对 1.0 代码全绿**。
5. `MudAdmin.slnx` 与所有测试工程清单一致，输出 Phase 0 结项说明与 Phase 1 输入。

## 0.1 决策与基线（文档与冻结纪律）

- [ ] 评审并冻结 `docs/adr/README.md`、ADR-0000 ~ ADR-0007（8 份决策 + README）与本任务清单。
- [ ] 在开始移动生产代码前，确认当前分支干净并在基线提交上打标签 `git tag v2-phase0-start`（作为重构起点回滚点）。
- [ ] 在 `backend/AGENTS.md` 顶部加"2.0 重构期临时指引"：1.0 未迁移代码继续遵循 `backend/AGENTS.md` 与原 ArchTests；已迁入 `backend/src/` 的 2.0 代码遵循 `docs/adr` 与本清单规定；Phase 5 统一回写正式规则并移除该临时指引。
- [ ] 建立迁移台账文件（可记录在阶段 PR 描述或专用跟踪表）：记录"1.0 文件/目录 → 2.0 新路径与命名空间"映射，供覆盖率基线映射（`test-coverage-map.json`）与缺陷双端同步核对使用。
- [ ] 交付四项前置盘点产物（作为 Phase 1 输入，纳入基线标签提交）：
  - `docs/adr/artifacts/package-whitelist-baseline.md` 或直接写入 `LayerPackageWhitelist.json` 初稿：逐一列出 1.0 现有 csproj 中不符合 2.0 包白名单的依赖与迁移归属（`Identity` 的 BCrypt/Jwt/Http.Resilience/SkiaSharp、`Workflow`/`AIKnowledge` 的 `Microsoft.Extensions.Http`/`Npgsql`、host `SkiaSharp` 等），明确迁往 L0 端口 / `Http.Outbound` / `Ai.Providers` / `Identity.Infrastructure` / 删除。
  - `docs/adr/artifacts/outbox-inbox-job-inventory.md`：盘点现有 Outbox `Pending`/历史行的事件类型全名、`EventInbox` 现有 `Handler.FullName` 键、`sys_job` 中执行器名称（含 `aiAgentRun` 等）与 Quartz `JobDataMap` 键，产出 `LegacyEventTypeAliases.json`/`LegacyInboxHandlerAliases.json`/`JobExecutorAliases.json` 初稿与 `tools/OutboxDrain` 最小实现。
  - `CommandTransactionInventory.json` 初稿：扫描全部 `ICommand` Handler 并人工归类 `Transactional`/`PureMemory`/`ExternalIo`（AI 流式对话、AgentRun、远程抓取、通知发送逐条列出）。
  - Mediator 3.0.2 双 TFM 源生成验证记录：`net10.0`+`net11.0` 下 `options.Assemblies = [typeof(...), ...]` 编译期字面量生成注册，与 `MediatorAssemblyMarkers` 反射一致。
- [ ] 明确重构窗口变更纪律：冻结非缺陷大需求或按切片锁定窗口；缺陷修复若触及已迁出到 2.0 的文件，必须在**同一提交**同步落到 2.0 对应位置并跑对应测试。

## 0.2 L0 骨架（5 个项目，无同名双份类型）

> 目录与命名硬约束：全部位于 `backend/src/BuildingBlocks/` 下，csproj 文件名 == `AssemblyName` == `RootNamespace` 且以 `MudAdmin.` 开头；继承 `backend/Directory.Build.props`（`net10.0;net11.0`、`MediatorEnableSourceGenerator=false`）与 `backend/Directory.Packages.props`（CPM，包版本不写进 csproj）。

- [ ] **`MudAdmin.SharedKernel` 原地 `git mv` 移动，不新建同名平行项目**：
  - 将 `backend/framework/MudAdmin.SharedKernel/MudAdmin.SharedKernel.csproj` 用 `git mv` 移到 `backend/src/BuildingBlocks/SharedKernel/MudAdmin.SharedKernel.csproj`（目录内原有 `.cs` 随目录一起 `git mv`），保持 `AssemblyName`/`RootNamespace` 为 `MudAdmin.SharedKernel`、所有现有类型命名空间不变。
  - 同一次提交内更新 `backend/MudAdmin.slnx` 中的工程路径，以及全仓所有引用 `MudAdmin.SharedKernel.csproj` 的 csproj `ProjectReference` 相对路径（改完 `dotnet build` 验证零找不到工程错误）。
  - Phase 0 **暂不做大幅业务类型剥离**；仅要求移动后的 `MudAdmin.SharedKernel` 不新增任何 L1/L2/FreeSql 依赖。业务 `Constants`/`Options`/`Numbering`/NPOI Excel 实现剥离按 ADR-0003/0000 清单放到 **Phase 1**。后续类型移动采用改命名空间并一次性改引用，不复制粘贴两份。
- [ ] 新建 `MudAdmin.Cqrs.csproj`（目录 `backend/src/BuildingBlocks/Cqrs/`）：
  - 引用 `Mediator.Abstractions` **3.0.2** 与 `MudAdmin.SharedKernel`；**复用 `Mediator.ICommand`/`ICommand<T>`/`IQuery<T>`，不自定义同名平行接口**。
  - 迁移或实现 `LoggingBehavior`/`ValidationBehavior`/`CompensationBehavior`/`TransactionBehavior` 4 个管道行为类（`public`），固定注册顺序常量与说明；定义 `INonTransactionalCommand` 标记接口与 `ICompensatingCommand`（`Task CompensateAsync(CancellationToken cancellationToken)`）。`Persistence.Abstractions` 同次定义 `IUnitOfWork`（`BeginAsync`/`CommitAsync`/`RollbackAsync`、`Depth`、`IsRollbackOnly`）与 `TransactionAbortedException` 供样板事务行为使用（ADR-0002 §6）。
  - Phase 0 过渡：管道行为内部桥接调用 1.0 现有事务管理或 L0 `IUnitOfWork`，保证 Identity 样板可用；不在 Phase 0 删除 `ITransactionalCommand`（样板 `TransactionBehavior` 实现"默认对 `ICommand` 开事务，同时忽略旧的 `ITransactionalCommand` 重复标记不重复开事务"，1.0 原管道行为原样保留给 1.0 代码）。
- [ ] 新建 `MudAdmin.Persistence.Abstractions.csproj`（目录 `backend/src/BuildingBlocks/Persistence.Abstractions/`）：
  - 零 FreeSql/Quartz/Tokenizers 包与类型引用（csproj 不引 FreeSql）。
  - Phase 0 立基础接口：`IUnitOfWork`（`BeginAsync`/`CommitAsync`/`RollbackAsync`/`DisposeAsync`，支持 `Propagation.Required` 语义）等样板与 UoW 桥接所需端口；种子契约 `ISeedDataAccess`/`IInstallSeedContributor`/`SeedBundle` 在 Phase 0 立纯 record 骨架（零 FreeSql 编写）。
- [ ] 新建 `MudAdmin.Messaging.Abstractions.csproj`（目录 `backend/src/BuildingBlocks/Messaging.Abstractions/`）：`IIntegrationEvent` 标记、`IIntegrationEventTransport`、`IBroadcastBus`（按样板与 Outbox 接口边界需要立最小契约；Outbox 表实体不在这里定义）。
- [ ] 新建 `MudAdmin.Platform.Abstractions.csproj`（目录 `backend/src/BuildingBlocks/Platform.Abstractions/`）：
  - **只立被 Identity 样板与事务/Outbox/缓存基础实际用到的端口骨架**（如 `ICache`/`IAtomicScript`、`ICurrentUserContext` 原始属性技术端口、`OutboundPolicyGuard` 若样板迁移则作为纯类放入）。
  - **不在 Phase 0 提前全量造 OCR/向量/打印/IoT 等未验证端口**；`IDocumentTextExtractor`/`IVectorStore` 等其余 L0 端口随 Phase 2/2.x 实际迁移到对应能力时按需补充。
  - 所有 L0 端口参数/返回值只用原始类型或 L0 技术 DTO，不出现业务 VO/实体。
- [ ] 全部 5 个 L0 csproj 纳入 `backend/MudAdmin.slnx`；确认 L0 内部 ProjectReference 符合 ADR-0000 §一 DAG（`Cqrs` → `SharedKernel`、`Persistence.Abstractions` → `SharedKernel` 等；`SharedKernel` 不反向引用新 4 项目）。
- [ ] L0 包白名单按 ADR-0003 §2 逐项目写进 `BuildingBlocksBoundaryArchitectureTests` 常量（Phase 0 实际仅需 `Mediator.Abstractions` + `Microsoft.Extensions.DependencyInjection.Abstractions`/`Microsoft.Extensions.Logging.Abstractions`）；`LayerPackageWhitelist.json` 至少登记 Phase 0 新建的 9 个生产工程（4 个新 L0 + 5 个样板）并由 `LayerPackageArchitectureTests` 精确相等断言；若 0.2 阶段就使用 `Microsoft.Extensions.AI.Abstractions`，先在 `backend/Directory.Packages.props` 按 TFM 补登 `PackageVersion`（与 `Microsoft.Extensions.AI` 同版本 10.11.1 / 11.0.1）。

## 0.3 Identity 样板上下文（五项目 + 真实运行时验证，不改 1.0 生产主装配）

> 位置：`backend/src/Contexts/Identity/`，项目 csproj 分别为 `Domain/MudAdmin.Contexts.Identity.Domain.csproj`、`Contracts/MudAdmin.Contexts.Identity.Contracts.csproj`、`Application/MudAdmin.Contexts.Identity.Application.csproj`、`Infrastructure/MudAdmin.Contexts.Identity.Infrastructure.csproj`、`Api/MudAdmin.Contexts.Identity.Api.csproj`（全部纳入 slnx）。样板只立五项目（不建 `Jobs`）。

- [ ] **Domain（`MudAdmin.Contexts.Identity.Domain`）**：只 `ProjectReference` L0 `MudAdmin.SharedKernel`。
  - 用 `User`/`UserId`/`Email`/`PhoneNumber` 等富聚合样板表达 2.0 建模范式（可基于 `sys_user` 表字段映射，命名空间为 `MudAdmin.Contexts.Identity.Domain...`，与 1.0 `MudAdmin.Domain...SysUser` 不冲突；测试用独立 SQLite 库隔离）。
  - 包含静态工厂 `User.Create(...)`、行为方法 `Disable()`（产出领域事件 `UserDisabledEvent`）、最小值对象校验；只给真正的聚合根标 `IAggregateRoot`；映射所需无参构造保留但业务构造私有/受控。
  - 提供 `public sealed class IdentityDomainMarker` 程序集标记类型（其余各层同样提供 `IdentityContractsMarker`、`IdentityApplicationMarker`、`IdentityInfrastructureMarker`、`IdentityApiMarker` 静态标记类，供 DI/Mediator/ApplicationPart/测试共用）。
- [ ] **Contracts（`MudAdmin.Contexts.Identity.Contracts`）**：只引 L0。
  - 放 1 个演示跨上下文只读查询或集成事件样板（如 `UserDisabledIntegrationEvent` 集成事件 record，实现 `IIntegrationEvent` + `Mediator.INotification`），`Contracts` 零 Domain 实体/FreeSql 依赖。
- [ ] **Application（`MudAdmin.Contexts.Identity.Application`）**：引用本上下文 `Domain` + `Contracts` + L0（`Cqrs`、`Persistence.Abstractions` 等）+ `FluentValidation`/`Mediator.Abstractions` 纯抽象包；**零 FreeSql、零 L1 引用**。
  - 落地 3 个纵向切片：`Features/CreateUser/`（`CreateUserCommand`、`CreateUserCommandHandler`、`CreateUserValidator`、`CreateUserRequest`）、`Features/GetUserDetail/`（`GetUserDetailQuery`、`GetUserDetailQueryHandler`、`IUserDetailReader` 读端口、`UserDetail` 纯 DTO）、`Features/DisableUser/`（`DisableUserCommand`、`DisableUserCommandHandler`）。
  - `GetUserDetailQueryHandler` 只注入 `IUserDetailReader`，返回 `UserDetail`，Handler 签名与源码无 `FreeSql`/`ISelect`。写 Handler 注入 `IUserRepository` 端口与 `ISender`/`IUnitOfWork` 不混用（命令事务由外层 `TransactionBehavior` 控制，Handler 不手动 Commit 根事务），保存后调 `AggregateEvents.MarkSaved`。
  - 提供 `public static void AddIdentityApplication(this IServiceCollection services)`：注册本切片 Validator 与本上下文内部服务（测试组合根只加载 Identity `Application` 标记程序集，验证器按程序集隔离）。
- [ ] **Infrastructure（`MudAdmin.Contexts.Identity.Infrastructure`）**：引用本上下文 `Domain`/`Application`/`Contracts` + FreeSql NuGet + L0；**不引用任何 L1 项目**。
  - 实现 `UserRepository`（注入 Scoped `IFreeSql`，仓储构造**不注入 `IUnitOfWork`**）与 `UserDetailReader`（放 `Persistence/Queries/UserDetailReader.cs`，实现 Application 的 `IUserDetailReader`，用 FreeSql 投影 `UserDetail`）。
  - 显式实体映射 `EntityMappings.User` 与 `IEntityMappingContributor`（指向样板 `sys_user` 映射及 L1 Outbox 现有表，**不重新定义 Outbox 实体类型**）。
  - Phase 0 共享持久化桥接：提供薄适配器把 L0 `IUnitOfWork` 桥接到 1.0 `Persistence.FreeSql` 现有 `FreeSqlUnitOfWork`/`UnitOfWorkManager`（适配器类放样板测试组合根或样板 `Infrastructure` 的 `Persistence/Bridge/`，不复制 Outbox 实体/表，不另建第二套领域事件表）。Phase 1 L1 `Persistence.FreeSql` 引擎落地后移除该临时桥接适配器。
  - `public static void AddIdentityInfrastructure(this IServiceCollection services, IConfiguration configuration)` 用 `TryAddScoped` 注册仓储与 `IUserDetailReader`，不调用 `FreeSqlBuilder`。
- [ ] **Api（`MudAdmin.Contexts.Identity.Api`）**：只引用本上下文 `Application`（+`Contracts`）与 ASP.NET Core FrameworkReference，不引 `Infrastructure`。
  - 一个 `UserController` 片段（`CreateUser`/`GetUserDetail`/`DisableUser` 三个动作，`[ApiController]`，显式权限或标注测试授权属性，动作调 `ISender`），演示 `CreateUserRequest`/`UserDetail` 语义化 DTO（无 Bo/Vo）。样板 API 通过独立测试宿主的 `AddApplicationPart(typeof(IdentityApiMarker).Assembly)` 做路由/序列化冒烟，**不注册进 1.0 生产 `MudAdmin.Api`**；测试可用 `/api/v2-sample/...` 前缀验证控制器管线，正式迁移时路由保持 1.0 不变。
- [ ] **独立测试组合根**：
  - 在测试工程 `backend/tests/MudAdmin.Contexts.Identity.Tests/` 中编写 `IdentitySampleTestHost`（实现 `IAsyncDisposable`）：测试工程 csproj 设 `<MediatorEnableSourceGenerator>true</MediatorEnableSourceGenerator>` 并 `PackageReference Include="Mediator.SourceGenerator" PrivateAssets="all"`；构建独立 `ServiceCollection`，显式注册 ①SQLite 内存/临时文件根 `IFreeSql`（显式只注册样板所需映射 + 1.0 已有 Outbox/Inbox 映射，使用独立映射注册，不调用全局静态 `FreeSqlEntityMappings.Configured.Clear()`）②1.0 `UnitOfWorkManager`/`FreeSqlUnitOfWork` 与 L0 `IUnitOfWork` 桥接 ③L0 `AddMediator(options => { options.Assemblies = [typeof(IdentityApplicationMarker), typeof(IdentityContractsMarker)]; ... 按固定顺序注册 Logging → Validation → Compensation → Transaction 四个 IPipelineBehavior })`。
  - **`options.Assemblies` 必须写成 `typeof(...)` 编译期常量字面量**（Mediator 3.0.2 源生成器在编译期解析，不能传 `static readonly` 数组/`Assembly[]`），且同时列 `Application` 与 `Contracts` 程序集标记；另提供只读 `public static readonly Type[] MediatorAssemblyMarkers` 供测试反射比对，但不得作为 `AddMediator` 的实参（ADR-0005 §1 `MediatorHostRegistrationArchitectureTests`）。
  - 验证宿主 `options.Assemblies` **不包含**任何 `.Jobs` 或 `.Api` 程序集；通过 `IServiceProvider`（开启 `ValidateOnBuild`）解析 `ISender` 真实发送 `CreateUserCommand` → `GetUserDetailQuery`（同事务外查询读己之写）→ `DisableUserCommand`。
- [ ] **编写 `docs/adr/identity-sample-walkthrough.md`**：用 Identity 样板完整演示四层+Contracts 目录、纵向切片、QueryHandler+Reader 端口、默认事务与补偿位置、领域事件→Outbox 同事务入队→提交后派发、显式映射与 L3 通过 L0 端口注入 L1 能力的装配方式，作为 Phase 2 各上下文的抄写模板。

## 0.4 目标门禁最小集（新工程 + 旧门禁作用域梳理）

- [ ] 新建 `backend/tests/MudAdmin.Architecture.Tests/MudAdmin.Architecture.Tests.csproj`（xUnit，纳入 slnx），并更新 `TestSuiteManifestArchitectureTests`（确保 csproj ↔ slnx 双向一致）。
- [ ] 实现 ADR-0005 §1 的核心规则子集，每条规则写成可复用的纯判断函数并附**负向自测用例**（构造违规假输入断言判定为失败）：
  - L0 5 个项目引用白名单（不引用 L1/L2/L3，零 FreeSql/Quartz 包与程序集引用）；
  - 样板 `Domain` 只引 `SharedKernel`、无仓储接口；样板 `Application` 零 FreeSql（查编译后 `GetReferencedAssemblies` 与类型签名）且 `QueryHandler` 在 `Application`、`*Reader` 接口在 `Application` 实现在 `Infrastructure`；
  - 样板 `Api` 不引 `Infrastructure`；样板 `Contracts` 不引 `Domain`/`Application`/`Infrastructure`；
  - L2 项目不 `ProjectReference` 任何 `MudAdmin.SharedInfra.*`；上下文跨引用只许对方 `*.Contracts`；
  - 新 csproj `AssemblyName == RootNamespace` 且 `MudAdmin.` 前缀；
  - 样板测试宿主/后续宿主组合类源码中 `options.Assemblies` 为 `typeof(...)` 编译期字面量集合、同时含 `Application` 与 `Contracts` 标记且与公开 `MediatorAssemblyMarkers` 反射值一致（附负向夹具：传静态字段/漏列 Contracts/列入 Jobs 均判红）；
  - Phase 0 新工程 csproj 直接包引用命中 `LayerPackageWhitelist.json` 且无 `Microsoft.Extensions.Http`/`Npgsql`/`new HttpClient`；`ContextDataOwnershipArchitectureTests` 以样板 `Identity` 为最小样本（负向夹具：在 `Identity.Infrastructure` 原始 SQL 中写入非本上下文表名判红）。
- [ ] 实现**带棘轮机制的豁免清单测试**（`MigrationExemptions.json` + 加载器放新测试工程）：单测覆盖「过期 Phase 报错」「豁免条数超上限报错」「死豁免报错」「非精确通配豁免报错」；Phase 0 新代码豁免条数应为 **0**。
- [ ] **改写旧 `DirectoryLayoutArchitectureTests`**：允许 `backend/src/{BuildingBlocks,SharedInfrastructure,Contexts,Hosts}` 目录下的新 csproj 与源文件，同时保留禁止旧式平铺 `backend/src/MudAdmin.*` 路径断言；跑一次 `MudAdmin.ArchTests` 确认 `BrandNamingArchitectureTests`、`InstallSeedingBoundaryTests` 等全部通过。
- [ ] **确认 1.0 旧 ArchTests 处理策略（不整体暂停/归档）**：原 `MudAdmin.ArchTests` 全部保留运行；针对 1.0 规则与 2.0 新规则冲突的条目（如 Application 禁止 `IQueryHandler`），核实旧规则是否按特定程序集名扫描——若是则天然只作用于旧程序集；若旧规则按全仓文件扫描命中新文件，则把旧规则扫描范围收窄为 1.0 目录/程序集（与 ADR-0005 §2 一致），并在执行记录中列出改动门禁名称与原因。列出后续 Phase 1~2 需同步处理的受影响门禁清单（`EventOwnershipArchitectureTests` 共享 `MediatorAssemblyMarkers`、`PermissionCatalogTests` 共享 `ApiApplicationParts`、`ConfigConsumptionArchitectureTests.RawReadWhitelist` 路径、`SchedulingConfigArchitectureTests`、`CasUpdateFieldCoverageArchitectureTests` 等）。
- [ ] 架构测试路径扫描若写死 `backend/framework`/`backend/modules` 根目录，同步把 `backend/src` 纳入对应纯质量规则（DateTime/JSON/日志/注释门禁）扫描范围。

## 0.5 验收与回滚（全部命令本地跑绿）

- [ ] `dotnet build backend/MudAdmin.slnx` 通过（45 个原工程 + 4 个新 L0 + 5 个样板工程 + 2 个新测试工程；以 slnx XML 计数核对）。
- [ ] 运行 2.0 目标门禁测试全绿（含负向自测与豁免棘轮自测）：
  `dotnet test backend/tests/MudAdmin.Architecture.Tests/MudAdmin.Architecture.Tests.csproj`
- [ ] 运行 Identity 样板 `Category=Component` 集成测试全绿（真实 SQLite + UoW + Outbox 同事务验证）：
  `dotnet test backend/tests/MudAdmin.Contexts.Identity.Tests --filter "Category=Component"`
  - 必含用例：创建用户并查询详情（Handler/端口/映射通）、校验失败（Validation 在 Transaction 前拦截且无脏数据）、唯一约束冲突回滚、禁用用户产生领域事件并在根事务 Commit 前写入 Outbox（断言提交前同事务可查、提交后记录可派发且重复消费被 Inbox 去重）、模拟内层异常回滚后无部分数据残留。
- [ ] 运行 1.0 旧架构门禁与契约测试确认未被破坏：
  `dotnet test backend/tests/MudAdmin.ArchTests`（及 `dotnet test backend/tests/MudAdmin.ContractTests`，或完整执行 `./tools/gate.ps1` Fast 离线门禁确认 1.0 全量无回归）。
- [ ] 输出 Phase 0 结项说明（PR 描述或阶段记录）：完成了什么、遗留什么（业务 `Options`/`Constants` 尚未剥离属计划内 Phase 1 工作）、`MigrationExemptions.json` 基线条数、Phase 1 的输入清单（含 §0.1 四项前置盘点产物与四项 PoC 验证结论）、`OutboxDrain`/别名清单路径。
- [ ] 回滚演练核对：确认通过 `git checkout v2-phase0-start` 或还原本 Phase 独立提交即可完整回到 1.0 结构（含 `SharedKernel` 原路径），无跨库不可逆变更。

## 依赖与顺序

0.1（冻结 ADR-0000~0007 + 打 tag + 临时指引 + 四项盘点/PoC）→ 0.2（`SharedKernel` 原地移动 + 4 个 L0 骨架项目，先完成全解决方案 csproj 引用修复编译）→ 0.3（Identity 五项目 + 独立测试组合根真实运行时集成）→ 0.4（`MudAdmin.Architecture.Tests` 与旧门禁作用域核对）→ 0.5（门禁/集成测试/全量 Fast 门禁验收与回滚核对，按 ADR-0000 §十三判据打 `v2-phase0-done`）。

## 与后续 Phase 的衔接边界（防重叠）

- **Phase 1**：`SharedKernel` 业务项按目录清单剥离到上下文/对应 L1；剥离 `Infrastructure.Abstractions` 的 FreeSql/Quartz/Tokenizers 包；抽取 L1 `MudAdmin.SharedInfra.Persistence.FreeSql` 共享持久化引擎（单根 `IFreeSql`、Scoped DispatchProxy 代理、UoW、Outbox/Inbox 稳定键与别名表、DataScope 端口、映射聚合注册）并**让 1.0 现有宿主切换运行该引擎，用 1.0 全部测试与旧 ArchTests 回归验证**；完成 `FreeSqlUnitOfWork` rollback-only 改造、同 Scope 并发守卫 `ConcurrentUowUsageException` 与嵌套假提交专项测试；Phase 0 的 UoW 桥接适配器在此替换为正式 L0 引擎调用；`ExceptionResponseMapper` 新增异常映射随宿主装配同步。
- **Phase 2a / 2b**：非 AI 上下文首次迁移时**当步完成** `Features` 纵向切片、QueryHandler 上移 `Application` + Reader 落 `Infrastructure`、契约入 `Contracts`、Controller 从宿主迁入 `Context.Api`、61 个非 Controller 文件按 ADR-0000 §九 归位、对应 L1 适配器（含 `Http.Outbound`）建立并接入真实宿主装配矩阵与 Mediator `options.Assemblies`；`Demo` 删除；不把 Query 上移/纵向切片主体推迟到 Phase 3。
- **Phase 2.x**：按 ADR-0007 七步推进，工具 SPI 闭包统一落 L0 `Platform.Abstractions.AiTooling`，业务上下文不引 AI 上下文 `Contracts`；每步跑 `HostClosureArchitectureTests` 与真实宿主 `ValidateOnBuild`。
- **Phase 3**：清理 `ITransactionalCommand` 旧标记接口与残留引用（以 `CommandTransactionInventory.json` 对账，补齐 `INonTransactionalCommand` 白名单）、删除过渡桥接代码与已清空的 `Api.Contracts`/`Infrastructure.Abstractions` 等旧程序集残余。
