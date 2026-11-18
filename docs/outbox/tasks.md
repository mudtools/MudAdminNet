# 领域事件 Outbox 化 任务清单（Tasks）

- 对应规格：[spec.md](./spec.md)
- 状态：已完成（v1.2，含 Inbox 幂等与运维加固；四套门禁全绿）
- 执行顺序不可随意调换：先实体/映射，再写路径，再中继，最后测试与文档；Inbox 在中继之后接入。

---

## T1 数据模型与映射

- [x] 新增 `backend/src/RuoYi.Infrastructure/Persistence/Outbox/DomainEventOutboxEntry.cs`
  - 普通类；属性：`Id, EventType, EventName, Payload, OccurredAt, CreatedAt, Status, RetryCount, NextAttemptAtUnixMs, LastError, PublishedAt, LockedUntilUnixMs, LockOwner`
  - 状态常量：`Pending=0, Published=1, Dead=2`
  - `OccurredAt/CreatedAt/PublishedAt` 统一 UTC
- [x] 新增 `.../Persistence/EntityMappings/EntityMappings.Outbox.cs`
  - `ConfigureOutbox(IFreeSql)`：`Map<DomainEventOutboxEntry>(fsql, "domain_event_outbox", [], ...)`
  - 13 列全部显式列名/可空/长度/Position；`outbox_id` 主键 `IsIdentity(false)`
  - 索引 `idx_domain_event_outbox_status(status)`、`idx_domain_event_outbox_next_attempt(next_attempt_at)`、`idx_domain_event_outbox_locked(locked_until)`
- [x] 新增 `.../Persistence/Inbox/EventInboxEntry.cs` 与 `EntityMappings.Inbox.cs`
  - 表 `sys_event_inbox`，复合主键 `(message_id, handler_name)`，`processed_at` UTC
- [x] 修改 `EntityMappings.cs`：`ConfigureSystem` 后调用 `ConfigureOutbox` 与 `ConfigureInbox`
- [x] 新增 `db/outbox/domain_event_outbox_mysql.sql`、`db/outbox/sys_event_inbox_mysql.sql`

验收：实体映射自检通过（列数/表名/主键一致）。

## T2 序列化与选项

- [x] 新增 `DomainEventOutboxOptions.cs`
  - 中继：`RelayEnabled=true`、`PollIntervalSeconds=10`、`BatchSize=50`
  - 重试：`MaxRetryCount=10`、`LeaseSeconds=60`、`InitialRetryDelaySeconds=5`、`MaxRetryDelaySeconds=300`
  - 保留/清理：`RetentionDays=7`、`DeadRetentionDays=30`、`InboxRetentionDays=30`、`CleanupIntervalMinutes=60`、`CleanupBatchSize=1000`
  - 超时：`ImmediateDispatchTimeoutSeconds=30`、`RowDispatchTimeoutSeconds=60`（0 关闭）
- [x] 新增 `DomainEventOutboxSerializer.cs`
  - `Serialize(IDomainEvent) → (EventType, EventName, Payload)`；`EventType` 用 AssemblyQualifiedName
  - `Deserialize` 先 `Type.GetType`，再扫描已加载程序集按 FullName 匹配；失败抛出带类型名的明确异常
- [x] 修改 `DomainEvent.cs`：`OccurredOn { get; init; }`
- [x] 新增 `OutboxMessageContext.cs`：AsyncLocal 消息 ID + `IsInsideConsumer`；`BeginScope` 重置消费者标记

## T3 写路径（事务内入队）

- [x] 新增 `DomainEventOutboxWriter.cs`
  - 构造注入 Scoped `IFreeSql`
  - `long[] Enqueue(IReadOnlyList<IDomainEvent>)`：同步批量 Insert；雪花 ID；`Status=Pending`；`NextAttemptAtUnixMs=当前 Unix 毫秒`；`CreatedAt=DateTime.UtcNow`
  - 指标 `AggregateEventMetrics.OnOutboxEnqueued(count)`
- [x] 修改 `AggregateEventMetrics.cs`
  - Outbox：`outbox_enqueued/outbox_published/outbox_failed/outbox_dead/outbox_pending/outbox.consumer_skipped`
  - 聚合事件：`tracked/dispatched/dispatch_failed/discarded`
- [x] 修改 `FreeSqlUnitOfWork.cs`
  - 构造参数：`UnitOfWorkManager, AggregateEventRegistry, IPublisher, DomainEventOutboxWriter, DomainEventOutboxDispatcher, ILogger`
  - 根提交：`TakeDomainEvents` → `outbox.Enqueue` → `uow.Commit()` → 卸载环境 → `dispatcher.DispatchAsync(ids, CancellationToken.None)`
  - 入队/提交失败：回滚并抛出；回滚/析构：`registry.Discard()`
  - 新增 `Depth` 属性；`CommitAsync` 保持非 async
  - 删除旧的直接 `PublishAsync`

## T4 派发与中继

- [x] 新增 `DomainEventOutboxDispatcher.cs`
  - `_owner = $"{Environment.ProcessId}-{Guid.NewGuid():N}"`
  - `DispatchAsync`：立即派发受 `ImmediateDispatchTimeoutSeconds` 约束；状态回写固定 `CancellationToken.None`
  - `DispatchPendingAsync`：查询 `status=0 && 到期 && 租约过期`，`OrderBy(Id)`，`Limit(BatchSize)`；逐行受 `RowDispatchTimeoutSeconds` 约束
  - `TryClaim`：条件 UPDATE（含租约条件），仅 1 行视为抢占成功
  - `MarkFailed`：`retry_count+1`；超限置 `Dead`；否则指数退避
  - `CleanupAsync`：分批清理已发布/死信/收件箱；Inbox 保留期按 `max(InboxRetentionDays, max(RetentionDays, DeadRetentionDays) + 7)` 兜底；`deleted==0` 终止批次
- [x] 新增 `DomainEventOutboxRelay.cs`（`BackgroundService`）
  - `RelayEnabled=false` → 积压指标归零 + 日志后返回
  - 每轮：`CreateScope` → `DispatchPendingAsync` → 按间隔 `CleanupAsync`（先派发后清理）
- [x] 修改 `FreeSqlConfigurator.cs`：Options + Writer/Dispatcher/EventInbox（Scoped）；映射注册
- [x] 修改 `InfrastructureExtensions.cs`：绑定 `Outbox` 配置节 + `AddHostedService<DomainEventOutboxRelay>`

## T5 消费者幂等（Inbox）

- [x] 新增 `EventInbox.cs`
  - `IsProcessedAsync`：事务外快速判断
  - `TryBeginAsync`：直接 INSERT，唯一键冲突判定重复（兼容 MySQL 1062 / Sqlite UNIQUE constraint）
- [x] 新增 `IdempotentNotificationPublisher.cs`
  - 仅顶层 Outbox 派发包装 Inbox；消费者内部直接发布复用外层事务（`IsInsideConsumer`）
  - 逐 Handler：快速跳过 → 开事务 → 登记 → 执行 → 提交；异常回滚并抛出
  - `IUnitOfWork.Depth` 区分根/嵌套：嵌套命中只关闭本层，不回滚外层
  - 延迟解析数据库依赖，避免启动期触发 FreeSql 构建
- [x] 新增 `SkipInboxAttribute.cs`，并标记 `ProcessNotificationHandler`
- [x] 修改 Api 与 JobWorker `AddMediator`：`NotificationPublisherType = IdempotentNotificationPublisher`；Build 前检查注册描述符
- [x] 还原 `OperLogNotificationHandler` / `LoginInfoNotificationHandler` 为普通 Handler

## T6 测试

- [x] `FreeSqlUnitOfWorkTests`：Outbox 表；提交写行并 published；失败保留 pending；回滚无 Outbox
- [x] `AggregateEventRegistryTests`：Outbox 表；事件类型可反序列化
- [x] `DomainEventOutboxTests`：成功/失败/退避/死信/抢占互斥/未知类型；Inbox 保留期兜底；分批清理
- [x] `EventInboxTests`：重复消息只执行一次；无环境值不去重；失败回滚；嵌套同类型多次发布全部执行；`[SkipInbox]` 可重复执行
- [x] `TransactionEventDispatchTests`：建 Outbox/Inbox 表；启用幂等发布器；同一发件箱消息重复派发只执行一次（端到端）
- [x] `TransactionScopeTests`：夹具建 Outbox/Inbox 表

## T7 文档同步

- [x] `docs/aggregate-event-registry-plan.md`：Outbox 章节 + §9.5 Inbox/发布器/嵌套语义/保留期
- [x] `docs/transaction-refactor-plan.md`：事件登记入口、构造注入、Outbox/Inbox 最终态
- [x] `docs/ddd-refactor-plan.md`、`docs/module-refactor-plan.md`：`Track` 表述改为 `AggregateEvents.MarkSaved`
- [x] `docs/outbox/spec.md` v1.2：Inbox、超时、清理、DDL、验收
- [x] `docs/outbox/tasks.md`：补齐 T5–T8 与验收
- [x] `backend/AGENTS.md`：Outbox/Inbox 语义、两个 DDL、`[SkipInbox]`

## T8 门禁

- [x] `dotnet build RuoYi.Net.slnx`（0 error）
- [x] `dotnet test tests/RuoYi.ArchTests`（35）
- [x] `dotnet test tests/RuoYi.UnitTests`（259）
- [x] `dotnet test tests/RuoYi.Modules.Demo.Tests`（22）
- [x] 离线 IntegrationTests 过滤集（52）
- [x] 本机无 Docker/MySQL，未执行依赖真实库的全量集成测试；以离线过滤集（52）为准，`TransactionScopeTests` 可用 `RUOYI_TEST_MYSQL` 指向本地库补跑

## 风险与回退

| 风险 | 处置 |
|---|---|
| `DomainEvent.OccurredOn` 改 `init` 影响记录相等性断言 | 值不变，仅允许反序列化写回；必要时用 `Arg.Is` 匹配 |
| Sqlite 测试缺 Outbox/Inbox 表 | 相关夹具在事务前 `SyncStructure` |
| 旧库未执行 DDL | 上线前必须先执行两个 `db/outbox/*.sql` |
| 中继与立即派发并发重复 | 行级租约抢占 + Inbox 去重；文档声明"至少一次" |
| 消费者卡死 | 立即派发/中继逐行均有超时，超时按失败退避 |
| 消费者内部嵌套发布 | 复用外层事务与外层 Inbox；需要独立重试的后续事件走聚合 + Outbox |
| 外部 I/O 消费者 | 标 `[SkipInbox]`，使用 `outbox_id` 或下游幂等键 |
| JobWorker/Api 双中继 | 抢占语义天然安全；可通过 `Outbox:RelayEnabled=false` 关闭任一宿主 |
