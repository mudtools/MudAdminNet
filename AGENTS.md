# AGENTS.md — MudAdmin.Net

RuoYi-Vue-Plus 的 .NET 10/11 + Vue 3 重写（后端 DDD + CQRS + FreeSql，前端 pnpm workspace 三端）。

**本文件只放两类内容：能写成「必须 / 禁止」的硬约束，和违反后哪个门禁会红。** 技术栈、目录树、能力索引、架构说明在 `backend/AGENTS.md` / `backend/README.md` / `frontend/README.md` / `README.md`，不要搬进来 —— 重复即漂移，漂移比缺失更危险。

## 1. 阅读路由

| 改动范围                | 必读                                                                              |
| ----------------------- | --------------------------------------------------------------------------------- |
| 后端任意代码            | `backend/AGENTS.md`（分层 / CQRS / 事务 / 事件），再按能力域读 `docs/需求说明-0X-*.md` |
| 新增后端扩展模块        | `backend/AGENTS.md` §扩展模块范式 + 照抄 `modules/Demo`                             |
| 前端共享包 `packages/*` | §5 + `frontend/README.md` §共享包                                                  |
| 前端 `admin`/`home`/`app` | §5 + 该端 `README.md`                                                            |
| 种子数据 / 配置键       | §6 §7 + `docs/需求说明-01-*.md` §FR-11 / §FR-2                                     |
| 表结构 / 字段           | 实体映射 `EntityMappings.*.cs`；表结构由 CodeFirst 自动同步，**没有手写 DDL 可改**    |

## 2. 命令

后端（cwd = `backend/`）：

```powershell
./tools/gate.ps1                 # 交付门禁：构建 + 全部测试工程 + 离线集成，收尾必须全绿
./tools/gate.ps1 -Profile Full   # 发布前：追加 E2E + 覆盖率阈值 + 代码生成冒烟
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests --filter "FullyQualifiedName~XxxTests"   # 跑单个测试类
dotnet run --project hosts/MudAdmin.Api        # http://localhost:5000
dotnet run --project hosts/MudAdmin.AppHost    # 本机没有 MySQL/Redis 时由 Aspire 拉起依赖
```

前端（cwd = `frontend/`）：

```powershell
pnpm install
pnpm dev:admin        # 5666      pnpm dev:biz  # 5667      pnpm dev:app  # 5668
pnpm lint && pnpm typecheck && pnpm test:unit   # 交付门禁
pnpm gate            # 全量：+ 三端构建 + 体积/产物检查（build:app:native 需先注入完整 HTTPS 的 VITE_API_BASE_URL）
pnpm --dir admin test:unit src/api/__tests__/auth.test.ts   # 跑单个测试文件
```

CI 与本地门禁等价（`.github/workflows/`：backend-gate / frontend-gate / nightly / docker-images），**交付前仍必须在本地跑绿**——CI 只做复核，不能作为「没在本地跑过」的理由。完整清单见 `backend/AGENTS.md` §常用命令 与 `frontend/README.md` §工程门禁。

## 3. 仓库地图

| 路径                                                                  | 职责                                                                     |
| --------------------------------------------------------------------- | ------------------------------------------------------------------------ |
| `backend/framework/`                                                  | 16 个程序集：6 个核心 + 10 个适配器（Documents / Persistence.FreeSql / Caching.Redis / Identity / Platform / Platform.Scheduling / Platform.Storage / Ai / Seeding / Install） |
| `backend/modules/`                                                    | 纵向切片：Demo（范式样板）/ Workflow / DocumentLibrary / AiKnowledge；每模块固定 Api / Core / Jobs 三段 |
| `backend/hosts/`                                                      | Api（Web 宿主）/ JobWorker（Quartz 执行端 mudadmin/QRTZ_）/ AiWorker（AI 索引执行端 mudadmin-ai/QRTZ_AI_）/ Worker（合并执行端）/ AppHost（Aspire 编排） |
| `backend/tests/`                                                      | ArchTests（分层门禁）/ ContractTests（契约门禁）/ UnitTests / IntegrationTests / 4 个模块测试 |
| `backend/tools/`                                                      | `gate.ps1`、`contract-gate.ps1`、`SeedDiff`/`SeedSmoke`、`GenCompileSmoke`、`AiVectorProviderSmoke`、覆盖率阈值 |
| `frontend/{admin,home,app}/`                                          | 管理端 / 业务工作台 / 移动端（Vant + Capacitor）                         |
| `frontend/packages/`                                                  | contracts core foundation stores styles ui shell workflow ai documents markdown selectors |
| `docs/`                                                               | 需求说明 01~06 按能力域；`docs/contracts/*.json` 是前后端共享夹具，**不得移动或删除** |
| `db/quartz/`                                                          | 仅 Quartz 多方言 DDL，`db/` 下不允许出现其他 SQL                         |
| `.github/workflows/`                                                  | CI：backend-gate / frontend-gate / nightly / docker-images               |

## 4. 后端硬约束

- **分层**：`modules/*` 只可引用 SharedKernel / Api.Contracts / Infrastructure.Abstractions；引用适配器或组合根 → `InfrastructureBoundaryTests` 红。核心程序集反向禁止引用 `Modules.*`。
- **CQRS**：需要事务的写命令必须标 `ITransactionalCommand`，不标则事务管道**静默忽略**（最难查的一类 bug）。Query 实现只能放 `*ReadModels`，Application 内禁止出现 `ISelect` 或查询实现。
- **事务**：仓储不得构造注入 `IUnitOfWork`（ArchTests 门禁），保存后调 `AggregateEvents.MarkSaved`；禁止用 `IAdo.Transaction(Action)` 包裹异步代码 —— 线程本地事务在 async 续体里会丢。
- **事件**：领域事件必须有消费者；纯日志/外部 I/O 消费者标 `[SkipInbox]` 并自行保证幂等；跨模块只经 Contracts 集成事件，**禁止直写他模块表**。
- **时间**：禁止 `DateTime.Now` / `DateTime.Today` / `DateTimeOffset.Now`（ArchTests 扫描源码），注入 `TimeProvider`；日历日期在**实体和读模型 DTO 上都**标 `[CalendarDate]`；查询区间用半开 `[begin, end)` + `QueryDateRange`。
- **JSON**：禁止 `new JsonSerializerOptions(...)`，一律用 `JsonDefaults.Web/Storage/LocalFile`（`JsonSerializationArchitectureTests` 扫描）；超过 JS 安全整数的 long 对外必须是字符串，HTTP 与 SSE/Redis 旁路都要。
- **日志**：只用 `[LoggerMessage]` 源生成（CA1848/LOGGEN 门禁），宿主类 `partial` + 内部 `private static partial class Log`；禁止 `logger.LogXxx(...)`。
- **命名**：常量与枚举成员一律 PascalCase（`MaxUserNameLength`），禁止 Java 源端 SCREAMING_SNAKE；导入源端常量**只改符号名，值（缓存键 / 状态值 / 字典类型）保持原样**。
- **持久化**：实体映射显式声明（`EntityMappings.*.cs` / `IEntityMappingContributor`），漏配启动即失败；分页排序必须经 `OrderByMapper` 白名单，禁止把前端字符串直接当列名；Update/Delete 必须叠加 `ApplyDataPermissionAsync`（不可见行等价于不存在，防 IDOR）。
- **API**：Controller 显式返回 `R<T>`（下载与 SSE 端点豁免）；授权过滤器内**禁止抛异常**，走 `context.Result = ObjectResult(R.Fail(...))`；新增控制器必须落入 OpenAPI 6 分组之一（auth / system / resource / workflow / document / tool），否则 ContractTests 红；写操作与业务 GET 都要 `[OperLog]`。
- **依赖**：包版本只写 `backend/Directory.Packages.props`（CPM），csproj 用无版本 `<PackageReference>`。

## 5. 前端硬约束

- **请求**：只走 `@mud/core` 的 `runtime.http`（实现 `packages/core/src/runtime/http.ts`），接口模块放各端 `src/api/`，**不要 new axios 或另起请求实例**。
- **边界**：共享包禁止读 `import.meta.env`、禁止用应用别名 `@/`；APP 禁止依赖 antdv-next、`@mud/shell`、`@mud/ui`、`@mud/workflow/views`。改完跑 `pnpm check:boundaries`。
- **依赖版本**：写 `frontend/pnpm-workspace.yaml` 的 `catalog:`，各 `package.json` 只引用 `catalog:`，不写具体版本；用 `pnpm add -w`。
- **会话**：401 只在「无 refresh_token / 服务端明确拒绝」时清会话，网络/超时/5xx 一律保留（`isSessionInvalidError` 分流，落到 `/500` 而不是登录页）。**禁止写「任何失败都清会话」** —— 开发期后端重启会频繁把人踢下线。
- **续期**：管理端与业务端由 `createTokenRefresher` 在请求前与 SSE 重连前按剩余有效期单飞轮换（Web Locks + BroadcastChannel 跨标签）；APP 关闭运行时续期（`tokenRefresh: false`），由 `app/src/session/controller.ts` 管一次性轮换。
- **平台错误码**：`CLIENT_DISABLED` / `SESSION_REVOKED` / `CLIENT_VERSION_UNSUPPORTED` / `DOMAIN_MISMATCH` / `ENTRY_FORBIDDEN` 的行为映射只在 `createPlatformErrorHandler` 维护，端侧只注入动作。
- **SSE**：令牌走 `Authorization` 请求头，**不进 URL**；`clientid` / `connectionId` 走 Query；`kicked` 只停本页推送，只有 `revoked` 才走登出。
- **标识**：三端 clientId 固定 `mud-admin-2026` / `mud-biz-2026` / `mud-app-2026`；令牌存储键 `mud:${namespace}:*`，不要自造键名。

## 6. 种子数据

- **单一来源**：菜单/字典/参数只以 C# 类实例声明（核心 `InstallSeedData`，模块实现 `IInstallSeedContributor`），禁止新增 `db/seeds/*.sql`（`SeedDataArchitectureTests` 拦截）。
- **声明与落库分离**：模块只声明数据，落库由 Infrastructure 统一执行（`InstallSeedCatalog` 收集 + `ModuleSeedSynchronizer` 校验缺补）。
- **ID 段**：新模块菜单 `>= 1761400000000020000`、字典 `>= 1761602000000000000`、参数 `>= 1761700000000000100`、演示数据 `1761900000000000000~1761900000000000099`；沿用既有段的模块用 `IInstallSeedContributor.IdRange` 自声明，未声明告警、越界拦截。
- **演示数据**：必须带 `Demo` 标记（`MenuSeed`/`DictTypeSeed`/`DictDataSeed`/`DeptSeed`/`PostSeed`），入口只有安装向导勾选与管理端 `POST /system/module-seed/demo-data`；运行期补种 `RunDemoData` 恒为 false —— **永不复活用户删掉的演示数据**。
- **对账**：`backend/tools/SeedDiff`（只读差异报告）、`SeedSmoke`（一次性测试库跑两遍验幂等）。

## 7. 配置

- 新增/删除配置键必须同步 `backend/config.manifest.json`（写清消费方），`ConfigManifestArchitectureTests` 双向校验：叶子键必须登记、登记的键必须真实存在。
- 配置读取只允许 `Configure<T>` + `IOptions<T>`，或启动期一次性 `GetSection(...).Get<T>()`；`configuration["Section:Key"]` 裸读仅限 3 个白名单文件（`ConfigConsumptionArchitectureTests` 守护）。新增配置节必须同时新增 Options 类。
- 跨宿主公共键只写 `backend/appsettings.Shared.json`，宿主文件只放差异键。
- 跨键一致性风险加在 `ConfigConsistencyValidator`（`Error` 拒绝启动 / `Warning` 打日志），不要散落成各处 `LogWarning`。
- 部署形态 `Deployment:Profile`：`Single`（默认）/ `ApiOnly` / `Cluster`（三键齐备否则拒绝启动）。
- 密钥只走部署注入：`Jwt__IssuerSigningKey`（≥32 字节）、`Encryption__Password`、`ApiDecrypt__PrivateKey`。**仓库内不得出现可用密钥，也不存在「关掉校验」的开关。**

## 8. 通用约定与交付定义

- 注释、日志、用户可见错误文案用中文。
- 注释禁止工单号 / 里程碑号 / 文档章节号（`BUG-\d+`、`PRD-\d+`、`迭代 [A-Z]`、`M\d-\d+`、`§\s*\d`）—— `CommentHygieneArchitectureTests` G-1 红；需求语义只留文件级指针（`docs/需求说明-0X-*.md`），不钉章节号。
- 注释禁止装饰线（`// ——`、`// ===`、`// ***`）—— G-2 红；禁止复述本文件与 `backend/AGENTS.md` 已有的门禁规则（改为一行指针），后端注释的位置预算与其余硬规则见 `backend/AGENTS.md`「工程约定 · 注释」—— 人工检查 + PR 模板。
- 不要顺手修无关 warning、无关格式或无关重构来扩大 diff；`dotnet build` 的 400+ warning / 0 error 是既有基线。
- 用例缺环境必须 `Skip.If(...)` 显式跳过，**禁止 `if (!ready) return;` 冒充通过** —— 跳过会进报告，假绿不会。
- 交付 = 门禁全绿：后端 `./tools/gate.ps1`（发布前 `-Profile Full`）；前端 `pnpm lint && pnpm typecheck && pnpm test:unit`，动了构建产物或依赖边界再跑 `pnpm gate`。

## 9. 本文件的维护规则

- 只增删「必须 / 禁止」级规则，并写清违反后哪个门禁会红；说明性内容留在 README。
- 每条规则必须能回答「怎么知道它被违反了」。确实没有门禁的，标注「人工检查」。
- 与 `backend/AGENTS.md` 重复的后端细节以后者为准，本文件只保留跨目录、易踩坑、会静默失败的那几类。
