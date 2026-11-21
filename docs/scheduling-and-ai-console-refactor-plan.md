# 调度中心与 AI 助手 前后端重构方案

| 项 | 内容 |
| --- | --- |
| 状态 | 待评审 |
| 适用版本 | .NET 10 迁移后的 `RuoYi.Net.slnx` 主栈 |
| 涉及端 | 后端 `RuoYi.Api` / `RuoYi.JobWorker` / `RuoYi.Infrastructure`，前端 `frontend/admin` |
| 关联文档 | `dotnet10-migration-plan.md` §5.7/§5.8、`dotnet10-milestone-plan.md` M4/M6、`module-seed-refactor-plan.md`、`ai-maf-integration.md` |
| 目标读者 | 产品、前端、后端、测试、运维 |

---

## 一、结论摘要

1. `/monitor/snailjob` 与 `/monitor/snailai` 两个菜单是 Java 侧车控制台的 iframe（`8800/snail-job`、`8900/snail-ai`），在 .NET 架构下**没有任何可访问的服务**，属于死链；同时 `views/ai/chat/index.vue` 调用的 `POST /snail-ai/user/register` 后端并不存在。
2. 调度与 AI 的后端能力已经具备替代品（Quartz + 实例注册表 + 重试/广播/分片/MapReduce；MAF + 对话端点，迁移后统一为 `/ai/chat|chat/stream|config`），缺的只是**面向人的管理界面**和少量**可观测端点**。
3. 本方案主张：**删除两个 iframe 页面**，把「任务调度」「调度日志」整合为单一「调度中心」页面，新建原生「AI 助手」对话页；分四期落地，一期只做"看得见、管得了运行态"，二期再引入任务定义表。
4. 关键前置缺陷：默认配置 `Scheduling:UseAdoStore=false` 时，Api 与 JobWorker 各持一个内存 Quartz Scheduler，**Api 侧的暂停/恢复操作的并不是 Worker 正在执行的调度**。调度中心一期必须先统一到 AdoJobStore，否则管理界面会给出错误的事实。

---

## 二、背景与现状

### 2.1 现状事实（代码为准）

**前端**

| 位置 | 现状 |
| --- | --- |
| `frontend/admin/src/views/monitor/snailjob/index.vue:3` | `<iframe src="http://localhost:8800/snail-job">`，文件首行注释即“建议通过菜单配置成外链” |
| `frontend/admin/src/views/monitor/snailai/index.vue:3` | `<iframe src="http://localhost:8900/snail-ai">` |
| `frontend/admin/src/views/ai/chat/index.vue:16-20` | 调 `registerSnailUser()` 取 `openId`，再 iframe 到 `${apiURL}/snail-chat/`；后端无 `user/register`，必然失败 |
| `frontend/admin/src/api/agent/index.ts:5-7` | `POST /snail-ai/user/register`，全仓唯一调用点即上面的页面 |
| `views/monitor/job/index.vue` | VxeGrid 列表 + 单任务触发 + 按分组暂停/恢复；无详情、无 CRUD、无实例视图 |
| `views/monitor/jobLog/index.vue` | 分页查询 + 删除 + 清空 |
| `utils/sse/*` | 已有 `parseSseFrames`、`createSseConnection`（EventSource，仅支持 GET 服务端推送） |

**后端**

| 能力 | 现状 |
| --- | --- |
| 调度端点 | `GET /monitor/job/list`、`POST /monitor/job/trigger|pause|resume`（按 group）；权限 `monitor:job:*` |
| 日志端点 | `GET /monitor/jobLog/list`（jobName/status/时间范围）、`DELETE /monitor/jobLog/clean|{ids}`；权限 `monitor:jobLog:*` |
| 任务定义 | **没有 `sys_job` 表**。任务目录来自代码里的 `[JobExecutor]` 执行器注册表；触发计划来自配置 `Scheduling:Jobs`，启动时写入 Quartz JobStore |
| 执行历史 | `sys_job_log`（job_log_id/job_name/job_group/executor_name/job_params/status/job_message/exception_info/start_time/stop_time/cost_time），索引仅 `job_name`、`start_time` |
| 实例注册 | `IInstanceRegistry`（Redis 实现：集合 `scheduling:instances` + 心跳键 `scheduling:instance:{id}`，租约 90s、心跳 30s），**无查询端点** |
| 宿主分工 | `RuoYi.JobWorker`：`ManageOnly=false`，真正执行；`RuoYi.Api`：`ManageOnly=true`，只做管理面 |
| 存储模式 | 默认 `Scheduling:UseAdoStore=false`（各自内存 JobStore）；集群画像才要求 AdoStore |
| AI 端点 | 现状为 `POST /snail-ai/chat`、`POST /snail-ai/chat/stream`（SSE）、`GET /snail-ai/config`（迁移目标 `/ai/*`，见 §4.3.3）；仅 `[Authorize]`，无限流以外的权限码 |
| AI 会话 | 仅 Redis：键 `ai:session:{sessionId}`，TTL = `Ai:SessionTtlMinutes`（默认 120）；无 DB 表，且未登记进 `CacheCatalog`，缓存运维页不可见 |
| AI 模型 | `MafAiChatClient` + `OpenAiChatClientProvider`（OpenAI 兼容，指纹缓存 client）；未启用时抛 `ServiceException` |
| 配置校验 | `Ai` 只有“多智能体 vs 专家路由”一条 Warning；缺 ApiKey/BaseUrl 无启动期校验 |

### 2.2 问题清单

| 编号 | 问题 | 影响 | 优先级 |
| --- | --- | --- | --- |
| P0-1 | 两个菜单 iframe 指向不存在的 Java 服务 | 管理员点进去看到连接失败，误判系统故障 | P0 |
| P0-2 | `POST /snail-ai/user/register` 前后端契约断裂 | `views/ai/chat` 永远进不去 | P0 |
| P0-3 | `UseAdoStore=false` 时 Api 管理面与 Worker 执行面不是同一个 JobStore | 暂停/恢复/已调度状态全部失真 | P0 |
| P1-1 | 调度无可观测聚合（成功率、耗时、下次触发、在线实例） | 无法回答“任务到底跑没跑、下次什么时候跑” | P1 |
| P1-2 | 执行历史缺 `job_group`/`executor_name` 过滤与索引 | 分组/执行器维度排障需全表扫 | P1 |
| P1-3 | 任务定义不可增删改，只能改配置重启 | 与 SnailJob 控制台的能力差距最大项 | P2（二期） |
| P1-4 | AI 无界面，`/snail-ai` 三个端点无人调用 | 已付费的模型能力没有出口 | P1 |
| P2-1 | AI 会话不在 `CacheCatalog` | 运维无法查看/清理 | P2 |
| P2-2 | 菜单权限串 `monitor:snailjob:list`、`monitor:snailai:list` 与后端端点权限不匹配 | 授权口径混乱 | P2 |

### 2.3 设计原则与约束

- **分层**：Domain（实体/聚合）→ Application（Mediator 命令/查询）→ Infrastructure（Quartz/Redis/FreeSql 适配）→ Api（薄 Controller + DTO）。Controller 不写业务分支。
- **契约门禁**：`OpenApiContractTests` 仅允许新增端点；`PermissionCatalogTests` 要求 `permissions.baseline.json` 精确匹配，任何新增/改名端点都必须显式更新基线并评审。
- **种子规范**：菜单/按钮只以 `InstallSeedData` 的 C# 实例声明，禁止 SQL 种子；模块化菜单走 `IInstallSeedContributor`；`Seeds:AutoSync` 补缺、`DisableOrphanedMenus` 停用孤儿。
- **配置治理**：新增配置键必须同步 `backend/config.manifest.json`，否则 `ConfigManifestArchitectureTests` 红。
- **不引入新中间件**：调度复用 Quartz + Redis + RabbitMQ，AI 复用 MAF + Redis 缓存，不新增数据库或消息组件。

---

## 三、产品设计

### 3.1 信息架构调整

**调整前**

```
系统监控
├── 在线用户
├── 缓存监控
├── Admin监控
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
├── Admin监控
└── 调度中心       ← 单页四 Tab：概览 / 任务 / 执行历史 / 实例
系统工具（或独立一级）
└── AI 助手        ← 原生对话页（受 Ai:Enabled 控制显示）
```

- 合并「任务调度中心」「任务调度」「调度日志」为「调度中心」一个菜单，路径 `/monitor/scheduler`，组件 `monitor/scheduler/index`，权限 `monitor:job:list`。
- 「AI 助手」路径 `/ai/assistant`，组件 `ai/assistant/index`，权限 `ai:chat:use`（新增）。未启用时菜单仍展示但页面为引导空态（便于管理员发现并配置）。
- 原 `monitor/snailjob`、`monitor/snailai`、`ai/chat` 三处页面与对应菜单、按钮权限全部下线。

### 3.2 调度中心 PRD

**Tab 1｜概览**

- 指标卡（窗口可选 1h / 24h / 7d）：执行次数、成功率、平均耗时、失败次数、在线实例数。
- 失败 Top5：任务名 / 分组 / 失败次数 / 最近失败时间，点击跳执行历史并带筛选。
- 即将触发 Top5：任务名 / 下次触发时间 / cron 表达式 / 状态。
- 数据为空时展示引导文案“尚未产生执行记录，可在「任务」页手动触发验证”。

**Tab 2｜任务（执行器）**

| 列 | 说明 |
| --- | --- |
| 名称 / 分组 | 执行器标识来自 `[JobExecutor]` |
| 说明 | 执行器描述 |
| 触发方式 | Cron / 固定间隔 / 仅手动（未配置触发器） |
| 计划 | cron 表达式或间隔秒数 |
| 下次触发 | 来自 Quartz `GetNextFireTimes`；未调度显示 `-` |
| 状态 | 运行 / 已暂停 / 不可管理（未启用 AdoStore） |
| 重试 | 最大次数 / 间隔 |
| 操作 | 触发一次、暂停、恢复、查看日志 |

- 批量操作：按分组暂停/恢复（保留现状）。
- 单任务暂停/恢复为一期新增（需 AdoStore；否则置灰并提示“当前为内存调度模式，仅支持观察”）。
- 二期追加：新增/编辑/删除任务定义（cron、参数、重试、启停），变更即时生效无需重启 Worker。

**Tab 3｜执行历史**

- 沿用现有 `jobLog` 页面能力，补三件事：`分组`、`执行器` 两个筛选条件；耗时列排序；按任务跳转（`jobName` 点击回填筛选）。
- 操作：批量删除、清空、导出（导出走通用 Excel 能力，可放到二期）。
- 空态与错误态沿用 `sys_oper_log` 页面规范。

**Tab 4｜实例**

| 列 | 说明 |
| --- | --- |
| 实例 ID | `Scheduling:InstanceId` |
| 角色 | Worker（执行）/ Api（管理） |
| 心跳时间 | Redis 心跳键 TTL 换算 |
| 状态 | 在线（心跳未过期）/ 已失联 |
| 说明 | 部署区域/备注（可选，二期） |

- 空态：“当前未启用 Redis 实例注册表（`Scheduling:InstanceRegistry=Single`），仅显示本机”。

### 3.3 AI 助手 PRD

**入口与状态**

- 菜单入口 + 顶栏快捷入口（可选，二期）。
- 页面打开先请求 `/ai/config`：
  - `enabled=false` → 居中空态：“AI 能力未启用”，附管理员配置指引（模型地址、ApiKey 位置），不展示输入框。
  - `enabled=true` → 展示模型名、可用工具列表（`get_current_user`、`get_server_time`）等运行时信息。

**对话区**

- 输入框：多行、`Enter` 发送 / `Shift+Enter` 换行、发送中禁用。
- 消息区：用户/助手气泡；助手消息流式追加；Markdown 渲染（代码块带复制）；滚动跟随（用户上滚后暂停自动跟随）。
- 操作：停止生成（AbortController 中断流）、重新生成、清空当前会话（调 `DELETE /ai/session/{id}`）。
- 会话：一期单会话（`sessionId` 首次响应返回并保存在组件内）；刷新页面即新会话（服务端 TTL 到期自然回收）。

**错误与限流**

| 场景 | 表现 |
| --- | --- |
| 429（30 次/分钟） | 提示“请求过于频繁，请稍后重试”，保留已输入内容 |
| 模型未配置 / 上游超时 | 展示后端 `message`，提供“重试”按钮 |
| 流中断 | 保留已生成内容 + “连接中断，可重试” |
| 登录失效 | 走全局 401 处理，不单独提示 |

**权限**

- 页面与端点统一 `ai:chat:use`；超管由 `IsSuperAdmin` 放行。
- 一期不做：多模型切换、密钥管理、Agent 编排、会话历史列表。

### 3.4 验收标准（产品口径）

1. 任一菜单点击不再出现 iframe 连接失败；浏览器控制台无 404/ERR_CONNECTION_REFUSED。
2. 调度中心首屏在 1s 内给出四个指标卡；任务列表可完成“触发 → 在历史中看到记录”的闭环。
3. 暂停/恢复后，任务状态与下次触发时间在 5s 内刷新（或手动刷新后一致）。
4. AI 助手在 `Ai:Enabled=true` 时能流式输出，首字延迟 < 3s，停止生成后不再追加内容。
5. 全部新增页面支持 1280×720 及以上；空态、加载态、错误态三态齐全。

---

## 四、架构设计

### 4.1 总体结构

```
┌──────────────────────── frontend/admin（Vben 5） ────────────────────────┐
│ views/monitor/scheduler（四 Tab）        views/ai/assistant（对话）        │
│ api/monitor/job · api/monitor/joblog     api/ai/chat                      │
│ utils/sse/post-stream（fetch + 流解析，复用 parseSseFrames）              │
└───────────────┬──────────────────────────────────┬───────────────────────┘
                │ REST                              │ POST + text/event-stream
┌───────────────▼──────────────────────────────────▼───────────────────────┐
│ RuoYi.Api（ManageOnly=true）                                              │
│ Controllers/Monitor/{JobController,JobLogController}  Controllers/Ai/...  │
│ Application：GetJobOverviewQuery / GetJobInstanceQuery / PauseJobCommand  │
│              （二期）JobDefinition 命令组                                   │
│ SharedKernel：RequirePermission / Options / CacheCatalog                  │
└───────────────┬──────────────────────────────────┬───────────────────────┘
                │ IJobScheduler / IInstanceRegistry │ ICacheStore / IAiChatStreamClient
┌───────────────▼──────────────┐   ┌───────────────▼───────────────────────┐
│ Quartz AdoJobStore（共享 DB） │   │ Redis：ai:session:*、scheduling:*      │
│ RuoYi.JobWorker（执行）       │   │ MAF / OpenAI 兼容 Provider             │
└──────────────────────────────┘   └───────────────────────────────────────┘
```

### 4.2 关键决策

**D1｜调度管理面必须与执行面共享 JobStore（P0 前置）**

- 现状 `UseAdoStore=false`：Api 与 Worker 各自 `RAMJobStore`，`GET /monitor/job/list` 的 `scheduled` 字段与 `pause/resume` 只作用于 Api 自己的调度器，无法反映 Worker 的真实计划。
- 决策：管理面能力以 `Scheduling:UseAdoStore=true`（QRTZ_* 表，四方言脚本已在 `db/quartz/`）+ `EnableClustering=true` 为准。Api 与 JobWorker 指向同一数据库，Api 继续 `ManageOnly=true`（不建触发器、不执行）。
- 降级：检测到非 AdoStore 时，`/monitor/job/list` 返回 `manageable=false`，前端隐藏/置灰暂停恢复按钮，只保留“触发一次”（触发仍可通过消息/直接调度生效，需在实现时确认路径）与观测能力。**不允许在内存模式下展示“已暂停/运行中”这类不真实状态。**

**D2｜一期不引入 `sys_job` 表，二期再上任务定义 CRUD**

| | 方案 A（一期） | 方案 B（二期） |
| --- | --- | --- |
| 任务目录 | 代码内 `[JobExecutor]` 注册表（唯一事实来源） | `sys_job` 表（DB 为准） |
| 触发计划 | 配置 `Scheduling:Jobs` → 启动写入 JobStore | DB 行 → 启动/变更时同步到 JobStore |
| 管理能力 | 观测 + 运行态操作 | 增删改 + 启停 + 立即生效 |
| 工作量 | 3–4 人天 | 另加 8–10 人天 |
| 风险 | 新增任务仍需发版/改配置 | 需处理 DB 与 Quartz 双写一致性、多实例并发修改 |

选择：一期 A，先把“看得清”做扎实；二期 B 作为 SnailJob 控制台能力的正式替代，需单独立项评审（表结构、审计、权限、灰度）。

**D3｜AI 会话保持 Redis，不做数据库表（一期）**

- 会话现状已可用（`AIAgent.SerializeSessionAsync` → `ai:session:{id}`，TTL 120 分钟）。
- 一期只补两件事：把 `ai:session` 登记进 `CacheCatalog`（运维可见/可清）；新增删除会话端点。
- 二期若要“历史会话列表/跨设备续聊”，再评估 `sys_ai_session` / `sys_ai_message`（涉及数据留存与脱敏合规）。

**D4｜AI 端点权限从“仅登录”收敛到 `ai:chat:use`**

- 现基线为 `<authenticated>`；若收紧，需同步 `permissions.baseline.json` 并评估已有前端调用方。
- 决策：一期收紧（可控成本），并在菜单上授予默认角色；超管放行。

### 4.3 后端接口设计

#### 4.3.1 调度（现有端点只增不改，新增端点独立路由）

| 方法 | 路由 | 权限码 | 说明 |
| --- | --- | --- | --- |
| GET | `/monitor/job/list` | `monitor:job:list` | **扩展字段**：`triggerType`、`cron`、`intervalSeconds`、`nextFireTime`、`paused`、`manageable` |
| POST | `/monitor/job/trigger` | `monitor:job:trigger` | 不变 |
| POST | `/monitor/job/pause` | `monitor:job:pause` | 不变（按 group） |
| POST | `/monitor/job/resume` | `monitor:job:resume` | 不变（按 group） |
| POST | `/monitor/job/pause/{name}` | `monitor:job:pause` | 新增：单任务暂停（AdoStore 模式） |
| POST | `/monitor/job/resume/{name}` | `monitor:job:resume` | 新增：单任务恢复 |
| GET | `/monitor/job/instances` | `monitor:job:list` | 新增：在线实例列表 |
| GET | `/monitor/job/overview` | `monitor:job:list` | 新增：`?hours=1\|24\|168`，返回指标卡与 Top 榜 |

DTO 草案：

```csharp
public sealed record JobInfoVo(
    string Name, string Group, string Executor, string? Description,
    int MaxRetryTimes, int RetryInterval, bool Scheduled,
    // 新增
    string TriggerType,      // cron | interval | manual
    string? Cron,
    int? IntervalSeconds,
    DateTimeOffset? NextFireTime,
    bool Paused,
    bool Manageable);

public sealed record JobInstanceVo(
    string InstanceId, string Role, DateTimeOffset? LastHeartbeat, bool Online, int LeaseSeconds);

public sealed record JobOverviewVo(
    int Executions, int Success, int Failed, double SuccessRate,
    long AverageCostMs,
    IReadOnlyList<JobFailureTopVo> FailureTop,
    IReadOnlyList<JobUpcomingVo> Upcoming);
```

#### 4.3.2 执行历史

| 方法 | 路由 | 权限码 | 变更 |
| --- | --- | --- | --- |
| GET | `/monitor/jobLog/list` | `monitor:jobLog:list` | 查询 DTO 增加 `jobGroup`、`executorName` |
| DELETE | `/monitor/jobLog/{ids}` | `monitor:jobLog:remove` | 不变 |
| DELETE | `/monitor/jobLog/clean` | `monitor:jobLog:remove` | 不变 |

#### 4.3.3 AI

命名约定：原 `/snail-ai` 前缀是 Java 侧车（snail-ai-server）的遗留标识，.NET 栈内不再有对应服务，统一改为与权限码、前端目录一致的 **`/ai`** 前缀；控制器随路由重命名为 `AiChatController`。

| 方法 | 路由 | 权限码 | 变更 |
| --- | --- | --- | --- |
| GET | `/ai/config` | `ai:chat:use` | 由 `/snail-ai/config` 迁移；扩展：`maxMessages`、`sessionTtlMinutes`、`tools[]`、`multiAgent` |
| POST | `/ai/chat` | `ai:chat:use` | 由 `/snail-ai/chat` 迁移；权限收紧（原 `<authenticated>`） |
| POST | `/ai/chat/stream` | `ai:chat:use` | 同上；SSE 帧序不变 |
| DELETE | `/ai/session/{sessionId}` | `ai:chat:use` | 新增：删除 Redis 会话 |
| — | ~~`/snail-ai/user/register`~~ | — | **不实现**，前端删除调用 |

**迁移与兼容**

1. 过渡期在 `AiChatController` 上同时声明 `[Route("ai")]` 与 `[Route("snail-ai")]`（旧路由标记 `Obsolete`，仅保留一个发布周期），前端一次性切到 `/ai/*`。
2. 过渡结束后删除旧路由。无论是否保留旧路由，`Baselines/openapi.baseline.json` 与 `permissions.baseline.json` 都会因端点新增/改名而变化，必须用 `RUYOI_CONTRACT_UPDATE=1 dotnet test tests/RuoYi.ContractTests` 重写基线，并把 diff 作为评审材料。
3. 若存在站外/第三方对 `/snail-ai/*` 的调用，过渡期内保持旧路由可用并单独通知下线时间。

### 4.4 分层落位

| 层 | 调度 | AI |
| --- | --- | --- |
| Domain | `SysJobLog`（已有）；二期 `SysJob` | 无（会话不落库） |
| Application | `GetJobOverviewQuery`、`GetJobInstanceQuery`、`PauseJobCommand`/`ResumeJobCommand`（按 name）、二期 `CreateJobCommand/UpdateJobCommand/DeleteJobCommand` | `GetAiConfigQuery`、`DeleteAiSessionCommand` |
| Infrastructure | `IJobScheduler` 扩展（`GetJobDetailAsync`、`PauseJobAsync(name)`、`ResumeJobAsync(name)`）；执行历史聚合查询（FreeSql）；`IInstanceRegistry.GetActiveInstancesAsync` 已在，补 DTO 映射 | `MafAiChatClient` 增加 `ClearSessionAsync`；`CacheCatalog` 登记 `ai:session` |
| Api | `JobController` / `JobLogController` 薄层转发 Mediator；权限特性 | `AiChatController`（路由 `/ai`，取代原 `SnailAiController`） |

> 现有 `JobController` 直接注入 `IJobScheduler`/`IJobExecutorRegistry`（无 Mediator），新增只读查询建议统一走 Mediator 查询，避免继续长出“控制器里的业务逻辑”。

### 4.5 数据模型变更

**一期（无新表）**

- `sys_job_log` 增补索引（FreeSql 显式映射声明）：
  - `idx_sys_job_log_group_time (job_group, start_time)`
  - `idx_sys_job_log_executor_time (executor_name, start_time)`
- 说明：`UseAutoSyncStructure(true)` 会按显式映射同步索引，但**生产库需先评估锁表时间**，建议随发布窗口执行。

**二期（`sys_job`，评审后立项）**

| 列 | 类型 | 说明 |
| --- | --- | --- |
| job_id | bigint PK | 雪花 |
| job_name | varchar(64) | 唯一（group + name） |
| job_group | varchar(64) | 分组 |
| executor_name | varchar(128) | 对应 `[JobExecutor]` |
| trigger_type | char(1) | cron / interval |
| cron | varchar(64) | |
| interval_seconds | int | |
| job_params | varchar(2000) | JSON |
| max_retry_times / retry_interval | int | |
| status | char(1) | 0 运行 / 1 暂停 |
| misfire_policy | char(1) | |
| remark | varchar(500) | |
| create_by / create_time / update_by / update_time | 通用审计列 | |

### 4.6 配置与校验

| 键 | 变更 | 说明 |
| --- | --- | --- |
| `Scheduling:UseAdoStore` | 生产/集群置 `true` | 调度中心可管理前提（D1） |
| `Scheduling:AdoProvider/ConnectionString` | 部署时提供 | 与 Api 共用同一库 |
| `Ai:Enabled` | 由部署决定 | 前端据此显示引导态 |
| `Scheduling:OverviewWindowHours`（可选） | 新增 | 概览默认窗口；新增键必须同步 `config.manifest.json` |
| `Ai:ApiKey` / `Ai:BaseUrl` | 校验增强 | 建议在 `ConfigConsistencyValidator` 增加：`Ai:Enabled=true` 且 `ApiKey` 为空 → **Warning**（不阻断启动，保持与现有“懒失败”策略一致） |

### 4.7 权限矩阵

| 权限码 | 类型 | 说明 |
| --- | --- | --- |
| `monitor:job:list` | 菜单+按钮 | 调度中心查看 |
| `monitor:job:trigger` | 按钮 | 触发一次 |
| `monitor:job:pause` | 按钮 | 暂停（分组/单任务） |
| `monitor:job:resume` | 按钮 | 恢复 |
| `monitor:jobLog:list` | 按钮 | 执行历史查看 |
| `monitor:jobLog:remove` | 按钮 | 删除/清空 |
| `ai:chat:use` | 菜单+按钮 | AI 助手使用（新增） |
| `monitor:snailjob:list` | 废弃 | 随菜单删除一并移除 |
| `monitor:snailai:list` | 废弃 | 同上 |

### 4.8 菜单与种子迁移

- `InstallSeedData`：
  - 删除 1761400000000000120「任务调度中心」、1761400000000000121「AI控制台」两条菜单及其按钮。
  - 现有 `SchedulerMenu=1761400000000018000`（任务调度）改名为「调度中心」，`Path=scheduler`、`Component=monitor/scheduler/index`、`Perms=monitor:job:list`；`JobLogMenu=1761400000000018010`（调度日志）下线（并入 Tab）。
  - 新增「AI 助手」菜单（建议二级目录或系统工具下，ID 走核心菜单段 `176140000000000xxxx` 的空位），`Perms=ai:chat:use`；按钮权限按需增补。
- 已安装库迁移：
  - `Seeds:AutoSync=true` 会补新菜单；`DisableOrphanedMenus=true` 会把被删除/改名后不再声明的菜单置 `status=1`（数据保留）。
  - 角色授权：新权限码需要管理员在「角色管理」重新勾选，或由 `sys_role_menu` 的既有授权自动继承（同一菜单 ID 改名时权限不变，可无缝）。
  - 建议发布说明中列出“需要重新授权 `ai:chat:use`”的提示。

### 4.9 前端架构

| 项 | 设计 |
| --- | --- |
| 页面 | `views/monitor/scheduler/index.vue`（Tab 容器）+ `components/{OverviewPanel, TaskTable, JobLogTable, InstanceTable}.vue` |
| 复用 | `JobLogTable` 直接复用现有 `monitor/jobLog` 的列定义与查询逻辑，避免双份维护 |
| API | `api/monitor/job/index.ts` 增加 `jobOverview`、`jobInstances`、`pauseJob(name)`、`resumeJob(name)`；`api/monitor/joblog` 查询参数补 `jobGroup`/`executorName` |
| AI | 新增 `api/ai/chat/index.ts`（`getAiConfig`、`chatStream`、`deleteSession`），删除 `api/agent` |
| 流式 | 新增 `utils/sse/post-stream.ts`：`fetch(url, {method:'POST', headers, body, signal})` + `ReadableStream` + `TextDecoder`，按 `\n\n` 切帧，复用 `parseSseFrames` 的事件提取；`AbortController` 支持“停止生成” |
| 状态 | `composables/use-ai-chat.ts`：`messages`、`streaming`、`sessionId`、`error`、`send()`、`stop()`、`clear()` |
| 权限 | 现有 `v-access:code` 指令控制按钮；页面路由由后端菜单驱动 |
| 三态 | 统一使用 `Page` 组件 + 骨架屏 + Empty；错误统一走 `message.error` |

### 4.10 契约与门禁影响

| 门禁 | 影响 | 处置 |
| --- | --- | --- |
| `OpenApiContractTests` | 新增端点允许；**修改 `/monitor/job/list` 响应的 DTO 字段会被判定为变更** | 需先确认基线比对粒度：若字段级比对，需更新基线并评审 |
| `PermissionCatalogTests` | 新增/改名端点与权限码 | `RUOYI_CONTRACT_UPDATE=1 dotnet test tests/RuoYi.ContractTests` 更新基线，审查 diff 后提交 |
| `ConfigManifestArchitectureTests` | 新增配置键 | 同步 `backend/config.manifest.json` |
| `SeedDataArchitectureTests` | 禁止 SQL 种子 | 只改 `InstallSeedData` |
| `LayeringTests` / `AuthorizationArchitectureTests` | 新增 Controller 依赖 | 保持 Api → Application → Domain 单向 |
| `SchedulingConfigArchitectureTests` | `Scheduling:Jobs` 必须指向真实执行器 | 二期 DB 驱动时需扩展该校验口径（DB 行也要校验执行器存在） |

---

## 五、实施计划

| 阶段 | 内容 | 交付物 | 预估 | 依赖 |
| --- | --- | --- | --- | --- |
| P0 清理 | 删 `views/monitor/snailjob`、`views/monitor/snailai`、`views/ai/chat`、`api/agent`、`SvgSnailJobIcon`；删菜单 120/121 与 `monitor:snail*` 权限 | 死链清零 | 0.5 人天 | 无 |
| P1 调度一期 | `Scheduling` 统一 AdoStore（含部署说明）；新增 `/monitor/job/instances`、`/overview`、单任务暂停恢复；`/monitor/job/list` 扩字段；日志补筛选与索引；前端「调度中心」四 Tab | 可观测 + 可操作运行态 | 4 人天 | P0、AdoStore 表就绪 |
| P2 AI 一期 | 路由 `/snail-ai/*` → `/ai/*`（过渡期双路由）、`/ai/config` 扩字段、`DELETE /ai/session/{id}`、权限收紧 `ai:chat:use`；前端「AI 助手」对话页 + 流式 + 停止生成 + 清空会话；`ai:session` 登记 `CacheCatalog` | 原生 AI 对话 | 4.5 人天 | P0 |
| P3 调度二期 | `sys_job` 表 + CRUD + 启动/变更同步 JobStore + 审计；前端任务表单 | 替代 SnailJob 任务管理 | 9 人天 | P1 验收、表结构评审 |
| P4 AI 二期（可选） | 会话持久化（`sys_ai_session`/`sys_ai_message`）、历史会话列表、多模型选择 | 会话可追溯 | 5 人天 | P2、合规评审 |

排期建议：P0 + P1 + P2 合并为一个迭代（约 2 周，1 后端 + 1 前端 + 0.5 测试），P3 单独迭代。

---

## 六、测试与验收

### 6.1 自动化

| 层级 | 用例 |
| --- | --- |
| UnitTests | 概览聚合计算（成功率、分位耗时、Top N）；实例注册表在线/失联判定；`nextFireTime` 解析；会话删除命令 |
| IntegrationTests | `JobController` 新端点权限与返回结构；`JobLogController` 新筛选；`AiChatController` 权限收紧与 429；`/ai` 与过渡期 `/snail-ai` 双路由等价性；流式端点帧序（message→done） |
| ContractTests | 基线更新后全绿；新增端点存在性断言 |
| ArchTests | 分层、配置清单、匿名端点不带权限特性 |
| 前端 | `pnpm lint` + `typecheck` + `test:unit`；`post-stream` 解析器单测（多帧/半帧/异常中断） |

### 6.2 手工冒烟

1. 停用 AdoStore 启动 → 调度中心显示“仅观察”，暂停按钮置灰。
2. 启用 AdoStore（Api + Worker 同库）→ 触发任务 → 状态与下次触发时间正确 → 暂停后不再按计划执行 → 恢复后按计划执行。
3. 执行历史按分组/执行器筛选命中；删除与清空生效。
4. 实例页在 Worker 停止 90s 后变为“已失联”。
5. AI 未启用 → 引导态；启用 → 流式输出、停止生成、清空会话后上下文丢失。
6. 连续请求触发 429，页面给出限流提示且输入不丢。

---

## 七、风险与对策

| 风险 | 影响 | 对策 |
| --- | --- | --- |
| AdoStore 与内存模式行为不一致，管理面给出错误事实 | 运维误判 | D1 的 `manageable` 字段 + 前端置灰；启动日志打印当前调度模式 |
| 生产库加索引锁表 | 发布期抖动 | 低峰期执行；先在大表副本评估；必要时 Online DDL |
| 契约基线变更引发评审成本 | 交付节奏 | P1/P2 各提交一次基线 diff，附变更说明 |
| AI 端点改名（`/snail-ai` → `/ai`）使 OpenAPI 基线出现“缺失端点”判定 | 门禁红、误判回退 | 过渡期双路由 + 基线一次性重写并评审；删除旧路由安排在下一个发布周期 |
| 站外系统直接调用旧 AI 路由 | 升级即中断 | 过渡期保留旧路由并公告下线时间；监控旧路由调用量 |
| 权限收紧导致既有用户突然不可用 | 用户体验 | 发布说明 + 默认角色授权；超管不受影响 |
| 二期 DB 与 Quartz 双写不一致 | 任务丢失/重复 | 以 DB 为唯一事实来源，JobStore 只做投影；启动全量对账 + 变更事务后重建触发器 |
| SSE 经 YARP/Nginx 被缓冲 | 流式看起来“一次性吐出” | 网关关闭响应缓冲、超时 > `Ai:TimeoutSeconds`；契约测试覆盖分帧 |
| AI 会话只在 Redis，重启即丢 | 长对话中断 | 一期在 UI 明确“会话最长保留 120 分钟”；二期再评估持久化 |

---

## 八、回滚与兼容

- 前端：删除 iframe 页面为纯删减，回滚只需还原菜单种子与页面文件。
- 后端：新增端点独立路由，不修改现有请求/响应结构（除 `/monitor/job/list` 只增字段）；回滚 API 不影响 Worker。
- 配置：`UseAdoStore` 回退到 `false` 时管理面自动降级为只读，功能不中断。
- 菜单：孤儿菜单策略只 `status=1`，不物理删除，重新声明即可恢复。

---

## 附录 A｜现状证据索引

| 主题 | 位置 |
| --- | --- |
| iframe 页面 | `frontend/admin/src/views/monitor/snailjob/index.vue:3`、`monitor/snailai/index.vue:3` |
| 无效 AI 入口 | `frontend/admin/src/views/ai/chat/index.vue:16-20`、`src/api/agent/index.ts:5-7` |
| 调度端点 | `backend/src/RuoYi.Api/Controllers/Monitor/JobController.cs`、`JobLogController.cs` |
| 调度 DTO | `backend/src/RuoYi.Api.Contracts/Dtos/Monitor/JobManagementDtos.cs` |
| 调度选项 | `backend/src/RuoYi.SharedKernel/Options/SchedulingOptions.cs` |
| 启动注册 | `backend/src/RuoYi.Infrastructure/Scheduling/JobSchedulerBootstrap.cs` |
| 实例注册表 | `backend/src/RuoYi.Infrastructure/Scheduling/Semantics/RedisInstanceRegistry.cs`（键 `scheduling:instances`、`scheduling:instance:{id}`） |
| 执行日志表 | `backend/src/RuoYi.Domain/System/SysLogEntity.cs`（`SysJobLog`）、`Persistence/EntityMappings/EntityMappings.System.cs` |
| AI 端点（现状） | `backend/src/RuoYi.Api/Controllers/Ai/SnailAiController.cs`（计划重命名为 `AiChatController`，路由 `/ai`） |
| AI 客户端 | `backend/src/RuoYi.Infrastructure/Ai/MafAiChatClient.cs`、`OpenAiChatClientProvider.cs` |
| AI 选项 | `backend/src/RuoYi.SharedKernel/Options/AiOptions.cs` |
| 菜单种子 | `backend/src/RuoYi.Infrastructure/Install/InstallSeedData.cs:162-166`、按钮段 `:257-263` |
| 契约基线 | `backend/tests/RuoYi.ContractTests/Baselines/{openapi,permissions}.baseline.json` |
| 前端 SSE 工具 | `frontend/admin/src/utils/sse/{parse,connection}.ts` |

## 附录 B｜非目标（本方案明确不做）

- 不复刻 SnailJob 的动态分片可视化编排、任务依赖 DAG、告警通知、执行器在线发布等企业版能力。
- 不做 AI 模型/密钥管理界面（走配置与部署注入）。
- 不做多智能体可视化编排（后端 `UseMultiAgent` 已支持，前端一期不暴露）。
- 不引入新数据库表来承载调度日志（沿用 `sys_job_log`）。
