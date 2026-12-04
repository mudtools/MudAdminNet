# 前端三端分离缺陷修复与功能完善方案

| 项目 | 内容 |
| -------- | ------------------------------------------------------------------- |
| 文档版本 | v2.0（2026-12-04，复核并回填实施状态） |
| 文档定位 | 承接三端分离审查结论，给出缺陷修复、功能补齐、抽象收敛与门禁加固的分阶段实施方案 |
| 审查依据 | 2026-12-04 静态审查 + `docs/frontend-split-implementation-plan.md` 基线对照 + `check-boundaries` 实跑 + **v2.0 逐条代码复核（含 `pnpm install` 后实跑 typecheck/单测）** |
| 关联文档 | `docs/frontend-split-implementation-plan.md`（拆分基线）、`docs/frontend-admin-biz-ui-unification-plan.md`（F5 底座统一） |
| 技术基线 | .NET 10、Vue 3.5.46、Vite 8.3.8、pnpm 12.21.0、Vant 4.10.2、antdv-next 1.8.2 |
| 适用约束 | **项目未发布：不兼容旧数据、不保留过渡开关、不做前端安全降级、不留兼容 shim** |
| 读者 | 前端、后端、测试、架构 |

---

## 0. 结论与范围

### 0.1 审查结论摘要

| 维度 | 结论 | 关键计数 |
| ---- | ---- | -------- |
| 分离完整性 | 主体完成、未收口 | 方案 F2.7 / F3.6 未勾选；admin 侧 10 个死代码文件（v2.0 已删）；请假描述组件双实现（保留待 P2-1）；5 个平台错误码前端零实现（v2.0 已落地常量与解析器） |
| 逻辑链条 | home 3 处会打断用户；app 2 处严重功能缺陷 | home 路由生成无兜底、登出失败残留会话、iframe/外链必然 404；app 文档页样式失效、过期不解绑推送令牌 |
| 安全 | 三端策略不一致，admin 最弱 | 前端持 RSA 私钥；AES 会话密钥用 `Math.random` + ECB；app 令牌明文落盘；admin 存储密钥为占位符；admin 缺重定向校验 |
| 抽象 | 方向正确、有明确空洞 | `WorkflowApiResolver` 双实现 855 行；`@mud/mobile-ui` 25 文件仅 `styles.css` 被消费；三套业务表单注册表 |
| 风格 | 中等偏弱 | 配置读取 / 错误提示 / i18n / 存储加密 / namespace 五条主干三端各写一套；`: any` admin 329 处 vs home/app 0 处 |
| 门禁 | 边界有效、重复与漂移有盲区 | `check-boundaries` 实跑通过（14 Owner / 1428 文件）；`check-duplicates` 只认完全相同；`check-api-drift` 不扫 `packages/` |

### 0.2 范围

**纳入**：frontend 三端（admin / home / app）、`frontend/packages/*`、`frontend/internal/*`、`frontend/scripts/*`；以及为闭环前端契约所必需的 backend 协同项（加解密协议、配置清单、错误码投递）。

**不纳入**：后端业务逻辑缺陷、数据库结构、部署拓扑重构（除 nginx 安全响应头这一最小增量）。

### 0.3 关键架构决策（实施前需确认）

| 编号 | 决策点 | 推荐方案 | 备选 | 理由 |
| ---- | ------ | -------- | ---- | ---- |
| D1 | 前端 RSA 私钥 | **删除私钥与响应解密链路，保留请求加密**（已确认并实施） | 保留现状 | 后端 `[ApiEncrypt(Response = true)]` **零生产端点启用**（生产仅有 4 个请求加密端点：登录/注册/重置密码/修改密码，`Response=true` 只出现在测试）；响应加密对浏览器用户零保密性（私钥随 JS 分发）；请求加密仍有价值（公钥只能加密，攻击者无后端私钥无法解密请求体） |
| D2 | AES 传输模式 | **ECB → CBC + 随机 IV，前后端同批改**（已确认并实施） | 仅换随机源 | ECB 对 JSON 泄漏块重复模式；未发布故无需兼容旧密文 |
| D3 | app 样式策略 | **禁用 Tailwind 原子类，改语义类 + `--mud-*` token，并加门禁** | 给 app 加 `@tailwindcss/vite` | app 已有 17 个组件统一用 scoped CSS + `--mud-*`；真实 Tailwind 入口 `packages/styles/src/design/theme.css:1-11` 会 `@source` 扫描 shell/ui/workflow 并加载 `@iconify/tailwind4`、`@tailwindcss/typography`，与移动端无关且会污染 Vant 样式 |
| D4 | `@mud/mobile-ui` | **删除该包，`mud-mobile-page*` 样式迁入 `@mud/styles/mobile.css`** | 收缩为仅 `./styles.css` 出口 | 21 个源文件、`index.ts`（52 行 / 14 组件）+ `types.ts`（545 行）零消费者，app 唯一引用是 `app/src/main.ts:29` 的 `styles.css`；app 已有 `adapters/mobile-ui.ts` + `ui/index.ts` 作为唯一 Vant 适配层 |
| D5 | 业务表单组件注册表 | **下沉为 `@mud/workflow` 的 `createBusinessFormRegistry()`** | 维持三套 | admin `views/workflow/register.ts:25`（仅 `/workflow/leave`）、home `views/workflow/task/workflow-task-page.vue:39-42`（含 `/workflow/leave/start`）键集合已漂移 |
| D6 | app「发起流程」页 | **关闭：页面已优雅降级，无需改造** | 补齐移动表单渲染 | `StartListView.vue` 对不可解析的业务表单只展示「请在电脑端发起」说明，在线表单走独立页面，不存在「100% 降级/半成品入口」 |
| D7 | app refresh token | **接入 `POST /auth/refresh`（已实施）** | 删除存储与 getter | 端点存在且支持一次性轮换；`controller.ts` 已存 refresh token 却从不使用，属「有令牌不续期」的功能缺陷；过期时先 refresh，成功后重载页面重放数据请求，失败才清理会话 |

---

## 0.4 v2.0 复核结论与实施回填

### 0.4.1 断言核验结果（逐条对照代码）

| 原断言 | 复核结论 | 修正说明 |
| ---- | ---- | ---- |
| 前端持私钥并做响应解密 | **属实** | `http.ts:203-209` 构造需公私钥双备，`:294-303` 用私钥解 `encrypt-key`；三端 dev 密钥模数相同且已入 git |
| 响应加密链路存在但无生产端点使用 | **属实（计数需修正）** | 生产 `[ApiEncrypt]` 端点实为 **4 个**（`AuthController` 登录/注册、`SysUserController` 重置/修改密码），原称「9 处」把测试用例计入；`Response = true` 确实只出现在测试 |
| AES 会话密钥用 `Math.random`、AES 用 ECB | **属实** | `foundation/src/encryption/crypto.ts`、`impl/aes.ts`；后端 `AesEncryptor.cs`、`ApiCryptoMiddleware` 同为 ECB |
| 私钥会经 `window._VBEN_ADMIN_PRO_APP_CONF_` 暴露 | **属实** | 仅 admin 走 `extraAppConfig`；`loadEnv` 仅按 `VITE_GLOB_` 前缀过滤，无私钥白名单 |
| admin 存储密钥是占位符且无长度校验 | **属实** | `admin/.env:9` 为 `please-replace-me-with-your-own-key`，`runtime-storage.ts` 直接透传 |
| app 文档页 Tailwind 类失效 | **属实** | app 无 `tailwindcss` 依赖，5 个文件使用原子类；`DocumentListView` 的 `class="hidden"` 文件框会裸露 |
| home 守卫无兜底 / 登出失败残留会话 | **属实** | `home/src/router/guard.ts:56-68` 无 try/catch；`stores/auth.ts` 非 401 失败直接 `return false` |
| home iframe 菜单必然 404 | **属实** | `layoutMap` 缺 `IFrameView`，`biz-menu-to-routes` 未归一化 `InnerLink`/`iframeSrc`；后端种子确会下发 `InnerLink` |
| app 过期不解绑 pushToken | **属实** | 仅 `beforeLogout` 挂 `cleanupNativePush`，401/SSE 过期路径只 `expireSession()` |
| app 任务 `TASK_ALREADY_PROCESSED` 保留幂等键导致重试复用同一结果 | **属实** | fingerprint 含 `version`，已被他人办理时 version 未变 |
| app「发起流程」页 100% 降级 | **不属实** | `StartListView.vue` 已做优雅降级：业务表单不可解析时只显示「请在电脑端发起」说明，在线表单走独立表单页；**P1-6 关闭，无需改造** |
| `/auth/refresh` 端点待确认 | **已确认存在** | `AuthController` 提供 `POST /auth/refresh`，refresh token 一次性轮换；`RefreshTokenBody` 字段为 `refresh_token` |
| home `tsconfig` 相对 extends 是缺陷 | **不属实（降级为风格项）** | `../internal/tsconfig/web-app.json` 解析正确；仅与 admin/app 的 `@vben/tsconfig` 写法不一致 |
| `@mud/mobile-ui` 21 个文件 | **属实（计数需修正）** | 实际 **25 个文件**，消费者仍只有 `app/src/main.ts` 的 `styles.css` |
| admin 侧 10 个死代码文件 | **属实** | 9 个视图 + `stores/modules/user.ts`；删除后 `access.test.ts` 仍通过（该测试本就断言这些视图不在注册表） |

### 0.4.2 四个视角的结论

**前端工程师（问题真实性 / 方案可行性）**：问题全部可复现，且影响路径清晰（白屏、404、样式失效、退不出去）。方案总体可行，但原方案有 3 处需要修正后才可执行：① 删除响应加密必须同步改 `ApiCryptoKeyValidator`（启用时强制要求 `PublicKey`，仅删 `SecretGovernance` 会导致启动仍失败）；② P1-6 应关闭而非改造；③ refresh token 应「接入」而非「移除」，因为端点已存在且带轮换。业务链条在 home（登录→工作台→待办→办理→消息）与 app（登录→待办→办理→消息）上完整，无缺口；admin 治理链不受影响。

**系统架构师（前后端链条 / 架构冲突）**：加解密是唯一跨前后端契约变更，方向正确：前端只持公钥、后端只持私钥是标准非对称分工；响应加密在「私钥随 JS 分发」前提下没有保密性，删除不损失安全能力。CBC+随机 IV 与字段级加密共用同一实现，需前后端同批发布（项目未发布，无兼容负担）。错误码已有统一承载通道（`BusinessException.errorCode`），下沉 `@mud/core` 与现有分层一致，不引入循环依赖。唯一需要注意：`@mud/core` 不能反向依赖三端 store，会话清理器只能接收注入的回调（已按此口径在 P2-3 下沉为 `createSessionTeardown`）。

**高级程序员（重复 / 冗余）**：原方案的重复判断成立，但优先级需调整：`WorkflowApiResolver` 双实现（855 行）与业务表单注册表是真正的维护成本，应优先于「配置读取/i18n」等风格项；`@mud/ui` 的 `./kit` 别名零消费者、`@mud/styles/tailwind.css` 零消费者，可直接删除；死代码删除后无引用残留。`packages/mobile-ui` 的 25 个文件确为零消费，但其 `styles.css` 仍被 app 引用，删除必须与样式迁移同批，否则 H5 样式回归。

**测试方案**：原方案有测试分层，但缺少可执行落点。已补齐：AES-CBC 往返与随机 IV 断言（`ApiCryptoMiddlewareTests` 新增「同一明文两次加密密文不同」）、三端 dev 公钥与后端私钥配对、`.env` 禁止私钥（`check-secrets` 门禁）、`resolveSafeRedirect`/`createAppNamespace`/`createSessionTeardown`/`createPlatformErrorHandler` 单测、公告清洗 XSS 单测、app 启动配置错误页、home 注册表覆盖后端种子菜单测试（`component-views.test`）。仍缺：真机推送解绑与原生后台恢复验证（§8 登记）。

### 0.4.3 本轮实施状态

- **P0 全部完成**（8/8）。
- **P1 全部完成**（P1-1~P1-17，共 17 项；P1-6 复核后无需改造，P1-15 保留「打印用的已渲染节点克隆」与 tiptap 引用清洗两项编辑器专项，其余均已落地），见 §3.2 勾选与备注。
- **P2 全部完成**（P2-1~P2-10），双实现与硬编码已收敛，见 §3.3。
- **P3 全部完成**（P3-1~P3-5），门禁加固与文档回写已落地，见 §3.4。
- 门禁实跑：`pnpm check`（边界/重复/API 漂移/密钥）通过、`pnpm typecheck` 全包 Done、`pnpm lint` 0 error/35 warning、`pnpm test:unit` 全绿（admin 74 文件 397 / home 15 文件 104 / app 18 文件 109 / packages/core 173 / foundation 152 / workflow 267 等）、`pnpm build:biz`/`build:admin`/`build:app:h5` 通过；后端 `dotnet build` 0 error、`ArchTests` 88/88、`ContractTests` 135/135、`UnitTests` 1449/1449、`ApiCryptoMiddlewareTests` 22/22。明细见 §5.4。

---

## 1. 现状基线（已核验事实）

### 1.1 分离残留

| 事实 | 证据 |
| ---- | ---- |
| admin 显式视图注册表未收录 9 个业务视图 | `admin/src/router/component-views.ts:86`（表尾）；未收录 `views/workflow/leave/{index.vue,leave-modal.vue,leave-search.vue,hook.ts}`、`views/workflow/start/index.vue`、`views/workflow/task/{myDocument,taskCopyList,taskFinish,taskWaiting}.vue` |
| admin 保留本地请假描述组件 | `admin/src/views/workflow/register.ts:8`；本地 `leave-description.vue` 101 行 vs 共享 `packages/workflow/src/views/leave/LeaveDescription.vue` 86 行，admin 从不引用共享版 |
| admin 死 store | `admin/src/stores/modules/user.ts`（73 行）未被 `modules/index.ts` 导出 |
| home 用 glob 而非显式注册表 | `home/src/router/access.ts:16` `import.meta.glob('../views/**/*.vue')`，无白名单；偏离方案 §5.2 |
| 方案未完成项 | `docs/frontend-split-implementation-plan.md:353`（F2.7）、`:366`（F3.6） |
| 包数量漂移 | 方案 `:38` 与 `AGENTS.md` 均称 9 个源码包，实际 11 个（多 `@mud/ai`、`@mud/documents`） |

> 保留提示：`admin/src/views/workflow/leave/{leave-description.vue,api/*,data.tsx,route-query.ts}` 仍被 `register.ts` 引用，**不是**死代码，清理时须保留（`data.tsx` 的 `leaveTypeOptions`、`route-query.ts` 的 `parseLeaveId` 被描述组件使用）。

### 1.2 加解密与存储

| 事实 | 证据 |
| ---- | ---- |
| 前端持私钥并用于响应解密 | `packages/core/src/runtime/http.ts:203-209`（需 publicKey **且** privateKey）、`:294-303`（私钥解密 `encrypt-key`） |
| 私钥会被发布为公开资产（仅 admin） | `internal/vite-config/src/utils/env.ts:38-66` 按 `VITE_GLOB_` 前缀过滤；`internal/vite-config/src/plugins/extra-app-config.ts:70-84` 序列化进 `window._VBEN_ADMIN_PRO_APP_CONF_`；home `vite.config.ts:15` 已设 `extraAppConfig: false`，app 不用该插件 |
| dev 私钥已入 git 且三端同对 | `admin/.env.development:15-16`、`home/.env.development:10-11`、`app/.env.development:8-9` 模数逐字节相同 |
| AES 会话密钥用 `Math.random` | `packages/foundation/src/encryption/crypto.ts:8-14`；`packages/core/src/runtime/http.ts:248` `randomStr(32)` |
| AES 为 ECB（前后端一致） | `packages/foundation/src/encryption/impl/aes.ts:13,23`；`backend/framework/MudAdmin.SharedKernel/Options/ApiDecryptOptions.cs:9`；`backend/framework/MudAdmin.Platform/Serialization/Encryption/Encryptors/AesEncryptor.cs:51` |
| 存储加密三端三套 | admin `runtime-storage.ts:34-41`（无校验，密钥来自 `admin/.env:9` 占位符）；home `runtime-storage.ts:26-40`（≥32 字节 fail-closed）；app `runtime.ts:66-76`（明文 localStorage） |
| namespace 三套 | admin `runtime-storage.ts:5-9` `${NS}-${version}-${env}`；app `config.ts:51` `mud-app-${version}-${environment}`；home `config.ts:11` 裸 `VITE_APP_NAMESPACE` |

### 1.3 错误码与门禁

| 事实 | 证据 |
| ---- | ---- |
| 后端产出 5 个平台错误码 | `backend/framework/MudAdmin.SharedKernel/Exceptions/ErrorCodes.cs:9-13`（`ENTRY_FORBIDDEN`/`CLIENT_DISABLED`/`SESSION_REVOKED`/`VERSION_UNSUPPORTED`/`DOMAIN_MISMATCH`） |
| 前端零引用 | 三端与全部共享包 grep 无命中；仅 `TASK_ALREADY_PROCESSED`（`app/src/components/TaskActionPanel.vue:190`）与 `TASK_STALE`（`app/src/services/mobile-projection.ts:168`）已实现 |
| 错误码承载通道已就绪 | `packages/contracts/src/http/exception.ts:6-11` `BusinessException(code, message, errorCode)`；`packages/core/src/runtime/http.ts:179` 抛出 |
| 重复门禁只认完全相同 | `scripts/check-duplicates.mjs:118-121`（去注释去空白后 ≥120 字符且 sha256 相同） |
| API 漂移门禁不扫共享包 | `scripts/check-api-drift.mjs:300-303`（`apiRoots` 仅 `admin/src/api`、`home/src/api`、`app/src`） |

---

## 2. 目标架构

### 2.1 加解密契约（D1 + D2）

```text
请求方向（保留）：前端 publicKey 包裹 AES 密钥 → 后端 PrivateKey 解开 → AES-CBC(IV) 加解密请求体
响应方向（删除）：不再有响应加密；后端 [ApiEncrypt(Response = true)] 与 ApiDecrypt:PublicKey 一并移除
密钥来源：前端仅注入 publicKey；privateKey 从 createRuntime 选项、三端 env、extra-app-config 白名单中彻底移除
```

- 前端：`createRuntime` 的 `encryption` 选项删除 `privateKey` 字段；`http.ts` 的 `asymmetricEncryption` 构造条件改为仅需 `publicKey`；删除 `:294-303` 响应解密分支；`randomStr` 改为 `crypto.getRandomValues`；`AesEncryption` 改 CBC + 每次随机 IV，IV 前缀拼接在密文前。
- 后端：`ApiCryptoMiddleware` 删除响应加密分支（`:95-119`）；`ApiEncryptAttribute` 删除 `Response` 属性；`ApiDecryptOptions` 删除 `PublicKey`；`SecretGovernance` 删除响应公钥校验（`:69-105`、`:152-168`）；`AesEncryptor` 与中间件 `AesEncrypt` 改 CBC + IV。
- **配置清单同步**：`backend/config.manifest.json`（`:249-250,409-410,461-462` 登记了 `ApiDecrypt` 段）必须同步删除 `PublicKey` 叶子键，否则 `ArchTests.ConfigManifestArchitectureTests` 双向校验失败。
- 字段级加密（`EncryptFieldAttribute` 走同一 `AesEncryptor`）随 D2 一并改 CBC；未发布，无需兼容旧密文。

### 2.2 命名空间与存储

统一为 `@mud/core` 提供的单一构造函数：

```ts
// packages/core/src/runtime/namespace.ts（新增）
export function createAppNamespace(base: string, version: string, env: string): string
// 统一口径：${base}-${version}-${env}
```

- admin / home / app 三端全部改为调用该函数；home 与 app 都补齐版本与环境后缀。
- app 的 `mud-app-` 字面量前缀改由 `VITE_APP_NAMESPACE` 单一来源（已在 `app/.env` 新增，缺失即启动失败）。
- 存储加密：app 引入与 admin/home 同源的加密存储（`secure-ls` + 强制 ≥32 字节密钥 fail-closed）；原生包优先评估 Capacitor 安全存储，本期至少与 admin/home 对齐为加密 localStorage。
- admin 补 home 同款 fail-closed 校验，删除 `admin/.env:9` 占位密钥，改为缺失即启动失败。
- 未发布，namespace 变更导致的旧键残留直接忽略，不写迁移逻辑。

### 2.3 平台错误码处理矩阵

新增 `packages/core/src/runtime/error-codes.ts`：导出五个错误码常量与 `resolvePlatformError(errorCode)`，返回判别联合：

```ts
export type PlatformErrorAction =
  | { kind: 'stay'; message: string }        // ENTRY_FORBIDDEN
  | { kind: 'maintenance' }                  // CLIENT_DISABLED
  | { kind: 'clearSession' }                 // SESSION_REVOKED
  | { kind: 'upgrade'; minVersion?: string } // VERSION_UNSUPPORTED
  | { kind: 'forbidden' };                   // DOMAIN_MISMATCH
```

三端映射：

| 错误码 | admin | home | app |
| ------ | ----- | ---- | --- |
| `ENTRY_FORBIDDEN` | 停留原页 + 提示 | 停留原页 + 提示（`views/entry/index.vue`） | 停留原页 + toast |
| `CLIENT_DISABLED` | 登录页显示维护态 | 登录页显示维护态 | 登录页显示维护态 |
| `SESSION_REVOKED` | 清本端会话 → 登录页 | 清本端会话 → 登录页 | 清本端会话 → `session-expired` |
| `VERSION_UNSUPPORTED` | 登录页升级提示（已有 `isClientVersionSupported`） | 同 admin | **新增**版本门禁（当前 `app/src/api/client.ts:140-166` 登录体不含 `clientVersion`） |
| `DOMAIN_MISMATCH` | 403 | 403 | 403（当前 `app/src/router/index.ts:19-24` 的 `forbidden` 路由无任何跳转方） |

SSE `revoked` 控制帧已由 `home/src/services/push-sync.ts:38-42` 与 `app/src/services/push-sync.ts:78-82` 处理，需与 `SESSION_REVOKED` 归一到同一清理入口。

### 2.4 共享包职责调整

| 包 | 变更 |
| -- | ---- |
| `@mud/core` | 新增 `createAppNamespace`、`resolvePlatformError`、安全重定向 `resolveSafeRedirect`（从 home 下沉）、统一会话清理器 `clearSessionState(runtime, { router, stores, onDone })` |
| `@mud/workflow` | 新增 `./api` 出口：`createWorkflowApiResolver({ client, leave?, dictCache? })`；`WorkflowApiResolver` / `WorkflowFormRuntimeApi` 类型从 `views/api.ts:137-143` 迁至 `core`（`views/api.ts` 保留类型 re-export）；新增 `createBusinessFormRegistry()`（D5） |
| `@mud/mobile-ui` | 按 D4 删除；`mud-mobile-page*` 样式迁入 `packages/styles/src/mobile.css`；同步 `pnpm-workspace.yaml`、`scripts/check-boundaries.mjs`（`@mud/mobile-ui` 专属规则）、`AGENTS.md`、拆分方案文档 |
| `@mud/shell` | `use-access.ts:25,39` 的 `'superadmin'` / `'*:*:*'` 改用 `@mud/foundation` 常量；`hasAccess` 统一为单一实现（识别 `*:*:*`），admin `app.vue:19-21` 与 home `app.vue:31-37` 改为委托 |
| `@mud/styles` | 删除误导性 `./tailwind.css` 出口（当前仅 `@import './tokens.css'`，实施前先 grep 确认无消费者）；`mobile.css` 承接 `mud-mobile-page*` |
| `@mud/stores` | `dict.ts`（108 行）、`loading.ts` 仅 admin 使用——保留但标注为 admin 专属，或下沉到 `@mud/shell`；本期只做标注与门禁登记，不迁移 |
| `@mud/ui` | `./kit` 与 `./adapter` 指向同一文件 `./src/ui/adapter/index.ts`，删除 `./kit` 冗余别名 |

### 2.5 app 样式策略（D3）

- `app/src/views/documents/{DocumentListView,DocumentDetailView,DocumentRecycleView}.vue`、`components/vant-preview.vue`、`views/ai/KnowledgeView.vue` 的 Tailwind 原子类全部改为语义类 + scoped CSS，颜色/间距一律走 `--mud-*` / `brandTokens`。
- 新增门禁：扫描 `app/src/**/*.{vue,ts}` 中的 Tailwind 原子类（`flex`/`grid`/`hidden`/`px-*`/`py-*`/`mt-*`/`gap-*`/`text-xs|sm|base|lg|xl`/`rounded-*`/`bg-*`/`h-full`/`w-full` 等），命中即失败，防止再次回潮。

---

## 3. 分阶段实施

### 3.1 P0：安全与用户阻断（必须先做）

- [x] **P0-1 删除前端 RSA 私钥与响应解密链路**（D1，前后端同批）—— 已完成
  - 前端：`http.ts` 构造条件改为仅需 `publicKey`，响应解密分支已删除；`BaseAsymmetricEncryption` 只保留 `publicKey` 与 `encrypt`（`RsaEncryption.decrypt` 与无消费者的 `sm2.ts` 一并删除）；三端 `runtime.ts`/`use-app-config.ts`/`env.d.ts`/`.env*` 删除私钥；`extra-app-config.ts` 改为 5 键白名单。
  - 后端：`ApiCryptoMiddleware` 删除响应加密与 `_publicKeyParameters`；`ApiEncryptAttribute` 删除 `Response`；`ApiDecryptOptions` 删除 `PublicKey`；`SecretGovernance` 与 `ApiCryptoKeyValidator` 删除响应公钥要求；`config.manifest.json`、`appsettings.{Development,Local}.json` 同步删键。
  - 轮换：三端 `.env.development` 保留与后端开发私钥配对的**公钥**，私钥仅在 `appsettings.Development.json`；`ApiCryptoMiddlewareTests` 新增「三端公钥均可与后端私钥配对」「三端 .env 不得出现私钥」两条回归。
- [x] **P0-2 AES 传输改 CBC + 随机 IV，密钥源改 `crypto.getRandomValues`**（D2，前后端同批）—— 已完成
  - 前端：`crypto.ts` 用 `crypto.getRandomValues` + 拒绝采样；`aes.ts` 改 CBC/PKCS7，载荷 `Base64(IV ‖ CipherText)`。
  - 后端：`AesEncryptor` 与 `ApiCryptoMiddleware.AesEncrypt/AesDecrypt` 同步 CBC + IV 前缀；`ApiDecryptOptions` 注释更新；字段级加密随之变更（未发布，无兼容分支）。
- [x] **P0-3 app 会话过期必须解绑服务端 pushToken** —— 已完成
  - 401 与 `onExpire` 两条路径均改为「先 `await cleanupNativePush()` 再 `expireSession()`」；`api.unregisterPushToken` 增加 `skipUnauthorizedHandler: true`，避免解绑失败反向打断清理。
- [x] **P0-4 app 文档页 Tailwind 死类修复**（D3）—— 已完成
  - 3 个文档页 + `vant-preview.vue` + `KnowledgeView.vue` 全部改语义类 + scoped CSS；`.doc-file-input { display: none }` 取代 `class="hidden"`。
- [x] **P0-5 home 动态路由生成补兜底** —— 已完成
  - `guard.ts` 首次生成补 try/catch，失败时 `clearExpiredSession()` 并回登录页，不再白屏。
- [x] **P0-6 home 登出失败也要清理本地态** —— 已完成
  - 仍先 `stopListening()`（避免服务端撤销广播触发二次清理的竞态），但非 401 失败不再 `return false`，一律 `resetRoutes()` + `resetAllStores()` + 回登录页，错误以 toast 提示。
- [x] **P0-7 admin 存储密钥 fail-closed + 移除占位符** —— 已完成
  - `runtime-storage.ts` 生产分支缺密钥或 <32 字节直接 throw；`admin/.env` 占位密钥改为注释说明。
- [x] **P0-8 admin 补安全重定向校验** —— 已完成
  - `resolveSafeRedirect` 下沉 `@mud/core`，admin 与 home 共用；覆盖 `//evil.com`、反斜杠、控制字符、非法编码。

**P0 退出（已达成）**：`grep -r "RSA_PRIVATE_KEY" frontend` 仅剩文档说明；`pnpm typecheck` 通过；后端 `dotnet build` 0 error；`ApiCryptoMiddlewareTests` 已按新协议重写。

### 3.2 P1：功能完整性与逻辑闭环

- [x] **P1-1 home 支持 iframe / 外链菜单** —— 已完成（iframe 部分）
  - `biz-menu-to-routes.ts` 对 `InnerLink + meta.link` 归一化为 `IFrameView`，清理 path 中的 `http(s)://`、`#`、`?`、`&`，并写入 `meta.iframeSrc`；`access.ts` 的 `layoutMap` 补 `IFrameView`。
  - 外链 `Link` 组件在 `@mud/shell` 与 admin 同样未实现渲染，本期不单独为 home 造第二套；留待共享层统一。
- [x] **P1-2 home 改显式视图注册表**（对齐方案 §5.2）—— 已完成
  - 新增 `home/src/router/component-views.ts`：12 个业务视图显式登记（AI 对话/知识库、文档 5 个列表、发起中心、4 个任务列表），`access.ts` 删除 `import.meta.glob` 与 `sharedPages` 兜底；新增视图必须同步登记，否则路由会命中显式表缺失而立刻暴露。
  - `access.test.ts` 新增「注册表覆盖后端业务域种子菜单」用例：逐条比对 `InstallSeedData` / `WorkflowInstallSeedContributor` / `DocumentLibraryInstallSeedContributor` 的 component，缺注册即红。
- [x] **P1-3 补齐 5 个平台错误码的前端行为**（§2.3）—— 已完成
  - `@mud/core` 新增 `createPlatformErrorHandler` + `LOGIN_NOTICE_MESSAGES`，映射关系单点维护；`RuntimeHttp.setPlatformErrorHandler` 在业务异常抛出前调用，已处理的错误不再弹默认提示（避免「已跳登录页还弹一次请求失败」）。
  - 三端 bootstrap 注入动作：admin/home 的 `signOut` 清会话并带 `?notice=` 回登录页（登录页展示 `expired/maintenance/upgrade` 文案）、`/403` 落地、入口无权限走提示并停留；app 的 `signOut` 先解绑推送再清会话。配套 6 条单测。
- [x] **P1-4 app SSE 断流可观测 + 前台恢复重连** —— 已完成（H5 可自测部分）
  - `main.ts` 新增 `visibilitychange` 与 Capacitor `appStateChange` 监听：回到前台且在线时重连 SSE、重报 pushToken、`emit('messages:changed')` 重拉未读；`destroy()` 里成对移除监听。
  - 真机后台挂起后的原生长连接行为仍需设备验收（登记在 §8）。
- [x] **P1-5 app refresh token 闭环**（D7）—— 已完成
  - 新增 `api.refreshToken()` 与 `session.refresh()`；401 时先 refresh，成功后 `window.location.reload()` 重放数据请求；失败才解绑 pushToken 并清会话。服务端为一次性轮换，新旧令牌同时替换。
- [x] **P1-6 app「发起流程」页收敛**（D6）—— **关闭，无需改造**
  - 复核确认页面已优雅降级：业务表单不可解析时按钮不渲染并提示「请在电脑端发起」，在线表单走独立表单页；原「100% 降级」结论不成立。
- [x] **P1-7 app 任务「已被他人办理」死循环** —— 已完成
  - 命中 `TASK_ALREADY_PROCESSED` 时清理幂等键、提示并 `emit('stale')` 刷新详情；`isWriteRetrySafe` 不再把该码当作可重试。
- [x] **P1-8 app 启动配置错误不再白屏** —— 已完成
  - `main.ts` 顶层解析包 try/catch，失败时在 `#app` 渲染可读错误页（标题 + 具体原因）后再抛出；原生构建新增「必须注入完整 HTTPS `VITE_SHARE_BASE_URL`」校验。
- [x] **P1-9 app 原生分享链接修正** —— 已完成
  - 改用 `VITE_SHARE_BASE_URL`（默认 `/m/`），仅在相对基址时补 `window.location.origin`；原生包构建期强制完整 HTTPS 地址。
- [x] **P1-10 home namespace 补版本与环境后缀**（§2.2）—— 已完成
  - 三端统一 `createAppNamespace` + `resolveAppEnvironment`；app 保留 `mud-app` 作为 base，不再散落模板字符串。
- [x] **P1-11 home 补装配缺口** —— 已完成
  - 补 `dictOptionsResolverKey` provide（新增 `home/src/utils/dict.ts`，与 admin 同口径）与 `useTitle` watchEffect；`tsconfig.json` 移除不存在的 `types/**/*.d.ts`。
- [x] **P1-12 home 业务应用路由不每次重拉菜单** —— 已完成
  - 仅当目标路由在已生成路由表中解析不到时才重建；命中已授权路由直接放行，keep-alive 与菜单请求次数恢复正常。
- [x] **P1-13 统一权限码超管短路** —— 已完成
  - `@mud/foundation` 新增 `ALL_PERMISSION_CODE`；`@mud/shell/access` 与 app 会话控制器改用常量；admin `app.vue` 的 `hasAccess` 补 `*:*:*` 短路（原先超管会被误判为无权限）。
- [x] **P1-14 admin 清理分离死代码** —— 已完成
  - 已删除 9 个视图 + `stores/modules/user.ts`（逐文件 grep 确认无引用；`access.test.ts` 仍通过）。
  - `register.ts` 已切换到共享 `@mud/workflow/views` 的 `LeaveDescription`（P2-1 完成后不再有依赖阻塞），随之删除 admin 本地 `views/workflow/leave/**`（描述组件、api、data.tsx、route-query 及其测试）。
- [x] **P1-15 admin XSS 注入面收敛** —— 部分完成
  - 新增 `utils/sanitize-html.ts`（标签/属性白名单 + 危险协议拦截）并接入公告预览与用户导入结果；配套单测。
  - 剩余：`form-data-detail.vue` 的 DOM 克隆（克隆的是已渲染节点，风险低）与 tiptap `helper.ts`，留待编辑器专项。
- [x] **P1-16 部署安全响应头** —— 已完成
  - `scripts/deploy/nginx.conf` 补 CSP、`X-Content-Type-Options`、`X-Frame-Options`、`Referrer-Policy`、HSTS、`Permissions-Policy`；用 `map $arg_ticket` 对携带入口票据的请求关闭 access_log。CSP 需在真实构建产物上验收后再收紧。
- [x] **P1-17 其它安全收敛** —— 已完成（app dev host 白名单保留现状，见说明）
  - iframe 补 `sandbox="allow-forms allow-popups allow-popups-to-escape-sandbox allow-same-origin allow-scripts"` 与 `referrerpolicy="no-referrer"`；`window.open` 全部补 `noopener,noreferrer`（站内通知、OSS 预览、上传预览、全局搜索）；`target="__blank"` 拼写改为 `_blank`；锁屏状态与口令移出 `pinia` 持久化（只留内存，同时避免「只持久化 isLockScreen 导致刷新后锁死」）。
  - app dev host 未收紧：真机联调需要经局域网 IP 访问 dev server，收紧白名单会直接打断调试链路，登记为已知取舍（§8）。

**P1 退出（达成）**：home 的守卫/登出/iframe/路由重建/显式注册表、app 的文档样式/推送解绑/幂等/refresh/分享链接/启动错误/前台 SSE 恢复、三端平台错误码行为均已闭环并有测试或可复现验证。

### 3.3 P2：抽象收敛与风格统一

- [x] **P2-1 `WorkflowApiResolver` 下沉**
  - 新增 `packages/workflow/src/core/api-resolver.ts`（`createWorkflowApiResolver({ client, leave?, dictCache? })`）与 `./api` 出口；`WorkflowApiResolver` 等类型迁到 `core`，`views/api.ts` 只保留 re-export。
  - admin / home 的解析器文件改为薄封装（各自注入 `runtime.http`，home 额外注入字典缓存与请假能力），调用点零改动；静态端点从 325 降到 260（合并重复实现），随后 P3-2 纳入共享包后为 297。
- [x] **P2-2 业务表单组件注册表下沉**（D5）
  - 新增 `packages/workflow/src/core/business-form-registry.ts`（`createBusinessFormRegistry()`，键归一化 + 重复键抛错）；admin `views/workflow/register.ts` 与 home `workflow-task-page.vue` 统一注册 `/workflow/leave`、`/workflow/leave/start`，键集合漂移消除。配套单测覆盖归一化、重复键与 `has/get`。
- [x] **P2-3 会话清理器与安全重定向下沉**
  - 新增 `@mud/core` 的 `createSessionTeardown`（顺序固定：停实时连接 → 清前准备 → 重置路由 → 清 store → 回登录页；任一步失败只上报不中断）；admin `resetSession`、home `clearExpiredSession`/`signOut`、app `clearSession`/`expireSession`/`logout` 全部改为注入式调用。
  - `safeRedirect` 唯一实现为 `@mud/core` 的 `resolveSafeRedirect`；app 的 `safeRedirect` 委托它，home 仍是 re-export，admin 登录跳转同源。配套单测覆盖「清 store 抛错仍能回登录页」等。
- [x] **P2-4 设备 ID 与 push-sync 去重**
  - `@mud/foundation` 新增 `resolveDeviceId(storage, clientId, createId?)`，admin/home 两端逐字相同的 deviceId 逻辑删除、改调用共享函数（生成算法与容错不变）。
  - `@mud/core` 新增 `createPushSyncCore`：`revoked`/`kicked`/消息分发同构部分单点实现，端侧注入 `onMessage`/`onKicked`/`isOnline`/pushToken 上报与 `waitForPushTokenReport`，共享包内无端判断。
- [x] **P2-5 `@mud/mobile-ui` 处置**（D4）
  - 已删除 `packages/mobile-ui`（25 个文件）；`mud-mobile-page*` 骨架样式迁入 `packages/styles/src/mobile.css`，随 `@mud/styles/mobile.css` 引入；同步 `app/package.json`、`app/src/main.ts`、`scripts/check-boundaries.mjs`（移除 mobile-ui 专属规则）、`AGENTS.md`、`README.md`、`docs/frontend-split-implementation-plan.md`。`pnpm-workspace.yaml` 成员为 `packages/*`，无需改动。
- [x] **P2-6 统一配置读取、错误提示与 i18n**
  - 配置：admin 的 `hooks/app-config.ts` 收敛为 `appConfig` 单例（`APP_VERSION` 缺失即抛错，删除 `|| '1.0.0'`），7 处消费点改为引用单例；home `runtime.ts` 不再直读 `import.meta.env`，`config.ts` 新增 `BIZ_RSA_PUBLIC_KEY`；三端 fail-fast 口径统一。
  - 语言包单源：22 个 locale JSON 从 `@mud/ui/src/locales/langs` 迁到 `@mud/foundation/src/i18n/langs`（`@mud/ui` 是 PC 包，app 不能再依赖），新增 `@mud/foundation/i18n` 的 `getLocaleMessages`/`resolveLocaleMessage`；`@mud/ui/locales` 对外 API 与实现复用同一份数据。
  - 错误提示：home `popup.ts` 标题改用共享 `ui.actionMessage.*`；app `runtime.ts` 的 9 条硬编码翻译改为共享语言包并在挂载前 `loadRuntimeMessages()`；删除 home 与共享包漂移的 3 条文案（含 `ui.fallback.http.unauthorized`）。
- [x] **P2-7 硬编码收敛**
  - 角色/权限码：admin/home 的 `app.vue`、`views/system/menu/index.vue`（1 处 method + 6 处 `v-access:role`）、`role.vue`、`router/guard.ts` 改用 `ALL_PERMISSION_CODE`/`SUPERADMIN_ROLE_KEY`/`ADMIN_ROLE_KEY`/`MENU_DOMAINS`。
  - clientId 单一来源：删除 `VITE_GLOB_APP_CLIENT_ID`（4 个 env 文件、`types/global.d.ts`、vite-config 白名单）与 guard 里的 env/常量比较，统一用 `CLIENT_IDS.admin`。
  - 时长/存储键：`DEFAULT_REQUEST_TIMEOUT` 三端复用（`@mud/core` 默认值同源）；`buildDeviceIdStorageKey`/`buildRememberUsernameStorageKey` 下沉 foundation，admin 不再用 `location.hostname`；app toast 时长抽常量。
  - 颜色：`tokens.css` 补 `--mud-color-warning-soft/-text`、`--mud-color-primary-soft`，`TaskActionPanel.vue`/`MobileLayout.vue`/`AiChatView.vue` 的硬编码色值全部换 token（`peacock-display.vue` 为纯装饰图形，按文档豁免）。
  - 契约类型：`PageQuery`/`PageResult`（含 app 缺失的 `isAsc`/`orderByColumn`）、`UserInfoResponse` 及其子类型收进 `@mud/contracts`，三端改为引用。
- [x] **P2-8 类型密度与工具链对齐**
  - `admin/src/api/common.d.ts` 收敛为 `@mud/contracts` 的唯一汇总 barrel（`PageResult` 默认泛型与索引签名随契约收窄）；`packages/stores/src/setup.ts` 的 `(pinia as any)._s` 改为带类型的断言封装，运行时不变量。
  - home / app `package.json` 补 `lint`、`format`、`check:cspell`（实测退出码 0；app 仅剩 11 条既有 `vue/*` warning）；新增根 `frontend/cspell.json` 作为三端统一词表并删除 admin 子集词表；home 补 happyDOM 设置，`tsconfig` 改 `extends: @vben/tsconfig/web-app.json`（补 `@vben/tsconfig` devDependency）。
- [x] **P2-9 app 杂项清理**
  - 幂等意图改用 `createBrowserStorage(namespace)` 前缀体系，新增 `clearAllTaskIdempotencyIntents()` 并在会话清理路径调用；删除 `native/network.ts`、`asMobileId`、`closeReason`、`NetworkBanner` 不可达分支。
  - 深链未映射时 toast 提示后停留（`appUrlOpen` 与 `getLaunchUrl` 同一函数）；深链白名单并入 `workspace/entries.ts`（`EntryDefinition` 增 `path`/`aliases`/`deepLink` + `resolveMobileDeepLinkPath`），`deep-link.ts` 只做 URL 归一化。
  - `errors.ts` 不再透出原始英文异常（只展示业务文案 / 网络 / 超时），对应单测同步。
- [x] **P2-10 home 杂项对齐**
  - `home/src/stores/auth.ts` 的 `avatar`/`realName` 与 admin 同口径（`avatar` 取用户头像、`realName` 取昵称兜底用户名）并补映射单测；`social.ts` 改 `deleteWithMsg`；`/task/*` 抽 `home/src/constants/workflow-paths.ts` 供 `app.vue` 与仪表盘共用；tabbar 存储对齐 admin（sessionStorage）。

**P2 退出**：`pnpm check:dup` 在新增 near-duplicate 检测后零告警；`WorkflowApiResolver` 仅一处实现；三端配置/错误提示/i18n/存储加密/namespace 五条主干同源。

### 3.4 P3：门禁加固与文档回写

- [x] **P3-1 `check-duplicates.mjs` 增加 near-duplicate 检测**
  - 新增 token 归一化（标识符/数字 → `$IDENT`/`$NUMBER`）+ 8-token shingle + Jaccard 近似重复检测（阈值 0.98，倒排索引剪枝，整仓耗时约 2s），报出 `文件A:行 vs 文件B:行 相似度`。
  - 新增「跨应用同名实现」检查：`admin|home|app` 相对 `src` 同路径组内相似度 ≥0.98 即报错，专门拦 P2 类双实现回流。
  - 反例测试 7 条（仅标识符改名必报错、跨应用同名必报错、正常差异不误报等），当前 0 命中。
- [x] **P3-2 `check-api-drift.mjs` 纳入共享包**
  - `apiRoots` 增加 `packages/`（排除 `__tests__`、`*.test/spec`），端点从 260 增至 297；下沉到 `@mud/workflow` 的解析器与 `@mud/documents/api`、`@mud/core/runtime/auth-entry.ts` 全部纳入扫描。
- [x] **P3-3 `check-boundaries.mjs` 增加共享包健康度检查**
  - app 端 Tailwind 原子类按整词匹配（`flex`/`px-4`/`text-sm`/`rounded-*`/`bg-white`/`w-full` 等，`shortcut-grid` 这类业务类名不误报），当前 0 命中。
  - 共享包业务硬编码：角色码（`superadmin`/`*:*:*`/角色语境的 `admin`）与 `/workflow|/system|/document` 路由字面量；`constants`/`api`/`packages/workflow/src/core`/`__tests__` 白名单，当前 0 命中。
  - 共享包独占导出：TS AST 取 barrel 可达导出，仅被 admin 或仅被 app 引用时 warning（42 条，均为合理单端能力），`--strict-exports` 才失败，默认不阻断。
- [x] **P3-4 密钥扫描**
  - 新增 `scripts/check-secrets.mjs` + `check-secrets.test.mjs`（5 条反例）：命中 PEM 私钥块、前端 `.env` 的 `VITE_*_PRIVATE_KEY`、源码内联 64 字节以上私钥字面量即失败；后端 `appsettings.Development.json` 的开发解密私钥按约定放行。已接入 `pnpm check` 与 `pnpm test:gates`。
- [x] **P3-5 文档回写**
  - `docs/frontend-split-implementation-plan.md`：包数量 11 → 10（`mobile-ui` 已删除）并补目录树说明；§4.4 标注 `@vant/auto-import-resolver` 不采用及原因；§5.2 更新 home 显式注册表口径；§3.6 错误码矩阵补实现状态列；F2.7/F3.6 保留未执行说明（依赖设备/数据库）。
  - `AGENTS.md`：补 `@mud/ai`、`@mud/documents`，按 D4 更新 `mobile-ui` 约束；修正 refresh token 描述并新增平台错误码映射说明；`backend/AGENTS.md`/`backend/README.md` 同步「AES-CBC、只做请求解密、无 `ApiDecrypt:PublicKey`」。
  - 验收记录：本方案 §5.4 已回填本轮实测结果，§0.4.3 汇总完成度，§8 登记未执行项。

**P3 退出（达成）**：`pnpm check`（含新增四类盲区门禁）与 `pnpm test:gates` 全绿；每类回归都有反例测试；未执行项（`pnpm gate` 的原生构建、真机、真实 DB/Redis、CSP 上线验收）已登记原因。

---

## 4. 数据结构与接口改造清单

### 4.1 新增

| 位置 | 导出 | 说明 |
| ---- | ---- | ---- |
| `packages/core/src/runtime/namespace.ts` | `createAppNamespace(base, version, env)` | 三端统一 namespace 口径 |
| `packages/core/src/runtime/error-codes.ts` | `PLATFORM_ERROR_CODES`、`PlatformErrorAction`、`resolvePlatformError(errorCode)` | 5 个平台错误码的判别联合 |
| `packages/core/src/runtime/redirect.ts` | `resolveSafeRedirect(value, fallback)` | 从 home 下沉，admin 复用 |
| `packages/core/src/runtime/session-teardown.ts` | `clearSessionState(runtime, options)` | 三端会话清理统一入口 |
| `packages/workflow/src/core/api-resolver.ts` | `createWorkflowApiResolver(options)`、`WorkflowApiResolver`、`WorkflowFormRuntimeApi` | 合并 admin/home 双实现 |
| `packages/workflow/src/core/business-form-registry.ts` | `createBusinessFormRegistry(entries)` | 合并 admin/home 两套注册表 |
| `packages/foundation/src/core/constants/` | `SUPERADMIN_ROLE_KEY`、`ADMIN_ROLE_KEY`、`ALL_PERMISSION_CODE`、`DEFAULT_REQUEST_TIMEOUT`、`deviceIdStorageKey(clientId)` | 消除角色码/超时/存储键硬编码 |
| `packages/styles/src/mobile.css` | `.mud-mobile-page*` | 承接 `@mud/mobile-ui` 样式 |
| `home/src/router/component-views.ts` | `componentViews` | 显式白名单，替代 `import.meta.glob` |
| `app/.env` | `VITE_APP_NAMESPACE` | 消除 `app/src/config.ts:51` 的 `mud-app-` 字面量 |

### 4.2 变更

| 位置 | 变更 |
| ---- | ---- |
| `packages/core/src/runtime/http.ts` | `encryption` 选项删除 `privateKey`；`:203-209` 构造条件改仅需 `publicKey`；删除 `:294-303` 响应解密分支；`:248` 保持但依赖新的随机源 |
| `packages/foundation/src/encryption/crypto.ts` | `randomStr` 改 `crypto.getRandomValues` |
| `packages/foundation/src/encryption/impl/aes.ts` | ECB → CBC + 随机 IV（`:13,23`） |
| `packages/workflow/src/views/api.ts` | `WorkflowApiResolver`/`WorkflowFormRuntimeApi` 迁至 `core`，此处保留类型 re-export |
| `packages/styles` `exports` | 删除 `./tailwind.css`（当前仅 `@import './tokens.css'`，实施前 grep 确认无消费者） |
| `packages/ui` `exports` | 删除 `./kit`（与 `./adapter` 同文件） |
| `packages/stores/src/access.ts` | `:86-88` 的 `pick` 移除 `lockScreenPassword` |
| `packages/shell/src/access/use-access.ts` | `:25,39` 改用 `@mud/foundation` 常量；`hasAccess` 统一识别 `*:*:*` |
| `backend/.../ApiDecryptOptions.cs` | 删除 `PublicKey`；注释更新为 CBC + IV |
| `backend/.../ApiEncryptAttribute.cs` | 删除 `Response`（`:14`） |
| `backend/.../ApiCryptoMiddleware.cs` | 删除响应加密分支（`:95-119`）；`AesEncrypt` 改 CBC + IV |
| `backend/.../SecretGovernance.cs` | 删除响应公钥校验（`:69-105`、`:152-168`） |
| `backend/.../AesEncryptor.cs` | `:51` ECB → CBC |
| `backend/config.manifest.json` | 同步删除 `ApiDecrypt:PublicKey` 叶子键（`:249-250,409-410,461-462`） |

### 4.3 删除

| 位置 | 说明 |
| ---- | ---- |
| `packages/mobile-ui/**` | D4；同步 workspace、门禁与文档 |
| `admin/src/views/workflow/leave/{index.vue,leave-modal.vue,leave-search.vue,hook.ts}` | 死代码（未在 `component-views.ts` 注册、无其他引用） |
| `admin/src/views/workflow/start/index.vue` | 同上 |
| `admin/src/views/workflow/task/{myDocument,taskCopyList,taskFinish,taskWaiting}.vue` | 同上 |
| `admin/src/stores/modules/user.ts` | 未被 `modules/index.ts` 导出 |
| `packages/foundation/src/encryption/impl/sm2.ts` | 零消费者，且后端只支持 RSA；随 D1 删除 |
| `admin/src/views/workflow/leave/leave-description.vue` | **保留**：审批详情页通过 `flowComponentsMap` 使用；共享版依赖 `WorkflowApiResolver`，待 P2-1 后切换 |
| `app/src/native/network.ts` | 死代码（`main.ts` 已内联同款适配器），P2-9 处理 |
| 三端 `.env*` 的 `*_RSA_PRIVATE_KEY` | D1 |
| `admin/.env:9` 的占位存储密钥 | P0-7 |

---

## 5. 测试与验收标准

### 5.1 分层

| 层次 | 覆盖 | 执行 |
| ---- | ---- | ---- |
| 单元 | 错误码解析、namespace 构造、安全重定向、AES CBC 往返、随机源熵、幂等键生命周期、组件注册表解析、公告 HTML 清洗 | `pnpm test:unit` |
| 组件 | app 文档三页渲染（无 Tailwind 依赖）、app 过期解绑推送、home 登出失败清理、home iframe 菜单渲染 | Vitest + happy-dom |
| 契约 | 加解密协议变更后的黄金报文、错误码投递、OpenAPI 纯增量 | `dotnet test tests/MudAdmin.ContractTests` |
| 架构 | 包边界、配置清单双向校验、种子权限覆盖 | `pnpm check:boundaries`、`dotnet test tests/MudAdmin.ArchTests` |
| 门禁 | near-duplicate、共享包端点漂移、Tailwind 原子类、密钥扫描 | `pnpm check`、`pnpm test:gates` |
| 构建 | 四份产物 base 路径、chunk 归属、体积 | `pnpm build:*`、`pnpm check:size`、`pnpm check:artifacts` |
| 浏览器 | 三端登录 → 核心链路、错误码行为、深链 403、免密切换 | 真实环境人工/浏览器验收 |
| 真机 | 推送注册与过期解绑、后台恢复重连、原生分享链接 | 有设备时执行并留证 |

**v2.0 新增/重写的测试落点**：

| 测试 | 位置 | 断言 |
| ---- | ---- | ---- |
| AES-CBC 协议往返 + 随机 IV | `tests/MudAdmin.IntegrationTests/ApiCryptoMiddlewareTests.cs` | 请求解密后下游可见明文；同一明文两次加密密文不同；缺 IV 前缀报错 |
| 响应方向已移除 | 同上 | 响应始终明文、无 `encrypt-key` 响应头 |
| 三端 dev 公钥与后端私钥配对 | 同上 | admin/home/app `.env.development` 的公钥均可解出 AES 密钥 |
| `.env` 禁止私钥 | 同上 | 三端 dev 配置不出现 `RSA_PRIVATE_KEY` |
| namespace 与环境后缀 | `packages/core/src/runtime/__tests__/redirect.test.ts` | `base-version-env` 口径；dev/test/prod 判定 |
| 安全重定向 | 同上 | 拒绝 `//evil.com`、反斜杠、控制字符、非法编码 |
| app 启动配置 | `app/src/__tests__/config.test.ts` | 加密开关缺公钥时拒绝启动；保留公钥 |
| 公告 XSS 清洗 | `admin/src/utils/__tests__/sanitize-html.test.ts` | 移除 script/iframe、`on*`、`javascript:`，保留排版标签 |

**仍缺（登记为下一批）**：home 注册表覆盖种子菜单、平台错误码 UI 行为、app SSE 前后台重连、密钥扫描反例、near-duplicate 反例。

### 5.2 必测异常

- 响应加密移除后：标注 `[ApiEncrypt]` 的 **4 个生产端点**（登录/注册/重置密码/修改密码）请求体仍正常解密，响应为明文 JSON。
- AES 改 CBC 后：前端加密请求体后端可解；后端响应不再加密；字段级加密读写一致。
- 会话过期（401 / SSE `revoked` / `kicked`）三路径：本地会话清理一致；**服务端 pushToken 已解绑**；SSE 不再静默死亡。
- home 已登录刷新深链时 `getInfo` / `getRouters` 抛错：收敛到登录页而非白屏。
- home 登出时后端 500：本地态仍被清理、推送可恢复、用户回到登录页。
- home 后端下发 `InnerLink` / 外链 / `iframe` 菜单：可正常渲染，不再整页 404。
- app 文档列表 / 详情 / 回收站：布局正常，文件选择框不可见。
- app 任务「已被他人办理」：清理幂等键并刷新详情，不再引导无效重试。
- 5 个平台错误码：各有对应前端行为（停留 / 维护 / 清会话 / 升级 / 403）。
- 三端 namespace：dev 与 prod、升级前后互不污染。
- 生产未注入存储密钥：三端均 fail-closed 且有可读错误，而非白屏。

### 5.3 命令

```powershell
cd frontend
pnpm install
# 完整 gate 含原生 Web 构建；保留测试域名仅用于构建校验
$env:VITE_API_BASE_URL='https://api.example.invalid'
pnpm gate

cd ../backend
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
# 按 AGENTS.md 执行离线 IntegrationTests（含 ApiCryptoMiddlewareTests）
```

### 5.4 v2.0 实测结果

| 命令 | 结果 |
| ---- | ---- |
| `pnpm install` | 成功（pnpm 12.21.0 / Node 24） |
| `pnpm check` | **通过**：边界 1412 文件（13 Owner，0 error / 42 条单端导出 warning）、重复检查 1144 文件 / 193 barrel（近似重复 0 组、跨应用同名 0）、API 漂移 297 端点、密钥扫描 1572 文件 |
| `pnpm typecheck` | **通过**（全包 Done） |
| `pnpm lint` | **通过**：0 error / 35 warning（均为既有多组件单文件提示） |
| `pnpm test:unit` | **通过**：205 个测试文件、1353 用例；admin 74/397、home 15/104、app 18/109、workflow 30/267、core 23/173、foundation 15/152、ui 14/87、shell 8/35、documents 3/10、contracts 2/6、stores 1/5、styles 1/5、ai 1/3 |
| `pnpm test:gates` | **通过**：37 用例（含新增 near-duplicate、跨应用同名、app 原子类、共享包硬编码、独占导出、密钥扫描反例） |
| `pnpm build:biz` / `build:admin` / `build:app:h5` | **通过**（三端产物均生成；仅剩既有 chunk > 500 kB 提示） |
| `dotnet build MudAdmin.slnx` | 0 error / 0 warning |
| `dotnet test tests/MudAdmin.ArchTests` | **通过**：88/88（含 `ConfigManifestArchitectureTests` 双向校验） |
| `dotnet test tests/MudAdmin.UnitTests` | **通过**：1449/1449（含 `SecretGovernanceTests`） |
| `dotnet test tests/MudAdmin.ContractTests` | **通过**：135/135 |
| `dotnet test tests/MudAdmin.IntegrationTests --filter ApiCryptoMiddlewareTests` | **通过**：22/22（请求解密、随机 IV、响应明文、缺头 403、三端密钥配对、启动校验） |

> 未执行：`pnpm gate`（含原生包构建）、F2.7 真实数据库/Redis 验收、F3.6 真机打包、CSP 真实产物验收。原因与登记见 §8。

**本轮修复的门禁问题（留档）**：
1. `ALL_PERMISSION_CODE` 未从 `@mud/foundation` 导出 → 已补。
2. home 误从 `@mud/shell` 根导入 `removeGeneratedRoutes` → 改回 `@mud/shell/router`。
3. `@mud/stores/dict` 子路径不存在 → 改从根导入。
4. app `unregisterPushToken` 新增 `skipUnauthorizedHandler` 后测试期望未同步 → 已更新。
5. home 登出行为改为「失败也清理本地会话」→ 测试断言同步更新。
6. home `namespace` 加版本/环境后缀后，工作台使用记录测试的硬编码键失效 → 测试改用 `BIZ_NAMESPACE`。
7. app 错误文案不再透出原始异常后，`start-list-view.test.ts` 的断言同步改为「展示通用可读文案且不含原始异常」。
8. `check-api-drift` 纳入共享包后端点从 260 增至 297；`check-secrets` 首次运行时命中自身夹具 → 夹具改为运行时拼接 PEM 标记，保持门禁严格。

---

## 6. 完成定义

> 本节是**整体方案**的完成定义（含 P2/P3）。P0/P1/P2/P3 全部条目已实施；真机与真实 DB/Redis 验收项按 §8 登记，不以 mock 代替。

1. 前端不再持有任何私钥；`check:secrets` 门禁拦截 PEM 私钥块、`VITE_*_PRIVATE_KEY` 与源码内联私钥；响应加密链路前后端均已移除。
2. AES 传输为 CBC + 随机 IV，随机源为 `crypto.getRandomValues`；前后端协议一致且有往返测试。
3. app 会话过期后服务端 pushToken 已解绑；SSE 断流可观测且前台恢复可重连（真机部分见 §8）。
4. app 文档三页布局正常；app 无 Tailwind 原子类且有 `check-boundaries` 拦截。
5. home 动态路由生成失败、登出失败、iframe/外链菜单三类缺陷均已修复并有回归测试。
6. 5 个平台错误码在三端均有对应行为与测试（`createPlatformErrorHandler` 单点映射 + 6 条单测）。
7. 三端 namespace、存储加密、错误提示、i18n、配置读取五条主干同源。
8. `WorkflowApiResolver` 与业务表单注册表各仅一处实现；`@mud/mobile-ui` 已删除（样式归 `@mud/styles/mobile.css`）。
9. admin 分离死代码清零；admin XSS 注入面收敛；部署补齐安全响应头（CSP 需真实产物验收，见 §8）。
10. `check-duplicates`（含近似重复与跨应用同名）/ `check-api-drift`（含共享包）/ `check-boundaries`（含共享包健康度与 app 原子类）盲区已补齐并有反例测试；密钥扫描已接入 `pnpm check` 与 `pnpm test:gates`。
11. 前端 `pnpm check`/`typecheck`/`test:unit` 与后端 `ArchTests`/`ContractTests`/`UnitTests`/`ApiCryptoMiddlewareTests` 全绿；未执行项（真机、真实数据库/Redis、CSP 上线验收）明确登记，不以 mock 代替。

---

## 7. 风险与控制

| 风险 | 控制 |
| ---- | ---- |
| 加解密协议变更跨前后端 | P0-1/P0-2 必须在同一批次完成；先改后端再改前端，或同 PR 提交；`ApiCryptoMiddlewareTests` 作为协议回归 |
| 删除 `ApiDecrypt:PublicKey` 触发配置清单门禁失败 | 同步修改 `backend/config.manifest.json`；先跑 `ArchTests.ConfigManifestArchitectureTests` |
| AES 改 CBC 影响字段级加密存量数据 | 项目未发布，直接改；不写兼容分支；`EncryptFieldAttribute` 相关测试同步更新 |
| app 引入加密存储影响原生包 | 加密密钥注入方式与 admin/home 对齐；原生包优先评估 Capacitor 安全存储；构建守卫保持 HTTPS 强制 |
| 显式视图注册表遗漏 home 视图导致 404 | P1-2 与 P1-1 同批；补「注册表覆盖种子菜单」测试（照 `admin/src/router/access.test.ts:82-101`） |
| 删除 `@mud/mobile-ui` 影响门禁与文档 | 同步 `check-boundaries.mjs`、`pnpm-workspace.yaml`、`AGENTS.md`、拆分方案；`pnpm check` 作为退出条件 |
| near-duplicate 门禁误报 | 先以告警模式运行一个迭代，收集误报后再升为错误 |
| 死代码删除误删仍被引用文件 | 逐文件 grep 引用；`leave/{api,data.tsx,route-query.ts}` 明确保留；删除后跑 `typecheck` + `test:unit` |
| 硬编码收敛改动面过大 | 按包分批：先 `@mud/foundation` 常量与 `@mud/core` 工具，再三端消费点；每批独立可验证 |

---

## 8. 需外部条件或决策的登记项

| 项 | 状态 | 说明 |
| -- | ---- | ---- |
| F2.7 home 浏览器验收 | 未执行 | 需本机数据库/Redis 与业务账号；自动化部分（typecheck/lint/单测/门禁）已全绿 |
| F3.6 Android/iOS 打包与真机 | 未执行 | 无 `app/android`、`app/ios`，无 `ANDROID_HOME`/Xcode/真机/推送凭证；P0-3 的推送解绑与 P1-4 的后台恢复重连需真机佐证，H5 路径已实现并有单测 |
| D1–D7 决策 | **已确认并全部实施** | D1/D2/D7 已落地；D6 复核后关闭；D3（无 Tailwind 原子类）/D4（删除 mobile-ui）/D5（注册表下沉）均已完成并有门禁 |
| `/auth/refresh` 端点 | **已确认存在** | `POST /auth/refresh`，请求字段 `refresh_token`，一次性轮换；app 已接入（P1-5） |
| `pnpm install` | **已执行** | 依赖已安装；`check`/`typecheck`/`lint`/`test:unit` 结果见 §5.4 |
| app dev host 白名单 | **保留现状** | 真机联调需经局域网 IP 访问 dev server，收紧会打断调试链路（P1-17 已记录取舍） |
| CSP 上线验收 | 未执行 | `nginx.conf` 已加 CSP，需在真实构建产物上确认无内联脚本/样式阻断（entry config 已是外链脚本，风险已降低） |
