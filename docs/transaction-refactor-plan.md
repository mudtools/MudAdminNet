# 数据库事务机制（UnitOfWorkManager · 管道环境化事务）

> **修订（2026-11-23）**：基础设施拆分已落地，文中"模块引用 RuoYi.Infrastructure / 类型位于 Infrastructure 目录"等表述为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准。

- 版本：v1.1 最终态（2026-11-18 执行完成，四套门禁全绿）
- 适用范围：`backend/` 全部工程（含模块范式与代码生成模板）
- 关联文档：`layering-refactor-plan.md` §8、`ddd-refactor-plan.md` §4.4（派发规则不变）、`module-refactor-plan.md` §5/§6（模块范式）、`aggregate-event-registry-plan.md`（聚合事件登记通道，仓储零 `IUnitOfWork` 注入）
- 机制：**事务边界唯一载体是 Mediator 事务管道**（`ITransactionalCommand` → `TransactionPipelineBehavior` → `IUnitOfWork`），
  事务经 Scoped 的 `IFreeSql` 代理（FreeSql 官方 `UnitOfWorkManager`）在作用域内环境化传播——
  仓储、读侧、Handler 的构造函数中事务相关注入为零，CRUD 代码无事务分流样板；嵌套命令由深度计数 Required 语义保证整体提交/回滚。

---

## 1. FreeSql 3.5.311 机制要点

1. **包归属**：`UnitOfWorkManager`/`IUnitOfWork`/`Propagation` 在 **`FreeSql.DbContext`** 包（版本与 FreeSql 对齐 3.5.311），核心 `FreeSql` 包不含；**不装** `FreeSql.Repository`。
2. **作用域模型**：`UnitOfWorkManager` 以实例级列表持有工作单元栈，`Current` 取栈顶——不是 AsyncLocal，也不是线程本地。注册为 Scoped 后同一请求/作用域内共享、跨作用域隔离，async 续体安全。
3. **Orm 代理（环境化事务的载体）**：`uowm.Orm` 返回 `DbContextScopedFreeSql` 代理（作用域内缓存同一实例）。`Select/Insert/Update/Delete/InsertOrUpdate` 在每次调用时解析 `Current.GetOrBeginTransaction()` 并 `WithTransaction`；`Select` 另挂执行期钩子再取一次事务。无事务时等价默认连接。`Aop/GlobalFilter/CodeFirst/DbFirst` 透传原始实例——审计、雪花主键、加密字段 AOP、del_flag 全局过滤器全部不受影响。
4. **连接语义**：工作单元从 `MasterPool` 取连接并持有至事务结束。
5. **Dispose 陷阱**：`UnitOfWorkManager.Dispose` 会把未提交的工作单元**自动 Commit**——适配器必须实现 `IDisposable` 兜底回滚（§3.4）。
6. `IAdo.Transaction(Action)` 是线程本地同步回调，async 续体切线程后丢失事务，**禁止包裹异步代码**；事务一律经管道 + 代理。

## 2. 消费方生命周期约定

- 默认 `IFreeSql` 为 Scoped：全部消费方（仓储/ReadModels/通知消费者/Identity/Dictionaries/DataScope）Scoped，Mediator 两宿主均 `ServiceLifetime.Scoped`。
- 无 Singleton 数据消费方：`TranslationService` 改为 Scoped（回填查询随请求加入当前工作单元），keyed 原始实例白名单当前为空（§3.2）。
- Quartz 经 `MicrosoftDependencyInjectionJobFactory` 每次触发创建独立 DI 作用域，Job 内 Scoped 代理天然可用。
- 根容器不得直接解析默认 `IFreeSql`（测试经 `CreateScope()`）；两宿主 `ValidateScopes` 常开兜底。

## 3. 设计

### 3.1 事务链路（管道是唯一开关，代理负责传播）

```
ITransactionalCommand（标记即事务，Handler 无感知）
  → TransactionPipelineBehavior（Application/Behaviors）
    → IUnitOfWork 端口（Contracts/Persistence，零 ORM）
      → FreeSqlUnitOfWork（适配器：深度计数 Required + 事件派发）
        → UnitOfWorkManager（Scoped，官方事务引擎）
          → Scoped IFreeSql = uowm.Orm（DbContextScopedFreeSql 代理）
            → 仓储 / ReadModels 的 CRUD（注入 IFreeSql，自动入事务）
```

业务代码构造注入只有 `IFreeSql`（ORM 访问本身）；领域事件登记经 `AggregateEvents.MarkSaved`（环境注册表），不出现任何事务类型：

| 位置 | 构造注入 |
|---|---|
| 写仓储（核心 10 个 + 模块） | `IFreeSql`（+ 数据权限所需 `ICurrentUser`/`IDataScopeService`）；事件登记经 `AggregateEvents.MarkSaved`（环境注册表，见 `aggregate-event-registry-plan.md`），**无 `IUnitOfWork` 注入** |
| 读侧（ReadModels 全部，含事务内查询） | `IFreeSql`——完全同构，无特殊注入 |
| `UnitOfWorkManager` 注入点 | **仅 FreeSqlUnitOfWork 适配器与 DI 注册两处**（grep 固化） |
| 事务开关 | 管道 Behavior（唯一载体） |

### 3.2 依赖注入（FreeSqlConfigurator 统一持有）

```csharp
// 原始 fsql：keyed 单例（显式映射/过滤器/审计 AOP/加密 postBuild 全部挂在此实例）
services.AddKeyedSingleton<IFreeSql>(FreeSqlRawKey, (sp, _) => { /* 构建工厂 */ });

// 官方事务引擎：从 keyed 原始实例构建（不得解析默认 IFreeSql，否则循环依赖）
services.AddScoped<UnitOfWorkManager>(sp =>
    new UnitOfWorkManager(sp.GetRequiredKeyedService<IFreeSql>(FreeSqlRawKey)));

// 默认 IFreeSql：Scoped 代理，跟随当前工作单元切换事务
services.AddScoped<IFreeSql>(sp => sp.GetRequiredService<UnitOfWorkManager>().Orm);
```

- `FreeSqlRawKey` 常量定义在 `FreeSqlConfigurator`（`"fsql-raw"`）。
- **keyed 原始实例当前无消费方**：翻译回填改为按请求注册（`TranslationService` Scoped，provider 注入默认 Scoped `IFreeSql`），回填查询自然加入动作内的工作单元；白名单机制保留，供确需绕过请求事务的后台消费者登记（门禁 §4.1）。
- 循环依赖规避：`UnitOfWorkManager` 只从 keyed 原始实例构建；默认 `IFreeSql` 单向依赖 `UnitOfWorkManager`。
- 两宿主启用 `ValidateOnBuild` + `ValidateScopes`：Api 经 `builder.Host.UseDefaultServiceProvider`，JobWorker 经 `builder.ConfigureContainer(new DefaultServiceProviderFactory(...))`。任何新增 Singleton 误注入默认 `IFreeSql` 启动即失败。
- 模块引用 Infrastructure 是既有有意决策（module-refactor-plan §2），模块仓储注入的 `IFreeSql` 即 Scoped 代理，不新增依赖方向。
- `FreeSql.IUnitOfWork` 与端口同名冲突：Infrastructure 与 Modules.Demo 以 `global using IUnitOfWork = RuoYi.Api.Contracts.Persistence.IUnitOfWork;` 消解，适配器内用 `FreeSqlUow` 别名；生成代码模板带文件级别名。

### 3.3 事务传播规则（环境化语义）

| 场景 | 行为 |
|---|---|
| 事务性命令作用域内，仓储/读侧任意 CRUD | 代理按调用时解析 `Current`，自动附加当前事务（含 async 续体切线程） |
| 非事务命令 / 查询作用域 | `Current` 为 null，代理等价默认连接 |
| 事务提交后派发通知消费者 | 根工作单元已 Commit + Dispose，`Current` 为 null；幂等发布器为每个 Handler 开启独立事务（无 Outbox 环境值时走默认连接） |
| 事务内读侧查询 | 自动同事务，读己之写（全局规则，无需特殊注入） |
| 嵌套事务性命令 | 适配器深度计数，内层 Commit 不落地、不派发事件（§3.4） |
| 作用域结束未提交 | 适配器 Dispose 兜底回滚，阻断官方自动 Commit |

### 3.4 FreeSqlUnitOfWork 适配器

端口语义为**深度计数 Required**（端口签名稳定，Behavior 与全部 Handler 不感知）：

| 操作 | 语义 |
|---|---|
| `Depth` | 当前嵌套深度；0 表示不在事务中（幂等发布器据此判断是否拥有根事务） |
| `BeginAsync` | 深度 0→1 时 `uowManager.Begin(Propagation.Required)` 开根事务；嵌套仅计数加深 |
| `CommitAsync` | 深度减一；未归零直接返回（事件保留登记）；归零时先取事件写入发件箱（同事务），再 Commit + Dispose，随后立即派发发件箱行；失败保留待中继重试 |
| `RollbackAsync` | 深度清零；根事务 Rollback + Dispose；丢弃全部登记事件。幂等，提交失败后的回滚调用安全 |
| `Track` | 去重登记聚合 |
| `Dispose` | 兜底：仍有未提交根事务则回滚，先于 `UnitOfWorkManager.Dispose` 执行，阻断其自动 Commit |

不直接用官方 `UnitOfWorkVirtual` 嵌套：其 `Rollback` 直接滚根事务、外层 Commit 会撞已释放事务，且事件派发时机仍需自判根——深度计数更可控，语义等价。**约定：只有适配器可调用 `uowManager.Begin`**，业务代码不得绕过端口自行开事务。

实现位于 `Infrastructure/Persistence/UnitOfWork/FreeSqlUnitOfWork.cs`，要点：

- 主构造函数注入 `UnitOfWorkManager` + `AggregateEventRegistry` + `DomainEventOutboxWriter` + `DomainEventOutboxDispatcher` + `ILogger`；`FreeSqlUow = FreeSql.IUnitOfWork` 别名消解命名冲突。
- 根提交前 `TakeDomainEvents` 并经同一 Scoped `IFreeSql` 批量写入 `domain_event_outbox`（与业务同事务）；提交后立即派发，成功置 `published`，失败保留 `pending` 由 `DomainEventOutboxRelay` 指数退避重试（详见 `aggregate-event-registry-plan.md` §9）。
- DI 析构顺序保证：适配器构造依赖 `UnitOfWorkManager`，容器先创建后者、析构时先释放前者——兜底回滚必然先于官方自动 Commit。

### 3.5 仓储与读侧范式

仓储构造注入 `IFreeSql fsql`（+ 数据权限所需 `ICurrentUser`/`IDataScopeService`），CRUD 直用 `fsql`，无事务分流。三条硬约束不变：写操作叠加数据权限、Version 乐观锁 CAS、写成功后经环境注册表登记聚合（`AggregateEvents.MarkSaved`，无构造注入）。示例（TestDemoRepository 节选）：

```csharp
public sealed class TestDemoRepository(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope) : ITestDemoRepository
{
    public async Task<TestDemo?> GetAsync(long id, CancellationToken ct = default)
    {
        var select = fsql.Select<TestDemo>().Where(a => a.Id == id);
        select = await ApplyPermissionsAsync(select, ct);
        return await select.FirstAsync(ct);
    }

    public async Task AddAsync(TestDemo entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    // UpdateAsync：数据权限校验与 CAS 逻辑不变，fsql.Update<TestDemo>() 直用
}
```

读侧（ReadModels）与仓储同构：只注入 `IFreeSql`，"事务可见性"由 §3.3 环境化规则统一承载。代码生成模板（`GenTemplates.cs` RepositoryModel）与手写仓储同范式。

### 3.6 边界与禁止（门禁固化）

1. **不引入 Rougamo/Fody 与 `[Transactional]` 织入**：Mediator 管道是声明式事务边界的唯一载体；织入特性需引用 `UnitOfWorkManager` 类型，会违反 Application 层禁 ORM 门禁。
2. **不引入 `FreeSql.Repository`/`BaseRepository<T>`/`DbContext`**：全列 `UpdateAsync` 与"显式列 Set + Version CAS"冲突，身份映射/级联保存引入隐式行为，违反显式映射范式；泛型仓储会把 ORM 类型引回应用层签名。
3. **keyed 原始实例白名单**：`[FromKeyedServices(FreeSqlRawKey)]` 仅允许白名单内类型使用（当前为空）；其余任何消费方注入默认 `IFreeSql`（Scoped 代理）。原始实例绕过事务环境，白名单外使用即逃逸事务。
4. **禁止 `IAdo.Transaction(Action)`/`TransactionCurrentThread`**。
5. 同一 Scoped 作用域内共享 `UnitOfWorkManager` 与代理；跨作用域共享属未定义行为。
6. 领域事件 Outbox 已接入：写入经同一 Scoped `IFreeSql` 获得同库同事务语义；表结构由显式映射经 CodeFirst 自动同步，中继由 Infrastructure 装配在所有宿主启动（`Outbox:RelayEnabled` 可关闭）。消费者幂等由 `IdempotentNotificationPublisher` + `sys_event_inbox` 自动提供（表由 `EntityMappings.Inbox.cs` 自动同步），`[SkipInbox]` 可豁免。

## 4. 门禁与测试

### 4.1 架构门禁（TransactionArchitectureTests + DiSmokeTests）

1. **keyed 原始实例白名单**：全部 `RuoYi.*` 程序集（含运行时发现的模块）中，构造参数标注 `[FromKeyedServices(FreeSqlRawKey)]`（反射读 `FromKeyedServicesAttribute.Key`）的类型必须在白名单内（当前白名单为空）。
2. **Persistence 签名禁 DbTransaction**：`RuoYi.Infrastructure.Persistence` 与模块 `*.Persistence` 命名空间的方法/构造签名（含 Task/ValueTask 解包与泛型实参）不得出现 `IDbTransaction`。
3. **禁泛型仓储与 DbContext 渗入**：全部 `RuoYi.*` 程序集的基类/接口/签名/字段/属性不得依赖 `FreeSql.DbContext` 命名空间类型与 `FreeSql.IBaseRepository`/`BaseRepository`/`DbContext`/`DbContextScopedFreeSql`。
4. **DI 组合断言**（DiSmokeTests）：默认 `IFreeSql` Scoped、keyed 原始 Singleton、`UnitOfWorkManager` Scoped；作用域内 `GetRequiredService<IFreeSql>()` 与 `GetRequiredService<UnitOfWorkManager>().Orm` 同一引用（`DbContextScopedFreeSql`），且不同于 keyed 原始实例。事务开启/提交后 `Current` 状态由 §4.2 环境化用例断言。
5. **容器校验常开**：两宿主 `ValidateOnBuild` + `ValidateScopes`，Singleton 误注入 Scoped `IFreeSql` 启动即失败。校验由测试实际行使：Demo DiSmokeTests 的测试宿主同开校验；`JobWorkerDiSmokeTests`（离线 IntegrationTests）真实拉起 Worker 进程并断言完成启动。

### 4.2 单元测试（Sqlite 本地库）

`FreeSqlUnitOfWorkTests`（适配器语义）：

- 嵌套 Begin/Commit：内层 Commit 不落地数据、不派发事件；根 Commit 一次性落地并派发。
- 异常回滚：根事务回滚后库内无痕迹，登记事件丢弃。
- 事件派发：仅根提交后派发；事件先与业务同事务写入发件箱，派发失败保留 pending 由中继重试；顶层消费者经 Inbox 幂等（`aggregate-event-registry-plan.md` §9）。
- Dispose 兜底：未提交即 Dispose，数据回滚（阻断官方自动 Commit）。
- 提交失败后 RollbackAsync 幂等安全；Track 去重；未 Begin 直接 Commit 为安全空操作。
- 开事务失败（连接不可用）不残留深度与事务状态，后续 Commit/Rollback 安全。

`AmbientTransactionTests`（环境化传播，不经任何仓储）：

- 作用域内 `IUnitOfWork.BeginAsync` 后直接经 Scoped `IFreeSql` 写入：事务内同事务可见（`uowm.Current.GetOrBeginTransaction(false)` 非 null）、keyed 原始实例不可见；回滚后无痕迹、提交后落地。
- 无事务作用域内 Scoped `IFreeSql` 写入即落地（默认连接语义）。
- 提交后同作用域再写入走默认连接（通知消费者场景）。

`DomainEventOutboxTests`（Outbox 语义）：

- 待派发行由中继派发成功并置 `published`。
- 消费者失败保留 `pending`、`retry_count+1`、`next_attempt_at` 延后；超上限置死信。
- 两个派发者并发抢占同一行只允许一个成功。
- 不可反序列化的事件直接置死信；未到期行不被处理。

`TransactionEventDispatchTests`（Modules.Demo.Tests，Sqlite 全链路端到端）：

- 值变更根提交后经真实 Mediator 消费者链落操作日志（聚合事件 → 模块 Handler → OperLogEvent → sys_oper_log），断言日志参数与来源标记。
- 回滚后已登记事件不派发，操作日志零写入。

Sqlite 注意：Provider 基于 System.Data.SQLite；夹具须在任何事务开启前 `SyncStructure` 建表（事务内 DDL 会锁库），`UseAutoSyncStructure(false)`。

### 4.3 集成测试（在线，真实库）

`TransactionScopeTests`（命名避开离线过滤器，离线用例集不连库约定不变）：

- 事务逃逸回归：事务内仓储写入对同事务读侧可见、回滚后无痕迹。
- 嵌套 `ITransactionalCommand` 端到端（真实 Mediator 管道）：子命令异常 → 整体回滚；子命令成功 → 随根提交。

连接来源：`RUOYI_TEST_MYSQL` 环境变量（自动建隔离库 `ruoyi_tx_test`）→ Testcontainers MySQL → 均不可用时优雅跳过。

### 4.4 既有测试约定

`TransactionPipelineBehaviorTests`（mock 端口）不随实现改动；DiSmokeTests 经 `CreateScope()` 解析 Scoped 服务；代码生成产物编译演练照旧（module-refactor-plan 验收标准）。

## 5. 验收标准（回归门禁）

1. 四套门禁全绿：ArchTests / UnitTests / Modules.Demo.Tests / 离线 IntegrationTests。
2. §4.2 单测与 §4.3 在线用例通过。
3. 代码生成产物拷入 modules + 宿主接线即可编译运行。
4. 全仓不得复活已删除的自研显式事务会话机制（代码、模板、文档零引用）；`UnitOfWorkManager` 注入点仅适配器与 DI 注册两处。
5. 本文与最终代码一致；关联文档（layering §8、ddd §4.4、module §2/§5、backend/AGENTS.md 持久化节）均为最终态表述。