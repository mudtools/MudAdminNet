# AGENTS.md — RuoYi.Net backend

## Source of truth / project map

- 本目录是 Java **RuoYi-Vue-Plus → .NET 10** 重写的后端；前端在 `../frontend`。
- 架构文档（冲突时按顺序取后者的细则）：
  `../docs/dotnet10-migration-plan.md` → `../docs/layering-refactor-plan.md`（分层/读写侧）→
  **`../docs/ddd-refactor-plan.md`（领域模型/领域事件/聚合约定）**。
- 解决方案：`RuoYi.Net.slnx`（src / gateways / workers / hosts/RuoYi.AppHost / tests，含 ArchTests）。
- 现状（2026-11-17，M2 完成 system/monitor 主体）：
  - 已迁移纵向切片：Auth（登录/刷新/登出/getInfo）、Demo、system 的 **config / dict / dept / post / role / menu / user /
    notice / client / social**、monitor 的 **operlog / loginInfo / online / cache**，以及 `resource/message/box` 消息盒
    （含 getRouters、roleMenuTreeselect、authRole、角色 authUser*、个人中心 profile、强制下线/在线设备）。
  - Excel（§5.5）：`[ExcelColumn]` 映射层 + NPOI 导出/导入（`Application.Common.Ports.IExcelExporter/IExcelImporter`，
    实现见 `Infrastructure.Excel`）；已接入 user（export/importData/importTemplate）、role/post/config/dictType/dictData/
    notice/client、monitor operlog/loginInfo 共 9 个导出端点（导出复用各模块分页 Handler，含数据权限）。
  - 对象存储（已完成，未接实际端点验证）：`IOssStorageProvider` + 本地磁盘（默认/兜底）与 **S3 兼容实现**
    （AWSSDK.S3 4.x，`ServiceURL/ForcePathStyle/RequestChecksumCalculation=WHEN_REQUIRED`）；
    `IOssProviderResolver` 按 `sys_oss_config` 解析（status=Y 为默认，无配置回退 local；S3 客户端按配置指纹缓存）；
    `/resource/oss/{list,listByIds,upload,download,remove}` + `/resource/oss/config/{list,detail,add,edit,changeStatus,remove}`
    （changeStatus = 全部置 N 再把目标置 Y）+ 个人头像 `POST /system/user/profile/avatar`；
    `OSS_ID_TO_URL` 翻译已有（avatarUrl 自动点亮）；静态目录按 `Oss:RootPath/PublicBase` 映射。
  - 横切：`[RepeatSubmit]` + `RepeatSubmitMiddleware`（幂等键=路径+用户+请求体哈希，Redis SETNX，命中返回 R.Fail）；
  - 通知类：`/resource/sms/code`、`/resource/email/code`（匿名 + 60s 限流 + `captcha_codes:{account}` 2 分钟）；
    `IEmailSender`（System.Net.Mail SMTP，见 `Mail:*` 配置）、`ISmsSender`（默认日志实现，生产替换厂商 SDK）、`IRateLimiter`（Redis 计数）。
  - 代码生成 `/tool/gen`（M4，契约与源 1:1）：库表发现 `db/list`、导入 `importTable`（tables + dataName，主数据源缺省 master）、
    配置 `list`（update_time 倒序）/`getInfo`（返回 {info, rows}）/`column/{tableId}`/`edit`/`remove`、
    预览 `preview`、下载 `download/{tableId}` 与批量 `batchGenCode`（合并 zip）、同步 `synchDb/{tableId}`、数据源 `getDataNames`；
    表结构经 `IGenDbTableReader`（FreeSql DbFirst）读取，渲染由自研 `PlaceholderTemplateRenderer`（`{{}}` 取值 + each/if/unless 嵌套）
    + 14 套 DDD 全层产物模板（Domain/Contracts/Application/Infrastructure/Api/前端/SQL）实现；
    `GenCodeRenderer.ToModel` 派生列分组/主键/字典/控件开关/权限前缀/基类选择（含 del_flag → LogicalDeleteEntity）。
    `importTable`/`edit`/`getInfo` 带 `[RepeatSubmit]`；下载接口按源 `genCode` 固定 `ruoyi.zip`。
  - 调度 `/monitor/job`（P4.1/P4.2，docs §5.7，替代 SnailJob）：`Infrastructure.Scheduling` 承载 Quartz 宿主
    （`AddRuoYiScheduling`，RAMJobStore 默认 / AdoJobStore 集群按 `Scheduling:UseAdoStore` 切换）+ `RuoYiJob` 基类
    （日志/耗时/结果 + `IJobRetryPolicy` 指数退避重试，对齐 maxRetryTimes/retryInterval）+ `[JobExecutor]` 元数据与
    `JobExecutorRegistry` 扫描 + `JobSchedulerBootstrap` 引导注册（`Scheduling:Jobs` 定时 + 未配置执行器落 durable job）；
    自研语义：广播 `IBroadcastRouter`（fanout + `BroadcastSubscriptionService` 每实例接收，`broadcastDelivered` 防重入）、
    静态分片 `StaticSharding` + `IInstanceRegistry`、MapReduce `IMapReduceExecutor`。
    **9 个执行器全部迁移**（`Scheduling/Jobs`，名称与源 `@JobExecutor` 一致）：`testJobExecutor`/`testClassJobExecutor`、
    `testBroadcastJob`、`testStaticShardingJob`（jobParams="from,to" 按实例切分）、`testMapJobAnnotation`、
    `testMapReduceAnnotation1`（1..200 每 50 一片，reduce=20100）、DAG 账单流 `alipayBillTask`/`wechatBillTask`/
    `summaryBillTask`（`wfContext` JSON 经 JobDataMap 透传并回写）。
    管理端：Api 以 `Scheduling:ManageOnly=true` 只注册执行器不建触发器（执行归 JobWorker）；
    端点 `GET /monitor/job/list`、`POST /monitor/job/{trigger,pause,resume}`（权限点 `monitor:job:*`）。
    端口 `IJobScheduler`/`IJobExecutorRegistry` 定义于 `Api.Contracts.Scheduling`（控制器不依赖 Infrastructure，架构门禁）。
  - 待迁移：`/workflow/*`、`/snail-ai`、`/mcp`、`/demo/*` 剩余演示控制器、图形验证码（`/auth/code`，
    源 `captchaEnabled=false` 默认关闭）、API 加解密中间件、推送通道（SSE/WS）。
  - 审计管道（已闭环）：`[OperLog("模块")]` 标注（类级=模块标题、写操作才记录）+ `OperLogMiddleware`
    （请求参数脱敏/截断、响应限量旁路、异常与耗时）→ `OperLogEvent` → `OperLogNotificationHandler` 落库；
    登录成功/失败由 `PasswordAuthStrategy` 发 `LoginInfoEvent` 落 `sys_login_info`。
  - 已知 TODO（源码内以 `TODO(...)` 标注）：公告在线广播（推送通道）、API 加解密中间件、
    OSS 存储引擎与个人头像上传。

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
| Domain | SharedKernel、**Mediator.Abstractions**（领域事件） | 上层、Contracts、ORM、加密库、`System.Data`、**任何端口（I*Repository/I*Reader）** |
| Application | Domain、Contracts、SharedKernel、FluentValidation、Mediator.Abstractions、Options、**自有 Ports** | ORM、Redis 客户端、ASP.NET Core、Infrastructure |
| Infrastructure | Domain、Contracts、Application（读侧）、基础设施包 | MVC/Http/Builder、`RuoYi.Api` |
| Api | 全部 + ASP.NET Core | 直接使用 FreeSql |

## 领域模型约定（本仓 DDD 硬规则）

- **聚合**：类必须 `: LogicalDeleteEntity/AuditableEntity, IAggregateRoot`（`EntityBase` 提供事件收集）。
- **不变量**：只能写在领域行为/工厂里（抛 `DomainException`，表示层映射 601 警告码）。Handler 不得逐字段 `new` + 赋值装配实体。
- **行为命名**：`Create(...)` 工厂 + 业务动词（`UpdateDetails`/`Disable`/`RecordLogin`），属性 setter 仅为 ORM 映射存在。
- **领域事件**：`record XxxEvent(...) : DomainEvent`，命名必须以 `Event` 结尾，且**必须**在 `Infrastructure/Notifications` 有 `INotificationHandler`（门禁检查）。
- **派发**：仓储保存后 `IUnitOfWork.Track(aggregate)`；工作单元在**提交成功**后 `IPublisher.Publish`，回滚丢弃。派发失败只记日志（Outbox 未接入前的取舍）。
- **仓储端口**：按聚合定义在 **`Application/{Module}/Ports`**（Clean Architecture 端口/适配器；Domain 只留实体/行为），
  提供 `GetAsync/AddAsync/UpdateAsync/DeleteAsync` 的聚合语义；更新必须做乐观锁 CAS（`WHERE version = 期望值`，
  0 行 → `ConcurrencyConflictException`）。实现位于 `Infrastructure/Persistence/Repositories`，ArchTests 校验
  “Domain 无端口 + 每个端口都有基础设施实现”。工作单元 `IUnitOfWork` 同样位于 `Application/Common/Ports`
  （Domain 只保留实体/行为/领域事件）。
- **值对象**：`ValueObject` 基类已就绪；仅在出现真实不变量值（工作流节点、金额）时引入，禁止为演示造 VO。

## 持久化边界（拆分就绪）

- `Persistence/` 只能依赖 Domain、Contracts、SharedKernel 与 FreeSql；**不得**依赖 `Identity`、`Notifications`、`Serialization`、`ReadModels`、ASP.NET Core（ArchTests 强制）。
- 当前用户环境值统一走 `Contracts/Context/CurrentUserAmbient`（AsyncLocal）：认证管道写入、中间件清理、审计 AOP 只读；业务代码仍注入 `ICurrentUser`。
- 实体映射必须**显式声明**（禁止依赖命名/主键约定）：在 `Persistence/EntityMappings/EntityMappings.{模块}.cs` 中新增映射块，
  逐列写明 `Name/IsNullable/StringLength/Position`，主键显式 `IsPrimary(true).IsIdentity(false)`（雪花 ID 由应用生成），
  计算属性显式 `IsIgnore`；`ConfigureEntityMappings()` 会自检"表名/列名/主键齐全 + 列数与可写属性一致"，漏配在启动即失败。
  ArchTests 会检查"所有领域实体都已配置映射""列名为小写蛇形""忽略属性有效"。
- 拆分触发条件（命中任一即把 Persistence 平移为 `RuoYi.Persistence`）：宿主只需要存储层、出现第二种数据访问技术、
  实体 ≥25 且 Persistence ≥2000 行、≥2 个团队并行改持久化、单工程构建 >30s。平移步骤见 `docs/layering-refactor-plan.md` §11。

## 读写侧与端口

- 写：`Application/{模块}/XxxCommands.cs`，Handler 只依赖端口；写命令必须实现 `ITransactionalCommand`（只有标记的命令开事务）。
- **读写端口分离**：展示/缓存回填类读取用 `ISysXxxReader`（Application 定义、ReadModels 实现、直出 VO）；
  写仓储只做聚合加载/保存，**禁止**在仓储里实现跨聚合批量更新（如字典类型改名级联）——那类编排放在用例里，
  逐条加载聚合 → 调用领域行为 → 保存。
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
- `UseAutoSyncStructure(false)`：Schema 以 Java 侧为准；不使用 `UseNameConvert` 等隐式命名转换，表名/列名全部来自显式映射。
  新增实体必须补映射块；表名/列名与源库不一致时以映射为准（如 `SysMenu.QueryParam → query`）。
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
- `JobWorker` 已与 Api 对齐装配（Application/Infrastructure/Mediator Scoped）；Quartz 调度经 `AddRuoYiScheduling` 接线
  （JobWorker = 执行端，Api = 管理端 `ManageOnly`；生产共享 AdoJobStore 集群）。

## 新增模块清单（照抄）

```
Contracts/Dtos/{Module}/XxxVo.cs
Application/{Module}/XxxCommands.cs         # Command + Handler（写，实现 ITransactionalCommand）
Application/{Module}/XxxQueries.cs          # Query 定义（读，仅 record）
Application/{Module}/XxxValidators.cs       # FluentValidation（可选）
Domain/{Module}/Xxx.cs                       # 聚合（EntityBase + IAggregateRoot + 行为/工厂）
Domain/{Module}/XxxEvents.cs                 # 领域事件（Event 结尾）
Application/{Module}/Ports/IXxxRepository.cs # 仓储端口（聚合语义 + CAS；Domain 不放端口）
Infrastructure/Persistence/EntityMappings/EntityMappings.{Module}.cs  # 显式表/列/主键映射块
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
