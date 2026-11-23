# 工作流与表单整合缺陷修复及功能完善方案

- 版本：**v1.0（2026-11-23）**
- 定位：承接 `workflow-form-feature-completion-plan.md`（v2.1，表单库/设计器/运行时/发起已交付）与 `workflow-dingtalk-refactor-plan.md`（钉钉式设计器），只处理**交付后整合层的缺陷**与**与钉钉“表单中心 + 审批中心 + 数据中心”集中层面的能力差距**，不重复已交付内容。
- 前置约束（继承既有方案）：**项目尚未发布，不保留兼容层、不做双写灰度、不做新旧端点并存**；旧逻辑一次改到位，演示数据允许重建。
- 事实基线：后端 .NET 10 模块纵向切片（Domain/Dtos/Application/Persistence/ReadModels/Controllers）+ CQRS + FreeSql CodeFirst；前端 antdv-next 1.8.2 + Vue 3.5 + Vite 8 + alova + vxe-table；工作流 12 表 + `flow_form` 已上线。

---

## 0. 一页结论

| 视角 | 结论 |
|---|---|
| 产品经理 | 表单能建、能发、能审批，但**不是一个可管理的资产**：不能分类、不能查引用、不能看数据、不能升级迁移；发起与审批停留在“能跑通”，离钉钉的“中心化”差三个层级。建议按 R0→R3 四批推进，R0 先止血。 |
| 系统架构师 | 底座（契约包装 + 双端白名单 + 字段权限 + 引擎变量）方向正确，**不需要重构**。核心缺失是“绑定解析没有唯一入口”“表单没有单据模型”“字段权限模型过窄”，均为可局部替换的收敛型改动。 |
| 交付节奏 | R0 缺陷修复 1.5 人周（可立即开工、无模型变更）；R1 资产化 2.5 人周；R2 数据层 2.5 人周；R3 表单能力 3 人周。明细合计 **31.6 人日**，含联调/走查/门禁缓冲约 **9.5 人周**（单人），两人并行约 5 周。 |

**必须先做的一件事**：`R0-01 绑定解析收敛`。它是唯一会稳定产出“用户填了 20 个字段、提交被拒/校验被绕过”的正确性缺陷，改动集中在 1 个新领域服务 + 5 个调用点。

---

## 1. 范围与基线

### 1.1 已交付、本方案不再改造

| 能力 | 现状 | 结论 |
|---|---|---|
| 表单库 CRUD / 发布 / 失效 / 复制 | `FlowForm` 聚合 + `FlowFormController` 14 端点 | 保留，仅补“引用清单/分类/唯一约束” |
| 在线设计器 + JSON 模式 | `FcDesigner` + `rule-schema.ts` | 保留，仅补“面板与白名单对齐/联动声明” |
| 运行时渲染 | `form-render.vue` + `form-runtime.ts` | 保留，仅补“组件扩展/权限四态” |
| 字段权限服务端兜底 | `node.ext.FormFieldPermissionEnum` + `ApplyFieldPermissions` | 保留，扩为四态 + path 键 |
| 双轨提交与防绕过 | 在线表单节点拒绝 `completeTask`（D8） | 保留，扩到驳回/退回动作 |
| 发起页 | `workflow/start/index` + `POST /workflow/form/start` | 保留，做体验改版 |
| 契约门禁 | `workflow-rule-fixture.json` + 双端校验器 | 保留，扩展为“控件清单即 fixture” |

### 1.2 本方案边界

**做**：绑定解析收敛、审批动作表单一致性、字段权限模型升级、设计器面板对齐、表单分类与引用、版本升级向导、单据与数据页（含导出与数据权限）、字段变更留痕、发起/审批体验、控件与声明式联动扩展。

**不做**（明确排除，避免范围蔓延）：

- 不引入第二套表单引擎，不替换 form-create，不放开脚本/表达式执行。
- 不做“无流程的独立数据填报表单”（钉钉的“表单数据”独立应用）；本期单据必须挂在流程实例上。
- 不做移动端独立包，只做渲染器的响应式适配预留。
- 不做跨库 JSON 字段级索引/BI 看板；数据页只提供“单号/标题/提交人/时间 + 关键字 LIKE”。
- 不做表单模板市场、跨环境导入导出（R3 之后另议）。

### 1.3 审查方法与证据口径

逐文件核对 `backend/modules/RuoYi.Modules.Workflow` 与 `frontend/admin/src/views/workflow`（含 `components/designer`、`form`、`task`、`start`、`processInstance`），所有问题均标注可复现的文件位置，不采用推测结论。下文编号 `I-xx` 可在任务表中直接引用。

---

## 2. 缺陷与差距清单

### 2.1 P0：正确性缺陷（会产生脏数据、误判或空页面）

| 编号 | 问题 | 证据 | 影响 | 根因 |
|---|---|---|---|---|
| I-01 | **发起列表与发起动作解析表单的顺序相反**：`startable` 定义级优先，`start` 申请节点优先 | `ReadModels/FlowFormQueryHandlers.cs:126-152`；`Application/FlowFormCommands.cs:382-395` | 列表按 A 表单渲染、后端按 B 表单校验 → `字段 xxx 未在表单中声明，拒绝提交`；或校验口径不一致导致静默放过 | 解析规则在两处各写一遍，且注释互相矛盾（一处称“设计器会把定义级写到申请节点”，一处称“定义级优先”） |
| I-02 | **审批只有“通过”携带表单**，驳回/退回/转办不带 | `components/approval-modal.vue:137-161` | 审批人改过的字段在驳回时整段丢弃，重新打开又回显旧值 | 前端按动作分支选择两个不同端点，未统一 |
| I-03 | **字段权限只有三态**（`editable/readonly/hidden`），无“必填”；键是扁平 `field`，子表单内同名字段互相覆盖；不校验权限键是否仍存在于表单 | `Application/WorkflowFormFieldPermissionConfig.cs:17-23`；`rule-schema.ts:381-410`；`FieldPermissionEditor.vue:23-27` | 无法表达“这一步必须补填”；表单改字段后权限静默悬空；子表单权限串味 | 权限模型一期内最小实现，未随表单能力演进 |
| I-04 | **发起节点字段权限不生效**：`StartOnlineFormFlow` 完全未调用 `Parse` | `Application/FlowFormCommands.cs:301-375` | “申请人只能填这几项”无法配置，与钉钉的申请节点表单权限不对等 | 权限只在 `execute/handle` 实施 |
| I-05 | **设计器组件面板远大于存储白名单**：面板 30+ 组件，契约仅 18 类 | `rule-schema.ts:19-38`；`WorkflowFormRuleValidator.cs:38-42`；`form/design.vue` 未传任何 `config` | 用户拖入富文本/评分/级联/时间/人员选择后，保存或发布才报“不允许使用 xx 类型”，且无法定位到具体组件 | 设计器与契约由两套清单各自演进，无共享清单 |
| I-06 | **设计器契约与运行时引擎存在 minor 漂移**（设计器包 3.5.5 依赖引擎 `^3.3.3`，运行时精确锁 3.3.6） | `frontend/admin/pnpm-workspace.yaml:26,80` | 设计器产出的规则可能含运行时未识别的键，渲染静默降级 | 只锁了“包版本”，未锁“引擎能力清单” |
| I-07 | **外挂表单（`form_type=1`）在在线表单链路上是半成品**：发起被硬拒，审批详情只显示空态 | `Application/FlowFormCommands.cs:338-341`；`components/approval-details.vue:88-99` | 表单库登记了外挂表单却无法使用，语义分叉 | 一期把两类表单塞进同一绑定字段，运行时只支持内置 |
| I-08 | **`(form_code, version)` 无唯一索引**，仅应用层先查后插 | `Persistence/WorkflowEntityMappings.cs:50-70` | 并发下可产生重复版本，`CopyAsNewVersion` 与 `Add` 同时触发时尤其明显 | 一期以 `FormCodeExistsAsync` 兜底 |

### 2.2 P1：资产与数据模型缺口（与钉钉差距主体）

| 编号 | 问题 | 影响 |
|---|---|---|
| I-09 | **表单数据没有单据实体**：`formData` 只是 `flow_instance.variable` 里的 JSON；`businessId = ONLINE-{guid}`，无单号 | 无法按表单查询/筛选/导出/统计；无法建索引；跨流程无法关联；列表只能按流程维度看 |
| I-10 | **表单不是一等资产**：无分类/分组、无“被哪些定义/节点引用”清单、无预览试填、无数据页；设计器下拉是 `parentId="0"` 的扁平树 | 表单多了以后不可管理，失效只能“试错”，管理员无法判断影响面 |
| I-11 | **版本治理缺失**：升级只能“复制表单 → 发布 → 手工复制流程定义 → 改绑 → 重新发布”；被引用表单不能失效；同一 `formCode` 可多个版本同时 `is_publish=1` | 升级路径不可操作，长尾旧版本堆积，无法回答“当前最新是哪个版本” |
| I-12 | **无字段级变更留痕**：历史任务确实保存了当时的全量 `variable` 快照，但没有 diff、没有 UI | 无法回答“谁把金额从 1000 改成 8000”，审计只能靠翻流程变量弹窗 |
| I-13 | **无草稿、无数据权限**：发起前不能暂存；数据可见性完全由“实例参与人”决定 | 长表单填一半丢失；“谁能看这张表单的全部数据”无法配置 |

### 2.3 P2：一致性与体验

| 编号 | 问题 | 影响 |
|---|---|---|
| I-14 | `effect`（联动/远程数据源）除 `required` 外**静默丢弃**；`$required` 归一化单向不可逆 | 用户在设计器配了联动，保存后消失且无任何提示 |
| I-15 | 子表单：后端 `CollectFieldRules` 不递归 `children`，子表内必填无法服务端校验；前端 `stripHiddenFields` 已定义未接入 | 子表单是“校验与权限的黑洞”；隐藏字段的处理意图与实现不一致 |
| I-16 | 发起页为单一平铺列表：无分类/搜索/常用/最近；标题可空；无默认值 | 流程一多就不可用；无“最近使用”导致重复找 |
| I-17 | 5 个任务页（待办/全部待办/已办/我发起/抄送）近乎复制粘贴；实例列表无表单列、无按表单筛选、无导出 | 规格漂移（改一处漏四处）；管理员无法从实例视角定位单据 |
| I-18 | 无表单打印/导出 PDF/分享链接；已发布表单无试填 | 审批结果无法归档打印，验收场景缺失 |

### 2.4 与钉钉的差距矩阵

| 维度 | 钉钉 | 当前 | 差距 | 对应批次 |
|---|---|---|---|---|
| 表单资产 | 表单库 + 分组 + 版本 + 引用关系 | 扁平列表 + 版本字符串 | 高 | R1 |
| 表单数据 | 单据实体、数据管理、导出、看板、打印 | 实例变量 JSON | 极高 | R2 |
| 表单能力 | 人员/部门/明细表/子表单/联动/公式/校验/附件/打印 | 18 类静态控件、无联动 | 高 | R3 |
| 绑定模型 | 表单与流程解耦，按编码+版本解析 | 按 id 硬绑，升级要重建流程版本 | 极高 | R0/R1 |
| 发起入口 | 工作台分组卡片、搜索、常用、草稿箱 | 单列表 | 中 | R1 |
| 审批体验 | 单据详情 + 字段变更 + 评论 + 附件 + 抄送 | 表单 + 时间线，无变更留痕 | 高 | R1/R2 |
| 权限 | 表单级 + 字段级 + 数据级 | 字段级（3 态，仅审批节点）+ 参与人 | 高 | R0/R2 |
| 版本安全 | 在途实例用启动时快照 | 定义版本已锁 + 任务级表单快照 | 中 | R0 |

---

## 3. 产品目标与用户故事

### 3.1 目标形态：三中心

```
表单中心（管理员）                 审批中心（全员）              数据中心（管理员/审计）
├─ 表单分类 + 版本               ├─ 发起（分类/搜索/常用）      ├─ 单据列表（按表单）
├─ 设计 + 预览 + 试填            ├─ 待办/已办/我发起/抄送        ├─ 详情（表单+留痕+时间线）
├─ 引用关系（定义/节点/实例）     ├─ 单据详情 + 打印             ├─ 导出 Excel
└─ 升级向导（改绑流程）           └─ 驳回也带表单                └─ 数据权限（本人/部门/全部）
```

### 3.2 关键用户故事与验收

| 编号 | 角色 | 故事 | 验收（Given/When/Then） | 优先级 |
|---|---|---|---|---|
| US-01 | 表单管理员 | 我想知道这张表单被哪些流程用着 | 打开表单详情，能看到定义/节点/在途实例三张清单；数字与列表筛选结果一致 | Must |
| US-02 | 表单管理员 | 我想把表单按业务域分组 | 新建分类后，表单库左侧树可筛选，设计器下拉按分组显示 | Must |
| US-03 | 表单管理员 | 我想安全地升级表单版本 | 升级向导列出引用 → 复制新版本 → 生成定义新版本并改绑 → 发布；在途实例仍用旧版本 | Must |
| US-04 | 流程设计者 | 我拖入的组件保存时必须能发布 | 设计器面板只出现白名单组件；非法规则保存前定位到具体组件并高亮 | Must |
| US-05 | 审批人 | 我驳回时改的字段要保留 | 驳回/退回同样走表单办理接口，重新打开显示我改后的值，并留下变更记录 | Must |
| US-06 | 审批人 | 我只看到该我填的字段 | 节点可配“可编辑/只读/隐藏/必填”，申请节点同样生效 | Must |
| US-07 | 数据管理员 | 我想按表单看所有单据并导出 | 表单数据页按时间/状态/提交人筛选，导出列与表单字段一致，超限有明确提示 | Must |
| US-08 | 审计 | 我想知道每个字段被谁改过 | 单据详情“变更记录”按节点展示 diff（字段、旧值、新值、人、时间） | Should |
| US-09 | 发起人 | 我想快速找到要发起的流程 | 发起页有分类、搜索、常用/最近；表单填一半可暂存 | Should |
| US-10 | 发起人 | 我想打印审批完成的单据 | 单据详情提供打印视图（A4，字段+审批意见+时间线） | Could |

### 3.3 成功指标

- 18 条缺陷全部关闭，且有单测/E2E/人工走查证据（不接受“口头确认”）。
- 新表单从创建到首个实例审批完成的中位耗时 ≤ 10 分钟（管理员视角）。
- “提交被拒但填了内容”类工单归零（I-01/I-05 的直接目标）。
- 全量门禁（Arch/Contract/Unit/Workflow.Tests/前端三件套）保持全绿。

---

## 4. 总体架构设计

### 4.1 分层与数据流（目标态）

```
前端
  表单中心：分类树 + 表单列表 + 设计器 + 预览/试填 + 引用清单 + 升级向导
  审批中心：统一 Workbench（列表 + 详情）+ FormRender（四态权限）
  数据中心：单据列表（动态列）+ 详情（表单/留痕/时间线）+ 导出
        │
        ▼  alova（api/workflow/form、api/workflow/form-data）
后端 RuoYi.Modules.Workflow（模块纵向切片）
  Domain      WorkflowFormBinding（唯一解析器） / FlowForm / FlowFormData / FlowFormCategory
  Application ITransactionalCommand：发起、办理、终止、撤销（同事务写变量 + 单据 + 留痕）
              WorkflowFormRuleValidator（schema/data/fields/permissions 四职责）
  ReadModels  FreeSql ISelect → DTO（列表/详情/引用/单据/统计），OrderByMapper 排序白名单
  Persistence IEntityMappingContributor 显式映射 + 唯一索引；DataPermissionExtensions 数据范围
```

### 4.2 六条架构决策（ADR）

| 决策 | 内容 | 理由 |
|---|---|---|
| **D1 绑定解析单一入口** | 新增 `Domain/WorkflowFormBinding.Resolve(definitionFormCustom, definitionFormPath, nodeFormCustom, nodeFormPath, taskFormPath)`，返回 `(FormRef, Mode)`；`startable / start / execute/load / hisLoad / instance` 全部调用，禁止各处自行 `long.TryParse` | I-01 的根因是“规则写了两遍”，收敛后不可能再漂移 |
| **D2 绑定写“编码@版本”** | `form_path` 支持三种写法：`12`（历史 id）、`leaveForm@v2`（显式版本）、`leaveForm`（同编码最新已发布）。设计器默认写入**显式版本**，不提供“跟随最新” | 跟随最新会让同一实例不同节点的任务解析到不同版本；显式版本让升级成为一次可见的动作 |
| **D3 单据表是查询投影，引擎变量仍是真源** | 新增 `flow_form_data` / `flow_form_data_history`，在发起/办理/终止/撤销的同一事务内写入；`formData` 仍保留在 `flow_instance.variable` 供条件表达式与监听器使用 | 引擎、跳转条件、监听器已依赖变量；换真源会伤及引擎。投影可重建、可对账 |
| **D4 字段权限四态 + path 键** | `editable / readonly / hidden / required`，键为字段 path（子表单 `parent.child`）；保存流程定义时校验键仍存在于绑定表单 | 对齐钉钉“该节点必填”；path 解决子表单串味；悬空校验避免静默失效 |
| **D5 白名单清单即契约** | 抽出一份 `form-controls.json`（类型、props 白名单、是否容器），前端面板、前端校验器、后端校验器、渲染器注册表四者由它派生；新增控件必须一次改四处并跑 fixture 用例 | I-05/I-06 的根因是“清单分散”，清单化后遗漏必然被测试抓住 |
| **D6 外挂表单只做登记** | `form_type=1` 不进入“在线表单”下拉与发起页；审批详情遇到外挂绑定时提示“该表单由业务页面承载”，并给出 `formPath` 路由跳转 | 一期的在线表单链路不支持路由型表单，收敛比补全更符合投入产出 |

### 4.3 数据模型（由 CodeFirst 生成，此处只列逻辑列）

**`flow_form_category`（新增，范式对齐 `flow_category`）**

| 列 | 类型 | 说明 |
|---|---|---|
| `category_id` | bigint PK | 与流程分类同段策略 |
| `parent_id` / `ancestors` | bigint / varchar(500) | 树结构 |
| `category_name` | varchar(30) | 名称 |
| `order_num` | int | 排序 |
| `del_flag` / 审计列 | — | 复用 `LogicalDeleteEntity` |

索引：`idx_flow_form_category_parent(parent_id)`。

**`flow_form`（改造）**

| 变更 | 说明 |
|---|---|
| 唯一索引 `uk_flow_form_code_version(form_code, version)` | 关 I-08 |
| 新增 `category_id bigint null` + `idx_flow_form_category` | 关 I-10 |
| `form_path` 语义扩展为“编码@版本” | 关 I-11；长度 100 足够（40+1+20） |

**`flow_form_data`（新增，单据）**

| 列 | 类型 | 说明 |
|---|---|---|
| `id` | bigint PK | 雪花 |
| `form_id` / `form_code` / `form_version` | bigint / varchar(40) / varchar(20) | 单据归属，版本固化 |
| `definition_id` / `instance_id` | bigint | 关联流程 |
| `business_code` | varchar(64) | 单号（规则生成），唯一索引 |
| `business_title` | varchar(200) | 标题 |
| `status` | varchar(20) | `running/finished/canceled/terminated`（随实例状态同步） |
| `data` | longtext | 当前全量 JSON |
| `create_by` / `create_dept` / `create_time` / `update_time` / `del_flag` | — | 数据权限与审计 |

索引：`uk_flow_form_data_code(business_code)`、`idx_flow_form_data_form_time(form_code, create_time)`、`idx_flow_form_data_instance(instance_id)`、`idx_flow_form_data_creator(create_by, create_time)`。

**`flow_form_data_history`（新增，留痕）**

| 列 | 类型 | 说明 |
|---|---|---|
| `id` | bigint PK | |
| `form_data_id` | bigint | 关联单据 |
| `instance_id` / `task_id` / `node_code` / `node_name` | — | 定位节点 |
| `approver` | varchar(40) | 操作人 |
| `action` | varchar(20) | `submit/pass/reject/back/cancel/terminate` |
| `data` | longtext | 本次提交后的全量 |
| `diff` | longtext | `[{field, before, after}]`，服务端计算 |
| `create_time` | datetime | |

索引：`idx_flow_form_data_history_data(form_data_id, create_time)`、`idx_flow_form_data_history_instance(instance_id)`。

**`flow_form_code_rule`（新增，单号规则，可后置）**

`form_code`（唯一）、`prefix`、`date_pattern`、`seq_length`、`daily_seq`。生成走端口 `IFormCodeGenerator`：优先 Redis `INCR`（key 含表单编码+日期，TTL 2 天），无 Redis 时降级为 `flow_form_code_rule.daily_seq` 行锁自增。

### 4.4 端点契约（新增/调整）

| 方法 | 路径 | 权限 | 批次 | 说明 |
|---|---|---|---|---|
| GET | `/workflow/form/{id}/references` | `workflow:form:query` | R0 | 定义/节点/实例三张清单 |
| PUT | `/warm-flow/execute/handle` | `workflow:task:edit` | R0 | 扩展 `skipType: PASS/REJECT/BACK`，均携带 `formData` |
| GET | `/workflow/form/category/tree` | `workflow:form:list` | R1 | 表单分类树 |
| POST/PUT/DELETE | `/workflow/form/category[/{id}]` | `workflow:form:category:*` | R1 | 分类维护 |
| POST | `/workflow/form/{id}/upgrade/preview` | `workflow:form:publish` | R1 | 返回待改绑的定义版本清单 |
| POST | `/workflow/form/{id}/upgrade/apply` | `workflow:form:publish` | R1 | 复制定义版本 + 批量改绑（不自动发布） |
| GET | `/workflow/form/{id}/data/list` | `workflow:form:data:list` | R2 | 单据分页（按表单 + 数据权限） |
| GET | `/workflow/form/data/{dataId}` | `workflow:form:data:query` | R2 | 单据详情（含留痕） |
| POST | `/workflow/form/{id}/data/export` | `workflow:form:data:export` | R2 | Excel 导出（动态列） |
| GET | `/workflow/form/data/statistics` | `workflow:form:data:list` | R2 | 概览卡片（数量/状态分布） |

约定：静态段（`list/published/startable/data/category`）必须声明在 `{id:long}` 之前；全部走 `R<T>` 包装；导出复用 `IExcelExporter` + `IExcelExportNaming`；分页排序走 `OrderByMapper`。

### 4.5 校验器职责边界（不扩张成“业务规则引擎”）

| 方法 | 职责 | 允许 | 禁止 |
|---|---|---|---|
| `ValidateSchema` | 结构白名单 | 类型/键/大小/深度/节点数/字段名 | 求值、渲染、DOM 操作 |
| `ValidateData` | 提交数据 | 未知字段拒绝、必填、类型、区间 | 跨字段业务规则 |
| `ExtractFields` | 字段元数据 | 递归 `children`，输出 path | 推断业务含义 |
| `ApplyFieldPermissions` | 四态应用 | hidden 剥离、readonly 覆盖、required 补校验 | 依赖前端传“哪些字段隐藏” |

新增第 5 个职责 `ValidatePermissions(formContent, permissions)`：校验权限键必须是表单中存在的 path，返回悬空键清单（保存流程定义时阻断）。

### 4.6 事务与一致性

- 发起 `StartOnlineFormFlowCommand`：校验 → 生成单号 → `engine.StartAsync` → 写 `flow_form_data`（status=running）→ 完成申请任务 → 写 `history(action=submit)`，整体一个 `ITransactionalCommand`。
- 办理 `ExecuteFlowFormCommand`：解析表单（D1）→ 权限四态 → `engine.CompleteAsync` → upsert 单据（状态随 `instance.FlowStatus`）→ 写 `history`（diff 由服务端计算）。
- 终止/撤销/作废：同步单据 `status` 并写 `history`，避免“流程已结束、单据仍 running”。
- 对账：`WorkflowFormDataReconcile`（后台任务/CLI）按 `instance.variable` 重建单据，幂等，可重跑；**不作为双写兼容层**，只作为运维兜底。

### 4.7 权限模型

| 层 | 机制 | 说明 |
|---|---|---|
| 菜单 | 种子 `WorkflowDirId` 下新增“表单数据”（隐藏或独立页） | 与表单库并列 |
| 按钮 | `workflow:form:data:list/query/export`、`workflow:form:category:list/add/edit/remove` | 只新增，不改写既有码 |
| 数据 | `DataPermissionExtensions.ApplyDataPermissionAsync<FlowFormData>(..., x => x.CreateDept, x => x.CreateBy, "workflow:form:data:list")` | 复用角色数据范围；“本人/本部门/全部”由角色决定 |
| 单据详情 | 双重校验：数据范围 + 实例参与人（发起人/办理人/抄送人） | 防止“有数据权限但不在流程里”的人看到明细字段 |
| 字段 | 节点 `ext.FormFieldPermissionEnum` 四态 | 前端渲染 + 服务端覆盖 |

### 4.8 前端结构

```
src/api/workflow/form-data/{index.ts,model.d.ts}     # 新增
src/views/workflow/form/
  index.vue            # 列表 + 左侧分类树 + 引用数
  design.vue           # 设计器（面板裁剪 + 组件定位）
  detail.vue           # 新增：基本信息/字段/引用/版本/预览与试填
  data.vue             # 新增：单据列表（动态列）+ 导出
src/views/workflow/task/
  task-workbench.vue   # 新增：5 页共用的列表+筛选+详情壳
src/views/workflow/components/
  form-render.vue      # 扩展四态
  form-data-detail.vue # 新增：表单 + 留痕 + 时间线 + 打印
```

约定：列表统一 `withDefaultVxeGridOptions` + `useTableQuery`；菜单权限用 `v-access:code`；单据动态列由 `/workflow/form/{id}/fields` 派生，不硬编码。

---

## 5. 批次计划

### R0 · 缺陷修复（1.5 人周，无模型变更）

**目标**：关闭全部 P0，消除“提交被拒/校验绕过/空页面”。

| ID | 任务 | 主要文件 | 人日 | 依赖 | 验收 |
|---|---|---|---|---|---|
| R0-01 | 新增 `WorkflowFormBinding.Resolve`，5 个调用点收敛；`startable` 与 `start` 顺序统一 | `Domain/WorkflowFormBinding.cs`（新）、`FlowFormCommands.cs`、`FlowFormQueryHandlers.cs`、`WarmFlowDesignerQueryHandlers.cs` | 1.0 | — | 矩阵单测：节点/定义/任务快照 3 源 × 5 入口结果一致 |
| R0-02 | 办理接口支持 `PASS/REJECT/BACK` 均携带表单；前端按动作统一走 `executeHandle` | `FlowEngineCommands.cs`、`approval-modal.vue`、`actions/flow-actions.vue` | 1.0 | R0-01 | 驳回后重新打开显示改后值；表单值已回写实例变量（留痕表在 R2 接入） |
| R0-03 | 字段权限四态 + path 键 + 悬空键校验；发起节点应用权限 | `WorkflowFormFieldPermissionConfig.cs`、`WorkflowFormRuleValidator.cs`、`FlowFormCommands.cs`、`rule-schema.ts`、`FieldPermissionEditor.vue` | 1.5 | R0-01 | 四态 E2E；悬空键保存被拒并提示键名 |
| R0-04 | 设计器面板按白名单裁剪；保存前定位非法组件 | `form/design.vue`、`rule-schema.ts`、`form-controls.json`（新） | 1.0 | — | 面板无非法组件；手工粘贴非法 JSON 能定位字段 |
| R0-05 | 表单引用清单端点 + 列表“引用数”列 + 失效前展示清单 | `FlowFormController.cs`、`FlowFormQueryHandlers.cs`、`form/index.vue` | 0.8 | — | 清单与筛选结果一致；失效按钮先弹清单 |
| R0-06 | `(form_code, version)` 唯一索引 + 冲突中文提示 | `WorkflowEntityMappings.cs`、`FlowFormRepository.cs` | 0.3 | — | 并发创建同版本仅 1 条成功 |
| R0-07 | 外挂表单收敛：下拉/发起剔除；详情提示并给路由跳转 | `FlowFormQueryHandlers.cs`、`approval-details.vue`、`FlowPropertiesPanel.vue` | 0.5 | — | 外挂表单不出现在在线表单下拉；详情提示可点击 |

**退出标准**：P0 全关；`RuoYi.Modules.Workflow.Tests` 新增 ≥ 12 条用例；Arch/Contract 全绿（权限基线只新增）；前端三件套通过。

### R1 · 资产化与体验（8.9 人日，含缓冲约 2.5 人周）

**目标**：表单成为可管理资产；发起/审批接近钉钉范式。

| ID | 任务 | 人日 | 依赖 | 验收 |
|---|---|---|---|---|
| R1-01 | 表单分类：表 + 端点 + 列表左侧树 + 设计器下拉分组 + 发起页分组 | 1.5 | R0 | 分类树筛选正确；`category_id` 落库 |
| R1-02 | 表单详情页：基本信息/字段清单/引用/版本历史/预览与试填 | 1.2 | R1-01 | 试填不落库；预览与运行时渲染一致 |
| R1-03 | 绑定格式 `code@version`：设计器写入显式版本；`resolve` 支持三种写法 | 1.0 | R0-01 | 设计器保存后 `form_path=leaveForm@v2`；解析仍兼容纯 id |
| R1-04 | 版本升级向导：预览影响面 → 复制定义版本 → 批量改绑 → 逐条发布 | 1.5 | R1-03/R0-05 | 有实例的定义走“复制新版本”；旧实例仍用旧表单 |
| R1-05 | 发起中心改版：分类/搜索/常用/最近/标题必填/默认值 | 1.0 | R1-01 | 空态、无权限态、移动端窄屏可用 |
| R1-06 | 抽 `task-workbench.vue`，5 个任务页改造；实例列表补表单列/筛选/导出 | 1.5 | — | 5 页行为等价；改一处五处生效 |
| R1-07 | 单据详情页（只读表单 + 时间线 + 附件 + 打印样式） | 1.2 | R0-02 | 打印 A4 不分页错位；只读无提交按钮 |

### R2 · 数据层（8.6 人日，含缓冲约 2.5 人周）

**目标**：单据可查、可导、可审计、可授权。

| ID | 任务 | 人日 | 依赖 | 验收 |
|---|---|---|---|---|
| R2-01 | `flow_form_data` / `flow_form_data_history` / `flow_form_code_rule` 映射与索引 | 0.8 | — | CodeFirst 生成表；索引存在 |
| R2-02 | 发起/办理/终止/撤销同事务写单据与留痕（含 diff 计算） | 2.0 | R2-01/R0-03 | 变量与单据一致；失败整体回滚 |
| R2-03 | 单号生成端口（Redis INCR + 无 Redis 降级） | 0.8 | R2-01 | 集群/单机都能生成唯一单号 |
| R2-04 | 单据列表/详情/统计查询 + 动态列 | 1.5 | R2-02 | 筛选与数据权限叠加正确 |
| R2-05 | Excel 导出（动态列 + 行数上限配置） | 1.0 | R2-04 | 超限返回中文提示；`config.manifest.json` 已登记 |
| R2-06 | 数据权限接入 + 权限码/菜单/字典 + 基线更新 | 1.0 | R2-04 | 本人/部门/全部三档 E2E |
| R2-07 | 变更记录 UI（按节点 diff）+ 对账任务 | 1.5 | R2-02 | 一次改 3 个字段产生 3 条 diff；对账可重跑 |

### R3 · 表单能力（8.0 人日，含缓冲约 3 人周，可按控件分批交付）

| ID | 任务 | 人日 | 依赖 |
|---|---|---|---|
| R3-01 | 控件清单化：`form-controls.json` 派生四处；首批加人员/部门/字典/级联/时间/金额/说明 | 2.0 | R0-04 |
| R3-02 | 明细表/子表单：字段 path 权限、子表内必填服务端校验、行级只读 | 1.5 | R3-01/R0-03 |
| R3-03 | 附件字段：多文件 fileId 数组 + 上传组件注册 + 归属校验 | 1.0 | R3-01 |
| R3-04 | 声明式联动：`control` DSL（visible/required/disabled）+ 后端白名单求值 | 1.5 | R3-01 |
| R3-05 | 校验规则统一：共享定义（required/pattern/min/max）+ 双端用例集 | 1.0 | R3-01 |
| R3-06 | 打印模板与 PDF（可选，视验收需要） | 1.0 | R1-07 |

**关键路径**：R0-01 → R0-02/R0-03 → R1-03 → R1-04 → R2-01/R2-02 → R2-04/R2-05；R3 与 R2 可并行（不同文件域）。

### 5.1 里程碑

| 里程碑 | 内容 | 可演示结果 |
|---|---|---|
| M0（R0） | 止血 | 设计器拖什么都能发布；驳回保留字段；申请人字段权限生效 |
| M1（R1） | 资产化 | 表单分类/详情/引用/升级向导 + 统一工作台 |
| M2（R2） | 数据化 | 表单数据页 + 导出 + 变更记录 + 数据权限 |
| M3（R3） | 能力化 | 人员/明细表/附件/联动可用 |

---

## 6. 迁移与兼容处理（未发布前提）

| 对象 | 处理 |
|---|---|
| 既有 `flow_form` 数据 | 保留；新增 `category_id` 允许为空；`form_path` 纯数字仍可解析（D2）。加唯一索引前先跑一次重复检查（`form_code + version`），演示数据可直接重建 |
| 既有流程定义绑定 | 不批量改写；管理员进入升级向导时按需改绑 |
| 既有流程实例 | 不迁移；任务级 `form_path` 已快照，历史渲染不变 |
| 单据表 | 不做双写兼容层；首次上线后由对账任务按 `instance.variable` 一次性生成，幂等 |
| 字段权限存储 | 键从 field 改为 path；演示数据重建（未发布），不写转换脚本 |
| 前端路由 | 新页面走菜单种子，`component` 路径与 `workflow/form/index` 同级，隐藏页 `Hidden: true` |

---

## 7. 测试与验收

### 7.1 门禁矩阵

| 层 | 命令 | 通过标准 |
|---|---|---|
| 构建 | `dotnet build RuoYi.Net.slnx` | 0 error |
| 架构 | `dotnet test tests/RuoYi.ArchTests` | 全绿（分层/种子/配置清单/权限覆盖） |
| 契约 | `dotnet test tests/RuoYi.ContractTests` | 全绿；OpenAPI 与权限基线只新增 |
| 单元 | `dotnet test tests/RuoYi.UnitTests` | 全绿 |
| 工作流 | `dotnet test tests/RuoYi.Modules.Workflow.Tests` | 全绿（新增用例见 7.2） |
| 离线集成 | `dotnet test tests/RuoYi.IntegrationTests --filter "..."` | 在线表单链路 E2E 通过 |
| 前端 | `pnpm lint` / `pnpm typecheck` / `pnpm test:unit` / `pnpm build` | 0 error；chunk 预算不超 |

### 7.2 用例清单

**后端（`RuoYi.Modules.Workflow.Tests`）**

| 用例 | 覆盖 |
|---|---|
| `WorkflowFormBindingTests` | 5 个入口 × 3 种绑定写法 × 节点/定义/任务快照，结果一致（I-01） |
| `FormFieldPermissionTests` | 四态、path 键、悬空键、发起节点生效（I-03/I-04） |
| `ExecuteFlowFormActionTests` | PASS/REJECT/BACK 均落表单；diff 正确（I-02/I-12） |
| `FormRuleControlFixtureTests` | `form-controls.json` 与前端 fixture 一致；非法组件被拒（I-05/I-06） |
| `FlowFormReferenceTests` | 引用清单与失效保护一致（I-10） |
| `FormCodeUniqueTests` | 并发唯一索引冲突转中文文案（I-08） |
| `FormDataWriteTests` | 发起/办理/终止/撤销单据状态与变量一致、事务回滚（I-09） |
| `FormDataPermissionTests` | 本人/部门/全部三档 + 参与人双重校验（I-13） |
| `FormCodeGeneratorTests` | Redis 与降级路径均唯一（单号） |

**前端**

| 用例 | 覆盖 |
|---|---|
| `rule-schema.test.ts` | 四态权限、path 匹配、清单派生 |
| `approval-submit.test.ts` | 三个动作都走 `executeHandle` 且带 `formData` |
| `form-design-panel.test.ts` | 面板只含白名单组件 |
| `form-data-columns.test.ts` | 动态列与字段元数据一致 |
| `task-workbench.test.ts` | 5 页配置化后行为等价 |

### 7.3 人工走查

- 设计器：拖入每个面板组件 → 保存 → 发布 → 发起渲染一致。
- 审批：驳回并改 3 个字段 → 申请人再次提交 → 变更记录三条。
- 数据页：三种数据权限账号各看一次；导出 1 万行边界。
- 升级向导：一个被 3 个定义引用的表单升级，确认旧实例渲染不变。
- 打印：A4 下长表单分页、附件缩略图不溢出。

---

## 8. 风险与回退

| 风险 | 触发信号 | 影响 | 缓解/回退 |
|---|---|---|---|
| 升级向导误改在途流程 | 发布时未拦截有实例的定义 | 在途流程路径变化 | 强制走“复制新版本”；发布前 `HasInstanceAsync` 校验；E2E 断言旧实例不变 |
| 单据与变量不一致 | 对账任务发现差异行 | 数据页状态错 | 同事务写入；对账幂等重跑；差异告警 |
| 字段权限 path 改造漏改渲染器 | 子表单字段权限不生效 | 越权编辑 | 双端 fixture + E2E；四态矩阵用例 |
| 白名单扩张引入注入面 | 新增控件含 `html`/`on*` | XSS | 清单只加声明式键；校验器四入口；安全用例 |
| 设计器引擎 minor 漂移 | 3.3.x 新键在运行时不识别 | 渲染降级 | 清单化后由 fixture 卡住；升级需重跑用例 |
| 数据导出拖垮库 | 大表单全量导出 | 接口超时 | `ExportMaxRows` 上限 + 超限提示；后续可异步 |
| 契约/权限基线漂移 | ContractTests 红 | 无法交付 | 只允许新增；diff 人工审查 |
| R2 延期挤压 R3 | 里程碑偏移 | 能力缺失 | R3 按控件分批，可独立交付 |

---

## 9. 附录

### A. 新增/调整文件清单

**后端**

- `Domain/WorkflowFormBinding.cs`（新）
- `Domain/FlowFormData.cs`、`Domain/FlowFormCategory.cs`（新）
- `Application/Ports/IFlowFormDataRepository.cs`、`IFormCodeGenerator.cs`（新）
- `Application/FlowFormDataCommands.cs`、`FlowFormDataQueries.cs`、`FlowFormCategoryCommands.cs`（新）
- `Application/WorkflowFormFieldPermissionConfig.cs`（四态）
- `Application/WorkflowFormRuleValidator.cs`（`ValidatePermissions`）
- `Application/FlowFormCommands.cs`（解析收敛、发起权限、单据写入）
- `Application/FlowEngineCommands.cs`（动作扩展）
- `Persistence/WorkflowEntityMappings.cs`（新表 + 唯一索引）
- `Persistence/FlowFormDataRepository.cs`（新）
- `ReadModels/FlowFormQueryHandlers.cs`、`FlowFormDataQueryHandlers.cs`（新）
- `Controllers/FlowFormController.cs`、`FlowFormDataController.cs`（新）
- `Install/WorkflowInstallSeedContributor.cs`（菜单/按钮/字典）
- `tests/RuoYi.Modules.Workflow.Tests/*`、`tests/RuoYi.ContractTests/Baselines/*`

**前端**

- `src/api/workflow/form/{index.ts,model.d.ts}`（引用/升级/分类）
- `src/api/workflow/form-data/{index.ts,model.d.ts}`（新）
- `src/views/workflow/form/index.vue`、`design.vue`、`detail.vue`、`data.vue`
- `src/views/workflow/form/components/{form-controls.json,rule-schema.ts,preview-dialog.vue}`
- `src/views/workflow/task/task-workbench.vue`（新）+ 5 个任务页
- `src/views/workflow/components/{form-render.vue,form-data-detail.vue,approval-modal.vue,approval-details.vue,actions/flow-actions.vue}`
- `src/views/workflow/components/designer/mimic/panels/{ApprovalNodePanel.vue,FieldPermissionEditor.vue,FlowPropertiesPanel.vue}`
- `src/views/workflow/start/index.vue`

### B. 菜单/权限/字典 ID 建议

> 实施时以 `SeedPermissionCoverageTests` 与 ID 占用检查为准，只允许新增。

| ID | 类型 | 内容 |
|---|---|---|
| `1761400000000011680` | 菜单（隐藏） | 表单详情 / `workflow/form/detail` |
| `1761400000000011681` | 菜单 | 表单数据 / `workflow/form/data` / `workflow:form:data:list` |
| `1761400000000011682` | 按钮 | `workflow:form:data:query` |
| `1761400000000011683` | 按钮 | `workflow:form:data:export` |
| `1761400000000011684` | 按钮 | `workflow:form:category:list` |
| `1761400000000011685` | 按钮 | `workflow:form:category:add` |
| `1761400000000011686` | 按钮 | `workflow:form:category:edit` |
| `1761400000000011687` | 按钮 | `workflow:form:category:remove` |
| `2105` | 字典类型 | `wf_form_data_status`（`running/finished/canceled/terminated`） |

### C. 新增配置键（必须登记 `backend/config.manifest.json`）

| 键 | 默认 | 消费方 | 说明 |
|---|---|---|---|
| `Workflow:FormData:ExportMaxRows` | `10000` | `FlowFormDataController` 导出 | 超过直接拒绝并提示缩小范围 |
| `Workflow:FormData:HistoryRetainDays` | `0`（不清理） | 数据留痕清理任务（可选） | 0 表示永久保留 |

### D. 术语

| 术语 | 定义 |
|---|---|
| 表单资产 | 表单库中的一条记录，含编码、分类、版本、状态、内容 |
| 绑定 | 流程定义或节点指向某个表单资产（`code@version`） |
| 单据 | 一次流程实例对应的表单数据记录（`flow_form_data`） |
| 留痕 | 每次提交/驳回产生的一条数据快照与 diff（`flow_form_data_history`） |
| 四态权限 | `editable / readonly / hidden / required` |

---

## 10. 结论

当前实现已经跨过“能不能用”的门槛，问题集中在**规则写了两遍（绑定解析）**、**资产没有元数据（分类/引用/版本）**、**数据没有实体（单据/留痕）**、**权限模型过窄（三态/扁平键）**四个结构性缺口。四者都不是架构方向错误，而是收敛与补齐：

1. 用一个解析器消灭 I-01 这类“两边各写一遍”的缺陷；
2. 用一张分类表 + 一个引用端点让表单可管理；
3. 用两张单据表让数据可查、可导、可审计；
4. 用一份控件清单让设计器与运行时不再各自演化。

按 R0 → R1 → R2 → R3 推进，R0 一个半人周即可消除所有会产生错误数据的缺陷，其余批次按里程碑独立可交付。
