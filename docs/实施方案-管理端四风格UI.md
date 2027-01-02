# 管理端全局 UI 与四种界面风格 · 分阶段实施方案

> **基线**：[`docs/设计规范-管理端全局UI与四种界面风格.md`](./设计规范-管理端全局UI与四种界面风格.md)（定稿 v1.0，2027-01-01）
> **配套原型**：[`docs/html/admin-menu-layout-preview.html`](./html/admin-menu-layout-preview.html)
> **方案日期**：2027-01-01
> **适用范围**：`frontend/` pnpm workspace（管理端 `@mud/admin-web` 为主落地端，业务工作台 `@mud/biz-web` 共享 `shell`/`ui` 同步生效）；移动端 `@mud/mobile-app` 不在范围内
> **前提口径**：项目未发布、无存量用户数据，**不做任何向后兼容与旧值迁移**，按「一步到位重构」执行；本方案对原规范 PR-1~PR-4 中依赖迁移与不匹配真实代码的部分做了修订（见 §6）

---

## 1. 总体策略

- **先地基后外观**：偏好模型与 Token 桥接层先行，再外壳（菜单/顶栏/标签/布局），再内容区（列表/卡片），最后弹层容器与 CRUD 收口。每个阶段独立可合并、可验收。
- **唯一真源**：`theme.uiStyle`（`chrome | plain | card | brisk`）是全局风格唯一来源；DOM 挂载点为 `<html data-ui-style="...">`，深色叠加 `html.dark`（原因与弹层 Teleport 约束见设计规范 §1.3）。
- **全部颜色消费变量**：组件样式禁止写死 hex，统一走 `--ui-*`（桥接 `--ant-*` / `--mud-*`）。
- **复用既有资产**：不新起请求/弹层/状态库；tabs、VbenModal/VbenDrawer、偏好抽屉、命令面板、锁屏等均复用并改造。
- **门禁驱动**：每阶段收尾必须跑对应子集门禁，全量交付前跑 `pnpm lint && pnpm typecheck && pnpm test:unit`，发布前 `pnpm gate`。

## 2. 现状核对结论（以仓库真实代码为准）

下表为本方案对设计规范「工程现状盘点」的复核与修正，**冲突时以本表与实际代码为准**。

| 规范假设 | 真实情况 | 影响 |
| --- | --- | --- |
| 新增 `theme.uiStyle` + 旧 `tabbar.styleType` 迁移 | `styleType` 仅出现在 `core/src/preferences/types.ts:269`、`config.ts:87`、shell `basic/tabbar/tabbar.vue:65` 传参、偏好块 `blocks/layout/tabbar.vue`、i18n key | 未发布：**直接删除 `styleType`**，`TabsStyleType` 重命名 `UiStyleType`，无迁移分支 |
| antdv 圆角靠 CSS 覆写 `--ant-border-radius` | `--ant-*` 由 `packages/ui/src/ui/theme/use-antdv-tokens.ts` 从 `preferences.theme.borderRadius` 经 ConfigProvider cssVar 运行时注入 `:root` | 纯 CSS 覆写存在优先级竞争；**改为在 `useAntdvNextTokens` 内按 uiStyle 派生 borderRadius**，CSS 仅做补充 |
| 新建 `MudFormDialog/MudBizDrawer` 直包 antdv Modal/Drawer | 已有 `packages/ui/src/ui/popup/{modal,drawer}`（`useVbenModal/useVbenDrawer/VbenModal/VbenDrawer`），admin 已用（例：`admin/src/views/system/user/user-modal.vue:241`） | 新封装**基于 VbenModal/VbenDrawer 二次封装**，不直包 antdv |
| 列表页有共享骨架可直接改 | 无统一 ListPage；事实标准 = `Page`（`@mud/ui/business/page`）+ `SearchForm` + `#toolbar` slot + `VxeGrid`（`useTableQuery`/`proxyConfig.ajax.query`） | 新骨架须适配 VxeGrid 查询/分页模式；先建骨架 + 抽样接入 3 个样板页，不硬推全部页面 |
| BasicLayout 用 CSS Grid | 非 Grid：`packages/ui/src/ui/layout/vben-layout.vue` flex + JS 计算宽度（L213-255 mainStyle、L142-168 getSidebarWidth） | 保留 flex+JS，只改宽度常量与映射；双列自动收起补 `hasChildren` 判断（layout.vue L177-207） |
| 顶栏 7 项需补齐实现 | global-search（Ctrl+K/Cmd+K）、preferences、theme-toggle、language-toggle、fullscreen、notification、user-dropdown（Alt+L/Alt+Q、LockScreenModal）均已存在，右侧按 slot index 排序 | 缺：标签栏风格快捷下拉、通知面板三 Tab、偏好抽屉风格块、挂件 4 风格皮肤 |
| tabs 跟随全局风格 | shell `tabbar.vue:65` 传 `tabbar.styleType`；`tabs-view.vue` 以 **v-if/v-else** 切换 chrome/普通组件，且 drag/scroll hook **watch styleType 重建** | 风格切换会丢滚动位置/拖拽态，违反 F-01；须消除重建 |
| AI 模型卡片从零实现保护 | `admin/src/views/ai/model/`（index.vue / ai-model-card.vue / ai-model-drawer.vue / model-actions.ts）已有双视图与大部分默认保护 | 只需收口：默认 `viewMode='card'`、修复 `model-actions.ts` 用 `row.isDefault === 'Y'` 与 `index.vue` 用 `YesNo.Yes` 的不一致、meta 4 行等高 |
| i18n core 命名空间在 `core.json` | 无 core.json；`packages/foundation/src/i18n/langs/{zh-CN,en-US}/` 下 11 个 JSON（含 `preferences.json`），由同目录 `namespaces.json` 划分命名空间 | 新 key 落 `preferences.json`；删除旧 `preferences.tabbar.styleType.*` |

其余规范内容（§2 Token 表、§4.3 菜单矩阵、§5 标签、§7 列表、§8 卡片、§9 Dialog、§10 Drawer、§14 验收清单）与真实代码结构兼容，照此施工。

## 3. 「一步到位」决策清单

利用未发布的窗口期，以下事项一次性完成，不留兼容层：

1. **删除字段**：`TabbarPreferences.styleType`、`defaultPreferences.tabbar.styleType`、偏好块 `bindPreference('tabbar','styleType')`、i18n `preferences.tabbar.styleType.{title,chrome,plain,brisk}`（zh/en）。
2. **类型重命名**：`TabsStyleType` → `UiStyleType`（不留别名兼容），全仓引用点一次改完（`ui/tabs/types.ts`、`tabs-view.vue`、shell tabbar、admin/home 的 preferences overrides 注释引用）。
3. **默认值直填**：`theme.uiStyle: 'chrome'`；`sidebar.width 224→236`、`sidebar.collapseWidth 60→72`；`tabbar.middleClickToClose: true`。
4. **偏好存储清理**：旧键 `mud:preferences:*` 中的 `tabbar.styleType` 无需迁移逻辑；未发布无存量，按未知字段自然忽略即可（如担心可在偏好初始化处显式剔除该键，属可选项）。
5. **默认品牌色冻结**：规范 §2.1 定稿 `#2563EB` 与现有 `tokens.css` 的 `--mud-color-primary: #1677ff` 二选一，须在阶段 1 冻结；只改品牌预设第一项，组件零改动。

## 4. 分阶段任务

### 阶段 1：偏好地基 + Token/桥接层

**目标**：`<html data-ui-style>` 下发链路打通；4 套圆角/阴影 Token 就位；antdv 基础原子（按钮/输入/Select/Modal/Drawer/Table/Pagination/Menu/Tag/Switch）随风格变化。

| # | 文件 | 改动 |
| --- | --- | --- |
| 1.1 | `packages/core/src/preferences/types.ts` | 新增导出 `UiStyleType = 'brisk' \| 'card' \| 'chrome' \| 'plain'`；`ThemePreferences` 增 `uiStyle: UiStyleType`；删 `styleType` |
| 1.2 | `packages/core/src/preferences/config.ts` | `theme.uiStyle: 'chrome'`；对齐 `sidebar.width=236`、`collapseWidth=72`、`middleClickToClose=true` |
| 1.3 | `packages/core/src/preferences/preferences-dom.ts` | 仿 `applyPlatformDataset` 新增 `applyUiStyle(preference)`，写 `document.documentElement.dataset.uiStyle` |
| 1.4 | `packages/core/src/preferences/preferences.ts` | `handleUpdates` 在 `theme` 变更时调用 `applyUiStyle`（现仅 `updateCSSVariables`，L270-283） |
| 1.5 | `packages/core/src/preferences/use-preferences.ts` | 导出 `uiStyle` computed 与 `setUiStyle(style)` |
| 1.6 | `packages/styles/src/ui-style/tokens.css`（新建） | 规范 §2.2 `--ui-*` 全表、§2.4 圆角/阴影族；`html[data-ui-style=...]` 覆写 + `html.dark[...]` 暗色覆写；含 `--ui-dlg-surf`（Brisk 弹层恢复白底）；`prefers-reduced-motion` 规则 |
| 1.7 | `packages/styles/src/ui-style/index.ts`（新建） | 按 tokens → antdv-bridge → shell → patterns 顺序聚合（后三者占位或本阶段先出 bridge 骨架） |
| 1.8 | `packages/styles/src/index.ts` | 追加引入 `./ui-style`（保持 `@mud/styles` 单一聚合入口；admin/home bootstrap 无需改） |
| 1.9 | `packages/styles/package.json` | exports 增 `./ui-style.css`；顺手修正 `.`/`./design` 两个失效 types 路径 |
| 1.10 | `packages/styles/src/antdv-next/index.css` 或新 `ui-style/antdv-bridge.css` | 基础原子 4 风格桥接（按钮高度/圆角、输入框背景边框、Modal/Drawer 表面、表格表头/hover、分页器），选择器挂 `html[data-ui-style]`；注意特异性需压过 cssinjs 注入 |
| 1.11 | `packages/ui/src/ui/theme/use-antdv-tokens.ts` | 按 `uiStyle` 派生 `borderRadius`（chrome 10 / plain 0 / card 9 / brisk 4），确保 ConfigProvider 注入值即正确（规避 CSS 与注入变量的优先级竞争） |
| 1.12 | `packages/foundation/src/i18n/langs/{zh-CN,en-US}/preferences.json` | 新增 `preferences.theme.uiStyle.{title,chrome,plain,card,brisk}` 等词条；删旧 `tabbar.styleType.*` |
| 1.13 | 品牌色冻结 | 若采用 `#2563EB`：改 `tokens.css` 预设首项并回归检查 `--ui-brand` 链 |
| 1.14 | `frontend/scripts` 体积基线 | `check:size` 需重录基线（预期增量 < 15KB，gzip 约 3~4KB，远低于 5% 阈值） |

**验收**：切换 4 风格后 `document.documentElement.dataset.uiStyle` 正确；按钮/输入/Modal/Drawer 圆角与边框随风格变化；深色下浮层（Teleport 到 body）同样命中；旧 `tabbar.styleType` key 与引用全仓清零；`pnpm check:i18n` / `check:i18n-namespaces` / `check:i18n-keys` 绿。

**风险隔离**：本阶段不改侧栏 DOM，唯一全局视觉变化是 antdv 圆角微变；`tabs-view.vue` 的 `styleType` prop 暂保留传入但值改读 `theme.uiStyle`（阶段 2 再彻底改造），避免跨阶段联动。

### 阶段 2：外壳（侧栏菜单 + 7 布局 + 顶栏 + 标签栏 + 偏好抽屉）

**目标**：设计规范 §3、§4、§5、§11.1 与验收 F-01/F-04/F-08/F-09/F-10/F-11 通过。

| # | 文件 | 改动 |
| --- | --- | --- |
| 2.1 | `packages/styles/src/ui-style/shell.css`（新建） | 侧栏 4 风格全套：Chrome 去树线（覆写 antd inline Menu `::before` 竖线 + 子项缩进对齐）、Plain 右蓝条实底矩形（`inset -3px 0`）、Card 独立白卡菜单 + 浅灰画布底、Brisk 左缘细蓝线 + 渐隐雾感；Logo 区 4 形态（含 Card 置顶圆角卡、Brisk 虚线分隔）；折叠态（72px）图标居中、隐藏指示块；分组标题 4 风格 |
| 2.2 | `packages/styles/src/ui-style/shell.css` | 顶栏 7 项挂件 4 风格差异（圆形按钮/直角描边/白卡/纯图标）；`.hd-pop`/`.tn-drop` 浮层规格 |
| 2.3 | `packages/shell/src/layouts/basic/layout.vue` | 按 §3.1 对齐栅格常量（236/72/80/220/196/188）；双列菜单无子菜单自动收起（`sidebarExtraVisible` 增加 `hasChildren` 判断，L177-207）；7 布局行为规则（Logo 位置、mixed 侧栏子树、full-content 展开按钮） |
| 2.4 | `packages/shell/src/layouts/basic/menu/*` | DOM/语义类补齐（`.mi.top/.mi.subg/.mi.leaf/.mtile` 映射到现有 antd Menu 结构的自定义 class），一级图标槽消费 `--mc`；手风琴与键盘交互按 §4.2 |
| 2.5 | `packages/shell/src/layouts/basic/header/header.vue` | 7 项顺序与视觉对齐（组件已存在，缺口补齐：风格快捷切换入口、通知面板三 Tab 与「全部已读」、命令面板细节） |
| 2.6 | `packages/shell/src/layouts/basic/tabbar/tabbar.vue` | `:style-type` 改绑 `theme.uiStyle`（L65）；新增「风格快捷切换」工具按钮（宽 272px 下拉，4 选项带全界面缩略图）；最大化还原浮动条（现仅隐藏 header+sidebar，需补浮动条与 Esc 退出） |
| 2.7 | `packages/ui/src/ui/tabs/**` | 去除 `v-if/v-else` 换组件与 watch styleType 重建（`use-tabs-drag.ts:134`、`use-tabs-view-scroll.ts:188`），保证切换风格不丢滚动位置/拖拽态；`tabs-chrome/tabs.vue` 激活底改 `var(--ui-tab-act-bg)` 实色，背景层 `z-index:-1` 且父级 `isolation: isolate`；4 风格数值按 §5.2.2 |
| 2.8 | `packages/shell/src/layouts/widgets/preferences/blocks/theme/ui-style.vue`（新建） | 2×2 全界面 SVG 缩略图卡片（缩略图须与真实侧栏一致：Chrome 圆点胶囊 / Plain 右蓝条 / Card 边框小卡 / Brisk 左线雾感）；选中蓝勾、点击不关抽屉 |
| 2.9 | `packages/shell/src/layouts/widgets/preferences/blocks/layout/tabbar.vue` | 移除「标签页风格」下拉，改说明文案「标签风格已并入全局界面风格」；保留 4 个开关 |
| 2.10 | 偏好抽屉容器 | 「重置偏好」覆盖 `theme.uiStyle → 'chrome'`，重置不关抽屉；交互约束：任何块更新不得给抽屉绑 `:key` |
| 2.11 | i18n | 外壳新增可见文案（风格名、说明）走 `t()`，core 命名空间；zh/en 同步 |

**验收**：§14.1 计算样式断言（Chrome 无树线、子项文字对齐 0px、Plain 右蓝条 -3px、Card 侧栏≠菜单底色、Brisk 融入画布、折叠图标中心差 < 3px）；F-01（换肤不丢筛选/勾选状态、抽屉不关）、F-04（双列自动收起）、F-05（手风琴与导航）、F-06~F-07（命令面板/锁屏/退出）、F-08~F-10（标签批量保护/最大化/中键）。

**风险**：`shell/layout.vue`、`menu.vue` 改造可能触碰 SFC 600 行预算，需拆子组件；Chrome 标签 SVG 背景层叠上下文需真机验证；菜单基于 antd，缩进/树线只能 CSS 覆写，禁止改 antd 内部结构。

### 阶段 3：列表页骨架 + 双视图卡片收口

**目标**：设计规范 §7、§8 与验收 F-11/F-12/F-20~F-22 通过。

| # | 文件 | 改动 |
| --- | --- | --- |
| 3.1 | `packages/styles/src/ui-style/patterns.css`（新建） | 列表页骨架语义类：`.mud-list-page/.filter-card/.list-head/.cnt-pill/.lt-desc/.table-wrap/.pager-bar` 4 风格规则（Plain 筛选卡与列表卡 -1px 拼接、Card 悬浮投影、Brisk 去框仅底线；表头/行/分页器 4 风格） |
| 3.2 | `packages/ui/src/ui/business/list-page/`（新建） | `ListPage.vue` + 筛选面板骨架，适配 VxeGrid `proxyConfig.ajax.query` 分页与 `#toolbar` slot 约定；标题去掉「列表」后缀、数量胶囊、`<1280px` 隐藏描述 |
| 3.3 | `admin/src/views/system/user/index.vue` 等 | 抽样接入新骨架（用户管理、`workflow/processDefinition`、`ai-knowledge/library`），验证后渐进推广；审计只读页（访问日志等）不显示「新增」 |
| 3.4 | `packages/ui/src/ui/business/entity-card/entity-card.vue` | meta 固定 4 行 + 空占位行、`margin-top: auto` 吸底、底部按钮高对比（禁浅灰）；同一网格轨道 `.ec-acts` 底边 y 差 = 0 |
| 3.5 | `packages/ui/src/ui/business/card-view-panel/card-view-panel.vue` | 新增列数 prop（3/4 列，`<1280` 降 3、`<1024` 降 2）替代 `auto-fill`；外层 `.cb-bar` 裸排工具栏 |
| 3.6 | `packages/ui/src/ui/grid/use-dual-view-list.ts` | 新增列数状态与持久化；**卡片勾选回推 `selectedKeys`**（现仅切走时单向快照，L376-416）；切视图页码归 1、`pageSize` 按视图默认（卡片 6 / 表格 8~10） |
| 3.7 | `packages/ui/src/ui/business/view-mode-switch/view-mode-switch.vue` | Segmented 4 风格化（样式层）；AI 模型页默认 `viewMode='card'` |
| 3.8 | `admin/src/views/ai/model/*` | 三类模型色（Chat 蓝 / Embedding 紫 / Rerank 琥珀，Brisk/Plain 去光晕）；统一 `isDefault` 判定（合并 `'Y'` 与 `YesNo.Yes` 两处不一致）；默认保护收口（停用/单删/批量删除整批拦截/设为默认/测试 loading）；新增回写首行插入、计数 +1 |
| 3.9 | 单测 | `entity-card.test.ts` / `card-view-panel.test.ts` 增等高、4 行去重、跨视图选中还原、页码归 1 断言 |

**验收**：F-11（合并页头、1200px 描述隐藏）、F-12（审计只读页）、F-20~F-22（默认保护/设为默认与测试/卡片等高与双视图共享）。

**风险**：骨架强推全部列表页会显著扩大 diff，本阶段只接入 3 个样板页；卡片勾选回推涉及 `use-dual-view-list` 状态模型变更，需同步改所有使用方（grep `useDualViewList` 确认影响面）。

### 阶段 4：统一 Dialog/Drawer + CRUD 收口 + 全量门禁

**目标**：设计规范 §9、§10、§14 全量通过；核心 CRUD 页弹层体验统一。

| # | 文件 | 改动 |
| --- | --- | --- |
| 4.1 | `packages/ui/src/ui/popup/form-dialog/`（新建） | 基于 `VbenModal` 封装标准表单 Dialog：两列栅格、内 Tab（`v-show` 保草稿）、底部操作条、确认/详情模式、焦点圈定与归还、Esc 分层栈、Ctrl/Cmd+Enter 提交；`use-form-draft.ts` 统一草稿源；「风格预览条」由 props 注入（共享包禁读 `import.meta.env`） |
| 4.2 | `packages/ui/src/ui/popup/biz-drawer/`（新建） | 基于 `VbenDrawer` 封装：方向/宽度（420/520/680）/模态切换、上下方向铺满全宽、非模态 `pointer-events:none` 遮罩、草稿跨 Tab/跨风格保留、「转为对话框」传草稿互转 |
| 4.3 | admin CRUD 收口 | `system/user/user-modal.vue`、`workflow/processDefinition/process-definition-modal.vue`、`ai/model/ai-model-drawer.vue` 等接入新容器；统一选型：≤8 字段走 Dialog、多分组/Tab 走 Drawer |
| 4.4 | 无障碍 | 图标按钮 `aria-label`（i18n）、`role="dialog"`/`aria-modal`、`:focus-visible` 焦点环、对比度抽查（重点：深色 Brisk 下划线输入框、Card 深色边框） |
| 4.5 | 单测 | `preferences.test.ts` 增 uiStyle 写入/持久化/重置；`use-dual-view-list` 增列数/选中/分页断言；tabs 切换不重挂回归 |
| 4.6 | 全量门禁 | `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿；合并前 `pnpm gate`（按仓库要求注入 HTTPS `VITE_API_BASE_URL`） |

**验收**：F-13~F-19（Dialog 草稿/编辑详情/删除确认/Drawer 换肤草稿/方向宽度非模态/转 Dialog/Esc 分层）；§14.3 无障碍清单逐项过。

## 5. 横切门禁与约束（每阶段适用）

| 门禁 | 本方案注意点 |
| --- | --- |
| `pnpm check:i18n` / `check:i18n-namespaces` / `check:i18n-keys` | 所有新增可见文案先写 zh-CN + en-US 语言包再引用；`ui`/`shell` 只引用 core 命名空间；菜单文案改动需同步后端种子 `I18nKey` |
| `pnpm check:boundaries` / `check:exports` | 「风格预览条」等环境开关走 props/provide-inject；`styles` 新增导出同步 `package.json` exports；APP 零引入 `ui-style` |
| `pnpm check:component-budgets` | 4 风格样式一律不进 SFC `<style>`；Dialog/Drawer 拆 `FormDialog.vue`/`FormDialogFooter.vue`/`use-form-draft.ts`；`layout.vue`/`menu.vue` 超预算需先拆 |
| `pnpm check:size` | 新增 CSS 预期 gzip 3~4KB，若超 5% 用 `--update` 重录基线并在 PR 说明 |
| `pnpm check:dict-hardcode` / `check:permissions` | 本方案不涉及新业务字典与权限码；模型类型/状态下拉继续走后端字典渲染 |
| 样式颜色约束 | PC 组件禁写死 hex（色板预设与风格特定阴影 rgba 除外），统一消费 `--ui-*` |
| 原型隔离 | 原型选择器 `.app[data-tstyle]` 不得照抄；`mobile.css` 不得引入 `ui-style/*`（有单测守护） |

## 6. 与原规范 PR 划分的映射及必要修订

| 原规范 | 本方案 | 主要修订 |
| --- | --- | --- |
| PR-1 偏好模型 + Token 桥接 | 阶段 1 | 取消 `tabbar.styleType` 迁移与 schema 校验条目（直删）；圆角桥接改走 `useAntdvNextTokens` 而非 CSS 覆写 `--ant-border-radius` |
| PR-2 外壳 | 阶段 2 | 顶栏 7 项为改造而非新建；最大化还原条为新增；偏好块落在 `blocks/theme/ui-style.vue` |
| PR-3 列表页 + 双视图 | 阶段 3 | 骨架需适配 VxeGrid 模式；只抽样接入 3 页；AI 模型页以收口既有实现为主 |
| PR-4 Dialog/Drawer | 阶段 4 | 基于 VbenModal/VbenDrawer 封装，不直包 antdv；CRUD 接入范围收敛为核心页 |

**建议同步回写原规范**：§1.2「迁移规则」与 §12.1 中「保留 `tabbar.styleType`」表述，加注「未发布口径：直接删除，不做迁移」，避免后续执行者按迁移方案施工；§2.1 品牌默认色二选一冻结后同步规范与 `config.ts`。

## 7. 里程碑与并行度

```mermaid
flowchart LR
    P1["阶段1 偏好+Token桥接"] --> P2["阶段2 外壳"]
    P1 --> P3["阶段3 列表+卡片"]
    P2 --> P4["阶段4 弹层+收口"]
    P3 --> P4
```

- 阶段 2 与阶段 3 可在阶段 1 合并后并行开发，但**合并顺序建议 1 → 2 → 3 → 4**（3 的菜单入口依赖 2 的偏好块）。
- 每个阶段独立一个 PR，PR 描述附带对应验收断言截图/实测值。
- 全量 `pnpm gate` 在阶段 4 收尾执行；阶段 1~3 至少跑 `pnpm lint && pnpm typecheck && pnpm test:unit`。

## 8. 关键风险汇总

1. **`--ant-*` 注入优先级**：ConfigProvider cssVar 在运行时注入 `:root`，静态 CSS 同变量覆写可能被盖；圆角已改走 token 派生，其余 `--ui-brand: var(--ant-color-primary)` 走 fallback 链不受影响。
2. **tabs-view 切换重挂**：现有 v-if/v-else + watch 重建，若不改造则 F-01 必红；列为阶段 2 硬性前置。
3. **Chrome 标签 SVG 接缝**：激活底必须 `color-mix` 不透明实色，背景层 `z-index:-1` 需父级 `isolation:isolate`，否则文字被盖或接缝出现双线。
4. **组件预算**：外壳与弹层是大文件重灾区，拆分方案在任务表中已预留。
5. **体积基线**：`check:size` 需重录一次，属预期内变更。
6. **AI 模型页 `isDefault` 判定不一致**：属既存缺陷，借本次重构统一，避免规则文档与实现两处口径。
