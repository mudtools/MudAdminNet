# MudAdmin.Net 前端

`frontend/` 是 MudAdmin.Net 的 **pnpm workspace** 根，包含三个应用、十二个共享包，以及 workspace 内部的构建 / 校验配置与门禁脚本。
三端共享请求、会话、样式、UI、工作流、AI 与文档能力，但各自独立构建、独立部署。

> 仓库总览见 [../README.md](../README.md)，跨目录约定见 [../AGENTS.md](../AGENTS.md)，后端约束见 [../backend/AGENTS.md](../backend/AGENTS.md)。

---

## 三端应用

| 应用                | 目录      | 技术栈                               | 开发端口 | 生产基址     | 定位与主要能力                                                                                                                       |
| ------------------- | --------- | ------------------------------------ | -------- | ------------ | ------------------------------------------------------------------------------------------------------------------------------------ |
| `@mud/admin-web`    | `admin/`  | Vue 3 + antdv-next（bell-plus / Vben 5.7 演进） | 5666     | `/admin/`    | 系统管理、组织与权限、统一资源授权、业务应用、单据规则、文档中心、AI 治理（模型/智能体/提示词/工具/MCP/知识库/用量）、工作流、监控、代码生成 |
| `@mud/biz-web`      | `home/`   | Vue 3 + antdv-next                   | 5667     | `/biz/`      | 业务工作台：首页、AI 对话与知识消费、文档中心（收藏/最近/共享/回收站）、工作流发起与待办、消息、个人中心、业务应用入口               |
| `@mud/mobile-app`   | `app/`    | Vue 3 + Vant + Capacitor             | 5668     | `/m/`（原生 `./`） | 移动 H5 与原生包：首页、AI 对话与知识、文档、待办、消息、设备、个人中心；AppId `net.mudadmin.app`，原生产物 `dist/app`               |

- 管理端上游保留 `admin/LICENSE`（MIT）与 `admin/changelog.md`，说明见 [admin/README.md](admin/README.md)。
- 业务端与移动端说明分别见 [home/README.md](home/README.md)、[app/README.md](app/README.md)。

---

## 共享包

| 包                 | 职责                                                                                                   | 主要导出                                                                 |
| ------------------ | ------------------------------------------------------------------------------------------------------ | ------------------------------------------------------------------------ |
| `@mud/contracts`   | 跨端契约与类型：HTTP、SSE、AI、文档、工作流 DTO                                                        | `.`、`./http`、`./sse`、`./ai`、`./document`、`./workflow`               |
| `@mud/core`        | 运行时基础：HTTP 客户端、SSE、会话、缓存、品牌、偏好、AI 与 SSE 逻辑                                    | `.`、`./branding`、`./cache`、`./composables`、`./preferences`、`./ai`、`./sse` |
| `@mud/foundation`  | 加密算法、i18n 数据、文档与核心纯函数                                                                   | `.`、`./core`、`./document`、`./encryption`、`./i18n`                    |
| `@mud/stores`      | Pinia 状态与持久化                                                                                     | `.`                                                                      |
| `@mud/styles`      | 设计令牌、Tailwind 主题、antdv 覆盖与全局样式                                                          | `.`、`./design/*`、`./tokens.css`、`./tailwind.css`、`./antdv.css`、`./mobile.css` |
| `@mud/ui`          | PC 共享 UI：页面骨架、搜索表单、数据表格、文档预览、图标选择、弹窗、布局等                              | `.`、`./business/*`、`./grid`、`./kit`、`./layout`、`./menu`、`./tabs`   |
| `@mud/shell`       | PC 应用外壳：路由、访问控制、认证、个人中心、错误兜底与通用挂件                                        | `.`、`./access`、`./auth`、`./router`、`./profile`、`./widgets`、`./fallback` |
| `@mud/workflow`    | 工作流 API、核心逻辑、设计器 / 办理视图与发起中心                                                      | `.`、`./api`、`./core`、`./provider`、`./views`、`./views/start`         |
| `@mud/ai`          | 三端复用的 AI 对话视图与视图级 composable                                                              | `.`、`./views`                                                           |
| `@mud/documents`   | 文档 API、Office / PDF / 图片 / 文本预览与公开分享                                                     | `.`、`./api`、`./preview`、`./share`                                     |
| `@mud/markdown`    | 无 UI 依赖的对话 Markdown 解析、安全策略与装饰管线（含 Mermaid）；`./vue` 提供渲染组件与双端共享编排 composable（支持文案/高亮/复制注入） | `.`、`./vue`、`./style.css`                                              |
| `@mud/selectors`   | 跨端通用选择器逻辑：数据源注入、分页水合与结果缓存（不含 UI）                                            | `.`                                                                      |

共享包禁止读取 `import.meta.env`、禁止使用应用别名 `@/`，也不得依赖具体应用的页面外壳；平台差异通过 props / provide 注入。APP 额外禁止依赖 antdv-next、`@mud/shell`、`@mud/ui`、`@mud/workflow/views` 等 PC UI 包。

---

## 内部配置与脚本

- `internal/tsconfig`（`@vben/tsconfig`）：统一 TypeScript 配置。
- `internal/vite-config`（`@vben/vite-config`）：PC 端（admin / home）共用的 Vite 构建配置与插件；移动端使用独立 Vite 配置。
- `internal/lint-configs/eslint-config`、`stylelint-config`：ESLint / Stylelint 配置。
- `scripts/`：workspace 级门禁与工具。
  - `check-boundaries.mjs`：共享包与 APP 依赖边界。共享包导出仅被单端引用的健康度告警默认不失败，用 `pnpm check:exports` 以严格模式运行。
  - `check-duplicates.mjs`：跨包重复代码检查。
  - `check-api-drift.mjs`：接口模块与契约漂移检查。
  - `check-secrets.mjs`：密钥与敏感配置扫描。
  - `check-i18n.mjs` / `check-i18n-namespaces.mjs`：中文硬编码扫描（含 `packages/shell/src`、`packages/ui/src`，存量白名单登记）与命名空间归属检查。
  - `check-size.mjs` / `check-artifacts.mjs`：产物体积与构建产物检查。
  - `lint.mjs`、`test-unit.mjs`、`clean.mjs`、`generate-offline-icons.js`。
  - 上述检查由 `pnpm check` 统一聚合，`pnpm lint` = `check` + prettier/eslint/stylelint。

---

## 环境要求

| 依赖    | 版本                                    |
| ------- | --------------------------------------- |
| Node.js | `^22.18.0 \|\| ^24.0.0`                 |
| pnpm    | `>= 11.0.0`（仓库锁定 `pnpm@12.21.0`）  |
| 后端    | `MudAdmin.Api` 默认监听 `http://127.0.0.1:5000` |

包版本统一写在 `pnpm-workspace.yaml` 的 `catalog:`，各 `package.json` 通过 `catalog:` 引用；`pnpm-lock.yaml` 已入库，修改依赖后同步更新并提交。

---

## 快速开始

在 `frontend/` 根执行：

```powershell
pnpm install
pnpm dev:admin  # 管理端，http://localhost:5666
pnpm dev:biz    # 业务工作台，http://localhost:5667
pnpm dev:app    # 移动 H5，http://localhost:5668
```

三端可分别启动。开发环境统一使用 `/dev-api` 前缀代理到 `http://127.0.0.1:5000`；APP 可用 `VITE_DEV_API_PROXY` 覆盖代理目标。

### 构建

```powershell
pnpm build:admin
pnpm build:biz
pnpm build:app:h5
```

### 原生包

原生构建必须先注入完整 HTTPS API 地址，产物输出到 `app/dist/app`：

```powershell
$env:VITE_API_BASE_URL = 'https://api.example.com'
pnpm build:app:native
pnpm cap:sync        # 同步到已有 Capacitor 原生工程
```

`build:app:native` 与 `cap:sync` 只完成资源构建和工程同步，不等同于真机安装、签名、权限或端到端验收。

---

## 环境变量与代理

### 管理端（`admin/`）

| 变量                      | 开发默认       | 生产默认     | 说明                                       |
| ------------------------- | -------------- | ------------ | ------------------------------------------ |
| `VITE_PORT`               | `5666`         | -            | 开发端口                                   |
| `VITE_GLOB_API_URL`       | `/dev-api`     | `/prod-api`  | API 前缀                                   |
| `VITE_BASE`               | `/`            | `/admin/`    | 部署基址                                   |
| `VITE_GLOB_ENABLE_ENCRYPT`| `true`         | `false`      | 接口解密开关，必须与后端 `ApiDecrypt:Enabled` 一致 |
| `VITE_GLOB_RSA_PUBLIC_KEY`| 开发密钥       | 空           | 请求加密公钥，仅开发环境内置               |
| `VITE_GLOB_SSE_ENABLE`    | `true`         | `true`       | SSE 推送开关                               |

### 业务工作台（`home/`）

| 变量                      | 开发默认       | 生产默认     | 说明                     |
| ------------------------- | -------------- | ------------ | ------------------------ |
| `VITE_PORT`               | `5667`         | -            | 开发端口                 |
| `VITE_BIZ_API_URL`        | `/dev-api`     | `/prod-api`  | API 前缀                 |
| `VITE_BASE`               | `/`            | `/biz/`      | 部署基址                 |
| `VITE_BIZ_ENABLE_ENCRYPT` | `true`         | `false`      | 接口解密开关             |
| `VITE_BIZ_SSE_ENABLE`     | `true`         | `true`       | SSE 推送开关             |
| `VITE_BIZ_ADMIN_ENTRY_URL`| `http://localhost:5666/` | `/admin/` | 管理端入口；同时作为文档分享落地页基址 |
| `VITE_BIZ_APP_ENTRY_URL`  | `/m/`          | `/m/`        | 跳转移动端入口           |

### 移动端（`app/`）

| 变量                | 开发默认   | 生产 / 原生                 | 说明                                     |
| ------------------- | ---------- | --------------------------- | ---------------------------------------- |
| `VITE_API_BASE_URL` | `/dev-api` | `/prod-api` / 完整 HTTPS 地址 | H5 用相对前缀；原生构建强制 HTTPS        |
| `VITE_SSE_ENABLED`  | `true`     | `true`                      | SSE 推送开关                             |
| `VITE_API_ENCRYPT`  | `true`     | 默认 `false`，生产注入      | 接口解密开关                             |
| `VITE_RSA_PUBLIC_KEY` | 开发密钥 | 生产由构建环境注入          | 请求加密公钥                             |

> 管理端与业务端生产部署必须分别注入独立的 `VITE_APP_STORE_SECURE_KEY` / `VITE_BIZ_STORE_SECURE_KEY`（≥32 字节）；仓库不保留可用密钥。

---

## 请求、会话与权限约定

- 请求实现统一在 `packages/core/src/runtime/http.ts`（alova + axios adapter），契约类型在 `@mud/contracts`，加密算法在 `@mud/foundation`；各端接口模块放在自己的 `src/api/`，不要另起请求实例。
- 访问令牌由 `@mud/core` 的 `RuntimeSession` 按 namespace 隔离，存储键为 `mud:${namespace}:access-token`；请求头使用 `Authorization: Bearer`、`ClientID`、`X-Client-Version`。
- SSE 令牌通过 `Authorization` 请求头传递，不进 URL；`clientid` / `connectionId` 走 Query。
- 管理端与业务端由 `createTokenRefresher`（`packages/core/src/runtime/token-refresh.ts`）在请求发出前、SSE 退避重连前按剩余有效期主动轮换：单飞 + Web Locks + BroadcastChannel 跨标签同步，续期成功回调各端 accessStore 驱动 SSE 用新令牌重连。401 先强制续期：续期成功后由传输层自动重放原请求一次（加密请求不重复加密），续期被服务端明确拒绝 / 无 refresh_token / 重放仍 401 才清会话；网络 / 超时 / 5xx 一律保留会话。`SESSION_TOKEN_ROTATED` 仅在无法重放时抛出。
- APP 关闭运行时续期（`tokenRefresh: false`，避免与一次性 refresh_token 争用），refresh 由 `app/src/session/controller.ts` 管理：401 先调 `/auth/refresh` 轮换（成功后重载页面重放请求），刷新失败才清会话。
- 三端 clientId 分别为 `mud-admin-2026`、`mud-biz-2026`、`mud-app-2026`；平台级错误码（`CLIENT_DISABLED` / `SESSION_REVOKED` / `CLIENT_VERSION_UNSUPPORTED` / `DOMAIN_MISMATCH` / `ENTRY_FORBIDDEN`）的行为映射只在 `@mud/core` 的 `createPlatformErrorHandler` 中维护。
- 登录 / 登出走 `/auth/login`、`/auth/logout`，跨端授权票据走 `/auth/entry/ticket` 与 `/auth/entry/exchange`。

---

## 工程门禁

```powershell
pnpm check             # 边界 / 重复 / API 漂移 / 密钥检查
pnpm lint              # check + prettier + eslint + stylelint
pnpm format            # 自动修复
pnpm typecheck         # 递归检查所有子包
pnpm test:unit         # check + 门禁脚本测试 + 各包单元测试
pnpm check:boundaries  # 仅共享包与 APP 依赖边界
pnpm check:dict-hardcode  # views 下硬编码枚举（选项数组 / Keys 映射）扫描，未登记即失败
pnpm check:dict-registry  # 种子字典类型与 DictEnum 双向一致性校验
pnpm gate              # 完整交付门禁：check / typecheck / lint / 单测 / 三端构建 / 体积 / 产物
```

> `pnpm gate` 包含 `build:app:native`，执行前需先注入 `VITE_API_BASE_URL`（完整 HTTPS 地址）。

单文件测试：

```powershell
pnpm --dir admin test:unit src/api/__tests__/auth.test.ts
```

新增或升级依赖使用 `pnpm add -w`，版本写入 `pnpm-workspace.yaml` 的 `catalog:`；修改共享包依赖后务必运行 `pnpm check:boundaries`。

---

## 目录结构

```
frontend/
├── admin/            # @mud/admin-web 管理端
├── home/             # @mud/biz-web 业务工作台
├── app/              # @mud/mobile-app 移动端（H5 + Capacitor）
├── packages/         # 十二个共享包
├── internal/         # @vben/tsconfig、@vben/vite-config、ESLint / Stylelint 配置
├── scripts/          # 边界 / 重复 / 密钥 / API 漂移 / 产物 / 体积门禁与工具
├── eslint.config.mjs
├── stylelint.config.mjs
├── pnpm-workspace.yaml
└── package.json      # workspace 根脚本
```

---

## 相关文档

| 文档                                                                                        | 说明                                       |
| ------------------------------------------------------------------------------------------- | ------------------------------------------ |
| [../README.md](../README.md)                                                                | 项目总览                                   |
| [../AGENTS.md](../AGENTS.md)                                                                | 硬约束、命令与阅读路由                     |
| [../backend/AGENTS.md](../backend/AGENTS.md)                                                | 后端约束（联调时确认接口语义与权限模型）   |
| [../docs/需求说明-01-系统基础设施.md](../docs/需求说明-01-系统基础设施.md)                   | §FR-15 三端前端底座：请求、会话、错误码     |
| [admin/README.md](admin/README.md)                                                          | 管理端说明与上游致谢                       |
| [home/README.md](home/README.md)                                                            | 业务工作台说明                             |
| [app/README.md](app/README.md)                                                              | 移动端说明                                 |

---

## 约定

- 注释、用户可见文案统一使用中文。
- 共享包保持平台无关：不读 `import.meta.env`、不使用 `@/` 别名、不依赖具体应用的外壳组件。
- 请求、会话、加密、平台错误码只在共享层维护，各端只做注入与展示适配。
- 提交前最少运行 `pnpm lint`、`pnpm typecheck`、`pnpm test:unit`；完整交付运行 `pnpm gate`。
