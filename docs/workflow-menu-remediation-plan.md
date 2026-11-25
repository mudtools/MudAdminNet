# 工作流菜单缺陷修复与功能完善实施计划（评审修订版）

| 项 | 内容 |
|---|---|
| 文档角色 | 工作流菜单信息架构与功能闭环的实施计划（产品决策 + 架构方案 + 测试方案） |
| 状态 | 已按 Phase 0～4 实施；后端全部测试与前端 typecheck/test:unit 通过（2026-11-25），§10.2 手工验收待在部署环境执行 |
| 修订时间 | 2026-11-25 |
| 适用代码 | `backend/modules/MudAdmin.Modules.Workflow`、`backend/framework/MudAdmin.Infrastructure/Install`、`frontend/admin/src/views/workflow`、`frontend/admin/src/api/workflow` |
| 上游依据 | 2026-11-25 工作流菜单产品审查结论；能力口径以 [workflow-system-completion-plan.md](./workflow-system-completion-plan.md) 为准 |
| 硬约束 | 项目未发布：不保留兼容层、不做双入口过渡、不留影子菜单；权限码字符串冻结；种子是菜单唯一来源；不新增依赖、不引入 E2E 框架 |

---

## 0. 评审结论

本轮复核逐项核对了原计划的问题证据、方案可行性与必要性，并检查了前后端链路和重复实现。结论：**主干判断成立，但有 1 处误判、1 处过度设计、2 处方案不完整、若干证据链接错误**，已在本文修订。

### 0.1 产品经理视角

| 结论 | 说明 |
|---|---|
| 问题真实存在 | M-01（重编辑断链）、M-03（“部署”语义错位且分类依赖页面选择）、M-04（消息投递有权限无入口）、M-05（历史删除有接口无 UI）、M-06（批量审批权限挂错菜单）、M-07（统计接口无 UI）、M-08（两套详情能力不一致）、L-01/L-02（一级目录平铺、示例业务占一等入口）均可复现。 |
| M-02 原方案会砍掉可用能力 | 监听器路径控件是 `AutoComplete`，允许直接输入类路径/表达式；后端 `WorkflowListenerDispatcher` 对 `#{...}`、`${...}`、`@bean` 表达式有真实执行分支。空下拉只代表“没有宿主 SPI 注册”，不代表监听器不可用。**修订为保留编辑区 + 空列表提示，不隐藏整块。** |
| M-10 不必要 | 设计器已具备同编码版本列表、只读对比、复制为新版本（`MimicDesigner` + `VersionDiffDrawer`）。在定义列表再加“版本抽屉”是第二套入口，收益低、回归面大。**本计划不实施 M-10。** |
| 业务闭环需要补两个细节 | 请假业务主键是 `leave:{id}`，不是裸数字；表单数据页用户的权限可能只有 `workflow:form:data:*`，没有 `workflow:instance:query`，统一详情不能强行走实例接口。 |
| 范围控制 | 不做旧 URL 重定向、不做权限码改名、不做版本回滚写入；项目未发布，允许一次性重排菜单。 |

### 0.2 系统架构师视角

| 结论 | 说明 |
|---|---|
| 菜单对账必须做 | 当前 `EnsureMenusAsync` 只插入缺失行，已存在行永不更新。不先补对账，Phase 3 的改名/移位在已安装库上不会生效。 |
| 祖先目录不能用“补授权行”解决 | 原计划的“给 `sys_role_menu` 补祖先目录授权”会修改授权数据，需要会话刷新，且把“容器可见”与“功能授权”混在一起。**修订为路由读侧祖先闭包**：`GET /system/menu/getRouters` 在按角色过滤后，只为已授权叶子补齐可见的 `M` 目录祖先，不写 `sys_role_menu`。 |
| 详情合并必须尊重权限边界 | 表单数据页只要求 `workflow:form:data:query`；实例详情要求 `workflow:instance:query`。统一组件必须提供“仅单据投影”模式，不能把表单数据页强行耦合到实例接口。原计划“dataId 先取 businessId 再走完整详情”会制造 403。 |
| 契约影响可控 | 对账结果新增 `MenuUpdated`，属于同步报告字段；需同步 DTO、日志、SeedSmoke、前端模型/页面与 OpenAPI 基线。`Perms` 不参与对账，权限基线零变更。 |
| URL 变更影响明确 | 菜单目录 `path` 参与前端 URL 拼接；所有硬编码跳转必须同步。隐藏页继续挂在工作流根下，URL 不变。 |
| 新建流程入口必须唯一 | `design.vue` 与列表新增重复；设计器内部还保留了无 `definitionId` 的“新建草稿”分支。统一收敛为“列表新增 → 打开设计器”，设计器只接受已存在的 `definitionId`。 |

### 0.3 高级程序员视角（重复实现与冗余代码）

| 结论 | 说明 |
|---|---|
| 详情组件不能简单“二选一” | 保留一个详情组件 + 一个中性弹窗外壳，组件内区分“仅单据”与“完整实例”两种数据模式；删除 `form/data-detail-modal.vue` 与 `processInstance/instance-detail-modal.vue`，避免第三份模板。 |
| 版本入口不新增 | 直接复用设计器已有版本能力，删除原 M-10。 |
| 零引用 API 分类处置 | `currentTaskAllUser`、`flowFormDataStatistics` 接 UI；`handlerDict`、`workflowDefinitionXml` 删除前端导出（后端端点保留为对外契约）；`flowPrintTemplateEngines` 删除前端导出（引擎固定为 WORD/HTML，上传扩展名/大小仍需本地映射，远端只回引擎名，接入价值低）。 |
| 监听器不做假 UI | 空 SPI 时保留手动输入能力，仅提示“宿主可通过 `IWorkflowListener` 注册下拉项”，不伪造内置监听器。 |
| 死代码顺手清理 | `spel/data.tsx` 的 `if (true)` 分支、旧 locale key、`designer` 测试里的 `handlerDict` 行一并删除。 |

---

## 1. 审查发现与处置映射

| 编号 | 发现 | 处置 | 优先级 | 阶段 |
|---|---|---|---|---|
| M-01 | 「重新编辑」跳转失效 | 统一 `?businessId=` 契约；修正写入端与读取端；请假页解析 `leave:` 前缀 | P0 | Phase 1 |
| M-02 | 设计器监听器下拉恒空（假入口） | **保留编辑区**，空列表增加 SPI 提示；表达式/类路径监听器仍可输入 | P0 | Phase 1 |
| M-03 | 「部署」实为导入 JSON，且分类依赖页面已选 | 改名「导入流程定义」，分类改弹窗内必填；移除设计页重复新建入口 | P0 | Phase 1 |
| M-11 | 发起成功跳转 `/workflow/task/taskWaiting` 404 | 改为 `/task/taskWaiting`（`我的任务` 目录 path 为 `task`） | P0 | Phase 1 |
| M-04 | 消息投递有权限码、无前端入口 | 事件等待页增加「投递消息」 | P1 | Phase 2 |
| M-05 | 删除已结束实例后端有、前端无 | 已完成实例页接入历史删除端点 | P1 | Phase 2 |
| M-06 | 批量审批权限挂在「全部待办」，UI 只在「我的待办」 | 按钮种子改挂「我的待办」，权限码不变 | P1 | Phase 2 |
| M-07 | 单据统计接口无 UI | 表单数据页增加统计卡 | P1 | Phase 2 |
| M-08 | 两套单据详情实现、能力不一致 | 一个详情组件 + 一个中性弹窗；区分「仅单据」/「完整实例」模式 | P1 | Phase 2 |
| M-09 | 零引用前端 API 导出 | 能低成本接 UI 的接上，重复能力的删导出 | P2 | Phase 2 |
| M-10 | 版本管理分散三处 | **不实施**：设计器已有版本列表/对比/复制，定义列表再加抽屉是重复入口 | — | — |
| L-01 | 一级目录平铺、分组缺失 | 引入四个二级分组目录 | P1 | Phase 3 |
| L-02 | 演示业务「请假申请」当作一等功能 | 改名「请假申请（示例）」并置于末尾 | P2 | Phase 3 |
| L-03 | 旧菜单文案、死代码残留 | 清理 locale key 与 `if (true)` 分支 | P3 | Phase 4 |
| C-01 | 菜单种子只增不改，重排无法生效 | 菜单元数据对账 + 路由读侧祖先闭包 | 前置 | Phase 0 |

---

## 2. 产品目标与范围

### 2.1 目标

- 用户能在任意入口完成「申请 → 被驳回 → 修改 → 重新提交」或「撤销 → 重新编辑」的闭环。
- 已实现的后台能力不再以“有权限无入口”“有接口无页面”的形态存在。
- 菜单按使用场景分组：**设计流程、盯运行、管表单、做集成**四件事一眼可分。
- 菜单层级调整不破坏既有角色授权，不需要管理员手工重新勾选菜单。

### 2.2 范围外

- 不新增流程引擎能力（any/ratio join、补偿、错误/终止/消息抛出事件、超时 terminate 等），详见 §12。
- 不做流程/表单版本“回滚写入”，只做查看、对比、复制成新版本。
- 不实现在线表单驳回后的“修改数据再提交”新链路；本项列为产品待确认项（§11 D4）。
- 不改任何权限码字符串、不改控制器端点签名。
- 不新增 E2E 测试框架；前端交互以纯函数单测 + 手工清单验收。

---

## 3. 决定方案形态的架构事实

以下事实均已在当前代码中核实，是本方案的设计前提。

| 编号 | 事实 | 证据 | 对方案的影响 |
|---|---|---|---|
| A1 | 种子写入只插入缺失菜单，不更新已存在行 | `EnsureMenusAsync` 只对不存在的 ID 执行 Insert（`backend/framework/MudAdmin.Infrastructure/Install/InstallSeedWriter.cs:14`） | Phase 3 前必须先做元数据对账 |
| A2 | 路由严格按角色菜单 ID 过滤，不自动补祖先目录 | `MenuQueries.LoadAsync` 对非管理员直接 `Where(menuIds.Contains(...))`（`backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysMenuQueryHandlers.cs:104`） | 新增分组目录后，仅授权叶子的角色会整棵子树消失；必须做读侧祖先闭包 |
| A3 | 权限码进入契约基线，允许新增、禁止变更 | `PermissionCatalogTests` + `Baselines/permissions.baseline.json` | 只调整菜单名称/父子/排序/路径，`Perms` 一律不动 |
| A4 | 目录 `path` 参与前端 URL 拼接 | `parentPath + '/' + menu.path`（`frontend/admin/src/router/access.ts:75`） | 引入分组目录会改变叶子 URL，必须同步硬编码跳转（附录 B） |
| A5 | 隐藏页依赖固定 URL | 定义列表跳 `/workflow/design/index`（`frontend/admin/src/views/workflow/processDefinition/index.vue:173`），表单跳 `/workflow/formDesign/index` | 隐藏页父节点保持 `工作流`，URL 不变 |
| A6 | 表单绑定唯一存储为 `form_binding`（Online / Business），业务主键由实例承载 | `backend/modules/MudAdmin.Modules.Workflow/Domain/WorkflowFormBinding.cs:13` | 业务表单重编辑契约必须基于 `businessId`，不能把 `formPath` 当路由 |
| A7 | 请假业务主键为 `leave:{leaveId}` | `TestLeaveCodes.BusinessIdOf`（`backend/modules/MudAdmin.Modules.Workflow/Application/TestLeaveCommands.cs`） | 请假页收到 `?businessId=leave:12` 时必须解析出数字 ID |
| A8 | 设计器已有版本列表、对比、复制 | `MimicDesigner` 的 `getHisListByKey`/`VersionDiffDrawer`/`handleVersionCopy` | M-10 不实施，避免第二套版本入口 |
| A9 | 单据投影必须关联实例，详情接口按实例参与人校验 | `GetFlowFormDataDetailQueryHandler` 要求 `flow_instance` 存在（`FlowFormDataQueryHandlers.cs:163`） | 表单数据页传入的 `businessId` 一定存在，但仍需仅单据模式避免实例权限耦合 |

---

## 4. 目标信息架构

### 4.1 目标菜单树

```
工作流
├─ 流程管理
│   ├─ 流程定义
│   └─ 流程分类
├─ 表单中心
│   ├─ 表单库
│   └─ 表单数据
├─ 运行监控
│   ├─ 流程实例
│   ├─ 全部任务（原“全部待办”）
│   ├─ 事件等待
│   └─ 监控看板
├─ 平台能力
│   ├─ 流程触发器
│   ├─ 流程连接器
│   ├─ 打印模板
│   ├─ 流程表达式
│   └─ 委托代理
├─ 请假申请（示例）
└─（隐藏）流程设计 / 表单设计 / 表单详情

我的任务
├─ 发起流程
├─ 我发起的
├─ 我的待办
├─ 我的已办
└─ 我的抄送
```

### 4.2 新旧对照（菜单 ID 不变，仅改父子/名称/路径/排序）

| 菜单 ID | 名称（新） | 新父级 | 新 path | 完整 URL | 权限码（不变） |
|---|---|---|---|---|---|
| 1761400000000011620 | 流程定义 | 11701 流程管理 | `definition` | `/workflow/process/definition` | `workflow:definition:list` |
| 1761400000000011622 | 流程分类 | 11701 流程管理 | `category` | `/workflow/process/category` | `workflow:category:list` |
| 1761400000000011621 | 流程实例 | 11630 运行监控 | `instance` | `/workflow/runtime/instance` | `workflow:instance:list` |
| 1761400000000011631 | 全部任务 | 11630 运行监控 | `allTask` | `/workflow/runtime/allTask` | `workflow:task:all` |
| 1761400000000011661 | 事件等待 | 11630 运行监控 | `eventWait` | `/workflow/runtime/eventWait` | `workflow:eventWait:list` |
| 1761400000000011840 | 监控看板 | 11630 运行监控 | `dashboard` | `/workflow/runtime/dashboard` | `workflow:monitor:overview` |
| 1761400000000011670 | 表单库 | 11702 表单中心 | `library` | `/workflow/formCenter/library` | `workflow:form:list` |
| 1761400000000011685 | 表单数据 | 11702 表单中心 | `data` | `/workflow/formCenter/data` | `workflow:form:data:list` |
| 1761400000000011810 | 流程触发器 | 11703 平台能力 | `trigger` | `/workflow/platform/trigger` | `workflow:trigger:list` |
| 1761400000000011820 | 流程连接器 | 11703 平台能力 | `connector` | `/workflow/platform/connector` | `workflow:connector:list` |
| 1761400000000011830 | 打印模板 | 11703 平台能力 | `print` | `/workflow/platform/print` | `workflow:print:list` |
| 1761400000000011801 | 流程表达式 | 11703 平台能力 | `spel` | `/workflow/platform/spel` | `workflow:spel:list` |
| 1761400000000011850 | 委托代理 | 11703 平台能力 | `delegate` | `/workflow/platform/delegate` | `workflow:delegate:list` |
| 1761400000000011638 | 请假申请（示例） | 11616 工作流（不变） | `leave`（不变） | `/workflow/leave`（不变） | `workflow:leave:list` |
| 1761400000000011700 | 流程设计（隐藏） | 11616 工作流（不变） | `design/index`（不变） | `/workflow/design/index` | `workflow:definition:edit` |
| 1761400000000011671 | 表单设计（隐藏） | 11616 工作流（不变） | `formDesign/index`（不变） | `/workflow/formDesign/index` | `workflow:form:edit` |
| 1761400000000011684 | 表单详情（隐藏） | 11616 工作流（不变） | `formDetail/index`（不变） | `/workflow/formDetail/index` | `workflow:form:query` |

新增分组目录（工作流 ID 段 `1761400000000011500 ~ 1761400000000011999` 内）：

| 新 ID | 名称 | path | 图标 | 排序 |
|---|---|---|---|---|
| 1761400000000011701 | 流程管理 | `process` | `material-symbols:account-tree-outline` | 1 |
| 1761400000000011702 | 表单中心 | `formCenter` | `fluent:form-24-regular` | 2 |
| 1761400000000011630（复用） | 运行监控（原“流程监控”） | `runtime` | `icon-park-outline:monitor` | 3 |
| 1761400000000011703 | 平台能力 | `platform` | `material-symbols:extension-outline` | 4 |

「我的任务」排序：`11678 发起流程` 置顶（1），`11629 我发起的`（2）、`11619 我的待办`（3）、`11632 我的已办`（4）、`11633 我的抄送`（5）。

### 4.3 设计取舍

- **目录一律命名路径，不接受空 path**：空 path 会让目录在菜单树里没有稳定路由 key，且拼接逻辑无法保证不丢父级前缀（A4）。
- **隐藏页不分组**：它们只被带参跳转，改变 URL 会波及设计器入口和既有文档（A5）；排序统一放到 90 以后，避免出现在可见兄弟节点之间。
- **请假示例不外迁**：它的 URL 是演示流程 `formPath` 与 `flowComponentsMap` 的键，迁到分组下会同时改种子流程绑定、前端注册表和测试夹具；改名 + 末尾排序即可消除“一等功能”的误导。
- **能力页不合并页面**：触发器/连接器/打印/表达式/委托功能独立，合并会造成“一个页面五种表格”的反模式；用目录分组解决发现性问题。
- **新增目录不加入 `SelfServiceMenuIds`**：自助角色只应看到请假与个人任务，避免扩大自助授权面。

---

## 5. Phase 0：菜单元数据对账与路由祖先闭包（硬前置）

### 5.1 问题

当前种子同步在已安装库上只能“补缺”。改 `ParentId`、`MenuName`、`OrderNum`、`Path`、`Icon` 都不会落库（A1）；同时新增目录后，只有叶子授权的角色将看不到整棵子树（A2）。

### 5.2 Step 1：菜单元数据对账

位置：`InstallSeedWriter.EnsureMenusAsync`（安装向导与运行期 AutoSync 共用，避免两套写入逻辑）。

规则：

1. 只处理本次 `SeedBundle` 声明 ID 集合内的行；用户自建菜单、其它模块菜单不触碰。
2. 更新字段白名单：`ParentId`、`MenuName`、`OrderNum`、`MenuType`、`Path`、`Component`、`Visible`、`Icon`。
3. 不更新 `Perms`（权限码契约冻结，角色授权按菜单 ID 存储）、不更新 `Status`（模块停用/恢复由 `ModuleSeedSynchronizer` 治理）、不更新 `IsFrame`/`IsCache`/`ActiveMenu`/`QueryParam`（`MenuSeed` 未声明这些字段）。
4. 仅在声明值与库中值有差异时更新；重复执行零写入。
5. 返回值从 `int` 改为 `(int Inserted, int Updated)`，供同步摘要与 `SeedSmoke` 使用。

冲突策略：模块菜单所有权归种子，管理端对模块菜单的改名/排序会被下次同步覆盖；该规则写入种子注释与管理员文档。

### 5.3 Step 2：路由读侧祖先闭包

位置：`MenuQueries.LoadAsync` 增加 `includeAncestorDirs` 参数，仅 `GetRoutersQueryHandler` 传 `true`。

规则：

1. 非管理员先按角色拿到授权菜单 ID 集合（保持现有逻辑）。
2. 查询全部“正常状态的目录/菜单（M/C）”的 `MenuId → ParentId` 映射（叶子也需要父链起点），并把 `M` 目录 ID 作为可补容器集合。
3. 用纯函数 `SysMenuPresentation.ExpandWithAncestors(menuIds, parentById, containerIds, maxDepth: 32)` 补齐祖先目录 ID。
4. 最终只查询 `M/C` 且状态正常的菜单，构树并输出路由。
5. **不写 `sys_role_menu`，不刷新会话，不扩大功能授权**；只是让容器目录在路由树中可见。
6. 管理员路径不执行闭包（本来就是全量）。

### 5.4 契约与配套变更

`MenuUpdated` 会进入同步报告：

- `ModuleSeedSyncResult` / `ModuleSeedSyncResultVo` 增加 `MenuUpdated`。
- `ModuleSeedService` 映射、`ModuleSeedSynchronizer` 日志、`InstallService.Seeding.cs` 安装摘要、`SeedSmoke` 输出同步更新。
- 前端 `api/system/module-seed/model.d.ts` 与 `views/system/module-seed/index.vue` 展示“更新菜单 N 项”。
- `Baselines/openapi.baseline.json` 的 `ModuleSeedSyncResultVo` 增加 `menuUpdated`。
- `SeedSmoke` 幂等条件增加 `second.MenuUpdated == 0`。

### 5.5 测试与验收

在 SQLite 用例基线上扩展：

1. 修改已存在菜单的 `ParentId/MenuName/OrderNum/Icon` 后同步 → 行被更新，`MenuUpdated` 正确。
2. 同步前后 `Perms` 与 `Status` 不变；用户自建菜单（不在声明集合）不被修改。
3. 连续同步两次，第二次 `MenuInserted == 0 && MenuUpdated == 0`。
4. `ExpandWithAncestors`：叶子→父目录→根目录；已包含的祖先不重复；超过深度上限截断；父 ID 缺失时停止。
5. `GetRoutersQueryHandler`（SQLite + 非管理员只授权叶子）：返回根目录→分组目录→叶子；`sys_role_menu` 不新增行。

验收：UnitTests 全绿；既有库同步一次即可让菜单改名/移位生效。

---

## 6. Phase 1：P0 缺陷修复

### M-01 「重新编辑」跳转失效

**现状**

- `flow-actions.vue` 以 `query: { id: businessId }` 跳业务路由（`frontend/admin/src/views/workflow/components/actions/flow-actions.vue:147`）。
- 请假页读取的是全局 `useQueryId().businessId`（`frontend/admin/src/views/workflow/leave/hook.ts:5`），全仓库没有任何写入点。
- 单据详情页的“前往业务页面”也用 `query: { id }`（`frontend/admin/src/views/workflow/components/form-data-detail.vue:98`）。
- 请假业务主键是 `leave:{leaveId}`（A7），不能直接当数字 ID 打开编辑弹窗。

**方案**

1. 统一业务表单编辑契约：`<业务表单路由>?businessId=<实例 businessId>`，写入 `register.ts` 接入说明。
2. `flow-actions.vue` 改为 `query: { businessId }`，空值不跳转。
3. `form-data-detail.vue` 的 `openBusinessPage` 改为 `query: { businessId }`，空值不跳转。
4. 重写 `useRouteIdEdit`：从 `useRoute().query.businessId` 取值；打开编辑弹窗后，仅在“仍在同一路由且 query 未被改写”时 `router.replace` 清掉 `businessId`；删除无写入点的 `useQueryId` 全局 store。
5. 新增纯函数 `leave/route-query.ts`：
   - `readBusinessId(query)`：兼容字符串/数组；
   - `withoutBusinessId(query)`：返回移除该键的新 query；
   - `parseLeaveId(businessId)`：仅接受 `leave:{数字}`，否则返回 `null`。
6. `leave/index.vue` 用 `parseLeaveId` 转换；非法 businessId 给出中文提示并清理 query，不打开空弹窗。

**验收**

- 我的待办 → 被驳回单据 → 「重新编辑」→ 请假弹窗打开并回填原单数据。
- 我发起的 → 已撤销单据 → 「重新编辑」同样生效。
- 跳转后地址栏不再残留 `businessId`，刷新不会重复弹窗。
- 纯函数单测覆盖有值/无值/数组/非法前缀/清理五种情况。

### M-02 监听器“假入口”

**现状**

- 下拉数据来自 `WorkflowListenerDispatcher.Registered()`，生产代码没有 `IWorkflowListener` 实现，所以下拉恒空。
- 但 `ListenerRows` 使用 `AutoComplete`，允许直接输入类路径；`WorkflowListenerDispatcher.ExecuteAsync` 对 `#{...}`/`${...}`/`@bean` 表达式有真实执行分支。整块隐藏会砍掉可用能力。

**方案**

- 保留三处监听器编辑区（审批节点、流程高级设置、节点类型面板）。
- `listenerOptions.length === 0` 时在控件下方显示一行中文提示：`未注册监听器 SPI；可直接输入类路径或 #{...} 表达式，宿主可通过 IWorkflowListener 注册下拉项。`
- 后端不变；不伪造内置监听器。

**验收**

- 新装环境监听器区仍可手工新增行并输入路径，保存/回显已有 `listenerType/listenerPath` 不受影响。
- 测试工程临时注册一个监听器时，下拉正常出现并可选。

### M-03 「部署」语义与分类依赖

**现状**

- 列表按钮「部署」打开上传 JSON 弹窗（`process-definition-deploy-modal.vue`）。
- 分类取自页面左侧树当前选中项，未选中时阻止进入；弹窗内没有分类控件。
- 本系统“上线”的动作叫“发布”，把导入叫“部署”会与发布概念打架。
- `design.vue` 在无 `definitionId` 时还会弹出一套“新建流程”表单，与列表「新增」重复。

**方案**

1. 按钮、弹窗标题统一改为「导入流程定义」。
2. 弹窗内增加“流程分类”必选 `TreeSelect`，默认带入当前选中分类（根目录 `0` 不作为默认值）；提交前校验，根目录不可选。
3. 新建流程入口收敛为列表「新增」：创建草稿后直接进入设计器。
4. 移除 `design.vue` 的新建弹窗、`queryDef()` 分支和 `MimicDesigner` 的 `initial` 入参；设计页只接受 `definitionId`，缺失时提示并从当前标签页返回。
5. `start/index.vue` 发起成功后的错误跳转 `/workflow/task/taskWaiting` 改为 `/task/taskWaiting`（M-11）。

**验收**

- 未选中左侧分类也能在弹窗内选择分类并成功导入；选根目录被拦截。
- 新建流程只有列表一个入口；设计页无 `definitionId` 不再出现重复的新建表单。
- 全仓界面文案不再出现“部署”指代导入。
- 在线表单发起成功后进入「我的待办」。

---

## 7. Phase 2：P1 闭环补齐

### M-04 消息投递入口

- 后端已就绪：`POST /workflow/event/message/{eventName}`，请求体 `instanceId? / businessId? / payload?`，权限 `workflow:event:message`。
- 前端 `api/workflow/eventWait` 增加 `eventMessageDeliver(eventName, data)`，返回触发条数。
- 事件等待页工具栏增加「投递消息」按钮（`v-access`），弹窗字段：
  - 事件名称（必填，支持从当前筛选的事件名预填）；
  - 实例 ID / 业务 ID（二选一，可都留空用于消息启动订阅）；
  - 载荷 JSON（可空；非空必须是合法 JSON 对象）。
- 成功后提示“已触发 N 条”，刷新列表与统计；失败保留弹窗内容。
- 验收：对等待态的消息捕获/边界事件投递后状态推进；无权限用户看不到按钮。

### M-05 删除已结束实例

- 后端已就绪：`DELETE /workflow/instance/deleteHisByInstanceIds/{ids}`，权限复用 `workflow:instance:remove`。
- 前端 `api/workflow/instance` 增加 `deleteHisByInstanceIds`。
- 流程实例「已完成」页：
  - 行内增加「删除历史」；
  - 工具栏批量删除在“已完成”状态调用历史删除端点；
  - 二次确认文案为「删除历史实例（仅清理已完成记录）」。
- 「运行中」页保持级联删除，确认文案为「删除流程实例（级联任务与轨迹）」。
- 验收：已完成页删除后历史列表消失、运行中列表无变化；权限与按钮显隐正确。

### M-06 批量审批权限归属

- 现状：按钮种子 `1761400000000011668` 挂在「全部待办」下，但 UI 只在「我的待办」显示。
- 方案：`ParentId` 改为「我的待办」`1761400000000011619`，名称改为「我的待办-批量审批」；`Perms` 保持 `workflow:task:batch`。
- 默认**不**放开“全部任务”批量审批：管理端批量通过他人任务风险过高，保持逐单处理。
- 验收：仅具备 `workflow:task:batch` 的用户在「我的待办」看到批量按钮；「全部任务」不出现。

### M-07 单据统计

- 后端已就绪 `GET /workflow/form/data/statistics`，权限 `workflow:form:data:list`。
- 表单数据页顶部增加 4 个统计卡：总数、审批中（`waiting`）、已完成（`finish`）、已作废（`invalid`）。
- 随“业务表单”筛选联动；无 `workflow:form:data:list` 时不请求、不渲染。
- 验收：卡片数字与同条件列表总数一致；切换表单后刷新。

### M-08 单据详情组件合一

- 现状两套实现：
  - `form/data-detail-modal.vue`：只读单据投影（基础信息 + 表单），仅依赖 `workflow:form:data:query`；
  - `components/form-data-detail.vue`：完整实例详情（表单 + 附件 + 时间线 + 打印 + 变更记录），依赖 `workflow:instance:query`。
- 方案：
  1. 新增中性弹窗外壳 `components/form-data-detail-modal.vue`，接收 `{ businessId?, dataId?, formOnly?, title? }`。
  2. `FormDataDetail` 增加 `formOnly` 模式：
     - `formOnly=true`：只调 `flowFormDataDetail(dataId)`，渲染基础信息 + 只读表单；**不调实例接口**，尊重表单数据页权限；
     - `formOnly=false`：保持现有完整实例详情。
  3. 表单数据页传 `{ businessId, dataId, formOnly: true }`；流程实例页传 `{ businessId, title }`。
  4. 删除 `form/data-detail-modal.vue` 与 `processInstance/instance-detail-modal.vue`。
- 不采用“dataId 先换 businessId 再走完整详情”：那会让只有表单数据权限的用户调用实例接口并 403（A9）。
- 验收：两个入口都能打开；表单数据页无 `workflow:instance:query` 时仍可查看单据；流程实例页字段、附件、时间线、打印口径不变。

### M-09 零引用 API 处置

| API 函数 | 后端端点 | 处置 |
|---|---|---|
| `currentTaskAllUser` | `GET /workflow/task/currentTaskAllUser/{taskId}` | 审批面板管理视角增加「当前办理人」按钮，弹窗列出昵称；补类型 `{ userId, nickName }` |
| `flowFormDataStatistics` | `GET /workflow/form/data/statistics` | M-07 接入 |
| `handlerDict` | `GET /workflow/designer/handler-dict` | 删除前端导出与 `designer/__tests__` 对应行；办理人选择走现有 `handlerResult`/UI，不重复造下拉 |
| `workflowDefinitionXml` | `GET /workflow/definition/xmlString/{id}` | 删除前端导出；设计器高级面板已有 JSON 下载，不再做第二套“查看原文”弹窗 |
| `flowPrintTemplateEngines` | `GET /workflow/print-templates/engines` | 删除前端导出；引擎固定 WORD/HTML，上传扩展名与大小仍需本地 `engineAcceptMap`，远端只回引擎名，接入收益低 |

验收：前端 `api/workflow` 目录不再存在零引用导出（以 `pnpm typecheck` + 人工检索兜底）。

---

## 8. Phase 3：信息架构落地

### 8.1 实施步骤

1. 按 §4.2 更新种子：新增 3 个目录、复用并改名「运行监控」、调整 13 个叶子的父子/名称/路径/排序；隐藏页与请假页保持原父级。
2. 「我的任务」排序调整：发起流程置顶，其余顺延。
3. 同步前端硬编码跳转：
   - 表单库返回/打开：`/workflow/form` → `/workflow/formCenter/library`（`form/index.vue`、`form/design.vue`、`form/detail.vue`、`FlowAdvancedPanel.vue`）；
   - 发起成功跳转修正为 `/task/taskWaiting`（M-11）。
4. 更新 `menu.json` 文案：删除旧“模型管理/流程监控/表单管理”等 key，补齐新目录名称。
5. 在既有开发库上启动一次（`Seeds:AutoSync` 默认 true）验证：
   - 目录结构生效；
   - 非超管角色（有叶子授权）能看到新分组；
   - 各页面 URL 可访问；
   - 设计器/表单设计/表单详情隐藏页跳转正常。

### 8.2 回滚

菜单结构是种子声明，回滚 = 回退种子代码 + 再次启动同步；由于 ID 不变、授权行不删，回退不会丢失角色授权。Phase 0 的对账必须支持“反向更新”，用例覆盖一次往返（新结构 → 旧结构 → 新结构）。

---

## 9. Phase 4：一致性与清理

| 项 | 内容 |
|---|---|
| L-03 文案/死代码 | 清理 `locales/langs/*/menu.json` 旧工作流 key；删除 `views/workflow/spel/data.tsx` 的 `if (true)` 分支 |
| 文档 | 更新 `register.ts` 接入说明、`workflow-system-completion-plan.md` 中的菜单 URL 表、管理员手册路径 |
| 未实现项标注 | 设计器中对 `ERROR_*`、`TERMINATE_END`、`MESSAGE_THROW` 等仅常量节点不做可视化承诺 |
| M-10 | 不实施；在计划中保留“已评估、复用设计器版本能力”的结论，避免后续重复提出 |

---

## 10. 验收矩阵

### 10.1 自动化门禁（交付前必须全绿）

```powershell
dotnet build backend/MudAdmin.slnx
dotnet test backend/tests/MudAdmin.ArchTests
dotnet test backend/tests/MudAdmin.ContractTests          # 权限基线零 diff；OpenAPI 仅 menuUpdated 增量
dotnet test backend/tests/MudAdmin.UnitTests             # 含对账/祖先闭包用例
dotnet test backend/tests/MudAdmin.Modules.Workflow.Tests
dotnet test backend/tests/MudAdmin.Modules.Demo.Tests
# 离线集成子集：按 backend/AGENTS.md 登记的工作流相关过滤串执行，不连库、不依赖 Docker
```

```powershell
cd frontend/admin
pnpm typecheck
pnpm lint
pnpm test:unit
```

**新增/调整的自动化用例**

| 层 | 用例 | 覆盖 |
|---|---|---|
| UnitTests | 菜单对账更新声明字段 | Phase 0 Step 1 |
| UnitTests | 菜单结构往返：新结构 → 旧结构 → 新结构 | Phase 0 Step 1 反向对账；`Perms`/`Status`/授权行不变 |
| UnitTests | `Perms`/`Status` 不变、用户菜单不动 | 授权/治理边界 |
| UnitTests | 二次同步 `MenuUpdated == 0` | 幂等 |
| UnitTests | `ExpandWithAncestors` 正常/重复/断链/深度上限 | 纯函数边界 |
| UnitTests | 仅叶子授权的 `GetRoutersQueryHandler` 返回祖先目录 | A2 修复 |
| Workflow.Tests | 批量审批按钮父级/名称；目标菜单树父级与隐藏页父级 | Phase 3 种子 |
| Workflow.Tests | 请假详情按 `leave:{id}` 回填流程编码（裸数字实例不命中） | 业务主键契约 |
| Workflow.Tests | 既有消息投递/事件等待用例保持全绿 | 回归 |
| 前端 vitest | `readBusinessId`/`withoutBusinessId`/`parseLeaveId`/`toLeaveBusinessId` | M-01 |
| 前端 vitest | 现有 `api/workflow/designer` 用例删除 `handlerDict` 行后全绿 | M-09 |

说明：仓库没有前端 E2E 框架，本计划不新增；交互场景由 §10.2 手工验收覆盖。

### 10.2 手工验收清单

| # | 场景 | 期望 |
|---|---|---|
| 1 | 既有库启动一次 | 新目录出现、新 URL 可访问；旧书签按预期落到 404 页（项目未发布，不做旧 URL 重定向） |
| 2 | 仅有叶子的自定义角色登录 | 能看到新的分组目录与对应页面 |
| 3 | 待办 → 驳回单据 → 重新编辑 | 弹窗回填原单，URL 参数被清理 |
| 4 | 事件等待 → 投递消息 | 等待行推进，返回触发数量；非法 JSON 被拦截 |
| 5 | 已完成实例 → 删除历史 | 历史记录删除，运行中不受影响 |
| 6 | 我的待办 → 勾选批量 | 仅具备 `workflow:task:batch` 时出现 |
| 7 | 表单数据 → 统计卡 | 与列表同条件总数一致 |
| 8 | 流程定义 → 导入流程定义 | 弹窗内可选分类，未选分类/选根目录被拦截 |
| 9 | 设计器 → 监听器 | 未注册 SPI 时有提示但可手工输入；注册后可下拉 |
| 10 | 表单数据/流程实例详情 | 同一单据两处基础信息一致；表单数据页无实例权限也能看 |
| 11 | 在线表单发起成功 | 进入 `/task/taskWaiting`，不再 404 |
| 12 | 流程定义列表 → 新增 | 创建草稿后直接进设计器；不存在第二个新建弹窗 |

---

## 11. 风险、取舍与待确认项

| 风险 | 说明 | 缓解 |
|---|---|---|
| 菜单 URL 变更 | 13 个页面路径变化 | 附录 B 全量同步；项目未发布，不做旧 URL 重定向；发布前完成 |
| 种子覆盖管理端修改 | 模块菜单的改名/排序会在同步时被重置 | 明确“模块菜单归种子所有”；用户自建菜单不受影响；写入管理员文档 |
| 路由闭包误放大可见范围 | 读侧补祖先目录 | 只补 `M` 目录，不补 `F` 按钮；不写授权表；用例保证叶子授权集合不变 |
| 对账误伤其它模块 | 更新范围过大 | 严格限制在本次声明 ID 集合内 |
| 详情合并回归 | 两个入口权限与展示不同 | 显式 `formOnly` 模式；手工验收第 10 项逐项比对 |
| `MenuUpdated` 契约变更 | 同步报告新增字段 | 同步 DTO/前端/基线；ContractTests 只允许该增量 |

**待产品确认（默认按下列执行，未反对即视为同意）**

- **D1 菜单元数据所有权**：模块菜单以种子为准，管理端改名/排序会被同步覆盖。
- **D2 全部任务批量审批**：默认不开放，保持逐单。
- **D3 请假示例**：保留并标注“（示例）”，不隐藏、不外迁。
- **D4 在线表单驳回后修改再提交**：本计划不实现，另立需求评估。
- **D5 版本回滚**：不做写入式回滚，只做查看/对比/复制新版本。
- **D6 版本入口**：不新增列表抽屉，统一使用设计器版本能力。

---

## 12. 不在本次范围

以下属 [workflow-system-completion-plan.md §8](./workflow-system-completion-plan.md) 明确的未实现路线，本次不新增、不在 UI 上暗示可用：

- any/ratio 汇聚、join timeout、汇聚到普通审批节点；
- `ERROR_CATCH` / `ERROR_BOUNDARY` / `TERMINATE_END` / `MESSAGE_THROW` 的运行时语义；
- compensation、超时 terminate；
- 事件节点可视化编辑（当前仅透传 JSON）；
- AI 生成流程；
- OAuth2 客户端凭据连接器。

---

## 13. 实施记录（2026-11-25）

| 项 | 结果 |
|---|---|
| Phase 0 | 菜单对账（`MenuInserted`/`MenuUpdated`）、路由祖先闭包、`MenuUpdated` 契约与基线已完成；补“新 → 旧 → 新”往返用例 |
| Phase 1 | M-01/M-02/M-03/M-11 完成；请假页「撤销」「流程信息」「前端发起」统一使用 `leave:{id}`，业务详情反解数字主键查询 |
| Phase 2 | M-04～M-09 完成；请假详情回填流程编码改用 `TestLeaveCodes.BusinessIdOf`，避免与实例主键错位 |
| Phase 3 | 分组目录与 13 个叶子节点按 §4.2 落地；硬编码跳转已同步 |
| Phase 4 | 监听器提示、locale/死代码清理、`register.ts`/完成度计划 URL 表同步完成 |
| 自动化 | 后端 build + ArchTests/ContractTests/UnitTests/Workflow.Tests/Demo.Tests/离线 IntegrationTests 全绿；前端 typecheck/test:unit 全绿 |

---

## 附录 A：新增/变更菜单 ID 分配

| 用途 | ID | 说明 |
|---|---|---|
| 流程管理目录 | `1761400000000011701` | 空闲段，落在模块 11500~12000 内 |
| 表单中心目录 | `1761400000000011702` | 同上 |
| 平台能力目录 | `1761400000000011703` | 同上 |
| 运行监控目录 | `1761400000000011630`（复用） | 原“流程监控”改名改路径 |
| 批量审批按钮 | `1761400000000011668`（复用） | 仅改 `ParentId` 与名称，`Perms` 不变 |
| 全部任务菜单 | `1761400000000011631`（复用） | 名称/路径/父级调整，`Perms` 不变 |

ID 段校验由 `WorkflowInstallSeedContributorTests.声明数据_应声明源端既有ID段且数据全部在段内` 保障。

## 附录 B：URL 变更与代码同步点

| 原 URL | 新 URL | 需同步的位置 |
|---|---|---|
| `/workflow/form` | `/workflow/formCenter/library` | `form/index.vue` 返回、`form/design.vue` 返回、`form/detail.vue` 返回、`FlowAdvancedPanel.vue` 打开表单库 |
| `/workflow/formData` | `/workflow/formCenter/data` | 菜单种子、文档 |
| `/workflow/processDefinition` | `/workflow/process/definition` | 菜单种子、文档、书签说明 |
| `/workflow/category` | `/workflow/process/category` | 菜单种子、文档 |
| `/workflow/processMonitor/processInstance` | `/workflow/runtime/instance` | 菜单种子、文档 |
| `/workflow/processMonitor/allTaskWaiting` | `/workflow/runtime/allTask` | 菜单种子、文档 |
| `/workflow/eventWait` | `/workflow/runtime/eventWait` | 菜单种子、文档 |
| `/workflow/processMonitor/monitor` | `/workflow/runtime/dashboard` | 菜单种子、文档 |
| `/workflow/trigger` / `connector` / `print` / `spel` / `delegate` | `/workflow/platform/...` | 菜单种子、文档 |
| `/workflow/leave` | 不变 | 演示流程 `formPath` 与 `flowComponentsMap` 保持原键 |
| `/workflow/design/index`、`/workflow/formDesign/index`、`/workflow/formDetail/index` | 不变 | 隐藏页父级不调整 |
| `/workflow/task/taskWaiting`（发起成功跳转） | `/task/taskWaiting` | `start/index.vue`（当前为错误路径） |

## 附录 C：实施顺序与门禁

| 阶段 | 交付物 | 退出条件 |
|---|---|---|
| Phase 0 | 菜单对账 + 路由祖先闭包 + `MenuUpdated` 契约 + 5 组用例 | UnitTests 全绿；既有库同步可改层级 |
| Phase 1 | M-01 / M-02 / M-03 / M-11 | 手工验收 3、8、9、11、12 通过 |
| Phase 2 | M-04 ~ M-09 | 手工验收 4、5、6、7、10 通过 |
| Phase 3 | 菜单重排 + 路由同步 | 手工验收 1、2 通过；Arch/Contract 全绿 |
| Phase 4 | 文案与死代码清理、文档一致性 | 全部门禁 + 手工清单通过 |
