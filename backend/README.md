# MudAdmin 后端

`backend/` 是 MudAdmin.Net 的 **.NET 10 解决方案**（`MudAdmin.slnx`，多目标 `net10.0;net11.0`），对应 Java [RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus) 6.x 的后端重写。
采用 **DDD + CQRS（Mediator）+ FreeSql** 分层架构，框架与适配器拆分、模块纵向切片、宿主薄化，API 与调度执行端双宿主运行。

> 后端硬约束（分层 / CQRS / 事务 / 模块范式）先读 [AGENTS.md](AGENTS.md)；仓库总览见 [../README.md](../README.md)。

---

## 能力索引

| 能力域       | 关键实现                                                                                                                                               | 入口                                                                             |
| ------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------ | -------------------------------------------------------------------------------- |
| 安装向导     | 首次启动进入 `/install`，探测数据库/缓存、建表、写入种子、落盘部署配置；单机模式安装完成后 Api 热加载连接配置                                          | `hosts/MudAdmin.Api/Controllers/Install`                                         |
| 认证鉴权     | JWT + Redis 会话双重校验 + refresh 单次轮换 + BCrypt（兼容 hutool `$2a$`）+ clientid 校验 + 默认认证兜底 + 权限过滤器 + 跨端授权票据                   | `Controllers/AuthController.cs`、`Authentication/`                               |
| 组织与权限   | 用户 / 角色 / 部门 / 岗位 / 菜单（按端分页签）/ 客户端 / 业务应用 / 社交登录 / 字典 / 参数 / 公告 / 敏感词 / 角色成员，含数据权限与乐观锁              | `Controllers/System`                                                             |
| 统一资源授权 | `sys_resource_grant` 单表承载文档、工作流发起范围、AI 知识库的行级授权；加法授权 + 数据范围 OR 组合，资源侧只需声明 schema                             | `IResourceGrantService`、`Controllers/System/ResourceAccessCatalogController.cs` |
| 监控运维     | 服务器 / 缓存 / 在线用户 / 登录日志 / 操作日志 / 调度任务 / 调度日志                                                                                   | `Controllers/Monitor`                                                            |
| 任务调度     | Quartz 多执行端（Api 管理端 + JobWorker/AiWorker 双执行端，两套物理隔离的具名调度器）、AdoJobStore、RabbitMQ 跨实例广播、分片、MapReduce               | `Platform/Scheduling`、`hosts/MudAdmin.JobWorker`、`hosts/MudAdmin.AIWorker`     |
| 消息推送     | SSE 长连接 + Redis Pub/Sub 跨节点广播、登录欢迎推送、多标签页并存、会话撤销联动、心跳复验                                                              | `Controllers/Push`、`Push/SseSessionManager.cs`、`Hosting/Push`                  |
| 工作流       | warm-flow 办理语义与设计器契约移植（.NET 原生轻量令牌模型）：分类 / 定义 / 设计器 / 表单 / SpEL / 办理 / 事件等待 / 抄送 / 触发器 / Webhook / 打印模板 | `modules/Workflow`                                                               |
| AI 对话      | Microsoft Agent Framework（Agent + Workflows）+ MCP 服务端/客户端 + 多模型注册 / 智能体版本 / 提示词 / 工具授权 / 会话历史 / 多模态附件 / 用量配额     | `Controllers/Ai`、`Ai/McpEndpoint.cs`、`framework/MudAdmin.AI`                   |
| AI 知识库    | RAG 全链路：文档导入与文本抽取（含 OCR）/ 多策略分块 / 向量与关键词混合召回 / RRF 融合 / 重排 / 引用回溯 / 配额 / 资源授权                             | `modules/AIKnowledge`                                                            |
| 文档中心     | 文档列表与卡片 / 分类 / 标签 / 回收站 / 分享与公开访问 / 访问日志 / 统计报表 / 文档级授权                                                              | `modules/DocumentLibrary`                                                        |
| 业务应用     | 业务应用目录与授权、菜单域（管理端 / 业务端·APP）、APP 入口按授权裁剪                                                                                  | `Controllers/System/SysBusinessAppController.cs`、`sys_menu.domain`              |
| 单据规则     | 单据编号模板 DSL + 数据库原子取号 + 服务端预览/显式重置，供在线表单、业务模块与代码生成共用                                                            | `Controllers/System/SysBillRuleController.cs`                                    |
| 代码生成     | 数据库表结构导入 → 按模块范式生成 Domain/Application/Persistence/Controllers 代码，产物可编译                                                          | `Controllers/Tool`                                                               |
| 对象存储     | 本地磁盘兜底 + S3 兼容（AWS SDK），多配置源                                                                                                            | `Platform/Storage`、`Controllers/Resource`                                       |
| 文档处理     | NPOI 导入导出 / PDFsharp-MigraDoc PDF / 打印渲染 / PdfPig 文本抽取 / PaddleOCR 图片识别                                                                | `framework/MudAdmin.Documents`                                                   |
| 事务性消息   | 领域事件 Outbox（提交前入队）+ Inbox 去重（`sys_event_inbox`）；跨进程集成事件经 `IIntegrationEventTransport` 扩展                                     | `Persistence.FreeSql/Persistence/Outbox`、`Persistence/Inbox`                    |
| 接口加解密   | 字段级 AES/SM4/RSA/SM2 加密 + 接口级 RSA+AES 请求解密                                                                                                  | `Middleware/ApiCryptoMiddleware.cs`、`Platform/Serialization/Encryption`         |
| 集成能力     | MQTT 客户端（MQTTnet 5）+ IP 归属地离线库（IP2Region xdb）+ 短信（阿里云）/ 邮件验证码                                                                 | `Platform/Integration`、`Platform/Notifications`、`Identity/`                    |
| 可观测       | OpenTelemetry（AspNetCore/HTTP/Runtime）+ Serilog + `TraceId` 富化 + 存活/就绪探针                                                                     | `Hosting/Observability`、`/health`、`/health/ready`                              |
| 部署形态     | `Single`（单机全功能）/ `ApiOnly`（无执行端）/ `Cluster`（多实例，三键齐备才放行）                                                                     | 配置节 `Deployment:Profile`                                                      |

---

## 技术选型

完整选型见 [../README.md](../README.md) §技术栈；**版本号唯一来源是 `Directory.Packages.props`（CPM）**，本文与根 README 都不写版本 —— 文档抄版本必然腐化。

后端特有的三条约束（工程硬约束见 [AGENTS.md](AGENTS.md)）：

- **FreeSql 而非 EF Core**：表结构由 CodeFirst（`UseAutoSyncStructure(true)`）按显式实体映射同步，不做约定式命名转换。
- **Mediator 而非 MediatR**：源生成器在编译期发现 Handler，因此宿主必须**直接引用**模块，传递引用不扫描。
- **多目标 `net10.0;net11.0`**：部分包按 TFM 分条件 `ItemGroup`（Quartz / M.E.AI / OpenApi 等），新增依赖要同时验证两个 TFM。

---

## 解决方案结构

`MudAdmin.slnx` 包含 **27 个项目**：

```
backend/
├── framework/                         # 共享框架与适配器（12 个项目）
│   ├── MudAdmin.SharedKernel/            # 领域原语、R<T>/PageResult、纯标记特性、Options（零 Web/ORM 依赖）
│   ├── MudAdmin.Api.Contracts/           # 跨模块契约：DTO / 端口 / 集成事件 / 调度抽象
│   ├── MudAdmin.Domain/                  # 系统域聚合（System / Tool / Shared）
│   ├── MudAdmin.Application/             # 用例：Command / Query / Handler / 管道 Behaviors
│   ├── MudAdmin.Infrastructure.Abstractions/ # 模块可引用抽象（映射 SPI / 作业基类 / 安装种子等）
│   ├── MudAdmin.Documents/               # 文档能力：Excel / PDF / 打印 / 文本抽取 / OCR
│   ├── MudAdmin.Persistence.FreeSql/     # FreeSql 持久化、Outbox / Inbox、读模型、统一资源授权
│   ├── MudAdmin.Caching.Redis/           # Redis 缓存、会话与消息总线
│   ├── MudAdmin.Identity/                # 登录、令牌、密钥治理、社交登录
│   ├── MudAdmin.Platform/                # 平台集成：调度 / 通知 / MQTT / OSS / 加密 / 推送 / 健康检查
│   ├── MudAdmin.AI/                      # Microsoft Agent Framework + M.E.AI + MCP + 重排
│   ├── MudAdmin.Seeding/                  # 种子引擎：声明/校验/落库/补种/演示数据
│   └── MudAdmin.Install/                  # 安装向导：向导/探针/配置写/状态/热加载
├── modules/                           # 纵向切片模块
│   ├── MudAdmin.Modules.Demo/            # 模块样板（新增模块照此范式）
│   ├── MudAdmin.Modules.Workflow/        # 工作流模块（warm-flow 语义移植）
│   ├── MudAdmin.Modules.DocumentLibrary/ # 文档中心
│   └── MudAdmin.Modules.AiKnowledge/     # AI 知识库与 RAG 检索
├── hosts/
│   ├── MudAdmin.Api/                     # 薄宿主：控制器 + 过滤器 + 中间件 + JSON 管线 + 组合根
│   ├── MudAdmin.AppHost/                 # Aspire 开发编排（MySQL/Redis/RabbitMQ + Api + 双执行端）
│   ├── MudAdmin.JobWorker/               # Quartz 执行宿主（mudadmin / QRTZ_）
│   └── MudAdmin.AIWorker/                # AI 索引执行宿主（mudadmin-ai / QRTZ_AI_）
├── tests/                             # 8 个测试项目
│   ├── MudAdmin.ArchTests/               # 分层 / 依赖 / 配置清单 / 事务 / 命名门禁
│   ├── MudAdmin.ContractTests/           # OpenAPI schema diff + 黄金报文 + 权限目录基线
│   ├── MudAdmin.UnitTests/
│   ├── MudAdmin.IntegrationTests/        # Testcontainers 全链路 + 离线集成用例
│   ├── MudAdmin.Modules.Demo.Tests/
│   ├── MudAdmin.Modules.Workflow.Tests/
│   ├── MudAdmin.Modules.AiKnowledge.Tests/
│   └── MudAdmin.Modules.DocumentLibrary.Tests/
├── tools/                             # 独立工具（不加入 slnx）
│   ├── gate.ps1 / contract-gate.ps1
│   ├── SeedDiff / SeedSmoke
│   ├── GenCompileSmoke / AiVectorProviderSmoke
├── appsettings.Shared.json            # 四宿主公共配置（Outbox / Display / Observability / Mqtt / Retention / Outbound / Oss / Scheduling 公共项 / SchedulingSlices）
├── appsettings.Shared.Development.json # 跨宿主开发覆盖（开发密钥 + UseAdoStore + Oss.RootPath；不随发布产物出厂）
└── config.manifest.json               # 配置清单（新增/删除配置键必须同步登记，含 decision/wiring 分级）
```

后端分层依赖方向由 `MudAdmin.ArchTests` 强制守护，违规即测试失败：

```
            MudAdmin.SharedKernel            ← 领域原语底座
            /                  \
   MudAdmin.Api.Contracts    MudAdmin.Domain    ← 平级：契约与聚合互不依赖
            \                  /
          MudAdmin.Application                ← 用例层
                    |
      MudAdmin.Infrastructure.Abstractions     ← 模块唯一可引用抽象
                    |
   6 个适配器（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform）
                    |
          MudAdmin.Api（Web 装配）            ← 薄 Web 组合根
                    |
   MudAdmin.Api / JobWorker / AiWorker（宿主）  +  MudAdmin.Modules.*（纵向切片）
```

模块只允许引用 `SharedKernel`、`Api.Contracts` 与 `Infrastructure.Abstractions`，禁止直接引用适配器、组合根或其他模块；模块间通信只走 Contracts 集成事件。

### 框架与适配器导航

| 项目                           | 关键目录                                                                                                                                                                                                        |
| ------------------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `MudAdmin.Persistence.FreeSql` | `Dictionaries/`、`Directories/`、`Health/`、`Install/`、`Persistence/Repositories`、`Persistence/EntityMappings`、`Persistence/Outbox`、`Persistence/Inbox`、`Persistence/ResourceAuthorization`、`ReadModels/` |
| `MudAdmin.Caching.Redis`       | 缓存、会话、分布式锁、限流与 Redis Pub/Sub                                                                                                                                                                      |
| `MudAdmin.Documents`           | `Common/`、`Excel/`、`Pdf/`、`Print/`、`Extraction/`（PdfPig + PaddleOCR）                                                                                                                                      |
| `MudAdmin.Identity`            | `Security/`（密钥治理）、`Social/`                                                                                                                                                                              |
| `MudAdmin.Platform`            | `Health/`、`Integration/`（MQTT / IP2Region）、`Messaging/`、`Notifications/`、`Scheduling/`、`Serialization/`、`Storage/`                                                                                      |
| `MudAdmin.AI`                  | `Caching/`、`Chat/`、`Models/`、`Quota/`、`Reranking/`、`Retrieval/`、`Runtime/`、`Tools/`、`Workflow/`                                                                                                         |
| `MudAdmin.Seeding`             | `Install/`（种子声明/校验/落库/补种/演示数据），依赖 Persistence.FreeSql                                                                                                                                        |
| `MudAdmin.Install`             | `Install/`（五步向导/探针/配置写/状态/热加载），依赖 Seeding/Hosting/Caching/Scheduling                                                                                                                         |

---

## 环境要求

| 依赖           | 版本                                                                                        | 必需 |
| -------------- | ------------------------------------------------------------------------------------------- | ---- |
| .NET SDK       | .NET 10（多目标 `net10.0;net11.0`，构建 `net11.0` 需 .NET 11 SDK）                          | 必需 |
| 数据库         | MySQL 8.x / PostgreSQL / SQL Server / Oracle / SQLite 任选其一（Aspire 编排使用 MySQL 8.4） | 必需 |
| Redis          | 7.x（Aspire 编排使用 7.4）                                                                  | 必需 |
| Docker Desktop | 可选（Aspire 一键拉起依赖 / 全量集成测试）                                                  | 可选 |
| RabbitMQ       | 可选（调度跨实例广播）                                                                      | 可选 |
| pgvector       | 可选（AI 知识库外部向量存储；默认 BuiltIn，也可选 Qdrant）                                  | 可选 |

> **数据库与缓存连接不预置**。首次启动进入安装向导（`/install`），向导按所选方言探测连通性并写入 Api 内容根下的 `appsettings.Install.json`；也可由环境变量 `FreeSql__ConnectionString` / `Redis__Configuration` 托管。
> 两个执行端都不参与安装、也没有安装入口：只读取自身内容根下的同名文件（安装产出的配置快照，由部署方分发）或编排注入的环境变量，不得配置 `Install:ConfigFile` 反向指向 Api 目录。详见下文「执行端部署与配置分发」。
> 业务表结构由 FreeSql CodeFirst（`UseAutoSyncStructure(true)`）按显式实体映射自动同步，仓库 `db/` 下只有 Quartz 建表脚本，没有业务建表脚本。

---

## 构建与运行

```powershell
dotnet build MudAdmin.slnx

dotnet run --project hosts/MudAdmin.Api          # http://localhost:5000
dotnet run --project hosts/MudAdmin.JobWorker # Quartz 执行端（系统/业务任务）
dotnet run --project hosts/MudAdmin.AIWorker  # AI 知识库索引执行端
```

### 一键拉起依赖（需 Docker）

```powershell
dotnet run --project hosts/MudAdmin.AppHost
```

Aspire 会启动 MySQL 8.4 / Redis 7.4 / RabbitMQ 4.1，并编排 Api、JobWorker 与 AiWorker。

### 配置加载顺序

Api、JobWorker、AiWorker 与 Worker 使用**完全一致**的加载顺序：

1. `appsettings.Shared.json`（四宿主公共键）
2. `appsettings.Shared.{Env}.json`（可选；跨宿主开发/测试覆盖，**发布产物不携带**）
3. `appsettings.json`（宿主差异基线）
4. `appsettings.{Env}.json`（宿主环境覆盖；**发布产物不携带**）
5. `appsettings.Install.json`（**自身内容根下**的安装配置快照）
6. 环境变量（最高）

四个宿主**不共享配置文件**：Api 的安装向导只写 Api 内容根下的 `appsettings.Install.json`；三个执行端都没有安装入口，只读自身内容根下的同名文件（由部署方分发的快照）或编排注入的环境变量，**不得**通过 `Install:ConfigFile` 反向指向 Api 目录。
单机模式安装完成后 Api 会自动热加载连接配置，执行端仍需重启。连接为懒加载：缺依赖时进程可能能启动，但首个业务请求会失败。

### 本地开发配置

开发期跨宿主共用的键只写在 `appsettings.Shared.Development.json`（一份文件改一处，不再有 `appsettings.Local.json`）：

| 配置节                   | 本地默认                  | 来源 / 说明                                                                                |
| ------------------------ | ------------------------- | ------------------------------------------------------------------------------------------ |
| `Jwt:IssuerSigningKey`   | 开发专用签名密钥          | `appsettings.Shared.Development.json`；生产必须由 `Jwt__IssuerSigningKey` 注入（≥32 字节） |
| `Encryption:Password`    | 开发口令                  | 同上；三宿主都必须有，缺失被 `ConfigConsistencyValidator` 拒绝启动                         |
| `Scheduling:UseAdoStore` | `true`                    | 同上；生产单机可保持 `RAMJobStore`，集群必须 `true`                                        |
| `Oss:RootPath`           | `../../data/upload`       | 同上；相对各宿主内容根解析到 `backend/data/upload`，分目录部署必须注入绝对路径             |
| `Cors`                   | `AllowAnyOrigin=true`     | `hosts/MudAdmin.Api/appsettings.Development.json`，仅本地直连前端时放开                    |
| `ApiDecrypt`             | `Enabled=true` + 开发私钥 | 同上，与前端 `.env.development` 配对（2048 位）                                            |
| `FreeSql`                | 连接留空                  | `provider` / `connectionString` 由向导或 `FreeSql__*` 注入                                 |
| `Deployment`             | `Profile=Single`          | 启动自检按形态追加约束                                                                     |
| `Seeds`                  | `AutoSync=true`           | 启动后自动缺补；`DisableOrphanedMenus=true` 停用被裁剪模块的菜单                           |

> 字段加密、JWT、接口解密私钥的生产值一律由部署注入；仓库仅保留本地开发示例密钥，且开发覆盖文件 `CopyToPublishDirectory=Never`（发布产物不含任何开发配置）。配置治理见 [../docs/需求说明-01-系统基础设施.md](../docs/需求说明-01-系统基础设施.md) §FR-2，整改定稿见 [../docs/需求说明-01-系统基础设施.md](../docs/需求说明-01-系统基础设施.md)。

### 出站策略（Outbound）

三处"向外部 URL 发请求"的能力共用一套判定（`SharedKernel.Security.OutboundPolicyGuard`），配置节 `Outbound`：

| 目标                    | 默认         | 说明                                                                  |
| ----------------------- | ------------ | --------------------------------------------------------------------- |
| `Outbound:Workflow`     | `PublicOnly` | 工作流自动化连接器                                                    |
| `Outbound:FormOptions`  | `PublicOnly` | 工作流表单远程数据源                                                  |
| `Outbound:AiRemoteFile` | `Disabled`   | AI 远程文件解析（`Disabled` 即能力关闭，不再有单独的 `Enabled` 开关） |

`Mode` 三态：`Disabled`（禁止出站）/ `PublicOnly`（仅公网地址校验，防 SSRF）/ `AllowList`（白名单 + 公网校验）。
`AllowList` 必须登记 `AllowedHosts`（支持 `*.example.com`，只匹配子域；裸域精确匹配），`Disabled` / `PublicOnly` 必须留空——两者不匹配时启动即失败。

### 执行端部署与配置分发

JobWorker 与 AiWorker 只执行任务，不提供 `/install` 入口，也不创建安装状态。连接参数由 Api 安装向导产出，按部署形态选择分发方式：

| 形态            | 连接配置来源                                                                                                           | 执行端侧要求                                                                                                                                                                                                                |
| --------------- | ---------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 本地发布调试    | 把 Api 目录下的 `appsettings.Install.json` 复制到各执行端目录，每个宿主各持一份快照                                    | 用仓库自带的 `appsettings.Shared.Development.json` 提供开发加密口令与 `Scheduling:UseAdoStore=true`，以 `DOTNET_ENVIRONMENT=Development`（或等价的 `Local`）启动；`appsettings.Local.json` 已移除，需要额外覆盖时用环境变量 |
| Aspire 开发编排 | AppHost 的 `WithReference(mysql/redis/rabbitmq)` 同时给三个宿主注入连接环境变量，无需复制文件                          | 无额外文件；环境变量优先级高于配置文件                                                                                                                                                                                      |
| 生产 / 集群     | 容器编排或密钥管理注入 `FreeSql__ConnectionString` / `Redis__Configuration`（必要时含 `Scheduling__ConnectionString`） | 禁止跨进程文件共享，也不得配置 `Install:ConfigFile` 指向 Api 目录                                                                                                                                                           |

其他约束：

- 本地磁盘对象存储是**共享目录契约**：`Oss:RootPath` 的相对路径按各宿主内容根解析，只适用于仓库内的宿主布局；Api 与执行端分目录部署时必须注入相同的**绝对路径**（`Oss__RootPath`，Windows 盘符/UNC 或 Linux 挂载点），跨机部署改用 S3。否则知识索引 Job 会读不到 Api 上传的原文件（启动日志会输出解析后的绝对根目录，便于比对）。
- 全新安装时安装程序自动生成 `Jwt:IssuerSigningKey` 与 `Encryption:Password` 并写入 `appsettings.Install.json`（判定口径与加密数据防线见 [../docs/install-key-provisioning-plan.md](../docs/install-key-provisioning-plan.md)）。该文件即密钥载体，必须随库备份并限制文件权限；开发环境由 `appsettings.Shared.Development.json` 的示例值优先，不依赖生成密钥。
- `appsettings.Shared.json` 全局开启 `Encryption`，各宿主都必须有 `Encryption:Password`；缺失会被 `ConfigConsistencyValidator` 拒绝启动。本地用开发示例口令，生产由 `Encryption__Password` 注入非示例值（16/24/32 字节）。
- 执行端不签发令牌，因此**不需要** `Jwt:IssuerSigningKey`；JWT 签名密钥只提供给 Api。
- 执行端使用互不相同且与建表脚本一致的 `Scheduling:SchedulerName`/`TablePrefix`（JobWorker=`mudadmin`/`QRTZ_`，AiWorker=`mudadmin-ai`/`QRTZ_AI_`）；AiWorker 额外需要与 Api/JobWorker 相同的 `Oss:RootPath` 绝对路径（知识索引读原文件）。
- 执行端不各自维护任务清单：清单只写在 `appsettings.Shared.json` 的 `SchedulingSlices:{Job|Ai}:Jobs`，宿主只声明"执行哪个切片"；切片缺失或清单为空时拒绝启动。
- `Development` 仅用于本机调试（`Local` 为等价别名，不再有独立 Local 文件或配置），允许仓库示例密钥；开发覆盖文件与宿主 `appsettings.Development.json` 均为 `CopyToPublishDirectory=Never`，发布产物不含任何开发配置。

### 健康检查

- `/health`：存活探针。
- `/health/ready`：就绪探针（数据库 / Redis 等依赖）。
- `Deployment:Profile=Cluster` 时要求 `Scheduling:UseAdoStore=true` + `Scheduling:InstanceRegistry=Redis` + `Scheduling:Broadcast:Transport=RabbitMQ` 三键齐备，否则启动自检直接拒绝。

---

## 请求处理管道

`hosts/MudAdmin.Api/Program.cs` 的中间件顺序（外到内）：

```
ForwardedHeaders → GlobalExceptionHandler → AccessLog → HttpsRedirection → ResponseCompression → CORS
→ UseRouting → InstallGate
→ ApiCrypto
→ XSS
→ Localization
→ OSS 静态文件（私有下载路径）
→ Authentication
→ ClientIdCheck
→ Authorization
→ CurrentUserScope
→ RateLimit
→ RepeatSubmit
→ OperLog
→ SensitiveTerm
→ Controllers（MapControllers）
```

控制器过滤器：`PermissionAuthorizationFilter` + `TranslationResultFilter`；MVC action/result 阶段异常由 `GlobalExceptionFilter`（`Filters/ResultFilters.cs`）转 `R` 错误体，中间件/授权阶段异常由 `Filters/GlobalExceptionHandler`（`UseExceptionHandler`）兜底。MCP 端点在 `MapControllers` 之后单独映射并强制认证。

| 横切能力   | 入口                                                                     | 要点                                                                               |
| ---------- | ------------------------------------------------------------------------ | ---------------------------------------------------------------------------------- |
| 接口解密   | `Middleware/ApiCryptoMiddleware.cs`                                      | `ApiDecrypt`（仅请求解密；开发环境内置 RSA 私钥）；响应仅做字段级加密              |
| 字段级加密 | `Platform/Serialization/Encryption/`                                     | AES / SM4 / RSA / SM2，`Encryption:Enabled` 控制，缺私钥拒绝启动                   |
| XSS 过滤   | `Middleware/XssMiddleware.cs`                                            | 对齐源端 `XssFilter` 的默认放行与 JSON 路径策略                                    |
| 敏感词     | `Middleware/SensitiveTermMiddleware.cs`、`Serialization/SensitiveTerms/` | 请求/响应统一掩码，规则来自 `sys_sensitive_term_rule`                              |
| 限流       | `Middleware/RateLimitMiddleware.cs`                                      | 自研 Redis 固定窗口，按用户 / IP / 集群分区，`[RateLimit]` 标注端点                |
| 防重复提交 | `Middleware/RepeatSubmitMiddleware.cs`                                   | Redis `SetIfNotExists` 去重；支持 `Idempotency-Key`，空体 / multipart 退化为路径键 |
| 操作日志   | `Middleware/OperLogMiddleware.cs`                                        | 结构化参数、脱敏、业务操作标识                                                     |
| 结果翻译   | ResultFilters `TranslationResultFilter`                                  | 消息键对齐源端翻译键                                                               |
| 权限校验   | Filters `PermissionAuthorizationFilter`                                  | `[RequirePermission]` / `[RequireRole]`（超管自动全通）                            |
| 乐观锁     | `Persistence.FreeSql/Persistence/Repositories/`                          | 按 `Version` 做 CAS 更新，0 行转 `ConcurrencyConflictException`                    |
| 领域事件   | `Persistence.FreeSql/Persistence/Outbox`、`Persistence/Inbox`            | 提交前入队，事务提交后发布；Inbox 去重                                             |
| OpenAPI    | `OpenApi/OpenApiGroupExtensions.cs`                                      | 六个文档组：`auth` / `system` / `resource` / `workflow` / `document` / `tool`      |

---

## 领域事件与事务

- **唯一事务开关**：`TransactionPipelineBehavior`（仅对 `ITransactionalCommand` 生效）→ `IUnitOfWork`（`FreeSqlUnitOfWork`）→ Scoped `UnitOfWorkManager`；深度计数支持嵌套命令，只有根命令真正提交。
- 仓储与读侧注入 Scoped `IFreeSql`（`UnitOfWorkManager.Orm` 代理），按调用自动加入当前事务；仓储写成功后调用 `AggregateEvents.MarkSaved(entity)` 登记聚合，**仓储不得构造注入 `IUnitOfWork`**（ArchTests 门禁）。
- 领域事件在根提交前写入 `domain_event_outbox`（与业务同事务），提交后立即发布；发布失败保留 pending 由中继重试，回滚则丢弃、不写发件箱。
- 领域事件**必须存在消费者**；宿主通过 `IdempotentNotificationPublisher` + `sys_event_inbox` 做消费去重，纯日志 / 外部 I/O 消费者标 `[SkipInbox]` 自行保证幂等。
- 跨进程集成事件经 `IIntegrationEventTransport` 扩展（默认空实现）；Outbox 中继按 `Outbox` 选项的 `RetentionDays` / `DeadRetentionDays` / `InboxRetentionDays` 定期清理（默认值见选项类）。
- **禁止** `IAdo.Transaction(Action)` 包裹异步代码（线程本地事务在 async 续体丢失）；事务细节收敛在官方引擎与管道 Behavior。

详见 [../docs/需求说明-01-系统基础设施.md](../docs/需求说明-01-系统基础设施.md) §FR-3、§FR-4。

---

## 任务调度

- **多执行端**：Api 负责管理端 UI 与调度控制，JobWorker / AiWorker 负责执行；执行端不提供调度 HTTP API。
- **存储**：生产默认 `RAMJobStore`；多实例部署必须 `UseAdoStore=true`，连接串缺失时回落业务库（`config.manifest.json` 登记问题项）。
- **跨实例广播**：`Scheduling:Broadcast:Transport=RabbitMQ`。
- **分片**：`StaticSharding.ShardRange` + 实例注册表把 `jobParams` 的 `from,to` 区间切成实例数份，`TestStaticShardingJob` 为示例。
- **MapReduce**：`IMapReduceExecutor` / `InProcessMapReduceExecutor` 提供 map / reduce 语义，Demo 模块含注解式示例。
- **内置作业**：调度日志 / 操作日志 / AI 会话清理（Platform）；知识库索引、向量删除与同步（AiKnowledge）；文档回收站与访问日志清理（DocumentLibrary）；流程定时事件、触发分发与保留期清理（Workflow）。

---

## 消息推送（SSE）

- SSE 客户端通过 `clientid` / `connectionId` Query 标识，令牌走 `Authorization` 请求头，不进 URL。
- `SseSessionManager` 按 `(userId, connectionId)` 登记：同一标签页重连幂等替换，不同标签页并存；被顶替连接收到 `kicked`。
- 订阅 Redis 主题 `global:message` 与 `session-revoked`，跨节点广播；主题不可用时降级为本节点投递，已撤销会话立即断流。
- 后台心跳维护连接活性，并按周期复验会话有效性；连接数上限、心跳间隔均由配置控制。

详见 [../docs/需求说明-01-系统基础设施.md](../docs/需求说明-01-系统基础设施.md) §FR-7、§FR-14。

---

## AI 对话与知识库

### AI 对话

- 控制器：`Controllers/Ai/`（`ai`、`ai/model`、`ai/agent`、`ai/prompt`、`ai/tool`、`ai/mcp-server`、`ai/session`、`ai/usage`）。
- 适配器：`framework/MudAdmin.AI`，基于 Microsoft Agent Framework + Microsoft.Extensions.AI。
- 模型注册：`sys_ai_model` 每行绑定 `IChatClient`；`Ai:Enabled=false` 或没有启用模型时，聊天链路抛出业务异常并提示在「AI 模型配置」中启用模型，`/ai/config` 降级为未启用态。
- 智能体：版本、发布、回滚、工具授权、提示词模板与变量；多模态附件先登记元数据，用户确认后才上传。
- MCP：服务端 `/mcp` 暴露工具；客户端接入外部 MCP Server，不可达时降级为空工具集，不影响对话主链路。
- 会话：历史落库、多端隔离、SSE 流式回复、附件与引用回溯、用量与配额统计。
- 平台级工程约束：模型注册、额度、流式对话与 MCP 工具统一在 `framework/MudAdmin.AI`（`Chat` / `Models` / `Quota` / `Tools` / `Runtime`），不向业务模块回流。

详见 [../docs/需求说明-05-AI.md](../docs/需求说明-05-AI.md)。

### AI 知识库（RAG）

- 模块：`modules/AIKnowledge`，管理端页面在 `frontend/admin/src/views/ai-knowledge`，业务端 / APP 走只读目录接口。
- 信息架构：一级目录「AI 知识库」下挂知识库（治理）/ 文档与索引（跨库运维台）/ 召回测试三个子页，单库工作台为隐藏路由（FR-14）。
- 入库：文档导入 → 文本抽取（PdfPig / NPOI / PaddleOCR）→ 多策略分块（递归 / TokenAware / 分层 / 语义 / 父子块）→ 向量化。
- 检索：向量召回 + 关键词召回（`FTS5` / `pg_trgm` / `LIKE`）→ RRF 融合 → 去重 / MMR → 重排（远程模型接口）→ 引用回溯。
- 查询增强：Query Condense / Query Expand 可配置开关。
- 向量存储：`BuiltIn`（默认，小规模零依赖）/ `PgVector` / `Qdrant`；外部连接只由部署注入。
- 治理：知识库行级授权复用统一资源授权；提供配额限制、检索 Trace 采集与召回质量评测测试。
- 跨库运维：`ai/knowledge/ops/{documents,summary,vector-deletes,status}` 提供可见性收窄的队列、计数、死信与运行期诊断；跨库批量重跑/删除按库分组复用单库命令，部分成功语义。
- 召回调试：管理端支持 1–20 库同查与按库分组；导出 `{id}/preview/export`（单库）/ `preview/export`（多库，xlsx 含知识库列）。

详见 [../docs/需求说明-06-AI知识库.md](../docs/需求说明-06-AI知识库.md)。

---

## 文档中心

- 模块：`modules/DocumentLibrary`，管理端页面在 `document/*`，业务端 / APP 提供收藏、最近、共享、回收站与详情预览。
- 分类、标签、回收站、分享（含密码与公开访问）、访问日志、统计报表、文档级授权。
- 文本抽取与预览：Office / PDF / 图片 OCR；前端预览走 `@vue-office/*` 与 `@file-viewer/pptx`。
- 文件元数据统一走对象存储，业务表只存引用；删除与清理走异步作业。
- 分享支持密码与公开链接，访问记录写入文档访问日志；分享落地页由前端 `@mud/documents` 复用。

详见 [../docs/需求说明-04-文档管理.md](../docs/需求说明-04-文档管理.md)。

---

## 统一资源授权、业务应用与单据规则

- **统一资源授权**：`sys_resource_grant` + `IResourceGrantService`，资源侧实现 schema 声明；文档、工作流发起范围、AI 知识库共用同一套授权语义（owner + grant + data scope，加法授权，OR 组合）。入口 `GET /system/resource-access/schema/{resourceType}` 返回授权 UI 元数据。
- **业务应用**：`sys_business_app` 维护业务应用目录，`sys_menu.domain` 区分管理端 / 业务端·APP；APP 入口按授权裁剪，无权限不显示宫格。
- **单据规则**：`system/billRule` 提供模板 DSL、原子取号、服务端预览与显式重置；在线表单与代码生成共用同一编号能力。

详见 [../docs/需求说明-02-组织机构权限架构.md](../docs/需求说明-02-组织机构权限架构.md) §FR-5、[../docs/需求说明-01-系统基础设施.md](../docs/需求说明-01-系统基础设施.md) §FR-12。

---

## 工作流模块

`modules/Workflow` 在 .NET 侧重写 warm-flow 的**办理语义与设计器契约**，运行态采用轻量令牌模型与显式办理链，**不保留 warm-flow 的 12 表映射**。详见 [../docs/需求说明-03-工作流.md](../docs/需求说明-03-工作流.md)。

| 源端概念                     | .NET 对应                                                               |
| ---------------------------- | ----------------------------------------------------------------------- |
| warm-flow 定义 / 节点 / 跳线 | `FlowDefinitionJsonDtos`：JSON 中 `nodeList` / `skipList` 字段 1:1 对齐 |
| 办理语义 / DAO               | `WorkflowEngine`（门面）+ `FlowEngineRepository`（状态装载与提交）      |
| 结构校验                     | `FlowDefinitionRules`：入线/出线、必经节点、目标节点同名唯一、禁止自环  |
| 网关出线                     | `WorkflowPath`：表达式按变量求值，取首个命中                            |
| 变量合并                     | `WorkflowVariables`：节点表单 → 流程变量 → 追加变量（后者覆盖）         |
| LiteFlow 办理链              | 显式责任链：办理人处理 → 监听器 → 执行 → 出口监听器                     |
| warm-flow UI HTTP 契约       | `/workflow/designer/**` 等端点按 warm-flow UI 契约实现                  |

覆盖通过 / 退回 / 驳回 / 撤销 / 拿回 / 任意跳转 / 转办 / 终止 / 会签 / 票签 / 委派 / 加减签 / 互斥并行网关 / 超时自动审批；含事件等待与定时·消息启动、边界事件、监听器、SpEL 命名 Bean、表单与 `execute`、抄送与待办通知、着色与请假示例。

详见 [../docs/需求说明-03-工作流.md](../docs/需求说明-03-工作流.md)。

---

## 测试与门禁

一条命令跑默认后端门禁：

```powershell
./tools/gate.ps1                    # 构建 + tests/**/*.csproj 全部测试工程 + 离线集成（Category=Component）
./tools/gate.ps1 -IncludeGenSmoke   # 额外验证代码生成产物可编译
```

分套执行：

```powershell
dotnet test tests/MudAdmin.ArchTests              # 分层 / 依赖 / 配置清单 / 事务 / 命名门禁
dotnet test tests/MudAdmin.ContractTests          # OpenAPI schema diff + 黄金报文 + 权限目录基线
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
dotnet test tests/MudAdmin.Modules.AiKnowledge.Tests
dotnet test tests/MudAdmin.Modules.DocumentLibrary.Tests
dotnet test tests/MudAdmin.IntegrationTests       # 需要 Docker
```

- **离线集成测试**（不连库 / Docker）覆盖 ApiCrypto、DI 冒烟、翻译、JSON 管线、权限过滤器、SSE、认证扩展、当前用户作用域、敏感词、防重复提交、操作日志、Web 管线、可观测、OSS 端点、转发头、clientid、AI 工具目录等；具体过滤条件见 `tools/gate.ps1`。
- `TransactionScopeTests` 可用环境变量 `MUDADMIN_TEST_MYSQL` 指向本地库；RabbitMQ 用例在无 Docker 时自动跳过。
- 契约基线更新用 `./tools/contract-gate.ps1 -UpdateBaseline`，审查后再提交。
- `dotnet build` 当前存在既有 warning（`TreatWarningsAsErrors=false`），不要顺手修无关 warning 而扩大 diff。

---

## 工具集

| 工具                          | 用途                                                                                                         |
| ----------------------------- | ------------------------------------------------------------------------------------------------------------ |
| `tools/gate.ps1`              | 默认交付门禁：构建 + 后端测试套件 + 离线集成                                                                 |
| `tools/contract-gate.ps1`     | OpenAPI 契约门禁；`-UpdateBaseline` 更新基线                                                                 |
| `tools/SeedDiff`              | 只读对账：代码声明种子 vs 目标库现状，不写库、不建表；支持 MySQL / PostgreSQL / SQL Server / Oracle / SQLite |
| `tools/SeedSmoke`             | 在指定空库建表 → 执行两遍种子同步 → 校验幂等（第二遍零新增）                                                 |
| `tools/GenCompileSmoke`       | 生成代码 → 编译 → 校验产物可编译                                                                             |
| `tools/AiVectorProviderSmoke` | PgVector / Qdrant 向量存储连通性与读写冒烟；显式设置环境变量后运行，不参与默认门禁                           |

---

## 扩展模块

新增业务模块照 `MudAdmin.Modules.Demo` 的范式建立四层（Domain / Application / Persistence / Controllers），并遵守：

- 只允许引用 `SharedKernel`、`Api.Contracts`、`Infrastructure.Abstractions`。
- 表名/列名使用显式实体映射，不依赖约定式复数命名；FreeSql CodeFirst 自动同步结构。
- 种子数据只以 C# 实例声明（`IInstallSeedContributor`），禁止新增 `db/seeds/*.sql`。
- 模块菜单 / 字典 / 参数使用独立 ID 段并登记 `IInstallSeedContributor.IdRange`。
- 对外契约与集成事件放 `Api.Contracts`，不暴露模块内部实体。
- 新增测试项目时同步加入 `MudAdmin.slnx` 与门禁。

完整范式与代码生成（`/tool/gen`）说明见 [AGENTS.md](AGENTS.md) 与 [../docs/需求说明-01-系统基础设施.md](../docs/需求说明-01-系统基础设施.md) §FR-13。

---

## 种子数据规范

- **单一来源**：菜单 / 字典 / 参数只以 C# 类实例声明（核心 `InstallSeedData`，模块实现 `IInstallSeedContributor`）；禁止新增 `db/seeds/*.sql`。
- **声明与落库分离**：模块只声明数据，Domain 实体由 `InstallSeedCatalog` 收集、`ModuleSeedSynchronizer` 校验并缺补落库。
- **ID 段**：核心菜单 `< 1761400000000020000`；新模块菜单从 `1761400000000020000` 起、字典从 `1761602000000000000` 起、参数从 `1761700000000000100` 起；沿用既有段的模块用 `IdRange` 自行声明，未登记会告警、越界会被拦截。
- **运行期补种**：`Seeds:AutoSync`（默认 true）启动后自动缺补；`Seeds:DisableOrphanedMenus`（默认 true）停用被裁剪模块的菜单而不删除，重新启用后自动恢复。
- **演示数据**：只经安装向导或 `POST /system/module-seed/demo-data` 写入；运行期自动补种 / 手工同步永不补演示数据。
- **门禁**：`ArchTests.SeedDataArchitectureTests` 阻止重新提交 `db/seeds/*.sql`；对账与幂等验证使用 `tools/SeedDiff`、`tools/SeedSmoke`。

---

## 工程约定

- 注释、日志、用户可见错误文案统一使用中文；日志一律走 `[LoggerMessage]` 源生成。
- 业务代码禁止 `DateTime.Now` / `DateTimeOffset.Now`，统一注入 `TimeProvider`；持久化基准为 UTC，日历日期用 `[CalendarDate]` 保持浮空。
- 包版本只写在 `Directory.Packages.props`（CPM），csproj 使用无版本 `<PackageReference>`。
- 仓储接口只暴露聚合根，查询侧走读模型 / DTO；禁止在控制器直接拼接 SQL。
- 新增/删除配置键必须同步 `backend/config.manifest.json`（并标注 `level: decision|wiring`，`wiring` 条目写明"禁止修改"）；启动自检 `ConfigConsistencyValidator` 在四个宿主同时执行，`Error` 拒绝启动；单节自洽由 `SchedulingOptionsValidator` / `RetentionOptionsValidator` / `OutboundPolicyOptionsValidator` 在 `ValidateOnStart` 拒绝启动。
- 事务、事件、审计、加解密、幂等、权限、翻译、操作日志统一由管道 / 中间件处理，业务代码只关注自身逻辑。
- 交付前必须跑通 `./tools/gate.ps1`；工程清单由脚本扫描 `tests/**/*.csproj` 自动发现，**新增测试工程不需要改脚本**，但必须同步进 `MudAdmin.slnx`（`TestSuiteManifestArchitectureTests` 反向校验）。

---

## 开源致谢

| 项目                                                       | 说明                                                             |
| ---------------------------------------------------------- | ---------------------------------------------------------------- |
| [RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus) | 后端 Java 源端，功能与接口对齐对象                               |
| [warm-flow](https://gitee.com/dromara/warm-flow)           | 工作流语义基准：办理语义、节点模型与设计器 HTTP 契约（非表映射） |
| [PaddleOCR](https://github.com/PaddlePaddle/PaddleOCR)     | 文档文本抽取的图片识别能力来源                                   |

各上游项目的许可条款以对应仓库 `LICENSE` 为准；本仓库自身以 MIT 发布，第三方声明见 [../THIRD-PARTY-NOTICES](../THIRD-PARTY-NOTICES)。

---

## 文档

本文档在仓库根 [../docs/](../docs)。需求基线共 6 篇，按能力域划分：

1. [需求说明-01-系统基础设施.md](../docs/需求说明-01-系统基础设施.md) — 安装、配置、数据与事务、事件、审计与可观测、调度、推送、导入导出、三端底座
2. [需求说明-02-组织机构权限架构.md](../docs/需求说明-02-组织机构权限架构.md) — 组织目录、认证与会话、功能权限、数据范围、资源授权、三端域隔离
3. [需求说明-03-工作流.md](../docs/需求说明-03-工作流.md) — 流程设计、在线表单、发起范围、办理与流转、集成
4. [需求说明-04-文档管理.md](../docs/需求说明-04-文档管理.md) — 文档生命周期、分类标签、授权与分享、回收站、统计
5. [需求说明-05-AI.md](../docs/需求说明-05-AI.md) — 对话、会话、附件、智能体、模型、工具与 MCP、配额用量
6. [需求说明-06-AI知识库.md](../docs/需求说明-06-AI知识库.md) — 知识库治理、索引与检索、引用、权限、智能体融合

工程骨架与硬约束见 [AGENTS.md](AGENTS.md)。契约夹具在 `../docs/contracts/`（`workflow-form-controls.json`、`workflow-form-validation-cases.json`、`workflow-form-field-descriptors.json`、`bill-code-segments.json`，由单测按该路径加载）；系统规划蓝图见 `../docs/blueprint/system-blueprint-prd.html`。
