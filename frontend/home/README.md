# MudAdmin.Net 业务工作台（@mud/biz-web）

`frontend/home/` 是 MudAdmin.Net 的**业务端**：面向业务用户而非系统管理员，承载 AI 对话、文档、工作流、消息与个人中心等日常业务入口。
与管理端（`frontend/admin`）分离构建、独立部署，复用 `frontend/packages` 下的请求、会话、样式、UI、工作流、AI 与文档共享能力。

> workspace 总览见 [../README.md](../README.md)，项目总览见 [../../README.md](../../README.md)，跨目录约定见 [../../AGENTS.md](../../AGENTS.md)。

---

## 能力

| 能力           | 入口                                                                 | 说明                                                                                 |
| -------------- | -------------------------------------------------------------------- | ------------------------------------------------------------------------------------ |
| 工作台首页     | `/dashboard`                                                         | 业务概览、快捷入口                                                                   |
| AI 对话        | `ai/dialog/index`（菜单驱动）                                        | 智能体选择、会话历史、附件、SSE 流式回复                                             |
| AI 知识库      | `ai/knowledge/index`（菜单驱动）                                     | 只读浏览已授权知识库、查看引用与原文                                                 |
| 文档中心       | `document/list`、`document/favorite`、`document/recent`、`document/shared`、`document/recycle`（菜单驱动） | 我的文档、收藏、最近、共享、回收站；Office / PDF 预览与下载                          |
| 工作流         | `workflow/start/index`、`workflow/task/*`                            | 发起中心、待办 / 抄送 / 已办、在线表单办理、请假示例                                 |
| 消息中心       | `/messages`                                                          | 站内信、未读角标、SSE 实时推送                                                       |
| 业务应用入口   | 菜单驱动                                                             | 按角色授权展示可用业务应用；支持跳转管理端与移动端                                   |
| 个人中心       | `/profile`                                                           | 用户信息、偏好设置、修改密码、登出                                                   |
| 认证与异常页   | `/auth/login`、`/auth/entry`、`/403`、404                            | 登录、跨端入口、无权限与未找到                                                       |

---

## 技术栈

| 领域       | 选型                                                                 |
| ---------- | -------------------------------------------------------------------- |
| 框架       | Vue 3.5 + Vue Router 5 + Pinia 4                                     |
| 构建       | Vite 8.3（rolldown）+ TypeScript 6.0                                 |
| UI         | antdv-next 1.8 + `@mud/ui` / `@mud/shell`                            |
| 样式       | Tailwind CSS 4 + Sass                                                |
| 请求       | `@mud/core` runtime（alova + axios adapter）                         |
| 工作流     | `@mud/workflow`（API、核心逻辑、发起中心与办理视图）                 |
| AI / 文档  | `@mud/ai`、`@mud/documents`                                          |
| 国际化     | vue-i18n 11                                                          |
| 测试       | Vitest 5 + happy-dom + @vue/test-utils                               |

---

## 目录结构

```
home/
├── src/
│   ├── api/                  # 接口模块：core（auth/dict/menu）、system（user/message/business-app/social）、workflow、document
│   ├── components/           # 业务端私有组件
│   ├── constants/            # 常量
│   ├── core/                 # 偏好设置等运行时基础
│   ├── hooks/                # 组合式函数
│   ├── layouts/              # BasicLayout / AuthLayout
│   ├── locales/              # 文案与 i18n 初始化
│   ├── router/
│   │   ├── routes/           # core / dashboard / messages / workflow 静态路由
│   │   ├── access.ts         # 动态路由生成
│   │   ├── biz-menu-to-routes.ts # 后端业务菜单 → 通用路由
│   │   ├── component-views.ts    # 页面组件显式注册表
│   │   ├── guard.ts          # 登录态、动态路由、域与业务应用校验
│   │   └── redirect.ts       # 安全重定向
│   ├── services/             # 业务服务
│   ├── stores/               # auth / access / modules 等 Pinia store
│   ├── utils/                # 工具函数
│   ├── views/                # ai / dashboard / document / entry / messages / profile / workflow
│   ├── bootstrap.ts          # 应用装配
│   ├── config.ts             # 客户端 ID、命名空间、API 基址、入口地址
│   ├── main.ts               # 入口
│   └── runtime.ts            # 共享 runtime 实例与会话处理
├── .env / .env.development / .env.production
├── vite.config.ts
└── package.json
```

---

## 路由与菜单

- 核心路由（登录、跨端入口、403、404）与 dashboard / messages / workflow 静态路由在 `src/router/routes/`。
- 其余页面由后端 `getRouters` 下发业务域（`domain=biz`）菜单，经 `biz-menu-to-routes.ts` 转换后动态注册；业务应用（`businessAppId`）切换时会按授权重建路由。
- **页面组件必须显式登记**在 `src/router/component-views.ts`，与后端种子菜单的 `component` 对齐；未登记会回退 404。
- 路由守卫负责登录态、动态路由生成、域校验、业务应用授权与安全重定向；生成失败会清理本地会话并回到登录页。
- 新增业务页面：先在后端种子声明菜单与 `component`，再在 `component-views.ts` 登记同名视图。

---

## 环境变量

| 变量                        | 开发默认   | 生产默认     | 说明                                             |
| --------------------------- | ---------- | ------------ | ------------------------------------------------ |
| `VITE_PORT`                 | `5667`     | -            | 开发端口                                         |
| `VITE_BASE`                 | `/`        | `/biz/`      | 部署基址                                         |
| `VITE_ROUTER_HISTORY`       | 未设置（`history`） | 未设置（`history`） | 设为 `hash` 时切换为 hash 路由          |
| `VITE_BIZ_API_URL`          | `/dev-api` | `/prod-api`  | API 前缀                                         |
| `VITE_BIZ_ENABLE_ENCRYPT`   | `true`     | `false`      | 接口解密开关，需与后端 `ApiDecrypt:Enabled` 一致 |
| `VITE_BIZ_RSA_PUBLIC_KEY`   | 开发公钥   | 空           | 请求加密公钥，生产由部署注入                     |
| `VITE_BIZ_SSE_ENABLE`       | `true`     | `true`       | SSE 推送开关                                     |
| `VITE_BIZ_ADMIN_ENTRY_URL`  | `/admin/`  | `/admin/`    | 管理端入口地址                                   |
| `VITE_BIZ_APP_ENTRY_URL`    | `/m/`      | `/m/`        | 移动端入口地址                                   |
| `VITE_BIZ_STORE_SECURE_KEY` | -          | 必须注入     | 本地存储加密密钥（≥32 字节）                     |

开发环境 `/dev-api` 由 `vite.config.ts` 代理到 `http://127.0.0.1:5000`。

---

## 请求与会话

- `src/runtime.ts` 通过 `@mud/core` 的 `createRuntime` 创建唯一 runtime：统一 API 基址、clientId（`mud-biz-2026`）、版本号、接口解密、SSE、提示与存储。
- 访问令牌由 `RuntimeSession` 按 namespace 隔离，存储键为 `mud:${namespace}:access-token`；请求头携带 `Authorization: Bearer`、`ClientID`、`X-Client-Version`。
- 业务端当前不做前端 refreshToken 续期，401 通过 `clearExpiredSession` 清理会话并回到登录态。
- 平台级错误码（客户端停用、会话撤销、版本过低、域不匹配、入口无权限）由 `createPlatformErrorHandler` 统一处理：跳 403、提示或清理会话。
- 接口模块统一放 `src/api/`，不要另起请求实例；共享契约来自 `@mud/contracts`。

---

## 快速开始

在 `frontend/` 根执行：

```powershell
pnpm install
pnpm dev:biz    # http://localhost:5667
```

要求后端 `MudAdmin.Api` 已启动在 `http://127.0.0.1:5000`（或调整代理目标）。

构建与预览：

```powershell
pnpm build:biz
pnpm --dir home preview
```

生产部署基址为 `/biz/`，API 前缀默认 `/prod-api`；`VITE_BIZ_STORE_SECURE_KEY` 必须由部署环境注入。

---

## 测试与门禁

```powershell
pnpm --dir home typecheck
pnpm --dir home test:unit
pnpm --dir home lint
```

workspace 级完整门禁见 [../README.md](../README.md) 的「工程门禁」。

---

## 相关文档

| 文档                                                                                                             | 说明                       |
| ---------------------------------------------------------------------------------------------------------------- | -------------------------- |
| [../README.md](../README.md)                                                                                     | 前端 workspace 总览        |
| [../../README.md](../../README.md)                                                                               | 项目总览                   |
| [../../docs/frontend-split-implementation-plan.md](../../docs/frontend-split-implementation-plan.md)             | 三端拆分方案               |
| [../../docs/frontend-admin-biz-ui-unification-plan.md](../../docs/frontend-admin-biz-ui-unification-plan.md)     | 管理端与业务端 UI 统一     |
| [../../docs/workflow-start-center-redesign-plan.md](../../docs/workflow-start-center-redesign-plan.md)           | 发起中心与流程入口设计     |
| [../../docs/menu-permission-tri-client-plan.md](../../docs/menu-permission-tri-client-plan.md)                   | 菜单与角色权限三端适配     |

---

## 约定

- 注释、用户可见文案统一使用中文。
- 业务端只消费 `biz` 域菜单；管理端能力不在此端重复实现。
- 共享包禁止读取 `import.meta.env` 或使用 `@/` 别名，平台差异通过 props / provide 注入。
- 新增菜单页面必须同时更新后端种子与 `src/router/component-views.ts`。
