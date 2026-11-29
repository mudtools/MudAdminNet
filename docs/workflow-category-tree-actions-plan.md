# 流程分类树节点操作收敛方案（方案 C：节点「⋯」菜单）

- 版本：**v1.0（2026-11-29）**
- 前置约束：项目未发布，无历史数据与旧 API 兼容负担；前端组件 props 可一步到位重构，不做 `showStartScope` 过渡期双写。
- 关联文档：`workflow-start-permission-plan.md`（发起范围模型与权限点）、`workflow-start-center-redesign-plan.md`（发起侧口径）、`frontend-form-ui-consistency-plan.md`（表单控件一致性）。

---

## 0. 结论摘要

| 决策 | 规则 |
|---|---|
| 问题定性 | 流程定义页左侧**筛选树**在每个节点常驻蓝色文字按钮"发起范围"，导航控件被配置动作污染 |
| 消除方式 | 树上不出现任何常驻文字按钮；每节点右侧收敛为**一个「⋯」菜单** |
| 显隐规则 | 默认透明，`hover` / 键盘聚焦 / 节点选中时显示；无任何可用操作时**不渲染** |
| 菜单内容 | 配置发起权限、重命名、新增子分类、──、删除分类（danger），按页面上下文 + 权限码裁剪 |
| 职责边界 | 流程定义页 = 筛选 + 就地维护；分类管理页 = 完整 CRUD（表格操作列已是收敛形态，不改） |
| 文案 | 统一"发起范围" → **"发起权限"**，消除"从这里发起流程"的误读 |
| 危险操作 | 删除走 `window.modal.confirm` 二次确认；后端已有前置校验（默认分类 / 存在下级 / 已绑定流程定义 → 601） |
| 后端 | **零改动**，接口与权限码齐备 |

---

## 1. 现状与问题

### 1.1 代码现状

`frontend/admin/src/views/workflow/processDefinition/category-tree.vue:127-136`：`titleRender` 内渲染常驻 `a-button type="link"`，`v-if` 仅受 `showStartScope` 布尔控制，**无 hover 控制、无权限判断、无层级区分**。

`processDefinition/index.vue:373-380`：以 `:show-start-scope="hasAccessByCodes(['workflow:definition:scope'])"` 传入，权限为真时该页所有节点（含根分类）全部显示按钮。

### 1.2 问题清单

| # | 问题 | 证据 |
|---|---|---|
| 1 | 导航控件承担配置职责 | 树的主职是筛选右侧列表，点击节点=筛选；同一行再挂配置按钮 |
| 2 | 同屏两个"发起范围"，作用域不同 | 树上 `target='category'`（继承并集，影响该分类下所有流程）；表格行 `target='definition'`（直接配置） |
| 3 | 文案歧义 | "发起范围"紧邻"请假/出差"，易读成"从这里发起流程"；作者在 `aria-label` 里写的是"配置…的发起范围"，可见文案未改 |
| 4 | 视觉噪音 + 低频动作常驻 | 6 个节点 6 条蓝色链接，浏览列表时注意力被反复拉走 |
| 5 | 继承模型不可见 | 父分类配置会以继承并集作用到子分类，但父/子节点外观与点击风险完全相同，根分类一键即全公司授权 |
| 6 | 权限点只控制"是否出现"，不控制单项 | 有 `workflow:definition:scope` 即全部节点可点，无分类维护能力的管理员只能去另一个页面 |

---

## 2. 目标交互设计

### 2.1 节点行结构

```
[▾] 假勤管理            ⋯
 ├─ [ ] 请假            ⋯
 └─ [ ] 出差            ⋯
```

- 左侧：原有 `label`，保留搜索关键词高亮。
- 右侧：单个图标按钮（`MoreOutlined`），`size="small"`、`type="text"`。
- 默认 `opacity-0`；`group-hover`、`group-focus-within`、节点选中（`selectCode[0] === id`）时 `opacity-100`。
- 按钮 `aria-label` = "更多操作"，键盘可达；点击 `@click.stop`，不触发节点筛选。
- 图标按钮不占文字宽度：`shrink-0`，节点名 `min-w-0` 单行省略。

### 2.2 菜单项（流程定义页）

| 顺序 | 菜单项 | 权限码 | 说明 |
|---|---|---|---|
| 1 | 配置发起权限 | `workflow:definition:scope` | 打开既有 `start-scope-modal`，`target='category'` |
| 2 | 重命名 | `workflow:category:edit` | 打开既有 `category-modal`，`setData({ id })` |
| 3 | 新增子分类 | `workflow:category:add` | 打开 `category-modal`，`setData({ parentId })` |
| 4 | ───（分隔线） | — | 与上组做视觉隔离 |
| 5 | 删除分类（danger） | `workflow:category:remove` | `window.modal.confirm` → `categoryRemove` → 刷新树与列表 |

规则：

1. 菜单项由页面传入的 `actions` 决定（业务上下文），页面侧再按权限裁剪；组件不感知权限码，避免安全逻辑分散。
2. `actions` 为空时整行不渲染「⋯」，避免空菜单。
3. 菜单浮层由 antdv-next 挂 `body`，点菜单项不会冒泡到树节点。
4. 删除确认文案需说明影响；后端 601（默认分类 / 存在下级 / 已绑定流程定义）直接以中文提示透出，前端不重复校验。

### 2.3 与"表单分类树"模式的取舍

项目内已有先例：`views/workflow/form/category-tree.vue` 采用「选中节点 → 底部工具条（新增子级/编辑/删除）」。

该模式**不适用于流程定义页**：本页点击节点的主语义是"筛选右侧列表"，选中即切换工具条会把导航行为与编辑行为绑死；且筛选常态是"未选中=全部"，底部工具条会常驻空白。

因此流程分类树采用**逐节点「⋯」菜单**，操作与选中解耦；删除等危险项靠二次确认与后端前置校验兜底，不依赖选中态。

### 2.4 分类管理页

`views/workflow/category/index.vue` 是 vxe 树表，操作列已有「发起范围 / 编辑 / 新增 / 删除」，本身就是"每行操作收敛"的等价形态，**本次不改结构**，仅统一文案为"发起权限"。

---

## 3. 组件契约

`frontend/admin/src/views/workflow/processDefinition/category-tree.types.ts`（新增）

```ts
export type CategoryTreeAction =
  | 'create-child'
  | 'remove'
  | 'rename'
  | 'start-scope';
```

`category-tree.vue` props / emits：

| 成员 | 类型 | 说明 |
|---|---|---|
| `actions` | `CategoryTreeAction[]`，默认 `[]` | 决定「⋯」菜单项；空数组不渲染入口 |
| `selectCode` | `v-model`（既有） | 节点选中键，用于选中态显示「⋯」 |
| `reload` | emit `[]` | 刷新按钮被点击（既有） |
| `select` | emit `[keys: string[]]` | 节点被选中（既有） |
| `startScope` | emit `[id, label]` | 配置发起权限 |
| `createChild` | emit `[parentId, parentLabel]` | 新增子分类 |
| `rename` | emit `[id, label]` | 重命名 |
| `remove` | emit `[id, label]` | 删除分类（确认与调用由页面负责） |
| `refresh`（expose） | `() => Promise<void>` | 分类增删改后刷新树，**不重置选中与搜索词** |

删除 `showStartScope` prop（无其它调用方，直接移除）。

---

## 4. 实施清单

### 4.1 前端

| # | 文件 | 改动 |
|---|---|---|
| 1 | `processDefinition/category-tree.types.ts`（新） | 导出 `CategoryTreeAction` |
| 2 | `processDefinition/category-tree.vue` | 移除常驻按钮；`titleRender` 右侧改 `Dropdown + MoreOutlined`；新增 4 个 emit 与 `refresh()` expose；删除 `showStartScope` |
| 3 | `processDefinition/index.vue` | `categoryActions` computed（按权限裁剪）；接入发起权限 / 重命名 / 新增子分类 / 删除四个 handler；引入 `category-modal`；树 ref + `refresh()`；表格操作列文案改 i18n"发起权限" |
| 4 | `category/index.vue` | 表格操作列文案改 i18n"发起权限" |
| 5 | `packages/ui/src/locales/langs/zh-CN/pages.json`、`en-US/pages.json` | 新增 `pages.workflow.category.{actions,startScope,rename,createChild,remove,removeConfirm}`；`pages.workflow.startScope.title` 改为"发起权限" |
| 6 | `processDefinition/category-tree.test.ts` | 重写：空 actions 不渲染、菜单项按 actions 生成、三个 emit 断言 |
| 7 | `components/__tests__/start-scope-modal.test.ts` | 标题断言随文案调整 |

### 4.2 后端

无改动。依赖既有能力：

- `DELETE /workflow/category/{id}`：权限 `workflow:category:remove`，前置校验（默认分类 / 存在下级 / 已绑定流程定义）返回 601 中文提示。
- `POST/PUT /workflow/category`：权限 `workflow:category:add` / `edit`。
- `GET/PUT /workflow/category/{id}/start-scope`：权限 `workflow:definition:scope`。

---

## 5. 测试矩阵

| 用例 | 断言 |
|---|---|
| 空 actions | 不渲染 Dropdown，节点文本仍可见 |
| 仅 `start-scope` | 菜单含"配置发起权限"，触发 `menuClick` 后 emit `startScope(id, label)`，id 为字符串 |
| 含 `remove` | 菜单含分隔线与"删除分类"，item 带 `danger: true`，emit `remove` |
| 键盘可达 | 图标按钮有 `aria-label`，`focus-within` 下可见 |
| 点击不筛选 | 图标按钮点击不触发 `select` emit |
| 现有能力不回退 | 搜索高亮、刷新按钮、节点选中筛选保持原行为 |

---

## 6. 验收清单

1. 流程定义页左侧树默认状态零文字按钮；悬停任一节点出现「⋯」，移出消失；选中节点常显。
2. 「⋯」内四项齐全，缺权限时对应项不出现；四项都无权限时无「⋯」。
3. 新增子分类 / 重命名后树自动刷新且**保持当前选中与搜索词**；删除后若删的是选中分类，选中回到"全部"。
4. 删除被后端拒绝（有下级 / 已绑定流程）时，错误文案原样透出，树不刷新。
5. 分类管理页文案为"发起权限"，表格操作列结构与权限显隐不变。
6. 发起权限弹窗标题为"发起权限 - {名称}"，创建与保存链路不受影响。
7. `pnpm --dir admin typecheck`、`eslint`、`prettier --check`、`pnpm --dir admin test:unit src/views/workflow` 全绿。

---

## 7. 非目标与风险

### 7.1 非目标

- 不改造分类管理页的 vxe 树表为节点菜单。
- 不新增后端端点、权限码或表结构。
- 不做右键菜单（与「⋯」重复）。
- 不做树节点拖拽排序。

### 7.2 风险与对策

| 风险 | 对策 |
|---|---|
| 触屏/无 hover 设备看不到入口 | 选中节点常显；图标按钮保留 `aria-label` 与键盘聚焦显示 |
| 误点删除 | danger 样式 + 二次确认 + 后端 601 前置校验；确认文案写明"存在子分类或已绑定流程时不可删除" |
| Dropdown 与树节点点击冲突 | 图标按钮 `@click.stop`；浮层挂 `body` |
| 增删改后树与列表不一致 | 统一 `refresh()` + 列表 `reload()`，删除选中项时清空选中 |
| 文案统一影响契约测试 | 仅前端 i18n 与硬编码文案，不涉及接口字段 |

---

## 8. 变更记录

| 版本 | 日期 | 说明 |
|---|---|---|
| v1.0 | 2026-11-29 | 方案 C 落盘：节点「⋯」菜单、权限裁剪、删除二次确认、文案统一"发起权限" |
