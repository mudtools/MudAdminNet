# 管理端全局 UI 设计规范与四种界面风格实施手册（定稿 v1.0）

> **状态**：定稿（Design Baseline v1.0）  
> **定稿日期**：2027-01-01  
> **配套可交互原型**：[`docs/html/admin-menu-layout-preview.html`](./html/admin-menu-layout-preview.html)（单文件离线原型，浏览器直接打开）  
> **适用工程**：`frontend/` pnpm workspace —— 管理端 `@mud/admin-web`（首选落地端）、业务工作台 `@mud/biz-web`（共享 `shell`/`ui` 部分同步生效）  
> **不在本规范范围**：移动端 `@mud/mobile-app`（H5 / Capacitor 原生端继续使用 Vant 4 与 `mobile.css` 体系，禁止引入任何 PC 包或 PC 样式）

---

## 0. 使用说明与术语约定

### 0.1 三种查阅方式配合使用

| 材料 | 用途 | 优先级 |
| --- | --- | --- |
| 本设计文档（`docs/设计规范-管理端全局UI与四种界面风格.md`） | 工程落位、Token 命名、组件尺寸、交互边界、门禁约束、验收断言的唯一基线 | **最高**（工程实施以本文为准） |
| 原型 HTML（`docs/html/admin-menu-layout-preview.html`） | 直观查看 4 风格 × 深浅色 × 7 布局 × 组件样板的真实渲染效果与 DOM 结构 | 视觉参照；原型内变量名为 `--brand`/`--tstyle`，落地时按本文 §2 映射替换 |
| 现有前端代码（`packages/core` / `styles` / `ui` / `shell`） | 已有可复用组件与运行时机制 | 冲突时按本文 §1 的「复用与改造决策」执行 |

> ⚠️ **禁止直接照抄原型代码进生产仓库**，原型为便于离线演示存在以下刻意简化：
> 1. 原型选择器挂在 `.app[data-tstyle]` 上；生产环境必须挂在 **`html[data-ui-style]`** 上（原因见 §1.3，antdv-next 弹层 Teleport 到 `body` 后不在内部 `.app` 容器内）。
> 2. 原型文案为中文硬编码；生产代码用户可见文案**必须走 vue-i18n `t()`**，否则 `pnpm check:i18n` 直接失败。
> 3. 原型 z-index（如 84）为单页演示值；生产必须复用 `--mud-z-*` 令牌体系（见 §2.5）。
> 4. 原型颜色变量 `--mud-color-*` 与 `--ant-*` 未做桥接；生产必须使用本文 §2.2 的 `--ui-*` 语义桥接层。

### 0.2 原型快速走查路径

| 想核对的内容 | 在原型中的操作路径 |
| --- | --- |
| 切换 4 种全局界面风格 | 顶栏右侧齿轮（偏好设置）→「界面风格」4 张缩略图卡；或标签栏右侧「谷歌 / 朴素 / 卡片 / 轻快」快捷下拉 |
| 查看深色模式与品牌换肤 | 顶栏月亮按钮切换深浅色；齿轮抽屉内切换 6 个品牌色预设 |
| 查看 7 种布局栅格 | 原型最上方「布局选择」卡片组（垂直 / 双列菜单 / 水平 / 侧边导航 / 混合垂直 / 混合双列 / 内容全屏） |
| 查看菜单 4 风格与折叠 | 点击左侧一级菜单（如「工作流」）展开二级分组；顶栏折叠按钮收起为 72px 窄轨 |
| 查看列表页瘦身页头与 4 风格表格 | 左侧进入「系统管理 → 用户管理」或「AI 配置 → AI 智能体」 |
| 查看卡片双视图与 AI 模型样板 | 点击标签「AI 模型」（默认卡片视图），工具栏可切「卡片 / 列表」、3/4 列；行操作体验默认模型保护 |
| 查看 Dialog 对话框 4 风格 | 列表页或卡片页点击「新增 / 编辑 / 详情 / 删除」；对话框底部可直接点击 4 风格按钮实时换肤 |
| 查看 Drawer 抽屉 4 风格 | 列表页或卡片页工具栏点击「抽屉样板」；抽屉内可切方向（右/左/上/下）、宽度（420/520/680）、模态/非模态，并可「转为对话框」 |

---

## 1. 工程现状盘点与总体落地架构

### 1.1 现有资产盘点（已核对仓库源码）

| 现有能力 | 代码位置（真实路径） | 现状 | 本次落地策略 |
| --- | --- | --- | --- |
| 4 种风格枚举类型 | `packages/core/src/preferences/types.ts`：`TabsStyleType = 'brisk' \| 'card' \| 'chrome' \| 'plain'` | 已存在 | **复用该联合类型**，导出别名 `UiStyleType` 或重命名 `UiStyleType` 并让 `TabsStyleType` 兼容引用 |
| 标签风格默认值 | `packages/core/src/preferences/config.ts`：`tabbar.styleType: 'chrome'` | 仅作用于标签栏 | 保留字段做迁移兼容；全局风格单一真源改为新增的 `theme.uiStyle`（见 §1.2） |
| 谷歌标签 SVG 底角 | `packages/ui/src/ui/tabs/components/tabs-chrome/tabs.vue`（`--gap:7px`） | 已实现弧形顶角与外扩曲线 | 直接复用，**禁止重写 SVG 几何**；仅修激活底色为不透明实色与 CSS 变量化（见 §5.1） |
| 朴素/卡片/轻快标签 | `packages/ui/src/ui/tabs/components/tabs/tabs.vue`（`typeClasses` 中 `plain/card/brisk`） | 已实现基础类名 | 按 §5.2 规格微调高度、边框与指示线数值，支持 CSS 变量主题色 |
| 标签工具挂件 | `packages/ui/src/ui/tabs/components/widgets/`（`tool-refresh.vue` / `tool-more.vue` / `tool-screen.vue`） | 刷新、更多、最大化已存在 | 复用；补齐右键菜单批量动作边界与最大化还原条（见 §5.3） |
| 7 种布局枚举与判断 | `packages/core/src/preferences/types.ts` `LayoutType`、`use-preferences.ts` `isSideMode` 等 | 已有 7 种枚举 | 保留枚举，按 §3.1 映射表对齐栅格宽度与折叠宽度 |
| 顶栏与用户下拉 | `packages/shell/src/layouts/basic/header/`、`user-dropdown.vue` | 已有挂件框架 | 按 §4 对齐 7 项顺序、快捷键与下拉内容；补齐偏好抽屉入口与全局风格联动 |
| 偏好抽屉与块 | `packages/shell/src/layouts/widgets/preferences/blocks/`（`layout/tabbar.vue`、`theme/theme-color.vue` 等） | 已有偏好抽屉框架 | 新增 `theme/ui-style.vue`（或在 `layout/` 下）「界面风格」2×2 缩略图块；原标签风格选择迁移说明 |
| 卡片与双视图 | `packages/ui/src/ui/business/view-mode-switch/view-mode-switch.vue`、`entity-card/entity-card.vue`、`card-view-panel/card-view-panel.vue`、`packages/ui/src/ui/grid/use-dual-view-list.ts` | 双视图与卡片已存在 | 按 §8.2 修卡片等高、按钮对比度、工具栏与默认模型保护 |
| PC 样式与暗色体系 | `packages/styles/src/tokens.css`、`antdv-next/index.css` | **PC 端走 `--ant-*` 与 `html.dark`；`tokens-dark.css` 只由 `mobile.css` 引入，PC 不消费** | 新增 `--ui-*` 变量层时**同时桥接 `--ant-*` 与 `--mud-*`**，深色通过 `html.dark[data-ui-style="..."]` 覆写（见 §2.2） |
| 偏好 DOM/CSS 下发 | `packages/core/src/preferences/preferences-dom.ts`、`update-css-variables.ts`、`use-preferences.ts` | 已有 CSS 变量写入工具 | 在偏好下发副作用中新增 `document.documentElement.dataset.uiStyle = theme.uiStyle` |

### 1.2 核心决策：全局风格偏好字段设计

**定稿决策：新增 `theme.uiStyle` 作为全局界面风格的唯一真源，默认 `'chrome'`。**

不把 `tabbar.styleType` 直接改名为全局字段的原因：`tabbar.styleType` 语义绑定在标签栏上，若直接改名会让历史持久化数据、埋点、`zh-CN/preferences.json` 中「标签页风格」文案和现有单测产生歧义。采用「新增 `theme.uiStyle` + 一次性迁移旧值」最干净且向后兼容。

```ts
// packages/core/src/preferences/types.ts 变更
export type UiStyleType = 'brisk' | 'card' | 'chrome' | 'plain';
// 保留兼容（现有 TabsProps.styleType 仍可引用）
export type TabsStyleType = UiStyleType;

export interface ThemePreferences {
  // ...现有字段保持不变
  /** 全局界面风格：驱动侧栏/顶栏/标签/筛选/表格/按钮/卡片/Dialog/Drawer/弹层 */
  uiStyle: UiStyleType;
}
```

```ts
// packages/core/src/preferences/config.ts 变更
theme: {
  // ...现有字段
  uiStyle: 'chrome', // 定稿默认：谷歌风格
},
// tabbar 块保留 styleType，但组件内部改为读取 theme.uiStyle：
// tabs-view.vue 中 styleType 默认值改为跟随 theme.uiStyle（props 显式传入时优先 props）
```

**迁移规则（在 `preferences.ts` 读取本地持久化缓存合并默认值之后执行一次）：**
1. 若持久化缓存中存在 `tabbar.styleType` 且用户从未显式设置过 `theme.uiStyle`（判断缓存对象 `theme` 下无 `uiStyle` 键），则将 `theme.uiStyle = cached.tabbar.styleType`。
2. `tabbar.styleType` 保留在 schema 中（避免反序列化报错），但 UI 上不再单独暴露「标签风格」下拉，避免两个开关互相覆盖。

**默认值与联动开关（对应原型 `state` 字段）：**

| 原型状态字段 | 工程落地归属 | 定稿默认值 | 说明 |
| --- | --- | --- | --- |
| `tabStyle`（原型驱动全局的键名） | `theme.uiStyle` | `'chrome'` | 全局 4 风格唯一真源 |
| `tabShowIcon` | `tabbar.showIcon`（已存在） | `true` | 标签左侧图标 |
| `tabShowMore` | `tabbar.showMore`（已存在） | `true` | 标签栏右侧「更多」按钮 |
| `tabShowMax` | `tabbar.showMaximize`（已存在，注意拼写是 Maximize） | `true` | 标签栏右侧「最大化」按钮 |
| `showTabs` | `tabbar.enable`（已存在） | `true` | 是否显示多标签栏 |
| `themeColor` | `theme.colorPrimary`（已存在） | `'#2563EB'`（见 §2.3 说明） | 6 套品牌色预设 |
| `dark` | `theme.mode: 'light' \| 'dark' \| 'auto'`（已存在） | `'auto'` | 深浅色模式 |

### 1.3 DOM 挂载点（⚠️ 最关键的架构约束）

**全局风格属性必须写入 `<html>`（`document.documentElement`），同时可选镜像到 BasicLayout 根节点供局部调试：**

```html
<html lang="zh-CN" data-ui-style="chrome" class="dark"> <!-- class="dark" 仅在深色模式时存在 -->
```

**原因：**
- antdv-next 的 `Modal` / `Drawer` / `Select` 下拉 / `Tooltip` / `Popover` / `message` 默认通过 Teleport 挂载到 `document.body` 下。如果把 `data-ui-style` 挂在 BasicLayout 内部的 `<div class="app">` 上，**所有 Teleport 弹窗都拿不到风格变量，导致页面内是卡片风、弹出来却是默认样式**。
- 挂在 `<html>` 上后，页面组件与 body 下所有浮层统一命中 `html[data-ui-style="..."]` 选择器。
- 深色模式沿用项目现有 `html.dark` 类名约定（见 `antdv-next/index.css` 中的 `html.dark` 用法），组合选择器写作 `html.dark[data-ui-style="plain"]`。

**下发实现位置：**
在 `packages/core/src/preferences/` 的偏好同步流程中（`preferences.ts` 的订阅回调或新增 `applyUiStylePreference(preference)` 并在初始化与 `theme.uiStyle` 变更时调用），修改 DOM：

```ts
// 建议放入 packages/core/src/preferences/preferences-dom.ts 并导出
export function applyUiStyle(preference: Pick<Preferences, 'theme'>): void {
  if (typeof document === 'undefined') return;
  document.documentElement.dataset.uiStyle = preference.theme.uiStyle;
}
```

### 1.4 样式文件组织与选择器优先级规范

为避免 4 种风格互相覆盖或特异性失控，统一按以下文件与层叠顺序组织（全部放在 `@mud/styles` 包内，通过入口导出）：

| 顺序 | 文件（建议新建位置） | 职责 | 选择器写法约束 |
| --- | --- | --- | --- |
| 1 | `packages/styles/src/ui-style/tokens.css` | 定义 `--ui-*` 语义变量默认值、4 风格覆写、深色覆写、桥接 `--ant-*` | `html[data-ui-style="chrome"] { ... }`、`html.dark[data-ui-style="chrome"] { ... }` |
| 2 | `packages/styles/src/ui-style/antdv-bridge.css` | antdv-next 组件（Modal/Drawer/Btn/Input/Select/Table/Pagination/Tabs/Menu/Tag/Switch）皮肤覆写 | `html[data-ui-style="..."] .ant-btn { ... }` |
| 3 | `packages/styles/src/ui-style/shell.css` | 侧栏菜单、顶栏挂件、标签栏、面包屑、双列轨道 | `html[data-ui-style="..."] .mud-shell-...`（或布局既有 BEM/语义类名） |
| 4 | `packages/styles/src/ui-style/patterns.css` | 列表页骨架、筛选面板、分页条、业务卡片双视图 | 作用于共享骨架语义类（如 `mud-list-page`、`mud-filter-panel`） |
| 5 | 组件 SFC `<style scoped>` | 仅放布局结构（flex/grid/gap/padding 结构值），颜色与圆角一律消费 `var(--ui-*)` | 不在 scoped 样式里写死风格 hex 色值 |

**引入位置**：在 PC 端样式入口（`packages/styles/src/index.ts` 或 `packages/styles/src/design/index.ts` 的 PC 链路，确保在 `antdv-next/index.css` **之后**引入）按上述顺序 `@import` 或汇总导出。
**移动端隔离**：`packages/styles/src/mobile.css` **不得**引入 `ui-style/*`，保证 APP 零影响。

---

## 2. 设计 Token 规范

### 2.1 色彩体系与品牌预设

原型定稿默认品牌蓝为 `#2563EB`；仓库现有 `tokens.css` 中 `--mud-color-primary` 为 `#1677ff`（Ant Design 默认蓝）。
**定稿口径**：组件样式中**严禁写死任何品牌蓝 hex**，统一消费 `var(--ui-brand)` / `var(--ant-color-primary)`。默认品牌色值集中在品牌预设配置中维护——若产品决定上线默认沿用 `#1677FF`，只需改预设第一项，整套 UI 自动适配。

**6 套品牌色预设（对应原型 `BRAND_PRESETS`）：**

| 预设名称 | 主色 `hex`（`--ui-brand` / `--ant-color-primary`） | 浅色强调文字 `ink`（`--ui-brand-ink`） | 深色强调文字 `darkInk` | 浅底 `--ui-brand-soft`（浅/深） |
| --- | --- | --- | --- | --- |
| 默认蓝 | `#2563EB` | `#1D4ED8` | `#60A5FA` | `rgba(37,99,235,.11)` / `rgba(37,99,235,.18)` |
| 紫罗兰 | `#7C3AED` | `#6D28D9` | `#A78BFA` | 由 `hex` 按 alpha `0.11 / 0.18` 计算 |
| 青碧 | `#0D9488` | `#0F766E` | `#2DD4BF` | 同上 |
| 翠绿 | `#16A34A` | `#15803D` | `#4ADE80` | 同上 |
| 活力橙 | `#EA580C` | `#C2410C` | `#FB923C` | 同上 |
| 玫红 | `#E11D48` | `#BE123C` | `#FB7185` | 同上 |

> 品牌色写入方式：复用项目现有 `theme.colorPrimary` 写入链路（`update-css-variables.ts` 已将 `theme.colorPrimary` 同步给 antdv ConfigProvider），在 `tokens.css` 中令 `--ui-brand: var(--ant-color-primary, var(--mud-color-primary))` 或在下发时同时设置 `--ui-brand` / `--ui-brand-ink` / `--ui-brand-soft`（推荐后者，三件套一起下发，保证 hover 墨色与深色墨色准确）。

### 2.2 `--ui-*` 语义桥接变量完整定义表

以下变量是**全部组件唯一直接消费的颜色与表面变量**（括号内为对应的 `--ant-*` / `--mud-*` 来源）：

| 变量名 | 语义 | 浅色默认值 | 深色默认值 | 桥接说明 |
| --- | --- | --- | --- | --- |
| `--ui-brand` | 品牌主色 | `var(--ant-color-primary)`（默认预设 `#2563EB`） | 同左（随品牌预设） | 与 `--ant-color-primary` 一致 |
| `--ui-brand-ink` | 品牌深文字（浅蓝底上的文字、链接 hover） | `#1D4ED8`（按预设表） | `#60A5FA`（按预设 darkInk） | 满足在 `--ui-brand-soft` 上的可读对比度 |
| `--ui-brand-soft` | 品牌浅底（选中底、focus ring、胶囊底） | `rgba(37,99,235,.11)` | `rgba(37,99,235,.18)` | 切换预设按 11% / 18% alpha 计算 |
| `--ui-app-bg` | 主工作区画布底色 | `#F5F7FB` | `#0B1322` | 对应 `--mud-color-background` / `--ant-color-bg-layout` |
| `--ui-surf` | 卡片/表格/弹窗主表面 | `#FFFFFF` | `#121C30` | 对应 `--ant-color-bg-container` |
| `--ui-surf-2` | 次级表面（输入框填充底、分组内嵌底、表头次底） | `#F6F8FC` | `#0E1729` | 风格可覆写（见 §2.4） |
| `--ui-th-bg` | 表头底色 | `#F8FAFC` | `#162238` | 风格可覆写 |
| `--ui-in-bg` | 输入框/选择器背景 | `#FFFFFF` | `#0E1729` | 对应 `--ant-color-bg-container` 覆写 |
| `--ui-in-bd` | 输入框默认边框 | `#D3DFEB` | `#2A3B58` | 对应 `--ant-color-border` |
| `--ui-row-hover` | 表格/列表行 hover | `#F5F9FF` | `#172540` | 风格可覆写 |
| `--ui-row-sel` | 表格/列表行选中 | `#EAF3FF` | `#15294D` | 风格可覆写 |
| `--ui-ink` | 一级正文/标题 | `#0F172A` | `#E5EDF8` | 对应 `--ant-color-text` |
| `--ui-ink-2` | 二级正文 | `#475569` | `#C7D2E3` | 对应 `--ant-color-text-secondary` |
| `--ui-ink-3` | 三级辅助/占位 | `#64748B` | `#8FA1B9` | 对应 `--ant-color-text-tertiary` |
| `--ui-ink-4` | 弱提示/禁用说明 | `#94A3B8` | `#64748B` | 对应 `--ant-color-text-quaternary` |
| `--ui-line` | 常规分隔线/卡片边框 | `#E2E8F0` | `#223047` | 对应 `--ant-color-border-secondary` |
| `--ui-line-soft` | 弱分隔线（表内横线、内边框） | `#EDF2F7` | `#1C2940` | — |
| `--ui-pop-bd` | 浮层（下拉/Popover/命令面板）边框 | `var(--ui-line)` | `#334666` | plain 风格覆写为深灰硬边框 |
| `--ui-tab-act-bg` | **标签激活底（必须不透明实色！）** | `color-mix(in srgb, var(--ui-brand) 12%, var(--ui-surf))` | `color-mix(in srgb, var(--ui-brand) 28%, var(--ui-surf))` | 见下方 ⚠️ |
| `--ui-danger` / `--ui-danger-soft` / `--ui-danger-text` | 危险操作色 | `#DC2626` / `#FEF2F2` / `#DC2626` | `#F87171` / `rgba(248,113,113,.12)` / `#F87171` | 与 `--ant-color-error` 对齐 |
| `--ui-success` / `--ui-success-soft` / `--ui-success-text` | 启用/在线成功色 | `#16A34A` / `#F0FDF4` / `#15803D` | `#4ADE80` / `rgba(74,222,128,.12)` / `#4ADE80` | 状态点/胶囊标签 |

> ⚠️ **`--ui-tab-act-bg` 不透明实色规则（原型踩坑记录）**：
> 谷歌风格标签使用 SVG 路径绘制底部外扩曲线（`--gap:7px`），如果激活底色用半透明 `rgba(...)`，标签主体和 SVG 接缝处会出现**双层叠加的深色细线**。
> 因此必须使用 `color-mix(in srgb, var(--ui-brand) 12%, var(--ui-surf))` 生成**不透明实色**，并让 SVG 路径填充色与标签主体背景色统一引用 `var(--ui-tab-act-bg)`。
> 同时 `tabs-chrome/tabs.vue` 中的背景层（原型 `.chr-bg`、`.chr-foot`）必须 `z-index: -1` 且标签本身建立层叠上下文（`position: relative; isolation: isolate` 或 `z-index: 1`），否则背景层会盖住文字与图标。

### 2.3 功能色与语义色规范

| 语义 | 使用场景 | 前景/文字色 | 背景色 | 备注 |
| --- | --- | --- | --- | --- |
| 启用 / 正常 / 成功 | 状态胶囊「启用」、头像在线绿点 | `var(--ui-success-text)` | `var(--ui-success-soft)` | 胶囊带 6px 圆点前缀（圆点用实心 `--ui-success`） |
| 停用 / 禁用 | 状态胶囊「停用」 | `var(--ui-ink-3)` | `var(--ui-surf-2)` | 灰色胶囊，边框 `1px solid var(--ui-line)` |
| 警告 / 待处理 | 待审核、额度预警 | `#B45309`（深：`#FBBF24`） | `#FFFBEB`（深：`rgba(251,191,36,.14)`） | — |
| 失败 / 错误 | 调用失败、删除按钮文字 | `var(--ui-danger-text)` | `var(--ui-danger-soft)` | 表格行内删除用纯文字 `var(--ui-danger-text)`，无底框 |

### 2.4 圆角、间距、尺寸、阴影与动效 Token

#### 2.4.1 全局圆角变量族（驱动 4 风格切换的核心机制）

所有组件的圆角**禁止写死 px**，统一引用下表 `--ui-r-*` 变量；4 种风格只需在 `tokens.css` 覆写这组变量即可改变全局圆角语言：

| 变量名 | 用途 | Chrome（谷歌） | Plain（朴素） | Card（卡片） | Brisk（轻快） |
| --- | --- | --- | --- | --- | --- |
| `--ui-r-btn` | 按钮 `.btn` / `.ant-btn` | `999px` | `0px` | `9px` | `4px` |
| `--ui-r-input` | 输入框/选择器 | `10px`（搜索面板内胶囊可 `999px`，表单内统一 `10px`） | `0px` | `9px` | `0px`（下划线样式） |
| `--ui-r-card` | 大卡片/表格容器/筛选面板 | `16px` | `0px` | `14px` | `0px` |
| `--ui-r-menu` | 侧栏菜单项 | `999px` | `0px` | `10px` | `6px`（仅文字 hover 底用） |
| `--ui-r-tag` | 状态标签/胶囊标签 | `999px` | `2px` | `6px` | `3px` |
| `--ui-r-dlg` | Dialog / 命令面板圆角 | `20px` | `0px` | `18px` | `6px` |
| `--ui-r-pop` | 下拉菜单/Popover/通知弹层圆角 | `14px` | `0px` | `12px` | `6px` |
| `--ui-r-pill-icon` | 一级菜单图标底盒 / Logo M 块 | 图标 `50%` / Logo `12px` | 图标 `0px`（无底盒） / Logo `3px` | 图标 `9px` / Logo `10px` | 图标 `0px`（纯线性图标） / Logo `0px`（线框） |
| `--ui-shadow-card` | 大卡片阴影 | `none`（或极浅 `0 1px 2px rgba(15,23,42,.04)`） | `none` | `0 10px 26px -16px rgba(15,23,42,.18)` | `none` |
| `--ui-shadow-pop` | 浮层/Dialog 阴影 | `0 24px 64px -24px rgba(15,23,42,.28)` | `8px 8px 0 rgba(15,23,42,.16)`（硬偏移） | `0 28px 60px -24px rgba(15,23,42,.28)` | `0 8px 24px -12px rgba(15,23,42,.14)` |
| `--ui-shadow-btn` | 按钮阴影 | `none`（主按钮可带品牌色柔光 `0 4px 10px -4px var(--ui-brand-soft)`） | `none` | `0 2px 5px -2px rgba(15,23,42,.14)` | `none` |
| `--ui-focus-ring` | 键盘/聚焦外发光 | `0 0 0 3px var(--ui-brand-soft)` | `0 0 0 2px var(--ui-brand-soft)` | `0 0 0 3px var(--ui-brand-soft)` | `0 0 0 2px var(--ui-brand-soft)`（输入框本身改为底边线加粗变色） |

> 深色模式下 `--ui-shadow-card` 改为 `none`（Card 风格卡片改用边框 `1px solid #223047` + `0 12px 28px -16px rgba(0,0,0,.5)`），`--ui-shadow-pop` 加深为 `0 24px 64px -20px rgba(0,0,0,.55)`（Plain 深色硬投影为 `8px 8px 0 rgba(0,0,0,.45)`）。

#### 2.4.2 间距与字号阶梯（复用现有 `--mud-*` 令牌）

| 用途 | 定稿值 | 对应现有 Token |
| --- | --- | --- |
| 图标与文字间距 | `6px`（小按钮/菜单内）~ `11px`（侧栏一级菜单） | `--mud-space-2` (8px) / `--mud-space-3` (12px) |
| 按钮内边距 | 标准 `0 12px`，紧凑工具栏 `0 10px` | `--mud-space-3` (12px) |
| 表单两列栅格列间距 | `16px` | `--mud-space-4` (16px) |
| 表单行间距 | `14px` ~ `16px` | `--mud-space-4` (16px) |
| 卡片内边距 | 标准 `16px`，筛选面板 `14px 16px` | `--mud-space-4` (16px) |
| 工作区（content）内边距 | `14px 16px 16px`（紧凑），页面区块间距 `14px` | 写入 `--ui-page-gutter: 14px 16px` |
| 基础正文字号 | `13px`（表格/菜单/表单），行高 `1.55` | `--mud-font-size-sm` (13px) |
| 辅助/说明文字 | `12px` ~ `12.5px` | `--mud-font-size-xs` (12px) |
| 卡片/列表标题 | `15px`，`font-weight: 600` | — |
| 页头标题（仅概览/关于等保留大页头的页面） | `20px`，`font-weight: 600` | `--mud-font-size-2xl` 以下 |

#### 2.4.3 动效与层级（z-index）规范

- **时长与曲线**：微交互（hover/边框/背景）`120ms ease`（`--mud-duration-fast`）；面板开合 `200ms cubic-bezier(.22,1,.36,1)`（`--mud-duration-base` 曲线替换）；抽屉滑入 `240ms cubic-bezier(.22,1,.36,1)`。
- **无障碍动效**：全局保留 `@media (prefers-reduced-motion: reduce) { *, *::before, *::after { transition: none !important; animation: none !important; } }`。
- **z-index 层级表（对齐现有 `--mud-z-*`，禁止散装数字）**：

| 层级名称 | 值 | 适用元素 | 现有 Token |
| --- | --- | --- | --- |
| 固定表头/吸底分页 | `10` | 列表内 `sticky` 元素 | 组件内部局部层级 |
| 吸顶顶栏 | `100` | `.topbar` / `.app-header` | `--mud-z-header: 100` |
| 标签栏与右键菜单触发 | `120`（标签栏局部），标签右键菜单用 popup 层 | `.tabbar` | `--mud-z-tabbar: 200`（固定标签栏） |
| 抽屉 / 非模态浮层 | `300` | 偏好抽屉、业务 Drawer、锁定屏幕遮罩（锁屏可 600） | `--mud-z-sheet: 300` |
| 下拉菜单 / Select 下拉 / Tooltip / Dialog / 命令面板 | `400`（同级后开者自动递增由 antdv 管理） | Popover、Dropdown、Modal | `--mud-z-popup: 400` |
| Toast / Message 全局提示 | `500` | antdv message / notification | `--mud-z-toast: 500` |
| 标签最大化浮动还原条 | `450` | 标签最大化时右上角的「还原」浮动按钮 | 介于 popup 与 toast 之间 |

---

## 3. 应用骨架（App Shell）与 7 种布局规范

### 3.1 布局枚举映射与精确栅格尺寸

原型 7 个布局键与真实 `Preferences.app.layout`（`LayoutType`）枚举对应关系如下：

| 原型 `data-layout` | 原型名称 | 真实 `app.layout` 枚举 | 定稿 CSS Grid（展开态） | 折叠态 |
| --- | --- | --- | --- | --- |
| `vertical` | 垂直（侧栏 Logo） | `'sidebar-nav'` | `columns: 236px minmax(0,1fr)`；`rows: 56px minmax(0,1fr)`；`areas: "side topbar" "side main"` | 侧栏收窄为 `72px`（`sidebar.collapseWidth` 建议设为 `72`，原型定稿为 72px） |
| `horizontal` | 水平 | `'header-nav'` | `columns: minmax(0,1fr)`；`rows: 100px minmax(0,1fr)`（首行 Logo+工具 52px + 第二行横向菜单 48px）；侧栏隐藏 | 无侧栏 |
| `headerSidebarNav` | 侧边导航（顶栏贯通） | `'header-sidebar-nav'` | `columns: 236px minmax(0,1fr)`；`rows: 56px minmax(0,1fr)`；`areas: "topbar topbar" "side main"`（Logo 位于顶栏左侧） | 侧栏 `72px` |
| `mixedMenu` | 混合垂直 | `'mixed-nav'` | `columns: 224px minmax(0,1fr)`；`rows: 56px minmax(0,1fr)`；`areas: "topbar topbar" "side main"`（顶栏放一级菜单，侧栏放当前一级下的子菜单） | 侧栏隐藏时 `columns: 0 minmax(0,1fr)`（对应 `sidebar.hidden`） |
| `twoColumn` | 双列菜单 | `'sidebar-mixed-nav'` | `columns: 80px 220px minmax(0,1fr)`；`rows: 56px minmax(0,1fr)`；`areas: "rail colA topbar" "rail colA main"` | 手动收起第二列 `colA` 时宽度变 `0`；无子菜单模块自动隐藏第二列（见 §3.2） |
| `headerTwoColumn` | 混合双列 | `'header-mixed-nav'` | `columns: 196px 188px minmax(0,1fr)`；`rows: 56px minmax(0,1fr)`；`areas: "topbar topbar topbar" "colA colB main"` | `colB` 无内容时宽度变 `0`（`.hide-colB`） |
| `fullContent` | 内容全屏 | `'full-content'` | `columns: minmax(0,1fr)`；`rows: minmax(0,1fr)`（隐藏侧栏/标签栏；顶栏可保留精简条或全隐，原型保留精简顶栏以提供「展开菜单」恢复按钮） | 固定无侧栏，顶栏显示「展开菜单」按钮恢复布局 |

> **侧栏宽度参数对齐**：`config.ts` 现有 `sidebar.width: 224`、`collapseWidth: 60`、`mixedWidth: 80`。实施时若按本定稿对齐，将 `sidebar.width` 改为 `236`、`collapseWidth` 改为 `72`；双列轨道固定 `80px`（与 `mixedWidth: 80` 一致）。若担心影响存量用户布局比例，可将 `sidebar.width` 保持 `224`（其余栅格不变），但同一项目内**只能选定一个值作为默认**，本文以定稿 `236 / 72` 为准。

### 3.2 各布局行为规则

1. **Logo 显示规则**：`sidebar-nav`（侧栏 Logo）时顶栏左侧不重复显示 Logo，改显示「侧栏折叠按钮 + 面包屑」；`header-nav` / `header-sidebar-nav` / `mixed-nav` / `header-mixed-nav` / `full-content` 时 Logo 显示在顶栏左侧（`.brand`），侧栏顶部不再重复 Logo。
2. **双列菜单 `twoColumn`（`sidebar-mixed-nav`）细节**：
   - **轨道 `#rail`（80px）**：顶部 `56px` 固定 Logo 区（M 色块居中）+ 中间 `.rail-scroll`（12 个一级菜单项，每项高 `50px`，按 `group` 绘制细分隔线 `.r-sep`，底部留收起/展开按钮 `.rail-foot`）。`rail` 与 `colA` 底色均跟随风格变量（原型已做到 rail 80px 轨道不显得拥挤，勿再放大一级轨道宽度）。
   - **第二列 `#colA`（220px）**：顶部为当前一级模块标题文本栏 `.mud-side-extra-head`（`.mud-side-extra-title`，不重复放品牌 Logo，窄轨已保留唯一 Logo）+ 可滚动二级列表。窄轨轨道底色用 `--ui-side-deep-bg`、第二列用 `--ui-side-bg`，窄轨 `NormalMenu` 激活项为柔色品牌底 + `--ui-brand-ink` 图标文字（覆盖默认实心 `bg-primary`）。
   - **无子菜单自动收起**：当当前一级模块没有子菜单（如「概览」「AI 对话」「关于」）时，第二列自动隐藏（栅格变为 `80px 0 minmax(0,1fr)`），切换到含子菜单模块时若未被用户手动锁定收起则恢复显示。对应原型 `.no-colA` 与源码 `sidebarExtraVisible = hasChildren` 逻辑。
   - **手动收起第二列**：轨道底部按钮、顶栏 `[data-col-collapse]` 按钮、`col-hero` 内收起按钮三处入口效果一致，状态存于布局状态（`extraCollapsed`），与「折叠整个侧栏」区分开。
3. **水平布局 `horizontal` 顶栏**：首行高 `52px` 放 Logo 与右侧 7 项挂件，第二行高 `48px` 放横向一级菜单 `.tn-item`（高 `36px`、左右 padding `11px`、圆角随风格）。**深色背景下拉底色必须透明继承顶栏底色**（原型踩坑：`.topnav` 写死 `#fff` 导致深色下出现白条，生产严禁给 `.topnav` 写死白底）。
4. **混合垂直 `mixedMenu`**：顶栏横向只放一级菜单；左侧侧栏展示当前激活一级菜单的子菜单树（含返回全量或切换提示）；若当前一级无子菜单，侧栏自动隐藏或显示空态（按产品偏好，默认隐藏 `.no-side`）。
5. **内容全屏 `fullContent`**：隐藏侧栏与标签栏，内容区铺满；右上角或左上保留「展开菜单」按钮，点击恢复到用户上一次非全屏布局。
6. **侧栏折叠态通用规则**：折叠后隐藏文字、右侧箭头、分组标题和子菜单；Logo 居中；菜单图标严格水平居中（原型已验证 4 风格折叠图标中心偏差 `< 3px`）；悬停菜单图标弹出浮层展示子菜单树。

---

## 4. 左侧菜单信息架构与组件规范

### 4.1 菜单信息架构（定稿 12 个一级菜单、5 个分组、120 排序步长）

> ⚠️ **工程约束**：管理端菜单由**后端种子驱动动态路由**（`frontend/AGENTS.md` §4），前端**禁止**把本表硬编码成路由数组。本表用于核对种子菜单的 `title`、`sort`、`icon`、`group` 分组与前端图标映射。
> - 若本表与后端现有种子排序不一致，需修改后端菜单种子（`sort` 步长采用 `10,20,...,120`，分组字段按分组元数据），并同步维护菜单 `I18nKey` 与前端语言包。
> - 菜单 `I18nKey` 与前端语言包双向一致由后端 `MenuI18nSeedArchitectureTests` 守护；调整种子后需跑后端种子测试与 `SeedDiff` 工具核对。

| 分组 (`group`) | 排序 `sort` | 一级 key（原型参考） | 菜单名称 | 建议图标（Iconify） | 子菜单（二级；缩进表示三级） |
| --- | --- | --- | --- | --- | --- |
| 总览 | 10 | `overview` | 概览 | `lucide:layout-dashboard` | （无子菜单，单页直达） |
| 业务协同 | 20 | `ai-chat` | AI 对话 | `lucide:bot` | （无子菜单，单页直达） |
| 业务协同 | 30 | `workflow` | 工作流 | `mdi:workflow-outline` | 流程管理（流程定义、流程分类）；表单中心（表单库、表单数据）；运行监控（流程实例、全部任务、事件等待、监控看板）；平台能力（流程触发器、流程连接器、打印模板、流程表达式、委托代理） |
| 业务协同 | 40 | `document` | 文档中心 | `mdi:file-document-outline` | 文档管理、文档分类、文档标签、回收站、文档授权、分享管理、文档统计、访问日志 |
| AI 治理 | 50 | `ai-kb` | AI 知识库 | `lucide:book-open-text` | 知识库、文档与索引、召回测试 |
| AI 治理 | 60 | `ai-config` | AI 配置 | `lucide:sparkles` | AI 模型、提示词资产、AI 智能体、AI 技能、AI 记忆、工具授权、MCP 服务 |
| AI 治理 | 70 | `ai-ops` | AI 运营 | `lucide:activity` | 用量分析、额度管理、AI 自动任务、运行记录、回归评测 |
| 平台治理 | 80 | `system` | 系统管理 | `eos-icons:system-group` | 用户管理、角色管理、菜单管理、部门管理、岗位管理、字典管理、参数设置、通知公告、日志管理（操作日志、登录日志）、文件与存储（文件列表、存储配置）、客户端管理、单据规则、敏感词规则、业务应用 |
| 平台治理 | 90 | `scheduler` | 调度中心 | `lucide:clock` | 运行概览、调度任务、执行历史、调度实例 |
| 平台治理 | 100 | `monitor` | 系统监控 | `lucide:monitor` | 在线用户、缓存监控、服务监控 |
| 平台治理 | 110 | `tool` | 系统工具 | `ant-design:tool-outlined` | 代码生成、模块数据 |
| 其他 | 120 | `about` | 关于 | `lucide:info` | （无子菜单，单页直达） |

> 图标使用说明：原型一级菜单用 `.mtile` 彩色底盒 + 内置 glyph，二级菜单用单色线性 Iconify 图标（`ico` 字段）。在 `shell`/`ui` 落地时图标渲染走项目现有菜单图标组件（`packages/shell/src/layouts/basic/menu` 与 `packages/ui/src/ui/menu` 现有图标解析机制），色值遵循 §4.3 风格规则。

### 4.2 侧栏基础组件尺寸与状态（跨风格公共部分）

| 部位 | 定稿尺寸与结构 | 默认态 | Hover 态 | Active（选中）态 | 无障碍/交互 |
| --- | --- | --- | --- | --- | --- |
| 侧栏容器 | 宽 `236px`（mixed 224px），纵向 flex；顶部 Logo 区 + `.side-scroll`（`overflow-y:auto`） | 右缘边框视风格而定（见矩阵） | — | — | 侧栏内滚动条细化为 `6px`、半透明 thumb |
| Logo 区 `.side-brand` | 高 `54~56px`，左右 padding `16~18px`；M 块 + 双行文字（`MudAdmin.Net` 14px/600 + 副标题「平台管理端」11px） | 副标题色 `var(--ui-ink-4)` | — | — | Logo 点击回首页（默认首页按 `app.defaultHomePath`） |
| 分组标题 `.side-cap` | 一级菜单之间的分组小标题（总览/业务协同/AI 治理/平台治理/其他） | 字号 `10.5~11px` | — | — | `aria-hidden="true"` 或语义分组 label |
| 一级菜单 `.mi.top` | 高 `40~44px`（按风格），左右 padding `12px`，图标 + 文字（13.5px）+ 右侧 caret 13px；有子菜单时点击切换展开/收起并导航（手风琴默认开） | 文字色 `var(--ui-ink-2)`，图标色见风格 | 背景色随风格 | 见 §4.3 矩阵 | `<button>` 或 `role="menuitem"`，`aria-expanded` 仅在展开子菜单时设置；键盘 Enter/Space 触发，左右方向键展开/折叠（实施建议） |
| 二级分组 `.mi.subg` | 高 `34~36px`，左侧二级图标 `15px`，右侧 caret 13px | 文字 `13px` `font-weight:500` | 同 leaf hover | 子项含激活叶子时可高亮文字色 `var(--ui-brand-ink)`（不加强底） | `aria-expanded` 同步子菜单显隐 |
| 二级叶子 `.mi.leaf` | 高 `32~34px`，图标 `15px` + 文字 `13px` + 右 padding `12px` | 文字 `var(--ui-ink-2)` | 背景 hover 色 | `font-weight:600`、文字 `var(--ui-brand-ink)`、背景 `var(--ui-brand-soft)` 系 | 点击打开对应标签并导航；当前路由匹配时加 `.active` 与 `aria-current="page"` |
| 三级叶子 `.mi.leaf.deep` | 高 `32px`，在二级基础上额外缩进（Chrome `padding-left:48px`，其他风格保持树线缩进对齐） | 图标 `14px` | 同 leaf | 同 leaf | 同上 |

### 4.3 左侧菜单 4 种风格完整规格矩阵（定稿核心！）

下表为最终定稿效果（包含最新修正：Chrome 去掉树线、Plain 去掉方框与网格线改用右蓝条）：

| 部位 | ✅ Chrome（谷歌） | ✅ Plain（朴素） | ✅ Card（卡片） | ✅ Brisk（轻快） |
| --- | --- | --- | --- | --- |
| **侧栏底色与右缘** | `--ui-side-bg: color-mix(in srgb, var(--ui-brand) 4%, var(--ui-surf))` 微品牌色倾向底（避免纯白寡淡且随主题色变化）；双列窄轨 `--ui-side-deep-bg` 深一档 | `--ui-side-bg`（约 `3.5%` 品牌色混合浅底）；右缘 `1px solid var(--ui-line)` | **品牌倾向画布底**：`color-mix(in srgb, var(--ui-brand) 8%, #f6f8fc)` + 右缘 `1px solid var(--ui-line)` | **接近画布、微品牌色倾向**：`color-mix(in srgb, var(--ui-brand) 3.5%, var(--ui-app-bg))`，仅留极淡右缘线 |
| **Logo 区** | 白底无底线；M 块 `38px`、圆角 `12px`、品牌蓝渐变 + 柔光投影 | M 块 `28px`、圆角 `3px`、纯品牌蓝方块无阴影；底部 `1px` 细分隔线 | Logo 区做成一张**置顶独立白底圆角卡片**：`margin: 10px 10px 6px`、白底（深色 `#162238`）、`1px` 描边、`10px` 圆角、轻投影；M 块 `10px` 圆角 | M 块改为**细蓝线描边方框**（透明底、1.5px 品牌色边框、品牌色 M 字，直角）；Logo 区底部用**虚线** `1px dashed var(--ui-line)` 分隔 |
| **分组标题** | 文字前带 `5px` 品牌色半透明小圆点；字距 `0.12em`、灰色小字 | 纯文字浅灰小标题，无背景、无上下边框；上下留白 `15px / 5px` | 标题前带 `3px×12px` 品牌蓝小竖条 + 右侧延伸细横线；字色偏品牌灰蓝 | 极简浅灰小字（`11px`）、宽字距 `0.1em`，无任何装饰 |
| **一级菜单图标（原彩色方块 `.mtile`）** | **去圆盘纯色线性图标**：`20px` 透明图标槽（圆角 `0`、背景透明），内部 `16.5px` 图标默认 `--ui-ink-3`，hover `--ui-ink`，激活 `var(--ui-brand-ink)`（无渐变盘、无白图标、无投影） | **去掉色块与方框**：无底盒、无边框，仅显示 `17px` 单色线性图标（默认 `--ui-ink-3`，hover/激活变 `var(--ui-brand)` 或 `--ui-ink`）；**激活不填色块**，仅图标变品牌蓝 | **浅彩底 + 同色描边小方卡**：`32px`、圆角 `9px`、背景 `color-mix(in srgb, var(--mc) 10%, var(--ui-surf))`、边框 `1px solid color-mix(in srgb, var(--mc) 28%, transparent)`；激活变实心品牌渐变方块白图标 | **纯透明线性图标**：无底盒无背景，`19px` 细线图标（`stroke-width: 1.8`），颜色随文字（默认 `--ui-ink-3`，激活 `--ui-brand`） |
| **一级菜单项尺寸/形状** | 高 `44px`、`border-radius: 999px` 全胶囊、`margin: 0 0 2px`（容器 gap `4px`） | 高 `40px`、直角 `0`、无行底线（`box-shadow: none`） | 高 `46px`、圆角 `10px`、**独立白底卡片**：`background: var(--ui-surf)` + `1px solid var(--ui-line)` + `0 2px 5px rgba(15,23,42,.05)`，菜单间距 `7px` | 高 `38px`、背景透明、圆角仅 `4px`（主要给焦点环用），无卡片感 |
| **一级 Active 样式** | 柔光渐变胶囊底 `linear-gradient(90deg, color-mix(in srgb, var(--ui-brand) 20%, var(--ui-surf)), color-mix(in srgb, var(--ui-brand) 10%, var(--ui-surf)))` + 内描边 `inset 0 0 0 1px color-mix(in srgb, var(--ui-brand) 22%, transparent)`；**无左竖条**（`::before` 隐藏） | **实色浅蓝矩形底 + 右缘 3px 品牌蓝指示条**：`background: color-mix(in srgb, var(--ui-brand) 12%, var(--ui-surf))`（纯色或 `var(--ui-tab-act-bg)`），`box-shadow: inset -3px 0 0 var(--ui-brand)`（注意是**右侧 -3px**，左侧无竖条！），文字 `var(--ui-brand-ink)` 加粗 `600` | 激活卡片升级为**品牌蓝描边发光卡**：边框变为品牌色 `1px`（可加粗至 `1.5px` 视觉），背景 `color-mix(in srgb, var(--ui-brand) 7%, var(--ui-surf))`，阴影带品牌色 `0 6px 14px -8px var(--ui-brand-soft)`，文字加粗 | **左缘贴齐侧栏 3px 细蓝线 + 向右渐隐淡蓝雾**：背景 `linear-gradient(90deg, color-mix(in srgb, var(--ui-brand) 14%, transparent), transparent 78%)`（无封闭色块边界），`box-shadow: inset 3px 0 0 var(--ui-brand)`，文字品牌色加粗 |
| **一级 Hover 样式** | 浅灰底 `color-mix(in srgb, var(--ui-ink) 4%, var(--ui-surf))`，图标与文字变 `--ui-ink`（图标保持透明无底盘） | 极浅灰底 `color-mix(in srgb, var(--ui-ink) 4%, var(--ui-surf))` | 白卡上浮：边框变亮蓝灰 `#B8CBE8`（深色 `#3B5994`）、阴影略加深、`translateY(-1px)` | 仅文字与图标变深（`var(--ui-ink)`）或极淡底 `color-mix(in srgb, var(--ui-ink) 4%, transparent)` |
| **子菜单容器与竖线** | **严禁画左侧竖线**：`.sub-menu::before { display: none !important }`（原型定稿修复点！原因：多个子分组同属一个容器时一条竖线会从顶画到底贯穿全组）；容器 `margin: 3px 0; gap: 4px` | 无左侧竖线、无底色块、无子项底线；子项靠**纯缩进**对齐 | **内嵌容器卡**：展开的子菜单整体包在一张内嵌浅色圆角卡内（`margin: 4px 4px 4px 6px; padding: 4px; border-radius: 10px; background: color-mix(in srgb, var(--ui-surf-2) 85%, transparent); border: 1px solid var(--ui-line)`，无左侧竖线） | 无竖线、无外框，纯靠缩进（`gap: 2px`） |
| **二级/三级缩进与 Active** | 二级 `.mi.leaf/.mi.subg` `padding-left: 30px`、胶囊圆角 `999px`，**二级文字与一级文字左边缘精确对齐**（原型实测一级 label left = 二级 label left = 103px）；三级 `padding-left: 48px`；Active 底 `color-mix(in srgb, var(--ui-brand) 13%, var(--ui-surf))` 胶囊 | 二级 `padding-left` 使文字与一级文字左对齐（约 `38px`，带图标则图标在左文字对齐或统一缩进，**全侧栏保持同一种规则**），Active 同右蓝条 + 浅蓝实底；三级再缩进 `16px` | 二级在容器卡内为白底/浅底圆角小条（圆角 `8px`），Active 为品牌色实底白字（或强品牌浅底蓝字 + 左小圆点，推荐**实心品牌蓝白字胶囊**强化卡片层次） | 二级文字比一级右缩进 `20px`（`padding-left: 40px`），Active 仅有浅品牌文字色 + 极淡右渐隐底，无左侧竖条（避免与一级混淆） |

> ⚠️ **Plain 风格与其他风格的区分要点**（评审时重点核对）：
> - Plain 有**独立的浅品牌色倾向侧栏底色 + 右侧 1px 实线边框**；Brisk 侧栏底色贴近主工作区画布。
> - Plain 激活是**封闭矩形实色浅蓝底 + 右缘 3px 蓝条**；Brisk 激活是**左缘 3px 细线 + 向右渐隐的雾状渐变**。
> - 侧边栏 `side-mini`（72px 折叠）状态下：4 种风格都隐藏 `box-shadow` 指示条与背景大块装饰（Plain 折叠态 `box-shadow: none`），图标严格居中；Plain 折叠态可仅保留图标变蓝表示激活。

### 4.4 顶部横向菜单 `.topnav`（用于 horizontal / mixed-nav / header-mixed-nav）

| 属性 | 规格 |
| --- | --- |
| 菜单项 `.tn-item` | 高 `36px`，padding `0 12px`，`gap: 6px`，字号 `12.5~13px`，圆角 `var(--ui-r-btn)` |
| 一级图标 | 宽 `18px`；Chrome/Card 可带浅底小块（`22px`），Plain/Brisk 仅单色线性图标（跟随侧栏规则） |
| Active | 背景 `var(--ui-tab-act-bg)`（不透明实色），文字 `var(--ui-brand-ink)`，字重 `600`；Plain 可在底部加 `2px` 蓝条；Brisk 底部 `2px` 品牌线、背景透明 |
| 顶部下拉浮层 `.tn-drop` | 宽 `200px` 起（内容自适应），padding `6px`，圆角 `var(--ui-r-pop)`，边框 `1px solid var(--ui-pop-bd)`，阴影 `var(--ui-shadow-pop)`；子项高 `33px` |
| 深色适配 | `.topnav` 背景必须为 `transparent`（继承顶栏背景），严禁写死 `#fff`；caret 颜色在深色下使用 `--ui-ink-3` |

---

## 5. 顶栏与多标签栏规范

### 5.1 顶栏规格（高 56px）

**布局分区**：左侧（侧栏折叠按钮 + 面包屑 `.breadcrumb`；`sidebar-nav` 时 Logo 在侧栏）｜右侧 7 项挂件（顺序严格固定，从左到右）：

| 序号 | 功能 | DOM/触发方式 | 尺寸与外观 | 行为与快捷键 | 浮层规格 |
| --- | --- | --- | --- | --- | --- |
| 1 | **全局搜索** | `.hd-search` 胶囊框：`放大镜图标 + 文案「搜索」+ kbd 键帽「Ctrl K」`（Mac 显示 `⌘ K`，项目已有 `data-platform` 属性区分平台） | 高 `32px`，最小宽 `150px`（窄屏/混合布局可缩为图标按钮），灰底胶囊（Chrome）或描边输入框（Plain/Card） | 点击或全局快捷键 `Ctrl+K` / `Cmd+K`（`preventDefault`）打开命令面板 | 居中顶部命令面板（距顶约 `88px`，宽 `480px`，圆角 `var(--ui-r-dlg)`）：顶部输入框 + 结果分组列表（菜单/页面/最近访问）+ 底部按键提示条；`↑`/`↓` 移动选中、`Enter` 跳转并关闭、`Esc` 关闭；无结果时显示空态 |
| 2 | **偏好设置** | 齿轮图标按钮 `[data-hd-prefs]` | `32px × 32px` 图标按钮 | 点击打开右侧偏好设置抽屉 | 右侧抽屉宽 `300px`（从右侧滑入，`--mud-z-sheet` 层），内容见 §10 |
| 3 | **深浅色切换** | 月亮 / 太阳图标按钮 `#themeBtn` | `32px × 32px`；深色显示太阳，浅色显示月亮，`aria-label` 动态文案 | 点击在浅色/深色间切换（若当前为 `auto` 则按当前系统主题取反并设为显式 light/dark） | 无弹层，即时生效；切换时 `<html>` 增删 `dark` 类与 antdv ConfigProvider 算法同步 |
| 4 | **语言切换** | 语言图标按钮，带下拉小箭头或纯图标 + 当前语言提示 | `32px × 32px` | 下拉两项：`简体中文 (zh-CN)`、`English (en-US)`，当前语言打勾；切换后同步 dayjs/locale 与 antdv locale | 下拉菜单宽 `148px` |
| 5 | **全屏** | 全屏/退出全屏图标按钮 | `32px × 32px` | 优先调用 Fullscreen API（`document.documentElement.requestFullscreen()` / `exitFullscreen()`），监听 `fullscreenchange` 同步图标；非安全上下文/沙箱拒绝时降级为隐藏外壳的「窗口内最大化」模拟态 | 无弹层 |
| 6 | **消息通知** | 铃铛图标 + 右上角未读角标（数字 > 99 显示 `99+`；0 时隐藏角标） | `32px × 32px`，角标红底白字 `10px` 字号，最小宽 `16px`、高 `16px`、圆角 `999px` | 点击弹出通知面板；面板顶部 3 个 Tab：**消息 / 通知 / 工作**（带各自未读数），右上「全部已读」按钮点击清空当前 Tab 未读数并更新角标 | 下拉浮层宽 `340px`、最大高 `440px`，圆角 `var(--ui-r-pop)`，头部标题栏 + Tab 栏 + 滚动列表 + 底部「查看全部」链接 |
| 7 | **用户菜单** | 圆形头像（`32px`，品牌蓝渐变底白字或头像图）+ 右下角**在线绿点**（`8px` 圆，`2px` 白色描边，右下角定位） | 头像按钮宽自适应（可仅头像，或头像+姓名在宽屏显示） | 下拉菜单头部卡片：大号头像 + 姓名 + 角色绿标（如 `admin`）+ 邮箱；菜单项：个人中心、Gitee/代码仓库（外链新窗口）、偏好设置（点击打开右侧偏好抽屉）、分隔线、锁定屏幕（快捷键 `Alt+L`）、退出登录（红色文字，快捷键 `Alt+Q`） | 下拉浮层宽 `232px`；**锁定屏幕**：全屏遮罩锁定层（覆盖一切，`z-index` 最高），输入当前账号密码解锁，未解锁禁止操作背后界面；`Alt+Q` 触发退出确认或直接走项目退出登录流程 |

**顶栏 7 项的 4 风格差异：**

| 风格 | `.hd-icon-btn` 图标按钮 | `.hd-search` 搜索框 | 面包屑 |
| --- | --- | --- | --- |
| Chrome | `32×32`、`border-radius: 50%` 圆形、无边框，hover 浅品牌底 | `border-radius: 999px` 胶囊、无边框或极浅底 `--ui-surf-2`，聚焦白底 + focus ring | 当前页文字品牌色加粗，分隔符浅灰 |
| Plain | `32×32`、`border-radius: 0` 直角、**带 `1px` 实线边框**、按钮间距紧凑（可 `margin-left: -1px` 拼接或 `4px` 间隔） | 直角 `0`、1px 高对比边框、白底 | 斜杠分隔 `/`，色重分明 |
| Card | `32×32`、圆角 `8px` 白底卡片、带 `1px` 边框 + 微投影 `0 1px 3px rgba(15,23,42,.06)` | 白底圆角 `8px` 输入框带边框 | 常规灰色面包屑 |
| Brisk | `32×32`、无背景无边框纯图标（hover 淡色圆角 `4px` 底） | 透明背景，仅底部 `1px` 细线，聚焦底边变品牌蓝 | 极简细灰分隔线 |

---

### 5.2 多标签栏（TabBar）规范

#### 5.2.1 结构尺寸与工具区

- **容器**：高固定 **`38px`**（对应 `tabbar.height: 38`），横向 flex，左侧 `#tabs`（`flex:1`、可横向滚动、隐藏滚动条）+ 右侧固定工具区 `.tab-tools`（不随标签滚动，左缘 1px 分隔线或留白分隔）。
- **工具区按钮（从左到右）**：
  1. **刷新当前页**：图标按钮（对应现有 `tool-refresh.vue`），点击触发当前路由视图刷新（保持滚动与缓存策略按项目 `refresh` 机制）。
  2. **风格快捷切换按钮**（原型 `#tabStyleQuickBtn`）：显示 `网格小图标 + 当前风格名（谷歌/朴素/卡片/轻快）+ 下拉箭头`；点击弹出下拉面板（宽 `272px` 左右），内含 4 个选项（每项左侧 78px 宽全界面缩略图 + 右侧名称/描述 + 选中勾）。切换即修改 `theme.uiStyle`。**（业务价值：方便用户在任意页面一键换肤，不必打开偏好抽屉。）**
  3. **更多按钮**：图标按钮（`tool-more.vue`），菜单项：重新加载、关闭当前标签、关闭左侧标签、关闭右侧标签、关闭其他标签、关闭全部标签；后四项按当前标签位置动态 `disabled`（无可关对象时禁用）。
  4. **最大化按钮**：图标按钮（`tool-screen.vue`），受 `tabbar.showMaximize` 控制显隐。

#### 5.2.2 4 种标签原生视觉规格

| 属性 | Chrome（谷歌） | Plain（朴素） | Card（卡片） | Brisk（轻快） |
| --- | --- | --- | --- | --- |
| 复用组件 | `packages/ui/src/ui/tabs/components/tabs-chrome/tabs.vue` | `tabs.vue` `typeClasses.plain` | `tabs.vue` `typeClasses.card` | `tabs.vue` `typeClasses.brisk` |
| 标签高度与对齐 | `height: 100%`（38px 通高），顶角圆弧 `5~6px` 向外底部曲线 `--gap: 7px`（相邻标签重叠 `-7px` margin 形成 Chrome 连体弧） | `height: 100%`（38px 通高），**直角 `0`**，相邻标签左右 `1px` 分隔线（首尾外边界完整） | 高 `30px`、垂直居中（上下各留 `4px`），圆角 `7px`，**独立小卡片**：白底（`var(--ui-surf)`）+ `1px solid var(--ui-line)`，标签间距 `6px`（margin-left，**不用负 margin 重叠**） | `height: 100%`（38px 通高），背景透明，标签间用极淡竖分隔线或纯留白（推荐留白 `4px`，仅保留底部指示线语言） |
| 标签内边距 | `0 15px 0 16px` | `0 15px` | `0 11px` | `0 14px` |
| 背景 | 未激活透明；**激活 `background: var(--ui-tab-act-bg)`（不透明实色，SVG 同步填充此色）** | 未激活透明/浅底；**激活 `var(--ui-tab-act-bg)` 实色底** | 激活底 `var(--ui-tab-act-bg)` + 边框 `color-mix(in srgb, var(--ui-brand) 42%, var(--ui-line))` + 品牌色文字 | 激活背景透明或极淡底，**底部 `2px` 品牌蓝指示线**（激活 scaleX(1)，hover 可 scaleX(1) 淡色） |
| 文字与图标 | 字号 `12.5px`；激活文字 `var(--ui-brand-ink)`、字重 `500/600`；左侧图标 `13px`（`tabbar.showIcon` 开启时） | 同左 | 同左 | 同左 |
| 固定标签（Pinned） | 不显示关闭 ×，改显示**小图钉图标**（点击图钉可取消固定）；标签宽度略收紧（文字保留） | 同左 | 同左 | 同左 |
| 关闭按钮 `.x` | 非固定标签保留 16px 占位、默认 `opacity: 0` 隐藏；激活或悬停标签时显示（`0.62`），hover × 时 `1` | 同左 | 同左（激活时 `0.85`） | 同左 |
| 标签栏背景 | `var(--ui-surf)`，底部 `1px` 边框（card 风格在深色下用画布深底色 `var(--ui-app-bg)` 以衬托标签卡片） | `var(--ui-surf)`，底部 `1px` 边框 | 浅色 `var(--ui-surf-2)` 或白底、深色 `var(--ui-app-bg)` | `var(--ui-app-bg)`（融入画布），底部 `1px solid var(--ui-line)` |

#### 5.2.3 标签交互规则（行为契约，必须写单测覆盖）

1. **右键上下文菜单**（`contextmenu` 事件阻止浏览器默认菜单）：
   - 菜单项顺序：**重新加载**（仅当前路由激活标签可用，或任意标签触发对应刷新）→ 分隔线 → **固定标签 / 取消固定**（按当前状态切换文案）→ **最大化内容区** → 分隔线 → **关闭当前**（`pinned` 时禁用）→ **关闭左侧**（左侧无可关闭非固定标签时禁用）→ **关闭右侧**（右侧无可关闭非固定标签时禁用）→ **关闭其他**（除自身外无非固定标签时禁用）→ **关闭全部**（全部已固定或无可关时禁用）。
   - **批量关闭保留规则**：「关闭其他 / 关闭左侧 / 关闭右侧 / 关闭全部」**只关闭非固定（未 pinned）标签**，固定标签始终保留。
   - 菜单点击页面空白处、滚动标签栏、按 `Esc` 关闭；菜单定位需防右/下边界溢出屏幕（超出则左翻/上翻）。
2. **中键关闭**：鼠标中键（`auxclick` 且 `button === 1`）点击标签关闭非固定标签；是否启用受 `tabbar.middleClickToClose` 控制（**定稿建议默认改为 `true`**；固定标签中键点击不关闭，可提示或忽略）。
3. **最少保留 1 个标签**：任何关闭路径（单个 ×、中键、右键、批量）执行后，若结果标签数为 `0`，**自动补回或保留默认首页标签（「概览」）并激活它**；若批量关闭后无激活标签，激活剩余的第一个（优先固定标签或第一个标签）。
4. **关闭当前激活标签后的落点**：优先激活**右侧紧邻标签**，若右侧无则激活左侧紧邻标签。
5. **拖拽排序与滚轮**：`tabbar.draggable: true` 支持横向拖拽排序（固定标签不可拖到非固定区域之后/规则：固定标签始终排在非固定标签前面，拖拽落点限制在同组内——实施要求）；`tabbar.wheelable: true` 支持鼠标滚轮纵向滚动横向标签列表；溢出时提供左右滚动箭头（标签过多时显示）。
6. **标签持久化与缓存**：`tabbar.persist: true` 持久化标签列表与激活路径到会话/本地存储（沿用项目 `tabbar` 持久化机制），`tabbar.keepAlive: true` 控制页面组件缓存，固定标签在「关闭全部」后保留。
7. **最大化内容区**：
   - 点击工具区最大化按钮或右键「最大化内容区」→ 进入最大化：隐藏顶栏、侧栏/轨道、**标签栏本身**（原型定稿行为：隐藏外壳所有 chrome 只留工作区，避免多标签误切换；还原条浮动显示）。
   - 屏幕**右上角**显示浮动还原条（`#tabMaxRestore`）：半透明白底/毛玻璃胶囊（深色半透明深蓝），文案「还原窗口 `Esc`」，平时透明度 `0.85`、hover 变 `1`。
   - 按 `Esc` 或点击还原条退出最大化，恢复之前布局状态（不改变用户原侧栏折叠状态）。
8. **状态切换性能约束**：切换 `theme.uiStyle` 只改变 `<html data-ui-style>`，标签组件**不得使用 `:key="uiStyle"` 强制重挂载**，避免 KeepAlive 页面失活或闪烁。

---

## 6. 基础表单与按钮控件规格（跨组件统一原子层）

所有页面与弹窗（包括 antdv-next 桥接层）的基础控件统一遵循以下尺寸与 4 风格规则。

### 6.1 尺寸统一基线（防止一行控件高低不齐）

| 控件 | 定稿默认高度 | 紧凑工具栏高度 | 字号 | 内边距 |
| --- | --- | --- | --- | --- |
| 按钮 `.btn` / `.ant-btn` | `32px` | `30px`（列表工具栏 `.cb-bar` 等紧凑区域可统一 `30px`，但**同一工具栏内所有按钮必须同高**） | `12.5px`（紧凑 `12px`） | 默认 `0 12px`，紧凑 `0 10px`；图标与文字间距 `6px` |
| 文本输入框 / InputNumber / 选择器 Select / DatePicker | `32px`（原型中 `flt-box` 33px、Card 35px 属微调，**生产统一 32px**，边框包含在 32px 内即 `box-sizing: border-box`） | `30px` | `12.5px` | 左右 `10px` |
| 搜索面板下拉/输入占位宽度 | 定宽 `218px`（Chrome `218px`、Brisk `210px`；窄屏自适应栅格列宽） | — | — | — |
| 开关 Switch | 轨道 `36px × 20px`（圆头），滑块直径 `16px` | — | — | 开启底色 `var(--ui-brand)`，关闭底色 `#CBD5E1`（深色 `#475569`）；Plain 风格滑块改为**方形圆角 `1px`** |
| 分页页码 `.pg` | 最小宽 `28px` × 高 `28px`（padding `0 6px`，字号 `12.5px`） | — | — | 圆角 `var(--ui-r-btn)` |

### 6.2 按钮变体与状态

| 变体 | 默认样式 | Hover | Active/Focus | Disabled |
| --- | --- | --- | --- | --- |
| 主按钮 Primary（`.btn.primary`） | 背景 `linear-gradient(180deg, color-mix(in srgb, var(--ui-brand) 92%, #fff), var(--ui-brand))`（Plain 纯平色 `var(--ui-brand)` 无渐变）、文字 `#FFF`、边框透明或 `var(--ui-brand)`、阴影 `var(--ui-shadow-btn)` | 亮度略升 / 背景 `color-mix(in srgb, var(--ui-brand) 88%, #000)` | `:focus-visible` 外发光 `var(--ui-focus-ring)`；`:active` 可 `transform: translateY(0.5px)`（Brisk/Plain 不加位移） | `opacity: .5`、`cursor: not-allowed`、去阴影 |
| 次按钮 Default（`.btn`） | 背景 `var(--ui-surf)`、边框 `1px solid var(--ui-line)`、文字 `var(--ui-ink-2)` | 边框与文字变品牌色（`--ui-brand`），背景 `color-mix(in srgb, var(--ui-brand) 4%, var(--ui-surf))` | 外发光 `var(--ui-focus-ring)` | 灰字灰底、`cursor: not-allowed` |
| 危险次按钮 Danger Outline（删除/批量删除） | 背景 `var(--ui-danger-soft)`（或白底）、边框 `#FECACA`（深色 `rgba(248,113,113,.3)`）、文字 `var(--ui-danger-text)` | 背景加深至 `rgba(239,68,68,.1)` | focus ring 改危险色 20% alpha | `opacity: .45` |
| 链接/行内操作按钮 | 纯文字无底无边框，高 `22px`、字号 `12.5px`、颜色 `var(--ui-brand)`（删除操作为 `var(--ui-danger-text)`） | 文字色加深（`--ui-brand-ink`） | 键盘聚焦下划线或 focus outline | 透明度 `0.45` |

### 6.3 输入框 / 选择器 / Segmented 的 4 风格差异

| 属性 | Chrome | Plain | Card | Brisk |
| --- | --- | --- | --- | --- |
| 背景 | 默认浅灰填充 `var(--ui-surf-2)`（无边框感）；**focus 时变白底 `var(--ui-surf)` + 品牌边框** | 白底 `var(--ui-surf)` + 高对比边框 `1px solid var(--ui-in-bd)` | 白底 `var(--ui-surf)` + `1px solid var(--ui-line)` + 内阴影 `inset 0 1px 2px rgba(15,23,42,.04)` | **全透明背景、无左右上边框**，仅底部 `1px solid #C3CFDF`（深色 `var(--ui-in-bd)`） |
| 圆角 | `var(--ui-r-input)`（搜索面板内可用 `999px`） | `0px` | `9px` | `0px` |
| Focus | 边框变 `var(--ui-brand)` + `box-shadow: var(--ui-focus-ring)` | 边框变 `var(--ui-brand)`（**不加外发光柔晕**或极淡） | 边框变 `var(--ui-brand)` + `box-shadow: var(--ui-focus-ring)` | 底部边框变为 **`2px` 品牌蓝**，无外发光 |
| Hover（未聚焦） | 背景略深或边框微显 | 边框加深 | 边框加深 | 底线颜色加深 |
| Segmented 切换器（如「卡片 / 列表」） | 胶囊轨道底 `--ui-surf-2`，激活项白底胶囊 + 阴影 | 直角拼接边框分段按钮，激活项蓝底白字 | 圆角分段轨道，激活项独立浮起卡片白底 | 去轨道背景，纯文字 + 底部 `2px` 品牌指示线 |
| 校验失败 | 边框 `var(--ui-danger)`，下方 `12px` 错误提示文字 `var(--ui-danger-text)`，必填星号红色 `*` 位于 label 前或后（全系统一 label 前红色 `*`） | 同左 | 同左 | 底线变红，错误提示在底线下方 |

---

## 7. 列表页与搜索面板规范（ListPage Pattern）

### 7.1 列表页骨架结构（定稿：取消独立大页头，标题并入列表卡）

> **定稿背景**：评估确认列表页顶部放独立「大页头横幅」（标题+副标题+面包屑大卡）会额外吃掉主工作区约 `68px` 首屏高度，导致表格首屏可见行数减少。因此定稿将标题并入列表卡片头部。

```
.mud-list-page (纵向 flex column，height: 100%，gap: 12px)
├── .filter-card (筛选面板卡片 —— Plain 风格与下方列表卡 -1px 无缝拼接)
│   └── 表单栅格（4~5 列自适应）：筛选项（label 左/上对齐）…… + 右侧操作区[查询(primary) / 重置 / 收起^]
└── .list-card.card (表格卡片：flex: 1 1 auto，display: flex，flex-direction: column，min-height: 0)
    ├── .list-head (合并后的精简页头：左区 .page-ic(28px 图标) + 标题 b(15px) + .cnt-pill 数量胶囊 + .lt-desc 短描述 | 右区操作按钮组)
    ├── .toolbar-extra / .flt-tags（可选：已选条件回显 / 批量操作条，仅在有勾选或筛选时显示）
    ├── .table-wrap (flex: 1 1 auto，overflow: auto)
    │   └── table.grid / .ant-table（表头吸顶，数据行）
    └── .pager-bar (flex: none，吸卡片底部，边框上沿 1px，右侧分页器 + 左侧「共 N 条记录」)
```

> 说明：概览页、关于页、AI 运营分析页等非标准 CRUD 列表页仍可保留独立页头或 KPI 卡片；**标准增删改查列表页一律采用合并页头**。

### 7.2 列表头部 `.list-head` 与筛选面板规格

**合并列表头 `.list-head`**：
- 内边距 `12px 16px`，下边框 `1px solid var(--ui-line-soft)`（Plain 可保留实线），高度约 `54px`。
- 左侧：`.page-ic`（`28px × 28px` 圆角 `8px` 浅品牌底 + 品牌色图标 `16px`）+ 页面标题（15px/600，**标题文字去掉「列表」后缀**，如「AI 智能体」而非「AI 智能体列表」）+ `.cnt-pill` 数量胶囊（`11.5px`、背景 `#F2F6FC` 或 `--ui-surf-2`、padding `2px 9px`、圆角随 `--ui-r-tag`、等宽数字 `font-variant-numeric: tabular-nums`）+ `.lt-desc` 短业务描述（12px 灰字，与标题间距 10px；**屏幕宽度 < 1280px 时隐藏 `.lt-desc`** 防挤压右侧按钮）。
- 右侧 `.list-tools`（flex，`gap: 8px`，允许 `flex-wrap: wrap`）：
  - 标准列表：视图切换（若支持双视图）/ **新增**（主按钮，图标 `+`）/ **抽屉样板**（演示期入口，正式上线替换为「高级筛选」或业务批量动作；实施时保留为 Drawer 快捷入口示例）/ 导出 / 列设置（齿轮/列图标）/ 刷新 / 全屏。
  - 纯查看审计类页面（如 `preset.noAdd = true` 的「访问日志」）：**不显示「新增」按钮**，显示导出、刷新、列设置。

**筛选面板 `.filter-card`**：
- 内边距 `14px 16px`；采用 CSS Grid：`grid-template-columns: repeat(auto-fill, minmax(260px, 1fr))`（或固定 `repeat(4, minmax(0, 1fr))` 随断点降为 3/2 列），列间距 `14px`、行间距 `12px`。
- 单个筛选项为 label + 控件横向排列（label 宽 `60~72px`，文字 `12.5px` 右对齐或左对齐，全站统一）+ 输入框 `flex: 1`。
- 右侧操作格 `[查询 primary] [重置 default] [收起/展开 caret]` 右对齐不换行；收起状态默认展示首行前 `3` 个筛选项（保证查询按钮落在第 1 行右侧），点击「展开」展示全部条件。
- 键盘在输入框内按 `Enter` 触发查询；「重置」清空所有条件并自动触发一次查询回到第 1 页。

### 7.3 表格与分页规格

| 部位 | 定稿规格 |
| --- | --- |
| 表格列与操作列 | 首列复选框宽 `40px` 居中，第二列序号宽 `56px`；文本列 `white-space: nowrap` + 超长省略（名称列最大宽 `260px`）；**右侧操作列宽度收缩自适应内容（`width: 1%; white-space: nowrap` 或 antdv `fixed: 'right'` 配紧凑宽度）**，按钮间 `gap: 10px`，顺序固定为「详情 · 编辑 · 删除」（或详情/编辑 + 更多下拉） |
| 表头 `thead th` | 背景 `var(--ui-th-bg)`，文字 `12.5px`、`font-weight: 600`、色 `var(--ui-ink-2)`，padding `10px 14px`，底边框 `1px solid var(--ui-line)`；支持排序列显示上下箭头（激活列品牌色） |
| 数据行 `tbody td` | 高度约 `47px`（padding `10px 14px`），字号 `13px`，文字 `var(--ui-ink-2)`（名称列主文字色 `var(--ui-ink)` 字重 `500`），下边框 `1px solid var(--ui-line-soft)` |
| 行交互 | Hover 背景 `var(--ui-row-hover)`；勾选选中背景 `var(--ui-row-sel)`（优先级高于 hover）；双击行可打开详情抽屉或编辑（可选交互，默认单击行不弹窗防误触） |
| 分页吸底 `.pager-bar` | 内边距 `10px 16px`，上边框 `1px solid var(--ui-line-soft)`，背景 `var(--ui-surf)`；左侧 `共 N 条记录`（12px 灰字，数字等宽加粗），右侧：`条/页` 选择器（表格默认 10 或 20 条/页，卡片视图默认每页 6 或 8 条——见 §8）+ 上一页/页码/下一页 `.pg` + `跳至 [ ] 页`（可选） |
| 空态与加载 | 空态居中插图/图标 + 文案（无数据 vs 筛选无结果区分文案，后者附「清空筛选条件」按钮）；加载中使用骨架屏或表格 `loading` 遮罩，**禁止 `if (!ready) return;` 式静默假加载** |

### 7.4 列表页（筛选 + 表格 + 分页 + 按钮）4 风格差异矩阵

| 部位 | Chrome | Plain | Card | Brisk |
| --- | --- | --- | --- | --- |
| 筛选面板 `.filter-card` | `border-radius: 16px`、白底、细边框、无重阴影、无拼接 | **0 圆角、底部边框与列表卡重叠 `-1px`**（`.filter-card { margin-bottom: -1px; border-radius: 0 }` 与 `.list-card` 拼成一整块无缝面板）、实线边框 | `border-radius: 14px`、悬浮白卡（带边框 + 浅阴影 `0 6px 18px -14px rgba(15,23,42,.16)`）、与下方表格卡间距 `12px` | **去卡片框**：背景 `transparent`（或仅 `var(--ui-app-bg)`）、无边框无外圆角，仅底部一条 `1px solid var(--ui-line)` 细线分隔工作区 |
| 列表卡 `.list-card` | `16px` 圆角、白底（深色 `#121C30`）、圆角与边框一体 | `0` 圆角、顶部圆角 0（与筛选卡拼接）、无阴影 | `14px` 大圆角、悬浮投影 `0 10px 26px -16px rgba(15,23,42,.18)` | **去外框**：无边框、无圆角、无阴影、背景透明（仅表格内容浮在画布上） |
| 表头与行分隔 | 表头浅品牌调底（`color-mix(in srgb, var(--ui-brand) 6%, var(--ui-surf))`）+ 底部细线，行间仅横线 | 表头灰底 `--ui-th-bg`，**显示纵向表格网格线**（`td`/`th` 增加右侧 `1px solid var(--ui-line)` 或 antdv Table `bordered` 效果），行间实线 | 表头浅灰圆角内嵌感（表头底色 `--ui-th-bg`），行间淡线，卡片外圆角裁切表格四角（`overflow: hidden` 或 table 容器圆角） | **表头去底色**，仅底部 `1px` 稍深实线；行间极淡细线或无横线（靠行距分隔），无竖线 |
| 分页器 `.pg` | **胶囊圆角** `999px`、无边框、激活页码品牌浅底蓝字（或实心蓝白字胶囊） | **直角拼接**：相邻页码 `margin-left: -1px`、1px 边框、0 圆角，激活页码蓝底白字（边框同色压住邻边） | **微浮雕独立小按钮**：圆角 `7px`、`margin-left: 3px`、1px 浅边框 + `0 1px 2px` 微阴影，激活页码蓝框品牌浅底 | **底部指示线**：无边框无底色，激活页码品牌蓝加粗 + 下方 `2px` 品牌指示线（与轻快标签语言呼应） |
| 列表头按钮与标签 | 胶囊按钮（次按钮灰底无边框）、胶囊数量标签 | 0 圆角、实线边框、数量标签方形 `2px` | 圆角 `9px` 白底微阴影按钮 | 次按钮透明底带底线或细边，数量标签细线框 |

---

## 8. 双视图与业务卡片规范（EntityCard / CardViewPanel）

### 8.1 双视图通用规则

复用现有组件：`view-mode-switch.vue`、`entity-card.vue`、`card-view-panel.vue`、`use-dual-view-list.ts`。

| 规则项 | 定稿要求 |
| --- | --- |
| 视图模式状态 | `viewMode: 'card' \| 'table'`；支持双视图的列表**默认 `'table'`**；**AI 模型页默认 `'card'`**（模型卡片是核心消费形态） |
| 视图记忆 | 按页面路由键持久化用户选择（如 `localStorage` 键 `mud:view-mode:{routePath}`，或写入页面级偏好），下次进入恢复用户上次视图 |
| 跨视图共享状态 | 切换卡片/表格视图时：**筛选条件、关键字、排序字段、已选行 `selectedRowKeys`（或按 id 集合）保持不变**；分页 `size` 切换为视图默认值（卡片 `6` 条/页，表格 `8~10` 条/页），并将页码重置为 `1`（避免原页码超出新分页范围出现空白页） |
| 卡片工具条 `.cb-bar` | 位于卡片栅格**外层上方**（灰底画布上裸排工具栏，不再套一层厚卡片框）：左区 `卡片/列表 Segmented` + `新增(primary)` + 业务专属按钮（模型页有「用量分析」跳转 `/ai/ops/usage` 对应路由）+ 批量操作（`删除` danger-outline + 已选数徽标「已选 N 项」+「全选本页」复选框）｜右区 `3 列 / 4 列切换`（图标按钮组，仅卡片模式显示）+ 导出 / 刷新 / 全屏 |
| 栅格卡片外层容器 `.card-board` | 背景使用工作区画布色 `var(--ui-app-bg)`（让每张卡片浮在画布上），卡片间 `gap: 14px`；3 列 `grid-template-columns: repeat(3, minmax(0, 1fr))`，4 列 `repeat(4, minmax(0, 1fr))`；窗口宽度 `< 1280px` 时 4 列自动降 3 列，`< 1024px` 时降 2 列 |

### 8.2 通用业务卡片（`EntityCard`）结构与等高约束

> **定稿修复的原型瑕疵**：早期样板卡片 meta 信息行数不等导致底部操作按钮上下错位。定稿强制 **4 行 meta 槽位 + flex 撑满等高**。

```
.entity-card (display: flex; flex-direction: column; height: 100% 或 min-height: 216px)
├── .ec-head: 左侧供应商/业务图标盒(40px 圆角 10px) + 标题(.ec-title 单行省略) + 副标题/code 行 | 右侧状态开关或复选框
├── .ec-meta: 固定 4 行（display: grid; gap: 7px; margin: 12px 0; flex: 1 0 auto）
│   ├── 每行 .ec-meta-row: label(固定宽 68px 灰字) + value(右对齐或左对齐省略，等宽数字 font-variant-numeric: tabular-nums)
│   └── 字段不足的卡片必须补齐空占位行（或 min-height 固定 4 行高度），禁止 2~3 行混排导致按钮错位
└── .ec-acts: margin-top: auto（兜底吸底）; display: flex; gap: 6px; padding-top: 10px; border-top: 1px solid var(--ui-line-soft)
```

- **等高验收**：同一行（同一网格轨道）内所有 `.ec-acts` 底边 y 坐标差值必须为 `0px`。
- **底部按钮**：高对比文字按钮（默认「详情」品牌蓝、「编辑」深灰蓝/品牌色、「删除」红字），禁止使用过浅灰色导致看不清；按钮间距均匀，右对齐或两端分布全站统一。
- **通用列表切到卡片模式**：从表格列配置中抽取 4 个关键非名称字段作为 meta 展示，**字段去重**（名称字段已作为卡片标题，不在 meta 重复出现）。
- **通用卡片 4 风格**：
  - Chrome：圆角 `16px`、无重边框、柔光阴影、头部状态胶囊；
  - Plain：`0` 圆角、1px 实线边框、meta 之间细分隔线；
  - Card：圆角 `14px`、1px 边框 + 悬浮投影（hover 上浮 `-2px`）、左上角可选中复选框外置悬浮；
  - Brisk：**去光晕去重框**，细线边框（`1px solid var(--ui-line)`，无阴影）、头部底边细线。

### 8.3 AI 模型卡片专属样板（AI 模型页默认卡片）

| 设计点 | 定稿规格 |
| --- | --- |
| 种子演示（原型） | 12 条模型（如 Ling-3.2-flash 默认、bge-m3、bge-reranker-v2-m3 等）；生产数据来自后端接口契约（`@mud/contracts`），严禁写死假数据进生产组件 |
| 卡片光晕类型色（`type`） | 按模型类型赋予主题变量 `--mc`：**Chat → 蓝（`#3B82F6` 系）**、**Embedding → 紫（`#8B5CF6` 系）**、**Rerank → 琥珀（`#F59E0B` 系）**。卡片左上/顶部淡色光晕 `radial-gradient` 或边框微染色 + 左上角/头部类型胶囊（Chat 蓝胶囊 / Embedding 紫胶囊 / Rerank 琥珀胶囊），在 **Brisk 与 Plain 风格下去掉外发光光晕**只保留类型色胶囊文字 |
| 默认标签 `.def-tag` | 默认模型在标题右侧显示品牌色/琥珀色「默认」小徽标 + 图钉图标 |
| 卡片头部右侧 | 模型启停开关 `.msw`（Switch 小尺寸），**默认模型开关禁用**（`disabled` + `title` 提示「默认模型不可直接停用，请先切换默认模型」） |
| 4 行 meta 内容 | ① 模型标识/调用名（等宽 code 字体）② 接入方式/Provider 名称 ③ API Key（掩码 `sk-****...****` + 复制小图标）④ 额度/上下文或最近测试状态 |
| 底部 4 操作 `.ec-acts` | `编辑`（打开编辑 Dialog 或 Drawer）｜`设为默认`（带图钉图标，已是默认时 `disabled`）｜`测试`（带闪电图标，点击后按钮进入 `loading` 约 850ms 模拟/真实接口请求，完成 Toast 返回延迟或成功率）｜`删除`（红字，默认模型时 `disabled`） |

### 8.4 模型与通用列表业务保护规则（交互契约）

1. **默认模型保护**：
   - 默认模型不可停用（开关 disabled）；
   - 默认模型不可单独删除（删除按钮 disabled，直接调用删除函数时也做二次校验拦截并 Toast「默认模型不可删除，请先切换默认模型」）；
   - **批量删除保护**：勾选集中只要包含默认模型，点击批量删除时**整批拦截**（一个都不删），弹出警示提示「选中的模型包含「默认模型」，默认模型不可删除，请先取消勾选」。（不允许跳过默认模型静默删其他项，避免用户误删数量不符预期。）
2. **设为默认**：点击非默认模型的「设为默认」→ 原默认模型自动取消默认 → 目标模型设为默认 → 列表/卡片局部或整体刷新，Toast「已将 X 设为默认模型」。
3. **删除确认**：点击「删除」弹出**小型二次确认 Dialog**（见 §9），确认后才真实从列表移除（并清理选中集中已删除 id）；删除后若当前页已无数据且非第 1 页，自动回退到上一页（或第 1 页）重新拉取。
4. **新增回写**：在 Dialog 或 Drawer 中保存新增 → 关闭浮层、自动清空冲突筛选条件并将页码跳回第 `1` 页、新记录插入列表**首行**（AI 模型卡片视图首格同步可见）、数据总量计数 `+1`。
5. **跨视图选中共享**：勾选卡片与勾选表格行共用同一 id 集合，切回另一视图时选中态准确还原，工具栏「已选 N 项」数字一致。

---

## 9. Dialog（对话框）组件规范

### 9.1 弹层容器选型决策（工程师选组件的唯一依据）

| 场景 | 选用容器 | 尺寸建议 |
| --- | --- | --- |
| 字段较少（≤ 8 个表单项）的新增、编辑、详情查看 | **Dialog（Modal 表单对话框）** | 标准宽 `600px`（字段少可 `560px`，复杂双列宽表单可 `720px`） |
| 删除确认、危险操作二次确认、退出登录确认 | **Confirm Dialog（小型确认框）** | 宽 `420px`（紧凑 `400px`），单主按钮 + 取消，可带警示图标 |
| 字段多、含高级参数/权限配置/多分组多 Tab、需要较长表单上下文 | **Drawer（抽屉）** | 宽 `520px`（默认）/ `680px`（宽表单） |
| 需要对照背景表格数据边填边改，或希望用户同时点选其他页面/标签 | **非模态 Drawer**（或保留「转为非模态」能力） | 右抽屉 `520px` |
| 全局界面偏好、主题与风格设置 | **右侧偏好 Drawer** | 宽 `300px` |
| 全局命令/菜单搜索 | **居中顶部命令面板（Command Dialog）** | 宽 `480px` |
| 移动端表单（不在本规范内） | 移动端 Vant Popup/Dialog | 禁止复用 PC Dialog/Drawer |

> 原型提供「抽屉 ↔ 对话框互转」（Drawer 头部「转为对话框」按钮）：将当前草稿对象 `draft` 原样传给另一种容器渲染。生产环境可作为高级配置面板的便捷能力保留，或在业务上统一入口（列表「编辑」走 Dialog，工具栏「批量配置/抽屉配置」走 Drawer），但**二者表单字段、校验规则、草稿结构必须来自同一份 Schema/Composable，禁止维护两套表单代码**。

### 9.2 Dialog 结构与尺寸

```
.dlg-mask (fixed 覆盖全屏或 absolute 覆盖布局区；生产 fixed inset: 0；z-index: var(--mud-z-popup))
└── .dlg-box (width: 600px; max-width: calc(100vw - 36px); max-height: calc(100vh - 104px);
              display: flex; flex-direction: column; overflow: hidden)
    ├── .dlg-head (flex: none; 标题图标盒 .dlg-ic(30px 圆角) + 主标题(15px/600) + 副标题(12px 灰) | 右侧关闭按钮 ×)
    ├── .dlg-tabs (可选内页签：基础信息 / 高级参数；flex: none)
    ├── .dlg-body (flex: 1 1 auto; overflow-y: auto; padding: 18px 20px)
    │   └── 表单栅格：grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 14px 16px
    │       （长文本域 textarea、开关整行 .f-sw-row、高级配置项使用 grid-column: 1 / -1 跨满两列）
    └── .dlg-foot (flex: none; padding: 12px 20px; 上边框 1px solid var(--ui-line-soft); 左提示/风格预览 | 右 [取消] [确定 primary])
```

| 形态 | 宽度 | 顶部位置/对齐 | 关闭方式 |
| --- | --- | --- | --- |
| 表单 Dialog | `600px`（max-width `calc(100vw - 36px)`） | 顶部留白 `72px`（原型效果，视觉上比绝对居中更易看全表单；若用 antdv Modal 可设 `style="top: 72px"`），`max-height: calc(100vh - 104px)` 超高时仅 body 滚动 | 右上 ×、底部「取消」、`Esc`、遮罩点击（默认表单类 `maskClosable` 可关闭，但有未保存草稿时建议拦截确认）、`Ctrl/Cmd + Enter` 提交 |
| 确认 Dialog（`.dlg-sm`） | `420px` | 顶部留白 `120px` 或居中 | 标题 + 说明正文（如「确认删除『xxx』吗？删除后不可恢复」）+ `[取消] [确认删除 danger primary]`；危险确认按钮使用红底白字 |
| 详情只读 Dialog | 与编辑同宽 `600px` | 同表单 | 所有输入控件 `disabled` 或使用纯文本描述列表（推荐 antdv `Descriptions` 或只读表单样式），底部仅「关闭」或「关闭 + 去编辑」（点击后者将当前草稿无缝切为可编辑模式） |

### 9.3 Dialog 的 4 风格视觉矩阵（含深色适配）

| 部位 | Chrome | Plain | Card | Brisk |
| --- | --- | --- | --- | --- |
| 面板 `.dlg-box` | 圆角 `20px`、**无硬边框（`border-color: transparent`）**、背景 `var(--ui-surf)`、柔和大投影 `0 28px 68px -24px rgba(15,23,42,.42)` | **圆角 `0px`**、1px 高对比边框（`var(--ui-pop-bd)`）、**硬偏移投影 `8px 8px 0 rgba(15,23,42,.2)`**（深色 `rgba(0,0,0,.45)`）、背景 `var(--ui-surf)` | 圆角 `18px`、细边框 `var(--ui-line)`、柔和深投影 `0 34px 76px -24px rgba(15,23,42,.42)` | 圆角 `6px`、细边框 `var(--ui-line)`、**阴影收敛** `0 12px 32px -16px rgba(15,23,42,.22)`、背景 `var(--ui-surf)` |
| 遮罩 `.dlg-mask` | `rgba(15,23,42,.32)` + `backdrop-filter: blur(3px)` | `rgba(15,23,42,.38)`（**无模糊 blur**，传统桌面利落感） | `rgba(15,23,42,.30)` + `blur(4px)` | `rgba(15,23,42,.22)` + 极淡 blur（`1px`）或无 blur |
| 头部 `.dlg-head` | 无边线或极浅线；`32px` 圆角 `10px` 浅品牌底图标盒 + 主副双行标题；关闭按钮圆形 | **灰底标题栏**（背景 `var(--ui-surf-2)` 或浅灰 `#EEF2F7`、底部 `1px solid var(--ui-line)`、上下紧凑高 `48px`）+ 品牌色小图标（Plain 可简化隐藏副标题）+ 方形关闭钮（hover 红底白字） | 头部留白舒展，底部淡分隔线，图标盒 `12px` 圆角卡片感 | 无底色块、细线线性图标（品牌色）+ 主标题加粗，标题下/底部短蓝指示条，下边框仅 `1px` 细线 |
| 内页签 `.dlg-tabs` | **胶囊分段 Tab**（灰底圆角轨道 + 激活白底胶囊带微阴影）或胶囊高亮文字 | **文件夹式直角 Tab**（激活蓝底白字或白底蓝字带顶边 2px 蓝线，底边与 body 贯通） | **卡片式圆角 Tab**（圆角 `8px`、激活白底带 `1px` 边框） | **下划线 Tab**：纯文字、激活品牌蓝加粗 + 底部 `2px` 品牌线 |
| 表单输入 `.f-in/.f-sel/.f-ta` | 圆角 `10px`、浅灰填充聚焦变白 | 直角 `0`、1px 深色边框白底 | 圆角 `9px`、白底细边框轻内影 | 透明底无框，仅底部 `1px` 线、focus 底线 `2px` 品牌蓝 |
| 开关行 `.f-sw-row` | 浅灰蓝胶囊/圆角 `10px` 容器行 | 直角细边框灰底行（开关滑块方形） | 浅灰底圆角 `10px` 卡片行 | 纯文字标签 + 右侧开关（无外框） |
| 底部 `.dlg-foot` | 白底（`var(--ui-surf)`）+ 胶囊按钮 | 浅灰底（`var(--ui-surf-2)`）+ 直角按钮（主按钮实心蓝、取消白底黑框） | **页脚浅灰分栏**（`background: var(--ui-surf-2)` + 上边框）+ 微阴影圆角按钮 | 白底/透明底 + 细线分隔，取消按钮做成弱文字/底线按钮、确定按钮品牌色简洁按钮 |

### 9.4 Dialog 交互与状态契约

1. **草稿保留（必须实现）**：表单草稿对象 `draft` 保存在外层响应式状态（Composable 或 Pinia 局部 store），内 Tab 切换（`base` ↔ `adv`）仅切换显隐（`v-show` 或保留状态的 `keep-alive` 面板），**切 Tab 不得丢失未保存输入**。
2. **风格实时预览条（原型特色，建议保留为开发/演示能力）**：Dialog 底部左侧 `.dlg-ft` 内置「风格预览：`谷歌` `朴素` `卡片` `轻快`」四个小按钮，点击修改全局 `theme.uiStyle`，当前打开的 Dialog **不关闭、DOM 不重挂载、已输入内容不丢**，即时换肤。生产环境若不希望普通用户看到，可用 `import.meta.env.DEV` 或偏好开关控制（注意：**共享包内禁止直接读 `import.meta.env`**，需通过 `props.showStylePreview` 或全局偏好配置从应用侧注入！）。
3. **快捷键**：打开时自动聚焦第一个非禁用输入框；`Ctrl/Cmd + Enter` 在表单校验通过后保存；`Esc` 关闭（若内部有 Select 下拉展开，第一次 `Esc` 先关下拉，第二次才关 Dialog —— antdv 默认行为已满足，自研浮层需遵循事件捕获/优先级栈）。
4. **保存与校验**：点击「确定」先执行校验（必填、URL 格式、数值范围）；失败时切换到包含首个错误字段的 Tab 并滚动聚焦到该字段；通过后执行保存回调，成功后关闭并 Toast，失败时保持 Dialog 打开并在表单顶部显示接口错误信息。

---

## 10. Drawer（抽屉）组件规范

### 10.1 业务 Drawer 结构（对应原型「抽屉样板」）

原型提供完整业务 Drawer 样板（组件类名 `.dw-*`，挂在 `#appOverlays`），各区块如下：

```
.dw-mask (fixed inset: 0; z-index: var(--mud-z-sheet))
└── .dw-panel (data-place="right|left|top|bottom"; display: flex; flex-direction: column; background: var(--ui-surf))
    ├── .dw-head: 左侧图标盒 + 标题/副标题 | 右侧「转为对话框」按钮 + 关闭按钮
    ├── .dw-cfg (组件能力配置条 —— 定稿样板专属，用于演示/调试容器参数)
    │   ├── 方向组：[右][左][上][下]
    │   ├── 宽度组：[420][520][680]（上下方向时禁用）
    │   └── 模态切换组：[模态（有遮罩）/ 非模态（无遮罩）]
    ├── .dw-tabs: 3 个内页签（基础配置 / 高级参数 / 权限与详情）
    ├── .dw-body (flex: 1; overflow-y: auto; padding: 18px 20px)
    │   └── 多个 .dw-sec 分组区块（含 .dw-sec-t 分组小标题）
    └── .dw-foot: 左侧「风格预览：谷歌 / 朴素 / 卡片 / 轻快」切换条 | 右侧 [取消] [保存配置 primary]
```

### 10.2 Drawer 尺寸、方向与模态规则

| 参数 | 定稿值与规则 |
| --- | --- |
| 宽度档位（左右方向） | `420px` / `520px`（默认）/ `680px`；上限 `max-width: 94vw`（窄屏保护） |
| 上下方向尺寸 | `width: 100%`（必须铺满整个视口/应用容器宽，**不得被内联 `max-width` 卡住**）、高度 `486px`、`max-height: 88vh`（窄屏防溢出） |
| 滑入动画 | 右：`translateX(100%) → 0`；左：`translateX(-100%) → 0`；上：`translateY(-100%) → 0`；下：`translateY(100%) → 0`；时长 `240ms cubic-bezier(.22,1,.36,1)`，遮罩透明度同步 `160ms` 淡入 |
| 模态模式（默认） | 有半透明遮罩；点击遮罩关闭（有草稿保护时先确认）；背景不可点击、不可滚动（`body` 锁滚动）；`role="dialog" aria-modal="true"` |
| 非模态模式 | **遮罩保留透明占位但 `pointer-events: none`**（或移除遮罩仅留面板，推荐 `.dw-mask { background: transparent; backdrop-filter: none; pointer-events: none }` 面板本身恢复 `pointer-events: auto`）；此时**用户可以直接点击背后的标签栏、表格、其他菜单，且抽屉保持打开不关闭**；`aria-modal="false"` |
| 非模态切换时焦点 | 不强制把焦点锁死在抽屉内（非模态允许焦点在抽屉与背景页面间自由移动） |

### 10.3 Drawer 的 4 风格视觉矩阵

| 部位 | Chrome | Plain | Card | Brisk |
| --- | --- | --- | --- | --- |
| 面板边缘与圆角 | 右侧抽屉左缘圆角 `22px 0 0 22px`（其他方向对称圆角），**无边框**，柔和大阴影 `0 24px 64px -20px rgba(15,23,42,.3)` | **全部 `0` 圆角**，左侧硬边框 `1px solid var(--ui-pop-bd)` + 硬投影 `-6px 0 0 rgba(15,23,42,.12)`（深色 `-6px 0 0 rgba(0,0,0,.3)`） | 左缘圆角 `18px 0 0 18px` + 细边框，面板整体背景改为**浅灰画布色 `var(--ui-app-bg)`**（让内部白色分组卡片浮现出来！） | 圆角 `0`，融入画布背景 `var(--ui-app-bg)`，仅 `1px` 细边线，阴影几乎不可见（`0 4px 16px -12px rgba(0,0,0,.12)`） |
| 遮罩 | 毛玻璃模糊遮罩（`blur(3px)`） | 深色实感遮罩无 blur | 轻模糊遮罩 | 极浅遮罩（非模态时全透明） |
| 头部 `.dw-head` | 圆角品牌色图标盒 + 主副双行标题，底部无硬边框或极淡线 | **灰底标题栏**（副标题收起或缩小）、直角实心蓝图标盒、方形关闭按钮（hover 红底） | 头部本身做成一张**白色圆角悬浮卡片**（在浅灰画布上：`margin: 12px 12px 0`、白底、`1px` 边框、`12px` 圆角、微投影） | 无底色块，细线线性图标 + 标题下短蓝指示条，底部细线 |
| 内容分组 `.dw-sec` | 浅蓝调无边框圆角分组块（背景 `color-mix(in srgb, var(--ui-brand) 3%, var(--ui-surf-2))`、圆角 `12px`、padding `14px`） | **FieldSet 边框框**：每组带灰底标题横条（`1px` 边框，标题条与内容区共享边框无缝拼接） | **每一组都是独立白色悬浮卡片**：白底 `var(--ui-surf)`、`1px` 边框、`12px` 圆角、微投影、蓝竖条小节标题 | **去框去底**：无外框无背景，仅靠小节标题 + 底部 `1px` 细线分隔各组 |
| 内 Tab / 标签 / 输入 | 胶囊页签、圆角输入框、胶囊开关 | 文件夹式直角页签（选中蓝底白字）、1px 高对比直角输入框、直角标签 | 圆角卡片感页签、微阴影卡片输入框、悬浮标签胶囊 | 底部指示线页签、下划线输入框、细线标签 |

### 10.4 Drawer 专属子组件规格（在「权限与详情」等 Tab 中展示）

- **多选标签胶囊 `.dw-chip`**：可点击多选的状态/权限标签（如 `chat`、`embedding`、`rerank` 权限范围）。
  - 未选：白底（`var(--ui-surf)`）+ `1px` 边框 + 灰字；已选 `.on`：品牌浅底 + 品牌色边框 + 品牌色文字（或实心品牌蓝白字，按风格：Chrome/Card 用浅品牌底蓝字，Plain 用蓝底白字直角小标签，Brisk 用细蓝底线框胶囊）。
  - 高度 `26px`，圆角随 `--ui-r-tag`。
- **单选卡片组 `.dw-scope`**（如数据权限范围：全部 / 本部门 / 仅本人）：
  - 横向或纵向排列的小卡片（含标题 + 一行说明小字），选中卡片加品牌色边框 + 浅品牌底色 + 右上角选中勾圆点；未选卡片普通边框。
- **只读描述列表**：两列键值对（label 灰字 `var(--ui-ink-3)` 固定宽 `90px`，value 主文字 `var(--ui-ink)`），行间细线。

### 10.5 Drawer 草稿与表单契约

- 与 Dialog 完全一致：草稿 `state.drawer.draft` 外置保存，切换内 Tab、切换方向、切换宽度、切换模态/非模态、**切换全局 4 风格** 都不得重建表单组件或清空草稿。
- 点击「保存配置」：校验通过后真实回写到当前业务列表（逻辑与 Dialog 新增保存复用同一 `commitDraft` 函数），关闭抽屉并 Toast。
- 点击「转为对话框」：关闭 Drawer 并以相同 `mode`（add/edit）与**当前草稿**打开 Dialog，焦点定位到名称输入框。

---

## 11. 偏好设置抽屉与标签右键/下拉浮层规范

### 11.1 偏好设置抽屉（右侧 300px 宽，复用 shell 偏好抽屉）

| 分区 | 内容 | 定稿要求 |
| --- | --- | --- |
| 主题 / 外观 | 深色/浅色/跟随系统模式切换（Segmented）、品牌色色板（6 个圆形色块，选中显示白色对勾，支持自定义取色器——若项目已有） | 色块直径 `28px`，间距 `10px` |
| 界面风格（新增独立块 `ui-style.vue`） | 2×2 缩略图卡片网格展示 4 种全局界面风格：`谷歌 Chrome` / `朴素 Plain` / `卡片 Card` / `轻快 Brisk` | 每张卡：上方**全界面缩略图**（必须同时画出左侧菜单形态、顶部/标签胶囊、筛选框、表格条与按钮色块，不能只用标签缩略图！）+ 风格名称 + 英文名小字 + 一行特性描述 + 右上角选中蓝勾；选中卡边框品牌蓝 + 浅品牌底 |
| 标签栏 | 显示多标签栏、显示标签栏图标、显示更多按钮、显示最大化按钮（4 个开关） | 原「标签页风格」下拉改为说明文案「标签风格已并入上方全局界面风格」或直接移除该下拉（推荐移除并迁移值） |
| 布局与导航 | 沿用现有布局选择（7 种布局缩略图）、侧栏宽度/折叠、面包屑等偏好块 | 保留现有组件，样式色值桥接到 `--ui-*` |
| 底部固定栏 | 「重置偏好」按钮 | 点击重置恢复默认：`theme.uiStyle` 回 `'chrome'`、标签 4 开关回默认、主题回默认品牌色；**重置不自动关闭抽屉** |

**4 张风格缩略图的绘制要点（SVG 缩略图必须与真实侧栏一致）：**
- Chrome：侧栏内为**无底盘线性图标**、圆角胶囊激活项、微品牌色倾向侧栏底色、无竖线；
- Plain：侧栏为纯白矩形，激活项是**实色浅蓝矩形 + 右缘蓝条**，左侧小方/线性单色图标，无方框；
- Card：侧栏内是一排**带边框的独立圆角小卡片**，激活卡带品牌色边框；
- Brisk：侧栏无卡片框，激活项为**左缘细蓝线 + 向右渐隐浅蓝条**。

**抽屉内交互约束**：点击抽屉内任意开关、色板、风格缩略图，**只更新对应局部块，抽屉本身绝不能关闭**（Vue 中不要把整个偏好抽屉面板绑定到每次变化的 `:key` 上）。

### 11.2 通用下拉与右键浮层 `.hd-pop` 规格

- 圆角 `var(--ui-r-pop)`、边框 `1px solid var(--ui-pop-bd)`、阴影 `var(--ui-shadow-pop)`、内边距 `6px`。
- 菜单项高度 `32px`、圆角 `var(--ui-r-btn)` 适度（Plain 0px）、左图标 `14px` + 文字 `12.5px` + 右侧快捷键提示（如 `Alt L` 灰色 kbd 小字）。
- 危险菜单项文字用 `var(--ui-danger-text)`。
- 定位：由触发按钮 `getBoundingClientRect()` 计算，优先向下对齐右边缘，底部空间不足时向上翻，右侧溢出时左移（原型 `position` 逻辑一致），菜单最大高度限制 `max-height: calc(100vh - 24px)` 内部滚动。

---

## 12. 工程落地文件清单、代码骨架与门禁约束

### 12.1 逐文件改动清单（精确到仓库真实路径）

| 包 / 模块 | 文件路径 | 改动类型 | 具体工作项 |
| --- | --- | --- | --- |
| 偏好类型 | `packages/core/src/preferences/types.ts` | 修改 | 新增导出 `UiStyleType`（或别名 `TabsStyleType`）；`ThemePreferences` 增加 `uiStyle: UiStyleType` |
| 默认值 | `packages/core/src/preferences/config.ts` | 修改 | `theme.uiStyle: 'chrome'`；按需对齐 `sidebar.width: 236`、`sidebar.collapseWidth: 72`、`tabbar.middleClickToClose: true` |
| Schema 与迁移 | `packages/core/src/preferences/preference-schema.ts`、`preferences.ts` | 修改 | schema 白名单增加 `theme.uiStyle` 合法枚举校验（非法值回退 `'chrome'`）；增加旧 `tabbar.styleType` → `theme.uiStyle` 的一次性迁移逻辑 |
| DOM 下发 | `packages/core/src/preferences/preferences-dom.ts` 及偏好订阅处 | 修改 | 新增 `applyUiStyle`，在初始化与 `theme.uiStyle` 变更时将 `data-ui-style` 写到 `document.documentElement` |
| 组合式函数 | `packages/core/src/preferences/use-preferences.ts` | 修改 | 导出 `uiStyle` computed 与 `setUiStyle(style: UiStyleType)` 方法，供外壳/偏好抽屉/标签工具条调用 |
| 样式令牌层 | **新建** `packages/styles/src/ui-style/tokens.css` | 新增 | 写入 §2.2 `--ui-*` 变量、§2.4 `--ui-r-*` 与阴影族变量（含 4 风格 + `html.dark` 组合覆写）、桥接 `--ant-*` |
| antdv 桥接层 | **新建** `packages/styles/src/ui-style/antdv-bridge.css`；修改 `packages/styles/src/antdv-next/index.css`（或经入口引入） | 新增/修改 | 覆写 `.ant-btn`、`.ant-input`、`.ant-select-selector`、`.ant-modal-content`、`.ant-drawer-content`、`.ant-table`、`.ant-pagination-item`、`.ant-menu`、`.ant-tag`、`.ant-switch` 在 4 风格下的圆角/边框/背景/阴影（见 §12.3 代码骨架） |
| 外壳样式层 | **新建** `packages/styles/src/ui-style/shell.css`、`patterns.css` | 新增 | 侧栏 4 风格（含 Chrome 无竖线、Plain 右蓝条、Card 菜单白卡、Brisk 雾感）、顶栏 7 项、标签栏联动、列表页合并页头与表格分页 4 风格 |
| 样式包入口 | `packages/styles/package.json`（`exports`）、`packages/styles/src/index.ts` 或 PC 样式聚合入口 | 修改 | 保证新增 css 被 PC 端入口正确引入（顺序在 antdv 基础样式之后），且在 `exports` 中声明供子路径消费（遵守 `check:exports`） |
| 标签视图 | `packages/ui/src/ui/tabs/tabs-view.vue`、`components/tabs/tabs.vue`、`components/tabs-chrome/tabs.vue` | 修改 | `styleType` prop 未显式传入时跟随全局 `theme.uiStyle`；`tabs.vue` 补图标/图钉/关闭/中键关闭支持；`tabs-chrome` 背景改 `var(--ui-tab-act-bg)` 并确保背景层 `z-index: -1` |
| 外壳布局与菜单 | `packages/shell/src/layouts/basic/layout.vue`、`header/`、`menu/`、`tabbar/` | 修改 | 接入 7 布局栅格宽度与双列无子菜单自动收起；侧栏菜单 DOM 增加风格语义类（`.mi.top` 等或映射到现有类）；顶栏 7 项补齐与顺序对齐 |
| 卡片双视图 | `packages/ui/src/ui/business/entity-card/entity-card.vue`、`card-view-panel/card-view-panel.vue`、`view-mode-switch/view-mode-switch.vue`、`packages/ui/src/ui/grid/use-dual-view-list.ts` | 修改 | meta 固定 4 行等高 + `margin-top: auto`；工具栏 Segmented、列数切换；跨视图共享 `selectedRowKeys` 与筛选；切换视图页码归 1 |
| Dialog / Drawer 封装 | `packages/ui/src/ui/popup/`（现有目录）下新增 `form-dialog/`、`biz-drawer/`（含 composable `use-form-draft.ts`） | 新增/复用 | 基于 antdv-next Modal/Drawer 二次封装（或项目现有 popup adapter），内置两列表单栅格、内 Tab（v-show 保草稿）、底部操作条、焦点管理与 Esc 栈；底部风格预览通过 prop 开关由应用注入 |
| 偏好抽屉块 | **新建** `packages/shell/src/layouts/widgets/preferences/blocks/theme/ui-style.vue`，并在对应块容器注册 | 新增 | 2×2 全界面 SVG 缩略图卡片；替换/移除 `layout/tabbar.vue` 中原「标签页风格」选择 |
| AI 模型页适配 | `admin/src/views/` 下 AI 模型页面（及 `packages/ai` 若共享） | 修改 | 默认 `viewMode = 'card'`；接入模型卡片类型色（Chat 蓝/Embedding 紫/Rerank 琥珀）、默认模型保护逻辑、新增/编辑复用 `MudFormDialog` |

### 12.2 可直接落地的核心 Token 代码骨架（`ui-style/tokens.css`）

> 以下是**可直接放入仓库的起点文件**，完整覆盖了基础色板与圆角族。组件规则编写时请严格消费这些变量。

```css
/* packages/styles/src/ui-style/tokens.css
 * 管理端全局界面风格 Token 层
 * 挂载点：<html data-ui-style="chrome|plain|card|brisk">，深色叠加 <html class="dark">
 */

html[data-ui-style] {
  /* 品牌与表面色桥接：默认引用 antd token，确保品牌色换肤自动生效 */
  --ui-brand: var(--ant-color-primary, #2563eb);
  --ui-brand-ink: var(--ant-color-primary-hover, #1d4ed8);
  --ui-brand-soft: var(--ant-color-primary-bg, rgba(37, 99, 235, 0.11));

  --ui-app-bg: var(--ant-color-bg-layout, #f5f7fb);
  --ui-surf: var(--ant-color-bg-container, #ffffff);
  --ui-surf-2: #f6f8fc;
  --ui-th-bg: #f8fafc;
  --ui-in-bg: var(--ui-surf);
  --ui-in-bd: var(--ant-color-border, #d3dfeb);

  --ui-ink: var(--ant-color-text, #0f172a);
  --ui-ink-2: var(--ant-color-text-secondary, #475569);
  --ui-ink-3: var(--ant-color-text-tertiary, #64748b);
  --ui-ink-4: var(--ant-color-text-quaternary, #94a3b8);

  --ui-line: var(--ant-color-border-secondary, #e2e8f0);
  --ui-line-soft: #edf2f7;
  --ui-pop-bd: var(--ui-line);
  --ui-row-hover: #f5f9ff;
  --ui-row-sel: #eaf3ff;

  /* 不透明激活底，保证 Chrome 标签 SVG 外扩曲线无接缝 */
  --ui-tab-act-bg: color-mix(in srgb, var(--ui-brand) 12%, var(--ui-surf));

  --ui-danger-text: var(--ant-color-error, #dc2626);
  --ui-danger-soft: var(--ant-color-error-bg, #fef2f2);
  --ui-success-text: #15803d;
  --ui-success-soft: #f0fdf4;
  --ui-success: #16a34a;

  /* 默认圆角与阴影族（由各风格覆写） */
  --ui-r-btn: 999px;
  --ui-r-input: 10px;
  --ui-r-card: 16px;
  --ui-r-menu: 999px;
  --ui-r-tag: 999px;
  --ui-r-dlg: 20px;
  --ui-r-pop: 14px;
  --ui-shadow-card: 0 1px 2px rgb(15 23 42 / 4%);
  --ui-shadow-pop: 0 24px 64px -24px rgb(15 23 42 / 28%);
  --ui-shadow-btn: none;
  --ui-focus-ring: 0 0 0 3px var(--ui-brand-soft);
}

/* ---------- 1. Chrome 谷歌（默认基线） ---------- */
html[data-ui-style='chrome'] {
  --ui-r-btn: 999px;
  --ui-r-input: 10px;
  --ui-r-card: 16px;
  --ui-r-menu: 999px;
  --ui-r-tag: 999px;
  --ui-r-dlg: 20px;
  --ui-r-pop: 14px;
}
html[data-ui-style='chrome'] {
  /* 驱动 antdv 全局圆角 token */
  --ant-border-radius: 10px;
  --ant-border-radius-lg: 16px;
  --ant-menu-item-border-radius: 999px;
}

/* ---------- 2. Plain 朴素 ---------- */
html[data-ui-style='plain'] {
  --ui-r-btn: 0px;
  --ui-r-input: 0px;
  --ui-r-card: 0px;
  --ui-r-menu: 0px;
  --ui-r-tag: 2px;
  --ui-r-dlg: 0px;
  --ui-r-pop: 0px;
  --ui-surf-2: #f2f5f9;
  --ui-th-bg: #eef2f7;
  --ui-in-bd: #b6c4d6;
  --ui-pop-bd: #64748b;
  --ui-shadow-card: none;
  --ui-shadow-pop: 8px 8px 0 rgb(15 23 42 / 16%);
  --ui-shadow-btn: none;
  --ui-focus-ring: 0 0 0 2px rgb(37 99 235 / 18%);
  --ant-border-radius: 0px;
  --ant-border-radius-lg: 0px;
  --ant-menu-item-border-radius: 0px;
}

/* ---------- 3. Card 卡片 ---------- */
html[data-ui-style='card'] {
  --ui-r-btn: 9px;
  --ui-r-input: 9px;
  --ui-r-card: 14px;
  --ui-r-menu: 10px;
  --ui-r-tag: 6px;
  --ui-r-dlg: 18px;
  --ui-r-pop: 12px;
  --ui-shadow-card: 0 10px 26px -16px rgb(15 23 42 / 18%);
  --ui-shadow-pop: 0 28px 60px -24px rgb(15 23 42 / 28%);
  --ui-shadow-btn: 0 2px 5px -2px rgb(15 23 42 / 14%);
  --ant-border-radius: 9px;
  --ant-border-radius-lg: 14px;
  --ant-menu-item-border-radius: 10px;
}

/* ---------- 4. Brisk 轻快 ---------- */
html[data-ui-style='brisk'] {
  --ui-r-btn: 4px;
  --ui-r-input: 0px;
  --ui-r-card: 0px;
  --ui-r-menu: 6px;
  --ui-r-tag: 3px;
  --ui-r-dlg: 6px;
  --ui-r-pop: 6px;
  --ui-surf: var(--ui-app-bg); /* 面板与画布融合（卡片内部局部覆盖回白底见组件规则） */
  --ui-surf-2: transparent;
  --ui-th-bg: transparent;
  --ui-in-bg: transparent;
  --ui-shadow-card: none;
  --ui-shadow-pop: 0 8px 24px -12px rgb(15 23 42 / 14%);
  --ui-shadow-btn: none;
  --ui-focus-ring: 0 0 0 2px rgb(37 99 235 / 14%);
  --ant-border-radius: 4px;
  --ant-border-radius-lg: 6px;
  --ant-menu-item-border-radius: 4px;
}
/* 注意：Brisk 下 .dlg-box/.dw-panel/.ant-modal-content 等弹层表面需显式使用独立变量或恢复白底，
 * 建议额外定义 --ui-dlg-surf: #fff（Brisk 下也为 #fff），弹层一律消费 --ui-dlg-surf 而不是 --ui-surf。 */

/* ---------- 深色覆写：html.dark（沿用 PC antdv 暗色类名） ---------- */
html.dark[data-ui-style] {
  --ui-surf-2: #0e1729;
  --ui-th-bg: #162238;
  --ui-in-bg: #0e1729;
  --ui-in-bd: #2a3b58;
  --ui-ink-4: #64748b;
  --ui-line-soft: #1c2940;
  --ui-row-hover: #172540;
  --ui-row-sel: #15294d;
  --ui-pop-bd: #334666;
  --ui-tab-act-bg: color-mix(in srgb, var(--ui-brand) 28%, #121c30);
  --ui-danger-text: #f87171;
  --ui-danger-soft: rgb(248 113 113 / 12%);
  --ui-success-text: #4ade80;
  --ui-success-soft: rgb(74 222 128 / 12%);
  --ui-success: #4ade80;
  --ui-shadow-pop: 0 24px 64px -20px rgb(0 0 0 / 55%);
}
html.dark[data-ui-style='chrome'] {
  --ui-in-bg: #1a2942;
  --ui-surf-2: #162238;
  --ui-th-bg: #172842;
}
html.dark[data-ui-style='plain'] {
  --ui-pop-bd: #475569;
  --ui-in-bd: #3b4f6e;
  --ui-shadow-pop: 8px 8px 0 rgb(0 0 0 / 45%);
}
html.dark[data-ui-style='card'] {
  --ui-shadow-card: 0 12px 28px -16px rgb(0 0 0 / 50%);
}

@media (prefers-reduced-motion: reduce) {
  *, *::before, *::after {
    transition: none !important;
    animation: none !important;
  }
}
```

> **Brisk 弹层白底细节**：上文骨架中 Brisk 将 `--ui-surf` 设为画布色是为了让侧栏/筛选面板融入画布；而 **Dialog / Drawer / Select 下拉浮层必须保持纯白（深色 `#121C30`）可读面**。落地时请按注释增补 `--ui-dlg-surf` 变量：默认 `var(--ui-surf)`（Brisk 覆写为 `var(--ant-color-bg-container, #fff)`），弹层组件全部使用 `var(--ui-dlg-surf)`。

### 12.3 antdv-next 组件桥接关键规则示例（`antdv-bridge.css`）

业务页面大量直接使用 antdv-next 组件（`<a-button>`、`<a-table>`、`<a-modal>`、`<a-form>`），**只在自研骨架上写风格、不桥接 antdv 会出现「一半是谷歌胶囊、一半是直角按钮」的撕裂效果**。必须补齐以下桥接：

```css
/* 通用原子变量消费（需保证特异性足以覆盖 antd cssinjs，必要时在类前加 html[data-ui-style]） */
html[data-ui-style] .ant-btn {
  height: 32px;
  border-radius: var(--ui-r-btn);
  font-size: 12.5px;
  box-shadow: var(--ui-shadow-btn);
}
html[data-ui-style] .ant-btn-primary {
  background: var(--ui-brand);
}
html[data-ui-style='plain'] .ant-btn:not(.ant-btn-link):not(.ant-btn-text) {
  border-color: var(--ui-in-bd);
}
html[data-ui-style] .ant-input,
html[data-ui-style] .ant-select .ant-select-selector,
html[data-ui-style] .ant-picker {
  border-radius: var(--ui-r-input);
  background: var(--ui-in-bg);
  border-color: var(--ui-in-bd);
}
/* Brisk 输入框去框只留底线 */
html[data-ui-style='brisk'] .ant-input,
html[data-ui-style='brisk'] .ant-select:not(.ant-select-customize-input) .ant-select-selector {
  border-top: 0;
  border-left: 0;
  border-right: 0;
  border-bottom: 1px solid var(--ui-in-bd);
  box-shadow: none !important;
  background: transparent;
}
html[data-ui-style='brisk'] .ant-input:focus,
html[data-ui-style='brisk'] .ant-select-focused .ant-select-selector {
  border-bottom: 2px solid var(--ui-brand) !important;
}

/* Modal 与 Drawer 表面（Teleport 到 body 下，同样命中 html[data-ui-style]） */
html[data-ui-style] .ant-modal .ant-modal-content {
  background: var(--ui-dlg-surf, var(--ant-color-bg-container));
  border-radius: var(--ui-r-dlg);
  box-shadow: var(--ui-shadow-pop);
  padding: 0;
  overflow: hidden;
}
html[data-ui-style] .ant-modal .ant-modal-header {
  padding: 14px 20px;
  border-bottom: 1px solid var(--ui-line-soft);
  background: var(--ui-dlg-surf, var(--ant-color-bg-container));
}
html[data-ui-style='plain'] .ant-modal .ant-modal-header {
  background: var(--ui-surf-2);
}
html[data-ui-style] .ant-modal .ant-modal-footer {
  padding: 12px 20px;
  margin-top: 0;
  border-top: 1px solid var(--ui-line-soft);
  background: var(--ui-surf-2, var(--ui-surf));
}
html[data-ui-style='chrome'] .ant-modal .ant-modal-footer,
html[data-ui-style='brisk'] .ant-modal .ant-modal-footer {
  background: var(--ui-dlg-surf, var(--ui-surf));
}

/* 表格与分页 */
html[data-ui-style] .ant-table-thead > tr > th {
  background: var(--ui-th-bg);
  color: var(--ui-ink-2);
}
html[data-ui-style] .ant-table-tbody > tr:hover > td {
  background: var(--ui-row-hover) !important;
}
html[data-ui-style='plain'] .ant-table-container,
html[data-ui-style='plain'] .ant-table-thead > tr > th,
html[data-ui-style='plain'] .ant-table-tbody > tr > td {
  border-color: var(--ui-line);
}
html[data-ui-style='plain'] .ant-table-thead > tr > th:not(:last-child) {
  border-inline-end: 1px solid var(--ui-line);
}
html[data-ui-style] .ant-pagination .ant-pagination-item {
  min-width: 28px;
  height: 28px;
  line-height: 26px;
  border-radius: var(--ui-r-btn);
}
html[data-ui-style='plain'] .ant-pagination .ant-pagination-item {
  margin-inline-end: 0;
  border-radius: 0;
}
```

### 12.4 工程门禁硬约束清单（违反必红，写代码前必看）

| 门禁 / 约束 | 规则内容 | 本规范落地注意事项 |
| --- | --- | --- |
| **i18n 硬编码** `pnpm check:i18n` | `packages/shell/src`、`packages/ui/src`、`admin/src/views` 等用户可见中文禁止硬编码 | 本规范表格中的中文名称（如「默认模型不可删除」）落地时**全部翻译成 i18n key** |
| **i18n 命名空间** `check:i18n-namespaces` | **共享包 `packages/ui`、`packages/shell` 只能引用 `core` 命名空间**；各端应用可引用 `core` + 自身命名空间 | 新增 `uiStyle` 相关文案必须放入 `packages/foundation/src/i18n/langs/{zh-CN,en-US}/` 下 **`core` 对应语言包**（例如 `preferences.uiStyle.chrome` 等），不要在 `core.json` 外建命名空间 |
| **i18n 词条存在性** `check:i18n-keys` | 变更代码新增的 `t('...')` 字面量必须已存在于 zh-CN 语言包 | **先把所有新 key 写入 zh-CN 与 en-US 语言包 JSON**，再写 `t('...')` 调用；key 命名遵循项目既有点分层级 |
| **菜单 I18nKey** `MenuI18nSeedArchitectureTests` | 种子菜单 `I18nKey` 与前端语言包双向一致 | 若调整菜单标题/新增菜单项，同步维护后端种子 `I18nKey` 与前端语言包 |
| **样式令牌** | 颜色只用 `--mud-*` / `--ant-*` / 本规范 `--ui-*` 令牌；移动端禁 Tailwind 原子类 | PC 组件 CSS 中**禁止写死 hex 背景/文字色**（少量风格特定阴影 rgba 或色板预设配置除外）；所有颜色走 §2.2 变量，确保深色与换肤不破 |
| **依赖与包边界** `check:boundaries` / `check:exports` | 共享包禁止 `import.meta.env`、禁止 `@/` 别名、禁止跨包越界相对路径 `../`；导入须命中目标包 `exports`；移动端禁止依赖 PC 包 | 「显示风格预览条」等开关用 `props` / `provide-inject` 注入，不在 `@mud/ui` 内读 `import.meta.env.DEV`；菜单路由字面量、权限码、`admin` 角色码禁止硬编码进 `shell`/`ui` |
| **字典硬编码** `check:dict-hardcode` | views 下禁止手写业务枚举 `*Options` 中文映射 | 表单里的模型类型/状态下拉走后端字典 `DictEnum` + 字典 composable；纯 UI 风格常量（`chrome/plain/card/brisk`）不属于业务字典，可放常量文件 |
| **权限码** `check:permissions` | 权限码只能引用 `@mud/foundation` 生成常量 | 按钮权限控制使用 `v-access` / 权限常量指令，禁止手写字面量权限串 |
| **组件预算** `check:component-budgets` | 默认 SFC ≤ 600 行、`<script setup>` ≤ 250 行、子组件 ≤ 500 行、TS ≤ 350 行 | **禁止把 4 风格样式写进单个 SFC `<style>`**：统一放入 `packages/styles/src/ui-style/*.css`；Dialog/Drawer 拆为 `FormDialog.vue`、`FormDialogFooter.vue`、`use-form-draft.ts` 等小文件 |
| **包导出** `package.json exports` | 新增跨包引用子路径必须在目标 `package.json` `exports` 声明 | 若 `packages/styles` 新增 `./ui-style/*` 导出，同步更新 `packages/styles/package.json` 的 `exports` |
| **组件预算基线 / 体积** `check:size` | 首屏与总 gzip 体积基线默认 `maxRatio: 1.05` | 本规范纯 CSS 变量 + 少量规则增量约 `< 15KB`（gzip 约 `3~4KB`），远低于 5% 阈值；**不要为 4 风格引入额外 CSS 框架或运行时主题库** |
| **可访问性（WCAG 2.1 AA，人工 + 单测）** | 键盘可操作、焦点可见、ARIA 语义完整 | 所有图标按钮必须有中文 `aria-label`（i18n `t()`）；菜单项用 `aria-expanded` / `aria-current`；Dialog 用 `role="dialog" aria-modal="true"` + `aria-labelledby`；焦点环 `:focus-visible` 清晰可见（不可全局 `outline: none` 不补偿） |

---

## 13. 分阶段实施计划（建议 PR 切片）

按「先地基后外观、每个 PR 可独立验收合并」原则拆分为 4 个 PR：

### PR-1：偏好模型、`html[data-ui-style]` 下发与 Token 桥接层
- **范围**：
  - `theme.uiStyle` 类型、默认值、schema 校验、旧 `tabbar.styleType` 迁移逻辑与单测；
  - `preferences-dom.ts` 增加 `applyUiStyle` 并接入偏好订阅；
  - 新建 `packages/styles/src/ui-style/tokens.css` 与 `antdv-bridge.css`（基础原子层：按钮/输入框/Modal/Drawer/Table/Pagination）并接入 PC 样式入口；
  - 新增 i18n 词条（`zh-CN` / `en-US` 的 `core` 命名空间下）。
- **验收**：修改 localStorage 中 `theme.uiStyle` 刷新后 `<html data-ui-style>` 正确且弹窗圆角/按钮风格随之变化；旧用户存了 `tabbar.styleType='card'` 首次加载迁移为全局 `card`；`tokens.test.ts` / `preferences.test.ts` 通过。
- **风险隔离**：本 PR 不改侧栏 DOM，仅全局圆角与 antdv 基础风格轻微变化，风险极低。

### PR-2：外壳菜单、顶栏、标签栏与 7 布局
- **范围**：侧栏 4 风格全套样式与菜单结构（含 Chrome 去树线与缩进对齐、Plain 右蓝条、Card 菜单卡片、Brisk 雾感）、`side-mini` 折叠态、双列无子菜单自动隐藏；顶栏 7 项挂件与快捷键（Ctrl+K、Alt+L、Alt+Q）；标签栏 4 风格视觉对齐（含 Chrome SVG 实色修复）与右键菜单边界规则、最大化还原、风格快捷下拉；7 种布局栅格尺寸对齐。
- **依赖**：基于 PR-1。
- **验收**：§14 中菜单/顶栏/标签断言全部通过。

### PR-3：列表页模式、基础筛选与双视图业务卡片
- **范围**：列表页合并页头骨架组件（`packages/ui` 页面骨架或 layout 容器）与筛选面板、分页吸底、表格 4 风格；EntityCard 4 行 meta 等高修复；CardViewPanel 工具条与 3/4 列切换、跨视图状态共享；AI 模型卡片默认视图、三类模型配色、默认模型保护、测试 loading、删除确认联动；同时按 §11.1 在偏好抽屉上线「界面风格」缩略图卡片块并移除旧标签风格下拉。
- **依赖**：基于 PR-1（菜单入口依赖 PR-2 但可并行开发，合并顺序在 PR-2 后更顺）。
- **验收**：§8、§14 中列表与卡片保护断言通过；`entity-card.test.ts`、`card-view-panel.test.ts` 更新并新增等高/去重断言。

### PR-4：标准 Dialog 与业务 Drawer 容器落地 + 收尾全量门禁
- **范围**：基于 antdv Modal/Drawer 封装标准 `MudFormDialog`（含确认/详情模式、两列栅格、内 Tab 保草稿、Ctrl+Enter）与 `MudBizDrawer`（方向/宽度/模态切换、3 Tab 容器、非模态穿透）或统一在共享弹层 adapter 层实现 4 风格主题；将 AI 模型、文档管理等核心 CRUD 页新增/编辑/详情/删除接入真实弹层（清理原型式示意行为）；补齐焦点圈定与焦点归还、`Esc` 分层栈、草稿放弃确认；Dev/演示环境注入风格预览条。
- **验收**：§9、§10、§14 全量验收清单通过；执行 `pnpm lint && pnpm typecheck && pnpm test:unit`，交付合并前跑 `pnpm gate`（按仓库要求注入 HTTPS `VITE_API_BASE_URL`）。

---

## 14. 验收测试清单（QA 与前端自测可直接执行）

### 14.1 计算样式自动化断言基准（用于 Vitest / Playwright / 浏览器控制台核对）

以窗口宽 `1600px`、默认品牌色、侧栏展开为例（以下值来自定稿原型实测，允许 ±1px 舍入误差）：

| 检查场景 | 选择器 / 目标 | 期望计算样式 |
| --- | --- | --- |
| 风格切换下发 | `document.documentElement.dataset.uiStyle` | 等于当前选择的 `'chrome' \| 'plain' \| 'card' \| 'brisk'` |
| Chrome 侧栏无树线 | `getComputedStyle(subMenuEl, '::before').display` | `'none'`（多分组同时展开也不能出现） |
| Chrome 子菜单文字对齐 | 一级「工作流」label 的 `getBoundingClientRect().left` vs 其下二级项 label 的 `left` | **两者差值 `0px`** |
| Chrome 菜单圆角 | 侧栏 `.mi.top` 或激活项 | `border-radius` 为 `999px`（或计算后 `22px` 等高胶囊值，组件用 `999px` 时 Chrome 计算为高度一半或 999px，统一用变量 `999px` 断言 `--ui-r-menu === '999px'`） |
| Plain 菜单激活右蓝条 | 侧栏激活菜单项 `boxShadow` | 包含 `inset` 且水平偏移为 **`-3px`（右侧）** 的品牌蓝 |
| Plain 侧栏无行网格线 | 侧栏未激活 `.mi.top` 的 `boxShadow` | `'none'`；图标容器 `.mtile` 的 `borderTopWidth` 为 `'0px'` 且背景透明 |
| Card 侧栏画布与菜单卡 | 侧栏 `backgroundColor` vs 一级菜单项 `backgroundColor` | 两者**不相等**（侧栏是浅灰画布，菜单项是白底卡片）；一级菜单项有非零 `borderTopWidth` |
| Brisk 侧栏融入画布 | 侧栏 `backgroundColor` vs 工作区主容器 `backgroundColor` | 一致；一级 Active 菜单项左侧有 `3px` 内阴影，背景为渐隐渐变（`backgroundImage` 非 `none`） |
| 一级折叠图标居中 | `.side-mini` 下 `.mi.top` 与内部图标 `getBoundingClientRect()` 中心点 x | 差值 `< 3px`（4 风格均满足） |
| Dialog 圆角随风格 | 打开表单 Dialog 读 `.dlg-box` / `.ant-modal-content` `borderTopLeftRadius` | Chrome `20px`、Plain `0px`、Card `18px`、Brisk `6px` |
| Drawer 方向与宽度 | Drawer `data-place="bottom"` 时面板宽 vs 应用容器宽 | 相等（铺满全宽，不被 `max-width` 截断）；左右方向切 `680` 宽度实测为 `680px` |

### 14.2 功能与交互验收用例表

| 编号 | 模块 | 前置条件 / 操作步骤 | 预期结果 |
| --- | --- | --- | --- |
| F-01 | 全局换肤不丢状态 | 在列表页勾选了 2 行、筛选框输入了未提交的关键字，分别通过偏好抽屉和标签栏快捷下拉切换 4 种风格 | 风格立即生效，筛选关键字保留、勾选状态保留、页面不刷新闪烁；抽屉内切换风格时**偏好抽屉本身不关闭** |
| F-02 | 深色模式一致性 | 4 种风格下依次切换深色模式，并打开 Select 下拉、Popover、Dialog、Drawer | 页面与 Teleport 到 body 的浮层全部呈深色，无白底黑字/黑底黑字、无水平白条；文字对比度 ≥ 4.5:1 |
| F-03 | 品牌换肤 | 切换 6 套品牌色预设（紫罗兰/青碧/翠绿/活力橙/玫红） | 主按钮、激活菜单、激活标签、focus ring、分页激活态同步变色，组件无写死蓝色残留 |
| F-04 | 双列菜单 | 切到双列布局，点击「概览」（无子菜单）再点击「工作流」（有子菜单），再手动收起第二列 | 概览时第二列宽度为 `0` 不占空间；切工作流恢复 `220px`；手动收起后第二列宽 `0`、轨道保留可展开 |
| F-05 | 侧栏菜单手风琴与导航 | 连续展开 3 个一级菜单（若 `navigation.accordion: true`）点击叶子菜单 | 手风琴开启时仅保留一个一级菜单展开（或按项目 accordion 配置）；点击叶子正确路由跳转、叶子高亮、其父级分组链保持展开并同步打开标签 |
| F-06 | 顶栏搜索命令面板 | 按 `Ctrl+K` 打开，输入「模型」按 `↓` 选择后按 `Enter`；再次打开按 `Esc` | 打开面板居中显示并自动聚焦输入框；`↓/Enter` 跳转对应页面并关闭面板；`Esc` 关闭面板 |
| F-07 | 顶栏快捷键与锁屏 | 按 `Alt+L` 锁屏；在锁屏层输入正确密码解锁；按 `Alt+Q` 触发退出流程 | `Alt+L` 弹出全屏锁屏遮罩，未解锁无法点击底层任何按钮；解锁后回到原页面状态；`Alt+Q` 走退出确认/退出逻辑（注意在输入框聚焦时应避免冲突，项目快捷键 hook 已处理输入态屏蔽） |
| F-08 | 标签批量关闭保护 | 固定「概览」标签，再打开 5 个标签，在「概览」或中间标签上右键执行「关闭其他」「关闭全部」 | 固定标签始终不被批量关闭；关闭全部后至少保留固定标签（或自动补默认首页标签），不会出现 0 标签空工作台；关闭当前激活标签后激活右侧相邻标签 |
| F-09 | 标签最大化 | 点击标签工具区最大化按钮，再按 `Esc` | 顶栏、侧栏、标签栏全部隐藏，工作区铺满视口，右上角有浮动还原条；按 `Esc` 后完整恢复原布局与标签状态 |
| F-10 | 标签中键关闭 | 配置 `middleClickToClose` 开启时中键点击普通标签与固定标签 | 普通标签关闭；固定标签不关闭 |
| F-11 | 列表合并页头 | 打开「用户管理」等 CRUD 列表页，缩放窗口至 `1200px` 宽 | 页面无独立大横幅页头；列表卡左上角显示图标+标题（无「列表」后缀）+数量胶囊；`1200px` 宽时 `.lt-desc` 描述隐藏、按钮不换行挤压表格；表格卡片撑满剩余高度、分页吸在卡片底部 |
| F-12 | 审计只读页差异 | 打开「访问日志」页 | 工具栏无「新增」按钮，仅有筛选/导出/刷新等合理操作 |
| F-13 | 对话框草稿与换肤 | 打开「新增」Dialog，在名称框输入文字 → 切「高级参数」Tab → 再切回「基础信息」→ 点击底部风格预览切换 4 种风格 → `Ctrl+Enter` 保存 | 全程名称输入保留不丢；风格切换实时作用于当前 Dialog 且不关闭 Dialog；`Ctrl+Enter` 校验通过后关闭 Dialog，新记录出现在列表首行、总条数 +1、页码回到第 1 页 |
| F-14 | 编辑与详情 Dialog | 点击第 1 行「编辑」修改名称保存；再点「详情」 | 编辑保存后该行/该卡片立即显示新名称；详情模式字段全部只读不可编辑 |
| F-15 | 删除二次确认 | 点击某行「删除」→ 在确认框点「取消」；再次点击「删除」→ 点「确认删除」 | 取消后数据不变、确认框关闭；确认后数据真实移除、删除确认框关闭、分页总数 -1 |
| F-16 | Drawer 实时换肤与草稿 | 打开「抽屉样板」→ 输入名称草稿 → 在 Drawer 内切换 4 风格 → 切「权限与详情」Tab 多选标签和单选范围 → 切回基础 Tab | Drawer 始终打开、风格即时变化、所有草稿与选择状态完整保留 |
| F-17 | Drawer 方向/宽度/非模态 | Drawer 内依次点击 `420/520/680` 宽度、下/左/右方向、切换「非模态」后点击背景的其他标签页 | 宽度和方向精确生效；切上下方向时面板铺满容器全宽；非模态下遮罩 `pointer-events: none`，点击背景标签页可正常切换页面**且 Drawer 不关闭** |
| F-18 | Drawer 转 Dialog | 在 Drawer 输入草稿后点击「转为对话框」 | Drawer 关闭，Dialog 打开且名称框内容为 Drawer 中刚输入的草稿 |
| F-19 | Esc 分层关闭 | 打开非模态 Drawer → 再打开一个 Select 下拉 → 按一次 Esc → 再按 Esc → 再按 Esc（若配置了多层） | 每次 Esc **只关闭最顶层的浮层**（先关下拉、再关抽屉），不会一键把所有弹层全关掉 |
| F-20 | AI 模型默认保护 | 对默认模型点击停用开关、删除按钮；勾选包含默认模型在内的多个模型后点击批量删除 | 默认模型开关和删除按钮为 disabled；批量删除被拦截并提示包含默认模型，列表数据无变化 |
| F-21 | 设为默认与测试 | 点击某非默认模型「设为默认」；点击另一模型「测试」 | 默认徽标和默认状态自动转移到新模型（全局只有一个默认）；测试按钮进入 loading 态，结束后提示测试结果并恢复可点击 |
| F-22 | 卡片等高与双视图共享 | AI 模型卡片切 3 列 / 4 列并检查每行底部按钮位置；勾选 2 张卡片后切换「列表」视图 | 同一行卡片 `.ec-acts` 底边 y 坐标差值为 `0px`；切到表格视图后对应两行处于勾选状态，筛选条件保留、页码重置为 1 |

### 14.3 无障碍与交付前检查清单

- [ ] 所有交互元素可通过 `Tab` 键到达，`Shift+Tab` 可逆向返回；`:focus-visible` 焦点环清晰可见。
- [ ] Modal 模态 Dialog 打开后 `Tab` 焦点圈定在 Dialog 内（Focus Trap），关闭后焦点回到触发它的按钮；非模态 Drawer 不锁死焦点。
- [ ] 图标按钮（齿轮、月亮、语言、全屏、铃铛、关闭 ×、图钉）全部具备可读的 `aria-label`（走 i18n）。
- [ ] 颜色不作为唯一状态传达手段（状态胶囊有文字、选中项有图标/对勾/字重变化，满足色弱用户可辨识）。
- [ ] 正文字色与背景对比度 ≥ `4.5:1`，大号文字/图标边框对比度 ≥ `3:1`（重点抽查深色模式下 `Brisk` 下划线输入框与 `Card` 深色卡片边框）。
- [ ] `prefers-reduced-motion: reduce` 下所有滑入/淡入动画关闭。
- [ ] 交付门禁在 `frontend/` 目录下全绿：`pnpm lint && pnpm typecheck && pnpm test:unit`；发布前 `pnpm gate` 通过。

---

## 附录 A：原型 CSS 类名 → 工程语义类名 / 组件映射速查

工程师在浏览器审查原型 DOM 后，可按下表找到对应的工程实现位置：

| 原型类名 / 属性 | 含义 | 工程对应位置 / 落地类名建议 |
| --- | --- | --- |
| `.app[data-tstyle]` | 全局风格作用域 | `html[data-ui-style]`（样式选择器） |
| `.app.dark` | 深色模式 | `html.dark`（沿用项目 PC 暗色约定） |
| `.app[data-layout="..."]` | 7 种布局栅格 | `BasicLayout`（`packages/shell/src/layouts/basic/layout.vue`），由 `preferences.app.layout` 驱动 |
| `.side` / `.side-brand` / `.side-cap` / `.side-scroll` | 侧栏容器与区块 | `basic/menu` 侧栏容器；分组标题可用菜单 group 分隔节点 |
| `.mi.top` / `.mi.subg` / `.mi.leaf` / `.mi.leaf.deep` | 一级菜单 / 二级分组 / 二级叶子 / 三级叶子 | 菜单项语义类（若用 antdv `Menu` 则映射 `.ant-menu-item` / `.ant-menu-submenu` 并结合自定义类） |
| `.mtile` | 一级菜单彩色图标底盒 | 菜单自定义图标槽位（用 CSS 变量 `--mc` 控制各模块色调；Plain/Brisk 下 CSS 透明化） |
| `.topbar` / `.hd-search` / `.hd-icon-btn` / `.hd-notice-btn` / `.hd-avatar-btn` | 顶栏与 7 项挂件 | `packages/shell/src/layouts/basic/header/` 与各 widget 组件 |
| `.tabbar` / `#tabs` / `.tab` / `.tab-tools` | 标签栏与标签项 | `packages/ui/src/ui/tabs/`（`tabs-view.vue`、`tabs-chrome/tabs.vue`、`tabs/tabs.vue`、`widgets/`） |
| `.filter-card` / `.flt-box` | 筛选面板与输入框 | 共享搜索表单组件（`packages/ui` 内搜索表单 / 列表页骨架）+ §6、§7 覆写规则 |
| `.list-card` / `.list-head` / `.cnt-pill` / `.lt-desc` / `table.grid` / `.pager-bar` | 列表卡、合并页头、表格、吸底分页 | 列表页骨架组件（建议封装或统一类名约定 `mud-list-page`） |
| `.card-board` / `.cb-bar` / `.ec-card` / `.ec-acts` / `.def-tag` / `.msw` | 卡片栅格、工具栏、业务卡片 | `card-view-panel.vue` / `entity-card.vue` / `view-mode-switch.vue` / AI 模型业务卡片 |
| `.dlg-mask` / `.dlg-box` / `.dlg-head` / `.dlg-tabs` / `.dlg-body` / `.dlg-foot` / `.dlg-sm` | Dialog 各部位 | 二次封装 `MudFormDialog` / antdv `Modal` 桥接类 |
| `.dw-mask` / `.dw-panel` / `.dw-head` / `.dw-cfg` / `.dw-sec` / `.dw-chip` | Drawer 各部位 | 二次封装 `MudBizDrawer` / antdv `Drawer` 桥接类（`.dw-cfg` 配置条为样板演示组件） |
| `.pref-drawer` / `.pd-ts` / `.pd-switch` | 偏好抽屉与风格缩略卡 | `shell/layouts/widgets/preferences/` 抽屉容器与新增 `ui-style.vue` 块 |
| `.search-modal` / `.hd-pop` / `.tn-drop` | 命令面板、下拉浮层、顶部菜单下拉 | antdv Modal（无边框命令面板模式）/ Dropdown / 自研 popup adapter |

---

> **文档维护说明**：本规范为管理端全局 UI 与四风格组件体系定稿基线。后续若调整默认品牌色、布局默认宽度或新增第 5 种风格，需同步修改本文件、`packages/core` 偏好默认值与 `packages/styles/src/ui-style/` 对应变量表，保持三者一致。

