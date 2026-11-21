# AGENTS.md — RuoYi.Net

Java **RuoYi-Vue-Plus** 的 .NET 10 + Vue 3 重写。后端硬约束（分层 / CQRS / 事务 / 模块范式）先读 **`backend/AGENTS.md`**，改后端前必读；本文只覆盖跨目录导航与易踩的坑。

## 仓库地图

| 路径              | 说明                                                                                                                                                                                                  |
| ----------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `backend/`        | .NET 10 解决方案 `RuoYi.Net.slnx`：`src/` 核心分层、`modules/` 扩展模块、`workers/` 调度执行端、`gateways/` YARP 绞杀者网关、`hosts/` Aspire 编排                                                     |
| `frontend/admin/` | Vben 5.7 单仓版管理端（antdv-next + alova），pnpm workspace 根                                                                                                                                        |
| `frontend/home/`  | 空占位（仅一个空 readme），没有可改代码                                                                                                                                                               |
| `db/`             | Quartz 多方言建表脚本（`db/quartz/`）。安装种子数据统一以 C# 类实例定义在 `RuoYi.Infrastructure/Install` 与各模块的 `IInstallSeedContributor` 中，不再维护种子 SQL；业务表结构由 FreeSql CodeFirst（`UseAutoSyncStructure(true)`）按显式实体映射自动同步，不再维护手写建表脚本 |
| `docs/`           | 重构计划；`module-refactor-plan.md` 优先级最高，索引见 `backend/AGENTS.md`                                                                                                                            |

## 后端

命令在 `backend/` 下执行；在仓库根执行时给路径加 `backend/` 前缀（如 `dotnet test backend/tests/RuoYi.ArchTests`）。

```powershell
dotnet build RuoYi.Net.slnx
dotnet test tests/RuoYi.ArchTests          # 分层/依赖门禁，收尾必须全绿
dotnet test tests/RuoYi.ContractTests      # 契约门禁：OpenAPI schema diff + 黄金报文
dotnet test tests/RuoYi.UnitTests
dotnet test tests/RuoYi.Modules.Demo.Tests
dotnet test tests/RuoYi.Modules.Workflow.Tests
# 离线集成测试（不连库/Docker）：
dotnet test tests/RuoYi.IntegrationTests --filter "FullyQualifiedName~ApiCryptoMiddlewareTests|FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests|FullyQualifiedName~JsonPipelineTests|FullyQualifiedName~PermissionFilterTests|FullyQualifiedName~PushSseTests|FullyQualifiedName~SseClientLifecycleTests|FullyQualifiedName~SseSessionConcurrencyTests|FullyQualifiedName~AuthenticationExtensionsTests|FullyQualifiedName~CurrentUserScopeMiddlewareTests|FullyQualifiedName~SensitivePipelineTests|FullyQualifiedName~RepeatSubmitMiddlewareTests|FullyQualifiedName~DateTimePipelineTests|FullyQualifiedName~OperLogMiddlewareTests|FullyQualifiedName~WebPipelineTests|FullyQualifiedName~ForwardedHeadersTests|FullyQualifiedName~ClientIdCheckMiddlewareTests"

dotnet run --project src/RuoYi.Api          # http://localhost:5000
dotnet run --project workers/RuoYi.JobWorker
```

- 数据库/缓存连接**不预置**：首次启动进入安装向导（`/install`），写入 `appsettings.Install.json`（Api 与 JobWorker 共用同一份加载逻辑），或由环境变量 `FreeSql__ConnectionString` / `Redis__Configuration` 托管。FreeSql/Redis 是懒连接，缺依赖时进程可能能启动但首个业务请求失败；本机没有这些服务就用 `dotnet run --project hosts/RuoYi.AppHost`，由 Aspire + Docker 拉起 MySQL/Redis/RabbitMQ。
- 本地开发必须由 `appsettings.Development.json` 提供 JWT 开发密钥（生产由环境变量 `Jwt__IssuerSigningKey` 注入，≥32 字节）；配置治理约束见 `docs/config-governance-remediation-plan.md`。
- 全量 `RuoYi.IntegrationTests` 需要 Docker；`TransactionScopeTests` 可用环境变量 `RUOYI_TEST_MYSQL` 指向本地库，RabbitMQ 用例在无 Docker 时自动跳过。
- `dotnet build` 当前有 400+ 既有 warning、0 error（`TreatWarningsAsErrors=false`）；不要顺手修无关 warning 而扩大 diff。
- 包版本只写在 `backend/Directory.Packages.props`（CPM），csproj 用无版本 `<PackageReference>`。
- FreeSql 配置为 `UseAutoSyncStructure(true)`：表/列/索引按显式实体映射自动同步，DDL 由各数据库 Provider 生成。

## 网关

- `backend/gateways/RuoYi.Gateway` 默认监听 5014，`DotNetCluster` 指向 5000、Java 源端 8080。
- 仓库**只带** `strangler.override.sample.json`（`KillSwitch: false`，不参与启动）；`strangler.override.json` 由部署侧按需放置并热更新。`ArchTests.StranglerConfigArchitectureTests` 阻止把 `KillSwitch=true` 的覆盖文件提交进仓库。启动首行日志打印 `KillSwitch` 生效值与来源（覆盖文件 / 主配置），`GET /gateway/strangler` 同样返回 `killSwitchSource`。

## 前端

```powershell
pnpm install        # 不提交 pnpm-lock.yaml（.gitignore 已忽略）
pnpm dev            # http://localhost:5666
pnpm typecheck
pnpm lint           # prettier + eslint + stylelint 并行检查；pnpm format 自动修复
pnpm test:unit
pnpm vitest run --dom src/utils/__tests__/util.test.ts   # 单个测试
```

- 要求 Node `^22.18 || ^24`、pnpm `>= 11`（`packageManager` 固定 pnpm@11.2.2）；`preinstall` 强制使用 pnpm。
- 这是 pnpm workspace 根：新增/升级依赖用 `pnpm add -w`，版本写进 `pnpm-workspace.yaml` 的 `catalog:`；`package.json` 里统一是 `catalog:` 引用，不要直接写版本。
- 开发代理 `/dev-api` 默认指向 **Java 源端 8080**（`vite.config.ts`）。联调 .NET 时改为 `http://127.0.0.1:5000`（直连 Api）或 `http://127.0.0.1:5014`（经网关）。
- 请求统一走 `src/utils/http`（alova + axios adapter，含 JWT、加解密、401 登出）；接口模块放 `src/api/`，不要另起 axios 实例。

## 种子数据规范

- **单一来源**：菜单/字典/参数只以 C# 类实例定义（核心 `InstallSeedData`，模块实现 `IInstallSeedContributor`）；禁止新增 `db/seeds/*.sql`。
- **声明与落库分离**：模块只声明数据，Domain 实体由 Infrastructure 统一落库（`InstallSeedCatalog` 收集、`ModuleSeedSynchronizer` 校验+缺补）。
- **ID 段**：核心菜单 `< 1761400000000020000`；新模块菜单从 `1761400000000020000` 起，字典从 `1761602000000000000` 起，参数从 `1761700000000000100` 起。沿用源端既有段的模块（Workflow 固定 `1761400000000011500~1761400000000012000`、字典 `2100~2200`）用 `IInstallSeedContributor.IdRange` 自己声明；越界会被校验拦截。
- **运行期补种**：`Seeds:AutoSync`（默认 true）启动后自动缺补；`Seeds:DisableOrphanedMenus`（默认 true）模块裁剪后停用其菜单而不删除（`sys_module_seed.disabled` 打标，重新启用后自动恢复 `status=0`）；管理端入口 `POST /system/module-seed/sync`，页面 `system/module-seed`，登记表 `sys_module_seed`。
- **门禁**：`ArchTests.SeedDataArchitectureTests` 阻止重新提交 `db/seeds/*.sql`（`db` 下只允许 `db/quartz` 的 DDL）。
- **对账/冒烟**：`backend/tools/SeedDiff`（只读差异报告，不写库）、`backend/tools/SeedSmoke`（在一次性测试库跑两遍种子验证幂等）。

## 配置约定

- **新增/删除配置键必须同步 `backend/config.manifest.json`**（写清消费方），门禁 `ArchTests.ConfigManifestArchitectureTests` 双向校验：配置文件叶子键必须登记、登记的键必须真实存在、`role=base` 条目必须有 consumer。格式与取舍见 `docs/config-manifest.md`。
- 启动自检 `ConfigConsistencyValidator`（`RuoYi.Infrastructure/Configuration`）在 Api 与 JobWorker 同时执行：`Error` 直接拒绝启动，`Warning` 打印后继续。新增"跨键组合"风险优先加在这里，不要散落到各处 `LogWarning`。
- 部署形态用 `Deployment:Profile` 表述：`Single`（默认）/ `ApiOnly`（无执行端）/ `Cluster`（要求 AdoStore + Redis 实例注册 + RabbitMQ 广播三键齐备，否则拒绝启动）。

## 通用约定

- 注释、日志、用户可见错误文案用中文。
- 仓库没有 CI 配置：本地门禁就是唯一把关，交付前后端跑后端全部测试套件（ArchTests / ContractTests / UnitTests / Modules.Demo.Tests / Modules.Workflow.Tests / 离线 IntegrationTests），前端跑 `lint` + `typecheck` + `test:unit`。
