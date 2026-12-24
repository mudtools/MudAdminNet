# ADR-0002：CQRS 分层规范与写命令默认事务装饰器

- 状态：Accepted（评审修订版）
- 日期：2026-12-24
- 修订：2026-12-24（按架构评审结论统一修订）

## 背景

1.0 的 CQRS 存在四类问题：

1. **读写物理割裂或越界**：部分 Query record 定义在 `Application` 而 QueryHandler 落在 `Persistence.FreeSql/ReadModels`（"方案 B"）；另一部分查询又在 Application Handler 里直接 `using FreeSql` 写 `ISelect`（如 `SysUserProfileQueryHandler`），使 Application 层直接耦合 ORM。
2. **组织混乱**：Command record 与多个 Handler 同文件堆叠（`SysUserCommands.cs` 556 行）；请求/Handler 多为"一表一套 CRUD"。
3. **事务靠人肉标记**：写命令必须手写 `: ITransactionalCommand`，漏标则事务行为静默跳过。评审实测粗口径约 300 个 Command record 中约 55 个未标 `ITransactionalCommand`（Phase 3 清理前须以 Roslyn 精确盘点）。
4. **嵌套事务存在假提交风险**：1.0 `FreeSqlUnitOfWork`（`backend/framework/MudAdmin.Persistence.FreeSql/` 下，L50-65、L118-136 附近）用 `_depth` 计数：`BeginAsync` 递增、内层 `CommitAsync` 仅递减；内层异常调 `RollbackAsync` 会把 `_depth` 置 0 并回滚根事务，而外层若捕获内层异常继续走完，根 `CommitAsync` 在 `_depth==0` 时**静默 return**，调用方误以为已提交成功（实际已回滚）；此外作用域结束未释放 UoW 时，`UnitOfWorkManager.Dispose` 存在自动提交隐患（源码注释已自承）。

## 决策

### 1. 消息类型复用 Mediator，不另造接口

- 直接使用 `Mediator.Abstractions` **3.0.2** 的 `ICommand`、`ICommand<TResult>`、`IQuery<TResult>`、`ICommandHandler<>`、`IQueryHandler<,>`、`INotification`、`IPipelineBehavior<,>`、`ISender`。
- L0 `MudAdmin.Cqrs` **只包含**：管道行为（`LoggingBehavior`、`ValidationBehavior`、`CompensationBehavior`、`TransactionBehavior`）、`INonTransactionalCommand` 标记接口、`ICompensatingCommand`（`CompensateAsync(CancellationToken)`）契约、程序集标记约定。**禁止定义与 `Mediator.ICommand` 平行的自定义 `ICommand`/`IQuery` 接口**。
- 所有 Command/Query record、Handler、Validator 均声明 `public`；`Directory.Build.props` 保持 `GenerateTypesAsInternal=false`，Mediator 源生成器包只在 Hosts 与测试工程引用。

### 2. 命令侧（写）完整链路

固定链路（顺序不可颠倒）：

```text
Controller(Api) → ISender → Logging → Validation → Compensation(外层) → Transaction(默认内层) → CommandHandler(Application)
  → Aggregate 行为方法(Domain) → Repository 端口(Infrastructure，注入 Scoped IFreeSql 自动加入当前 UoW)
  → 保存后 AggregateEvents.MarkSaved(entity)
  → 根 UoW CommitAsync 之前：把暂存领域事件与待发布集成事件写入 Outbox 表（同一数据库事务）
  → uow.Commit() 提交数据库事务
  → 提交后立即派发（OutboxDispatcher，使用 CancellationToken.None）→ 进程内消费者经 Inbox 幂等消费；外部订阅方经 IIntegrationEventTransport 传输（仍由 Outbox/Relay 保障）
  → 若进程在 Commit 后、立即派发前崩溃：由 Api 独占的 DomainEventOutboxRelay（租约抢占）兜底重试 Pending 记录，Inbox 保证幂等
```

> 修正 1.0 初稿 ADR 中错误的 `提交 → 领域事件入 Outbox` 顺序：1.0 实测 `FreeSqlUnitOfWork.cs`（L75-81）就是 `uow.Commit()` **之前**写 Outbox，L102-103 提交后异步派发且用 `CancellationToken.None`。2.0 保持这一经过验证的语义。

约束：

- 每个用例独立目录 `Features/{UseCase}/`，单文件原则上不超过 200 行。
- Handler 只做：取聚合 → 调聚合行为 → 存仓储（`AggregateEvents.MarkSaved`）→ 必要时经端口发布集成事件；**不在 Handler 内直写业务规则，不跨 5+ 仓储做面条式编排**（跨聚合规则沉淀为领域服务或领域事件）。
- 领域事件以 `...Event` 命名，仅限上下文内部使用；集成事件实现 `IIntegrationEvent` + `Mediator.INotification`，定义在发布方 `{Context}.Contracts/IntegrationEvents/`。
- **每个领域事件必须有消费者**（沿用 `DependencyTests` 语义）；纯日志/外部 I/O 消费者标 `[SkipInbox]` 并保证自身幂等，其余消费者一律经 `IdempotentNotificationPublisher` + Inbox 去重。
- Handler 与业务代码**禁止直接调用 `IIntegrationEventTransport`** 绕过 Outbox；集成事件发布走 L0 发布端口，由事务内 Outbox 入队统一落库，提交后派发，外部传输同样经 Outbox Relay 租约重试保证最终一致。

### 3. 查询侧（读）：Query 与 Handler 在 Application，FreeSql 实现在 Infrastructure

```text
Query(record，Application/Features/{UseCase}/)
  → QueryHandler(Application，注入 I{UseCase}Reader，不引用 FreeSql)
      → I{UseCase}Reader 端口接口（定义于 Application/Features/{UseCase}/ 或 Application/Ports）
          → {UseCase}Reader 实现（定义于 {Context}.Infrastructure/Persistence/Queries/，使用 Scoped IFreeSql）
  → 只读 DTO 返回
```

- **Query record 与 `QueryHandler` 必须同处 `Application`**（`QueryHandler` 不在 `Infrastructure`，也不放在 `Persistence.FreeSql` 共享引擎中，以此与 1.0"方案 B"区分）；`QueryHandler` 注入读端口 `I{UseCase}Reader`。
- **FreeSql 读实现 `{UseCase}Reader` 放在本上下文 `Infrastructure/Persistence/Queries/`**，因此读实现天然与 Query 同上下文，但严格处于 Infrastructure 层。读实现使用 L3 注入的 **Scoped `IFreeSql`**：在当前命令 UoW 内执行查询时自动复用同一连接与事务（保证 read-your-own-writes），在事务外使用只读查询路径。
- 读侧 DTO 与查询参数只用纯 C# 类型；**禁止把 `ISelect<T>`、`IFreeSql`、FreeSql `Expression` 查询对象作为端口参数或返回值泄漏到 Application/Domain**。`Expression<Func<T, bool>>` 规范属性过滤谓词可在仓储端口签名中使用，但跨上下文禁止传表达式。
- Dapper / 原生 SQL 逃生舱：只允许封装在 `Infrastructure/Persistence/Queries/` 的读端口实现内部；读实现类源码扫描禁止出现非 SELECT 写 SQL（`INSERT`/`UPDATE`/`DELETE`/`MERGE`/`DROP`/`ALTER`），使「读端口只读、禁止直写他表」可被机器门禁强制，而不只是口号。
- 继续规避 FreeSql 已知陷阱：禁止把外部 `ISelect<T>` 或跨查询 `Expression<Func<T,bool>>` 嵌入另一个查询的 `Any()`（别名绑定会静默返回空集），必须在同一 lambda 内联重建子查询。

### 4. 事务模型：写命令默认事务 + 显式白名单退出

- `TransactionBehavior<TCommand, TResponse>`：**所有未实现 `INonTransactionalCommand` 的 `ICommand` 默认开启 UoW 事务**（传播级别 `Required`：`BeginAsync` → `next` → 根 `CommitAsync`；异常 → `RollbackAsync` 后原样抛出）。删除「必须实现 `ITransactionalCommand` 才有事务」的旧规则。
- 过渡兼容：迁移期 `ITransactionalCommand` 保留为 `[Obsolete]` 空标记，管道行为**同时识别默认事务与旧标记但只开一次根事务**（不会因继承关系重复开事务）；Phase 3 统一删除 `ITransactionalCommand` 接口与全部引用，并由 ArchTest 禁止其残留。
- `IQuery` **永不开启新事务**：有活动 UoW 时经 Scoped `IFreeSql` 复用当前连接/事务；无活动 UoW 时直接只读查询。
- `INonTransactionalCommand` 允许且仅允许以下两类，并且**必须逐条登记在 ArchTest 白名单中（带原因与责任人/模块，白名单条数只减不增）**：
  1. **纯内存计算/无数据库写入的命令**（如纯预览、纯格式转换写回内存对象）。
  2. **外部副作用或长耗时 I/O 编排命令**：不应跨外部调用持有数据库锁与连接，改用 CAS 状态机 + 补偿保证一致性。典型实例：1.0 `ConfirmAiToolActionCommand`（`AiToolActionCommands.cs` L15、L49-66）故意不标事务，靠 `TryConfirmAsync` CAS 抢占 + 外部执行器 + 失败 `RevertToPendingAsync` 回退。仅写「外部只读」不足以覆盖这类写状态机命令。

### 5. 行为链与补偿顺序（固定，不允许"按需微调"）

`AddMediator` 的行为注册顺序固定为：

```text
LoggingBehavior → ValidationBehavior → CompensationBehavior → TransactionBehavior → Handler
```

- **Compensation 在 Transaction 外层包裹**：`CompensationBehavior` 先进入，`TransactionBehavior` 在其内部开启事务并在异常时**先完成回滚**，随后异常抛到 `CompensationBehavior` 的 `catch` 块，补偿逻辑在**事务已回滚之后**执行。
- 补偿调用使用 `CompensateAsync(CancellationToken.None)`，不受原请求取消令牌影响；补偿自身失败记录 Error 日志（`[LoggerMessage]` 源生成），**绝不吞掉或替换原始业务异常**，随后重新抛出原异常。
- 补偿适用范围：默认事务命令（回滚后仍需补偿外部副作用）与 `INonTransactionalCommand` 中实现 `ICompensatingCommand` 的命令均支持。保留并迁移 1.0 `TransactionPipelineBehaviorTests` 的语义断言。

### 6. UoW 根事务与 rollback-only 强制改造（Phase 1 在 L1 引擎落地）

在 L1 `Persistence.FreeSql` 的 `FreeSqlUnitOfWork` 中改造（并先用 1.0 全量测试回归）：

- 跟踪根 UoW 的 `IsRoot`、`AsyncLocal` 深度、`_rollbackOnly` 标志与 `_rootFailure` 异常记录。
- 任何内层 `ICommand` 抛出异常并触发 `RollbackAsync`：立即将根 UoW 标记为 `_rollbackOnly = true` 并记录根因，安全回滚底层根事务并复位深度计数；**不允许把深度静默清零后让外层继续假装有事务可用**。
- 此后任何层调用 `CommitAsync`（包括外层捕获内层异常后的根提交），只要 `_rollbackOnly == true` 或检测到内层异常中断导致深度不一致，**必须抛出 `TransactionAbortedException`（附原始根因 `InnerException`）**，绝不静默返回成功。
- 若内层命令异常被外层 Handler 捕获且希望继续提交，业务上属于明确设计错误（已执行的 SQL 已随回滚丢失）；确需部分成功场景必须拆成独立用例用新 UoW（新作用域/`Propagation.RequiresNew` 显式声明并登记）执行。
- Scope 结束时若仍有未 Commit/未 Dispose 的根 UoW，强制回滚而非触发 `UnitOfWorkManager.Dispose` 的自动提交。
- `AggregateEventRegistry` 的 AsyncLocal 暂存槽保持 1.0 非 async-safe 显式安装/恢复模式（防止 `ExecutionContext` 流动覆盖，见 1.0 源码注释 L54-55），根提交后清空并派发。
- DI 生命周期：`INotificationPublisher` 必须 `Scoped`（`HostCompositionGuard` 既有约束），UoW 仓储与读实现为 `Scoped`，注入同一个 Scoped `IFreeSql` 代理；上下文绝不自建 `FreeSqlBuilder` 根实例。

## 理由

- 读写物理分层清晰（Query/Handler 在 Application 可脱离数据库单测；FreeSql SQL 投影在 Infrastructure），消除方案 B 与 Application 直接摸 ORM 两种极端。
- 默认事务把"漏标即静默无事务"变为"默认有事务、退出须登记"；rollback-only 修复消除了嵌套命令下最危险的假提交。
- Compensation 外置保证补偿永远发生在数据库回滚之后，且不被请求取消打断。

## 影响

- 代价：Phase 1 需先改造 UoW 并补齐嵌套/回滚专项测试；Phase 2/2.x 各上下文首次迁移即完成读端口拆分与 `Features` 组织；Phase 3 做残留标记清理。
- 门禁：
  - `CqrsArchitectureTests`：`Application` 程序集引用与源码均零 FreeSql；QueryHandler 只位于 `*.Application`；`Domain`/`BuildingBlocks`/`Api`/`Jobs` 零 FreeSql。
  - `TransactionArchitectureTests`：禁止 `ITransactionalCommand` 残留（Phase 3 起）；`INonTransactionalCommand` 类集合与带理由白名单**精确相等**（多一个少一个都报错）；禁止 Handler 直接调用 `IIntegrationEventTransport`；补偿与事务行为注册顺序在容器解析管道描述符或顺序测试中验证。

## 关联

- ADR-0001（分层与目录）、ADR-0004（持久化与共享引擎）、ADR-0005（门禁与事务测试矩阵）、ADR-0007（AI 工具提案事务特例）。
