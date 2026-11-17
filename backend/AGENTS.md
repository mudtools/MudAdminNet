# AGENTS.md — RuoYi.Net backend

## Source of truth / project map

- 本目录是 Java **RuoYi-Vue-Plus → .NET 10** 重写的后端；前端在 `../frontend`。
- 架构与契约文档：`../docs/dotnet10-migration-plan.md`（总迁移方案）、`../docs/dotnet10-milestone-plan.md`（里程碑）、
  **`../docs/layering-refactor-plan.md`（分层与读写侧硬约束，冲突时以此为准）**。代码注释用 `docs §x` 引用它们。
- 解决方案：`RuoYi.Net.slnx`，包含 `src/*`、`gateways/*`、`workers/*`、`hosts/RuoYi.AppHost`、`tests/*`（含 ArchTests）。
- 现状：骨架 + Auth/Demo 两个纵向切片已迁移；其余 51 个 Controller 待迁移。以 `Program.cs`、csproj、源码为准，不要相信过时注释。

## Commands

```powershell
# 构建（优先整解决方案；只想验证改动时构建对应工程）
dotnet build RuoYi.Net.slnx
dotnet build src/RuoYi.Api/RuoYi.Api.csproj

# 架构门禁（必须全绿，见下文"硬约束"）
dotnet test tests/RuoYi.ArchTests/RuoYi.ArchTests.csproj

# 单元测试
dotnet test tests/RuoYi.UnitTests/RuoYi.UnitTests.csproj
dotnet test tests/RuoYi.UnitTests/RuoYi.UnitTests.csproj --filter "FullyQualifiedName~ApplicationLayerTests"

# 装配/序列化冒烟（不连库、不依赖 Docker；容器级用例才需要 Docker）
dotnet test tests/RuoYi.IntegrationTests/RuoYi.IntegrationTests.csproj --filter "FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests"

# 宿主
dotnet run --project src/RuoYi.Api            # http://localhost:5082，OpenAPI/Scalar 仅 Development
dotnet run --project workers/RuoYi.JobWorker
dotnet run --project gateways/RuoYi.Gateway
dotnet run --project hosts/RuoYi.AppHost      # Aspire 编排 MySQL/Redis/RabbitMQ + api/worker/gateway
```

## 架构硬约束（违反即返工，ArchTests 会拦截）

依赖方向（唯一允许的引用方向）：

```
Api ──► Application ──► Domain ──► SharedKernel
 │            │              ▲
 │            └──► Api.Contracts ──┘
 └──► Infrastructure ──► Domain / Api.Contracts / Application（仅 ReadModels 用 Query 定义）
```

| 层 | 允许 | 禁止 |
|---|---|---|
| SharedKernel | BCL、BouncyCastle、BCrypt、Yitter | 任何 `RuoYi.*`、`System.Data`、ASP.NET Core |
| Api.Contracts | SharedKernel、Mediator.Abstractions | 任何基础设施包（FreeSql/StackExchange.Redis/ASP.NET Core/CAP/Quartz） |
| Domain | SharedKernel | 上层、Contracts、ORM、Web |
| Application | Domain、Contracts、SharedKernel、FluentValidation、Mediator.Abstractions | ORM、Redis 客户端、ASP.NET Core、Infrastructure |
| Infrastructure | Domain、Contracts、Application（读侧）、基础设施包 | ASP.NET Core MVC/Http/Builder、`RuoYi.Api` |
| Api | 全部 + ASP.NET Core | 直接用 FreeSql（查询/写入走 Command/Query） |

**读写侧归属（方案 B）**

- 写：`Application/{模块}/XxxCommands.cs`（Command + Handler），Handler 只依赖端口（`IXxxRepository` / `IUnitOfWork` / `ICurrentUser` 等）。
- 读：Query 定义在 `Application/{模块}/XxxQueries.cs`（**仅 record**），实现必须在 `Infrastructure/ReadModels/{模块}/`（可 FreeSql `ISelect`→DTO 直出）。
- **Application 内不得出现任何 `IQueryHandler<,>` 实现**、不得出现 `IFreeSql`/`ISelect<>`/`IBaseRepository<>`（含方法签名）。
- DTO 一律在 `Contracts/Dtos`（Vo/Bo）与 `Contracts/Models`（LoginUser/RoleDto/PostDto）；Controller 不得返回 Application/Infrastructure 的内部类型。

**端口与实现**

- 缓存/锁/Lua → `ICacheStore` / `IDistributedLock` / `IAtomicScript`（`Contracts/Caching`），实现 `Infrastructure.Caching.RedisService`；禁止把 `IDatabase`/`RedisKey` 暴露到契约层。
- 当前用户 → 注入 `ICurrentUser`（`Contracts/Context`），实现 `Infrastructure.Identity.CurrentUserAccessor`；静态入口只允许认证管道与 FreeSql 审计 AOP 使用。
- 请求来源（IP/浏览器/OS）→ `IClientInfo`，实现位于 `Api/Context`；基础设施不得读取 `HttpContext`。
- 仓储端口按聚合定义在 Domain（如 `ITestDemoRepository`），实现位于 `Infrastructure/Persistence/Repositories`；**禁止泛型仓储**。
- 事务：`IUnitOfWork`（Domain）由 `TransactionPipelineBehavior` 包裹 Command；实现 `FreeSqlUnitOfWork` + `DbSession` 显式传递 `DbTransaction`（FreeSql 线程本地事务在 async 续体不安全）。

**表示层归位**

- MVC 过滤器、请求中间件、JWT 事件装配、JSON 管线（大数/日期/脱敏）、异步翻译过滤器全部在 `Api`；`Infrastructure` 只提供后端适配。
- JSON 管线：`RuoYiJsonOptions`（camelCase、忽略 null、long→string、`yyyy-MM-dd HH:mm:ss`、`[Sensitive]` 脱敏）。
- `[Translation]` 回填由 `TranslationResultFilter` 在写出前 **await** 完成（`TranslationWalker`），序列化回调里不得再同步等待数据库。

**响应契约（D7）**

- Controller 动作必须**显式**返回 `R<T>`（含 `Task<R<T>>`/`ValueTask<R<T>>`），如 `R.Ok(await mediator.Send(...))`。
- 禁止恢复隐式包装过滤器：OpenAPI 必须与真实响应体一致。
- 异常统一抛 `ServiceException`/`NotLoginException`/`NotPermissionException`/`NotRoleException`，`GlobalExceptionFilter` 转 `R` 错误体（HTTP 200，401 额外回写状态码）。
- 超管判定唯一来源：`LoginUser.IsSuperAdmin`（用户ID / roleName=`superadmin` / `*:*:*` 三条件）；禁止在调用点硬编码用户 ID。

## 事件（Mediator Notification）

- 契约在 `Contracts/Events`；消费者在 `Infrastructure/Notifications`，每个事件必须有 Handler（否则编译期 MSG0005 告警）。
- `LoginInfoEvent`：由 `PasswordAuthStrategy` 发布（成功/失败），Handler 落 `sys_login_info`；发布方必须兜底异常，日志失败不影响登录。
- `OperLogEvent`：Handler 落 `sys_oper_log`，由操作日志中间件在响应完成后发布（中间件尚未迁移）。
- `ProcessEvent`：工作流未迁移，Handler 仅记录结构化日志；工作流落地后替换为流程状态回写。

## 装配与管道

- `Program.cs` 顺序：`AddControllers`（注册异常/权限/翻译过滤器）→ `AddRuoYiApplication` → `AddMediator(Scoped)` → `AddRuoYiInfrastructure` → `AddRuoYiAuthentication` → `AddRuoYiJson` → `AddHttpContextAccessor` + `IClientInfo`。
- Mediator 必须 **Scoped**（默认 Singleton 会捕获 Scoped 的 FreeSql/仓储/上下文）；`Mediator.SourceGenerator` 只装宿主，其他工程只引 `Mediator.Abstractions`。
- 管道顺序：`UseAuthentication` → `UseAuthorization` → `UseRuoYiCurrentUserScope`（清理 AsyncLocal 上下文）。
- `JwtBearerEvents.OnTokenValidated` 校验 Redis 会话（踢人/登出即时失效）并写入 `CurrentUserAccessor`；不要绕过会话校验。
- HybridCache 的 L2 复用基础设施的单一 `IConnectionMultiplexer`，不要再建第二个连接。

## API 契约要点

- 统一响应 `R<T>`：`code/msg/data`，成功码 200；分页 `PageResult<T>`：`total/rows`。
- `PageQuery` 默认 `PageSize = int.MaxValue`（查全部）；新列表 Handler 必须尊重分页与排序入参。
- snake_case 字段（如 `LoginVo` 的 `access_token`/`expire_in`）依赖显式 `[JsonPropertyName]`，改 DTO 时保留。
- 权限用自定义 `[RequirePermission("system:user:list")]` / `[RequireRole(...)]`（Api/Filters），仍需 `[Authorize]` 完成认证；不要改用 ASP.NET 策略。
- 状态码常量用 `SharedKernel.Domain.HttpStatus`（含 `WARN = 601`）。

## 持久化 / FreeSql

- `UseAutoSyncStructure(false)`：Java 侧 Schema 为准，本仓无迁移脚本，表/列 snake_case。
- 新实体必须登记 `EntityModelMapper.Entities`；复合主键表登记 `CompositeKeyTables`。
- 审计字段（`create_*`/`update_*`）、雪花 ID、`del_flag` 由 `AuditAop`/全局过滤器处理，Handler 不要手写。
- 逻辑删除只对 `LogicalDeleteEntity` 生效；原生 SQL 绕过全局过滤器与数据权限 —— 查询侧必须用 `ISelect` + `ApplyDataPermissionAsync`。
- 数据权限 `DataPermissionExtensions` 在 `Infrastructure/Persistence/DataPermission`（异步、依赖 `ICurrentUser` + `IDataScopeService`），禁止在 Application 里重建表达式。

## 新增模块清单（照抄，不要自创结构）

```
Contracts/Dtos/{Module}/XxxVo.cs
Application/{Module}/XxxCommands.cs         # Command + Handler（写）
Application/{Module}/XxxQueries.cs          # Query 定义（读，仅 record）
Application/{Module}/XxxValidators.cs       # FluentValidation（可选）
Domain/{Module}/Xxx.cs                       # 实体
Domain/{Module}/IXxxRepository.cs            # 仓储端口
Infrastructure/Persistence/Repositories/XxxRepository.cs
Infrastructure/ReadModels/{Module}/XxxQueryHandlers.cs
Api/Controllers/XxxController.cs
```

## Conventions and tooling

- 注释、日志、面向用户的错误文案用中文；file-scoped namespace、`sealed`、Command/Query 用 `sealed record`、Handler 用主构造函数。
- 包版本只写在 `Directory.Packages.props`（中央包管理 + 传递固定）；csproj 里只写无版本 `<PackageReference>`。
- 版本刻意锁定（FreeSql 3.5.311、Mediator 3.0.2、xUnit 2.9.x、Identity 10.0.15 等）；升级需架构门禁 + 回归后统一提升。
- `tools/Probe` 是解决方案外的 FreeSql 探针，不属于生产代码，不要删除或当范例。
- 默认配置指向本机 MySQL（`ry-vue-plus`）与 Redis；真实端点/密钥/既有 Schema 是外部前置条件。
- 脚手架现状：`Gateway` 已接入绞杀者分流（`Strangler` 配置 + `/gateway/strangler` 观测）；`JobWorker` 仅有占位计时器，Quartz 未接线。
