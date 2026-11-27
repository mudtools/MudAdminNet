# 安装完成后热更新配置 — 实施计划

> 状态：方案评审稿（本轮不落地代码）  
> 关联：`docs/install-wizard-prd.md`、`backend/AGENTS.md`、`docs/config-manifest.md`

## 0\. 目标与边界

**目标**：单机部署（`Mode == "single"`，向导写 `appsettings.Install.json`）执行完安装向导后，**Api 进程不重启**即可：

1.  `IConfiguration` 读到新连接串；
2.  运行期 `IFreeSql` / `IConnectionMultiplexer` 指向新数据库与缓存；
3.  种子/唯一索引/内置客户端同步等启动期动作自动补齐；
4.  `/health/ready` 立即转为 Healthy；
5.  完成页 `requiresRestart=false`，可直接用管理员账号登录。

**明确不覆盖**（需在 PRD 与完成页文案中如实说明）：

-   JobWorker 独立进程：它只在启动时读配置，需重启或在安装完成后再启动；
-   Api 进程内 Quartz 的 RAMJobStore → AdoJobStore 切换：`AddQuartz` 在 builder 期固定 Store，不可热更；
-   `Deployment:Profile=Cluster` 多实例：其余实例不受本进程热更影响，仍走滚动更新。

**核心判断**：现有实现的三处硬阻塞是「配置源未注册/不监听」「FreeSql 在注册期 Bind 死」「无运行期连接替换入口」。改造围绕这三点，不重建 DI 容器。

* * *

## 1\. 逐文件改造点

### P0-1 配置源：`backend/framework/MudAdmin.Infrastructure/Configuration/ConfigFileExtensions.cs`

现状问题（两个）：

-   文件不存在 → `ResolveOptional` 返回 `null` → **配置源压根不 Add**，装完也拿不到；
-   搜索顺序（`AppContext.BaseDirectory` → contentRoot → cwd）与 `InstallOptions.ConfigFile = Path.Combine(contentRoot, ...)` **可能不是同一个文件**（`dotnet run` 时 BaseDirectory 在 `bin/Debug/net10.0`，contentRoot 在项目目录）。热更新会把这个不一致放大成「写 A 文件、监听 B 文件」。

改造：

1.  新增 `public static string ResolveInstallConfigPath(string? contentRoot)`：以 contentRoot 为首选，返回**绝对路径**（文件不存在也返回），供 `AddMudAdminInstallConfiguration` 与 `InstallExtensions` 共用，保证「写」和「读」是同一个路径。
    
2.  `AddMudAdminInstallConfiguration`：
    
    -   `configuration.AddJsonFile(ResolveInstallConfigPath(contentRoot), optional: true, reloadOnChange: true);`
    -   保留 `configuration.AddEnvironmentVariables();` 在末尾（不破坏「文件 < 环境变量」优先级）。
    -   注意 `AddEnvironmentVariables()` 的 `EnvironmentVariablesConfigurationProvider.Load()` 每次 `Reload()` 都会重读进程环境变量，所以**显式 Reload 可让环境变量源也生效**，不要误判为「环境变量不能热更」。
3.  `AddMudAdminSharedConfiguration` 保持 `ReloadOnChange = false`（公共节不参与安装）。
    
4.  新增扩展：
    
    ```csharp
    public static bool TryReloadMudAdminConfiguration(this IConfiguration configuration, ILogger logger)
    
    ```
    
    `(configuration as IConfigurationRoot)?.Reload()`，异常捕获后 `LogWarning` 并返回 false（不阻断安装，交给 Verify 判定）。
    

### P0-2 FreeSql 懒绑定 + 空串不固化 + 可替换句柄

涉及：`PersistenceServiceCollectionExtensions.cs`、`FreeSqlConfigurator.cs`

1.  `PersistenceServiceCollectionExtensions.AddMudAdminPersistence`：
    -   删除 `AddMudAdminFreeSql(options => configuration.GetSection("FreeSql").Bind(options), ...)` 的重复绑定；
    -   只保留 `services.Configure<FreeSqlOptions>(configuration.GetSection("FreeSql"))` 作为唯一来源；
    -   改为 `services.AddMudAdminFreeSql(postBuild: postBuild, moduleAssemblies: moduleAssemblies);`。
2.  `FreeSqlConfigurator.AddMudAdminFreeSql`：
    -   **保留现有 `Action<FreeSqlOptions>? configure` 参数**（UnitTests/ContractTests 可能直接调用，不能破公共契约）。若 `configure != null` 则 `services.AddOptions<FreeSqlOptions>().Configure(configure)`，不再在方法体里 `configure?.Invoke(options)` 并长期持有。
        
    -   keyed singleton 工厂内改为：
        
        ```csharp
        var current = sp.GetRequiredService<IOptionsMonitor<FreeSqlOptions>>().CurrentValue;
        
        ```
        
        从库判定 `SlaveEnabled && SlaveConnectionString` 同样用 `current`（在工厂内），否则装完改了从库不生效。
        
    -   `Build` 入口加空串保护：`ConnectionString` 为空 → 抛 `InvalidOperationException("尚未配置数据库连接（FreeSql:ConnectionString）：请先完成首次安装向导，或由运维在部署配置中填写")`。**singleton 工厂抛异常不会被 DI 缓存**，下次解析自动重试 —— 这正是「装前被 `/health/ready` 提前命中也不污染实例」的关键。
        
    -   保留 `UnitOfWorkManager`（Scoped）与默认 `IFreeSql`（Scoped）工厂不变，它们从 keyed singleton 取。
        
3.  新增 `FreeSqlHandle`（单例，放在 `Persistence` 下）：
    -   持有 `IFreeSql? Current` + `long Version`；
    -   `Swap(Func<IFreeSql> factory)`：`lock` 下构建新实例 → 原子替换 → 旧实例交给 `DeferredDisposer`（引用计数 + 30s 延迟 Dispose，避免在途请求撞 `ObjectDisposedException`）；
    -   Scoped `IFreeSql` / `UnitOfWorkManager` / `ReadOnlyDatabase` **改为从 Handle 取当前实例**，不再直接吃 keyed singleton；
    -   保留 keyed raw/slave 注册（ArchTests 的白名单约束不变），Handle 只是在其上包一层。

### P0-3 Redis 可替换

涉及：`LazyConnectionMultiplexer.cs`、`CachingServiceCollectionExtensions.cs`

1.  `LazyDispatchProxy` 增加：
    -   `internal void Swap(Func<IConnectionMultiplexer> factory)`：`lock (_gate)` 取出旧 `_inner`、替换 `Factory`、置 `_inner = null`、`_disposed = false`；旧连接延迟 Dispose；
    -   `Dispose/DisposeAsync` 语义保持不变。
2.  `CachingServiceCollectionExtensions`：
    -   工厂内 `IOptions<RedisOptions>.Value` → **`IOptionsMonitor<RedisOptions>.CurrentValue`**（`IOptions<T>` 只绑定一次，reload 无法感知）；
    -   新增单例 `IRedisConnectionReloader`（可由现有代理暴露），提供 `Reload()`：从 Monitor 取新 `RedisOptions` → `proxy.Swap(() => ConnectionMultiplexer.Connect(RedisConnectionFactory.Build(opts)))`；
    -   `RedisService`/`IPubSubBus` 等单例都持有同一个代理，Swap 后自动生效，无需改它们的注册。

### P0-4 安装完成流程

涉及：`InstallService.cs`、`InstallService.Seeding.cs`、`InstallExtensions.cs`

1.  `InstallService` 构造注入 `IServiceScopeFactory`、`IRuntimeInfrastructureReloader`（新接口，聚合 FreeSqlHandle + RedisReloader + Configuration Reload）。
    
2.  `InstallSteps.Config` 步骤（`InstallService.cs` L422-435）：
    
    -   写入文件（不变，已是 `tmp + File.Move` 原子替换）；
    -   新增 `await _reloader.ReloadAsync(cancellationToken)`：
        1.  `configuration.TryReloadMudAdminConfiguration(logger)`；
        2.  `freeSqlHandle.Swap(() => BuildFreeSqlFromCurrentOptions())`（若从未构建则等价于「首次解析即新配置」）；
        3.  `redisReloader.Reload()`；
        4.  失败**不抛**，返回 false 交给 Verify 判定；
    -   步骤消息区分：「运行配置已写入并热加载」/「运行配置已写入，热加载失败，需重启」。
3.  `InstallSteps.Verify`（`InstallService.Seeding.cs` L372-…）：
    
    -   **改为用运行期容器自检**：`using var scope = _scopeFactory.CreateScope(); var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();`
    -   自检项：`fsql.Ado.ExecuteScalar("SELECT 1")`、`ReadOnlyDatabase`（若启用从库）、`ICacheStore` 一次 Set/Get（或 `IConnectionMultiplexer.GetDatabase().Ping()`）、`sys.install.time` 标记存在、菜单/字典/参数计数（保留现有断言逻辑，只把 `BuildInstallSql` 换成运行期 fsql）；
    -   自检全部通过才允许 `state.RequiresRestart = false`。
4.  启动期动作补跑（新增 `RuntimeWarmupAsync`）：
    
    -   `BuiltInClientAccessPathSynchronizer.SyncAsync` + 失效 `IClientPolicyCacheInvalidator`；
    -   `UniqueIndexInstaller.InstallAsync`；
    -   `ModuleSeedSynchronizer.SyncAsync(fsql, new("install-hot-reload", disableOrphanedMenus))`；
    -   AI 内置资产 `AiAssetSeedService.SyncAsync`；
    -   理由：`ModuleSeedSyncHostedService` 目前是「5s 延迟后一次性、空串直接 return」，装完不会再跑；必须由安装流程主动补跑。
5.  `ModuleSeedSyncHostedService` 改造（推荐）：把「一次性」改为循环等待：
    
    ```csharp
    while (!stoppingToken.IsCancellationRequested) {
        if (!await IsInstalledAsync(...)) { await Task.Delay(10s); continue; }
        await SyncOnceAsync(...); break;
    }
    
    ```
    
    这样热更新与「Worker 后启动」两种场景都覆盖，避免安装流程与 HostedService 重复执行（用进程内 `SemaphoreSlim` 或 `ISeedSyncGate` 互斥）。
    
6.  状态机收尾（`InstallService.cs` L443-457）：
    
    ```csharp
    state.RequiresRestart = !useCurrentConfig && Mode == "single" && !reloadOk;
    state.RestartHint = state.RequiresRestart
        ? "连接配置已写入，但运行期热加载未通过自检，请重启服务后登录"
        : useCurrentConfig ? "连接配置来自部署配置，无需重启，可直接登录"
        : "运行配置已自动生效，无需重启，可直接登录";
    
    ```
    
7.  `InstallStateInitializer.StartAsync`（`InstallExtensions.cs` L107-119）：保留「重启后清 `RequiresRestart`」逻辑，加注释说明这是兼容旧状态文件/降级路径，热更新成功时不会再走到这里。
    
8.  **不改** `DomainEventOutboxRelay`：它每轮都重新检查 `IConfiguration["FreeSql:ConnectionString"]` 与 `IInstallStateReader.IsInstalledAsync`，`Reload()` 后下一轮自然恢复派发 —— 这是现成的免费收益，需在代码注释中固化该契约，防止后续被改成「启动即固化」。
    

### P0-5 前端完成页

`frontend/admin/src/views/_core/install/index.vue`（L635-645）：

-   保留两个分支（`requiresRestart` / `restartHint`）；
-   后端热更新成功时返回 `requiresRestart=false` + 「运行配置已自动生效，无需重启」→ 命中现有「无需重启」分支，**无需改模板结构**；
-   若「前往登录」按钮当前依赖 `requiresRestart` 做禁用，需改为只依赖 `status.status === 'installed' && verified`；
-   可选：`Config` 步骤执行中增加「正在应用配置…」文案（步骤 message 已能透出）。

### P0-6 配置清单与文档

-   新增开关 `Install:HotReload`（默认 `true`）→ **必须同步 `backend/config.manifest.json`**（写清消费方 `InstallService`），否则 `ConfigManifestArchitectureTests` 双向校验失败。
-   `docs/install-wizard-prd.md`：
    -   修订 §2 假设表第 33 行「连接配置在服务启动时生效」；
    -   修订 §7.1 生效方式表（单机模式改为「安装完成后自动生效，失败则提示重启」）；
    -   修订 D5（P0 不再一律要求重启，改为「热加载失败才提示重启」）；
    -   新增 §10.5「热加载边界」：JobWorker、Quartz JobStore、集群多实例不覆盖。
-   `docs/config-governance-remediation-plan.md` 无需改（未破坏治理约束）。

* * *

## 2\. 回滚设计

1.  **配置开关**：`Install:HotReload=false` → 完全回到今天的行为（写文件 → `RequiresRestart=true`），无需改代码。这是灰度与线上回滚的第一手段。
    
2.  **代码分块提交**，每块可独立 revert：
    
    -   PR-1 配置源（ConfigFileExtensions）；
    -   PR-2 FreeSql 懒绑定 + FreeSqlHandle；
    -   PR-3 Redis Swap；
    -   PR-4 安装流程 Reload / Verify / Warmup / 状态机 + 前端文案 + manifest + PRD。
    
    PR-2/3/4 依赖 PR-1；PR-4 是行为切换点。
    
3.  **失败降级**：Reload 任一步失败 → 保持 `RequiresRestart=true` + 原重启提示，安装状态仍为 `Installed`，不阻断。
    
4.  **数据回滚**：无（只读配置，不删不改业务数据）。
    

* * *

## 3\. 测试计划

### 自动化（收尾必须全绿，按 [AGENTS.md](http://AGENTS.md)）

```powershell
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
dotnet test tests/MudAdmin.IntegrationTests --filter "FullyQualifiedName~DiSmokeTests|FullyQualifiedName~Install"
pnpm lint; pnpm typecheck; pnpm test:unit

```

### 新增用例

| 用例 | 断言 |
| --- | --- |
| `ConfigFileExtensionsTests`：文件不存在 | `Sources` 含 Install 源，`ReloadOnChange=true`，路径 = contentRoot 下绝对路径 |
| `ConfigFileExtensionsTests`：写入后 `Reload()` | `FreeSql:ConnectionString` / `Redis:Configuration` 变为新值 |
| `FreeSqlConfigurator`：空串 | 连续两次解析都抛中文异常（证明异常未被缓存） |
| `FreeSqlConfigurator`：Swap | SQLite 临时库 A → 改为库 B → 新 scope 读到 B 的表 |
| `InstallConfigWriterTests` | 保持现有深合并用例 |
| `InstallService`（离线 SQLite） | 装完 `RequiresRestart=false`，Verify 用运行期容器 |
| `DiSmokeTests` | 无连接串启动不炸；先访问 `/health/ready` 再安装仍可热更 |
| `DirectoryHotReloadTests`（新） | 未安装时 `/health/ready` → 503；装完 → 200 |
| `EncryptionKeyGenerationTests`（新） | AES 生成 32 字节、SM4 生成 16 字节；`EncryptionOptions.Validate()` 通过；两次 `EnsureEncryptionAsync` 复用同一 key |
| `InstallEncryptionAopTests`（新） | 安装期写入 `SysAiModel.ApiKey` 后，直连数据库读到的是密文（带加密头） |
| `InstallAiValidationTests`（新） | `Ai.Enabled=true && Encryption.Enabled=false` → 安装步骤失败；探测失败可标记跳过 |
| `InstallOssConfigTests`（新） | `local` 写 `Oss` 节且不写 DB；`s3` 写 `SysOssConfig` 且 AK/SK 为密文；同 `ConfigKey` 重装为更新 |
| `InstallStepsTests`（新） | `Capabilities` 步骤幂等；单个 block 失败不阻断 verify |
| `InstallStatusContractTests`（新） | `InstallStatusVo` 新增字段为可选，不破坏旧前端 |

### 手工验证（关键路径）

1.  空目录（无 `appsettings.Install.json`）启动 Api；
2.  **先访问 `/health/ready`**（制造「提前解析 FreeSql」的最坏顺序）；
3.  走完安装向导（MySQL + Redis）；
4.  不重启，直接 `POST /auth/login`；
5.  日志确认三条：`配置已热加载`、`运行期连接自检通过`、`安装期启动动作已补跑`；
6.  `/health/ready` 返回 200；
7.  停 Redis → 页面告警；恢复 Redis → 验证 SSE 跨节点订阅（P1 项，若未做则记录为已知限制）。

* * *

## 4\. 工作量与排期

> P0-7 ~ P0-10 为「安装期能力扩展」的改造点，详细定义见 §6；P0-1 ~ P0-6 为热更新底座，见 §1。

| 阶段 | 内容 | 估算 |
| --- | --- | --- |
| P0-1 | 配置源 + 路径统一 + TryReload | 0.5 人日 |
| P0-2 | FreeSql 懒绑定 + Handle + 延迟回收 | 1.5~2 人日 |
| P0-3 | Redis Swap + Monitor | 0.5~1 人日 |
| P0-4 | 安装流程 Reload/Verify/Warmup/状态机 + Seed HostedService 循环化 | 1.5~2 人日 |
| P0-5/6 | 前端文案 + manifest + PRD | 0.5 人日 |
| P0-7 | 加密：生成/复用/指纹/下载 + 安装期 AOP + 预校验 + 启动期一致性校验 | 2~3 人日 |
| P0-8 | AI：DTO + 探测 + `sys_ai_model` 落库 + 加密联动 fail-closed | 1.5~2 人日 |
| P0-9 | OSS：本地/S3 分支 + 探测 + `sys_oss_config` 落库 | 1.5~2 人日 |
| P0-10 | 前端向导 4→5 页 + 完成页生效分组 + 契约基线/PRD | 1 人日 |
| 测试 | 单测 + 手工矩阵 + 修回归 | 1.5~2 人日 |
| **小计 A** | 热更新（P0-1~P0-6） | **5.5~7.5 人日** |
| **小计 B** | 能力扩展（P0-7~P0-10） | **7.5~10 人日** |
| **合计** | 完整方案（A+B，含测试） | **13~17.5 人日** |
| P1（可选） | JobWorker 跟随、SSE/实例心跳重订阅、Quartz 重建 | 3~4 人日 |

**实施依赖顺序（不可颠倒）**：

1. **P0-1 → P0-2/P0-3 → P0-4**：热更新底座，能力扩展的所有「装完即可用」都建立在此之上；
2. **P0-7（加密）必须先于 P0-8/P0-9**：否则 AI Key / OSS AK/SK 会以明文写入密文列（`InstallDatabaseFactory.CreateInstall` 未挂 AOP 的既有缺陷）；
3. **P0-8/P0-9 依赖 `Schema` + `Seed` 步骤完成**（`sys_ai_model` / `sys_oss_config` 表已建）；
4. **P0-10 最后做**：契约基线一次定稿，避免反复 diff。

**可独立交付的最小集（若排期紧张）**：

- 只做 P0-1~P0-4 + P0-7：安装完成后「连接 + 加密」可用，AI/OSS 仍走登录后配置；
- 或只做 P0-8（AI）+ P0-9（OSS）不做 P0-7：必须保持 `Encryption:Enabled=false`，并在页面禁止勾选 AI（否则明文落库）。

* * *

## 5\. 主要风险清单

1.  **路径不一致（最高风险）**：`AddJsonFile` 的源路径与 `InstallOptions.ConfigFile` 不一致 → 热更静默失效。必须 P0-1 统一，并加单测锁死。
2.  **提前解析失序**：装前访问 `/health/ready`、Outbox 中继、或任何 HostedService 解析 `IFreeSql` → 快照固化。靠「空串抛异常不缓存」+ `FreeSqlHandle.Swap` 双保险。
3.  **旧连接池回收**：`Swap` 时在途请求可能撞 `ObjectDisposedException`。用引用计数 + 延迟 Dispose；安装期本应无业务请求，降低概率但不可假设。
4.  **首次请求触发 CodeFirst DDL**：与 JobWorker 并发可能锁表。可在装完 Warmup 阶段主动 `SyncStructure` 一次并记日志；生产 DDL 已由安装步骤完成，实际为空操作。
5.  **Contract 基线漂移**：若给 `InstallStatusVo` 新增字段（如 `AutoReloaded`），必须同步更新 `tests/MudAdmin.ContractTests` 基线，否则契约门禁失败。建议**不加字段**，复用 `RequiresRestart`/`RestartHint` 表达。
6.  **前端文案与状态不一致**：`InstallStateInitializer` 会在重启后清 `RequiresRestart`，与安装完成时置值互斥，需保证只有一条路径写该字段（加注释）。
7.  **安装期密文列明文落库（最高安全风险）**：`InstallDatabaseFactory.CreateInstall` 未挂 `EncryptFieldAop`，安装期写 `sys_ai_model.api_key` / `sys_oss_config.access_key/secret_key` 会是明文。必须在 P0-7 一并修复，并用 `InstallEncryptionAopTests` 锁死。
8.  **密钥格式与校验口径不一致**：`EncryptionOptions.Validate()` 校验的是 UTF-8 **字节数**（16/24/32），不是 Base64 解码后长度。生成必须用 `Base64String(GetBytes(24))`（32 字符）或 `GetBytes(12)`（16 字符）；直接 `GetBytes(32)` 再 Base64 得 44 字符会被启动自检拒绝。
9.  **重装覆盖密钥**：安装失败重试、`EnsureStateAsync` 重开入口都可能重跑 `security` 步骤。必须「存在即复用」，覆盖需 `ConfirmOverwrite` + 旧 key 解密校验，否则存量数据永久不可解。
10. **托管模式写只读目录**：`Mode == "managed"` 或目录不可写时若仍尝试写 `Install.json` 会抛 IO 异常并污染安装状态；必须先判定 `IsConfigWritable`，只做只读校验与提示。
11. **密钥泄露面扩大**：安装日志、报告、`install-state.json`、接口响应、前端页面任一环节出现明文 key 都算事故。`InstallConfigWriter` 需提供 `RedactSecrets`，报告只写指纹。
12. **安装步骤增加导致前端错位**：wizard 的 `stepCount` 与执行进度列表是两套数据（`stepTitles` vs `status.steps`），新增 `Capabilities` 后要同步 `stepTitles/stepDescriptions`，否则进度百分比与页面对不上。
13. **AI/OSS 探测拖慢安装**：每个探测都要 ≤10s 超时且可跳过；否则网络不通的现场会让安装总时长从 1 分钟涨到 5 分钟以上，实施人员误以为卡死。
14. **云配置与本地配置并存冲突**：若安装期同时写入 `Oss` 节和 `sys_oss_config`（`Status=Yes`），`OssProviderResolver` 会优先 DB 配置，页面容易误解「本地路径没生效」。必须二选一，并在完成页注明当前生效 provider。

* * *

## 6\. 安装期能力扩展方案（加密 / AI / OSS / 其它参数）

> 本节并入运维评估裁定（2026-11）：**需求 2 最该做、需求 1 最该做但风险最高、需求 3 要拆、需求 4 要砍**。
> 与 §1 热更新方案的关系：**能热更的热更，不能热更的显式告知**，不给运维「装完就能用」的错觉。

### 6.1 裁定总表

| 需求 | 合理性 | 技术可行性 | 裁定 | 生效方式 |
| --- | --- | --- | --- | --- |
| 1 加密开关 + 生成 key + 加密方式 | 高（但必须解决密钥保管） | 中 | **有条件纳入**：只生成 AES/SM4 对称密钥，禁止安装期录入 RSA/SM2 私钥 | 写配置，**必须重启**（AOP 挂载在启动期） |
| 2 AI 开关 + 默认 LLM 参数 | 高 | 高（模型清单本就在 DB） | **纳入**，模型参数写 `sys_ai_model`，不写 appsettings；强依赖加密 | 模型清单**热生效**；`Ai:Enabled` 总闸需重启 |
| 3 文件存储模式 + OSS 参数 | 中（必须拆分） | 云存储高 / 本地低 | **拆分纳入**：只做「本地 / S3」二选一 | S3 写 `sys_oss_config` **热生效**；本地 `Oss` 节需重启 |
| 4 其它设置参数 | 低（范围失控） | 视参数而定 | **严格收敛**：只放「决定架构成败」的项 | 见 §6.5 三分类表 |

### 6.2 需求一：字段加密

#### 6.2.1 不可绕过的现有约束（评估依据）

1. **AOP 挂载发生在启动期**：`InfrastructureExtensions.AddMudAdminInfrastructure` 中

   ```csharp
   var encryption = configuration.GetSection("Encryption").Get<EncryptionOptions>() ?? new EncryptionOptions();
   services.AddMudAdminPersistence(configuration, moduleAssemblies,
       encryption.Enabled ? (fsql, sp) => EncryptFieldAop.Register(fsql, sp.GetRequiredService<EncryptorManager>()) : null);
   ```

   装完再改 `Encryption:Enabled` 不会挂 AOP，`[EncryptField]` 字段继续明文落库。

2. **启动自检不会重跑**：`ConfigConsistencyValidator`（Enabled=true 必须有合法 Password；`Ai:Enabled=true && Encryption:Enabled=false` 告警）与 `SecretGovernance`（示例口令不得上生产）都只在启动期执行一次。

3. **`EncryptorManager` 是单例且在构造时取 `_options = options.Value`**（`Platform/Serialization/Encryption/EncryptorManager.cs` L23-30），装前被解析过就固化。

4. **安装期自建 FreeSql 没有挂加密 AOP**（新增需求才会暴露的坑）：
   `InstallDatabaseFactory.CreateInstall` 只做 `ConfigureEntityMappings`，未挂 `EncryptFieldAop`。若安装期直接把 AI 模型 / OSS 的 AK/SK 写库，**这些密文列会以明文落库**，而运行期按密文读取 → 数据不可用且安全失守。

#### 6.2.2 设计与规则

- **算法只给 `Aes`（默认）与 `Sm4`**；`Base64` 仅编码无机密性，安装期不允许选；RSA/SM2 需要密钥对，安装期不开放（避免私钥明文落盘）。
- **密钥生成格式必须满足 `EncryptionOptions.Validate()` 的「UTF-8 字节数」校验**（不是 Base64 解码后长度）：
  - AES-256：`Convert.ToBase64String(RandomNumberGenerator.GetBytes(24))` → 32 个 ASCII 字符 = 32 字节 ✅
  - SM4：`Convert.ToBase64String(RandomNumberGenerator.GetBytes(12))` → 16 个 ASCII 字符 = 16 字节 ✅
  - ⚠️ 常见坑：`GetBytes(32)` 直接 Base64 得到 44 字符 → 启动期自检直接拒绝。
- **存在即复用，绝不自动覆盖**：读现有 `Encryption:Password`（配置 → Install 文件 → 环境变量），非空即沿用；覆盖必须二次确认并先做一次「旧 key 解密校验」。
- **写入位置**：
  - 单机（`Mode == "single"` 且目录可写）→ `appsettings.Install.json` 的 `encryption` 节；文件权限收紧（Linux `chmod 600`，Windows 收紧 ACL）。
  - 托管（`IsManagedMode` 或目录只读）→ **不写**，只校验环境变量注入的 `Encryption__Password`，页面只读展示「已由部署环境注入」。
- **指纹与一次性下载**：
  - 生成后计算 `SHA-256(password)` 前 16 位十六进制，写入 `install-state.json` 与安装报告（**不含明文**）；
  - 提供 `GET /install/secrets/encryption-key`（仅安装期、本机或令牌、**只允许成功下载一次**），前端完成页给「下载密钥文件」按钮；
  - 下载记录 `KeyDownloadedAt`，二次下载需管理员令牌重开。
- **安装期预校验**：写入前用同一份 `EncryptionOptions`（含新 key）调用 `Validate()`；任一不合法 → 步骤失败并给出中文原因，不等到重启才炸。
- **启动期一致性校验（新增）**：`InstallStateInitializer` 启动时比对当前 `Encryption:Password` 的指纹与 `install-state.json` 记录值，不一致 → 拒绝启动并提示「加密密钥与安装记录不一致，可能是配置被覆盖或密钥文件丢失」。

#### 6.2.3 逐文件改造点

| 文件 | 改造 |
| --- | --- |
| `MudAdmin.Api.Contracts/Dtos/Install/InstallDtos.cs` | 新增 `InstallSecurityBo`（`EncryptEnabled`、`Algorithm`（aes/sm4）、`Password`（托管模式只读回填）、`GenerateKey`、`ConfirmOverwrite`）；`InstallExecuteBo.Security` |
| `MudAdmin.Infrastructure/Install/InstallStateStore.cs` | `InstallState` 新增 `EncryptionKeyFingerprint`、`KeyDownloadedAt`；`InstallSteps` 新增 `Security = "security"`（名称「生成安全配置」），插在 `Admin` 与 `Config` 之间 |
| `MudAdmin.Infrastructure/Install/InstallService.Seeding.cs` | 新增 `EnsureEncryptionAsync`：读现有 key → 非空复用 → 空则按 6.2.2 生成 → `Validate()` → 返回 `(password, fingerprint, generated)`；**幂等**（重试不重复生成） |
| `MudAdmin.Infrastructure/Install/InstallConfigWriter.cs` | `overrides` 增加 `encryption` 节；深合并保证不吞掉运维已配的 `publicKey/privateKey`；新增 `RedactSecrets` 用于报告/日志输出 |
| `MudAdmin.Persistence.FreeSql/Install/InstallDatabaseFactory.cs` | `CreateInstall` 增加 `Action<IFreeSql>? configure` 参数；`InstallService` 传入 `fsql => EncryptFieldAop.Register(fsql, new EncryptorManager(Options.Create(new EncryptionOptions { ... })))`，**保证安装期写密文列也走加密** |
| `MudAdmin.Infrastructure/Install/InstallExtensions.cs` | `InstallStateInitializer.StartAsync` 增加 key 指纹一致性校验；`AddMudAdminInstall` 注册 `InstallSecretsEndpoint` 所需依赖 |
| `MudAdmin.Api/Controllers/Install/*` | 新增 `GET /install/secrets/encryption-key`（一次性下载，`Content-Disposition: attachment`，响应 `no-store`） |
| `MudAdmin.Api.Contracts/Dtos/Install/InstallDtos.cs` | `InstallStatusVo` 增加 `EncryptionKeyFingerprint`、`EncryptionKeyGenerated`、`EncryptionKeyDownloadable`（触发 Contract 基线更新） |
| `frontend/admin/src/views/_core/install/index.vue` | 新增「安全」块（开关 + 算法 + 「生成密钥」+ 下载按钮 + 只展示一次的警告） |

#### 6.2.4 运维要求（必须写进运维手册）

1. **备份分离**：key 与数据库分别备份、不同介质/不同人保管；恢复数据库但丢 key = 数据永久不可解。
2. **轮换**：当前版本**不支持在线轮换**（代码无 re-encrypt 迁移），文档需明示；轮换需离线工具。
3. **多实例**：集群部署**禁止**在向导里生成 key，只能通过 K8s Secret / 配置中心注入同一份值。
4. **权限**：`appsettings.Install.json` 权限 600；安装日志、报告、`install-state.json` 一律不出现明文密钥。
5. **失败可观测**：指纹不一致、key 缺失、长度非法都要在启动日志给出中文可执行提示。

### 6.3 需求二：AI 开关 + 默认 LLM 参数

#### 6.3.1 现状与落点

`AiOptions` 注释明确：**「模型清单（端点/密钥/上游模型名/模型级指令）保存在 `sys_ai_model` 表中由管理端维护，本类只保留改文件 + 重启才该变的部署层开关」**；`AddMudAdminAi` 无条件注册，`Ai:Enabled` 只在运行时判定（与「存在启用模型」取 AND）。

因此正确的落点是：

- **默认 LLM 参数（provider / base_url / model_name / api_key / timeout / 配额 / 系统指令）→ `sys_ai_model`**：天然热生效，管理端后续可改。
- **`Ai:Enabled` 总闸 → `Ai` 配置节**：部署层开关，安装期写入需重启；也可保持默认 `true`，由「是否存在启用模型」实际控制。

#### 6.3.2 设计与规则

- **强依赖加密（fail-closed）**：`Ai.Enabled = true` 且 `Encryption.Enabled = false` → 安装步骤**直接失败**并给出建议，不再只做启动期 Warning（否则 `sys_ai_model.api_key` 明文落库）。
- **两阶段写入**：先用临时 HttpClient 对 `{base_url}/models`（或最小 chat completion）做连通性探测，**通过后**再用 `SysAiModel.Create(...)` 落库；失败则该块标记「已跳过」，不阻断整体安装。
- **默认值保守**：`Status=Normal`、`IsDefault=Y`、`ModelType=Chat`、`TimeoutSeconds=60`、`DailyQuota=100`、`SupportsTools=Y`（可按 provider 调整）。
- **不写 appsettings**：模型参数一律不落 `Install.json`，避免密钥扩散到部署目录。

#### 6.3.3 逐文件改造点

| 文件 | 改造 |
| --- | --- |
| `InstallDtos.cs` | 新增 `InstallAiBo`（`Enabled`/`Provider`/`BaseUrl`/`ModelKey`/`ModelName`/`ApiKey`/`TimeoutSeconds`/`DailyQuota`/`SystemPrompt`）；`InstallExecuteBo.Ai` |
| `InstallService.Seeding.cs` | 新增 `ConfigureAiAsync`：加密联动校验 → 连通性探测 → `SysAiModel.Create(...)` 插入/更新（`ModelKey` 幂等） |
| `InstallSteps` | 并入新增的 `Capabilities` 步骤（见 §6.6），内部按 block 顺序执行并拼接 message |
| `MudAdmin.Ai/AiModelProbe`（复用） | 安装期需要「不依赖 DI 的探测」：抽出 `IAiModelProbe.ProbeAsync(endpoint, apiKey, modelName)` 纯方法，供安装与后台共用 |
| `ConfigConsistencyValidator` | 规则不变（启动期），但**安装期必须重复调用同一判定**（新增 `InstallConfigSelfCheck`），避免装完重启才失败 |

#### 6.3.4 运维要求

- **外网/代理**：`BaseUrl` 必须可自定义；探测超时 ≤10s；失败提示区分「DNS/连接超时/401/404/额度」。
- **成本护栏**：`DailyQuota` 给保守默认值，避免上线即被刷。
- **离线环境**：允许「不启用 AI」直接跳过，不能因探测失败阻断安装。

### 6.4 需求三：文件存储模式 + OSS 参数

#### 6.4.1 两类存储的生效路径（必须拆分）

| 类型 | 配置位置 | 生效方式 | 安装期可设 |
| --- | --- | --- | --- |
| 云存储（S3/MinIO/阿里云等） | `sys_oss_config` 表（AK/SK 为加密列） | `OssProviderResolver` 按「配置指纹」缓存，配置变更后自动重建 | ✅ 可以，且热生效 |
| 本地磁盘 | `Oss:RootPath` / `Oss:PublicBase` / `Oss:MaxFileSize`（`OssOptions`） | 启动期 `Directory.CreateDirectory(ossRoot)` + `UseStaticFiles(PhysicalFileProvider(ossRoot))` **固定映射**；`MaxFileSize` 还决定 Kestrel 请求体上限 | ⚠️ 可写，但**必须重启**，且容器下必须是持久卷 |

#### 6.4.2 设计与规则

- **二选一，不做多 provider 列表**：`Mode = local | s3`。
- **本地**：
  - 写 `Oss` 节（`RootPath`/`PublicBase`/`MaxFileSize`）；
  - 自检：`Directory.CreateDirectory` + 写探针文件 + 按 `PublicBase` 回读（本进程内静态文件映射要重启后才生效，因此只证明目录可写，不证明 URL 可访问）；
  - 容器部署（`DOTNET_RUNNING_IN_CONTAINER=true`）默认**禁用本地**，或强制提示「必须挂载持久卷」。
- **S3**：
  - `SysOssConfig.Create(configKey, accessKey, secretKey, bucketName, prefix, domain, endpoint, isHttps, region, accessPolicy, status, remark)`（签名见 `SysClientOss.cs` L375）；
  - `Status=Yes` 表示默认，`AccessPolicy` 默认 `1`（public），私有桶选 `0`；
  - 探测：bucket 存在性 + Put/Get 权限（最小对象写入后删除），失败给中文原因（403/404/Endpoint 不匹配）。
- **禁止在安装期把 AK/SK 写进 `Install.json`**：一律走 `sys_oss_config` 的加密列。
- **`PublicBase` 与反代一致性**：安装向导给提示（常见故障是 Nginx 未转发 `/upload`），并在完成页「生效方式」中单列。

#### 6.4.3 逐文件改造点

| 文件 | 改造 |
| --- | --- |
| `InstallDtos.cs` | 新增 `InstallOssBo`（`Mode`、本地三项、S3 各项）；`InstallExecuteBo.Oss` |
| `InstallService.Seeding.cs` | 新增 `ConfigureOssAsync`：local → 写 `Oss` 节；s3 → 探测 + `SysOssConfig` 落库（`ConfigKey` 幂等，重复安装更新而非新增） |
| `InstallConfigWriter.cs` | `overrides` 增加 `oss` 节（仅 local 分支） |
| `OssProviderResolver` | 无需改（已按配置指纹缓存，天然支持变更后重建） |
| `Program.cs` | 无需改（本地路径仍启动期装配）；但完成页需提示「本地存储切换需重启」 |

#### 6.4.4 运维要求

- **持久卷**：本地存储在 K8s/Docker 下必须挂 PVC/volume，否则 Pod 重建丢文件。
- **桶权限**：最小权限（Put/Get/Delete 指定前缀），不要给 `*`。
- **反代**：`PublicBase` 必须与 Nginx/K8s Ingress 的 path 一致；HTTPS 场景 `IsHttps=Y` 且 `Domain` 用外部域名。
- **容量与清理**：安装期只设上限，不做清理策略；清理放后台任务。

### 6.5 需求四：其它参数（三分类）

#### 建议纳入安装期

| 参数 | 理由 | 生效方式 |
| --- | --- | --- |
| `Display:TimeZone` | 影响 Cron、Excel、日志时间口径，装完再改会导致历史数据不一致 | 写配置（Monitor/重启） |
| `Encryption:*` | **不可逆**，必须在空库时决定 | 写配置 + 重启 |
| `Ai:Enabled` + 默认模型 | 决定是否需要加密、是否需要探测 | 配置需重启；模型清单热生效 |
| `Oss:Mode` + 参数 | 决定数据落哪里，迁移代价高 | local 需重启；s3 热生效 |
| `Oss:PublicBase` / 外部访问基址 | 决定前端、OSS、邮件链接可用性 | 写配置 + 重启 |

#### 建议不纳入（登录后配置或环境变量）

| 参数 | 理由 |
| --- | --- |
| 邮件 SMTP（`MailOptions`） | `SmtpEmailSender` 单例构造时取 `_options`，运行期改无效；且非「装完不可用」的阻塞项 |
| RabbitMQ / MQTT | `RabbitMqBroadcastRouter`、`MqttConnection` 是 `IHostedService`，启动期建连；改了要重启，失败会拖慢启动 |
| CORS / `Web:KnownProxies` | 启动期装配，属上线前按网络拓扑定的部署参数 |
| JWT 签名密钥 | 必须环境变量注入；`SecretGovernance` 禁止示例值上生产 |
| 验证码 / 限流 / 日志级别 | 运行期可调，放后台 |
| 数据库连接池 / 隔离级别 / 字符集 | 需 DBA 评审，安装期不该暴露 |

#### 绝对不能放进安装向导

- 任何密钥类（JWT、RSA/SM2 私钥、第三方 AK/SK）的明文录入；
- 任何需要 DBA 团队评审的数据库参数；
- 任何「只有重启才生效、但向导无重启兜底」的参数（会造成「页面说装好了、实际没生效」）。

### 6.6 安装步骤重排

**只新增 1 个执行步骤，不新增 3 个**（避免向导从 7 步膨胀到 10 步）：

```
validate → database → schema → seed → admin → 【capabilities】→ config → verify
                                              ↑ 新增
```

- `InstallSteps.Capabilities = "capabilities"`，名称「配置业务能力」，插在 `Admin` 与 `Config` 之间；
- 步骤内部按 `security → ai → oss` 三个 block 顺序执行，各自 `try/catch` 后拼接 message，**单个 block 失败可标记「已跳过」，不阻断整体**（除「启用 AI 但未加密」这类 fail-closed 组合外）；
- **幂等**：`security` 复用已有 key；`ai` 按 `ModelKey` upsert；`oss` 按 `ConfigKey` upsert；
- 前端 wizard 页从 4 页变为 5 页（`stepTitles/stepDescriptions/stepCount` 在 `index.vue` L168-177，`progressPercent` 依赖 `stepCount`，新增一页会自动调整）；执行进度列表用 `status.steps` 动态渲染（L1150+），新增步骤自动多一项，无需改结构。

### 6.7 完成页「生效方式」分组

| 分组 | 内容 |
| --- | --- |
| 已自动生效 | 数据库、Redis、AI 模型清单、S3 配置、种子数据 |
| 需重启生效 | 字段加密 AOP、本地存储路径、`Ai:Enabled` 总闸、Kestrel 体积上限 |
| 需人工保管 | 加密密钥文件（下载一次）、管理员密码 |

`RestartHint` 文案按分组生成；若 §1 的热更新全部成功，则「需重启生效」组仅剩「加密 / 本地存储」两类。

### 6.8 密钥生命周期（运维手册条目）

1. **生成**：安装期 `RandomNumberGenerator`，AES-256（32 字节）；
2. **展示**：只展示一次，提供 `.key` 文件下载；
3. **备份**：key 与数据库分开备份（不同介质/不同人）；
4. **校验**：启动期比对 `install-state.json` 中的 key 指纹，不一致拒绝启动；
5. **轮换**：一期不支持在线轮换，文档明示；
6. **销毁**：卸载/迁移时按密钥管理流程销毁，不留在部署目录。

### 6.9 契约与门禁影响

| 门禁 | 影响 | 处理 |
| --- | --- | --- |
| `MudAdmin.ContractTests` | `InstallExecuteBo` / `InstallStatusVo` 新增字段 → OpenAPI schema diff | 同步更新基线；新增字段全部可选、有默认值 |
| `MudAdmin.ArchTests`（ConfigManifest） | 新增配置键（如 `Install:HotReload`）必须登记 `backend/config.manifest.json` | 逐键登记并写清消费方 |
| `MudAdmin.ArchTests`（SeedData） | 不变（不新增 `db/seeds/*.sql`） | — |
| `MudAdmin.UnitTests` | 新增 DTO 校验、key 生成、AOP 落库断言 | 见 §3 新增用例 |
| 前端 `pnpm typecheck` | `InstallStatusVo` 类型同步 | `frontend/admin/src/api/install/index.ts` 增字段 |

**秘密脱敏红线**：安装日志、报告、`install-state.json`、接口响应一律不得出现明文 `Encryption:Password`、`Ai.ApiKey`、`Oss.AccessKey/SecretKey`；报告只写指纹与「已配置」布尔值。

## 7\. 交付物

-   本计划：`docs/install-hot-reload-plan.md`（含 §1 热更新方案 + §6 安装期能力扩展）
-   实施时另附：
    - PRD 修订 diff（`docs/install-wizard-prd.md`：D5、§7.1 生效方式表、§10.4 重装/重启、新增 §10.5 热加载边界）；
    - `backend/config.manifest.json` 登记项（`Install:HotReload`，以及能力扩展涉及的节如消费方有变化时）；
    - `tests/MudAdmin.ContractTests` 基线更新（`InstallExecuteBo.Security/Ai/Oss`、`InstallStatusVo` 新字段）；
    - 运维手册新增章节：密钥生命周期、备份分离要求、多实例分发方式、AI/OSS 连通性预检清单。