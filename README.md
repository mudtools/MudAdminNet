# MudAdmin.Net

Java [RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus) 6.x 的 **.NET 10/11 + Vue 3** 重写版本。

后端采用 **DDD + CQRS（Mediator）+ FreeSql** 分层架构，前端是以 `frontend/` 为根的 **pnpm workspace**：管理端由 **bell-plus / Vben 5.7** 演进而来，另有业务工作台和 Vant + Capacitor 移动 APP，共享包统一请求、会话、存储、UI、AI、文档与工程化能力。
项目以 **.NET 全量承载**，不保留 Java 双栈或分流网关。

> 详细架构约束见 [backend/AGENTS.md](backend/AGENTS.md)（改动后端前必读）与 [AGENTS.md](AGENTS.md)（跨目录导航约定）。

---

## 能力总览

| 能力域         | 关键实现                                                                                                                                                         | 入口                                                        |
| -------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------- |
| 安装向导       | 首次启动进入 `/install`，探测数据库/缓存/向量存储、建表、写入种子、落盘部署配置；单机模式安装完成后 Api 热加载连接配置，向量存储需重启两宿主 | `hosts/MudAdmin.Api/Controllers/Install`                    |
| 认证鉴权       | JWT + Redis 会话双重校验 + refresh 单次轮换 + BCrypt（兼容 hutool `$2a$`）+ clientid 校验 + 默认认证兜底 + 权限过滤器 + 跨端授权票据                               | `hosts/MudAdmin.Api/Controllers/AuthController.cs`          |
| 组织与权限     | 用户 / 角色 / 部门 / 岗位 / 菜单（按端分页签）/ 客户端 / 业务应用 / 社交登录 / 字典 / 参数 / 公告 / 敏感词 / 角色成员，含数据权限与乐观锁                          | `hosts/MudAdmin.Api/Controllers/System`                     |
| 统一资源授权   | `sys_resource_grant` 单表承载文档、工作流发起范围、AI 知识库的行级授权；加法授权 + 数据范围 OR 组合，前端统一 `ResourceGrantEditor`                                | `IResourceGrantService`、`/system/resource-access/schema/*` |
| 监控运维       | 服务器 / 缓存 / 在线用户 / 登录日志 / 操作日志 / 调度任务 / 调度日志                                                                                              | `hosts/MudAdmin.Api/Controllers/Monitor`                    |
| 任务调度       | Quartz 双宿主（Api 管理端 + JobWorker 执行端）、AdoJobStore、RabbitMQ 跨实例广播、分片、MapReduce                                                                  | `hosts/MudAdmin.Api/Controllers/Monitor`                    |
| 消息推送       | SSE 长连接 + Redis Pub/Sub 跨节点广播、登录欢迎推送、多标签页并存、会话撤销联动、心跳复验                                                                         | `hosts/MudAdmin.Api/Controllers/Push`                       |
| 工作流         | [warm-flow](https://gitee.com/dromara/warm-flow) 办理语义与设计器契约移植（.NET 原生轻量令牌模型）：分类 / 定义 / 设计器 / 表单 / SpEL / 办理 / 事件等待 / 抄送 / 触发器 / Webhook / 打印模板 | `modules/MudAdmin.Modules.Workflow`                         |
| AI 对话        | Microsoft Agent Framework（Agent + Workflows）+ MCP 服务端/客户端 + 多模型注册 / 智能体版本 / 提示词 / 工具授权 / 会话历史 / 多模态附件 / 用量配额 / 多端对话     | `hosts/MudAdmin.Api/Controllers/Ai`、`framework/MudAdmin.Ai` |
| AI 知识库      | RAG 全链路：文档导入与文本抽取（含 OCR）/ 多策略分块 / 向量与关键词混合召回 / RRF 融合 / 重排 / 引用回溯 / 配额 / 资源授权                                         | `modules/MudAdmin.Modules.AiKnowledge`                      |
| 文档中心       | 文档列表（卡片/列表）/ 分类 / 标签 / 回收站 / 分享与公开访问 / 访问日志 / 统计报表 / 文档级授权；Office 与 PDF 前端预览                                             | `modules/MudAdmin.Modules.DocumentLibrary`                  |
| 业务应用       | 业务应用目录与「我的应用」、菜单域（管理端 / 业务端·APP）、APP 入口按授权裁剪                                                                                     | `hosts/MudAdmin.Api/Controllers/System/SysBusinessAppController.cs` |
| 单据规则       | 单据编号模板 DSL + 数据库原子取号 + 服务端预览/显式重置，供在线表单、业务模块与代码生成共用                                                                       | `hosts/MudAdmin.Api/Controllers/System/SysBillRuleController.cs` |
| 代码生成       | 数据库表结构导入 → 按模块范式生成 Domain/Application/Persistence/Controllers 代码，产物可编译                                                                     | `hosts/MudAdmin.Api/Controllers/Tool`                       |
| 对象存储       | 本地磁盘兜底 + S3 兼容（AWS SDK），多配置源                                                                                                                      | `hosts/MudAdmin.Api/Controllers/Resource`                   |
| 文档处理       | NPOI 导入导出 / PDFsharp-MigraDoc PDF / 打印渲染 / PdfPig 文本抽取 / PaddleOCR 图片识别                                                                            | `framework/MudAdmin.Documents`                              |
| 事务性消息     | 领域事件 Outbox（提交前入队）+ Inbox 去重（`sys_event_inbox`）；跨进程集成事件经 `IIntegrationEventTransport` 扩展                                                   | `framework/MudAdmin.Persistence.FreeSql/Persistence/Outbox` |
| 接口加解密     | 字段级 AES/SM4/RSA/SM2 加密 + 接口级 RSA+AES 请求解密                                                                                                            | `hosts/MudAdmin.Api/Serialization`                          |
| 集成能力       | MQTT 客户端（MQTTnet 5）+ IP 归属地离线库（IP2Region xdb）+ 短信/邮件验证码                                                                                       | `framework/MudAdmin.Platform/Integration`                  |
| 可观测         | OpenTelemetry（AspNetCore/HTTP/Runtime）+ Serilog + `TraceId` 富化 + 存活/就绪探针                                                                                | `/health`、`/health/ready`                                  |
| 部署形态       | `Single`（单机全功能）/ `ApiOnly`（无执行端）/ `Cluster`（多实例，三键齐备才放行）                                                                                | 配置节 `Deployment:Profile`                                 |

---

## 界面预览

以下截图来自管理端运行时，按功能分组展示。

### 登录与工作台

|                        登录                         |                        工作台                        |                               偏好设置                                |
| :-------------------------------------------------: | :--------------------------------------------------: | :-------------------------------------------------------------------: |
| <img src="images/login.png" alt="登录" width="300"> | <img src="images/home.png" alt="工作台" width="300"> | <img src="images/Preferences_Setting.png" alt="偏好设置" width="300"> |

### 组织与权限

|                        用户管理                        |                        角色管理                        |                        部门管理                        |
| :----------------------------------------------------: | :----------------------------------------------------: | :----------------------------------------------------: |
| <img src="images/user.png" alt="用户管理" width="300"> | <img src="images/role.png" alt="角色管理" width="300"> | <img src="images/dept.png" alt="部门管理" width="300"> |

|                        岗位管理                        |                        菜单管理                        |                        字典管理                        |
| :----------------------------------------------------: | :----------------------------------------------------: | :----------------------------------------------------: |
| <img src="images/post.png" alt="岗位管理" width="300"> | <img src="images/menu.png" alt="菜单管理" width="300"> | <img src="images/dict.png" alt="字典管理" width="300"> |

### 调度与工作流

|                          调度任务                           |                               工作流定义                                |
| :---------------------------------------------------------: | :---------------------------------------------------------------------: |
| <img src="images/scheduler.png" alt="调度任务" width="300"> | <img src="images/workflow_definition.png" alt="工作流定义" width="300"> |

### AI 对话与模型管理

|                          AI 对话                           |                           AI 模型                            |                              AI 模型编辑                              |
| :--------------------------------------------------------: | :----------------------------------------------------------: | :-------------------------------------------------------------------: |
| <img src="images/assistant.png" alt="AI 对话" width="300"> | <img src="images/aimodel.png" alt="AI 模型" width="300"> | <img src="images/aimodeledit.png" alt="AI 模型编辑" width="300"> |

### AI 智能体与工具

|                            AI 智能体                            |                            智能体对话                             |
| :-------------------------------------------------------------: | :---------------------------------------------------------------: |
| <img src="images/ai-agentpng.png" alt="AI 智能体" width="300"> | <img src="images/assistant_agent.png" alt="智能体对话" width="300"> |

|                          AI 工具授权                          |                          用量分析                          |
| :-----------------------------------------------------------: | :--------------------------------------------------------: |
| <img src="images/ai-tools.png" alt="AI 工具授权" width="300"> | <img src="images/ai-usage.png" alt="用量分析" width="300"> |

### AI 知识库

|                          AI 知识库                          |                              知识库文档                               |                              文档分段查看                               |
| :--------------------------------------------------------: | :-------------------------------------------------------------------: | :---------------------------------------------------------------------: |
| <img src="images/ai-knowledge.png" alt="AI 知识库" width="300"> | <img src="images/ai-knowledge-document.png" alt="知识库文档" width="300"> | <img src="images/ai-knowledge-document-section.png" alt="文档分段查看" width="300"> |

### 文档中心

|                          文档列表                           |                              文档预览                                |
| :---------------------------------------------------------: | :------------------------------------------------------------------: |
| <img src="images/documents.png" alt="文档列表" width="300"> | <img src="images/documents_preview.png" alt="文档预览" width="300"> |

---

## 技术栈

### 后端

| 领域        | 选型                                                                                                                        |
| ----------- | --------------------------------------------------------------------------------------------------------------------------- |
| 语言/运行时 | C# / .NET 10/11（解决方案多目标 `net10.0;net11.0`）                                                                            |
| ORM         | FreeSql 3.5.312（MySQL / PostgreSQL / SQL Server / Oracle / SQLite，显式实体映射，CodeFirst 自动同步表结构）                 |
| CQRS / 事件 | Mediator 3.0.2（源生成器自动发现 Handler）                                                                                  |
| 缓存/分布式 | Redis（SE.Redis 3.4.35）+ HybridCache 10.11.1 + DistributedLock.Redis 1.1.1                                                 |
| 认证        | JWT + Redis 会话 + BCrypt.Net-Next 4.2.1                                                                                    |
| 调度        | Quartz.NET 4.7.3（net10）/ 4.8.1（net11）                                                                                   |
| 消息        | 自研 Outbox/Inbox + RabbitMQ.Client 7.2.2（调度跨实例广播 / 集成事件扩展点）                                                |
| 推送        | SSE + Redis Pub/Sub                                                                                                         |
| 校验        | FluentValidation 12.2.0（用例级管道）                                                                                       |
| 存储        | AWSSDK.S3 4.1.0.1                                                                                                           |
| 文档/OCR    | NPOI 2.8.1 / PDFsharp-MigraDoc 6.2.4 / PdfPig 0.1.16 / SimdPaddleOCR 2.2.0 / SkiaSharp 3.119.4                              |
| AI / MCP    | Microsoft.Agents.AI 1.28.0 + Microsoft.Extensions.AI 10.11.1（net11：11.0.1）+ MCP C# SDK 2.4.0 + OpenAI SDK 2.15.0          |
| 向量/重排   | BuiltIn 进程内余弦 / PostgreSQL pgvector（Npgsql 5.0.18）/ Qdrant；Microsoft.ML.Tokenizers 3.0.0 + ONNX Runtime 1.32.0       |
| 日志/可观测 | Serilog 4.4.1 + OpenTelemetry 1.21.0                                                                                        |
| API 文档    | Microsoft.AspNetCore.OpenApi 10.0.15 + Scalar 3.0.0                                                                          |
| 测试        | xunit 2.9.3 + Testcontainers 4.17.0 + NetArchTest 1.3.2 + NSubstitute 6.2.0                                                  |
| 开发编排    | Aspire 13.6.5                                                                                                               |

### 前端

前端 workspace 包含三个应用与十个共享包：

- `@mud/admin-web`：管理端，基于 [bell-plus](https://gitee.com/dapppp/bell-plus) 演进，面向系统管理员。
- `@mud/biz-web`：业务工作台，复用 PC 共享 UI、工作流、AI 与文档能力。
- `@mud/mobile-app`：移动端，使用 Vant + Capacitor，同时构建 H5 与原生资源。
- `@mud/contracts`、`@mud/core`、`@mud/foundation`、`@mud/stores`、`@mud/styles`、`@mud/ui`、`@mud/shell`、`@mud/workflow`、`@mud/ai`、`@mud/documents`：契约、HTTP/SSE/会话、加密与 i18n 数据、状态、样式、UI、布局、工作流、AI 视图与逻辑、文档 API/预览/分享共享能力。

bell-plus 本身基于 [Vben 5.7](https://github.com/vbenjs/vue-vben-admin) 重构为单仓，许可证 MIT。
详见 [frontend/admin/README.md](frontend/admin/README.md) 的「上游与致谢」。

| 领域         | 选型                                                                                                                  |
| ------------ | --------------------------------------------------------------------------------------------------------------------- |
| 框架         | Vue 3.5.46 + Vue Router 5.5.1 + Pinia 4.1.0（PC）；移动端使用 vue-router                                              |
| 构建         | Vite 8.3.8（rolldown）+ TypeScript 6.0.3                                                                              |
| PC 组件库    | antdv-next 1.8.2 + @antdv-next/icons                                                                                  |
| 移动组件库   | Vant 4.10.2 + Capacitor 8.6.3                                                                                         |
| 样式         | Tailwind CSS 4.3.3（CSS-first `@theme`）+ Sass                                                                        |
| 请求         | 共享 `@mud/core` runtime：alova 3.5.3 + axios 1.19.0 adapter                                                          |
| PC 表格      | vxe-table 4.20.9 + vxe-pc-ui 4.16.25                                                                                  |
| 表单设计     | form-create-antd-designer-next 3.5.5 + @form-create/antdv-next 3.3.6                                                  |
| 图表 / 编辑器 | echarts 6.1.0 / @tiptap 3.30.1                                                                                        |
| 文档预览     | @vue-office/docx 1.6.3 / @vue-office/excel 1.7.14 / @vue-office/pdf 2.0.10 / @file-viewer/pptx 3.3.7                   |
| 国际化       | vue-i18n 11.4.23                                                                                                      |
| 测试         | Vitest 5.1.1（happy-dom 21.0.4）+ @vue/test-utils 2.6.0                                                               |
| 包管理       | pnpm 12.21.0（`frontend/` workspace 根）                                                                              |

---

## 仓库结构

```
mudadmin/
├── backend/                          # .NET 解决方案 MudAdmin.slnx（27 个项目）
│   ├── framework/                    # 共享框架与适配器（12 个项目）
│   │   ├── MudAdmin.SharedKernel/       # 领域原语、R<T>/PageResult、纯标记特性、Options（零 Web/ORM 依赖）
│   │   ├── MudAdmin.Api.Contracts/      # 跨模块契约：DTO / 端口 / 集成事件 / 调度抽象
│   │   ├── MudAdmin.Domain/             # 系统域聚合（System / Tool / Shared）
│   │   ├── MudAdmin.Application/        # 用例：Command / Query / Handler / 管道 Behaviors
│   │   ├── MudAdmin.Infrastructure.Abstractions/ # 模块可引用的抽象（映射 SPI / 调度作业基类 / 安装种子等）
│   │   ├── MudAdmin.Documents/          # 文档能力：Excel / PDF / 打印 / 文本抽取 / OCR
│   │   ├── MudAdmin.Persistence.FreeSql/ # FreeSql 持久化、Outbox / Inbox、读模型、统一资源授权
│   │   ├── MudAdmin.Caching.Redis/      # Redis 缓存、会话与消息总线
│   │   ├── MudAdmin.Identity/           # 登录、令牌、密钥治理、社交登录
│   │   ├── MudAdmin.Platform/           # 平台集成：调度 / 通知 / MQTT / OSS / 加密 / 推送 / 健康检查
│   │   ├── MudAdmin.Ai/                 # Microsoft Agent Framework + M.E.AI + MCP + 重排
│   │   └── MudAdmin.Infrastructure/     # 组合根：Install / Observability / Configuration / Context / Push
│   ├── modules/                      # 纵向切片模块
│   │   ├── MudAdmin.Modules.Demo/       # 模块样板（新增模块照此范式）
│   │   ├── MudAdmin.Modules.Workflow/   # 工作流模块（warm-flow 移植）
│   │   ├── MudAdmin.Modules.DocumentLibrary/ # 文档中心
│   │   └── MudAdmin.Modules.AiKnowledge/      # AI 知识库与 RAG 检索
│   ├── hosts/
│   │   ├── MudAdmin.Api/                # 薄宿主：控制器 + 过滤器 + 中间件 + JSON 管线 + 组合根
│   │   ├── MudAdmin.AppHost/            # Aspire 开发编排（MySQL/Redis/RabbitMQ + 双宿主）
│   │   └── MudAdmin.JobWorker/          # Quartz 执行宿主
│   ├── tests/                        # 8 个测试项目：Arch / Contract / Unit / Integration / Demo / Workflow / AiKnowledge / DocumentLibrary
│   ├── tools/                        # gate.ps1 / contract-gate.ps1 + SeedDiff / SeedSmoke / GenCompileSmoke / AiVectorProviderSmoke
│   ├── appsettings.Shared.json       # 双宿主公共配置（Outbox / Display / Observability / Mqtt / Scheduling.Broadcast）
│   └── config.manifest.json          # 配置清单（新增/删除配置键必须同步登记）
├── frontend/                         # pnpm workspace 根，根脚本与 catalog 所在目录
│   ├── admin/                        # 管理端 @mud/admin-web（bell-plus / Vben 5.7 演进）
│   ├── home/                         # 业务工作台 @mud/biz-web
│   ├── app/                          # 移动端 @mud/mobile-app（Vant + Capacitor）
│   ├── packages/                     # contracts / core / foundation / stores / styles / ui / shell / workflow / ai / documents
│   ├── internal/                     # workspace 内部 ESLint / Stylelint / TypeScript / Vite 配置
│   └── scripts/                      # 根 lint、测试、边界/重复/密钥/API 漂移/产物检查与部署脚本
├── db/quartz/                        # Quartz 多方言建表脚本（QRTZ_mysql/oracle/postgres/sqlite/sqlserver）
├── docs/                             # 方案与实施文档（blueprint / specs / contracts）
└── images/                           # README 截图
```

后端分层依赖方向由 `backend/tests/MudAdmin.ArchTests` 强制守护，违规即测试失败：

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
          MudAdmin.Infrastructure             ← 组合根
                    |
   MudAdmin.Api / JobWorker（宿主）  +  MudAdmin.Modules.*（纵向切片）
```

模块只允许引用 `SharedKernel`、`Api.Contracts` 与 `Infrastructure.Abstractions`，禁止直接引用适配器、组合根或其他模块；模块间通信只走 Contracts 集成事件。

---

## 环境要求

| 依赖           | 版本                                                                                            | 必需 |
| -------------- | ----------------------------------------------------------------------------------------------- | ---- |
| .NET SDK       | .NET 10（多目标 `net10.0;net11.0`，构建 `net11.0` 需 .NET 11 SDK）                               | 必需 |
| Node.js        | `^22.18.0 \|\| ^24.0.0`                                                                         | 必需 |
| pnpm           | `>= 11`（仓库锁定 `pnpm@12.21.0`）                                                              | 必需 |
| 数据库         | MySQL 8.x / PostgreSQL / SQL Server / Oracle / SQLite 任选其一（Aspire 编排使用 MySQL 8.4）     | 必需 |
| Redis          | 7.x（Aspire 编排使用 7.4）                                                                      | 必需 |
| Docker Desktop | 可选（Aspire 一键拉起依赖 / 全量集成测试）                                                      | 可选 |
| RabbitMQ       | 可选（调度跨实例广播）                                                                          | 可选 |
| pgvector       | 可选（AI 知识库外部向量存储；默认 BuiltIn，也可选 Qdrant）                                      | 可选 |

> **数据库与缓存连接不预置**。首次启动进入安装向导（`/install`），向导按所选方言（MySQL / PostgreSQL / SQL Server / Oracle / SQLite）探测连通性并写入 Api 内容根下的 `appsettings.Install.json`；
> 也可由环境变量 `FreeSql__ConnectionString` / `Redis__Configuration` 托管。
> JobWorker 不参与安装、也没有安装入口：它只读取**自身内容根下**的同名文件（安装产出的配置快照，由部署方分发），或由编排注入的环境变量，不会反向读取 Api 的私有文件。详见「快速开始」与 [backend/README.md](backend/README.md) 的 JobWorker 部署说明。
> 业务表结构由 FreeSql CodeFirst（`UseAutoSyncStructure(true)`）按显式实体映射自动同步，仓库 `db/` 下**只有** Quartz 建表脚本，没有业务建表脚本。

---

## 快速开始

### 1. 一键拉起依赖（推荐，需 Docker）

在 `backend/` 下执行，Aspire 会启动 MySQL 8.4 / Redis 7.4 / RabbitMQ 4.1，并编排 Api 与 JobWorker：

```powershell
dotnet run --project hosts/MudAdmin.AppHost
```

### 2. 启动后端

```powershell
dotnet build MudAdmin.slnx
dotnet run --project hosts/MudAdmin.Api          # http://localhost:5000
dotnet run --project hosts/MudAdmin.JobWorker # Quartz 执行端
```

Api 与 JobWorker 的配置加载顺序一致（共享文件 → `appsettings.json` → 环境 → `appsettings.Install.json` → 环境变量），
但两者**不共享文件**：每个宿主只读自身内容根下的 `appsettings.Install.json`（同一份连接参数的分发快照），或由部署注入同名环境变量。
单机模式安装完成后 Api 会自动热加载连接配置，JobWorker 仍需重启。

**JobWorker 部署要点**：JobWorker 没有 `/install` 入口，不需要执行安装。连接参数来自 Api 安装向导的产物，部署时任选其一：

- **本地发布调试**：把 Api 目录下的 `appsettings.Install.json` 复制到 JobWorker 目录（两宿主各持一份快照），以 `DOTNET_ENVIRONMENT=Local` 启动；本地覆盖文件提供开发加密口令与 `Scheduling:UseAdoStore=true`。
- **Aspire 开发编排**：由 AppHost 的 `WithReference` 同时向 Api 和 JobWorker 注入连接环境变量，无需复制文件。
- **生产 / 集群**：由容器编排或密钥管理注入 `FreeSql__ConnectionString` / `Redis__Configuration`，禁止跨进程文件共享。

JobWorker 不签发令牌，不需要 `Jwt:IssuerSigningKey`（`SecretGovernance` 传 `requireJwt=false`）；但共享配置全局开启了字段加密，两宿主都必须提供 `Encryption:Password`（本地用开发口令，生产由 `Encryption__Password` 注入），否则启动自检拒绝启动。

### 3. 首次安装向导

浏览器打开 <http://localhost:5000/install>：

1. 预检数据库与缓存连通性；
2. 填写数据库 / 向量存储 / Redis / 管理员账号（向量存储可选 BuiltIn / PgVector / Qdrant，PgVector 只检测目标库扩展、不代为安装）；
3. 自动建表、写入种子数据（核心 `InstallSeedData` + 各模块 `IInstallSeedContributor`）；
4. 落盘 `appsettings.Install.json`，Api 热加载后数据库与缓存连接生效；向量存储为启动期快照，需重启 Api 与 JobWorker 后生效。

管理端另有 `POST /system/module-seed/sync` 用于运行期缺补种子，页面 `system/module-seed`；演示数据只能经安装向导或 `POST /system/module-seed/demo-data` 写入。

### 4. 启动前端

在 `frontend/` workspace 根执行安装；三个应用使用独立命令和端口：

```powershell
pnpm install
pnpm dev:admin  # 管理端，http://localhost:5666
pnpm dev:biz    # 业务工作台，http://localhost:5667
pnpm dev:app    # 移动 H5，http://localhost:5668
```

三个应用可分别启动；开发环境均使用 `/dev-api` 前缀代理到 `http://127.0.0.1:5000`（APP 可用 `VITE_DEV_API_PROXY` 覆盖）。
生产 H5 基址分别为 `/admin/`、`/biz/`、`/m/`。

构建管理端、业务端和移动 H5：

```powershell
pnpm build:admin
pnpm build:biz
pnpm build:app:h5
```

原生构建必须先注入完整 HTTPS API 地址，产物输出到 `frontend/app/dist/app`：

```powershell
$env:VITE_API_BASE_URL = 'https://api.example.com'
pnpm build:app:native
pnpm cap:sync        # 同步到已有 Capacitor 原生工程
```

`build:app:native` 与 `cap:sync` 只完成资源构建和工程同步，不等同于真机安装、签名、权限或端到端验收。

---

## 测试与门禁

后端在 `backend/` 下执行。**一条命令跑全部门禁**：

```powershell
./tools/gate.ps1                    # 构建 + Arch/Contract/Unit/Demo/AiKnowledge/Workflow + 离线集成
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
# 离线集成测试（不连库 / Docker）
dotnet test tests/MudAdmin.IntegrationTests --filter "FullyQualifiedName~ApiCryptoMiddlewareTests|FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests|FullyQualifiedName~TranslationSqliteTests|FullyQualifiedName~JsonPipelineTests|FullyQualifiedName~PermissionFilterTests|FullyQualifiedName~PushSseTests|FullyQualifiedName~SseClientLifecycleTests|FullyQualifiedName~SseSessionConcurrencyTests|FullyQualifiedName~AuthenticationExtensionsTests|FullyQualifiedName~CurrentUserScopeMiddlewareTests|FullyQualifiedName~SensitivePipelineTests|FullyQualifiedName~RepeatSubmitMiddlewareTests|FullyQualifiedName~OperLogMiddlewareTests|FullyQualifiedName~WebPipelineTests|FullyQualifiedName~ObservabilityTests|FullyQualifiedName~OssS3EndpointTests|FullyQualifiedName~ForwardedHeadersTests|FullyQualifiedName~ClientIdCheckMiddlewareTests|FullyQualifiedName~AiToolCatalogTests"
```

- 全量 `MudAdmin.IntegrationTests` 需要 Docker；`TransactionScopeTests` 可用环境变量 `MUDADMIN_TEST_MYSQL` 指向本地库；RabbitMQ 相关用例在无 Docker 时自动跳过。
- 契约基线更新用 `./tools/contract-gate.ps1 -UpdateBaseline`，审查后再提交。
- 种子对账与冒烟：`tools/SeedDiff`（只读差异报告）、`tools/SeedSmoke`（一次性测试库验证幂等）；向量存储可用 `tools/AiVectorProviderSmoke` 做提供程序连通性冒烟。

前端在 `frontend/` workspace 根执行：

```powershell
pnpm check             # 边界 / 重复 / API 漂移 / 密钥检查
pnpm lint              # check + prettier + eslint + stylelint
pnpm format            # 自动修复
pnpm typecheck         # 递归检查所有子包
pnpm test:unit         # check + 门禁脚本测试 + 各包单元测试
pnpm gate              # 完整交付门禁：check/typecheck/lint/单测/三端构建/体积/产物
pnpm check:boundaries  # 仅共享包与 APP 依赖边界
```

---

## 配置治理

- **配置清单**：`backend/config.manifest.json` 登记全部配置叶子键与消费方，
  `ArchTests.ConfigManifestArchitectureTests` 双向校验（配置文件中未登记的键、登记了却不存在的键都会让测试变红）。
- **公共配置**：`backend/appsettings.Shared.json` 存放跨宿主公共键（`Outbox` / `Display` / `Observability` / `Mqtt` / `Scheduling:Broadcast`），宿主文件只放差异键。
- **启动自检**：`SecretGovernance`（密钥结构性校验）+ `ConfigConsistencyValidator`（跨键一致性，`Error` 拒绝启动、`Warning` 打印后继续），Api 与 JobWorker 同时执行。
- **密钥治理**：JWT 签发密钥、字段加密密码、接口解密私钥的生产值一律由部署注入；仓库仅保留本地开发示例密钥。
- **AI 向量存储**：`Ai:VectorStore:Provider` 支持 `BuiltIn`（默认，小规模零依赖兜底）/ `PgVector` / `Qdrant`；外部连接信息只由部署注入。
- **部署形态**：`Deployment:Profile` 表达 `Single` / `ApiOnly` / `Cluster`；`Cluster` 要求 AdoStore + Redis 实例注册 + RabbitMQ 广播三键齐备，否则拒绝启动。
- **JobWorker 配置**：JobWorker 不参与安装，只读取自身内容根下的 `appsettings.Install.json`（部署方分发的配置快照）或环境变量，不得配置 `Install:ConfigFile` 指向 Api 目录。共享配置全局开启字段加密，JobWorker 必须提供 `Encryption:Password`（本地开发口令 / 生产 `Encryption__Password`），但不需要 JWT 签名密钥。

---

## 文档

| 文档                                                                           | 说明                                                          |
| ------------------------------------------------------------------------------ | ------------------------------------------------------------- |
| [AGENTS.md](AGENTS.md)                                                         | 仓库地图与通用约定                                            |
| [backend/AGENTS.md](backend/AGENTS.md)                                         | 后端分层、CQRS、事务、模块范式（改动后端前必读）              |
| [docs/module-refactor-plan.md](docs/module-refactor-plan.md)                   | 模块范式 / 契约归位 / 代码生成（最高优先）                    |
| [docs/infrastructure-decomposition-plan.md](docs/infrastructure-decomposition-plan.md) | 基础设施拆分、模块可引用面与适配器边界                        |
| [docs/ai-maf-integration.md](docs/ai-maf-integration.md)                       | AI 能力：Microsoft Agent Framework / MCP / 会话 / 工具        |
| [docs/ai-knowledge-completion-plan.md](docs/ai-knowledge-completion-plan.md)   | AI 知识库收口：分块、混合检索、重排、召回评测与配额           |
| [docs/document-management-refactor-plan.md](docs/document-management-refactor-plan.md) | 文档中心 PRD 与架构设计                                       |
| [docs/resource-permission-unification-plan.md](docs/resource-permission-unification-plan.md) | 统一资源授权（文档 / 工作流 / 知识库）                        |
| [docs/workflow-module-remediation-plan.md](docs/workflow-module-remediation-plan.md) | 工作流模块治理：缺陷台账、引擎解构与内部门禁                  |
| [docs/dotnet10-migration-plan.md](docs/dotnet10-migration-plan.md)             | .NET 10 迁移总纲                                              |
| [docs/config-manifest.md](docs/config-manifest.md)                             | 配置清单说明                                                  |
| [docs/install-wizard-prd.md](docs/install-wizard-prd.md)                       | 首次安装向导 PRD                                              |
| [frontend/admin/README.md](frontend/admin/README.md)                           | 管理端说明与 workspace 使用约定                               |

---

## 开源致谢

本仓库是以下开源项目的重写 / 衍生实现，特此致谢：

| 层级         | 项目                                                                                    | 说明                                                        |
| ------------ | --------------------------------------------------------------------------------------- | ----------------------------------------------------------- |
| 后端源端     | [RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus)（6.x）                       | 本项目后端的 Java 源端，功能与接口对齐对象                  |
| 工作流引擎   | [warm-flow](https://gitee.com/dromara/warm-flow)                                        | 工作流模块的语义基准：办理语义、节点模型与设计器 HTTP 契约   |
| 前端上游     | [bell-plus](https://gitee.com/dapppp/bell-plus)（作者 [dap](https://gitee.com/dapppp)） | 管理端直接上游，单仓版 vben5.7 + antdv-next，MIT            |
| 前端原始上游 | [vue-vben-admin](https://github.com/vbenjs/vue-vben-admin)（Vben 5.7）                  | bell-plus 的上游，MIT                                       |
| OCR          | [PaddleOCR](https://github.com/PaddlePaddle/PaddleOCR)                                  | 文档文本抽取的图片识别能力来源                              |

- **工作流**：`modules/MudAdmin.Modules.Workflow` 自 .NET 侧自研移植 warm-flow 的办理语义与设计器契约
  （对应源端 `ruoyi-workflow` + warm-flow 2.1.1），运行态采用轻量令牌模型与显式办理链，覆盖通过 / 退回 / 驳回 / 撤销 / 拿回 / 任意跳转 / 转办 / 终止 /
  会签 / 票签 / 委派 / 加减签 / 互斥并行网关 / 超时自动审批；设计器按 warm-flow UI 的 HTTP 契约实现。
  详见 [docs/dotnet10-migration-plan.md](docs/dotnet10-migration-plan.md) §5.6。
- `frontend/admin/` 保留上游的 `LICENSE`（MIT，`Copyright (c) 2024-present, Vben`）与 `changelog.md`，
  详细改造记录见 [frontend/admin/changelog.md](frontend/admin/changelog.md)。
- 各上游项目的许可条款请以其仓库中的 `LICENSE` 为准；本仓库在此基础上所作的修改版权归本项目维护者。
- 本仓库自身以 **MIT** 许可发布（见 [LICENSE](LICENSE)）；上游版权与许可声明集中登记在 [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES)，品牌重命名说明见 [docs/rename-to-mudadmin-plan.md](docs/rename-to-mudadmin-plan.md)。

---

## 约定

- 注释、日志、用户可见错误文案统一使用中文；日志一律走 `[LoggerMessage]` 源生成。
- 包版本只写在 `backend/Directory.Packages.props`（CPM），csproj 使用无版本 `<PackageReference>`。
- 前端新增/升级依赖在 `frontend/` 根使用 `pnpm add -w`，版本写入 `frontend/pnpm-workspace.yaml` 的 `catalog:`；锁文件被仓库忽略。
- 前端请求统一由 `frontend/packages/core/src/runtime/http.ts` 创建（alova + axios adapter，含 JWT、接口解密、401 处理）；管理端从 `@/runtime` 使用 `runtime.http`，接口模块放在各端 `src/api/`。
- 访问令牌由 `@mud/core` 的 `RuntimeSession` 按端 namespace 隔离；管理端和业务端当前不做前端 refreshToken 续期，APP 由 `frontend/app/src/session/controller.ts` 管理一次性轮换。SSE 令牌通过 `Authorization` 请求头传递，不进 URL。
- 三端 clientId 分别为 `mud-admin-2026`、`mud-biz-2026`、`mud-app-2026`；平台级错误码的行为映射只在 `@mud/core` 的 `createPlatformErrorHandler` 中维护。
- 业务代码禁止 `DateTime.Now` / `DateTimeOffset.Now`，统一注入 `TimeProvider`；持久化基准为 UTC，日历日期用 `[CalendarDate]` 保持浮空。
- 仓库没有 CI 配置，本地门禁是唯一把关：交付前后端跑全部门禁套件，前端跑 `lint` + `typecheck` + `test:unit`。
