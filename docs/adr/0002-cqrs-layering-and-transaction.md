# ADR-0002：CQRS 分层规范与写命令默认事务

- 状态：Accepted
- 日期：2026-12-24

## 1. 消息类型复用 Mediator，不另造接口

- 直接使用 `Mediator.Abstractions` **3.0.2** 的 `ICommand`、`ICommand<TResult>`、`IQuery<TResult>`、`ICommandHandler<>`、`IQueryHandler<,>`、`INotification`、`IPipelineBehavior<,>`、`ISender`。
- L0 `MudAdmin.Cqrs` **只包含**：管道行为（`LoggingBehavior`、`ValidationBehavior`、`CompensationBehavior`、`TransactionBehavior`）、`INonTransactionalCommand` 标记接口、`ICompensatingCommand`（`CompensateAsync(CancellationToken)`）契约、程序集标记约定。**禁止定义与 `Mediator.ICommand` 平行的自定义 `ICommand`/`IQuery` 接口**。
- 所有 Command/Query record、Handler、Validator 均声明 `public`；`Directory.Build.props` 默认 `MediatorEnableSourceGenerator=false`（源生成器只在 Hosts 与测试工程开启，宿主 `AddMediator` 保持 `options.GenerateTypesAsInternal = false`）。

## 2. 命令侧（写）完整链路

固定链路（顺序不可颠倒）：

```text
Controller(Api) → ISender → Logging → Validation → Compensation(外层) → Transaction(默认内层) → CommandHandler(Application)
  → Aggregate 行为方法(Domain) → Repository 端口(Infrastructure，注入 Scoped IFreeSql 自动加入当前 UoW)
  → 保存后 AggregateEvents.MarkSaved(entity)
  → 根 UoW CommitAsync 之前：把暂存领域事件与待发布集成事件写入 Outbox 表（同一数据库事务）
  → uow.Commit() 提交数据库事务
  → 提交后立即派发（OutboxDispatcher，使用 CancellationToken.None）→ 进程内消费者经 Inbox 幂等消费；外部订阅方经 IIntegrationEventTransport 传输（仍由 Outbox/Relay 保障）
  → 若进程在 Commit 后、立即派发前崩溃：由启用 Relay 的宿主（`Outbox:Relay:Mode=Primary|Failover`，默认 Api 为 `Primary`；Worker 可配置 `Failover`）的 `DomainEventOutboxRelay` 经租约抢占兜底重试 Pending/到期记录，Inbox 保证幂等；死信与积压指标见 ADR-0004 §2
```

约束：

- 每个用例独立目录 `Features/{UseCase}/`，单文件原则上不超过 200 行。
- Handler 只做：取聚合 → 调聚合行为 → 存仓储（`AggregateEvents.MarkSaved`）→ 必要时经端口发布集成事件；**不在 Handler 内直写业务规则，不跨 5+ 仓储做面条式编排**（跨聚合规则沉淀为领域服务或领域事件）。
- 领域事件以 `...Event` 命名，仅限上下文内部使用；集成事件实现 `IIntegrationEvent` + `Mediator.INotification`，定义在发布方 `{Context}.Contracts/IntegrationEvents/`，并以 `[EventType("context.event-name.v1")]` 声明稳定逻辑类型键（写入 Outbox 的 `EventType`，跨程序集搬家/改名不变，见 ADR-0004 §2）。
- **每个领域事件必须有消费者**（沿用 `DependencyTests` 语义）；纯日志/外部 I/O 消费者标 `[SkipInbox]` 并保证自身幂等，其余消费者一律标注 `[InboxHandler("stable.id")]`（显式稳定键，全局唯一，作为 Inbox 去重键前缀）并经 `IdempotentNotificationPublisher` + Inbox 去重。
- Handler 与业务代码**禁止直接调用 `IIntegrationEventTransport`** 绕过 Outbox；集成事件发布走 L0 发布端口，由事务内 Outbox 入队统一落库，提交后派发，外部传输同样经 Outbox Relay 租约重试保证最终一致。

## 3. 查询侧（读）：Query 与 Handler 在 Application，FreeSql 实现在 Infrastructure

```text
Query(record，Application/Features/{UseCase}/)
  → QueryHandler(Application，注入 I{UseCase}Reader，不引用 FreeSql)
      → I{UseCase}Reader 端口接口（定义于 Application/Features/{UseCase}/ 或 Application/Ports）
          → {UseCase}Reader 实现（定义于 {Context}.Infrastructure/Persistence/Queries/，使用 Scoped IFreeSql）
  → 只读 DTO 返回
```

- **Query record 与 `QueryHandler` 必须同处 `Application`**（`QueryHandler` 不在 `Infrastructure`，也不放在 `Persistence.FreeSql` 共享引擎中）；`QueryHandler` 注入读端口 `I{UseCase}Reader`。
- **FreeSql 读实现 `{UseCase}Reader` 放在本上下文 `Infrastructure/Persistence/Queries/`**，读实现与 Query 同上下文但严格处于 Infrastructure 层。读实现使用 L3 注入的 **Scoped `IFreeSql`**：在当前命令 UoW 内执行查询时自动复用同一连接与事务（保证 read-your-own-writes），在事务外使用只读查询路径。
- 读侧 DTO 与查询参数只用纯 C# 类型；**禁止把 `ISelect<T>`、`IFreeSql`、FreeSql `Expression` 查询对象作为端口参数或返回值泄漏到 Application/Domain**。`Expression<Func<T, bool>>` 规范属性过滤谓词可在仓储端口签名中使用，但跨上下文禁止传表达式。
- Dapper / 原生 SQL 逃生舱：只允许封装在 `Infrastructure/Persistence/Queries/` 的读端口实现内部；读实现类由 **Roslyn 语义门禁**约束——① 源码禁止引用 `IAdo`、禁止调用 `IFreeSql.Insert/Update/Delete/ExecuteNonQuery/ExecuteAffrows` 等写 API，Dapper 仅允许 `QueryAsync/QueryFirstOrDefaultAsync` 等只读方法；② 字符串字面量 SQL 仅允许以 `SELECT`/`WITH` 开头，出现 `INSERT`/`UPDATE`/`DELETE`/`MERGE`/`DROP`/`ALTER`/`TRUNCATE` 即红（附负向夹具，见 ADR-0005 §4.5 #10）。
- 继续规避 FreeSql 已知陷阱：禁止把外部 `ISelect<T>` 或跨查询 `Expression<Func<T,bool>>` 嵌入另一个查询的 `Any()`（别名绑定会静默返回空集），必须在同一 lambda 内联重建子查询。

## 4. 事务模型：写命令默认事务 + 显式白名单退出

- `TransactionBehavior<TCommand, TResponse>`：**所有未实现 `INonTransactionalCommand` 的 `ICommand` 默认开启 UoW 事务**（传播级别 `Required`：`BeginAsync` → `next` → 根 `CommitAsync`；异常 → `RollbackAsync` 后原样抛出）。删除「必须实现 `ITransactionalCommand` 才有事务」的旧规则。
- 过渡兼容：迁移期 `ITransactionalCommand` 保留为 `[Obsolete]` 空标记，管道行为**同时识别默认事务与旧标记但只开一次根事务**；Phase 3 统一删除 `ITransactionalCommand` 接口与全部引用，并由 ArchTest 禁止其残留。**该过渡方案已被 ADR-0008 §10.1 终态决策覆盖**：项目未发布、无需兼容老数据，1.0 试点按二态纪律直接删除 `ITransactionalCommand` 与 `[Obsolete]` 标记，不留双写/双识别窗口。
- `IQuery` **永不开启新事务**：有活动 UoW 时经 Scoped `IFreeSql` 复用当前连接/事务；无活动 UoW 时直接只读查询。
- **命令事务画像清单（Phase 1 必交）**：`backend/tests/MudAdmin.Architecture.Tests/CommandTransactionInventory.json` 登记全部命令 Handler 的画像分类：`Transactional`（仅数据库写，默认事务）/ `PureMemory` / `ExternalIo`（外部副作用、长耗时 I/O、流式输出）/ `PerItemTransaction`（批量编排逐项独立事务，见 ADR-0008 §10.9）；清单由源码扫描 + 人工评审生成并随迁移更新。`ExternalIo` 一律为 `INonTransactionalCommand`。
- `INonTransactionalCommand` 白名单原设计分两类，必须逐条登记原因、责任人与模块，`TransactionArchitectureTests` 断言接口实现集合与白名单集合**精确相等**（多一个少一个都红）；ADR-0008 §10.9 实施中扩展出第三类 `PerItemTransaction`，登记粒度不变：
  1. **`PureMemory`（纯内存计算/无数据库写入）**：白名单只减不增；新增须先证明无状态落库。
  2. **`ExternalIo`（外部副作用或长耗时 I/O 编排）**：允许新增，但必须登记原因/责任人，并满足「CAS 状态机 + 补偿」模式（如 `ConfirmAiToolActionCommand` 的 `TryConfirmAsync` + 外部执行器 + 失败 `RevertToPendingAsync`）；本类白名单基线 `ExternalIoWhitelistBaseline` 写入清单 JSON，新增条目在 PR 中显式审阅（基线随新增同步 +1 并留痕，不允许无登记增长）。流式 AI 对话、AgentRun、远程抓取、通知发送在基线清单中逐条归类，禁止走默认事务跨外部调用持有连接与锁。

## 5. 行为链与补偿顺序（固定，不允许"按需微调"）

`AddMediator` 的行为注册顺序固定为：

```text
LoggingBehavior → ValidationBehavior → CompensationBehavior → TransactionBehavior → Handler
```

- **Compensation 在 Transaction 外层包裹**：`CompensationBehavior` 先进入，`TransactionBehavior` 在其内部开启事务并在异常时**先完成回滚**，随后异常抛到 `CompensationBehavior` 的 `catch` 块，补偿逻辑在**事务已回滚之后**执行。
- 补偿调用使用 `CompensateAsync(CancellationToken.None)`，不受原请求取消令牌影响；补偿自身失败记录 Error 日志（`[LoggerMessage]` 源生成），**绝不吞掉或替换原始业务异常**，随后重新抛出原异常。
- 补偿适用范围：默认事务命令（回滚后仍需补偿外部副作用）与 `INonTransactionalCommand` 中实现 `ICompensatingCommand` 的命令均支持。保留并迁移 1.0 `TransactionPipelineBehaviorTests` 的语义断言。

## 6. UoW 根事务与 rollback-only 语义（Phase 1 在 L1 引擎落地）

**核心语义：内层回滚不得立即物理回滚并恢复无事务环境，根事务必须保留到根终结时统一回滚，避免外层后续 SQL 自动提交泄漏**：

- 新增 L0 异常类型 `TransactionAbortedException : Exception`，定义在 `MudAdmin.Persistence.Abstractions`（`InnerException` 为首次记录的业务根因异常）；L0 `IUnitOfWork` 保留 `BeginAsync/CommitAsync/RollbackAsync` 并暴露 `int Depth` 与 `bool IsRollbackOnly` 只读属性（供引擎与读侧判断）。
- 状态字段：`_rootUow`、`_depth`（同一 Scoped 实例内的嵌套深度，必须保持「非 async 方法」实现以避免 `AsyncLocal` 写入被 ExecutionContext 还原）、`_rollbackOnly`、`_rootCause`（首个异常，后到的异常不覆盖）、`_ambientInstalled`。
- `BeginAsync`：`_depth == 0` 时安装 `AggregateEventRegistry` 环境并 `uowManager.Begin(Propagation.Required)`；`_depth++`；若当前已 `_rollbackOnly`，允许入栈但**不得清空 `_rollbackOnly`/`_rootCause`**（后续 SQL 继续落在将被回滚的同一根事务内）。
- `RollbackAsync`（异常路径）：
  - 若 `_depth > 1`：仅 `_depth--`，置 `_rollbackOnly = true` 并记录首次 `_rootCause`（如有），**不得回滚/Dispose 根事务、不得恢复/清空环境槽**；把命令异常原样向上抛出（由外层 `TransactionBehavior` 继续传递）。
  - 若 `_depth == 1`（根作用域回滚）或已无外层作用域：`_depth = 0`，物理 `_rootUow.Rollback()` + Dispose + 恢复环境 + `registry.Discard()`（沿用 1.0 的日志兜底，回滚失败只记 `[LoggerMessage]` Warning 不覆盖原异常）。
- `CommitAsync`：
  - 若 `_rollbackOnly == true`：**绝不提交**。`_depth > 1` 时仅 `_depth--` 并立即抛出 `TransactionAbortedException("事务已标记为仅回滚", _rootCause)`；`_depth == 1` 时先物理回滚根事务、Dispose、恢复环境并 `registry.Discard()`（丢弃暂存事件不入 Outbox），再抛出同一 `TransactionAbortedException`（`InnerException == _rootCause`）。
  - 正常路径（`_rollbackOnly == false`）：内层仅 `_depth--`；根终结时先在**同一事务**把 `registry.TakeDomainEvents()` 写入 Outbox，再 `uow.Commit()`，Dispose、恢复环境后以 `CancellationToken.None` 派发。
- `Dispose`：若仍有根事务（含 `_rollbackOnly`）一律 `RollbackCore()` 兜底并恢复环境/丢弃事件，不依赖 `UnitOfWorkManager.Dispose` 的自动提交顺序。
- **并发模型（同一 DI Scope 内串行使用 UoW）**：`_rollbackOnly`、`_rootCause`、`_depth` 属于 Scoped UoW 实例自身字段；UoW 持有 `AsyncLocal<Guid> _activeFlow` 标识当前占用该作用域的逻辑流，`BeginAsync` 若检测到同一 Scoped 实例同时被另一并发逻辑流占用（`Task.WhenAll(ISender.Send(...), ISender.Send(...))` 共享同一 Scope），立即抛出 L0 `ConcurrentUowUsageException` 并记录 Error 日志，绝不产生字段竞态或静默串事务。需要并行的编排必须为每个并行分支 `IServiceScopeFactory.CreateAsyncScope()` 解析独立 Scope/UoW；不同 Scope 的 UoW 经 `AsyncLocal` 互不串扰。另提供 `IFreeSql.Ado`/`CodeFirst` 穿透限制：Scoped 代理只转发数据操作与 `Ado`，`CodeFirst`/`Aop`/`GlobalFilter` 访问根实例（只读），写入配置在启动期完成。
- 语义判定：内层命令异常被外层 Handler 捕获后外层若继续走完并正常返回，`TransactionBehavior` 在外层根 `CommitAsync` 必然收到 `TransactionAbortedException`，整根事务数据（含外层失败前写入）全部回滚，**无部分提交、无自动提交泄漏**；确需部分成功场景必须拆成独立用例用新作用域（`Propagation.RequiresNew` 显式声明并登记）执行。外层不应捕获 `TransactionAbortedException` 继续业务逻辑（全局异常处理映射见 §7）。
- `AggregateEventRegistry` 的 AsyncLocal 暂存槽保持 1.0 非 async-safe 显式安装/恢复模式（防止 `ExecutionContext` 流动覆盖），根提交后清空并派发；该类型本身留在 L0 `SharedKernel.Domain`，L1 引擎只消费不复制（ADR-0004 §2）。
- DI 生命周期：`INotificationPublisher` 必须 `Scoped`（`HostCompositionGuard` 既有约束），UoW 仓储与读实现为 `Scoped`，注入同一个 Scoped `IFreeSql` 代理；上下文绝不自建 `FreeSqlBuilder` 根实例。

## 7. 异常与 HTTP 响应映射（`MudAdmin.Hosting` 的 `ExceptionResponseMapper` 唯一实现）

| 异常 | `R` 业务码 | HTTP 状态 | 文案 / 日志 |
|---|---|---|---|
| `NotLoginException` | `HttpStatus.Unauthorized` | 401 | 异常消息；不记 Error |
| `NotPermissionException` / `NotRoleException` | `HttpStatus.Forbidden` | 200（沿用 1.0） | 异常消息 |
| `DomainException`（业务领域校验） | `HttpStatus.Warn` | 200 | 异常消息，Warning 日志 |
| `ServiceException`（含 `ValidationBehavior` 转换的字段校验失败） | 自带 `Code`（默认 `Warn`） | 200 | 资源词条/已有字段错误结构不变 |
| `TransactionAbortedException` | `HttpStatus.Error` | 200 | 统一 `error.system` 文案（开发环境可含根因）；Error 日志带 `InnerException` 根因与 Path |
| `ConcurrentUowUsageException` | `HttpStatus.Error` | 200 | 统一系统错误文案；Error 日志标注"同一 Scope 并发使用 UoW"编程错误 |
| 其他未处理异常 | `HttpStatus.Error` | 200（开发环境含详情） | 统一系统错误文案；Error 日志 |

- 映射只在 `ExceptionResponseMapper` 一处定义，禁止过滤器/中间件各写一套 switch；响应体始终为 `R` 结构，字段不变。
- 新增异常类型必须同步本表与 `ExceptionResponseMapper` 单测（含 `TransactionAbortedException` 根因传递断言）。

## 门禁

- `CqrsArchitectureTests`：`Application` 程序集引用与源码均零 FreeSql；QueryHandler 只位于 `*.Application`；`Domain`/`BuildingBlocks`/`Api`/`Jobs` 零 FreeSql。
- `TransactionArchitectureTests`：禁止 `ITransactionalCommand` 残留（Phase 3 起）；`INonTransactionalCommand` 类集合与带理由/分类白名单**精确相等**（多一个少一个都报错），`ExternalIo` 新增须同步基线计数；`CommandTransactionInventory.json` 覆盖全部命令 Handler；禁止 Handler 直接调用 `IIntegrationEventTransport`；补偿与事务行为注册顺序在容器解析管道描述符或顺序测试中验证；同一 Scope 并发 `ISender.Send` 抛 `ConcurrentUowUsageException` 由 `Category=Component` 并发用例守护。

## 关联

- ADR-0001（分层与目录）、ADR-0004（持久化与共享引擎）、ADR-0005（门禁与事务测试矩阵）、ADR-0007（AI 工具提案事务特例）。
