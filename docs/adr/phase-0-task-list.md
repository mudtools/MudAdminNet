# Phase 0 任务清单（定基与范式样板）

- 状态：In Progress
- 修订：2026-12-24（按架构评审结论统一修订：消除 L0 同名双份类型、修正旧门禁"暂停/归档"与"先不接运行时"空验证、修正完成判据、补齐受影响门禁台账）
- 目标：在不改动 1.0 生产宿主业务行为与主装配的前提下，立起 2.0 的**决策基线、L0 纯技术骨架、Identity 范式样板、2.0 目标门禁最小集**，并通过**独立测试组合根接真实 FreeSql UoW/Outbox + SQLite** 完成运行时验证，为后续迁移提供可抄写的模板与验收标准。
- 完成判据：
  1. ADR-0000~0007（含 ADR-0007）与 README、本清单评审冻结并立基线，`git` 基线标签 `v2-phase0-start` 就位（执行 Phase 0 时打，非本次文档修改时打）；
  2. `MudAdmin.SharedKernel` 原地移动保留类型标识，其余 4 个 L0 骨架项目与 `Identity` 样板五项目（`Domain`/`Contracts`/`Application`/`Infrastructure`/`Api`）可构建；
  3. Identity 样板的 `Category=Component` 集成测试在真实 SQLite + FreeSql UoW/Outbox 下通过，证明命令事务、默认 UoW 桥接、读端口、Outbox 入队/派发链路真实可运行（不是只编译）；
  4. 新 `MudAdmin.Architecture.Tests` 目标门禁最小集在 2.0 新代码上全绿，且每条规则有负向自测，豁免机制有棘轮自测；**1.0 旧 ArchTests 不整体暂停、继续对 1.0 代码全绿**；
  5. `MudAdmin.slnx` 与所有测试工程清单一致，输出 Phase 0 结项说明与 Phase 1 输入。

## 0.1 决策与基线（文档与冻结纪律）

- [ ] 评审并冻结 `docs/adr/README.md`、ADR-0000 ~ ADR-0007（共 8 份决策 + README）与本任务清单；确认无未决二选一措辞（所有跨上下文映射、项目命名、依赖矩阵已按各 ADR 定稿）。
- [ ] 在开始移动生产代码前，确认当前分支干净并在基线提交上打标签 `git tag v2-phase0-start`（作为重构起点回滚点）。
- [ ] 在 `backend/AGENTS.md` 顶部加"2.0 重构期临时指引"：明确 1.0 未迁移代码继续遵循 `backend/AGENTS.md` 与原 ArchTests；已迁入 `backend/src/` 的 2.0 代码遵循 `docs/adr` 与本清单规定；Phase 5 统一回写正式规则并移除该临时指引。
- [ ] 建立迁移台账文件（可记录在阶段 PR 描述或专用跟踪表，不污染种子/代码）：记录"1.0 文件/目录 → 2.0 新路径与命名空间"映射，供覆盖率基线映射（`test-coverage-map.json`）与缺陷双端同步核对使用。
- [ ] 明确重构窗口变更纪律：冻结非缺陷大需求或按切片锁定窗口；缺陷修复若触及已迁出到 2.0 的文件，必须在**同一提交**同步落到 2.0 对应位置并跑对应测试（禁止双写无台账）。

## 0.2 L0 骨架（5 个项目，避免任何同名双份类型）

> 目录与命名硬约束：全部位于 `backend/src/BuildingBlocks/` 下，csproj 文件名 == `AssemblyName` == `RootNamespace` 且以 `MudAdmin.` 开头；继承 `backend/Directory.Build.props`（`net10.0;net11.0`、`MediatorEnableSourceGenerator=false`）与 `backend/Directory.Packages.props`（CPM，包版本不写进 csproj）。

- [ ] **`MudAdmin.SharedKernel` 原地 `git mv` 移动，不新建同名平行项目**：
  - 将 `backend/framework/MudAdmin.SharedKernel/MudAdmin.SharedKernel.csproj` 用 `git mv` 移到 `backend/src/BuildingBlocks/SharedKernel/MudAdmin.SharedKernel.csproj`（目录内原有 `.cs` 随目录一起 `git mv`），保持 `AssemblyName`/`RootNamespace` 为 `MudAdmin.SharedKernel`、所有现有类型命名空间不变，保证 C# 类型标识完全不变、无新旧两套同名类型并存。
  - 同一次提交内更新 `backend/MudAdmin.slnx` 中的工程路径，以及全仓所有引用 `MudAdmin.SharedKernel.csproj` 的 csproj `ProjectReference` 相对路径（可用 Grep 搜索 `MudAdmin.SharedKernel.csproj` 逐处核对，改完 `dotnet build` 验证零找不到工程错误）。
  - Phase 0 **暂不做大规模业务类型剥离**（避免 Phase 0 引爆几百个引用错误）；仅要求移动后的 `MudAdmin.SharedKernel` 不新增任何 L1/L2/FreeSql 依赖，原有类型保持可用。业务 `Constants`/`Options`/`Numbering`/NPOI Excel 实现剥离按 ADR-0003/0000 清单放到 **Phase 1** 用编译器逐批驱动迁移。若后续确需把某类型移到别的 L0 新程序集，采用类型移动（改命名空间并一次性改引用）而非复制粘贴两份。
- [ ] 新建 `MudAdmin.Cqrs.csproj`（目录 `backend/src/BuildingBlocks/Cqrs/`）：
  - 引用 `Mediator.Abstractions` **3.0.2** 与 `MudAdmin.SharedKernel`；**复用 `Mediator.ICommand`/`ICommand<T>`/`IQuery<T>`，绝不自定义同名平行接口**。
  - 迁移或实现 `LoggingBehavior`/`ValidationBehavior`/`CompensationBehavior`/`TransactionBehavior` 4 个管道行为类（`public`），固定注册顺序常量与说明；定义 `INonTransactionalCommand` 标记接口与 `ICompensatingCommand`（`Task CompensateAsync(CancellationToken cancellationToken)`）。
  - Phase 0 过渡：管道行为内部桥接调用 1.0 现有事务管理或 L0 `IUnitOfWork`（见下 `Persistence.Abstractions`），保证 Identity 样板可用；不在 Phase 0 删除 `ITransactionalCommand`（仅允许在 `TransactionBehavior` 中实现"默认对 `ICommand` 开事务，同时忽略旧的 `ITransactionalCommand` 重复标记不重复开事务"的新逻辑供样板验证，1.0 原管道行为原样保留给 1.0 代码）。
- [ ] 新建 `MudAdmin.Persistence.Abstractions.csproj`（目录 `backend/src/BuildingBlocks/Persistence.Abstractions/`）：
  - 零 FreeSql/Quartz/Tokenizers 包与类型引用（csproj 不引 FreeSql）。
  - Phase 0 立基础接口：`IUnitOfWork`（`BeginAsync`/`CommitAsync`/`RollbackAsync`/`DisposeAsync`，支持 `Propagation.Required` 语义）等样板与 UoW 桥接所需端口；种子契约 `ISeedDataAccess`/`IInstallSeedContributor`/`SeedBundle` 可在 Phase 0 立纯 record 骨架或在 Phase 1 随 `Seeding` 剥离同步补入（选 Phase 0 立最小骨架则一并零 FreeSql 编写）。
- [ ] 新建 `MudAdmin.Messaging.Abstractions.csproj`（目录 `backend/src/BuildingBlocks/Messaging.Abstractions/`）：`IIntegrationEvent` 标记、`IIntegrationEventTransport`、`IBroadcastBus`（若样板用到缓存/Outbox 接口边界需要，可先立最小契约；Outbox 表实体不在这里定义）。
- [ ] 新建 `MudAdmin.Platform.Abstractions.csproj`（目录 `backend/src/BuildingBlocks/Platform.Abstractions/`）：
  - **只立被 Identity 样板与事务/Outbox/缓存基础实际用到的端口骨架**（例如 `ICache`/`IAtomicScript` 如样板或桥接用到、`ICurrentUserContext` 原始属性技术端口、`OutboundPolicyGuard` 若 Phase 0 迁移则作为纯类放入）。
  - **不在 Phase 0 提前全量造 OCR/向量/打印/IoT 等未验证端口**（消除初稿 0.2 全量端口与风险表"按需补"的自相矛盾）；`IDocumentTextExtractor`/`IVectorStore` 等其余 L0 端口随 Phase 2/2.x 实际迁移到对应能力时按需补充。
  - 所有 L0 端口参数/返回值只用原始类型或 L0 技术 DTO，不出现业务 VO/实体。
- [ ] 全部 5 个 L0 csproj 纳入 `backend/MudAdmin.slnx`；确认 `MudAdmin.Cqrs` → `SharedKernel`、`Persistence.Abstractions` → `SharedKernel` 等 L0 内部 ProjectReference 符合 ADR-0000 §2.1 DAG（`SharedKernel` 不反向引用新 4 项目）。

## 0.3 Identity 样板上下文（五项目 + 真实运行时验证，不改 1.0 生产主装配）

> 位置：`backend/src/Contexts/Identity/`，项目 csproj 分别为 `Domain/MudAdmin.Contexts.Identity.Domain.csproj`、`Contracts/MudAdmin.Contexts.Identity.Contracts.csproj`、`Application/MudAdmin.Contexts.Identity.Application.csproj`、`Infrastructure/MudAdmin.Contexts.Identity.Infrastructure.csproj`、`Api/MudAdmin.Contexts.Identity.Api.csproj`（全部纳入 slnx）。样板只立五项目（不建 `Jobs`）。

- [ ] **Domain（`MudAdmin.Contexts.Identity.Domain`）**：只 `ProjectReference` L0 `MudAdmin.SharedKernel`。
  - 用 `User`/`UserId`/`Email`/`PhoneNumber` 等富聚合样板表达 2.0 建模范式（可基于 `sys_user` 表字段映射但放新命名空间 `MudAdmin.Contexts.Identity.Domain...`，避免与 1.0 `MudAdmin.Domain...SysUser` 类型冲突；测试用独立 SQLite 库隔离）。
  - 包含静态工厂 `User.Create(...)`、行为方法 `Disable()`（产出领域事件 `UserDisabledEvent`）、最小值对象校验；只给真正的聚合根标 `IAggregateRoot`；映射所需无参构造保留但业务构造私有/受控。
  - 提供 `public sealed class IdentityDomainMarker` 程序集标记类型（其余各层同样提供 `IdentityContractsMarker`、`IdentityApplicationMarker`、`IdentityInfrastructureMarker`、`IdentityApiMarker` 静态标记类，供 DI/Mediator/ApplicationPart/测试共用）。
- [ ] **Contracts（`MudAdmin.Contexts.Identity.Contracts`）**：只引 L0（及白名单内 `Platform.Contracts` 如本阶段暂未建则不引）。
  - 放 1 个演示跨上下文只读查询或集成事件样板（如 `UserDisabledIntegrationEvent` 集成事件 record，实现 `IIntegrationEvent` + `Mediator.INotification`），证明 `Contracts` 零 Domain 实体/FreeSql 依赖。
- [ ] **Application（`MudAdmin.Contexts.Identity.Application`）**：引用本上下文 `Domain` + `Contracts` + L0（`Cqrs`、`Persistence.Abstractions` 等）+ `FluentValidation`/`Mediator.Abstractions` 纯抽象包；**零 FreeSql、零 L1 引用**。
  - 落地 3 个纵向切片：`Features/CreateUser/`（`CreateUserCommand`、`CreateUserCommandHandler`、`CreateUserValidator`、`CreateUserRequest`）、`Features/GetUserDetail/`（`GetUserDetailQuery`、`GetUserDetailQueryHandler`、`IUserDetailReader` 读端口、`UserDetail` 纯 DTO）、`Features/DisableUser/`（`DisableUserCommand`、`DisableUserCommandHandler`）。
  - 验证读侧范式：`GetUserDetailQueryHandler` 只注入 `IUserDetailReader`，返回 `UserDetail`，Handler 签名与源码完全无 `FreeSql`/`ISelect`。写 Handler 注入 `IUserRepository` 端口与 `ISender`/`IUnitOfWork` 不混用（命令事务由外层 `TransactionBehavior` 控制，Handler 不手动 Commit 根事务），保存后调 `AggregateEvents.MarkSaved`。
  - 提供 `public static void AddIdentityApplication(this IServiceCollection services)`：注册本切片 Validator 与本上下文内部服务（测试组合根只加载 Identity `Application` 标记程序集，验证器按程序集隔离，**不需要全局 `registerValidators: false` 之类破坏 1.0 的 hack**）。
- [ ] **Infrastructure（`MudAdmin.Contexts.Identity.Infrastructure`）**：引用本上下文 `Domain`/`Application`/`Contracts` + FreeSql NuGet + L0；**不引用任何 L1 项目**。
  - 实现 `UserRepository`（注入 Scoped `IFreeSql`，仓储构造**不注入 `IUnitOfWork`**）与 `UserDetailReader`（放 `Persistence/Queries/UserDetailReader.cs`，实现 Application 的 `IUserDetailReader`，用 FreeSql 投影 `UserDetail`）。
  - 显式实体映射 `EntityMappings.User` 与 `IEntityMappingContributor`（指向样板 `sys_user` 映射及 L1 Outbox 现有表，**不重新定义 Outbox 实体类型**）。
  - Phase 0 共享持久化桥接：提供薄适配器把 L0 `IUnitOfWork` 桥接到 1.0 `Persistence.FreeSql` 现有 `FreeSqlUnitOfWork`/`UnitOfWorkManager`（适配器类放样板测试组合根或样板 `Infrastructure` 的 `Persistence/Bridge/`，不复制 Outbox 实体/表，不另建第二套领域事件表）。Phase 1 L1 `Persistence.FreeSql` 引擎落地后移除该临时桥接适配器。
  - `public static void AddIdentityInfrastructure(this IServiceCollection services, IConfiguration configuration)` 用 `TryAddScoped` 注册仓储与 `IUserDetailReader`，不调用 `FreeSqlBuilder`。
- [ ] **Api（`MudAdmin.Contexts.Identity.Api`）**：只引用本上下文 `Application`（+`Contracts`）与 ASP.NET Core FrameworkReference，不引 `Infrastructure`。
  - 一个 `UserController` 片段（`CreateUser`/`GetUserDetail`/`DisableUser` 三个动作，`[ApiController]`，显式权限或标注测试授权属性，动作调 `ISender`），演示 `CreateUserRequest`/`UserDetail` 语义化 DTO（无 Bo/Vo）。样板 API 通过独立测试宿主的 `AddApplicationPart(typeof(IdentityApiMarker).Assembly)` 做路由/序列化冒烟，**不注册进 1.0 生产 `MudAdmin.Api`**，避免与现有用户路由冲突；若测试路由加 `/api/v2-sample/...` 前缀验证控制器管线，文档中注明正式迁移时路由保持 1.0 不变。
- [ ] **独立测试组合根（关键：替代初稿"先不接线到宿主"）**：
  - 在测试工程 `backend/tests/MudAdmin.Contexts.Identity.Tests/` 中编写 `IdentitySampleTestHost`（实现 `IAsyncDisposable`）：构建独立 `ServiceCollection`，显式注册 ①SQLite 内存/临时文件根 `IFreeSql`（显式只注册样板所需映射 + 1.0 已有 Outbox/Inbox 映射，使用独立映射注册，不调用全局静态 `FreeSqlEntityMappings.Configured.Clear()` 以免干扰并行测试）②1.0 `UnitOfWorkManager`/`FreeSqlUnitOfWork` 与 L0 `IUnitOfWork` 桥接 ③L0 `AddMediator(options => { options.Assemblies = [IdentityApplicationMarker.Assembly]; ... 按固定顺序注册 Logging → Validation → Compensation → Transaction 四个 IPipelineBehavior ... })`（`AddMediator` 扩展中程序集参数与测试组合根共享同一个公开静态 `Assembly[]` 字段）。
  - 验证宿主 `options.Assemblies` **不包含**任何 `.Jobs` 或 `.Api` 程序集；通过 `IServiceProvider`（开启 `ValidateOnBuild`）解析 `ISender` 真实发送 `CreateUserCommand` → `GetUserDetailQuery`（同事务外查询读己之写）→ `DisableUserCommand`。
- [ ] **编写 `docs/adr/identity-sample-walkthrough.md`**（本阶段新建交付物，当前尚未创建、不放进 README 现有文件死链索引）：用 Identity 样板完整演示四层+Contracts 目录、纵向切片、QueryHandler+Reader 端口、默认事务与补偿位置、领域事件→Outbox 同事务入队→提交后派发、显式映射与 L3 通过 L0 端口注入 L1 能力的装配方式，作为 Phase 2 各上下文的抄写模板。

## 0.4 目标门禁最小集（新工程 + 旧门禁作用域梳理）

- [ ] 新建 `backend/tests/MudAdmin.Architecture.Tests/MudAdmin.Architecture.Tests.csproj`（xUnit，纳入 slnx），并更新 `TestSuiteManifestArchitectureTests`（若其对测试工程数量/名称有硬编码断言则同次修正，确保 csproj ↔ slnx 双向一致）。
- [ ] 实现 ADR-0005 §1 的核心规则子集，每条规则写成可复用的纯判断函数并附**负向自测用例**（构造违规假输入断言判定为失败）：
  - L0 5 个项目引用白名单（不引用 L1/L2/L3，零 FreeSql/Quartz 包与程序集引用）；
  - 样板 `Domain` 只引 `SharedKernel`、无仓储接口；样板 `Application` 零 FreeSql（查编译后 `GetReferencedAssemblies` 与类型签名）且 `QueryHandler` 在 `Application`、`*Reader` 接口在 `Application` 实现在 `Infrastructure`；
  - 样板 `Api` 不引 `Infrastructure`；样板 `Contracts` 不引 `Domain`/`Application`/`Infrastructure`；
  - L2 项目不 `ProjectReference` 任何 `MudAdmin.SharedInfra.*`；上下文跨引用只许对方 `*.Contracts`（先用样板做断言演示，框架支持后续任意上下文程序集加入）；
  - 新 csproj `AssemblyName == RootNamespace` 且 `MudAdmin.` 前缀。
- [ ] 在 `MudAdmin.Architecture.Tests` 或 `MudAdmin.ArchTests` 中实现**带棘轮机制的豁免清单测试**（`MigrationExemptions.json` + 加载器放新测试工程）：单测覆盖「过期 Phase 报错」「豁免条数超上限报错」「死豁免报错」「非精确通配豁免报错」；Phase 0 新代码豁免条数应为 **0**。
- [ ] **改写旧 `DirectoryLayoutArchitectureTests`**：允许 `backend/src/{BuildingBlocks,SharedInfrastructure,Contexts,Hosts}` 目录下的新 csproj 与源文件，同时保留禁止旧式平铺 `backend/src/MudAdmin.*` 路径断言；跑一次 `MudAdmin.ArchTests` 确认 `BrandNamingArchitectureTests`（新 `MudAdmin.*` 命名直接满足）、`InstallSeedingBoundaryTests` 等全部通过。
- [ ] **确认并书面记录 1.0 旧 ArchTests 处理策略（禁止整体暂停/归档）**：原 `MudAdmin.ArchTests` 全部保留运行；针对 1.0 规则与 2.0 新规则冲突的条目（如 Application 禁止 `IQueryHandler`），当前 Phase 0 因为新 QueryHandler 在 `MudAdmin.Contexts.Identity.Application` 程序集而不在旧 `MudAdmin.Application`，先核实旧规则是否按特定程序集名扫描——若是则天然只作用于旧程序集无需豁免；若旧规则按全仓文件扫描命中新文件，则把旧规则扫描范围收窄为 1.0 目录/程序集（与 ADR-0005 §2 一致），并在执行记录中列出改动门禁名称与原因。列出后续 Phase 1~2 需同步处理的受影响门禁清单（`EventOwnershipArchitectureTests` 共享 `MediatorAssemblyMarkers`、`PermissionCatalogTests` 共享 `ApiApplicationParts`、`ConfigConsumptionArchitectureTests.RawReadWhitelist` 路径、`SchedulingConfigArchitectureTests`、`CasUpdateFieldCoverageArchitectureTests` 等）。
- [ ] 架构测试路径扫描若写死 `backend/framework`/`backend/modules` 根目录，同步检查是否需要把 `backend/src` 纳入对应纯质量规则（DateTime/JSON/日志/注释门禁）扫描范围，保证新代码注释与日志规范立即受控。

## 0.5 验收与回滚（全部命令本地跑绿）

- [ ] `dotnet build backend/MudAdmin.slnx` 通过（45 个原工程 + 4 个新 L0 + 5 个样板工程 + 2 个新测试工程，SharedKernel 原地移动后总工程数 = 原数 + 11；以 `dotnet sln` / slnx XML 计数核对）。
- [ ] 运行 2.0 目标门禁测试全绿（含负向自测与豁免棘轮自测）：
  `dotnet test backend/tests/MudAdmin.Architecture.Tests/MudAdmin.Architecture.Tests.csproj`
- [ ] 运行 Identity 样板 `Category=Component` 集成测试全绿（真实 SQLite + UoW + Outbox 同事务验证）：
  `dotnet test backend/tests/MudAdmin.Contexts.Identity.Tests --filter "Category=Component"`
  - 必含用例：创建用户并查询详情（Handler/端口/映射通）、校验失败（Validation 在 Transaction 前拦截且无脏数据）、唯一约束冲突回滚、禁用用户产生领域事件并在根事务 Commit 前写入 Outbox（断言提交前同事务可查、提交后记录可派发且重复消费被 Inbox 去重）、模拟内层异常回滚后无部分数据残留。
- [ ] 运行 1.0 旧架构门禁与契约测试确认未被破坏（按仓库 Fast 门禁脚本）：
  `dotnet test backend/tests/MudAdmin.ArchTests`（及 `dotnet test backend/tests/MudAdmin.ContractTests`，或完整执行 `./tools/gate.ps1` Fast 离线门禁确认 1.0 全量无回归）。
- [ ] 输出 Phase 0 结项说明（在 PR 描述或阶段记录中，不单建额外 md 文件除非团队评审要求）：完成了什么、遗留什么（例如业务 `Options`/`Constants` 尚未剥离属计划内 Phase 1 工作）、`MigrationExemptions.json` 基线条数、Phase 1 的输入清单。
- [ ] 回滚演练核对：确认通过 `git checkout v2-phase0-start` 或还原本 Phase 独立提交即可完整回到 1.0 结构（含 `SharedKernel` 原路径），无跨库不可逆变更。

## 依赖与顺序

0.1（冻结 ADR-0000~0007 + 打 tag + 临时指引）→ 0.2（`SharedKernel` 原地移动 + 4 个 L0 骨架项目，先完成全解决方案 csproj 引用修复编译）→ 0.3（Identity 五项目 + 独立测试组合根真实运行时集成）→ 0.4（`MudAdmin.Architecture.Tests` 与旧门禁作用域核对，可先用 0.3 代码自测规则有效性）→ 0.5（门禁/集成测试/全量 Fast 门禁验收与回滚核对）。

## 与后续 Phase 的衔接边界（防重叠）

- **Phase 1**：`SharedKernel` 业务项按目录清单剥离到上下文/对应 L1；剥离 `Infrastructure.Abstractions` 的 FreeSql/Quartz/Tokenizers 包；抽取 L1 `MudAdmin.SharedInfra.Persistence.FreeSql` 共享持久化引擎（单根 `IFreeSql`、UoW、Outbox/Inbox、DataScope、映射聚合注册）并**让 1.0 现有宿主切换运行该引擎，用 1.0 全部测试与旧 ArchTests 回归验证**；完成 `FreeSqlUnitOfWork` rollback-only 改造及嵌套假提交专项测试；Phase 0 的 UoW 桥接适配器在此替换为正式 L0 引擎调用。
- **Phase 2 / 2.x**：非 AI / AI 上下文首次迁移时**当步完成** `Features` 纵向切片、QueryHandler 上移 `Application` + Reader 落 `Infrastructure`、契约入 `Contracts`、Controller 从宿主迁入 `Context.Api` 并接入对应真实宿主装配矩阵与 Mediator `options.Assemblies`——不把 Query 上移/纵向切片主体推迟到 Phase 3 造成二次搬家。
- **Phase 3**：清理 `ITransactionalCommand` 旧标记接口与残留引用（先用 Roslyn 精确盘点约 55 个未标旧标记命令，补齐 `INonTransactionalCommand` 白名单）、删除过渡桥接代码与已清空的 `Api.Contracts`/`Infrastructure.Abstractions` 等旧程序集残余。

## 风险与缓解

| 风险 | 缓解（与任务项一致） |
|---|---|
| 样板停留在编译通过、接不上运行时与事务 | 强制 0.3 独立测试组合根接真实 FreeSql UoW/Outbox + SQLite 跑 Component 集成测试；Phase 1 再把共享引擎接入 1.0 生产宿主回归 |
| `SharedKernel` 新旧各建一份导致类型不兼容或程序集冲突 | 只允许原地 `git mv` 保留 AssemblyName 与命名空间；禁止在 `backend/src` 与 `backend/framework` 同时存在两份 `MudAdmin.SharedKernel.csproj`（DirectoryLayout 测试加断言） |
| L0 端口提前过度设计（Phase 0 就造齐 OCR/向量端口） | 0.2 明确 Phase 0 只立样板与基础事务/缓存用到的端口，其余随 Phase 2/2.x 按需补，并评审接口参数无业务 VO |
| `internal` 类型或静态 `FreeSqlEntityMappings.Configured` 在测试间串扰 | 样板类型与映射独立命名空间/显式本地映射集；测试独立 SQLite 连接与独立根 `IFreeSql`；禁止测试间共享可变全局映射 Clear |
| L1 或 SharedInfrastructure 演变成新杂物间 | 严守「只依赖 L0、L1 互不引用、无业务 Handler/VO」规则并写进 0.4 新门禁断言；新增 L1 项目需登记 ≥2 使用方清单 |
| 为躲旧门禁而整体停用 ArchTests | 0.4 明确禁止整体暂停；采用作用域收窄到 1.0 目录/程序集 + 新 `MudAdmin.Architecture.Tests` 守护 `backend/src` + 带过期 Phase 棘轮豁免 |
