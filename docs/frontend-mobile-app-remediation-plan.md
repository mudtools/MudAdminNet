# 移动端 APP（@mud/mobile-app）功能审计、UI 整改与主题化方案

| 项目 | 内容 |
| --- | --- |
| 文档版本 | v1.1（2026-12-05，全量 P0~P2 实施完成 + 逐条状态回填；实施结果见 §10） |
| 文档定位 | `frontend/app` 的「功能与逻辑链条审计 → UI 整改 → 明暗/皮肤能力」一体化方案；后续修订直接改本文件，不另出新文档 |
| 适用约束 | 不新增应用、不引入 PC UI 包（`@mud/ui`/`@mud/shell`/`antdv-next`）、app 端禁用 Tailwind 原子类、共享包禁用 `import.meta.env` 与 `@/` 别名（`frontend/scripts/check-boundaries.mjs:405-410`、`:162-177`、`:351-356`） |
| 依据 | 本仓库源码走查（证据格式 `路径:行号`）；后端契约以 `backend/` 控制器与 DTO 为准 |
| 读者 | 前端工程师、产品经理、系统架构师、测试 |

---

## 0. 评审结论摘要

1. **功能面**：APP 共 18 条路由、13 个业务页面，覆盖登录、工作台、任务（待办/已办/抄送）、任务办理、消息、文档中心、AI 对话、知识库、登录设备、我的、发起流程。**但有 5 项能力在 APP 上等于不可用**：发起流程（无业务表单路由）、文档回收站（孤儿路由）、文档预览（缺 Tailwind，布局塌陷）、候选任务认领与加签/减签（后端有、端上没接）、任务详情未读态（字段错位，恒为已读）。
2. **前后端链条**：APP 调用的后端接口**全部真实存在**，无 404 级断裂；`clientId = mud-app-2026` 与后端 `[ClientAccess("biz","app")]` 完全匹配。问题集中在 3 类：**字段错位 1 处**（`Unread` vs `ccUnread`）、**权限错配 1 处**（知识库原文下载要 `ai:knowledge:read`，业务端只授 `ai:knowledge:apply`）、**后端能力未接入 3 处**（认领、加减签、跨端票据）。
3. **缺陷台账**：P0 10 项（功能不可用/数据错误/越权）、P1 30 项（数据不一致与逻辑漏洞）、P2 7 组（工程化、可访问性、体验）。其中 **6 项需要后端配合**（当前设备识别、详情未读字段、认领/加减签投影、知识库权限、转办空目标、抄送 `hisTaskId`）。
4. **UI 根因不是"某个页面丑"，而是没有设计体系**：`--mud-*` 令牌只有 35 行、**只有一套浅色值**（`packages/styles/src/tokens.css:1-35`）；`mobile.css:38-94` 提供的 `.mud-mobile-page*` 骨架类**零页面使用**；各页自建类名 + 硬编码颜色 40+ 处、圆角 6 种口径（6/8/10/12/14/999px）、字号 11 种（11~26px）、间距无令牌；首页仍是"渐变 hero + 负 margin 卡片 + Vant 默认 Cell/Tag"的旧式观感；触摸目标多处 < 44px；`index.html:7` 禁用缩放违反 WCAG 1.4.4。
5. **主题能力**：PC 端是「`PreferenceManager`（状态/持久化/跟随系统）→ `html.dark` class → antdv `cssVar` 落地颜色」三层结构。**移动端可零成本复用状态层，但 `--mud-*` 完全没有暗色覆盖、Vant 也没有暗色 class 桥接**，所以现在即使切 `.dark` 也不会有任何视觉变化；皮肤色 PC 端只有自由取色器（无预置色板、无派生算法），移动端需自建（复用 `@mud/foundation` 的 `TinyColor`）。
6. **建议节奏**：**P0（缺陷修复 + 主题底座，2~3 人日）→ P1（设计体系 + 6 个核心页面改版，4~6 人日）→ P2（功能补齐与工程化，按需）**。P0 完成后 APP 即可用且支持明暗/皮肤；P1 完成后才是"看起来像现代产品"。
7. **实施结果（v1.1）**：全量 P0~P2 已落地。§3 台账中 **A-01~A-10、B-01~B-30、C-01~C-07 共 47 项里 33 项完全闭环**，其余为「部分闭环 + 明确未闭环原因」（原生能力、后端上报接口、产品决策三类）。**逐条状态、证据与未闭环清单见 §10**；§3 保留为审计快照，不随实施改写。

---

## 1. APP 端功能全景

### 1.1 页面 × 能力矩阵

| 模块 | 路由（`src/router/index.ts`） | 数据来源 | 关键能力 | 现状评级 |
| --- | --- | --- | --- | --- |
| 登录 | `/login`（:7-11） | `GET /auth/code`、`POST /auth/login` | 验证码、密码显隐、离线拦截、平台提示 | ⚠️ 验证码接口失败即锁死（见 A-06） |
| 工作台 | `/`（:42-47） | `/resource/message/box`×3、`/workflow/task/pageByTaskWait`、`/system/menu/getRouters` | 问候、待办/未读数、宫格入口 | ⚠️ 静默降级、SSE 不刷新、暴露内部术语 |
| 发起流程 | `/start`（:48-53） | `GET /workflow/form/startable` | 流程目录、业务表单入口 | ❌ **不可用**（无业务表单路由，A-05） |
| 任务列表 | `/tasks/:kind`（:54-59） | `pageByTaskWait/Finish/Copy` | Tab、下拉刷新、触底加载、空/错/离线态 | ⚠️ 无搜索筛选、断网刷新清空列表 |
| 任务详情 | `/tasks/:kind/:taskId`（:60-65） | `GET /workflow/task/mobile/{id}`、`POST /workflow/task/ccRead/{id}` | 表单分区、附件、时间轴、办理面板 | ⚠️ 附件原生端失效、未读态恒 false |
| 文档列表 | `/documents`（:66-72） | `@mud/documents/api` | 搜索、上传、触底加载 | ⚠️ 写死 `scope:'mine'`、无离线处理 |
| 文档详情 | `/documents/:id`（:79-84） | 同上 | 预览、下载、收藏、分享 | ⚠️ 参数变化不重载、分享先建后确认 |
| 文档回收站 | `/documents/recycle`（:73-78） | 同上 | 恢复/彻底删除/清空 | ❌ **UI 不可达**（孤儿路由，A-01） |
| AI 对话 | `/ai`（:85-90） | `@mud/core/ai` + `POST /ai/chat/stream` | 流式、附件、历史会话、引用 | ⚠️ 复制只能双击、布局高度失效 |
| AI 知识库 | `/knowledge`（:91-97） | `createAiKnowledgeApi` | 目录、文档、原文下载 | ⚠️ 无加载/错误态、下载权限错配 |
| 消息 | `/messages`（:98-103） | `GET /resource/message/box`、`PUT /resource/message/read/{id}` | 三分类、已读、深链打开 | ⚠️ 已读同步冗余请求、无全部已读 |
| 登录设备 | `/devices`（:110-115） | `GET /monitor/online`、`DELETE /monitor/online/myself/{tokenId}` | 列表、移除（带确认） | ❌ **当前设备识别错误**（A-02） |
| 我的 | `/profile`（:104-109） | 会话 store | 个人信息、设备入口、退出登录 | ⚠️ 残留调试入口、无外观设置 |
| 错误页 | `/403` `/offline` `/error` `/session-expired` `404`（:12-37、:118-124） | — | 重试、返回 | ⚠️ 承诺与实现不符、重试可能循环 |

### 1.2 导航与外壳

- Tabbar 固定 4 项（首页/任务/消息/我的，`src/layouts/MobileLayout.vue:18-28`），`active` 只在 `tasks`/`task-detail` 间归并（:13-17）→ **`/start` `/documents` `/knowledge` `/ai` `/devices` 五个页面在 Tabbar 上无高亮**（**已修复**：二级页改为隐藏 Tabbar，见 §10.2 B-25）。
- **Tabbar 无未读角标**（:53-63），未读数只出现在首页（`HomeView.vue:124-130`）。
- 无 `<KeepAlive>` / `<Transition>`（:51 裸 `RouterView`）→ Tab 切换丢失分页数据与滚动位置。
- 内容区 `padding-bottom: calc(58px + env(safe-area-inset-bottom))`（:75）**硬编码 58px**，与令牌 `--mud-mobile-tabbar-height: 50px`（`tokens.css:32`）及 `TaskActionPanel.vue:303` 的 50px 三处冲突。
- `.mobile-layout` / `.mobile-content` 用 `min-height: 100vh`（:69、:74）→ 子组件 `height:100%` / `flex:1 + overflow:auto` 失效（直接导致 AI 页与文档列表内部滚动不生效）。

### 1.3 原生（Capacitor）与 H5 差异

| 维度 | H5 | 原生 | 风险 |
| --- | --- | --- | --- |
| 网络监听 | `window online/offline` | Capacitor `Network` | 原生 `getStatus()` 抛错后**不再安装监听**（`composables/network.ts:52-61`） |
| 附件/头像 URL | 落 H5 origin | Android `https://localhost`、iOS `capacitor://localhost` | 任务附件未补 API 基址 → iOS 全失效、Android 指向错误主机（A-03） |
| 推送 | 无 | FCM/APNs | 深链字段只认 `link`/`path`（`native/push.ts:71-72`） |
| 返回键 | 浏览器 | `backButton` | 首页直接 return（`native/lifecycle.ts:39-43`），安卓首页无法退出 |
| 登录加密 | `.env.development` 开启 | `.env.native:4` `VITE_API_ENCRYPT=false` | **原生包默认明文传密码**（仅靠 HTTPS） |
| 启动背景 | — | `capacitor.config.ts:19` `backgroundColor:'#f7f8fa'` | 与 `--mud-color-background:#f5f7fa` 不一致，暗色下首屏闪白 |

---

## 2. 前后端逻辑链条核对

### 2.1 契约核对表（节选关键链路）

| 前端调用 | 后端实现 | 结论 |
| --- | --- | --- |
| `GET /auth/code` | `CaptchaController.cs:32` | ✅ |
| `POST /auth/login`（`api/client.ts:126-154`） | `AuthController.cs:21` + `LoginBody.cs:10-40` | ✅ 字段一致，`[ApiEncrypt]` 对应前端 `encrypt:true` |
| `POST /auth/logout` / `/auth/refresh` | `AuthController.cs:37` / `:48` | ✅ refresh 双令牌轮换语义一致 |
| `POST /auth/entry/config|ticket|exchange` | `AuthController.cs:58/66/75` | ⚠️ 后端齐备，**APP 无任何调用方**（跨端票据未接入） |
| `GET /system/user/getInfo` | `SysUserController.cs:140` | ✅ `ClientAccess("admin,biz","pc,app")` |
| `GET /system/menu/getRouters` | `SysMenuController.cs:33` + app 剪枝 `SysMenuQueryHandlers.cs:131-135` | ✅ 入口 `component` 与 `workspace/entries.ts:40-96` 映射表完全对齐 |
| `GET /workflow/task/pageByTaskWait|Finish|Copy` | `FlowTaskController.cs:27/40/81` | ✅ |
| `GET /workflow/task/mobile/{taskId}` | `FlowTaskController.cs:103` + `MobileTaskDtos.cs:4-104` | ⚠️ **未读字段错位**：后端 `Unread`（`MobileTaskDtos.cs:73`）vs 前端读 `ccUnread`（`services/mobile-projection.ts:65`） |
| `POST /workflow/task/completeTask` | `FlowTaskController.cs:138` + `FlowEngineDtos.cs:29-47` | ✅ 乐观锁 `X-Expected-Version` + `Idempotency-Key` 链路一致 |
| `POST /workflow/designer/execute/handle` | `FlowDesignerController.cs:137-149` | ✅ `preserveFormData` 命中 |
| `POST /workflow/task/taskOperation/transferTask` | `FlowTaskController.cs:185` | ⚠️ 目标来自直属部门（`GetMobileTaskQueryHandler.cs:192-194`），无部门用户为空但动作仍下发 |
| `POST /workflow/task/ccRead/{taskId}` | `FlowTaskController.cs:239`（参数为 **hisTaskId**） | ⚠️ 语义脆弱：详情投影 `Id/TaskId` 是原待办 id（`GetMobileTaskQueryHandler.cs:42,121-122`） |
| `POST /workflow/task/claimTask/{taskId}` | `FlowTaskController.cs:224` | ❌ **APP 未接入**，候选池任务只能看不能办 |
| `taskOperation addSignature/reduceSignature` | `FlowEngineCommands.cs:211-214` | ❌ **APP 未接入**（`types/mobile.ts:6` 只有 approve/reject/transfer） |
| `GET /workflow/form/startable` | `FlowFormController.cs:101` | ✅ 接口可用，但端上无业务表单路由 → 功能不可用 |
| `GET /resource/message/box` / `PUT /resource/message/read/{id}` | `SysMessageController.cs:23` / `:36` | ✅ |
| `GET /resource/message`（SSE） | `SseController.cs:22,38,41` | ✅ `clientid`/`connectionId` 一致，令牌走 header |
| `PUT/DELETE /monitor/online/myself/push-token` | `SysUserOnlineController.cs:50/61` | ✅ 7 字段 1:1 |
| `GET /monitor/online` | `SysUserOnlineController.cs:34` + `MonitorDtos.cs:24-55` | ⚠️ **无 `deviceId`/`isCurrent`**，前端无法识别本机（A-02） |
| `DELETE /monitor/online/myself/{tokenId}` | `SysUserOnlineController.cs:72` | ⚠️ 后端未阻止撤销自身会话 |
| 文档 `/document/*`（list/detail/policy/upload/preview/download/share/favorite/category/recycle） | `DocumentController.cs:36~397` | ✅ 路径与权限码一致；回收站预览/下载为 `PermissionMode.All`（:239-248），自建角色易 403 |
| AI `/ai/config|consent|attachment|chat/stream|session/*` | `AiChatController.cs:62~199`、`AiSessionController.cs:23-54` | ✅ `ClientAccess(pc,app)` |
| 知识库 `/ai/knowledge/catalog*`、`/{id}/documents/{docId}/content` | `AiKnowledgeCatalogController.cs:19,24`、`AiKnowledgeController.cs:169-171` | 🔒 **权限错配**：内容读取要 `ai:knowledge:read`，业务端菜单只授 `ai:knowledge:apply`（`InstallSeedData.cs:188-190`） |

### 2.2 结论

- **无 404 级断裂**；`clientId`（`packages/foundation/src/core/constants/core.ts:69`）与后端种子（`InstallSeedData.cs:512`）一致，权限面无系统性阻塞。
- **必须后端配合的 6 项**：① `SysUserOnlineVo` 增 `deviceId`/`isCurrent`；② `MobileTaskDetailVo` 补 `hisTaskId`（或统一未读字段名）；③ 移动投影补 claim / 加减签动作；④ 知识库内容读取权限与菜单授权对齐；⑤ `targets` 为空时不下发 transfer；⑥ `RemoveSelfOnlineCommand` 拒绝撤销当前会话。
- **端上可自解的其余项**：路由权限校验、孤儿路由、URL 基址、预览样式、业务表单路由、双触发与静默失败等。

---

## 3. 缺陷台账

> 级别：P0 = 功能不可用/数据错误/越权；P1 = 数据不一致或逻辑漏洞；P2 = 工程化、可访问性、体验。
>
> **本节是审计快照（v1.0），行号与现状可能已不一致；实施后的逐条状态与证据以 §10 为准。**

### 3.1 P0（10 项，必须先修）

| ID | 问题 | 证据 | 影响 | 修复方向 | 需后端 |
| --- | --- | --- | --- | --- | --- |
| A-01 | 文档回收站是孤儿路由，UI 完全不可达 | `router/index.ts:74-78`；全 `src/` 无任何导航指向（grep 仅命中路由注册） | 回收站功能在 APP 上不存在 | 文档列表/详情加入口；并纳入深链白名单 | 否 |
| A-02 | 当前设备识别用错标识，用户可把自己踢下线 | `views/devices/DevicesView.vue:53,74-76,119,128` 比较 `tokenId === session.currentTokenId`，而 `session/controller.ts:134-136` 返回的是 **JWT access token** | "当前"标签永不显示；本机"移除"按钮可点 | 后端 `SysUserOnlineVo` 增 `deviceId` + `isCurrent`（`MonitorDtos.cs:24-55`）；前端改用 `deviceId`/`isCurrent`；后端拒绝撤销自身会话 | **是** |
| A-03 | 任务附件链接未补 API 基址，原生端失效 | `views/tasks/TaskDetailView.vue:180` 用 `safeHttpUrl(file.url)`；对照 `views/profile/ProfileView.vue:26-31` 用了 `resolveStorageUrl(url, VITE_API_BASE_URL)`；`utils/format.ts:24-32` 只放行 http/https | iOS（`capacitor://localhost`）链接全失效；Android 指向 `https://localhost` | 统一走 `resolveStorageUrl`；附件改为"下载/预览"动作而非裸 `target="_blank"` | 否 |
| A-04 | 文档预览依赖 Tailwind，APP 未引入 → 布局塌陷 | `main.ts:32-34` 仅引 `tokens.css`/`mobile.css`/`vant/lib/index.css`；`vite.config.ts` 无 tailwind 插件；`packages/documents/src/preview/DocumentPreviewContent.vue:158,168`、`renderers/{pdf,docx,excel,text,pptx}.vue` 大量 `h-full/flex/overflow-auto/text-gray-500` | PDF/DOCX/Excel 高度塌陷、文本预览无滚动无边框、遮罩不覆盖 | 为 app 提供不依赖 Tailwind 的预览样式（`@mud/documents` 增加 `preview-mobile.css` 或语义类），或给 app 引入受控的预览样式表 | 否 |
| A-05 | "发起流程"在 APP 上完全不可用 | `views/start/StartListView.vue:63,119` 依赖 `resolveRegisteredAppRoute`（`utils/route.ts:11-33`）；`router/index.ts` 无任何业务表单路由 | 页面退化为只读目录，按钮永不渲染 | 方案二选一：① 动态注册业务表单路由（按 `startable.formPath` 懒加载 + 通用表单渲染器）；② 先支持"跳 H5 表单页"兜底。需产品确认 | 视方案 |
| A-06 | 验证码接口一次失败即永久锁死登录 | `views/auth/LoginView.vue:61-65` catch 中 `captchaEnabled=true` + `uuid=''`；`:88-91` 要求 code+uuid 齐全 | 用户只能反复点"换一张"，无法登录 | 失败时保持 `captchaEnabled` 未知态并禁用提交 + 明确"点击刷新验证码"；或降级为不校验（需后端确认安全策略） | 视方案 |
| A-07 | 路由层零权限校验（越权访问） | `router/guards.ts:24-61` 只判 `public`/登录态；路由 `meta` 无 `permission`；`session/controller.ts:222-229` 的 `hasPermission` 全应用零调用 | 任意已登录用户可改 hash 直达 `/documents` `/ai` `/knowledge` `/start` `/tasks/done` | 路由 `meta.permission` + 守卫校验 + 无权限落 403；与后端菜单 `mobile` 标记对齐 | 否 |
| A-08 | 离线页承诺"办理意见将保留"，实际必然丢失 | `views/errors/OfflineView.vue:28`；`components/TaskActionPanel.vue:37` 的 `opinion` 是组件局部 `ref`，跳路由即卸载 | 误导用户 | 意见与幂等键提升到会话级 store（跨路由保留），或删除该承诺文案 | 否 |
| A-09 | 候选任务认领、加签/减签在 APP 不可用 | 后端 `FlowTaskController.cs:224`、`FlowEngineCommands.cs:211-214`；端上 `api/client.ts` 无 claim、`types/mobile.ts:6` 只有三种动作；`GetMobileTaskQueryHandler.cs:73-99` 候选池不产动作 | 候选/无人可审任务只能回 PC 办理 | 后端移动投影补 `claim`/`addSignature`/`reduceSignature` 动作与目标列表；端上补 API、动作面板与类型 | **是** |
| A-10 | 任务详情未读态恒为已读（字段错位） | 后端 `MobileTaskDtos.cs:73` `Unread`；前端 `services/mobile-projection.ts:65` 读 `record.ccUnread` | 抄送详情页未读点永不显示 | 端上兼容 `unread ?? ccUnread`；后端统一字段名并补 `hisTaskId` | **是**（建议） |

### 3.2 P1（30 项）

| ID | 问题 | 证据 | 修复方向 |
| --- | --- | --- | --- |
| B-01 | `pushSync` 未把在线状态传给 core，离线仍尝试建连 | `services/push-sync.ts:60-72`；`packages/core/src/runtime/push-sync.ts:51` 的 `isOnline?.() ?? true` | 传 `isOnline` |
| B-02 | 原生切前台三路重复触发重载 + 整表重置 | `main.ts:299-304` + `native/lifecycle.ts:35-37` + `main.ts:267-269`；`TaskListView.vue:88` 的 `load(true)` | 统一为单一 resume 信号（去重 + 节流）；列表改为"保留旧数据 + 局部刷新" |
| B-03 | SSE 到达时首页未读/待办数不刷新 | `HomeView.vue:93-96` 只听 `app:resume`/`network:change`；`services/push-sync.ts:68-69` SSE 只发 `messages:changed` | 首页监听 `messages:changed`；SSE 与原生推送事件口径统一 |
| B-04 | 首页部分失败静默降级为假数据（显示"未读 0"） | `HomeView.vue:70-87` | 单项失败显示"—"与重试入口，不展示 0 |
| B-05 | 原生网络插件初始化失败后永久失去网络感知 | `composables/network.ts:52-61` catch 只设 `online` 不装监听 | 失败降级到 `window online/offline` |
| B-06 | 回收站 `restore` 吞掉所有异常（失败无反馈）；`purge`/`clearAll` 无防重 | `DocumentRecycleView.vue:96-108,110,127` | 区分取消与失败；补 busy 标志 |
| B-07 | 文档详情不响应路由参数变化；收藏无防重；分享先创建后弹确认 | `DocumentDetailView.vue:50-65,93-108,115-127,141` | `watch(id)` + 请求序号；补 busy；先确认后创建 |
| B-08 | 列表下拉刷新双触发、首屏双请求、断网刷新清空列表 | `DocumentListView.vue:181-192,217-222`；`DocumentRecycleView.vue:165-176,196-201`；`TaskListView.vue:46-57` | 统一 `PullRefresh` 封装（单一 `@refresh`）+ `immediate-check=false`；离线时不清空 |
| B-09 | 任务字段权限按中文 label 匹配，极易失配 | `TaskDetailView.vue:92-98` `fieldPermissions[field.label]` | 改按字段 key/编码匹配（需后端下发 key） |
| B-10 | 抄送已读标记失败被静默吞掉 | `TaskDetailView.vue:77` `.catch(() => undefined)` | 失败提示 + 可重试 |
| B-11 | 消息已读每次点击多发一次 20 条列表请求；乐观更新可能与后端不一致 | `MessagesView.vue:96-109` | 改为本地递减未读数 + 失败回滚 |
| B-12 | `session-expired` → 登录页"上次会话已过期"提示永不可达 | `SessionExpiredView.vue:15` → `controller.ts:99` 置 `loginExpired=false` | 调整清理原因或改用 query 传提示 |
| B-13 | `DOMAIN_MISMATCH` 只跳 403 不清会话/不解绑推送；版本过低无升级入口 | `main.ts:170-181`；`packages/core/src/runtime/platform-error-handler.ts:45-47` | 域不匹配按会话失效处理；提供升级引导（商店/下载链接） |
| B-14 | 401 refresh 成功后整页 reload 且无重试上限；`refreshExpireIn` 持久化但从不使用 | `main.ts:185-198`；`controller.ts:149-152` | 改"重放失败请求"；加最大重试；接入预刷新 |
| B-15 | 登出可能被推送流程阻塞（一直转圈） | `main.ts:113-128`（await `waitForPushTokenReport`）+ `native/push.ts:127`（await `registrationTask`） | 加超时与"本地先清、后台再注销" |
| B-16 | 登录后跳转未过滤公开/错误路由 | `session/controller.ts:258` | 过滤 `publicNames` 与错误路由 |
| B-17 | `ErrorView` 重试可能死循环 | `ErrorView.vue:31` `router.back()` + `guards.ts:53` replace | 重试改为显式目标路由 |
| B-18 | 原生首页返回键无任何反馈 | `native/lifecycle.ts:39-43` | 二次返回退出 / 最小化 |
| B-19 | 设备列表无分页、无下拉刷新、无 resume 监听 | `api/client.ts:120-122`；`DevicesView.vue` 未引入事件总线 | 传分页参数 + 统一列表封装 |
| B-20 | 深链白名单排除文档与知识库；推送只认 `link`/`path` | `workspace/entries.ts:44,60,111-117`；`native/push.ts:71-72`；`deep-link.ts:32` 丢弃 query | 扩展白名单（含 `/documents/:id`）+ 兼容 `url`/`route` + 保留 query |
| B-21 | 内部术语/调试入口/版本号暴露给用户 | `ProfileView.vue:110-116`（"查看会话过期说明"）、`HomeView.vue:149-166`（会话命名空间/消息通道）、`TaskDetailView.vue:136`（版本）、`LoginView.vue:199`（clientId） | 移除调试入口；术语面板移到"关于"；版本号只显示在关于页 |
| B-22 | 知识库：权限错配、下载无防重、无加载/错误态、PageHeader 无返回 | `KnowledgeView.vue:39-48,67-73,95,97`；`AiKnowledgeController.cs:169-171` | 权限对齐（后端）+ 补三态与防重 + 传 `back` |
| B-23 | 转办目标为空时"确认转办"仍可点（死路） | `GetMobileTaskQueryHandler.cs:87-94,192-194`；`TaskActionPanel.vue:279-294` | 后端 targets 空则不下发 transfer；前端按钮禁用 |
| B-24 | `ccRead` 传参语义脆弱（列表 id vs 详情 id） | `client.ts:182-186`；`FlowEngineCommands.cs:373` | 后端 `MobileTaskDetailVo` 补 `hisTaskId`（并入 A-10） |
| B-25 | Tabbar 无未读角标、5 页无高亮、无 KeepAlive/过渡 | `MobileLayout.vue:13-28,51,53-63` | 角标 + 路由归并 + `KeepAlive`（按 name 缓存列表页） |
| B-26 | 无 `router.onError`、无 `app.config.errorHandler`、启动失败只弹 toast、全应用零错误上报 | `router/index.ts`、`main.ts:219-221,313-315`；`capacitor.config.ts:23` 关原生日志 | 补 chunk 失败重试、全局错误处理器与上报通道 |
| B-27 | 触摸目标 < 44px、禁用缩放、非语义可点击元素 | `AiChatView.vue:664-673,764-771,836-843,888-899`；`DocumentRecycleView.vue:186-191`（mini 24px）；`index.html:7`；`AiChatView.vue:475,488-493,570,609-614`；`DocumentListView.vue:194-201`；`MessagesView.vue:183` | 统一 `--mud-mobile-touch-target`；去掉 `user-scalable=no`；改 `<button>`/`<a>` |
| B-28 | 无 i18n（全部硬编码中文）；`namespace` 含版本号导致发版后 token/主题/设备 ID 被"隔离"而非清理 | `router/index.ts` meta.title、`runtime.ts:63`；`config.ts:46-50` | 接入 `@mud/foundation/i18n`；存储命名空间去版本（仅保留 base+env） |
| B-29 | 原生包默认明文传密码 | `.env.native:4` `VITE_API_ENCRYPT=false` | 明确安全策略：生产原生包开启加密或书面接受风险 |
| B-30 | AI 页：复制只能双击（移动端不可发现）、高度布局失效、无离线处理、无 resume | `AiChatView.vue:309-314,429,638,705-709`；未引入 `useNetwork` | 补可见"复制/重新生成"按钮；父容器改确定高度；接入网络与 resume |

### 3.3 P2（7 组）

| 组 | 内容 | 代表证据 |
| --- | --- | --- |
| C-01 工程与可观测 | 无 chunk 失败重试、无全局错误处理器、无埋点/上报、语言包加载失败即永不 mount（`runtime.ts:22-24`） | `main.ts:294,313-315` |
| C-02 测试覆盖 | 18 个测试文件覆盖 session/api/projection/push/deep-link/idempotency，但 **无** TaskList/TaskDetail/Home/Devices/Profile/MobileLayout/documents/knowledge/errors 的行为测试 | `src/__tests__/` |
| C-03 死代码/死字段 | `isForbiddenError`、`nativeRedirect`、`network.refresh()`、`isMappedComponent`、`Uploader` 导出、`DeviceDescriptor.pushToken`、`errorMessage` 第二参数、`message:received` 事件（emit 无监听） | `utils/errors.ts:55`、`native/lifecycle.ts:56`、`composables/network.ts:48`、`workspace/entries.ts:173`、`ui/index.ts:28`、`types/mobile.ts:166`、`types/events.ts:5` |
| C-04 文案与格式化 | `formatBytes(0)` 返回空串、`displayValue` 对对象直接 `JSON.stringify`、`formatDateTime` 无相对时间、消息渠道文案对原生用户也讲 H5 | `utils/format.ts:13,18,6`；`MessagesView.vue:140` |
| C-05 健壮性 | 事件总线无错误隔离（一个监听器抛错中断其余）；`isOfflineError` 把任意 `TypeError` 判为离线；`localStorage` 写入无 try/catch；设备 ID 非硬件 ID（清 WebView 后产生僵尸设备） | `utils/event-bus.ts:7-11`、`utils/errors.ts:41`、`packages/core/src/runtime/session.ts:36-43`、`session/controller.ts:190-196` |
| C-06 功能增强 | 任务搜索/筛选/排序、消息全部已读与搜索、跨端票据（扫码切 APP）、上传进度/取消/幂等键、升级引导、生物识别/空闲锁屏、错误码与 traceId 展示 | 各页 |
| C-07 冗余请求 | 品牌配置每次布局挂载都请求（无缓存）、首页未读用 3 次 `pageSize:1` 请求 | `MobileLayout.vue:31-35`、`api/client.ts:250-263` |

---

## 4. UI 现状诊断

### 4.1 视觉语言问题（"土"的具体来源）

1. **首页是典型旧式布局**：满幅渐变 hero（`HomeView.vue:184-196`）+ 负 margin 上浮卡片（`:213`）+ 4 列白底宫格（`:248-263`）+ Vant 默认 `CellGroup inset` 面板（`:151-165`）。层级靠"色块堆叠"而非留白与字号，主色占比过高。
2. **图标体系老旧**：全部使用 Vant 内置线性图标（`home-o`/`todo-list-o`/`user-circle-o`…），无统一线宽/尺寸规范；宫格图标直接用彩色（`HomeView.vue:46,52` 写死 `#ff976a`/`#07c160`，`workspace/entries.ts:43,52,59,67,74,82,90` 写死 7 个与令牌不一致的颜色，含 Vant 默认蓝 `#1989fa`）。
3. **圆角/阴影/间距无口径**：圆角 6/8/10/12/14/999px 并存；阴影只有两处手写（`LoginView.vue:253`、`HomeView.vue:216`）；间距 11~64px 散落；`--mud-mobile-page-gutter`（16px）与 `--mud-font-size-medium`（14px）**定义但零使用**。
4. **信息密度与术语**："应用信息"面板把"会话命名空间/消息通道"给用户看（`HomeView.vue:149-166`）；任务详情显示乐观锁版本号（`TaskDetailView.vue:136`）；登录页展示 `clientId`（`LoginView.vue:199`）。
5. **缺状态设计**：无骨架屏（只有 Vant `Loading`/空文案）、无未读分组、无相对时间、无按压反馈统一规范；错误态是"文字 + 按钮"（`components/ErrorState.vue`），与 Vant List 内置错误条重复且不可点（`TaskListView.vue:122,154-159`）。
6. **AI 页样式最重且最不可控**：`AiChatView.vue:634-979` 约 345 行样式，24 处 `var(--van-x, #hex)` fallback（值与项目令牌不一致，如 `#1989fa` vs `#1677ff`），输入区与 Tabbar 安全区叠加（`:884`）。

### 4.2 令牌与样式体系缺口

| 缺口 | 证据 | 后果 |
| --- | --- | --- |
| 只有一套浅色令牌 | `packages/styles/src/tokens.css:1-35` 无 `.dark` / `prefers-color-scheme` | 明暗切换无视觉变化 |
| 缺令牌：danger-soft、warning-bg、bg-container、info-text、on-primary、shadow、字号阶梯、间距阶梯 | `TaskDetailView.vue:281`、`DocumentRecycleView.vue:223`、`vant-preview.vue:93`、`MessagesView.vue:216`、`ProfileView.vue:146,168-170` 引用未定义变量或硬编码 | 页面各自造轮子，无法统一换肤 |
| `.mud-mobile-page*` 骨架类零使用 | `mobile.css:38-94`；全 app 无页面使用 | 给人"已有统一骨架"的错觉；374px 断点与 reduced-motion 实际不生效 |
| Vant 无暗色 class 桥接 | `mobile.css:4-28` 只映射 `:root` | Vant 组件暗色不跟随 |
| 硬编码颜色 40+ 处 | 见 §4.4 | 换肤/暗色必然遗漏 |

### 4.3 组件层缺口

- 无统一外壳（Header 固定/安全区/右侧操作）、无卡片/列表项/分组标题/骨架屏/徽标/底部动作栏/搜索栏/分段控件封装；`PageHeader.vue` 无右侧插槽、无 `fixed`、用 `window.history.length` 判返回（`:20`），并把 `task-detail` 硬编码进通用组件（`:27`）。
- `adapters/mobile-ui.ts` 与 `ui/index.ts` 两层纯 re-export，无任何适配逻辑；`Uploader` 导出未使用；Toast/Dialog 默认值各处自行传（`DocumentRecycleView.vue:113,130` 硬编码 `#ee0a24`）。

### 4.4 硬编码清单（必须令牌化的位置）

| 类别 | 位置（节选） |
| --- | --- |
| 颜色（hex/rgb） | `NetworkBanner.vue:24-25`、`ErrorState.vue:69`、`LoginView.vue:221,239,251,253,291`、`HomeView.vue:46,52,190,214,216,227,252`、`MessagesView.vue:216-217,229,231,241`、`DevicesView.vue:156-157,170,180`、`TaskListView.vue:179`、`TaskDetailView.vue:247,281,310,323,333,368,385`、`StartListView.vue:172`、`ProfileView.vue:131,146,168-170`、`DocumentRecycleView.vue:113,130,222-223`、`vant-preview.vue:51,93`、`main.ts:50,57`、`workspace/entries.ts:43,52,59,67,74,82,90` |
| Vant fallback 颜色 | `AiChatView.vue` 24 处（`#969799`/`#1989fa`/`#ee0a24`/`#c8c9cc` 等） |
| 尺寸/圆角/阴影 | `MobileLayout.vue:69,74,75`、`ErrorState.vue:42-72`、`NetworkBanner.vue:18-23`、`TaskActionPanel.vue:302-363`、`LoginView.vue:220-338`、`HomeView.vue:189-286`、`TaskListView.vue:175-229`、`TaskDetailView.vue:233-429`、`MessagesView.vue:212-313`、`DevicesView.vue:151-226`、`ProfileView.vue:130-183`、`StartListView.vue:154-199`、`AiChatView.vue:639-977`、`KnowledgeView.vue:110,155-178`、`OfflineView.vue:40`（负 margin） |

---

## 5. UI 整改方案（Mud Mobile 2.0）

### 5.1 设计方向

**一句话**：从"色块堆叠 + Vant 默认件"转向"中性底 + 卡片化内容 + 克制的品牌色 + 明确的层级节奏"，对标飞书/钉钉移动端的信息组织与 Linear 的克制感。

**六条原则**

1. **内容优先**：页面首屏只放用户要处理的事（待办、未读、文档），平台/调试信息一律下沉到"我的 → 关于"。
2. **主色克制**：主色只用于主按钮、选中态、关键数字与状态点；大面积背景用中性色，避免渐变 hero。
3. **层级靠排版不靠色块**：用字号/字重/间距建立层级，卡片用 1px 描边或极轻阴影，不用厚重投影。
4. **触控友好**：所有可点区域 ≥ 44×44pt；底部动作栏固定并适配安全区；危险操作二次确认。
5. **状态完整**：每个列表/详情都有 骨架 → 内容 → 空 → 错误 → 离线 五态，且错误可重试。
6. **暗色原生**：所有颜色走令牌，明暗两套值在同一处定义，切换零闪烁。

### 5.2 令牌体系（在 `packages/styles/src/tokens.css` 扩展 + 新增 `tokens-dark.css`）

> 约束：`tokens.test.ts:28-35` 要求颜色字面量只出现在 `tokens.css`（`#1677ff` 仅 1 次）、`theme.ts` 内无 hex；`tokens.test.ts:58-67` 要求 `mobile.css` 含 `html:root`、无 `var(--mud-x, #hex)` fallback。扩展时必须同步维护这两个测试。

**颜色（明 / 暗）**

| 分组 | 令牌 | 浅色 | 暗色 |
| --- | --- | --- | --- |
| 品牌 | `--mud-color-primary` / `-hover` / `-active` / `-soft` / `-gradient-end` / `-on-primary` | `#1677ff` / lighten8% / darken8% / `#edf5ff` / `#4c8dff` / `#fff` | 同色相，`-soft` 改 alpha 16%，`-on-primary` 按亮度取白/深 |
| 语义 | `--mud-color-success|warning|danger|info` + 各自 `-soft` / `-text` | 现状值 + 补 `danger-soft:#fff1f0`、`info:#3b82f6`、`info-text:#47648a` | `-soft` 用 alpha，`-text` 用亮色 |
| 中性 | `--mud-color-text` / `-text-secondary` / `-text-tertiary` / `-text-disabled` / `-background` / `-background-elevated` / `-surface` / `-surface-sunken` / `-border` / `-border-strong` / `-active` / `-overlay` / `-mask` | `#1f2937` / `#4b5563` / `#8b95a5` / `#c0c4cc` / `#f5f7fa` / `#fff` / `#fff` / `#f7f8fa` / `#e5e7eb` / `#d0d5dd` / `#f2f4f7` / `rgb(0 0 0 /45%)` / `rgb(0 0 0 /60%)` | `#f3f4f6` / `#cbd5e1` / `#94a3b8` / `#64748b` / `#0b0f17` / `#111827` / `#111827` / `#0f141c` / `#1f2937` / `#334155` / `#1e2531` / `rgb(0 0 0 /60%)` / `rgb(0 0 0 /75%)` |
| 扩展色板 | `--mud-color-purple` / `-cyan` / `-orange` / `-pink` / `-teal`（宫格图标用） | 补齐 | 暗色提亮 |

**排版 / 间距 / 圆角 / 阴影 / 动效 / 层级**

```
--mud-font-size-xs:12px  --mud-font-size-sm:13px  --mud-font-size-md:14px
--mud-font-size-lg:16px  --mud-font-size-xl:18px  --mud-font-size-2xl:22px  --mud-font-size-3xl:28px
--mud-line-height-tight:1.35  --mud-line-height-base:1.5  --mud-line-height-relaxed:1.7
--mud-font-weight-regular:400  --mud-font-weight-medium:500  --mud-font-weight-semibold:600

--mud-space-1:4px  -2:8px  -3:12px  -4:16px  -5:20px  -6:24px  -7:32px  -8:40px
--mud-radius-sm:6px  --mud-radius-md:10px  --mud-radius-lg:14px  --mud-radius-xl:20px  --mud-radius-full:999px
--mud-shadow-sm / -md / -lg（暗色改为 1px 描边 + 更深投影）
--mud-duration-fast:120ms  -base:200ms  -slow:300ms  --mud-ease-standard:cubic-bezier(.2,0,0,1)
--mud-z-header:100  --mud-z-tabbar:200  --mud-z-sheet:300  --mud-z-popup:400  --mud-z-toast:500
```

**Vant 桥接扩展**（`mobile.css`）：在现有 `html:root` 块基础上补 `--van-background-2/3`、`--van-card-background`、暗色块（`html:root.dark` 与 `html:root.van-theme-dark` 同时命中）、`color-scheme` 声明；保留"无颜色 fallback"约束。

### 5.3 组件层（新增/改造）

| 组件 | 职责 | 要点 |
| --- | --- | --- |
| `AppShell`（改造 `MobileLayout`） | 固定 Header + 内容区 + Tabbar + 安全区 | 内容区用确定高度（`height:100dvh` + flex），彻底修复内部滚动失效；`KeepAlive` 缓存列表页；Tabbar 角标与路由归并 |
| `PageHeader`（改造） | 统一导航栏 | `fixed` + 占位高度、`back` 显式传入、右侧操作插槽、标题截断、主题色跟随 |
| `MudCard` / `MudListItem` / `MudSectionTitle` | 内容容器与列表项 | 统一圆角/描边/按压态；列表项保证 44pt 热区、语义化为 `<button>`/`<a>` |
| `MudSkeleton` | 骨架屏 | 列表/详情两套，替代裸 `Loading` |
| `MudBadge` / `MudStatusDot` | 未读与状态 | Tabbar 角标、列表未读点（语义化 `aria-label`） |
| `MudActionBar` | 底部固定动作栏 | 主/次/危险三级按钮 + 安全区 + 键盘避让；替换 `TaskActionPanel` 的 sticky hack |
| `MudSegmented` | 分段控件 | 任务/消息分类切换（替换 Vant Tabs 的视觉） |
| `MudSearchBar` | 搜索 | 任务/发起/文档/消息共用 |
| `MudSheet` | 底部抽屉 | 转办、分享、筛选、预览容器；统一 `close-on-click-overlay`、取消按钮、焦点管理 |
| `MudEmptyState` / `MudErrorState` | 空/错误态 | 统一插画 + 文案 + 重试；替换 `ErrorState` 并消除与 Vant List 错误条重复 |
| `MudPullRefresh` | 下拉刷新封装 | 单一 `@refresh`、离线不清空、失败保留旧数据 |
| `NetworkBanner`（改造） | 离线横幅 | 固定在 Header 下方、参与安全区、令牌化颜色、加"重试" |
| `ui/index.ts` + `adapters/mobile-ui.ts` | Vant 出口 | 合并为一层（删除重复 re-export 与未用导出），统一 Toast/Dialog 默认值（时长、确认色走令牌） |

### 5.4 页面级改版清单

| 页面 | 现状 | 目标 | 关键改动 |
| --- | --- | --- | --- |
| 登录 | 渐变背景 + 卡片表单 + 禁用 Checkbox + 展示 clientId | 简洁品牌区 + 卡片表单 + 大号主按钮 | 去渐变与装饰性 Checkbox；错误内联；验证码失败可恢复；底部仅版本号；`aria-label` 补齐 |
| 首页 | 渐变 hero + 上浮卡片 + 宫格 + 术语面板 | 个人信息栏 + 数据卡 + 宫格 + 最近处理 | 头像/姓名/部门 + 搜索入口；待办/未读/本周完成三格；宫格图标统一 44px 圆角容器 + 令牌色；新增"最近处理"列表；术语面板移到关于；下拉刷新 |
| 任务列表 | Tabs + 卡片列表 | 分段控件 + 搜索筛选 + 卡片列表 + 骨架屏 | 未读点、发起人/时间/状态标签、相对时间；筛选（类型/时间/关键字）；保留滚动位置 |
| 任务详情 | 多段块 + sticky 面板 | 分组卡片 + 底部动作栏 | 基本信息/表单/附件/时间轴分组；时间轴节点色与耗时；动作栏主次分明；危险操作确认；附件改为下载/预览动作 |
| 消息 | Tabs + 列表 | 分类分段 + 未读分组 + 一键已读 | 相对时间、类型图标、批量已读、搜索；未读数口径与首页统一 |
| 我的 | 渐变头像卡 + Cell | 头像卡 + 分组 Cell + 外观入口 | 设备/外观/关于/退出；退出按钮独立危险样式；移除调试入口 |
| 发起 | 纯列表 | 搜索 + 常用置顶 + 分组卡片 | 补业务表单可用性（A-05）；按钮防重 |
| 文档 | 列表 + 详情 | 列表卡片 + 分类筛选 + 上传进度 | 回收站入口；上传进度/取消/幂等；预览样式修复（A-04） |
| AI 对话 | 345 行自建样式 | 统一气泡/输入区/引用卡 | 可见复制/重新生成；引用卡片；输入区固定 + 键盘避让；空态建议问题 |
| 知识库 | 列表 + 弹层 | 列表卡片 + 详情抽屉 | 补加载/错误/重试三态；下载权限对齐后才显示按钮 |
| 设备 | 提示条 + Cell 列表 | 当前设备卡 + 其他设备列表 | 正确识别当前设备（A-02）；本机不可移除；分页与刷新 |
| 错误页 | 居中文字 + 按钮 | 插画 + 文案 + 明确动作 | 重试目标明确（不再 `router.back()`）；可复制错误码/traceId |

### 5.5 图标与插画

- 保持 Vant 图标作为过渡（零新增依赖），但统一尺寸（20/24/28）与容器（44px 圆角方块 + `-soft` 底色），颜色一律走令牌；后续如需更强识别度，再评估按需引入离线图标集（需进 `pnpm-workspace.yaml` catalog）。
- 空态/错误态用轻量 SVG 插画（内联，随主题变色），避免位图。

### 5.6 动效与反馈

- 页面切换：列表→详情用共享元素感的滑动过渡（200ms），Tab 切换无动画或淡入（120ms）。
- 按压态统一 `transform: scale(.98)` + `--mud-color-active` 底色；禁止默认蓝色 tap 高亮。
- Toast 统一居中偏上、时长按语义（成功 1.5s / 失败 3s）；`prefers-reduced-motion` 全局生效（当前只作用于 `.mud-mobile-page`，需提升为全局规则）。

### 5.7 可访问性规范

- 对比度：正文 ≥ 4.5:1，大字/图标 ≥ 3:1；暗色下 `text-tertiary` 不得低于 3:1。
- 触摸目标 ≥ 44×44pt；`index.html:7` 去掉 `maximum-scale=1.0, user-scalable=no`（保留 `viewport-fit=cover`）。
- 所有可点元素用 `<button>`/`<a>`，图标按钮必须有 `aria-label`；弹层有 `role="dialog"` + 焦点管理 + Esc/返回键关闭。
- 表单错误用 `aria-live="polite"`；未读/状态变化用 `role="status"`。

---

## 6. 明暗切换与皮肤颜色方案

### 6.1 PC 现状与可复用点

| 层 | PC 实现 | 移动端可复用性 |
| --- | --- | --- |
| 状态 + 持久化 + 跟随系统 | `PreferenceManager`（`packages/core/src/preferences/preferences.ts:32`），`initPreferences({namespace, overrides})`（:116），写入 debounce 150ms（:51），`matchMedia` 监听（:451-465） | ✅ **直接复用**（`@mud/core/preferences` 是 app 允许依赖的包） |
| 明暗判定与 class | `update-css-variables.ts:10-33`（只 `root.classList.toggle('dark', dark)`） | ⚠️ 需扩展：同时切 `van-theme-dark` |
| 颜色落地 | antdv `ConfigProvider(cssVar:'ant')` + algorithm（`packages/ui/src/ui/theme/theme.ts:26-48`） | ❌ 不可用（app 禁依赖 `@mud/ui`/`antdv-next`），改由 `--mud-*` 令牌 + Vant 桥接承担 |
| 皮肤色 | 仅自由取色器（`packages/shell/.../theme-color.vue:35-41`），**无预置色板、无派生算法**；`theme.builtin.*` 只存在于 i18n JSON（死代码） | ⚠️ 需自建预置色板 + 派生算法 |
| 颜色工具 | `@mud/foundation` re-export `TinyColor`、`isLightColor`、`convertToHsl`（`packages/foundation/src/core/color/index.ts:1-8`） | ✅ 复用 |
| 运行时品牌色 | `brandTokens`（`packages/styles/src/theme.ts:28`，从 `tokens.css?inline` 解析） | ✅ 复用（app 已在 `main.ts:29`、`runtime.ts:11` 使用） |

**门禁约束**：`packages/core/src/preferences/__tests__/theme-defaults.test.ts:7-13,173-184` 禁止应用覆盖 `colorPrimary/colorSuccess/colorWarning/colorError/borderRadius`（当前只校验 admin/home，app 需自觉遵守）；`check-boundaries.mjs:405-410` 禁止 app 依赖 PC UI 包；`:162-177` 禁止 app 使用 Tailwind 原子类。

### 6.2 落地架构（五层）

```
① 状态层  PreferenceManager（@mud/core/preferences）
          theme.mode = light | dark | auto ；theme.colorPrimary = 皮肤色
          ↓ watch
② 应用层  app/src/composables/use-theme.ts（新增）
          toggle html.dark + html.van-theme-dark
          setProperty(--mud-color-primary / -hover / -active / -soft / -gradient-end / -on-primary)
          setProperty(--mud-color-success|warning|danger ...)
          更新 <meta name="theme-color">、color-scheme
          ↓
③ 令牌层  packages/styles/src/tokens.css（浅色）+ tokens-dark.css（新增，暗色覆盖）
          ↓
④ 桥接层  packages/styles/src/mobile.css（--van-* → --mud-*，含暗色块）
          ↓
⑤ 原生层  Capacitor：状态栏/启动背景/prefers-color-scheme/resume 重算
```

**关键实现要点**

1. **初始化时序**：在 `createApp` 之前完成 `await initPreferences({ namespace })` + 首次 `applyTheme()`，避免首屏闪烁（对齐 `frontend/admin/src/main.ts:16-19`）。
2. **命名空间必须去版本**：`config.ts:46-50` 的 `createAppNamespace(base, clientVersion, environment)` 含版本号，若直接复用会导致**每次发版主题被重置**。主题偏好应使用稳定命名空间（如 `${base}-${environment}`）。
3. **存储驱动**：`PreferenceManager` 不传 driver 时在浏览器自动用 `LocalStorageDriver`（`storage-manager.ts:121-134`），键为 `${namespace}-preferences`（:141-143）；app 自身的 `createBrowserStorage` 用 `${namespace}:` 前缀（`runtime.ts:75-83`），二者接口形态不同（`IStorageDriver` 是异步 + JSON + `clear()`）。**建议不传 driver**，保持与 PC 一致，仅需保证登出/清会话时不清 preferences。
4. **暗色必须双 class**：Vant 4 暗色靠 `.van-theme-dark`（`vant/lib/config-provider/ConfigProvider.js:71-84`），但把 `ConfigProvider` 挂在会卸载的组件上会在 `onBeforeUnmount` 移除主题（:87）。**建议不依赖 ConfigProvider**，由 `use-theme` 直接同时切 `dark` 与 `van-theme-dark`，暗色 CSS 选择器写成 `html:root.dark, html:root.van-theme-dark`。
5. **皮肤色派生（自建，用 `TinyColor`）**：
   ```
   --mud-color-primary            = colorPrimary
   --mud-color-primary-hover      = lighten(8%)
   --mud-color-primary-active     = darken(8%)
   --mud-color-primary-soft       = setAlpha(0.12)  // 暗色 0.16~0.20
   --mud-color-primary-gradient-end = lighten(12%)
   --mud-color-on-primary         = isLightColor(primary) ? '#1f2937' : '#fff'
   ```
   行内变量优先级高于 `mobile.css` 的 `html:root`（仅覆盖品牌相关变量，不覆盖中性色），避免用 Vant `themeVars` + `themeVarsScope="global"`（它写 `<html>` 行内 style 并带 diff/removeProperty 逻辑，易与令牌桥接冲突）。
6. **预置皮肤色（8 色）**：默认蓝 `#1677ff`、靛蓝 `#4f46e5`、紫 `#7c3aed`、青 `#0d9488`、绿 `#16a34a`、橙 `#f97316`、玫红 `#e11d48`、石墨 `#334155`。**注意**：`tokens.test.ts:29` 只断言 `tokens.css` 内 `#1677ff` 出现 1 次、`theme.ts` 无 hex，因此色板常量放 app 侧 TS 不违反门禁；默认色仍应从 `brandTokens.primary` 读取，避免两处真相。
7. **自定义取色**：app 无 antdv `ColorPicker`，先用"色板 + 原生 `<input type="color">`"，值归一化为 6 位 hex（与 PC `theme-color.vue:15-21` 一致）。
8. **跟随系统与原生**：`auto` 模式读 `matchMedia('(prefers-color-scheme: dark)')`；`PreferenceManager` 的监听无 `removeEventListener`（`preferences.ts:431-466`），app 需避免重复创建 manager；**原生从后台恢复时 matchMedia change 可能不触发**，需在 `resumeRealtime` / `appStateChange` 回调里重算一次主题；`capacitor.config.ts:19` 的 `backgroundColor` 是原生常量，暗色下会闪白，建议改中性值或按 mode 注入；如需真正控制状态栏，评估新增 `@capacitor/status-bar`（需进 catalog）。
9. **持久化与 pinia**：`pinia-plugin-persistedstate` 已在 `app/package.json:38` 声明但未启用（`main.ts:66` 裸 `createPinia()`）——**不要为主题启用它**，主题持久化由 `PreferenceManager` 负责。
10. **不引入**：`@mud/ui`、`@mud/shell`、`antdv-next`、Tailwind 原子类、`startViewTransition` 圆形扩散动画（app 端无必要）。

### 6.3 设置页 UI（新增"外观"）

- 入口：`ProfileView` → 新增"外观"Cell（图标 `eye-o`/`palette`，值显示当前模式与色名）。
- 页面/抽屉：`AppearanceSheet`（`MudSheet`）三段：
  1. **模式**：浅色 / 深色 / 跟随系统（分段控件，实时预览）。
  2. **主题色**：8 色圆点网格（选中打勾 + 描边），下方"自定义"取色。
  3. **预览**：一张迷你卡片（主按钮 + 标签 + 列表项）即时反映当前主题。
- 全部使用语义类 + `--mud-*` 令牌，**禁止 Tailwind 原子类**。

### 6.4 暗色令牌补充清单（`tokens-dark.css`）

必须覆盖：`text` / `text-secondary` / `text-tertiary` / `text-disabled` / `background` / `background-elevated` / `surface` / `surface-sunken` / `border` / `border-strong` / `active` / `overlay` / `mask` / `primary-soft` / `warning-soft` / `warning-text` / `danger-soft` / `info-text` / `shadow-*`；并在 `packages/styles/package.json#exports` 增加出口（`check-boundaries.mjs:391-397` 会校验出口存在）。

---

## 7. 分阶段实施计划

### P0（2~3 人日）：可用性修复 + 主题底座

| # | 任务 | 主要文件 | 依赖 | 验收 |
| --- | --- | --- | --- | --- |
| P0-1 | 令牌扩展 + 暗色令牌 + Vant 暗色桥接 | `packages/styles/src/tokens.css`、`tokens-dark.css`（新）、`mobile.css`、`package.json#exports`、`tokens.test.ts` | — | `pnpm --dir packages/styles test`（tokens 断言通过）；暗色下 Vant 组件跟随 |
| P0-2 | app 主题组合根 + `use-theme` + 皮肤派生 | `app/src/core/preferences/index.ts`（新）、`app/src/composables/use-theme.ts`（新）、`main.ts`、`providers.ts` | P0-1 | 切换模式/皮肤即时生效；刷新后保持；`auto` 跟随系统 |
| P0-3 | "我的 → 外观"设置入口 | `app/src/views/profile/ProfileView.vue`、`app/src/views/profile/AppearanceSheet.vue`（新） | P0-2 | 三模式 + 8 色 + 自定义取色可用 |
| P0-4 | 缺陷修复 A-01~A-08、A-10（端上可自解部分） | `router/index.ts`、`guards.ts`、`DevicesView.vue`、`TaskDetailView.vue`、`StartListView.vue`、`LoginView.vue`、`OfflineView.vue`、`TaskActionPanel.vue`、documents 三页 | A-02/A-10 需后端字段 | 逐条对照 §3.1 验收 |
| P0-5 | 后端配合项 | `MonitorDtos.cs`（deviceId/isCurrent）、`MobileTaskDtos.cs`（hisTaskId/unread）、`GetMobileTaskQueryHandler.cs`（claim/加减签/targets 空不下发）、知识库权限、`RemoveSelfOnlineCommand` | 后端 | 后端门禁（Arch/Contract/Unit/Modules）全绿 |
| P0-6 | 文档预览样式修复（A-04） | `packages/documents/src/preview/*` 或新增 `preview-mobile.css` | — | APP 内 PDF/DOCX/Excel/文本预览布局正常 |

### P1（4~6 人日）：设计体系 + 核心页面改版

| # | 任务 | 主要文件 | 验收 |
| --- | --- | --- | --- |
| P1-1 | 组件层（AppShell/PageHeader/Card/ListItem/Skeleton/Badge/ActionBar/Segmented/SearchBar/Sheet/Empty/Error/PullRefresh/NetworkBanner） | `app/src/components/*`、`app/src/layouts/MobileLayout.vue`、`app/src/ui/index.ts` | 组件单测 + 44pt 热区 + 安全区 |
| P1-2 | 硬编码清零（§4.4 全部位置改令牌） | 全部 view/component | `grep` 硬编码颜色/圆角为 0；`pnpm check:boundaries` 通过 |
| P1-3 | 页面改版：登录 / 首页 / 任务列表 / 任务详情 / 消息 / 我的 | 对应 view | 逐页对照 §5.4；五态齐全 |
| P1-4 | 状态与交互修复（B-01~B-30 中端上可自解项） | 各 view/composable/service | 逐条对照 §3.2 |
| P1-5 | 可访问性整改（缩放、语义化、对比度、焦点） | `index.html`、各 view | 触控目标与对比度清单清零 |
| P1-6 | 骨架屏与动效统一 | 组件层 + 各 view | 弱网首屏无空白闪烁 |

### P2（按需）：功能补齐与工程化

| # | 任务 | 说明 |
| --- | --- | --- |
| P2-1 | 任务搜索/筛选、消息全部已读与搜索、发起页常用置顶 | 端上 + 后端查询参数 |
| P2-2 | 跨端票据（PC 扫码 → APP）与深链扩展（文档/知识库 + query） | `packages/core/src/runtime/auth-entry.ts` 已有封装 |
| P2-3 | 认领/加减签完整交互（依赖 P0-5 后端投影） | 动作面板 + 目标选择 |
| P2-4 | i18n 接入、存储命名空间去版本、上传进度/幂等、升级引导、生物识别 | 工程化与安全 |
| P2-5 | 错误上报与埋点、`router.onError`、全局 `errorHandler`、测试补齐（C-02） | 可观测与质量 |
| P2-6 | 死代码清理（C-03） | 与 P1/P2 改动同批删除 |

---

## 8. 验收口径

**前端门禁（`frontend/` 根执行）**

```powershell
pnpm lint            # 边界/重复/API 漂移 + prettier + eslint + stylelint
pnpm typecheck
pnpm test:unit
pnpm check:boundaries
pnpm build:app:h5    # 产物检查（check-artifacts.mjs:47-49）
```

**后端门禁（`backend/` 执行，P0-5 涉及）**

```powershell
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
```

**真机 / H5 实测清单（不可只看单测）**

1. 明暗：浅色 / 深色 / 跟随系统三态；切换无闪烁；刷新后保持；原生切系统主题后回到前台能同步；状态栏与启动背景不冲突。
2. 皮肤：8 个预置色 + 自定义取色；主按钮/选中态/标签/图表色一致；暗色下 `-soft` 与 `on-primary` 对比度达标。
3. 功能：登录（含验证码失败恢复）、工作台数字与 SSE 推送同步、任务三类列表与办理（含离线/弱网/重复提交）、抄送已读、消息已读与角标、文档列表/预览/下载/回收站、发起流程、设备识别与移除、AI 对话与知识库。
4. 兼容：H5（Chrome/Safari）、Android 原生、iOS 原生（附件与预览、状态栏、返回键）。
5. 可访问性：文字放大到 200% 不塌陷；键盘/读屏可完成主流程；触控目标 ≥ 44pt。

---

## 9. 待产品确认事项（实施后状态）

| # | 事项 | 结论 | 说明 |
| --- | --- | --- | --- |
| 1 | 发起流程在 APP 的形态（A-05） | **已定** | 端内动态注册在线表单路由（`start-form`）；业务表单端内显式提示「请在电脑端发起」，不再跳空白页 |
| 2 | 验证码失败策略（A-06） | **已定** | 失败保持「未知」态并禁用提交，要求点「刷新验证码」；不降级为免验证码登录 |
| 3 | 原生包密码加密（B-29） | **未决** | `.env.native` / `.env.production` 仍 `VITE_API_ENCRYPT=false`，仅补安全注释；需产品/安全书面接受风险或改为开启 |
| 4 | 皮肤色是否与 PC 端共享偏好 | **未决** | 当前各端独立持久化（命名空间 base+env）；跨端同步需后端用户偏好接口 |
| 5 | 是否引入 `@capacitor/status-bar`、是否换图标集 | **未决** | 本期未新增依赖（避免动 catalog 与原生工程） |
| 6 | P2 范围（跨端票据 / 生物识别 / 升级引导） | **未纳入本期** | 详见 §10.3 未闭环清单 |

---

## 附录 A：关键证据索引

| 主题 | 文件 |
| --- | --- |
| 路由与守卫 | `frontend/app/src/router/index.ts`、`router/guards.ts` |
| 外壳与导航 | `frontend/app/src/layouts/MobileLayout.vue`、`components/PageHeader.vue` |
| 会话与鉴权 | `frontend/app/src/session/controller.ts`、`api/client.ts`、`runtime.ts`、`main.ts` |
| 任务链路 | `frontend/app/src/services/mobile-projection.ts`、`views/tasks/*`、`components/TaskActionPanel.vue`；后端 `modules/MudAdmin.Modules.Workflow/Controllers/FlowTaskController.cs`、`Dtos/MobileTaskDtos.cs`、`ReadModels/GetMobileTaskQueryHandler.cs` |
| 消息/推送/设备 | `views/messages/MessagesView.vue`、`services/push-sync.ts`、`native/push.ts`、`views/devices/DevicesView.vue`；后端 `Controllers/System/SysMessageController.cs`、`Controllers/Push/SseController.cs`、`Controllers/Monitor/SysUserOnlineController.cs` |
| 文档 | `views/documents/*`；`packages/documents/src/preview/*`；后端 `modules/MudAdmin.Modules.DocumentLibrary/Controllers/DocumentController.cs` |
| AI | `views/ai/*`；`packages/core/src/ai/*`；后端 `Controllers/Ai/*`、`modules/MudAdmin.Modules.AiKnowledge/Controllers/*` |
| 样式与令牌 | `packages/styles/src/tokens.css`、`mobile.css`、`theme.ts`、`tokens.test.ts` |
| 主题状态 | `packages/core/src/preferences/{preferences,config,types,update-css-variables,use-preferences}.ts` |
| 边界门禁 | `frontend/scripts/check-boundaries.mjs`、`frontend/scripts/check-artifacts.mjs` |

---

## 10. 实施结果与未闭环清单（v1.1，2026-12-05）

### 10.1 范围与结论

- 实施范围：**全量 P0~P2**（§7 全部阶段），A-05 采用「端内动态注册表单路由」。
- 结论：§3 台账 47 项中 **33 项完全闭环**；其余 14 项为「部分闭环 + 明确未闭环原因」，原因集中在三类：**缺原生工程/插件**（附件打开、硬件设备 ID、生物识别）、**缺后端能力**（错误上报通道、发起幂等回执表）、**待产品决策**（原生加密、i18n、跨端票据、升级地址）。
- 门禁结果见 §10.5；真机/H5 实测清单（§8）**本轮未在真机执行**，仍需人工验收。

### 10.2 逐条状态

| ID | 状态 | 关键证据（实施后） | 备注 |
| --- | --- | --- | --- |
| A-01 | 已修复 | `views/documents/DocumentListView.vue` 头部入口 → `documents-recycle`；`utils/route.ts` 深链白名单含 `/documents/recycle` | — |
| A-02 | 已修复 | 前端 `views/devices/DevicesView.vue` 用 `isCurrent`/`deviceId` 判定并在撤销前拦截本机；后端 `MonitorDtos.cs` 增 `DeviceId`/`IsCurrent`、`SysOnlineQueries.cs` 的 `OnlineDeviceSignature`、`OnlineUserQueryHandlers.cs` 按设备聚合、`SysOnlineCommands.cs` 拒绝撤销自身会话 | 前后端均闭环；`tests/MudAdmin.UnitTests/SysClientMonitorTests.cs` 补 3 用例 |
| A-03 | **部分** | `views/tasks/TaskDetailView.vue:49-54` 已改 `safeHttpUrl(resolveStorageUrl(url, apiBaseUrl))` | 附件仍是裸 `<a target="_blank">`（:190-197）→ §10.3-1 |
| A-04 | 已修复 | `views/documents/components/preview-compat.css` 覆盖 `@mud/documents` 预览全部原子类；`vant-preview.vue` 在 `.mud-doc-preview` 作用域内引入 | — |
| A-05 | 已落地 | `views/start/StartListView.vue` 在线表单跳 `start-form`、业务表单给可解释提示；`views/start/StartFormView.vue` 端内渲染在线表单（幂等键 + 期望修订） | 方案与 §3.1 两选项均不同，见 §10.4 |
| A-06 | 已修复 | `views/auth/LoginView.vue` `CaptchaState` 四态；失败不再伪造 `captchaEnabled`；未就绪拒绝提交；失败后重载验证码 | — |
| A-07 | 已修复 | `router/index.ts` 各路由 `meta.permission`；`router/guards.ts` 无权限落 `forbidden`；`session/controller.ts` 的 `hasPermission` 已被守卫调用 | — |
| A-08 | 已修复 | `views/errors/OfflineView.vue` 删除「办理意见将保留」承诺；`components/TaskActionPanel.vue` 意见草稿按 `task-draft:${task.id}` 落 storage、幂等键跨路由保留 | — |
| A-09 | 已修复 | 前端 `api/client.ts` `claimMobileTask`/`signatureMobileTask` + `components/TaskActionPanel.vue` 六动作；后端 `GetMobileTaskQueryHandler.cs` 下发 claim/加签/减签与目标、`InstallSeedData.cs` 补 app 客户端路径白名单 | 前后端均闭环 |
| A-10 | 已修复 | 后端 `MobileTaskDtos.cs` `CcUnread`（规范）+ `Unread`（同值别名）双下发；前端 `services/mobile-projection.ts` 兼容两字段 | 前后端均闭环 |
| B-01 | 已修复 | `services/push-sync.ts` 透传 `isOnline`；`main.ts` 注入 `() => network.online`；`packages/core/src/runtime/push-sync.ts` 离线不建连 | — |
| B-02 | 已修复 | `native/lifecycle.ts` 删除未节流的 `appStateChange` → `app:resume` 监听；`main.ts` `resumeRealtime()`（`RESUME_THROTTLE=1500`）成为 H5 `visibilitychange` 与原生 `appStateChange` 的唯一入口，同时发 `messages:changed` 与 `app:resume` | 修掉「H5 侧 12 处 `app:resume` 监听永不触发」与原生双路重复 |
| B-03 | 已修复 | `services/push-sync.ts` SSE 发 `message:received` + `messages:changed`；`views/dashboard/HomeView.vue` 两事件都监听并 150ms 合并 | — |
| B-04 | 已修复 | `HomeView.vue` 单项失败显示「—」而非 0，每项独立「重试」，`StatState` 区分 `null/loading/error` | — |
| B-05 | 已修复 | `composables/network.ts` 原生插件失败后降级到 `window online/offline` | — |
| B-06 | 已修复 | `views/documents/DocumentRecycleView.vue` 区分取消/失败，`restore`/`purge`/`clearAll` 均加防重，失败 `showToast` | — |
| B-07 | 已修复 | `views/documents/DocumentDetailView.vue` `watch(id, load, { immediate: true })`、`favoriteBusy` 防重、分享先确认后创建 | — |
| B-08 | 已修复 | `components/MudPullRefresh.vue` 单一 `@refresh`；四个列表 `immediate-check=false`；离线早退不清空 `items` | 本轮追加：List 错误条透出真实原因（不再只显示「加载失败，点击重试」） |
| B-09 | 已修复 | 端上删除按中文 label 的过滤；服务端 `MobileTaskProjection.cs` 按字段路径剔除 hidden（含声明式联动隐藏） | 方案与 §3.2 不同，见 §10.4 |
| B-10 | 已修复 | `TaskDetailView.vue` 抄送已读失败 `showToast(errorMessage(reason))` | — |
| B-11 | 已修复 | `views/messages/MessagesView.vue` 本地递减 + 失败回滚，`selfEmit` 守卫避免自发 `messages:changed` 触发整页重拉 | — |
| B-12 | 已修复 | `SessionExpiredView.vue` 改用 `query: { notice: 'expired', redirect }`；`LoginView.vue` 读取并映射文案 | — |
| B-13 | **部分** | `main.ts` `DOMAIN_MISMATCH` 先解绑推送 + `expireSession()` 再落 403；`upgrade` 走 `signOut('upgrade')`；`LoginView.vue` 升级块 | `VITE_APP_UPGRADE_URL` 全仓未配置，实际只有文字引导 → §10.3-2 |
| B-14 | **部分** | `main.ts` `REFRESH_RETRY_LIMIT` + sessionStorage 计数；`session/controller.ts` `refresh_expire_in` 改为绝对截止时间 | 仍 `window.location.reload()`，无失败请求重放、无预刷新 → §10.3-3 |
| B-15 | 已修复 | `session/controller.ts` `LOGOUT_CLEANUP_TIMEOUT=3000` + `raceWithTimeout`，推送解绑超时后继续 | — |
| B-16 | 已修复 | 登录后 `resolveAppRedirect` 过滤公开/错误路径与未注册路由 | — |
| B-17 | 已修复 | `views/errors/ErrorView.vue` `retryTarget` 显式目标，目标等于当前路径时回首页 | — |
| B-18 | 已修复 | `native/lifecycle.ts` 首页 2 秒内二次返回才 `App.exitApp()` | — |
| B-19 | **不适用** | `views/devices/DevicesView.vue` 已有 resume 监听、下拉刷新、骨架/错误态 | 后端 `GetSysOnlineSelfQuery` 无分页入参、全量返回，不传分页参数**不会截断数据**，无需改动 |
| B-20 | 已修复 | `utils/route.ts` 白名单扩展（文档/回收站/详情、知识库、任务）并保留 query；`native/push.ts` `readLink` 兼容 `link/path/url/route` | — |
| B-21 | 已修复 | `views/profile/ProfileView.vue` 诊断信息改为「关于」弹层（`MudSheet`）；`views/auth/LoginView.vue` 移除版本号；首页/任务详情术语已清 | 落点与 §3.2「移到关于页」略有差异，见 §10.4 |
| B-22 | 已修复 | `views/ai/KnowledgeView.vue` 整页门槛改为 `ai:knowledge:apply`（与路由守卫、后端 `AiKnowledgeCatalogController` 一致），`ai:knowledge:read` 只控原文下载；后端业务端菜单成对下发 `apply` + `read` | 前后端均闭环 |
| B-23 | 已修复 | 后端 `transferTargets` 为空则不下发 `transfer`（加减签同规则）；前端只渲染服务端 `actions`，无目标时提示且不提交 | 前后端均闭环 |
| B-24 | 已修复 | 后端 `MobileTaskDtos.cs` 增 `HisTaskId` 并优先取未读抄送行；前端 `markTaskRead(value.hisTaskId \|\| requestedTaskId)` | 前后端均闭环 |
| B-25 | 已修复 | `layouts/MobileLayout.vue` 删除失效的 `v-model:active` 绑定（Vant Tabbar 无 `active` prop），改用 `route` 模式由 `$route.matched` 高亮；`router/index.ts` 给 `start`/`start-form`/`documents`/`documents-recycle`/`document-detail`/`ai`/`knowledge`/`devices` 补 `hideTabbar: true`，Tabbar 只留 4 个根页签 | 方案与 §3.2「路由归并」不同，见 §10.4 |
| B-26 | **部分** | `main.ts` `app.config.errorHandler`、`router.onError` + chunk 失败重试、`unhandledrejection` 上报入口 | 无真实上报通道，`app:error` 无消费者 → §10.3-4 |
| B-27 | 已修复 | `index.html` 移除 `user-scalable=no`/`maximum-scale`；`mobile.css` 统一 `--mud-mobile-touch-target`；多处非语义可点击元素改 `<button>`/`<a>`；发起表单 switch 用 `::before` 把热区撑到 44px | — |
| B-28 | **部分** | `config.ts` 命名空间改为 `${namespaceBase}-${environment}`（去版本），`__tests__/config.test.ts` 锁定 | i18n 未接入（app 端全部文案仍硬编码中文）→ §10.3-5 |
| B-29 | **未修复** | `.env.native` / `.env.production` 仍 `VITE_API_ENCRYPT=false`，仅新增安全注释 | 需产品/安全决策 → §10.3-6 |
| B-30 | 已修复 | `views/ai/AiChatView.vue` 可见「复制」「重新生成」按钮、确定高度布局、`ensureOnline`、resume/network 监听 | — |
| C-01 | **部分** | chunk 重试、全局错误处理、语言包加载失败不再阻塞 mount | 与 B-26 同因：无上报通道 → §10.3-4 |
| C-02 | 已修复 | `src/__tests__/` 现有 34 个文件，覆盖 session/api/projection/push/deep-link/idempotency 与 TaskList/TaskDetail/Home/Devices/Profile/MobileLayout/documents 三页/knowledge/start/errors 等视图行为 | — |
| C-03 | 已修复 | 删除：`components/ErrorState.vue`、`components/MudBadge.vue`、`utils/errors.ts` 的 `isForbiddenError`/`getBusinessCode`/`AppErrorReporter`、`types/mobile.ts` 的 `MudId`/`DeviceDescriptor.pushToken`/`MobileTaskDetailPayload.fieldPermissions`、`composables/network.ts` 的 `refresh`、`router/guards.ts` 的 `safeRedirect` 再导出、`native/deep-link.ts`（`mobileDeepLink`）、`workspace/entries.ts` 的 `isMappedComponent`、`utils/route.ts` 的 `resolveRegisteredAppRoute`、`services/start-form-schema.ts` 的 `writePath`，并同步删除/收缩对应测试 | 保留 `app:error` 事件与 `createAppErrorReporter`（上报扩展点） |
| C-04 | 已修复 | `utils/format.ts` `formatBytes(0)` → `0 B`、`displayValue` 对象按「键：值」展开；`MessagesView.vue` 相对时间；H5 渠道文案清除 | — |
| C-05 | **部分** | `utils/event-bus.ts` 监听器逐个 try/catch 隔离；`isOfflineError` 收窄为 `ERR_NETWORK` + 明确断网文案；`runtime.ts` / `session/controller.ts` storage 读写 try/catch | 设备 ID 仍是 `crypto.randomUUID()`，非硬件 ID → §10.3-7 |
| C-06 | **部分** | 任务搜索、消息搜索 + 全部已读已做 | 跨端票据、上传进度/取消/幂等键、生物识别/空闲锁屏、错误码与 traceId 未做 → §10.3-8 |
| C-07 | **部分** | `layouts/MobileLayout.vue` 品牌配置模块级缓存 | 首页未读仍是 3 次 `pageSize:1` 请求（可优化，非缺陷） |

### 10.3 未闭环清单（如实登记，未缩小范围）

| # | 项 | 未闭环原因 | 后续动作 |
| --- | --- | --- | --- |
| 1 | A-03 附件打开方式 | 原生 WebView 对 `target="_blank"` 的行为需真机验证；仓库无 `android/`、`ios/` 原生工程，也未引入 `@capacitor/browser` 等插件，H5 侧现状可用 | 引入原生浏览器/下载插件后改为「下载/预览」动作 |
| 2 | B-13 升级引导入口 | `VITE_APP_UPGRADE_URL` 未配置（`.env*` 与全仓均无定义） | 产品提供商店/下载地址后补 env 与入口 |
| 3 | B-14 401 重放与预刷新 | 需在 `packages/core` 请求层做失败请求队列与重放，属跨端共享改动 | 单独立项 |
| 4 | B-26 / C-01 错误上报通道 | 后端无上报接口；`app:error` 事件与 `createAppErrorReporter` 已就绪但无消费者 | 后端提供上报接口后在总线挂消费者 |
| 5 | B-28 i18n | app 端零 i18n，全量迁移触及所有视图与路由 `meta.title` | 产品确认语种范围后单独立项 |
| 6 | B-29 原生包密码加密 | 安全策略需产品/安全书面确认 | 开启 `VITE_API_ENCRYPT` 或出具风险接受记录 |
| 7 | C-05 硬件设备 ID | 无原生工程与设备 ID 插件，清 WebView 后仍会产生僵尸设备 | 引入 `@capacitor/device` 等后改造 |
| 8 | C-06 功能增强 | 跨端票据（无 `/auth/entry/*` 调用）、上传进度/取消/幂等键、生物识别/空闲锁屏、错误码与 traceId 展示均未实现 | 按需排期 |
| 9 | 发起流程稳定幂等 | 后端 `RepeatSubmitAttribute.UseIdempotencyKey=true` 的语义是「带 Idempotency-Key 时跳过弱防重、交给业务回执」，而业务回执表不存在，故保持默认关闭，依赖「同用户+同路径+同 body 5 秒窗口」弱防重 | 后端补业务回执表后再开启 |
| 10 | §8 真机/H5 实测 | 本轮仅跑自动化门禁，未在真机与浏览器实测 | 按 §8 清单人工验收 |

### 10.4 与原方案的差异（方案变更记录）

1. **B-25**：原方案「Tabbar 路由归并高亮」。核验 Vant 源码后确认 Tabbar **没有 `active` prop**（原 `v-model:active` 落到根节点成属性，渲染层失效），`route` 模式下激活态完全由 `$route.matched` 决定 → 改为「二级页统一 `hideTabbar`，Tabbar 只出现在 4 个根页签 + `route` 模式高亮」，并删除死绑定。
2. **B-09**：原方案「后端下发字段 key + 端上按 key 匹配」。实际由服务端 `MobileTaskProjection` 按字段路径剔除 hidden（含声明式联动隐藏），端上不再做 label 过滤；`MobileTaskDetailPayload.fieldPermissions` 因此成为死字段，已随 C-03 删除。
3. **A-05**：原方案二选一（动态注册业务表单路由 / 跳 H5 兜底）。实际为「在线表单端内渲染 + 业务表单显式拒绝并提示电脑端」，不跳空白页。
4. **B-22**：原方案「后端权限对齐」。后端业务端菜单已成对下发 `ai:knowledge:apply` + `ai:knowledge:read`；端上改为两档判定（apply 控浏览、read 控原文下载），避免「只授 apply 的账号过守卫却看到无权限」。
5. **B-21**：原方案「术语面板移到关于页」。实际落点为「我的 → 关于」弹层（未新建独立关于页），登录页版本号已移除。
6. **B-19**：原方案「传分页参数 + 统一列表封装」。核验后端该端点无分页入参、全量返回，不存在静默截断，故不改。

### 10.5 门禁结果

| 门禁 | 结果 |
| --- | --- |
| `pnpm --dir app typecheck` | 0 错误 |
| `pnpm --dir app test:unit` | 34 文件 / 323 用例全绿 |
| workspace `pnpm check`（边界 / 重复 / API 漂移 / 密钥） | 通过：边界 13 Owner / 1452 文件；重复 1167 文件、194 barrel、命中 0 组；API 漂移 308 端点全部在基线；密钥扫描 1612 文件无命中 |
| workspace `pnpm lint`（prettier + eslint + stylelint） | 通过（exit 0；eslint 0 error / 62 warning，均为既有 `vue/require-default-prop` 等告警） |
| workspace `pnpm typecheck` | 通过（exit 0，三端与共享包递归检查） |
| workspace `pnpm test:unit` | 通过（exit 0）：app 34 文件 / 323 用例、home 15 / 104、admin 74 / 397、共享包 99 文件 / 749 用例，全部 0 失败 |
| workspace `pnpm build:app:h5` | 通过（exit 0） |
| 后端 `dotnet build MudAdmin.slnx` | 通过（exit 0） |
| 后端 `MudAdmin.ArchTests` | 88 通过 / 0 失败 |
| 后端 `MudAdmin.ContractTests` | 136 通过 / 0 失败 |
| 后端 `MudAdmin.UnitTests` | 1459 通过 / 0 失败 |
| 后端 `MudAdmin.Modules.Demo.Tests` | 27 通过 / 0 失败 |
| 后端 `MudAdmin.Modules.Workflow.Tests` | 972 通过 / 0 失败 |
| 后端 `MudAdmin.IntegrationTests`（离线过滤集） | 309 通过 / 0 失败 |
