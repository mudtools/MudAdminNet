# 工作流模块缺陷修复与代码整理方案（workflow-module-remediation-plan）

- 版本：v4.0（2026-11-25 验收复核 + S3 全部落地；S0–S2b 的结论逐条复核后修正了 4 处漏修/失真）
- 状态：**S0 / S1 / S2a / S2b / S3 已全部实施并验收**：缺陷收口、端口解耦、引擎解构（3,644 → **201** 行，**-94.5%**，纯门面且已由门禁锁死）、查询处理器/仓储/触发器/规则器拆分（白名单只剩表达式内核），单文件门槛降到 **600** 行，模块自身 **0 warning**，全部门禁绿（§7 列出全部改动）
- 适用范围：`backend/modules/MudAdmin.Modules.Workflow`（含 `tests/MudAdmin.Modules.Workflow.Tests`）；宿主接线面 `hosts/MudAdmin.Api`、`workers/MudAdmin.JobWorker`、`tests/MudAdmin.ArchTests`
- 上位约定：`backend/AGENTS.md`（分层 / CQRS / 事务 / 门禁）、`docs/module-refactor-plan.md`（模块范式）、`docs/workflow-system-completion-plan.md`（能力事实基准）
- 外部契约面：**路由、DTO 字段、权限码、菜单种子语义均未变更**（`ContractTests` 102 条全绿；前端 `views/workflow` 未改一行）
- 复核口径：以方法名而非行号定位（拆分后行号持续漂移）；缺陷状态以"代码 + 用例"双证据为准

---

## 0. 评审结论（v2.0 的核心）

v1.0 的**方向正确**（不拆程序集、先收口缺陷、再解耦与解构），但存在 3 类问题：**基线口径错误**、**2 条方案不可编译/与门禁冲突**、**1 条缺陷判断错误**。本版逐条修正，并把其中可独立验证的部分直接落地。

### 0.1 四视角结论

| 视角 | 结论 |
| --- | --- |
| 产品经理 | 缺陷真实存在且集中在一个类里；方案必要（引擎类承担 20 个公共入口 + 60 余私有方法，任一动作修复需在 14 条关闭路径上同步验证）。但 v1.0 把"示例业务外迁"和"目录子域化"当成必做项，**收益与成本不匹配**，本版降级并给出触发条件。范围裁剪后仍需 2~3 人日完成剩余解构。 |
| 系统架构师 | 前端零改动、后端零契约变更的判断成立；但 §4.1 的目录/命名空间方案会**击穿控制器门禁**（静默假绿），§4.6 的 `IWorkflowStarter` 签名**无法编译**（Contracts 不能引用模块 DTO），且跨模块端口若不同进程实现会**破坏 `ITransactionalCommand` 语义**。三条均已在 §3 修正或否决。 |
| 高级程序员 | 存在 1 处真实重复实现（引擎私有 `ToUserId` 与 `WorkflowVariables.ToUserId`），已删除；§4.3 提议的 5 个规则器组件中有 2 个与既有 `WorkflowFormFieldPermissionConfig` / `WorkflowFormBillCodes` 职责重叠，拆分必须复用既有类型。 |
| 测试 | v1.0 的验收判据"61 个测试文件零改动"不成立（至少 1 处用位置参数直接构造引擎，构造依赖变化必然改动）。本版改为"**断言零改动，装配可改**"，并补了门禁自检与缺陷回归用例（§5.2，v4.0 累计 11 条）。 |

### 0.2 采纳 / 修正 / 否决一览

| v1.0 内容 | 处置 | 理由 |
| --- | --- | --- |
| 不拆 csproj、不拆平级模块 | **采纳** | 无第三方复用诉求；拆出的子程序集不进门禁枚举（`DependencyTests.cs:34-64` 按目录名当 dll 名）→ 假绿 |
| A 类缺陷 WF-BUG-01~05 | **采纳并全部修复** | 逐条复现属实（§2.1） |
| WF-BUG-01「改用 Activity 起始时间戳」 | **修正** | 实例创建与结束不在同一 `Activity`（跨请求、跨事务），无法取到创建时刻；改为"调用方注入时钟 + 丢弃样本计数" |
| WF-BUG-02「去掉时间初始化器」 | **采纳并补前置** | 只去掉初始化器会落 `0001-01-01`：`AuditAop` 仅对 **可空** 审计列生效（`FreeSqlConfigurator.cs:157`），而 `FlowTriggerRecord`/`FlowTriggerDelivery` 继承 `EntityBase`（无审计列）。必须同时补仓储不变量 |
| WF-DEBT-09「`partial` 是历史遗留，S2 收尾删除」 | **否决** | `partial` 由嵌套 `Log` 的 `[LoggerMessage]` 源生成强制补分部声明；实测去掉即 `CS0260`。该条为误判 |
| §4.1 目录 + 命名空间子域化 | **否决**（降级为命名约定） | ①`^MudAdmin\.Modules\.[^.]+\.Controllers`（`DependencyTests.cs:494`）要求控制器命名空间恰好 2 段，随子域下移会**漏检**；②v1.0 同时声称"命名空间扁平 …<子域>"与"门禁无需修改"，二者不可兼得；③210 文件机械搬迁对已确证问题零贡献 |
| §4.2 引擎 13 协作者解构 | **采纳，改顺序** | 先抽"叶子协作者"（无共享可变状态），再抽"推进核心"；v1.0 的"第一刀切 1015-2306 五段"是**最纠缠**的区域，作为第一刀风险最高 |
| §4.3 规则器 5 组件 | **采纳，改边界** | 必须复用 `WorkflowFormFieldPermissionConfig` / `WorkflowFormBillCodes` / `WorkflowFormAttachmentGuard`，不得新建同名第二套 |
| §4.4 `IWorkflowInstanceFacade` | **采纳并已落地** | 表单 ⇄ 引擎双向依赖已解除（唯一硬阻塞） |
| §4.6 `IWorkflowStarter` + TestLeave 外迁 | **暂缓**（P3） | 见 §3.3：签名不可编译、跨模块事务语义、种子父子菜单跨模块、模块裁剪后注入失败；且当前**没有任何跨模块消费方** |
| §4.7 3 条内部门禁 | **采纳 2 条，改写 1 条** | 文件规模棘轮 + 表单侧零引擎注入已落地；"子域依赖方向"因不分子域命名空间而改为"类型级耦合门禁" |
| §5.4 S4 物理拆分触发条件 | **采纳** | 条件客观可测，保留 |

---

## 1. 基线复测（口径修正）

v1.0 的度量用 `Measure-Object -Line`，该 cmdlet **跳过空白行**，导致"行数"系统性偏低（如引擎报 3,306，实际 3,644），并与"文件规模门禁"的口径不一致。本版统一为**物理总行数**（`(Get-Content file).Count`），门禁也用同一口径。

| 指标 | v1.0 记载 | 复测（改造前） | 现状（S3 后） | 复现命令 |
| --- | --- | --- | --- | --- |
| 模块源文件 | 206 | **206** | **259**（+53：协作者/端口/查询处理器/仓储分块） | `Get-ChildItem modules\MudAdmin.Modules.Workflow -Recurse -Filter *.cs`（排除 bin/obj） |
| 模块总行数 | 31,542 | **35,925** | **37,198**（净增 1,273：全部分块注释、门面委派与跨文件头部，业务逻辑未增） | 逐文件 `.Length` 求和 |
| > 400 行文件 | 15 | **16** | 17 | 同上 |
| > 600 行文件 | — | — | **1**（`Domain/WorkflowCondition.cs` 1,033，白名单内核） | 同上 |
| 控制器 / 端点 | 16 / 153 | **16 / 153**（准确） | 16 / 153 | `[Http*]` 计数 |
| 模块测试 | 61 文件 / 14,077 行 | **61 / 16,193** | **62 / 16,559**；**728 条用例**全绿 | 同上 |
| 前端 views/workflow | 180 文件 / 35,973 行 | **192 / 40,548** | 未变 | — |
| 前端 api/workflow | 28 文件 / 2,405 行 | **28 / 2,691** | 未变 | — |

耦合事实复核（全部为源码计数，非估算）：

| 事实 | v1.0 记载 | 实测 |
| --- | --- | --- |
| 注入具体 `WorkflowEngine` 的位置 | 6 处（含 `MudAdminGlobalListener`） | **27 处 / 5 个文件**（`FlowEngineCommands` 18、`FlowEventCommands` 4、`FlowFormCommands` 2、`TestLeaveCommands` 2、`WorkflowTriggerDispatcher` 1）；`MudAdminGlobalListener` **不注入**引擎（v1.0 误记） |
| `WorkflowEngine` 私有方法被多处复用 | `Notify*`/`CloseTasks` 重复 | `NotifyBusinessStatusAsync` 被调 **20 次**、`CloseTasksAsync` 被调 **14 次** —— 佐证"改一处要在 14 条路径验证" |
| 共享内核引用面 | FlowNode 38 / FlowDefinition 31 / WorkflowFormBinding 19 | **38 / 31 / 19**（准确） |
| `ServiceException` 使用点 | 178 | **178**（准确） |
| `[OperLog]` | 166 | **166**（准确）；`[RequirePermission]` 145 |
| `OrderByMapper` / 分页 | 12 处 / 52 处分页 | `OrderByMapper` **15 处**；`.Page(` **16 处**、`PageRequest` **44 处**（v1.0 的 52 口径不可复现） |

---

## 2. 缺陷台账（逐条复核结果）

级别定义沿用 v1.0：P0 错误状态/不可定位故障、P1 一致性/可测性、P2 结构性债务、P3 文档与整洁性。**状态**列：`已修` / `待修` / `否决` / `风险面`。

### 2.1 A 类：已确证缺陷

| 编号 | 级别 | 复核 | 证据（改造前位置） | 处置 | 状态 |
| --- | --- | --- | --- | --- | --- |
| WF-BUG-01 | P1 | **成立**，"改用 Activity 时间戳"不可行 | `Application/Observability/WorkflowTelemetry.cs` 原 `RecordInstanceFinished` 内 `DateTime.UtcNow - createdAt` | 签名改为 `RecordInstanceFinished(status, createdAt, nowUtc)`，4 个调用点传入 `timeProvider.GetUtcNow()`；新增 `workflow.instance.duration.dropped` 计数，负样本不再静默丢弃；抽出 `TryComputeElapsedMilliseconds` 供单测固定时钟 | 已修 |
| WF-BUG-02 | P1 | **成立**，且必须同步补写前不变量 | `Domain/WorkflowTrigger.cs` 的 `FlowTriggerRecord` / `FlowTriggerDelivery`（v1.0 把后者误记为前者）各有 `CreateTime/UpdateTime = DateTime.UtcNow` | 去掉初始化器（领域不取当前时间）；`WorkflowIntegrationRepository.TryAddRecordAsync/TryAddDeliveryAsync` 增加 `EnsureTimestamps` 守卫（缺失即 `DomainException`），避免落到 `0001-01-01`。两个创建点（`WorkflowTriggerDispatcher`）本就显式写时间，行为不变 | 已修 |
| WF-BUG-03 | P1 | **成立** | `ReadModels/FlowDefinitionQueryHandlers.cs` 原 `catch (DomainException) { result[key] = None; }` | 新增 `WorkflowFormBinding.TryResolveForStart(nodes, skips, out binding, out reason)`；读模型降级时记 `[LoggerMessage]`（含 `DefinitionId` 与原因）并累加 `workflow.definition.binding_fallback` | 已修 |
| WF-BUG-04 | P1 | **成立，且比 v1.0 描述更严重** | `ServiceException` 默认 `Code = 500`（`SharedKernel/Exceptions/ServiceException.cs:9`），`GlobalExceptionHandler` 原样回该码 → "表单未发布""权限不足"全部返回 500；`DomainException` 走 601（`GlobalExceptionHandler.cs:25`） | 判据固化：**用户可纠正的状态/引用拒绝 → `DomainException`(601)；无权限 → `NotPermissionException`(403)；系统内部无法完成 → `ServiceException`**。已改：`WorkflowFormStartService` 的"表单未发布"、引擎 4 处"权限不足"、`WorkflowTaskMutationService.EnsureAssigneeAsync`。**S3 验收补充**：办理入口 `CompletionLoadStep`、前置守卫 `WorkflowTaskAccessGuard`、`TakeBackAsync`"只有原办理人"、`FlowDelegateAccess`"无权为其他用户新增"仍返回 500，已统一 403；发起读侧 `GetStartableDefinitionFormQueryHandler` 的 4 处前置校验改 601（对应用例 `T17/T17b` 与既有越权用例） | 已修 |
| WF-BUG-05 | P3 | **成立** | `WorkflowEventTriggers.ComputeFollowingTrigger` 注释写"未实现重复"（实现已支持 FIXED）；`WorkflowRetentionCleanJob` 注释写死"90 天/30 天" | 注释改写：明确 FIXED 重复已实现、保留期取自 `WorkflowIntegrationOptions.TriggerRecordRetentionDays/EventWaitRetentionDays` | 已修 |
| WF-BUG-06 | P3 | **成立（复核确认全库 15 处）** | `currentUser.UserId ?? throw new ServiceException("当前用户未登录")` → 返回 **500** 而非 401（`FlowDelegateCommands` 4、`WorkflowInstanceLifecycleService` 4、`WorkflowTaskMutationService` 2、`CompletionLoadStep`、`WorkflowTaskCompletionService`、`WorkflowInterventionService`、`WorkflowInstanceStarter`、`WorkflowTaskAccessGuard`、`TestLeaveCommands`） | 全部改 `NotLoginException`（401）；补用例 `T18_未登录办理应抛未登录异常` | 已修 |
| WF-BUG-07 | P3 | **成立** | 约 20 处入参空值校验写在 Handler 内用 `ServiceException("主键不能为空")`（返回 500） | 应下沉到 FluentValidation（`ValidationBehavior` 已覆盖），属既有范式偏差，不做批量替换（发起前置校验已按 WF-BUG-04 改 601，其余留待触碰时改） | 待修（P3） |

**处置纪律**（保留 v1.0）：修复不得新增 `catch` 兜底、不得放宽既有门禁、不得引入兼容开关。

### 2.2 B 类：结构性缺陷

| 编号 | 级别 | 复核 | 现状 | 状态 |
| --- | --- | --- | --- | --- |
| WF-DEBT-01 | P0 | 成立（数字修正为 27 处 / 5 文件） | 表单侧 2 处已改走端口；示例业务 2 处保留具体类型（见 §3.3）；运行期/集成内部 23 处保留（同程序集内部调用，抽端口无收益） | 部分修复 |
| WF-DEBT-02 | P0 | 成立（唯一硬阻塞） | `FlowFormCommands` 两个 Handler 改为注入 `IWorkflowInstanceFacade`；引擎显式实现该端口；`WorkflowModule` 注册别名 | 已修 |
| WF-DEBT-03 | P0 | 成立（`NotifyBusinessStatus` 20 次 / `CloseTasks` 14 次调用） | 引擎 3,644 → **201** 行（**-94.5%**，纯门面，6 个委派依赖、零仓储依赖），**已从文件规模白名单摘牌**并由「纯门面」门禁锁死；十二类协作者外移：写入 206 / 通知 167 / 超时 227 / 任务变更 525 / 任务创建 336 / 干预 416 / 推进 263 / 事件等待 384 / 生命周期 305 / 办理主链 408 / 发起 457 / 子流程 273（§3.1）；顺带删掉引擎 10 个已成死参数的依赖 | 已修复 |
| WF-DEBT-04 | P1 | 成立（2,672 行、30 处引用） | **S3b 已拆 6 个分块**（456 / 556 / 307 / 557 / 306 / 550 行），127 个成员逐一比对无增减；`ValidateSchema/ValidateData/ExtractFields/ApplyFieldPermissions/ApplyDeclarativeControls/ApplyCalculations` 等静态入口不变（30 处调用点零改动） | 已修 |
| WF-DEBT-05 | P1 | 成立（三个读模型 808 / 786 / 753 行） | **S3a 已按顶层类型拆为 24 个文件**（最大 260 行），命名空间与 Handler 名称不变 | 已修 |
| WF-DEBT-06 | P1 | 成立（`FlowEngineRepository` 738 行） | **S3a 已按职责拆 4 个 partial**：实例 183 / 待办与历史 255 / 事件等待 179 / 令牌 151 | 已修 |
| WF-DEBT-07 | P2 | 成立（`WorkflowEntityMappings` 581 行） | 复核后**不拆**：581 行低于 600 门槛，且单 `Configure` 方法是一张"表 → 列"声明清单，拆分只是搬运行数、不降低耦合；若未来超门槛再按实体族拆 partial | 降级/暂缓 |
| WF-DEBT-08 | ~~P2~~ → **P3** | 成立但**收益不足** | 见 §3.3：示例业务已用 `FlowCode` + businessId 前缀严格隔离，`IEnumerable<IBusinessStatusSink>` 天然允许零实现；外迁 625 行需新契约 + 跨模块菜单父子关系，风险大于收益 | 降级/暂缓 |
| WF-DEBT-09 | ~~P2~~ | **否决** | `partial` 是 `[LoggerMessage]` 源生成的硬要求（去掉即 `CS0260`，已实测）；已在类注释中写明，防止后人"清理" | 否决 |

### 2.3 C 类：契约与文档失真

| 编号 | 内容 | 处理 | 状态 |
| --- | --- | --- | --- |
| WF-DOC-01 | `workflow-system-completion-plan.md` 称"业务状态回写当前唯一适配器是请假示例"，而 `WorkflowModule` 把它当默认实现注册 | 事实澄清：注册的是**示例** sink，隔离靠 `FlowCode`；风险仅"示例随产品发布"。§3.3 给出外迁触发条件，本文与完成度文档同步 | 已澄清 |
| WF-DOC-02 | `AGENTS.md` 未标注引擎门面化与表单端口 | 已在 `backend/AGENTS.md` 模块清单行补「引擎=推进编排门面 / 写入与通知协作者 / 表单经 `IWorkflowInstanceFacade` / 单文件 ≤600 行门禁（v4.0 由 700 降档）」 | 已修 |
| WF-DOC-03 | 文档索引未收录本方案 | `backend/AGENTS.md`「文档索引」已收录 | 已修 |

### 2.4 D 类：高危待复现区（仍按"先建失败用例，后改代码"）

| 编号 | 风险面 | 现状 | 复现方式（沿用既有基建） |
| --- | --- | --- | --- |
| WF-RISK-01 | 边界/超时与人工办理竞争 | 未复现 | 同一 `flow_task` 并发 `CompleteAsync` 与 `FireEventAsync`；断言任务关闭数 = 1、无 `ACTIVE` 令牌残留 |
| WF-RISK-02 | 汇聚 join 到达与令牌完成竞争 | 未复现 | 并行分支双写 `JoinArrived`，断言仅 1 行获得放行权 |
| WF-RISK-03 | 事件等待租约回收 | 未复现 | 构造 `lock_until` 过期 + 双实例扫描，断言不重复消费 |
| WF-RISK-04 | 子流程结束恢复父流程 | 未复现 | 子实例 finish 与父实例终止并发 |
| WF-RISK-05 | 触发器投递重试 | 部分覆盖 | 构造 `FAILED` + 租约过期，断言重试上限与幂等键 |
| WF-RISK-06 | 实例版本迁移 | 部分覆盖 | 迁移中被办理的待办，断言拒绝而非半迁移 |

> 双实例并发范式已存在：`FlowEngineSqliteTests.Remediation.cs` 用两个独立 `ServiceProvider` 对同一 SQLite 文件双跑（`:271`、`:336`），新用例直接复用，不需要新基建。

---

## 3. 设计裁决

### 3.1 引擎解构：叶子优先，不是"切推进核心"

v1.0 的 13 协作者映射方向正确，但把 `1015-2306`（约 1,300 行的推进核心）作为"第一刀"。该区段同时持有 `instance` 可变状态、`variables`、`definition/nodes/skips`，是**纠缠度最高**的地方；先切它会让其余协作者抽取时反复跨区回调。

改为**依赖方向自内向外的顺序**（每一步单独提交、`Workflow` 全量用例验证）：

| 步骤 | 协作者 | 迁入内容 | 状态 |
| --- | --- | --- | --- |
| 1 | `WorkflowTaskWriter` | `NewTask/NewToken/ResolveTokenKind/GetTokenAsync/NewUser/CloseAsync/InvalidateRemainingAsync/GetTodoUserIdsAsync/SyncApproverSnapshotAsync` | **已落地**（206 行） |
| 2 | `WorkflowNotifier` | `NotifyBusinessStatusAsync/NotifyBackToApplyAsync/NotifyNextHandlersAsync/AddCopyRecordsAsync` | **已落地**（167 行） |
| 3 | `WorkflowTimeoutPolicy` | `RemindAsync`（原 `NotifyTimeoutReminderAsync`）、`ApplyAsync`（转办/兜底/挂起三分支）、`SystemTransferAsync`、`SuspendAsync` | **已落地**（227 行）；引擎只留 `FireTaskTimeoutAsync` 的编排（找节点 → 提醒行/最终行分流 → 自动通过则关闭+推进） |
| 4+8 | `WorkflowNextTaskPlanner`（**合并原第 4、8 步**） | `CreateAsync` + `ResolveNextApprovers/ApplyDelegation/TryResolveStaticFallback`（作为私有助手内聚）+ `EnsureApprovers/EnsureApprovalTarget/ApplyApproverOverrides/DispatchCreate` + `AddWaitsForTaskAsync`（边界 + 超时等待行） | **已落地**（336 行）；成员全部 `internal`（`NextTaskPlan` 保持 internal 不被迫公开）；子流程启动经 `IWorkflowSubProcessLauncher` 端口 |
| 5 | `WorkflowTaskMutationService` | 改派、转办/委派、加签/减签、认领、委派回退/会签阈值/顺签放行判定 | **已落地**（525 行）；为保持公共 API 不变，引擎保留 6 个一行委派（`UpdateAssignee/Transfer/Depute/AddSignature/ReduceSignature/ClaimTask`） |
| 6 | `WorkflowInterventionService` | `Jump/Revive/Migrate` | **已落地**（416 行）；子流程级联终止经端口 |
| 8 | `WorkflowAdvancementService`（原第 8 步的推进核心，先落地这一半） | `AdvanceAfterAutoPass/AdvanceAfterClose`（网关展开、汇聚到达、穿透抄送与自动化、终点判定）+ `RegisterJoinScope/TryArriveJoin/IsConcurrentSplit/ResolveBlockingNodes`（后四者 `internal`，办理主链复用） | **已落地**（263 行）；子流程恢复经端口 `ResumeParentAsync` |
| 7 | `WorkflowEventWaitService`（事件等待）+ `WorkflowSubProcessService`（子流程） | 事件等待触发/消费/顺延、边界事件（中断与非中断）、任务超时派发；子实例启动/父流程恢复/级联终止 | **均已落地**（384 / 273 行）；`ClearEventLock` 以 `internal static` 供发起/复活路径复用 |
| 9a | `WorkflowInstanceLifecycleService` | 终止、撤销、作废、挂起/激活、变量更新、按实例删除（权限判据统一为"办理人/发起人/管理员三选一"） | **已落地**（305 行）；引擎保留 5 个一行委派 |
| 9b | `WorkflowTaskCompletionService` | 办理主链：`CompleteAsync`（委派回退/会签阈值/顺签放行/退回废止并行作用域/汇聚到达）、`BackProcess`、`TakeBack` | **已落地**（408 行）；与自动推进**共用原语不共用编排** |
| 9c | `WorkflowInstanceStarter` | 发起：人工发起（业务/在线表单）、无人工申请人发起（定时启动/消息启动/触发器）、`ResolveDefinition`、自动通过实例核心 | **已落地**（457 行）；引擎保留 4 个一行委派 |
| 9d | `WorkflowSubProcessService` | 子实例启动（深度防环、latest/fixed、输入映射）、父流程恢复（输出映射）、级联终止；实现 `IWorkflowSubProcessLauncher` | **已落地**（273 行）；按实例删除并入生命周期协作者（305 行） |

**顺序修正（实测结论，覆盖 v2.0 的第 4~9 步排布）**：

- `JumpAsync / ReviveInstanceAsync / MigrateInstanceAsync` 都要调 `CreateAsync` + `DispatchCreateAsync`，所以在任务创建能力抽成 `WorkflowNextTaskPlanner` 之前，`InterventionService` **无法**独立（强行抽只能靠 `Func<>` 反向回调，比不抽更差）。该前置已在本轮完成，`InterventionService` 现已解锁。
- `CreateAsync` 内部要启动子流程（`StartSubProcessAsync` → `StartCoreAsync`），后者又依赖任务创建 → **天然环**。落地破环方式：新增端口 `IWorkflowSubProcessLauncher`，引擎**显式实现**它（签名不出现在引擎公共面上），`WorkflowModule` 用 `DeferredSubProcessLauncher`（只持 `IServiceProvider`，调用期才解析引擎）注入——构造期不解析，因此不会出现"引擎 → planner → 引擎"的构造环；已由 39 处子流程相关用例覆盖验证。
- 可见性经验：planner 的成员全部 `internal`（引擎同程序集可直接调），这样 `NextTaskPlan` 不必被迫公开；只有当成员要跨程序集/被测试直调时才升 `public`。
- 干预服务本身只需再扩一个端口方法（`TerminateChildrenAsync`，跳转时级联结束子流程），已在同一轮落地。
- **推进必须早于事件等待**：`FireEventAsync`/`FireBoundaryEventAsync`/`FireTaskTimeoutAsync` 都要在关闭待办后推进，若先抽事件等待，它会反向依赖引擎。本轮先把 `AdvanceAfterCloseAsync` 抽出，事件等待才有可依赖的稳定能力。
- 办理主链（`CompleteAsync`）**不能**直接复用 `AdvanceAfterCloseAsync`：人工办理多了 reject 语义、`lastHis` 退回原办理人、`Assignment/Finish` 监听器的用户态 handler、以及"退回后其余并行待办失效"。因此 `CompleteAsync` 只复用四个 `internal` 原语，编排仍留在引擎，待第 9 步整体搬走。
- 结论：下一轮做事件等待/子流程，最后才是发起/生命周期/办理主链（`StartCoreAsync` 与 `CompleteAsync` 是最后的纠缠点）。

约束（v1.0 保留 + 实测补充）：

- 协作者 `sealed`，构造依赖按"最少可知"裁剪；跨协作者共享的中间结果用**顶层 `internal` 类型**传递（`NextTaskPlan` 原本是引擎私有嵌套类，已提为 `Application/Engine/NextTaskPlan.cs`）。
- **可见性约束**：公共 Handler 的构造参数不能是内部类型（`CS0051`），因此 `WorkflowTaskWriter` / `WorkflowNotifier` / `IWorkflowInstanceFacade` 必须 `public`；引擎内部才用的类型（`NextTaskPlan`、`NotifyNextHandlersAsync`）保持 `internal`。这是"端口收窄"与"DI 可装配"的取舍，不要再试图把端口改回 internal。
- 事务边界不下移：`ITransactionalCommand` 仍由 Command 标注，管道顺序不变。
- 门面方法体只允许"取参 + 委派 + 返回"，逻辑一律在协作者内。
- 含 `[LoggerMessage]` 日志的协作者必须是 `partial`（生成器会补分部声明，去掉即 `CS0260`）；不含日志的协作者（`WorkflowTaskWriter`/`WorkflowNotifier`）保持非 partial。
- `AddTaskTimeoutWaitAsync` 随任务创建一起外移，现属 `WorkflowNextTaskPlanner`（与边界等待行合并为 `AddWaitsForTaskAsync`）：它是"建待办时挂超时行"的写入动作，属任务创建而非超时策略，因此不进 `WorkflowTimeoutPolicy`。

### 3.2 规则器拆分：同一类型按职责分块（v4.0 落地口径修正）

`WorkflowFormRuleValidator`（2,672 行 / 30 处引用 / 127 个成员）**拆成 6 个 `partial` 分块**：

| 分块 | 文件 | 内容 | 行数 |
| --- | --- | --- | --- |
| 入口与字段权限 | `WorkflowFormRuleValidator.cs` | 常量、`ValidateSchema/ValidateData` 入口、`ExtractFields`、`ApplyFieldPermissions` | 456 |
| 联动控制 | `WorkflowFormRuleValidator.Control.cs` | `ApplyDeclarativeControls`、行级/子表单控制、比较与包含 | 556 |
| 取值与写值基础设施 | `WorkflowFormRuleValidator.Value.cs` | `TryGetValueByPath`、按路径删除/写值、骨架创建、`ToDataDictionary`、值归一 | 307 |
| 结构与白名单校验 | `WorkflowFormRuleValidator.Schema.cs` | `ValidateNodes`、远程源/编号/键名/控制目标/计算图校验 | 557 |
| 公式计算 | `WorkflowFormRuleValidator.Calculation.cs` | `ApplyCalculations`、依赖排序与数量校验 | 306 |
| 数据校验与字段投影 | `WorkflowFormRuleValidator.Data.cs` | 必填/类型/规则/附件校验、`ExtractBillCodeFields`、`WalkFields` | 550 |

**为何不用 4 个独立类（v2.0 的 `FormSchemaReader` 等）**：127 个成员中有 40+ 个私有助手被至少两个职责块共享（路径取值、容器克隆、`JsonElement` 取值、类型匹配、`IsEmpty`…）。改成独立类必须把它们提升为 `internal/public` 或复制一份，前者扩大可见面、后者制造第二套实现——这正是方案自己反对的"新建第二套"。`partial` 分块在**零行为风险**下达成同样的可读性与规模目标，且静态入口、`AllowedControlTypes` 等公共静态集合、`ControlApplication/RowControlRule/BillCodeField` 等嵌套类型全部留在原类型上，30 处调用点与 `FormControlManifestTests` 均不需改。

复用的既有类型不变：`WorkflowFormBillCodes`、`WorkflowFormAttachmentGuard`、`WorkflowFormFieldPermissionConfig` 保持独立，不新建同名第二套。

### 3.3 三个"不做"（含触发条件）

**(1) 不做目录/命名空间子域化。**
`DependencyTests.cs:494` 的 `^MudAdmin\.Modules\.[^.]+\.Controllers` 要求控制器命名空间恰好 `模块.Controllers`；控制器随子域下移会**静默漏检**。而"只搬目录不改命名空间"又要额外维护"目录 ↔ 命名空间"映射，NetArchTest 不认。裁决：**目录与命名空间保持现状**，子域关系用命名前缀体现（`FlowForm*` = 表单、`FlowTask*`/`FlowEngine*` = 运行期、`WorkflowTrigger*`/`WorkflowConnector*` = 集成），并用**类型级耦合门禁**（`WorkflowStructureArchitectureTests`）守住真正在意的边界：表单用例不得注入引擎具体类型。
触发条件（任一命中才重启该议题）：控制器门禁改为按目录枚举（不再依赖命名空间正则）且已有 2 个以上模块需要子域边界。

**(2) 不做示例业务（TestLeave）外迁。**
① `IWorkflowStarter` 若把 `FlowStartBo` 放进方法签名，Contracts 无法引用模块 DTO（`FlowStartBo` 在 `Dtos/FlowEngineDtos.cs`，50+ 处测试引用），必须上移 DTO 或新建请求类型（字段重复）；
② 跨模块端口必须**同进程同事务**实现，否则 `SubmitTestLeaveCommand` 的 `ITransactionalCommand` 语义被打破；
③ 请假菜单是工作流目录（`1761400000000011616`）的子节点，迁移后需跨模块父节点引用 + 新 `IdRange`，`InstallSeedValidator` 只校验自身段位，父子跨模块不会被拦截，但模块裁剪后会留下孤儿菜单；
④ 模块裁剪后 Demo 的 `IWorkflowStarter` 注入在**运行时**才失败。
现状风险为零：`TestLeaveStatusSink` 按 `FlowCode` + `businessId` 前缀双重隔离，`IEnumerable<IBusinessStatusSink>` 天然允许零实现。
触发条件：出现**第一个真正的外部业务模块**需要发起流程时，一次性落地「`IWorkflowStarter`（`IEnumerable` 注入或空实现兜底）+ DTO 上移 + TestLeave 迁入 Demo」。

**(3) 不做物理拆程序集。** 触发条件保留 v1.0 的 5 条（第三方宿主复用 / 独立发布节奏 / ≥3 人并行且 CR 冲突集中 4 周 / 增量编译 >30s / 子域边界必须编译期强制）。

### 3.4 文件规模棘轮

- 门禁：`WorkflowStructureArchitectureTests` 限制单文件 ≤ **600 行**（第二阶段，S3 已从 700 降档）。
- 白名单（只减不增，降到门槛内必须摘牌）：**仅剩** `Domain/WorkflowCondition.cs` 1,033。
- 已摘牌：`WorkflowEngine.cs`（3,644 → **201**）、`WorkflowFormRuleValidator.cs`（2,672 → 最大 557）、`FlowTaskQueryHandlers.cs`（808 → 拆分）、`DesignerQueryHandlers.cs`（786 → 拆分）、`FlowInstanceQueryHandlers.cs`（753 → 拆分）、`FlowEngineRepository.cs`（738 → 最大 255）。
- 门槛下调的连带项：`WorkflowTriggerDispatcher.cs`（624，原本低于 700 未被登记）按 600 门槛拆为"入站/调度入口 + 执行与重试"两个分块（289 / 331）。
- 另加一条**门面棘轮** `流程引擎必须保持纯门面`：引擎文件 ≤300 行且不含 `catch/for/foreach/while/switch`。它是本次解构成果的唯一防回退手段——有人往门面里加逻辑，门禁立刻变红并提示"请抽到 `Application/Engine/`"。
- `WorkflowCondition.cs`（1,033 行表达式内核）**允许保持单文件**，白名单注释已写明"表达式内核，按设计不再拆分"，避免误判为待办。

---

## 4. 实施计划

| 批次 | 内容 | 状态 | 判据 |
| --- | --- | --- | --- |
| S0 | 基线复测（新口径）+ 缺陷复现 | **完成** | §1 表格可复现；缺陷逐条有证据 |
| S1 | A 类缺陷收口 | **完成** | WF-BUG-01~05 全修 + 7 条回归用例 |
| S2a | 端口解耦 + 叶子协作者抽取（TaskWriter / Notifier） | **完成** | 表单侧零 `WorkflowEngine` 注入；`Workflow` 715 用例全绿；引擎 -335 行 |
| S2b-1 | 超时策略抽取（§3.1 第 3 步） | **完成** | `Workflow` 723 用例全绿（含 1 条策略契约用例）；引擎再 -195 行 |
| S2b-2 | 任务变更抽取（§3.1 第 5 步） | **完成** | `Workflow` 723 用例全绿；引擎再 -458 行（累计 3,644 → 2,656） |
| S2b-3 | 任务创建 `WorkflowNextTaskPlanner`（含原第 4 步）+ 子流程端口 | **完成** | `Workflow` 723 用例全绿；引擎再 -286 行（累计 3,644 → 2,369） |
| S2b-4 | 干预服务 `WorkflowInterventionService`（跳转/复活/迁移）+ 端口扩展 `TerminateChildrenAsync` | **完成** | `Workflow` 723 用例全绿；引擎再 -355 行（累计 3,644 → 2,014，-45%） |
| S2b-5 | 流转推进 `WorkflowAdvancementService`（网关展开/汇聚/穿透抄送/终点判定）+ 端口补 `ResumeParentAsync` | **完成** | `Workflow` 723 用例全绿；引擎再 -232 行（累计 3,644 → 1,782，-51%） |
| S2b-6 | 事件等待 `WorkflowEventWaitService`（触发/消费/顺延/边界/超时派发） | **完成** | `Workflow` 723 用例全绿；引擎再 -297 行（累计 3,644 → 1,485，-59%） |
| S2b-7 | 实例生命周期 `WorkflowInstanceLifecycleService`（终止/撤销/作废/挂起激活/变量） | **完成** | `Workflow` 723 用例全绿；引擎再 -182 行（累计 3,644 → 1,303，-64%） |
| S2b-8 | 办理主链 `WorkflowTaskCompletionService`（办理/退回/拿回）+ 清理 3 个死参数 | **完成** | `Workflow` 723 用例全绿；引擎再 -342 行（累计 3,644 → 961，-74%） |
| S2b-9 | 发起 `WorkflowInstanceStarter`（人工/自动发起、触发器、定时消息启动） | **完成** | `Workflow` 723 用例全绿；引擎再 -391 行（累计 3,644 → 570，-84%），**白名单摘除引擎条目** |
| S2b-10 | 子流程 `WorkflowSubProcessService` + 按实例删除并入生命周期 + `ReviveEventAsync` 并入事件等待 | **完成** | `Workflow` 723 用例全绿；引擎 570 → **225** 行（累计 -94%），`partial`/`Log`/`ILogger` 依赖一并消失 |
| S3a | 查询处理器（3 个）/ `FlowEngineRepository` / `WorkflowTriggerDispatcher` 拆分（`WorkflowEntityMappings` 判定不拆，见 WF-DEBT-07） | **完成** | 3 个读模型文件 → 24 个文件（最大 260 行）；仓储 → 4 个 partial；触发器 → 2 个 partial；`Workflow` 728 用例全绿 |
| S3b | `WorkflowFormRuleValidator` 按职责拆 6 个 partial 分块（口径见 §3.2） | **完成** | 127 个成员零增减；最大分块 557 行；30 处静态调用点零改动 |
| S3 | 门槛 700 → 600 + 白名单只剩表达式内核 + WF-BUG-06 修复 + 未登录/越权用例 + 文档同步 | **完成** | `ArchTests` 79 条全绿（白名单仅 `WorkflowCondition.cs`）；WF-BUG-06 全库 15 处改 401 并补 3 条用例 |
| S4 | 物理拆分 | **默认不执行** | 仅 §3.3(3) 触发条件命中 |

每批收尾命令：

```powershell
cd backend
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests            # 含工作流结构门禁
dotnet test tests/MudAdmin.ContractTests        # 证明接口零变更
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
./tools/gate.ps1                                # 含离线集成子集
```

---

## 5. 测试方案

### 5.1 分层与落点

| 层 | 覆盖什么 | 落点 | 命令 |
| --- | --- | --- | --- |
| 领域/纯函数单测 | 表达式、时长、绑定解析、规则校验、配置解析 | `WorkflowConditionTests`、`WorkflowForm*Tests`、**`WorkflowRemediationRegressionTests`** | `dotnet test tests/MudAdmin.Modules.Workflow.Tests` |
| 引擎 SQLite 集成 | 发起/办理/退回/加减签/超时/事件等待/子流程/迁移/并发/权限 | `FlowEngineSqliteTests*.cs`（14 个分部） | 同上 |
| 结构门禁 | 单文件 ≤600 行棘轮、**引擎纯门面**、表单侧零引擎注入、端口确实被使用 | **`WorkflowStructureArchitectureTests`**（4 条） | `dotnet test tests/MudAdmin.ArchTests` |
| 契约门禁 | OpenAPI schema diff + 权限目录 + 黄金报文 | `tests/MudAdmin.ContractTests`（102 条） | 同上 |
| 装配冒烟 | Handler 注册数 / DI 可解析（新增端口与协作者后必跑） | `DiSmokeTests` | 同上 |

### 5.2 本次新增的回归用例（11 条，均已通过）

| 用例 | 锁定缺陷 |
| --- | --- |
| `实例耗时应按调用方时钟计算` | WF-BUG-01（不再读墙钟） |
| `时钟回拨的耗时样本应被识别为无效` | WF-BUG-01（负样本走丢弃计数而非静默） |
| `触发器执行记录缺少创建时间应被拒绝` | WF-BUG-02（仓储不变量兜底） |
| `结构完整的定义应解析出申请节点绑定` | WF-BUG-03（`TryResolveForStart` 正常路径） |
| `草稿定义缺少申请跳转应降级为未绑定并给出原因` | WF-BUG-03（降级可观测） |
| `表单未发布应抛领域异常` | WF-BUG-04（601 而非 500） |
| `表单已发布但缺少当前版本应抛领域异常` | WF-BUG-04（同一语义不再两种异常） |
| `超时未配置动作时按自动通过交给调用方推进` | S2b-1 解构契约（`ApplyAsync` 返回 `true` 才由引擎关闭待办并推进） |
| `T17_非办理人转办应抛无权限异常` | WF-BUG-04（转办越权 403 而非 500） |
| `T17b_办理前置守卫对非办理人应抛无权限异常` | WF-BUG-04（`WorkflowTaskAccessGuard` 同口径） |
| `T18_未登录办理应抛未登录异常` | WF-BUG-06（401 而非 500） |

既有用例中 3 条断言的异常类型随本次收口调整（`越权办理`、`顺签越位`、`非原办理人拿回`：`ServiceException` → `NotPermissionException`；可读定义表单不存在：`ServiceException` → `DomainException`），语义不变、断言更严。

门禁自检（防止门禁本身写错导致假绿）：

- 白名单条目必须仍存在且仍超限，否则失败（防"拆了忘摘牌"/"改名后门禁空转"）；
- 表单侧候选类型集合必须非空，否则失败（防命名前缀漂移后门禁失效）；
- 必须至少存在一个类型经 `IWorkflowInstanceFacade` 调用引擎，否则失败（防端口被绕过）。

### 5.3 后续批次必须补的用例

1. WF-RISK-01~06 六条并发/租约用例（复用双 `ServiceProvider` 范式）。
2. 每个新协作者抽取时，为"原本只能通过引擎入口覆盖"的分支补 1 条直测（`WorkflowTimeoutPolicy` 的 autoPass 契约已补；后续补 `ApproverPlanner` 的委派替换、`TaskMutationService` 的加减签边界）。
3. ~~WF-BUG-06 修复时补"未登录 → 401"的用例~~：**已完成**（`T18_未登录办理应抛未登录异常`，经办理链入口断言 `NotLoginException`）。
4. ~~`EnsureAssigneeAsync` 的异常类型无断言~~：**已完成**（`T17_非办理人转办应抛无权限异常` + `T17b_办理前置守卫…`；另把既有 `越权办理`/`顺签越位`/`非原办理人拿回` 三条断言的异常类型收紧到 `NotPermissionException`）。

---

## 6. 验收体系

| 项 | 判据 | 现状 |
| --- | --- | --- |
| 端点/权限/菜单 | `ContractTests` 基线零差异；权限目录双向通过 | ✅ 116 条全绿 |
| 引擎语义 | 既有工作流用例**断言**零改动且全绿 | ✅ 730 条全绿（仅 `TestLeaveTests` 的引擎装配行随构造依赖变化，3 条权限用例的异常类型随 WF-BUG-04 收口收紧） |
| 编译洁净度 | 工作流模块自身零 warning | ✅ 0（本轮清掉最后 2 条 `CA1859`；剩余 1 条 `CS0108` 在 `MudAdmin.Api.Contracts`，与本方案无关） |
| 结构 | 单文件 ≤600 行（白名单仅表达式内核）；引擎 ≤300 行且无控制结构；表单侧零引擎注入；端口在用 | ✅ 4 条门禁全绿（ArchTests 共 79 条） |
| 安装与种子 | `SeedDiff` 无新增差异；`SeedSmoke` 两遍幂等 | 未涉及种子变更 |
| 操作日志 | `[OperLog]` 数量不减（166） | ✅ 未变 |
| 性能/观测 | 实例发起/办理 P95 与基线偏差 ≤10%；单动作 SQL 条数不增加 | 解构与拆分均为纯搬移，未新增查询 |

---

## 7. 本次变更清单（S0–S3）

新增：

| 文件 | 作用 |
| --- | --- |
| `Application/Ports/IWorkflowInstanceFacade.cs` | 表单 → 运行期的唯一端口（`StartPreparedAsync` / `CompleteAsync`） |
| `Application/Engine/WorkflowTaskWriter.cs` | 待办/令牌/办理人行写入与条件关闭（源 `task` 写入语义，206 行） |
| `Application/Engine/WorkflowNotifier.cs` | 业务状态回写、待办/退回站内信、抄送（167 行） |
| `Application/Engine/WorkflowTimeoutPolicy.cs` | 超时提醒/转办/兜底/挂起（227 行，含 5 条 `[LoggerMessage]`） |
| `Application/Engine/WorkflowTaskMutationService.cs` | 改派、转办/委派、加签/减签、认领、委派回退/会签阈值/顺签放行（525 行） |
| `Application/Engine/WorkflowNextTaskPlanner.cs` | 任务创建：待办/令牌/办理人权限、边界与超时等待行、监听器改写、创建监听器派发（336 行） |
| `Application/Engine/WorkflowInterventionService.cs` | 管理员干预：强制跳转、复活已结束流程、实例版本迁移（416 行） |
| `Application/Engine/WorkflowAdvancementService.cs` | 流转推进：网关展开、汇聚到达、穿透抄送/自动化、终点判定、监听器广播（263 行） |
| `Application/Engine/WorkflowEventWaitService.cs` | 事件等待：触发/消费/挂起顺延、边界事件（中断与非中断）、任务超时派发（384 行） |
| `Application/Engine/WorkflowInstanceLifecycleService.cs` | 实例生命周期：终止、撤销、作废、挂起/激活、变量更新、按实例删除（305 行） |
| `Application/Engine/WorkflowTaskCompletionService.cs` | 办理主链：办理、退回申请人、拿回（408 行） |
| `Application/Engine/WorkflowInstanceStarter.cs` | 发起：人工/自动发起、触发器与定时消息启动（457 行） |
| `Application/Engine/WorkflowSubProcessService.cs` | 子流程：子实例启动、父流程恢复、级联终止（273 行，实现 `IWorkflowSubProcessLauncher`） |
| `Application/Ports/IWorkflowSubProcessLauncher.cs` | 子流程端口（启动 + 级联终止），断开"创建 → 启动子流程 → 发起 → 创建"的构造环 |
| `Application/Engine/NextTaskPlan.cs` | 跨协作者共享的流转中间结果（原引擎私有嵌套类） |
| `tests/MudAdmin.ArchTests/WorkflowStructureArchitectureTests.cs` | 4 条结构门禁（规模棘轮 ≤600 + 引擎纯门面 + 表单侧解耦 + 端口在用） |
| `tests/MudAdmin.Modules.Workflow.Tests/WorkflowRemediationRegressionTests.cs` | 8 条缺陷回归用例 |
| `ReadModels/Get*QueryHandler.cs`（24 个） | S3a：原 `FlowTaskQueryHandlers` / `DesignerQueryHandlers` / `FlowInstanceQueryHandlers` 按顶层类型拆分，每个 Handler 一个文件（最大 260 行），命名空间与类型名不变 |
| `ReadModels/DesignerDefaults.cs`、`ReadModels/FlowInstanceProjection.cs` | S3a：原文件内的共享读侧投影/格式化助手独立成文件 |
| `Persistence/FlowEngineRepository.{Task,EventWait,Token}.cs` | S3a：仓储按"待办与历史 / 事件等待 / 令牌"拆 3 个 partial（原 738 行 → 183/255/179/151） |
| `Application/Integration/WorkflowTriggerDispatcher.Execute.cs` | S3a：触发器按"入站与调度入口 / 记录执行与重试"拆 2 个 partial（624 → 289/331） |
| `Application/Integration/{ExecuteWorkflowTriggerRecordCommand,FireWorkflowTimerCommand}*.cs`（4 个） | S3a：原文件内的命令与 Handler 类型独立成文件 |
| `Application/WorkflowFormRuleValidator.{Control,Value,Schema,Calculation,Data}.cs` | S3b：规则器按职责拆 5 个 partial 分块（连同主文件共 6 个，最大 557 行） |

修改：

| 文件 | 变更 |
| --- | --- |
| `Application/WorkflowEngine.cs` | 3,644 → **201** 行（纯门面：全部成员为一行委派，**6 个委派依赖**，零仓储/监听器/时钟依赖）；实现 `IWorkflowInstanceFacade`（子流程端口由 `WorkflowSubProcessService` 实现，引擎不再实现它）；构造去掉 `IEnumerable<IBusinessStatusSink>` 与已无用的 `IMessageService`/`IFlowDelegateRepository`/`WorkflowAssigneeService`/`IFlowFormDataRepository`/`WorkflowTimeoutPolicy`/`ILogger`；跳转/复活/迁移/事件触发改为一行委派；`CompleteAsync` 复用推进协作者的四个 `internal` 原语；`FireTaskTimeoutAsync` 缩为编排（分流 + 自动通过则关闭推进）；6 个任务变更 API 改为一行委派（对外签名不变）；4 处遥测传时钟；删除私有 `ToUserId`（与 `WorkflowVariables.ToUserId` 重复） |
| `Application/FlowFormCommands.cs` | 两个 Handler 改注入 `IWorkflowInstanceFacade`（不再依赖 `WorkflowEngine`） |
| `Application/WorkflowFormStartService.cs` | "表单未发布"统一为 `DomainException` |
| `Application/Observability/WorkflowTelemetry.cs` | 时钟注入、耗时换算抽出、新增 2 个计数器 |
| `Application/Engine/*`、`Domain/WorkflowFormBinding.cs` | `TryResolveForStart` 容错解析 |
| `Domain/WorkflowTrigger.cs` | 去掉 `DateTime.UtcNow` 初始化器 |
| `Domain/WorkflowEventTriggers.cs`、`Jobs/WorkflowRetentionCleanJob.cs` | 注释修正 |
| `ReadModels/FlowDefinitionQueryHandlers.cs` | 降级分支补日志 + 计数；3 个 Handler 新增 `ILogger<T>` 依赖 |
| `Persistence/WorkflowIntegrationRepository.cs` | `EnsureTimestamps` 不变量守卫 |
| `WorkflowModule.cs` | 注册端口别名（`IWorkflowInstanceFacade` → 引擎、`IWorkflowSubProcessLauncher` → 按需解析 `WorkflowSubProcessService`）与全部协作者；`DeferredSubProcessLauncher.Inner` 收窄为具体类型（清 `CA1859`） |
| `Application/WorkflowFormRuleValidator.Control.cs` | `ApplyRowControlsToRow` 的 `previousRow` 参数收窄为 `Dictionary<string, object?>?`（清 `CA1859`，调用方本就传 `Dictionary`） |
| `Application/Completion/CompletionLoadStep.cs` | "当前用户不是该任务的办理人"改 `NotPermissionException`（403）；"当前用户未登录"改 `NotLoginException`（401） |
| `Application/WorkflowTaskAccessGuard.cs` | 前置守卫同口径：非办理人 403、未登录 401 |
| `Application/Engine/WorkflowTaskCompletionService.cs` | 拿回越权改 403；去掉未使用的 `ILogger` 依赖；未登录改 401 |
| `Application/FlowDelegateCommands.cs`、`TestLeaveCommands.cs`、`Application/Engine/{WorkflowInstanceStarter,WorkflowInstanceLifecycleService,WorkflowTaskMutationService,WorkflowInterventionService}.cs` | WF-BUG-06：15 处"当前用户未登录"改 `NotLoginException`（委托越权同时改 403） |
| `ReadModels/FlowFormQueryHandlers.cs` | 发起前置校验（流程不可发起、未绑定表单、表单未发布/无版本）由 500 改 `DomainException`（601） |
| `Application/Engine/WorkflowNextTaskPlanner.cs`、`ReadModels/GetTaskFormQueryHandler.cs` | 去掉未使用的构造依赖（`IFlowDefinitionRepository` / `IFlowEngineRepository`），清掉 CS9113 死参数 |
| `tests/MudAdmin.ArchTests/WorkflowStructureArchitectureTests.cs` | 门槛 700 → 600，白名单收敛到表达式内核 |
| `backend/AGENTS.md` | 模块清单补门面/端口/门禁说明（行数与门槛同步到 201 行 / 600 行） |
| `tests/.../TestLeaveTests.cs` | 仅引擎构造装配行随新依赖调整，断言不变 |

前端：**零改动**（路由、权限码、DTO 均未变）。

---

## 8. 风险与回滚

| 风险 | 触发信号 | 预案 |
| --- | --- | --- |
| 解构引入行为差异 | 工作流用例出现非预期失败 | 每个协作者单独提交，`git revert` 单提交即回滚；禁止跨协作者合并提交 |
| 新增协作者可见性改错 | 编译期 `CS0051` | 公共 Handler 的依赖必须是 `public`；`internal` 只用于引擎内部类型 |
| 门面继续写逻辑 | CR 检查 | 门面方法体只允许"取参 + 委派 + 返回" |
| 读模型新增 logger 影响 DI | `DiSmokeTests` 红 | `ILogger<T>` 由容器自动提供，无需额外注册 |
| 结构门禁过严阻塞正常改动 | 白名单频繁追加 | 追加需在 PR 说明理由；连续两周追加即回退阈值并重估 |
| 命名空间下移击穿门禁（若未来重启） | 控制器门禁通过但代码明显越界 | 先把门禁改为按目录枚举，再动命名空间（§3.3(1) 触发条件） |

---

## 9. 附录

### A. 缺陷登记模板

```
编号：WF-BUG-xx / WF-DEBT-xx / WF-DOC-xx / WF-RISK-xx
级别：P0 / P1 / P2 / P3
证据：文件 + 方法名（行号易漂移，定位用方法名）
现象 / 影响面 / 复现（用例名）/ 修复（改动点）/ 验证（用例 + 门禁命令）
```

### B. 引擎方法定位（按方法名，不按行号）

行号在重构中持续漂移，检索用方法名：

| 职责 | 方法 | 现状 |
| --- | --- | --- |
| 发起 | `StartAsync / StartPreparedAsync / StartFromTriggerAsync / TryStartFromWaitAsync` | ✅ `WorkflowInstanceStarter`（引擎保留 4 个一行委派） |
| 办理 | `CompleteAsync / BackProcessAsync / TakeBackAsync` | ✅ `WorkflowTaskCompletionService`（引擎保留 3 个一行委派） |
| 终止/撤销/作废/挂起 | `TerminateAsync / CancelAsync / InvalidAsync / ActivateAsync / UpdateVariableAsync` | ✅ `WorkflowInstanceLifecycleService`（引擎保留 5 个一行委派） |
| 超时编排 | `FireTaskTimeoutAsync`（找节点 → 提醒行/最终行分流 → 自动通过则关闭+推进）、`AddTaskTimeoutWaitAsync`（建待办时挂超时行） | ✅ 编排在 `WorkflowEventWaitService.FireTaskTimeoutAsync`；挂等待行在 `WorkflowNextTaskPlanner`（`AddWaitsForTaskAsync`） |
| 超时策略 | `RemindAsync / ApplyAsync / SystemTransferAsync / SuspendAsync` | ✅ `WorkflowTimeoutPolicy` |
| 事件等待 | `FireAsync / FireBoundaryAsync / FireTaskTimeoutAsync / ConsumeAsync / DeferSuspendedAsync / ClearEventLock` | ✅ `WorkflowEventWaitService`（`FireEventAsync` 保留一行委派；`ClearEventLock` internal 复用） |
| 子流程 | `LaunchAsync / ResumeParentAsync / TerminateChildrenAsync` | ✅ `WorkflowSubProcessService`（`DeferredSubProcessLauncher` 改为按需解析它） |
| 任务创建 | `CreateAsync / AddWaitsForTaskAsync / ApplyApproverOverridesAsync / EnsureApprovers / EnsureApprovalTarget / DispatchCreateAsync` | ✅ `WorkflowNextTaskPlanner`（成员 internal） |
| 推进 | `AdvanceAfterAutoPassAsync / AdvanceAfterCloseAsync / RegisterJoinScopeAsync / TryArriveJoinAsync / ResolveBlockingNodesAsync` | ✅ `WorkflowAdvancementService`（后三者 `internal` 供办理主链复用） |
| 干预 | `JumpAsync / ReviveAsync / MigrateAsync` | ✅ `WorkflowInterventionService`（引擎保留 3 个一行委派） |
| 任务变更 | `ReassignAsync / TransferAsync / DeputeAsync / AddSignatureAsync / ReduceSignatureAsync / ChangeHandlersAsync / TryHandleDeputeAsync / TryHandleCooperateAsync / TryHandleSequenceAsync / ClaimAsync / IsAssigneeAsync / IsInstanceAssigneeAsync` | ✅ `WorkflowTaskMutationService`（引擎保留 6 个一行委派） |
| 写入 | `NewTask / NewToken / CloseAsync / InvalidateRemainingAsync / SyncApproverSnapshotAsync` | ✅ `WorkflowTaskWriter` |
| 通知 | `NotifyBusinessStatusAsync / NotifyNextHandlersAsync / NotifyBackToApplyAsync / AddCopyRecordsAsync` | ✅ `WorkflowNotifier` |

### C. 修订记录

| 版本 | 日期 | 变更 |
| --- | --- | --- |
| v1.0 | 2026-11-25 | 首版：缺陷台账 + 四批实施计划（基线口径为 `Measure-Object -Line`） |
| v2.0 | 2026-11-25 | 评审后重写：修正基线与 27 处注入等数字；否决"删除 partial""目录命名空间子域化"；修正 `IWorkflowStarter` 可行性；降级示例外迁；落地 S1 缺陷修复与 S2a 解耦解构；新增 3 条结构门禁与 7 条回归用例 |
| v2.1 | 2026-11-25 | 落地 S2b-1：超时策略抽为 `WorkflowTimeoutPolicy`（227 行），引擎 3,309 → 3,114；补充"`partial` 由日志源生成强制""`AddTaskTimeoutWait` 留在引擎"两条约束；白名单同步收紧 |
| v2.2 | 2026-11-25 | 落地 S2b-2：任务变更抽为 `WorkflowTaskMutationService`（525 行），引擎 3,114 → 2,656（累计 -27%）；**修正解构顺序**——`InterventionService` 依赖 `CreateNextTasks`，必须先抽 `WorkflowNextTaskPlanner`（且以端口/回调解子流程环）；`EnsureAssigneeAsync` 改 403 并记录其零覆盖缺口 |
| v2.3 | 2026-11-25 | 落地 S2b-3：任务创建抽为 `WorkflowNextTaskPlanner`（336 行，成员 internal）+ 新增 `IWorkflowSubProcessLauncher` 端口与 `DeferredSubProcessLauncher` 装配；引擎 2,655 → 2,369（累计 -35%），再删两个死参数；记录"端口的按需解析装配"与"成员 internal 以免公开 NextTaskPlan"两条经验 |
| v3.1 | 2026-11-25 | 门面再瘦身：引擎构造从 18 个依赖降至 **6 个委派依赖**（清掉仓储/监听器/时钟/表单服务等 12 个死参数，201 行）；新增门禁 `流程引擎必须保持纯门面`（≤300 行 + 禁止控制结构），把解构成果锁死 |
| v3.0 | 2026-11-25 | 落地 S2b-10 并收口 S2b：子流程抽为 `WorkflowSubProcessService`（273 行，端口实现随之迁移，`DeferredSubProcessLauncher` 改指向它），按实例删除并入生命周期、`ReviveEvent` 并入事件等待；引擎 570 → **225** 行（累计 3,644 → 225，-94%），`partial`/嵌套 `Log`/`ILogger` 依赖全部消失，成为纯门面 |
| **v4.1** | 2026-11-26 | **收尾清理**：清掉模块最后 2 条 `CA1859`（`DeferredSubProcessLauncher.Inner` 收窄为具体类型、`ApplyRowControlsToRow` 的 `previousRow` 改为 `Dictionary`），工作流模块自身 **0 warning**；验收用例数同步（Workflow 730 / Contract 116 / Unit 1091 / Demo 27 / Arch 79 / 离线集成 224） |
| **v4.0** | 2026-11-25 | **验收复核 + S3 落地**：① 复核 S0–S2b 声称的修复，发现并补修 4 处漏网的 500（办理入口 `CompletionLoadStep`、前置守卫 `WorkflowTaskAccessGuard`、拿回、委托越权）→ 统一 403/401；WF-BUG-06 全库 15 处改 `NotLoginException` 并补 3 条用例；发起读侧 4 处前置校验改 601。② S3a：3 个读模型文件 → 24 个文件、仓储 → 4 个 partial、触发器 → 2 个 partial（门槛 600 的连带项）、清理 3 个 CS9113 死构造参数（`WorkflowNextTaskPlanner`/`WorkflowTaskCompletionService`/`GetTaskFormQueryHandler`），模块 warning 由 29 降到 3（余下 2 条 CA1859 性能建议 + 1 条生成器提示）。③ S3b：规则器 → 6 个 partial 分块（口径与理由见 §3.2），127 个成员零增减。④ 门槛 700 → 600，白名单只剩表达式内核；修正在档失真 5 处（引擎不再实现子流程端口、`AddTaskTimeoutWait` 归属、事件等待/生命周期行数、回归用例条数）。证据：`Workflow` 728 绿 / `ArchTests` 79 绿 / `ContractTests` 102 绿 / 离线集成 224 绿 |
| v2.9 | 2026-11-25 | 落地 S2b-9：发起抽为 `WorkflowInstanceStarter`（457 行，覆盖人工/自动/触发器/定时消息四条入口），引擎 961 → 570（累计 -84%），**低于 700 门槛并已从白名单摘牌**；剩余仅子流程引擎侧 |
| v2.8 | 2026-11-25 | 落地 S2b-8：办理主链抽为 `WorkflowTaskCompletionService`（408 行，含退回与拿回），引擎 1,303 → 961（累计 -74%），并清掉 `WorkflowCompletionChain`/`IWorkflowSpelBeanResolver`/`WorkflowNodeHandlerRegistry` 三个死参数；剩余只有发起与子流程引擎侧 |
| v2.7 | 2026-11-25 | 落地 S2b-7：生命周期抽为 `WorkflowInstanceLifecycleService`（239 行），引擎 1,485 → 1,303（累计 -64%），5 个公共 API 改一行委派；剩余只有发起与办理主链（含子流程引擎侧）|
| v2.6 | 2026-11-25 | 落地 S2b-6：事件等待抽为 `WorkflowEventWaitService`（338 行，含任务超时派发），引擎 1,782 → 1,485（累计 -59%），`WorkflowTimeoutPolicy` 从引擎构造移除；`ClearEventLock` 以 `internal static` 供发起/复活路径共用 |
| v2.5 | 2026-11-25 | 落地 S2b-5：推进抽为 `WorkflowAdvancementService`（263 行），端口补 `ResumeParentAsync`，引擎 2,014 → 1,782（累计 -51%）；记录"推进必须早于事件等待""办理主链不能直接复用自动推进"两条结论，并说明四个原语为何以 `internal` 复用 |
| v2.4 | 2026-11-25 | 落地 S2b-4：干预抽为 `WorkflowInterventionService`（416 行），端口补 `TerminateChildrenAsync`，引擎 2,369 → 2,014（累计 -45%），再删死参数 `IFlowFormDataRepository`；`TestLeaveTests` 的引擎装配收敛为单一 `CreateEngine` 助手（此前每抽一个协作者就要改一次位置参数） |
