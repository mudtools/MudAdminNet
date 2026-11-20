# 工作流设计器移除经典模式（CLASSICS / LogicFlow）实施方案

- 版本：v1.0（2026-11-20）
- 决策：**方案 A —— 物理移除**。本项目为新项目，**不兼容 Java 端工作流数据，不保留 CLASSICS 读取/编辑/预览能力，不做模型自动转换**。
- 取代关系：本文覆盖 `workflow-dingtalk-refactor-plan.md` 中「CLASSICS 保持 LogicFlow 不动、作为高级选项保留」的结论；相关文档同步加注。

## 1. 目标与非目标

### 1.1 目标

1. 产品面只保留一种设计器：仿钉钉（MIMIC）。新建、编辑、预览、审批页流程图全部走 MIMIC。
2. 删除 `designer/classic/**`（29 文件 / 约 4,500 行）及 `@logicflow/core`、`@logicflow/extension` 依赖、分包规则、lint 豁免。
3. 后端不再产出 `CLASSICS`：实体/命令/导入缺省值统一 `MIMIC`，保存与导入对非 MIMIC 值**显式拒绝**。
4. 文档、种子、测试同步，全仓 `grep -i logicflow` 仅剩历史文档说明。

### 1.2 非目标

1. 不做 CLASSICS → MIMIC 的结构自动转换（任意有向图无法无损映射到"线性步骤 + 分支树"）。
2. 不保留"只读画布"（保留 `ClassicFlowPreview` 等于保留依赖，收益减半）。
3. 不删除 `model_value` 列与 `DefJson.ModelValue` 字段（OpenAPI 契约面已存在，保留为"单一合法值 MIMIC"，避免无谓的基线/映射变更）。
4. 不实现"导入 Java warm-flow 定义"的兼容——导入仅接受本系统导出的、拓扑满足 MIMIC 约束的 JSON。

## 2. 现状事实（删除依据）

| 事实 | 证据 |
|---|---|
| classic 目录外只有 2 个引用点 | `processDefinition/design.vue`、`components/flow-preview.vue`（审批页经 flow-preview 间接使用） |
| LogicFlow 只被 classic 内 8 个文件 import | `classic/core/use-logic-flow-canvas.ts`、`classic/core/nodes/classics/*.ts` |
| 已懒加载分包，首屏无体积收益 | `build/vite/config/code-split.ts` 的 `wf-engine` 组 + `defineAsyncComponent` |
| 后端只有 4 处 CLASSICS 缺省 + 1 处草稿 + 1 处种子 | `FlowDefinition.cs`、`FlowDefinitionCommands.cs`、`FlowDefinitionJson.cs`、`FlowDefinitionJsonDtos.cs`、`WarmFlowDesignerQueryHandlers.cs`、`WorkflowInstallSeedContributor.cs` |
| 演示种子拓扑满足 MIMIC 约束 | `start → apply(发起人) → manager → end` + 1 条 REJECT，`mimic/model/parse.ts` 可解析 |
| MIMIC 已内建"结构不支持"兜底 | `MimicDesigner.vue` 的 `loadError` Alert + 「重新搭建空白流程」按钮；`flow-preview.vue` 的「流程结构不受支持」Alert |

## 3. 实施步骤

### P0 后端收口（先做，防止继续产出 CLASSICS）

| # | 文件 | 改动 |
|---|---|---|
| 1 | `Domain/WorkflowConstants.cs` | 新增 `DESIGNER_MODEL_MIMIC = "MIMIC"`；`WorkflowMessages` 新增 `DESIGNER_MODEL_UNSUPPORTED = "仅支持仿钉钉设计器（MIMIC），经典画布（CLASSICS）已移除"` |
| 2 | `Domain/FlowDefinition.cs` | 缺省值 → `WorkflowConstants.DESIGNER_MODEL_MIMIC`；注释改为"仅 MIMIC" |
| 3 | `Application/FlowDefinitionCommands.cs` | 新增/修改均写 `MIMIC`（忽略入参里的模型值，由校验器显式拒绝非 MIMIC） |
| 4 | `Application/FlowDefinitionJson.cs` | `ToEntities` 缺省/归一 `MIMIC` |
| 5 | `Dtos/FlowDefinitionJsonDtos.cs`、`Dtos/FlowDefinitionDtos.cs` | 缺省值与注释同步 |
| 6 | `ReadModels/WarmFlowDesignerQueryHandlers.cs` | 新建草稿返回 `MIMIC` |
| 7 | `Domain/FlowDefinitionRules.cs` | `Structure` 入口校验：非空且非 MIMIC → 抛 `DESIGNER_MODEL_UNSUPPORTED`（覆盖设计器保存/导入/发布/复制四条路径） |
| 8 | `Install/WorkflowInstallSeedContributor.cs` | 演示定义 `ModelValue = MIMIC`（坐标列保留，MIMIC 只写不读） |

### P1 前端移除 classic

| # | 文件 | 改动 |
|---|---|---|
| 9 | `components/designer/classic/**` | 整目录删除（含 `core/__tests__/tool.test.ts`、`UPSTREAM.md`） |
| 10 | `processDefinition/design.vue` | 删除 `defineAsyncComponent`/`FlowDesigner`/`DefinitionPreview`/`initialClassicDef`/`isMimic`/新建弹窗「设计模型」；预览与编辑分支只保留 MIMIC |
| 11 | `components/flow-preview.vue` | 删除 `ClassicFlowPreview` 与 `mode='classic'`；一律按 MIMIC 解析，失败显示既有错误 Alert |
| 12 | `processDefinition/process-definition-modal.vue` | 删除「设计器模式」字段、规则、默认值、`RadioGroup`/`designerModeOptions` 导入 |
| 13 | `processDefinition/data.tsx` | 删除 `designerModeOptions` 与注释掉的 `modelValue` 列 |

### P2 依赖与构建清理

| # | 文件 | 改动 |
|---|---|---|
| 14 | `package.json` | 删除 `@logicflow/core`、`@logicflow/extension` |
| 15 | `pnpm-workspace.yaml` | 删除两条 catalog 定义 |
| 16 | `build/vite/config/code-split.ts` | 删除 `matchWfEngineChunk` 与 `wf-engine` 分组 |
| 17 | `eslint.config.mjs` | 删除 `wfVendoredEngine` 豁免并同步 `export default` |

### P3 测试与文档

| # | 内容 |
|---|---|
| 18 | 后端测试夹具中的 `CLASSICS` 统一改 `MIMIC`（`FlowEngineSqliteTests`、`WorkflowListenerTests`、`FlowDefinitionJsonTests`、`WorkflowE2EHostFactory`） |
| 19 | 后端新增测试：非 MIMIC → `DESIGNER_MODEL_UNSUPPORTED`；空值/小写归一为 MIMIC；导入未带模型字段按 MIMIC 落库（草稿与种子的常量由同一 `WorkflowConstants.DESIGNER_MODEL_MIMIC` 保证，不重复造 DB 测试） |
| 20 | 前端新增测试：MIMIC 解析器可解析「开始→发起人→审批→结束 + 驳回」的演示拓扑（锁住种子可打开） |
| 21 | 文档加注：`workflow-dingtalk-refactor-plan.md`、`workflow-frontend-migration-plan.md`、`docs/specs/workflow-dingtalk-refactor/{spec,tasks,checklist}.md` 的「CLASSICS 保留」结论指向本文 |

## 4. 验收标准

| # | 标准 |
|---|---|
| 1 | `grep -ri "logicflow" frontend/admin/src` 0 命中；`grep -rn "designer/classic" frontend/admin` 0 命中 |
| 2 | `backend/modules` 中 `CLASSICS` 只出现在错误文案与注释里（0 处作为可用取值/缺省值） |
| 3 | 新建流程无「设计模型」选项，直接进入 MIMIC 设计器 |
| 4 | 装库后 `demo_leave`（MIMIC）可打开、可保存、可发起 |
| 5 | 历史 CLASSICS 定义：编辑页显示「流程结构不受支持 + 重新搭建空白流程」，审批页显示「流程结构不受支持」，不白屏、不报 500 |
| 6 | 导入 `modelValue=CLASSICS` 的 JSON → 明确中文错误；导入无 modelValue 的 JSON → 按 MIMIC 落库 |
| 7 | 门禁：后端 build 0 error + ArchTests/ContractTests/Workflow/UnitTests/Demo/离线集成全绿；前端 `typecheck` 0 error、ESLint（workflow 范围）0 problem、vitest 全绿 |

## 5. 风险与应对

| 风险 | 影响 | 应对 |
|---|---|---|
| 演示种子拓扑其实不被 MIMIC 接受 | 装库后打不开演示流程 | P3-20 用演示拓扑做解析单测；若失败则改种子结构（未发布，可改数据） |
| 历史 CLASSICS 定义无法编辑 | 用户困惑 | 复用 `MimicDesigner` 既有兜底（Alert + 重新搭建），文案已足够明确 |
| 导入任意拓扑 JSON 后打不开 | 同上 | 验收第 5/6 条；导入不承诺兼容 Java 数据 |
| 删除后 MIMIC 出阻塞 bug 无退路 | 发布风险 | 未发布阶段可接受；发布后靠版本回滚，不再保留第二设计器 |

## 6. 回退

未发布阶段以 Git 版本回退为准（单次提交即可整体还原），不设运行时开关。

## 7. 实施记录（2026-11-20 已完成）

| 项 | 结果 |
|---|---|
| 前端删除 | `designer/classic/**` 29 文件（约 4,500 行）、`designer-capability-dialog` 的多根节点写法一并收口 |
| 前端改造 | `design.vue` 只保留 MIMIC 编辑/预览；`flow-preview.vue` 取消 `modelValue` 分流；定义弹窗与列表删除「设计器模式」 |
| 依赖/构建 | `@logicflow/core`、`@logicflow/extension` 从 `package.json` + catalog 移除并已从 node_modules 剪除；`wf-engine` 分包与 ESLint vendored 豁免删除；`pnpm build` 通过，产物无 LogicFlow |
| 后端 | 6 处 CLASSICS 缺省/草稿/种子改 MIMIC；`Structure` 归一 + 拒绝非 MIMIC；DTO/VO 注释同步 |
| 测试 | 新增 3 例后端（拒绝 CLASSICS、空/小写归一、导入缺省 MIMIC）+ 1 例前端（演示种子拓扑可解析） |
| 附带修复 | `designer-capability-dialog.vue` 多根节点导致 `pnpm build` 失败（`check-transition` 插件，先于本次改动即存在），已包为单根容器 |

**实测门禁**：后端 `dotnet build` 0 error；ArchTests 38、ContractTests 36、Modules.Workflow 278、UnitTests 412、Modules.Demo 22、离线集成 131、端到端 8 全绿；前端 `vue-tsc` 0 error、ESLint（workflow 范围）0 problem、vitest 13 文件 80 例通过、`pnpm build` 通过。

## 8. 验收复核与修复（2026-11-20）

全链路复核发现并修复以下问题：

| # | 问题 | 修复 |
|---|---|---|
| 1 | 发布路径未调用 `FlowDefinitionRules.Structure`：历史 CLASSICS 定义可原样发布并把 `CLASSICS` 再次写库，P0-7「覆盖四条路径」未生效 | `PublishFlowDefinitionCommandHandler` 在状态更新前补 `Structure` 校验（模型归一/拒绝 + 结构合法性） |
| 2 | 复制路径未做结构校验：历史 CLASSICS 的任意拓扑会被静默复制成标着 MIMIC、前端打不开的新版本 | `CopyFlowDefinitionCommandHandler` 改为先加载节点/跳转 → `Structure` 校验通过后再落库；线性拓扑恰好满足约束时复制成功并归一 MIMIC |
| 3 | `design.vue` 的 `previewMode` 含冗余分支（`isPublish === 1` 被后续条件蕴含），`mode=preview` 路由参数与发布态判定重复 | 简化为按 `isPublish` 判定；删除 `previewRequested` 与列表页 `handleDesign` 的 `mode=preview` 传参 |

新增测试 3 例（`FlowEngineSqliteTests`）：发布 CLASSICS 定义拒绝、复制 CLASSICS 任意拓扑拒绝且不落库、复制 CLASSICS 线性拓扑新版本归一 MIMIC。

**复核门禁**：后端 `dotnet build` 0 error；ArchTests 39、ContractTests 36、Modules.Workflow 282、UnitTests 418、Modules.Demo 22、离线集成 131、端到端 8 全绿；前端 `vue-tsc` 0 error、ESLint（workflow 范围）0 problem、vitest 37 文件 290 例通过、`pnpm build` 通过。
