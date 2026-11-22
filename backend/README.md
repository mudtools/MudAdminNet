# RuoYi.Net 后端

Java **RuoYi-Vue-Plus → .NET 10** 重写后端，采用 **DDD + CQRS（Mediator）+ FreeSql** 分层架构。
前端位于 [../frontend](../frontend)，跨目录约定见 [../AGENTS.md](../AGENTS.md)。

本文只覆盖后端的构建、运行、结构导航与能力索引；**分层约束、CQRS / 事务 / 模块范式的详细规则见
[AGENTS.md](AGENTS.md)（改动后端前必读）**。

---

## 技术栈

| 领域          | 选型                                                                                       |
| ------------- | ------------------------------------------------------------------------------------------ |
| 语言 / 运行时 | C# / .NET 10（file-scoped namespace、`sealed record`、主构造函数）                          |
| ORM           | FreeSql 3.5.311（显式实体映射，`UseAutoSyncStructure(true)` 自动同步表结构）               |
| CQRS / 事件   | Mediator 3.0.2（源生成器自动发现 Handler）                                                 |
| 缓存 / 分布式 | Redis（SE.Redis）单一连接复用 + HybridCache 二级缓存 + DistributedLock                     |
| 认证          | JWT + Redis 会话 + BCrypt（兼容 hutool `$2a$` 存量哈希）                                    |
| 调度          | Quartz.NET 4.7.3（Api 管理端 / JobWorker 执行端双宿主）                                     |
| 消息          | DotNetCore.CAP 10.0.2 + RabbitMQ.Client 7.2.2                                             |
| 推送          | SSE + Redis Pub/Sub 跨节点广播                                                              |
| 存储 / Excel  | AWSSDK.S3 4.1 / NPOI 2.8.1 / MiniExcel 1.47.1                                              |
| 校验          | FluentValidation 12.2.0（用例级管道）                                                      |
| 集成          | MQTTnet 5（MQTT 客户端）+ IP2Region.Net 3（xdb 离线库）                                    |
| AI / MCP      | Microsoft.Agents.AI 1.25.0（Agent + Workflows）+ MCP C# SDK 2.2.0（服务端/客户端）+ OpenAI SDK 2.14 |
| 网关          | YARP 2.3.0（绞杀者分流）                                                                    |
| 日志 / 可观测 | Serilog 4.3 + OpenTelemetry 1.18（ActivitySource/Meter `RuoYi.Net`）                       |

---

## 解决方案结构

`RuoYi.Net.slnx` 收录 21 个项目：

```
RuoYi.Net.slnx
├── src/
│   ├── RuoYi.SharedKernel/     # 领域原语 + R<T>/PageResult + 纯标记特性 + Options（零 Web/ORM 依赖）
│   ├── RuoYi.Api.Contracts/    # 跨模块契约：DTO / 端口 / 集成事件 / 分页 / 调度抽象
│   ├── RuoYi.Domain/           # 系统域聚合（System / Tool / Shared）
│   ├── RuoYi.Application/      # 用例：Command/Query + Handler + 管道 Behaviors
│   ├── RuoYi.Infrastructure/   # 端口实现：FreeSql / Redis / Quartz / Identity / Excel / OSS / 通知 / 读模型
│   └── RuoYi.Api/              # 薄宿主：MVC 控制器 + 认证/过滤器/中间件 + JSON 管线 + 组合根
├── modules/
│   ├── RuoYi.Modules.Demo/     # 纵向切片模块样板（新增模块照此范式）
│   └── RuoYi.Modules.Workflow/ # 工作流模块（移植自 gitee.com/dromara/warm-flow 的 12 表模型与办理语义）
├── workers/RuoYi.JobWorker/    # Quartz 执行宿主（与 Api 共用装配）
├── gateways/RuoYi.Gateway/     # YARP 绞杀者分流网关（零 Infrastructure 引用）
├── hosts/RuoYi.AppHost/        # Aspire 开发编排
└── tests/
    ├── RuoYi.ArchTests/              # 架构门禁
    ├── RuoYi.ContractTests/          # 契约门禁（OpenAPI / 黄金报文 / 权限目录基线）
    ├── RuoYi.UnitTests/              # 单元测试
    ├── RuoYi.IntegrationTests/       # 集成测试（Testcontainers）
    ├── RuoYi.Modules.Demo.Tests/     # Demo 模块测试
    └── RuoYi.Modules.Workflow.Tests/ # Workflow 模块测试
```

`tools/` 下的工具项目不纳入 slnx，按需 `dotnet run --project` 调用。

### 依赖方向（ArchTests 强制，违规即测试红）

```
            RuoYi.SharedKernel            ← 领域原语底座
            /                  \
   RuoYi.Api.Contracts    RuoYi.Domain    ← 平级：契约与聚合互不依赖
            \                  /
          RuoYi.Application                ← 用例层（Command/Query/Handler/Behaviors）
                    |
          RuoYi.Infrastructure             ← 适配层：实现 Contracts/Application 端口
                    |
   RuoYi.Api / JobWorker（宿主）  +  RuoYi.Modules.*（纵向切片，宿主直接引用）
```

- 核心程序集（除宿主）禁止引用任何 `RuoYi.Modules.*`；宿主是唯一组合根。
- 模块间通信只允许经 Contracts 集成事件（`INotification`），禁止跨模块直接引用或直写他模块表。

### `src/RuoYi.Infrastructure` 目录导航

| 目录                            | 职责                                                     |
| ------------------------------- | -------------------------------------------------------- |
| `Persistence/`                  | FreeSql 仓储、实体映射、UnitOfWork、DataPermission、Outbox/Inbox |
| `Caching/`                      | Redis 服务、Pub/Sub、限流器、HybridCache                  |
| `Scheduling/`                   | Quartz 宿主、执行器、广播 / 分片 / MapReduce 语义         |
| `Install/`                      | 安装向导实现、种子数据、模块种子同步、配置写入            |
| `Identity/`                     | 密码校验、登录用户构建、令牌/会话                          |
| `Serialization/`                | JSON 管线、字段加密（AES/RSA/SM2/SM4）、翻译回填、敏感脱敏 |
| `ReadModels/`                   | `IQueryHandler` 的 FreeSql 查询实现                       |
| `Excel/`                        | NPOI / MiniExcel 导入导出                                 |
| `Storage/`                      | OSS 抽象实现（本地磁盘 / S3）                             |
| `Notifications/`                | 领域事件消费者（含站内消息、短信）                        |
| `Ai/`                            | AI 模型配置、用量统计、Agent 装配                          |
| `Integration/`                  | MQTT、IP 归属地、工作流跨栈回调                           |
| `Social/`                       | OAuth2 / 社交登录                                          |
| `Caching` `Configuration` `Health` `Observability` `Security` | 缓存、配置自检、健康检查、可观测、密码与数据权限 |

---

## 环境要求

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- MySQL 8（Aspire 编排使用 8.4）
- Redis（Aspire 编排使用 7.4）
- 可选：Docker Desktop（Aspire 编排依赖 / 全量集成测试）
- 可选：RabbitMQ 4.x（调度跨实例广播、事务性消息投递）

> 仓库 `../db/` **只有** Quartz 多方言建表脚本（`db/quartz/QRTZ_{mysql,oracle,postgres,sqlite,sqlserver}.sql`），
> 没有业务建表脚本：业务表结构由 FreeSql CodeFirst 按显式实体映射自动同步。

---

## 构建与运行

以下命令均在 `backend/` 目录下执行：

```powershell
dotnet build RuoYi.Net.slnx

dotnet run --project src/RuoYi.Api          # http://localhost:5000
dotnet run --project workers/RuoYi.JobWorker # Quartz 执行端
```

### 数据库与缓存连接不预置

`src/RuoYi.Api/appsettings.json` **不预置** `FreeSql` / `Redis` 连接串。配置加载顺序（Api 与 JobWorker 完全一致）：

```
appsettings.Shared.json → appsettings.json → appsettings.{Environment}.json
                        → appsettings.Install.json → 环境变量
```

- **安装向导**：首次启动进入 <http://localhost:5000/install>，填写数据库 / Redis / 管理员，
  向导完成建表、种子落库，并把连接写入 `appsettings.Install.json`（只覆盖 `FreeSql` / `Redis` 两节，保留运维手工添加的其它键）。
- **环境变量托管**：`FreeSql__ConnectionString`、`FreeSql__Provider`、`Redis__Configuration`、`Redis__Database`。
- FreeSql / Redis 为懒连接：本机缺少依赖时进程可能启动成功，但首个业务请求会失败。

### 本地开发配置要点

| 配置节            | 位置                                            | 说明                                                          |
| ----------------- | ----------------------------------------------- | ------------------------------------------------------------- |
| `Jwt`             | `appsettings.Development.json`                  | 开发专用签名密钥（≥32 字节）；非 Development 环境被密钥治理拒绝 |
| `Cors`            | `appsettings.Development.json`                  | 本地放开任意来源；带到非 Development 环境会**启动失败**（预期） |
| `ApiDecrypt`      | `appsettings.Development.json`                  | 开发专用 1024 位 RSA 密钥对，与前端 `.env.development` 配对   |
| `Scheduling`      | `appsettings.Development.json`                  | 开发默认 `UseAdoStore=true`（缺 `QRTZ_*` 表时启动期自动补建）  |
| `FreeSql`         | `appsettings.json`                              | 仅声明 `SlaveConnectionString` / `SlaveEnabled`（读写分离可选） |
| `Deployment`      | `appsettings.json`                              | `Profile`：`Single` / `ApiOnly` / `Cluster`                     |
| `Seeds`           | `appsettings.json`                              | `AutoSync`（运行期缺补种子）、`DisableOrphanedMenus`（裁剪后停用菜单） |

### Aspire 一键编排（需 Docker）

```powershell
dotnet run --project hosts/RuoYi.AppHost
```

拉起 MySQL 8.4 / Redis 7.4 / RabbitMQ 4.1，并编排 `api`（就绪探针 `/health/ready`）、`worker`、`gateway`（探针 `/health`）。

### 健康检查

| 端点             | 语义                                                         |
| ---------------- | ------------------------------------------------------------ |
| `/health`        | 静态存活探针，不触库，供负载均衡摘流                          |
| `/health/ready`  | 就绪探针，按 tag `ready` 过滤 DB / Redis / MQTT / RabbitMQ，故障返回 503 + 明细 JSON |

---

## 请求处理管道

中间件顺序（`src/RuoYi.Api/Program.cs`）：

```
异常处理 → HTTPS 跳转 → 响应压缩 → CORS → Serilog 请求日志 → UseRouting()
  → ApiCrypto（接口加解密，认证前） → XSS → 请求本地化 → OSS 静态文件
  → 认证 → clientid 校验 → 授权 → 当前用户作用域 → 端点限流
  → 防重复提交 → 操作日志 → 控制器
```

MVC 全局过滤器：`GlobalExceptionFilter` + `PermissionAuthorizationFilter` + `TranslationResultFilter`。

其它横切能力：

| 能力             | 实现位置                                                | 要点                                                                 |
| ---------------- | ------------------------------------------------------- | -------------------------------------------------------------------- |
| 接口加解密       | `Api/Middleware/ApiCryptoMiddleware.cs`                  | RSA 传 AES 密钥 + `encrypt-key` 头；响应加密需 `[ApiEncrypt(Response=true)]` |
| 字段级加密       | `Infrastructure/Serialization/Encryption/`               | AES / RSA / SM2 / SM4 / BASE64（BASE64 仅编码，无机密性）             |
| XSS 过滤         | `Api/Middleware/XssMiddleware.cs`                        | 剥离危险标签/伪协议；multipart 不参与清洗；`[SkipXss]` 精确豁免       |
| 端点限流         | `Api/Middleware/RateLimitMiddleware.cs`                  | `[RateLimit]` 特性权重 + `RateLimit:ScalePercent` 全局缩放          |
| 防重复提交       | `Api/Middleware/RepeatSubmitMiddleware.cs`               | `[RepeatSubmit]` 特性                                              |
| 操作日志         | `Api/Middleware/OperLogMiddleware.cs`                    | 写操作落库，消费者标 `[SkipInbox]` 自保幂等                          |
| 敏感字段脱敏     | `Api/Serialization/SensitiveMasker.cs`                   | `[Sensitive]` 标记，响应体统一脱敏                                   |
| 字典/ID 翻译回填 | `Api/Serialization/Translation/`                          | `[Translation]` 按类型键分组批量回填，消除 N+1，缓存故障自动降级直查  |
| 乐观锁           | `Infrastructure/Persistence/Repositories/`               | 更新走 CAS（`WHERE version = 期望值`），0 行 → `ConcurrencyConflictException` |
| 事务性消息       | `Infrastructure/Persistence/Outbox` + `Inbox`            | 提交前写 `domain_event_outbox`，提交后派发；Inbox 去重保证至少一次 + 幂等 |
| OpenAPI          | `Api/OpenApi/OpenApiGroupExtensions.cs`                  | 全量 `v1` + 5 分组（`auth`/`system`/`resource`/`workflow`/`tool`）    |

### 领域事件与事务时序

```
仓储保存成功 → AggregateEvents.MarkSaved(aggregate)
            → 根提交前写 domain_event_outbox（同事务）
            → Commit
            → 提交后立即 IPublisher.Publish（失败保留待中继重试，指数退避）
            → Inbox（sys_event_inbox）按消息键去重，消费者只执行一次
```

回滚直接丢弃，不写发件箱。仓储**不得**注入 `IUnitOfWork`，聚合登记走环境注册表。

---

## 调度（Quartz）

- `AddRuoYiScheduling(config, executorAssemblies)`：Api 为**管理端**（`ManageOnly=true`，只注册执行器元数据，不创建触发器），
  JobWorker 为**执行端**。
- 存储：RAMJobStore 默认；`Scheduling:UseAdoStore=true` 切 AdoJobStore（`QRTZ_*` 表缺失时启动期自动补建）。
- 广播：`Scheduling:Broadcast:Transport` 可切 `RabbitMQ` 跨实例广播（两宿主同构，配置在 `appsettings.Shared.json`）。
- 模块 Job：继承 `RuoYiJob` + `[JobExecutor]`，执行器注册表自动注册，无需手工 DI 注册。
- 调度日志落库 `sys_job_log`（成功 / 失败 / 取消三路），经 `/monitor/jobLog/*` 查询与清理。

## 推送（SSE）

- 端点 `GET /resource/message`（`text/event-stream`），前端用 `fetch` 流式读取，访问令牌走 `Authorization` 头（不进 URL）。
- 会话按 `(userId, connectionId)` 登记：同 connectionId 重连幂等替换，不同 connectionId 并存（多标签互不踢线）。
- 线协议：业务帧 `[id: messageId]event: message`，控制帧 `event: kicked` / `event: revoked`，心跳/建连走注释帧 `: heartbeat` / `: connected`。
- `kicked` 只停本页推送，**不得**触发登出；只有 `revoked`（登出/强踢/停用/改密/过期）才登出。
- 配置节 `Message`：`Enabled` / `HeartbeatIntervalSeconds` / `MaxConnectionsPerUser` / `RevalidateOnHeartbeat` 等。

## AI 能力

- 模型清单（端点 / 密钥 / 上游模型名）在「AI 模型配置」页面维护（`sys_ai_model`），配置节 `Ai` 只保留部署开关与护栏。
- `Ai:Enabled` 是总熔断；`UseMultiAgent` 走 MAF Workflows（规划 → 回答），`UseSpecialistRouting` 走确定性关键词专家路由（两者互斥）。
- MCP：`Ai/McpEndpoint.cs` 提供 MCP 服务端端点，`McpToolsetFactory` 装配工具集；`Ai:McpServers` 配置外部 MCP 客户端。
- 用量统计经 `AiUsageController` 暴露。

## 工作流模块

本模块自 .NET 侧**自研移植自 [warm-flow](https://gitee.com/dromara/warm-flow)**（对应源端 `ruoyi-workflow` + warm-flow 2.1.1），
移植基准为 warm-flow 上游源码的 12 表模型与办理语义。详见 [../docs/dotnet10-migration-plan.md](../docs/dotnet10-migration-plan.md) §5.6。

覆盖：分类 / 表达式（SpEL）/ 流程定义 / 设计器 / 表单（版本化）/ 办理与待办 / 事件等待与定时·消息启动 /
边界事件 / 监听器 / SpEL 命名 Bean / 表单 execute / 超时自动审批 / 抄送 / 流程图着色 / 请假示例 / 模拟运行 / 字段权限 / 版本对比。

关键映射：

| warm-flow 上游            | 本仓库 .NET 实现                                                       |
| ------------------------- | ---------------------------------------------------------------------- |
| 12 张流程表               | `FlowDefinition` / `FlowInstance` / `FlowTask` 等聚合 + 办理状态机领域服务 |
| `DefJson` / `NodeJson` / `SkipJson` / `PromptContent` | 字段名 1:1 对应的 DTO（`FlowDefinitionJsonDtos.cs`），保证设计器与既有导入文件互通 |
| `InsService` / `TaskService` / `UserService` / `HisTaskService` | `FlowEngineRepository` + `WarmFlowEngine`（对应源 DAO 与办理语义） |
| `WarmDao` / `FlowConfigUtil` | `FlowDefinitionRepository` + `FlowDefinitionRules`（结构校验 / `checkFlowLegal` 移植） |
| `NodeService.getNextNode` | `WorkflowPath`（网关出线按条件求值展开）                                |
| `Instance.getVariableMap` / `TaskServiceImpl.mergeVariable` | `WorkflowVariables`（旧变量保留，新变量覆盖同名键） |
| LiteFlow 办理链（16 组件） | 显式责任链（`Application/Completion/` + `Listeners/`）                   |
| warm-flow UI HTTP 契约    | `/warm-flow/**` 设计器端点（`WarmFlowDesignerController`）+ `/warm-flow-ui/config` |

办理语义全覆盖：通过 / 退回 / 驳回 / 撤销 / 拿回 / 任意跳转 / 转办 / 终止 / 会签 / 票签 / 委派 / 加减签 /
互斥并行网关 / 超时自动审批；SpEL 办理人规则保留 `FlowSpel` 契约。

---

## 网关

`gateways/RuoYi.Gateway` 默认监听 `5014`，**零 Infrastructure 引用**（OpenTelemetry 等能力在 `Program.cs` 内联装配）：

| 配置项                                          | 默认值                     |
| ----------------------------------------------- | -------------------------- |
| `Strangler:JavaCluster`                        | `http://127.0.0.1:8080/`  |
| `Strangler:DotNetCluster`                   | `http://127.0.0.1:5000/`  |
| `Strangler:DotNetEnabled`                     | `true`                     |
| `Strangler:KillSwitch`                         | `false`                    |
| `Strangler:OverrideFile`                      | `strangler.override.json`  |
| `Strangler:Modules`                            | 按路由前缀 → `Java`/`DotNet` |

- 仓库**只带** `strangler.override.sample.json`（`KillSwitch: false`，**不参与启动**）；
  需要覆盖时复制为 `strangler.override.json` 放入部署目录，`reloadOnChange` 热更新。
- 端点：`GET /health`（静态，不探上游）、`GET /gateway/strangler`（生效快照 + `killSwitchSource`）。
- 启动首行日志打印 `KillSwitch` 生效值与来源。`ArchTests.StranglerConfigArchitectureTests` 阻止把 `KillSwitch=true` 的覆盖文件提交进仓库。

---

## 测试与门禁

```powershell
./tools/gate.ps1                    # 一条命令：构建 + Arch/Contract/Unit/Demo/Workflow + 离线集成（CI 同款）
./tools/gate.ps1 -IncludeGenSmoke   # 额外验证代码生成产物可编译
```

分套执行：

```powershell
dotnet test tests/RuoYi.ArchTests              # 分层 / 依赖 / 配置清单 / 事务 / 命名门禁，收尾必须全绿
dotnet test tests/RuoYi.ContractTests          # OpenAPI schema diff + 黄金报文 + 权限目录基线
dotnet test tests/RuoYi.UnitTests
dotnet test tests/RuoYi.Modules.Demo.Tests     # 模块测试随模块走
dotnet test tests/RuoYi.Modules.Workflow.Tests
```

- 全量 `RuoYi.IntegrationTests` 需要 Docker（Testcontainers MySql / Redis / RabbitMq + Respawn）。
- `TransactionScopeTests` 可通过环境变量 `RUOYI_TEST_MYSQL` 指向本地库。
- RabbitMQ 相关用例在无 Docker 时自动跳过。
- `dotnet build` 存在既有 warning（`TreatWarningsAsErrors=false`），不要顺手修复无关 warning 扩大 diff。

---

## 工具集

`tools/` 下 6 个 .NET 工具与 5 个 PowerShell 脚本：

| 路径                              | 用途                                                     |
| --------------------------------- | -------------------------------------------------------- |
| `tools/gate.ps1`                  | 一条命令门禁：构建 + 五套测试 + 离线集成                |
| `tools/contract-gate.ps1`         | 契约门禁 + 架构守护（`-UpdateBaseline` 重写基线）        |
| `tools/permission-diff.ps1`       | 197 权限点 Java vs .NET 静态比对（`-Strict`）            |
| `tools/hutool-inventory.ps1`      | hutool 逐文件销项清单（`-Check` / `-Update`）            |
| `tools/cutover-drill.ps1`         | 切流/回切演练（`-Modules` / `-Target` / `-DryRun`）      |
| `tools/GenCompileSmoke`          | 代码生成产物编译冒烟                                     |
| `tools/LoadSmoke`                | 负载基线（RPS/P95 对比 Java vs .NET）                    |
| `tools/SeedSmoke` / `tools/SeedDiff` | 种子幂等冒烟 / 只读差异报告                           |
| `tools/Probe`                     | 排查用小工具                                             |

---

## 扩展模块

新增模块 = `modules/RuoYi.Modules.{Module}/` 程序集，纵向自包含 `Domain/`、`Dtos/`、`Application/`（Commands / Queries /
Validators / Ports）、`Persistence/`、`ReadModels/`、`Notifications/`、`Jobs/`（可选）、`Controllers/` 与 `{Module}Module.cs`。

宿主接线三处：csproj `ProjectReference`、模块清单 `moduleAssemblies`（映射/调度/ApplicationPart 共用）、调用模块装配扩展
`AddRuoYi{Module}Module`。约束：模块名不得与模块内实体类名同名；模块测试项目随模块走。

完整范式与代码生成（`/tool/gen`）说明见 [AGENTS.md](AGENTS.md) 与 [../docs/module-refactor-plan.md](../docs/module-refactor-plan.md)。

---

## 工程约定

- 包版本只写在 [Directory.Packages.props](Directory.Packages.props)（CPM），csproj 使用无版本 `<PackageReference>`。
- 注释、日志、用户可见错误文案使用中文；file-scoped namespace、`sealed`、Command/Query 用 `sealed record`。
- 业务代码禁止 `DateTime.Now` / `DateTime.Today` / `DateTimeOffset.Now`，统一注入 `TimeProvider`；持久化基准为 UTC。
- 新增/删除配置键必须同步 [config.manifest.json](config.manifest.json)（写清消费方）。
- 配置读取只允许 `services.Configure<T>(...)` + `IOptions<T>`，或启动期一次性 `GetSection(...).Get<T>()`。
- 交付门槛：改动收尾必须五套门禁全绿（ArchTests / ContractTests / UnitTests / Modules.Demo.Tests / 离线 IntegrationTests），
  工作流改动另跑 `Modules.Workflow.Tests`。

---

## 开源致谢

本后端是以下开源项目的重写 / 移植实现，特此致谢：

| 层级       | 项目                                                                              | 说明                                                          |
| ---------- | --------------------------------------------------------------------------------- | ------------------------------------------------------------- |
| 后端源端   | [RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus)（6.x）                 | 本后端的 Java 源端，路由 / 报文 / 错误码对齐对象               |
| 工作流引擎 | [warm-flow](https://gitee.com/dromara/warm-flow)                                  | 工作流模块的移植基准：12 表模型、办理语义与设计器 HTTP 契约    |
| 工具类     | hutool                                                                             | 引用功能全部以 .NET 自研实现替代（SharedKernel 工具集）        |

各上游项目的许可条款请以其仓库中的 `LICENSE` 为准；本仓库在此基础上所作的修改版权归本项目维护者。

---

## 文档

本文档在仓库根 [../docs/](../docs)（共 53 篇）。按序阅读，冲突时取后者细则：

1. [dotnet10-migration-plan.md](../docs/dotnet10-migration-plan.md) — 迁移总纲（§5.6 为工作流移植方案）
2. [layering-refactor-plan.md](../docs/layering-refactor-plan.md) — 分层
3. [ddd-refactor-plan.md](../docs/ddd-refactor-plan.md) — DDD
4. [module-refactor-plan.md](../docs/module-refactor-plan.md) — 模块范式 / 契约归位 / 代码生成（最高优先）
5. [transaction-refactor-plan.md](../docs/transaction-refactor-plan.md) — 事务与生命周期
6. [aggregate-event-registry-plan.md](../docs/aggregate-event-registry-plan.md) — 聚合事件登记（仓储零 `IUnitOfWork` 注入）
7. [config-manifest.md](../docs/config-manifest.md) — 配置清单说明
8. [install-wizard-prd.md](../docs/install-wizard-prd.md) — 首次安装向导 PRD
9. [cutover-runbook.md](../docs/cutover-runbook.md) — 切流与回滚手册
10. [ai-maf-integration.md](../docs/ai-maf-integration.md) — AI 能力（MAF / MCP / 会话 / 工具扩展）
11. [hutool-inventory.md](../docs/hutool-inventory.md) — hutool 逐文件销项清单
