# MudAdmin.Net

**简体中文** | [English](README_EN.md)

Java [RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus) 6.x 的 **.NET 10/11 + Vue 3** 重写版本。

后端为 **DDD + CQRS（Mediator）+ FreeSql** 分层架构，前端是以 `frontend/` 为根的 **pnpm workspace**：管理端由 **bell-plus / Vben 5.7** 演进而来，另有业务工作台与 Vant + Capacitor 移动端，十二个共享包统一请求、会话、存储、UI、AI、文档与工程化能力。项目以 **.NET 全量承载**，不保留 Java 双栈或分流网关。

> 动手改代码前读 [AGENTS.md](AGENTS.md)（硬约束、命令与阅读路由）；后端分层 / CQRS / 事务细节见 [backend/AGENTS.md](backend/AGENTS.md)，前端见 [frontend/README.md](frontend/README.md)。

---

## 能力总览

![系统功能架构：一套底座，三端交付](images/system-functional-architecture.png)

整体架构分五层：**交付入口**（管理端 / 业务工作台 / 移动端，共享 12 个 `@mud/*` 包）、**AI 能力**与**业务应用**（业务模块按需启用）、**平台服务**与**基础底座**（基础能力必装），并贯穿统一身份、统一权限、统一消息与统一审计。

| 能力域             | 关键实现                                                                                                                                                                                                                                                                                                              |
| ------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 安装与初始化       | 首次启动引导：环境预检（数据库 / Redis / 向量存储）→ 建库 → CodeFirst 建表 → 核心与模块种子 → 管理员 → 部署配置落盘 → 校验；安装令牌 + 本机免令牌，报告与日志脱敏下载；单机模式安装后 Api 热加载连接配置，向量存储为启动期快照需重启                                                                                  |
| 模块种子与演示数据 | 菜单 / 字典 / 参数以 C# 种子为唯一来源，模块经 `IInstallSeedContributor` 声明并自报 ID 段；安装与启动共用同一补种实现，只补缺不覆盖、不删数据；管理端可查看模块同步登记并手工触发；演示数据仅在安装向导勾选或显式请求时写入，运行期永不复活已删除的演示数据                                                           |
| 认证与会话         | JWT + Redis 会话双重校验、refresh 单次轮换、BCrypt（兼容 hutool `$2a$`）、clientid / 域名 / 客户端版本校验；跨端入口票据 60 秒一次性、原子消费；图形验证码与短信 / 邮件验证码；社交登录绑定与解绑；401 仅在会话失效或服务端拒绝时清理，网络与 5xx 保留                                                                |
| 组织与权限         | 用户 / 角色 / 部门 / 岗位 / 菜单（管理端 / 业务端 · APP 分域，含 i18n 键）/ 客户端 / 字典 / 参数 / 角色成员；六种数据权限范围叠加、乐观锁、角色成员批量分配、用户与配置导入导出                                                                                                                                       |
| 统一资源授权       | `sys_resource_grant` 单表承载文档、工作流发起范围、AI 知识库的行级授权，加法授权叠加数据范围；资源访问描述符由服务端统一下发，前端复用同一授权编辑器                                                                                                                                                                  |
| 安全与合规         | 敏感词规则（只停用不删除、集群 5 秒内生效、脱敏预览与豁免）；字段级 AES / SM4 / RSA / SM2 加密与接口级请求解密；请求限流；登录与操作日志全量留痕                                                                                                                                                                      |
| 国际化             | 菜单 `i18n_key` + 三端 vue-i18n 语言包；服务端 `Messages.resx` 与语言协商（`Content-Language` → `Accept-Language` → `?lang=`）；响应 `[Translation]` 字段按类型键批量回填（字典 / 用户名 / 昵称 / 部门 / OSS 地址），失败保留原值                                                                                     |
| 监控运维           | 服务器 / 缓存 / 在线用户 / 登录日志 / 操作日志 / 调度任务 / 调度日志                                                                                                                                                                                                                                                  |
| 任务调度           | Quartz 多执行端（Api 管理端 + JobWorker / AiWorker 双执行端 + 合并执行端）、AdoJobStore（`QRTZ_` / `QRTZ_AI_` 两套物理隔离表）、RabbitMQ 跨实例广播、实例心跳、指数退避重试、MapReduce                                                                                                                                |
| 消息与推送         | SSE 长连接 + Redis Pub/Sub 跨节点广播、登录欢迎推送、多标签页并存、心跳复验；`kicked` 只停本页推送、`revoked` 才登出；站内消息盒按分类分页、单条 / 批量已读幂等；公告落库后经同一通道推送                                                                                                                             |
| 工作流             | [warm-flow](https://gitee.com/dromara/warm-flow) 办理语义与设计器契约移植（.NET 原生令牌模型）：分类 / 定义 / 设计器 / 在线表单 / SpEL / 办理 / 委托 / 事件等待 / 抄送 / 连接器 / 触发器 / Webhook / 打印模板 / 运行监控                                                                                              |
| AI 对话            | Microsoft Agent Framework（Agent + Workflows）+ MCP 双向：服务端经 Streamable HTTP 暴露工具（会话与鉴权），客户端支持外部 MCP 服务注册、探测与工具来源（stdio / SSE / Streamable HTTP）；多模型注册、智能体版本、提示词中心、工具授权、文件型技能包（版本与引用影响面）、会话历史、多模态附件（同意与撤回）、用量配额 |
| AI 长期记忆        | 用户长期记忆按用户隔离读写，支持偏好 / 事实 / 任务 / 短期 / 指正类型，类型与关键词检索、配额、启停与批量清理；过期状态由 `TimeProvider` 派生                                                                                                                                                                          |
| AI 知识库          | RAG 全链路：多格式文档导入与文本抽取（含 OCR）、多策略分块、向量 + 关键词混合召回、加权 / RRF 融合、可选重排、引用回溯；知识库与文档行级授权、配额；跨库运维（处理队列、向量删除死信、批量重索引、运行期诊断）                                                                                                        |
| 文档中心           | 列表 / 卡片视图、分类 / 标签、收藏 / 最近、回收站、分享与匿名公开访问（分享码与提取码走请求体）、访问日志 / 统计报表、文档级授权、Office 与 PDF 预览、AI 生成文档（用户显式触发）                                                                                                                                     |
| 业务应用与入口     | 业务应用目录与「我的应用」、管理端 / 业务端 · APP 菜单域、发布 / 下架生命周期、移动端入口按授权裁剪                                                                                                                                                                                                                   |
| 单据编号           | 模板 DSL + 数据库原子取号 + 服务端预览 / 显式重置；在线表单、业务模块与代码生成共用                                                                                                                                                                                                                                   |
| 代码生成           | 表结构导入 → 按模块范式生成实体 / DTO / 命令与查询 / 仓储与映射 / 控制器代码，产物可编译                                                                                                                                                                                                                              |
| 对象存储与文档处理 | 本地磁盘兜底 + S3 兼容、多配置源与私有桶预签名下载；NPOI 导入导出、PDFsharp-MigraDoc PDF、打印渲染、PdfPig 文本抽取、PaddleOCR 图片识别                                                                                                                                                                               |
| 数据一致性与事件   | DDD 聚合 + CQRS（Mediator）事务管道、聚合事件、领域事件 Outbox（提交前入队）+ Inbox 去重；跨进程集成事件经 `IIntegrationEventTransport` 扩展                                                                                                                                                                          |
| 外部集成           | MQTT 客户端（MQTTnet 5）、IP 归属地离线库（IP2Region xdb）、短信 / 邮件发送，供验证码与业务通知复用                                                                                                                                                                                                                   |
| 可观测与部署       | OpenTelemetry（AspNetCore / HTTP / Runtime）+ Serilog + `TraceId` 富化；`Single` / `ApiOnly` / `Cluster` 三形态（Cluster 三键齐备才放行），Aspire AppHost 本地编排 Api、执行端与 MySQL / Redis / RabbitMQ 依赖                                                                                                        |
| 三端前端           | 管理端（bell-plus / Vben 5.7）、业务工作台、Vant + Capacitor 移动端；十二个共享包统一请求 / SSE / 会话 / 存储 / UI / 工作流 / AI / 文档与 Markdown 能力                                                                                                                                                               |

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

|                          AI 对话                           |                         AI 模型                          |                           AI 模型编辑                            |
| :--------------------------------------------------------: | :------------------------------------------------------: | :--------------------------------------------------------------: |
| <img src="images/assistant.png" alt="AI 对话" width="300"> | <img src="images/aimodel.png" alt="AI 模型" width="300"> | <img src="images/aimodeledit.png" alt="AI 模型编辑" width="300"> |

### AI 智能体与工具

|                           AI 智能体                            |                             智能体对话                              |
| :------------------------------------------------------------: | :-----------------------------------------------------------------: |
| <img src="images/ai-agentpng.png" alt="AI 智能体" width="300"> | <img src="images/assistant_agent.png" alt="智能体对话" width="300"> |

|                          AI 工具授权                          |                          用量分析                          |
| :-----------------------------------------------------------: | :--------------------------------------------------------: |
| <img src="images/ai-tools.png" alt="AI 工具授权" width="300"> | <img src="images/ai-usage.png" alt="用量分析" width="300"> |

### AI 知识库

|                            AI 知识库                            |                                知识库文档                                 |                                    文档分段查看                                     |
| :-------------------------------------------------------------: | :-----------------------------------------------------------------------: | :---------------------------------------------------------------------------------: |
| <img src="images/ai-knowledge.png" alt="AI 知识库" width="300"> | <img src="images/ai-knowledge-document.png" alt="知识库文档" width="300"> | <img src="images/ai-knowledge-document-section.png" alt="文档分段查看" width="300"> |

|                                   文档与索引                                    |
| :-----------------------------------------------------------------------------: |
| <img src="images/ai-knowledge-document-index.png" alt="文档与索引" width="300"> |

### 文档中心

|                          文档列表                           |                              文档预览                               |
| :---------------------------------------------------------: | :-----------------------------------------------------------------: |
| <img src="images/documents.png" alt="文档列表" width="300"> | <img src="images/documents_preview.png" alt="文档预览" width="300"> |

---

## 技术栈

### 后端

| 领域          | 选型                                                                                                                                  |
| ------------- | ------------------------------------------------------------------------------------------------------------------------------------- |
| 语言 / 运行时 | C# / .NET 10/11（解决方案多目标 `net10.0;net11.0`）                                                                                   |
| ORM           | FreeSql 3.5.312（MySQL / PostgreSQL / SQL Server / Oracle / SQLite，显式实体映射，CodeFirst 自动同步表结构）                          |
| CQRS / 事件   | Mediator 3.0.2（源生成器自动发现 Handler）                                                                                            |
| 缓存 / 分布式 | Redis（SE.Redis 3.4.35）+ HybridCache 10.11.1（net11：11.0.1）+ DistributedLock.Redis 1.1.1                                           |
| 认证          | JWT + Redis 会话 + BCrypt.Net-Next 4.2.1 + BouncyCastle 2.7.0（国密）                                                                 |
| 调度          | Quartz.NET 4.7.3（net10）/ 4.8.1（net11）                                                                                             |
| 消息          | 自研 Outbox / Inbox + RabbitMQ.Client 7.2.2（调度跨实例广播 / 集成事件扩展点）                                                        |
| 推送          | SSE + Redis Pub/Sub                                                                                                                   |
| 校验          | FluentValidation 12.2.0（用例级管道）                                                                                                 |
| 存储          | AWSSDK.S3 4.1.0.1（本地磁盘兜底）                                                                                                     |
| 文档 / OCR    | NPOI 2.8.1 / PDFsharp-MigraDoc 6.2.4 / PdfPig 0.1.16 / SimdPaddleOCR 3.0.0 / SkiaSharp 3.119.4                                        |
| AI / MCP      | Microsoft.Agents.AI 1.28.0 + Microsoft.Extensions.AI 10.11.1（net11：11.0.1）+ MCP C# SDK 2.4.0 + OpenAI SDK 2.15.0                   |
| 向量 / 重排   | BuiltIn 进程内余弦 / PostgreSQL pgvector（Npgsql 5.0.18）/ Qdrant；Microsoft.ML.Tokenizers 3.0.0（OCR 走纯 C# 内核，无 ONNX Runtime） |
| 集成          | MQTTnet 5.2.0.1603 / IP2Region.Net 3.0.2 / AlibabaCloud.OpenApiUtil 1.1.4                                                             |
| 日志 / 可观测 | Serilog 4.4.1 + OpenTelemetry 1.21.0                                                                                                  |
| API 文档      | Microsoft.AspNetCore.OpenApi 10.0.15 + Scalar 3.0.0                                                                                   |
| 测试          | xunit 2.9.3 + Testcontainers 4.17.0 + NetArchTest 1.3.2 + NSubstitute 6.2.0 + Respawn 7.0.0                                           |
| 开发编排      | Aspire 13.6.5                                                                                                                         |

### 前端

前端 workspace 包含三个应用与十二个共享包：

- `@mud/admin-web`：管理端，基于 [bell-plus](https://gitee.com/dapppp/bell-plus) 演进，面向系统管理员。
- `@mud/biz-web`：业务工作台，复用 PC 共享 UI、工作流、AI 与文档能力。
- `@mud/mobile-app`：移动端，使用 Vant + Capacitor，同时构建 H5 与原生资源。
- `@mud/contracts`、`@mud/core`、`@mud/foundation`、`@mud/stores`、`@mud/styles`、`@mud/ui`、`@mud/shell`、`@mud/workflow`、`@mud/ai`、`@mud/documents`、`@mud/markdown`、`@mud/selectors`：契约、HTTP/SSE/会话、加密与 i18n 数据、状态、样式、UI、布局、工作流、AI 视图与逻辑、文档 API/预览/分享、Markdown 渲染管线、通用选择器逻辑。逐包职责见 [frontend/README.md](frontend/README.md) §共享包。

bell-plus 本身基于 [Vben 5.7](https://github.com/vbenjs/vue-vben-admin) 重构为单仓，许可证 MIT。详见 [frontend/admin/README.md](frontend/admin/README.md) 的「上游与致谢」。

| 领域          | 选型                                                                                                 |
| ------------- | ---------------------------------------------------------------------------------------------------- |
| 框架          | Vue 3.5.46 + Vue Router 5.5.1 + Pinia 4.1.0（PC）；移动端使用 vue-router                             |
| 构建          | Vite 8.3.8（rolldown）+ TypeScript 6.0.3                                                             |
| PC 组件库     | antdv-next 1.8.2 + @antdv-next/icons 1.1.2                                                           |
| 移动组件库    | Vant 4.10.2 + Capacitor 8.6.3                                                                        |
| 样式          | Tailwind CSS 4.3.3（CSS-first `@theme`）+ Sass 1.108.2                                               |
| 请求          | 共享 `@mud/core` runtime：alova 3.5.3 + axios 1.19.0 adapter                                         |
| PC 表格       | vxe-table 4.20.9 + vxe-pc-ui 4.16.25                                                                 |
| 表单设计      | form-create-antd-designer-next 3.5.5 + @form-create/antdv-next 3.3.6                                 |
| 图表 / 编辑器 | echarts 6.1.0 / @tiptap 3.30.1                                                                       |
| 文档预览      | @vue-office/docx 1.6.3 / @vue-office/excel 1.7.14 / @vue-office/pdf 2.0.10 / @file-viewer/pptx 3.3.7 |
| 国际化        | vue-i18n 11.4.23                                                                                     |
| 测试          | Vitest 5.1.1（happy-dom 21.0.4）+ @vue/test-utils 2.6.0                                              |
| 包管理        | pnpm 12.21.0（`frontend/` workspace 根，锁文件不入库）                                               |

---

## 仓库结构

```
mudadmin/
├── backend/                            # .NET 解决方案 MudAdmin.slnx（41 个项目）
│   ├── framework/                      # 共享框架与适配器（16 个项目）
│   │   ├── MudAdmin.SharedKernel/         # 领域原语、R<T>/PageResult、标记特性、Options（零 Web/ORM 依赖）
│   │   ├── MudAdmin.Api.Contracts/        # 跨模块契约：DTO / 端口 / 集成事件 / 调度抽象
│   │   ├── MudAdmin.Domain/               # 系统域聚合（System / Tool / Shared）
│   │   ├── MudAdmin.Application/          # 用例：Command / Query / Handler / 管道 Behaviors
│   │   ├── MudAdmin.Infrastructure.Abstractions/ # 模块可引用的抽象（映射 SPI / 作业基类 / 安装种子）
│   │   ├── MudAdmin.Hosting/              # 宿主共享内核：配置 / 上下文 / 权限 / 推送 / 序列化 / 可观测
│   │   ├── MudAdmin.Documents/            # 文档能力：Excel / PDF / 打印 / 文本抽取 / OCR
│   │   ├── MudAdmin.Persistence.FreeSql/  # FreeSql 持久化、Outbox / Inbox、读模型、统一资源授权
│   │   ├── MudAdmin.Caching.Redis/        # Redis 缓存、会话与消息总线
│   │   ├── MudAdmin.Identity/             # 登录、令牌、密钥治理、社交登录
│   │   ├── MudAdmin.Platform/             # 平台集成：通知 / MQTT / 加密 / IP 归属地 / 健康检查
│   │   ├── MudAdmin.Platform.Scheduling/  # 调度适配：Quartz 组合 / 执行 / 广播 / 健康检查
│   │   ├── MudAdmin.Platform.Storage/     # 对象存储适配：本地磁盘 + S3 兼容
│   │   ├── MudAdmin.AI/                   # Microsoft Agent Framework + M.E.AI + MCP + 重排
│   │   ├── MudAdmin.Seeding/              # 种子引擎：声明 / 校验 / 落库 / 补种 / 演示数据
│   │   └── MudAdmin.Install/              # 安装向导：向导 / 探针 / 配置写 / 状态 / 热加载
│   ├── modules/                        # 纵向切片：每模块固定 Api / Core / Jobs 三段（12 个项目）
│   │   ├── Demo/                          # 模块样板（新增模块照此范式）
│   │   ├── Workflow/                      # 工作流（warm-flow 移植）
│   │   ├── DocumentLibrary/               # 文档中心
│   │   └── AIKnowledge/                   # AI 知识库与 RAG 检索
│   ├── hosts/                          # 5 个宿主
│   │   ├── MudAdmin.Api/                  # 薄宿主：控制器 + 过滤器 + 中间件 + JSON 管线 + 组合根
│   │   ├── MudAdmin.JobWorker/            # Quartz 执行宿主（mudadmin / QRTZ_）
│   │   ├── MudAdmin.AIWorker/             # AI 索引执行宿主（mudadmin-ai / QRTZ_AI_）
│   │   ├── MudAdmin.Worker/               # 合并执行端：单进程承载全部调度切片
│   │   └── MudAdmin.AppHost/              # Aspire 开发编排（MySQL / Redis / RabbitMQ + 三个宿主）
│   ├── tests/                          # 8 个测试项目：Arch / Contract / Unit / Integration + 4 个模块测试
│   ├── tools/                          # gate.ps1 / contract-gate.ps1 / coverage-* + SeedDiff / SeedSmoke / GenCompileSmoke / AiVectorProviderSmoke
│   ├── appsettings.Shared.json         # 跨宿主公共配置
│   ├── appsettings.Shared.Development.json # 开发覆盖（发布产物不携带）
│   └── config.manifest.json            # 配置清单（键级登记 + level 分级）
├── frontend/                           # pnpm workspace 根，根脚本与 catalog 所在目录
│   ├── admin/                          # 管理端 @mud/admin-web（bell-plus / Vben 5.7 演进）
│   ├── home/                           # 业务工作台 @mud/biz-web
│   ├── app/                            # 移动端 @mud/mobile-app（Vant + Capacitor）
│   ├── packages/                       # contracts core foundation stores styles ui shell workflow ai documents markdown selectors
│   ├── internal/                       # workspace 内部 ESLint / Stylelint / TypeScript / Vite 配置
│   └── scripts/                        # 门禁脚本 + deploy/（Dockerfile / nginx.conf）
├── db/quartz/                          # Quartz 五方言建表脚本（mysql / oracle / postgres / sqlite / sqlserver）
├── docs/                               # 需求说明 01~06（按能力域，附录含原过程方案要点）+ blueprint / contracts
├── images/                             # README 截图
└── .github/workflows/                  # backend-gate / frontend-gate / nightly / docker-images
```

后端分层依赖方向与程序集边界由 `backend/tests/MudAdmin.ArchTests` 强制守护，违规即测试失败；完整依赖图与「每个程序集禁止什么」见 [backend/README.md](backend/README.md) §解决方案结构。一句话版本：**模块只允许引用 `SharedKernel` / `Api.Contracts` / `Infrastructure.Abstractions`**，禁止直接引用适配器、组合根或其他模块；模块间通信只走 Contracts 集成事件。

---

## 环境要求

| 依赖           | 版本                                                                                        | 必需 |
| -------------- | ------------------------------------------------------------------------------------------- | ---- |
| .NET SDK       | .NET 10（多目标 `net10.0;net11.0`，构建 `net11.0` 需 .NET 11 SDK）                          | 必需 |
| Node.js        | `^22.18.0 \|\| ^24.0.0`                                                                     | 必需 |
| pnpm           | `>= 11`（仓库锁定 `pnpm@12.21.0`）                                                          | 必需 |
| 数据库         | MySQL 8.x / PostgreSQL / SQL Server / Oracle / SQLite 任选其一（Aspire 编排使用 MySQL 8.4） | 必需 |
| Redis          | 7.x（Aspire 编排使用 7.4）                                                                  | 必需 |
| Docker Desktop | 可选（Aspire 一键拉起依赖 / 全量集成测试 / 本地镜像构建）                                   | 可选 |
| RabbitMQ       | 可选（调度跨实例广播）                                                                      | 可选 |
| pgvector       | 可选（AI 知识库外部向量存储；默认 BuiltIn，也可选 Qdrant）                                  | 可选 |

> **数据库与缓存连接不预置**。首次启动进入安装向导（`/install`），按所选方言（MySQL / PostgreSQL / SQL Server / Oracle / SQLite）探测连通性并写入 Api 内容根下的 `appsettings.Install.json`；也可由环境变量 `FreeSql__ConnectionString` / `Redis__Configuration` 托管。
> JobWorker / AiWorker 不参与安装、也没有安装入口：只读取**自身内容根下**的同名文件（安装产出的配置快照，由部署方分发），或由编排注入的环境变量，不会反向读取 Api 的私有文件。详见「快速开始」与 [backend/README.md](backend/README.md) 的执行端部署说明。
> 业务表结构由 FreeSql CodeFirst（`UseAutoSyncStructure(true)`）按显式实体映射自动同步，仓库 `db/` 下**只有** Quartz 建表脚本，没有业务建表脚本。

---

## 快速开始

### 1. 一键拉起依赖（推荐，需 Docker）

在 `backend/` 下执行，Aspire 会启动 MySQL 8.4 / Redis 7.4 / RabbitMQ 4.1，并编排 Api、JobWorker 与 AiWorker：

```powershell
dotnet run --project hosts/MudAdmin.AppHost
```

### 2. 启动后端

```powershell
dotnet build MudAdmin.slnx
dotnet run --project hosts/MudAdmin.Api          # http://localhost:5000
dotnet run --project hosts/MudAdmin.JobWorker    # Quartz 执行端（系统 / 业务任务）
dotnet run --project hosts/MudAdmin.AIWorker     # AI 知识库索引执行端
dotnet run --project hosts/MudAdmin.Worker       # 合并执行端（单进程承载全部切片）
```

四个宿主的配置加载顺序一致（共享基线 → 共享环境覆盖 → 宿主基线 → 宿主环境覆盖 → 安装文件 → 环境变量），但各宿主**不共享文件**：每个宿主只读自身内容根下的 `appsettings.Install.json`（同一份连接参数的分发快照），或由部署注入同名环境变量。单机模式安装完成后 Api 会自动热加载连接配置，执行端仍需重启。

**执行端（JobWorker / AiWorker / Worker）部署要点**：三者都没有 `/install` 入口，不需要执行安装。连接参数来自 Api 安装向导的产物，部署时任选其一：

- **本地发布调试**：把 Api 目录下的 `appsettings.Install.json` 复制到执行端目录（各持一份快照），以 `DOTNET_ENVIRONMENT=Development`（或等价的 `Local`）启动；`run.workers.ps1`（`run.workers.bat`）可自动完成拷贝并交互选择集成 / 分开形态启动。跨宿主开发覆盖（开发加密口令、`Scheduling:UseAdoStore=true`、`Oss:RootPath`）由仓库自带的 `appsettings.Shared.Development.json` 提供，`appsettings.Local.json` 已移除。
- **Aspire 开发编排**：由 AppHost 的 `WithReference` 同时向各宿主注入连接环境变量，无需复制文件。
- **生产 / 集群**：由容器编排或密钥管理注入 `FreeSql__ConnectionString` / `Redis__Configuration`，禁止跨进程文件共享。

两个独立执行端使用互不相同且与建表脚本一致的 `Scheduling:SchedulerName` / `TablePrefix`（JobWorker = `mudadmin` / `QRTZ_`，AiWorker = `mudadmin-ai` / `QRTZ_AI_`）；AiWorker 额外需要与 Api / JobWorker 相同的 `Oss:RootPath` 绝对路径（知识索引读原文件）。任务清单只写在 `appsettings.Shared.json` 的 `SchedulingSlices:{Job|Ai}:Jobs`，宿主只声明执行哪个切片，切片缺失或为空拒绝启动。

执行端不签发令牌，不需要 `Jwt:IssuerSigningKey`；但共享配置全局开启了字段加密，各宿主都必须提供 `Encryption:Password`（本地用开发口令，生产由 `Encryption__Password` 注入），否则启动自检拒绝启动。

### 3. 首次安装向导

浏览器打开 <http://localhost:5000/install>：

1. 预检数据库与缓存连通性；
2. 填写数据库 / 向量存储 / Redis / 管理员账号（向量存储可选 BuiltIn / PgVector / Qdrant，PgVector 只检测目标库扩展、不代为安装）；
3. 自动建表、写入种子数据（核心 `InstallSeedData` + 各模块 `IInstallSeedContributor`）；
4. 落盘 `appsettings.Install.json`，Api 热加载后数据库与缓存连接生效；向量存储为启动期快照，需重启 Api 与执行端后生效。

管理端另有 `POST /system/module-seed/sync` 用于运行期缺补种子（页面 `system/module-seed`）；演示数据只能经安装向导或 `POST /system/module-seed/demo-data` 写入。

### 4. 启动前端

在 `frontend/` workspace 根执行安装；三个应用使用独立命令和端口：

```powershell
pnpm install
pnpm dev:admin  # 管理端，http://localhost:5666
pnpm dev:biz    # 业务工作台，http://localhost:5667
pnpm dev:app    # 移动 H5，http://localhost:5668
```

三个应用可分别启动；开发环境均使用 `/dev-api` 前缀代理到 `http://127.0.0.1:5000`（APP 可用 `VITE_DEV_API_PROXY` 覆盖）。生产 H5 基址分别为 `/admin/`、`/biz/`、`/m/`。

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

### 后端

在 `backend/` 下执行。**一条命令跑全部门禁**（`Fast` 档位 = 构建 + 全部测试工程 + `Category=Component` 离线集成）：

```powershell
./tools/gate.ps1                  # Fast：交付前必过
./tools/gate.ps1 -Coverage        # Fast + 覆盖率阈值校验（棘轮，见 tools/coverage-thresholds.json）
./tools/gate.ps1 -Profile Full    # 发布前：+ Category=E2E + 覆盖率 + 代码生成冒烟
./tools/gate.ps1 -Profile Nightly # 全量 + 性能用例（双 TFM）
./tools/gate.ps1 -IncludeSeedSmoke            # 追加种子幂等冒烟（需一次性测试库）
./tools/gate.ps1 -NoCoverage -SkipIntegration # 仅排障
```

测试工程由脚本扫描 `tests/**/*.csproj` 自动发现，新增测试工程必然被执行，不在文档里维护清单。只跑单个套件时：

```powershell
dotnet test tests/MudAdmin.ArchTests          # 分层 / 依赖 / 配置清单 / 事务 / 命名门禁
dotnet test tests/MudAdmin.ContractTests      # OpenAPI schema diff + 黄金报文 + 权限目录基线
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
```

- 全量 `MudAdmin.IntegrationTests` 需要 Docker；`TransactionScopeTests` 可用环境变量 `MUDADMIN_TEST_MYSQL` 指向本地库；RabbitMQ 相关用例在无 Docker 时自动跳过（跳过计入报告，不冒充通过）。
- 契约基线更新用 `./tools/contract-gate.ps1 -UpdateBaseline`，审查后再提交。
- 种子对账与冒烟：`tools/SeedDiff`（只读差异报告）、`tools/SeedSmoke`（一次性测试库验证幂等）；向量存储可用 `tools/AiVectorProviderSmoke` 做提供程序连通性冒烟。

### 前端

在 `frontend/` workspace 根执行：

```powershell
pnpm check             # 边界 / 重复 / API 漂移 / 权限 / 密钥 / i18n / i18n 命名空间
pnpm lint              # check + prettier + eslint + stylelint
pnpm format            # 自动修复
pnpm typecheck         # 递归检查所有子包
pnpm test:unit         # check + 门禁脚本自测 + 各包单元测试
pnpm gate              # 完整交付门禁：check / typecheck / lint / 单测 / 三端构建 / 体积 / 产物
pnpm check:boundaries  # 仅共享包与 APP 依赖边界
pnpm check:size        # 产物体积预算
pnpm check:artifacts   # 构建产物完整性
```

### CI

`.github/workflows/` 与本地门禁等价：

| 工作流          | 触发                                           | 内容                                                                                          |
| --------------- | ---------------------------------------------- | --------------------------------------------------------------------------------------------- |
| `backend-gate`  | push / PR（`backend/**`、`docs/contracts/**`） | `gate.ps1` Fast 档位                                                                          |
| `frontend-gate` | push / PR（`frontend/**`、契约基线）+ 每周定时 | `lint && typecheck && test:unit`；定时追加 `pnpm gate`                                        |
| `nightly`       | 每日定时 / 手动                                | `gate.ps1 -Profile Nightly`（Redis 由 service 提供，MySQL / RabbitMQ 由 Testcontainers 拉起） |
| `docker-images` | `v*` 标签 / 手动                               | 构建 Api、JobWorker 与前端 nginx 静态站镜像（可选推送 GHCR）                                  |

---

## 部署

| 形态     | 说明                                                                                                                                                                                                                                                                                                                                       |
| -------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| 本地发布 | `backend/publish.ps1`（`publish.bat` 为单行启动器，兼容 `/开关` 与 `-开关` 两种写法）发布 Api，`run.ps1`（`run.bat`）启动 Api；`run.workers.ps1`（`run.workers.bat`）交互选择执行端形态（集成 `mergedworker` 或分开 `jobworker` + `aiworker`）并启动，启动前自动把 `appsettings.Install.json` 与 `install-state.json` 拷贝到执行端运行目录 |
| 容器     | `backend/hosts/MudAdmin.Api/Dockerfile`、`backend/hosts/MudAdmin.JobWorker/Dockerfile`（SDK 发布 → aspnet 运行时）；前端静态站见 `frontend/scripts/deploy/Dockerfile` + `nginx.conf`                                                                                                                                                       |
| 编排     | `Deployment:Profile` 决定形态：`Single`（单机全功能）/ `ApiOnly`（无执行端）/ `Cluster`（AdoStore + Redis 实例注册 + RabbitMQ 广播三键齐备，否则拒绝启动）                                                                                                                                                                                 |

密钥只走部署注入：`Jwt__IssuerSigningKey`（≥32 字节）、`Encryption__Password`、`ApiDecrypt__PrivateKey`；仓库内不含可用密钥，也不存在「关掉校验」的开关。运维细则见 [docs/系统部署运维手册-v1.0.md](docs/系统部署运维手册-v1.0.md)。

---

## 配置治理

- **配置清单**：`backend/config.manifest.json` 登记全部配置叶子键与消费方，并按 `level: decision|wiring` 分级（`wiring` 条目写明「禁止修改」），`ArchTests.ConfigManifestArchitectureTests` 双向校验（未登记的键、登记了却不存在的键、缺 `level` 都会让测试变红）。
- **公共配置**：`backend/appsettings.Shared.json` 存放跨宿主公共键（`Outbox` / `Display` / `Observability` / `Mqtt` / `Retention` / `Outbound` / `Oss` / `Scheduling` 公共项 / `SchedulingSlices`），宿主文件只放差异键；开发覆盖单独放 `appsettings.Shared.Development.json`（发布产物不携带）。
- **加载顺序**：共享基线 → `appsettings.Shared.{Env}.json` → 宿主 `appsettings.json` → 宿主 `appsettings.{Env}.json` → `appsettings.Install.json` → 环境变量。
- **启动自检**：`ConfigConsistencyValidator`（跨键一致性，`Error` 拒绝启动、`Warning` 打印后继续）+ `SchedulingOptionsValidator` / `RetentionOptionsValidator` / `OutboundPolicyOptionsValidator`（单节自洽，`ValidateOnStart` 拒绝启动），四个宿主同时执行。
- **出站策略**：`Outbound` 三态 `Disabled` / `PublicOnly` / `AllowList` 统一由 `OutboundPolicyGuard` 判定（工作流连接器、表单远程数据源、AI 远程文件解析共用）；白名单只在 `AllowList` 下允许非空，`*.example.com` 只匹配子域、裸域精确匹配。
- **密钥治理**：JWT 签发密钥、字段加密密码、接口解密私钥的生产值一律由部署注入；仓库仅保留本地开发示例密钥。
- **AI 向量存储**：`Ai:VectorStore:Provider` 支持 `BuiltIn`（默认，小规模零依赖兜底）/ `PgVector` / `Qdrant`；外部连接信息只由部署注入。
- **执行端配置**：JobWorker / AiWorker / Worker 不参与安装，只读取自身内容根下的 `appsettings.Install.json` 或环境变量，不得配置 `Install:ConfigFile` 指向 Api 目录。

---

## 文档

| 文档                                                                                 | 说明                                                             |
| ------------------------------------------------------------------------------------ | ---------------------------------------------------------------- |
| [AGENTS.md](AGENTS.md)                                                               | 硬约束、命令与阅读路由（改代码前先读）                           |
| [backend/AGENTS.md](backend/AGENTS.md)                                               | 后端分层、CQRS、事务、事件、模块范式                             |
| [backend/README.md](backend/README.md)                                               | 后端解决方案结构、请求管道、部署形态与执行端配置分发             |
| [frontend/README.md](frontend/README.md)                                             | 三端应用、十二个共享包、环境变量与前端门禁                       |
| [CHANGELOG.md](CHANGELOG.md)                                                         | 版本变更记录（Keep a Changelog）                                 |
| [docs/需求说明-01-系统基础设施.md](docs/需求说明-01-系统基础设施.md)                 | 安装 / 配置 / 事务 / 事件 / 审计 / 调度 / 推送 / 种子 / 三端底座 |
| [docs/需求说明-02-组织机构权限架构.md](docs/需求说明-02-组织机构权限架构.md)         | 组织目录、认证会话、功能权限、数据范围、资源授权                 |
| [docs/需求说明-03-工作流.md](docs/需求说明-03-工作流.md)                             | 流程设计、在线表单、办理与流转、集成                             |
| [docs/需求说明-04-文档管理.md](docs/需求说明-04-文档管理.md)                         | 文档生命周期、分类标签、授权分享、回收站、统计                   |
| [docs/需求说明-05-AI.md](docs/需求说明-05-AI.md)                                     | 对话、智能体、模型配置、工具与 MCP、配额用量                     |
| [docs/需求说明-06-AI知识库.md](docs/需求说明-06-AI知识库.md)                         | 知识库治理、索引与检索、引用、权限、智能体融合                   |
| [docs/字典消费方索引.md](docs/字典消费方索引.md)                                     | 字典类型 → DictEnum 映射与全量引用方，改取值前先查               |
| [docs/系统部署运维手册-v1.0.md](docs/系统部署运维手册-v1.0.md)                       | 部署拓扑、配置注入、升级与排障                                   |
| [docs/blueprint/system-blueprint-prd.html](docs/blueprint/system-blueprint-prd.html) | 系统规划蓝图 PRD                                                 |
| [docs/contracts/](docs/contracts/)                                                   | 前后端共享契约夹具（单测按该路径加载，**不得移动或删除**）       |
| [frontend/admin/README.md](frontend/admin/README.md)                                 | 管理端说明与上游致谢                                             |

需求说明只定义「做什么与验收口径」；分层、CQRS、门禁等工程约定以两份 `AGENTS.md` 为准，不要在两处重复维护。

---

## 开源致谢

本仓库以以下开源项目为行为基准或核心依赖，特此致谢：

| 层级         | 项目                                                                                    | 说明                                                       |
| ------------ | --------------------------------------------------------------------------------------- | ---------------------------------------------------------- |
| 后端源端     | [RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus)（6.x）                       | 本项目后端的 Java 源端，功能与接口对齐对象                 |
| ORM 引擎     | [FreeSql](https://github.com/2881099/FreeSql)（3.5.312，MIT）                           | 数据访问与 ORM 内核：实体映射、CodeFirst 建表、分页查询    |
| CQRS 中介者  | [Mediator](https://github.com/martinothamar/Mediator)（3.0.2，MIT）                     | 源生成 Handler 与事务 / 校验管道                           |
| 任务调度     | [Quartz.NET](https://www.quartz-scheduler.net/)（4.7.3 / 4.8.1，Apache-2.0）            | AdoJobStore 持久化、多执行端与分片                         |
| AI 智能体    | [Microsoft.Agents.AI](https://github.com/microsoft/agent-framework)（1.28.0，MIT）      | 智能体运行时与工作流编排                                   |
| MCP 协议     | [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk)（2.4.0，Apache-2.0）   | MCP 服务端与客户端（工具互通）                             |
| 缓存与锁     | [StackExchange.Redis](https://github.com/seredis/StackExchange.Redis)（3.4.35，MIT）    | 会话、缓存与 SSE 跨节点广播                                |
| 消息队列     | [RabbitMQ.Client](https://www.rabbitmq.com/dotnet.html)（7.2.2，Apache-2.0 / MPL-2.0）  | Outbox / 集成事件跨进程投递                                |
| 日志         | [Serilog](https://serilog.net/)（4.4.1，Apache-2.0）                                    | 结构化日志与 TraceId 富化                                  |
| 可观测       | [OpenTelemetry .NET](https://opentelemetry.io/)（1.21.0，Apache-2.0）                   | 链路追踪与运行指标导出                                     |
| Office 文档  | [NPOI](https://github.com/nissl-lab/npoi)（2.8.1，Apache-2.0）                          | Excel / Word 导入导出                                      |
| PDF 处理     | [PdfPig](https://github.com/UglyToad/PdfPig) / [PDFsharp](https://docs.pdfsharp.net)    | PDF 抽取与生成（0.1.16 / 6.2.4，Apache-2.0 / MIT）         |
| 工作流引擎   | [warm-flow](https://gitee.com/dromara/warm-flow)                                        | 工作流模块的语义基准：办理语义、节点模型与设计器 HTTP 契约 |
| 前端上游     | [bell-plus](https://gitee.com/dapppp/bell-plus)（作者 [dap](https://gitee.com/dapppp)） | 管理端直接上游，单仓版 vben5.7 + antdv-next，MIT           |
| 前端原始上游 | [vue-vben-admin](https://github.com/vbenjs/vue-vben-admin)（Vben 5.7）                  | bell-plus 的上游，MIT                                      |
| 前端框架     | [Vue](https://github.com/vuejs/core)（3.5.46，MIT）                                     | 三端共享的视图框架与响应式内核                             |
| 构建工具     | [Vite](https://github.com/vitejs/vite)（8.3.8，MIT）                                    | 开发服务器与生产构建                                       |
| UI 组件库    | [antdv-next](https://github.com/antdv-next/antdv-next)（1.8.2，MIT）                    | 管理端与业务工作台的组件体系                               |
| 移动端 UI    | [Vant](https://github.com/youzan/vant)（4.10.2，MIT）                                   | APP 端移动组件                                             |
| 移动端容器   | [Capacitor](https://github.com/ionic-team/capacitor)（8.6.3，MIT）                      | H5 与原生包双产物                                          |
| 图表         | [ECharts](https://github.com/apache/echarts)（6.1.0，Apache-2.0）                       | 监控与统计报表可视化                                       |
| 数据表格     | [vxe-table](https://github.com/x-extends/vxe-table)（4.20.9，MIT）                      | 管理端列表、树表与虚拟滚动                                 |
| OCR          | [PaddleOCR](https://github.com/PaddlePaddle/PaddleOCR)                                  | 文档文本抽取的图片识别能力来源                             |
| OCR 推理库   | [Sdcb.SimdPaddleOCR](https://www.nuget.org/packages/Sdcb.SimdPaddleOCR)                 | PaddleOCR 模型的 .NET 纯 C# 推理实现（3.0.0，Apache-2.0）  |

- **工作流**：`modules/Workflow` 自 .NET 侧自研移植 warm-flow 的办理语义与设计器契约
  （对应源端 `ruoyi-workflow` + warm-flow 2.1.1），运行态采用轻量令牌模型与显式办理链，覆盖通过 / 退回 / 驳回 / 撤销 / 拿回 / 任意跳转 / 转办 / 终止 /
  会签 / 票签 / 委派 / 加减签 / 互斥并行网关 / 超时自动审批；设计器按 warm-flow UI 的 HTTP 契约实现。详见 [docs/需求说明-03-工作流.md](docs/需求说明-03-工作流.md)。
- `frontend/admin/` 保留上游的 `LICENSE`（MIT，`Copyright (c) 2024-present, Vben`）与 `changelog.md`，
  详细改造记录见 [frontend/admin/changelog.md](frontend/admin/changelog.md)。
- 各上游项目的许可条款请以其仓库中的 `LICENSE` 为准；本仓库在此基础上所作的修改版权归本项目维护者。
- 本仓库自身以 **MIT** 许可发布（见 [LICENSE](LICENSE)）；上游版权与许可声明集中登记在 [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES)。

---

## 约定

- 注释、日志、用户可见错误文案统一使用中文；日志一律走 `[LoggerMessage]` 源生成。
- 包版本只写在 `backend/Directory.Packages.props`（CPM），csproj 使用无版本 `<PackageReference>`；版本号唯一来源是 `backend/Directory.Build.props` 的 `<Version>`。
- 前端新增 / 升级依赖在 `frontend/` 根使用 `pnpm add -w`，版本写入 `frontend/pnpm-workspace.yaml` 的 `catalog:`；锁文件被仓库忽略。
- 前端请求统一由 `frontend/packages/core/src/runtime/http.ts` 创建（alova + axios adapter，含 JWT、接口解密、401 处理）；管理端从 `@/runtime` 使用 `runtime.http`，接口模块放在各端 `src/api/`。
- 访问令牌由 `@mud/core` 的 `RuntimeSession` 按端 namespace 隔离；管理端与业务端由 `createTokenRefresher` 单飞续期（Web Locks + BroadcastChannel 跨标签同步），APP 关闭运行时续期、由 `frontend/app/src/session/controller.ts` 管理一次性轮换。SSE 令牌通过 `Authorization` 请求头传递，不进 URL。
- 三端 clientId 分别为 `mud-admin-2026`、`mud-biz-2026`、`mud-app-2026`；平台级错误码的行为映射只在 `@mud/core` 的 `createPlatformErrorHandler` 中维护。
- 业务代码禁止 `DateTime.Now` / `DateTimeOffset.Now`，统一注入 `TimeProvider`；持久化基准为 UTC，日历日期用 `[CalendarDate]` 保持浮空。
- 本地门禁与 CI 等价：交付前后端跑 `./tools/gate.ps1`（发布前 `-Profile Full`），前端跑 `lint` + `typecheck` + `test:unit`（动构建产物或依赖边界再跑 `pnpm gate`）。
