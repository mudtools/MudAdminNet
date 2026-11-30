# Spec：仿钉钉工作流设计器 UX 优化（P0 全量 + P1 全量）

> 2026-11-29 替代说明：本文的 MIMIC、节点、节点 `ext`、已发布只读与安全约束继续有效；「表单设计仅占位」「后端零改动」「三 Tab」边界已被 `docs/workflow-form-process-integration-plan.md` v2.0 替代。融合范围以该文档的统一工作台、字段描述符、精确版本和 revision 契约为准。

> 状态：待批准
> 定位：仿钉钉工作流设计器 UX 的最终设计规格（P0 + P1），本文为唯一口径。
> 范围：`frontend/admin/src/views/workflow`，重点 `components/designer/mimic/**` 与 `processDefinition/**`
> 交付口径：P0 全部 + P1 全部；P2 只做前端类型/禁用占位/说明，**不实现抄送人、办理人、自动化/连接器、模拟运行、字段级权限**；后端零改动。

---

## 1. 目标与验收

### 1.1 目标

把当前「结构正确的列表编辑器」升级为「流程配置工作台」：

1. 工作台闭环：基础设置 / 流程设计 / 高级设置三 Tab，设计器内改基础信息、看版本、发布。
2. 节点可扫读、可一步操作：类型色标题条、hover `×`、空审批人一键选人、内联错误。
3. 配置业务化：审批人规则分组（指定成员/发起人自己/角色/部门/岗位/部门负责人）、条件字段选择器、表单按钮权限分组。
4. 错误就地修复：字段红框 + 卡片红边 + 右侧问题抽屉，保存/发布前置阻断。
5. 误关可恢复：本地草稿、保存态、快捷键、复制粘贴、流程大纲。

### 1.2 量化验收

| 指标 | 目标 |
|---|---|
| 新建到进入设计器 | 1 次跳转（列表新增成功直达） |
| 删除节点 | 1 次点击 + 1 次确认 |
| 空审批人配置 | 卡片内 1 次点击直接打开人员选择器 |
| 错误定位 | 问题抽屉 1 次点击定位并滚动 |
| 发布 | 设计器内「发布 → 确认」 |
| 条件配置（金额 > 1000） | 字段选择器完成，无需手输变量名 |
| 375px | 无横向滚动，顶栏仅 返回/名称/保存，其余进 `⋯` |
| 暗黑 | 卡片标题条、状态色、面板边框正常 |

---

## 2. 不可变约束

- 不改后端契约与接口；`DefJson / NodeJson / SkipJson` 字段名、`nodeType 0-5`、`permissionFlag`（`@@`、`${initiator}`、`role:/dept:/post:`）、`nodeRatio`（`0/100/passCount=/rejectCount=/spel@@`）、`skipCondition`（`gt@@amount|1000`、`spel@@`、空=其他情况）、`anyNodeSkip` 全部保持。
- 不恢复画布/缩放/LogicFlow；不引入新依赖；拖拽继续用 `useSortable`。
- 属性面板保持「即时写回 + 撤销」，不引入「取消/保存」双事务；“完成”只做收口。
- 不新增在线表单设计器；表单设计入口只做占位说明。
- 文案、注释、日志用中文；颜色用语义 token 或节点色变量，禁止硬编码白底黑字。
- 已发布定义仍只读；发布后不可原地编辑。

---

## 3. 目标架构

### 3.1 工作台布局

```
MimicDesigner
├── DesignerHeader（返回/名称/状态/保存态/Tabs/版本/问题/撤销重做/预览/发布/更多）
├── Tab: basic      → FlowPropertiesPanel（名称/编码/分类/表单路径/版本）
├── Tab: flow       → [FlowOutline 200px] [FlowColumn 640px] [属性栏 360px / Drawer]
└── Tab: advanced   → FlowAdvancedPanel（流程监听器/版本信息/JSON 下载/能力边界）
```

- ≥1280px：大纲 + 流程列 + 常驻属性栏；1024–1279px：流程列 + 覆盖式侧栏；<768px：流程列 + 底部 Sheet。
- 预览改为全屏 Drawer（移动端全屏），左流程列表 + 右节点详情。

### 3.2 状态归属（不引入 Pinia）

| 状态 | 归属 |
|---|---|
| 文档/撤销/脏标记/最后保存时间 | `useFlowDocument` |
| 选中对象 | `useFlowSelection` |
| 节点/分支编辑动作 | `MimicDesigner` → `provide(FLOW_EDITOR_KEY)` |
| 面板打开、Tab、大纲折叠、版本、发布弹窗、预览选中 | `MimicDesigner` 页面级 `ref` |
| 本地草稿 | `use-flow-draft.ts`（localStorage） |

### 3.3 新增编辑器上下文能力

`FlowEditorContext` 增加（全部可选，避免破坏既有调用）：

```ts
issues: ComputedRef<FlowIssue[]>;
openHandlerPicker?: (nodeId: string, tab?: string) => void;
openPanel?: () => void;
closePanel?: () => void;
```

---

## 4. 文件级变更清单

### 4.1 新增

| 文件 | 导出 / Props / Emits | 职责 |
|---|---|---|
| `mimic/components/DesignerHeader.vue` | props：`name, dirty, saving, disabled, issues, lastSavedAt, mobile, activeTab, canUndo/canRedo, canPublish, canCopy, flowCode, currentId, isPublish, showOutline, outlineCollapsed`；emits：`back, update:name, update:activeTab, undo, redo, preview, save, publish, open-problems, version-select, version-copy, download-json, toggle-outline` | 顶栏 + 三 Tab + 保存态 + 发布/版本/更多；移动端收敛 |
| `mimic/components/NodeCardShell.vue` | props：`tone('applicant'\|'approval'\|'cc'\|'condition'\|'automation'), title, summary?, badge?, selected?, disabled?, error?, removable?, dataId?, showHandle?, expanded?, toggleable?`；emits：`select, remove, toggle, dblclick, empty-click`；slots：`default, actions, title-extra` | 统一卡片壳：28px 类型色标题条、hover `×`、选中环、错误红边/红点、键盘可达 |
| `mimic/components/NodePalette.vue` | props：`allowParallelBranch?, disabled?`；emits：`select(InsertKind), close` | 280px 分组插入面板：搜索、最近使用、禁用项 Tooltip、↑/↓/Enter/Esc |
| `mimic/components/FlowOutline.vue` | props：`document, issues, selection, collapsed?`；emits：`select(Selection), toggle` | 左侧大纲：发起人/节点/分支/结束，错误标记，点击定位 |
| `mimic/components/ProblemDrawer.vue` | props：`open, issues`；emits：`close, locate(FlowIssue), revalidate` | 右侧问题抽屉：流程/节点/条件分组、级别图标、路径、定位 |
| `mimic/components/VersionSelect.vue` | props：`flowCode?, currentId?, canCopy?`；emits：`select(id), copy(id)` | 版本下拉：历史版本、状态、当前勾选、以此版本新建 |
| `mimic/components/PersonRuleMenu.vue` | props：`disabled?, selected?`；emits：`add(flag), pick(tab?)` | 审批人快捷规则：指定成员/发起人自己/角色/部门/岗位/部门负责人 |
| `mimic/panels/FormPermissionPanel.vue` | props：`items: ChildNodeVo[], modelValue: Record<string, any>, disabled?`；emits：`update:modelValue` | 按钮权限业务化分组；只渲染已知项，未知项交给 NodeExtList |
| `mimic/panels/FlowAdvancedPanel.vue` | 无 props | 流程监听器、版本信息、JSON 下载、能力边界、表单设计占位 |
| `mimic/composables/use-flow-draft.ts` | `draftKey, readDraft, writeDraft, clearDraft` | 本地草稿读写（含时间戳） |
| `mimic/model/variables.ts` | `SUGGESTED_VARIABLES, variableType, variableLabel, mergeVariableOptions` | 条件字段字典与类型推断 |
| `mimic/model/person.ts` | `INITIATOR_FLAG, DEPT_LEADER_FLAG, PERSON_RULES` | 审批人规则存储值常量化 |
| `mimic/model/issues.ts` | `groupIssues, firstFieldError` | 问题分组与字段级错误查询 |
| `mimic/preview/PreviewDetail.vue` | props：`document, step?` | 预览右栏节点详情（办理人/协作/票签/驳回/表单/监听器/事件） |

### 4.2 修改

| 文件 | 变更 |
|---|---|
| `mimic/MimicDesigner.vue` | 工作台壳：`DesignerHeader`、三 Tab、大纲、问题抽屉、全屏预览、草稿、发布、版本、中央人员选择器、`openPanel/openHandlerPicker` 上下文、快捷键复制粘贴、移动端不自动弹面板 |
| `mimic/components/ApplicantCard.vue` | 改用 `NodeCardShell`，发起人深蓝标题条，摘要“谁可以发起”，无删除 |
| `mimic/components/ApprovalCard.vue` | 改用 `NodeCardShell`：标题条、badge（或签/会签/票签 + N 人）、hover `×`（二次确认）、空态“＋ 请选择审批人”直接开选择器、标题内联改名、`⋯` 复制/上下移、内联错误 |
| `mimic/components/BranchBlock.vue` | 改用 `NodeCardShell`：标题“条件分支/并行分支/包含分支”、badge“N 条条件 · 默认条件已/未设置”、添加按钮、优先级提示 |
| `mimic/components/BranchRow.vue` | 标题“条件N + 优先级N”，默认条件置灰、显示“其他条件进入此分支”；默认分支禁止上下移；错误态 |
| `mimic/components/EndCard.vue` | 保持灰色胶囊，语义 token 对齐 |
| `mimic/components/InsertLine.vue` | 改用 `NodePalette`；实线连接线 + 24px 圆形 `＋`；hover 高亮；`aria-label="在第 N 步前插入节点"` |
| `mimic/components/StepList.vue` | 沿用 Sortable；删除对 `AddStepPopover` 的引用；`allowInsertAfter` 规则不变 |
| `mimic/panels/ApprovalNodePanel.vue` | 三段 Tab（设置审批人/表单操作权限/高级设置）+ Header 错误数 + 固定 Footer；审批类型（人工/超时自动通过）；PersonRuleMenu；字段级红框；手工标识移入高级；集成 `FormPermissionPanel`、保留监听器/扩展属性/事件只读 |
| `mimic/panels/FlowPropertiesPanel.vue` | 移除流程监听器（移至高级设置）；保留名称/编码/分类/表单路径；增加版本只读信息与回显；名称/编码空值红框 |
| `mimic/panels/BranchPanel.vue` | 条件列表显示优先级与默认条件；新增条件插入到默认条件之前；删除默认条件二次提示；删除 <2 条退化提示保持 |
| `mimic/panels/ConditionEditor.vue` | 字段选择器（字典 + 自定义）、业务化运算符、类型化值控件、表达式模式、实时预览、错误红框 |
| `mimic/model/types.ts` | `FlowIssue` 扩展 `field?`、`branchId?`；`level` 增加 `'info'`（本期不产生 info） |
| `mimic/model/validate.ts` | 为问题补充 `field/branchId`；新增警告“条件分支未设置默认条件”；不改变既有错误文案 |
| `mimic/model/summary.ts` | 审批人标签支持部门负责人/发起人自己可读文案 |
| `mimic/composables/use-flow-document.ts` | 增加 `lastSavedAt`、`snapshot()`；`markSaved()` 记录时间 |
| `mimic/composables/use-flow-editor.ts` | `FlowEditorContext` 增加 `issues/openHandlerPicker/openPanel/closePanel` |
| `mimic/composables/use-flow-shortcuts.ts` | 增加 `Ctrl/Cmd+C/V/D`；输入态豁免 |
| `mimic/preview/FlowPreviewList.vue` | 全屏布局适配；`selectable/selectedId`；向父级 emit `select(step)` |
| `mimic/preview/PreviewStepList.vue` | 透传 `selectable/selectedId/@select` |
| `mimic/preview/PreviewApprovalCard.vue` | 可选中、`status=1` 高亮环、emit `select` |
| `mimic/preview/PreviewBranchBlock.vue` | 透传 `selectable/selectedId/@select`；命中分支仍高亮 |
| `designer/handler/handler-select-modal.vue` | 支持 `setData({ selected, tab })` 打开指定页签 |
| `designer/property/property-format.ts` | 新增 `BUTTON_PERMISSION_LABELS/permissionCodeLabel/isKnownPermissionCode` |
| `api/workflow/definition/index.ts` | `workflowDefinitionAdd` 返回 `Promise<string>` |
| `processDefinition/process-definition-modal.vue` | 新增成功后回传 id：`reload(type, id?)` |
| `processDefinition/index.vue` | 新增成功且拿到 id → 直接 `router.push` 设计器 |
| `processDefinition/design.vue` | `definitionId` 改为 `ref` + 监听路由；新建弹窗调用 `workflowDefinitionAdd` 后直达设计器；`MimicDesigner :key="definitionId"`；接收 `open-version` 切到新版本 |
| `mimic/components/__tests__/**`、`mimic/model/__tests__/**`、`mimic/composables/__tests__/**` | 新增/补充：问题分组、变量字典、草稿、插入面板禁用项 |

### 4.3 删除

- `mimic/components/AddStepPopover.vue`（由 `NodePalette.vue` 完全替代，全仓无其他引用）。

---

## 5. 详细行为规格

### 5.1 顶栏与三 Tab

- 顶栏第一行：`←`、流程名称 Input、状态 Tag（已发布/未发布）、保存态（保存中/未保存/已保存 HH:mm:ss）。
- 顶栏第二行：`基础设置 | 流程设计 | 高级设置`；`表单设计` 不渲染为可点项，仅在高级设置说明。
- 右侧操作：版本下拉、`N 个问题`、撤销、重做、大纲折叠、预览、发布（有权限且未发布）、保存、`⋯`。
- `⋯`：下载 JSON、撤销、重做、预览、问题（移动端收拢入口）。
- 保存态：`saving` → “保存中”；`dirty` → “未保存”；否则 `lastSavedAt` → “已保存 HH:mm:ss”。
- 发布按钮：`canPublish && !isPublish && definitionId` 时显示；点击打开发布前检查。
- 已发布：禁用保存/发布/编辑控件，显示提示条。

### 5.2 NodeCardShell

- 标题条 28px、圆角 8px、白字；类型色：发起人 `#3B5B9A`、审批 `#F59E0B`、抄送 `#3B82F6`、条件 `#6B7280`、自动化 `#8B5CF6`。
- 内容区最小 44px；标题 14/500，摘要 12px 最多 2 行。
- 选中：`border-primary ring-2 ring-primary/20`，不改变尺寸。
- hover：`shadow-sm`，显示拖拽手柄与 `×`；触屏常驻可用。
- 错误：`border-red-500` + 标题条红点，`Tooltip` 首条错误。
- 键盘：`Enter` 选中、`Delete` 删除、`Ctrl/Cmd+D` 复制；`aria-label` 含名称与摘要。
- `×` 删除：`Modal.confirm` 二次确认，确认后调用 `editor.remove`。

### 5.3 插入与排序

- `NodePalette` 分组：
  - 人工节点：审批人（可用）、抄送人（禁用，提示“抄送节点需要后端支持，当前可在办理时指定抄送人”）、办理人（禁用）。
  - 分支节点：条件分支、并行分支（仅流程末尾可用）、包含分支（禁用/末尾，提示同现有约束）。
  - 自动化：自动化、连接器（禁用，提示“需要后端动作编排/连接器能力”）。
- 面板宽 280px；顶部搜索框按 label/关键字过滤；最近使用 3 项（`localStorage: workflow-designer:recent-nodes`）。
- 键盘：`↑/↓` 跳过禁用项，`Enter` 选择，`Esc` 关闭。
- 插入成功后写入最近使用；并行/包含分支仍只在流程末尾可用。

### 5.4 审批节点属性面板

Header：`审批人 · {节点名}` + 错误数 Tag；Tab：`设置审批人 | 表单操作权限 | 高级设置`。

**设置审批人**

1. 审批类型：`人工审批` / `超时自动通过`（Radio）。
   - 切到超时自动通过：显示 `ext.timeout` 输入（ISO-8601），按现有 ADR-05 二次确认。
   - 切回人工：需确认后清空 `ext.timeout`。
2. 审批人：`PersonRuleMenu` 分组按钮 + 已选标签（`permissionFlagLabel`）+ “添加”打开人员弹窗。
   - 指定成员/角色/部门/岗位打开对应页签；发起人自己、部门负责人一键写入。
   - 已选为空时红字“请至少设置一名审批人”。
3. 多人审批：或签/会签/票签；票签展开策略（通过率/固定通过人数/固定驳回人数/表达式）。
4. 驳回至：仅前置节点 + 发起人。

**表单操作权限**

- `FormPermissionPanel` 渲染 node-ext 中已识别的按钮权限项（如 back/transfer/addSign/urge/takeBack 等），按“操作按钮”分组。
- 未识别项与变量项交给 `NodeExtList`，收在“其他扩展属性”折叠区，保证不丢配置。
- 字段级权限（只读/必填）不渲染，仅提示“需在线表单支持”。

**高级设置**

- 节点编码（失焦校验，重复红框；修改会影响事件配置，需二次确认）。
- 审批表单路径。
- 监听器（复用 `ListenerRows`）。
- 自定义权限标识（原手工输入移入此处，含格式说明：`role:2 / dept:3 / ${initiator}`）。
- 节点事件只读提示（保存不丢）。
- 节点扩展属性（未知项）。

**Footer（固定）**

- 左：`删除节点`（danger，二次确认）。
- 右：`完成`（移动端/覆盖式侧栏关闭，桌面端仅提示“配置已即时保存”）。

**字段级错误**

- 名称空：Input 红框 + 下方红字。
- 编码重复：Input 红框 + 红字。
- 审批人为空：审批人区域红字。
- 票签非法：策略输入框红框/红字。

### 5.5 审批人快捷规则

`PersonRuleMenu` 输出：

| 规则 | 存储值 | 动作 |
|---|---|---|
| 指定成员 | 用户 id | 打开人员弹窗（用户页签） |
| 发起人自己 | `${initiator}` | 直接写入 |
| 角色 | `role:{id}` | 打开人员弹窗（角色页签） |
| 部门 | `dept:{id}` | 打开人员弹窗（部门页签） |
| 岗位 | `post:{id}` | 打开人员弹窗（岗位页签） |
| 发起人部门负责人 | `#{@spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)}` | 直接写入 |
| SpEL 表达式 | 表达式 | 高级设置的自定义标识输入 |

- 人员弹窗顶部提示按当前页签语义解析实际办理人；跨页签已选保留。
- 同一 `storageId` 去重。

### 5.6 条件分支

- `BranchBlock`：标题 + `N 条条件 · 默认条件已/未设置` + `＋ 添加条件`；内容顶部提示“自上而下匹配，第一个命中生效”。
- `BranchRow`：
  - 非默认：`条件N` + `优先级N` + 条件摘要。
  - 默认：`默认条件` + `优先级N` + “其他条件进入此分支”，灰色底。
  - 默认条件固定最后：默认分支禁止上下移；非默认分支不能下移到默认之后。
  - 删除默认条件二次确认，提示“未命中任何条件时将无分支可走”。
- 新增条件：插入到默认条件之前；条件初值为 `eq@@|`（未填全，触发字段级错误，提示“请设置条件”）。
- `ConditionEditor`：
  - 简单条件：字段 Select（`SUGGESTED_VARIABLES` + “自定义变量…”）+ 运算符 Select（等于/不等于/大于/…/包含/不包含）+ 值控件（数字输入/文本）。
  - 表达式：SpEL/SNEL/默认表达式 + TextArea + 括号校验。
  - 其他情况：无字段，说明“仅在其他条件都未命中时进入”。
  - 实时预览 + 错误红框；多条件提示“多条件请使用表达式”。

### 5.7 问题与校验

- `FlowIssue` 增加 `field`、`branchId`；`validateDocument` 补充：
  - 流程名称 `field='flowName'`、编码 `field='flowCode'`、发起人名称 `field='applicantName'`。
  - 审批节点 `field='name' | 'code' | 'permissionFlag' | 'vote'`。
  - 分支问题 `branchId` + `field='condition' | 'branch'`。
  - 新增 warning：串行条件分支没有空条件分支时，“条件分支未设置默认条件（其他情况）”。
- `ProblemDrawer` 分组：流程 / 节点 / 条件；条目显示级别图标、文案、路径；点击 emit `locate`。
- `MimicDesigner.handleLocate`：选中对应对象→关闭抽屉→`nextTick` 滚动到 `[data-step-id]`；移动端同时打开面板。
- 保存门禁：`errorIssues.length > 0` 时保存按钮 disabled，Tooltip“还有 N 个问题未修复，点击查看”；点击问题按钮打开抽屉。
- 保存成功后 `lastSavedAt` 更新，清本地草稿。

### 5.8 大纲

- 桌面端左侧 200px，可折叠；行：发起人、审批节点、分支块、分支条件、结束。
- 缩进按层级；错误行红点；选中行主色底。
- 点击行：`select` 对应 Selection + 滚动定位；分支条件使用 `{type:'condition', branchId, branchIndex}`。
- 节点数 > 30 暂不做虚拟滚动（本期不引入依赖）。

### 5.9 预览

- 全屏 Drawer（移动端全屏），左侧只读流程列表，右侧 `PreviewDetail`。
- 顶部：流程名、版本/状态、节点总数、展开/收起全部。
- 设计态：点击节点右侧显示办理人、协作方式、票签、驳回、表单路径、监听器、事件。
- 运行态：保留 `FlowPreviewList` 进度；当前节点（`status=1`）高亮环 + “审批中”；命中分支标记保留。
- 预览不提供编辑入口。

### 5.10 版本与发布

**版本下拉**

- `getHisListByKey(flowCode)`；无 flowCode 禁用并提示“请先填写流程编码”。
- 列表项：版本号 + 状态（启用/已发布/未发布）+ 创建时间；当前项勾选。
- 点击非当前项：拉取 `queryDefById(id)` → 解析 → 全屏预览该版本（只读），不修改当前文档。
- `以此版本新建`：调用 `workflowDefinitionCopy(id)` 后刷新历史，取最大 id 作为新版本，emit `open-version(id)`；`design.vue` 切换路由并以新 id 重挂载设计器。
- 无 `workflow:definition:copy` 权限时隐藏“以此版本新建”。

**发布前检查**

- `definitionId` 为空、已发布、无发布权限时按钮不渲染。
- 点击：若 `dirty` 先保存；保存失败/有 error 则打开问题抽屉并中止。
- 弹窗列出 error（阻断）与 warning（确认）；说明“发布后流程不可原地编辑；修改需复制新版本”。
- 确认调用 `workflowDefinitionPublish(id)`；成功后 `load({ ...document, isPublish: 1 })`，转只读。
- 列表页发布入口保留，行为一致。

### 5.11 草稿与快捷键

- 草稿 key：`workflow-designer:draft:{definitionId || flowCode}`。
- `document` 深度变化 1s 防抖写入 `{savedAt, snapshot}`；只读模式不写。
- 打开时若存在草稿且 snapshot 与当前文档不同：`Modal.confirm`“检测到未保存的本地修改（HH:mm），是否恢复？”；恢复用 `load(doc, { markSaved: false })`（保持 dirty），丢弃则清除。
- 保存成功清除草稿。
- 快捷键：
  - `Ctrl/Cmd+S` 保存；`Ctrl/Cmd+Z` 撤销；`Shift+Ctrl/Cmd+Z` / `Ctrl/Cmd+Y` 重做。
  - `Ctrl/Cmd+C` 复制当前节点（含子树）；`Ctrl/Cmd+V` 粘贴到当前节点之后（同层级）；`Ctrl/Cmd+D` 快速复制。
  - `Delete/Backspace` 删除选中；输入框内不触发除保存外的快捷键。
  - 粘贴复制生成新 `id`，分支深拷贝并重置 `startCode/endCode`。

### 5.12 移动端

- 顶栏仅 `返回 / 名称 / 保存`；撤销、重做、预览、问题、发布、下载进 `⋯`。
- 选中节点不自动打开面板；通过顶栏“属性”按钮或双击卡片打开底部 Sheet。
- Sheet 88vh、Header 固定、Footer 固定、支持下滑关闭。
- 流程列 100%，卡片全宽，无横向滚动。

---

## 6. 契约与文案映射

| UI | 存储 |
|---|---|
| 发起人自己 | `${initiator}` |
| 发起人部门负责人 | `#{@spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)}` |
| 指定成员 | 用户 id |
| 角色/部门/岗位 | `role:{id}` / `dept:{id}` / `post:{id}` |
| 或签/会签/票签 | `nodeRatio=0 / 100 / 其他` |
| 条件 | `gt@@amount|1000` / `spel@@...` / 空=其他情况 |
| 驳回 | `anyNodeSkip={nodeCode}` |
| 超时自动通过 | `ext.timeout=PT12H` |

关键文案：

- 空审批人：`＋ 请选择审批人`
- 空条件：`请设置条件`
- 默认分支：`其他条件进入此分支`
- 优先级提示：`自上而下匹配，第一个命中生效`
- 保存禁用：`还有 N 个问题未修复，点击查看`
- 发布确认：`发布后流程不可原地编辑；修改需复制新版本。确认发布？`
- 抄送占位：`抄送节点需要后端支持，当前可在办理时指定抄送人`
- 自动化占位：`自动化/连接器需要后端动作编排能力，当前仅支持监听器与事件节点`

---

## 7. 验证

```powershell
cd frontend/admin
pnpm lint
pnpm typecheck
pnpm test:unit
pnpm build
```

定向验证：

```powershell
pnpm vitest run --dom src/views/workflow/components/designer/mimic/model
pnpm vitest run --dom src/views/workflow/components/designer/mimic/composables
pnpm vitest run --dom src/views/workflow/components/designer/mimic/components
```

手工验收（与方案 §7.2 对齐）：

1. 列表新增 → 直接进入设计器；三 Tab 可切换；名称/分类/表单路径可改且不离开。
2. 审批卡显示类型色/办理人/协作方式/人数/错误；hover `×` 删除有确认；空审批人点击直接开选择器。
3. 插入面板分组、搜索、禁用说明、键盘可选。
4. 属性面板三段 Tab、固定 Footer；部门负责人一键添加；按钮权限可读可配。
5. 条件显示优先级/默认条件；默认分支不能误移/误删；字段选择器可配金额条件。
6. 问题抽屉 1 次定位；字段红框；保存禁用有提示。
7. 发布前检查列出问题；发布后只读。
8. 版本下拉查看历史；复制后进入新版本。
9. 全屏预览、节点详情、当前节点/命中分支清晰。
10. 本地草稿可恢复；Ctrl+S/C/V/D 生效。
11. 375px 顶栏 3 控件、无横向滚动、面板不自动弹出。
12. 暗黑模式卡片标题条/状态色/边框正常。

---

## 8. 不做项与风险

| 项 | 处理 |
|---|---|
| 抄送人/办理人节点 | 仅插入面板禁用占位与说明，不实现后端 |
| 自动化/连接器 | 仅禁用占位与说明 |
| 模拟运行 | 不渲染按钮，不伪造 |
| 字段级表单权限 | 面板说明“需在线表单支持”，不渲染假控件 |
| 版本 diff | 不做，仅版本查看/复制 |
| 多条件 AND/OR | 用表达式实现，UI 明示 |
| 剪贴板跨层级 | 禁止，只支持同层级粘贴 |
| 大纲虚拟滚动 | 节点数 >30 暂不优化 |

---

## 9. 批准

本 Spec 确认后进入实施；每完成一组跑 typecheck/test，最后统一跑 lint/typecheck/test:unit/build。
