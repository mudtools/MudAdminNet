# MudAdmin.Caching.Redis 代码审查与重构方案

> 审查日期：2026-12-22
> 审查范围：`backend/framework/MudAdmin.Caching.Redis`（11 个 `.cs`，约 1,282 行，不含 `bin/`、`obj/`），并交叉核对 `Api.Contracts/Caching`、`SharedKernel/Options/RedisOptions`、`MudAdmin.AI`、`MudAdmin.Install`、`MudAdmin.Hosting` 的调用方与 `tests/MudAdmin.ArchTests` 门禁。
> 审查维度：上帝类 / 模块化幻象 / 无架构意识 / 代码膨胀 / 架构腐化
> 审查方式：静态阅读 + 调用面核对（DI 注册、宿主组合根、安装热加载、重连处理器消费方）。**原审查为只读；本次评审后已按 P0 → P1 → P2 分阶段实施并跑通门禁。**
> 评审与实施：三视角评审结论、对原方案的修订决定与落地状态回填见「〇、三视角评审结论与实施状态」；下文「原方案」指本文档第一至四节的原始内容。

---

## 〇、三视角评审结论与实施状态

> 本节为审查完成后补充：先给三视角评审结论与对原方案的修订，再回填 P0/P1/P2 落地状态。

### 0.1 高级程序员视角：问题真实性、必要性与最优解

- **问题真实性**：原方案列出的问题逐项在源码中复核成立——
  - 「SCAN+按模式删除」双实现：`RedisService.cs:119-129` 逐键删除 vs `RedisCacheAdmin.cs:113-134` 批量 256，`pageSize: 200` 散落 3 处（`RedisService.cs:125`、`RedisCacheAdmin.cs:26`、`:119`）；
  - `DistributedLock.Redis` 全仓无 `using DistributedLock`，仅存在于 `Directory.Packages.props:143/179` 与 `MudAdmin.Caching.Redis.csproj:19`；
  - `LazyDispatchProxy.Invoke` 10 分支方法名字符串 switch（`LazyConnectionMultiplexer.cs:171-195`）；
  - `ReloadAsync` 72 行、4 次 `SameTarget` 复核、两个可空字段表达隐式状态（`RedisConnectionReloader.cs:69-140`）；
  - `IAtomicScript.ExecuteAsync(string script, ...)`（`IAtomicScript.cs:10`）确认为通用脚本端口，消费者为 `RedisRateLimiter.cs:39` 与 `AiQuotaReserver.cs:78/102/121`；另有不经端口的私有 Lua `TakeScript`（`RedisService.cs:145`）；
  - `IServiceProvider` 构造注入 + 白名单登记（`RedisConnectionReloader.cs:32/52/195`、`ServiceProviderInjectionArchitectureTests.cs:16`）；
  - `GodClassArchitectureTests` 扫描目录常量清单（`GodClassArchitectureTests.cs:25-70`）确认不含 `Caching.Redis`。
- **两处事实修正（原方案遗漏/失准）**：
  1. **3.2 的实现者清单不完整**：`IRedisReconnectHandler` 实际有 4 个实现者，除 `RedisPubSub`、`AiModelInvalidationService`、`AiQuotaInvalidationService` 外，还有 `hosts/MudAdmin.Api/Push/SseSessionManager.cs:24,247`（注册于 `ApiCompositionExtensions.cs:135-136`）。更名影响面为 4 实现者 + 4 处注册（Caching/AI×2/Api），不是 3 个。
  2. **3.4 的验证清单引用了不存在的用例**：当前代码库没有 `Requires=Redis` 标记的连接热替换/订阅重放集成用例（全量 grep 无命中）；相关覆盖由 `tests/MudAdmin.UnitTests/Caching/RedisConnectionReloadTests.cs`（6 用例）与 `RedisPubSubTests.cs` 承担。P2 验证清单据此调整，不新增该标记。
- **必要性**：项目未发布、无历史数据与兼容负担，命名与契约收紧属纯负债，一步到位优于保留过渡形态。
- **最优解评估**：总体取舍认可（保留 `RedisService` 三端口聚合、共享实现核心而非契约、不做脚本平台）。两点加强：
  - **P0-2 必须让业务侧也走批量删除**：若 `RedisService.RemoveByPatternAsync` 仍逐键删除，则"字典整类清理/翻译失效仍是每键一次 RTT"这一原方案要解决的核心痛点没有落地，共享核心就失去意义。现有 `RedisServiceTests` 对单键重载的断言需同步改为数组重载。
  - **P1-1 顺带收编私有脚本**：`RedisService.TakeAsync` 的 `TakeScript` 一并纳入 `RedisScript` 常量管理，避免"端口脚本载体化、类内私有脚本仍裸奔"的新双轨。
- **冗余排查**：`ICacheStore.RemoveByPatternAsync` 有真实调用方（`StartupDataSynchronizer.cs:238-239`、`SysDictTypeCommands.cs:159-160`、`SysConfigCommands.cs:152`、`AiSkillCatalog.cs:75`），不是死代码；`ICacheStore`/`ICacheAdmin` 的端口分离正确，共享实现核心即可。
- **一处否决**：P2-2 的"首次建连日志移出代理锁"**不做**。日志发生在双重检查锁内是懒加载"只建一次"语义的必然位置；真移出需改为锁外建连 + 额外并发去重，风险显著大于收益。该风险记录为已知可接受项。

### 0.2 系统架构师视角：闭环、合理性与兼容性

- **前后端逻辑闭环**：全部改动限制在后端内部契约与适配器层。`ICacheAdmin` 契约不变 → 监控端点 OpenAPI 与响应结构零变化 → 管理端缓存监控页无需联动；`RedisScript`、重连处理器命名均不出现在 HTTP/SSE 路由、错误码或推负载协议中。SSE 跨节点链路因 `SseSessionManager` 作为第 4 个 handler 被纳入更名范围而保持行为等价。
- **架构合理性**：分层引用方向不变（`Caching.Redis` 仍只引用 SharedKernel + Api.Contracts）；契约文件保留在 `Contracts/Caching` 目录与命名空间，避免 namespace 迁移带来的批量 `using` 改动；更名波及 Hosting / Install / AI / Api 组合根与对应测试，全部为编译期可见改动。
- **命名决定**：采用 `IConnectionSwappedHandler.OnConnectionSwappedAsync`（比原方案候选 `IInfrastructureConnectionSwapped` 更短、语义同粒度），且方法名一并中性化——只改接口名会留下"接口中性、方法仍 Redis"的半吊子状态。
- **状态机重构的外部可见面**：P2-1 把 `bool` 升级为三态后，`RuntimeReloadResult` 需增加"订阅待重建"表达，`InstallConfigPublisher` 的安装结果文案随之区分（成功 / 订阅重建中自愈 / 需重启），`InstallStatusService.RestartTargetAppliedAsync` 的判定同步收紧。属用户可见文案变化，符合"未发布、一步到位"的约束。
- **AI 对 `IOptions<RedisOptions>` 的依赖保留**：`AiModelInvalidationService.cs:27`、`AiQuotaInvalidationService.cs:25` 读取的是"缓存能力是否启用"这一配置事实，不是连接细节；另造中性状态端口会引入并行真值源，收益不足（否决该可选延伸）。

### 0.3 质量保障视角：测试方案可落地性

- **可落地**：现有 NSubstitute 假连接基座成熟（`RedisConnectionReloadTests.CreateConnection`、`RedisServiceTests`），P0-2 / P0-4 / P1-4 均可照此模式直接补测，无需真实 Redis。
- **对原方案测试设计的三点修订**：
  1. **P1-1 验收不用源码正则 ArchTest**（多行 raw string 参数正则脆弱、易误伤）：改为「契约签名收敛（编译期强制）+ UnitTests 新增 `RedisScript` 一致性用例」——断言脚本 `KeyCount` 与其正文中 `KEYS[n]` 最大下标一致、与调用点实参个数一致。
  2. **P1-4 阈值对齐仓库现行口径**：`DocumentsMaxMethodLines` / Workflow `MaxMethodLines` 均为 120，原建议的 80 与现状不一致；采纳 120。且只做方法长度扫描，不加"单文件类型数上限"（避免误伤 `LazyConnection.cs` 这类有意的单文件多类型）。
  3. **白名单命令断言扫描范围扩到两个类**：`RedisCacheAdmin` + `RedisService` 共用同一命令白名单集合（INFO/DBSIZE/SCAN/字符串/集合/哈希/列表/锁/脚本），未来在任一类里加 CONFIG/DEBUG 等命令即红。
- **新增/调整的落地测试清单**：

| 测试 | 位置 | 覆盖点 |
| --- | --- | --- |
| `RedisKeyScanTests` | `UnitTests/Caching/`（新增） | 模式删除分批行为（批大小边界）、计数与截断语义；`RedisService`/`RedisCacheAdmin` 两入口语义一致 |
| `RedisProbeClassifyTests` | `UnitTests/Caching/`（新增） | auth / network / other 三类样本按异常类型优先分类，关键词兜底 |
| `RedisScriptContractTests` | `UnitTests/Caching/`（新增） | `RedisScript.KeyCount` 与脚本 KEYS 下标、调用点实参个数一致 |
| `RedisServiceTests`（调整） | `UnitTests/Caching/` | 模式删除断言改为批量数组重载 |
| `RedisConnectionReloadTests`（调整+扩展） | `UnitTests/Caching/` | 构造签名改 `IEnumerable<...>`；新增 `ConnectionReady`（部分成功）与三态映射用例 |
| `GodClassArchitectureTests`（扩展） | `ArchTests/SourceHygiene/` | `Caching.Redis` 方法行数门禁 + `RedisCacheAdmin`/`RedisService` 命令白名单源码断言（带金丝雀自证） |

- **明确不在无 Redis CI 中断言的边界**：真实建连、SCAN 游标行为仍以替身单测为准；懒连接特性决定首访才建连，不新增外部依赖标记。

### 0.4 对原方案的修订决定汇总

| 原方案条目 | 评审结论 | 处置 |
| --- | --- | --- |
| 3.2 `IRedisReconnectHandler` 更名 | 实现者清单漏 SseSessionManager | 更名范围扩到 4 实现者 + 4 处注册；方法名一并改 `OnConnectionSwappedAsync` |
| 3.2 可选：AI 改用中性状态端口 | 并行真值源，收益不足 | 否决，保留 `IOptions<RedisOptions>` 判配 |
| 3.4 重点用例 `Requires=Redis` | 用例不存在 | 调整为现有 UnitTests/Caching 用例 + 新增部分成功用例 |
| 4.2 / P2-2 建连日志移出锁 | 需改懒加载并发模型，风险大于收益 | 否决该项，其余瘦身保留 |
| P0-2 共享 SCAN 核心 | 业务侧须一并批量删，否则目标未达成 | `RedisService` 同步改批量并更新单测断言 |
| P1-1 脚本载体 | 私有 `TakeScript` 会形成新双轨 | 一并纳入 `RedisScript` 常量 |
| P1-1 验收用 ArchTests 校验 KEYS 数 | 多行脚本正则脆弱 | 改为 UnitTests 一致性用例 |
| P1-4 阈值 80 行 | 与仓库现行 120 不一致 | 采用 120；只做方法长度扫描 |
| P1-4 白名单命令断言 | 仅 RedisCacheAdmin | 扩到 RedisCacheAdmin + RedisService |
| 5.2 移除 `Microsoft.Extensions.Configuration` | 传递依赖可满足编译 | 保留观察：`AddMudAdminRedis(IConfiguration)` 直接使用 `IConfiguration` 类型，显式声明更符合"直接使用显式声明"约定 |

### 0.5 落地状态回填

> 实施完成后回填（本节由实施过程追加）。

#### P0 · 低风险清理（已全部落地）

| 条目 | 落地情况 |
| --- | --- |
| 5.1 csproj 残留包 | `MudAdmin.Caching.Redis.csproj` 删 `DistributedLock.Redis`，`Directory.Packages.props` 同步删 net10/net11 两组版本 |
| 2.1 SCAN 双实现 | `RedisKeyScan` 为唯一核心（SCAN 分页 + 每批 256 个 `KeyDeleteAsync`），`RedisService` 与 `RedisCacheAdmin` 均复用；单测断言同步更新为批量语义 |
| 1.2 文件名不符 | `LazyConnectionMultiplexer.cs` 更名 `LazyConnection.cs`；`LazyDispatchProxy.Invoke` 的魔法字符串改为 `nameof` 常量拼接，并移除 `PreserveAsyncOrder` / `IncludeDetailInExceptions` 两个 StackExchange.Redis 3.x 已废弃成员的强类型分支 |
| 4.4 Probe 分类 | `RedisProbe.Classify` 关键词改为数组常量 |
| 4.3 缓存样板 | `RedisDistributedCache` 的 sync/async 过期换算合并为 `ResolveEntry`（null=持久、Zero=按删除处理） |

#### P1 · 契约收紧与门禁补位（已全部落地）

| 条目 | 落地情况 |
| --- | --- |
| 3.1 脚本载体 | 新增 `RedisScript(string Name, string Body, int KeyCount)`；`IAtomicScript.ExecuteAsync` 改以该载体传参；`RedisService` 的内部脚本一并纳入公共常量；`AiQuotaReserver` 等调用点同步改造 |
| 3.1 一致性用例 | 新增 `RedisScriptContractTests`：KEYS 最大下标与 `KeyCount` 一致、脚本名唯一且含返回、空结果为 null、非数值结果记告警并返回 null |
| 3.2 契约更名 | `IRedisReconnectHandler` → `IConnectionSwappedHandler`，方法 `OnRedisReconnectedAsync` → `OnConnectionSwappedAsync`；范围覆盖全部 4 个实现者（RedisPubSub、SseSessionManager、AiModelInvalidationService、AiQuotaInvalidationService）及注册/测试 |
| 3.3 服务定位 | `RedisConnectionReloader` 去掉 `IServiceProvider`，改构造注入 `IEnumerable<IConnectionSwappedHandler>`；ArchTests 白名单同步删除 |
| 5.4 结构门禁 | `GodClassArchitectureTests` 增加 `Caching.Redis` 专节：命令白名单（RedisCacheAdmin + RedisService + RedisKeyScan）+ 单方法有效行数上限 120，各配正/反向样本用例 |

#### P2 · 结构重构（已全部落地）

| 条目 | 落地情况 |
| --- | --- |
| 4.1 状态机三态 | 新增 `RedisReloadOutcome` / `RedisReloadPhase`（NotApplied / ConnectionReady / HandlersReady），`ReloadAsync` 不再用布尔掩盖「连接已切、订阅降级」；Install 侧 `RuntimeReloadResult`、`InstallConfigPublisher` 文案、`InstallStatusService` 三态联动 |
| 4.2 / P2-2 建连日志移出锁 | 按 0.4 评审结论否决，未改动懒加载并发模型 |

#### 实施中发现并修复的回归（不在原方案内）

P1-3 把处理器改为构造注入后，DI 图出现**构造环**：`RedisConnectionReloader` ← `IEnumerable<IConnectionSwappedHandler>` ← `RedisPubSub`/`SseSessionManager` ← `IConnectionMultiplexer`/`IPubSubBus` ← `RedisConnectionReloader`。表现为宿主能正常启动，但任何触发该服务图解析的请求会沿 DI 调用链无限递归，被 `StackGuard` 转成等待而挂起（ContractTests 中 MCP 与 OpenAPI 组用例全部超时，stash 回基线同用例 9 秒通过）。

修复方式：`AddMudAdminRedis` 增加 `Lazy<IConnectionMultiplexer>` 桥注册（`IConnectionMultiplexer` 仍解析为同一代理，语义不变），`RedisPubSub` 改注入 `Lazy`，使处理器在构造期不再回溯连接持有者；`HostCompositionDiTests` 增加「热替换处理器集合 + 连接代理必须可整体解析」断言，作为该环的长期门禁（ArchTests 扫源码，看不见运行时 DI 图）。

#### 验证记录

| 项 | 结果 |
| --- | --- |
| `dotnet build MudAdmin.slnx` | 0 error / 0 warning（net10 + net11） |
| `MudAdmin.UnitTests`（net10） | 3092 通过 / 3 失败 / 2 跳过；3 个失败均为 `Documents.MediaRefExtractorTests`，stash 回基线复跑同样失败，属既有问题、与本次无关 |
| `MudAdmin.IntegrationTests.HostCompositionDiTests` | 5 / 5 通过（含新增构造环断言） |
| `MudAdmin.ContractTests.McpClientToolSourceTests` | 8 / 8 通过（18 s；修复前整类挂起） |
| `MudAdmin.ArchTests` | 278 / 278 通过（含本轮新增 4 条缓存适配器用例） |
| `MudAdmin.ContractTests` | 177 / 177 通过（1 m 16 s，修复前整类挂起） |
| `./tools/gate.ps1` | 总耗时 690.4 s；ArchTests 278、ContractTests 177、IntegrationTests(Fast) 全绿，AiKnowledge.Tests 777/781、Demo 28、DocumentLibrary 148、Workflow 1061、UnitTests 3092/3097 通过 |
| gate 墙内失败归属 | 4 个失败全部为**既有失败**：UnitTests `Documents.MediaRefExtractorTests` 3 个、AiKnowledge `IndexAttachmentProcessorTests.文本附件应上传登记并并入正文与分段` 1 个；均已 `git stash` 回基线单跑复现同样失败，与本次改动无关（本次未顺手修复，避免扩大 diff） |



## 一、总体结论

本适配器整体质量**高于业务模块层的平均水平**：契约面干净（零 Redis 客户端类型泄漏）、注释规范（中文、解释"为什么"而非复述实现）、分层引用正确（仅 SharedKernel + Api.Contracts + 基础设施包）、无 `DateTime.Now` / `new JsonSerializerOptions(...)` 违规，且已经通过"监控端口与读写端口分离""单一连接多路复用""懒连接不阻断首次安装"等设计体现了清晰的架构意图。

但存在 **1 个高风险结构点（连接热替换状态机）+ 3 个中风险结构点（模式删除双实现、反射式懒连接代理、契约命名泄漏 Redis 语义）+ 若干清理项**。核心矛盾是：**"连接生命周期治理"被压在两个 200+ 行文件里，而契约层对"脚本 / 重连处理器"这类跨程序集能力又缺乏足够约束**。

| 维度 | 风险等级 | 概况 |
| --- | --- | --- |
| 上帝类 | 🟡 中 | `RedisService` 单类聚合 3 个端口共 16 个方法（方法均短小，属"能力总线"而非典型上帝类）；`LazyConnectionMultiplexer.cs` 单文件 4 类型；`RedisConnectionReloader` 252 行承担连接生命周期/状态机/处理器编排 |
| 模块化幻象 | 🟠 中高 | 「SCAN+按模式删除」在 `RedisService` 与 `RedisCacheAdmin` 各有一份实现，策略不一致（逐键 vs 批量 256）；文件名 `LazyConnectionMultiplexer.cs` 与主类型 `LazyConnection` 不符；`pageSize: 200` 字面量散落 3 处 |
| 无架构意识 | 🟠 中高 | `IAtomicScript.ExecuteAsync(script, keys, args)` 把裸 Lua 文本开放为通用端口，脚本与调用点跨程序集分离；`IRedisReconnectHandler` 契约名带具体实现技术（Redis），被 `MudAdmin.AI` 实现并被迫注入 `IOptions<RedisOptions>`；`RedisConnectionReloader` 注入 `IServiceProvider` 做服务定位（虽在允许白名单内） |
| 代码膨胀 | 🟠 中高 | `RedisConnectionReloader.ReloadAsync` 约 72 行、多层嵌套 + 双重配置比对；`LazyDispatchProxy.Invoke` 10 分支魔法字符串 switch + 反射兜底；`RedisDistributedCache` 4 对 sync/async 重复样板；`RedisProbe.Classify` 关键词包含链 |
| 架构腐化 | 🟠 中高 | csproj 残留**无任何使用**的 `DistributedLock.Redis` 包；`Microsoft.Extensions.Configuration` 完整包疑似过重（类库只需 Abstractions）；`AllowAdmin = true` 解除全部 admin 命令客户端门禁（注释已声明动机，但未上升为可测约束）；`GodClassArchitectureTests` 扫描范围**不含** `Caching.Redis`，本程序集零结构门禁 |

---

## 二、逐项问题清单

### 1. 上帝类（职责过载 / 方法过多 / 分支过密 / 同时操作多类数据）

#### 1.1 【中】`RedisService` —— 3 个语义不同的端口聚合在一个单例实例上

`RedisService.cs:18`：`RedisService : ICacheStore, IDistributedLock, IAtomicScript`，共 16 个端口方法（13 + 2 + 1）。方法本身都很短（1~15 行）、序列化统一走 `JsonDefaults.Web`，**不是典型上帝类**；但三类能力的边界完全不同：

- KV 读写与集合语义（`ICacheStore`）：带 JSON 编解码、批处理分片、单键损坏降级；
- 分布式锁（`IDistributedLock`）：无序列化、token 语义；
- 原子脚本（`IAtomicScript`）：把 Lua 执行暴露成通用能力。

三者共用同一单例是 DI 装配的有意选择（`CachingServiceCollectionExtensions.cs:27-30` 三次解析同一实例），省下了额外实例成本；代价是**任一端口的演进都会牵制另外两个**（例如未来锁需要独立库号/独立超时，或脚本端口要加白名单校验，都必须拆类并同步改注册）。`ICacheStore` 自身 13 个方法也偏宽（字符串、集合、自增、GETDEL 混装），但每个方法语义内聚，暂不需要拆。

**建议**：保留聚合现状（拆分收益低于改动风险），但在类头 `<summary>` 明确「本类是 Redis 能力总线的单例实现，三个端口共享同一连接与序列化出口」，并约定新增端口方法前先评估是否属于"KV 读写"语义；中期优先把 `IAtomicScript` 的实现拆到独立内部类型（见 3.1 与 P1）。

#### 1.2 【中】`LazyConnectionMultiplexer.cs` —— 文件名与内容不符的单文件多类型

`LazyConnectionMultiplexer.cs` 225 行内含 4 个类型：静态工厂 `LazyConnection`（13）、目标快照 record `LazyConnectionTarget`（32）、标记接口 `IConnectionMultiplexerProxy`（54）、动态代理实现 `LazyDispatchProxy`（57）。文件名叫 "Multiplexer"，但项目里并不存在该类型，读者按图索骥会落空；真正的复杂度中心 `LazyDispatchProxy` 与工厂挤在同一文件，职责不同（代理转发 vs 创建/替换/解析快照）。

**建议**：文件改名 `LazyConnection.cs`（或拆出 `LazyDispatchProxy.cs` 独立成文件）；至少保证"文件名 = 主类型名"的仓库惯例。

#### 1.3 【低-中】`RedisConnectionReloader` —— 连接生命周期 + 状态机 + 处理器编排 + 日志

`RedisConnectionReloader.cs` 252 行：连接持有者、目标快照比较（`SameTarget`/`IsApplied`/`AreHandlersApplied` 三个近重复判定）、重连处理器编排、`Dispose`、6 条日志。单看没有"同时操作多类数据"，但**一个类承担了"连接对象生命周期管理"与"多组件重放编排"两件事**，且状态机隐式编码在三字段里（详见 4.1）。与 `FreeSqlHandle` 的分工（连接重建 vs 句柄失效）对比，这里把编排也收了进来。

---

### 2. 模块化幻象（拆分是否真实 / 语义是否内聚）

#### 2.1 【高】「SCAN + 按模式删除」两份实现，策略与返回语义都不一致

- `RedisService.RemoveByPatternAsync`（`RedisService.cs:119-129`）：SCAN 游标逐键 `KeyDeleteAsync`，无返回值；
- `RedisCacheAdmin.RemoveByPatternAsync`（`RedisCacheAdmin.cs:113-134`）：SCAN + 每 256 键批量 `KeyDeleteAsync`，返回删除总数。

同一职责（按模式清键）存在两套代码，且**优化只落在监控路径**：业务侧翻译缓存失效、字典整类清理等大范围删除仍走逐键删除，每次删除都是一次 RTT，既慢又长时间占用连接。此外 `pageSize: 200` 在 `RedisService.cs:125`、`RedisCacheAdmin.cs:26` 与 `:119` 三处重复字面量。

**建议**：在适配器内部抽 `internal static class RedisKeyScan`（或 `RedisKeyspace`）承载「枚举 + 批量删除」核心，参数化批大小/是否计数/上限；`RedisService` 与 `RedisCacheAdmin` 各自做端口语义封装（前者丢弃计数、后者返回计数）。注意：这两个方法语义不必强行合并成一个公共端口——`ICacheStore` 与 `ICacheAdmin` 的分离（业务不可拿键空间扫描能力）是正确的，**共享的应是实现核心，不是契约**。

#### 2.2 【低】INFO 文本解析内嵌在监控实现里

`RedisCacheAdmin.GetCommandStatsAsync`（60-76）读 `INFO commandstats` 后用私有 `ExtractNumber`（137-147）做字符串截取，section 名 `"commandstats"` 硬编码、与契约注释重复。解析与读取耦合在同一类可接受（避免为 6 行逻辑新建文件），但 `ExtractNumber` 对缺失分隔符的兜底（返回空串/尾部切片）没有测试覆盖，命令统计数字异常时监控页会静默显示空白。

**建议**：保留位置，补一条单元测试（可用 `InternalsVisibleTo` 已开放的 `MudAdmin.UnitTests`）；若后续再增加 INFO 解析场景，再提取 `RedisInfoParser`。

#### 2.3 【低】订阅回调的执行模型与契约承诺存在落差

`IPubSubBus.SubscribeAsync` 注释承诺「同一通道重复订阅会替换为最新处理机」，实现用 `_subscriptions[channel] = ...` 覆盖 + 先 `Unsubscribe` 再 `Subscribe`（`RedisPubSub.cs:50-53、78-89`），同连接内成立；但回调经 `Task.Run` 进入线程池（`RedisPubSub.cs:99`）且旧回调的在途任务无法取消——热替换时 `previous.UnsubscribeAll()` 之后，旧连接遗留的回调任务可能在新 handler 已接管后仍然执行一次。对于 SSE 广播、AI 失效这类幂等 handler 无实际影响，但契约层面"替换即停旧"并未完全兑现。

**建议**：不改变现有行为，只在契约注释中把承诺收敛为「同一通道的**派发**替换为最新处理机；旧回调的在途任务不保证取消」，避免调用方基于错误假设做去重。

---

### 3. 无架构意识（签名冗长 / 跨模块靠长参数传递）

> 说明：本项目**没有典型的超长方法签名**（最长 4 参：`ExecuteAsync`、`TryAcquireAsync`；其余 ≤3 参），跨模块传参基本走对象/端口。以下问题集中在"端口抽象的定位"。

#### 3.1 【高】`IAtomicScript` 把「任意 Lua 脚本」开放成契约端口，脚本与调用点跨程序集分离

`IAtomicScript.cs:7-11`：`Task<long?> ExecuteAsync(string script, string[] keys, string[]? args, ...)`。当前消费者两处：限流（脚本常量在本类内，`RedisRateLimiter.cs:19-25`）与 AI 配额预留（脚本在 `MudAdmin.AI/Quota/AiQuotaReserver.cs`）。这带来三个结构性问题：

1. **脚本漂移**：Lua 逻辑散落在各调用方，排障需在多个程序集间拼接"哪个脚本打到哪些 KEY 上"；脚本与 KEYS/ARGV 的正确性无任何编译期或门禁校验（写错下标、返回非数值都会在运行期以 `InvalidCastException`/静默错误呈现）；
2. **契约等价于"通用命令执行器"**：任何拿到 `IAtomicScript` 的代码都能对任意 key 执行任意脚本，端口本身不提供任何领域语义；
3. **`long?` 返回约定靠自觉**：布尔/浮点结果强转 `(long)result` 会失败，注释只说"数值结果"。

**建议（两案，推荐 A）**：
- **A. 脚本载体化**：定义不可变 `RedisScript`（`sealed record RedisScript(string Name, string Body, int KeyCount)`，可含 SHA/常量），端口改为 `Task<long?> ExecuteAsync(RedisScript script, string[] keys, string[]? args, ...)`；脚本集中声明在 `Contracts/Caching/Scripts/`（如 `RateLimitScripts.FixedWindow`、AI 侧脚本因属模块私有可留在 AI 适配器内并以 `RedisScript` 构造）。收益：脚本可检索、可加 ArchTests 校验"KEYS 数量 == KeyCount""只允许白名单脚本名"；改动面：限流器 + AI 预留 + 对应测试。
- **B. 具名操作下沉**：取消通用脚本端口，改为 `IRateLimitCounter` / `IQuotaReservationScript` 等具名端口或直接进入各用例私有实现。语义最强，但通用性下降、未来每加一种原子操作都要动契约。
- 无论 A/B，`long?` 应补充"脚本必须返回整数"的显式约定并在实现里对非数值返回做防御性处理（记 Warning + 按约定值返回）。

#### 3.2 【中】`IRedisReconnectHandler` 契约名绑定具体技术，AI 适配器被迫认知 Redis

`Api.Contracts/Caching/IRedisReconnectHandler.cs:7-11` 名为 "Redis"，实现者跨三个适配器：`RedisPubSub`、`MudAdmin.AI/AiModelInvalidationService.cs:22`、`AiQuotaInvalidationService.cs`。其中 AI 的两个服务还注入 `IOptions<RedisOptions>` 判断是否订阅（`AiModelInvalidationService.cs:21-31`）——一个与缓存无关的 AI 模块因此依赖"Redis 配置是否存在"这一实现细节。契约层一旦改名/替换实现（如换用其它 backplane），所有实现者与 `HostCompositionGuard` 白名单都要跟着改。

**建议**：将接口改名为中性语义 `IInfrastructureConnectionSwapped`（或 `IConnectionReplacedHandler`），保持所在目录不变以缩小 diff；同步修改 `Hosting/HostCompositionGuard.cs:23-27` 的断言与 `CachingServiceCollectionExtensions.cs:35` 注册。AI 侧对"是否已配置连接"的判断可改为依赖中性端口（如 `IConnectionConfigurationState`）或维持 `RedisOptions` 但注明"仅用于判断缓存能力是否启用"——后者是可接受的过渡态。

#### 3.3 【中】`RedisConnectionReloader` 用 `IServiceProvider` 服务定位解析一组处理器

`RedisConnectionReloader.cs:192-209`：`_services.GetServices<IRedisReconnectHandler>()`。这是 AGENTS.md 允许的三类服务定位之一（动态键控解析），且有 `HostCompositionGuard` 断言全部 Singleton，现状合规。但构造注入 `IServiceProvider` 会掩盖真实依赖（未来有人给某个 handler 加 Scoped 依赖时，编译期无感、启动期才炸）。

**建议**：改为构造注入 `IEnumerable<IRedisReconnectHandler>`（容器天然支持集合注入，root 解析等价于 `GetServices`），保留显式依赖可见性；`HostCompositionGuard` 的断言不变。

#### 3.4 【低】`IPubSubBus` 跨模块消息为裸字符串约定

`IPubSubBus.PublishAsync/SubscribeAsync`（`IPubSubBus.cs:10-18`）负载为字符串，频道名（`global:message`、session-revoked、dict changed）靠各方约定。当前订阅方都会反序列化为强类型 DTO（SSE 侧 `PushPayload`），裸字符串作为通用总线是合理的；但**频道名与负载协议散落在各调用方**，新增订阅方无契约可查。

**建议**：不引入泛型订阅重载（会破坏简单性）；改为在 `Contracts/Push` 或 `Caching/IPubSubBus` 旁提供频道名字符串常量聚合（部分已存在于 `TokenConstants`/`CacheConstants`，把它们收敛到一个 `PubSubChannels` 静态类并标注跨端硬契约即可）。

---

### 4. 代码膨胀（冗长 if-else / 深层嵌套 / 可用多态简化）

#### 4.1 【高】`RedisConnectionReloader.ReloadAsync` —— 72 行状态机，返回布尔丢失"部分成功"语义

`RedisConnectionReloader.cs:69-140`。核心问题：

- 三个隐式状态（未应用 / 连接已切换但处理器未就绪 / 全就绪）由两个可空字段 `_applied`、`_handlersApplied`（41、44）组合表达，`IsApplied` / `AreHandlersApplied`（172-190）两段近乎重复的比对逻辑；
- 方法内连续出现 4 次 `SameTarget(current, _options.CurrentValue)` 复核（86、97、119 及 `IsApplied` 内部），嵌套 if + try/finally，读者需要脑内模拟并发时序才能确认不重复建连；
- **返回 `false` 语义不完整**：`pending.Connection` 已 Ping、`LazyConnection.TryReload` 已成功后，若 `NotifyHandlersAsync` 失败或期间配置再变，方法返回 `false`——但连接**已经切换**。调用方 `Install/RuntimeConfigurationReloader.cs:76-89` 把 `false` 一律折叠为"缓存连接重建失败，需重启"，实际下一次轮询会因 `_applied` 已记录而只补处理器并返回 `true`（自愈），但用户在一次安装里会看到误导性的"需重启"提示。

**建议**：重写为「阶段 + 显式状态」结构：

```text
private enum ReloadPhase { NotApplied, ConnectionReady, HandlersReady }
private sealed record ReloadOutcome(bool Applied, ReloadPhase Phase, string? Failure)
```

- `ReloadAsync` 主体缩短为：读配置 → 若 phase==NotApplied 则 Ping 新连接 + TryReload + 记录 ConnectionReady → 若 phase<HandlersReady 则 NotifyHandlers + 记录 HandlersReady；
- 每阶段一个私有方法（`TryConnectAndSwapAsync` / `TryNotifyHandlersAsync`），取消方法内的 `SameTarget` 多重复核，改为"快照一次 `current`，阶段结束时校验快照仍等于 `IOptionsMonitor.CurrentValue` 才记状态"；
- 对外把 `bool` 升级为 `ReloadOutcome`（或至少让 `IRedisConnectionReloader` 返回三态），Install 侧映射：`HandlersReady` = 无需重启；`ConnectionReady` = 功能可用但提示"订阅重建中，将在下次检查自愈"；`Failed` = 需重启。这是行为增强，需要同步更新 `RuntimeReloadResult` 的文案口径。

#### 4.2 【中】`LazyDispatchProxy.Invoke` —— 10 分支魔法字符串 switch + 反射兜底

`LazyConnectionMultiplexer.cs:163-207`。switch 用**方法名字符串**短路 10 个"不应触发连接的 getter"（171-195），其余成员走 `targetMethod.Invoke(Inner, args)` 并拆 `TargetInvocationException`（197-206）。问题：

- 字面量 `"get_IsConnected"` 等与 StackExchange.Redis 版本耦合，升级后新增属性会**静默落入反射分支**（功能正常但懒加载语义漂移），没有任何测试会发现；
- 最后三个 case 用 `_inner is null ? null : targetMethod.Invoke(_inner, args)` 返回 `object?`，依赖运行时类型推断（`PreserveAsyncOrder`/`IncludeDetailInExceptions`/`StormLogThreshold` 都是可空类型属性），可读性差；
- `Inner` 属性在锁内调用 `factory()`（117-135），而 `BuildTarget` 会打 Info 日志（`RedisConnectionReloader.cs:161`）——首次建连日志发生在持有代理锁期间，极端情况下日志 sink 阻塞会拖住所有缓存访问（低概率但值得知道）。

**建议**：
- 字面量改为 `nameof(IConnectionMultiplexer.IsConnected)` 等编译期常量，消除拼写漂移；
- 把"纯状态 getter 清单"提为一个 `static readonly HashSet<string>`（`nameof` 生成），`Invoke` 只判 `StateGetterNames.Contains(targetMethod.Name)`，新增成员时的行为变化可被测试覆盖；
- `case` 返回值显式转型（`(bool?)null` 等），去掉 `targetMethod.Invoke` 的二次反射；
- 把首次建连日志移出代理锁（在 `factory` 调用前记录，或让 `RedisConnectionReloader.BuildTarget` 提前记录）。

#### 4.3 【中】`RedisDistributedCache` —— sync/async 各写一遍样板

`RedisDistributedCache.cs`：`Set`/`SetAsync`（26-40、55-70）、`Get`/`GetAsync`、`Remove`/`RemoveAsync` 三对方法，每对都重复 3 个 `ArgumentNullException.ThrowIfNull` + `GetExpiry` + `TimeSpan.Zero` 判删 + StringSet/KeyDelete。接口形状决定无法完全消除，但**每对内部的过期决策逻辑重复**，未来改动（如 `When`、滑动过期策略）容易只改一处。

**建议**：抽 `private static TimeSpan? ResolveExpiry(DistributedCacheEntryOptions)` 与 `private static void Validate(string key, byte[] value, DistributedCacheEntryOptions options)`（或让 `Validate` 返回 expiry），sync/async 分别薄封装；`Refresh` 的空实现保留（HybridCache L2 语义注释已说明，正确）。

#### 4.4 【中】`RedisProbe.Classify` —— 关键词包含链脆弱且易误匹配

`RedisProbe.cs:38-54`：`ToLowerInvariant` 后两轮 `Contains` 判定（password/authentication/wrongpass/**auth**；timeout/timed out/unable to connect/connection refused/no such host/socket）。风险：SE.Redis 的异常文案随版本变化会静默跌入 `default`（"缓存连接失败"）；`"auth"` 会误匹配含 "author" 的文案；分类结果直接展示给安装用户，误判会把排查方向带偏。

**建议**：优先按异常类型分流（`RedisConnectionException` → network；`RedisServerException` 且消息含 AUTH/WrongPass → auth；`RedisTimeoutException` → network/timeout），文本关键词降级为兜底并抽为静态只读常量数组；保留现有中文文案。改动局限在 `RedisProbe` 内部，风险极低。

#### 4.5 【低】时间基准不一致的小例外

`RedisDistributedCache.GetExpiry`（`:90-104`）使用静态 `DateTimeOffset.UtcNow`。仓库约定"统一注入 `TimeProvider`"针对的是业务墙钟；此处是 HybridCache 条目过期换算，与 `DistributedCacheEntryOptions` 的绝对/相对过期在同一公式里，语义正确（UTC），不构成违规。建议在方法上加一行注释说明"此处是有意的静态 UTC，避免缓存条目换算引入时钟注入复杂度"，避免后续被误"修正"。

---

### 5. 架构腐化（破坏既有结构连贯性 / 引入冲突依赖）

#### 5.1 【高】csproj 残留无用包 `DistributedLock.Redis`

`MudAdmin.Caching.Redis.csproj:19` 引用 `DistributedLock.Redis`，但**全解决方案源码中没有任何 `using DistributedLock` 或类型使用**（已全量 grep 确认）；`IDistributedLock` 的实现走 SE.Redis 原生 `Database.LockTakeAsync/LockReleaseAsync`（`RedisService.cs:173-177`）。这是典型遗留依赖：增加还原体积、扩大供应链攻击面，且会让新人误以为锁经由该库实现。

**建议**：直接从 csproj 移除（CPM 版本也随之清理），跑 `dotnet build` + 单元测试验证。若担心历史原因，先在 PR 描述注明移除理由即可。

#### 5.2 【中】`Microsoft.Extensions.Configuration` 完整包疑似过重

`MudAdmin.Caching.Redis.csproj:20` 显式引用完整包 `Microsoft.Extensions.Configuration`。本适配器用到的 `IConfiguration` / `GetSection` 来自 `Microsoft.Extensions.Configuration.Abstractions`，后者已由 `Microsoft.Extensions.Options.ConfigurationExtensions`（`:22`）传递提供；类库显式引用完整 Configuration 包属于偏重（完整包含环境变量/命令行等提供程序实现）。同类 `"Microsoft.Extensions.Configuration"` 通常只在宿主/组合根出现。

**建议**：移除该显式引用，确认 `AddMudAdminRedis(IConfiguration)` 仍能编译（`Options.ConfigurationExtensions` 会传递 `Abstractions`）；用 `dotnet build` 验证。若团队约定"显式声明直接使用的包"优先，可保留——此项为低争议清理，**须在 PR 中说明**。

#### 5.3 【中】`AllowAdmin = true` 解除全部 admin 命令客户端门禁，约束停留在注释里

`RedisConnectionFactory.cs:15-24`：`Build` 无条件设置 `AllowAdmin = true`，注释解释了动机（`INFO`/`commandstats` 在 SE.Redis 中被列为 admin 命令，默认拦截）。决策本身合理（监控端点确实需要 INFO/DBSIZE/SCAN），但该开关实际解除了**全部** admin 命令的客户端拦截，而契约面 `ICacheAdmin` 只承诺 INFO/DBSIZE/SCAN/键读写——**"只发送白名单命令"目前只是注释承诺，没有门禁**。一旦有人在 `RedisCacheAdmin` 里顺手加一条 CONFIG/DEBUG，没有任何机制会红。

**建议**：把白名单约束上升为可测断言：在 ArchTests 增加一条针对 `RedisCacheAdmin` 的用例（源码扫描其调用的 `server.*`/`database.*` 方法名，断言落在 INFO/DatabaseSize/Keys/String*/Set*/Hash*/List*/KeyType/KeyDelete 集合内）；同时在 `ICacheAdmin` 的 `<summary>` 补一句"实现仅允许白名单命令"。这是把既有注释变成结构性保障，成本低。

#### 5.4 【中】本程序集不在 `GodClassArchitectureTests` 扫描范围内，结构复杂度零门禁

`tests/MudAdmin.ArchTests/SourceHygiene/GodClassArchitectureTests.cs:25-32` 的结构扫描目录为 Install / Documents / Hosting / Persistence.FreeSql / AiKnowledge / Application.System 等，**不含 `framework/MudAdmin.Caching.Redis`**。后果：`ReloadAsync`（72 行）、`LazyDispatchProxy`（反射代理）、`RedisService`（16 方法）这类复杂度没有任何自动化守护，后续迭代可以无声地继续膨胀——本次审查发现的 4.1/4.2 正是这种"无人区"的产物。

**建议**：把 `@"framework\MudAdmin.Caching.Redis"` 纳入现有扫描（复用 `MethodLengthScan.OversizedInFile`），阈值与仓库现行标准对齐（方法 ≤80 行、单文件类型数设上限或对 `LazyConnection.cs` 之类明确豁免）；同时可为 `ReloadAsync` 增加一条"方法内 `if` 嵌套深度/方法长度"的具体用例，防止 4.1 复发。

#### 5.5 【低】`multiplexer is LazyDispatchProxy` 的具体类型判定

`LazyConnection.GetDatabase/GetDatabaseIndex/GetServerTarget`（`:35-51`）用运行时类型判定区分"代理路径"与"回退路径"。DI 永远注入代理，回退分支只在测试/手工替换时可达；该分支让 `LazyConnection` 与 `LazyDispatchProxy` 形成双向依赖（静态类 ↔ 嵌套类）。功能正确，但**若有人绕过 `RedisConnectionReloader` 直接注入真实 multiplexer，懒加载语义会静默退化**（仍可工作，不会报错）。

**建议**：不改变结构；在 `LazyConnection` 类头注释中写明"两个分支分别服务代理与裸连接两种宿主来源，删掉回退前先确认无调用方"。可选：回退分支加 `Debug.Assert` 级别的说明性日志（避免生产噪音，用 `LogTrace` 亦可）。

---

## 三、解决方案（架构师视角）

### 3.1 目标结构

```text
Contracts/Caching（收紧，不扩张）
 ├─ ICacheStore / IDistributedLock        （维持；实现内部按语义分段 partial）
 ├─ IAtomicScript  → 升级为 RedisScript 载体（P1）
 ├─ IPubSubBus                          （维持裸字符串；频道名常量化）
 ├─ ICacheAdmin                         （维持；补白名单命令注释）
 └─ IRedisReconnectHandler → IInfrastructureConnectionSwapped（P1，中性命名）

Caching.Redis 适配器（连接治理与能力实现分离）
 ├─ 连接治理：RedisConnectionFactory / LazyConnection(+LazyDispatchProxy) /
 │            RedisConnectionReloader（阶段化状态机）/ RedisProbe / RedisHealthCheck
 ├─ 能力实现：RedisService / RedisPubSub / RedisRateLimiter /
 │            RedisDistributedCache / RedisCacheAdmin
 └─ 共享内核：RedisKeyScan（SCAN+批删核心，internal）/ RedisInfoParser（按需）
```

原则：**契约只做减法（收紧脚本与命名），实现内部做聚合（共享 SCAN/解析核心）**；不新增端口、不新增包（除 P1 的 `RedisScript` 是纯类型）。

### 3.2 分期实施

#### P0 · 低风险清理（一个提交，不触碰契约）

| # | 动作 | 文件 | 验收 |
| --- | --- | --- | --- |
| P0-1 | 移除无使用的 `DistributedLock.Redis` 包 | `MudAdmin.Caching.Redis.csproj` | `dotnet build` 通过；全仓 grep 无该包类型 |
| P0-2 | 抽取 `RedisKeyScan`：SCAN 分页 + 批量删（参数：批大小、上限、是否计数），`RedisService.RemoveByPatternAsync` 与 `RedisCacheAdmin.RemoveByPatternAsync` 复用 | 新增 internal 类型 + 两处调用点 | 单元测试：模式删除在 mock/内存替身下语义一致；大 key 空间删除分批行为有测试 |
| P0-3 | `LazyConnectionMultiplexer.cs` 改名 `LazyConnection.cs`（或拆出 `LazyDispatchProxy.cs`）；`Invoke` 字面量改 `nameof`，getter 清单常量化 | 该文件 | 编译通过；`RedisPubSub`/`Reloader` 行为不变 |
| P0-4 | `RedisProbe.Classify` 改为异常类型优先 + 关键词常量兜底 | `RedisProbe.cs` | 新增单元测试覆盖 auth/network/other 三类样本 |
| P0-5 | `RedisDistributedCache` 抽 `ResolveExpiry`/`Validate`，消重 | `RedisDistributedCache.cs` | 编译通过；HybridCache 集成用例不回归 |

#### P1 · 契约收紧与门禁补位（一个提交，涉及 AI/Install/Hosting 同步改）

| # | 动作 | 影响面 | 验收 |
| --- | --- | --- | --- |
| P1-1 | `IAtomicScript` 升级为 `ExecuteAsync(RedisScript script, string[] keys, string[]? args)`；`RedisScript` 放 `Contracts/Caching`，脚本常量集中（限流固定窗口脚本、AI 预留脚本各自归属） | Caching.Redis + MudAdmin.AI（`AiQuotaReserver`）+ 相关单测 | 契约测试无 HTTP 影响；ArchTests 新增"脚本载体 KEYS 数与实参一致"用例可通过 |
| P1-2 | `IRedisReconnectHandler` 更名 `IInfrastructureConnectionSwapped`（目录不变） | Caching.Redis / MudAdmin.AI ×2 / Hosting（Guard 断言）/ Install（如引用） | 全仓编译；`HostCompositionDiTests` 与 Guard 断言更新 |
| P1-3 | `RedisConnectionReloader` 构造注入 `IEnumerable<IRedisReconnectHandler>`（新名）替代 `IServiceProvider` | Caching.Redis / Hosting（白名单若登记了 `IServiceProvider` 理由需同步移除） | DI 组合测试（`HostCompositionDiTests`）全绿；热替换链路集成用例通过 |
| P1-4 | 把 `Caching.Redis` 纳入 `GodClassArchitectureTests`/`MethodLengthScan`；为 `RedisCacheAdmin` 增加"仅白名单命令"源码断言 | tests/MudAdmin.ArchTests | 门禁全绿；新增扫描不误伤 `LazyConnection` 豁免项 |

> P1-2 若希望进一步解耦 AI 与 Redis，可让 AI 的两个服务不再注入 `IOptions<RedisOptions>`，改为订阅"缓存能力已启用"的中性状态端口；这属于行为等价改写，可在 P1-2 同一提交完成，也可留作 P2 观察项。

#### P2 · 结构重构（单独提交，需要集成验证）

| # | 动作 | 说明 |
| --- | --- | --- |
| P2-1 | `ReloadAsync` 重写为「阶段 + `ReloadOutcome`」：`ReloadPhase { NotApplied, ConnectionReady, HandlersReady }` + 三态返回；`IRedisConnectionReloader.ReloadAsync` 返回值升级；`Install/RuntimeConfigurationReloader` 文案映射调整（ConnectionReady 提示"订阅重建中"而非"需重启"） | 解决 4.1 的可读性与误导性提示；属行为增强，需要更新 `RuntimeReloadResult` 与相关展示文案 |
| P2-2 | `LazyDispatchProxy` 瘦身：显式覆盖关键 getter（`nameof` 清单 + 显式转型），`Inner` 首次建连日志移出锁 | 解决 4.2；建连日志时机变化需在测试中断言"首次访问才建连" |
| P2-3 | （可选）`IAtomicScript` 的实现从 `RedisService` 拆为独立 `RedisScriptRunner`；`RedisService` 只保留 KV/集合/锁 | 若 P1-1 落地后 `RedisService` 仍显宽再做；拆后 DI 仍注册同一实例，无生命周期变化 |
| P2-4 | （可选）`RedisCacheAdmin.GetValueAsync` 的 RedisType 分支改为"按类型注册的读取器"字典（`RedisType → Func<IDatabase, string, Task<string?>>`） | 仅当监控页要展开 ZSet/Stream 时才有必要；当前 default 行为正确，**不做为必须项** |

### 3.3 必须守住的边界（不建议做的事）

- **不要为拆而拆 `RedisService`**：三端口共享单例是正确取舍，方法级拆分（partial 分段）即可满足可读性；贸然拆类会波及 DI 单例假设与 `InternalsVisibleTo` 测试。
- **不要把 Lua 脚本正文搬进契约层做成"脚本文本协议"**：`RedisScript` 只是类型化载体（名称 + 正文 + KEY 数），不引入脚本注册表服务、不引入脚本版本协商——那会把适配器变成脚本平台。
- **不要动 HybridCache / IDistributedCache 的语义**：`RedisDistributedCache.Refresh` 空实现、`GetExpiry` 的 UTC 换算是深思熟虑的结果，重构只允许消重，不允许改行为。
- **不要在 `RedisPubSub` 里加并发限制/串行队列**：当前 `Task.Run` 模型与 SSE/AI 的幂等 handler 匹配；改动订阅并发模型属于行为变更，需独立评审。
- **不要用"统一 TryAdd"稀释单例语义**：现有注册（`RedisService` 三次解析同一实例、`RedisPubSub` 兼 `IRedisReconnectHandler`）是有意的单实例设计，重连处理器必须 SingleTon（Guard 强制），不要用集合注册替代。

### 3.4 风险与回归验证

**主要风险**：连接热替换链路（安装向导 → `IRedisConnectionReloader` → `LazyConnection.Swap` → `IRedisReconnectHandler` 重放）是全系统最敏感的路径，P1-3/P2-1 触碰它。

**必跑验证**（本地，缺一不可）：

1. `dotnet build MudAdmin.slnx`（0 error；warning 不新增）；
2. `./tools/gate.ps1`（Fast 全量：构建 + `tests/**/*.csproj` + 离线 Component 集成）；发布前追加 `-Profile Full`；
3. 重点用例：`tests/MudAdmin.UnitTests` 中 Redis/限流/探针相关；`tests/MudAdmin.IntegrationTests` 中 `Requires=Redis` 的连接热替换与订阅重放用例（缺环境必须 `Skip.If`，不得假绿）；
4. P1-1/P1-2 涉及契约与 AI：额外跑 `dotnet test tests/MudAdmin.ContractTests`（确认 OpenAPI/黄金报文无变化——本适配器不暴露 HTTP 端点，预期零 diff）与 `tests/MudAdmin.Modules.AiKnowledge.Tests` / AI 相关测试工程；
5. P2-1 涉及安装：跑安装向导相关 Component 用例（`MudAdmin.Install` 测试工程）覆盖"热加载成功/未配置/handler 失败"三分支。

**回归观测点**：热替换后 `global:message` 广播可达（SSE 跨节点推送）、AI 模型清单失效订阅恢复、限流在缓存不可用时降级放行、监控页缓存键/命令统计展示。

---

## 四、量测附录

| 文件 | 行数 | 类型数 | 备注 |
| --- | --- | --- | --- |
| `RedisConnectionReloader.cs` | 252 | 4（接口 + 实现 + record + Log） | `ReloadAsync` 72 行，4 次配置复核 |
| `LazyConnectionMultiplexer.cs` | 225 | 4（工厂 + record + 标记接口 + 代理） | 文件名与主类型不符 |
| `RedisService.cs` | 191 | 1（+Log） | 3 端口 16 方法；`Database` 每次读配置 |
| `RedisCacheAdmin.cs` | 148 | 1 | 与 `RedisService` 的模式删除双实现 |
| `RedisPubSub.cs` | 122 | 3 | 重连重放登记表 |
| `RedisDistributedCache.cs` | 105 | 1 | sync/async 三对重复 |
| `RedisRateLimiter.cs` | 78 | 2 | 固定窗口 Lua + 降级限日志 |
| `RedisProbe.cs` | 54 | 2 | 关键词分类链 |
| `CachingServiceCollectionExtensions.cs` | 50 | 1 | 单例注册 3 处解析同实例 |
| `RedisHealthCheck.cs` | 26 | 1 | 3s 超时 |
| `RedisConnectionFactory.cs` | 25 | 1 | `AllowAdmin=true` 决策点 |
| 合计 | 1,282 | — | 无 `DateTime.Now`、无 `new JsonSerializerOptions`；仅 1 处静态 `DateTimeOffset.UtcNow`（缓存过期换算，已论证合理） |

**门禁覆盖对照**：`GodClassArchitectureTests` 现覆盖 Install / Documents / Hosting / Persistence.FreeSql / AiKnowledge / Application 切片；`Caching.Redis` 不在其中（见 5.4）。`InfrastructureBoundaryTests` 对本适配器的引用面（SharedKernel + Api.Contracts + 基础设施包）无违规。
