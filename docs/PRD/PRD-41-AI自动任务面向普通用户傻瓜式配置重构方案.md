# PRD-41 · AI 自动任务面向普通用户的傻瓜式配置重构方案（任务定义层 + 结构化创建向导 + 权限解耦）

> 定位：本方案承接 `docs/需求说明-05-AI.md` FR-4.11、FR-17（自动运行与调度 AI 诊断）、`docs/需求说明-01-系统基础设施.md` FR-6.30（`aiAgentRun` 执行器与运行态表）及 `PRD-40`。**不重复**已实施的运行态、执行器、状态机、租约、提案自动闭环、投递与错误码能力；只补齐**「面向普通业务用户的任务定义管理与傻瓜式创建/编辑交互层」**这一净增量缺口，并以当前代码为唯一基线一次到位落地（项目未发布，不做双轨过渡与历史数据兼容）。

| 项 | 内容 |
| --- | --- |
| 文档版本 | v2.1（2026-12-31，信息架构修订：自动任务与运行记录拆为两个平级菜单页） |
| 角色 | 产品经理 + 系统架构师 |
| 状态 | 现行实施方案（承接 FR-17，仅做交互产品化、结构化任务定义端点与权限解耦，不改运行态语义） |
| 适用代码 | 后端 `backend/hosts/MudAdmin.Api/Controllers/AI/AiAutoTaskController.cs`（新增）、`AiAgentRunController.cs`、`backend/framework/MudAdmin.Application/AI/Automation/*`、`backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/AiRuntime/*`、`backend/framework/MudAdmin.Api.Contracts/AI/*`、`backend/framework/MudAdmin.Application/Monitor/SysJobCommands.cs`、`backend/framework/MudAdmin.Seeding/InstallSeedData.cs`、`backend/framework/MudAdmin.SharedKernel/Constants/CustomJobScheduling.cs`、`backend/tests/MudAdmin.ContractTests/Baselines/*`；前端 `frontend/packages/contracts/src/ai/auto-task.ts`、`frontend/admin/src/api/ai/auto-task/*`、`frontend/admin/src/views/ai/agent-run/*`、`frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/ai/agentRun.json` |
| 前置依据 | `docs/需求说明-05-AI.md`（FR-4.11、FR-17.1~FR-17.15）、`docs/需求说明-01-系统基础设施.md`（FR-6.19~FR-6.35）、`docs/产品概览.md`、`PRD-40` |
| 约束前提 | **项目未发布**：不兼容历史数据、不保留过渡双轨、不维护旧端点别名；允许 CodeFirst 重建、允许在同一窗口内调整列宽/端点/权限基线；FR-17 已定案的运行态、身份、预算、白名单、提案自动闭环与错误码原样复用，本文不改写其语义 |

---

## 0. 校验结论与承接边界

### 0.0 本轮校验结论（相对 v1.0 的修订要点）

以 2026-12-30 仓库代码逐文件取证，v1.0 反映的**产品问题全部真实存在**，但**方案层面存在 8 处阻断性缺陷**，已在 v2.0 修正：

| 编号 | 校验视角 | v1.0 的问题（代码事实） | v2.0 修订 |
| --- | --- | --- | --- |
| V-01 | 架构/开发 | **「前端拼装 `jobParams`（方案 A/Phase 1）」不可行**：`agentId`、`recipientUserIds` 是雪花 `long`（>2^53），前端统一按字符串承接收发，无法作为 JSON `integer` 精确嵌入 `jobParams`（`JSON.stringify` 字符串化会被 Schema 拒绝、`Number()` 会丢精度） | **删除方案 A 与前端 `toJobParams/fromJobParams`**。后端提供结构化请求/响应 DTO，`jobParams` 的序列化与反序列化只在后端一处完成 |
| V-02 | 架构/开发 | **`jobParams` 长度硬冲突**：`sys_job.job_params` 列宽 2000 + `CustomJobConstants.MaxJobParamsLength=2000`，而 `Storage` JSON 编码器把中文转义为 `\uXXXX`（6 倍膨胀），2000 字中文提示词 JSON 将达 ~12000 字符；`taskPrompt ≤2000` 实际不可达 | `sys_job.job_params` 改为长文本列（`StringLength(-1)`）、`MaxJobParamsLength` 提升到 20000、前端通用调度表单 `paramsMax` 同步；新增白盒单测锁定「2000 汉字提示词可保存」 |
| V-03 | 产品/权限 | **方案 A 的选项接口权限缺失**：智能体下拉需 `GET /ai/agent/list`（权限 `ai:agent:query`，且为分页接口）、接收人选择器需 `system:user:list`、写工具需 `ai:agent:query`。仅授予 `ai:auto-task:*` 的业务用户下拉全为空 | 新增 `GET /ai/auto-task/options`（已发布且管理端可见的智能体 + 可写工具白名单候选 + 上限/默认值 + 开关状态）与 `GET /ai/auto-task/recipients?keyword=`（仅启用用户、最小字段、限 20 条），权限归属 `ai:auto-task:*`，不再要求 `ai:agent:query` / `system:user:list` |
| V-04 | 产品/架构 | **缺少 AI 总开关暴露**：`Ai:Automation:Enabled` 无任何管理端可读接口，前端无法实现「总开关关闭时禁用保存并启用并提示原因」 | `options` 返回 `automationEnabled` 与后端默认值（`MaxTurnsDefault/TimeoutSecondsDefault`）；保存侧（创建/更新）同步硬校验：总开关关闭时拒绝 `paused=false`，避免仅靠前端 |
| V-05 | 产品/架构 | **表单缺字段与错误映射**：漏了「任务名称」（`sys_job.job_name` 全局唯一必填 1~64）；「接收人允许为空=不推送」与实现相悖（`AiAgentRunDeliverer`：接收人为空回落任务创建者）；「失败重试次数/间隔」映射为 Quartz `MaxRetryTimes/RetryInterval`，与 FR-17.2「建议 0、不依赖调度重试」冲突，却漏了真正的运行级字段 `retryOnFailure` | 补「任务名称」（必填 1~64，重名报错映射到字段）；接收人口径修正为「默认推送给任务创建者，选中他人则覆盖，空即回落创建者」；高级设置只暴露「失败自动重试」开关 → `retryOnFailure`；Quartz 级重试不暴露、不写入（null 继承执行器默认 0） |
| V-06 | 架构/安全 | **方案 B 存在越权面**：`UpdateSysJobCommand/DeleteSysJobCommand/PauseSysJobCommand/ResumeSysJobCommand/TriggerByKeyAsync` 均按 `jobId/jobKey` 直接操作、无执行器与归属校验。仅持 `ai:auto-task:manage` 的用户可借此改/删/触发任意系统自定义任务 | 新增命令统一守卫：`ExecutorName == aiAgentRun` 且（超管 或 `CreateBy == 当前用户`），不满足按「不存在」返回；创建强制执行器与 `jobParams` 由后端生成；列表/详情按归属过滤 |
| V-07 | 产品/QA | **列表可读性列（最近结果）方案 A 无法零改动实现**：`aiAgentRunPage` 只支持 `jobId/status` 且逐任务查询会造成 N+1；`JobInfoVo` 无归属人字段无法做归属过滤 | 后端列表查询批量聚合最新一次运行摘要（两条查询：按任务分组取最大运行行 → 批量取行），一次性返回智能体名称（含已下架/停用时的回退名称与可用性标记）、执行计划结构、同步/触发状态、下次运行、最近结果 |
| V-08 | 架构/文档 | **需求编号冲突与口径不准**：「在 FR-17 增加 FR-17.12」——`FR-17.12~17.15` 已被调度诊断 B 层/受控动作/双闸门/参数 Schema 占用；「Tag 配色走字典」——不存在任务综合状态字典（`sched_job_sync_state` 仅同步状态）；`ai:agent-run:list` 权限名需保留但选项权限需新建；`check:dict-hardcode` 禁止新增硬编码选项数组 | 需求条目改用 **FR-17.16**；综合状态由共享纯函数 `deriveAutoTaskStatus` 计算并用 i18n 文案 + 语义 Tag 颜色渲染（不新增字典类型）；权限新增 `ai:auto-task:list` / `ai:auto-task:manage`，同步种子按钮、权限基线、`pnpm gen:permissions` |
| V-09 | 架构 | **运行记录可见性是本人范围**：`GetAiAgentRunListQueryHandler` 对非超管注入 `OwnerUserId = 当前用户`；`ai:agent-run:list` 本身不越权 | 保留该口径，不改运行记录可见性；「查看运行记录」下钻仍受运行记录读模型归属过滤 |
| V-10 | 开发/复用 | **避免与调度中心重复造轮子**：`JobListSnapshotBuilder`、`SysJobCommandRules`、`AiAgentRunTaskValidator`、`AiAgentRunTaskOptions`、`ISchedulePlanExplainer`、`ICronScheduleValidator` 均已存在，不应重写 | 列表运行态直接复用 `JobListSnapshotBuilder`；保存规则复用 `AddSysJobCommand/UpdateSysJobCommand`；提示词/身份/白名单/接收人校验复用 `AiAgentRunTaskValidator` 与 `SysJobCommandRules`；计划预览复用 `ISchedulePlanExplainer`；仅抽取「自动运行可写工具候选」为共享静态策略供保存校验与 options 共用 |

> 结论：产品问题成立、方向必要；但「前端零后端改动 + 两阶段可选方案 A」不是最优解，**应一次性落地后端结构化端点（原方案 B）+ 权限解耦 + 前端向导**，否则会返工并留下精度与安全缺陷。

### 0.1 承接矩阵（避免重复造轮子）

| 能力 | 归属（已完成/已定案） | 本文动作 |
| --- | --- | --- |
| `aiAgentRun` 自定义调度执行器（触发侧校验 + 幂等落运行态 + 触发执行分离） | 需求说明-01 FR-6.30、需求说明-05 FR-17.2（`MudAdmin.AI/Automation/AiAgentRunExecutor.cs`、`AiAgentRunTaskOptions`） | **复用**，不新增执行器、不改触发语义 |
| 运行态记录、状态机、租约、回收、并发上限、结果投递 | 需求说明-05 FR-17.3~FR-17.8（`SysAiAgentRun`、`AiAgentRuntime`、`AiAgentRunEngine`、`AiAgentRunDeliverer`） | **复用**，不新增任务定义表、不改状态机 |
| 运行记录管理端能力 | FR-17.9 + `AiAgentRunController.cs`（`/ai/agent-run/*`） | **复用**；作为任务列表的下钻视图，不重复实现 |
| 自定义定时任务定义与规则 | FR-6.19~FR-6.35（`AddSysJobCommand`/`UpdateSysJobCommand`、`SysJobCommandRules`、`JobListSnapshotBuilder`、`/monitor/job/*`） | **复用**；新 AI 域端点经 Mediator 编排既有命令，不跨模块直写表、不重写规则 |
| 任务参数解析与校验 | `AiAgentRunTaskOptions`（解析/序列化口径）、`AiAgentRunTaskValidator`、`AiAgentRunTaskSchema` | **复用**；`jobParams` 仅由后端生成 |
| 计划校验与未来触发解释 | `ICronScheduleValidator`、`ISchedulePlanExplainer`（`Contracts/Scheduling`） | **复用**；预览与保存共用 |
| 运行态控制/引用审计/回放闭环 | `PRD-40` | **不涉及** |
| 前端列表/弹窗/选择器范式 | `monitor/scheduler/*`（`useVbenModal` 自定义 `#footer`、`Table`/`VxeGrid`）、`views/ai/eval/eval-set-modal.vue`、`quota-subject-field` | **复用**范式，不另起一套交互风格 |

### 0.2 确认的净增量差距（代码事实）

| 编号 | 类型/优先级 | 差距（代码事实） | 证据 |
| --- | --- | --- | --- |
| G-01 | 入口缺口 / P0 | 「AI 自动任务」菜单只挂运行记录页，无创建入口；种子注释明写任务定义复用调度中心 | `InstallSeedData.cs:192,257`；`api/ai/agent-run/index.ts` 无 create；`agent-run/index.vue` 工具栏仅刷新 |
| G-02 | 可用性缺口 / P0 | 调度中心创建需手填 `jobParams` 裸 JSON 与技术词（执行器/Cron/agentId） | `monitor/scheduler/components/job-form-modal.vue:279-285`；`AiAgentRunContracts.cs:112-185` |
| G-03 | 管理闭环缺口 / P1 | AI 页无任务定义列表/启停/编辑/删除/立即运行 | `agent-run/index.vue` 操作全对运行态；`AiAgentRunController.cs:15` 注释 |
| G-04 | 体验缺口 / P1 | 无空态引导、无人话校验；报错需读懂「执行参数不符合执行器参数契约」 | `agent-run/index.vue` 无空态；`SysJobCommands.cs:253` |
| G-05 | 权限耦合缺口 / P1 | 任务管理复用 `monitor:job:*`；业务用户要么无权要么被授予过宽调度运维权限 | `JobController.cs:96-182`；`AiAgentRunController.cs:15` |
| G-06 | 可读性缺口 / P2 | 任务无独立列表；运行列表无智能体名/结果摘要；任务无「最近结果」 | `agent-run/data.ts:15-72`；`JobInfoVo` 无归属人/最近运行 |

### 0.3 产品经理视角（用户心智）

- **心智模型重塑**：把"配置一条调度任务"重述为"**给一个数字员工布置一项长期工作**"——起个名字、选谁、做什么、什么时候做、结果发给谁。技术细节（执行器、JSON、Cron、agentId）全部隐去。
- **四重断层**：入口断层（在运维领地）→ 词汇断层（执行器/Cron/JSON）→ 交互断层（手写 JSON、查数字主键）→ 反馈断层（报错不可懂）。
- **价值排序**：先"建得出来"（G-01/G-02）→ 再"管得起来"（G-03）→ 再"用得放心"（G-04/G-05）→ 最后"看得明白"（G-06）。
- **默认姿态务实**：底层 `Ai:Automation:Enabled` 默认关闭、写动作仍需白名单治理（FR-6.5/FR-17.7），产品化只降低**配置门槛**，不放松**安全边界**；总开关关闭时仅允许保存草稿并明示原因（前端禁用 + 后端拒绝启用）。
- **关键取舍**：不再提供「前后端共用一套字段拼 jobParams」的伪解耦；用户只面向业务字段，技术契约由后端单点生成。左侧业务主流程一屏完成，高级项渐进披露。

### 0.4 系统架构师视角（一步到位重构决策）

1. **不新建任务定义表、不新建执行框架**：任务定义继续由 `sys_job`（执行器 `aiAgentRun`）承载（FR-17.2 定案）。新增 AI 域轻量控制端点，内部经 Mediator 调用既有 `AddSysJobCommand`/`UpdateSysJobCommand`/`DeleteSysJobCommand`/`PauseSysJobCommand`/`ResumeSysJobCommand` 与 `IJobScheduler.TriggerByKeyAsync`，**命令编排、不跨模块直写表**。
2. **结构化契约取代前端拼 JSON**：`AiAutoTaskBo` 按业务字段入参（`agentId` / `recipientUserIds` 均为字符串雪花 ID），后端转换为 `AiAgentRunTaskOptions` 并用 `JsonDefaults.Storage` 序列化落 `job_params`；列表响应直接返回可编辑结构 + 可读摘要，前端无 `jobParams` 字符串处理。
3. **执行计划也由后端换算**：前端提交 `schedule: { kind: daily|weekly|monthly|custom|manual, time, weekday, dayOfMonth, customCron }`，后端单一函数换算 Quartz Cron 并存 `triggerType/cronExpression`；反向解析同一函数把 Cron 还原为结构（无法匹配则 `custom` 原样展示）。预览下次运行走 `POST /ai/auto-task/preview` 复用 `ISchedulePlanExplainer`，不在前端复写 Cron 语义。
4. **权限解耦**：新增 `ai:auto-task:list`（列表/选项/预览）与 `ai:auto-task:manage`（新建/编辑/启停/立即运行/删除/接收人检索），业务用户无需任何 `monitor:job:*` 或 `ai:agent:query`。所有按 `jobId` 的操作必须通过执行器与归属守卫；非超管只能看到/操作自己创建的任务。
5. **可观测/门禁一致**：新端点落 OpenAPI `resource` 分组（`/ai/*` 前缀自动归组）；显式 `R<T>`；写操作与业务 GET 动作级 `[OperLog]`；权限基线（`permissions.baseline.json`）+ 种子按钮（`InstallSeedData`）+ `pnpm gen:permissions` 同步更新；`jobId` 对外保持字符串。
6. **数据长度修正**：`sys_job.job_params` 与 `MaxJobParamsLength` 扩容，支撑 2000 字中文提示词；前端调度中心通用表单上限同步。
7. **边界明确**：不改 FR-17 运行态语义、不改执行器、不改提案自动闭环、不暴露到 `/mcp`、不做自然语言生成配置（远期）。

### 0.5 与现有需求基线/文档的修订清单

| 文档/基线 | 需修订内容 |
| --- | --- |
| `docs/需求说明-05-AI.md` | 在 FR-17 末尾新增 **FR-17.16「面向业务用户的自动任务配置与管理」**（注意 FR-17.12~17.15 已占用）：结构化任务定义端点 `/ai/auto-task/*`、权限 `ai:auto-task:list/manage`、任务列表/启停/编辑/删除/立即运行/计划预览、选项与接收人检索、归属与执行器守卫、任务与运行记录下钻、人话校验；明确复用 FR-17 运行态语义 |
| `docs/需求说明-01-系统基础设施.md` | FR-6.29 补充「AI 自动任务由 AI 模块内专用表单创建，底层仍落自定义任务」「`jobParams` 长度上限与列宽对应」；登记 `/ai/auto-task/*` 与 `ai:auto-task:*` 权限 |
| `backend/tests/MudAdmin.ContractTests/Baselines/permissions.baseline.json` | 新增 `ai:auto-task:list` / `ai:auto-task:manage`（并同步 `openapi.baseline.json`），`MUDADMIN_CONTRACT_UPDATE=1` 生成后人工审查 diff |
| `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json` | 新增 `/ai/auto-task/*` 端点与 Schema |
| `backend/framework/MudAdmin.Seeding/InstallSeedData.cs` | `AiAgentRunMenu` 下新增按钮种子「自动任务查询（`ai:auto-task:list`）」「自动任务管理（`ai:auto-task:manage`）」 |
| `frontend/packages/foundation/src/core/constants/{permission-codes,permission-dependencies}.ts` | 由 `pnpm gen:permissions` 重新生成，禁止手改 |
| `frontend/packages/foundation/src/core/constants/dict-enum.ts` | 不新增字典类型（任务综合状态是派生值，不落库）；复用 `AI_AGENT_RUN_STATUS`、`AI_AGENT_RUN_IDENTITY`、`SCHED_TRIGGER_TYPE` |
| `docs/字典消费方索引.md` | 无新增字典，无需修订 |

---

## 1. 目标与非目标

### 1.1 目标（可验证口径）

1. 普通业务用户 3 分钟内、零文档、零 JSON、零 Cron、零 agentId，在「AI 自动任务」页内完成一个"每天/每周"自动任务的创建并启用（或存草稿）。
2. 新建/编辑表单中**不出现**任何技术字段（`agentId`、`runIdentity`、`jobParams`、执行器名；Cron 仅在"自定义"模式出现）。
3. 「AI 自动任务」页提供**任务定义层**（列表含任务名称、智能体、执行计划、状态、下次运行、最近结果；支持编辑、启停、立即运行、删除、查看运行记录）。
4. 任务可一键下钻其**运行记录**，运行记录页保留既有能力不变。
5. 全流程错误提示为**可执行的中文人话**，能定位到字段与修正动作；后端校验失败映射到对应字段。
6. 普通业务用户**无需具备 `monitor:job:*`、`ai:agent:query`、`system:user:list`** 即可管理自己的自动任务（仅需 `ai:auto-task:*` + `ai:agent-run:list`）。

### 1.2 非目标

- 不改 FR-17 运行态、状态机、租约、回收、并发、提案自动闭环、投递与错误码语义。
- 不新建任务定义表、不新建第二套执行器或 AI 框架、不放开 `/mcp`。
- 不改调度中心既有页面与通用自定义任务能力（仅同步 `jobParams` 长度上限）。
- 不做自然语言一键生成任务配置（远期增强）。

---

## 2. 用户角色与典型场景

| 角色 | 画像 | 关键诉求 | 本方案对应 |
| --- | --- | --- | --- |
| 业务配置者（主） | 运营/客服主管/行政，不懂技术 | 让某个智能体每天替我干一件重复的事，结果发我 | 结构化向导 + 任务列表 + 结果投递 |
| 智能体负责人（次） | 配好智能体后想让它"跑起来" | 从智能体上下文直达"设为定时任务" | 后续可在智能体页挂快捷入口（预填 agentId），本期不做 |
| 平台运维（保持） | 调度权限持有者 | 复杂系统任务仍在调度中心 | 调度中心保留不变；自动任务仍可在调度中心管理（超管） |

**典型场景**："每天早上 9 点，让『巡检助手』汇总昨日新增告警生成日报，发给我和值班组。"
→ 向导一屏：任务名称『每日告警日报』→ 智能体『巡检助手』→ 指令『汇总昨日新增告警并生成日报』→ 频率『每天 09:00』→ 接收人『我 + 值班组』→ 保存并启用。

---

## 3. 信息架构与页面框架

### 3.1 页面结构（拆为两个平级菜单页：`AI 自动任务` 与 `运行记录`）

> v2.1 修订：任务定义与运行记录属两种用户心智，页内 Tabs 既重复菜单标题又难以按权限裁剪，故拆为两个平级菜单页，不保留 Tabs。

```
AI 自动任务（/ai-ops/auto-task，菜单 ai:auto-task:list）        ← 任务定义层
     顶部：统一 SearchForm（关键词 + 智能体 + 状态）+ 卡片/列表切换 + 刷新 +「+ 新建自动任务」
     内容：VxeGrid 表格 / CardViewPanel 卡片双视图（客户端筛选/分页）
     列/字段：任务名称｜智能体｜执行计划｜状态(启用/已暂停/仅手动/待收敛/执行器未开放)
              ｜下次运行｜最近结果｜操作
     操作：编辑 / 暂停·启用 / 立即运行 / 查看运行记录 / 删除
     空态：说明文案 +「+ 新建自动任务」

运行记录（/ai-ops/agent-run，菜单 ai:agent-run:list）            ← 运行态层
     保留：按任务(jobId)/状态/时间筛选、详情、重跑、重投、取消、删除、?id= 直达详情
     增强：从任务页操作「查看运行记录」经路由 query jobId/jobName 跳转，列表标题旁以可移除标签展示预筛
```

- 任务页与运行记录页各自满高布局，统一采用 `Page + 统一 SearchForm + VxeGrid/CardViewPanel`，不再用页内 Tabs 承载两层。
- 任务列表使用 `VxeGrid`（表格视图）与 `CardViewPanel`（卡片视图）双视图，弹窗沿用 `useVbenModal`（自定义 `#footer` 承载「保存并启用 / 仅保存草稿」）。
- 运行记录页保留既有 `VxeGrid + useTableQuery` 与详情弹窗，`?id=` 直达详情行为不变；页面已迁至「AI 运营」目录（`/ai-ops/agent-run`），推送深链改用新地址，旧 `/ai/agent-run` 由前端守卫重定向到新地址。
- 删除任务二次确认文案明确"删除任务定义（不影响历史运行记录）"。
- 页面刷新或重新进入后从后端重新拉取，不做 KeepAlive 实时轮询（非实时监控页）。

### 3.2 状态语义（前端派生，单一函数 `deriveAutoTaskStatus`）

| 展示状态 | 判定（按优先级） | 来源 |
| --- | --- | --- |
| 执行器未开放 | `syncState === 'executorMissing'` | 列表 DTO `syncState` |
| 已暂停 | `paused` | `paused` |
| 仅手动 | `triggerType === 'manual'` | `triggerType` |
| 待收敛 | `syncState === 'pending'` | `syncState` |
| 已启用 | 其余（`triggerType === 'cron' && !paused && syncState === 'synced'`） | —— |

> 说明：不存在任务综合状态字典；状态码为前端派生值，文案走 i18n（`pages.ai.agentRun.autoTask.status.*`），Tag 颜色用语义色 map（不新增字典、不触发 `check:dict-hardcode`）。

---

## 4. 傻瓜式创建/编辑向导（核心）

### 4.1 交互形态与步骤

**单页分区表单**（弹窗，宽 720），一屏完成主流程 + 高级折叠：

1. **任务名称**（必填，1~64 字，全局唯一；默认空白，占位示例“每日告警日报”）
2. **① 选择智能体**（必填，下拉可搜索：已发布 + 启用 + 管理端可见的智能体）
3. **② 让智能体做什么**（必填，多行输入；≤2000 字计数）
4. **③ 什么时候执行**（必填：频率快捷项 每天/每周/每月/自定义 Cron/仅手动 + 时间）
5. **④ 结果推送给**（远程搜索多选，默认"我自己"；清空后回落任务创建者）
6. **⑤ 高级设置**（折叠，默认收起）：最大轮次 / Token 预算 / 超时 / 执行身份 / 写工具白名单 / 失败自动重试
7. **底部**：「保存并启用」/「仅保存草稿」；保存前展示运行摘要句

保存前摘要预览："每天 09:00 由【巡检助手】执行『…』，结果推送给 张三、值班组。"
当「每天/每周/每月/自定义」选择变化时，调用 `POST /ai/auto-task/preview` 获取换算后的 Cron 与未来 3 次触发时间，展示"下次运行：…"；「仅手动」无计划不预览。

### 4.2 字段设计（用户友好层 → 后端契约 `AiAutoTaskBo`）

| 分区 | 用户看到的字段 | 控件 | 映射到请求 | 默认值 | 校验·人话提示 |
| --- | --- | --- | --- | --- | --- |
| 名称 | **任务名称**（必填） | `Input` ≤64 | `jobName` | 空 | 空→"请填写任务名称"；重名（后端"任务名称已存在"）→字段错误 |
| 选谁干 | **智能体**（必填） | `Select` 可搜索，选项来自 `options.agents`（头像/名称/描述） | `agentId`（字符串雪花 ID） | — | 未选→"请选择一个智能体"；列表中不出现未发布/停用/不可见智能体，保存前复校；编辑回填时若原智能体已不可用，显示"（原智能体不可用，请重新选择）" |
| 干什么 | **让智能体做什么**（必填） | `TextArea`，计数 `options.limits.taskPromptMaxChars` | `taskPrompt` | 空 | 空→"请描述要它完成的动作"；超长→"最多 N 字" |
| 何时干 | **执行计划**（必填） | 频率 `Select`（每天/每周/每月/自定义/仅手动）；每周出星期选择；每月出日期 `1~31`；时间用小时/分钟选择（`HH:mm`）；自定义出 Cron 输入（仅此模式可见） | `schedule.kind/time/weekday/dayOfMonth/customCron` | 每天 09:00 | 未选时间→"请选择执行时间"；自定义 Cron 前端 `isValidQuartzCron` + 后端复核；每月日期超当月天数时由 Cron 语义跳过并在预览提示 |
| 发给谁 | **结果推送给** | 远程多选（`GET /ai/auto-task/recipients?keyword=`，仅启用用户，最多展示 20 条；已选项保留标签） | `recipientUserIds`（字符串数组 ≤50，落库转 long[]） | `[当前用户]` | 超 50→提示；清空=回落推送给任务创建者（页面旁注说明） |
| 高级·约束 | 最大轮次 / Token 预算 / 超时 | `InputNumber`（带「不懂可不管」提示） | `maxTurns`(1-50) / `budgetTokens`(≥0，0=不限) / `timeoutSeconds`(10-3600) | 空=使用 `options.limits` 后端默认（展示默认值提示） | 数值区间就地提示 |
| 高级·身份 | 执行身份 | `Select`：以我的身份执行 / 以系统身份执行 | `runIdentity = creator/system` | `creator` | 说明"系统身份不读写个人数据，且不能执行写操作" |
| 高级·工具 | 允许它执行哪些写操作 | 多选（**仅 creator 可见**；system 时隐藏并说明只读） | `writeToolWhitelist`（工具键字符串数组 ≤10） | 空 | 选项来自 `options.writeTools`（与保存校验同一策略集）；system + 非空前端拦截 |
| 高级·容错 | 失败自动重试（运行级） | `Switch` | `retryOnFailure` | 关 | 仅映射运行级重试；**不暴露 Quartz `MaxRetryTimes/RetryInterval`**（后端固定不写入，继承执行器默认 0，对齐 FR-17.2） |
| 高级·说明 | 任务说明（可选） | `TextArea` ≤`limits.descriptionMaxChars` | `description` | 空 | 超长拦截；仅落任务说明，不参与执行 |
| 收尾 | **保存并启用 / 仅保存草稿** | 两个按钮 | `paused = false / true` | — | `automationEnabled=false` 时禁用「保存并启用」并提示"自动运行总开关未开启，可先保存为草稿（联系管理员开启）"；后端同步拒绝启用 |

> 关键：`agentId`、`recipientUserIds` 由后端接收字符串并转换为 `long`，用户界面永远只看到名称；前端不接触 `jobParams`。

### 4.3 频率去 Cron 化映射（后端单一实现 `AiAutoTaskSchedule`）

| `schedule.kind` | 输入 | 换算 `triggerType` + `cronExpression` |
| --- | --- | --- |
| `daily` | `time` = `HH:mm` | `cron` / `0 {m} {H} * * ?` |
| `weekly` | `weekday` 1-7（周一=1）+ `time` | `cron` / `0 {m} {H} ? * {MON..SUN}` |
| `monthly` | `dayOfMonth` 1-31 + `time` | `cron` / `0 {m} {H} {D} * ?` |
| `custom` | `customCron` | `cron` / 原样（`ICronScheduleValidator` 校验） |
| `manual` | —— | `manual` / 无 Cron/间隔 |

- 同一文件的 `Parse(triggerType, cron)` 做反向解析，供列表与编辑回填：匹配上述三种模式则还原为结构化字段，否则 `kind=custom` + `customCron`；`manual` 还原为 `manual`。
- 预览接口 `POST /ai/auto-task/preview` 复用换算函数 + `ISchedulePlanExplainer.Explain(triggerType, cron, null, 3, null)`，返回 `{ triggerType, cronExpression, valid, error, nextFireTimes }`；非法输入返回 `valid=false` 与中文原因，不抛异常。
- 时区口径：Cron 由 Quartz 按部署时区执行，预览与列表 `nextFireTime` 均以后端返回时刻为准（前端按本地时区展示，与调度中心一致）。

### 4.4 高级设置（渐进披露）

- 折叠面板默认收起，面板标题旁说明"不懂可以不管，使用系统推荐默认值"。
- 「执行身份 = 系统」时写工具白名单区整体隐藏并给出只读说明（对齐 FR-17.6/17.7：`system` 强制只读、白名单非空即拒绝）。

### 4.5 编辑模式

- 编辑复用同一表单，数据直接取列表行 DTO（含 `taskPrompt`、计划结构、高级字段），**不再从 JSON 反解析**。
- 执行器不可见且不可改（后端强制 `aiAgentRun`，改任务不涉及执行器字段）。
- 编辑保存后由执行端按新定义同步触发器（对齐 FR-6.28 同步语义）；修改任务不会自动启用已暂停任务（保持表单 `paused` 选择）。

---

## 5. 任务列表与行操作

### 5.1 列定义

| 列 | 字段来源（`AiAutoTaskDto`） | 说明 |
| --- | --- | --- |
| 任务名称 | `jobName` | 用户填写的任务名 |
| 智能体 | `agentName` + `agentAvailable` | 后端批量回填：智能体名称（含已停用/未发布/删除时的回退名或"（智能体已不存在）"），不可用时附「不可用」徽标 |
| 执行计划 | `schedule` / `triggerType` | 前端 `formatSchedule` 按结构渲染人话；`custom` 原样显示 Cron；`manual` 显示"仅手动" |
| 状态 | `paused/syncState/triggerType` | §3.2 派生，Tag 语义色 + i18n |
| 下次运行 | `nextFireTime` | 空=暂无计划 |
| 最近结果 | `lastRun`（`status/resultSummary/errorCode/finishedAt`） | 无记录显示"尚未运行"；有则状态 Tag + 摘要摘要行（超长省略） |
| 操作 | —— | 见 5.2 |

### 5.2 行操作矩阵

| 操作 | 条件 | 底层动作（后端） | 权限 |
| --- | --- | --- | --- |
| 编辑 | 始终 | `PUT /ai/auto-task/{jobId}` → `UpdateSysJobCommand` | `ai:auto-task:manage` |
| 暂停 / 启用 | `triggerType != manual` | `POST /ai/auto-task/{jobId}/pause\|resume` → 既有命令 | `ai:auto-task:manage` |
| 立即运行 | `syncState === 'synced'` 且（启用或仅手动） | `POST /ai/auto-task/{jobId}/trigger` → `IJobScheduler.TriggerByKeyAsync(jobKey, group)` | `ai:auto-task:manage` |
| 查看运行记录 | 始终 | 切 Tab2 并带 `jobId` 预筛（`aiAgentRunPage`） | `ai:agent-run:list` |
| 删除 | 始终（二次确认） | `DELETE /ai/auto-task/{jobId}` → `DeleteSysJobCommand` | `ai:auto-task:manage` |

> 所有按 `jobId` 的操作服务端校验：执行器必须为 `aiAgentRun`、任务存在、且（超管 或 `CreateBy == 当前用户`）；不满足统一返回"任务不存在或无权操作"，与不可见等价（防 IDOR）。`trigger` 在 `IJobScheduler.Manageable=false`（内存 JobStore）时返回人话拒绝原因；任务尚未被执行端物化（`KeyNotFoundException`）时返回"任务尚未同步到执行端，请稍后重试"。

---

## 6. 校验、错误与空态治理

### 6.1 前端即时校验（保存前拦截）

- 必填：任务名称、智能体、指令、执行计划（`manual` 除外）。
- 任务名称 ≤64；指令 ≤`options.limits.taskPromptMaxChars`；`maxTurns` 1–50；`timeoutSeconds` 10–3600；`budgetTokens` ≥0；`writeToolWhitelist` ≤10；`recipientUserIds` ≤50（对齐 FR-17.5）。
- `runIdentity=system` 时禁止非空写工具白名单。
- 自定义 Cron 用 `@mud/foundation/utils` 的 `isValidQuartzCron` 校验。
- 智能体必须来自 `options.agents`（已发布/启用/管理端可见）；编辑回填的原智能体不可用时要求重选。
- `automationEnabled=false` 时禁用「保存并启用」。

### 6.2 后端错误 → 人话映射

| 后端错误/错误码 | 用户可见文案（前端映射或后端原文） |
| --- | --- |
| 总开关关闭时启用 | 自动运行总开关未开启，请先保存为草稿（联系管理员开启） |
| `任务名称已存在：X` | 任务名称已存在，请换一个名称（定位到任务名称字段） |
| `任务提示词不能为空 / 超长 / 执行参数非法：…` | 映射到指令或对应字段（按关键字定位，保留可执行提示） |
| `目标智能体不存在或未发布` / `agent_missing` / `agent_unavailable` | 该智能体不存在或未发布，请重新选择已发布的智能体 |
| `system 模式任务不允许声明写工具白名单` | 系统身份仅支持只读，不能勾选写操作工具 |
| `写工具白名单含未注册、非写类或自动运行禁用工具` | 所选写操作工具不被允许，请重新选择 |
| `接收人不存在或已停用` | 所选接收人已停用，请移除后重试 |
| `Cron 表达式非法` / `Cron 触发方式必须填写 Cron 表达式` | 执行时间格式不正确，请重新选择 |
| `当前为内存调度模式…` / 任务未同步 | 当前部署不支持立即运行 / 任务尚未同步到执行端，请稍后重试 |
| 其他运行期错误码（`automation_disabled` 等，见 `AiAgentRunErrorCodes`） | 运行记录页按既有错误码字典/文案展示，不在新建表单暴露 |

> 原则：**下拉里就不出现非法/停用/未发布选项；能在前端拦的绝不留给后端；后端仍是最终校验权威**。

### 6.3 空态与首次引导

- 任务列表空态：价值主张文案 +「+ 新建自动任务」按钮 + 一句「三步完成：选智能体 → 写指令 → 定时间」。
- 运行记录空态：保留既有表格空态，补充说明"任务运行后，执行结果会出现在这里"（通过 `Table` 空插槽或搜索区上方说明实现）。
- 首次进入不做气泡引导（降低实现复杂度与测试面），由空态引导承担。

---

## 7. 接口与数据设计（后端结构化端点）

### 7.1 新增契约（`MudAdmin.Api.Contracts/AI/AiAutoTaskContracts.cs`）

- 请求 `AiAutoTaskBo`：`jobName`、`description`、`agentId`（字符串）、`taskPrompt`、`runIdentity`、`maxTurns`、`budgetTokens`、`timeoutSeconds`、`writeToolWhitelist`（string[]）、`recipientUserIds`（string[]）、`retryOnFailure`、`schedule`（`AiAutoTaskScheduleBo`）、`paused`。
- 响应 `AiAutoTaskDto`：`jobId/jobName/description/agentId/agentName/agentAvailable/taskPrompt/runIdentity/maxTurns/budgetTokens/timeoutSeconds/writeToolWhitelist/recipientUserIds/retryOnFailure/triggerType/cronExpression/intervalSeconds/schedule/paused/scheduled/syncState/triggerState/nextFireTime/manageable/ownerUserId/lastRun(Id/Status/ResultSummary/ErrorCode/FinishedAt/CreateTime/DeliveryStatus)/createTime/updateTime`；所有 `long`/雪花 ID 对外字符串。
- 选项 `AiAutoTaskOptionsDto`：`automationEnabled`、`limits`（字符/条数/范围上限与 `MaxTurnsDefault/TimeoutSecondsDefault`）、`currentUser`（`id/name`）、`agents`（`id/name/description/icon`，来自 `IAiAgentRuntimeReader.ListPublishedAsync(AiAgentDomains.Admin)`）、`writeTools`（`toolKey/name/displayName/description`，来自 `IAiToolCatalog` 中 `WritesData && !MemoryWriteToolNames`，与保存校验共用同一策略方法）。
- 接收人 `AiAutoTaskRecipientOption`：`userId`（字符串）、`nickName`、`userName`。
- 预览 `AiAutoTaskSchedulePreviewDto`：`triggerType`、`cronExpression`、`valid`、`error`、`nextFireTimes`。

### 7.2 端点（`hosts/MudAdmin.Api/Controllers/AI/AiAutoTaskController.cs`，OpenAPI `resource` 分组）

| 端点 | 说明 | 权限 |
| --- | --- | --- |
| `GET /ai/auto-task/list` | 当前用户可见的任务定义列表（非超管仅本人创建），含智能体名/可用性、计划结构、同步与触发状态、下次运行、最近结果 | `ai:auto-task:list` |
| `GET /ai/auto-task/options` | 表单与筛选元数据（开关、默认值、上限、当前用户、已发布智能体、可写工具） | `ai:auto-task:list` |
| `POST /ai/auto-task/preview` | 执行计划换算与未来 3 次触发预览 | `ai:auto-task:list` |
| `GET /ai/auto-task/recipients?keyword=` | 接收人检索（仅启用用户，限 20 条，最小字段） | `ai:auto-task:manage` |
| `POST /ai/auto-task` | 新建（后端强制执行器 `aiAgentRun`、后端生成 `jobParams`；总开关关闭拒绝启用） | `ai:auto-task:manage` |
| `PUT /ai/auto-task/{jobId}` | 编辑（归属+执行器守卫；执行器不可变） | `ai:auto-task:manage` |
| `POST /ai/auto-task/{jobId}/pause` / `resume` | 启停（归属+执行器守卫） | `ai:auto-task:manage` |
| `POST /ai/auto-task/{jobId}/trigger` | 立即运行（归属+执行器守卫 + `Manageable` 检查 + `TriggerByKeyAsync`） | `ai:auto-task:manage` |
| `DELETE /ai/auto-task/{jobId}` | 删除任务定义（归属+执行器守卫） | `ai:auto-task:manage` |

架构约束：
- 控制器显式返回 `R<T>`；业务 GET 与写操作均声明动作级 `[OperLog]`；全部显式 `[RequirePermission]`。
- 命令处理器位于 `MudAdmin.Application/AI/Automation/AiAutoTaskCommands.cs`，经 `IMediator` 编排 `Add/Update/Delete/Pause/ResumeSysJobCommand` 与 `IJobScheduler`；**不直接写 `sys_job` 仓储**（列表/选项/接收人/预览为只读查询，处理器位于 `MudAdmin.Persistence.FreeSql/ReadModels/System/AiRuntime/AiAutoTaskQueryHandlers.cs`）。
- 列表查询复用 `JobListSnapshotBuilder` 合并定义与运行态（同步状态/触发器状态/下次运行口径与调度中心一致），再叠加归属过滤、智能体名称/可用性与最近运行摘要。

### 7.3 数据与约束调整

- `backend/framework/MudAdmin.SharedKernel/Constants/CustomJobScheduling.cs`：`MaxJobParamsLength` 2000 → **20000**（支撑 2000 字中文提示词经 Storage JSON 转义后的长度）。
- `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/EntityMappings/SystemAuditEntityMappings.cs`：`sys_job.job_params` 改为 `StringLength(-1)`（长文本/CLOB）；前端 `monitor/scheduler/shared.ts` `JOB_FORM_LIMITS.paramsMax` 同步为 20000。
- `SysJobCommandRules.ValidateAiAgentRunTaskAsync` 提取可写工具候选集合计算为共享方法（`AiAgentRunToolPolicy.AllowedWriteTools(IAiToolCatalog)`），供保存校验与 `options` 查询复用，防止两处漂移。
- 任务归属使用 `sys_job.create_by`（由统一 AOP 自动填充当前用户；执行器已按 `CreateBy` 作为运行归属与投递回落人）。非超管归属过滤按 `currentUser.IsAdmin || job.CreateBy == currentUser.UserId`。

---

## 8. 权限与安全（复用 FR-17，不放松边界）

- **身份与写工具**：`creator`/`system` 语义、`system` 强制只读、白名单精确工具键且默认空——完全复用 FR-17.6/FR-17.7，后端保存校验仍执行，不信任前端。
- **总开关**：`Ai:Automation:Enabled` 默认关闭；关闭时执行器拒绝投递，新建/更新接口拒绝启用（`paused=false`），仅允许草稿；前端据 `options.automationEnabled` 禁用按钮并提示。
- **归属与执行器守卫**：所有按 `jobId` 的读写先校验「属于 `aiAgentRun` 且（超管或创建者本人）」；列表仅返回可见任务（防 IDOR）。
- **接收人目录最小暴露**：`recipients` 只返回启用用户的 `userId/nickName/userName`，按关键字模糊匹配、硬限 20 条、需 `ai:auto-task:manage`。
- **审计**：任务增删改/启停/立即运行走 `[OperLog]`；提示词进入 `taskPrompt` 走既有敏感词管线（FR-17.5，由既有 `Add/UpdateSysJobCommand` 规则链保障）。
- **最小授权**：业务用户只需 `ai:auto-task:list`（或 `manage`）与 `ai:agent-run:list`，不需要 `monitor:job:*`、`ai:agent:query`、`system:user:list`。

---

## 9. 前端落地（组件、目录与门禁对齐）

### 9.1 目录与组件（`views/ai/auto-task/` 与 `views/ai/agent-run/` 分目录）

```
frontend/packages/contracts/src/ai/auto-task.ts     # 与后端契约对齐的类型（零运行时依赖）
frontend/admin/src/api/ai/auto-task/index.ts        # 全部接口封装（只走 runtime.http）
views/ai/auto-task/                                 # 自动任务页（/ai-ops/auto-task）
├─ index.vue                    # 任务页：统一搜索 + 卡片/表格双视图 + 新建/编辑弹窗 + 下钻运行记录
├─ auto-task-card.vue           # 任务卡片视图（EntityCard）
├─ auto-task-search.vue         # 统一 SearchForm（关键词 / 智能体 / 状态）
├─ auto-task-form-modal.vue     # 结构化创建/编辑表单（自定义 #footer 两个按钮）
├─ auto-task-recipient-field.vue# 接收人远程搜索多选
├─ auto-task.ts                 # 纯函数：状态派生、计划人话格式化、表单模型/校验/摘要、错误映射
├─ auto-task-errors.ts / auto-task-form.ts / auto-task-validation.ts / data.ts
└─ __tests__/                   # 纯函数单测 + 表单/页面组件测试
views/ai/agent-run/                                 # 运行记录页（/ai-ops/agent-run）
├─ index.vue                    # 运行记录页：读取路由 query jobId/jobName 预筛与清除
├─ agent-run-records.vue        # 运行记录列表（VxeGrid + 预筛标签 + ?id= 直达详情）
├─ agent-run-search.vue / data.ts / agent-run-detail-modal.vue
└─ __tests__/                   # 页面与预筛交互测试
```

### 9.2 复用范式与门禁

- 弹窗 `useVbenModal`（`#footer` 插槽自定义按钮 + `modalApi.lock/close`）；任务列表使用 `VxeGrid + CardViewPanel` 双视图；运行记录保留 `VxeGrid + withDefaultVxeGridOptions`。
- 智能体选项来自 `options.agents`（不调用 `/ai/agent/list`）；接收人走 `aiAutoTaskRecipients`；写工具选项来自 `options.writeTools`。
- 状态/身份/触发类型字典复用 `DictEnum.AI_AGENT_RUN_STATUS`、`AI_AGENT_RUN_IDENTITY`、`SCHED_TRIGGER_TYPE`；不新增硬编码选项数组（`pnpm check:dict-hardcode`）。
- 请求只走 `@mud/core runtime.http`；权限码来自 `@mud/foundation`（`pnpm check:permissions`）；全部用户可见文案放 i18n（`zh-CN`/`en-US` 同名键 `pages.ai.agentRun.autoTask.*`），源码不写中文硬编码（`pnpm check:i18n`）。
- 组件预算（`pnpm check:component-budgets`）：`admin/src/views/ai/auto-task` 与 `admin/src/views/ai/agent-run` 当前未在 watchedRoots，仍按默认预算自律（SFC ≤600、`<script setup>` ≤250、TS ≤350）；超限拆分纯函数与子组件。
- API 漂移（`pnpm check:api-drift`）：新增端点需先更新 OpenAPI 基线。

---

## 10. 分期与实施任务（一次到位，不分叉旧方案）

> 项目未发布，v2.0 取消 v1.0 的「Phase 1 前端直连 `/monitor/job/*`」过渡期，改为以下单次交付内部顺序（同窗口完成，不留死代码）：

| 阶段 | 范围 | 交付 / 验收点 |
| --- | --- | --- |
| **Phase 1 · 后端契约与能力** | ① `jobParams` 长度/列宽扩容；② `AiAutoTaskContracts`；③ `AiAutoTaskSchedule`（换算/反解析/预览）；④ 命令处理器（创建/更新/删除/暂停/恢复/触发 + 归属与执行器守卫 + 总开关校验）；⑤ 读模型（list/options/recipients/preview，复用 `JobListSnapshotBuilder`、`AiAgentRunToolPolicy`）；⑥ `AiAutoTaskController`（OpenAPI `resource` 分组）；⑦ 种子按钮权限 + 权限/OpenAPI 基线 + `pnpm gen:permissions` | 后端构建与单测通过；契约/Arch 门禁通过；`ai:auto-task:list/manage` 可在权限树勾选 |
| **Phase 2 · 前端任务层** | ① `@mud/contracts/ai/auto-task.ts` 与 `api/ai/auto-task`；② `views/ai/auto-task/index.vue` 独立任务页 + `views/ai/agent-run/index.vue` 独立运行记录页（jobId/jobName 路由 query 下钻与清除）；③ 任务列表卡片/表格双视图 + 统一搜索 + 状态派生 + 行操作 + 空态；④ `auto-task-form-modal.vue` + 接收人组件 + 计划预览；⑤ `auto-task.ts` 纯函数；⑥ 菜单拆分（种子/组件登记/权限/双语词条） | 前端 lint/typecheck/单测通过；普通用户无需 `monitor:job:*` 完成建→启用→立即运行→看运行记录 |
| **Phase 3 · 测试与文档同步** | 前端纯函数/组件/页面单测；后端命令/计划/查询处理单测；同步 `docs/需求说明-05-AI.md`（FR-17.16）与 `docs/需求说明-01-系统基础设施.md`（FR-6.29 补充） | 后端 `./tools/gate.ps1` 与前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿 |
| **Phase 4 · 远期（不在本次实现）** | 任务模板库（巡检/日报/周报）、智能体详情页"设为定时任务"快捷入口、自然语言生成配置、失败自动诊断建议 | 单独立项 |

---

## 11. 验收标准（可量化）

1. 普通用户 ≤3 分钟从进入「AI 自动任务」到建成并启用一个"每日任务"，全程无 JSON/agentId/Cron 输入。
2. 新建/编辑表单 DOM 中不存在 `jobParams` 裸 JSON、执行器名、`agentId` 技术输入框；执行身份以业务文案「以我的身份执行 / 以系统身份执行」选择，Cron 仅在自定义计划模式出现。
3. 任务列表正确显示任务名称、智能体名称、执行计划（人话）、状态、下次运行、最近结果；行操作覆盖编辑/启停/立即运行/查看运行记录/删除。
4. 从任务行「查看运行记录」可带 `jobId`/`jobName` 跳转到运行记录页并正确预筛（可清除，刷新与分享可复现）。
5. 6 类错误（未选智能体、智能体不可用、指令超长、执行计划未填/自定义 Cron 非法、system 带白名单、总开关关闭尝试启用）均给出可执行人话提示，无技术报错原文外露，且能定位到字段。
6. 仅授予 `ai:auto-task:list/manage` + `ai:agent-run:list` 的账号可完成全部任务管理与运行查看，未授予任何 `monitor:job:*`、`ai:agent:query`、`system:user:list`。
7. 保存 2000 字中文提示词的任务可成功落库并在调度中心/运行记录中正常展示。
8. 非超管无法读取/编辑/启停/删除/触发他人创建的 `aiAgentRun` 任务，也无法经该端点操作任意其他执行器的自定义任务（返回不存在或无权操作）。
9. 保存后任务经执行端同步，Cron 到点产出运行记录；重跑/取消/重投行为与既有 FR-17 一致（无回归）。

---

## 12. 测试方案与门禁

### 12.1 后端测试

- **UnitTests（`backend/tests/MudAdmin.UnitTests/AI/Automation/AiAutoTaskTests.cs`）**
  - `AiAutoTaskSchedule`：daily/weekly/monthly/custom/manual 换算结果；非法时间/星期/日期/空 Cron 报中文错误；`Parse` 双向一致（含无法识别 Cron 落 `custom`）；月末 31 日等边角；
  - 命令处理器（NSubstitute 替身 + 真实 `SysJob` 实体）：创建强制执行器 `aiAgentRun` 且生成 `jobParams` 含正确键；`agentId` 字符串转 long；2000 汉字提示词序列化后通过 20000 上限；总开关关闭拒绝启用、允许草稿；更新/删除/暂停/恢复/触发的执行器守卫与归属守卫（非本人返回"不存在或无权操作"、非 `aiAgentRun` 被拒）；`Trigger` 在 `Manageable=false`、执行端未物化时给出人话错误；`retryOnFailure` 映射、不写 Quartz 重试字段；
  - 读模型辅助：`derive` 逻辑在主后端不重复；`AiAgentRunToolPolicy` 过滤记忆写入类工具且与保存校验同源（对 `SysJobCommandRules.ValidateAiAgentRunTaskAsync` 现有测试回归）。
- **ContractTests**：`permissions.baseline.json` / `openapi.baseline.json` 更新并人工审查；`PermissionCatalogTests`、`OpenApiGroupContractTests`（`/ai/*` 归 `resource`）、`SeedPermissionCoverageTests`（新权限有种子按钮且被控制器使用）、`SchedulerAiEndpointTests` 补充新端点匿名 401（可选）。
- **IntegrationTests（`Category=Component`，Sqlite 临时库）**：在现有 `AiAgentRunStoreSqliteTests` 模式上补充读模型测试：插入两个用户各自任务与运行记录，验证列表归属过滤、最近运行摘要取值、`syncState/nextFireTime` 合并（可用假 `IJobScheduler`/最小 `IJobExecutorRegistry`）。
- **ArchTests**：新控制器落入 `OperLogDeclaration`、`Authorization`、`JsonSerialization`、依赖边界门禁；无新增配置键、无新增字典类型。

### 12.2 前端测试

- **纯函数单测（`views/ai/auto-task/__tests__/auto-task.test.ts`）**：状态派生优先序；`formatSchedule` 各类型与自定义回退；表单默认值；校验（必填、超长、区间、system+白名单、自定义 Cron 非法、总开关关闭不可启用）；摘要句生成；后端错误→字段映射（重名/非法智能体/白名单/接收人/Cron）。
- **组件测试（`auto-task-form-modal.test.ts` / `index.test.ts`）**：mock api 与 modal（照抄 `trigger-job-modal.test.ts`）验证：打开新建/编辑回填；智能体未选/超长提交被拦截；总开关关闭禁用启用按钮且草稿可用；保存调用 `create/update` 载荷字段与类型（`agentId`/`recipientUserIds` 为字符串）；列表卡片/表格双视图、行操作触发正确 API 与确认；「查看运行记录」路由跳转携带 `jobId`/`jobName`。
- **页面生命周期**：运行记录页 `jobId`/`jobName` 路由预筛与清除、`?id=` 直达详情回归既有行为（`views/ai/agent-run/__tests__/`）。

### 12.3 端到端与门禁

- 手工冒烟（本地 Sqlite/开发库）：普通用户主线（建草稿→启用→立即运行→运行记录查看→下钻预筛→编辑→暂停/启用→删除）与 §11.5 六类错误分支；跨用户越权拒绝。
- 门禁：后端 `./tools/gate.ps1` 全绿；前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿；涉及权限/契约基线变更按 `MUDADMIN_CONTRACT_UPDATE=1` 更新后人工审查 diff。

---

## 13. 风险与边界

| 风险 | 应对 |
| --- | --- |
| 长中文提示词触发 `jobParams` 超长 | 列宽改长文本 + 上限 20000 + 「2000 汉字」单测锁定；错误信息明确字段 |
| 归属过滤遗漏导致越权 | 统一守卫入口 `AiAutoTaskGuard` 被全部 jobId 端点调用 + 单测覆盖每个命令；列表读模型同口径过滤 |
| 智能体选项与保存校验口径漂移 | 选项来自 `IAiAgentRuntimeReader.ListPublishedAsync(Admin)`，保存校验复用同一 Reader + `AiAgentRunToolPolicy` |
| 计划换算前后端不一致 | 换算/解析/预览全在后端单一实现，前端不拼 Cron |
| 总开关关闭时用户"以为建成了却跑不起来" | options 暴露开关；前端禁用启用按钮；后端拒绝启用；草稿任务列表状态明示 |
| 调度器内存模式 / 任务尚未同步导致立即运行失败 | 明确人话错误与失败原因；`Manageable` 与 `KeyNotFoundException` 单独映射 |
| 编辑时自定义 Cron 无法还原 | 列表/详情 DTO 返回结构化 `schedule`，无法匹配预设时 `kind=custom` 原样保留 `customCron` |

**边界**：本文只服务 `aiAgentRun` 一类执行器的业务化封装，不改调度中心通用能力；不新增任务定义表；不放松 FR-17 安全治理；不改运行记录读模型可见性。

---

## 附录 A：请求字段 ↔ 落库映射（`AiAutoTaskBo` → `jobParams` / `sys_job`）

| 请求字段 | 类型/范围 | 去向 | 说明 |
| --- | --- | --- | --- |
| `jobName` | string 1~64，全局唯一 | `sys_job.job_name` | 必填 |
| `description` | string ≤200 | `sys_job.description` | 可空 |
| `agentId` | string（雪花 ID）→ int64 ≥1 | `jobParams.agentId`（JSON integer） | 后端转换，前端不拼 JSON |
| `taskPrompt` | string ≤2000 | `jobParams.taskPrompt` | 服务端追加运行约束段（FR-17.5），不可编辑 |
| `runIdentity` | `creator`/`system` | `jobParams.runIdentity` | 默认 `creator` |
| `maxTurns` | 1–50，null=用默认 | `jobParams.maxTurns` | 默认由 `options.limits.maxTurnsDefault` 提示 |
| `budgetTokens` | ≥0（0=不限），null=用默认 | `jobParams.budgetTokens` | 默认 0 |
| `timeoutSeconds` | 10–3600，null=用默认 | `jobParams.timeoutSeconds` | 默认由 `options.limits.timeoutSecondsDefault` 提示 |
| `writeToolWhitelist` | 工具键字符串数组 ≤10 | `jobParams.writeToolWhitelist`（数组） | 仅 creator；system 非空即拒 |
| `recipientUserIds` | 雪花 ID 字符串数组 ≤50 | `jobParams.recipientUserIds`（long 数组） | 空=回落任务创建者 |
| `retryOnFailure` | bool，null=默认关 | `jobParams.retryOnFailure` | 运行级重试；不写 Quartz `MaxRetryTimes/RetryInterval` |
| `schedule` | daily/weekly/monthly/custom/manual | `sys_job.trigger_type + cron_expression` | 后端换算；`manual` 时二者分别 `manual`/空 |
| `paused` | bool | `sys_job.paused` | 保存并启用=false / 仅保存草稿=true；总开关关闭仅允许 true |

## 附录 B：常用频率 → Cron 对照（后端换算口径）

| 场景 | Cron |
| --- | --- |
| 每天 09:00 | `0 0 9 * * ?` |
| 每工作日 09:00（自定义） | `0 0 9 ? * MON-FRI` |
| 每周一 10:00（`weekday=1`） | `0 0 10 ? * MON` |
| 每月 1 日 08:00（`dayOfMonth=1`） | `0 0 8 1 * ?` |
