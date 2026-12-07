# PRD-13 · 调度执行端（JobWorker）在线可观测性修复与启动引导

| 项 | 内容 |
|---|---|
| 文档版本 | **v1.1（已实施，见 §11 落地核对）** |
| 编制角色 | 产品经理 + 运维工程师（联合视角） |
| 评审角色 | 产品经理 / 系统架构师 / 高级程序员 / 测试负责人 |
| 编制日期 | 2026-12-07 |
| 适用代码 | 后端 `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/Monitor/JobOverviewQueryHandler.cs`、`backend/framework/MudAdmin.Api.Contracts/Dtos/Monitor/JobManagementDtos.cs`、`backend/framework/MudAdmin.Application/Monitor/SysJobQueries.cs`；前端 `frontend/admin/src/views/monitor/scheduler/{index.vue,components/*}`、`frontend/admin/src/api/monitor/job/{index.ts,model.d.ts}`、`frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/monitor/scheduler.json` |
| 上游依据 | `docs/需求说明-01-系统基础设施.md` §FR-6（双宿主职责）、§8 异常场景表「调度执行端未启动」；根 `AGENTS.md` 与 `backend/AGENTS.md`（调度架构、测试门禁、契约门禁） |
| 文档定位 | 针对「管理端/前端无法回答 JobWorker 是否在跑、未启动时无启动引导」的缺陷修复与功能完善方案，含产品/架构/运维/测试四视角评审结论 |
| 不在本文 | 调度引擎与 Quartz 装配本体改动；AdoJobStore 迁移实施；给 JobWorker 新增 HTTP 健康端点；全局横幅或 SSE 推送执行端状态；业务工作台/移动端；新增任何配置键 |

**变更记录**

| 版本 | 日期 | 变更内容 | 作者 |
|---|---|---|---|
| v1.0 | 2026-12-07 | 首版：5 项修复/完善项 + 运维 Runbook + 4 个决策点 | 产品/运维 |
| v1.1 | 2026-12-07 | 验收复核：补齐 §11 落地核对；修正 `index.vue` 模板未闭合（SFC 编译失败）与实例页轮询未兜底异常两处缺陷，新增页面级编排用例 | 高级开发 |

> **行号说明**：文中 `file:line` 为评审时源码快照，实施以符号（函数/常量名）为准。

---

## 0. 先读：结论与承接关系

双宿主职责本身已正确落地：Api 以 `Scheduling:ManageOnly=true` 只做管理与一次性触发，JobWorker 以 `ManageOnly=false` 持有全部 `Scheduling:Jobs` 触发清单并独占调度执行。**但"执行端是否活着"这件事，当前架构里没有一条常态化的、面向用户的可观测与引导链路**：

| 结论 | 证据 |
|---|---|
| 默认配置下 Api **结构性失明**：实例注册表为 `Single`，只返回注册时传入的自身实例，跨进程看不到 Worker | `backend/appsettings.Shared.json:161`（`InstanceRegistry=Single`）；`backend/framework/MudAdmin.Platform/Scheduling/Semantics/SingleInstanceRegistry.cs:14-19` |
| 跨进程发现能力**已存在但未被产品化**：Redis 注册表有心跳/租约/离线保留语义 | `backend/framework/MudAdmin.Platform/Scheduling/Semantics/RedisInstanceRegistry.cs:110,34`（租约 90s、心跳键保留 7 天） |
| 概览"在线实例"**混入管理端自身**：Worker 全停时该指标仍 ≥1，制造虚假安全感 | `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/Monitor/JobOverviewQueryHandler.cs:36`（按 `Online` 计数，不区分角色） |
| "执行端未启动 → 页面提示执行端离线"的需求验收**未实现为主动告警**，前端只有行内标签与空态文案，无任何启动指引 | `docs/需求说明-01-系统基础设施.md:403`；`frontend/packages/foundation/src/i18n/langs/zh-CN/pages/monitor/scheduler.json:22-23,96` |
| 后端"请确认执行端（JobWorker）已启动"只出现在**异常路径**，不进前端常态 UI | `backend/framework/MudAdmin.Platform/Scheduling/SchedulingExtensions.cs:257,363` |
| JobWorker 是 Worker SDK 宿主、**无 HTTP 端点**，实例注册表是唯一跨进程信号 | `backend/hosts/MudAdmin.JobWorker/MudAdmin.JobWorker.csproj:1`（`Microsoft.NET.Sdk.Worker`） |

**方案基线：不改调度引擎、不给 Worker 加 HTTP 端点、不新增配置键。** 后端在既有概览查询上补"执行端运行态"投影，前端补状态告警 + 可复制启动命令 + 指标口径修正，运维侧固化 Runbook。

与既有文档的关系：

| 本文项 | 依据 | 处置定位 |
|---|---|---|
| 执行端运行态字段 | `docs/需求说明-01:403` 场景验收 | 后端读模型扩展 + 前端告警 |
| 指标口径修正 | FR-6.2（执行端是计划唯一所有者） | 概览卡改"在线执行端"主值 |
| 未注册行引导 | `JobController.BuildJobInfosAsync` 的 `Registered=false` 投影（`JobController.cs:212-218` 已有数据） | 前端文案与联动 |
| 实例页自动刷新 | 运维盯守场景 | P2 增强 |
| Runbook | 既有启动命令（根 `README.md:233`、`AGENTS.md:35`） | 运维文档化 |

---

## 1. 背景与架构事实

调度采用 Quartz 双宿主（`docs/需求说明-01-系统基础设施.md` §5.7，FR-6.2）：

- **管理端 Api**：`ManageOnly=true`（`backend/hosts/MudAdmin.Api/appsettings.json:146-150`），只注册执行器元数据、不创建触发器、不启动调度器（`backend/framework/MudAdmin.Platform/Scheduling/SchedulingExtensions.cs:165-169`）。
- **执行端 JobWorker**：`ManageOnly=false`（`backend/hosts/MudAdmin.JobWorker/appsettings.json:13-16`），持有全部触发清单（`backend/hosts/MudAdmin.JobWorker/appsettings.json:26-113`），随宿主启动调度器并消费触发器。
- **实例发现**：`InstanceRegistry=Redis` 时两宿主都注册心跳（`SchedulingExtensions.cs:68-72`），角色由 `ManageOnly` 决定（`backend/framework/MudAdmin.Platform/Scheduling/SchedulingInstanceHeartbeat.cs:21-27`）；心跳默认 30s、租约 90s、离线记录保留 7 天（`backend/framework/MudAdmin.SharedKernel/Options/SchedulingOptions.cs:47,50`；`RedisInstanceRegistry.cs:34`）。正常停机立即摘除（`RedisInstanceRegistry.cs:49-59`），崩溃留下"已失联"记录。
- **管理 API**：`GET /monitor/job/instances`（`backend/hosts/MudAdmin.Api/Controllers/Monitor/JobController.cs:65-70`）投影为 `JobInstanceVo`（`backend/framework/MudAdmin.Api.Contracts/Dtos/Monitor/JobManagementDtos.cs:101-106`）。
- **前端**：调度中心四 Tab（概览/任务/执行历史/实例），实例页展示角色、最后心跳、在线/已失联、本机标记（`frontend/admin/src/views/monitor/scheduler/components/instance-table.vue:70-78,110-136`）。

---

## 2. 复核证据（代码事实盘点）

| # | 事实 | 证据 | 复核 |
|---|---|---|---|
| E1 | 默认 `InstanceRegistry=Single`，单机注册表恒返回自身 | `backend/appsettings.Shared.json:161`；`SchedulingOptions.cs:41`；`SingleInstanceRegistry.cs:14-19` | 成立 |
| E2 | Redis 模式下心跳/租约/离线保留语义完整，可支撑跨进程发现 | `SchedulingInstanceHeartbeat.cs:19-57`；`RedisInstanceRegistry.cs:86-119` | 成立 |
| E3 | 概览 `onlineInstances` 按在线计数、不区分角色，Worker 全停时仍 ≥1（含 Api 自身） | `JobOverviewQueryHandler.cs:36`；`frontend/admin/src/views/monitor/scheduler/components/overview-panel.vue:58-63` | 成立 |
| E4 | 实例查询返回原始记录，无"执行端整体状态"聚合字段 | `JobOverviewQueryHandler.cs:133-145`；`JobManagementDtos.cs:101-118`；`frontend/admin/src/api/monitor/job/model.d.ts:81-94` | 成立 |
| E5 | "执行端未启动"提示只在异常路径：触发/暂停时抛 `KeyNotFoundException` 文案 | `SchedulingExtensions.cs:257,363` | 成立 |
| E6 | 前端实例页空态文案只解释注册表模式，无启动指引；在线/离线仅为行内 Tag | `instance-table.vue:133-136`；`scheduler.json:96,22-23` | 成立 |
| E7 | 需求场景"调度执行端未启动 → 页面提示执行端离线"未实现为主动告警 | `docs/需求说明-01-系统基础设施.md:403` | 成立 |
| E8 | 任务列表 `registered=false` 显示"未注册"并禁用触发/暂停，但不解释原因、不给出路 | `job-table.vue:335-340,366`；数据源 `JobController.cs:212-218` | 成立 |
| E9 | JobWorker 为 Worker SDK 宿主，无 HTTP 端点，不能走健康检查探测 | `MudAdmin.JobWorker.csproj:1`；`hosts/MudAdmin.JobWorker/Program.cs`（`host.Run()`，无 Map*） | 成立（约束：注册表是唯一信号） |
| E10 | "内存 JobStore 仅观察"提示与"执行端离线"是两个独立问题，前端只有一条 `manageHint` | `JobController.cs:226-228`；`job-table.vue:154-156,246-258` | 成立 |
| E11 | 心跳写失败不阻断宿主，仅告警日志；实例可能"漂移为失联"，属已知降级 | `SchedulingInstanceHeartbeat.cs:40-44` | 成立（运维排查项） |
| E12 | 心跳失败时 RAM/Redis 键与角色可直查（Redis 键名有常量），具备排查抓手 | `RedisInstanceRegistry.cs:22,25`（`scheduling:instances` / `scheduling:instance:{id}`） | 成立（Runbook 素材） |

---

## 3. 问题清单与分级

| 编号 | 等级 | 问题 | 用户/运维影响 |
|---|---|---|---|
| **FIX-01** | P0 | 无"执行端整体运行态"数据（FIX 承载 F1） | 管理端与前端都无法回答"JobWorker 是否在跑"；无法区分未启动/失联/注册表模式限制 |
| **FIX-02** | P0 | 执行端未启动时无启动引导（违反 `docs:403` 验收） | 用户只看到"已失联"标签或空列表，不知道该启动哪个进程、用什么命令 |
| **FIX-03** | P1 | 概览"在线实例"混入管理端自身 | Worker 全停时指标仍 ≥1，虚假安全感；口径与 FR-6.2"执行端是唯一执行者"不匹配 |
| **FIX-04** | P1 | 任务列表"未注册"行缺乏出路引导 | 用户知道"触发不生效"，不知道下一步该做什么 |
| **FIX-05** | P2 | 实例页无自动刷新 | 运维盯守"启动 Worker → 等待上线"需要反复手动刷新 |

---

## 4. 四视角评审结论

### 4.1 产品经理视角

| 评审项 | 结论 | 说明 |
|---|---|---|
| "执行端运行态"是否必要 | **成立，P0** | FR-6.2 把执行权完全交给 JobWorker，管理端却无法确认其存续，属于可观测性缺口而非锦上添花 |
| 状态挂概览接口还是独立端点 | **挂概览（定案）** | 调度页打开必查概览，零额外请求；独立端点会带来第二个权限点与一次重复往返 |
| Single 注册表模式怎么展示 | **"无法检测"而非误报"离线"** | 单机注册表拿不到跨进程事实，误报"执行端离线"比不提示更糟；同时给出"生产建议 Redis"的迁移提示 |
| 告警范围 | **仅调度中心页内** | 不做全站横幅：执行端离线不阻断管理端使用，页内提示 + 实例页联动已够；避免为低频事件加全局通知通道 |
| 指标口径 | **主值改"在线执行端"，总实例降为副信息** | 产品语义对齐"谁在干活"；历史口径字段保留，避免破坏既有消费方 |
| 启动命令是否进前端 | **进，按环境分档且可复制** | 文档里的命令（`README.md:233`）用户看不到；告警条内给可复制命令是闭环的最后一步 |

### 4.2 系统架构师视角

| 评审项 | 结论 | 说明 |
|---|---|---|
| 状态计算位置 | **读模型 Handler（`GetJobOverviewQueryHandler`）** | 纯投影逻辑，不进领域层、不进控制器；实例明细已在同一 Handler 体系内 |
| 配置读取方式 | **`IOptions<DeploymentOptions>` + 既有 `SchedulingOptions`，禁止直读 `IConfiguration`** | 与 `GetJobInstanceQueryHandler` 现行做法一致；不新增配置键，`config.manifest.json` 无需变更 |
| 契约影响 | **`JobOverviewVo` 追加字段 → OpenAPI schema 变更 → 契约基线重固化** | `MudAdmin.ContractTests` 黄金报文需按门禁流程重固化；一次性成本，换前端零猜测 |
| `workerStatus` 取值 | **`online` / `offline` / `noRecord` / `undetectable` 四态** | 区分"有记录但失联"与"从未注册"，并显式表达单机注册表的能力边界 |
| 不给 Worker 加 HTTP 端点 | **接受该约束** | Worker SDK 无 ASP.NET Core 管道；引入 Kestrel 仅为一个健康端点，成本/收益不成比例，且 Redis 心跳语义已完备 |
| 分层边界 | **无越界** | 读模型已在 `MudAdmin.Persistence.FreeSql`，引用 SharedKernel Options 为既有依赖方向；ArchTests 预期不受影响 |

### 4.3 运维工程师视角

| 评审项 | 结论 | 说明 |
|---|---|---|
| 跨进程可见性前置条件 | **必须写进告警文案与 Runbook** | `InstanceRegistry=Redis` 是可见性前提；默认 Single 下任何"在线判断"都是假象 |
| 启动命令分档 | **开发 / 本地编排 / 生产三档** | 开发 `dotnet run --project hosts/MudAdmin.JobWorker`（`backend/` 目录）；一键 `AppHost`；生产为发布产物 `jobworker/MudAdmin.JobWorker.dll`（`backend/publish.bat:140` 已输出该目录） |
| 排查抓手 | **实例页 → Redis 键 → Worker 日志三级** | 键名有常量（E12）；Worker 日志 `logs/worker-.log`；心跳异常有独立日志事件（E11） |
| 心跳漂移风险 | **登记为已知降级，不改造** | 心跳写失败不阻断宿主（E11）；Redis 恢复后下一 tick 自愈；Runbook 说明"短暂失联先看 Worker 日志再下结论" |
| 验收手段 | **用实例页 + 手动触发闭环验收** | 启动 Worker → 实例页 30s 内出现 `role=worker` 在线 → 手动触发一次任务 → 执行历史出现记录 |

### 4.4 测试负责人视角

| 评审项 | 结论 | 说明 |
|---|---|---|
| 后端用例 | **四态矩阵单测** | mock `IInstanceRegistry` 分别返回：worker 在线 / worker 失联 / 仅 api / 空集，断言 `workerStatus` 与计数；挂在既有 `MudAdmin.UnitTests/JobOverviewQueryTests.cs` |
| 契约门禁 | **必须重固化黄金报文** | `JobOverviewVo` 追加字段触发 schema diff；按 `docs/需求说明-01` 契约基线流程更新 |
| 前端用例 | **告警组件四态渲染 + 交互** | 复制命令、跳转实例 Tab、Single 模式措辞；更新 `overview-panel.test.ts` 指标口径 |
| 门禁命令 | **按根 `AGENTS.md` 全套执行** | 后端五套件 + 离线 IntegrationTests；前端 `pnpm lint` / `typecheck` / `test:unit` |

---

## 5. 实施方案

### F1（P0）后端：概览查询补"执行端运行态"投影

**改动点**：`JobOverviewVo`（`JobManagementDtos.cs:109-118`）追加字段；`GetJobOverviewQueryHandler`（`JobOverviewQueryHandler.cs:20-42`）追加构造参数 `IOptions<DeploymentOptions>` 并计算状态。

新增字段（JSON camelCase）：

| 字段 | 类型 | 语义 |
|---|---|---|
| `workerStatus` | `string` | `online` / `offline` / `noRecord` / `undetectable` |
| `workerOnlineCount` | `int` | `role=worker` 且在线的实例数 |
| `instanceRegistry` | `string` | 透出 `Scheduling:InstanceRegistry` 当前值 |
| `useAdoStore` | `bool` | 透出 `Scheduling:UseAdoStore` 生效值（PostConfigure 后口径，见 `SchedulingExtensions.cs:44-51`） |

**计算规则**（读模型内纯函数，`internal static` 便于单测）：

```text
instanceRegistry ≠ "Redis"                → undetectable（单机注册表无跨进程事实）
存在 role=worker 且 online                → online（workerOnlineCount = 满足条件个数）
存在 role=worker 记录但全部 !online       → offline
无任何 role=worker 记录                   → noRecord
```

**不做的事**：
- 不改 `JobInstanceVo`（实例明细结构不动）。
- 不新增 `/monitor/job/status` 端点、不新增权限码（复用 `monitor:job:list`）。
- 不新增配置键：`instanceRegistry` / `useAdoStore` / `Deployment:Profile` 均为既有键的只读透出，`config.manifest.json` 消费方不变。

**契约门禁**：`MudAdmin.ContractTests` 的 OpenAPI schema diff 与黄金报文按既有流程重固化（这是本方案唯一的基线 churn）。

### F2（P0）前端：调度中心页顶"执行端状态告警"与启动引导

**改动点**：新建 `frontend/admin/src/views/monitor/scheduler/components/worker-status-alert.vue`；`index.vue` 在 `Tabs` 上方按需渲染；`scheduler.json`（zh-CN / en-US）新增 `workerStatus` 文案节。

四态渲染策略：

| workerStatus | 展示 | 动作 |
|---|---|---|
| `online` | 不渲染告警条 | — |
| `offline` | `warning`："调度执行端已失联（最后心跳 {time}），定时任务暂停执行" | 「查看实例」→ 切到 `instances` Tab（复用现有 `activeTab`） |
| `noRecord` | `error`："未发现执行端（JobWorker）注册记录，定时任务不会执行" | 启动命令代码块（可复制）+「查看实例」 |
| `undetectable` | `info`："当前为单机实例注册表（Scheduling:InstanceRegistry=Single），无法跨进程检测执行端；生产部署建议配置 Redis 注册表" | 不给"离线"结论 |

启动命令文案（`noRecord` 态，按环境分档，代码块可复制）：

```bash
# 本地开发（backend/ 目录）
dotnet run --project hosts/MudAdmin.JobWorker

# 本地一键编排（Aspire：Api + JobWorker + MySQL/Redis/RabbitMQ）
dotnet run --project hosts/MudAdmin.AppHost
```

生产档：提示启动发布产物 `jobworker/MudAdmin.JobWorker.dll`（`backend/publish.bat` 输出目录），不硬编码部署路径。

**i18n**：`workerStatus` 节 zh-CN / en-US 双语同步；`instance.empty`（`scheduler.json:96`）文案保留不动（空态与告警条语义不同层）。

### F3（P1）概览指标口径修正：主值改"在线执行端"

**改动点**：`overview-panel.vue:58-63` 指标卡。

- 主值：`workerOnlineCount`，标签「在线执行端」，danger 阈值 `=== 0`（红色，配合 F2 告警条形成同一叙事）。
- 副信息：原 `onlineInstances`（含管理端）以 tooltip/说明文字呈现「含管理端共 N 个实例」。
- `JobOverview.onlineInstances` 字段保留（E4 契约不删字段，避免破坏既有消费方）。
- 同步更新 `frontend/admin/src/views/monitor/scheduler/components/__tests__/overview-panel.test.ts`。

### F4（P1）任务列表"未注册"行出路引导

**改动点**：`job-table.vue:335-340`。

- Tag 文案维持「未注册」，Tooltip 复用并扩展 `enum.unregisteredHint`：「未注册（触发/暂停不生效）：请确认执行端（JobWorker）已启动」。
- 任务详情抽屉（`job-detail-drawer.vue`）「执行端注册」行补充同一句说明。
- 纯前端文案改动；`Registered=false` 的数据投影（`JobController.cs:212-218`）已存在，无需后端改动。

### F5（P2）实例页 30 秒自动刷新

**改动点**：`instance-table.vue`。

- `onMounted` 启动 30s 轮询复用 `load()`；`onUnmounted` 清理定时器；手动刷新重置计时起点。
- `index.vue` 的 `destroy-on-hidden`（`index.vue:37`）已保证切 Tab 即销毁组件，页面级无需额外暂停逻辑。
- 不引入全局轮询/SSE（见 4.1 告警范围结论）。

---

## 6. 验收标准

对照 `docs/需求说明-01-系统基础设施.md` §FR-6 与 §8 场景表：

| # | 场景 | 期望 |
|---|---|---|
| A1 | Redis 注册表模式，Worker 正常运行 | 概览 `workerStatus=online`、`workerOnlineCount≥1`；页顶无告警 |
| A2 | Redis 模式，`kill -9` Worker | 租约（90s）过期后页顶出现「已失联」warning，实例页该实例红色离线、心跳时间保留 |
| A3 | Redis 模式，Worker 从未启动 | 页顶出现「未发现执行端注册记录」error + 可复制启动命令 |
| A4 | Worker 优雅停机（Ctrl+C） | 注册表即时摘除，实例页无残留记录；概览 `workerStatus=noRecord` |
| A5 | Single 注册表模式（默认开发态） | 页顶为 `info`「无法检测」，**不得**出现"已失联/未启动"的误报结论 |
| A6 | Worker 全停时查看概览 | 主指标「在线执行端」为 0 且红色；不再出现"在线实例 ≥1"的假象 |
| A7 | 任务列表存在 `registered=false` 行 | Tooltip/详情给出"请确认 JobWorker 已启动"出路文案 |
| A8 | 手动触发闭环 | Worker 启动后 30s 内实例页出现 `role=worker` 在线；手动触发一次任务，执行历史出现记录 |
| A9 | 门禁 | 后端五套件 + 离线 IntegrationTests 全绿；契约基线重固化后 ContractTests 全绿；前端 `pnpm lint` / `typecheck` / `test:unit` 全绿 |

---

## 7. 测试方案

### 后端（`backend/tests/MudAdmin.UnitTests`）

`JobOverviewQueryTests` 新增 `workerStatus` 四态矩阵：

| 用例 | registry mock | 期望 workerStatus |
|---|---|---|
| worker 在线 | `[worker@online, api@online]` | `online`，`workerOnlineCount=1` |
| worker 失联 | `[worker@offline, api@online]` | `offline`，`workerOnlineCount=0` |
| 仅管理端 | `[api@online]` | `noRecord` |
| 空集 | `[]` | `noRecord` |
| Single 注册表 | registry 任意值 + `InstanceRegistry=Single` | `undetectable`（短路，不读实例） |

契约：重固化黄金报文后 `dotnet test tests/MudAdmin.ContractTests` 全绿。

### 前端

- 新增 `worker-status-alert` 组件测试：四态渲染矩阵、复制命令、`viewInstances` 事件、Single 态不含"离线"字样（防误报回归）。
- 更新 `overview-panel.test.ts`：主值 `workerOnlineCount`、danger 阈值、副信息渲染。
- `instance-table` 自动刷新：定时器建立/清理、手动刷新重置（fake timers）。

### 门禁命令

```powershell
# backend/ 下
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests        # 黄金报文重固化后
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
# 离线 IntegrationTests 按 AGENTS.md 过滤器执行

# frontend/ 下
pnpm lint
pnpm typecheck
pnpm test:unit
```

---

## 8. 运维 Runbook（随 F2 文案落库，同步沉淀本文）

### 8.1 可见性前置条件

| 目标 | 必要配置 |
|---|---|
| Api 能看到 Worker 在线状态 | `Scheduling:InstanceRegistry=Redis`（两宿主同值） |
| 管理端写操作（触发/暂停）生效 | `Scheduling:UseAdoStore=true` + `Scheduling:ConnectionString`（共享 QRTZ_* 表） |
| 多实例生产 | `Deployment:Profile=Cluster` 三键齐备（`UseAdoStore` / `InstanceRegistry=Redis` / `Broadcast:Transport=RabbitMQ`），否则拒绝启动 |

### 8.2 启动命令

| 场景 | 命令 |
|---|---|
| 本地开发（`backend/` 目录） | `dotnet run --project hosts/MudAdmin.JobWorker` |
| 本地一键编排（依赖组件 + 两宿主） | `dotnet run --project hosts/MudAdmin.AppHost` |
| 生产 | 启动发布产物 `jobworker/MudAdmin.JobWorker.dll`（`backend/publish.bat` 输出） |

### 8.3 验证步骤（发布/重启后）

1. 打开管理端「监控 → 调度中心 → 实例」：30s 内应出现 `role=worker`、在线、心跳时间刷新。
2. 「任务」页：执行器「执行端注册」为「已注册」，触发按钮可用。
3. 任选一个执行器手动触发，「执行历史」出现一条执行记录。

### 8.4 故障排查

| 现象 | 排查路径 |
|---|---|
| 实例页无 worker 记录 | ① Worker 进程是否启动；② `InstanceRegistry` 是否为 Redis 且两宿主一致；③ Redis 是否可达 |
| worker 显示"已失联" | ① Worker 日志 `logs/worker-.log` 是否有「调度实例心跳异常」；② Redis 侧查键 `scheduling:instances` 与 `scheduling:instance:{InstanceId}`（E12）；③ 心跳写失败不阻断宿主（E11），Redis 恢复后下一 tick 自愈，短暂失联先看日志再下结论 |
| 任务"未注册"、触发报"尚未注册到调度器" | Worker 未启动或未完成注册（`SchedulingExtensions.cs:363`）；按 8.2 启动后重试 |
| 管理操作提示"仅观察" | 内存 JobStore 模式（`UseAdoStore=false`），与执行端是否在线无关（E10）；按 8.1 配置共享 JobStore |

---

## 9. 决策点

| 编号 | 决策 | 建议 | 状态 |
|---|---|---|---|
| D1 | 状态字段挂 `JobOverviewVo` vs 独立 `/monitor/job/status` 端点 | 挂概览：零额外请求、少一个权限点 | **定案：挂概览** |
| D2 | Single 注册表模式的展示策略 | 「无法检测」info，不误报离线 | **定案：undetectable** |
| D3 | 告警展示位置 | 调度中心页顶（四 Tab 共享），不做全站横幅 | **定案：页顶** |
| D4 | 是否引入执行端状态推送（SSE/轮询全局化） | 本期不做；实例页 30s 轮询已覆盖盯守场景 | **定案：本期不做** |

---

## 10. 实施顺序与规模估计

| 阶段 | 内容 | 规模 |
|---|---|---|
| 阶段一 | F1 后端投影 + 单测 + 契约重固化 | 后端 ~2 个文件 + 1 个测试文件，小 |
| 阶段二 | F2 告警组件 + i18n 双语 + F3 指标口径 + F4 文案 | 前端 ~5 个文件 + i18n 2 份 + 3 个测试文件，中小 |
| 阶段三 | F5 自动刷新 + 全量门禁回归 + Runbook 校对 | 小 |

实施约束：遵循根 `AGENTS.md`（新增/删除配置键需同步 `config.manifest.json`——本方案无新增键；注释/文案中文；前后端门禁全绿后交付）。

---

## 11. 实施落地核对（2026-12-07 验收）

| 项 | 状态 | 落地位置 | 验证 |
|---|---|---|---|
| F1 | ✅ | `JobManagementDtos.cs`（`JobWorkerStatus` 常量 + `JobOverviewVo` 四字段）、`JobOverviewQueryHandler.cs`（`ResolveWorkerStatus`）、`Baselines/openapi.baseline.json` | `JobOverviewQueryTests` 四态矩阵 5 例；`MudAdmin.ContractTests` 140 例（net10.0 / net11.0 双 TFM 全绿） |
| F2 | ✅ | `worker-status-alert.vue`、`index.vue`（页顶 + `viewInstances` 联动）、`scheduler.json` zh-CN / en-US `workerStatus` 节 | `worker-status-alert.test.ts` 5 例（四态渲染、心跳时间、复制命令、`viewInstances`、Single 不得出现"离线/启动命令"）；`scheduler/__tests__/index.test.ts` 2 例（online 不渲染、offline → 切实例 Tab） |
| F3 | ✅ | `overview-panel.vue` 主值 `workerOnlineCount` + 「含管理端共 N 个实例」副信息，`danger` 仅在有跨进程事实时置红 | `overview-panel.test.ts` 6 例（口径、副信息、Redis 全停标红、Single 不假红） |
| F4 | ✅ | `job-table.vue` Tag Tooltip 复用 `enum.unregisteredHint`；`job-detail-drawer.vue`「执行端注册」行同文案 | 纯文案，`check-i18n` 通过 |
| F5 | ✅ | `instance-table.vue`：`onMounted` 加载后起 30s 轮询、`onUnmounted` 清理、手动刷新重置计时、轮询异常保留快照 | `instance-table.test.ts` 3 例（fake timers：建立 / 清理 / 重置） |
| 文档 | ✅ | `docs/需求说明-01-系统基础设施.md` FR-6.13 / FR-6.14 + 验收补充 + §8「调度执行端未启动」期望行为 | 与本文四态口径一致 |

**验收过程中修复的缺陷**

| # | 缺陷 | 影响 | 处置 |
|---|---|---|---|
| 1 | `index.vue` 模板外层 `div` 缺失闭合标签（`Element is missing end tag`） | P0：调度中心页 SFC 编译失败，页面无法加载（`vue-tsc` 不校验标签结构，单测未覆盖该页） | 重排模板结构并新增 `scheduler/__tests__/index.test.ts` 页面级用例，防止再次回归 |
| 2 | `instance-table.vue` 轮询直接 `void load()`，`load()` 无 catch | 单次网络异常产生未处理 Promise 拒绝，且首屏失败时计时器不启动，盯守失效 | `load()` 内兜底保留上一次快照（错误提示仍由请求层 `errorMessageMode` 给出），计时器无条件建立 |

**一致确认**：未改 `JobInstanceVo`、未新增端点/权限码/配置键，`config.manifest.json` 无需变更；`OnlineInstances` 历史口径字段保留。
