# 流程设计功能验证与交互缺陷分析报告

| 项目     | 内容                                                                 |
| -------- | -------------------------------------------------------------------- |
| 文档版本 | v1.0                                                                 |
| 分析日期 | 2026-12-09                                                           |
| 分析角色 | 产品经理 / 系统架构师                                                |
| 分析范围 | 管理端流程设计器（`frontend/admin/src/views/workflow/processDefinition/design.vue`）及其牵涉的表单绑定、字段描述符、保存/发布/运行时消费全链路 |
| 触发场景 | 用户在流程设计页看到红色提示「业务表单缺少字段描述符，请在「表单设计」中配置」，但按提示操作仍无法完成配置 |
| 结论     | **主链路（定义解析、保存命令、语义校验、发布拦截、运行时消费）前后端契约基本一致，但“业务表单（BUSINESS）模式”的配置闭环存在确定性缺陷：报错文案指向的修复入口实际不可用（只有一段裸 JSON 文本框）、错误分级将“待配置”升级为阻断性错误、保存/发布被锁死后没有低门槛出路。属于典型的“提示不可操作”型产品缺陷，并伴随状态一致性风险（见 P0-1/P0-2/P1-1~P1-3）。** |

---

## 一、验证对象与方法

### 1.1 验证对象

| 层次       | 关键文件                                                                                                                                                       |
| ---------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 页面容器   | `frontend/admin/src/views/workflow/processDefinition/design.vue`（只读预览 / 编辑模式分流、版本切换）                                                          |
| 设计器主体 | `frontend/admin/src/views/workflow/components/designer/mimic/MimicDesigner.vue`（字段目录装载 watch、问题注入、保存/发布拦截）                                  |
| 基础设置   | `.../mimic/panels/FlowPropertiesPanel.vue`（流程属性、“表单类型”三选一、业务路由输入）                                                                          |
| 表单设计   | `.../mimic/components/FormDesignTab.vue`（在线表单设计器；BUSINESS 模式的描述符 JSON 编辑）                                                                     |
| 前端核心   | `frontend/packages/workflow/src/core/model/parse.ts`、`model/validate.ts`、`form-binding.ts`、`form-field-descriptor.ts`、`business-form.ts`、`business-form-registry.ts` |
| 契约       | `frontend/packages/contracts/src/workflow.ts`（`WorkflowBusinessFormDescriptor`、`DesignerSaveFormBo`、`DefJson`）                                               |
| 文案       | `frontend/packages/foundation/src/i18n/langs/zh-CN/pages/workflow/mimic.json`                                                                                   |
| 后端保存   | `backend/modules/MudAdmin.Modules.Workflow/Application/Definitions/DesignerCommands.cs`、`WorkflowDesignerValidationService.cs`                                |
| 后端校验   | `.../Application/Forms/WorkflowBusinessFormDescriptorValidator.cs`（描述符 Schema 与存储）                                                                      |
| 后端查询   | `.../ReadModels/GetDesignerDefinitionQueryHandler.cs`、`Application/Definitions/FlowDefinitionJson.cs`                                                         |
| 演示数据   | `.../Install/WorkflowDemoFormDescriptor.cs`（唯一样例来源）                                                                                                     |
| 运行时消费 | `frontend/home/src/views/workflow/task/workflow-task-page.vue`、`docs/需求说明-03-工作流.md`（FR-2.8/2.11/3.4）                                                  |

### 1.2 验证方法

1. **静态链路走查**：按「界面操作 → 前端状态（formBinding / startExt / formDesign）→ API 载荷（DesignerSaveBo）→ 后端命令/校验 → 持久化 → 运行时消费」逐段核对。
2. **契约核对**：`@mud/contracts/workflow` 与后端 DTO/命令逐字段比对（camelCase、null 省略语义、雪花 ID 字符串化）。
3. **交互走查**：按用户视角模拟“选择业务表单 → 填路由 → 看到报错 → 按提示去表单设计 → 尝试修复 → 保存/发布”的完整路径。
4. **需求对照**：与 `docs/需求说明-03-工作流.md` 的 FR-2.8 / FR-2.11 / FR-3.4 / FR-1.16 对照。
5. **测试覆盖检查**：`form-design-tab.test.ts`、`WorkflowReleaseValidationTests.cs` 等。

### 1.3 验证限制（如实声明）

本次验证未启动完整运行环境（需 MySQL/Redis，且仓库无 CI），**“截图所示状态矛盾”未能在运行时复现**；相关结论基于代码静态走查给出候选路径与复现脚本（见 §六.1 与附录 B），标注为“待回归验证”，不与确定性缺陷混为一谈。

---

## 二、流程设计功能梳理（现状）

### 2.1 用户角色与典型场景

| 角色             | 场景                                                                                     |
| ---------------- | ---------------------------------------------------------------------------------------- |
| 流程管理员/实施  | 在管理端“流程定义 → 流程设计”中搭建流程：基础设置、表单绑定、流程节点、发布。            |
| 业务系统实施人员 | 负责宿主业务页面（如 `/workflow/leave/start`），其表单字段需要被流程条件/权限引用时，需向平台声明“字段描述符”。 |
| 审批人/发起人    | 在业务端（PC/H5/APP）发起或办理，由运行时会按绑定渲染表单。                              |

### 2.2 设计器功能地图

`design.vue` 按 `definitionId + isPublish` 分流：已发布 → 只读预览（`FlowPreviewList` + 模拟）；未发布 → `MimicDesigner` 编辑器。编辑器含四个 Tab：

| Tab       | 组件                        | 职责                                                                 |
| --------- | --------------------------- | -------------------------------------------------------------------- |
| 基础设置  | `FlowPropertiesPanel` + `FlowAdvancedPanel` | 流程名/编码/分类/图标/主题色/说明；**表单类型三选一**（在线/业务/无）；流程监听器等 |
| 表单设计  | `FormDesignTab`             | 在线表单：选表单库表单 + 精确版本 + 表单设计器；**业务表单：一段描述符 JSON TextArea + “应用描述符”按钮** |
| 流程设计  | `StepList`/`ApprovalCard`/`BranchBlock` 等 | 节点编排、条件分支、规则集、办理人、字段权限、超时、自动化等 |
| 发布设置  | `ReleasePanel`              | 版本对比、预检（validate）、发布                                                     |

另有顶栏能力：保存（Ctrl+S）、撤销/重做、复制/粘贴节点、预览、模拟运行、版本切换/对比/复制、问题抽屉（ProblemDrawer）。

### 2.3 三种表单模式与数据落点

| 模式       | 用户操作                         | 前端状态落点                                              | 后端持久化落点                                   | 运行时含义                           |
| ---------- | -------------------------------- | --------------------------------------------------------- | ------------------------------------------------ | ------------------------------------ |
| 无表单     | 表单类型选“无表单”               | `formBinding = null`                                      | 申请节点 `FormBinding = null`                    | 纯审批流，无表单数据                 |
| 在线表单   | 选表单库表单 + 精确版本          | `formBinding={kind:'ONLINE',formId,formVersionId}`；`formDesign.schema` 承载结构 | 节点绑定 + 表单版本（表单库实体） | 平台表单引擎渲染（FR-2.8：一个流程仅一张在线表单） |
| 业务表单   | 填业务路由 + **字段描述符**      | `formBinding={kind:'BUSINESS',route}`；`startExt.BusinessFormDescriptor` 承载声明快照 | 节点绑定 + 开始节点 `ext.BusinessFormDescriptor` | 宿主业务页面渲染（FR-2.11 双轨提交、FR-3.4 路由命中） |

> 关键事实：**业务表单的可配置深度远低于在线表单**——在线表单有可视化设计器，业务表单只有 JSON 文本框（见 §三、§四 P0-1）。

### 2.4 保存/发布链路（端到端）

```text
【前端】
FlowPropertiesPanel.setFormMode / businessRoute.setter
        │  commit → document.formBinding / startExt.BusinessFormDescriptor
        ▼
MimicDesigner.watch(formBinding, formDesign.schema, startExt.BusinessFormDescriptor)
        ├─ ONLINE：有 schema → extractFormFields(schema)；否则按 formId+versionId 调 flowFormFields
        └─ BUSINESS：读取 startExt.BusinessFormDescriptor；缺失 → throw missingDescriptor → fieldCatalogError（error 级 issue，field='formBinding'）
        ▼
handleSave：errorIssues>0 → 打开 ProblemDrawer 并拒绝保存（saveDisabled 同步禁用保存按钮）
        ▼
saveDesignerJson(SaveDesignerBo{ expectedRevision, definition, form{mode,route,descriptor,schema…} })
【后端】
SaveDesignerDefinitionCommandHandler
        ├─ ONLINE：RequirePermission("workflow:form:edit")（携带 schema 时）→ PrepareOnlineAsync → 绑定 + 移除 BusinessFormDescriptor
        ├─ BUSINESS：route 必填；descriptor 必填（否则 DomainException“业务表单必须提供字段描述符”）→ Apply(applyNode, descriptor, route)
        ├─ NONE：解绑并 Remove 描述符
        ├─ WorkflowDesignerValidationService.EnsureValidAsync：条件/办理人/字段权限按绑定表单字段校验（BUSINESS 用 descriptor.fields）
        └─ 事务落库 + revision 回传
【运行时】
发起：FR-3.4 命中业务路由跳转宿主页面；办理：workflow-task-page.vue 按 formPath 解析已注册业务表单
条件/字段权限/办理人字段：均由 descriptor.fields 声明驱动（valueType/valueShape/allowedOperators/conditionable/permissionable/serverOwned）
```

### 2.5 需求对照要点

| 需求    | 内容                                             | 与实现的关系                                             |
| ------- | ------------------------------------------------ | -------------------------------------------------------- |
| FR-2.8  | 一个流程定义只能绑定一张在线表单                 | 已实现（`EnsureDefinitionOnlineForm` + 前端单选）         |
| FR-2.11 | 业务表单走业务页面 + 通用办结；在线表单走表单库  | 运行时已实现（`workflow-task-page.vue` 按 `formPath` 分发） |
| FR-3.4  | 业务路由未命中 → 卡片禁用并提示                  | 已实现（`business-form-registry.ts` + `openBusinessForm`） |
| FR-1.16 | 列表页表单绑定只读摘要                           | 已实现（`formBindingSummary`）                           |
| —       | **业务表单“字段描述符”的配置入口、责任角色、交互** | **需求文档无任何 FR 定义（空白，见 §七）**                |

---

## 三、前后端链路核对结果

| 环节                  | 前端实现                                                                                                   | 后端实现                                                                                     | 核对结论 |
| --------------------- | ---------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------- | -------- |
| 定义加载              | `queryDefById(id)` → `parseDefinition` 归一化                                                              | `GetDesignerDefinitionQueryHandler` → `FlowDefinitionJson.FromEntities`（节点 ext 原样回传） | ✅ 一致   |
| 描述符解析/容错       | 非法 JSON/结构错误 → `FlowParseError` 整体禁编辑                                                            | 保存时 `WorkflowBusinessFormDescriptorValidator.Validate` 严格校验                            | ✅ 一致（前端更严，先抛错） |
| 业务描述符缺失        | watch → `missingDescriptor` 文案 → `fieldCatalogError` 注入 error issue                                     | 保存/预检时 `DomainException("业务表单必须提供字段描述符")`                                    | ⚠️ 口径一致但**前端先于用户完成配置就报错**（P1-1）且文案不可操作（P0-1） |
| 在线表单字段目录      | `flowFormFields(formId, versionId)`；缺失版本 → `needOnlineVersion`                                          | 表单库版本接口                                                                             | ✅ 一致   |
| 保存                  | `expectedRevision` CAS + 完整 `DefJson` 回传                                                                | `FlowDefinitionRevision.Ensure` + 乐观并发                                                   | ✅ 一致   |
| 发布拦截              | 前端 `errorIssues`/`warningIssues` + 后端 `EnsureValidAsync` 双重拦截                                        | `WorkflowReleaseValidationTests` 覆盖“必须有描述符”                                          | ✅ 一致   |
| 运行时消费            | 业务端 `formPath` 注册表解析 + 发起卡片                                                                      | 条件/办理人按 `descriptor.fields` 校验                                                       | ✅ 一致   |
| 模式切换清理          | `setFormMode` 只改 `formBinding`/`formDesign`，**不清 `startExt.BusinessFormDescriptor`**                    | 保存时按 mode 决定是否 `Remove`                                                              | ⚠️ 残留（P2-1） |

---

## 四、缺陷与风险清单

### P0-1｜修复路径不可发现、不可操作：报错文案指向的入口实际上“配不出来”

**严重级别：P0（功能闭环断裂）**

**现象**
顶部红幅提示「业务表单缺少字段描述符，请在「表单设计」中配置」。用户切到「表单设计」后，业务表单模式下**只有一个裸 JSON 文本框和“应用描述符”按钮**，没有任何字段级的可视化配置、模板、示例填充或按路由拉取字段的能力。

**证据**
- 报错文案与抛出点：`MimicDesigner.vue:810-816`（`binding.kind === 'BUSINESS'` 且 `businessFormDescriptor()` 为空即 `throw`）；文案 `mimic.json:618`。
- 「表单设计」Tab 的业务表单面板：`FormDesignTab.vue:421-447`——`TextArea` + `应用描述符` 按钮；初始内容为 `JSON.stringify(currentDescriptor() ?? {}, null, 2)`（即 `{}`），placeholder 虽给了示例，但用户输入后即消失，亦无“填充示例”。
- 描述符 Schema 极其严格（后端 `WorkflowBusinessFormDescriptorValidator.cs:28-120`）：要求 `schemaVersion/engine/route/fields[]`，每个字段还须 `field/path/title/controlType/valueType/valueShape/allowedOperators/conditionable/permissionable/serverOwned`，并对 path 前缀、运算符合法性、serverOwned 与 conditionable/permissionable 互斥等做校验。**普通流程配置员无法手写出合法描述符**。
- 全仓库唯一的合法示例是演示数据 `WorkflowDemoFormDescriptor.cs`（后端硬编码），管理端无获取途径。

**用户影响**
用户按提示走到入口，仍然不知道“字段描述符”是什么、每个字段该填什么、运算符从哪来。提示完成了“告知”，但没有完成“使能”。

**建议**
- 短期：在报错文案中区分责任——“业务表单字段描述符需由业务系统实施人员提供（JSON），可粘贴至表单设计页；或改用在线表单”。并提供“复制示例结构”“填充示例”按钮降低试错。
- 中期：描述符结构化编辑（字段表格：字段名/标题/控件/值类型/形状/可用运算符/可条件/可授权/服务端托管），JSON 与表单双向同步、实时校验。

### P0-2｜死锁：保存/发布被硬阻断，且没有低门槛出路

**严重级别：P0（用户被卡死）**

**证据链**
1. `MimicDesigner.vue:218-229`：`fieldCatalogError` 以 `level:'error'` 注入 `issues`。
2. `DesignerHeader.vue:107-111`：`saveDisabled = disabled || hasError` → 保存按钮直接禁用（截图中保存即为置灰态）。
3. `MimicDesigner.vue:935-943`：`handleSave` 检测 `errorIssues>0` → 打开 ProblemDrawer、拒绝保存；`handlePublish:1059-1070` 同理。
4. 可用的“出路”逐条评估：
   - **按提示去表单设计配 JSON** → 门槛极高（P0-1），多数用户做不到；
   - **改成“无表单”**（`FlowPropertiesPanel.vue:186-187` 将 `formBinding=null`）→ 能绕过校验，但**静默丢失**业务表单绑定语义（`buildFormPayload` 返回 `mode:'none'`），页面无任何后果提示；
   - **改成在线表单** → 要求先在表单库建好并发布表单（`FlowPropertiesPanel.vue:410-457`），对只想快速搭流程的用户是绕路。

**用户影响**
“唯一被官方指引的路走不通，能走通的路都没有指引，且其中一条会丢数据语义”。这正是“提示信息让用户不知道如何改正”的直接成因。

**建议**
- 把“缺描述符”从“错误”降级为“待配置”状态：顶部不再挂红幅阻断，改为可点击的引导卡片（去配置 / 改用在线表单 / 确实不用表单）；
- 保存/发布保留硬校验（防止脏数据落库），但点击保存时给出**带动作按钮的说明弹窗**，而不是单纯禁用按钮 + 红幅。

### P1-1｜提示时机与上下文错位：先报错、后引导，且横幅常驻、无定位能力

**严重级别：P1**

**证据**
- 用户刚在“基础设置”选完“业务表单”、尚未填路由/未配描述符时，`setFormMode('business')`（`FlowPropertiesPanel.vue:179-184`）即刻写入 `formBinding`，watch 随即抛错（`MimicDesigner.vue:810-816`）。**合理的顺序应是“先填路由 → 再引导配置描述符”**。
- 错误横幅固定渲染在所有 Tab 顶部（`MimicDesigner.vue:1340-1346`），不随当前操作步骤上下文化；
- ProblemDrawer 的 `locate`（`MimicDesigner.vue:1111-1134`）依赖 `issue.stepId/branchId`，而该类合成 issue 两者皆无 → 点击只会 `select({type:'flow'})`，**无法定位到“表单设计”Tab**。

**建议**
- 选择“业务表单”后先展示中性引导（“下一步：填写业务路由，并准备字段描述符”），待路由填写完成后再做必填校验；
- 为该类问题增加 `anchor: 'form-tab'` 之类的定位信息，ProblemDrawer 点击后自动切到对应 Tab 并高亮面板。

### P1-2｜错误分级不当：“待配置”被当成“数据损坏”

**严重级别：P1**

**证据**
- “缺少描述符”本质是**未完成的配置项**，但当前实现赋予 `level:'error'`（`MimicDesigner.vue:220-226`），触发红幅 + 保存禁用 + 问题计数（截图“2 个问题”）+ 发布阻断一整套“惩罚式”反馈。
- 与之对比，同为配置类的“条件分支未设置默认条件”使用 `warning`（`validate.ts:326-340`），分级口径不一致。

**建议**
分级为 `warning`（保存/发布时再升级为硬拦截并给出修复入口），与“数据损坏类”（结构非法、编码重复等 error）区分开。

### P1-3｜架构层面的角色错配：把“实施声明快照”暴露给流程配置员

**严重级别：P1（架构/产品）**

**证据**
- 代码注释明确其定位：“业务表单描述符是宿主设计声明快照，不承载业务数据或运行时权限”（`WorkflowBusinessFormDescriptorValidator.cs:11`）；演示数据也由后端安装种子硬编码（`WorkflowDemoFormDescriptor.cs`）。
- 管理端却把它作为流程设计器的一个配置项，要求流程管理员手写——**责任角色与能力错配**；需求文档（FR-2.11/3.4）也只定义了运行时行为，未定义其配置入口与责任归属（§七）。
- 业务路由（route）本身是前端路由注册键（`business-form-registry.ts`、`business-form.ts` 的 `normalizeBusinessFormPath`，安全约束严格），route 是否存在、是否注册在管理端**无任何校验或提示**（用户填一个不存在的路由，保存期不报错，运行时才命中不了 → FR-3.4 卡片禁用）。

**建议**
- 建立“业务表单注册/声明”能力（哪怕是最小版：描述符模板库 + JSON 导入导出 + route 合法性预检）；
- 基础设置里对 route 做“已注册路由”联想提示，未命中时给出“需在业务端注册该路由”的说明。

### P2-1｜模式切换残留：`startExt.BusinessFormDescriptor` 不随模式清理，且 route 变更会产生新的死结

**严重级别：P2**

**证据**
- `FlowPropertiesPanel.vue:168-192`：`setFormMode` 只改 `formBinding`/`formDesign`，不清 `startExt.BusinessFormDescriptor`。
- 若用户已配置描述符后把 route 改掉，再切回业务表单：旧描述符仍在，但 `validateBusinessFormDescriptor` 会因 `route !== 绑定 route` 报“业务表单描述符 route 与流程绑定不一致”（`form-binding.ts:115-117`；后端 `WorkflowBusinessFormDescriptorValidator.cs:52` 同口径）——**用户必须手动去 JSON 里同步改 route**，又是一处“不知道怎么改”。
- 反之从业务切到无表单再切回业务，会静默复用旧描述符（可能已过期）。

**建议**
切换 route 时若存在描述符且 route 不一致，弹出“同步更新描述符 route / 清空描述符”二选一；或在设计上让描述符不冗余存储 route（由保存时按绑定注入）。

### P2-2｜“表单类型”三选一的语义负担与帮助缺失

**严重级别：P2**

**证据**：`FlowPropertiesPanel.vue:386-409` 三个平级 Radio，但配置深度差异巨大（在线=完整设计器；业务=裸 JSON；无=零配置），且业务表单还隐含“宿主路由必须先注册”的前置条件（FR-3.4）。页面无说明文案、无推荐路径、无帮助入口。

**建议**：为每个选项补充一句后果说明（“业务表单：适用于已有业务系统页面承接发起/办理，需提供字段声明”），并对业务表单增加“路由未注册”的事前提示。

### P2-3｜同类横幅混淆“字段目录加载失败”与“缺描述符”

**严重级别：P2**

**证据**：同一位置（`MimicDesigner.vue:1340-1346`）既可能展示 ONLINE 模式下的“表单字段目录加载失败”（网络/服务异常），也可能展示 BUSINESS 模式下的“缺少字段描述符”（配置缺失）。对在线表单用户，后者文案完全误导（`mimic.json:618-619`）。

**建议**：错误对象携带模式与类型（`kind: 'catalog-fetch' | 'descriptor-missing'`），UI 分别渲染文案与动作。

### P2-4｜测试缺口

**严重级别：P2（质量保障）**

- `form-design-tab.test.ts` 仅覆盖“应用合法描述符写入”（第 86-144 行），未覆盖：缺描述符提示、route 不一致、模式切换残留、无描述符时保存/发布拦截；
- 后端 `WorkflowReleaseValidationTests.cs` 覆盖了“发布必须携带描述符”，但“管理端配置体验链路”（选模式→引导→配置→保存）无端到端用例；
- 建议补充针对本报告 P0/P1 场景的前端组件测试与端到端回归清单（§八.3）。

---

## 五、UI 交互与用户心智评估

### 5.1 用户心智模型 vs 系统模型

| 维度         | 用户心智                                             | 系统现实                                                                 |
| ------------ | ---------------------------------------------------- | ------------------------------------------------------------------------ |
| “表单类型”   | 选了类型就完成表单配置                               | 业务表单还需额外一份“宿主声明快照”（描述符），且无引导                   |
| 红色错误     | “我操作有误，需要修正”                               | 实际是“未完成配置”，且修正入口不可用/不可发现                            |
| 「表单设计」 | 能可视化地把表单“设计”出来（如在线表单）             | 业务表单在该 Tab 里只是 JSON 文本框                                      |
| 保存按钮禁用 | “系统坏了/没权限”                                    | 实为存在 error 级 issue；禁用原因需打开 ProblemDrawer 才能知晓           |

### 5.2 报错设计原则核对（对照 Nielsen 启发式）

| 原则                 | 现状                                                                       | 评价 |
| ---------------------- | -------------------------------------------------------------------------- | ---- |
| 系统状态可见           | 有红幅与问题计数，但错误与当前模式可能不匹配（见 §六.1）                   | ⚠️   |
| 系统与现实世界匹配     | “字段描述符”是内部术语，用户无对应概念                                     | ❌   |
| 用户控制与自由         | 保存被禁用后无“仍要保存/另存为草稿/改为无表单”的出口                       | ❌   |
| 一致性与标准           | 同为配置缺失，有的 error 有的 warning，分级不一致                           | ⚠️   |
| 防错（error prevention） | 选“业务表单”即报错，未先引导填路由                                        | ⚠️   |
| 识别优于回忆           | 需用户回忆/构造 JSON Schema，无示例填充、无字段表格                        | ❌   |
| 灵活高效               | 无“从示例/从其他流程复制描述符”能力                                        | ❌   |
| 美观简洁               | 全局红幅压过核心画布，视觉权重过高                                         | ⚠️   |
| 帮助用户识别/诊断/恢复 | 文案只说“去哪”，不说“怎么算配好”；错误详情（具体缺哪个字段）未暴露         | ❌   |

---

## 六、逻辑漏洞与逻辑断层专章

### 6.1 截图状态矛盾：「无表单」与「业务表单缺少字段描述符」并存

**观察事实（经局部放大确认）**
- 表单类型选中“无表单”，副文案“当前流程不绑定表单。”（`FlowPropertiesPanel.vue:471-473`）；
- 顶部同时悬挂 `missingDescriptor` 红幅（`MimicDesigner.vue:1340-1346`）。

**静态走查结论**
- 该错误仅由 `MimicDesigner.vue:775-830` 的 watch 设置；回调开头**无条件清空** `fieldCatalogError`；
- watch 依赖 `() => document.value.formBinding`（引用比较）。`setFormMode('none')` 将 `formBinding` 置为 `null`（`FlowPropertiesPanel.vue:186-187`），引用必然变化，watch 必然重跑并清空错误；
- 因此，**在当前代码的标准交互路径下，“切换到无表单后错误横幅残留”不应稳定出现**。

**候选解释（按可能性排序，均待复现验证）**
1. 截图摄于旧构建或热更新中间态（前端 dev server 与运行代码版本不一致）；
2. 本地草稿恢复（`use-flow-draft.ts`）或撤销/重做（`use-flow-document.ts` 的 `load/undo/redo` 整体替换 `document.value`）过程中的时序窗口；
3. 报错发生在更早的“业务表单”状态，而截图的 radio 选中态来自尚未提交的点击（事件竞争/焦点态）；
4. 用户随后又执行了某操作（如修改 route）使状态回摆，但未截图留证。

**处理建议**
- 不将其列为已确认缺陷；列入**待回归验证项**（复现脚本见附录 B）；
- 无论根因如何，补一条不变量回归用例：「任意表单模式切换后，顶部错误横幅内容必须与当前 `formBinding` 一致」，以监控此类状态残留。

### 6.2 校验口径双轨：`validateDocument` 不校验“缺失”，全靠 watch 副作用兜底

- 前端文档校验 `validate.ts:78-93` 仅在 `startExt.BusinessFormDescriptor !== undefined` 时校验结构；**binding=BUSINESS 且缺失描述符时，`validateDocument` 一言不发**；
- 真正“报缺失”的是 `MimicDesigner` 里 watch 的副作用（throw → catch → 合成 issue），且该逻辑受 `fieldDescriptorsRequest` 竞态序号保护（`MimicDesigner.vue:782, 808, 818`）——**校验与 UI 目录装载耦合在同一 watch 里**；
- 后果：`issues` 的形态依赖“字段目录是否加载完成/是否失败”，问题清单不稳定；`documentIssues` 与 `fieldCatalogError` 两条来源拼接（`MimicDesigner.vue:218-229`），去重与排序无约定；
- 后端在保存/发布时以 `ResolveBusinessFields`（`WorkflowDesignerValidationService.cs:234-252`）独立复核，口径正确——**前端应把“缺失”纳入 `validateDocument` 的显式规则**，而不是 watch 副作用。

### 6.3 静默降级风险：改为“无表单”无后果提示

`setFormMode('none')` → `buildFormPayload(): {mode:'none'}` → 后端 `Remove` 描述符并置空绑定（`DesignerCommands.cs:100-104`）。用户界面无任何“将解除业务表单绑定/已配置的字段声明将被清除”的提示（`FlowPropertiesPanel.vue:186-191` 无确认）。这与 §四 P0-2 互为表里：这是唯一低门槛出路，却是破坏性的、无告知的。

### 6.4 描述符存在但 `fields` 为空的叠加态

当 `descriptor.fields = []` 时：`fieldDescriptors = []`（非 undefined）→ `validateComparison` 的 `hasFieldCatalog=true` → 条件中所有 `formData.*` 字段都会报“条件字段不存在”。对“我只是还没来得及加字段”的用户，会得到一堆看似莫名的条件错误。**空 fields 与缺描述符应分级提示**（“尚未声明任何字段”vs“字段未声明：xxx”）。

### 6.5 阻断链条自洽性确认（非缺陷，但需知情）

`fieldCatalogLoading`（ONLINE 加载中）时保存会被 `notify('字段目录加载中，请稍后保存')` 拦截（`MimicDesigner.vue:915-918`）。这说明保存拦截是**多重、分散**的（表单 Tab 校验 → 面板校验 → errorIssues → 权限 → 字段目录 loading），对用户的表现为“有时能存、有时不能存、提示语各异”，建议统一为一次聚合校验 + 一键定位。

---

## 七、需求对照结论：产品定义缺口

- `docs/需求说明-03-工作流.md` 对业务表单的定义集中在**运行时**（FR-2.11 双轨提交、FR-3.4 路由命中、FR-3.18 移动端），对**配置期**仅 FR-1.16 提到“列表页只读摘要，不做跳转”，**没有任何 FR 规定**：
  - 字段描述符由谁维护（实施 vs 管理员）；
  - 管理端以何种交互维护（可视化/JSON/导入）；
  - 缺失时的引导策略与错误分级；
  - route 合法性的保存期校验。
- 结论：**该缺陷不仅是实现问题，更是需求空白**。建议在需求文档补充“FR-2.X 业务表单字段声明与维护”条目后，再落地本报告的改造方案。

---

## 八、改进方案（分期）

### 8.1 迭代 A：体验闭环修复（不改架构，1~2 个迭代）

| 编号 | 改动                                                                 | 对应缺陷            |
| ---- | -------------------------------------------------------------------- | ------------------- |
| A1   | 报错文案改为“责任+出路”式：“业务表单需宿主提供字段声明（JSON），可粘贴至表单设计页；或改用在线表单/无表单”，并附“复制示例” | P0-1               |
| A2   | “缺描述符”降级为 warning/引导卡片；保存被拦截时弹说明弹窗（含三个动作按钮），不再单纯置灰按钮 | P0-2、P1-2         |
| A3   | 选“业务表单”后先引导填路由，再校验描述符；横幅文案与当前模式强一致（模式-错误映射表） | P1-1               |
| A4   | ProblemDrawer 支持 `anchor` 定位到指定 Tab/面板                        | P1-1               |
| A5   | `setFormMode`/route 变更时清理或同步 `BusinessFormDescriptor`，并提示后果 | P2-1、P2-3、§6.3   |
| A6   | 表单设计 BUSINESS 面板增加“填充示例/从示例复制”，实时校验并高亮错误字段 | P0-1               |

### 8.2 迭代 B：配置能力与架构补齐

| 编号 | 改动                                                                 | 对应缺陷    |
| ---- | -------------------------------------------------------------------- | ----------- |
| B1   | 描述符结构化编辑器（字段表格 + JSON 双栏同步，双向转换）             | P0-1、P1-3  |
| B2   | “从已有流程复制描述符”、描述符库（按 route 复用）                    | P1-3        |
| B3   | route 联想/合法性预检（调用业务端注册表或提供“已知路由”下拉）        | P1-3、P2-2  |
| B4   | 将“缺描述符”纳入 `validateDocument` 显式规则，剥离 watch 副作用      | §6.2        |
| B5   | 需求补充 FR（配置期责任角色与交互）并在 ContractTests 固化契约       | §七         |

### 8.3 测试补充清单

1. 前端组件测试：选“业务表单”→ 未填路由/未配描述符时的提示与分级；route 变更后描述符同步策略；模式切换后 startExt 清理；无描述符时保存/发布拦截与引导动作。
2. 状态一致性回归：任意模式切换序列后，`fieldCatalogError` 与 `formBinding.kind` 的一致性（覆盖截图矛盾场景，附录 B）。
3. 端到端：新建流程 → 业务表单 → 导入示例描述符 → 保存 → 发布 → 业务端发起（FR-3.4）。

### 8.4 验收标准（建议）

- 用户在 3 次点击内可从报错到达“可完成配置”的状态（配置示例/导入/改用在线表单任选其一）；
- 保存拦截发生时，界面同时给出原因、影响、可选动作（不再是单一禁用）；
- 任何表单模式下，顶部错误横幅与当前绑定状态一一对应，无不一致残留；
- 后端保存/发布校验规则不变（继续拦截缺描述符），仅前端引导与分级变化。

---

## 九、附录

### 附录 A：关键代码位置索引

| 主题               | 位置                                                                                              |
| ------------------ | ------------------------------------------------------------------------------------------------- |
| 报错抛出           | `MimicDesigner.vue:810-816`                                                                       |
| 文案               | `mimic.json:618`（zh）/ `:618`（en）                                                              |
| 错误注入 issues    | `MimicDesigner.vue:218-229`                                                                       |
| 保存拦截           | `MimicDesigner.vue:935-943`；按钮禁用 `DesignerHeader.vue:107-111`                                 |
| 模式切换           | `FlowPropertiesPanel.vue:103-110, 168-198`                                                        |
| 描述符手写面板     | `FormDesignTab.vue:110-121, 164-191, 421-447`                                                     |
| 前端结构校验       | `validate.ts:78-93`；描述符校验 `form-binding.ts:89-135`                                           |
| 后端保存命令       | `DesignerCommands.cs:87-104`                                                                      |
| 后端描述符校验     | `WorkflowBusinessFormDescriptorValidator.cs:28-120`                                               |
| 发布语义校验       | `WorkflowDesignerValidationService.cs:234-252`                                                     |
| 唯一示例数据       | `WorkflowDemoFormDescriptor.cs`                                                                    |
| 运行时路由消费     | `business-form-registry.ts`、`business-form.ts`、`workflow-task-page.vue`                          |
| 需求依据           | `docs/需求说明-03-工作流.md` FR-2.8 / FR-2.11 / FR-3.4 / FR-1.16                                   |

### 附录 B：截图状态矛盾的复现脚本（待回归验证）

1. 打开一个未发布、当前无表单绑定的流程定义（复现截图基线）；
2. 进入“基础设置”，表单类型选“业务表单”，填写一个路由；
3. 观察顶部是否出现 `missingDescriptor` 红幅、保存按钮是否禁用；
4. 切换到“表单设计”，观察业务表单面板初始内容与可用操作；
5. 返回“基础设置”，把表单类型切回“无表单”，**立即**观察红幅是否消失；
6. 变体：在步骤 2 后制造本地草稿（刷新页触发“恢复本地草稿”弹窗，选择恢复），重复 3-5；再使用 Ctrl+Z/Ctrl+Y 往返，观察红幅与 radio 是否始终一致；
7. 若任一步出现“radio=无表单 + 红幅仍在”，即为状态残留缺陷实锤，按 §六.1 候选解释 2/3 继续定位。

### 附录 C：相关文案现状（zh-CN）

| Key                          | 现行文案                                           | 问题                     |
| ---------------------------- | -------------------------------------------------- | ------------------------ |
| `designer.missingDescriptor` | 业务表单缺少字段描述符，请在「表单设计」中配置     | 指向的入口不可用（P0-1） |
| `formDesign.descriptorHint`  | 保存前会校验 JSON、route 一致性与字段描述符；缺失或非法描述符将阻断保存。 | 仅“警告”，无操作引导     |
| `formDesign.businessDesc`    | 业务表单由宿主路由渲染；描述符仅声明可参与条件与权限的字段，不携带业务数据。 | 术语化，无责任角色说明   |
| `designer.fieldCatalogLoadFailed` | 表单字段目录加载失败                         | 与配置缺失同幅混淆（P2-3） |

---

*本报告基于静态链路走查与截图比对完成；运行时复现项已在 §1.3 与附录 B 明确标注。*
