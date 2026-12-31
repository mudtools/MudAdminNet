# MudAdmin.Net 移动端（@mud/mobile-app）

`frontend/app/` 是 MudAdmin.Net 的**移动端**：同一套 Vue 代码同时构建 **H5** 与 **Capacitor 原生包**（Android / iOS）。
面向业务用户的移动作业场景，复用 `frontend/packages` 下的契约、请求、会话、样式、工作流与文档能力。

> workspace 总览见 [../README.md](../README.md)，项目总览见 [../../README.md](../../README.md)，跨目录约定见 [../../AGENTS.md](../../AGENTS.md)。

---

## 形态

- **H5**：构建基址 `/m/`，产物 `dist/`。
- **原生包**：Capacitor 8，AppId `net.mudadmin.app`，Web 目录 `dist/app`，构建基址 `./`。
- 原生构建必须注入完整 **HTTPS** API 地址；`pnpm build:app:native` 与 `pnpm cap:sync` 只负责资源构建与工程同步，不包含签名、真机安装与权限验收。

---

## 能力

| 能力           | 路由                                                       | 说明                                                             |
| -------------- | ---------------------------------------------------------- | ---------------------------------------------------------------- |
| 工作台首页     | `/`                                                        | 菜单授权驱动的宫格入口、消息角标、常用入口                       |
| 发起流程       | `/start`、`/start-form/:definitionId`                      | 可发起流程列表与在线表单填写                                     |
| 我的任务       | `/tasks/:kind(wait\|copy\|done)`、`/tasks/:kind/:taskId`   | 待办 / 抄送 / 已办及任务详情、审批操作                           |
| 文档中心       | `/documents`、`/documents/recycle`、`/documents/:id`       | 文档列表、回收站、详情与预览；分享落地页复用 `@mud/documents`   |
| AI 对话        | `/ai`                                                      | 智能体选择、会话、SSE 流式回复                                   |
| AI 知识库      | `/knowledge`                                               | 只读浏览已授权知识库与引用                                       |
| 消息           | `/messages`                                                | 站内信、未读角标、SSE / 原生推送                                 |
| 个人中心       | `/profile`、`/devices`                                     | 用户信息、偏好、登录设备管理、登出                               |
| 认证与异常页   | `/login`、`/session-expired`、`/403`、`/offline`、`/error` | 登录、会话过期、无权限、断网与启动失败                           |

- 菜单驱动页面按后端权限码校验：`workflow:task:start`、`document:list`、`document:recycle:list`、`ai:chat:use`、`ai:knowledge:apply`。
- APP **不做动态路由**：路由表保持静态，后端已授权菜单经 `src/workspace/entries.ts` 映射为首页宫格入口与深链白名单。

---

## 技术栈

| 领域       | 选型                                                                                  |
| ---------- | ------------------------------------------------------------------------------------- |
| 框架       | Vue 3.5 + Vue Router 5 + Pinia 4                                                      |
| 构建       | Vite 8.3 + TypeScript 6.0                                                             |
| 移动 UI    | Vant 4.10                                                                             |
| 原生容器   | Capacitor 8（App / Device / Network / PushNotifications）                             |
| 请求       | `@mud/core` runtime + `createMobileApi(runtime.http)`                                 |
| 样式       | `@mud/styles`（`tokens.css` / `mobile.css`）+ Vant 样式                               |
| 工作流     | `@mud/workflow/core`                                                                  |
| 文档       | `@mud/documents`（预览 / 分享）                                                       |
| 测试       | Vitest 5 + happy-dom                                                                  |

---

## 目录结构

```
app/
├── src/
│   ├── adapters/         # 移动端 UI 适配（Toast / Dialog）
│   ├── api/              # client.ts（MobileApi）与 documents.ts
│   ├── components/       # 移动端组件
│   ├── composables/      # 主题、网络等组合式能力
│   ├── core/             # 运行时基础
│   ├── layouts/          # MobileLayout（底部 Tabbar）
│   ├── native/           # device / lifecycle / push
│   ├── router/           # 静态路由表与守卫
│   ├── services/         # 推送同步、移动投影、runtime 网关
│   ├── session/          # SessionController（登录、刷新、登出）
│   ├── types/            # 注入键与移动端类型
│   ├── utils/            # 深链、幂等、错误上报等
│   ├── views/            # ai / auth / dashboard / devices / documents / errors / messages / profile / start / tasks
│   ├── workspace/        # 菜单 → 宫格入口映射与深链白名单
│   ├── App.vue
│   ├── config.ts         # 环境解析与启动校验
│   ├── main.ts           # 应用装配
│   ├── providers.ts      # provide 注入
│   └── runtime.ts        # runtime、存储与共享文案
├── .env / .env.development / .env.production / .env.native
├── capacitor.config.ts
├── vite.config.ts
└── package.json
```

---

## 启动流程

`src/main.ts` 依次完成：

1. `resolveAppConfig` 解析环境变量并校验 API 地址、加密公钥、命名空间；失败时渲染可读的「应用启动失败」页，避免白屏。
2. 创建浏览器存储、`createMobileRuntime`、Pinia、事件总线与网络监控。
3. 通过 `createMobileApi(runtime.http)` 封装移动端 API。
4. 创建 `SessionController`，安装路由守卫、原生生命周期与推送、主题与运行时投影。
5. 挂载应用。

---

## 会话与安全

- `src/session/controller.ts` 统一管理登录、引导、登出、**refresh token 一次性轮换**与设备 ID。
- 401 时先尝试 `/auth/refresh`：成功后重载当前页面重放请求；`sessionStorage` 限制最多 2 次，超过进入会话过期页，避免无限重载。续期请求单飞共享结果，并在登出/重登后丢弃迟到响应，避免二次轮换或回写已失效会话。
- 存储命名空间为 `VITE_APP_NAMESPACE-${环境}`，**不包含版本号**，保证升级后令牌、偏好、设备 ID 与幂等意图继续可用。
- 访问令牌通过 `Authorization: Bearer` 传递，SSE 令牌不进 URL；请求头同时携带 `ClientID`（`mud-app-2026`）与 `X-Client-Version`。
- 平台级错误码由 `@mud/core` 的 `createPlatformErrorHandler` 统一映射为提示、403 或会话清理。
- 原生推送与 SSE 归一化为同一套 `SSEMessage` 事件口径，保证首页角标与消息列表同步刷新。
- 文档分享链接在原生环境优先使用 `VITE_SHARE_BASE_URL`；未注入时按 API 域名推导同站管理端 `/admin/` 地址，H5 未注入时回退 `/admin/`（匿名落地页只在管理端注册）。

---

## 环境变量

| 变量                   | development | production | native                  | 说明                                             |
| ---------------------- | ----------- | ---------- | ----------------------- | ------------------------------------------------ |
| `VITE_API_BASE_URL`    | `/dev-api`  | `/prod-api`| 必须为完整 HTTPS 地址   | API 基址                                         |
| `VITE_SSE_ENABLED`     | `true`      | `true`     | `true`                  | SSE 推送开关                                     |
| `VITE_API_ENCRYPT`     | `true`      | 默认 `false` | 默认 `false`，建议注入 | 接口解密开关                                     |
| `VITE_RSA_PUBLIC_KEY`  | 开发公钥    | 由部署注入 | 由构建环境注入          | 请求加密公钥；开启加密时必填                     |
| `VITE_SHARE_BASE_URL`  | `http://localhost:5666/` | 默认 `/admin/` | 可选，完整 HTTPS      | 文档分享落地页基址（管理端公开地址）             |
| `VITE_APP_TITLE`       | 应用标题    | 同左       | 同左                    | H5 标题与 Capacitor 应用名（唯一来源）           |
| `VITE_APP_NAMESPACE`   | `mud-app`   | 同左       | 同左                    | 存储命名空间基名                                 |
| `VITE_DEV_API_PROXY`   | 可选        | -          | -                       | 覆盖开发代理目标，默认 `http://127.0.0.1:5000`   |

开发环境 `/dev-api` 由 `vite.config.ts` 代理到后端；H5 生产基址 `/m/`，原生构建基址 `./`。

---

## 快速开始

在 `frontend/` 根执行：

```powershell
pnpm install
pnpm dev:app    # http://localhost:5668（监听 0.0.0.0）
```

后端需已启动在 `http://127.0.0.1:5000`。

### H5 构建

```powershell
pnpm build:app:h5
```

### 原生构建与同步

```powershell
$env:VITE_API_BASE_URL = 'https://api.example.com'
pnpm build:app:native
pnpm cap:sync
```

首次接入原生工程：

```powershell
pnpm --dir app cap:add:android
pnpm --dir app cap:add:ios
pnpm --dir app cap:open:android
pnpm --dir app cap:open:ios
```

---

## 测试与门禁

```powershell
pnpm --dir app typecheck
pnpm --dir app test:unit
pnpm --dir app lint
```

workspace 级完整门禁见 [../README.md](../README.md) 的「工程门禁」。

---

## 相关文档

| 文档                                                                                                         | 说明                       |
| ------------------------------------------------------------------------------------------------------------ | -------------------------- |
| [../README.md](../README.md)                                                                                 | 前端 workspace 总览        |
| [../../README.md](../../README.md)                                                                           | 项目总览                   |
| [../../docs/frontend-mobile-app-remediation-plan.md](../../docs/frontend-mobile-app-remediation-plan.md)     | 移动端整改方案             |
| [../../docs/frontend-split-implementation-plan.md](../../docs/frontend-split-implementation-plan.md)         | 三端拆分方案               |
| [../../docs/menu-permission-tri-client-plan.md](../../docs/menu-permission-tri-client-plan.md)               | 菜单与角色权限三端适配     |

---

## 约定

- 注释、用户可见文案统一使用中文。
- 原生新增页面必须发版：路由保持静态，新增入口时同步更新 `src/workspace/entries.ts` 的宫格映射与深链白名单。
- 颜色只能使用 `--mud-*` 令牌（如 `var(--mud-color-primary)`），禁止写死 hex，保证换肤与暗色模式一致。
- APP 禁止依赖 antdv-next、`@mud/ui`、`@mud/shell`、`@mud/workflow/views` 等 PC UI 包。
- 共享包禁止读取 `import.meta.env` 或使用 `@/` 别名，平台差异通过 props / provide 注入。
- 原生构建不得提交真实密钥；`VITE_API_BASE_URL` 与加密公钥由构建环境注入。
