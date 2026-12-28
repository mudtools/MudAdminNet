# ADR-0005：架构门禁与测试验证方案

- 状态：Accepted
- 日期：2026-12-24

## 1. 门禁工程、发现方式与机器检查断言

2.0 新门禁放在 `backend/tests/MudAdmin.Architecture.Tests/`（测试程序集 `MudAdmin.Architecture.Tests`），测试工程与生产工程全部在 `backend/MudAdmin.slnx` 中，`gate.ps1` 自动扫描 `tests/**/*.csproj`（排除 `TestKit`）发现测试工程，`TestSuiteManifestArchitectureTests` 同步维护 csproj ↔ slnx 双向一致。

**每条规则都必须回答"怎么机器检查、违反后哪个测试类红"**（`check:boundaries` 等前端门禁不在本节范围）：

| 规则域 | 具体断言 | 机器检查方式 | 测试类名（`MudAdmin.Architecture.Tests`） |
|---|---|---|---|
| 命名与目录 | csproj 文件名 == `AssemblyName` == `RootNamespace` 且以 `MudAdmin.` 开头；只允许 `backend/src/{BuildingBlocks,SharedInfrastructure,Contexts,Hosts}` 新路径，仍禁旧式 `backend/src/MudAdmin.*`；`SharedKernel` 等已移动项目不存在旧路径残留 csproj | 解析 slnx + csproj XML + 程序集元数据；扫描目录结构 | `BrandNamingArchitectureTests`、`DirectoryLayoutArchitectureTests` |
| L0 纯净性 | 5 个 L0 程序集无 FreeSql/Quartz/MVC/Tokenizers 包或程序集引用；不引用任何 L1/L2/L3 程序集；L0 内部引用符合 ADR-0000 §一 DAG；无业务实体/`Options`/业务 `Constants`（业务清单核对） | csproj `PackageReference`/`ProjectReference` + `Assembly.GetReferencedAssemblies()` + 类型命名空间/属性扫描；包白名单精确相等 | `BuildingBlocksBoundaryArchitectureTests` |
| L1 边界 | L1 程序集只引用 L0 与自身技术 NuGet；不引用 `Contexts.*`/`Hosts.*`；**L1 之间零 ProjectReference/程序集引用**；除 `Persistence.FreeSql` 外 13 个 L1 零 FreeSql；`Seeding` 零 `using FreeSql`；`Translation` 调度器不注入 `IFreeSql`；L1 不含 `OperLogNotificationHandler` 等业务通知消费者与业务 `[JobExecutor]`（Quartz 自身引擎维护任务除外） | 引用图 + 源码 `using FreeSql` 扫描 + 类型构造器参数类型扫描 + Handler/通知类型命名空间扫描 | `SharedInfrastructureBoundaryArchitectureTests` |
| 包白名单 | 每个生产 csproj 直接 `PackageReference` 与 `LayerPackageWhitelist.json` 精确相等；L2 零 `Microsoft.Extensions.Http`/`.Resilience`/`Npgsql`/`Microsoft.Extensions.AI`/`OpenAI`/`new HttpClient`/`IHttpClientFactory`；仅 L1 `Http.Outbound` 引用 HTTP 实现包；仅 `Identity.Infrastructure` 允许 BCrypt/Jwt/SkiaSharp；仅 L1 `Ai.Providers`/`Persistence.FreeSql`（及 Provider 包）允许 `Npgsql`/FreeSql | 解析 csproj XML 与 `Directory.Packages.props`，源码 Roslyn 扫描 `new HttpClient`；传递程序集引用检查 | `LayerPackageArchitectureTests` |
| 跨上下文数据归属 | 各上下文只能访问本上下文实体映射对应的表（L1 引擎 Outbox/Inbox 表除外）；跨上下文原始 SQL 表名/查询实体命中他上下文表即红；跨上下文只读契约必须是批量入参/分页返回形态 | 通过全部 `IEntityMappingContributor` 生成表→上下文注册表，扫描 `Infrastructure` 源码 SQL 字面量与 FreeSql 查询实体；反射检查跨上下文 Query 签名 | `ContextDataOwnershipArchitectureTests` |
| FreeSql 隔离 | FreeSql 程序集引用只出现在 `MudAdmin.Contexts.*.Infrastructure` 与 `MudAdmin.SharedInfra.Persistence.FreeSql`；上下文源码不出现 `new FreeSqlBuilder`；上下文 `Infrastructure` 不引用任何 L1 项目 | 引用图白名单精确比对 + Roslyn 源码扫描 | `PersistenceBoundaryArchitectureTests` |
| 上下文四层 | `Domain` 只引 L0 `SharedKernel` 且不含仓储接口/ORM；`Application` 只引本上下文 `Domain`/`Contracts`/`Application`、L0、其他上下文 `.Contracts`；`Infrastructure` 只引本上下文 `Domain/Contracts/Application` + L0 + FreeSql；`Api` 不引 `Infrastructure`；`Jobs` 只引本上下文 `Application`/`Contracts` 且不定义任何 `ICommand`/`IQuery`/`INotification` Handler 或消息 record；`Contracts` 不含 `Domain` 实体引用与 FreeSql | `ProjectReference` 图 + 编译后程序集引用与类型 `BaseType`/接口/字段属性签名反射扫描 | `ContextLayeringArchitectureTests` |
| 跨上下文与 DAG | L2 对非本上下文生产程序集的引用只能是 `*.Contracts`；跨上下文 `Contracts` 的引用关系图命中 ADR-0003 白名单且拓扑排序无环；不存在跨上下文 `InternalsVisibleTo` | 构建 L2 ProjectReference 有向图做 DFS 环检测与白名单比对；读取各 csproj `InternalsVisibleTo` ItemGroup | `ContextDependencyGraphArchitectureTests` |
| CQRS 与读端口 | 所有 Handler 实现 `Mediator` 接口且 `IsPublic`；`QueryHandler` 只在 `*.Application`；`Application` 类型构造函数/字段/方法签名不含 FreeSql 类型或 `ISelect`；`*Reader` 接口在 `Application`、实现类在对应上下文 `Infrastructure`；`*Reader` 类 Roslyn 语义扫描：无 `IAdo` 引用、无 `IFreeSql.Insert/Update/Delete/ExecuteNonQuery/ExecuteAffrows` 调用、Dapper 仅 `Query*` 只读方法、字符串字面量 SQL 仅允许 `SELECT`/`WITH` 开头（出现 `INSERT/UPDATE/DELETE/MERGE/ALTER/DROP/TRUNCATE` 即红） | 反射接口与签名扫描 + Roslyn 语法树/语义模型分析（附负向夹具：含写 SQL 字符串与含 `ExecuteNonQuery` 的违规 Reader 必须判红） | `CqrsArchitectureTests` / `PersistenceBoundaryArchitectureTests` |
| 事务与事件 | 管道行为顺序固定 `Logging → Validation → Compensation → Transaction`（容器行为描述符顺序断言 + 行为执行单测）；Phase 3 起禁止 `ITransactionalCommand` 类型引用；`INonTransactionalCommand` 实现集合与**带原因/分类白名单**精确相等，`ExternalIo` 基线计数只允许随登记同步增长、`PureMemory` 只减不增；`CommandTransactionInventory.json` 覆盖全部命令 Handler；Handler 不直接调用 `IIntegrationEventTransport`；每个 `...Event` 领域事件至少有 1 个消费者且消费者标 `[InboxHandler]`/`[SkipInbox]`；集成事件实现 `IIntegrationEvent`、`[EventType]` 且定义在 `*.Contracts`；同一 Scope 并发 `ISender.Send` 抛 `ConcurrentUowUsageException`；`ExceptionResponseMapper` 对 `TransactionAbortedException`/`ConcurrentUowUsageException` 映射到 `HttpStatus.Error` 且保留根因 | 类型扫描 + 白名单集合差集断言（多/少均失败）+ DI 描述符顺序断言 + 源码扫描 `[InboxHandler]`/`[EventType]` + 并发组件测试 + 映射单测 | `TransactionAndEventArchitectureTests`（扩展原 `DependencyTests`/`EventOwnershipArchitectureTests`）、`InboxHandlerArchitectureTests` |
| Mediator 与宿主闭包 | **宿主 `AddMediator` 内必须写成编译期常量字面量** `options.Assemblies = [typeof(XxxApplicationMarker), typeof(XxxContractsMarker), ...]`（Mediator 3.0.2 源生成器在编译期解析，不接受 `static readonly` 字段/变量或 `Assembly[]`）；另声明 `public static readonly Type[] MediatorAssemblyMarkers` 仅供测试反射读取，**不是** `options.Assemblies` 的实参；`options.Assemblies` 必须**精确等于**宿主引用的上下文 `Application`+`Contracts` 集合（`Core` 永远在内），且**禁止包含任何 `Context.Jobs`/`Context.Api`/`Domain`/`Infrastructure`**；宿主 csproj 引用必须包含其 Handler/SPI 传递闭包（扫描 `ISender.Send` 目标消息类型与注入的 Contracts SPI，提供方 `Application`+`Infrastructure` 必须在列，如 `AiWorker` 必须含 `Workflow`）；`options.GenerateTypesAsInternal = false` | ① Roslyn 解析宿主组合源码 `options.Assemblies` 的 `typeof(...)` 列表；② 反射 `MediatorAssemblyMarkers`；③ 断言 ①==②、与宿主 csproj 引用上下文的 `Application`+`Contracts` 精确相等、源码扫描闭包 ⊆ 引用；④ 合成闭包图测试（负向夹具：传静态字段、漏列提供方 Application、列入 Jobs、AiWorker 漏 Workflow 均必红） | `MediatorHostRegistrationArchitectureTests`、`HostClosureArchitectureTests` |
| Controller / 权限 / OpenAPI | 宿主声明唯一 `ApiApplicationParts` 程序集数组，同时传给 MVC `AddApplicationPart` 并被 `PermissionCatalogTests` 反射使用；Controller 动作显式权限或命中仅登录白名单；授权过滤器不抛异常返回 `R.Fail`；OpenAPI 6 分组并集 == 全量 `v1`；控制器路由/方法/权限码与基线一致 | MVC `ApplicationPartManager` 实际注册部件集合与公开数组相等断言；反射动作特性；OpenAPI 文档生成断言 | 改写 `PermissionCatalogTests`、`AuthorizationArchitectureTests`、`OpenApiGroup` 相关契约测试（放 `ContractTests` 的同步改） |
| 持久化/安全/横切既有规则 | `DateTime.Now`/`Today`/`DateTimeOffset.Now` 禁用；禁止裸 `new JsonSerializerOptions`；日志只用 `[LoggerMessage]`；`long` 超 JS 安全整数序列化为字符串；`TelemetryNames` 常量唯一来源；`OutboundPolicyGuard` 唯一出站校验入口；`SingleImplementationArchitectureTests`（Quartz 配置唯一、Token 计数唯一、AI JSON 提取唯一等）**跨全部 2.0 程序集扫描** | Roslyn 语法树/语义模型扫描全部 `backend/src/**/*.cs`（按文件归属过滤 1.0/2.0） | 继承并适配原有同名 ArchitectureTests 类（全局扫描类直接扩路径，不按上下文重复放行） |
| DI 与宿主组合 | `RemoveAll`/`Replace` 单实现覆盖；集合端口用 `TryAddEnumerable`；必需业务依赖无可空参数或默认 `null`（含 `DocumentToolActionExecutor`）；**重型可选能力的缺省端口显式注册 Disabled/Null 实现**（轻量 `AddDocumentProcessing()` 注册 Disabled `IDocumentOcrEngine`/`IDocumentLayoutAnalyzer`，调用抛可读异常；`AddDocumentProcessingOcr()` `RemoveAll+Add` 覆盖）；`INotificationPublisher` Scoped、`IConnectionSwappedHandler` Singleton、单例不注入 Scoped；Worker 不引用任何 `*.Api`；调度切片 `SchedulingSlices:{Job\|Ai}:Jobs` 指向真实 Jobs 类，且所有 `[JobExecutor]` 类型实现 L0 Quartz-free 任务基类/接口（`Jobs` 程序集零 `Quartz` 命名空间引用） | 对每个宿主用其真实 Composition 扩展构建 `ServiceCollection` 并跑 `ValidateOnBuild`/`ValidateScopes`；反射生命周期比对；csproj 引用检查；Roslyn 扫描 `[JobExecutor]` 基类来源与 `Jobs` 程序集 Quartz 引用 | `HostCompositionGuardTests`、`DependencyInjectionArchitectureTests`、`SchedulingConfigArchitectureTests` |
| 配置与种子 | `config.manifest.json` 与配置叶子键双向一致；`RawReadWhitelist` 只含原 4 个文件（其中 2 个新路径同步更新）；种子只以 C# 声明，`db/` 下只允许 `db/quartz/` 与 `db/migrations/2.0/*.sql`（后者必须登记编号/幂等标记并在 `tools/DataMigration` 清单内）；种子 ID 段在 `InstallSeedIdRanges` 内；`Demo` 标记与 `RunDemoData=false`；模块启用按 `MudAdmin.Contexts.{Context}.*` 已加载 + `Modules:{Name}:Enabled` 判定；菜单 `I18nKey` 与前端语言包双向一致；可观测性日志过滤/告警配置与新命名空间同步 | 读取 JSON 配置 manifest 与代码 Options 绑定叶子键比对；扫描 `db/` 文件扩展名与迁移清单；调用 L1 `InstallSeedValidator`；扫描 `TelemetryNames` 与告警文档关键字 | 继承 `ConfigManifestArchitectureTests`/`ConfigConsumptionArchitectureTests`/`SeedDataArchitectureTests`/`InstallSeedIdRange` 测试/`MenuI18nSeedArchitectureTests` |

## 2. 重构窗口纪律与带棘轮的定点豁免（严禁全局门禁停摆）

1. **1.0 旧 ArchTests 不整体暂停、不归档**：未迁移的 1.0 文件/程序集继续跑原 `MudAdmin.ArchTests`（`DateTime`/`JSON`/日志/事务/Seed/Config 等通用质量规则持续生效）。
2. **新旧门禁目录隔离 + 文件作用域**：原 1.0 ArchTests 按程序集扫描的规则在迁移期间仅作用于仍存在的 1.0 程序集（含原地移动后的 `SharedKernel` 的通用质量规则）；新建 2.0 规则放 `MudAdmin.Architecture.Tests`，扫描 `backend/src/`。
3. **具体规则同步改写，不打全局补丁**：
   - Phase 0 立即改写 `DirectoryLayoutArchitectureTests`（放行新 `backend/src` 布局）。
   - 迁移非 AI/AI 上下文时，原 `CQRS`/`Application` 禁止 `IQueryHandler`/`ReadModels` 位置规则改为只作用于未迁移的 1.0 `MudAdmin.Application`/`MudAdmin.Persistence.FreeSql` 程序集（或按文件路径过滤 1.0 目录），2.0 程序集由 `MudAdmin.Architecture.Tests` 的 `CqrsArchitectureTests` 守护相反的新规则，两套断言作用域互斥。
   - `EventOwnershipArchitectureTests` 改为读取各宿主公开的 `MediatorAssemblyMarkers` 字段（1.0 `Program.cs` 保持原写法直到同步改造；优先在 Phase 2 各宿主迁到新目录时一次性切到共享数组并同步改门禁）。
4. **临时豁免清单机制**（`MigrationExemptions.json`，由 `MudAdmin.Architecture.Tests` 加载并自测）：
   - 每条豁免记录四要素：`RuleId`、`TargetAssemblyOrFilePattern`、`ExpiryPhase`（整数 1~4，必填）、`Reason`。
   - **棘轮约束（有独立单测守护）**：豁免总条数只允许减少（初始基线计数上限 `MaxExemptionCount` 存于 JSON，修改时基线数不增）；当前所处 Phase > `ExpiryPhase` 时豁免立即失效报错；规则下已无任何违规却仍留在清单里的"死豁免"报错；**禁止写整个命名空间通配符 `"MudAdmin.Contexts.*"` 式豁免**，必须精确到具体上下文与规则。
   - Phase 5 清零全部条目，**并删除 `MigrationExemptions.json` 与加载豁免机制的代码本身**（ArchTest 断言测试程序集中不存在 `MigrationExemption` 加载类型）。
5. **门禁规则必须有负向自测**：`MudAdmin.Architecture.Tests` 内为每条自定义规则附带反例夹具测试（构造违反该规则的临时 csproj 文本/合成类型/假源码字符串，调用规则的纯判断函数断言返回失败），防止写出永远为真的空断言。
6. 门禁清单变更同步更新本文表格；Phase 5 回写根 `AGENTS.md` 与 `backend/AGENTS.md` 并移除临时重构指引。注释门禁（G-1~G-5）同样作用于新代码（禁工单号/章节号、禁装饰线、注释行数与 140 列宽限制）。

## 3. 受影响门禁 / 工具台账（迁移时必须同次处理）

| 现有门禁 / 工具 | 迁移影响 | 处理动作与阶段 |
|---|---|---|
| `BrandNamingArchitectureTests`、`InstallSeedingBoundaryTests` | 新程序集命名/前缀要求；`Install` 仍只被 Api 引用 | Phase 0 新 csproj 直接满足；`Install` 放 `src/Hosts/Install` 后确认测试扫描的 csproj 相对路径或工程名匹配规则兼容 |
| `DirectoryLayoutArchitectureTests` | 1.0 禁 `backend/src` | Phase 0 改写路径白名单 |
| `TestSuiteManifestArchitectureTests` | 新增 `Architecture.Tests`、各 `Contexts.{C}.Tests`；原 9 测试 csproj 逐步合并 | 每次增删测试 csproj 同步 `MudAdmin.slnx`；模块测试并入 `Contexts.{C}.Tests` 时同次从 slnx 移除旧工程并更新断言 |
| `PermissionCatalogTests`（硬编码 `Assemblies`） | Controller 迁到各 `.Api` | Phase 2 首批 Controller 迁移前改为从宿主 `ApiApplicationParts` 公开数组读取，并用 ArchTest 断言与实际 `ApplicationPartManager` 一致 |
| `ContractTests`（`openapi.baseline.json`/`golden-payloads.json`/`permissions.baseline.json`/`permission-dependencies.json`） | Controller 跨程序集发现、DTO C# 类名变更影响 schema 组件名 | 工程名与 `Baselines/` 路径不动；Controller 发现改读宿主 `ApplicationPart` 清单；逐 Phase 人工审 diff 后更新基线 |
| `EventOwnershipArchitectureTests` | 宿主迁目录、Mediator 程序集白名单变更 | 改为读取宿主共享 `MediatorAssemblyMarkers` 公开静态字段 |
| `ConfigConsumptionArchitectureTests` / `ConfigManifestArchitectureTests` / `ConfigConsistencyValidator` | `InstallSpecNormalizer.cs`/`InstallConfigPublisher.cs` 路径移动；Options 移上下文或 L1 | 同步 `RawReadWhitelist` 相对路径（仍只 4 文件）；Options 叶子键不变则 manifest 不变，否则同步 manifest 并写明消费方/level |
| `SchedulingConfigArchitectureTests` | 调度业务工具与 Jobs 从 `Platform.Scheduling`/模块迁入 `Platform` 上下文与 `Jobs` | 更新切片类型扫描程序集/命名空间白名单与调度 AI 工具命名空间断言；校验 `SchedulingSlices` 指向真实 `[JobExecutor]` 类型 |
| `CasUpdateFieldCoverageArchitectureTests` / `TransactionArchitectureTests` | 仓储从 `Persistence.FreeSql` 迁各上下文 `Infrastructure`；去掉 `ITransactionalCommand` 默认事务 | 扫描范围扩到全部 `*.Infrastructure`；保留仓储禁注 `IUnitOfWork` 断言；Phase 3 删 `ITransactionalCommand` 正断言改为负断言 |
| `GodClassArchitectureTests` / 前端 `component-budgets.json` | 556 行 Commands 文件拆分为 `Features/` 小文件 | 后端 GodClass 白名单随文件删除自动收敛（死条目报错），只减不增；前端预算不受影响 |
| `tools/coverage-thresholds.json`、`coverage-report.ps1` | 程序集改名导致阈值失配 | 见 §4.2 映射加权基线方案；`coverage-report.ps1` 移除 `framework/` 前缀硬编码，路径以 `test-coverage-map.json` 为准 |
| 构建·容器·脚本资产 | `hosts/*/Dockerfile`、`publish.ps1`、`run*.ps1`、`AppHost.csproj`、`appsettings.Shared.json` Link、`ip2region_v4.xdb` Content、`launchSettings.json`、CI workflow 路径矩阵 | 按 ADR-0000 §十 清单同 PR 修改；`ConfigManifestArchitectureTests` 校验 `Link` 相对路径可解析；`docker-images` 构建 smoke 纳入 Phase 5 验证 |
| Outbox/Inbox/Job 稳定标识 | `DomainEventOutboxSerializer` 改稳定 `EventType` 键；消费者加 `[InboxHandler]`；`[JobExecutor]` 显式稳定名；`LegacyEventTypeAliases`/`LegacyInboxHandlerAliases`/`JobExecutorAliases` | 由 `OutboxSerializerContractTests`/`InboxHandlerArchitectureTests`/`SchedulingConfigArchitectureTests` 与 `tools/OutboxDrain` 校验；各上下文切换前 Pending=0 断言（ADR-0000 §十一） |
| 宿主非 Controller 文件（61 文件）与 `MudAdmin.Api` 装配 | 按 ADR-0000 §九 逐类迁至 `Hosting`/上下文/L1；`Program.cs` 按矩阵重写 | `HostCompositionGuardTests`、`HostClosureArchitectureTests` 守护；`Hosting` 不引 `Contexts.*` 断言 |
| `tools/SeedDiff` / `SeedSmoke` / `GenCompileSmoke` | 映射贡献者分散到上下文 `Infrastructure`；`GenTemplates` 模板改版 | 改为从宿主 L3 Composition 收集 `IInstallSeedContributor`/`IEntityMappingContributor`（或通过统一 `MudAdmin.Hosting` 种子/映射聚合入口）；`GenTemplates` 生成新四层模板并用 `GenCompileSmoke` 实际编译验证 |

## 4. 测试验证方案

### 4.1 测试资产盘点与迁移拓扑

- **基线数字**：当前 9 个测试 csproj、**749 个测试 `.cs` 文件**（其中 `MudAdmin.UnitTests` 379 个文件），另有 `TestKit` 公共测试基建。
- **目标测试工程拓扑**（均位于 `backend/tests/`，满足 `TestSuiteManifestArchitectureTests` 与 `gate.ps1` 自动发现）：
  - 每个上下文一个测试工程：`backend/tests/MudAdmin.Contexts.{Context}.Tests/`（AssemblyName 同名），内部按文件夹分层：`Domain/`（纯领域单测）、`Application/`（用 Handler 直接 new + L0/仓储端口内存 Fake 或 Moq 的单测，零数据库）、`Infrastructure/`（`Category=Component` 离线 SQLite 仓储/`Reader`/数据权限/CAS/映射测试）、`Contracts/`（跨上下文 Handler 契约集成测试）。
  - 跨上下文与平台横切测试：保留 `MudAdmin.IntegrationTests`（`Category=Component` 离线 + `Category=E2E` 需环境）、`MudAdmin.UnitTests`（纯工具/L0/L1 横切单测，随迁移逐步缩小直至剩余可保留为共享横切测试工程或清空后删除），以及 `MudAdmin.Architecture.Tests`、`MudAdmin.ContractTests`。
  - 原 4+1 模块测试工程（`Demo`/`Workflow`/`DocumentLibrary`/`AiKnowledge`/`AiOrchestration`）在对应上下文迁移当步合并进 `MudAdmin.Contexts.{Context}.Tests`；`Demo` 模块及其测试在 Phase 2a 随模块删除同步移除，用例清单核销留痕。
- **`InternalsVisibleTo` 更新**：把生产程序集中旧的 `InternalsVisibleTo("MudAdmin.UnitTests")` 等改为精确指向新的所属测试程序集（如 `MudAdmin.Contexts.Identity.Tests`）；**禁止**测试 B 访问上下文 A 的 `internal`（跨上下文验证只能走公开 `Contracts` 或 `ISender`）。
- **用例数量与 Trait 对账（防静默丢测试）**：迁移每个模块前输出一次基线清单（测试方法全名、所在文件、Trait `Category=Component/E2E`、`Requires=*` 值）；迁移完成后脚本比对同一业务断言的新旧用例映射表。`gate.ps1` Fast 模式仍会执行迁移后全部未 Skip 的测试与离线 `Category=Component`；**用例净减少必须逐条给出书面理由（如重复用例合并）并经评审批准**。
- **环境缺失显式跳过**：外部 MySQL/PostgreSQL/Oracle/Qdrant 等依赖一律 `Skip.If(!ready, "原因")`（xUnit v3 或仓库既有 Skip 机制），严禁 `if (!ready) return;` 冒充通过；禁止裸 `Task.Delay` 猜时序（见 §4.7 确定性 Outbox 等待）。

### 4.2 覆盖率棘轮不降级（从 1.0 程序集映射到上下文程序集）

1. 以最近一次 1.0 Full 覆盖率为基线，记录每个**源文件路径/类名**覆盖行数与被覆盖行数。
2. 迁移切片维护 `test-coverage-map.json`（1.0 源文件/目录 → 2.0 新程序集），将每个旧程序集的历史覆盖行数按映射比例归集到承接它的新程序集（各上下文阈值取承接旧文件行数的加权覆盖率 `floor(命中行数 / 总行数 * 100)`，只允许 `>=` 旧映射基线）。
3. 新写代码（Phase 0 Identity 样板、新读端口、新 UoW rollback-only 逻辑）按所在程序集阈值要求补足测试，新代码必须拉高而非拉低基线；`tools/coverage-thresholds.json` 中旧程序集键迁移完一个删一个、替换为新程序集键，任何时刻键集合与实际受测生产程序集一一对应。
4. `coverage-report.ps1` 支持 Cobertura 中新程序集名匹配；`gate.ps1 -Coverage` 与 `-Profile Full/Nightly` 开启覆盖率校验（Fast 默认关闭），Phase 5 要求全量生产程序集均在阈值表内。

### 4.3 契约、前端零破坏与权限测试

- **基线路径锁定**：`MudAdmin.ContractTests` 与 `Baselines/*.json` 路径全程不变，保护前端 `check-api-drift.mjs` 与 `gen-permissions.mjs` 的硬编码读取路径。
- **不变量断言**：每次迁移后跑 `contract-gate.ps1`（ContractTests + ArchTests）：断言 6 分组 OpenAPI 并集等于全部 `v1` 操作；黄金报文快照（JSON 字段名、嵌套结构、枚举值、字符串化 long）不发生意外变化；`permissions.baseline.json` 中权限码字符串、方法+路径不因程序集搬家而变。
- **DTO C# 改名 diff 审查**：`Bo`/`Vo` → 语义名导致 OpenAPI schema 组件名变化时，输出逐组件 diff，人工确认 `properties` 键集合与类型完全等价后才允许 `-UpdateBaseline` 更新 `openapi.baseline.json`，并在提交说明记录。
- **前端联动**：后端契约或权限基线有更新后，本地必须跑通 `frontend/` 下 `pnpm lint && pnpm typecheck && pnpm test:unit`；若权限码集合未变，`gen:permissions` 产物 diff 应为空。发布前再跑前端全量 `pnpm gate`。
- **接口行为等价回归（迁移 characterization）**：每个阶段迁出 Controller/Handler 集合必须产出全量路由清单（HTTP method + path + 权限码 + Action/返回 DTO）与迁出前快照 diff 为 0；写命令保留或新增 characterization 测试（固定输入 → 断言表状态/领域事件/响应）；查询类复用 1.0 现有 IntegrationTests 并每上下文至少补 1 条 SQLite `Category=Component` 读端口测试（覆盖分页、`OrderByMapper` 排序白名单、`ApplyDataPermissionAsync` 过滤与 `read-your-own-writes`）。

### 4.4 宿主组合根、DI 矩阵与重资源裁剪测试

- **4 个运行宿主 × 上下文装配矩阵测试**：在测试中分别实例化 `MudAdmin.Api`、`MudAdmin.JobWorker`、`MudAdmin.AiWorker`、`MudAdmin.Worker` 的真实 Composition 根（用测试配置覆盖连接串指向一次性 SQLite），设置 `ValidateOnBuild = true`、`ValidateScopes = true` 构建 ServiceProvider，断言：
  - 该宿主期望的 `ICommandHandler`/`IQueryHandler`/`INotificationHandler` 实现全部可从容器解析，`ISender.Send` 抽样解析成功；不属于该宿主的 Handler **不在 `ISender` 支持列表中**（`JobWorker` 与 `AiWorker` 的 Handler 不串台）。
  - 常驻核心 `Core`（`Identity`/`Platform`/`AiGovernance`）的 `Application`+`Infrastructure` 在所有运行宿主均可解析；`MudAdmin.AiWorker` 同时含 `Workflow`（因 `AiOrchestration` 发 `StartProcessCommand`）；宿主 csproj 引用与 `HostClosureArchitectureTests` 计算的传递闭包一致（新增跨上下文 `ISender` 调用而忘加引用时该测试必红）。
  - 四个宿主都满足 `INotificationPublisher` 是 `IdempotentNotificationPublisher` 且为 Scoped；`NotificationPublisherType` 配置正确。
  - `DomainEventOutboxRelay` HostedService / 租约开关严格按配置 `Outbox:Relay:Mode`（默认仅 `Api` 为 `Primary`，`Worker` 为 `Disabled` 或 `Failover`；启动校验至少一个宿主 `Primary` 且每种事件类型有消费者），执行端不误抢租约；多 Worker 副本消费由 Inbox 去重兜底。
  - `HostCompositionGuard` 生命周期检查通过；`Worker` 系列宿主 `ProjectReference` 与运行时加载的 Controller 程序集列表中没有任何 `MudAdmin.Contexts.*.Api`（断言 `GetTypes()` 无 `ControllerBase` 子类被注册为 ApplicationPart）。
  - 后台执行器隔离：`AiAgentRunExecutor` 等自动运行/批量执行组件只注册在允许的执行宿主切片中，不在纯 Api Web 调度切片启动（对齐 `SchedulingSlices` 规则）。
- **OCR 原生/模型重资源物理裁剪测试**：
  - 静态依赖图测试：解析 `MudAdmin.Api.csproj` 与所有传递 `ProjectReference` + 生成的 `project.assets.json` NuGet 依赖闭包，断言在默认在线 OCR 未显式开启配置场景下，依赖闭包**不包含** `MudAdmin.SharedInfra.DocumentProcessing.Ocr`、`Sdcb.SimdPaddleOCR` 以及任何 OCR `Models.*` 包。
  - 发布产物检查：在 `gate.ps1 -Profile Full` 或专用检查脚本中，对 `MudAdmin.Api` 执行 `dotnet publish`（框架依赖发布即可）后检查输出目录不存在 PaddleOCR 模型文件与 onnx 原生库；同时验证 `JobWorker`（默认不跑 OCR 切片）同样满足轻量约束。
  - **轻量宿主 DI 不因 OCR 缺失失败**：不引用 `DocumentProcessing.Ocr` 的宿主其 `ValidateOnBuild=true` 必须通过（轻量 `AddDocumentProcessing()` 注册显式 Disabled `IDocumentOcrEngine`/`IDocumentLayoutAnalyzer`）；断言从容器解析 `IDocumentOcrEngine` 得到 Disabled 实现、调用 `ExtractAsync` 抛带可读文案的业务异常而非 `NullReferenceException`；装配 OCR 的 Worker 宿主断言解析到真实实现（`RemoveAll+Add` 覆盖后描述符唯一）。并扫描 Api `MediatorAssemblyMarkers` 对应 `Application` 程序集中构造函数直接依赖 `IDocumentOcrEngine` 的 Handler 清单，必须为空或仅存在于不被 Api 列出的 Worker 专属程序集。
- **Outbox Relay 消费者覆盖矩阵测试**：枚举全部带 `[EventType]` 的集成事件与领域通知事件类型及其 `INotificationHandler<>` 注册宿主；断言每个事件类型至少存在一个 `Outbox:Relay:Mode=Primary` 的宿主注册了消费者，且部署清单中至少一个宿主为 `Primary`（默认 `Api`）；对每个宿主分别断言 `DomainEventOutboxRelay` 是否注册符合配置矩阵（关闭时不抢租约，`Failover` 仅在主租约过期时接管）；补充多 Relay 实例并发租约抢占测试：两个 Relay 实例（独立 `IFreeSql` 连接指向同一 SQLite 文件/共享内存库）同时轮询，同一 Outbox 行只被一个实例抢占派发，另一实例保持跳过，`EventInbox` 保证最终只消费一次；稳定键测试断言 HTTP/迁移后 Handler 改名导致 `EventType`/`HandlerId` 变化时旧键仍可经别名映射命中，未注册键转 `DeadLetter` 而非重试风暴。

### 4.5 事务、UoW、Outbox/Inbox 与并发专项测试集（`Category=Component`，SQLite 内存/临时文件真实事务）

1. **默认事务与加入外层 UoW**：普通 `ICommand` 未标任何旧接口，异常时自动回滚（落库行为 0 行）；内层 `ICommand` 在已有外层 UoW 时加入同一事务，不额外开根连接/嵌套提交。
2. **嵌套内层失败被外层捕获 → 禁止假提交**：外层命令 Handler 内 `try { await sender.Send(innerFailingCommand); } catch { /* 外层继续写另一条数据并正常返回 */ }`。断言内层 `RollbackAsync` 只标记 `_rollbackOnly` 并保留根事务（后续外层写入仍加入同一根事务，不自动提交）；外层最终 `ISender.Send` 必须抛出 `TransactionAbortedException` 且 `Assert.Same(originalException, ex.InnerException)`，数据库中**内层与外层在本次根事务内的所有写入均不存在**（整库状态完全回滚、Outbox 无新增行）。另补负向：外层 `catch` 后不写任何数据直接返回，同样必须抛 `TransactionAbortedException`；不捕获异常正常传播路径只抛原始业务异常（不替换为 `TransactionAbortedException`）。
3. **Scope 未提交释放自动回滚**：手工开启 `IServiceScope` 发送命令后模拟未显式 Commit 的 UoW 释放，断言无脏数据落库。
4. **补偿顺序与取消令牌**：实现 `ICompensatingCommand` 的命令抛异常，断言执行顺序严格为 `Handler 抛错 → Transaction Rollback 完成 → CompensateAsync 被调用`（通过共享事件列表记录顺序）；传入一个**已取消的 `CancellationToken`**，断言 `CompensateAsync` 收到的仍是 `CancellationToken.None` 可正常执行；补偿自身抛错时向外抛出的仍是原业务异常（`Assert.Same(originalException, ex)`），Error 日志含补偿失败记录。
5. **UoW 回滚-only 与并发根因**：两个并行 `Task` 各自发命令（`AsyncLocal` 隔离）互不污染 `_rollbackOnly` 与 `AggregateEventRegistry`。
6. **Outbox 原子性**：构造 Handler 在保存聚合后抛异常，断言业务表与 Outbox 表**同时无记录**；成功时业务行与 Outbox 行同事务提交，且在 Commit 完成前 Outbox 行不可被外部连接读到。
7. **崩溃恢复与 Inbox 幂等**：模拟「Commit 成功 → 立即派发前进程崩溃」（测试用端口在 Commit 后、Dispatch 前抛模拟崩溃/直接跳过立即派发），断言 Outbox 中存在 `Pending` 行；随后手动启动/触发 `DomainEventOutboxRelay`（用可控测试时钟推进租约到期时间），断言其通过租约抢占并派发成功；再人为重复投递同一事件 ID 两次，断言 `EventInbox` 去重使业务消费者只生效一次。覆盖多消费者并发消费同一 Inbox 键竞争测试。
8. **读己之写（read-your-own-writes）**：命令 Handler 在根事务 Commit 前发一个 `IQuery`，其 `Reader` 使用 Scoped `IFreeSql`，断言能查到本事务内刚插入但尚未提交的实体（若误开新连接此断言必失败）。
9. **CAS 与提案幂等**：迁移保留 `TransactionScopeTests`、`BillRuleConcurrencyTests`、`TransactionPipelineBehaviorTests`；对 `ConfirmAiToolActionCommand` 做并发 20 路同时确认测试，断言 `TryConfirmAsync` CAS 只有一个成功，外部 `IAiToolActionExecutor` 被执行**恰好一次**，执行失败路径正确回退 `RevertToPendingAsync`。
10. **读端口只读强制（语义门禁）**：`PersistenceBoundaryArchitectureTests`/`CqrsArchitectureTests` 用 Roslyn 语义模型扫描全部 `*Reader` 类实现：禁止引用 `IAdo`、禁止调用 `IFreeSql.Insert/Update/Delete/ExecuteNonQuery/ExecuteAffrows` 等写 API、Dapper 仅允许 `Query*` 只读方法、字符串字面量 SQL 仅允许 `SELECT`/`WITH` 开头。每个规则附负向夹具测试（构造含 `Ado.ExecuteNonQuery` 调用、含 `UPDATE` SQL 字面量、引用 `IAdo` 的假 Reader 源码，断言判定函数返回违规）。
11. **同一 Scope 并发 UoW 守卫**：同一 `IServiceScope` 内用 `Task.WhenAll` 并发 `ISender.Send` 两个写命令，断言至少一个（或两个先后进入）抛 `ConcurrentUowUsageException`，不出现字段竞态/脏提交/Outbox 错乱；改用两个独立 `CreateAsyncScope()` 并发发送则两事务各自独立提交成功、`AggregateEventRegistry`/Inbox 互不串扰；同步断言 `ScopedFreeSqlProxy` 在事务内 `Ado` 查询走同一连接、`CodeFirst` 只读转发根实例。
12. **异常 → 响应映射契约**：`ExceptionResponseMapper` 单测覆盖 `TransactionAbortedException`（`InnerException` 为原业务根因，`Code=HttpStatus.Error`，HTTP 200）、`ConcurrentUowUsageException`、`DomainException`、`ServiceException`、未处理异常；断言过滤器与最外层异常中间件产出字节级一致 `R` 体；客户端断开仍按既有无响应语义处理。
13. **Outbox/Inbox 稳定键与迁移兼容**：`DomainEventOutboxSerializer` 往返只含稳定 `EventType` 与 JSON `Payload`（无程序集限定名）；1.0 旧行经 `LegacyEventTypeAliases` 解析成功；未知类型/超重试转 `DeadLetter` 且 `DeadLetterReason` 可读；`EventInbox` 按 `{HandlerId}:{EventId}` 去重且同一事件重复投递仅生效一次，别名窗内旧 `Handler.FullName` 键仍命中；`tools/OutboxDrain` 对 `Pending>0` 返回非零退出码。
14. **`[JobExecutor]` 稳定名**：`SchedulingConfigArchitectureTests` 断言所有 `[JobExecutor]` 名称唯一且等于显式常量、`sys_job` 既有名称（含 `aiAgentRun`）均可解析、改名必须在 `JobExecutorAliases` 登记；Quartz `JobDataMap` 新旧信封映射契约测试通过。

### 4.6 Schema、种子、安装与多方言矩阵测试

- **实体映射元数据快照比对（Phase 2/2.x 每上下文必跑，Phase 4 全量复核）**：用 FreeSql `CodeFirst.GetTableByEntity(type)` 从 1.0 映射集与 2.0 聚合映射集分别导出规范化 JSON 快照（表名、列名、类型、长度/精度、是否可空、默认值、主键、索引名与列序、忽略属性列表）。断言 2.0 相对 1.0 **零非预期 Diff**；若 Phase 4 建模有意改列/合并表，Diff JSON 入库作为人工评审记录。
- **种子与安装门禁全保留**：`SeedDataArchitectureTests`（`db/` 仅允许 `db/quartz/` 与 `db/migrations/2.0/*.sql`，后者登记编号与幂等头并由 `tools/DataMigration` 执行）、`InstallSeedIdRanges` 段校验、`Demo` 标记过滤、`RunDemoData=false`（用户删除演示数据后重跑启动同步绝不复活）、`MenuI18nSeedArchitectureTests`（种子菜单 `I18nKey` ↔ `frontend` 语言包文件双向一致）、模块启用按上下文程序集 + `Modules:{Name}:Enabled` 判定（不再反射 `MudAdmin.Modules.*`）。
- **工具冒烟**：`tools/SeedSmoke` 在一次性空库上跑两遍种子同步验证幂等（支持 `--provider` 与连接串参数，`gate.ps1 -IncludeSeedSmoke` 按需触发）；`tools/SeedDiff` 输出迁移前后只读种子差异报告（预期为空或逐项批准）；`Install` 后首次启动 → 管理员登录 → 权限菜单拉通 E2E 测试（`Category=E2E`）。
- **方言矩阵口径**：离线默认 `gate.ps1` Fast 的 `Category=Component` 使用 **SQLite**；CI 集成环境增加 **MySQL** 真实库跑仓储/UoW/Outbox/数据权限/乐观锁集成测试；PostgreSQL、Oracle、SqlServer 方言依赖环境——有环境变量时执行 `Category=E2E`，无环境时必须 `Skip.If(...)` 显式跳过，或在无环境用例中只做**映射元数据与方言 SQL 生成语法断言**。Quartz DDL 仅来自 `db/quartz/`。

### 4.7 AI 子系统与横切门禁专项验证

- **AI 架构测试迁移与重写**（纳入 `MudAdmin.Architecture.Tests` 或 AI 测试专属类，跨全部 2.0 程序集全局扫描）：
  - `AiChatArchitectureTests`：构造函数依赖数量预算（1.0 基线 Turns ≤10 / Chat ≤4；纵向切片后按新的用例编排器与运行时入口重新测定并登记构成，现行为 **Turns ≤11 / Chat ≤4**，任何阈值调整须在构成登记中留痕）；禁止 `IServiceProvider`/`IServiceScopeFactory` 服务定位器滥用（确需工厂处白名单登记）；MAF（`Microsoft.Extensions.AI`）具体类型只允许出现在指定适配器/执行器/工厂程序集（L1 `Ai.Providers`/`Ai.Tooling` 及显式登记的执行器），`Domain`/纯 `Contracts` 不出现 MAF 类型。
  - `AiAssetOptionalPortNullArchitectureTests`：扫描 AI 相关类构造函数参数，禁止可空引用端口类型或 `= null` 默认参数；改测「可选能力未注册时容器解析/集合为空回退行为」与「必需能力缺失时 `ValidateOnBuild` 立即失败」两种正向行为。`DocumentToolActionExecutor` 必测非空构造参数与未注册 `ToolKey` 的可读错误消息。
  - `AiToolingSpiArchitectureTests`：工具 SPI 接口与闭包 DTO 只能定义在 L0 `Platform.Abstractions.AiTooling`；`Documents`/`Platform`/`Workflow`/`AiKnowledge` 不得引用 `AiGovernance.Contracts`；`AiGovernance.Application` 通过 `IEnumerable<IAiToolSource>`/`IEnumerable<IAiToolActionExecutor>`（L0 接口）聚合业务工具，工具源实现仅 `TryAddEnumerable` 注册；负向夹具覆盖「在业务上下文 Contracts 中重复定义 `IAiToolSource`」「业务 Application 引用 `AiGovernance.Contracts`」均判红。
  - `AiOrchestrationArchitectureTests`：禁止 1.0 遗留多代理废弃符号/旧入口类跨上下文复活。
  - `SingleImplementationArchitectureTests`：Token 计数（仅 L1 `Ai.Tooling` 一个 `ITokenCounter` 实现）、AI 回复 JSON 提取（仅 `Ai.Tooling` 一个）、超级管理员判定（仅 `Identity` 一处权威实现）、Quartz 配置入口唯一，均跨整个解决方案所有上下文程序集反射扫描 `GetInterfaces()` 计数 == 1（排除测试 Fake 与显式 Null 兜底类型，Null 兜底与真实实现的注册互斥由 DI 矩阵测试验证）。
- **确定性 Outbox/Inbox 集成测试辅助器**：提供测试基建 `OutboxTestDrain.WaitUntilIdleAsync(timeout, TimeProvider)`——循环轮询 Outbox 无未投递行 + 触发同步派发，超时用 `TimeProvider` 或 Stopwatch 上限控制并在超时时抛出包含未投递 Outbox ID/异常详情的诊断信息；**禁止**测试里写死 `await Task.Delay(2000)`。
- **配额解析单一口径测试**：`AiQuotaTrialQuery`（额度试算）与 `AiQuotaReserver`（Lua 原子预扣实扣）共用同一个 `AiQuotaResolver` 核心；单元测试用同一配额策略/用户分配 fixture，断言无并发时试算可用额度 == 预扣前可用额度，且策略缓存键与版本一致；`QuotaPolicyChangedIntegrationEvent` 消费后断言会话内额度快照立即刷新（不是只等后台定时器或下一次自然 TTL 过期）。
- **AI 运行时行为回归**：
  - SSE 流式 chunk 顺序、结束标记与黄金报文兼容（JSON 字段不变）；
  - 工具调用链：propose → confirm → 重复 confirm 幂等返回既有结果 / 冲突拒绝；外部执行失败走补偿/回退；
  - 单轮工具调用预算 `AiToolTurnBudget`：调用次数递减正确，触发模型降级重投（retry with fallback model）时预算计数按规则重置/不超限；
  - `GuardedAIFunction` 防护超时、异常信封结构、单条返回截断上限与指标（Meter 名来自 `TelemetryNames`）均生效；业务工具列表不对 MCP 外部端点暴露（MCP 工具列表过滤断言）；
  - 文档 AI 工具（`DocumentToolSource`）：无文档功能权限时不进入查询直接拒绝；有功能权限但无文档 ACL 权限时返回**统一文案「文档不存在或无权访问」**（不泄露文档是否存在），且与不存在 ID 的返回字节级一致；
  - `AiKnowledge` 向量存储契约测试套件（同一套 `IVectorStore` 契约用例跑 BuiltIn 离线通过，Qdrant 用 `Skip.If` 按 `Requires=Qdrant` 在提供环境时跑真实连通与检索一致性，PgVector 同理）；分块与推荐共享 `QuestionTextPatterns` 正则常量结果一致。

## 5. 交付要求

- Phase 0 即交付 `MudAdmin.Architecture.Tests` 最小集（含规则负向自测与豁免棘轮测试）和 Identity 样板 Component 集成测试；同时交付 4 项前置验证结论（失败即回炉，不得带入 Phase 1）：
  1. Mediator 3.0.2 源生成器在 `net10.0` + `net11.0` 双 TFM 下 `options.Assemblies = [typeof(...), ...]` 编译期字面量可生成注册，且与测试反射 `MediatorAssemblyMarkers` 一致；
  2. `tools/OutboxDrain` 与 `LegacyEventTypeAliases`/`LegacyInboxHandlerAliases` 清单产出（盘点现有 Outbox Pending、Inbox 键、`sys_job` 执行器名）；
  3. `CommandTransactionInventory.json` 初稿（全部现有命令 Handler 的 `Transactional`/`PureMemory`/`ExternalIo` 分类）；
  4. `LayerPackageWhitelist.json` 初稿与全部现有 csproj 的差异清零计划（含 Identity BCrypt/Jwt/SkiaSharp、Workflow/AiKnowledge Core 的 HTTP/Npgsql 迁移归属）。
- Phase 5 门禁豁免与豁免加载代码一并删除，`coverage-thresholds.json` 全量覆盖新生产程序集；每个 Phase 的量化退出判据与回滚方式见 ADR-0000 §十三。

## 关联

- ADR-0000（归属映射与宿主矩阵）、ADR-0001（分层）、ADR-0002（事务模型）、ADR-0004（持久化边界）、ADR-0007（AI 测试要点落地）、phase-0-task-list。
