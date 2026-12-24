# ADR-0004：持久化策略 —— FreeSql 隔离、共享持久化引擎与 EF Core 评估

- 状态：Accepted（评审修订版）
- 日期：2026-12-24
- 修订：2026-12-24（按架构评审结论统一修订，补充 EF Core 深度评估与共享持久化引擎）

## 背景

1.0 使用 FreeSql + CodeFirst 做 ORM，本身生产力可用，但 ORM 泄漏面较广：

- Query Handler 落在 `Persistence.FreeSql`（读侧"方案 B"），使持久化适配器同时承担仓储与读模型两种职责；另一部分读 Handler 直接写在 Application 里用 `ISelect<T>` 查询。
- `Persistence.FreeSql` 引用 `Domain`/`Application`（反向依赖业务层）；`Infrastructure.Abstractions.csproj` 直接引用 FreeSql 包并暴露 `ISelect` 等类型，污染所有引用方。
- 实体映射依赖进程级静态可变状态（如 `FreeSqlEntityMappings.Configured` 全局集合的 Clear/HashSet 累积），多上下文/多测试容器并存时有 Clear 竞争与映射串扰风险。
- 数据权限（`ApplyDataPermissionAsync`）、`OrderByMapper` 排序白名单、乐观锁 `Version` 与显式 `.Set` CAS（`CasUpdateFieldCoverageArchitectureTests`）是 1.0 重要资产，切 ORM 必须等价重建。

## 决策

### 1. 保留 FreeSql，严格限定允许出现的程序集（修正初稿过宽/矛盾表述）

FreeSql（`using FreeSql`、`ISelect<T>`、`IFreeSql`、`IAdo`、FreeSql 扩展方法、`FreeSqlBuilder`）**只允许**出现在以下两类程序集：

1. 各上下文的 **`{Context}.Infrastructure`**（`MudAdmin.Contexts.{C}.Infrastructure`）；
2. L1 唯一共享持久化引擎 **`MudAdmin.SharedInfra.Persistence.FreeSql`**（修正初稿"只允许在各上下文 Infrastructure"漏掉共享引擎的矛盾；门禁程序集白名单同步精确写这两项）。

其余一切程序集——包括 `Domain`、`Application`、`Contracts`、`Api`、`Jobs`、**全部 L0 BuildingBlocks**、除 `Persistence.FreeSql` 外的**全部 L1 适配器**、L3 `Hosting`/`Install`——均**零 FreeSql 引用**（既查 csproj PackageReference/传递引用，也查编译后程序集 `GetReferencedAssemblies()` 与源码 `using`/全限定名）。

- 仓储接口 `I{Aggregate}Repository` 定义在 `{Context}.Application`（`Ports/` 或用例目录），实现 `FreeSql{Aggregate}Repository` 在本上下文 `Infrastructure/Persistence/Repositories/`。
- **仓储构造注入 Scoped `IFreeSql`（代理）而非 `IUnitOfWork`**（遵守 `TransactionArchitectureTests` 既有约束：仓储不得构造注入 `IUnitOfWork`）。Scoped `IFreeSql` 代理由 L1 引擎提供，自动委托给当前环境事务（`UnitOfWorkManager` / 当前 `FreeSqlUnitOfWork` 持有的连接与事务），无事务时委托给进程根 `IFreeSql`。
- 保存实体后仓储或 Handler 调 `AggregateEvents.MarkSaved(entity)`（保留既有约束），由根 UoW 在提交前统一收集领域事件写 Outbox。
- 除 `Persistence.FreeSql` 外的 L1 适配器需要数据访问时，一律通过 L0 端口由 L3 组合注入，或像 `Translation` 的 5 个业务 Provider 一样放到对应上下文 `Infrastructure` 实现 L0 `ITranslationProvider` 接口（Provider 在上下文 `Infrastructure` 内用仓储或 Scoped `IFreeSql` 查询并自然加入当前 UoW，`L1 TranslationService` 只按 `TypeKey` 分发与缓存，自身不注入 `IFreeSql`）。
- Dapper 等微 ORM 逃生舱：只允许在上下文 `Infrastructure` 内通过 L1 引擎提供的当前 UoW `DbConnection`/`IDbConnection` 端口或 Scoped `IFreeSql` 底层连接执行（参数化 SQL，不新建独立未纳入 UoW 的连接），且同样遵守第 4 节只读 SQL 扫描。

### 2. 关于切换 EF Core 的专项评估（回应 P0-1 数据库读写问题）

**结论：不采用 EF Core 替换 FreeSql，也不采用 FreeSql（写）+ EF Core（读）双 ORM。P0-1 的正解是「读端口（Reader Port）隔离 + L1 共享 FreeSql 引擎」，而不是换 ORM。**

#### 2.1 为什么换 EF Core 解决不了 P0-1 的根因

P0-1 的病根不是「FreeSql 这个 ORM 不好」，而是 **Application 层直接依赖了 ORM 查询类型（`ISelect<T>`/`IFreeSql`）与持久化程序集**。EF Core 并不是更干净的天然边界：如果把 EF Core 的 `DbContext` 注入 Application Handler，只是把 `ISelect<T>` 泄漏替换成 **`DbContext`/`DbSet<T>`/`IQueryable<T>`/ChangeTracker/SaveChanges** 泄漏——`IQueryable<T>` 的 LINQ 谓词与导航属性加载策略同样会把 EF Core 的延迟加载、追踪行为和提供程序翻译限制带进 Application。

只要建立 `I{UseCase}Reader` 读端口（Application 定义纯 DTO 接口 + Infrastructure 写 SQL/ORM 投影实现），**FreeSql 与 EF Core 都能做到 Application 零 ORM**；反过来，没有读端口纪律，换成 EF Core 一样漏。因此为 P0-1 换 ORM 属于"用最高迁移成本换一个与根因无关的变量"。

#### 2.2 切换 EF Core 的真实成本清单（对 1.0 代码逐项评估）

| 成本/风险项 | 1.0 现状证据 | 换 EF Core 的后果 |
|---|---|---|
| 显式实体映射全量重写 | 各 `EntityMappings.*.cs` 与 `IEntityMappingContributor` 使用 FreeSql Fluent API（`EntityTypeConfiguration`/`FluentApi` 风格列名、长度、索引、忽略属性映射） | 全部改写为 EF `IEntityTypeConfiguration<T>`，且需保证列名/索引/精度完全一致，否则 CodeFirst/Migrate 产生大量非预期 DDL |
| CodeFirst 自动建表/补列能力丧失或重度改造 | 1.0 安装向导（`Install`）、`SeedSmoke`、`SeedDiff` 以及大量单测 fixture（`_fsql.CodeFirst.SyncStructure`）直接依赖 FreeSql `CodeFirst.SyncStructure` 在 MySQL/PostgreSQL/SqlServer/Oracle/SQLite 五方言自动同步结构 | EF Core `EnsureCreated()` 不做模型增量演进，`Migrate()` 需要为 5 个数据库方言分别维护迁移脚本与历史表；安装向导"按目标库一键同步表结构"链路必须重造，违背仓库 `CodeFirst 自动同步业务表`（仅 Quartz DDL 例外）的既定架构约束 |
| UoW / 环境事务 / Outbox 原子性重写 | `FreeSqlUnitOfWork` + `UnitOfWorkManager` + `Scoped IFreeSql` 在同一 `AsyncLocal` 下跨仓储/读查询共享连接与事务；Outbox 在 `Commit()` 前写同一事务 | 需整体改为 EF `DbContext`（Scoped 实例）+ `IDbContextTransaction` + 嵌套/rollback-only 包装；还要解决 EF Core 上下文内部缓存导致同一 UoW 内多次读取旧值/追踪冲突问题，1.0 基于 SQL 即时投影的语义改变 |
| 数据权限与横切扩展重写 | `ApplyDataPermissionAsync` 等基于 `ISelect` 表达式扩展，配合全局过滤器与 `DisableGlobalFilter`；`OrderByMapper` 白名单排序；`Version` 乐观锁 + `.Set` 显式 CAS 更新（有 `CasUpdateFieldCoverageArchitectureTests` 守护） | 需用 EF `HasQueryFilter` / 自定义 LINQ `IQueryable` 扩展 / `ExecuteUpdateAsync` 重写；EF 变更追踪器与 `ExecuteUpdate`（绕过追踪直接 SQL）混用时极易出现"刚更新又拿旧追踪值覆盖回去"，CAS 覆盖测试要全部重写 |
| 数据库驱动与多目标框架对齐风险 | 当前统一走 FreeSql 适配 `MySqlConnector`、`Microsoft.Data.Sqlite`（SqliteCore）等，与 Quartz 方言、`net10.0;net11.0` 双 TFM 已跑通 | EF Core 社区/商业 Provider 对 .NET 大版本存在跟进滞后风险：典型如 MySQL 的 Pomelo 社区包经常晚于 EF Core 主版本发布，Oracle 官方 EF Provider 也对 EF 版本严格绑定；双 TFM（net10/net11）下版本矩阵维护成本显著增加 |
| 测试与工具链大面积重写 | 749 个测试 `.cs` 文件（9 个测试 csproj）中数百个用例直接持有 `_fsql`（`IFreeSql`）做夹具初始化与断言；另有 `GenTemplates`/`GenCompileSmoke`、`TransactionScopeTests`、`TransactionArchitectureTests`（现有断言明确禁止 `DbContext`/`BaseRepository` 出现在仓储架构中） | 数百个测试夹具、种子写入、`SeedDiff` 元数据读取、`GenTemplates` 生成模板与架构测试规则都要重写或推翻， diff 爆炸且偏离"重构业务边界"的主目标 |
| 双 ORM 并存方案（FreeSql 写 + EF Core 读） | — | **明确否决**：同一实体两套映射定义（列名/忽略字段漂移）、两套生命周期与连接模型（`DbContext` 追踪缓存 vs FreeSql 即时 SQL）、事务边界要靠手工 `UseTransaction` 对齐，复杂度高于单 ORM + 读端口数倍 |

#### 2.3 保留 FreeSql 的收益与代价控制

- 收益：CodeFirst 五方言建表、Outbox/UoW、数据权限扩展、乐观锁/CAS 测试、`SeedSmoke`/`SeedDiff` 与 1.0 大部分基础设施测试可直接保留；迁移 diff 集中在"读端口位置与归属"而非"SQL 重写"。
- 代价与控制：FreeSql 不强制聚合根私有 setter/DDD 封装，领域建模纪律由 ADR-0001/Phase 4 聚合审查保证（映射无参构造与可写 setter 保留给 ORM，业务方法走工厂与行为，ArchTest 限制 Domain 只被 Factory/行为修改核心不变量）；通过 L0 `ISchemaProvisioner` 与显式映射元数据快照对比锁住表结构稳定性。

### 3. L1 共享持久化引擎 `MudAdmin.SharedInfra.Persistence.FreeSql`（新增明确落点）

**核心规则：一个业务数据库在一个进程内只允许一个根 `IFreeSql` 实例、一套 UoW 管理器与一套 Outbox 表**。任何上下文不得在自己的 `Add{Context}Infrastructure` 中调用 `new FreeSqlBuilder()` 另建根实例（ArchTest 源码扫描禁止上下文程序集出现 `FreeSqlBuilder`）。

由 L3 宿主调用 `services.AddSharedFreeSqlPersistence(configuration, options)` 统一装配，L1 引擎程序集包含：

- `FreeSqlConfigurator`（多方言 Provider 配置、根 `IFreeSql` Singleton 注册）+ Scoped `IFreeSql` 代理注册（把根 `IFreeSql` 调用代理到当前 `UnitOfWorkManager` 的活动事务连接）。
- `UnitOfWorkManager`（FreeSql 官方环境事务管理器，基于 AsyncLocal）+ `FreeSqlUnitOfWork`（实现 L0 `MudAdmin.Persistence.Abstractions.IUnitOfWork`，含 ADR-0002 §6 的 rollback-only 改造与 `Propagation.Required` 加入外层 UoW 语义）。
- `AggregateEventRegistry`（AsyncLocal 领域事件暂存槽）、Outbox/Inbox 实体类与 FreeSql 映射（**只定义在 L1 引擎这一处，供全局共用，L0 只放纯接口端口，避免 L1 反向引用任何 L2 类型**）：`DomainEventOutboxWriter`、`DomainEventOutboxRelay`（租约重试，仅 Api 开启）、`OutboxDispatcher`（提交后立即派发，`CancellationToken.None`）、`OutboxCleaner`、`EventInbox`、`IdempotentNotificationPublisher`。
- `ApplyDataPermissionAsync` / DataScope 查询扩展、软删除/全局过滤配置、`OrderByMapper` 排序白名单、显式 CAS 扩展（迁移自 1.0 `Persistence.FreeSql` 的横切实现，依赖的数据权限用户上下文信息从 L0 技术上下文端口 `ICurrentUserContext` 等获取，由 L3 桥接 HTTP/后台身份，不引用 `Application` 或 `Domain` 业务类型）。
- `FreeSqlSeedDataAccess`（实现 L0 `ISeedDataAccess`，由 `Seeding` 项目原位置移入本引擎，使 L1 `Seeding` 零 `using FreeSql`）。
- `ISchemaProvisioner` 实现：封装 `IFreeSql.CodeFirst` DDL/表探测能力，供 `Scheduling.Quartz` 的 `QuartzSchemaInitializer`、安装向导与启动映射同步通过 L0 接口调用，避免 L1 间互引或 `Scheduling.Quartz` 引用 FreeSql。
- 实体映射聚合器：收集 L3 已装配上下文的 `IEnumerable<IEntityMappingContributor>`（各上下文 `Infrastructure` 实现）+ L1 Outbox/Inbox 映射，调用一次 CodeFirst `SyncStructure`。
- **映射注册去静态可变全局状态**：替换 1.0 `FreeSqlEntityMappings.Configured` 的进程级静态 `Clear()`/`HashSet` 模式，改为「以根 `IFreeSql` 实例为键的 `ConditionalWeakTable<IFreeSql, ExplicitMappingRegistry>` 注册表 + 宿主启动期一次性显式构建不可变映射集」，在注册时检测重复表名/重复实体类型映射（不同实体映射到同表而未声明共享映射直接 fail-fast），杜绝多测试容器或多宿主上下文互相 `Clear` 映射的竞争。测试组合根可为独立 SQLite 库构建隔离的根 `IFreeSql` 与独立映射注册表。

`Add{Context}Infrastructure(IServiceCollection services, IConfiguration configuration)`（各上下文扩展）只做：`services.TryAddScoped<IXxxRepository, XxxRepository>()`、读端口 `TryAddScoped<I{UseCase}Reader, {UseCase}Reader>()`、`TryAddEnumerable` 注册本上下文的 `IInstallSeedContributor` 与跨上下文 SPI 实现，**不调用 `FreeSqlBuilder`**。

### 4. 读侧有界自由（与 ADR-0002 §3 一致）

- `Query` record 与 `QueryHandler` 在 `{Context}.Application/Features/{UseCase}/`；`QueryHandler` 只依赖 `I{UseCase}Reader` 端口与纯 DTO。
- `I{UseCase}Reader` 接口在 `Application`（同用例目录或 `Application/Ports`），参数与返回类型为原始类型/纯 DTO/分页对象；`{UseCase}Reader` 类在 `{Context}.Infrastructure/Persistence/Queries/` 用 Scoped `IFreeSql`（或封装 Dapper 参数化 SQL）实现。
- 读实现中可使用 `ISelect<T>` 做内联投影（不跨方法返回 `ISelect<T>`，不把它暴露给 Handler），并必须叠加适用的 `ApplyDataPermissionAsync`、全局过滤与 `OrderByMapper` 白名单（禁止把前端字符串直接当列名 `OrderBy`）。
- 原生 SQL 只允许在 `Infrastructure` 读/仓储实现内，且读端口实现类禁止含 `INSERT/UPDATE/DELETE/MERGE/DDL` 语句（Roslyn 字符串字面量扫描）；跨上下文表读取仍须优先走对方 `Contracts` 查询或经评审的只读投影（读视图只读，绝不写他上下文表）。

### 5. 映射与建模、Schema 与种子约束

- 显式映射：`EntityMappings.*.cs` 与 `IEntityMappingContributor` 集中在 `{Context}.Infrastructure/Persistence/EntityMappings.*.cs`，遗漏映射在宿主启动映射校验时 fail-fast。
- Schema 稳定：表名、列名、长度、索引、主键默认沿用 1.0（项目未发布可按 Phase 4 评审做干净调整，但必须产出元数据快照 Diff 报告并经人工审批，禁止悄悄改列名导致 SeedSmoke/业务 SQL 崩坏）。
- 种子声明：各上下文在 `Infrastructure/Seeding/` 声明 `IInstallSeedContributor` 返回 `SeedBundle`（纯 L0 record，无 FreeSql 依赖），由 L3 收集传入 L1 `Seeding` 引擎；`SeedSmoke` 两遍同步验证幂等与 `SeedDiff` 只读比对规则不变。

## 影响

- 正面：领域与应用层可用纯 C# 假端口单测；SQL/FreeSql 优化局限在 Infrastructure；共享持久化引擎只有一个根 `IFreeSql`，跨上下文 UoW 与 Outbox 原子性有物理保证；免去 EF Core 切换带来的海量无关重写与五方言建表退化。
- 代价：Phase 1 要先建 L1 引擎并让 1.0 宿主切过去跑全量回归；Phase 2/2.x 迁移每个上下文时把原 `Persistence.FreeSql/ReadModels/*` 拆成 `Application` 的 `QueryHandler` + `Infrastructure` 的 `Reader` 实现（首次迁移当步完成，不拖到 Phase 3）。
- 门禁（`PersistenceBoundaryArchitectureTests`，位于 `MudAdmin.Architecture.Tests`）：
  - FreeSql 引用白名单**精确等于**所有 `*.Infrastructure` 程序集 + `MudAdmin.SharedInfra.Persistence.FreeSql`（其余上下文 `Domain/Contracts/Application/Api/Jobs`、L0 全部 5 项目、其余 12 个 L1 项目、`Hosting`/`Install` 出现 FreeSql 程序集引用或 `using FreeSql` 源码即红）。
  - `L0 Persistence.Abstractions.csproj` 的 `PackageReference` 与编译后程序集引用不含 FreeSql/Quartz/`Microsoft.ML.Tokenizers`。
  - 上下文程序集源码出现 `new FreeSqlBuilder` 即红；`QueryHandler` 只位于 `*.Application` 且构造函数不接收任何 FreeSql 类型或 `ISelect` 参数；`*Reader` 类源码非 SELECT SQL 正则扫描零命中。

## 关联

- ADR-0001（分层）、ADR-0002（CQRS 读端口与 UoW rollback-only）、ADR-0003（L0 端口清单）、ADR-0005（持久化与 Schema/种子门禁测试）、ADR-0006（L1 适配器治理）。
