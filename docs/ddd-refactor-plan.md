# DDD 深化实施方案（选项 B：先补模型，再迁 51 个模块）

> **修订（2026-11-23）**：基础设施拆分已落地，文中"RuoYi.Infrastructure/xxx、类型位于 Infrastructure 目录"等路径为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Infrastructure.Abstractions / 组合根）。

- 版本：v1.0（2026-11-17）
- 关联：`docs/layering-refactor-plan.md`（分层与读写侧约束）、`docs/dotnet10-migration-plan.md` §3.2/§3.3
- 结论来源：第二轮架构审核——当前是"模块化单体 + CQRS + 事务脚本"，领域层贫血（V1）、应用服务接口下沉到 Domain（V2）、
  SharedKernel 被技术设施污染（V3）、无领域事件（V6），另有 4 个 P0 逻辑链断点。
- 本方案目标：**在迁移剩余模块前，把领域模型与领域事件链路做成可复制的样板**，并修掉会随迁移放大的 P0 缺陷。

## 1. 验收目标（Definition of Done）

1. Domain 程序集不依赖任何第三方实现库（BCrypt / BouncyCastle / IdGen / ORM / Web），只依赖 BCL 与 `Mediator.Abstractions`。
2. 至少一个聚合（`TestDemo`）走通"工厂/行为方法 → 不变量校验 → 领域事件 → 事务提交后派发 → 消费者落审计"的完整链路；
   `SysUser` 具备状态与密码相关行为方法，登录流程不再直接改字段。
3. `IDataScopeService` 移出 Domain；Domain 只保留 `DataScopeType` 枚举与扩展。
4. 4 个 P0 断点关闭：403 契约、写侧数据权限、登出/刷新会话链、事务语义（显式标记 + 覆盖一致）。
5. 乐观锁生效（并发更新第二次失败而非静默覆盖）。
6. 无死装配：Identity 直连通道、未使用包、空壳 Worker 全部处理。
7. ArchTests 增加"Domain 纯净度 / 聚合与事件约定"门禁；全部测试通过。

## 2. 领域层设计（V1 + V6）

### 2.1 新增领域原语（`RuoYi.Domain/Common`）

> 修订（2026-11-18，模块化重构）：下列原语已整体迁至 **`RuoYi.SharedKernel/Domain`**
> （命名空间 `RuoYi.SharedKernel.Domain`；`DomainException` 归 `RuoYi.SharedKernel.Exceptions`），
> 使模块实体继承原语时不必引用含系统聚合的 RuoYi.Domain。类型职责不变，见 module-refactor-plan §3 D1。
> 另：`IUnitOfWork` 已迁 `Api.Contracts/Persistence`；模块领域事件消费者放模块自身 `Notifications/`，
> 模块不直写系统审计表（Demo 消费者改写为经 IPublisher 发 Contracts `OperLogEvent`，由系统侧 Handler 落库）。

| 类型 | 作用 |
|---|---|
| `IDomainEvent : INotification` | 领域事件标记。允许 Domain 依赖 `Mediator.Abstractions`（纯抽象），换取"聚合直接 raise、无需适配器"的低成本 |
| `DomainEvent`（abstract record） | 统一携带 `OccurredOn` |
| `IHasDomainEvents` / `IAggregateRoot` | 聚合标记 + 事件收集契约 |
| `EntityBase` | 事件列表与 `Raise/Clear`；现有 `AuditableEntity` 继承它，保持既有层次不变 |
| `ValueObject` | 值对象基类（`GetEqualityComponents` + 相等性/运算符），供后续真实值对象（工作流节点、金额）落地 |

> 值对象不为了演示而造：现有 `TestDemo`/`SysUser` 的字段都是标量且被 FreeSql 直接映射，强行包装成 VO 会引入映射转换器与
> DTO 双份转换。方案只提供基类，首个真实业务值（工作流）出现时落地。

### 2.2 聚合样板

- `TestDemo : LogicalDeleteEntity, IAggregateRoot`
  - 工厂 `Create(TestDemoDraft)`（校验 TestKey 长度、Version 默认值）
  - 行为 `ChangeValue(string? value)`：长度 ≤ 500；值变化时 raise `TestDemoValueChangedEvent`
  - 行为 `MarkDeleted()`：非空 ids 校验，raise `TestDemoDeletedEvent`
- `SysUser : LogicalDeleteEntity, IAggregateRoot`
  - `VerifyPassword` 移出实体（依赖哈希实现），实体只保留 `Disable()` / `Enable()` / `RecordLogin(ip, time)`，
    状态流转 raise `UserStatusChangedEvent`
  - 登录策略不再直接读/改实体字段，而是调用行为方法（规则从 Infrastructure 回到 Domain）

### 2.3 事件派发链

```
Handler → aggregate.ChangeValue() → Raise(DomainEvent)
        → repository.SaveAsync(aggregate) → AggregateEvents.MarkSaved(aggregate)
        → TransactionPipelineBehavior: Begin → next → Commit
        → FreeSqlUnitOfWork.CommitAsync(): 提交成功后 IPublisher.Publish(domainEvents) → 清空
        失败回滚：清空未提交事件，不派发
```

- `IUnitOfWork` 增加 `Track(IAggregateRoot)`；端口统一位于 `Application/Common/Ports`（Domain 不放端口），
  实现收集事件、提交后派发、回滚丢弃。
- 领域事件消费者与集成事件消费者同放 `Infrastructure/Notifications`，命名 `XxxDomainEventHandler`。
- 演示消费者：`TestDemoValueChangedEventHandler` 写 `sys_oper_log`（链路可查库验证）+ 结构化日志；
  后续操作日志中间件接管 HTTP 入口，本 Handler 继续服务非 HTTP 场景。

## 3. 依赖净化（V2 + V3）

| 动作 | 细节 |
|---|---|
| `IDataScopeService` 迁移 | `Domain/Shared/DataScope.cs` 只留 `DataScopeType` + `DataScopeTypeExtensions`；接口移到 `Contracts/Security/IDataScopeService.cs` |
| SharedKernel 去技术库 | `HashUtils` → `Infrastructure/Security/BcryptPasswordService`；`SnowflakeId` → `Infrastructure/Persistence`；删除 `SqlUtil`；移除 BCrypt/BouncyCastle/Yitter 包引用 |
| 分页契约上移 | `PageQuery`/`PageRequest`/`OrderByItem` → `Contracts/Querying`（分页是接口契约，不做 SQL 转义） |
| 排序安全 | 新增 `Infrastructure/ReadModels/OrderByMapper`：按实体反射校验列名（存在性 + 字符集），非法输入抛 `ServiceException("排序参数有误")`，替代 `SqlUtil` 正则 |

## 4. P0 缺陷修复

### 4.1 403 契约（授权阶段异常）

- 官方约束：**授权过滤器中抛出的异常不会被 MVC 异常过滤器处理**。现 `PermissionAuthorizationFilter` 直接 `throw`，
  导致 403 变成 500/开发异常页。
- 修复：过滤器改为 `context.Result = new ObjectResult(R<object?>.Fail(HttpStatus.FORBIDDEN, msg)) { StatusCode = 200 }`；
  另加最外层 `IExceptionHandler` + `UseExceptionHandler`，兜住中间件/路由阶段异常。

### 4.2 写侧数据权限（IDOR）

- `TestDemoRepository.UpdateAsync/DeleteAsync` 前用 `ISelect` 结合 `ApplyDataPermissionAsync` 校验目标行是否可见；
  不可见时返回"未找到"语义（`null` / 0 行），不泄露存在性。
- 写侧权限码与读侧一致（`demo:testDemo:list`），后续模块在模板中显式声明 `DataPermissionSpec`。

### 4.3 登出 / 刷新会话链

- `TokenService` 拆清职责：`IssueAsync` 只签发；会话由 `SaveSessionAsync` 在 `Token`/`ExpireTime` 补齐后写入。
- `LoginUser` 增加 `RefreshToken` 字段；登录时写 `refresh_token:{refresh}` → `RefreshTokenRecord(UserId, AccessToken, ClientId)`。
- 登出：`RevokeAsync(accessToken)` 删除会话 + 按 `LoginUser.RefreshToken` 删除 refresh 映射。
- 刷新：`POST /auth/refresh` 单次使用（读取即删除），会话仍有效时轮换 access/refresh；会话过期要求重新登录。

### 4.4 事务语义

- 新增 `ITransactionalCommand` 标记（Application/Behaviors），**只有标记的命令**才 `Begin/Commit`；
  `LoginCommand`/`LogoutCommand` 不再占用数据库连接。
- 约束：事务经管道开启、Scoped `IFreeSql` 代理自动传播；仓储/读侧 CRUD 无事务分流
  （传播规则见 transaction-refactor-plan §3.3）。

## 5. 其余 P1

| 项 | 处理 |
|---|---|
| 乐观锁 | 仓储更新改为显式 `Set` + `WHERE version = 期望值`，受影响 0 行 → `ConcurrencyConflictException`（WARN 601） |
| Identity 死装配 | 删除 `AddIdentityCore`/`UserManager`/`IUserStore`/`IPasswordHasher` 与 `SysUserStore`；新增 `IPasswordVerifier` 端口（BCrypt 实现） |
| Worker 空壳 | 补齐 `AddRuoYiApplication` + `AddMediator(Scoped)` + `AddRuoYiInfrastructure`；Quartz 随任务模块接入 |
| 未使用依赖 | 移除 Mapperly（当前无 `[Mapper]`）；HybridCache 暂保留但登记为"待翻译/字典缓存接入" |

## 6. 门禁（ArchTests 新增）

- Domain 不得依赖 `BCrypt`、`BouncyCastle`、`IdGen`、`FreeSql`、`Microsoft.AspNetCore`、`RuoYi.Api.Contracts`；
- Domain 聚合（`IAggregateRoot` 实现）必须继承 `EntityBase` 且 `Id` 属性存在；
- 领域事件（`IDomainEvent` 实现）必须位于 `RuoYi.Domain.*` 且以 `Event` 结尾；
- 每个 `IDomainEvent` 必须有 Handler（编译期 MSG0005 已覆盖）；
- 事务管道仅对 `ITransactionalCommand` 生效（反射/行为测试）；
- 保留既有分层与第三方依赖规则。

## 7. 实施顺序

1. SharedKernel 净化 + 分页契约上移（编译面最大、无行为变化）。
2. Domain 原语 + `TestDemo`/`SysUser` 聚合改造 + 事件链路。
3. P0：403、写侧数据权限、会话链、事务标记。
4. P1：乐观锁、Identity 清理、Worker 装配、死依赖清理。
5. 测试与门禁补齐、文档/AGENTS 更新、全量验证。

## 8. 实施结果（2026-11-17 完成）

| 目标 | 落地 |
|---|---|
| Domain 纯净 | 移除 BCrypt/BouncyCastle/Yitter 引用；`HashUtils`→`Infrastructure.Security.BcryptPasswordService`，`SnowflakeId`→`Infrastructure.Persistence`，删除 `SqlUtil`；Domain 仅新增 `Mediator.Abstractions`（领域事件） |
| 分页契约上移 | `PageQuery/PageRequest/OrderByItem`→`Contracts/Querying`；新增 `Infrastructure.ReadModels.OrderByMapper` 按实体属性白名单校验排序列 |
| V2 服务端口 | `IDataScopeService`→`Contracts/Security`；Domain 仅保留 `DataScopeType` |
| 聚合样板 | `TestDemo`：`Create` 工厂 + `UpdateDetails` 行为 + 长度不变量 + `TestDemoValueChangedEvent`；`SysUser`：`Disable/Enable/RecordLogin` |
| 领域事件链路 | `EntityBase` 事件收集 → 仓储 `AggregateEvents.MarkSaved` → `FreeSqlUnitOfWork` 同事务写 Outbox → 提交后派发 → `TestDemoValueChangedEventHandler` 落 `sys_oper_log`；回滚丢弃、失败由中继重试，顶层消费者经 Inbox 幂等 |
| 事务语义 | `ITransactionalCommand` 标记；Login/Logout 不再开事务；`IPublisher` 由工作单元持有 |
| 403 契约 | 权限过滤器改为返回 `R` 结果（不再 throw）；新增 `GlobalExceptionHandler`+`UseExceptionHandler` 兜底授权/中间件阶段 |
| 会话链 | `TokenService` 拆分签发/会话/refresh；`LoginUser.RefreshToken`；`RevokeAsync` 统一登出；`POST /auth/refresh` 单次兑换并轮换 |
| 乐观锁 | 仓储显式 `Set` + `WHERE version`；0 行 → `ConcurrencyConflictException`（601） |
| 写侧权限 | `TestDemoRepository` 的 Get/Update/Delete 全部叠加数据权限；删除仅影响可见行 |
| Identity 死装配 | 删除 `SysUserStore`/`BcryptPasswordHasher`/`UserManager`/`IPasswordHasher` 注册与 Identity 包；改为 `IPasswordVerifier` |
| Worker | 装配 Application/Infrastructure/Mediator（Quartz 待任务模块） |
| 门禁 | ArchTests 新增：Domain 技术库禁令、聚合基类、事件命名、事件必须有消费者（共 18 条） |

验证：`RuoYi.Net.slnx` 0 error；ArchTests 18、UnitTests 28、离线 Integration 14 全通过；
运行期冒烟 `/health` 200、OpenAPI 含 `/auth/refresh`、刷新接口对非法令牌返回统一 `R` 错误体。

## 9. 本轮不做（明确留待下一阶段）

- 操作日志中间件（`[OperLog]` 元数据采集）——事件链已具备消费者，缺 HTTP 生产者，随 `/monitor/operlog` 模块迁移；
- 契约测试（Verify/OpenAPI 快照）与 API 版本化；
- 多实例缓存失效广播（HybridCache 接入）；
- 通用仓储基类（当前按聚合手写，等 3–5 个模块后提炼，避免过早抽象）。
