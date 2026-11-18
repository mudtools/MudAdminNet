# 领域事件 Outbox 化 规格（Spec）

- 版本：v1.0（2026-11-18）
- 状态：已落地（2026-11-18，四套门禁全绿）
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
| `IDomainEvent : Mediator.INotification`，`OccurredOn` 为只读属性 | `backend/src/RuoYi.SharedKernel/Domain/IDomainEvent.cs`、`DomainEvent.cs` |
| 根 `BeginAsync` 安装 `AggregateEventRegistry` 环境；根 `CommitAsync` 提交后取事件并 `Publish`（失败仅 `LogError`） | `backend/src/RuoYi.Infrastructure/Persistence/UnitOfWork/FreeSqlUnitOfWork.cs` |
| `TakeDomainEvents()` 会清空聚合事件 | `.../UnitOfWork/AggregateEventRegistry.cs` |
| 实体必须显式映射（表名/列名/主键/可空/长度），映射自检要求"可写属性数 == 列数" | `.../Persistence/EntityMappings/EntityMappings.cs` |
| DI：`AddRuoYiFreeSql` 注册 keyed 原始实例、`UnitOfWorkManager`、Scoped `IFreeSql` 代理、注册表 | `.../Persistence/FreeSqlConfigurator.cs` |
| `IUnitOfWork` 与仓储在 `AddRuoYiInfrastructure` 注册；Api 与 JobWorker 共用该装配 | `.../InfrastructureExtensions.cs`、`backend/src/RuoYi.Api/Program.cs`、`backend/workers/RuoYi.JobWorker/Program.cs` |
| 架构门禁：Persistence 命名空间禁依赖 Identity/Notifications/Serialization/ReadModels/Microsoft.AspNetCore；仓储禁注入 `IUnitOfWork`；签名禁 `IDbTransaction`/DbContext | `backend/tests/RuoYi.ArchTests/TransactionArchitectureTests.cs`、`DependencyTests.cs` |
| 测试栈：xUnit + NSubstitute + Sqlite（`System.Data.SQLite`，事务前 `SyncStructure`） | `backend/tests/RuoYi.UnitTests/*` |
| `db/` 目前只有 Quartz 建表脚本与菜单种子 | `db/` |

## 3. 设计决策

| 编号 | 决策 | 理由 |
|---|---|---|
| D1 | Outbox 表与业务数据同库，写入复用当前 Scoped `IFreeSql`（事务内） | 获得原子性，无需分布式事务 |
| D2 | 在根 `CommitAsync` 中 **先取事件 → 写 Outbox → 提交** | 保证"业务数据与事件记录同生共死" |
| D3 | 提交成功后立即尝试派发对应行；失败保留 `pending` 交由中继重试 | 正常路径低延迟，异常路径可恢复 |
| D4 | 中继为 `BackgroundService`，随 Infrastructure 装配在所有宿主启动（Api + JobWorker） | 单 Api 部署也能恢复；多实例经行级租约抢占，不重复派发 |
| D5 | 抢占语义：`status + next_attempt_at + locked_until/lock_owner` 条件更新 | 无需 Redis/分布式锁，跨实例安全 |
| D6 | 事件序列化存 `event_type`（AssemblyQualifiedName）+ `payload`（System.Text.Json） | 保留运行时类型；模块事件无需集中注册表 |
| D7 | `DomainEvent.OccurredOn` 改为 `{ get; init; }` | 让原发生时间随 payload 往返，重放事件时间不失真 |
| D8 | 重试退避：指数 `initial * 2^(retry-1)`，上限 `maxRetryDelay`；超过 `MaxRetryCount` 置 `dead` | 可观测、可人工补偿；不无限重试 |
| D9 | 派发/中继异常一律吞掉并记日志，不反向影响已提交业务与请求响应 | 与现有"尽力而为"语义一致，但增加了兜底 |
| D10 | 不接入 CAP；新增表属本项目自建，`UseAutoSyncStructure(false)` 下由 `db/outbox/*.sql` 建表 | 遵循仓库既有 DbFirst 约定 |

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
| `published_at` | datetime(3) null | 成功派发时间 |
| `locked_until` | bigint null | 租约到期时间（Unix 毫秒） |
| `lock_owner` | varchar(64) null | 持有者（进程号 + GUID） |

索引：`idx_domain_event_outbox_status(status)`、`idx_domain_event_outbox_next_attempt(next_attempt_at)`、`idx_domain_event_outbox_locked(locked_until)`。

> 实现期修正：调度字段改用 **Unix 毫秒 BIGINT**。Sqlite/MySQL 驱动对 DateTime 参数的秒级截断与时区转换会让"到期"比较失效，数值比较可跨驱动稳定工作。FreeSql `TableFluent` 仅支持单列索引，故拆为三个单列索引。

实体类：`RuoYi.Infrastructure.Persistence.Outbox.DomainEventOutboxEntry`（普通类，不继承 `EntityBase`/`AuditableEntity`，避免事件集合与审计列干扰）。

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
3. 成功：`status=1, published_at=now`，清空租约；
4. 失败：`retry_count+1`；未超限则 `next_attempt_at=now+backoff`，清空租约；超限置 `status=2`。

### 5.3 中继

`DomainEventOutboxRelay : BackgroundService`，每 `PollIntervalSeconds`：

1. 创建 DI 作用域，解析 `DomainEventOutboxDispatcher`；
2. 查询 `status=0` 且到期且租约过期的前 `BatchSize` 行；
3. 逐行执行 5.2 的抢占 + 派发 + 落状态；
4. 任何异常记录日志后继续下一轮；`RelayEnabled=false` 时仅记录一条"未启用"后退出。

## 6. 代码改动清单

### 6.1 新增

| 文件 | 内容 |
|---|---|
| `backend/src/RuoYi.Infrastructure/Persistence/Outbox/DomainEventOutboxEntry.cs` | 实体 + 状态常量 |
| `backend/src/RuoYi.Infrastructure/Persistence/Outbox/DomainEventOutboxOptions.cs` | `RelayEnabled/PollIntervalSeconds/BatchSize/MaxRetryCount/LeaseSeconds/InitialRetryDelaySeconds/MaxRetryDelaySeconds` |
| `backend/src/RuoYi.Infrastructure/Persistence/Outbox/DomainEventOutboxSerializer.cs` | 序列化 + 类型解析（`Type.GetType` → 已加载程序集扫描） |
| `backend/src/RuoYi.Infrastructure/Persistence/Outbox/DomainEventOutboxWriter.cs` | `long[] Enqueue(IReadOnlyList<IDomainEvent>)`（同步，供非 async 的 `CommitAsync` 调用） |
| `backend/src/RuoYi.Infrastructure/Persistence/Outbox/DomainEventOutboxDispatcher.cs` | 抢占 / 派发 / 标记 / 重试 / 死信 |
| `backend/src/RuoYi.Infrastructure/Persistence/Outbox/DomainEventOutboxRelay.cs` | `BackgroundService` |
| `backend/src/RuoYi.Infrastructure/Persistence/EntityMappings/EntityMappings.Outbox.cs` | `ConfigureOutbox` 显式映射，供自检 |
| `db/outbox/domain_event_outbox_mysql.sql` | MySQL 建表 DDL（含索引） |
| `backend/tests/RuoYi.UnitTests/DomainEventOutboxTests.cs` | 派发成功 / 失败重试 / 退避 / 死信 / 抢占互斥 / 未知名类型 |

### 6.2 修改

| 文件 | 改动 |
|---|---|
| `backend/src/RuoYi.Infrastructure/Persistence/UnitOfWork/FreeSqlUnitOfWork.cs` | 注入 `DomainEventOutboxWriter` + `DomainEventOutboxDispatcher`；根提交先入队再提交，提交后立即派发；入队/提交失败时回滚；删除 `PublishAsync` |
| `backend/src/RuoYi.Infrastructure/Persistence/UnitOfWork/AggregateEventMetrics.cs` | 新增 outbox_enqueued / outbox_published / outbox_failed 计数 |
| `backend/src/RuoYi.Infrastructure/Persistence/FreeSqlConfigurator.cs` | 注册 `DomainEventOutboxWriter`/`DomainEventOutboxDispatcher`（Scoped）与 Options 默认值；`ConfigureEntityMappings` 调用 `ConfigureOutbox` |
| `backend/src/RuoYi.Infrastructure/InfrastructureExtensions.cs` | `services.Configure<DomainEventOutboxOptions>(configuration.GetSection("Outbox"))`；`AddHostedService<DomainEventOutboxRelay>()` |
| `backend/src/RuoYi.SharedKernel/Domain/DomainEvent.cs` | `OccurredOn { get; init; }`（可往返序列化） |
| `backend/tests/RuoYi.UnitTests/FreeSqlUnitOfWorkTests.cs` | 适配新构造参数；建 Outbox 表；补"提交写 Outbox 并置 published""派发失败保留 pending""回滚无 Outbox"断言 |
| `backend/tests/RuoYi.UnitTests/AggregateEventRegistryTests.cs` | 同上；测试事件类型改为可反序列化（`public`） |
| `backend/tests/RuoYi.Modules.Demo.Tests/TransactionEventDispatchTests.cs` | 夹具 `SyncStructure<DomainEventOutboxEntry>()` |
| `backend/tests/RuoYi.IntegrationTests/TransactionScopeTests.cs` | 夹具 `SyncStructure<DomainEventOutboxEntry>()` |
| `backend/tests/RuoYi.UnitTests/AmbientTransactionTests.cs` | 无需改代码（不产生事件）；若解析失败仅补注册由 `AddRuoYiFreeSql` 保证 |
| `docs/aggregate-event-registry-plan.md` | 新增 Outbox 章节（写路径/中继/表结构/回滚语义），版本升 v1.1 |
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
  published_at    DATETIME(3)   NULL COMMENT '成功派发时间',
  locked_until    BIGINT        NULL COMMENT '租约到期时间（Unix 毫秒）',
  lock_owner      VARCHAR(64)   NULL COMMENT '租约持有者',
  PRIMARY KEY (outbox_id),
  KEY idx_domain_event_outbox_status (status),
  KEY idx_domain_event_outbox_next_attempt (next_attempt_at),
  KEY idx_domain_event_outbox_locked (locked_until)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='领域事件发件箱';
```

## 8. 边界与异常

1. **序列化失败**：视为编程错误，入队抛异常 → 业务回滚；不静默丢事件。
2. **类型无法解析 / 反序列化失败**（版本升级删除事件类型等）：该行直接置 `dead` 并记录 `last_error`，不无限重试。
3. **派发重复**：至少一次语义；消费者需保持幂等（与现有通知消费者要求一致）。租约只降低并发重复概率，不承诺恰好一次。
4. **时钟**：调度字段使用 `DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()`（与节点时区无关）；各节点仍需 NTP 同步。`occurred_at`/`created_at`/`published_at` 为展示用 datetime。
5. **表不存在**：立即派发/中继会报错并保留日志；生产必须先执行 DDL。测试夹具显式建表。
6. **不改变**：仓储零 `IUnitOfWork` 注入、事务管道唯一边界、`AggregateEvents.MarkSaved` 唯一登记入口。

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
dotnet test tests/RuoYi.UnitTests --filter "FullyQualifiedName~DomainEventOutboxTests|FullyQualifiedName~FreeSqlUnitOfWorkTests|FullyQualifiedName~AggregateEventRegistryTests"
dotnet test tests/RuoYi.Modules.Demo.Tests --filter "FullyQualifiedName~TransactionEventDispatchTests"
```

## 10. 验收标准

1. 根提交后：业务数据与 Outbox 行同时存在；派发成功行 `status=1`。
2. 派发失败：业务数据保留、Outbox 行 `status=0` 且 `retry_count=1`、`next_attempt_at` 为未来时间。
3. 回滚：业务数据与 Outbox 行均不存在。
4. 中继可把到期 pending 行派发成功；超过 `MaxRetryCount` 置 `dead`。
5. 并发抢占：同一行不会被两个派发者同时成功派发。
6. 四套门禁全绿；`TransactionEventDispatchTests` 仍通过。
7. 文档与代码一致，`db/outbox/domain_event_outbox_mysql.sql` 可直接执行。
