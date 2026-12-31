# AGENTS.md — MudAdmin.Net 前端

`frontend/` 是 MudAdmin.Net 的 **pnpm workspace** 根：包含管理端 / 业务工作台 / 移动端三个独立应用，以及 12 个 `@mud/*` 共享包和 workspace 级门禁脚本。三端共享请求、会话、权限、样式、UI、工作流、AI 与文档能力，但各自独立构建、独立部署。

本文件是前端目录面向代码代理的协作入口。项目总览见 [`README.md`](README.md)，跨目录硬约束见 [`../AGENTS.md`](../AGENTS.md)，后端约束见 [`../backend/AGENTS.md`](../backend/AGENTS.md)，能力验收口径以 `../docs/需求说明-01` ~ `06` 为准。子文档与 `package.json` / `scripts/` / 门禁测试不一致时，以实际脚本和门禁为准，并在同次改动中修正文档。

## 1. 阅读路由

| 改动范围 | 必读 |
| --- | --- |
| 任意前端代码 | 本文件 + [`README.md`](README.md)；涉及跨目录约定时读 [`../AGENTS.md`](../AGENTS.md) |
| 管理端页面、菜单、布局 | [`admin/README.md`](admin/README.md) + 本文件 §4 / §5 |
| 业务工作台页面、菜单 | [`home/README.md`](home/README.md) + 本文件 §4 / §5 |
| 移动端 H5 / 原生 / 会话 | [`app/README.md`](app/README.md) + 本文件 §4 / §5 |
| 共享包 `packages/*` | 本文件 §2 / §5；修改运行时先读 `packages/core/src/runtime/`，修改契约先读 `packages/contracts/src/` |
| 接口联调与权限码 | 本文件 §5.2 / §5.4 + `../backend/AGENTS.md` + `../docs/需求说明-01-系统基础设施.md` / `02-组织机构权限架构.md` |
| 能力需求与验收口径 | `../docs/需求说明-01-系统基础设施.md` ~ `06-AI知识库.md`（过程方案与审查要点已融入各文档主内容） |
| 文档 / 工作流 / AI / AI 知识库页面 | `../docs/需求说明-04-文档管理.md` / `03-工作流.md` / `05-AI.md` / `06-AI知识库.md` |
| 前后端共享夹具 | `../docs/contracts/*.json` 由测试从仓库根加载，**不得移动、改名或删除** |

## 2. 仓库地图

### 三端应用

| 目录 | 包名 | 技术栈 | 开发端口 | 生产基址 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `admin/` | `@mud/admin-web` | Vue 3 + antdv-next | 5666 | `/admin/` | 管理端：系统管理、权限、资源授权、文档、AI 治理、工作流、监控、代码生成；后端菜单驱动路由 |
| `home/` | `@mud/biz-web` | Vue 3 + antdv-next | 5667 | `/biz/` | 业务工作台：AI 对话、文档中心、工作流发起/待办、消息、个人中心；只消费 `biz` 域菜单 |
| `app/` | `@mud/mobile-app` | Vue 3 + Vant + Capacitor | 5668 | `/m/`（原生 `./`） | 移动 H5 与原生包：静态路由、无动态路由；原生构建产物在 `app/dist/app` |

- 管理端保留上游 `admin/LICENSE`（MIT）与 `admin/changelog.md`，改造说明见 [`admin/README.md`](admin/README.md)。
- 移动端 AppId 为 `net.mudadmin.app`；原生构建必须注入完整 HTTPS 地址的 `VITE_API_BASE_URL`。

### 共享包（`packages/`）

| 目录 | 包名 | 职责与关键约束 |
| --- | --- | --- |
| `contracts/` | `@mud/contracts` | 跨端 DTO/HTTP/SSE/AI/文档/工作流契约；禁止依赖 UI 运行时 |
| `core/` | `@mud/core` | 运行时基础：`runtime/http.ts`、SSE、会话、令牌续期、缓存、品牌、偏好、AI 与推送同步状态机 |
| `foundation/` | `@mud/foundation` | 加密算法、i18n 语言包与命名空间、权限常量和字典登记、文档纯函数；禁止依赖 UI 运行时 |
| `stores/` | `@mud/stores` | Pinia 共享状态与持久化 |
| `styles/` | `@mud/styles` | 设计令牌、Tailwind 主题、antdv 覆盖、移动端全局样式（`tokens.css` / `tailwind.css` / `antdv.css` / `mobile.css`） |
| `ui/` | `@mud/ui` | PC 共享 UI：页面骨架、搜索表单、数据表格、文档预览、弹窗、布局等；APP 禁止依赖 |
| `shell/` | `@mud/shell` | PC 应用外壳：路由、访问控制、认证、个人中心、错误兜底与通用挂件；APP 禁止依赖 |
| `workflow/` | `@mud/workflow` | 工作流 API、`core` 纯逻辑、设计器/办理视图与发起中心；`src/core` 只能依赖 `@mud/contracts` / `@mud/foundation` |
| `ai/` | `@mud/ai` | 三端复用的 AI 对话视图与视图级 composable；APP 只能使用不含 PC 依赖的入口，禁止 `@mud/ai/views` |
| `documents/` | `@mud/documents` | 文档 API、Office / PDF / 图片 / 文本预览与公开分享 |
| `markdown/` | `@mud/markdown` | 无 UI 依赖的 Markdown 解析、安全策略与装饰管线；`./vue` 提供渲染组件与共享编排 composable（支持文案/高亮/复制注入） |
| `selectors/` | `@mud/selectors` | 跨端通用选择器逻辑：数据源注入、分页水合与结果缓存（不含 UI） |

### 工程配置与脚本

| 路径 | 职责 |
| --- | --- |
| `internal/tsconfig/` | `@vben/tsconfig` 统一 TypeScript 配置 |
| `internal/vite-config/` | PC 端（admin / home）共用 Vite 构建配置与插件；移动端使用独立 Vite 配置 |
| `internal/lint-configs/` | ESLint / Stylelint 配置 |
| `scripts/check-boundaries.mjs` | 共享包 / 三端依赖边界、PC 包隔离、APP 原子类、共享包业务字面量与循环依赖检查 |
| `scripts/check-api-drift.mjs` | 静态 API 端点与后端 OpenAPI 基线比对 |
| `scripts/check-permissions.mjs` / `gen-permissions.mjs` | 权限码引用、生成物漂移与基线一致性检查 / 生成权限常量 |
| `scripts/check-dict-registry.mjs` / `check-dict-hardcode.mjs` | 种子字典与 `DictEnum` 双向校验 / views 硬编码枚举扫描 |
| `scripts/check-i18n.mjs` / `check-i18n-namespaces.mjs` / `check-i18n-keys.mjs` | 中文硬编码扫描（三端 + `packages/shell` / `packages/ui`，存量白名单登记）/ 语言包命名空间归属校验 / 变更代码新增 `t()` 字面量词条的存量存在性校验（diff 增量，无 git 环境跳过） |
| `scripts/check-component-budgets.mjs` | 受控目录的组件结构预算检查 |
| `scripts/check-duplicates.mjs` | 跨包 / 跨应用重复代码检查 |
| `scripts/check-size.mjs` / `check-artifacts.mjs` | 构建物体积与部署产物串端/缺失检查 |
| `scripts/check-secrets.mjs` | 私钥与前端敏感密钥扫描 |
| `scripts/lint.mjs` / `test-unit.mjs` / `gates` 自测 | Prettier + ESLint + Stylelint / 全 workspace 单测 / 门禁脚本自身测试 |
| `scripts/component-budgets.json`、`dict-hardcode-allowlist.json`、`i18n-hardcode-whitelist.json`、`size-baseline.json` | 门禁基线或豁免配置；修改必须说明原因并人工复核，不得用于掩盖新增违规 |

- 依赖版本统一写在 `pnpm-workspace.yaml` 的 `catalog:`，各 `package.json` 只引用 `catalog:`；`pnpm-lock.yaml` 已入库，修改依赖后必须同步更新并提交。
- 环境要求：Node.js `^22.18.0 || ^24.0.0`，pnpm `>= 11.0.0`（仓库锁定 `pnpm@12.21.0`）。

## 3. 常用命令与交付门禁

在 `frontend/` 根执行：

```powershell
pnpm install
pnpm dev:admin        # 5666
pnpm dev:biz          # 5667
pnpm dev:app          # 5668
pnpm build:admin
pnpm build:biz
pnpm build:app:h5     # 输出 app/dist
pnpm cap:sync         # 同步 Capacitor 原生工程

pnpm lint && pnpm typecheck && pnpm test:unit   # 常规交付门禁
pnpm gate             # 全量：check + typecheck + lint + 单测 + 三端构建 + 体积/产物检查

pnpm --dir admin test:unit src/api/__tests__/auth.test.ts   # 单文件测试
```

原生构建与同步：

```powershell
$env:VITE_API_BASE_URL = 'https://api.example.com'
pnpm build:app:native
pnpm cap:sync
```

> `pnpm gate` 包含 `build:app:native`，执行前必须先注入完整 HTTPS 地址的 `VITE_API_BASE_URL`；`build:app:native` 与 `cap:sync` 不等同于真机安装、签名、权限或端到端验收（人工检查）。

`pnpm check` 实际聚合以下 11 项，任一失败即阻断：

```text
check:boundaries → check:dup → check:api-drift → check:permissions → check:secrets
→ check:i18n → check:i18n-namespaces → check:i18n-keys → check:component-budgets
→ check:dict-hardcode → check:dict-registry
```

| 命令 | 实际内容 |
| --- | --- |
| `pnpm check` | 上述 11 项检查 |
| `pnpm lint` | `pnpm check` + `node scripts/lint.mjs`（Prettier、ESLint、Stylelint 并行检查） |
| `pnpm format` | `stylelint --fix` → `prettier --write` → `eslint --fix`（不代替 `pnpm check`） |
| `pnpm typecheck` | `pnpm -r --if-present typecheck`，三端与各包执行 `vue-tsc` / `tsc` |
| `pnpm test:gates` | `node --test scripts/check-*.test.mjs`，验证门禁脚本本身 |
| `pnpm test:unit` | `pnpm check` + `pnpm test:gates` + `node scripts/test-unit.mjs`（递归跑各包 / 各端 `test:unit`） |
| `pnpm check:exports` | 以 `--strict-exports` 运行边界检查，把"共享包导出仅被单端引用"告警升级为失败 |
| `pnpm gate` | `check` + `typecheck` + `lint.mjs` + `test:gates` + `test-unit` + `build:admin` / `build:biz` / `build:app:h5` / `build:app:native` + `check:size` + `check:artifacts` |

- `pnpm check:api-drift` 读取 `../backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json`；后端接口变更后先在后端更新契约基线（`./tools/contract-gate.ps1` 审查 diff），再跑前端检查。
- 后端新增或修改权限后，先更新 `../backend/tests/MudAdmin.ContractTests/Baselines/permissions.baseline.json`，再执行 `pnpm gen:permissions`。
- 后端安装种子字典变更后必须同步 `packages/foundation/src/core/constants/dict-enum.ts` 并跑 `pnpm check:dict-registry`；消费方索引见 `../docs/字典消费方索引.md`。
- 新增或升级依赖在仓库使用 `pnpm add -w`，版本写入 `pnpm-workspace.yaml` 的 `catalog:`；各 `package.json` 不写具体版本。
- `pnpm gate` 之前不需要手工清理 `artifacts/`；`check:size` 与 `check:artifacts` 依赖三端构建产物，单独执行前必须先完成对应构建。

## 4. 应用约定

### 路由、菜单与页面

- **管理端**：按后端菜单动态生成路由；页面组件在 `admin/src/router/component-views.ts` 显式登记，新增菜单页面必须同步后端种子与组件登记。
- **业务工作台**：只消费 `domain=biz` 菜单，经 `home/src/router/biz-menu-to-routes.ts` 转成路由；页面组件必须在 `home/src/router/component-views.ts` 登记，未登记回退 404；新增业务页面同样先改后端种子再登记视图。
- **移动端**：**不做动态路由**，路由表保持静态；后端已授权菜单经 `app/src/workspace/entries.ts` 映射为首页宫格入口与深链白名单。原生新增页面必须发版，并同步入口映射与深链白名单。
- 接口模块放各端 `src/api/`（管理端按业务域分目录；移动端为 `app/src/api/client.ts` 等）；页面放各端 `src/views/`，管理端框架级页面放 `src/views/_core/`。
- 三端共享逻辑优先收敛到 `packages/*`，不要在三端各写一份；跨应用重复实现由 `pnpm check:dup` 检查。

### 请求、契约与鉴权

- 请求只走 `@mud/core` 的 `runtime.http`（实现 `packages/core/src/runtime/http.ts`），由各端 `createRuntime` 装配；**禁止 `new axios` 或另起请求实例**。契约类型来自 `@mud/contracts`，加密算法来自 `@mud/foundation`。
- 接口模块、共享包源码中通过 `runtime.http.*`、`alovaInstance.*` / `client.*` 或 `commonExport` 写出的静态端点必须存在于 OpenAPI 基线，否则 `pnpm check:api-drift` 失败；动态路径无法静态判定，不要把真实端点拼成无法追踪的字符串。
- 权限码只能在 `@mud/foundation` 生成常量/路由表中引用，源码（三端 + 共享包）中的静态权限码必须命中 `permissions.baseline.json`，否则 `pnpm check:permissions` 失败；**禁止手改** `packages/foundation/src/core/constants/permission-codes.ts` 与 `permission-dependencies.ts`，只通过 `pnpm gen:permissions` 生成。
- `packages/foundation/src/core/constants/dict-enum.ts` 是前端字典类型唯一登记处；新增/删除后端种子字典类型必须同步登记（纯演示类型需 `Demo: true`，不强制）；业务枚举必须走字典渲染，views 下 `*Options` 选项数组与 `*Keys: Record<..., string>` 标签映射会被 `pnpm check:dict-hardcode` 拦截，确属 UI 偏好/协议常量的写入 `scripts/dict-hardcode-allowlist.json` 并写明原因。
- 语言包位于 `packages/foundation/src/i18n/langs/{zh-CN,en-US}/`，命名空间登记在 `packages/foundation/src/i18n/namespaces.json`。三端源码与共享包（`packages/shell/src`、`packages/ui/src`）用户可见中文走 vue-i18n（`pnpm check:i18n` 扫描 `admin/src/views`、`home/src`、`app/src`、`packages/shell/src`、`packages/ui/src`，注释不计；日志等特殊场景用 `i18n-ignore` 标注并人工复核；`scripts/i18n-hardcode-whitelist.json` 仅登记 `packages/ui/src` 存量待迁移文件，新增违规不得加入白名单）；共享包只能引用 `core` 命名空间，各端只能引用 `core` + 自身命名空间（`pnpm check:i18n-namespaces`）。种子菜单 `I18nKey` 与前端语言包双向一致由后端 `MenuI18nSeedArchitectureTests` 守护；变更代码新增的 `t('...')` 字面量词条必须已存在于 zh-CN 语言包，由 `pnpm check:i18n-keys`（git diff 增量）拦截，无 git 环境自动跳过。

### 会话、错误与推送

- 访问令牌由 `@mud/core` 的 `RuntimeSession` 按 namespace 隔离，存储键为 `mud:${namespace}:access-token`、`mud:${namespace}:refresh-token` 等；请求头使用 `Authorization: Bearer`、`ClientID`、`X-Client-Version`。不要自造存储键或绕过 namespace。
- 三端 clientId 固定为 `mud-admin-2026` / `mud-biz-2026` / `mud-app-2026`，必须与后端种子客户端一致。
- 401 由 `packages/core/src/runtime/http.ts` 统一处理：带令牌请求发前先 `ensureFreshToken`；401 时强制续期一次，成功且可重放时自动重放原请求一次（加密请求不重复加密）；续期因网络/超时/5xx/429 暂时不可用保留会话；服务端明确拒绝、无 `refresh_token` 或重放后仍 401 才触发未授权处理。**禁止在任何失败分支无条件清会话**（开发期后端重启会频繁踢下线）。
- 管理端与业务端通过 `createRuntime` 默认接入 `createTokenRefresher`（`packages/core/src/runtime/token-refresh.ts`，单飞 + Web Locks + BroadcastChannel 跨标签同步）；移动端显式 `tokenRefresh: false`，由 `app/src/session/controller.ts` 管理一次性 refresh。修改续期链路必须保持三端不重复轮换同一个一次性 refresh_token。
- 平台级错误码 `CLIENT_DISABLED` / `SESSION_REVOKED` / `VERSION_UNSUPPORTED` / `DOMAIN_MISMATCH` / `ENTRY_FORBIDDEN` 到动作的解析只在 `packages/core/src/runtime/error-codes.ts` 的 `resolvePlatformError`，执行映射只在 `platform-error-handler.ts` 的 `createPlatformErrorHandler` 维护；端侧只注入清会话 / 403 / 提示回调，不要在各端重写 if/else。
- SSE 访问令牌只走 `Authorization` 请求头，**不进 URL**；`clientid` / `connectionId` 走 Query。`kicked` 只停本端连接并透出原因、不得触发登出；只有 `revoked` 才触发会话失效清理。推送状态机统一在 `packages/core/src/runtime/push-sync.ts`，端侧只注入差异行为。
- 平台级错误/会话失效后的路由落地（登录页提示、403、会话过期页或错误页等）沿用各端现有处理，不要在共享包内直接依赖应用路由。

### 样式与组件

- 移动端（`app/src/**/*.vue`）**禁止 Tailwind 原子类**，改用语义类 + `--mud-*` token；由 `pnpm check:boundaries` 拦截。颜色约定只使用 `--mud-*` 令牌（人工检查），保证换肤与暗色模式一致。
- PC 共享 UI 复用 `@mud/ui` 与 `@mud/shell` 的布局/挂件，不要在业务页面重复实现外壳；移动端使用 Vant 与 `@mud/styles/mobile.css`，禁止依赖 PC 包。
- 组件结构预算由 `pnpm check:component-budgets` 守护：仅扫描 `scripts/component-budgets.json` 的 `watchedRoots`。默认 SFC 600 行、`<script setup>` 250 行、`components/` 或 `steps/` 下子组件 500 行、TS 350 行；受控文件另有切片上限 / 基线 / 豁免。超限优先拆分组件或提取 composable，不要只改预算数字。

### 实时刷新与页面生命周期

- 实时监控类页面（在线用户监控、调度实例页、工作流监控看板等）必须显式声明自动刷新策略：刷新间隔、当前页刷新而非整表重载、展示最后更新时间；手动刷新重置计时起点，轮询失败保留上一次快照且不得中断后续轮询。
- 被 `KeepAlive` 缓存的页面用 `onActivated/onDeactivated` 启停计时器，不能只在 `onMounted` 启动、`onUnmounted` 停止（切走仍在后台空跑）；首挂时 `onMounted` 与 `onActivated` 会连续触发，必须做首激活去重。卸载时清理计时器，避免泄漏。
- 实现优先参照 `monitor/server/index.vue` 的 `useIntervalFn + useDocumentVisibility`；既有手写 `setInterval` 页面（如 scheduler 实例页）保持同页风格一致。该约定由页面单测覆盖生命周期（首挂、切走、切回、失败续跑）守护，属人工检查项。

## 5. 共享包与边界硬约束

### 5.1 依赖边界（`pnpm check:boundaries`）

- 共享包禁止读取 `import.meta.env`、禁止使用应用别名 `@/`（平台差异经 props / provide 注入）。
- 禁止跨 Owner 相对引用（`../` 越过自身包/应用目录）；共享包禁止引用任何应用；应用之间禁止互相引用；Owner 依赖图禁止成环。
- 共享包导入必须命中目标 `package.json` 的 `exports` 出口，并在自身 `package.json` 的 `dependencies` / `devDependencies` 声明依赖；禁止引用不存在的共享包或非法 `@mud/*` 路径。`pnpm check:boundaries` 对"导出仅被单端引用"仅告警，`pnpm check:exports` 严格失败。
- 移动端 `@mud/mobile-app` 禁止依赖 PC 包：`antdv-next`、`@antdv-next/icons`、`@antdv-next/x-markdown`、`@mud/ui`、`@mud/shell`、`@mud/ai`、`@mud/ai/views`、`@mud/workflow/views`。
- `packages/workflow/src/core` 禁止依赖任何 UI 运行时（Vue / Pinia / Vant / antdv-next / Capacitor 等），且只允许引用 `@mud/contracts`、`@mud/foundation` 及其他纯相对模块；`@mud/foundation` 与 `@mud/contracts` 同样禁止依赖 UI 运行时。
- 共享包内禁止硬编码角色码（`superadmin`、角色/权限语境下的 `admin`）、权限通配符 `*:*:*` 与业务路由字面量（`/workflow...`、`/system...`、`/document...`），改用 `@mud/foundation` 常量或路由表；常量目录、`src/api/` / `api.ts` 与 `packages/workflow/src/core` 属于白名单场景。

### 5.2 产物、重复代码与密钥

- **密钥**：`pnpm check:secrets` 扫描源码与 `.env*`，禁止 PEM 私钥块、`VITE_*PRIVATE*KEY` 环境变量和源码内 64 字节以上 `privateKey` 字面量。前端只持有公钥与开发公钥；生产 secure store key（管理端 `VITE_APP_STORE_SECURE_KEY`、业务端 `VITE_BIZ_STORE_SECURE_KEY`，≥32 字节）由部署注入，仓库不得出现可用密钥，也不存在关闭校验的开关。
- **重复代码**：`pnpm check:dup` 检查跨应用同名文件语义重复与高相似实现；能抽到 `packages/*` 的公共实现不要复制，确属端侧差异的注入逻辑保留在各端。
- **体积**：`pnpm check:size` 按 `scripts/size-baseline.json` 的 `maxRatio`（默认 1.05）比较 admin / biz / app H5 / app native 的首屏与总 gzip 体积；超限先排查依赖或拆包，更新基线需人工复核。
- **产物**：`pnpm check:artifacts` 要求 admin、biz、app、app-native 四套 `index.html` 存在且基址正确（`/admin/`、`/biz/`、`/m/`、`./`），禁止跨端路径/页面/分包标记泄漏、`.map`/`.ts`/`.tsx`/`.vue` 进入产物与 `sourceMappingURL`。修改路由注册、跨端入口或构建配置后必须跑 `pnpm gate`。
- **注释与文案**：注释、日志、用户可见错误文案使用中文；共享包保持平台无关；不要顺手修无关 warning、无关格式或无关重构来扩大 diff。

## 6. 交付定义与本文件维护

- 日常交付：`pnpm lint && pnpm typecheck && pnpm test:unit` 全绿；修改构建配置、依赖边界、产物、共享包依赖或准备交付时追加 `pnpm gate`（注入 `VITE_API_BASE_URL` 后）。
- 后端接口/权限/字典变化会影响前端门禁：同步更新后端基线、重新生成权限常量、同步 `DictEnum` 与语言包后再跑前端检查。
- 每条约束应能回答「违反后哪个门禁会红」；确实没有自动化门禁的规则标注「人工检查」。
- 增删应用、共享包、公共脚本、门禁项或固化命令时，同次改动同步更新本文件的仓库地图与命令章节，并同步 [`README.md`](README.md) 与受影响的端侧 README。
