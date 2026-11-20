# RuoYi.Net

Java [RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus) 的 **.NET 10 + Vue 3** 重写版本。

后端采用 DDD + CQRS（Mediator）+ FreeSql 分层架构，前端基于 Vben 5.7 单仓版（antdv-next + alova）。
原 Java 服务的存量接口可通过 YARP 绞杀者网关渐进分流迁移。

## 技术栈

| 领域        | 选型                                              |
| ----------- | ------------------------------------------------- |
| 后端运行时  | C# / .NET 10                                      |
| ORM         | FreeSql（显式实体映射，CodeFirst 自动同步表结构） |
| CQRS / 事件 | Mediator 源生成器                                 |
| 缓存        | Redis + HybridCache                               |
| 认证        | JWT + Redis 会话 + BCrypt                         |
| 调度        | Quartz.NET（Api 管理端 / JobWorker 执行端）       |
| 推送        | SSE + Redis Pub/Sub                               |
| 网关        | YARP 绞杀者分流                                   |
| 前端        | Vue 3 + Vite + antdv-next + alova + Pinia         |

## 仓库结构

```
RuoYiPlusNet/
├── backend/                      # .NET 10 解决方案 RuoYi.Net.slnx
│   ├── src/
│   │   ├── RuoYi.SharedKernel/      # 领域原语、R<T>、标记特性（零 Web 框架依赖）
│   │   ├── RuoYi.Api.Contracts/     # 跨模块契约：DTO / 端口 / 集成事件
│   │   ├── RuoYi.Domain/            # 系统域聚合
│   │   ├── RuoYi.Application/       # 用例：Command / Query / Handler / Behaviors
│   │   ├── RuoYi.Infrastructure/    # FreeSql / Redis / Quartz / 通知 / 读模型实现
│   │   └── RuoYi.Api/               # 薄宿主：控制器 + 过滤器 + 中间件
│   ├── modules/RuoYi.Modules.Demo/  # 纵向切片模块样板
│   ├── workers/RuoYi.JobWorker/     # Quartz 执行宿主
│   ├── gateways/RuoYi.Gateway/      # YARP 分流网关
│   ├── hosts/RuoYi.AppHost/         # Aspire 开发编排
│   └── tests/                       # 架构门禁 / 单元 / 集成 / 模块测试
├── frontend/admin/               # Vben 5.7 单仓管理端（pnpm workspace 根）
├── db/                           # Quartz 多方言建表脚本 + 调度菜单种子
└── docs/                         # 重构计划与架构决策文档
```

后端分层依赖由 `tests/RuoYi.ArchTests` 强制守护，违规即测试失败。架构约定详见
[backend/AGENTS.md](backend/AGENTS.md)，跨目录导航约定详见 [AGENTS.md](AGENTS.md)。

## 环境要求

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Node.js `^22.18.0 || ^24.0.0`，pnpm `>= 11`
- MySQL 8（默认库 `ry-vue-plus`）
- Redis
- 可选：Docker Desktop（用于 Aspire 一键拉起依赖、运行全量集成测试）
- 可选：RabbitMQ（调度广播 / 消息队列场景）

> 数据库结构由 FreeSql CodeFirst 按显式实体映射自动同步（`UseAutoSyncStructure(true)`，DDL 由各数据库 Provider 生成）。
> 仓库 `db/` 仅保留 Quartz 建表脚本、调度菜单种子与工作流种子数据，不再维护手写业务建表脚本。

## 快速开始

### 后端

在 `backend/` 目录下执行：

```powershell
dotnet build RuoYi.Net.slnx
dotnet run --project src/RuoYi.Api        # http://localhost:5000
dotnet run --project workers/RuoYi.JobWorker
```

默认连接本机 MySQL（`127.0.0.1:3306`，root/root）与 Redis（`127.0.0.1:6379`，密码 `letmein`），
配置见 `src/RuoYi.Api/appsettings.json`。连接为懒加载：缺少依赖时进程可能启动成功，但首个业务请求会失败。

若本机没有 MySQL / Redis，可用 Aspire 编排（需 Docker）：

```powershell
dotnet run --project hosts/RuoYi.AppHost
```

### 前端

在 `frontend/admin/` 目录下执行：

```powershell
pnpm install
pnpm dev                                  # http://localhost:5666
```

开发代理 `/dev-api` 默认指向 Java 源端 `8080`。联调 .NET 后端时，将 `vite.config.ts` 的目标改为
`http://127.0.0.1:5000`（直连 Api）或 `http://127.0.0.1:5014`（经网关）。

### 网关

`backend/gateways/RuoYi.Gateway` 默认监听 `5014`，`DotNetCluster` 指向 `5000`，Java 源端指向 `8080`。
已提交的 `strangler.override.json` 中 `KillSwitch` 为 `true`（全部流量回切 Java），验证 .NET 分流前先改为 `false`。

## 测试与门禁

后端在 `backend/` 下执行，交付前四套测试需全绿：

```powershell
dotnet test tests/RuoYi.ArchTests           # 分层 / 依赖门禁
dotnet test tests/RuoYi.UnitTests
dotnet test tests/RuoYi.Modules.Demo.Tests
# 离线集成测试（不连库 / Docker）：
dotnet test tests/RuoYi.IntegrationTests --filter "FullyQualifiedName~ApiCryptoMiddlewareTests|FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests|FullyQualifiedName~JsonPipelineTests|FullyQualifiedName~PermissionFilterTests|FullyQualifiedName~PushSseTests"
```

前端在 `frontend/admin/` 下执行：

```powershell
pnpm lint
pnpm typecheck
pnpm test:unit
```

全量 `RuoYi.IntegrationTests` 需要 Docker；`TransactionScopeTests` 可通过环境变量 `RUOYI_TEST_MYSQL`
指向本地库，RabbitMQ 相关用例在无 Docker 时自动跳过。

## 文档

| 文档                                                                   | 说明                                             |
| ---------------------------------------------------------------------- | ------------------------------------------------ |
| [AGENTS.md](AGENTS.md)                                                 | 仓库地图与通用约定                               |
| [backend/AGENTS.md](backend/AGENTS.md)                                 | 后端分层、CQRS、事务、模块范式（改动后端前必读） |
| [docs/dotnet10-migration-plan.md](docs/dotnet10-migration-plan.md)     | .NET 10 迁移总纲                                 |
| [docs/layering-refactor-plan.md](docs/layering-refactor-plan.md)       | 分层重构                                         |
| [docs/ddd-refactor-plan.md](docs/ddd-refactor-plan.md)                 | DDD 重构                                         |
| [docs/module-refactor-plan.md](docs/module-refactor-plan.md)           | 模块范式 / 契约归位 / 代码生成（最高优先）       |
| [docs/transaction-refactor-plan.md](docs/transaction-refactor-plan.md) | 事务与生命周期                                   |
| [frontend/admin/README.md](frontend/admin/README.md)                   | 前端说明                                         |

## 约定

- 注释、日志、用户可见错误文案统一使用中文。
- 包版本只写在 `backend/Directory.Packages.props`（CPM），csproj 使用无版本 `<PackageReference>`。
- 前端新增依赖使用 `pnpm add -w`，版本写入 `pnpm-workspace.yaml` 的 `catalog:`。
- 请求统一走 `frontend/admin/src/utils/http`，接口模块放在 `src/api/`。
