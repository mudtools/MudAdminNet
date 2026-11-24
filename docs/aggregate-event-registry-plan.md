# 聚合事件环境注册表（Repository 零 IUnitOfWork 注入）

> **修订（2026-11-23）**：基础设施拆分已落地，文中"模块引用 RuoYi.Infrastructure / 类型位于 Infrastructure 目录"等表述为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准。

- 版本：v1.3（2026-11-20，追加 §10 跨进程集成事件传输）
- 状态：已落地
- 适用范围：`backend/` 全部工程（核心 10 个系统仓储 + 模块仓储 + 代码生成模板 + 架构门禁）
- 关联文档：`transaction-refactor-plan.md`（事务机制唯一载体，本文只调整事件登记通道）、`ddd-refactor-plan.md` §4.4（派发规则不变）、`module-refactor-plan.md` §5（模块范式）
- 一句话：事务仍由 Mediator 管道 + `IUnitOfWork` 承载；**聚合的领域事件登记从仓储构造注入改为持久化层环境注册表**，仓储构造函数只剩 `IFreeSql`（+ 数据权限所需的 `ICurrentUser`/`IDataScopeService`）。

---

## 1. 背景与问题定位

`transaction-refactor-plan.md` §3 已把事务环境化：默认 `IFreeSql` 是 Scoped 的 `UnitOfWorkManager.Orm` 代理，仓储 CRUD 自动加入当前事务，构造函数中没有任何事务类型。

但写仓储仍注入 `IUnitOfWork`，唯一用途是保存成功后调用 `Track(entity)` 登记领域事件：

```csharp
public sealed class TestDemoRepository(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IUnitOfWork unitOfWork) : ITestDemoRepository
{
    public async Task AddAsync(TestDemo entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        unitOfWork.Track(entity);
    }
}
```

事实核对：

| 项 | 结论 |
|---|---|
| 仓储中 `IUnitOfWork` 的用法 | 仅 `Track(aggregate)`；无任何 `BeginAsync/CommitAsync/RollbackAsync` |
| 受影响范围 | 10 个系统仓储 + 3 个 Workflow 仓储 + Demo 仓储 + `GenTemplates.RepositoryModel` |
| 是否分层违规 | 否。`IUnitOfWork` 是 Contracts 端口，注入合法；问题是每个仓储都背一个事务端口，认知负担与误用面（有人可能在仓储里自行开事务） |
| 事务是否受本文影响 | 不受。事务边界与传播机制完全不变 |

因此本文要解决的是**"领域事件登记通道"的依赖获取方式**，不是事务机制。

## 2. 方案选择

| 方案 | 做法 | 结论 |
|---|---|---|
| S1 收窄端口 | 把 `Track` 拆成 `IDomainEventRegistrar` 注入 | 注入仍在，只换名字 |
| S2 上移 Handler | Handler 保存后 `Track` | 注入转移到应用层；漏写即静默丢事件 |
| S3 FreeSql AOP | `CurdBefore/AuditValue` 自动识别聚合 | `Update<T>().Set(...)` 显式列 CAS 更新拿不到实体；AOP 为原始实例的进程级回调，无法解析 Scoped 服务，仍需环境状态 |
| S4 Raise 时收集 | `EntityBase.RaiseDomainEvent` 写入环境缓冲 | 事件产生早于持久化：CAS 0 行、校验失败、查询物化都会把未保存聚合的事件带进提交，语义漂移 |
| **S5 环境注册表** | 持久化层 Scoped 注册表 + 事务适配器安装/卸载 + `AggregateEvents.MarkSaved` | **采纳**：登记时机不变（写成功之后），仅改变通道获取方式 |

S4 被明确禁止：现有端到端用例（`TransactionEventDispatchTests.回滚不应派发已登记事件`）依赖"保存成功才登记"。

## 3. 设计

### 3.1 组件

| 组件 | 位置 | 职责 |
|---|---|---|
| `AggregateEventRegistry` | `Infrastructure/Persistence/UnitOfWork` | Scoped；去重持有已保存聚合；提供 `Track` / `TakeDomainEvents` / `Discard`；静态 `AsyncLocal` 环境槽 |
| `AggregateEvents` | `Infrastructure/Persistence` | 静态门面：`MarkSaved(aggregate)` → `AggregateEventRegistry.Current?.Track(aggregate)`，无环境时为空操作 |
| `AggregateEventMetrics` | `Infrastructure/Persistence/UnitOfWork` | `Meter`(`RuoYi.Persistence`) 计数器：tracked / discarded / outbox_enqueued / outbox_published / outbox_failed |
| `FreeSqlUnitOfWork` | `Infrastructure/Persistence/UnitOfWork` | 根 `BeginAsync` 安装环境；根 `CommitAsync` 先卸载再派发；`RollbackAsync`/`Dispose` 卸载并丢弃 |
| 仓储 | `Infrastructure/Persistence/Repositories`、模块 `Persistence` | 写成功后调用 `AggregateEvents.MarkSaved(entity)`，无构造注入 |

### 3.2 生命周期与时序

```
TransactionPipelineBehavior.BeginAsync
  → FreeSqlUnitOfWork.BeginAsync（深度 0→1）
    → 保存外层环境值，AggregateEventRegistry.Current = 本作用域注册表
    → uowManager.Begin(Propagation.Required)
  → Handler 执行
    → 仓储写库成功 → AggregateEvents.MarkSaved(entity)
      → Registry.Track(entity)（去重）
  → TransactionPipelineBehavior.CommitAsync
    → Registry.TakeDomainEvents()（取事件并清空登记表）
    → Outbox.Enqueue(events)（同一事务插入发件箱，失败则整体回滚）
    → uow.Commit() + uow.Dispose()
    → 卸载环境（恢复外层值）        ← 必须先于派发
    → OutboxDispatcher 立即派发对应行：成功标记 published，失败保留 pending 由中继重试
```

关键顺序：**卸载环境必须早于派发**。提交后的通知消费者（如操作日志落库）若仍处于环境内，其写库会被登记进已取空的注册表，永远不会派发。

| 场景 | 行为 |
|---|---|
| 根事务内仓储写入 | 登记到当前注册表，根提交后统一派发 |
| 嵌套事务性命令（深度 >0） | 沿用根环境，不重复安装；内层 Commit 不派发 |
| 非事务命令 / 查询作用域写入 | `Current` 为 null，`MarkSaved` 为空操作（比旧行为更严格：旧实现会登记进 Scoped UoW，可能在后续提交时误派发陈旧事件） |
| 回滚 | 卸载环境，清空登记表并清空聚合的 `DomainEvents`，不派发 |
| 提交后消费者再写入 | 环境已卸载，走默认连接，不登记 |
| 作用域结束未提交 | `Dispose` 兜底回滚 + 卸载 + 清空 |
| 开事务失败（连接不可用） | 恢复外层环境值，不残留深度与环境 |

### 3.3 语义保证（与旧实现一致的部分）

1. **登记时机**：仍为"写库成功后"，CAS 失败（0 行）不登记。
2. **派发时机**：仍为根事务提交成功后；事件先与业务同事务写入发件箱，派发失败不影响已提交数据，且可由中继重试（§9）。
3. **去重**：同一聚合实例只登记一次。
4. **`IUnitOfWork.Track` 保留**：端口签名不变，供单测、手工场景与未来 Outbox 复用；实现委托给注册表。

### 3.4 代码范式

仓储（核心与模块同构）：

```csharp
public sealed class SysDeptRepository(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope) : ISysDeptRepository
{
    public async Task AddAsync(SysDept entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }
}
```

`FreeSqlUnitOfWork` 关键片段：

```csharp
public Task BeginAsync(CancellationToken ct = default)
{
    if (_depth == 0)
    {
        _previousAmbient = AggregateEventRegistry.Install(_registry);
        try
        {
            _rootUow = uowManager.Begin(Propagation.Required);
        }
        catch
        {
            AggregateEventRegistry.Restore(_previousAmbient);
            _previousAmbient = null;
            throw;
        }
    }
    _depth++;
    return Task.CompletedTask;
}
```

## 4. 依赖注入

- `AggregateEventRegistry` 在 `AddRuoYiFreeSql` 内注册为 Scoped（与 `UnitOfWorkManager`、默认 `IFreeSql` 同批，所有组合根自动获得）。
- `FreeSqlUnitOfWork` 构造注入 `AggregateEventRegistry`，由 `IUnitOfWork` 注册处解析。
- 模块已引用 Infrastructure（既有决策），`AggregateEvents` 不新增依赖方向。
- 生命周期约束不变：默认 `IFreeSql` / `UnitOfWorkManager` / 注册表 / 仓储全部 Scoped；`ValidateScopes` 常开。

## 5. 门禁与测试

### 5.1 架构门禁（`TransactionArchitectureTests` 新增）

1. `RuoYi.Infrastructure.Persistence*` 与模块 `*.Persistence*` 命名空间下，名称以 `Repository` 结尾的类型，构造参数不得出现 `RuoYi.Api.Contracts.Persistence.IUnitOfWork`。
2. 既有门禁不变：keyed 原始实例白名单、Persistence 签名禁 `IDbTransaction`、禁泛型仓储/DbContext。

### 5.2 单元测试（Sqlite 本地库）

`AggregateEventRegistryTests`：

- 事务内 `MarkSaved` 在根提交后派发，且提交后环境已卸载。
- 非事务上下文 `MarkSaved` 为空操作。
- 提交后（消费者阶段）再 `MarkSaved`，后续新事务提交不得派发它。
- 回滚丢弃经环境登记的聚合事件。
- 嵌套工作单元安装后恢复外层环境；嵌套提交只在根提交后一次性派发。
- 未提交即 `Dispose`：环境恢复且登记被丢弃。
- DI：`AggregateEventRegistry` 为作用域内单例、跨作用域隔离（Demo DiSmokeTests）。

`FreeSqlUnitOfWorkTests` 仅调整构造参数（新增注册表），原有语义用例不改断言。

### 5.3 端到端

`TransactionEventDispatchTests`（Modules.Demo.Tests）继续覆盖"值变更 → 根提交 → 真实消费者落操作日志"与"回滚不派发"，作为改造后的回归依据。

## 6. 迁移清单

| 文件 | 改动 |
|---|---|
| `Infrastructure/Persistence/UnitOfWork/AggregateEventRegistry.cs` | 新增（注册表 + 环境槽） |
| `Infrastructure/Persistence/UnitOfWork/AggregateEventMetrics.cs` | 新增（Meter 指标） |
| `Infrastructure/Persistence/AggregateEvents.cs` | 新增（静态门面） |
| `Infrastructure/Persistence/UnitOfWork/FreeSqlUnitOfWork.cs` | 委托注册表；安装/卸载环境；派发顺序调整 |
| `Infrastructure/Persistence/FreeSqlConfigurator.cs` | 注册 `AggregateEventRegistry`（Scoped） |
| `Infrastructure/Persistence/Repositories/Sys*Repository.cs` | 10 个：删除 `IUnitOfWork` 参数与 using，`Track` → `MarkSaved` |
| `modules/RuoYi.Modules.Demo/Persistence/TestDemoRepository.cs` | 同上 |
| `modules/RuoYi.Modules.Workflow/Persistence/Flow*Repository.cs` | 3 个：同上 |
| `modules/RuoYi.Modules.Demo/GlobalUsings.cs` | 删除已无消费方的 `IUnitOfWork` 别名 |
| `modules/RuoYi.Modules.Workflow/GlobalUsings.cs` | 删除已无消费方的 `IUnitOfWork` 别名 |
| `Application/Tool/Templates/GenTemplates.cs` | 仓储模板去参数/别名，改为 `AggregateEvents.MarkSaved` |
| `tests/RuoYi.ArchTests/TransactionArchitectureTests.cs` | 新增仓储禁注入门禁 |
| `tests/RuoYi.UnitTests/AggregateEventRegistryTests.cs` | 新增 |
| `tests/RuoYi.UnitTests/FreeSqlUnitOfWorkTests.cs` | 适配构造参数 |

## 7. 边界与禁止

1. **只有适配器可以安装/卸载环境**：业务代码不得直接给 `AggregateEventRegistry.Current` 赋值。
2. **`MarkSaved` 只允许出现在仓储写成功之后**：不得用它替代事务边界，也不得在 Handler 中手工登记。
3. **不复活 S3/S4**：不引入 FreeSql AOP 自动登记，不在 `RaiseDomainEvent` 时收集。
4. **删除路径保持现状**：`DeleteAsync` 不登记领域事件（与改造前一致，属已知遗留，不在本文范围）。
5. **手工 `new` 仓储不登记**：单测须经 DI 解析仓储；这是环境状态的已知代价，已在测试约定中固化。
6. **并行写入**：注册表内部加锁；AsyncLocal 会流入并行分支，但登记顺序不保证，事件本身无序派发。
7. **仅适配器可安装/卸载，仅门面可登记**：`AggregateEventRegistry.Install/Restore` 为 `internal`，`Track/TakeDomainEvents/Discard` 亦为 `internal`；模块与业务代码只能经 `AggregateEvents.MarkSaved` 登记。
8. **指标只在持久化层埋点**：指标名与标签属稳定契约，禁止在仓储/Handler 侧自行埋点或改名。

## 8. 验收标准

1. 全仓 `Repository` 实现的构造参数中不再出现 `IUnitOfWork`（门禁固化）。
2. `RuoYi.UnitTests`、`RuoYi.ArchTests`、`RuoYi.Modules.Demo.Tests`、离线 `RuoYi.IntegrationTests` 全绿。
3. `TransactionEventDispatchTests` 两条端到端用例通过，行为与改造前一致。
4. 代码生成产物拷入 `modules/` + 宿主接线即可编译运行，且不注入 `IUnitOfWork`。
5. 本文与最终代码一致；`transaction-refactor-plan.md` §3.1/§3.5 与 `backend/AGENTS.md` 事务节同步为最终态表述。

## 9. Outbox 化（v1.1）

### 9.1 目标与决策

把"提交后尽力而为"升级为**事务内写发件箱 + 提交后立即派发 + 后台中继重试**：

| 决策 | 内容 |
|---|---|
| 原子性 | 根提交前用同一 Scoped `IFreeSql` 批量插入 `domain_event_outbox`，与业务数据同事务提交/回滚 |
| 正常路径 | 提交后立即按行 ID 派发；成功置 `status=1`，失败保留 `status=0` 并按指数退避设置 `next_attempt_at` |
| 恢复路径 | `DomainEventOutboxRelay : BackgroundService` 每 `Outbox:PollIntervalSeconds` 处理到期待派发行；超 `MaxRetryCount` 置死信（`status=2`） |
| 多实例 | 条件 UPDATE 抢占（`status` + `next_attempt_at` + `locked_until/lock_owner`），租约 `LeaseSeconds`；语义为"至少一次"，顶层消费者由 Inbox 自动幂等 |
| 序列化 | `event_type`（AssemblyQualifiedName）+ `event_name` + `payload`（System.Text.Json）；`DomainEvent.OccurredOn` 改 `init` 以随 payload 往返 |
| 不可反序列化 | 类型缺失/坏 JSON 直接置死信，不占用重试次数上限 |

### 9.2 表结构（由 `EntityMappings.Outbox.cs` 经 CodeFirst 自动同步）

| 列 | 类型 | 说明 |
|---|---|---|
| `outbox_id` | bigint PK | 雪花 ID |
| `event_type` / `event_name` | varchar(500) / varchar(200) | 类型与短名 |
| `payload` | longtext | 事件 JSON |
| `occurred_at` / `created_at` | datetime | 事件发生时间 / 入队时间（UTC） |
| `status` | tinyint | 0 待派发 / 1 已派发 / 2 死信 |
| `retry_count` | int | 已失败次数 |
| `next_attempt_at` / `locked_until` | bigint | **Unix 毫秒**：避免各驱动 DateTime 精度与时区差异导致到期判断失效 |
| `last_error` | varchar(2000) | 最近错误 |
| `published_at` | datetime | 成功派发时间（UTC） |
| `lock_owner` | varchar(64) | 租约持有者（进程号 + GUID） |

索引：`idx_domain_event_outbox_status` / `idx_domain_event_outbox_next_attempt` / `idx_domain_event_outbox_locked`（映射声明，CodeFirst 自动创建）。

消费者收件箱：`sys_event_inbox(message_id, handler_name, processed_at)`，复合主键去重，映射见 `EntityMappings.Inbox.cs`（§9.5）。

### 9.3 代码与测试

| 文件 | 职责 |
|---|---|
| `Persistence/Outbox/DomainEventOutboxEntry.cs` | 实体与状态常量 |
| `Persistence/Outbox/DomainEventOutboxOptions.cs` | 中继开关/轮询/批量/重试/租约/退避/保留期/清理间隔/清理批量/立即与逐行派发超时 |
| `Persistence/Outbox/DomainEventOutboxSerializer.cs` | 序列化与类型解析 |
| `Persistence/Outbox/DomainEventOutboxWriter.cs` | 事务内批量入队（同步 API，适配非 async 的 `CommitAsync`） |
| `Persistence/Outbox/DomainEventOutboxDispatcher.cs` | 抢占/派发/标记/重试/死信 |
| `Persistence/Outbox/DomainEventOutboxRelay.cs` | 后台中继（Api 与 JobWorker 均启用，可通过 `Outbox:RelayEnabled=false` 关闭） |
| `Persistence/EntityMappings/EntityMappings.Outbox.cs` | 显式映射与自检 |
| `Persistence/Outbox/OutboxMessageContext.cs` | 消息 ID 与消费者内部标记（AsyncLocal） |
| `Persistence/Inbox/EventInboxEntry.cs` / `EventInbox.cs` | 收件箱实体/服务（快速判断 + 唯一键登记） |
| `Persistence/Inbox/IdempotentNotificationPublisher.cs` | Mediator 发布器：顶层逐 Handler 幂等包装 |
| `Persistence/Inbox/SkipInboxAttribute.cs` | 消费者豁免标记 |
| `Persistence/EntityMappings/EntityMappings.Inbox.cs` | `sys_event_inbox` 显式映射 |

测试：`DomainEventOutboxTests`（成功/失败退避/重试死信/并发抢占/坏类型死信/未到期跳过/保留期兜底/分批清理）；`EventInboxTests`（重复去重/无环境值放行/失败回滚/嵌套多次发布/SkipInbox）；`FreeSqlUnitOfWorkTests` 与 `AggregateEventRegistryTests` 补"提交写发件箱并标记""失败保留 pending""回滚无发件箱行"断言；`TransactionEventDispatchTests` 启用幂等发布器并验证同一消息重复派发只执行一次。

### 9.4 边界

1. 发件箱写入失败（序列化/DB）→ 事务回滚并抛出，不静默丢事件。
2. 中继/立即派发异常只记日志与指标，不影响已提交业务与请求响应；失败行按退避自动重试。
3. 至少一次投递；顶层消费者由 Inbox 自动去重，`[SkipInbox]` 消费者需自行保证幂等；死信需人工排查后重置 `status=0`。
4. Outbox/Inbox 表由 `UseAutoSyncStructure(true)` 按显式映射自动创建，无需手工执行 DDL。
5. 仓储仍只调用 `AggregateEvents.MarkSaved`，业务代码无需感知 Outbox。
6. **保留与清理**：已发布行保留 `RetentionDays`（默认 7 天）、死信保留 `DeadRetentionDays`（默认 30 天），中继每 `CleanupIntervalMinutes`（默认 60）清理一次；清理先派发后执行，并按 `CleanupBatchSize`（默认 1000）分批删除，避免长时间持锁。
7. **取消语义**：提交后立即派发使用 `CancellationToken.None`；`ImmediateDispatchTimeoutSeconds`（默认 30，0 关闭）限制单次立即派发时长，超时后行保持 pending 由中继重试。
8. **可观测性**：`ruoyi.outbox.pending` 每轮中继刷新积压数（中继关闭时归零），`ruoyi.outbox.dead` 统计死信，`ruoyi.outbox.consumer_skipped` 统计 Inbox 去重跳过；`MarkPublished/MarkFailed/MarkDead` 条件更新未命中（租约过期或被接管）记 Warning。
9. **投递语义**：至少一次；数据库类消费者由 `IdempotentNotificationPublisher` 自动获得 Inbox 幂等（§9.5），涉及外部副作用的消费者需自带幂等键或标记 `[SkipInbox]`。

### 9.5 消费者幂等（Inbox，自动发布器）

| 组件 | 说明 |
|---|---|
| `OutboxMessageContext` | AsyncLocal：安装 `outbox_id` 与 `IsInsideConsumer`；消费者内部的直接发布复用外层事务，不再单独包装/去重 |
| `sys_event_inbox` | 复合主键 `(message_id, handler_name)`，与消费副作用同事务写入；表结构由 `EntityMappings.Inbox.cs` 自动同步 |
| `EventInbox` | `IsProcessedAsync` 事务外快速跳过；`TryBeginAsync` 直接 INSERT，以唯一键冲突判定重复（避免 MySQL RR 快照复查不可靠） |
| `IdempotentNotificationPublisher` | 通过 `AddMediator(options.NotificationPublisherType)` 启用；顶层派发逐个 Handler 开事务：登记收件箱 → 执行 → 提交；用 `IUnitOfWork.Depth` 区分是否由自己开启根事务，嵌套跳过不得回滚外层 |
| `[SkipInbox]` | 纯日志/只读/自带幂等键的外部 I/O Handler 显式豁免，不建 Inbox 事务 |
| 启动自检 | Api 与 JobWorker 在 Build 前检查 `IdempotentNotificationPublisher` 注册描述符，漏配 `NotificationPublisherType` 直接启动失败 |
| 保留 | 清理时取 `max(InboxRetentionDays, max(RetentionDays, DeadRetentionDays) + 7)`，确保死信可人工重放期间去重记录仍有效 |

阶段 2 使用 Mediator 的 `INotificationPublisher` 扩展点而非"通知管道行为"：本项目锁定的 Mediator 3.0.2 稳定版没有 `INotificationPipelineBehavior`（仅 Request 有 `IPipelineBehavior<,>`），发布器是唯一的自动拦截点。Api 与 JobWorker 均已配置，所有 `INotificationHandler<>`（含模块 Handler）自动获得幂等，无需改造 Handler。

外部 I/O（邮件/短信/推送）不要包进该事务，应使用 `outbox_id` 作为下游幂等键或独立发送状态机；此类 Handler 标记 `[SkipInbox]` 即可豁免数据库事务与去重。

## 10. 跨进程集成事件（v1.3，2026-11-20）

§9 的发件箱只解决"提交后可靠地派发到**本进程**的 Mediator 消费者"；消息本身不出进程。本章补上跨进程这一维，
取舍：保留自研发件箱/收件箱，不引入 CAP 等第三方框架——发件箱与业务同库同事务，订阅侧幂等由 Inbox 统一承担，避免为一份能力再引入一个基础设施依赖。

| 组件 | 落点 | 职责 |
|---|---|---|
| `IIntegrationEvent` | `SharedKernel/Domain` | 领域事件标记：除进程内分发外，还需经传输层投递给其它进程。放 SharedKernel 而非 Contracts，因领域层禁止依赖契约层；`EventName` 缺省取类型短名，作为路由键与下游幂等键前缀 |
| `IIntegrationEventTransport` | `Api.Contracts/Messaging` | 传输端口；载荷为 `IntegrationEventEnvelope(OutboxId, EventName, EventType, Payload, OccurredOn)` |
| `NullIntegrationEventTransport` | `Infrastructure/Messaging` | 默认注册的空实现：不投递，零行为变化；接入真实 MQ/HTTP 时替换该注册即可 |
| `DomainEventOutboxDispatcher.PublishIntegrationAsync` | `Infrastructure/Persistence/Outbox` | 进程内 `IPublisher.Publish` **之后**对标记事件投递传输层 |

**语义约定**：

1. **顺序**：先进程内分发、再跨进程投递。传输失败时整行按失败退避重试（不是"只重投传输"），
   重试会重新执行进程内消费者——由 Inbox 以 `message_id` 幂等去重，不产生重复副作用。
2. **至少一次**：`IntegrationEventEnvelope.OutboxId` 即下游幂等键；实现方必须让异常向上抛出，
   静默吞掉会造成"进程内已消费、跨进程静默丢失"的不一致。
3. **载荷同源**：封包直接取发件箱行的 `EventType/Payload/OccurredOn`，不重新序列化，保证跨进程载荷与落库载荷逐字节一致。
4. **不绕过可靠性**：传输层调用发生在 `OutboxMessageContext` 作用域内，标记与状态回写仍由发件箱统一负责。
5. **归属门禁**：`IIntegrationEventTransport` 的实现必须位于 `Infrastructure.Messaging`（ArchTests `集成事件传输实现必须位于基础设施层`），
   禁止在 Application/宿主/模块私开第二条跨进程通道。

测试：`tests/RuoYi.UnitTests/IntegrationEventTransportTests.cs`（投递与顺序、非标记事件不投递、传输失败退避重试、已发布行不重复投递、未注册时零行为变化）。
