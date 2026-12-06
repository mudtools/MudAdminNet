# PRD-10 · AI 知识库文档工作台页重构（抽屉下线 + 服务端分页）

| 项 | 内容 |
|---|---|
| 文档版本 | **v2.0（四视角复核后定稿，可开工）** |
| 编制角色 | 产品经理 + 系统架构师 + 高级前后端工程师 + QA（联合评审） |
| 编制日期 | 2026-12-06 |
| 适用代码 | `frontend/admin/src/views/system/ai-knowledge/**`、`frontend/admin/src/api/ai/knowledge/*`、`frontend/admin/src/router/routes/modules/*`、`frontend/admin/src/hooks/use-tabs.ts`、`frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/system/aiKnowledge.json`、`backend/modules/MudAdmin.Modules.AiKnowledge/**`、`backend/tests/MudAdmin.ContractTests/**` |
| 上游依据 | PRD-07 v2.0《AI 知识库缺陷修复与库内问答能力完善》、PRD-09 v1.1《知识库详情与分段抽屉缺陷修复与体验完善》、《需求说明 06 · AI 知识库》 |
| 文档定位 | 把「知识库文档列表」从 960px 抽屉迁移为**工作区标签页（tab）形态的独立页面**，并同批补齐服务端分页/筛选/批量能力 |
| 不在本文 | 知识库治理本体（CRUD/索引管线/授权体系）重设计；库内问答与检索算法（PRD-07 已交付）；业务端 `AiKnowledgeBrowser` 改造；移动端 |

**变更记录**

| 版本 | 日期 | 变更内容 | 作者 |
|---|---|---|---|
| v1.0 | 2026-12-06 | 首版：确认「点文档 → 工作区新标签页」形态可行（tab 由 `route.fullPath` 驱动），确定抽屉下线（决策 A）、标题「库名 · 文档」，给出后端分页/摘要/批量端点与前端组件拆分方案 | 架构/研发 |
| v1.1 | 2026-12-06 | 两项技术决策确认（D-5 扩展 `MenuSeed.ActiveMenu`、D-6 重生成契约基线），§4.4 校正契约门禁影响口径 | 架构/研发 |
| **v2.0** | 2026-12-06 | **四视角复核后定稿**：① 修正 8 处与代码不符的事实（`InstallSeedRecords` 落点、`setTabTitle` 已存在、tab 持久化导致 `ComputedRef` 标题失效、计数口径自相矛盾、`openapi` 基线是 `pnpm lint` 强门禁而非"自洽项"、批量命令的事务语义、分页后引用定位断裂、关键词护栏缺失）；② **撤销 D-5**（不再扩展 `MenuSeed.ActiveMenu`，改用前端静态隐藏路由，同时消除"隐藏菜单-按钮授权不成对 → 404"陷阱）；③ 新增 D-7~D-10；④ 复用既有 `VxeGrid/useTableQuery` 替代手写表格；⑤ 测试计划改为可执行口径（对齐既有 SQLite 单测基建） | 产品/架构/研发/QA |

> **行号说明**：文中 `file:line` 为评审时源码快照，实施以符号（类名/函数名/常量名）为准。
> **前置约束**：本项目**尚未发布**，不承担历史数据与旧路由兼容，允许一次性改造并用 `MUDADMIN_CONTRACT_UPDATE=1` 重生成契约基线。

---

## 0. 决策记录

### 0.1 已拍板（v1.x 保留）

| 编号 | 决策 | 结论 |
|---|---|---|
| D-1 | 交互形态 | 知识库列表点「文档」→ 工作区**新增一个标签页**，而非抽屉、也不是侧边栏新菜单 |
| D-2 | 标签标题 | `{库名} · 文档` |
| D-3 | 抽屉去留 | **决策 A**：抽屉整体下线；新页面即该库的工作台，页内 Tab = 文档 / 智能体引用 / 召回与自验 / 授权 |
| D-4 | 兼容策略 | 未发布，一步到位；不做数据迁移、不保留旧抽屉入口 |

### 0.2 v2.0 变更的决策

| 编号 | 决策 | 结论与理由 |
|---|---|---|
| **D-5′** | ~~扩展 `MenuSeed.ActiveMenu` + 新增隐藏菜单~~ → **改前端静态隐藏路由** | **撤销 v1.1 的 D-5**。理由（均为代码事实）：<br>① 隐藏 C 菜单在 `getRouters` 里按 `sys_role_menu` 过滤（`MenuQueries.LoadAsync`），而「文档」按钮可见性由**按钮节点**的 `ai:knowledge:document:list` 决定。二者是独立菜单节点，只授按钮不授隐藏菜单时 → 按钮可点、路由未注册 → **404**；授了隐藏菜单又必须同时授按钮，管理员极易漏勾。<br>② 该扩展要动 4 处（record / 插入 / 回写比较 / 校验器）+ 1 处守卫测试，属为"高亮"而改种子基础设施。<br>③ 静态路由 `routes/modules/*.ts` 已是一等公民（`profile.ts` 先例），`generateAccessible` 会把它挂到 `Root` 下，`meta.activePath` 被 `use-mixed-menu` 读取用于侧栏高亮，效果与后端菜单路由完全一致。<br>④ 代价仅是"直连 URL 时页面自证权限"（本就要求 `canOpen` 预判、不发请求），不引入安全缺口（服务端 `RequirePermission` + 资源位照旧）。 |
| **D-6′** | 契约基线 | `permissions.baseline.json` **强制**重生成（`PermissionCatalogTests` 精确一致）；`openapi.baseline.json` **同样是强制项**——`frontend/scripts/check-api-drift.mjs` 用它对前端全部 `runtime.http` 调用做漂移校验，未重生成则 `pnpm lint` 直接红（v1.1 把它降级为"自洽项"是错的） |
| **D-7** | 计数口径 | 抽 `AiKnowledgeDocumentCounts`（Domain 纯函数），**保持与现有列表页完全一致的既有规则**（`Ready = Status==Ready`；`Failed = 任一 Failed`；`Syncing = Status∈{Pending,Processing} ∪ Vector∈{Pending,Syncing}`，三项允许重叠）。v1.1 提出的 `Ready = Ready && Synced` 与列表页不自洽，**否决** |
| **D-8** | 批量事务 | 批量命令**不实现 `ITransactionalCommand`**，逐条 `mediator.Send` 复用单条命令，每条自带事务（详见 §4.3.3 的中毒说明） |
| **D-9** | 表格实现 | 文档表复用 `VxeGrid + withDefaultVxeGridOptions + proxyConfig.ajax.query`（与知识库列表页同款），**不另写 `Table` + 手写分页状态** |
| **D-10** | 分段抽屉解耦 | `knowledge-chunks-drawer` 的 props 由 `document: AiKnowledgeDocument` 改为 `documentId + fileName`，消除对"全量文档列表"的依赖（分页后引用定位仍可用） |

### 0.3 四视角复核结论（摘要）

| 视角 | 结论 | 关键结论 |
|---|---|---|
| **产品** | 问题真实、方案必要，方向正确 | 容器形态与数据规模不匹配（E1）叠加数据链路不支持规模化（E2/E3/E7/E8）是根因；只换容器不改分页只解决一半。v2.0 补充"分页不得破坏引用定位""批量操作要有明确部分成功语义" |
| **架构** | 前后端链条修补后可闭环 | 原方案 3 处断链：① 隐藏菜单与按钮授权不成对（D-5′）；② 批量"逐条独立事务"与 `TransactionPipelineBehavior` 深度计数语义冲突（D-8）；③ 分页后 `openCitationSource` 依赖全量列表（D-10） |
| **研发** | 无重复实现，但需削掉两处"再造" | 原方案要自建表格分页与上传队列组件，既有 `VxeGrid/useTableQuery` 与抽屉内 `pumpUploads` 可复用/抽取；`use-tabs.ts` 早已导出 `setTabTitle`，v1.1 要求"补薄封装"属重复建设 |
| **QA** | 有测试方案，但需落到可执行口径 | 后端用例可复用 `AiKnowledgeCatalogQueryTests` 的 SQLite 基建；前端 `VxeGrid` 挂载成本高，改为"纯函数 + 页面空态 + 上传队列 composable"三层用例，覆盖真正的回归风险点 |

---

## 1. 背景与问题定位

### 1.1 触发输入

管理端「AI 管理 → AI 知识库」详情以 960px 抽屉承载文档列表，文档一多即出现操作困难：列被挤压（文件名只显示首字）、无搜索无筛选、无批量操作、表格与四个功能区混处一屏。

### 1.2 量化事实（复核后）

| # | 事实 | 证据 | v2.0 复核 |
|---|---|---|---|
| E1 | 文档表 8 列，固定宽合计 885px + 操作列 240px，960px 抽屉内弹性列（文件名）仅剩约 30px | `knowledge-detail-drawer.vue` `columns` 计算属性（fileName 弹性 + 100/110/110/75/75/170/240）、Drawer `:size="960"` | **属实** |
| E2 | 治理端文档接口**全量返回**，无分页/关键字/状态筛选 | `AiKnowledgeQueries.cs` `GetAiKnowledgeDocumentsQuery(long KnowledgeId)`；`AiKnowledgeController.Documents`；`GetAiKnowledgeDocumentsQueryHandler` | **属实** |
| E3 | 前端 `docPagination` 是**本地分页**，数据全量入内存 | 抽屉 `docPagination`（`pageSize:20, showSizeChanger:true`） | **属实** |
| E4 | 轮询全量重拉文档列表 | 抽屉 `restartPolling()`：`setInterval(loadDocuments, 5000)` | **部分属实**：仅在 `hasActiveDocuments`（存在 Pending/Processing/Syncing 行）时启动，无活跃文档即不轮询。问题在于"活跃期间每 5s 拉全量" |
| E5 | 抽屉内混装四类职责：文档表 + 智能体引用 + 召回测试 + 问答自验 + 授权摘要 | 抽屉模板 4 个区块 | **属实** |
| E6 | 分段抽屉嵌在详情抽屉内，层级达三层 | 抽屉 → table → `KnowledgeChunksDrawer`（页面→抽屉→抽屉） | **属实**（视觉层级 3 层） |
| E7 | 无批量删除/批量重索引，只能逐条操作 | 抽屉操作列 4 个按钮均为单行操作 | **属实** |
| E8 | 无筛选栏（关键字/状态），文档多时无法定位 | 抽屉模板无搜索控件 | **属实** |
| E9 | 单文件超 1000 行，职责耦合 | `knowledge-detail-drawer.vue` 1051 行 | **属实** |
| E10 | 消费端同类接口**早已服务端分页**（50/页、上限 200） | `GetAiKnowledgeCatalogDocumentsQueryHandler`（`DefaultPageSize=50/Max=200`） | **属实**，且是本文分页参数的取值先例 |
| **E11** | 引用定位**依赖全量文档列表** | 抽屉 `panelPlatform.openCitationSource` 用 `documents.value.find(item => item.id === citation.documentId)`，找不到就不打开分段 | **属实（v2.0 新增）**：服务端分页后目标文档常不在当前页，PRD-09 FIX-02 的闭环会断 |
| **E12** | 文档关键字检索缺少长度护栏 | 分段/目录查询走 `AiKnowledgeQueryGuards.NormalizeKeyword`（64 字符上限，PRD-07 FR-3.8），文档查询新增关键字若不复用该护栏即为不一致 | **属实（v2.0 新增）** |
| **E13** | v1.1 对"补 `setTabTitle`"的判断已过期 | `frontend/admin/src/hooks/use-tabs.ts` 已导出 `setTabTitle(title: ComputedRef<string> \| string)`；`views/tool/gen/edit-gen.vue` 在 `onMounted` 内以**字符串**调用 | **v1.1 事实错误，已作废** |

**结论**：问题不是「抽屉样式不好」，而是**容器形态不匹配数据规模**（E1）与**数据链路不支持规模化**（E2/E3/E4/E7/E8）叠加。只改前端容器、不改后端分页，问题只解决一半；而只顾分页不顾引用定位与批量语义，会引入新的功能回退（E11）。

---

## 2. 目标与非目标

### 2.1 目标

| 目标 | 可衡量口径 |
|---|---|
| 工作区 tab 化 | 列表点「文档」后新增标签页，标题为 `{库名} · 文档`；同一库重复点击复用同一 tab，不重复新增 |
| 多库并行 | 同时打开 ≥5 个库的文档 tab，切换无数据串、标题不重复 |
| 抽屉下线 | `knowledge-detail-drawer.vue` 从代码库移除；四类职责拆分为独立面板 |
| 文档规模化可用 | 单库 2000 份文档时，分页接口 P95 < 300ms；支持关键字/阶段筛选；单页 20（可选 50/100），上限 200 |
| 运维效率 | 支持多选批量删除、批量重新索引（单次 ≤100 条），返回逐条结果（部分成功语义） |
| 引用闭环不回退 | 分页后「召回结果 → 查看出处」仍能定位到任意文档的任意分段（不依赖当前页） |
| 轮询降本 | 列表轮询改为「轻量摘要接口」；仅当摘要计数变化时才刷新当前页；页面隐藏时暂停 |
| 门禁全绿 | ArchTests / ContractTests（基线已审查）/ UnitTests / Modules.AiKnowledge.Tests / 前端 `lint`（含 `check-api-drift`）+ `typecheck` + `test:unit` |

### 2.2 非目标

- 不做「跨库知识文档运营视图」（全库文档检索、全局失败看板）—— 规模证明必要时另立 PRD。
- 不改知识库治理本体：索引管线、分块策略、向量同步、授权模型（`AiKnowledgeAccessGuard`）全部保持不变。
- 不做字节级上传进度条（不改底层 http 层）；上传队列只展示「总数 / 成功 / 失败」。
- 不做从 AI 对话引用跨页回跳到文档工作台的深链（本期引用定位**仅限页内**：召回结果 → 分段抽屉）。
- 不改业务端 `packages/ai/src/views/ai-knowledge-browser.vue` 与 APP `KnowledgeView.vue`（走 `catalog` 端点，与本改造无关）。
- 不改种子数据、不改 `MenuSeed` 结构（D-5′ 的直接收益）。
- 不改文档阶段的**后端枚举**：`status`/`vectorSyncStatus` 契约不变，仅前端合并展示（附录 A）。

---

## 3. 总体方案

### 3.1 信息架构前后对比

**现状**

```
AI 管理 → AI 知识库（列表页 tab）
   └─ 行操作「文档」→ 960px 抽屉（文档表 + 引用 + 自验 + 授权 + 嵌套分段抽屉）
```

**目标**

```
AI 管理 → AI 知识库（列表页 tab，保留）
   └─ 行操作「文档」→ /ai/knowledge-documents?knowledgeId=5（新 tab：测试知识库 · 文档）
         ├─ Tab 文档        ← 默认；筛选 + 服务端分页 + 批量 + 上传队列
         ├─ Tab 智能体引用
         ├─ Tab 召回与自验
         └─ Tab 授权
               └─ 行操作「查看分段」→ 分段抽屉（保留，仅一层）
```

侧边栏**不新增菜单项**：该页面是**前端静态隐藏路由**（`meta.hideInMenu=true`），靠 `meta.activePath='/ai/ai-knowledge'` 保持侧栏高亮（D-5′）。

### 3.2 关键机制：可行性与代码依据

| 机制 | 代码事实 | 结论 |
|---|---|---|
| tab 自动生成 | `packages/shell/src/layouts/basic/tabbar/use-tabbar.ts`：`watch(() => route.fullPath, addTab, { immediate: true })`，Layout 先于页面 setup 执行 | 任何 `router.push` 都会生成 tab，且**页面 mount 时 tab 已存在**，标题可随手设置 |
| 一库一 tab | `packages/stores/src/tabbar.ts` `getTabKey()`：key = `fullPath`（含 query；`meta.fullPathKey===false` 时才退化为 path） | `?knowledgeId=5` 与 `?knowledgeId=6` 为两个 key → 两个 tab |
| 重复点击不新增 | `addTab` 内 `equalTab`（比较 key）命中即只更新该 tab | 同一库重复点击 = 激活已有 tab |
| 多 tab 数据隔离 | `equalTab` 由 `key` 决定；路由视图按 tab key 渲染，且本页 `keepAlive=false` | 不同 key = 不同组件实例，不存在数据串 |
| 隐藏路由不占侧栏 | 静态路由 `meta.hideInMenu=true`，`generateMenus` 过滤 | 注册但不渲染菜单 |
| 侧栏高亮可保持 | `meta.activePath` → `packages/shell/src/layouts/basic/menu/use-mixed-menu.ts`（`calcSideMenus(route.meta.activePath ?? route.path)`） | 前端 `meta` 直接表达，**不需要后端菜单字段** |
| 标题可动态 | `use-tabs.ts` 已导出 `setTabTitle`；`tabs.vue` 渲染 `newTabTitle \|\| title \|\| name` | 可实现 `{库名} · 文档`；**必须传字符串**（见 H-4） |
| tab 持久化 | `stores/src/tabbar.ts` `persist: [{ pick: ['tabs','visitHistory'] }]`，JSON 序列化 | `ComputedRef` 会被序列化为 `{}`，刷新后标题损坏 → 用字符串 |
| 权限校验 | 静态路由由 `generateRoutesByFrontend` 按 `meta.authority` 过滤（本页不设 authority），页面自证 + 服务端 `[RequirePermission]` | 直连 URL 只看到"无权限空态"，不产生 403 请求 |

### 3.3 硬约束（违反即返工）

> **H-1｜URL 查询参数只允许 `knowledgeId`。**
> tab key 来自 `fullPath`，若把 `tab=`、`keyword=`、`pageNum=` 写进 URL，每次切换 Tab 或翻页都会产生**新 tab**（key 变化），造成 tab 爆炸。因此：
> - 进 URL 的：`knowledgeId`（决定 tab 身份）；
> - 不进 URL 的：页内 Tab 选择、筛选条件、页码、上传队列 —— 全部为页面内部状态。

> **H-2｜一条路由承载所有库，库身份只由 query 表达。**
> 不要为"一库一路由"新增菜单，也不要在菜单 path 里写 `:id`：`SysMenuPresentation.RouteNameOf` 生成 `Name = UpperFirst(path) + MenuId`，含参数的 path 会产出畸形路由名。路由走 `routes/modules/ai-knowledge-documents.ts` 的单条静态路由（D-5′）。

> **H-3｜不得保留抽屉与页面两套文档列表。**
> 双实现必然漂移；列表页「文档」按钮是唯一入口，抽屉文件与用例一并删除。

> **H-4｜`setTabTitle` 只传字符串，且不新造封装。**
> `setTabTitle` 写入 `meta.newTabTitle` 并随 tabs 持久化；`ComputedRef` 无法被 JSON 保留。直接使用 `useTabs().setTabTitle(t(...))`（对齐 `edit-gen.vue`），禁止再包一层。

### 3.4 权限矩阵（改造后）

| 能力 | 功能权限码 | 资源位 | 端点 | 变化 |
|---|---|---|---|---|
| 进入工作台/首屏摘要 | `ai:knowledge:document:list` | `QueryBit(canQuery)` | `GET {id}/workspace` | **新增端点**，复用已有权限码 |
| 文档分页列表 | `ai:knowledge:document:list` | `QueryBit` | `GET {id}/documents` | 由全量改分页 |
| 上传 | `ai:knowledge:document:upload` | `EditBit(canEditDocuments)` | `POST {id}/documents` | 不变 |
| 重新索引（单条/批量） | `ai:knowledge:document:reprocess` | `EditBit` | `POST .../reprocess`、`POST .../batch-reprocess` | 批量**新增** |
| 删除（单条/批量） | `ai:knowledge:document:remove` | `EditBit` | `DELETE .../{documentId}`、`POST .../batch-remove` | 批量**新增** |
| 智能体引用 | `ai:knowledge:reference:list` | `QueryBit` | `GET {id}/references` | 不变 |
| 召回测试 | `ai:knowledge:query` | `ReadBit(canRead)` | `POST /preview` | 不变（PRD-09 FIX-01） |
| 分段查看/下载 | `ai:knowledge:read` | `ReadBit` | `.../chunks`、`.../content` | 不变 |
| 问答自验 | `ai:chat:use` | `ReadBit` + 库启用 | `/ai/chat/stream` | 不变 |
| 授权 | `ai:knowledge:permission:set` | `ManageBit(canManage)` | `GET/PUT {id}/grants` | 不变 |

> 关键 1：新端点 `workspace` 使用 `ai:knowledge:document:list`，**与入口按钮同码**，「只有列表权限、没有详情查询权限」的账号也能正常进入工作台，不会出现"菜单能点、首屏 403"。
> 关键 2：`workspace` 的可见性裁决沿用文档列表的既有口径（**库存在 + QueryBit 可见**），不可访问时返回 `null`（与"不存在"同一响应，避免存在性泄露）。

### 3.5 文件与模块清单

**前端（admin）**

```
views/system/ai-knowledge/
├── index.vue                     # 改造：入口跳转；移除抽屉
├── documents.vue                 # 新增：工作台路由页（装配 4 Tab + 标题 + 摘要轮询 + 空态矩阵）
├── data.tsx                      # 列表列定义（不变）
├── helpers.ts                    # 改造：新增 documentStageOf；删除抽屉专用的 status/vector 文案与计数函数
├── use-document-upload.ts        # 新增：串行上传队列（纯逻辑，可单测）
├── knowledge-search.vue          # 不变
├── knowledge-form-modal.vue      # 不变
├── knowledge-grants-modal.vue    # 不变
├── knowledge-chunks-drawer.vue   # 改造：props 由 document 改为 documentId + fileName（D-10）
├── components/
│   ├── documents-panel.vue       # 文档 Tab：筛选 / VxeGrid 服务端分页 / 批量 / 上传入口 / 分段抽屉
│   ├── references-panel.vue      # 智能体引用 Tab
│   ├── verify-panel.vue          # 召回与自验 Tab（召回测试 + AiDialog 自验）
│   └── grants-panel.vue          # 授权 Tab
├── __tests__/
│   ├── helpers.test.ts           # 改造：阶段派生表 + 批量候选过滤
│   ├── documents-page.test.ts    # 新增：空态矩阵 + 标题
│   ├── verify-panel.test.ts      # 新增：权限显隐 + 引用定位（迁移自抽屉用例）
│   ├── use-document-upload.test.ts # 新增：串行队列 / 失败保留 / 重试
│   └── knowledge-chunks-drawer.test.ts # 改造：props 变更
└── knowledge-detail-drawer.vue   # 删除
    __tests__/knowledge-detail-drawer.test.ts  # 删除（用例迁移）

router/routes/modules/ai-knowledge-documents.ts   # 新增：静态隐藏路由（D-5′）
api/ai/knowledge/{index.ts,model.d.ts}            # 改造：分页参数 + workspace + batch
```

**后端（AiKnowledge 模块）**

```
modules/MudAdmin.Modules.AiKnowledge/
├── Application/AiKnowledgeQueries.cs        # 改：Documents 增加分页/筛选；加 Workspace 查询
├── Application/AiKnowledgeBatchCommands.cs  # 新增：批量命令 + 执行骨架（不实现 ITransactionalCommand）
├── Application/AiKnowledgeBatchGuards.cs    # 新增：批量入参去重/上限（≤100）
├── Domain/AiKnowledgeDocumentCounts.cs      # 新增：计数口径纯函数（三处共用）
├── ReadModels/AiKnowledgeQueryHandlers.cs   # 改：Documents / 业务端详情计数；加 Workspace handler
├── Controllers/AiKnowledgeController.cs     # 改：Documents 签名；加 workspace / batch-* 端点
└── Dtos/AiKnowledgeDtos.cs                  # 加：AiKnowledgeWorkspaceVo、AiKnowledgeBatchBo、AiKnowledgeBatchResultVo
```

> 种子与安装数据**零改动**（D-5′）：不新增菜单、不改 `MenuSeed`、不改 `SeedPermissionCoverageTests`。

---

## 4. 后端改造

### 4.1 文档查询：全量 → 分页 + 筛选

**查询定义**（`AiKnowledgeQueries.cs`）

```csharp
public sealed record GetAiKnowledgeDocumentsQuery(
    long KnowledgeId,
    PageQuery Page,
    string? Keyword = null,
    string? Status = null,
    string? VectorSyncStatus = null,
    bool OnlyFailed = false) : IQuery<PageResult<AiKnowledgeDocumentVo>>;
```

**Handler 要点**（`AiKnowledgeQueryHandlers.cs`，替换现有 `GetAiKnowledgeDocumentsQueryHandler`）

```csharp
private const int DefaultPageSize = 20;   // 治理端默认一屏一行
private const int MaxPageSize = 200;      // 与 catalog 侧上限对齐

// 权限裁决保持原样：库存在 + QueryBit 可见 → 否则空页（不抛 403）
if (await repository.GetAsync(query.KnowledgeId, ct) is null
    || !await accessGuard.CanAccessAsync(query.KnowledgeId, AiKnowledgeResourceAccess.QueryBit, ct))
{
    return PageResult.Build<AiKnowledgeDocumentVo>();
}

var select = fsql.Select<AiKnowledgeDocument>().Where(a => a.KnowledgeId == query.KnowledgeId);

if (query.OnlyFailed)
{
    // OnlyFailed 优先级最高：解析失败 或 向量失败（语义互斥，忽略其余筛选）
    select = select.Where(a => a.Status == AiKnowledgeDocumentStatus.Failed
                               || a.VectorSyncStatus == AiKnowledgeVectorSyncStatus.Failed);
}
else
{
    // 关键词必须复用既有护栏（去空白 + 64 字符上限），与分段/目录查询保持一致
    var keyword = AiKnowledgeQueryGuards.NormalizeKeyword(query.Keyword);
    select = select
        .WhereIf(keyword is not null, a => a.FileName.Contains(keyword!))
        .WhereIf(!string.IsNullOrWhiteSpace(query.Status), a => a.Status == query.Status)
        .WhereIf(!string.IsNullOrWhiteSpace(query.VectorSyncStatus),
            a => a.VectorSyncStatus == query.VectorSyncStatus);
}

var total = await select.CountAsync(ct);
var pageSize = query.Page.PageSize is { } size ? Math.Clamp(size, 1, MaxPageSize) : DefaultPageSize;
var pageNum = Math.Max(1, query.Page.PageNum);
var rows = await select.OrderByDescending(a => a.CreateTime).OrderBy(a => a.Id)
    .Page(pageNum, pageSize).ToListAsync(ct);
return PageResult.Build(rows.Select(AiKnowledgeMapping.ToDocumentVo).ToArray(), total);
```

> 说明：`FileName` 走 `LIKE` 与分段查看策略一致（`GetAiKnowledgeDocumentChunksQueryHandler` 先例），不引入全文索引；`knowledge_id` 已有索引 `idx_ai_knowledge_document_knowledge`。

**端点**（`AiKnowledgeController.cs`）

```csharp
[HttpGet("{id:long}/documents")]
[RequirePermission("ai:knowledge:document:list")]
[OperLog("查询知识文档", BusinessType.Query, Action = "查询", Target = "知识文档")]
public async Task<R<PageResult<AiKnowledgeDocumentVo>>> Documents(long id, [FromQuery] PageQuery page,
    [FromQuery] string? keyword, [FromQuery] string? status, [FromQuery] string? vectorSyncStatus,
    [FromQuery] bool onlyFailed, CancellationToken ct)
    => R.Ok(await mediator.Send(
        new GetAiKnowledgeDocumentsQuery(id, page, keyword, status, vectorSyncStatus, onlyFailed), ct));
```

### 4.2 工作台摘要端点（替代"全量重拉"轮询）

**VO**（`AiKnowledgeDtos.cs`）

```csharp
/// <summary>文档工作台首屏与轮询摘要：不含引用明细与分块配置，保持轻量。</summary>
public sealed class AiKnowledgeWorkspaceVo
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Status { get; set; } = AiKnowledgeStatus.Enabled;
    public string EmbeddingModelKey { get; set; } = "";
    public int EmbeddingDimension { get; set; }
    public int DocumentCount { get; set; }
    public int ReadyDocumentCount { get; set; }
    public int FailedDocumentCount { get; set; }
    public int SyncingDocumentCount { get; set; }
    public bool CanQuery { get; set; }
    public bool CanRead { get; set; }
    public bool CanEditDocuments { get; set; }
    public bool CanManage { get; set; }
    public int? Version { get; set; }
}
```

**计数口径共享函数**（`Domain/AiKnowledgeDocumentCounts.cs`，D-7）

```csharp
/// <summary>
/// 文档四类计数的唯一口径（列表页 / 工作台 / 业务端详情共用）。
/// 规则与改造前完全一致，三项允许重叠：
///   Ready   = status == Ready（本地分段就绪，不代表向量已同步）
///   Failed  = status == Failed || vectorSyncStatus == Failed
///   Syncing = status ∈ {Pending, Processing} || vectorSyncStatus ∈ {Pending, Syncing}
/// </summary>
public static AiKnowledgeDocumentCounts FromRows(IEnumerable<(string Status, string? VectorSyncStatus)> rows);
public static AiKnowledgeDocumentCounts FromGroups(
    IEnumerable<(string Status, string? VectorSyncStatus, int Count)> groups);
```

**Handler 要点**

```csharp
var entity = await repository.GetAsync(query.KnowledgeId, ct);
if (entity is null) return null;

var capabilities = await accessGuard.GetCapabilitiesAsync([entity.Id], ct);
if (!capabilities.TryGetValue(entity.Id, out var capability) || !capability.CanQuery)
{
    return null;   // 与 GET {id}/documents 同口径：库存在 + QueryBit 可见
}

// 一次 SQL 分组聚合拿计数（不把 2000 行拉进内存）
var groups = await fsql.Select<AiKnowledgeDocument>()
    .Where(a => a.KnowledgeId == entity.Id)
    .GroupBy(a => new { a.Status, a.VectorSyncStatus })
    .ToListAsync(g => new { g.Key.Status, g.Key.VectorSyncStatus, Count = g.Count() }, ct);
var counts = AiKnowledgeDocumentCounts.FromGroups(
    groups.Select(g => (g.Status, (string?)g.VectorSyncStatus, g.Count)));
```

**端点**

```csharp
[HttpGet("{id:long}/workspace")]
[RequirePermission("ai:knowledge:document:list")]
[OperLog("知识库工作台摘要", BusinessType.Query, Action = "查询", Target = "知识库")]
public async Task<R<AiKnowledgeWorkspaceVo?>> Workspace(long id, CancellationToken ct)
    => R.Ok(await mediator.Send(new GetAiKnowledgeWorkspaceQuery(id), ct));
```

> 口径一致性由**共享函数 + 单测**双重锁定：列表页 `GetAiKnowledgePageQueryHandler.DecorateAsync`、业务端 `GetAiKnowledgeCatalogDetailQueryHandler`、工作台三处同时改为调用该函数，禁止任何一处再手写 `Count(...)`。

### 4.3 批量操作

#### 4.3.1 契约

```csharp
public sealed record BatchReprocessAiKnowledgeDocumentsCommand(long KnowledgeId, IReadOnlyList<long> DocumentIds)
    : ICommand<AiKnowledgeBatchResultVo>;   // 注意：不实现 ITransactionalCommand（D-8）
public sealed record BatchRemoveAiKnowledgeDocumentsCommand(long KnowledgeId, IReadOnlyList<long> DocumentIds)
    : ICommand<AiKnowledgeBatchResultVo>;

public sealed class AiKnowledgeBatchBo
{
    public IReadOnlyList<long> DocumentIds { get; set; } = [];
}

public sealed record AiKnowledgeBatchResultVo(int Succeeded, IReadOnlyList<AiKnowledgeBatchFailure> Failures);
public sealed record AiKnowledgeBatchFailure(long DocumentId, string Reason);
```

#### 4.3.2 入参护栏（`AiKnowledgeBatchGuards`）

```csharp
internal const int MaxBatchSize = 100;

/// 去重 + 排序 + 上限校验；空集合与超限直接 ServiceException。
internal static long[] Normalize(IReadOnlyList<long>? ids);
```

#### 4.3.3 事务语义（**v2.0 关键修正**）

`TransactionPipelineBehavior` 只对 `ITransactionalCommand` 生效，`FreeSqlUnitOfWork` 用**深度计数**实现嵌套：**只有根提交真正 Commit**，而 `RollbackAsync()` 会把 `_depth` 归零并回滚**根事务**。

| 若批量命令… | 逐条 `mediator.Send` 的结果 |
|---|---|
| 实现 `ITransactionalCommand`（v1.1 的写法） | 第 1 条开启根事务；第 N 条失败 → 内层 `RollbackAsync` 回滚**整批**并清空 `_depth`，后续条目实际在无事务状态写入，最终"部分成功"变成"部分回滚 + 部分游离" |
| **不实现**（本文 D-8） | 每条 `Send` 各自 `Begin/Commit`（depth 1 → 0），**每条独立事务**，失败只回滚该条，与"部分成功语义"一致 |

因此实现要点：

1. 批量 handler **不标记事务**，先做一次 `accessGuard.EnsureAsync(EditBit)` 快速失败（避免 100 条各打一次 403）。
2. 逐条复用单条命令：`ReprocessAiKnowledgeDocumentCommand` / `DeleteAiKnowledgeDocumentCommand`（删除包含"直传文档清理 OSS"的既有规则，禁止另写批量 SQL）。
3. `mediator.Send` 返回 `false` → 记失败 `"文档不存在、已删除或不属于该知识库"`；抛异常 → 捕获（`OperationCanceledException` 除外）记 `ex.Message` 到 `Failures`。
4. 排序后执行，失败结果稳定可复现。

```csharp
var ids = AiKnowledgeBatchGuards.Normalize(command.DocumentIds);
var failures = new List<AiKnowledgeBatchFailure>();
var succeeded = 0;
foreach (var id in ids)
{
    try
    {
        var ok = await mediator.Send(new ReprocessAiKnowledgeDocumentCommand(command.KnowledgeId, id), ct);
        if (ok) { succeeded++; }
        else { failures.Add(new(id, "文档不存在、已删除或不属于该知识库")); }
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        failures.Add(new(id, ex.Message));
    }
}
return new AiKnowledgeBatchResultVo(succeeded, failures);
```

> 前端对「批量重新索引」的候选集合只取 `Ready`/`Failed` 行（`Pending`/`Processing` 交给后台任务），后端仍以 `Reprocess` 领域规则为准（`Processing` 且租约未过期时抛"文档正在索引中"并计入明细）。

#### 4.3.4 端点

```csharp
[HttpPost("{id:long}/documents/batch-reprocess")]
[RequirePermission("ai:knowledge:document:reprocess")]
[OperLog("批量重新索引知识文档", BusinessType.Update, Action = "批量重新索引", Target = "知识文档")]
public async Task<R<AiKnowledgeBatchResultVo>> BatchReprocess(long id, [FromBody] AiKnowledgeBatchBo body,
    CancellationToken ct)
    => R.Ok(await mediator.Send(new BatchReprocessAiKnowledgeDocumentsCommand(id, body.DocumentIds), ct));

[HttpPost("{id:long}/documents/batch-remove")]
[RequirePermission("ai:knowledge:document:remove")]
[OperLog("批量删除知识文档", BusinessType.Delete, Action = "批量删除", Target = "知识文档")]
public async Task<R<AiKnowledgeBatchResultVo>> BatchRemove(long id, [FromBody] AiKnowledgeBatchBo body,
    CancellationToken ct)
    => R.Ok(await mediator.Send(new BatchRemoveAiKnowledgeDocumentsCommand(id, body.DocumentIds), ct));
```

### 4.4 契约与权限门禁影响（v2.0 重写）

| 门禁 | 实际影响 | 处置 |
|---|---|---|
| `PermissionCatalogTests.权限目录应与基线一致` | **必红**：新增 `AiKnowledgeController.Workspace`、`BatchReprocess`、`BatchRemove` 三个动作；该门禁要求与基线**精确一致** | `MUDADMIN_CONTRACT_UPDATE=1` 重生成 `permissions.baseline.json` |
| `frontend/scripts/check-api-drift.mjs`（`pnpm lint` 内） | **必红**：该脚本用 `openapi.baseline.json` 校验前端所有 `runtime.http` 调用的 method+path；新端点未入基线即报"漂移" | 同步重生成 `openapi.baseline.json`（**强制项**，见 D-6′） |
| `OpenApiContractTests` | `OpenApiSurface.Extract` 实际只提取「方法+路径 + 参数名集合 + 请求媒体类型 + 响应码集合」，**不提取响应体结构与 schema**；把数组换成 `PageResult` 不会被拦 | 与上一行同一个命令完成；人工按下方 diff 清单复核 |
| `SeedPermissionCoverageTests` | **零影响**（不新增菜单/按钮，D-5′ 的直接收益） | 无需改动 |
| `GoldenPayloadTests` | 与文档列表无关（智能体配置 diff） | 不受影响 |

**基线更新命令（顺序执行，第二步必须取消环境变量）**

```powershell
Set-Location backend
$env:MUDADMIN_CONTRACT_UPDATE=1
dotnet test tests/MudAdmin.ContractTests          # 生成 permissions.baseline.json / openapi.baseline.json
Remove-Item Env:MUDADMIN_CONTRACT_UPDATE
dotnet test tests/MudAdmin.ContractTests          # 关闭更新模式后复跑，确认门禁通过
```

**预期基线 diff 清单（人工审查用）**

| 文件 | 预期变化 |
|---|---|
| `permissions.baseline.json` | `actions` 新增 `AiKnowledgeController.BatchRemove`、`AiKnowledgeController.BatchReprocess`、`AiKnowledgeController.Workspace`；`codes` **不变**（全部复用 `ai:knowledge:document:*`） |
| `openapi.baseline.json` | `operations` 新增 3 条（`POST .../batch-remove`、`POST .../batch-reprocess`、`GET .../workspace`）；`GET /ai/knowledge/{id}/documents` 的 `parameters` 新增 `query:PageNum/PageSize/OrderByColumn/IsAsc`（来自 `[FromQuery] PageQuery`）+ `query:keyword/status/vectorSyncStatus/onlyFailed`；基线不含 `schemas` 段，响应体由数组改 `PageResult` 不影响该门禁 |

> 任何超出上表的 diff 视为夹带，必须回退后重新生成。响应体由数组改分页只体现为前端调用签名与 `openapi` 端点参数的变化，基线本身不记录 schema。

---

## 5. 前端改造

### 5.1 路由（`router/routes/modules/ai-knowledge-documents.ts`，D-5′）

```ts
import type { RouteRecordRaw } from 'vue-router';

/** 知识库文档工作台：隐藏路由，不占侧栏，由列表页「文档」按钮以 ?knowledgeId= 新开标签页 */
const routes: RouteRecordRaw[] = [
  {
    name: 'AiKnowledgeDocuments',
    path: '/ai/knowledge-documents',
    component: () => import('@/views/system/ai-knowledge/documents.vue'),
    meta: {
      // 侧栏保持高亮「AI 知识库」（use-mixed-menu 读取 activePath）
      activePath: '/ai/ai-knowledge',
      hideInMenu: true,
      // 刻意不开启 keepAlive：切回 tab 时重新取数，避免缓存与实时状态不一致
      keepAlive: false,
      title: 'pages.system.aiKnowledge.workspaceTitle',
    },
  },
];

export default routes;
```

- 与后端菜单路由**零冲突**：静态路由 name（`AiKnowledgeDocuments`）与 `RouteNameOf(...)+MenuId` 命名空间不重叠。
- 不需要 `component-views.ts` 映射、不需要菜单种子、不需要 `MenuSeed.ActiveMenu`。

### 5.2 工作台页面装配（`documents.vue`）

**职责**：解析 `knowledgeId` → 拉摘要 → 设置 tab 标题 → 装配四个 Tab → 驱动摘要轮询。

```ts
const route = useRoute();
const router = useRouter();
const { t } = useI18n();
const { setTabTitle } = useTabs();
const knowledgeId = computed(() => String(route.query.knowledgeId ?? ''));
const knowledge = ref<AiKnowledgeWorkspace | null>(null);
const activeTab = ref<'documents' | 'references' | 'verify' | 'grants'>('documents');
const canOpen = computed(() => hasAccessByCodes(['ai:knowledge:document:list']));
const invalidId = computed(() => !/^\d+$/.test(knowledgeId.value));
const refreshing = ref(0);   // 摘要计数变化时自增，驱动文档面板刷新当前页
```

**标题写入（H-4）**

```ts
// Layout 的 watch(route.fullPath, immediate) 已先注册 tab，此处直接设置字符串即可
async function syncTitle() {
  if (!knowledge.value) return;
  await setTabTitle(t('pages.system.aiKnowledge.tabTitle', { name: knowledge.value.name }));
}
watch(() => knowledge.value?.name, () => void syncTitle());
onMounted(() => void loadWorkspace());
```

**首屏与兜底（空态矩阵）**

| 场景 | 表现 |
|---|---|
| `knowledgeId` 缺失或非数字 | 空态：「未指定知识库」+「返回知识库列表」（`router.push('/ai/ai-knowledge')`），**不发请求** |
| 无 `ai:knowledge:document:list` | 空态：「当前账号无权查看知识文档」，**不发请求** |
| `workspace` 返回 `null` | 空态：「知识库不存在或已停用」 |
| 库已停用（`status==='1'`） | 顶部 Alert 常驻（沿用 `disabledAlert` 文案） |
| 加载中 | `Page` 内 `Spin` 包裹 |

**轮询策略（替代全量重拉）**

```
每 5s：GET {id}/workspace            ← 轻量，仅 4 个计数 + 能力位（SQL 分组聚合）
   └─ 若 (DocumentCount, Ready, Failed, Syncing) 任一变化 → refreshing++（文档面板刷新当前页）
document.visibilityState === 'hidden' → 暂停；恢复可见 → 立刻补一次
syncingDocumentCount === 0 → 停止轮询（文档面板操作后再手动补一次）
```

### 5.3 文档 Tab（`components/documents-panel.vue`，D-9）

**Props / 事件**

```ts
const props = defineProps<{
  knowledgeId: string;
  knowledge: AiKnowledgeWorkspace;   // 能力位与状态来自父级
  refreshToken: number;              // 摘要计数变化时自增，触发刷新当前页
}>();
const emit = defineEmits<{ changed: [] }>();   // 上传/删除/重索引后让父级立刻拉一次摘要
```

**筛选栏**（一行，右侧「上传文档」）

| 控件 | 参数 | 说明 |
|---|---|---|
| 文件名关键字 | `keyword` | 300ms 防抖；回车立即查询；`maxlength=64`（与后端护栏一致） |
| 阶段 | 映射到 `status` / `onlyFailed` | 下拉：全部 / 待处理 / 处理中 / 可召回 / 解析失败 / **仅看失败**（`onlyFailed=true`，忽略其余筛选） |
| 页大小 | `pageSize` | 20（默认）/ 50 / 100（后端上限 200） |

- 任一筛选项变化 → 回到第 1 页（`useTableQuery().reload()`）。
- 阶段是**单一维度**而非两个下拉：v1.1 的 `status` + `vectorSyncStatus` + `onlyFailed` 三控件语义重叠且互斥规则难解释；压平为一个下拉后与附录 A 的展示阶段一一对应。

**列定义（8 列 → 6 列 + 操作）**

| 列 | 内容 | 说明 |
|---|---|---|
| 文件 | 文件名（省略号 + Tooltip 全名）<br>副行：`第 N 代`<br>失败时副行红字：`lastError`/`vectorSyncError` | 合并原「失败原因」信息，不再单独占列 |
| 处理阶段 | 单一 Tag（附录 A 派生） | **合并原 `status` + `vectorSyncStatus` 两列** |
| 分段 | `chunkCount` | 保留 |
| 大小 | `formatSize(fileSize)` | 保留 |
| 索引时间 | `indexedAt` / `-` | 保留 |
| 重试 | `attempts`（`>0` 时显示，否则 `-`） | 保留 |
| 操作 | 查看分段 / 下载 / 重新索引 / 删除 | 按能力位与状态显隐（沿用抽屉既有判断） |

**表格实现**：`VxeGrid` + `withDefaultVxeGridOptions`（`height:'auto'`、`keepSource:true`、`rowConfig.keyField='id'`、`checkboxConfig`、`pagerConfig`），`proxyConfig.ajax.query` 内直接拼分页参数。

> 与列表页的差异：本页筛选是**页面内状态**（不搞 `knowledge-search.vue` 那种外部搜索表单），因此不需要 `useTableQuery(resolveQueryFormValues)` 的"以表单 ref 为真相源"机制，直接 `commitProxy('query')`（保持当前页）/ `commitProxy('reload')`（回到第 1 页）更直白；否则还要为筛选造一个形式上的表单组件。

**批量操作**

- `checkbox` 列（单页内选择，不跨页保留；切页/筛选由 `VxeGrid` 自动清空，另给一次轻提示）。
- 顶部按钮（选中 ≥1 才可用）：
  - 「批量重新索引」：仅对 `Ready`/`Failed` 行生效；被过滤掉的行给出「已忽略 N 条不可重索引的文档」提示；结果 `成功 X 条，失败 Y 条`，失败明细折叠展示。
  - 「批量删除」：`Modal.confirm` 文案含数量与「不可恢复」；确认后调 `batch-remove`；同样返回逐条结果。
- 结果提示统一使用 `Modal`（含 `documentId` + 原因），不做静默吞错。

**上传队列**（`use-document-upload.ts`）

- 保留既有串行 `pumpUploads` 语义（含「同名同大小疑似重复」确认）；
- composable 只负责队列与结果（`upload` 函数、`onSettled`、`confirmDuplicate` 由面板注入），因此可单测；
- 展示：批次总数 / 成功数 / 失败列表（可重试）/ 清空记录；
- 上传完成后：刷新当前页 + `emit('changed')`（父级立刻拉摘要，不等 5s）。

**空态文案区分**

| 场景 | 文案 |
|---|---|
| 库内无文档 | 「尚未上传文档」+「上传文档」按钮 |
| 有筛选但无结果 | 「没有符合条件的文档」+「清空筛选」 |
| 无列表权限 | 「当前账号无权查看知识文档」（页面级空态已拦截，面板内仅兜底） |

### 5.4 其余三个 Tab

| Tab | 内容 | 复用来源 |
|---|---|---|
| 智能体引用 | 按状态分组（已发布/草稿/归档）列出引用版本，点击跳转 `/ai/agent`（保留现有 query 参数） | 抽屉引用区块逻辑平移至 `references-panel.vue` |
| 召回与自验 | 子 Tabs：召回测试（`ai:knowledge:query` + `canRead`）/ 问答自验（`ai:chat:use` + 库启用）；召回结果点击 → 打开分段抽屉定位 `chunkId` | 抽屉自验区块 + PRD-09 FIX-02 |
| 授权 | 只读 `ResourceGrantEditor` + 「管理授权」按钮（打开既有 `KnowledgeGrantsModal`） | 抽屉授权区块 |

> 三个面板都是「搬 + 拆」，**不改业务逻辑**；增强点是把面板级 `loading/error` 隔离，避免一个面板接口失败拖垮整页。

### 5.5 分段抽屉解耦（`knowledge-chunks-drawer.vue`，D-10）

```ts
// 改造前：document?: AiKnowledgeDocument | null（内部用 document.id + document.fileName）
// 改造后：
defineProps<{
  knowledgeId: ID;
  documentId?: ID | null;      // 为空即"无目标"，不请求
  fileName?: string;           // 仅用于标题展示
  focusChunkId?: ID | null;
  open: boolean;
}>();
```

- 「查看分段」：`openChunks({ documentId: row.id, fileName: row.fileName })`。
- 召回结果「看出处」：`openChunks({ documentId: item.documentId, fileName: item.fileName, focusChunkId: item.chunkId })` —— `AiKnowledgePreviewItem` 本身带 `documentId`/`fileName`，**不再依赖全量列表查找**（E11 修复）。
- `focusChunkId` 定位逻辑不动（`chunkId` 精确取 + 页码估算 + 兜底单条）。

### 5.6 列表页改造（`index.vue`）

| 改动 | 具体 |
|---|---|
| 移除 | `KnowledgeDetailDrawer` 引入、`selected`/`detailOpen`/`handleManage`、`handleChangeStatus` 中同步抽屉状态的代码块 |
| 替换 | 「文档」按钮行为 → `openWorkspace(row)` |
| 保留 | 新增/编辑/授权/删除/启停、搜索表单、VxeGrid 列表 |

```ts
function openWorkspace(row: AiKnowledge) {
  void router.push({ path: '/ai/knowledge-documents', query: { knowledgeId: String(row.id) } });
}
```

- 按钮 `v-access:code="['ai:knowledge:document:list']"` 与 `:disabled="!row.canQuery"` 保持不变（入口可见性与工作台端点同码）。
- 行内「授权」仍打开 `KnowledgeGrantsModal`（不变）。

### 5.7 i18n

`packages/foundation/src/i18n/langs/{zh-CN,en-US}/…`（`check-i18n` 校验中文硬编码，页面不得直接写中文）：

| 文件 | 新增 key |
|---|---|
| `pages/system/aiKnowledge.json` | `workspaceTitle`、`tabTitle`（`{name} · 文档` / `{name} · Documents`）、`workspaceNotFound`、`workspaceNoPermission`、`workspaceMissingKnowledge`、`backToList`、`filterKeyword`、`filterStage`、`filterStageAll`、`filterStagePending`、`filterStageProcessing`、`filterStageReady`、`filterStageFailed`、`filterOnlyFailed`、`batchSelected`、`batchReprocess`、`batchRemove`、`batchRemoveConfirm`、`batchResult`、`batchIgnored`、`batchRemoved`、`batchReprocessed`、`uploadQueueTitle`、`uploadQueueTotal`、`uploadQueueSucceeded`、`uploadQueueFailed`、`clearFilter`、`documentsFilterEmpty`、`documentsEmptyAction`、`stagePending`、`stageChunking`、`stageVectorPending`、`stageVectorizing`、`stageReady`、`stageFailed`、`tabDocuments`、`tabReferences`、`tabVerify`、`tabGrants` |

> 不新增 `menu.*` 键（无菜单，D-5′）。删除抽屉后同步清理仅抽屉使用的 key（`detailTitle`、`documentList` 若新页面复用则保留），避免 i18n 冗余。

---

## 6. 测试计划

### 6.1 后端（`tests/MudAdmin.Modules.AiKnowledge.Tests`）

新增 `AiKnowledgeDocumentWorkspaceTests.cs`（复用 `AiKnowledgeCatalogQueryTests` 的 SQLite + `AiKnowledgeAccessGuardFactory` 基建）：

| 用例 | 断言 |
|---|---|
| 文档分页默认 20 条并返回 total | 插 60 条，`pageNum=1` → 20 行 / total 60 |
| 页大小上限 200 | 传 500 → 200 行 |
| 关键字筛选（含前后空白） | 仅返回文件名匹配行；`" 文件1 "` 与 `"文件1"` 等价 |
| 超长关键字被拒 | 65 字符 → `ServiceException`（复用 `AiKnowledgeQueryGuards`） |
| `status`/`vectorSyncStatus` 精确筛选 | 命中数正确 |
| `onlyFailed` 覆盖两个失败维度 | `Status=Failed` 与 `VectorSyncStatus=Failed` 都被命中，且忽略 `status`/`keyword` |
| 无 `QueryBit` 时返回空页 | `total=0, rows=[]`（不抛 403） |
| 工作台摘要计数口径 | 与列表页 `AiKnowledgeVo` 三计数一致（同数据集比对） |
| 工作台对不存在库 / 无 QueryBit 返回 `null` | — |
| 批量空集合 / 超过 100 条被拒 | `ServiceException` |
| 批量去重 | 传 `[5,5,6]` → 只处理 2 条 |
| 批量部分失败返回明细 | 混合存在/不存在 ID → `Succeeded` + `Failures`（含"不存在"原因） |

### 6.2 前端（`views/system/ai-knowledge/__tests__`）

| 用例 | 断言 | 落点 |
|---|---|---|
| 阶段派生（附录 A 全表，参数化） | 每组合输出唯一 Tag key 与颜色 | `helpers.test.ts` |
| 批量候选过滤 | `Ready`/`Failed` 之外的行被排除 | `helpers.test.ts` |
| 页面空态矩阵 | 缺 `knowledgeId` / 非数字 / 无权限 → 对应空态且**请求数为 0**；`workspace=null` → 不存在空态 | `documents-page.test.ts` |
| 标题拼接 | `knowledge.name='测试知识库'` → `setTabTitle` 收到 `测试知识库 · 文档`（字符串，非 ComputedRef） | `documents-page.test.ts` |
| 停用提示 | `status='1'` → 常驻停用 Alert | `documents-page.test.ts` |
| 上传队列 | 串行顺序、失败保留可重试、疑似重复放弃入队、失败不触发刷新回调 | `use-document-upload.test.ts` |
| 召回页签权限显隐（迁移自抽屉用例） | 有 `canPreview` 展示召回；仅 chat 时不展示；两者都无 → 空态 | `verify-panel.test.ts` |
| 引用定位（迁移并强化） | `openCitationSource` 以 `documentId`+`fileName` 打开分段；无读权限不打开 | `verify-panel.test.ts` |
| 分段抽屉 props | `documentId` 驱动请求、`focusChunkId` 定位 | `knowledge-chunks-drawer.test.ts` |

> **刻意不写单测**：摘要轮询（`setInterval` + `visibilitychange` + 计数签名比较）由 §8.1 验收项 8 手工覆盖——给定时器 + happy-dom 可见性造假写用例，成本高于收益，且易写成"测实现细节"的脆弱测试。
> 表格筛选/批量按钮的交互同理归入验收（`VxeGrid` 挂载需要整套 `vxe-table` 运行时，等价于端到端）。

### 6.3 门禁（收尾必跑）

```powershell
# 后端（backend/ 下）
$env:MUDADMIN_CONTRACT_UPDATE=1; dotnet test tests/MudAdmin.ContractTests   # 重生成基线后取消该变量再跑一次
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.AiKnowledge.Tests

# 前端（frontend/ 下）
pnpm lint        # 含 check-api-drift（校验 openapi 基线）与 check-i18n
pnpm typecheck
pnpm test:unit
```

---

## 7. 里程碑与任务拆解

| 批次 | 内容 | 交付物 | 预估 |
|---|---|---|---|
| **B1 后端能力** | 文档分页/筛选、工作台摘要、批量命令与端点、计数口径共享函数 | 端点可用 + 后端单测 + **契约基线已重生成** | 1.5 天 |
| **B2 路由与骨架** | 静态隐藏路由 + `documents.vue` 骨架（空态矩阵 / 标题 / 摘要轮询） | 点「文档」能开 tab 并显示库名与计数 | 0.5 天 |
| **B3 文档面板** | 筛选、`VxeGrid` 服务端分页、列合并、批量、上传队列（composable）、阶段派生 | 文档 Tab 完整可用 | 2 天 |
| **B4 三面板 + 下线抽屉** | 引用 / 自验 / 授权平移；分段抽屉解耦；`index.vue` 入口改造；删除抽屉与旧测试；i18n | 抽屉彻底移除 | 1.5 天 |
| **B5 门禁与验收** | 契约基线复核、前后端测试补齐、性能抽测、验收记录 | 全绿 + 基线 diff 审查记录 | 1 天 |

> 依赖顺序：B1（含基线重生成，否则 B3 的 `pnpm lint` 会红）→ B2 → B3/B4（可并行）→ B5。

---

## 8. 验收标准

### 8.1 功能

1. 列表点「文档」→ 新增标签页，标题 `测试知识库 · 文档`；再点同一库 → 激活原 tab，不新增。
2. 同时打开 3 个不同库 → 3 个 tab，标题各不相同，切换后文档列表互不串。
3. 刷新浏览器 → tab 恢复，标题仍为 `{库名} · 文档`（字符串持久化），页面重新加载。
4. 页内切换「文档/引用/自验/授权」→ **不产生新 tab**，不改变 URL。
5. 文档筛选 + 翻页 → **不产生新 tab**。
6. 输入关键字 / 选择阶段 → 服务端返回命中结果；「仅看失败」同时命中解析失败与向量失败。
7. 多选 3 条 → 批量重新索引返回「成功 3 条」；混入 1 条不存在 ID → 返回明细失败原因。
8. 上传完成后文档出现在当前页，顶部计数在 5s 内更新（无需手动刷新）。
9. 停用库进入工作台 → 常驻停用提示，自验入口按现有门禁置灰。
10. 无 `ai:knowledge:document:list` 的账号 → 列表页无「文档」按钮；直连 URL → 无权限空态，控制台无 403 请求。
11. **翻到第 3 页时用召回结果「看出处」→ 仍能打开该段所在分段抽屉并高亮**（不依赖当前页）。
12. 侧栏在文档工作台 tab 上仍高亮「AI 知识库」。

### 8.2 性能

| 指标 | 目标 |
|---|---|
| 单库 2000 份文档，分页接口 P95 | < 300ms（本机 MySQL） |
| 工作台摘要（SQL 分组聚合） | < 50ms |
| 表格首屏渲染 | < 100ms（单页 20 行） |
| 轮询负载 | 每 5s 仅 1 次轻量摘要请求；`syncing=0` 或页面隐藏时 0 请求 |
| 5 个文档 tab 并行 | 内存与交互无明显劣化（不缓存、切走卸载） |

### 8.3 门禁

`ArchTests`、`ContractTests`（基线已审查）、`UnitTests`、`Modules.AiKnowledge.Tests`、`pnpm lint`（含 `check-api-drift`）、`pnpm typecheck`、`pnpm test:unit` 全绿；`knowledge-detail-drawer.vue` 及其测试已删除且无残留引用；**种子数据零改动**（`git diff` 不含 `InstallSeed*.cs`）。

---

## 9. 风险与对策

| 编号 | 风险 | 影响 | 对策 |
|---|---|---|---|
| R-1 | 把筛选/页内 Tab 写进 URL 导致 tab 爆炸 | 严重 | 硬约束 H-1；Code Review 专项检查 `router.push` 参数 |
| R-2 | `setTabTitle` 传 `ComputedRef` → 持久化后标题损坏 | 中 | 硬约束 H-4：只传字符串；用例断言入参类型 |
| R-3 | ~~隐藏路由无 `active_menu` → 侧栏无高亮~~ | — | **已消除**：静态路由 `meta.activePath` 直接表达（D-5′） |
| R-4 | 契约基线重生成夹带无关变更 | 中 | 按 §4.4「预期基线 diff 清单」逐项核对；`permissions` 的 `codes` 必须不变（只允许 `actions` +3） |
| R-5 | 摘要计数与列表页计数口径不一致 | 中 | 抽 `AiKnowledgeDocumentCounts` 纯函数，三处共用 + 单测锁定（D-7） |
| R-6 | 批量删除部分成功造成用户误以为全成功 | 中 | 明确「部分成功」语义 + 失败明细弹窗；不做静默吞错 |
| R-7 | 只有 `document:list` 的账号在首屏打 403 日志 | 低 | 工作台端点同码 + 前端 `hasAccessByCodes` 预判不发请求 |
| R-8 | 移除抽屉导致引用/自验/授权入口短暂缺失 | 中 | B4 与入口切换同一提交完成（未发布，无需灰度） |
| **R-9** | 分页后引用定位失效（E11） | 中 | D-10：分段抽屉改 `documentId + fileName`，引用直接透传，禁止再依赖当前页列表 |
| **R-10** | 批量命令误标 `ITransactionalCommand` 导致整批回滚 | 高 | D-8 + §4.3.3 中毒说明；用例断言"部分成功"确实落库 |

---

## 10. 附录

### A. 处理阶段派生表（`helpers.ts` 的 `documentStageOf`）

| `status` | `vectorSyncStatus` | 展示 | 颜色 | i18n key |
|---|---|---|---|---|
| `Failed` | 任意 | 解析失败 | 红 | `stageFailed` |
| 任意 | `Failed` | 向量化失败 | 红 | `stageFailed` |
| `Ready` | `Synced` | 可召回 | 绿 | `stageReady` |
| `Ready` | `Syncing` | 向量化中 | 蓝 | `stageVectorizing` |
| `Ready` | `Pending` / 其他 | 待向量化 | 蓝 | `stageVectorPending` |
| `Processing` | 任意非失败 | 分段中 | 蓝 | `stageChunking` |
| `Pending` | 任意非失败 | 待处理 | 默认灰 | `stagePending` |
| 其他 | 其他 | 待处理 | 默认灰 | `stagePending` |

> 优先级：`Failed`（任一维度）> `Ready+Synced` > `Ready+向量中` > `Processing` > `Pending`。
> **注意**：该表只用于**展示**；计数口径（D-7）仍是三项独立统计，二者不互推。

### B. 前后端字段映射（`Fn` 表示前端派生，不落库）

| 前端展示 | 来源 | 备注 |
|---|---|---|
| 文件名 / 第 N 代 / 失败原因 | `fileName` / `indexGeneration` / `lastError`、`vectorSyncError` | 副行合并展示 |
| 处理阶段 | `status` + `vectorSyncStatus` | 前端派生（附录 A） |
| 分段 / 大小 / 索引时间 / 重试 | `chunkCount` / `fileSize` / `indexedAt` / `attempts` | 直出 |
| 顶部计数 | `workspace.{documentCount, readyDocumentCount, failedDocumentCount, syncingDocumentCount}` | 与列表页同源（D-7） |

### C. 实施记录（v2.0 已交付）

| 批次 | 交付 | 说明 |
|---|---|---|
| B1 后端 | `GetAiKnowledgeDocumentsQuery` 改分页 + 关键词/状态/仅失败；`GetAiKnowledgeWorkspaceQuery` + `GET {id}/workspace`（SQL 分组聚合）；`BatchReprocess` / `BatchRemove` 命令与端点；`AiKnowledgeDocumentCounts` 四处共用（列表页 / 业务端目录 / 业务端详情 / 工作台） | `AiKnowledgeDocumentWorkspaceTests` 16 例全绿 |
| B1 门禁 | `permissions.baseline.json`（action +3，codes 不变）、`openapi.baseline.json`（operation +3、查询参数 +8，基线不含 schema）已重生成并复核；关闭 `MUDADMIN_CONTRACT_UPDATE` 后复跑 140 例全绿 | 种子数据零改动 |
| B2 前端 | 静态隐藏路由 `ai-knowledge-documents.ts`（`activePath` + `keepAlive:false`）；`documents.vue`（空态矩阵 / 字符串标题 / 摘要轮询 / 可见性暂停 / `syncing=0` 停止轮询 / 轮询静默不打开首屏 Spin） | 标题用例断言"字符串入参" |
| B3 前端 | `documents-panel.vue`（阶段单选筛选 + `VxeGrid` 服务端分页 + 勾选批量 + 行操作 + 分段抽屉 + 上传批次统计 + 空态上传入口 + 翻页清空勾选）、`use-document-upload.ts`、`helpers.documentStageOf` / `pickReprocessableDocuments` | 列 = 勾选列 + 6 个数据列 + 操作列 |
| B4 前端 | `references-panel.vue` / `verify-panel.vue` / `grants-panel.vue`；`knowledge-chunks-drawer.vue` 改 `documentId + fileName`；`index.vue` 改跳转；删除抽屉与其用例；i18n zh/en 同步（新增 4 键：上传批次 3 + 分段抽屉无文件名标题 1；删除 12 个抽屉专用键） | 引用定位不再依赖当前页 |
| 复核修订 | ① 轮询改为静默取数（原实现每 5s 打开整页 Spin）；② 上传队列补「总数 / 成功 / 失败」统计；③ 空态补「上传文档」按钮；④ 翻页清空勾选（防跨页误删）；⑤ 业务端目录列表计数改用共享口径；⑥ 补 `vectorSyncStatus` 精确筛选用例；⑦ 清理 12 个抽屉遗留 i18n 键；⑧ 补齐 Tabs / Spin 高度链（`VxeGrid height:auto` 依赖）；⑨ 授权保存后刷新只读摘要；⑩ 召回引用无文件名时的分段抽屉标题兜底 | 需求说明 06 的 FR-1/FR-2/FR-6/FR-8 表述同步 |
| 门禁结果 | 后端：ArchTests 89 / ContractTests 140 / UnitTests 1579 / Modules.AiKnowledge.Tests 297 / Modules.Demo 27 / Modules.Workflow 974 / 离线 IntegrationTests 309 —— 全绿；前端：`lint`（0 error，含 `check-api-drift`、`check-i18n`）/ `typecheck` / `test:unit`（含 34 个 ai-knowledge 用例）—— 全绿 | — |

### D. 实施检查清单

- [x] `GetAiKnowledgeDocumentsQuery` 改分页/筛选（关键词走 `AiKnowledgeQueryGuards`），删除 `IReadOnlyList` 旧路径
- [x] 新增 `GetAiKnowledgeWorkspaceQuery` + 端点（权限 `ai:knowledge:document:list`，SQL 分组聚合）
- [x] 新增批量命令 ×2 + 端点 ×2（去重、上限 100、**非事务根**、部分成功语义）
- [x] 抽 `AiKnowledgeDocumentCounts` 并替换列表页 / 业务端详情 / 工作台三处计数
- [x] `permissions.baseline.json` 与 `openapi.baseline.json` 重生成并核对 diff（D-6′）
- [x] 前端静态隐藏路由 `ai-knowledge-documents.ts`（`activePath` + `keepAlive:false`）
- [x] `documents.vue` 骨架（空态矩阵 / 标题字符串 / 摘要轮询 / 可见性暂停 / `syncing=0` 停止）
- [x] `documents-panel.vue`（筛选 / `VxeGrid` 服务端分页 / 列合并 / 批量 / 上传入口）
- [x] `use-document-upload.ts` 抽串行队列（可单测）
- [x] `references-panel.vue` / `verify-panel.vue` / `grants-panel.vue`
- [x] `knowledge-chunks-drawer.vue` props 改 `documentId + fileName`，两处调用同步
- [x] `index.vue` 入口跳转 + 移除抽屉相关状态
- [x] `helpers.ts` 加 `documentStageOf` / `pickReprocessableDocuments`，删抽屉专用文案/计数函数
- [x] 删除 `knowledge-detail-drawer.vue` 与对应测试，用例迁移
- [x] i18n zh-CN / en-US 同步补齐，并清理 12 个抽屉遗留键
- [x] 轮询静默（不打开首屏 Spin），首次加载不再触发面板二次取数
- [x] 上传队列展示批次总数 / 成功数 / 失败列表，空态提供「上传文档」入口
- [x] 翻页清空勾选，避免跨页残留导致批量误操作
- [x] `Tabs` / `Spin` 高度链补齐，`VxeGrid`（`height:'auto'`）在 Tab 内正常撑满
- [x] 授权弹窗保存后刷新只读摘要；召回引用无文件名时分段抽屉标题兜底
- [x] 业务端目录列表计数改用 `AiKnowledgeDocumentCounts`（不再手写 `Count`）
- [x] `AiKnowledgeDocumentWorkspaceTests` 补 `vectorSyncStatus` 精确筛选用例
- [x] `docs/需求说明-06-AI知识库.md` 同步（FR-1 / FR-2.5 / FR-2.11~2.14 / FR-6.5 / FR-8.4 / 附录 A）
- [x] 全量门禁执行并记录结果（含关闭 `MUDADMIN_CONTRACT_UPDATE` 后的复跑）
