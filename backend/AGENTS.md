# AGENTS.md — MudAdmin 后端

Java **RuoYi-Vue-Plus → .NET 10** 重写后端，采用 DDD + CQRS（Mediator）+ FreeSql 组合，前端在 `../frontend`。
架构决策与详细设计记录在 `../docs/`（见文末「文档索引」）；本文只提供 LLM 理解与导航代码库所需的骨架约定。

## 技术栈

**版本号不写在这里**：唯一来源是 `Directory.Packages.props`（CPM），本文只记选型与不可替换的约束。需要版本时读该文件，不要从文档抄。

| 领域        | 选型                                                                                                                   |
| ----------- | ---------------------------------------------------------------------------------------------------------------------- |
| 语言/运行时 | C# / .NET 10（多目标 `net10.0;net11.0`；file-scoped namespace、`sealed record`、主构造函数）                           |
| ORM         | FreeSql（显式实体映射，禁止隐式建表/命名转换）                                                                         |
| CQRS/事件   | Mediator（源生成器自动发现 Handler）                                                                                   |
| 缓存/分布式 | Redis（SE.Redis）单一连接复用 + HybridCache 二级缓存（仅数据权限部门子树；翻译/字典走 `ICacheStore`）                  |
| 认证        | JWT + Redis 会话 + BCrypt（兼容 hutool `$2a$` 存量哈希）                                                               |
| 调度        | Quartz.NET（Api 管理端 + JobWorker / AiWorker 双执行端，物理隔离的两套具名调度器）                                     |
| 推送        | SSE + Redis Pub/Sub（跨节点广播）                                                                                      |
| 集成        | MQTTnet（MQTT 客户端）+ IP2Region.Net（xdb 离线库）                                                                    |
| 校验        | FluentValidation（用例级管道）                                                                                         |
| AI          | Microsoft Agent Framework（Agent + Workflows）+ Microsoft.Extensions.AI + MCP C# SDK（服务端/客户端）+ OpenAI 兼容端点 |
| 日志        | Serilog                                                                                                                |

## 解决方案结构

```
MudAdmin.slnx
├── framework/
│   ├── MudAdmin.SharedKernel/     # 领域原语 + R<T>/PageResult + 纯标记特性 + 横切纯件（零 Web 框架依赖）
│   ├── MudAdmin.Api.Contracts/    # 跨模块契约：DTO/端口/集成事件/分页/调度抽象（零基础设施包）
│   ├── MudAdmin.Domain/           # 系统域聚合（System/Tool/Shared）
│   ├── MudAdmin.Application/      # 系统模块用例：Command/Query + Handler + 管道 Behaviors
│   ├── MudAdmin.Infrastructure.Abstractions/ # 模块唯一可引用抽象：映射 SPI/排序/数据权限/MudAdminJob/安装种子/翻译基类
│   ├── MudAdmin.Persistence.FreeSql/ # 适配器：FreeSql 配置/仓储/读模型/发件箱收件箱/安装状态
│   ├── MudAdmin.Caching.Redis/    # 适配器：Redis + HybridCache + ICacheStore
│   ├── MudAdmin.Documents/        # 适配器：文档统一入口（Excel/Word/PDF，NPOI 只在 Excel/ 子目录）
│   ├── MudAdmin.Identity/         # 适配器：JWT/BCrypt/社交登录/安全治理/登录用户构建
│   ├── MudAdmin.AI/               # 适配器：Agent Framework / M.E.AI / MCP（用量/偏好/看板归 Persistence，Ai 不依赖 FreeSql）
│   ├── MudAdmin.Platform/         # 适配器（仅 Web）：通知/MQTT/IP 定位/邮件短信/翻译/推送/健康检查
│   ├── MudAdmin.Platform.Scheduling/ # 适配器：Quartz 具名调度/执行器注册表/自研语义/系统清理 Job（Api + 两执行端）
│   ├── MudAdmin.Platform.Storage/ # 适配器：OSS provider/文件存储/存储启动诊断（Api + 两执行端）
│   ├── MudAdmin.Hosting/             # 宿主共享内核：配置加载与自检/可观测/权限内核/字段加密/CurrentUserAccessor/执行端端口兜底与组合根
│   ├── MudAdmin.Seeding/          # 种子引擎：种子声明/校验/幂等落库/启动补种/演示数据（依赖 Persistence.FreeSql）
│   └── MudAdmin.Install/          # 安装向导：五步向导/探针/配置覆盖写/安装状态/热加载（依赖 Seeding/Hosting/Caching/Scheduling）
├── modules/Demo/ # 纵向切片模块样板（新增扩展模块照此范式）
├── modules/Workflow/ # 工作流模块（warm-flow 移植，引擎为纯门面；详见「扩展模块范式」末节）
├── hosts/
│   ├── MudAdmin.Api/              # 薄宿主：MVC 控制器 + 认证/过滤器/中间件 + JSON 管线 + 组合根
│   ├── MudAdmin.AppHost/          # Aspire 开发编排
│   ├── MudAdmin.JobWorker/        # Quartz 执行宿主（mudadmin / QRTZ_，与 Api 共用装配）
│   └── MudAdmin.AIWorker/         # AI 索引执行宿主（mudadmin-ai / QRTZ_AI_，只跑知识库任务）
└── tests/                      # 架构门禁 / 单元 / 集成 / 模块测试
```

**基础设施拆分（已落地，见 `../docs/需求说明-01-系统基础设施.md`；程序集边界以本文「分层」节为准）**：原 207 文件 / 44 包的单一 `MudAdmin.Infrastructure` 已拆为 **1 个抽象程序集** `MudAdmin.Infrastructure.Abstractions`（ORM 无关的映射/种子契约、排序/数据权限、`MudAdminJob`、翻译基类）+ **8 个适配器**（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Platform.Scheduling / Platform.Storage）+ **宿主共享内核** `MudAdmin.Hosting`（配置/可观测/权限/加密/执行端组合根）+ **种子引擎** `MudAdmin.Seeding` + **安装向导** `MudAdmin.Install`（Web 装配回归 `MudAdmin.Api`，不新增独立组合程序集）。`MudAdmin.Documents` 是**文档能力统一入口**（Excel/Word/PDF 等，NPOI 只占 `Excel/` 子目录），不是 Excel 专用程序集。模块**禁止**引用任何适配器与组合根，只允许引用 `MudAdmin.Infrastructure.Abstractions`（`InfrastructureBoundaryTests` 白名单门禁强制）。`MudAdmin.AI` 不再依赖 FreeSql/Persistence：AI 用量/偏好与看板实现在 `Persistence.FreeSql`，日界窗口 `AiUsageWindows` 在 `Application.Ai`；Web 宿主 `MudAdmin.Api` 的 `AddMudAdminInfrastructure` 只装配 Persistence/Caching/Identity/Platform，`Documents`/`Ai` 默认由 Web 宿主显式装配；JobWorker 不加载这两者，AiWorker 显式加载（执行端缺失端口用 Hosting 的 Null 兜底）。

三个宿主（`MudAdmin.Api`、`MudAdmin.JobWorker`、`MudAdmin.AIWorker`）是组合根：注册 Mediator，调用 `AddMudAdminApplication / AddMudAdminScheduling`，并**直接引用**各扩展模块完成装配。Web 宿主调 `AddMudAdminInfrastructure`（= `AddMudAdminWorkerInfrastructure` 超集 + Identity/Platform/Install）；执行端调 `AddMudAdminWorkerInfrastructure` + `AddMudAdminStorage`，**不加载** Identity/Platform（JobWorker 只用 Workflow/DocumentLibrary；AiWorker 额外加载 Ai/Documents/AiKnowledge），其余缺失端口由 Hosting 集中 Null 兜底（调用即抛「当前宿主未启用」）。

## 分层与依赖方向（ArchTests 强制，违规即测试红）

```
            MudAdmin.SharedKernel            ← 领域原语底座
            /                  \
   MudAdmin.Api.Contracts    MudAdmin.Domain    ← 平级：契约(接口/DTO) 与 聚合 互不依赖
            \                  /
          MudAdmin.Application                ← 用例层（Command/Query/Handler/Behaviors）
                    |
          MudAdmin.Infrastructure.Abstractions  ← 模块可引用抽象（无适配器依赖）
                    |
   8 个适配器（Persistence.FreeSql/Caching.Redis/Documents/Identity/Ai/Platform/Platform.Scheduling/Platform.Storage）
                    |
          MudAdmin.Hosting（宿主共享内核：配置/可观测/权限/加密/执行端组合根）
                    |
          MudAdmin.Api 的 Web 装配（WebInfrastructureExtensions：Hosting + Identity/Platform + 种子资产）
                    |
   MudAdmin.Api / JobWorker / AiWorker（宿主）  +  MudAdmin.Modules.*（纵向切片，宿主直接引用）
```

| 程序集                      | 定位                                                                                                     | 禁止                                                               |
| --------------------------- | -------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------ |
| SharedKernel                | 领域原语、标记特性、异常、Options                                                                        | 任何 MudAdmin.\* 业务引用、ASP.NET Core、ORM                       |
| Api.Contracts               | 端口与 DTO 的契约层                                                                                      | ORM/Redis/ASP.NET Core、MudAdmin.Domain                            |
| Domain                      | 系统聚合，持有业务不变量                                                                                 | 上层、Contracts、端口、ORM、`System.Data`                          |
| Application                 | 用例（Command/Query/Handler/Validators）+ Behaviors                                                      | ORM、Redis、ASP.NET Core、Infrastructure                           |
| Infrastructure.Abstractions | 模块/适配器共用的抽象与最小基础库（映射 SPI、`MudAdminJob`、翻译基类、安装契约、`TokenCounter`）         | 任何具体适配器、组合根、Web 框架                                   |
| 适配器（8 个）              | Contracts/Application 端口的适配实现                                                                     | 其它适配器、组合根、MVC/Builder、`MudAdmin.Api`                    |
| MudAdmin.Hosting            | 宿主共享内核：配置加载与自检/可观测/权限内核/字段加密/`CurrentUserAccessor`/非 Web 端口兜底/执行端组合根 | Identity/Platform/Documents/Ai 适配器、MVC/Builder、`MudAdmin.Api` |
| Seeding                     | 种子引擎：声明/校验/幂等落库/启动补种/演示数据                                                           | 适配器（Persistence.FreeSql 除外）、组合根                         |
| Install                     | 安装向导：向导/探针/配置写/状态/热加载                                                                   | 适配器（Seeding/Hosting/Caching/Scheduling 除外）、组合根          |
| MudAdmin.Modules.\*         | 完整纵向切片模块                                                                                         | MudAdmin.Domain/Application、宿主命名空间、其他模块、适配器        |

要点：

- 核心程序集（除宿主）禁止引用任何 `MudAdmin.Modules.*`；宿主是唯一组合根，必须直接引用模块（Mediator 源生成器不扫描传递引用）。
- 模块间通信只允许经 Contracts 集成事件（Mediator INotification）：**禁止跨模块直接引用、禁止直写他模块表**。
- 宿主边界判定用专属命名空间（`Api.Controllers/Filters/Middleware`），避免 `MudAdmin.Api` 前缀误命中 Contracts。
- **模块引用面（拆分后由 ArchTests 白名单门禁强制）**：`MudAdmin.Modules.*` 只允许引用 SharedKernel、Api.Contracts 与 1 个抽象程序集 `MudAdmin.Infrastructure.Abstractions`（见上），禁止引用任何适配器、`MudAdmin.Hosting` 或 `MudAdmin.Infrastructure`；模块的映射、排序、数据权限、Job 基类、安装种子、翻译基类全部走该抽象程序集。
- **抽象程序集允许的基础库是白名单，不是"零厂商包"**：`FreeSql`（读模型/映射 SPI 签名）、`Quartz`（Job 基类）、`Mediator.Abstractions`、`Microsoft.ML.Tokenizers`（`TokenCounter` 唯一实现）。新增基础库必须在 `InfrastructureBoundaryTests.PackageFamilies` 登记所有者，否则任何程序集都能悄悄加包。`MudAdmin.AI` 是唯一允许引用该抽象程序集的适配器（共用 token 计数口径，见 `AdapterReferences[Ai]`）。

## 核心架构模式

### CQRS（Mediator，Scoped 生命周期）

- 写：`Application/{模块}/XxxCommands.cs` 定义 `sealed record` Command + Handler，Handler **只依赖端口**；
  需要事务的写命令必须标 `ITransactionalCommand`（Contracts/Commands），否则事务管道忽略。
- 读：Query 定义在 Application，**`IQueryHandler` 实现必须在 Persistence.FreeSql/ReadModels 或模块 ReadModels**（FreeSql ISelect → DTO 直出）；
  Application 内禁止出现查询实现与 FreeSql/ISelect 签名。
- 管道顺序（`ApplicationExtensions` 注册，先注册者为外层）：Validation → Transaction → Handler。
- 展示/缓存回填类只读路径用 `ISysXxxReader`（Application 定义端口、ReadModels 实现）；写仓储只做聚合加载/保存。

### DDD

- 聚合 `: LogicalDeleteEntity/AuditableEntity, IAggregateRoot`；不变量写在工厂/领域行为（抛 `DomainException` → 601），
  Handler 禁止逐字段装配实体；属性 setter 仅为 ORM 映射存在。
- 领域事件 `record XxxEvent : DomainEvent`，**必须存在消费者**（系统事件在 Platform/Notifications，模块事件在模块内）；宿主通过 `NotificationPublisherType = IdempotentNotificationPublisher` 统一做 Inbox 幂等。消费者内部直接 `IPublisher.Publish` 复用外层事务与去重，不再单独包装；纯日志/外部 I/O 消费者标 `[SkipInbox]` 并自行保证幂等。
- 派发时序：仓储保存后 `AggregateEvents.MarkSaved(aggregate)` → 根提交前写 `domain_event_outbox`（同事务）→ 提交后立即 `IPublisher.Publish`，失败保留待中继重试；回滚丢弃、不写发件箱。
- 跨进程：实现 `IIntegrationEvent`（SharedKernel）的领域事件在进程内分发**之后**另经 `IIntegrationEventTransport`（Contracts/Messaging）投递；
  默认注册空实现（零行为变化），实现只允许放 `Platform/Messaging`（ArchTests 门禁）。见 `../docs/需求说明-01-系统基础设施.md` §FR-4。
- 仓储端口：系统在 `Application/System/Ports`（实现于 Persistence.FreeSql/Persistence/Repositories），模块在 `Application/Ports`；
  更新必须乐观锁 CAS（WHERE version = 期望值，0 行 → `ConcurrencyConflictException`）。
- 值对象仅在存在真实不变量时引入，禁止为演示造 VO。

### 端口与适配器

- 跨多模块/层消费的端口放 Contracts：Caching、Context（ICurrentUser/IClientInfo）、Auth、Security（密码/数据权限）、
  Persistence（IUnitOfWork）、Documents（Excel/Word/PDF 文档端口）、Notifications、Push、Translation、Scheduling 编写抽象。
- 仅内部使用的接缝留在所属适配器内（如 Platform 的 EncryptorManager、Identity 的 ILoginUserBuilder），不对外暴露。
- 跨模块只读目录：`ISystemDirectory`（`Contracts/Directory`，实现于 `Persistence.FreeSql/Directories`）是模块读取
  用户/角色/岗位/部门的唯一入口（工作流设计器办理人选择）；模块不得直接引用 `MudAdmin.Domain` 的系统聚合。
- 模块可引用面：`AggregateEvents`/`DataScopeType` 在 SharedKernel；实体映射 SPI、`OrderByMapper`、
  `ApplyDataPermissionAsync`、`MudAdminJob`、安装种子契约、翻译 Provider 基类统一在 `MudAdmin.Infrastructure.Abstractions`。
  适配器只由宿主与组合根引用；`Documents`/`Ai` 由 Web 宿主与 AiWorker 显式装配，JobWorker 不加载。

### 事务

- 唯一开关：`TransactionPipelineBehavior`（仅 `ITransactionalCommand`）→ `IUnitOfWork`（FreeSqlUnitOfWork）→ Scoped `UnitOfWorkManager`。
- 仓储/读侧注入 Scoped `IFreeSql`（UnitOfWorkManager.Orm 代理），按调用自动加入当前事务（async 安全、读己之写）。
- 仓储写成功后调用 `AggregateEvents.MarkSaved(entity)` 登记聚合（环境注册表），**仓储不得构造注入 `IUnitOfWork`**（ArchTests 门禁）。
- 根提交前先入队发件箱、再 Commit；提交后卸载环境并立即派发，失败行由 `DomainEventOutboxRelay` 指数退避重试（至少一次）。顶层消费者由 Inbox 自动去重（`sys_event_inbox`），`[SkipInbox]` 消费者自行保证幂等。发件箱/收件箱表由 CodeFirst 自动同步创建（`UseAutoSyncStructure(true)`），无需手工建表。
- Dispose 兜底回滚；**禁止 `IAdo.Transaction(Action)` 包裹异步代码**（线程本地事务 async 续体丢失）。

### 依赖注入治理

- **单一有效描述符**：真实实现覆盖 Null 兜底必须 `RemoveAll<T>() + Add...`（或 `Replace` 且确认唯一旧描述符）；禁止追加第二个同服务类型描述符并依赖注册顺序。违反由宿主组合根 DI 契约测试红（`tests/MudAdmin.IntegrationTests/Workers/HostCompositionDiTests.cs`）。
- **生命周期**：单例禁止解析作用域服务，后台/单例需要作用域能力一律注入 `IServiceScopeFactory`。`INotificationPublisher` 必须 Scoped、`IRedisReconnectHandler` 必须 Singleton，由两个宿主的 `HostCompositionGuard.ValidateDiInvariants()` 在启动期断言（`WorkerInfrastructure` 的 Null 兜底只服务未装配该能力的宿主，真实实现所在适配器负责移除，不得反向追加）。
- **工厂盲区**：工厂闭包内的 `GetRequiredService` 不参与 `ValidateOnBuild`，每个关键工厂端口都要有解析冒烟断言；手工 `new` 工厂优先改为 `ActivatorUtilities`/类型注册。
- **服务定位**：`IServiceProvider` 构造注入只允许动态键控解析、显式解环、托管/启动引导三类，新增必须在 `ServiceProviderInjectionArchitectureTests` 白名单登记理由，否则 ArchTests 红。
- **组合根**：宿主服务装配固定在 `hosts/MudAdmin.Api/Composition/ApiCompositionExtensions.cs` 与 `hosts/MudAdmin.Worker/Composition/WorkerCompositionExtensions.cs`（顺序：模块 → 基础设施 → 能力适配器 → 宿主表示层），`Program.cs` 只保留配置加载、认证/管道与 `Build()`；组合级 DI 测试复用同一入口。

## 请求处理管道（MudAdmin.Api）

中间件顺序的**唯一来源是 `Program.cs`**，完整列表见 [README §请求处理管道](README.md#请求处理管道)。四条不可调换的约束：

- `UseForwardedHeaders` 在最外层（早于异常处理），否则取不到真实客户端 IP。
- `UseRouting()` 必须显式提前到 `UseApiCrypto()` 之前 —— `[ApiEncrypt]` 判定依赖已解析端点。
- 认证 → clientid 校验 → 授权 → 当前用户作用域 顺序固定；限流 / 防重复提交 / 操作日志 / 敏感词都在认证之后（要取登录用户）。
- HTTPS 跳转、CORS、请求本地化受配置开关控制，关闭时**整段不注册**（不是注册空策略）。

其余过滤器与响应约定：

- MVC 全局过滤器：`GlobalExceptionFilter` + `PermissionAuthorizationFilter` + `TranslationResultFilter`；
  授权/中间件阶段的兜底统一由 `GlobalExceptionHandler` 输出 R 错误体。
- **授权过滤器内禁止抛异常**，必须走 `context.Result = ObjectResult(R.Fail(...))`。
- Controller 一律显式返回 `R<T>`（文件下载、SSE 端点豁免）；未登录响应约定 HTTP 200 + `{"code":401,...}`。
- 全局 JSON：camelCase、忽略 null、long→string、时间 ISO 8601（时刻带 `Z`/偏移、日历日期无偏移）、`[Sensitive]` 脱敏；
  `[Translation]` 由过滤器写响应前批量回填（按类型键分组一次调用，N+1 消除，失败仅记日志）；序列化回调内禁止访问数据库。
  字典翻译每响应每字典类型只取一次整份字典后在内存映射；ID 类翻译（用户账号/昵称/部门/OSS/模块扩展）按
  `trans:{typeKey}:{id}` 做批量缓存（正缓存 60s、负缓存 30s，配置节 `Translation:Cache`，故障自动降级直查），
  用户/部门/OSS 写命令通过 `ITranslationCacheInvalidator` 精确失效，旁路写入最长 TTL 后收敛；
  清理入口在缓存管理页的 `trans` 目录。`TranslationCacheOptions.Enabled=false` 可整体关闭。
- OpenAPI：全量 `v1` 文档 + 6 分组（`MudAdmin.Api/OpenApi/OpenApiGroupExtensions.cs`，auth / system / resource / workflow / document / tool）；
  新增控制器必须落入某个分组，否则 `ContractTests` 的分组覆盖用例直接红。
- 可观测：`AddMudAdminObservability`（Infrastructure，Api/JobWorker/AiWorker 共用）注册 ActivitySource/Meter `MudAdmin` 与
  ASP.NET Core/HTTP/Runtime 埋点；配置节 `Observability`（Enabled/ServiceName/ConsoleExporter/OtlpEndpoint）控制开关与服务名，
  默认只采集不导出，`OtlpEndpoint` 留空时回退环境变量 `OTEL_EXPORTER_OTLP_ENDPOINT`。
  Serilog 经 `TraceIdEnricher` 给全部日志事件附加 `TraceId`（同 `Activity.Current`，trace/日志互查），请求日志再补 `UserName`；
  各宿主挂独立 error 文件 sink（`logs/{api,jobworker,aiworker}-error-.log`）。
- 健康检查：`/health` 静态存活探针（不触库，供负载均衡摘流）；`/health/ready` 就绪探针按 tag `ready` 过滤
  （DB 由 Persistence.FreeSql、Redis 由 Caching.Redis、MQTT/RabbitMQ 由 Platform 注册），依赖故障返回 503 + 明细 JSON。
- 调度日志落库：`MudAdminJob.Execute` 在 finally 写 `sys_job_log`（成功/失败/取消三路），`JobAuditTriggerListener` 补 misfire 痕迹，
  `JobLogCleanJob` 按保留期清理；查询/清理经 `/monitor/jobLog/*`（权限 `monitor:jobLog:list`/`remove`，菜单“调度日志”）。
- 纯日志消费者标 `[SkipInbox]` 自保幂等（跳过收件箱事务）：`OperLogNotificationHandler`、`LoginInfoNotificationHandler`（Platform/Notifications）。

## 横切关注点

### 认证与会话

- JWT（JwtBearer）+ Redis 会话双重校验：`OnTokenValidated` 经 `IRequestUserResolver`（Identity）加载会话并交接 `LoginUser`，
  `CurrentUserScopeMiddleware` 写 `CurrentUserAmbient`（AsyncLocal 契约层）并在请求结束清理；业务代码注入 `ICurrentUser`。
- `ITokenService` 只签发；refresh 单次使用 + 兑换轮换；`RevokeAsync` 同时清会话与 refresh（登出唯一入口）。
- 密码 `IPasswordVerifier`（BCrypt，兼容 hutool 存量）；不使用 ASP.NET Core Identity 管线。
- 第三方登录 `ISocialAuthProvider`（Identity/Social）：OAuth2 声明式平台目录 + 通用标准流程兜底，配置节 `JustAuth`。

### 数据权限、审计与操作日志

- 写操作（Update/Delete）必须叠加 `ApplyDataPermissionAsync`，不可见行等价于不存在（防 IDOR）。
- 审计字段、雪花主键、del_flag 由全局 AOP/过滤器处理；Version 由仓储 CAS 维护。
- 超管判定唯一来源 `LoginUser.IsSuperAdmin`。
- 操作日志：写操作与业务 GET 都必须动作级 `[OperLog]`（查询用 `BusinessType.Other` + 精确 `Action`，GET 查询串脱敏后落 `oper_param`）；类级标注只覆盖写操作；安装向导/验证码/SSE 豁免；`ArchTests` 与工作流模块测试双重门禁。

### 持久化

- 实体映射显式声明：系统在 `Persistence/EntityMappings/System{域}EntityMappings.cs` 按域一文件一个 `FreeSqlEntityMappingsContributor`，模块实现 `IEntityMappingContributor`；禁止把多域塞回同一 partial 块。
  `ConfigureEntityMappings` 启动时统一 Validate（表/列/主键齐全），漏配即失败。`UseAutoSyncStructure(true)`：表/列/索引由映射经各数据库 Provider 自动同步。
- 模块表必须含基类审计列全集；分页排序必须经 `OrderByMapper` 白名单校验，禁止前端字符串直接当列名。
- 跨表存在性下推：**禁止把外部 `ISelect<T>` 或 `Expression<Func<T,bool>>` 变量嵌入另一个查询的 `Any()`**——FreeSql 3.5.312 会把内部 Where 条件绑定到外层表别名，生成恒假 SQL 并静默返回空集；必须由模块内表达式组装器（如 `MudAdmin.Modules.AiKnowledge` 的 `AiKnowledgeVisibilityPushdown.Exists`）在同一条内联 lambda 内重建子查询。守护：`AiKnowledgeOpsSqliteTests` 区分布数据集断言（人工检查其他模块复用同一形态）。
- 读写分离：`FreeSql:SlaveEnabled=true` 且配置 `SlaveConnectionString` 时，仅**可接受复制延迟**的读模型
  （操作日志/登录日志等）注入 `ReadOnlyDatabase`——无事务走从库、事务中自动回退主库（读己之写）；
  权限、会话、写前校验等必须继续注入默认 `IFreeSql`（主库），不得为"减轻主库压力"滥用从库。

### 调度（Quartz）

- `AddMudAdminScheduling(config, executorAssemblies)`：Api 为管理端（ManageOnly，只注册执行器元数据），
  JobWorker / AiWorker 为执行端；RAMJobStore 默认 / AdoJobStore 按配置切换，`Scheduling:Broadcast` 可切 RabbitMQ 跨实例广播。
- 双执行端物理隔离（docs/需求说明-01-系统基础设施.md §9.5.3）：各端必须显式声明互不相同且与建表脚本一致的
  `SchedulerName` + `TablePrefix`（JobWorker=`mudadmin`/`QRTZ_`，AiWorker=`mudadmin-ai`/`QRTZ_AI_`）；
  Api 经 `AddMudAdminSchedulingMirror` 只读镜像 AiWorker 调度器，`AggregatingJobScheduler` 跨两套调度器聚合
  列表并按执行器名路由触发/暂停；`Scheduling:InstanceRole` 区分心跳角色（api/worker/ai-worker），
  概览 `workerStatus` 只统计 `role=worker`（AI 状态位为 FR-6.15 可选优化）。
- 模块 Job：继承 `MudAdminJob`（Infrastructure.Abstractions）+ `[JobExecutor]`（Contracts）+ 注入 Contracts 语义接口
  （重试/广播/实例注册表/MapReduce）；执行器注册表自动注册 Job 到 DI，模块不需要重复注册。

### 推送与站内消息

- 契约在 `Contracts/Push`：`IPushSessionManager`（SSE 会话与主题发布）、`IMessageService`（跨模块发消息唯一入口，**禁止直写 sys_message 表**）。
- 实现分层：Caching.Redis `RedisPubSub`（主题总线）→ `SysMessageService`（落库 + 回填 MessageId + 广播）→
  Api `SseSessionManager`（宿主持有 SSE 会话，端点 `/resource/message`）；`NullPushSessionManager` 兜底非 Web 宿主。
- 凭证：前端用 `fetch` 流式读取 SSE，访问令牌走 `Authorization` 请求头（**不进 URL**）；`clientid`/`connectionId` 走 Query。
  `/resource/message/close` 已下线 —— 关闭由客户端 abort 触发 `RequestAborted` 收口，登出由 `session-revoked` 广播联动。
- 会话语义：按 `(userId, connectionId)` 登记；**同 connectionId 重连幂等替换**（旧连接收 `kicked`），**不同 connectionId 并存**
  （多标签互不踢线）；`connectionId` 缺省退化为按 token 登记（同令牌只保留一条）。移除一律实例比对，禁止按 key 盲删。
- 关闭语义：每个 `SseClient` 自持关闭令牌，踢线/撤销/写失败/客户端断开/停机都只发信号，控制器在 `WaitForCloseAsync()` 收口；
  写帧使用连接令牌（不随业务请求取消），写失败自动关闭连接。
- 线协议：业务帧 `[id: messageId]event: message`（`data.messageId` 为字符串，`timestamp` 为数字），控制帧 `event: kicked` / `event: revoked`（data 为 `{"reason":"..."}`），
  心跳/建连走注释帧 `: heartbeat` / `: connected`。
- 控制帧语义：`kicked`（同标识替换 / `too-many-connections` 超限淘汰）**只停本页推送**，不得触发登出；
  只有 `revoked`（登出/强踢/停用/改密/令牌过期）才走登出。登出会把令牌撤销广播给全部标签与节点，
  误用 `kicked` 登出会导致"多标签互相顶替 → 整账号掉线"。
- 配置节 `Message`：`Enabled`（false=不连 Redis、不跑心跳、端口回落空实现、端点返回业务错误）、`HeartbeatIntervalSeconds`、
  `MaxConnectionsPerUser`（0=不限，超限淘汰最早连接）、`RevalidateOnHeartbeat`/`RevalidateIntervalSeconds`
  （心跳期复验会话，覆盖广播丢失与令牌自然过期；复验异常不关连接）。
  跨节点广播主题 `global:message` 是跨端硬契约（`SseSessionManager` 常量），不可配置。
- 发布降级：主题未就绪或发布失败 → 本节点投递并记 Warning，异常不外抛（消息已落库，推送是旁路能力）。
- 撤销链路：登出必须走 `IUserSessionManager.RevokeByTokenAsync`（撤销 + refresh 清理 + `session-revoked` 广播一次完成）。

### JSON 序列化

- 唯一来源 `MudAdmin.SharedKernel.Serialization.JsonDefaults`：`Web`（前端/进程间，省略空值）、`Storage`（落库往返，保留空值）、`LocalFile`（本地文件，缩进 + 中文不转义）；需要附加开关用 `CreateWeb/CreateStorage/CreateLocalFile`。
- 调用点禁止 `new JsonSerializerOptions(...)`；哈希缓存/Redis/SSE/工作流/安装器等旁路同样传入配置档。表示层（HTTP 输出/MVC）由 `MudAdminJsonOptions` 统一追加长整型字符串化、日期格式与脱敏。
- 共享三档**不设置** `DictionaryKeyPolicy`（任意键字典会被改名）；只有表示层输出管道启用字典键驼峰。
- 超过 JS 安全整数的 long 对外必须是字符串：HTTP 走 `LongToStringConverter`；SSE/Redis 旁路在契约属性上标注同一转换器（`PushPayload.MessageId`）。
- 白名单仅限 MCP 协议报文、工作流 `JsonElement` 解析、安装器读取外部配置；门禁 `JsonSerializationArchitectureTests` 会扫描源码并在新增违规时失败。

### 集成能力（IP 归属地 / MQTT）

- IP 归属地：`IIpLocationService`（Platform/Integration/IpLocation）移植源 `AddressUtils` + `RegionUtils`（内网/非法分类、
  xdb 查询、`0` 占位替换）；xdb 与源端同源（`MudAdmin.Api/ip2region_v4.xdb`，随输出目录发布），缺失/损坏只降级"未知"。
  配置节 `Ip2Region`；`LoginUserBuilder` 回填 `Ipaddr/LoginLocation/Browser/Os`，登录/操作日志消费者在 location 为空时按 IP 兜底。
- MQTT：跨模块只能注入 `IMqttPublisher`（Contracts/Mqtt）；连接/订阅由 Platform `MqttConnection`（MQTTnet 5，`IHostedService`）
  按配置节 `Mqtt` 维护，**默认 Enabled=false**，断线自动重连；禁止业务侧自行 new 客户端。

### API 接口加解密

- `[ApiEncrypt]`（SharedKernel.Web 纯 BCL 标记），悬挂在 `UseApiCrypto()` 中间件上，判定依赖 `GetEndpoint()`（故路由必须显式提前）。
- 请求解密：PUT/POST 携带密钥头（`encrypt-key`）即触发（与是否标注无关）——RSA 传 AES 密钥，
  AES-CBC/PKCS7 解密请求体（载荷 `Base64(IV ‖ CipherText)`，每次随机 IV）；载荷格式为 `Base64(IV ‖ 密文)`；
  标注端点缺头 → HTTP 200 + `{"code":403}`。
- **不提供响应加密**：前端只持公钥，私钥随 JS 分发时响应加密没有保密性，`ApiEncryptAttribute` 也没有 `Response` 属性。
  配置节 `ApiDecrypt` 只有 `Enabled`/`HeaderFlag`/`PrivateKey` 三个键，开发私钥仅放 `appsettings.Development.json`。

## 扩展模块范式

一个模块 = 一个程序集 `modules/{Module}/`，纵向切片自包含全部层次：
`Domain/`、`Dtos/`、`Application/`（Commands/Queries/Validators/Ports）、`Persistence/`（仓储 + 映射贡献者）、
`ReadModels/`、`Notifications/`、`Jobs/`（可选）、`Controllers/`、`{Module}Module.cs`（`Assembly` + `AddMudAdmin{Module}Module`）、csproj。

宿主接线三处：csproj ProjectReference、模块清单 `moduleAssemblies`（映射/调度/ApplicationPart 共用）、
调用模块装配扩展（Api 另有 `AddApplicationPart`）；裁剪 = 反向删除。约束：模块名不得与模块内实体类名同名；模块测试项目随模块走。
模块的 ProjectReference 只允许 SharedKernel / Api.Contracts + 抽象程序集 `MudAdmin.Infrastructure.Abstractions`（见 `../docs/需求说明-01-系统基础设施.md` §FR-15）；**不得引用适配器与 `MudAdmin.Infrastructure`**，也不得在模块内自行 new Redis/Excel/MQTT 客户端。

### 工作流模块（`Modules.Workflow`，最复杂的参考实现）

warm-flow 办理语义移植，覆盖分类 / 表达式 / 定义 / 设计器 / 查询 / 办理 / 事件等待与定时·消息启动 / 边界事件 / 监听器 / SpEL 命名 Bean / 表单与 `execute` / 超时自动审批 / 抄送与待办通知 / 着色 / 请假示例。

- **引擎是纯门面**（约 200 行，成员全为一行委派）。编排协作者在 `Application/Engine/`，按职责拆 12 个：`WorkflowTaskWriter`（待办/令牌写入与关闭）、`WorkflowNotifier`（状态回写与站内信）、`WorkflowTimeoutPolicy`（超时提醒/转办/兜底/挂起）、`WorkflowTaskMutationService`（改派/转办委派/加减签/认领）、`WorkflowNextTaskPlanner`（任务创建 + 边界/超时等待行 + 监听器派发）、`WorkflowInterventionService`（跳转/复活/版本迁移）、`WorkflowAdvancementService`（网关展开/汇聚/穿透抄送/终点判定）、`WorkflowEventWaitService`（事件触发/边界事件/超时派发）、`WorkflowInstanceLifecycleService`（终止/撤销/作废/挂起/变量）、`WorkflowTaskCompletionService`（办理/退回/拿回）、`WorkflowInstanceStarter`（人工/自动发起、触发器、定时消息启动）、`WorkflowSubProcessService`（子实例启动/父流程恢复/级联终止，实现 `IWorkflowSubProcessLauncher`）。
- **文件拆分惯例**：查询处理器一个 Handler 一文件；`FlowEngineRepository` 按实例/待办/事件等待/令牌拆 partial；`WorkflowFormRuleValidator` 按职责拆 6 个 partial 分块（静态入口不变）。
- **表单侧隔离**：表单用例只经 `Application/Ports/IWorkflowInstanceFacade` 调引擎。门禁 `WorkflowStructureArchitectureTests` 强制单文件 ≤600 行、引擎保持纯门面、表单侧零 `WorkflowEngine` 注入。

## 代码生成（/tool/gen）

模板在 `Application/Tool/Templates/GenTemplates.cs`，上下文由 `GenCodeRenderer.ToModel` 派生；渲染器 `PlaceholderTemplateRenderer`
支持 `{{Path}}` 取值与 each/if/unless 嵌套（**不支持 {{else}}**）；产物即模块范式代码，拷入 modules/ + 宿主接线即可运行。
模板改动后跑 `dotnet run --project tools/GenCompileSmoke`（或 `./tools/gate.ps1 -IncludeGenSmoke`）验证产物真编译。

## 常用命令

```powershell
./tools/gate.ps1                           # 交付门禁（Fast）：构建 + tests 下全部测试工程 + 离线 Component 集成
./tools/gate.ps1 -Coverage                 # Fast + 覆盖率采集与阈值校验（tools/coverage-thresholds.json）
./tools/gate.ps1 -Profile Full             # 发布前：Category=E2E + 覆盖率 + 代码生成冒烟
./tools/gate.ps1 -Profile Nightly          # 全量：双 TFM + Performance 用例
./tools/gate.ps1 -IncludeGenSmoke          # Fast 下额外验证代码生成产物可编译
./tools/coverage-report.ps1 -RawDir artifacts/coverage/raw/<runId>  # 单独合并某次采集并校阈值
```

门禁只看结果不看清单：`tests/**/*.csproj`（排除 `TestKit`）自动发现，新建测试工程不需要改脚本；
`ArchTests.TestSuiteManifestArchitectureTests` 反向校验工程与 `MudAdmin.slnx` 一致。
集成用例按 xUnit Trait 分层：`Category=Component`（离线，Fast）/ `Category=E2E`（Full）/ `Performance`（Nightly），
`Requires=Redis|MySQL|Docker|Qdrant|S3` 标记外部依赖。**缺环境的用例必须 `Skip.If(...)` 显式跳过**
（`Xunit.SkippableFact`，xunit 2.9.3 无内置 Skip），禁止 `if (!ready) return;` 冒充通过——跳过会进测试报告，假绿不会。

```powershell
dotnet run --project tools/GenCompileSmoke # 单独跑生成物编译冒烟（--keep 保留产物）
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests          # 架构门禁，改动收尾必须全绿
dotnet test tests/MudAdmin.ContractTests      # 契约门禁：OpenAPI schema diff + 黄金报文 + 权限目录（允许新增、禁止变更）
dotnet test tests/MudAdmin.UnitTests
./tools/contract-gate.ps1                 # 契约门禁 + 架构守护（-UpdateBaseline 重写基线，审查后提交）

# S3 实端点回归（M0 WP0.6）：MinIO/对象存储可达时用环境变量提供，密钥不得写入仓库
$env:MUDADMIN_TEST_S3_ENDPOINT='192.168.90.79:9000'; $env:MUDADMIN_TEST_S3_BUCKET='hdexam'
$env:MUDADMIN_TEST_S3_ACCESS_KEY='<ak>'; $env:MUDADMIN_TEST_S3_SECRET_KEY='<sk>'
dotnet test tests/MudAdmin.IntegrationTests --filter "FullyQualifiedName~OssS3EndpointTests"

dotnet run --project hosts/MudAdmin.Api          # http://localhost:5000
dotnet run --project hosts/MudAdmin.JobWorker
```

## 文档索引（`../docs/`）

需求基线共 6 篇，按能力域划分；读取顺序即依赖顺序，跨域问题以对应域文档为准：

1. `需求说明-01-系统基础设施.md` — 安装/配置/数据与事务/事件/审计与可观测/调度/推送/导入导出/时间/脱敏/种子/单据编号/代码生成/三端前端底座
2. `需求说明-02-组织机构权限架构.md` — 组织目录、认证与会话、功能权限、数据范围、资源授权、三端域隔离
3. `需求说明-03-工作流.md` — 流程设计、在线表单、发起范围、办理与协作、流转与状态机、集成、权限、未实现路线
4. `需求说明-04-文档管理.md` — 文档生命周期、分类标签、预览下载、文档级授权、匿名分享、回收站、统计
5. `需求说明-05-AI.md` — 对话、会话、长期记忆与上下文用量、思考过程与推荐追问、附件与远程文件、智能体、模型三层配置、工具与 MCP（含 stdio）、配额用量、三端形态
6. `需求说明-06-AI知识库.md` — 知识库治理、文档索引与向量同步、混合检索与重排、引用、权限、智能体融合

配套资产：`docs/contracts/*.json` 是前后端共享契约夹具（控件白名单、校验用例、字段描述符、单据编号分段），由单元测试按仓库根 `docs/contracts/` 路径加载，**不得移动或删除**；`docs/blueprint/system-blueprint-prd.html` 为系统规划蓝图 PRD。

代码骨架与硬约束以本文档为准；需求说明只定义"做什么与验收口径"，不重复分层、CQRS、门禁等工程约定。

## 工程约定

- **时间与时钟**（`../docs/需求说明-01-系统基础设施.md` §FR-9）：
  - 业务代码禁止 `DateTime.Now` / `DateTime.Today` / `DateTimeOffset.Now`（ArchTests 门禁扫描源码），统一注入 BCL `TimeProvider`；
    领域方法不取当前时间，由调用方传入 `nowUtc`。
  - 持久化基准为 UTC：`UtcAop` 写前归一、读后标 `Kind=Utc`（含 DTO 投影）。
  - 日历日期（如请假起止日）必须给实体 **和读模型 DTO** 属性标注 `[CalendarDate]`，保持浮空、不参与时区换算。
  - 接口时间统一 ISO 8601：时刻带 `Z`/偏移，日历日期无偏移；Excel 单元格按 `Display:TimeZone` 展示。
  - 查询区间统一半开 `[beginTime, endTime)`，用 `SharedKernel/Utils/QueryDateRange` 解析，纯日期上界自动 +1 天。

- 注释、日志、用户可见错误文案用中文；file-scoped namespace、`sealed`、Command/Query 用 `sealed record`、主构造函数。
- **注释规范**（后端；硬规则由 `CommentHygieneArchitectureTests` 守护，复述类由 PR 模板人工检查）：
  - 位置预算：入口层（`hosts/*/Program.cs`、Composition）每文件行首 `//` ≤30 行、单点 ≤2 行，只写顺序约束 / 关键开关 / 后果；契约层类型级 `<summary>` ≤15 行、成员 1~3 行；实现层单点 ≤3 行、连续 `//` ≤6 行；规则层 / 测试层单点 ≤3 行。
  - 硬规则：连续 `///` ≤15 行（G-3b）；单文件含 `docs/` 的注释 ≤2 处且只出现在文件头或类型级 `<summary>`（G-4）；注释行 ≤140 字符含缩进（G-5）；契约层 `///` 只写调用方需要的信息（输入 / 输出 / 单位 / null 语义 / 失败异常），不写实现策略与方案取舍（R-8，报告 + 人工）。
  - 准入判据：只写「不看注释就会写错」的非显然约束；已在 `AGENTS.md` / `docs/需求说明-*` / 测试方法名有唯一来源的不重复写；历史、计划、工单、被否方案一律不写。
  - 必须保留的例外压缩成「条件 + 后果」≤3 行：并发与时序、安全、协议与外部约束、反直觉的性能 / 资源取舍。
  - 上游溯源只允许文件头一行「对应上游：<模块>」，逐处「对应源 xxx」需收敛（R-6，人工检查 + `comment-audit.ps1` 计数）。
- 日志：一律走 `[LoggerMessage]` 源生成，禁止直接调用 `logger.LogXxx(...)`（CA1848/LOGGEN 门禁）。范式：宿主类型声明 `partial`，
  内部放 `private static partial class Log`，每条日志一个 `public static partial void`。硬约束：模板占位符名必须与形参名一致
  （不区分大小写，否则 LOGGEN010）、`Exception` 参数固定紧跟 `ILogger` 且模板不写异常占位符、参数用精确类型（禁 `object?`，
  否则 LOGGEN036）、EventId 不指定（保持 0）。顶层语句宿主（`Program.cs`）用独立 `internal static partial class StartupLog`。
  合并外来分支后跑一次 `dotnet build`，CA1848 归零才算合并完成。
- 标识符命名：常量（`const` / `static readonly`）与枚举成员一律 PascalCase（`MaxUserNameLength`、`TranslationType.DictLabel`、
  `WorkflowConstants.ExtButtonPermission`），禁止 Java 源端的 SCREAMING_SNAKE（`MAX_USER_NAME_LENGTH`）；`docs/` 下历史计划文档里
  出现的 SCREAMING 写法按此规则换算即可，不再回改。编译期 CA1707 只覆盖"含下划线"的名字，全大写的单词型标识符由
  `ArchTests.IdentifierNamingArchitectureTests` 扫描源码兜底；`tests/` 下的中文 BDD 测试方法名不受 CA1707 约束
  （`backend/.editorconfig` 的 `[tests/**/*.cs]` 段已关闭该规则）。导入 Java 源端常量时**只改符号名，`const` 的值（缓存键、
  数据库状态值、字典类型）必须保持原样**。
- 包版本只写在 `Directory.Packages.props`（CPM）；csproj 用无版本 `<PackageReference>`。
- 配置治理（`../docs/需求说明-01-系统基础设施.md` §FR-2，整改定稿见 `../docs/需求说明-01-系统基础设施.md` v2.0）：
  - 配置读取只允许 `services.Configure<T>(configuration.GetSection(...))` + 注入 `IOptions<T>`，或启动期一次性 `GetSection(...).Get<T>()`；
    `configuration["Section:Key"]` 与 `configuration.GetValue("Section:Key")` 裸读仅限 4 个白名单文件
    （`ConfigConsistencyValidator` / `ConfigFileExtensions` / `MudAdmin.Install/Probing/InstallSpecNormalizer.cs` / `MudAdmin.Install/Execution/InstallConfigPublisher.cs`），
    由 `ArchTests.ConfigConsumptionArchitectureTests` 守护。新增配置节必须同时新增 Options 类。
  - 跨宿主公共键只写 `backend/appsettings.Shared.json`（`Outbox`/`Observability`/`Mqtt` 连接参数/`Display`/`Retention`/`Outbound`/`Oss`/`Scheduling` 公共项/`SchedulingSlices` 任务清单），
    宿主文件只放差异键（`Observability:ServiceName`、`Mqtt:ClientId|Subscriptions`、`Scheduling:InstanceId|SchedulerName|TablePrefix|ManageOnly|InstanceRole`）。
  - 三类键：**决策项**（运维可改，如 `Retention:*Days`、`Outbound:*:Mode`）与**接线项**（误改即双跑/断链，如 `Scheduling:*`、`Oss:PublicBase`）都必须落文件，
    但 `config.manifest.json` 必须标注 `level: decision|wiring`，`wiring` 条目的消费方文本必须写明"禁止修改"（G-4）；
    其余"值与 Options 默认值逐字相同"的调优键不得落文件。
  - 配置加载顺序（四宿主共用 `ConfigFileExtensions`）：共享文件 → `appsettings.Shared.{Env}.json`（可选，发布产物不携带）→ `appsettings.json` → `{Env}` → `appsettings.Install.json` → 环境变量。
    安装期文件**始终注册**（`optional: true` + `reloadOnChange`），且"写"与"读"共用 `ResolveInstallConfigPath`（内容根下绝对路径）；
    安装向导写入后显式 `TryReload` 才生效（文件事后创建不保证触达文件监听），FreeSql 实例由 `FreeSqlHandle` 懒构建并读 `IOptionsMonitor` 当前值。
  - 启动自检：`ConfigConsistencyValidator`（跨键一致性，Error 拒绝启动 / Warning 打日志）
    - `SchedulingOptionsValidator` / `RetentionOptionsValidator` / `OutboundPolicyOptionsValidator`（单节自洽，`ValidateOnStart` 拒绝启动）。
      新增"配了必炸"的组合一律加到这两处，不要散落成各处 `LogWarning`。
  - 出站策略唯一执行点 `SharedKernel.Security.OutboundPolicyGuard`：`Disabled`（禁止）/`PublicOnly`（仅公网校验）/`AllowList`（白名单 + 公网校验）；
    白名单匹配统一为"`*.example.com` 只匹配子域、裸域精确匹配"，业务代码不得自建白名单读取（`OutboundPolicyArchitectureTests` 守护）。
  - 密钥只走部署注入：`Jwt__IssuerSigningKey`（≥32 字节）、`Encryption__Password`、`ApiDecrypt__PrivateKey`（请求解密私钥，前端只持配对公钥）；
    仓库内不得出现可用密钥，也不存在"关掉校验"的开关。开发密钥只放 `appsettings.Shared.Development.json`（`CopyToPublishDirectory=Never`）。
- AI 依赖 MAF NuGet 发行版（`Microsoft.Agents.AI`，版本见 `Directory.Packages.props`），
  随 `dotnet restore` 还原，无需本地源码；细节见 `../docs/需求说明-05-AI.md`。
- 演示数据：`Demo` 标记 + `DemoDataSeeder`，只经安装勾选（`DemoData`）或管理端 `POST /system/module-seed/demo-data` 写入；
  `ModuleSeedSyncOptions.RunDemoData` 除这两个入口外恒为 false，自动补种不得补演示数据。详见 `../docs/需求说明-01-系统基础设施.md` §FR-11。
- 交付门槛：改动收尾必须 `./tools/gate.ps1`（Fast）全绿 —— 构建 + `tests/**/*.csproj` 全部测试工程 + 离线集成（`Category=Component`）。
  工程清单由脚本自动发现，**新增测试工程不需要改脚本**；`ArchTests.TestSuiteManifestArchitectureTests` 反向校验工程与 `MudAdmin.slnx` 一致。
- 发布前跑 `./tools/gate.ps1 -Profile Full`（追加 `Category=E2E` + 覆盖率阈值 + 代码生成冒烟）。
