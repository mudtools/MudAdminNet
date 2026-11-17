# AGENTS.md — RuoYi.Net backend

## Source of truth / project map

- 本目录是 Java **RuoYi-Vue-Plus → .NET 10** 重写的后端；前端在 `../frontend`。
- 架构文档（冲突时按顺序取后者的细则）：
  `../docs/dotnet10-migration-plan.md` → `../docs/layering-refactor-plan.md`（分层/读写侧）→
  **`../docs/ddd-refactor-plan.md`（领域模型/领域事件/聚合约定）**。
- 解决方案：`RuoYi.Net.slnx`（src / gateways / workers / hosts/RuoYi.AppHost / tests，含 ArchTests）。
- 现状：骨架 + Auth/Demo 两个纵向切片已按新规范迁移；其余 51 个 Controller 待迁移。以源码与 csproj 为准。

## Commands

```powershell
dotnet build RuoYi.Net.slnx
dotnet build src/RuoYi.Api/RuoYi.Api.csproj

# 架构门禁（必须全绿）
dotnet test tests/RuoYi.ArchTests/RuoYi.ArchTests.csproj

# 单元测试（应用层 + 领域层）
dotnet test tests/RuoYi.UnitTests/RuoYi.UnitTests.csproj

# 离线集成用例（不连库/Docker）
dotnet test tests/RuoYi.IntegrationTests/RuoYi.IntegrationTests.csproj --filter "FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests|FullyQualifiedName~JsonPipelineTests|FullyQualifiedName~PermissionFilterTests"

# 宿主
dotnet run --project src/RuoYi.Api            # http://localhost:5082，OpenAPI/Scalar 仅 Development
dotnet run --project workers/RuoYi.JobWorker
dotnet run --project gateways/RuoYi.Gateway
dotnet run --project hosts/RuoYi.AppHost
```

## 分层与依赖（ArchTests 强制）

```
Api ──► Application ──► Domain ──► SharedKernel
 │            │              ▲
 │            └──► Api.Contracts ─┘
 └──► Infrastructure ──► Domain / Api.Contracts / Application（仅 ReadModels 用 Query 定义）
```

| 层 | 允许 | 禁止 |
|---|---|---|
| SharedKernel | **仅 BCL** | 任何 `RuoYi.*`、加密/ID 生成/ORM/Web/分页工具 |
| Api.Contracts | SharedKernel、Mediator.Abstractions | 基础设施包（FreeSql/SE.Redis/ASP.NET Core/CAP/Quartz） |
| Domain | SharedKernel、**Mediator.Abstractions**（领域事件） | 上层、Contracts、ORM、加密库、`System.Data` |
| Application | Domain、Contracts、SharedKernel、FluentValidation、Mediator.Abstractions、Options | ORM、Redis 客户端、ASP.NET Core、Infrastructure |
| Infrastructure | Domain、Contracts、Application（读侧）、基础设施包 | MVC/Http/Builder、`RuoYi.Api` |
| Api | 全部 + ASP.NET Core | 直接使用 FreeSql |

## 领域模型约定（本仓 DDD 硬规则）

- **聚合**：类必须 `: LogicalDeleteEntity/AuditableEntity, IAggregateRoot`（`EntityBase` 提供事件收集）。
- **不变量**：只能写在领域行为/工厂里（抛 `DomainException`，表示层映射 601 警告码）。Handler 不得逐字段 `new` + 赋值装配实体。
- **行为命名**：`Create(...)` 工厂 + 业务动词（`UpdateDetails`/`Disable`/`RecordLogin`），属性 setter 仅为 ORM 映射存在。
- **领域事件**：`record XxxEvent(...) : DomainEvent`，命名必须以 `Event` 结尾，且**必须**在 `Infrastructure/Notifications` 有 `INotificationHandler`（门禁检查）。
- **派发**：仓储保存后 `IUnitOfWork.Track(aggregate)`；工作单元在**提交成功**后 `IPublisher.Publish`，回滚丢弃。派发失败只记日志（Outbox 未接入前的取舍）。
- **仓储端口**：按聚合定义在 Domain，提供 `GetAsync/AddAsync/UpdateAsync/DeleteAsync` 的聚合语义；更新必须做乐观锁 CAS（`WHERE version = 期望值`，0 行 → `ConcurrencyConflictException`）。
- **值对象**：`ValueObject` 基类已就绪；仅在出现真实不变量值（工作流节点、金额）时引入，禁止为演示造 VO。

## 持久化边界（拆分就绪）

- `Persistence/` 只能依赖 Domain、Contracts、SharedKernel 与 FreeSql；**不得**依赖 `Identity`、`Notifications`、`Serialization`、`ReadModels`、ASP.NET Core（ArchTests 强制）。
- 当前用户环境值统一走 `Contracts/Context/CurrentUserAmbient`（AsyncLocal）：认证管道写入、中间件清理、审计 AOP 只读；业务代码仍注入 `ICurrentUser`。
- 新模块必须声明实体映射：`Persistence/Modules/{模块}PersistenceModule.cs`（继承 `PersistenceModule`）并注册
  `services.AddPersistenceModule<XxxPersistenceModule>()`；`EntityModelMapper` 只合并模块清单，不再维护中心化实体列表。
  ArchTests 会检查"所有领域实体都已注册"。
- 拆分触发条件（命中任一即把 Persistence 平移为 `RuoYi.Persistence`）：宿主只需要存储层、出现第二种数据访问技术、
  实体 ≥25 且 Persistence ≥2000 行、≥2 个团队并行改持久化、单工程构建 >30s。平移步骤见 `docs/layering-refactor-plan.md` §11。

## 读写侧与端口

- 写：`Application/{模块}/XxxCommands.cs`，Handler 只依赖端口；写命令必须实现 `ITransactionalCommand`（只有标记的命令开事务）。
- 读：Query 定义在 `Application/{模块}/XxxQueries.cs`（仅 record），实现必须在 `Infrastructure/ReadModels/{模块}/`（可 FreeSql `ISelect`→DTO 直出）。
- Application 内不得出现 `IQueryHandler` 实现、`IFreeSql`/`ISelect<>`/`IBaseRepository<>`（含签名）。
- DTO：`Contracts/Dtos`（Vo/Bo）、`Contracts/Models`（LoginUser/RoleDto/PostDto）；Controller 不返回 Application/Infrastructure 内部类型。
- 端口：`ICacheStore`/`IDistributedLock`/`IAtomicScript`（Caching）、`ICurrentUser`/`IClientInfo`（Context）、
  `ITranslationService`（Translation）、`IPasswordVerifier`/`IDataScopeService`（Security）、`AuthOptions`（Auth）均在 Contracts。
- 分页：`PageQuery`/`PageRequest`/`OrderByItem` 在 `Contracts/Querying`；排序列由 `Infrastructure.ReadModels.OrderByMapper`
  按实体属性白名单校验，禁止把前端字符串直接当列名使用（共享内核不再有 SqlUtil）。

## 事务与数据访问

- 事务边界：`TransactionPipelineBehavior` 仅处理 `ITransactionalCommand`；登录/登出等非事务命令不占用数据库连接。
- 事务内只能通过仓储（`DbSession` 显式 `DbTransaction`）访问数据库；读模型、通知消费者走默认连接。
  FreeSql 3.5.311 的线程本地事务在 async 续体不安全，因此禁止用 `IAdo.Transaction(Action)` 包裹异步代码。
- 写操作（Update/Delete）必须叠加数据权限（`ApplyDataPermissionAsync`），不可见行等价于不存在（防 IDOR）。
- `UseAutoSyncStructure(false)`：Schema 以 Java 侧为准；新实体登记 `EntityModelMapper.Entities`，复合键登记 `CompositeKeyTables`。
- 审计字段/雪花主键/`del_flag` 由 AOP 与全局过滤器处理；`Version` 由仓储 CAS 维护。

## 响应契约

- Controller 必须**显式**返回 `R<T>`（`Task<R<T>>`/`ValueTask<R<T>>`）；`R<object?>` 用于无数据响应。禁止隐式包装。
- 异常：领域 → `DomainException`（601）；业务 → `ServiceException` 系（401/403/500）；`GlobalExceptionFilter` 处理 MVC 阶段，
  `GlobalExceptionHandler`（`IExceptionHandler` + `UseExceptionHandler`）兜住授权/中间件阶段。
- **授权过滤器内禁止抛异常**（MVC 异常过滤器不会处理），必须 `context.Result = ObjectResult(R.Fail(...))`。
- 超管判定唯一来源：`LoginUser.IsSuperAdmin`。
- 全局 JSON：camelCase、忽略 null、long→string、`yyyy-MM-dd HH:mm:ss`、`[Sensitive]` 脱敏；
  `[Translation]` 由 `TranslationResultFilter` 在写出前 await 回填（`TranslationWalker`），序列化回调内禁止访问数据库。
- `PageQuery` 默认 `PageSize = int.MaxValue`；分页返回 `PageResult<T>`（total/rows）。

## 认证与会话

- `ITokenService` 职责：签发只签名；会话由调用方在补齐 `Token/RefreshToken/ExpireTime` 后 `SaveSessionAsync`；
  refresh 记录 `refresh_token:{token}` 单次使用，`RevokeAsync` 同时清理会话与 refresh（登出唯一入口）。
- `POST /auth/refresh`：兑换 refresh → 校验会话仍有效 → 轮换 access/refresh 并吊销旧会话；会话过期要求重新登录。
- 密码：`IPasswordVerifier`（BCrypt，兼容 hutool `$2a$`）；不使用 ASP.NET Core Identity 管线（无 `UserManager`/`UserStore`）。
- JWT `OnTokenValidated` 校验 Redis 会话并写 `CurrentUserAccessor`；`CurrentUserScopeMiddleware` 在请求结束时清理。

## 事件与后台任务

- 领域事件：`Domain` 内 `IDomainEvent : INotification`，消费者在 `Infrastructure/Notifications`（`XxxEventHandler`）。
- 集成事件：`Contracts/Events`（OperLog/LoginInfo/Process），消费者同样在 `Infrastructure/Notifications`；每个事件必须有消费者。
- `LoginInfoEvent` 由登录策略发布（异常兜底）；`OperLogEvent` 待操作日志中间件迁移；`ProcessEvent` 过渡期只记日志。
- `JobWorker` 已与 Api 对齐装配（Application/Infrastructure/Mediator Scoped）；Quartz 接线随任务模块加入。

## 新增模块清单（照抄）

```
Contracts/Dtos/{Module}/XxxVo.cs
Application/{Module}/XxxCommands.cs         # Command + Handler（写，实现 ITransactionalCommand）
Application/{Module}/XxxQueries.cs          # Query 定义（读，仅 record）
Application/{Module}/XxxValidators.cs       # FluentValidation（可选）
Domain/{Module}/Xxx.cs                       # 聚合（EntityBase + IAggregateRoot + 行为/工厂）
Domain/{Module}/XxxEvents.cs                 # 领域事件（Event 结尾）
Domain/{Module}/IXxxRepository.cs            # 仓储端口（聚合语义 + CAS）
Infrastructure/Persistence/Modules/{Module}PersistenceModule.cs   # 实体清单注册
Infrastructure/Persistence/Repositories/XxxRepository.cs
Infrastructure/ReadModels/{Module}/XxxQueryHandlers.cs
Infrastructure/Notifications/XxxEventHandler.cs   # 每个领域事件一个
Api/Controllers/XxxController.cs
```

## Conventions and tooling

- 注释、日志、用户可见错误文案用中文；file-scoped namespace、`sealed`、Command/Query 用 `sealed record`、主构造函数。
- 包版本只写在 `Directory.Packages.props`；csproj 用无版本 `<PackageReference>`。
- 版本锁定（FreeSql 3.5.311、Mediator 3.0.2、xUnit 2.9.x、System.IdentityModel.Tokens.Jwt 8.19.2）。
- 脚手架：Gateway 已接绞杀者分流；JobWorker 已装配 DI 但尚无定时任务；AppHost 为 Aspire 开发编排。
