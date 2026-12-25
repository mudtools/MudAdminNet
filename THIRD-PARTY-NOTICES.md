# 第三方开源声明（THIRD-PARTY NOTICES）

MudAdmin 是对以下开源项目的行为重写与衍生实现。本文件保留上游项目的版权与许可声明，
以满足 MIT / Apache-2.0 等许可的署名义务。以下名称、链接与版权行**不得**被品牌重命名脚本改写。

## 后端功能与接口对齐基准

### RuoYi-Vue-Plus（MIT）

- 仓库：https://gitee.com/dromara/RuoYi-Vue-Plus
- 许可：MIT License
- 版权：Copyright (c) 2019 RuoYi-Vue-Plus
- 用途：后端路由、报文、错误码、种子数据与权限模型的对齐对象。
- 说明：本项目为 .NET 重写，非上游代码的逐行翻译；上游名称仅作来源说明，不代表本项目由上游背书。

### RuoYi（MIT）

- 仓库：https://gitee.com/y_project/RuoYi
- 许可：MIT License
- 版权：Copyright (c) 2018 RuoYi
- 用途：RuoYi-Vue-Plus 的原始上游，菜单/字典/权限等设计范式来源。

## 前端上游

### bell-plus（MIT）

- 仓库：https://gitee.com/dapppp/bell-plus
- 许可：MIT License
- 版权：Copyright (c) 2024-present, Vben
- 用途：`frontend/admin` 的直接上游（单仓版 Vben 5.7 + antdv-next 重构）。

### vue-vben-admin（MIT）

- 仓库：https://github.com/vbenjs/vue-vben-admin
- 许可：MIT License
- 版权：Copyright (c) 2024-present, Vben
- 用途：bell-plus 的上游项目。原许可证全文见 `frontend/admin/LICENSE`，该文件必须保留。

## 工作流

### warm-flow（Apache-2.0）

- 仓库：https://gitee.com/dromara/warm-flow
- 许可：Apache License 2.0
- 用途：工作流模块的移植基准（12 表模型、办理语义、设计器 HTTP 契约）。
- 说明：本项目在 .NET 侧按行为契约重新实现，未直接引入其 Java 制品。

## 后端 NuGet 依赖

下表按能力分组列出后端**直接依赖**；完整许可证文本与各包版权声明以 NuGet 制品内文件为准，
版本号不在此维护（唯一来源是 `backend/Directory.Packages.props`）。

### 数据访问、缓存与消息

| 组件 | 许可 | 用途 |
| --- | --- | --- |
| FreeSql（含 DbContext 与各方言 Provider） | MIT | ORM、显式实体映射与 CodeFirst 建表 |
| Npgsql | PostgreSQL License | PostgreSQL / pgvector ADO.NET 驱动 |
| MySqlConnector | MIT | MySQL ADO.NET 驱动 |
| StackExchange.Redis | MIT | 会话、缓存、分布式锁与 Pub/Sub |
| RabbitMQ.Client | Apache-2.0（兼 MPL-2.0） | 调度跨实例广播与集成事件传输 |
| Mediator.Abstractions / Mediator.SourceGenerator | MIT | CQRS 中介者与编译期 Handler 发现 |

### 文档、存储与图像处理

| 组件 | 许可 | 用途 |
| --- | --- | --- |
| AWSSDK.S3 | Apache-2.0 | S3 兼容对象存储 |
| NPOI | Apache-2.0 | Excel / Word 导入导出 |
| PdfPig（含 Jbig2 过滤与 Skia 渲染扩展） | Apache-2.0 | PDF 文本抽取与页面渲染 |
| PDFsharp-MigraDoc | MIT | PDF 生成 |
| SkiaSharp（含 Win32 / Linux 原生资产） | MIT | OCR 图像解码与版面处理 |
| Sdcb.SimdPaddleOCR 及模型提供程序 | Apache-2.0 | 纯 C# OCR 推理；识别模型源自 PaddleOCR（Apache-2.0） |

### AI 与向量检索

| 组件 | 许可 | 用途 |
| --- | --- | --- |
| Microsoft.Agents.AI / .Workflows | MIT | 智能体运行时与工作流编排 |
| Microsoft.Extensions.AI / .OpenAI | MIT | 聊天客户端抽象与 OpenAI 适配 |
| OpenAI | MIT | OpenAI 兼容 API 客户端 |
| ModelContextProtocol / .Core | Apache-2.0 | MCP 服务端 / 客户端协议 |
| Microsoft.ML.Tokenizers（含 cl100k_base 数据） | MIT | 知识分块的真实 token 化 |

### 平台服务与基础设施

| 组件 | 许可 | 用途 |
| --- | --- | --- |
| Quartz / Extensions.Hosting / Serialization.Json | Apache-2.0 | 计划任务与 AdoJobStore 持久化 |
| Serilog 及 Sinks / AspNetCore 扩展 | Apache-2.0 | 结构化日志与文件滚动 |
| OpenTelemetry 及 Instrumentation / Exporter 包 | Apache-2.0 | 链路追踪、运行指标与 OTLP 导出 |
| MQTTnet | MIT | MQTT 客户端 |
| IP2Region.Net | Apache-2.0 | IP 归属地离线库解析 |
| AlibabaCloud.OpenApiUtil | Apache-2.0 | 短信 / 邮件请求签名工具 |
| FluentValidation（含 DI 扩展） | Apache-2.0 | 用例校验管道 |
| IdGen | MIT | 趋势型唯一 ID 生成 |
| BCrypt.Net-Next | MIT | 密码哈希（兼容 hutool `$2a$`） |
| BouncyCastle.Cryptography | MIT | SM2 / SM4 等国密算法 |
| Scalar.AspNetCore | MIT | API 文档 UI（Scalar） |
| Microsoft.AspNetCore.OpenApi | MIT | OpenAPI 文档生成 |
| Aspire.Hosting.MySql / Redis / RabbitMQ / AppHost | MIT | 本地开发编排（仅开发态使用） |

### 测试与工程

| 组件 | 许可 | 用途 |
| --- | --- | --- |
| xunit / xunit.runner.visualstudio | Apache-2.0 | 单元测试框架 |
| Xunit.SkippableFact | MIT | 显式跳过用例（`Skip.If`） |
| Microsoft.NET.Test.Sdk | MIT | 测试宿主 |
| Microsoft.AspNetCore.Mvc.Testing | MIT | 契约测试 TestServer |
| coverlet.collector | MIT | 覆盖率采集 |
| NSubstitute | BSD-2-Clause | 模拟替身 |
| NetArchTest.Rules | MIT | 架构规则门禁 |
| Testcontainers（含 MySql / Redis / RabbitMq 模块） | MIT | 集成测试容器 |
| Respawn | Apache-2.0 | 测试库状态重置 |

### .NET 共享框架组件

`Microsoft.Extensions.*`（Options / Configuration / DependencyInjection / HealthChecks / Caching.Hybrid /
Caching.StackExchangeRedis / Http.Resilience 等）、`Microsoft.Data.Sqlite`、
`Microsoft.AspNetCore.Authentication.JwtBearer`、`System.IdentityModel.Tokens.Jwt` 等随
.NET SDK / Shared Framework 分发，许可均为 MIT，许可证文本随 SDK 提供。

## 前端 npm 依赖

下表为**随发布产物分发**的直接运行时依赖，许可证字段取自各包声明（版本以
`frontend/pnpm-workspace.yaml` catalog 与各 `package.json` 为准）；完整许可证文本以各包制品内文件为准。
构建与质量工具链（TypeScript、Vite、ESLint、Prettier、Stylelint、Vitest、happy-dom、@vue/test-utils、
Playwright、Tailwind CSS、Sass、pnpm 等）不进入发布产物，其许可随各自制品分发。

### 框架、状态与国际化

| 组件 | 许可 | 用途 |
| --- | --- | --- |
| vue / vue-router / pinia / pinia-plugin-persistedstate | MIT | 视图框架、路由与状态管理 |
| vue-i18n | MIT | 国际化语言包运行时 |
| vue-demi | MIT | Vue 2/3 兼容层（供 vue-office 使用） |

### PC 组件、表格与表单

| 组件 | 许可 | 用途 |
| --- | --- | --- |
| antdv-next / @antdv-next/icons / @antdv-next/x-markdown | MIT | 管理端与业务端组件体系 |
| @ctrl/tinycolor / clsx / tailwind-merge | MIT | 颜色与样式工具 |
| vxe-table / vxe-pc-ui / @vxe-ui/plugin-render-antd | MIT | 列表、树表与虚拟滚动 |
| form-create-antd-designer-next / @form-create/antdv-next | MIT | 在线表单设计器 |

### 移动端

| 组件 | 许可 | 用途 |
| --- | --- | --- |
| vant | MIT | 移动端组件库 |
| @capacitor/core 及各官方插件 | MIT | H5 与原生包容器 |

### 请求与通用工具

| 组件 | 许可 | 用途 |
| --- | --- | --- |
| alova / @alova/adapter-axios / axios | MIT | 统一请求运行时 |
| qs | BSD-3-Clause | Query 序列化 |
| dayjs / lodash-es / @vueuse/core / motion-v / nprogress / sortablejs / cropperjs | MIT | 日期、工具函数、动效与图片裁剪 |
| crypto-js / sm-crypto / jsencrypt / secure-ls | MIT | 字段加密与安全本地存储 |
| json-editor-vue / version-polling | MIT | JSON 编辑与版本轮询 |

### 内容渲染与预览

| 组件 | 许可 | 用途 |
| --- | --- | --- |
| markdown-it / mermaid / prismjs | MIT | Markdown、图表与代码高亮 |
| dompurify | MPL-2.0 OR Apache-2.0 | HTML 净化 |
| echarts | Apache-2.0 | 监控与统计报表可视化 |
| Tiptap（starter-kit / vue-3 及扩展） | MIT | 富文本编辑器 |
| pdfjs-dist | Apache-2.0 | PDF 前端渲染 |
| @iconify/vue / @iconify/json | MIT | 图标渲染与图标集 |

Office / PPTX 预览组件（`@vue-office/*`、`@file-viewer/pptx`）见文末「文档预览组件」。

## 其他依赖

- NuGet 包：许可信息见 `backend/Directory.Packages.props` 中各包随附声明。
- npm 包：许可信息见 `frontend/admin/package.json` 与 `pnpm-workspace.yaml`，各包随附声明优先。
- 未逐项列出的传递依赖，其许可随对应上游制品分发。

### 文档预览组件

| 包 | 版本 | 许可 | 用途 |
| --- | --- | --- | --- |
| `@vue-office/docx` | 1.6.3 | MIT | DOCX 前端渲染 |
| `@vue-office/excel` | 1.7.14 | MIT | XLSX/XLSM 前端渲染 |
| `@vue-office/pdf` | 2.0.10 | MIT | PDF 前端渲染 |
| `@file-viewer/pptx` | 3.3.7 | Apache-2.0 | PPTX Web Worker 解析与按页渲染 |
| `vue-demi` | 0.14.10 | MIT | vue-office 的 Vue 2/3 适配 |

各包完整许可证随 npm 制品分发；`@file-viewer/pptx` 的 Worker 第三方声明见其 `dist/worker.THIRD_PARTY_LICENSES.txt`。
