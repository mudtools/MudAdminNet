# ADR-0005：架构门禁重写策略与测试验证方案

- 状态：Accepted（评审修订版）
- 日期：2026-12-24
- 修订：2026-12-24（按架构评审结论统一修订：补齐逐规则机器断言、受影响门禁台账与完整测试验证方案）

## 背景

1.0 有 30+ 个 `ArchitectureTests`（位于 `backend/tests/MudAdmin.ArchTests`），精确守护了 1.0 的**过渡态设计**：

- `CQRS` 相关门禁强制 Query Handler 必须在 `ReadModels`、`Application` 禁止 `IQueryHandler`（即方案 B）；
- `GodClassArchitectureTests` 白名单"只减不增"，把 1.0 大文件冻结；
- `coverage-thresholds.json` 硬编码 13 个 1.0 程序集名阈值，`coverage-report.ps1` 按 Cobertura assembly 名匹配；
- `PermissionCatalogTests`（L103-110）硬编码 Controller 所在 `Assemblies` 数组；
- `EventOwnershipArchitectureTests` 依赖解析 `Program.cs` 中字面量 `options.Assemblies` 写法；
- `DirectoryLayoutArchitectureTests` 直接禁止整个 `backend/src` 目录；
- `TransactionArchitectureTests` 围绕 `ITransactionalCommand` 与 `DbContext` 禁令设计。

若把 1.0 门禁原样套到 2.0，或反过来**在重构窗口整体暂停旧门禁**，都会让质量失控。正确策略是：**1.0 未迁移代码继续受原门禁保护；2.0 新代码由新建目标门禁守护；每次迁移一个切片就同步定点改写该切片对应的旧门禁规则（或加精确豁免并在 Phase 5 清零），绝不让门禁出现全局真空期。**

## 决策

### 1. 2.0 门禁工程、发现方式与可机器检查断言表

2.0 新门禁放在 `backend/tests/MudAdmin.Architecture.Tests/`（测试程序集 `MudAdmin.Architecture.Tests`），测试样本工程与生产工程全部在 `backend/MudAdmin.slnx` 中，`gate.ps1` 自动扫描 `tests/**/*.csproj`（排除 `TestKit`）发现测试工程，`TestSuiteManifestArchitectureTests` 同步维护 csproj ↔ slnx 双向一致。

**每条规则都必须回答"怎么机器检查、违反后哪个测试类红"**（`check:boundaries` 等前端门禁不在本节范围）：

| 规则域 | 具体断言 | 机器检查方式 | 测试类名（`MudAdmin.Architecture.Tests`） |
|---|---|---|---|
| 命名与目录 | csproj 文件名 == `AssemblyName` == `RootNamespace` 且以 `MudAdmin.` 开头；只允许 `backend/src/{BuildingBlocks,SharedInfrastructure,Contexts,Hosts}` 新路径，仍禁旧式 `backend/src/MudAdmin.*`；`SharedKernel` 等已移动项目不存在旧路径残留 csproj | 解析 slnx + csproj XML + 程序集元数据；扫描目录结构 | `BrandNamingArchitectureTests`（改写继承）、`DirectoryLayoutArchitectureTests`（改写） |
| L0 纯净性 | 5 个 L0 程序集无 FreeSql/Quartz/MVC/Tokenizers 包或程序集引用；不引用任何 L1/L2/L3 程序集；L0 内部引用符合 ADR-0000 §2.1 DAG；无业务实体/`Options`/业务 `Constants`（业务清单核对） | csproj `PackageReference`/`ProjectReference` + `Assembly.GetReferencedAssemblies()` + 类型命名空间/属性扫描 | `BuildingBlocksBoundaryArchitectureTests` |
| L1 边界 | L1 程序集只引用 L0 与自身技术 NuGet；不引用 `Contexts.*`/`Hosts.*`；**L1 之间零 ProjectReference/程序集引用**；除 `Persistence.FreeSql` 外 12 个 L1 零 FreeSql；`Seeding` 零 `using FreeSql`；`Translation` 调度器不注入 `IFreeSql`；L1 不含 `OperLogNotificationHandler` 等业务通知消费者与业务 `[JobExecutor]`（Quartz 自身引擎维护任务除外） | 引用图 + 源码 `using FreeSql` 扫描 + 类型构造器参数类型扫描 + Handler/通知类型命名空间扫描 | `SharedInfrastructureBoundaryArchitectureTests` |
| FreeSql 隔离 | FreeSql 程序集引用只出现在 `MudAdmin.Contexts.*.Infrastructure` 与 `MudAdmin.SharedInfra.Persistence.FreeSql`；上下文源码不出现 `new FreeSqlBuilder`；上下文 `Infrastructure` 不引用任何 L1 项目 | 引用图白名单精确比对 + Roslyn 源码扫描 | `PersistenceBoundaryArchitectureTests` |
| 上下文四层 | `Domain` 只引 L0 `SharedKernel` 且不含仓储接口/ORM；`Application` 只引本上下文 `Domain`/`Contracts`/`Application`、L0、其他上下文 `.Contracts`；`Infrastructure` 只引本上下文 `Domain/Contracts/Application` + L0 + FreeSql；`Api` 不引 `Infrastructure`；`Jobs` 只引本上下文 `Application`/`Contracts` 且不定义任何 `ICommand`/`IQuery`/`INotification` Handler 或消息 record；`Contracts` 不含 `Domain` 实体引用与 FreeSql | `ProjectReference` 图 + 编译后程序集引用与类型 `BaseType`/接口/字段属性签名反射扫描 | `ContextLayeringArchitectureTests` |
| 跨上下文与 DAG | L2 对非本上下文生产程序集的引用只能是 `*.Contracts`；跨上下文 `Contracts` 的引用关系图命中 ADR-0003 白名单且拓扑排序无环；不存在跨上下文 `InternalsVisibleTo` | 构建 L2 ProjectReference 有向图做 DFS 环检测与白名单比对；读取各 csproj `InternalsVisibleTo` ItemGroup | `ContextDependencyGraphArchitectureTests` |
| CQRS 与读端口 | 所有 Handler 实现 `Mediator` 接口且 `IsPublic`；`QueryHandler` 只在 `*.Application`；`Application` 类型构造函数/字段/方法签名不含 FreeSql 类型或 `ISelect`；`*Reader` 接口在 `Application`、实现类在对应上下文 `Infrastructure`；`*Reader` 类源码字符串字面量无写 SQL（`INSERT/UPDATE/DELETE/MERGE/ALTER/DROP/TRUNCATE`） | 反射接口与签名扫描 + Roslyn 字符串字面量 SQL 正则扫描 | `CqrsArchitectureTests` |
| 事务与事件 | 管道行为顺序固定 `Logging → Validation → Compensation → Transaction`（容器行为描述符顺序断言 + 行为执行单测）；Phase 3 起禁止 `ITransactionalCommand` 类型引用；`INonTransactionalCommand` 实现集合与**带原因白名单**精确相等；Handler 不直接调用 `IIntegrationEventTransport`；每个 `...Event` 领域事件至少有 1 个消费者；跨上下文集成事件实现 `IIntegrationEvent` 且在 `*.Contracts` | 类型扫描 + 白名单集合差集断言（多/少均失败）+ DI 描述符顺序断言 | `TransactionAndEventArchitectureTests`（扩展原 `DependencyTests`/`EventOwnershipArchitectureTests`） |
| Mediator 与宿主程序集 | 各宿主声明 `public static readonly Assembly[] MediatorAssemblyMarkers`（或 `Type[]` 标记类型数组），同时传给 `options.Assemblies` 并被测试反射读取；`options.Assemblies` 包含且仅包含本宿主允许运行的上下文 `Application`（及其他纯 Handler 宿主程序集）；**禁止包含任何 `Context.Jobs` 或 `Context.Api`**（Jobs 无 Handler、Api 仅 Controller）；`GenerateTypesAsInternal=false` | 直接反射调用宿主组合类公开静态字段，与 DI `ISender` 可解析 Handler 类型分布双向核对 | `MediatorHostRegistrationArchitectureTests`（取代依赖 `Program.cs` 字面量语法的解析） |
| Controller / 权限 / OpenAPI | 宿主声明唯一 `ApiApplicationParts` 程序集数组，同时传给 MVC `AddApplicationPart` 并被 `PermissionCatalogTests` 反射使用；Controller 动作显式权限或命中仅登录白名单；授权过滤器不抛异常返回 `R.Fail`；OpenAPI 6 分组并集 == 全量 `v1`；控制器路由/方法/权限码与基线一致 | MVC `ApplicationPartManager` 实际注册部件集合与公开数组相等断言；反射动作特性；OpenAPI 文档生成断言 | 改写 `PermissionCatalogTests`、`AuthorizationArchitectureTests`、`OpenApiGroup` 相关契约测试（放 `ContractTests` 的同步改） |
| 持久化/安全/横切既有规则迁移 | `DateTime.Now`/`Today`/`DateTimeOffset.Now` 禁用；禁止裸 `new JsonSerializerOptions`；日志只用 `[LoggerMessage]`；`long` 超 JS 安全整数序列化为字符串；`TelemetryNames` 常量唯一来源；`OutboundPolicyGuard` 唯一出站校验入口；`SingleImplementationArchitectureTests`（Quartz 配置唯一、Token 计数唯一、AI JSON 提取唯一等）**跨全部 2.0 程序集扫描**，防止每上下文各写一份重复工具 | Roslyn 语法树/语义模型扫描全部 `backend/src/**/*.cs`（按文件归属过滤 1.0/2.0） | 继承并适配原有同名 ArchitectureTests 类（全局扫描类直接扩路径，不按上下文重复放行） |
| DI 与宿主组合 | `RemoveAll`/`Replace` 单实现覆盖；集合端口用 `TryAddEnumerable`；必需业务依赖无可空参数或默认 `null`（含 `DocumentToolActionExecutor`）；`INotificationPublisher` Scoped、`IConnectionSwappedHandler` Singleton、单例不注入 Scoped；Worker 不引用任何 `*.Api`；调度切片 `SchedulingSlices:{Job\|Ai}:Jobs` 指向真实 Jobs 类 | 对每个宿主用其真实 Composition 扩展构建 `ServiceCollection` 并跑 `ValidateOnBuild`/`ValidateScopes`；反射生命周期比对；csproj 引用检查 | `HostCompositionGuardTests`（升级）、`DependencyInjectionArchitectureTests`、`SchedulingConfigArchitectureTests`（适配新命名空间与工具归属） |
| 配置与种子 | `config.manifest.json` 与配置叶子键双向一致；`RawReadWhitelist` 只含原 4 个文件（其中 2 个新路径同步更新）；种子只以 C# 声明，`db/` 下除 `db/quartz/` 外无 SQL；种子 ID 段在 `InstallSeedIdRanges` 内；`Demo` 标记与 `RunDemoData=false`；菜单 `I18nKey` 与前端语言包双向一致 | 读取 JSON 配置 manifest 与代码 Options 绑定叶子键比对；扫描 `db/` 文件扩展名；调用 L1 `InstallSeedValidator` | 继承 `ConfigManifestArchitectureTests`/`ConfigConsumptionArchitectureTests`/`SeedDataArchitectureTests`/`InstallSeedIdRange` 测试/`MenuI18nSeedArchitectureTests` |

### 2. 重构窗口纪律与"带棘轮的定点豁免"（严禁全局门禁停摆）

1. **1.0 旧 ArchTests 不整体暂停、不归档**：未迁移的 1.0 文件/程序集继续跑原 `MudAdmin.ArchTests`（`DateTime`/`JSON`/日志/事务/Seed/Config 等通用质量规则持续生效）。
2. **新旧门禁目录隔离 + 文件作用域**：原 1.0 ArchTests 按程序集扫描的规则在 Phase 0~4 中仅作用于仍存在的 1.0 程序集（以及 `SharedKernel` 原地移动后仍属同一程序集的部分，通用质量规则继续对它生效）；新建 2.0 规则放 `MudAdmin.Architecture.Tests`，扫描 `backend/src/`。
3. **允许改写的具体规则同步改写，不打全局补丁**：
   - Phase 0 立即改写 `DirectoryLayoutArchitectureTests`（放行新 `backend/src` 布局）。
   - 迁移非 AI/AI 上下文时，原 `CQRS`/`Application` 禁止 `IQueryHandler`/`ReadModels` 位置规则**改为只作用于未迁移的 1.0 `MudAdmin.Application`/`MudAdmin.Persistence.FreeSql` 程序集**（或按文件路径过滤 1.0 目录），对 2.0 程序集由 `MudAdmin.Architecture.Tests` 的 `CqrsArchitectureTests` 守护相反的新规则，两套断言互斥作用域清晰。
   - `EventOwnershipArchitectureTests` 改为读取各宿主公开的 `MediatorAssemblyMarkers` 字段（1.0 `Program.cs` 保持原写法直到同步改造，或提供 `Program.cs`/`Hosting` 统一适配器让两种读取在过渡期都工作；优先在 Phase 2 各宿主迁到新目录时一次性切到共享数组并同步改门禁）。
4. **临时豁免清单机制**（`MigrationExemptions.json`，由 `MudAdmin.Architecture.Tests` 加载并自测）：
   - 每条豁免记录四要素：`RuleId`、`TargetAssemblyOrFilePattern`、`ExpiryPhase`（整数 1~4，必填）、`Reason`。
   - **棘轮约束（有独立单测守护）**：豁免总条数只允许减少（设初始基线计数上限 `MaxExemptionCount` 存于 JSON，修改时基线数不增）；当前所处 Phase > `ExpiryPhase` 时豁免立即失效报错；规则下已无任何违规却仍留在清单里的"死豁免"报错；**禁止写整个命名空间通配符 `"MudAdmin.Contexts.*"` 式豁免**，必须精确到具体上下文与规则。
   - Phase 5 清零全部条目，**并删除 `MigrationExemptions.json` 与加载豁免机制的代码本身**（ArchTest 断言测试程序集中不存在 `MigrationExemption` 加载类型）。
5. **门禁规则必须有负向自测**：`MudAdmin.Architecture.Tests` 内为每条自定义规则附带"反例夹具"测试（构造违反该规则的临时 csproj 文本/合成类型/假源码字符串，调用规则的纯判断函数断言返回失败），防止写出永远为真的空断言。
6. 门禁清单变更同步更新本文表格；Phase 5 回写根 `AGENTS.md` 与 `backend/AGENTS.md` 并移除临时重构指引。注释门禁（G-1~G-5）同样作用于新代码（禁工单号/章节号、禁装饰线、注释行数与 140 列宽限制）。

### 3. 受影响门禁 / 工具台账（迁移时必须同次处理）

| 现有门禁 / 工具 | 迁移影响 | 处理动作与阶段 |
|---|---|---|
| `BrandNamingArchitectureTests`、`InstallSeedingBoundaryTests` | 新程序集命名/前缀要求；`Install` 仍只被 Api 引用 | Phase 0 新 csproj 直接满足；`Install` 放 `src/Hosts/Install` 后确认测试扫描的 csproj 相对路径或工程名匹配规则兼容 |
| `DirectoryLayoutArchitectureTests` | 1.0 禁 `backend/src` | Phase 0 0.4 改写白名单 |
| `TestSuiteManifestArchitectureTests` | 新增 `Architecture.Tests`、各 `Contexts.{C}.Tests`；原 9 测试 csproj 逐步合并 | 每次增删测试 csproj 同步 `MudAdmin.slnx`；模块测试并入 `Contexts.{C}.Tests` 时同次从 slnx 移除旧工程并更新断言 |
| `PermissionCatalogTests`（L103-110 硬编码 Assemblies） | Controller 迁到各 `.Api` | Phase 2 首批 Controller 迁移前改为从宿主 `ApiApplicationParts` 公开数组读取，并用 ArchTest 断言与实际 `ApplicationPartManager` 一致 |
| `ContractTests`（`openapi.baseline.json`/`golden-payloads.json`/`permissions.baseline.json`/`permission-dependencies.json`） | Controller 跨程序集发现、DTO C# 类名变更影响 schema 组件名 | 工程名与 `Baselines/` 路径不动；Controller 发现改读宿主 `ApplicationPart` 清单；逐 Phase 人工审 diff 后更新基线 |
| `EventOwnershipArchitectureTests` | 宿主迁目录、Mediator 程序集白名单变更 | 改为读取宿主共享 `MediatorAssemblyMarkers` 公开静态字段 |
| `ConfigConsumptionArchitectureTests` / `ConfigManifestArchitectureTests` / `ConfigConsistencyValidator` | `InstallSpecNormalizer.cs`/`InstallConfigPublisher.cs` 路径移动；Options 移上下文或 L1 | 同步 `RawReadWhitelist` 相对路径（仍只 4 文件）；Options 叶子键不变则 manifest 不变，否则同步 manifest 并写明消费方/level |
| `SchedulingConfigArchitectureTests` | 调度业务工具与 Jobs 从 `Platform.Scheduling`/模块迁入 `Platform` 上下文与 `Jobs` | 更新切片类型扫描程序集/命名空间白名单与调度 AI 工具命名空间断言；校验 `SchedulingSlices` 指向真实 `[JobExecutor]` 类型 |
| `CasUpdateFieldCoverageArchitectureTests` / `TransactionArchitectureTests` | 仓储从 `Persistence.FreeSql` 迁各上下文 `Infrastructure`；去掉 `ITransactionalCommand` 默认事务 | 扫描范围扩到全部 `*.Infrastructure`；保留仓储禁注 `IUnitOfWork` 断言；Phase 3 删 `ITransactionalCommand` 正断言改为负断言 |
| `GodClassArchitectureTests` / 前端 `component-budgets.json` | 556 行 Commands 文件拆分为 `Features/` 小文件 | 后端 GodClass 白名单随文件删除自动收敛（死条目报错），只减不增；前端预算不受影响 |
| `tools/coverage-thresholds.json`、`coverage-report.ps1` | 程序集改名导致阈值失配 | 见 §4.2 映射加权基线方案 |
| `tools/SeedDiff` / `SeedSmoke` / `GenCompileSmoke` | 映射贡献者分散到上下文 `Infrastructure`；`GenTemplates` 模板改版 | 改为从宿主 L3 Composition 收集 `IInstallSeedContributor`/`IEntityMappingContributor`（或通过统一 `MudAdmin.Hosting` 种子/映射聚合入口）；`GenTemplates` 生成新四层模板并用 `GenCompileSmoke` 实际编译验证 |

---

## 4. 完整测试验证方案（验证 2.0 架构与迁移正确性）

### 4.1 既有测试资产盘点与迁移拓扑

- **基线数字**：当前 9 个测试 csproj、**749 个测试 `.cs` 文件**（其中 `MudAdmin.UnitTests` 379 个文件），另有 `TestKit` 公共测试基建。
- **目标测试工程拓扑**（均位于 `backend/tests/`，满足 `TestSuiteManifestArchitectureTests` 与 `gate.ps1` 自动发现）：
  - 每个上下文一个测试工程：`backend/tests/MudAdmin.Contexts.{Context}.Tests/`（AssemblyName 同名），内部按文件夹分层：`Domain/`（纯领域单测）、`Application/`（用 Handler 直接 new + L0/仓储端口内存 Fake 或 Moq 的单测，零数据库）、`Infrastructure/`（`Category=Component` 离线 SQLite 仓储/`Reader`/数据权限/CAS/映射测试）、`Contracts/`（跨上下文 Handler 契约集成测试）。
  - 跨上下文与平台横切测试：保留 `MudAdmin.IntegrationTests`（`Category=Component` 离线 + `Category=E2E` 需环境）、`MudAdmin.UnitTests`（纯工具/L0/L1 横切单测，随迁移逐步缩小直至剩余可保留为共享横切测试工程或清空后删除），以及 `MudAdmin.Architecture.Tests`、`MudAdmin.ContractTests`。
  - 原 4+1 模块测试工程（`Demo`/`Workflow`/`DocumentLibrary`/`AiKnowledge`/`AiOrchestration`）在对应上下文迁移当步合并进 `MudAdmin.Contexts.{Context}.Tests`（`Demo` 测试随 Demo 去留处理）。
- **`InternalsVisibleTo` 更新**：把生产程序集中旧的 `InternalsVisibleTo("MudAdmin.UnitTests")` 等改为精确指向新的所属测试程序集（如 `MudAdmin.Contexts.Identity.Tests`）；**禁止**测试 B 访问上下文 A 的 `internal`（跨上下文验证只能走公开 `Contracts` 或 `ISender`）；迁移时优先将原测试的 `internal` 目标重构为公开端口行为测试或移入本上下文同程序集。
- **用例数量与 Trait 对账（防静默丢测试）**：迁移每个模块前输出一次基线清单（测试方法全名、所在文件、Trait `Category=Component/E2E`、`Requires=*` 值）；迁移完成后脚本比对同一业务断言的新旧用例映射表。`gate.ps1` Fast 模式仍会执行迁移后全部未 Skip 的测试与离线 `Category=Component`；**用例净减少必须逐条给出书面理由（如重复用例合并）并经评审批准**，不允许悄悄删测试。
- **环境缺失显式跳过**：外部 MySQL/PostgreSQL/Oracle/Qdrant 等依赖一律 `Skip.If(!ready, "原因")`（xUnit v3 或仓库既有 Skip 机制），严禁 `if (!ready) return;` 冒充通过；禁止裸 `Task.Delay` 猜时序（见 §4.7 确定性 Outbox 等待）。

### 4.2 覆盖率棘轮不降级（从 1.0 程序集映射到上下文程序集）

- 现状：`tools/coverage-thresholds.json` 有 13 个按 1.0 程序集硬编码的阈值（如 Domain 73、Identity 82、Application 58 等，供 `coverage-report.ps1` 匹配 Cobertura `<package name="...">`）。
- 2.0 改法（禁止拍脑袋给"合理初始值"导致覆盖率跳水）：
  1. 以最近一次 1.0 Full 覆盖率为基线，记录每个**源文件路径/类名**覆盖行数与被覆盖行数。
  2. 迁移切片维护 `test-coverage-map.json`（1.0 源文件/目录 → 2.0 新程序集），将每个旧程序集的历史覆盖行数按映射比例归集到承接它的新程序集（例如 1.0 `Application` 58% 拆进 Identity/Platform 后，各上下文阈值取承接旧文件行数的加权覆盖率 `floor(命中行数 / 总行数 * 100) - 容差0`，只允许 `>=` 旧映射基线）。
  3. 新写代码（Phase 0 Identity 样板、新读端口、新 UoW rollback-only 逻辑）按所在程序集阈值要求补足测试，因此新代码必须拉高而非拉低基线；`coverage-thresholds.json` 中旧程序集键迁移完一个删一个、替换为新程序集键，任何时刻键集合与实际受测生产程序集一一对应。
  4. `coverage-report.ps1` 支持 Cobertura 中新程序集名匹配；`gate.ps1 -Coverage` 与 `-Profile Full/Nightly` 开启覆盖率校验（Fast 默认关闭保持现状），Phase 5 要求全量生产程序集均在阈值表内。

### 4.3 契约、前端零破坏与权限测试

- **基线路径锁定**：`MudAdmin.ContractTests` 与 `Baselines/*.json` 路径全程不变，保护前端 `check-api-drift.mjs` 与 `gen-permissions.mjs` 的硬编码读取路径。
- **不变量断言**：每次迁移后跑 `contract-gate.ps1`（ContractTests + ArchTests）：断言 6 分组 OpenAPI 并集等于全部 `v1` 操作；黄金报文快照（JSON 字段名、嵌套结构、枚举值、字符串化 long）不发生意外变化；`permissions.baseline.json` 中权限码字符串、方法+路径不因程序集搬家而变。
- **DTO C# 改名 diff 审查**：`Bo`/`Vo` → 语义名导致 OpenAPI schema 组件名变化时，输出逐组件 diff，人工确认 `properties` 键集合与类型完全等价后才允许 `-UpdateBaseline` 更新 `openapi.baseline.json`，并在提交说明记录。
- **前端联动**：后端契约或权限基线有更新后，本地必须跑通 `frontend/` 下 `pnpm lint && pnpm typecheck && pnpm test:unit`（`pnpm lint` 已含 `check:api-drift`、`check:permissions`、`check:dict-registry` 等；若权限码集合按预期未变，`gen:permissions` 产物 diff 应为空，用此证明权限零漂移）。发布前视后端 Gate 通过情况再跑前端全量 `pnpm gate`（含产物/体积检查）。

### 4.4 宿主组合根、DI 矩阵与重资源裁剪测试

- **4 个运行宿主 × 上下文装配矩阵测试**：在测试中分别实例化 `MudAdmin.Api`、`JobWorker`、`AiWorker`、`Worker` 的真实 Composition 根（用测试配置覆盖连接串指向一次性 SQLite），设置 `ValidateOnBuild = true`、`ValidateScopes = true` 构建 ServiceProvider，断言：
  - 该宿主期望的 `ICommandHandler`/`IQueryHandler`/`INotificationHandler` 实现全部可从容器解析，`ISender.Send` 抽样解析成功；不属于该宿主的 Handler **不在 `ISender` 支持列表中**（特别是 `JobWorker` 与 `AiWorker` 的 Handler 不串台）。
  - 四个宿主都满足 `INotificationPublisher` 是 `IdempotentNotificationPublisher` 且为 Scoped；`NotificationPublisherType` 配置正确。
  - `DomainEventOutboxRelay` HostedService / 租约开关只在 `Api` 启用（含 `ManageOnly` 镜像模式判定），执行端不误抢 Outbox 中继租约；多 Worker 副本消费由 Inbox 去重兜底。
  - `HostCompositionGuard` 生命周期检查通过；`Worker` 系列宿主 `ProjectReference` 与运行时加载的 Controller 程序集列表中没有任何 `MudAdmin.Contexts.*.Api`（断言 `GetTypes()` 无 `ControllerBase` 子类被注册为 ApplicationPart）。
  - 后台执行器隔离：`AiAgentRunExecutor` 等自动运行/批量执行组件只注册在允许的执行宿主切片中，不在纯 Api Web 调度切片意外启动（对齐 `SchedulingSlices` 规则）。
- **OCR 原生/模型重资源物理裁剪测试（不靠 DI 开关假装隔离）**：
  - 静态依赖图测试：解析 `MudAdmin.Api.csproj` 与所有传递 `ProjectReference` + 生成的 `project.assets.json` NuGet 依赖闭包，断言在默认在线 OCR 未显式开启配置场景下，依赖闭包**不包含** `MudAdmin.SharedInfra.DocumentProcessing.Ocr`、`Sdcb.SimdPaddleOCR` 以及任何 OCR `Models.*` 包。
  - 发布产物检查：在 `gate.ps1 -Profile Full` 或专用检查脚本中，对 `MudAdmin.Api` 执行 `dotnet publish`（框架依赖发布即可）后检查输出目录不存在 PaddleOCR 模型文件与 onnx 原生库；同时验证 `JobWorker`（默认不跑 OCR 切片）同样满足轻量约束。

### 4.5 事务、UoW、Outbox/Inbox 与并发专项测试集（`Category=Component`，SQLite 内存/临时文件真实事务）

针对 ADR-0002 的事务模型与 1.0 `FreeSqlUnitOfWork` 隐患，必须全部落地自动化测试：

1. **默认事务与加入外层 UoW**：普通 `ICommand` 未标任何旧接口，异常时自动回滚（落库行为 0 行）；内层 `ICommand` 在已有外层 UoW 时加入同一事务，不额外开根连接/嵌套提交。
2. **嵌套内层失败被外层捕获 → 禁止假提交（核心回归测试）**：外层命令 Handler 内 `try { await sender.Send(innerFailingCommand); } catch { /* 外层尝试继续写另一条数据并正常返回 */ }`，断言外层 `ISender.Send` 最终抛出 `TransactionAbortedException`（或根因异常），且数据库中**外层那条数据也未被提交**（整库状态完全回滚）。直接覆盖并修复 1.0 `_depth==0` 静默 return 缺陷。
3. **Scope 未提交释放自动回滚**：手工开启 `IServiceScope` 发送命令后模拟未显式 Commit 的 UoW 释放，断言无脏数据落库。
4. **补偿顺序与取消令牌**：实现 `ICompensatingCommand` 的命令抛异常，断言执行顺序严格为 `Handler 抛错 → Transaction Rollback 完成 → CompensateAsync 被调用`（通过共享事件列表记录顺序）；传入一个**已取消的 `CancellationToken`**，断言 `CompensateAsync` 收到的仍是 `CancellationToken.None` 可正常执行；补偿自身抛错时向外抛出的仍是原业务异常（可用 `Assert.Same(originalException, ex)` 或类型/消息断言），Error 日志含补偿失败记录。
5. **UoW 回滚-only 与并发根因**：两个并行 `Task` 各自发命令（`AsyncLocal` 隔离）互不污染 `_rollbackOnly` 与 `AggregateEventRegistry`（专门覆盖 `ExecutionContext` 流动恢复测试）。
6. **Outbox 原子性**：构造 Handler 在保存聚合后抛异常，断言业务表与 Outbox 表**同时无记录**；成功时业务行与 Outbox 行同事务提交，且在 Commit 完成前 Outbox 行不可被外部连接读到。
7. **崩溃恢复与 Inbox 幂等**：模拟「Commit 成功 → 立即派发前进程崩溃」（测试用端口在 Commit 后、Dispatch 前抛模拟崩溃/直接跳过立即派发），断言 Outbox 中存在 `Pending` 行；随后手动启动/触发 `DomainEventOutboxRelay`（用可控测试时钟推进租约到期时间），断言其通过租约抢占并派发成功；再人为重复投递同一事件 ID 两次，断言 `EventInbox` 去重使业务消费者只生效一次。覆盖多消费者并发消费同一 Inbox 键竞争测试。
8. **读己之写（read-your-own-writes）**：命令 Handler 在根事务 Commit 前发一个 `IQuery`，其 `Reader` 使用 Scoped `IFreeSql`，断言能查到本事务内刚插入但尚未提交的实体（若误开新连接此断言必失败）。
9. **CAS 与提案幂等**：迁移保留 `TransactionScopeTests`、`BillRuleConcurrencyTests`、`TransactionPipelineBehaviorTests`；对 `ConfirmAiToolActionCommand` 做并发 20 路同时确认测试，断言 `TryConfirmAsync` CAS 只有一个成功，外部 `IAiToolActionExecutor` 被执行**恰好一次**，执行失败路径正确回退 `RevertToPendingAsync`。
10. **读端口只读强制**：`PersistenceBoundaryArchitectureTests` 源码扫描之外，运行时用一个试图通过只读会话执行写 SQL 的违规 `Reader` 反例验证 Dapper/ADO 执行层在只读上下文抛错或被测试拦截（如实现只读连接包装器拦截非 SELECT 命令文本）。

### 4.6 Schema、种子、安装与多方言矩阵测试

- **实体映射元数据快照比对（Phase 2/2.x 每上下文必跑，Phase 4 全量复核）**：用 FreeSql `CodeFirst.GetTableByEntity(type)` 从 1.0 映射集与 2.0 聚合映射集分别导出规范化 JSON 快照（表名、列名、类型、长度/精度、是否可空、默认值、主键、索引名与列序、忽略属性列表）。断言 2.0 相对 1.0 **零非预期 Diff**；若 Phase 4 建模有意改列/合并表，Diff JSON 入库作为人工评审记录，并在迁移说明写明理由。
- **种子与安装门禁全保留**：`SeedDataArchitectureTests`（`db/` 无新增 SQL）、`InstallSeedIdRanges` 段校验、`Demo` 标记过滤、`RunDemoData=false`（用户删除演示数据后重跑启动同步绝不复活）、`MenuI18nSeedArchitectureTests`（种子菜单 `I18nKey` ↔ `frontend` 语言包文件双向一致，语言包路径不随后端迁移改变）。
- **工具冒烟**：`tools/SeedSmoke` 在一次性空库上跑两遍种子同步验证幂等（支持 `--provider` 与连接串参数，`gate.ps1 -IncludeSeedSmoke` 按需触发）；`tools/SeedDiff` 输出迁移前后只读种子差异报告（预期为空或逐项批准）；`Install` 后首次启动 → 管理员登录 → 权限菜单拉通 E2E 测试（`Category=E2E`）。
- **方言矩阵口径诚实声明**：离线默认 `gate.ps1` Fast 的 `Category=Component` 使用 **SQLite**；CI 集成环境增加 **MySQL** 真实库跑仓储/UoW/Outbox/数据权限/乐观锁集成测试；PostgreSQL、Oracle、SqlServer 三方言语义依赖环境——有环境变量时执行 `Category=E2E`，无环境时必须 `Skip.If(...)` 显式跳过，或在无环境用例中只做**映射元数据与方言 SQL 生成语法断言**，绝不声称已完成五种真实数据库运行验证。Quartz DDL 仅来自 `db/quartz/`。

### 4.7 AI 子系统与横切门禁专项验证

- **AI 架构测试迁移与重写**（纳入 `MudAdmin.Architecture.Tests` 或 AI 测试专属类，跨全部 2.0 程序集全局扫描）：
  - `AiChatArchitectureTests`：重写构造函数依赖数量预算（1.0 Turns ≤10 / Chat ≤4 的口径在纵向切片后按新的用例编排器与运行时入口重新测定基线，**阈值只降不升**并登记构成）；禁止 `IServiceProvider`/`IServiceScopeFactory` 服务定位器滥用（确需工厂处白名单登记）；MAF（`Microsoft.Extensions.AI`）具体类型只允许出现在指定适配器/执行器/工厂程序集（L1 `Ai.Providers`/`Ai.Tooling` 及显式登记的执行器），`Domain`/纯 `Contracts` 不出现 MAF 类型。
  - `AiAssetOptionalPortNullArchitectureTests`：扫描 AI 相关类构造函数参数，禁止可空引用端口类型或 `= null` 默认参数；改测「可选能力未注册时容器解析/集合为空回退行为」与「必需能力缺失时 `ValidateOnBuild` 立即失败」两种正向行为。`DocumentToolActionExecutor` 必测非空构造参数与未注册 `ToolKey` 的可读错误消息。
  - `AiOrchestrationArchitectureTests`：禁止 1.0 遗留多代理废弃符号/旧入口类跨上下文复活。
  - `SingleImplementationArchitectureTests`：Token 计数（仅 L1 `Ai.Tooling` 一个 `ITokenCounter` 实现）、AI 回复 JSON 提取（仅 `Ai.Tooling` 一个）、超级管理员判定（仅 `Identity` 一处权威实现）、Quartz 配置入口唯一，均跨整个解决方案所有上下文程序集反射扫描 `GetInterfaces()` 计数 == 1（排除测试 Fake 与显式 Null 兜底类型，Null 兜底与真实实现的注册互斥由 DI 矩阵测试验证）。
- **确定性 Outbox/Inbox 集成测试辅助器**：提供测试基建 `OutboxTestDrain.WaitUntilIdleAsync(timeout, TimeProvider)`——循环轮询 Outbox 无未投递行 + 触发同步派发，超时用 `TimeProvider` 或 Stopwatch 上限控制并在超时时抛出包含未投递 Outbox ID/异常详情的诊断信息；**禁止**测试里写死 `await Task.Delay(2000)` 依赖机器速度。
- **配额解析单一口径测试**：`AiQuotaTrialQuery`（额度试算）与 `AiQuotaReserver`（Lua 原子预扣实扣）共用同一个 `AiQuotaResolver` 核心；单元测试用同一配额策略/用户分配 fixture，断言无并发时试算可用额度 == 预扣前可用额度，且策略缓存键与版本一致；`QuotaPolicyChangedIntegrationEvent` 消费后断言会话内额度快照立即刷新（而不是只等后台定时器或下一次自然 TTL 过期）。
- **AI 运行时行为回归**：
  - SSE 流式 chunk 顺序、结束标记与黄金报文兼容（JSON 字段不变）；
  - 工具调用链：propose → confirm → 重复 confirm 幂等返回既有结果 / 冲突拒绝；外部执行失败走补偿/回退；
  - 单轮工具调用预算 `AiToolTurnBudget`：调用次数递减正确，触发模型降级重投（retry with fallback model）时预算计数按规则重置/不超限（按 1.0 明确语义断言）；
  - `GuardedAIFunction` 防护超时、异常信封结构、单条返回截断上限与指标（Meter 名来自 `TelemetryNames`）均生效；业务工具列表不对 MCP 外部端点暴露（MCP 工具列表过滤断言）；
  - 文档 AI 工具（`DocumentToolSource`）：无文档功能权限时不进入查询直接拒绝；有功能权限但无文档 ACL 权限时返回**统一文案「文档不存在或无权访问」**（不泄露文档是否存在），且与不存在 ID 的返回字节级一致；
  - `AiKnowledge` 向量存储契约测试套件（同一套 `IVectorStore` 契约用例跑 BuiltIn 离线通过，Qdrant 用 `Skip.If` 按 `Requires=Qdrant` 在提供环境时跑真实连通与检索一致性，PgVector 同理）；分块与推荐共享 `QuestionTextPatterns` 正则常量结果一致。

## 理由

- 让旧门禁继续保护未迁移代码，让新门禁精确守护新代码，消除重构期"要么全红要么裸奔"的两难。
- 覆盖率按源文件映射加权、契约基线路径不动、测试数量与 Trait 对账，避免架构重构悄悄变成测试删减和质量降级。

## 影响

- Phase 0 即交付 `MudAdmin.Architecture.Tests` 最小集（含规则负向自测与豁免棘轮测试）和 Identity 样板 Component 集成测试，不等 Phase 5 才补测试。
- Phase 5 门禁豁免与豁免加载代码一并删除，`coverage-thresholds.json` 全量覆盖新生产程序集。

## 关联

- ADR-0000（迁移映射与宿主矩阵）、ADR-0001（分层）、ADR-0002（事务模型）、ADR-0004（持久化边界与 EF Core 评估）、ADR-0007（AI 测试要点落地）、phase-0-task-list。
