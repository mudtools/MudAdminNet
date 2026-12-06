# PRD-10 · 流程定义新增/编辑弹窗缺陷修复与体验完善

| 项 | 内容 |
|---|---|
| 文档版本 | **v1.2（已评审，实施基线）** |
| 编制角色 | 产品经理 + 高级前端工程师（联合视角） |
| 评审角色 | 产品经理 / 系统架构师 / 高级程序员 / 测试负责人 |
| 编制日期 | 2026-12-06 |
| 适用代码 | `frontend/admin/src/views/workflow/processDefinition/{process-definition-modal.vue,index.vue,constant.ts,data.tsx}`；`frontend/admin/src/api/workflow/definition/{index.ts,model.d.ts}`；`frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/workflow/processDefinition.json`；后端 `modules/MudAdmin.Modules.Workflow/Application/Definitions/{FlowDefinitionCommands.cs,FlowDefinitionValidators.cs}` 与 `tests/MudAdmin.Modules.Workflow.Tests/FlowDefinitionCommandRevisionTests.cs` |
| 上游依据 | `docs/需求说明-03-工作流.md`（FR-1.4 定义版本化、FR-1.7 发布后不可原地修改）；根 `AGENTS.md` 与 `backend/AGENTS.md`（CQRS、并发修订号、写模型白名单、门禁） |
| 文档定位 | 针对「流程定义新增/编辑」弹窗的缺陷修复、契约对齐、交互与视觉完善方案，含四视角评审结论 |
| 不在本文 | 流程设计器本体、表单绑定编辑器、发起范围授权、流程发布/实例引擎；移动端与业务工作台；导入弹窗（仅作为一致性参照） |

**变更记录**

| 版本 | 日期 | 变更内容 | 作者 |
|---|---|---|---|
| v1.0 | 2026-12-06 | 首版：12 项修复/完善项 + 单测补测方案 + 4 个待确认决策点 | 产品/前端 |
| v1.1 | 2026-12-06 | 完成产品/架构/代码复用/测试四视角复核；修正 3 处过度设计（自造编码正则、标题词条、未使用的 `formPath` 类型）；新增后端最小不变量（`flowCode` 编辑不可变）；把"零后端改动"改为"1 处后端不变量 + 前端契约对齐"；决策点 D1/D4 定案 | 评审组 |
| v1.2 | 2026-12-06 | 实施验收复核：补齐设计器保存这条 `flowCode` 写入口的不变量与前端只读；加载失败不再产生未处理的 Promise 拒绝；修正 E15 关于 `formBinding` 未绑定时序列化行为的描述 | 评审组 |

> **行号说明**：文中 `file:line` 为评审时源码快照，实施以符号（函数/常量名）为准。

---

## 0. 先读：结论与承接关系

v1.0 提出的缺陷**全部成立**，但"零后端改动"这一前提不成立：`flowCode` 是版本族身份（FR-1.4「同一流程编码的多版本分别成行」），后端更新路径允许改写它且未加版本族锁，只在界面做只读并不能阻止接口层改坏版本族。因此 v1.1 的基线是 **1 条后端不变量（覆盖更新与设计器保存两个写入口）+ 前端契约对齐**，其余保持前端与 i18n 改动。

| 结论 | 证据 |
|---|---|
| 编辑主链路必然失败 | 前端不传 `expectedRevision`（`process-definition-modal.vue:105-124`），后端校验器与 Handler 双重强制非空（`FlowDefinitionValidators.cs:71`、`FlowDefinitionCommands.cs:99`） |
| 「表单路径」是伪写字段 | `FlowDefinitionBo` 无该字段（`FlowDefinitionDtos.cs:69-100`），JSON 管线未开 `UnmappedMemberHandling`（`MudAdminJsonOptions.cs:19-38`），提交后被静默丢弃 |
| 提交体回传只读投影 | 编辑时 `...record` 展开整份 VO（`process-definition-modal.vue:92-98`），`cloneDeep` 后直发（`:109`），后端会消费 `formBinding` 并回写申请人节点（`FlowDefinitionCommands.cs:104,133-141`） |
| 发布态入口未裁剪 | 后端 `EnsureEditable` 只允许未发布（`FlowDefinition.cs:56-62`），列表「编辑信息」无状态判断（`index.vue:544-551`） |
| 版本族身份无后端保护 | 更新路径允许改 `flowCode` 且未调用 `LockFlowCodeAsync`（`FlowDefinitionCommands.cs:106-109` 对照 `:55`） |

与既有文档的关系：

| 本文项 | 依据 | 处置定位 |
|---|---|---|
| 编辑修订号 / 发布态拦截 | `FlowDefinitionCommandRevisionTests`、`FlowDefinition.EnsureEditable` | 前端补契约 |
| 表单路径字段下线 | `FlowDefinitionBo` 无 `FormPath`；`WorkflowFormBinding.FormPathText` 标注"不得作为写入口" | 前端纠偏 |
| 写模型白名单 | 后端 `FlowDefinitionBo` 只接受可写字段 | 前端收敛 |
| `flowCode` 不可变 | FR-1.4 版本族身份 | 后端补不变量 + 前端只读 |
| 其余文案/视觉/测试项 | 本轮复审新增 | 体验与质量 |

**原则：不新增后端端点、不改数据库、不改设计器；后端只加一条领域不变量；用"类型 + 纯函数 + 组件测试"把契约固化在 admin 前端。**

---

## 1. 复核证据（代码事实盘点）

| # | 事实 | 证据 | 复核 |
|---|---|---|---|
| E1 | 编辑提交体不含 `expectedRevision`，而后端校验器与 Handler 均强制非空 | `process-definition-modal.vue:105-124`；`FlowDefinitionValidators.cs:65-73`；`FlowDefinitionCommands.cs:99`；`FlowDefinitionCommandRevisionTests.cs:29` | 成立 |
| E2 | `formPath` 不在写模型 `FlowDefinitionBo` 中，提交后被 System.Text.Json 静默丢弃 | `FlowDefinitionDtos.cs:69-100`；`MudAdminJsonOptions.cs:19-38` | 成立（未开 Unmapped 校验） |
| E3 | `FormPath` 是读视图投影：在线表单回显表单 ID、业务表单回显路由，未绑定为 null | `WorkflowFormBinding.cs:68-82`；`FlowDefinitionQueryHandlers.cs:20-39`（详情 `:169-181` 同样走该投影） | 成立 |
| E4 | 已发布/失效定义禁止原地修改，但列表「编辑信息」无状态判断 | `FlowDefinition.cs:56-62`；`index.vue:544-551` | 成立 |
| E5 | 编辑时把整份详情 VO 展开进表单并原样回传（含 `formBinding`、`version`、`isPublish`） | `process-definition-modal.vue:92-98,109` | 成立 |
| E6 | `Update` 会解析回传的 `formBinding` 并重写申请人节点绑定，本弹窗并不编辑表单绑定 | `FlowDefinitionCommands.cs:104,133-141` | 成立（多为幂等回写，但语义越权，必须白名单化） |
| E7 | 更新处理器允许修改 `flowCode`，且更新路径未加版本族锁 | `FlowDefinitionCommands.cs:106-109`（对照发布路径 `:187` 的 `LockFlowCodeAsync`） | 成立，v1.1 升级为 P0 |
| E8 | 详情/分类加载失败时 `modalLoading(true)` 无 try/finally 复位 | `process-definition-modal.vue:81-102` | 成立 |
| E9 | 新增未继承左侧选中分类；导入弹窗却继承，行为不一致 | `index.vue:264-267,377-386` | 成立 |
| E10 | 中文文案「流程code」中英混排；标题仅「新增/编辑」无对象名 | `processDefinition.json:3`；`process-definition-modal.vue:27-29` | 前半成立；标题是**全站惯例**（`trigger-modal.vue:47`、`spel-modal.vue:23`、`delegate-modal.vue:41` 同款），单独改会造成不一致 |
| E11 | `min-h-[400px]` 叠加弹窗内容区 `min-h-40`，4 个字段出现大块空白 | `process-definition-modal.vue:135`；`modal.vue:354-383` | 成立 |
| E12 | 弹窗无任何单元测试；同目录仅有分类树测试 | `processDefinition/` 下 `category-tree.test.ts` 平铺，无 `__tests__` | 成立 |
| E13 | 前端类型漂移：`canEdit` 后端 VO 不返回；`formPath` 后端返回但前端未声明；API 入参为 `any` | `api/workflow/definition/model.d.ts:16`；`api/workflow/definition/index.ts:56,64` | 成立 |
| E14 | `FlowDefinitionBo` 同时被列表/未发布列表查询复用 | `FlowDefinitionController.cs:32,41` | 新增：拆分校验器会波及查询绑定，故本轮不拆 |
| E15 | 详情 `formBinding` 是值类型字段，未绑定时转换器写出 `null`（全局 `WhenWritingNull` 不作用于值类型），响应中该键仍存在、值为 `null` | `MudAdminJsonOptions.cs:25`；`WorkflowFormBinding.cs:261-267`；`FlowDefinitionQueryHandlers.cs:32` | 新增：前端类型应声明为可空 |
| E16 | 列表版本格式化 `V{n}.0` 与弹窗展示重复 | `data.tsx:30` | 新增：抽公共格式化函数 |
| E17 | 后端对 `flowCode` 只有必填 + 长度 40，无字符集约束 | `FlowDefinitionValidators.cs:14-19` | 新增：前端自造正则会与导入链路分叉 |
| E18 | 文档原引用 `frontend/AGENTS.md` 不存在 | 仓库该路径无文件，前端约定在根 `AGENTS.md` | 修正引用 |

> 后端 `LongToStringConverter` 保证 ID 与 `designRevision` 均以字符串返回；前端禁止用 `Number()` 转换，避免雪花 ID 精度丢失（`LongToStringConverter.cs:13-57`）。

---

## 2. 问题清单与分级

| 编号 | 等级 | 问题 | 用户影响 |
|---|---|---|---|
| **FIX-01** | P0 | 编辑不传 `expectedRevision` | 编辑任何流程定义都会失败，功能不可用 |
| **FIX-02** | P0 | 「表单路径」必填但后端丢弃；编辑时回显表单 ID/为空 | 用户被迫填写无效内容；编辑被二次卡住；概念误导 |
| **FIX-03** | P0 | 编辑回传整份 VO（含 `formBinding`） | 信息弹窗越权改写节点表单绑定，语义越权且有数据污染风险 |
| **FIX-04** | P0 | 已发布/失效定义仍显示「编辑信息」 | 用户编辑后必被后端拒绝，形成"可点必失败" |
| **FIX-05** | P0 | `flowCode` 编辑态可改，后端也不拦 | 版本族身份被改，历史版本/发布锁链路断裂 |
| **FIX-06** | P1 | 加载失败弹窗卡 loading；重复打开无请求序列控制 | 弹窗转圈无法操作，只能刷新页面 |
| **FIX-07** | P1 | 新增不继承左侧选中分类 | 每次新增都要重新找分类，与同页导入行为不一致 |
| **FIX-08** | P1 | 术语与输入引导缺失（流程code、无示例/无长度提示） | 术语门槛高，提交后才撞服务端错误 |
| **FIX-09** | P1 | 弹窗大块空白、信息层级不足 | 视觉不精致，编辑态看不到版本/发布状态 |
| **FIX-10** | P1 | 前端类型与后端契约漂移，API 入参 `any` | 同类缺陷无法被类型系统拦截 |
| **FIX-11** | P1 | 弹窗缺单元测试 | 核心提交契约无回归保护 |
| **FIX-12** | P2 | 表单绑定没有只读落点 | 用户不知道"表单"去哪配，容易回填到路径输入框 |

---

## 2.1 四视角评审结论

### 2.1.1 产品经理视角（问题是否成立 / 方案是否必要与最优）

| 评审项 | 结论 | 说明 |
|---|---|---|
| 编辑功能不可用 | **成立且必须本期修** | 不是体验问题而是功能不可用（FIX-01） |
| 「表单路径」字段 | **成立，直接下线** | 该字段在两套模型间错位；继续保留"必填但丢弃"会持续制造无效输入 |
| 发布态拦截 | **成立，隐藏优于置灰** | 置灰仍需解释原因；列表已有「复制流程」作为替代路径 |
| 编码不可修改 | **成立，且产品约束应由后端兜底** | 版本族身份是领域不变量，只靠前端只读无法覆盖导入/接口/脚本 |
| 新增继承分类 | **成立，必要性中等** | 同一页面两种行为不一致，属心智成本；改动极小 |
| 标题对象化 | **不成立（撤回 v1.0 提案）** | 全站弹窗均为「新增/编辑」，单独改这一处反而破坏一致性；对象识别由 `description`（`V2.0 · 未发布`）承担 |
| 编码正则 `/^[\w.-]{2,40}$/` | **不成立（撤回 v1.0 提案）** | 需求文档未定义字符集；后端与导入链路均不校验；前端自造规则会拒绝合法数据（如中文编码）。只保留"必填 + 40 字符 + trim" |
| 表单绑定只读摘要 | **成立，但去掉"去设计器"跳转** | 弹窗内有未保存编辑时跳转设计器会造成编辑丢失；列表已有「设计流程」入口，摘要只承担"表单不在这里配"的心智说明 |
| 编码重复提示 | **成立** | "同编码生成新版本"是既有产品行为，需要提前告知 |

**产品结论**：12 项问题全部真实，但 v1.0 有 3 项提案超出必要范围（标题词条、编码正则、类型补 `formPath`），已撤回；`flowCode` 不可变升级为 P0 并补后端。

### 2.1.2 系统架构师视角（前后端链路 / 架构冲突）

| 评审项 | 结论 | 说明 |
|---|---|---|
| 前端契约链路 | **补齐后完整** | 前端 → `PUT /workflow/definition` → `UpdateFlowDefinitionCommand`（`ITransactionalCommand`）→ 修订号 CAS → `DesignRevision+1`（`FlowDefinitionRepository.cs:143-173`）；只要补上 `expectedRevision` 链路即闭合 |
| 读模型与写模型边界 | **v1.0 判断正确** | `FormPath/FormCustom/FormBinding/Version/IsPublish` 全属读视图，写模型只有 `Id/FlowCode/FlowName/ModelValue/Category/FormBinding/ExpectedRevision/Listener*/Ext` |
| 后端是否可零改动 | **否** | 更新允许改 `flowCode` 且不加锁，违反 FR-1.4；应加一条领域不变量，无需改 DTO、端点、表结构，因此**不影响 OpenAPI 契约基线** |
| 校验器拆分 | **不做** | `FlowDefinitionBo` 被列表/未发布列表查询复用（E14），拆 add/update 校验器会扩大改动面；改为"编辑请求仍回显 `flowCode`，Handler 校验其与库内一致"，改动最小且能防"改错行" |
| 类型契约 | **修正** | 删除 `canEdit`（后端不返回）；`formPath` **不补**（无消费方，补了就是死类型）；`formBinding` 改为可选（E15）；入参强类型 |
| 请求序列控制 | **复用既有范式** | `trigger-modal.vue:96,197-225` 已有 `openRequestSeq + try/finally + 过期丢弃`，本弹窗照抄即可，不引入新范式 |
| i18n | **无冲突** | key 中英对齐由 `packages/foundation/src/i18n/__tests__/i18n.test.ts:34-43` 拦截 |
| 文档引用 | **有误** | `frontend/AGENTS.md` 不存在，已改为根 `AGENTS.md` |

**架构结论**：链路完整、无架构冲突；唯一缺口是后端缺少 `flowCode` 不变量（覆盖更新与设计器保存两个写入口，2 条单测），其余均在前端契约层收敛。

### 2.1.3 高级程序员视角（重复/冗余）

| 评审项 | 结论 | 处置 |
|---|---|---|
| 新增 `definition-payload.ts` | **不重复** | 定义模块此前无提交体组装纯函数，新增是必要抽象，且能被单测锁定 |
| 新增 `PublishStatusEnum` | **会与 `publishStatusOptions` 数值重复** | 先建枚举，再让 `publishStatusOptions` 引用枚举值，只保留一处字面量 |
| 版本展示 `V{n}.0` | **已重复**（列表与弹窗各写一次） | 抽 `formatDefinitionVersion` 到 `constant.ts`，两处共用 |
| 标题 i18n 词条 | **冗余** | 撤回 `addTitle/editTitle`，复用 `pages.common.add/edit` |
| 表单绑定摘要 | **可复用现有字段** | 直接用详情 `formBinding.kind` 判断，不新增接口、不解析 `formPath` |
| 打开序列逻辑 | **不应新写** | 复用 `trigger-modal` 的写法，保持一致 |
| `FlowDefinitionSaveBo` 加 `id` | **保留必要** | 编辑需回传主键；`id` 取自详情而非用户输入，仍属白名单字段 |

**开发结论**：v1.1 方案没有平行实现，全部落在既有文件与既有范式内；撤回 3 项冗余提案后净增代码约 40 行（含测试）。

### 2.1.4 测试负责人视角（质量保障）

| 风险 | 覆盖方式 |
|---|---|
| 提交契约回归（漏带修订号 / 多带只读字段） | 纯函数单测 4 例 + 组件 T1/T2 |
| 发布态拦截被绕过 | 组件 T3（详情返回 1/9） |
| 加载失败卡死 | 组件 T4（断言 `modalLoading(false)`） |
| 必填与分类继承 | 组件 T5/T7 |
| 脏关闭提示 | 组件 T6（`window.modal.confirm`） |
| 编辑态编码只读 | 组件 T8 |
| 后端不变量 | `FlowDefinitionCommandRevisionTests` 新增"更新不得改写编码" |
| i18n 漏词条 | `packages/foundation` i18n 一致性测试 |
| 类型漂移 | `pnpm typecheck` |

**测试结论**：原 v1.0 测试方案基本可用，需补 2 点——(1) 后端 `flowCode` 不变量单测；(2) T6 需在测试内注入 `window.modal`，因为 `useBeforeCloseDiff` 直接依赖全局 `window.modal.confirm`。

---

## 3. 目标与非目标

### 3.1 目标

| 目标 | 可衡量口径 |
|---|---|
| 编辑可用 | 编辑未发布定义可成功保存，且并发修订号参与校验 |
| 契约一致 | 提交体只含后端 `FlowDefinitionBo` 可写字段，不再出现无效字段 |
| 状态前置 | 已发布/失效定义不出现可点击的「编辑信息」入口 |
| 身份不变 | 任何入口都无法把定义的 `flowCode` 改成别的值（后端拒绝 + 前端只读） |
| 心智一致 | 新增继承左侧分类；字段文案准确表达用途；编辑态可见版本与绑定摘要 |
| 可回归 | 纯函数 4 例 + 组件 T1~T8 + 后端 1 例，`pnpm test:unit` 全绿 |
| 改动可枚举 | 前端 4 个文件 + 1 个设计器面板 + 2 个测试文件 + 2 份 i18n；后端 2 个 Handler + 1 个常量 + 2 条测试；不动 DTO/端点/表结构 |

### 3.2 非目标

- 不重构设计器与表单绑定编辑（`MimicDesigner`、`ApprovalNodePanel`）。
- 不把「编辑信息」升级成"定义详情只读页"。
- 不调整列表列定义、分页、分类树交互（除新增默认分类外）。
- 不统一导入弹窗的标签形态（D5 暂缓）。
- 不引入 `flowCode` 字符集正则（D6）。
- 不为弹窗单独改标题文案（D7）。

---

## 4. 总体方案

### 4.1 设计原则

1. **读写模型分离**：新增 `FlowDefinitionSaveBo` / `FlowDefinitionUpdateBo`（只含可写字段），详情读取仍用 `ProcessDefinition`；禁止 `...record` 直传。
2. **只读投影不参与写**：`FormPath`、`FormBinding`、`Version`、`IsPublish` 只用于展示，永不进入提交体。
3. **状态前置拦截**：列表入口按 `isPublish === Unpublished` 裁剪，弹窗打开时二次校验，避免"可点必失败"。
4. **身份由后端兜底**：编辑时 `flowCode` 必须与库内一致，否则 Handler 抛领域错误；前端只读只是第一道防线。
5. **契约固化在纯函数**：把提交体组装抽为 `toSavePayload`，用纯单测锁住"字段白名单 + trim"。
6. **复用既有范式**：打开序列复用 `trigger-modal` 写法；脏关闭复用 `useBeforeCloseDiff`；状态枚举复用 `publishStatusOptions`。

### 4.2 修复后的数据流

```
新增：列表(选中分类) → 弹窗(分类/编码/名称) → POST {category,flowCode,flowName}
      → 后端生成 V{n} + MIMIC 骨架 → emit(add,id) → 跳设计器

编辑：列表(isPublish=0) → 弹窗 GET 详情 → 记录 designRevision + 表单绑定摘要
      → PUT {id,category,flowCode,flowName,expectedRevision}
      → 后端校验修订号 + 编码未变 → DesignRevision+1 → 刷新列表 → 设计器继续编排
```

### 4.3 交付批次

| 批次 | 内容 | 目标 |
|---|---|---|
| B1（P0） | FIX-01、FIX-02、FIX-03、FIX-04、FIX-05（含后端不变量） | 恢复编辑主链路，阻断错误写入 |
| B2（P1） | FIX-06、FIX-07、FIX-08、FIX-09、FIX-10、FIX-11 | 健壮性、类型与体验 |
| B3（P2） | FIX-12 | 心智补位（表单绑定只读摘要） |

---

## 5. 详细修复方案

### 5.1 P0

#### FIX-01 编辑提交携带并发修订号

- **根因**：详情接口返回 `designRevision`，但弹窗从未保存与回传；后端 `UpdateFlowDefinitionCommandValidator` 与 Handler 双重强制 `ExpectedRevision`。
- **改法**：
  1. 新增 `const expectedRevision = ref('')`，在详情加载成功后写入 `String(record.designRevision)`（保持字符串，禁止 `Number()`）。
  2. 提交时编辑分支合并 `expectedRevision`；新增分支不携带。
  3. 并发冲突、定义不存在、已发布禁改等错误由 `runtime.http` 统一提示，弹窗只负责 `finally` 解锁，不重复 toast。
- **代码示意**：

```ts
// onOpenChange 内（详情分支）
const record = await workflowDefinitionInfo(id);
if (record.isPublish !== PublishStatusEnum.Unpublished) {
  message.warning($t('pages.workflow.processDefinition.publishedReadonly'));
  modalApi.close();
  return;
}
expectedRevision.value = String(record.designRevision);
formData.value = {
  ...getDefaultValues(),
  category: record.category,
  flowCode: record.flowCode,
  flowName: record.flowName,
  id: record.id,
};
```

```ts
// handleConfirm 内
const payload = toSavePayload(formData.value);
if (isUpdate.value) {
  const id = formData.value.id;
  if (id === undefined) {
    return; // 详情未加载成功，禁止提交
  }
  await workflowDefinitionUpdate({
    ...payload,
    id,
    expectedRevision: expectedRevision.value,
  });
  emit('reload', 'update');
} else {
  const created = await workflowDefinitionAdd(payload);
  emit('reload', 'add', created ? String(created) : undefined);
}
```

- **验收**：
  - Given 未发布定义 V2.0，When 修改名称并确认，Then 保存成功且 `expectedRevision` 等于详情 `designRevision`。
  - Given 详情加载后另一用户已保存（修订号变化），When 本次确认，Then 后端返回冲突提示，弹窗保留输入可重试。
  - Given 详情加载失败，When 点击确认，Then 不发请求、弹窗不自动关闭。

#### FIX-02 下线「表单路径」输入项

- **根因**：`FormPath` 是 `WorkflowFormBinding` 的读视图投影（在线表单是 formId、业务表单是 route），后端写模型没有该字段；表单绑定实际由设计器维护。
- **改法**：
  1. 从 `FormData`、`getDefaultValues`、`formRules`、模板 `FormItem` 中删除 `formPath`。
  2. 同步删除 i18n key `formPath`（zh-CN / en-US 双语，保持 key 对齐）。
  3. 需要保留"表单在哪配"的信息时，走 FIX-12 的只读摘要（P2），不再提供输入框。
- **验收**：
  - Given 打开新增弹窗，Then 只有分类、流程编码、流程名称三个字段，三者均必填。
  - Given 编辑已绑定在线表单的定义，Then 不再出现"表单路径 = 雪花 ID"的输入框。

#### FIX-03 写模型白名单与纯函数下沉

- **根因**：`formData` 由整份详情展开，`cloneDeep` 后原样提交；后端 `Update` 会消费 `formBinding` 并重写申请人节点绑定。
- **改法**：
  1. `api/workflow/definition/model.d.ts` 新增写模型（`id` 仅编辑携带）：

```ts
/** 新增/修改流程定义可写字段（对齐后端 FlowDefinitionBo，只读投影禁止回传） */
export interface FlowDefinitionSaveBo {
  category?: string;
  flowCode?: string;
  flowName?: string;
  id?: ID;
}

/** 修改流程定义：主键与并发修订号必填 */
export interface FlowDefinitionUpdateBo extends FlowDefinitionSaveBo {
  expectedRevision: string;
  id: ID;
}
```

  2. `api/workflow/definition/index.ts` 的 `workflowDefinitionAdd/Update` 入参由 `any` 改为 `FlowDefinitionSaveBo` / `FlowDefinitionUpdateBo`。
  3. 新增纯函数 `processDefinition/definition-payload.ts`：

```ts
export interface ProcessDefinitionForm {
  category?: string;
  flowCode?: string;
  flowName?: string;
  id?: ID;
}

export function toSavePayload(form: ProcessDefinitionForm): FlowDefinitionSaveBo {
  const payload: FlowDefinitionSaveBo = {
    category: form.category,
    flowCode: form.flowCode?.trim(),
    flowName: form.flowName?.trim(),
  };
  if (form.id !== undefined) {
    payload.id = form.id;
  }
  return payload;
}
```

  4. `handleConfirm` 只用 `toSavePayload` 组装，禁止 `cloneDeep(formData.value)` 直发。

- **验收**：
  - Given 编辑打开的是已绑定在线表单的定义，When 仅修改名称，Then 请求体只含 `id/category/flowCode/flowName/expectedRevision`，不含 `formBinding`。
  - Given 名称前后有空格，Then 提交前被 trim。

#### FIX-04 已发布/失效定义的编辑入口前置拦截

- **根因**：后端 `EnsureEditable` 只允许 `IsPublish === 0`；未发布页签实际包含 0（未发布）与 9（失效）。
- **改法**：
  1. `constant.ts` 新增（并让 `publishStatusOptions` 引用它，消除数值重复）：

```ts
export const PublishStatusEnum = {
  Published: 1,
  Unpublished: 0,
  Expired: 9,
} as const;
```

  2. `index.vue` 行内「编辑信息」增加 `row.isPublish === PublishStatusEnum.Unpublished` 条件。
  3. 弹窗打开详情后二次校验，不满足则 `message.warning` + 关闭（防入口遗漏/直链场景）。
  4. 已发布行的替代路径：保留既有「复制流程」（复制后进入未发布页签再编辑），无需新增交互。
- **验收**：
  - Given 已发布行，Then 不显示「编辑信息」，只显示「查看流程/取消发布/复制」等已发布动作。
  - Given 失效（9）行，Then 同样不显示「编辑信息」。
  - Given 通过旧入口强行打开弹窗，Then 提示"已发布或已失效的流程定义禁止原地修改，请复制为新版本后编辑"并关闭。

#### FIX-05 `flowCode` 版本族身份保护

- **根因**：`flowCode` 是版本族身份（历史版本、发布锁、设计器锁均按编码），后端更新允许改写且未加锁（E7）。
- **改法**：
  1. **后端（唯一后端不变量）**：`UpdateFlowDefinitionCommandHandler` 在加载定义、校验修订号与可编辑性后，比较入参 `FlowCode` 与库内值；不一致直接抛领域错误，不再赋值。同一不变量必须覆盖**设计器保存**入口（`SaveDesignerDefinitionCommandHandler` 同样写 `FlowCode`），否则设计器仍可改坏版本族。
  2. **前端（体验层）**：编辑态 `flowCode` 输入框 `disabled`，附提示"流程编码创建后不可修改，如需新编码请复制为新流程"；设计器「流程属性」中的编码对已有定义同样只读。
  3. 新增态保持可编辑：必填、`maxlength=40`（与后端上限一致），并提示"与已有编码相同将生成新版本"。
  4. **不引入字符集正则**（D6）：需求文档未定义，导入链路不校验，前端自造规则会拒绝合法数据。

- **后端代码示意**：

```csharp
if (!string.IsNullOrWhiteSpace(body.FlowCode)
    && !string.Equals(body.FlowCode.Trim(), definition.FlowCode, StringComparison.Ordinal))
{
    throw new DomainException("流程编码创建后不可修改，请复制为新流程后再调整编码");
}
```

- **为什么编辑请求仍携带 `flowCode`**：`FlowDefinitionBo` 同时服务新增与列表查询（E14），校验器要求编码非空；编辑回显编码可同时校验"客户端操作的确实是这一行"，属于白名单内的身份回显字段，不构成可写字段。
- **验收**：
  - Given 编辑 V3.0，Then 编码只读且不进入可编辑焦点。
  - Given 直接调用 `PUT /workflow/definition` 传入不同 `flowCode`，Then 后端拒绝且不写库。
  - Given 设计器保存（`/workflow/designer/**`）提交不同 `flowCode`，Then 后端同样拒绝且不写库。
  - Given 新增时输入 41 个字符，Then 输入框阻止继续输入。

### 5.2 P1

#### FIX-06 加载健壮性与请求序列

- **根因**：`modalLoading(true)` 后无 `finally`；快速重复打开时存在后发先至覆盖风险。
- **改法**（照抄 `trigger-modal.vue:96,197-225` 的既有范式）：
  1. 增加 `let openRequestSeq = 0;`，每次打开自增，异步返回后比对序号，过期结果丢弃。
  2. `onOpenChange` 用 `try/finally` 包住分类树与详情加载，`finally` 在序号仍有效时必置 `modalLoading(false)`。
  3. 加载失败不额外 toast（HTTP 层已统一提示），保持弹窗可关闭、可重试。
- **验收**：
  - Given 详情接口 500，Then loading 在 finally 中复位，弹窗可关闭，再次打开可重试。
  - Given 连续快速点击两条记录的编辑，Then 只渲染最后一次打开的详情。

#### FIX-07 新增继承左侧选中分类

- **根因**：`handleAdd` 只传 `{}`；导入弹窗会传当前选中分类。
- **改法**：
  1. `index.vue`：

```ts
function handleAdd() {
  const selected = selectedCode.value[0];
  modalApi.setData({
    category: selected === undefined ? undefined : String(selected),
  });
  modalApi.open();
}
```

  2. 弹窗 `onOpenChange` 新增分支：`formData.value = { ...getDefaultValues(), category }`。
  3. 分类仍可修改；未选中分类时保持为空并提示必填。
- **说明**：分类主键统一用字符串传递（`CategoryTree.id` 为 `number | string`，实际为雪花字符串），**不做 `Number()` 转换**，避免精度丢失（导入弹窗现有 `Number()` 写法不属本范围）。
- **验收**：
  - Given 左侧选中"假勤管理/请假"，When 点击新增，Then 弹窗分类预填该节点且显示完整路径。
  - Given 未选中任何分类，Then 弹窗分类为空。

#### FIX-08 术语、占位与长度提示

- **改法**：
  1. 中文 `flowCode` 由「流程code」改为「流程编码」（en-US 保持 `Flow code`）。
  2. 输入引导：编码占位「如：leave」、名称占位「如：员工请假流程」；编码下方提示"与已有编码相同将生成新版本"；编辑态改为"流程编码创建后不可修改"。
  3. 编码 `maxlength=40`、名称 `maxlength=100`，与后端校验一致。
  4. **不改标题**：继续使用 `pages.common.add/edit`，与同页其它弹窗保持一致；对象识别交给 `description`（FIX-09）。
- **验收**：
  - Given 打开弹窗，Then 字段文案为完整中文术语，无中英混排。
  - Given 输入超长，Then 输入框阻止继续输入。

#### FIX-09 视觉与信息层级

- **改法**：
  1. 删除内容区 `min-h-[400px]`，由 Modal 自带 `min-h-40` 兜底，弹窗高度贴合内容。
  2. 编辑态通过 Modal `description` 显示 `V{version}.0 · {发布状态}`（如 `V2.0 · 未发布`），让用户确认编辑对象；版本格式化抽出 `formatDefinitionVersion`，列表列与之共用。
  3. 保持 `FORM_LABEL_COL` 左标签形态（CRUD 弹窗主流形态）；同页导入弹窗的"标签在上"形态不强行统一（D5）。
- **验收**：
  - Given 新增弹窗，Then 无大块空白，内容区高度随字段自然收缩。
  - Given 编辑弹窗，Then 标题右侧可见版本与发布状态。

#### FIX-10 类型契约对齐

- **改法**：
  1. `ProcessDefinition` 删除后端并不返回的 `canEdit`。
  2. **不新增 `formPath` 字段**：前端没有任何消费方，补类型只会产生死代码；只读投影由 `formBinding` 承担。
  3. `formBinding` 改为 `formBinding?: null | WorkflowFormBinding`（未绑定时后端因全局忽略 null 而不返回该键，E15）。
  4. `FormData.id` 使用 `ID`（`number | string`），与全局 long→string 契约一致。
  5. 新增/更新 API 入参改为 `FlowDefinitionSaveBo` / `FlowDefinitionUpdateBo`，消除 `any`。
- **验收**：
  - Given 误把 `formBinding` 加入提交体，Then TypeScript 报错（对象字面量多余属性检查）。
  - `pnpm typecheck` 0 error。

#### FIX-11 单元测试

- 见第 6 节。核心是"提交契约"、"状态拦截"与"编码只读"。

### 5.3 P2

#### FIX-12 表单绑定只读摘要

- **改法**：编辑态在表单末尾增加只读一行「表单」：
  - 在线表单：`在线表单（ID: {formId}）`；
  - 业务表单：`业务表单（{route}）`；
  - 未绑定：`未绑定`；
  - 同行附弱化说明"表单绑定在流程设计器中维护"。
- **为什么不做"去设计器配置"跳转**：弹窗内可能存在未保存编辑，跳转会触发脏关闭并丢失输入；列表行已有「设计流程」入口，摘要只需补"表单不在这里配"的心智缺口。
- **验收**：Given 编辑已绑定在线表单的定义，Then 展示只读绑定摘要且无输入框。
- **决策**：D4 已定案（只读摘要，不做跳转）。

---

## 6. 测试方案（FIX-11）

### 6.1 纯函数单测（前置）

新增 `views/workflow/processDefinition/definition-payload.ts` 与 `__tests__/definition-payload.test.ts`：

| 用例 | 断言 |
|---|---|
| 新增 payload | 只含 `category/flowCode/flowName`；无 `id/expectedRevision` |
| 编辑 payload | 含 `id`；无 `formBinding/version/isPublish/expectedRevision`（修订号由调用方合并） |
| trim | 编码/名称前后空格被裁剪 |
| 空 id | `id === undefined` 时不输出 `id` 键 |

### 6.2 组件测试

文件：`views/workflow/processDefinition/__tests__/process-definition-modal.test.ts`，范式沿用 `views/workflow/processInstance/__tests__/instance-variable-modal.test.ts`（`vi.mock('@/components')` 暴露 `modalOptions`，mock `@/api/workflow/*`、`@/components/global/form`、`@/locales`、`@mud/foundation`）。测试内需注入 `window.modal = { confirm: vi.fn() }`，因为 `useBeforeCloseDiff` 直接依赖该全局。

| 编号 | 用例 | 断言 |
|---|---|---|
| T1 | 新增打开并确认 | `workflowDefinitionAdd` 入参只含白名单字段；`expectedRevision` 不出现 |
| T2 | 编辑打开并确认 | 详情被调用；更新入参含 `expectedRevision = designRevision`，且不含 `formBinding` |
| T3 | 已发布/失效拦截 | 详情返回 `isPublish=1/9` 时提示并 `modalApi.close()`，不调用 update |
| T4 | 详情加载失败 | `modalLoading(false)` 被调用；弹窗仍可关闭，确认不发起写请求 |
| T5 | 必填校验 | 分类为空时 `workflowDefinitionAdd` 不被调用 |
| T6 | 脏关闭 | 修改字段后触发 `onBeforeClose`，弹出二次确认（mock `window.modal.confirm`） |
| T7 | 分类继承 | `getData()` 返回 `category` 时表单预填该值 |
| T8 | 编辑态编码只读 | `flowCode` 输入框为 disabled |

### 6.3 后端单测（FIX-05 配套）

`backend/tests/MudAdmin.Modules.Workflow.Tests/FlowDefinitionCommandRevisionTests.cs` 新增：

| 用例 | 断言 |
|---|---|
| 更新_流程编码变更时拒绝且不写库 | 抛 `DomainException` 且消息含"不可修改"；`UpdateAsync` 未被调用 |
| 更新_编码与库内一致时放行 | 修改名称成功，`UpdateAsync` 调用一次 |

### 6.4 门禁命令

```powershell
# 前端（在 frontend/ 下）
pnpm --dir admin test:unit src/views/workflow/processDefinition/__tests__/definition-payload.test.ts
pnpm --dir admin test:unit src/views/workflow/processDefinition/__tests__/process-definition-modal.test.ts
pnpm --dir packages/foundation test:unit src/i18n
pnpm typecheck
pnpm test:unit
pnpm lint
pnpm check:boundaries

# 后端（在 backend/ 下）
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
```

> 后端只改 Handler 逻辑，不改 DTO/端点，OpenAPI 基线不受影响；ContractTests 用于证明这一点。

### 6.5 手工回归

新增（含继承分类/重复编码/超长输入）→ 设计器保存 → 发布 → 已发布行入口裁剪 → 编辑未发布 → 并发冲突 → 重启页面后再次编辑 → 取消/脏关闭 → 编辑态表单摘要展示。

---

## 7. i18n 清单（zh-CN / en-US 同步）

| key | 动作 | zh-CN | en-US |
|---|---|---|---|
| `formPath` | **删除** | — | — |
| `flowCode` | 修改 | 流程编码 | Flow code |
| `flowCodePlaceholder` | 新增 | 如：leave | e.g. leave |
| `flowCodeHint` | 新增 | 与已有编码相同将生成新版本 | Using an existing code creates a new version |
| `flowCodeImmutable` | 新增 | 流程编码创建后不可修改 | Flow code cannot be changed after creation |
| `flowNamePlaceholder` | 新增 | 如：员工请假流程 | e.g. Employee leave approval |
| `publishedReadonly` | 新增 | 已发布或已失效的流程定义禁止原地修改，请复制为新版本后编辑 | Published or expired definitions cannot be edited in place. Copy it to a new version first. |
| `formBindingLabel` | 新增 | 表单 | Form |
| `formBindingNone` | 新增 | 未绑定 | Not bound |
| `formBindingOnline` | 新增 | 在线表单（ID: {id}） | Online form (ID: {id}) |
| `formBindingBusiness` | 新增 | 业务表单（{route}） | Business form ({route}) |
| `formBindingDesignerHint` | 新增 | 表单绑定在流程设计器中维护 | Form binding is maintained in the flow designer |

> 不新增 `addTitle` / `editTitle`（标题复用 `pages.common.add/edit`）。双语 key 必须对齐，`packages/foundation/src/i18n` 的一致性测试会拦截遗漏。

---

## 8. 风险、取舍与回滚

| 编号 | 风险 | 等级 | 应对 |
|---|---|---|---|
| RK-01 | 修订号过期导致并发冲突 | 中 | 保留用户输入，依赖后端冲突提示；不自动重试，避免覆盖他人修改 |
| RK-02 | 下线「表单路径」后用户不知表单在哪配 | 中 | FIX-12 只读摘要 + 设计器入口说明 |
| RK-03 | 隐藏已发布行「编辑信息」被误认为权限丢失 | 低 | 保留「复制流程」动作；必要时在列头 tooltip 说明 |
| RK-04 | 新增默认分类为父分类 | 低 | 列表分类筛选本就包含后代（`ExpandCategoryIdsAsync`），语义一致；如需仅叶子见 D3 |
| RK-05 | 删除 i18n key 影响其他页面 | 低 | 已全仓检索，仅本弹窗引用；删除后跑 i18n 测试 |
| RK-06 | 后端拒绝编码变更影响导入/脚本 | 低 | 导入走 `ImportFlowDefinitionCommand`，不经过该 Handler；脚本改编码本就不是合法运维动作 |
| RK-07 | 编辑请求仍携带 `flowCode` 被误读为可写字段 | 低 | 代码注释标注"身份回显"；Handler 强校验不一致即拒绝 |

**回滚**：前端与 i18n 回退提交即可；后端仅回退 Handler 中一条判断与对应单测，无数据迁移、无配置开关。

---

## 9. 验收清单

- [x] FIX-01 编辑成功保存，提交体含 `expectedRevision`
- [x] FIX-02 「表单路径」字段与 i18n key 已删除，新增仅 3 个字段
- [x] FIX-03 提交体白名单化，不再回传 `formBinding`
- [x] FIX-04 已发布/失效行不出现「编辑信息」，弹窗二次守卫生效
- [x] FIX-05 编辑态编码只读；后端在更新与设计器保存两条写入口都拒绝改编码；新增编码长度校验生效
- [x] FIX-06 加载失败 loading 复位；快速重复打开只保留最后一次
- [x] FIX-07 新增继承左侧选中分类
- [x] FIX-08 术语、占位、长度提示到位（标题保持全站一致）
- [x] FIX-09 弹窗无大块空白；编辑态展示版本与发布状态
- [x] FIX-10 `canEdit` 清理、`formBinding` 可选、API 入参强类型
- [x] FIX-11 新增 2 个前端测试文件 + 1 组后端用例，T1~T9 通过，`pnpm test:unit` 全绿
- [x] FIX-12 编辑态表单绑定只读摘要
- [x] `pnpm typecheck` / `pnpm lint` / `pnpm check:boundaries` 0 error
- [x] `dotnet test tests/MudAdmin.Modules.Workflow.Tests` 全绿
- [x] i18n 中英 key 对齐通过

---

## 附录 A · 文件级改造清单

| 文件 | 改动 |
|---|---|
| `views/workflow/processDefinition/process-definition-modal.vue` | 删除 formPath；新增 `expectedRevision`/`currentRecord`；请求序列 + try/finally；发布态守卫；分类继承；占位/长度/编码只读；移除 `min-h-[400px]`；`description`；表单绑定摘要；改用 `toSavePayload` |
| `views/workflow/processDefinition/index.vue` | 「编辑信息」按 `isPublish === Unpublished` 裁剪；`handleAdd` 传当前分类 |
| `views/workflow/processDefinition/constant.ts` | 新增 `PublishStatusEnum`、`formatDefinitionVersion`；`publishStatusOptions` 引用枚举 |
| `views/workflow/processDefinition/data.tsx` | 版本列改用 `formatDefinitionVersion` |
| `views/workflow/processDefinition/definition-payload.ts`（新增） | `ProcessDefinitionForm` + `toSavePayload` 纯函数 |
| `views/workflow/processDefinition/__tests__/definition-payload.test.ts`（新增） | 纯函数 4 例 |
| `views/workflow/processDefinition/__tests__/process-definition-modal.test.ts`（新增） | 组件 T1~T8 |
| `api/workflow/definition/model.d.ts` | 新增 `FlowDefinitionSaveBo`/`FlowDefinitionUpdateBo`；删除 `canEdit`；`formBinding` 可选 |
| `api/workflow/definition/index.ts` | 新增/更新入参改为强类型 |
| `packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/workflow/processDefinition.json` | 删除 `formPath`；改名 `flowCode`；新增占位/提示/只读/摘要文案 |
| `modules/.../Application/Definitions/FlowDefinitionCommands.cs` | 更新路径拒绝编码变更，删除编码赋值 |
| `modules/.../Application/Definitions/DesignerCommands.cs` | 设计器保存对已有定义拒绝编码变更，编码统一回显库内值 |
| `modules/.../Domain/WorkflowConstants.cs` | 新增 `WorkflowMessages.FlowCodeImmutable`，两条写入口共用同一文案 |
| `views/workflow/components/designer/mimic/panels/FlowPropertiesPanel.vue` | 已有定义的流程编码输入只读，并提示不可修改 |
| `tests/MudAdmin.Modules.Workflow.Tests/FlowDefinitionCommandRevisionTests.cs` | 新增编码不可变用例（更新入口 + 设计器保存入口） |

---

## 附录 B · 决策点（已定案）

| 编号 | 决策 | 结论 | 影响 |
|---|---|---|---|
| D1 | 编辑态 `flowCode` 是否可改 | **不可改：前端只读 + 后端拒绝** | 保护版本族身份，覆盖接口/脚本入口 |
| D2 | 已发布行「编辑信息」处置 | **隐藏**，保留「复制流程」 | 避免"可点必失败" |
| D3 | 分类是否允许选父节点 | **允许**（与列表分类含后代筛选一致） | 无需树选择 `selectable` 控制 |
| D4 | 表单绑定只读摘要 | **本期做，只读不跳转** | 补心智缺口且不丢编辑 |
| D5 | 导入弹窗标签形态是否统一 | **暂缓** | 统一会扩大改动面，收益有限 |
| D6 | 是否引入 `flowCode` 字符集正则 | **不引入** | 需求未定义，且导入链路不校验，避免误拒合法编码 |
| D7 | 弹窗标题是否对象化 | **不改** | 全站弹窗统一「新增/编辑」，对象识别由 `description` 承担 |

---

## 附录 C · 实施顺序

1. **B1（先止血）**：后端 FIX-05 不变量 → 前端 FIX-01 → FIX-02 → FIX-03 → FIX-04，完成后编辑主链路恢复、错误写入被阻断。
2. **B2（契约与体验）**：FIX-10 → FIX-08 → FIX-09 → FIX-07 → FIX-06 → FIX-11。
3. **B3（心智补位）**：FIX-12。
4. 每批次结束即跑第 6.4 节命令，避免集中返工。

---

## 附录 D · 合规声明

> 本方案为产品设计与前端技术方案参考，具体实施请结合公司合规与法务要求确认。

---

## 附录 E · 实施记录（2026-12-06）

### E.1 落地清单

| 层 | 文件 | 内容 |
|---|---|---|
| 后端 | `modules/.../Application/Definitions/FlowDefinitionCommands.cs` | 更新路径校验 `flowCode` 与库内一致，否则抛"流程编码创建后不可修改"；删除编码赋值 |
| 后端 | `modules/.../Application/Definitions/DesignerCommands.cs` | 设计器保存对已有定义执行同一编码不变量，并把编码统一回显为库内值 |
| 后端 | `modules/.../Domain/WorkflowConstants.cs` | 新增 `WorkflowMessages.FlowCodeImmutable`，两个写入口共用 |
| 后端 | `tests/MudAdmin.Modules.Workflow.Tests/FlowDefinitionCommandRevisionTests.cs` | 新增「更新_流程编码变更时拒绝且不写库」「更新_编码回显一致时允许改名称」「设计器保存_流程编码变更时拒绝且不写库」 |
| 前端 | `views/workflow/processDefinition/process-definition-modal.vue` | `expectedRevision` / 请求序列 / try-finally / 发布态守卫 / 删除 formPath / 编码只读 / 占位与长度 / description / 表单绑定摘要 / 白名单提交；加载失败只复位 loading 不抛未处理拒绝 |
| 前端 | `views/workflow/processDefinition/index.vue` | 「编辑信息」按 `isPublish === Unpublished` 裁剪；新增继承左侧分类 |
| 前端 | `views/workflow/components/designer/mimic/panels/FlowPropertiesPanel.vue` | 已有定义的流程编码只读并提示不可修改 |
| 前端 | `views/workflow/processDefinition/constant.ts` | `PublishStatusEnum`、`formatDefinitionVersion`；`publishStatusOptions` 引用枚举 |
| 前端 | `views/workflow/processDefinition/data.tsx` | 版本列复用 `formatDefinitionVersion` |
| 前端 | `views/workflow/processDefinition/definition-payload.ts`（新增） | `ProcessDefinitionForm` + `toSavePayload` |
| 前端 | `api/workflow/definition/{model.d.ts,index.ts}` | `FlowDefinitionSaveBo`/`FlowDefinitionUpdateBo`；删除 `canEdit`；`formBinding` 可选；消除 `any` |
| 前端 | `packages/foundation/.../processDefinition.json`（zh-CN / en-US） | 删除 `formPath`；改名 `flowCode`；新增占位/提示/只读/摘要词条 |
| 测试 | `__tests__/definition-payload.test.ts`、`__tests__/process-definition-modal.test.ts`（新增） | 纯函数 4 例 + 组件 T1~T9 |

### E.2 门禁结果

| 命令 | 结果 |
|---|---|
| `dotnet build MudAdmin.slnx` | 0 error |
| `dotnet test tests/MudAdmin.ArchTests` | 89 通过（net10.0 / net11.0 双目标） |
| `dotnet test tests/MudAdmin.ContractTests` | 140 通过（OpenAPI 基线未变更） |
| `dotnet test tests/MudAdmin.Modules.Workflow.Tests` | 975 通过（含更新入口 2 例 + 设计器保存 1 例） |
| `pnpm typecheck`（workspace） | 全包 0 error |
| `pnpm lint` | 0 error（既有 warning 未新增错误） |
| `pnpm test:unit` | admin 79 文件 / 440 用例通过（首轮 4 个文件因 Node 堆内存不足崩溃，单独复跑通过，非用例失败）；`packages/foundation` 等其余包通过 |
| `packages/foundation` i18n 一致性 | 4 通过 |

### E.3 与 v1.0 的偏差说明

1. 后端由"零改动"改为"1 条领域不变量，覆盖更新与设计器保存两条写入口"，不改 DTO / 端点 / 表结构，OpenAPI 基线未变。
2. 撤回 `addTitle` / `editTitle`：标题继续使用 `pages.common.add/edit`，对象识别由 `description` 承担。
3. 撤回 `flowCode` 字符集正则：只保留必填 + 40 字符 + trim。
4. 撤回给 `ProcessDefinition` 补 `formPath` 类型：无消费方，改为 `formBinding` 可选。
5. FIX-12 去掉"去设计器"跳转：避免弹窗未保存编辑丢失，改为只读摘要 + 说明。
6. 组件测试在原 T1~T8 基础上增加 T9（版本与表单绑定摘要）。
