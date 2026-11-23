# 调度中心与 AI 助手 前后端重构方案

> **修订（2026-11-23）**：基础设施拆分已落地，文中"RuoYi.Infrastructure/xxx、类型位于 Infrastructure 目录"等路径为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Infrastructure.Abstractions / 组合根）。

| 项 | 内容 |
| --- | --- |
| 状态 | v2.1 已实施并复核（v2.0 四视角评审 → 一期交付 → §十 复核修订） |
| 适用版本 | .NET 10 迁移后的 `RuoYi.Net.slnx` 主栈 |
| 涉及端 | 后端 `RuoYi.Api` / `RuoYi.JobWorker` / `RuoYi.Infrastructure`，前端 `frontend/admin` |
| 关联文档 | `dotnet10-migration-plan.md` §5.7/§5.8、`dotnet10-milestone-plan.md` M4/M6、`module-seed-refactor-plan.md`、`ai-maf-integration.md`、`config-manifest.md` |
| 目标读者 | 产品、前端、后端、测试、运维 |

> v2.0 说明：本文在原 v1.0 方案基础上完成**代码级核对**，修正了 12 处与现状不符或不可实施的结论（见 §二 勘误表），并据此重排阶段与验收口径。原文的"结论摘要""问题清单"编号在 v2.0 中重新编号，旧编号不再引用。

---

## 一、结论摘要

1. `/monitor/snailjob`、`/monitor/snailai` 两个菜单是 Java 侧车控制台的 iframe（`8800/snail-job`、`8900/snail-ai`），.NET 栈下**没有任何可访问服务**，属死链；`views/ai/chat/index.vue` 调用的 `POST /snail-ai/user/register` 后端不存在，页面必然失败。
2. 调度与 AI 的后端能力已具备替代品（Quartz + 实例注册表 + 重试/广播/分片/MapReduce；MAF + 对话端点），缺的是**面向人的管理界面**和少量**运行态查询端点**。
3. 方案主张：删除两个 iframe 页面，把「任务调度」「调度日志」整合为单一「调度中心」页面（四 Tab），新建原生「AI 助手」对话页。
4. **比原文更严重的 P0 缺陷**：配置任务注册进 Quartz 时用 `Scheduling:Jobs[].Name`（如 `job-log-clean`），而管理端点 `trigger` 用执行器名（如 `jobLogClean`）拼 `JobKey`，两者永不相等 —— 现网"手动触发"对**所有配置了触发器的任务都是失效的**，且列表 `scheduled` 字段恒为 `false`。这必须在调度中心一期一并修掉，否则页面再漂亮也是错的。
5. 原文"过渡期双路由 `/snail-ai` + `/ai`"**不采纳**：项目未发布、前端无历史调用方，直接一次性切换，避免两套端点/权限并存导致契约基线与评审成本翻倍。
6. 原文"实例"页设计**不可实施**：Api 宿主在 `ManageOnly=true` 下根本没注册 Redis 实例注册表，且端口只返回实例 ID、心跳值只有时间戳（无角色、无失联项），拿不到"角色/心跳时间/已失联"。需扩端口并让两宿主都参与注册（详见 D3）。
7. 原文遗漏的**安全缺陷**：AI 会话键为全局 `ai:session:{sessionId}` 且 `sessionId` 由前端传入，任意具备 `ai:chat:use` 的用户可凭 ID 续聊/清空他人会话（IDOR）。修订为按用户分区 `ai:session:{userId}:{sessionId}`。
8. 分四期落地：**一期内含 P0 清理 + 调度中心 + AI 助手**（同一迭代），二期为任务定义表与 AI 会话持久化（本次不实施，保留设计）。

---

## 二、v1.0 勘误表（代码级验证结论）

| # | v1.0 表述 | 实际 | 处置 |
| --- | --- | --- | --- |
| 1 | `utils/sse/*` 是 `EventSource`，仅支持 GET | `utils/sse/connection.ts` 已是 `fetch + ReadableStream + TextDecoder`，支持注入 `fetchImpl/sleepImpl`，且自带指数退避重连 | 删除该论断；AI 流式**不复用** connection（对话不能无限重连、不能重放 body），只复用 `parseSseFrames` |
| 2 | 执行历史缺"耗时列排序" | 前端 `views/monitor/jobLog/data.tsx` 已给 `startTime/costTime` 配 `sortable:true`，后端 `OrderByMapper` 白名单已放行 `CostTime` | 该条删除；只补 `jobGroup/executorName` 两个筛选 |
| 3 | 执行历史缺 `job_group/executor_name` 字段 | `SysJobLogVo` 与实体映射早已包含两列（只是不可筛选） | 同上，只补筛选与索引 |
| 4 | 仅 `UseAdoStore=false` 导致暂停/恢复失真 | 还有 `JobKey` 身份不一致导致**手动触发失效**、列表 `scheduled` 恒 false（见 §一.4） | 新增 P0-4，纳入一期修复 |
| 5 | 实例页可直接读出角色/心跳/失联态 | 端口只有 `GetActiveInstancesAsync`（返回 ID），心跳值只有 unix 时间戳；Api 在 ManageOnly 下不注册 Redis 注册表 | 扩端口（角色 + 心跳时间 + 在线标记），两宿主都注册心跳 |
| 6 | 过渡期保留 `/snail-ai` 双路由 | 未发布、前端唯一调用方是即将删除的 register 调用 | 一次性切换到 `/ai`，不保留旧路由 |
| 7 | AI 端点权限从 `<authenticated>` 收紧 | 权限基线里 `SnailAiController.*` 确为 `<authenticated>`；但前端无任何 AI 调用方 | 直接收紧为 `ai:chat:use`，无需迁移期 |
| 8 | 限流返回 429 | `RateLimitMiddleware` 返回 **HTTP 200 + `{code:500,msg}`**（与源端 ServiceException 一致） | PRD/前端错误处理按"HTTP 200 + 业务错误体"实现 |
| 9 | 契约基线更新变量 `RUYOI_CONTRACT_UPDATE` | 实际为 `RUOYI_CONTRACT_UPDATE=1` | 勘误 |
| 10 | 新增 `Scheduling:OverviewWindowHours` 配置键 | 窗口由前端 `?hours=` 传入即可，新增键会触发 `config.manifest.json` 双向校验与文档同步成本 | 不新增配置键 |
| 11 | 删除 `SvgSnailJobIcon` 即可 | 仅 `icons/svg/index.ts`、`icons/index.ts` 两处引用；另有人工运维脚本 `scripts/菜单图标替换sql/update_icon.sql` 引用 `svg:snail-job` | 一并清理脚本中的两行 |
| 12 | AI 会话删除端点等价于清缓存 | 会话键未按用户隔离，存在跨用户读写风险 | 修订键格式（§D4） |

---

## 三、背景与现状（已核对）

### 3.1 前端

| 位置 | 现状 |
| --- | --- |
| `frontend/admin/src/views/monitor/snailjob/index.vue:3` | `<iframe src="http://localhost:8800/snail-job">` |
| `frontend/admin/src/views/monitor/snailai/index.vue:3` | `<iframe src="http://localhost:8900/snail-ai">` |
| `frontend/admin/src/views/ai/chat/index.vue:16-26` | 先调 `registerSnailUser()` 取 `openId`，再 iframe 到 `${apiURL}/snail-chat/`；后端无此端点 |
| `frontend/admin/src/api/agent/index.ts:5-7` | `POST /snail-ai/user/register`，全仓唯一调用点 |
| `views/monitor/job/index.vue` | VxeGrid + 手动触发 + 按分组暂停/恢复；无详情、无 CRUD、无实例视图 |
| `views/monitor/jobLog/index.vue` | 分页 + 删除 + 清空；`joblog-search.vue` 仅 `jobName/status/时间` |
| `utils/sse/parse.ts` | `parseSseFrames` 增量分帧（`\n\n`、CRLF、注释帧） |
| `utils/sse/connection.ts` | fetch + ReadableStream + 退避重连（GET 语义，不可用于对话 POST） |
| `api/install/index.ts:200-230` | 已有 `fetch` 直连 + 手工解 `R` 错误体的先例（AI 流式可参照） |

### 3.2 后端

| 能力 | 现状 |
| --- | --- |
| 调度端点 | `GET /monitor/job/list`、`POST /monitor/job/trigger|pause|resume`；权限 `monitor:job:*`；直接注入 `IJobScheduler`/`IJobExecutorRegistry`（无 Mediator） |
| 调度器实现 | `QuartzJobScheduler`（`SchedulingExtensions.cs:150-189`）：`GetRegisteredJobsAsync` 只返回 `(Name, Group)`；`Pause/Resume` 只能按 group；**无 JobDetail/Trigger/NextFireTime 查询** |
| 任务定义 | 无 `sys_job` 表。目录来自 `[JobExecutor]` 注册表；触发计划来自 `Scheduling:Jobs`，启动时写入 JobStore |
| JobKey 身份 | `JobSchedulerBootstrap` 用 `Jobs[].Name`（`job-log-clean`）建键，`QuartzJobScheduler.TriggerAsync` 用执行器名（`jobLogClean`）建键 → 触发 404（Quartz JobPersistenceException） |
| 执行历史 | `sys_job_log`（含 `job_group/executor_name`），索引仅 `job_name`、`start_time`；查询支持 `jobName/status/时间` + 白名单排序 |
| 实例注册 | `IInstanceRegistry`（Redis：`scheduling:instances` 集合 + `scheduling:instance:{id}` 心跳，租约 90s/心跳 30s）；**无查询端点**，**Api 不注册**，**值只有时间戳** |
| 宿主分工 | `RuoYi.JobWorker`：`ManageOnly=false`；`RuoYi.Api`：`ManageOnly=true`（只注册 JobDetail，不建触发器） |
| 存储模式 | 两宿主默认 `UseAdoStore=false`（各自 RAMJobStore） |
| AI 端点 | `POST /snail-ai/chat`、`POST /snail-ai/chat/stream`（SSE）、`GET /snail-ai/config`；类级 `[Authorize]`，无限流以外的权限码 |
| AI 配置端点 | `AiRuntimeInfo(Enabled, Model)` —— 无工具列表/TTL/多智能体信息 |
| AI 会话 | `MafAiChatClient`：键 `ai:session:{sessionId}`（全局命名空间），TTL = `Ai:SessionTtlMinutes`；未登记 `CacheCatalog` |
| AI 模型 | `MafAiChatClient` + `OpenAiChatClientProvider`（OpenAI 兼容）；未启用抛 `ServiceException` |
| 配置校验 | `Ai` 只有"多智能体 vs 专家路由"一条 Warning；缺 ApiKey/BaseUrl 无启动期提示 |

### 3.3 问题清单（v2.0）

| 编号 | 问题 | 影响 | 优先级 |
| --- | --- | --- | --- |
| P0-1 | 两个菜单 iframe 指向不存在的 Java 服务 | 管理员误判系统故障 | P0 |
| P0-2 | `POST /snail-ai/user/register` 前后端契约断裂 | `views/ai/chat` 永远进不去 | P0 |
| P0-3 | `UseAdoStore=false` 时 Api 与 Worker 不是同一 JobStore | 暂停/恢复/已调度状态失真 | P0 |
| P0-4 | `JobKey` 身份不一致（配置名 vs 执行器名） | **手动触发对配置任务必然失败**、`scheduled` 恒 false | P0 |
| P1-1 | 调度无可观测聚合（成功率、耗时、下次触发、在线实例） | 无法回答"任务到底跑没跑、下次什么时候跑" | P1 |
| P1-2 | 执行历史缺 `jobGroup/executorName` 筛选与联合索引 | 分组/执行器排障需全表扫 | P1 |
| P1-3 | AI 无界面，`/snail-ai` 三端点无人调用 | 已付费的模型能力没有出口 | P1 |
| P1-4 | 实例注册表无查询端点、Api 不注册、无角色 | "实例"页无法实现 | P1 |
| P2-1 | AI 会话不在 `CacheCatalog`，且未按用户隔离 | 运维不可见；存在跨用户会话读写（IDOR） | P1 |
| P2-2 | 菜单权限串 `monitor:snailjob:list`、`monitor:snailai:list` 与端点权限不匹配 | 授权口径混乱（仅菜单层，不影响端点） | P2 |
| P2-3 | 任务定义不可增删改，只能改配置重启 | 与 SnailJob 控制台能力差距最大项 | P2（二期） |

### 3.4 设计原则与约束（不变）

- **分层**：Domain → Application（Mediator 命令/查询 + 端口）→ Infrastructure（Quartz/Redis/FreeSql 适配）→ Api（薄 Controller + DTO）。查询实现在 `Infrastructure/ReadModels`，Controller 不写业务分支。
- **契约门禁**：`OpenApiContractTests` 只允许新增；`PermissionCatalogTests` 要求 `permissions.baseline.json` 精确一致；新增路由前缀必须登记 `OpenApiGroupExtensions.All`。
- **种子规范**：菜单/按钮只以 `InstallSeedData` 的 C# 实例声明；ID 必须落在核心段 `< 1761400000000020000`。
- **配置治理**：新增配置键必须同步 `backend/config.manifest.json`；本方案**不新增配置键**。
- **不引入新中间件**：调度复用 Quartz + Redis + RabbitMQ，AI 复用 MAF + Redis 缓存。

---

## 四、产品设计

### 4.1 信息架构调整

**调整前**

```
系统监控
├── 在线用户
├── 缓存监控
├── 服务监控
├── 任务调度中心   ← iframe 8800（死链）
├── AI控制台       ← iframe 8900（死链）
├── 任务调度       ← Quartz 执行器列表
└── 调度日志       ← sys_job_log
```

**调整后**

```
系统监控
├── 在线用户
├── 缓存监控
├── 服务监控
└── 调度中心       ← 单页四 Tab：概览 / 任务 / 执行历史 / 实例
AI 助手（一级）    ← 原生对话页（Ai:Enabled=false 时为引导态）
```

- 「调度中心」：`Path=scheduler`、`Component=monitor/scheduler/index`、`Perms=monitor:job:list`，复用原 `SchedulerMenu=1761400000000018000`。
- 「调度日志」菜单（`1761400000000018010`）下线，其按钮 `1761400000000018011/12` 改挂到「调度中心」下（权限码不变）。
- 「AI 助手」：一级菜单，ID `1761400000000000004`、`Path=assistant`（前端地址 `/assistant`，避免与后端 `/ai` API 前缀混淆）、`Component=ai/assistant/index`、`Perms=ai:chat:use`、`Icon=lucide:bot`。
- 下线：`monitor/snailjob`、`monitor/snailai`、`ai/chat` 三处页面、`api/agent`、`SvgSnailJobIcon`，以及菜单 `1761400000000000120/121`。

### 4.2 调度中心 PRD

**Tab 1｜概览**

- 指标卡（窗口 1h / 24h / 7d，默认 24h）：执行次数、成功率、平均耗时、失败次数、在线实例数。
- 失败 Top5：任务名 / 分组 / 失败次数 / 最近失败时间；点击切到「执行历史」并带 `jobName` 筛选。
- 即将触发 Top5：任务名 / 分组 / 下次触发时间 / 计划（cron 或间隔）。
- 空态："尚未产生执行记录，可在「任务」页手动触发验证"。

**Tab 2｜任务（执行器）**

| 列 | 说明 |
| --- | --- |
| 名称 / 分组 | 执行器标识（`[JobExecutor]`）；分组取调度器 JobKey.Group |
| 说明 | 执行器描述 |
| 触发方式 | Cron / 固定间隔 / 仅手动 |
| 计划 | cron 表达式或间隔秒数 |
| 下次触发 | Quartz `NextFireTimeUtc`；无触发器显示 `-` |
| 状态 | 运行 / 已暂停 / 仅观察（未启用 AdoStore） |
| 重试 | 最大次数 / 间隔 |
| 操作 | 触发一次、暂停、恢复、查看日志（带 jobName 筛选） |

- 批量按分组暂停/恢复：保留。
- 单任务暂停/恢复：一期提供；`manageable=false` 时**全部写操作置灰**并提示"当前为内存调度模式，管理端与执行端不是同一个 JobStore"。
- 二期：新增/编辑/删除任务定义（cron、参数、重试、启停），变更即时生效。

**Tab 3｜执行历史**

- 复用现有 jobLog 表格与详情抽屉；新增 `分组`、`执行器` 两个筛选；排序/分页/删除/清空沿用。
- 支持从「任务」Tab 与「概览-失败 Top5」带入 `jobName` 筛选。
- 导出放二期（通用 Excel 能力）。

**Tab 4｜实例**

| 列 | 说明 |
| --- | --- |
| 实例 ID | `Scheduling:InstanceId` |
| 角色 | 管理端（Api）/ 执行端（Worker） |
| 心跳时间 | 心跳键内记录的最后续约时刻 |
| 状态 | 在线 / 已失联（心跳时刻超出租约 `Scheduling:InstanceLeaseSeconds`，记录保留 7 天供排障） |
| 本机 | 与当前宿主 `InstanceId` 相同则标记 |

- 空态：`Scheduling:InstanceRegistry=Single` 时提示"当前未启用 Redis 实例注册表，仅显示本机"。

### 4.3 AI 助手 PRD

**入口与状态**

- 一级菜单入口（顶栏快捷入口二期）。
- 打开先请求 `GET /ai/config`：
  - `enabled=false` → 居中空态"AI 助手暂未就绪"，引导"请联系管理员在「AI 模型配置」中添加并启用一个模型"（**不暴露** `Ai:BaseUrl/Ai:ApiKey` 等运维术语；有 `ai:model:list` 权限时给「前往 AI 模型配置」直达按钮），不展示输入框。
  - `enabled=true` → 展示模型下拉（默认项置首）、会话 TTL、可用工具（本地 AIFunction + 外部 MCP）。

**对话区**

- 输入框多行，`Enter` 发送 / `Shift+Enter` 换行，发送中禁用。
- 用户/助手气泡；助手消息流式追加；Markdown 渲染（`@antdv-next/x-markdown`，代码块可复制）；用户上滚后暂停自动跟随。
- 操作：停止生成（AbortController）、清空当前会话（`DELETE /ai/session/{id}`）、重新生成（重发上一条用户消息）。
- 会话：单会话，`sessionId` 由流式首帧/非流式响应返回并保存在组件内；刷新即新会话（服务端 TTL 到期回收）。页面提示"会话最长保留 N 分钟"。

**错误与限流**

| 场景 | 表现 |
| --- | --- |
| 限流（HTTP 200 + `{code:500,msg:"访问过于频繁…"}`） | 提示后端 `msg`，保留已输入内容 |
| 模型未配置 / 上游超时 | 展示后端 `message`，提供"重试" |
| 流中断 | 保留已生成内容 + "连接中断，可重试" |
| 登录失效 | 走全局 401（业务码 401）处理，不单独提示 |

**权限**：页面与三个端点统一 `ai:chat:use`；超管由 `IsSuperAdmin` 放行。

**一期不做**：多模型切换、密钥管理、Agent 编排、历史会话列表。

> **后续**：多模型切换与密钥管理已由 `docs/ai-config-remediation-plan.md`（v2.0）承接并落地——
> 模型清单入 `sys_ai_model`、管理端 `/ai/model/*`、对话页模型下拉（`/ai/chat` 带 `modelKey`，切换即重置会话）。

### 4.4 验收标准（产品口径）

1. 任一菜单点击不再出现 iframe 连接失败；控制台无 404 / ERR_CONNECTION_REFUSED。
2. 调度中心首屏 1s 内给出四个指标卡；可完成"触发 → 执行历史出现记录"闭环（AdoStore 模式）。
3. 暂停后该任务不再按计划执行，恢复后按计划执行；状态与下次触发时间刷新后一致。
4. 内存模式下页面明确标注"仅观察"，写操作置灰，不展示虚假的暂停态。
5. AI 在 `Ai:Enabled=true` 时流式输出，停止生成后不再追加；`enabled=false` 时为空态引导。
6. 1280×720 及以上可用；空态/加载态/错误态齐全。

---

## 五、架构设计

### 5.1 总体结构

```
┌──────────────────────── frontend/admin（Vben 5） ────────────────────────┐
│ views/monitor/scheduler（四 Tab）        views/ai/assistant（对话）        │
│ api/monitor/job · joblog                 api/ai/chat                      │
│ utils/sse/post-stream（fetch POST + 复用 parseSseFrames）                  │
└───────────────┬──────────────────────────────────┬───────────────────────┘
                │ REST                              │ POST + text/event-stream
┌───────────────▼──────────────────────────────────▼───────────────────────┐
│ RuoYi.Api（ManageOnly=true）                                              │
│ Controllers/Monitor/{JobController,JobLogController}  Controllers/Ai/AiChatController
│ Application：GetJobOverviewQuery / GetJobInstanceQuery / DeleteAiSessionCommand
│ SharedKernel：RequirePermission / Options / CacheCatalog                  │
└───────────────┬──────────────────────────────────┬───────────────────────┘
                │ IJobScheduler / IInstanceRegistry │ IAiChatClient / Store
┌───────────────▼──────────────┐   ┌───────────────▼───────────────────────┐
│ Quartz AdoJobStore（共享 DB） │   │ Redis：ai:session:{userId}:*、scheduling:* │
│ RuoYi.JobWorker（执行）       │   │ MAF / OpenAI 兼容 Provider             │
└──────────────────────────────┘   └───────────────────────────────────────┘
```

### 5.2 关键决策

**D1｜统一 JobKey 身份 = 执行器名（P0，修复 P0-4）**

- `Scheduling:Jobs[]` 的 `Type`（执行器名）是 JobKey.Name，`Group` 是 JobKey.Group；`Name` 降级为**显示别名**（写入 JobDataMap `displayName`），不再参与身份（`SchedulingOptions.JobScheduleOptions` 注释已同步）。
- `TriggerAsync/Audit 日志/Pause/Resume` 全部按执行器名寻址；`TriggerAsync` 增加兜底：先按 `(executorName, descriptor.Group)` 取，取不到则扫描 JobDataMap 的 `executorName` 匹配。
- 收益：`sys_job_log.job_name` 与 `executor_name` 一致，前端"查看日志"按任务名筛选可命中；`scheduled` 字段恢复真实。

**D2｜调度管理面必须与执行面共享 JobStore（P0，原 D1）**

- 管理能力（含手动触发）以 `Scheduling:UseAdoStore=true`（`db/quartz/` 四方言脚本）+ `EnableClustering=true` 为准；Api 与 JobWorker 指向同一库，Api 继续 `ManageOnly=true`。
- 降级：非 AdoStore 时 `/monitor/job/list` 返回 `manageable=false`，前端**置灰全部写操作**（触发、暂停、恢复），只保留观测与执行历史。理由：RAM 模式下 Api 与 Worker 是两个调度器，触发也只会打在本进程空店铺上。
- 启动日志与页面都要明确展示当前调度模式。

**D3｜实例可见性（修复 P1-4）**

- `IInstanceRegistry` 扩展：注册时写入 `{role, heartbeatAt}`，新增 `GetInstancesAsync()` 返回 `InstanceHeartbeatVo(InstanceId, Role, LastHeartbeatAt, Online)`。
- `AddRuoYiScheduling`：`InstanceRegistry=Redis` 时**两宿主都**使用 Redis 注册表并启用心跳（角色：`ManageOnly` → `api`，否则 `worker`）。原因：只让 Worker 注册时，Api 的管理页永远看不到自己、也无法判断 Worker 存活。
- `Single` 模式：返回本机一条，`Role` 取当前宿主。
- 存储格式变更（心跳值由时间戳改为 JSON）无需兼容（项目未发布）。
- **在线判定与记录保留分离**：在线 = `now - heartbeatAt <= InstanceLeaseSeconds`（不再用键 TTL 表达离线），
  心跳键本身保留 7 天，因此"停服 90s"后仍能在实例页看到「已失联 + 角色 + 最后心跳」；
  只有心跳键彻底消失的僵尸成员才在读取时惰性剔除（避免集合无限膨胀）。分片/概览只取在线成员。

**D4｜AI 端点一次性迁移 + 会话按用户隔离（原 D3/D4 修订）**

- 路由 `/snail-ai/*` → `/ai/*`，控制器更名 `AiChatController`；**不保留旧路由**。
- 权限统一 `ai:chat:use`（含 `GET /ai/config`），基线重生成。
- 会话键 `ai:session:{userId}:{sessionId}`：`MafAiChatClient` 注入 `ICurrentUser`；`sessionId` 仅是用户内序号，跨用户不可读写。删除端点只删当前用户命名空间。
- `ai:session` 登记 `CacheCatalog`（键前缀 `ai:session:*`），运维可见/可清；缓存监控页清理该项等价于"全员会话失效"，行为可接受（不涉及撤销链）。

**D5｜一期不引入 `sys_job` 表，二期再上任务定义 CRUD**

| | 一期（本次） | 二期 |
| --- | --- | --- |
| 任务目录 | 代码内 `[JobExecutor]` 注册表（唯一事实来源） | `sys_job` 表（DB 为准） |
| 触发计划 | 配置 `Scheduling:Jobs` → 启动写 JobStore | DB 行 → 启动/变更同步 JobStore |
| 管理能力 | 观测 + 运行态操作 | 增删改 + 启停 + 即时生效 |
| 风险 | 新增任务仍需发版/改配置 | DB 与 Quartz 双写一致性、多实例并发修改 |

**D6｜AI 会话不落库（一期）**

- 一期只补：用户隔离、`CacheCatalog` 登记、删除端点、`/ai/config` 运行时信息。
- 二期若需历史会话/跨设备续聊，再评估 `sys_ai_session` / `sys_ai_message`（留存与脱敏合规单独立项）。

### 5.3 后端接口设计

#### 5.3.1 调度

| 方法 | 路由 | 权限码 | 说明 |
| --- | --- | --- | --- |
| GET | `/monitor/job/list` | `monitor:job:list` | 响应扩展 `triggerType/cron/intervalSeconds/nextFireTime/paused/manageable` |
| POST | `/monitor/job/trigger` | `monitor:job:trigger` | 请求体不变；修复 JobKey 解析 |
| POST | `/monitor/job/pause` | `monitor:job:pause` | 按 group（不变） |
| POST | `/monitor/job/resume` | `monitor:job:resume` | 按 group（不变） |
| POST | `/monitor/job/{name}/pause` | `monitor:job:pause` | 单任务暂停（`?group=`，默认 ruoyi） |
| POST | `/monitor/job/{name}/resume` | `monitor:job:resume` | 单任务恢复 |
| GET | `/monitor/job/instances` | `monitor:job:list` | 实例列表 |
| GET | `/monitor/job/overview` | `monitor:job:list` | `?hours=1\|24\|168`，指标卡 + Top 榜 |

DTO：

```csharp
public sealed record JobInfoVo(
    string Name, string Group, string Executor, string? Description,
    int MaxRetryTimes, int RetryInterval, bool Scheduled,
    string TriggerType,          // cron | interval | manual
    string? Cron,
    int? IntervalSeconds,
    DateTimeOffset? NextFireTime,
    bool Paused,
    bool Manageable);

public sealed record JobInstanceVo(
    string InstanceId, string Role, DateTimeOffset? LastHeartbeatAt, bool Online, bool Current);

public sealed record JobOverviewVo(
    int Hours, int Executions, int Success, int Failed, double SuccessRate,
    long AverageCostMs, int OnlineInstances,
    IReadOnlyList<JobFailureTopVo> FailureTop,
    IReadOnlyList<JobUpcomingVo> Upcoming);

public sealed record JobFailureTopVo(string JobName, string JobGroup, int Failures, DateTimeOffset? LastFailureAt);
public sealed record JobUpcomingVo(string JobName, string JobGroup, DateTimeOffset NextFireTime, string? Cron, int? IntervalSeconds);
```

#### 5.3.2 执行历史

| 方法 | 路由 | 权限码 | 变更 |
| --- | --- | --- | --- |
| GET | `/monitor/jobLog/list` | `monitor:jobLog:list` | 查询 DTO 增加 `jobGroup`、`executorName` |
| DELETE | `/monitor/jobLog/{ids}` | `monitor:jobLog:remove` | 不变 |
| DELETE | `/monitor/jobLog/clean` | `monitor:jobLog:remove` | 不变 |

#### 5.3.3 AI

| 方法 | 路由 | 权限码 | 变更 |
| --- | --- | --- | --- |
| GET | `/ai/config` | `ai:chat:use` | 迁移 + 扩展 `maxMessages/sessionTtlMinutes/multiAgent/tools[]` |
| POST | `/ai/chat` | `ai:chat:use` | 迁移 + 权限收紧 |
| POST | `/ai/chat/stream` | `ai:chat:use` | 迁移 + 权限收紧；SSE 帧序不变（`message`→`done`/`error`） |
| DELETE | `/ai/session/{sessionId}` | `ai:chat:use` | 新增：删除当前用户会话 |
| — | ~~`/snail-ai/*`~~ | — | **不保留**（未发布，一步切换） |
| — | ~~`/snail-ai/user/register`~~ | — | **不实现**，前端删除调用 |

`AiRuntimeInfo` 扩展为 `(Enabled, Model, MaxMessages, SessionTtlMinutes, MultiAgent, Tools[])`；`IAiChatClient` 之外新增 `IAiRuntimeInfoProvider`（Infrastructure 实现，聚合本地 `AIFunction` + MCP 工具名）与 `IAiSessionStore`（删除当前用户会话）。

### 5.4 分层落位

| 层 | 调度 | AI |
| --- | --- | --- |
| Domain | `SysJobLog`（已有）；二期 `SysJob` | 无（会话不落库） |
| Application | `GetJobOverviewQuery`、`GetJobInstanceQuery`；按 name 暂停/恢复复用现有 Controller→端口路径（写操作不应包事务） | `DeleteAiSessionCommand` |
| Infrastructure | `QuartzJobScheduler` 扩展（`GetJobsAsync`、`PauseJob/ResumeJob(name)`、`Manageable`）；`ReadModels/Monitor/JobOverviewQueryHandler`；`RedisInstanceRegistry` 扩展 | `AiSessionStore`、`AiRuntimeInfoProvider`；`MafAiChatClient` 会话键按用户分区；`CacheCatalog` 登记 |
| Api | `JobController`/`JobLogController` 薄层 + 权限特性 | `AiChatController`（路由 `/ai`，取代 `SnailAiController`） |

> 说明：`JobController` 现有 4 个端点直接注入端口（无 Mediator），本次**新增只读聚合**走 Mediator，运行态写操作继续走端口（避免为一次 TriggerJob 套事务管道）。这是对 v1.0"全部走 Mediator"的简化。

### 5.5 数据模型变更

**一期（无新表）**

- `sys_job_log` 增补索引（FreeSql 显式映射）：
  - `idx_sys_job_log_group_time (job_group, start_time)`
  - `idx_sys_job_log_executor_time (executor_name, start_time)`
- `UseAutoSyncStructure(true)` 会同步索引；发布窗口执行，大表先评估锁表时间。

**二期（`sys_job`，评审后立项）**：字段同 v1.0 §4.5（job_id/job_name/job_group/executor_name/trigger_type/cron/interval_seconds/job_params/max_retry_times/retry_interval/status/misfire_policy/remark/审计列），唯一键 `(job_group, job_name)`。

### 5.6 配置与校验

| 键 | 变更 | 说明 |
| --- | --- | --- |
| `Scheduling:UseAdoStore` | 生产/集群置 `true` | 管理面可写前提（D2）；启动日志打印当前模式 |
| `Scheduling:ConnectionString` | 部署时提供（与 Api 同库） | 留空且 `UseAdoStore=true` 时现有校验已 Error |
| `Scheduling:InstanceRegistry` | 多实例置 `Redis` | 两宿主均注册（D3） |
| `Ai:Enabled` | 部署决定 | 前端据此显示引导态（与"至少一个启用模型"取 AND） |
| ~~`Ai:ApiKey` 校验~~ | **已废弃** | `Ai:BaseUrl/ApiKey/Model` 三键已删除（`docs/ai-config-remediation-plan.md` ADR-3）；"缺模型/缺密钥"改为运行时语义（`/ai/config` 引导态 + 对话报错），启动期只保留"`Ai:Enabled=true` 但 `Encryption:Enabled=false`"Warning |

**不新增**任何配置键（窗口由前端参数给出），`config.manifest.json` 无需变更。

### 5.7 权限矩阵

| 权限码 | 类型 | 说明 |
| --- | --- | --- |
| `monitor:job:list` | 菜单+按钮 | 调度中心查看（含概览/实例/日志查询按钮） |
| `monitor:job:trigger` | 按钮 | 触发一次 |
| `monitor:job:pause` | 按钮 | 暂停（分组/单任务） |
| `monitor:job:resume` | 按钮 | 恢复 |
| `monitor:jobLog:list` | 按钮 | 执行历史查看 |
| `monitor:jobLog:remove` | 按钮 | 删除/清空 |
| `ai:chat:use` | 菜单+按钮 | AI 助手使用（新增） |
| `monitor:snailjob:list` | 废弃 | 随菜单删除移除 |
| `monitor:snailai:list` | 废弃 | 同上 |

### 5.8 菜单与种子迁移

- `InstallSeedData`：
  - 删除 `1761400000000000120`（任务调度中心）、`1761400000000000121`（AI控制台）。
  - `SchedulerMenu=1761400000000018000` 改名为「调度中心」，`Path=scheduler`、`Component=monitor/scheduler/index`、排序 6。
  - `JobLogMenu=1761400000000018010` 下线；按钮 `18011/18012` 改挂 `SchedulerMenu`（权限码不变）。
  - 新增一级「AI 助手」`1761400000000000004`、`Perms=ai:chat:use`。
- 已安装库：`Seeds:AutoSync` 补新菜单；`DisableOrphanedMenus` 把不再声明的菜单置 `status=1`（数据保留）。发布说明提示"需为角色勾选 `ai:chat:use`"。

### 5.9 前端架构

| 项 | 设计 |
| --- | --- |
| 页面 | `views/monitor/scheduler/index.vue`（Tab 容器）+ `components/{OverviewPanel,JobTable,JobLogPanel,InstanceTable}.vue` |
| 复用 | 现有 `jobLog` 的 `data.tsx`、`joblog-search.vue`、`joblog-detail-drawer.vue` **移入** `scheduler/components/`，原 `views/monitor/jobLog/index.vue` 删除（避免双份维护） |
| API | `api/monitor/job/index.ts` 增 `jobOverview/jobInstances/pauseJob(name)/resumeJob(name)`；`joblog` 查询参数补 `jobGroup/executorName` |
| AI API | 新增 `api/ai/chat/index.ts`（`getAiConfig/chatStream/deleteSession`），删除 `api/agent` |
| 流式 | 新增 `utils/sse/post-stream.ts`：`fetch(POST, {Authorization, Content-Type, signal})` + `ReadableStream` + `parseSseFrames`；**不重连**、不重放 body；非 `text/event-stream` 时按 `R` 错误体解析 `msg`（覆盖限流/未启用） |
| 状态 | `views/ai/assistant/hooks/use-ai-chat.ts`：`messages/streaming/sessionId/error/send()/stop()/clear()/regenerate()`（页面级状态，不进 store；**不进 `@/hooks` 桶**——桶导出会与 `utils/http` 形成循环依赖） |
| 权限 | 按钮 `v-access:code`；页面由后端菜单驱动 |
| 三态 | `Page` + 骨架/Empty + `message.error`；Tab 惰性渲染（`destroy-on-hidden`）避免四表格同时请求 |

### 5.10 契约与门禁影响

| 门禁 | 影响 | 处置 |
| --- | --- | --- |
| `OpenApiContractTests` | `/ai/*` 新增、`/snail-ai/*` 移除、`JobInfoVo` 增字段 | `RUOYI_CONTRACT_UPDATE=1` 重写基线并评审 diff |
| `OpenApiGroupContractTests` | `/ai` 前缀必须落入某分组 | `OpenApiGroupExtensions` 的 `resource` 组把 `/snail-ai` 换成 `/ai` |
| `PermissionCatalogTests` | 控制器改名 + 权限码新增 | 同上，基线一并重生成 |
| `ConfigManifestArchitectureTests` | 无新增键 | 不涉及 |
| `SeedDataArchitectureTests` | 禁止 SQL 种子 | 只改 `InstallSeedData` |
| `LayeringTests` / `DependencyTests` | 新增 Controller 依赖、SSE 豁免 | 控制器不出 `R<T>` 仅 SSE 端点；不引用 FreeSql/Infrastructure |
| `SchedulingConfigArchitectureTests` | `Scheduling:Jobs[].Type` 必须命中真实执行器 | 身份改为 Type 后口径不变 |

---

## 六、实施计划（分阶段）

> 勾选状态为本次交付结果；P3/P4 为已评审的二期设计，本次不实施。

### P0 清理（0.5 人天）✅

- [x] 删除 `views/monitor/snailjob`、`views/monitor/snailai`、`views/ai/chat`、`api/agent`。
- [x] 删除 `SvgSnailJobIcon`（定义 + 两处导出 + `icons/snail-job.svg`），清理 `scripts/菜单图标替换sql/update_icon.sql` 中的 `svg:snail-job`。
- [x] 种子删除菜单 120/121 与 `monitor:snail*` 权限。

### P1 调度中心（一期，4 人天）✅

- [x] 修复 `JobKey` 身份不一致（bootstrap 用执行器名；`TriggerAsync` 兜底扫描）。
- [x] `IJobScheduler` 扩展：`Manageable`、`GetJobsAsync`（trigger/nextFire/paused）、`PauseJobAsync/ResumeJobAsync(name)`。
- [x] `IInstanceRegistry` 扩展：角色 + 心跳时间 + 在线标记；两宿主均注册。
- [x] 新增 `/monitor/job/overview`、`/monitor/job/instances`、`/{name}/pause|resume`；`/list` 扩字段。
- [x] 执行历史补 `jobGroup/executorName` 筛选与两个联合索引。
- [x] 启动首行打印调度模式（AdoJobStore/RAMJobStore + 角色 + 注册表实现）。
- [x] 前端「调度中心」四 Tab；`manageable=false` 时写操作置灰。

### P2 AI 助手（一期，4 人天）✅

- [x] 路由 `/snail-ai/*` → `/ai/*`，控制器更名 `AiChatController`，权限收紧 `ai:chat:use`。
- [x] `/ai/config` 扩字段；新增 `DELETE /ai/session/{sessionId}`；`ai:session` 登记 `CacheCatalog`。
- [x] 会话键按用户分区（修复跨用户读写）。
- [x] 前端「AI 助手」对话页 + `post-stream` + 停止生成 + 清空会话 + Markdown。
- [x] `ConfigConsistencyValidator` 增加 `Ai:Enabled` 缺 Key 的 Warning。

### P3 调度二期（9 人天，未实施）

- 任务定义表 `sys_job` + CRUD + 启动/变更同步 JobStore + 审计；DB 为唯一事实来源、JobStore 只做投影；前端任务表单。
- 前置：P1 验收通过、表结构评审、`SchedulingConfigArchitectureTests` 扩展为"DB 行也校验执行器存在"。

### P4 AI 二期（3 人天，未实施）

- `sys_ai_session`/`sys_ai_message` 持久化、历史会话列表；合规评审（留存/脱敏）。
- 「多模型选择」已从本条目移出：由 `docs/ai-config-remediation-plan.md` 承接并**已落地**（`sys_ai_model` + `/ai/model/*` + 请求级 `modelKey`）。
- 「用量成本 / 用户偏好 / 配额 / 故障降级」亦已由该方案 P3 落地（`sys_ai_usage`、`sys_ai_user_pref`、`daily_quota`、`fallback_model_key`），
  本方案不再重复；P4 只剩"会话与消息持久化 + 历史列表"。

---

## 七、测试与验收

### 7.1 自动化（本期落地）

| 层级 | 用例 |
| --- | --- |
| UnitTests | 概览聚合（成功率/平均耗时/Top N，SQLite 临时库）；`ConfigConsistencyValidator` 的 AI 缺 Key Warning；`AiSessionKeys` 用户隔离键（表驱动合法性、非法标识拒绝续聊、删除只命中本人命名空间） |
| UnitTests（既有扩展） | `JobLogQueryTests` 增加 `jobGroup/executorName` 过滤用例；`InstanceRegistryTests` 覆盖"超出租约不参与分片但保留已失联明细""无心跳僵尸成员惰性剔除" |
| ContractTests（离线，`ApiHostFactory`） | `SchedulerAiEndpointTests`：新端点存在于 OpenAPI、匿名访问返回 HTTP 200 + 业务码 401、旧 `/snail-ai/*` 已从路由面移除；`RUOYI_CONTRACT_UPDATE=1` 重生成 OpenAPI + 权限基线 |
| ArchTests | 分层/配置清单/控制器返回 `R<T>`/匿名端点无权限特性 |
| 前端 | `pnpm lint` + `typecheck` + `test:unit`；`post-stream` 单测（多帧/半帧/非事件流错误体带业务码 401/abort） |

> 备注：调度器写操作与 AdoStore 行为依赖真实 DB，放手工冒烟；不为它引入 Docker 依赖的离线用例。

### 7.2 手工冒烟

1. 内存模式启动 → 调度中心显示"仅观察"，触发/暂停/恢复全部置灰。
2. AdoStore（Api + Worker 同库）→ 触发 `jobLogClean` 立即执行并生成 `sys_job_log`（验证 P0-4 修复）→ 列表 `下次触发` 正确。
3. 单任务暂停 → 到点不执行；恢复 → 到点执行；分组暂停/恢复同样生效。
4. 执行历史按分组/执行器筛选命中；删除与清空生效。
5. 实例页：Api 与 Worker 各一条；Worker 停止 90s 后变"已失联"。
6. AI 未启用 → 引导态；启用 → 流式输出、停止生成、清空会话后上下文丢失。
7. 连续请求触发限流 → 页面展示后端 `msg`，输入不丢。

---

## 八、风险与对策

| 风险 | 影响 | 对策 |
| --- | --- | --- |
| 内存模式下管理面给出错误事实 | 运维误判 | `manageable` 字段 + 前端置灰 + 启动日志打印调度模式 |
| 生产库加索引锁表 | 发布期抖动 | 低峰期执行；大表副本预演 |
| 契约基线一次性重写 | 评审成本 | 单次提交 diff + 变更说明；`/ai` 与 `/snail-ai` 不做双轨 |
| 权限收紧导致既有用户不可用 | 体验 | 发布说明 + 默认角色勾选；超管不受影响 |
| 实例心跳格式变更 | 滚动升级期新旧不兼容 | 未发布，直接切换；灰度部署需整批重启 |
| 二期 DB 与 Quartz 双写不一致 | 任务丢失/重复 | DB 唯一事实来源 + 启动对账 + 变更后重建触发器 |
| SSE 经 YARP/Nginx 被缓冲 | 流式"一次性吐出" | 网关关闭响应缓冲、超时 > `Ai:TimeoutSeconds` |
| AI 会话仅 Redis，重启即丢 | 长对话中断 | UI 明示"会话最长保留 N 分钟"；二期再评估持久化 |

---

## 九、回滚与兼容

- 前端：删除 iframe 页面为纯删减，回滚只需还原页面与菜单种子。
- 后端：新增端点独立路由；仅 `/monitor/job/list` 增字段。回滚 API 不影响 Worker。
- 配置：`UseAdoStore` 回退 `false` 时管理面自动降级为只读。
- 菜单：孤儿菜单只 `status=1`，重新声明即恢复。
- AI 路由：`/ai` 为一次性改名，回滚需同时回退前端与契约基线（无历史调用方，风险可控）。

---

## 十、验收复核记录（2026-11-21）

对 §六 已勾选条目做代码级复核，全部落地；复核同时发现并修复下列缺陷（均已补测试）：

| # | 问题 | 影响 | 修复 |
| --- | --- | --- | --- |
| 1 | `RedisInstanceRegistry.GetActiveInstancesAsync` 在读取时把心跳过期的成员从集合删除 | 分片任务一旦跑过，实例页就看不到「已失联」记录，只剩"少了一台"（§7.2 冒烟 5 失效） | 在线判定改为"心跳时刻超出租约"，心跳键保留 7 天；只有心跳键彻底消失的僵尸成员才剔除 |
| 2 | `job-log-panel` 的 `jobName` 带入用 `immediate` + 默认 `pre` | Tab 初次渲染时子组件未挂载，`setJobName`/`commitProxy` 静默失效 → 「任务/失败 Top5 → 执行历史」丢筛选 | watcher 改 `flush: 'post'` |
| 3 | `hooks/index.ts` 导出 `useAiChat`，形成 `hooks → use-ai-chat → api/ai/chat → utils/http → hooks` 循环依赖 | `pnpm test:unit` 直接报 `useAppConfig is not a function`（潜在运行期 TDZ） | hook 下沉到 `views/ai/assistant/hooks/`，页面直接引入，不再进全局桶 |
| 4 | 前端流式对话把全量历史 + `sessionId` 一起回传 | 服务端会话快照已含历史，模型会看到两份同样的对话 | 有 `sessionId` 时只发本轮用户消息 |
| 5 | 流式通道未接入全局 401 | 登录过期时只在气泡里提示，不触发登出跳转（§4.3 错误表） | `postSseStream` 抛带业务码的 `SseStreamError`，hook 命中 401 交回 `handleUnauthorizedLogout` |
| 6 | 单任务"暂停/恢复"共用一个 `monitor:job:pause` 权限码 | 只有 `monitor:job:resume` 的角色看不到入口 | 拆成两个按钮，各挂对应权限码 |
| 7 | AI 会话标识写入侧不校验（删除侧才校验） | 可构造超长/带 `:` 的 `sessionId` | 抽出 `AiSessionKeys.IsValid`，读写两侧同口径 |
| 8 | 发送时先清空输入框再请求 | 限流 / AI 未启用时输入内容丢失（§4.3 错误表与 §7.2 冒烟 7 要求保留） | `send()` 返回"是否已产出内容"，首字未产出即失败时把输入还原 |

自动化门禁现状（本地全绿）：

- `RuoYi.ArchTests` 58 / `RuoYi.ContractTests` 58（新增 `SchedulerAiEndpointTests` 19 条）/ `RuoYi.UnitTests` 726 /
  `RuoYi.Modules.Demo.Tests` 22 / `RuoYi.Modules.Workflow.Tests` 306 / 离线 `RuoYi.IntegrationTests` 196。
- 前端 `typecheck`、`test:unit`（52 文件 359 用例）通过；本次涉及的目录 `eslint` 无告警
  （全仓 `pnpm lint` 仍有 35 个既存 error，全部位于本次未改动的文件）。

---

## 附录 A｜证据索引

| 主题 | 位置 |
| --- | --- |
| iframe 页面（已删除） | 原 `frontend/admin/src/views/monitor/{snailjob,snailai}/index.vue`；现目录只剩 `monitor/scheduler/` |
| 无效 AI 入口（已删除） | 原 `views/ai/chat/index.vue`、`src/api/agent/index.ts`；现为 `views/ai/assistant/` + `src/api/ai/chat/` |
| 调度端点 | `backend/hosts/RuoYi.Api/Controllers/Monitor/JobController.cs`、`JobLogController.cs` |
| 调度 DTO | `backend/src/RuoYi.Api.Contracts/Dtos/Monitor/JobManagementDtos.cs` |
| 调度器实现（含 JobKey 缺陷） | `backend/src/RuoYi.Infrastructure/Scheduling/SchedulingExtensions.cs:150-189` |
| 启动注册 | `backend/src/RuoYi.Infrastructure/Scheduling/JobSchedulerBootstrap.cs:44-105` |
| 实例注册表 | `backend/src/RuoYi.Infrastructure/Scheduling/Semantics/RedisInstanceRegistry.cs`、`SchedulingInstanceHeartbeat.cs` |
| 执行日志 | `backend/src/RuoYi.Domain/System/SysLogEntity.cs:113-148`、`Infrastructure/Persistence/EntityMappings/EntityMappings.System.cs:310-327` |
| 执行历史读模型 | `backend/src/RuoYi.Infrastructure/ReadModels/Monitor/JobLogQueryHandler.cs` |
| AI 端点 | `backend/hosts/RuoYi.Api/Controllers/Ai/SnailAiController.cs`（本次更名 `AiChatController`） |
| AI 会话 | `backend/src/RuoYi.Infrastructure/Ai/MafAiChatClient.cs:29-30,132-137,189-207` |
| AI 选项 | `backend/src/RuoYi.SharedKernel/Options/AiOptions.cs` |
| 缓存目录 | `backend/src/RuoYi.Api.Contracts/Caching/CacheCatalog.cs` |
| 菜单种子 | `backend/src/RuoYi.Infrastructure/Install/InstallSeedData.cs:158-166`、按钮 `:256-263` |
| 限流返回形态 | `backend/hosts/RuoYi.Api/Middleware/RateLimitMiddleware.cs:53-58`（HTTP 200 + 业务码） |
| 契约基线 | `backend/tests/RuoYi.ContractTests/Baselines/{openapi,permissions}.baseline.json`（更新：`RUOYI_CONTRACT_UPDATE=1`） |
| 前端 SSE 工具 | `frontend/admin/src/utils/sse/{parse,connection}.ts` |

## 附录 B｜非目标

- 不复刻 SnailJob 的动态分片可视化编排、任务依赖 DAG、告警通知、执行器在线发布。
- 不做 AI 模型/密钥管理界面（走配置与部署注入）。
- 不做多智能体可视化编排（`Ai:UseMultiAgent` 已支持，前端一期不暴露开关）。
- 不引入新数据库表承载调度日志（沿用 `sys_job_log`）。
- 不引入新的定时/消息中间件。
