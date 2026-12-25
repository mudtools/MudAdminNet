# ADR-0004：持久化 —— FreeSql 隔离与共享持久化引擎

- 状态：Accepted
- 日期：2026-12-24

## 1. FreeSql 允许出现的程序集

**保留 FreeSql；不引入 EF Core，也不采用 FreeSql（写）+ EF Core（读）双 ORM。**

FreeSql（`using FreeSql`、`ISelect<T>`、`IFreeSql`、`IAdo`、FreeSql 扩展方法、`FreeSqlBuilder`）**只允许**出现在以下两类程序集：

1. 各上下文的 **`{Context}.Infrastructure`**（`MudAdmin.Contexts.{C}.Infrastructure`）；
2. L1 唯一共享持久化引擎 **`MudAdmin.SharedInfra.Persistence.FreeSql`**。

其余一切程序集——包括 `Domain`、`Application`、`Contracts`、`Api`、`Jobs`、**全部 L0 BuildingBlocks**、除 `Persistence.FreeSql` 外的**全部 L1 适配器**、L3 `Hosting`/`Install`——均**零 FreeSql 引用**（既查 csproj PackageReference/传递引用，也查编译后程序集 `GetReferencedAssemblies()` 与源码 `using`/全限定名）。

- 仓储接口 `I{Aggregate}Repository` 定义在 `{Context}.Application`（`Ports/` 或用例目录），实现 `FreeSql{Aggregate}Repository` 在本上下文 `Infrastructure/Persistence/Repositories/`。
- **仓储构造注入 Scoped `IFreeSql`（代理）而非 `IUnitOfWork`**（遵守 `TransactionArchitectureTests` 既有约束：仓储不得构造注入 `IUnitOfWork`）。Scoped `IFreeSql` 代理由 L1 引擎提供，自动委托给当前环境事务（`UnitOfWorkManager` / 当前 `FreeSqlUnitOfWork` 持有的连接与事务），无事务时委托给进程根 `IFreeSql`。
- 保存实体后仓储或 Handler 调 `AggregateEvents.MarkSaved(entity)`（保留既有约束），由根 UoW 在提交前统一收集领域事件写 Outbox。
- 除 `Persistence.FreeSql` 外的 L1 适配器需要数据访问时，一律通过 L0 端口由 L3 组合注入，或放到对应上下文 `Infrastructure` 实现 L0 `ITranslationProvider` 接口（Provider 在上下文 `Infrastructure` 内用仓储或 Scoped `IFreeSql` 查询并自然加入当前 UoW，`L1 TranslationService` 只按 `TypeKey` 分发与缓存，自身不注入 `IFreeSql`）。
- Dapper 等微 ORM 逃生舱：只允许在上下文 `Infrastructure` 内通过 L1 引擎提供的当前 UoW `DbConnection`/`IDbConnection` 端口或 Scoped `IFreeSql` 底层连接执行（参数化 SQL，不新建独立未纳入 UoW 的连接），且遵守 §3 只读 SQL 语义门禁。
- 领域建模纪律：FreeSql 不强制聚合根私有 setter/DDD 封装，映射所需无参构造与可写 setter 保留给 ORM，业务方法走工厂与行为（ADR-0001 / Phase 4 聚合审查）。

## 2. L1 共享持久化引擎 `MudAdmin.SharedInfra.Persistence.FreeSql`

**核心规则：一个业务数据库在一个进程内只允许一个根 `IFreeSql` 实例、一套 UoW 管理器与一套 Outbox 表**。任何上下文不得在自己的 `Add{Context}Infrastructure` 中调用 `new FreeSqlBuilder()` 另建根实例（ArchTest 源码扫描禁止上下文程序集出现 `FreeSqlBuilder`）。

由 L3 宿主调用 `services.AddSharedFreeSqlPersistence(configuration, options)` 统一装配，L1 引擎程序集包含：

- `FreeSqlConfigurator`（多方言 Provider 配置、根 `IFreeSql` Singleton 注册）+ **Scoped `IFreeSql` 代理**：实现为 `DispatchProxy` 派生的 `ScopedFreeSqlProxy : DispatchProxy`，将 `IFreeSql` 全部接口成员转发到当前 `FreeSqlUnitOfWork` 绑定的连接级 `IFreeSql`（无环境事务时转发根实例）；`Ado` 一并转发使原生 SQL 落在同一连接/事务，`CodeFirst`/`Aop`/`GlobalFilter` 仅允许读取根实例配置；代理行为由 `ScopedFreeSqlProxyContractTests` 对照 `typeof(IFreeSql).GetMembers()` 逐成员覆盖断言（反射枚举全部公开成员 + SQLite 事务内读写冒烟），新增/升级 FreeSql 版本成员未实现即红。
- `UnitOfWorkManager`（FreeSql 官方环境事务管理器，基于 AsyncLocal）+ `FreeSqlUnitOfWork`（实现 L0 `MudAdmin.Persistence.Abstractions.IUnitOfWork`，含 ADR-0002 §6 的事务保留/根终结 rollback-only 语义、同一 Scope 并发检测 `ConcurrentUowUsageException`、`TransactionAbortedException` 与 `Propagation.Required` 加入外层 UoW 语义）+ `FreeSqlTransactionState`（实现 L0 `ITransactionState`）。
- `AggregateEventRegistry` 留在 L0 `SharedKernel.Domain`（与 `AggregateEvents`/`IAggregateRoot`/`IDomainEvent` 一起，引擎只消费不复制）；Outbox/Inbox 组件归属本引擎的 `Persistence/Outbox`、`Persistence/Inbox` 目录（**不拆独立 L1**，因其必须与业务写共享同一事务连接；对外仅暴露 L0 端口 `IOutboxWriter`/`IOutboxRelay` 相关契约），含：`DomainEventOutboxWriter`、`DomainEventOutboxSerializer`、`DomainEventOutboxRelay`、`OutboxDispatcher`、`OutboxCleaner`、`EventInbox`、`IdempotentNotificationPublisher` 与实体映射；引擎内任何非持久化职责（通知发送、业务查询）不得进入本程序集。
- **Outbox 行模型与稳定标识**：`Outbox` 行含 `Id`/`EventId`/`EventType`（稳定逻辑键 `{Context}.{EventName}.v{SchemaVersion}`，由事件类型 `[EventType("...")]` 显式声明或按约定生成）/`Payload`（纯 JSON 文本，用 L0 `JsonDefaults`）/`SchemaVersion`/`OccurredAt`/`Status`（`Pending`/`Dispatched`/`DeadLetter`）/`Attempts`/`NextAttemptAt`/`LockedBy`/`LockedUntil`/`DeadLetterReason`。**禁止存 `AssemblyQualifiedName`**。反序列化按逻辑键查事件注册表；未注册键或超过重试上限转 `DeadLetter` 并触发告警，不无限重试。历史行兼容原设计为引擎内 `LegacyEventTypeAliases` 只读映射 + `tools/OutboxDrain` 切换前断言，该方案已被 ADR-0008 §10.1/§10.7 的终态纪律覆盖：项目未发布、一步到位，不设运行期别名回退，遗留值统一由 `tools/OutboxEventKeyMigration` 幂等改写为稳定键；死信经 `tools/OutboxReplay` 按行号人工重放。
- **Inbox 去重键**：`EventInbox` 主键 = `{HandlerId}:{EventId}`（`HandlerId` 取消费者 `[InboxHandler("stable.id")]` 显式稳定键，全局唯一由 `InboxHandlerArchitectureTests` 断言），不再用 `Handler.FullName`；`IdempotentNotificationPublisher` 只对带 `[InboxHandler]` 或 `[SkipInbox]` 的消费者工作。1.0 历史 Inbox 行在 `Inbox:LegacyHandlerAliasUntil`（默认切换后 30 天）内按 `LegacyInboxHandlerAliases` 兼容查键，过期删除别名。
- **Relay 角色与积压观测**：`DomainEventOutboxRelay` 是否为 HostedService 由配置 `Outbox:Relay:Mode` 决定：`Primary`（默认仅 `Api`，正常抢租约）/ `Failover`（Worker 启用，仅主节点租约过期时接管）/ `Disabled`（其余宿主默认）；租约抢占支持多实例互斥；启动期校验部署清单至少一个开启 Relay 的宿主且每种事件类型有消费者（ADR-0000 §五规则4）。指标经 `TelemetryNames`：`Outbox.Pending`、`Outbox.DeadLetter`、`Outbox.OldestPendingAgeSeconds`、`Outbox.RelayLease`；告警基线：Pending>100 持续 5 分钟 Warn、最老 Pending>10 分钟 Error、DeadLetter>0 立即告警；`OutboxCleaner` 仅清理已派发且超过保留期的行，不删 `DeadLetter`。运营 runbook 见 ADR-0000 §十一-7。
- `ApplyDataPermissionAsync` / DataScope 查询扩展：**不内置业务权限规则**，通过 L0 `IDataScopeRuleProvider` 端口（由 `Identity.Infrastructure` 实现，按 `TableKey`/当前用户返回纯技术 `DataScopeCondition`：列名、允许值集合、逻辑组合）获取条件并叠加到查询；规则缓存随 `UserRoleChangedIntegrationEvent`/`DeptChangedIntegrationEvent` 失效；软删除/全局过滤配置、`OrderByMapper` 排序白名单、显式 CAS 扩展（依赖用户上下文信息从 L0 `ICurrentUserContext` 获取，由 L3 桥接 HTTP/后台身份，不引用 `Application` 或 `Domain` 业务类型）；资源授权单条/列表判定不进入 L1 引擎，统一经 `Identity.Contracts` 批量授权 Query/SPI。
- `FreeSqlSeedDataAccess`（实现 L0 `ISeedDataAccess`）。
- `ISchemaProvisioner` 实现：封装 `IFreeSql.CodeFirst` DDL/表探测能力，供 `Scheduling.Quartz` 的 `QuartzSchemaInitializer`、安装向导与启动映射同步通过 L0 接口调用，避免 L1 间互引或 `Scheduling.Quartz` 引用 FreeSql。
- 实体映射聚合器：ORM 无关契约 `IEntityMappingContributor`/`IEntityMappingContext`/`IEntityMappingBuilder<T>` 定义在 L0 `Persistence.Abstractions`；L1 引擎提供 `FreeSqlEntityMappingContext : IEntityMappingContext`（把 DSL 落到 FreeSql Fluent 配置）并收集各上下文 `Infrastructure` 通过 `TryAddEnumerable` 注册的 `IEnumerable<IEntityMappingContributor>` + L1 自有 Outbox/Inbox 映射，调用一次 CodeFirst `SyncStructure`。各上下文 `Infrastructure/Persistence/EntityMappings.*.cs` 实现 `IEntityMappingContributor`（只依赖 L0，不引 L1）。
- **映射注册去静态可变全局状态**：以根 `IFreeSql` 实例为键的 `ConditionalWeakTable<IFreeSql, ExplicitMappingRegistry>` 注册表 + 宿主启动期一次性显式构建不可变映射集；注册时检测重复表名/重复实体类型映射（不同实体映射到同表而未声明共享映射直接 fail-fast）。测试组合根可为独立 SQLite 库构建隔离的根 `IFreeSql` 与独立映射注册表。

`Add{Context}Infrastructure(IServiceCollection services, IConfiguration configuration)`（各上下文扩展）只做：`services.TryAddScoped<IXxxRepository, XxxRepository>()`、读端口 `TryAddScoped<I{UseCase}Reader, {UseCase}Reader>()`、`TryAddEnumerable` 注册本上下文的 `IInstallSeedContributor`、`IEntityMappingContributor` 与跨上下文 SPI 实现，**不调用 `FreeSqlBuilder`**。

### Phase 1 迁移落位（1.0 宿主切换 L1 引擎）

1. 新建 L1 `MudAdmin.SharedInfra.Persistence.FreeSql`，迁入 `FreeSqlConfigurator`（根 `IFreeSql` 注册/多方言/Scoped 代理）、`FreeSqlUnitOfWork`/`UnitOfWorkManager`、`AggregateEventRegistry` 消费逻辑、Outbox/Inbox 全套、`FreeSqlEntityMappingContext`、`OrderByMapper`、`DataPermission` 的 `ISelect` 扩展、`FreeSqlTransactionState`、`FreeSqlSeedDataAccess`、`ISchemaProvisioner` 实现，只引 L0。
2. 同次把 `IUnitOfWork`、`ITransactionState`、`ISeedDataAccess`、`IInstallSeedContributor` 等契约定稿 L0 并改 1.0 调用方引用（删除旧定义，见 ADR-0003 §3）。
3. 旧 `Persistence.FreeSql` 裁剪为**过渡 legacy 适配器**：仅剩业务仓储/读模型/业务映射/1.0 QueryHandler，`ProjectReference` 临时引用 L1 引擎，注册入口 `AddPersistenceFreeSql` 委托 `AddSharedFreeSqlPersistence` 建根与 UoW，并把旧业务映射贡献者汇入同一聚合器；该"旧适配器 → L1 引擎"引用是**唯一登记在案的过渡例外**（`MigrationExemptions.json` 带 `ExpiryPhase`），Phase 2 每迁出一个上下文即拆走其仓储/读模型/映射，Phase 3 清空删除旧程序集。
4. 同一进程内 2.0 新上下文与 1.0 并存时由同一根 `IFreeSql`/UoW/Outbox 保障事务与派发一致。
5. 同次落地稳定标识与兼容开关：`[EventType]`/`[InboxHandler]` 约定与 `LegacyEventTypeAliases`/`LegacyInboxHandlerAliases` 读取；`DomainEventOutboxSerializer` 停写 `AssemblyQualifiedName`；`Outbox` 表补 `EventType`（逻辑键）/`SchemaVersion`/`DeadLetterReason` 等列（CodeFirst 引入，保持旧列可空兼容 1.0 读者窗口）；`IdempotentNotificationPublisher` 改用 `{HandlerId}:{EventId}` 键并保留别名窗读取；`tools/OutboxDrain`/`tools/OutboxReplay` 与 `TelemetryNames` 新指标就位。
6. 落地 `ScopedFreeSqlProxyContractTests`（`IFreeSql` 全成员转发）、`OutboxSerializerContractTests`、`InboxHandlerArchitectureTests`、`OutboxRelayCoverageArchitectureTests` 与同 Scope 并发守卫测试；`Outbox:Relay:Mode` 配置替代硬编码 Api 独占，启动期校验部署清单至少一个 Relay。
7. `IDataScopeRuleProvider` 在 1.0 侧以临时实现接入（从现有 `DataScope` 规则适配），Phase 2a 迁入 `Identity.Infrastructure`；DataScope 扩展改为只消费该端口条件。

## 3. 读侧规范

- `Query` record 与 `QueryHandler` 在 `{Context}.Application/Features/{UseCase}/`；`QueryHandler` 只依赖 `I{UseCase}Reader` 端口与纯 DTO。
- `I{UseCase}Reader` 接口在 `Application`（同用例目录或 `Application/Ports`），参数与返回类型为原始类型/纯 DTO/分页对象；`{UseCase}Reader` 类在 `{Context}.Infrastructure/Persistence/Queries/` 用 Scoped `IFreeSql`（或封装 Dapper 参数化 SQL）实现。
- 读实现中可使用 `ISelect<T>` 做内联投影（不跨方法返回 `ISelect<T>`，不暴露给 Handler），并必须叠加适用的 `ApplyDataPermissionAsync`、全局过滤与 `OrderByMapper` 白名单（禁止把前端字符串直接当列名 `OrderBy`）。
- 原生 SQL 只允许在 `Infrastructure` 读/仓储实现内，且读端口实现类受 Roslyn 语义门禁约束：禁止引用 `IAdo`、禁止调用 `IFreeSql.Insert/Update/Delete/ExecuteNonQuery/ExecuteAffrows` 等写 API，Dapper 仅允许 `Query*` 只读方法，字符串字面量 SQL 仅允许 `SELECT`/`WITH` 开头（详见 ADR-0005 §4.5 #10）。**跨上下文读唯一路径**：走提供方 `Contracts` 的批量只读查询/SPI（提供方负责 DataScope 与权限）或本地投影副本；**禁止**同库 Join/子查询/跨上下文视图直接读他上下文表，也禁止各上下文自行缓存整表后长周期使用；`ContextDataOwnershipArchitectureTests` 按实体映射归属校验原始 SQL/查询实体表归属。读本上下文表使用本地 `Reader` + Scoped `IFreeSql`，表结构变更只影响所属上下文与 L1 引擎。

## 4. 映射与建模、Schema 与种子约束

- 显式映射：`EntityMappings.*.cs` 与 `IEntityMappingContributor` 集中在 `{Context}.Infrastructure/Persistence/EntityMappings.*.cs`，遗漏映射在宿主启动映射校验时 fail-fast。
- Schema 稳定：表名、列名、长度、索引、主键默认沿用 1.0（Phase 4 评审可做调整，但必须产出元数据快照 Diff 报告并经人工审批，禁止悄悄改列名导致 SeedSmoke/业务 SQL 崩坏）。
- 种子声明：各上下文在 `Infrastructure/Seeding/` 声明 `IInstallSeedContributor`（`GetSeedData()` 返回 `ModuleSeedData` 纯 L0 record、`SeedAsync(ISeedDataAccess, ct)` 写自有表）由 L3 收集传入 L1 `Seeding` 引擎；`SeedSmoke` 两遍同步验证幂等与 `SeedDiff` 只读比对规则不变。

## 门禁（`PersistenceBoundaryArchitectureTests`）

- FreeSql 引用白名单**精确等于**所有 `*.Infrastructure` 程序集 + `MudAdmin.SharedInfra.Persistence.FreeSql`（其余上下文 `Domain/Contracts/Application/Api/Jobs`、L0 全部 5 项目、其余 13 个 L1 项目、`Hosting`/`Install` 出现 FreeSql 程序集引用或 `using FreeSql` 源码即红）。
- `L0 Persistence.Abstractions.csproj` 的 `PackageReference` 与编译后程序集引用不含 FreeSql/Quartz/`Microsoft.ML.Tokenizers`。
- 上下文程序集源码出现 `new FreeSqlBuilder` 即红；`QueryHandler` 只位于 `*.Application` 且构造函数不接收任何 FreeSql 类型或 `ISelect` 参数；`*Reader` 类源码非 SELECT SQL 正则扫描零命中。
- `ScopedFreeSqlProxyContractTests`：反射 `IFreeSql` 全部公开成员逐项断言代理转发；`OutboxSerializerContractTests`：稳定键与模式版本随载荷往返、未知键直接失败、落库不含程序集限定名（原「1.0 `AssemblyQualifiedName` 经 `LegacyEventTypeAliases` 解析」用例已随 ADR-0008 终态纪律删除）；`InboxHandlerArchitectureTests`：每个通知消费者标注 `[InboxHandler]` 且 ID 唯一；`OutboxRelayCoverageArchitectureTests`：Relay 角色配置与消费者覆盖断言。
- `ContextDataOwnershipArchitectureTests`：跨上下文表访问红线（见 ADR-0003 门禁）。

## 关联

- ADR-0001（分层）、ADR-0002（CQRS 读端口与 UoW rollback-only）、ADR-0003（L0 端口清单）、ADR-0005（持久化与 Schema/种子门禁测试）、ADR-0006（L1 适配器治理）。
