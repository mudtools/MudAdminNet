# 前端品牌与配置硬编码整改 — 实施方案

> 状态：已实施（2026-12-03）
> 范围：`frontend/home`（业务平台端）、`frontend/app`（APP 端）；`frontend/admin` 仅作为参照，不改其行为
> 关联：`frontend/packages/core/src/branding`、`frontend/internal/vite-config/src/plugins/inject-metadata.ts`、`docs/frontend-split-implementation-plan.md`

## 0. 结论摘要

| 决策 | 内容 |
| --- | --- |
| 标题与描述 | `index.html` 只保留 Vite 占位符（`%VITE_APP_TITLE%` / `%VITE_APP_DESCRIPTION%`），文案全部落在各端 `.env` |
| 命名空间 | home 的存储命名空间改读 `VITE_APP_NAMESPACE`，与 admin 一致；不再在 TS 内联同值常量 |
| 版本号 | 两端统一为「`package.json` 的 `version` 经构建期注入 `import.meta.env.VITE_APP_VERSION`」，删除 `.env*` 与 TS 常量里的版本字面量 |
| 品牌运行期 | app 补上 `loadBrandSettings` 通道，`document.title`、`PageHeader`、工作台标题改用 `brandSettings` 派生的名称；后端 `sys.brand.name` / `sys.brand.platform` 对 app 生效 |
| 设计令牌 | home 的 `theme-color` 从 `brandTokens.surface` 注入，不再写死 `#ffffff` |
| 原生名称 | `capacitor.config.ts` 的 `appName` 从 `.env` 读取，与 H5 标题同源 |
| 边界 | appId、原生工程目录、登录页品牌（登录前无会话，读不到系统参数）保持静态，不做变量化 |

## 1. 现状盘点

### 1.1 第一次修复遗留（标题已改，同源字段未改）

| 端 | 位置 | 现状 |
| --- | --- | --- |
| home | `home/index.html` | `meta description` 仍写死 `MudAdmin.net 业务平台端` |
| home | `home/index.html` | `meta theme-color` 写死 `#ffffff`；app 端已改为 `brandTokens.primary`，两端机制不一致 |
| app | `app/index.html` | 标题已用占位符，但运行期 `MobileLayout` 会用常量覆盖，占位符只影响首帧 |

### 1.2 配置值双源

| 端 | 位置 | 问题 |
| --- | --- | --- |
| home | `home/src/config.ts` `BIZ_NAMESPACE` | 与 `home/.env` 的 `VITE_APP_NAMESPACE` 同值两份；`.env` 注释要求手工保持一致。该值同时参与 loading 缓存键与 SecureLS 加密命名空间，漂移后表现为「主题缓存失效但登录态还在」 |
| home | `home/src/config.ts` `BIZ_APP_VERSION` | 兜底 `'1.0.0'`，与 `package.json`、`.env.development`、`.env.production` 共四处 |
| app | `app/src/config.ts` `APP_VERSION` | 常量 `'1.0.0'`，与 `package.json`、三个 `.env.*` 共五处 |
| app | `app/capacitor.config.ts` `appName` | 常量，与 `@mud/core` 的 `MOBILE_APP_NAME`、`VITE_APP_TITLE` 三份 |
| home | `home/src/config.ts` `ENTRY_TARGETS` | 文案 `'平台管理端'` 与 `ADMIN_APP_SUFFIX` 重复；`'移动端'` 又不同于 `MOBILE_APP_SUFFIX`（`APP端`），同一概念三种叫法 |

### 1.3 品牌运行期不对称

| 端 | 现状 |
| --- | --- |
| admin | `layouts/basic.vue` 调用 `loadBrandSettings`，用 `getBrandTexts('admin')` 覆盖偏好里的名称 |
| home | 同上（`getBrandTexts('biz')`），但登录页文案仍用常量拼 `登录${BIZ_APP_NAME}` |
| app | **完全没有** `loadBrandSettings`；`MobileLayout`、`PageHeader`、`HomeView`、`LoginView` 一律用 `MOBILE_APP_NAME` 常量，后端品牌参数不生效，且路由切换会用常量覆盖 `document.title` |

## 2. 修复原则

1. **单一事实源**：同一条信息只允许一个可编辑位置。构建期信息归 `.env` 或 `package.json`，运行期信息归系统参数（`sys.brand.name` / `sys.brand.platform`）。
2. **共享包不读环境**：`packages/*` 受 `scripts/check-boundaries.mjs` 门禁约束，禁止 `import.meta.env`；品牌常量继续留在 `@mud/core/branding`，只用于构建期兜底，不承载可变配置。
3. **不猜值**：`.env` 里没有的键不新增语义；`VITE_APP_DESCRIPTION` 只承接现有文案，不改产品措辞。
4. **登录前不可用运行期品牌**：`MobileLayout` 属于受保护区域，品牌加载放在该布局挂载时；登录页保持构建期名称。

## 3. 逐项修复

### 3.1 标题与描述（home）

- `home/index.html`：`<title>%VITE_APP_TITLE%</title>`（上一轮已完成）、`<meta name="description" content="%VITE_APP_DESCRIPTION%" />`。
- `home/.env`：新增 `VITE_APP_DESCRIPTION=MudAdmin.net 业务平台端`（沿用现有文案）。
- 说明：Vite 的 HTML 环境变量替换对所有 `%VAR%` 生效，不依赖额外插件；`injectAppLoading` 的默认 loading 模板同样使用 `%VITE_APP_TITLE%`，标题与首屏 loading 保持同源。

### 3.2 命名空间（home）

- `home/src/config.ts`：`export const BIZ_NAMESPACE = import.meta.env.VITE_APP_NAMESPACE;`。
- `home/src/vite-env.d.ts`：声明 `readonly VITE_APP_NAMESPACE: string`、`readonly VITE_APP_VERSION: string`。
- `home/.env`：注释由「需与 src/config.ts 的 BIZ_NAMESPACE 一致」改为「构建期唯一来源」。
- 对齐参照：`admin/src/runtime-storage.ts` 已直接读 `import.meta.env.VITE_APP_NAMESPACE`。

### 3.3 版本号（home + app）

- home 走已有机制：`@vben/vite-config` 的 `inject-metadata` 插件把 `package.json` 的 `version` 注入 `import.meta.env.VITE_APP_VERSION`（`injectMetadata: true`，`home/vite.config.ts` 已开启）。
  - `home/src/config.ts`：`BIZ_APP_VERSION = import.meta.env.VITE_APP_VERSION`。
  - 删除 `home/.env.development`、`home/.env.production` 的 `VITE_BIZ_APP_VERSION`。
  - `home/vitest.config.ts` 增加同样的 `define`，保证单测断言 `clientVersion: '1.0.0'` 不失效。
- app 是裸 Vite 配置，补等价注入：
  - `app/vite.config.ts`、`app/vitest.config.ts`：从 `package.json` 读 `version`，`define: { 'import.meta.env.VITE_APP_VERSION': JSON.stringify(version) }`。
  - `app/src/config.ts`：删除 `APP_VERSION = '1.0.0'`，改为模块常量承接注入值；`resolveAppConfig` 不再从入参 `env` 取版本（构建产物中的 `import.meta.env` 对象不含构建期 define 的键），缺版本直接报错，错误文案指明「由 vite.config.ts 从 package.json 注入」。
  - 删除 `app/.env.development`、`app/.env.production`、`app/.env.native` 的 `VITE_APP_VERSION`；单测夹具也不需要版本字面量，`vitest.config.ts` 的 define 已覆盖。

### 3.4 品牌运行期（app）

- 新增 `app/src/composables/use-app-name.ts`：`computed(() => \`${name} ${subtitle}\`)`，名称与副标题来自 `getBrandTexts('app')`，即 `brandSettings` 或构建期后缀。
- `app/src/layouts/MobileLayout.vue`：
  - `onMounted` 调用 `loadBrandSettings((key) => runtime.http.get(\`/system/config/configKey/${key}\`))`（与 home 相同的取数方式，失败静默回退构建期名称）。
  - `document.title` 的 watch 数据源改为 `[route.meta.title, appName]`，品牌加载完成后自动刷新。
- `app/src/components/PageHeader.vue`、`app/src/views/dashboard/HomeView.vue`：改用 `useAppName()`；`LoginView.vue` 保持常量（登录前无会话、无系统参数）。
- 新增 `app/src/__tests__/app-name.test.ts`：覆盖默认名称、后端覆盖名称与副标题、副标题留空回退。

### 3.5 设计令牌（home theme-color）

- `packages/styles/src/theme.ts`：`brandTokens` 增加 `surface: readToken('--mud-color-surface')`；同步 `theme.d.ts` 与 `tokens.test.ts`（断言 `#fff`）。
- `home/src/main.ts`：启动时把 `meta[name="theme-color"]` 设为 `brandTokens.surface`，保持现有白色外观，只去掉字面量。

### 3.6 原生应用名（app）

- `app/capacitor.config.ts`：用 Vite 的 `loadEnv` 读取 `VITE_APP_TITLE` 作为 `appName`，读不到时直接报错（`.env` 是必提交文件）。
- 风险与验证：Capacitor 8 在 TypeScript 经典编译器可用时以 CJS 方式加载配置，`require('vite')` 依赖 Node 的 ESM 互操作；已用 `pnpm --dir app cap sync` 实测通过（配置成功加载，`appName` 解析为 `MudAdmin.net APP端`），Node 22.18+ 满足要求。

### 3.7 入口标签（home）

- `home/src/config.ts`：`ENTRY_TARGETS` 的 `label` 改为 `ADMIN_APP_SUFFIX` / `MOBILE_APP_SUFFIX`，与品牌常量同源。

## 4. 明确不做的部分

| 项 | 原因 |
| --- | --- |
| `appId`、`webDir`、原生工程目录 | 设备侧标识与构建布局，不是品牌文案 |
| 登录页 `LoginView` 品牌名 | 登录前没有访问令牌，读不到 `sys.brand.*`；admin/home 的登录页同样使用构建期名称 |
| admin 端 `index.html` 的英文 description | 本次范围只含 home/app；admin 行为保持不变 |
| `lang` 属性差异（`zh` / `zh-CN`） | 不属于品牌或配置重复 |

## 5. 验证门禁

```powershell
cd frontend
pnpm --dir home test:unit
pnpm --dir app test:unit
pnpm typecheck
pnpm check:boundaries
pnpm build:biz
pnpm build:app:h5
pnpm --dir app cap sync
```

验收点：

1. `home/dist/index.html`、`app/dist/index.html` 的标题与描述无 `%VITE_APP_*%` 残留，值为 `.env` 配置。
2. 构建产物中 `clientVersion` 为 `package.json` 版本；`.env*` 与 TS 中不再出现版本字面量（测试夹具除外）。
3. app 单测覆盖品牌名称派生（默认名、系统参数覆盖、副标题回退）；`MobileLayout` 的 `document.title` 与 `PageHeader` 共用同一 `useAppName()`。
4. `cap sync` 能正常加载配置且 `appName` 为 `.env` 中的标题。

### 5.1 实施结果（2026-12-03）

| 检查 | 结果 |
| --- | --- |
| `pnpm typecheck`（admin / home / app / packages） | 通过 |
| `pnpm lint` | 0 error（仅存量 21 warning），边界 / 重复 / API 漂移三查通过 |
| `pnpm --dir home test:unit` | 14 文件 100 用例通过 |
| `pnpm --dir app test:unit` | 18 文件 101 用例通过（含新增 `app-name.test.ts`） |
| `pnpm --dir packages/styles test:unit` | 5 用例通过（新增 `surface` 断言） |
| `pnpm build:biz` | 通过，产物标题/描述为 `.env` 值，`BIZ_APP_VERSION` 内联为 `1.0.0` |
| `pnpm build:app:h5` | 通过，产物 `APP_VERSION` 内联为 `1.0.0`，命名空间为 `mud-app-1.0.0-*` |
| `pnpm --dir app cap sync` | 通过，配置加载成功，`appName` 解析为 `MudAdmin.net APP端` |
| `pnpm test:unit`（全 workspace） | 各包全绿；admin `handler-select-modal.test.ts` 在全量并行下 5s 超时，单独复跑 3 用例通过，属既有偶发，与本次改动无关 |
