# 领域事件 Outbox 化 任务清单（Tasks）

- 对应规格：[spec.md](./spec.md)
- 状态：已完成（四套门禁全绿）
- 执行顺序不可随意调换：先实体/映射，再写路径，再中继，最后测试与文档。

---

## T1 数据模型与映射

- [x] 新增 `backend/src/RuoYi.Infrastructure/Persistence/Outbox/DomainEventOutboxEntry.cs`
  - 普通类；属性：`Id, EventType, EventName, Payload, OccurredAt, CreatedAt, Status, RetryCount, NextAttemptAt, LastError, PublishedAt, LockedUntil, LockOwner`
  - 状态常量：`Pending=0, Published=1, Dead=2`
- [x] 新增 `.../Persistence/EntityMappings/EntityMappings.Outbox.cs`
  - `ConfigureOutbox(IFreeSql)`：`Map<DomainEventOutboxEntry>(fsql, "domain_event_outbox", [], ...)`
  - 13 列全部显式列名/可空/长度/Position；`outbox_id` 主键 `IsIdentity(false)`
  - 索引 `idx_domain_event_outbox_status(status)`、`idx_domain_event_outbox_next_attempt(next_attempt_at)`、`idx_domain_event_outbox_locked(locked_until)`
- [x] 修改 `EntityMappings.cs`：`ConfigureEntityMappings` 内 `ConfigureSystem(fsql)` 之后调用 `ConfigureOutbox(fsql)`
- [x] 新增 `db/outbox/domain_event_outbox_mysql.sql`（spec §7）

验收：`dotnet test tests/RuoYi.ArchTests --filter FullyQualifiedName~实体映射` 通过（映射自检不报缺失列/表名）。

## T2 序列化与选项

- [x] 新增 `DomainEventOutboxOptions.cs`
  - `RelayEnabled=true`、`PollIntervalSeconds=10`、`BatchSize=50`
  - `MaxRetryCount=10`、`LeaseSeconds=60`、`InitialRetryDelaySeconds=5`、`MaxRetryDelaySeconds=300`
- [x] 新增 `DomainEventOutboxSerializer.cs`
  - `Serialize(IDomainEvent) → (string EventType, string EventName, string Payload)`；用 `GetType()` 序列化
  - `Deserialize(string eventType, string payload) → IDomainEvent`；先 `Type.GetType`，再扫描 `AppDomain.CurrentDomain.GetAssemblies()` 按 `FullName` 匹配
  - 类型缺失/反序列化失败抛出带类型名的明确异常
- [x] 修改 `backend/src/RuoYi.SharedKernel/Domain/DomainEvent.cs`：`OccurredOn { get; init; }`

## T3 写路径（事务内入队）

- [x] 新增 `DomainEventOutboxWriter.cs`
  - 构造注入 Scoped `IFreeSql` + `IOptions<DomainEventOutboxOptions>`
  - `long[] Enqueue(IReadOnlyList<IDomainEvent> events)`：同步 `fsql.Insert(entry).ExecuteAffrows()`；`Id = SnowflakeId.NextId()`；`Status=Pending`、`NextAttemptAt=UtcNow`、`CreatedAt=UtcNow`
  - 指标 `AggregateEventMetrics.OnOutboxEnqueued(count)`
- [x] 修改 `AggregateEventMetrics.cs`：新增 `outbox_enqueued/outbox_published/outbox_failed` 计数器与对应方法
- [x] 修改 `FreeSqlUnitOfWork.cs`
  - 构造参数改为 `(UnitOfWorkManager, AggregateEventRegistry, DomainEventOutboxWriter, DomainEventOutboxDispatcher, ILogger)`
  - 深度归零后：先 `registry.TakeDomainEvents()`，再 `outbox.Enqueue(events)`，再 `uow.Commit()`
  - `catch`：尽力 `uow.Rollback()` 后原样抛出；`finally`：`uow.Dispose()` + `RestoreAmbient()`
  - 提交成功后 `return ids.Length == 0 ? Task.CompletedTask : dispatcher.DispatchAsync(ids, ct)`
  - 删除 `PublishAsync`

验收：`FreeSqlUnitOfWorkTests` 中原有嵌套/回滚/失败不丢数据语义保持。

## T4 派发与中继

- [x] 新增 `DomainEventOutboxDispatcher.cs`
  - `_owner = $"{Environment.ProcessId}-{Guid.NewGuid():N}"`
  - `Task DispatchAsync(IReadOnlyList<long> ids, CancellationToken ct)`：逐行 `TryClaim` → `Publish` → `MarkPublished/MarkFailed`；整体异常吞掉记日志
  - `Task DispatchPendingAsync(CancellationToken ct)`：查 `status=0 && (next_attempt_at is null || <= now) && (locked_until is null || < now)`，`OrderBy(Id)`，`Limit(BatchSize)`
  - `TryClaim`：条件 UPDATE（含租约条件）`ExecuteAffrowsAsync`，仅 1 行视为抢占成功
  - `MarkFailed`：`retry_count+1`；`>= MaxRetryCount` → `Status=Dead`；否则 `NextAttemptAt = now + min(maxDelay, initial * 2^(retry-1))`
  - 成功/失败写指标
- [x] 新增 `DomainEventOutboxRelay.cs`（`BackgroundService`）
  - `RelayEnabled=false` → 记一条日志后返回
  - `PeriodicTimer(PollIntervalSeconds)`；每轮 `CreateScope` → `DispatchPendingAsync` → 捕获异常记日志
- [x] 修改 `FreeSqlConfigurator.cs`：`AddOptions<DomainEventOutboxOptions>()` + `AddScoped<DomainEventOutboxWriter>()` + `AddScoped<DomainEventOutboxDispatcher>()`
- [x] 修改 `InfrastructureExtensions.cs`：`Configure<DomainEventOutboxOptions>(configuration.GetSection("Outbox"))` + `AddHostedService<DomainEventOutboxRelay>()`

## T5 测试

- [x] 修改 `FreeSqlUnitOfWorkTests.cs`
  - 夹具：`_fsql.ConfigureEntityMappings()`、`SyncStructure<DomainEventOutboxEntry>()`；构造 writer/dispatcher
  - 新增断言：提交后行 `Status=1`；派发失败行 `Status=0, RetryCount=1`；回滚后表 0 行
  - 测试事件记录改为 `public`
- [x] 修改 `AggregateEventRegistryTests.cs`
  - 同样建 Outbox 表；内层库也 `SyncStructure<DomainEventOutboxEntry>()`
  - 测试事件记录改为 `public`
- [x] 新增 `DomainEventOutboxTests.cs`
  - 中继成功派发 pending → published
  - 失败 → retry=1 且 `next_attempt_at > now`
  - 超过 `MaxRetryCount` → dead
  - 两 owner 并发抢占同一行：仅一方成功
  - 未知 `event_type` / 坏 payload → dead 且 `last_error` 非空
- [x] 修改 `TransactionEventDispatchTests.cs`：夹具 `SyncStructure<DomainEventOutboxEntry>()`
- [x] 修改 `TransactionScopeTests.cs`：夹具 `SyncStructure<DomainEventOutboxEntry>()`

## T6 文档同步

- [x] `docs/aggregate-event-registry-plan.md`：版本升 v1.1；新增"Outbox 写路径 / 中继 / 表结构 / 失败重试语义"；修订 §3.2 时序与 §7 边界
- [x] `docs/transaction-refactor-plan.md`：§3.4 第 2 条、§3.6 第 6 条改为"Outbox 已接入"的最终态；§4.2 增补 Outbox 用例
- [x] 如 `backend/AGENTS.md` 持久化节含"事件尽力而为"表述，同步为 Outbox 语义

## T7 门禁

- [x] `dotnet build RuoYi.Net.slnx`（0 error）
- [x] `dotnet test tests/RuoYi.ArchTests`
- [x] `dotnet test tests/RuoYi.UnitTests`
- [x] `dotnet test tests/RuoYi.Modules.Demo.Tests`
- [x] 离线 IntegrationTests 过滤集（AGENTS.md 指定）
- [x] 如本机有 Docker/MySQL，再跑 `TransactionScopeTests`

## 风险与回退

| 风险 | 处置 |
|---|---|
| `DomainEvent.OccurredOn` 改 `init` 影响记录相等性断言 | 值不变，仅允许反序列化写回；若出现快照断言失败，改用 `Arg.Is` 匹配 |
| Sqlite 测试缺 Outbox 表 | 所有相关夹具在事务前 `SyncStructure<DomainEventOutboxEntry>()` |
| 旧库未执行 DDL | 启动不报错，首次事务提交报错；上线前必须先执行 `db/outbox/domain_event_outbox_mysql.sql` |
| 中继与立即派发并发重复 | 行级租约抢占；消费者保持幂等；文档声明"至少一次" |
| JobWorker/Api 双中继 | 抢占语义天然安全；可通过 `Outbox:RelayEnabled=false` 关闭任一宿主 |
