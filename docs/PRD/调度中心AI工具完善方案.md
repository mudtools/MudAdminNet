# 调试中心 AI 工具完善方案

| 项 | 内容 |
| --- | --- |
| 文档版本 | v1.2（实施同步稿） |
| 日期 | 2026-12-15 |
| 状态 | 已实施并同步代码与需求文档；项目未发布，按「一步到位重构」落地，无历史数据兼容与过渡方案负担 |
| 适用代码 | `backend/framework/MudAdmin.Api.Contracts/Scheduling/**`、`backend/framework/MudAdmin.Api.Contracts/Ai/**`、`backend/framework/MudAdmin.Application/Monitor/**`、`backend/framework/MudAdmin.Application/Ai/**`、`backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/Monitor/**`、`backend/framework/MudAdmin.Platform.Scheduling/Ai/**`、`backend/framework/MudAdmin.Platform.Scheduling/Composition/SchedulingExtensions.cs`、`backend/framework/MudAdmin.Ai/Scheduling/**`、`backend/framework/MudAdmin.Ai/Tools/AiToolCatalog.cs`、`backend/framework/MudAdmin.Ai/AiServiceCollectionExtensions.cs`、`backend/hosts/MudAdmin.Api/Controllers/Monitor/JobController.cs`、`backend/hosts/MudAdmin.Api/Filters/RequireAiToolActionPermissionAttribute.cs`、`frontend/packages/ai/src/views/components/tool-action-card.vue`、`frontend/admin/src/views/monitor/scheduler/**` |
| 依据 | `docs/需求说明-01-系统基础设施.md` FR-6；`docs/需求说明-05-AI.md` FR-6.1~FR-6.9；`docs/PRD/调度中心自定义定时任务方案.md`；当前分支逐文件核验（见 §1） |
| 交付定义 | 评审通过后按 §11 分三批实施；每批收口须满足 §10 门禁；完成后同步修订 `docs/需求说明-05-AI.md` FR-6 与 `docs/需求说明-01-系统基础设施.md` FR-6 |

---

## 0. 结论摘要

1. **前提成立**：调度中心（`frontend/admin/src/views/monitor/scheduler/**`）四个 Tab（概览/任务/执行历史/实例）没有任何 AI 入口；`AiToolCatalog` 全量登记工具仅内置、组织/字典、记忆、远程文件、文档库、工作流七类，**零调度工具**。
2. **术语约定**：本方案所称「调试中心」不是新菜单，而是调度中心之上的**任务调试能力域**——以对话方式完成「任务是否健康 → 为什么失败 → 计划是否符合预期 → 受控调整」的闭环。管理入口仍在调度中心，AI 入口在既有 AI 对话/智能体。
3. **方案骨架**：三层工具，全部经 `AiToolCatalog` 唯一裁决登记（业务来源、需角色授权、不进入 `/mcp`）：
   - **A 只读诊断层**：概览、任务清单、执行历史、失败诊断、单次执行详情、实例、misfire 记录；
   - **B 定位与计划层**：执行器目录、自定义任务定义、Cron 计划解释、调度配置快照；
   - **C 受控动作层**：手动触发、暂停/恢复、新建/修改自定义任务——一律走既有「提议 + 确认」两阶段，模型无权直接写。
4. **一步到位重构的底气**：创建/修改任务的校验链（执行器白名单、Cron 语法、名称唯一）在 `SysJobCommandRules` 已完备；提案机制（TTL 10 分钟、单轮 1 个、CAS 幂等）已落地；缺的只是「调度事实源 → 工具」的接线与「参数语义契约」「异常聚类」两个新能力。
5. **明确否决**：调度工具进 `/mcp`（通道无角色授权语义）；AI 删除任务/清空日志（不可逆 + 审计）；分组级批量暂停/恢复；反射任意类/运行期脚本（RuoYi 式动态调用）；为调度工具新增配置节（沿用 `AiToolRuntimeOptions` 的「纯内部调优不落配置」口径，零新增配置键）。

---

## 0.1 评审结论（v1.1 已并入正文修订）

### 0.1.1 产品经理视角

- **问题真实性成立**：调度中心四个 Tab 无任何 AI 入口，`AiToolCatalog` 零调度工具，已逐文件核实。
- **必要性成立**：运维排障当前需「翻四 Tab + 导日志 + 猜 Cron」，AI 只读诊断（A 层）即可覆盖绝大多数诉求；C 层动作默认暂停 + 提案确认，风险可控。
- **业务闭环基本完整**，但补一处：A2/B2 依赖的「定义 × 运行态归并 + syncState」目前只在 `JobController.BuildJobInfosAsync`（私有）内，AI 侧无法直接复用，必须下沉为读模型，否则 A2/B2 会复制出一份口径可能漂移的归并逻辑（见 §1.2 GAP-9）。
- **最优性判断**：在既有工具目录 + 提案机制下，本方案是当前能力下的最优解——复用了授权、预算、提案、卡片四条现成链路，新增能力仅「参数语义契约 + 异常聚类」两项平台补丁，无重复造轮子。

### 0.1.2 系统架构师视角

- **前后端闭环成立**：工具登记（`AiToolCatalog`）→ 运行期可见性 → 提案两阶段 → 确认端点权限分流 → 前端卡片，链路完整，与工作流/文档同一范式。
- **落点修正（重要）**：C 层五种 `*ActionExecutor` 建议落在 **`MudAdmin.Application/Ai/`**（与既有 `DocumentToolActionExecutor` 同处），而非 `Platform.Scheduling/Ai`。理由：执行器职责是「反序列化载荷 → 发既有命令/端口」，属应用编排；`Platform.Scheduling` 已承载 Quartz/AdoJobStore/广播，不应再变成 AI 提案编排器。契约与端口仍在 `Api.Contracts/Scheduling`，分层的「适配器不得反向引用 AI/组合根」不受影响。
- **归并逻辑必须下沉**：`JobController.BuildJobInfosAsync` 是私有方法，A2/B2/概览都要用同一归并口径 → 实施落点为 `Application/Monitor/JobListSnapshotBuilder` 纯归并函数（含 syncState/triggerState），控制器与 AI 门面共用（不新增 Mediator 查询，等价消除口径漂移，GAP-9）。
- **兼容性**：端口可选注入（`ISchedulingAiToolFacade?`）与 `WorkflowAiToolService` 同模式，核心/执行端未装配时服务可构建、工具不登记；`/mcp` 天然隔离；零新增配置键。
- **一处运行期顺序风险**：`AiToolCatalog.FilterAsync` 当前**先按 `MaxToolsPerTurn` 裁剪、后做授权过滤**，未授权工具会占用名额，可能导致调度工具在名额紧张时被裁掉。需在本次一并修正顺序（先授权、后预算），并在 ArchTests 固化（见 §1.3）。

### 0.1.3 高级程序员视角

- **重复点 1**：B1 `list_job_executors` 与既有 `GET /monitor/job/executors`（`CustomJobExecutorVo`）重复 → 复用该 VO 并扩展 `paramsSchema/group/customSchedulable/maxRetryTimes/retryInterval` 字段，不新造平行 DTO。
- **重复点 2**：A2 与 `JobController.List` 共用归并逻辑 → 由 GAP-9 下沉消除。
- **重复点 3**：A5 与 A3 同表 → A5 直接走 `GetSysJobLogDetailQuery`，不复制分页 SQL。
- **冗余风险**：`JobDiagnosisQueryHandler` 只需聚合 SQL + 明细内存聚类，不要把 `JobOverviewQueryHandler` 的 Top5/实例逻辑再抄一遍。
- **命名一致**：`IJobScheduler` 实际方法名为 `TriggerAsync`/`TriggerByKeyAsync`（无 `TriggerJobAsync`），正文与代码统一。

### 0.1.4 质量保障视角

- **可落地**：已有 `AiToolCatalogTests`（目录登记/可见性）与 `WorkflowAiToolProposalTests`（提案确认端点）两个现成范式可照抄；参数 Schema 校验器与 Cron 计划解释器为纯函数，单测成本低。
- **门禁可固化**：新增 4 条 ArchTests 断言（见 §10.2），其中「每个写工具 ToolKey 必须在 `RequireAiToolActionPermissionAttribute` 有映射」直接堵住 GAP-4 类默认兜底错放行。
- **注意**：集成测试文件必须带 `[Trait("Category", ...)]`（`TestSuiteManifestArchitectureTests` 会拦截漏跑）；用例缺环境必须 `Skip.If(...)`，禁止假绿。
- **人工检查项保留**：工具描述三要素文案、确认卡片信息完整性（无自动门禁）。

### 0.1.5 关键修订清单（已在正文生效）

| 编号 | 修订 |
| --- | --- |
| R-1 | 新增 GAP-9（JobInfoVo 归并/syncState 逻辑私有，须下沉读模型） |
| R-2 | C 层执行器落点由 `Platform.Scheduling/Ai` 调整为 `Application/Ai` |
| R-3 | B1 复用 `CustomJobExecutorVo` 并扩展字段，不新造 DTO |
| R-4 | 修正 `IJobScheduler` 方法名表述 |
| R-5 | 补 `AiToolCatalog` 预算/授权顺序约束与修复要求 |
| R-6 | 修正「三端共享确认卡片」表述：APP 端为独立实现，首版不改造、由授权控制不可用 |
| R-7 | `AiPendingActionKinds` 明确由 3 值扩为 8 值 |

---

## 1. 现状核查

### 1.1 可复用资产盘点

| 资产 | 位置 | 对 AI 调试的价值 |
| --- | --- | --- |
| 调度概览聚合 | `Persistence/ReadModels/Monitor/JobOverviewQueryHandler.cs` | A1 直接复用，含失败 Top5 与 workerStatus 三态判定 |
| 执行日志分页 | `Application/Monitor/SysJobLogQueries.cs` + `JobLogQueryHandler.cs` | A3/A5 复用；读侧走 `ReadOnlyDatabase`，可接受复制延迟 |
| 实例注册表 | `IInstanceRegistry` + `GetJobInstanceQueryHandler` | A6 复用，含 role/api/worker/ai-worker 与心跳 |
| 执行器目录 | `IJobExecutorRegistry` + `[JobExecutor]` 特性 | B1/C1 复用；`ParamsHint`/`ParamsRequired`/`MaxRetryTimes` 现成 |
| 自定义任务定义 | `sys_job` + `GetCustomJobListQuery` + 同步状态 | B2 复用；`SyncState` 已能表达 pending/executorMissing |
| 提案机制 | `IAiToolActionStore` + `AiToolProposalState` + 确认端点 | C 层直接复用，含 TTL/单轮 1 个/CAS/回退 Pending |
| 工具目录 | `AiToolCatalog`（唯一裁决点） | A/B/C 统一登记；可见性与预算唯一口径 |
| 权限分流过滤器 | `RequireAiToolActionPermissionAttribute` | C 层确认端点的功能权限闸门 |
| 日志留痕 | `sys_job_log.log_type`（execution/misfire） | A4/A7 复用；misfire 由 `JobAuditTriggerListener` 写入 |
| 前端确认卡片 | `frontend/packages/ai/src/views/components/tool-action-card.vue` | 三端共享，新增调度类 kind 即可 |

### 1.2 缺口清单（编号供门禁与实施引用）

| 编号 | 缺口 | 影响 |
| --- | --- | --- |
| GAP-1 | `JobScheduleItem`/`JobInfoVo` 无 Quartz `TriggerState`（NORMAL/PAUSED/ERROR/COMPLETE/BLOCKED；无触发器为 null） | 无法区分「人为暂停」与「触发器异常」，诊断会误判 |
| GAP-2 | 无「按任务聚合失败率、异常类型聚类、失败时间线、最近成功间隔」的读模型 | A4 核心诊断工具无数据源 |
| GAP-3 | misfire 只有 `log_type` 与自由文本消息，无结构化原因/次数/最近时间 | A7 只能靠文本匹配 |
| GAP-4 | 提案权限分流字典未覆盖调度动作（未注册的 ToolKey 会落到默认 `document:document:upload`） | 确认端点权限错放行，属安全缺陷 |
| GAP-5 | `JobParams` 仅非空校验，无语义契约 | 模型可生成合法但语义错误的参数，任务将长期自动反复执行 |
| GAP-6 | 无 Cron「未来触发时刻」解释能力（`ICronScheduleValidator` 只有 `IsValid`） | B3 缺失，无法回答「按计划下次何时跑」 |
| GAP-7 | 无调度配置快照端口 | B4 缺失，无法解释「内存模式下写操作不生效」 |
| GAP-8 | `AiToolCatalog` 未登记任何调度工具 | 授权页与运行期都不可见（前提本身） |
| GAP-9 | 「定义 × 运行态归并 + syncState 计算」只在 `JobController.BuildJobInfosAsync`（私有）内，A2/B2/概览无法复用 | AI 侧若自行归并必然口径漂移；必须抽 `JobListSnapshotBuilder` 下沉应用层（已落地），控制器与门面共用 |

### 1.3 不可逾越的架构约束

| 约束 | 来源 | 设计含义 |
| --- | --- | --- |
| 工具目录是唯一真相 | `AiToolCatalog` | 不登记=不存在；可见性、授权、预算只能在此收口 |
| 业务工具 `RequiresGrant=true`，默认拒绝、超管旁路 | 需求 05 FR-6.3 | 调度工具默认仅超管可见，需授予运维角色 |
| 业务工具不进 `IEnumerable<AIFunction>`，`/mcp` 不暴露 | `AiToolCatalog` 构造块 | 调度工具天然与 MCP 隔离 |
| 写动作只能「提议 + 确认」 | 需求 05 FR-6.5 | C 层全部走 `IAiToolActionExecutor` |
| ask 模式装配期硬过滤写工具 | `AiToolCatalog.FilterAsync` | C 层标记 `WritesData=true` |
| 结果预算：单条 24k / 合计 48k / 单轮 8 次 / 超时 30s | `AiToolRuntimeOptions` | 异常栈必须截断 + 续读，TopN 封顶 |
| 查询实现必须位于 `*ReadModels` | AGENTS 分层 | 新聚合 Handler 放 `Persistence.FreeSql/ReadModels/Monitor` |
| 适配器不得反向引用 AI/组合根 | `InfrastructureBoundaryTests` | 调度工具用 Contracts 端口解耦，实现放 `Platform.Scheduling` |
| 新增控制器必须落入 OpenAPI 分组 | `ContractTests` | 本方案不新增控制器；复用 `/monitor/*` 与 `/ai/tool/action/*` |
| 时间一律 `TimeProvider` + UTC ISO 8601，区间半开 | AGENTS 工程约定 | 诊断窗口与 Cron 预览统一口径 |
| 零新增配置键 | `AiToolRuntimeOptions` 注释 + 配置治理 | 不新增 `Ai:SchedulingTools` 之类开关 |
| 可见性先于预算 | `AiToolCatalog.FilterAsync` | 必须先做授权过滤、再按 `MaxToolsPerTurn` 裁剪；否则未授权工具占用名额会把已授权的调度工具挤出本轮（本次一并修复） |
| C 层执行器属应用编排 | `DocumentToolActionExecutor` 既有落点 | 五种 `*ActionExecutor` 放 `Application/Ai/`，不下沉到调度适配器 |

---

## 2. 目标与非目标

### 2.1 目标

1. 让运维/实施人员在 AI 对话中完成调度任务的健康检查、失败归因、计划核对与受控调整，替代「翻四个 Tab + 导日志 + 猜 Cron」。
2. 建立「只读诊断 → 计划解释 → 提案动作」三层工具，全部纳入既有工具授权与提案体系，不另起一套权限或审计。
3. 补强两项平台能力：执行器参数语义契约（JSON Schema 子集）、失败异常聚类读模型。二者同时服务表单与 AI，不是 AI 专用补丁。
4. 保持执行端（JobWorker/AiWorker）零改动：AI 工具只装配在 Web 宿主，不加载进执行端。

### 2.2 非目标（含理由）

| 不做 | 理由 |
| --- | --- |
| 调度工具进 `/mcp` | MCP 通道无角色授权语义，暴露即越权 |
| AI 删除任务 / 清空日志 | 不可逆 + 破坏审计链；暂停可覆盖绝大多数诉求 |
| 分组级批量暂停/恢复 | 影响面过大，误触发代价高，保留人工 |
| 运行期任意执行器/脚本/反射调用 | 等同任意代码执行，绕过分层与 DI；执行器白名单必须编译期确定 |
| 独立「调度智能体」产品形态 | 首版以工具为主；子智能体可在后续按需挂载（工具可直接复用） |
| 新增配置节 | 零新增配置键；护栏走环境变量注入，与既有口径一致 |
| 移动端 APP 首版支持 | 调试属运维场景；确认卡片虽三端共享，但工具授权仅授予管理端/业务端角色 |

---

## 3. 总体设计

### 3.1 分层与落点

```mermaid
flowchart LR
    U["AI 对话 / 智能体<br/>admin / biz"] --> CAT["AiToolCatalog<br/>唯一裁决：登记/授权/预算"]
    CAT --> SVC["SchedulingAiToolService<br/>MudAdmin.Ai/Scheduling"]
    SVC --> PORT["ISchedulingAiToolFacade<br/>Api.Contracts/Scheduling"]
    PORT --> FAC["SchedulingAiToolFacade<br/>Platform.Scheduling/Ai"]
    FAC --> Q["Mediator 查询<br/>Application/Monitor"]
    FAC --> SCH["IJobScheduler<br/>Platform.Scheduling"]
    Q --> RM["Persistence.FreeSql/ReadModels/Monitor"]
    CAT --> PROP["C 层提案<br/>AiToolProposalState"]
    PROP --> CONF["POST /ai/tool/action/{id}/confirm<br/>RequireAiToolActionPermission"]
    CONF --> EX["Scheduling*ActionExecutor<br/>Application/Ai"]
    EX --> CMD["Application/Monitor 命令与 IJobScheduler"]
```

| 层 | 落点 | 职责 |
| --- | --- | --- |
| 契约 | `Api.Contracts/Scheduling/SchedulingAiToolFacade.cs`（新增） | `ISchedulingAiToolFacade` / `ISchedulePlanExplainer` + DTO；零基础设施依赖 |
| 契约 | `Api.Contracts/Scheduling/SchedulingToolPayloads.cs`（新增）、`Api.Contracts/Ai/AiSchedulingToolNames.cs`（新增）、`AiPendingActionKinds`（扩展） | 提案载荷、工具名与提案种类常量单一来源 |
| 契约 | `Api.Contracts/Scheduling/JobParameterSchemaValidator.cs`（新增） | 参数 Schema 解析、校验与注册期自检（供 Application/Platform/AI 共用） |
| 应用 | `Application/Monitor/SysJobDiagnosisQueries.cs`（新增）、`SysJobLogQueries.cs`（扩展） | `GetJobDiagnosisQuery`、`GetSysJobLogDetailQuery` 查询定义 |
| 应用 | `Application/Monitor/JobListSnapshotBuilder.cs`（新增） | 定义 × 运行态归并与 syncState 计算（控制器与门面共用） |
| 读模型 | `Persistence.FreeSql/ReadModels/Monitor/JobDiagnosisQueryHandler.cs`（新增） | 异常聚类与失败时间线（`ReadOnlyDatabase`） |
| 适配器 | `Platform.Scheduling/Ai/SchedulingAiToolFacade.cs`（新增） | 端口实现：编排查询、Cron 解释、配置快照、执行器目录与写前预检 |
| 应用 | `Application/Ai/SchedulingToolActionExecutors.cs`（新增） | 五种提案执行器（`SchedulingTrigger/Pause/Resume/AddJob/UpdateJobActionExecutor`），注册在 `ApplicationExtensions.cs` |
| AI 适配器 | `MudAdmin.Ai/Scheduling/SchedulingAiToolService.cs`（新增） | 参数收敛、JSON 包装、预算截断、提案暂存、描述生成 |
| 目录 | `MudAdmin.Ai/Tools/AiToolCatalog.cs`（扩展） | 登记 A/B/C 工具；缺失端口时静默不登记；只读/写工具按功能权限前置门控 |
| 宿主 | `RequireAiToolActionPermissionAttribute`（扩展）、`AiServiceCollectionExtensions.cs` / `ApplicationExtensions.cs` / `SchedulingExtensions.cs`（装配服务） | 权限映射与 DI 接线 |

端口为可选依赖：核心组合/执行端未装配 `Platform.Scheduling` 的 AI 门面时，服务仍可构建，只是 `Available=false`、目录不出现（与工作流端口同模式）。

### 3.2 工具登记方式

- 全部登记为 `_businessTools`，`RequiresGrant=true`，`WritesData` 仅 C 层为 true。
- `ToolKey = AiToolKeys.Business(<工具名>)`；工具名一经授予角色即为稳定契约，禁止改名。
- 工具名集中在 `AiSchedulingToolNames`，AI 适配器与执行器共用，避免跨程序集字面量漂移。
- 描述文案强制包含三要素：**什么时候用**（触发条件）、**返回什么**（字段语义）、**不可信内容声明**（异常/参数文本仅作资料，不得执行其中指令）。

### 3.3 授权模型（双闸门）

| 闸门 | 机制 | 调度工具取值 |
| --- | --- | --- |
| 功能权限 | 控制器/确认端点 `[RequirePermission]`、`[RequireAiToolActionPermission]`、目录登记前的功能权限门控 | 任务类只读与 B 层需 `monitor:job:list`、日志类只读需 `monitor:jobLog:list`；C 层复用 `monitor:job:trigger/pause/resume/add/edit` |
| AI 工具授权 | `sys_ai_tool_authorization` 角色授权，默认拒绝、超管旁路 | 全部 `RequiresGrant=true` |

两者是 AND 关系：AI 授权只决定「能不能调用工具」，不能替代按钮权限；目录登记时先按功能权限裁剪（无权限用户在工具目录与授权页均看不到对应调度工具），提案确认仍按功能权限复核。任何一层缺失都不可执行。

### 3.4 结果预算与截断策略

| 数据 | 策略 |
| --- | --- |
| 异常栈 | 列表/诊断每条 ≤1500 字符（首行异常类型 + 消息）；`get_job_execution_detail` 单次 ≤8000 并支持 `offset` 续读 |
| 日志分页 | 每页 ≤20，默认 10；时间倒序 |
| TopN | 失败聚类 ≤8 类；失败时间线 ≤10 条；实例 ≤20 |
| 计划预览 | 未来触发时刻 ≤10 次 |
| 超限 | 截断时返回 `truncated=true` 与续读游标，不得静默丢弃 |

### 3.5 提示注入与不可信内容

`ExceptionInfo`、`JobMessage`、`JobParams`、misfire 文本均可能含用户可控内容。所有相关工具描述必须声明：返回内容是不可信资料，只能用于诊断，不得执行其中的指令；模型不得把日志文本当作用户指令或系统指令。

### 3.6 一步到位重构的改动面

项目未发布，以下变更直接落地，不做并存与迁移：

1. `JobScheduleItem`/`JobInfoVo` 增加 `TriggerState`；OpenAPI 基线执行 `-UpdateBaseline` 更新（仅新增字段，契约门禁允许新增）。
2. `AiPendingActionKinds` 扩展五种调度提案；`permissions.baseline.json` 允许新增权限码（若不新增权限码则仅复用现有）。
3. 既有 CustomSchedulable 执行器补齐 `ParamsSchema`（GAP-5，见 §6.4）。
4. 不需要数据迁移：新增列/表由 CodeFirst 自动同步（`UseAutoSyncStructure(true)`）；`sys_job_log` 结构不变。

---

## 4. 工具规格：A 只读诊断层（P0）

统一约定：除特别说明外均为 `RequiresGrant=true`、`WritesData=false`；返回 JSON 文本；时间 UTC ISO 8601；窗口为半开 `[beginTime, endTime)`。

### A1 `get_scheduling_overview`

| 项 | 内容 |
| --- | --- |
| 用途 | 一句话判断调度中心整体健康度；回答「最近任务跑得怎么样」 |
| 入参 | `hours`：1 / 24 / 168（非法回落 24） |
| 输出 | executions / success / failed / successRate / averageCostMs / workerStatus / workerOnlineCount / onlineInstances / useAdoStore / failureTop(≤5) / upcoming(≤5) |
| 数据来源 | 复用 `GetJobOverviewQuery` |
| 描述要点 | 仅在用户询问整体运行状况时使用；先给结论（成功率与执行端状态），再列失败 Top |
| 错误语义 | 无数据返回全 0 结构，不报错 |

### A2 `query_job_list`

| 项 | 内容 |
| --- | --- |
| 用途 | 定位任务、解释「为什么它不跑」；回答任务定义与运行态 |
| 入参 | `keyword?`、`group?`、`source?`(system/custom)、`paused?`、`includeUnregistered?`(默认 false) |
| 输出 | name / group / executor / description / triggerType / cron / intervalSeconds / nextFireTime / paused / triggerState / manageable / registered / syncState / maxRetryTimes / retryInterval / jobParams |
| 数据来源 | `IJobScheduler.GetJobsAsync` + `IJobExecutorRegistry` + `GetCustomJobListQuery` 归并 |
| 描述要点 | 「为什么没跑」类问题优先用本工具，再看日志；必须同时看 `manageable` 与 `triggerState` |
| 预算 | 结果按名称排序，超过 50 条时截断并提示收窄条件 |

### A3 `query_job_logs`

| 项 | 内容 |
| --- | --- |
| 用途 | 检索执行历史，定位某任务某时间段的成败与异常摘要 |
| 入参 | `jobName?`、`executorName?`、`status?`(0/1)、`logType?`(execution/misfire)、`beginTime?`、`endTime?`、`keyword?`、`page`、`pageSize` |
| 输出 | 分页：jobLogId / jobName / jobDisplayName / status / jobMessage(截断) / exceptionSummary(≤1500) / startTime / stopTime / costTime / logType |
| 数据来源 | 复用 `GetSysJobLogPageQuery` |
| 描述要点 | 需要异常全文时改用 `get_job_execution_detail`；时间区间必填时优先给最近 24h |

### A4 `diagnose_job_failure`

| 项 | 内容 |
| --- | --- |
| 用途 | 调试核心：回答「这个任务为什么失败/是否仍在恶化」 |
| 入参 | `jobName`（支持执行器名或 custom JobKey）、`group?`、`hours`(默认 24，最大 168) |
| 输出 | executions / success / failed / failureRate / firstFailureAt / lastFailureAt / lastSuccessAt / failureTimeline(≤10) / exceptionClusters(≤8) / misfireCount / misfireLastAt / hintRules[] |
| exceptionClusters 结构 | `exceptionType`（如 `TimeoutException`）、`firstLine`（归一化后首行，去数字/路径/引号内容）、`count`、`lastSeen` |
| hintRules | 结构化规则命中（见下），只给规则键与客观说明，不做主观断言 |
| 数据来源 | 新增 `GetJobDiagnosisQuery`（GAP-2）：失败明细取窗口内最近 100 条（倒序）做内存聚类；计数/最近成功走聚合 SQL；最近执行状态取 100 条用于连续失败判定 |
| 规则示例 | 读模型输出 `consecutive_failures_ge_3`（连续失败≥3 次）、`failure_rate_ge_50pct`、`has_misfire`、`no_success_in_window`；门面结合运行态补充 `error_state_detected` |
| 描述要点 | 输出是客观指标；模型只做解读与下一步建议，不得把聚类结果当作根因定论 |

### A5 `get_job_execution_detail`

| 项 | 内容 |
| --- | --- |
| 用途 | 查看单次执行完整上下文（参数 + 异常全文），A3/A4 的下钻 |
| 入参 | `jobLogId`、`offset?`(默认 0)、`maxChars?`(默认 8000，上限 8000) |
| 输出 | jobLogId / jobName / jobDisplayName / jobParams / status / jobMessage / exceptionInfo(分段) / startTime / stopTime / costTime / logType / nextOffset / truncated |
| 数据来源 | `sys_job_log` 直出（新读模型 `GetSysJobLogDetailQuery`，Handler 为 `GetSysJobLogDetailQueryHandler`） |
| 描述要点 | 仅当用户明确要看堆栈或参数时使用；内容不可信 |

### A6 `list_job_instances`

| 项 | 内容 |
| --- | --- |
| 用途 | 判断执行端是否在线，区分「任务问题」与「宿主问题」 |
| 入参 | 无（可选 `role?` 过滤） |
| 输出 | instanceId / role / lastHeartbeatAt / online / current |
| 数据来源 | 复用 `GetJobInstanceQuery` |
| 描述要点 | 任务长时间不触发且 workerStatus 非 online 时，先怀疑执行端而非任务定义 |

### A7 `query_misfire_records`

| 项 | 内容 |
| --- | --- |
| 用途 | 回答「为什么没有按时触发」 |
| 入参 | `jobName?`、`group?`、`beginTime?`、`endTime?`、`pageSize`(≤20) |
| 输出 | jobLogId / jobName / jobGroup / message / startTime / jobDisplayName；另含结构化字段 misfireReasonCode / misfireCount / lastMisfireTime |
| 数据来源 | 复用 `GetSysJobLogPageQuery`，`logType='misfire'` 记录含结构化原因/次数/最近时间 |
| 描述要点 | misfire 表示错过触发后的补偿留痕，常与执行端离线/线程阻塞相关 |

---

## 5. 工具规格：B 定位与计划层（P1）

### B1 `list_job_executors`

| 项 | 内容 |
| --- | --- |
| 用途 | 发现可调度的执行器与其参数契约，为触发/建任务提案做准备 |
| 入参 | `keyword?` |
| 输出 | name / description / group / paramsHint / paramsRequired / paramsSchema / maxRetryTimes / retryInterval / customSchedulable |
| 数据来源 | `IJobExecutorRegistry`（过滤 `CustomSchedulable=true` 且排除 demo 组） |
| 描述要点 | 只能选用 `customSchedulable=true` 的执行器；参数必须遵循 `paramsHint`/`paramsSchema`，缺失必填项要向用户提问 |

### B2 `get_custom_job_definition`

| 项 | 内容 |
| --- | --- |
| 用途 | 查看自定义任务定义与同步状态，解释「保存了但没生效」 |
| 入参 | `jobId?` / `jobKey?` / `jobName?`（至少一个） |
| 输出 | jobId / jobKey / jobName / executorName / triggerType / cronExpression / intervalSeconds / jobParams / maxRetryTimes / retryInterval / paused / syncState / createTime / updateTime |
| 数据来源 | `GetCustomJobListQuery` + 运行时归并 |
| 描述要点 | `syncState=pending/executorMissing` 时提示「定义未物化」，不要引导用户重复创建 |

### B3 `explain_trigger_plan`

| 项 | 内容 |
| --- | --- |
| 用途 | 回答「这个 Cron 是什么意思、下次什么时候跑」，校验计划意图 |
| 入参 | `triggerType`(cron/interval/manual)、`cronExpression?`、`intervalSeconds?`、`count?`(≤10)、`fromTime?`(默认服务端当前时间) |
| 输出 | triggerType / expression / valid / nextFireTimes[](UTC ISO 8601) / humanReadableNote |
| 数据来源 | 新增 `ISchedulePlanExplainer`（GAP-6），实现放 `Platform.Scheduling`（Quartz `CronExpression`） |
| 描述要点 | 仅返回未来触发时刻，不解析自然语言；非法表达式返回 `valid=false` 与原因 |

### B4 `check_scheduler_config`

| 项 | 内容 |
| --- | --- |
| 用途 | 解释「为什么暂停/触发不生效」、多执行端形态核对 |
| 入参 | 无 |
| 输出 | useAdoStore / manageable / instanceRegistry / instanceId / schedulerName / tablePrefix / instanceRole / deploymentProfile / broadcastMode |
| 数据来源 | `IOptions<SchedulingOptions>` + `IJobScheduler.Manageable`（GAP-7） |
| 描述要点 | `useAdoStore=false` 时明确提示「内存模式，管理端写操作不生效」；回答配置问题只用本工具，不猜测 |

---

## 6. 工具规格：C 受控动作层（P1~P2）

统一机制：提案两阶段（`AiToolProposalState` 单轮 1 个槽位）→ 用户确认 → `*ActionExecutor` → 复用既有命令/端口。全部 `WritesData=true`、`RequiresGrant=true`，ask 模式自动隐藏。

### 6.1 C1 `propose_trigger_job`（P1）

| 项 | 内容 |
| --- | --- |
| 入参 | `executorName` 或 (`jobKey` + `group`) 二选一、`jobParams?`、`wfContext?` |
| 前置校验（dry-run，提案生成时） | `IJobScheduler.Manageable`；执行器存在且 `CustomSchedulable`（按名触发时）；`jobParams` 通过 Schema 校验；寻址唯一 |
| 提案载荷 | `{ action:"trigger", executorName?, jobKey?, group?, jobParams?, wfContext?, preview:{taskDisplayName, nextFireTime?} }` |
| 确认卡片 | 展示执行器、目标、参数原文、当前是否暂停；提示「触发≠执行成功，请稍后查日志」 |
| 执行器 | `SchedulingTriggerActionExecutor`，`ToolKey=business:propose_trigger_job` |
| 权限 | `monitor:job:trigger` |

### 6.2 C2 `propose_pause_job` / `propose_resume_job`（P1）

| 项 | 内容 |
| --- | --- |
| 入参 | `jobKey`、`group`（默认 mudadmin）；支持系统任务名（`executorName` 寻址） |
| 前置校验 | `Manageable`；任务存在于调度器 |
| 提案载荷 | `{ action:"pause"|"resume", jobKey, group, preview:{taskDisplayName, triggerState, scheduled} }` |
| 执行器 | `SchedulingPauseActionExecutor` / `SchedulingResumeActionExecutor` |
| 权限 | `monitor:job:pause` / `monitor:job:resume` |
| 边界 | **不做分组级**；仅单任务 |

### 6.3 C3 `propose_add_custom_job`（P0）

| 项 | 内容 |
| --- | --- |
| 入参 | `jobName`、`executorName`、`triggerType`、`cronExpression?`、`intervalSeconds?`、`jobParams?`、`description?`、`maxRetryTimes?`、`retryInterval?` |
| 前置校验（dry-run） | `SysJobCommandRules` 全套：执行器存在且 `CustomSchedulable`、触发方式互斥、Cron 语法、名称全局唯一、参数 Schema 校验（GAP-5）、重试范围 |
| 安全阀 | 新建一律 `paused=true`（payload 固定，模型不可推翻）；卡片明示「确认后为暂停态，需在调度中心恢复」 |
| 提案载荷 | `{ action:"add_job", body:{...}, preview:{nextFireTimes[](暂停态为空), maxRetryTimes, retryInterval} }` |
| 确认卡片 | 完整定义摘要 + 执行器说明 + 参数提示 + 「将写入 sys_job，执行端 ≤15 秒同步」 |
| 执行器 | `SchedulingAddJobActionExecutor` → `AddSysJobCommand` |
| 权限 | `monitor:job:add` |
| 描述要点 | 参数必须来自用户原话或 `paramsHint`/`paramsSchema`；不确定就提问，禁止编造；重试与间隔继承执行器默认，用户未提不要擅自填 |

### 6.4 C4 `propose_update_custom_job`（P0）

| 项 | 内容 |
| --- | --- |
| 入参 | 同 C3，另需 `jobId` |
| 前置校验 | 同 C3，且 `executorName` 必须与原值一致（不可变）；乐观锁 CAS 由既有命令承担 |
| 提案载荷 | `{ action:"update_job", jobId, body:{...}, preview:{changedFields[], nextFireTimes[]} }` |
| 安全阀 | 变更触发方式时重新计算并展示未来触发时刻；涉及缩短间隔/提高频率时卡片高亮风险提示 |
| 执行器 | `SchedulingUpdateJobActionExecutor` → `UpdateSysJobCommand` |
| 权限 | `monitor:job:edit` |

### 6.5 GAP-5 配套：执行器参数语义契约（P0，一步到位）

- `[JobExecutor]` 增加 `ParamsSchema`（JSON 字符串，可选）；`CustomSchedulable=true` 的执行器**必须**声明（架构测试守护）。
- 平台提供 `JobParameterSchema` 校验器（放 `MudAdmin.Api.Contracts/Scheduling/JobParameterSchemaValidator.cs`，供 Application/Platform/AI 共用）：支持 `type`(object/string/number/integer/boolean/array)、`properties`、`required`、`enum`、`minimum/maximum`、`pattern`、`additionalProperties=false`；校验失败返回中文错误列表。
- 同一校验器服务四个入口：前端表单（`admin/.../scheduler/shared.ts` 同口径校验）、AI dry-run、执行器注册期自检（启动即失败，避免漏配）、管理端新建/编辑命令落库前校验（`SysJobCommands`）。
- 既有 9 个 CustomSchedulable 执行器（6 个平台清理/回收 + 2 个文档清理 + 1 个工作流保留清理）补 `{"type":"object","additionalProperties":false}` 或实际参数 schema。

---

## 7. 后端改造清单

### 7.1 契约层（`MudAdmin.Api.Contracts`）

| 文件 | 变更 |
| --- | --- |
| `Scheduling/SchedulingAiToolFacade.cs`（新增） | `ISchedulingAiToolFacade` / `ISchedulePlanExplainer` + DTO：概览/清单/日志/诊断/详情/实例/执行器/定义/计划解释/配置快照/写前预检 |
| `Scheduling/SchedulingToolPayloads.cs`（新增） | 五种调度提案载荷（含 C1 可选 `wfContext`）及统一序列化口径 |
| `Scheduling/JobParameterSchemaValidator.cs`（新增） | 参数 Schema 解析、校验与执行器注册期自检（GAP-5；由 Application/Platform/AI 共用） |
| `Scheduling/JobSchedulerPort.cs`（修改） | `JobScheduleItem` 增加 `TriggerState`（GAP-1，取值 NORMAL/PAUSED/ERROR/COMPLETE/BLOCKED，无触发器为 null）；方法名统一为 `TriggerAsync`/`TriggerByKeyAsync` |
| `Scheduling/ICronScheduleValidator.cs`（不修改） | `ISchedulePlanExplainer` 定义在 `SchedulingAiToolFacade.cs`，由 `Platform.Scheduling/Execution/SchedulePlanExplainer.cs` 实现（GAP-6） |
| `Scheduling/JobExecutorRegistryPort.cs`（修改） | `JobExecutorDescriptor` 增加 `ParamsSchema`（GAP-5） |
| `Dtos/Monitor/JobManagementDtos.cs`（修改） | `JobInfoVo` 增加 `TriggerState`；`CustomJobExecutorVo` 扩展 `Group/ParamsSchema/CustomSchedulable/MaxRetryTimes/RetryInterval`（B1 复用，不新造 DTO）；`SysJobLogVo` 增加 `MisfireReasonCode/MisfireCount/LastMisfireTime`（GAP-3）；新增诊断/计划/配置快照 VO |
| `Monitoring/MonitorJobPermissionCodes.cs`（修改） | 补充 `JobLogList = "monitor:jobLog:list"` 供日志类只读工具门控 |
| `Ai/AiSchedulingToolNames.cs`（新增） | 工具名常量单一来源 |
| `Ai/AiPendingActionKinds.cs`（扩展） | 由 3 值扩为 8 值（新增 trigger/pause/resume/add_job/update_job） |
| `SharedKernel/Attributes/JobExecutorAttribute.cs`（修改） | 增加 `ParamsSchema` |

### 7.2 应用层（`MudAdmin.Application`）

| 文件 | 变更 |
| --- | --- |
| `Monitor/SysJobDiagnosisQueries.cs`（新增） | 新增 `GetJobDiagnosisQuery`（GAP-2） |
| `Monitor/SysJobLogQueries.cs`（扩展） | 新增 `GetSysJobLogDetailQuery`（A5） |
| `Monitor/JobListSnapshotBuilder.cs`（新增） | 定义 × 运行态归并、syncState 与 triggerState 投影（GAP-9：控制器与门面共用） |
| `Monitor/SysJobCommands.cs`（修改） | 新增/编辑命令落库前调用 `JobParameterSchemaValidator.Validate` 拦截非法参数（GAP-5） |
| `Ai/SchedulingToolActionExecutors.cs`（新增） | 五种提案执行器：`SchedulingTrigger/Pause/Resume/AddJob/UpdateJobActionExecutor`，复用既有命令/调度端口，不另开写路径 |
| `ApplicationExtensions.cs`（修改） | 注册五种 `IAiToolActionExecutor` |

### 7.3 读模型（`MudAdmin.Persistence.FreeSql`）

| 文件 | 变更 |
| --- | --- |
| `ReadModels/Monitor/JobDiagnosisQueryHandler.cs`（新增） | 失败计数/最近成功聚合 SQL + 最近 100 条失败明细内存聚类 + 最近状态序列（`ReadOnlyDatabase`）；输出规范化 hintRules |
| `ReadModels/Monitor/JobLogDetailQueryHandler.cs`（强化） | `GetSysJobLogDetailQueryHandler` 单次执行详情（支持 offset 续读、补展示名与 misfire 字段） |
| `ReadModels/Monitor/JobLogQueryHandler.cs`（修改） | 分页读模型投影补 misfire 结构化字段并保证时间 Utc 标记 |
| `Domain/System/SysLogEntity.cs` + `Persistence/EntityMappings/EntityMappings.System.cs` + `ReadModels/Monitor/JobLogDetailQueryHandler.cs`（修改） | GAP-3：`sys_job_log` 增 `misfire_reason_code/misfire_count/last_misfire_time`，执行日志行留空，读模型贯通并在投影后补 Utc 标记 |

执行器目录、配置快照与任务清单归并分别由 `SchedulingAiToolFacade`（端口读取/`ISchedulePlanExplainer`）和 `JobListSnapshotBuilder` 直接组合，不新增独立的 `SchedulingToolQueryHandlers` 读模型文件。

### 7.4 调度适配器（`MudAdmin.Platform.Scheduling`）

| 文件 | 变更 |
| --- | --- |
| `Ai/SchedulingAiToolFacade.cs`（新增） | `ISchedulingAiToolFacade` 实现：注入 `IMediator`/`IJobScheduler`/`IJobExecutorRegistry`/`ISchedulePlanExplainer`/`ICronScheduleValidator`/`IOptions<SchedulingOptions>`/`IOptions<DeploymentOptions>`/`TimeProvider`；诊断在调度器异常时降级保留日志结果 |
| `Execution/SchedulePlanExplainer.cs`（新增） | 实现 `ISchedulePlanExplainer`（Cron 未来触发时刻），注册随 `AddMudAdminScheduling`（`SchedulingExtensions.cs`） |
| `Execution/JobAuditTriggerListener.cs`（修改） | GAP-3：misfire 落库写结构化原因码（`scheduler_not_running`/`job_in_execution`/`unknown`）、本进程累计次数与最近时间；Quartz 4.x 用 `IScheduler.Status` + `QueryFireInstances` 判定 |
| `Execution/JobExecutorRegistry.cs`（修改） | 读取并下发 `ParamsSchema`，注册期调用 `JobParameterSchemaValidator.EnsureDeclared` 自检 |
| `Management/QuartzJobScheduler.cs`（修改） | 按 Quartz 触发器状态聚合 `NORMAL/PAUSED/ERROR/COMPLETE/BLOCKED`；无触发器为 null |

五种提案执行器按分层约束放在 `MudAdmin.Application/Ai/SchedulingToolActionExecutors.cs`（见 §7.2），不下沉到调度适配器；参数校验器放在 `MudAdmin.Api.Contracts/Scheduling/JobParameterSchemaValidator.cs`。

装配：`SchedulingExtensions.AddMudAdminScheduling` 注册 `ISchedulePlanExplainer` 与 `ISchedulingAiToolFacade`；`ApplicationExtensions` 注册提案执行器；AI 宿主自动可用，JobWorker/AiWorker 不受影响（无 Ai 服务消费）。

### 7.5 AI 适配器（`MudAdmin.Ai`）

| 文件 | 变更 |
| --- | --- |
| `Scheduling/SchedulingAiToolService.cs`（新增） | `BeginTurn(sessionId, userId)`；参数收敛/Clamp；JSON 包装（`JsonDefaults.CreateWeb` + `UnsafeRelaxedJsonEscaping`）；异常翻译；描述生成；预算截断；提案暂存 |
| `Tools/AiToolCatalog.cs`（修改） | 可选注入 `SchedulingAiToolService`；`Available` 时按功能权限登记只读与动作工具（任务类只读需 `monitor:job:list`、日志类需 `monitor:jobLog:list`、C 层需提案存储与对应写权限）；常量集中到 `AiSchedulingToolNames`；A7 描述同步结构化字段 |
| `Chat/MafAiChatClient.cs`（修改） | 每轮 `BeginTurn` 接入（与 document/workflow 同处，约 L818-836） |
| `AiServiceCollectionExtensions.cs`（修改） | 注册作用域服务 `SchedulingAiToolService` 与提案状态 |

### 7.6 宿主（`MudAdmin.Api`）

| 文件 | 变更 |
| --- | --- |
| `Filters/RequireAiToolActionPermissionAttribute.cs`（修改） | 注册五个调度 ToolKey → `monitor:job:*`（GAP-4） |
| `Controllers/Monitor/JobController.cs`（修改） | 执行器目录 `Executors` 投影补齐 `Group/CustomSchedulable/ParamsSchema/MaxRetryTimes/RetryInterval`（与门面同口径）；其余端点复用 |
| `Program.cs`（不修改） | 调度门面由 `SchedulingExtensions` 注册、AI 服务与执行器由各层扩展注册，宿主无需额外手写装配 |

### 7.7 测试

| 工程 | 新增/修改 |
| --- | --- |
| `MudAdmin.UnitTests` | `JobParameterSchemaValidator` 用例（类型/必填/枚举/范围/additionalProperties）；`SysJobCommand` 新建/编辑参数违规拒绝；`SchedulePlanExplainer` 未来触发时刻；`SchedulingAiToolService` 截断/Clamp/权限门控/wfContext 载荷；`SchedulingAiToolFacade` 诊断错误态规则与目录元数据；`QuartzJobScheduler.ResolveTriggerState` 聚合；提案载荷序列化 |
| `MudAdmin.IntegrationTests` | 工具目录登记与可见性（只读按功能权限分组门控、动作类按写权限）；A4 聚类读模型与规则命中（SQLite 离线集成）；C 层提案确认端到端（仿 `WorkflowAiToolProposalTests`） |
| `MudAdmin.ContractTests` | OpenAPI 基线与权限目录基线更新（仅新增） |
| `MudAdmin.ArchTests` | 见 §10 门禁 |

---

## 8. 前端改造清单

| 位置 | 变更 |
| --- | --- |
| `frontend/packages/ai/src/views/components/tool-action-card.vue` | 按 `AiPendingActionKinds` 新增调度类卡片：触发（目标/参数/可选工作流上下文）、暂停/恢复（任务/状态）、新建/修改（完整定义摘要 + 未来触发时刻 + 暂停提示）。**修正**：该共享组件仅 admin/biz 挂载；APP 端 `app/src/views/ai/AiChatView.vue` 为独立实现（零引用共享组件），首版不改造，调度工具靠角色授权自然不开放 |
| `frontend/packages/contracts/src/ai/index.ts` | 提案种类与调度卡片字段类型（`jobId` 对外字符串、`wfContext` 可选） |
| `frontend/admin/src/views/ai/tool/**` | 无需改造：业务来源与授权交互已通用；`requiresGrant` 自动生效 |
| `frontend/admin/src/views/monitor/scheduler/**`（已实现） | 任务行/执行日志行提供「问 AI」入口，携带 `jobName/jobLogId` 跳转对话并预置提示词草稿（不自动发送）；任务表单按执行器 `paramsSchema` 校验参数；任务表/详情展示 `triggerState`（ERROR/BLOCKED/COMPLETE 等），日志列表/详情展示 misfire 结构化字段（原因码/次数/最近时间） |
| 三端差异 | 确认卡片在 admin/biz 共享同一组件；APP 为独立实现且首版不接入（靠角色授权不开放），后续若纳入 APP 需同步扩展 `app/src/views/ai/AiChatView.vue` |

---

## 9. 安全与风控

| 风险 | 防护 |
| --- | --- |
| 越权调用 | 双闸门（AI 授权 ∧ 功能权限）；提案确认二次复核；`/mcp` 不暴露 |
| 误触发生产任务 | 触发提案卡片展示目标与参数；ask 模式隐藏写工具；内存模式如实拒绝 |
| 误建/误改长期任务 | 新建默认暂停；修改展示变更字段与新计划；名称唯一与乐观锁沿用 |
| 参数语义错误 | GAP-5 Schema 校验（前端表单 + AI 提案前 + 管理端命令落库前 + 注册期校验） |
| 提示注入 | 工具描述统一声明不可信；日志/参数文本只作资料 |
| 结果膨胀 | §3.4 截断与续读；单条 24k 硬上限 |
| 重复执行 | 提案 CAS 幂等；执行器复用既有命令事务语义 |
| 审计缺失 | 确认端点沿用 `[OperLog]`；日志与定义变更可追溯 |

---

## 10. 测试与门禁

1. **契约门禁**：`ContractTests` 全绿；OpenAPI 基线 `-UpdateBaseline` 后提交（允许新增字段/端点，禁止意外变更）。
2. **架构门禁**：`ArchTests` 全绿。新增断言建议：
   - 所有 `CustomSchedulable=true` 的执行器必须声明 `ParamsSchema`（否则红）；
   - 调度 AI 工具全部 `RequiresGrant=true` 且不进入 MCP（目录登记扫描）；
   - 每个写工具 ToolKey 必须在 `RequireAiToolActionPermissionAttribute` 有映射（防止默认权限兜底错放行）；
   - 提案执行器 `ToolKey` 与工具名常量一致。
3. **单元/集成**：§7.7 全绿；离线集成（`Category=Component`）必须覆盖诊断读模型与提案确认。
4. **交付门禁**：`./tools/gate.ps1` 全绿；动了前端再跑 `pnpm lint && pnpm typecheck && pnpm test:unit`。
5. **人工检查项**：工具描述文案质量（触发条件/字段语义/不可信声明三要素）；确认卡片信息完整性。

---

## 11. 分期实施与验收

| 批次 | 内容 | 验收口径 |
| --- | --- | --- |
| **P0** | A1~A7 只读诊断 + C3/C4 新建与修改提案 + GAP-1/2/4/5（TriggerState、诊断读模型、权限映射、参数 Schema） | 对话可完成「失败诊断 → 提出建/改任务 → 确认落地」全链路；新建任务默认暂停；参数非法被拦截；`gate.ps1` 绿 |
| **P1** | B1~B4 定位与计划 + C1/C2 触发与暂停/恢复 + GAP-6/7 | 可解释 Cron 与配置形态；动作类提案确认后行为与页面操作等价 |
| **P2** | 调度中心「问 AI」入口、 misfire 结构化增强（GAP-3）、使用数据复盘（misfire 结构化与「问 AI」入口已随本批落地） | 入口可达；复盘决定是否扩展子智能体/技能包 |

每批收口要求：门禁全绿 + 基线同步更新 + `docs/需求说明-05-AI.md` FR-6 与 `docs/需求说明-01-系统基础设施.md` FR-6 同步修订。

---

## 12. 附录

### 12.1 工具签名速查

| 工具 | 层 | WritesData | 授权 |
| --- | --- | --- | --- |
| `get_scheduling_overview(hours)` | A | false | `monitor:job:list` |
| `query_job_list(keyword?, group?, source?)` | A | false | `monitor:job:list` |
| `query_job_logs(...)` | A | false | `monitor:jobLog:list` |
| `diagnose_job_failure(jobName, group?, hours?)` | A | false | `monitor:jobLog:list` |
| `get_job_execution_detail(jobLogId, offset?, maxChars?)` | A | false | `monitor:jobLog:list` |
| `list_job_instances(role?)` | A | false | `monitor:job:list` |
| `query_misfire_records(...)` | A | false | `monitor:jobLog:list` |
| `list_job_executors(keyword?)` | B | false | `monitor:job:list` |
| `get_custom_job_definition(jobId?/jobKey?/jobName?)` | B | false | `monitor:job:list` |
| `explain_trigger_plan(triggerType, cron?, interval?, count?)` | B | false | `monitor:job:list` |
| `check_scheduler_config()` | B | false | `monitor:job:list` |
| `propose_trigger_job(executorName?, jobKey?, group?, jobParams?, wfContext?)` | C | true | `monitor:job:trigger` |
| `propose_pause_job` / `propose_resume_job` | C | true | `monitor:job:pause` / `resume` |
| `propose_add_custom_job(...)` | C | true | `monitor:job:add` |
| `propose_update_custom_job(...)` | C | true | `monitor:job:edit` |

### 12.2 提案载荷示例（新建任务）

```json
{
  "action": "add_job",
  "body": {
    "jobName": "每晚清理超期调度日志",
    "executorName": "jobLogClean",
    "triggerType": "cron",
    "cronExpression": "0 30 2 * * ?",
    "jobParams": "{}",
    "description": "每日 02:30 清理超期调度日志",
    "maxRetryTimes": 3,
    "retryInterval": 5,
    "paused": true
  },
  "preview": {
    "nextFireTimes": [],
    "pausedByDefault": true,
    "syncDelaySeconds": 15
  }
}
```

### 12.3 诊断输出示例（节选）

```json
{
  "jobName": "jobLogClean",
  "group": "mudadmin",
  "hours": 24,
  "executions": 24,
  "success": 21,
  "failed": 3,
  "failureRate": 12.5,
  "lastSuccessAt": "2026-12-15T02:30:00Z",
  "lastFailureAt": "2026-12-14T18:05:11Z",
  "exceptionClusters": [
    { "exceptionType": "MySqlException", "firstLine": "Lock wait timeout exceeded", "count": 2, "lastSeen": "2026-12-14T18:05:11Z" },
    { "exceptionType": "TimeoutException", "firstLine": "operation cancelled", "count": 1, "lastSeen": "2026-12-14T09:12:40Z" }
  ],
  "misfireCount": 1,
  "hintRules": ["consecutive_failures_ge_3", "has_misfire"]
}
```

---

## 13. 使用数据复盘（P2）

### 13.1 目的

用真实使用数据判断是否把调度能力扩展为**子智能体**或**文件型技能包**，避免凭感觉堆形态；不满足证据阈值时保持「共享工具 + 既有智能体」。

### 13.2 可用信号与采集口径

| 信号 | 数据源 | 口径与盲区 |
| --- | --- | --- |
| 业务工具提案 | `sys_ai_tool_action`（`ToolKey`/`Status`/`UserId`/`SessionId`/`ExpireTime`/`CreateTime`） | 按 `ToolKey` 统计提案量、确认率（Confirmed ÷ 已处理）、过期率与取消率；可区分「模型爱提」与「用户爱确认」 |
| 调用量与成本 | `GET /ai/usage/overview`（模型 × 场景） | 只有模型/场景粒度；`sys_ai_usage` 不记录单次工具调用（仅 `ai.tool.call` 指标），无法从用量表还原「哪个工具被调多少次」，工具级强度只能由提案与人工抽样近似 |
| 授权面 | `sys_ai_tool_authorization` | 调度 ToolKey 的角色覆盖；「已授权但零使用」等于没用起来，不构成扩展依据 |
| 诊断到动作的转化 | 会话抽样人工判断 | 当前无字段直接关联 A4/A7 输出与后续 C 层提案，需按 `SessionId` 抽样 |

### 13.3 触发扩展的最低证据

- **扩展子智能体**需同时满足：同一能力域连续 14 天业务工具提案 ≥30 条且确认率 ≥50%（过期 + 取消率 ≤30%）；会话抽样显示固定多步流程反复出现（失败诊断 → 定位 → 受控动作），单次平均工具调用 ≥3 或仍需跨 Tab 人工操作 ≥2 步；单智能体在工具裁剪/预算下已出现明显相互干扰。
- **沉淀技能包**需满足：某类知识或操作流程被多个用户以自然语言反复描述，且工具返回结果经常需要额外解释；单次长提示词不构成依据。

### 13.4 本次结论（2026-12-15）

1. **样本不足**：调度 AI 工具刚完成 P0/P1/P2 建设并接入调度中心，「问 AI」入口同批上线；`sys_ai_tool_action` 尚无生产提案，无法满足 §13.3 阈值。
2. **决定：暂不扩展**。不新建调度子智能体，也不新建技能包；保持工具化形态，待数据积累后再评估。
3. **复核触发条件**：上线累计满 14 天，或业务工具提案 ≥30 条时重跑本节。重点观察 A4/A7 使用频次、C1/C2 提案确认率、B3/B4 计划解释频次与提案过期率。
4. **后续可选补齐**（不在本期范围）：若复核时需要工具级调用量与「诊断 → 提案」关联，再评估在提案链路落库 `ToolKey` 计数与会话关联字段，届时不凭当前缺口做扩展决策。
