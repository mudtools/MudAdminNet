# 工作流三端「发起 / 填报 / 流转」Bug 修复与功能完善方案（PRD-WF-02）

| 项 | 内容 |
|---|---|
| 文档版本 | v1.2（实施完成 + 验收复核修订） |
| 编制日期 | 2026-12-22（2026-12-23 复核更新） |
| 状态 | 已实施并验收：M1–M4 全部落地，后端 Fast 门禁与前端 `lint && typecheck && test:unit` 全绿；本文档随验收同步 |
| 文档性质 | 过程方案（`docs/PRD/`），不替代需求基线；功能验收以 `docs/需求说明-03-工作流.md` 为准 |
| 适用代码 | 前端三端 `frontend/admin`、`frontend/home`、`frontend/app`；共享包 `frontend/packages/workflow`、`@mud/core`（`runtime/http.ts`）；后端 `backend/modules/Workflow`（发起命令、写协调器、控制器） |
| 前置依据 | 本仓《工作流三端发起/填报/流转功能审查报告》（2026-12-22）；`docs/需求说明-03-工作流.md`；`backend/AGENTS.md` §6/§9/§10.5/§13；`frontend/AGENTS.md` §5；根 `AGENTS.md` §4/§5 |
| 约束前提 | **项目未发布**：无存量数据、无外部契约包袱。允许新增数据库表、允许调整 OpenAPI 基线（经 `contract-gate -UpdateBaseline` 审查 diff）、允许一步到位重构，不保留兼容层、不做旧数据迁移。 |
| 交付边界 | 打通三端「发起 / 填报 / 流转」一致性缺陷，补齐发起与办理的幂等/版本闭环、审批表单编辑能力、提交隐藏字段统一剥离、移动端校验边界；补齐关键单测。不重写 MIMIC 设计器与 form-create 引擎，不新增权限码与菜单 ID 段，不顺手扩无关 diff。 |

---

## 0. 审查结论与方案总览

### 0.1 现状结论（能力盘点）

三端为「三套 UI + 一套 `@mud/workflow/core`」结构，能力水平不齐：

- **后端写路径基础设施是成熟且统一的**：`FlowTaskWriteCoordinator` 已对任务写做「回执重放优先 + 乐观版本 CAS + 指纹防重」，`FlowTaskController` / `FlowDesignerController` 的 `completeTask` / `taskOperation` / `backProcess` / `claimTask` / `execute/handle` **均已读取 `X-Expected-Version` 与 `Idempotency-Key` 请求头并传入命令**；前端 `@mud/core` 的 `runtime.http`（`packages/core/src/runtime/http.ts:319-324`）已支持把 `config.idempotencyKey` / `config.expectedVersion` 自动写成请求头，且 `postWithMsg(url, data, config)` 已支持第三参 `config`（`http.ts:473-474`）。
- **业务工作台（home）**：发起走共享 `FlowStartCenter`，办理走共享 `WorkflowTaskView/DetailPanel/TaskActions`；**办理侧 `use-workflow-task-actions.ts` 已实现幂等键 + `task.taskVersion` → `X-Expected-Version` 闭环，无需改动**；**发起未带幂等键**；**审批在线表单只能只读，无法编辑**。
- **移动端（app）**：发起/填报/办理为独立实现（`services/start-form` + `TaskActionPanel` + `mobile-projection`），幂等+版本最完整；但**发起幂等键虽已生成（`StartFormView.vue:213-215`）、后端发起端点并不消费**（发起端点无业务幂等）；**校验对隐藏容器仍递归**；**无本地草稿**（保留 B9 结论，见 §0.4 产品视角说明）。
- **管理端（admin）**：办理为独立 `ApprovalPanel/ApprovalModal/FlowActions/apply-modal`，在线表单审批可编辑且会在提交前 `validate + getData`；但**写接口未传 `Idempotency-Key`/`X-Expected-Version`**（后端已支持，仅前端缺参）；**无在线表单发起入口**（仅业务表单发起）。

### 0.2 缺陷 / 增强清单（与审查报告映射）

| 编号 | 审查发现（来源报告） | 等级 | 本质根因 | 涉及端 | 归属工作包 |
|---|---|---|---|---|---|
| **B1** | home 审批在线表单无法编辑（只有只读快照提交） | P1 | `WorkflowActionDialog` 声明了 `#form-editor` 插槽但全仓无提供者，编辑链路未贯通 | home | WP3 |
| **B2** | home 发起流程无幂等键；app 发起幂等键后端不消费 | P1 | 发起端点 `form/start`、`task/startWorkFlow` 未接入 `FlowTaskWriteCoordinator` 式回执 | 后端 + home + app | WP1 |
| **B3** | 管理端办理无幂等键/期望版本 | P1 | 仅前端未传 meta；后端端点已支持；另含 `apply-modal.vue`（completeTask）与 `FlowTaskInfo.taskVersion` 类型缺失 | admin | WP2 |
| **B4** | 移动端校验对隐藏容器/子表单仍递归子字段 | P2 | `validation.ts` 中 `container`/`rows` 分支位于 `hidden` 判断之前；`start-form-logic.ts` 的 `collectUnsupportedRequiredFields` 同型 | app | WP5 |
| **B5** | PC 与移动端提交均未剥离「联动隐藏」字段值 | P2 | `stripHiddenFields` 只认字段权限 `hidden`；联动求值器仅存在于 app | home/app/core | WP4 |
| **B6** | 共享 `FormRender` 公式/校验/上传无直接单测 | P2 | 测试仅覆盖 hidden 剥离 | core | WP9 |
| **B7** | 管理端审批弹窗/驳回/按钮分发无单测 | P2 | 仅 `approval-panel.test` 覆盖加载，未覆盖提交分流 | admin | WP9 |
| **B8** | 管理端无在线表单发起入口 | P3 | 产品定位/职责边界未固化；需求基线 FR-3.18 仍写“移动端在线表单提示请在电脑端发起”与现状冲突 | admin/docs | WP8 |
| **B9** | 移动端发起无本地草稿 | P3 | 与 PC 草稿机制不一致 | app | WP7 |
| **B10** | PC 草稿版本失配仅提示、不阻止 | P3 | 版本失配交互偏弱 | home | WP7 |
| **B11** | `FormRender` 随 `modelValue` 引用变化整表重建；空内容渲染空表单可提交 | P3 | 初始值语义与 empty 策略不严谨 | home/admin/core | WP6 |

### 0.3 目标形态

- **写一致性**：三端「发起」与「办理」写请求统一携带 `Idempotency-Key`（办理写路径再带 `X-Expected-Version`），后端发起与办理均具备「同键重放返回原结果、不同请求复用同键报冲突」的能力，网络抖动/双击不再产生重复实例或重复推进。
- **表单一致性**：审批/办理在线表单在 home 与 admin 均可按字段权限编辑并回填，app 保持只读快照（明确的端职责）；提交前隐藏字段剥离（字段权限隐藏 + 联动隐藏）由 `@mud/workflow/core` 单一函数保证，三端同源。
- **校验一致性**：隐藏的容器/子表单整体不参与校验与不支持字段收集，杜绝「看不到却被拦」。
- **可测试性**：把「发起幂等」「表单渲染公式/校验/上传」「管理端办理分流」「移动端草稿/校验」纳入自动化门禁，防止回归。

### 0.4 四视角验证结论（源码逐项核验）

**产品经理视角**

- B1–B11 **均成立**，证据见 §9；无虚构缺陷。
- **业务链条补漏**：① 管理端 `apply-modal.vue`（申请节点办理，`completeTask`）未纳入原 WP2，已补；② 管理端 `FlowTaskInfo` 类型缺 `taskVersion`（后端 `FlowTaskProjection.cs:31` 已下发 `TaskVersion`），导致调用点无法携带期望版本，已补；③ home `useWorkflowLeave` 每次 `submitAndStart` 都会重新 `save` 业务单再发起，重试同一意图时请求体必须可指纹复现（`businessId` 稳定），已在 WP1-F 补充键复用/换键规则；④ 需求基线 `docs/需求说明-03-工作流.md` FR-3.18 仍写“移动端在线表单提示请在电脑端发起”，与现状 app 已实现在线表单填写发起冲突，WP8 一并修订端职责口径。
- **必要性/最优性**：是。发起幂等复刻已有任务写回执模型（AD-1），前端 meta 复用 `runtime.http` 既有头透传（AD-2），表单编辑复用共享 `WorkflowActionDialog` + `FormRender`（AD-3），联动下沉 core 消除 app 独占实现（AD-4），管理端不新增在线发起 UI 而先固化端职责（AD-5），避免为未确认需求扩散维护面。
- **端职责边界**：在线表单发起＝业务工作台＋移动端；管理端＝配置/监管/办理工作台（业务表单发起由业务页面承载）。app 审批保持只读快照（`preserveFormData: true`）符合移动审批定位。

**系统架构师视角**

- **AD-1 可行但有硬约束**（已写入 WP1-B）：
  1. `FlowTaskWriteCoordinator.Replay<T>` 现用 `(T)(object)Deserialize<JsonElement>` 只适配 `T=object?`；发起返回强类型 `FlowStartVo` 必须改为按 `typeof(T)` 反序列化，且对现有 `object?` 调用保持返回 `JsonElement` 兼容。
  2. 新表必须全套登记：`WorkflowWriteReceiptEntityMappings.cs` 增加 `MapFlowStartWriteReceipt`（为避免触发 `WorkflowStructureArchitectureTests` 对 `WorkflowEntityMappings.cs#Configure` 的 504 行白名单棘轮，应通过现有 `MapFlowTaskWriteReceipt(mappings)` 调用点改为 `MapWriteReceipts(mappings)` 一并调用，不增加 `Configure` 行数）；`UniqueIndexInstaller` 索引清单 + 失败拒绝启动；`StartupDataSynchronizerTests.UniqueIndexTables` 占位表；`FlowEngineSqliteTests.ApplyEngineSchema` 的 `SyncStructure` + 唯一索引 DDL；`FlowFormDataSqliteTests` 的 `SyncStructure`。
  3. `WorkflowModule.cs` 注册 `IFlowStartWriteReceiptStore` 与 `FlowStartWriteCoordinator`；`DiSmokeTests` 会解析 `StartFlowCommand` Handler。
  4. `WorkflowStructureArchitectureTests` 约束：单文件 ≤600 行、单方法有效行 ≤120、单文件 Handler ≤8、表单前缀类（`FlowForm*` / `StartOnlineForm*` / `WorkflowForm*`）不得注入 `WorkflowEngine`。新增协调器与命令处理器避开该前缀注入引擎；`StartOnlineFormFlowCommandHandler` 仅新增注入 `FlowStartWriteCoordinator`，继续经 `IWorkflowInstanceFacade`。
  5. 命令新增参数必须带默认值（`string? IdempotencyKey = null`），保证 AI `StartProcessActionExecutor` 与既有测试的直接构造保持编译兼容。
  6. 回执错误码：同键异请求用 `ErrorCodes.IdempotencyKeyReused`（409 Conflict）；pending / 唯一键竞争用 `ErrorCodes.TaskAlreadyProcessed`（Warn，消息“相同请求正在发起，请稍后重试”）；前端 `classifyStartFailure` 统一落入 other 并透出后端中文文案，不新增错误码。
  7. `form/start` 与 `task/startWorkFlow` 的 `[RepeatSubmit]` 改为 `[RepeatSubmit(UseIdempotencyKey = true)]`：带键交给业务幂等，无键仍保留 Redis 弱防重（原行为不变）。
- **AD-2 无冲突**：`runtime.http.postWithMsg` 已支持 `config` 第三参（`http.ts:473`）；共享 `WorkflowHttpRequestConfig` 已含 `idempotencyKey/expectedVersion`。注意：`admin/src/api/workflow/designer/__tests__/index.test.ts` 对 `executeHandle` 的第三参是精确匹配，新增 config 后需同步断言。
- **AD-3 无冲突**：`WorkflowDetailPanel` 已经由 `use-workflow-task-detail.executionForm` 拿到执行表单，仅缺 `WorkflowTaskActions → WorkflowActionDialog` 透传；`WorkflowActionDialog.submit()` 目前是同步 emit，改 async 后需保持 `busy` 防重与失败保留弹窗。
- **AD-4 需对齐语义**：core 下沉的 `evaluateLinkage` 保持与 app 现实现同语义（同层作用域、单轮求值），后端 `WorkflowFormControlRules.ApplyDeclarativeControls` 仍是最终兜底（支持迭代至不动点与行级）；`stripSubmitFormData` 负责字段权限隐藏 + 联动隐藏剥离 + 公式回填，顺序：权限剥离 → 联动剥离 → 公式回填 → 再按联动与权限剥离（公式只认静态显隐，回填后必须二次剥离，防联动隐藏字段复活）；`app/services/start-form/linkage.ts` 保留 re-export，避免破坏现有导入。
- **AD-5 与需求基线冲突需修订**：`docs/需求说明-03-工作流.md` FR-3.18 文案过时，WP8 同次修订。
- **门禁影响**：OpenAPI 基线需 `-UpdateBaseline` 并人工审查；新表走 CodeFirst；前端 `check:i18n-namespaces`（共享包仅 `core` 命名空间）、`check:component-budgets`、`check:dup`、`check:boundaries`、`check:api-drift` 全部需通过。

**高级程序员视角（重复与冗余）**

- `createStartAttemptId / createStartIdempotencyKey / START_IDEMPOTENCY_PREFIX` 现仅存在于 `app/src/views/start/start-form-logic.ts`；下沉到 `@mud/workflow/core/idempotency.ts`，app 改为 re-export（保留既有导出名以兼容现有单测），home 直接复用，**不新增第三份实现**。
- `evaluateLinkage / matchCondition / isEmptyValue` 从 app 上移 core，app `linkage.ts` 仅 re-export，`validation.ts`/`StartFormNodes.vue`/`start-form-logic.ts` 导入路径继续可用。
- 提交剥离统一到 `stripSubmitFormData`，`FormRender` 与 app `buildSubmitFormData` 不再各写一套 `stripHiddenFields + applyFormulaValues` 编排。
- 管理端幂等键/尝试标识统一用 `@mud/workflow/core` 的 `createTaskAttemptId/createTaskIdempotencyKey`；新增一个组件内小工具（`approval-write.ts`）统一管理按键缓存与 `meta` 组装，避免 4 个弹窗各写一遍。
- 明确**不重复**接入：`terminationTask`、`takeBack`、`jumpTask`、`updateAssignee`、`urgeTask`、`startWorkFlow` 之外的实例管理写端点未接入 `FlowTaskWriteCoordinator`，本次不改其契约，仅 `completeTask / backProcess / claimTask / taskOperation / execute/handle` 透传 meta；`startWorkFlow` 在 admin API 层补可选 meta，供业务页面发起复用。
- 不新增后端抽象程序集/服务定位；仅新增 `FlowWriteFingerprint`（internal static）与 `FlowStartWriteCoordinator` 两个同构件。

**测试视角**

- 原 §6 覆盖了主要路径，但遗漏：① 新表登记引起的既有测试夹具更新（`StartupDataSynchronizerTests`、`FlowEngineSqliteTests`、`FlowFormDataSqliteTests`）；② 既有断言同步（`flow-start-center.test.ts` 的 `startOnline` 单参断言、`use-workflow-leave.test.ts` 仅取第一参、`admin designer/index.test.ts` 的 `executeHandle` 精确三参、`api-resolver.test.ts` 补 `startOnline/startWorkflow` meta 用例）；③ 管理端 `FlowActions/ApprovalModal` 期望版本来源（列表行无 `taskVersion`，需从 `getTaskByTaskId` 详情/`onlyForBtnPermissionTask` 传入）；④ app 隐藏容器校验用例（`runtime-validation` + `collectUnsupportedRequiredFields`）与移动端草稿用例；⑤ core `stripSubmitFormData` 与 `FormRender` 组件测试。均已补入 §6。

---

## 1. 关键架构决策（ADR）

### AD-1 发起幂等与任务写幂等同构：新增发起回执协调器

**决策**：为「发起」引入与 `FlowTaskWriteCoordinator` 同构的回执模型——新增 `FlowStartWriteCoordinator` + `flow_start_write_receipt` 表（按 `UserId + IdempotencyKey` 唯一），覆盖 `form/start`（在线表单发起）与 `task/startWorkFlow`（业务表单发起）两条入口。`StartOnlineFormFlowCommand` / `StartFlowCommand` 增加 `IdempotencyKey` 参数（默认 `null`）；控制器用 `[FromHeader(Name="Idempotency-Key")]` 注入。

**理由**：发起是「生成实例」的最高危写路径，一旦重复即产生两个实例、两笔待办。任务写已有成熟回执模型（`FlowTaskWriteReceipt`，含 `RequestFingerprint` 规范化 + `Replay`），发起复用同构语义可保证跨域一致的心智模型；因项目未发布，可直接新增表与会话，不做兼容。发起时 `taskId` 尚未确定，无法复用按 `taskId` 键的协调器，故独立成 `FlowStartWriteCoordinator`，并把指纹计算抽为 `internal static FlowWriteFingerprint` 供两者共用（**不新增抽象程序集、不引入服务定位**）。

**约束**：
- 回执语义：键经 `FlowTaskWriteCoordinator.NormalizeIdempotencyKey`（trim/空转 null），长度 >128 抛 `DomainException("幂等键不能超过128个字符")`；同键指纹一致且 Completed → 回放 `FlowStartVo`；指纹不一致 → `ErrorCodes.IdempotencyKeyReused`（409）；pending 或唯一键竞争 → `ErrorCodes.TaskAlreadyProcessed`（Warn）；业务失败与回执同事务回滚，不留 Completed。
- 指纹包含 `Operation` 与规范化 `request`（`formStart` 为 `OnlineFormStartBo`，`taskStart` 为 `FlowStartBo`），JSON 对象键排序、数组保序。
- `form/start` 与 `task/startWorkFlow` 使用 `[RepeatSubmit(UseIdempotencyKey = true)]`：无键走既有 Redis 弱防重，带键放行给业务幂等。
- `FlowTaskWriteCoordinator.Replay<T>` 的 `"json"` 分支改为按 `typeof(T)` 反序列化（对 `T=object?` 仍是 `JsonElement`，保持兼容），发起协调器专用 `Replay` 强类型反序列化 `FlowStartVo`。

### AD-2 三端写路径 meta 统一注入，复用 `runtime.http` 既有头透传

**决策**：不新增 HTTP 基础设施。三端在调用写接口时生成并传入 `meta: { idempotencyKey; expectedVersion? }`，由各端 `runtime.http`（共享实现）把 `Idempotency-Key` / `X-Expected-Version` 写入请求头。

- home：办理沿用 `use-workflow-task-actions` 的幂等生成（已完成）；发起链路（`StartFormDrawer` / `use-workflow-leave`）使用 core 的 `createStartIdempotencyKey`。
- app：发起已生成键，后端消费后自动生效；办理已具备，无需改；发起幂等键工具改为 re-export core。
- admin：在 `api/workflow/task/*` 与 `api/workflow/designer/executeHandle` 增加可选 `meta` 形参并透传 `config`，由调用处（`flow-actions.vue`、`approval-modal.vue`、`approval-rejection-modal.vue`、`apply-modal.vue`）生成 `idempotencyKey` 并携带 `expectedVersion`（取 `getTaskByTaskId` 详情返回的 `taskVersion`）。

**理由**：后端与 `runtime.http` 已具备能力，改造面集中在前端调用层，风险最低、可逐端推进。

### AD-3 办理在线表单编辑能力统一：共享 `WorkflowActionDialog` 内嵌可编辑 `FormRender` + 表单句柄

**决策**：`WorkflowActionDialog` 在 `formCustom === 'Y'` 且宿主提供执行表单（`WorkflowExecutionForm`）时，渲染**可编辑** `FormRender`（`disabled=false`，按字段权限），并暴露 `validate/getData/waitForUploads` 句柄；`submit` 前先 `waitForUploads → validate → getData` 覆盖 `formData` 后再 emit。链路：`use-workflow-task-detail` 已有 `executionForm` → `WorkflowDetailPanel` 传入 → `WorkflowTaskActions` → `WorkflowActionDialog`。复用共享 `FormRender` 与 `form-schema` 字段权限，不再让业务自行实现。

**理由**：admin 的 `approval-modal` 已是「`onlineForm.validate() → getData()` 再 `executeHandle`」的正确范式，home 的共享链路只是缺插槽提供者。把「内嵌可编辑表单」做进共享 `WorkflowActionDialog`，一次性把 home 拉齐到 admin 能力，同时消除「声明插槽无人注入」的死链。app 维持只读（`preserveFormData:true`），与移动审批定位一致。

**约束**：编辑表单仍走 `@mud/workflow/core` 白名单校验；字段权限 `hidden/readonly/required` 与发起态同源；提交数据经 AD-4 的统一剥离函数处理；`submit()` 改 async 期间按钮保持 `busy` 不可重复提交，失败保留弹窗。

### AD-4 联动求值下沉 `@mud/workflow/core`，提交隐藏剥离收敛为单一函数

**决策**：

1. 将声明式联动求值 `evaluateLinkage / matchCondition / isEmptyValue`（当前仅存在于 `app/src/services/start-form/linkage.ts`）上移到 `@mud/workflow/core/form-schema/linkage.ts`（纯逻辑、无 UI 依赖），输入同时兼容 app 节点形态（`controlRules`）与原始 rule 节点形态（`control`），app 改为 re-export。
2. 新增 `stripSubmitFormData(data, { permissions, rule })`：先按字段权限 `hidden` 剥离，再按联动隐藏剥离（含容器/行作用域递归），再按公式回填，最后再按权限剥离（防公式回填隐藏字段）；PC 的 `FormRender.getData()/onChange` 与 app 的 `buildSubmitFormData` 统一调用它。

**理由**：B5 的根因是「隐藏」有两个维度（权限、联动），而剥离只认一个；且联动求值器被锁在 app 内导致 PC 无法复用。下沉到 core 后，提交口径真正单一真源，符合 `@mud/workflow/src/core` 禁止依赖 UI 运行时的边界。后端 `WorkflowFormControlRules.ApplyDeclarativeControls` 继续作为最终兜底，前端语义与 app 保持一致（同层单轮）。

### AD-5 管理端「在线表单发起」入口：默认不新增，固化职责边界

**决策**：管理端定位为「配置 / 监管 / 办理工作台」，在线表单发起保持在**业务工作台与移动端**；管理端发起仅保留业务表单路径。本方案不新增 admin 在线表单发起 UI，改为在 `docs/需求说明-03-工作流.md` 明确「在线表单发起的端归属」并修订过时的 FR-3.18（移动端可在线填写发起）。若产品评审确认管理端也需发起，则作为独立增强（WP8-可选）复用 `@mud/workflow/views` 的 `FlowStartCenter` 挂载，禁止另起一套。

**理由**：避免为「可能不需要」的能力扩散维护面；先用基线固化职责，给未来复用留钩子。

### AD-6 未发布即一步到位：允许新增表、调整契约基线，不做兼容层

**决策**：新增 `flow_start_write_receipt` 表由 FreeSql CodeFirst 自动同步；`form/start`、`task/startWorkFlow` 增加 Header 参数导致的 OpenAPI 变更经 `./tools/contract-gate.ps1 -UpdateBaseline` 生成并人工审查 diff 后提交；不保留旧无幂等行为分支、不做灰度开关。

---

## 2. 目标与非目标

### 2.1 目标

1. 三端**发起**具备业务幂等：同一次填写意图重试不产生重复实例（覆盖在线表单与业务表单发起）。
2. 三端**办理**统一携带幂等键，管理端补齐期望版本：重复提交/并发办理被后端回执与 CAS 拦截。
3. home 审批在线表单**可按字段权限编辑**并正确回填；app 只读语义显式化。
4. 提交隐藏字段剥离（字段权限 + 联动）在 core 收敛为单一函数，PC/app 同源。
5. 移动端隐藏容器/子表单**不参与校验**；`FormRender` 初始值/空内容语义严谨。
6. 关键路径单测补齐并可被 `pnpm gate` / `gate.ps1` 守护。

### 2.2 非目标（明确不做）

- 不重写 MIMIC 设计器、form-create 引擎或字段描述符体系。
- 不引入 BPMN/XML/脚本执行；不改变「一个流程定义绑定一张在线表单」。
- 不新增权限码、不改菜单 ID 段、不动种子结构。
- 不为测试新开生产抽象/额外程序集（遵循「不为测试新增抽象」原则）。
- 不新增管理端在线表单发起 UI（默认方案见 AD-5）。
- 不为未接入写协调器的端点（`terminationTask`/`takeBack`/`jumpTask`/`updateAssignee`/`urgeTask`）补幂等。
- 不顺手修无关 warning/格式/重构。

---

## 3. 后端工作包（WP1-B / WP2 无后端改动）

### WP1-B 发起端点接入业务幂等

**新增持久化模型**（`modules/Workflow/Core/Domain` + `Persistence`）：

```
FlowStartWriteReceipt : AuditableEntity
  Id                 long     PK（非 identity）
  UserId             long
  IdempotencyKey     string(128)
  RequestFingerprint string(64)    // SHA256 hex
  Operation          string(32)    // "formStart" | "taskStart"
  ScopeKey           string(128)   // definitionId / flowCode，便于排查
  Status             string(20)    // pending / completed（FlowStartWriteReceiptStatus）
  ResultType         string(16)    // "json"
  ResultJson         string(max)
  CreateBy/CreateDept/CreateTime/UpdateBy/UpdateTime
  唯一键：(UserId, IdempotencyKey) 由 UniqueIndexInstaller 安装
```

**新增/改动文件清单**：

- `Core/Domain/FlowStartWriteReceipt.cs`（含 `FlowStartWriteReceiptStatus.Pending/Completed`）。
- `Core/Application/Ports/IFlowStartWriteReceiptStore.cs`（`GetAsync/AddAsync/CompleteAsync`）。
- `Core/Persistence/FlowStartWriteReceiptStore.cs`（FreeSql，写 `CreateTime/UpdateTime`，`CompleteAsync` 以 `Status == pending` 条件更新，冲突抛 `ConcurrencyConflictException`）。
- `Core/Persistence/WorkflowWriteReceiptEntityMappings.cs`：新增 `MapFlowStartWriteReceipt`（表 `flow_start_write_receipt`，列 `snake_case`，索引 `idx_flow_start_write_receipt_user_time(user_id, create_time)`），并把 `WorkflowEntityMappings.cs:350` 的 `MapFlowTaskWriteReceipt(mappings);` 改为 `MapWriteReceipts(mappings);`（**同一行替换，避免触发 `Configure` 方法 504 行白名单棘轮**），由 `MapWriteReceipts` 依次调用两个映射。
- `Core/Application/Runtime/FlowWriteFingerprint.cs`：`internal static`，提供 `Fingerprint(object payload)` 与 `Canonicalize(JsonNode?)`；`FlowTaskWriteCoordinator` 改为调用它（对外行为不变，现有单测需保持绿）。
- `Core/Application/Runtime/FlowStartWriteCoordinator.cs`：`ExecuteAsync(string? idempotencyKey, string operation, string scopeKey, object request, Func<CancellationToken, Task<FlowStartVo>> write, CancellationToken ct)`；内部 `Replay` 用 `JsonSerializer.Deserialize<FlowStartVo>`；`ICurrentUser.UserId ?? throw NotLoginException`；唯一键竞争由 `DbErrorUtils.IsUniqueViolation` 识别映射稳定错误。
- `Core/Application/Runtime/FlowStartCommands.cs`：`StartFlowCommand(FlowStartBo Body, string? IdempotencyKey = null)`；Handler 注入 `FlowStartWriteCoordinator starts`，核心逻辑抽为私有方法，`operation="taskStart"`、`scopeKey` 取 `FlowCode`（缺省 `DefinitionId` 字符串）；`StartFlowBoValidator` 不变。
- `Core/Application/Forms/FlowFormRuntimeCommands.cs`：`StartOnlineFormFlowCommand(OnlineFormStartBo Body, string? IdempotencyKey = null)`；Handler 注入 `FlowStartWriteCoordinator starts`，现有 `Handle` 体抽为私有 `StartCoreAsync`，`operation="formStart"`、`scopeKey=body.DefinitionId` 字符串；`StartOnlineFormFlowCommandValidator` 不变。
- `WorkflowModule.cs`：注册 `IFlowStartWriteReceiptStore -> FlowStartWriteReceiptStore`、`FlowStartWriteCoordinator`（Scoped）。
- `Api/Controllers/FlowFormController.cs`：`Start` 增加 `[FromHeader(Name = "Idempotency-Key")] string? idempotencyKey`，传 `FlowTaskWriteCoordinator.NormalizeIdempotencyKey(idempotencyKey)`；`[RepeatSubmit]` → `[RepeatSubmit(UseIdempotencyKey = true)]`。
- `Api/Controllers/FlowTaskController.cs`：`StartWorkFlow` 同型改法。
- `framework/MudAdmin.Seeding/UniqueIndexInstaller.cs`：索引清单增加 `("flow_start_write_receipt", StartWriteReceiptUniqueIndex, "user_id, idempotency_key")`，`StartWriteReceiptUniqueIndex = "uk_flow_start_write_receipt_user_key"`；安装失败与 `TaskWriteReceiptUniqueIndex` 一样拒绝启动（消息“流程发起幂等唯一索引安装失败，应用拒绝启动”）。
- 测试夹具同步：`tests/MudAdmin.UnitTests/Install/StartupDataSynchronizerTests.cs` 的 `UniqueIndexTables` 增加占位表；`tests/MudAdmin.Modules.Workflow.Tests/Engine/FlowEngineSqliteTests.cs` 的 `ApplyEngineSchema` 增加 `SyncStructure<FlowStartWriteReceipt>()` 与 `CREATE UNIQUE INDEX IF NOT EXISTS uk_flow_start_write_receipt_user_key ON flow_start_write_receipt(user_id, idempotency_key)`；`tests/MudAdmin.Modules.Workflow.Tests/Persistence/FlowFormDataSqliteTests.cs` 增加 `SyncStructure<FlowStartWriteReceipt>()`。
- `FlowTaskWriteCoordinator.Replay<T>` 的 `"json"` 分支改为 `JsonSerializer.Deserialize(receipt.ResultJson, typeof(T), JsonOptions)`（`object?` 仍得 `JsonElement`）。

**验收要点**：同键重试返回同一 `ProcessInstanceId`；同键不同 `formData`/`title` 返回 409 幂等键复用；无键行为与现状一致；回执与实例同事务，业务失败不留 Completed 回执。

**注意**：`FlowFormController.Start` 的 `[OperLog]` / 鉴权属性保持；AI `StartProcessActionExecutor` 与既有测试的直接构造因默认参数无需修改。

---

## 4. 前端工作包

### WP1-F 发起补幂等键（home + app 复用，app 已具备仅需后端生效）

- **共享核心**（`packages/workflow/src/core/idempotency.ts`）：新增 `START_IDEMPOTENCY_PREFIX = 'mud-workflow:start'`、`createStartAttemptId(random?)`、`createStartIdempotencyKey(definitionId, attemptId)`（键 `mud-workflow:start:${definitionId}:${attemptId}`，≤128）；错误文案使用 `core` 命名空间 i18n（共享包不得引入 app 文案 key）。
- **共享 API 契约**（`packages/workflow/src/core/api-resolver.ts`）：`WorkflowTaskApi.startWorkflow(data, meta?: WorkflowWriteMeta)`；`WorkflowStartApi.startOnline(data, meta?: WorkflowWriteMeta)`；实现中 `client.post(..., createWriteConfig(meta))`。
- **home 发起**（`views/start/components/StartFormDrawer.vue`）：维护 `startAttemptId`（`resetState`/`restart` 与成功提交后重建）；提交传 `meta:{ idempotencyKey: createStartIdempotencyKey(String(item.definitionId), attemptId) }`；`markDirty` 时若已有失败提交或内容已变更则轮换 attemptId（同内容重试复用、内容变更换键）；成功后重建 attemptId。
- **home 业务表单发起**（`views/composables/use-workflow-leave.ts`）：以「流程编码 + 定义 id + 设计修订号 + 表单值签名」缓存一次发起意图的 `idempotencyKey`（失败同值重试复用，值或修订变化换键，成功清除），调用 `api.task.startWorkflow(req, { idempotencyKey })`。
- **app**：`StartFormView.vue` 已生成键并传 `startOnlineForm`，后端消费后自动生效；`start-form-logic.ts` 的 `START_IDEMPOTENCY_PREFIX / createStartAttemptId / createStartIdempotencyKey` 改为从 `@mud/workflow/core` re-export（保留导出名与错误文案兼容现有测试）；核对 `app/src/api/client.ts` `startOnlineForm(payload, meta)` 已写 `config.idempotencyKey`。

**测试**：`flow-start-center.test.ts` 改为断言 `startOnline` 第二参含 `idempotencyKey` 且重试复用/成功换新键；`use-workflow-leave.test.ts` 断言 `startWorkflow` 第二参 `idempotencyKey` 存在且同值重试复用；`api-resolver.test.ts` 补 `startOnline/startWorkflow` meta 透传用例；app `start-form-logic.test.ts` 继续通过。

### WP2 管理端办理补幂等/版本（纯前端，后端已支持）

- `admin/src/api/workflow/task/index.ts`：`completeTask(data, meta?)`、`backProcess(data, meta?)`、`claimTask(taskId, meta?)`、`taskOperation(data, op, meta?)`、`startWorkFlow(data, meta?)` 增加可选 `meta`，透传给 `runtime.http.*` 的 `config`（`idempotencyKey` / `expectedVersion`）。
- `admin/src/api/workflow/designer/index.ts`：`executeHandle(query, body?, meta?)` 透传 `config`（`{ params: query, ...createWriteConfig(meta) }`）。
- `admin/src/api/workflow/task/model.d.ts`：`FlowTaskInfo` 增加 `taskVersion?: null | number`；新增 `WorkflowWriteMeta`（或从 `@mud/workflow/core` 引入类型 `WorkflowWriteMeta`）。
- 管理端新增小工具 `views/workflow/components/approval-write.ts`：封装 `createTaskIdempotencyKey/createTaskAttemptId`（来自 `@mud/workflow/core`）、按 `taskId:action` 缓存键（失败保留、成功清除）、组装 `{ idempotencyKey, expectedVersion? }`；供 4 个弹窗复用。
- 调用处改造：
  - `approval-panel.vue`：已有 `onlyForBtnPermissionTask`（`getTaskByTaskId` 结果，含 `taskVersion`），向 `FlowActions` 透传 `:task-version="onlyForBtnPermissionTask?.taskVersion"`。
  - `flow-actions.vue`：接收 `taskVersion?: null | number`；审批通过/驳回弹窗打开时把 `taskVersion` 传入；`claimTask` / `taskOperation`（transfer/delegate/addSignature/reductionSignature）通过工具携带 meta 与 `taskVersion`。
  - `approval-modal.vue`：`ModalProps` 增加 `taskVersion?`；`handleSubmit` 增加 `submitting` 短路防重；在线表单走 `executeHandle` + meta，业务表单走 `completeTask` + meta。
  - `approval-rejection-modal.vue`：同型携带 meta；在线走 `executeHandle`，业务走 `backProcess`。
  - `apply-modal.vue`：`getTaskByTaskId` 结果保存 `taskVersion`，`completeTask` 携带 `idempotencyKey`（action 用 `approve`，因 `createTaskIdempotencyKey` 白名单只有 approve/reject/claim/transfer/addSignature/reductionSignature；申请节点办理语义等同 approve）与 `expectedVersion`；增加 `submitting` 防重。
- 不改动：`terminationTask`、`takeBack`、`jumpTask`、`updateAssignee`、`urgeTask`、`batchApprove`（后端未接入写协调器）。

**测试（WP9）**：`approval-modal` 提交分流用例（在线表单走 `executeHandle` 且携带 `formData` + meta；普通走 `completeTask` + meta；重复点击只提交一次）、`flow-actions` 权限显隐与动作分发、`approval-write` 键缓存单测、`admin/src/api/workflow/task/__tests__` 与 `designer/__tests__/index.test.ts` 的 meta 透传断言（同步现有 `executeHandle` 精确断言）。

### WP3 审批在线表单编辑贯通（home）

- `WorkflowActionDialog.vue`：新增 prop `executionForm?: null | WorkflowExecutionForm`；当 `task.formCustom === 'Y'` 且存在 `executionForm?.form?.formContent` 时为默认路径，用 `FormRender`（`:disabled="false"`，`:content="executionForm.form.formContent"`，`:model-value="draft.formData"`，`:field-permissions="executionForm.fieldPermissions ?? executionForm.form?.startContext?.fieldPermissions"`）渲染编辑区并绑定 `useTemplateRef` 句柄（`validate/getData/waitForUploads`）；`#form-editor` 插槽仍保留为业务覆盖口子（有插槽时优先）；`submit()` 改 async：先跑现有业务校验，若走默认 `FormRender` 则 `await waitForUploads → validate() → getData()` 覆盖 `draft.formData` 后再 emit；移除“只读快照”误导 Alert（无编辑表单时给明确提示）。
- `WorkflowTaskActions.vue`：新增 `executionForm?: null | WorkflowExecutionForm` prop 并透传给 `WorkflowActionDialog`。
- `WorkflowDetailPanel.vue`：调用 `WorkflowTaskActions` 时传入 `:execution-form="detail.executionForm.value"`。
- 字段权限与只读：`executionForm.fieldPermissions` 可由 `use-workflow-task-detail` 已有数据提供；`disabled` 依 `getTaskActionAvailability` 的 `enabled` 由外层按钮控制。

**验收**：审批节点字段权限为 `editable/required` 时，审批人可填写；提交数据经 `executeHandle` 携带编辑后的 `formData`；`readonly` 字段禁改；`hidden` 字段不出现且不提交。

### WP4 提交隐藏字段统一剥离（core + PC + app）

- core：新增 `form-schema/linkage.ts`（下沉 `evaluateLinkage / matchCondition / isEmptyValue` 与联动状态类型 `FormLinkageState`，输入兼容 `controlRules` 与原始 `control`）与 `form-schema/submit.ts`（`stripSubmitFormData(data, { permissions?, rule? })`），并在 `form-schema/index.ts` 导出。
- `FormRender.vue`：`getData()` 与 `onChange` 改用 `stripSubmitFormData(data, { permissions: props.fieldPermissions, rule: currentRule })`（`currentRule` 取已应用字段权限的 `schema.rule`）；保留公式重算交互。
- app：`services/start-form/linkage.ts` 改为 re-export core 版本（保持 `@/services/start-form` 导出名不变）；`services/start-form/index.ts` 补充导出 core 的函数；`views/start/start-form-logic.ts` 的 `buildSubmitFormData` 改用 `stripSubmitFormData`（保留 `snapshotFormData` 防响应式代理）。
- 移除重复实现，`pnpm check:dup` 通过。

**验收**：联动 `display` 隐藏字段提交前被剥离（PC/app 一致）；字段权限 `hidden` 仍剥离；非隐藏值不受影响；容器/明细行内的联动隐藏按行剥离。

### WP5 移动端隐藏容器校验修复（app）

- `services/start-form/validation.ts`：`walkValidate` 中在计算 `path` 后、进入 `container`/`rows` 分支前先判 `if (node.hidden || linkage[node.field]?.hidden) continue;`。
- `views/start/start-form-logic.ts`：`collectUnsupportedRequiredFields` 同口径修复（隐藏容器/行不递归）。
- `runtime-validation.test.ts` 增加「隐藏 subForm/group 内必填不报错」用例；`start-form-logic.test.ts` 增加「隐藏容器内 unsupported required 不阻断」用例。

### WP6 FormRender 健壮性（home/admin/core）

- `modelValue` 仅作初始值：`rebuild` 仅依赖 `[content, fieldPermissions, disabled]`；新增 `watch(() => props.modelValue, (data) => setData(data ?? {}))`，不再整表重建。
- 空内容策略：`FormRender` 用 `parseFormRule(content, { empty: 'throw', emptyMessage: '该流程尚未配置可填写的表单内容。' })`，与 app 一致；渲染器 `error` 态显示 `Alert` 且 `validate()` 返回 false（不可提交）。
- 测试补齐（WP9）：公式回写防递归、`validate` 失败、`waitForUploads`、空内容提示、`modelValue` 更新不重建（spy `getData/setValue` 或重建计数）。

### WP7 草稿一致性（home + app）

- home：`StartFormDrawer` 在 `draftStale` 时，“继续填写”先进入 `StartDraftPrompt` 的 `confirm` 模式，由用户二选一「按新版本继续 / 清空重填」，不再静默恢复；`StartDraftPrompt` 增加 `mode?: 'confirm' | 'prompt'`（默认 `prompt` 保持现有行为）。
- app：新增本地草稿（纯逻辑模块 `views/start/start-form-draft.ts`，键口径 `mud:${namespace}:start:draft:${definitionId}:${formId}` 或与现有存储前缀一致，仅在线表单生效）；进入表单在详情加载后恢复标题与表单数据（版本失配提示），输入变更防抖保存，提交成功/清空时删除；存储不可用时静默降级。

### WP8（默认：固化端职责；可选：管理端在线发起）

- 默认动作：修订 `docs/需求说明-03-工作流.md` FR-3.18 并补「端职责」小节：在线表单发起＝业务工作台、移动端；管理端＝配置/监管/办理工作台（业务表单发起由业务页面承载）；移动端办理在线表单为只读快照。
- 可选（需产品确认）：在 admin 菜单挂载 `@mud/workflow/views` 的 `FlowStartCenter`，复用 `workflowApiResolver` 与 `openTaskList` 注入；不新写发起 UI。

---

## 5. 跨端契约与门禁影响

| 变更 | 门禁/基线动作 |
|---|---|
| `form/start`、`task/startWorkFlow` 新增 `Idempotency-Key` Header 参数 | `./tools/contract-gate.ps1 -UpdateBaseline` 生成 OpenAPI 基线，人工审查 diff；`frontend pnpm check:api-drift` 复核端点未漂移 |
| 新增 `flow_start_write_receipt` 表 | `WorkflowWriteReceiptEntityMappings.cs` 显式声明；`UniqueIndexInstaller` 登记唯一索引（失败拒启）；`StartupDataSynchronizerTests`/`FlowEngineSqliteTests`/`FlowFormDataSqliteTests` 夹具同步；`WorkflowStructureArchitectureTests` 保持方法/文件行数白名单不变 |
| `WorkflowStartApi.startOnline` / `startWorkflow` 增加 `meta` | 不改路径，`pnpm check:api-drift` 通过；类型经 `@mud/contracts`/`runtime-types` 同步 |
| 新增用户可见文案（草稿二选一、表单空提示、编辑表单提示） | vue-i18n 命名空间归属（`check:i18n` / `check:i18n-namespaces`），共享包只用 `core` 命名空间；app 端禁止 Tailwind 原子类 |
| `WorkflowActionDialog.vue` / `FormRender.vue` 行数增长 | `pnpm check:component-budgets`（SFC 600 / script 250 / 子组件 500 / TS 350），超限拆分 composable 或子组件 |
| 新增测试工程文件 | 后端 `gate.ps1` 自动发现；前端 `test:unit` 递归 |
| 覆盖率 | 后端 Full 覆盖率棘轮（`coverage-thresholds.json` 只升不降）；新增代码需带测 |
| 注释/命名 | `CommentHygiene`（G-1..G-5）、`IdentifierNaming`、`UsingAlias` 保持零违规 |
| 边界 | `packages/workflow/src/core` 新增 linkage/submit 不得依赖 Vue/UI 运行时；共享包不得读 `import.meta.env` 或 `@/` |

---

## 6. 测试与验收

### 6.1 后端测试（WP1-B）

- `FlowStartWriteCoordinatorTests`：同键重放返回同一 `FlowStartVo`（强类型反序列化）；同键不同指纹抛 `IdempotencyKeyReused`（409）；pending 与唯一键竞争映射 `TaskAlreadyProcessed`；无键不登记回执且每次执行；非唯一数据库异常原样抛出；请求指纹排序对象键且保留数组顺序；超长键拒绝。
- `FlowEngineSqliteTests` 增量用例（SQLite 集成）：`form/start` 两次同键仅一个实例、一组待办；`startWorkFlow` 同键同样幂等；同键不同载荷报冲突；业务失败（如校验失败）不落 Completed 回执。
- 现有测试夹具/断言：`StartupDataSynchronizerTests` 占位表、`FlowEngineSqliteTests` 表与唯一索引、`FlowFormDataSqliteTests` 表结构全部同步；既有 `FlowTaskWriteCoordinatorTests` 保持绿。

### 6.2 前端测试

| 工作包 | 用例 |
|---|---|
| WP1-F | `flow-start-center.test.ts`：提交携带 `idempotencyKey`（第二参）、失败重试复用同键、成功换新键；`use-workflow-leave.test.ts`：`startWorkflow` 第二参带键、同值重试复用；`api-resolver.test.ts`：`startOnline/startWorkflow` 透传 meta |
| WP2 | `admin` 新增 `approval-modal.test.ts`：在线表单→`executeHandle`+`formData`+meta；普通→`completeTask`+meta；重复点击只提交一次；`flow-actions` 权限显隐与动作分发、meta/expectedVersion 传递；`approval-write` 工具单测；`api/workflow/task` 与 `designer/index.test.ts` 断言 meta 透传（同步既有 `executeHandle` 断言） |
| WP3 | `WorkflowActionDialog`/`WorkflowDetailPanel` 组件测试：`formCustom=Y` 渲染可编辑 `FormRender`、校验失败阻断、`getData` 回填、插槽覆盖优先 |
| WP4 | core `submit.test.ts`：联动隐藏剥离（根层 + 容器/行）、权限隐藏、公式顺序；`linkage.test.ts`（app 侧 re-export 等价）；`check:dup` 通过 |
| WP5 | `runtime-validation.test.ts`：隐藏 subForm/group 不校验；`start-form-logic.test.ts`：隐藏容器内 unsupported required 不阻断 |
| WP6 | 共享 `FormRender` 测试：公式回写防递归、`validate` 失败、`waitForUploads`、空内容抛提示、`modelValue` 更新不重建（引用 spies） |
| WP7 | home `StartDraftPrompt` 失配确认二选一；app `start-form-draft` 读写/清除/版本失配；`start-form-view.test.ts` 草稿恢复与提交清除 |

### 6.3 端到端验收（发布前 `gate.ps1 -Profile Full` + `pnpm gate`）

1. 在线表单发起：弱网下重试一次，实例只产生 1 个，返回同一实例号。
2. 审批在线表单：审批节点编辑字段 → 提交 → 详情/下一步看到编辑后值。
3. 移动端：隐藏子表单不填可通过提交；上传附件后提交引用正确；草稿退出重进可恢复。
4. 管理端并发：两人同时办理同一任务，后到者收到「任务已被其他操作变更」而非重复推进。

---

## 7. 实施里程碑与顺序

| 里程碑 | 内容 | 依赖 | 出口标准 |
|---|---|---|---|
| **M1** | WP1-B 后端发起幂等 + 契约基线更新 + 夹具同步 | 无 | 后端发起幂等单测/集成绿；`FlowTaskWriteCoordinatorTests` 绿；契约基线与前端 drift 通过 |
| **M2** | WP1-F home/app 发起补键 + WP2 admin 办理补 meta | M1 | 三端发起/办理均带幂等头；相关单测绿 |
| **M3** | WP3 审批表单编辑 + WP4 隐藏剥离下沉 + WP5 移动端校验 + WP6 FormRender | M2 | 组件/核心测试绿；手动验收 §6.3 通过 |
| **M4** | WP7 草稿一致性 + WP8 端职责基线修订 + WP9 测试补齐 | M3 | `pnpm lint && pnpm typecheck && pnpm test:unit`、`gate.ps1 -Coverage` 全绿 |

> 未发布允许并行，但建议先 M1（契约地基）再前端，避免基线反复。

### 7.1 实施状态（2026-12-23 验收复核）

M1–M4 已全部落地：后端 `./tools/gate.ps1`（Fast）与前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿；`docs/需求说明-03-工作流.md` FR-3.18 已按 WP8 修订为「在线表单可在移动端填写并发起」。

本次验收复核额外发现并修复的缺陷（均已在对应工作包内归零）：

- **app 发起失败后修改内容重试不换键**：后端同键异指纹返回 409，用户改内容重试陷入死循环；现按提交内容快照判断，变更换键、同内容复用。
- **`stripSubmitFormData` 公式回填复活联动隐藏字段**：公式只认静态 `display/hidden`，回填后二次联动剥离（WP4 顺序修正）。
- **`collectUnsupportedFields` 未剔除联动隐藏字段**：隐藏的不支持字段仍出现在提示卡；现按作用域求值并随表单值实时重算。
- **admin 流程监控（`admin`）入口缺 `taskVersion`**：`claimTask` 未带期望版本，CAS 失效；现 `admin` 与 `approve` 一并请求任务详情。
- **异步校验窗口无本地 busy 锁**：home `WorkflowActionDialog` 与共享 `StartFormDrawer` 在 `waitForUploads/validate` 期间可连点重复提交；现已提前置忙。
- **幂等回执唯一索引安装失败被吞**：`UniqueIndexInstaller` 声称「拒绝启动」但调用链只记日志；现引入 `CriticalUniqueIndexInstallException` 并放行传播，真正中止启动。
- **冗余清理**：草稿不再写未消费的 `designRevision`；admin 写 meta 类型统一到 `@mud/workflow/core`，`toWriteConfig` 收敛为 `write-meta.ts` 的 `toWorkflowWriteConfig`。

---

## 8. 风险与回滚

| 风险 | 缓解 |
|---|---|
| 发起幂等指纹过于严格（含 formData）导致「改了内容同键重试」被拒 | 前端在内容变更即重建 attemptId / 清空意图（`markDirty` / 值签名变化），保证同键只对应同一意图；失败但未改内容重试复用同键 |
| 迁移基线引入无关 diff | `-UpdateBaseline` 后逐条审查，只接受本次 header/幂等相关变更 |
| 管理端 `taskVersion` 偶发缺失（列表行无版本） | 统一以 `getTaskByTaskId` 详情为准；`approve` 与流程监控 `admin` 入口均已请求（`ApprovalPanel` 的 `taskDetail`/`apply-modal`）；缺失则不传 `X-Expected-Version`（退化为仅幂等） |
| New `flow_start_write_receipt` 唯一索引安装失败 | 属致命错误：安装器抛 `CriticalUniqueIndexInstallException`，`StartupDataSynchronizer`/`ModuleSeedSyncHostedService` 不再吞掉，直接中止启动；测试夹具全部同步占位表/建表 |
| `WorkflowEntityMappings#Configure` 行数白名单棘轮 | 通过替换同一行调用 `MapWriteReceipts(mappings)` 不增行数 |
| FormRender 改造影响发起态 | 发起/审批/只读三态都用同一组件，先补测试再改；保留快照回归用例 |
| 回滚 | 各工作包相互独立；后端幂等表与命令参数可保留（无键即旧行为），前端可按端回退 meta 传参 |

---

## 9. 附录：审查发现 → 代码位置索引

| 编号 | 关键位置 |
|---|---|
| B1 | `packages/workflow/src/views/task/WorkflowActionDialog.vue:211-217`、`WorkflowTaskActions.vue:115-123`、`WorkflowDetailPanel.vue:157-163` |
| B2 | `packages/workflow/src/core/api-resolver.ts:346-364,564-589`、`StartFormDrawer.vue:202-213`、`use-workflow-leave.ts:103-128`；后端 `FlowFormRuntimeCommands.cs:21-102`（实际位于 `Application/Forms/`）、`FlowStartCommands.cs:14-30`、`FlowFormController.cs:124-130`、`FlowTaskController.cs:130-135` |
| B3 | `admin/src/api/workflow/task/index.ts:29-42,131-139,157-169`、`admin/src/api/workflow/designer/index.ts:138-147`、`approval-modal.vue:104-186`、`approval-rejection-modal.vue:107-159`、`flow-actions.vue:292-334,341-355,360-450`、`apply-modal.vue:67-116`、`approval-panel.vue:64,245-254,427-434`；后端 `FlowTaskController.cs:142-147`（已支持头） |
| B4 | `app/src/services/start-form/validation.ts:82-99`、`app/src/views/start/start-form-logic.ts:171-211` |
| B5 | `packages/workflow/src/core/form-schema/permissions.ts:100-114`、`FormRender.vue:152-156`、`app/src/views/start/start-form-logic.ts:152-163` |
| B6/B7 | 测试缺口见 §6.2 |
| B9/B10/B11 | `StartFormView.vue`（无草稿）、`use-start-draft.ts:76-85`、`StartFormDrawer.vue:153-177`、`FormRender.vue:185-193` |
