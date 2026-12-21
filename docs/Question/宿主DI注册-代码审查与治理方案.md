# 宿主 DI 注册审查与治理方案

> 审查日期：2026-12-18
> 审查范围：`backend/hosts/MudAdmin.Api/Program.cs`、`backend/hosts/MudAdmin.Worker/Program.cs` 及其调用的全部 DI 组合根扩展（Hosting / Application / Persistence.FreeSql / Caching.Redis / Identity / Platform / Platform.Storage / Platform.Scheduling / Documents / Ai / Install / Seeding / 模块装配 / Api 表示层装配）
> 审查维度：生命周期匹配、重复注册、原始类型注入、循环依赖、工厂包装、IServiceProvider 注入、根容器解析
> 审查方式：静态阅读 + 对 `ServiceDescriptor` 注册顺序与构造函数依赖逐项核对；对照 `backend/AGENTS.md`、`GodClassArchitectureTests`、现有 `DiSmokeTests` / `MergedWorkerDiSmokeTests`。
> 结论定位：给出问题清单（带 `file:line` 证据）与可直接落地的分批治理方案。
> 评审与实施：三视角评审结论与落地状态回填见「〇、三视角评审结论与实施状态」；评审完成后已按 P0 → P1 → P2 分阶段实施并跑通相关测试。

---

## 〇、三视角评审结论与实施状态

> 本节为审查完成后补充：先给三视角评审结论与对原方案的修订，再回填 P0/P1/P2 落地状态。下文「原方案」指本文档第一至六节的原始内容。

### 0.1 高级程序员视角：问题真实性、必要性与最优解

- **问题真实性**：原方案列出的重复描述符、跨生命周期重复、可空依赖、健康检查作用域依赖框架行为、`IServiceProvider` 注入点，全部在源码中核对成立，无虚构问题。
- **两处需要修正**：
  1. **P0-1 在审查前已落地**：当前 `Api/Program.cs` 已不再追加 `SysMessageService` / 覆盖 `IMessageService`，并留有说明注释；`IndexProgressReporter` 的 `IEnumerable<IMessageService>.FirstOrDefault()` 语义已与单值解析一致。因此 P0-1 从「待修复」调整为「保持单一描述符并用契约测试锁死」。
  2. **重复清单有遗漏**：`IAiAgentSubAgentStore` / `IAiAgentSkillStore` 同样存在「Application `TryAddScoped` Null + AiAssets 真实实现」两份描述符（`AiAssetServiceCollectionExtensions.cs`），按同一原则一并改为 `RemoveAll + Add`。同时确认 `IAiKnowledgeBindingAuthorizer` **不是**重复：Contracts 与模块 AccessControl 下是两个不同类型，不能合并。
- **必要性**：项目未发布、无历史数据兼容负担，重复描述符导致的行为分裂（消息服务、导出器）与顺序依赖属于纯负债，一步到位重构优于保留兼容层。
- **最优解评估**：`RemoveAll<T>() + Add...` 相比「保留 TryAdd Null + 追加真实」彻底消除顺序语义；`Replace` 仅用于确实要改变生命周期的单点覆盖（`IAiMemoryVectorSync`）并保持注释。把宿主服务装配提取为组合根扩展后，测试与 `Program.cs` 共用同一入口，避免测试复制粘贴产生漂移——这是相对原方案的增强，而非偏离。
- **冗余排查**：`IDocumentKnowledgeImportGuard` / `IDocumentKnowledgeImportAuthorizer` / `IDocumentDownloadAccessReader` 因「模块先于基础设施」只有 1 份，当前非缺陷；但原方案指出的顺序脆弱性成立，已通过固定组合根顺序 + 契约测试钉住有效描述符数量。

### 0.2 系统架构师视角：闭环、合理性与兼容性

- **前后端逻辑闭环**：本次治理只动 DI 装配与构造注入形态，不改变任何 HTTP/SSE 路由、请求/响应契约与错误码；`IPushSessionManager` / `IMessageService` 收敛后 SSE 广播链路（`SseSessionManager` 单例 + Redis 主题）语义不变，无需前端联动改动。
- **架构合理性**：分层方向、CQRS、事务边界、模块边界均未触碰。新增 `HostCompositionGuard`（`MudAdmin.Hosting`）只做启动期断言，不引入运行时依赖；两个宿主的组合根扩展分别位于各自宿主项目，未新增跨项目引用。`ValidateScopes=true` + `ValidateOnBuild=true` 双门禁在两个宿主保持启用。
- **兼容性**：宿主与既有 `DiSmokeTests` / `MergedWorkerDiSmokeTests` / 各模块测试兼容；`IServiceProvider` 注入收敛只影响被改类型的构造函数与对应单测。
- **一处必须调整的方案条目（Worker 组合级测试）**：集成测试若直接引用 `MudAdmin.Worker` 会与 Api / JobWorker / AiWorker 的 Mediator 源生成类型同名冲突（现有 `MergedWorkerDiSmokeTests` 正是为此改用真实进程启动）。因此 P1-5 的「Api 与 Worker 分别按真实顺序装配测试」调整为：
  - Api：`HostCompositionDiTests` 直接调用 `AddMudAdminApiComposition`，在 `ValidateOnBuild + ValidateScopes` 下全图校验并断言单一描述符；
  - Worker：由既有 `MergedWorkerDiSmokeTests` 以真实进程验证容器构建与两套调度器启动，叠加 `HostCompositionGuard.ValidateDiInvariants()` 启动自检与 `MergedWorker` 组合根自身的固定顺序。
- **风险收口**：`IRedisReconnectHandler` 集合被 `RedisConnectionReloader` 从根解析的隐式前提、`INotificationPublisher` 生命周期与 Mediator 选项的耦合，均由启动自检强制，未来改动会立即拒绝启动。

### 0.3 质量保障视角：测试方案可落地性

- **可落地**：原方案第 4.3 节四个测试点均可落地，且已在不连 MySQL/Redis 的前提下实现（SQLite 临时库 + 关闭自动同步）。
- **对原方案的两点修正**：
  1. `DiSmokeTests` 裁剪模块的组合**无法**开启 `ValidateOnBuild`——缺模块端口会让调用点构建失败（该测试正是为裁剪形态而设）。处理方式为：保留该用例及其显式关闭开关（并在注释中说明原因），另建全量组合的 `HostCompositionDiTests` 承担校验职责，原方案「不要让 Web 组合根长期处于无校验状态」的目标已达成。
  2. 服务定位白名单扫描用**反射**而非源码正则实现：扫描构造函数参数精确命中注入点，不受多行构造、嵌套类（`WorkflowModule+DeferredSubProcessLauncher`）影响，并额外校验白名单条目不失效。
- **测试覆盖清单**：
  | 测试 | 位置 | 覆盖点 |
  | --- | --- | --- |
  | `HostCompositionDiTests`（4 用例） | `tests/MudAdmin.IntegrationTests/Workers/` | Api 组合构建期全图校验；16 个关键端口单一描述符；发布器 Scoped / 重连处理器 Singleton；工厂端口解析冒烟 |
  | `MultiAliasDisposeTests`（3 用例） | `tests/MudAdmin.IntegrationTests/Dispose/` | `SseSessionManager` / `MqttConnection` / `RedisConnectionReloader` 多次释放不抛异常 |
  | `ServiceProviderInjectionArchitectureTests`（2 用例） | `tests/MudAdmin.ArchTests/` | `IServiceProvider` 构造注入白名单；白名单失效检测 |
  | `MergedWorkerDiSmokeTests`（既有） | `tests/MudAdmin.IntegrationTests/Workers/` | Worker 真实进程容器校验与双调度器启动 |
- **明确不覆盖的边界**：`IConnectionMultiplexer` 的真实建连不在无 Redis 的 CI 内断言（懒连接，只在首次使用时发生）；`PrintDocumentRenderer`、`LocalOssStorageProvider` 未实现 `IDisposable`，不存在多次释放问题，故未纳入释放幂等测试。

### 0.4 对原方案的修订决定汇总

| 原方案条目                                              | 评审结论                                                                 | 处置                                                                                  |
| ------------------------------------------------------- | ------------------------------------------------------------------------ | ------------------------------------------------------------------------------------- |
| P0-1 统一 `IMessageService`                             | 审查前已落地                                                             | 转为契约测试断言（单一描述符 + 集合计数 1）                                           |
| P0-3 RemoveAll+Add 清单                                 | 漏 2 组                                                                  | 增补 `IAiAgentSubAgentStore` / `IAiAgentSkillStore`                                   |
| P1-1 `GetAiKnowledgeOpsStatusQueryHandler` 去掉服务定位 | 强行改 resolver 需伪造成 `AiVectorTargetSnapshot`                        | 保留 `IServiceProvider`（作用域 Handler 按配置选键控 provider），登记白名单并写明理由 |
| P1-5.1 「Api 与 Worker 分别装配测试」                   | Worker 程序集不可直接引用（Mediator 生成类型冲突）                       | Api 直测 + Worker 真实进程冒烟 + 启动自检                                             |
| P1-5.2 修正 `DiSmokeTests` 开关                         | 裁剪组合无法开启全量校验                                                 | 保留裁剪用例（注释说明）+ 新增全量 `HostCompositionDiTests`                           |
| P1-5.3 服务定位白名单                                   | 建议纳入 ArchTests                                                       | 实现为反射扫描 + 失效检测                                                             |
| P2-3 释放幂等清单                                       | `PrintDocumentRenderer` / `LocalOssStorageProvider` 未实现 `IDisposable` | 仅对真实多别名可释放单例补测试                                                        |
| P2-4 Mediator 生命周期                                  | 与 P0-5 重叠                                                             | 合并为 `HostCompositionGuard` 一条自检 + 契约测试                                     |

### 0.5 实施状态回填

| 项                           | 状态                                  | 落点                                                                                                                                                                   |
| ---------------------------- | ------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| P0-1 消息服务去重            | ✅ 已落地（审查前完成），已加契约测试 | `WorkerInfrastructureExtensions.cs:114-115`、`HostCompositionDiTests.关键端口应只有单一注册描述符`                                                                     |
| P0-2 Worker 读者去重         | ✅                                    | `AiKnowledgeDocumentIntegrationExtensions.cs` 改 `TryAddScoped`；Worker 组合根删除重复调用                                                                             |
| P0-3 RemoveAll+Add           | ✅ 含增补 2 组                        | Documents / Identity / Platform / Ai / Persistence.FreeSql(AiAssets) 五个适配器                                                                                        |
| P0-4 健康检查显式作用域      | ✅                                    | `LazyDatabaseHealthCheck.cs`、`AiVectorStoreHealthCheck.cs` 改注入 `IServiceScopeFactory`                                                                              |
| P0-5 启动自检两条不变量      | ✅                                    | `Hosting/HostCompositionGuard.cs`，两宿主 `Program.cs` 各调一次                                                                                                        |
| P1-1 `IServiceProvider` 收敛 | ✅                                    | `OpenAiRerankClient.cs` 直接注入；Handler 保留白名单定位                                                                                                               |
| P1-2 可空依赖必选            | ✅                                    | `LocalOssStorageProvider.cs`、`OssStorageStartupDiagnostics.cs`、`AiUsageRecorder.cs`                                                                                  |
| P1-3 手工工厂可校验化        | ✅（以解析冒烟兜底）                  | `HostCompositionDiTests.工厂注册端口应可真实解析`                                                                                                                      |
| P1-4 值对象契约固化          | ✅                                    | `InstallStateStore` 改注入 `IOptions<InstallOptions>`；`StartupDataSynchronizer` 改构造注入 `AiAssetSeedBundle`；`SchedulerMirror` / `ResourceAccessDescriptor` 补注释 |
| P1-5 扩展门禁测试            | ✅（Worker 用真实进程方案替代直测）   | `HostCompositionDiTests`、`ServiceProviderInjectionArchitectureTests`、`MultiAliasDisposeTests`                                                                        |
| P2-1 组合根收敛              | ✅                                    | `Api/Composition/ApiCompositionExtensions.cs`、`Worker/Composition/WorkerCompositionExtensions.cs`                                                                     |
| P2-2 AGENTS.md 硬约束        | ✅                                    | `backend/AGENTS.md` §依赖注入治理                                                                                                                                      |
| P2-3 释放幂等                | ✅（范围修正）                        | `MultiAliasDisposeTests`                                                                                                                                               |
| P2-4 Mediator 生命周期固定   | ✅                                    | 同 P0-5（`INotificationPublisher` Scoped 断言）                                                                                                                        |
| P2-5 IServiceProvider 审计   | ✅                                    | `ServiceProviderInjectionArchitectureTests` 白名单（11 条，含 `OutboxDispatcher` 这一原方案遗漏项）                                                                    |

---

## 一、总体结论

两个宿主的容器门禁本身是到位的：Api 在 `Program.cs:74-79` 通过 `UseDefaultServiceProvider` 开启 `ValidateScopes = true` + `ValidateOnBuild = true`，Worker 在 `Program.cs:57-62` 通过 `ConfigureContainer(new DefaultServiceProviderFactory(...))` 开启同样两项。静态梳理后：

- **生命周期匹配：基本健康，无现存"单例构造依赖作用域"的俘获**。需要作用域服务的单例（`DocumentRegionDescriberAdapter`、`SensitiveTermRuleCache`、`AiModelRegistry`、`AiQuotaResolver`、`AiMemoryVectorSynchronizer`、`SseSessionManager`、`McpSessionStore`、`AiAgentRuntime`、`StartupDataSynchronizer` 等）都改用 `IServiceScopeFactory`；事务引擎与 `IFreeSql` 用 keyed 原始实例打破了环（`FreeSqlConfigurator.cs:59-72`）。
- **重复注册：存在系统性"Null 兜底 + 真实实现"并存问题，且 Api 与 Worker 因调用顺序不同而描述符数量不一致**。最严重的是 `IMessageService` 在 Api 中有两个实现（`NativePushMessageService` 与 `SysMessageService`），导致 `IndexProgressReporter` 取 `FirstOrDefault()`（拿到前者）与其它消费者取单个（拿到后者）行为分裂；`IExcelExporter` 同时存在 Singleton 与 Scoped 两个描述符；Worker 重复注册了知识库文档读者端口。
- **原始类型注入：未发现原始类型（string/int/bool/DateTime 等）注册为 DI 服务**；配置统一走 `IOptions<T>` / `IOptionsMonitor<T>`。存在 4 类"具体值对象/记录实例"注册与若干带默认值的可空可选依赖，需要规范。
- **循环依赖：当前无构造环**；已知的三类环分别用 keyed 原始实例、延迟解析适配器、运行期 `GetServices` 解除，但两处延迟解析把依赖藏在 `IServiceProvider` 闭包里，`ValidateOnBuild` 看不到。
- **工厂包装：广泛使用"单实例多接口别名"与手工 `new` 工厂**。`Replace` 覆盖策略（AI 模型/额度、内容掩码、客户端信息、推送会话）是顺序无关的好模式；但工厂 lambda 是 `ValidateOnBuild` 的盲区，且同一实例被多个工厂描述符返回时会被容器多次登记释放。
- **IServiceProvider 注入：共 8 个单例、7 个作用域类持有提供程序**。单例侧多数只解析单例/键控单例，但 `RedisConnectionReloader` 运行期从根容器解析 `IEnumerable<IRedisReconnectHandler>`；两个健康检查依赖 `HealthCheckService` 为每次检查创建作用域这一框架行为。
- **根容器解析：启动期仅解析 `IOptions<OssOptions>`、`IHostApplicationLifetime`、`ILogger<Program>` 等单例，安全**；生产代码无 `BuildServiceProvider()`。真正的薄弱点是 CI 的 `tests/MudAdmin.IntegrationTests/Workers/DiSmokeTests.cs:37-38,198-199` 显式关闭了 `ValidateOnBuild/ValidateScopes`，宿主级组合根缺少带门禁的容器测试。

| 维度                  | 结论                                                            | 风险等级 | 关键证据                                                                                                                                                        |
| --------------------- | --------------------------------------------------------------- | -------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 生命周期匹配          | 无现存俘获；存在跨生命周期重复描述符与生命周期切换              | 🟡 中    | `WorkerInfrastructureExtensions.cs:101` vs `DocumentsServiceCollectionExtensions.cs:35`；`ApplicationExtensions.cs:66` vs `AiServiceCollectionExtensions.cs:79` |
| 重复注册              | Api 12 组、Worker 3 组非预期重复；多组为"Null + 真实"并存       | 🟠 中高  | `Program.cs:214-216` vs `WorkerInfrastructureExtensions.cs:114-115`；`Worker/Program.cs:90` vs `AiKnowledgeModule.cs:103`                                       |
| 原始类型注入          | 未发现原始类型注册；存在具体值对象实例与可选依赖                | 🟢 低    | `FreeSqlConfigurator.cs:52`；`SchedulerMirror.cs:46`；`LocalOssStorageProvider.cs:13-15`                                                                        |
| 循环依赖              | 无构造环；环规避依赖两处服务定位闭包                            | 🟢 低    | `FreeSqlConfigurator.cs:66-72`；`WorkflowModule.cs:107-108,179-192`                                                                                             |
| 工厂包装              | 模式统一但存在校验盲区与重复释放追踪                            | 🟡 中    | `Program.cs:200,206-210`；`CachingServiceCollectionExtensions.cs:25-35`；`DocumentsServiceCollectionExtensions.cs:43-47,77-82`                                  |
| IServiceProvider 注入 | 单例持有根提供程序 8 处、作用域 7 处；个别解析越界/依赖框架行为 | 🟡 中    | `RedisConnectionReloader.cs:192-209`；`LazyDatabaseHealthCheck.cs:10-25`；`AiVectorStoreHealthCheck.cs:11-13`                                                   |
| 根容器解析            | 启动期安全；测试门禁缺失                                        | 🟡 中    | `Api/Program.cs:314`；`Worker/Program.cs:130-131`；`DiSmokeTests.cs:37-38,198-199`                                                                              |

---

## 二、两个宿主的 DI 装配全景

### 2.1 Api 宿主（`backend/hosts/MudAdmin.Api/Program.cs`）

| 顺序 | 行号    | 调用                                                                            | 作用                                                                                              |
| ---- | ------- | ------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------- |
| 1    | 74-79   | `UseDefaultServiceProvider`                                                     | `ValidateScopes=true`、`ValidateOnBuild=true`                                                     |
| 2    | 117     | `AddMudAdminApplication()`                                                      | FluentValidation 扫描、管道 Behaviors、AI 可选端口 Null 兜底                                      |
| 3    | 120-125 | `AddMediator(...)`                                                              | Scoped；`NotificationPublisherType=IdempotentNotificationPublisher`                               |
| 4    | 135-139 | 四个模块 + `AddMudAdminWorkflowAiTools()`                                       | 模块私有服务先于基础设施注册                                                                      |
| 5    | 141     | `AddMudAdminInfrastructure(...)`                                                | → `WorkerInfrastructure`（Persistence/Redis/权限/加密/Null 兜底）→ AiAssets → Identity → Platform |
| 6    | 144     | `AddMudAdminStorage`                                                            | OSS/文件存储/翻译缓存失效                                                                         |
| 7    | 146     | `AddMudAdminDocuments`                                                          | Excel/PDF/文本抽取/打印                                                                           |
| 8    | 147     | `AddMudAdminAi`                                                                 | Embedding/模型/工具/对话编排                                                                      |
| 9    | 150     | `AddMudAdminInstall`                                                            | 安装向导 + `AddMudAdminSeeding`                                                                   |
| 10   | 153-160 | `AddMudAdminScheduling`（`ManageOnly=true`）                                    | 主调度器元数据/Quartz 配置/表自愈                                                                 |
| 11   | 161     | `AddMudAdminSchedulingMirror`                                                   | 镜像 AiWorker 调度器 + 聚合 `IJobScheduler`                                                       |
| 12   | 163-168 | Auth / Json / WebPipeline / SensitiveTerms / Captcha                            | 表示层横切                                                                                        |
| 13   | 183-190 | Observability / AI 失效订阅 / `AddMudAdminAiTools`                              | 可观测与 AI 工具                                                                                  |
| 14   | 191-210 | MCP 单例、HttpContextAccessor、`IClientInfo` 覆盖、推送单例与条件替换           | 宿主表示层服务                                                                                    |
| 15   | 214-218 | `SysMessageService` / `IMessageService` / `AiAgentRunEngine` / `AiAgentRuntime` | 消息与自动运行                                                                                    |

### 2.2 Worker 宿主（`backend/hosts/MudAdmin.Worker/Program.cs`）

| 顺序 | 行号    | 调用                                                   | 作用                                          |
| ---- | ------- | ------------------------------------------------------ | --------------------------------------------- |
| 1    | 57-62   | `ConfigureContainer(DefaultServiceProviderFactory)`    | `ValidateScopes=true`、`ValidateOnBuild=true` |
| 2    | 71      | `AddMudAdminApplication(registerValidators: false)`    | 不扫描 Application 校验器                     |
| 3    | 72-80   | `AddMediator(...)`                                     | 白名单程序集；Scoped；Inbox 发布器            |
| 4    | 88-89   | DocumentLibrary / Workflow 模块                        | 模块先于基础设施                              |
| 5    | 90      | `AddMudAdminAiKnowledgeDocumentReaders()`              | 与第 92 行模块内部调用重复                    |
| 6    | 92      | `AddMudAdminAiKnowledgeModule`                         | 内部再次调用 readers 与 authorizer            |
| 7    | 93      | `AddMudAdminAiEmbedding`                               | 最小 AI 检索装配                              |
| 8    | 94      | `AddMudAdminDocuments`                                 | 先于 WorkerInfrastructure                     |
| 9    | 108     | `AddMudAdminWorkerInfrastructure`                      | Persistence/Redis/权限/加密/Null 兜底         |
| 10   | 111     | `AddMudAdminAiAssets(Empty)`                           | AI 资产端口                                   |
| 11   | 113-117 | Storage / Observability / `AddMudAdminSchedulingMulti` | 执行端组合                                    |

**关键差异**：Api 是"模块 → Infra → Documents/Ai/Platform/Identity"，Worker 是"模块 → AiEmbedding/Documents → Infra"。因此同样的 `TryAdd*` 兜底在两个宿主中生效结果不同（见第三节 3.2）。

### 2.3 共享装配入口

- `backend/hosts/MudAdmin.Api/Composition/WebInfrastructureExtensions.cs:23-40`：`AddMudAdminWorkerInfrastructure` + `AiAssets` + `Identity` + `Platform`。
- `backend/framework/MudAdmin.Hosting/WorkerInfrastructureExtensions.cs:38-119`：持久化、缓存、权限内核、加密、13 个 Null 端口兜底、`SysMessageService`/`IMessageService`/`IBillCodeGenerator`。
- 其余按能力域拆分的扩展：`ApplicationExtensions`、`PersistenceServiceCollectionExtensions`、`CachingServiceCollectionExtensions`、`IdentityServiceCollectionExtensions`、`PlatformServiceCollectionExtensions`、`StorageServiceCollectionExtensions`、`DocumentsServiceCollectionExtensions`、`AiServiceCollectionExtensions`、`InstallExtensions`、`SeedingServiceCollectionExtensions`、`SchedulingExtensions`、`MultiSchedulerExtensions`、`SchedulerMirror.cs`、各模块 `*Module.cs`。

---

## 三、七维逐项验证分析

### 3.1 生命周期匹配

**验证结论：无现存的 Singleton → Scoped 构造俘获；存在跨生命周期重复描述符与两处需要约束的生命周期耦合。**

1. **有效门禁**：两个宿主都在构建期启用 `ValidateScopes`/`ValidateOnBuild`；托管服务与控制器均在作用域内解析。现有 `MergedWorkerDiSmokeTests` 会真实拉起 Worker 进程验证容器构建与 `IHostedService` 启动；模块级 `DiSmokeTests`（Demo/Workflow）也开启两项校验。
2. **需要作用域能力的单例都正确使用 `IServiceScopeFactory`**（抽查全部命中）：
   - `DocumentRegionDescriberAdapter`（`backend/framework/MudAdmin.Documents/Extraction/Regions/DocumentRegionDescriberAdapter.cs:9-24`）
   - `SensitiveTermRuleCache`（`backend/hosts/MudAdmin.Api/Serialization/SensitiveTerms/SensitiveTermRuleCache.cs:10-13`）
   - `AiModelRegistry` / `AiQuotaResolver` / `AiMemoryVectorSynchronizer`（`backend/framework/MudAdmin.AI/Models/AiModelRegistry.cs:20-24`、`Quota/AiQuotaResolver.cs:19-23`、`Memory/AiMemoryVectorSynchronizer.cs:23-26`）
   - `SseSessionManager` / `McpSessionStore` / `AiAgentRuntime`（`backend/hosts/MudAdmin.Api/Push/SseSessionManager.cs:51-62`、`Ai/McpSessionStore.cs:15-19`、`Ai/Automation/AiAgentRuntime.cs:22-26`）
   - `StartupDataSynchronizer` / `DemoSiteGuardHostedService` / `DomainEventOutboxRelay` / `AiAgentRunEngine` 调用链均按需 `CreateScope`。
3. **发现的问题**：
   - **`IExcelExporter` 双生命周期描述符**：`WorkerInfrastructureExtensions.cs:101` 用 `TryAddSingleton<IExcelExporter, NullExcelExporter>()`，`DocumentsServiceCollectionExtensions.cs:35` 用 `AddScoped<IExcelExporter, ExcelExporter>()`。Api 先 Infra 后 Documents → 同时存在 Singleton Null 与 Scoped 真实实现两个描述符，最后一个（Scoped）生效；Worker 先 Documents 后 Infra → 只有一个 Scoped 描述符。当前消费者（控制器/导出链路）是作用域内解析，未触发错误；但一旦出现单例消费者或调整顺序，就会退化为 Null 或被 `ValidateScopes` 拦截。
   - **`IAiMemoryVectorSync` 由 Scoped 占位替换为 Singleton 实现**：`ApplicationExtensions.cs:66` 注册 `TryAddScoped<IAiMemoryVectorSync, NullAiMemoryVectorSync>()`，`AiServiceCollectionExtensions.cs:79` 用 `Replace(ServiceDescriptor.Singleton<IAiMemoryVectorSync, AiMemoryVectorSynchronizer>())`。实现自身通过 `IServiceScopeFactory` 访问作用域服务，当前安全；但 `Replace` 隐式改变了生命周期，后续若有人给同步器加构造期作用域依赖，`ValidateOnBuild` 之外的运行期才会暴露。
   - **`IdempotentNotificationPublisher` 生命周期绑定 Mediator 选项**：发布器从 `IServiceProvider` 延迟解析作用域的 `EventInbox`/`IUnitOfWork`（`IdempotentNotificationPublisher.cs:22-34`）。Mediator 3.0.2 生成代码按 `options.ServiceLifetime` 注册发布器；当前 Api/Worker 都是 `Scoped`（`Api/Program.cs:122`、`Worker/Program.cs:77`），因此发布器是 Scoped。若未来把 Mediator 改成 `Singleton`，发布器会变成持有根提供程序的单例并在运行期解析 Scoped 服务，必然失败。
   - **可选/可空依赖削弱校验**：`LocalOssStorageProvider.cs:13-15`（`ILogger<LocalOssStorageProvider>? logger = null`）、`OssStorageStartupDiagnostics`（`IHostEnvironment? environment = null`）、`AiUsageRecorder.cs:15-18`（`ICurrentUser? currentUser = null`）。DI 容器对带默认值的参数允许缺注册时回落默认值，`ValidateOnBuild` 不会报错。

### 3.2 重复注册

**验证结论：非预期重复主要集中在"共享组合根的 Null 兜底 + 上层真实实现"与宿主手写注册；其中 2 处已产生真实行为风险。**

#### 3.2.1 非预期重复清单（按 Api / Worker 分别统计）

| 服务类型                            | Api 描述符来源（生效者为最后一个）                                                                                     | Worker 描述符来源（生效者为最后一个）                          | 风险                                                                                                                                                                                                                           |
| ----------------------------------- | ---------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `SysMessageService`                 | `WorkerInfrastructureExtensions.cs:114` + `Api/Program.cs:214`（同类型两次）                                           | 仅 `WorkerInfrastructureExtensions.cs:114`                     | 重复实例描述符，`IEnumerable<SysMessageService>` 会出现两份                                                                                                                                                                    |
| `IMessageService`                   | `WorkerInfrastructureExtensions.cs:115`（`NativePushMessageService`）+ `Api/Program.cs:215-216`（`SysMessageService`） | 仅 `NativePushMessageService`                                  | **行为分裂**：单值解析拿 `SysMessageService`，`IndexProgressReporter` 注入 `IEnumerable<IMessageService>` 并取 `FirstOrDefault()`（`IndexProgressReporter.cs:15,54`）拿 `NativePushMessageService`；Api 与 Worker 语义也不一致 |
| `IMcpServerProbe`                   | `AiAssetServiceCollectionExtensions.cs:33`（Unavailable）+ `AiServiceCollectionExtensions.cs:62`（`McpServerProbe`）   | 仅 Unavailable                                                 | 重复描述符；顺序依赖                                                                                                                                                                                                           |
| `IPasswordVerifier`                 | `WorkerInfrastructureExtensions.cs:100`（Null）+ `IdentityServiceCollectionExtensions.cs:22`（Bcrypt）                 | 仅 Null                                                        | 重复描述符；顺序依赖                                                                                                                                                                                                           |
| `INativePushSender`                 | `WorkerInfrastructureExtensions.cs:103`（Null）+ `PlatformServiceCollectionExtensions.cs:77`（Router）                 | 仅 Null                                                        | 重复描述符；顺序依赖                                                                                                                                                                                                           |
| `IExcelImporter`                    | `WorkerInfrastructureExtensions.cs:97`（Null）+ `DocumentsServiceCollectionExtensions.cs:36`                           | 仅 `ExcelImporter`                                             | 重复描述符                                                                                                                                                                                                                     |
| `IExcelExporter`                    | `WorkerInfrastructureExtensions.cs:101`（Singleton Null）+ `DocumentsServiceCollectionExtensions.cs:35`（Scoped 真实） | 仅 Scoped 真实                                                 | **跨生命周期重复**（见 3.1）                                                                                                                                                                                                   |
| `IDocumentDocxGenerator`            | `WorkerInfrastructureExtensions.cs:102` + `DocumentsServiceCollectionExtensions.cs:84`                                 | 仅真实                                                         | 重复描述符                                                                                                                                                                                                                     |
| `IDocumentTextExtractor`            | `WorkerInfrastructureExtensions.cs:107` + `DocumentsServiceCollectionExtensions.cs:80-82`                              | 仅真实                                                         | 重复描述符                                                                                                                                                                                                                     |
| `IDocumentRenderer`                 | `WorkerInfrastructureExtensions.cs:98` + `DocumentsServiceCollectionExtensions.cs:47`                                  | 仅真实                                                         | 重复描述符                                                                                                                                                                                                                     |
| `IFormSchemaGenerator`              | `WorkerInfrastructureExtensions.cs:99`（Null Scoped）+ `AiServiceCollectionExtensions.cs:135`（真实 Scoped）           | 仅 Null                                                        | 重复描述符                                                                                                                                                                                                                     |
| `IAiMemoryEmbeddingProvider`        | `ApplicationExtensions.cs:64`（Null）+ `AiServiceCollectionExtensions.cs:72`（真实）                                   | 同 Api（`Worker/Program.cs:93` 调 `AddMudAdminAiEmbedding`）   | 重复描述符                                                                                                                                                                                                                     |
| `IAiContextUsageProvider`           | `ApplicationExtensions.cs:65`（Null）+ `AiServiceCollectionExtensions.cs:81`（真实）                                   | 同 Api                                                         | 重复描述符                                                                                                                                                                                                                     |
| `IDocumentKnowledgeImportReader`    | 仅 `AiKnowledgeModule.cs:103` → `AiKnowledgeDocumentIntegrationExtensions.cs:20`                                       | `Worker/Program.cs:90` + `AiKnowledgeModule.cs:103` → **两份** | Worker 重复实例化读者适配器                                                                                                                                                                                                    |
| `IDocumentKnowledgeReferenceReader` | 仅模块调用                                                                                                             | `Worker/Program.cs:90` + `AiKnowledgeModule.cs:103` → **两份** | 同上                                                                                                                                                                                                                           |

> 说明：`IDocumentKnowledgeImportAuthorizer`、`IDocumentKnowledgeImportGuard`、`IDocumentDownloadAccessReader` 因"模块先于基础设施"注册，`TryAddScoped` 兜底在 Api/Worker 都被跳过，目前各 1 份；但如果未来有宿主调整调用顺序，就会退化为 2 份并依赖顺序。JobWorker 仅显式调用 readers（不调模块），所以保持 1 份。

#### 3.2.2 已正确处理的覆盖模式（非问题，建议保留为范式）

- `IAiModelRegistry` / `IAiQuotaResolver`：`WorkerInfrastructureExtensions.cs:95-96` 注册 Null，`AiServiceCollectionExtensions.cs:156-166` 用 `Replace` 覆盖为真实单例；无论调用顺序如何都只有一个有效实现。
- `IAiContentMasker`：`AiServiceCollectionExtensions.cs:64` `TryAddSingleton(NoOp)`，`WebPipelineExtensions.cs:170` `Replace` 为 `SensitiveTermAiContentMasker`。
- `IClientInfo`：`WorkerInfrastructureExtensions.cs:88` `TryAddSingleton(NullClientInfo)`，`Api/Program.cs:195-196` `Replace` 为 `HttpClientInfoAccessor`。
- `IPushSessionManager`：`WorkerInfrastructureExtensions.cs:91` `TryAddSingleton(Null)`，`Api/Program.cs:206-207` 在启用时 `Replace` 为 `SseSessionManager`。
- `ManageOnlySchedulerLifecycle`：`SchedulingExtensions.cs:109` 与 `SchedulerMirror.cs:44` 都用 `TryAddEnumerable`，按实现类型去重，不会重复注册。
- `ISchedulerFactory` 非键控转发：`SchedulingExtensions.cs:89-92`、`MultiSchedulerExtensions.cs:129-133` 先 `Any` 判断，避免重复。

#### 3.2.3 设计内的多注册（不判为缺陷）

以下类型依赖 `IEnumerable<T>` / `GetServices<T>` / 键控服务消费，属于设计内多注册：

`IAiToolSource`(10)、`IAiToolActionExecutor`(8)、`IInstallStep`(8)、`IDatabaseProbe`(5)、`ITranslationProvider`(6)、`IAuthStrategy`(5)、`IDocumentFormatExtractor`(6)、`IAiAgentPublishRule`(6)、`IWorkflowNodeHandler`(3)、`IWorkflowCompletionStep`(3)、`IAiKnowledgeKeywordSearchDialect`(3)、`IVectorStore` keyed(3)、`AIFunction`(2，`BuiltinToolSource` 消费 `IEnumerable<AIFunction>`)、`ResourceAccessDescriptor`(4，`ResourceAccessCatalog` 消费 `IEnumerable`)、`SchedulerMirror`(Worker 2 个切片)、`IRedisReconnectHandler`(Api 4/Worker 1)、`IPipelineBehavior<,>`(2)、`IValidateOptions` 等。

**唯一需要警惕的多注册消费点**：`IEnumerable<IMessageService>` 只有 `IndexProgressReporter` 一处，且因 3.2.1 的重复描述符，Api 下 `FirstOrDefault()` 取到的是"第一个"而非"最后一个"生效实现。

### 3.3 原始类型注入

**验证结论：未发现原始类型作为 DI 服务注册，也未发现无法解析的原始类型构造参数。**

- 配置全部走 `services.Configure<T>` + `IOptions<T>` / `IOptionsMonitor<T>`，或启动期一次性 `configuration.GetSection(...).Get<T>()`（符合 `AGENTS.md` §7）。
- 需要字符串/标量参数的手工构造都放在工厂闭包内，而不是注册原始类型，例如：
  - `CustomJobSyncService`（`SchedulingExtensions.cs:128-134`、`MultiSchedulerExtensions.cs:116-122`）的 `schedulerName`、`scopeExecutorNames`；
  - `ProfileSchedulerBootstrap`（`MultiSchedulerExtensions.cs:104-109`）的 `SchedulingOptions`、`DisplayOptions`、`scopeExecutorNames`；
  - `AggregatingJobScheduler`（`MultiSchedulerExtensions.cs:139-140`）的 `schedulerNames`、`manageable`；
  - `FcmPushSender` / `ApnsPushSender`（`PlatformServiceCollectionExtensions.cs:67-76`）的命名 `HttpClient`。
- **具体值对象/记录实例注册（4 类）**：
  | 注册 | 位置 | 消费方式 | 评估 |
  | --- | --- | --- | --- |
  | `FreeSqlBuildContext`（含 `Assembly[]` 与 `Action<IFreeSql, IServiceProvider>`） | `FreeSqlConfigurator.cs:52` | `FreeSqlHandle` 构造注入 | 单实例、类型明确；`PostBuild` 委托在 `FreeSqlHandle` 内以根提供程序调用，只解析单例 `EncryptorManager`，安全 |
  | `SchedulerMirror`（`record(string Name, string TablePrefix)`） | `SchedulerMirror.cs:46`、`MultiSchedulerExtensions.cs:125` | 均以 `IEnumerable<SchedulerMirror>` 消费（`QuartzSchemaInitializer`、`AggregatingJobScheduler`、`ManageOnlySchedulerLifecycle`） | 安全；若未来有人单值解析会静默取最后一个 |
  | `AiAssetSeedBundle`（含种子数据集合） | `AiAssetServiceCollectionExtensions.cs:41` | `StartupDataSynchronizer.cs:185` 单值解析 | 单实例；执行端传 `Empty`，语义明确 |
  | `InstallOptions` | `InstallExtensions.cs:53`（`IOptions<InstallOptions>.Value`） | `InstallStateStore.cs:152` 直接注入具体类型 | 与 `IOptions<InstallOptions>` 共享同一实例；但绕过了 `IOptionsMonitor`，配置重载不会生效（安装期可接受，建议注释固化或改用 `IOptions<InstallOptions>`） |
  | `ResourceAccessDescriptor` 实例（4 份） | `AiKnowledgeModule.cs:101`、`DocumentLibraryModule.cs:38`、`WorkflowModule.cs:149-150` | `ResourceAccessCatalog` 消费 `IEnumerable` | 安全；重复资源类型由 `ResourceAccessValidationHostedService` 启动校验拦截 |
- **需要修正的"可选依赖"**：`LocalOssStorageProvider`、`OssStorageStartupDiagnostics`、`AiUsageRecorder` 的可空默认参数会让缺注册静默通过；建议改为必选（或在明确的可选端口上用 Null 对象替代默认值 `null`）。

### 3.4 循环依赖

**验证结论：当前构造图无环；已知环均以受控方式解除，但两处延迟解析的依赖关系不在 `ValidateOnBuild` 可见范围内。**

1. **FreeSql 事务环**：`UnitOfWorkManager` 从 keyed 原始 `IFreeSql`（`FreeSqlRawKey`）构建，避免 `IFreeSql(Scoped) → UnitOfWorkManager → IFreeSql` 的环（`FreeSqlConfigurator.cs:59-72`）。这是"keyed 原始实例"解环的标准做法。
2. **Workflow 子流程环**：`WorkflowNextTaskPlanner → IWorkflowSubProcessLauncher → WorkflowSubProcessService → WorkflowEngine → …` 的构造环由 `DeferredSubProcessLauncher` 解除：注册为 Scoped，构造期只持有作用域 `IServiceProvider`，调用期再解析 `WorkflowSubProcessService`（`WorkflowModule.cs:107-108,179-192`）。
3. **资源授权继承解析器延迟**：`Lazy<IResourceGrantInheritanceResolver>` 以 Scoped 注册并捕获作用域 `sp`（`WorkflowModule.cs:146-148`），由 `ResourceGrantService` 以 `IEnumerable<Lazy<IResourceGrantInheritanceResolver>>` 消费。
4. **Redis 重连处理器**：`RedisConnectionReloader` 与 `IRedisReconnectHandler`（`RedisPubSub`、`SseSessionManager`、`AiModelInvalidationService`、`AiQuotaInvalidationService`）之间不存在构造环，因为处理器只在 `NotifyHandlersAsync` 运行期通过 `GetServices<IRedisReconnectHandler>()` 解析（`RedisConnectionReloader.cs:192-209`）。
5. **调度器聚合**：`AggregatingJobScheduler` 只在调用期通过根提供程序解析键控 `ISchedulerFactory`（`AggregatingJobScheduler.cs:133-145`），无构造环。

**风险点**：

- `DeferredSubProcessLauncher` 与 `Lazy<IResourceGrantInheritanceResolver>` 把真实依赖藏在闭包里：若 `IWorkflowSubProcessLauncher` 被注入单例、或在作用域释放后再调用，会触发 `ObjectDisposedException`；同时这两个依赖不参与 `ValidateOnBuild` 校验（缺注册只会在调用期暴露）。
- 新增依赖时若习惯性用 `sp => sp.GetRequiredService<X>()` 解环，会继续扩大校验盲区；应优先用 keyed 服务、`Lazy<T>` 或拆分职责。

### 3.5 工厂包装

**验证结论：工厂包装是当前组合根的主要形态，分三类：单实例多接口别名、手工 `new`、`Replace` 覆盖。整体可用，但需要针对校验盲区与释放追踪补约束。**

#### 3.5.1 单实例多接口别名（`sp => sp.GetRequiredService<Concrete>()`）

| 位置                                               | 别名                                                                                                                                                                                                              |
| -------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `CachingServiceCollectionExtensions.cs:25-35`      | `IConnectionMultiplexer` / `IRedisConnectionReloader` → `RedisConnectionReloader`；`ICacheStore` / `IDistributedLock` / `IAtomicScript` → `RedisService`；`IPubSubBus` / `IRedisReconnectHandler` → `RedisPubSub` |
| `StorageServiceCollectionExtensions.cs:43`         | `IOssStorageProvider` → `LocalOssStorageProvider`                                                                                                                                                                 |
| `DocumentsServiceCollectionExtensions.cs:47,80-82` | `IDocumentRenderer` → `PrintDocumentRenderer`；`IDocumentTextExtractor` → `CachedDocumentTextExtractor`                                                                                                           |
| `PlatformServiceCollectionExtensions.cs:46`        | `IMqttPublisher` → `MqttConnection`                                                                                                                                                                               |
| `PlatformServiceCollectionExtensions.cs:67-77`     | `FcmPushSender` / `ApnsPushSender` 工厂 + `INativePushSender` 类型注册                                                                                                                                            |
| `SchedulingExtensions.cs:74,98-103,128-134`        | `IBroadcastRouter`、`IHostedService`（QuartzSchemaInitializer / CustomJobSyncService）、`IJobScheduler`                                                                                                           |
| `InstallExtensions.cs:53-55,96`                    | `InstallOptions`、`IInstallStateReader`、`IInstallService`                                                                                                                                                        |
| `AiServiceCollectionExtensions.cs:156-166,198,210` | `IAiModelRegistry`、`IAiQuotaResolver`、`IRedisReconnectHandler`                                                                                                                                                  |
| `Api/Program.cs:195-196,206-210,215-216`           | `IClientInfo`、`IPushSessionManager`、`IRedisReconnectHandler`、`IHostedService`、`IMessageService`                                                                                                               |

**风险**：

1. **`ValidateOnBuild` 对工厂 lambda 是盲区**：`ValidateOnBuild` 只检查构造函数调用点，不执行工厂闭包；`sp.GetRequiredService<X>()` 内的服务类型、生命周期错配（如工厂在根上解析作用域服务）只有首次解析才暴露。
2. **同一实例被多个描述符返回 → 释放被多次登记**：MS DI 会为每个工厂调用结果登记释放。以 Api 的 `SseSessionManager` 为例：具体类型（`Program.cs:200`）、`IPushSessionManager`（206-207）、`IRedisReconnectHandler`（208-209）、`IHostedService`（210）四个描述符返回同一实例，停机时 `Dispose()` 会被调用多次。当前 `SseSessionManager.Dispose()`（`SseSessionManager.cs:294`）是 `_shutdown.Dispose()`（幂等）；`RedisConnectionReloader.Dispose` 用 `Interlocked.Exchange` 幂等（`RedisConnectionReloader.cs:143-150`）；`FreeSqlHandle.Dispose` 幂等。但 `MqttConnection.DisposeAsync`（`MqttConnection.cs:132-136`）执行 `StopAsync` + `_connectLock.Dispose()`，`RedisService` 通过三个接口描述符被多次解析注册但未实现 `IDisposable`（不触发释放）。建议对"多别名单例"明确要求 `Dispose`/`DisposeAsync` 幂等并加测试。
3. **工厂手工 `new` 绕过构造注入**：`DocumentsServiceCollectionExtensions.cs:43-47,77-82`、`PlatformServiceCollectionExtensions.cs:67-76`、`SchedulingExtensions.cs:98-103,128-134`、`MultiSchedulerExtensions.cs:79-84,104-123,139-140`、`ApplicationExtensions.cs:41-43`、`WorkflowModule.cs:108,146-148`、`Api/Program.cs:206-210,215-216`。这些手工构造不会随构造函数签名变化被编译器/容器校验发现，需靠测试兜底。
4. **配置快照**：`SchedulingExtensions.cs:17-31`、`MultiSchedulerExtensions.cs:20-48`、`SchedulerMirror.cs:24-33` 在注册期读取配置并写入闭包/`PostConfigure`，运行期配置重载不会改变调度拓扑；这是调度语义的合理取舍，但应作为已知边界记录。

#### 3.5.2 正向模式（可保留）

- `Replace` 覆盖 Null 兜底（AI 模型/额度、内容掩码、客户端信息、推送会话）与调用顺序无关；
- `TryAddEnumerable` 去重（托管服务、`ManageOnlySchedulerLifecycle`）；
- `AddKeyedSingleton<IFreeSql>` + Scoped 代理（`FreeSqlConfigurator.cs:59-72`）把事务环境与原始实例分离，是解决"Scoped 依赖自身代理"环的范式。

### 3.6 IServiceProvider 注入

**验证结论：单例侧 8 处、作用域侧 7 处；多数是合理的作用域工厂/键控解析，但有 3 处建议显式化或收敛。**

#### 3.6.1 单例持有提供程序（根容器语义）

| 类型                                | 位置                                        | 运行期解析对象                                                         | 评估                                                                                                            |
| ----------------------------------- | ------------------------------------------- | ---------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------- |
| `FreeSqlHandle`                     | `FreeSqlHandle.cs:31,42-49`                 | `TimeProvider`、`EncryptorManager`（经 `postBuild`）                   | 均为单例；安全                                                                                                  |
| `RedisConnectionReloader`           | `RedisConnectionReloader.cs:32,46-60`       | `IEnumerable<IRedisReconnectHandler>`（`NotifyHandlersAsync`，195 行） | **隐式约束**：必须全部为单例；若有作用域处理器会根解析失败或俘获。当前 4 个处理器均为单例                       |
| `AggregatingJobScheduler`           | `AggregatingJobScheduler.cs:9,15-31`        | 键控 `ISchedulerFactory`                                               | 单例；安全                                                                                                      |
| `LazyDatabaseHealthCheck`           | `LazyDatabaseHealthCheck.cs:10-25`          | `IFreeSql`（Scoped）                                                   | 依赖 `HealthCheckService` 为每次检查创建作用域并把作用域提供程序传给工厂；若直接从根调用会违反 `ValidateScopes` |
| `AiVectorStoreHealthCheck`          | `AiVectorStoreHealthCheck.cs:11-13`         | 键控 `IVectorStore`（Scoped）                                          | 同上                                                                                                            |
| `ProfileSchedulerBootstrap`         | `ProfileSchedulerBootstrap.cs:7-15`         | 键控 `ISchedulerFactory`                                               | 托管单例；安全                                                                                                  |
| `ManageOnlySchedulerLifecycle`      | `ManageOnlySchedulerLifecycle.cs:11-17`     | 键控 `ISchedulerFactory`                                               | 托管单例；安全                                                                                                  |
| `MultiBroadcastSubscriptionService` | `MultiBroadcastSubscriptionService.cs:6-10` | 键控 `ISchedulerFactory`                                               | 托管单例；安全                                                                                                  |

#### 3.6.2 作用域持有提供程序

| 类型                                      | 位置                                       | 解析对象                                                                        | 评估                                                                                          |
| ----------------------------------------- | ------------------------------------------ | ------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------- |
| `IdempotentNotificationPublisher`         | `IdempotentNotificationPublisher.cs:22-34` | `EventInbox`、`IUnitOfWork`（Scoped）                                           | 当前发布器为 Scoped，安全；依赖 Mediator `ServiceLifetime=Scoped`                             |
| `OpenAiRerankClient`                      | `OpenAiRerankClient.cs:30-35,62-64`        | `IAiUsageRecorder`、`ICurrentUser`（可选）                                      | 可改为直接构造注入；当前安全                                                                  |
| `AiVectorStoreResolver`                   | `AiVectorStoreResolver.cs:9-27`            | 键控 `IVectorStore`（Scoped）                                                   | 按配置动态选 provider，服务定位有合理理由                                                     |
| `GetAiKnowledgeOpsStatusQueryHandler`     | `AiKnowledgeOpsQueryHandlers.cs:296-310`   | `IOptions<AiRagOptions>`、`IOptions<AiVectorStoreOptions>`、键控 `IVectorStore` | 作用域 Handler；可把两个 `IOptions` 改为直接注入，键控解析保留或复用 `IAiVectorStoreResolver` |
| `DeferredSubProcessLauncher`              | `WorkflowModule.cs:179-192`                | `WorkflowSubProcessService`（Scoped）                                           | 解环必需；闭包捕获作用域提供程序，需防跨作用域使用                                            |
| `Lazy<IResourceGrantInheritanceResolver>` | `WorkflowModule.cs:146-148`                | `WorkflowStartScopeInheritanceResolver`（Scoped）                               | 同作用域内消费（`ResourceGrantService`），安全                                                |
| `AiAgentPublishValidator` 工厂            | `ApplicationExtensions.cs:41-43`           | 作用域规则集合                                                                  | Scoped 工厂，安全                                                                             |

> 其余后台/宿主服务（`SensitiveTermRuleCache`、`AiModelRegistry`、`AiQuotaResolver`、`AiMemoryVectorSynchronizer`、`SseSessionManager`、`McpSessionStore`、`AiAgentRuntime`、`DocumentRegionDescriberAdapter`、`StartupDataSynchronizer`、`DemoSiteGuardHostedService`、`DomainEventOutboxRelay` 等）都注入 `IServiceScopeFactory`，是更安全的写法。

**风险**：

- 两个健康检查对作用域提供程序的获取依赖框架行为，建议改为自己注入 `IServiceScopeFactory` 并在 `CheckHealthAsync` 内显式 `CreateScope`，让生命周期语义不依赖 `HealthCheckService` 的实现细节。
- `RedisConnectionReloader` 的处理器集合没有编译期/启动期"必须单例"约束。
- `DeferredSubProcessLauncher` / `Lazy<IResourceGrantInheritanceResolver>` 的闭包依赖无法被 `ValidateOnBuild` 校验。

### 3.7 根容器解析

**验证结论：生产代码启动期根解析均指向单例，安全；CI 的容器门禁覆盖不足。**

- Api 启动期根解析：`Api/Program.cs:314` `app.Services.GetRequiredService<IOptions<OssOptions>>().Value`（选项单例，安全）。`Program.cs:230` `builder.Build()` 会执行 `ValidateOnBuild` 与 `ValidateScopes`。
- Worker 启动期根解析：`Worker/Program.cs:130-131` `IHostApplicationLifetime`、`ILogger<Program>`（单例，安全）；`Program.cs:127` `builder.Build()` 同样触发两项校验。
- 生产代码（framework/modules/hosts）未发现 `BuildServiceProvider()`（仅测试使用）。
- 托管服务解析：所有 `IHostedService` 的构造函数都只依赖单例/`IServiceScopeFactory`/`IOptions`，若误注入 Scoped 会在 `Build()`/启动时被 `ValidateScopes` 拦截。
- **缺口**：
  1. `tests/MudAdmin.IntegrationTests/Workers/DiSmokeTests.cs:37-38,198-199` 明确设置 `ValidateOnBuild = false; ValidateScopes = false;`，模拟 Web 宿主组合根的核心冒烟不会拦截生命周期错配；模块级冒烟只覆盖 Demo/Workflow。
  2. `MergedWorkerDiSmokeTests` 通过真实启动 Worker 进程间接验证了容器构建与托管服务启动，但 Api 宿主没有同等的带 `ValidateScopes` 的进程级/组合级冒烟；且该测试依赖先构建出 Worker 产物，否则 `Skip.If`。
  3. 工厂 lambda 内 `GetRequiredService` 不在 `ValidateOnBuild` 范围（见 3.5），根解析与作用域解析的真实约束只能靠首次解析暴露。
  4. `IdempotentNotificationPublisher` 的生命周期与 Mediator `ServiceLifetime` 的耦合没有启动自检（现有自检只检查 `NotificationPublisherType` 是否设置，`Api/Program.cs:222-228`、`Worker/Program.cs:120-125`）。

---

## 四、治理方案

### 4.1 治理原则

1. **单一有效描述符**：任何"真实实现覆盖兜底"的场景使用 `RemoveAll<T>() + Add...`（或 `Replace` 且确认只有一个旧描述符），禁止依赖"最后注册者胜出"。
2. **兜底只放在边缘**：`WorkerInfrastructureExtensions` 的 Null 兜底只服务"确实未装配该能力的宿主"；真实实现所在适配器负责移除兜底，而不是追加第二个描述符。
3. **宿主注册顺序固定且可测试**：把宿主组合顺序收敛为"模块 → 基础设施 → 能力适配器 → 表示层"，并用测试锁定有效描述符数量。
4. **后台/单例访问作用域只用 `IServiceScopeFactory`**；不得在单例中持有/解析作用域服务。
5. **`IServiceProvider` 注入仅限三类**：动态键控解析（如向量 provider）、解环（需配注释与测试）、托管/启动引导；新增必须登记白名单。
6. **工厂 lambda 视为"无校验代码"**：每个手工 `new` / `GetRequiredService` 工厂都要有对应的解析冒烟测试。
7. **生命周期变化必须显式**：`Replace` 若改变生命周期（Scoped → Singleton），加注释与启动校验/测试。

### 4.2 P0：立即修复（消除重复与行为分裂）

#### P0-1 统一 `IMessageService` / `SysMessageService`（Api 与 Worker 各一个描述符）

- 证据：`WorkerInfrastructureExtensions.cs:114-115` 已注册 `SysMessageService` 与 `IMessageService → NativePushMessageService`；`Api/Program.cs:214-216` 又追加 `SysMessageService` 并把 `IMessageService` 改成 `SysMessageService`。这导致 Api 下 `GetRequiredService<IMessageService>()` 拿不到原生推送旁路，而 `IndexProgressReporter` 的 `FirstOrDefault()` 拿到 `NativePushMessageService`。
- 处置（二选一，建议 A）：
  - **A（推荐）**：删除 `Api/Program.cs:214-216` 的重复注册与覆盖，让 Api 复用 `WorkerInfrastructureExtensions` 的 `IMessageService → NativePushMessageService`（Api 已装配 Platform 与 `INativePushSender`，原生推送旁路应生效）；`SysMessageService` 由 `NativePushMessageService` 内部注入使用。
  - **B（若产品确认 Api 不应有原生推送）**：保留覆盖，但改用 `RemoveAll<IMessageService>() + AddScoped<IMessageService, SysMessageService>()`，并在 Web 组合根显式说明原因，同时删除重复的 `AddScoped<SysMessageService>()`。
- 验收：Api/Worker 的 `IEnumerable<IMessageService>` 计数均为 1；`GetRequiredService<IMessageService>()` 与 `FirstOrDefault()` 得到同一实例。

#### P0-2 移除 Worker 重复的文档读者注册

- 证据：`Worker/Program.cs:90` 与 `Worker/Program.cs:92`（`AiKnowledgeModule.cs:103` 内部再次调用 `AddMudAdminAiKnowledgeDocumentReaders()`）重复注册 `IDocumentKnowledgeImportReader`、`IDocumentKnowledgeReferenceReader`。
- 处置：删除 `Worker/Program.cs:90`；同时把 `AiKnowledgeDocumentIntegrationExtensions.cs:20-21` 改为 `TryAddScoped`，使该方法具备幂等性（JobWorker 仍显式调用一次、AiWorker/Worker 由模块调用一次，均只保留一份）。
- 验收：Worker 的 `IDocumentKnowledgeImportReader`、`IDocumentKnowledgeReferenceReader` 描述符各 1 个；JobWorker/AiWorker 不受影响。

#### P0-3 真实实现覆盖 Null 兜底统一改为 `RemoveAll + Add`

对以下注册点改为"先 `services.RemoveAll<T>()` 再 `Add...`"（或封装为各适配器内部的私有 `ReplaceRegistration` 帮助方法，避免新增跨层依赖）：

| 适配器    | 服务类型                                                                                                    | 当前行                                                      |
| --------- | ----------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------- |
| Documents | `IExcelExporter`、`IExcelImporter`、`IDocumentTextExtractor`、`IDocumentRenderer`、`IDocumentDocxGenerator` | `DocumentsServiceCollectionExtensions.cs:35-36,43-47,77-84` |
| Identity  | `IPasswordVerifier`                                                                                         | `IdentityServiceCollectionExtensions.cs:22`                 |
| Platform  | `INativePushSender`                                                                                         | `PlatformServiceCollectionExtensions.cs:77`                 |
| Ai        | `IMcpServerProbe`、`IFormSchemaGenerator`、`IAiMemoryEmbeddingProvider`、`IAiContextUsageProvider`          | `AiServiceCollectionExtensions.cs:62,72,81,135`             |

说明：

- `RemoveAll<T>()` 位于 `Microsoft.Extensions.DependencyInjection.Extensions`，各适配器已引用 DI 抽象包，无需新依赖。
- 对 `IExcelExporter` 同时解决"Singleton Null + Scoped 真实"的跨生命周期问题：覆盖后只剩 Scoped 真实实现；请在注册处注释"依赖 Scoped `IDictService`，禁止改为 Singleton"。
- `IAiMemoryVectorSync` 的 `Replace` 保持（已使用 `Replace`），但补注释明确"Scoped 占位 → Singleton 实现，内部经 `IServiceScopeFactory` 访问作用域服务"。
- 不改变 `TryAdd` 在 WorkerInfra 中的兜底角色；JobWorker/AiWorker 未装配对应适配器时仍由 Null 兜底。

#### P0-4 健康检查显式自建作用域

- `LazyDatabaseHealthCheck.cs:10-25`：构造参数从 `IServiceProvider` 改为 `IServiceScopeFactory`，在 `CheckHealthAsync` 内 `using var scope = _scopeFactory.CreateScope();` 解析 `IFreeSql`；注册处（`PersistenceServiceCollectionExtensions.cs:153-157`）工厂改为 `new LazyDatabaseHealthCheck(provider.GetRequiredService<IServiceScopeFactory>())`。
- `AiVectorStoreHealthCheck.cs:11-13`：同样改为注入 `IServiceScopeFactory`，检查时创建作用域解析键控 `IVectorStore`。
- 目的：不依赖 `HealthCheckService` 是否把作用域提供程序传给工厂；在 `ValidateScopes=true` 下语义稳定。
- 验收：`/health/ready` 行为不变（未配置连接返回 503 而非异常），相关健康检查单测通过。

#### P0-5 启动自检补两条不变量

在两个宿主现有"Outbox 幂等"自检旁（`Api/Program.cs:222-228`、`Worker/Program.cs:120-125`）增加注册期断言：

1. `INotificationPublisher` 描述符（若存在）生命周期必须为 `ServiceLifetime.Scoped`（防止未来把 Mediator 改成 Singleton 导致发布器根解析作用域服务）。
2. 所有 `IRedisReconnectHandler` 描述符生命周期必须为 `ServiceLifetime.Singleton`（`RedisConnectionReloader` 从根容器解析它们的隐式前提）。

建议以小型静态帮助类实现（如放在 `MudAdmin.Hosting` 的组合根辅助中），两个宿主各调一次；也可下沉为 `ArchTests`/集成测试，但启动自检能在部署期直接拒绝错误组合。

### 4.3 P1：近期收敛（降低隐式耦合与校验盲区）

#### P1-1 消除不必要的 `IServiceProvider` 注入

- `OpenAiRerankClient`（`OpenAiRerankClient.cs:30-35,62-64`）：直接注入 `IAiUsageRecorder`、`ICurrentUser`（均为 Scoped/Singleton，且无反向依赖），去掉 `IServiceProvider`。若担心循环，可在单测中验证解析。
- `GetAiKnowledgeOpsStatusQueryHandler`（`AiKnowledgeOpsQueryHandlers.cs:296-310`）：把 `IOptions<AiRagOptions>`、`IOptions<AiVectorStoreOptions>` 改为直接注入；键控 `IVectorStore` 解析可保留（动态 provider 选择），或通过 `IAiVectorStoreResolver` 构造 `AiVectorTargetSnapshot` 解析。
- `AiVectorStoreResolver` 保留服务定位（按配置动态选 keyed provider 是其职责），并在类注释中写明"允许的服务定位白名单"。

#### P1-2 可选/可空依赖改为必选

- `LocalOssStorageProvider`（`LocalOssStorageProvider.cs:13-15`）：去掉 `ILogger? logger = null`，改为必选 `ILogger<LocalOssStorageProvider>`。
- `OssStorageStartupDiagnostics`：`IHostEnvironment` 改为必选（所有宿主都有 `IHostEnvironment`）。
- `AiUsageRecorder`（`AiUsageRecorder.cs:15-18`）：若 `ICurrentUser` 在无 HTTP 上下文时也需要可用，保持注入必选（`CurrentUserAccessor` 本身无状态返回 `null` 登录用户）；不建议用默认 `null` 参数。
- 目的：让缺注册在 `ValidateOnBuild` 阶段失败，而不是静默降级。

#### P1-3 手工 `new` 工厂的可校验化

- 调度切片参数（`ProfileSchedulerBootstrap`、`CustomJobSyncService`、`AggregatingJobScheduler`）当前由工厂闭包传 `string`/`IReadOnlyCollection<string>`/选项快照。建议引入内部记录（例如 `SchedulerSliceDescriptor(string SchedulerName, SchedulingOptions Options, IReadOnlyCollection<string> ExecutorNames)`）并通过键控服务注册，工厂仅做 `ActivatorUtilities` 或简单组装；或在保持工厂的前提下为每个手工构造类型补一条容器解析测试。
- `FcmPushSender`/`ApnsPushSender`：可改为 `AddHttpClient` 命名客户端 + 类型注册（当前手工 `new` 捕获 `HttpClient` 生命周期也值得注意：长生命周期 `HttpClient` 不会随 handler 轮换）。
- `PrintDocumentRenderer`/`DocumentTextExtractor`/`CachedDocumentTextExtractor` 的工厂已全部解析单例，保留即可，但补"解析冒烟"断言（现有 `DiSmokeTests` 已覆盖 `IDocumentTextExtractor`/`IDocumentRenderer`，建议把校验开关打开后保留这些断言）。

#### P1-4 值对象注册的契约固化

- `SchedulerMirror` / `ResourceAccessDescriptor`：在所有消费方保持 `IEnumerable<T>`；在 `SchedulerMirror.cs` 与 `ResourceAccessDescriptor` 注册处补一行注释"多实例注册，只能按集合消费"。
- `InstallOptions`：建议 `InstallStateStore` 改为注入 `IOptions<InstallOptions>`（与其余 Install 服务一致），删除 `InstallExtensions.cs:53` 的具体类型注册；若暂不改，在 `InstallExtensions.cs` 注释"安装期只读快照，不支持热重载"。
- `FreeSqlBuildContext` / `AiAssetSeedBundle`：保持现状，但把 `AiAssetSeedBundle` 的消费统一为构造注入（当前 `StartupDataSynchronizer` 用 `GetRequiredService`，可改为构造函数依赖或保留并加注释）。

#### P1-5 扩展门禁测试

1. **新增宿主组合根 DI 契约测试**（建议放 `tests/MudAdmin.IntegrationTests/Workers/HostCompositionDiTests.cs`，不连外部依赖，连接串指向临时 SQLite 并关闭自动同步，参考现有 `DiSmokeTests` 配置）：
   - 分别按 Api 与 Worker 的真实顺序装配（可抽出宿主的 `AddMudAdminApiComposition` / `AddMudAdminWorkerComposition` 扩展，避免测试复制粘贴）；
   - `ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true }`；
   - 断言单值端口（如 `IMessageService`、`IExcelExporter`、`IPasswordVerifier`、`INativePushSender`、`IDocumentTextExtractor`、`IMcpServerProbe`、`IFormSchemaGenerator`、`IAiMemoryEmbeddingProvider`、`IAiContextUsageProvider`、`IDocumentKnowledgeImportReader`、`IDocumentKnowledgeReferenceReader`）各只有 1 个描述符；
   - 断言 `IEnumerable<IMessageService>` 解析出的实例数为 1 且类型符合预期；
   - 断言所有 `IRedisReconnectHandler` 描述符为 Singleton；
   - 断言 `INotificationPublisher` 为 Scoped；
   - 对多注册白名单（`IAiToolSource`、`IAiToolActionExecutor`、`IInstallStep`、`IDocumentFormatExtractor`、`ITranslationProvider`、`IAuthStrategy`、`IWorkflowNodeHandler`、`AIFunction`、`ResourceAccessDescriptor`、`SchedulerMirror` 等）单独允许集合计数。
2. **修正现有冒烟测试的校验开关**：`tests/MudAdmin.IntegrationTests/Workers/DiSmokeTests.cs:37-38,198-199` 关闭了 `ValidateOnBuild/ValidateScopes`。若因"不装配模块"导致无法开启，请保留该用例但补一个不裁剪模块、开启两项校验的宿主级用例（与上一条合并即可），不要让 Web 组合根长期处于无校验状态。
3. **服务定位白名单扩展**：现有 `GodClassArchitectureTests` 仅对 Install/Documents/Knowledge/System 等切片检查服务定位；建议把"单例持有 `IServiceProvider`"纳入 ArchTest 白名单扫描（允许 `Hosting` 组合根/调度托管引导/健康检查/动态键控解析），新增即红。
4. **`ValidateOnBuild` 盲区补测**：针对工厂注册的关键端口（`IMessageService`、`IAiModelRegistry`、`IAiQuotaResolver`、`IInstallService`、`IDocumentRenderer`、`IDocumentTextExtractor`、`IOssStorageProvider`、`IRedisConnectionReloader`、`IConnectionMultiplexer`、`IJobScheduler`）在作用域内逐个 `GetRequiredService` 断言非空/类型正确，覆盖工厂闭包内依赖。

### 4.4 P2：中长期架构治理

1. **组合根收敛**：把两个宿主的 `Program.cs` 中超过 20 行的 `builder.Services.Add...` 序列提取为 `AddMudAdminApiComposition` / `AddMudAdminWorkerComposition`（宿主项目内的扩展类），固定注册顺序并供组合测试复用；`Program.cs` 只保留配置加载、日志、认证/管道与 `Build()`。
2. **明确覆盖语义**：在 `backend/AGENTS.md` 增补一条硬约束（与 §4 并列）：
   - "真实实现覆盖 Null 兜底必须用 `RemoveAll<T>() + Add...`（或 `Replace` 且确认唯一）；禁止追加第二个同服务类型描述符并依赖注册顺序。违反后由宿主组合根 DI 契约测试红。"
   - "单例禁止解析作用域服务；后台/单例需要作用域能力一律注入 `IServiceScopeFactory`。"
   - "工厂闭包内的 `GetRequiredService` 不参与 `ValidateOnBuild`，新增关键端口必须补解析冒烟。"
3. **别名单例释放幂等约束**：对所有"单实例多接口别名"（`SseSessionManager`、`MqttConnection`、`RedisConnectionReloader`、`RedisService`、`LocalOssStorageProvider`、`PrintDocumentRenderer` 等）要求 `Dispose`/`DisposeAsync` 幂等，并在对应单测/组合测试中覆盖"多次 Dispose 不抛异常"。如可避免，优先让工厂返回同一单例仅用于接口转发，不再额外注册具体类型别名。
4. **Mediator 生命周期固定化**：把 `ServiceLifetime = Scoped` 与 `IdempotentNotificationPublisher` 作为不可拆分组合，在 `ApplicationExtensions`/宿主自检中固化（P0-5 已覆盖）；若未来引入多宿主配置，新增 `MediatorOptions` 校验。
5. **`IServiceProvider` 注入审计常态化**：在 CI 中增加源码扫描（可复用 `GodClassArchitectureTests` 的 `ServiceLocatorCalls` 口径），统计 `IServiceProvider` 注入点数量并设上限/白名单，防止重新扩散。

---

## 五、落地顺序与验收

### 5.1 建议批次

| 批次          | 内容                                                                                                                                                      | 涉及文件                                                                                                                                                                                                                                                                                                                                                                                                                       |
| ------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| 第 1 批（P0） | P0-1 消息服务去重与统一；P0-2 Worker 读者去重 + `TryAddScoped`；P0-3 真实实现覆盖改用 `RemoveAll + Add`；P0-4 健康检查显式作用域；P0-5 启动自检两条不变量 | `Api/Program.cs`、`Worker/Program.cs`、`WorkerInfrastructureExtensions.cs`、`DocumentsServiceCollectionExtensions.cs`、`IdentityServiceCollectionExtensions.cs`、`PlatformServiceCollectionExtensions.cs`、`AiServiceCollectionExtensions.cs`、`AiKnowledgeDocumentIntegrationExtensions.cs`、`LazyDatabaseHealthCheck.cs`、`AiVectorStoreHealthCheck.cs`、`PersistenceServiceCollectionExtensions.cs`、`AiKnowledgeModule.cs` |
| 第 2 批（P1） | `IServiceProvider` 收敛；可空依赖必选化；手工工厂测试；值对象契约注释/`InstallOptions` 收敛；新增宿主组合根 DI 契约测试并修正 `DiSmokeTests` 校验开关     | `OpenAiRerankClient.cs`、`AiKnowledgeOpsQueryHandlers.cs`、`LocalOssStorageProvider.cs`、`OssStorageStartupDiagnostics.cs`、`AiUsageRecorder.cs`、`InstallExtensions.cs`、`InstallStateStore.cs`、`tests/MudAdmin.IntegrationTests/Workers/*`                                                                                                                                                                                  |
| 第 3 批（P2） | 组合根提取；`backend/AGENTS.md` 增补 DI 硬约束；ArchTests 服务定位白名单扩展；释放幂等测试                                                                | `backend/AGENTS.md`、宿主 Composition 扩展、`tests/MudAdmin.ArchTests`                                                                                                                                                                                                                                                                                                                                                         |

### 5.2 验收命令（与仓库门禁一致）

```powershell
# 后端（cwd = backend/）
./tools/gate.ps1

# 若只验证受影响测试类
dotnet test tests/MudAdmin.IntegrationTests --filter "FullyQualifiedName~DiSmoke|FullyQualifiedName~HostCompositionDi"
dotnet test tests/MudAdmin.Modules.Workflow.Tests --filter "FullyQualifiedName~DiSmoke"
dotnet test tests/MudAdmin.Modules.Demo.Tests --filter "FullyQualifiedName~DiSmoke"
dotnet test tests/MudAdmin.ArchTests
```

### 5.3 验收清单

- [x] Api/Worker 宿主启动不再因重复描述符产生多实例；`IEnumerable<IMessageService>` 计数为 1。（`HostCompositionDiTests.关键端口应只有单一注册描述符`）
- [x] `IExcelExporter` 仅剩 Scoped 真实实现，无跨生命周期重复描述符。（同上；Documents 装配改 `RemoveAll + Add`）
- [x] Worker 的 `IDocumentKnowledgeImportReader` / `IDocumentKnowledgeReferenceReader` 各 1 个描述符。（同用例断言 + `AiKnowledgeDocumentIntegrationExtensions` 幂等）
- [x] 两宿主 `ValidateScopes=true` + `ValidateOnBuild=true` 下组合根 DI 契约测试全绿。（Api：`HostCompositionDiTests`；Worker：`MergedWorkerDiSmokeTests` 真实进程 + 启动自检，见 0.2 节调整说明）
- [x] `INotificationPublisher` 为 Scoped、全部 `IRedisReconnectHandler` 为 Singleton 的启动自检/测试生效。（`HostCompositionGuard.ValidateDiInvariants` + `发布器与重连处理器生命周期应符合硬约束`）
- [x] 健康检查在未配置数据库/向量存储时仍返回 `Unhealthy`/503，且不依赖框架提供程序作用域。（两个检查类改注入 `IServiceScopeFactory`；既有单测通过）
- [x] `backend/AGENTS.md` 增补 DI 硬约束条目，违反时有明确门禁（组合根 DI 契约测试 / ArchTests）。（§依赖注入治理；`HostCompositionDiTests` / `ServiceProviderInjectionArchitectureTests`）

---

## 六、附：关键证据索引

| 主题                       | 位置                                                                                                                                                                                                                                                                                                              |
| -------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Api 容器校验               | `backend/hosts/MudAdmin.Api/Program.cs:74-79`                                                                                                                                                                                                                                                                     |
| Worker 容器校验            | `backend/hosts/MudAdmin.Worker/Program.cs:57-62`                                                                                                                                                                                                                                                                  |
| Web 基础设施组合           | `backend/hosts/MudAdmin.Api/Composition/WebInfrastructureExtensions.cs:23-40`                                                                                                                                                                                                                                     |
| 执行端组合根与 Null 兜底   | `backend/framework/MudAdmin.Hosting/WorkerInfrastructureExtensions.cs:38-119`                                                                                                                                                                                                                                     |
| Application 装配与可选端口 | `backend/framework/MudAdmin.Application/ApplicationExtensions.cs:27-75`                                                                                                                                                                                                                                           |
| Ai 装配与 Replace          | `backend/framework/MudAdmin.AI/AiServiceCollectionExtensions.cs:30-212`                                                                                                                                                                                                                                           |
| Documents 装配             | `backend/framework/MudAdmin.Documents/DocumentsServiceCollectionExtensions.cs:27-87`                                                                                                                                                                                                                              |
| Identity 装配              | `backend/framework/MudAdmin.Identity/IdentityServiceCollectionExtensions.cs:16-50`                                                                                                                                                                                                                                |
| Platform 装配              | `backend/framework/MudAdmin.Platform/PlatformServiceCollectionExtensions.cs:33-106`                                                                                                                                                                                                                               |
| Storage 装配               | `backend/framework/MudAdmin.Platform.Storage/StorageServiceCollectionExtensions.cs:19-52`                                                                                                                                                                                                                         |
| Redis 装配                 | `backend/framework/MudAdmin.Caching.Redis/CachingServiceCollectionExtensions.cs:19-49`                                                                                                                                                                                                                            |
| FreeSql 装配与解环         | `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/FreeSqlConfigurator.cs:41-100`                                                                                                                                                                                                                        |
| 调度单/多切片装配          | `backend/framework/MudAdmin.Platform.Scheduling/Composition/SchedulingExtensions.cs:9-140`、`MultiSchedulerExtensions.cs:9-156`                                                                                                                                                                                   |
| 镜像调度器与聚合           | `backend/framework/MudAdmin.Platform.Scheduling/Management/SchedulerMirror.cs:16-50`、`AggregatingJobScheduler.cs:7-194`                                                                                                                                                                                          |
| 安装与种子装配             | `backend/framework/MudAdmin.Install/InstallExtensions.cs:21-98`、`backend/framework/MudAdmin.Seeding/SeedingServiceCollectionExtensions.cs:13-27`                                                                                                                                                                 |
| 模块装配                   | `backend/modules/AIKnowledge/Core/AiKnowledgeModule.cs:30-106`、`DocumentLibraryModule.cs:24-46`、`WorkflowModule.cs:40-173`、`DemoModule.cs:19-23`                                                                                                                                                               |
| 重复的文档读者             | `backend/hosts/MudAdmin.Worker/Program.cs:90,92`、`backend/modules/AIKnowledge/Core/AiKnowledgeDocumentIntegrationExtensions.cs:18-24`                                                                                                                                                                            |
| 消息服务重复与行为分裂     | `backend/framework/MudAdmin.Hosting/WorkerInfrastructureExtensions.cs:114-115`、`backend/hosts/MudAdmin.Api/Program.cs:214-216`、`backend/modules/AIKnowledge/Core/Application/Indexing/Stages/IndexProgressReporter.cs:15,54`                                                                                    |
| 健康检查根/作用域解析      | `backend/framework/MudAdmin.Persistence.FreeSql/Health/LazyDatabaseHealthCheck.cs:10-25`、`backend/modules/AIKnowledge/Core/AiVectorStoreHealthCheck.cs:11-13`                                                                                                                                                    |
| 幂等通知发布器             | `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/Inbox/IdempotentNotificationPublisher.cs:22-34`                                                                                                                                                                                                       |
| Redis 重连处理器根解析     | `backend/framework/MudAdmin.Caching.Redis/RedisConnectionReloader.cs:192-209`                                                                                                                                                                                                                                     |
| 服务定位                   | `backend/framework/MudAdmin.AI/Models/OpenAiRerankClient.cs:30-35`、`backend/modules/AIKnowledge/Core/Persistence/AiVectorStoreResolver.cs:9-27`、`backend/modules/AIKnowledge/Core/ReadModels/AiKnowledgeOpsQueryHandlers.cs:296-310`、`backend/modules/Workflow/Core/WorkflowModule.cs:107-108,146-148,179-192` |
| 根容器解析与启动自检       | `backend/hosts/MudAdmin.Api/Program.cs:222-230,314`、`backend/hosts/MudAdmin.Worker/Program.cs:120-131`                                                                                                                                                                                                           |
| 现有冒烟测试缺口           | `backend/tests/MudAdmin.IntegrationTests/Workers/DiSmokeTests.cs:37-38,198-199`、`backend/tests/MudAdmin.IntegrationTests/Workers/MergedWorkerDiSmokeTests.cs:19-31`                                                                                                                                              |
| 宿主组合根（实施后）       | `backend/hosts/MudAdmin.Api/Composition/ApiCompositionExtensions.cs`、`backend/hosts/MudAdmin.Worker/Composition/WorkerCompositionExtensions.cs`                                                                                                                                                                  |
| 启动期不变量自检           | `backend/framework/MudAdmin.Hosting/Hosting/HostCompositionGuard.cs`、两宿主 `Program.cs` 的 `ValidateDiInvariants()` 调用                                                                                                                                                                                        |
| 组合级 DI 契约测试         | `backend/tests/MudAdmin.IntegrationTests/Workers/HostCompositionDiTests.cs`                                                                                                                                                                                                                                       |
| 多别名释放幂等测试         | `backend/tests/MudAdmin.IntegrationTests/Dispose/MultiAliasDisposeTests.cs`                                                                                                                                                                                                                                       |
| 服务定位白名单门禁         | `backend/tests/MudAdmin.ArchTests/ServiceProviderInjectionArchitectureTests.cs`                                                                                                                                                                                                                                   |
| DI 硬约束条目              | `backend/AGENTS.md` §依赖注入治理                                                                                                                                                                                                                                                                                 |
