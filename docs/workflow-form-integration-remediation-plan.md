# 工作流与表单整合缺陷修复及功能完善方案

- 版本：**v1.1（2026-11-23，四视角评审修订）**
- 定位：承接 `workflow-form-feature-completion-plan.md`（v2.1，表单库/设计器/运行时/发起已交付）与 `workflow-dingtalk-refactor-plan.md`（钉钉式设计器），只处理**交付后整合层的缺陷**与**与钉钉“表单中心 + 审批中心 + 数据中心”集中层面的能力差距**，不重复已交付内容。
- 前置约束（继承既有方案）：**项目尚未发布，不保留兼容层、不做双写灰度、不做新旧端点并存**；旧逻辑一次改到位，演示数据允许重建。
- 事实基线：后端 .NET 10 模块纵向切片（Domain/Dtos/Application/Persistence/ReadModels/Controllers）+ CQRS + FreeSql CodeFirst；前端 antdv-next 1.8.2 + Vue 3.5 + Vite 8 + alova + vxe-table；工作流 12 表 + `flow_form` 已上线。
- v1.1 修订依据：逐条复核 v1.0 的 18 条缺陷，另拆包核对设计器 `form-create-antd-designer-next@3.5.5` 源码，纠错 6 处、删除 3 项冗余设计、新增 2 条缺陷、调整 4 项任务。修订明细见 §0.1。

---

## 0. 一页结论

| 视角 | 结论 |
|---|---|
| 产品经理 | 表单能建、能发、能审批，但**不是一个可管理的资产**：不能分类、不能查引用、不能看数据、不能升级迁移；发起与审批停留在“能跑通”，离钉钉的“中心化”差三个层级。按 R0→R3 四批推进，R0 先止血。**评审补充**：设计器里日期、栅格、标题、分割线等常用组件目前**保存必失败**，这是比 v1.0 判断更严重的“能建”问题。 |
| 系统架构师 | 底座（契约包装 + 双端校验 + 字段权限 + 引擎变量）方向正确，**不需要重构**。核心缺失是“绑定解析没有唯一入口”“表单没有单据模型”“字段权限模型过窄”，均为可局部替换的收敛型改动。**评审补充**：v1.0 的“编码@版本”与“单据留痕表”两处设计属重复建设，已删除（见 C-05/C-07）。 |
| 高级程序员 | 已确认 3 处重复实现可收敛：绑定解析 3 份（顺序还相反）、引用查询 2 份（各自字符串比较）、契约白名单 2 份（C#/TS 手抄且已漂移，注释宣称的共享 fixture 不存在）。另有 1 处“不用新建”：`flow_his_task.variable` 每个动作已快照全量变量，字段变更留痕可直接 diff，无需新表。 |
| 质量保障 | 原方案测试矩阵方向正确但缺 4 类用例：驳回目标节点、控件契约双端一致性、单据投影事务回滚、发起节点权限。v1.1 已补齐；门禁沿用既有 7 层，不新增工具链。 |
| 交付节奏 | R0 缺陷修复 7.2 人日（可立即开工、无模型变更）；R1 资产化 7.8 人日；R2 数据层 5.8 人日；R3 表单能力 7.7 人日。合计 **28.5 人日**，含联调/走查/门禁缓冲约 **8.5 人周**（单人），两人并行约 4.5 周。 |

**必须先做的一件事**：`R0-01 绑定解析收敛`。它是唯一会稳定产出“用户填了 20 个字段、提交被拒/校验被绕过”的正确性缺陷，改动集中在 1 个新领域服务 + 5 个调用点。

### 0.1 v1.1 评审修订清单

| 编号 | 类型 | 修订内容 | 依据 | 处置 |
|---|---|---|---|---|
| C-01 | 事实纠错 | 办理端点为 **`POST /warm-flow/execute/handle`**（v1.0 写作 PUT）；`SkipType` 只有 `PASS/REJECT/NONE`，不存在 `BACK` | `Controllers/WarmFlowDesignerController.cs`；`Domain/WorkflowConstants.cs` | §4.4、R0-02 |
| C-02 | 新增缺陷 | 驳回弹窗可选“退回节点”，但 `FlowBackProcessBo.NodeCode` 注释为“保留字段”，引擎 `BackProcessAsync` 固定退到申请节点 → **用户选择被静默忽略** | `Dtos/FlowEngineDtos.cs`（NodeCode）；`Application/WarmFlowEngine.cs`（BackProcessAsync） | 新增 I-19；R0-02 |
| C-03 | 严重度上调 | 设计器面板产物类型与契约白名单**系统性不一致**（不是“面板偏大”）：`datePicker/timePicker/fcRow/fcTitle/aDivider/aAlert/aTreeSelect` 均不在白名单，契约里的 `date/dateRange/textarea/subForm/group/row/space/title/divider` 设计器根本不产出 → 含日期/布局的表单**无法保存**；`upload` 默认 props 带 `onSuccess: '$FNX:...'`，被“on 开头禁键”直接拒绝 | 设计器 `src/config/rule/*.js`（实际 emit 类型）与本仓库 `rule-schema.ts` / `WorkflowFormRuleValidator.cs` 白名单逐项比对 | 重写 I-05；R0-04 |
| C-04 | 严重度下调 | 设计器 3.5.5 依赖引擎 `^3.3.3`，运行时锁 3.3.6，语义化版本满足，**不存在 minor 漂移**；真正的风险是 C-03 的词汇不一致，已并入 I-05 | `pnpm-workspace.yaml` vs 设计器 `package.json` | I-06 降为 P2 监控项 |
| C-05 | 方案删除 | **删除 D2“绑定写编码@版本”**：每个版本本就是 `flow_form` 独立行（独立 id），再引入第二套寻址格式会带来解析歧义、双写升级路径，且无任何收益。升级向导直接按 id 复制版本并改绑 | `Domain/FlowForm.CopyAsNewVersion` 已按新 id 建行 | §4.2、R1-03 |
| C-06 | 方案删除 | **删除 `flow_form_data.status` 列与同步逻辑**：状态真源是 `flow_instance.flow_status`（cancel/draft/waiting/finish/invalid/back/termination），单据列表 join 即可；终止/撤销/作废无需额外写库，也不会出现“流程结束、单据仍 running” | `Domain/WorkflowConstants.cs`；引擎各结束路径均更新实例状态 | §4.3、§4.6 |
| C-07 | 方案删除 | **删除 `flow_form_data_history` 表**：`CloseTasksAsync` 已把每次办理后的全量 `variable`（含 `formData`）写入 `flow_his_task.variable`，变更记录按时间线 diff 快照即可，无需再存一份 | `Application/WarmFlowEngine.cs`（CloseTasksAsync） | §4.3、R2-05 |
| C-08 | 方案删除 | **删除 `flow_form_code_rule` 表 + `IFormCodeGenerator` + Redis INCR**：业务 id 在发起时由服务端生成，直接复用 `SnowflakeId`（Infrastructure 已有），无需规则表与分布式计数器 | `src/RuoYi.Infrastructure/Persistence/SnowflakeId.cs` | §4.3、§4.6 |
| C-09 | 方案删除 | **删除对账任务**：状态派生（C-06）+ 同事务写投影（R2-02）后，单据不存在“可与变量漂移”的独立状态；投影本身仍可由 `flow_instance` 重建，作为运维脚本而非常驻任务 | — | §4.6、R2-07 |
| C-10 | 事实纠错 | **I-14 表述错误**：联动走的是 `control`（设计器一等功能，`normalizeFormRule` 原样保留且后端跳过校验），并未丢失；真正丢弃的是 `effect`（远程数据源 fetch）与 `computed/hook`（设计器高级功能，落库即被禁键拒绝） | `rule-schema.ts`（`control` 透传、`effect` 丢弃）；`FcDesigner.vue`（`_control` 归一化） | 重写 I-14；R3-04 |
| C-11 | 新增缺陷 | 校验器注释宣称“契约与前端共用 `workflow-rule-fixture.json` 样例”，**仓库中不存在该文件**，C#/TS 两份白名单各自手写，已发生漂移（C-03 的直接原因） | 全仓检索无 `workflow-rule-fixture.json` | 新增 I-20；R0-04 建立共享清单 |
| C-12 | 范围收敛 | 草稿只做**发起页 localStorage**（按定义 id + 表单 id 暂存，提交/清空后删除），明确**不做服务端草稿**（`flow_instance.flow_status=draft` 的引擎语义不参与） | `views/workflow/start/index.vue` 现状 | I-13 拆分；R1-04 |
| C-13 | 范围收敛 | 终止/撤销不携带表单数据：仅 `PASS`（携带编辑后的全量数据）与 `REJECT`（携带编辑后的全量数据 + 目标节点）需要走表单办理接口 | 引擎终止/撤销直接改状态，不经表单 | R0-02 |
| C-14 | 实施细节 | `(form_code, version)` 唯一索引与“草稿软删”冲突：草稿删除改为**物理删除**（未发布项目，无需留痕），唯一索引不含 `del_flag` | `FlowFormRepository.DeleteDraftsAsync` 现为 `del_flag='1'` | R0-06 |
| C-15 | 实施细节 | 上传组件在 R0 从面板隐藏（其默认规则含 `onSuccess` 脚本串）；R3-03 实现受控上传（清洗 `onSuccess/action`、登记白名单）。R0 同时为运行时补齐 `fcRow/fcTitle` 组件注册，否则布局类规则即使落库也渲染为空 | 设计器 `index.js`（仅 `designerForm` 注册 `FcRow`；运行时用裸实例） | R0-04、R3-03 |
| C-16 | 代码收敛 | 表单引用校验两处重复（`HasPublishedReferenceAsync` / `HasInstanceReferenceAsync`，均为 `FormPath == id.ToString()` 字符串比较）合并为 R0-05 的引用清单查询，失效/删除共用 | `Persistence/FlowFormRepository.cs` | R0-05 |

---

## 1. 范围与基线

### 1.1 已交付、本方案不再改造

| 能力 | 现状 | 结论 |
|---|---|---|
| 表单库 CRUD / 发布 / 失效 / 复制 | `FlowForm` 聚合 + `FlowFormController` 14 端点 | 保留，仅补“引用清单/分类/唯一约束” |
| 在线设计器 + JSON 模式 | `FcDesigner` + `rule-schema.ts` | 保留，仅补“面板与契约对齐/组件定位/运行期组件” |
| 运行时渲染 | `form-render.vue` + `form-runtime.ts` | 保留，仅补“组件扩展/权限四态” |
| 字段权限服务端兜底 | `node.ext.FormFieldPermissionEnum` + `ApplyFieldPermissions` | 保留，扩为四态 + path 键 |
| 双轨提交与防绕过 | 在线表单节点拒绝 `completeTask`（`EnsureNotOnlineFormNode`） | 保留，扩到驳回动作 |
| 发起页 | `workflow/start/index` + `POST /workflow/form/start` | 保留，做体验改版 |
| 引擎变量与历史快照 | `flow_instance.variable` 真源；`flow_his_task.variable` 每动作快照 | 保留，作为变更记录唯一数据来源 |

### 1.2 本方案边界

**做**：绑定解析收敛、审批动作表单一致性、字段权限模型升级、设计器面板与契约对齐、表单分类与引用、版本升级向导、单据与数据页（含导出与数据权限）、字段变更留痕、发起/审批体验、控件与声明式联动扩展。

**不做**（明确排除，避免范围蔓延）：

- 不引入第二套表单引擎，不替换 form-create，不放开脚本/表达式执行（`on*`、`hook`、`computed`、`effect.fetch` 永久拒绝）。
- 不做“无流程的独立数据填报表单”；本期单据必须挂在流程实例上。
- 不做服务端草稿（`flow_instance.flow_status=draft` 不参与在线表单发起）；草稿仅前端 localStorage。
- 不做移动端独立包，只做渲染器的响应式适配预留。
- 不做跨库 JSON 字段级索引/BI 看板；数据页只提供“单号/标题/提交人/时间 + 关键字 LIKE”。
- 不做表单模板市场、跨环境导入导出（R3 之后另议）。

### 1.3 评审方法与证据口径

- 后端：逐文件核对 `backend/modules/RuoYi.Modules.Workflow`（Domain/Dtos/Application/Persistence/ReadModels/Controllers）与 `backend/tests`。
- 前端：逐文件核对 `frontend/admin/src/views/workflow`（`form`、`start`、`task`、`components`、`components/designer`）。
- 设计器：解包 `form-create-antd-designer-next@3.5.5` 与 `@form-create/antdv-next@3.3.6` 源码，核对**实际 emit 的 rule 类型/键**、`config.hiddenItem/hiddenMenu` 能力、组件注册位置。
- 结论一律附文件位置或函数名；无法复现的推测不写入缺陷清单。

### 1.4 术语校正

| 术语 | v1.1 定义 |
|---|---|
| 在线表单 | `form_custom='Y'` 且 `form_path` 为 `flow_form.id` |
| 业务表单（外挂） | `form_custom='N'` 且 `form_path` 为前端组件路由（`flowComponentsMap` 登记） |
| 继承 | 节点 `form_custom` 为空时沿用定义级绑定；节点显式 `N`/`Y` 均阻断继承 |
| 办理动作 | 引擎层面只有 `PASS / REJECT / NONE`；页面上的“驳回”= `REJECT` + 目标节点 |
| 任务快照 | 建任务时把解析后的绑定点对（`FormCustom/FormPath`）抄入 `flow_task`，对已建任务具有最高优先级 |

---

## 2. 缺陷与差距清单

### 2.1 P0：正确性缺陷（会产生脏数据、误判或空页面）

| 编号 | 问题 | 证据 | 影响 | 根因 |
|---|---|---|---|---|
| I-01 | **发起列表与发起动作解析表单的顺序相反**：`startable` 定义级优先，`start` 申请节点优先 | `ReadModels/FlowFormQueryHandlers.cs`（`ResolveStartFormId` 定义优先）；`Application/FlowFormCommands.cs`（`ResolveStartFormId` 节点优先） | 列表按 A 表单渲染、后端按 B 表单校验 → `字段 xxx 未在表单中声明，拒绝提交`；或校验口径不一致导致静默放过 | 解析规则在两处各写一遍，且注释互相矛盾 |
| I-02 | **只有“通过”携带表单**：驳回弹窗收集附件/意见但无表单数据；驳回后审批人改过的字段丢失 | `components/approval-modal.vue`（仅 PASS 走 `executeHandle`）；`components/approval-rejection-modal.vue`（只传 `backProcess` 附件/意见） | 审批人补填/修正的字段在驳回时整段丢弃，重新打开回显旧值 | 前端按动作分支选择两个不同端点，未统一 |
| I-03 | **字段权限只有三态**（`editable/readonly/hidden`），无“必填”；键是扁平 `field`，子表单内同名字段互相覆盖；不校验权限键是否仍存在于表单 | `Application/WorkflowFormFieldPermissionConfig.cs`；`rule-schema.ts`（`applyFieldPermissions`）；`FieldPermissionEditor.vue`（3 个选项） | 无法表达“这一步必须补填”；表单改字段后权限静默悬空；子表单权限串味 | 权限模型一期内最小实现，未随表单能力演进 |
| I-04 | **发起节点字段权限不生效**：`StartOnlineFormFlow` 全程未调用 `Parse` | `Application/FlowFormCommands.cs`（`StartOnlineFormFlowCommandHandler`） | “申请人只能填这几项”无法配置，与钉钉申请节点权限不对等 | 权限只在 `execute/handle` 实施 |
| I-05 | **设计器产物与存储契约类型系统性不一致**（比 v1.0 判断更严重）：设计器产出 `datePicker / timePicker / slider / rate / cascader / aTreeSelect / fcRow / col / div / fcTitle / aDivider / aAlert`，契约白名单却是 `date / dateRange / textarea / subForm / group / row / space / title / divider` → 含日期、栅格、标题、分割线的表单保存必报“不允许使用 xx 类型”；`upload` 默认 props 带 `onSuccess: '$FNX:...'`（脚本串）被禁键规则拒绝；运行期未注册 `fcRow/fcTitle`（设计器只把它们注册在 `designerForm` 实例），布局即使落库也渲染为空 | 设计器 `src/config/rule/*.js`、`index.js`、`utils/form.js`；`rule-schema.ts`；`WorkflowFormRuleValidator.cs`；`form-runtime.ts` | 用户以为在正常建表单，实际只能保存输入/数字/单选/多选/下拉/开关六个控件；错误信息无法定位组件；这是“能建”级别的缺陷 | 两份白名单各自演进，没有共享清单（见 I-20） |
| I-07 | **外挂表单（`form_type=1`）在在线表单链路上是半成品**：发起被硬拒，审批详情只显示空态 | `FlowFormCommands.cs`（`外挂表单不支持在线发起`）；`components/approval-details.vue`（`flowComponentsMap` 未命中文案） | 表单库登记了外挂表单却无法使用，语义分叉 | 一期把两类表单塞进同一绑定字段，运行时只支持内置 |
| I-08 | **`(form_code, version)` 无唯一索引**，仅应用层先查后插 | `Persistence/WorkflowEntityMappings.cs`（仅非唯一索引） | 并发下可产生重复版本，`CopyAsNewVersion` 与 `Add` 同时触发时尤其明显 | 一期以 `FormCodeExistsAsync` 兜底 |
| I-19 | **驳回目标节点被静默忽略**：前端通过 `getBackTaskNode` 展示可选节点并提交 `nodeCode`，后端 DTO 注释“保留字段，服务端固定取申请人节点”，引擎恒退到申请节点 | `Dtos/FlowEngineDtos.cs`（`FlowBackProcessBo.NodeCode`）；`Application/WarmFlowEngine.cs`（`BackProcessAsync` 固定 `applyNodeCode`）；`components/approval-rejection-modal.vue` | 用户以为退到指定节点，实际退到申请人；审批链路不可预期 | 端点实现早于弹窗能力，字段未接线 |

### 2.2 P1：资产与数据模型缺口（与钉钉差距主体）

| 编号 | 问题 | 影响 |
|---|---|---|
| I-09 | **表单数据没有单据实体**：`formData` 只是 `flow_instance.variable` 里的 JSON；`businessId = ONLINE-{guid}`，无可读单号 | 无法按表单查询/筛选/导出/统计；无法建索引；列表只能按流程维度看 |
| I-10 | **表单不是一等资产**：无分类/分组、无“被哪些定义/节点引用”清单、无预览试填、无数据页；设计器下拉是 `parentId="0"` 的扁平树 | 表单多了以后不可管理，失效只能“试错”，管理员无法判断影响面 |
| I-11 | **版本治理缺失**：升级只能“复制表单 → 发布 → 手工复制流程定义 → 改绑 → 重新发布”；被引用表单不能失效；同一 `formCode` 可多个版本同时 `is_publish=1` | 升级路径不可操作，长尾旧版本堆积，无法回答“当前最新是哪个版本” |
| I-12 | **无字段级变更留痕 UI**：`flow_his_task.variable` 每个动作已保存全量快照（含 `formData`），但没有 diff、没有展示 | 无法回答“谁把金额从 1000 改成 8000”，审计只能靠翻流程变量弹窗（数据已具备，缺展示） |
| I-13 | **无草稿、无数据权限**：发起前不能暂存；数据可见性完全由“实例参与人”决定 | 长表单填一半丢失；“谁能看这张表单的全部数据”无法配置 |

### 2.3 P2：一致性与体验

| 编号 | 问题 | 影响 |
|---|---|---|
| I-06 | 设计器 3.5.5 依赖引擎 `^3.3.3`、运行期 3.3.6，**版本本身兼容**；监控项：设计器升级可能引入新键 | 升级设计器后需重跑契约用例；不作为本轮修复项 |
| I-14 | 设计器“远程数据源”（`effect.fetch`）保存即被丢弃，无提示；`computed/hook` 落库即被禁键拒绝。**联动（`control`）本身已透传可用**（v1.0 表述有误） | 用户配置的远程选项静默失效；需在面板提示“本系统仅支持静态选项” |
| I-15 | 子表单/布局内字段：`CollectFieldRules` 不递归 `children`，子表内必填无法服务端校验；`ValidateData` 按扁平字段名收集，嵌套同名字段互相覆盖；前端 `stripHiddenFields` 已定义未接入 | 子表单是“校验与权限的黑洞”；隐藏字段的处理意图与实现不一致 |
| I-16 | 发起页为单一平铺列表：无分类/搜索/常用/最近；标题预填但可空；无默认值；无草稿 | 流程一多就不可用；无“最近使用”导致重复找 |
| I-17 | 5 个任务页（待办/全部待办/已办/我发起/抄送）近乎复制粘贴；实例列表无表单列、无按表单筛选、无导出 | 规格漂移（改一处漏四处）；管理员无法从实例视角定位单据 |
| I-18 | 无表单打印/分享链接；已发布表单无试填（通用表格 PDF 导出已由 `IPdfExporter` 提供） | 工作流表单专属打印/分享仍缺；通用 PDF 导出已落地 |
| I-20 | **双端契约各自手写、无共享样例**：`WorkflowFormRuleValidator` 注释宣称与前端共用 `workflow-rule-fixture.json`，该文件不存在；C# 与 TS 白名单、键表、禁键表三份手工维护 | I-05 的直接成因；任何一侧改动都无法被测试发现 |

### 2.4 与钉钉的差距矩阵

| 维度 | 钉钉 | 当前 | 差距 | 对应批次 |
|---|---|---|---|---|
| 表单资产 | 表单库 + 分组 + 版本 + 引用关系 | 扁平列表 + 版本字符串 | 高 | R1 |
| 表单数据 | 单据实体、数据管理、导出、看板、打印 | 实例变量 JSON | 极高 | R2 |
| 表单能力 | 人员/部门/明细表/子表单/联动/公式/校验/附件/打印 | 12 类可用静态控件（面板与契约对齐后）、`control` 联动可用 | 高 | R3 |
| 绑定模型 | 表单与流程解耦，按 id 解析 | 按 id 硬绑，升级要复制定义版本 | 高 | R1 |
| 发起入口 | 工作台分组卡片、搜索、常用、草稿箱 | 单列表 | 中 | R1 |
| 审批体验 | 单据详情 + 字段变更 + 评论 + 附件 + 抄送 | 表单 + 时间线，无变更留痕 | 高 | R1/R2 |
| 权限 | 表单级 + 字段级 + 数据级 | 字段级（3 态，仅审批节点）+ 参与人 | 高 | R0/R2 |
| 版本安全 | 在途实例用启动时快照 | 定义版本已锁 + 任务级表单快照 | 中 | 已具备 |

---

## 3. 产品目标与用户故事

### 3.1 目标形态：三中心

```
表单中心（管理员）                 审批中心（全员）              数据中心（管理员/审计）
├─ 表单分类 + 版本               ├─ 发起（分类/搜索/常用/草稿）   ├─ 单据列表（按表单）
├─ 设计 + 预览 + 试填            ├─ 待办/已办/我发起/抄送        ├─ 详情（表单+留痕+时间线）
├─ 引用关系（定义/节点/实例）     ├─ 单据详情 + 打印             ├─ 导出 Excel
└─ 升级向导（改绑流程）           └─ 驳回也带表单                └─ 数据权限（本人/部门/全部）
```

### 3.2 关键用户故事与验收

| 编号 | 角色 | 故事 | 验收（Given/When/Then） | 优先级 |
|---|---|---|---|---|
| US-01 | 表单管理员 | 我想知道这张表单被哪些流程用着 | 打开表单详情，能看到定义/节点/在途实例三张清单；数字与列表筛选结果一致 | Must |
| US-02 | 表单管理员 | 我想把表单按业务域分组 | 新建分类后，表单库左侧树可筛选，设计器下拉按分组显示 | Must |
| US-03 | 表单管理员 | 我想安全地升级表单版本 | 升级向导列出引用 → 复制新版本 → 复制定义新版本并改绑 → 发布；在途实例仍用旧版本 | Must |
| US-04 | 流程设计者 | 我拖入的组件保存时必须能发布 | 面板只出现契约内组件；含日期/栅格/标题/分割线的表单保存成功；非法规则保存前定位到具体组件并提示 | Must |
| US-05 | 审批人 | 我驳回时改的字段要保留，并能选退回节点 | 驳回走表单办理接口并携带表单；重新打开显示改后值；选择的退回节点生效（命中跳转白名单或明确报错） | Must |
| US-06 | 审批人 | 我只看到该我填的字段 | 节点可配“可编辑/只读/隐藏/必填”，申请节点同样生效；悬空权限键在保存流程时被拒 | Must |
| US-07 | 数据管理员 | 我想按表单看所有单据并导出 | 表单数据页按时间/状态/提交人筛选，导出列与表单字段一致，超限有明确提示 | Must |
| US-08 | 审计 | 我想知道每个字段被谁改过 | 单据详情“变更记录”按节点展示 diff（字段、旧值、新值、人、时间），来源为历史任务快照 | Should |
| US-09 | 发起人 | 我想快速找到要发起的流程，填一半不丢 | 发起页有分类、搜索、常用/最近；标题必填；表单内容按流程暂存在浏览器，提交/清空后删除 | Should |
| US-10 | 发起人 | 我想打印审批完成的单据 | 单据详情提供打印视图（A4，字段+审批意见+时间线） | Could |

### 3.3 成功指标

- 20 条缺陷全部关闭，且有单测/走查证据（不接受“口头确认”）。
- 设计器面板内的**每个**组件：拖入 → 保存 → 发布 → 发起渲染一致（人工矩阵 + 契约用例双兜底）。
- 新表单从创建到首个实例审批完成的中位耗时 ≤ 10 分钟（管理员视角）。
- “提交被拒但填了内容”类工单归零（I-01/I-05 的直接目标）。
- 全量门禁（Arch/Contract/Unit/Workflow.Tests/离线 Integration/前端三件套）保持全绿。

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
  Application ITransactionalCommand：发起、办理（PASS/REJECT）（同事务写变量 + 单据投影）
              WorkflowFormRuleValidator（schema/data/fields/permissions 四职责）
  ReadModels  FreeSql ISelect → DTO（列表/详情/引用/单据/变更记录），OrderByMapper 排序白名单
  Persistence IEntityMappingContributor 显式映射 + 唯一索引；DataPermissionExtensions 数据范围
```

### 4.2 架构决策（ADR）

| 决策 | 内容 | 理由 |
|---|---|---|
| **D1 绑定解析单一入口** | `Domain/WorkflowFormBinding.Resolve(task?, node?, definition?)` 返回 `(Kind, FormId?, Route?)`；优先级 **任务快照 → 节点 → 定义**，节点显式 `N/Y` 阻断继承，空串才回落。`startable / start / execute/load / hisLoad / execute|hisLoad / instance` 全部调用，禁止各处自行 `long.TryParse` | I-01 的根因是“规则写了两遍且顺序相反”；任务快照优先级保证在途任务不受定义改绑影响 |
| **D2 控件清单即契约** | 以设计器**实际产物类型**为唯一词汇（见下表），抽出 `docs/contracts/workflow-form-controls.json`（类型、是否容器、值类型、面板项、是否 R0 开放）；C# 与 TS 各自用测试锁定清单，前端面板用 `config.hiddenItem` 派生 | I-05/I-20 的根因是“两份白名单手抄”；词汇直接采用设计器类型，归一化不再做类型映射 |
| **D3 单据是查询投影，变量是唯一真源** | 新增 `flow_form_data`，在发起/办理（PASS/REJECT）同一事务内 upsert；**不设 status 列**（join `flow_instance.flow_status` 派生）、**不建留痕表**（复用 `flow_his_task.variable`）、**不建单号规则表**（业务 id 用雪花生成） | 投影只解决“跨实例按表单查询/导出”，不复制状态与历史，避免对账、同步、规则三套机制 |
| **D4 字段权限四态 + path 键** | `editable / readonly / hidden / required`，键为字段 path（子表单 `parent.child`）；保存流程定义时校验键存在于绑定表单；`required` 与 `hidden` 冲突时 hidden 优先，`readonly + required` 表示必须有历史值 | 对齐钉钉“该节点必填”；path 解决子表单串味；悬空校验避免静默失效 |
| **D5 外挂表单只做登记** | `form_type=1` 不进入“在线表单”下拉与发起页；绑定为 `form_custom='N'` 时按业务组件路由渲染，未登记则提示“该表单由业务页面承载”并给 `formPath` | 在线表单链路不支持路由型表单，收敛比补全更符合投入产出 |

**D2 控件词汇表（R0 定稿，来源：设计器 `config/rule/*.js` 实际 emit）**

| 面板项 | rule.type | 值类型 | R0 | 说明 |
|---|---|---|---|---|
| 输入框 / 多行输入 / 密码 | `input`（props.type=textarea/password） | string | ✅ | 密码面板项 R0 隐藏（无实际用途） |
| 数字 | `inputNumber` | number | ✅ | |
| 单选 / 多选 / 下拉 | `radio` / `checkbox` / `select` | string·number·array | ✅ | |
| 开关 | `switch` | boolean | ✅ | |
| 日期 / 日期区间 / 时间 / 时间区间 | `datePicker` / `timePicker`（props 区分 range） | string / string[] | ✅ | 归一化时补 `props.valueFormat`（`YYYY-MM-DD` / `HH:mm:ss`），避免提交 dayjs 对象 |
| 滑块 / 评分 | `slider` / `rate` | number | ✅ | |
| 级联 / 树选择 | `cascader` / `aTreeSelect` | string·number·array | ✅ | 仅静态 `options/treeData`；`effect.fetch` 丢弃 |
| 人员 / 部门 | `userSelect` / `deptSelect` | string / string[] | ✅（R3-01） | 值为办理人存储标识（用户纯 id、部门 `dept:<id>`）；选项走 `/warm-flow/handler-result` 远程检索，已选回显走 `/warm-flow/handler-feedback` |
| 字典 | `dictSelect` | string·number / array | ✅（R3-01） | `props.dictType` 指向字典类型，选项复用字典缓存 |
| 金额 | `inputNumber` | number | ✅（R3-01） | 面板项「金额」预置 `precision=2 / min=0 / prefix=¥`，不新增类型 |
| 子表单 / 分组 | `group` / `subForm` | array / object | ✅（R3-02） | 子规则存 `props.rule`（form-create 运行时组件契约）；字段 path 为 `parent.child`；子表内必填/类型/未知键按行校验 |
| 栅格 / 列 / 间距 | `fcRow` / `col` / `div`（`native+wrap`） | — | ✅ | 运行期需注册 `fcRow` |
| 标题 / 分割线 / 提示 | `fcTitle` / `aDivider` / `aAlert` | — | ✅ | 运行期需注册 `fcTitle` |
| 上传 | `upload` | array | ✅（R3-03） | 受控组件（设计器内置面板项隐藏，拖拽项只产白名单属性）；存储契约 `props` 仅 `multiple/maxCount/accept/disabled/placeholder`，数据为 `{ossId,name,url}` 数组；上传落 `sys_oss`，提交时仅校验新增引用的归属 |
| 富文本 / HTML / 按钮 / 表格 / 选项卡 / 折叠 / 图片 / 标签 / 穿梭框 / 树 | `fcEditor` / `html` / `aButton` / `fcTable` / `aTabs` / `aCollapse` / `aImage` / `aTag` / `aTransfer` / `tree` / `tableForm` | — | ⛔ | 超出本期契约；面板隐藏，粘贴 JSON 保存时报错 |

说明性文案沿用既有「文字（`div`）」「提示（`aAlert`）」面板项，不新增重复控件。

子表单/分组的子规则统一放在 `props.rule`（form-create 运行时与设计器同源契约），布局容器的子项仍用 `children`；双端校验器显式拒绝把子规则放到 `children`、或在非子表单控件上夹带 `props.rule`，避免运行时静默忽略。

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
| 唯一索引 `uk_flow_form_code_version(form_code, version)` | 关 I-08；草稿删除改物理删除（C-14） |
| 新增 `category_id bigint null` + `idx_flow_form_category` | 关 I-10 |
| 绑定仍为纯数字 id | v1.0 的“编码@版本”已删除（C-05）；升级=复制新行 + 改绑 id |

**`flow_form_data`（新增，单据投影）**

| 列 | 类型 | 说明 |
|---|---|---|
| `id` | bigint PK | 雪花（`SnowflakeId.NextId()`） |
| `form_id` / `form_code` / `form_version` | bigint / varchar(40) / varchar(20) | 单据归属，版本固化 |
| `definition_id` / `instance_id` | bigint | 关联流程；`instance_id` 唯一索引 |
| `business_id` | varchar(64) | 复制 `flow_instance.business_id`（发起时 `{formCode}-{snowflake}`，可读单号） |
| `business_title` | varchar(200) | 标题 |
| `data` | longtext | 当前全量 JSON（与 `instance.variable.formData` 同事务一致） |
| `create_by` / `create_dept` / `create_time` / `update_time` / `del_flag` | — | 数据权限与审计 |

索引：`uk_flow_form_data_instance(instance_id)`、`idx_flow_form_data_form_time(form_code, create_time)`、`idx_flow_form_data_creator(create_by, create_time)`。
**不设** `status`（C-06）、**不建** `flow_form_data_history`（C-07）、**不建** `flow_form_code_rule`（C-08）。

### 4.4 端点契约（新增/调整）

| 方法 | 路径 | 权限 | 批次 | 说明 |
|---|---|---|---|---|
| POST | `/warm-flow/execute/handle` | `workflow:task:edit` | R0 | 已存在；扩展为 PASS/REJECT 均携带 `formData`，REJECT 携带 `nodeCode` 目标节点 |
| POST | `/workflow/task/backProcess` | `workflow:task:edit` | R0 | 保留（业务表单节点用）；`nodeCode` 生效，命中跳转白名单否则报错 |
| GET | `/workflow/form/{id}/references` | `workflow:form:query` | R0 | 定义/节点/在途实例三张清单；失效/删除共用 |
| GET | `/workflow/form/category/tree` | `workflow:form:list` | R1 | 表单分类树 |
| POST/PUT/DELETE | `/workflow/form/category[/{id}]` | `workflow:form:category:*` | R1 | 分类维护 |
| POST | `/workflow/form/{id}/upgrade/preview` | `workflow:form:publish` | R1 | 返回待改绑的定义版本清单 |
| POST | `/workflow/form/{id}/upgrade/apply` | `workflow:form:publish` | R1 | 复制定义版本 + 批量改绑（不自动发布） |
| GET | `/workflow/form/{id}/data/list` | `workflow:form:data:list` | R2 | 单据分页（按表单 + 数据权限，状态由实例派生） |
| GET | `/workflow/form/data/{dataId}` | `workflow:form:data:query` | R2 | 单据详情（含变更记录） |
| POST | `/workflow/form/{id}/data/export` | `workflow:form:data:export` | R2 | Excel 导出（动态列） |
| GET | `/workflow/form/data/statistics` | `workflow:form:data:list` | R2 | 概览卡片（数量/状态分布，按实例状态分组） |

约定：静态段（`list/published/startable/data/category`）必须声明在 `{id:long}` 之前；全部走 `R<T>` 包装；导出复用 `IExcelExporter` + `IExcelExportNaming`；分页排序走 `OrderByMapper`。

### 4.5 校验器职责边界（不扩张成“业务规则引擎”）

| 方法 | 职责 | 允许 | 禁止 |
|---|---|---|---|
| `ValidateSchema` | 结构白名单 | D2 清单内的类型/键、大小、深度、节点数、字段名 | 求值、渲染、DOM 操作 |
| `ValidateData` | 提交数据 | 未知字段拒绝、必填、四态权限中的 required、基础类型 | 跨字段业务规则 |
| `ExtractFields` | 字段元数据 | 递归 `children` 与子表单 `props.rule`，输出累积 `parent.child` 路径（字段权限/导出/数据校验共用） | 推断业务含义 |
| `ApplyFieldPermissions` | 四态应用 | hidden 剥离、readonly 覆盖、required 交给 ValidateData | 依赖前端传“哪些字段隐藏” |
| `ValidatePermissions`（新） | 权限键有效性 | 校验权限键必须是表单中存在的 path，返回悬空键清单 | 保存期阻断而非运行期静默 |
| `ValidateValidation`（新） | 字段校验形状 | `validate` 条目键、required/pattern/min/max 类型与范围、正则可编译（≤512 字） | 自定义 validator / 脚本 |

`control`（联动）在 R0 原样保留（设计器一等功能）；R3-04 落实声明式联动契约：

- **形状白名单**（双端同口径，词表登记在 `docs/contracts/workflow-form-controls.json` 的 `control` 段）：条目只允许 `value / rule / method / condition`；`rule` 为同层字段名数组（字段名遵循 FIELD_PATTERN）；`method` 缺省或 `required / disabled / display`；`condition` 缺省按 `==`，允许 `== != > >= < <= in notIn empty notEmpty`。`handle / prepend / append / child`、函数值与 `on*` 一律拒绝。
- **服务端兜底语义**（只认声明式规则，不执行函数）：条件按控制字段的当前值求值；缺省/`display` 条目条件不满足即隐藏目标字段（`hidden` 优先于 `required`），匹配任一显隐条目则放行；`required` 条目匹配时追加必填；`disabled` 条目匹配时用历史值覆盖目标字段（与节点 readonly 同路径语义）。子表单行内的联动由前端运行期生效，服务端仅做形状校验（行级求值差异过大，不进入本期契约）。

字段校验（R3-05）统一为 `required / pattern / min / max` 四项：词表登记在共享清单 `validate` 段，设计器 `mode` 写法在保存前归一化为对应键（`notRequired` 丢弃）；服务端只对已填值求值（pattern 仅作用于文本，min/max 对数字按数值、文本按长度、数组按元素数，空值交给 required），正则求值带 200ms 超时，规则自带 `message` 时优先作为错误文案。`email/validator` 等未登记 mode 保存即拒绝，避免运行期与服务端口径分叉；双端用例集 `docs/contracts/workflow-form-validation-cases.json` 由 C# 与 vitest 共同消费。

### 4.6 事务与一致性

- 发起 `StartOnlineFormFlowCommand`：解析绑定（D1）→ 校验定义/表单状态 → 校验数据 + 申请节点权限（D4）→ 生成 `businessId = {formCode}-{SnowflakeId.NextId()}` → `engine.StartAsync` → 完成申请任务 → upsert `flow_form_data`（同事务）。
- 办理 `ExecuteFlowFormCommand`：解析绑定（D1）→ 权限四态 → `engine.CompleteAsync`（PASS 或 REJECT + `TargetNodeCode`）→ upsert 单据投影（同事务）。驳回同样走此链路。
- 终止/撤销/作废：引擎改实例状态；单据**无需**任何同步（状态由 join 派生，C-06）。
- 无对账任务（C-09）；如运维需要，投影可由 `flow_instance.variable` 一次性重建（脚本，不常驻）。

### 4.7 权限模型

| 层 | 机制 | 说明 |
|---|---|---|
| 菜单 | 种子 `WorkflowDirId` 下新增“表单数据”（隐藏或独立页） | 与表单库并列 |
| 按钮 | `workflow:form:data:list/query/export`、`workflow:form:category:add/edit/remove`（分类树读取复用 `workflow:form:list`，不再单设 `category:list`） | 只新增，不改写既有码 |
| 数据 | `DataPermissionExtensions.ApplyDataPermissionAsync<FlowFormData>(..., x => x.CreateDept, x => x.CreateBy, "workflow:form:data:list")` | 复用角色数据范围；“本人/本部门/全部”由角色决定 |
| 单据详情 | 双重校验：数据范围 + 实例参与人（发起人/办理人/抄送人） | 防止“有数据权限但不在流程里”的人看到明细字段 |
| 字段 | 节点 `ext.FormFieldPermissionEnum` 四态 | 前端渲染 + 服务端覆盖 + 保存期悬空校验 |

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
  form-data-detail.vue # 新增：表单 + 变更记录 + 时间线 + 打印
docs/contracts/workflow-form-controls.json  # 新增：双端共享控件清单
```

约定：列表统一 `withDefaultVxeGridOptions` + `useTableQuery`；菜单权限用 `v-access:code`；单据动态列由 `/workflow/form/{id}/fields` 派生，不硬编码。

---

## 5. 批次计划

### R0 · 缺陷修复（7.2 人日，无模型变更）

**目标**：关闭全部 P0，消除“提交被拒/校验绕过/空页面/建了存不了”。

| ID | 任务 | 主要文件 | 人日 | 依赖 | 验收 |
|---|---|---|---|---|---|
| R0-01 | 新增 `WorkflowFormBinding.Resolve`（任务快照→节点→定义），5 个入口收敛；`startable` 与 `start` 顺序统一 | `Domain/WorkflowFormBinding.cs`（新）、`FlowFormCommands.cs`、`FlowFormQueryHandlers.cs`、`WarmFlowDesignerQueryHandlers.cs` | 1.0 | — | 矩阵单测：快照/节点/定义 × 5 入口结果一致；含节点显式 N 阻断继承 |
| R0-02 | 办理动作统一：PASS/REJECT 均携带表单（REJECT 带目标节点）；`backProcess` 生效 `nodeCode`；驳回弹窗加载表单 | `FlowFormCommands.cs`、`FlowEngineCommands.cs`、`WarmFlowEngine.cs`、`approval-modal.vue`、`approval-rejection-modal.vue`、`actions/flow-actions.vue` | 1.2 | R0-01 | 驳回后重新打开显示改后值；选择节点被尊重或明确报“不允许退回该节点” |
| R0-03 | 字段权限四态 + path 键 + 悬空键校验；发起节点应用权限 | `WorkflowFormFieldPermissionConfig.cs`、`WorkflowFormRuleValidator.cs`、`FlowFormCommands.cs`、`rule-schema.ts`、`FieldPermissionEditor.vue` | 1.5 | R0-01 | 四态用例；悬空键保存被拒并提示键名；申请节点隐藏/必填生效 |
| R0-04 | 控件清单：建 `workflow-form-controls.json`，按设计器实际类型重写双端白名单；`config.hiddenItem` 裁剪面板；保存定位非法组件；运行期注册 `fcRow/fcTitle`；归一化补 `valueFormat` | `docs/contracts/workflow-form-controls.json`（新）、`rule-schema.ts`、`WorkflowFormRuleValidator.cs`、`form-runtime.ts`、`form/design.vue` | 1.5 | — | 面板 12 类组件全部可保存/发布/渲染；粘贴非法 JSON 能定位字段；上传项不可见 |
| R0-05 | 表单引用清单端点 + 列表“引用数”列 + 失效前展示清单；两处 `HasReference` 合并复用 | `FlowFormController.cs`、`FlowFormQueryHandlers.cs`、`FlowFormRepository.cs`、`form/index.vue` | 1.0 | — | 清单与筛选结果一致；失效按钮先弹清单 |
| R0-06 | `(form_code, version)` 唯一索引 + 冲突中文提示；草稿删除改物理删除 | `WorkflowEntityMappings.cs`、`FlowFormRepository.cs` | 0.5 | — | 并发创建同版本仅 1 条成功；删除草稿后可重建同版本 |
| R0-07 | 外挂表单收敛：下拉/发起剔除；详情提示并给路由跳转 | `FlowFormQueryHandlers.cs`、`approval-details.vue`、`FlowPropertiesPanel.vue` | 0.5 | R0-01 | 外挂表单不出现在在线表单下拉；详情提示可点击跳转 |

**退出标准**：P0 全关；`RuoYi.Modules.Workflow.Tests` 新增 ≥ 14 条用例；Arch/Contract 全绿（权限基线只新增）；前端三件套通过；设计器组件人工矩阵走查通过。

### R1 · 资产化与体验（7.8 人日，含缓冲约 2.5 人周）

**目标**：表单成为可管理资产；发起/审批接近钉钉范式。

| ID | 任务 | 人日 | 依赖 | 验收 |
|---|---|---|---|---|
| R1-01 | 表单分类：表 + 端点 + 列表左侧树 + 设计器下拉分组 + 发起页分组 | 1.5 | R0 | 分类树筛选正确；`category_id` 落库 |
| R1-02 | 表单详情页：基本信息/字段清单/引用/版本历史/预览与试填 | 1.2 | R1-01/R0-05 | 试填不落库；预览与运行时渲染一致 |
| R1-03 | 版本升级向导：预览影响面 → 复制表单版本 → 复制定义版本 → 批量改绑 → 逐条发布 | 1.2 | R1-02 | 有实例的定义走“复制新版本”；旧实例仍用旧表单 |
| R1-04 | 发起中心改版：分类/搜索/常用/最近/标题必填（前后端）/默认值/localStorage 草稿 | 1.2 | R1-01 | 刷新页面草稿恢复；提交或清空后删除；空态/无权限态/窄屏可用 |
| R1-05 | 抽 `task-workbench.vue`，5 个任务页改造；实例列表补表单列/筛选/导出 | 1.5 | — | 5 页行为等价；改一处五处生效 |
| R1-06 | 单据详情页（只读表单 + 变更记录入口 + 时间线 + 附件 + 打印样式） | 1.2 | R0-02 | 打印 A4 不分页错位；只读无提交按钮 |

### R2 · 数据层（5.8 人日，含缓冲约 2 人周）

**目标**：单据可查、可导、可审计、可授权。

| ID | 任务 | 人日 | 依赖 | 验收 |
|---|---|---|---|---|
| R2-01 | `flow_form_data` 映射与索引（无 status/无留痕表/无单号规则） | 0.5 | — | CodeFirst 生成表；`uk_instance` 存在 |
| R2-02 | 发起/办理（PASS/REJECT）同事务 upsert 投影；业务 id 改雪花单号 | 1.2 | R2-01/R0-03 | 变量与投影一致；失败整体回滚；终止/撤销无需同步 |
| R2-03 | 单据列表/详情/统计查询 + 动态列 + 数据权限 + 参与人双重校验 | 1.5 | R2-02 | 筛选与数据权限叠加正确 |
| R2-04 | Excel 导出（动态列 + `ExportMaxRows` 上限 + 配置清单登记） | 1.0 | R2-03 | 超限返回中文提示；`config.manifest.json` 已登记 |
| R2-05 | 变更记录 UI：按 `flow_his_task.variable` 快照 diff（按节点展示字段/旧值/新值/人/时间） | 0.8 | R2-02 | 一次改 3 个字段产生 3 条 diff；驳回也留痕 |
| R2-06 | 权限码/菜单/字典种子 + Contract 基线 + 数据权限 E2E | 0.8 | R2-03 | 本人/部门/全部三档通过；`SeedPermissionCoverageTests` 绿 |

### R3 · 表单能力（7.7 人日，含缓冲约 2.5 人周，可按控件分批交付）

| ID | 任务 | 人日 | 依赖 |
|---|---|---|---|
| R3-01 | 控件扩展：人员/部门/字典/金额/说明等（清单 + 双端 + 运行期组件） | 1.5 | R0-04 |
| R3-02 | 子表单/布局递归：字段 path 收集、子表内必填服务端校验、嵌套同名字段隔离、行级只读 | 1.5 | R3-01/R0-03 |
| R3-03 | 附件字段：受控上传组件（清洗 `onSuccess/action`，落 `sys_oss`）、多文件数组 `{ossId,name,url}`、新增引用归属校验（管理员豁免） | 1.0 | R3-01 |
| R3-04 | 声明式联动：`control` 形状白名单（双端 + 共享词表）；服务端落实显隐/required/disabled（只认声明式规则，子表单行内仅形状校验） | 1.2 | R3-01 |
| R3-05 | 校验规则统一：共享词表（required/pattern/min/max）+ 双端用例集；设计器 mode 写法归一化；服务端求值与正则超时 | 1.0 | R3-01 |
| R3-06 | 打印模板（可选，视验收需要；通用 PDF 导出已可用） | 1.0 | R1-06 |

**关键路径**：R0-01 → R0-02/R0-03 → R1-03 → R2-01/R2-02 → R2-03/R2-04；R3 与 R2 可并行（不同文件域）。

### 5.1 里程碑

| 里程碑 | 内容 | 可演示结果 |
|---|---|---|
| M0（R0） | 止血 | 设计器拖什么都能发布；驳回保留字段且退到指定节点；申请人字段权限生效 |
| M1（R1） | 资产化 | 表单分类/详情/引用/升级向导 + 统一工作台 + 发起草稿 |
| M2（R2） | 数据化 | 表单数据页 + 导出 + 变更记录 + 数据权限 |
| M3（R3） | 能力化 | 人员/明细表/附件/联动可用 |

### 5.2 人日汇总

| 批次 | v1.0 | v1.1 | 差异原因 |
|---|---|---|---|
| R0 | 6.1 | 7.2 | +驳回节点接线、+控件词汇重写与运行期组件、+契约 fixture |
| R1 | 8.9 | 7.8 | −编码@版本（删除）、+发起草稿 |
| R2 | 8.6 | 5.8 | −单号规则/对账/留痕表/状态同步 |
| R3 | 8.0 | 7.7 | 控件清单前置到 R0，剩余持平 |
| 合计 | 31.6 | 28.5 | 缓冲后约 8.5 人周（单人） |

---

## 6. 迁移与兼容处理（未发布前提）

| 对象 | 处理 |
|---|---|
| 既有 `flow_form` 数据 | 保留；新增 `category_id` 允许为空；加唯一索引前先跑一次 `form_code + version` 重复检查，演示数据可直接重建 |
| 既有流程定义绑定 | 仍按数字 id；不批量改写；管理员进入升级向导时按需改绑 |
| 既有流程实例 | 不迁移；任务级 `form_path` 已快照，历史渲染不变 |
| 单据表 | 不做双写兼容层；R2-02 只对新发起/办理写投影，演示数据重建 |
| 字段权限存储 | 键从 field 改为 path；演示数据重建（未发布），不写转换脚本 |
| 旧控件类型 | 新建表单全部使用 D2 词汇；演示种子如有旧类型（`date/dateRange/subForm` 等）随种子重写 |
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
| `WorkflowFormBindingTests` | 快照/节点/定义 × 5 入口 × 3 种绑定（Y/N/继承），结果一致（I-01） |
| `FormFieldPermissionTests` | 四态、path 键、悬空键、发起节点生效、hidden 与 required 冲突（I-03/I-04） |
| `ExecuteFlowFormActionTests` | PASS/REJECT 均落表单；REJECT 目标节点命中白名单/越界报错（I-02/I-19） |
| `FormControlManifestTests` | 读 `docs/contracts/workflow-form-controls.json`：C# 白名单一致；每个开放类型样例通过 `ValidateSchema`；`upload` 属性白名单与 `{ossId,name,url}` 数据形状（I-05/I-20） |
| `WorkflowFormAttachmentGuardTests` | 新增引用必须存在且本人上传；历史引用不重复校验；子表单行内附件同样校验；管理员跳过上传人校验（R3-03） |
| `WorkflowFormDeclarativeControlTests` | `control` 形状白名单与共享词表一致；条件不满足隐藏目标、匹配放行；required/disabled/display 服务端语义；hidden 优先于 required（R3-04） |
| `WorkflowFormValidationTests` | `validate` 词表与共享清单一致；形状白名单（mode/required/pattern/min/max/trigger/adapter）；设计器 mode 必填识别；子表行内规则；双端共享用例集（R3-05） |
| `FlowFormReferenceTests` | 引用清单与失效/删除保护一致（I-10） |
| `FormCodeUniqueTests` | 并发唯一索引冲突转中文文案；草稿物理删除后可重建（I-08） |
| `FormDataProjectionTests` | 发起/办理写投影与变量一致；失败回滚；状态 join 派生（I-09） |
| `FormDataPermissionTests` | 本人/部门/全部三档 + 参与人双重校验（I-13） |

**前端（vitest）**

| 用例 | 覆盖 |
|---|---|
| `rule-schema.test.ts` | D2 类型体系、四态权限、path 匹配、`control` 形状白名单（声明式键/词表）、`effect` 丢弃、`valueFormat` 注入、附件属性清洗与引用数组校验、`validate` 形状白名单与双端共享用例集（R3-05） |
| `form-controls.test.ts` | 清单与 `ALLOWED_TYPES`/`hiddenItem` 派生一致；每个开放类型归一化后通过校验 |
| `approval-submit.test.ts` | PASS/REJECT 都走 `executeHandle` 且带 `formData`；REJECT 带目标节点 |
| `start-draft.test.ts` | localStorage 按流程隔离、提交/清空后删除、恢复含标题 |
| `form-data-columns.test.ts` | 动态列与字段元数据一致 |
| `task-workbench.test.ts` | 5 页配置化后行为等价 |

### 7.3 人工走查

- 设计器：拖入 D2 清单内**每个**组件 → 保存 → 发布 → 发起渲染一致；日期区间提交后回显正确；栅格/标题/分割线正常显示。
- 审批：驳回并改 3 个字段、选择中间节点 → 申请人再次提交 → 变更记录三条且节点正确。
- 附件：上传 2 个文件 → 保存发布 → 发起/办理回显可下载；历史附件在其他办理人提交时不报错；粘贴他人的 ossId 被拒。
- 联动：单选切到“其他”显示说明字段并置必填，切回隐藏；只读联动字段在办理时保留发起值；直接调接口提交被隐藏的字段值不影响落库。
- 校验：编号字段 pattern 填错被前后端同时拦截；数字 min/max 越界给出中文提示；设计器「校验规则」选 email 等未登记方式保存时报“校验方式不支持”。
- 数据页：三种数据权限账号各看一次；导出 1 万行边界。
- 升级向导：一个被 3 个定义引用的表单升级，确认旧实例渲染不变。
- 打印：A4 下长表单分页、附件缩略图不溢出。

---

## 8. 风险与回退

| 风险 | 触发信号 | 影响 | 缓解/回退 |
|---|---|---|---|
| 升级向导误改在途流程 | 发布时未拦截有实例的定义 | 在途流程路径变化 | 强制走“复制新版本”；发布前 `HasInstanceAsync` 校验；E2E 断言旧实例不变 |
| 投影与变量不一致 | 抽查发现 `flow_form_data.data` 与实例变量不同 | 数据页展示错 | 同事务写入 + 唯一索引；发现后按实例变量重建投影 |
| 字段权限 path 改造漏改渲染器 | 子表单字段权限不生效 | 越权编辑 | 双端清单 + E2E；四态矩阵用例 |
| 控件词汇重写遗漏设计器类型 | 某面板项保存报“不允许使用” | 建表单受阻 | 清单测试（每个面板项一个样例）；人工矩阵走查 |
| 白名单扩张引入注入面 | 新增控件含 `html`/`on*` | XSS | 清单只加声明式键；校验器四入口；安全用例 |
| 历史快照被后续改造裁剪 | 变更记录缺节点 | 审计不可用 | R2-05 用例锁定 `his_task.variable` 含 `formData`；引擎改造需跑该用例 |
| 数据导出拖垮库 | 大表单全量导出 | 接口超时 | `ExportMaxRows` 上限 + 超限提示；后续可异步 |
| 契约/权限基线漂移 | ContractTests 红 | 无法交付 | 只允许新增；diff 人工审查 |
| R2 延期挤压 R3 | 里程碑偏移 | 能力缺失 | R3 按控件分批，可独立交付 |

---

## 9. 附录

### A. 新增/调整文件清单

**后端**

- `Domain/WorkflowFormBinding.cs`（新）
- `Domain/FlowFormData.cs`、`Domain/FlowFormCategory.cs`（新）
- `Application/Ports/IFlowFormDataRepository.cs`（新）
- `Application/FlowFormDataQueries.cs`、`FlowFormCategoryCommands.cs`（新）
- `Application/WorkflowFormFieldPermissionConfig.cs`（四态）
- `Application/WorkflowFormRuleValidator.cs`（控件词汇、`ValidatePermissions`、四态）
- `Application/WarmFlowEngine.cs`（驳回目标节点）
- `Application/FlowFormCommands.cs`（解析收敛、发起权限、投影写入、雪花业务 id）
- `Application/FlowEngineCommands.cs`（`BackProcessCommand` 接线 `NodeCode`）
- `Persistence/WorkflowEntityMappings.cs`（新表 + 唯一索引）
- `Persistence/FlowFormDataRepository.cs`（新）
- `ReadModels/FlowFormQueryHandlers.cs`、`FlowFormDataQueryHandlers.cs`（新）
- `Controllers/FlowFormController.cs`、`FlowFormDataController.cs`（新）
- `Install/WorkflowInstallSeedContributor.cs`（菜单/按钮）
- `docs/contracts/workflow-form-controls.json`（新，双端共享）
- `tests/RuoYi.Modules.Workflow.Tests/*`、`tests/RuoYi.ContractTests/Baselines/*`

**前端**

- `src/api/workflow/form/{index.ts,model.d.ts}`（引用/升级/分类）
- `src/api/workflow/form-data/{index.ts,model.d.ts}`（新）
- `src/views/workflow/form/index.vue`、`design.vue`、`detail.vue`、`data.vue`
- `src/views/workflow/form/components/rule-schema.ts`（词汇/四态/归一化）
- `src/views/workflow/components/form-runtime.ts`（`fcRow/fcTitle` 注册）
- `src/views/workflow/task/task-workbench.vue`（新）+ 5 个任务页
- `src/views/workflow/components/{form-render.vue,form-data-detail.vue,approval-modal.vue,approval-details.vue,approval-rejection-modal.vue,actions/flow-actions.vue}`
- `src/views/workflow/components/designer/mimic/panels/{ApprovalNodePanel.vue,FieldPermissionEditor.vue,FlowPropertiesPanel.vue}`
- `src/views/workflow/start/index.vue`

### B. 菜单/权限/字典 ID 建议

> 实施时以 `SeedPermissionCoverageTests` 与 ID 占用检查为准，只允许新增；状态展示复用既有字典 `wf_business_status`（2100），不新增状态字典。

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

### C. 新增配置键（必须登记 `backend/config.manifest.json`）

| 键 | 默认 | 消费方 | 说明 |
|---|---|---|---|
| `Workflow:FormData:ExportMaxRows` | `10000` | `FlowFormDataController` 导出 | 超过直接拒绝并提示缩小范围 |

### D. 术语

| 术语 | 定义 |
|---|---|
| 表单资产 | 表单库中的一条记录，含编码、分类、版本、状态、内容 |
| 绑定 | 流程定义或节点指向某个表单资产（在线表单=id，业务表单=组件路由） |
| 单据 | 一次流程实例对应的表单数据投影（`flow_form_data`） |
| 变更记录 | 由 `flow_his_task.variable` 相邻快照计算出的字段级 diff（不单独落表） |
| 四态权限 | `editable / readonly / hidden / required` |

---

## 10. 结论

当前实现已经跨过“能不能用”的门槛，问题集中在**规则写了两遍（绑定解析）**、**契约词汇两套（设计器与白名单）**、**资产没有元数据（分类/引用/版本）**、**数据没有实体（单据/查询）**、**权限模型过窄（三态/扁平键）**五个结构性缺口。五者都不是架构方向错误，而是收敛与补齐：

1. 用一个解析器消灭 I-01/I-19 这类“两边各写一遍”的缺陷；
2. 用一份控件清单消灭 I-05/I-20 的“建了存不了”，顺带补齐运行期组件；
3. 用一张分类表 + 一个引用端点让表单可管理；
4. 用一张单据投影让数据可查、可导（状态派生于实例，留痕复用历史快照，不引入同步/对账/单号规则三套机制）；
5. 用四态 + path 权限把审批端对齐钉钉。

按 R0 → R1 → R2 → R3 推进，R0 七个半人日即可消除所有会产生错误数据的缺陷，其余批次按里程碑独立可交付。
