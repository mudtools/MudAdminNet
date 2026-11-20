# Tasks：仿钉钉工作流设计器 UX 优化（P0 + P1）

> 依据：`docs/specs/workflow-designer-ux/spec.md` + `docs/workflow-designer-ux-gap-and-optimization-plan.md`
> 规则：按 T01→T15 顺序实施；每组完成即跑定向验证；最后统一跑 lint/typecheck/test:unit/build。
> 后端零改动；P2 仅前端占位与禁用说明。

---

## T01 基础设施：模型扩展、人员规则、变量字典、问题分组、草稿、快捷键

- [x] `mimic/model/types.ts`：`FlowIssue.level` 增加 `'info'`；新增 `field?: string`、`branchId?: string`。
- [x] 新增 `mimic/model/person.ts`：`INITIATOR_FLAG = '${initiator}'`、`DEPT_LEADER_FLAG = '#{@spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)}'`、`PERSON_RULES`。
- [x] 新增 `mimic/model/variables.ts`：`SUGGESTED_VARIABLES`（amount/leaveDays/days/hours/leaveType/expenseType/applicantDeptId/applicantUserId）、`variableType`、`variableLabel`、`mergeVariableOptions`。
- [x] 新增 `mimic/model/issues.ts`：`groupIssues(issues)` 返回 `{flow, nodes, conditions, errorCount, warningCount}`；`firstFieldError(issues, stepId, field)`。
- [x] `mimic/model/validate.ts`：为现有问题补 `field`；分支问题补 `branchId`；新增 warning“条件分支未设置默认条件（其他情况）”；错误文案不变。
- [x] `mimic/model/summary.ts`：`permissionFlagLabel` 识别 `DEPT_LEADER_FLAG` → “发起人部门负责人”。
- [x] `mimic/composables/use-flow-document.ts`：新增 `lastSavedAt`（`markSaved` 写入 `Date`）、`snapshot()`。
- [x] 新增 `mimic/composables/use-flow-draft.ts`：`draftKey(id, flowCode)`、`readDraft(key)`、`writeDraft(key, snapshot)`、`clearDraft(key)`。
- [x] `mimic/composables/use-flow-editor.ts`：上下文增加 `issues: ComputedRef<FlowIssue[]>`、`openHandlerPicker?`、`openPanel?`、`closePanel?`。
- [x] `mimic/composables/use-flow-shortcuts.ts`：新增 `copy/paste/duplicate` 处理；`Ctrl/Cmd+D` 阻止默认；输入态仅允许 `Ctrl/Cmd+S`。
- [x] `designer/property/property-format.ts`：新增 `BUTTON_PERMISSION_LABELS`（back 退回/transfer 转办/addSign 加签/reduceSign 减签/delegate 委托/terminate 终止/urge 催办/takeBack 拿回/copy 抄送 等）、`permissionCodeLabel`、`isKnownPermissionCode`。
- [x] 单测：`model/__tests__/issues.test.ts`、`model/__tests__/person.test.ts`、`composables/__tests__/use-flow-draft.test.ts`。

验证：

```powershell
cd frontend/admin
pnpm vitest run --dom src/views/workflow/components/designer/mimic/model
pnpm vitest run --dom src/views/workflow/components/designer/mimic/composables
pnpm typecheck
```

---

## T02 节点卡：NodeCardShell + 发起人/审批人/结束

- [x] 新增 `mimic/components/NodeCardShell.vue`：28px 类型色标题条、内容区、选中环、hover 拖拽手柄/`×`、错误红边/红点、`role=button`、`aria-label`、`data-step-id`、slots `default/actions/title-extra`。
- [x] `ApplicantCard.vue`：改用 Shell；tone `applicant`；标题“发起人”；摘要允许发起人；无删除。
- [x] `ApprovalCard.vue`：改用 Shell；tone `approval`；标题“审批人”；badge `{或签/会签/票签} · N 人`；hover `×` + `Modal.confirm`；空审批人显示“＋ 请选择审批人”，点击 `editor.openHandlerPicker?.(step.id)`；保留标题双击改名；`⋯` 复制/上移/下移；错误 Tooltip。
- [x] `EndCard.vue`：灰色胶囊，语义 token，无操作。
- [x] 组件测试：`components/__tests__/node-card-shell.test.ts`（选中/删除 emit/错误态/空态点击）。

验证：`pnpm vitest run --dom src/views/workflow/components/designer/mimic/components` + `pnpm typecheck`

---

## T03 插入面板：NodePalette + InsertLine

- [x] 新增 `mimic/components/NodePalette.vue`：280px、搜索、分组（人工/分支/自动化）、禁用项 Tooltip、最近使用 3 项、`↑/↓/Enter/Esc`。
- [x] `InsertLine.vue`：Popover 内容改为 NodePalette；实线 + 24px 圆形 `＋`；`aria-label="在第 N 步前插入节点"`；选中后关闭；Esc 关闭。
- [x] `StepList.vue`：移除 AddStepPopover 依赖；Sortable 行为不变。
- [x] 删除 `mimic/components/AddStepPopover.vue`（确认全仓无引用）。
- [x] 组件测试：`components/__tests__/node-palette.test.ts`（分组、禁用、搜索、键盘选择）。

验证：`pnpm vitest run --dom .../components` + `pnpm typecheck`

---

## T04 分支与条件

- [x] `BranchBlock.vue`：改用 NodeCardShell；badge“N 条条件 · 默认条件已/未设置”；添加条件按钮；优先级提示。
- [x] `BranchRow.vue`：标题“条件N + 优先级N”；默认条件灰底“其他条件进入此分支”；默认分支禁止上下移；错误态。
- [x] `MimicDesigner.addBranch`：串行分支新增条件插入到默认条件之前，初值 `eq@@|`；`moveBranch` 保持默认分支最后。
- [x] `BranchPanel.vue`：条件列表显示优先级/默认；删除默认条件二次确认；删除 <2 条退化提示保留。
- [x] `ConditionEditor.vue`：字段 Select（字典 + 自定义变量）+ 业务运算符 + 类型化值控件 + 表达式模式 + 实时预览 + 错误红框。
- [x] 单测：`panels/__tests__/condition-editor.test.ts` 补字段选择/自定义变量/表达式回写。

验证：`pnpm vitest run --dom .../panels` + `pnpm typecheck`

---

## T05 工作台壳：DesignerHeader + 三 Tab

- [x] 新增 `mimic/components/DesignerHeader.vue`：桌面/移动两套布局、三 Tab、保存态、问题计数、撤销/重做、预览、发布、版本、更多。
- [x] 新增 `mimic/panels/FlowAdvancedPanel.vue`：流程监听器、版本/状态只读、下载 JSON、能力边界、表单设计占位说明。
- [x] `FlowPropertiesPanel.vue`：移除流程监听器；保留名称/编码/分类/表单路径；版本只读；空值红框。
- [x] `MimicDesigner.vue`：接入 Header；`activeTab`（basic/flow/advanced）；basic 渲染 FlowPropertiesPanel，advanced 渲染 FlowAdvancedPanel；flow 保持三栏。
- [x] 已发布/无权限时按钮显隐与只读提示。

验证：`pnpm typecheck` + 手工切换三 Tab

---

## T06 属性面板：三段 Tab + 审批人规则 + 按钮权限

- [x] `ApprovalNodePanel.vue` 重构：
  - Header（审批人 · 名称 + 错误数）。
  - Tab `设置审批人`：审批类型 Radio（人工/超时自动通过，复用 ADR-05 确认）、PersonRuleMenu、已选标签、多人审批、票签、驳回。
  - Tab `表单操作权限`：FormPermissionPanel（已知项）+ NodeExtList（未知项折叠）。
  - Tab `高级设置`：节点编码（重复确认）、表单路径、监听器、自定义权限标识、事件只读、扩展属性。
  - 固定 Footer：删除节点（确认）+ 完成。
  - 字段级红框：名称/编码/审批人/票签。
- [x] 新增 `PersonRuleMenu.vue`：指定成员、发起人自己、角色、部门、岗位、部门负责人；emit `pick(tab)` / `add(flag)`。
- [x] 新增 `FormPermissionPanel.vue`：按钮权限业务化分组，未知项不渲染（交给 NodeExtList）。
- [x] `handler-select-modal.vue`：`setData({ selected, tab })` 支持初始页签。
- [x] `MimicDesigner` 提供 `openHandlerPicker(nodeId, tab?)`，中央挂载 HandlerSelectModal，回写 `permissionFlag`。
- [x] 面板内容区滚动、Footer sticky；Drawer 内同样固定。

验证：`pnpm typecheck` + 手工：部门负责人一键添加、按钮权限勾选、删除确认

---

## T07 问题抽屉与保存门禁

- [x] 新增 `ProblemDrawer.vue`：右侧 360px，分组流程/节点/条件，级别图标/文案/路径，点击 `locate`，顶部“重新校验”。
- [x] `MimicDesigner`：问题按钮打开抽屉；`handleLocate` 选中 + 关闭 + `nextTick` 滚动到 `[data-step-id]`；移动端同时开面板。
- [x] 保存按钮：有 error 时 disabled，Tooltip“还有 N 个问题未修复，点击查看”。
- [x] 保存成功顶部显示“已保存 HH:mm:ss”（Header 保存态）。
- [x] 单测：`model/__tests__/issues.test.ts` 覆盖分组与字段查询。

验证：`pnpm vitest run --dom .../model` + `pnpm typecheck`

---

## T08 流程大纲

- [x] 新增 `FlowOutline.vue`：200px、可折叠、错误红点、选中高亮、缩进、点击 emit Selection。
- [x] `MimicDesigner`：桌面 flow Tab 左侧渲染；折叠状态；点击定位并滚动。
- [x] 大纲选择分支条件时使用 `branchId + branchIndex`。

验证：`pnpm typecheck` + 20 节点手工定位

---

## T09 全屏预览 + 节点详情

- [x] `PreviewApprovalCard.vue`：新增 `selectable/selected` props；emit `select(step)`；`status=1` 高亮环。
- [x] `PreviewStepList.vue`、`PreviewBranchBlock.vue`、`FlowPreviewList.vue`：透传 `selectable/selectedId/@select`。
- [x] 新增 `PreviewDetail.vue`：办理人、协作方式、票签、驳回、表单路径、监听器、事件。
- [x] `MimicDesigner`：预览由 Modal 改为全屏 Drawer，左列表 + 右详情；顶部流程名/状态/节点数/展开收起。
- [x] `flow-preview.vue` 现有调用不传新 props，保持兼容。

验证：`pnpm typecheck` + 手工运行态高亮/命中分支

---

## T10 版本下拉与复制

- [x] 新增 `VersionSelect.vue`：`getHisListByKey(flowCode)`；当前勾选；状态/时间；无 flowCode 禁用提示；`canCopy` 控制“以此版本新建”。
- [x] `MimicDesigner`：接入 Header；选择历史版本 → `queryDefById` + `parseDefinition` → 全屏预览（不改当前文档）；复制 → `workflowDefinitionCopy` → 刷新历史取最大 id → emit `open-version(id)`。
- [x] `design.vue`：监听 `open-version`，设置 `definitionId` 并 `router.replace`，`MimicDesigner :key="definitionId"` 重挂载。

验证：`pnpm typecheck` + 手工切换/复制

---

## T11 设计器内发布

- [x] `MimicDesigner`：`canPublish = hasAccessByCodes(['workflow:definition:publish'])`；Header 发布按钮。
- [x] 发布前检查 Modal：error 阻断（点击定位）、warning 确认、发布后不可原地编辑说明；`dirty` 先保存。
- [x] 确认调用 `workflowDefinitionPublish(id)`；成功 `load({ ...document, isPublish: 1 })` 转只读并提示。
- [x] 列表页发布入口保持。

验证：`pnpm typecheck` + 手工发布后只读

---

## T12 本地草稿 + 保存态 + 快捷键

- [x] `MimicDesigner`：打开时读取草稿，与当前文档不同则 `Modal.confirm` 恢复/丢弃；恢复用 `load(doc, { markSaved: false })`。
- [x] 文档深度变化 1s 防抖写草稿；只读不写；保存成功清除。
- [x] Header 保存态绑定 `saving/dirty/lastSavedAt`。
- [x] 快捷键：复制子树、同层级粘贴（新 id）、Ctrl+D 复制、Delete 删除、Esc 关闭面板/抽屉。
- [x] 离开拦截文案提示“已保存本地草稿，可再次进入恢复”。

验证：`pnpm vitest run --dom .../composables` + 手工关闭重开恢复

---

## T13 移动端收敛

- [x] 删除 `watch(selection)` 自动开 Drawer；非桌面通过顶栏“属性”按钮打开。
- [x] Header 移动端仅 `返回/名称/保存`，其余进 `⋯`。
- [x] Sheet 88vh、Header/Footer 固定；选中卡片不打断浏览。
- [x] 375px 无横向滚动；`＋` 常驻可见。

验证：浏览器 375px 手工

---

## T14 新建直达设计器

- [x] `api/workflow/definition/index.ts`：`workflowDefinitionAdd` 返回 `Promise<string>`。
- [x] `process-definition-modal.vue`：`reload(type, id?)`；新增成功回传 id。
- [x] `processDefinition/index.vue`：新增成功且 id 存在 → 直接 `router.push('/workflow/design/index?definitionId=...')`；否则回列表未发布 Tab。
- [x] `design.vue`：`definitionId` 改 `ref` 并监听路由；无 id 时新建弹窗点击“开始设计”调用 `workflowDefinitionAdd`，成功替换路由进入设计器；`MimicDesigner` 加 `:key`。

验证：`pnpm typecheck` + 手工新增直达

---

## T15 P2 占位与能力说明

- [x] NodePalette 抄送人/办理人/自动化/连接器禁用 + Tooltip 原因。
- [x] `DesignerCapabilityDialog` 文案补齐“抄送节点、自动化、模拟运行、字段级权限需后端”。
- [x] 预览与面板不渲染模拟运行/字段权限假入口。

---

## T16 全量门禁与回归

- [x] 本次改动文件 ESLint 0 问题；全量 `pnpm lint` 仍剩 34 个历史错误（均不在本次改动文件内）
- [x] `pnpm typecheck`
- [x] `pnpm test:unit`（305 个用例全绿）
- [x] `pnpm build`
- [x] `grep -r "logicflow" src/views/workflow/components/designer/mimic` 零命中
- [x] 代码级验收清单逐条核对；实时联调项（登录 + 真实流程数据）需后端环境复核

---

## 交付说明模板

实施完成后输出：

1. 已完成任务（T01–T15）与一句话结果。
2. 未做项：P2 后端依赖（抄送人/办理人/自动化/连接器/模拟运行/字段级权限/版本 diff）。
3. 门禁结果：lint/typecheck/test:unit/build 全绿。
4. 遗留风险：条件字段字典为通用变量建议（无在线表单元数据）；本地草稿仅单浏览器。
