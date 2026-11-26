# 定时任务（Quartz 调度中心）缺陷修复与能力完善方案

| 项       | 内容                                                                                                                                                                                                                                                                                                                                                                                                                                                                              |
| -------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 文档角色 | 定时任务链路的缺陷修复、运行语义收敛与前后端能力补齐方案（多视角评审结论 + 代码级修复设计 + 已实施结果 + 测试/验收证据）                                                                                                                                                                                                                                                                                                                                                          |
| 版本     | **v1.2（遗留项闭环）**                                                                                                                                                                                                                                                                                                                                                                                                                                                            |
| 状态     | 13 项缺陷全部关闭；后端全部门禁通过；前端 lint / typecheck / 单测全绿；SQLite + 本地 Redis 双宿主 E2E 已执行通过（§7.4）                                                                                                                                                                                                                                                                                                                                                            |
| 修订时间 | 2026-11-25                                                                                                                                                                                                                                                                                                                                                                                                                                                                        |
| 适用代码 | `backend/framework/MudAdmin.Platform/Scheduling/**`、`backend/framework/MudAdmin.Infrastructure.Abstractions/Scheduling/**`、`backend/framework/MudAdmin.Api.Contracts/Scheduling/**`、`backend/hosts/MudAdmin.Api/Controllers/Monitor/Job*.cs`、`backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/Monitor/**`、`frontend/admin/src/views/monitor/scheduler/**`、`frontend/admin/src/api/monitor/**`                                                                     |
| 上游依据 | 2026-11-25 定时任务功能只读审查结论（链路完整性、功能缺陷、前后端能力对齐、单元测试覆盖）                                                                                                                                                                                                                                                                                                                                                                                          |
| 硬约束   | 项目未发布：允许破坏式接口调整，不保留旧字段兼容层；分层与依赖方向由 ArchTests 强制；注释/日志/用户文案用中文；时间基准 UTC；`Scheduling:Jobs` 为动态节，新增任务内字段不新增配置键；不引入新依赖、不引入 E2E 框架                                                                                                                                                                                                                                                                  |

---

## 0. 结论

### 0.1 一句话结论

调度主链路（执行器注册、Cron/固定间隔触发、手动触发、暂停恢复、执行历史、概览、在线实例）**原本已闭环可用**，但存在 **2 个 P0 级运行缺陷**与 **7 个 P1/P2 级语义缺陷**：管理端宿主会实际参与调度执行；持久化 JobStore 下执行端重启会因触发器重复而启动失败；管理端会覆盖执行端的任务定义；手动触发会抹掉任务参数/上下文；重试策略四层来源互相打架；misfire 留痕污染统计；前端缺少带参数触发入口。

**本次已全部修复**（P0/P1/P2/P3 共 13 项），并补齐了双宿主、重启幂等、计划对账、参数继承、统计口径与配置校验的自动化回归。评审结论：问题真实存在，方案必要且可行，未发现与现有架构冲突，也未产生重复实现。

### 0.2 缺陷分级与关闭情况

| 级别 | 数量 | 含义                                                               | 状态     |
| ---- | ---- | ------------------------------------------------------------------ | -------- |
| P0   | 2    | 会导致重复执行、执行端无法启动或管理端越权执行，必须最先修         | 已关闭   |
| P1   | 3    | 会导致任务按错误参数执行、配置不生效或重试策略不可控，功能可信度问题 | 已关闭   |
| P2   | 4    | 会留下幽灵触发器、污染统计口径或造成前后端能力不对齐               | 已关闭   |
| P3   | 4    | 可运维性、体验与测试覆盖问题，放在最后一阶段                       | 已关闭   |

### 0.3 本方案不改变的不变量

- 任务仍由代码定义（`[JobExecutor]` + `MudAdminJob`），不引入运行期动态作业 CRUD。
- 管理端仍按执行器名寻址（`JobKey.Name = 执行器名`），`Scheduling:Jobs[].Name` 只做显示别名。
- 权限码不新增、不改名：`monitor:job:list/trigger/pause/resume`、`monitor:jobLog:list/export/remove`。
- 调度数据仍在 QRTZ_* 表，`sys_job_log` 仍是执行历史唯一事实源。
- `Deployment:Profile` 的形态校验、SQLite 强制单机、`ManageOnly` 不建业务触发器的既有约束继续保留。

### 0.4 多视角评审结论

| 视角           | 评审结论                                                                                                                                                                                                                                                       |
| -------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 产品/运维      | 问题全部可复现（重启炸、Api 抢执行、触发丢参数、misfire 被算失败）。方案必要：这些缺陷直接影响“能不能上生产”。业务链完整：任务定义 → 计划注册 → 触发 → 执行 → 留痕 → 概览/日志闭环。基于 Quartz 原生原语收敛，未引入更重的调度抽象，是当前能力下的最优解。 |
| 系统架构师     | 双宿主职责通过“调度器状态 + 拓扑写入所有权”落到进程模型，避免仅靠约定；管理面写操作与执行分离的语义清晰；变更只涉及契约追加字段、单列新增、单索引，不新增模块/表/权限/配置节；与分层和依赖方向一致（ArchTests 75/75 通过）。                                   |
| 高级程序员     | 无重复造轮子：幂等入队复用 `ScheduleTrigger(Keep/Replace)`，暂停恢复复用 Quartz 触发器状态，统计复用既有概览 SQL。唯一重复源是重试默认值散落四处，本次收敛到 `JobRetryDefaults`，控制器不再二次推断。未产生冗余服务/包装层。                                   |
| QA             | 原测试只覆盖“能启动”，缺口明确。本次新增 SQLite 双宿主拓扑测试、重启幂等/不重排/对账、配置校验器、重试解析、misfire 统计与日志类型筛选，均纳入门禁并通过。                                                                                                   |

---

## 1. 多视角评审（v1.0 结论，均已复现）

### 1.1 产品/运维视角

| 结论               | 说明                                                                                                                                            |
| ------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------- |
| 调度中心可日常使用 | 列表、触发、暂停/恢复、执行历史、概览、实例页均已存在；核心路径不是“半成品”。                                                                  |
| 但“管理端只读”不可信 | 生产/开发默认 `ManageOnly=true`，运维以为 Api 只做管理，实际 Api 的 Quartz 调度器随宿主启动，在共享 AdoJobStore 集群中可能抢到触发器并执行任务。 |
| 重启是运维高频动作 | 执行端一旦使用持久化 JobStore，第二次启动就会因 `ScheduleJob` 重复键失败。                                                                       |
| 参数化触发是刚需   | DAG 账单链、分片任务依赖 `jobParams`/`wfContext`；前端只能按名字触发，等于把后端能力锁在接口层。                                                |
| 统计口径要可信     | misfire 留痕记为失败，直接抬高失败率与失败 Top5。                                                                                                |

### 1.2 系统架构师视角

| 结论                           | 说明                                                                                                                                                        |
| ------------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 双宿主职责要落到进程状态       | 管理端应是“只读写共享 JobStore 的调度客户端”，而非已启动的调度器。Quartz 4.7.3 的 `AutoStart=false` 正好提供“构建并绑定、但不启动”的 `Created` 状态。        |
| 拓扑写入必须有唯一所有者       | 多宿主对同一 JobKey 执行 `AddJob(Replace=true)` 是最后写入者获胜；Api 的 `Jobs: []` 会以空参数/默认重试覆盖 Worker 的定义。                                  |
| 期望态必须可收敛               | 启动逻辑只增不减：配置删除/改别名后旧触发器仍继续触发，需要幂等对账。                                                                                        |
| 管理面写操作要区分“提交”与“执行” | Api 的 `TriggerJob` 只把一次性触发器写入共享 Store；真正执行者是 Worker，接口与前端文案必须体现时序。                                                        |
| 重试策略要有单一事实源         | 注册表默认、配置覆盖、JobDataMap、`MudAdminJob` 兜底四层各自为政，且 `0` 被当成“未配置”。                                                                   |
| 数据契约变更面可控             | 仅新增 `sys_job_log.log_type` 与少量 VO 字段；不新增表、权限、菜单种子。QRTZ 表结构不变。                                                                   |

### 1.3 高级程序员视角（Quartz 4.7.3 语义核对）

| 结论                     | 说明                                                                                                                                                                                                 |
| ------------------------ | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `ScheduleJob` 默认不替换 | `ScheduleJobOptions.Replace` 默认 `false`；同键触发器已存在时抛 `ObjectAlreadyExistsException`。原启动逻辑只对 `AddJob` 用了 `Replace=true`。                                                        |
| Quartz 4 已提供幂等原语  | `IScheduler.ScheduleTrigger(trigger, TriggerConflict, ct)` 支持 `Keep`（幂等入队）与 `Replace`（原子替换），冲突判定在 Store 锁内完成。                                                               |
| “不启动”不等于“不可管理” | `AutoStart=false` 时调度器处于 `Created`，仍可 `AddJob`/`GetJobDetail`/`TriggerJob`/`PauseJob`/`ResumeJob`；且“Shutdown is unaffected”。                                                             |
| 手动触发器是特殊触发器   | `TriggerJob` 生成 `MT_` 前缀、默认组、带 `SchedulerConstants.ManualTrigger` 标记的一次性触发器；不应参与“已调度/暂停/下次触发”投影。                                                                 |
| 触发器数据是覆盖而非合并 | `TriggerJob(jobKey, data)` 的 `JobDataMap` 覆盖 `JobDetail.JobDataMap`；写空串等于“显式清空”。原实现每次手动触发都写空参数，必然覆盖配置。                                                             |
| 暂停状态可跨替换保留     | 替换前读取 `GetTriggerState` / `IsJobGroupPaused`，替换后按需 `PauseTrigger`。                                                                                                                       |
| 启动期异常会阻断宿主     | `IHostedService.StartAsync` 抛异常会导致宿主启动失败，必须显式处理“已存在”。                                                                                                                         |

### 1.4 QA 视角

| 结论                   | 说明                                                                                                        |
| ---------------------- | ----------------------------------------------------------------------------------------------------------- |
| 现有测试覆盖“能启动”   | `SchedulingSmokeTests` 覆盖 RAM 启动/注册/管理端不建触发器；`SchedulingSqliteStoreTests` 覆盖 SQLite 单次启动。 |
| 缺少“再启动”与“双宿主” | 没有“同一持久化库启动两次”“Api 保持 Created、Api 触发 Worker 执行且只执行一次”的用例。                       |
| 缺少“数据继承/统计”    | 没有验证手动触发不写空参数、重试覆盖、显式 0、misfire 排除。                                                |
| 缺少前端行为测试       | 调度页面没有组件/纯函数测试。                                                                               |

---

## 2. 目标运行模型

### 2.1 宿主职责

| 宿主                 | ManageOnly | JobStore    | 调度器状态 | 写 JobDetail/触发器  | 执行任务 | 管理写操作                         |
| -------------------- | ---------- | ----------- | ---------- | -------------------- | -------- | ---------------------------------- |
| `MudAdmin.Api`       | true       | AdoJobStore | `Created`  | 否（只读共享 Store） | 否       | 通过共享 Store 写入一次性触发/暂停 |
| `MudAdmin.Api`       | true       | RAMJobStore | `Created`  | 是（仅本进程展示）   | 否       | 拒绝（`Manageable=false`）         |
| `MudAdmin.JobWorker` | false      | AdoJobStore | `Running`  | 是（唯一拓扑所有者） | 是       | 本进程直接操作                     |
| `MudAdmin.JobWorker` | false      | RAMJobStore | `Running`  | 是                   | 是       | 本进程直接操作                     |

### 2.2 写入与执行规则

1. **拓扑写入所有权**：`writeTopology = !ManageOnly || !UseAdoStore`；不满足时引导服务**整体跳过写入**（不是逐项跳过），共享 Store 只由执行端写。
2. **触发器创建幂等**：不存在 → `Keep` 入队；计划等价 → 完全 no-op（不重置 `NextFireTime`）；计划变更 → `Replace` 并恢复暂停态。
3. **手动触发只叠加显式数据**：`jobParams`/`wfContext` 为 `null` 时不写；空字符串表示显式清空。重试参数不再由手动触发写入。
4. **执行历史分型**：`sys_job_log.log_type` 区分 `execution`/`misfire`；概览只统计 `execution`。
5. **对账范围**：只清理本系统命名约定内的计划触发器（`{Name}-trigger`，同 Job 组）；不删除 `MT_` 一次性触发器，不自动删除 JobDetail。
6. **多实例安全**：同一期望计划在多个 Worker 上重复收敛必须幂等；冲突判定交给 Quartz Store 锁。

---

## 3. 缺陷与处置总表（全部已关闭）

| 编号 | 级别 | 缺陷                                                                                       | 原证据（修复前）                                                                                                              | 处置（as-built）                                                                                       | 状态 |
| ---- | ---- | ------------------------------------------------------------------------------------------ | ----------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------ | ---- |
| S-01 | P0   | ManageOnly 的 Api 仍启动 Quartz 调度器并加入共享 Store/集群，可能抢到触发器执行              | `SchedulingExtensions.cs` 原 HostedService 配置                                                                               | `AutoStart = !options.ManageOnly`；`WaitForJobsToComplete = true`；测试锁定 `Created` 且不执行          | 已修复 |
| S-02 | P0   | AdoJobStore 下执行端重启时同键触发器抛 `ObjectAlreadyExistsException`，宿主启动失败         | `JobSchedulerBootstrap.cs` 原 `ScheduleJob` 调用                                                                              | `GetTrigger` + `ScheduleTrigger(Keep/Replace)`；计划等价 no-op；重启三次测试                           | 已修复 |
| S-03 | P1   | ManageOnly Api 仍 `AddJob(Replace=true)`，用空参数/默认重试覆盖 Worker 任务定义             | `JobSchedulerBootstrap.cs` 原两个循环                                                                                         | `writeTopology=false` 时启动即 return；管理端只读共享 Store；双宿主测试                                | 已修复 |
| S-04 | P1   | 手动触发无条件写入空 `jobParams`/`wfContext` 与注册表重试值，覆盖任务配置和 DAG 上下文      | `QuartzJobScheduler.TriggerAsync` 原实现                                                                                      | 只写显式非 null 键；重试键不再由触发写入                                                               | 已修复 |
| S-05 | P1   | 重试策略不可按任务配置；显式 0 被当“未配置”；执行期兜底 0 而清单展示 3                      | `JobExecutorAttribute`/`SchedulingOptions`/`MudAdminJob`/`JobController`                                                      | 优先级 `配置 > 特性 > 3/5`；特性 `-1` 哨兵；显式 0 有效；JobDetail 落实际值；列表/导出/详情一致          | 已修复 |
| S-06 | P2   | 启动只增不减：配置删除/改别名、执行器删除后旧触发器仍在触发                                 | `JobSchedulerBootstrap` 原无删除路径                                                                                          | `ReconcileTriggersAsync` 只删 `{Name}-trigger`（同组、非期望）；保留 JobDetail 与 `MT_`                 | 已修复 |
| S-07 | P2   | misfire 落痕 `status=1` 混入执行统计，抬高失败次数/失败率/失败 Top5                        | `JobAuditTriggerListener`/`JobOverviewQueryHandler`                                                                           | 新增 `log_type`；概览 `COALESCE(log_type,'execution')='execution'`；列表可筛选/标识                    | 已修复 |
| S-08 | P2   | `GetJobsAsync` 把 `MT_` 一次性触发器当计划触发器，污染“已调度/暂停/下次触发”投影            | `QuartzJobScheduler.GetJobsAsync` 原实现                                                                                      | 过滤 `ManualTrigger`/`MT_`；暂停态按计划触发器与分组暂停判定                                           | 已修复 |
| S-09 | P2   | 列表/导出/详情不暴露生效参数与实际重试值                                                   | `JobManagementDtos`/`JobController`/`job-detail-drawer.vue`                                                                   | `JobScheduleItem`/`JobInfoVo` 追加 `JobParams`、实际重试、`Registered`；导出/详情展示                  | 已修复 |
| S-10 | P2   | 前端手动触发只能传 `name`，DAG/分片任务无法从 UI 触发                                      | `job-table.vue`/`job/model.d.ts`                                                                                              | 新增 `trigger-job-modal.vue`：参数/上下文、“覆盖本次参数”开关、JSON 校验、提交队列文案                 | 已修复 |
| S-11 | P3   | 启动期无 `SchedulingOptions` 校验：非法 Cron/重复执行器/负重试在引导阶段才以晦涩异常暴露     | 原无 `IValidateOptions<SchedulingOptions>`                                                                                     | 新增 `SchedulingOptionsValidator` + `ValidateOnStart`；中文错误含路径                                  | 已修复 |
| S-12 | P3   | 前端体验不一致：无执行时隐藏“即将触发”；日志详情显示原始 ISO；触发无确认                    | `overview-panel.vue`/`job-log-detail-drawer.vue`/`job-table.vue`                                                              | 概览双卡独立空态；`formatDateTime`；分组操作 Popconfirm；触发弹窗                                      | 已修复 |
| S-13 | P3   | 测试缺口：无重启幂等、双宿主、参数继承、misfire 统计、校验器、前端行为                      | 原有仅“单次启动”冒烟                                                                                                          | 新增拓扑测试 4 项、校验器/重试测试、统计与日志类型测试；全部门禁通过                                   | 已修复 |

### 3.1 已审查、确认无需改动

| 项                               | 结论                                                                                  |
| -------------------------------- | ------------------------------------------------------------------------------------- |
| `sys_job_log` 现有 `status` 语义 | 保持 `0=成功/1=失败`，不引入第三态；misfire 通过 `log_type` 区分                       |
| `JobLogCleanJob` 保留期清理      | 按 `start_time` 清理，天然覆盖两类日志                                                 |
| 概览允许窗口 `[1,24,168]`        | 产品既定口径，非缺陷                                                                  |
| SQLite 强制非集群                | Quartz SQLite 全局写锁的硬限制，保持                                                   |
| ManageOnly 不订阅广播            | 职责正确，保持                                                                        |
| `IJobScheduler.Manageable`       | 语义仍成立（共享 AdoStore 或本进程执行端），不因 `AutoStart=false` 改变                |
| `JobInfoExportVo` 当前列顺序     | 新增列向后追加，不重排既有列                                                          |
| `GetJobsAsync` 名称优先解析      | 执行器名唯一性由注册表保证，保留                                                      |

---

## 4. 关键架构决策（ADR）

| 编号   | 决策                                                                     | 理由                                                                                                     | 代价/约束                                                     |
| ------ | ------------------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------- |
| ADR-01 | 管理端调度器 `AutoStart=false`，保持 `Created`                           | 管理端不应成为调度参与者；“不启动”是可管理、可读写的明确状态                                             | 拓扑测试锁定状态；健康检查不能把 `Created` 误判为故障         |
| ADR-02 | 共享 AdoJobStore 的拓扑写入只归执行端                                    | 消除最后写入者覆盖；`jobParams`/`wfContext` 属于执行配置，不应被管理端空配置冲刷                         | Worker 未启动时 Api 列表为空，前端以“未注册/空列表”提示       |
| ADR-03 | 用 `TriggerConflict.Keep/Replace` + 计划等价判定做幂等                    | Store 锁内原子判定，支持多 Worker 并发启动；等价时不动避免 `NextFireTime` 被重启顺延                      | 需要 Cron/间隔/misfire 策略比较（已实现 `SameSchedule`）       |
| ADR-04 | 手动触发只叠显式数据，重试参数不在触发时下发                             | 符合 `MergedJobDataMap` overlay 语义；一次触发不应改变任务定义                                           | 单次覆盖重试需新增显式请求字段，不复用空值                    |
| ADR-05 | 重试优先级：`Scheduling:Jobs` > `[JobExecutor]` > `JobRetryDefaults(3/5)`；显式 0 有效 | 单一事实源，配置可覆盖代码默认；0 是合法业务值                                                           | 需同步清单、导出、JobDetail 三处展示                          |
| ADR-06 | misfire 是审计证据，不是执行失败                                         | 统计口径应回答“任务执行得怎么样”，而不是“调度器补偿了几次”                                               | 列表仍保留该行；历史 NULL 按 `execution` 处理                 |
| ADR-07 | 对账只清理本系统命名约定内的计划触发器，不自动删 JobDetail/`MT_`         | 收敛幽灵触发器，同时避免误删一次性触发和排查证据                                                         | 已删除执行器的 JobDetail 仍会在列表出现，用 `Registered=false` |
| ADR-08 | 不迁移到 Quartz 声明式配置                                               | 执行器由程序集扫描、配置由 `Scheduling:Jobs` 动态提供；声明式会引入第二套任务来源                         | 启动引导维护 ensure/reconcile 逻辑                            |

---

## 5. 分阶段实施结果（as-built）

### Phase 1：止血（P0）

#### 5.1 S-01 管理端不再启动调度器

**落地位置**：`backend/framework/MudAdmin.Platform/Scheduling/SchedulingExtensions.cs`

```csharp
services.AddQuartzHostedService(o =>
{
    o.AutoStart = !options.ManageOnly;
    o.WaitForJobsToComplete = true;
});
```

**已验证语义**（`SchedulingTopologyTests.管理端不启动调度器且不改写执行端拓扑`）：

- ManageOnly + AdoStore 宿主 `GetStatus() == SchedulerStatus.Created`。
- 管理端不新增/删除触发器；其 `TriggerAsync` 只写入 `MT_` 触发器，不产生执行日志。
- 执行端重启后消费该触发器，执行恰好一次。
- 管理端停机只 Shutdown 自己的调度器，不影响 Worker。

#### 5.2 S-02 触发器幂等 ensure（含“计划未变不重排”）

**落地位置**：`JobSchedulerBootstrap.EnsureTriggerAsync` / `SameSchedule`

```csharp
private static async Task EnsureTriggerAsync(IScheduler scheduler, ITrigger trigger, CancellationToken ct)
{
    var existing = await scheduler.GetTrigger(trigger.Key, ct);
    if (existing is null)
    {
        await scheduler.ScheduleTrigger(trigger, TriggerConflict.Keep, ct);
        return;
    }

    if (SameSchedule(existing, trigger))
    {
        return; // 计划未变：不重排、不刷新 NextFireTime、不丢暂停态
    }

    var paused = await scheduler.GetTriggerState(trigger.Key, ct) == TriggerState.Paused
                 || await scheduler.IsJobGroupPaused(trigger.Key.Group, ct);
    await scheduler.ScheduleTrigger(trigger, TriggerConflict.Replace, ct);
    if (paused && await scheduler.GetTriggerState(trigger.Key, ct) != TriggerState.Paused)
    {
        await scheduler.PauseTrigger(trigger.Key, ct);
    }
}
```

`SameSchedule` 比较 Cron 表达式/时区/misfire 策略，或固定间隔/重复次数/misfire 策略。

**验证**：

- `重启三次触发器不重复且暂停态保留`：每轮触发器恒为 1 条，暂停态跨重启保留。
- `计划未变重启不重排触发器`：两次启动后 `NextFireTimeUtc` 完全一致。
- 多 Worker 同时启动：`Keep` 保证只存一条；计划变更时 `Replace` 写同一期望值。

---

### Phase 2：数据正确性（P1）

#### 5.3 S-03 拓扑写入所有权

**落地位置**：`JobSchedulerBootstrap.StartAsync`

```csharp
var manageOnly = options.Value.ManageOnly;
// 共享 AdoJobStore 时只允许执行端写入；RAM 模式下管理端是唯一持有 JobStore 的宿主
var writeTopology = !manageOnly || !options.Value.UseAdoStore;

if (!writeTopology)
{
    Log.LogInformation5(logger);
    return; // 管理端 + AdoStore：整体只读，连 JobDetail 都不写
}
```

- 配置任务循环：写入时通过 `ReadPersistedWfContextAsync` 保留既有 `wfContext`；`AddJob(Replace=true)` 后，ManageOnly 不建触发器。
- 未配置执行器循环：同样保留 `wfContext` 后注册 durable job；重试值写实际解析结果。
- 第三种情况（管理端 + RAM）：仍写本地 Store 供单机展示，写接口由 `Manageable=false` 拒绝。

**验证**：双宿主测试中 Api 启动前后触发器数不变，Worker 的 JobDetail 未被覆盖。

#### 5.4 S-04 手动触发不覆盖任务定义

**落地位置**：`QuartzJobScheduler.TriggerAsync`

```csharp
var data = new JobDataMap { [MudAdminJob.ExecutorNameKey] = descriptor.Name };
if (jobParams is not null) data[MudAdminJob.JobParamsKey] = jobParams;
if (wfContext is not null) data[MudAdminJob.WfContextKey] = wfContext;
await scheduler.TriggerJob(jobKey, data, ct);
```

- `null`：沿用 JobDetail 的持久值（`MergedJobDataMap` overlay）。
- 空字符串：显式清空本次参数/上下文。
- 重试键不再写入。

**验证**：拓扑测试断言 `MT_` 触发器执行时 `JobParams == "api-queued"`，且未覆盖 JobDetail 的默认值。

#### 5.5 S-05 重试策略单一事实源

**落地位置**：

- `JobExecutorAttribute`：`MaxRetryTimes`/`RetryInterval` 默认 `-1`（未声明）。
- `JobExecutorRegistry.CreateDescriptor`：`>= 0` 采用特性值，否则回填 `JobRetryDefaults`。
- `JobRetryDefaults`（`MudAdmin.Api.Contracts/Scheduling/JobExecutorRegistryPort.cs`）：`MaxRetryTimes = 3`、`RetryInterval = 5`。
- `JobScheduleOptions`：新增可空 `MaxRetryTimes`/`RetryInterval`；引导时按 `job.X ?? descriptor.X` 落 JobDetail。
- `MudAdminJob`：`GetIntOrDefault` 用 `int.TryParse` 且 `parsed >= 0`，显式 0 生效，脏值回退 3/5。
- `QuartzJobScheduler.GetJobsAsync`：从 JobDetail 读实际值，控制器直接映射，不再推断。

**偏差说明**：v1.0 设计中的独立 `JobRetrySettings` 类型未落地——注册表已承担“特性/缺省”解析，配置覆盖在引导处一次完成，再加一层结构只会增加跳转。语义与验收不变。

**验证**：`SchedulingConfigValidationTests` 的 Theory 覆盖 `("0",0,5)`、`("2",2,5)`、`("abc",3,5)`、`("-1",3,5)`，以及特性缺省回填。

#### 5.6 S-08 列表忽略一次性触发器

**落地位置**：`QuartzJobScheduler.GetJobsAsync` / `IsManualTrigger`

```csharp
private static bool IsManualTrigger(ITrigger trigger)
    => string.Equals(trigger.JobDataMap.GetString(SchedulerConstants.ManualTrigger), "true",
           StringComparison.OrdinalIgnoreCase)
       || (trigger.Key.Group == TriggerKey.DefaultGroup
           && trigger.Key.Name.StartsWith("MT_", StringComparison.Ordinal));
```

- 无计划任务手动触发后：`TriggerType=manual`、`Scheduled=false`、`Paused=false`。
- 有 Cron 计划 + `MT_` 并存：仍展示 cron，`NextFireTime` 不被一次性触发污染。
- 暂停判定：`IsJobGroupPaused(group) || (scheduledCount > 0 && pausedCount == scheduledCount)`。

**验证**：拓扑测试在执行 `MT_` 后断言 `TriggerType=cron`、`Cron="0 0 3 * * ?"`。

---

### Phase 3：对账与可观测（P2）

#### 5.7 S-06 期望态对账

**落地位置**：`JobSchedulerBootstrap.ReconcileTriggersAsync`（仅执行端运行）

```csharp
var desired = configured
    .Where(job => !string.IsNullOrWhiteSpace(job.Cron) || job.IntervalSeconds is > 0)
    .Select(job => new TriggerKey($"{job.Name}-trigger", job.Group))
    .ToHashSet();

foreach (var jobKey in await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct))
{
    var stale = (await scheduler.GetTriggersOfJob(jobKey, ct))
        .Where(t => t.Key.Group == jobKey.Group
                    && t.Key.Name.EndsWith("-trigger", StringComparison.Ordinal)
                    && !desired.Contains(t.Key))
        .Select(t => t.Key)
        .ToList();
    if (stale.Count > 0)
    {
        await scheduler.UnscheduleJobs(stale, ct);
        Log.LogInformation6(logger, jobKey.Name, stale.Count);
    }
}
```

**边界**：只删 `{Name}-trigger` 且同组；不碰 `MT_`、日历触发器、其他组；JobDetail 保留（列表以 `Registered=false` 标识“执行器未注册”）。

**验证**：`计划变更替换触发器并清理已删除配置` —— demo-b 触发器清空，JobDetail 仍存在；demo-a 的触发器只剩新 Cron 一条。

#### 5.8 S-07 日志类型与统计口径

**模型**：`SysJobLog.LogType`（`execution`/`misfire`），映射 `log_type varchar(20) NULL`（Position 12），新增索引 `idx_sys_job_log_type_time(log_type, start_time)`。项目未发布，历史 NULL 仅作为防御性读取口径（`COALESCE`），不需要数据回填。

**写入**：

- `SysJobLogWriter`：`LogType = JobLogTypes.Execution`。
- `JobAuditTriggerListener`：`LogType = JobLogTypes.Misfire`，保留 `Status="1"` 与可见消息。

**统计**：`JobOverviewQueryHandler` 两条聚合 SQL 增加 `AND COALESCE(log_type, 'execution') = 'execution'`。

**查询/导出**：

- `SysJobLogBo`、`GetSysJobLogPageQuery`、`GetSysJobLogExportQuery` 增加 `LogType`。
- `SysJobLogVo`/`SysJobLogExportVo` 增加 `LogType`；导出列“日志类型（execution=执行, misfire=misfire 补偿）”。
- 前端：日志列表“日志类型”列、搜索下拉、详情字段。

**验证**：

- `JobOverviewQueryTests.概览应按窗口聚合指标与失败Top5`：窗口内插入 misfire 行后，执行次数仍为 5、失败仍为 2，失败 Top 不含 misfire。
- `JobLogQueryTests.日志类型应可过滤且执行日志默认标记为execution`：`misfire` 命中 1 行；`execution` 命中 7 行且全部为执行类型。

#### 5.9 S-09 暴露生效参数与实际重试

**契约（实际形状）**：

```csharp
public sealed record JobScheduleItem(..., bool Paused,
    string? JobParams = null,
    int MaxRetryTimes = JobRetryDefaults.MaxRetryTimes,
    int RetryInterval = JobRetryDefaults.RetryInterval);

public sealed record JobInfoVo(..., bool Manageable,
    string? JobParams = null, bool Registered = true);
```

- 采用“尾部可选参数”而非 v1.0 草图的重排顺序：既避免触碰既有构造点的位置参数，也保持 OpenAPI 追加式变更。
- `JobController.BuildJobInfosAsync`：以 Store 中的任务为主，`Registered = registry.Resolve(job.ExecutorName) is not null`；再补入“执行端未注册”的执行器（`Registered=false`），避免管理面看不出“为什么触发/暂停不生效”。
- `JobInfoExportVo` 增加“已注册”列；前端列表增加“任务参数”列，详情展示参数/注册状态/状态语义。
- v1.0 提到的“导出截断 2000 字符”未落地：任务参数由代码配置，长度可控；日志异常仍保留原文便于排障。

#### 5.10 S-10 前端参数化触发

**新增**：`frontend/admin/src/views/monitor/scheduler/components/trigger-job-modal.vue`

- 只读展示执行器/分组/默认参数；“覆盖参数”开关默认关闭。
- 关闭时提交 `jobParams=null`、`wfContext=null`（沿用执行端默认值）。
- 开启时两字段均做 JSON 校验，空串表示“本次显式空参数”，原样提交字符串。
- 提交成功提示“已提交 {执行器} 到调度队列”，并说明由 JobWorker 取走执行。
- 触发入口对 `!manageable || !registered` 置灰；暂停/恢复同理，避免对未注册执行器发无效请求。

**偏差说明**：v1.0 计划的“逐行 busy Set”由模态框的 `confirmLoading` + 单次确认替代：模态提交期间按钮 loading，关闭后才可再次触发；无需在表格维护 Set。重复双击由模态确认步骤拦截。

**前端验证**：类型检查、ESLint 与组件测试均通过；双宿主 HTTP 端到端验收已执行（§7.4），未做真实浏览器点击回归。

---

### Phase 4：校验、体验与测试收口（P3）

#### 5.11 S-11 启动期配置校验

新增 `SchedulingOptionsValidator` 并在 `AddMudAdminScheduling` 注册：

```csharp
services.AddSingleton<IValidateOptions<SchedulingOptions>, SchedulingOptionsValidator>();
services.AddOptions<SchedulingOptions>().ValidateOnStart();
```

**实际校验项**：

- `InstanceId` 必填且 ≤128；`ThreadCount` 1–200。
- `Jobs[].Type` 必填、≤128、不可重复；`Name` 必填、≤64；`Group` 非空、≤64。
- 触发器键 `Name@Group` 不可重复。
- `Cron` 必须能被 `CronExpression` 解析；`IntervalSeconds <= 0` 拒绝；`MaxRetryTimes/RetryInterval < 0` 拒绝。
- 错误信息带 `Scheduling:Jobs[i]` 路径，中文可定位。

**偏差说明**：v1.0 计划“Cron 与 IntervalSeconds 并存即失败”未落地。现状语义是 Cron 优先（`BuildTrigger` 先判 Cron），属于既有行为；强行互斥会改变已有配置的解释方式。若后续要求严格二选一，可在校验器中追加一条规则。

#### 5.12 S-12 前端体验收口（实际）

| 位置                        | 实际修改                                                                                                    |
| --------------------------- | ----------------------------------------------------------------------------------------------------------- |
| `overview-panel.vue`        | 取消“executions=0 整页空态”短路；指标卡始终显示；无执行时给出提示条，失败 Top5/即将触发各自空态             |
| `job-log-detail-drawer.vue` | 开始/结束时间改用 `formatDateTime`；新增“日志类型”字段                                                      |
| `job-table.vue`             | 分组暂停/恢复改为 Popconfirm 并明确“该分组全部触发器”；行级暂停/恢复排除未注册任务                          |
| `job-table.vue`             | 触发入口改为参数弹窗；未注册标记与置灰；新增“任务参数”列                                                    |
| `job-table.vue` 表格空态    | 未额外定制 `#empty`：执行端全部未注册时以行级“未注册”标签 + 只观察告警呈现                                  |
| `job-log-columns.tsx`       | 增加“日志类型”列（执行 / misfire 补偿）                                                                     |
| `job-log-search.vue`        | 增加“日志类型”下拉（静态选项，不新增字典种子）                                                              |
| `job-detail-drawer.vue`     | 新增任务参数、执行端注册、未注册状态                                                                        |

#### 5.13 S-13 测试与契约收口

- 契约：`JobInfoVo`/`SysJobLogVo`/`SysJobLogBo` 均为追加式变更，`MudAdmin.ContractTests` 102/102 通过，**无需更新 OpenAPI/黄金报文基线**。
- 配置清单：未新增独立配置键；重试字段位于 `"dynamic": "Scheduling:Jobs"`，`ConfigManifestArchitectureTests` 通过。
- 权限/菜单/种子：无变更。

---

## 6. 数据与契约变更清单

### 6.1 数据库

| 表          | 变更                                                              | 说明                                                                 |
| ----------- | ----------------------------------------------------------------- | -------------------------------------------------------------------- |
| `sys_job_log` | 新增 `log_type varchar(20) NULL`；新增索引 `(log_type, start_time)` | 新行写 `execution`/`misfire`；读取统一 `COALESCE(...,'execution')`；由 FreeSql CodeFirst 自动同步 |
| QRTZ_*      | 无结构变更                                                        | 对账只删除本系统命名约定内的触发器数据                               |

### 6.2 后端契约

| 类型                                                                | 变更                                                              | 兼容性                          |
| ------------------------------------------------------------------- | ----------------------------------------------------------------- | ------------------------------- |
| `JobScheduleItem`                                                   | 追加可选 `JobParams`、`MaxRetryTimes`、`RetryInterval`            | 内部/测试使用；构造点已同步     |
| `JobInfoVo`                                                         | 追加可选 `JobParams`、`Registered`；重试值改为实际生效值          | 追加字段，契约测试直接通过      |
| `JobInfoExportVo`                                                   | 增加“已注册”列                                                    | 向后追加                        |
| `SysJobLogVo`                                                       | 追加可选 `LogType`                                                | 追加字段                        |
| `SysJobLogBo`                                                       | 增加 `LogType`                                                    | 查询参数可选                    |
| `GetSysJobLogPageQuery` / `GetSysJobLogExportQuery`                 | 增加 `LogType`                                                    | 应用层记录                      |
| `SysJobLogExportVo`                                                 | 增加“日志类型”列                                                  | 向后追加                        |
| `JobRetryDefaults`                                                  | 新增（3/5）                                                       | 内部常量                        |
| `MudAdminJob`                                                       | 兜底改读 `JobRetryDefaults`；显式 0 有效                          | 行为修正                        |
| `TriggerJobRequest`                                                 | 不变                                                              | 已支持 `jobParams`/`wfContext`  |
| 权限/菜单/种子                                                      | 不变                                                              | 无新增权限码与菜单              |

### 6.3 前端契约

| 文件                                                    | 变更                                                          |
| ------------------------------------------------------- | ------------------------------------------------------------- |
| `api/monitor/job/model.d.ts`                            | `JobInfo` 增加 `jobParams?`、`registered`                     |
| `api/monitor/joblog/model.d.ts`                         | `JobLog` 增加 `logType?: null \| string`                      |
| `views/monitor/scheduler/components/*`                  | `trigger-job-modal.vue`（新增）、类型列/筛选、详情字段、空态  |

---

## 7. 测试矩阵与执行结果

### 7.1 后端自动化

| 用例 / 类                                                                                | 层级                          | 断言                                                                 | 结果 |
| ---------------------------------------------------------------------------------------- | ----------------------------- | -------------------------------------------------------------------- | ---- |
| `SchedulingTopologyTests.管理端不启动调度器且不改写执行端拓扑`                            | Demo.Tests（SQLite AdoStore） | `Created`；Api 触发不执行；Worker 重启后恰好执行一次；MT_ 不投影为计划 | 通过 |
| `SchedulingTopologyTests.重启三次触发器不重复且暂停态保留`                                | 同上                          | 每轮 1 条触发器；`Paused` 保留                                        | 通过 |
| `SchedulingTopologyTests.计划未变重启不重排触发器`                                        | 同上                          | `NextFireTimeUtc` 两次启动一致                                        | 通过 |
| `SchedulingTopologyTests.计划变更替换触发器并清理已删除配置`                              | 同上                          | 新 Cron 生效；旧触发器删除；JobDetail 保留                            | 通过 |
| `SchedulingConfigValidationTests.*`                                                       | UnitTests                     | 非法 Cron、重复 Type/触发器键、负重试、零间隔、特性重试回填            | 通过 |
| `SchedulingConfigValidationTests.执行期重试参数应可解析且保留显式零`（Theory）             | UnitTests                     | `("0",0,5)`、`("2",2,5)`、`("abc",3,5)`、`("-1",3,5)`                 | 通过 |
| `JobOverviewQueryTests.概览应按窗口聚合指标与失败Top5`                                    | UnitTests（SQLite）           | misfire 不计入执行/失败 Top；窗口外排除                               | 通过 |
| `JobLogQueryTests.日志类型应可过滤且执行日志默认标记为execution`                          | UnitTests（SQLite）           | `misfire` 1 行；`execution` 7 行且类型正确                            | 通过 |

### 7.2 门禁执行结果（2026-11-25）

| 门禁                                | 结果                                                                 |
| ----------------------------------- | -------------------------------------------------------------------- |
| `dotnet build MudAdmin.slnx`        | 成功，0 错误                                                         |
| `MudAdmin.ArchTests`                | 75/75 通过                                                           |
| `MudAdmin.UnitTests`                | 1038/1038 通过                                                       |
| `MudAdmin.Modules.Demo.Tests`       | 27/27 通过                                                           |
| `MudAdmin.Modules.Workflow.Tests`   | 717/717 通过                                                         |
| `MudAdmin.ContractTests`            | 102/102 通过（追加式 schema 无需重生成基线）                          |
| 离线 `MudAdmin.IntegrationTests`    | 224/224 通过                                                         |
| 前端 `pnpm typecheck`               | 通过                                                                 |
| 前端 `pnpm test:unit`               | 79 个文件 / 599 用例通过（含 §7.3 新增调度组件测试）                 |
| 前端 `npx eslint <调度相关文件>`    | 0 问题                                                               |
| 前端 `pnpm lint`（全仓）            | 通过：0 错误、8 条既有 warning（`v-html`/`one-component-per-file` 等），详见 §8.3 |

### 7.3 前端组件测试（已补齐）

新增 3 个测试文件、9 个用例（`frontend/admin/src/views/monitor/scheduler/components/__tests__/`），不引入 E2E 框架与快照体系：

| 文件                         | 覆盖点                                                                                                                                                         |
| ---------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `trigger-job-modal.test.ts`  | 未开启覆盖 → `jobParams/wfContext` 传 `null`（沿用执行器默认值）；开启覆盖 → 合法 JSON 去空格后提交、留空显式传 `""`；参数/流程上下文任一非法 JSON → 提示并阻断提交 |
| `overview-panel.test.ts`     | `executions=0` 时仍渲染失败 Top5/即将触发与两条空态（不短路整块）；加载失败展示错误提示且不渲染空态；切换统计窗口按新窗口重新查询                                   |
| `job-log-columns.test.ts`    | `logType` 区分 `misfire 补偿`/`执行`（缺省按执行）；耗时格式化为 `N ms`                                                                                          |

执行结果：`npx vitest run --dom src/views/monitor/scheduler/components/__tests__` → 3 文件 / 9 用例通过；全量 `pnpm test:unit` → 79 文件 / 599 用例通过。

### 7.4 端到端验收（已执行：SQLite AdoJobStore + 本机 Redis）

环境：Api 与 JobWorker 均由 `bin/Debug/net10.0` 直接启动（Development），`FreeSql__Provider=sqlite`、`FreeSql__ConnectionString=Data Source=E:/temp/mudadmin-e2e/e2e.db`、`Redis__Configuration=127.0.0.1:6379,password=***,abortConnect=false`、`Redis__Database=1`、`Scheduling__UseAdoStore=true`、`Scheduling__EnableClustering=false`、`ApiDecrypt__Enabled=false`、`Auth__CaptchaEnabled=false`；安装走 `POST /install/execute`（`useCurrentConfig=true`），7 个安装步骤全部 success。编排脚本与证据：`E:/temp/mudadmin-e2e/run-e2e.mjs`、`evidence.json`（仓库外临时目录）。

| # | 验收项                                        | 结果与证据                                                                                                                         |
| - | --------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------- |
| 1 | 列表展示执行器/参数/注册状态                  | 执行端未启动：16 个执行器全部 `registered=false`、`manageable=true`；启动后全部 `registered=true`，`testJobExecutor` 为 `manual`（仅手动） |
| 2 | 分组暂停 → 重启 Worker 暂停态保留 → 恢复      | 暂停 `mudadmin` 后 3 个定时任务 `paused=true`；Worker 重启后仍为 `paused=true`；恢复后全部 `paused=false`                            |
| 3 | 带参数触发，执行历史参数一致                  | `{"source":"e2e-live"}` 触发后执行历史恰 1 条，`jobParams` 原样落库、`status=0`                                                      |
| 4 | 停机时 Api 触发排队，启动 Worker 只执行一次   | 停机触发 `{"source":"e2e-queued"}` 并等待 70s：无执行记录；重启 Worker 后执行记录恰 1 条、`status=0`                                 |
| 5 | misfire 留痕且概览失败率不上升                | 同一次重启产生 `logType=misfire`（`misfire 补偿`、`status=1`）1 条；概览 `failed` 0→0、`successRate` 100→100、失败 Top5 不含该任务，执行次数随补跑 +1 |

说明：Worker 的 `workflowTrigger`（5s）与 `workflowEventTimer`（30s）在验收环境通过环境变量临时改为 3600s，避免扫描类执行日志干扰统计断言；其余配置与默认清单一致。

---

## 8. 交付门禁与顺序

```powershell
# 后端（backend/ 下执行）
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.IntegrationTests --filter "<AGENTS.md 所列离线用例>"

# 前端（frontend/admin/ 下执行）
pnpm typecheck
pnpm test:unit
npx eslint src/views/monitor/scheduler src/api/monitor/job src/api/monitor/joblog
```

### 8.3 前端全仓 lint（已清零）

v1.1 遗留的 34 个全仓 lint 错误已清理完毕，`pnpm lint` 现在 0 错误、8 条 warning（`vue/no-v-html`、`one-component-per-file`、`require-prop-types` 等非阻断项）。处理原则是"只修规则、不改行为"：

- Prettier：统一 28 个存量文件的格式漂移（缩进/引号/模板属性换行/JSON 排序），diff 均为格式化。
- ESLint：修复 import 排序（`tree/data.tsx`、`dict/data.ts`、`check-update.tsx`、`oauth-common.tsx` 等）、`@typescript-eslint/no-non-null-assertion`（`upload/hook.ts`、`stores/dict.ts`、`base64Conver.ts`、`helpers/tree.ts` 及 2 个测试文件）。
- Stylelint：`vxe-table/style.css` 与 `install/index.vue` 的属性顺序/空行由 `--fix` 收敛。
- 顺带修正 `cspell.json` 与 `pnpm-workspace.yaml` 的排序规则告警。

---

## 9. 发布、回滚与运维

### 9.1 发布顺序（尚未发布，仅约束）

1. 先发布 Worker，再发布 Api。
2. Worker 启动执行幂等 ensure/reconcile：已有触发器收敛、不抛重复键；计划等价不重排。
3. Api 以 `Created` 启动，只读共享 Store；触发/暂停/恢复写入 Store。
4. 验证 `/monitor/job/list`、一次手动触发、一条 `log_type=execution` 日志。

### 9.2 回滚

- 代码回滚即可；`log_type` 为可空列，旧代码忽略。
- 对账删除的旧触发器不会自动恢复，但配置仍在时新代码重启会重建。
- 不涉及 QRTZ 表结构变更。

### 9.3 运维注意

- Api 与 Worker 的 `Scheduling:InstanceId` 必须不同（当前 `api-manager`/`job-worker-1`）；集群每个 Worker 唯一。
- Worker 离线时 Api 触发只完成“入队”；前端文案已提示“由 JobWorker 取走执行”。
- 历史重复触发器由 Worker 首次启动的 ensure/reconcile 收敛，无需手工清 QRTZ 表。
- 关注 `misfire` 行数量、`job_log` 写入失败日志、Worker 实例心跳。

---

## 10. 风险与缓解（含残余风险）

| 风险                                             | 影响                                 | 缓解/现状                                                                                     |
| ------------------------------------------------ | ------------------------------------ | --------------------------------------------------------------------------------------------- |
| 计划等价判定遗漏字段（如 DST/日历）              | 该变更不生效或反复重排               | 当前只支持 Cron/Simple 两类；新增触发器类型时同步扩展 `SameSchedule` 并补测试                 |
| 多 Worker 同时替换触发器                         | 短暂计划抖动                         | Store 锁内决策；同计划 no-op；后续可补并发启动测试                                            |
| 对账误删                                         | 任务停止触发                         | 只删 `{Name}-trigger` 且同组；不删 `MT_`/JobDetail；日志记录清理数量                           |
| 滚动发布混版                                     | 旧 Worker 写旧计划、新 Worker 对账   | 未发布阶段声明不支持混版；同版本整体发布                                                      |
| `wfContext` 陈旧                                 | 下一轮任务读到上次上下文             | 仅保留不主动清理；业务任务自行覆盖 `settlementDate` 等键；后续可评估“按任务重置”              |
| 前端未做浏览器实测                               | 交互细节可能有回归                   | 组件级测试已覆盖参数覆盖/空态/日志类型；§7.4 双宿主 HTTP 验收通过；未做真实浏览器点击回归（见 §11） |
| 全仓 lint 存量错误                               | 交付门禁无法全绿                     | 已清零：`pnpm lint` 0 错误、8 条非阻断 warning（§8.3）                                       |

---

## 11. 验收清单（已关闭项）

- [x] ManageOnly 宿主调度器状态为 `Created`，不执行任何任务（拓扑测试）。
- [x] AdoJobStore 连续重启不抛 `ObjectAlreadyExistsException`，计划触发器不重复（拓扑测试）。
- [x] 计划未变不重排；计划变更只保留一条触发器；暂停态跨重启保留（拓扑测试）。
- [x] Api 启动/重启不覆盖 Worker 的 `jobParams`、重试、`wfContext`（拓扑测试 + 只读引导）。
- [x] 手动触发不传参时沿用配置；传空串时显式清空；重试由 JobDetail 决定（实现 + MT 执行断言）。
- [x] 重试支持“配置 > 特性 > 3/5”，显式 0 生效，清单/详情/导出一致（单测 + 实现）。
- [x] 删除计划/修改别名/删除执行器后，旧计划触发器被清理且不再触发（拓扑测试）。
- [x] 概览忽略 misfire；日志列表/导出能区分执行与补偿（单测 + 实现）。
- [x] 前端可带参数与流程上下文触发，非法 JSON 被拦截（实现 + 类型检查）。
- [x] 任务详情/导出显示生效参数、实际重试、执行器注册状态（实现）。
- [x] 非法 Cron/重复 Type/负重试启动即失败，错误文案为中文且可定位（校验器单测）。
- [x] 后端门禁全绿；前端 typecheck/test:unit/lint 全绿；调度目录 lint 为 0。
- [x] 前端组件测试补齐：参数覆盖语义、概览空态不短路、日志类型渲染（§7.3）。
- [x] SQLite AdoJobStore + 本地 Redis 双宿主端到端验收：注册状态、分组暂停跨重启、带参触发、停机排队只执行一次、misfire 留痕且不计失败（§7.4）。
- [ ] 真实浏览器点击回归（当前以组件测试 + HTTP 端到端替代；如需要，可按 §7.4 启动前端 dev server 复验）。

---

## 12. 明确不做

- 不做运行期动态新增/编辑执行器（任务仍由代码发布定义）。
- 不做 Quartz 声明式 XML 配置迁移。
- 不新增权限码、菜单、字典种子、独立配置节。
- 不把 `sys_job_log` 拆成执行表与补偿表；用 `log_type` 单表分型。
- 不自动删除已下线执行器的 JobDetail（只清理计划触发器）。
- 不引入 E2E 框架、Mock Server 或新的前端状态库。
- 不改变 `Deployment:Profile`、SQLite 单机限制、广播订阅职责。
- 不为本次改动顺带修复无关 warning；存量 lint 清理仅限格式化/断言/导入排序，不改变运行行为。

---

## 附录 A：证据索引

### A.1 修复前评审证据（v1.0 基线，行号以当时代码为准）

| 证据                               | 位置                                                                                                                       |
| ---------------------------------- | -------------------------------------------------------------------------------------------------------------------------- |
| 管理端 HostedService 启动调度器    | `backend/framework/MudAdmin.Platform/Scheduling/SchedulingExtensions.cs`                                                   |
| Api 默认 ManageOnly 且 Jobs 为空   | `backend/hosts/MudAdmin.Api/appsettings.json`                                                                              |
| 管理端仅跳过建触发器               | `backend/framework/MudAdmin.Platform/Scheduling/JobSchedulerBootstrap.cs`                                                  |
| 手动触发写入空参数/重试            | `SchedulingExtensions.cs`（`QuartzJobScheduler.TriggerAsync`）                                                             |
| 列表触发器投影                     | `SchedulingExtensions.cs`（`GetJobsAsync`）                                                                                |
| 特性缺少重试字段                   | `backend/framework/MudAdmin.SharedKernel/Attributes/JobExecutorAttribute.cs`                                               |
| 配置缺少重试字段                   | `backend/framework/MudAdmin.SharedKernel/Options/SchedulingOptions.cs`                                                     |
| 重试兜底为 0 且吞 0                | `backend/framework/MudAdmin.Infrastructure.Abstractions/Scheduling/MudAdminJob.cs`                                          |
| 控制器用注册表默认值展示           | `backend/hosts/MudAdmin.Api/Controllers/Monitor/JobController.cs`                                                          |
| misfire 落痕为失败                 | `backend/framework/MudAdmin.Platform/Scheduling/JobAuditTriggerListener.cs`                                                |
| 概览统计 SQL                       | `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/Monitor/JobOverviewQueryHandler.cs`                             |
| 调度日志查询/导出                  | `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/Monitor/JobLogQueryHandler.cs`、`JobLogExportQueryHandler.cs`   |
| 前端触发仅传 name                  | `frontend/admin/src/views/monitor/scheduler/components/job-table.vue`                                                      |
| 概览空态短路 / 日志原始时间        | `overview-panel.vue`、`job-log-detail-drawer.vue`                                                                          |
| 现有 SQLite/RAM 冒烟               | `backend/tests/MudAdmin.Modules.Demo.Tests/SchedulingSqliteStoreTests.cs`、`SchedulingSmokeTests.cs`                       |

### A.2 实施后关键位置

| 主题                     | 位置                                                                                                                                  |
| ------------------------ | ------------------------------------------------------------------------------------------------------------------------------------- |
| 管理端不启动调度器       | `backend/framework/MudAdmin.Platform/Scheduling/SchedulingExtensions.cs`（`AddQuartzHostedService`）                                  |
| 拓扑所有权 / 幂等 / 对账 | `backend/framework/MudAdmin.Platform/Scheduling/JobSchedulerBootstrap.cs`（`StartAsync`、`EnsureTriggerAsync`、`SameSchedule`、`ReconcileTriggersAsync`） |
| 手动触发只叠显式键       | `SchedulingExtensions.cs`（`QuartzJobScheduler.TriggerAsync`）                                                                        |
| 列表投影/暂停判定        | `SchedulingExtensions.cs`（`GetJobsAsync`、`IsManualTrigger`、`GetInt`）                                                              |
| 重试契约与缺省           | `backend/framework/MudAdmin.Api.Contracts/Scheduling/JobExecutorRegistryPort.cs`（`JobRetryDefaults`）                                 |
| 执行期重试解析           | `backend/framework/MudAdmin.Infrastructure.Abstractions/Scheduling/MudAdminJob.cs`                                                   |
| 配置校验器               | `backend/framework/MudAdmin.Platform/Scheduling/SchedulingOptionsValidator.cs`                                                       |
| 日志类型模型/映射/写入   | `SysLogEntity.cs`（`JobLogTypes`）、`EntityMappings.System.cs`、`SysJobLogWriter.cs`、`JobAuditTriggerListener.cs`                    |
| 统计与查询               | `JobOverviewQueryHandler.cs`、`JobLogQueryHandler.cs`、`JobLogExportQueryHandler.cs`                                                  |
| 控制器聚合与友好错误     | `backend/hosts/MudAdmin.Api/Controllers/Monitor/JobController.cs`、`JobLogController.cs`                                              |
| 双宿主/重启/对账测试     | `backend/tests/MudAdmin.Modules.Demo.Tests/SchedulingTopologyTests.cs`                                                               |
| 校验/重试测试            | `backend/tests/MudAdmin.UnitTests/SchedulingConfigValidationTests.cs`                                                                |
| 统计/日志类型测试        | `backend/tests/MudAdmin.UnitTests/JobOverviewQueryTests.cs`、`JobLogQueryTests.cs`                                                   |
| 前端触发弹窗             | `frontend/admin/src/views/monitor/scheduler/components/trigger-job-modal.vue`                                                        |
| 前端类型/列/筛选/详情    | `job-table.vue`、`job-detail-drawer.vue`、`job-log-columns.tsx`、`job-log-search.vue`、`job-log-detail-drawer.vue`、`overview-panel.vue` |

### A.3 遗留项闭环证据（v1.2）

| 主题             | 位置                                                                                                              |
| ---------------- | ----------------------------------------------------------------------------------------------------------------- |
| 前端组件测试     | `frontend/admin/src/views/monitor/scheduler/components/__tests__/trigger-job-modal.test.ts`、`overview-panel.test.ts`、`job-log-columns.test.ts` |
| 全仓 lint 清理   | `frontend/admin/src/components/upload/src/hook.ts`、`src/stores/dict.ts`、`src/utils/file/base64Conver.ts`、`src/utils/helpers/tree.ts`、`cspell.json`、`pnpm-workspace.yaml` 等 |
| 端到端编排脚本   | 仓库外临时目录 `E:/temp/mudadmin-e2e/run-e2e.mjs`（Api→安装→登录→Worker 启停→触发/暂停/排队/misfire）            |
| 端到端证据       | `E:/temp/mudadmin-e2e/evidence.json`（步骤时间线 + 每步断言数据）、`api.log`、`worker.log`                          |

## 附录 B：实施状态

| 阶段    | 内容                                                       | 状态     | 验证                                   |
| ------- | ---------------------------------------------------------- | -------- | -------------------------------------- |
| Phase 1 | S-01/S-02 止血 + 双宿主/重启测试                           | 已完成   | Demo.Tests 4 项拓扑用例                |
| Phase 2 | S-03/S-04/S-05/S-08                                        | 已完成   | 拓扑测试 + 校验/重试单测               |
| Phase 3 | S-06/S-07/S-09/S-10                                        | 已完成   | 对账测试 + 统计/日志类型测试 + 前端实现 |
| Phase 4 | S-11/S-12/S-13                                             | 已完成   | 校验器单测 + 前端 typecheck/lint/单测  |
| 收口    | 全量门禁                                                   | 已完成   | 见 §7.2                                |
| 遗留闭环 | 前端组件测试、全仓 lint 清理、SQLite + 本地 Redis 双宿主 E2E | 已完成   | 见 §7.3、§7.4、§8.3                    |
| 未覆盖  | 真实浏览器点击回归（以组件测试 + HTTP E2E 替代）            | 可选     | 见 §11                                 |
