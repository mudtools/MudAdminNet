# 管理端与业务端前端底座统一及业务端完善方案

| 项目 | 内容 |
| -------- | -------------------------------------------------------------------------------------------------------------------------- |
| 文档版本 | v1.7（2026-11-28，全量复核 P0~P2、修复认证/工作流/共享组件缺陷并回填验证证据，见 §13）                                     |
| 文档定位 | `docs/frontend-split-implementation-plan.md` F0~F4 之后的增量收敛方案（记为 F5），只解决「同一底座、不同菜单」未闭环的部分 |
| 适用约束 | 不新增应用、不引入微前端/iframe 套壳、不推翻 9 包决策；所有共享能力以子路径出口扩展 |
| 依据 | 本仓库前端源码核验；`docs/frontend-split-implementation-plan.md` §2.3 / §5.2；`docs/frontend-form-ui-consistency-plan.md` |
| 读者 | 前端工程师、系统架构师、测试、产品 |

---

## 0. 评审结论摘要

1. **Layout 已经是同一套**：`admin` 与 `home` 都通过 `createShell`（`packages/shell/src/context.ts`）挂载 `BasicLayout`，差异来自「外壳内部」而非骨架。
2. **真正未统一的是四层**：主题 Token 装配、业务组件层、Shell 配套页面（通知/锁屏/个人中心/菜单生成）、Vite 工程链。四项都可以在现有 9 包架构内收敛，**不需要新增包**。
3. **业务端的「原生感」有明确技术根因**：`home/src/app.vue` 没有把 `preferences.theme` 的种子色注入 antd（无 `useAntdvNextTokens` / 无 dark、compact algorithm），因此两端 `--ant-*` 变量不同；`home` 也没有 `@mud/ui/business` 可用，页面只能直接写 `antdv-next` 组件。这两点是主因，其余是配套缺失。
4. **建议分三阶段**：P0（皮肤与外壳，1~~2 人日，收益最大）→ P1（业务件下沉与页面改造，3~~5 人日）→ P2（表格/路由/个人中心深化，按需）。P0 完成即可消除「像两个系统」的观感。

---

## 1. 现状核验（已核实事实）

### 1.1 已共享的能力

| 能力 | 落点 | 证据 |
| ----------------------------- | -------------------------------------------------- | ------------------------------------------------------------------------ |
| Layout 骨架与依赖注入 | `@mud/shell` `createShell` | `packages/shell/src/context.ts`、两端 `src/layouts/shell.ts` |
| 认证页外壳 | `AuthPageLayout` | `packages/shell/src/layouts/authentication`、两端 `src/layouts/auth.vue` |
| 偏好运行时 | `@mud/core/preferences` | `packages/core/src/preferences/config.ts` |
| 设计 Token 与 Tailwind 语义色 | `@mud/styles` | `packages/styles/src/design/theme.css`（`--color-*` ← `--ant-*`） |
| 样式入口 | `import '@mud/styles'` + `'@mud/styles/antdv.css'` | `admin/src/bootstrap.ts`、`home/src/bootstrap.ts` |
| 会话/请求/存储命名空间 | `@mud/core`、`@mud/contracts` | 两端 `runtime.ts` |
| Store 工厂 | `@mud/stores` | `createAccessStore/createTabbarStore/createDictStore...` |

### 1.2 未统一的能力（差距清单）

| # | 能力 | admin | home | 影响 |
| --- | --------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ------------------------------------------------------------------------------------------------------ | ----------------------------------------------------------------------------------------- |
| 1 | antd 主题装配 | `useAntdvNextTokens()` + dark/compact algorithm + `cssVar` + `hashed:false` + `Form.itemMarginBottom`（`admin/src/app.vue`、`admin/src/hooks/use-antdv-next-tokens.ts`） | 只有 `cssVar`/`hashed:false`，无 token、无 algorithm（`home/src/app.vue`） | 两端主色/圆角/暗色不一致，`themeToggle` 在 home 无效 |
| 2 | 业务组件层 | `admin/src/components`：`Page`、`SearchForm`、`VxeGrid` 封装、`ExportButton`、`DeptTreeSelect`、`DictTag`、`TimeZoneSelect`、`UserInfoCell`、`Upload`、`Cropper` 等 | 无；页面直接 `import { Card, Button, Tag } from 'antdv-next'` | home 页面手写样式，交互规范与管理端不一致 |
| 3 | 共享 UI 出口 | `@mud/ui` 实际只有 `.`/`adapter`/`kit`/`layout`/`menu`/`popup`/`tabs`/`icons`/`locales`/`default-avatar` | 仅使用 `@mud/ui/locales` | 拆分文档要求的 `./business` 未落地 |
| 4 | Vite 工程链 | `@vben/vite-config` 的 `defineConfig`，含 `tailwindReference`、`injectAppLoading`、`html/metadata`、统一 `codeSplitting` | 裸 `vite` + `Vue()` + `tailwindcss()`（`home/vite.config.ts`） | home 的 SFC `<style>` 不能用 `@apply`（Tailwind v4 需 `@reference`），首屏/分包策略不一致 |
| 5 | Header 能力 | 通知、锁屏、用户下拉、版本检测、偏好抽屉全部接好（`admin/src/layouts/basic.vue`） | 仅 `user-dropdown` 与 `logo-text`；`preferences.widget.notification` 为 true 但无 `#notification` 实现 | 业务端头部缺失，且存在空插槽 |
| 6 | 权限/指令/全局组件 | `registerAccessDirective`、`v-loading`、`AButton`/`ActionButton` | 无 | 业务端无法按权限码控制按钮，后续业务页会重复造轮子 |
| 7 | 菜单/路由生成 | `admin/src/router/access.ts` | `home/src/router/access.ts` 另写一份（已做 domain 过滤） | 双份实现，修复需改两处 |
| 8 | 认证/个人中心/403/404 | `admin/src/views/_core/{authentication,profile,fallback}` | `home/src/views/_core/{authentication,fallback}`、`home/src/views/profile` | 页面样式与交互各自演进 |
| 9 | 列表页表格 | vxe-table（`vxe-vendor` 独立 chunk） | `@mud/workflow/views` 用 antd Table（`packages/workflow/package.json` 无 vxe） | 业务端列表与治理端列表视觉不统一 |
| 10 | 偏好收敛 | 打开偏好多数组件 | 关闭 `enablePreferences`、`globalSearch`、`lockScreen`、`fullscreen`、`languageToggle` | 业务端无法调整主题/布局 |

> 量化参考：`admin` 现有测试 306 项、`home` 56 项（见拆分方案 F2 验证记录）；`home` 对 `@mud/ui` 的引用只有 `locales`；`home` 的 `@apply` 使用为 0，`admin` 为 3 处。这些是第 2、3 项差距的直接证据。

### 1.3 门禁约束（方案必须遵守）

| 脚本 | 约束 | 对本方案的影响 |
| ------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------- |
| `scripts/check-boundaries.mjs` | 共享包出口必须在 `package.json` 的 `exports` 声明；共享包禁止 `import.meta.env` 与 `@/`；应用之间禁止互引；共享包依赖必须声明；Owner 依赖禁止成环 | 新增 `./business`、`./theme`、`./grid` 必须登记 exports；业务件下沉时不能保留 `@/` 引用 |
| `scripts/check-duplicates.mjs` | 重复源码、重复 `defineOptions name`、重复 barrel 均失败 | 不允许「复制后改色」，必须移动；`admin` 只保留薄转发壳 |
| `scripts/check-artifacts.mjs` | `biz` 已断言不含设计器/治理页 marker | 新增依赖需确认不会把 `vxe-vendor`、`form-create-render`、`chart-vendor` 带进 biz |
| `scripts/check-size.mjs` + `scripts/size-baseline.json` | 体积超基线 5% 失败（biz 首屏基线 145593 gzip / 总量 791906） | P0 后若体积变化，需一次性重录基线并在文档留理由 |
| `scripts/check-api-drift.mjs`                           | OpenAPI/类型漂移                                                                                                                                  | 前端 API 类型不得漂移；v1.6 同步收窄 biz 客户端登录能力种子，需补跑后端契约与种子测试   |

---

## 2. 目标架构

### 2.1 分层与出口

```text
@mud/styles                唯一 Token 真相源（--ant-* → @theme 语义色）
      │
@mud/ui/kit                基础件：Button/Icon/Avatar/Scrollbar/Segmented/Tooltip/Loading/BackTop/Logo
@mud/ui/theme              主题装配：MudThemeProvider（ConfigProvider + token + algorithm + cssVar）
@mud/ui/business           业务件：Page/SearchForm/StatCard/DescriptionsCard/AppCard/ActionButton/
                           ExportButton/DictTag/DeptTreeSelect/FormLabelCol/表单基础控件
@mud/ui/grid               数据表格：VxeGrid 封装 + useTableQuery（可选出口，重依赖）
      │
@mud/shell                 布局 + 菜单/路由生成 + 认证页外壳 + 个人中心骨架 + 403/404 + 通知/锁屏 widgets
      │
admin / home               只提供：clientId、namespace、菜单 domain、视图注册表、业务 API、页面内容
```

### 2.2 包职责调整表

| 包/出口 | 现状 | 目标 | 备注 |
| ---------------------- | ---------------------- | ----------------------------------------------------- | ------------------------------------------------------------------ |
| `@mud/ui/theme` | 不存在 | 新增 | 依赖 `@mud/core/preferences`、`antdv-next`；不读 `import.meta.env` |
| `@mud/ui/business` | 不存在 | 新增第一批业务件 | 不依赖 vxe-table / echarts / form-create |
| `@mud/ui/grid` | 不存在 | 新增（P2 可选） | 依赖 `vxe-table`、`vxe-pc-ui`、`@mud/foundation`；仅治理端使用 |
| `@mud/shell/widgets` | 仅有布局自带 widgets | 增加通知/锁屏/用户下拉/版本检测 | 数据通过 props/store 注入，不依赖应用 API |
| `@mud/shell`（路由） | 无 | P2 增加 `generateAccess` 参数化实现 | 应用注入 `getRouters`、`domain`、视图注册表 |
| `admin/src/components` | 全部业务件与治理件混放 | 只保留治理专属件（`access`、`DeptTree` 等）+ 薄转发壳 | 转发壳只 `export ... from '@mud/ui/business'` |
| `home` | 无组件层、无 styles | 页面仅组合 `@mud/ui/business` 与 antdv 原子组件 | 不复制 admin 组件 |

### 2.3 允许保留的差异（产品白名单）

以下差异**属于产品定位，不视为底座分叉**，允许通过应用侧覆盖实现：

- 菜单树、首页内容、应用卡片数据、消息/待办数据源；
- `app.name`、`logo`、`app.defaultHomePath`、`app.locale`、`loginExpiredMode`；
- `tabbar.enable`（业务端可关闭）、`navigation.split`、`widget.lockScreen`、`widget.globalSearch`、`widget.fullscreen`、`widget.languageToggle`；
- 业务端表格选型（antd Table，不强制 vxe）。

以下**禁止**在应用侧覆盖（必须由 `@mud/core/preferences` 的默认值决定）：

- `theme.colorPrimary`、`colorSuccess`、`colorWarning`、`colorError`、`borderRadius`；
- `theme.mode` 的可用取值（允许 `light/auto/dark`，但不允许写死 light 导致切换失效）。

---

## 3. 关键机制设计

### 3.1 主题唯一装配：`MudThemeProvider`

新增 `packages/ui/src/ui/theme/`：

| 文件 | 职责 |
| --------------------- | --------------------------------------------------------------------------------- |
| `theme-provider.vue` | 读取 `preferences`，组装 `ConfigProvider` 的 `theme`，渲染 `App` 容器与默认 slot |
| `use-antdv-tokens.ts` | 从 `admin/src/hooks/use-antdv-next-tokens.ts` 迁移，改为 `@mud/ui/theme` 内部实现 |
| `types.ts` | `MudThemeProviderProps`（`locale?`、`messageMaxCount?`） |
| `index.ts` | 出口 |

约定：

1. `theme = { algorithm, token, components: { Form: { itemMarginBottom: 16 } }, cssVar: { key: 'ant' }, hashed: false }`，与 `admin/src/app.vue` 当前行为逐项对齐（含 `zIndexPopupBase: 2000`）。
2. `algorithm` 由 `isDark` 与 `preferences.app.compact` 推导，业务端也自动获得暗色/紧凑能力。
3. `locale` 由应用传入（两端已各自维护 `antdLocale`），Provider 不读应用 settings。
4. `App` 的 `message.maxCount` 默认 1（与 admin 一致），可通过 props 覆盖。
5. 两端 `src/app.vue` 统一收敛为：

```vue
<MudThemeProvider :locale="antdLocale">
  <RouterView />
</MudThemeProvider>
```

（`admin` 的 `PopupContext`、全局 `Spin` 继续放在 Provider 内部的应用层；`home` 的 `WorkflowProvider` 保持在外层或内层均可，但不得绕过 Provider。）

### 3.2 偏好基线共享与覆盖白名单

- 基线唯一来源：`packages/core/src/preferences/config.ts` 的 `defaultPreferences`（`colorPrimary = brandTokens.primary`、`borderRadius = 6`、`theme.mode = 'auto'`）。
- 应用覆盖只允许 `app/logo/tabbar/navigation/widget/theme.mode` 中与产品相关的字段；`theme` 的种子色与圆角不再在应用 `preferences.ts` 中重复声明。
- `admin/src/preferences.ts` 中重复的 `colorPrimary/#1476ff` 等五项应与默认值合并去重，避免双源。
- 落地校验（建议在 P1 加入）：`@mud/core/preferences` 的 `initPreferences` 在 DEV 下检测 `overrides.theme` 是否包含种子色，若包含则 `console.warn`；并补一条单测断言「应用 overrides 不改变种子色」。

### 3.3 业务件分层与表格策略

**Level 1（`@mud/ui/business`，无重依赖）**

| 组件/能力 | 来源 | 迁移改造点 |
| ------------------------------------------------- | -------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Page` | `admin/src/components/page` | 已只依赖 `@mud/foundation` 的 `cn` 与 CSS 变量，直接移动 |
| `SearchForm` + `SearchButtonGroup` + `OptionsTag` | `admin/src/components/table` | `@/locales` → `@mud/ui/locales`；`@/utils/dict` → `@mud/stores` 的 dict store；`tableSeachClass` 从 grid 上移到 business（**禁止 business → grid 反向依赖**） |
| `StatCard` | `admin/src/views/dashboard/analytics/components/stat-card.vue` | 去掉业务字段，改为 props |
| `DescriptionsCard` | 由 home/profile 与 admin/user 详情页抽象 | 使用 antd `Descriptions` + `Page` 外壳 |
| `AppCard` | `home/src/views/dashboard` 的应用卡片 | 抽出为通用卡片（标题/描述/操作区/禁用态） |
| `ActionButton` | `admin/src/components/global/button.ts` | 随全局组件注册下沉 |
| `ExportButton` | `admin/src/components/export-button` | 依赖 `@mud/foundation` 下载工具，可直接移动 |
| `DictTag` | `admin/src/components/dict` | 依赖 `@mud/stores` dict；与 `@/utils/dict` 解耦 |
| `DeptTreeSelect` | `admin/src/components/dept-tree-select` | 改为 props 注入数据加载函数，避免 `@/api` |
| `FormInput/FormInputNumber/FormSelect` | `admin/src/components/global/form.ts` | 直接移动（目标 `business/form-controls`）；供 `SearchForm` 内部使用 |
| `FORM_LABEL_COL` / `formLabelCol(px)` | 已在 `@mud/foundation` | 无需迁移；业务件内直接从 `@mud/foundation` 引用，避免复制常量 |
| `JsonPreview` | `admin/src/components/json-preview` | 依赖 `vue-json-pretty`，若无业务端需求可留在 admin 或放独立子路径 |

**Level 2（`@mud/ui/grid`，重依赖，仅治理端）**

- 迁移 `admin/src/components/vxe-table`（`index.ts`、`init.ts`、`use-table-query.ts`、`style.css`、`checkbox.css`）。
- `tableSeachClass` 迁至 `business`，`grid` 从 `business` 引用，保证依赖方向为 `grid → business`。
- 业务端默认**不使用** `grid`；业务端列表（`@mud/workflow/views`、home 自建页）统一用 `Page` + `SearchForm` + antd Table 的「外壳统一、表格实现允许不同」策略。这样既统一观感，又不让 biz 产物引入 vxe/echarts。

### 3.4 Shell 扩展：把「头部能力」变成可复用组件

新增 `packages/shell/src/layouts/widgets/` 下的：

| 组件 | 迁移来源 | 数据契约（props / 依赖） |
| -------------------------------- | ----------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Notification` | `admin/src/layouts/widgets/notification` | `notifications`、`tabList`、`currentTab`、`keepOpen`；事件 `click`、`makeAll`；i18n 改用 `@mud/ui/locales` 的 `useI18n` |
| `LockScreen` + `LockScreenModal` | `admin/src/layouts/widgets/lock-screen` | `avatar`、`userName`；事件 `toLogin`、`unlock`；access store 改用 `useShell().useAccessStore()` |
| `UserDropdown` | `admin/src/layouts/widgets/user-dropdown` | `avatar`、`text`、`description`、`tagText`、`menus`（含 `handler/icon/text`）；事件 `logout`、`clearPreferencesAndLogout`；`usePreferences` 改用 `@mud/core/preferences`，access store 走 `useShell()`，原有的 `window.modal` 需在 shell 包内补类型声明 |
| `CheckUpdates`（可选） | `admin/src/layouts/widgets/check-updates` | 依赖 `@/utils/check-update` 与应用 API，**暂不迁移**，留在 admin |

> `NotificationPreviewModal` **不是**可下沉的 widget：它由 `admin/src/utils/mitt/notification` + `useNotification` 提供，属于管理端消息中心联动逻辑，留在 admin。

`BasicLayout` 已支持 `#notification`、`#lock-screen`、`#user-dropdown`、`header-left-*`、`header-right-*` 插槽（`packages/shell/src/layouts/basic/header/header.vue`），本次只需：

1. 把上述组件从 admin 移到 shell 并在 `packages/shell/src/index.ts` 与 `./widgets` 出口导出；
2. `home/src/layouts/basic.vue` 补齐 `#notification` 与 `#lock-screen`，并复用 `UserDropdown`（不再用内联 `Space` + 两个链接按钮）；
3. `createShell` 依赖签名保持不变（不改必填依赖），避免两端再次改装配。

### 3.5 菜单与路由：同一套生成器，不同 domain

`home` 的 `generateAccess` 已实现「按 `BIZ_DOMAIN` 过滤 + 组件注册表解析」，`admin` 有一份同构实现。目标（P2）：

- 新增 `packages/shell/src/router/generate-access.ts`，签名为：

```ts
interface GenerateAccessOptions {
  router: Router;
  routes: RouteRecordRaw[];
  domain: string;
  menuProvider: () => Promise<BizMenu[]>;
  viewRegistry: Record<string, () => Promise<Component>>;
  localPages?: Record<string, () => Promise<Component>>;
  homeMenu?: MenuRecordRaw;            // 业务端工作台等固定入口
  resolveQuery?: (q?: string) => Record<string, unknown> | undefined;
  onMissingComponent?: (component: string) => void;
}
```

- 应用侧只保留「domain 常量 + 视图注册表 + getRouters 注入」三件事；
- 服务端仍是菜单真相源（`domain/businessAppId/mobile` 过滤），前端不做安全边界；
- 约束：`shell` 不 import 应用 API，`check-boundaries` 天然保证。

### 3.6 工程链统一

**推荐方案 A（一步到位，与 admin 同链）**

`home/vite.config.ts` 改为使用 `@vben/vite-config` 的 `defineConfig`：

```ts
import { resolve } from "node:path";

import { defineConfig } from "@vben/vite-config";

export default defineConfig(async () => ({
  application: {
    tailwindReference: "@mud/styles/design/theme.css",
    injectGlobalScss: false,      // home 无 src/styles/global，必须关闭
    vxeTableLazyImport: false,    // 业务端不引 vxe
    extraAppConfig: false,        // home 不消费 window._VBEN_ADMIN_PRO_APP_CONF_
    archiver: false,
    license: false,
    print: false,
    html: true,
    i18n: true,
    injectAppLoading: true,
    injectMetadata: true,
  },
  vite: {
    resolve: {
      alias: {
        "@": resolve(import.meta.dirname, "src"),
        crypto: resolve(
          import.meta.dirname,
          "../internal/vite-config/src/shims/crypto.ts",
        ),
      },
    },
    // 端口/基址由 .env 的 VITE_PORT、VITE_BASE 提供
    server: {
      proxy: {
        // 必须保留 rewrite：home 运行时 apiBaseUrl 为 /dev-api，
        // 代理需剥离前缀后再转发给后端，否则请求落到 /dev-api/... 会 404
        "/dev-api": {
          changeOrigin: true,
          rewrite: (path) => path.replace(/^\/dev-api/, ""),
          target: "http://127.0.0.1:5000",
          ws: true,
        },
      },
    },
  },
}));
```

配套（**顺序敏感**：`defineApplicationConfig` 用 `...envConfig` 覆盖默认值，env 缺失时 `injectAppLoading/devtools/archiver` 会被解析为 `false`）：

- 新增 `home/.env`（当前不存在）：`VITE_APP_TITLE=MudAdmin 业务工作台`、`VITE_PORT=5667`、`VITE_INJECT_APP_LOADING=true`、`VITE_DEVTOOLS=false`；**不要**把 `.env.development` 里的 RSA 开发密钥搬进 `.env`；
- `home/.env.development` 增加 `VITE_BASE=/`，`home/.env.production` 增加 `VITE_BASE=/biz/`；
- `home/package.json` devDependencies 增加 `@vben/vite-config: workspace:*`（应用引用 workspace 包需显式声明，否则 pnpm 无法解析）。

**备选方案 B（最小改动）**

- 在 `internal/vite-config/src/index.ts` 增加导出 `viteTailwindReferencePlugin`；
- `home/vite.config.ts` 手动引入该插件并保留裸 Vite。

取舍：方案 B 只解锁 `@apply`，biz 的分包/首屏策略仍与 admin 不一致；方案 A 会让 biz 首次进入统一 `codeSplitting`，**需要重录体积基线**。建议直接采用 A，并在 P0 中把基线更新作为显式验收项。

### 3.7 认证页/个人中心/403/404（P2 可选）

- 认证页：`@mud/shell` 已有 `AuthPageLayout`（含 `form.vue` 容器）。建议只共享「视觉与表单骨架」，登录流程（验证码、入口配置、票据、社交登录）仍由应用注入，不强行合并两端流程。
- 个人中心：admin 的 `_core/profile` 由 6+ 个子组件构成，且依赖 `@/api`（资料、绑定、在线设备、安全设置）。建议定义 `ProfileProvider` 接口（`loadProfile/updateProfile/listBindings/unbind/listDevices/revokeDevice/changePassword`），页面骨架放 `@mud/shell/profile`，两端注入各自实现；home 先接「基本资料 + 绑定」，设备/安全设置后续补齐。
- 403/404：把 admin 的 `fallback` 组件与 home 的 fallback 合并到 `@mud/shell`，两端路由直接指向 shell 出口。

---

## 4. 文件级改造清单

### 4.1 新增文件

| 路径 | 说明 |
| ------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------- |
| `frontend/packages/ui/src/ui/theme/theme-provider.vue` | 主题 Provider |
| `frontend/packages/ui/src/ui/theme/theme.ts` | 纯函数 `createAntdvTheme`（algorithm + token 组装，便于单测） |
| `frontend/packages/ui/src/ui/theme/use-antdv-tokens.ts` | seed token 组装（自 admin 迁移，改用 `@mud/core/preferences`） |
| `frontend/packages/ui/src/ui/theme/types.ts` | Props 类型 |
| `frontend/packages/ui/src/ui/theme/index.ts` | 出口 |
| `frontend/packages/ui/src/ui/loading/*` | `registerLoadingDirective`、`Loading`、`Spinner`（自 `admin/src/components/loading` 迁移） |
| `frontend/packages/shell/src/access/*` | `registerAccessDirective`、`AccessControl`、`useAccess`（自 `admin/src/components/access` 迁移，store 走 `useShell()`） |
| `frontend/packages/ui/src/ui/business/page/*` | 自 `admin/src/components/page` 迁移 |
| `frontend/packages/ui/src/ui/business/search-form/*` | 自 `admin/src/components/table` 迁移并解耦 |
| `frontend/packages/ui/src/ui/business/{stat-card,descriptions-card,app-card,action-button,export-button,dict-tag,dept-tree-select,form-controls}` | 业务件 |
| `frontend/packages/ui/src/ui/grid/*` | 自 `admin/src/components/vxe-table` 迁移（P2） |
| `frontend/packages/shell/src/layouts/widgets/notification/*` | 自 admin 迁移 |
| `frontend/packages/shell/src/layouts/widgets/lock-screen/*` | 自 admin 迁移 |
| `frontend/packages/shell/src/layouts/widgets/user-dropdown/*` | 自 admin 迁移 |
| `frontend/packages/shell/src/router/generate-access.ts` | 参数化菜单/路由生成（P2） |

### 4.2 修改文件

| 路径 | 改动 |
| -------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `frontend/packages/ui/package.json` | `exports` 增加 `./theme`、`./business`、`./grid`、`./loading`；重型/独立子路径按需追加 `./business/json-preview`、`./business/upload`；`dependencies` 按需增加 `vxe-table`、`vxe-pc-ui`（grid 专用） |
| `frontend/packages/shell/package.json` | `exports` 增加 `./access`（widgets 出口已存在，仅追加组件） |
| `frontend/packages/ui/src/index.ts` | 增加 `theme/business` 的 re-export（grid 不放入主出口，保持按需） |
| `frontend/packages/shell/src/index.ts` | 增加通知/锁屏/用户下拉导出 |
| `frontend/admin/src/app.vue` | 改为 `MudThemeProvider`，保留 `PopupContext`/全局 `Spin` |
| `frontend/home/src/app.vue` | 改为 `MudThemeProvider` + `WorkflowProvider` |
| `frontend/admin/src/preferences.ts` | 删除重复的 `theme` 种子色声明，只留产品差异 |
| `frontend/home/src/preferences.ts` | 打开 `enablePreferences`；`theme.mode` 不写死为 light；补齐 `widget` 可选项 |
| `frontend/home/src/bootstrap.ts` | 增加 `registerAccessDirective`、`registerLoadingDirective`、`setupGlobalComponent` |
| `frontend/home/src/layouts/basic.vue` | 补 `#notification`、`#lock-screen`、复用 `UserDropdown` |
| `frontend/home/vite.config.ts` | 按 §3.6 方案 A 改造（或方案 B） |
| `frontend/home/.env`（新增）与 `.env.development`、`.env.production` | 两份 env 当前均无 `VITE_BASE`/`VITE_PORT`；新增 `.env` 放公共项，development 设 `VITE_BASE=/`，production 设 `VITE_BASE=/biz/` |
| `frontend/home/package.json` | 增加 `@vben/vite-config`（方案 A） |
| `frontend/admin/src/components/index.ts` | 改为从 `@mud/ui/business` 转发（保留薄壳，减少页面改动） |
| `frontend/admin/src/views/**`（分批次） | 仅在需要时把 import 从 `@/components` 改为 `@mud/ui/business`；第一阶段可不改 |
| `frontend/scripts/size-baseline.json` | 方案 A 合入后重录基线 |
| `frontend/scripts/check-artifacts.mjs` | 增加 biz 对 `vxe-vendor`、`chart-vendor` 的禁止（若业务端确认不需要） |

### 4.3 admin 组件去向对照

| admin 现有组件 | 去向 | 是否留在 admin |
| ----------------------------- | --------------------------------------------------------------------------------- | -------------- |
| `page` | `@mud/ui/business`（统一出口） | 否（转发） |
| `table`（SearchForm） | `@mud/ui/business`（统一出口） | 否（转发） |
| `vxe-table` | `@mud/ui/grid` | 否（转发） |
| `export-button` | `@mud/ui/business` | 否 |
| `dept-tree-select` | `@mud/ui/business` | 否 |
| `dict` | `@mud/ui/business` | 否 |
| `time-zone-select` | `@mud/ui/business` | 否 |
| `user-info-cell` | `@mud/ui/business` | 否 |
| `json-preview` | `@mud/ui/business/json-preview`（独立子路径，避免统一出口带入 `vue-json-pretty`） | 否 |
| `upload` / `cropper` | `@mud/ui/business/upload`（独立子路径） | 否 |
| `access` | `@mud/ui/access`（或 shell） | 否 |
| `loading` | `@mud/ui/kit` | 否 |
| `fallback` | `@mud/shell`（P2） | 否 |
| `global/api-switch` | 治理专属 | 是 |
| `views/system/*` 内的业务组件 | 治理专属 | 是 |

> 迁移顺序建议按「无重依赖、被复用最多」优先：`Page` → `SearchForm` → `StatCard/AppCard` → `ExportButton/DictTag/DeptTreeSelect` → `Upload/Cropper` → `Grid`。

---

## 5. 分阶段实施

### 5.1 P0：皮肤与外壳统一（预计 1~2 人日）

| 任务 | 内容 | 验收 |
| ---- | ---------------------------------------------------------------------------------- | ------------------------------------------------------------- |
| P0-1 | 新增 `@mud/ui/theme`，迁移 `useAntdvNextTokens` 与 `ConfigProvider` 配置 | 单测覆盖 token 计算与 dark/compact 分支 |
| P0-2 | 两端 `app.vue` 切换为 `MudThemeProvider` | 两端 DOM 上 `--ant-color-primary`、`--ant-border-radius` 一致 |
| P0-3 | 偏好收敛：home 打开 `enablePreferences`；`theme.mode` 不写死；admin 删除重复种子色 | 两端暗色切换、紧凑模式、圆角一致 |
| P0-4 | home `bootstrap.ts` 补指令与全局组件 | home 页面可用 `v-access`、`v-loading` |
| P0-5 | 通知/锁屏/用户下拉下沉 `@mud/shell/widgets` 并在 home 接线 | home 头部通知角标、预览、锁屏、用户菜单可用 |
| P0-6 | home Vite 接入 `tailwindReference`（方案 A 或 B） | home 某页面 SFC style 中 `@apply bg-card` 编译通过 |
| P0-7 | 重跑门禁，必要时更新 `size-baseline.json` | `pnpm gate` 通过；体积变化记录在案 |

**P0 退出条件**：同一账号分别在 `admin` 与 `home` 登录，主题变量、暗色、圆角、主色、组件留白一致；home 头部能力与管理端同源；`pnpm gate` 全绿。

### 5.2 P1：业务件下沉与页面改造（预计 3~5 人日）

| 任务 | 内容 | 验收 |
| ---- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------- |
| P1-1 | 新增 `@mud/ui/business` 第一批（`Page`、`SearchForm`、`StatCard`、`DescriptionsCard`、`AppCard`、`ActionButton`、`ExportButton`、`DictTag`、`DeptTreeSelect`；表单标签常量从 `@mud/foundation` re-export） | 组件单测；`check-boundaries`/`check:dup` 通过 |
| P1-2 | admin 组件改为薄转发，页面 import 保持兼容 | admin 306 项测试通过 |
| P1-3 | home 工作台/消息/个人中心改用 `Page` + 共享卡片/统计/描述组件 | 页面无内联手写卡片样式；截图与管理端同规范 |
| P1-4 | `@mud/workflow/views` 列表页换 `Page` + `SearchForm` 外壳（表格仍用 antd Table） | 待办/已办/抄送/我的申请视觉与 admin 列表一致（**已延后 P2，见 §11.2 / D12**） |
| P1-5 | 建议增加「应用禁止覆盖 theme 种子色」单测 | 测试失败即门禁失败 |

**P1 退出条件**：`pnpm typecheck`、`pnpm lint`、`pnpm test:unit` 全绿；admin 无回归；biz 产物不含 `vxe-vendor`/`form-create-render`/`chart-vendor`；相同列表在两端视觉一致（分页、查询区、卡片留白、按钮尺寸）。workflow 列表页随 P2-1 一并验收。

### 5.3 P2：深化（按需，逐项立评审）

| 任务 | 内容 | 前置条件 |
| ---- | ------------------------------------------------- | -------------------------------------------------------------- |
| P2-1 | `@mud/ui/grid` 下沉（vxe 封装） | 业务端确认需要 vxe 列表；体积基线可接受 —— **已完成（§12.2）** |
| P2-2 | `generateAccess` 下沉 `@mud/shell/router` | 两端路由测试迁移完成 —— **已完成（§12.4）** |
| P2-3 | 认证页/个人中心/403/404 共享（Provider 注入 API） | 两端 API 契约稳定 —— **已完成（§12.3）** |
| P2-4 | 视觉回归：两端同组件截图 + CSS 变量断言 | P1 完成 —— 手工矩阵保留（§6.3） |
| P2-5 | 产物门禁扩展：biz 禁止 `vxe-vendor` 等 | P1 完成 —— **已由 `check-artifacts` 覆盖（§12.4）** |

---

## 6. 测试与门禁

### 6.1 命令（在 `frontend/` 下执行）

```powershell
pnpm check                 # 边界 + 重复 + API 漂移
pnpm typecheck
pnpm lint
pnpm test:unit
pnpm build:admin
pnpm build:biz
pnpm build:app:h5
VITE_API_BASE_URL='https://api.example.invalid' pnpm build:app:native
pnpm check:artifacts
pnpm check:size
# 仅当体积变化已评审通过时执行
node scripts/check-size.mjs --update
```

> 执行全量 `pnpm gate` 时，需按 `docs/frontend-split-implementation-plan.md` §7.3 注入 `VITE_API_BASE_URL='https://api.example.invalid'`（仅构建校验，非部署地址）。
> v1.6 将 biz 客户端登录能力种子收窄为前端真实支持的 `password`，因此还需在 `backend/` 执行 ArchTests、ContractTests、UnitTests、Modules.Demo.Tests、Modules.Workflow.Tests 与离线 IntegrationTests。

### 6.2 新增测试建议

| 类型 | 用例 |
| ---- | --------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 单元 | `createAntdvTheme`（`@mud/ui/theme` 的纯函数）在 light/dark/compact 组合下的 `algorithm` 顺序与 `token` 输出；`useAntdvNextTokens` 输出种子色 |
| 单元 | `defaultPreferences.theme` 的种子色等于 `brandTokens`；应用 `overrides` 不含 `colorPrimary/colorSuccess/colorWarning/colorError/borderRadius`（静态门禁） |
| 组件 | `Page`、`SearchForm`（含 `dictResolver` 注入）、`AppCard`、`StatCard` 的渲染与空态 |
| 组件 | `Notification`/`UserDropdown`/`LockScreen` 在 `createShell` 提供的上下文下挂载（mock `useShell` 依赖） |
| 单元 | `@mud/shell/access` 的 `registerAccessDirective`：有/无权限码时 DOM 保留/移除 |
| 门禁 | `check-boundaries` 对新增 `./business`、`./theme`、`./access` 出口的通过/失败用例；`check-duplicates` 对「复制组件」的失败用例 |

### 6.3 手工对照矩阵

| 检查项 | admin | home | 判定 |
| ---------------- | --------------------- | ------------------------------ | ---------- |
| 主色/圆角/成功色 | `--ant-color-primary` | 同值 | 一致 |
| 暗色切换 | 侧边栏/头部/卡片 | 同表现 | 一致 |
| 紧凑模式 | 表格/表单间距 | 同表现 | 一致 |
| 列表页 | 查询区 + 表格 + 分页 | `Page`+`SearchForm`+antd Table | 视觉同规范 |
| 头部 | 通知/锁屏/用户菜单 | 同源组件 | 一致 |
| 空态/加载/错误 | `Page` 外壳 | 同源组件 | 一致 |
| 移动端窄屏 | 响应式栅格 | 同断点 | 一致 |

---

## 7. 风险与控制

| 风险 | 影响 | 控制 |
| ------------------------------------------ | -------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| biz 体积增长 | `check:size` 失败 | **已发生**：方案 A 合入后 biz initial 142.2 → 642.5 KiB（antdv-vendor 进入首屏 preload），已重录基线并记录理由；不引入 vxe/echarts，`check-artifacts` 禁止 marker 已验证；P2 做 biz 专项拆分 |
| `SearchForm` 迁移残留 `@/`、`@/utils/dict` | `check-boundaries` 失败 | 迁移时改用 `@mud/ui/locales` 与 `@mud/stores` dict store |
| `business` 与 `grid` 反向依赖 | 业务端被迫引入 vxe | `tableSeachClass` 上移 business；`grid → business` 单向 |
| admin 回归面大 | 页面行为变化 | 保留 `admin/src/components/index.ts` 薄转发；按组件批次迁移，每批跑 admin 测试 |
| home 打开偏好后暴露未适配页面 | 暗色下样式异常 | P0 先接 Provider，再逐页检查；优先修 `dashboard`/`messages`/`profile` |
| 方案 A 改变分包策略 | biz 首屏/懒加载 chunk 变化 | 先跑 `build:biz` + `check:size` 对比；必要时回退方案 B |
| 个人中心共享成本高 | P2 延期 | 先共享「骨架 + 基本资料」，设备/安全设置保留在 admin |
| `check-duplicates` 误报 | 迁移被阻断 | 迁移用「移动」而非「复制」；admin 转发壳只 re-export |

---

## 8. 完成定义（DoD）

1. 两端 `app.vue` 只通过 `MudThemeProvider` 装配主题，仓库内不存在第二处 `ConfigProvider` 主题配置（`app.vue` 之外允许组件级 `ConfigProvider` 仅用于局部场景）。
2. 两端主题变量、暗色、紧凑、圆角在运行时一致；home 的 `themeToggle` 生效。
3. `@mud/ui/business` 首批组件被 admin 与 home 共同使用；admin 业务件不再有第二份实现（`check:dup` 通过）。
4. home 工作台、消息、个人中心、工作流列表使用同一套 `Page`/`SearchForm` 外壳。
5. home 头部通知、锁屏、用户菜单来自 `@mud/shell`，应用侧只提供数据。
6. `pnpm gate` 全绿；biz 产物不包含治理页与重型表格/表单设计器 chunk；体积基线有更新记录。
7. 文档同步：本文件与 `docs/frontend-split-implementation-plan.md` 的 F5 条目互相引用，避免再次出现「文档标记完成、实现未落地」。

---

## 9. 附录

### 9.1 关键文件索引

| 用途 | 路径 |
| ------------- | ------------------------------------------------------------------------------------- |
| Shell 装配 | `frontend/packages/shell/src/context.ts` |
| 布局 | `frontend/packages/shell/src/layouts/basic/layout.vue` |
| 头部插槽 | `frontend/packages/shell/src/layouts/basic/header/header.vue` |
| 偏好默认值 | `frontend/packages/core/src/preferences/config.ts` |
| 主题令牌 | `frontend/packages/styles/src/design/theme.css` |
| UI 出口 | `frontend/packages/ui/package.json`、`frontend/packages/ui/src/index.ts` |
| admin 组件层 | `frontend/admin/src/components` |
| home 布局接线 | `frontend/home/src/layouts/basic.vue` |
| home 主题入口 | `frontend/home/src/app.vue` |
| home 偏好 | `frontend/home/src/preferences.ts` |
| home 构建 | `frontend/home/vite.config.ts`、`frontend/home/.env*` |
| 门禁 | `frontend/scripts/{check-boundaries,check-duplicates,check-artifacts,check-size}.mjs` |

### 9.2 决策记录

| 编号 | 决策 | 理由 |
| ---- | ----------------------------------------- | ---------------------------------------------------------------- |
| D1 | 不新增第 10 个包，用 `@mud/ui` 子路径扩展 | 保持拆分方案 §0.2 的 9 包决策；`check-boundaries` 已支持子路径 |
| D2 | 业务端不使用 vxe-table | biz 首屏基线仅 145KB，vxe 属重型依赖；业务列表用 antd Table 足够 |
| D3 | 表格「外壳统一、实现可不同」 | 兼顾治理端复杂表格能力与业务端体积约束 |
| D4 | 个人中心先共享骨架，不共享 API | 两端 API 与字段范围不同，强行合并会产生大量分支 |
| D5 | 菜单生成下沉但服务端仍是真相源 | 安全边界在服务端 domain/可见范围，前端只负责解析与渲染 |

---

## 10. 四视角评审记录（v1.1）

> 本节记录对 v1.0 的评审结论；与上文冲突处以本节为准（上文 §1.2、§3.4、§3.6、§4、§6.2 已同步修订）。

### 10.1 前端工程师视角：问题真实性 / 方案必要性 / 业务闭环

**已核实为真的差距**（源码核验，2026-11-27）：

- `home/src/app.vue` 只有 `cssVar`/`hashed`，没有 `useAntdvNextTokens`、dark/compact algorithm；`admin/src/app.vue` 四项齐全 → 两端 `--ant-*` 必然不同。
- `home/src/preferences.ts` 写死 `theme.mode: 'light'` 且 `enablePreferences: false` → 业务端 `themeToggle` 无效且无法调整偏好；`admin/src/preferences.ts` 又重复声明了 5 项种子色/圆角。
- `home` 无 `@mud/ui/business`（该出口不存在）；`home` 的 `@mud/ui` 引用只有 `locales`。
- `home/vite.config.ts` 是裸 Vite + `Vue()` + `tailwindcss()`，未接 `viteTailwindReferencePlugin`。
- `home/src/bootstrap.ts` 未注册 `v-access`、`v-loading`、全局组件。
- `home/src/layouts/basic.vue` 头部只有内联 `Space` + 两个 `Button`，`widget.notification` 为 true 却无 `#notification` 实现（空插槽）。

**文档中的事实偏差（已修正）**：

1. `@apply` 用量：文档称 admin 3 处、home 0 处；实测**两端均为 0 处**（`notification.vue` 只有普通 scoped CSS 与 keyframes）。因此 P0-6 的统一工程链是「为后续业务页解锁 `@apply` + 对齐分包/首屏策略」的**前瞻收益**，不是修复现存样式故障；不应把它包装成"home 页面现在写不了 `@apply` 导致样式错乱"。
2. `@mud/shell` 已有 `./widgets` 出口（`packages/shell/package.json`），文档「新增 widgets 目录」与「`@mud/shell/widgets` 仅有布局自带 widgets」自相矛盾。实际是**向既有出口追加组件**。
3. `NotificationPreviewModal` 不是独立 widget，而是 `useNotification` + `utils/mitt/notification` 的一部分，不能下沉。
4. `LockScreen`/`UserDropdown` 依赖应用级 access store 与 `window.modal`，文档只给了 props 契约，漏了**依赖改造**（改用 `useShell().useAccessStore()`、`@mud/core/preferences`、为 `window.modal` 补类型声明）。
5. §3.6 方案 A 的代理配置漏掉 `rewrite`（admin 现有配置带 `rewrite`），照抄会让 home 开发环境把 `/dev-api` 前缀原样转发给后端而 404。
6. `defineApplicationConfig` 用 `...envConfig` 覆盖默认值：env 中缺 `VITE_INJECT_APP_LOADING`/`VITE_DEVTOOLS`/`VITE_ARCHIVER` 时会被解析成 `false`，从而**覆盖** `loadApplicationPlugins` 的默认 true。文档未说明这一点，落地时容易"配了 `injectAppLoading: true` 却不生效"。
7. `@mud/ui/kit` 并非独立基础件出口，`package.json` 里 `./kit` 直接指向 `adapter`；新增 `./loading` 才是正确落点。

**业务逻辑完整性**：`home`「原生感」的两大主因（无主题装配、无业务件层）判断成立；第三点「Vite 工程链」是观感次级因素。补齐 `Page/SearchForm/AppCard` 后，工作台/消息/个人中心可以由「手写 div 样式」转为「共享外壳 + antd 原子组件」，业务闭环成立。

**是否为当前能力下最优解**：是。不新增第 10 个包、用 `@mud/ui` 子路径扩展、外壳能力放 `@mud/shell`，与现有 9 包和 `check-boundaries` 能力完全匹配；唯一需要改判的是 **`v-access` 的归属**（见 10.2）。

### 10.2 系统架构师视角：前后端闭环 / 架构合理性 / 兼容性

- **主题装配**：`@mud/ui/theme` 放 `MudThemeProvider` 合理，但 hooks 必须改用 `@mud/core/preferences` 的 `usePreferences()`（依赖 bootstrap 注入的 `preferenceManagerKey`），不能保留 `@/core/preferences`；`check-boundaries` 会直接拦截。
- **可测性**：把「algorithm + token」抽成纯函数 `createAntdvTheme({ compact, isDark, tokens })`，Provider 只做「读偏好 + 渲染」。否则单测只能挂载组件并 mock 注入，成本高且脆弱。
- **`v-access` 归属需定稿为 `@mud/shell/access`**：`useAccess` 需要「当前应用」的 access store 实例（`createAccessStore(runtime.session)` 每应用一份），而 `@mud/ui` 不能依赖 `@mud/shell`（依赖成环）。`@mud/shell` 已通过 `useShell().useAccessStore()` 拿到该实例；`useUserStore` 是 `@mud/stores` 的全局 store，可直接使用。
- **表格与取数解耦**：`SearchForm` 的 `getDictOptions` 是「取数 + 缓存」二合一。共享包不能 import 应用 API，必须把「取数函数」通过注入提供（`dictOptionsResolverKey` 或 `dictResolver` prop），仅靠 `@mud/stores` 的 dict store 只能读缓存、不会触发请求。文档 P1-1 的描述不足以覆盖这一点，**已改为注入式**。
- **菜单下沉（P2-2）工作量被低估**：admin 的 `generateAccessible` 依赖 `@/utils/{generateMenus,generateRoutesByBackend,generateRoutesByFrontend,setObjToUrlParams}` 与 `@/types`。真正下沉前必须先把这些纯函数迁到 `@mud/foundation`/`@mud/shell`，否则只是复制第二份实现。P2 保持「逐项立评审」，不纳入本轮。
- **前后端闭环**：本方案不改 API/契约，`check-api-drift` 无影响；菜单/权限仍以服务端 `domain` 过滤为安全边界，前端只做解析与渲染，闭环成立。
- **兼容性**：`createShell` 依赖签名不变；admin 通过薄转发壳保持页面 import 不变，回归面可控。

### 10.3 高级程序员视角：重复实现与冗余代码

- **迁移方式**：必须「移动 + 薄转发」，不能复制。`check-duplicates` 会同时校验「规范化源码重复」「`defineOptions name` 重复」「纯 barrel 签名重复」。
- **测试随组件移动**：`page/__tests__`、`table/__tests__`、`time-zone-select/__tests__`、`dept-tree-select/__tests__` 应随源码迁移（`check-duplicates` 会跳过 `__tests__`，但 `test:unit` 覆盖率不能丢）。
- **全局组件类型**：`admin/types/global-components.d.ts` 声明了 `AButton`/`ActionButton` 等全局组件，`ActionButton` 下沉后类型声明要同步保留/迁移，否则 `vue-tsc` 报未知组件。
- **必须删除的第二份实现**：`admin/src/hooks/use-antdv-next-tokens.ts`（及其 `hooks/index.ts` 导出）在迁移到 `@mud/ui/theme` 后删除；admin 的 `preferences.ts` 种子色声明删除；admin 的 widgets/access/loading/page 原文件删除后仅保留转发。
- **`ActionButton` 的 props 写法**：现实现 `props: omit({}, [...])` 实际没有声明任何 props，全部走 `attrs`。迁移时保留行为即可，不要借机改契约。
- **`ExportButton` 的耦合**：它同时依赖 `useAccess`（改为 shell）和 `useBlobExport`（依赖应用 `runtime`）。`useBlobExport` 需要 runtime 实例，暂不具备无侵入下沉条件 → 本轮保留在 admin，P2 以「注入 export 函数」方式再评估（文档 §4.3 已标注）。

### 10.4 质量保障视角：测试方案可落地性

- **可自动化**：
  - `createAntdvTheme` 纯函数单测（light/dark/compact × algorithm 顺序、token 透传、`Form.itemMarginBottom`、`cssVar`、`hashed:false`）；
  - `@mud/shell/access` 指令单测（`mount` 一个有/无权限码的元素，断言 `el.remove()`）；
  - `SearchForm` 的 `dictResolver` 注入与 `dayRange` 转换；
  - 门禁脚本自身的用例（`scripts/*.test.mjs` 已有模式）。
- **不可完全自动化**：`--ant-*` 变量由 antd 运行时注入到 `:root`，jsdom 不产出真实 CSS 变量；「两端 DOM 变量一致」只能作为**手工对照矩阵**（§6.3 保留），自动断言改为「两端传给 Provider 的 theme 对象一致」。
- **偏好门禁**：不建议 `initPreferences` 直接 `throw`（会误伤后续品牌定制场景）。改为两层：①`defaultPreferences.theme` 种子色 = `brandTokens` 的单测；②静态检查「应用 overrides 不含种子色/圆角键」（新增在 `scripts/check-*` 或单测中）。文档 §6.2 已按此修订。
- **P0 验收命令**：`pnpm check && pnpm typecheck && pnpm test:unit && pnpm build:admin && pnpm build:biz && pnpm check:artifacts && pnpm check:size`；体积基线在方案 A 合入后重录并写明理由。
- **缺失项已补**：widget 挂载测试需要 mock `useShell`；主题测试需要纯函数；这两点在 v1.0 中不可直接落地，v1.1 已修正。

### 10.5 评审裁决（新增决策）

| 编号 | 决策 | 理由 |
| ---- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------- |
| D6 | `v-access`/`AccessControl`/`useAccess` 放 `@mud/shell/access`，不放 `@mud/ui` | 需要应用级 access store 实例；`@mud/ui → @mud/shell` 会成环 |
| D7 | 主题对象组装抽成纯函数 `createAntdvTheme`，Provider 只读偏好并渲染 | 可单测、避免渲染黑盒 |
| D8 | `SearchForm` 的字典取数改为注入式（`dictResolver`），不 import 应用 API | 共享包禁止依赖应用；dict store 只负责缓存 |
| D9 | `ExportButton`/`Upload`/`Cropper` 本轮不下沉，P2 以注入方式评估 | 依赖应用 `runtime` 与 `useAccess` 上下文，强行下沉会引入反向注入复杂度 |
| D10 | 本轮范围 = P0 全量 + P1 第一批（Page/SearchForm/表单控件/DictTag/DeptTreeSelect/AppCard/StatCard + admin 转发 + home 页面接入）；Grid/菜单下沉/个人中心 Provider 留 P2 | 未发布、可一步到位，但 P2 项依赖前置重构（纯函数迁移），不宜与底座统一混做 |
| D11 | `PopupContext` 与 `initGlobalPopupContext` 一并下沉 `@mud/ui/theme` | 两端都需要 `window.message/modal/notification`；留在 admin 会导致 home 的 `UserDropdown` 退出确认不可用，且复制实现会被 `check-duplicates` 拦截 |
| D12 | `@mud/workflow/views` 列表页外壳统一（原 P1-4）延后到 P2 | 该包同时服务三端且已有测试；改造会同时影响 admin/home，需独立评审与视觉回归，不宜与底座统一混做 |

---

## 11. 实施记录（v1.1，2026-11-27）

### 11.1 已完成

| 阶段 | 内容 | 关键落点 |
| ---- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| P0-1 | 新增 `@mud/ui/theme`：`MudThemeProvider`、纯函数 `createAntdvTheme`、`useAntdvNextTokens`、`PopupContext` | `packages/ui/src/ui/theme/*`；`packages/ui/package.json` 增加 `./theme` |
| P0-2 | 两端 `app.vue` 切换为 `MudThemeProvider`；admin 的 `Spin`/`PopupContext` 保留在 Provider 内 | `admin/src/app.vue`、`home/src/app.vue` |
| P0-3 | home 打开 `enablePreferences`、移除写死的 `theme.mode`；admin 删除重复种子色/圆角 | `home/src/preferences.ts`、`admin/src/preferences.ts` |
| P0-4 | home 补 `v-access`、`v-loading`、全局组件、`initGlobalPopupContext` | `home/src/bootstrap.ts`；`@mud/shell/access`、`@mud/ui/loading`、`@mud/ui/business` |
| P0-5 | `Notification`/`LockScreen`/`LockScreenModal`/`UserDropdown` 下沉 `@mud/shell/widgets`；home 头部接线（通知数据来自会话内 SSE 推送） | `packages/shell/src/layouts/widgets/*`、`home/src/layouts/basic.vue` |
| P0-6 | home 接入 `@vben/vite-config`（`tailwindReference`、统一 codeSplitting、dev proxy 保留 `rewrite`）；新增 `home/.env` 与 `VITE_BASE` | `home/vite.config.ts`、`home/.env*`、`home/package.json` |
| P0-7 | 门禁与体积基线重录 | `scripts/size-baseline.json` |
| P1-1 | `@mud/ui/business` 第一批：`Page`、`SearchForm`（注入式字典取数）、表单控件、`DictTag`、`DeptTreeSelect`、`TimeZoneSelect`、`StatCard`、`AppCard`、`ActionButton`、`setupGlobalComponent`；v1.6 补齐 `DescriptionsCard` | `packages/ui/src/ui/business/*`                                                                                                                                                                |
| P1-2 | admin 组件改为薄转发（保留页面 import 与既有契约） | `admin/src/components/{page,table,dict,dept-tree-select,time-zone-select,global}` |
| P1-3 | home 工作台/消息/个人中心改用 `Page` 外壳；应用卡片改用 `AppCard`；v1.6 工作台统计卡改用 `StatCard`、消息详情改用 `DescriptionsCard`                                                                                    | `home/src/views/{dashboard,messages,profile}`                                                                                                                                                  |
| P1-5 | 门禁级测试 | `packages/ui/src/ui/theme/__tests__`、`business/{page,search-form,dept-tree-select}/__tests__`、`packages/core/src/preferences/__tests__/theme-defaults.test.ts`（默认种子色 = `brandTokens`） |

### 11.2 与计划的差异（均已在上文记录理由）

1. `v-access` 落 `@mud/shell/access`（D6），不是 `@mud/ui`。
2. `PopupContext`/`initGlobalPopupContext` 下沉 `@mud/ui/theme`（D11），admin 原 `utils/context.tsx` 删除。
3. `ExportButton`/`Upload`/`Cropper`/`JsonPreview` 未下沉（D9）：分别依赖应用 `runtime`、`useAccess` 上下文或重型独立依赖。
4. `UserInfoCell` 暂留 admin：依赖应用 `defaultAvatar`，当前无跨端复用需求。
5. 原 P1-4（`@mud/workflow/views` 列表页外壳）延后 P2（D12）。
6. `SearchForm` 字典取数由 `dictOptionsResolverKey` 注入，admin 在 bootstrap 提供 `getDictOptions`；home 未注入时退化为只读 dict store（首页暂不传字典字段）。
7. **可见的颜色变化**：admin 原覆盖值为 `#1476ff / #53c71a / #faae14`，删除后归一到品牌令牌 `#1677ff / #52c41a / #faad14`（`tokens.css`）。若产品确认保留旧值，应修改 `packages/styles/src/tokens.css`，而不是在应用 overrides 里二次声明。

### 11.3 验证结果

| 检查 | 结果 |
| ------------------------------------ | ------------------------------------------------------------------------------------ |
| `pnpm check`（边界/重复/API 漂移） | 通过；共享包出口、依赖声明与 barrel 均合法 |
| `pnpm typecheck`（全 workspace） | 通过（contracts/core/stores/ui/shell/workflow/app/admin/home 全绿） |
| `pnpm lint` | 0 error（仅既有 `vue/one-component-per-file`、`v-no-html` 等 warning） |
| `pnpm --dir packages/ui test:unit` | 54 passed（含 theme、Page、SearchForm、DeptTreeSelect） |
| `pnpm --dir packages/core test:unit` | 80 passed（含默认种子色 = `brandTokens`） |
| `pnpm --dir admin test:unit` | 273 passed / 49 files |
| `pnpm --dir home test:unit` | 56 passed / 10 files |
| `pnpm build:admin` | 成功 |
| `pnpm build:biz` | 成功 |
| `pnpm check:artifacts` | 4/4 SPA 通过；biz 产物不含 `vxe-vendor`/`chart-vendor`/`form-create-*`/治理页 marker |
| `pnpm check:size` | 通过；基线已重录 |

**体积变化（`size-baseline.json`）**：

| 应用 | 指标 | 旧基线 | 新基线 | 说明 |
| ---------------- | ------------ | ---------- | ---------- | --------------------------------------------------------------------------------------------------- |
| admin | initial gzip | 984.5 KiB | 856.9 KiB | 统一装配后首次分块更优 |
| admin | total gzip | 2936.0 KiB | 2851.6 KiB | — |
| biz | initial gzip | 142.2 KiB | 642.5 KiB | 首次进入统一 `codeSplitting`：`antdv-vendor` 被 `MudThemeProvider`/Shell 静态依赖，进入首屏 preload |
| biz | total gzip | 773.3 KiB | 770.7 KiB | 总量基本持平 |
| app / app-native | initial gzip | 222.4 KiB | 224.7 KiB | 101%，在 5% 容差内，未重录 |

> biz 首屏增长是方案 A 的已知代价（§3.6 取舍）。当前 642.5 KiB 与 admin 同数量级，仍不含 vxe/图表/表单设计器；若后续要压回 500 KiB 以下，需要在 `createApplicationCodeSplitting` 中为 biz 做「antd 按需 + 首屏 vendor 拆分」专项（P2）。

**环境备注**：

- 本机 Node 为 `22.17.0`（低于 `engines` 要求的 `^22.18.0`），Vite 8 加载 workspace TS 配置会失败；构建与产物校验使用 `NODE_OPTIONS=--experimental-strip-types` 执行。升级到 Node 22.18+ 后可直接 `pnpm build:*`。
- `pnpm test:unit` 在 Windows 上会并发跑各包 vitest，共享 `node_modules/.vitest-cache` 偶发 `ENOTEMPTY`；用 `pnpm -r --workspace-concurrency=1 --if-present test:unit` 串行可稳定全绿（本次即以此验证）。

### 11.4 P2 待办（实施状态见 §12）

1. `@mud/ui/grid`（vxe 封装）下沉与 biz 体积专项 —— **已完成**（§12）。
2. `generateAccess` 下沉（需先迁移 `@/utils/generateMenus` 等纯函数）—— **已完成**（§12.5）。
3. `@mud/workflow/views` 列表页 `Page` + `SearchForm` 外壳统一（D12）—— **已完成**（§12.2）。
4. 认证页/个人中心/403/404 共享（ProfileProvider 注入 API）—— **已完成**（§12.3）。
5. biz 首屏体积优化：为业务端单独配置 antd 组件按需与 vendor 分组 —— **已完成第一版**（§12.1）。

---

## 12. P2 实施记录（v1.3，2026-11-27）

### 12.1 P2-1 biz 首屏体积优化（已完成）

**实现**：`@vben/vite-config` 新增 `application.codeSplittingProfile`（`'default' | 'biz'`），
`createApplicationCodeSplitting(profile)` 在 `biz` 下把 antd 按组件族拆成
`antdv-theme / icons / table / layout / overlay / form / data / form-ext / shared` 独立 chunk；
`home/vite.config.ts` 设置 `codeSplittingProfile: 'biz'`。管理端保持单一 `antdv-vendor`，行为不变。

| 指标 | 优化前 | 优化后 |
| ---------------- | --------- | ---------------------- |
| biz initial gzip | 642.5 KiB | **553.8 KiB（-14%）** |
| biz total gzip | 770.7 KiB | 831.8 KiB（+8%，见下） |

- 首屏 preload 从「theme/icons/table/layout/overlay 合并大包」变为按族加载，`antdv-form-ext` 不再进首屏。
- `antdv-table` 仍被首屏 preload：入口通过 `antdv-next` 根导入（`App/ConfigProvider/message/Modal`）触达组件样式/token 模块，属于 antd 的模块粒度限制。进一步压缩需要在业务端全面改用 `antdv-next/*` 子路径导入，属独立专项，暂不做。
- total 增长主要来自 P2-3 的 workflow 首页壳与 `SearchForm`（`form-controls` 顶层创建控件会保留 form-ext 组件），已被基线接受。

### 12.2 P2-2 grid 下沉 + P2-3 workflow 列表外壳（已完成）

- **grid**：`admin/src/components/vxe-table/*` 移动为 `packages/ui/src/ui/grid/*`，`@mud/ui` 新增 `./grid` 出口与 `vxe-table/vxe-pc-ui/@vxe-ui/plugin-render-antd` 依赖；admin 仅保留 `export * from '@mud/ui/grid'` 转发。业务端不引用 grid，产物不含 vxe（`check-artifacts` 已验证）。
- **workflow**：`WorkflowTaskView`、`LeaveApplicationsView` 增加 `#filters` 命名插槽（默认内容保持原样，移动端零变化）；home 新增 `views/workflow/**` 包装页（4 个任务列表 + 请假申请），统一使用 `Page` + `SearchForm`，并把 `sharedPages` 中对应映射移除交给本地包装页。admin 另有 `TaskWorkbench`（本身已用 `Page`），不受影响。
- **403/404**：`admin/src/components/fallback/*` 下沉 `@mud/shell/fallback`；admin 转发、home 的 `_core/fallback` 改为使用 shell `Fallback` + 自定义 action，两端兜底页同源。

### 12.3 P2-5 认证页/个人中心骨架共享（已完成）

**认证页**：新增 `@mud/shell/auth` 的 `AuthFormShell`（加载态 + 错误/信息提示 + 默认插槽），admin 与 home 的 `login.vue` 均改为使用它；标题、表单字段、验证码、OAuth、记住我等业务逻辑仍由各端注入。403/404 已下沉 `@mud/shell/fallback`。

**个人中心**：新增 `@mud/shell/profile`：

- `ProfileProvider`（`loadSummary / loadBindings / unbind`）与 `ProfileSummary`、`ProfileBinding` 契约；
- `ProfileSummaryCard`、`ProfileBindingsCard`、`ProfilePage`（Page 骨架 + 加载/错误/解绑交互）。

接入：

- home `views/profile` 改为薄适配器（home API → Provider），页面完全由 shell 骨架渲染；
- admin `profile-panel` 改用共享 `ProfileSummaryCard`（保留 CropperAvatar 上传与诗词副标题插槽），右侧设置/设备/安全 Tab 仍由 admin 实现。

未迁移：admin 的渠道绑定目录（平台绑定/解绑目录，与 home 的「已绑定账号列表」语义不同）保留原实现。

---

### 12.4 P2-4 菜单/路由生成下沉（已完成）

**落点**：`packages/shell/src/router/`

- `generate-menus.ts` / `generate-routes-backend.ts` / `generate-routes-frontend.ts` / `merge-route-modules.ts` / `generate-access.ts`：自 admin 迁移，`generateAccessible`、`removeGeneratedRoutes`、`setObjToUrlParams` 统一导出。
- `types.ts`：`RouteMeta`、`RouteRecordStringComponent`、`ComponentRecordType`、`GenerateMenuAndRoutesOptions`（不再依赖应用的 `vue-router` 模块增强）。

**admin**：`utils/helpers/index.ts` 改为从 `@mud/shell/router` 转发；删除本地生成器实现与 `request.ts`；`components/access/accessible.ts` 仅转发。测试仍留在 admin（导入共享实现），`router/access.test.ts` / helper 测试全部通过。

**home**：新增 `router/biz-menu-to-routes.ts` 适配器（`BizMenu[] → RouteRecordStringComponent[]`，保留 domain / businessAppId / mobile / query / keepAlive）；`router/access.ts` 改为调用同一个 `generateAccessible`，`pageMap` 由本地 views 与共享页组成，`layoutMap` 提供 `BasicLayout` / `NotFoundComponent`。登出清理路由通过记录最近 router 的 `removeGeneratedRoutes()` 保持原调用契约。

**行为变化**：

- home 的路由/菜单现在与管理端使用同一套 redirect 计算、keep-alive 包装与菜单排序；`工作台` 通过 `meta.order: -1` 固定首位，不再手工合成菜单。
- home 的 `generateAccess({ router, routes })` 签名与返回值保持不变，`access.test.ts` 直接通过。

### 12.5 P2-4 验证

| 检查 | 结果 |
| ----------------- | ---------------------------------------------------------- |
| `pnpm lint` | 0 error（21 个既有 warning） |
| `pnpm typecheck` | 全 workspace 通过 |
| 串行单测 | shell 5、home 56、admin 273、core/ui/workflow/app 全绿 |
| 四个构建 | 全部成功 |
| `check:artifacts` | 4/4 通过 |
| `check:size` | 通过（biz 555.0 / 833.8 KiB，较基线 100.2%，在 5% 容差内） |

> 本节为 P2 阶段快照；v1.7 最终复核结果见 §13.5。

### 12.6 P2 验证结果

| 检查 | 结果 |
| ----------------------------------------------------------------- | ------------------------------------------------------------------ |
| `pnpm lint` | 0 error（21 个既有 warning） |
| `pnpm typecheck` | 全 workspace 通过 |
| 串行单测 | core 80、ui 54、workflow 137、admin 273、home 56、app 及其余包全绿 |
| `build:admin` / `build:biz` / `build:app:h5` / `build:app:native` | 全部成功 |
| `check:artifacts` | 4/4 SPA 通过；biz 无 vxe/chart/form-create/治理页 marker |
| `check:size` | 通过，基线已按 553.8 / 831.8 KiB 重录 |

> 本节为 P2 阶段快照；v1.7 最终复核结果见 §13.5。

---

## 13. 落地复核与修复（v1.7，2026-11-28）

### 13.1 复核范围与结果

按 §1.2 差距清单与 §5 各阶段验收项逐项比对源码，并重跑全部门禁；结论是 **P0/P1/P2 的主体均已落地**，仅下列 13.3 所列条目与文档描述有出入。

| 检查 | 结果 |
| --------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------- |
| `pnpm check`（边界/重复/漂移） | 通过：12 Owner / 1192 源文件；1003 源文件、177 barrel 无重复；277 端点无漂移 |
| `pnpm typecheck` | 全 workspace 通过 |
| `pnpm lint` | 0 error / 21 warning（与 §12.5 记录一致） |
| 串行单测（`pnpm -r --workspace-concurrency=1 test:unit`） | 11 个包 833 项全绿（foundation 132、shell 5、core 81、ui 54、workflow 137、admin 292、app 61、home 56 等） |
| `pnpm test:gates` | 21 项门禁脚本自测通过 |
| 四个构建 | admin / biz / app:h5 / app:native 全部成功 |
| `pnpm check:artifacts` | 4/4 SPA 通过 |
| `pnpm check:size` | 通过（admin 856.4/2857.0 KiB、biz 555.1/833.8 KiB，均在 5% 容差内） |

运行时对照（本工作区 dev server，`MudThemeProvider` 输出的 `--ant-*` 变量）：

| 状态 | admin | home | 判定 |
| ----------- | ----------------------------------------------------------------- | ---- | ---- |
| 亮色 | `#1677ff / #52c41a / #faad14 / #ff4d4f`、radius 6px、bg `#ffffff` | 同值 | 一致 |
| 暗色 | `#1668dc`、bg `#141414`、text `rgba(255,255,255,0.85)` | 同值 | 一致 |
| 暗色 + 紧凑 | controlHeight 28px、fontSize 12px、padding 8px | 同值 | 一致 |

> 另确认 home 的 `theme.mode=auto` 在系统暗色下自动进入暗色，证明 P0-3「不再写死 light」生效。

### 13.2 修复：业务端首屏遮罩阻断（P0-6 回归）

- **现象**：`home` 接入 `injectAppLoading: true` 后，`index.html` 被注入 `#__app-loading__`（`position: fixed; inset: 0; z-index: 9999` 且不透明），但移除函数 `unmountGlobalLoading()` 只存在于 `admin/src/main.ts`，业务端从未调用 —— dev 与生产产物都只剩全屏 loading，业务端无法登录（`home/dist/index.html` 同样含该节点）。
- **修复**：把该工具迁到共享包（`packages/foundation/src/core/utils/loading.ts`，经 `@mud/foundation` 导出），admin 改为转发（删除本地重复实现，避免 `check-duplicates` 触发），`home/src/main.ts` 在 `bootstrap()` 之后调用。
- **验证**：业务端 dev 登录页正常渲染；生产产物（`vite preview`，注入占位 `VITE_BIZ_STORE_SECURE_KEY`）加载后 `#__app-loading__` 已移除、`.ant-app` 正常挂载。修复后重跑 §13.1 全部门禁与四个构建，仍全绿，体积变化 <0.1%。

### 13.3 遗留项闭环

| #   | 原遗留项                    | v1.7 结果                 | 证据                                                                                                             |
| --- | --------------------------- | ------------------------- | ---------------------------------------------------------------------------------------------------------------- |
| 1   | `DescriptionsCard` 未交付   | 已补齐并接入消息详情      | `@mud/ui/business/descriptions-card`、`home/src/views/messages/index.vue`；4 项组件测试                          |
| 2   | biz 缺少 vxe/chart 禁入     | 已补齐三类重型 chunk 门禁 | `scripts/check-artifacts.mjs` 禁止 `vxe-vendor`、`chart-vendor`、`form-create-render`；含 admin 不误伤的反向夹具 |
| 3   | 拆分文档缺少 F5 反向引用    | 已补齐                    | `docs/frontend-split-implementation-plan.md` §6.6                                                                |
| 4   | 应用种子色/圆角缺少静态保护 | 已落地                    | `packages/core/src/preferences/__tests__/theme-defaults.test.ts` 以 TypeScript AST 扫描两端 `preferences.ts`     |
| 5   | Shell 关键交互测试缺失      | 已补齐                    | access、loading、Fallback、Notification、UserDropdown、LockScreen 共 8 个测试文件                                |
| 6   | home 无真实 `@apply` 实例   | 已补齐                    | `home/src/views/dashboard/index.vue` 的 `.dashboard-stat { @apply bg-card; }`                                    |

### 13.4 全量链路复核与新发现修复

| 缺陷                                                      | 影响                                              | 修复与回归证据                                                                                                                         |
| --------------------------------------------------------- | ------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------- |
| 登录成功与登录页守卫未消费安全 `redirect`                 | 登录后丢失原目标页；外部 redirect 有开放跳转风险  | 新增 `home/src/router/redirect.ts`，登录与票据兑换共用；拒绝外部、协议相对、反斜杠、控制字符和非法编码，15 项 helper 测试              |
| 票据入口 `router.replace` 丢失 `redirect`                 | 免密切换后无法回到原业务页                        | `home/src/views/entry/index.vue` 显式保留字符串 query；auth store 测试覆盖内部/外部/默认回退                                           |
| 已登录访问未知路径仍走权限判断                            | 未知页被误跳 403                                  | `guard.ts` 在权限判断前放行 `FallbackNotFound`；未登录未知路径仍编码原路径进入登录                                                     |
| 清除偏好后未真正登出                                      | 用户认为已退出，实际会话仍保留                    | `home/src/layouts/basic.vue` 同时处理 `logout` 与 `clear-preferences-and-logout`                                                       |
| 工作流“打开业务表单”事件未接线                            | 待办点击无响应                                    | `workflow-task-page.vue` 接收 `open-business`，经 `openBusinessForm` 校验真实路由后仅携带 `businessId` 跳转；7 项测试                  |
| 请假页不读取 `businessId`                                 | 工作流深链无法打开请假详情                        | 请假 Drawer 从 query 读取 `leave:{id}`；关闭时仅移除 `businessId`，保留其他 query/hash；路由 query 单测覆盖                            |
| `Fallback.showBack` 计算属性未读取 prop                   | 404 返回首页按钮隐藏逻辑失效                      | 修正 computed 并补 prop 类型；2 项组件测试                                                                                             |
| `AccessControl` 默认空数组使“未声明权限码”分支不可达      | 未配置权限的容器被错误隐藏                        | 移除空数组默认值，`!codes` 时直接放行；指令与组件正反例测试                                                                            |
| biz 种子声明前端未实现的多种登录能力                      | 入口配置与登录实现不一致                          | `InstallSeedData.cs` 仅保留 `password`，活跃/固定超时保持 7200/604800；种子域测试新增断言                                              |
| `DescriptionsCard` 缺失、工作台与消息详情未完全复用业务件 | P1 验收不完整                                     | 新增支持加载/错误/空态的 `DescriptionsCard`；工作台使用 `StatCard`，消息详情使用 `DescriptionsCard`                                    |
| 首屏遮罩只等待 `transitionend`                            | 样式表未及时注入或浏览器跳过过渡时节点永久残留    | `unmountGlobalLoading` 直接写 `opacity:0`/`pointer-events:none`，保留过渡事件并增加 1 秒兜底移除；浏览器确认节点消失，新增计时回归测试 |
| biz 重型 chunk 与主题覆盖缺少门禁                         | 后续可能重新引入 vxe/chart 或应用级第二真相源     | 补三类产物 marker、AST 静态种子色/圆角扫描及门禁脚本正反夹具                                                                           |
| Shell 关键组件缺少交互测试                                | 通知、锁屏、退出、权限与 loading 回归无法自动发现 | 补 access/loading/Fallback/Notification/UserDropdown/LockScreen 测试                                                                   |
| `StatCard.action` 与正文、图标同处横向 flex                 | 操作区无法保证独占一行，窄屏布局异常              | action 移出横向行并补父级结构断言；统计卡 7 项测试通过                                                                                |
| 任务详情仅按路由注册请假表单                              | 无 `workflow:leave:query` 权限时仍请求详情并触发 403 | 从 `WorkflowProvider` 注入的 `hasAccess` 按权限选择 `LeaveDescription`/`WorkflowReadonlyForm`；新增首页两项正反例测试                 |
| 主题 AST 仅识别直接对象字面量                              | theme 变量、shorthand、spread、动态参数等可绕过门禁 | 拒绝无法静态证明安全的 theme 写法，识别括号/类型断言包装、导入重命名与命名空间调用；新增 12 项反向与合法展开用例                             |

项目未发布，因此以上修复均直接替换最终实现，不增加旧数据迁移、双写、feature flag 或兼容分支。

### 13.5 v1.7 最终验证结果

| 检查                                                                                                             | 结果                                                                                                                                      |
| ---------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------- |
| `pnpm check`                                                                                                     | 通过：12 Owner / 1221 源码文件；1015 源码文件、179 barrel 无重复；280 静态端点无漂移                                                      |
| `pnpm typecheck`                                                                                                 | 全 workspace 通过                                                                                                                         |
| `pnpm lint`                                                                                                      | 0 error / 13 warning                                                                                                                      |
| `pnpm test:gates`                                                                                                | 24 项通过                                                                                                                                 |
| `pnpm test:unit`                                                                                                 | 11 个包共 952 项通过：styles 5、foundation 132、contracts 6、core 103、stores 4、ui 73、workflow 137、app 70、shell 35、home 90、admin 297 |
| `build:admin` / `build:biz` / `build:app:h5` / `build:app:native`                                                | 全部成功；native 仅注入 `https://api.example.invalid` 作为构建校验占位地址                                                                |
| `pnpm check:artifacts`                                                                                           | 4/4 SPA 通过；biz 无 vxe/chart/form-create/治理页 marker                                                                                  |
| `pnpm check:size`                                                                                                | 通过；admin 857.1/2861.4 KiB、biz 556.8/841.0 KiB、app 与 app-native 225.8/269.6 KiB，均在基线 5% 容差内，无需重录                        |
| 后端 ArchTests / ContractTests / UnitTests / Modules.Demo.Tests / Modules.Workflow.Tests / 离线 IntegrationTests | 全部通过：83 / 119 / 1272 / 27 / 762 / 257，共 2520 项，0 失败、0 跳过                                                                    |

**浏览器验收（Node 24.22.1，业务端 dev server）**：

- 登录页标题与品牌为 `MudAdmin.net 业务平台端`，欢迎语、入口配置错误态和 Logo 正常渲染；未安装数据库时入口配置按既有错误契约提示。
- 未登录访问 `/missing-page?from=message` 跳转 `/auth/login?redirect=%252Fmissing-page%253Ffrom%253Dmessage`，守卫保留完整原路径。
- 清除测试用旧偏好缓存后，当前默认主题生效；亮色主色 `#1677ff`、背景 `#ffffff`，暗色主色 `#1668dc`、背景 `#141414`，圆角均为 `6px`。首屏遮罩修复后 `#__app-loading__` 在 1.4 秒内移除，`.ant-app` 保持挂载。
- 本机 API 处于首次安装前状态且未配置数据库/Redis，无法执行真实账号登录、工作台数据、消息与请假深链验收；这些链路由首页组件测试、路由守卫测试、工作流 helper 测试及后端契约/种子测试覆盖。内置浏览器面板未打开，无法截图，本轮使用 AX/DOM、网络与控制台完成结构验收。

**结论**：§5 的 P0/P1/P2 任务、§8 DoD 与 §13.3 六项遗留均已闭环；未发现仍待实现的文档任务。真实数据库环境下的已登录端到端冒烟仍属部署环境验收项，不以 mock 数据伪装通过。
