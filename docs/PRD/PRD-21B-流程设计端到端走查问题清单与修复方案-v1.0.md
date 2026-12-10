# PRD-21B 流程设计（MimicDesigner）端到端走查：问题清单与修复方案 v1.1

- 走查日期：2026-12-09（v1.0）；方案复评与根因修正：2026-12-09（v1.1）
- 复评方式：在当前代码（含 d6844931 业务表单描述符重构）上以 vitest 挂载完整 MimicDesigner 复现验证，四视角评审结论见 §七
- 走查角色：产品经理（端到端真机走查 + 代码对照）
- 被测版本：管理端 `http://127.0.0.1:5666`（vite dev），后端 `http://127.0.0.1:5000`
- 账号：admin / admin123（系统管理员）
- 被测对象：由 `demo_leave` 复制生成的草稿定义 `definitionId=57400566265417728`（流程编码 `demo_leave`，分类：假勤管理）；在线表单绑定 `900802 / 900812`（采购申请单（演示） v1）
- 结论：**核心链路可跑通（保存 → 预检 → 发布 → 发起 → 待办 → 办理 → 结束），但「表单设计」相关的两处交互缺陷会把用户卡死在绑定环节，需优先修复。**

---

## 一、问题清单（按严重度）

### P0-1「表单设计」页签内容不随表单类型变化刷新（渲染与数据不一致）

**现象**
在「基础设置」把表单类型在 无表单 / 业务表单 / 在线表单 之间切换时，顶部错误横幅能即时反映最新绑定（例如切到在线表单后出现「定义级表单绑定错误：在线表单绑定必须同时指定 formId 与 formVersionId」），但「表单设计」页签内容不更新：

- 切到「在线表单」后，页签仍显示 *「当前为无表单流程。如需表单，请先在『基础设置』切换表单类型。」*，看不到在线表单编码/名称/分类与设计器；
- 反向切换（在线 → 无表单）同样不刷新；
- 页面重进（含 localStorage 草稿恢复后）仍复现；手动触发组件 `$forceUpdate()` 后立刻渲染正确分支。

**证据（浏览器内实测）**
- 同一 `FormDesignTab` 组件实例：`setupState.isOnline === true`、`bindingKey === {"kind":"ONLINE","formId":"900802","formVersionId":""}`，而其 DOM 子树渲染的是 `!isOnline && !isBusiness` 分支（noForm Alert，且没有表单编码/名称输入框）。
- 切换页签（v-show）、路由重进、`$forceUpdate()` 三种触发中，只有 `$forceUpdate()` 纠正了渲染 → 当时判定为「子组件渲染订阅未随 document 变更触发」。

**v1.1 复评修正（根因）**
原诊断不成立：隔离挂载 `FormDesignTab`（mock editor 上下文）时 binding 切换、`watch(bindingKey)` 加载均正常触发。真正的根因是**渲染期抛错中断了整个设计器**：

- `MimicDesigner.vue` 的 `designerPayload` computed 调用 `serializeDocument(document.value)`；「发布设置」页签使用 `v-show` 常驻，其 `:payload="designerPayload"` 在**每次渲染期**求值。
- 切到「在线表单」时 `setFormMode('online')` 写入 `{kind:'ONLINE', formId:'', formVersionId:''}`，`normalizeFormBinding` 判定不合法 → `serializeDocument` 抛 `FlowParseError` → MimicDesigner 渲染函数中途异常 → body 子树渲染中断（实测 DOM 清空、`FormDesignTab`/`FlowPropertiesPanel` 从组件树消失），顶部横幅则由独立的校验 watcher 更新，于是出现「横幅已更新、正文不刷新」的矛盾现象。
- `$forceUpdate()` 能纠正，是因为它强制整体重渲染，并非订阅丢失。
- 实测复现（vitest 挂载完整 MimicDesigner）：切到 ONLINE 空绑定后捕获 1 次 `FlowParseError: 定义级表单绑定错误：在线表单绑定必须同时指定 formId 与 formVersionId`，body DOM 仅剩头部/页签；补全绑定后组件树恢复。

**影响**
用户无法在「表单设计」页签编辑在线表单或业务描述符；错误提示与内容区互相矛盾，误以为系统损坏。属于阻断级体验缺陷。

**复现路径**
1. 进入任意可编辑流程设计器（`/workflow/design/index?definitionId=...`）。
2. 「基础设置」中将表单类型切到「在线表单」。
3. 切到「表单设计」页签 → 内容与顶部错误不符（稳定复现）。

---

### P0-2 已挂载状态下选择在线表单后，「表单版本」不加载、不自动带出

**现象**
在「基础设置」保持打开的情况下，从「在线表单」树中选择表单（如 采购申请单（演示））：

- 绑定 `formId` 写入成功（控件回显、document 中 `formId=900802`）；
- 但「表单版本」下拉始终为空、`formVersionId` 为空、`formVersions=[]`；
- 网络面板中**从未发出** `GET /workflow/form/{id}/versions`；
- 顶部持续报「必须同时指定 formId 与 formVersionId」，用户无法完成绑定。

**规避方式（实测有效）**
把「基础设置」页签切走再切回（触发面板重挂载，`watch(onlineFormId, …, { immediate: true })` 在挂载时执行）→ 版本列表加载并自动选中已发布版本 `900812`。

**证据（v1.0 走查）**
- `formVersionRequestSeq` 在「挂载后选择表单」全程保持 `1`（仅 immediate 那一次，且当时 formId 为空直接 return）；
- 接口本身正常：`GET /dev-api/workflow/form/900802/versions` 返回 `[{id:"900812", version:"v1", isPublish:1, …}]`；
- 选择后 `bindingKey` 已含 `formId=900802`，说明数据层正确、仅派生 `watch` 未触发。

**v1.1 复评修正（根因）**
与 P0-1 同源，但机制是「渲染中断 → 面板卸载 → 死锁」：

1. 选择表单只写入 `formId`，`formVersionId` 由面板内 `watch(onlineFormId, …, { immediate: true })` 拉取版本列表后自动选中；
2. 只含 `formId` 的绑定仍不合法 → `designerPayload` 渲染期抛错 → 「基础设置」面板随渲染中断被卸载，watcher 一并销毁；
3. 面板不重新挂载，`immediate` 分支就不会再执行 → `formVersionId` 永远为空 → 绑定永远不合法 → 渲染永远中断，形成闭环死锁。

实测（vitest 挂载完整 MimicDesigner）：「基础设置」下面板存在（true）→ commit ONLINE 空绑定后出现 1 次渲染错误、面板消失（false）→ 再 commit `formId=900802` 后 `flowFormVersions` 调用次数为 **0**、面板仍不存在 → 直接补全 `formVersionId=900812` 后组件树恢复、`flowFormVersions` 调用 1 次、最终绑定完整。

**影响**
**一次连续操作内无法完成在线表单绑定**，用户被错误条卡死且无从理解原因。属于阻断级。（原「provide/inject 订阅丢失」表述作废。）

**复现路径**
1. 进入设计器「基础设置」（保持在该页签）。
2. 在「在线表单」树中选择任意表单。
3. 观察「表单版本」：为空、无请求、错误条不消除。

---

### P1-3 发布入口缺少引导：未预检时「确认发布」静默禁用

**现象**
点击顶栏「发 布」后自动跳转到「发布设置」页签并展示预检明细（表单绑定、并发哈希等），但「确认发布」按钮处于禁用态——必须先点击「发布预检」。此时：

- 点击禁用的「确认发布」没有任何反馈（无 toast、无提示）；
- 界面没有任何文案说明「请先执行发布预检」。

**证据**
- `ReleasePanel.canPublishNow === false`（未预检），按钮 `disabled`；
- 直接点击后无网络请求、无消息提示；
- 手动点击「发布预检」后 `canPublishNow === true`，再点「确认发布」成功（状态变为 已发布 / revision 3）。
- v1.1 复评：当前代码 `ReleasePanel.publish()` 已有 `message.success`（发布成功有 toast），「无成功反馈」不再成立；剩余问题仅为禁用态缺少原因提示。

**影响**
管理员会判定"发布功能坏了"。属于高频误操作点。

**建议方向**
- 「确认发布」禁用时给出 Tooltip/Alert：「请先执行发布预检」；预检过期（payloadKey ≠ validatedKey）时提示「设计已变更，请重新预检」；
- 或点击顶栏「发布」后自动执行一次预检（按钮 loading），减少一步。

---

### P1-4 在线表单发起接口返回的 taskId 与真实待办 taskId 不一致

**现象**
`POST /workflow/form/start`（在线表单发起）返回：

```json
{ "processInstanceId": "57401281520865280", "taskId": "57401281557565440" }
```

而该实例的真实待办（`GET /workflow/task/pageByTaskWait`）为：

```json
{ "id": "57401281858768896", "instanceId": "57401281520865280", "nodeName": "部门主管审批", "formPath": "900802", … }
```

使用发起返回的 `taskId=57401281557565440` 调 `/workflow/task/completeTask` 或 `/workflow/designer/execute/handle`，均返回 `601 任务不存在或已办理!`。

**影响**
返回值具有误导性；任何按返回 `taskId` 直接跳转待办详情、回显"我的待办"或做催办的调用方都会失败（当前管理端发起中心主要使用 `instanceId`，尚未暴露，但契约定型后风险高）。

**建议方向**
- 后端：发起命令返回**真实落库的任务 id**（或明确返回 `{ instanceId, taskId }` 并保证 taskId 可办理）；
- 前端：`WorkflowStartApi.startOnline` 返回类型与文档同步，禁止把返回 taskId 当作待办 id 使用。

---

### P2-5 顶栏布局：窄宽度下「更多」按钮换行后孤立

顶栏按钮在视口变窄时折行，「更多（⋮）」单独掉到第二行最左侧，视觉上像残留控件。建议按钮组整体右对齐并允许横向滚动/收纳进「更多」菜单。

### P2-6 业务描述符编辑区高度受视口挤压

字段表格与 JSON 编辑区在常规分辨率下需要内部滚动，长列表编辑体验一般。建议最小高度自适应或提供"全屏编辑 JSON"入口。

### P2-7 本地草稿静默恢复，无提示、无清除入口

`localStorage` 键 `workflow-designer:draft:{definitionId}` 会在重进时恢复未保存修改（本次走查中它是"切换未保存却重进仍在"的原因）。属于防丢设计，但：

- 顶部只显示「未保存」，用户可能误以为已保存；
- v1.1 复评：当前代码已有恢复确认弹窗（`restoreDraftTitle/Content` + 「恢复 / 丢弃」，含时间），并非完全静默；剩余增强点是「已恢复草稿」常驻提示条与一键清除。

建议增加恢复提示条与一键清除；同时在「已发布」只读态下明确"本地草稿仅用于继续编辑，不影响已发布版本"。

### P2-8 发布后的 revision / 版本号表述易混淆

发布后头部显示 `revision 3`，而「版本」入口仍显示 `版本 2`（流程定义当前版本）。建议在发布成功提示与版本抽屉中统一口径：**发布产生新的设计 revision（此例 rev3），流程定义版本号仍为 v2**，并说明二者关系。

---

## 二、Bug 修复方案（对照编号）

### F1（P0-1 + P0-2）渲染期序列化容错 + payload 口径统一

**v1.1 复评：原「prop 下发 / 深度 watch / :key 重建」方案不解决根因**（订阅本身未失效），予以作废。两处问题同源于一个机制：

> `designerPayload` computed 在**渲染期**被求值（「发布设置」页签 `v-show` 常驻，`:payload="designerPayload"`），其中 `serializeDocument(document.value)` 对编辑态不完整的 ONLINE 绑定抛 `FlowParseError`，导致 MimicDesigner 整个 body 渲染中断、子树被卸载。

**修订后的 F1 方案（一步到位重构，不做兼容过渡）**

1. **渲染期零抛错**：`MimicDesigner.vue` 将 payload 构建改为容错式——
   - 新增 `payloadError = computed<string>(() => { try { serializePayload(); return ''; } catch (e) { return message; } })` 与 `designerPayload: ComputedRef<DesignerSaveBo | null>`（序列化失败时为 `null`）；
   - 「发布设置」页签的 `:payload` 允许为 `null`；`ReleasePanel` 在 `payload === null` 时禁用「发布预检 / 确认发布」，并展示原因 Alert（文案如「当前定义不完整，无法预检：{错误}」，错误即校验横幅同源 issue），从根上消除「静默禁用」；
   - 序列化口径唯一化：把 `mergeNodeEvents(originalDef, serializeDocument(document))` + `buildFormPayload()` 抽成 `buildDesignerPayload(): DesignerSaveBo`（或返回错误），`designerPayload`、`handleSave`、`applySaveResult` 共用，避免三处重复与口径漂移（当前 `handleSave` 内联了一份，`applySaveResult` 又经 `designerPayload.value.definition` 间接依赖）。
2. **保存路径友好报错**：`handleSave` 已在前置校验（errorIssues / blockingWarning）拦截不完整绑定，仍对 `buildDesignerPayload` 包一层 try/catch，异常时 `notify` 具体原因，不产生未捕获异常。
3. **不改子组件契约**：`FormDesignTab` / `FlowPropertiesPanel` 的 `provide/inject` + `bindingKey` watch 机制保留（复评已证明其本身正确），不做 prop 化改造，避免扩大 diff。
4. **可选加固（低成本，防未来回归）**：给 ReleasePanel 的 `:payload` 绑定加 `v-if="activeTab === 'release'"`？——不建议，会让预检状态随页签切换丢失；保持常驻，仅靠容错。

**涉及文件**
- `frontend/admin/src/views/workflow/components/designer/mimic/MimicDesigner.vue`
- `.../components/ReleasePanel.vue`

**验收标准**
1. 三种表单类型任意切换（含切到在线表单但未选表单 / 已选表单未带出版本）时，渲染**零异常**，顶部提示与「表单设计」页签内容**当场一致**；
2. 在「基础设置」保持打开时选择在线表单，版本列表**立即加载**并自动选中首选版本（工作版本 > 已发布 > 首个）；
3. 页面重进（草稿恢复）后同样成立；
4. 保存/发布 payload 与界面一致，不依赖 `$forceUpdate`；`handleSave` 对不完整绑定给出可读错误而非崩溃；
5. 新增回归用例覆盖：不完整 ONLINE 绑定下挂载设计器无渲染错误、面板不卸载、版本加载链路畅通。

### F2（P1-3）发布预检引导

- `ReleasePanel.vue`：按禁用原因分流提示——未预检时「请先执行发布预检」；预检过期（`payloadKey ≠ validatedKey`）时「设计或表单已变更，请重新预检」；`payload === null`（F1 引入）时展示序列化失败原因；上述提示统一用 Alert 呈现，避免静默禁用；
- `MimicDesigner.handlePublish`：点击顶栏「发布」跳转到「发布设置」后，若 `payload` 可用且未预检/预检过期，自动触发一次预检（按钮 loading），减少一步操作；
- 发布成功 toast 已存在（`message.success`），无需重复添加；仅确认文案与 revision/版本口径（P2-8）联动。

### F3（P1-4）发起返回 taskId 修正

- 后端（`FlowFormCommands.cs` `StartOnlineFormFlowCommandHandler`）：当前实现把**已完成**的申请任务 id 当作 `FlowStartVo.TaskId` 返回（`applyTask?.Id`）。改为：完成申请任务后**重新查询实例待办**（`GetTasksAsync` 只含运行中任务，已完成任务已迁出到 `flow_his_task`），返回首个真实可办理任务的 id；同步修正 `FlowStartVo.TaskId` 注释（「申请节点待办 id」→「发起后首个真实待办 id」）；
- 契约：OpenAPI schema 不变（类型未动），ContractTests 基线无需变更；仅注释文案更新；
- 前端：`WorkflowOnlineStartResult.taskId?` 语义标注为「发起后首个待办任务 id」，`api-resolver.ts` 已有透传逻辑保持不变；三端调用方当前只用 `instanceId`，需在评审记录中明确禁止使用返回 taskId 直接跳转（本仓库三端暂无此用法）。

### F4（P2 系列）体验修补

- 顶栏按钮组右对齐 + 溢出收纳（P2-5）；
- 描述符编辑区最小高度/全屏 JSON 编辑（P2-6）；
- 草稿恢复提示条 + 清除（P2-7）；
- 发布文案与版本口径统一（P2-8）。

### 回归测试补充（必做，v1.1 修订）

- `mimic/__tests__` 新增**完整设计器**用例（将本轮复现脚本转为正式回归）：
  - 切换到 ONLINE 空绑定 / 仅 formId 的非法编辑态时，`config.global.config.errorHandler` 零捕获、body 不空白、`FormDesignTab`/`FlowPropertiesPanel` 保持挂载；
  - 「基础设置」保持打开时写入 `formId`，断言 `flowFormVersions` 被调用且 `formVersionId` 自动选中首选版本（工作 > 已发布 > 首个）；
- `release-panel.test.ts` 增加：`payload` 为 `null`（F1 容错态）时预检/发布禁用并展示原因；未预检禁用态提示「请先执行发布预检」、过期提示「请重新预检」；
- `form-design-tab.test.ts` 保留现有分支用例；`$forceUpdate` 不作为任何断言依据；
- 后端：`MudAdmin.Modules.Workflow.Tests` 增加 sqlite 用例，断言 `StartOnlineFormFlowCommand` 返回的 `TaskId` 等于发起后实例的真实待办（`GetTasksAsync` 首条），且该 id 可成功办理；
- 路由级用例（重进草稿恢复）成本高，暂以完整设计器用例中模拟 `readDraft` 恢复路径代替，不新开路由测试。

---

## 三、功能完善方案（产品能力缺口）

1. **发布向导化**：把「预检清单」升级为可视化检查项（表单状态、权限、办理人完整性、监听器、条件表达式），支持一键"预检并通过"；发布结果给出 diff 摘要（复用 VersionDiffDrawer）。
2. **在线表单选择器增强**：支持关键字搜索（当前树需逐层展开）、显示表单编码/版本/状态/最近更新时间、记录最近使用、支持"从表单库带入并创建草稿"。
3. **绑定缺失的分流引导**：现有"缺描述符"三动作引导扩展到"缺 formVersionId""route 未登记"等场景，提供一键跳转/切换。
4. **保存反馈分级**：区分"本地草稿已保存（防丢）"与"服务端已保存 revision N"，并强化 Ctrl/Cmd+S 的可见性；发布后再提示"修改需复制新版本"。
5. **错误条可操作化**：顶部错误条点击后定位到对应页签/字段（部分已实现 anchor，扩展到全部 issue）。
6. **多语言完备性**：本轮走查未发现新的缺键，但建议将 `pages.workflow.mimic.*` 纳入 CI 键集比对（中英一致性门禁）。

---

## 四、本次走查已验证可用的链路

| 环节 | 结果 |
| --- | --- |
| 登录 / 菜单 / 流程定义列表 / 复制生成草稿 | ✅ |
| 业务表单：填充示例、添加字段、校验、保存（revision 1） | ✅ |
| 表单类型切换（business → 无表单 有确认弹窗并清空描述符；→ online 触发定义级错误条） | ✅（但伴随 P0-1） |
| 在线表单保存（revision 2） | ✅ |
| 发布预检 → 确认发布 → 已发布（revision 3）只读 | ✅ |
| 在线表单发起（`POST /workflow/form/start`） | ✅ 返回 instanceId |
| 待办生成（`pageByTaskWait` 出现"部门主管审批"，formPath=900802） | ✅ |
| 在线表单办理（`POST /workflow/designer/execute/handle` + formData） | ✅ 流程结束（finish），表单数据写入流程变量 `formData` |

## 五、未覆盖 / 受限项

- 业务工作台（`http://127.0.0.1:5667`）与移动端未启动，三端发起中心 UI（共享 `StartFormDrawer` / 发起页）未能真机走查；本次通过后端接口等价验证了发起与办理契约。
- 业务表单模式下的 JSON 导入（含 `route` 存储态拒绝、非法 JSON 提示）依据代码与既有用例确认，未在本轮重复真机操作。
- 高并发/幂等、多标签页冲突未覆盖。

## 六、处理建议顺序

1. F1（P0-1/P0-2）——阻断绑定主流程，优先修复并补回归测试；
2. F3（P1-4）——契约定型问题，越晚改成本越高；
3. F2（P1-3）——影响所有发布用户，改动小；
4. F4 与功能完善按迭代排期。

---

## 七、四视角方案评审结论（v1.1）

### 7.1 产品经理视角

| 问题 | 真实性 | 必要性 | 结论 |
| --- | --- | --- | --- |
| P0-1 / P0-2 | ✅ 属实（当前代码稳定复现） | 阻断绑定主流程 | 优先修复；根因修正后方案改为「渲染期容错」，比原 prop 化方案改动更小、更治本 |
| P1-3 | ✅ 禁用无提示属实；「无成功 toast」不属实（已有 `message.success`） | 高频误操作点 | 保留修复，按 F2 修订版实施 |
| P1-4 | ✅ 属实（代码级确认返回已完成申请任务 id） | 契约定型风险 | 保留，按 F3 修订版实施 |
| P2-5 / P2-6 / P2-8 | ✅ 属实（体验类） | 非阻断 | 按 F4 排期 |
| P2-7 | ⚠️ 部分过时：已有恢复确认弹窗（含时间、丢弃入口） | 低 | 降级为「已恢复草稿提示条」增强 |

**业务逻辑完整性**：F1 修复后，「在线表单」编辑路径为 选表单 → 自动带出精确版本 → 保存 → 预检 → 发布，链路自洽；发布预检引导（F2）补足「未预检不可发布」的显式反馈；F3 使发起返回值语义与待办中心一致。
**是否最优解**：在原方案与复评方案之间，复评方案（渲染期容错 + payload 口径统一）以更小 diff 覆盖 P0-1/P0-2 的共同根因，且顺带消除「静默禁用」（与 F2 天然衔接），判定为当前能力下的最优解。

### 7.2 系统架构师视角

- **前后端闭环**：P0 修复后前端编辑态不再产生非法中间态外泄；后端 `validateDocument`/`serializeDocument` 的严格语义（结构损坏即抛错）保持不变——容错只发生在**展示层 computed**，不放宽领域解析器，边界正确。
- **F3 闭环**：`StartOnlineFormFlowCommandHandler` 在 `CompleteAsync` 之后重新查询运行中任务再返回，与「已完成任务迁出 `flow_task`」的持久化模型一致；`FlowStartVo.TaskId` 注释同步更新，接口契约类型不变（OpenAPI schema 无 diff）。
- **兼容性**：项目未发布，无历史数据/过渡方案负担；前端 `WorkflowOnlineStartResult.taskId?` 透传语义变化对三端现有调用方（仅用 `instanceId`）零影响。
- **模块范式**：改动集中在 admin 视图层与 Workflow 应用层，不新增跨层依赖；payload 构建收敛为单一函数符合「序列化口径唯一」原则。

### 7.3 高级程序员视角（重复与冗余排查）

- `designerPayload` 每次渲染都执行 `mergeNodeEvents + serializeDocument`（重计算），且 `handleSave` 内联重复同一构建、`applySaveResult` 反向依赖 `designerPayload.value.definition`——三处口径漂移风险，F1 第 1 条已收敛为单一 `buildDesignerPayload`。
- `FormDesignTab` 与 `FlowPropertiesPanel` 各自 watch bindingKey/onlineFormId 属职责不同（前者载表单结构、后者载版本列表），非冗余，保留。
- 顶部校验 watcher 与 `designerPayload` 容错后共用同一错误源（validate issues），ReleasePanel 的 `payload === null` 提示直接引用该源，避免第二套文案。
- 未发现其他功能重复；`form-design-tab.test.ts` 既有 BUSINESS 分支用例保留。

### 7.4 质量保障视角（可落地测试方案）

- 复现脚本已验证可行：vitest + happy-dom 挂载完整 `MimicDesigner`，通过 `errorHandler` 收集渲染异常、以 `findComponent` 断言子树存活、以 mock 调用次数断言请求链路——转为正式回归用例成本低（见 §二回归测试补充）。
- 后端 sqlite 测试体系（`FlowEngineSqliteTests`）可直接断言 `start.TaskId` 与真实待办一致，无需 Docker。
- 门禁：admin `lint/typecheck/test:unit` + `@mud/workflow` 单测 + 后端 ArchTests / ContractTests / Modules.Workflow.Tests；ContractTests 预期零 diff（若 XML 注释进入 OpenAPI 描述需同步基线，实施时验证）。
- 风险点：F1 改动 ReleasePanel props 契约（`payload` 可空），需同步 `release-panel.test.ts` 既有用例；已在回归清单中覆盖。

### 7.5 评审结论

按 F1 → F3 → F2 → F4 顺序实施；F1/F3 为本轮必须交付项，F2 随 F1 的 `payload === null` 提示一并落地，F4 中 P2-7 降级、其余按迭代排期。

---

## 八、实施记录（v1.1 已全部完成）

| 阶段 | 落地内容 | 关键文件 |
| --- | --- | --- |
| F1 | `buildDesignerPayload` 单一构建函数；渲染期序列化容错（`designerPayloadState`/`payloadError`），ReleasePanel 接收可空 payload 与 `payloadError`；发布前自动预检（`autoValidate`） | `MimicDesigner.vue`、`ReleasePanel.vue`、`mimic.json`（zh/en） |
| F3 | `StartOnlineFormFlowCommandHandler` 在 `CompleteAsync` 后重查运行中任务返回真实待办 id；`FlowStartVo.TaskId` 注释更新 | `FlowFormCommands.cs`、`FlowEngineDtos.cs` |
| F2 | ReleasePanel 未预检/预检过期/载荷不可构建三类显式 Alert，禁用态给出原因 | `ReleasePanel.vue`、`mimic.json`（zh/en） |
| F4 | P2-5 顶栏操作区单行右对齐 + 横向滚动收纳（隐藏滚动条）+ revision Tooltip；P2-6 描述符 JSON 全屏编辑入口（主区/弹窗同源文本）并提高默认行数；P2-7 已恢复草稿提示条 + 一键「清除草稿」（保存/发布后自动消失）；P2-8 发布成功 toast、发布面板与版本抽屉统一 revision/版本号口径 | `DesignerHeader.vue`、`BusinessDescriptorEditor.vue`、`MimicDesigner.vue`、`VersionSelect.vue`、`ReleasePanel.vue`、`mimic.json`（zh/en） |

**F3 连带修正**：`FlowEngineSqliteTests.在线表单办理失败_单据投影保持原值` 原用发起返回的申请任务 id 直接办理；语义修正后该断言前提已过时，改为切换到真实待办的办理人（SpelLeader/106）再验证越权字段被拒——属一步到位重构，无过渡兼容代码。

**新增回归**：
- 前端 `designer-payload.test.ts`（P0-1/P0-2：不完整绑定不中断渲染、选表单立即加载版本）、`release-panel.test.ts`（+3 预检引导用例）、`business-descriptor-editor.test.ts`（+1 全屏编辑）、`designer-header.test.ts`（+1 顶栏布局）；
- 后端 `在线表单发起_返回运行中真实待办id且申请任务已完成迁出`（sqlite）。

**门禁结果（本地实跑）**：
- 前端 `pnpm lint` 退出码 0（0 error / 119 既有 warning）；`pnpm test:unit` 全 workspace 退出码 0（admin 684、workflow 294、app 359、home 112、core 218、foundation 156 等全过）；`pnpm typecheck` 全量通过——原记录中 admin `knowledge-chunks-drawer.vue` 引用契约不存在字段 `parentContent` 的基线缺口（伴随 `pages.system.aiKnowledge.parentLabel` 中英键缺失）已于 2026-12-10 验收中修复：模板改用契约既有 `parentKey` 展示父块键，zh/en 语言包补齐 `parentLabel`，Prettier 校验通过。
- 后端 ArchTests 97×2、ContractTests 140×2（OpenAPI 零 diff）、UnitTests 1737（5 跳过）×2、Modules.Demo.Tests 27×2、Modules.Workflow.Tests 989（net10 全量；新增用例双 TFM）、离线 IntegrationTests 过滤集 311×2，全部通过。
