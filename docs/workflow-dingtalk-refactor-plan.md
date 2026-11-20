# 工作流前端「钉钉式」流程编辑与预览重构方案

> 版本：v1.0（2026-11-19）
> 范围：`frontend/admin` 工作流 `MIMIC`（仿钉钉）模型的流程设计器与流程图预览。
> 前置文档：`workflow-frontend-migration-plan.md`（原生迁移基线）、`workflow-remediation-plan.md`（能力边界）。
> 重构策略：**一次交付、无灰度、无双引擎、无过渡 UI**。项目未发布，旧 MIMIC 画布实现随本次改造一并删除。
>
> **后续变更（2026-11-20）**：`CLASSICS`（LogicFlow 经典画布）已被整体移除，本文中「保留 CLASSICS」的结论作废，以
> `workflow-remove-classic-designer-plan.md` 为准；MIMIC 成为唯一设计器。

---

## 1. 结论与边界

### 1.1 一句话结论

当前 `MIMIC` 只是把 LogicFlow 自由画布里的节点换成了卡片，交互仍是“图形编辑器”；目标形态是 **结构化的竖向流程列表**：没有画布、没有坐标拖拽、没有网格，插入用节点间「＋」，编辑用常驻属性面板，预览用同一套列表模型渲染。

### 1.2 重构边界

| 范围 | 决策 |
|---|---|
| `MIMIC` 设计器 | **完全重写为 DOM 竖向流程编辑器**，删除 LogicFlow 仿钉钉节点/网关/拓扑操作 |
| `MIMIC` 预览 | **完全重写为列表式流程预览**，设计态与运行态共用渲染模型 |
| `CLASSICS` 设计器 | ~~保持 LogicFlow 实现不动；仅做隔离~~ → **已整体移除**（2026-11-20，见 `workflow-remove-classic-designer-plan.md`） |
| 后端 | **零改动**；继续使用 `query-def`、`save-json`、`query-flow-chart`、`handler-*`、`node-ext` 等既有端点 |
| 数据契约 | `DefJson / NodeJson / SkipJson` 字段与格式不变（见 §6） |
| 旧 MIMIC 代码 | 同批删除，不保留开关或回退分支 |
| 历史 MIMIC 定义 | 读取时归一化；无法归一化的旧结构在未发布阶段提示重新搭建，不做运行时兼容层 |

### 1.3 为什么不是“继续优化 LogicFlow”

| 问题 | LogicFlow 范式 | 钉钉范式 |
|---|---|---|
| 布局来源 | 节点 `x/y` + 自动拓扑移动 | 文档顺序即流程顺序 |
| 分支表达 | 网关开始/结束两个图形 + 曲线 | 一个可嵌套的分支容器 |
| 插入节点 | 画布边 + 浮层 | 列表节点间「＋」 |
| 编辑方式 | 画布选中 + 抽屉 | 列表选中 + 常驻右栏 |
| 排序 | 拖动坐标 | 文档顺序重排 |
| 移动端 | 画布平移/缩放/指针桥接 | 原生滚动 + 底部面板 |
| 预览 | 只读图 | 竖向流程/时间线 |

图引擎适合“任意拓扑”，而钉钉式审批是“受限的顺序 + 分支树”。继续在 LogicFlow 上叠交互会持续对抗引擎的坐标、命中、缩放和移动端事件模型。

### 1.4 明确不做

- 不做 `VITE_*` 功能开关、不做新旧 MIMIC 双引擎并存、不做按定义灰度。
- 不做“先改视觉、再换内核”的分期 UI；本次直接交付最终 DOM 编辑器。
- 不在 MIMIC 中保留画布平移、缩放、网格、自由坐标或拖拽调色板。
- 不新增后端节点类型、不改 `DefJson`、不为独立抄送节点/顺签扩展契约。
- 不把 `CLASSICS` 一并重写；它保持独立，避免把钉钉改造扩大为全设计器重构。

---

## 2. 现状审查结论

### 2.1 代码级问题

| 维度 | 现状 | 证据 | 结论 |
|---|---|---|---|
| 画布 | 网格、平移缩放、自由画布 | `core/use-logic-flow-canvas.ts` 的 `grid.visible`、`zoomViewport`、`fitView` | 与钉钉单列列表冲突 |
| 节点可拖拽 | MIMIC 下 `adjustNodePosition=false`，但仍保留画布拖拽/缩放 | 同上 | 既不能排序，又不是纯列表，交互语义错位 |
| 节点卡 | 220×80、渐变标题条、重阴影、办理人一行 | `mimic/base-node.vue` | 视觉与钉钉扁平行卡差距大 |
| 插入 | 左侧拖拽面板 + 边中点悬浮四宫格 | `diagram-sidebar.vue`、`mimic/edge-tooltip.vue` | 钉钉无调色板，插入入口应内联在节点之间 |
| 分支 | 网关拆成两个小方块，条件只是边上的小图标 | `core/nodes/mimic/serial.ts`、`skip.ts` | 条件分支不可读、不可整体操作 |
| 属性 | Drawer 占 37% 且带遮罩 | `property/property-setting.vue` | 桌面端应常驻右栏，不遮挡流程 |
| 顶栏 | 两步向导 + 保存 | `designer-header.vue` | 缺少预览/状态/内联命名，步骤向导不符合单页范式 |
| 工具栏 | 缩放、撤销、清空、下载图片/JSON | `designer-toolbar.vue` | 开发工具占据主视觉 |
| 预览 | 只读 LogicFlow、固定 600px、Warm-Flow 水印 | `components/flow-preview.vue` | 运行态缺少节点状态、办理人、意见的可读表达 |
| 查看已发布 | 仍进入设计器，仅置只读 | `processDefinition/index.vue` | 缺少独立预览入口 |
| 移动端 | 100% Drawer + 指针事件桥接 | `use-logic-flow-canvas.ts` | 手势、滚动、键盘冲突多 |

### 2.2 根因

`MIMIC` 的业务模型是 **线性步骤 + 条件分支 + 并行/包含分支**，而 LogicFlow 的模型是 **任意有向图 + 坐标画布**。两者不是同一类问题。继续修补只能得到“看起来像钉钉的画布”，无法得到“用起来像钉钉的流程”。

---

## 3. 产品目标与规则

### 3.1 用户与场景

| 角色 | 核心任务 | 成功标准 |
|---|---|---|
| 流程管理员 | 新建/编辑/复制/发布流程 | 不改坐标、不学画布，按业务顺序搭流程 |
| 发起人 | 查看流程会经过谁 | 发起前能一眼看清节点、审批人、分支条件 |
| 审批人 | 查看当前进度和历史 | 在审批详情中直接看到进度、办理人、意见 |
| 移动端用户 | 手机查看/轻量编辑 | 单列滚动，无横向滚动，无画布手势 |

### 3.2 产品原则

1. **结构优先**：用户编辑的是“步骤顺序与分支”，不是坐标。
2. **一屏闭环**：流程画布与属性配置同屏，禁止遮罩式编辑。
3. **插入即所得**：新增节点只发生在节点之间的「＋」，不提供全局拖拽面板。
4. **预览即真相**：预览与运行态使用同一棵流程树，避免“设计图”和“流程图”两套表达。
5. **错误前置**：保存前在节点上标记错误，并给出可定位的错误清单。

### 3.3 功能范围

| 能力 | 本期 | 说明 |
|---|---|---|
| 发起人节点 | 支持 | 隐式节点，映射为开始节点后的第一个 `between` |
| 审批节点 | 支持 | 办理人、或签/会签/票签、驳回目标、表单权限、监听器、超时、按钮权限 |
| 条件分支 | 支持 | 互斥网关（`serial`），逐条条件，允许一个“其他情况” |
| 并行分支 | 支持 | 全分支执行，必须在结束节点汇聚（后端约束） |
| 包含分支 | 支持 | 条件命中 + 空条件兜底，必须在结束节点汇聚（后端约束） |
| 分支嵌套 | 支持 | 建议最多 2 层，超过时提示拆分 |
| 拖拽排序 | 支持 | 仅同层级顺序重排，禁止跨分支容器拖动 |
| 独立抄送节点 | 不支持 | 后端只有任务级抄送（`flow_user.type=4`）与节点 `ext.copy`，不新增节点类型 |
| 顺签 | 不支持 | 后端保存期显式拒绝 `@sequence` |
| 子流程/循环/边界事件编辑 | 不支持 | 与本次钉钉范式无关，沿用现有能力边界 |
| 任意拓扑/自由连线 | 不支持 | `between` 节点禁止多路同类跳转（后端规则） |

### 3.4 信息架构

```
/workflow/design/index
├── 新建模式（无 definitionId）
│   └── 新建流程弹窗：流程名称 / 编码 / 分类 / 模型 / 表单
├── 编辑模式（MIMIC）
│   └── MimicDesigner.vue
│       ├── 顶栏：返回 / 流程名（内联编辑）/ 状态 / 预览 / 保存 / 更多
│       ├── 流程列：发起人 → 审批节点 → 分支块 → 结束
│       └── 属性栏：流程属性 / 审批节点 / 分支 / 条件
├── 编辑模式（CLASSICS）
│   └── 现有经典设计器（隔离，不改交互）
└── 预览模式（?mode=preview 或已发布）
    └── FlowPreviewPage（MIMIC 列表预览 / CLASSICS 只读画布）
```

### 3.5 桌面布局

```
┌──────────────────────────────────────────────────────────────────┐
│ ← 返回   请假审批  [未发布]                    [预览] [保存] [更多] │
├──────────────────────────────────────┬───────────────────────────┤
│                                      │ 流程属性                   │
│            发起人                     │ 流程名称  请假审批          │
│              │                       │ 流程编码  leave            │
│             ＋                       │ 流程分类  人事             │
│        审批人 · 部门负责人  ⋯         │ 表单路径  /workflow/...    │
│              │                       │                           │
│        条件分支 ▾                     │ ───────────────────────    │
│        ├ 条件1 金额 > 1000            │ 审批节点                   │
│        │   审批人 · 李四              │ 节点名称  [部门负责人]      │
│        │   审批人 · 王五              │ 审批人    [选择]           │
│        └ ＋ 添加条件                 │ 多人审批  或签 / 会签 / 票签│
│              │                       │ 驳回至    [发起人]         │
│            结束                      │ 高级设置  ▸                │
└──────────────────────────────────────┴───────────────────────────┘
```

- `≥1280px`：右栏常驻，宽 340px，画布列宽 520px。
- `768–1280px`：右栏改为覆盖式侧栏，画布列宽自适应，最小 420px。
- `<768px`：流程列全宽，属性配置为底部 Sheet（最高 85vh），顶栏压缩为“返回 / 名称 / 保存”。

### 3.6 关键交互规格

#### 3.6.1 新建流程

- 入口：流程定义列表「新增」。
- 弹窗字段：流程名称、流程编码、流程分类、设计模型、审批表单路径。
- 默认模型：`MIMIC`；`CLASSICS` 仅作为高级选项保留。
- 确认后：`MIMIC` 直接进入新设计器，不再有“基础信息 → 流程设计”两步向导；`CLASSICS` 进入现有经典设计器，其原有基础信息步骤保持不变。

#### 3.6.2 插入节点

- 每个步骤之间、最后一个步骤与结束之间，均有一条连接线和一个「＋」。
- 连接线默认细灰线；悬停显示主色圆形「＋」。
- 点击「＋」弹出锚定气泡：
  - 主操作：`审批人`
  - 次操作：`条件分支`、`并行分支`、`包含分支`
  - 说明：不提供“抄送节点”；抄送在审批节点高级设置中配置。
- 插入后自动选中新节点并打开属性栏，流程自动布局（DOM 顺序，无需坐标计算）。

#### 3.6.3 节点卡

```
┌──────────────────────────────────────────────┐
│ ⠿  (图标)  审批人名称                  ⋯  ›  │
│            部门负责人 · 或签 · 2 人            │
└──────────────────────────────────────────────┘
```

- 高度 64px，圆角 8px，1px 边框，白底；悬停轻微阴影。
- 左侧图标：发起人绿色、审批人蓝色、分支琥珀色、结束灰色。
- 中间：标题 14px/500；摘要 12px，最多一行省略。
- 右侧：拖拽手柄（悬停显示）、更多菜单（复制/删除/上移/下移）、进入箭头。
- 选中：主色 1px 边框 + 2px 外环；不改变尺寸，避免抖动。
- 标题双击进入内联编辑；`Enter` 保存，`Esc` 取消。
- 发起人节点不可删除、不可拖出首位；结束节点不可编辑。

#### 3.6.4 分支块

```
┌ 条件分支 ─────────────────────────── ＋ 添加条件 ┐
│ 条件1  金额 > 1000                       ⋯       │
│   ├ 审批人 · 李四                                │
│   └ 审批人 · 王五                                │
│ 其他情况  未命中以上条件                  ⋯       │
│   └ 审批人 · 赵六                                │
└──────────────────────────────────────────────────┘
```

- 分支块整体是一个可选中实体，选中后右栏显示分支类型、分支列表、默认分支。
- 每条分支是可折叠行；展开后显示该分支内的步骤列表，支持继续「＋」插入。
- `条件分支`：逐条求值，允许一个空条件的“其他情况”作为兜底。
- `并行分支`/`包含分支`：后端要求所有分支在结束节点汇聚，因此分支块之后不允许再插入步骤；UI 直接禁用并提示。
- 分支至少 2 条；删除到 1 条时自动退化为普通步骤序列并提示。
- 分支内步骤支持拖拽排序；分支之间支持顺序调整（影响互斥条件的匹配优先级）。

#### 3.6.5 属性面板

| 选中对象 | 面板内容 |
|---|---|
| 流程空白 | 流程名称、编码、分类、表单路径、监听器、版本/发布状态（只读） |
| 发起人 | 发起人名称、表单路径（流程级只读提示）、说明 |
| 审批节点 | 基础信息、审批人、多人审批方式、驳回目标（候选为当前节点之前的发起人/审批节点）、表单权限、高级设置（节点编码/超时/按钮权限/自定义参数/监听器） |
| 分支块 | 分支类型、分支列表、默认分支、分支内步骤摘要 |
| 条件行 | 条件名称、条件构建器、表达式模式、校验结果 |

面板行为：
- 选中即显示，不阻塞流程列；切换节点时保留滚动位置。
- 字段修改即时写回文档模型；不提供“应用/取消”。
- 面板底部固定「删除节点」危险操作（发起人/结束除外）。
- 移动端使用底部 Sheet，关闭即失焦。

#### 3.6.6 预览

预览入口三处：

1. 设计器顶栏「预览」：预览当前未保存/已保存的定义。
2. 定义列表「查看流程」：`?mode=preview`，只读。
3. 审批详情「审批流程图」：运行态进度。

预览形态：
- 竖向列表，与设计器同构，但只读。
- 设计态：展示审批人规则摘要、多人审批方式、分支条件。
- 运行态：展示每个节点的状态（已完成/审批中/未开始）、实际办理人、时间、意见、附件；分支块展示实际命中的分支标记。
- 顶部展示流程名称、状态、进度（`3/5 已完成`）、“展开全部/收起全部”。
- 不使用缩放、平移、水印、固定 600px 高度。

#### 3.6.7 保存、只读与离开

- 顶栏「保存」：本地校验 → 序列化 → `save-json` → 清除脏标记。
- `Ctrl/Cmd + S` 同保存。
- 有未保存修改时返回/关闭页签：二次确认。
- 保存失败：后端错误信息保留在顶部错误条，并尽量定位到节点（按节点名称/编码匹配）。
- 已发布或已产生实例的定义：进入只读预览，不展示编辑入口；修改必须回定义列表「复制流程」生成新版本（沿用 ADR-04 与后端 `HasInstanceAsync` 保护）。
- 发布仍在定义列表执行，不在设计器新增发布语义；设计器只展示发布状态。

### 3.7 视觉规范

| 令牌 | 值 |
|---|---|
| 页面背景 | `bg-background` / `bg-card`（沿用 Vben 语义 token） |
| 流程列宽 | 520px（桌面），100%（移动） |
| 卡片圆角 | 8px |
| 卡片边框 | 1px `border-border` |
| 卡片阴影 | 默认无；悬停 `shadow-sm` |
| 主色 | 主题 `primary` |
| 成功/进行中/未开始 | 绿 / 琥珀 / 灰（沿用运行态语义，不硬编码后端色值） |
| 连接线 | 1px `border-border`，长度 24px |
| 间距 | 步骤间 24px，分支内 12px，分支间 32px |
| 动效 | 150ms ease；遵守 `prefers-reduced-motion` |
| 暗黑 | 全部使用语义 token，禁止硬编码 `#fff` / `#333` |

---

## 4. 技术架构

### 4.1 最终目录

```
src/views/workflow/
├── processDefinition/
│   └── design.vue                         # 页面控制器：按模型/预览模式分发
├── components/
│   ├── flow-preview.vue                   # 预览路由：MIMIC 列表 / CLASSICS 画布
│   └── designer/
│       ├── handler/                       # 办理人选择（两套设计器共用）
│       ├── property/                      # 共享属性件：property-format / listener-rows / node-ext-list
│       ├── classic/                       # 经典模型（LogicFlow 保留）
│       │   ├── flow-designer.vue
│       │   ├── designer-header.vue
│       │   ├── designer-toolbar.vue
│       │   ├── diagram-sidebar.vue
│       │   ├── property/                  # 经典专用面板（between/start/end/gateway/skip）
│       │   └── core/                      # 经典节点 + 画布 composable + 主题
│       └── mimic/                         # 本次重构主体（DOM）
│           ├── MimicDesigner.vue
│           ├── model/
│           │   ├── types.ts               # FlowDocument / FlowStep / Branch
│           │   ├── parse.ts               # DefJson → FlowDocument
│           │   ├── serialize.ts           # FlowDocument → DefJson
│           │   ├── layout.ts              # 兼容用 coordinate 生成
│           │   ├── validate.ts            # 结构与业务规则
│           │   ├── condition.ts           # 条件 DSL 编解码 + 摘要
│           │   └── summary.ts             # 节点摘要格式化（编辑/预览共用）
│           ├── composables/
│           │   ├── use-flow-document.ts   # 文档状态 + 撤销/重做 + 脏标记
│           │   ├── use-flow-selection.ts  # 选中对象
│           │   ├── use-flow-shortcuts.ts  # Ctrl+S / Ctrl+Z / Delete
│           │   └── use-preview-model.ts   # 定义/运行态合并
│           ├── components/
│           │   ├── FlowColumn.vue         # 居中列 + 滚动容器
│           │   ├── StepList.vue           # 递归序列 + SortableJS
│           │   ├── ApplicantCard.vue
│           │   ├── ApprovalCard.vue
│           │   ├── EndCard.vue
│           │   ├── InsertLine.vue
│           │   ├── AddStepPopover.vue
│           │   ├── BranchBlock.vue
│           │   ├── BranchRow.vue
│           │   └── NodeActions.vue
│           ├── panels/
│           │   ├── FlowPropertiesPanel.vue
│           │   ├── ApprovalNodePanel.vue
│           │   ├── BranchPanel.vue
│           │   └── ConditionEditor.vue
│           └── preview/
│               ├── FlowPreviewList.vue
│               ├── PreviewApprovalCard.vue
│               └── PreviewBranchBlock.vue
└── api/workflow/designer/                 # 不变
```

> `CLASSICS` 的现有 `between/start/end/gateway/skip` 属性面板保留在 `classic/`，避免影响经典模型；`handler/`、`listener-rows.vue`、`node-ext-list.vue`、`property-format.ts` 由两套设计器共用。

### 4.2 文档模型

```ts
export interface FlowDocument {
  id: null | string;
  flowCode: string;
  flowName: string;
  modelValue: 'MIMIC';
  category?: string;
  formCustom: 'N';
  formPath?: string;
  listenerType?: string;
  listenerPath?: string;
  /** 定义级扩展字段，原样透传 */
  ext?: string;
  version?: string;
  isPublish?: number;
  /** 发起人：映射开始节点后的第一个 between，保留其编码/名称/办理人/表单路径 */
  applicant: {
    id: string;
    name: string;
    permissionFlag?: string[];
    formPath?: string;
  };
  /** 不含发起人与结束，二者由 UI 隐式渲染 */
  steps: FlowStep[];
}

export type FlowStep = ApprovalStep | BranchStep;

export interface ApprovalStep {
  kind: 'approval';
  id: string;          // nodeCode
  name: string;
  permissionFlag: string[];
  collaborativeWay: 'or' | 'countersign' | 'vote';
  vote?: { type: 'ratio' | 'passCount' | 'rejectCount' | 'expression'; value: string };
  rejectTo?: string;   // anyNodeSkip
  formCustom?: 'N' | 'Y';
  formPath?: string;
  listenerType?: string;
  listenerPath?: string;
  ext?: Record<string, unknown>;
}

export interface BranchStep {
  kind: 'branch';
  id: string;
  gateway: 'serial' | 'parallel' | 'inclusive';
  branches: Branch[];
}

export interface Branch {
  id: string;
  name: string;
  /** eq@@leaveDays|3 / spel@@#leaveDays > 2；空串表示“其他情况” */
  condition?: string;
  steps: FlowStep[];
}
```

设计要点：
- **发起人、结束节点隐式化**：UI 固定渲染，序列化时再合成 `start` 与首个 `between`、`end`。
- **分支是树节点**：条件分支不再以两个网关图形暴露给用户。
- **`rejectTo` 是节点属性**：序列化为 `anyNodeSkip`，不再绘制驳回连线。
- **不保留画布坐标**：模型中没有 `x/y`。

### 4.3 DefJson ↔ FlowDocument 归一化

#### 读取（parse）

1. 找到唯一 `nodeType=0` 开始节点，取其唯一 PASS 跳转目标，作为“发起人”（必须是 `nodeType=1`），并保留其 `nodeCode/nodeName/permissionFlag/formPath`。
2. 从发起人开始沿 PASS 推进：
   - `nodeType=1`：生成 `ApprovalStep`；同时读取 `anyNodeSkip` 为 `rejectTo`。
   - `nodeType=3/4/5`：识别为分支开始网关，按同类型网关结束节点配对，递归解析每条分支。
   - `nodeType=2`：结束。
3. 分支配对算法：
   - 网关开始节点的每条 PASS 出线是一条分支；
   - 沿每条分支向下解析，直到遇到“所有分支尾巴都指向的同一节点”（网关结束）或结束节点；
   - 嵌套网关按同样规则递归；
   - 如果无法找到唯一汇聚点、存在跨分支连线、或 `between` 节点出现多路 PASS，判定为“旧结构不支持”，返回带诊断信息的错误。
4. 忽略历史 REJECT 跳转的视觉连线；若 `anyNodeSkip` 为空，则从该节点的 REJECT 跳转目标回填 `rejectTo`，保证旧数据不丢语义。
5. 条件从网关开始节点到分支首节点的 `skipCondition` / `skipName` 读取；没有条件的分支标记为“其他情况”。

#### 保存（serialize）

1. 合成 `start`（nodeType=0）与发起人 `between`（nodeType=1，使用 `applicant` 的编码/名称/办理人/表单路径）。
2. 按 `steps` 顺序生成审批节点与跳转：
   - 每个审批节点生成一个 PASS 跳转指向下一个步骤；
   - `rejectTo` 写入节点 `anyNodeSkip`，不生成 REJECT 跳转；
   - 最后一个步骤指向 `end`（nodeType=2）。
3. 分支块生成网关开始/结束节点（同类型）：
   - 上一步 → 网关开始；
   - 网关开始 → 每条分支首节点，写入 `skipName` / `skipCondition`；
   - 分支尾节点 → 网关结束；
   - 网关结束 → 下一步或结束。
4. 节点/跳转 ID 生成规则：
   - 新节点：`node_` + 短随机串；
   - 新跳转：`${source}->${target}`，重复时追加序号；
   - 已有节点保留原编码。
5. `ext` 序列化为 `[{code,value}]` 字符串；`permissionFlag` 用 `@@` 拼接；`nodeRatio` 按既有格式生成。
6. `coordinate` 由 `layout.ts` 生成确定性的竖向坐标，仅用于兼容导出/旧消费方，设计器与预览不读取。

#### 兼容策略

- 读取阶段覆盖现有 `initMimicData`、`demo_leave`、含互斥/并行/包含网关的夹具。
- 归一化失败属于阻断错误：预览页展示“流程结构不受支持”，设计页要求重新搭建；项目未发布，不做旧结构运行时迁移层。
- `CLASSICS` 的 `json2LogicFlowJson / logicFlowJsonToWarmFlow` 原样保留，不参与 MIMIC 路径。

### 4.4 状态管理

- 使用页面级 composable `useFlowDocument`，不引入全局 Pinia store。
- 核心状态：

```ts
const document = ref<FlowDocument>(createEmptyDocument());
const savedSnapshot = ref('');
const past = ref<string[]>([]);
const future = ref<string[]>([]);
const selection = ref<Selection>({ type: 'flow' });

function commit(mutator: (draft: FlowDocument) => void): void;
function undo(): void;
function redo(): void;
const dirty = computed(() => JSON.stringify(document.value) !== savedSnapshot.value);
```

- `commit` 前后对文档做快照，历史栈上限 50；连续输入（如改名称）按 300ms 合并为一条历史。
- 选中对象与文档分离；删除选中节点后自动回退到流程属性。
- 不在组件内散落 `watch` 回写；所有修改经 `commit`，保证撤销/脏标记一致。

### 4.5 校验

前端校验必须与后端 `FlowDefinitionRules` 对齐，并在保存前执行：

| 规则 | 前端处理 |
|---|---|
| 流程编码/名称非空 | 流程属性面板标红 |
| 节点名称非空 | 节点卡标红 |
| 节点编码唯一 | 高级设置校验 |
| 审批节点必须配置办理人 | 节点卡错误角标 + 错误清单 |
| 发起人后的审批节点至少 1 个 | 警告（允许保存，发布时后端校验） |
| 分支至少 2 条 | 分支面板阻止删除最后一条 |
| 分支不能为空 | 分支块错误角标 |
| 并行/包含分支必须在结束汇聚 | 分支块后禁用插入与拖入，提示后端约束 |
| 条件 DSL 语法 | 本地轻量校验 + 后端返回错误回填 |
| 顺签 `@sequence` | UI 不提供 |
| 票签表达式 | 本地括号/语法检查，后端兜底 |

错误展示：
- 节点卡右上角红色圆点 + 悬浮原因；
- 顶栏显示“N 个问题”，点击展开错误清单，点击条目滚动并选中对应节点。

### 4.6 组件职责

| 组件 | 职责 |
|---|---|
| `MimicDesigner.vue` | 页面编排：加载、顶栏、流程列、属性栏、保存、快捷键、离开拦截 |
| `FlowColumn.vue` | 居中列、内边距、滚动容器、空状态 |
| `StepList.vue` | 递归渲染步骤；集成 SortableJS；处理插入线顺序 |
| `ApprovalCard.vue` | 审批节点卡片、摘要、hover 操作、内联改名 |
| `ApplicantCard.vue` | 发起人卡片，不可删除 |
| `BranchBlock.vue` | 分支容器、类型标签、添加条件、折叠、错误态 |
| `BranchRow.vue` | 单条条件行、条件摘要、嵌套步骤 |
| `AddStepPopover.vue` | 「＋」锚定气泡与插入类型选择 |
| `FlowPropertiesPanel.vue` | 流程级字段与监听器 |
| `ApprovalNodePanel.vue` | 审批节点配置，复用 handler 选择、监听器、node-ext |
| `BranchPanel.vue` | 分支类型、分支列表、默认分支 |
| `ConditionEditor.vue` | DSL 构建器/表达式模式/摘要/校验 |
| `FlowPreviewList.vue` | 设计态/运行态预览列表 |
| `use-preview-model.ts` | 合并 `queryFlowChart` 与 `flowInfo` 的运行态数据 |

### 4.7 预览数据聚合

- 设计态：`queryDefById(definitionId)` → `FlowDocument` → 直接渲染；审批人名称经 `handlerFeedback` 批量回显。
- 运行态：`queryFlowChart(instanceId)` → 结构 + `node.status` + `chartStatusColor`；`flowInfo(businessId)` → 历史任务列表。
- 合并规则：
  - `nodeCode` 关联节点状态与历史；
  - 节点状态：`0` 未开始、`1` 审批中、`2` 已完成；
  - 分支块状态：任一子节点审批中 → 审批中；全部完成 → 已完成；否则未开始；
  - 历史按 `nodeCode` 分组，展示办理人、时间、意见、附件；
  - `promptContent` 仅作为兜底提示，不再作为主要交互。
- 审批详情页 props 保持 `instanceId` 不变；`flow-preview.vue` 内部读取 `modelValue` 后分发到 MIMIC 列表或 CLASSICS 画布。

### 4.8 页面壳与路由

`processDefinition/design.vue` 作为控制器：

```ts
const definitionId = route.query.definitionId as string | undefined;
const preview = route.query.mode === 'preview';

// 1. 加载 queryDefById / queryDef
// 2. preview || isPublish ? <FlowPreviewPage> : modelValue === 'MIMIC' ? <MimicDesigner> : <ClassicDesigner>
```

- 不新增菜单、不改路由路径；「查看流程」从 `router.push({ path, query: { definitionId } })` 改为追加 `mode=preview`。
- `CLASSICS` 组件按需动态导入，`MIMIC` 路径不加载 LogicFlow。
- 新建流程弹窗在 `design.vue` 内处理；选择 `CLASSICS` 后进入现有经典设计器。

### 4.9 依赖与分包

- 不新增依赖：拖拽使用仓库既有 `useSortable`（`sortablejs`），弹窗使用 `useVbenModal`，图标使用 `@antdv-next/icons`，响应式使用 `@vueuse/core`。
- `MIMIC` 编辑器不引入 `@logicflow/*`；`CLASSICS` 设计器与预览保留独立 chunk。
- 在 Vite 分包配置中为 `classic-designer` 与 `flow-preview-classic` 增加 manualChunks，避免 LogicFlow 进入 MIMIC 首屏。

### 4.10 可访问性与移动端

- 所有卡片可 `Tab` 聚焦，`Enter` 进入编辑，`Delete` 删除，`Esc` 取消选择。
- 「＋」与节点操作提供 `aria-label`；属性面板使用 `aria-labelledby`。
- 移动端：流程列全宽，连接线「＋」常驻（不依赖 hover），属性为底部 Sheet；拖拽长按 200ms 启动，避免与滚动冲突。
- 禁止 `document.body.style.overflow='hidden'` 的长期副作用；页面离开时恢复。

---

## 5. 文件级改造清单

### 5.1 新增

| 文件 | 说明 |
|---|---|
| `designer/mimic/MimicDesigner.vue` | MIMIC 页面壳 |
| `designer/mimic/model/*` | 文档模型、解析、序列化、布局、校验、条件、摘要 |
| `designer/mimic/composables/*` | 文档状态、选中、快捷键、预览聚合 |
| `designer/mimic/components/*` | 流程列、步骤、卡片、插入、分支、操作 |
| `designer/mimic/panels/*` | 流程/节点/分支/条件面板 |
| `designer/mimic/preview/*` | 列表预览 |
| `designer/classic/` | 现有经典设计器文件迁入（仅移动，不改行为） |

### 5.2 重写

| 文件 | 说明 |
|---|---|
| `processDefinition/design.vue` | 模型/预览分发、新建弹窗、只读态 |
| `components/flow-preview.vue` | 预览路由：MIMIC 列表 / CLASSICS 只读画布 |
| `processDefinition/index.vue` | 「查看流程」追加 `mode=preview` |
| `designer/flow-designer.vue` | 迁入 `classic/`，移除 MIMIC 分支 |

### 5.3 删除

| 文件/目录 | 原因 |
|---|---|
| `designer/core/nodes/mimic/*` | LogicFlow 仿钉钉节点、网关、边、拓扑操作全部废弃 |
| `designer/mimic/base-node.vue` | 由 `ApprovalCard.vue` 替代 |
| `designer/mimic/edge-tooltip.vue` | 由 `AddStepPopover.vue` 替代 |
| `designer/mimic/register.ts` | HtmlNode/createApp 机制不再需要 |
| `designer/core/init-data/initMimicData.json` | 由 `createEmptyDocument()` 替代 |
| `use-logic-flow-canvas.ts` 中的 MIMIC 分支 | 仅保留 CLASSICS 路径 |
| `theme-config.ts` 中的 MIMIC 专用 token（如仍被引用则保留画布部分） | 清理无用 token |

### 5.4 保留复用

| 文件 | 用途 |
|---|---|
| `api/workflow/designer/*` | 端点与类型不变 |
| `designer/property/property-format.ts` | `permissionFlag` / `listener` / `nodeRatio` / 条件编解码 |
| `designer/property/listener-rows.vue` | 监听器编辑 |
| `designer/property/node-ext-list.vue` | 节点扩展属性动态表单 |
| `designer/handler/handler-select-modal.vue` | 审批人选择 |
| `designer/handler/*` | 部门树/搜索/已选栏 |
| `classic/*` | 经典模型完整保留 |
| `approval-timeline*` | 审批详情历史，不被预览取代，继续保留 |

---

## 6. 契约红线

以下格式不可变更，序列化/解析单测必须覆盖：

1. `DefJson / NodeJson / SkipJson` 字段名与 camelCase。
2. `nodeType`：`0` 开始、`1` 中间、`2` 结束、`3` 互斥、`4` 并行、`5` 包含。
3. `permissionFlag`：多个办理人用 `@@` 分隔；用户纯 id，角色 `role:`，部门 `dept:`，岗位 `post:`，SpEL 以 `$`/`#` 开头。
4. `nodeRatio`：`0` 或签、`100` 会签、`0~100` 票签通过率、`passCount=N`、`rejectCount=N`、`spel@@表达式`。
5. `skipCondition`：`eq|ne|gt|ge|lt|le|like|notLike @@ 变量|值`，或 `spel@@` / `snel@@` / `default@@` 表达式；空条件视为通过。
6. `ext`：`[{code,value}]` 的 JSON 字符串；`listenerType/listenerPath` 用 `@@` 分隔。
7. `coordinate`：节点 `"x,y|textX,textY"`；边 `"x1,y1;x2,y2|textX,textY"`；只写不读。
8. `anyNodeSkip`：驳回目标白名单，必须存在于流程内。
9. `query-def` 响应缺 `isPublish` 的既有补齐逻辑保留（经 `workflowDefinitionInfo`）。

---

## 7. 测试与验收

### 7.1 单元测试

- `parse` / `serialize` 往返：发起人、审批节点、三类分支、嵌套分支、驳回目标、监听器、ext、票签。
- 历史夹具：`initMimicData`、`demo_leave`、含网关的 MIMIC 定义。
- `layout` 坐标格式与确定性。
- `validate` 与后端规则对齐（单开始、节点编码唯一、审批人、分支非空、并行/包含终止）。
- `condition` 编解码与摘要。
- `use-preview-model` 状态合并（未开始/审批中/已完成、分支状态）。

### 7.2 组件测试

- 插入审批人、删除、上移/下移、拖拽排序。
- 添加/删除条件分支、分支内插入、条件编辑。
- 属性面板修改写回文档；撤销/重做；脏标记。
- 离开拦截与保存。

### 7.3 E2E（Playwright）

1. 新建 MIMIC 流程 → 填写名称/编码/分类 → 添加 2 个审批人 → 加条件分支 → 配置条件 → 保存。
2. 发布 → 定义列表「查看流程」→ 预览结构与设计一致。
3. 发起请假 → 审批详情 → 流程图展示审批中/已完成 → 同意/驳回后的状态与历史正确。
4. 375px 视口：无横向滚动，底部 Sheet 可编辑，长按拖拽可用。
5. 暗黑模式：卡片、边框、状态色、面板正确。

### 7.4 门禁

```powershell
pnpm lint
pnpm typecheck
pnpm test:unit
pnpm build
```

- 后端零改动，无需后端门禁。
- `grep -r "logicflow" src/views/workflow/components/designer/mimic` 零命中。
- MIMIC 路由 chunk 不包含 `@logicflow/*`。

### 7.5 验收清单

- [ ] 新增审批节点 ≤ 2 次点击；新增条件分支 ≤ 2 次点击。
- [ ] 桌面端属性面板常驻，始终可见流程列。
- [ ] MIMIC 无网格、无画布平移/缩放、无左侧调色板。
- [ ] 节点可拖拽排序，且不能拖入非法分支。
- [ ] 分支条件可读、可编辑、可添加“其他情况”。
- [ ] 保存后重开，流程结构、办理人、条件、监听器、扩展属性完全还原。
- [ ] 旧 MIMIC 定义可正常打开；不可打开时有明确诊断。
- [ ] 预览不依赖 hover 即可看到节点状态与审批人。
- [ ] 移动端无横向滚动，面板不遮挡关键操作。
- [ ] `CLASSICS` 设计器行为与本次改造前一致。

---

## 8. 实施任务拆分（单次交付）

> 任务可并行，但同一分支合并、同一版本发布；不设功能开关，不保留旧 MIMIC 路径。

| 任务 | 内容 | 依赖 | 产出 |
|---|---|---|---|
| T1 | 文档模型、parse、serialize、layout、validate、condition、summary + 单测 | 无 | `model/*` 与夹具测试 |
| T2 | `useFlowDocument`、撤销/重做、脏标记、快捷键、选中 | T1 | `composables/*` |
| T3 | 流程列、步骤、审批/发起人/结束卡、插入线、插入气泡、分支块、拖拽 | T1/T2 | `components/*` |
| T4 | 流程属性、审批节点、分支、条件面板；复用选人/监听器/扩展属性 | T1/T2 | `panels/*` |
| T5 | 预览模型、设计态预览、运行态合并、审批详情接入 | T1 | `preview/*`、`flow-preview.vue` |
| T6 | `design.vue` 控制器、新建弹窗、预览路由、CLASSICS 隔离 | T3/T4/T5 | 页面壳 |
| T7 | 删除旧 MIMIC、清理 LogicFlow 分支、分包、暗黑/响应式收尾 | T3/T6 | 删除清单、构建配置 |
| T8 | E2E、门禁、文档回写 | T1–T7 | 验收记录 |

---

## 9. 决策与风险

### 9.1 关键决策

| 决策 | 选择 | 理由 |
|---|---|---|
| MIMIC 渲染方式 | DOM | 顺序/嵌套结构天然适配；内联编辑、拖拽、响应式、可访问性成本最低 |
| 是否保留 MIMIC LogicFlow | 不保留 | 双实现会长期分叉；项目未发布，直接删 |
| 是否保留 CLASSICS | ~~保留~~ → **已移除**（2026-11-20） | 产品确认不再需要画布能力；项目未发布、不兼容 Java 流程数据，删除范围可控（见 `workflow-remove-classic-designer-plan.md`） |
| 发起人如何表达 | 隐式 + 首个 `between` | 与后端 `ResolveApplyNode` 语义一致；UI 与钉钉一致 |
| 结束节点 | 隐式 | 减少无效操作，序列化合成 |
| 坐标怎么办 | 自动生成、只写不读 | 兼容导出/旧消费方，同时让 UI 不依赖坐标 |
| 驳回连线 | 不画，写入 `anyNodeSkip` | 钉钉式“驳回至”是节点属性，不是拓扑线 |
| 状态管理 | 页面级 composable | 单页生命周期，无需全局 store；撤销快照简单可控 |
| 迁移策略 | 读取归一化 + 阻断诊断 | 未发布阶段不引入长期兼容层 |

### 9.2 风险与对策

| 风险 | 影响 | 对策 |
|---|---|---|
| 旧 MIMIC 图结构无法唯一还原为树 | 部分历史定义打不开 | 严格测试夹具；解析失败给出节点级诊断；未发布阶段允许重建 |
| 分支序列化与后端规则不一致 | 保存被拒 | 单元测试锁定 `FlowDefinitionRules` 规则；保存错误定位到节点 |
| 并行/包含分支后继续插入 | 后端拒绝 | UI 在分支块后禁用插入，并解释“必须汇聚到结束” |
| 属性面板能力回退 | 用户配置缺失 | 复用 `between.vue` 的字段与 `property-format.ts`，逐项对照验收 |
| 拖拽跨层级 | 生成非法图 | 每个 `StepList` 独立 Sortable 实例；禁止跨容器 |
| 移动端拖拽与滚动冲突 | 难用 | 长按 200ms 启动；`touch-action` 精细控制；优先提供上移/下移菜单 |
| 条件表达式校验与后端不一致 | 保存失败 | 本地只做 DSL 结构与括号校验；后端错误原样回填 |
| 预览运行态数据缺失 | 状态不准 | `queryFlowChart` 为结构/状态主源，`flowInfo` 为历史补充；缺失时降级为未开始 |
| 代码删除不彻底 | 包体积/维护负担 | 验收时 grep + 构建产物检查；删除旧 MIMIC 目录与 import |

---

## 10. 附录

### 10.1 节点类型与 UI 映射

| 后端 `nodeType` | 含义 | UI 实体 |
|---|---|---|
| 0 | 开始 | 不单独展示；序列化时合成 |
| 1 | 中间节点 | 首个为“发起人”，其后为“审批人” |
| 2 | 结束 | “流程结束”卡片 |
| 3 | 互斥网关 | “条件分支”容器 |
| 4 | 并行网关 | “并行分支”容器 |
| 5 | 包含网关 | “包含分支”容器 |

### 10.2 条件 DSL 示例

| 场景 | 存储 | 展示 |
|---|---|---|
| 金额大于 1000 | `gt@@amount|1000` | 金额 > 1000 |
| 天数等于 3 | `eq@@leaveDays|3` | 天数 = 3 |
| 包含“紧急” | `like@@title|紧急` | 标题包含“紧急” |
| SpEL 表达式 | `spel@@#leaveDays > 2` | `#leaveDays > 2` |
| 其他情况 | 空字符串 | 其他情况 |

### 10.3 运行态状态映射

| `node.status` | 含义 | UI |
|---|---|---|
| 0 | 未办理 | 灰色空心圆 + “未开始” |
| 1 | 待办理 | 琥珀色圆点 + “审批中” |
| 2 | 已办理 | 绿色对勾 + “已完成” |

`chartStatusColor` 仅用于 CLASSICS 画布；MIMIC 列表使用语义 token，不直接消费后端色值。

### 10.4 与现有文档的关系

- 本方案不改变 `workflow-frontend-migration-plan.md` 的契约红线与既有迁移结论。
- 本方案完成后，该文档 §3.3 中 `mimic/base-node.vue`、`mimic/edge-tooltip.vue`、`core/nodes/mimic/*` 的“保留复用”结论由本方案取代。
- `CLASSICS` 相关章节继续有效。
