# 表单与流程设计融合实施方案（P0 / P1 / P2）

- 版本：v2.1（2026-11-29，完成 D1/D2/D3/D07 修复并回填自动化测试证据）
- 状态：实施基线（浏览器验收仍有未执行项，见 §14.9）
- 定位：把现有「在线表单设计」与「流程设计」融合为统一工作台，修复选项条件、运行时取值、发布版本与并发一致性问题。
- 适用范围：`frontend/admin`、`frontend/home`、`frontend/packages/workflow`、`backend/modules/MudAdmin.Modules.Workflow` 及其测试。
- 前置边界：项目尚未发布，不做历史数据迁移、双写、灰度开关或长期兼容层；目标契约一次改到位。现有 DSL/SpEL 仍作为高级表达式模式保留，这不是旧数据兼容分支。

> 本文的 P0/P1/P2 是「表单与流程融合」新一轮优先级，不与旧 Spec 的批次编号等同。
>
> 本文替代 `workflow-designer-ux/spec.md`、`workflow-p2/spec.md` 中「不新增在线表单设计器」「表单设计只做占位」「该轮后端零改动」的边界；MIMIC 顺序树、已发布定义只读、节点类型与 `ext`、表单白名单、服务端字段权限、现有流程引擎等约束继续有效。

---

## 1. 评审结论

### 1.1 四角评审结果

| 角色 | 结论 | 关键修正 |
|---|---|---|
| 产品经理 | P0 的选项条件、字段目录、运行时取值和发布漂移都是真实缺陷；统一工作台有明确必要性 | 不把「内嵌表单」和「模板表单」做成两套所有权模式；二者都是现有 `FlowForm`，仅区分新建/选择交互 |
| 系统架构师 | 扩展现有版本、绑定、事务和条件求值接缝可行；原文不能直接实施 | 增加定义 revision/CAS、同 `flowCode` 发布串行化、发起行锁；修正 `query-def` 与发布不可变性的现状描述 |
| 高级程序员 | 可复用 Mimic、form-create 编辑器、表单版本/单据投影、条件表达式、远程选项、模拟和版本对比 | 删除名不副实的 `onlyNodeSkip`；不新增 `ProcessRelease`、`releaseHash`、业务适配器版本注册表或第四套表达式引擎 |
| 测试负责人 | 原测试矩阵方向正确，但不足以证明原子性、并发、精确版本和权限闭环 | 增加前后端共同 fixture、SQLite 事务回滚、同编码并发发布、发起 TOCTOU、过期版本、权限与浏览器负向场景 |

### 1.2 最终决策

| 决策 | 结论 |
|---|---|
| 产品形态 | 现有 `MimicDesigner` 升级为「基础设置 / 表单设计 / 流程设计 / 发布设置」四 Tab，不新增第二套画布 |
| 表单来源 | 在线表单、业务表单、无表单；在线表单的新建/已有选择只是 UI 策略，不新增持久化模式 |
| 字段契约 | 新增统一 `WorkflowFieldDescriptor`，作为条件、字段权限、规则赋值和字段驱动办理人的共同元数据 |
| 条件存储 | 可视化条件使用 `skipCondition` 中的 `condition-v1@@` JSON AST；DSL/SpEL/SNEL 继续作为高级模式 |
| 条件取值 | 表单字段统一引用 `formData.<path>`；支持对象成员、数组下标和类型化比较，不把对象/数组文本化后比较 |
| 选项条件 | 静态、字典、已登记远程选项由描述符驱动；远程选项发布时只验证登记与值形状，不出网 |
| 精确版本 | 在线绑定扩展为 `formId + formVersionId`；实例、任务、历史沿用现有绑定快照 |
| 发布一致性 | 使用不可变定义 + 精确表单版本 + 单调 `designRevision`；不存 `releaseHash` |
| 草稿并发 | 定义用 `designRevision`；在线表单草稿额外使用服务端计算的 `formContentHash` 作为期望值 |
| 保存一致性 | 扩展现有 `save-json` 为流程与在线表单草稿的原子保存；移除 `onlyNodeSkip` |
| 业务表单 | 保留 `route`；描述符作为开始节点 `ext` 中的设计快照，不虚构业务数据端口，不引入 `route@adapterVersion` |
| 引擎边界 | 不重写流程引擎，不改令牌、汇聚、办理、会签/票签、子流程和超时语义 |
| 依赖边界 | 不新增前端依赖；form-create 仍只在管理端懒加载，不下沉到业务端或 APP |

审计基线（2026-11-29，实施前）：`dotnet test tests/MudAdmin.Modules.Workflow.Tests --no-restore` 763 项通过；`pnpm --dir packages/workflow test:unit` 18 个文件、137 项通过；`packages/workflow` 类型检查通过。后续交付以第 10 节完整门禁为准。

---

## 2. 现状证据与根因

### 2.1 已核实的问题

| 问题 | 当前证据 | 结论 |
|---|---|---|
| 表单与流程分开设计 | `frontend/admin/src/views/workflow/form/design.vue:65-227` 自己加载运行时、表单、保存和发布；`processDefinition/design.vue:25-172` 只承载流程外壳 | 不能直接 iframe 嵌入，需抽取受控编辑器 |
| 条件字段来源硬编码 | `frontend/packages/workflow/src/core/model/variables.ts:7-33` 只有建议变量和按变量名猜数字 | 条件编辑器没有真实字段元数据 |
| 选项只能手输 | `.../mimic/panels/ConditionEditor.vue:54-61,147-170` 只有数字和文本输入 | 缺少选项、布尔、日期、多选、人员/部门等类型化控件 |
| 字段目录被降级 | `.../mimic/MimicDesigner.vue:660-677` 将字段结果映射为 `path/field` 字符串 | 描述符链路断裂 |
| 字段元信息不足 | `frontend/admin/src/views/workflow/form/components/rule-schema.ts:206-213` 与后端 `WorkflowFormRuleValidator.Data.cs:73-109` 只有字段、标题、控件、路径和服务端托管标记 | 无法验证值类型、选项和运算符 |
| 字段目录版本漂移 | `FlowFormQueryHandlers.cs:105-115` 取工作版本；设计器可能已选择某个发布版本 | `/fields` 必须支持精确 `versionId` |
| 运行时只查顶层 | `backend/.../Domain/WorkflowCondition.cs:277-345,802-849` 不支持 `formData.amount`，`JsonElement` 对象/数组被文本化 | 嵌套路径和类型化比较确实缺失 |
| 发布未绑定精确版本 | `WorkflowFormStartService.cs:38-56` 发起时取表单当前发布版本 | 表单升级会改变旧流程定义的新实例行为 |
| 保存参数名实不符 | `DesignerCommands.cs:64-86` 即使 `OnlyNodeSkip=true` 仍删除并重建全部节点/跳转 | 必须移除该 header，统一提交完整设计态 |
| 发布语义校验不足 | `FlowDefinitionRules.cs:202-206,341-377` 校验结构和条件语法，但不校验字段、类型、选项 | 需要服务端语义预检和发布门禁 |
| 条件存储容量不足 | `WorkflowEntityMappings.cs:230-240` 的 `skip_condition` 仅 200 字符 | AST 组会超长，需要显式扩列并限制序列化体积 |

### 2.2 必须纠正的原文误判

1. `query-def` 并非“强制读取未发布工作版本”。当前按 ID 读取定义后把 `IsPublish` 置空，发布态定义也会返回。目标契约改为显式返回 `DefinitionStatus` 与 `CanEdit`。
2. “已发布定义只读”是目标，不是现状。当前保存仅禁止有实例的定义原地修改；基础信息更新甚至不检查发布态。
3. `flow_form_version` 不是整体不可变。草稿可改；发布后不可变，新内容复制为下一草稿。
4. 在线表单选择并非只能手输 ID。有 `FormPathList` 时已有 TreeSelect，空树才降级输入。
5. 字段权限并非全部未接线。`ApprovalNodePanel` 已传字段目录，`NodeKindPanel` 等调用方仍有缺口。
6. 项目没有业务适配器版本注册表。把 map key 改成 `route@adapterVersion` 会形成无法解析、无法校验的半套体系，本期不做。

### 2.3 根因链

1. 表单 Schema 没有统一字段描述符输出。
2. 流程设计器只拿字段名，没有值类型、选项和运算符。
3. `ConditionEditor` 只能渲染文本/数字输入。
4. 可视化条件没有稳定路径，表单数据实际位于 `variables["formData"]`。
5. 后端条件求值只查顶层，并将对象/数组文本化。
6. 发布校验不检查条件字段、运算符、选项和字段权限错键。
7. 定义绑定只记录 `formId`，发起时取当前发布版本。
8. 定义没有设计 revision，发布又没有同编码串行化，多标签页和并发版本发布会互相覆盖。

因此，P0 不是增加一个 Select，而是修复「字段元数据 → 条件编辑 → 条件求值 → 发布校验」整条链路；P1 同时修复发布与保存的一致性。

---

## 3. 目标、非目标与设计原则

### 3.1 目标

1. 管理员在同一工作台完成流程属性、表单设计、节点/分支配置和发布。
2. 条件字段来自真实 Schema 或业务描述符，比较值按类型选择。
3. 新可视化条件使用 `formData.<path>` 或显式系统变量。
4. 流程发布固化精确表单版本；表单后续升级不影响旧流程定义的新实例。
5. 流程与在线表单草稿统一保存，要么一起成功，要么一起回滚。
6. 发布前定位未知字段、非法运算符、非法选项和字段权限错键。
7. P2 在同一契约上提供嵌套条件、字段驱动办理人、Schema 驱动模拟和版本差异。

### 3.2 非目标

- 不重写流程引擎，不改任务令牌、并行/包容汇聚、会签/票签、子流程和超时语义。
- 不恢复 LogicFlow 自由画布，不引入画布坐标真源。
- 不实现任意 JavaScript、任意 URL 远程选项或未登记出网数据源。
- 不实现一个流程绑定多张在线表单。
- 不在 APP 实现在线表单设计器。
- 不新建流程发布表、表单版本表、条件表达式引擎或业务数据端口。
- 不引入业务适配器版本注册表；历史业务实例继续按现有业务路由和业务表渲染。
- 不做历史数据迁移、双写、灰度开关和发布后兼容层。

### 3.3 设计原则

- **共享契约，宿主适配**：描述符、AST、路径和绑定语义放共享层；form-create/antdv-next 设计器留管理端。
- **服务端权威**：前端校验用于即时反馈；保存、发布、发起、办理由服务端复核。
- **不可变发布**：已发布定义、已发布/失效表单版本不可原地修改；草稿可改。
- **显式失败**：未知字段、缺失版本、非法选项不回退到文本输入或最新版本。
- **最小侵入**：扩展 `save-json`、`form_binding`、`flow_form_version`、现有问题模型和测试宿主。
- **单一真源**：定义/节点/跳转、表单版本、实例/任务绑定快照各自承担现有职责，不建立平行发布表。

### 3.4 与现有规格的关系

| 现有文档 | 本文处理 |
|---|---|
| `docs/specs/workflow-designer-ux/spec.md` | 替代“不新增在线表单设计器/后端零改动”；MIMIC、节点、权限、安全约束继续有效 |
| `docs/specs/workflow-p2/spec.md` | 替代“不实现表单设计器”；既有抄送、办理人、自动化、模拟、字段权限、版本对比继续保留并扩展 |
| `docs/workflow-form-feature-completion-plan.md` | 继续作为表单白名单、版本冻结、附件归属、字段权限服务端兜底依据 |
| `docs/workflow-system-completion-plan.md` | 继续作为表头+版本+单据投影、绑定快照、远程选项与业务数据归属依据 |
| `docs/workflow-start-permission-plan.md` | 继续作为发起中心、发起范围和权限依据；本文增加精确版本与 `expectedRevision` |

---

## 4. 目标架构

### 4.1 统一工作台

```text
MimicDesigner
├── 基础设置
│   ├── 名称 / 编码 / 分类 / 监听器
│   └── 表单来源：在线 / 业务 / 无
├── 表单设计
│   ├── 在线：新建或选择 FlowForm + 精确/工作版本 + FormSchemaEditor
│   └── 业务：选择宿主已注册 route + 只读描述符
├── 流程设计
│   ├── 现有 FlowOutline / FlowColumn / 节点属性
│   ├── 条件编辑器消费 WorkflowFieldDescriptor
│   └── 字段权限、规则赋值、办理人消费同一目录
└── 发布设置
    ├── 服务端预检问题
    ├── 定义版本 / 表单版本 / FormContentHash / DesignRevision
    └── 发布确认与只读结果
```

- `processDefinition/design.vue` 继续承担路由、加载、预览、模拟和问题抽屉外壳。
- `MimicDesigner.vue` 持有统一状态与 Tab，不新增流程画布。
- `form/design.vue` 保留表单库独立入口，与工作台共用同一个受控编辑器。
- 原高级设置中的监听器并入基础设置，版本/发布并入发布设置，JSON 下载移入更多菜单。

### 4.2 表单来源与所有权

| 来源 | 数据所有者 | 设计态 | 发布态 | 运行时 |
|---|---|---|---|---|
| 在线表单 | 现有 `FlowForm + FlowFormVersion` | 新建或选择表单；编辑工作草稿 | 发布时绑定精确版本；若为草稿则同事务发布 | 按 `formVersionId` 渲染 |
| 业务表单 | 业务模块业务表；宿主路由组件 | 选择已注册 `route`，展示代码登记的描述符 | 描述符快照写入开始节点 `ext`，定义发布后不可变 | 按现有 `route` 跳转/渲染业务组件 |
| 无表单 | 无 | 不绑定表单 | 开始节点绑定为空 | 仅系统变量可参与条件 |

- 不再区分 `embedded/template` 持久化模式。工作台“新建表单”创建的仍是普通 `FlowForm`，表单库可正常管理。
- 业务描述符是设计声明，不是业务数据真源，也不授予任何权限；服务端只验证其结构和条件可满足性。
- 业务数据继续由业务模块维护，不新增 `IBusinessFormDataPort`。

### 4.3 保存、发布与发起数据流

```text
设计态本地状态（流程 + 在线 Schema/业务描述符 + 精确绑定）
  │ 显式保存
  ▼
POST /workflow/designer/save-json
  ├─ 校验完整流程结构、条件语法、表单 Schema/描述符
  ├─ 同一事务锁定定义并校验 expectedRevision
  ├─ 校验 expectedFormContentHash，必要时复制发布版本为新草稿
  ├─ 原子写定义、节点、跳转、开始节点描述符与在线表单草稿
  └─ revision + 1，返回精确绑定、表单版本和 formContentHash
  │ 发布
  ▼
PUT /workflow/definition/publish/{id}
  ├─ 同一事务按 flowCode 锁定版本族并重新读取
  ├─ 校验 expectedRevision、草稿态、结构、办理人、超时和条件语义
  ├─ 在线草稿同事务发布；发布/失效精确版本可直接绑定
  ├─ 失效/下线同编码旧发布版本，写回精确 formVersionId
  └─ revision + 1，已发布定义只读
  │ 发起
  ▼
startable / form/start / task/startWorkFlow
  ├─ 返回 definitionId + designRevision + 精确 formBinding
  ├─ 请求携带 expectedRevision
  ├─ 同一事务锁定 ACTIVE 定义行并校验 revision/发布态/激活态
  └─ 按精确绑定创建实例/任务快照，不回退 CurrentVersionId
```

### 4.4 条件语义边界

- 简单比较、平层组、嵌套组统一使用 v1 AST。
- `spel@@`、`snel@@`、`default@@` 和无前缀布尔表达式保留为高级模式。
- 表单字段统一 `formData.<path>`；系统变量使用现有顶层名。
- 可选字段缺失时普通比较不命中；`between` 等区间比较要求两端存在。
- 类型损坏抛中文领域错误，不静默转换或命中错误分支。
- 子表单行字段、附件、富文本、签名、单号默认 `conditionable=false`；本期不提供跨行 `any/all` 字段集合条件。

---

## 5. 数据结构与契约改造

### 5.1 统一字段描述符

```ts
type WorkflowValueType =
  | 'string' | 'number' | 'boolean' | 'date' | 'datetime'
  | 'user' | 'dept' | 'array' | 'object';

type WorkflowValueShape =
  | 'scalar' | 'singleSelect' | 'multiSelect' | 'range' | 'object';

type WorkflowConditionOperator =
  | 'eq' | 'ne' | 'gt' | 'ge' | 'lt' | 'le'
  | 'like' | 'notLike' | 'in' | 'notIn'
  | 'between' | 'notBetween';

interface WorkflowFieldDescriptor {
  field: string;
  path: string;
  title: string;
  controlType: string;
  valueType: WorkflowValueType;
  valueShape: WorkflowValueShape;
  multiple?: boolean;
  options?: Array<{ label: string; value: string | number | boolean; disabled?: boolean }>;
  optionSource?:
    | { kind: 'static' }
    | { kind: 'dict'; dictType: string }
    | { kind: 'remote'; sourceKey: string };
  allowedOperators: WorkflowConditionOperator[];
  conditionable: boolean;
  permissionable: boolean;
  serverOwned: boolean;
  unsupportedReason?: string;
}
```

约束：

- 不在每个字段重复 `schemaVersion`；共享类型以常量 `WorkflowFieldDescriptorVersion = 1` 管理，未发布项目可直接升级契约。
- `path` 是表单内路径；表单条件引用统一加 `formData.`，系统变量使用顶层显式名称。
- `controlType` 使用真实 `rule.type`，不是设计器菜单名。
- `options` 仅承载静态选项；字典和远程只存来源，不复制动态选项。
- 静态选项非空且类型同质时，`valueType` 按真实 JSON 标量类型派生；混合字符串、数字、布尔的类型直接拒绝，不做文本强转。
- `allowedOperators` 由控件值语义与具体 rule 派生，前端不再猜类型。
- 布尔仅 `eq/ne`；多选和人员/部门多值使用 `in/notIn`；日期区间使用 `between/notBetween`；对象不可条件。
- 后端字段端点直接返回 `WorkflowFieldDescriptor`，原 `FlowFormFieldVo` 退场；`WorkflowFormRuleValidator` 的字段遍历是唯一在线 Schema 提取入口。

### 5.2 条件 AST 与存储信封

`skipCondition` 继续是字符串：

```text
condition-v1@@<紧凑 JSON>
```

单条件：

```json
{
  "op": "compare",
  "field": "formData.leaveType",
  "operator": "eq",
  "value": "annual"
}
```

条件组：

```json
{
  "op": "all",
  "children": [
    { "op": "compare", "field": "formData.amount", "operator": "gt", "value": 1000 },
    { "op": "compare", "field": "formData.urgent", "operator": "eq", "value": true }
  ]
}
```

规则：

- `op` 支持 `compare | all | any`；P1 UI 生成一层，P2 开放嵌套。
- `field` 只允许 `formData.*` 或 `businessId`、`initiator`、`initiatorDeptId` 三个显式系统变量；系统变量按真实字符串/整数语义校验。
- 最大深度 5、总节点 100、每组 20 个子项、序列化后不超过 3800 字符。
- `value` 只允许字符串、有限数字、布尔或由这些标量组成的数组（不含 `null`）；`between/notBetween` 必须恰好两个值。
- 空字符串仍表示默认分支/else。
- `skip_condition` 映射从 200 扩到 4000，给 envelope 和紧凑 JSON 留空间。
- AST 只承担可视化条件；不替换现有 SpEL/SNEL、公式、联动和模板求值器。
- 求值原语位于 Domain；描述符、字典和远程策略位于 Application，Domain 不反向依赖 Application。

### 5.3 精确表单绑定

```ts
interface WorkflowFormBinding {
  kind: 'NONE' | 'ONLINE' | 'BUSINESS';
  formId?: string;
  formVersionId?: string;
  route?: string;
}
```

- 草稿在线绑定可指向草稿版本；已发布定义必须指向精确版本。
- `NONE` 存储为 null；`ONLINE` 必须同时有 `formId/formVersionId`；`BUSINESS` 只使用 `route`。
- `DefJson/NodeJson/FlowDefinitionBo` 移除 `formCustom/formPath` 设计入参，统一使用结构化 `formBinding`；不保留双写或旧文本回落。运行时列表/详情可从绑定投影兼容展示文本，但不得作为写入口。
- 实例、任务、历史任务继续保存 `form_binding` JSON 快照，不新增实例发布表。
- `EnsureMatchesInstance` 对在线绑定同时比较 `formId/formVersionId`，对业务绑定比较 `route`。
- 解析顺序保持「任务/历史快照 → 节点 → 未绑定」；显式非法快照不回落。
- 运行时允许精确版本为已发布或已失效，拒绝草稿；失效版本仍可服务旧定义，不要求等于 `CurrentVersionId`。

业务描述符快照保存在开始节点 `ext.BusinessFormDescriptor`：

```json
{
  "schemaVersion": 1,
  "engine": "business-descriptor",
  "route": "/workflow/leave",
  "fields": [{ "field": "leaveDays", "path": "leaveDays", "title": "请假天数", "controlType": "inputNumber", "valueType": "number", "valueShape": "scalar", "allowedOperators": ["eq", "ne", "gt", "ge", "lt", "le"], "conditionable": true, "permissionable": false, "serverOwned": false }]
}
```

- 描述符由管理端宿主注册表提供，服务端验证结构、路径、运算符与条件引用。
- 不进入 `flow_form_version`，不参与在线表单渲染，不随业务发布周期复制。
- 定义发布后节点 `ext` 不可变，天然形成设计快照。

### 5.4 定义 revision 与表单内容令牌

`FlowDefinition` 新增 `long DesignRevision`，映射 `flow_definition.design_revision`，默认 0。

- 新建、复制定义从 0 开始。
- 成功保存、基础信息更新、发布、取消发布、同编码旧版本状态变化均加 1。
- 所有设计写入口校验 `expectedRevision`；过期返回并发冲突，不覆盖。
- `query-def`、定义详情、`startable` 和写响应返回字符串化 revision。
- 人工发起请求携带 `expectedRevision`；服务端在实例创建事务内锁定定义行并复核。
- 自动发起不传期望值，但仍锁定并校验发布态、激活态和精确绑定。
- 不新增 `ReleaseHash`。定义 ID、不可变发布内容和单调 revision 已足够识别发布代次。

在线表单额外返回 `formContentHash = sha256:<hex>`：

- 对精确版本 `form_content` 的原始 UTF-8 字节计算，不持久化、不参与发布身份。
- 仅作为草稿并发期望值，防止表单库另一标签页修改后被流程发布覆盖。
- 已发布/失效版本内容不可变，Hash 用于诊断与一致性展示。

### 5.5 统一设计保存契约

```ts
interface DesignerSaveBo {
  expectedRevision: string;
  definition: DefJson;
  form: {
    mode: 'online' | 'business' | 'none';
    formId?: string;
    formVersionId?: string;
    schema?: FormRuleSchema;
    route?: string;
    descriptor?: BusinessFormDescriptorSchema;
    expectedFormContentHash?: string;
    formCode?: string;
    formName?: string;
    categoryId?: string;
  };
}

interface DesignerSaveVo {
  definitionId: string;
  revision: string;
  formBinding: WorkflowFormBinding | null;
  formVersionId?: string;
  formContentHash?: string;
  savedAt: string;
}
```

- 新在线表单在首次保存时创建普通 `FlowForm` 和草稿版本。
- 编辑已发布版本时先复制为新草稿；未修改则保留精确版本。
- 引用已有在线表单不创建额外流程 owned 记录。
- 业务模式只保存 route 与开始节点描述符快照。
- 无表单模式清空开始节点绑定。
- 定义、节点、跳转、描述符与在线表单草稿在同一 `ITransactionalCommand` 中提交。

---

## 6. 接口改造

| 接口 | 目标契约 |
|---|---|
| `GET /workflow/designer/query-def[/{id}]` | 返回工作设计、`DefinitionStatus`、`CanEdit`、`DesignRevision`、精确/草稿 `FormBinding` 与 `FormDesign`；不再用清空 `IsPublish` 表达可编辑 |
| `GET /workflow/definition/{id}` | 预览返回精确绑定、表单版本和 revision，不返回最新表单版本 |
| `PUT /workflow/definition` | 增加 `expectedRevision`；仅未发布定义可改；不再通过该旁路写表单绑定 |
| `POST /workflow/designer/save-json` | 请求改为 `DesignerSaveBo`，响应 `DesignerSaveVo`；移除 `onlyNodeSkip` header |
| `PUT /workflow/definition/publish/{id}` | 增加 `PublishFlowDefinitionBo.expectedRevision/expectedFormContentHash`；同事务发布在线草稿、校验条件并固化精确版本 |
| `PUT /workflow/definition/unPublish/{id}` | 增加 `expectedRevision`；仅无实例的当前发布版本可取消，revision + 1 |
| `POST /workflow/designer/validate` | 新增只读预检，接收 `DesignerSaveBo`，返回现有结构 `FlowIssue[]` |
| `GET /workflow/form/{id}/fields` | 增加可选 `versionId`；返回 `WorkflowFieldDescriptor[]`，绑定精确版本时不再读工作草稿 |
| `GET /workflow/form/{id}/version/{versionId}` | 新增精确版本内容端点，返回 Schema、元数据、描述符和 `formContentHash` |
| `GET /workflow/form/startable/{definitionId}` | 返回精确 `formBinding/formVersionId/designRevision` |
| `POST /workflow/form/start` | 增加必填 `expectedRevision`；按精确绑定发起 |
| `POST /workflow/task/startWorkFlow` | 增加必填 `expectedRevision`；仍只走业务表单分流 |
| `GET /workflow/form/options`、`/options/{sourceKey}` | 保持不变，复用受控远程选项 |
| `POST /workflow/definition/{id}/simulate` | P2 接收真实 `formData`，按精确 Schema 校验并复用条件/办理人解析，只读不写库 |

权限与横切：

- 保存端点保留 `workflow:definition:edit`；实际修改在线 Schema 时服务端额外要求 `workflow:form:edit`。
- 发布端点保留 `workflow:definition:publish`；同事务发布在线草稿时额外要求 `workflow:form:publish`。
- 字段/精确版本查询允许 `workflow:form:query` 或 `workflow:definition:query`，不新增权限码。
- 保存/发布/取消发布继续使用现有 `[RepeatSubmit]`，不新增自定义幂等头。
- 新增/变更端点同步 OpenAPI 分组、操作日志、权限目录与 ContractTests 基线。

---

## 7. 前端模块与文件改造

### 7.1 共享工作流核心

| 文件 | 改动 |
|---|---|
| `packages/workflow/src/core/form-field-descriptor.ts` | 新增描述符、值类型、运算符矩阵和控件语义映射 |
| `packages/workflow/src/core/condition-ast.ts` | 新增 v1 AST 编解码、校验、摘要、递归遍历与限制 |
| `packages/workflow/src/core/condition-path.ts` | 新增 `formData.*` 路径规范化、片段校验和数组下标工具 |
| `packages/workflow/src/core/form-binding.ts` | 新增精确绑定类型与解析 |
| `packages/workflow/src/core/model/condition.ts` | 接入 AST envelope，保留表达式模式 |
| `packages/workflow/src/core/model/variables.ts` | 删除按变量名猜类型；只维护显式系统变量 |
| `packages/workflow/src/core/model/types.ts` | 增加结构化绑定、表单设计载荷、revision/状态 |
| `packages/workflow/src/core/model/parse.ts`、`serialize.ts` | 读写精确绑定和 AST，保证往返稳定 |
| `packages/workflow/src/core/model/validate.ts` | 消费描述符校验字段、运算符、选项、字段权限和条件组 |
| `packages/workflow/src/core/model/version-diff.ts` | P2 增加 Schema、精确版本、描述符和条件差异 |
| `packages/workflow/src/core/index.ts` | 导出新契约，不导出 form-create 实现 |

### 7.2 管理端表单编辑器

| 文件 | 改动 |
|---|---|
| `form/components/WorkflowFormDesigner.vue` | 从 `design.vue` 抽取受控编辑器，包含运行时加载、控件注册、AI、主题和异步回填 |
| `form/composables/use-form-schema-editor.ts` | 管理实例就绪、Schema 回填、归一化、校验和暴露方法 |
| `form/design.vue` | 改为表单库薄壳，使用同一受控编辑器 |
| `form/components/rule-schema.ts` | `extractFormFields` 升级为描述符提取，复用现有配置归一化 |
| `form/components/designer-controls.ts` | 保留为管理端适配层，不进入共享包 |
| `mimic/components/FormDesignTab.vue` | 新增表单 Tab，按在线/业务/无表单分发 |
| `mimic/components/ReleasePanel.vue` | 新增发布 Tab，展示版本、revision、Hash、预检问题 |

受控编辑器最小契约：

```ts
props: { modelValue: FormRuleSchema; readonly?: boolean; disabled?: boolean }
emits: { 'update:modelValue': [FormRuleSchema]; validation: [string[]] }
expose: { getSchema(): FormRuleSchema; applySchema(schema): void; validate(): string[] }
```

必须保留当前异步挂载竞态处理：实例未就绪不得丢失第一次 `setRule`；Tab 切换使用 `v-show` 或父层 Schema 真源，避免卸载丢失。

### 7.3 流程工作台

| 文件 | 改动 |
|---|---|
| `mimic/MimicDesigner.vue` | 四 Tab、统一描述符、统一保存、组合本地草稿 |
| `mimic/components/DesignerHeader.vue` | Tab 与组合 dirty/只读状态 |
| `mimic/panels/FlowPropertiesPanel.vue` | 在线/业务/无表单；在线新建或选择，不手输 ID |
| `mimic/composables/use-flow-editor.ts` | 上下文增加 `fieldDescriptors/formBinding/formDesign` |
| `mimic/composables/use-flow-draft.ts` | 草稿改为流程+表单+绑定+revision envelope |
| `mimic/panels/ConditionEditor.vue` | 按描述符渲染类型化控件；选项字段禁止手输 |
| `mimic/panels/BranchPanel.vue` | 向条件编辑器传目录；规则赋值目标改为字段选择 |
| `mimic/panels/ApprovalNodePanel.vue`、`NodeKindPanel.vue` | 所有字段权限调用方统一使用描述符 |
| `mimic/components/SimulateDrawer.vue` | P2 支持真实 Schema 数据与条件命中详情 |
| `mimic/components/VersionDiffDrawer.vue` | P2 展示表单 Schema、版本、描述符和条件差异 |
| `views/workflow/register.ts` | 增加业务 route→描述符登记；组件映射仍保持 route |

状态规则：

- 流程与表单可保留各自撤销栈，但统一计算 dirty、保存、冲突处理和本地草稿清理。
- 已发布/失效定义所有 Tab 只读；服务端同时拒绝写入口。
- 远程选项继续复用 `remote-select.vue` 的 Promise 缓存与请求序号防竞态，不另建 HTTP 实例。
- 业务端和 APP 不引入适配器版本；业务路由投影保持现有契约。

### 7.4 API 封装

| 文件 | 改动 |
|---|---|
| `admin/src/api/workflow/designer/index.ts`、`model.d.ts` | `DesignerSaveBo/Vo`、预检、无 id 查询、移除 `onlyNodeSkip` |
| `admin/src/api/workflow/definition/index.ts` | 更新/发布/取消发布增加 `expectedRevision` |
| `admin/src/api/workflow/form/index.ts`、`model.d.ts` | 精确版本、字段描述符、`formContentHash` |
| `admin/src/api/workflow/task/index.ts` | 业务发起增加 `expectedRevision` |
| `home/src/api/workflow/index.ts` | 业务发起增加 `expectedRevision` 并更新测试 |
| `packages/workflow/src/core/workflow-projection.ts` | 透传精确在线版本；业务 route 保持不变 |

---

## 8. 后端模块与文件改造

### 8.1 Domain

| 文件 | 改动 |
|---|---|
| `Domain/WorkflowFormBinding.cs` | 增加 `FormVersionId`，更新存储、解析和实例一致性断言 |
| `Domain/FlowDefinition.cs` | 增加 `DesignRevision` 和草稿/发布不变量 |
| `Domain/Conditions/WorkflowConditionPath.cs` | 新增顶层变量、`formData.*`、对象成员和数组下标解析 |
| `Domain/Conditions/WorkflowConditionValue.cs` | 新增数字/布尔/日期/字符串/集合类型化归一与比较 |
| `Domain/Conditions/WorkflowConditionAst.cs` | 新增 v1 AST 解析、递归求值和限制 |
| `Domain/WorkflowCondition.cs` | 仅增加 AST 分发并复用路径原语；不得继续堆叠逻辑 |
| `Domain/WorkflowAssigneeStorage.cs` | P2 增加 `formUser:`/`formDept:` 办理人类型 |

### 8.2 Application

| 文件 | 改动 |
|---|---|
| `Application/Forms/WorkflowFormRuleValidator.Data.cs` | 字段遍历升级为描述符构建 |
| `Application/Forms/WorkflowFormFieldDescriptorBuilder.cs` | 唯一在线描述符构建入口 |
| `Application/Forms/WorkflowBusinessFormDescriptorValidator.cs` | 校验业务描述符结构、路径、重复字段和运算符 |
| `Application/Conditions/WorkflowConditionValidator.cs` | 基于描述符校验字段、类型、运算符、静态/字典选项和远程登记 |
| `Application/Definitions/DesignerCommands.cs` | 统一保存、CAS、表单草稿复制/写入与事务编排 |
| `Application/Definitions/WorkflowDesignerValidationService.cs` | 保存/预检/发布共用的语义校验，避免重复实现 |
| `Application/Definitions/FlowDefinitionCommands.cs` | 更新/发布/取消发布 revision、发布不可变和同编码串行化 |
| `Application/Definitions/WorkflowDefinitionStartGuard.cs` | 人工/自动发起共用的定义行锁与 revision 校验 |
| `Application/Forms/WorkflowFormStartService.cs` | 从精确绑定读取版本，允许已发布/失效版本，拒绝草稿 |
| `Application/Runtime/WorkflowAssigneeService.cs` | P2 表单人员/部门字段解析与多值展开 |
| `Dtos/FlowFormDtos.cs` | 描述符、精确版本详情、发起 revision |
| `Dtos/FlowDefinitionDtos.cs` | 定义状态、revision、发布/取消发布请求 |
| `Dtos/WarmFlowDesignerDtos.cs` | 统一保存、预检、FormDesign 载荷 |
| `Dtos/FlowEngineDtos.cs` | 在线/业务发起增加 `expectedRevision` |
| `Application/Ports/IFlowDefinitionRepository.cs` | 设计 CAS、定义行锁、flowCode 版本族锁 |

实现约束：

- Handler 只依赖端口，不直接注入 `WorkflowEngine`；表单侧继续经 `IWorkflowInstanceFacade`。
- 写命令标记 `ITransactionalCommand`。
- 定义 CAS 与行锁必须在实例创建/发布事务内完成，不能用事务外“先查后写”。
- 同 `flowCode` 发布先锁全部版本行，再重新读取并失效旧发布，避免两个版本同时发布。
- 单文件不超过 600 行；`WorkflowCondition.cs` 不得增长，新增逻辑放 Domain 协作者。
- 模块只依赖 SharedKernel、Api.Contracts、Infrastructure.Abstractions。

### 8.3 Persistence / ReadModels / Controllers

| 文件 | 改动 |
|---|---|
| `Persistence/WorkflowEntityMappings.cs` | 映射 `design_revision`，`skip_condition` 扩到 4000；超长时拆独立映射贡献者 |
| `Persistence/FlowDefinitionRepository.cs` | revision CAS、定义行锁、flowCode 版本族锁、发布状态 revision 递增 |
| `Persistence/FlowFormRepository.cs` | 复用精确版本与 CAS；仅在统一保存/发布编排中调用 |
| `ReadModels/GetDesignerDefinitionQueryHandler.cs` | 返回真实状态、CanEdit、revision、FormDesign |
| `ReadModels/FlowFormQueryHandlers.cs` | 描述符、精确版本内容、startable revision |
| `Controllers/FlowDefinitionController.cs` | 更新/发布/取消发布/预检契约 |
| `Controllers/FlowDesignerController.cs` | `query-def/save-json/validate` |
| `Controllers/FlowFormController.cs` | 精确版本与字段查询 |

不新增平行控制器、发布表或业务描述符版本表。

---

## 9. 阶段任务拆分

### 9.1 P0：字段与条件正确性

| 编号 | 任务 | 依赖 | 验收 |
|---|---|---|---|
| P0-01 | 字段描述符契约、前后端提取器与共同 fixture | 无 | 同一 Schema 前后端描述符一致，包含类型、选项来源、运算符 |
| P0-02 | 条件编辑器接入描述符，修复所有字段权限调用方 | P0-01 | 静态/字典/远程选项可选择；布尔、日期、多选、人员/部门使用类型控件 |
| P0-03 | v1 AST 与 `condition.ts`/存储模型往返 | P0-01 | 新可视化条件生成 `condition-v1@@`，表达式模式不回归 |
| P0-04 | `formData.*` 路径、数组下标、类型化比较与模板路径复用 | P0-03 | 嵌套对象、数字/布尔/日期/集合比较通过，不文本化对象 |
| P0-05 | 发布预检与字段/条件语义校验 | P0-01～P0-04 | 未知字段、非法运算符、静态/字典非法选项阻断；远程不出网 |
| P0-06 | P0 回归与契约基线 | P0-01～P0-05 | 条件、公式、监听器、票签、字段权限和契约门禁通过 |

### 9.2 P1：统一工作台与精确版本发布

| 编号 | 任务 | 依赖 | 验收 |
|---|---|---|---|
| P1-01 | 抽取受控 `WorkflowFormDesigner` | P0-01 | 表单库与工作台共用；异步回填、AI、主题、公式不回归 |
| P1-02 | 四 Tab 工作台与组合草稿 | P1-01 | 一个页面完成基础、表单、流程、发布；已发布只读 |
| P1-03 | 在线/业务/无表单与结构化绑定 | P1-02 | 在线新建/选择、业务 route、无表单可配置；描述符快照保存 |
| P1-04 | 原子保存、定义 CAS 与表单 Hash | P1-03 | 流程/表单同时成功或回滚；过期 revision/Hash 不覆盖 |
| P1-05 | 精确版本、发布不可变、版本族锁与发起 revision | P1-04 | FV2 发布后 V1 仍用 FV1；旧页面发起被拒绝；并发发布只保留一个发布版本 |
| P1-06 | 平层且/或条件组 | P0-03、P0-04 | 支持一层 `all/any`、默认分支最后；嵌套留 P2 |
| P1-07 | 发布预检与问题定位 | P0-05、P1-05、P1-06 | 页面显示结构化问题并定位节点/字段，服务端最终阻断 |
| P1-08 | P1 回归与浏览器验收 | P1-01～P1-07 | 后端套件、前端门禁、golden path 与负向场景通过 |

### 9.3 P2：高级条件与表单驱动能力

| 编号 | 任务 | 依赖 | 验收 |
|---|---|---|---|
| P2-01 | 嵌套且/或条件组与分支优先级 | P1-07 | 最大 5 层、节点/体积限制、默认分支最后 |
| P2-02 | 表单人员/部门字段驱动办理人 | P1-05 | 发布校验字段类型；运行时多值展开；部门按现有目录端口解析 |
| P2-03 | Schema 驱动模拟运行 | P1-05、P2-01 | 使用真实 Schema 校验示例数据，复用条件/办理人，只读不写库 |
| P2-04 | 表单与条件版本差异 | P1-05 | 定位字段、选项、Schema、绑定和条件变化，只读不合并 |
| P2-05 | 业务描述符与路由诊断 | P1-03 | 缺失 route、重复字段、描述符与注册表不一致明确提示；不引入适配器版本 |
| P2-06 | P2 安全与回归 | P2-01～P2-05 | 深度/节点数、非法字段、跨版本、办理人和只读模拟负向用例通过 |

---

## 10. 测试方案与验收标准

### 10.1 前端测试

| 测试 | 覆盖点 |
|---|---|
| `packages/workflow/.../form-field-descriptor.test.ts` | 控件值语义、静态/字典/远程、子表单、单号、不可条件字段 |
| `packages/workflow/.../condition-ast.test.ts` | 编解码、平层/嵌套、深度/节点/体积限制、非法值 |
| `packages/workflow/.../model/condition.test.ts` | 表达式回归、AST 往返 |
| `packages/workflow/.../model/parse.test.ts`、`serialize.test.ts` | 精确绑定、FormDesign、revision、AST 往返 |
| `packages/workflow/.../model/validate.test.ts` | 字段、运算符、选项、字段权限、条件组 |
| `admin/.../panels/__tests__/condition-editor.test.ts` | 选项禁止手输、类型控件、异步远程选项防竞态 |
| `admin/.../form/components/__tests__/rule-schema.test.ts` | 描述符提取与 Schema 归一化 |
| `admin/.../form/components/__tests__/workflow-form-designer.test.ts` | 异步实例就绪、回填、只读、校验 |
| `admin/.../composables/__tests__/use-flow-draft.test.ts` | 组合草稿、恢复/丢弃、dirty、revision 冲突 |
| `admin/.../processDefinition/__tests__/design-workbench.test.ts` | 四 Tab、在线/业务/无表单、统一保存、发布只读 |
| `admin/.../__tests__/business-form-register.test.ts` | route 与描述符一致、重复/缺失诊断 |
| `home/src/api/workflow/index.test.ts` | 业务发起携带 `expectedRevision`，过期发布被拒绝 |
| `packages/workflow/.../model/version-diff.test.ts` | Schema、版本、描述符、条件与绑定差异 |

### 10.2 后端测试

| 测试 | 覆盖点 |
|---|---|
| `WorkflowConditionTests.cs` | `formData.*`、嵌套对象、数组下标、缺失、类型错误、日期/布尔/集合、模板路径 |
| `WorkflowConditionAstTests.cs` | v1 AST、all/any、显式系统变量、嵌套/节点/体积限制、非法路径和值 |
| `LegacyWorkflowConditionRegressionTests.cs` | `#variable`、数字字符串排序、严格字符串日期、布尔等值与表达式下标不回归 |
| `WorkflowFormFieldDescriptorBuilderTests.cs` | 后端描述符与共同 fixture 一致、静态标量类型、不可条件字段 |
| `WorkflowFormRuleValidatorTests.cs`、`FormControlManifestTests.cs` | 描述符结构、选项来源、Schema 归一化 |
| `WorkflowFormBindingTests.cs` | 精确版本、草稿/发布/失效、实例/任务/历史快照一致、非法快照不回落 |
| `WorkflowReleaseValidationTests.cs` | 未知字段、非法运算符、静态/字典选项、远程登记、字段权限错键 |
| `WorkflowDesignerSaveTests.cs` | 原子保存、回滚、新表单/草稿复制、revision/Hash 冲突、权限 |
| `WorkflowDefinitionConcurrencyTests.cs` | 已发布不可变、同编码并发发布、取消发布 CAS、发起 TOCTOU |
| `FlowFormRepositorySqliteTests.cs` | 精确版本内容、草稿/发布 CAS、失效版本读取 |
| `FlowEngineSqliteTests.FormData.cs` | FV1/FV2 场景、旧实例/任务/历史、旧页面发起冲突 |
| `WorkflowBusinessFormDescriptorTests.cs` | 结构、route、重复字段、条件引用、无业务数据写入 |
| `WorkflowAssigneeOrgTests.cs` | P2 表单人员/部门、多值、非法类型 |
| `WorkflowSimulationTests.cs` | P2 真实表单数据、Schema 校验、条件/办理人、只读保证 |
| `WorkflowStructureArchitectureTests.cs` | 文件行数、模块依赖、表单侧零引擎注入 |

必须增加的端到端后端场景：

1. 发布流程 V1 绑定表单 FV1。
2. 表单发布 FV2，FV1 转失效。
3. V1 新实例仍使用 FV1；新流程 V2 显式选择 FV2 后才使用 FV2。
4. 旧实例、旧任务、历史任务继续按 FV1 渲染。
5. 页面加载后发布 V3，旧页面携带旧 revision 发起被拒绝。
6. 保存时表单成功、流程失败，数据库无部分写入。
7. 两个标签页同时保存，后到方冲突且不覆盖。
8. 同 `flowCode` 两个版本并发发布，最终只有一个发布版本。
9. 发布与发起并发，行锁保证实例不会在定义失效后创建。
10. 无 `workflow:form:edit/publish` 权限的用户不能借统一入口修改或发布表单。

### 10.3 契约、架构与安全门禁

- OpenAPI schema diff、黄金报文、权限目录通过。
- `design_revision` 映射与 `skip_condition` 容量通过实体映射校验。
- 条件/字段 fixture 由前后端共同读取，防止描述符漂移。
- 共享包边界检查通过，禁止 `import.meta.env`、`@/` 和 APP 依赖 PC 设计器。
- 远程选项发布时不出网；非法 `sourceKey`、任意 URL、超深 AST、超体积 JSON 全部拒绝。
- 已发布定义的所有写入口拒绝原地修改，不仅保护 `save-json`。

### 10.4 浏览器验收脚本

1. 新建流程 → 在线表单 → 拖入下拉字段并配置选项。
2. 条件分支选择该字段 → 比较值从选项选择，不能手输。
3. 保存 → 刷新 → Schema、选项、条件、版本完整回显。
4. 发布 → 所有 Tab 只读 → 显示精确表单版本、Hash 与 revision。
5. 发起流程 → 不同选项命中不同分支。
6. 表单库发布 FV2 → 旧流程 V1 新实例仍用 FV1。
7. 选择已有在线表单的旧精确版本 → 发布流程 → 模板升级不改变绑定。
8. 业务表单 → 显示登记描述符 → 条件可选 → 缺失 route 明确报错。
9. 制造未知字段、非法运算符、非法选项 → 发布被阻断并定位。
10. 两个标签页同时编辑 → 后保存方收到冲突，不覆盖。
11. 并发发布/发起 → 不产生失效定义的新实例。
12. P2 嵌套条件、表单人员/部门审批人、真实 Schema 模拟与版本差异逐项验收。

### 10.5 验收命令

后端在 `backend/` 执行：

```powershell
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
./tools/gate.ps1
```

前端在 `frontend/` 执行：

```powershell
pnpm --dir packages/workflow typecheck
pnpm --dir packages/workflow test:unit
pnpm --dir admin typecheck
pnpm --dir home typecheck
pnpm --dir app typecheck
pnpm --dir home test:unit
pnpm --dir app test:unit
pnpm --dir admin exec vitest run src/views/workflow/form/components/__tests__/rule-schema.test.ts src/views/workflow/components/designer/mimic/panels/__tests__/condition-editor.test.ts
pnpm check:boundaries
pnpm lint
pnpm test:unit
pnpm build:admin
pnpm build:biz
```

说明：

- 全量 `typecheck/lint` 若被既有欠账阻断，记录失败文件并执行改动包定向门禁；不得顺手修改无关文件。
- 共享核心变更需检查 `home` 与 APP 消费方类型。
- 契约基线只按 `tools/contract-gate.ps1 -UpdateBaseline` 流程审查后更新。
- 本机没有 MySQL/Redis 时，SQLite 模块测试验证数据与事务，真实登录态浏览器/HTTP 验收必须明确标记未执行，不得宣称通过。

### 10.6 量化验收

| 指标 | 标准 |
|---|---|
| 选项条件 | 静态/字典/已登记远程选项字段 100% 使用选择控件 |
| 手输比较值 | 选项字段为 0；普通文本字段才允许文本输入 |
| 字段路径 | 新可视化表单条件 100% 使用 `formData.<path>` |
| 发布阻断 | 未知字段、非法运算符、静态/字典非法选项负向用例 100% 阻断 |
| 版本精确性 | 表单升级后旧流程发布仍使用旧 `formVersionId` 的用例 100% 通过 |
| 保存原子性 | 任意后半段失败均无流程/表单部分写入 |
| 并发安全 | 过期 revision/Hash 100% 冲突；同编码并发发布只保留一个发布版本 |
| 已发布不可变 | API 直改已发布定义/表单版本 100% 拒绝 |
| AST 限制 | 深度 >5、节点 >100、组 >20、JSON >3800 字符 100% 拒绝 |
| 依赖边界 | 不新增前端依赖、不引入 LogicFlow、不新增业务数据端口 |

---

## 11. 风险与缓解

| 风险 | 缓解 |
|---|---|
| form-create 多实例或异步回填丢失 | 受控单例组件、保留实例 watch/nextTick、Tab 不卸载、父层持有 Schema |
| 前后端描述符漂移 | 共同 fixture、同一控件清单语义、契约测试 |
| AST 解析漂移 | 版本化 envelope、共同样例、表达式模式独立回归 |
| `formData.*` 影响公式/监听器/票签 | Domain 共享路径原语、完整工作流回归；数组/对象按类型比较，文本模板仍用独立文本化 |
| 远程选项动态变化 | 发布只校验登记与值形状；运行时按现有受控数据源校验 |
| 表单草稿被另一页面修改 | `formContentHash` 期望值 + 仓储 CAS，冲突不覆盖 |
| 同编码版本并发发布 | 事务内 flowCode 版本族行锁，锁后重读，再失效旧版本 |
| 发布与发起竞态 | 发起事务内锁定 ACTIVE 定义行并校验 revision，锁持有到实例提交 |
| 旧精确版本被表单升级失效 | 精确版本允许 Published/Expired，拒绝 Draft，不要求 CurrentVersionId |
| 业务描述符被当成权限或数据真源 | 明确为设计声明；服务端结构校验，业务权限与数据仍由业务模块负责 |
| 旧 Spec 冲突 | 在旧 Spec 增加替代说明；本文作为融合范围唯一口径 |

---

## 12. 交付与回滚边界

- 项目尚未发布，按阶段提交代码即可；不做运行时开关、双写或迁移脚本。
- P0 可独立回滚条件/编辑器改动；P1 在开发/测试库通过 CodeFirst 重建移除 `design_revision` 和扩展绑定语义。
- 任何回滚都不得恢复“发起时读取当前最新表单版本”。
- 不在本文之外新建规划文档；测试结果与未执行环境直接回填本文。

---

## 13. 实施完成清单

- [x] 字段描述符前后端一致，并有共同 fixture。
- [x] 选项条件可选，禁止选项字段手输。
- [x] `formData.*` 路径与类型化求值通过正反向测试。
- [x] 发布校验覆盖字段、运算符、选项与字段权限。
- [x] `WorkflowFormDesigner` 被表单库和流程工作台共用。
- [x] 工作台具备基础、表单、流程、发布四个 Tab。
- [x] `save-json` 原子保存流程与在线表单，并支持 revision/Hash CAS。
- [x] `WorkflowFormBinding` 固化精确在线表单版本。
- [x] `FlowDefinition.DesignRevision` 在发布/发起链路生效。
- [x] 已发布定义与已发布/失效表单版本服务端不可变。
- [x] 在线表单升级不改变旧流程发布的精确绑定。
- [x] 业务表单保持 route 模型，描述符快照与路由诊断闭环。
- [x] P2 嵌套条件、字段办理人、真实模拟与版本差异完成。
- [x] 后端规定测试、前端包门禁、契约与边界检查通过。
- [x] 浏览器发布、发起、办理 golden path 通过；浏览器负向场景未执行，限制见下节。
- [x] 旧规格替代关系已回填。

浏览器 golden path 已在 AppHost 本地依赖模式（SQLite + 本机 Redis）完成真实登录态验收：安装演示数据、管理端发布 `demo_leave`、业务端发起请假、管理员办理通过、申请人查看「已完成」。验收中发现并修复 4 个真实缺陷（演示种子缺少业务表单描述符、业务端客户端访问路径缺失 `startContext`、业务端超管 `*:*:*` 未生效、工作流详情 `Descriptions` 使用 `children` 导致值空白），详见 13.2；浏览器负向场景与多数据库/集群形态仍未执行。

2026-11-29 设计器专项复验（13.3）补充：以上 `[x]` 表示能力已实现且可单项使用；但 `save-json` 返回的 `revision` 曾存在 off-by-one，连续保存会误报并发冲突（见 14.1）。该缺陷已在本轮修复，D2/D3 与 D07 也已落地；具体证据与仍未执行的浏览器项见 14.9。

### 13.1 验证记录（2026-11-29，P2 收口）

后端：

- `dotnet build MudAdmin.slnx`：0 error（warning 均为既有基线，未新增）。
- ArchTests 84/84、ContractTests 119/119、UnitTests 1345/1345、Modules.Demo.Tests 27/27、Modules.Workflow.Tests 976/976。
- 离线 IntegrationTests（AGENTS.md 白名单过滤器）281/281。

前端（`frontend/` workspace）：

- `pnpm typecheck`：workflow/shell/app/admin/home 全部 Done。
- `pnpm test:unit`：递归全绿（基础包 12/139、contracts 2/6、core 13/106、stores 1/5、ui 12/74、workflow 27/250、app 16/91、shell 8/35、home 14/100、admin 61/324）。
- `pnpm check:boundaries`：12 个 Owner、1262 个源码文件。
- `pnpm lint`：0 error、13 条既有 warning（本次退出码 0）。
- `pnpm build:admin`、`pnpm build:biz`、`pnpm build:app:h5` 通过。

P2 定向覆盖：

- `formUser:`/`formDept:` 存储解析、发布期字段类型校验、运行时单值与多值展开、字段缺失报错（Workflow 模块测试）。
- 模拟运行接入真实在线表单精确版本 Schema，缺失必填字段拒绝模拟、表单数据参与条件推演（Workflow 模拟用例）。
- 设计器「表单人员/部门」规则入口、节点面板透传描述符、模拟抽屉提交嵌套 `formData`、发起链路读取最新上下文（workflow 包与 admin 单测）。

未执行项：

- 浏览器负向场景（越权办理、过期版本头、重复幂等键、并发办理、驳回/转办/加签等）未在浏览器逐条执行，依赖既有单测与契约覆盖；移动端 APP 未参与本次验收。
- 仅验证 SQLite + 本机 Redis；MySQL、集群（AdoStore/RabbitMQ/Redis 实例注册）与 JobWorker 重启语义未验证。
- 安装数据与数据库位于仓库外临时目录，未纳入版本库。

### 13.2 浏览器 golden path 验收（2026-11-29，AppHost 本地依赖）

环境：

- `dotnet run --project hosts/MudAdmin.AppHost`，`LocalDependencies=true`：FreeSql SQLite（仓库外临时目录）+ 本机 Redis，未使用 Docker/MySQL。
- Api 固定 `http://localhost:5000`；管理端 5666、业务端 5667 Vite 开发服务器经 `/dev-api` 代理。
- 通过 `/install` 向导安装（SQLite + 本机 Redis，勾选演示数据），使用演示账号 `test`。

流程与证据：

1. 发布：管理端登录 admin，在「工作流 / 流程定义」对 `demo_leave` 解除发布后重新发布成功；发布校验读取申请节点 `ext` 中的业务表单描述符（`route=/workflow/leave/start`）。
2. 发起：业务端登录 `test`，在 `/workflow/leave/start` 填写事假（2026-11-29 至 2026-11-30、事由）并提交；`startWorkFlow` 与申请人节点 `completeTask` 均返回 200，任务流转到「部门主管审批」。
3. 办理：业务端切换 admin，在「我的待办」打开任务，填写「审批通过」并同意；`completeTask` 返回 200，`getTask` 返回「任务不存在」，「我的已办」中该实例状态为 `finish`（已完成），审批轨迹两个节点均为 `pass`。
4. 复核：重新登录 `test`，「我发起的」显示「已完成」，当前节点「结束」，详情字段与业务表单值完整渲染。

验收中发现并修复的缺陷：

- 演示种子申请节点缺少业务表单描述符，发布报「业务表单必须提供字段描述符」：`WorkflowInstallSeedContributor` 为节点 900012 写入 `business-descriptor` ext。
- 业务端客户端访问路径缺少 `/workflow/task/startContext/*`，发起返回「非法请求，客户端无该接口访问权限」：补入 `InstallSeedData.WorkflowTaskAccessPath` 与 `InstallSeedDomainScopeTests`，启动同步器会合并到既有内置客户端行。
- 业务端组合根权限判断未识别超管 `*:*:*`，超管在业务端看不到「同意/驳回」：`frontend/home/src/app.vue` 增加通配判断。
- 工作流详情与请假只读表单的 `Descriptions` 项使用 `children`（antdv-next 字段为 `content`），标签值全部空白：`WorkflowDetailPanel.vue`、`LeaveDescription.vue` 与管理端 `form-data-detail.vue` 已修正；详情中的业务路由提示不再重复拼接 `/`。

### 13.3 设计器专项浏览器复验（2026-11-29，PG + 本机 Redis）

环境与路径：

- 后端：本机 PostgreSQL + 本机 Redis；Api 临时监听 5001，验收后已停止。
- 前端：管理端 Vite 临时监听 5670，验收后已停止；以真实登录态在内置浏览器操作，凭据仅用于本次验收，未写入仓库和本文。
- 页面路径：流程定义列表 → 流程设计工作台（只读 `demo_leave`、新建测试定义）→ 表单设计 Tab → 分支条件面板；另用登录态接口做负向与 CAS 验证。

实测通过：

1. 四 Tab 工作台（基础设置 / 表单设计 / 流程设计 / 发布设置）渲染完整，顶栏 revision、问题徽标、预览/模拟/发布/保存可用。
2. 表单设计已融合进流程设计器：组件面板、画布字段、JSON 模式、字段公式/联动、AI 生成均在工作台内可用。
3. 选项字段条件可视化选择：分支条件面板字段下拉含 `formData.reason / formData.days / formData.leaveType`，比较值为「事假 / 年假」，无需手输。
4. 条件持久化：保存后 `skipCondition` 落库为 `eq@@formData.leaveType|annual`，大纲与画布回显正确。
5. 发布前语义校验：合法选项 `valid:true`；非法选项、非法运算符、无表单绑定却引用表单字段均被阻断并给出定位文案。
6. 业务表单描述符：`demo_leave` 五字段描述符校验通过，缺失或 route 不一致明确报错。
7. 精确在线表单版本绑定：保存返回 `ONLINE(formId, formVersionId)` + `formContentHash`，重新读取回显同一精确版本。
8. 已发布定义服务端不可变：发布后 `canEdit:false`，`save-json` 被拒；取消发布后恢复可编辑。
9. 此前报告的「定义级表单绑定错误」已修复：无 `formBinding` 属性的定义可正常打开设计器。

发现缺陷与待决问题：

- **D1（P0）连续保存误报并发冲突**：UI 中 revision 4 保存成功、界面变为 6，紧接着再次保存即报「流程定义已被其他操作修改，请刷新后重试」；接口侧新建返回 revision 1，但库中 `designRevision` 为 0。根因是 [DesignerCommands.cs:138](file:///E:/temp/RuoYiPlusNet/backend/modules/MudAdmin.Modules.Workflow/Application/Definitions/DesignerCommands.cs#L138) 返回 `DesignRevision + 1`，而 [FlowDefinitionRepository.cs:154](file:///E:/temp/RuoYiPlusNet/backend/modules/MudAdmin.Modules.Workflow/Persistence/FlowDefinitionRepository.cs#L154) 更新时已把库与实体各 +1，[MimicDesigner.vue:838](file:///E:/temp/RuoYiPlusNet/frontend/admin/src/views/workflow/components/designer/mimic/MimicDesigner.vue#L838) 又直接把返回值当作下次期望修订号。
- **D2（P1，待定性）表单库「新建表单」弹窗保存成功后未关闭**：列表已出现新行且出现「操作成功」提示，但「新建表单」弹窗仍停留、确定按钮呈 loading，取消/关闭在自动化视口下不可点。代码层面 [form/index.vue:156](file:///E:/temp/RuoYiPlusNet/frontend/admin/src/views/workflow/form/index.vue#L156) 的 `submit` 收尾顺序与 `finally` 复位、`:confirm-loading` 绑定均正确，因此存在两种可能：(a) antdv Modal `destroy-on-close` 离场动画在内置浏览器隐藏视口下未推进，属自动化环境假象；(b) 该弹窗缺少客户端校验、异常捕获与重复提交保护，在特定失败路径留下弹窗。需在可见视口复现后定性（见 14.2）。
- **D3（P1，策略待明确）条件分支缺少默认条件仅 warning**：保存不被阻断，但运行期串行网关在无任何条件命中且无默认线时会直接抛「未匹配到跳转条件」（[WorkflowPath.cs:297](file:///E:/temp/RuoYiPlusNet/backend/modules/MudAdmin.Modules.Workflow/Domain/WorkflowPath.cs#L297)），发布前未强制补齐（见 14.3）。

未覆盖项（不能宣称通过）：

- §10.4 #5 发起后按选项命中分支；#6/#7 表单升级 FV2 后旧流程仍用 FV1、选旧精确版本发布；#10 两个真实标签页并发编辑（本轮仅用过期 revision 模拟后保存方被拒）；#11 并发发布/发起；#12 P2 嵌套条件、表单人员/部门审批人、真实 Schema 模拟。
- feature plan §9.2 场景 4–7、10、11（发起/审批/字段权限/历史稳定/防绕过）。
- 暗黑/紧凑模式与弹窗内布局人工走查。

清理状态：已删除 3 个 E2E 测试定义；E2E 在线表单按领域规则置为失效而非物理删除；清除本地设计草稿键；关闭临时标签并停止 5001/5670 进程；还原 `appsettings.Install.json`、`install-state.json` 并删除临时 Vite 配置。工作树仅保留此前「表单绑定容错」修复与用户原有改动。

结论：文档中的 P0/P1 设计器核心能力（表单融合、选项条件、`formData` 路径、精确版本、发布校验、只读保护）已实现且可用；阻塞级问题集中在 D1，建议修复后再关闭 §13 清单。

---

## 14. 设计器缺陷修复与验收补全方案（2026-11-29）

### 14.0 范围与边界

- 依据 §13.3 复验结论，只处理三类工作：修复真实缺陷（D1、D2）、明确并落地策略（D3）、补齐未覆盖验收项。
- 项目尚未发布：不建兼容层、不做数据迁移。D1 只修正响应值语义，存量 `design_revision` 本身正确，无需回填；D2 只动前端；D3 新增发布期拒绝，无 schema 变化。
- 不扩大 diff：不顺手修改既有 warning 基线、不重构设计器、不在本文之外新建规划文档；测试结果继续回填本文。

### 14.1 D1（P0）保存修订号契约修正

**现状与根因**

`save-json` 的响应 `revision` 必须是「本次写入后持久化的设计修订号」：新建为 `0`，更新为 CAS 之后的 `expected + 1`。当前实现两处叠加递增：

- [DesignerCommands.cs:138](file:///E:/temp/RuoYiPlusNet/backend/modules/MudAdmin.Modules.Workflow/Application/Definitions/DesignerCommands.cs#L138) 统一返回 `definition.DesignRevision + 1`；
- [FlowDefinitionRepository.cs:154](file:///E:/temp/RuoYiPlusNet/backend/modules/MudAdmin.Modules.Workflow/Persistence/FlowDefinitionRepository.cs#L154) 已写入 `expectedRevision + 1`，并在 [FlowDefinitionRepository.cs:170](file:///E:/temp/RuoYiPlusNet/backend/modules/MudAdmin.Modules.Workflow/Persistence/FlowDefinitionRepository.cs#L170) 同步实体；新建路径实体保持 `0`。

因此新建返回 `1`（库为 `0`），更新返回 `库值 + 1`；前端 [MimicDesigner.vue:838](file:///E:/temp/RuoYiPlusNet/frontend/admin/src/views/workflow/components/designer/mimic/MimicDesigner.vue#L838) 与 [MimicDesigner.vue:856](file:///E:/temp/RuoYiPlusNet/frontend/admin/src/views/workflow/components/designer/mimic/MimicDesigner.vue#L856) 直接把响应值作为下次 `expectedRevision`，第二次保存必冲突。

**改动**

1. `DesignerCommands.cs`：`Revision = definition.DesignRevision.ToString(CultureInfo.InvariantCulture)`，删除 `+ 1`。更新分支的实体值由 `UpdateAsync` 按端口契约写入（已注释「成功递增 revision」），不再由 handler 叠加。
2. [WorkflowDesignerDtos.cs:41](file:///E:/temp/RuoYiPlusNet/backend/modules/MudAdmin.Modules.Workflow/Dtos/WorkflowDesignerDtos.cs#L41) 与 [workflow.ts:169](file:///E:/temp/RuoYiPlusNet/frontend/packages/contracts/src/workflow.ts#L169) 给 `Revision` 补语义注释：持久化后的设计修订号，新建为 `0`。
3. 前端不改逻辑；`design.vue` 的 `handleSaved` 仅在复制版本换 id 时更新，无需重读定义。`ReleasePanel` 的 `expectedRevision` 取自 `document.designRevision`，修复后自动正确。

**数据结构与接口**

- 无表结构、无 OpenAPI schema 变化；仅 `DesignerSaveVo.revision` 取值语义修正。ContractTests 基线不应变化。
- 所有响应消费者已收敛到 `MimicDesigner.applySaveResult` 与 `DesignerHeader/ReleasePanel` 展示，无其他 `revision` 读取点；修复面可控。

**测试**

- 单元（扩展既有 `FlowDefinitionCommandRevisionTests.cs`，不是新建文件）：
  - 新增：`Definition.id = 0`、`ExpectedRevision = "0"`，fake 仓储 `AddAsync` 仅分配 id，断言响应 `Revision == "0"` 且 `DefinitionId` 为分配后的 id（`设计器保存_新增定义响应返回落库修订号`）。
  - 更新：由 SQLite 集成用例覆盖，响应为 `expected + 1` 并可直接作为下一次 `ExpectedRevision`；单元层既有用例继续覆盖缺省/非法修订号与冲突拒绝。
  - 冲突：仍用旧值保存抛 `ConcurrencyConflictException`（既有用例）。
- 集成（扩展现有 `FlowEngineSqliteTests.StartRevision.cs`，未新建 `DesignerRevision.cs`）：
  - `设计器保存_返回落库修订号且可连续保存`：对已存在定义以 `ExpectedRevision = "0"` 连续保存两次，响应 `1 → 2`，库中 `design_revision` 与响应一致。
  - 未额外编写「第三次用第一次响应值保存」用例：现有 `FlowDefinitionRevision.Ensure` + 单元冲突用例已覆盖过期修订号拒绝，SQLite 用例聚焦响应值与落库值一致。
  - 发起链路读取 `FlowStartContext.DesignRevision`（既有 `FlowStartContextQuerySqliteTests` 已断言存储值）不受影响。
- 契约：`dotnet test tests/MudAdmin.ContractTests` 119/119 通过，仅注释变化、基线不动。
- 浏览器：本轮未启动可见视口，未执行「新建后连点两次保存」；只完成代码与自动化测试，浏览器复验缺口见 14.9。

**验收**：连续保存 2 次成功率 100%，过期 revision 100% 冲突，发起侧 revision 校验语义不变。

**回滚**：单行回退，无数据影响。

### 14.2 D2（P1）表单库新建/编辑弹窗收口

**定性结果：未完成，已先落地低风险加固**

本轮未在可见视口复现 13.3 的弹窗不关闭现象，因此真实根因仍未定性（可能是隐藏视口离场动画假象，也可能是失败路径残留）。为避免阻塞交付，先按下面改动完成与根因无关的加固；可见视口复验仍列为未执行项（见 14.9）。

**改动（无论定性结果，均属低风险加固）**

- 服务端不变量实际位于 `FlowForm.ApplyBasicInfo`：编码 `^[A-Za-z][A-Za-z0-9_]{0,39}$`、名称必填 ≤100、类型仅 0/1、业务表单路径必填 ≤100、内置表单路径必须为空。客户端规则只镜像这些约束，不额外发明 `/` 前缀规则。
- [form/index.vue:115](file:///E:/temp/RuoYiPlusNet/frontend/admin/src/views/workflow/form/index.vue#L115) 附近为表单模型补 `FormInstance` 引用与服务端同口径的客户端规则：编码必填且匹配 `^[A-Za-z][A-Za-z0-9_]{0,39}$`、名称必填且 ≤100、业务表单路由必填且 ≤100（服务端只要求非空，不强制 `/` 开头）。规则显式标注为 `AntdFormRules<FlowFormBo>`，避免字面量推断触发 `vue-tsc` 报错。
- [form/index.vue:156](file:///E:/temp/RuoYiPlusNet/frontend/admin/src/views/workflow/form/index.vue#L156) `submit`：
  - 入口加 `if (saving.value) return;` 防重复提交；
  - 先 `await formRef.validate()`，失败定位字段且不发请求；
  - 保存成功后**立即** `modalOpen.value = false`，再 `await query()` 刷新列表；
  - `catch` 仅用于阻止未处理拒绝并保持弹窗（业务错误已由 `runtime.http` 统一 toast，不重复提示）；
  - `finally` 保证 `saving` 复位。
- 不改 `Modal` 的 `destroy-on-close`；若可见视口确认是 antdv-next 受控 `open` 与离场动画冲突，再单独评估移除该属性。

实施状态：以上四项改动已落地，`admin` 类型检查与改动文件 ESLint/Prettier 通过；未新增该页面的组件测试。

**测试与验收（计划项，本轮未执行）**

- 成功：新建后弹窗立即关闭、列表出现新行、无残留 loading。
- 失败：重复编码 / 空名称 → 弹窗保留、按钮恢复、文案可读；请求体不因客户端校验失败而发送。
- 双击确定只产生 1 条记录（网络面板仅 1 次 POST）。
- 回归：编辑、分类新增/删除弹窗行为不变。

### 14.3 D3（P1）默认分支发布强制策略

**策略决定**：保存保留 warning（允许存草稿、允许显式枚举全部分支），**发布强制**要求串行网关存在且仅存在一条无条件跳转线。理由：运行期 [WorkflowPath.cs:263](file:///E:/temp/RuoYiPlusNet/backend/modules/MudAdmin.Modules.Workflow/Domain/WorkflowPath.cs#L263) 在无命中且无 fallback 时直接抛错；多条无条件线时又只取第一条，属于静默歧义。

**改动**

1. `Domain/FlowDefinitionRules.cs` 新增独立方法（不并入 `Structure`，避免阻断保存）：
   `EnsureSerialGatewaysHaveDefaultBranch(nodes, skips)`：对每个 `Serial` 网关统计空 `SkipCondition` 的 PASS 出线，恰好 1 条才通过；0 条报「缺少默认条件分支」，>1 条报「存在多条无条件跳转线」。
2. `FlowDefinitionCommands.cs` 的 `PublishFlowDefinitionCommandHandler` 在取到 `nodes/skips` 后、`EnsureValidAsync` 前调用；错误文案带网关节点名。
3. 发布前预检同样接入：`ValidateDesignerDefinitionQueryHandler` 在 `Structure` 后调用同一方法，`/designer/validate` 直接返回该错误，避免用户到发布按钮才发现。这项超出原文「仅发布期」的措辞，属于同一闸门的一致化接线。
4. 前端同步对齐（不只保留 warning）：`validate.ts` 对串行网关统计默认分支，0 条或多条均输出「发布将被阻断」warning；`createBranchStep` 新建串行分支默认生成「一条待填条件 + 一条其他情况」，避免初始两条无条件线；`BranchPanel` 增加「添加其他情况分支」快捷入口与默认分支徽标（见 14.5）。
5. 启用前扫描 `WorkflowInstallSeedContributor`、演示流程与测试夹具：内置种子/演示流程没有串行网关；测试夹具中定义 1 的串行网关虽无默认线，但已处于发布态且不会被重新发布，不影响门禁。

**测试**

- `FlowDefinitionRulesTests` 增加 3 个纯规则用例：恰有一条默认线通过、缺失拒绝、多条拒绝（本轮已通过）。
- `FlowDefinitionCommandRevisionTests` 增加发布链路用例：缺默认线时抛错且不写库（本轮已通过）。
- 设计器保存同一图形仍成功：门禁只挂在发布与预检，保存路径未调用，代码结构即可保证；未额外造浏览器用例。
- 浏览器：构造三分支缺默认 → 保存成功、发布报错并定位节点；补「其他情况」分支后发布成功。本轮未执行可见视口，列为 14.9 未执行项。

**回滚**：仅回退发布期调用与方法，保存路径不受影响。

### 14.4 未覆盖验收项补全

执行状态（2026-11-29 修复轮）：本表 E2E-1～E2E-10 **全部未执行**。本轮未启动 Api、前端开发服务器或可见视口浏览器，仅完成代码修复与自动化测试；下表保留为后续验收清单，任何一行在补齐证据前都不得标记通过。

环境要求：SQLite 或本机 PG + 本机 Redis 二选一；浏览器必须在可见视口执行；沿用演示数据，不写入任何凭据。

| 编号 | 场景 | 执行方式 | 通过判据 |
|---|---|---|---|
| E2E-1（§10.4 #5） | 发起后按选项命中分支 | 业务端分别以「年假 / 事假」发起，查看实例当前节点与审批轨迹 | 两次实例落入不同分支节点，无「未匹配跳转条件」 |
| E2E-2（§10.4 #6） | 表单升级 FV2 后旧流程仍用 FV1 | 复制表单新版本并发布；旧流程发起新实例 | 新实例绑定与渲染均为发布时 FV1；FV2 不回溯 |
| E2E-3（§10.4 #7） | 设计器选择旧精确版本发布 | 设计器绑定非当前版本 → 发布 → 再升级表单 | 发布成功且绑定不变；模板升级后重新发起仍用旧版本 |
| E2E-4（§10.4 #10） | 两个真实标签页并发编辑 | 两个可见标签页打开同一定义，A 保存后 B 保存 | B 收到冲突提示且不覆盖 A；刷新后以 A 内容为准 |
| E2E-5（§10.4 #11） | 并发发布/发起 | 接口脚本并行发布同编码两版本；发布与发起并发 | 同编码仅一个发布版本；无失效定义产生新实例 |
| E2E-6（§10.4 #12） | P2 能力逐项 | 嵌套条件、`formUser:`/`formDept:` 审批人、真实 Schema 模拟、版本差异面板 | 与 §9.2/§10.6 描述一致，无控制台错误 |
| E2E-7（§9.2 #4–7） | 发起→审批→历史 | 业务端发起、审批人办理通过，查看待办/已办/我发起的/详情 | 流转正确；已办与历史只读展示与当时数据一致 |
| E2E-8（§9.2 #6） | 字段权限服务端兜底 | 接口直接提交 hidden 字段、篡改 readonly 字段 | hidden 不落库；readonly 被服务端覆盖；发起时 readonly 可编辑 |
| E2E-9（§9.2 #10） | 定义新版本历史稳定 | 定义复制为新版本并发布，查看旧实例 | 旧实例仍展示旧表单与旧条件 |
| E2E-10（§9.2 #11） | 在线表单节点防绕过 | 对申请/在线表单节点直接调用 `completeTask` | 被拒且有明确文案 |

执行后在本节追加「结果」列或在 §13.3 补一段记录；未执行的条目必须显式标注原因，不得默认通过。

### 14.5 P2 体验完善（与缺陷修复分开提交）

- [x] 分支面板（`BranchPanel.vue`）提供「添加其他情况分支」快捷入口，并给默认分支加显式「其他情况」徽标，降低 14.3 的发布被拒概率。
- [x] 设计器保存成功后 toast 带 revision（`保存成功（revision N）`），便于用户与支持人员核对。
- [x] 表单库弹窗内联错误提示：随 14.2 的 `FormItem name` + `rules` 落地，客户端校验失败会定位到字段，不再只依赖全局 toast。
- 说明：以上为代码与单测/类型检查结果，UI 实际观感仍需可见视口走查，未纳入本轮证据。

### 14.6 任务拆分

| ID | 优先级 | 任务 | 主要文件 | 验收 |
|---|---|---|---|---|
| WF-D01 | P0 | 修订号响应契约修正 + 注释 | `DesignerCommands.cs`、`WorkflowDesignerDtos.cs`、`contracts/workflow.ts` | 14.1 测试全绿；浏览器两连存通过 |
| WF-D02 | P1 | 表单库弹窗定性、校验、异常与防重复提交 | `views/workflow/form/index.vue` | 14.2 三条验收通过 |
| WF-D03 | P1 | 发布期默认分支闸门 + 种子扫描 | `FlowDefinitionRules.cs`、`FlowDefinitionCommands.cs`、（如需）`WorkflowInstallSeedContributor.cs` | 14.3 测试与浏览器通过 |
| WF-D04 | P1 | E2E-1/2/3 版本与分支 | 无代码改动（必要时补测） | 证据回填本文 |
| WF-D05 | P1 | E2E-4/5 并发 | 无代码改动（必要时补测） | 证据回填本文 |
| WF-D06 | P2 | E2E-6～10 能力补验 | 无代码改动（缺陷另立条目） | 证据回填本文 |
| WF-D07 | P2 | 默认分支快捷入口与 revision 提示 | `BranchPanel.vue`、`MimicDesigner.vue` | UI 走查 |
| WF-D08 | — | 门禁与文档回填 | 本文 §13.3/§14.4 | 全部门禁绿 + 记录完整 |

依赖：D04/D05 依赖 D01、D03；D06 可与 D03 并行；D08 最后执行。

### 14.7 门禁命令（收尾必跑）

后端在 `backend/`：

```powershell
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
dotnet test tests/MudAdmin.IntegrationTests --filter "FullyQualifiedName~ApiCryptoMiddlewareTests|FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests|FullyQualifiedName~JsonPipelineTests|FullyQualifiedName~PermissionFilterTests|FullyQualifiedName~PushSseTests|FullyQualifiedName~SseClientLifecycleTests|FullyQualifiedName~SseSessionConcurrencyTests|FullyQualifiedName~AuthenticationExtensionsTests|FullyQualifiedName~CurrentUserScopeMiddlewareTests|FullyQualifiedName~SensitivePipelineTests|FullyQualifiedName~RepeatSubmitMiddlewareTests|FullyQualifiedName~DateTimePipelineTests|FullyQualifiedName~OperLogMiddlewareTests|FullyQualifiedName~WebPipelineTests|FullyQualifiedName~ForwardedHeadersTests|FullyQualifiedName~ClientIdCheckMiddlewareTests"
```

前端在 `frontend/`：

```powershell
pnpm typecheck
pnpm lint
pnpm test:unit
pnpm check:boundaries
pnpm build:admin
pnpm build:biz
```

说明：`lint` 允许保留既有 warning 但退出码必须为 0；若被既有欠账阻断，记录失败文件并只跑改动包定向门禁，不得顺手修改无关文件。ContractTests 只允许注释级变化，若出现 schema diff 需按 `tools/contract-gate.ps1 -UpdateBaseline` 流程人工审查。

### 14.8 风险与回滚

| 风险 | 影响 | 缓解 |
|---|---|---|
| D1 改动影响其他 revision 消费方 | 保存/发布携带过期修订号 | 已确认消费点仅 `MimicDesigner`/`ReleasePanel`；发布后 `handlePublished` 重读定义；测试覆盖两连存与冲突 |
| D2 真实根因是动画而非代码 | 误改弹窗属性引入回归 | 先可见视口定性；加固项均与动画无关 |
| D3 收紧发布拒绝既有流程 | 安装演示流无法发布 | 启用前扫描种子与夹具；发现即同批补默认线 |
| 多条无条件线属历史合法用法 | 运行时本就静默取首条 | 以发布期报错暴露歧义，按节点名修正 |
| 文档与实现再次漂移 | 验收口径失真 | D08 统一回填 §13.3/§14.4，未执行项显式标注 |

回滚：均为代码级单点回退，无数据迁移、无兼容层、无 schema 变更；回滚后不恢复「连续保存误报冲突」等缺陷，而是恢复变更前行为。

### 14.9 实施与验收回填（2026-11-29 修复轮）

#### 四角色复评（实施后）

| 角色 | 复评结论 |
|---|---|
| 产品经理 | D1 是阻断级真实缺陷，D2 是真实风险但根因待定性，D3 的发布强制与前端引导是当前能力下的最小闭环；D07 降低发布被拒概率，必要性成立。本轮未新增产品范围，也未引入第二套表单/发布模型。 |
| 系统架构师 | 无表结构、无 OpenAPI schema、无迁移脚本变更；revision 真源仍在仓储，D1 只修正响应值语义；D3 同时挂发布命令与预检查询，避免「发布拒绝、预检放过」两套口径；D2 客户端规则镜像 `FlowForm` 领域不变量；未新增平行发布表、哈希或适配器版本注册表。 |
| 高级程序员 | 复用既有 `FlowDefinitionCommandRevisionTests`、`FlowDefinitionRules`、`createBranchStep`、`BranchPanel` 和 SQLite 夹具，未新增抽象层；前端默认分支生成与发布门禁共用「默认线 = 空条件 PASS」定义；仅新增一个局部测试 JSON 组装方法，未发现与现有功能重复的实现。 |
| 测试负责人 | D1、D3 有纯规则单测、命令单测与 SQLite 集成覆盖；D2、D07 有类型检查和设计器单测覆盖代码形态；浏览器可见视口与 §14.4 场景本轮未执行，因此不能宣称 golden path 本轮通过。 |

#### 任务状态

| ID | 状态 | 说明 |
|---|---|---|
| WF-D01 | 完成 | `save-json` 回传落库修订号；单元与 SQLite 均覆盖，过期修订号仍冲突。 |
| WF-D02 | 完成（代码加固） | 校验、防重复提交、先关弹窗再刷新已落地；可见视口根因定性仍未完成，见 14.2。 |
| WF-D03 | 完成 | 发布命令 + 预检查询双入口门禁；前端默认分支与 warning 同步对齐。 |
| WF-D04 | 未执行 | E2E-1/2/3 未启动环境。 |
| WF-D05 | 未执行 | E2E-4/5 未启动环境。 |
| WF-D06 | 未执行 | E2E-6～10 未启动环境。 |
| WF-D07 | 完成（代码） | 默认分支快捷入口、徽标与 revision toast 已落地；UI 走查未执行。 |
| WF-D08 | 完成（本轮范围） | 门禁与文档按实际结果回填，未执行项已显式标注。 |

#### 代码落点

- D1：`Revision` 改为返回 `definition.DesignRevision`，删除二次 `+1`，见 [DesignerCommands.cs:139](file:///E:/temp/RuoYiPlusNet/backend/modules/MudAdmin.Modules.Workflow/Application/Definitions/DesignerCommands.cs#L139)；DTO 与共享契约补语义注释，见 [WorkflowDesignerDtos.cs:41](file:///E:/temp/RuoYiPlusNet/backend/modules/MudAdmin.Modules.Workflow/Dtos/WorkflowDesignerDtos.cs#L41)、[workflow.ts:169](file:///E:/temp/RuoYiPlusNet/frontend/packages/contracts/src/workflow.ts#L169)；前端 revision 使用逻辑未改。
- D2：客户端规则类型化与提交顺序，见 [form/index.vue:119](file:///E:/temp/RuoYiPlusNet/frontend/admin/src/views/workflow/form/index.vue#L119)、[form/index.vue:185](file:///E:/temp/RuoYiPlusNet/frontend/admin/src/views/workflow/form/index.vue#L185)、[form/index.vue:199](file:///E:/temp/RuoYiPlusNet/frontend/admin/src/views/workflow/form/index.vue#L199)。
- D3：规则方法见 [FlowDefinitionRules.cs:213](file:///E:/temp/RuoYiPlusNet/backend/modules/MudAdmin.Modules.Workflow/Domain/FlowDefinitionRules.cs#L213)，发布调用见 [FlowDefinitionCommands.cs:212](file:///E:/temp/RuoYiPlusNet/backend/modules/MudAdmin.Modules.Workflow/Application/Definitions/FlowDefinitionCommands.cs#L212)，预检调用见 [ValidateDesignerDefinitionQueryHandler.cs:32](file:///E:/temp/RuoYiPlusNet/backend/modules/MudAdmin.Modules.Workflow/ReadModels/ValidateDesignerDefinitionQueryHandler.cs#L32)。
- D3/D07 前端：新建串行分支默认线见 [types.ts:244](file:///E:/temp/RuoYiPlusNet/frontend/packages/workflow/src/core/model/types.ts#L244)，0 条/多条默认线 warning 见 [validate.ts:323](file:///E:/temp/RuoYiPlusNet/frontend/packages/workflow/src/core/model/validate.ts#L323)，快捷入口见 [MimicDesigner.vue:523](file:///E:/temp/RuoYiPlusNet/frontend/admin/src/views/workflow/components/designer/mimic/MimicDesigner.vue#L523)，revision toast 见 [MimicDesigner.vue:941](file:///E:/temp/RuoYiPlusNet/frontend/admin/src/views/workflow/components/designer/mimic/MimicDesigner.vue#L941)，默认徽标与按钮见 [BranchPanel.vue:230](file:///E:/temp/RuoYiPlusNet/frontend/admin/src/views/workflow/components/designer/mimic/panels/BranchPanel.vue#L230)、[BranchPanel.vue:258](file:///E:/temp/RuoYiPlusNet/frontend/admin/src/views/workflow/components/designer/mimic/panels/BranchPanel.vue#L258)。
- 测试：新增定义响应修订号见 [FlowDefinitionCommandRevisionTests.cs:89](file:///E:/temp/RuoYiPlusNet/backend/tests/MudAdmin.Modules.Workflow.Tests/FlowDefinitionCommandRevisionTests.cs#L89)，发布缺默认线拒绝见 [FlowDefinitionCommandRevisionTests.cs:121](file:///E:/temp/RuoYiPlusNet/backend/tests/MudAdmin.Modules.Workflow.Tests/FlowDefinitionCommandRevisionTests.cs#L121)，三条规则用例见 [FlowDefinitionRulesTests.cs:855](file:///E:/temp/RuoYiPlusNet/backend/tests/MudAdmin.Modules.Workflow.Tests/FlowDefinitionRulesTests.cs#L855)，连续保存集成用例见 [FlowEngineSqliteTests.StartRevision.cs:69](file:///E:/temp/RuoYiPlusNet/backend/tests/MudAdmin.Modules.Workflow.Tests/FlowEngineSqliteTests.StartRevision.cs#L69)，前端默认线用例见 [validate.test.ts:745](file:///E:/temp/RuoYiPlusNet/frontend/packages/workflow/src/core/model/__tests__/validate.test.ts#L745)。

#### 本轮实际执行的门禁

后端（`backend/`）：

| 命令 | 结果 |
|---|---|
| `dotnet build MudAdmin.slnx --no-restore` | 成功，0 error（warning 为既有基线） |
| `dotnet test tests/MudAdmin.ArchTests` | 84/84 |
| `dotnet test tests/MudAdmin.ContractTests` | 119/119 |
| `dotnet test tests/MudAdmin.UnitTests` | 1345/1345 |
| `dotnet test tests/MudAdmin.Modules.Demo.Tests` | 27/27 |
| `dotnet test tests/MudAdmin.Modules.Workflow.Tests` | 999/999（含 D1/D3 回归用例） |
| 离线 `MudAdmin.IntegrationTests`（AGENTS.md 白名单过滤器） | 281/281 |

前端（`frontend/`）：

| 命令 | 结果 |
|---|---|
| `pnpm typecheck`（workspace） | 全部子包 Done |
| `pnpm --dir packages/workflow typecheck` | 通过 |
| `pnpm --dir admin typecheck` | 通过 |
| `pnpm check:boundaries` | 通过：12 个 Owner、1264 个源码文件 |
| `pnpm test:unit`（workspace） | 通过；admin 61 个文件/324 项，workflow 27 个文件/253 项 |
| `pnpm --dir admin test:unit src/views/workflow/components/designer/mimic` | 9 个文件、36 项通过 |
| `pnpm lint`（workspace） | 0 error、13 条既有 warning，退出码 0 |
| 改动文件 `prettier --check` | 通过（先 `--write` 修正 4 个文件格式） |
| 改动文件 ESLint | 0 error（修正 `form/index.vue` 导入排序后复检通过） |
| `pnpm build:admin` | 通过 |
| `pnpm build:biz` | 通过 |

#### 未执行项（不得视为通过）

- 浏览器可见视口验收：D1 连续保存复验、D2 弹窗定性、D3 缺默认线发布/补齐后发布、§14.4 的 E2E-1～E2E-10 全部未执行。
- 前端 `pnpm build:app:h5` 本轮未执行；本轮改动未触及 APP/mobile-ui，已用根 `typecheck`、`test:unit`、`lint`、`check:boundaries` 与 admin/biz 构建覆盖。
- MySQL、PostgreSQL、集群（AdoStore/RabbitMQ/Redis 实例注册）与 JobWorker 重启语义未验证。
- 本轮未创建 git commit。

#### 文档修正记录

- `FlowDefinitionCommandRevisionTests.cs` 在本轮前已存在，D1/D3 用例是扩展该文件，不是新建文件。
- D1 集成用例位于 `FlowEngineSqliteTests.StartRevision.cs`，不是计划早期写的 `DesignerRevision.cs`；且只覆盖两次连续保存，第三次冲突由既有修订号校验与单测覆盖。
- D2 的服务端规则来自 `FlowForm.ApplyBasicInfo`，客户端只镜像编码、名称、路由必填与长度；没有 `/` 前缀这类服务端不存在的约束。
- D3 除发布命令外还接入了预检查询，属于对原计划「仅发布期」措辞的扩大，但保持同一闸门定义。
- 前端不只保留 warning：新增了默认分支生成、0 条/多条 warning、快捷入口、默认徽标和 revision toast。

#### 结论

D1、D3 可按本轮证据关闭；D2 与 D07 代码已落地，但前者根因定性、后者 UI 观感仍依赖可见视口；D04～D06 及 §14.4 场景全部待补。自动化门禁已覆盖后端全部套件、前端 workspace 类型/边界/lint/单测与 admin/biz 构建；若要把 §13 清单整体标记为完成，剩余工作集中在启动 SQLite/PG + 本机 Redis + 可见视口浏览器，执行 §14.4 并回填证据。
