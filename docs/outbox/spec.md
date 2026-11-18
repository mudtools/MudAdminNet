# 领域事件 Outbox 化 规格（Spec）

- 版本：v1.2（2026-11-18，追加消费者 Inbox 幂等、嵌套发布与运维加固）
- 状态：已落地（四套门禁全绿：ArchTests 35 / UnitTests 259 / Modules.Demo.Tests 22 / 离线 IntegrationTests 52）
- 关联文档：[aggregate-event-registry-plan.md](../aggregate-event-registry-plan.md)、[transaction-refactor-plan.md](../transaction-refactor-plan.md)、[backend/AGENTS.md](../../backend/AGENTS.md)
- 目标读者：后端维护者

---

## 1. 目标

把当前"根事务提交后尽力而为派发领域事件"升级为 **事务内写 Outbox 表 + 提交后派发并标记已发 + 后台中继重试**，消除两类缺陷：

1. 提交成功但进程在派发前崩溃 → 事件永久丢失；
2. 提交成功、派发失败（消费者异常/下游不可用）→ 事件仅记日志，无法恢复。

约束：不改变业务代码范式（仓储仍只调用 `AggregateEvents.MarkSaved`）；不引入 CAP/新消息框架；事件仍经 `Mediator.IPublisher` 进程内派发。

## 2. 现状结论（已核实）

| 事实 | 位置 |
|---|---|
| `IDomainEvent : Mediator.INotification`，`OccurredOn` 为 `init`（支持 Outbox 反序列化还原） | `backend/src/RuoYi.SharedKernel/Domain/IDomainEvent.cs`、`DomainEvent.cs` |
| 根 `BeginAsync` 安装 `AggregateEventRegistry` 环境；根 `CommitAsync` 先写 Outbox 再提交，提交后调用 `DispatchAsync` | `backend/src/RuoYi.Infrastructure/Persistence/UnitOfWork/FreeSqlUnitOfWork.cs` |
| `TakeDomainEvents()` 会清空聚合事件 | `.../UnitOfWork/AggregateEventRegistry.cs` |
| 实体必须显式映射（表名/列名/主键/可空/长度），映射自检要求"可写属性数 == 列数" | `.../Persistence/EntityMappings/EntityMappings.cs` |
| DI：`AddRuoYiFreeSql` 注册 keyed 原始实例、`UnitOfWorkManager`、Scoped `IFreeSql` 代理、注册表 | `.../Persistence/FreeSqlConfigurator.cs` |
| `IUnitOfWork` 与仓储在 `AddRuoYiInfrastructure` 注册；Api 与 JobWorker 共用该装配 | `.../InfrastructureExtensions.cs`、`backend/src/RuoYi.Api/Program.cs`、`backend/workers/RuoYi.JobWorker/Program.cs` |
| 架构门禁：Persistence 命名空间禁依赖 Identity/Notifications/Serialization/ReadModels/Microsoft.AspNetCore；仓储禁注入 `IUnitOfWork`；签名禁 `IDbTransaction`/DbContext | `backend/tests/RuoYi.ArchTests/TransactionArchitectureTests.cs`、`DependencyTests.cs` |
| 测试栈：xUnit + NSubstitute + Sqlite（`System.Data.SQLite`，事务前 `SyncStructure`） | `backend/tests/RuoYi.UnitTests/*` |
| `db/outbox/` 提供 Outbox 与 Inbox 两套 MySQL DDL | `db/outbox/domain_event_outbox_mysql.sql`、`db/outbox/sys_event_inbox_mysql.sql` |

## 3. 设计决策

| 编号 | 决策 | 理由 |
|---|---|---|
| D1 | Outbox 表与业务数据同库，写入复用当前 Scoped `IFreeSql`（事务内） | 获得原子性，无需分布式事务 |
| D2 | 在根 `CommitAsync` 中 **先取事件 → 写 Outbox → 提交** | 保证"业务数据与事件记录同生共死" |
| D3 | 提交成功后立即尝试派发对应行；失败保留 `pending` 交由中继重试 | 正常路径低延迟，异常路径可恢复 |
| D4 | 中继为 `BackgroundService`，随 Infrastructure 装配在所有宿主启动（Api + JobWorker） | 单 Api 部署也能恢复；多实例经行级租约抢占降低并发重复，最终由 Inbox 去重 |
| D5 | 抢占语义：`status + next_attempt_at + locked_until/lock_owner` 条件更新 | 无需 Redis/分布式锁，跨实例安全 |
| D6 | 事件序列化存 `event_type`（AssemblyQualifiedName）+ `payload`（System.Text.Json） | 保留运行时类型；模块事件无需集中注册表 |
| D7 | `DomainEvent.OccurredOn` 改为 `{ get; init; }` | 让原发生时间随 payload 往返，重放事件时间不失真 |
| D8 | 重试退避：指数 `initial * 2^(retry-1)`，上限 `maxRetryDelay`；超过 `MaxRetryCount` 置 `dead` | 可观测、可人工补偿；不无限重试 |
| D9 | 派发/中继异常一律吞掉并记日志，不反向影响已提交业务与请求响应；立即派发与中继逐行都有超时，卡死消费者按失败退避 | 已提交业务不被消费侧拖垮，且不会阻塞整轮中继 |
| D10 | 不接入 CAP；新增表属本项目自建，`UseAutoSyncStructure(false)` 下由 `db/outbox/*.sql` 建表 | 遵循仓库既有 DbFirst 约定 |
| D11 | 消费者幂等采用 Inbox 表 `(message_id, handler_name)`，与消费副作用同事务登记 | 至少一次语义下避免重复落库 |
| D12 | 通过 Mediator `INotificationPublisher` 自动启用 Inbox（`NotificationPublisherType`），不改 Handler | Mediator 3.0.2 稳定版无通知管道行为，发布器是唯一自动拦截点 |
| D13 | 消费者内部的直接 `IPublisher.Publish` 复用外层事务与外层 Inbox，不再单独去重 | 避免同一消息内同类型嵌套事件被错误去重、嵌套回滚摧毁外层事务 |
| D14 | `IUnitOfWork.Depth` 区分是否由发布器开启根事务；嵌套跳过只关闭本层 | 防止一次重复命中导致外层业务被回滚 |
| D15 | Inbox 登记直接 INSERT，以唯一键冲突判定重复 | 规避 MySQL 可重复读快照下"冲突后再查"看不到并发已提交行 |
| D16 | Inbox 保留期取 `max(InboxRetentionDays, max(RetentionDays, DeadRetentionDays) + 7)` | 覆盖死信可人工重放窗口 |
| D17 | 纯日志/只读/自带幂等键的外部 I/O 消费者标 `[SkipInbox]`，不参与数据库事务与去重 | 外部调用不应被包进数据库事务 |
| D18 | Api 与 JobWorker 启动时检查 `IdempotentNotificationPublisher` 注册描述符，漏配直接失败 | 防止新宿主静默失去幂等 |

## 4. 数据模型

表名：`domain_event_outbox`（MySQL DDL 见第 7 节）。

| 列 | 类型 | 说明 |
|---|---|---|
| `outbox_id` | bigint PK | 雪花 ID |
| `event_type` | varchar(500) | 事件类型 AssemblyQualifiedName |
| `event_name` | varchar(200) | 短类型名（排障/统计） |
| `payload` | longtext | JSON |
| `occurred_at` | datetime(3) | 事件发生时间（UTC） |
| `created_at` | datetime(3) | 入队时间（UTC） |
| `status` | tinyint | 0=pending，1=published，2=dead |
| `retry_count` | int | 已失败次数 |
| `next_attempt_at` | bigint null | 下次可尝试时间（Unix 毫秒） |
| `last_error` | varchar(2000) null | 最近一次错误 |
| `published_at` | datetime(3) null | 成功派发时间（UTC） |
| `locked_until` | bigint null | 租约到期时间（Unix 毫秒） |
| `lock_owner` | varchar(64) null | 持有者（进程号 + GUID） |

索引：`idx_domain_event_outbox_status(status)`、`idx_domain_event_outbox_next_attempt(next_attempt_at)`、`idx_domain_event_outbox_locked(locked_until)`。

> 实现期修正：调度字段改用 **Unix 毫秒 BIGINT**。Sqlite/MySQL 驱动对 DateTime 参数的秒级截断与时区转换会让"到期"比较失效，数值比较可跨驱动稳定工作。FreeSql `TableFluent` 仅支持单列索引，故拆为三个单列索引。

实体类：`RuoYi.Infrastructure.Persistence.Outbox.DomainEventOutboxEntry`（普通类，不继承 `EntityBase`/`AuditableEntity`，避免事件集合与审计列干扰）。

### 4.2 消费者收件箱（Inbox）

表名：`sys_event_inbox`（DDL 见 `db/outbox/sys_event_inbox_mysql.sql`）。

| 列 | 类型 | 说明 |
|---|---|---|
| `message_id` | bigint PK | 发件箱行 ID（`OutboxMessageContext.CurrentMessageId`） |
| `handler_name` | varchar(300) PK | 处理器类型 `FullName` |
| `processed_at` | datetime | 处理完成时间（UTC，仅展示/清理） |

复合主键 `(message_id, handler_name)` 即去重键；与消费副作用同一事务写入，重复投递命中唯一键即跳过。
保留期在清理时按 D16 自动兜底，默认有效 37 天。

## 5. 流程

### 5.1 写路径（根事务）

```
TransactionPipelineBehavior.CommitAsync
  → FreeSqlUnitOfWork.CommitAsync（深度归零）
    → registry.TakeDomainEvents()            // 取走并清空
    → 若 events > 0：outbox.Enqueue(events)  // 同一 Scoped IFreeSql，事务内 INSERT
    → uow.Commit()
    → finally: uow.Dispose() + RestoreAmbient()
    → dispatcher.DispatchAsync(ids)          // 提交后立即派发（失败不抛出）
```

- 入队失败（序列化/DB）→ 事务回滚并抛出：业务写与事件记录保持一致。
- 回滚路径：`registry.Discard()`，不写 Outbox。
- 嵌套命令：仍只在根提交执行一次入队与派发。

### 5.2 立即派发

1. 条件 UPDATE 抢占（`status=0` 且 `next_attempt_at<=now` 且租约过期）设置 `lock_owner/locked_until`；
2. 反序列化 → `IPublisher.Publish`；
3. 幂等发布器对顶层派发的每个 Handler：事务外先查 Inbox → 未处理则开事务、INSERT 收件箱、执行 Handler、提交；命中重复直接跳过；
4. 成功：`status=1, published_at=now`，清空租约；
5. 失败：`retry_count+1`；未超限则 `next_attempt_at=now+backoff`，清空租约；超限置 `status=2`。

超时：立即派发受 `ImmediateDispatchTimeoutSeconds`（默认 30）约束；中继逐行受 `RowDispatchTimeoutSeconds`（默认 60）约束。超时按失败退避，状态回写不受取消影响。租约实际取 `max(LeaseSeconds, RowDispatchTimeoutSeconds + 30)`，避免消费者仍在执行时租约先到期。

### 5.3 中继

`DomainEventOutboxRelay : BackgroundService`，每 `PollIntervalSeconds`：

1. 创建 DI 作用域，解析 `DomainEventOutboxDispatcher`；
2. 刷新 `ruoyi.outbox.pending` 并查询 `status=0` 且到期且租约过期的前 `BatchSize` 行；
3. 逐行执行 5.2 的抢占 + 派发 + 落状态（逐行超时，卡死不阻塞整轮）；
4. 先派发、后清理：按 `CleanupIntervalMinutes` 分批清理过期已发布/死信/收件箱行；
5. 任何异常记录日志后继续下一轮；`RelayEnabled=false` 时积压指标归零并记录一条"未启用"后退出。

## 6. 代码改动清单

### 6.1 新增

| 文件 | 内容 |
|---|---|
| `backend/src/RuoYi.Infrastructure/Persistence/Outbox/DomainEventOutboxEntry.cs` | 实体 + 状态常量 |
| `backend/src/RuoYi.Infrastructure/Persistence/Outbox/DomainEventOutboxOptions.cs` | `RelayEnabled/PollIntervalSeconds/BatchSize/MaxRetryCount/LeaseSeconds/InitialRetryDelaySeconds/MaxRetryDelaySeconds/RetentionDays/DeadRetentionDays/InboxRetentionDays/CleanupIntervalMinutes/CleanupBatchSize/ImmediateDispatchTimeoutSeconds/RowDispatchTimeoutSeconds` |
| `backend/src/RuoYi.Infrastructure/Persistence/Outbox/DomainEventOutboxSerializer.cs` | 序列化 + 类型解析（`Type.GetType` → 已加载程序集扫描） |
| `backend/src/RuoYi.Infrastructure/Persistence/Outbox/DomainEventOutboxWriter.cs` | `long[] Enqueue(IReadOnlyList<IDomainEvent>)`（同步，供非 async 的 `CommitAsync` 调用） |
| `backend/src/RuoYi.Infrastructure/Persistence/Outbox/DomainEventOutboxDispatcher.cs` | 抢占 / 派发 / 标记 / 重试 / 死信 |
| `backend/src/RuoYi.Infrastructure/Persistence/Outbox/DomainEventOutboxRelay.cs` | `BackgroundService`（派发 → 清理） |
| `backend/src/RuoYi.Infrastructure/Persistence/Outbox/OutboxMessageContext.cs` | AsyncLocal：消息 ID + `IsInsideConsumer` |
| `backend/src/RuoYi.Infrastructure/Persistence/Inbox/EventInboxEntry.cs` / `EventInbox.cs` | 收件箱实体与服务（快速判断 + 唯一键登记） |
| `backend/src/RuoYi.Infrastructure/Persistence/Inbox/IdempotentNotificationPublisher.cs` | Mediator 发布器：顶层逐 Handler 幂等包装 |
| `backend/src/RuoYi.Infrastructure/Persistence/Inbox/SkipInboxAttribute.cs` | 消费者豁免标记 |
| `backend/src/RuoYi.Infrastructure/Persistence/EntityMappings/EntityMappings.Outbox.cs` / `EntityMappings.Inbox.cs` | 两表显式映射，供自检 |
| `db/outbox/domain_event_outbox_mysql.sql` / `sys_event_inbox_mysql.sql` | MySQL 建表 DDL（含索引） |
| `backend/tests/RuoYi.UnitTests/DomainEventOutboxTests.cs` | 派发成功 / 失败重试 / 退避 / 死信 / 抢占互斥 / 未知名类型 / 清理与保留期 |
| `backend/tests/RuoYi.UnitTests/EventInboxTests.cs` | 重复投递去重 / 无环境值放行 / 失败回滚 / 嵌套发布 / SkipInbox |

### 6.2 修改

| 文件 | 改动 |
|---|---|
| `backend/src/RuoYi.Infrastructure/Persistence/UnitOfWork/FreeSqlUnitOfWork.cs` | 注入 `AggregateEventRegistry` + `DomainEventOutboxWriter` + `DomainEventOutboxDispatcher`；根提交先入队再提交，提交后立即派发；入队/提交失败时回滚；删除 `PublishAsync` |
| `backend/src/RuoYi.Infrastructure/Persistence/UnitOfWork/AggregateEventMetrics.cs` | 新增 outbox_enqueued / outbox_published / outbox_failed / outbox_dead / outbox_pending / consumer_skipped 指标 |
| `backend/src/RuoYi.Infrastructure/Persistence/FreeSqlConfigurator.cs` | 注册 `DomainEventOutboxWriter`/`DomainEventOutboxDispatcher`/`EventInbox`（Scoped）与 Options 默认值；`ConfigureEntityMappings` 调用 `ConfigureOutbox`/`ConfigureInbox` |
| `backend/src/RuoYi.Infrastructure/InfrastructureExtensions.cs` | `services.Configure<DomainEventOutboxOptions>(configuration.GetSection("Outbox"))`；`AddHostedService<DomainEventOutboxRelay>()` |
| `backend/src/RuoYi.Api.Contracts/Persistence/IUnitOfWork.cs`、`.../FreeSqlUnitOfWork.cs` | 新增 `Depth`，供发布器判断是否拥有根事务 |
| `backend/src/RuoYi.Api/Program.cs`、`backend/workers/RuoYi.JobWorker/Program.cs` | `NotificationPublisherType = IdempotentNotificationPublisher` + 启动注册自检 |
| `backend/src/RuoYi.Infrastructure/Notifications/OperLogNotificationHandler.cs`、`LoginInfoNotificationHandler.cs` | 保持普通 Handler，幂等由发布器统一接管 |
| `backend/src/RuoYi.Infrastructure/Notifications/ProcessNotificationHandler.cs` | 标记 `[SkipInbox]`（纯日志） |
| `backend/src/RuoYi.SharedKernel/Domain/DomainEvent.cs` | `OccurredOn { get; init; }`（可往返序列化） |
| `backend/tests/RuoYi.UnitTests/FreeSqlUnitOfWorkTests.cs` | 适配新构造参数；建 Outbox 表；补"提交写 Outbox 并置 published""派发失败保留 pending""回滚无 Outbox"断言 |
| `backend/tests/RuoYi.UnitTests/AggregateEventRegistryTests.cs` | 同上；测试事件类型改为可反序列化（`public`） |
| `backend/tests/RuoYi.Modules.Demo.Tests/TransactionEventDispatchTests.cs` | 夹具建 Outbox/Inbox 表；启用幂等发布器；新增"同一消息重复派发只执行一次"端到端用例 |
| `backend/tests/RuoYi.IntegrationTests/TransactionScopeTests.cs` | 夹具 `SyncStructure<DomainEventOutboxEntry>()` + `SyncStructure<EventInboxEntry>()` |
| `backend/tests/RuoYi.UnitTests/AmbientTransactionTests.cs` | 无需改代码（不产生事件）；若解析失败仅补注册由 `AddRuoYiFreeSql` 保证 |
| `docs/aggregate-event-registry-plan.md` | 新增 Outbox/Inbox 章节（写路径/中继/表结构/回滚语义/幂等），版本升 v1.2 |
| `docs/transaction-refactor-plan.md` | §3.4 与 §3.6 的"Outbox 接入前取舍"改为最终态 |

## 7. DDL（MySQL）

```sql
CREATE TABLE IF NOT EXISTS domain_event_outbox (
  outbox_id       BIGINT        NOT NULL COMMENT '雪花主键',
  event_type      VARCHAR(500)  NOT NULL COMMENT '事件类型（AssemblyQualifiedName）',
  event_name      VARCHAR(200)  NOT NULL COMMENT '事件短类型名',
  payload         LONGTEXT      NOT NULL COMMENT '事件 JSON',
  occurred_at     DATETIME(3)   NOT NULL COMMENT '事件发生时间（UTC）',
  created_at      DATETIME(3)   NOT NULL COMMENT '入队时间（UTC）',
  status          TINYINT       NOT NULL DEFAULT 0 COMMENT '0=待派发 1=已派发 2=死信',
  retry_count     INT           NOT NULL DEFAULT 0 COMMENT '已重试次数',
  next_attempt_at BIGINT        NULL COMMENT '下次可尝试时间（Unix 毫秒）',
  last_error      VARCHAR(2000) NULL COMMENT '最近错误',
  published_at    DATETIME(3)   NULL COMMENT '成功派发时间（UTC）',
  locked_until    BIGINT        NULL COMMENT '租约到期时间（Unix 毫秒）',
  lock_owner      VARCHAR(64)   NULL COMMENT '租约持有者',
  PRIMARY KEY (outbox_id),
  KEY idx_domain_event_outbox_status (status),
  KEY idx_domain_event_outbox_next_attempt (next_attempt_at),
  KEY idx_domain_event_outbox_locked (locked_until)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='领域事件发件箱';

-- 消费者收件箱（Inbox）
CREATE TABLE IF NOT EXISTS sys_event_inbox (
  message_id   BIGINT       NOT NULL COMMENT '发件箱行 ID',
  handler_name VARCHAR(300) NOT NULL COMMENT '处理器 FullName',
  processed_at DATETIME     NOT NULL COMMENT '处理完成时间（UTC）',
  PRIMARY KEY (message_id, handler_name),
  KEY idx_sys_event_inbox_processed (processed_at)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='领域事件消费者收件箱';
```

## 8. 边界与异常

1. **序列化失败**：视为编程错误，入队抛异常 → 业务回滚；不静默丢事件。
2. **类型无法解析 / 反序列化失败**（版本升级删除事件类型等）：该行直接置 `dead` 并记录 `last_error`，不无限重试。
3. **派发重复**：至少一次语义；顶层消费者由 Inbox 自动去重，`[SkipInbox]` 消费者需自带幂等键。租约只降低并发重复概率，不承诺恰好一次。
4. **嵌套发布**：消费者内部直接 `IPublisher.Publish` 复用外层事务与外层 Inbox，不单独去重；同一条消息内多次发布同类型事件会各执行一次。需要独立重试的后续事件应经聚合 + Outbox 产生新消息。
5. **时钟**：调度字段使用 `DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()`（与节点时区无关）；各节点仍需 NTP 同步。`occurred_at`/`created_at`/`published_at`/`processed_at` 统一写 UTC。
6. **表不存在**：立即派发/中继会报错并保留日志；生产必须先执行两个 DDL。测试夹具显式建表。
7. **不改变**：仓储零 `IUnitOfWork` 注入、事务管道唯一边界、`AggregateEvents.MarkSaved` 唯一登记入口。

## 9. 验证

```powershell
cd backend
dotnet build RuoYi.Net.slnx
dotnet test tests/RuoYi.ArchTests
dotnet test tests/RuoYi.UnitTests
dotnet test tests/RuoYi.Modules.Demo.Tests
dotnet test tests/RuoYi.IntegrationTests --filter "FullyQualifiedName~ApiCryptoMiddlewareTests|FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests|FullyQualifiedName~JsonPipelineTests|FullyQualifiedName~PermissionFilterTests|FullyQualifiedName~PushSseTests"
```

补充针对性用例：

```powershell
dotnet test tests/RuoYi.UnitTests --filter "FullyQualifiedName~DomainEventOutboxTests|FullyQualifiedName~EventInboxTests|FullyQualifiedName~FreeSqlUnitOfWorkTests|FullyQualifiedName~AggregateEventRegistryTests"
dotnet test tests/RuoYi.Modules.Demo.Tests --filter "FullyQualifiedName~TransactionEventDispatchTests"
```

## 10. 验收标准

1. 根提交后：业务数据与 Outbox 行同时存在；派发成功行 `status=1`。
2. 派发失败：业务数据保留、Outbox 行 `status=0` 且 `retry_count=1`、`next_attempt_at` 为未来时间。
3. 回滚：业务数据与 Outbox 行均不存在。
4. 中继可把到期 pending 行派发成功；超过 `MaxRetryCount` 置 `dead`。
5. 并发抢占：同一行不会被两个派发者同时成功派发。
6. Inbox：同一 `message_id + handler` 重复投递只执行一次；消费者内部多次嵌套发布同类型事件全部执行；Handler 失败回滚收件箱行；`[SkipInbox]` 不登记且可重复执行。
7. 嵌套重复命中不得回滚外层事务；端到端"同一发件箱消息重复派发"只产生一次副作用。
8. 清理：过期已发布/死信/收件箱行分批删除；Inbox 保留期覆盖死信重放窗口。
9. 四套门禁全绿；`TransactionEventDispatchTests` 仍通过。
10. 文档与代码一致，两个 DDL 均可直接执行。
