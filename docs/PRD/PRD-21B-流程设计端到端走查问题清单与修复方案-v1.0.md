# PRD-21B 流程设计（MimicDesigner）端到端走查：问题清单与修复方案 v1.0

- 走查日期：2026-12-09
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
- 切换页签（v-show）、路由重进、`$forceUpdate()` 三种触发中，只有 `$forceUpdate()` 纠正了渲染 → 属于**子组件渲染订阅未随 document 变更触发**，而非数据错误。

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

**证据**
- `formVersionRequestSeq` 在「挂载后选择表单」全程保持 `1`（仅 immediate 那一次，且当时 formId 为空直接 return）；
- 接口本身正常：`GET /dev-api/workflow/form/900802/versions` 返回 `[{id:"900812", version:"v1", isPublish:1, …}]`；
- 选择后 `bindingKey` 已含 `formId=900802`，说明数据层正确、仅派生 `watch` 未触发。

**影响**
与 P0-1 同源的响应式失效：**一次连续操作内无法完成在线表单绑定**，用户被错误条卡死且无从理解原因。属于阻断级。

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
- 没有「已恢复本地草稿（时间）· 清除」的提示与操作。

建议增加恢复提示条与一键清除；同时在「已发布」只读态下明确"本地草稿仅用于继续编辑，不影响已发布版本"。

### P2-8 发布后的 revision / 版本号表述易混淆

发布后头部显示 `revision 3`，而「版本」入口仍显示 `版本 2`（流程定义当前版本）。建议在发布成功提示与版本抽屉中统一口径：**发布产生新的设计 revision（此例 rev3），流程定义版本号仍为 v2**，并说明二者关系。

---

## 二、Bug 修复方案（对照编号）

### F1（P0-1 + P0-2）修复编辑器上下文的响应式传递

两处问题同源：子组件通过 `provide/inject` 拿到 `editor.document`（Ref）后，其派生 `computed` / `watch` 在 document 变更时未可靠触发。

**建议改法（择一或组合，推荐 A+B）**

- **A. 显式 prop 下发（最稳）**：`MimicDesigner.vue` 给 `FormDesignTab` / `FlowPropertiesPanel` 传入 `:form-binding="document.formBinding"`（必要时附带 `:definition-id`），子组件一律以 `props.formBinding` 作为渲染与加载的唯一数据源：
  - `FormDesignTab`：`const binding = computed(() => props.formBinding)`；模板分支改用该值；
  - `FlowPropertiesPanel`：`watch(() => props.formBinding?.formId, loadVersions, { immediate: true })`，并把 `formVersionId` 的写入改为受控回调（emit 或继续用 commit，但渲染以 prop 为准）。
- **B. 显式深度 source + 强制刷新兜底**：在保留 inject 的前提下，把所有受影响 watch 的 source 写成完整深度表达式（`() => editor.document.value.formBinding?.formId`），并给「表单设计」内容根节点加 `:key="bindingKey"`，在 `bindingKey` 变化时重建受影响分支（当前 `bindingKey` 已存在，可直接复用）。
- **C. 不要在 `v-show` 保活分支上承载强一致要求的编辑器**：对 `activeTab === 'form'` / `'basic'` 使用 `v-if` + KeepAlive 白名单，或对表单页签采用"每次激活重新挂载"，可规避订阅丢失（成本较低，但会丢失页签切换时的局部状态）。

**涉及文件**
- `frontend/admin/src/views/workflow/components/designer/mimic/MimicDesigner.vue`
- `.../components/FormDesignTab.vue`
- `.../panels/FlowPropertiesPanel.vue`

**验收标准**
1. 三种表单类型任意切换后，顶部提示与「表单设计」页签内容**当场一致**；
2. 在「基础设置」保持打开时选择在线表单，版本列表**立即加载**并自动选中首选版本（工作版本 > 已发布 > 首个）；
3. 页面重进（草稿恢复）后同样成立；
4. 保存/发布 payload 与界面一致，不依赖 `$forceUpdate`。

### F2（P1-3）发布预检引导

- `ReleasePanel.vue`：`canPublishNow === false` 时以 Alert/Tooltip 明示「请先执行发布预检」；`isValidated` 过期时提示「设计或表单已变更，请重新预检」；
- `DesignerHeader` / `MimicDesigner`：点击顶栏「发布」后若尚未预检，自动触发一次预检（按钮 loading），或把「发布预检」按钮高亮为 primary；
- 发布成功后给出明确结果提示（本次走查仅见状态变化，无 toast）。

### F3（P1-4）发起返回 taskId 修正

- 后端：排查发起命令处理器返回 taskId 的来源（疑似命令内预生成 id 与落库任务 id 不一致），统一为真实任务 id；
- 前端：`packages/workflow/src/core/api-resolver.ts` 的 `WorkflowOnlineStartResult` 与三端调用方同步语义，禁止当待办 id 使用。

### F4（P2 系列）体验修补

- 顶栏按钮组右对齐 + 溢出收纳（P2-5）；
- 描述符编辑区最小高度/全屏 JSON 编辑（P2-6）；
- 草稿恢复提示条 + 清除（P2-7）；
- 发布文案与版本口径统一（P2-8）。

### 回归测试补充（必做）

- `form-design-tab.test.ts` 增加：binding 在 **ONLINE/BUSINESS/NONE 间切换后断言渲染分支**、`$forceUpdate` 不应用作正确性依据；
- `flow-properties-panel` 增加：**已挂载状态下**改变 `formBinding.formId` 断言版本加载与自动选中；
- 路由级用例：重进页面（草稿恢复）后上述两条仍成立。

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
