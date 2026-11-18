# AGENTS.md — RuoYi.Net backend

Java **RuoYi-Vue-Plus → .NET 10** 重写后端（DDD + Mediator + FreeSql）；前端在 `../frontend`。

架构文档（冲突时按顺序取后者的细则）：
`../docs/dotnet10-migration-plan.md` → `../docs/layering-refactor-plan.md` → `../docs/ddd-refactor-plan.md` →
**`../docs/module-refactor-plan.md`（模块范式/契约归位/代码生成，最高优先）**。

## 解决方案结构

```
RuoYi.Net.slnx
├── src/
│   ├── RuoYi.SharedKernel/        # 领域原语 + R<T>/PageResult + 纯标记特性 + 横切纯件（零 Web 框架依赖）
│   ├── RuoYi.Api.Contracts/       # 跨模块契约：DTO/端口/事件/分页/调度编写抽象（零基础设施包）
│   ├── RuoYi.Domain/              # 系统域聚合（System/Tool/Shared），零端口
│   ├── RuoYi.Application/         # 系统模块用例（Command/Query 定义 + Handler）+ 管道 Behaviors + 代码生成
│   ├── RuoYi.Infrastructure/      # 适配器：FreeSql/Redis/Quartz/Identity/Excel/OSS/通知/读模型
│   └── RuoYi.Api/                 # 薄宿主：系统控制器 + 认证/过滤器/中间件/JSON 管线 + 组合根
├── modules/RuoYi.Modules.Demo/    # 纵向切片模块样板（扩展模块照此范式新建）
├── workers/RuoYi.JobWorker/       # Quartz 执行宿主（与 Api 共用装配）
├── gateways/RuoYi.Gateway/        # YARP 绞杀者分流网关
├── hosts/RuoYi.AppHost/           # Aspire 开发编排
└── tests/                         # ArchTests（架构门禁）/ UnitTests / IntegrationTests / Modules.Demo.Tests
```

## 常用命令

```powershell
dotnet build RuoYi.Net.slnx
dotnet test tests/RuoYi.ArchTests          # 架构门禁，必须全绿
dotnet test tests/RuoYi.UnitTests
dotnet test tests/RuoYi.Modules.Demo.Tests # 模块测试随模块走
dotnet test tests/RuoYi.IntegrationTests --filter "FullyQualifiedName~ApiCryptoMiddlewareTests|FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests|FullyQualifiedName~JsonPipelineTests|FullyQualifiedName~PermissionFilterTests|FullyQualifiedName~PushSseTests"  # 离线用例，不连库/Docker

dotnet run --project src/RuoYi.Api         # http://localhost:5082
dotnet run --project workers/RuoYi.JobWorker
```

## 依赖规则（ArchTests 强制）

| 程序集 | 允许 | 禁止 |
|---|---|---|
| SharedKernel | BCL + Mediator.Abstractions | 任何 `RuoYi.*` 业务程序集、Microsoft.AspNetCore、ORM/加密/ID 生成 |
| Api.Contracts | SharedKernel、Mediator.Abstractions | 基础设施包（FreeSql/SE.Redis/ASP.NET Core/Quartz）、RuoYi.Domain |
| Domain | SharedKernel、Mediator.Abstractions | 上层、Contracts、ORM、`System.Data`、任何端口（I*Repository/I*Reader） |
| Application | Domain、Contracts、SharedKernel、FluentValidation、Options | ORM、Redis 客户端、ASP.NET Core、Infrastructure |
| Infrastructure | Domain、Contracts、Application（仅读侧）、基础设施包 | MVC/Http/Builder、RuoYi.Api |
| Api / JobWorker（宿主） | 全部 + 模块 | Api 控制器直接使用 FreeSql |
| RuoYi.Modules.* | SharedKernel、Contracts、Infrastructure、Mediator.Abstractions、FluentValidation、FrameworkReference | RuoYi.Domain、RuoYi.Application、宿主命名空间（Api.Controllers/Filters/Middleware）、其他模块 |

- 核心程序集（除宿主）禁止引用任何 `RuoYi.Modules.*`；宿主是组合根，必须**直接引用**模块（Mediator 源生成器不扫传递引用）。
- 门禁的模块程序集为运行时发现（扫 `modules/RuoYi.Modules.*/bin`），门禁项目不编译期引用模块。
- 宿主边界判定只用专属命名空间（Api.Controllers/Filters/Middleware），避免 `RuoYi.Api` 前缀误命中 Contracts。

## DDD 硬规则

- 领域原语在 `SharedKernel/Domain`（EntityBase/AuditableEntity/LogicalDeleteEntity/IDomainEvent/DomainEvent/
  IHasDomainEvents/IAggregateRoot/ValueObject），异常在 `SharedKernel/Exceptions`；`Domain/Shared/DataScope.cs` 是系统权限模型，留 Domain。
- 聚合必须 `: LogicalDeleteEntity/AuditableEntity, IAggregateRoot`；不变量只写在领域行为/工厂（抛 `DomainException` → 601），
  Handler 禁止逐字段 new + 赋值装配实体；行为命名 `Create(...)` 工厂 + 业务动词，属性 setter 仅为 ORM 映射存在。
- 领域事件 `record XxxEvent(...) : DomainEvent`，命名以 Event 结尾，**每个事件必须有 INotificationHandler 消费者**
  （系统事件在 Infrastructure/Notifications，模块事件在模块 Notifications/）。
- 派发：仓储保存后 `IUnitOfWork.Track(aggregate)`；工作单元提交成功后 `IPublisher.Publish`，回滚丢弃，派发失败只记日志。
- 仓储端口：系统聚合在 `Application/{Module}/Ports`（实现 Infrastructure/Persistence/Repositories）；
  模块聚合在模块 `Application/Ports`（实现同模块 Persistence/）。聚合语义 GetAsync/AddAsync/UpdateAsync/DeleteAsync；
  更新必须乐观锁 CAS（WHERE version = 期望值，0 行 → `ConcurrencyConflictException`）。
- 值对象仅在出现真实不变量值时引入，禁止为演示造 VO。

## 读写侧与端口归属

- 写：`XxxCommands.cs`（sealed record + Handler，Handler 只依赖端口）；写命令必标 `ITransactionalCommand`（Contracts/Commands）才开事务。
- 读：Query 仅 record 定义在 Application；`IQueryHandler` 实现必须在 Infrastructure/ReadModels 或模块 ReadModels（FreeSql ISelect→DTO 直出）。
  Application 内禁止出现 IQueryHandler 实现、IFreeSql/ISelect<>/IBaseRepository<>（含签名）。
- 展示/缓存回填类读取用 `ISysXxxReader`（Application 定义、ReadModels 实现）；写仓储只做聚合加载/保存，
  跨聚合编排（如字典改名级联）放用例：逐条加载 → 领域行为 → 保存。
- DTO：系统 Vo/Bo 在 Contracts/Dtos，LoginUser/RoleDto/PostDto 在 Contracts/Models；模块 Vo/Bo 为模块私有（模块 Dtos/）。
- 端口归属（多模块/层消费 → Contracts；仅 Infrastructure 内部消费的接缝留原地）：
  Caching（ICacheStore/IDistributedLock/IAtomicScript）、Context（ICurrentUser/IClientInfo）、Translation、
  Security（IPasswordVerifier/IDataScopeService）、Auth、Persistence（IUnitOfWork）、Excel（IExcelExporter/IExcelImporter）、
  Notifications（IEmailSender/ISmsSender/IRateLimiter）、Commands（ITransactionalCommand）、Scheduling（编写抽象）均在 Contracts；
  EncryptorManager（字段加解密）/ILoginUserBuilder 留 Infrastructure。
- 分页契约在 Contracts/Querying；排序列经 `Infrastructure.ReadModels.OrderByMapper` 按实体属性白名单校验，禁止前端字符串直接当列名。

## 持久化

- 实体映射**显式声明**：核心系统在 `Persistence/EntityMappings/EntityMappings.{模块}.cs` partial 块；
  模块在自身 `Persistence/{Module}EntityMappings.cs` 实现 `IEntityMappingContributor`。
  逐列 Name/IsNullable/StringLength/Position，主键 `IsPrimary(true).IsIdentity(false)`（雪花 ID 应用侧生成），计算属性 `IsIgnore`。
  `ConfigureEntityMappings(fsql, params Assembly[] moduleAssemblies)` 统一 Validate 自检（表名/列名/主键齐全 + 列数一致），漏配启动即失败。
  模块表必须含基类审计列全集（create_by/create_dept/create_time/update_by/update_time）。
- `UseAutoSyncStructure(false)`：Schema 以源库为准；无隐式命名转换，表名/列名全部来自显式映射。
- 事务由 `TransactionPipelineBehavior` 经 `IUnitOfWork` 端口开启（仅 `ITransactionalCommand`）；`FreeSqlUnitOfWork`
  委托 Scoped `UnitOfWorkManager`（深度计数 Required，根提交后派发领域事件，Dispose 兜底回滚）。
  仓储/读侧注入 Scoped `IFreeSql`（`UnitOfWorkManager.Orm` 代理），按调用时自动加入当前事务（async 安全、读己之写）；
  查询用例与提交后派发的通知消费者天然走默认连接。禁止 `IAdo.Transaction(Action)` 包裹异步代码（线程本地事务 async 续体丢失）。
- 写操作（Update/Delete）必须叠加数据权限 `ApplyDataPermissionAsync`，不可见行等价于不存在（防 IDOR）。
- 审计字段/雪花主键/del_flag 由 AOP 与全局过滤器处理；Version 由仓储 CAS 维护。
- 当前用户环境值走 `Contracts/Context/CurrentUserAmbient`（AsyncLocal）：认证管道写、中间件清、审计 AOP 读；业务代码注入 ICurrentUser。
- Persistence/ 不得依赖 Identity/Notifications/Serialization/ReadModels/ASP.NET Core（门禁强制）。

## 响应与异常契约

- Controller 必须显式返回 `R<T>`；文件下载豁免（`Task<FileContentResult>`，FileResult 及子类）；
  SSE 流式端点豁免（`[SseEndpoint]`，动作直接写 `text/event-stream` 不返回 R，见下节）。模块控制器同受门禁覆盖。
- 异常：领域 DomainException（601）；业务 ServiceException 系（401/403/500）。GlobalExceptionFilter 管 MVC 阶段，
  GlobalExceptionHandler 兜授权/中间件阶段。**授权过滤器内禁止抛异常**，必须 `context.Result = ObjectResult(R.Fail(...))`。
- 超管判定唯一来源 `LoginUser.IsSuperAdmin`。
- 全局 JSON：camelCase、忽略 null、long→string、`yyyy-MM-dd HH:mm:ss`、`[Sensitive]` 脱敏；
  `[Translation]` 由 TranslationResultFilter 写出前回填：TranslationWalker 先遍历对象图按
  (类型键, other) 分组收集，再对每组只调一次批量翻译后写回（N+1 消除），单组失败仅记日志保留原值；
  类型键派发到 `ITranslationProvider`，新增翻译类型只需模块实现并注册 provider，不改共享内核。
  序列化回调内禁止访问数据库。
- 未登录响应约定：HTTP 200 + `{"code":401,"msg":"未登录或登录已过期"}`。
- `PageQuery` 默认 PageSize = int.MaxValue；分页返回 `PageResult<T>`（total/rows）。

## 认证与会话

- ITokenService 只签发；会话由调用方补齐 Token/RefreshToken/ExpireTime 后 SaveSessionAsync。
  refresh 单次使用（`refresh_token:{token}`）；RevokeAsync 同时清会话与 refresh（登出唯一入口）；refresh 兑换时轮换并吊销旧会话。
- 密码 IPasswordVerifier（BCrypt，兼容 hutool `$2a$`）；不用 ASP.NET Core Identity 管线。
- JWT OnTokenValidated 校验 Redis 会话并写 CurrentUserAccessor；CurrentUserScopeMiddleware 请求结束清理。
- 第三方登录 `ISocialAuthProvider`（Infrastructure/Social）：配置节 `JustAuth`，state 一次性校验（`social_state:{state}`，
  `RemoveAsync` 消费即失效）；OAuth2 握手由 `OAuth2Flow` + 声明式 `PlatformCatalog` 承载（内置
  gitee/github/gitea/gitlab/oschina/baidu/wechat_open/wechat_mp/qq/weibo；未收录平台在
  `justauth.type.{source}` 配置 token-url/user-info-url 即走通用标准流程）；
  微信网页授权用 appid/secret + openid/unionid 语义，微信小程序 `jscode2session` 密钥放
  `justauth.xcxSecrets:{appid}`（数字态 errcode 需经 `ReadRawValue` 读取，勿用 ReadString）；出站走命名客户端
  `SocialAuthProvider.HttpClientName`（15s 超时 + StandardResilienceHandler）。

## API 接口加解密（对应源 ruoyi-common-encrypt CryptoFilter + @ApiEncrypt，docs §3.4 第 6 级）

- 管道顺序：`UseRouting()`（显式提前）→ `UseApiCrypto()`（认证之前）→ 认证/授权。`[ApiEncrypt]` 判定依赖
  `GetEndpoint()` 端点元数据，路由必须显式排在加密之前；标注接口缺密钥头才能被 403 拦截。
- 请求解密：PUT/POST 且携带密钥头（`ApiDecrypt:HeaderFlag`，默认 `encrypt-key`）即触发，**与是否标注无关**——
  头值 = Base64(RSA 公钥加密(Base64(AES 密钥串)))，请求体 = Base64(AES-ECB/PKCS7(明文, AES 密钥))；
  解出后整包替换为明文 JSON 体（ContentType/ContentLength 同步），后续模型绑定读到明文；GET 不触发。
- 缺头拦截：PUT/POST 且端点标注 `[ApiEncrypt]` 但无密钥头 → HTTP 200 + `{"code":403,"msg":"没有访问权限，请联系管理员授权"}`
  （源端语义，防未实现加密的前端调用加密接口）。
- 响应加密：`[ApiEncrypt(Response = true)]` → 缓冲响应体 → 新生成 AES 密钥（24 随机字节 Base64 = 32 字符）加密，
  密钥经 RSA 公钥加密随同一响应头归还，并补 `Access-Control-Expose-Headers` 供浏览器 JS 读取；前端持对应私钥解密。
- 密码学与 hutool 对齐：密文/密钥解码「全 Hex 按 Hex、否则 Base64」（`SecureUtil.decode`）；RSA-ECB/PKCS1（X509 公钥 / PKCS#8 私钥）；
  AES-ECB/PKCS7。旧请求流不可 Seek，读完即整体替换，禁止对 Kestrel 请求流强置 Position。
- 已标注端点：`/auth/login`、`/auth/register`、`/system/user/resetPwd`、`/system/user/profile/updatePwd`。
- 配置 `ApiDecrypt`（`ApiDecryptOptions`，SharedKernel.Options）：`Enabled`（禁用整链跳过）、`PublicKey`（响应加密公钥）、
  `PrivateKey`（请求解密私钥）。启用时启动期 `ApiCryptoKeyValidator` 校验公/私钥可导入，失败即拒绝启动。
  开发密钥为源端示例 RSA 对（appsettings.json，与 plus-ui 内置前端密钥配对，开箱兼容）；生产必须更换并移入
  user-secrets（docs §7.3 密钥治理）。
- 实现 `Api/Middleware/ApiCryptoMiddleware.cs`（无状态：构造注入 `IOptions<ApiDecryptOptions>` 单例，传统委托式中间件，不用 IMiddlewareFactory）；标记 `[ApiEncrypt]` 在 SharedKernel.Web（纯 BCL 元数据，操作日志/防重同类）。
  集成测试 `tests/RuoYi.IntegrationTests/ApiCryptoMiddlewareTests.cs`（离线，纳入门禁）。

## 事件与调度

- 集成事件在 Contracts/Events（OperLog/LoginInfo/Process），系统消费者在 Infrastructure/Notifications。
  **模块间通信只允许经 Contracts 集成事件（Mediator INotification），禁止跨模块直接引用、禁止直写他模块表。**
- 调度：Quartz 经 `AddRuoYiScheduling(config, [typeof(Program).Assembly, .. moduleAssemblies])` 装配
  （Api 管理端 ManageOnly，JobWorker 执行端；RAMJobStore 默认 / AdoJobStore 按 `Scheduling:UseAdoStore`）。
  模块 Job：继承 `RuoYiJob`（Infrastructure）+ `[JobExecutor]`（Contracts）+ 注入 Contracts 语义接口
  （IJobRetryPolicy/IBroadcastRouter/IInstanceRegistry/IMapReduceExecutor）；执行器由注册表自动 AddTransient，模块不重复注册。

## 推送与站内消息（/resource/message，对应源 common-push，docs §5.9/1.10）

- 契约在 `Contracts/Push`：`IPushSessionManager`（SSE 会话操作 + 主题发布）、`IMessageService`（跨模块消息服务，
  工作流/扩展模块发站内消息的唯一入口，**禁止直写 sys_message 表**）、`PushPayload`/`PushDto`/`PushType`/`PushSource`。
  主题总线端口 `IPubSubBus` 在 `Contracts/Caching`（负载为字符串，序列化由调用方负责）。
- 实现分层：`Infrastructure/Caching/RedisPubSub`（订阅/发布）+ `Application/System/SysMessageService`
  （Send* 不落库直发当前节点；Publish* 先落库 sys_message → 回填 MessageId → 主题广播；分类/标题按
  notice/workflow/system 解析，LLM 消息排除消息盒子）+ `Api/Push/SseSessionManager`（SSE 会话，宿主持有）。
- 会话语义：按 (userId, token) 登记当前节点；同 token 重连踢旧连接（旧连接收 `event:message data:"kicked"`）；
  心跳注释帧默认 60s（Message:HeartbeatIntervalSeconds），写失败即摘除失效连接；
  主题 `global:message`（Message:Topic）跨节点广播，UserIds 为空即全员广播，本节点发布经订阅回送（源端同语义）。
- 端点：`GET /resource/message`（SSE 建立，token 走 Query，`[SseEndpoint]` 豁免 R 包装门禁）、
  `GET /resource/message/close`；消息盒子读侧 `GET /resource/message/box`（SysMessageController）。
- 装配：Infrastructure 注册 `IPushSessionManager → NullPushSessionManager` 兜底（JobWorker/测试组合可解析），
  Api 组合根 `Replace` 为 `SseSessionManager`（单例 + IHostedService）；`AddSysNoticeCommandHandler` 保存公告后
  经 `IMessageService.PublishAllAsync` 广播公告摘要（字典标签 + noticeId 回填 + 路径 `/system/notice?noticeId=`）。

## 新增扩展模块（照抄 module-refactor-plan §5）

一个模块 = 一个程序集 `modules/RuoYi.Modules.{Module}/`，内含全部层次：
Domain/（聚合+事件）、Dtos/、Application/（Commands/Queries/Validators/Ports）、
Persistence/（仓储+映射贡献者）、ReadModels/、Notifications/、Jobs/（可选）、Controllers/、
`{Module}Module.cs`（`public static Assembly Assembly` + `AddRuoYi{Module}Module(IServiceCollection)`）、csproj。

宿主接线（每个宿主：csproj 加 1 个 ProjectReference + 清单加 1 项 + 1 行装配调用；Api 另加 1 行 ApplicationPart）：

```csharp
var moduleAssemblies = new[] { DemoModule.Assembly, ProjectModule.Assembly };  // 映射/调度/ApplicationPart 共用
builder.Services.AddRuoYiProjectModule();
// Api：AddControllers(...).AddApplicationPart(ProjectModule.Assembly)
// 双宿主：AddRuoYiInfrastructure(config, moduleAssemblies) / AddRuoYiScheduling(config, [typeof(Program).Assembly, .. moduleAssemblies])
```

约束：模块名（Pascal）不得与模块内实体类名同名（根命名空间冲突 CS0118）；FluentValidation 校验器在模块装配扩展中注册；
模块测试项目随模块走（自装 Mediator.SourceGenerator，参考 tests/RuoYi.Modules.Demo.Tests）。
裁剪 = 删宿主 ProjectReference + 清单项 + 装配行（Api 另删 ApplicationPart）+ 删模块测试项目。

## 代码生成（/tool/gen）

- 模板在 `Application/Tool/Templates/GenTemplates.cs`（16 套：模块全切片 + csproj + 装配扩展 + 前端 + SQL），
  上下文派生在 `GenCodeRenderer.ToModel`（FormFields 去审计/version 列；del_flag → LogicalDeleteEntity）。
- 渲染器 `PlaceholderTemplateRenderer`：`{{Path}}` 取值 + each/if/unless 嵌套 + 循环变量 @index/@first/@last；
  **不支持 {{else}}**，分支一律写 if/unless 对。
- 产物路径即模板字典键（随模型渲染）；验收标准：产物拷入 modules/ + 宿主接线即可编译运行。
- 已知限制：读侧查询暂 EQ 语义（LIKE/BETWEEN 未实现）；前端模板 TsType/IsDateTime/HtmlTypeIs* 字段未派生。

## 工程约定

- 注释、日志、用户可见错误文案用中文；file-scoped namespace、`sealed`、Command/Query 用 `sealed record`、主构造函数。
- 包版本只写在 `Directory.Packages.props`（CPM）；csproj 用无版本 `<PackageReference>`。
- 版本锁定：FreeSql 3.5.311、Mediator 3.0.2、xUnit 2.9.x、System.IdentityModel.Tokens.Jwt 8.19.2。
- 改动收尾必须四套门禁全绿（ArchTests/UnitTests/Modules.Demo.Tests/离线 IntegrationTests）。