# 工作流前端迁移方案（warm-flow 设计器 / 流程图原生化 · antdv-next 直迁）

> 版本：v2.0（2026-11-19，替代 v1.0 的"vendor + UI 适配器"路线）
> 范围：`frontend/admin` 工作流设计器与流程图预览的去 iframe 原生化迁移。
> 上游基线：`D:\Repos\warm-flow` @ `c083ee8b`（2026-08-07），主要参照 `warm-flow-vue-designer/src`（UI 解耦版）与 `warm-flow-ui/src/views/flow-design/flowChart.vue`（预览）。
> 关联文档：`workflow-remediation-plan.md`（其"非范围：设计器前端实现"即本方案承接的缺口）、`dotnet10-migration-plan.md` §设计器契约。
>
> **后续变更（2026-11-20）**：本文 §1 第 3 条「图形引擎层保留复用」与 §2.2 的 LogicFlow 引擎层已随经典画布一起删除；
> 现仅保留仿钉钉（MIMIC）DOM 列表设计器，详见 `workflow-remove-classic-designer-plan.md`。

---

## 1. 背景与目标

后端工作流模块（`backend/modules/RuoYi.Modules.Workflow`）已完成 warm-flow 移植，`/warm-flow/**` 设计器 HTTP 契约与 Java 版 `warm-flow-plugin-ui` 1:1 对齐。但前端仍有两处 iframe 占位：

| 文件                                              | 现状                                                                                                 |
| ------------------------------------------------- | ---------------------------------------------------------------------------------------------------- |
| `src/views/workflow/components/flow-designer.vue` | iframe 指向 `${VITE_GLOB_API_URL}/warm-flow-ui/index.html`，URL 透传 token，postMessage `close` 关页 |
| `src/views/workflow/components/flow-preview.vue`  | 同地址 `type=FlowChart`，600px iframe，`hook.ts` postMessage 同步主题                                |

**.NET 后端不托管 warm-flow-ui 静态资源**（`Program.cs` 仅 OSS 静态文件），上述 iframe 当前实际不可用。本方案目标：

1. 流程设计器、流程图预览改为 **antdv-next 原生组件**实现，彻底移除 iframe / URL-token / postMessage 机制。
2. **不引入 UI 适配层/中性组件层**：上游 element-plus 界面全部按仓库既有范式（antdv-next 具名 import、`useVbenModal/Drawer`、全局表单件、VxeGrid 辅助层）重写，与宿主深度融合。
3. 图形引擎层（LogicFlow 节点/画布/JSON 转换，UI 无关）从上游保留复用，不重复造轮子。
4. 不破坏 DefJson 前后端契约与既有原生审批流转 UI。

## 2. 现状盘点（迁移面收敛）

### 2.1 已是原生实现、无需重迁的部分

`src/views/workflow/` 下分类、SpEL、定义列表、实例列表、待办/已办/抄送/我发起的、请假示例均为原生页面；`src/views/workflow/components/` 已有完整审批组件族：`approval-panel`（流程信息/审批历史 Tabs）、`approval-modal`（同意+选人+抄送）、`approval-rejection-modal`（驳回）、`apply-modal`、`actions/flow-actions`（终止/委派/转办/加减签/改派/撤销）、`approval-timeline*`、`user-select-modal`、`flow-interfere-modal` 等，业务表单经 `register.ts` 的 `flowComponentsMap[task.formPath]` 动态渲染。**这些不在本次迁移范围，且是设计器 UI 重写时可复用的设施。**

### 2.2 上游资产的分层评估（直迁依据）

上游 `warm-flow-vue-designer`（113 文件 / 约 17,700 行）天然分为两层：

- **图形引擎层（UI 无关，约 3,500 行，保留复用）**：LogicFlow 2.x 自定义节点/边注册（经典模式 SVG、仿钉钉 HtmlNode）、画布编排 composable、DefJson↔LogicFlow 双向转换与状态着色、仿钉钉拓扑操作、类型定义。这些文件不 import 任何 UI 库。
- **UI 层（约 20 个 SFC / 4,500 行 + 样式，antdv-next 重写）**：属性面板族、办理人选择、左侧拖拽面板、顶栏/工具栏、仿钉钉节点卡片与边插入菜单。上游经 `wf-*` 中性组件 + 适配器渲染 element-plus/antdv4，本方案**不采用该机制**，直接以 antdv-next 原生重写，行为以上游实现为参照基准。
- 上游 npm 包 `@dromara/warm-flow-designer` 未发布；本方案仅取引擎层源码，UI 层重写后与上游永久分叉，行为一致性由契约单测保障（§4）。
- **流程图预览（`flowChart.vue`，863 行）尚未库化**，其渲染逻辑（状态色/promptContent/图例）移植进原生预览组件。
- **办理表单（form-create 渲染 `{rule,option}`）未库化且本仓无 form-create 依赖**；本仓审批走业务组件表单（`formCustom=N` + `formPath`），见 §3.7 范围裁定。

### 2.3 后端契约现状（已就绪，本次零后端改动）

`WarmFlowDesignerController`（Route `warm-flow`）：

| 端点                                                                                                 | 说明                                                                   |
| ---------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------- |
| POST `save-json`                                                                                     | body=DefJson；请求头 `onlyNodeSkip` 控制仅存节点跳转                   |
| GET `query-def` / `query-def/{id}`                                                                   | 定义 JSON（无 id 返回新建草稿，含 categoryList/formPathList 树）       |
| GET `query-flow-chart/{instanceId}`                                                                  | 实例进度图 DefJson（含 status/chartStatusColor/promptContent/topText） |
| GET `handler-type` / `handler-result` / `handler-feedback` / `handler-dict`                          | 办理人选择四件套                                                       |
| GET `node-ext` / `listener-list` / `published-form`                                                  | 节点扩展页签 / 监听器 / 已发布表单                                     |
| GET/POST `form-content`、GET `execute/load/{taskId}` / `execute/hisLoad/{id}`、POST `execute/handle` | 自定义表单与办理（本期不接，见 §3.7）                                  |
| GET `warm-flow-ui/config`（WarmFlowUiConfigController）                                              | 仅服务 iframe token 透传，迁移后前端不再调用                           |

响应统一 `R<T> = {code,msg,data}`，与 `src/utils/http` 的 `isTransformResponse` 解包约定一致（成功直接返回 data）。

## 3. 技术方案（研发要求）

### 3.1 分层落位与目录结构

设计器为工作流页面私有子系统，落位 `src/views/workflow/components/designer/`（沿用 leave 页面私有 api 的先例）：

```
src/views/workflow/components/designer/
├── core/                      # 引擎层：上游源码保留（UPSTREAM.md 记录基线 c083ee8b）
│   ├── nodes/                 # classics/js/*.ts（start/between/serial/parallel/inclusive/end/skip）
│   │                          # mimic/js/*.ts（baseNodeView/mimic/skip/gatewayView）
│   ├── use-logic-flow-canvas.ts   # 上游 useLogicFlowCanvas.ts（713 行画布编排）
│   ├── tool.ts                # DefJson↔LogicFlow 转换 + setCommonStyle 状态着色
│   ├── types.ts               # 上游 designer/types.ts 中引擎相关类型
│   └── init-data/             # initClassicsData.json / initMimicData.json
├── flow-designer.vue          # 设计器容器（重写，参照上游 FlowDesigner.vue 1312 行的编排逻辑）
├── designer-header.vue / designer-toolbar.vue
├── diagram-sidebar.vue        # 经典模式左侧拖拽面板
├── property/                  # 属性面板族（重写）
│   ├── property-setting.vue   # 抽屉容器，按节点类型动态切换
│   ├── base-info.vue          # 步骤1 基础信息表单
│   ├── between.vue            # 中间节点（4 页签 + 动态扩展页签，最重）
│   ├── start.vue / end.vue / gateway.vue / skip.vue
│   └── node-ext-list.vue      # 节点扩展属性动态表单（7 种控件类型）
├── handler/                   # 办理人选择（重写）
│   ├── handler-select-modal.vue
│   └── ...（树/搜索/已选栏子组件）
├── mimic/                     # 仿钉钉节点卡片 base-node.vue、边插入菜单 edge-tooltip.vue（重写）
└── theme.ts                   # Vben isDark → 画布主题/节点 token 映射
```

- **引擎层保留规则**：`core/` 内文件以上游源码为准，仅做必要的 import 路径/类型调整，不做风格重写；纳入 typecheck，eslint 用目录级 override 放宽上游风格规则。`UPSTREAM.md` 记录基线仓库与 commit，供引擎层缺陷定向同步。
- **UI 层重写规则**：全部 antdv-next 具名 import + 仓库范式，完全符合仓库 lint；上游 SFC 仅作行为参照，不拷贝其中性组件/适配器/i18n 机制。
- 新增依赖（登记 `pnpm-workspace.yaml` catalog，`package.json` 用 `catalog:`）：`@logicflow/core ^2.1.11`、`@logicflow/extension ^2.1.15`。图标直接用 `@antdv-next/icons` + 仓库既有 iconify 设施，不引入上游 ep 图标集。`sass`、pinia、vue-router 宿主已有。

### 3.2 数据层：api 模块直连

- 新增 `src/api/workflow/designer/`（`index.ts` + `model.d.ts`），按仓库 api 范式（`enum Api` + `alovaInstance.get/post`）封装 §2.3 端点；`model.d.ts` 定义 `DefJson/NodeJson/SkipJson/PromptContent/HandlerSelectVo/NodeExtVo` 等类型，字段与 `backend/modules/RuoYi.Modules.Workflow/Dtos/FlowDefinitionJsonDtos.cs` 对齐（camelCase、long→string）。
- 设计器组件**直接 import api 函数**，不经任何 DataProvider/适配中间层；token/ClientID/加解密/401 登出/错误弹窗全部由 `src/utils/http` 既有管线承担。
- `save-json` 的 `onlyNodeSkip` 经请求头传递；`handler-feedback` 的 `storageIds` 数组按 http 管线 qs repeat 序列化；写操作用 `postWithMsg/putWithMsg` 语义。

### 3.3 UI 层重写清单（上游 → 原生）

| 上游参照                                                        | 新组件                                          | 重写要点 / 仓库设施复用                                                                                                                                                                                                                |
| --------------------------------------------------------------- | ----------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `FlowDesigner.vue`（1312 行）                                   | `flow-designer.vue`                             | 双模式（CLASSICS/MIMIC）编排、只读态、命令式 API（缩放/撤销重做/清空/PNG/JSON 导出）；画布逻辑委托 `core/use-logic-flow-canvas.ts`                                                                                                     |
| `FlowDesignerHeader/Toolbar.vue`                                | `designer-header/toolbar.vue`                   | antdv-next Button/Tooltip/Segmented；保存/发布状态展示                                                                                                                                                                                 |
| `DiagramSidebar.vue`（396 行）                                  | `diagram-sidebar.vue`                           | 拖拽源用原生 drag 事件 + LogicFlow dnd 面板，图标换 @antdv-next/icons                                                                                                                                                                  |
| `propertySetting.vue`（350 行）                                 | `property/property-setting.vue`                 | `useVbenDrawer` 或 antdv Drawer，按 nodeType 动态切换子面板；抽屉-画布 resize 协同保留                                                                                                                                                 |
| `baseInfo.vue`（334 行 + 844 行 scss）                          | `property/base-info.vue`                        | antdv Form + 全局 FormInput/FormSelect/FormTreeSelect；分类树/formPathList 用 query-def 下发数据；**formCustom=Y 禁用**（§3.7）                                                                                                        |
| `between.vue`（704 行）                                         | `property/between.vue`                          | antdv Tabs 4 页签 + node-ext 动态页签；会签比例（`passRatio\|passCount=n\|rejectCount=n\|spel@@…`）、条件表达式前缀、监听器多选、anyNodeSkip 驳回目标下拉——**格式逐条对照上游保真**                                                    |
| `start/end/gateway/skip.vue`                                    | `property/*.vue`                                | 同上范式；skip 的 PASS/REJECT 与 skipCondition 编辑                                                                                                                                                                                    |
| `nodeExtList.vue`（203 行）                                     | `property/node-ext-list.vue`                    | 按 node-ext 下发的控件描述（1输入/2文本域/3下拉/4单选复选/5人员选择/6数字/7日期时间）动态渲染 antdv 控件；清除上游手写 el-tag 类名残留                                                                                                 |
| `selectUser.vue` + 3 子组件 + `useUserPicker.ts`（331 行）      | `handler/handler-select-modal.vue` 等           | `useVbenModal` 范式；**优先评估复用仓库 `user-select-modal`**，若其仅支持用户列表、不满足 handler-type 多 tab（角色/部门/用户）+ handler-result 部门树 + 分页契约，则按仓库模态范式新建设计器专用选人组件；已选回显走 handler-feedback |
| `mimic/vue/baseNode.vue`（211 行）、`EdgeTooltip.vue`（160 行） | `mimic/base-node.vue`、`mimic/edge-tooltip.vue` | HtmlNode 内 `createApp` 挂载机制保留（core/baseNodeView.ts），卡片内容改 antdv-next 原生；节点加删/网关插入操作委托 core/mimic.ts                                                                                                      |
| `useDark.ts`（182 行）                                          | `theme.ts`                                      | 仅保留 LogicFlow 画布主题切换逻辑；暗黑判定改 `usePreferences().isDark`，节点/面板样式用 antdv token + 少量 `--wf-*` 画布变量，**删除 postMessage 主题协议**                                                                           |

### 3.4 设计器页面壳

- 重写 `src/views/workflow/processDefinition/design.vue`：移除 iframe，原生渲染 `flow-designer.vue`；路由路径 `/workflow/design/index?definitionId=` 与后端菜单 component 映射**保持不变**（菜单种子零改动）。
- `definitionId` → `query-def` 加载；`isPublish!=0` 或定义已产生实例 → 只读态（落实 remediation ADR-04：禁止原地编辑，提示"复制新版本"入口）。
- 保存成功/关闭 → `useTabs().closeCurrentTab()` + 跳 `/workflow/processDefinition`（替代 postMessage close）。
- 落实 remediation 前端待办：
  - ADR-05：节点 ext 开启"超时自动审批"时增加二次确认文案；
  - §8 能力边界在设计器内明示：无子流程；并行/包容网关仅支持分裂后各自收敛到结束；不支持顺签 `@sequence`、循环定时边界；表达式子集（`${var}`/`#{@bean.method}`/比较逻辑短路，不支持 `?.`、集合投影）。以属性面板提示/保存前校验文案呈现，与后端保存期拒绝规则一致。
- 全局副作用治理：上游 `document.body.style.overflow='hidden'`、抽屉-画布 resize 标志等仅限设计器全屏页生效，`onUnmounted` 必须复原；抽屉 z-index/暗黑穿透在 Vben 布局内验证。

### 3.5 流程图预览组件

- 重写 `src/views/workflow/components/flow-preview.vue`：保持对外 props（`instanceId`）与在 `approval-panel.vue` 中的用法不变，内部改为只读 LogicFlow 渲染。
- 复用 `designer/core/` 的节点/边注册、`tool.ts` 的 `json2LogicFlowJson` 与 `setCommonStyle`；移植 `flowChart.vue` 的预览逻辑：
  - 数据源 `query-flow-chart/{instanceId}`；节点/边按 `status` + `chartStatusColor` 着色（已办/在办/未办三态，在办虚线）；
  - 节点点击弹出后端下发 `promptContent`（样式化办理人/时间提示，antdv Popover/Modal 原生渲染）；
  - 工具栏：三态图例、缩放/自适应、PNG 快照下载；`topTextShow/topText` 顶栏文案。
- 只读态禁用编辑/拖拽/右键菜单；暗黑主题随宿主联动。

### 3.6 与宿主的融合要求

- 请求：一律 `src/utils/http`，禁止另起 axios 实例；接口模块一律 `src/api/workflow/designer`。
- 组件：antdv-next 具名 import；弹窗/抽屉用 `useVbenModal/useVbenDrawer`；表单用原生 antdv Form + 全局表单件；不引入 element-plus、wf-\* 中性层或任何 UI 适配器。
- 状态字典渲染沿用本仓语义化字符串键（`wf_business_status`/`wf_task_status`，定义见 `RuoYi.Modules.Workflow/Install/WorkflowInstallSeedContributor.cs`），不得引入 warm-flow 数字键。
- 文案中文；不引入上游 i18n 机制，如需多语言后续接 Vben i18n。
- 构建：LogicFlow + 设计器体积较大，在 `build/vite/config/code-split.ts` 为设计器/预览增加独立 manualChunks，避免污染首屏与公共 chunk。

### 3.7 范围裁定：自定义表单（formCustom=Y）本期不迁

- 本仓审批表单走 `formCustom=N` + `formPath` 业务组件（`flowComponentsMap`），链路已原生闭环。
- **结论修订（2026-11-20）**：原判断"form-create 为 element-plus 栈、与 antdv-next 冲突"只对**官方可视化设计器**成立，对**渲染层不成立** —— `@form-create/antdv-next@3.3.6` 已存在（peer 仅 `vue ^3.5.12`），可直接跑在 antdv-next 上；冲突的是 `@form-create/designer@3.6.0`（`element-plus ^2.11.1` 写在 `dependencies`）。
- 因此本期仍是"设计器禁用 `formCustom=Y`"，但理由改为"在线表单模块未立项"，而不是"技术栈不可调和"。**本期设计器基础信息/节点面板保留 `formCustom=Y` 的禁用态**，并保留业务表单路径选择（`formPathList` 树，当前为空时给出明确空态文案）。
- 后端 `form-content`/`execute/*` 端点与前端 6 个 api 封装**保留不动**（属在线表单专用，当前无调用点属预期）。补齐方案见 `workflow-bugfix-and-enhancement-plan.md` §9（S4，需先过 POC 闸门）。

## 4. 契约红线与行为保真

迁移中不可破坏的契约（引擎层保留 + UI 重写均需遵守）：

1. `DefJson/NodeJson/SkipJson` 字段名与语义（camelCase）；`coordinate` 字符串格式 `"x,y|textX,textY"`（边为多点 `;` 分隔）。
2. 节点 `ext` 为 `[{code,value}]` 的 JSON 字符串；`permissionFlag`/`listenerPath` 用 `@@` 分隔；`nodeRatio`/`skipCondition` 的 `spel@@/default@@/snel@@` 前缀与 `|` 分隔格式。
3. `nodeType` 0开始/1中间/2结束/3互斥/4并行/5包容 与 LogicFlow 节点类型映射 `{0:start,1:between,2:end,3:serial,4:parallel,5:inclusive}`。
4. 运行态状态色语义（已办绿/在办橙虚线/未办灰，默认 `["56,161,105","245,158,11","107,114,128"]`）由后端 `chartStatusColor` 下发，前端不得硬编码覆盖。
5. 既有 `workflow/task`、`workflow/instance` 前端 api 与审批组件族契约不变。

**契约单测（UI 重写的行为安全网，`pnpm test:unit` 覆盖）**：

- DefJson 序列化往返：`tool.ts` 双向转换对坐标、ext 字符串、skipList 摊平/回组保真（用 `WorkflowInstallSeedContributor` 中 demo_leave 的真实节点数据做夹具）。
- 属性面板输出格式：会签比例、条件表达式前缀、`@@`/`|` 分隔拼接与上游规则逐条对齐。
- 结构校验：≥1 开始/≥1 结束/无孤立节点；能力边界（汇聚中间节点、顺签）前置提示与后端拒绝规则一致。

## 5. 分阶段实施计划

> 每阶段独立可验证、独立提交；门禁 = `pnpm lint` + `pnpm typecheck` + `pnpm test:unit`（后端零改动，无需后端门禁）。

### P0 引擎层入仓（1 人日）

- catalog 登记 LogicFlow 依赖；`designer/core/` 引擎层源码入仓（含 UPSTREAM.md），import 路径/类型调整至宿主可编译。
- 临时演示页验证：经典/仿钉钉双模式画布渲染、节点注册、HtmlNode `createApp` 挂载、JSON 转换往返。
- 契约单测首批落地（DefJson 往返）。
- **判据**：typecheck 通过，双模式画布可渲染初始数据，单测绿。

### P1 数据层（0.5 人日）

- `src/api/workflow/designer/`（index.ts + model.d.ts）全端点封装。
- 单测：api 参数序列化（onlyNodeSkip 头、storageIds repeat）、类型与后端 DTO 对齐抽查。

### P2 属性面板族（3~4 人日，大头）

- `property-setting` 抽屉容器 + `base-info`（formCustom=Y 禁用）+ `start/end/gateway/skip`。
- `between` 4 页签 + `node-ext-list` 动态表单（7 种控件）；监听器/分类树/formPathList 联调。
- 会签比例/条件表达式/anyNodeSkip 格式保真单测；ADR-05 二次确认、§8 能力边界提示。
- **判据**：各节点类型属性可编辑、保存后重开还原一致，格式单测绿。

### P3 选人 / 工具栏 / 拖拽面板 / 仿钉钉卡片（2~3 人日）

- `handler-select-modal`（先评估复用 `user-select-modal`，不满足 handler-\* 契约则新建）+ handler-feedback 回显。
- `designer-header/toolbar`（缩放/撤销重做/清空/PNG/JSON 导出导入）、`diagram-sidebar` 拖拽建节点。
- `mimic/base-node`、`mimic/edge-tooltip`（边上「+」插入节点/网关）。
- **判据**：双模式完整绘制流程（含网关、会签、条件、办理人、扩展属性）无阻塞。

### P4 设计器页面壳（1~1.5 人日）

- 重写 `design.vue`：加载/保存/只读态（ADR-04）/关闭跳转；`flow-designer.vue` 容器编排收口。
- `theme.ts` 暗黑联动（isDark → 画布主题 + antdv token）；body overflow 等副作用治理。
- **判据**：新建定义 → 双模式绘制 → 保存 → 重开还原 → 发布 → 只读；导入导出 JSON 与后端 `importDef/exportDef` 互通。

### P5 流程图预览（1~1.5 人日）

- 重写 `flow-preview.vue`（只读画布 + 状态色 + promptContent + 图例/缩放/PNG）。
- 在 `approval-panel.vue` 待办/已办详情中回归；暗黑联动。
- **判据**：请假示例发起后预览图正确高亮在办节点，三态着色正确，悬浮提示来自后端。

### P6 清理与端到端验收（1~1.5 人日）

- 删除 `hook.ts`（useWarmflowIframe）、flow-designer/flow-preview 旧 iframe 代码、URL-token 拼接；`grep -r "warm-flow-ui/index.html\|postMessage" src/views/workflow` 零命中。
- code-split 分包；lint/typecheck/test:unit 全绿。
- 后端 `WarmFlowUiConfigController`（/warm-flow-ui/config）前端已无调用方，标注废弃（删除属后端清理，另批处理）。
- 全链路手工 E2E（Aspire 或本地 MySQL/Redis + Api 5000 + `pnpm dev`，代理指向 .NET）：
  1. 分类/定义列表 → 新建设计 → 双模式绘制（网关、会签比例、条件表达式、办理人、节点扩展属性）→ 保存 → 发布。
  2. 请假示例发起 → 待办卡片 → 审批面板（流程图高亮 + 审批历史）→ 同意（选人/抄送）→ 驳回 → 再同意至结束。
  3. 委派/转办/加签/减签/终止/撤销各操作回归（既有原生组件，确认无回归）。
  4. 已办详情流程图、我发起的、抄送列表预览回归。
  5. 暗黑/明亮切换下设计器与预览样式正确；页签关闭/重开状态正确。

**总工作量估算：10~14 人日**（P2 属性面板为最大不确定项，会签/表达式/扩展页签逻辑密度高）。

## 6. 风险与对策

| 风险                                              | 对策                                                                                      |
| ------------------------------------------------- | ----------------------------------------------------------------------------------------- |
| UI 重写行为漂移（属性格式、校验规则与上游不一致） | §4 契约单测先行；P2/P3 逐面板对照上游 SFC 验收；DefJson 往返夹具用真实种子数据            |
| 与上游永久分叉，上游修复无法同步                  | 仅引擎层保留同步通道（UPSTREAM.md 基线 commit）；UI 层以契约单测锁行为，接受分叉          |
| 工作量超预期（between.vue 704 行逻辑密度高）      | P2 单独阶段化，先 start/end/gateway/skip 简单面板跑通范式，再攻 between；超期及时上报调整 |
| LogicFlow 2.x 与宿主 Vue 版本兼容                 | P0 覆盖 HtmlNode `createApp` 挂载路径实测                                                 |
| 设计器全局副作用污染 Vben 布局                    | 页面壳 onUnmounted 复原 body overflow/全局标志；抽屉 z-index 在布局内实测                 |
| 包体积膨胀                                        | 设计器/预览独立 manualChunks + 路由懒加载，不进公共 chunk                                 |
| 后端保存期校验拒绝（汇聚/顺签等）用户体验差       | §8 能力边界前置到设计器提示与保存前校验，文案与后端拒绝原因一致                           |

## 7. 附录

### 7.1 端点 → api 函数映射（`src/api/workflow/designer`）

| api 函数                                                    | 端点                                          | 备注              |
| ----------------------------------------------------------- | --------------------------------------------- | ----------------- |
| saveJson                                                    | POST `warm-flow/save-json`                    | 头 `onlyNodeSkip` |
| queryDef                                                    | GET `warm-flow/query-def[/{id}]`              | 无 id 返回草稿    |
| queryFlowChart                                              | GET `warm-flow/query-flow-chart/{instanceId}` | 预览专用          |
| handlerType / handlerResult / handlerFeedback / handlerDict | GET `warm-flow/handler-*`                     | 办理人选择        |
| nodeExt / listenerList / publishedForm                      | GET `warm-flow/node-ext` 等                   | 属性面板          |
| formContent / executeLoad / executeHandle / hisLoad         | 本期不接                                      | §3.7 范围裁定     |

表达式选项固定按 `SPRING_BOOT` 语义（spel/default），不再调用 `/warm-flow-ui/config`；token 走宿主 http 管线。

### 7.2 引擎层保留文件清单（上游 `warm-flow-vue-designer/src` → `designer/core/`）

| 上游                                                                                  | 说明                                        |
| ------------------------------------------------------------------------------------- | ------------------------------------------- |
| `components/design/classics/js/{start,between,serial,parallel,inclusive,end,skip}.ts` | 经典模式 SVG 节点/边                        |
| `components/design/classics/js/sidebarIcons.ts`                                       | 拖拽面板图标定义（图标渲染改 antdv 设施）   |
| `components/design/mimic/js/{baseNodeView,mimic,skip,gatewayView}.ts`                 | 仿钉钉 HtmlNode 挂载与拓扑操作              |
| `composables/useLogicFlowCanvas.ts`                                                   | 画布初始化/事件/触摸桥接（713 行）          |
| `components/design/common/js/tool.ts`                                                 | DefJson↔LogicFlow 转换 + 状态着色（379 行） |
| `components/design/classics/initClassicsData.json`、`mimic/initMimicData.json`        | 初始画布数据                                |
| `designer/types.ts`（引擎相关部分）                                                   | props/事件/实例 API 类型                    |

上游 `ui/`（中性组件与三套适配器）、`i18n/`、`data/`（DataProvider/mock）、`store/`、`utils/request.ts` **不入仓**。

## 8. 执行状态与验收记录（2026-11-19 终态）

P0~P6 全部完成。设计器（经典/仿钉钉双模式）与流程图预览均为 antdv-next + LogicFlow 原生实现，工作流视图无 iframe 残留（仓库其余 iframe 为 monitor/ai/通用内嵌布局，不在本次范围）。

### 8.1 门禁证据

| 批次                        | 范围                     | 结果                                                            |
| --------------------------- | ------------------------ | --------------------------------------------------------------- |
| g10 / g12 / g13 / g14 / g15 | P0~P5 各阶段收尾         | format / typecheck / lint / test:unit 全 exit=0                 |
| g16                         | P6 契约归一化首批 4 文件 | typecheck exit=2（alova transform 参数为 unknown），其余绿      |
| g17                         | transform 类型断言修复后 | format / typecheck / lint / test:unit 全 exit=0（240 用例通过） |

门禁结论一律以原始日志尾部 `exit=` 行为准（后台通知退出码不可信）。构建侧 wf-engine 独立分包 752.26 kB，未污染主包。

### 8.2 前端契约归一化（.NET ↔ 前端错配修复，仅前端改动）

- `src/api/workflow/task/index.ts` `getTaskByTaskId`：.NET `buttonList` 为权限码 `string[]`，transform 归一化为 `{code, show, value}[]`。
- `src/api/workflow/instance/index.ts` `flowInfo`：.NET 历史字段 `approverName/flowTaskStatus` 映射为时间线消费的 `approveName/flowStatus`；`updateTime` 缺失回退 `createTime`。
- `components/actions/flow-actions.vue`：加签/减签显示改由按钮权限 `addSign/subSign` 驱动（.NET `FlowTaskVo` 不回填 `nodeRatio`）。
- alova 3.5.3 的 `transform` 是 Get 第二参配置项（非链式方法），且回调入参为 `unknown`，需断言后返回目标类型。

### 8.3 环境重建步骤

1. 本机 MySQL `127.0.0.1:3306/ry-vue-plus`（root/root）、Redis `127.0.0.1:6379`（password letmein）；Docker 不可用，不走 Aspire。
2. Api 启动连接串必须带 `TreatTinyAsBoolean=False`（否则 tinyint(1) 被读成 bool，流程定义/任务查询异常）；以环境变量覆盖连接串启动，不改后端文件。
3. `frontend/admin`：`pnpm install && pnpm dev`（5666），`vite.config.ts` 代理 `/dev-api` 指向 `http://127.0.0.1:5000`。
4. 账号：admin/admin123（superadmin）；test/666666（角色「本部门及以下」）；test1/666666（仅本人）。
5. 隐藏页签自动化限制：后台页签 rAF 停摆，E2E 脚本需整页 reload 后重装 rAF→setTimeout shim 并伪造 `visibilityState='visible'`；全程合成事件操作，vben 弹窗表单经 `__vueParentComponent` 链直改 `setupState.formData`。

### 8.4 DB 环境配置清单（E2E 前置，源库种子不含）

| 对象                                           | 配置                                                                                                                                         | 原因                                                                                   |
| ---------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------- |
| flow_definition 900001（demo_leave）           | `form_path='/workflow/leave'`、`category=1762300000000000101`                                                                                | 原 NULL/'100' 导致审批面板无业务表单、分类空；取值须与 `views/workflow/register.ts` 的 `flowComponentsMap` key（业务页面真实路由）一致 |
| manager 节点                                   | `permission_flag='role:1761300000000000001'`                                                                                                 | 原 `role:2` 无对应角色（角色为雪花 id）                                                |
| manager 节点 ext                               | 按钮码 back,copy,file,termination,pop,trust,transfer,addSign,subSign + `node_ratio='100'`                                                    | 驱动全按钮族 E2E                                                                       |
| sys_role_menu（test 角色 1761300000000000003） | 补 1761400000000011660（workflow:task:edit）+ 父 1761400000000011631；1761400000000011653（workflow:instance:query）+ 父 1761400000000011621 | 否则 completeTask / flowHisTaskList 返回「没有访问权限」；权限有登录缓存，补授后需重登 |

### 8.5 E2E 验收记录（全链路，DB 留痕核对）

| 项         | 实例/对象                                                           | 结论                                                                                                                                                                                                                                                      |
| ---------- | ------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 1 设计器   | e2e_flow 872111197892677、e2e_mimic 872124085203013                 | 经典/仿钉钉建模、属性面板、保存发布✓                                                                                                                                                                                                                      |
| 2 流转闭环 | 实例1 872126389940293、实例2 872128910663749                        | 发起→待办→审批面板（业务表单/分类/历史/流程图高亮）→通过+抄送；驳回→回申请人→重新提交→通过+抄送；SSE 站内信到达✓                                                                                                                                          |
| 3 按钮族   | 实例3 872129947103301、实例4 872134075465797、实例5 872134915485765 | 通过/驳回/终止/委托/转办/加签/减签/撤销全✓：加签 flow_user 双办理人+add_signer；减签 del_flag=1+remove_signer；转办 type=2+transfer；委托 type=3+delegate，受托人办理后任务回委派人（type=1 恢复）；终止 flow_status=termination；撤销 flow_status=cancel |
| 4 只读视图 | taskFinish / myDocument / taskCopyList                              | 已完成卡片、全历史（含抄送/退回/意见）、流程图着色、无操作按钮；test 视角我的抄送可见实例1 抄送行「【抄送给】…」✓                                                                                                                                         |
| 5 宿主融合 | 主题/页签                                                           | 暗黑↔明亮切换画布与 UI 联动✓；页签关闭后重开列表正常（共 5 条）✓                                                                                                                                                                                          |

选人弹窗交互保真：multiple 模式行点击勾选（checkbox），single 模式须点 radio（getRadioRecord）；确认按钮文案「确认」（vben modal）与「确 定」（window.modal.confirm，含空格）需区分。

### 8.6 后端缺陷与遗留（另批处理，本次零后端改动）

- tinyint(1) 需 `TreatTinyAsBoolean=False` 连接串（根因在后端映射/连接配置）。
- query-def 响应缺 `isPublish`（前端经 definitionInfo 补齐）。
- `FlowTaskVo` 不回填 `NodeRatio`（仅节点 VO 有），前端已改权限驱动。
- `buttonList` 为 `string[]`、`flowHisTaskList` 用 `approverName/flowTaskStatus` 命名，与源 Java 契约不一致（前端 transform 归一化）。
- `WarmFlowUiConfigController` 已废弃待删除；调度菜单种子已并入核心安装种子，与本次范围无关跳过。
- `leave/data.tsx` 的 leaveFlowOptions（leave1~leave6）与库中定义不符，E2E 以 demo_leave 运行时注入；建议后续按 definition 列表动态加载。
