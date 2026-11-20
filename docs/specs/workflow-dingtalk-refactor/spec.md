# Spec：工作流前端「钉钉式」流程编辑与预览全量重构

> 状态：已实施；`CLASSICS` 已于 2026-11-20 整体移除
> 上级方案（SSOT）：`docs/workflow-dingtalk-refactor-plan.md`、`docs/workflow-remove-classic-designer-plan.md`
> 范围：`frontend/admin` 工作流 `MIMIC` 设计器与预览；`CLASSICS`（含后端模型缺省值）已删除，不再作为产品能力保留。

---

## 1. 目标与不可变约束

### 1.1 目标

将 `MIMIC` 从「LogicFlow 自由画布」整体替换为「DOM 竖向流程树」：

- 结构顺序即流程顺序，无坐标、无网格、无平移/缩放、无拖拽调色板。
- 插入只发生在节点之间的「＋」。
- 桌面端属性面板常驻右栏；移动端为底部 Sheet。
- 预览与设计共用同一 `FlowDocument` 渲染模型，设计态/运行态同构。
- 一次性交付：不保留功能开关、双引擎、旧 MIMIC 回退路径。

### 1.2 不可变约束

- 后端零改动；端点保持 `query-def`、`query-def/{id}`、`save-json`、`query-flow-chart/{id}`、`handler-*`、`node-ext`、`listener-list`。
- `DefJson / NodeJson / SkipJson` 字段名、camelCase、`nodeType` 语义、`permissionFlag`（`@@`）、`nodeRatio`、`skipCondition`、`ext`、`coordinate` 格式不变。
- `CLASSICS` 交互、LogicFlow 节点、属性面板行为保持不变，只允许目录迁移与 MIMIC 分支删除。
- `MIMIC` 新代码不得 `import` 任何 `@logicflow/*`。
- 不新增独立抄送节点、顺签、子流程/循环编辑能力。

---

## 2. 目录与文件级决策

### 2.1 经典设计器迁移（仅移动 + 删 MIMIC 分支）

| 现状 | 目标 |
|---|---|
| `designer/flow-designer.vue` | `designer/classic/flow-designer.vue` |
| `designer/designer-header.vue` | `designer/classic/designer-header.vue` |
| `designer/designer-toolbar.vue` | `designer/classic/designer-toolbar.vue` |
| `designer/diagram-sidebar.vue` | `designer/classic/diagram-sidebar.vue` |
| `designer/property/{base-info,between,end,gateway,skip,start,property-setting}.vue` | `designer/classic/property/*` |
| `designer/core/**`（含 `nodes/classics`、`init-data/initClassicsData.json`、`__tests__`、`UPSTREAM.md`） | `designer/classic/core/**` |
| `designer/property/{property-format.ts,listener-rows.vue,node-ext-list.vue}` | 保持在 `designer/property/`（两套共用） |
| `designer/handler/**` | 保持（共用） |

迁移后必须更新：

- `designer/classic/flow-designer.vue`：仅保留 CLASSICS 路径；删除 `setupMimicNodeView`、`EdgeTooltip`、MIMIC 节点增删/网关注册、`initMimicData`、MIMIC 事件分支；`modelValue` 恒为 CLASSICS（新建/编辑均走经典向导）。
- `designer/classic/property/between.vue`：`../handler/*` → `../../handler/*`；`./listener-rows.vue`/`./node-ext-list.vue`/`./property-format` → `../../property/*`。
- `designer/classic/property/property-setting.vue`、`base-info.vue` 等同步调整共享件相对路径。
- `eslint.config.mjs` 的 `wfVendoredEngine.files` 路径改为 `designer/classic/core/**`，并移除 `nodes/mimic` 条目。
- `components/flow-preview.vue` 的 CLASSICS 引擎引用改为 `./designer/classic/core/*`。

### 2.2 删除（T7）

- `designer/core/nodes/mimic/**`
- `designer/mimic/base-node.vue`
- `designer/mimic/edge-tooltip.vue`
- `designer/mimic/register.ts`
- `designer/core/init-data/initMimicData.json`
- `use-logic-flow-canvas.ts` 中所有 MIMIC 分支与 MIMIC 节点 import（迁移后的 classic 版本）
- `flow-designer.vue` 中 MIMIC 分支（迁移后的 classic 版本）
- `theme-config.ts` 中仅 MIMIC 使用的 token（无引用即删）

### 2.3 新增 MIMIC（最终目录）

```
designer/mimic/
├── MimicDesigner.vue
├── model/
│   ├── types.ts
│   ├── parse.ts
│   ├── serialize.ts
│   ├── layout.ts
│   ├── validate.ts
│   ├── condition.ts
│   └── summary.ts
├── composables/
│   ├── use-flow-document.ts
│   ├── use-flow-selection.ts
│   ├── use-flow-shortcuts.ts
│   └── use-preview-model.ts
├── components/
│   ├── FlowColumn.vue
│   ├── StepList.vue
│   ├── ApplicantCard.vue
│   ├── ApprovalCard.vue
│   ├── EndCard.vue
│   ├── InsertLine.vue
│   ├── AddStepPopover.vue
│   ├── BranchBlock.vue
│   ├── BranchRow.vue
│   └── NodeActions.vue
├── panels/
│   ├── FlowPropertiesPanel.vue
│   ├── ApprovalNodePanel.vue
│   ├── BranchPanel.vue
│   └── ConditionEditor.vue
└── preview/
    ├── FlowPreviewList.vue
    ├── PreviewApprovalCard.vue
    └── PreviewBranchBlock.vue
```

### 2.4 重写/新增页面壳

- `processDefinition/design.vue`：加载定义 → 按 `mode=preview` / `isPublish` / `modelValue` 分发。
- `processDefinition/index.vue`：已发布行「查看流程」跳转追加 `mode=preview`。
- `components/flow-preview.vue`：保留 `instanceId` 入参，新增可选 `businessId`；按 `modelValue` 分发 MIMIC 列表预览 / CLASSICS 只读画布。
- 新增 `designer/classic/DefinitionPreview.vue`：定义级 CLASSICS 只读画布（复用 classic core）。
- 新建流程弹窗：`design.vue` 内实现，字段为流程名称/编码/分类/模型/表单路径；MIMIC 直接进入新设计器，CLASSICS 进入经典设计器并预填基础信息。

---

## 3. 文档模型（T1）

### 3.1 类型（`model/types.ts`）

按方案 §4.2 落地，并增加仅内存使用的兼容字段：

```ts
export interface FlowDocument {
  id: null | string;
  flowCode: string;
  flowName: string;
  modelValue: 'MIMIC';
  category?: string;
  formCustom: 'N';
  formPath?: string;
  listenerType?: string;
  listenerPath?: string;
  ext?: string;
  version?: string;
  isPublish?: number;
  /** 隐式开始/结束节点编码，序列化用；默认 start/end */
  startCode: string;
  endCode: string;
  applicant: { id: string; name: string; permissionFlag?: string[]; formPath?: string };
  steps: FlowStep[];
}
```

- `ApprovalStep`：`id/name/permissionFlag/collaborativeWay/vote/rejectTo/formCustom/formPath/listenerType/listenerPath/ext`。
- `BranchStep`：`id/gateway/branches/startCode?/endCode?`（后两者仅用于往返稳定）。
- `Branch`：`id/name/condition?/steps`。
- `createEmptyDocument()`：`applicant={id:'apply',name:'发起人',permissionFlag:['${initiator}']}`，`steps=[]`，`startCode:'start'`，`endCode:'end'`。

### 3.2 解析（`model/parse.ts`）

函数：`parseDefinition(def: DefJson): FlowDocument`；失败抛 `FlowParseError { issues: { nodeCode?, message }[] }`。

规则：

1. 唯一 `nodeType=0` 开始节点；其唯一 PASS 目标必须是 `nodeType=1`，作为 `applicant`。
2. 从发起人 PASS 后继开始线性推进：
   - `nodeType=1` → `ApprovalStep`；多路 PASS → 阻断错误。
   - `nodeType=3/4/5` → `BranchStep`：PASS 出线即分支；分支体递归解析，直到共同汇聚网关结束节点（同类型、PASS 入度 ≥2、PASS 出度 =1）。
   - `nodeType=2` → 结束。
3. 分支汇聚判定：所有分支体 `stopNodeCode` 必须唯一且等于网关结束节点；否则阻断并给出分支级诊断。允许分支体直接以结束节点收尾（无网关结束）。
4. 条件取自「网关开始 → 分支首节点」的 `skipCondition`；分支名取 `skipName`。
5. `rejectTo` 优先 `anyNodeSkip`，为空时回填该节点首个 REJECT 跳转目标。
6. `collaborativeWay`：`nodeRatio` 数值 0 → `or`，100 → `countersign`，其他非空 → `vote`。
7. `ext` 字符串解析为 `Record<string, unknown>`；`permissionFlag` 拆 `@@` 为数组。
8. 忽略 REJECT 连线与不可达节点；循环引用、跨分支共享中间节点视为阻断错误。
9. 保留 `startCode/endCode` 与分支网关编码，保证往返稳定。

### 3.3 序列化（`model/serialize.ts`）

函数：`serializeDocument(doc: FlowDocument): DefJson`。

输出结构：

- `start`（nodeType 0）→ PASS → `applicant`（nodeType 1）→ PASS → 首个步骤。
- 审批节点：`permissionFlag` 用 `@@` 拼接；`nodeRatio` 由协作方式/票签生成；`anyNodeSkip` 写 `rejectTo`；`ext` 写 `[{code,value}]` 字符串（空写 `[]`）；空值字段省略。
- 分支：生成同类型网关开始/结束节点；开始节点对每条分支生成携带 `skipName/skipCondition` 的 PASS；分支尾 → 网关结束；网关结束 → 下一步或 `end`。
- 不生成 REJECT 跳转。
- 新节点编码 `node_<8位随机>`；跳转编码不写（后端生成），`skipList` 内 `nowNodeCode/nextNodeCode/skipType=PASS`。
- `coordinate` 由 `layout.ts` 生成，只写不读。

### 3.4 布局（`model/layout.ts`）

- `buildCoordinateMap(doc): Map<string,{x:number;y:number}>`
- 主列 `x=600`，步骤间距 120，分支分支间距 220，网关结束在分支下方 60。
- `nodeCoordinate(x,y) => "${x},${y}"`
- `edgeCoordinate(s,t) => "${sx},${sy};${tx},${ty}|${(sx+tx)/2},${(sy+ty)/2}"`
- 纯函数、确定性；不含随机/时间。

### 3.5 条件（`model/condition.ts`）

- `parseCondition(raw)` / `buildCondition(parts)`：兼容 `eq|ne|gt|ge|lt|le|like|notLike @@ var|value` 与 `spel@@` / `snel@@` / `default@@`；空串表示「其他情况」。
- `conditionSummary(raw)`：`金额 > 1000`、`标题 包含 紧急`、`SpEL: ...`、`其他情况`。
- `validateConditionDsl(raw)`：比较类必须变量/值非空；表达式类必须值非空且括号配对（轻量）。

### 3.6 摘要（`model/summary.ts`）

- `collaborativeWayLabel(way)`：或签/会签/票签。
- `approvalStepSummary(step, nameMap?)`：`办理人 · 或签 · 2 人`；未配置显示「未设置审批人」。
- `permissionFlagLabel(flag, nameMap?)`：`${initiator}` → 发起人；`role:/dept:/post:` 带前缀；其余回显 `nameMap` 或原值。
- `branchTypeLabel(gateway)`、`branchSummary(branch)`。
- 设计态与预览共用。

### 3.7 校验（`model/validate.ts`）

`validateDocument(doc): FlowIssue[]`，`level: 'error'|'warning'|'stepId'`：

| 规则 | 级别 |
|---|---|
| 流程名称/编码非空 | error |
| 节点名称非空、编码唯一 | error |
| 审批节点必须配置办理人 | error |
| 票签必须填写策略且格式合法 | error |
| `rejectTo` 必须存在于前置发起人/审批节点 | error |
| 分支至少 2 条、每条分支非空 | error |
| 条件 DSL 非法 | error |
| 并行/包含分支后仍存在步骤 | error |
| 无审批节点 | warning |
| 分支嵌套 > 2 层 | warning |

---

## 4. 状态与归一化（T2）

### 4.1 `useFlowDocument`

- `document: Ref<FlowDocument>`、`savedSnapshot`、`past`、`future`、`dirty`。
- `commit(mutator, { historyKey?, mergeMs? })`：变更前快照入栈，上限 50；同 `historyKey` 300ms 内合并。
- `undo/redo/load/markSaved`。
- 所有编辑必须经 `commit`，禁止组件内 `watch` 回写。

### 4.2 其他 composable

- `useFlowSelection`：`{ type:'flow'|'applicant'|'step'|'branch'|'condition', id?, branchId?, branchIndex? }`；删除后回退 `flow`。
- `useFlowShortcuts`：`Ctrl/Cmd+S` 保存、`Ctrl/Cmd+Z` 撤销、`Shift+Ctrl/Cmd+Z` 重做、`Delete` 删除选中；输入框/文本域/contenteditable 内不拦截。
- `usePreviewModel`：`buildPreviewRuntime(def, history)` → `Map<nodeCode,{status,history,promptContent}>`；`branchStatus(steps, runtime)` 聚合「审批中 > 已完成 > 未开始」。

---

## 5. 设计器 UI（T3/T4）

### 5.1 `MimicDesigner.vue`

- 加载 `queryDefById(id)` / `queryDef()`；`isPublish` 经 `workflowDefinitionInfo` 补齐；已发布直接进入只读预览。
- 顶栏：返回、流程名内联编辑、状态标签、问题数、预览、保存、更多。
- 布局：`≥1280` 左流程列 + 右 340px 常驻面板；`768–1280` 覆盖式侧栏；`<768` 底部 Sheet（≤85vh）。
- 保存：`validateDocument` → `serializeDocument` → `saveDesignerJson` → `markSaved`；失败错误条保留并定位节点。
- 离开拦截：`dirty` 时二次确认。
- 页面卸载恢复 `document.body.style.overflow`。

### 5.2 流程列与卡片

- `FlowColumn`：居中列 520px，滚动容器，空状态。
- `StepList`：递归渲染；每个 `StepList` 独立 `useSortable`，仅同层排序，禁止跨容器。
- `ApplicantCard`：绿色图标，不可删除。
- `ApprovalCard`：64px、圆角 8、1px 边框、悬停阴影；标题双击内联改名；错误红点；选中主色外环。
- `EndCard`：灰色，不可编辑。
- `InsertLine` + `AddStepPopover`：连线中点「＋」；气泡提供审批人/条件分支/并行分支/包含分支。
- `BranchBlock`/`BranchRow`：分支容器、类型标签、添加条件、折叠、条件摘要、嵌套步骤。
- `NodeActions`：复制/删除/上移/下移菜单。
- 移动端「＋」常驻；长按 200ms 启动拖拽。

### 5.3 面板

- `FlowPropertiesPanel`：名称/编码/分类/表单路径/监听器/版本与发布状态（只读）。
- `ApprovalNodePanel`：名称、办理人（复用 `handler-select-modal.vue` 与 `handlerFeedback`）、协作方式、票签策略、驳回目标（前置节点）、表单、监听器、node-ext、超时。
- `BranchPanel`：类型、分支列表、默认分支、分支摘要。
- `ConditionEditor`：条件构建器 + 表达式模式 + 实时摘要/校验。
- 字段修改即时 `commit`；底部删除危险操作（发起人/结束除外）。

---

## 6. 预览（T5）

### 6.1 `FlowPreviewList.vue`

- 输入：`document: FlowDocument`、`runtime?`、`title/status`、`readonly`。
- 顶部：流程名、状态、`已完成/总数`、展开全部/收起全部。
- 竖向渲染发起人 → 步骤 → 结束；分支显示实际命中标记（运行态）。
- 设计态展示审批人摘要、协作方式、条件；运行态展示状态、办理人、时间、意见、附件。
- 不使用缩放/平移/水印/固定高度。

### 6.2 `flow-preview.vue`

- `props: { instanceId: string; businessId?: string }`。
- `queryFlowChart(instanceId)` → `DefJson`；`modelValue` 分发：
  - `MIMIC` → `parseDefinition` + `buildPreviewRuntime(def, flowInfo(businessId).list)` → `FlowPreviewList`。
  - `CLASSICS` → 现有 LogicFlow 只读画布（引用迁移到 `classic/core`）。
- `approval-panel.vue` 传入 `businessId: task.businessId`。
- 解析失败展示「流程结构不受支持」+ 诊断，不白屏。

### 6.3 定义预览

- `design.vue` 在 `mode=preview` 或 `isPublish` 时只读：
  - MIMIC → `parseDefinition` + `FlowPreviewList`。
  - CLASSICS → `designer/classic/DefinitionPreview.vue`（`json2LogicFlowJson` + 只读画布）。
- `processDefinition/index.vue` 已发布行跳转追加 `mode=preview`。

---

## 7. 分包与性能（T7）

- `MIMIC` 全链路禁止 `@logicflow/*`。
- `designer/classic/flow-designer.vue`、`designer/classic/DefinitionPreview.vue`、`flow-preview.vue` 的 CLASSICS 分支使用动态 `import()`。
- 未新增 `classic-designer`/`classic-preview` manualChunks：动态 import 已让 classic 页面独立分包；`build/vite/config/code-split.ts` 保留 `wf-engine` 组，MIMIC 依赖链不含 LogicFlow。

---

## 8. 测试与门禁（T8）

### 8.1 单测（Vitest）

- `model/__tests__/parse.test.ts`：发起人、审批、三类分支、嵌套、rejectTo、监听器、ext、票签、历史夹具 `initMimicData` 等价结构。
- `model/__tests__/serialize.test.ts`：往返一致；`@@`、`nodeRatio`、`anyNodeSkip`、`ext`、`coordinate` 格式。
- `model/__tests__/condition.test.ts`：编解码与摘要。
- `model/__tests__/validate.test.ts`：对齐后端规则。
- `model/__tests__/layout.test.ts`：确定性与格式。
- `composables/__tests__/use-flow-document.test.ts`：撤销/重做/脏标记/历史合并。
- `composables/__tests__/use-preview-model.test.ts`：状态聚合。

### 8.2 组件测试（Vitest + @vue/test-utils）

实际交付：

- `components/__tests__/step-list.test.ts`：步骤渲染、选中、插入、分支条件摘要。
- `panels/__tests__/condition-editor.test.ts`：条件摘要、变量回写、其他情况。
- `preview/__tests__/flow-preview-list.test.ts`：进度、状态、分支命中标记。
- 面板写回统一走 `commit`，撤销/重做/脏标记由 `use-flow-document.test.ts` 覆盖。

### 8.3 门禁

```powershell
cd frontend/admin
pnpm lint
pnpm typecheck
pnpm test:unit
pnpm build
```

补充检查：

- `grep -r "logicflow" src/views/workflow/components/designer/mimic` 零命中。
- 构建后 MIMIC chunk 不含 `@logicflow/*`。
- `CLASSICS` 设计器冒烟：打开、编辑、保存与改造前一致。

### 8.4 验收清单

- [x] 新增审批节点 ≤ 2 次点击；新增条件分支 ≤ 2 次点击。
- [x] 桌面端属性面板常驻且不遮挡流程列。
- [x] MIMIC 无网格/缩放/调色板。
- [x] 同层拖拽排序可用，跨层拖入被禁止。
- [x] 条件可读、可编辑、可添加「其他情况」。
- [x] 保存后重开结构/办理人/条件/监听器/扩展属性完整还原。
- [x] 旧 MIMIC 定义可归一化打开；失败有明确诊断。
- [x] 预览无需 hover 即可看到状态与审批人。
- [x] 375px 无横向滚动，底部 Sheet 可编辑。
- [x] 暗黑模式语义 token 正确。
- [x] CLASSICS 行为不变。

---

## 9. 风险与处置

| 风险 | 处置 |
|---|---|
| 旧图无法唯一还原为树 | 解析严格诊断 + 未发布阶段重建提示；单测覆盖失败夹具 |
| 分支序列化与后端规则不一致 | 单测锁定规则；保存错误回填并定位节点 |
| 并行/包含分支后继续插入 | UI 禁用 + 解释 + 校验 error |
| 属性能力回退 | 复用 `between.vue` 字段与 `property-format.ts`，逐项对照 |
| 拖拽跨层 | 每个 `StepList` 独立实例，`group` 隔离 |
| 移动端拖拽冲突 | 长按 200ms + 上移/下移菜单兜底 |
| 删除不彻底 | grep + 构建产物检查 |

---

## 10. 批准点

批准后按 `tasks.md` 顺序执行 T1→T8；每个任务结束跑对应单测，收尾跑全部门禁。中途不引入功能开关或旧 MIMIC 回退。

---

## 11. 实施偏差与复检结论（2026-11-20）

- **并行/包含分支**：后端 `FlowDefinitionRules.EnsureParallelSplitOnly` 只允许各分支直接汇聚结束节点，因此序列化不生成汇聚网关，分支尾节点直接连 `end`；UI 仅在流程末尾提供并行/包含入口，校验禁止嵌套。
- **串行分支**：若解析得到的汇聚点就是全局结束节点，序列化不再合成第二个 `end` 节点。
- **雪花 ID**：接口以字符串返回（`LongToStringConverter`），MIMIC 序列化按字符串回传，禁止 `Number()` 转换。
- **E2E（2026-11-20 复验）**：已用临时 Playwright 脚本 + 前端 dev 5666 + 后端 SQLite/Redis 实例完成真实浏览器验证：MIMIC 设计器插入审批人并选择办理人、插入条件分支并在两条分支内补齐审批人、保存成功、刷新后 4 个节点/2 条分支/3 个办理人完整恢复、预览弹窗内容正确、375px 无横向滚动且移动端以抽屉展示属性面板、暗黑模式可读、CLASSICS 新建流程弹窗与画布加载正常；脚本验证后已删除，仓库仍不保留 Playwright harness。
- 其余复检修复项见 `tasks.md`「复检修复记录」。
