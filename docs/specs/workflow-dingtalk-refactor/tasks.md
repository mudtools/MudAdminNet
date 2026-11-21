﻿﻿﻿﻿﻿# Tasks：工作流前端「钉钉式」流程编辑与预览全量重构

> 依据：`docs/specs/workflow-dingtalk-refactor/spec.md` + `docs/workflow-dingtalk-refactor-plan.md`
> 规则：一次交付、无开关、无旧 MIMIC 回退；每个任务完成即跑对应验证。
> 后续变更（2026-11-20）：`CLASSICS` 经典画布已整体移除，相关任务与勾选项仅作历史记录，现行范围见 `docs/workflow-remove-classic-designer-plan.md`。

---

## T1 模型层

- [x] `designer/mimic/model/types.ts`：`FlowDocument/FlowStep/ApprovalStep/BranchStep/Branch`、`createEmptyDocument()`。
- [x] `model/condition.ts`：`parseCondition/buildCondition/conditionSummary/validateConditionDsl`。
- [x] `model/summary.ts`：办理人/协作方式/分支摘要（编辑与预览共用）。
- [x] `model/parse.ts`：`parseDefinition(def)` + `FlowParseError`（开始→发起人、线性推进、网关配对、嵌套、rejectTo 回填、ext/@@ 解析）。
- [x] `model/serialize.ts`：`serializeDocument(doc)`（合成 start/end、分支网关、`@@`/`nodeRatio`/`anyNodeSkip`/`ext`/`skipCondition`）。
- [x] `model/layout.ts`：`buildCoordinateMap/nodeCoordinate/edgeCoordinate` 确定性竖向布局。
- [x] `model/validate.ts`：`validateDocument(doc)` 对齐 `FlowDefinitionRules`。
- [x] 单测：`model/__tests__/{parse,serialize,condition,validate,layout}.test.ts`，覆盖三类分支、嵌套、驳回、票签、历史夹具、失败诊断。

验证：`pnpm vitest run --dom src/views/workflow/components/designer/mimic/model`

---

## T2 状态层

- [x] `composables/use-flow-document.ts`：文档状态、快照历史（上限 50）、300ms 合并、撤销/重做、脏标记。
- [x] `composables/use-flow-selection.ts`：选中对象与回退。
- [x] `composables/use-flow-shortcuts.ts`：Ctrl+S/Z、Shift+Ctrl+Z、Delete，输入态豁免。
- [x] `composables/use-preview-model.ts`：`buildPreviewRuntime`、`branchStatus`。
- [x] 单测：`composables/__tests__/{use-flow-document,use-preview-model}.test.ts`。

验证：`pnpm vitest run --dom src/views/workflow/components/designer/mimic/composables`

---

## T3 流程列与卡片

- [x] `components/FlowColumn.vue`：流式居中列（最大 560px）、滚动、空态。
- [x] `components/StepList.vue`：递归渲染 + 独立 `useSortable`（同层排序、禁跨层）。
- [x] `components/ApplicantCard.vue`、`ApprovalCard.vue`、`EndCard.vue`：64px 行卡、内联改名、错误红点、选中外环。
- [x] `components/InsertLine.vue` + `AddStepPopover.vue`：节点间「＋」与插入类型。
- [x] `components/BranchBlock.vue` + `BranchRow.vue`：分支容器、条件行、折叠、嵌套插入。
- [x] `components/NodeActions.vue`：复制/删除/上移/下移。
- [x] 组件测试：`components/__tests__/step-list.test.ts` 覆盖渲染、选中、插入与摘要；删除/排序/分支增删经 `commit` 统一路径 + typecheck 覆盖。

验证：`pnpm vitest run --dom src/views/workflow/components/designer/mimic/components`

---

## T4 属性面板

- [x] `panels/FlowPropertiesPanel.vue`：名称/编码/分类/表单/监听器/状态只读。
- [x] `panels/ApprovalNodePanel.vue`：办理人（复用 `designer/handler/*` + `handlerFeedback`）、协作方式、票签、驳回目标、表单、监听器、node-ext、超时。
- [x] `panels/BranchPanel.vue`：类型、分支列表、默认分支、摘要。
- [x] `panels/ConditionEditor.vue`：构建器/表达式/摘要/校验。
- [x] 面板修改全部经 `commit`；底部危险删除；超时自动审批按 ADR-05 二次确认。
- [x] 单测：写回/撤销/重做/脏标记由 `use-flow-document.test.ts` 覆盖；`condition-editor.test.ts` 覆盖条件摘要与回写。

验证：`pnpm typecheck` + 面板相关单测。

---

## T5 预览

- [x] `preview/FlowPreviewList.vue`：设计态/运行态竖向列表、进度、展开全部。
- [x] `preview/PreviewApprovalCard.vue`：状态、办理人、时间、意见、附件（`ext` OSS id 经 `ossInfo` 解析）。
- [x] `preview/PreviewBranchBlock.vue`：命中分支标记。
- [x] 重写 `components/flow-preview.vue`：按 `modelValue` 分发；MIMIC 列表 / CLASSICS 画布；解析失败诊断。
- [x] `approval-panel.vue`：向 `FlowPreview` 传 `businessId`。
- [x] 单测/组件测试：状态合并、分支状态、运行态渲染。

验证：`pnpm vitest run --dom src/views/workflow/components/designer/mimic/preview`

---

## T6 页面壳与路由

- [x] 迁移经典设计器到 `designer/classic/**`，更新共享件相对路径与 `eslint.config.mjs`。
- [x] `processDefinition/design.vue`：加载定义 → 预览/只读/MIMIC/CLASSICS 分发；新建弹窗（名称/编码/分类/模型/表单）；离开回列表。
- [x] `processDefinition/index.vue`：「查看流程」追加 `mode=preview`。
- [x] 新增 `designer/classic/DefinitionPreview.vue`（定义级只读画布）。
- [x] `MimicDesigner.vue`：顶栏、流程列、属性栏、保存、快捷键、离开拦截、移动端 Sheet。

验证：`pnpm typecheck` + 手工冒烟（MIMIC 新建/编辑、CLASSICS 编辑、预览）。

---

## T7 删除与分包

- [x] 删除 `designer/core/nodes/mimic/**`、`designer/mimic/{base-node.vue,edge-tooltip.vue,register.ts}`、`initMimicData.json`。
- [x] 清理 classic 版 `use-logic-flow-canvas.ts` 的 MIMIC 分支与 import。
- [x] 清理 `theme-config.ts` 无引用 token。
- [x] CLASSICS 设计器/预览动态导入；`build/vite/config/code-split.ts` 保留 `wf-engine` 组，classic 页面按动态 import 独立分包（未额外新增 manualChunks）。
- [x] 全域检索旧路径与 `logicflow` 引用。

验证：

```powershell
grep -r "logicflow" src/views/workflow/components/designer/mimic
grep -r "nodes/mimic|setupMimicNodeView|initMimicData" src
```

---

## T8 门禁与验收

- [x] `pnpm lint`（工作流范围 `eslint` + `prettier --check` 零问题；全局仍有 36 个历史遗留问题，全部位于本次未修改文件，见下）
- [x] `pnpm typecheck`
- [x] `pnpm test:unit`（37 files / 290 tests 全绿）
- [x] `pnpm build`
- [x] 构建产物确认 MIMIC chunk 不含 `@logicflow/*`（`MimicDesigner` 相关 chunk 及其依赖 `app-workflow-components` 均无 logicflow；LogicFlow 仅在 classic / wf-engine chunk）。
- [x] 验收清单逐项勾选（spec §8.4）。
- [x] 回写 `docs/workflow-dingtalk-refactor-plan.md` 的实施状态（方案文档无需补充状态段落，落地记录以本文件与 `checklist.md` 为准）。
- [x] E2E（Playwright）：2026-11-20 用临时脚本在 SQLite + Redis 实例上完成真实浏览器验证（插入审批人/办理人、条件分支、保存、刷新持久化、预览、375px、暗黑模式、CLASSICS 画布），脚本未入库；仓库仍以 290 个单测 + typecheck + 构建门禁为常规把关（见 spec §11）。

> 全局 `pnpm lint` 遗留 36 个问题（34 error / 2 warning），均来自本次未修改的文件：
> `src/components/tree/src/data.tsx`、`src/components/upload/src/hook.ts`、`src/stores/dict.ts`、
> `src/utils/__tests__/date.test.ts`、`src/utils/check-update.tsx`、`src/utils/file/base64Conver.ts`、
> `src/utils/helpers/__tests__/generate-routes-frontend.test.ts`、`src/utils/helpers/tree.ts`、
> `src/views/_core/oauth-common.tsx`、`src/views/system/dict/data/data.ts`、
> `src/views/system/notice/notice-preview-modal.vue`、`src/views/system/user/data.tsx`、
> `src/views/tool/gen/table-import-modal.vue`、`src/views/演示使用自行删除/tiptap/index.vue`。
> 按「不扩大 diff」原则未作修改。

---

## 复检修复记录（2026-11-20）

- 并行/包含分支序列化不再生成汇聚网关（后端 `EnsureParallelSplitOnly` 只允许各分支直接汇聚结束节点）；UI 仅在流程末尾提供入口，校验禁止嵌套。
- 串行分支若本身汇聚在全局结束节点，不再重复合成名为 `end` 的网关节点。
- 雪花 ID 按字符串回传（`DefJson.id` 类型同步放宽），避免 `Number()` 精度丢失导致保存找不到定义。
- 新建流程首次保存后回查最新版本回填 `id` 并同步路由 query，避免二次保存重复建流程、刷新丢失。
- `FlowEditorContext.disabled` 改为 getter（响应式），发布只读状态可实时生效。
- 插入分支后选中 `branch` 而非 `step`，属性面板不再空白；保存失败按节点名称/编码定位。
- 初始名称/编码/分类/表单改用 `||`，避免空串覆盖已有定义。
- 票签表达式缺前缀时补 `spel@@`；无前缀纯表达式归一化为 `spel`，未知条件类型明确报错，避免条件被静默当成「其他情况」。
- 流程级 `formCustom` 在解析/序列化中保留，不再强制写成 `N`。
- 预览审批意见不再回退显示审批人姓名；附件按 `Flow.ext` 的 OSS id 经 `ossInfo` 展示。
- 解析失败提供「重新搭建空白流程」；移动端仅在非桌面展示「属性」按钮。
- 超时自动审批补齐 ADR-05 二次确认。

---

## 复检（2026-11-21）：条件分支横向泳道

- [x] 顶层条件分支桌面端（≥1024px）横向泳道；窄屏与嵌套分支纵向降级。
- [x] `BranchBlock` bus/stub 连线、`BranchRow` lane 紧凑列头与「前移/后移」、`FlowColumn` 顶层分支放宽至 960px。
- [x] `PreviewBranchBlock` / `PreviewStepList` 预览同构，嵌套预览强制定向。
- [x] 单测新增宽屏泳道 / 嵌套纵向 / 预览泳道 3 项，全量 47 files / 326 tests 通过。
- 方案与验证记录：`docs/specs/workflow-dingtalk-refactor/branch-horizontal-layout.md`。

## 完成定义（DoD）

- 全部 T1–T8 勾选，四条门禁全绿。
- MIMIC 无 LogicFlow 依赖、无画布交互。
- CLASSICS 行为与改造前一致。
- 保存往返不丢失办理人、条件、监听器、扩展属性、驳回目标。
