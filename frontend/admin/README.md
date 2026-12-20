# MudAdmin 管理端

[MudAdmin](../../README.md) 的管理端前端，包名 `@mud/admin-web`，代码仓库：[mudtools/RuoYiPlusNet](https://gitee.com/mudtools/MudAdminNet)。

本目录是 `frontend/` pnpm workspace 的成员，不是 workspace 根。业务工作台位于 [`../home`](../home)，移动 APP 位于 [`../app`](../app)，共享包位于 [`../packages`](../packages)，根脚本和 catalog 位于 [`../package.json`](../package.json) 与 [`../pnpm-workspace.yaml`](../pnpm-workspace.yaml)。

本项目**基于 [bell-plus](https://gitee.com/dapppp/bell-plus) 修改而来**（作者 [dap](https://gitee.com/dapppp)）。bell-plus 本身基于 [Vben 5.7](https://github.com/vbenjs/vue-vben-admin) 重构为单仓，并以 [antdv-next](https://www.antdv-next.cn/index-cn) 为基础组件库、配套 [Tailwind CSS v4](https://tailwindcss.com) 设计令牌体系。本仓库在此基础上继续演进，接入 MudAdmin 的 .NET 10 后端（安装向导、调度中心、工作流设计器、AI 助手等）。

后端位于 [../../backend](../../backend)，跨目录约定见 [../../AGENTS.md](../../AGENTS.md)。

---

## 上游与致谢

| 层级 | 项目 | 许可证 |
| --- | --- | --- |
| 直接上游 | [bell-plus](https://gitee.com/dapppp/bell-plus)（单仓版 vben5.7 + antdv-next） | MIT |
| 原始上游 | [vue-vben-admin](https://github.com/vbenjs/vue-vben-admin)（Vben 5.7） | MIT |
| 工作流设计器 | [warm-flow](https://gitee.com/dromara/warm-flow)（`warm-flow-vue-designer` / `warm-flow-ui`） | 见上游仓库 |

- 本目录保留上游的 `LICENSE`（MIT，`Copyright (c) 2024-present, Vben`）与 `changelog.md`（记录单仓化重构过程）。
- `package.json` 中 `homepage` / `repository` 指向 bell-plus，`author` 为 `dap`，`license: MIT`。
- 详细改动记录见 [changelog.md](changelog.md) 与 [`.docs/`](.docs/)（含 `packages迁移方案.md`、`首屏体积相关.md`）。
- **工作流设计器**：前端流程设计器与流程图预览由 warm-flow 的 `warm-flow-vue-designer` / `warm-flow-ui` 原生化迁移而来（antdv-next 重写、移除 iframe 与 URL-token 透传），后端 `/workflow/designer/**` 提供原生化设计器契约。详见 [../../docs/specs/workflow-dingtalk-refactor/spec.md](../../docs/specs/workflow-dingtalk-refactor/spec.md)。

---

## 技术栈

| 领域 | 选型 |
| --- | --- |
| 框架 | Vue 3.5.46 + Vue Router 5.5.1 + Pinia 4.1.0 |
| 构建 | Vite 8.3.8（rolldown）+ TypeScript 6.0.3 |
| 组件库 | antdv-next 1.8.2 + @antdv-next/icons 1.1.2 + @antdv-next/x-markdown |
| 样式 | Tailwind CSS 4.3.3（CSS-first `@theme`）+ Sass 1.108 |
| 请求 | 共享 `@mud/core` runtime：alova 3.5.3 + @alova/adapter-axios + axios |
| 表格 | vxe-table 4.20.9 + vxe-pc-ui + @vxe-ui/plugin-render-antd |
| 表单/设计器 | @form-create/antdv-next 3.3.6 + form-create-antd-designer-next |
| 富文本 | @tiptap/* 3.30.1（StarterKit + 高亮/图片/链接/对齐/下划线） |
| 图表 | echarts 6.1.0（直接使用，未做二次封装） |
| 国际化 | vue-i18n 11.4.23 + @intlify/unplugin-vue-i18n |
| 加密 | crypto-js 4.2 + jsencrypt 3.5 + sm-crypto 0.5 |
| 测试 | Vitest 5.1.1（happy-dom 21）+ @vue/test-utils 2.6 |
| 规范 | ESLint 10.8 + Prettier 3.9 + Stylelint 17.14 |
| 包管理 | pnpm 12.21.0（workspace 根，`packageManager` 锁定） |

---

## 环境要求

| 依赖    | 版本                        |
| ------- | --------------------------- |
| Node.js | `^22.18.0 \|\| ^24.0.0`     |
| pnpm    | `>= 11.0.0`（推荐 12.21.0） |
| Docker  | 可选（构建镜像）            |

在 `frontend/` workspace 根执行安装。仓库通过根 `package.json` 的 `packageManager` 固定 pnpm 版本：

```powershell
pnpm install
```

---

## 目录结构

```
frontend/admin/
├── public/                     # 静态资源
├── src/
│   ├── api/                    # 后端接口封装，按业务域分目录
│   ├── components/             # 管理端业务与通用组件
│   ├── core/preferences/       # 管理端偏好扩展；共享偏好在 @mud/core/preferences
│   ├── constants/  hooks/  icons/
│   ├── layouts/                # 认证页、主布局与管理端 widgets；框架布局来自 @mud/shell
│   ├── locales/                # @mud/ui/locales 的包装入口
│   ├── router/                 # 路由：guard / access / routes / component-views
│   ├── stores/                 # 管理端 Pinia stores
│   ├── styles/global/          # 仅引入 @mud/styles/global
│   ├── types/  utils/          # 类型定义、SSE Hook 与管理端工具
│   ├── views/                  # 页面
│   ├── app.vue  bootstrap.ts  main.ts  preferences.ts
│   ├── runtime.ts              # 创建管理端 ApplicationRuntime
│   └── runtime-storage.ts      # namespace 与生产 SecureLS 存储
├── types/  index.html  vite.config.ts  vitest.config.ts  cspell.json
├── .docs/                      # 上游改造方案文档（packages 迁移方案 / 首屏体积等）
├── changelog.md  LICENSE       # 上游变更记录与 MIT 许可证（Copyright (c) 2024-present, Vben）
└── package.json                # @mud/admin-web 清单与包内命令
```

workspace 级工程配置位于 `../internal/`，根 lint / 测试 / 边界检查 / 部署脚本位于 `../scripts/`。HTTP、SSE、会话、加密、偏好、共享 UI、样式和布局实现分别由 `../packages/` 下的 `@mud/core`、`@mud/foundation`、`@mud/ui`、`@mud/styles`、`@mud/shell` 等包提供。

---

## 常用命令

workspace 根命令在 `frontend/` 下执行：

| 命令 | 说明 |
| --- | --- |
| `pnpm install` | 安装整个 workspace（锁文件不提交） |
| `pnpm dev:admin` | 启动管理端，`http://localhost:5666` |
| `pnpm build:admin` | 构建管理端 |
| `pnpm typecheck` | 递归检查所有子包 |
| `pnpm lint` | 边界 / 重复 / API 漂移检查 + prettier + eslint + stylelint |
| `pnpm format` | 自动修复（stylelint → prettier → eslint） |
| `pnpm test:unit` | 结构检查 + 门禁脚本测试 + 各包单元测试 |
| `pnpm check:boundaries` | 检查共享包、出口与依赖边界 |

管理端专属命令在 `frontend/admin/` 下执行：

| 命令                          | 说明                                       |
| ----------------------------- | ------------------------------------------ |
| `pnpm dev`                    | 开发模式，默认 `http://localhost:5666`     |
| `pnpm build`                  | 生产构建（`vite build --mode production`） |
| `pnpm build:test`             | 测试环境构建                               |
| `pnpm build:analyze`          | 构建并开启 bundle 可视化                   |
| `pnpm preview`                | 预览构建产物                               |
| `pnpm typecheck`              | `vue-tsc --noEmit --skipLibCheck`          |
| `pnpm lint` / `pnpm format`   | 委托 `../scripts/lint.mjs`                 |
| `pnpm test:unit`              | Vitest 单元测试（`vitest run --dom`）      |
| `pnpm check:cspell`           | 拼写检查                                   |
| `pnpm clean`                  | 委托 `../scripts/clean.mjs` 清理产物       |
| `pnpm catalog:check`          | 检查 catalog 版本是否落后于 registry       |
| `pnpm generate-offline-icons` | 生成离线图标集                             |

在 workspace 根运行管理端单文件测试：

```powershell
pnpm --dir admin test:unit src/api/__tests__/auth.test.ts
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

| 联调目标      | 代理 target             |
| ------------- | ----------------------- |
| .NET Api 直连 | `http://127.0.0.1:5000` |

### 环境变量

| 文件 | 关键变量 |
| --- | --- |
| `.env` | `VITE_APP_TITLE`、`VITE_APP_NAMESPACE`、`VITE_APP_STORE_SECURE_KEY` |
| `.env.development` | `VITE_PORT=5666`、`VITE_GLOB_API_URL=/dev-api`、`VITE_GLOB_ENABLE_ENCRYPT=true`、RSA 请求公钥、`VITE_GLOB_SSE_ENABLE=true` |
| `.env.production` | `VITE_GLOB_API_URL=/prod-api`、`VITE_COMPRESS=gzip`、`VITE_ROUTER_HISTORY=history`、加密关闭 |
| `.env.test` / `.env.analyze` | 各自的 API 前缀；客户端标识固定取 `@mud/foundation` 的 `CLIENT_IDS.admin` |

> `VITE_GLOB_ENABLE_ENCRYPT` 必须与后端 `ApiDecrypt:Enabled` 一致。开发环境使用内置的 1024 位请求/响应两套 RSA 密钥，分别与 `backend/hosts/MudAdmin.Api/appsettings.Development.json` 的请求私钥、响应公钥配对；生产需按「两套 2048 位 RSA 密钥 + 后端同步开启」同批次注入。

---

## 核心机制

### 路由与菜单（后端菜单驱动）

- 静态核心路由在 `src/router/routes/core.ts`：`/`（BasicLayout）、`/auth/*`（登录 / 验证码登录 / 忘记密码）、`/social-callback`、`/install`、`/403`，以及 404 兜底。
- 业务路由来自后端菜单：`GET /system/menu/getRouters` → `src/router/access.ts` 的 `generateAccess()` / `backMenuToVbenMenu()`。页面组件由 `src/router/component-views.ts` 的显式 `componentViews` 映射提供，不再通过 `import.meta.glob` 全量扫描（`Layout`/`RootMenu`/`Link` → `BasicLayout`，`IFrameView` → `IFrameView`）。
- 守卫在 `src/router/guard.ts`：安装状态门禁仅对 `mud-admin-2026` 生效；同时拒绝 `meta.domain !== 'admin'` 的业务域路由，再执行核心路由、令牌校验与动态路由生成。
- 权限指令在 `src/components/access/`（`access-control.vue`、`directive.ts`、`use-access.ts`）。

### 状态管理

| Store                   | 职责                                   |
| ----------------------- | -------------------------------------- |
| `useAuthStore`          | 登录 / 登出 / 拉取用户信息             |
| `useAccessStore`        | accessToken、权限码、菜单、动态路由    |
| `useUserStore`          | userInfo + userRoles                   |
| `useTabbarStore`        | 标签页状态（多标签、拖拽、keep-alive） |
| `useDictStore`          | 字典选项缓存 + 请求去重锁              |
| `useNotifyStore`        | 通知中心（SSE 消息）                   |
| `useGlobalLoadingStore` | 全局 loading 遮罩                      |

`src/stores/setup.ts` 的 `initStores()` 委托 `@mud/stores` 的 `installStores()`；`resetAllStores()` 先调用 `runtime.session.clear()` 和 `resetRoutes()`，再重置共享 Pinia 状态。访问令牌由 `@mud/core` 的 `RuntimeSession` 管理，存储键为 `mud:${namespace}:access-token`，管理端 auth store 不保存或刷新 `refreshToken`。生产存储由 `src/runtime-storage.ts` 使用 `secure-ls`（AES 加密 + 压缩），密钥来自 `VITE_APP_STORE_SECURE_KEY`；权限码与锁屏状态的持久化由共享 store 负责。

### 请求与加密

`src/runtime.ts` 使用 `@mud/core` 的 `createRuntime()` 创建管理端 runtime（超时 10 秒）。统一 HTTP 实现在 `../packages/core/src/runtime/http.ts`，API 模块直接从 `@/runtime` 使用 `runtime.http`：

- 请求阶段注入 `Authorization: Bearer`、`Accept-Language` / `Content-Language`、`ClientID`、`X-Client-Version`；可选注入 `Idempotency-Key` 与 `X-Expected-Version`；
- POST/PUT 仅在 `encrypt: true`、加密开关启用且密钥齐全时执行 **RSA + AES 混合加密**（AES-ECB/PKCS7），密钥经 `encrypt-key` 头传递；
- 响应阶段处理响应解密、`{ code, msg, data }` 拆包与统一 401 登出；
- 提供 `getWithMsg` / `postWithMsg` / `putWithMsg` / `deleteWithMsg`（带统一提示）；
- 导出走 `@mud/contracts/http` 的 `buildExportRequestConfig`：POST 语义 + query 筛选 + blob + 60s 超时，由 `src/api/helper.ts` 使用；
- 登录 / 登出分别走 `/auth/login`、`/auth/logout`；跨端授权票据走 `/auth/entry/ticket`、`/auth/entry/exchange`，业务端 clientId 为 `mud-biz-2026`。

字段级加解密实现位于 `../packages/foundation/src/encryption/`（AES / RSA / SM2 / SM4）。请求配置类型位于 `@mud/contracts/http`，新增接口不要另起 axios 实例。

### SSE 推送

共享连接实现位于 `../packages/core/src/sse/`（`connection.ts`、`parse.ts`、`notification.ts`、`url.ts` 等），由 `@mud/core` runtime 创建；管理端 `src/utils/sse/` 只保留 `use-notify-sse.ts` 组合式 Hook。默认连接路径为 `/resource/message`，访问令牌通过 `Authorization: Bearer` 请求头传递，不进 URL；`clientid` 与 `connectionId` 通过 Query 传递。

### 主题与样式

- **令牌真相源**：`src/app.vue` 的 `ConfigProvider` 设置 `theme.cssVar = { key: 'ant' }`、`hashed: false`，antdv-next 的 `--ant-*` 变量输出到 `:root`。
- **Tailwind 映射**：`../packages/styles/src/design/theme.css` 用 `@theme inline` 把 `--ant-*` 映射为 Tailwind 语义色，并定义暗色 `@custom-variant`；管理端 `vite.config.ts` 通过 `@mud/styles/design/theme.css` 引用该文件。
- **设计令牌**：`../packages/styles/src/design/design-tokens/{default.css,dark.css}`，覆盖 `:root` / `.light` / `.dark`。
- **Seed Token**：`src/hooks/use-antdv-next-tokens.ts` 从偏好设置取 `colorPrimary` / `colorSuccess` / `colorWarning` / `colorError` / `borderRadius` 注入 antd。
- **偏好设置**：共享实现位于 `@mud/core/preferences`，`src/core/preferences/` 与 `src/preferences.ts` 提供管理端扩展；`mode: 'auto'` 时跟随系统主题。
- **Tailwind v4 注意**：SFC `<style>` 块是独立 CSS module，`../internal/vite-config/src/plugins/tailwind-reference.ts` 会为使用 `@apply` 的块注入共享主题引用。
- **样式覆盖**：`../packages/styles/src/antdv-next/index.css`；`src/styles/global/index.scss` 只引入 `@mud/styles/global`。

### 国际化

- `src/locales/index.ts` 是 `@mud/ui/locales` 的包装入口，提供 `$t`、`antdLocale` 与 `setupI18n()`；共享实现采用 `globalInjection: true`、`legacy: false`。
- 语言包位于 `../packages/foundation/src/i18n/langs/zh-CN/` 与 `en-US/`（三端共用同一份文案），覆盖认证、公共组件、HTTP、菜单、页面、偏好、用户资料与 UI 等命名空间。
- 与 antdv-next、dayjs 的联动由共享 locale runtime 提供；布局内语言切换组件位于 `@mud/shell`。

### 布局

`src/layouts/`：`auth.vue` 提供独立认证页，`shell.ts` 通过 `@mud/shell` 的 `createShell()` 创建共享布局，`basic.vue` 作为主布局入口；共享包负责 header、menu、content、tabbar、iframe、路由缓存与通用 widgets。管理端 `widgets/` 主要补充锁屏、通知、用户下拉和版本检查等页面级组合。

---

## 业务页面

| 目录 | 内容 |
| --- | --- |
| `_core/` | 框架级页面：登录 / 验证码登录 / 忘记密码 / OAuth 回调 / 安装向导 / 个人中心 / 异常页（404、403、500、离线、敬请期待）/ 关于 |
| `system/` | 用户、角色、部门、岗位、菜单、字典、参数、公告、客户端、社交登录、OSS 与 OSS 配置、AI 模型、业务应用、模块种子 |
| `monitor/` | 服务器、缓存、在线用户、登录日志、操作日志、**调度中心**（概览 / 任务 / 执行历史 / 实例） |
| `workflow/` | 分类、流程定义、流程设计器（含仿制设计器 mimic）、表单、SpEL、实例、任务（待办 / 已办 / 抄送 / 全部）、请假示例 |
| `ai/` | AI 助手对话页（多模型、会话、工具） |
| `tool/gen/` | 代码生成：表结构导入、预览、下载、编辑生成配置 |

---

## 接口封装

`src/api/` 按后端路由分组：

| 目录 | 后端路径前缀 |
| --- | --- |
| `core/` | `/auth/*`、跨端 `/auth/entry/*`、`/system/menu/getRouters`、`/system/user/getInfo`、上传、通知 |
| `install/` | `/install/*` |
| `system/` | `/system/*`（含业务应用与模块种子）、`/resource/oss*`、`/ai/model` |
| `monitor/` | `/monitor/*` |
| `tool/gen/` | `/tool/gen/*` |
| `workflow/` | `/workflow/*` |
| `ai/chat/` | `/ai/chat`、`/ai/config`、`/ai/preference`、`/ai/session` |

> 约定：接口模块一律放在 `src/api/` 下，请求统一从 `@/runtime` 使用 `runtime.http`，不要另起 axios 实例。

---

## 质量门禁

在 `frontend/` workspace 根执行：

```powershell
pnpm lint           # 边界 / 重复 / API 漂移检查 + prettier --check + eslint + stylelint
pnpm format
pnpm typecheck      # 递归检查所有子包
pnpm test:unit      # 结构检查 + 门禁脚本测试 + 各包单元测试
pnpm check:boundaries
```

- **ESLint**：workspace 根 `../eslint.config.mjs` 基于 `@vben/eslint-config`，含 `noSelfBarrelImport` 规则，禁止目录内部引用自身 barrel。
- **Prettier**：workspace 根 `../.prettierrc.mjs` 定义格式规则，并使用 `prettier-plugin-tailwindcss`。
- **Stylelint**：workspace 根 `../stylelint.config.mjs` 组合标准与属性排序规则，并针对 Tailwind v4 放行 `apply` / `reference` / `plugin` / `theme` 等 at-rule。

### 测试

管理端 `vitest.config.ts` 使用 `environment: 'happy-dom'`，`@` → `src` 别名。重点覆盖：

- 工作流仿制设计器：模型解析、校验、序列化、版本 diff、条件编辑；
- 鉴权、HTTP 查询序列化与导出契约；
- 通知消息映射；SSE 连接、帧解析、消息合并与 URL 构造由 `@mud/core` 测试覆盖；
- 通用工具：树、日期、差异、DOM、堆栈、状态处理。

---

## 依赖管理

- workspace 根为 `../`，成员定义在 `../pnpm-workspace.yaml`（`admin`、`home`、`app`、`packages/*`、`internal/*`、`internal/lint-configs/*`、`scripts/*`）。
- 各包 `package.json` 的依赖统一写 `catalog:` 引用，**版本只写在 `../pnpm-workspace.yaml` 的 `catalog:` 段**。
- 在 `frontend/` 根新增/升级依赖：`pnpm add -w <pkg>`。
- `pnpm-lock.yaml` 已在 `.gitignore` 中，不提交。
- 共享包与 APP 的边界由 `pnpm check:boundaries` 校验；共享包不得读取应用环境变量或使用 `@/` 别名。

---

## 部署

workspace 级部署脚本位于 `../scripts/deploy/`：

| 文件 | 用途 |
| --- | --- |
| `Dockerfile` | 以 `frontend/` 为构建上下文，一条镜像构建三端 H5 |
| `nginx.conf` | Nginx 静态托管与反向代理 |
| `build-local-docker-image.sh` | 本地构建镜像（不推送），由 workspace 根 `pnpm docker:build:local` 调用 |

在 workspace 根执行 `pnpm build:admin`，管理端产物位于 `admin/dist/`，生产基址为 `/admin/`；按 `VITE_GLOB_API_URL=/prod-api` 约定由网关/Nginx 转发到后端。Dockerfile 同时构建业务端 `home/dist`（`/biz/`）和移动 H5 `app/dist`（`/m/`）。移动原生包需另行注入 HTTPS API 地址并构建，不包含在该 H5 镜像流程中。

---

## 浏览器支持

由于使用 **Tailwind CSS v4**（依赖 `color-mix` / `@property` / `@layer`，无法 polyfill 降级），构建 `target` 对齐 `es2022`，实际浏览器基线为：

| 浏览器          | 最低版本要求                         |
| --------------- | ------------------------------------ |
| Google Chrome   | 111（2023 年 3 月发布）              |
| Microsoft Edge  | 111（基于 Chromium，与 Chrome 同步） |
| Mozilla Firefox | 128（2024 年 7 月发布）              |
| Apple Safari    | 16.4（2023 年 3 月发布）             |

`.browserslistrc` 另声明 `> 1%` / `last 2 versions` / `not dead` / `not ie 11`。

---

## 约定

- 在 `frontend/` 根新增依赖使用 `pnpm add -w`，版本写进 `pnpm-workspace.yaml` 的 `catalog:`。
- 请求统一使用 `@/runtime` 暴露的 `runtime.http`，接口模块放 `src/api/`。
- 业务页面放 `src/views/<模块>/`，框架级页面放 `src/views/_core/`。
- 通用组件优先复用 `src/components/` 与 `@mud/ui`，框架布局和通用 widgets 复用 `@mud/shell`。
- 注释与用户可见文案使用中文。
