# 工作流设计功能 Bug 修复与功能完善方案（PRD-WF-01）

| 项 | 内容 |
|---|---|
| 文档版本 | v1.0（实施基线） |
| 编制日期 | 2026-12-22 |
| 状态 | 已评审（2026-12-22，见 §10）；按 M1 → M2 → M3 分阶段落地 |
| 适用代码 | `frontend/admin/src/views/workflow`（设计器、表单库）、`frontend/packages/workflow/src/core`（解析/序列化/校验/投影）、`frontend/packages/workflow/src/views`（运行时渲染）；涉及后端 `backend/modules/Workflow` 表单版本与定义保存契约 |
| 前置依据 | 本仓「工作流设计功能审查」结论（2026-12-22）；`docs/需求说明-03-工作流.md` FR-1.3 / FR-1.5 / FR-1.6 / FR-1.7 / FR-1.11；FR-2.1 / FR-2.4 / FR-2.8 / FR-2.9 / FR-2.10 / FR-2.16；`frontend/AGENTS.md`、`backend/AGENTS.md` 相关硬约束 |
| 约束前提 | **项目未发布**：无存量数据、无外部契约约束，不保留兼容层、不做旧数据迁移、不维护双份真源；允许一步到位重构到目标形态（见记忆「项目未发布允许无兼容重构」）。 |
| 交付边界 | 仅工作流设计域前端与其依赖的 `@mud/workflow/core` 纯逻辑；不新增数据库表、不改菜单 ID 段与权限基线、不改 OpenAPI 契约（后端仅在必要处对齐保存契约语义）；不顺手做无关 warning/格式清理。 |

---

## 0. 审查结论与方案总览

### 0.1 现状结论

审查确认工作流设计主链路（表单 Schema → 字段描述符 → 流程条件/办理人/字段权限 → 校验 → 保存 → 发布 → 运行时渲染 → 引用保护）**方向正确、骨架完整**，尤其「单一控件清单 `workflow-form-controls.json` 双向驱动表单设计器与字段描述符」是扎实地基。

问题集中在两类：

1. **与需求基线（`docs/需求说明-03`）冲突的真 Bug**：表单版本语义、字段目录降级校验、运行时只读投影可读性。
2. **超出基线、但有明确产品价值的增强**：表单与流程视觉同屏、字段演进迁移、业务描述符对账、UI/性能治理。

同时需澄清一个产品定位：需求 FR-1.3 只要求「MIMIC 设计器为唯一形态」，**并未强制表单设计与流程设计同屏**。因此「是否像钉钉一样同屏融合」属于**产品形态增强**，不是 bug；方案把它单列为增强工作包并分阶段推进，避免与 bug 修复混在一起、拖慢交付。

### 0.2 缺陷 / 增强清单（与审查发现映射）

| 编号 | 审查发现（来源） | 等级 | 本质 | 与需求基线关系 | 归属工作包 |
|---|---|---|---|---|---|
| **B1** | ONLINE 未选精确版本时「只提示不阻断」与「空字段目录误判字段条件为 error」自相矛盾 | P1 | 字段目录降级语义错误：把「目录未就绪」误当「目录为空」 | 违背 FR-1.11（条件只能选真实字段）与设计意图（提示不阻断） | WP1 |
| **B2** | 流程设计器内可直接编辑已发布在线表单 Schema 并随流程保存，与表单库形成双写入口、版本真源不唯一 | P1 | 表单版本唯一真源被破坏 | 违背 FR-2.1（发布后版本不可变，改内容须复制为下一草稿版本）、FR-2.10（版本固化） | WP2 |
| **B3** | 运行时只读表单投影把技术字段名当标签展示 | P2 | 只读投影未回填表单字段标题 | 违背 FR-2.4 字段权限展示的可读性与「设计所见即运行所得」目标 | WP3 |
| **E1** | 表单设计 / 流程设计为互斥 Tab，非钉钉式同屏 | P2 | 融合形态缺失（体验） | 超出 FR-1.3（基线未要求同屏），属增强 | WP4 |
| **E2** | 表单字段重命名/删除后流程条件、字段权限引用失效，只报错不迁移 | P2 | 字段演进无迁移与批量修复能力 | 报错符合 FR-1.6「保存即校验」；缺的是迁移工具，属增强 | WP5 |
| **E3** | 业务表单字段描述符（`BusinessDescriptorEditor`）与实际业务页面两套手工维护 | P3 | 业务描述符缺少开发期对账脚手架 | FR-2.16 已规定「业务系统实施提供字段声明」，手工维护是既定设计；缺对账属增强 | WP6 |
| **E4** | 表单 Tab 用 `v-show` 常驻重量级 form-create 设计器；表单版本选择用可自由输入的 AutoComplete | P3 | 性能与 UI 一致性 | 属工程治理，增强 | WP7 |

> 说明：审查中将「字段迁移」「业务描述符双维护」曾列为 P1，本方案据需求基线校正为**增强**——它们不违背基线（基线本就要求保存即校验、业务系统手工声明），只是可用性未被满足。真正的 **Bug 仅 B1/B2/B3 三项**，优先交付。

### 0.3 目标形态

- **数据层（保持并强化）**：一份表单 Schema → 一份统一字段描述符目录 → 流程三类消费（条件/办理人/字段权限）全部以描述符为准；保存即校验、字段目录未就绪时校验降级而非误判。
- **版本层（收敛真源）**：在线表单内容与版本**唯一由表单库持有**；流程设计器内对已绑定在线表单仅做**只读预览 + 跳转编辑**，内联编辑仅限「新建在线表单初稿」。流程保存只记录 `formId + formVersionId` 精确引用。
- **展示层（分阶段融合）**：先补只读投影可读性（B3），再引入「表单字段对照侧栏」向同屏体验演进（WP4），不推翻 MIMIC 唯一形态。

---

## 1. 关键架构决策（ADR）

### AD-1 融合形态：数据层统一，视觉层渐进，保留 MIMIC 唯一形态

**决策**：不重写 BPMN / 不引入第二套设计器；沿用现有 `FieldDescriptor` 统一数据面；视觉融合按 WP4 分阶段（只读对照侧栏 → 双栏编辑评估）推进。

**理由**：FR-1.3 明确 MIMIC 为唯一形态；当前数据层融合已相当充分（条件/办理人/字段权限三处同源消费），真正短板是视觉割裂与字段迁移。改造视觉的收益远大于风险，但不应急于一次性推倒重来。

**约束**：新增 UI 一律走 `@mud/ui` / 语义类 + `--mud-*` token；共享包（`@mud/workflow/src/core`）不得依赖 UI 运行时；app 端不受影响（设计器仅 PC）。

### AD-2 表单版本唯一真源：流程设计器只读预览 + 跳转，内联仅限新建初稿

**决策**：

- 流程设计器「表单设计」Tab：
  - **新建在线表单**（`formBinding.kind === 'ONLINE' && !formId`）：允许内联编辑初稿，保存时由后端创建表单头 + 首个草稿版本（现状能力保留）。
  - **已绑定在线表单**（`formId` 存在）：改为**只读预览**当前绑定的精确版本 Schema，提供「去表单库编辑 / 发布新版本」按钮跳转；不再在此内联提交 schema。
- 流程保存载荷 `form.mode==='online'` 时，节点永远只带 `formId + formVersionId`（+ `expectedRevision`），**不再携带已绑定表单的 schema 内容**。
- 版本演进走表单库：改内容 → 复制为下一草稿版本 → 发布 → 回流程设计器重选精确版本。

**理由**：FR-2.1「发布后版本不可变，改内容须复制为下一草稿版本」与 FR-2.10「发起时固化版本」要求版本真源唯一。当前「流程内直接改已发布表单」会让 `formVersionId` 与实际 Schema 脱节，是典型的生产事故源。

**约束**：跳转复用现有隐藏菜单路由 `/workflow/formCenter/library`（种子 `formCenter/library`）与 `/workflow/formDesign/index`（种子 `formDesign/index`），不新增路由；`expectedFormContentHash` 并发保护保留用于「新建初稿」路径。

### AD-3 字段目录三态：区分「未就绪 / 就绪且空 / 就绪有字段」

**决策**：在校验链引入目录「就绪度」概念，而不是仅靠 `fieldDescriptors === undefined` 判定：

- `fieldDescriptors === undefined` → **未就绪**，字段相关校验**降级为不校验**（不误报 error），仅保留 `onlineVersionWarning` 等提示。
- `fieldDescriptors === []` → **就绪但空**，正常校验（真正的空表单，引用任何字段都应报「字段未声明」）。
- `fieldDescriptors` 非空 → 正常校验。

**落地要点**：`ValidationContext` 的 `hasFieldCatalog` 判定语义保持不变（依据是否 `!== undefined`），但 `use-flow-lifecycle` 在「ONLINE 有 formId、无 formVersionId、且本地无 `formDesign.schema`」时，**保持 `fieldDescriptors` 为 `undefined`（未就绪）而非 `[]`**，从而让 `use-flow-derived` 传给 `validateDocument` 的是 `undefined`，触发降级。

**理由**：B1 的根因就是把「版本缺失导致目录拿不到」错误地赋成了 `[]`，使 `hasFieldCatalog=true` 但 `descriptorsByPath` 为空，所有 `formData.*` 条件被判「字段未声明」error。三态化可从根上消除该矛盾，且不引入新的布尔开关。

### AD-4 字段演进：显式失效引用修复，不做隐式自动改

**决策**：不在字段重命名时隐式改写流程文档（表单设计器无稳定改名钩子，且隐式改写会污染撤销栈、难以审计）；改为在流程设计器内提供**「失效引用修复」**能力：扫描文档中所有 `condition` / `assignments.variable` / `ext.FieldPermission` 对字段的引用，与当前 `fieldDescriptors` 比对，列出失效项，支持「逐条删除 / 映射到新字段 / 批量删除」。

**理由**：符合「保存即校验」（FR-1.6）的既定语义——失效引用本就被拦截为 error；补上「一键定位 + 批量修复」即可把体验从「逐条手改」提升到「向导式修复」，而不引入脆弱的隐式改写。

### AD-5 只读投影回填字段标题

**决策**：`projectWorkflowForm` 增加可选入参 `titleByPath`（`Record<string,string>`），`fields[].label` 优先取该映射，缺失再回退 key；由调用方（`use-workflow-task-detail`）注入当前 `fieldDescriptors` 的 `path→title`。

**理由**：B3 使业务用户在只读详情里看到 `amountXxx` 这类技术 key，可读性差；核心是纯函数投影，加可选入参即可，零破坏。

### AD-6 业务描述符对账下沉开发期，不新增运行时依赖

**决策**：为业务表单增加「描述符对账脚手架」（开发期脚本或管理端工具页调用的只读接口），基于既有 `BUSINESS_FORM_MANIFEST` 与真实业务页面字段清单比对，输出漂移报告；运行时不引入自动同步。

**理由**：FR-2.16 规定业务表单字段声明由业务系统实施提供，运行时双写会放大风险；把漂移暴露在开发/配置期是性价比最高的做法。

---

## 2. 目标与非目标

### 2.1 目标

1. 修复 B1/B2/B3 三项违反需求基线的缺陷，且均以自动化测试固化防回归。
2. 收敛在线表单版本真源到表单库，消除「改表单不生效」类生产隐患。
3. 提升字段演进、只读展示、UI/性能的可用性。
4. 在不推翻 MIMIC 唯一形态与数据层统一描述符的前提下，向「表单 + 流程」更紧密的视觉协同演进。

### 2.2 非目标（明确不做）

- 不引入 BPMN 2.0 / XML 交换 / 任意脚本执行（沿用 FR 取舍）。
- 不重写 MIMIC 设计器或 form-create 引擎；不替换字段描述符体系。
- 不新增权限码、不改菜单 ID 段与种子结构、不改 OpenAPI 契约基线。
- 不改变「一个流程定义只能绑定一张在线表单」（FR-2.8）。
- 不给 home/app 增加设计器（设计器仅 PC）。
- 不顺手修与本方案无关的 warning / 格式 / 重构。

---

## 3. 需求清单（缺陷 → 工作包映射）

| 编号 | 需求 | 来源 | 优先级 | 工作包 |
|---|---|---|---|---|
| R1 | 字段目录未就绪时字段相关校验降级，不误判字段条件为 error | B1 | P1 | WP1 |
| R2 | 在线表单版本真源收敛到表单库；流程内已绑定表单只读预览 + 跳转 | B2 | P1 | WP2 |
| R3 | 只读表单投影回填字段标题 | B3 | P2 | WP3 |
| R4 | 表单字段对照侧栏（同屏融合第一步） | E1 | P2 | WP4 |
| R5 | 失效字段引用修复向导（定位 / 映射 / 批量删除） | E2 | P2 | WP5 |
| R6 | 业务表单描述符开发期对账脚手架 | E3 | P3 | WP6 |
| R7 | 表单设计 Tab 常驻治理 + 表单版本下拉化 | E4 | P3 | WP7 |

---

## 4. 详细方案

### WP1 字段目录降级语义修复（B1 / P1）

**现状**：`use-flow-lifecycle.ts` 的 `watch` 在 ONLINE 且缺 `formVersionId` 时执行 `fieldDescriptors.value = []`；`use-flow-derived.ts:66-82` 的 `onlineVersionWarning` 声称「不阻断」，但 `context.ts:46` 把 `[]` 判定为 `hasFieldCatalog=true`，`decision-validator.ts:174-176` 随即把所有 `formData.*` 条件判为「字段未声明」error。

**目标**：字段目录「未就绪」时字段相关校验降级为不校验（仅提示），符合 FR-1.11 与设计意图。

**改动点**：

| 文件 | 位置 | 改动 |
|---|---|---|
| `frontend/admin/src/views/workflow/components/designer/mimic/composables/use-flow-lifecycle.ts` | 81-92 | ONLINE 且无 `formVersionId` 且无本地 `formDesign.schema` 时，**保持 `fieldDescriptors.value = undefined`**（不再赋 `[]`），并置 `fieldCatalogLoading=false`；保留 `onlineVersionWarning` 由 derived 层统一提示。 |
| `frontend/packages/workflow/src/core/model/validation/context.ts` | 43-47 | 语义不变（`hasFieldCatalog = options.fieldDescriptors !== undefined`）；在注释中明确三态：`undefined`=未就绪降级、`[]`=就绪且空、非空=就绪。 |
| `frontend/admin/src/views/workflow/components/designer/mimic/composables/use-flow-derived.ts` | 60-82 | 确认 `validateDocument` 的入参 `fieldDescriptors` 直接透传 `undefined`（保持现状即可，改动后天然生效）；`onlineVersionWarning` 文案保持「提示补选精确版本」。 |

**实现要点**：

- 仅调整「版本缺失」这一条分支，其余分支（有 schema、有 formVersionId 拉取字段、BUSINESS 描述符解析）不动。
- 保存拦截：`handleSave`（`use-flow-persistence.ts:230-262`）对 `fieldCatalogLoading` 已有拦截，本改动不改变；「未就绪」态下不因目录缺失而报字段 error，但仍会因 `onlineVersionWarning` 提示用户补版本。

**验收**：

- 构造「ONLINE、有 formId、清空 formVersionId、无本地 schema」的文档，且流程含 `formData.xxx` 条件：不再出现「字段未声明」error，只出现「需补选精确版本」warning；保存不被字段错误阻断（但可能被其它校验阻断）。
- 真正的空表单（`fieldDescriptors === []`）仍对引用字段报「字段未声明」error（回归用例）。

---

### WP2 表单版本唯一真源治理（B2 / P1）

**现状**：`FormDesignTab.vue:295-365` 在 `isOnline` 时始终渲染可写 `WorkflowFormDesigner`（`@update:model-value="updateSchema"` 写回 `draft.formDesign.schema`）；`use-flow-persistence.ts:141-160` 在 `formId` 存在且 schema 与基线不同时把 schema 随保存提交。这与表单库（`form/design.vue`）构成双写入口，且 `formVersionId` 不保证跟随。

**目标**：流程设计器对已绑定在线表单只读预览 + 跳转编辑；内联编辑仅限「新建在线表单」；保存载荷不再携带已绑定表单 schema（对齐 FR-2.1 / FR-2.10）。

**改动点**：

| 文件 | 位置 | 改动 |
|---|---|---|
| `frontend/admin/src/views/workflow/components/designer/mimic/components/FormDesignTab.vue` | 49-60、117-138、295-365 | 新增 `isBoundOnline = isOnline && !!binding.formId`；已绑定态渲染 `WorkflowFormDesigner :readonly="true"`（只读预览），并在头部提供「去表单库编辑 / 发布新版本」按钮跳转 `/workflow/formDesign/index?id=...`（有版本权限时）或 `/workflow/formCenter/library`；`isNewOnline` 才保留可写 + `updateSchema` 提交。删除已绑定态下调用 `updateSchema` 的路径。 |
| `frontend/admin/src/views/workflow/components/designer/mimic/composables/use-flow-persistence.ts` | 127-160 | `buildFormPayload` 在 `binding.formId` 存在时**不再派生/携带 schema**，只返回 `{ mode:'online', formId, formVersionId, expectedFormContentHash }`；schema 仅 `!binding.formId`（新建）时携带。 |
| `frontend/admin/src/views/workflow/components/designer/mimic/panels/FlowPropertiesPanel.vue` | 237-263、285-301 | 切换/选择在线表单时维持既有「清空 `formDesign`、用 `formId+formVersionId` 绑定」的语义（已基本满足），校验与 WP2 一致：选表单后自动带出首选版本（`303-331`）后即为「已绑定」只读态。 |

**实现要点**：

- 「已绑定只读预览」需要加载绑定版本 Schema 供展示：沿用 `FormDesignTab.vue:181-201` 的 `flowFormVersion(formId, formVersionId)` 拉取，只在只读态展示，不写回 draft。
- 新建在线表单路径（`isNewOnline`）保留 `formCode/formName/categoryId` 填写与可写设计器，保存由后端创建表单头 + 首草稿版本；`expectedFormContentHash` 并发保护对该路径继续有效。
- 版本演进：改内容 → 表单库「保存草稿 → 发布」→ 回流程设计器在 `FlowPropertiesPanel`（表单版本下拉，见 WP7）选择新发布版本 → 保存流程。

**后端契约确认项（必须在实施前对齐，写入 PR 说明）**：

- `saveDesignerJson` 对 `form.mode='online'` 且带 `formId` 时，若**不携带 schema**，后端须只校验并记录绑定，不修改表单内容、不新建版本（预期现状即如此，需与 `backend/modules/Workflow` 保存 Handler 核对一次）。
- 若后端历史上对「带 formId 的 schema」会自动建草稿版本，应在本次一并约定：流程保存入口**拒绝**带 schema 的已绑定表单载荷（服务端兜底），从两端共同保证版本真源唯一。

**验收**：

- 流程设计器内打开已绑定在线表单，设计器只读、无编辑入口；点击「去表单库编辑」正确跳转。
- 流程保存请求体不含已绑定表单 schema；仅含 `formId/formVersionId/expectedRevision`。
- 新建在线表单路径仍可内联编辑并保存为首个草稿版本。
- 版本升级：表单库发布 v2 后，流程重选 v2 再发布，新旧实例按各自固化版本渲染（FR-2.10）。

---

### WP3 只读表单投影回填字段标题（B3 / P2）

**现状**：`workflow-projection.ts:147-154` 中 `fields[].label = key`（技术字段名），`WorkflowReadonlyForm.vue:30-46` 直接展示 `field.label`。

**目标**：只读投影展示表单字段标题，缺失回退 key。

**改动点**：

| 文件 | 位置 | 改动 |
|---|---|---|
| `frontend/packages/workflow/src/core/workflow-projection.ts` | 131-163 | `projectWorkflowForm(executionForm, fallbackValues, titleByPath?)` 增加可选 `titleByPath`；`fields[].label = titleByPath?.[key]?.trim() || key`。 |
| `frontend/packages/workflow/src/core/workflow-projection.ts` | 182-210 | `projectWorkflowDetail(source)` 的 source 增加可选 `titleByPath`，透传给 `projectWorkflowForm`。 |
| `frontend/packages/workflow/src/views/composables/use-workflow-task-detail.ts` | 40-50 | 组装 `projectWorkflowDetail` 时，若已有字段描述符（或从实例/定义上下文可取 `path→title`）则注入 `titleByPath`。若无描述符来源，则保持回退 key（不新增运行时依赖）。 |

**实现要点**：

- `titleByPath` 为可选、纯数据入参，`@mud/workflow/src/core` 不引入 UI/Vue 依赖（符合 core 边界）。
- 描述符来源：若任务详情已持有 `fieldDescriptors`（执行表单接口返回）则直接用；否则可由后端在单据投影中补充 `fieldLabels`，本次若后端不便扩展，则先保证「能拿到描述符的路径」回填，其余回退 key（分阶段）。

**验收**：

- 在线表单任务只读详情中，字段显示为表单设计标题（如「金额」）而非 `amountXxx`；取不到标题时回退 key，不报错。
- 纯函数单测覆盖：`titleByPath` 命中 / 未命中 / 空标题三种。

---

### WP4 表单字段对照侧栏（E1 / P2，同屏融合第一步）

**现状**：`MimicDesigner.vue:153-207` 中「表单设计」与「流程设计」为互斥 Tab；流程 Tab 右侧属性面板（`169-180`）随选中节点变化。

**目标**：在流程设计 Tab 内提供**只读「表单字段」对照侧栏**（或可折叠面板），实时展示当前绑定表单的字段清单（标题 + path + 类型 + 可条件/可权限标记），点击字段可高亮引用它的节点，降低切 Tab 成本。

**改动点**：

| 文件 | 位置 | 改动 |
|---|---|---|
| `frontend/admin/src/views/workflow/components/designer/mimic/MimicDesigner.vue` | 153-207 | 流程 Tab 布局增加可折叠「字段对照」区域（左大纲与右属性之间的窄栏，或右属性面板增加「字段」子页签），数据源为 `lifecycle.fieldDescriptors`。 |
| 新增组件 | `designer/mimic/components/FieldReferencePanel.vue` | 只读渲染 `fieldDescriptors`；提供「被哪些节点条件/办理人/字段权限引用」的检索（基于 `document` 反向扫描）。遵守组件预算（SFC ≤ 600 / `script setup` ≤ 250 行），必要时拆子组件。 |
| `use-flow-derived.ts` / 新增 composable | — | 提供 `fieldUsage` 派生：`fieldPath → { conditions: stepId[], approvers: stepId[], permissions: stepId[] }`，供对照栏高亮与跳转。 |

**分阶段**：

- **M2**：只读字段对照侧栏 + 点击定位（本方案主交付）。
- **M3（评估）**：视使用反馈再评估「表单 + 流程」真正双栏编辑（钉钉形态），届时单独评审工作量与组件预算豁免，不在本方案强制。

**约束**：侧栏为只读，不引入表单设计的第二编辑面（避免与 WP2 版本真源冲突）；新增 UI 走 `@mud/ui` 与设计 token；i18n 文案入命名空间。

**验收**：

- 流程设计 Tab 可查看绑定表单全部字段及其类型/能力标记；点击字段能定位到引用它的节点；无绑定时显示空态引导。

---

### WP5 失效字段引用修复向导（E2 / P2）

**现状**：表单字段重命名/删除后，`decision-validator.ts:174-176`（条件字段）、`node-validator.ts:227-240`（字段权限目标）会报 error，但无迁移/批量修复入口。

**目标**：提供「失效引用修复」向导：扫描失效引用 → 列出 → 逐条删除 / 映射到新字段 / 批量删除。

**改动点**：

| 文件 | 位置 | 改动 |
|---|---|---|
| `frontend/admin/src/views/workflow/components/designer/mimic/composables/use-flow-derived.ts` | — | 新增 `staleFieldRefs` 派生：遍历文档条件 AST、`branch.assignments[].variable`、`step.ext.FieldPermission` 行，与 `descriptorsByPath` 比对，产出 `{ kind, stepId, field, location }[]`。 |
| 新增组件 | `designer/mimic/components/StaleRefDrawer.vue` | 展示失效引用清单，支持「映射到新字段」（下拉选择现有字段）/「删除该引用」/「全部删除」；操作经 `editor.commit` 改文档（保留撤销）。 |
| `ProblemDrawer.vue` / `DesignerHeader.vue` | — | 在问题抽屉与顶部问题入口聚合「失效引用」分类，提供「修复」按钮打开向导。 |

**实现要点**：

- 映射操作：条件 AST 改 `compare.field` 的 `formData.oldPath → formData.newPath`；字段权限行改 `field`；规则集赋值改 `variable`。全部走 `commit` + `historyKey`，可撤销。
- 与 WP1 协同：WP1 修「未就绪降级」，WP5 修「就绪后失效引用的批量修复」，二者互补。

**验收**：

- 表单删除某字段后，流程设计器问题抽屉出现「失效引用 N 条」，打开向导可逐条映射或批量删除；修复后保存校验通过。
- 撤销/重做可复原修复操作。

---

### WP6 业务表单描述符对账脚手架（E3 / P3）

**现状**：`BusinessDescriptorEditor.vue`（646 行）人工维护字段描述符，与真实业务页面字段可能漂移；`form-binding.ts:95-174` 校验结构但不比对真实页面。

**目标**：开发/配置期提供对账报告（漂移：描述符有页面无 / 页面有描述符无 / 类型不一致），不引入运行期自动同步。

**改动点**：

| 文件 | 位置 | 改动 |
|---|---|---|
| `frontend/packages/workflow/src/core/business-form-manifest.ts` / `business-descriptor-examples.ts` | — | 复用 `BUSINESS_FORM_MANIFEST`；新增「描述符 vs 清单字段」纯函数比对 `diffBusinessDescriptor(route, descriptor)`，返回漂移项（纯逻辑、可单测）。 |
| 业务表单清单维护处 | — | 由业务端在注册 manifest 时同步声明字段清单（若已有则复用）；提供一个 Node 脚本或管理端只读工具页调用比对，输出报告。 |

**约束**：不改变 FR-2.16「业务系统实施提供字段声明、设计器引用」的既定分工；脚手架只读、不写库。

**验收**：

- 对某已登记业务表单运行对账，能列出描述符与真实字段的漂移项；零漂移时输出「一致」。

---

### WP7 表单设计 Tab 常驻治理 + 表单版本下拉化（E4 / P3）

**现状**：`MimicDesigner.vue:198-207` 表单 Tab 用 `v-show` 常驻重量级 form-create 设计器；`FlowPropertiesPanel.vue:508-524` 表单版本用可自由输入的 `AutoComplete`。

**目标**：降低常驻开销；版本选择改为受控下拉（草稿/已发布/失效带状态标识），杜绝非法手输。

**改动点**：

| 文件 | 位置 | 改动 |
|---|---|---|
| `MimicDesigner.vue` | 198-207 | 经 WP2 改造后，表单 Tab 主体已在「已绑定」态为只读预览、仅「新建」态为可写；将 `v-show` 改为 `v-if`（状态由 `document.formDesign` 单一真源承载，切 Tab 不丢），避免重量级设计器常驻。实施前确认表单初稿无「未提交暂存」依赖组件内部状态（当前 schema 真源在 `document`，可安全 `v-if`）。 |
| `FlowPropertiesPanel.vue` | 303-331、504-529 | 表单版本 `AutoComplete` 改 `Select`：选项来自 `flowFormVersions(formId)`，label 带状态图标（草稿/已发布/失效），失效版本禁用；下拉带搜索。符合「选项用下拉 + 高亮项带图标」的既有 UI 偏好。 |
| `FormDesignTab.vue` | 355 | 表单设计器高度 `h-[calc(100vh-360px)]` 改为基于父容器 `flex-1 min-h-0`，避免嵌套滚动条与窗口尺寸偏差。 |

**验收**：

- 切换 Tab 不重建无谓的重量级设计器（`v-if` 生效且切回状态不丢）。
- 表单版本只能从下拉选择，失效版本不可选且标注状态图标。
- 表单设计区无双重滚动条。

---

## 5. 改动清单总表

### 5.1 前端（admin 端）

| 文件 | 工作包 | 改动摘要 |
|---|---|---|
| `designer/mimic/composables/use-flow-lifecycle.ts` | WP1 | 版本缺失时 `fieldDescriptors` 保持 `undefined`（降级） |
| `designer/mimic/composables/use-flow-derived.ts` | WP1/WP5 | 降级透传；新增 `staleFieldRefs` |
| `packages/workflow/src/core/model/validation/context.ts` | WP1 | 注释明确三态语义（逻辑不变） |
| `designer/mimic/components/FormDesignTab.vue` | WP2/WP7 | 已绑定只读预览 + 跳转；高度自适应 |
| `designer/mimic/composables/use-flow-persistence.ts` | WP2 | 已绑定表单不携 schema |
| `designer/mimic/panels/FlowPropertiesPanel.vue` | WP2/WP7 | 版本下拉化；绑定语义对齐 |
| `packages/workflow/src/core/workflow-projection.ts` | WP3 | `titleByPath` 回填 label |
| `packages/workflow/src/views/composables/use-workflow-task-detail.ts` | WP3 | 注入 `titleByPath` |
| `designer/mimic/MimicDesigner.vue` | WP4/WP7 | 字段对照侧栏；表单 Tab `v-if` |
| `designer/mimic/components/FieldReferencePanel.vue`（新增） | WP4 | 只读字段对照 |
| `designer/mimic/components/StaleRefDrawer.vue`（新增） | WP5 | 失效引用修复向导 |
| `packages/workflow/src/core/business-form-manifest.ts`（增强） | WP6 | `diffBusinessDescriptor` 纯函数 |

### 5.2 后端（仅在契约确认需要时）

| 范围 | 工作包 | 改动 |
|---|---|---|
| `backend/modules/Workflow` 定义保存 Handler | WP2 | 兜底校验：`form.mode='online'` 且带 `formId` 时拒绝携带 schema；不做其它逻辑变更。仅在实施前确认现状不满足时才落地。 |

### 5.3 测试

| 类型 | 覆盖点 |
|---|---|
| 单元测试（core） | WP1 三态校验分支；WP3 `projectWorkflowForm.titleByPath`；WP5 `staleFieldRefs` 比对；WP6 `diffBusinessDescriptor` |
| 组件测试（admin） | WP2 已绑定只读/新建可写；WP4 对照侧栏渲染与定位；WP5 修复向导操作与撤销 |
| 集成/门禁 | `pnpm lint && pnpm typecheck && pnpm test:unit`；涉及构建/依赖边界时 `pnpm gate` |

---

## 6. 实施计划与门禁

### 6.1 分阶段（里程碑）

| 阶段 | 范围 | 目标 |
|---|---|---|
| **M1（Bug 优先）** | WP1、WP2、WP3 | 消除三项违背需求基线的缺陷；WP2 后端契约先对齐 |
| **M2（增强核心）** | WP4、WP5 | 字段对照侧栏 + 失效引用修复向导 |
| **M3（治理/打磨）** | WP6、WP7，并评估双栏编辑 | 对账脚手架、UI/性能治理 |

### 6.2 门禁（每阶段交付前）

在 `frontend/` 执行：

```powershell
pnpm lint && pnpm typecheck && pnpm test:unit
```

- 修改构建配置 / 依赖边界 / 共享包依赖 / 产物时追加 `pnpm gate`（注入完整 HTTPS `VITE_API_BASE_URL`）。
- 若 WP2 触及后端保存 Handler：`cd backend && ./tools/gate.ps1`（本机若无 PS7 则按记忆「gate.ps1 需 PowerShell 7」改用 dotnet 等价命令矩阵）；后端契约变更须先 `./tools/contract-gate.ps1` 审查基线 diff。
- i18n / 字典 / 组件预算：新增文案走命名空间（`check:i18n` / `check:i18n-namespaces`）；新增组件纳入 `component-budgets.json` 预算（`check:component-budgets`）。

---

## 7. 测试与验收策略

1. **每个工作包先写失败用例再实现**（TDD 轻量）：WP1 的「未就绪不误判」、WP2 的「已绑定只读、载荷不含 schema」、WP3 的「label 回填」必须有对应断言，作为防回归基线。
2. **契约对齐**：WP2 修改前后各留存一次保存请求体快照（不含已绑定 schema），纳入 PR 说明。
3. **人工验收清单**（设计器交互类，自动化难覆盖）：
   - 新建在线表单 → 内联编辑 → 保存 → 表单库可见首草稿版本。
   - 已绑定在线表单 → 只读 + 跳转编辑 → 表单库发布 v2 → 流程重选 v2 → 发布 → 新老实例版本各自正确。
   - 表单库删除某字段 → 回流程设计器 → 问题抽屉出现失效引用 → 向导批量删除/映射 → 保存通过。
   - 只读办理详情字段显示表单标题。
4. **门禁全绿**才算交付；不满足项不得以「已知问题」放行。

---

## 8. 风险与回滚

| 风险 | 影响 | 缓解 |
|---|---|---|
| WP2 改变保存载荷语义，若后端仍按旧逻辑期待 schema | 保存失败或行为不符 | 实施前与后端核对保存 Handler；服务端兜底「拒绝已绑定表单携带 schema」；灰度以新建流程验证 |
| WP1 降级后可能放过「本应校验」的失效条件 | 校验被弱化 | 严格限定仅「版本未就绪」分支降级；`onlineVersionWarning` 强提示；补「就绪且空」仍报错的回归用例 |
| WP4 新增侧栏/组件触碰组件预算（600/250 行） | 门禁红 | 拆子组件或提取 composable；新增前登记预算 |
| WP5 映射操作改坏文档 | 数据错误 | 全部经 `commit` 保撤销；提供预览与逐条确认 |
| 新增 i18n 文案遗漏命名空间 | `check:i18n` 红 | 文案统一入 `pages.workflow.*`，双语齐全 |

**回滚**：各工作包改动集中在少数文件且相互低耦合，可按 WP 独立 revert；WP2 若后端契约未就绪则先回退到「仅只读预览、不改保存载荷」，保留其余 Bug 修复收益。

---

## 9. 附录：审查发现 → 方案映射

| 审查发现（原编号） | 本方案 | 处理定性 |
|---|---|---|
| P1-1 D9 空目录误判字段条件 | WP1 / R1 | Bug 修复 |
| P1-3 流程内可编辑已发布表单、双写入口 | WP2 / R2 | Bug 修复（版本真源） |
| P2-6 只读投影 label=key | WP3 / R3 | Bug 修复（可读性） |
| P2-5 表单/流程非同屏 | WP4 / R4 | 功能完善（分阶段） |
| P1-2 字段改名/删除无迁移 | WP5 / R5 | 功能完善（基线要求保存即校验，缺迁移工具） |
| P1-4 业务描述符双维护 | WP6 / R6 | 功能完善（FR-2.16 既定手工声明，缺对账） |
| P2-7 v-show 常驻重量级设计器 | WP7 / R7 | 工程治理 |
| P2-8 表单版本 AutoComplete 手输 | WP7 / R7 | UI 一致性 |

> 保留优点：`workflow-form-controls.json` 单一清单驱动设计器与字段描述符；条件/办理人/字段权限三处同源消费 `fieldDescriptors`；`flowFormReferences` 引用保护与 `expectedRevision`/`expectedFormContentHash` 并发保护。后续新增控件一律走该清单，不得旁路。

---

## 10. 四方评审结论与方案修订（2026-12-22）

> 本节由产品、架构、开发、测试四方基于**当前代码实况**逐条核对后写入；§0–§9 为原审查方案，若与本节冲突，以本节为准。

### 10.1 现状核对结论（问题是否存在）

| 编号 | 核对结论 | 证据 |
|---|---|---|
| B1 | **成立**。`use-flow-lifecycle.ts:81-85` 在 ONLINE + 有 `formId` + 无 `formVersionId` 时执行 `fieldDescriptors.value = []`；`context.ts:46` 以 `!== undefined` 判定 `hasFieldCatalog`，于是 `decision-validator.ts:174-176` 把所有 `formData.*` 条件判为「字段未声明」error，与 `onlineVersionWarning` 的「只提示不阻断」自相矛盾。 | 已逐行核对 |
| **B1b（评审新增）** | **同类缺陷**。BUSINESS 分支 `parsed.descriptor?.fields ?? []`：缺描述符或描述符非法时同样降级为 `[]`，导致 `formData.*` 条件被硬报 error；而 FR-2.16 明确「缺描述符时保存**软拦截**并给出三动作引导」（`definition-validator.ts:32-43` 已有 blocking warning）。当前硬 error 会越过软拦截，使用户无法保存并看到误导性错误。 | `use-flow-lifecycle.ts:93-100`、`definition-validator.ts:32-43` |
| B2 | **成立且更严重**。`FormDesignTab.vue` 对已绑定在线表单始终渲染可写设计器（`:readonly="disabled"`），并在 `:update:model-value="updateSchema"` 中写回 `document.formDesign.schema`；`use-flow-persistence.ts:156-157` 在 schema 与基线不同时随保存提交。后端 `WorkflowDesignerFormService.PrepareOnlineAsync:62-80` 收到 `formId + 不同 schema` 会**自动新建/改写草稿版本**并回传新 `formVersionId`——流程保存静默改表单草稿，版本真源确凿被破坏。 | 前后端均已核对 |
| B3 | **成立**。`workflow-projection.ts:147-154` 中 `label: key`；`WorkflowReadonlyForm.vue` 直接展示 `field.label`。另核对：执行接口返回的 `WorkflowExecutionForm.form` 为 `FlowFormVo`（含 `formContent`），**不含字段标题**。 | 已核对 |
| E1–E4 | **成立**。互斥 Tab（`MimicDesigner.vue:153-207`）、失效引用只报错不迁移（`node-validator.ts:227-240` / `decision-validator.ts:174-176`）、业务描述符双维护、`v-show` 常驻与 `AutoComplete` 手输（`FlowPropertiesPanel.vue:508-524`）。 | 已核对 |

**结论**：B1/B2 必须修（违背需求基线且造成数据一致性风险）；B3 应修；B1b 与 B1 同根因，应同批修复；E1–E4 属增强，按优先级排期。

### 10.2 产品经理视角

1. **必要性**：B2 是生产事故源（流程保存静默改表单草稿），B1/B1b 使「配置未完成」被当成「数据非法」，两者都直接违反基线；优先交付正确。
2. **业务链路完整性缺口（需补齐）**：
   - WP1 只改 `lifecycle`，但 `FormDesignTab.vue:178-180` 在 ONLINE + 有 `formId` + 无 `formVersionId` 且本地无 schema 时抛 `needVersion` 错误，仍会在「表单设计」Tab 显示硬错误，与「提示不阻断」口径不一致 → 并入 WP2，改为空态引导。
   - WP2 未定义「已绑定但无精确版本」时的只读预览数据来源；应明确：**无版本时不加载 schema，展示空态 + 「去表单库选择/发布版本」入口**。
   - WP2 未说明「保存后自动带出精确版本」的既有行为：后端在无 `formVersionId` 时会解析工作版本并经 `Prepared.Binding` 回传，前端 `applySaveResult` 会用 `result.formVersionId` 回填。这是期望行为（保存一次即补版本），应写入验收，避免被当成 bug 返工。
   - WP5 映射目标必须限定为「当前目录中存在且 `conditionable`/`permissionable` 的字段」，映射到不可用字段应在向导中禁用并提示，否则会把 error 从「字段未声明」换成「字段不支持条件」。
   - WP6 依赖「真实业务页面字段清单」，但当前 `BUSINESS_FORM_MANIFEST` 只有 `titleKey/descriptionKey`，**没有字段清单**；方案需先扩展清单结构（新增 `fields` 声明），否则无从比对——这是被低估的前置改动。
3. **最优性判断**：AD-1/AD-2/AD-3/AD-5 方向正确且改造成本低、收益明确；AD-4（显式修复）优于隐式改写，符合「保存即校验」语义；AD-6 下沉开发期合理。**WP4/WP6/WP7 可延后**，WP5 价值最高（把逐条手改提升为向导式修复）。

### 10.3 系统架构师视角

1. **前后端链路完整性**：WP2 前端不携 schema 后，后端 ONLINE 分支进入 `input.Schema is null` 路径（`WorkflowDesignerFormService.cs:57-61`）：`EnsureExpected(expectedFormContentHash)` 后 `Prepared(form, selected)`，`selected` 由 `formVersionId` 精确解析或回落工作版本，链路成立、无需新增端点。
2. **后端兜底决策（修订）**：现状**不满足**「不携 schema 只记录绑定」，因此按 §5.2 落地拦截。位置在 `SaveDesignerDefinitionCommandHandler` 的 `case "ONLINE"` 内、调用 `PrepareOnlineAsync` 之前：`FormId` 非空且 `Schema` 非空白 → 抛 `DomainException("已绑定在线表单不可通过流程保存修改内容，请前往表单库编辑")`。`WorkflowDesignerFormService` 的内部草稿能力保留给表单库自身入口，不在本次裁剪。
3. **与现有架构的冲突检查**：无冲突。`@mud/workflow/src/core` 保持纯逻辑、不引入 UI/Vue（符合 `check:boundaries`）；admin 侧状态仍由 `document` + `fieldDescriptors` 单一真源承载；`v-if` 化不改变撤销栈语义（schema 真源在 `document`）。
4. **并发保护**：无 schema 时 `expectedFormContentHash` 仍对 `selected.FormContent` 生效（`WorkflowFormContentHash.EnsureExpected`），不因拦截而丢失并发保护；契约语义需在契约测试中固化。
5. **风险补充**：拦截后老草稿里可能残留「流程内编辑产生但未发布的草稿版本」，项目未发布，允许一步到位不做清理；仅在 PR 说明中记录该语义变更。

### 10.4 高级程序员视角（重复与冗余）

1. **WP3 复用既有能力**：标题来源优先复用 `extractFormFields(parseFormRule(formContent))`，**不要**新写一份 schema→title 解析，避免与 `form-schema/fields.ts` 漂移（`pnpm check:dup` 会拦）。
2. **WP4 与 WP5 共用扫描器**：两者都要遍历条件 AST / `assignments.variable` / `ext.FieldPermission`。应在 core 新增单一 `collectFieldReferences(document)`，产出统一引用清单，`fieldUsage` 与 `staleFieldRefs` 各自派生，禁止两套扫描实现。
3. **WP5 文档改写集中化**：三处改写（条件 AST `compare.field`、赋值 `variable`、字段权限行 `field`）用一个 mutator 模块，全部经 `commit` + `historyKey`，保证撤销一致。
4. **WP6 落点**：纯函数放 `@mud/workflow/core`（可单测、可被管理端工具页调用），脚本放 `frontend/scripts/`，避免在 admin 视图内堆逻辑导致组件预算超限。
5. **无冗余功能**：未发现与现有 `flowFormReferences`（表单删除/失效前引用保护）、`VersionDiffDrawer`、`ProblemDrawer` 重复的实现；WP5 的「失效引用」是 `ProblemDrawer` 已有 error 的分类聚合 + 修复动作，属增强而非重写。

### 10.5 测试方案评估与补强

原 §5.3 / §7 方向正确，但偏「类型清单」，缺少用例与断言归属。补强后的必备用例矩阵如下（TDD：先失败用例后实现）：

| 工作包 | 层级 | 必备用例（断言点） | 归属文件 |
|---|---|---|---|
| WP1 | core 单测 | `validateDocument`：目录 `undefined` → 字段相关校验跳过；`[]` → 引用字段报「字段未声明」；非空 → 正常校验 | `packages/workflow/src/core/model/validation/__tests__/`（新建或就近） |
| WP1 | admin 单测 | ONLINE 无版本 → `fieldDescriptors` 保持 `undefined` 且 `fieldCatalogLoading=false`；BUSINESS 缺描述符 → 同上 | `composables/__tests__/use-flow-lifecycle.test.ts` |
| WP1b | core 单测 | BUSINESS 缺描述符 + 存在 `formData.*` 条件时，`issues` 无字段 error，仅 blocking warning | 同上 |
| WP2 | admin 单测 | `buildFormPayload`：有 `formId` 不带 schema（仅 `formId/formVersionId/expectedFormContentHash`）；无 `formId` 带 schema/编码/名称 | `composables/__tests__/use-flow-persistence.test.ts` |
| WP2 | admin 组件 | 已绑定态设计器 `readonly=true` 且无 `updateSchema` 提交；无版本时空态 + 跳转入口；新建态可写 | `components/__tests__/form-design-tab.test.ts` |
| WP2 | 后端 | 保存 Handler：`formId + schema` → 拒绝；`formId` 无 schema → 仅绑定；无 `formId` 有 schema → 建首草稿版本 | `backend/tests/MudAdmin.Workflow/*` |
| WP3 | core 单测 | `projectWorkflowForm` 的 `titleByPath`：命中 / 未命中 / 空标题（trim 后回退 key）三种 | `core/__tests__/workflow-projection.test.ts` |
| WP3 | views 单测 | 执行表单含 `formContent` 时注入标题；无 `formContent` 时回退 key 不报错 | `views/composables/__tests__/` |
| WP4 | core 单测 | `collectFieldReferences`：条件/赋值/字段权限三类引用聚合正确 | `core/__tests__/` |
| WP4 | admin 组件 | 对照侧栏渲染字段清单；点击字段定位引用节点；无绑定空态 | `components/__tests__/` |
| WP5 | core 单测 | `staleFieldRefs` 检出失效项；映射 mutator 三处改写正确且可撤销 | `core/__tests__/` + `composables/__tests__/` |
| WP5 | admin 组件 | 抽屉列出失效引用；逐条删除/映射/批量删；修复后保存校验通过 | `components/__tests__/` |
| WP6 | core 单测 | `diffBusinessDescriptor`：多/少/类型不一致/零漂移 | `core/__tests__/business-form-manifest.test.ts` |
| 门禁 | 集成 | `pnpm lint && pnpm typecheck && pnpm test:unit`；触及共享包/构建追加 `pnpm gate`；后端 `contract-gate.ps1`（若基线变更须先 `-UpdateBaseline` 人工审查） | — |

**结论**：测试方案需要按上表补齐用例与断言后再进入实现，否则「先写失败用例」无法落地。

### 10.6 方案修订汇总（实施以本节为准）

| 修订 | 内容 | 影响工作包 |
|---|---|---|
| R-A | WP1 增加 BUSINESS 分支：缺描述符/描述符非法时保持 `fieldDescriptors === undefined`（未就绪），与 ONLINE 同口径 | WP1 |
| R-B | WP2 增加「已绑定无精确版本」空态与跳转；明确保存后自动带出精确版本的既有行为并写入验收 | WP2 |
| R-C | WP2 后端兜底确定为**必须实施**（拦截 `formId + schema`），位置在 Handler 层 | WP2 |
| R-D | WP3 标题来源确定为复用 `extractFormFields(parseFormRule(formContent))`，新增 core 纯函数 `fieldTitleMap`，**不改后端执行接口**（避免黄金报文基线与 OpenAPI 变更）；后端扩展为后续可选项 | WP3 |
| R-E | WP4/WP5 共用 core `collectFieldReferences`，禁止双扫描实现 | WP4/WP5 |
| R-F | WP5 映射候选限定为目录内可用字段（按用途校验 `conditionable`/`permissionable`） | WP5 |
| R-G | WP6 先扩展 `BUSINESS_FORM_MANIFEST` 条目结构新增 `fields` 声明（业务端提供），再实现 `diffBusinessDescriptor` | WP6 |
| R-H | 测试按 §10.5 矩阵补齐用例与断言，再进入编码 | 全部 |