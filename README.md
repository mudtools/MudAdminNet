# RuoYi.Net

Java [RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus) 6.x 的 **.NET 10 + Vue 3** 重写版本。

后端采用 **DDD + CQRS（Mediator）+ FreeSql** 分层架构，前端为 **Vben 5.7 单仓版**（antdv-next + Tailwind CSS v4 + alova）。
迁移期可用 **YARP 绞杀者网关**按路由前缀把尚未迁完的接口临时留在 Java 源端；**迁移目标是全量切到 .NET、Java 端整体退役**，网关只是切流与回切手段，不作为长期双栈架构。

> 详细架构约束见 [backend/AGENTS.md](backend/AGENTS.md)（改动后端前必读）与 [AGENTS.md](AGENTS.md)（跨目录导航约定）。

---

## 能力总览

| 能力域       | 关键实现                                                                                       | 入口                                    |
| ------------ | ---------------------------------------------------------------------------------------------- | --------------------------------------- |
| 安装向导     | 首次启动进入 `/install`，探测数据库/缓存、建表、写入种子、落盘部署配置                          | `Api/Controllers/Install`               |
| 认证鉴权     | JWT + Redis 会话双重校验 + refresh 轮换 + BCrypt（兼容 hutool `$2a$`）+ clientid 校验 + 权限过滤器 | `Api/Controllers/Auth`                  |
| 组织与权限   | 用户 / 角色 / 部门 / 岗位 / 菜单 / 客户端 / 社交登录 / 字典 / 参数 / 公告，含数据权限与乐观锁  | `Api/Controllers/System`                |
| 监控运维     | 服务器 / 缓存 / 在线用户 / 登录日志 / 操作日志 / 调度任务 / 调度日志                            | `Api/Controllers/Monitor`               |
| 任务调度     | Quartz 双宿主（Api 管理端 + JobWorker 执行端）、AdoJobStore、跨实例广播、分片、MapReduce       | `Api/Controllers/Monitor/Job`           |
| 消息推送     | SSE 长连接 + Redis Pub/Sub 跨节点广播、登录欢迎推送、多标签页并存与会话撤销联动               | `Api/Controllers/Push/Sse`              |
| 工作流       | [warm-flow](https://gitee.com/dromara/warm-flow) 12 表模型与办理语义移植：分类 / 定义 / 设计器 / 表单 / SpEL / 办理 / 事件等待 / 抄送 / 超时自动审批 | `modules/RuoYi.Modules.Workflow`         |
| AI 助手      | Microsoft Agent Framework（Agent + Workflows）+ MCP 服务端/客户端 + 多模型配置 + 用量统计       | `Api/Controllers/Ai`                    |
| 代码生成     | 数据库表结构导入 → 按模块范式生成 Domain/Application/Persistence/Controllers 代码              | `Api/Controllers/Tool/Gen`              |
| 对象存储     | 本地磁盘兜底 + S3 兼容（AWS SDK），多配置源                                                  | `Api/Controllers/Resource/Oss`          |
| Excel        | NPOI（模板/大文件）+ MiniExcel（导入导出）双路径，行数与字节闸门                              | `Infrastructure/Excel`                  |
| 事务性消息   | 领域事件 Outbox（提交前入队）+ Inbox 去重（`sys_event_inbox`）+ CAP/RabbitMQ 投递              | `Infrastructure/Persistence/Outbox`     |
| 接口加解密   | 字段级 AES/SM4/RSA/SM2 加密 + 接口级 RSA+AES 混合加解密                                       | `Infrastructure/Serialization`         |
| 集成能力     | MQTT 客户端（MQTTnet 5）+ IP 归属地离线库（IP2Region xdb）                                    | `Infrastructure/Integration`            |
| 绞杀者网关   | 仅迁移期使用：按路由前缀分流 Java / .NET，`KillSwitch` 一键回切，覆盖文件热更新；迁移完成后停用，全量走 .NET | `gateways/RuoYi.Gateway`                |
| 可观测       | OpenTelemetry（AspNetCore/HTTP/Runtime）+ Serilog + `TraceId` 富化 + 存活/就绪探针            | `/health`、`/health/ready`              |
| 部署形态     | `Single`（单机全功能）/ `ApiOnly`（无执行端）/ `Cluster`（多实例，三键齐备才放行）             | 配置节 `Deployment:Profile`             |

---

## 技术栈

### 后端

| 领域        | 选型                                                            |
| ----------- | --------------------------------------------------------------- |
| 语言/运行时 | C# / .NET 10                                                    |
| ORM         | FreeSql 3.5.311（显式实体映射，CodeFirst 自动同步表结构）       |
| CQRS / 事件 | Mediator 3.0.2（源生成器自动发现 Handler）                      |
| 缓存/分布式 | Redis（SE.Redis）+ HybridCache 二级缓存 + DistributedLock      |
| 认证        | JWT + Redis 会话 + BCrypt                                       |
| 调度        | Quartz.NET 4.7.3                                               |
| 消息        | DotNetCore.CAP 10.0.2 + RabbitMQ.Client 7.2.2                 |
| 推送        | SSE + Redis Pub/Sub                                             |
| 校验        | FluentValidation 12.2.0（用例级管道）                          |
| 存储/Excel  | AWSSDK.S3 4.1 / NPOI 2.8.1 / MiniExcel 1.47.1                 |
| AI / MCP    | Microsoft.Agents.AI 1.25.0 + MCP C# SDK 2.2.0 + OpenAI SDK 2.14 |
| 网关        | YARP 2.3.0（绞杀者分流）                                       |
| 日志/可观测 | Serilog 4.3 + OpenTelemetry 1.18                               |

### 前端

管理端基于 [bell-plus](https://gitee.com/dapppp/bell-plus)（作者 [dap](https://gitee.com/dapppp)）修改而来，
bell-plus 本身基于 [Vben 5.7](https://github.com/vbenjs/vue-vben-admin) 重构为单仓，许可证 MIT。
详见 [frontend/admin/README.md](frontend/admin/README.md) 的「上游与致谢」。

| 领域        | 选型                                                        |
| ----------- | ----------------------------------------------------------- |
| 框架        | Vue 3.5.46 + Vue Router 5.5.1 + Pinia 4.1.0              |
| 构建        | Vite 8.3.8（rolldown）+ TypeScript 6.0.3                  |
| 组件库      | antdv-next 1.8.2 + @antdv-next/icons                     |
| 样式        | Tailwind CSS 4.3.3（CSS-first `@theme`）+ Sass             |
| 请求        | alova 3.5.3 + @alova/adapter-axios + axios                |
| 表格        | vxe-table 4.20.9 + vxe-pc-ui                              |
| 图表 / 剪辑  | echarts 6.1.0 / @tiptap 3.30.1                            |
| 国际化      | vue-i18n 11.4.23                                          |
| 测试        | Vitest 5.1.1（happy-dom）+ @vue/test-utils                |
| 包管理      | pnpm 12.21.0（workspace 根）                              |

---

## 仓库结构

```
RuoYiPlusNet/
├── backend/                          # .NET 10 解决方案 RuoYi.Net.slnx（21 个项目）
│   ├── src/
│   │   ├── RuoYi.SharedKernel/       # 领域原语、R<T>/PageResult、纯标记特性、Options（零 Web/ORM 依赖）
│   │   ├── RuoYi.Api.Contracts/      # 跨模块契约：DTO / 端口 / 集成事件 / 调度抽象
│   │   ├── RuoYi.Domain/             # 系统域聚合（System / Tool / Shared）
│   │   ├── RuoYi.Application/        # 用例：Command / Query / Handler / 管道 Behaviors
│   │   ├── RuoYi.Infrastructure/     # 端口实现：FreeSql / Redis / Quartz / Identity / Excel / OSS / 通知 / 读模型
│   │   └── RuoYi.Api/                # 薄宿主：控制器 + 过滤器 + 中间件 + JSON 管线 + 组合根
│   ├── modules/
│   │   ├── RuoYi.Modules.Demo/       # 纵向切片模块样板（新增模块照此范式）
│   │   └── RuoYi.Modules.Workflow/   # 工作流模块（移植自 gitee.com/dromara/warm-flow 的 12 表模型与办理语义）
│   ├── workers/RuoYi.JobWorker/      # Quartz 执行宿主
│   ├── gateways/RuoYi.Gateway/       # YARP 绞杀者分流网关
│   ├── hosts/RuoYi.AppHost/          # Aspire 开发编排（MySQL/Redis/RabbitMQ + 三宿主）
│   ├── tests/                        # 6 个测试项目：Arch / Contract / Unit / Integration / Demo / Workflow
│   ├── tools/                        # 6 个 .NET 工具 + 5 个 PowerShell 门禁脚本
│   ├── appsettings.Shared.json       # 双宿主公共配置（Outbox / Display / Observability / Mqtt / Scheduling.Broadcast）
│   └── config.manifest.json          # 配置清单（新增/删除配置键必须同步登记）
├── frontend/admin/                   # 管理端：基于 bell-plus（gitee.com/dapppp/bell-plus）修改，MIT
├── db/quartz/                        # Quartz 多方言建表脚本（QRTZ_mysql/oracle/postgres/sqlite/sqlserver）
└── docs/                             # 53 篇方案与实施文档
```

后端分层依赖方向由 `backend/tests/RuoYi.ArchTests` 强制守护，违规即测试失败：

```
            RuoYi.SharedKernel            ← 领域原语底座
            /                  \
   RuoYi.Api.Contracts    RuoYi.Domain    ← 平级：契约与聚合互不依赖
            \                  /
          RuoYi.Application                ← 用例层
                    |
          RuoYi.Infrastructure             ← 适配层
                    |
   RuoYi.Api / JobWorker（宿主）  +  RuoYi.Modules.*（纵向切片）
```

---

## 环境要求

| 依赖          | 版本                                     | 必需 |
| ------------- | ---------------------------------------- | ---- |
| .NET SDK      | .NET 10                                  | ✅    |
| Node.js       | `^22.18.0 \|\| ^24.0.0`                 | ✅    |
| pnpm          | `>= 11`（仓库锁定 `pnpm@12.21.0`）      | ✅    |
| MySQL         | 8.x（Aspire 编排使用 8.4）               | ✅    |
| Redis         | 7.x（Aspire 编排使用 7.4）               | ✅    |
| Docker Desktop| 可选（Aspire 一键拉起依赖 / 全量集成测试） | 可选 |
| RabbitMQ      | 可选（调度跨实例广播 / CAP 事务消息）    | 可选 |

> **数据库与缓存连接不预置**。首次启动进入安装向导（`/install`），向导会写入 `appsettings.Install.json`（Api 与 JobWorker 共用同一份加载逻辑）；
> 也可由环境变量 `FreeSql__ConnectionString` / `Redis__Configuration` 托管。
> 业务表结构由 FreeSql CodeFirst（`UseAutoSyncStructure(true)`）按显式实体映射自动同步，仓库 `db/` 下**只有** Quartz 建表脚本，没有业务建表脚本。

---

## 快速开始

### 1. 一键拉起依赖（推荐，需 Docker）

在 `backend/` 下执行，Aspire 会启动 MySQL 8.4 / Redis 7.4 / RabbitMQ 4.1，并编排 Api、JobWorker 与 Gateway：

```powershell
dotnet run --project hosts/RuoYi.AppHost
```

### 2. 启动后端

```powershell
dotnet build RuoYi.Net.slnx
dotnet run --project src/RuoYi.Api          # http://localhost:5000
dotnet run --project workers/RuoYi.JobWorker # Quartz 执行端
```

Api 与 JobWorker 的配置加载顺序一致（共享文件 → `appsettings.json` → 环境 → `appsettings.Install.json` → 环境变量），
必须读到安装向导写入的同一份连接配置。

### 3. 首次安装向导

浏览器打开 <http://localhost:5000/install>：

1. 预检数据库与缓存连通性；
2. 填写数据库 / Redis / 管理员账号；
3. 自动建表、写入种子数据（核心 `InstallSeedData` + 各模块 `IInstallSeedContributor`）；
4. 落盘 `appsettings.Install.json`，重启后连接生效。

管理端另有 `POST /system/module-seed/sync` 用于运行期缺补种子，页面 `system/module-seed`。

### 4. 启动前端

在 `frontend/admin/` 下执行：

```powershell
pnpm install
pnpm dev        # http://localhost:5666
```

开发代理 `/dev-api` 指向 `http://127.0.0.1:5000`（.NET Api 直连）。
联调 Java 源端时改为 `http://127.0.0.1:8080`，经网关联调改为 `http://127.0.0.1:5014`。

### 5. 网关分流（仅迁移期）

`backend/gateways/RuoYi.Gateway` 默认监听 `5014`，`DotNetCluster` 指向 `5000`，`JavaCluster` 指向 `8080`。
该网关只在迁移期用于灰度切流：`Strangler:Modules` 里尚未迁完的前缀临时指向 Java，迁完后逐个改为 `DotNet`；
**最终态是全量 `.NET`，Java 集群与网关分流一并退役**，不保留长期双栈。
仓库只带样例 `strangler.override.sample.json`（**不参与启动**），需要覆盖时复制为 `strangler.override.json` 放入部署目录，
`KillSwitch=true` 一键全量回切 Java，文件改动热更新、无需重启网关。
`GET /gateway/strangler` 返回当前生效快照与 `killSwitchSource`。

---

## 测试与门禁

后端在 `backend/` 下执行。**一条命令跑全部门禁**（CI 同款）：

```powershell
./tools/gate.ps1                    # 构建 + Arch/Contract/Unit/Demo/Workflow + 离线集成
./tools/gate.ps1 -IncludeGenSmoke   # 额外验证代码生成产物可编译
```

分套执行：

```powershell
dotnet test tests/RuoYi.ArchTests              # 分层 / 依赖 / 配置清单 / 事务 / 命名门禁
dotnet test tests/RuoYi.ContractTests          # OpenAPI schema diff + 黄金报文 + 权限目录基线
dotnet test tests/RuoYi.UnitTests
dotnet test tests/RuoYi.Modules.Demo.Tests
dotnet test tests/RuoYi.Modules.Workflow.Tests
# 离线集成测试（不连库 / Docker）
dotnet test tests/RuoYi.IntegrationTests --filter "FullyQualifiedName~ApiCryptoMiddlewareTests|FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests|FullyQualifiedName~JsonPipelineTests|FullyQualifiedName~PermissionFilterTests|FullyQualifiedName~PushSseTests|FullyQualifiedName~SseClientLifecycleTests|FullyQualifiedName~SseSessionConcurrencyTests|FullyQualifiedName~AuthenticationExtensionsTests|FullyQualifiedName~CurrentUserScopeMiddlewareTests|FullyQualifiedName~SensitivePipelineTests|FullyQualifiedName~RepeatSubmitMiddlewareTests|FullyQualifiedName~DateTimePipelineTests|FullyQualifiedName~OperLogMiddlewareTests|FullyQualifiedName~WebPipelineTests|FullyQualifiedName~ForwardedHeadersTests|FullyQualifiedName~ClientIdCheckMiddlewareTests"
```

- 全量 `RuoYi.IntegrationTests` 需要 Docker；`TransactionScopeTests` 可用环境变量 `RUOYI_TEST_MYSQL` 指向本地库；RabbitMQ 相关用例在无 Docker 时自动跳过。

前端在 `frontend/admin/` 下执行：

```powershell
pnpm lint          # prettier + eslint + stylelint 并行检查（pnpm format 自动修复）
pnpm typecheck
pnpm test:unit
```

---

## 配置治理

- **配置清单**：`backend/config.manifest.json` 登记全部配置叶子键与消费方，
  `ArchTests.ConfigManifestArchitectureTests` 双向校验（配置文件中未登记的键、登记了却不存在的键都会让测试变红）。
- **公共配置**：`backend/appsettings.Shared.json` 存放跨宿主公共键（`Outbox` / `Display` / `Observability` / `Mqtt` / `Scheduling:Broadcast`），宿主文件只放差异键。
- **启动自检**：`SecretGovernance`（密钥结构性校验）+ `ConfigConsistencyValidator`（跨键一致性，`Error` 拒绝启动、`Warning` 打印后继续），Api 与 JobWorker 同时执行。
- **密钥治理**：JWT 签发密钥、字段加密密码、接口加解密 RSA 密钥对一律由部署注入，仓库内不保留可用密钥。
- **部署形态**：`Deployment:Profile` 表达 `Single` / `ApiOnly` / `Cluster`；`Cluster` 要求 AdoStore + Redis 实例注册 + RabbitMQ 广播三键齐备，否则拒绝启动。

---

## 文档

| 文档                                                                    | 说明                                              |
| ----------------------------------------------------------------------- | ------------------------------------------------- |
| [AGENTS.md](AGENTS.md)                                                  | 仓库地图与通用约定                                |
| [backend/AGENTS.md](backend/AGENTS.md)                                  | 后端分层、CQRS、事务、模块范式（改动后端前必读）  |
| [docs/dotnet10-migration-plan.md](docs/dotnet10-migration-plan.md)      | .NET 10 迁移总纲                                  |
| [docs/layering-refactor-plan.md](docs/layering-refactor-plan.md)        | 分层重构                                          |
| [docs/ddd-refactor-plan.md](docs/ddd-refactor-plan.md)                  | DDD 重构                                          |
| [docs/module-refactor-plan.md](docs/module-refactor-plan.md)            | 模块范式 / 契约归位 / 代码生成（最高优先）        |
| [docs/transaction-refactor-plan.md](docs/transaction-refactor-plan.md)  | 事务与生命周期                                    |
| [docs/aggregate-event-registry-plan.md](docs/aggregate-event-registry-plan.md) | 聚合事件登记（仓储零 `IUnitOfWork` 注入）   |
| [docs/cutover-runbook.md](docs/cutover-runbook.md)                      | 切流与回滚手册（绞杀者网关）                      |
| [docs/ai-maf-integration.md](docs/ai-maf-integration.md)                | AI 能力：Microsoft Agent Framework 集成说明       |
| [docs/config-manifest.md](docs/config-manifest.md)                      | 配置清单说明                                      |
| [docs/install-wizard-prd.md](docs/install-wizard-prd.md)                | 首次安装向导 PRD                                  |
| [frontend/admin/README.md](frontend/admin/README.md)                    | 前端说明                                          |

---

## 开源致谢

本仓库是以下开源项目的重写 / 衍生实现，特此致谢：

| 层级         | 项目                                                                                     | 说明                                       |
| ------------ | ---------------------------------------------------------------------------------------- | ------------------------------------------ |
| 后端源端     | [RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus)（6.x）                        | 本项目后端的 Java 源端，功能与接口对齐对象  |
| 工作流引擎   | [warm-flow](https://gitee.com/dromara/warm-flow)                                         | 工作流模块的移植基准：12 表模型、办理语义与设计器 HTTP 契约 |
| 前端上游     | [bell-plus](https://gitee.com/dapppp/bell-plus)（作者 [dap](https://gitee.com/dapppp)）   | 管理端直接上游，单仓版 vben5.7 + antdv-next，MIT |
| 前端原始上游 | [vue-vben-admin](https://github.com/vbenjs/vue-vben-admin)（Vben 5.7）                    | bell-plus 的上游，MIT                      |

- **工作流**：`modules/RuoYi.Modules.Workflow` 自 .NET 侧自研移植 warm-flow 的 12 表模型与办理语义
  （对应源端 `ruoyi-workflow` + warm-flow 2.1.1），覆盖通过 / 退回 / 驳回 / 撤销 / 拿回 / 任意跳转 / 转办 / 终止 /
  会签 / 票签 / 委派 / 加减签 / 互斥并行网关 / 超时自动审批；设计器按 warm-flow UI 的 HTTP 契约实现。
  详见 [docs/dotnet10-migration-plan.md](docs/dotnet10-migration-plan.md) §5.6。
- `frontend/admin/` 保留上游的 `LICENSE`（MIT，`Copyright (c) 2024-present, Vben`）与 `changelog.md`，
  详细改造记录见 [frontend/admin/changelog.md](frontend/admin/changelog.md) 与 [frontend/admin/.docs/](frontend/admin/.docs/)。
- 各上游项目的许可条款请以其仓库中的 `LICENSE` 为准；本仓库在此基础上所作的修改版权归本项目维护者。

---

## 约定

- 注释、日志、用户可见错误文案统一使用中文。
- 包版本只写在 `backend/Directory.Packages.props`（CPM），csproj 使用无版本 `<PackageReference>`。
- 前端新增/升级依赖使用 `pnpm add -w`，版本写入 `frontend/admin/pnpm-workspace.yaml` 的 `catalog:`。
- 前端请求统一走 `frontend/admin/src/utils/http`（alova + axios adapter，含 JWT、接口加解密、401 登出），接口模块放在 `src/api/`。
- 业务代码禁止 `DateTime.Now` / `DateTimeOffset.Now`，统一注入 `TimeProvider`；持久化基准为 UTC。
- 仓库没有 CI 配置，本地门禁是唯一把关：交付前后端跑全部门禁套件。
