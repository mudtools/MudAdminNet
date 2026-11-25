# 工作流与在线表单功能完善方案

- 版本：**v2.1（2026-11-21，评审后修订）**
- 定位：在流程设计器已原生化的基础上补齐“表单库 + 在线设计器 + 审批运行时 + 字段权限 + 发起入口”。
- 前置约束：**项目尚未发布，不保留兼容层、双写与灰度开关**；旧端点、旧数据结构一次改到位。
- 事实基线：前端 **antdv-next 1.8.2 / Vue 3.5.46 / Vite 8.3.8**（提交 `7e986b2`）；工作流模块已具备定义/节点/跳转、引擎、设计器、`execute/*`、字段权限解析与只读读模型。

---

## 0. 评审结论（v2.1 新增）

### 0.1 三种视角的验证结果

| 视角 | 结论 | 关键证据 |
|---|---|---|
| 产品经理 | 问题真实存在（表单库不可管理、审批端在线表单是空态、无法发起），方案必要且为当前最优路径 | `FlowForm` 无 CRUD 行为；`approval-details.vue` 对 `formCustom=Y` 显式返回空态；无 `workflow/start` 页面 |
| 系统架构师 | 分层与端口方向正确（Domain 行为 + 模块端口 + ReadModels + Controller），与现有范式无冲突；需修正 4 处契约/权限设计 | 与 `FlowDefinitionController`、`FlowDefinitionQueryHandlers`、`WorkflowInstallSeedContributor` 完全同构 |
| 高级程序员 | 无重复实现；但存在 1 处 DTO 同名冲突、3 处旧代码未列入删除清单、1 处状态机漏洞，已在 §0.2 修正 | `Dtos/WarmFlowDesignerDtos.cs` 已定义 `FlowFormVo`/`FlowFormContentBo`；`FlowForm.SaveContent` 仅拦 `Published` |

### 0.2 评审发现并已在本版修正的缺陷

| 编号 | 缺陷（v1.0） | 修正（v2.1） |
|---|---|---|
| D1 | `FlowForm.SaveContent` 仅判断 `IsPublish == Published`，表单失效（9）后仍可改内容 | 领域行为改为 **非草稿一律禁止**（`IsPublish != Draft` → `DomainException`） |
| D2 | 实例只读表单端点用 `workflow:instance:currentList`，而“我的已办/我的抄送”页面只持有 `workflow:task:list`，会 403 | 端点权限改为 `workflow:task:list`，服务端追加“发起人/历史办理人/抄送人”归属校验 |
| D3 | 发起场景无历史值，`readonly` 字段“用旧值覆盖”无旧值可用 | 明确：无旧值时 `readonly` 按 `editable` 放行；有旧值时强制覆盖 |
| D4 | 字段权限键与表单字段无关联，手填错键会静默失效 | 设计器按字段下拉选择；保存时后端对“权限键不在 rule 字段集合”给出告警字段（不阻断，兼容子表单手填） |
| D5 | 新表单库 DTO 与 `WarmFlowDesignerDtos.FlowFormVo` / `FlowFormContentBo` 同名 | 统一迁移到新 `Dtos/FlowFormDtos.cs`，删除设计器 DTO 中的同名类型（保留 `FlowExecuteVo`） |
| D6 | 只写“删除旧端点”，未列查询类与前端封装 | 删除清单补齐：`GetFormContentQuery`、`GetPublishedFormQuery`、`publishedForm/formContent/saveFormContent` 及对应前端单测 |
| D7 | `FormPathList` 与 `/workflow/form/published` 结构不同易误用 | 明确 `FormPathList` 元素为 `TreeVo{id=表单id字符串,name=名称,parentId="0",children=[]}`；表单库/其他选择场景用 `FlowFormVo[]` |
| D8 | 字段权限只在 `execute/handle` 兜底，带 `formCustom=Y` 的任务仍可走 `completeTask` 绕过 | `CompleteFlowTaskCommandHandler` 增加断言：当前节点解析出在线表单一律拒绝，提示走 `execute/handle` |
| D9 | 只限制“不可删除”，“失效”未做引用保护 | 失效同样校验已发布定义/实例引用；被引用只能保留（不可失效、不可删除） |
| D10 | 状态常量另起一套易漂移 | 复用 `WorkflowPublishStatus`（0/1/9）与本版 §5.1 的 `Draft` 常量映射，不新增平行常量 |
| D11 | 前端 `FlowExecuteVo` 缺 `fieldPermissions/nodeKind` 类型 | 补类型；审批端据此渲染只读/隐藏 |
| D12 | 未约定分页排序白名单 | 表单库分页排序走 `OrderByMapper.Map<FlowForm>(pageRequest)`，禁止前端字符串直传列名 |
| D13 | 规则校验允许类型/键无共享样例，前后端易漂移 | 增加共享 fixture `workflow-rule-fixture.json`，前后端各跑一份一致性用例 |
| D14 | 未覆盖“查询定义版本后旧实例仍回显旧表单”的回归 | 补集成用例：发起 → 定义出新版本 → 旧实例 `hisLoad` 仍返回旧表单 id |

### 0.3 选型结论（维持 A，POC 仍为闸门）

| 层 | 选型 | 版本 | 说明 |
|---|---|---|---|
| 渲染器 | `@form-create/antdv-next` | **3.3.6（精确锁）** | `peerDependencies` 仅 `vue ^3.5.12`；`antdv-next` 由宿主单实例提供 |
| 设计器 | `form-create-antd-designer-next` | **3.5.5（精确锁）** | 唯一面向 antdv-next 的拖拽设计器；`antdv-next ^1.5.0` 由宿主 1.8.2 满足 |
| 回退 | 渲染器不变 + 自研受限设计器（antdv-next 组件） | — | POC 第 1/3/4 项任一失败启用；规则契约/校验器/运行时零改动 |

已核对的真实依赖（`npm view` 实测，非推测）：

- `form-create-antd-designer-next@3.5.5`：`dependencies` 含 `@form-create/antdv-next ^3.3.3`、`antdv-next ^1.5.0`、`codemirror ^6.65.7`、`marked ^17`、`js-beautify ^1.15`、`vuedraggable 4.1.0`、`signature_pad ^5`、`sortablejs 1.14.0`。
- `@form-create/antdv-next@3.3.6`：`dependencies` 为 `@form-create/core ^3.3.6` 与 4 个 `component-antdv-*`。
- **注意**：设计器把 `antdv-next` 声明为 `dependencies` 而非 `peerDependencies`，必须靠 `overrides` 强制同版本，否则会出现嵌套副本与双份 CSS。

**否决项**：`@form-create/designer`（Element Plus 强依赖）、VForm3 / ng-form / vue-form-making（Element 系）、`@form-create/antd-designer` / `@lljj/vue3-form-ant`（ant-design-vue 系）、Formily（无 antdv-next 设计器）、amis（React）。

### 0.4 四条不可动摇的设计决策

1. **双轨提交**：`formCustom=N` 走业务页面 + `completeTask`；`formCustom=Y` 走表单库 + `execute/handle`。两条路径独立单测；服务端在 `completeTask` 侧拒绝在线表单节点（D8）。
2. **发布即冻结**：`is_publish=1` 后内容与基础信息不可改；要改必须“复制新版本表单 → 新流程定义版本绑定 → 重新发布”。历史实例按 `definitionId` 保留旧节点与旧表单 id。
3. **字段权限服务端兜底**：`node.ext.FormFieldPermissionEnum`（`{"字段键":"hidden|readonly|editable"}`）在 `execute/handle` 二次执行；前端渲染只是第一道。
4. **白名单是唯一渲染入口**：前端按白名单注册组件，后端在保存/发布/发起/办理四个入口校验 rule JSON 与 formData；不执行任何表达式、不渲染 `html/raw/v-html/script`。

### 0.5 交付批次

| 批次 | 内容 | 人日 |
|---|---|---|
| P0 | POC 闸门（6 项，不过则回退或终止） | 1.0 |
| P1 | 后端表单库（领域/仓储/命令/查询/端点/权限/种子/测试） | 2.5 |
| P2 | 前端表单库 + 在线设计器 + 规则校验 | 2.5 |
| P3 | 审批运行时（加载/渲染/提交/历史/实例只读） | 2.5 |
| P4 | 流程设计器绑定 + 字段权限 + 在线表单发起 | 1.5 |
| P5 | 安全加固 + 全量门禁 + 文档 | 1.0 |
| **合计** | | **11.0** |

回退为自研设计器时，P2 增加约 3.5 人日，P1/P3/P4/P5 不变。

---

## 1. 目标与边界

### 1.1 本期目标

1. 表单库：内置表单的增删改查、复制、发布、失效、版本管理、JSON 导入导出。
2. 在线设计器：拖拽/属性面板/JSON 高级模式/预览，产物为受控 rule JSON。
3. 运行时：流程节点绑定在线表单后，待办、已办、我发起的、只读详情都能正确渲染与提交。
4. 字段权限：设计器按表单字段配置 `hidden/readonly/editable`，运行时生效且服务端强制。
5. 发起入口：增加“发起流程”页，支持在线表单流程从 0 到 1 发起并进入审批。
6. 历史稳定：表单发布后不可变，流程定义版本化，历史实例展示不随新表单变化。

### 1.2 明确不做

- 子流程、真汇聚、事件节点可视化编辑（顺签 `@sequence` 已于 2026-11-24 实现，不再排除）。
- 邮件/短信通知通道、部门级“全部待办”数据范围。
- 替换现有业务表单（请假等仍走 `formCustom=N`）。
- Element Plus / ant-design-vue / React 系表单引擎。
- 在线表单的复杂脚本、远程数据源编排、自定义 JS 事件（本期只允许声明式 `control` 规则）。

---

## 2. 现状基线（代码级，v2.1 已逐条核对）

### 2.1 后端能力

| 能力 | 现状 | 文件 |
|---|---|---|
| 表单实体 | `flow_form` 已映射，字段齐全；仅有 `SaveContent` 一个领域行为（且只拦已发布，见 D1） | `modules/RuoYi.Modules.Workflow/Domain/FlowForm.cs` |
| 仓储 | 仅 `GetAsync / GetPublishedAsync / SaveContentAsync` | `Application/Ports/IFlowFormRepository.cs`、`Persistence/FlowFormRepository.cs` |
| 内容保存 | 已实现，含“已发布不可改”领域断言 | `Application/FlowFormCommands.cs` |
| 运行时 | `execute/load`、`execute/hisLoad`、`execute/handle` 已实现，返回 `form + data + nodeKind + fieldPermissions` | `Controllers/FlowDesignerController.cs`、`ReadModels/GetDesignerDefinitionQueryHandler.cs`（原设计器读侧，已按 Handler 拆文件） |
| 表单解析规则 | 节点优先、节点为空回退定义级已实现 | `Domain/FlowForm.cs` 的 `WorkflowFormRules.ResolveFormId` |
| 字段权限 | `node.ext.FormFieldPermissionEnum` 解析已实现（非法值归一 `editable`） | `Application/WorkflowFormFieldPermissionConfig.cs` |
| 设计器表单树 | `defJson.FormPathList = []` 恒空 | `ReadModels/GetDesignerDefinitionQueryHandler.cs` |
| 定义版本 | `AddFlowDefinitionCommand` / `CopyFlowDefinitionCommand` / 导入均按 `flowCode` 生成新版本 | `Application/FlowDefinitionCommands.cs`、`FlowDefinitionRules.NextVersion` |
| 读模型表单回退 | 待办/已办/抄送列表均按 `FormCustom`+`FormPath` 双字段回退定义级 | `ReadModels/GetFlowTaskWaitPageQueryHandler.cs` / `GetFlowTaskFinishPageQueryHandler.cs` / `GetFlowTaskCopyPageQueryHandler.cs` |
| 权限/菜单 | 无 `workflow:form:*`、无表单库菜单 | `Install/WorkflowInstallSeedContributor.cs` |
| 端点权限 | `execute/*` 仅 `[Authorize]`，未挂任务权限码 | `Controllers/WarmFlowDesignerController.cs` |
| 门禁 | `SeedPermissionCoverageTests` 双向校验“控制器声明的码必须在种子中 / 种子按钮码必须被控制器使用” | `tests/RuoYi.Modules.Workflow.Tests` |

### 2.2 前端能力

| 能力 | 现状 | 文件 |
|---|---|---|
| API 封装 | `publishedForm / formContent / saveFormContent / executeLoad / executeHisLoad / executeHandle` 已存在，无调用点 | `src/api/workflow/designer/index.ts` |
| 类型 | `DefJson.formPathList?: TreeVo[]`、`FlowExecuteVo{form,data}`（**缺 `fieldPermissions/nodeKind`，见 D11**） | `src/api/workflow/designer/model.d.ts` |
| 审批详情 | `formCustom=Y` 走明确空态，不渲染表单 | `src/views/workflow/components/approval-details.vue` |
| 审批面板 | 仅 `type=approve` 额外取 `getTask`（按钮权限）；不加载 `execute/load` | `src/views/workflow/components/approval-panel.vue` |
| 提交 | `approval-modal.vue` 固定 `completeTask`；附件/抄送/下一步办理人齐全 | `src/views/workflow/components/approval-modal.vue` |
| 发起弹窗 | `apply-modal.vue` 仅附件/抄送，无表单 | `src/views/workflow/components/apply-modal.vue` |
| 流程属性 | `formPath` 为 TreeSelect（有 `formPathList` 时）或纯文本；无 `formCustom` 开关 | `designer/mimic/panels/FlowPropertiesPanel.vue` |
| 节点属性 | 表单路径为纯文本；字段权限编辑器已存在；`FormPermissionPanel` 有“本期不提供”提示 | `ApprovalNodePanel.vue`、`FieldPermissionEditor.vue`、`FormPermissionPanel.vue` |
| 字段权限契约 | 解析/序列化已就绪，空映射时删除扩展键 | `designer/mimic/model/field-permission.ts` |
| 表单类型三态 | `ApprovalStep.formCustom?: 'N' \| 'Y'`，新建默认 `'N'`，序列化默认 `'N'` | `designer/mimic/model/types.ts`、`serialize.ts` |
| 分包 | 无 form-create 分组；`antdv-vendor` 优先级 47 已 claim | `build/vite/config/code-split.ts` |

### 2.3 版本与依赖基线（实测）

| 项 | 当前值 | 设计器要求 | 结论 |
|---|---|---|---|
| antdv-next | 1.8.2 | `^1.5.0` | 满足 |
| Vue | 3.5.46 | `^3.5.12` | 满足 |
| Vite | 8.3.8（rolldown） | 未声明 | 需 POC 验证 ESM/CJS 混用 |
| `@form-create/antdv-next` | 3.3.6 | — | 阿里云镜像可获取 |
| `form-create-antd-designer-next` | 3.5.5 | — | 阿里云镜像可获取；周下载量低，需封装 + 回退 |
| pnpm catalog | 已有 62 项，含 `sortablejs 1.15.7` | 设计器依赖 `sortablejs 1.14.0` | 允许嵌套，不影响宿主 |

### 2.4 缺口清单

| 编号 | 缺口 | 影响 |
|---|---|---|
| G1 | `FlowForm` 无创建/修改/发布/失效/复制/删除 | 表单库无法管理 |
| G2 | `IFlowFormRepository` 无分页/写侧/引用检查 | 无法实现列表与删除保护 |
| G3 | `FormPathList` 恒空 | 设计器无法选择在线表单 |
| G4 | 无 `workflow:form:*` 权限与菜单 | 页面无法授权、端点无法门禁 |
| G5 | 前端无表单库页、设计器页、渲染组件 | 功能不可用 |
| G6 | 审批端不加载 `execute/load` | 在线表单审批无入口 |
| G7 | `formCustom` 三态缺失 | 节点无法“跟随流程”绑定定义级表单 |
| G8 | 字段权限无字段来源 | 只能手填字段键，易错 |
| G9 | 无“发起流程”入口 | 在线表单流程无法被普通用户发起 |
| G10 | rule JSON 无服务端校验 | 存储型 XSS / 组件注入风险 |
| G11 | `execute/*` 端点无权限码 | 任意登录用户可读取任务表单数据 |
| G12 | 无实例级表单只读接口 | “我发起的”无法展示表单 |
| G13 | `completeTask` 不校验节点表单类型 | 在线表单可绕过字段权限（D8） |
| G14 | 失效操作无引用保护 | 已被发布定义引用的表单可被失效（D9） |

---

## 3. 选型与 POC 闸门

### 3.1 选型对比

| 方案 | antdv-next 兼容 | 设计器能力 | 体积 | 风险 | 结论 |
|---|---|---|---|---|---|
| A：官方 antdv-next 设计器 + 渲染器 | 原生 | 30+ 组件、子表单/分组、校验、多语言 | 设计器 unpacked ≈4.3MB（含 codemirror/marked/js-beautify/vuedraggable/signature_pad/wangeditor） | 生态小、单维护者、依赖声明为 `dependencies` 易双实例 | **首选，过 POC 即采用** |
| B：渲染器 + 自研受限设计器 | 原生 | 10 种字段 + 布局 + JSON | 渲染器 ≈534KB unpacked | 自研成本，复杂布局受限 | **回退** |
| C：Element Plus 设计器 | 冲突 | 成熟 | 大 | 第二套 UI、主题分裂 | 否决 |
| D：ant-design-vue 系 | 冲突 | 中 | 中 | 组件库不同源 | 否决 |
| E：Formily | 无 Vue 设计器 | Schema 强 | 中 | 需自研适配与设计器 | 否决 |

### 3.2 版本与依赖治理

`frontend/admin/pnpm-workspace.yaml`：

```yaml
overrides:
  antdv-next: 'catalog:'
  '@form-create/antdv-next': 'catalog:'

catalog:
  antdv-next: 1.8.2
  '@form-create/antdv-next': 3.3.6
  'form-create-antd-designer-next': 3.5.5
```

约束：

- 两个 form-create 包**精确锁版本**，不写 `^`；升级必须重跑 POC 第 1/3/4 项。
- 设计器把 `@form-create/antdv-next` 与 `antdv-next` 都声明为 `dependencies`，**必须**由 `overrides` 收敛为 catalog 单版本。
- 设计器新增的 `codemirror/marked/js-beautify/vuedraggable/signature_pad` 必须全部落在懒加载设计器 chunk。
- 设计器依赖 `sortablejs@1.14.0`，与宿主 `1.15.7` 不同版本，允许嵌套，但不得让宿主的 `sortablejs` 被设计器复用/提升。

### 3.3 POC 闸门（P0，1 人日）

在 `frontend/admin/src/views/workflow/form/__poc__/` 临时路由验证，通过后删除：

| # | 验证项 | 通过标准 | 失败处置 |
|---|---|---|---|
| 1 | Vite 8.3.8 / rolldown 构建 | dev 与 build 均可加载设计器；CJS/ESM 混用无需全局 polyfill（必要时 `optimizeDeps.include` 已明确） | 直接回退 B |
| 2 | 控件渲染与主题 | 八种基础控件 + 子表单/分组；暗黑/紧凑模式跟随宿主 token | 可降级覆盖 CSS，主题分裂则回退 |
| 3 | rule 可序列化 | `getRule()` 产物 `JSON.stringify` 稳定，无函数/循环；能落入 `{schemaVersion,engine,engineVersion,rule,option}` | 回退 B |
| 4 | 单实例与主题继承 | `node_modules` 仅一份 antdv-next；设计器内部继承宿主 `ConfigProvider` | 直接回退 B |
| 5 | 体积与分包 | 设计器不进首屏；渲染器 async chunk gzip ≤200KB；设计器 async chunk gzip ≤800KB | 超预算先拆包，仍超则回退 B |
| 6 | 安全白名单 | 保存前能拦截 `html/raw/v-html/script/未注册 type/函数字段` | 补校验器后复测 |

**决策规则**：1/3/4 任一失败 → 采用方案 B；2/5/6 失败 → 修复后复测，不直接否决。
**无论 A/B**：§4.5 规则契约、§5.5 校验器、§5.6 字段权限、§5.9 后端测试、P3/P4 全部不变。

---

## 4. 总体设计

### 4.1 分层与数据流

```
┌──────────────────────────── 前端 ────────────────────────────┐
│ 表单库列表 ──> 在线设计器(FcDesigner) ──> rule JSON 校验/包装  │
│      │                                      │                │
│      └── 发布/失效/复制                      ▼                │
│ 流程设计器: 定义级二态 + 节点级三态绑定   POST /workflow/form  │
│      │                                                        │
│ 审批面板: execute/load ──> FormRender ──> execute/handle       │
│ 发起页:   startable ──> FormRender ──> POST /workflow/form/start│
└──────────────────────────────┬────────────────────────────────┘
                               ▼
┌──────────────────────────── 后端 ────────────────────────────┐
│ FlowForm 聚合（草稿/已发布/已失效，不变量内聚）                │
│ FlowFormRepository（分页/写侧/引用检查）                       │
│ WorkflowFormRuleValidator（schema/data 双校验 + 字段提取）     │
│ WarmFlowEngine（start/complete，variables.formData）           │
│ 读模型：表单列表/详情/字段/可发起流程/实例表单                 │
└──────────────────────────────────────────────────────────────┘
```

### 4.2 端到端链路

1. 管理员在“表单库”新建表单（`form_type=0` 内置；`1` 外挂仅登记路径）。
2. 进入设计器拖拽字段，保存 rule JSON（草稿可反复修改）。
3. 预览通过后发布：校验 rule schema → `is_publish=1` → 内容冻结。
4. 流程设计器选择定义级/节点级“在线表单”，`formCustom=Y`，`formPath=<表单 id>`。
5. 发布新的流程定义版本；旧实例继续引用旧定义/旧表单。
6. 用户从“发起流程”页选择可发起定义 → 渲染表单 → `POST /workflow/form/start` → 生成实例与申请任务 → 立即完成申请任务。
7. 审批人打开待办 → `execute/load` 返回表单与数据 → 渲染（按字段权限）→ `execute/handle` 提交。
8. 已办/我发起的/流程实例详情 → 只读表单 + 历史数据。

### 4.3 双轨提交（含服务端防绕过）

| 场景 | 判定 | 加载 | 提交 |
|---|---|---|---|
| 业务表单 | `task.formCustom !== 'Y'` 或解析不到表单 | 现有 `flowInfo` + `flowComponentsMap` | `POST /workflow/task/completeTask` |
| 在线表单 | `task.formCustom === 'Y'` 且 `execute/load` 返回 `form` | `GET /warm-flow/execute/load/{taskId}` | `POST /warm-flow/execute/handle` |
| 已办/只读 | `type in (finish/myself/readonly/admin)` | `execute/hisLoad` / `execute/instance/{instanceId}` | 不提交 |

**强制约束**：

- `ApprovalModal` 通过 `onlineForm` 属性决定提交端点；禁止在 `flow-actions.vue` 内直接判断 `formCustom` 后混用两个 API。
- `CompleteFlowTaskCommandHandler` 入口断言：任务节点解析出在线表单（`ResolveFormId != null`）→ 抛 `DomainException("在线表单节点必须通过办理接口提交表单数据")`，杜绝绕过 `execute/handle` 的字段权限校验（D8）。

### 4.4 表单生命周期与历史稳定

```
草稿(0) ──发布──> 已发布(1) ──失效──> 已失效(9)
  │                  │                  │
  │ 可改内容/删除     │ 不可改/不可删      │ 只读，历史可见
  └──复制──> 新草稿(新版本号)
```

- `flow_definition` 已按 `flowCode` 生成新版本行（`FlowDefinitionRules.NextVersion`，实测）；`flow_instance.DefinitionId` 指向启动时版本。
- 在线表单发布后内容冻结；要改必须复制新版本表单，并让新流程定义版本绑定新表单 id。
- **不需要在实例变量里快照 formContent**：历史稳定性由“定义版本 + 表单不可变”共同保证。
- 删除/失效保护：被任一已发布/已失效流程定义或节点引用、或被任一实例使用过的表单，不允许删除，**也不允许失效**（D9），只能保留。

### 4.5 rule JSON 契约

统一包装，避免直接暴露引擎内部结构：

```json
{
  "schemaVersion": 1,
  "engine": "form-create",
  "engineVersion": "3.3.6",
  "rule": [
    {
      "type": "input",
      "field": "leaveReason",
      "title": "请假事由",
      "props": { "placeholder": "请输入" },
      "validate": [{ "required": true, "message": "请输入请假事由" }]
    }
  ],
  "option": {
    "form": { "labelWidth": 120 },
    "submitBtn": false,
    "resetBtn": false
  }
}
```

- 后端只存字符串（`form_content`），不解析业务语义；但保存/发布时必须通过 `WorkflowFormRuleValidator`。
- 前端 `rule-schema.ts` 负责解析/包装/白名单/字段提取/权限应用；设计器与渲染器共用。
- **设计器边界归一化**（v2.2 补充）：设计器产物里的引擎键不进存储契约——
  - `$required`（`false` / `true` / 提示文案）→ `validate: [{ required: true, message }]`，`false` 直接剔除；
  - `effect` 只取 `required`，`fetch`/`linkage` 等远程数据源与联动本期不支持，丢弃；
  - `_fc_*`、`__fc__`、`key`、`component`、`slot` 等内部键丢弃；
  - 危险键（`hook`/`computed`/`on*`/`html`/`raw`/`script` 等）保留并由校验器报错，不静默放行；
  - 回填设计器时把 `validate` 中的必填规则还原为 `$required` 开关，避免面板出现两条重复必填配置。
- 禁止把 `form-create` 的原始 `{rule, options}` 直接落库。

### 4.6 字段权限契约

存储：`node.ext.FormFieldPermissionEnum = "{\"leaveReason\":\"readonly\",\"amount\":\"hidden\"}"`。

运行时：

1. 后端 `execute/load` / `execute/hisLoad` / 实例只读接口返回 `fieldPermissions`。
2. 前端按 `hidden` 移除节点、`readonly` 置 `disabled`、`editable` 保持默认。
3. 提交前前端剥离 `hidden` 字段。
4. 后端 `execute/handle` 再次按节点权限：
   - `hidden`：从 `formData` 删除；
   - `readonly`：**有历史值**用 `WorkflowVariables.ReadFormData(instance.Variable)` 旧值覆盖；**无历史值（发起/首次办理）按 editable 放行**（D3）；
   - `fieldPermissions` 中不存在于 rule 的键忽略；`formData` 中未在 rule 声明的字段由 `ValidateData` 拒绝。

字段来源：`GET /workflow/form/{id}/fields` 返回 `[{field,title,type,path}]`，供 `FieldPermissionEditor` 下拉选择；仍允许手动输入以兼容子表单/动态字段，保存时对“键不在字段集合”给出提示（D4）。

### 4.7 在线表单发起

- 新增“发起流程”页（`workflow/start/index`），列出 `is_publish=1`、`activity_status=Active`、且绑定了在线表单的定义。
- 用户选择定义 → 渲染表单 → 填写标题（默认 `${formName}-${用户昵称}-${yyyyMMddHHmm}`）→ 提交。
- 后端 `POST /workflow/form/start`：
  1. 校验定义已发布且绑定在线表单；
  2. 解析表单（定义级优先，申请节点回退）；
  3. `WorkflowFormRuleValidator.ValidateData` 校验 formData；
  4. 生成 `businessId = ONLINE-{guid:N}`；
  5. 复用 `WarmFlowEngine.StartAsync`（`Variables.formData` + `BusinessTitle`）；
  6. 取得申请节点任务并 `CompleteAsync`（可选附件/抄送）；
  7. 返回 `{ processInstanceId, taskId }`。
- 业务表单发起路径保持不变，不改造请假等页面。

---

## 5. 后端实施

### 5.1 领域模型 `FlowForm`

文件：`backend/modules/RuoYi.Modules.Workflow/Domain/FlowForm.cs`

新增：

```csharp
public const int Draft = 0;        // 与 WorkflowPublishStatus.Unpublished 同值
public const int Published = 1;
public const int Invalid = 9;

public static FlowForm Create(string formCode, string formName, int formType,
    string? formPath, string? ext, string version = "v1");
public void UpdateBasicInfo(string formName, int formType, string? formPath, string? ext);
public void Publish();
public void Invalidate();
public FlowForm CopyAsNewVersion(string version, string formName);
public bool CanDelete { get; }
```

不变量：

- `formCode` 必填、长度 ≤40、符合 `^[A-Za-z][A-Za-z0-9_]{0,39}$`；`formName` 必填、长度 ≤100。
- `formType=0` 时 `formPath` 必须为空；`formType=1` 时 `formPath` 必填且长度 ≤100。
- `Publish` 仅草稿可调用；`formType=0` 必须有合法 `formContent`；`formType=1` 必须有 `formPath`。
- `SaveContent`、`UpdateBasicInfo` **仅草稿可调用**（`IsPublish != Draft` → `DomainException`，文案沿用“表单已发布，不能修改表单内容”；失效态文案“表单已失效，不能修改表单内容”）——修正 D1。
- `Invalidate` 仅已发布可调用；已被引用时由应用层拒绝（D9）。
- `CanDelete` 仅草稿为真。

### 5.2 仓储端口与实现

文件：`Application/Ports/IFlowFormRepository.cs`、`Persistence/FlowFormRepository.cs`

新增方法：

```csharp
Task<(int Total, IReadOnlyList<FlowForm> Rows)> GetPageAsync(FlowFormQueryBo query, PageQuery page, CancellationToken ct);
Task<bool> FormCodeExistsAsync(string formCode, string version, long? excludeId, CancellationToken ct);
Task AddAsync(FlowForm form, CancellationToken ct);
Task<bool> UpdateAsync(FlowForm form, CancellationToken ct);
Task<int> DeleteDraftsAsync(long[] ids, CancellationToken ct);
Task<bool> HasPublishedReferenceAsync(long formId, CancellationToken ct);
Task<bool> HasInstanceReferenceAsync(long formId, CancellationToken ct);
```

- `HasPublishedReferenceAsync`：`flow_definition` 中 `form_custom='Y' AND form_path=@formId AND is_publish IN (1,9)`，**UNION** `flow_node` 中 `form_custom='Y' AND form_path=@formId` 且其 `definition_id` 属于上述定义集合。
- `HasInstanceReferenceAsync`：引用该表单的定义 id 集合 → `flow_instance.definition_id IN (...)`。
- 分页排序走 `OrderByMapper.Map<FlowForm>(PageRequest.Of(page))`；`del_flag` 过滤与 `TimeProvider` 沿用现有实现。

### 5.3 命令与查询

文件：`Application/FlowFormCommands.cs`（扩展）、`Application/FlowFormQueries.cs`（新增）、`ReadModels/FlowFormQueryHandlers.cs`（新增）

| 类型 | 名称 | 说明 |
|---|---|---|
| Command | `AddFlowFormCommand(FlowFormBo)` | 创建草稿；校验 `(formCode, version)` 唯一 |
| Command | `UpdateFlowFormCommand(FlowFormBo)` | 仅草稿；更新基础信息 |
| Command | `DeleteFlowFormCommand(long[] ids)` | 仅草稿、无引用；逻辑删除 |
| Command | `PublishFlowFormCommand(long id)` | 校验 rule schema 后置 1 |
| Command | `InvalidateFlowFormCommand(long id)` | 被引用则拒绝 |
| Command | `CopyFlowFormCommand(long id)` | 复制草稿，版本号 `v{n+1}`，名称追加“副本” |
| Command | `SaveFormContentCommand` | 复用现有；增加 `WorkflowFormRuleValidator.ValidateSchema` |
| Query | `GetFlowFormPageQuery` | 分页列表，支持名称/编码/类型/状态 |
| Query | `GetFlowFormQuery` | 详情（含内容） |
| Query | `GetFlowFormFieldsQuery` | 解析 rule 返回字段元数据 |
| Query | `GetStartableFormDefinitionsQuery` | 可发起的在线表单流程 |
| Query | `GetInstanceFormQuery` | 实例级只读表单 + formData + 归属校验 |
| Command | `StartOnlineFormFlowCommand(OnlineFormStartBo)` | 发起 + 完成申请任务 |

`StartOnlineFormFlowCommand` **复用** `WarmFlowEngine.StartAsync` 与 `StartFlowCommandHandler` 的“实例 id + 首个任务 id”取法，不新写引擎逻辑。

设计器表单树：`GetWarmFlowDesignQueryHandler` 注入 `IFlowFormRepository`，把 `GetPublishedAsync` 结果映射为 `DefJson.FormPathList`（`{id=表单id字符串, name=表单名称, parentId="0", children=[]}`）。`GET /workflow/form/published` 保留给表单库/其他选择场景复用（返回 `FlowFormVo[]`，与 `TreeVo` 结构不同，见 D7）。

### 5.4 控制器与端点

新增 `Controllers/FlowFormController.cs`（`[OperLog("表单库")]`，路由 `workflow/form`）：

| 方法 | 路由 | 权限 | 说明 |
|---|---|---|---|
| GET | `/workflow/form/list` | `workflow:form:list` | 分页 |
| GET | `/workflow/form/{id:long}` | `workflow:form:query` | 详情 |
| GET | `/workflow/form/{id:long}/content` | `workflow:form:query` | 读取 rule |
| PUT | `/workflow/form/{id:long}/content` | `workflow:form:edit` | 保存草稿 rule |
| GET | `/workflow/form/{id:long}/fields` | `workflow:form:query` | 字段元数据 |
| POST | `/workflow/form` | `workflow:form:add` | 新建 |
| PUT | `/workflow/form` | `workflow:form:edit` | 修改基础信息 |
| DELETE | `/workflow/form/{ids}` | `workflow:form:remove` | 批量删除草稿 |
| PUT | `/workflow/form/publish/{id:long}` | `workflow:form:publish` | 发布 |
| PUT | `/workflow/form/invalid/{id:long}` | `workflow:form:publish` | 失效 |
| POST | `/workflow/form/copy/{id:long}` | `workflow:form:copy` | 复制新版本 |
| GET | `/workflow/form/published` | `workflow:form:list` | 已发布表单（设计器/选择场景） |
| GET | `/workflow/form/startable` | `workflow:task:edit` | 可发起定义 |
| POST | `/workflow/form/start` | `workflow:task:edit` | 发起在线表单流程 |

> 路由顺序：`published`、`startable`、`list` 等静态段必须声明在 `{id:long}` 之前，避免被长整型约束抢占。

运行时端点调整（`WarmFlowDesignerController`）：

| 端点 | 调整 |
|---|---|
| `GET /warm-flow/execute/load/{taskId}` | 补 `[RequirePermission("workflow:task:list")]` |
| `GET /warm-flow/execute/hisLoad/{hisTaskId}` | 补 `[RequirePermission("workflow:task:list")]` |
| `POST /warm-flow/execute/handle` | 补 `[RequirePermission("workflow:task:edit")]`；请求体扩展为 `FlowExecuteHandleBo`（**破坏性变更，同步改前端**） |
| `GET /warm-flow/execute/instance/{instanceId}` | 新增；权限 `workflow:task:list`，并校验“发起人/历史办理人/抄送人”（D2） |
| `GET /warm-flow/form-content/{id}`、`POST /warm-flow/form-content`、`GET /warm-flow/published-form` | **删除**（含 `GetFormContentQuery`、`GetPublishedFormQuery` 与前端封装/单测）；同步更新 ContractTests 基线 |

`FlowExecuteHandleBo`：

```csharp
public class FlowExecuteHandleBo
{
    public Dictionary<string, object?>? FormData { get; set; }
    public string? FileId { get; set; }
    public List<FlowCopyUserBo>? FlowCopyList { get; set; }
    public Dictionary<string, string>? AssigneeMap { get; set; }
    public List<string>? MessageType { get; set; }
    public string? Notice { get; set; }
}
```

命令内部映射到 `FlowCompleteBo`，`formData` 合并进 `Variables[WorkflowVariables.FormData]`，从而保留附件、抄送、下一步办理人能力。

### 5.5 规则校验器

新增 `Application/WorkflowFormRuleValidator.cs`：

```csharp
public static class WorkflowFormRuleValidator
{
    public static void ValidateSchema(string? json);
    public static void ValidateData(string? json, IReadOnlyDictionary<string, object?>? data);
    public static IReadOnlyList<FlowFormFieldVo> ExtractFields(string? json);
}
```

约束：

- 最大 256KB、最大深度 20、最大节点 500。
- `schemaVersion == 1`、`engine == "form-create"`、`rule` 为数组。
- 允许类型：`input/inputNumber/textarea/select/radio/checkbox/date/dateRange/upload/switch/subForm/group/div/row/col/space/title/divider`。
- 允许 rule 键：`type/field/title/value/props/validate/options/children/col/class/className/id/style/display/hidden/control/prefix/suffix/info`（`class`/`id` 为 form-create 原生键，会渲染为 DOM class/id）。
- 禁止键/值：`html/raw/v-html/script/iframe/hook/computed/update/emit/on*`、`props.innerHTML`、`props.dangerouslySetInnerHTML`。
- 字段名：`^[A-Za-z_][A-Za-z0-9_]{0,63}$`，同一层级唯一。
- `ValidateData`：必填校验、未知字段拒绝、类型匹配、数组/数字边界、上传值为合法文件 id 字符串。
- 错误文案中文并带字段路径，例如“字段 leaveReason 不允许使用 html 类型”。

调用点：`SaveFormContentCommand`、`PublishFlowFormCommand`、`StartOnlineFormFlowCommand`、`ExecuteFlowFormCommand`。

### 5.6 字段权限服务端兜底

`ExecuteFlowFormCommandHandler` 增加：

1. 加载任务、定义、节点；
2. `WorkflowFormFieldPermissionConfig.Parse(node)`；
3. `hidden` 字段从 `FormData` 移除；
4. `readonly` 字段：有历史值用 `WorkflowVariables.ReadFormData(instance.Variable)` 旧值覆盖，无历史值放行（D3）；
5. `fieldPermissions` 中出现但 rule 未声明的键忽略；formData 中未知字段由 `ValidateData` 拒绝。

### 5.7 权限与菜单种子

`Install/WorkflowInstallSeedContributor.cs` 在既有段 `1761400000000011500 ~ 1761400000000012000` 内新增（已核对：11670~11678 未被占用）：

| ID | 父级 | 名称 | 类型 | 组件/权限 |
|---|---|---|---|---|
| `...11670` | `WorkflowDirId` | 表单库 | C | `workflow/form/index` / `workflow:form:list` |
| `...11671` | `WorkflowDirId` | 表单设计 | C（隐藏） | `workflow/form/design` / `workflow:form:edit` |
| `...11672` | `...11670` | 表单查询 | F | `workflow:form:query` |
| `...11673` | `...11670` | 表单新增 | F | `workflow:form:add` |
| `...11674` | `...11670` | 表单修改 | F | `workflow:form:edit` |
| `...11675` | `...11670` | 表单删除 | F | `workflow:form:remove` |
| `...11676` | `...11670` | 表单发布/失效 | F | `workflow:form:publish` |
| `...11677` | `...11670` | 表单复制 | F | `workflow:form:copy` |
| `...11678` | `TaskDirId` | 发起流程 | C | `workflow/start/index` / `workflow:task:edit` |

- `SelfServiceMenuIds` 增加 `11678`（发起流程），不增加表单库相关菜单。
- 字典新增 `2104 / wf_form_publish_status`，数据 `2152 未发布 0 / 2153 已发布 1 / 2154 已失效 9`（已核对：2104 与 2152~2154 均空闲）；沿用已有 `wf_form_type`（2150/2151）。
- 同步 `permission-diff` 与 `ContractTests` 权限目录基线；**只允许新增，禁止改写既有码**。
- `SeedPermissionCoverageTests` 双向断言必须保持绿：每个新增 F 按钮码都要有控制器端点使用。

### 5.8 映射与索引

`Persistence/WorkflowEntityMappings.cs` 的 `flow_form` 映射增加：

```csharp
a.Index("idx_flow_form_code", "form_code");
a.Index("idx_flow_form_publish", "is_publish");
```

不新增列；`form_content` 继续 `StringLength(-1)`。应用层校验 `(form_code, version)` 唯一。

### 5.9 后端测试

`backend/tests/RuoYi.Modules.Workflow.Tests`：

- `FlowFormDomainTests`：创建、更新、发布、失效、复制、草稿限定（含**失效态禁改**，D1）、删除保护。
- `WorkflowFormRuleValidatorTests`：合法/非法 schema、超限、禁止键、字段名、必填/未知字段；**读取共享 fixture `workflow-rule-fixture.json`**（D13）。
- `FlowFormCommandTests`：CRUD、发布/失效、引用保护、版本号、失效引用保护（D9）。
- `ExecuteFlowFormCommandTests`：formData 合并、hidden 剥离、readonly 覆盖、**无旧值时 readonly 放行**（D3）、附件/抄送透传。
- `CompleteFlowTaskFormGuardTests`：在线表单节点走 `completeTask` 被拒绝（D8）。
- `StartOnlineFormFlowTests`：businessId 生成、申请任务完成、变量落库。
- `SeedPermissionCoverageTests`：新菜单/按钮/权限码覆盖（沿用现有门禁）。
- 历史稳定性：定义出新版本后，旧实例 `hisLoad` 仍返回旧表单 id（D14）。

`backend/tests/RuoYi.IntegrationTests`：

- `WorkflowEndToEndTests` 增加在线表单链路：表单库 → 发布 → 定义绑定 → 发起 → 审批 → 已办只读。

`backend/tests/RuoYi.ContractTests`：

- 更新 OpenAPI 与 permissions 基线（新增端点/权限码），审查 diff。

---

## 6. 前端实施

### 6.1 依赖与构建

- 在 `pnpm-workspace.yaml` catalog 增加两个 form-create 包，执行 `pnpm install`。
- 设计器只在 `views/workflow/form/design.vue` 中**动态导入**；渲染器只在 `form-render.vue` 中动态导入。
- `build/vite/config/code-split.ts` 新增：

| 分组 | 优先级 | 匹配 |
|---|---|---|
| `form-create-render` | 6 | `@form-create/antdv-next`、`@form-create/core`、`@form-create/utils`、`@form-create/component-subform`、`@form-create/component-antdv-*` |
| `form-create-designer` | 2 | `form-create-antd-designer-next`、`codemirror`、`marked`、`js-beautify`、`vuedraggable`、`signature_pad` |

- `antdv-next` 继续由 `antdv-vendor`（优先级 47）claim，设计器不会把 UI 库拉进自己的 chunk。
- 预算：首屏 JS 增量 0；渲染器 async chunk gzip ≤200KB；设计器 async chunk gzip ≤800KB。
- 若 rolldown 对 CJS 依赖报错，优先 `optimizeDeps.include`，不引入全局 polyfill。

### 6.2 文件落位

```
src/api/workflow/form/
  index.ts                 # CRUD/发布/字段/可发起/发起
  model.d.ts               # FlowFormVo/FlowFormBo/FlowFormFieldVo/StartableDefinitionVo
src/views/workflow/form/
  index.vue                # 表单库列表
  design.vue               # 在线设计器
  components/
    FormDesignerToolbar.vue
    FormJsonDialog.vue     # json-editor-vue 高级模式
    FormPreviewDialog.vue
    rule-schema.ts         # 解析/包装/校验/字段提取/权限应用
src/views/workflow/components/
  online-form-panel.vue    # 审批端表单容器（加载/错误/只读）
  form-render.vue          # 通用渲染器
src/views/workflow/start/
  index.vue                # 发起流程
```

### 6.3 表单库列表 `form/index.vue`

- VxeGrid 列：表单名称、编码、类型（`wf_form_type`）、版本、状态（`wf_form_publish_status`）、更新时间、操作。
- 搜索：名称、编码、类型、状态。
- 操作：设计/查看、发布、失效、复制、删除、导出 JSON。
- 按钮使用 `v-access:code`；已发布行只显示“查看/复制/失效”，草稿行显示“设计/发布/删除”。

### 6.4 在线设计器 `form/design.vue`

- `FcDesigner` 通过 `defineAsyncComponent` 加载；页面加载前显示骨架屏。
- 顶栏：返回、表单名称/编码（只读展示）、保存草稿、预览、发布、JSON 模式、复制新版本。
- 设计器配置：只暴露白名单组件；未注册组件即使出现在 rule 中也不会渲染。
- 保存：`getRule()/getOption()` → `rule-schema.ts` 包装/校验 → `PUT /workflow/form/{id}/content`。
- 发布：先保存，再 `PUT /workflow/form/publish/{id}`；发布失败保留草稿。
- 已发布：设计器只读；主按钮变为“复制新版本”。
- 离开守卫：有未保存改动时 `onBeforeRouteLeave` + `onbeforeunload` 双提示。
- JSON 模式：`json-editor-vue` 编辑完整包装对象，保存前必须通过同一校验器。

### 6.5 规则工具 `rule-schema.ts`

```ts
export interface FormRuleSchema {
  schemaVersion: 1;
  engine: 'form-create';
  engineVersion: string;
  rule: unknown[];
  option: Record<string, unknown>;
}

export function parseFormRule(content?: null | string): FormRuleSchema;
export function stringifyFormRule(schema: FormRuleSchema): string;
export function validateFormRule(schema: FormRuleSchema): string[];
/** 设计器产物 → 存储契约：$required/effect/内部键归一化 */
export function normalizeFormRule(schema: FormRuleSchema): FormRuleSchema;
/** 存储契约 → 设计器：validate 中的必填规则还原为 $required 开关 */
export function toDesignerRule(schema: FormRuleSchema): FormRuleSchema;
export function extractFormFields(schema: FormRuleSchema): FormFieldMeta[];
export function applyFieldPermissions(
  schema: FormRuleSchema,
  permissions?: Record<string, 'editable' | 'hidden' | 'readonly'>,
): FormRuleSchema;
```

- 与后端 `WorkflowFormRuleValidator` 保持同样的类型/键/限制，并共用 §5.9 的 fixture 样例（D13）。
- `applyFieldPermissions` 只做浅拷贝 + 节点级 `display/props.disabled`，不改变原始 rule。
- 字段提取递归 `children`，路径用 `parent.child`；本期 UI 只展示顶层字段，子表单字段作为高级输入。

### 6.6 渲染器 `form-render.vue`

Props：

```ts
interface Props {
  content: string;                 // 包装后的 rule JSON
  modelValue?: Record<string, any>;
  disabled?: boolean;
  fieldPermissions?: Record<string, 'editable' | 'hidden' | 'readonly'>;
}
```

暴露：

```ts
defineExpose({
  validate(): Promise<boolean>;
  getData(): Record<string, any>;
  setData(data: Record<string, any>): void;
  reset(): void;
});
```

实现要点：

- 使用 `@form-create/antdv-next` 的 `formCreate.create` 在 `onMounted` 创建实例，`onBeforeUnmount` `destroy`。
- `option` 强制 `submitBtn=false`、`resetBtn=false`；布局从包装对象的 `option.form` 读取。
- `disabled` 时整体禁用；字段权限按 `hidden` → `display=false`、`readonly` → `props.disabled=true`。
- 不注册 `html/raw/wangeditor`；上传只注册项目现有上传适配器（OSS fileId）。
- 渲染失败（JSON 非法/未知组件）显示明确错误与“查看原始 JSON”，不白屏。
- 不执行任何函数、表达式或 `eval`。

### 6.7 审批端接入

**`approval-panel.vue`**

- 新增 `onlineFormRef`、`onlineFormState`（loading/error/form/data/permissions）。
- `handleLoadInfo` 中：
  - `type === 'approve'` 且 `task.formCustom === 'Y'` → `executeLoad(task.id)`；
  - `type === 'finish' | 'readonly'` 且 `task.formCustom === 'Y'` → `executeHisLoad(task.id)`；
  - `type === 'myself'` 且 `task.formCustom === 'Y'` → `executeInstance(task.instanceId)`。
- 将 `onlineFormRef` 与状态传给 `ApprovalDetails` 和 `FlowActions`。
- 加载失败展示重试按钮，不静默空态。

**`approval-details.vue`**

- `task.formCustom === 'Y'` 时渲染 `<OnlineFormPanel>`，不再显示“在线表单尚未启用”。
- `OnlineFormPanel` 内部使用 `FormRender`；只读类型传 `disabled`。
- 业务表单分支保持不变。

**`flow-actions.vue` / `approval-modal.vue`**

- `FlowActions` 增加 `onlineForm?: OnlineFormApi` 属性，透传给 `ApprovalModal`。
- `ApprovalModal`：
  - 有 `onlineForm`：提交前 `await onlineForm.validate()`，然后 `executeHandle({taskId, skipType:'PASS', message}, { formData, fileId, flowCopyList, assigneeMap, messageType })`。
  - 无 `onlineForm`：保持 `completeTask`。
  - 附件、抄送、下一步办理人、审批意见全部保留。
- 驳回/终止/转办/加签等仍走现有任务 API，不上传表单数据。

**`apply-modal.vue`**

- 不改造为在线表单发起入口；在线表单统一走新的 `/workflow/start` 页面。
- 业务表单发起流程保持不变。

### 6.8 流程设计器绑定

**定义级**（`FlowPropertiesPanel.vue` / `FlowAdvancedPanel.vue`）

- 表单绑定为二态：`N` 业务表单（输入路由） / `Y` 在线表单（`TreeSelect` 选择已发布表单）。
- 在线表单选项来自 `query-def` 返回的 `FormPathList`（后端由已发布表单构建），或兜底请求 `GET /workflow/form/published`。
- 校验：`Y` + 空 `formPath` → 设计器问题面板报错；`formPath` 必须是已发布表单 id。

**节点级**（`ApprovalNodePanel.vue`）

- 高级设置中的“审批表单路径”改为三态：
  - 跟随流程（`formCustom` 为空）；
  - 业务表单（`N` + 路由输入）；
  - 在线表单（`Y` + 表单选择）。
- `ApprovalStep.formCustom` 类型改为 `'' | 'N' | 'Y'`；`serialize.ts` 对空值不写 `formCustom`，保证后端 `ResolveFormId` 的定义级回退生效。定义级仍为 `'N' | 'Y'` 二态。
- 增加单测：节点空值 + 定义 `Y` → 序列化后节点无 `formCustom`；节点 `N` → 不回退定义表单。

**字段权限**（`ApprovalNodePanel.vue` / `FieldPermissionEditor.vue` / `FormPermissionPanel.vue`）

- 选中在线表单后，通过 `GET /workflow/form/{id}/fields` 获取字段选项，传给 `FieldPermissionEditor`。
- `FieldPermissionEditor` 的字段输入改为 `AutoComplete`：既可选择字段，也可手填（兼容子表单/动态字段）。
- 删除 `FormPermissionPanel.vue` 的“字段级权限需在线表单支持，本期不提供”提示。
- 保存仍写 `node.ext.FormFieldPermissionEnum`，沿用 `buildFieldPermissionMap`。

### 6.9 发起流程页 `start/index.vue`

- 左/上：可发起定义列表（名称、分类、表单名称、版本）。
- 右侧：`FormRender` + 标题输入 + “发起”按钮。
- 提交：`POST /workflow/form/start`，成功后跳转“我的任务/我发起的”并提示。
- 无可用定义时显示空态：“当前没有绑定在线表单且已发布的流程”。
- 业务表单流程不在此页出现。

### 6.10 前端测试

- `rule-schema.test.ts`：包装/解析/校验/字段提取/权限应用；读取共享 fixture（D13）。
- `form-render.test.ts`：渲染、disabled、validate/getData、非法 JSON 错误态。
- `approval-submit.test.ts`：`formCustom=N` 调 `completeTask`；`formCustom=Y` 调 `executeHandle`；参数包含 formData/fileId/flowCopyList。
- `designer-form-binding.test.ts`：三态 `formCustom` 序列化与回退。
- `start.test.ts`：可发起列表、提交、错误提示。

---

## 7. 安全设计

| 风险 | 控制 |
|---|---|
| 存储型 XSS | 白名单类型/键；禁止 `html/raw/v-html/script/iframe`；标签/标题按文本渲染，不用 `v-html` |
| 组件注入 | 渲染器只注册白名单组件；未知 type 直接报错 |
| 表达式执行 | 禁止 `hook/computed/update/emit/on*`；不执行任何函数 |
| 超大 JSON | 256KB、深度 20、节点 500 限制 |
| 字段权限绕过 | 前端剥离 + `execute/handle` 服务端剥离/覆盖 + `completeTask` 拒绝在线表单节点（D8） |
| 非法上传 | 只允许 OSS fileId 字符串；服务端校验文件归属与类型 |
| 未授权读取 | `execute/*` 补 `workflow:task:list/edit`；实例只读接口校验归属（D2） |
| 删除破坏历史 | 已发布/被引用表单禁止删除**与失效**（D9） |
| 规则版本漂移 | `schemaVersion + engineVersion` 包装；升级必须迁移/重跑 POC |

---

## 8. 性能与分包

- 设计器、渲染器全部异步导入，首屏零增量。
- `form-create-render` 与 `form-create-designer` 分离，审批页不下载设计器依赖。
- `antdv-next` 单实例由 `overrides` 保证；禁止在设计器 chunk 中重复打包。
- 表单列表与已发布表单树做前端缓存（一次请求，切换节点复用）。
- `execute/load` 返回完整内容，不做二次请求；字段元数据仅在设计器按需加载。
- 分包预算纳入人工检查：`vite build` 输出中记录 chunk 体积，超预算需说明。

---

## 9. 测试与验收

### 9.1 门禁矩阵

| 层 | 命令/用例 | 通过标准 |
|---|---|---|
| 构建 | `dotnet build RuoYi.Net.slnx` | 0 error |
| 架构 | `dotnet test tests/RuoYi.ArchTests` | 全绿（含种子/权限/配置门禁） |
| 契约 | `dotnet test tests/RuoYi.ContractTests` | 全绿；新端点/权限基线已审查（只新增） |
| 单元 | `dotnet test tests/RuoYi.UnitTests` | 全绿 |
| 工作流 | `dotnet test tests/RuoYi.Modules.Workflow.Tests` | 全绿（新增用例） |
| 离线集成 | `dotnet test tests/RuoYi.IntegrationTests` 离线子集 | 全绿（含在线表单 E2E） |
| 前端 | `pnpm lint` / `pnpm typecheck` / `pnpm test:unit` | 0 error / 全绿 |
| 构建 | `pnpm build` | 成功；chunk 预算达标 |

### 9.2 E2E 场景

1. 新建草稿 → 保存 rule → 发布 → 列表状态为已发布。
2. 已发布表单设计器只读；复制新版本后版本号递增。
3. 流程定义绑定在线表单 → 发布 → 设计器表单树出现该表单。
4. 发起页选择流程 → 填表 → 提交 → 生成实例与申请任务。
5. 审批人打开待办 → 表单回显 → 修改 → 通过 → 流程流转。
6. 字段权限：`hidden` 字段不显示且不落库；`readonly` 字段不可改且服务端覆盖；发起时 `readonly` 按可编辑放行。
7. 已办/我发起的/实例详情只读展示历史数据。
8. 非法 rule（含 `html`/未知类型/超大）保存被拒，文案定位字段。
9. 表单被已发布定义引用时失效/删除被拒。
10. 定义出新版本后，旧实例仍展示旧表单（历史稳定）。
11. 在线表单节点调用 `completeTask` 被拒（防绕过）。

### 9.3 人工走查

- 暗黑/紧凑模式、窄屏、弹窗内表单布局。
- 设计器拖拽、撤销/重做、JSON 模式往返。
- 审批弹窗附件/抄送/下一步办理人与在线表单共存。
- 空态、加载态、错误态、无权限态。

---

## 10. 任务拆分

| ID | 阶段 | 任务 | 主要文件 | 人日 | 依赖 | 验收 |
|---|---|---|---|---|---|---|
| WF-F01 | P0 | POC 六项 | `views/workflow/form/__poc__` | 1.0 | — | 闸门表回填 |
| WF-F02 | P1 | `FlowForm` 领域行为（草稿限定/失效态禁改） | `Domain/FlowForm.cs` | 0.5 | F01 | 领域单测 |
| WF-F03 | P1 | 仓储分页/写侧/引用检查 | `Application/Ports/IFlowFormRepository.cs`、`Persistence/FlowFormRepository.cs` | 0.6 | F02 | 仓储测试 |
| WF-F04 | P1 | 命令/查询/校验器/共享 fixture | `Application/FlowFormCommands.cs`、`FlowFormQueries.cs`、`WorkflowFormRuleValidator.cs` | 0.8 | F03 | 命令/校验测试 |
| WF-F05 | P1 | 控制器/权限/端点调整/旧端点删除 | `Controllers/FlowFormController.cs`、`WarmFlowDesignerController.cs` | 0.4 | F04 | ContractTests |
| WF-F06 | P1 | 种子/映射/门禁基线 | `Install/WorkflowInstallSeedContributor.cs`、`WorkflowEntityMappings.cs`、ContractTests 基线 | 0.2 | F05 | Arch/Contract 绿 |
| WF-F07 | P2 | 前端 API/模型 | `api/workflow/form/*` | 0.3 | F06 | 单测 |
| WF-F08 | P2 | 表单库列表 | `views/workflow/form/index.vue` | 0.6 | F07 | 页面走查 |
| WF-F09 | P2 | 在线设计器 | `views/workflow/form/design.vue`、`components/*` | 1.2 | F07 | 保存/发布/复制 |
| WF-F10 | P2 | 规则工具与渲染器 | `rule-schema.ts`、`form-render.vue` | 0.4 | F07 | 单测 + fixture |
| WF-F11 | P3 | 审批面板接入 | `approval-panel.vue`、`approval-details.vue`、`online-form-panel.vue` | 1.0 | F10 | 待办/已办 |
| WF-F12 | P3 | 提交路径分流 + 服务端防绕过 | `flow-actions.vue`、`approval-modal.vue`、`CompleteFlowTaskCommandHandler` | 0.8 | F11 | 两条路径单测 |
| WF-F13 | P3 | 实例只读/历史 | `GetInstanceFormQuery`、`approval-panel.vue` | 0.7 | F11 | 我发起的/已完成 |
| WF-F14 | P4 | 定义/节点表单绑定 + `FormPathList` 填充 | `FlowPropertiesPanel.vue`、`FlowAdvancedPanel.vue`、`ApprovalNodePanel.vue`、`serialize.ts`、`GetDesignerDefinitionQueryHandler.cs` | 0.7 | F05 | 序列化单测 + 表单树可见 |
| WF-F15 | P4 | 字段权限字段来源 | `FieldPermissionEditor.vue`、`FormPermissionPanel.vue` | 0.4 | F14 | 权限 E2E |
| WF-F16 | P4 | 发起流程页 | `views/workflow/start/index.vue`、`StartOnlineFormFlowCommand` | 0.4 | F05 | 发起 E2E |
| WF-F17 | P5 | 安全加固 | 前后端校验器、上传适配 | 0.5 | F12/F15 | 安全用例 |
| WF-F18 | P5 | 门禁/基线/文档 | ContractTests 基线、权限基线、本文档回填 | 0.5 | 全部 | 全绿 |

**关键路径**：F01 → F02/F03/F04/F05/F06 → F07/F10 → F11/F12 → F14/F15/F16 → F17/F18。

---

## 11. 风险与回退

| 风险 | 触发信号 | 影响 | 缓解/回退 |
|---|---|---|---|
| Vite 8/rolldown 无法消费设计器 | POC 第 1 项失败 | 设计器不可用 | 回退方案 B（渲染器不变） |
| 设计器维护停滞 | 半年无更新/关键缺陷 | 功能受限 | 精确锁版本 + 封装层；必要时切 B |
| 设计器 chunk 过大 | gzip >800KB | 页面加载慢 | 懒加载、拆 codemirror/编辑器；仍超则 B |
| 主题分裂 | 设计器控件不跟随主题 | UI 不一致 | POC 第 4 项；失败回退 B |
| antdv-next 双实例 | `node_modules` 出现两份 | 主题/样式重复 | `overrides` 收敛；POC 第 4 项 |
| rule 白名单绕过 | 非法节点落库 | XSS/注入 | 四入口校验 + 渲染器白名单 + 安全用例 |
| 字段权限被绕过 | 请求体含 hidden 字段 / 走 completeTask | 数据泄露 | 服务端剥离 + readonly 覆盖 + completeTask 拒绝 + E2E |
| 发布后改表单 | 历史展示变化 | 审计不一致 | 发布即冻结 + 复制新版本 + 引用保护 |
| 三态 `formCustom` 改错 | 节点误回退/误用业务表单 | 表单错乱 | 类型改 `''/N/Y` + 序列化单测 + E2E |
| 契约/权限基线漂移 | ContractTests 红 | 无法交付 | 只允许新增；人工审查 diff |
| 在线表单发起重复实例 | businessId 冲突 | 数据重复 | 后端生成 `ONLINE-{guid}`；实例表唯一约束保证 |

---

## 12. 附录

### A. 端点清单（新增/调整）

| 方法 | 路径 | 权限 |
|---|---|---|
| GET | `/workflow/form/list` | `workflow:form:list` |
| GET | `/workflow/form/{id:long}` | `workflow:form:query` |
| GET | `/workflow/form/{id:long}/content` | `workflow:form:query` |
| PUT | `/workflow/form/{id:long}/content` | `workflow:form:edit` |
| GET | `/workflow/form/{id:long}/fields` | `workflow:form:query` |
| POST | `/workflow/form` | `workflow:form:add` |
| PUT | `/workflow/form` | `workflow:form:edit` |
| DELETE | `/workflow/form/{ids}` | `workflow:form:remove` |
| PUT | `/workflow/form/publish/{id:long}` | `workflow:form:publish` |
| PUT | `/workflow/form/invalid/{id:long}` | `workflow:form:publish` |
| POST | `/workflow/form/copy/{id:long}` | `workflow:form:copy` |
| GET | `/workflow/form/published` | `workflow:form:list` |
| GET | `/workflow/form/startable` | `workflow:task:edit` |
| POST | `/workflow/form/start` | `workflow:task:edit` |
| GET | `/warm-flow/execute/load/{taskId}` | `workflow:task:list` |
| GET | `/warm-flow/execute/hisLoad/{hisTaskId}` | `workflow:task:list` |
| POST | `/warm-flow/execute/handle` | `workflow:task:edit` |
| GET | `/warm-flow/execute/instance/{instanceId}` | `workflow:task:list`（含归属校验） |

### B. 菜单/权限 ID

| ID | 类型 | 名称/权限 |
|---|---|---|
| `1761400000000011670` | 菜单 | 表单库 / `workflow:form:list` |
| `1761400000000011671` | 菜单（隐藏） | 表单设计 / `workflow:form:edit` |
| `1761400000000011672` | 按钮 | `workflow:form:query` |
| `1761400000000011673` | 按钮 | `workflow:form:add` |
| `1761400000000011674` | 按钮 | `workflow:form:edit` |
| `1761400000000011675` | 按钮 | `workflow:form:remove` |
| `1761400000000011676` | 按钮 | `workflow:form:publish` |
| `1761400000000011677` | 按钮 | `workflow:form:copy` |
| `1761400000000011678` | 菜单 | 发起流程 / `workflow:task:edit` |
| `2104` | 字典类型 | `wf_form_publish_status` |
| `2152/2153/2154` | 字典数据 | 未发布 0 / 已发布 1 / 已失效 9 |

### C. 主要文件变更清单

**后端**

- `Domain/FlowForm.cs`
- `Application/Ports/IFlowFormRepository.cs`
- `Persistence/FlowFormRepository.cs`
- `Persistence/WorkflowEntityMappings.cs`
- `Application/FlowFormCommands.cs`
- `Application/FlowFormQueries.cs`（新增）
- `Application/WorkflowFormRuleValidator.cs`（新增）
- `Application/WorkflowFormFieldPermissionConfig.cs`（复用）
- `Application/FlowEngineCommands.cs`（`completeTask` 在线表单守卫）
- `ReadModels/FlowFormQueryHandlers.cs`（新增）
- `ReadModels/GetDesignerDefinitionQueryHandler.cs`（`FormPathList` 填充；删除 `GetFormContentQuery`/`GetPublishedFormQuery`）
- `Controllers/FlowFormController.cs`（新增）
- `Controllers/WarmFlowDesignerController.cs`
- `Dtos/FlowFormDtos.cs`（新增，`FlowFormVo`/`FlowFormContentBo` 迁移到此）
- `Dtos/WarmFlowDesignerDtos.cs`（删除重复 `FlowFormVo`/`FlowFormContentBo`，保留 `FlowExecuteVo` 并补字段）
- `Dtos/FlowEngineDtos.cs`（`FlowExecuteHandleBo`）
- `Install/WorkflowInstallSeedContributor.cs`
- `tests/RuoYi.Modules.Workflow.Tests/*`（新增用例 + `workflow-rule-fixture.json`）
- `tests/RuoYi.ContractTests/Baselines/*`（更新）

**前端**

- `pnpm-workspace.yaml`
- `build/vite/config/code-split.ts`
- `src/api/workflow/form/index.ts`、`model.d.ts`（新增）
- `src/api/workflow/designer/index.ts`（删除 form-content/published-form 封装；`executeHandle` 改包装体）
- `src/api/workflow/designer/model.d.ts`（补 `fieldPermissions/nodeKind`）
- `src/views/workflow/form/index.vue`、`design.vue`（新增）
- `src/views/workflow/form/components/*`（新增）
- `src/views/workflow/components/form-render.vue`、`online-form-panel.vue`（新增）
- `src/views/workflow/components/approval-panel.vue`、`approval-details.vue`、`actions/flow-actions.vue`、`approval-modal.vue`
- `src/views/workflow/components/designer/mimic/panels/FlowPropertiesPanel.vue`、`FlowAdvancedPanel.vue`、`ApprovalNodePanel.vue`、`FieldPermissionEditor.vue`、`FormPermissionPanel.vue`
- `src/views/workflow/components/designer/mimic/model/types.ts`、`serialize.ts`
- `src/views/workflow/start/index.vue`（新增）

### D. 验收口径

- 表单库可完成“新建 → 设计 → 保存 → 发布 → 失效 → 复制”闭环。
- 在线表单流程可完成“发起 → 审批 → 已办 → 只读详情”闭环。
- 业务表单流程零回归（请假示例全链路）。
- 已发布表单不可改；被引用表单不可删/不可失效；历史实例展示稳定。
- 安全用例全部通过；ContractTests / ArchTests / Workflow.Tests / 前端三件套全绿。

---

## 13. 实施进展（2026-11-21）

### 13.1 P0 POC 结果

| # | 验证项 | 结果 | 证据 |
|---|---|---|---|
| 1 | Vite 8.3.8 / rolldown 构建 | **通过** | `pnpm build` 成功；设计器作为独立异步 chunk 产出 |
| 2 | 控件渲染与主题 | **部分通过（待人工走查）** | 构建与类型检查通过；暗黑/紧凑模式需浏览器人工确认 |
| 3 | rule 可序列化 | **通过** | `rule-schema` 单测：包装往返、字段提取、白名单拒绝 |
| 4 | 单实例与主题继承 | **通过（依赖层）** | `overrides` 收敛后 `.pnpm` 仅一份 `antdv-next@1.8.2`；设计器无嵌套副本 |
| 5 | 体积与分包 | **通过** | `form-create-render` 137.4KB raw / **44.8KB gzip**；`form-create-designer` 1092KB raw / **337.8KB gzip**；首屏零增量 |
| 6 | 安全白名单 | **通过** | 前后端校验器 + 单测覆盖 `html/unknown type/on*/innerHTML` |

> 纠正一处实现期发现的坑：`@form-create/antdv-next` 的模块 id 含 `antdv-next`，会被 `antdv-vendor`（优先级 47）抢先归组，导致渲染器被钉进首屏（实测 antdv-vendor 从 1959.9KB 膨胀到 2098.2KB）。已在 `code-split.ts` 增加 `matchFormCreateChunk` 排除，分包恢复。

### 13.2 已完成

- **后端**
  - `FlowForm` 生命周期行为（创建/改基础信息/发布/失效/复制）与草稿限定，修正“失效态可改内容”。
  - 仓储分页/写侧/引用检查；`flow_form` 增加 `form_code`、`is_publish` 索引。
  - `WorkflowFormRuleValidator`（schema + data + 字段提取 + 字段权限应用）。
  - 表单库命令/查询/读模型；实例只读表单含参与人归属校验。
  - `FlowFormController` 14 个端点；`execute/*` 补权限码；请求体改为 `FlowExecuteHandleBo`。
  - `completeTask` 拒绝在线表单节点（防字段权限绕过）。
  - 删除 `/warm-flow/form-content`、`/warm-flow/published-form` 及对应 Query；DTO 去重到 `FlowFormDtos.cs`。
  - 菜单 `11670~11678`、字典 `2104` 与数据 `2152~2154`；契约/权限基线已更新。
- **前端**
  - `api/workflow/form`（列表/详情/字段/发布/失效/复制/可发起/发起）。
  - 表单库列表、在线设计器（`FcDesigner` + JSON 模式 + 离开守卫）、通用渲染器。
  - 审批面板在线表单加载（待办/已办/我发起的/全部待办）、提交分流与 `executeHandle` 包装体。
  - 定义级二态、节点级三态表单绑定；字段权限字段下拉。
  - 发起流程页；`code-split` 新增 render/designer 分组。

### 13.3 真实环境端到端验证（SQLite + 本地 Redis）

以 `FreeSql__Provider=Sqlite` + 本地 Redis 启动 API 与前端 dev，跑通「表单库 → 定义绑定 → 发起 → 审批 → 已办 → 引用保护」：

| 范围 | 结果 | 证据 |
|---|---|---|
| 后端 API 全链路 | **34/34 PASS** | 表单 CRUD/发布/失效/复制、非法 rule 拒绝、必填/未知字段拒绝、`completeTask` 防绕过、字段权限覆盖（readonly 旧值覆盖 / hidden 剥离）、实例只读参与人校验、引用保护 |
| 前端发起页 | **PASS** | 在线表单渲染出 事由/天数/内部备注，无 `Failed to resolve component`；填写后发起成功并按新路由跳到 `/task/taskWaiting` |
| 前端审批 | **PASS** | 待办面板加载在线表单，`readonly` 字段禁用；「通过」提交返回“操作成功”，待办数递减 |
| 前端已办 | **PASS** | 已办记录表单整体只读（3 个控件全禁用），不出现审批按钮 |
| 表单库 / 设计器 | **PASS** | 表单库列表正常；设计器回填已发布表单，画布渲染 3 个真实字段（非设计器演示内容） |

验证中发现并已修复：

1. **渲染器/设计器组件解析失败**：`form-create` 通过 `resolveComponent('aInput')` 解析 antdv 组件，而 `formCreate.create()` 会新建独立 Vue 应用、设计器画布则走宿主应用；两处都未注册 antdv，导致表单区空白并报 `Failed to resolve component`。新增 `components/form-runtime.ts` 统一幂等注册（`formCreate.useApp` + 宿主 `app.use`），并顺带消除重复注册告警。
2. **审批提交雪花 id 精度丢失**：`approval-modal.vue` 用 `Number(data.taskId)` 传任务 id，超过 `Number.MAX_SAFE_INTEGER` 后被舍入，后端返回“任务不存在或已办理!”。改为按字符串透传（`ExecuteHandleQuery.taskId: string`）。
3. **设计器表单 id 精度丢失**：`form/design.vue` 的 `Number(route.query.id)` 同样舍入，打开表单详情失败、设计器显示“未发布”。改为字符串。
4. **发起成功跳转路由错误**：硬编码 `/workflow/task/taskWaiting`，实际待办路由为 `/task/taskWaiting`。

非本功能缺陷（未处理）：antd `labelAlign=left|right` 弃用告警、第三方设计器内部的 `a-form-item-rest` / `ADropdown trigger="click"` 告警；测试库 `admin.nickName` 显示 `???` 系早期安装脚本以非 UTF-8 发送请求体所致，与功能无关。

### 13.4 尚需人工确认

- 设计器控件在暗黑/紧凑模式下的视觉一致性（POC #2）。
- 审批弹窗内“在线表单 + 附件 + 抄送 + 下一步办理人”组合的交互走查。

