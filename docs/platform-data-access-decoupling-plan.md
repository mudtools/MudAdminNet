# Platform 数据访问解耦与抽象层去 ORM 实施方案

> 目标：收敛除 Persistence 之外适配器对系统表的直连，并把 `Infrastructure.Abstractions` 的实体映射 / 安装种子 SPI 改为 ORM 无关契约。门禁保持全绿，行为与错误语义不变。

## 1. 背景与问题

上一轮 Identity 已不再持有 FreeSql。全仓复查后剩余四类同类耦合：

| 编号 | 位置 | 问题 |
| --- | --- | --- |
| P1 | `Platform/Notifications/*`、`Platform/Serialization/Translation/Providers/*`、`Platform/Scheduling/*` | `[SkipInbox]` 标记定义在 `Persistence.FreeSql`，Platform 反向引用；翻译与日志清理直连 `sys_*` 表 |
| P2 | `Platform/Serialization/Translation/Providers/*`（4 个） | 直接 `Select<SysUser/SysDept/SysOss>`，翻译适配器绑定系统表 schema |
| P3 | `Platform/Scheduling/OperLogCleanJob`、`JobLogCleanJob`、`AiChatSessionCleanJob` | 清理逻辑（含分批与 `DisableGlobalFilter` 细节）写在调度适配器 |
| P4 | `Infrastructure.Abstractions` | `IEntityMappingContributor.Configure(IFreeSql)`、`IInstallSeedContributor.SeedAsync(IFreeSql)`、`EntityMappings` 静态类把 ORM 带入抽象层 |

约束：不改变既有 SQL 语义、幂等策略、错误文案、日志内容与截断规则；不扩大 Platform 对 Persistence 的源码依赖（P1 迁移完成后应可移除该引用）。

## 2. 设计决策

### 2.1 端口位置

- 跨适配器数据端口统一放 `MudAdmin.Api.Contracts`（不依赖 ORM / Domain）。
- 端口实现放 `MudAdmin.Persistence.FreeSql/Directories`，并沿用现有 `AddScoped` 注册。
- ORM 相关抽象（`EntityMappings` 注册表、映射适配器、种子写入器实现）放 `MudAdmin.Persistence.FreeSql/Persistence` 与 `MudAdmin.Infrastructure/Install`。

### 2.2 P1：`[SkipInbox]` 归位

- 迁移 `SkipInboxAttribute` → `MudAdmin.SharedKernel/Attributes`。
- 更新 `IdempotentNotificationPublisher`、Platform 3 个消费者、测试引用与文档。
- 完成后 Platform 不再 `using MudAdmin.Persistence.FreeSql...`。

### 2.3 P2：翻译读取端口

新增 `ITranslationLookupStore`（Contracts/Translation）：

```csharp
Task<IReadOnlyDictionary<long, string?>> GetUserNamesAsync(...);
Task<IReadOnlyDictionary<long, string?>> GetNickNamesAsync(...);
Task<IReadOnlyDictionary<long, string?>> GetDeptNamesAsync(...);
Task<IReadOnlyDictionary<long, string?>> GetOssUrlsAsync(...);
```

4 个 Provider 只依赖端口；Persistence 实现沿用原查询（全局过滤器行为不变）。

### 2.4 P3：日志清理端口

新增 `IMonitorCleanupStore`（Contracts/Scheduling），把分批删除细节收敛到 Persistence：

```csharp
Task<int> PurgeOperLogsAsync(DateTime cutoff, int batchSize, CancellationToken ct);
Task<int> PurgeJobLogsAsync(DateTime cutoff, CancellationToken ct);
Task<AiChatCleanupResult> PurgeAiChatSessionsAsync(DateTime cutoff, int batchSize, CancellationToken ct);
```

Job 只保留保留期判断、指标上报与结果文案。

### 2.5 P4a：映射 SPI 去 FreeSql

Abstractions 仅保留 ORM 无关接口：

```csharp
public interface IEntityMappingContributor { void Configure(IEntityMappingContext mappings); }

public interface IEntityMappingContext
{
    void Map<T>(string table, IReadOnlyList<string> ignored,
        Action<IEntityMappingBuilder<T>> configure) where T : class;
}

public interface IEntityMappingBuilder<T> where T : class
{
    IEntityPropertyBuilder Property<TProperty>(Expression<Func<T, TProperty>> property);
    void Index(string name, string fields, bool isUnique = false);
}

public interface IEntityPropertyBuilder
{
    IEntityPropertyBuilder Name(string name);
    IEntityPropertyBuilder IsPrimary(bool value);
    IEntityPropertyBuilder IsIdentity(bool value);
    IEntityPropertyBuilder IsNullable(bool value);
    IEntityPropertyBuilder StringLength(int length);
    IEntityPropertyBuilder Position(int position);
}
```

- `EntityMappings`（注册表 + `Map(IFreeSql,...)` + 校验）整体迁入 Persistence。
- 新增 `FreeSqlEntityMappingContext` / `FreeSqlEntityMappingBuilder` 适配 FreeSql `TableFluent/ColumnFluent`。
- 核心 `SystemEntityMappings` 不再实现模块 SPI，改为 Persistence 内部 `FreeSqlEntityMappingsContributor` 基类，由 `ConfigureEntityMappings` 显式调用，避免转换 800+ 行核心映射。
- 4 个模块映射文件改为 `Configure(IEntityMappingContext mappings)` + `mappings.Map<T>(...)`。
- 代码生成模板 `GenTemplates.cs` 与 `GenTemplateTests` 同步更新。

### 2.6 P4b：安装种子 SPI 去 FreeSql

新增 `ISeedDataAccess`（Abstractions/Install），仅暴露种子所需的安全子集：

```csharp
Task<IReadOnlyList<TEntity>> QueryAsync<TEntity>(Expression<Func<TEntity,bool>> predicate, bool includeDeleted = false, CancellationToken ct = default);
Task<IReadOnlyList<TKey>> QueryKeysAsync<TEntity,TKey>(Expression<Func<TEntity,bool>> predicate, Expression<Func<TEntity,TKey>> keySelector, bool includeDeleted = false, CancellationToken ct = default);
Task<bool> AnyAsync<TEntity>(Expression<Func<TEntity,bool>> predicate, CancellationToken ct = default);
Task<int> InsertAsync<TEntity>(IEnumerable<TEntity> entities, CancellationToken ct = default);
Task<int> UpdateAsync<TEntity>(Expression<Func<TEntity,bool>> predicate, Action<ISeedUpdate<TEntity>> configure, bool includeDeleted = false, CancellationToken ct = default);
```

- `IInstallSeedContributor.SeedAsync/SeedDemoAsync` 改收 `ISeedDataAccess`。
- `FreeSqlSeedDataAccess` 实现放 `MudAdmin.Infrastructure/Install`，由 `ModuleSeedSynchronizer` 包装当前 `IFreeSql` 传入。
- Workflow / DocumentLibrary 两个模块种子贡献者改写为端口调用，SQL 语义（含 `DisableGlobalFilter`）保持不变。
- Abstractions 移除 `FreeSql` 包与 global using；架构门禁白名单移除 `Abstractions`。

## 3. 实施清单

### 阶段 1：SkipInbox 归位
- 新增 `SharedKernel/Attributes/SkipInboxAttribute.cs`；删除 Persistence 版本。
- 更新 `IdempotentNotificationPublisher`、`OperLogNotificationHandler`、`LoginInfoNotificationHandler`、`SysClientPolicyChangedNotificationHandler`。
- 更新 `LogFieldTruncatorTests`、`EventInboxTests`、`TransactionEventDispatchTests` 的 using。

### 阶段 2：翻译端口
- 新增 `Contracts/Translation/ITranslationLookupStore.cs`。
- 新增 `Persistence.FreeSql/Directories/TranslationLookupStore.cs` 并注册。
- 改写 4 个 Provider。

### 阶段 3：清理端口
- 新增 `Contracts/Scheduling/IMonitorCleanupStore.cs`。
- 新增 `Persistence.FreeSql/Directories/MonitorCleanupStore.cs` 并注册。
- 改写 3 个清理 Job。

### 阶段 4：抽象层去 ORM
- 重写 `IEntityMappingContributor` / 新增映射上下文与构建器接口 / 删除旧 `EntityMappings`、`EntityMappingsContributor`。
- Persistence 新增 `EntityMappings`、`FreeSqlEntityMappingContext`、`FreeSqlEntityMappingsContributor`，更新 `ConfigureEntityMappings` 入口。
- 改写 4 个模块映射文件；更新 GenTemplates + 测试断言。
- 新增 `ISeedDataAccess` / `ISeedUpdate`；改写接口签名、`FreeSqlSeedDataAccess`、`ModuleSeedSynchronizer`、Workflow/DocumentLibrary 种子贡献者与测试。
- Abstractions 的映射/种子 SPI 已 ORM 无关（`IEntityMappingContext` / `ISeedDataAccess`）；
  `FreeSql` 包仍保留在 Abstractions，仅因模块读模型所需的 `DataPermissionExtensions`（`ISelect` 扩展）
  属于 FreeSql-typed 能力，彻底移除需先改造模块读模型的查询抽象。
- 更新本文档与 `docs/infrastructure-decomposition-plan.md` 的已完成标记。

## 4. 验收

```powershell
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
dotnet test tests/MudAdmin.Modules.Demo.Tests
```

离线集成（无 Docker）：

```powershell
dotnet test tests/MudAdmin.IntegrationTests --filter "FullyQualifiedName~PushSseTests|FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests"
```

门禁标准：
- `InfrastructureBoundaryTests` 中 FreeSql 宿主为 `Persistence`、`Abstractions`（仅数据权限扩展）、`CompositionRoot`、`Platform`；`Identity` 不再持有，Platform 仅保留 Quartz 基建与 JobLogWriter。
- Platform 生产代码无 `using MudAdmin.Persistence.FreeSql...`。
- 映射/种子相关测试与现有行为断言不变。

## 5. 风险与回滚

- 映射 SPI 变更影响所有模块启动期映射：以 `EntityMappings.Validate` 与 ArchTests 实体清单交叉校验兜底。
- 种子 SPI 变更影响安装/补种：Workflow 演示数据恢复逻辑（含逻辑删除行）必须保持 `includeDeleted` 语义。
- 分批清理 SQL 下沉后，务必保留 SQLite 参数上限规避策略（区间删除/400 条 IN）。
- 回滚策略：各阶段独立提交；P1/P2/P3 可单独回退，P4 需同时回退 Abstractions/Persistence/模块/模板四处。

## 6. 完成记录（2026-12-03）

- P1：`SkipInboxAttribute` 迁至 `SharedKernel/Attributes`；Platform 不再源码引用 Persistence，并移除其 `ProjectReference`。
- P2：新增 `ITranslationLookupStore`，4 个翻译 Provider 改为端口读取。
- P3：新增 `IMonitorCleanupStore`，3 个清理 Job 只保留保留期判断与汇报。
- P4a：映射 SPI 改为 `IEntityMappingContext`；`EntityMappings` 注册表与 FreeSql 适配器迁入 Persistence；核心映射改走 `FreeSqlEntityMappingsContributor`；4 个模块映射与代码生成模板同步更新。
- P4b：种子 SPI 改为 `ISeedDataAccess`；`FreeSqlSeedDataAccess` 位于组合根；Workflow/DocumentLibrary 种子贡献者改写且保持 `includeDeleted` 语义。
- 验证：解决方案 `net10.0` 构建通过；ArchTests、ContractTests、UnitTests、Modules.Workflow.Tests、Modules.Demo.Tests、Modules.AiKnowledge.Tests、Modules.DocumentLibrary.Tests、离线集成子集（PushSse/DiSmoke/TranslationWalker/EventInbox）全部通过。
- 追加收敛（2026-12-03）：新增 `IMonitorLogStore`，操作/登录/调度日志改为持久化端口写入；Platform 的 FreeSql 仅剩加密 AOP 与 Quartz 建表自愈；移除 `Infrastructure.Abstractions` 的 `global using FreeSql`；`ITranslationLookupStore.GetUserNamesAsync` 更名 `GetUserAccountsAsync` 并复用 `ISystemDirectory` 部门查询；删除游离的 `tools/Probe` 与 `FreeSql.Repository` 包版本项；`InfrastructureBoundaryTests` 新增 csproj 反向断言、抽象层 ORM 白名单与组合根 Install 目录门禁。
