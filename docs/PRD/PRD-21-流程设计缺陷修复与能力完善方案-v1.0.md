# 流程设计缺陷修复与能力完善方案

| 项目     | 内容                                                                 |
| -------- | -------------------------------------------------------------------- |
| 文档版本 | v1.1（含四视角评审修订，见§十）                                    |
| 编制日期 | 2026-12-09                                                           |
| 文档定位 | 基于 `PRD-20-流程设计功能验证与交互缺陷分析报告-v1.0` 的修复与重构实施方案 |
| 适用阶段 | 项目未发布；不兼容旧数据、不保留过渡代码，允许一次到位重构           |
| 目标读者 | 产品经理、后端、前端、测试、架构评审                                 |
| 关联基线 | `backend/AGENTS.md`、`docs/需求说明-03-工作流.md`（FR-2.8/2.11/3.4/1.16）、`@mud/workflow/core`、ContractTests |

* * *

## 摘要

- **P0 修复**：把「业务表单缺少字段描述符」从阻断性红幅改为**可操作的引导**（去配置 / 改用在线表单 / 改为无表单带后果确认）；「表单设计」页的业务表单面板从裸 JSON 文本框升级为**结构化字段编辑器**（表格 + JSON 双栏双向同步），并提供示例填充、JSON 导入、从其他流程导入。
- **P1 收口**：错误分级矩阵落地（配置未完成 = warning 引导，数据非法 = error 阻断）；「缺描述符」纳入 `validateDocument` 显式规则，剥离 watch 副作用；ProblemDrawer 支持 `anchor` 定位到 Tab/面板；业务路由进入**共享清单**并支持未登记预警。
- **P2 完善**：`setFormMode`/route 变更时的描述符残留与死结一次性消除（route 不再由用户维护，保存时按绑定注入）；表单类型三选一补充后果说明；字段目录加载失败与配置缺失两类提示分离。
- **架构落点**：契约（`@mud/contracts`）与核心包（`@mud/workflow/core`）先冻结，后端校验与演示种子同步收口，前端设计器按「引导 → 分步校验 → 聚合拦截」重构；不新增后端实体、不引入跨应用查询。
- **交付节奏**：六个批次（T1 契约核心包 → T2 后端 → T3 设计器改造 → T4 结构化编辑器 → T5 i18n/门禁 → T6 验收回归），每批以既定测试套件全绿为出口；无数据迁移，开发/测试库重建。

---

## 一、背景与目标

### 1.1 背景

`PRD-20` 验证确认：流程设计器主链路（定义解析、保存命令、语义校验、发布拦截、运行时消费）前后端契约基本一致，但**业务表单（BUSINESS）模式的配置闭环存在确定性缺陷**：

| 编号 | 缺陷摘要 | 级别 |
| ---- | -------- | ---- |
| P0-1 | 报错文案指向的修复入口不可用：「表单设计」页只有裸 JSON 文本框，普通配置员写不出严格 Schema 的字段描述符 | P0 |
| P0-2 | 死锁：缺描述符 → error 级 issue → 保存按钮禁用 + 保存/发布硬拦截；三条出路中一条门槛极高、一条绕路、一条静默丢语义 | P0 |
| P1-1 | 提示时机错位：刚选「业务表单」即报错；红幅常驻无上下文；ProblemDrawer 无法定位到「表单设计」Tab | P1 |
| P1-2 | 分级不当：「待配置」被当作「数据损坏」，惩罚式反馈 | P1 |
| P1-3 | 角色错配：把「宿主实施声明快照」暴露给流程配置员；业务路由合法性无任何事前提示 | P1 |
| P2-1 | 模式切换不清 `startExt.BusinessFormDescriptor`；改 route 后旧描述符 route 不一致形成新死结 | P2 |
| P2-2 | 「表单类型」三选一语义负担大、无帮助说明 | P2 |
| P2-3 | 同位置横幅混淆「字段目录加载失败」与「缺描述符」 | P2 |
| P2-4 | 测试缺口（缺描述符提示、route 不一致、模式残留、空 fields 等均无用例） | P2 |
| §6.1 | 截图状态矛盾（无表单 + 红幅并存）——静态走查认为标准路径不可复现，列为待回归验证项 | 待验证 |

### 1.2 本轮目标

1. **打通配置闭环**：用户在任何时刻看到「缺少字段描述符」类提示时，都能在 3 次点击内到达「可完成配置」的状态。
2. **重建反馈分级**：配置未完成不再冒充数据损坏；保存/发布被拦截时必须同时给出原因、影响与可选动作。
3. **消除状态残留**：任意模式切换序列后，界面提示与当前 `formBinding` 一一对应；route 变更不再引发描述符死结。
4. **补齐角色与清单**：业务路由进入共享清单，管理端可做登记预检；描述符编辑从「手写 JSON」升级为「结构化编辑 + 导入/复用」。
5. **契约固化**：描述符结构、保存载荷与路由清单口径写入契约测试与需求文档（补 FR）。

### 1.3 非目标

- 不做历史数据迁移脚本：开发/测试库直接重建（与 `PRD-19` D8 同口径）；旧快照结构保持可读（见 D3 兼容性说明），仅新写入按新口径。
- 不建设「业务系统表单可视化搭建器」：业务页面由业务系统自行实现，平台只维护「字段声明（描述符）」与「路由清单」。
- 不在后端做 route 存在性的权威校验：路由注册是前端构建期知识，后端无权威数据源；管理端只做**清单预警**（D5）。
- 不做 APP/移动端设计器适配：维持桌面优先、移动端只读预览的现状。
- 不引入独立的「描述符库」后端实体：复用现有流程定义查询接口实现「从其他流程导入」。

* * *

## 二、关键产品决策（本方案默认口径）

| 编号 | 决策 | 理由 |
| ---- | ---- | ---- |
| D1 | **分级口径**：`warning` = 配置未完成但数据合法（缺描述符、route 未登记、字段声明为空）；`error` = 数据非法或不可保存（JSON 非法、结构/字段重复、route 与绑定不一致、条件引用未声明字段、编码重复）。保存/发布硬拦截只由 `error` 触发；**软拦截仅针对标记 `blocking: true` 的 warning**（v1.1 评审修订：缺描述符 = blocking；route 未登记、fields 为空、既有配置类 warning 均非 blocking，不阻断保存），点击保存时弹引导。 | 与「条件分支未设置默认条件 = warning」的既有口径一致；把「惩罚」留给真正非法的数据。若所有 warning 都软拦截，「未配置审批节点」等既有 warning 将使用户无法保存，属过度拦截（评审发现，见 §十.1）。 |
| D2 | **「缺描述符」纳入 `validateDocument` 显式规则**：`binding.kind==='BUSINESS'` 且 `startExt.BusinessFormDescriptor === undefined` 时产出 warning issue（`field:'formBinding'`、`anchor:'form'`、`action:'goto-business-descriptor'`）。字段目录装载 watch 不再抛错、不再合成 error。 | 消灭 §6.2 的「校验口径双轨」：问题清单只来自一个权威函数，不受目录加载时序影响。 |
| D3 | **route 不再是用户可编辑字段**：描述符编辑态契约为 `{schemaVersion, engine, fields}`（无 route）；保存时由后端按绑定 route 注入快照；读回/存储模型仍保留 route（白名单不变），因此旧快照天然可读。 | route 的唯一真源是 `formBinding`；冗余存储正是 P2-1「改 route 忘改 JSON」死结的根因。读回模型保留 route 使旧数据零成本兼容，重构无需迁移。 |
| D4 | **业务路由共享清单**：新增 `@mud/workflow/core` 的 `business-form-manifest.ts`（route/标题/说明），home 与 admin 的注册表键必须来自清单，由测试门禁锁定，防止两端漂移。 | 当前注册源仅硬编码于 `workflow-task-page.vue` 与 `admin/register.ts` 两处；清单化后才能做管理端 route 联想与未登记预警。 |
| D5 | **route 未登记 = warning**（可保存、可发布预检提示），不做保存期硬拦截；文案指明「运行时将无法进入（FR-3.4），需业务端先在清单注册」。 | 与 PRD-20 §8.4「后端保存/发布校验规则不变」一致；避免重演「官方指引走不通」的死锁。 |
| D6 | **保存拦截交互**：`error` 级问题在点击保存时打开 ProblemDrawer + 引导弹窗；对「缺描述符」这类 blocking warning 提供三个动作：**去配置**（跳表单设计）、**改用在线表单**（切模式）、**改为无表单**（二次确认后清除绑定与描述符）。按钮不禁用，拦截发生在点击时；非 blocking warning 不弹窗、不阻断。 | 解决 P0-2：给用户低门槛出路，且破坏性出路必须带后果确认（§6.3）。v1.1 评审补充：「改用在线表单」后若无可绑定的在线表单，切换结果仍是合法的中间态（在线面板本身有完整引导），不构成新死锁。 |
| D7 | **ProblemDrawer 支持 `anchor`**：`FlowIssue` 增加 `anchor?: 'basic'\|'form'\|'flow'\|'release'` 与可选 `action`；定位时先切 Tab（移动端再打开面板），再按 `stepId/branchId/field` 既有逻辑定位。 | 修复 P1-1 的「点了定位只切到流程 Tab」问题。 |
| D8 | **模式切换一次性收口**：`setFormMode('none'|'online')` 时清除 `startExt.BusinessFormDescriptor`；从 business 切走时若已有描述符，弹确认「将解除业务表单绑定并清除字段声明」。切回 business 时若 route 已填且无描述符 → 保留 warning 引导，不静默复用旧声明。 | 消除 P2-1 残留与 §6.3 静默降级；D3 之后 route 联动问题自动消失。 |
| D9 | **字段目录错误独立**：`fieldCatalogError` 仅保留「ONLINE 目录拉取失败（catalog-fetch）」一种 error；ONLINE 已选表单但未选精确版本（needOnlineVersion）降级为**非 blocking warning**（v1.1 评审修订：保存链路本就允许按工作草稿落库，原 error 拦截属过度拦截）；BUSINESS 模式下目录即 `descriptor.fields`，缺失时目录为空数组而非错误。 | 修复 P2-3 的同幅混淆；三类提示（catalog-fetch / needOnlineVersion / 缺描述符）彻底分离。 |
| D10 | **空 fields 与缺描述符分级**：`fields=[]` 提示「尚未声明任何字段」（warning），条件引用字段时报「字段未声明：xxx」（error，维持现状），两者文案区分。 | 修复 §6.4 的叠加态误报。 |
| D11 | **一次聚合校验**：保存前校验顺序固定为「表单 Tab → 面板 → 文档 issues（含 warning 软拦截判断）→ 权限」，任一失败都汇聚到同一个 ProblemDrawer/引导弹窗，不再出现多种 toast 各说各话（§6.5）。 | 统一用户感知。 |
| D12 | **契约固化**：`DesignerSaveFormBo.descriptor` 改为输入态类型（无 route）；OpenAPI baseline 同步重生成；`golden-payloads.json` 新增 `workflow-designer` 分组（save-json 三模式）。 | 描述符契约此前未进入任何契约测试（全库检索无 `BusinessFormDescriptor` 字样），属门禁盲区。 |

> 备选分支（评审否决项，勿混入实施）：若坚持「描述符保留 route 由用户维护」，则必须同时实施 A5 的「route 变更同步/清空二选一」与描述符 route 行编辑，死结只是被转移而非消除。本方案不采用。

* * *

## 三、目标模型与不变量

### 3.1 术语

| 术语 | 定义 |
| ---- | ---- |
| 业务表单描述符（输入态） | 用户可维护的字段声明：`{schemaVersion:1, engine:'business-descriptor', fields:[...]}`；route 由系统注入。 |
| 业务表单描述符（存储态） | 落库于开始节点 `ext.BusinessFormDescriptor` 的快照，含注入后的 route；供读回与运行时后端校验。 |
| 字段声明项 | `{field,path,title,controlType,valueType,valueShape,allowedOperators,conditionable,permissionable,serverOwned}`，语义与校验复用 `form-field-descriptor.ts`。 |
| 业务路由清单 | `@mud/workflow/core` 中的常量清单（D4），是「哪些 route 已被业务端注册」的唯一声明源。 |
| 软拦截 | 存在 warning 级阻断项时，点击保存/发布不发请求，弹出原因 + 动作引导。 |

### 3.2 错误分级矩阵（目标态）

| 场景 | 级别 | 触发时机 | 用户出路 |
| ---- | ---- | -------- | -------- |
| 业务表单缺描述符 | warning | 选中 business 且未配置 | 引导卡三动作（去配置/改在线/改无表单）+ 保存软拦截 |
| 描述符 `fields=[]` | warning | 已配置但无字段 | 「添加字段」/ 示例填充 |
| route 未在清单登记 | warning | route 失焦/文档校验 | 文案提示 + 可继续保存 |
| ONLINE 目录拉取失败 | error | watch 捕获（catalog-fetch） | 重试（ProblemDrawer revalidate）/ 检查网络 |
| 描述符 JSON 非法 / 结构非法 | error | 应用描述符 / 文档校验 | JSON 区高亮错误 + 定位到字段 |
| descriptor 引用未声明字段（条件/权限） | error | 文档校验 | 定位到条件编辑器 |
| route 与绑定不一致（读回旧数据） | error | 文档校验（读回态） | 重新应用描述符（保存时自动纠正） |
| 编码重复 / 名称为空等 | error | 文档校验 | 定位到节点/面板 |

### 3.3 交互流程（目标态）

```text
选「业务表单」
   └─ route 为空 → 中性引导：「填写业务路由（须已在业务端注册）」；不做必填拦截
   └─ route 已填 → 若未登记清单：warning 提示；若未配描述符：warning 引导卡
                     （说明责任：字段声明通常由业务系统实施人员提供）
「表单设计」Tab（business）
   └─ 左：字段表格（增删改，自动推导 path/valueType/operators）
   └─ 右：JSON（双向同步；非法时表格只读并显示错误）
   └─ 工具条：填充示例 / 导入 JSON / 从其他流程导入 / 复制 / 校验并应用
点击保存（存在 warning 软拦截项）
   └─ 弹窗：原因 + 三动作（去配置 / 改用在线表单 / 改为无表单[确认]）
点击保存（存在 error）
   └─ ProblemDrawer 展开 + 首条 error 动作按钮（若有）
```

### 3.4 数据不变量

| 编号 | 不变量 |
| ---- | ------ |
| I1 | `formBinding.route` 是 route 的唯一真源；描述符输入态不含 route，存储态 route 恒等于保存时绑定值。 |
| I2 | `binding.kind !== 'BUSINESS'` ⇒ `startExt.BusinessFormDescriptor` 必须不存在（切换即清理，保存双保险）。 |
| I3 | 界面提示（横幅/引导卡/问题清单）与当前 `document.formBinding` 强一致；任何模式切换序列后不得残留旧模式提示（§6.1 回归项升级为不变量用例）。 |
| I4 | 业务路由清单是注册键的唯一来源：home 注册键集合 = admin 注册键集合 ⊆ 清单键集合（测试门禁）。 |
| I5 | 顶部全局提示唯一化：任一时刻至多一条 error 横幅或一条 warning 引导卡，来源为同一 issues 计算属性。 |

* * *

## 四、改造设计（文件级）

### 4.1 契约层（`frontend/packages/contracts/src/workflow.ts`）

| 改动 | 内容 |
| ---- | ---- |
| 新增 | `WorkflowBusinessFormDescriptorInput { schemaVersion:1; engine:'business-descriptor'; fields: [...] }`（编辑/保存载荷） |
| 保留 | `WorkflowBusinessFormDescriptor`（存储/读回态，含 route） |
| 修改 | `DesignerSaveFormBo.descriptor?: WorkflowBusinessFormDescriptorInput` |

> 类型拆分后，前端编辑链路（JSON 示例、结构化编辑器、校验函数）只面向 Input；读回链路（`parseDefinition`、watch）只面向存储态。编译期即可防止把 route 暴露回编辑 UI。

### 4.2 核心包（`frontend/packages/workflow/src/core/`）

| 文件 | 改动 |
| ---- | ---- |
| `model/validate.ts` | ① `descriptor !== undefined` 分支改为调用读回态校验（白名单保留 route，route 与绑定不符报 error）；② 新增缺失规则：`kind==='BUSINESS' && descriptor===undefined` → `{level:'warning', field:'formBinding', anchor:'form', action:'goto-business-descriptor'}`；③ `fields===[]` → warning「尚未声明任何字段」；④ `options.routeRegistered?: boolean` 传入时对未登记 route 产 warning（核心包不依赖清单，判定由调用方注入）。 |
| `model/types.ts` | `FlowIssue` 增加 `anchor?`、`action?: 'goto-business-descriptor'\|'switch-online-form'\|'switch-no-form'`。 |
| `form-binding.ts` | 新增 `validateBusinessFormDescriptorInput(value)`（无 route 校验，fields 复用 `validateFieldDescriptor` 与重复检查）；`validateBusinessFormDescriptor(value, expectedRoute?)` 重构为「先 Input 校验，再要求 route 存在且匹配」（读回态）。 |
| `business-form-manifest.ts`（新增） | `BusinessFormManifestEntry {route, titleKey, descriptionKey}`、`BUSINESS_FORM_MANIFEST`、`findBusinessFormManifest(route)`（经 `normalizeBusinessFormPath` 归一后匹配）。 |
| `business-descriptor-examples.ts`（新增） | 内置示例常量（与后端 `WorkflowDemoFormDescriptor` 字段集对齐：leaveType/startDate/endDate/leaveDays/remark），供「填充示例」。 |
| `issues.ts`（新增，可选） | 若 `validateDocument` 产出已足够，可不抽；仅在需要复用「合成 + 排序 + 去重」时抽取纯函数并单测。 |
| `index.ts` | 导出上述新增类型/函数。 |

### 4.3 管理端设计器（`frontend/admin/src/views/workflow/components/designer/mimic/`）

| 文件 | 改动 |
| ---- | ---- |
| `MimicDesigner.vue` | ① watch（775-830）拆分：仅负责字段目录装载；BUSINESS 分支 `fieldDescriptors.value = parseStored()?.fields ?? []`，删除 throw；② `fieldCatalogError` 仅承载 ONLINE 拉取失败；③ issues computed（218-229）去除 fieldCatalogError 注入，新增 route 未登记 warning（依据 manifest）与 ONLINE 缺版本 warning；④ handleSave/handlePublish：`error` → ProblemDrawer；**blocking warning → 引导弹窗（三动作）**；⑤ Alert 区（1340-1346）替换为「error 横幅 / warning 引导卡」两件式；⑥ `locate`（1111-1134）支持 `anchor` 切 Tab；⑦ 模式切换清理**双保险**（v1.1 评审补充）：面板内 confirm 之外，新增一次性清理 watch——`formBinding.kind !== 'BUSINESS'` 且 `startExt.BusinessFormDescriptor` 存在时自动清除，覆盖撤销/重做与草稿恢复路径（I2/I3）。 |
| `panels/FlowPropertiesPanel.vue` | ① `setFormMode`（168-192）：切 none/online 时清 `startExt.BusinessFormDescriptor`；切走前若原态为 business 且有描述符 → `Modal.confirm` 后果提示；② `businessRoute` setter（141-150）：不变（D3 后无需联动描述符）；③ 表单类型 Radio（386-409）每项补副说明文案；④ route 输入改 `AutoComplete`（数据源 = manifest，支持自由输入），失焦标记未登记状态。 |
| `components/FormDesignTab.vue` | BUSINESS 面板（421-447）整体替换为 `BusinessDescriptorEditor`（见 4.4）；`applyBusinessDescriptor` 语义改为「校验并提交输入态」（不含 route）；`validate()` 对缺描述符返回 warning 文案。 |
| `components/ProblemDrawer.vue` | issue 行展示 anchor 标签（basic/form/release，经 `issueLocationLabel` 扩展）；`locate` 由父级消费。 |
| `components/DesignerHeader.vue` | `saveDisabled` 去除 `hasError` 置灰，改为可点击 + 拦截时引导（D6）；保存按钮文案/loading 不变。 |

### 4.4 结构化字段编辑器（新增组件）

`components/BusinessDescriptorEditor.vue`（含子组件 `DescriptorFieldTable.vue`，按需拆分）：

- **左栏字段表格**：列 = 字段名*、标题*、路径（占位=字段名）、控件*（Select，数据源 `workflow-form-controls.json` 的 `controls[].types` 展开并去重）、值类型（自动推导 + 可覆盖）、形状（自动）、可用运算符（CheckboxGroup，选项 = `getControlSemantics(controlType).allowedOperators` ∩ `CONDITION_OPERATORS`，默认全选推导值）、可条件/可授权/服务端托管（Switch，互斥规则沿用 `serverOwned` 约束）、删除。
- **自动推导**：新增/变更控件时调用 `getControlSemantics` + `deriveFieldDescriptor` 生成 `path/valueType/valueShape/allowedOperators` 默认值，用户仅在例外时手工覆盖 → 复用过半现成能力，避免新造规则。
- **右栏 JSON**：`TextArea` + 「校验并应用」；JSON → 表格单向解析（合法才刷新表格并 commit）；表格变更实时序列化预览。JSON 非法时表格可继续编辑，顶部显示错误文本（不追求行号定位，v1 不做括号级诊断）。
- **工具条**：填充示例 / 导入 JSON（文件 + 粘贴）/ 从其他流程导入（定义分页选择器 → `queryDefById` 取 `ext.BusinessFormDescriptor` → 转输入态）/ 复制到剪贴板。
- **route 只读行**：展示当前绑定 route + 「未登记」Tag（manifest 查找结果）。
- **提交**（v1.1 评审定稿，强约束）：编辑态只持有 Input（无 route）；点击「校验并应用」与保存时，前端文档快照统一写入**存储态** `{...input, route: 当前 formBinding.route}`；后端 `Apply` 在校验 Input 后用绑定 route 幂等覆盖。禁止再把 route 暴露回编辑 UI，也禁止让后端成为唯一注入点（否则撤销/草稿路径会读到无 route 的快照）。

> 该组件是本方案最重的部分（T4 批次）；最小可用验收 = 「添加字段 → 自动推导 → 校验通过 → 保存成功 → 条件可选中该字段」。

### 4.5 后端（`backend/modules/MudAdmin.Modules.Workflow/`）

| 文件 | 改动 |
| ---- | ---- |
| `Application/Forms/WorkflowBusinessFormDescriptorValidator.cs` | ① `Validate` 接受输入态（不要求 route）；② `Apply(node, descriptor, route)` 落库快照注入 `route`（读回结构不变）；③ 未知字段白名单收紧为存储态（`route` 保留）。 |
| `Application/Definitions/DesignerCommands.cs` | BUSINESS 分支：`descriptor` 必填校验不变；落库 route 取绑定 route（不再信任载荷 route）。 |
| `Application/Definitions/WorkflowDesignerValidationService.cs` | `ResolveBusinessFields` 不变（仍用 `fields`）。 |
| `Install/WorkflowDemoFormDescriptor.cs` | 安装种子直接落**存储态**，route 必须保留（读回校验要求，v1.1 评审澄清：「去掉手写 route」仅指设计器保存链路）；字段集与前端示例常量保持一致（断言 leaveType/startDate/endDate/leaveDays/remark）。 |
| 契约测试 | `Baselines/openapi.baseline.json` 重生成（descriptor 输入态 schema diff）；`Baselines/golden-payloads.json` 新增 `workflow-designer` 分组（save-json 三模式载荷）。 |

> 后端不新增接口、不动权限口径（BUSINESS 保存不要求 `workflow:form:edit` 的现状保留）。

### 4.6 运行端（`frontend/home`、`frontend/admin/src/views/workflow/register.ts`）

| 文件 | 改动 |
| ---- | ---- |
| `home/src/views/workflow/task/workflow-task-page.vue` | 注册键来源改为 manifest（`BUSINESS_FORM_MANIFEST` 提供键，组件映射仍本地）；新增 `registeredBusinessForm` 的未登记提示不变。 |
| `admin/src/views/workflow/register.ts` | 同上，注册键引用 manifest；注释更新。 |
| 新增测试 | `business-form-manifest.test.ts`（核心包：归一匹配）+ admin/home 各一处「注册键 ⊆ 清单」断言。 |

### 4.7 i18n 与需求文档

| 项 | 内容 |
| -- | ---- |
| `foundation/i18n/langs/{zh-CN,en-US}/pages/workflow/mimic.json` | 新增键（示例）：`designer.descriptorGuide.title/content`、`designer.gotoDescriptor`、`designer.switchOnline`、`designer.switchNone`、`designer.switchNoneConfirm.*`、`designer.unregisteredRoute`、`formDesign.addField`、`formDesign.fillExample`、`formDesign.importJson`、`formDesign.importFromDefinition`、`formDesign.copyDescriptor`、`formDesign.emptyFieldsHint`、`formDesign.routeUnregisteredTag`；修订 `missingDescriptor`/`descriptorHint` 文案。中英文同步，过 `check-i18n.mjs` / `check-i18n-namespaces.mjs` 门禁。 |
| `docs/需求说明-03-工作流.md` | 增补「FR-2.X 业务表单字段声明与维护」：责任角色（业务系统实施提供声明，流程管理员引用）、编辑入口与形态（结构化 + JSON 导入）、route 登记规则（清单注册 + 运行时命中 FR-3.4）、缺失/未登记的分级与拦截策略、保存注入口径。 |

* * *

## 五、缺陷 → 改动映射（可追溯）

| PRD-20 缺陷 | 本方案落点 |
| ----------- | ---------- |
| P0-1 修复入口不可用 | D6 引导卡、§4.4 结构化编辑器、填充示例/导入（A6+B1+B2） |
| P0-2 死锁无出路 | D1/D6 分级 + 三动作引导弹窗 + 保存按钮不再置灰 |
| P1-1 时机/定位错位 | D2 分步校验（先 route 后描述符）、D7 anchor |
| P1-2 分级不当 | §3.2 分级矩阵 |
| P1-3 角色错配 / route 无预检 | D4 清单、D5 预警、§4.7 FR 增补（责任角色） |
| P2-1 残留 / route 死结 | D3 去冗余 + D8 切换收口 |
| P2-2 三选一说明缺失 | §4.3 FlowPropertiesPanel 副说明 |
| P2-3 横幅混淆 | D9 + §4.3 MimicDesigner 提示分离 |
| P2-4 测试缺口 | §六 测试补充 |
| §6.1 状态矛盾（待验证） | I3 不变量 + §六 回归用例（附录 B 脚本转为验收） |
| §6.2 双轨校验 | D2 + §4.2 validate.ts |
| §6.3 静默降级 | D8 二次确认 |
| §6.4 空 fields 叠加态 | D10 + validate.ts 规则 |
| §6.5 拦截分散 | D11 聚合校验 |

* * *

## 六、测试补充与验收标准

### 6.1 测试补充清单

**核心包（vitest，`frontend/packages/workflow/src/core/__tests__/`）**

1. `validate.ts`：缺描述符 → warning（含 anchor/action）；`fields=[]` → warning；route 未登记（注入标记）→ warning；读回态 route 不一致 → error；缺描述符时条件引用 `formData.xxx` 报「字段未声明」而非目录缺失。
2. `form-binding.ts`：输入态（无 route）合法通过；字段名/路径重复拒绝；存储态缺 route 拒绝。
3. `business-form-manifest.ts`：裸路径 `/workflow/leave` 与规范化 `/workflow/leave` 均可命中；未注册路径返回 undefined。

**管理端（`mimic/components/__tests__/form-design-tab.test.ts` 扩展 + 新增）**

4. 结构化编辑器：新增字段自动推导 valueType/allowedOperators；`serverOwned=true` 时 conditionable/permissionable 互斥约束生效；JSON→表格解析失败时显示错误且表格可读。
5. BUSINESS 面板 `validate()`：非法 JSON/结构返回 error 文案；缺描述符不再由面板报出（由 `validateDocument` 统一产出 warning）。
6. `admin/src/views/workflow/__tests__/register.test.ts`（新）：`flowComponentsMap.keys()` ⊆ manifest；`home/src/views/workflow/task/__tests__/business-form-manifest.test.ts`（新）：同口径断言 + 归一匹配。
7. 模式切换（组件级，若成本过高则以下沉没为手工回归）：business→none 清理 `startExt`；切换确认弹窗出现且文案含后果；undo/redo 回退到非 business 模式时清理 watch 生效。

**后端（`MudAdmin.Modules.Workflow.Tests` / `MudAdmin.ContractTests`）**

8. `WorkflowReleaseValidationTests` 扩展：BUSINESS 缺 descriptor → 拒绝；descriptor 无 route → Apply 后快照 route = 绑定 route；未知字段拒绝；演示种子字段集断言 leaveType/startDate/endDate/leaveDays/remark（跨语言一致性由前端核心包示例常量单测以同一组字面量断言，双侧各自把关）。
9. ContractTests：OpenAPI baseline 重生成并 diff 审查；golden-payloads 新增 `workflow-designer` 分组（save-json 三模式）。注意：`DesignerSaveFormBo.Descriptor` 为 `JsonElement?`，OpenAPI 对其不产出有意义的 schema 约束（v1.1 评审澄清），**描述符契约的有效固化载体是 golden-payloads + 上述单测**，baseline diff 仅作回归防线。

**端到端手工回归**：PRD-20 附录 B 脚本转为验收步骤（重点：模式切换后提示一致性；草稿恢复/撤销重做后提示一致性）。

### 6.2 验收标准

1. 新建流程 → 选「业务表单」→ 3 次点击内达到「可完成配置」状态（示例填充/导入/改用在线任选其一）。
2. 保存被拦截时，界面同时给出：原因、影响、≥1 个动作按钮；不再出现「按钮置灰但无解释」。
3. 任意模式切换序列（含撤销/重做、草稿恢复）后，顶部提示与 `formBinding` 一一对应（I3）。
4. 修改 route 后，已配置描述符无需任何手工同步即可保存成功（I1）。
5. route 未登记：可见 warning，且不阻断保存（发布预检提示运行时不可达）。
6. 缺描述符不再触发 error 红幅/保存禁用；点击保存弹出引导且不产生无效请求。
7. 结构化编辑器：字段表格 + JSON 双向同步，校验规则与后端一致（同一份字段集前后端通过率相同）。
8. 门禁全绿：后端 ArchTests / ContractTests / UnitTests / Modules.Demo.Tests / Modules.Workflow.Tests / 离线 IntegrationTests；前端 `pnpm lint` + `typecheck` + `test:unit`。

* * *

## 七、落地顺序（六批次，不留过渡代码）

| 批次 | 内容 | 出口门禁 |
| ---- | ---- | -------- |
| T1 | 契约类型拆分（Input/存储态）+ 核心包（validate/manifest/examples/form-binding/types） | 核心包 vitest 全绿；admin/home 类型编译通过 |
| T2 | 后端 Validator/Apply/Demo 种子 + baseline/golden + 单测 | Modules.Workflow.Tests + ContractTests 全绿 |
| T3 | 设计器改造：watch 拆分、issues 合成、引导卡、保存/发布拦截（error 阻断 / blocking warning 引导）、模式切换双保险清理、route AutoComplete、ProblemDrawer anchor。**中间态口径**：本批出口时「去配置」仍指向旧 JSON 面板，§6.2 验收 1 在 T4 出口达成；T3 出口验收 = 分级/引导/一致性行为正确 | admin 测试 + lint + typecheck |
| T4 | BusinessDescriptorEditor（表格 + JSON + 导入/示例/跨流程导入），替换 T3 留下的旧 JSON 面板位置 | form-design-tab 测试扩展全绿；§6.2 验收 1/7 |
| T5 | i18n 中英文 + 需求 FR 增补 + 全量门禁 | check-i18n 门禁；AGENTS.md 全量套件 |
| T6 | 端到端手工回归（PRD-20 附录 B）+ 报告归档 | §6.2 全量验收签署 |

> T3/T4 可并行开发（前者不依赖编辑器内部），但 T4 集成必须在 T1/T2 之后。每批次独立可验证，避免一次性大爆炸合并。

* * *

## 八、风险与对策

| 风险 | 对策 |
| ---- | ---- |
| R1 结构化编辑器工作量大，挤压 T3 | T4 独立排期；最小可用验收先保证「能配出合法描述符并保存」，双栏同步/导入为增强项，允许同一批次内分两段提交 |
| R2 manifest 随业务前端演进漂移 | I4 门禁测试（注册键 ⊆ 清单）；新增业务路由的交付清单中加入「登记 manifest」一步 |
| R3 前端写存储态 vs 后端注入的口径分叉 | 统一为：前端写入 `{...input, route: binding.route}`；后端 Apply 幂等覆盖 route；I1 不变量 + 单测双侧断言 |
| R4 旧本地草稿/旧快照含冗余 route | 读回白名单保留 route，解析容错；不迁移、不清洗（D3 兼容性说明） |
| R5 新增文案触发 i18n 门禁失败 | T5 集中处理，zh/en 同步提交；门禁脚本兜底 |
| R6 §6.1 状态矛盾若实锤为草稿/撤销时序问题 | T3 的不变量用例（I3）覆盖撤销/重做/草稿恢复路径；若仍复现，按 PRD-20 候选解释 2/3 定位（watch 拆分后时序面已缩小） |

* * *

## 九、评审结论（v1.1）

> 评审基线：PRD-20 缺陷证据 + 当前代码逐点核实（MimicDesigner / FlowPropertiesPanel / FormDesignTab / DesignerHeader / ProblemDrawer、contracts、@mud/workflow/core、后端 Validator/Commands/ValidationService/WorkflowDemoFormDescriptor、ContractTests、测试资产）。四个视角的结论与修订已就地合入正文（上表 D1/D6/D9、§4.3/4.4/4.5、§六、§七），本节记录决策理由。

### 9.1 产品经理视角

- **问题真实性**：PRD-20 列举的全部缺陷经代码核实属实，尤其 P0 死锁链完整成立——`validate.ts` 对 BUSINESS 缺描述符产出 error issue → `DesignerHeader.saveDisabled = disabled || hasError` 置灰 → 而补描述符的唯一入口在 `FormDesignTab` 的 BUSINESS 面板，该面板只剩裸 JSON 文本域且应用按钮只在 JSON 合法时生效；同时 `MimicDesigner` 的 watch 在缺描述符时 `throw`，进一步把「提示」变成异常路径。用户被锁死在「必须手改 JSON，但界面不提供任何合法样本」的状态。
- **最优性判断**：「结构化字段编辑器 + 保存软引导 + route 单一真源」是当前能力下的最优解。备选方案「纯 JSON 编辑 + 更严格的报错文案」无法解决 P0（用户仍不知道合法结构）；备选「自动生成描述符」无法覆盖业务字段语义（控件类型、条件能力），会破坏运行时渲染。本方案复用既有 `deriveFieldDescriptor`/`getControlSemantics`，把「能推导的自动推导、例外手工覆盖」，成本最低且不产生第二套规则。
- **关键修订（business 逻辑）**：原 D1/D6 的「warning 一律软拦截」与 §3.2 矩阵中「route 未登记可继续保存」自相矛盾，且现有多数 warning（未配置审批节点、默认条件、嵌套超 2 层）是长期容忍的「配置未完成」提示，若一律软拦截将使用户无法保存任何草稿，属过度拦截。改为 `FlowIssue.blocking`：仅「缺描述符」blocking，其余 warning 只展示不阻断。另 ONLINE `needOnlineVersion` 由 error 降为 warning，与保存链路本就允许按工作草稿落库的实际行为对齐。

### 9.2 系统架构师视角

- **前后端闭环**：契约层 Input/存储态拆分（D3/D12）与后端 `ValidateInput`/`ValidateStored` 拆分一一对应；前端提交存储态（v1.1 定稿，见 §4.4）、后端 Apply 幂等覆盖 route，两侧读回结构一致，无「哪一侧拥有 route」的模糊地带。后端有两处 Apply/Remove 调用点（`DesignerCommands` 与 `ValidateDesignerDefinitionQueryHandler`）需同步改造，否则预检与保存口径分叉；`WorkflowDesignerValidationService.ResolveBusinessFields` 读回态改调 `ValidateStored`。这些已在 §4.5/§六落实。
- **架构兼容性**：manifest 方案不引入新接口，仅做注册源清单化；测试门禁（I4）取代运行时校验，符合仓库「共享包禁止读 env」边界约束。演示种子直写存储态，保留 route，避免与读回校验冲突。
- **撤销/草稿路径**：模式切换清理若只做在 `setFormMode`，会被 undo/redo 与本地草稿恢复绕过（实测 undo 直接替换 `document.value`）。v1.1 补充 MimicDesigner 一次性清理 watch 作为第二道防线，满足 I3 不变量。

### 9.3 高级程序员视角

- **重复代码**：`FormDesignTab.currentDescriptor()` 与 `MimicDesigner.businessFormDescriptor()` 是同一段「从 startExt 读 BusinessFormDescriptor」逻辑的两份拷贝，T4 抽公共解析函数（`parseStoredBusinessDescriptor`）统一；示例数据此前存在「后端 WorkflowDemoFormDescriptor 常量 + 前端硬编码示例」两份，v1.1 明确后端不再复制前端示例常量，改为字段集字面量断言（前端示例常量单测以同一组字面量断言），双侧各自把关、避免「三处对不齐」。
- **冗余判定**：ProblemDrawer/issues.ts 无需新增文件，anchor 标签并入现有 `issueLocationLabel` 即可；ONLINE 目录加载失败保留 error 独立通道，不再与缺描述符混用 `fieldCatalogError`。

### 9.4 质量保障视角

- **可落地性**：方案具备可执行的分层测试资产——核心包 vitest（输入/存储态/重复名/manifest）、admin 组件测试（编辑器推导、JSON 双向、register ⊆ manifest）、后端 xUnit（语义门禁 + ContractTests golden）。唯一缺口是原 PRD 未指定 admin/home 注册测试文件路径与跨语言一致性手段，已补齐（§六）。
- **中间态诚实口径**：T3 出口时「去配置」仍指向旧 JSON 面板，验收 1（编辑器）在 T4 出口达成，批次表已注明，避免批次自验时误判失败。
- **手工回归声明**：§6.2 中依赖真实浏览器点击的部分（模式切换提示、撤销重做）在自动化不可用时如实标注为手工回归项，不以「自动化全绿」冒充端到端验收。

* * *

## 十、附录

### 附录 A：关键改动文件索引

| 主题 | 文件 |
| ---- | ---- |
| 契约 | `frontend/packages/contracts/src/workflow.ts` |
| 文档校验 | `frontend/packages/workflow/src/core/model/validate.ts`、`model/types.ts` |
| 描述符校验 | `frontend/packages/workflow/src/core/form-binding.ts`、`form-field-descriptor.ts` |
| 路由清单 | `frontend/packages/workflow/src/core/business-form-manifest.ts`（新） |
| 示例常量 | `frontend/packages/workflow/src/core/business-descriptor-examples.ts`（新） |
| 设计器主体 | `frontend/admin/src/views/workflow/components/designer/mimic/MimicDesigner.vue` |
| 基础设置 | `.../mimic/panels/FlowPropertiesPanel.vue` |
| 表单设计 | `.../mimic/components/FormDesignTab.vue`、`BusinessDescriptorEditor.vue`（新） |
| 顶栏 | `.../mimic/components/DesignerHeader.vue` |
| 注册键 | `frontend/home/src/views/workflow/task/workflow-task-page.vue`、`frontend/admin/src/views/workflow/register.ts` |
| 后端校验 | `backend/modules/MudAdmin.Modules.Workflow/Application/Forms/WorkflowBusinessFormDescriptorValidator.cs`、`Application/Definitions/DesignerCommands.cs`、`Install/WorkflowDemoFormDescriptor.cs` |
| 契约测试 | `backend/tests/MudAdmin.ContractTests/Baselines/{openapi,golden-payloads}.json` |
| 需求 | `docs/需求说明-03-工作流.md`（FR 增补） |

### 附录 B：验收用回归步骤（源自 PRD-20 附录 B）

1. 打开未发布、无表单绑定的流程定义；
2. 「基础设置」选「业务表单」，填 route：观察引导卡（非红幅）、route 未登记 Tag、保存按钮可点击；
3. 点击保存：弹出引导（三动作）；分别验证「去配置」跳转、「改用在线表单」切换、「改为无表单」确认后清理；
4. 「表单设计」用示例填充 → 字段表格出现 5 行且推导值正确 → 保存成功（revision+1）；
5. 回到「基础设置」修改 route → 直接保存：应成功且快照 route 已更新（无需触碰描述符）；
6. 切「无表单」→ 观察提示即时一致；Ctrl+Z/Ctrl+Y 往返、刷新恢复本地草稿后重复观察（I3）；
7. 条件分支引用 `formData.leaveDays`：应出现在字段下拉；删除该字段声明后保存：error 定位到条件。

* * *

## 十一、实施进度与偏差（滚动更新）

| 批次 | 状态 | 出口证据 |
| ---- | ---- | ---- |
| T1 契约拆分 + 核心包 | 完成 | 契约单测 + 核心包测试全绿 |
| T2 后端 Validator/Apply/种子 + 契约基线 | 完成 | `MudAdmin.Modules.Workflow.Tests` 983×2 全绿；ContractTests（OpenAPI/Golden）49×2 全绿；`openapi.baseline.json` 中 document ids / AiAgent 漂移经 HEAD 对照确认为既有问题，已回滚无关漂移 |
| T3 设计器改造 | 完成 | admin 组件/register 33 + home 2 + core 294 测试、admin/home typecheck、eslint、prettier、`check:i18n` 全绿 |
| T4 结构化字段编辑器 | 完成 | 纯逻辑单测 6 + 编辑器组件 8 + FormDesignTab 4 全绿；admin 工作流全量 179 回归全绿 |
| T5 i18n + 需求 FR + 全量门禁 | 完成 | `check:i18n`、前端 typecheck / test:unit / check:boundaries 全绿；后端 ArchTests 97、Workflow 983、Unit 1706、Integration(Fast) 442、AiKnowledge 397、Demo 27、DocumentLibrary 128 全绿；ContractTests 仅 MCP 17 项失败（已 HEAD 对照确认为既有问题） |
| T6 回归验证与验收 | 完成 | 自动化汇总见 §十二；依赖真实浏览器的点击项已列为手工清单 |

**实施偏差（相对正文示例，语义一致）**：

- §4.7 示例键名 `formDesign.*` 实际落地为 `pages.workflow.mimic.businessDescriptor.*`（editor 专用命名空间），并同步清理了被替换的旧键（`businessRoute`/`applyDescriptor`/`descriptorHint`/`descriptorInvalidJson*`）。
- §4.4 跨流程导入不经过 `parseDefinition`：该方法输出不携带 `start.ext`，故改为直接读取 DefJson 开始节点 `ext` 中的 `BusinessFormDescriptor` 存储快照再校验，避免为导入要求整图可解析。
- §4.4 保存口径按 v1.1 评审定稿执行：编辑态仅持输入（无 route），提交快照统一写 `{...input, route: 当前绑定}`；后端 Apply 幂等注入 route。粘贴含 route 的存储态快照在前端即被拒绝（唯一真源约束前置）。

* * *

*本方案与 `PRD-20` 配套使用；缺陷证据与复现脚本以 PRD-20 为准。*

## 十二、验收结论（T6）

### 12.1 自动化验证汇总

| 验证点 | 手段 | 结果 |
| ------ | ---- | ---- |
| 契约输入/存储态拆分、route 拒绝与注入 | 核心包单测 + ContractTests OpenApi/Golden | 通过 |
| 缺描述符 blocking warning 分级、保存不置灰 | MimicDesigner / DesignerHeader 组件测试 | 通过 |
| route 唯一真源（粘贴含 route 快照被拒） | 编辑器组件测试 | 通过 |
| 添加字段自动推导 valueType/allowedOperators | 纯逻辑单测 + 组件测试 | 通过 |
| serverOwned 互斥与恢复 | 纯逻辑单测 + 组件测试 | 通过 |
| 模式切换残留清理（I2/I3） | `clearStaleBusinessDescriptor` 单测 | 通过 |
| 注册键 ⊆ manifest（I4） | admin / home 注册测试 | 通过 |
| 跨语言字段集对齐 | 核心包示例常量单测 + 后端种子断言 | 通过 |
| 全量门禁 | 后端 6 套件 + 前端 lint/typecheck/test:unit/check:i18n/check:boundaries | 除下述既有问题外全绿 |

**既有问题（非本次引入，不阻断验收）**：

- 后端 `MudAdmin.ContractTests` 中 MCP 相关 17 项失败，已在 HEAD 对照复现；
- 前端 `pnpm lint` 对 4 个未修改文件报 prettier 违规（`document-source.test.ts`、`document-picker-modal.vue`、`selector-dialog.vue`、`selector-field.vue`），基线即存在。

### 12.2 手工回归清单（需真实浏览器，未在本轮执行）

> 以下项目依赖图形界面与本地服务编排，按 §9.4 口径如实保留为手工项，不以自动化全绿冒充。

1. 附录 B 步骤 1–3：引导卡三动作、「改用在线表单」「改为无表单」二次确认的提示与草稿一致性；
2. 步骤 4：示例填充后 5 行字段在真实表格中的渲染与顺序；
3. 步骤 5–6：改 route 直存、Ctrl+Z/Ctrl+Y 往返与刷新恢复草稿后的提示一致性（I3）；
4. 步骤 7：条件分支字段下拉出现 `formData.leaveDays`，删除声明后 error 定位到条件。
