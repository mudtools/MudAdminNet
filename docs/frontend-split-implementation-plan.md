# 系统前端拆分实施方案（管理端 / 业务端 / APP 端 / 公共 UI）

| 项目 | 内容 |
| -------- | ------------------------------------------------------------------- |
| 文档版本 | v2.4（2026-11-28，补齐 F5 管理端/业务端底座统一反向引用与最终验证） |
| 文档定位 | 前端最终架构、后端前置契约与分阶段实施验收 |
| 产品依据 | `docs/blueprint/system-blueprint-prd.html` INIT-1 / INIT-2、M1 / M2 |
| 技术基线 | .NET 10、Vue 3.5.46、Vite 8.3.8、pnpm 12.21.0、Vant 4.10.2 |
| 适用约束 | 项目未发布，不兼容旧数据、不保留过渡开关、不提供前端安全降级 |
| 读者 | 产品、架构、前后端、测试、实施 |

---

## 0. 多维评审结论

### 0.1 评审结论

| 视角 | 核验问题 | 结论 | 已纳入本文的修订 |
| ---------- | ---------------------------------------------- | ----------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------- |
| 产品经理 | 双入口、业务应用目录、移动审批是否解决真实问题 | 成立。平台治理与个人作业混在同一入口，权限收口、独立发布和移动办理均无法闭环 | 管理端只做治理与设计；业务端只做“与我相关”；APP 先完成待办审批 |
| 产品经理 | 页面范围是否完整、是否过度承诺 | 原方案把消息、应用下线、渠道免登、推送、搜索写成已完成能力，实际并无对应后端契约 | 消息先补分页/已读/未读；渠道免登与原生推送单独设准入；搜索不进入本期 |
| 系统架构师 | 前端过滤能否构成安全边界 | 不能。原方案依赖 `ext.domain` 和前端白名单，服务端没有域过滤，且登录未执行 `sys_client` 策略 | 正式增加 `SysClient.Domain`、`SysMenu.Domain/BusinessAppId/Mobile`；域以已验签 token 的 `clientid` 为真相源 |
| 系统架构师 | 会话隔离是否已经成立 | 仅部分成立。运行期校验 clientid，但登录未校验客户端状态/授权类型，活跃超时和固定超时未参与签发 | 登录执行客户端策略；三端独立 clientId；会话按客户端超时；设备标识进入 token 与 refresh |
| 系统架构师 | 应用目录与菜单授权是否闭环 | 原方案只有页面与接口草案，没有持久化、可见范围、发布校验、菜单归属和越权保护 | 增加业务应用聚合、可见范围表、菜单直接归属、发布/下架服务和查询过滤 |
| 前端工程师 | 包粒度是否合理 | 原方案 15 个包过度拆分，多个包只有少量常量，制造跨包循环和发布噪声 | 合并为 9 个源码包（后续新增 `ai`、`documents` 两个业务共享包，现为 10 个）；叶子能力归 `foundation`，PC Shell 归 `shell`，工作流 core/UI 同包子路径 |
| 前端工程师 | 是否存在重复实现 | 请求异常/登出存在双链路；通知 store 反向依赖布局类型；工作流页面引用设计态分类树；存在未使用 WebSocket 工具 | 请求与登出统一；通知类型下沉；工作流共享树独立；删除死代码；门禁禁止应用间引用和同名组件 |
| 质量保障 | 测试是否可落地 | 原方案只有命令和人工验收，缺少路由、权限、请求多实例、票据、域过滤、产物和移动异常测试 | 建立单元、组件、契约、架构、构建产物、浏览器、真机六层测试；无设备/数据库时明确标注未执行 |
| 质量保障 | 验收是否可判定 | 原方案允许 mock、feature flag、回滚域标记，和“项目未发布”约束冲突 | 删除全部过渡分支；每阶段以可重复命令和制品断言作为退出条件 |

### 0.2 最终决策

1. **仓库**：`frontend/` 提升为唯一 pnpm workspace 根，保留 `admin`、`home`、`app` 三个应用目录。
2. **应用组合**：三个独立 SPA，不使用微前端、iframe 页面嵌套或多 HTML 单构建。
3. **共享方式**：私有源码 workspace 包，Vite 直接编译，不发布 npm，不产出包级 dist。
4. **隔离**：正式菜单域 + 客户端访问路径 + 服务端查询过滤 + 前端路由守卫 + 构建产物检查；不再使用 `ext.domain` 和路径猜测。
5. **会话**：`admin`、`biz`、`app` 三个独立客户端与存储命名空间；入口切换使用 60 秒一次性票据。
6. **移动端**：Vue 3 + Vite + **Vant 4.10.2** + Capacitor；组件从 Vant 适配出口引入，页面骨架样式在 `@mud/styles/mobile.css`（原 `@mud/mobile-ui` 包零消费，已按 D4 删除）。
7. **包数量**：`foundation`、`styles`、`contracts`、`core`、`stores`、`ui`、`shell`、`workflow`、`ai`、`documents`，共 10 个（`mobile-ui` 已按 D4 删除，移动端页面骨架样式并入 `@mud/styles/mobile.css`）。
8. **迁移**：后端正式契约与种子先落地；前端按 F0 → F1 → F2 → F3 → F4 → F5 一次性切换，不保留旧客户端、旧域字段或降级页面；F5 单独收敛管理端与业务端底座，详见 `docs/frontend-admin-biz-ui-unification-plan.md`。

---

## 1. 现状基线

### 1.1 已核实事实

| 部位 | 当前实现 | 拆分影响 |
| -------- | ----------------------------------------------------------------------------------------- | ----------------------------------------------- |
| 工作区 | `frontend/admin` 是应用兼工具链 workspace 根，仅收录 `internal/*`、`scripts/*` | 上移为 `frontend` 根，锁文件唯一 |
| 依赖 | 应用依赖全部使用 `catalog:`；实际 `packageManager=pnpm@12.21.0` | 根目录统一 catalog，应用不再维护版本 |
| 请求 | `src/utils/http/index.ts` 模块级创建 Alova，耦合 preferences、stores、i18n、antd、RSA/AES | 改为应用装配的请求实例，API 只依赖注入的 client |
| 异常 | `utils/http/checkStatus.ts` 与 `api/helper.ts` 各有一套异常/登出逻辑 | 合并为唯一错误处理器 |
| SSE | `fetch` + `Authorization` 头，`clientid`/`connectionId` 走 Query | 保留传输协议，连接生命周期移入 core |
| 路由 | 本地 `generateAccess` 将后端 component 归一为 `/workflow/...vue` 后查 `import.meta.glob` | 共享视图改为显式 component key 注册表（已落地：`home/src/router/component-views.ts`，并有「覆盖后端种子菜单」测试兜底；admin 仍保留 glob，属 P2 收敛范围） |
| 菜单 | `SysMenu` 只有 `Ext`；`getRouters` 不按入口过滤 | 增加正式域字段与服务端过滤 |
| 客户端 | 仅有 `pc` 种子；登录未读取 `sys_client`；运行期校验状态/IP/路径 | 三客户端种子、登录策略、超时与版本协商 |
| 业务应用 | 无实体、表、接口、权限或页面 | 本期新增完整纵向切片 |
| 工作流 | 待办、已办、抄送、详情、发起、办理、转办等接口已存在；任务 CAS 保证失效 | 复用服务端办理语义，前端补幂等键与移动投影 |
| 消息 | 仅有近 30 天、每组 100 条的聚合 inbox，无分页、未读数和已读接口 | 补消息查询与已读契约 |
| 设备 | 无设备注册、推送令牌或按设备撤销 | 新增设备纵向切片；原生推送凭证由部署环境提供 |
| 测试 | 79 个前端测试文件，SSE/导出/设计器有覆盖，路由守卫、HTTP 拦截器、业务页覆盖不足 | 测试随包迁移并补关键路径 |

### 1.2 拆分必要性

- 同一菜单树同时暴露治理与作业，业务角色无法获得独立首页和导航。
- 单产物无法独立发布、回滚和限制依赖体积。
- 同一 token/clientId 无法表达管理端与业务端不同的超时、访问路径和审计语义。
- 设计器、表格、AI 配置等重依赖会随业务入口进入首屏。
- 移动端不能直接复用 PC 布局、动态菜单和表单渲染器。

---

## 2. 目标架构

### 2.1 仓库与包

```text
frontend/
├─ package.json / pnpm-workspace.yaml / .npmrc
├─ admin/                         @mud/admin-web
├─ home/                          @mud/biz-web
├─ app/                           @mud/mobile-app
├─ packages/
│  ├─ foundation/                 @mud/foundation
│  ├─ styles/                     @mud/styles
│  ├─ contracts/                  @mud/contracts
│  ├─ core/                       @mud/core
│  ├─ stores/                     @mud/stores
│  ├─ ui/                         @mud/ui
│  ├─ shell/                      @mud/shell
│  └─ workflow/                   @mud/workflow
├─ internal/
│  ├─ vite-config/
│  ├─ tsconfig/
│  └─ lint-configs/
└─ scripts/                       边界、体积、重复、API 漂移与产物检查
```

包规则：

- 所有包 `private: true`、`type: module`，`exports` 指向 `src`。
- 第三方版本只写根 `pnpm-workspace.yaml` 的 `catalog`。
- 包测试使用根 Vitest 配置；UI 测试使用 happy-dom。
- 不建立 `ui-lab`，组件状态由 Vitest 组件测试与浏览器验收覆盖。

### 2.2 依赖方向

```text
foundation ────────────────┐
styles ────────────────────┤
        ↓                  │
contracts → core → stores ──┼→ ui → shell
        ↓        ↓          │      ↓
workflow/core ──────────────┘   workflow/ui
                                  ↓
                                  admin / home / app
```

硬规则：

1. 应用之间禁止 import；包禁止 import 应用。
2. `foundation`、`contracts`、`workflow/core` 禁止依赖 Vue、Pinia、Vant、antdv-next、Capacitor。
3. `app` 禁止依赖 `ui`、`shell`、`workflow/ui` 等 PC 包。
4. 包禁止读取 `import.meta.env`；环境值由应用组合根注入。
5. 只允许包出口，禁止 `/src/` 深路径。
6. `stores` 不依赖布局；`workflow` 不依赖设计态页面；共享包不出现 `if (entry === ...)`。

### 2.3 包职责

| 包 | 职责 | 主要出口 |
| ----------------- | ------------------------------------------------------ | ------------------------------------------- |
| `@mud/foundation` | 常量、跨端类型、纯函数、加密算法、存储键 | `./core`、`./encryption` |
| `@mud/styles` | PC/移动设计令牌、Tailwind、主题映射 | `./tokens.css`、`./tailwind.css`、`./theme` |
| `@mud/contracts` | API 定义、DTO 映射、HTTP 工厂、请求类型 | `./http`、`./api/*` |
| `@mud/core` | 运行时上下文、会话、SSE、偏好、权限码、错误码 | `createRuntime`、`useRuntime` |
| `@mud/stores` | access/user/dict/tabbar/notify/loading，依赖运行时注入 | `createStores`、store hooks |
| `@mud/ui` | PC 基础件与通用业务件、图标、locale、Access | `./kit`、`./business` |
| `@mud/shell` | BasicLayout、认证页、个人中心、403/404、路由生成 | `createShell`、`generateAccess` |
| `@mud/workflow` | 纯 core 与 PC 办理视图、请假表单、描述组件注册 | `./core`、`./views` |

---

## 3. 后端正式契约

> 本章是前端拆分的同批前置，不以 mock 或 feature flag 代替。

### 3.1 客户端与菜单

| 端 | clientKey / clientId | deviceType | domain | 活跃 / 固定超时 |
| ------ | -------------------------- | ---------- | ------- | ---------------- |
| 管理端 | `admin` / `mud-admin-2026` | `pc` | `admin` | 30 分钟 / 8 小时 |
| 业务端 | `biz` / `mud-biz-2026` | `pc` | `biz` | 2 小时 / 7 天 |
| APP | `app` / `mud-app-2026` | `app` | `biz` | 7 天 / 30 天 |

- 删除默认 `pc` 客户端种子；三个客户端均启用。
- `SysClient` 增加 `Domain`、`MinClientVersion`；保留并真正执行 `GrantType/Status/AccessPath/IpWhitelist/ActiveTimeout/Timeout`。
- 登录拒绝停用客户端、未授权 grantType、非法 deviceType 和低于最低版本的客户端。
- `SysMenu` 增加 `Domain`、`BusinessAppId`、`Mobile`；按钮继承父菜单边界。
- 未归属业务应用的通用作业菜单（待办、已办、抄送、发起、我的申请、个人中心）保持可用；应用下架只影响该应用菜单。
- `getRouters` 从 token 的 clientid 找 domain，先过滤域与发布/可见范围，再执行角色授权和目录闭包。
- 管理端 API 由 client 访问路径拒绝 biz/app token；业务接口继续使用权限码和对象归属守卫。

### 3.2 业务应用目录

最小聚合：

- `SysBusinessApp`：Id、Code、Name、OwnerUserId、Status、Description、Create/Update/Version。
- `SysBusinessAppScope`：AppId、ScopeType（All/Role/Dept/User）、ScopeId。
- 菜单通过 `SysMenu.BusinessAppId` 直接归属一个应用。

规则：

- Code 唯一；仅 `biz` 域菜单可挂载；发布前至少一个菜单和一个可见范围。
- 发布后菜单才参与 biz/app 路由；下架立即从目录、搜索和深链移除。
- 用户可见范围与角色菜单权限取交集；超管不绕过业务应用可见范围。
- 查询我的应用只返回已发布且当前用户可见的应用。
- 无可见菜单的应用不返回“可进入”状态。

接口：

| 方法 | 路径 | 权限 |
| ------ | ----------------------------------- | ----------------------------- |
| GET | `/system/business-app/my` | 登录 |
| GET | `/system/business-app` | `system:business-app:list` |
| GET | `/system/business-app/{id}` | `system:business-app:query` |
| POST | `/system/business-app` | `system:business-app:add` |
| PUT | `/system/business-app/{id}` | `system:business-app:edit` |
| PUT | `/system/business-app/{id}/menus` | `system:business-app:edit` |
| POST | `/system/business-app/{id}/publish` | `system:business-app:publish` |
| POST | `/system/business-app/{id}/offline` | `system:business-app:publish` |
| DELETE | `/system/business-app/{id}` | `system:business-app:remove` |

### 3.3 入口票据与公开配置

- `POST /auth/entry/config`（匿名）：按 clientId 返回名称、domain、grantType、验证码开关、最低版本和客户端状态，不返回 secret。
- `POST /auth/entry/ticket`（登录）：签发 60 秒票据，绑定 userId、目标 clientId、domain、deviceId 和用途。
- `POST /auth/entry/exchange`（匿名）：原子消费票据，重新查询客户端与入口权限，签发目标端 token。
- 票据使用 Redis `SetIfNotExistsAsync` + `TakeAsync`，不使用 URL 传 token。
- 无目标入口权限时返回稳定错误码 `ENTRY_FORBIDDEN`，不泄露菜单结构。

### 3.4 消息与设备

- 消息 inbox 增加分页、类型筛选、未读计数和标记已读；已读状态按用户隔离。
- SSE 继续使用 Authorization 头；`kicked` 只停推送，`revoked` 才登出。
- `SysUserDevice` 记录 deviceId、userId、clientId、名称、系统、App 版本、pushToken、最后活跃时间。
- 登录可携带 deviceId；access token、refresh token 和会话均保留 deviceId。
- 设备页支持查看当前账号设备、注销指定设备；撤销同时清理 access/refresh 并广播 SSE。
- pushToken 按敏感数据处理，不写入日志；原生推送使用 Capacitor Push Notifications，FCM/APNs 凭证由部署注入。

### 3.5 工作流移动契约

- 复用 `pageByTaskWait/pageByTaskFinish/pageByTaskCopy/getTask/completeTask/taskOperation`。
- 新增移动投影：任务、表单只读值、附件、轨迹、可用动作、字段权限、失效原因；不向 APP 下发设计器配置。
- 办理请求增加 `idempotencyKey` 与 `expectedVersion`；服务端保存结果，重复请求返回首次结果，版本冲突返回任务已失效。
- 同意、驳回、转办使用同一任务归属校验；ButtonList 只作展示，不能作为授权依据。
- P0 只读办理；P1 才开放移动可编辑字段子集。

### 3.6 错误码与版本

| 错误码 | 场景 | 前端行为 | 实现状态 |
| ------------------------ | ---------------- | ---------------- | ---------------- |
| `ENTRY_FORBIDDEN` | 无目标入口权限 | 停留原端并提示 | 已实现：`createPlatformErrorHandler` 的 `stay` 分支，三端 bootstrap 注入 `message.warning` |
| `CLIENT_DISABLED` | 客户端停用 | 登录/维护页 | 已实现：先清会话再带 `?notice=maintenance` 回登录页 |
| `SESSION_REVOKED` | 当前会话撤销 | 清本端会话 | 已实现：`?notice=expired` 回登录页（app 额外解绑推送） |
| `VERSION_UNSUPPORTED` | 客户端版本过低 | 刷新/升级页 | 已实现：带 `?notice=upgrade` 回登录页提示升级 |
| `DOMAIN_MISMATCH` | 跨入口访问 | 403，不泄露对象 | 已实现：端侧路由到 `/403` |
| `TASK_ALREADY_PROCESSED` | 幂等请求已处理 | 展示首次办理结果 | 已实现（app）：清理幂等键并提示，不自动重试 |
| `TASK_STALE` | 任务已被他人办理 | 刷新列表与详情 | 已实现（app）：`emit('stale')` 刷新详情 |

---

## 4. 应用职责与页面归属

### 4.1 管理端 `admin`

只保留：

- 用户、角色、菜单、部门、岗位、字典、参数、客户端、敏感词、单据规则、OSS。
- 审计、在线用户、缓存、调度、服务监控。
- 流程分类、表单设计、流程定义、设计器、触发器、连接器、事件等待、监控、打印、SpEL。
- AI 模型/工具/知识空间配置。
- 安装向导、业务应用目录、入口与客户端配置。

删除 `views/demo` 和未使用的 WebSocket 消息工具。业务审批页不保留管理端入口。

### 4.2 业务端 `home`

- 工作台：应用卡片、待办摘要、未读消息、公告。
- 待办、已办、抄送、发起申请、我的申请、流程详情。
- 消息中心、只读公告、个人中心、AI 问答（P1）。
- 不包含 system 治理、monitor、tool、设计器、渠道凭证、安装向导。

### 4.3 APP `app`

| 优先级 | 页面 |
| ------ | ------------------------------------------------------------ |
| P0 | 登录、首页、待办/抄送/已办、待办详情与办理、消息、我的、设备 |
| P1 | 移动可编辑表单、拍照上传、公告详情、渠道免登 |
| P2 | 只读弱网缓存 |

不做用户/菜单/角色管理、流程设计、批量维护，不套壳管理端。

### 4.4 Vant 4 移动端

- 官方文档：<https://vant-ui.github.io/vant/#/zh-CN/home>。
- 使用 `vant@4.10.2`，peer 支持 `vue ^3.0.0`，与本仓 Vue 3.5.46 兼容。
- **`@vant/auto-import-resolver` 不采用**：三端统一用显式导入 + `vant/es/index.css`，理由是显式导入可被边界/重复门禁静态分析，按需解析器会让「组件到底从哪来」脱离类型检查；构建产物体积差异在 app 侧可接受。
- `NavBar`、`Tabbar`、`List`、`PullRefresh`、`Form`、`Field`、`Picker`、`Popup`、`ActionSheet`、`Uploader`、`Dialog`、`Toast` 由 `app/src/adapters/mobile-ui.ts` 统一再导出（原 `@mud/mobile-ui` 包已按 D4 删除，页面骨架样式在 `@mud/styles/mobile.css`）。
- 主题使用 Vant CSS 变量；共享品牌令牌在 `@mud/styles/mobile.css` 映射到 `--van-*`。
- 可点击区域不小于 44px，底部动作条适配 `env(safe-area-inset-bottom)`。
- 路由使用 hash 模式；H5 base 为 `/m/`，Capacitor `webDir=dist/app`、base 为 `./`。

---

## 5. 关键机制

### 5.1 请求与运行时

- 应用组合根调用 `createRuntime({ clientId, clientVersion, namespace, storage, apiBaseUrl, ... })`。
- runtime 创建 HTTP client、会话、SSE 和 stores；API 模块只持有注入的 client。
- HTTP 统一处理 clientid、版本、语言、token、RSA/AES、blob、401/403、业务错误和幂等头。
- 登出只有一条服务端撤销链路；前端只清当前 namespace。
- 多实例测试通过两个独立 runtime 验证 token、存储和 SSE 不串扰。

### 5.2 菜单与路由

- 后端返回 `domain/businessAppId/mobile`，前端不再解析 `ext`。
- 每个应用显式声明 `componentViews`；后端 component 直接匹配注册表 key。
- 解析顺序：应用视图 → 共享视图 → 403；未命中渲染 404 并记录错误，禁止空白页。
- 路由守卫在请求数据和渲染前校验 domain。
- 构建脚本扫描 biz 产物，断言不含 admin 设计器、监控、工具和 install chunk。

### 5.3 工作流共享

- `@mud/workflow/core`：schema、字段权限、动作可用性、幂等键、只读投影。
- `@mud/workflow/views`：task/start/processInstance/leave/delegate 与共享办理组件。
- 请假表单和描述组件只有一份；管理端设计预览与业务办理共用该出口。
- APP 只使用 core 投影和 Vant 动作条，不导入 PC 表单渲染器。

### 5.4 部署

| 端 | 命令 | base | 产物 |
| ------------ | ---------------------------- | ------------ | ---------------------------------------------------------- |
| admin | `pnpm build:admin` | `/admin/` | `frontend/admin/dist` |
| biz | `pnpm build:biz` | `/biz/` | `frontend/home/dist` |
| app H5 | `pnpm build:app:h5` | `/m/` | `frontend/app/dist` |
| app 原生 Web | `pnpm build:app:native` | `./` | `frontend/app/dist/app` |
| app 原生包 | `pnpm cap:sync` + 各平台编译 | 原生工程基址 | `frontend/app/android` 或 `frontend/app/ios`（当前未生成） |

- 原生 Web 构建必须通过 `VITE_API_BASE_URL` 注入完整 HTTPS API 地址；空地址或非 HTTPS 地址会拒绝构建。
- 三端独立构建、部署、回滚；静态资源 hash 长缓存，index.html 不缓存。
- `/prod-api/` 代理关闭 SSE buffering，保留 Authorization 头。
- APP 使用完整 HTTPS API 地址；CapacitorHttp 仅作为应用适配器选项。

---

## 6. 分阶段实施

### 6.1 F0：工作区与共享基建

- [x] F0.1 提升 workspace 根，迁移 catalog、internal、scripts 与锁文件。
- [x] F0.2 建立 9 个源码包（后续扩展为 10 个，含 `ai`/`documents`）与 exports/tsconfig/测试配置。
- [x] F0.3 合并请求异常/登出双链路，完成 runtime 工厂与多实例测试。
- [x] F0.4 迁移 foundation/styles/contracts/core/stores，删除应用内旧实现。
- [x] F0.5 迁移 PC UI 与 Shell，修复 store→layout、workflow→设计态页面倒置。
- [x] F0.6 建立边界、重复、体积、API 漂移门禁。

退出：admin 行为不变；`install/typecheck/lint/test/build/check:*` 全绿；管理端产物不超过基线 105%。

### 6.2 F1：管理端收敛与后端正式契约

- [x] F1.1 完成三客户端、菜单正式字段、登录策略、超时与版本校验。
- [x] F1.2 完成业务应用聚合、CRUD、可见范围、发布/下架、我的应用接口。
- [x] F1.3 完成入口公开配置与一次性票据。
- [x] F1.4 管理端新增业务应用目录、入口配置和 client domain/version 编辑。
- [x] F1.5 admin 只返回 admin 域菜单；安装向导仅 admin。
- [x] F1.6 更新种子、权限目录、OpenAPI 基线与后端测试。

退出：业务 token 不能取得 admin 菜单或访问 admin API；应用发布/下架、票据重用与过期测试通过。

验证记录（2026-11-27）：后端最终构建 0 警告、0 错误；ArchTests 83、ContractTests 116、UnitTests 1206、Demo 27、Workflow 759、离线 IntegrationTests 254 项全部通过。匿名票据兑换按重建后的目标身份判权，设备不匹配也会原子消费票据；管理端显式视图注册表覆盖 47 个种子治理页并排除 6 个个人业务页。真实 MySQL 验收发现并修复消息未读反查询的 `read` 保留字别名，已补 SQL 生成回归。

### 6.3 F2：业务工作台

- [x] F2.1 新建 home 应用，复用 runtime、stores、shell、workflow。
- [x] F2.2 完成工作台、应用卡片、待办摘要、消息与公告。
- [x] F2.3 完成消息分页、未读、已读与深链失效提示。
- [x] F2.4 完成个人中心与渠道绑定状态。
- [x] F2.5 业务菜单改 domain=biz，管理端删除对应入口。
- [x] F2.6 管理端到业务端免密切换与审计。
- [ ] F2.7 独立构建、产物检查与浏览器验收。

退出：业务账号完成登录→待办→办理→已办；菜单无交叉；地址与接口越权被拒；admin 产物不含业务页，biz 产物不含治理页。

验证记录（2026-11-27）：home 10 个测试文件 56 项、admin 306 项通过；全工作区类型检查、admin/biz 独立构建、语义产物检查、体积检查、重复与边界检查通过。真实 MySQL/Redis 安装向导全部步骤成功，API 重启后管理端登录、部门列表和三类消息盒均返回 200；业务端真实登录、工作台摘要、我的申请列表和 SSE 均返回 200，治理深链 `/system/user` 正确落到 `/403`。本轮修复消息未读反查的 MySQL `read` 保留字别名、未读数字符串拼接、消息 Drawer 的 `size` 属性，以及 `auth → router → guard → stores` 运行时初始化环，并补渲染与路由回归。真实请假表单已填写并提交；因管理员尚未配置 `LEAVE_APPLY` 返回明确业务错误，符合 `docs/bill-rule-plan.md` §4.10，安装 PRD 的矛盾描述已同步修正。登录→待办→办理→已办及免密切换尚未完成；Browser 面板可操作，但管理端会话已退出，登录需由用户完成，未读取或提取凭据，也未以 mock 或脚本点击替代验收。

### 6.4 F3：Vant APP 与移动办理

- [x] F3.1 建立 Vant 4 + Capacitor 工程、主题、路由和 mobile-ui。
- [x] F3.2 登录、设备登记、首页、待办/抄送/已办列表。
- [x] F3.3 只读详情、附件、轨迹、同意/驳回/转办与幂等。
- [x] F3.4 消息、站内信、深链、设备管理。
- [x] F3.5 原生推送注册与恢复前台同步；H5 无推送时明确降级为站内信。
- [ ] F3.6 Android/iOS 打包检查；有设备与推送凭证时执行真机验收。

退出：H5 与原生构建通过；自动化覆盖重复提交、任务失效、断网、会话过期；真机结果单独记录，不以 mock 代替。

验证记录（2026-11-27）：APP 11 个测试文件 60 项通过，覆盖重复提交、任务失效、断网重试、会话过期、推送注册/降级、令牌重试与转办弹窗焦点；根类型检查与 lint 通过。真实 H5 登录页已加载入口配置并显示验证码，无脚本异常；登录→待办→办理→已办尚未完成，当前没有可复用的 APP 登录会话，未读取或提取凭据，也未以 mock 替代验收。admin、biz、app H5、app native Web 四份产物均通过体积和语义检查；native Web 使用保留域名 `https://api.example.invalid` 仅作构建占位，不是部署配置。`pnpm cap:sync` 退出码为 0，但当前不存在 `frontend/app/android`、`frontend/app/ios`，因此没有生成或编译原生安装包。`ANDROID_HOME`、`ANDROID_SDK_ROOT` 未设置且无 `adb`，Windows 无 Xcode，亦无真机与推送凭证；Android/iOS 打包和真机验收未执行。

### 6.5 F4：收口

- [x] 删除所有临时 re-export、重复组件、死代码和旧单应用文档描述。
- [x] 主题令牌唯一来源，PC/移动主题回归。
- [x] 边界、体积、重复、API 漂移、产物检查纳入根门禁。
- [x] 无障碍、键盘、焦点、字号、点击区域检查。
- [x] 从干净工作区按文档完成安装、构建与测试。

验证记录（2026-11-27）：临时干净工作区按文档执行 `pnpm install` 与完整 `pnpm gate` 成功，覆盖边界（12 个 Owner、1142 个源码文件）、重复（959 个源码文件、158 个 barrel）、API 漂移（269/269）、类型检查、lint（0 error，21 个 warning）、21 项门禁脚本测试、809 项包测试、四份 SPA 构建、体积与产物检查；native Web 构建仅注入保留域名 `https://api.example.invalid`。干净工作区 2803 个源文件与当前工作树逐字节一致。pnpm 12 原生二进制包装器内嵌 Node 22.17.0，因此仍输出项目不支持的引擎警告；实际脚本 PATH 与 `pnpm exec node` 均为 Node 24.22.1，未修改系统运行时或放宽 engines。已删除 admin demo、未使用的 layout hooks barrel、mobile-ui 空壳出口、永久隐藏通知操作和 WebSocket 死配置；品牌色与移动语义色收敛到共享令牌，Shell 搜索/偏好选择器和 APP 转办弹窗补齐键盘、焦点、ARIA 与触摸区域。

### 6.6 F5：管理端与业务端底座统一（已完成）

- [x] F5.1 两端统一 `MudThemeProvider`、偏好种子色/圆角唯一来源与业务端工程链。
- [x] F5.2 补齐 `@mud/ui/theme`、`@mud/ui/business`、`@mud/ui/grid`、`@mud/ui/loading` 与 Shell 通知/锁屏/用户下拉/权限/路由生成出口。
- [x] F5.3 工作台、消息、个人中心、工作流列表复用共享业务件；403/404 与认证页骨架同源。
- [x] F5.4 biz 产物禁止 vxe/chart/form-create 重型 chunk；应用级主题覆盖由 AST 测试保护，并拒绝动态 theme、shorthand 与 spread 等不可静态证明安全的写法。
- [x] F5.5 修复安全 redirect、未知路径 404、清除偏好登出、工作流业务表单深链、请假详情权限回退、Fallback/AccessControl 与首屏遮罩缺陷。
- [x] F5.6 biz 登录能力种子收窄为 `password`，补齐 Shell、业务页、路由 helper 与门禁回归测试。

详细任务矩阵、文件落点、风险取舍和验证边界以 `docs/frontend-admin-biz-ui-unification-plan.md` 为准，本文不再复制维护。

验证记录（2026-11-28）：前端 `check/typecheck/lint` 通过（0 error、13 warning），24 项门禁脚本测试与 11 个包共 952 项测试通过；admin/biz/app H5/app native 四份构建、产物和体积门禁通过。后端六套件共 2520 项通过。业务端 dev 登录页、品牌、主题变量、首屏遮罩移除与未登录未知路径 redirect 已做浏览器结构验收；真实账号登录与已登录业务数据链路因本机未安装数据库/Redis 未执行，未以 mock 伪装通过。

---

## 7. 测试方案

### 7.1 层次与门禁

| 层次 | 覆盖 | 执行 |
| ------ | -------------------------------------------------------------------- | ------------------------------- |
| 单元 | 域过滤、票据、应用可见范围、HTTP 多实例、SSE、错误码、幂等、路由归一 | `pnpm test:unit`、`dotnet test` |
| 组件 | Vant 封装、PC Shell、工作流办理、消息、应用卡片、空/错/弱网态 | Vitest + happy-dom |
| 契约 | OpenAPI 纯增量、DTO、权限目录、黄金报文 | `MudAdmin.ContractTests` |
| 架构 | 包边界、无环、无深路径、无应用互引、种子权限覆盖 | `check:boundaries`、`ArchTests` |
| 构建 | 三端构建、首屏体积、chunk 归属、base 路径 | `check:size`、`check:artifacts` |
| 浏览器 | 登录、菜单、深链 403、待办办理、消息已读、入口切换 | browser-use |
| 真机 | Android/iOS 审批、推送、后台恢复、安全存储 | 有设备时人工执行并留证 |

### 7.2 必测异常

- 业务 token 直接访问 admin 地址/API。
- 同名账号双标签、双端登录、单端登出、撤销其他设备。
- 票据 60 秒过期、重复兑换、目标端停用、无入口权限。
- 应用下架后卡片/搜索/深链不可用，通用待办仍可办理。
- 两人会签，第二人提交时任务已失效。
- 同一幂等键重试不重复推进流程。
- 断网/超时保留意见，不自动重提。
- SSE `kicked` 不登出，`revoked` 登出。
- 消息已读跨端一致，深链目标不存在有解释。

### 7.3 根命令

```powershell
cd frontend
pnpm install
# 完整 gate 含原生 Web 构建；保留测试域名仅用于构建校验，不是部署地址
$env:VITE_API_BASE_URL='https://api.example.invalid'
pnpm gate
# 仅在已生成对应平台工程后执行
pnpm cap:sync
```

后端：

```powershell
cd backend
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
# 按 AGENTS.md 执行离线 IntegrationTests
```

---

## 8. 完成定义

1. 三个应用可独立安装、启动、构建、部署和回滚。
2. 包边界 0 违规，应用间无引用，PC 包不出现在 APP 依赖图。
3. admin/biz 菜单、地址、接口、产物四层隔离。
4. 业务应用发布、下架、可见范围和菜单归属由服务端强制执行。
5. 管理端与业务端使用独立 clientId/namespace，票据切换免密且单次使用。
6. 消息未读/已读跨端一致；设备撤销清理 access/refresh/SSE。
7. APP 使用 Vant 4，真机完成一次审批；无真机时明确标记未执行。
8. 重复办理、任务失效、弱网、会话过期均有自动化或真机证据。
9. 全部门禁通过；未执行项不得以 mock、跳过或通知代替证据。
10. 管理端与业务端主题、业务件、Shell 配套能力同源；F5 任务矩阵与最终验证结果同步维护在 `docs/frontend-admin-biz-ui-unification-plan.md`。

---

## 9. 风险与控制

| 风险 | 控制 |
| -------------------------------- | ------------------------------------------------------------------------ |
| 后端正式契约未完成导致前端返工 | F1 前后端同批落地，禁止 mock/feature flag |
| 抽包引入认证回归 | runtime 多实例测试、HTTP/SSE 回归、admin 浏览器验收 |
| 业务应用权限与角色权限取交集错误 | 服务端统一查询，越权用例覆盖超管、普通角色、下架应用 |
| 工作流共享后仍引用设计态页面 | 依赖门禁 + 组件注册表测试 |
| APP 误引入 PC 重依赖 | package.json 与构建产物双重断言 |
| Vant/Capacitor 版本升级 | catalog 锁版本，mobile-ui 单层封装，组件回归 |
| 原生推送缺凭证/真机 | 代码与打包可验，推送真机项单独阻塞，不伪造通过 |
| 文档与命令漂移                   | 根脚本为唯一来源，F4 干净工作区复跑；F5 在拆分文档与统一方案之间双向引用 |
