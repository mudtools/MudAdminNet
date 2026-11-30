# 安装完成后热更新配置 — 评审结论与实施记录

> 状态：P0 热更新底座已实施并完成审计加固（2026-11-28）；§6.2 的“装完不重启直接登录”为 2026-11-27 历史实测，本轮门禁结果见 §6.1
> 关联：`docs/install-wizard-prd.md`、`backend/AGENTS.md`、`docs/config-governance-remediation-plan.md`、`docs/config-manifest.md`
> 前置约束：项目未发布，不需要兼容存量数据或保留过渡开关，按"一步到位"重构。

## 0. 结论摘要

| 维度 | 结论 | 处置 |
| --- | --- | --- |
| 产品 | 问题真实且是主路径体验缺口：单机部署装完必须重启，容器部署还得让运维再回来一次 | 保留，作为本次唯一交付目标 |
| 产品 | 原 §6「安装期配置加密/AI/OSS」不是当前最优解（与管理端能力重复、密钥落盘与治理约束冲突） | **整章裁掉**，见 §5 |
| 架构 | 不重建 DI 容器的方向正确，但原方案的"运行期替换 FreeSql 实例"违反 DI 单例缓存语义 | **改为"可证明才承诺"**，见 §3.2 |
| 架构 | 原方案漏了三处 Redis 闭环（发布订阅、SSE 订阅时机、运行期库号），漏了"文件事后创建时 reloadOnChange 不保证触发" | 全部补齐，见 §3.1/§3.3 |
| 编码 | 存在两处重复绑定/重复实现与一处不可达分支 | 删除/收敛，见 §4 |
| 质量 | 原测试计划大半属于被裁掉的 §6，且缺 §1 的确定性用例；端到端需真 MySQL/Redis，无法离线自动化 | 重写测试计划并如实标注未覆盖项，见 §6 |

最终效果：单机部署完成安装向导后，`IConfiguration`、`IFreeSql`、Redis 连接、`/health/ready`、启动期数据同步在一个请求内全部就位，完成页返回 `requiresRestart=false`，可直接登录。

## 1. 多维评审

### 1.1 产品经理视角

**问题真实性：成立，且三处阻塞在代码里可逐条验证**

1. `ConfigFileExtensions.AddMudAdminInstallConfiguration` 原实现在文件不存在时**根本不注册配置源**，且注册时 `reloadOnChange: false` —— 装完写的文件永远进不了 `IConfiguration`。
2. `InstallOptions.ConfigFile` 固定 `contentRoot + appsettings.Install.json`，而读取走 `AppContext.BaseDirectory → contentRoot → cwd` 的回溯，`dotnet run` 下 `BaseDirectory` 是 `bin/Debug/net10.0`，**写和读可能不是同一个文件**。
3. `FreeSqlConfigurator` 在**注册期**就 `configure?.Invoke(options)` 并闭包持有，`InstallService` 的 Config 步骤只写文件不重载，状态机 `RequiresRestart = !useCurrentConfig && Mode == "single"` 恒为 `true`。

**必要性：成立但需收窄**。只有"连接配置（DB/Redis）"属于"装完才能用"的阻塞项；加密/AI/OSS 都不阻塞登录，装完到管理端配置即可（`sys_ai_model` / `sys_oss_config` 本来就热生效）。

**§6 为什么不是最优解**

| 原需求 | 问题 |
| --- | --- |
| 需求 1 加密 key 生成 + 写 `appsettings.Install.json` | 与 `AGENTS.md`「密钥只走部署注入（`Encryption__Password`）」的硬约束冲突；密钥落盘后还要一次性下载、指纹、启动期比对，等于把一整套密钥管理搬进安装器 |
| 需求 2 AI 默认模型 | 管理端已有完整模型清单页且热生效，安装期再写一次 = 同一份配置两条写入路径，字段一漂移就难以排查 |
| 需求 3 OSS 本地/S3 | 同上；且本地存储切换本来就必须重启（静态文件映射在启动期装配），装完提示"需重启"等于把问题推给用户 |
| 需求 4 其它参数 | 原方案自己也裁到三分类，收益是"少点两次菜单" |

结论：**§6 不做**。安装向导只负责"让系统能登录"，能力配置一律登录后在管理端完成（现有完成页文案已经是这个口径）。

### 1.2 系统架构师视角

**方向正确的部分**：不重建 DI 容器（重建会丢 Quartz、SSE 会话、HostedService 状态），只替换配置 → 连接 → 自检，用 `IOptionsMonitor` 而不是 `IOptions` 传递运行期值。

**必须修正的部分**

1. **FreeSql 不能"想换就换"**：keyed `IFreeSql` 是 Singleton，首次解析就被 DI 缓存；句柄里换掉实例只会造成"容器里一半旧连接、新作用域一半新连接"的静默分裂。这是原方案最大的架构风险。改为三态判定（未构建 / 目标一致 / 已按旧连接构建 → 需重启），宁可让用户重启也不假装已生效。
2. **Redis 可以真替换**，因为懒连接代理是稳定对象、inner 可换；但原方案说"其余单例自动生效"不成立：
   - `RedisPubSub` 用 `Lazy<ISubscriber>` 缓存了订阅器 → 换连接后发布/订阅永久指向旧连接（会抛 `ObjectDisposedException` 或被静默丢弃）；
   - `SseSessionManager.StartAsync` 在“启动时未配置 Redis”时直接跳过订阅，之后不会补订阅 → 装完跨节点推送仍是降级态；
   - `RedisService` / `RedisCacheAdmin` 在构造期把 `RedisOptions.Database` 存成字段 → 换库号后仍读写旧库。
3. **配置源必须显式重载**：`reloadOnChange` 在"文件事后创建"时不保证触发（物理文件监听依赖目录项变更，且首次 `Load()` 已按缺失处理），显式 `Reload()` 是唯一可靠路径；同时"写"与"读"必须复用同一路径解析。
4. **自检必须验证"将要使用的那套连接"**，否则热加载成功也只是"文件写对了"。但热加载失败时不能拿运行期容器自检，否则自检以"未配置连接"失败，把可恢复的降级变成安装失败 → 失败时回退安装期实例并在文案里标注需重启。
5. **启动期动作不要改成轮询**：原方案建议 HostedService 循环等安装完成，会引入 10s 抖动和"安装流程 vs HostedService"并发。改为抽出 `StartupDataSynchronizer`（单一实现 + 进程内闸门），HostedService 与安装收尾各自调用。
6. **`Install:HotReload` 开关删掉**：失败已经自动降级为"需重启"，开关没有真实使用场景，却要多一个配置键 + manifest 登记 + 双分支测试。

### 1.3 高级程序员视角（重复与冗余）

| 位置 | 问题 | 处置 |
| --- | --- | --- |
| `PersistenceServiceCollectionExtensions` | `services.Configure<FreeSqlOptions>(section)` 与 `AddMudAdminFreeSql(o => section.Bind(o))` 把同一节绑两遍，注释还要解释"两者必须一致" | 只保留 `Configure`，`configure` 参数降级为"测试用附加配置动作" |
| `InstallService.Config` 步骤 | `if (useCurrentConfig) ... if (IsManagedMode \|\| !IsConfigWritable) ...` 的第二个分支不可达（`Mode == "managed"` 时 `useCurrentConfig` 恒为 true） | 删除死分支 |
| `CachingServiceCollectionExtensions` | 内联建连接 + 库号日志 + `RedisService` 各自持有库号快照 | 收敛到 `RedisConnectionReloader` 单一持有者，库号按调用读取 |
| `ModuleSeedSyncHostedService` | 120 行启动补种逻辑与安装 Seed 步骤各写一份 | 抽 `StartupDataSynchronizer`，两处共用 |
| `ModuleSeedSyncHostedService` 里 4 次 `SyncStructure<T>` | 与 `EntityMappings.ConfiguredTypes` + `AutoSyncStructure` 重复 | 保留（`AutoSyncStructure=false` 的部署仍需建表兜底），注释写清理由 |
| `InstallService.Probes.ReadConfiguredConnection` 的"回读磁盘" | 热加载成功后是冗余路径 | 保留，改为"热加载失败时的安全网"注释（否则降级路径会把已安装状态误判为未安装） |

### 1.4 质量保障视角

- 原测试计划里 `EncryptionKeyGenerationTests` / `InstallAiValidationTests` / `InstallOssConfigTests` / `InstallStepsTests(Capabilities)` 全部随 §6 消失；`DirectoryHotReloadTests` 需要真 MySQL + Redis，离线不可跑。
- 缺口：没有"配置源路径 == 向导写入路径"的确定性用例，没有"重载后 `IOptionsMonitor` 跟随"的用例 —— 这两条恰是热更新的前提。
- 端到端（真库 + 真缓存 + 真进程不重启）**无法离线自动化**，只能手工矩阵；自动化覆盖"可证明的局部契约"，交付时如实说明，不宣称端到端已验证。

### 1.5 评审裁定表

| 原方案条目 | 裁定 | 说明 |
| --- | --- | --- |
| P0-1 配置源统一 + TryReload | **采用** | 补"显式 Reload 是必须项" |
| P0-2 FreeSql 懒绑定 + Handle | **改写** | 保留懒绑定/空串中文异常/CurrentValue；**去掉**"已建实例 Swap"，改三态判定 |
| P0-3 Redis Swap | **采用并补齐** | 补订阅重连、运行期库号、配置未变时短路 |
| P0-4 安装流程 Reload/Verify/状态机 | **采用并改写** | Verify 用运行期容器；失败回退；不引入循环 HostedService，改共用 Synchronizer |
| P0-4.5 HostedService 循环等待 | **否决** | 由 `StartupDataSynchronizer` + 进程内闸门替代 |
| P0-5 前端完成页 | **不需要改** | 现有模板已按 `requiresRestart` / `restartHint` 分支，"前往登录"不受其控制 |
| P0-6 `Install:HotReload` + manifest + PRD | **部分采用** | 开关与 manifest 登记不做；PRD 同步做 |
| P0-7~P0-10（加密/AI/OSS/5 页向导） | **否决** | 见 §5 |

## 2. 目标与边界（修订）

**免重启生效（单机 + 向导写配置）**

1. `IConfiguration` 读到新连接串（含环境变量源）；
2. 运行期 `IFreeSql` 指向新库（前提：安装前进程未按旧连接构建过实例）；
3. Redis 连接指向新缓存，发布订阅自动重订；
4. 启动期动作（内置客户端访问路径、业务唯一索引、模块种子、AI 内置资产）补跑；
5. `/health/ready` 转为 Healthy；
6. 完成页 `requiresRestart=false`，直接登录。

**仍需重启（如实告知，不假装成功）**

| 场景 | 原因 |
| --- | --- |
| 安装前进程已按“另一套”连接串构建过 `IFreeSql`（如预填连接指向别的库） | keyed 单例已被 DI 缓存，替换会造成新旧连接混用 |
| 安装前已经解析过 keyed 从库，随后启用、禁用或更换从库目标 | 从库单例同样被 DI 缓存，必须重启才能保证主从实例一致 |
| `Deployment:Profile=Cluster` 的其它实例 | 本进程热加载不影响别的实例，按滚动更新处理 |
| JobWorker 独立进程 | 它只在启动时读配置；安装完成后再启动即可 |
| API 进程内 Quartz `RAMJobStore → AdoJobStore` 切换 | `AddQuartz` 在 builder 期固定 Store |
| 安装期 `Encryption` / `Oss` 本地路径 / Kestrel 体积上限 | 均在启动期装配；本方案不再让安装向导写这些键 |
| 跨节点 SSE 广播 | 本进程重连后会补订阅；其它未接收安装配置的进程仍需按滚动更新或重启跟进 |

## 3. 设计与改造点（按实现）

### 3.1 配置源：路径统一 + 显式重载

`framework/MudAdmin.Infrastructure/Configuration/ConfigFileExtensions.cs`

- 新增 `ResolveInstallConfigPath(contentRoot, configFile?)`：默认返回 `contentRoot` 下的绝对路径；`Install:ConfigFile` 显式指定时按内容根解析相对路径，文件不存在也返回；
- `AddMudAdminInstallConfiguration`：**始终** `AddJsonFile(path, optional: true, reloadOnChange: true)`，末尾保留 `AddEnvironmentVariables()`；
- 新增 `TryReload(this IConfiguration, out Exception?)`：`(configuration as IConfigurationRoot)?.Reload()`，异常只回报不抛出；
- `InstallExtensions` 的 `InstallOptions.ConfigFile` 改为调用同一解析方法，"写"和"读"不可能再分叉。

### 3.2 FreeSql：懒绑定 + 三态判定

`Persistence/FreeSqlHandle.cs`（新）+ `FreeSqlConfigurator.cs` + `PersistenceServiceCollectionExtensions.cs`

- 句柄单例持有主/从实例，**构建时读 `IOptionsMonitor<FreeSqlOptions>.CurrentValue`**，因此"安装前从未构建 → 装完首次解析即新连接"是主路径；
- 主库与从库都遵循 `AutoSyncStructure`：主库按配置决定是否建表，从库始终禁止 DDL；
- 连接串为空抛中文 `InvalidOperationException` 且不缓存（DI 不缓存工厂异常），装前被 `/health/ready` 提前命中也只失败当次；
- `Reload()` 返回 `FreeSqlReloadResult`：
  - `Applied`：尚未构建主库（下一次解析用新配置），或主库目标 `Provider + ConnectionString + AutoSyncStructure` 与已构建实例一致；从库尚未被 keyed 解析时，可按新配置启用或调整从库；
  - `NotConfigured`：连接串为空；
  - `RestartRequired`：主库目标已变化；或 keyed 从库已解析且启用状态、从库目标发生变化；或 `AutoSyncStructure` 开关变化。明确降级，绝不静默分裂。
- 注册形态不变：keyed 原始单例（`fsql-raw` / `fsql-slave`）+ Scoped `UnitOfWorkManager` + Scoped `IFreeSql` 代理，ArchTests 的事务门禁与 `DiSmokeTests` 断言全部保留。

### 3.3 Redis：连接替换 + 订阅重连 + 运行期库号

- `LazyConnectionMultiplexer`：懒连接目标由“连接”升级为原子快照 `LazyConnectionTarget(Connection, DatabaseIndex)`；`TryReload` 在同一代理锁内替换连接与库号，旧连接最多延迟 30s 释放（不是严格的命令引用计数，仅降低在途命令立即撞 `ObjectDisposedException` 的概率）；
- `RedisConnectionReloader`（新）：连接的唯一持有者，参数每次从 `IOptionsMonitor` 读；**配置未变化时短路**；同一 `current` 快照用于建连、库号、`PING`、替换和重连处理。新连接探活失败时保留旧连接并释放未采用连接；连接已切换但处理器失败时单独记录"处理器未就绪"，同配置重试只补处理器、不重复建连；连接与处理器都成功后才返回 `true`；
- `RedisPubSub`：登记频道订阅并在重连后重放，同频道重复订阅先移除旧处理机，避免累积与重复投递；`SseSessionManager` 与 `AiModelInvalidationService` 也实现重连处理，首次安装后补订阅；
- `RedisService` / `RedisCacheAdmin` / `RedisDistributedCache`：库号或 `IDatabase` 改为按调用读取，HybridCache L2 不再缓存旧库对象；
- `CachingServiceCollectionExtensions`：`IConnectionMultiplexer` / `IRedisConnectionReloader` 都指向同一个 `RedisConnectionReloader.Connection`。

### 3.4 安装流程

`Install/RuntimeConfigurationReloader.cs`（新）+ `InstallService*.cs`

- `RuntimeConfigurationReloader.ReloadAsync`：配置源重载 → FreeSql 判定 → Redis 替换；数据库判定为需重启时仍继续尝试 Redis，最终返回真实的 `DatabaseReady` / `CacheReady` 与首个失败原因，不抛异常；
- Config 步骤 `forceRun: true`：重试安装时也重新写文件并重载（否则状态机会误判"运行期已切换"）；
- Verify 步骤：热加载成功（或复用部署配置）时用**运行期容器**的 `IFreeSql` 做数据自检 + `ICacheStore` 一次真实读写往返；否则回退安装期实例并在 message 里标注"需重启后生效"；
- 状态机：`RequiresRestart = !useCurrentConfig && !reloadOk`，文案三档（部署配置 / 自动生效 / 热加载失败需重启）；清除重启提示前还必须确认目标库已安装，且配置重载、数据库就绪与缓存就绪全部成功，不能只比较配置文本；非待重启的已安装状态还必须与 `install-state.LastConfig` 的数据库目标一致，切到另一个库（即使库存在）或缺少目标记录时重新开放安装入口，状态文件缺失自动识别安装时同时补写 `LastConfig`；
- 连接配置解析：数据库连接串统一走通用解析器（引号与值内 `;`/`=` 不再截断口令），缓存连接串与运行期共用 `ConfigurationOptions.Parse`，库号只认 `Redis:Database`；StackExchange.Redis 不支持转义，含逗号/双引号/首尾空格的缓存口令在入口明确拒绝，不生成运行时无法解析的配置；
- 报告与状态：安装状态落盘后写报告文件为 best-effort，报告写入失败只记中文告警，不能把已安装状态反向改为失败；
- 目标库冲突保护：Validate 不仅比较表名，还用有界 `SELECT TOP/LIMIT/ROWNUM 1` 检查所有允许表为空；存在陌生表或业务数据即阻断。首次校验失败的安装不能直接续跑已有表，只有“上次已通过校验 + 状态为失败或进程中断遗留的安装中 + 数据库目标未变”的未完成安装才允许重试；演示种子已开始后，原库从开启演示切回关闭演示会被阻断并要求使用新库，避免模块演示数据残留；
- 收尾：运行期连接可用时先执行 `StartupDataSynchronizer.SyncAsync("install", disableOrphanedMenus: false, requireInstalled: false)`，再执行 Verify；两者全部通过后才写安装完成标记。启动同步失败会使安装失败并归入 Verify，不再只告警后假报完成。运行期连接不可用时保留 `RequiresRestart`，写标记后由重启后的 HostedService 补跑同步。

### 3.5 启动期动作

`Install/StartupDataSynchronizer.cs`（新）+ `ModuleSeedSyncHostedService.cs`（瘦身为 5s 延迟 + 调用）

- 单一实现：内置客户端访问路径同步 + 策略缓存失效、业务唯一索引、模块种子、AI 内置资产；
- `SemaphoreSlim` 闸门保证"启动"与"安装收尾"不会并发跑同一份同步；
- 未配置连接或未完成安装时返回 false 并记日志，不抛异常；`Seeds:AutoSync=false` 只跳过模块种子缺补，客户端、唯一索引与 AI 资产仍执行；任一部分失败都返回 false。

### 3.6 前端

无需改动：`frontend/admin/src/views/_core/install/index.vue` 的完成页已按 `status.requiresRestart` / `status.restartHint` 两分支渲染，"前往登录"按钮不受 `requiresRestart` 控制；执行进度列表直接渲染 `status.steps[].message`，新文案自动显示。

### 3.7 需要固化的既有契约（不改代码，仅注释）

- `DomainEventOutboxRelay` 每轮重新读安装状态，并直接调用 `FreeSqlHandle.Reload(log: false)` 核对真实连接；配置已换但进程仍持旧库（`NotConfigured` / `RestartRequired`）时停止派发与清理，避免写向旧库。
- `ReadConfiguredConnection` 的磁盘回读保留为"热加载失败时的安全网"。

### 3.8 就绪探针的异常语义（实测后修正）

`DatabaseHealthCheck` 的 `IFreeSql` 原来由 `AddCheck<T>` 的注册工厂解析：空连接串时解析即抛，异常会穿出 `HealthCheckService`，被全局异常处理成 **HTTP 200 + code 500** —— 就绪探针失去 503 语义，负载均衡会照常放流量。改为 `LazyDatabaseHealthCheck`：把解析放进检查内部，解析失败即 `Unhealthy`。实测：修复前 `GET /health/ready` → `HTTP 200` + `code:500`；修复后 → `HTTP 503` + `"status":"Unhealthy"`。

## 4. 与原方案的差异（逐条）

| # | 原方案 | 现实现 | 原因 |
| --- | --- | --- | --- |
| 1 | `FreeSqlHandle.Swap` 原子替换 + 引用计数延迟回收 | 不替换已构建实例，三态判定 | DI 单例缓存使替换无法真正生效；引用计数还要侵入所有作用域 |
| 2 | HostedService 循环等待安装完成 | `StartupDataSynchronizer` 单一实现 + 闸门 | 避免 10s 抖动与并发重复执行 |
| 3 | `Install:HotReload` 开关 | 无开关 | 失败已自动降级；少一个配置键与 manifest 登记 |
| 4 | 新增 `Capabilities` 步骤、5 页向导 | 不新增步骤 | §6 被裁 |
| 5 | 刷新 `InstallStatusVo` 字段（`AutoReloaded` 等） | 不加字段，复用 `RequiresRestart` / `RestartHint` | 避免契约基线漂移；现有前端已能表达 |
| 6 | Redis"其余单例自动生效" | 补 `IRedisReconnectHandler` + 运行期库号 | 发布订阅与库号在启动期被固化 |

## 5. 被否决的需求（原 §6 加密 / AI / OSS / 其它参数）

| 需求 | 否决理由 | 替代路径 |
| --- | --- | --- |
| 安装期生成加密 key、写文件、一次性下载、指纹校验 | 与"密钥只走部署注入"治理约束冲突；安装器不该承担密钥生命周期；写错或丢失即数据永久不可解 | 部署侧注入 `Encryption__Password`；`ConfigConsistencyValidator` 启动期 fail-closed；轮换另立离线工具 |
| 安装期填 AI 默认模型 | 与管理端模型清单页重复，同一份 `sys_ai_model` 两条写入路径；探测失败/代理环境会拖长安装 | 登录后在 AI 配置页维护（热生效） |
| 安装期选 OSS 本地/S3 并填 AK/SK | 与管理端 OSS 配置页重复；本地存储切换本来就要重启 | 登录后在资源管理配置 |
| 安装期"其它参数"三分类 | 范围失控；原方案已裁到只剩 `Display:TimeZone` 等少量项 | 由部署配置管理 |

保留的唯一相关约束：**安装期不写任何密钥类配置**；`Encryption:Enabled=true` 而密钥非法时，启动自检仍是 Error 拒绝启动（既有行为，未改）。

## 6. 测试与验证

### 6.1 自动化（本次已跑，全绿）

```powershell
dotnet test tests/MudAdmin.ArchTests          # 83
dotnet test tests/MudAdmin.ContractTests      # 119
dotnet test tests/MudAdmin.UnitTests          # 1336
dotnet test tests/MudAdmin.Modules.Demo.Tests # 27
dotnet test tests/MudAdmin.Modules.Workflow.Tests # 762
dotnet test tests/MudAdmin.Modules.AiKnowledge.Tests # 34
dotnet test tests/MudAdmin.IntegrationTests --filter "<离线子集>"   # 258
```

前端门禁同步通过：`pnpm typecheck`、`pnpm lint`（0 error，13 个既有 warning）、`pnpm test:unit`（145 个测试文件、954 条用例）。

新增用例：

| 用例 | 断言 |
| --- | --- |
| `ConfigFileExtensionsTests.安装配置路径固定在内容根下且文件不存在也返回` | 写入方与读取方共用同一绝对路径（消除"写 A 读 B"） |
| `ConfigFileExtensionsTests.自定义安装配置路径应注册并可重载` | `Install:ConfigFile` 的相对路径按内容根解析，宿主监听并重载同一文件 |
| `ConfigFileExtensionsTests.向导写入配置后显式重载即可读到新值` | `TryReload` 后 `FreeSql:ConnectionString` / `Redis:Configuration` / `Redis:Database` 为新值 |
| `ConfigFileExtensionsTests.重载后选项监视器应看到新连接串` | 配置源重载 → `IOptionsMonitor.CurrentValue` 跟随（热加载的整条链路） |
| `FreeSqlHandleTests.未配置连接串时应抛出中文提示且每次解析都失败` | 中文文案 + 异常不被 DI 缓存（连续两次都抛） |
| `FreeSqlHandleTests.尚未构建实例时配置生效后应连到新库` | `Reload=Applied`，首次解析即新库（旧库文件根本没被创建） |
| `FreeSqlHandleTests.已按同一配置构建实例时重载应判定无需重启` | `Reload=Applied`（预填连接串场景） |
| `FreeSqlHandleTests.已按旧配置构建实例时重载应降级为需重启` | `Reload=RestartRequired`，且不去碰新库 |
| `RedisConnectionReloadTests.替换连接工厂后应指向新连接并释放旧连接` | 换目标后访问落到新连接，旧连接被释放 |
| `RedisConnectionReloadTests.热替换应建连并探活同一目标快照` / `配置在建连期间变化时不应记录错误目标` | 连接、库号、PING 与 `_applied` 来自同一配置快照 |
| `RedisConnectionReloadTests.新连接探活失败时应保留旧连接并释放未采用的连接` / `重连处理器失败后同配置重试应只补处理器不重复建连` | 失败不破坏旧连接、不泄漏新连接；连接已切换时同配置重试不重复建连 |
| `InstallStateSafetyTests.数据库连接串口令包含分隔符时应完整解析` / `缓存连接串应使用运行期同一解析器并强制独立库号` | 引号与值内 `;`/`=` 不被截断；缓存库号只取参数而非连接串 `defaultDatabase` |
| `InstallStateSafetyTests.缓存连接串口令含逗号时应明确拒绝而不是静默截断` / `InstallConfigWriterTests.缓存密码无法无损写入连接串时应拒绝` | 不支持转义的缓存口令在解析与写入两处都明确失败 |
| `InstallStateSafetyTests.已安装状态必须记录当前数据库目标` / `InstallServiceStateTests.部署库切换到另一个库后已安装状态应回到未安装` / `部署库未变化时应保持已安装状态` | 已安装状态与 `LastConfig` 数据库目标绑定，切库重新开放安装入口 |
| `InstallServiceStateTests.待重启时旧运行配置不应否定已写入的安装目标` | `RequiresRestart` 时以目标库为准，不被进程内旧配置误重置 |
| `InstallServiceStateTests.报告文件写入失败不得改写已安装状态` | 报告写入是 best-effort，状态仍为 Installed |
| `RedisPubSubTests.同频道重连后只投递给最新处理机` | 重连重放后旧处理机不会再次收到消息 |
| `RedisDistributedCacheTests.懒连接应使用连接自身的库号快照而非当前配置` | 配置库号抢先变化时，懒连接与热替换目标保持一致 |
| `PushSseTests` / `AiModelInvalidationServiceTests.首次安装未配置缓存时重连处理器仍应补订阅` | 启动时无 Redis 也会在首次成功切换后补订阅 |
| `DomainEventOutboxRelayTests` | 未配置、未完成安装或数据库目标需重启时停止派发，不触碰旧库 |
| `StartupDataSynchronizerTests` | 无安装标记可执行安装同步、宿主启动无标记跳过、`AutoSync=false` 仍执行必需同步、部分失败返回 false |
| `InstallStateSafetyTests` | 首次校验失败不得绕过冲突保护；有界空表探测覆盖五种数据库方言与表名转义 |
| `RedisConnectionReloadTests.未配置缓存连接时热替换应返回false` | 不抛异常，返回 false 交安装向导降级 |
| `RedisPubSubTests.重连后应按登记表重新订阅且同频道不累积处理机` | 同频道只保留最新处理机，重连时重新订阅且不累积 |
| `RedisDistributedCacheTests.缓存库号变化后后续操作应使用新数据库对象` / `异步写入与删除也应动态解析数据库` | HybridCache L2 的同步、异步读写均按当前库号动态解析 |
| `FreeSqlHandleTests.关闭自动建表后解析实例不得创建业务表` | `AutoSyncStructure=false` 不被忽略 |
| `FreeSqlHandleTests.从库尚未解析时允许按新配置启用并切换目标` / `从库已经解析后禁用从库应要求重启` | 从库启用状态与目标变化均按是否已解析判定 |
| `FreeSqlHandleTests.主库已构建后切换自动建表开关应要求重启` | 主库建表开关变化不静默生效 |
| `FreeSqlHandleTests.数据库需要重启时仍应尝试切换缓存` | 数据库 `RestartRequired` 不阻断 Redis 热加载 |
| `SecretGovernanceTests` | 开发请求/响应两套 1024 位 RSA 密钥独立配对；非法格式、Base64/Hex、生产短密钥与示例密钥（含等价重编码）被拒绝，两方向不同源放行 |
| `HealthCheckTests.数据库连接未配置时就绪检查应返回不健康而非抛异常` | 解析 `IFreeSql` 失败落在检查内部（Unhealthy），不穿出中间件 |
| `RedisServiceTests.模式删除应固定使用扫描时的连接与库号` | 配置库号在扫描后变化时，SCAN 与删除仍落在同一目标库，不跨库误删 |
| `SecretGovernanceTests.生产环境使用仓库开发RSA私钥应拒绝启动` | 通过示例私钥对应公钥的规范化 SPKI DER SHA-256 指纹识别仓库示例密钥，尾部冗余字节或交换 P/Q 的等价 PKCS#8 重编码也不能绕过生产治理 |
| `InstallStateSafetyTests` | `Failed` 与进程崩溃遗留的 `Installing` 在“同数据库目标且 Validate 曾成功”时允许续跑；演示种子已开始后禁止在原库关闭演示开关，切换数据库目标不受影响 |
| `AiModelInvalidationServiceTests` | HostedService 与 `IRedisReconnectHandler` 解析到同一个 Singleton，重连订阅不会丢失 |
| 前端 `access.test.ts` / 浏览器路由复验 | `system/ai-knowledge/index.vue` 已注册；`/ai/ai-knowledge` 实际加载列表 |
| 前端模块数据页浏览器复验 | 补装成功提示不再等待 Vxe 刷新 Promise；重复补装 `alreadyInstalled=true` 且新增计数全为 0 |

### 6.2 手工矩阵（已在 SQLite + 本地 Redis 上实测）

> 执行方式：`ASPNETCORE_ENVIRONMENT=Development dotnet run --project hosts/MudAdmin.Api`，库为 SQLite 文件（`E:\temp\mudadmin-e2e\*.db`），缓存为 `127.0.0.1:6379`，**全程不重启进程**。验证码用 `Auth__CaptchaEnabled=false` 临时关闭（仅为了脚本化登录，与本方案无关）。登录请求按 `[ApiEncrypt]` 契约做了 RSA+AES 加密。

**正例（向导写配置 → 热加载，7/7）**

| # | 步骤 | 实测结果 |
| --- | --- | --- |
| 1 | 无 `appsettings.Install.json` 启动 | `status=notInstalled`；启动日志两条降级提示（AI 失效订阅、SSE 单节点），符合预期 |
| 2 | **先**访问 `/health/ready`（制造"提前解析 FreeSql"的最坏顺序） | `HTTP 503`，体 `Unhealthy`，`database="数据库连接未配置或不可用"` |
| 3 | 走完向导（SQLite + Redis） | 7 步全 success；Config 步骤 61 ms，Schema 步骤 18 s |
| 4 | 不重启直接登录 | `/auth/login` 200；带 token 调 `/system/user/list` 200（total=3）、`/system/user/getInfo` 200 |
| 5 | 日志三行 | `运行期数据库连接将按新配置构建（provider=sqlite），无需重启` / `运行期缓存连接已切换：库号 0，旧连接最多等待 30 秒后释放` / `自检通过…运行期容器自检通过` |
| 6 | 完成页与探针 | `requiresRestart=false`、`restartHint=运行配置已自动生效，无需重启，可直接使用管理员账号登录`；`/health/ready` 200 `Healthy`（database 与 redis 两项均 Healthy） |
| 7 | 缓存确实换了连接 | 安装前进程完全没配 Redis；登录后 `Authorization:login:token:<jwt>` 出现在本地 Redis 键里（连上 Redis 直查确认） |

**反例（进程已按另一套连接串构建过 `IFreeSql`）**

| # | 步骤 | 实测结果 |
| --- | --- | --- |
| 1 | `--FreeSql:Provider=sqlite --FreeSql:ConnectionString=…old.db` 启动 | 启动成功（**坑**：只给连接串不给 provider 会回落 mysql，Quartz 建表阶段直接启动失败） |
| 2 | 访问 `/health/ready` 让实例落地 | `database=Healthy`（已连 old.db）、`redis=Unhealthy`、整体 503 |
| 3 | 向导指向另一库 `hotreload2.db` | `requiresRestart=true`；Config 步骤 `运行配置已写入，但热加载未生效（数据库连接已按旧配置建立），需重启服务` |
| 4 | 自检与启动期同步 | `自检通过…运行期连接未切换，需重启服务后生效`（回退安装期实例）；日志 `安装完成后的启动期数据同步未执行…请重启服务` |

结论：**"能证明才承诺"成立**——未提前构建时真的免重启，提前构建过就老实要求重启，两条路径都在真实进程上跑通了。

**2026-11-28 审计复验（隔离 SQLite + Redis DB 0）**：第二套安装在新目录、新状态文件和新数据库上重跑，`report-2.json` 为 `status=installed`、`requiresRestart=false`、安装快照 `demoData=false`；完成页显示“无需重启”，`/health/ready` 的 database/redis 均为 `Healthy`。使用隔离测试管理员登录后，首次补装与重复补装均成功，直接查询数据库确认 `sys.install.demoData=true`；`/install/status.demoData=false` 是安装时快照，不会因事后补装改写。AI 知识库菜单实际路由 `/ai/ai-knowledge` 加载成功，控制台无 error/warn。详细演示数据统计见 `docs/install-demo-data-plan.md` §6.3。

### 6.3 未覆盖（如实登记）

- MySQL / PostgreSQL / SQL Server / Oracle 的真实库（SQLite 走同一 `IFreeSql` 抽象，但建库、字符集、权限路径不同）；
- JobWorker 侧的配置跟进（本方案不改，设计上要求重启）；
- 集群多实例一致性（滚动更新负责）；
- 安装期 `Encryption`/`Oss` 等启动期键切换（本方案不再让向导写这些键）。

### 6.4 实测中发现的环境问题（已处理 / 待复测）

1. **Redis 认证路径**：2026-11-27 历史实测时本机 Redis 未设置密码，`password=letmein` 被 StackExchange.Redis 按“服务端无密码”继续使用；2026-11-28 复查时本机 Redis 已要求认证，因此本轮不能沿用历史结论，需在认证启用状态复跑“换连接后能写能读”。
2. **开发配置 RSA 方向错配**：已在 2026-11-29 审计中修复，`appsettings.Development.json`、`appsettings.Local.json` 与三端开发环境统一为请求/响应两套 1024 位开发密钥，分别配对且互不同源；`SecretGovernance` 分别校验两把密钥的格式，生产环境分别要求至少 2048 位并按公钥指纹拒绝示例密钥，不再要求请求私钥与响应公钥同源。

## 7. 风险与已知限制

1. **状态误报是唯一不可接受的失败**：所有降级路径都以"是否真的可用"为准（FreeSql 三态 + 运行期自检），宁可多要一次重启。
2. **热加载依赖"未被提前构建"**：若部署侧预填了另一套连接串且已有请求触发过 `IFreeSql`，安装完成会要求重启。这是有意为之（见 §3.2），不是缺陷。
3. **重连后的订阅恢复**：`SseSessionManager` 与 `AiModelInvalidationService` 已实现 `IRedisReconnectHandler`，启动时未配置 Redis 也会在首次成功切换后补订阅；单机部署不再需要为跨节点广播额外重启。Redis 旧连接仍采用最长 30 秒延迟释放，并非严格的命令引用计数，长事务或超长在途命令仍需连接层压测。
4. **重试语义**：Config 步骤 `forceRun` 会重写同一份文件（内容相同，原子替换），可安全重试。
5. **配置文件权限**：仍按进程默认权限落盘（不含密钥，只有连接串）。

## 8. 实施记录（文件清单）

| 文件 | 变更 |
| --- | --- |
| `framework/MudAdmin.Infrastructure/Configuration/ConfigFileExtensions.cs` | 路径统一、始终注册安装源、`reloadOnChange`、`TryReload` |
| `framework/MudAdmin.Infrastructure/Install/InstallExtensions.cs` | `ConfigFile` 走统一解析；注册 `StartupDataSynchronizer` / `IRuntimeConfigurationReloader`；重启提示注释修正 |
| `framework/MudAdmin.Infrastructure/Install/RuntimeConfigurationReloader.cs` | 新增：配置源 → 数据库 → 缓存的热加载编排 |
| `framework/MudAdmin.Infrastructure/Install/StartupDataSynchronizer.cs` | 新增：启动期动作单一实现（闸门 + 幂等 + 统一异常边界），`AutoSync=false` 只跳过模块种子 |
| `framework/MudAdmin.Infrastructure/Install/ModuleSeedSyncHostedService.cs` | 瘦身为"延迟 5s + 调用 Synchronizer" |
| `framework/MudAdmin.Infrastructure/Install/InstallService.cs`、`InstallStateStore.cs` | 注入 scope 工厂/热加载器/启动同步；Config 步骤写后热加载（forceRun）；仅同目标且校验通过的 `Failed`/`Installing` 可续跑；已安装状态必须与 `LastConfig` 数据库目标一致；持久化演示种子已开始标记并阻断原库关闭演示开关；先启动同步再 Verify，最后写完成标记；重启提示必须同时证明配置、数据库与缓存就绪 |
| `framework/MudAdmin.Infrastructure/Install/InstallService.Seeding.cs` | Verify 改用运行期容器 + 缓存读写往返；热加载失败回退安装期实例；补全管理员、岗位、客户端、演示数据与授权校验；报告写入改为 best-effort；缓存口令不可无损写入时拒绝生成配置 |
| `framework/MudAdmin.Infrastructure/Install/InstallService.Probes.cs` | 有界空表探测覆盖五种方言；数据库连接串改用通用解析器；缓存连接串与运行期共用解析器且库号只认 `Redis:Database`；磁盘回读注释改为"热加载失败安全网" |
| `framework/MudAdmin.Persistence.FreeSql/Persistence/FreeSqlHandle.cs` | 新增：实例句柄 + `FreeSqlReloadResult` 三态 |
| `framework/MudAdmin.Persistence.FreeSql/Persistence/FreeSqlConfigurator.cs` | 工厂改为读 `IOptionsMonitor`，keyed 单例委托句柄 |
| `framework/MudAdmin.Persistence.FreeSql/PersistenceServiceCollectionExtensions.cs` | 去掉重复 Bind；数据库就绪检查改注册 `LazyDatabaseHealthCheck` |
| `framework/MudAdmin.Persistence.FreeSql/Health/LazyDatabaseHealthCheck.cs` | 新增：解析失败落在检查内部，保证探针返回 503 而不是抛异常 |
| `framework/MudAdmin.Caching.Redis/LazyConnectionMultiplexer.cs` | 连接 + 库号原子目标快照、`TryReload` 与延迟释放旧连接 |
| `framework/MudAdmin.Api.Contracts/Caching/IRedisReconnectHandler.cs` | 新增：跨模块重连处理契约 |
| `framework/MudAdmin.Caching.Redis/RedisDistributedCache.cs` | 新增：HybridCache L2 每次动态解析当前库，避免缓存旧 `IDatabase` |
| `framework/MudAdmin.Caching.Redis/RedisConnectionReloader.cs` | 连接持有者 + 并发闸门 + 同一目标快照建连/PING + 失败释放 + 连接与处理器分别记录（处理器失败重试不重复建连） |
| `framework/MudAdmin.Caching.Redis/RedisPubSub.cs` | 订阅登记 + 重连重放 + 同频道替换处理机 |
| `hosts/MudAdmin.Api/Push/SseSessionManager.cs`、`framework/MudAdmin.Ai/AiModelInvalidationService.cs` | 实现重连处理，首次安装后补订阅 |
| `framework/MudAdmin.Persistence.FreeSql/Persistence/Outbox/DomainEventOutboxRelay.cs` | 每轮核对 `FreeSqlHandle` 真实状态，需重启时停止派发和清理 |
| `framework/MudAdmin.Caching.Redis/RedisService.cs`、`RedisCacheAdmin.cs` | SCAN、DBSIZE、INFO、读写与模式删除统一解析连接 + 库号原子目标；删除沿用扫描时的目标 |
| `framework/MudAdmin.Ai/AiServiceCollectionExtensions.cs` | HostedService 与重连处理器共享同一个 `AiModelInvalidationService` Singleton |
| `framework/MudAdmin.Identity/Security/SecretGovernance.cs` | 校验 RSA 格式、配对与生产密钥长度，并按 DER 指纹拒绝仓库开发私钥 |
| `framework/MudAdmin.Caching.Redis/CachingServiceCollectionExtensions.cs` | 统一连接持有者，注册重连处理器 |
| `tests/MudAdmin.UnitTests/ConfigFileExtensionsTests.cs`、`FreeSqlHandleTests.cs`、`RedisConnectionReloadTests.cs`、`RedisServiceTests.cs`、`RedisDistributedCacheTests.cs`、`RedisPubSubTests.cs`、`AiModelInvalidationServiceTests.cs`、`DomainEventOutboxRelayTests.cs`、`InstallStateSafetyTests.cs`、`InstallServiceStateTests.cs`、`InstallConfigWriterTests.cs`、`StartupDataSynchronizerTests.cs`、`SecretGovernanceTests.cs`、`Install/DemoDataSeederTests.cs` | 新增/适配安装、热加载、Redis、演示事务、密钥治理回归用例；完整 UnitTests 数量见 §6.1 |
| `frontend/admin/src/router/component-views.ts`、`frontend/admin/src/router/access.test.ts` | 注册 AI 知识库视图并增加安装相关菜单映射门禁 |
| `frontend/admin/src/views/system/module-seed/index.vue` | 补装确认操作不再等待 Vxe 刷新 Promise，避免接口成功后弹窗一直加载 |
| `docs/install-wizard-prd.md` | §1.1 假设、§5.3 形态表、FR-06/FR-07 生效方式、D5、§13 实现对照同步 |
