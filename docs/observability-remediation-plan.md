# 可观测能力修复与完善方案（observability-remediation-plan）

> 适用范围：`backend/` 操作日志 / 登录日志 / 缓存与在线监控 / 调度执行历史 / 指标追踪 / 健康检查，及 `frontend/admin` 配套页面。
> 上位约定：`backend/AGENTS.md` 分层 / CQRS / 事务 / 种子数据硬约束；冲突时以本文细则为准。
> 交付门槛：六套门禁全绿（ArchTests / ContractTests / UnitTests / Modules.Demo.Tests / Modules.Workflow.Tests / 离线 IntegrationTests），前端 `lint` + `typecheck` + `test:unit`。
> Schema 变更：仅新增 `sys_job_log` 一张表（FreeSql CodeFirst 按显式映射自动同步）；其余修复不改表结构。
> 项目未发布：无老数据兼容与过渡方案负担，全部一步到位。

## 1. 目标

1. 审计链可信：操作日志如实记录业务成败与错误原因，任何字段超长不丢整行（操作日志与登录日志同规则）；登录日志一次失败一条记录。
2. 监控面不成为攻击面：缓存监控不泄露会话凭证，清理会话必走完整撤销链（refresh + SSE 联动），高危操作仅超管。
3. 调度可回溯：任务执行历史落库可查，业务失败不再被记为成功，重试对异常同样生效。
4. 指标与追踪可用：自定义 Meter 全部被订阅，OTLP 导出按配置即插即用，日志可关联 TraceId 与用户。
5. 健康检查如实反映依赖状态：存活与就绪分离，编排探针不再恒绿。
6. 上述不变量全部有直接测试守护，堵住本次审查暴露的测试盲区。

## 2. 处置总表

| 编号 | 缺陷 | 最终规则 | 阶段 | 核心测试 |
| ---- | ---- | ---- | ---- | ---- |
| O1 | 操作日志按 HTTP 状态判成败，业务异常被过滤器转 200 后记为成功；授权过滤器拒绝路径无异常同样漏判 | 异常标记优先判定，三个错误出口统一写标记（§3.1） | P0 | OperLogMiddlewareTests 真实 MVC 管道路径 |
| O2 | 截断后 2003 字符超列宽、ErrorMsg/OperUrl/Method 不截断；登录日志 Msg/UserName 完全不截断 → 插入失败整行丢失 | 两张日志表全字段按列宽截断，共享纯件收口（§3.2） | P0 | OperLogMiddlewareTests 边界用例 + 消费者截断用例 |
| O3 | chunked 请求（ContentLength=null）不采集参数 | 有界流式读取（§3.3） | P1 | OperLogMiddlewareTests chunked 用例 |
| O4 | 日志消费者未标 `[SkipInbox]`，每条日志多一次收件箱事务 | 纯日志消费者豁免 Inbox（§3.4） | P0 | 既有 Inbox 用例回归 |
| O5 | `[OperLog].ExcludeParamNames` 声明后从未被消费（死功能） | 中间件实现参数排除（§3.5） | P1 | OperLogMiddlewareTests 排除用例 |
| L1 | Email/Sms/注册验证码失败双写日志且用户名字段不一致 | 仅外层 catch 发布一次（§4.1） | P0 | AuthStrategyLoginInfoTests |
| L2 | Social/Xcx 成功日志 UserName 填 source/appid，定位不到账号 | 成功日志用真实用户名（§4.2） | P1 | AuthStrategyLoginInfoTests |
| L3 | 策略内 `DateTime.UtcNow`/`DateTimeOffset.UtcNow` 违反时钟约定 | 注入 `TimeProvider`（§4.3） | P1 | 同上（FakeTimeProvider 断言） |
| C1 | 缓存监控泄露 JWT / 含 RefreshToken 的会话 JSON | `login_tokens` 仅超管可见可操作（§5.1） | P0 | CacheAdminTests 超管门控 |
| C2 | 清会话键不清 refresh、不广播，refresh 可复活会话；会话过期后 Revoke 清不到 refresh | 会话清理统一走撤销链 + 反向索引（§5.2） | P0 | TokenServiceTests / UserSessionManagerTests |
| C3 | `clearCacheAll` 是 FLUSHDB，同库全灭且无超管校验 | 仅清目录内键 + 超管门控（§5.3） | P0 | CacheAdminTests |
| C4 | ForceLogout/RemoveSelf 不广播 `session-revoked`，SSE 残留 | 改经 `IUserSessionManager` 撤销（§5.4） | P0 | SysClientMonitorTests + PushSseTests |
| C5 | RemoveSelf 在 UserId=null 时跳过归属校验 | fail-closed 拒绝（§5.4） | P0 | SysClientMonitorTests |
| C6 | 在线列表 SCAN 无上限、逐键无界并发 | 枚举上限 + 并发节流（§5.5） | P1 | OnlineUserReaderTests |
| J1 | `sys_job_log` 整体缺失，执行历史只在文本日志 | 执行历史落库 + 查询端点 + 页面（§6.1） | P1 | RuoYiJobTests / JobLogQueryTests + 契约基线 |
| J2 | 业务失败（IsSuccess=false）记 Information 且不抛异常，Quartz 视为成功；重试策略不覆盖异常 | 失败记 Error 并抛出；重试覆盖异常（§6.2） | P0 | RuoYiJobTests / SchedulingTests |
| J3 | JobWorker 无 Serilog 文件日志，重启丢历史；模板心跳噪音 | 日志装配对齐 Api，移除模板心跳（§6.3） | P0 | JobWorkerDiSmokeTests（启动标记同步更新） |
| J4 | 无 misfire 策略与监听，错过触发无痕迹 | 显式 misfire 策略 + 触发监听落痕（§6.4） | P1 | SchedulingTests misfire 用例 |
| M1 | Meter `RuoYi.Persistence` 未被订阅，Outbox 指标不可见 | 自定义 Meter 全量订阅 + 门禁（§7.1） | P0 | ObservabilityTests MeterListener |
| M2 | 无 OTLP 导出器，Aspire Dashboard 收不到 trace/metrics | 配置化 OTLP 导出（§7.2） | P1 | ObservabilityTests |
| M3 | 请求日志无 TraceId/用户，日志与 trace 无法关联；Program.cs 注释虚报能力 | TraceId 增强器 + 请求日志诊断上下文（§7.3） | P1 | Serilog 增强用例 |
| M4 | `/health` 恒绿，不探依赖；编排探针失真 | 存活/就绪分离 + 依赖探针（§7.4） | P1 | HealthCheckTests |
| M5 | Gateway 零 OTel 埋点、无独立 error 日志 | 薄宿主内联装配对齐 Api 语义（§7.5） | P2 | 构建 + DiSmoke 回归 |

## 3. 操作日志链（O1–O5）

### 3.1 O1 成败判定：异常标记优先

源端 LogAspect 在 `@RestControllerAdvice` 之前捕获异常，故"抛异常即失败"。.NET 侧 `GlobalExceptionFilter`（MVC 内）与 `GlobalExceptionHandler`（中间件兜底）先把异常转成 HTTP 200 + `R.code`，中间件只看 StatusCode 必然失真；此外 `PermissionAuthorizationFilter` 按约定不抛异常、直接 `ObjectResult(R.Fail(403))` 短路，同样绕过状态码判定。最终规则：

- `RuoYi.SharedKernel/Constants` 新增纯 BCL 常量类 `OperLogConstants`（与 `TokenConstants` 同目录同范式）：`ErrorItemKey = "RuoYi.OperLog.Error"`（`HttpContext.Items` 键，不引入框架依赖）。
- 三个错误出口在写出错误体前统一写入 `HttpContext.Items[OperLogConstants.ErrorItemKey] = message`：
  - `GlobalExceptionFilter.OnException`（401/403/601/500 一律写）；顺带补齐 `NotRoleException → 403` 分支，与 `GlobalExceptionHandler` 的异常覆盖面完全一致（现状缺该分支落 500）。
  - `GlobalExceptionHandler.TryHandleAsync`（同上）。
  - `PermissionAuthorizationFilter` 拒绝路径（写 403 消息）。
- `OperLogMiddleware` 判定顺序：`Items` 标记存在 → `status=1`、`errorMsg=标记值`；否则 `StatusCode >= 400` → `status=1`；否则 `status=0`。中间件自身 catch 到的异常路径保持现状（标记不存在时兜底）。
- 语义边界与源端一致：Controller 正常返回 `R.Fail`（未抛异常）仍记成功、响应体留痕；FluentValidation 失败经 `ValidationBehavior` 抛 `ServiceException`，自然落入标记路径。
- 不解析响应体 JSON 判 code：`IsSaveResponseData=false` 时响应体不采集，且解析引入序列化耦合；标记方案零额外开销。

### 3.2 O2 字段截断：两张日志表全字段按列宽收口

列宽事实源为 `EntityMappings.System.cs` 的 `sys_oper_log` 与 `sys_login_info` 映射。现状：中间件 `Truncate` 取前 2000 字符再加 `"..."` 得 2003 超列宽，且仅 OperParam/JsonResult 走截断；ErrorMsg/OperUrl/Method 与登录日志全部字段完全不截断，超长即插入失败整行丢失。最终规则：

- `RuoYi.SharedKernel` 新增纯 BCL 静态助手（如 `LogFieldTruncator.Truncate(text, max)`）：超长取前 `max-3` 字符 + `"..."`，总长恒 ≤ max；中间件与两个日志消费者共用，杜绝三处复制。
- 中间件侧：OperParam/JsonResult/ErrorMsg 按 2000、OperUrl 按 255、Method 按 200 截断；脱敏（密码掩码）在截断之前执行，掩码替换后再计长。
- 消费者侧对事件全字段按列宽防御（覆盖非中间件来源）：
  - `sys_oper_log`：title 50 / method 200 / request_method 10 / oper_name 50 / dept_name 50 / client_key 64 / device_type 32 / browser 50 / os 50 / oper_url 255 / oper_ip 128 / oper_location 255 / oper_param 2000 / json_result 2000 / error_msg 2000。
  - `sys_login_info`：user_name 50 / client_key 64 / device_type 32 / ipaddr 128 / login_location 255 / browser 50 / os 50 / status 1 / msg 255。

### 3.3 O3 chunked 请求体采集

对齐 XSS 分块修复的既有做法（`XssMiddleware` 有界读取）：`ContentLength` 为 null 不再直接跳过，改为 `EnableBuffering` 后有界读取至 `MaxRequestBufferBytes`（8192），读满即止并重置 `Position=0`；multipart 仍跳过。超限报文记前 8192 字节（截断后入库），不再整段放弃。

### 3.4 O4 纯日志消费者豁免 Inbox

`OperLogNotificationHandler` / `LoginInfoNotificationHandler` 标注 `[SkipInbox]`：重复投递仅多一行日志、无业务副作用，符合 `backend/AGENTS.md`"纯日志消费者标 `[SkipInbox]` 并自行保证幂等"的约定，省去每条日志一次收件箱事务与去重行膨胀。原 `ProcessNotificationHandler` 占位消费者已随 `IBusinessStatusSink` 业务回写端口落地移除。

### 3.5 O5 ExcludeParamNames 落地

`[OperLog].ExcludeParamNames`（逗号分隔参数名）现状声明后从未被消费。最终规则：中间件采集请求体后，若标注了排除名且请求体为 JSON 对象，用 `JsonNode` 解析并移除命中的顶层属性后再序列化入库；非 JSON 请求体（表单等）按既有脱敏规则处理、不做排除（与源端仅对 JSON 参数生效的语义一致）；解析失败仅记日志、按原文采集。

## 4. 登录日志链（L1–L3）

### 4.1 L1 一次失败一条记录

外层统一 catch 位于各策略自身的 `LoginAsync`（Email/Sms 内层验证码失败先发布一次、外层 catch 再发布一次，且内层 UserName 填真实账号、外层填邮箱/手机号，双写且不一致）。最终规则：`EmailAuthStrategy.ValidateEmailCodeAsync`、`SmsAuthStrategy` 对应方法、`RegisterCommands` 验证码校验内的 `TryPublishLoginEventAsync` 调用全部删除——校验失败只抛 `CaptchaException`，由各自外层 catch 统一发布（与 `PasswordAuthStrategy.ValidateCaptchaAsync` 行为对齐）。`UserName` 统一为用户提交的登录标识（邮箱/手机号/用户名），不再出现"一条账号、一条邮箱"的双写。

### 4.2 L2 Social/Xcx 用户名字段

现状发布时机已在 `AuthenticateAsync` 返回（LoginUser 装配完成）之后，缺陷仅在字段来源：成功事件 UserName 取入参 source/appid 而非装配结果。最终规则：成功日志 `UserName` 改取 `loginUser.Username`；失败路径账号尚不可知，保留提交标识（source/openid 等）并在 `Msg` 中携带平台名。五个策略的发布兜底（try/catch + `CancellationToken.None`）现状已完整，保持不变。

### 4.3 L3 时钟注入

五个 AuthStrategy 与 `RegisterCommands` 注入 BCL `TimeProvider`（DI 已注册 `TimeProvider.System`），事件时间改用 `timeProvider.GetUtcNow()`；覆盖 `DateTime.UtcNow` 与 `DateTimeOffset.UtcNow` 两种现状写法（Password 策略两者皆有）。不扩展 ArchTests 对 `DateTime.UtcNow` 的禁令（存量面广，扩大 diff 无收益）；该门禁盲区在本文登记为已知限制。

## 5. 缓存与在线监控（C1–C6）

### 5.1 C1 会话缓存超管门控

`login_tokens` 保留在 `CacheCatalog`（源端目录对齐），但叠加超管门控。现状六个缓存 handler 均无超管校验，会话键名即 JWT、值含 RefreshToken，经 `monitor:cache:list` 权限即可读取；前端缓存页目前仅接入 `redisCacheInfo`，泄露面在 API 层。最终规则：

- `CacheNameDescriptor` 增加 `bool SuperAdminOnly`，`login_tokens` 置 true。
- `GetCacheNamesQuery` handler：非超管过滤掉 `SuperAdminOnly` 项（页面不可见）。
- `GetCacheKeysQuery` / `GetCacheValueQuery` / `ClearCacheNameCommand`：目标为 `SuperAdminOnly` 且 `ICurrentUser.LoginUser.IsSuperAdmin != true` → 抛 `DomainException`（601，不泄露存在性）。
- `ClearCacheKeyCommand`：键命中 `SuperAdminOnly` 前缀时同样校验。
- 超管判定唯一来源 `LoginUser.IsSuperAdmin`（auth-hardening §3.7 约定），不新增判定路径。

键名即 JWT、值含 RefreshToken，脱敏无法彻底消除泄露面（键后缀本身就是凭证），故按"整体不可见"收口而非逐字段掩码。

### 5.2 C2 会话清理统一撤销链

**反向索引**（Redis，无新表）：`access_refresh:{accessToken}` → refreshToken。锚点选在 `TokenService.StoreRefreshTokenAsync`——`RefreshTokenInfo` 本身含 AccessToken，且该方法是全部签发路径（LoginTokenIssuer / PasswordAuthStrategy / RefreshTokenCommandHandler）的唯一汇点，TTL 与 refresh 记录天然一致：

- `StoreRefreshTokenAsync`：写 refresh 记录的同时写反向键（同 TTL）。
- `RedeemRefreshTokenAsync`：兑换成功后删除旧 access 的反向键。
- `RevokeAsync`：优先读会话快照取 RefreshToken，会话缺失时回退读反向键——堵住"会话已过期 → refresh 残留可复活"的既有漏洞；refresh 键与反向键一并清理。顺带收口现状 Revoke + RemoveSession 的双重 LoadSession。
- `RefreshTokenCommandHandler` 无需额外维护（Store/Redeem 自动覆盖轮换）。

**端口扩展**：`IUserSessionManager` 新增 `RevokeByTokenAsync(string accessToken, CancellationToken)`——加载会话 → `tokenService.RevokeAsync`（含 refresh 清理）→ 会话存在时广播 `session-revoked`（复用 `UserSessionManager.RevokeAndNotifyAsync` 的既有逻辑，广播载荷需要会话中的 UserId）；会话不存在时仍执行 Revoke（反向键兜底清 refresh）但不广播，幂等返回。

**清理路由**：`ClearCacheNameCommand`（login_tokens）与 `ClearCacheKeyCommand`（会话键）不再直删 Redis 键，改为枚举/定位 accessToken 后逐个 `RevokeByTokenAsync`；其余缓存名称维持 `RemoveByPatternAsync` / `RemoveKeyAsync`。

### 5.3 C3 clearCacheAll 收口

- `ClearCacheAllCommandHandler` 增加超管校验（非超管抛 `DomainException`）。
- 语义从 FLUSHDB 改为"仅清目录内键"：逐 `CacheCatalog` 前缀 SCAN + 批量删除；`login_tokens` 走 §5.2 撤销链。目录外键（Outbox 锁、SSE 主题计数、安装向导状态等）不受影响。
- `ICacheAdmin.FlushDatabaseAsync` 与 `RedisCacheAdmin` 对应实现删除（唯一调用方即本 handler，测试 Fake 同步移除，无兼容负担）。
- 与源端行为差异登记：源端 clearCacheAll 清全库；本端收口为目录内清理，理由是共享库中 FLUSHDB 会无差别摧毁会话与基础设施键，风险不可接受。

### 5.4 C4/C5 强退走完整撤销链

- `ForceLogoutCommandHandler` / `RemoveSelfOnlineCommandHandler` 改注入 `IUserSessionManager`，调用 `RevokeByTokenAsync`（撤销 + refresh 清理 + SSE 广播一次完成）。
- `RemoveSelfOnlineCommandHandler` 归属校验改 fail-closed：`currentUser.UserId` 为 null 直接抛 `NotLoginException`，不再跳过比对。
- 幂等语义保持：会话不存在时静默成功（源端一致）。

### 5.5 C6 在线列表安全上限

- `ICacheAdmin.ScanKeysAsync` 增加 `int? maxKeys` 参数，`RedisCacheAdmin` 枚举达到上限即停止；`RedisOptions` 新增 `MonitorScanMaxKeys`（默认 2000）。在线列表与缓存键列表共用该上限，超限截断并在返回中如实反映（`PageResult.total` 为已读取数）。
- `OnlineUserReader.LoadAsync` 的逐键并发 GET 改用 `Parallel.ForEachAsync`（`MaxDegreeOfParallelism=16`），消除无界 `Task.WhenAll`。
- 列表契约不变（源端即全量返回、前端本地分页），不新增 pageNum/pageSize 参数，避免契约变更。

## 6. 调度可观测（J1–J4）

### 6.1 J1 执行历史落库与查询

源端任务日志由 SnailJob Server 承担；.NET 侧 Quartz 自建等价能力，范围限定"执行历史"（不含 SnailJob 的重试服务端编排）。

**实体与映射**：`RuoYi.Domain/System/SysJobLog`——对齐 `sys_oper_log`/`sys_login_info` 的"日志表无审计基类"范式（不继承 AuditableEntity），雪花主键；显式映射新增 `EntityMappings.System.cs` partial 块：

| 列 | 类型 | 说明 |
| ---- | ---- | ---- |
| job_name / job_group | varchar(64) | Quartz JobKey |
| executor_name | varchar(128) | 执行器名（JobDataMap `executorName`） |
| job_params | varchar(2000) | 任务参数（截断） |
| status | char(1) | 0 成功 / 1 失败（对齐 sys_oper_log 风格） |
| job_message | varchar(500) | 结果消息（截断） |
| exception_info | varchar(2000) | 异常摘要（截断） |
| start_time / stop_time | datetime | UTC |
| cost_time | bigint | 毫秒 |

索引 `idx_sys_job_log_job_name`、`idx_sys_job_log_start_time`；CodeFirst 自动建表。字符串字段入库前经 §3.2 共享助手按列宽截断。

**写入**：`RuoYiJob.Execute` 在 finally 语义位置构造并插入一条日志（成功/失败/取消均记录）。构造函数新增 `IFreeSql` 依赖（Scoped，经 `UnitOfWorkManager` 代理；Quartz JobFactory 按执行创建 scope，调度执行无环境事务，直写主库），全部既有子类（Demo/Workflow 共 11 个）同步补齐构造参数。日志写入自身 try/catch 兜底——落库失败仅 `LogError`，绝不影响任务结果与异常传播。

**保留策略**：`SchedulingOptions` 新增 `JobLogRetentionDays`（默认 30）；新增内置执行器 `JobLogCleanJob`（`[JobExecutor("jobLogClean")]`，Infrastructure/Scheduling，删除超期日志）——执行器注册表已自动包含 Infrastructure 程序集，无需宿主接线；由部署侧按需挂 Cron 触发器，不引入常驻轮询服务。

**查询端点**（`JobLogController`，路由 `/monitor/jobLog`，OpenAPI 归 `system` 分组——`/monitor` 前缀已在其覆盖内）：

| 端点 | 权限 | 说明 |
| ---- | ---- | ---- |
| GET /monitor/jobLog/list | monitor:jobLog:list | 分页 + jobName/status/时间区间（`QueryDateRange` 半开区间），`OrderByMapper` 白名单排序 |
| DELETE /monitor/jobLog/clean | monitor:jobLog:remove | 清空（`[OperLog]` 标注，BusinessType.Clean） |
| DELETE /monitor/jobLog/{jobLogIds} | monitor:jobLog:remove | 批量删除 |

Query/Command 定义在 `Application/Monitor/SysJobLogQueries.cs`，读侧 handler 落 `Infrastructure/ReadModels/Monitor`（注入 `ReadOnlyDatabase`，属可接受复制延迟的读模型）；删除命令标 `ITransactionalCommand`。

**种子与前端**：`InstallSeedData` 新增菜单 `1761400000000018010L`（父 `MonitorDirId`，"调度日志"，order 9，组件 `monitor/jobLog/index`，perms `monitor:jobLog:list`）与按钮 `1761400000000018011L`（查询）/ `1761400000000018012L`（删除）——三个 ID 均未占用（任务调度菜单为 18000 段）；`SeedVersion` 1.4.0 → 1.5.0，运行期经 `ModuleSeedSynchronizer` 自动补种。前端新增 `src/api/monitor/joblog/`（alova；三端拆分后统一走 `runtime.http`）与 `src/views/monitor/jobLog/index.vue`（列表 + 详情抽屉 + 清空，参照 `monitor/operlog` 页面范式）。

### 6.2 J2 失败语义与重试修正

现状：异常路径已抛 `JobExecutionException`（Quartz 记为失败），缺陷在——`IsSuccess=false` 的正常返回仅记 Information"任务完成"且不抛异常（Quartz 视为成功）；`ExponentialBackoffJobRetryPolicy` 无 try/catch，action 抛异常直接上抛、不重试；`JobExecutionResult.FromException` 是零调用死代码。最终规则：

- `ExponentialBackoffJobRetryPolicy`：`action` 抛异常（非 OCE）时捕获并转 `JobExecutionResult.FromException`（激活既有死代码），与返回 Failure 同等进入退避重试；`OperationCanceledException` 立即上抛不重试。退避倍数注释修正为"指数封顶 2^5=32 倍"（实现不变，注释对齐）。
- `RuoYiJob.Execute`：重试耗尽后 `IsSuccess=false` → `LogError` + 抛 `JobExecutionException`（Quartz 触发器如实记为失败，error 独立日志文件可收）；成功路径保持 Information。取消路径现状保持。
- 重试参数读取兜底：Quartz `JobDataMap.GetInt(key)` 缺键即抛 `InvalidCastException`，注册表未写 `maxRetryTimes`/`retryInterval` 的任务（如广播投递）会直接崩溃；改为 `TryGetValue` + `Convert.ToInt32`，缺省/非正数回落默认值（0 次重试 / 5 秒间隔）。
- `sys_job_log` 记录最终结果（重试耗尽后的成败），重试过程细节进文本日志。

### 6.3 J3 JobWorker 日志装配对齐

`workers/RuoYi.JobWorker/Program.cs` 增加 Serilog 装配：控制台 + `logs/worker-.log` 按天滚动（保留 30 份）+ `logs/worker-error-.log`（仅 Error/Fatal），与 Api 完全同构；csproj 既有 Serilog 引用由死引用转为实际使用。Worker 用的是 `HostApplicationBuilder`（无 `.Host`），经 `Services.AddSerilog` 装配（`Serilog.Extensions.Hosting`，由 Serilog.AspNetCore 传递）。删除模板占位 `Worker.cs` 的每秒心跳（连同 `AddHostedService<Worker>` 注册）——Quartz 才是真实工作负载。

**启动标记联动**：`JobWorkerDiSmokeTests` 现以心跳日志 "Worker running" 为启动完成判据，删除心跳即破坏该测试。Program 经 `IHostApplicationLifetime.ApplicationStarted` 注册回调输出固定标记日志（"JobWorker 宿主启动完成"），冒烟测试改等新标记——语义不变（容器校验与全部 IHostedService 启动均已通过）。Worker 不新增 HTTP 健康端点（无 Web 宿主，编排侧以进程状态 + 日志监控；登记为决策而非遗漏）。

### 6.4 J4 misfire 策略与监听

- `JobSchedulerBootstrap.BuildTrigger`：Cron 触发器显式 `WithMisfireHandlingInstructionFireAndProceed`（错过后补跑一次，对齐源端补偿语义）；Simple 触发器 `WithMisfireHandlingInstructionNowWithExistingCount`。
- 新增 `JobAuditTriggerListener`（`TriggerListenerBase`，Infrastructure/Scheduling）：`TriggerMisfired` 记 Warning 并写一条 `sys_job_log`（status=1，job_message="misfire 补偿"）。监听器为单例，经 `IServiceScopeFactory` 创建 scope 解析 Scoped `IFreeSql`；由 `JobSchedulerBootstrap.StartAsync` 注册到 `Scheduler.ListenerManager`。执行成功/失败日志由 `RuoYiJob` 承担，监听器不重复记录，避免双写（misfire 补跑会产生"misfire 标记 + 执行结果"两条，语义可区分）。

## 7. 指标、追踪与健康检查（M1–M5）

### 7.1 M1 自定义 Meter 全量订阅

`ObservabilityExtensions` 的 `WithMetrics` 追加 `AddMeter(AggregateEventMetrics.MeterName)`（全仓自定义 Meter 仅此一处漏订阅，`RuoYi.Net` 已订阅）。门禁：`ObservabilityTests`（IntegrationTests）用 `MeterListener` 订阅并触发一次 `AggregateEventMetrics.OnTracked()`，断言仪器名命中——杜绝"定义了 Meter 却没人订阅"再次发生；Infrastructure csproj 追加 `InternalsVisibleTo("RuoYi.IntegrationTests")`（既有 UnitTests/Workflow.Tests 两条同范式）。`ruoyi.outbox.pending` 的进程级语义维持现状，注释已说明"本进程最后一轮"。

### 7.2 M2 OTLP 导出

- `Directory.Packages.props` 增加 `OpenTelemetry.Exporter.OpenTelemetryProtocol` 1.18.0（CPM 与既有 OTel 包同版本，csproj 无版本引用）。
- `ObservabilityOptions` 新增 `OtlpEndpoint`（string?）。取值优先级：显式配置 > 环境变量 `OTEL_EXPORTER_OTLP_ENDPOINT`（Aspire `AddProject` 自动注入）> 空。
- 端点非空时 tracing/metrics 各 `AddOtlpExporter(o => o.Endpoint = new Uri(endpoint))`；为空时行为与现状完全一致（只采集不导出）。`ConsoleExporter` 保持独立开关。
- 效果：AppHost 开发态 Dashboard 即收 trace/metrics；生产接 Collector/Grafana 只需一个配置项。Api/JobWorker 双宿主经共享装配自动生效；Gateway 在 M5 内联同等语义。

### 7.3 M3 日志关联 TraceId 与用户

- Infrastructure csproj 增加 `Serilog` 核心包引用（CPM 新增条目，现状仅 Serilog.AspNetCore/Sinks.File）；`Infrastructure/Observability` 新增 `TraceIdEnricher`（`ILogEventEnricher`）：从 `Activity.Current?.TraceId` 取值，非默认值时附加 `TraceId` 属性。Api/JobWorker 的 Serilog 配置 `Enrich.With<TraceIdEnricher>()`——覆盖请求日志之外的全部日志事件（中间件/Handler/调度）。
- `UseSerilogRequestLogging(options => options.EnrichDiagnosticContext = ...)`：追加 `TraceId`（同上）与 `UserName`（`HttpContext.Items[TokenConstants.LOGIN_USER_KEY]` 交接的 `LoginUser.Username`，匿名请求不写）。
- `Program.cs` 注释与实现对齐，删除虚假能力描述（现状注释声称 traceId/用户但无参调用）。OTel 埋点与 Serilog 共享 `Activity.Current`，trace 与日志由此可互查。

### 7.4 M4 存活/就绪分离

- `Infrastructure/Health` 新增四个 `IHealthCheck`（仅依赖 `Microsoft.Extensions.Diagnostics.HealthChecks` 抽象，CPM 新增 10.0.15 包条目；不触 MVC，分层合规）：
  - `DatabaseHealthCheck`：`IFreeSql.Ado.ExecuteScalarAsync("SELECT 1")`，超时 3s；
  - `RedisHealthCheck`：注入 `IConnectionMultiplexer`（懒连接代理），`IDatabase.PingAsync`，超时 3s；
  - `RabbitMqHealthCheck`：`RabbitMqBroadcastRouter` 暴露 `IsConnected`（连接现为私有字段，只读属性透出，不另建探测连接）；
  - `MqttHealthCheck`：`MqttConnection` 暴露 `IsConnected`，同理。
- 注册位置与依赖注册处 cohesion：DB/Redis/Mqtt（Enabled=true 时）在 `AddRuoYiInfrastructure`；RabbitMq（Transport=RabbitMQ 时）在 `AddRuoYiScheduling` 与 Router 注册同处。统一 tag `ready`。
- Api：`/health` 保持静态 OK（liveness，供负载均衡摘流判定进程存活）；新增 `MapHealthChecks("/health/ready", predicate: r => r.Tags.Contains("ready"))`（匿名，就绪探针，自定义 ResponseWriter 输出明细 JSON）。依赖故障时 ready 返回 503 + 明细。
- AppHost：api 的 `WithHttpHealthCheck` 改指 `/health/ready`，`WaitFor` 语义升级为"依赖真正可用"。
- Gateway：`/health` 保持静态；就绪探针不探上游（绞杀者双集群任一切换不应拖垮网关就绪态，登记为决策）。

### 7.5 M5 Gateway 装配对齐

Gateway 现状零项目引用（纯 YARP + Serilog 的过渡性薄宿主），**不引入 Infrastructure 项目引用**——避免把 FreeSql/Redis/Quartz 全栈拖进绞杀者网关，保持其独立部署能力。最终规则：`gateways/RuoYi.Gateway/Program.cs` 内联装配，语义与 `AddRuoYiObservability` 完全一致：

- csproj 增加 OTel 包（Extensions.Hosting / Instrumentation.AspNetCore / Instrumentation.Http / Instrumentation.Runtime / Exporter.Console / Exporter.OpenTelemetryProtocol，均 CPM 无版本引用）。
- 读同一 `Observability` 配置节（Enabled/ServiceName/ConsoleExporter/OtlpEndpoint + 环境变量回退），注册 ActivitySource/Meter `RuoYi.Net` 与 ASP.NET Core/HTTP/Runtime 埋点；YARP 转发经 HttpClient 埋点自动覆盖。
- Serilog 追加独立 error 文件 sink（`logs/gateway-error-.log`）与本地 TraceId 增强器（薄宿主内联 10 行等价实现，不共享 Infrastructure 类型），与 Api 同构。

## 8. 测试计划

### 8.1 新增测试文件

| 文件 | 套件 | 覆盖 |
| ---- | ---- | ---- |
| AuthStrategyLoginInfoTests | UnitTests | 五策略成功/失败各发布一条；验证码失败仅一条且 UserName 为提交标识；发布异常被吞不影响登录；Social/Xcx 成功日志用户名；TimeProvider 注入生效（NSubstitute + MemoryCacheStore 既有范式） |
| RuoYiJobTests | UnitTests | 成功/失败/取消三路日志级别与异常传播；Failure 耗尽抛 JobExecutionException；sys_job_log 三路均落库（SQLite 临时库）；落库失败不影响任务结果 |
| JobLogQueryTests | UnitTests | 分页/过滤/排序白名单；clean/批量删除命令 |
| HealthCheckTests | IntegrationTests（离线） | SQLite 临时库健康/故障两路；Redis 以 NSubstitute 伪造 PingAsync 故障时 ready 降级、liveness 不受影响；RabbitMQ/Mqtt 检查按配置条件注册 |
| OnlineUserReaderTests | UnitTests | maxKeys 截断、并发节流、过期键跳过（FakeCacheAdmin 范式） |

### 8.2 既有文件扩展

| 文件 | 新增用例 |
| ---- | ---- |
| OperLogMiddlewareTests | **真实 MVC 管道路径**（IntegrationTests 已引 Mvc.Testing，TestServer 拉起最小 WebApplication：GlobalExceptionFilter + PermissionAuthorizationFilter + OperLogMiddleware）：抛 ServiceException 断言 status=1/errorMsg；授权拒绝断言 status=1；无异常 200 成功不受影响。直调用例补：Items 标记优先级、截断边界（2000/2003、ErrorMsg 超长、OperUrl 255、登录日志 Msg 255）、chunked 请求体采集、ExcludeParamNames 排除 |
| CacheAdminTests | 非超管 getNames 不含 login_tokens；非超管读/清会话键拒绝；超管放行；clearCacheAll 仅清目录内键且会话走撤销链；FlushDatabaseAsync 端口移除后 Fake 与引用同步清理 |
| SysClientMonitorTests | ForceLogout/RemoveSelf 经 IUserSessionManager（Fake 断言广播调用）；UserId=null 拒绝；会话不存在幂等 |
| TokenServiceTests | 反向键随 StoreRefreshToken 写入（TTL 一致）/兑换删除/会话缺失时 Revoke 经反向键仍清 refresh |
| UserSessionManagerTests | RevokeByTokenAsync 撤销 + 广播 + 幂等（会话缺失不广播但仍清 refresh） |
| SchedulingTests | 重试策略对异常重试、OCE 不重试；misfire 策略断言（TriggerBuilder 配置）；TriggerListener misfire 落痕 |
| ObservabilityTests | MeterListener 断言 `RuoYi.Persistence` 被订阅；OtlpEndpoint 配置/环境变量优先级；关闭时零注册回归 |
| PushSseTests | session-revoked → CloseByTokenAsync 链路经 ForceLogout 间接触发（Fake bus 断言载荷） |
| JobWorkerDiSmokeTests | 启动判据由 "Worker running" 改为 ApplicationStarted 标记日志（§6.3） |
| 日志消费者用例 | OperLog/LoginInfo 消费者全字段截断断言；[SkipInbox] 标注回归 |

### 8.3 契约与种子门禁

- 新增 `/monitor/jobLog/*` 端点：`RUOYI_CONTRACT_UPDATE=1` 重生成 OpenAPI 基线与权限目录基线（`permissions.baseline.json` 新增 3 个权限点），审查 diff 后提交；分组覆盖用例自动校验新控制器归 `system` 组。
- 种子：`SeedDiff` 只读对账确认新菜单/按钮 ID 段合规（核心段 `< 1761400000000020000`）；`SeedSmoke` 两遍幂等验证；`SeedDataArchitectureTests` 无新增 SQL 回归。
- 前端：jobLog 页面随 `pnpm lint` / `typecheck` / `test:unit` 门禁。

## 9. 实施阶段与验收

| 阶段 | 内容 | 验收判据 |
| ---- | ---- | ---- |
| P0（审计正确性 + 安全） | O1/O2/O4、L1、C1–C5、J2/J3、M1 | 操作日志失败用例在真实 MVC 管道（TestServer）下红转绿；两张日志表超长字段不丢行；非超管无法经缓存接口读到任何会话凭证；强退后 refresh 兑换失败且 SSE 关闭；任务失败进 error 日志；六套门禁全绿 |
| P1（功能完善） | O3/O5、L2/L3、C6、J1/J4、M2/M3/M4 | 调度日志页可查/可清；AppHost Dashboard 可见 api/worker trace 与 outbox 指标；日志含 TraceId/UserName；停 MySQL 后 `/health/ready` 503 而 `/health` 200；契约基线审查通过 |
| P2（对齐收尾） | M5 | Gateway 埋点与 error 日志生效；全量门禁复跑全绿 |

每阶段独立可交付：P0 全部为行为修正与删减，无契约变更；P1 的契约新增（jobLog 端点；ScanKeys 参数为端口内部变更不影响 OpenAPI）按 §8.3 走基线更新流程。

## 10. 文档同步与范围外

**同步更新**：`backend/AGENTS.md` 可观测小节（OTLP 配置、`/health/ready`、调度日志落库、日志消费者 `[SkipInbox]` 清单）；`docs/dotnet10-migration-plan.md` §7.1/§7.2 能力描述与实现对齐；`install-wizard-prd.md` 菜单清单补"调度日志"。

**范围外（登记不实施）**：

- 前端缓存列表页（getNames/getKeys/getValue/clear* 接口已存在但前端未接线，属源端功能缺口而非可观测缺陷；本方案先收口服务端门控，页面接线独立任务）。
- Prometheus 抓取端点（OTLP → Collector 已覆盖，出现真实诉求再接 `AddPrometheusExporter`）。
- Worker HTTP 健康端点、Gateway 上游就绪探针（§6.3/§7.4 已述决策）。
- ArchTests 扩展禁 `DateTime.UtcNow`（存量面广，独立任务评估）。
- SnailJob 等价的服务端重试编排/DAG 可视化（Quartz + 自研语义已覆盖当前业务）。
- `ruoyi.outbox.pending` 跨进程聚合（需存储侧 gauge，当前进程级语义已注释明示）。
- `RuoYi.Net` ActivitySource/Meter 已订阅但暂无业务仪器挂载——预留埋点命名空间，保留不动。