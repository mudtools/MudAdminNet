# AGENTS.md — MudAdmin.Net

Java **RuoYi-Vue-Plus** 的 .NET 10 + Vue 3 重写。后端硬约束（分层 / CQRS / 事务 / 模块范式）先读 **`backend/AGENTS.md`**，改后端前必读；本文只覆盖跨目录导航与易踩的坑。

## 仓库地图

| 路径                     | 说明                                                                                                                                                                                                  |
| ------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `backend/`               | .NET 10 解决方案 `MudAdmin.slnx`：`framework/` 框架与适配器层、`modules/` 扩展模块、`hosts/` 宿主（Api / JobWorker / AppHost 开发编排）                                                     |
| `frontend/`              | pnpm workspace 根；根脚本在 `package.json`，成员与 catalog 在 `pnpm-workspace.yaml`                                                                                                                   |
| `frontend/admin/`        | 管理端 `@mud/admin-web`：基于 bell-plus / Vben 5.7 演进，antdv-next + alova                                                                                                                          |
| `frontend/home/`         | 业务工作台 `@mud/biz-web`：面向业务用户，复用 PC 共享包                                                                                                                                               |
| `frontend/app/`          | 移动端 `@mud/mobile-app`：Vant + Capacitor，同时构建 H5 与原生包                                                                                                                                       |
| `frontend/packages/`     | 共享包：`contracts`、`core`、`foundation`、`stores`、`styles`、`ui`、`shell`、`workflow`、`ai`、`documents`（移动端页面骨架样式在 `styles` 的 `mobile.css`；原 `mobile-ui` 包已按 D4 删除）                          |
| `frontend/internal/`     | workspace 内部配置：ESLint / Stylelint / TypeScript / Vite 配置                                                                                                                                        |
| `frontend/scripts/`      | workspace 级 lint、测试、边界检查、产物检查与部署脚本                                                                                                                                                 |
| `db/`                    | Quartz 多方言建表脚本（`db/quartz/`）。安装种子数据统一以 C# 类实例定义在 `MudAdmin.Infrastructure/Install` 与各模块的 `IInstallSeedContributor` 中，不再维护种子 SQL；业务表结构由 FreeSql CodeFirst（`UseAutoSyncStructure(true)`）按显式实体映射自动同步，不再维护手写建表脚本 |
| `docs/`                  | 模块化需求说明（系统基础设施 / 组织机构权限 / 工作流 / 文档管理 / AI / AI 知识库）；架构骨架仍以 `backend/AGENTS.md` 为准                                                                              |

## 后端

命令在 `backend/` 下执行；在仓库根执行时给路径加 `backend/` 前缀（如 `dotnet test backend/tests/MudAdmin.ArchTests`）。

```powershell
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests          # 分层/依赖门禁，收尾必须全绿
dotnet test tests/MudAdmin.ContractTests      # 契约门禁：OpenAPI schema diff + 黄金报文
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
# 离线集成测试（不连库/Docker）：
dotnet test tests/MudAdmin.IntegrationTests --filter "FullyQualifiedName~ApiCryptoMiddlewareTests|FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests|FullyQualifiedName~JsonPipelineTests|FullyQualifiedName~PermissionFilterTests|FullyQualifiedName~PushSseTests|FullyQualifiedName~SseClientLifecycleTests|FullyQualifiedName~SseSessionConcurrencyTests|FullyQualifiedName~AuthenticationExtensionsTests|FullyQualifiedName~CurrentUserScopeMiddlewareTests|FullyQualifiedName~SensitivePipelineTests|FullyQualifiedName~RepeatSubmitMiddlewareTests|FullyQualifiedName~DateTimePipelineTests|FullyQualifiedName~OperLogMiddlewareTests|FullyQualifiedName~WebPipelineTests|FullyQualifiedName~ForwardedHeadersTests|FullyQualifiedName~ClientIdCheckMiddlewareTests"

dotnet run --project hosts/MudAdmin.Api          # http://localhost:5000
dotnet run --project hosts/MudAdmin.JobWorker
```

- 数据库/缓存连接**不预置**：首次启动进入安装向导（`/install`），写入 `appsettings.Install.json`（Api 与 JobWorker 共用同一份加载逻辑），或由环境变量 `FreeSql__ConnectionString` / `Redis__Configuration` 托管。单机模式安装完成后自动热加载连接配置（无需重启 Api；JobWorker 仍需重启），见 `docs/需求说明-01-系统基础设施.md` §FR-1.12。FreeSql/Redis 是懒连接，缺依赖时进程可能能启动但首个业务请求失败；本机没有这些服务就用 `dotnet run --project hosts/MudAdmin.AppHost`，由 Aspire + Docker 拉起 MySQL/Redis/RabbitMQ。
- 本地开发必须由 `appsettings.Development.json` 提供 JWT 开发密钥（生产由环境变量 `Jwt__IssuerSigningKey` 注入，≥32 字节）；配置治理约束见 `docs/需求说明-01-系统基础设施.md` §FR-2。
- 全量 `MudAdmin.IntegrationTests` 需要 Docker；`TransactionScopeTests` 可用环境变量 `MUDADMIN_TEST_MYSQL` 指向本地库，RabbitMQ 用例在无 Docker 时自动跳过。
- `dotnet build` 当前有 400+ 既有 warning、0 error（`TreatWarningsAsErrors=false`）；不要顺手修无关 warning 而扩大 diff。
- 包版本只写在 `backend/Directory.Packages.props`（CPM），csproj 用无版本 `<PackageReference>`。
- FreeSql 配置为 `UseAutoSyncStructure(true)`：表/列/索引按显式实体映射自动同步，DDL 由各数据库 Provider 生成。

## 前端

命令在 `frontend/` workspace 根执行：

```powershell
pnpm install                    # 不提交 pnpm-lock.yaml（.gitignore 已忽略）
pnpm dev:admin                  # 管理端，http://localhost:5666
pnpm dev:biz                    # 业务工作台，http://localhost:5667
pnpm dev:app                    # 移动 H5，http://localhost:5668
pnpm build:admin
pnpm build:biz
pnpm build:app:h5
pnpm build:app:native           # 必须先注入完整 HTTPS 地址 VITE_API_BASE_URL
pnpm cap:sync                   # 同步到已有 Capacitor 原生工程
pnpm typecheck                  # 递归检查所有子包
pnpm lint                       # 边界 / 重复 / API 漂移检查 + prettier + eslint + stylelint
pnpm format                     # 自动修复
pnpm test:unit                  # 结构检查 + 门禁脚本测试 + 各包单元测试
pnpm check:boundaries           # 共享包与 APP 依赖边界门禁
pnpm --dir admin test:unit src/api/__tests__/auth.test.ts   # 管理端单文件测试
```

- 要求 Node `^22.18.0 || ^24.0.0`、pnpm `>= 11.0.0`；根 `package.json` 的 `packageManager` 固定为 pnpm@12.21.0，统一使用 pnpm。
- workspace 成员为 `admin`、`home`、`app`、`packages/*`、`internal/*`、`internal/lint-configs/*`、`scripts/*`。新增/升级依赖用 `pnpm add -w`，版本写进 `frontend/pnpm-workspace.yaml` 的 `catalog:`；各 `package.json` 统一引用 `catalog:`，不要直接写版本。
- 三端开发代理均使用 `/dev-api` 前缀并指向 `http://127.0.0.1:5000`；APP 可用 `VITE_DEV_API_PROXY` 覆盖。生产基址分别为管理端 `/admin/`、业务端 `/biz/`、移动 H5 `/m/`，默认 API 前缀为 `/prod-api`；原生包改用完整 HTTPS API 地址。
- 请求实现统一在 `frontend/packages/core/src/runtime/http.ts`，类型与导出配置在 `@mud/contracts/http`，加密算法在 `@mud/foundation`。管理端从 `@/runtime` 使用 `runtime.http`；业务端直接用 `runtime.http`；APP 通过 `createMobileApi(runtime.http)` 封装。接口模块放各端 `src/api/`，不要另起 axios 实例。
- 访问令牌与刷新令牌由 `@mud/core` 的 `RuntimeSession` 按 namespace 隔离，存储键为 `mud:${namespace}:access-token` / `access-expires-at` / `refresh-token` / `refresh-expires-at`（有效期存本地绝对毫秒时间戳）。请求头使用 `Authorization: Bearer`、`ClientID`、`X-Client-Version`。SSE 令牌不进 URL，`clientid`/`connectionId` 走 Query。管理端与业务端在登录/票据兑换时落地完整令牌集合（`accessStore.applyLoginResult`），运行时由 `createTokenRefresher` 负责续期：请求发出前与 SSE 退避重连前按剩余有效期主动调用 `/auth/refresh` 一次性轮换（单飞 + Web Locks + BroadcastChannel 跨标签同步），续期成功回调各端 accessStore 以驱动 SSE 用新令牌重连。401 只在「无 refresh_token / 服务端明确拒绝」时才清会话；网络、超时、5xx 一律保留会话，`SESSION_TOKEN_ROTATED` 表示令牌刚被其他标签轮换、重试即可。APP 的 refresh token 由 `frontend/app/src/session/controller.ts` 管理（`tokenRefresh: false` 关闭运行时续期，避免与一次性 refresh_token 争用），401 先调 `/auth/refresh` 轮换（成功后重载页面重放请求），刷新失败才清会话。
- 路由守卫加载菜单/用户信息失败时**按错误类型分流**（`@mud/core` 的 `isSessionInvalidError`）：只有 `UnauthorizedException` 或 401 业务码才清令牌回登录页；网络/服务端异常保留登录态并落到 `/500`（`InternalError` 核心路由，页面自带刷新重试）。禁止再写「任何失败都清会话」——开发期后端重启/代理抖动会因此频繁把人踢下线。
- 平台级错误码（`CLIENT_DISABLED` / `SESSION_REVOKED` / `CLIENT_VERSION_UNSUPPORTED` / `DOMAIN_MISMATCH` / `ENTRY_FORBIDDEN`）的行为映射只在 `@mud/core` 的 `createPlatformErrorHandler` 里维护，三端在 bootstrap 注入「清会话回登录页 / 跳 403 / 停留提示」的具体动作。
- 三端 clientId 分别为 `mud-admin-2026`、`mud-biz-2026`、`mud-app-2026`；登录/登出走 `/auth/login`、`/auth/logout`，跨端授权票据走 `/auth/entry/ticket` 与 `/auth/entry/exchange`。
- 共享包禁止读取 `import.meta.env` 或使用应用别名 `@/`；APP 禁止依赖 antdv-next、`@mud/shell`、`@mud/ui`、`@mud/workflow/views` 等 PC UI 包。修改共享依赖后运行 `pnpm check:boundaries`。

## 种子数据规范

- **单一来源**：菜单/字典/参数只以 C# 类实例定义（核心 `InstallSeedData`，模块实现 `IInstallSeedContributor`）；禁止新增 `db/seeds/*.sql`。
- **声明与落库分离**：模块只声明数据，Domain 实体由 Infrastructure 统一落库（`InstallSeedCatalog` 收集、`ModuleSeedSynchronizer` 校验+缺补）。
- **ID 段**：核心菜单 `< 1761400000000020000`；新模块菜单从 `1761400000000020000` 起，字典从 `1761602000000000000` 起，参数从 `1761700000000000100` 起。沿用源端既有段或已占用新模块段的模块用 `IInstallSeedContributor.IdRange` 自己声明（Workflow 固定菜单 `1761400000000011500~1761400000000012000`、字典 `2100~2200`；DocumentLibrary 固定菜单 `1761400000000020000~1761400000000022000`、字典预留 `1761602000000000000~1761602000000001000`）；未声明会告警“未在 ID 段分配表登记”，越界会被校验拦截。
- **运行期补种**：`Seeds:AutoSync`（默认 true）启动后自动缺补；`Seeds:DisableOrphanedMenus`（默认 true）模块裁剪后停用其菜单而不删除（`sys_module_seed.disabled` 打标，重新启用后自动恢复 `status=0`）；管理端入口 `POST /system/module-seed/sync`，页面 `system/module-seed`，登记表 `sys_module_seed`。
- **演示数据**：用 `Demo` 标记声明（`MenuSeed`/`DictTypeSeed`/`DictDataSeed`/`DeptSeed`/`PostSeed`），由 `DemoDataSeeder` 写入；入口只有两个——安装向导勾选（`InstallExecuteBo.DemoData`，默认 false）与管理端 `POST /system/module-seed/demo-data`。运行期自动补种/手工同步的 `RunDemoData` 恒为 false，**永不补演示数据**（否则用户删除后会被复活）。演示数据专用 ID 段 `1761900000000000000~1761900000000000099`，规则见 `docs/需求说明-01-系统基础设施.md` §FR-11。
- **门禁**：`ArchTests.SeedDataArchitectureTests` 阻止重新提交 `db/seeds/*.sql`（`db` 下只允许 `db/quartz` 的 DDL）。
- **对账/冒烟**：`backend/tools/SeedDiff`（只读差异报告，不写库）、`backend/tools/SeedSmoke`（在一次性测试库跑两遍种子验证幂等）。

## 配置约定

- **新增/删除配置键必须同步 `backend/config.manifest.json`**（写清消费方），门禁 `ArchTests.ConfigManifestArchitectureTests` 双向校验：配置文件叶子键必须登记、登记的键必须真实存在、`role=base` 条目必须有 consumer。格式与取舍见 `docs/需求说明-01-系统基础设施.md` §FR-2.3。
- 启动自检 `ConfigConsistencyValidator`（`MudAdmin.Infrastructure/Configuration`）在 Api 与 JobWorker 同时执行：`Error` 直接拒绝启动，`Warning` 打印后继续。新增"跨键组合"风险优先加在这里，不要散落到各处 `LogWarning`。
- 部署形态用 `Deployment:Profile` 表述：`Single`（默认）/ `ApiOnly`（无执行端）/ `Cluster`（要求三键齐备否则拒绝启动：`Scheduling:UseAdoStore=true` + `Scheduling:InstanceRegistry=Redis` + `Scheduling:Broadcast:Transport=RabbitMQ`）。

## 通用约定

- 注释、日志、用户可见错误文案用中文。
- 仓库没有 CI 配置：本地门禁就是唯一把关，交付前后端跑后端全部测试套件（ArchTests / ContractTests / UnitTests / Modules.Demo.Tests / Modules.Workflow.Tests / 离线 IntegrationTests），前端跑 `lint` + `typecheck` + `test:unit`。
