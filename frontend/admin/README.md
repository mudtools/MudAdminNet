# RuoYi.Net Admin

[RuoYi.Net](../../README.md) 的管理端前端。

本项目**基于 [bell-plus](https://gitee.com/dapppp/bell-plus) 修改而来**（作者 [dap](https://gitee.com/dapppp)）。
bell-plus 本身基于 [Vben 5.7](https://github.com/vbenjs/vue-vben-admin) 重构为单仓，并以
[antdv-next](https://www.antdv-next.cn/index-cn) 为基础组件库、配套 [Tailwind CSS v4](https://tailwindcss.com) 设计令牌体系。
本仓库在此基础上继续演进，接入 RuoYi.Net 的 .NET 10 后端（安装向导、调度中心、工作流设计器、AI 助手等）。

后端位于 [../../backend](../../backend)，跨目录约定见 [../../AGENTS.md](../../AGENTS.md)。

---

## 上游与致谢

| 层级       | 项目                                                                        | 许可证 |
| ---------- | --------------------------------------------------------------------------- | ------ |
| 直接上游   | [bell-plus](https://gitee.com/dapppp/bell-plus)（单仓版 vben5.7 + antdv-next） | MIT    |
| 原始上游   | [vue-vben-admin](https://github.com/vbenjs/vue-vben-admin)（Vben 5.7）        | MIT    |
| 工作流设计器 | [warm-flow](https://gitee.com/dromara/warm-flow)（`warm-flow-vue-designer` / `warm-flow-ui`） | 见上游仓库 |

- 本目录保留上游的 `LICENSE`（MIT，`Copyright (c) 2024-present, Vben`）与 `changelog.md`（记录单仓化重构过程）。
- `package.json` 中 `homepage` / `repository` 指向 bell-plus，`author` 为 `dap`，`license: MIT`。
- 详细改动记录见 [changelog.md](changelog.md) 与 [`.docs/`](.docs/)（含 `packages迁移方案.md`、`首屏体积相关.md`）。
- **工作流设计器**：前端流程设计器与流程图预览由 warm-flow 的 `warm-flow-vue-designer` / `warm-flow-ui` 原生化迁移而来
  （antdv-next 重写、移除 iframe 与 URL-token 透传），后端 `/warm-flow/**` 契约 1:1 对齐 warm-flow 上游。
  详见 [../../docs/workflow-frontend-migration-plan.md](../../docs/workflow-frontend-migration-plan.md)。

---

## 技术栈

| 领域        | 选型                                                                |
| ----------- | ------------------------------------------------------------------- |
| 框架        | Vue 3.5.46 + Vue Router 5.5.1 + Pinia 4.1.0                        |
| 构建        | Vite 8.3.8（rolldown）+ TypeScript 6.0.3                            |
| 组件库      | antdv-next 1.8.2 + @antdv-next/icons 1.1.2 + @antdv-next/x-markdown |
| 样式        | Tailwind CSS 4.3.3（CSS-first `@theme`）+ Sass 1.108                |
| 请求        | alova 3.5.3 + @alova/adapter-axios 2.0.19 + axios 1.19             |
| 表格        | vxe-table 4.20.9 + vxe-pc-ui + @vxe-ui/plugin-render-antd           |
| 表单/设计器 | @form-create/antdv-next 3.3.6 + form-create-antd-designer-next     |
| 富文本      | @tiptap/* 3.30.1（StarterKit + 高亮/图片/链接/对齐/下划线）         |
| 图表        | echarts 6.1.0（直接使用，未做二次封装）                             |
| 国际化      | vue-i18n 11.4.23 + @intlify/unplugin-vue-i18n                      |
| 加密        | crypto-js 4.2 + jsencrypt 3.5 + sm-crypto 0.5                      |
| 测试        | Vitest 5.1.1（happy-dom 21）+ @vue/test-utils 2.6                  |
| 规范        | ESLint 10.8 + Prettier 3.9 + Stylelint 17.14                       |
| 包管理      | pnpm 12.21.0（workspace 根，`packageManager` 锁定）                 |

---

## 环境要求

| 依赖    | 版本                        |
| ------- | --------------------------- |
| Node.js | `^22.18.0 \|\| ^24.0.0`    |
| pnpm    | `>= 11.0.0`（推荐 12.21.0） |
| Docker  | 可选（构建镜像）            |

`preinstall` 钩子强制只允许 pnpm（`only-allow pnpm`）。

```powershell
pnpm install
```

---

## 目录结构

```
frontend/admin/
├── build/                      # Vite 构建配置（plugins / config / tailwind 引用注入 / shims）
├── internal/                   # workspace 内部包
│   ├── lint-configs/eslint-config/    # @vben/eslint-config
│   ├── lint-configs/stylelint-config/ # @vben/stylelint-config
│   └── tsconfig/                      # @vben/tsconfig
├── scripts/                    # 脚本：lint.mjs / clean.mjs / check-catalog-updates.mjs / deploy/
├── public/                     # 静态资源
├── src/
│   ├── api/                    # 后端接口封装（77 文件，按业务域分目录）
│   ├── core/                   # 框架内核（迁移自 vben packages/）
│   │   ├── composables/  preferences/  shared/
│   │   └── ui/                # adapter/ layout/ menu/ popup/ tabs/
│   ├── components/             # 通用组件（access / page / table / vxe-table / tree / dict / upload / cropper / echarts / tiptap / json-preview / fallback / loading / global / user-info-cell）
│   ├── constants/  hooks/  icons/  layouts/  locales/
│   ├── router/                 # 路由：guard / access / routes
│   ├── stores/                 # Pinia（auth / access / user / tabbar / dict / notify / loading）
│   ├── styles/                 # Tailwind 入口、design tokens、antdv-next 覆盖
│   ├── types/  utils/          # 工具：http / encryption / sse / download / date / tree ...
│   ├── views/                  # 页面（306 文件）
│   ├── app.vue  bootstrap.ts  main.ts  preferences.ts
├── types/  index.html  vite.config.ts  vitest.config.ts
├── eslint.config.mjs  stylelint.config.mjs  .prettierrc.mjs  cspell.json
├── pnpm-workspace.yaml         # workspace 定义 + catalog 版本目录
├── .docs/                      # 上游改造方案文档（packages 迁移方案 / 首屏体积等）
├── changelog.md  LICENSE       # 上游变更记录与 MIT 许可证（Copyright (c) 2024-present, Vben）
```

---

## 常用命令

在 `frontend/admin/` 下执行：

| 命令                          | 说明                                                         |
| ----------------------------- | ------------------------------------------------------------ |
| `pnpm dev`                    | 开发模式（`vite --mode development`），默认 `http://localhost:5666` |
| `pnpm build`                  | 生产构建（`vite build --mode production`）                  |
| `pnpm build:test`             | 测试环境构建                                                  |
| `pnpm build:analyze`          | 构建并开启 bundle 可视化                                     |
| `pnpm preview`                | 预览构建产物                                                  |
| `pnpm typecheck`              | `vue-tsc --noEmit --skipLibCheck`                             |
| `pnpm lint`                   | prettier + eslint + stylelint 并行检查                       |
| `pnpm format`                 | 自动修复（stylelint --fix → prettier --write → eslint --fix） |
| `pnpm test:unit`              | Vitest 单元测试（`vitest run --dom`）                          |
| `pnpm check:cspell`           | 拼写检查                                                      |
| `pnpm clean`                  | 清理产物（`--del-lock` 同时删 lockfile）                      |
| `pnpm catalog:check`          | 检查 catalog 版本是否落后于 registry                          |
| `pnpm generate-offline-icons` | 生成离线图标集                                                |

单文件测试：

```powershell
pnpm vitest run --dom src/utils/__tests__/util.test.ts
```

---

## 与后端联调

### 开发代理

`vite.config.ts` 中 `/dev-api` 统一走前缀（含 `/ai` 对话与 SSE 流式端点，避免与静态资源路径冲突）：

```ts
'/dev-api': {
  changeOrigin: true,
  rewrite: (path) => path.replace(/^\/dev-api/, ''),
  target: 'http://127.0.0.1:5000',   // 联调 .NET 后端
  ws: true,
}
```

| 联调目标      | 代理 target                |
| ------------- | -------------------------- |
| .NET Api 直连 | `http://127.0.0.1:5000`   |
| 经绞杀者网关 | `http://127.0.0.1:5014`   |
| Java 存量源端 | `http://127.0.0.1:8080`   |

### 环境变量

| 文件                        | 关键变量                                                                                                             |
| --------------------------- | -------------------------------------------------------------------------------------------------------------------- |
| `.env`                      | `VITE_APP_TITLE`、`VITE_APP_NAMESPACE`、`VITE_APP_STORE_SECURE_KEY`                                                   |
| `.env.development`          | `VITE_PORT=5666`、`VITE_GLOB_API_URL=/dev-api`、`VITE_GLOB_ENABLE_ENCRYPT=true`、RSA 密钥对、`VITE_GLOB_APP_CLIENT_ID`、`VITE_GLOB_SSE_ENABLE=true` |
| `.env.production`           | `VITE_GLOB_API_URL=/prod-api`、`VITE_COMPRESS=gzip`、`VITE_ROUTER_HISTORY=history`、加密关闭                          |
| `.env.test` / `.env.analyze` | 各自的 API 前缀与 clientid                                                                                            |

> `VITE_GLOB_ENABLE_ENCRYPT` 必须与后端 `ApiDecrypt:Enabled` 一致。开发环境使用内置的 1024 位 RSA 密钥对，
> 与 `backend/src/RuoYi.Api/appsettings.Development.json` 成对；生产需按「2048 位 RSA 密钥对 + 后端同步开启」同批次注入。

---

## 核心机制

### 路由与菜单（后端菜单驱动）

- 静态核心路由在 `src/router/routes/core.ts`：`/`（BasicLayout）、`/auth/*`（登录 / 验证码登录 / 忘记密码）、`/social-callback`、`/install`，以及 404 兜底。
- 业务路由来自后端菜单：`GET /system/menu/getRouters` → `src/router/access.ts` 的 `generateAccess()` / `backMenuToVbenMenu()`，
  通过 `import.meta.glob('../views/**/*.vue')` 映射组件（`Layout`/`ParentView`/`RootMenu` → `BasicLayout`，`Link` → `BasicLayout`，`IFrameView` → `IFrameView`）。
- 守卫在 `src/router/guard.ts`：安装状态门禁（未安装跳 `/install`）→ 核心路由白名单直通 → 令牌校验 → 动态路由生成。
- 权限指令在 `src/components/access/`（`access-control.vue`、`directive.ts`、`use-access.ts`）。

### 状态管理

| Store                   | 职责                                   |
| ----------------------- | -------------------------------------- |
| `useAuthStore`          | 登录 / 登出 / refreshToken / 用户信息   |
| `useAccessStore`        | accessToken、权限码、菜单、动态路由      |
| `useUserStore`          | userInfo + userRoles                   |
| `useTabbarStore`        | 标签页状态（多标签、拖拽、keep-alive）   |
| `useDictStore`          | 字典选项缓存 + 请求去重锁              |
| `useNotifyStore`        | 通知中心（SSE 消息）                    |
| `useGlobalLoadingStore` | 全局 loading 遮罩                       |

`src/stores/setup.ts` 统一创建 Pinia，挂 `pinia-plugin-persistedstate`；生产环境用 `secure-ls`（AES 加密 + 压缩）持久化，
密钥来自 `VITE_APP_STORE_SECURE_KEY`。

### 请求与加密

统一入口 `src/utils/http/`（基于 alova + axios adapter）：

- `beforeRequest` 注入 `Authorization: Bearer`、`Accept-Language` / `Content-Language`、`ClientID`；
- POST/PUT 按开关走 **RSA + AES 混合加密**（AES-ECB/PKCS7），密钥经 `encrypt-key` 头传递；
- `responded` 阶段处理响应解密与 `{ code, msg, data }` 拆包；
- 额外导出 `getWithMsg` / `postWithMsg` / `putWithMsg` / `deleteWithMsg`（带统一提示）；
- 导出走 `buildExportRequestConfig`：POST 语义 + query 筛选 + blob + 60s 超时。

字段级加解密实现位于 `src/utils/encryption/`（`impl/aes.ts`、`impl/rsa.ts`、`impl/sm2.ts`、`impl/sm4.ts`）。

### SSE 推送

`src/utils/sse/`：`connection.ts`（建立连接）、`parse.ts`（帧解析）、`lifecycle.ts`（停止与清理）、
`notification.ts`（消息合并）、`url.ts`（`buildSseUrl`）、`use-notify-sse.ts`（组合式 Hook）。
访问令牌走请求头，不进 URL。

### 主题与样式

- **令牌真相源**：`src/app.vue` 的 `ConfigProvider` 设置 `theme.cssVar = { key: 'ant' }`、`hashed: false`，
  antdv-next 的 `--ant-*` 变量输出到 `:root`。
- **Tailwind 映射**：`src/styles/design/theme.css` 用 `@theme inline` 把 `--ant-*` 映射为 Tailwind 语义色
  （`--color-background`、`--color-primary`、`--color-destructive-*` 等），并定义 `@custom-variant dark (&:is(.dark *))`。
- **设计令牌**：`src/styles/design/design-tokens/{default.css,dark.css}`，覆盖 `:root` / `.light` / `.dark`。
- **Seed Token**：`src/hooks/use-antdv-next-tokens.ts` 从偏好设置取 `colorPrimary` / `colorSuccess` / `colorWarning` / `colorError` / `borderRadius` 注入 antd。
- **偏好设置**：`src/core/preferences/` + `src/preferences.ts`（项目默认值：主色 `#1476ff`、圆角 6、light 模式、标签页不持久化）；
  `mode: 'auto'` 时监听 `prefers-color-scheme` 跟随系统。
- **Tailwind v4 注意**：SFC `<style>` 块是独立 CSS module，`build/vite/plugins/tailwind-reference.ts` 会自动为使用 `@apply` 的块注入
  `@reference "@/styles/design/theme.css";`。
- **样式覆盖**：`src/styles/antdv-next/index.css`（菜单、FormItem 间距、暗色侧边栏等）。

### 国际化

- `src/locales/i18n.ts`：`createI18n({ globalInjection: true, legacy: false })`，语言包由 `import.meta.glob('./langs/**/*.json')` 加载。
- 语言包：`src/locales/langs/zh-CN/` 与 `en-US/`，各 11 个 JSON（authentication / common / component / demos / http / menu / page / pages / preferences / profile / ui）。
- 与 antdv-next、dayjs 联动（`loadAntdLocale` / `loadDayjsLocale`），切换组件 `src/layouts/widgets/language-toggle.vue`。

### 布局

`src/layouts/`：`auth.vue`（独立认证页）、`basic/`（主布局：header / menu / mixed-menu / extra-menu / content / tabbar）、
`iframe/`、`route-cached/`（keep-alive 路由缓存）、`widgets/`（面包屑、语言切换、布局切换、全局搜索、锁屏、通知、偏好设置、主题切换、用户下拉、版本轮询）。

---

## 业务页面

| 目录       | 内容                                                                                                        |
| ---------- | ----------------------------------------------------------------------------------------------------------- |
| `_core/`   | 框架级页面：登录 / 验证码登录 / 忘记密码 / OAuth 回调 / 安装向导（55KB）/ 个人中心 / 异常页（404、403、500、离线、敬请期待）/ 关于 |
| `system/`  | 用户、角色、部门、岗位、菜单、字典、参数、公告、客户端、社交登录、OSS 与 OSS 配置、AI 模型、模块种子         |
| `monitor/` | 服务器、缓存、在线用户、登录日志、操作日志、**调度中心**（概览 / 任务 / 执行历史 / 实例）                       |
| `workflow/`| 分类、流程定义、流程设计器（含仿制设计器 mimic）、表单、SpEL、实例、任务（待办 / 已办 / 抄送 / 全部）、请假示例 |
| `ai/`      | AI 助手对话页（多模型、会话、工具）                                                                           |
| `tool/gen/`| 代码生成：表结构导入、预览、下载、编辑生成配置                                                                  |
| `demo/`    | Demo 模块示例页面                                                                                            |

---

## 接口封装

`src/api/` 按后端路由分组：

| 目录        | 后端路径前缀                                                            |
| ----------- | ----------------------------------------------------------------------- |
| `core/`     | `/auth/*`、`/system/menu/getRouters`、`/system/user/getInfo`、上传、通知 |
| `install/`  | `/install/*`                                                            |
| `system/`   | `/system/*`、`/resource/oss*`、`/ai/model`                              |
| `monitor/`  | `/monitor/*`                                                            |
| `tool/gen/` | `/tool/gen/*`                                                           |
| `workflow/` | `/workflow/*`                                                           |
| `ai/chat/`  | `/ai/chat`、`/ai/config`、`/ai/preference`、`/ai/session`               |

> 约定：接口模块一律放在 `src/api/` 下，请求统一走 `src/utils/http`，不要另起 axios 实例。

---

## 质量门禁

```powershell
pnpm lint        # prettier --check + eslint + stylelint（并行，Promise.allSettled 汇总）
pnpm typecheck   # vue-tsc
pnpm test:unit   # vitest
```

- **ESLint**：`eslint.config.mjs` 来自 `@vben/eslint-config`，含 `noSelfBarrelImport` 规则——禁止目录内部引用自身 barrel
  （`src/<dir>/**` 不得 `import ... from '@/utils'` 这类写法），避免循环依赖。
- **Prettier**：`printWidth: 80`、单引号、分号、`trailingComma: 'all'`，插件 `prettier-plugin-tailwindcss`。
- **Stylelint**：`stylelint-config-standard` + `stylelint-config-recess-order`，并针对 Tailwind v4 放行 `apply` / `reference` / `plugin` / `theme` 等 at-rule。

### 测试

Vitest 配置 `vitest.config.ts`：`environment: 'happy-dom'`，`@` → `src` 别名。
现有 57 个 `.test.ts`，覆盖 22 个 `__tests__` 目录，重点在：

- 工作流仿制设计器：模型解析、校验、序列化、版本 diff、条件编辑；
- HTTP 层：查询序列化、导出契约；
- SSE：连接、帧解析、消息合并、URL 构造；
- 通用工具：树、日期、差异、DOM、堆栈、状态处理。

---

## 依赖管理

- 本目录是 **pnpm workspace 根**（`pnpm-workspace.yaml`：`internal/*`、`internal/lint-configs/*`、`scripts/*`）。
- `package.json` 中依赖统一写 `catalog:` 引用，**版本只写在 `pnpm-workspace.yaml` 的 `catalog:` 段**。
- 新增/升级依赖：`pnpm add -w <pkg>`。
- `overrides` 将 `antdv-next`、`pinia`、`vue`、`clsx`、`@form-create/antdv-next`、`@ctrl/tinycolor` 强制对齐到 catalog。
- `pnpm-lock.yaml` 已在 `.gitignore` 中，不提交。

---

## 部署

`scripts/deploy/` 提供：

| 文件                          | 用途                     |
| ----------------------------- | ------------------------ |
| `Dockerfile`                  | 构建静态资源镜像         |
| `nginx.conf`                  | Nginx 静态托管与反向代理 |
| `build-local-docker-image.sh` | 本地构建并推送镜像       |

生产构建 `pnpm build` 产物在 `dist/`，按 `VITE_GLOB_API_URL=/prod-api` 约定由网关/Nginx 转发到后端。

---

## 浏览器支持

由于使用 **Tailwind CSS v4**（依赖 `color-mix` / `@property` / `@layer`，无法 polyfill 降级），
构建 `target` 对齐 `es2022`，实际浏览器基线为：

| 浏览器          | 最低版本要求                         |
| --------------- | ------------------------------------ |
| Google Chrome   | 111（2023 年 3 月发布）              |
| Microsoft Edge  | 111（基于 Chromium，与 Chrome 同步） |
| Mozilla Firefox | 128（2024 年 7 月发布）              |
| Apple Safari    | 16.4（2023 年 3 月发布）             |

`.browserslistrc` 另声明 `> 1%` / `last 2 versions` / `not dead` / `not ie 11`。

---

## 约定

- 新增依赖使用 `pnpm add -w`，版本写进 `pnpm-workspace.yaml` 的 `catalog:`。
- 请求统一走 `src/utils/http`，接口模块放 `src/api/`。
- 业务页面放 `src/views/<模块>/`，框架级页面放 `src/views/_core/`。
- 通用组件优先复用 `src/components/`，框架级 UI 在 `src/core/ui/`。
- 注释与用户可见文案使用中文。
