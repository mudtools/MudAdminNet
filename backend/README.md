# RuoYi.Net 后端

Java **RuoYi-Vue-Plus → .NET 10** 重写后端，采用 DDD + CQRS（Mediator）+ FreeSql 分层架构。
前端位于 [../frontend](../frontend)，跨目录约定见 [../AGENTS.md](../AGENTS.md)。

本文只覆盖后端的构建、运行与结构导航；分层约束、CQRS/事务/模块范式的详细规则见
[AGENTS.md](AGENTS.md)（改动后端前必读）。

## 技术栈

| 领域          | 选型                                                                 |
| ------------- | -------------------------------------------------------------------- |
| 语言 / 运行时 | C# / .NET 10                                                         |
| ORM           | FreeSql（显式实体映射，`UseAutoSyncStructure(true)` 自动同步表结构） |
| CQRS / 事件   | Mediator（源生成器自动发现 Handler）                                 |
| 缓存 / 分布式 | Redis（SE.Redis）+ HybridCache 二级缓存                              |
| 认证          | JWT + Redis 会话 + BCrypt（兼容 hutool `$2a$` 存量哈希）             |
| 调度          | Quartz.NET（Api 管理端 / JobWorker 执行端双宿主）                    |
| 推送          | SSE + Redis Pub/Sub 跨节点广播                                       |
| 校验          | FluentValidation（用例级管道）                                       |
| 网关          | YARP 绞杀者分流                                                      |
| 日志          | Serilog                                                              |

## 解决方案结构

```
RuoYi.Net.slnx
├── src/
│   ├── RuoYi.SharedKernel/     # 领域原语 + R<T>/PageResult + 标记特性（零 Web 框架依赖）
│   ├── RuoYi.Api.Contracts/    # 跨模块契约：DTO / 端口 / 集成事件 / 调度抽象
│   ├── RuoYi.Domain/           # 系统域聚合（System/Tool/Shared）
│   ├── RuoYi.Application/      # 用例：Command/Query + Handler + 管道 Behaviors
│   ├── RuoYi.Infrastructure/   # 端口实现：FreeSql/Redis/Quartz/Identity/Excel/OSS/通知/读模型
│   └── RuoYi.Api/              # 薄宿主：MVC 控制器 + 认证/过滤器/中间件 + 组合根
├── modules/RuoYi.Modules.Demo/ # 纵向切片模块样板（新增模块照此范式）
├── workers/RuoYi.JobWorker/    # Quartz 执行宿主
├── gateways/RuoYi.Gateway/     # YARP 分流网关
├── hosts/RuoYi.AppHost/        # Aspire 开发编排
├── tests/                      # ArchTests / UnitTests / IntegrationTests / Modules.Demo.Tests
└── tools/Probe/                # 排查用小工具
```

依赖方向由 [tests/RuoYi.ArchTests](tests/RuoYi.ArchTests) 强制：

```
SharedKernel
   ├── Api.Contracts ──┐
   └── Domain ─────────┘
          └── Application
                  └── Infrastructure
                          └── RuoYi.Api / JobWorker（宿主）+ RuoYi.Modules.*
```

## 环境要求

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- MySQL 8（默认库 `ry-vue-plus`）
- Redis
- 可选：Docker Desktop（Aspire 编排依赖 / 全量集成测试）
- 可选：RabbitMQ（调度广播与消息队列）

> 仓库 `../db/` 仅包含 Quartz 多方言建表脚本与调度菜单种子，**没有业务建表脚本**；
> 业务表结构由 FreeSql CodeFirst 按显式实体映射自动同步（`UseAutoSyncStructure(true)`，DDL 由各数据库 Provider 生成）。

## 构建与运行

以下命令均在 `backend/` 目录下执行：

```powershell
dotnet build RuoYi.Net.slnx

dotnet run --project src/RuoYi.Api          # http://localhost:5000
dotnet run --project workers/RuoYi.JobWorker
```

默认配置见 [src/RuoYi.Api/appsettings.json](src/RuoYi.Api/appsettings.json)：

| 配置节       | 默认值                                        |
| ------------ | --------------------------------------------- |
| `FreeSql`    | MySQL `127.0.0.1:3306/ry-vue-plus`，root/root |
| `Redis`      | `127.0.0.1:6379`，密码 `letmein`              |
| `Jwt`        | Issuer/Audience 均为 `ruoyi`                  |
| `Scheduling` | Api 为 `ManageOnly` 管理端                    |

FreeSql / Redis 为懒连接：本机缺少依赖时进程可能启动成功，但首个业务请求会失败。

本机没有 MySQL / Redis 时，用 Aspire 一键拉起依赖与服务（需 Docker）：

```powershell
dotnet run --project hosts/RuoYi.AppHost
```

AppHost 会启动 MySQL 8.4、Redis 7.4、RabbitMQ 4.1，并编排 Api、JobWorker 与 Gateway。

## 网关

`gateways/RuoYi.Gateway` 默认监听 `5014`：

- `DotNetCluster` → `http://localhost:5000`（本仓库 Api）
- `JavaCluster` → `http://localhost:8080`（Java 存量源端）
- 已提交的 [strangler.override.json](gateways/RuoYi.Gateway/strangler.override.json) 中 `KillSwitch: true` 会把全部流量回切 Java；验证 .NET 分流前先改为 `false`。

## 测试

```powershell
dotnet test tests/RuoYi.ArchTests           # 分层 / 依赖门禁，收尾必须全绿
dotnet test tests/RuoYi.UnitTests
dotnet test tests/RuoYi.Modules.Demo.Tests  # 模块测试随模块走
# 离线集成测试（不连库 / Docker）：
dotnet test tests/RuoYi.IntegrationTests --filter "FullyQualifiedName~ApiCryptoMiddlewareTests|FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests|FullyQualifiedName~JsonPipelineTests|FullyQualifiedName~PermissionFilterTests|FullyQualifiedName~PushSseTests"
```

- 全量 `RuoYi.IntegrationTests` 需要 Docker。
- `TransactionScopeTests` 可通过环境变量 `RUOYI_TEST_MYSQL` 指向本地库。
- RabbitMQ 相关用例在无 Docker 时自动跳过。

## 工程约定

- 包版本只写在 [Directory.Packages.props](Directory.Packages.props)（CPM），csproj 使用无版本 `<PackageReference>`。
- 注释、日志、用户可见错误文案使用中文；file-scoped namespace、`sealed`、Command/Query 用 `sealed record`。
- 交付门槛：ArchTests / UnitTests / Modules.Demo.Tests / 离线 IntegrationTests 四套全绿。
- `dotnet build` 存在既有 warning（`TreatWarningsAsErrors=false`），不要顺手修复无关 warning 扩大 diff。

## 扩展模块

新增模块 = `modules/RuoYi.Modules.{Module}/` 程序集，纵向自包含 `Domain/`、`Dtos/`、`Application/`、
`Persistence/`、`ReadModels/`、`Notifications/`、`Controllers/` 与 `{Module}Module.cs`。
宿主接线三处：csproj ProjectReference、模块清单 `moduleAssemblies`、调用模块装配扩展。
完整范式与代码生成（`/tool/gen`）说明见 [AGENTS.md](AGENTS.md)。

## 文档

按序阅读，冲突时取后者细则：

1. [docs/dotnet10-migration-plan.md](../docs/dotnet10-migration-plan.md) — 迁移总纲
2. [docs/layering-refactor-plan.md](../docs/layering-refactor-plan.md) — 分层
3. [docs/ddd-refactor-plan.md](../docs/ddd-refactor-plan.md) — DDD
4. [docs/module-refactor-plan.md](../docs/module-refactor-plan.md) — 模块范式 / 契约归位 / 代码生成（最高优先）
5. [docs/transaction-refactor-plan.md](../docs/transaction-refactor-plan.md) — 事务与生命周期
