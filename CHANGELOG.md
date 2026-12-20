# 更新日志

**简体中文** | [English](CHANGELOG_EN.md)

本项目的所有重要变更都记录在此文件中。

格式遵循 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，版本号遵循 [语义化版本](https://semver.org/lang/zh-CN/)。
版本号以后端 `backend/Directory.Build.props` 的 `<Version>` 为准（管理端「关于」页经 `GET /system/about` 展示）。

## [未发布]

## [1.0.2] - 2026-12-13

首个正式版本：[RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus) 6.x 的 .NET 10/11 + Vue 3 全量重写，
后端 DDD + CQRS（Mediator）+ FreeSql，前端为三端 pnpm workspace（管理端 / 业务工作台 / 移动端）。

> 本文件首次编写，`1.0.0` ~ `1.0.2` 的改动合并记录于本节；「变更」「移除」为发布前完成的内部收敛，不构成对外兼容性承诺。

### 新增

**后端框架与平台能力**

- 分层骨架：`SharedKernel` / `Api.Contracts` / `Domain` / `Application` / `Infrastructure.Abstractions` + 适配器；模块只允许引用前三者，边界由 `ArchTests` 强制。
- CQRS 管线：Mediator 源生成 Handler、事务管道（`ITransactionalCommand`）、FluentValidation 用例级校验、操作日志与数据权限管道。
- 持久化：FreeSql CodeFirst 自动同步表结构 + 显式实体映射、读模型、分页排序白名单（`OrderByMapper`）、Update/Delete 强制叠加数据权限。
- 事务性消息：领域事件 Outbox（提交前入队）+ Inbox 幂等去重（`sys_event_inbox`）+ 跨进程集成事件扩展点。
- 认证鉴权：JWT + Redis 会话双重校验、refresh 单次轮换、BCrypt（兼容 hutool `$2a$` 存量哈希）、clientid 校验、权限过滤器、跨端授权票据。
- 统一资源授权：`sys_resource_grant` 单表承载文档、工作流发起范围、AI 知识库的行级授权（加法授权 + 数据范围 OR 组合）。
- 安装向导：`/install` 探测数据库/缓存/向量存储 → 建表 → 写入种子 → 落盘 `appsettings.Install.json` → 热加载；支持 MySQL / PostgreSQL / SQL Server / Oracle / SQLite。
- 种子引擎：声明与落库分离、模块 `IInstallSeedContributor`、演示数据 `Demo` 标记与幂等补种。
- 对象存储：本地磁盘兜底 + S3 兼容，多配置源与私有下载路径。
- 文档处理：NPOI 导入导出、PDFsharp-MigraDoc PDF、打印渲染、PdfPig 文本抽取、PaddleOCR 图片识别（纯 C# 内核，无 ONNX Runtime）。
- 接口与字段加解密：字段级 AES / SM4 / RSA / SM2 + 接口级 RSA + AES 请求解密。
- 集成能力：MQTT 客户端（MQTTnet）、IP2Region 离线归属地、短信与邮件验证码。
- 可观测：OpenTelemetry（AspNetCore / HTTP / Runtime）+ Serilog + TraceId 富化 + 存活/就绪探针。
- 任务调度：Quartz 多执行端（Api 管理端 + JobWorker / AiWorker 双执行端，两套物理隔离的具名调度器）、AdoJobStore、RabbitMQ 跨实例广播、分片与 MapReduce、合并执行端 `MudAdmin.Worker`。
- 消息推送：SSE 长连接 + Redis Pub/Sub 跨节点广播、多标签页并存、会话撤销联动、心跳复验。
- 代码生成：数据库表结构导入 → 按模块范式生成 Domain / Application / Persistence / Controllers 代码，产物可编译。
- 单据编号：模板 DSL + 数据库原子取号 + 服务端预览/显式重置。

**业务模块**

- 工作流：warm-flow 办理语义与设计器契约移植（分类 / 定义 / 设计器 / 表单 / SpEL / 办理 / 事件等待 / 抄送 / 触发器 / Webhook / 打印模板）。
- 文档中心：卡片与列表视图、分类与标签、回收站、分享与公开访问、访问日志、统计报表、文档级授权、Office 与 PDF 前端预览。
- AI 对话：Microsoft Agent Framework + MCP 服务端/客户端、多模型注册、智能体版本、提示词、工具授权、技能包、会话历史、多模态附件、用量配额、远程文件解析。
- AI 知识库：RAG 全链路（导入与文本抽取含 OCR → 多策略分块 → 向量与关键词混合召回 → RRF 融合 → 重排 → 引用回溯）、配额与资源授权；向量存储支持 BuiltIn / pgvector / Qdrant。

**宿主与部署**

- 四个后端宿主：Api（薄宿主：控制器 + 过滤器 + 中间件 + JSON 管线）、JobWorker、AiWorker、Worker（合并执行端）；AppHost（Aspire）一键拉起 MySQL / Redis / RabbitMQ。
- 部署形态 `Deployment:Profile`：`Single` / `ApiOnly` / `Cluster`（三键齐备才放行）。
- 配置治理：共享基线 → 共享环境覆盖 → 宿主基线 → 宿主环境覆盖 → 安装文件 → 环境变量的单一加载链；`config.manifest.json` 键级登记并区分 `decision` / `wiring`。

**前端三端与共享包**

- `@mud/admin-web` 管理端（bell-plus / Vben 5.7 演进）：系统管理、组织与权限、统一资源授权、业务应用、单据规则、文档中心、AI 治理（模型/智能体/提示词/工具/MCP/知识库/用量）、工作流、监控、代码生成。
- `@mud/biz-web` 业务工作台：首页、AI 对话与知识消费、文档中心、工作流发起与待办、消息、个人中心、业务应用入口。
- `@mud/mobile-app` 移动端（Vant + Capacitor）：H5 与原生包双产物，AppId `net.mudadmin.app`。
- 12 个共享包：`contracts` / `core` / `foundation` / `stores` / `styles` / `ui` / `shell` / `workflow` / `ai` / `documents` / `markdown` / `selectors`；统一 HTTP/SSE 运行时、会话续期、平台错误码、文档预览与 Markdown 渲染管线。

**工程与质量门禁**

- 8 个测试项目：ArchTests（分层 / 依赖 / 事务 / 时间 / JSON / 日志 / 命名 / 配置 / 种子）、ContractTests、UnitTests、IntegrationTests + 4 个模块测试。
- `backend/tools/gate.ps1`：构建 + 全部测试工程 + 离线集成；`-Profile Full` 追加 E2E、覆盖率阈值与代码生成冒烟。
- 前端门禁：`pnpm lint && pnpm typecheck && pnpm test:unit`，以及边界 / 重复 / 密钥 / API 漂移 / 产物体积检查。

### 变更

- 配置基线收敛：叶子键 220 → 152（去重 187 → 119），删除与 `Options` 默认值逐字相同的调优键。
- 保留期统一到 `Retention:*Days`（9 项，`≤0` = 不清理，`>3650` 拒绝启动），不再散落于 `Scheduling` / `DocumentLibrary` / `Workflow` / `Ai`。
- 出站策略统一到 `Outbound` 三态（`Disabled` / `PublicOnly` / `AllowList`），三处调用点共用 `OutboundPolicyGuard`；白名单匹配统一为「`*.example.com` 只匹配子域、裸域精确匹配」。
- 任务清单统一到 `appsettings.Shared.json` 的 `SchedulingSlices:{Job|Ai}:Jobs`，宿主只声明执行哪个切片；切片缺失或为空拒绝启动。
- 开发配置合一：三对 Development/Local 合并为 `appsettings.Shared.Development.json`，加载顺序为「共享 < 共享环境 < 宿主基线 < 宿主环境 < 安装文件 < 环境变量」。
- 验证码基线为 `Type=math` / `NumberLength=2` / `CharLength=4`；`math` 类型一位数在生产拒绝启动，`NumberLength` 越界或非 `math` 类型 `CharLength<4` 拒绝启动。
- `Ai:RemoteFile` 去掉 `Enabled` / `AllowedDomains` 双开关，由 `Outbound:AiRemoteFile:Mode` 唯一表达（`Disabled` 即能力关闭）。
- `Workflow:FormData:ExportMaxRows` 从裸读配置回归 `WorkflowFormDataOptions`。

### 移除

- 死键：`Pdf:FontFamily`（恒无效）、`Urls`（被 `launchSettings.json` / `ASPNETCORE_URLS` 取代）、`Jwt:Issuer` / `Jwt:Audience`（类默认）、`Observability:OtlpEndpoint`、`FreeSql:SlaveConnectionString`、`Ai:VectorStore` 连接键、`Sms` 示例配置块、`Scheduling:Broadcast:HostName`（改部署注入）。
- `appsettings.Local.json`（3 个）与 `launchSettings.json` 的 `local` profile；`Local` 环境名保留为 `Development` 等价别名（不再有独立 Local 文件或配置）。

### 安全

- 密钥只走部署注入（`Jwt__IssuerSigningKey` ≥32 字节、`Encryption__Password`、`ApiDecrypt__PrivateKey`），仓库内不含可用密钥；开发示例密钥只在 `appsettings.Shared.Development.json`，发布产物不携带。
- 出站 SSRF 防护：仅 HTTPS、禁重定向 / Cookie / 代理、连接层固定已校验 IP、公网地址校验，可选主机白名单。
- 数据权限与 IDOR：Update/Delete 强制叠加 `ApplyDataPermissionAsync`，不可见行等价于不存在。
- 超过 JS 安全整数的长整型 ID 对外一律字符串化（HTTP 与 SSE/Redis 旁路均适用）。
- 危险默认值启动期拒绝：RabbitMQ 主机为空或回环、MQTT 开启但主机为空、短信开启但无可用账号、`AllowList` 无白名单、保留期越界、出站模式非法、字段加密算法非法或口令/密钥缺失。
- 失败信息不泄露内网信息；请求解密私钥仅后端持有，前端只持配对公钥。

### 文档

- `docs/需求说明-01~06` 按能力域拆分；配置治理专项的验证结论与实施定稿见 `docs/需求说明-01-系统基础设施.md` 附录 F；`docs/contracts/*.json` 为前后端共享契约夹具。
- `AGENTS.md` / `backend/AGENTS.md` / `frontend/README.md` 提供硬约束、命令与阅读路由。

[未发布]: https://gitee.com/mudtools/MudAdminNet/compare/v1.0.2...HEAD
[1.0.2]: https://gitee.com/mudtools/MudAdminNet/releases/tag/v1.0.2
