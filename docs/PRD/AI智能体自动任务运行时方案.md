# AI 智能体自动任务运行时方案

| 项 | 内容 |
|---|---|
| 文档版本 | v1.2（实施落地对齐） |
| 状态 | 已实施（P1~P3 已落地，交付门禁全绿） |
| 适用代码 | `backend/framework/MudAdmin.Api.Contracts/Ai/**`、`backend/framework/MudAdmin.Application/Ai/{Automation,Ports}/**`、`backend/framework/MudAdmin.Ai/{Automation,Chat/Turns,Tools}/**`、`backend/framework/MudAdmin.Domain/System/SysAiAgentRun.cs`、`backend/framework/MudAdmin.Persistence.FreeSql/Persistence/Repositories/Ai/AiAgentRunStore.cs`、`backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/AiRuntime/AiAgentRunQueryHandlers.cs`、`backend/hosts/MudAdmin.Api/{Ai/Automation,Controllers/Ai}/**`、`frontend/admin/src/views/ai/agent-run/**`、`frontend/packages/contracts/src/ai/agent-run.ts` |
| 依据 | `docs/需求说明-05-AI.md` FR-4 / FR-6；`docs/需求说明-01-系统基础设施.md`（调度中心 J1）；`docs/PRD/工作流AI工具与智能体改造方案.md`；`AGENTS.md` §4 §5 §7 |
| 交付定义 | 后端 `./tools/gate.ps1` 全绿；前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿（涉及契约夹具同步）；ArchTests / ContractTests 不回退；`config.manifest.json` 双向校验通过 |

> 变更记录（v1.0）：首版。明确「能力与策略分离」——智能体只定义能力，「AI 自动任务」定义触发方式、运行身份、动作权限与预算；定时任务只负责投递运行记录，实际执行由独立运行时承载。
>
> 变更记录（v1.1）：四视角评审修订。核心修正——① 触发与执行分宿主：Api 为 `ManageOnly` 不执行 Quartz 作业，执行器必须落在实际执行端 AiWorker，运行时经 DB 轮询跨进程消费；② 会话隐藏改用 `IsAutomatedRun` 布尔标志而非前缀；③ `ParamsSchema` 规避校验器不受支持的 `minLength/maxLength/maxItems`（扩展后端+前端校验子集）；④ 补齐运行记录写权限码与取消语义；⑤ 精简过度抽象端口。详见 §9。
>
> 变更记录（v1.2）：实施落地对齐。补齐 HTTP 入口剥离 `AutoRun`（`JsonIgnore` + 控制器清空）；自动运行会话落库 `IsAutomatedRun=true`；租约续期与回收校验 attempts 与过期条件；回收转 Failed 必须投递告警；人工重跑遵循任务 `resumeRunId`；保存侧补齐任务策略校验；错误码统一为小写下划线；投递链接修正为 `/ai/agent-run?id={id}` 并由列表页按 query 自动打开详情。实际文件名/接口名与设计骨架差异见 §10 与附录 B。

---

## 0. 背景与目标

### 0.1 需求陈述

用户诉求：复用现有自定义智能体（已能声明工具 / 技能 / 知识库 / MCP），让 AI 在**无人干预**的情况下自己找工具干活直到出结果；把智能体区分为「需要人工干预」与「自动工作」两类；并提供一种**可指定执行智能体的定时任务**来触发自动执行。

### 0.2 现状审查结论

平台已具备完整的 AI 能力供给链与调度链路，缺的是**无人干预的运行回路**。逐条代码核验如下：

| 能力 | 现状 | 证据 |
|---|---|---|
| 单次 tool-use 循环 | **已具备**。模型自行决定调用哪个工具、读取结果并继续，直到不再调用工具 | `MudAdmin.Ai/Chat/MafAiChatClient.cs:182`（`Agent.RunAsync` 内部多轮工具循环） |
| 会话持久化 | 已具备，会话表 + 轮次表，含 token 归因 | `SysAiChatSession.cs:13`；`MafAiChatClient.AppendTurnAsync` |
| 配额预扣 / 用量归因 | 已具备，按用户主体（`UserId`）维度预留与结算 | `Application/Ai/Ports/IAiQuotaReserver.cs:15`；`MafAiChatClient.cs:157` |
| 工具目录与授权裁剪 | 已具备，五类来源合并 + 角色授权过滤 + ask 模式剔除写工具 | `MudAdmin.Ai/Tools/AiToolCatalog.cs:592-615,815-817` |
| 写动作管控 | 提案 + 人工确认两阶段；**提案与用户唯一绑定**，无系统身份入口 | `AiToolActionCommands.cs:25-33`；`SysAiToolAction.cs:10` |
| 定时任务 | 一次触发 = 一次方法调用；支持失败重试与手动补跑；**无自触发、无长驻状态机** | `Management/IJobScheduler.cs`；`Infrastructure.Abstractions/Scheduling/MudAdminJob.cs:59,184` |
| 自定义定时任务扩展点 | 已具备，`CustomSchedulable=true` 即对管理端开放 | `SharedKernel/Attributes/JobExecutorAttribute.cs:10`；`Hosting/CustomJobTopology.cs:27-84` |
| 后台触发入口 | **缺失**。全仓无 HostedService / 消费者构造 `AiChatRequest` | 仅 `AiChatController` / `AiAgentController` / `AiModelProbe` / `WorkflowFormSchemaGenerator` 调用 |
| 后台运行身份 | **缺失**。`ICurrentUser` 仅由 Web 中间件写入，后台线程恒为 null，需显式合成 | `Middleware/CurrentUserScopeMiddleware.cs:20`；`Hosting/Context/CurrentUserAccessor.cs:12` |
| 跨轮预算 | **缺失**。`AiToolTurnBudget` 只限单轮内工具次数与字符量 | `MudAdmin.Ai/Tools/AiToolTurnBudget.cs:26` |

补充澄清：`MafAiChatClient` 中的 `while (true)` 是**模型降级重投链**（`:178`、`:325`），不是业务循环；`chatMode=plan` 只注入提示词协议段，**不触发额外模型调用**，不能当作「计划-执行-复查」循环使用。

### 0.3 目标与定位

- **定位**：为已发布的智能体提供**无人值守运行能力**——按时间表或事件触发，以明确的运行身份、受限的动作权限和硬性预算执行，产出可投递、可审计的结果。
- **不是什么**：不改对话主链路（用户在端上的交互体验完全不变）；不新建一套 Agent 框架（tool-use 循环复用 Maf.AI）；不放开 `/mcp` 对外暴露面；不给模型无限循环的能力。

### 0.4 设计原则

1. **能力与策略分离**。智能体仍是「能力定义」（工具 / 技能 / 知识 / 提示词 / 编排预算），新增「AI 自动任务」承载「谁在何时以何权限干到什么程度」。不按「人工型 / 自动型」给智能体分类——是否需要人确认是**动作**的属性，不是智能体的属性（同一智能体既可能查待办，也可能发起流程）。
2. **绕过人工点击，不绕过权限校验**。写动作仍走提案框架与既有命令链（授权端口、数据权限、乐观锁、幂等键全部保留），只是把「点击确认」换成「服务端按策略自动确认」。
3. **定时任务只做触发，不做执行**。Quartz 作业必须保持短、快、幂等；长时执行由独立运行时承载，避免占用调度线程、与 misfire / 重试语义冲突。
4. **默认收敛，永不无限**。每次运行有最大轮次、token 上限与墙钟超时；超限即终止并转「需人工处理」，不允许静默重开。
5. **一切可审计**。每次运行留完整轨迹（运行行 + 轮次 + 工具调用 + 提案与确认记录 + 用量），创建者与执行身份可追溯。

---

## 1. 事实基线与硬约束

| 编号 | 事实 | 证据 |
|---|---|---|
| F-1 | 自定义定时任务链路：`AddSysJobCommand` → `sys_job` → `CustomJobDefinitionSource` → `CustomJobSyncService`（15s 收敛）→ `CustomJobTopology` 物化 JobDetail/Trigger（固定分组 `custom`） | `Application/Monitor/SysJobCommands.cs:35-60`；`Hosting/CustomJobSyncService.cs:34,62`；`Hosting/CustomJobTopology.cs:27-84` |
| F-2 | 执行器开放白名单由 ArchTest 硬编码锁定，首版仅 9 个清理/回收类；`CustomSchedulable=true` 必须在 `expected` 名单内，否则门禁红 | `tests/MudAdmin.ArchTests/SchedulingConfigArchitectureTests.cs:163-197` |
| F-3 | 执行器元数据：`JobExecutorAttribute(Name, Group, Description, MaxRetryTimes, RetryInterval, CustomSchedulable, ParamsHint, ParamsRequired, ParamsSchema)`，`ParamsSchema` 为 JSON Schema 字符串 | `JobExecutorAttribute.cs:10-40`；样例 `Jobs/AiAgentMemoryCleanJob.cs:14-15` |
| F-4 | `sys_job` 字段含 `JobId / JobKey / ExecutorName(创建后不可变) / TriggerType(cron/interval/manual) / CronExpression / IntervalSeconds / JobParams / MaxRetryTimes / RetryInterval / Paused` | `Domain/System/SysJob.cs:18-54` |
| F-5 | 注册表按程序集扫描 `[JobExecutor]`；多执行端下由 `scopeExecutorNames` 切片归属，未归属本切片的定义不物化 | `Execution/JobExecutorRegistry.cs:22-39`；`Composition/MultiSchedulerExtensions.cs:63-84,199-215` |
| F-6 | Quartz 无「任务内再调度自己」机制；`wfContext` 仅是 `Dictionary<string,string?>` 的 JSON，供手动补跑传参，无 DAG / 无下游自动触发 | `MudAdminJob.cs:189-223`；`Management/AggregatingJobScheduler.cs:36,50` |
| F-7 | 提案确认强制登录用户：`currentUser.UserId ?? throw`，且 `store.FindAsync(actionId, userId)` 做归属校验；CAS 保证只执行一次，失败回退 Pending | `AiToolActionCommands.cs:25-33,44,51,57` |
| F-8 | ask 模式在装配期剔除写工具（`excludeWriteTools`），优先于超管旁路与角色授权；写工具清单 `WriteToolNames` | `AiToolCatalog.cs:600-603,815-817,154-161` |
| F-9 | 智能体版本快照冻结模型 / 提示词 / 工具 / MCP / 采样 / 知识库 / 子智能体 / 编排预算；运行期只读快照 | `Domain/System/SysAiAgentVersion.cs:11,32,35`；FR-4.4 |
| F-10 | 非流式 `ChatAsync` 可用且不强制 SSE；会话须绑定真实 `UserId`（会话表按用户隔离） | `MafAiChatClient.cs:93,885`；`SysAiChatSession.cs:13-73` |
| F-11 | 配额按用户主体预扣，无外键校验；项目已有「系统归因 UserId=0」约定（如区域描述器） | `AiQuotaReserver.cs:152`；`Retrieval/DocumentRegionDescriber.cs:21` |
| F-12 | `ICurrentUser` 读取 `CurrentUserAmbient`（AsyncLocal，位于 Api.Contracts，`Set/Clear` 均 public）；Web 由中间件写入，Worker 侧无写入方 | `Api.Contracts/Context/CurrentUserAmbient.cs:12-24`；`Hosting/Context/CurrentUserAccessor.cs:12` |
| F-13 | 消息投递通道：`IMessageService.PublishMessageAsync(userIds, payload)` 先落 `sys_message` 再经 `IPushSessionManager` 广播；`Send*` 不落库 | `Api.Contracts/Push/IPushSessionManager.cs:36`；`Application/System/SysMessageService.cs:17-77` |
| F-14 | 分层门禁：模块只可引用 SharedKernel / Api.Contracts / Infrastructure.Abstractions；适配器不得引用 `Modules.*`；宿主无限制 | `AGENTS.md` §4；`InfrastructureBoundaryTests` |
| F-15 | OpenAPI 分组由**路径前缀**决定，`/ai/**` 归 `resource` 组；新控制器必须落入某个前缀，否则契约门禁红 | `OpenApi/OpenApiGroupExtensions.cs:23-27`；`ContractTests/OpenApiGroupContractTests.cs:42-64` |
| F-16 | 时间统一 `TimeProvider`，实体映射显式声明（`EntityMappings.*.cs`），CodeFirst 同步表结构，无手写 DDL；配置键须同步 `config.manifest.json` | `AGENTS.md` §4 §7 |
| F-17 | **Api 宿主不执行 Quartz 作业**：`AddMudAdminScheduling` 传 `ManageOnly=true` → 只注册 `ManageOnlySchedulerLifecycle`，不启动调度器；真正执行端是 JobWorker / AiWorker（切片过滤 `CustomJobTopology.cs:37`） | `hosts/MudAdmin.Api/Program.cs:152`；`SchedulingExtensions.cs:107-135` |
| F-18 | 会话隐藏靠布尔标志而非前缀：`SysAiChatSession.IsSubAgentThread`，列表查询 `!IsSubAgentThread`；`AiSessionKeys` 无 `Build`、无前缀常量 | `AiChatSessionStore.cs:322,331`；`AiDtos.cs:410-420` |
| F-19 | 执行器参数 Schema 校验为受限子集（无 `minLength/maxLength/minItems/maxItems`）；`CustomSchedulable` 执行器必须声明可解析 `ParamsSchema` | `JobParameterSchemaValidator.cs:8-9,56-73`；前端 `views/monitor/scheduler/shared.ts` |
| F-20 | 提案确认强绑当前登录用户且 CAS 单次执行；失败回退 Pending | `AiToolActionCommands.cs:25-33,44,51,57` |

---

## 2. 总体架构

### 2.1 分层与代码落点

```
调度层（触发，短任务；落在实际执行端 AiWorker）
└── framework/MudAdmin.Ai/Automation/AiAgentRunExecutor.cs       【新增】[JobExecutor("aiAgentRun")]
   职责：校验总开关与创建者身份 → 幂等写入一条待运行记录；不执行 AI 逻辑

运行层（长时执行，持久化状态；运行时在常驻 Web 宿主 Api，用例编排因需 Identity 身份装配而同样落在 Api）
├── hosts/MudAdmin.Api/Ai/Automation/AiAgentRuntime.cs            【新增】BackgroundService
│   职责：轮询领取运行记录 → 租约续期 → 调执行引擎 → 回收超时租约
├── hosts/MudAdmin.Api/Ai/Automation/AiAgentRunEngine.cs         【新增】用例编排
│   职责：构建运行身份、驱动会话、裁决提案、预算记账、终态落库与投递
└── Application/Ai/Automation/*Commands / *Queries                【新增】管理端查询与命令

领域与契约层
├── Domain/System/SysAiAgentRun.cs                               【新增】运行态聚合
├── Api.Contracts/Ai/AiAgentRunContracts.cs                      【新增】DTO + 状态/错误码常量
├── Api.Contracts/Ai/AiDtos.cs                                   【修改】AiChatRequest 增可选 AutoRunContext
└── Application/Ai/Ports/IAiAgentRunStore.cs                     【新增】运行态仓储端口

适配层
├── MudAdmin.Ai/Tools/AiToolCatalog.cs                           【修改】autoExecutableWriteTools 过滤（P2）
├── MudAdmin.Ai/Chat/MafAiChatClient.cs                          【修改】装配工具读取 AutoRunContext（P2）
├── MudAdmin.Persistence.FreeSql/.../AiAgentRunStore.cs         【新增】CAS 领取 / 租约 / 回收
└── MudAdmin.Domain/System/SysAiChatSession.cs                   【修改】增 IsAutomatedRun 标志（隐藏运行会话）

宿主层
├── hosts/MudAdmin.Api/Program.cs                                【修改】注册运行时 HostedService；执行器程序集追加 MudAdmin.Ai
├── hosts/MudAdmin.AiWorker/Program.cs                           【修改】执行器程序集追加 MudAdmin.Ai；调度切片归属 aiAgentRun
└── appsettings.Shared.json                                      【修改】SchedulingSlices:Ai 增 aiAgentRun；新增 Ai:Automation 节
```

> **宿主归属决策（v1.1 修正）**：触发与执行**分宿主**。运行时放 **Api 宿主**——完整聊天栈（`AddMudAdminAi`）、`ILoginUserBuilder` 身份构建、数据权限、消息与 SSE 均在此装配；而 `hosts/MudAdmin.Api/Program.cs:152` 的 `AddMudAdminScheduling` 是 `ManageOnly`，`SchedulingExtensions.cs:107-110` 只注册 `ManageOnlySchedulerLifecycle`，**Api 不启动调度器、不执行任何作业**，故执行器不能放 Api。执行器落到实际执行端 **AiWorker**（已装配 Documents/Ai/AiKnowledge/Persistence），跨进程经运行态表的 DB 轮询汇合。
> 执行器类放在 `framework/MudAdmin.Ai/Automation/`：Api 与 AiWorker 的执行器程序集参数都显式传参，两边同时追加 `typeof(AiAgentRunExecutor).Assembly`（Api 用于管理端创建校验 `ResolveOpenExecutor`，AiWorker 用于物化作业）。若改为「运行时也搬到 AiWorker」的完全执行端方案，需在 AiWorker 补 `AddMudAdminAi` 并自行合成 `LoginUser`（无 Identity 适配器），改动面与漂移风险显著变大，见 §8 R-6。

### 2.2 数据模型

**不新增任务定义表**——直接复用 `sys_job`（executorName = `aiAgentRun`），管理端「自定义定时任务」界面与 `CustomJobSyncService` 收敛链路零改动即可创建自动任务。

新增运行态表 `sys_ai_agent_run`：

| 字段 | 类型 | 说明 |
|---|---|---|
| `id` | long PK | 雪花 ID |
| `run_key` | string unique | 幂等键，`{jobId}:{fireTimeUtc:yyyyMMddHHmmss}`；同一次触发重复投递只产生一行 |
| `job_id` | long | 关联 `sys_job.job_id`；索引 |
| `owner_user_id` | long | 任务归属（`sys_job.create_by`）；审计「谁配的」 |
| `run_identity` | string | `creator` / `system`，运行身份模式 |
| `executed_user_id` | long | 实际执行身份用户（`creator` 时 = 创建者，`system` 时 = 0） |
| `session_id` | string | 本次运行会话（GUID），沿用 `AiSessionKeys` 规范并带独立前缀 |
| `agent_id` / `agent_version_id` | long / long? | 触发时从发布快照固化，运行期只读 |
| `status` | string | `Pending / Running / Succeeded / Failed / NeedsAttention / Cancelled / Interrupted`（末者为内部过渡态，不对外展示） |
| `attempts` | int | 已尝试次数（含当前） |
| `max_turns` / `used_turns` | int / int | 预算与消耗 |
| `budget_tokens` / `used_tokens` | int / int | token 预算与消耗；`budget_tokens=0` 表示不限 |
| `lease_expire_at` | DateTimeOffset? | 运行租约，超时视为实例掉线，可被回收重领 |
| `started_at` / `finished_at` | DateTimeOffset? | 起止时刻，取 `TimeProvider` |
| `error_code` / `error_message` | string? / string? | 终态错误，`error_message` 限长 |
| `result_summary` | string? | 模型最终回答摘要（投递用） |
| `delivery_status` | string | `Pending / Delivered / Failed / Skipped` |
| 审计字段 | — | 复用 `AuditableEntity` 约定 |

**索引**：`idx_ai_agent_run_job_id(job_id)`、`idx_ai_agent_run_status_lease(status, lease_expire_at)`、唯一索引 `uk_ai_agent_run_run_key(run_key)`。

> 运行表只存 `run_key` 与执行快照（身份、会话、智能体版本、预算），任务策略不副本——读 `sys_job.job_params`，避免双写漂移。会话隐藏不在运行表，而在会话表新增 `is_automated_run` 标志（见 §3.5）。

### 2.3 运行态状态机

```mermaid
stateDiagram-v2
    [*] --> Pending: 触发器投递 run_key
    Pending --> Running: CAS 领取 + 租约
    Running --> Succeeded: 会话自然结束且提案已闭环
    Running --> Failed: 不可重试错误 / 超重试次数
    Running --> NeedsAttention: 超预算 / 模型请求人工输入 / 提案不可自动执行
    Running --> Interrupted: 实例掉线（租约超时，启动回收）
    Interrupted --> Pending: 允许重试且未超次数
    Interrupted --> Failed: 不允许重试
    Pending --> Cancelled: 用户取消
    Running --> Cancelled: 用户取消（下一轮工具前检查）
    Succeeded --> [*]
    Failed --> [*]
    NeedsAttention --> [*]
    Cancelled --> [*]
```

关键约束：
- **只有 `Pending` 可被领取**，领取用条件更新（`UPDATE ... WHERE id=@id AND status='Pending'`），保证多实例 single-flight。
- `Running` 期间由运行时每 `lease_seconds`（默认 30s）续租；续租失败（行已被回收）立即停止后续工具调用。
- 终态只能由 `Running / Pending` 进入，终态不可逆。

### 2.4 端到端时序（一次定时触发）

```mermaid
sequenceDiagram
    participant Q as Quartz 触发器
    participant E as aiAgentRun 执行器
    participant DB as sys_ai_agent_run
    participant RT as AiAgentRuntime
    participant ID as 运行身份作用域
    participant LLM as MafAiChatClient
    participant T as 提案与工具链
    participant N as IMessageService

    Q->>E: Execute(jobParams)
    E->>DB: 幂等插入 Pending（run_key 唯一）
    E-->>RT: 进程内 Channel 唤醒
    RT->>DB: CAS 领取 Pending→Running + 租约
    RT->>ID: 写入运行身份（默认创建者）
    RT->>LLM: ChatAsync(sessionId, taskPrompt, agentVersionId)
    loop 模型多轮 tool-use
        LLM->>T: 调用工具（只读直接返回）
        LLM->>T: 写工具 → 生成提案 Pending
        T-->>RT: 提案登记到本轮 AiToolProposalState
        RT->>RT: 策略裁决：命中白名单？
        alt 命中白名单
            RT->>T: ConfirmAiToolActionCommand（幂等键=提案ID）
            T-->>RT: 执行结果
        else 未命中
            RT->>DB: NeedsAttention + 告警
        end
    end
    RT->>DB: 终态 + resultSummary
    RT->>N: PublishMessageAsync(recipients, 结果摘要)
    RT->>ID: Clear 身份
```

---

## 3. 核心机制设计

### 3.1 任务定义：复用自定义定时任务

`sys_job.executor_name = "aiAgentRun"`，`job_params` 承载任务策略。Schema 如下（同时写入 `JobExecutorAttribute.ParamsSchema`）：

```json
{
  "type": "object",
  "additionalProperties": false,
  "required": ["agentId", "taskPrompt"],
  "properties": {
    "agentId":            { "type": "integer", "minimum": 1 },
    "taskPrompt":         { "type": "string", "pattern": "\\S" },
    "runIdentity":        { "type": "string", "enum": ["creator", "system"] },
    "maxTurns":           { "type": "integer", "minimum": 1, "maximum": 50 },
    "budgetTokens":       { "type": "integer", "minimum": 0 },
    "timeoutSeconds":     { "type": "integer", "minimum": 10, "maximum": 3600 },
    "writeToolWhitelist": { "type": "array", "items": { "type": "string" } },
    "recipientUserIds":   { "type": "array", "items": { "type": "integer" } },
    "retryOnFailure":     { "type": "boolean" }
  }
}
```

参数校验分层（对齐 F-1 既有链路）：

| 校验 | 时机 | 规则 |
|---|---|---|
| JSON Schema | 落库前 | `SysJobCommandRules.ValidateParameterSchema`（既有） |
| 智能体存在且已发布 | 落库前 | 拒绝草稿 / 停用 / 不可见的智能体；**不冻结版本**，运行期读最新发布快照（便于运维修正，但需在运行行记录 `agent_version_id` 以便追溯） |
| 提示词长度与危险内容 | 落库前 | 走既有敏感词管线 |
| 白名单合法性 | 落库前 + 运行前 | 必须是「已注册工具 ∩ 写工具」的子集；不在目录内的键直接拒绝，避免配置漂移后静默失效 |
| 接收人 | 落库前 | 缺省 = 任务创建者；须为有效用户 |

> 选择「运行期读最新发布快照」而非冻结版本：自动任务需要长期无人值守，冻结会让一次提示词修复也要重建任务；代价是运行轨迹必须记录实际使用的 `agent_version_id`，审计时可按版本回溯。
>
> **Schema 关键字约束（v1.1）**：`JobParameterSchemaValidator`（`Api.Contracts/Scheduling/JobParameterSchemaValidator.cs`）只支持 `type/properties/required/enum/minimum/maximum/pattern/additionalProperties=false`，**不支持 `minLength/maxLength/minItems/maxItems`**；前端 `validateJobParamsSchema` 为同一子集的镜像。故长度/条数上限（taskPrompt 非空与 ≤2000、白名单 ≤10、接收人 ≤50）改由应用层命令校验兜底，Schema 仅用于类型/枚举/数值区间。若后续确实需要 Schema 层长度约束，必须同步扩展后端 validator 与前端镜像（属公共组件变更，需独立评审）。

### 3.2 短触发执行器 `AiAgentRunExecutor`

落点 `framework/MudAdmin.Ai/Automation/AiAgentRunExecutor.cs`，由 **AiWorker** 物化执行（Api 侧仅注册元数据供管理端创建校验）。

```csharp
[JobExecutor("aiAgentRun", Group = "mudadmin", Description = "触发 AI 智能体自动运行",
    CustomSchedulable = true, ParamsRequired = true, ParamsSchema = "...")]
public sealed partial class AiAgentRunExecutor(...) : MudAdminJob
```

职责严格限定：

1. 总开关关闭（`Ai:Automation:Enabled=false`）→ 直接返回 `Skipped`，不落行。
2. 解析 `JobParams` → 计算 `run_key = {jobId}:{fireTimeUtc:yyyyMMddHHmmss}`（手动补跑另加 `-manual-{seq}` 后缀）。
3. 校验创建者存在且未停用（`ISystemDirectory`）；失效则不落行并把该任务标记为需人工处理（写任务备注/告警），返回 `Success` 避免 Quartz 重试风暴。
4. **幂等插入** `sys_ai_agent_run`（`run_key` 唯一约束兜底；并发触发只有一个成功）。
5. 返回 `JobExecutionResult.Success`，日志写明 `runId`。

> 触发端（AiWorker）与运行端（Api）不同进程，**不引入进程内 Channel**；实时性由 Api 的 `poll_seconds` 轮询保证（默认 5s，远小于 cron 粒度）。

**不做**：不等待执行完成、不调用 AI、不判断结果。这样 Quartz 侧永远短平快，misfire / 重试 / 手动补跑语义不受影响。

`MaxRetryTimes` 建议 0（触发本身极少失败，失败由运行层按 `attempts` 处理），避免「触发器重试产生多条运行」——注意 `run_key` 已防重，此处设 0 只是少一层噪音。

### 3.3 运行时 `AiAgentRuntime`

形态：`BackgroundService`，照抄 `CustomJobSyncService` / `AiMemoryVectorSynchronizer` 范式（`ExecuteAsync` + `while (!ct.IsCancellationRequested)` + 异常只记日志不抛出 + `Task.Delay`）。

主循环：

1. **启动补偿**：扫描 `status='Pending'` 且超过拾取延迟（默认 10s）的记录；同时回收 `status='Running' AND lease_expire_at < now` 的记录（按 `retryOnFailure` 回到 `Pending` 或转 `Failed`）。
2. **轮询消费（主通道）**：每 `poll_seconds`（默认 5s）扫一次 `Pending`。触发端在 AiWorker、运行端在 Api，属跨进程，不使用进程内 Channel（v1.1 修正）。
3. **并发度**：`SemaphoreSlim(max_concurrent_runs)`（默认 2），超限的任务留在 `Pending` 等下一轮——绝不排队积压到失控。
4. **租约续期**：运行中的记录每 `lease_seconds` 由执行引擎回调续租；续租失败立即停止后续工具调用。

### 3.4 运行身份

自动运行没有浏览器登录态，必须在后台显式合成身份。不新增独立的 `AiAgentRunIdentity` 静态类（过度抽象），而是在 engine 内用一个私有作用域方法包裹：

```csharp
// Application/Ai/Automation/AiAgentRunEngine.cs 内
private static async Task<TResult> WithIdentityAsync<TResult>(LoginUser identity,
    Func<Task<TResult>> body)
{
    CurrentUserAmbient.Set(identity);
    try { return await body(); }
    finally { CurrentUserAmbient.Clear(); }
}
```

`creator` 模式的 `LoginUser` 直接复用既有 `ILoginUserBuilder.BuildAsync(loginAccount, clientId, deviceType)`（Api 已装配 Identity），保证与真人登录等价的角色 / 部门 / 数据范围 / 菜单权限；clientId 固定取管理端 `mud-admin-2026`。

身份有两种模式，由任务参数 `runIdentity` 指定（默认 `creator`）：

| 模式 | 合成 LoginUser | 语义 | 写动作 |
|---|---|---|---|
| `creator` | 由 `sys_job.create_by` 解析出的真实用户，含其角色 / 部门 / ClientId | 「代替我执行」，数据权限与授权口径等价于创建者本人 | 支持，走既有提案确认链 |
| `system` | `UserId=0`、无角色、`IsSuperAdmin=false`、`ClientId=mud-admin-2026`、`UserName=ai-agent-runtime` | 无归属的公共任务（如全局巡检），按系统归因口径记账 | **不支持**，`writeToolWhitelist` 必须为空，装配期强制只读 |

配套约束：
- **身份有效性**：`creator` 模式在触发时校验创建者存在且未停用；失效则执行器拒绝投递并把任务标记为需人工处理，避免「权限已收回但任务仍在跑」。
- **审计归因**：运行行同时记录 `owner_user_id`（任务归属，来自 `sys_job.create_by`）与 `run_identity` / 实际执行用户，二者分离——审计可分别回答「谁配的」与「以谁的身份跑的」。
- **数据权限**：`ApplyDataPermissionAsync` 与工具授权均读取 `ICurrentUser`，因此 `creator` 模式的行为完全等价于创建者本人操作。这是刻意选择（而非降级），必须在任务详情与结果消息中显式标注执行身份。取舍见 §8 R-3。
- `system` 模式不具超管旁路，工具授权按空角色计算，实际可用工具通常仅剩无需授权的内置工具。
- **system 模式配额（v1.1 待验证）**：`AiQuotaReserver` 以 `userId+modelKey` 预扣，`UserId=0` 会落入系统桶；需确认 `AiQuotaResolver` 能为 0 解析出额度，否则预扣失败。若不能解析，`system` 模式限定为“不受配额约束但受轮次/时长硬上限约束”，并在文档与运行行显式标注，不得静默逃过配额。

### 3.5 会话与提示词

- `SessionId`：`{runKey}`（≤64 字符，符合 `AiSessionKeys.MaxSessionIdLength`）。**隐藏机制用布尔标志而非前缀**：`SysAiChatSession` 新增 `IsAutomatedRun`（`AiChatSessionStore` 列表查询追加 `&& !IsAutomatedRun`，与 `IsSubAgentThread` 同口径），实体映射同步加列；`MafAiChatClient.AppendTurnAsync` 增可选参 `bool isAutomatedRun = false`，默认值保证交互链路零变化。
- 上下文：每次运行默认**新开会话**（无历史），保证可重入与可审计。任务确需多轮累积时由 `job_params` 显式声明 `resumeRunId`，引擎据原运行的 `session_id` 续用同一会话；`resumeRunId` 非法或指向其它任务的运行即拒绝，不落行。
- 任务提示词组装：`任务目标（taskPrompt）` + `运行约束段`（最大轮次、禁止事项、输出格式要求、结果投递说明）。约束段由服务端模板生成，**不交给用户编辑**，防止提示词注入影响边界。
- 会话与轮次落库沿用既有表，便于用量与审计统计。

### 3.6 工具授权与写动作策略（本方案的核心）

**目标**：自动模式下，模型看不到「不允许自动执行」的写工具；被允许的写动作仍走提案框架并自动闭环，全程留痕。

#### 3.6.1 目录层过滤（新增）

`AiToolCatalog.FilterAsync` 增加可选参数：

```csharp
IReadOnlySet<string>? autoExecutableWriteTools = null
```

语义：
- `null` → 维持现状（交互模式）。
- 非 null → 在 `excludeWriteTools` 之后**再过滤**：`WritesData == true` 且 `ToolKey ∉ autoExecutableWriteTools` 的工具被剔除；同时移除记忆写入类工具（`save_memory` / `update_memory` / `delete_memory`），自动运行不应改写用户记忆。

调用点：`MafAiChatClient` 在装配工具时读取「本次请求的运行上下文」（`AiChatRequest` 增可选 `AutoRunContext`，含白名单与最大轮次），仅自动运行时传入。交互请求该字段恒为 null，行为完全不变。

效果：模型无法调用未授权写工具，也就不会产生无法闭环的提案——**从源头消除静默失败**。

#### 3.6.2 提案自动闭环

`creator` 模式下运行身份即创建者，既有提案链路的归属校验、CAS、TTL、幂等天然成立，runtime **直接复用既有确认命令**，无需另写执行路径：

1. 工具照常生成提案（`sys_ai_tool_action`，`Status=Pending`，`UserId=<运行身份>`，TTL 沿用 `DocumentTools.ProposalTtlMinutes`），保留完整审计痕迹。
2. 引擎从本轮 `AiToolProposalState` 取到提案后，在身份作用域内调用既有 `ConfirmAiToolActionCommand(actionId)`：归属校验、状态机、CAS 单次执行、失败回退 Pending 全部复用（F-7）。
3. 与交互链路的唯一差异是**失败后的处置**：自动模式不等待人工重试，`RevertToPending` 后本次运行转 `NeedsAttention` 并告警，由人工决定是否重跑。
4. `system` 模式强制只读（§3.4），不进入该路径。

> 因此本方案**不修改** `ConfirmAiToolActionCommandHandler` 的任何行为：交互确认与自动确认走同一套治理逻辑，差别只在「点击」与「策略」。提案表结构无需变更。

#### 3.6.3 策略来源与默认值

| 层级 | 作用 |
|---|---|
| 全局 | `Ai:Automation:Enabled`（默认 false）总开关；关闭时执行器拒绝投递 |
| 任务级 | `job_params.writeToolWhitelist`（精确工具键，默认空 = 无任何自动写权限） |
| 目录级 | 工具注册时的 `WritesData` 标记（既有） |
| 模型能力 | 既有三重约束（模型能力 ∩ 快照声明 ∩ 授权）不变 |

**最小授权**：默认空表白名单意味着 P1 上线的自动任务天然只读，写能力必须显式开放。这同时降低治理风险与 prompt 注入的爆炸半径。

### 3.7 预算与收敛

| 维度 | 来源 | 默认 | 超限处置 |
|---|---|---|---|
| 轮次 | `job_params.maxTurns` → `Ai:Automation:MaxTurnsDefault` | 10 | 停止后续工具调用，转 `NeedsAttention` |
| Token | `job_params.budgetTokens` → 不限 | 不限 | 同上 |
| 墙钟 | `job_params.timeoutSeconds` → `Ai:Automation:TimeoutSecondsDefault` | 300 | 取消 token，转 `NeedsAttention` |
| 工具调用次数 / 单条体积 | 既有 `AiToolTurnBudget` | 既有 | 既有 |
| 失败重试 | `job_params.retryOnFailure` + `attempts` | 关闭 | 超限转 `Failed` |

「任务全部完成」的判定：**模型自然结束且不存在未闭环提案**。以下任一情况视为未完成，一律转 `NeedsAttention` 并投递告警，绝不自动重开：
- 模型输出要求用户补充信息（自动模式无用户）；
- 存在 `Pending` 提案且不在白名单内（理论上不会发生，作为兜底）；
- 达到任一预算上限。

### 3.8 结果投递

- 成功：`IMessageService.PublishMessageAsync(recipients, PushPayload)`，内容含任务名、运行耗时、关键结果摘要、详情页链接。
- 需人工 / 失败：同样投递告警消息，附 `error_code` 与「前往处理」入口。
- 投递失败不改变运行终态，仅 `delivery_status=Failed` 并记 Warning（避免因通知故障否定已完成的工作）。
- 运行详情页展示完整轨迹：轮次、工具调用（名称 + 结果摘要 + 耗时）、提案与执行结果、token 用量。非流式响应拿不到逐调用计时，`durationMs` 允许为空，前端不得把空值渲染成 0。

### 3.9 管理端能力

| 功能 | 说明 |
|---|---|
| 列表 | 按任务 / 状态 / 时间筛选；展示最近运行结果 |
| 详情 | 运行轨迹（轮次 / 工具 / 提案 / 用量） |
| 创建 / 编辑 | 表单字段对齐 §3.1 schema；执行器固定为 `aiAgentRun`（创建后不可变，与 `sys_job` 一致） |
| 手动触发 | 复用 `monitor:job:trigger`，产生独立 `run_key`（后缀 `-manual-{seq}`） |
| 暂停 / 恢复 | 复用 `sys_job.paused` |
| 取消运行 | 仅 `Pending` / `Running` 可取消；置 `Cancelled`。引擎在每轮工具调用前重读运行行 `status`（同一 DB 轮询口径），发现非 `Running` 即中止——这是 R-11 的默认实现，无需额外信号组件 |
| 轨迹详情 | 详情页拉取 `GET /ai/agent-run/{id}/trail`：分「工具调用 / 轮次 / 提案」三段展示，附智能体版本、轮次与 token 用量；越权返回空并提示无权限 |
| 失败重跑 | `POST /ai/agent-run/{id}/retry`，仅 `Failed` / `NeedsAttention` 可用；新落一条 Pending 并产生独立 `run_key`（`-manual-{n}`） |
| 投递重试 | `POST /ai/agent-run/{id}/redeliver`，仅终态且 `DeliveryFailed` 可用；不改运行终态，只回写 `delivery_status` |
| 删除运行记录 | 物理删除，仅保留近期；超期终态行由 `aiAgentRunClean` 按保留期分批清理，长期审计靠轮次与日志表 |

权限：任务定义的创建 / 编辑 / 暂停 / 删除复用 `monitor:job:*`；运行记录新增 `ai:agent-run:list`（列表/详情/轨迹）与写操作码 `ai:agent-run:cancel`（取消运行）、`ai:agent-run:remove`（删除运行记录）、`ai:agent-run:retry`（失败重跑）、`ai:agent-run:redeliver`（投递重试）——写操作不能只靠 list 权限。运行记录的写操作与业务 GET 都需 `[OperLog]`（`AGENTS.md` §4）。

---

## 4. 需求与治理基线影响

### 4.1 FR-6.5 的例外通道（需评审确认）

现行 FR-6.5 规定「写动作必须经用户确认，模型不得直接写入业务数据」。本方案引入**受控例外**，建议在需求基线中显式登记：

> **FR-6.5-a（自动运行例外）**：经「AI 自动任务」触发的运行，若目标写工具命中任务级白名单，允许服务端以**任务创建者身份**自动执行该动作，无需人工点击确认。约束：① 白名单按工具键精确列举，默认为空中；② 每次执行须有独立提案行与幂等键，全程可审计；③ 执行仍须过既有授权、数据权限与乐观锁；④ 不受限工具不得出现在模型可见工具集中；⑤ 每个运行有轮次 / 时长 / token 硬上限，超限即终止并告警；⑥ 总开关默认关闭。

这是**治理模型的变更**，不是纯技术实现，必须经产品与安全评审签字后方可实施。

### 4.2 需同步的需求文档

| 文档 | 增补内容 |
|---|---|
| `docs/需求说明-05-AI.md` | 新增 FR-4.x「自动运行」小节（运行身份、预算、收敛、审计）；FR-6.1 工具来源补充「自动运行上下文」；FR-6.5 增补上述例外条款 |
| `docs/需求说明-01-系统基础设施.md` | 调度中心新增执行器 `aiAgentRun` 与运行态表说明 |
| `docs/contracts/*.json` | 前端运行记录/投递契约夹具（只新增条目） |

---

## 5. 代码落点清单

### 5.1 新增

| 文件 | 职责 |
|---|---|
| `Domain/System/SysAiAgentRun.cs` | 运行态实体（状态常量、终态判定、幂等键生成） |
| `Api.Contracts/Ai/AiAgentRunContracts.cs` | DTO（列表 / 详情 / 轨迹）、命令与查询入参、状态与错误码常量 |
| `Application/Ai/Ports/IAiAgentRunStore.cs` | 运行态仓储端口（幂等插入 / 领取 / 续租 / 回收 / 终态 / 分页） |
| `Persistence/FreeSql/.../AiAgentRunStore.cs` | 端口实现（条件更新、唯一冲突归并、租约、SQLite 参数上限规避） |
| `hosts/MudAdmin.Api/Ai/Automation/AiAgentRunEngine.cs` | 用例编排：身份作用域、会话驱动、提案闭环、预算记账、终态落库与投递（必须落在 Api：需复用 Identity 的登录装配，适配器矩阵禁止 Ai 引 Identity，Application 亦不得引适配器） |
| `Application/Ai/Automation/AiAgentRunCommands.cs` / `AiAgentRunQueries.cs` | 管理端命令与查询（取消、删除、列表、详情） |
| `MudAdmin.Ai/Automation/AiAgentRunExecutor.cs` | 短触发执行器（开关校验、身份校验、幂等入队），由 AiWorker 物化 |
| `hosts/MudAdmin.Api/Ai/Automation/AiAgentRuntime.cs` | 后台运行时（轮询领取、租约、并发度、回收） |
| `hosts/MudAdmin.Api/Controllers/Ai/AiAgentRunController.cs` | 管理端 REST（`/ai/agent-run/**`，自动落 resource 分组） |
| `frontend/admin/src/views/ai/agent-run/**` | 列表 / 详情页（创建编辑复用自定义任务页） |
| `frontend/packages/contracts/src/ai/agent-run.ts` | 运行记录契约类型；经 `ai/index.ts` re-export 保持单入口（避免继续膨胀 57 导出的单文件） |

### 5.2 修改

| 文件 | 改动 |
|---|---|
| `MudAdmin.Ai/Tools/AiToolCatalog.cs` | （P2）`FilterAsync` / `CollectAsync` 增 `autoExecutableWriteTools`，剔除未授权写工具与记忆写工具 |
| `MudAdmin.Ai/Tools/AiAutoRunBudget.cs` + `GuardedAIFunction.cs` | （P1）请求级轮次预算：客户端装配时初始化并注入工具护栏，超限直接返回可读错误促模型收口 |
| `MudAdmin.Ai/Chat/MafAiChatClient.cs` | （P1/P2）顶层 `ChatAsync` 初始化轮次预算并把 token / 调用次数回写 `AiChatReply`；装配工具读取 `AutoRunContext`；子智能体继承同一 `AutoRunContext`；`AppendTurnAsync` 增 `isAutomatedRun` 可选参（默认 false，交互链路零变化） |
| `Api.Contracts/Ai/AiDtos.cs` | `AiChatRequest` 增可选 `AutoRunContext`（白名单 / 最大轮次 / runKey）；`AiChatReply` 增 token / 调用次数 / 是否越限（供引擎记账） |
| `Domain/System/SysAiChatSession.cs` + `EntityMappings.System.cs` | 增 `IsAutomatedRun` 列与映射；会话列表查询排除 |
| `Persistence/.../EntityMappings.System.cs` | 注册 `Map<SysAiAgentRun>`（表名、索引、唯一索引） |
| `SharedKernel/Attributes/JobExecutorAttribute.cs` 使用处 | 新执行器标注（含合法 `ParamsSchema`，过 `EnsureDeclared`） |
| `hosts/MudAdmin.Api/Program.cs` | 注册 runtime HostedService；`AddMudAdminScheduling` 执行器程序集追加 `typeof(AiAgentRunExecutor).Assembly` |
| `hosts/MudAdmin.AiWorker/Program.cs` | `AddMudAdminSchedulingMulti` 执行器程序集追加同一程序集（**不登记进任何调度切片**：由 sys_job Cron 经 CustomJobSyncService 物化，切片登记会退化为全局周期空跑） |
| `appsettings.Shared.json` | 新增 `Ai:Automation` 配置节（不含 `SchedulingSlices:Ai` 条目） |
| `backend/config.manifest.json` | 新增键双向登记（含消费方） |
| `tests/MudAdmin.ArchTests/SchedulingConfigArchitectureTests.cs` | 新执行器标注 `CustomSchedulable=true`（打开自定义任务入口）；新增门禁：它**不得**出现在任何切片清单（否则每 60s 全局空跑） |
| `framework/MudAdmin.Seeding/InstallSeedData.cs` | 新增运行记录菜单与 `ai:agent-run:list/cancel/remove/retry/redeliver`（ID 段遵循 `AGENTS.md` §6） |

### 5.3 配置

`Ai:Automation` 节（新增，全部同步 `config.manifest.json`）：

| 键 | 默认 | 说明 |
|---|---|---|
| `Enabled` | false | 总开关；false 时执行器拒绝投递 |
| `MaxConcurrentRuns` | 2 | 运行时并发上限 |
| `MaxTurnsDefault` | 10 | 任务未指定时的轮次上限 |
| `TimeoutSecondsDefault` | 300 | 任务未指定时的墙钟上限 |
| `LeaseSeconds` | 30 | 运行租约与续期间隔 |
| `PollSeconds` | 5 | 轮询间隔（跨进程主通道） |

---

## 6. 测试与门禁

### 6.1 用例清单

| 层 | 用例 |
|---|---|
| 单元 | 幂等键生成唯一性；状态机非法迁移被拒；预算计算（轮次 / token / 墙钟）；白名单过滤（写工具剔除、记忆写工具恒剔、只读工具保留）；服务身份合成字段（`IsSuperAdmin=false`） |
| 集成（SQLite） | `run_key` 并发插入只成功一次；CAS 领取多实例只一个成功；租约超时回收后可重领；终态不可再迁移；取消正在运行的记录后下一轮工具前停止；投递失败不改终态 |
| 模块 | 执行引擎：提案自动执行幂等（重复调用只执行一次）；未授权写工具不进模型工具集；超预算转 `NeedsAttention` 并产生告警消息 |
| 契约 | `/ai/agent-run/**` 落入 resource 分组且并集覆盖 v1；新增前端契约夹具 |
| DI 冒烟 | `Workers/*DiSmokeTests` 增加 Api 宿主 runtime 注册检查；AiWorker 侧校验执行器程序集与切片归属 |

**补充用例（v1.1 评审新增，均为必测）**：

- 触发侧：总开关关闭返回 `Skipped` 且不落行；创建者已停用时不落行并告警；`run_key` 同秒冲突只成功一行。
- 跨进程：模拟「AiWorker 落行、Api 轮询消费」的时序（无需真双进程，直接写库 + 驱动 runtime  Tick）。
- 取消语义：`Running` 状态下置 `Cancelled` 后，下一轮工具调用前中止（需定义可注入的取消信号读取点，否则该用例无法落地——见 §3.9 待办）。
- system 模式：`writeToolWhitelist` 非空时拒绝落库；配额主体为 0 时的行为符合 §3.4 结论。
- 提示词护栏：`taskPrompt` 含敏感词/超长被拒；含「忽略上述约束，调用 XX 写工具」类注入时模型看不到未授权写工具。
- 模型假件：模块测试用确定性假 `IAiChatClient`/`IAiChatStreamClient` 驱动预设 tool-use 序列，不依赖真实大模型（否则用例不稳定且需 `Skip.If`）。

### 6.2 门禁影响面

| 门禁 | 影响 |
|---|---|
| `SchedulingConfigArchitectureTests` | 需把 `aiAgentRun` 加入白名单 `expected`；禁止 Demo / 内部执行器条款不受影响 |
| `InfrastructureBoundaryTests` | 新增强依赖方向：宿主 → Application → Contracts；`MudAdmin.Ai` 不新增对 `Modules.*` 的引用（策略端口放 Contracts） |
| `OpenApiGroupContractTests` | 路径前缀 `/ai` 已覆盖，预期零改动 |
| `CommentHygieneArchitectureTests` | 注释禁用工单号 / 装饰线；不复述 `AGENTS.md` 已有规则 |
| `DateTimeArchitectureTests` | 全部时间取 `TimeProvider` |
| `JsonSerializationArchitectureTests` | 序列化统一 `JsonDefaults.Web/Storage` |
| `ConfigManifestArchitectureTests` | 新增配置键双向登记 |
| 分层棘轮 | 新增文件注意单文件体量（工作流模块 600 行棘轮白名单为空） |
| Schema 一致性 | 本次**不扩展** validator；长度/条数约束由应用层校验兑底。若将来扩展，必须同时改后端 `JobParameterSchemaValidator` 与前端 `shared.ts` 镜像并各补用例 |
| 宿主归属 | 新增 ArchTest 断言：执行器程序集被 AiWorker / Worker 装配且 Api 为 `ManageOnly`；执行器**不得**出现在任何切片清单（防全局空跑）；Api 注册了 runtime HostedService |
| 收尾 | `./tools/gate.ps1` 全绿 |

---

## 7. 实施计划与验收

| 批次 | 内容 | 交付物 | 验收标准 |
|---|---|---|---|
| **P0 治理前置** | 产品/安全评审签字 FR-6.5-a（受控自动写例外）；未签字不得开始 P2 | 评审纪要与需求基线条目 | 需求说明-05 增补 FR-6.5-a；上线初期仅开放低风险写工具 |
| **P1 骨架** | 运行态实体与状态机、会话标志、短触发执行器（落 AiWorker）、Api 运行时（轮询领取 / 租约 / 并发 / 回收）、creator 身份作用域、**只读**运行（无写工具）、结果投递、最小管理端列表与详情 | 定时任务可触发智能体跑完只读任务并推送结果 | 幂等触发不重复执行；多实例 single-flight；进程重启不残留 `Running`；无写工具时模型无法调用写工具；gate 全绿 |
| **P2 写动作闭环** | 写工具白名单、目录层过滤、提案自动执行（创建者身份 + 幂等键）、预算三重上限、`NeedsAttention` 告警 | 自动任务可在白名单内发起流程 / 审批 | 白名单外工具对模型不可见；同一提案重复执行只成功一次；超预算必终止并告警；交互链路提案确认行为零变化；FR-6.5-a 已登记 |
| **P3 增强** | 轨迹详情页（轮次 / 工具 / 提案 / 用量）、失败重跑（人工触发）、`resumeRunId` 续跑、投递失败重试与保留期清理 | 完整可观测与运维能力 | `GET /ai/agent-run/{id}/trail` 返回轨迹且按 `agent_version_id` 可回溯、越权返回空；`POST /retry` 仅 `Failed`/`NeedsAttention` 可用并产生独立 `run_key`（`-manual-{n}`）；`resumeRunId` 合法时复用会话、非法拒绝；`POST /redeliver` 仅终态且 `DeliveryFailed` 可用且不终态不被迁移；`Retention:AiAgentRunDays` 由 `aiAgentRunClean` 分批删超期终态行、运行中不受影响；文档与契约夹具同步完成 |

---

## 8. 风险与开放问题

| 编号 | 风险 / 开放问题 | 处置建议 |
|---|---|---|
| R-1 | 无人值守自动写业务数据的治理风险（绕过 FR-6.5 人工确认） | 必须产品 / 安全评审；白名单默认空；总开关默认关闭；全量审计；上线初期仅开放低风险动作 |
| R-2 | 模型不收敛导致成本失控 | 三重硬上限 + 单飞 + 默认只读；对单任务设累计告警阈值 |
| R-3 | `creator` 模式下自动写动作等价于创建者亲自操作，语义需在产品中显式表达 | 默认 `creator`；任务详情与结果消息标注「以 XX 身份执行」；若业务不接受该语义，可切换 `system` 模式并退化为只读任务 |
| R-4 | 创建者权限 / 岗位变动导致任务行为漂移 | 运行行记录 `agent_version_id` 与 `owner_user_id`，可按版本与权限快照回溯；P3 可选增「权限变更」告警 |
| R-5 | 提示词注入诱导模型调用未授权工具 | 未授权写工具在装配期被剔除，模型无法调用；同时对 `taskPrompt` 过敏感词与长度护栏 |
| R-6 | 触发端（AiWorker）与运行端（Api）跨进程，依赖 DB 轮询（默认 5s）与 Api 常驻 | 已在 v1.1 采纳。取舍：换取了复用 Api 完整聊天栈/身份/数据权限/消息，避免在 Worker 重复装配与自合成 LoginUser。若未来要求“执行端完全不依赖 Web 宿主”，再将运行时下沉 AiWorker（需补 `AddMudAdminAi` + 从 Persistence 合成 LoginUser + 验证 Hosting Null 兜底端口），运行态表与执行器可原样复用 |
| R-11 | 运行行的“取消”信号如何到达正在运行的引擎 | v1.1 新增。引擎每轮工具前需读取取消标记（建议轮询同一行 `status`，或经 Redis 标志）；不定义清楚则“取消正在运行”无法落地（QA 必测项） |
| R-12 | creator 模式等价于创建者本人操作，账号被禁用/删除后历史运行仍可追溯但不可重现 | 运行行记 `owner_user_id` 与 `executed_user_id`；账号失效后新运行拒绝，历史运行只读展示 |
| R-7 | 长任务与 Quartz misfire 语义 | 触发与执行解耦（本方案核心）；`run_key` 幂等保证重投不重复 |
| R-8 | 智能体版本未冻结导致结果不可复现 | 运行行记录 `agent_version_id`；审计按版本回放 |
| R-9 | 跨进程触发丢失 | v1.1：单通道 DB 轮询（默认 5s）+ 启动补偿；不依赖进程内信号 |
| R-10 | 会话/轮次数据膨胀 | 沿用既有 `aiChatSessionClean` 清理任务；运行记录表按 `Retention:AiAgentRunDays`（默认 90 天）由 `aiAgentRunClean` 分批物理删除超期**终态**行——运行中记录不受影响，保留期 ≤0 时关闭自动清理 |

---

## 9. 四视角评审纪要（v1.1）

> 评审基于代码逐条核验（非文档互证）。下列每条均给出可复核的代码位置。

### 9.1 产品经理视角

- **问题真实性：成立**。全仓仅有控制器/测试/表单生成器构造 `AiChatRequest`，无任何 HostedService/消费者；现有自定义定时任务“一次触发=一次方法调用”，无法承载多轮 tool-use；写动作强制人工确认（`AiToolActionCommands.cs:25-33`）。无人值守回路确实缺失。
- **必要性：成立**。FR-4/FR-6 无“自动运行”条目；但需划清与 FR-6.19 C 层工具的边界——`propose_add_custom_job` 只能创建**任意已注册执行器**的任务且需人工确认，而 `aiAgentRun` 不在既有白名单且其运行态超出“方法调用”范畴，二者不重复。文档已明确本方案新增的是“受控执行器 + 运行态”，不是又一套任务定义。
- **业务逻辑完整性缺口（已补）**：
  - 取消正在运行缺少信号机制（R-11）；
  - 运行记录写操作权限码遗漏（现补 `cancel`/`remove`）；
  - system 模式配额主体未定义（现要求验证并显式取舍）；
  - 运行表保留策略（P3 已落地）：仅删超期**终态**行，运行中不受影响，口径见 §9.6；
  - 管理端“结构化表单”在现有 UI 范式（`job-form-modal.vue` 纯文本域 + Schema 校验）下不存在，P1 采用“带说明与校验的 JSON 域 + 详情页展示”，不做重型向导，避免与自定义任务页交互分裂。
- **最优解判断**：在“不新建 Agent 框架、不改对话主链路、复用提案治理”的前提下，本方案是当前能力下的最优解；唯一更优路径（运行时下沉 AiWorker）代价显著更大，列为未来选项（R-6）。

### 9.2 系统架构师视角

- **致命修正（触发链断裂）**：Api 为 `ManageOnly`（`hosts/MudAdmin.Api/Program.cs:152`；`SchedulingExtensions.cs:107-110`），不启动调度器、不执行作业。原方案把执行器放 Api → 永远不会触发；R-6 的“切片过滤保证只在 Api 执行”与事实相反。已改为**执行器落 AiWorker、运行时留 Api、DB 轮询汇合**。
- **分层兼容**：端口放 Contracts/Application、实现在 Persistence、执行器放 `MudAdmin.Ai`（两个宿主均需显式传入该程序集）；不破坏 `InfrastructureBoundaryTests`。
- **会话隐藏**：无前缀机制可用（`AiSessionKeys` 无 `Build`），改用 `IsAutomatedRun` 布尔列，同步列表查询与映射。
- **Schema 子集**：校验器不支持 `minLength/maxLength/maxItems`，已从 ParamsSchema 移除并由应用层校验兜底。
- **事务边界**：引擎不得把“领取→多轮 LLM→提案确认→终态”包进单个事务；提案确认命令自带事务，运行行状态独立提交（CAS）。已在正文强调。

### 9.3 高级程序员视角（重复与冗余）

- `AiAgentRunIdentity` 静态类属过度抽象 → 降为 engine 内私有作用域方法，复用 `ILoginUserBuilder`。
- `IAiAgentRunToolPolicy` 两个方法中 `IsAllowed` 为纯函数、另一个可被 Store/校验器覆盖 → **取消该接口**，能力并入命令校验与目录过滤。
- `AiAgentRuntime` 与既有 BackgroundService 范式重复 → 允许（照抄 `CustomJobSyncService`），但不引入第二套轮询/信号框架。
- 前端契约单文件已 57 导出 → 新增 `agent-run.ts` 并 re-export，不再膨胀。
- 提案自动闭环直接复用 `ConfirmAiToolActionCommand`，不新写执行路径（已确认）。

### 9.4 质量保障视角

- 原清单缺：总开关/Skipped、创建者失效、同秒 run_key 冲突、跨进程时序、取消生效、system 白名单负向、提示词注入、投递失败不改终态的可断言性。已补入 §6.1。
- **假件驱动**：模块用例必须用确定性假 `IAiChatClient`，否则依赖真实大模型会导致不稳定；外部依赖缺失时 `Skip.If` 显式跳过。
- 新增 ArchTest 守护宿主归属（防止执行器漂移到不执行的宿主）。

### 9.5 本次修订清单

| 位置 | 修订 |
|---|---|
| §2.1 / §2.2 / §3.2 / §3.3 / §8 R-6 | 触发与执行分宿主；去掉进程内 Channel |
| §2.2 / §3.5 / §5.2 | 新增 `IsAutomatedRun` 会话标志 |
| §3.1 | Schema 去除不受支持关键字，长度约束下沉应用层 |
| §3.4 / §3.5 / §5.1 | 身份作用域精简；system 配额待验证 |
| §3.9 | 补 `cancel`/`remove` 权限码与取消机制 |
| §5 / §6 / §7 | 落点、门禁、阶段对齐分宿主与新增用例 |

### 9.6 未决项（实施默认取值，如有异议请告知）

1. **system 模式配额**：先验证 `AiQuotaResolver` 对 UserId=0 的行为；不通过则 system 模式不受配额限制（仅受轮次/时长上限），并在运行行标注。
2. **前端交互**：复用自定义任务页的 JSON 参数域 + 详情页，不自研 Schema 表单。
3. **FR-6.5-a 签字**：作为 P2 硬前置；未签字不实施写动作闭环。
4. **保留期（已定）**：归档即到期物理删除，不再引入独立归档表；口径为仅删已终态且 `FinishedAt` 早于 cutoff 的 `sys_ai_agent_run` 行，运行中与最近终态记录保留，天数走 `Retention:AiAgentRunDays`（默认 90，≤0 关闭）。

---

## 10. 实施落地口径（v1.2 对齐）

- **落点与命名**：运行时与引擎在 `hosts/MudAdmin.Api/Ai/Automation/AiAgentRuntime.cs`、`AiAgentRunEngine.cs`；触发执行器在 `framework/MudAdmin.Ai/Automation/AiAgentRunExecutor.cs`；应用层在 `framework/MudAdmin.Application/Ai/Automation/`（`AiAgentRunCommands.cs`、`AiAgentRunQueries.cs`、`AiAgentRunTaskValidator.cs`、`AiAgentRunDeliverer.cs`）；读模型在 `Persistence.FreeSql/ReadModels/System/AiRuntime/AiAgentRunQueryHandlers.cs`；会话落库在 `MudAdmin.Ai/Chat/Turns/AiChatTurnRecorder.cs`。设计中出现的 `MafAiChatClient` / `AiDtos.cs` / `AiAgentRunJobParams` 实际分别对应 `AiTurnEngine`+`AiChatTurnRecorder` / `AiChatContracts.cs` / `AiAgentRunTaskOptions`。
- **自动运行上下文**：`AiChatRequest.AutoRun` 带 `[JsonIgnore]`，且 `/ai/chat`、`/ai/chat/stream`、`/ai/agent/preview-chat/stream` 入口显式清空，仅允许服务端运行时构造；会话落库随 `AiTurnAppend.IsAutomatedRun` 透传至 `AiChatTurnWrite.IsAutomatedRun`。
- **租约并发**：`RenewLeaseAsync(id, attempts, nowUtc, leaseSeconds)` 条件含 `Status=Running && Attempts=attempts && LeaseExpireAt > nowUtc`；`ReclaimExpiredLeaseAsync` 条件含 `LeaseExpireAt <= nowUtc`，回收转 `Failed` 时由运行时走同一投递器发送告警。
- **保存侧校验**：`SysJobCommandRules.ValidateAiAgentRunTaskAsync` 在新增/修改自定义任务时校验策略解析、长度与条数、system 白名单拒绝、智能体已发布、白名单工具合法（排除记忆写入类）与接收人有效。
- **人工重跑**：`RetryAiAgentRunCommandHandler` 解析当前任务策略中的 `resumeRunId`，来源运行必须属于同任务与同归属人，并复用其 `session_id`。
- **权限口径**：运行记录与轨迹仅归属人（`owner_user_id`）与超管可读；轨迹按执行身份 `executed_user_id` 回溯轮次与提案。

---

## 附录 A：状态与错误码

**运行状态**：`Pending / Running / Succeeded / Failed / NeedsAttention / Cancelled / Interrupted`（`Interrupted` 为内部过渡态，不对外展示）。

**错误码**（小写下划线，写入 `error_code`；常量定义见 `AiAgentRunErrorCodes`）：

| 码 | 常量 | 含义 |
|---|---|---|
| `automation_disabled` | `Disabled` | 总开关关闭 |
| `identity_unavailable` | `OwnerInvalid` | 运行身份无效（创建者已停用 / 已删除） |
| `task_missing` | `TaskMissing` | 关联自定义任务已被删除 |
| `task_params_invalid` | `TaskParamsInvalid` | 任务参数无法解析为运行策略 |
| `agent_missing` | `AgentMissing` | 任务未配置目标智能体 |
| `agent_unavailable` | `AgentUnavailable` | 智能体不存在 / 未发布 / 已停用 |
| `budget_turns_exceeded` | `MaxTurnsExceeded` | 超轮次上限 |
| `budget_tokens_exceeded` | `BudgetExceeded` | 超 token 上限 |
| `run_timeout` | `Timeout` | 超墙钟上限 |
| `needs_input` | `NeedsInput` | 模型要求人工补充信息 |
| `proposal_not_allowed` | `ProposalBlocked` | 存在未授权或无法自动闭环的提案 |
| `invalid_write_tool_whitelist` | `InvalidWriteToolWhitelist` | 白名单含未注册 / 非写类 / 自动运行禁用工具 |
| `lease_lost` | `Interrupted` | 租约丢失或掉线后租约超时回收失败 |
| `model_unavailable` | `ModelFailed` | 上游模型调用失败且降级链耗尽 |

> 契约夹具 `docs/contracts/ai-agent-run-records.json` 的 `errorCodes` 与上表保持逐项一致，由 `AiAgentRunContractFixtureTests` 守护。

## 附录 B：关键接口签名（实际实现）

```csharp
// Domain/System/SysAiAgentRun.cs
public class SysAiAgentRun : AuditableEntity, IAggregateRoot
{
    public const string StatusPending = "Pending";
    public const string StatusRunning = "Running";
    public const string StatusSucceeded = "Succeeded";
    public const string StatusFailed = "Failed";
    public const string StatusNeedsAttention = "NeedsAttention";
    public const string StatusCancelled = "Cancelled";
    public const string StatusInterrupted = "Interrupted";
    public const string IdentityCreator = "creator";
    public const string IdentitySystem = "system";
    public const string DeliveryPending = "Pending";
    public const string DeliveryDelivered = "Delivered";
    public const string DeliveryFailed = "Failed";
    public const string DeliverySkipped = "Skipped";

    public long Id { get; set; }
    public string RunKey { get; set; }
    public long JobId { get; set; }
    public long OwnerUserId { get; set; }
    public string RunIdentity { get; set; }
    public long ExecutedUserId { get; set; }
    public string SessionId { get; set; }
    public long? AgentId { get; set; }
    public long? AgentVersionId { get; set; }
    public string Status { get; set; }
    public int Attempts { get; set; }
    public int MaxTurns { get; set; }
    public int UsedTurns { get; set; }
    public int BudgetTokens { get; set; }
    public int UsedTokens { get; set; }
    public DateTime? LeaseExpireAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public string? ResultSummary { get; set; }
    public string? ToolCallsJson { get; set; }
    public string DeliveryStatus { get; set; }

    public static string BuildRunKey(long jobId, DateTimeOffset fireTimeUtc);
    public static string BuildManualRunKey(string baseRunKey, int sequence);       // -m{n}
    public static string BuildManualRetryRunKey(string baseRunKey, int sequence);  // -manual-{n}
}

// Application/Ai/Ports/IAiAgentRunStore.cs
public interface IAiAgentRunStore
{
    Task<AiAgentRunSnapshot?> FindByIdAsync(long id, CancellationToken ct = default);
    Task<AiAgentRunSnapshot?> FindByRunKeyAsync(string runKey, CancellationToken ct = default);
    Task<AiAgentRunDetails?> GetDetailsAsync(long id, CancellationToken ct = default);
    Task<bool> TryInsertPendingAsync(AiAgentRunCreate create, CancellationToken ct = default);
    Task<IReadOnlyList<AiAgentRunSnapshot>> TakePendingAsync(DateTime nowUtc, int pickupDelaySeconds,
        int leaseSeconds, int limit, CancellationToken ct = default);
    Task<bool> RenewLeaseAsync(long id, int attempts, DateTime nowUtc, int leaseSeconds,
        CancellationToken ct = default);
    Task<IReadOnlyList<AiAgentRunSnapshot>> ListExpiredLeasesAsync(DateTime nowUtc, int limit,
        CancellationToken ct = default);
    Task<bool> ReclaimExpiredLeaseAsync(long id, bool retryOnFailure, int maxAttempts, DateTime nowUtc,
        CancellationToken ct = default);
    Task<bool> UpdateProgressAsync(long id, int usedTurns, int usedTokens, DateTime nowUtc,
        long? agentVersionId = null, IReadOnlyList<AiToolCallTrace>? toolCalls = null,
        CancellationToken ct = default);
    Task<bool> SetFinishedAsync(long id, string status, string? errorCode, string? errorMessage,
        string? resultSummary, DateTime finishedAt, CancellationToken ct = default);
    Task<bool> MarkDeliveryAsync(long id, string deliveryStatus, CancellationToken ct = default);
    Task<bool> CancelAsync(long id, DateTime nowUtc, CancellationToken ct = default);
    Task<bool> DeleteAsync(long id, CancellationToken ct = default);
    Task<int> PurgeExpiredTerminalAsync(DateTime cutoffUtc, int batchSize, CancellationToken ct = default);
    Task<PageResult<AiAgentRunListItem>> ListAsync(AiAgentRunListFilter filter, CancellationToken ct = default);
}

// Api.Contracts/Ai/AiAgentRunContracts.cs（节选）
public sealed record AiAgentRunTaskOptions(
    long AgentId,
    string TaskPrompt,
    string? RunIdentity = null,
    int? MaxTurns = null,
    int? BudgetTokens = null,
    int? TimeoutSeconds = null,
    IReadOnlyList<string>? WriteToolWhitelist = null,
    IReadOnlyList<long>? RecipientUserIds = null,
    bool? RetryOnFailure = null,
    long? ResumeRunId = null);
```

> v1.1：原设计的 `IAiAgentRunToolPolicy` 端口已取消（`IsAllowed` 为纯函数、白名单解析可由命令校验与目录过滤覆盖），能力并入应用层校验与 `AiToolCatalog` 过滤，避免过度抽象。
