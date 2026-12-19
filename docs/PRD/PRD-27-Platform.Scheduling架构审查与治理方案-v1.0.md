# PRD-27 Platform.Scheduling 架构审查与治理方案 v1.0

| 项目 | 内容 |
| --- | --- |
| 文档编号 | PRD-27 |
| 文档版本 | v1.4 |
| 审查日期 | 2026-12-18（v1.1~v1.4 复核同日） |
| 审查对象 | `backend/framework/MudAdmin.Platform.Scheduling`（Quartz 调度适配器） |
| 审查视角 | 上帝类 / 模块化幻象 / 无架构意识 / 代码膨胀 / 架构腐化 |
| 审查规模 | 45 个生产 `.cs` 文件、4340 行（`wc -l` 口径，排除 `bin`/`obj`） |
| 审查方法 | 全量人工通读 + 行号取证 + 交叉比对契约 `MudAdmin.Api.Contracts.Scheduling` 与基类 `MudAdminJob` |
| 产出性质 | **方案文档 + 实施记录**；v1.1 追加三方评审（§10）；v1.2 完成 P0 全批与 P1 最小集（§10.7）；v1.3 完成 P2 去重类条目（§10.8）；v1.4 收尾 P1-4 与 P2-1（§10.9） |
| 对外契约影响 | 零 HTTP/OpenAPI 变更、零配置键变更、零 DB Schema 变更（详见 §5）；P0-2 仅对 `JobLogEntry` 增加可选字段（非破坏性） |

## 变更记录

| 版本 | 日期 | 修订人 | 说明 |
| --- | --- | --- | --- |
| v1.0 | 2026-12-18 | 架构审查（AI 辅助） | 首版：五维审查结论 + P0/P1/P2 分级治理方案 + 测试矩阵 + 验收清单 |
| v1.1 | 2026-12-18 | PM / 架构师 / 高级程序员三方评审 | 逐条复核取证（修正 5 处数字偏差）；重新校准 MM-1/AC-4 严重性；将 P0-1 由「两装配同源含 AI 端口」修订为「共享核心 + 管理端专属端口分离」（R1）；明确 P0-2 的载体扩展路径（R2）；补全测试落点（R3） |
| v1.2 | 2026-12-18 | 实施复核 | P0 全批 + P1-1/2/3/5 落地；P1-1 按 §10.2 门槛只抽 2 个协作者（不抽 `SchedulingQueryFacade`）；P1-4 降级未实施；同步修订 D2/D4/D5/D6、目标结构与验收清单；`. /tools/gate.ps1`（Fast）全绿（§10.7） |
| v1.3 | 2026-12-18 | 实施复核 | P2-2/3/4/5/6 落地（新增 `SchedulerLocator`、`JobExecutorRegistry.ScanExecutorNames`、`TableInitializationAttempt`、Bootstrap 共享查找/挂载、`JobLogCleanJob` 时间源）；P2-1 按 §10.2 建议延后；白名单新增 `SchedulerLocator`；`. /tools/gate.ps1`（Fast）全绿（§10.8） |
| v1.4 | 2026-12-18 | 实施复核 | P1-4（`JobDefinitionSpec`/`TopologyContext` + 门面内查询参数对象，`JobTriggerDescriptor` 判定不实施）与 P2-1（拆 `RabbitMqConnectionManager`）落地；门禁全绿（§10.9） |

---

## §0 结论与决策记录

### 0.1 总体结论

`MudAdmin.Platform.Scheduling` 整体结构**健康度高于仓库内多数超长区域**：任务拓扑（`JobTopology`）、自定义任务收敛（`CustomJobTopology`）、广播 JobData（`BroadcastJobData`）、Quartz 存储配置（`QuartzStoreConfigurator`）都做到了"单一实现来源"，`JobListSnapshotBuilder`、`JobParameterSchemaValidator`、`SchedulePlanExplainer` 已把部分重逻辑外置。因此本方案**不做推倒重写**，只做"消除重复装配漂移 + 收敛上帝门面 + 参数对象化 + 控制流化简 + 修复跨层绕过"的定向治理。

但审查确认了 **3 类必须优先修复（P0）的真实风险**，它们的共同特征是"静默失败、不报错但行为不一致"：

1. **单切片 / 多切片两套装配各写一份**（`SchedulingExtensions` vs `MultiSchedulerExtensions`），已产生真实漂移：多切片装配**未注册** `ISchedulePlanExplainer` 与 `ISchedulingAiToolFacade`。经三方评审复核（§10.3）：当前执行端（`MudAdmin.JobWorker` / `MudAdmin.AiWorker`）**并不解析**这两个端口——它们只由 Api 宿主消费，且执行端的 Mediator 只注册本端模块、不含 Monitor 查询处理器，即使补注册也无法真正工作。因此这条的真实性质是**装配边界不清 + 双份维护隐患**，而非现网启动故障；治理方向应从「补注册」修订为「共享核心语义 + 显式分离管理端专属端口」（见 §10.6 R1）。
2. **misfire 落痕绕过日志唯一出口**：`JobAuditTriggerListener` 直接 `IFreeSql.Insert(new SysJobLog{...})`，与其余全部走 `IJobLogWriter → IMonitorLogStore` 的路径分叉，破坏"调度日志单一写入口"的结构连贯性。
3. **触发参数拼装与 JobKey 解析在两个调度器实现里逐行复制**（`QuartzJobScheduler` vs `AggregatingJobScheduler`），后者的任何字段变更都不会同步到前者。

其余为 P1（结构治理，收益高、风险可控）与 P2（可维护性打磨）。

### 0.2 决策记录（D）

| 编号 | 决策 | 理由 / 约束 |
| --- | --- | --- |
| D1 | **对外契约签名一律不变**（`ISchedulingAiToolFacade`、`IJobScheduler`、`IBroadcastRouter`、`IInstanceRegistry`、`IJobExecutorRegistry`） | 契约在 `Api.Contracts`，被 `MudAdmin.Ai` 的 `SchedulingAiToolService`、控制器、ContractTests 共享；改签名会放大爆炸半径。治理只改"实现内部"。 |
| D2 | 门面治理采用**实现拆分 + 薄门面委派**，不拆接口 | 对齐 `backend/AGENTS.md`「工作流引擎是纯门面、编排协作者在 Application」的既有范式；`SchedulingAiToolFacade` 保留为 **17** 方法门面（契约实测 17，v1.0 误记 19）。v1.2 落地：只抽 `SchedulingMutationPrecheck` 与 `SchedulingChangeDiffer` 两个协作者；查询编排按 §10.2「可被独立单测覆盖才抽」的门槛**留在门面**（原列的 `SchedulingQueryFacade` 不实施）。 |
| D3 | **日志唯一出口原则**：misfire 落痕改走 `IJobLogWriter`（必要时对其增加一个 misfire 语义重载或专用方法） | `MudAdminJob.WriteJobLogAsync` 与 `SysJobLogWriter` 已确立唯一路径，监听器直写 FreeSql 属结构外孤岛。 |
| D4 | 引入**内部载体 record** 替代长参数：`JobDefinitionSpec`、`JobTriggerDescriptor`、`TriggerAggregate`、`ProviderDialect`；默认放适配器 `internal`，不进 `Api.Contracts` | 降低 7~10 参数方法的错位风险；仅在跨程序集需要时才提升到 Contracts（当前无需）。v1.2 落地：`TriggerAggregate`（internal）已建；`ProviderDialect` 按 §10.4 与 P1-5 合并为 `SchedulingDialects`。v1.4 落地：`JobDefinitionSpec`、`TopologyContext`（均 internal）；`JobTriggerDescriptor` 经复核判定不实施（`BuildTrigger` 仅 6 参、生产调用点 3 处）。 |
| D5 | 单/多切片装配收敛为**共享私有注册方法**，在 `SchedulingExtensions` 与 `MultiSchedulerExtensions` 间复用 | 消除双份维护与漏注册；`QuartzStoreConfigurator` 已示范"store 单一来源"，本决策把其余公共注册补齐。v1.2 落地：实际载体为 `Composition/SchedulingCoreRegistrations.cs`（`AddSemantics` + `AddBroadcast`）。 |
| D6 | **provider → 方言映射单一来源**：新增/收敛到 `SchedulingDialects`，供 Scripts / SchemaInitializer / StoreConfigurator 共用 | 现有三处各自维护 mysql/postgres/oracle/sqlite/sqlserver 映射，新增方言需改三处。v1.2 已落地（P1-5）。 |
| D7 | **不新增第三方包、不改变依赖面** | 维持 `InfrastructureBoundaryTests` 白名单；治理全部在现有依赖内完成。 |
| D8 | 分三批（P0/P1/P2）独立交付，**每批单独跑 `./tools/gate.ps1`（Fast）**；每批可独立回滚 | 小步、可回滚、可审计。 |
| D9 | "把调度切片纳入 `GodClassArchitectureTests` 类型规模门禁"**列为后续人工预算项**，本方案先建基线，不擅自改门禁阈值 | 避免方案越权改门禁；先以"只降不升"预算登记。 |

---

## §1 背景与复核证据

### 1.1 项目定位

`MudAdmin.Platform.Scheduling` 是 Quartz.NET 的**适配器程序集**（对应 `backend/AGENTS.md` 架构分层中"适配器（8 个）"之一），承担：

- 具名调度器装配（单切片 `Scheduling` / 多切片 `SchedulingSlices`）；
- 执行器注册表（反射扫描 `[JobExecutor]`）；
- 自研语义：重试（指数退避）、广播、实例注册表、MapReduce、触发计划解释；
- AdoJobStore 建表自愈（多方言嵌入脚本）；
- 系统清理 Job 与调度 AI 工具门面。

它只依赖 `SharedKernel` / `Api.Contracts` / `Domain` / `Application` / `Infrastructure.Abstractions`，不引入 ASP.NET Core / Identity / AI / Documents（见 csproj 注释与 `GlobalUsings.cs`）。

### 1.2 目录职责盘点

| 目录 | 文件数 | 职责 | 本方案关注度 |
| --- | ---: | --- | --- |
| `Ai/` | 1 | 调度 AI 工具门面（510 行） | ★★★ 上帝门面 |
| `Broadcast/` | 6 | fanout 广播路由（进程内 / RabbitMQ）与接收端 | ★★ 连接管理混杂 |
| `Composition/` | 5 | DI 装配（单/多切片）、存储配置、Options 校验 | ★★★ 装配双份 |
| `Execution/` | 7 | 执行器注册表、重试、MapReduce、计划解释、misfire 监听、日志写 | ★★★ 跨层绕过 |
| `Health/` | 1 | RabbitMQ 就绪探针 | ☆ |
| `Hosting/` | 11 | 拓扑构建/收敛、引导、心跳、管理端生命周期 | ★★ Bootstrap 双份 |
| `Instances/` | 2 | Redis / 单机实例注册表 | ☆ 正例 |
| `Jobs/` | 7 | 系统清理 Job | ★ 时间源不一致 |
| `Management/` | 3 | 调度器管理端口（单/聚合/镜像） | ★★★ 重复实现 |
| `Persistence/` | 3 | QRTZ 建表自愈与脚本解析 | ★★ 方言映射散落 |

### 1.3 复核证据（可复现）

- 文件规模：`find backend/framework/MudAdmin.Platform.Scheduling -name '*.cs' -not -path '*/obj/*' -not -path '*/bin/*' -exec wc -l {} +` → 合计 4340 行、45 个文件（v1.0 误记 43），最大单文件 `Ai/SchedulingAiToolFacade.cs` 510 行。
- 装配分叉：`grep -n "AddSingleton<ISchedulePlanExplainer\|AddScoped<ISchedulingAiToolFacade" Composition/SchedulingExtensions.cs` 命中；`MultiSchedulerExtensions.cs` 全文无这两个注册。
- 日志绕过：`Execution/JobAuditTriggerListener.cs:44` `GetRequiredService<IFreeSql>()` 与 `:46` `fsql.Insert(new SysJobLog`。
- 重复拼装：`Management/QuartzJobScheduler.cs:27` 与 `Management/AggregatingJobScheduler.cs:44` 均为 `new JobDataMap { [MudAdminJob.ExecutorNameKey] = descriptor.Name }`。

---

## §2 问题清单与分级

> 编号规则：`GC`=上帝类，`MM`=模块化幻象，`NA`=无架构意识（长参数），`CB`=代码膨胀，`AC`=架构腐化。等级：P0 必修 / P1 应修 / P2 可修。

### 2.1 上帝类

| 编号 | 证据（文件:行） | 判定 | 等级 |
| --- | --- | --- | --- |
| GC-1 | `Ai/SchedulingAiToolFacade.cs` 23-31（8 个构造依赖）、43-307（**17** 个公开方法）、365-426（`ValidateMutation` 约 60 行）、433-483（`PlanChangedFields` 约 50 行） | **门面型上帝类**：一个类同时做 A 层只读诊断、B 层目录/计划/配置快照、C 层写类预检；虽已委派 `JobListSnapshotBuilder`/`JobParameterSchemaValidator`/`planExplainer`，但"查询编排、变更预检规则、变更字段 diff、运行时定位/关键词过滤"四类逻辑仍内聚。 | P1 |
| GC-2 | `Broadcast/RabbitMqBroadcastRouter.cs` 24-321：`IHostedService`(55-61)、`IBroadcastRouter`(95-111)、消费者(162-191)、重连循环(233-266)、健康数据源(44-53)、`Dispose`(87-91) | **多职责类**：连接生命周期 + 消息收发 + 重连 + 健康探针挤在一个 321 行类，虽内聚于 RabbitMQ 传输，但可拆"连接管理器 / 路由"。 | P2 |
| GC-3 | `Management/QuartzJobScheduler.cs` 8-278：管理操作（16-99）+ 静态投影工具 `ReadSchedulerAsync`(105-201)、`ResolveTriggerState`(206-216)、`GetInt`/`IsManualTrigger`/`TriggerByKeyOnSchedulerAsync`(218-262) | **职责混合**：既是实例服务又是被 `AggregatingJobScheduler` 跨类复用的静态工具库；投影逻辑应独立。 | P1 |
| GC-4 | `Composition/SchedulingOptionsValidator.cs` 16-105（单方法约 90 行、14 个顺序 `if`） | **校验器上帝方法**：把 InstanceId/SchedulerName/TablePrefix/ThreadCount 与每个 Job 的 8 项规则全塞进一个方法。 | P1 |
| GC-5 | `Ai/SchedulingAiToolFacade.cs` 365-426 | **局部上帝方法**（`ValidateMutation`）：执行器存在/名称空/重名/领域不变量/Cron/参数必填/Schema 七类校验内联。 | P1 |

### 2.2 模块化幻象

| 编号 | 证据（文件:行） | 判定 | 等级 |
| --- | --- | --- | --- |
| MM-1 | `Composition/SchedulingExtensions.cs` 69-81 vs `Composition/MultiSchedulerExtensions.cs` `RegisterBroadcastRouter` 160-173；`SchedulingExtensions.cs` 43-57 vs `MultiSchedulerExtensions.cs` `RegisterHeartbeat` 176-197；且 `MultiSchedulerExtensions` 全文**缺** `ISchedulePlanExplainer`/`ISchedulingAiToolFacade` 注册（`SchedulingExtensions.cs` 62-65 有） | **装配幻象**：看是两个文件、实为同一职责双份维护，已真实漂移（漏注册端口）。这是本方案最高优先级。 | **P0** |
| MM-2 | `Management/QuartzJobScheduler.cs` TriggerAsync 27-39 vs `AggregatingJobScheduler.cs` TriggerAsync 44-56；`ResolveJobKeyAsync` 265-277 vs 181-193 | **触发/解析重复**：`BroadcastJobData.Build` 已示范"唯一构造点"，但 Trigger 的 JobData 拼装与 JobKey 解析未同源。 | **P0** |
| MM-3 | `Hosting/JobSchedulerBootstrap.cs` 26-56 vs `Hosting/ProfileSchedulerBootstrap.cs` 17-30：都做 LookupScheduler + `AddTriggerListener(JobAuditTriggerListener)` + 调 `ApplyTopologyAsync` | **Bootstrap 双份**：`ApplyTopologyAsync` 已抽静态复用，但"查找 + 挂监听器"仍各写一遍。 | P2 |
| MM-4 | `MultiSchedulerExtensions.cs` `ScanExecutorNames` 200-216 与 `Execution/JobExecutorRegistry.cs` 构造 19-42 均反射扫描 `[JobExecutor]` | **重复扫描**：同一反射逻辑两份。 | P2 |
| MM-5（正例） | `Hosting/InstanceHeartbeatLoop.cs` 12-66 模板方法 + `SchedulingInstanceHeartbeat`/`ProfileInstanceHeartbeat`；`Hosting/JobTopology.cs` 单一来源；`Broadcast/BroadcastJobData.cs` 唯一构造点 | **真实拆分**：可作为 P0/P1 重构的范式参照，**不需治理**。 | — |

### 2.3 无架构意识（长参数 / 跨模块数据长参数传递）

| 编号 | 证据（文件:行） | 判定 | 等级 |
| --- | --- | --- | --- |
| NA-1 | `Hosting/JobTopology.cs` `CreateJobDetail` 23-39：8 个参数（descriptor, key, displayName, description, jobParams, maxRetryTimesOverride, retryIntervalOverride, persistedWfContext） | 调用方 3 处（`JobSchedulerBootstrap` 93/129、`CustomJobTopology` 55）每次拼 8 值，漏传显示名会回退 JobKey（类注释自身承认此风险）。应改 `JobDefinitionSpec`。 | P1 |
| NA-2 | `Hosting/JobSchedulerBootstrap.cs` `ApplyTopologyAsync` 69-77：8 个参数 | 同上，应用上下文对象承载。 | P1 |
| NA-3 | `Hosting/CustomJobTopology.cs` `SyncOnceAsync` 27-29：7 个参数 | 同上。 | P1 |
| NA-4 | `Ai/SchedulingAiToolFacade.cs` `GetJobLogsAsync` 63-65（10 参数）、`GetJobListAsync` 47-48（6 参数）；契约 `Api.Contracts/Scheduling/SchedulingAiToolFacade.cs` 45-47 | 接口层长参数，AI 工具拼装易错位；建议查询参数对象（不改接口语义时可先内部适配）。 | P1 |
| NA-5 | `Management/QuartzJobScheduler.cs` `ReadSchedulerAsync` 121-129：9 个散变量表达"触发器聚合状态"（triggerType/cron/intervalSeconds/nextFireTime/scheduledCount/pausedCount/blockedCount/completeCount/hasErrorTrigger） | 状态散落，应封 `TriggerAggregate`。 | P1 |

### 2.4 代码膨胀（if-else 链 / 深层嵌套）

| 编号 | 证据（文件:行） | 判定 | 等级 |
| --- | --- | --- | --- |
| CB-1 | `Management/QuartzJobScheduler.cs` `ReadSchedulerAsync` 131-189：foreach 内 manual/cron/simple/else/else 五段分支 + 四个 `if(state==...)` + 外层 `IsJobGroupPaused` | 约 60 行控制流，可用"触发器类型 switch + 状态聚合器"简化。 | P1 |
| CB-2 | `Management/QuartzJobScheduler.cs` `ResolveTriggerState` 206-216：四层嵌套三元（`scheduledCount==0 ? null : hasError ? ... : paused==scheduled ? ... : blocked>0 ? ... : complete==scheduled ? ... : NORMAL`） | 认知负担高，建议改显式 `if`/状态机。 | P1 |
| CB-3 | `Composition/SchedulingOptionsValidator.cs` 46-102：对每个 Job 堆叠约 10 项检查 | 拆为每字段独立校验方法/规则表。 | P1 |
| CB-4 | `Persistence/QuartzSchemaInitializer.cs` `EnsureTablesAsync` 68-124：`for attempt` 内 try/catch/continue + 两次 `TableExistsAsync` + 尾部抛异常 | 重试与"脚本是否生效"双重判定交织，约 55 行深嵌套；应抽 `TableInitializationAttempt`。 | P2 |
| CB-5 | `Execution/SchedulePlanExplainer.cs` `Explain` 30-48：if cron / if interval / else 内嵌 manual 与 unknown 三元 | 分支尚可读，属轻微；可改 triggerType 策略分发。 | P2 |

### 2.5 架构腐化

| 编号 | 证据（文件:行） | 判定 | 等级 |
| --- | --- | --- | --- |
| AC-1 | `Execution/JobAuditTriggerListener.cs` 41-66：`scopeFactory` → `GetRequiredService<IFreeSql>()` → `fsql.Insert(new SysJobLog{...})`；对比 `Execution/SysJobLogWriter.cs` 12-24 与 `Infrastructure.Abstractions/Scheduling/MudAdminJob.cs` `WriteJobLogAsync` 126-148 均走 `IJobLogWriter → IMonitorLogStore` | **绕过日志唯一出口**：`Execution` 目录直接依赖 `IFreeSql` + `Domain.System.SysJobLog`，破坏结构连贯性；且 `MisfireReasonCode/MisfireCount/LastMisfireTime` 只有此路径写，其他日志端口不感知。 | **P0** |
| AC-2 | `Ai/SchedulingAiToolFacade.cs`：`new SysJob.Create(...)` 397-399（Domain 聚合）+ `mediator.Send(...)`（Application 查询）+ 直接读 `scheduler`/`registry`（运行态）；方法体跨领域不变量 / 应用编排 / 调度运行态三类逻辑（构造依赖本身均在适配器内，v1.0「横跨 Domain/Application/Quartz」表述失准） | **跨层聚合**：适配器同时做领域不变量预检、应用查询编排、调度运行态访问，边界模糊。虽为 AI 门面设计使然，但应显式分层委派（与 GC-1 同源治理）。 | P1 |
| AC-3 | `Jobs/JobLogCleanJob.cs:32` `DateTime.UtcNow` vs `AiChatSessionCleanJob.cs:39`、`LoginInfoCleanJob.cs:40`、`OperLogCleanJob.cs:38`、`AiAgentRunCleanJob.cs:41` 均用 `timeProvider.GetUtcNow()`；`JobAuditTriggerListener.cs:45` 亦 `DateTime.UtcNow` | **时间源不一致**：同目录清理 Job 存在两套时间获取方式（`UtcNow` 未入门禁禁用清单，但与既有 `TimeProvider` 约定不一致，测试可替换性差）。 | P2 |
| AC-4 | 同 MM-1：`MultiSchedulerExtensions` 未注册 `ISchedulePlanExplainer`/`ISchedulingAiToolFacade` | **装配边界不清**：经复核，执行端当前不解析这两个端口（无现网故障）；但若未来执行端接入 AI 工具，因 Mediator 未注册 Monitor 处理器仍无法工作。治理目标是「共享核心 + 显式分离」，而非补注册。 | **P0** |
| AC-5 | provider→方言映射三处各自维护：`Persistence/QuartzScripts.cs` `NormalizeProvider` 51-60、`Persistence/QuartzSchemaInitializer.cs` `ToDataType` 142-149、`Composition/QuartzStoreConfigurator.cs` switch 23-41 | **方言映射散落**：新增数据库方言需同步三处，且三处命名口径略有差异（postgres/postgresql、mssql/sqlserver）。 | P1 |
| AC-6 | `Management/AggregatingJobScheduler.cs` `ResolveAllAsync` 133-145 + `ResolveForExecutorAsync` 148-162 与 `Broadcast/MultiBroadcastSubscriptionService.cs` `FindSchedulerAsync` 51-70 均"跨全部调度器逐一探测持有者" | **探测逻辑重复**：跨调度器定位在多处实现。 | P2 |
| AC-7 | `Management/AggregatingJobScheduler.cs` 133-145 使用 `_services.GetRequiredKeyedService<ISchedulerFactory>`（服务定位） | 动态键控解析属白名单允许场景（`ServiceProviderInjectionArchitectureTests`），但应集中到单一 `SchedulerLocator` 以便登记理由。 | P2 |

### 2.6 分级汇总

| 等级 | 条目 | 目标落地批次 |
| --- | --- | --- |
| **P0**（3 类 / 4 条目） | MM-1 + AC-4（装配边界）、AC-1（日志出口）、MM-2（触发同源） | 第一批 |
| **P1**（8） | GC-1、GC-3、GC-4、GC-5、NA-1~NA-5、AC-2、AC-5 | 第二批 |
| **P2**（7） | GC-2、MM-3、MM-4、CB-4、CB-5、AC-3、AC-6、AC-7（CB-4/CB-5 可并入第二或第三批） | 第三批 |

---

## §3 目标与非目标

### 3.1 目标

1. **消除静默漂移**：单/多切片装配同源，所有管理端端口在两种宿主下均可解析（P0）。
2. **恢复日志唯一出口**：misfire 落痕与执行终态走同一 `IJobLogWriter` 通道（P0）。
3. **收敛重复实现**：触发 JobData 拼装、JobKey 解析、跨调度器定位各只有一份（P0/P2）。
4. **门面瘦身、职责分层**：`SchedulingAiToolFacade` 保留契约形状，内部拆为查询/预检/diff 协作者（P1）。
5. **参数对象化**：7~10 参数方法降为 1~3 参数 + 载体对象（P1）。
6. **控制流可读**：触发器投影与 Options 校验从嵌套分支改为 `switch`/规则表（P1/P2）。
7. **方言映射单一来源**：新增数据库方言只改一处（P1）。

### 3.2 非目标

- ❌ 不重写 Quartz 语义、不改 Job 执行生命周期、不改广播 fanout 协议与 `broadcastDelivered` 防回环约定。
- ❌ 不改任何对外契约签名、HTTP 接口、OpenAPI 分组、权限码、配置键、种子数据、DB 表结构。
- ❌ 不优化无关 warning/格式、不做无关重构扩大 diff（遵循 AGENTS「不要顺手修无关 warning」）。
- ❌ 不新增第三方包、不改变程序集依赖面。
- ❌ 不引入"关掉校验"的开关，不触碰密钥/部署形态。

---

## §4 架构能力盘点与总体方案

### 4.1 已有良好结构（保留并复用）

| 结构 | 现状 | 复用方式 |
| --- | --- | --- |
| `JobTopology` 单一实现 | JobDetail/Trigger 组装、幂等写入、期望态对账集中一处 | 参数对象化后继续作为唯一来源 |
| `CustomJobTopology` | 自定义分组收敛独立于系统任务 | 不变 |
| `InstanceHeartbeatLoop` 模板方法 | 注册→续约→注销 + 子类只提供标识/日志 | **P0/P1 重构的范式参照** |
| `BroadcastJobData.Build` | 广播触发 JobData 唯一构造点 | **P0 把 Trigger 拼装也归此思路** |
| `QuartzStoreConfigurator` | store/线程池配置单一 switch | 扩展为"公共注册收敛"的落点 |
| `JobListSnapshotBuilder` / `JobParameterSchemaValidator` / `SchedulePlanExplainer` | 已从门面外置的重逻辑 | 门面拆分直接复用，避免重复造 |
| `SysJobLogWriter` → `IMonitorLogStore` | 日志端口唯一出口 | **P0 misfire 改走此出口** |

### 4.2 目标组件结构（治理后）

> v1.2 标注「未实施」的条目属 P2 / 降级项，其余为已落地结构。

```
Management/
  IJobScheduler 实现
  ├── QuartzJobScheduler            （单调度器，TriggerAsync 经 TriggerJobDataFactory + JobKeyLocator）
  ├── AggregatingJobScheduler       （跨调度器聚合，复用同一 Factory/Locator/Projector）
  ├── JobScheduleProjector          （新增）ReadSchedulerAsync 的纯函数投影（TriggerAggregate 输入）
  ├── TriggerAggregate              （新增）多触发器归并记录
  ├── TriggerJobDataFactory         （新增）触发 JobData 唯一构造（与 BroadcastJobData 对齐）
  ├── JobKeyLocator                 （新增）按执行器名解析 JobKey，未注册给出中文错误
  └── SchedulerLocator              （新增）跨具名调度器统一探测（聚合端口与广播订阅共用；P2-6）
Execution/
  └── JobAuditTriggerListener       （已改）misfire 落痕走 IJobLogWriter，去掉 IFreeSql/Domain.System 依赖
Ai/
  SchedulingAiToolFacade            （薄门面：查询编排留在门面，写类预检与差异计算委派）
  ├── SchedulingMutationPrecheck    （新增）C 层预检规则 + 参数校验适配
  └── SchedulingChangeDiffer        （新增）PlanChangedFields（静态）+ ExplainPlan
Composition/
  SchedulingExtensions / MultiSchedulerExtensions
    └── SchedulingCoreRegistrations.AddSemantics / AddBroadcast（共享核心 + 广播路由）
Persistence/
  SchedulingDialects                （新增）provider 归一 + DataType + store 分支单一来源
```

### 4.3 治理原则

1. **契约冻结**：所有改动限于实现程序集内部（`internal`），`Api.Contracts` 只允许**新增内部不需要**；确需新增记录时优先放在适配器内。
2. **行为等价优先**：每次拆分以"现有集成测试 + 手动触发/暂停/广播冒烟"为绿灯基线，先等价后优化。
3. **门禁驱动**：每批必须 `dotnet build MudAdmin.slnx` + `./tools/gate.ps1`（Fast）全绿；触发契约面时追加 `tests/MudAdmin.ContractTests` 与 `HostCompositionDiTests`。
4. **只降不升**：若引入类型/方法规模预算，仅登记存量基线，不做阈值放宽。

---

## §5 数据与契约变更

| 变更面 | 结论 | 说明 |
| --- | --- | --- |
| HTTP / OpenAPI | **无** | 不新增/修改控制器动作；OpenAPI 分组覆盖不变，`ContractTests` 基线零 diff。 |
| `Api.Contracts.Scheduling` 接口签名 | **无** | `ISchedulingAiToolFacade`（**17** 方法）、`IJobScheduler`、`IBroadcastRouter`、`IInstanceRegistry`、`IJobExecutorRegistry` 签名冻结。 |
| 新增内部类型 | 有（默认 `internal`，不进契约） | 已落地：`TriggerAggregate`、`JobScheduleProjector`、`TriggerJobDataFactory`、`JobKeyLocator`、`SchedulerLocator`、`SchedulingCoreRegistrations`、`JobDefinitionSpec`、`TopologyContext`；例外（`public`）：`SchedulingMutationPrecheck`/`SchedulingChangeDiffer`（被公共门面构造注入）、`RabbitMqConnectionManager`（被公共路由构造注入）。`JobTriggerDescriptor` 不实施（v1.4 复核：收益不足）。 |
| `JobLogEntry` / `IMonitorLogStore` | **`JobLogEntry` 增加可选字段**（见 §10.6 R2） | misfire 行需承载 `LogType` / `MisfireReasonCode` / `MisfireCount` / `LastMisfireTime`，现行 `JobLogEntry` 不含；按位置参数末尾追加可选字段（默认值保持执行终态语义），`IMonitorLogStore.WriteJobLogAsync` 签名不变。 |
| 配置键（`config.manifest.json`） | **无** | 不新增/删除配置键。 |
| 数据库 Schema / 种子 | **无** | 不触碰 `db/quartz` 脚本内容（仅代码端方言归一），不触碰 `InstallSeedData`。 |
| 依赖面 / 包版本 | **无** | 不新增包；`Directory.Packages.props` 不动。 |
| 权限码 / 菜单 / i18n | **无** | 本方案纯后端内部重构。 |

> 结论：**本方案是"零对外契约变更"的内部架构治理**，可通过现有测试套件回归兜底，无需前端/契约夹具同步。

---

## §6 详细修复方案

### 第一批（P0）

> v1.2：全部已落地并复核（见 §10.7）。

#### P0-1 装配收敛：共享核心语义 + 管理端专属端口分离（MM-1 / AC-4，v1.1 修订）

- **现状**：`SchedulingExtensions.AddMudAdminScheduling`（单切片）与 `MultiSchedulerExtensions.AddMudAdminSchedulingMulti`（多切片）各写一份公共注册；多切片未注册 `ISchedulePlanExplainer`、`ISchedulingAiToolFacade`。
- **评审结论（详见 §10.3 / §10.6 R1）**：执行端（`JobWorker`/`AiWorker`）当前**不解析**这两个端口，其 Mediator 也未注册 Monitor 查询处理器——**补注册不仅无必要，还会制造「看似可解析、实则运行期无 handler」的陷阱**。因此 v1.0 的「两装配完全同源」目标修订为：
  - **共享核心**（两端都要）：`IJobRetryPolicy`、`IMapReduceExecutor`、`ICronScheduleValidator`、`IJobLogWriter`、执行器类型 transient 注册、广播路由分支。
  - **宿主角色差异显式化**：实例注册表/心跳在单切片是「一条心跳」，在多切片是「每切片一条」（`ProfileInstanceHeartbeat`），语义不同，保留各自实现，不强行合并。
  - **管理端专属**（仅 `AddMudAdminScheduling`）：`ISchedulePlanExplainer`、`ISchedulingAiToolFacade`。
- **实施步骤**：
  1. 新建 `Composition/SchedulingCoreRegistrations.cs`（`internal static`），提供 `AddSemantics(IServiceCollection)`（4 个语义端口 + 执行器 transient）与 `AddBroadcast(IServiceCollection, bool useRabbitMq)`（含 HealthCheck）。
  2. `SchedulingExtensions` 用两者替换 38-41（执行器类型）、58-67（语义 + 日志）、69-81（广播）三段。
  3. `MultiSchedulerExtensions` 用两者替换 55-64 与 `RegisterBroadcastRouter`（160-173），并删除该私有方法。
  4. 单切片保留 62-65 的 `ISchedulePlanExplainer`/`ISchedulingAiToolFacade` 注册，并补注释声明「管理端专属，执行端不得注册」。
  5. `QuartzStoreConfigurator` 已共享，不动；注册顺序约束（`QuartzSchemaInitializer` 先于 `AddQuartzHostedService`；`IHostedService` 先于订阅端）在各装配内以注释固化。
- **涉及文件**：`Composition/SchedulingCoreRegistrations.cs`（新增）、`Composition/SchedulingExtensions.cs`、`Composition/MultiSchedulerExtensions.cs`。
- **验收断言**：新增 `SchedulingCompositionTests`（UnitTests，只断言服务描述符集合、不构建容器）：① 两套装配的核心语义端口各恰有一份描述符；② 多切片装配**不含** `ISchedulePlanExplainer`/`ISchedulingAiToolFacade`（负向，防误加）；③ 单切片（ManageOnly=true）含二者。
- **风险**：低。两端的可解析服务集合均不变（多切片仅把重复的广播私有方法换成共享实现）。

#### P0-2 misfire 落痕回归日志唯一出口（AC-1）

- **现状**：`JobAuditTriggerListener.TriggerMisfired` 直接 `IFreeSql.Insert(new SysJobLog{...})`，`Execution` 目录携 `IFreeSql`、`Domain.System` 依赖。
- **目标**：改为构造 `JobLogEntry` 调 `IJobLogWriter.WriteAsync`（注入 `IJobLogWriter`，`Scoped` 经 `scopeFactory` 解析），移除 `IFreeSql`/`SysJobLog` 直接依赖。
- **实施步骤**（v1.1 明确，见 §10.6 R2）：
  1. `JobLogEntry`（`Api.Contracts`）在位置参数末尾追加可选字段：`string LogType = JobLogTypes.Execution`、`string? MisfireReasonCode = null`、`int? MisfireCount = null`、`DateTime? LastMisfireTime = null`。因 `JobLogTypes` 定义在 `Domain` 而 Contracts 不引用 Domain，常量值以字面量 `"execution"/"misfire"` 对齐，并在注释里指向唯一来源。
  2. `MonitorLogStore.WriteJobLogAsync`（Persistence）改读 `entry.LogType` 与三个 misfire 可选字段（null 时保持原行为）；`IMonitorLogStore` 签名不变。
  3. `JobAuditTriggerListener` 构造**不变**（仍为 `IServiceScopeFactory` + `ILogger`），在 `TriggerMisfired` 的 scope 内同时解析 `IJobLogWriter` 与 `TimeProvider`（后者一并解决 AC-3 的时间源不一致）；构造 `JobLogEntry`（`Status="1"`、`LogType=Misfire`、`CostTimeMs=0`）调 `WriteAsync`。
  4. 移除 `using FreeSql;`、`using MudAdmin.Domain.System;`。
- **涉及文件**：`Execution/JobAuditTriggerListener.cs`、`Execution/SysJobLogWriter.cs`、`Execution/JobLogEntry`（若在 Contracts/Infrastructure.Abstractions 侧需评估）、`Infrastructure.Abstractions/Scheduling/MudAdminJob.cs`（仅若 `JobLogEntry` 定义在此）。
- **验收断言**：单元测试验证 `TriggerMisfired` 调用 `IJobLogWriter`（Mock）且不再触达 `IFreeSql`；新增 `JobLogEntry` 携带 `LogType=Misfire` 与三个 misfire 字段；`MonitorLogStore` 映射由集成测试（SQLite）验证 misfire 行四列落库正确。
- **风险**：`JobLogEntry` 字段扩展牵动 `IMonitorLogStore` 实现（Persistence）；若实现位于他程序集需跨程序集评估，必要时保持字段映射在 `SysJobLogWriter` 内完成。

#### P0-3 触发 JobData 与 JobKey 解析同源（MM-2）

- **现状**：`QuartzJobScheduler.TriggerAsync`（27-39）与 `AggregatingJobScheduler.TriggerAsync`（44-56）逐行重复构造 `JobDataMap`；`ResolveJobKeyAsync` 两份（265-277 / 181-193）。
- **目标**：新增 `Execution/TriggerJobDataFactory`（对齐 `BroadcastJobData`）产出 `JobDataMap`；新增 `Execution/JobKeyLocator` 统一"按执行器名解析 JobKey"。两个 Scheduler 复用。
- **实施步骤**：
  1. `TriggerJobDataFactory.Create(descriptor, jobParams, wfContext, detailFallbackExecutorName?)` → `JobDataMap`，覆盖"显式传参优先、未传沿用 JobDetail"语义。
  2. `JobKeyLocator.Resolve(scheduler, descriptor)` 迁出 `ResolveJobKeyAsync`。
  3. 替换两处 TriggerAsync 拼装与两处 ResolveJobKeyAsync；`TriggerByKeyOnSchedulerAsync` 内的 JobData 构造亦改走工厂。
- **涉及文件**：`Execution/TriggerJobDataFactory.cs`（新增）、`Execution/JobKeyLocator.cs`（新增）、`Management/QuartzJobScheduler.cs`、`Management/AggregatingJobScheduler.cs`。
- **验收断言**：既有 Trigger 相关集成用例 + 新增单测（jobParams null 时沿用 JobDetail、wfContext 透传、ExecutorName 兜底 key.Name）全绿。
- **风险**：`MergedJobDataMap` 语义微妙，必须以现有 `TriggerByKeyOnSchedulerAsync` 行为为准做等价测试。

### 第二批（P1）

> v1.2：P1-1（最小集）/ P1-2 / P1-3 / P1-5 已落地；P1-4 降级未实施。

#### P1-1 `SchedulingAiToolFacade` 门面拆分（GC-1 / GC-5 / AC-2）

> v1.2 实施口径（按 §10.2 门槛收敛）：只抽 2 个协作者，不抽 `SchedulingQueryFacade`——查询编排各方法已足够短且被三套 AI 工具测试直接覆盖，再抽一层净收益为负。

- **目标**：保留 `ISchedulingAiToolFacade` **17** 方法门面；写类与差异计算拆 2 协作者，查询编排留在门面：
  - `SchedulingMutationPrecheck`：C 层预检（Trigger/Pause/Resume/Add/Update）+ `ValidateMutation`/`ValidateParams` + `ValidateJobParameters`，复用 `JobParameterSchemaValidator`、`SysJob.Create`（领域不变量）。
  - `SchedulingChangeDiffer`：`PlanChangedFields`（静态纯函数）+ `ExplainPlan`（未来 3 次触发时刻）。
  - `SchedulingAiToolFacade` 的 C 层方法体改为对 `mutationPrecheck` 的一行委派；查询方法保持现状。
- **可见性说明**：两个协作者是被公共门面构造注入的实现类型（`CS0051` 要求依赖可访问性不低于构造方法），故声明为 `public sealed`；`internal` 原则仅适用于不被公共类型注入的新增类型。
- **实施步骤**：先抽 `SchedulingChangeDiffer`（最低风险）→ 抽 `SchedulingMutationPrecheck`；每步跑既有三套 AI 工具测试。
- **涉及文件**：`Ai/SchedulingAiToolFacade.cs` + `Ai/SchedulingMutationPrecheck.cs` / `Ai/SchedulingChangeDiffer.cs`（新增）、`Composition/SchedulingExtensions.cs`（注册）。
- **验收断言**：C 层 6 个方法为纯委派；既有 `SchedulingAiToolServiceTests`/`SchedulingAiToolCatalogTests`/`SchedulingAiToolProposalTests` 零 diff 全绿；新增 `SchedulingChangeDifferTests`（新建 / 无变更 / 全字段变更 / 触发方式归一）绿。
- **风险**：行为漂移；用既有 AI 工具测试作为等价护栏。

#### P1-2 投影逻辑外置 + 控制流化简（GC-3 / CB-1 / CB-2 / NA-5）

- **目标**：新增 `Management/JobScheduleProjector`（internal static），把 `ReadSchedulerAsync` 的投影转为纯函数；引入 `TriggerAggregate` 记录替代 9 个散变量；`ResolveTriggerState` 改显式 `if` 或状态机。（v1.2 已落地）
- **实施步骤**：
  1. 定义 `internal sealed record TriggerAggregate{TriggerType,Cron,IntervalSeconds,NextFireTime,ScheduledCount,PausedCount,BlockedCount,CompleteCount,HasError}` + `Apply(trigger,state)`。
  2. 抽 `JobScheduleProjector.Project(key, description, jobDataMap, entries, groupPaused)`（跳过手动触发器、按既有优先级归并），`QuartzJobScheduler.ReadSchedulerAsync` 与 `AggregatingJobScheduler.GetJobsAsync` 改调它（当前 aggregating 已调 `ReadSchedulerAsync`，保持）。
  3. `ResolveTriggerState` 改 `switch`/if。
- **涉及文件**：`Management/JobScheduleProjector.cs`（新增）、`Management/QuartzJobScheduler.cs`。
- **验收断言**：为 projector 补充"无触发器 / 全暂停 / 任一 ERROR / BLOCKED / COMPLETE / NORMAL"六态单测；既有 `JobScheduleItem` 投影集成用例全绿。
- **风险**：Quartz 触发器状态语义细节；以现有 `ResolveTriggerState` 行为为准。

#### P1-3 校验器拆分（GC-4 / CB-3）

- **目标**：`SchedulingOptionsValidator.Validate` 拆为 `ValidateSection` + `ValidateJob(index, job, path)`，每字段一段，错误信息拼接逻辑集中于单一 helper。
- **涉及文件**：`Composition/SchedulingOptionsValidator.cs`。
- **验收断言**：现有 `SchedulingOptions` 校验用例全绿；为每种非法输入补参数化用例。
- **风险**：低。

#### P1-4 参数对象化（NA-1~NA-4）

> v1.4：已落地（含 NA-4 实现内参数对象）；`JobTriggerDescriptor` 经复核判定不实施。

- **目标**：`JobDefinitionSpec`（承载 descriptor/key/displayName/description/jobParams/retry覆盖/wfContext）作为 `CreateJobDetail` 入参；`ApplyTopologyAsync`/`SyncOnceAsync` 的上下文对象（scheduler/registry/scheduling/cronZone/logger/scope）可合并为 `TopologyContext`。`GetJobLogsAsync` 等契约长参数**冻结不改**（D1），仅在实现内以私有参数对象聚合。
- **涉及文件**：`Hosting/JobTopology.cs`、`Hosting/JobSchedulerBootstrap.cs`、`Hosting/CustomJobTopology.cs`、`Hosting/CustomJobSyncService.cs`。
- **验收断言**：拓扑构建集成/单测（`ApplyTopology`、自定义任务收敛）全绿；编译无行为变化。
- **风险**：低-中（改动点较多但机械）。
- **落地记录（v1.4）**：新增 [JobDefinitionSpec.cs](D:/Repos/MudAdminNet/backend/framework/MudAdmin.Platform.Scheduling/Hosting/JobDefinitionSpec.cs)（internal record，展示名 `required` 不得漏传）与 [TopologyContext.cs](D:/Repos/MudAdminNet/backend/framework/MudAdmin.Platform.Scheduling/Hosting/TopologyContext.cs)（承载 scheduler/registry/scheduling/cronZone/logger/归属范围）；`CreateJobDetail`/`ApplyTopologyAsync`/`SyncOnceAsync` 改为规格/上下文入参，`manageOnly` 由 `Scheduling.ManageOnly` 派生；门面内新增私有 `JobLogQuerySpec`/`JobListFilter`（接口签名不动）。

#### P1-5 方言映射单一来源（AC-5）

- **目标**：新增 `Persistence/SchedulingDialects`，提供 `Normalize(provider)`、`ToDataType(provider)`、`ConfigureStore(store, provider)` 三合一；Scripts/SchemaInitializer/StoreConfigurator 共用。
- **涉及文件**：`Persistence/SchedulingDialects.cs`（新增）、`Persistence/QuartzScripts.cs`、`Persistence/QuartzSchemaInitializer.cs`、`Composition/QuartzStoreConfigurator.cs`。
- **验收断言**：为 5 方言补归一化/DataType 映射一致性单测（mysql/postgres/postgresql/mssql/sqlserver/oracle/sqlite）。
- **风险**：低。

### 第三批（P2）

> v1.3：P2-2/3/4/5/6 已落地。v1.4：P2-1 已落地（`RabbitMqConnectionManager`），详见 §10.9。

- **P2-1** 拆 `RabbitMqBroadcastRouter`：连接/重连/健康移入 `RabbitMqConnectionManager`（GC-2）。（v1.4 已落地：连接/通道/队列/重连/清理入管理器，路由只留消息语义、处理器派发与宿主生命周期，健康检查行为不变）
- **P2-2** Bootstrap 去双份：`ProfileSchedulerBootstrap` 复用 `JobSchedulerBootstrap` 的"查找+挂监听器"私有方法（MM-3）。（v1.3 已落地：`LookupSchedulerAsync` + `AttachMisfireAuditListener` 两个 internal static 共享）
- **P2-3** `ScanExecutorNames` 复用 `JobExecutorRegistry` 已扫描结果（MM-4）。（v1.3 已落地：判定统一到 `JobExecutorRegistry.EnumerateExecutorTypes`，切片圈定直接调 `ScanExecutorNames`）
- **P2-4** `QuartzSchemaInitializer.EnsureTablesAsync` 抽重试尝试对象（CB-4）。（v1.3 已落地：`TableInitializationAttempt` 承载单次尝试，保留「未报错却缺表」的立即失败语义）
- **P2-5** `JobLogCleanJob` 改注入 `TimeProvider`；`JobAuditTriggerListener` 时间同源（AC-3）。（v1.3 已落地：清理 Job 构造注入 `TimeProvider`；监听器已在 P0-2 改用 scope 内 `TimeProvider`）
- **P2-6** 跨调度器探测收敛到 `SchedulerLocator`，`AggregatingJobScheduler` 与 `MultiBroadcastSubscriptionService` 复用（AC-6 / AC-7）。（v1.3 已落地；服务定位白名单新增 `SchedulerLocator` 条目）

---

## §7 测试矩阵

| 批次 | 用例层级 | 关键用例 | 守护目标 |
| --- | --- | --- | --- |
| P0-1 | 单元（服务描述符） | 新增 `SchedulingCompositionTests`：核心语义端口单一描述符；多切片**不含** AI/计划解释端口（负向）；单切片含二者。注意：`HostCompositionDiTests` 仅构建 Api 组合根，**不能**作为本条验收落点 | 共享核心 + 边界清晰 |
| P0-2 | 单元 + 集成（SQLite） | `JobAuditTriggerListenerTests`：`TriggerMisfired` 调 `IJobLogWriter`（Mock）且携带 misfire 四字段；`MonitorLogStore` 映射由 SQLite 集成用例验四列落库 | 恢复日志唯一出口 |
| P0-3 | 单元 + 集成 | `TriggerJobDataFactoryTests`（null 参数沿用 JobDetail、wfContext 透传、ExecutorName 兜底）；既有 Trigger 集成用例 | 触发拼装同源 |
| P1-1 | 单元 + 集成 | 既有 `SchedulingAiToolServiceTests`/`SchedulingAiToolCatalogTests`/`SchedulingAiToolProposalTests` 零 diff 全绿；新增 `SchedulingChangeDifferTests`（新建/无变更/全字段/归一） | 门面拆分等价 |
| P1-2 | 单元 | `JobScheduleProjectorTests`：无触发器/全暂停/ERROR/BLOCKED/COMPLETE/NORMAL 六态 | 投影等价 |
| P1-3 | 单元（参数化） | `SchedulingConfigValidationTests`：节级/任务级非法字段逐条命中错误文案 | 校验等价 |
| P1-4 | 单元 | `JobSchedulerTopologyTests`（配置任务+触发器与重试覆盖、durable 登记、ManageOnly 不建触发器、切片归属，真实 RAMJobStore）；`CustomJobSyncTests`/`JobTopologyReconcileTests` 沿用；`SchedulingAiToolFacadeTests` 新增日志/misfire 查询参数对象与列表筛选用例 | 拓扑与查询参数等价 |
| P1-5 | 单元 | `SchedulingDialectsTests`：5 方言常量 + 别名归一（含 mssql/postgresql/pgsql）+ DataType 映射 | 方言单一来源 |
| P2-* | 单元 + 冒烟 | `SchedulerLocatorTests`（严格/宽松解析、按 JobKey 找持有者、按执行器名路由）；`JobExecutorRegistryScanTests`（扫描与注册表键集一致）；misfire 时间源沿用 P0-2 用例 | 可维护性 |
| P2-1 | 单元（离线）+ 集成（Docker） | `RabbitMqConnectionManagerTests`（未就绪拒绝发布、不可达代理建连失败、失败后停止/释放安全）；既有 `RabbitMqBroadcastTests`（fanout 双实例、容器重启重连；缺 Docker 显式 Skip） | 连接生命周期拆分等价 |

> 说明：所有涉及外部依赖（MySQL/Redis/RabbitMQ）的用例遵守 AGENTS「缺环境必须 `Skip.If(...)` 显式跳过，禁止 `if (!ready) return;` 假绿」。

---

## §8 风险与回滚

| 风险 | 触发点 | 缓解 | 回滚 |
| --- | --- | --- | --- |
| 装配顺序变化导致 HostedService 启动序错乱 | P0-1 | 共享方法内固化顺序注释；用启动冒烟 + `HostCompositionDiTests` | 按批 revert 提交，恢复原双份（短时） |
| `JobLogEntry` 扩展牵动 `IMonitorLogStore` 实现 | P0-2 | 优先零接口变更（在 `SysJobLogWriter` 内映射列）；必要时可选字段 | 回退监听器改写与字段扩展 |
| MergedJobDataMap 语义偏差 | P0-3 | 以 `TriggerByKeyOnSchedulerAsync` 现有行为为黄金样本做等价测试 | 保留旧拼装临时双跑 |
| 门面拆分行为漂移 | P1-1 | 三套 AI 工具测试作护栏；逐协作者小提交 | 逐个 revert 协作者抽取 |
| 服务定位白名单/组合根 DI 契约 | P0-1 / P2-6 | 保持 `GetRequiredKeyedService` 语义与注册顺序；`ServiceProviderInjectionArchitectureTests` 复核 | 保留原调用点 |
| 门禁红（ArchTests 分层/命名/日志） | 全批 | 每批 `./tools/gate.ps1`（Fast）先行；`[LoggerMessage]`、PascalCase、注释规则遵守 | 按门禁信息定点修复 |

**总体回滚策略**：三批独立提交/独立 PR；每批通过门禁后再进入下一批；任一批红则 `git revert` 该批，不影响已合入批次。

---

## §9 验收清单

- [x] P0-1：`SchedulingCoreRegistrations` 落地；共享核心两端一致；单切片可解析 `ISchedulePlanExplainer`/`ISchedulingAiToolFacade`，多切片**不注册**（负向断言绿）。
- [x] P0-2：`JobAuditTriggerListener` 不再依赖 `IFreeSql`/`SysJobLog`；misfire 走 `IJobLogWriter`；`JobLogEntry` 新增可选字段且 misfire 行四列（log_type/reason_code/count/last_time）落库正确。
- [x] P0-3：`TriggerJobDataFactory` + `JobKeyLocator` 落地；两 Scheduler 无重复拼装；等价测试全绿。
- [x] P1-1：`SchedulingAiToolFacade` C 层方法体为纯委派；`SchedulingMutationPrecheck`/`SchedulingChangeDiffer` 就位（`SchedulingQueryFacade` 按 §10.2 不抽）；三套 AI 工具测试零 diff 绿 + `SchedulingChangeDifferTests` 绿。
- [x] P1-2：`JobScheduleProjector` + `TriggerAggregate` 落地；六态单测绿；`ResolveTriggerState` 去嵌套三元。
- [x] P1-3：`SchedulingOptionsValidator` 拆方法；参数化非法输入用例绿。
- [x] P1-4：`JobDefinitionSpec`/`TopologyContext` 落地；`CreateJobDetail`/`ApplyTopologyAsync`/`SyncOnceAsync` 长参数消除；门面内查询参数对象就位；拓扑用例绿（`JobSchedulerTopologyTests` + 既有 `CustomJobSyncTests`）。（v1.4）
- [x] P1-5：`SchedulingDialects` 单一来源；别名归一 + DataType 映射测试绿。
- [x] P2-2/3/4/5/6：Bootstrap 共享查找与挂载、扫描同源、重试尝试对象、时间源统一、`SchedulerLocator` 收敛完成。
- [x] P2-1：`RabbitMqConnectionManager` 承接连接/通道/队列/重连/清理；路由只留消息语义、处理器派发与宿主生命周期；离线冒烟 + 既有 Docker 用例守护。（v1.4）
- [x] 每批 `dotnet build MudAdmin.slnx` 0 error；`./tools/gate.ps1`（Fast）全绿；触发契约面时 `tests/MudAdmin.ContractTests` 零 diff。
- [x] 无对外契约/配置/DB/权限/i18n 变更（§5 复核）。
- [x] 无新增第三方包、无依赖面变化（`InfrastructureBoundaryTests` 绿）。

---

## §10 三方评审结论与方案修订（v1.1）

### 10.1 评审方法与取证复核

以当前工作区（2026-12-18）逐条复跑 §1.3 / §2 / §6 的「文件:行号」取证，并交叉核对宿主组合根、契约、测试与 ArchTests 门禁。结论：**取证整体可信**——抽查 30+ 条，绝大多数完全命中，仅 5 处数字/措辞偏差（已在 v1.1 就地修正）：

| 偏差 | v1.0 | 实测 |
| --- | --- | --- |
| `ISchedulingAiToolFacade` 方法数 | 19 | **17**（契约 38-99；门面上 public 方法亦 17） |
| 生产 `.cs` 文件数 | 43 | **45**（附录「其余 26」应为 28） |
| `SchedulingOptionsValidator` 顺序 `if` | 20+ | **14** |
| CB-3 「8 组 if」 | 8 | 每 Job **约 10 项**检查 |
| AC-2 「构造依赖横跨 Domain/Application/Quartz」 | — | 构造参数均在适配器内，跨层发生在**方法体** |

### 10.2 PM 视角（问题真实性 / 必要性 / 逻辑链 / 最优性）

**问题真实性**：P0 三条全部实证存在——多切片装配确未注册两个端口；`JobAuditTriggerListener` 确以 `IFreeSql.Insert(new SysJobLog{...})` 直写系统表；两个 Scheduler 的 `TriggerAsync` JobDataMap 拼装与 `ResolveJobKeyAsync` 确为两份。方案**不是凭空造需求**。

**严重性校准（重要）**：MM-1 / AC-4 被 v1.0 描述为「合并执行端解析即启动失败」，**与事实不符**：
- `MudAdmin.JobWorker` / `MudAdmin.AiWorker` 使用 `AddMudAdminSchedulingMulti`，其 `AddMediator` 只登记本端模块（JobWorker：Workflow/DocumentLibrary；AiWorker：AiKnowledge.Core），**不含 Monitor 查询处理器**；
- `ISchedulePlanExplainer` / `ISchedulingAiToolFacade` 的唯一消费方是 Api 宿主（`ApiCompositionExtensions` 第 85 行装单切片、第 101 行 `AddMudAdminAiTools()`）。

因此该条是**结构性隐患**（双份装配早晚会漂移；未来若执行端接 AI 会踩空），不是现网故障。仍保留在 P0，因为「消除双份维护」本身收益明确、且项目未发布正是一步到位的窗口。

**业务逻辑链条完整性（缺口）**：本文档是纯后端内部治理，但未显式写出两条关键业务链，导致无法判断改动是否伤及功能：
1. **调度执行主链**：前端调度中心 → Api 控制器 → `IJobScheduler`（管理端 `AggregatingJobScheduler` 跨 `mudadmin`/`QRTZ_` 与镜像 `mudadmin-ai`/`QRTZ_AI_`）→ Quartz → JobWorker/AiWorker → `MudAdminJob` → `sys_job_log`。
2. **misfire 数据消费链**：`JobAuditTriggerListener` 落库 → AI 工具 A7 `GetMisfireRecordsAsync` 与 `JobDiagnosisVo.MisfireCount/MisfireLastAt` 读取。**P0-2 改写入端口时，这条链的字段可用性必须保持**（现载体 `JobLogEntry` 不含这三列，是真实阻塞点）。

**最优性判断**：
- P0-1 原目标（两装配完全同源、含 AI 端口）**不是最优**，应改为 R1。
- P0-2 方向正确且必要（`InfrastructureBoundaryTests` 注释已写明「系统表读写一律走 Persistence 端口」，现状违反该意图），但需明确载体扩展路径（R2）。
- P1-1 拆 3 个协作者**收益有限**：门面已委派 `JobListSnapshotBuilder` 等，主要剩余内聚是「查询编排 / 预检规则 / diff」。建议只做**纯静态的 `SchedulingChangeDiffer`** 与预检抽取，查询编排可留在门面，避免为拆而拆。
- P1-4 参数对象化改动点分散、行为等价靠编译保证，**可降级**到 P2 或合并进相关批次。
- P2 的 `RabbitMqBroadcastRouter` 拆分（GC-2）风险/收益比最差，建议**延后**，优先做 MM-3/MM-4/AC-6 这类去重。

### 10.3 架构师视角（分层 / 冲突 / 合理性）

**分层结论**：
- AC-1 是**真实的架构违规**（不只是「结构连贯性」）：`GlobalUsings.cs` 全局引入 `FreeSql`，使 `Execution` 目录直写 `Domain.System.SysJobLog` 成为可能，绕过了 `IMonitorLogStore`。修复方向正确。
- AC-2 的跨层发生在方法体（`new SysJob.Create` + `mediator.Send` + 运行态访问），属「AI 门面」设计使然，可通过委派改善，但不应为分层而把领域不变量搬出适配器（那会扩大契约面）。
- AC-5 方言散落属实；`QuartzStoreConfigurator` 已示范单一来源，扩展它即可。

**与现有架构的冲突（必须处理）**：
1. **P0-1 与原方案的冲突**：把 `ISchedulePlanExplainer`/`ISchedulingAiToolFacade` 注册进多切片，违背「执行端最小装配 + Mediator 按端白名单 + 未装配端口 Hosting Null 兜底」的既定原则，制造「注册了也跑不动」的服务。→ R1。
2. **验收落点不可行**：`HostCompositionDiTests` 只构建 `AddMudAdminApiComposition`（Api 宿主），**无法**验证合并执行端装配。→ R4。
3. **服务定位白名单**：AC-7 若要新增 `SchedulerLocator` 并集中 `GetRequiredKeyedService<ISchedulerFactory>`，必须同步更新 `ServiceProviderInjectionArchitectureTests` 的白名单条目，否则门禁红。
4. **时间源**：AC-3 建议一并并入 P0-2（`JobAuditTriggerListener` 本来就要改），成本最低。

**契约与依赖面**：D1/D7 合理。`JobLogEntry` 增**可选位置参数**属源码/二进制兼容，且 `MudAdmin.ContractTests` 未引用该类型（已核），不会破坏契约基线；但需在文档标注「非签名变更」。

### 10.4 高级程序员视角（重复 / 冗余）

**重复确认**：
- MM-2 部分**已经收敛**——`AggregatingJobScheduler.TriggerByKeyAsync` 已复用 `QuartzJobScheduler.TriggerByKeyOnSchedulerAsync`。真正未收敛的只有 `TriggerAsync` 的 JobDataMap 拼装与两处 `ResolveJobKeyAsync`。方案应只抽这部分，不要重写已收敛逻辑。
- MM-4 的两处反射扫描**目的不同**（`JobExecutorRegistry` 建全局表 + 冲突校验；`ScanExecutorNames` 只为切片圈定归属名）。「复用扫描结果」可行（前者先构建，后者读 `registry.All.Keys`），但会改变 `CustomJobSyncService`/`ProfileSchedulerBootstrap` 的入参形态，需评估调用点。
- AC-6 探测逻辑重复属实，但两处一个返回 `(scheduler, name)` 元组、一个返回 `scheduler`，收敛时要保留各自语义。

**冗余/膨胀风险**：
- P1-1 若把查询编排也拆出去，会新增 3 个类型却几乎不减少总行数，**净收益为负**；建议设门槛：只在「该方法可被独立单测覆盖」时才抽。
- D4 计划引入 4 个 record（`JobDefinitionSpec`/`JobTriggerDescriptor`/`TriggerAggregate`/`ProviderDialect`），其中 `ProviderDialect` 与 P1-5 的 `SchedulingDialects` 职责重叠，**合并为一个**即可。
- 新增类型默认 `internal` 是对的；但要注意 `InternalsVisibleTo` 已含 `MudAdmin.UnitTests`，新类型的单测可直接写。

### 10.5 测试方案核查

§7 矩阵方向正确，但存在落点偏差与缺口：

| 条目 | 结论 |
| --- | --- |
| P0-1 用 `HostCompositionDiTests` | **不可行**（只构建 Api 组合根）→ 改为新增 `SchedulingCompositionTests`（R4） |
| P0-2 只提单元测试 | **不足**：misfire 四列是否真落库只能由集成测试证明，需补 SQLite 用例 |
| P1-2 六态单测 | 可行（纯函数投影） |
| P1-3 「`SchedulingOptionsValidatorTests`」 | 类名错误，实际为 `SchedulingConfigValidationTests`，需改名或指向既有类 |
| P1-5 7 provider 归一 | 可行 |
| 回归基线 | 缺：应写明以哪些既有测试为「行为等价护栏」（触发/暂停/广播/拓扑/自定义任务收敛） |
| 假绿风险 | 已有 `Skip.If(...)` 约定，沿用 |

### 10.6 修订清单（v1.1 对 v1.0 的实质修改）

| 编号 | 修订 | 影响条目 |
| --- | --- | --- |
| R1 | P0-1 目标由「两装配同源（含 AI 端口）」改为「**共享核心语义 + 管理端专属端口分离**」；多切片**不**注册 `ISchedulePlanExplainer`/`ISchedulingAiToolFacade`，心跳按宿主角色保留差异 | §0.1-1、AC-4、§6 P0-1、§7、§9 |
| R2 | P0-2 明确载体路径：`JobLogEntry` 末尾追加 4 个可选字段（`LogType`/`MisfireReasonCode`/`MisfireCount`/`LastMisfireTime`），`MonitorLogStore` 映射，接口签名不变 | §5、§6 P0-2、§9 |
| R3 | 修正 5 处取证数字与措辞（见 §10.1 表） | §1.3、§2 各表、§5、附录 A |
| R4 | P0-1 验收断言改为新增 `SchedulingCompositionTests`（含负向断言），不再依赖 `HostCompositionDiTests` | §6 P0-1、§7、§9 |
| R5 | MM-1/AC-4 严重性由「启动失败」降为「装配边界隐患」，仍留 P0 | §0.1、AC-4 |
| R6 | 实施时必须验证两条业务链不被破坏：调度执行主链、misfire 数据消费链（A7/诊断读取） | §6 P0-2、§7 |

> 未发布、无兼容负担的前提下，本方案按上述修订**分三批实施**；第一批（P0）为必做，第二、三批按投入产出可裁剪（见 §10.2 最优性判断）。

### 10.7 实施复核与落地结论（v1.2）

**实施范围**：P0 全批 + P1-1（最小集）/ P1-2 / P1-3 / P1-5；P1-4 按 §10.2 降级未实施；P2 未启动。四视角复核结论如下。

**PM 视角**：P0 三条问题在代码中实证存在且已修复——执行端不再出现「注册了也跑不动」的端口；misfire 落痕回归唯一日志出口，A7 `GetMisfireRecordsAsync` 与诊断读取的字段链路（log_type/reason_code/count/last_time）经 SQLite 集成用例验证可用；触发拼装双份消除。两条业务链（调度执行主链、misfire 数据消费链）未被破坏。方案未产生新业务能力，无逻辑链缺口。

**架构师视角**：改动全部落在适配器内部，`Api.Contracts` 仅 `JobLogEntry` 追加可选字段（二进制/源码兼容）；分层门禁 `InfrastructureBoundaryTests` 绿，未触碰服务定位白名单与 DI 注册顺序；新增共享注册 `SchedulingCoreRegistrations` 消除了两套装配漂移，管理端专属端口边界以注释固化。P1-1 的两个协作者因被公共门面构造注入声明为 `public`（`CS0051` 约束），其余新增类型均 `internal`。

**高级程序员视角**：重复点已收敛——`TriggerJobDataFactory`/`JobKeyLocator` 取代两处私有拼装与解析；`JobScheduleProjector`/`TriggerAggregate` 取代 9 个散变量循环；`SchedulingDialects` 收拢三处方言 switch；`SchedulingOptionsValidator` 的错误拼接集中 helper。未发现为新拆分而新增的冗余类型：查询编排经评估后留在门面（不抽 `SchedulingQueryFacade`）。

**测试与门禁**：新增/扩展单测——`SchedulingCompositionTests`、`JobAuditTriggerListenerTests`（misfire 结构化字段 + 端口异常不影响补偿）、`TriggerJobDataAndLocatorTests`、`JobScheduleProjectorTests`（六态）、`SchedulingConfigValidationTests`（参数化）、`SchedulingDialectsTests`、`SchedulingChangeDifferTests`；misfire 四列落库由 SQLite 集成用例守护。最终门禁：`dotnet build MudAdmin.slnx` **0 warning / 0 error**；`./tools/gate.ps1`（Fast）**全绿**（ArchTests 292、ContractTests 176、AiKnowledge 679(+3 skip)、Demo 28、DocumentLibrary 132、Workflow 1051、UnitTests 2684(+2 skip)、IntegrationTests(Fast) 595(+1 skip)）。

**遗留**：P1-4（`JobDefinitionSpec`/`TopologyContext`）未实施（§10.2 降级；已于 v1.4 完成，见 §10.9）；P2 去重类条目已于 v1.3 完成，详见 §10.8。

### 10.8 P2 批次落地结论（v1.3）

**范围**：P2-2/3/4/5/6 全部落地；P2-1 按 §10.2「风险/收益比最差」建议延后（`RabbitMqBroadcastRouter` 仍是单类多职责，若后续拆分需引入 `RabbitMqConnectionManager` 并补连接/重连冒烟）。P2-1 已于 v1.4 完成，见 §10.9。

**落地要点**
- **P2-2（MM-3）**：`JobSchedulerBootstrap` 新增 internal static `LookupSchedulerAsync` 与 `AttachMisfireAuditListener`，`ProfileSchedulerBootstrap` 的「查找 + 挂 misfire 监听」不再各写一遍（`ApplyTopologyAsync` 自 P1 前已共享）。
- **P2-3（MM-4）**：反射判定统一到 `JobExecutorRegistry.EnumerateExecutorTypes`；新增 internal static `ScanExecutorNames`，切片圈定归属直接复用，注册表构造与扫描不再两份口径。
- **P2-4（CB-4）**：`QuartzSchemaInitializer` 新增私有 `TableInitializationAttempt`，单次尝试的结果（表是否存在 / 本次错误）集中返回；重试循环只处理「成功 / 可重试错误 / 不可重试（脚本未报错却缺表）」三态，保留原有立即失败语义。
- **P2-5（AC-3）**：`JobLogCleanJob` 构造注入 `TimeProvider`；监听器时间源已在 P0-2 同源化，同目录清理 Job 不再有 `DateTime.UtcNow`。
- **P2-6（AC-6/AC-7）**：新增 [SchedulerLocator.cs](D:/Repos/MudAdminNet/backend/framework/MudAdmin.Platform.Scheduling/Management/SchedulerLocator.cs)，集中键控工厂解析与「按执行器名 / 按 JobKey」探测；`AggregatingJobScheduler` 与 `MultiBroadcastSubscriptionService` 改用同一实现，各自保留原有未找到时的报错/日志语义。服务定位白名单同步新增 `SchedulerLocator` 条目（ArchTests 绿）。

**测试与门禁**：新增 `SchedulerLocatorTests`（严格/宽松解析、持有者、忽略大小写路由，真实 RAMJobStore 双切片）与 `JobExecutorRegistryScanTests`（扫描结果与注册表键集一致）；`JobLogQueryTests` 随构造签名更新。最终门禁：`dotnet build MudAdmin.slnx` **0 warning / 0 error**；`./tools/gate.ps1`（Fast）**全绿**（ArchTests 292、ContractTests 176、AiKnowledge 679(+3 skip)、Demo 28、DocumentLibrary 132、Workflow 1051、UnitTests 2690(+2 skip)、IntegrationTests(Fast) 595(+1 skip)）。

**四视角复核**：PM——P2 不改变业务行为，无逻辑链变更；架构师——新增类型均在适配器内部，服务定位从两处收敛为一处且白名单留痕；高级程序员——重复扫描/查找/探测消除，无冗余新类；测试——每项去重均有对应用例守护，等价性由既有套件 + 新增用例共同保证。

---

### 10.9 收尾批次落地结论（v1.4）

**范围**：P1-4（参数对象化，NA-1~NA-4）+ P2-1（拆 `RabbitMqBroadcastRouter`，GC-2）。两者均为此前降级/延后条目，本次一并收尾。

**落地要点**
- **P1-4 / NA-1~NA-3**：新增 [JobDefinitionSpec.cs](D:/Repos/MudAdminNet/backend/framework/MudAdmin.Platform.Scheduling/Hosting/JobDefinitionSpec.cs)（internal record，承载 descriptor/key/展示名/描述/参数/重试覆盖/持久化 wfContext，展示名 `required` 不得漏传）与 [TopologyContext.cs](D:/Repos/MudAdminNet/backend/framework/MudAdmin.Platform.Scheduling/Hosting/TopologyContext.cs)（承载 scheduler/registry/scheduling/cronZone/logger/归属范围）。`JobTopology.CreateJobDetail` 改收规格；`JobSchedulerBootstrap.ApplyTopologyAsync` 与 `CustomJobTopology.SyncOnceAsync` 改上下文入参，`manageOnly` 由 `Scheduling.ManageOnly` 派生（两处调用点原本即传该值）。`CustomJobSyncService` 构造新增本切片 `SchedulingOptions`（单/多切片装配均传入各自配置）。
- **P1-4 / NA-4**：契约接口签名冻结（D1），实现内新增私有 `JobLogQuerySpec`（分页兜底与页大小上限收敛到 `ToQuery`，列表与 misfire 两入口共用，`group=null` 槽位固定）与 `JobListFilter`（五个筛选条件的纯判据）；`SchedulingAiToolFacade` 由 510 行降至 259 行。
- **`JobTriggerDescriptor` 不实施**：`BuildTrigger` 仅 6 参、生产调用点 3 处，且 Cron/间隔二选一分支已显式；对象化收益不足以抵消新增类型与映射成本（高级程序员视角复核）。
- **P2-1 / GC-2**：新增 [RabbitMqConnectionManager.cs](D:/Repos/MudAdminNet/backend/framework/MudAdmin.Platform.Scheduling/Broadcast/RabbitMqConnectionManager.cs)（public sealed：连接/双通道/fanout 独占队列声明/消费者/自研重连/清理的唯一所有者，经 `AttachMessageHandler` 暴露收到消息）；`RabbitMqBroadcastRouter` 只保留反序列化与串行派发、订阅生命周期、`IHostedService` 与 `IsConnected` 转发（321 → 73 行）。首次连接仍阻塞启动、停止仍清空订阅、未就绪发布仍抛同一异常文案；`RabbitMqHealthCheck` 依赖不变。装配改为先注册管理器单例再解析路由，直接构造路由的用例同步更新。

**测试与门禁**：新增 `RabbitMqConnectionManagerTests`（离线：未连接拒绝发布、不可达代理建连失败、失败后停止/释放安全）、`JobSchedulerTopologyTests`（配置任务+触发器与重试覆盖、durable 登记、ManageOnly 不建触发器、切片归属），扩展 `SchedulingAiToolFacadeTests`（日志分页参数、misfire 槽位、列表筛选）；`CustomJobSyncTests`/`CustomJobSyncServiceTests` 随签名更新。最终门禁：`dotnet build MudAdmin.slnx` **0 warning / 0 error**；`./tools/gate.ps1`（Fast）**全绿**（ArchTests 292、ContractTests 176、AiKnowledge 679(+3 skip)、Demo 28、DocumentLibrary 132、Workflow 1051、UnitTests 2700(+2 skip)、IntegrationTests(Fast) 595(+1 skip)）。

**四视角复核**：PM——两条均为结构治理，不改业务行为与业务链；架构师——连接生命周期与拓扑上下文各自单点化，新增类型除被公共类构造注入者外均 internal；高级程序员——无重复实现，`JobTriggerDescriptor` 显式不做以避免冗余类型；测试——离线冒烟覆盖无 Docker 环境，Docker 缺失时既有 RabbitMQ 用例显式 Skip（非假绿）。

---

## 附录 A：生产源文件规模清单（排除 bin/obj）

> 本表为 v1.0 审查时点快照；v1.2/v1.3 新增文件（`Management/TriggerAggregate.cs`、`Management/JobScheduleProjector.cs`、`Management/TriggerJobDataFactory.cs`、`Management/JobKeyLocator.cs`、`Management/SchedulerLocator.cs`、`Composition/SchedulingCoreRegistrations.cs`、`Persistence/SchedulingDialects.cs`、`Ai/SchedulingMutationPrecheck.cs`、`Ai/SchedulingChangeDiffer.cs`）与 v1.4 新增文件（`Hosting/JobDefinitionSpec.cs`、`Hosting/TopologyContext.cs`、`Broadcast/RabbitMqConnectionManager.cs`）未列入；v1.4 后的关键规模变化见 §10.9。

| 文件 | 行数 | 关注 |
| --- | ---: | --- |
| `Ai/SchedulingAiToolFacade.cs` | 510 | GC-1/GC-5/NA-4/AC-2 |
| `Broadcast/RabbitMqBroadcastRouter.cs` | 321 | GC-2 |
| `Management/QuartzJobScheduler.cs` | 277 | GC-3/CB-1/CB-2/NA-5/MM-2 |
| `Composition/MultiSchedulerExtensions.cs` | 224 | MM-1/AC-4/MM-4/AC-7 |
| `Management/AggregatingJobScheduler.cs` | 193 | MM-2/AC-6/AC-7 |
| `Hosting/JobTopology.cs` | 169 | NA-1 |
| `Hosting/JobSchedulerBootstrap.cs` | 166 | NA-2/MM-3 |
| `Persistence/QuartzSchemaInitializer.cs` | 162 | CB-4/AC-5 |
| `Hosting/CustomJobTopology.cs` | 149 | NA-3 |
| `Composition/SchedulingExtensions.cs` | 140 | MM-1 |
| `Persistence/QuartzScripts.cs` | 137 | AC-5 |
| `Instances/RedisInstanceRegistry.cs` | 129 | 正例 |
| `Execution/JobAuditTriggerListener.cs` | 125 | AC-1/AC-3 |
| `Composition/SchedulingOptionsValidator.cs` | 123 | GC-4/CB-3 |
| `Hosting/CustomJobSyncService.cs` | 116 | 正例 |
| `Execution/SchedulePlanExplainer.cs` | 116 | CB-5 |
| 其余 28 个文件 | ≤ 82 | — |

## 附录 B：术语

- **切片（slice）**：合并执行端中一套独立具名调度器（`JobSchedulerRuntime`），如 JobWorker(`mudadmin`/`QRTZ_`) 与 AiWorker(`mudadmin-ai`/`QRTZ_AI_`)。
- **单切片装配**：`SchedulingExtensions.AddMudAdminScheduling`；**多切片装配**：`MultiSchedulerExtensions.AddMudAdminSchedulingMulti`。
- **日志唯一出口**：`IJobLogWriter`（实现 `SysJobLogWriter` → `IMonitorLogStore`）。
- **门面（Facade）**：仅一行委派给协作者的薄实现（参照 `WorkflowEngine`）。