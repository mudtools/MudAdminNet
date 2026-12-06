# 文档分享功能缺陷修复与能力完善方案（PRD · 技术方案）

## 0. 文档信息

| 项 | 内容 |
|---|---|
| 文档名称 | 文档分享（匿名外链）功能缺陷修复与能力完善方案 |
| 版本 | v1.1（核验修订版） |
| 日期 | 2026-12-05 |
| 状态 | 已实施：FR-1~FR-7 全部落地，后端 Arch/Contract/模块测试与前端 lint/typecheck/test:unit 全绿 |
| 角色 | 产品经理 + 系统架构师 + 高级开发 + 测试 |
| 适用代码 | `backend/modules/MudAdmin.Modules.DocumentLibrary`、`frontend/admin/src/views/document`、`frontend/home/src/views/document`、`frontend/app/src/views/documents`、`frontend/packages/documents`、`frontend/packages/foundation` |
| 硬约束 | 遵守 `backend/AGENTS.md`（分层、CQRS、模块范式）、根目录 `AGENTS.md`（种子数据单一来源、配置 manifest、中文注释与文案、门禁全绿）；项目未发布，允许破坏式调整，不保留兼容层；**权限码冻结**，本方案不新增权限码 |

### 0.1 v1.1 修订摘要

| 编号 | 修订 | 原因 |
|---|---|---|
| R-1 | 重写 D3/S1 的定性：接口本身受 `document:share:list` 保护，"仅查看权限用户"无法进入页面；真实暴露面是**持有分享列表功能权限、但对文档仅有 View 可见性的角色** | 原方案遗漏了 `[RequirePermission("document:share:list")]`，把问题放大 |
| R-2 | 删除虚构的"分享管理员（部门范围）"角色；列表定位明确为"当前用户具备文档级 Share 动作的分享" | 原 §3.1/U2 与 FR-3 的 Share 动作过滤互相矛盾（Share 是写动作，不叠加部门数据范围） |
| R-3 | FR-1 自选模式补充前置条件：必须同时具备 `document:list`（文档选择与策略读取均依赖该权限） | `/document/list` 与 `/document/policy` 都要求 `document:list` |
| R-4 | FR-2 不再给业务端新增 `VITE_SHARE_BASE_URL`，复用既有 `VITE_BIZ_ADMIN_ENTRY_URL`；APP 沿用既有 `VITE_SHARE_BASE_URL` | 避免重复配置键；业务端已有管理端入口地址 |
| R-5 | 删除 FR-4 的 `CanManage` 可选字段 | FR-3 收敛后列表行必然可操作，新增字段无消费者，属冗余契约面 |
| R-6 | 新增"业务端/APP 只能创建、不能撤销"的生命周期缺口说明，并明确本期决策 | 原方案未覆盖"谁能在业务端撤销分享" |
| R-7 | 移除人日估算，改为阶段/依赖/产出 | 交付节奏由团队排期决定，文档只约束实施顺序与门禁 |
| R-8 | 测试计划细化为可执行文件与用例名，并补齐自选模式、基址解析、权限缺口用例 | 原测试计划无法直接落地 |

---

## 1. 背景与问题陈述

文档分享提供"生成匿名外链（即分享链接），任何人持链接在有效期内访问文档"的能力。原审查指出该功能存在**入口级产品断层**与若干缺陷、漏洞。经逐条代码核验，确认的问题如下（核验明细见 §2）：

1. **核心主诉（成立）**：用户进入独立菜单「文档中心 → 分享管理」后，页面只能"查看/续期/取消/删除"已有分享，**没有"新建分享"入口**。真正的创建入口藏在「文档管理列表」的卡片/行/批量操作里。
2. **跨端链接失效（成立）**：业务端与 APP 生成的分享链接分别拼为 `/biz/s/{code}`、`/m/s/{code}`，但匿名落地页 `/s/:code` **只在管理端注册**，仓库内无部署重写证据。
3. **分享记录越权可见（部分成立）**：分享列表接口受 `document:share:list` 功能权限保护，普通"仅查看用户"无法进入；真实风险是**持有该功能权限、但仅通过 View/部门数据范围看到文档的角色**可以读取并复制他人分享的完整分享码。
4. **体验/一致性缺陷（成立）**：行内操作按钮只按全局功能码显示、续期有效期上限硬编码 365、空态无引导。
5. **测试缺口（成立）**：后端核心安全单测充分；前端分享管理页仅 3 个用例，关键交互与权限场景未覆盖。

---

## 2. 核验结论（代码级）

### 2.1 缺陷台账核验

| 原编号 | 结论 | 核验依据 | 修订后定性 |
|---|---|---|---|
| D1 / F1 分享管理页无新建入口 | **成立** | `frontend/admin/src/views/document/share/index.vue` 工具栏（改造前 254-258）只有标题文字；种子 `DocumentLibraryInstallSeedContributor.cs:87-88` 分享菜单、`:127-129` 仅 cancel/remove/renew 三个按钮；创建权限 `document:document:share` 挂在文档列表菜单 `:115` | P0 产品断层，按 FR-1 修复 |
| D2 / F2 跨端链接打不开 | **成立** | 落地页仅 `frontend/admin/src/router/routes/external/document-share.ts:14` 注册 `/s/:code`；`frontend/home/src/views/document/components/document-share-modal.vue:74-77` 用 `BASE_URL`（生产 `/biz/`）；`frontend/app/src/config.ts:85-89` 回退 `/m/`；home/app 均无 public-share 路由 | P0，按 FR-2 修复 |
| D3 / S1 越权可见 | **部分成立** | `DocumentController.cs:270-275` 有 `[RequirePermission("document:share:list")]`，仅查看用户无法访问接口；`DocumentQueryHandlers.cs:291` 用 `DocumentActions.View` 取可见集、`:319` 返回完整 `ShareCode`；`DocumentRepositories.cs:282-319` `PageVisibleAsync` 无创建人过滤 | P1，按 FR-3 收敛可见性；需在文档中明确"前置功能权限" |
| D4 / F3 行内按钮不按行级权限 | **成立** | `share/index.vue:55-58` 仅按功能码；`share/index.vue:301-330` 行内按钮无行级判断；`DocumentShareVo` 无行级动作字段（`DocumentDtos.cs:112-132`） | P1，随 FR-3 消解，不新增字段 |
| D5 / F4 续期上限硬编码 365 | **成立** | `share/index.vue` 改造前 L353 `:max="365"`（原文行号 315 已过期） | P2，按 FR-5 修复 |
| D6 / F5 空态无引导 | **成立** | `share/index.vue:253-334` 的 `VxeGrid` 无 `#empty` 插槽 | P2，按 FR-6 修复 |
| D7 前端测试偏薄 | **成立** | `share/__tests__/index.test.ts` 仅 3 个用例 | 按 §11 补齐 |

### 2.2 方案层面补充发现

| 编号 | 发现 | 影响 | 修订 |
|---|---|---|---|
| E1 | 原 §3.1 的"分享管理员（本部门有 Share 权限的文档）"与 FR-3 矛盾：`ApplyVisibilityAsync` 对写动作（Share）**不叠加部门数据范围**（`DocumentAccessChecker.cs:62-68`） | 角色与实现不一致，验收无法判定 | 删除"部门分享管理员"角色；列表定位为"具备文档级 Share 动作的分享"；部门级审计另立需求 |
| E2 | FR-1 自选模式依赖 `documentList` 与 `documentPolicy`，两者都要求 `document:list`（`DocumentController.cs:36-52`） | 只授予分享管理菜单的角色进入页面后无法选文档、也读不到有效期策略 | FR-1 明确前置权限矩阵；角色授权必须同时给 `document:list` |
| E3 | 业务端已有 `VITE_BIZ_ADMIN_ENTRY_URL`（默认 `/admin/`，`home/src/config.ts:32-37`），原 FR-2 又新增 `VITE_SHARE_BASE_URL` | 重复配置键、部署时两处易漂移 | 业务端复用 `VITE_BIZ_ADMIN_ENTRY_URL`；APP 沿用已有 `VITE_SHARE_BASE_URL` |
| E4 | 业务端/APP 只有创建分享，没有撤销/续期入口；分享管理菜单只属于管理端域 | 业务用户误建分享后无法自行撤销，生命周期不闭环 | 本期定位为"治理动作集中管理端"，并在 §5.3 明确决策与风险；后续迭代再评估"我的分享" |
| E5 | `documentPolicy` 在文档列表、编辑弹窗、分享弹窗各自请求一次；分享管理页新增续期上限读取会再多一次 | 轻度重复请求，非阻塞 | 本期允许各自请求（策略接口轻量、可缓存于 HTTP 层），不引入新组合式函数，避免为一次性需求造抽象 |
| E6 | FR-3 收敛后，非所有者且 Share 授权被收回的创建人将看不到自己历史的分享 | 属预期：写命令同样会被 `DocumentActions.Share` 拒绝，显示反而产生"能看不能管" | 文档明确该语义，不做 `CreateBy` 例外 |
| E7 | 后端越权可见用例可在现有 SQLite 测试基座落地（`DocumentTestDatabase` + 真实 `DocumentAccessChecker`），无需 Docker | 原计划未说明可执行路径 | §11.1 给出可落地的处理器级用例 |

### 2.3 必要性与最优性结论

- **必要性**：成立。D1 是主诉级入口断层；D2 会导致跨端分享"生成即失效"；D3 在特定授权组合下泄露完整分享码。三者都必须修。
- **最优性**：总体方向（复用创建弹窗、复用文档级 Share 动作、统一落地页到管理端）优于"各端自持落地页"和"后端返回完整链接"（对比见 §7.5）。原方案的三处非最优已按 R-2/R-4/R-5 修订。
- **业务闭环**：管理端"查看 + 新建 + 续期 + 取消 + 删除"闭环；业务端/APP 本期只保留"创建 + 复制"，撤销由治理角色在管理端完成（决策与风险见 §5.3、§13）。

---

## 3. 目标与范围

### 3.1 目标（可度量）

| 目标 | 度量口径 |
|---|---|
| G1 入口闭合 | 在「分享管理」页可一站式完成"查看 + 新建"；具备 `document:document:share` 与 `document:list` 的用户从该页 0 次跳转即可发起分享 |
| G2 跨端可用 | 管理端 / 业务端 / APP 生成的分享链接在目标环境均可打开管理端匿名落地页 |
| G3 权限收敛 | 分享管理列表只展示当前用户具备文档级 `Share` 动作的分享；仅 View 可见者不返回记录、不可复制完整分享码 |
| G4 一致性 | 创建与续期的有效期口径统一取自 `documentPolicy` |
| G5 覆盖率 | 新增后端列表可见性用例；前端分享管理页 / 创建弹窗关键交互用例补齐；三端基址解析有纯函数用例 |

### 3.2 范围内（In Scope）

- 分享管理页新增「新建分享」入口，支持在本页选择文档并创建。
- 分享链接的落地页基址在三端统一指向管理端匿名落地页基址。
- 分享列表可见性收敛为文档级 `Share` 动作。
- 行内操作按钮与行级能力对齐（通过列表口径收敛实现，不新增字段）。
- 续期有效期上限读取 `documentPolicy`。
- 分享管理页空态引导。
- 对应前后端单元 / 集成测试补齐。

### 3.3 范围外（Out of Scope）

- 匿名落地页视觉改版、Office 预览引擎替换。
- 自定义短链、二维码、访问地理报表。
- 提取码"错误次数"独立限流（风险项，见 §13）。
- 分享对象的再分享 / 转发链。
- 业务端 / APP 的"我的分享"管理页（见 §5.3 决策）。

---

## 4. 用户角色与核心场景

### 4.1 角色（修订）

| 角色 | 说明 | 关键权限 |
|---|---|---|
| 文档所有者 | 自己上传的文档 | 文档级全动作（`OwnerId == userId`） |
| 被授权的协作者 | 被授予文档级 `Share` 动作 | `document:document:share` + 文档级 Share 授权 |
| 仅查看用户 | 对文档仅有 View/Download | **看不到分享管理菜单**；即使被误授菜单，列表也返回空 |
| 分享治理角色 | 管理端被授予分享菜单（list/cancel/remove/renew）的运营/审计角色 | 功能码 + 对目标文档的文档级 Share 授权（或为所有者） |
| 外部访问者 | 匿名，无账号 | 通过 `/admin/s/:code` 访问 |
| 超管 | 全量可见 | `IsSuperAdmin` |

> 说明：文档级 `Share` 是**写动作**，`ApplyVisibilityAsync` 对其只返回"所有者 + 显式 Share 授权"，不叠加部门数据范围。因此"部门内所有分享"的审计视图不在本列表职责内，需单独立项。

### 4.2 核心场景（用户故事）

- **U1 首次创建**：具备权限的用户进入「分享管理」→ 空态引导 →「新建分享」→ 在弹窗内选择文档 → 填写有效期/次数/提取码 → 得到链接并复制。
- **U2 管理**：所有者或 Share 协作者查看自己可管理的分享 → 续期 / 取消（Active）/ 删除。
- **U3 外部访问**：外部访问者打开三端任一渠道复制的分享链接 → 管理端落地页校验状态与提取码 → 预览 / 下载。
- **U4 跨端分享**：业务端/APP 用户创建分享 → 复制链接 → 链接指向管理端可用落地页。

---

## 5. 现状逻辑链与决策

### 5.1 现状链路（摘要）

```
创建：文档列表(卡片/行/批量) → document-share-modal.vue → POST /document/share
管理：文档中心/分享管理 share/index.vue → GET /document/share/list
      → 续期 POST /document/share/{id}/renew / 取消 PUT .../cancel / 删除 DELETE ...
访问：/admin/s/:code → public-share/index.vue
      → POST /document/public/share/resolve → POST /document/public/share/content
```

### 5.2 权限前置矩阵（新增）

| 能力 | 功能权限 | 文档级权限 |
|---|---|---|
| 打开分享管理页 | `document:share:list` | — |
| 选择文档（自选模式） | `document:list` | 文档级 `Share`（列表 `allowedActions` 过滤） |
| 读取有效期策略 | `document:list` | — |
| 创建分享 | `document:document:share` | `Share` |
| 续期 / 取消 / 删除 | `document:share:renew/cancel/remove` | `Share` |
| 查看列表记录 | `document:share:list` | 列表口径按文档级 `Share` 过滤 |

> 授权角色时，分享治理角色必须同时具备 `document:list` 与 `document:share:*`，否则自选模式与策略读取会 403。

### 5.3 业务端/APP 生命周期决策（新增）

- **现状**：业务端 `document-browser.vue` 与 APP `DocumentDetailView.vue` 只提供"创建分享 + 复制链接"，无撤销入口；分享管理菜单仅存在于管理端域。
- **本期决策**：分享的续期/取消/删除是治理动作，统一收敛到管理端分享管理页；业务端/APP 仅负责创建与传播。
- **理由**：业务端引入完整分享管理页会重复管理端页面与权限模型，收益低于成本；且 `document:share:*` 属管理型功能码，当前只挂在管理端菜单。
- **风险与后续**：业务用户误建分享需联系管理员撤销（见 §13 R6）。若产品要求自助撤销，下一迭代在业务端新增"我的分享"（列表口径建议 `CreateBy == 当前用户`，与本文列表口径解耦）。

---

## 6. 需求详情（FR）

### FR-1 分享管理页新增「新建分享」入口（P0）

**描述**：在「分享管理」页顶部工具栏标题右侧新增「新建分享」按钮；点击打开创建弹窗的**自选模式**：先在弹窗内选择文档，再填写参数，最后得到链接。

**交互规则**：
- 按钮显示条件：`hasAccessByCodes(['document:document:share'])`（复用现有创建权限码，不新增权限码/种子按钮）。
- 弹窗双模式：
  - **预置模式**：文档列表传入 `documents`，直接进入参数步骤（现有行为不变）。
  - **自选模式**：分享管理页传入空数据，先展示"选择文档"步骤。
- 文档选择步骤：
  - 调用 `documentList({ pageNum, pageSize, keyword, status: 'Published' })`；
  - 仅保留 `allowedActions?.includes('share')` 的行（后端逐行裁决，前端不重复推断状态）；
  - 支持关键字搜索、分页、当前页全选、跨页保留选择（`Map<id, DocumentItem>`）；
  - 未选中任何文档时"下一步"禁用。
- 参数步骤：有效期（天，≤ policy 上限）、最大访问次数（可空）、提取码（可空）；文案沿用"分享链接仅含高熵分享码；提取码通过 POST Body 提交"。
- 结果步骤：逐条展示"文档名：链接"与复制按钮；失败项红字列出；提示"关闭后可在分享管理中查看"。
- 关闭弹窗后刷新列表（列表口径已按 Share 收敛）。

**前置条件**：用户需同时具备 `document:list`（文档选择与策略读取）与 `document:document:share`。

**异常/边界**：
- 批量上限沿用后端 `BatchOperationMaxCount`，超限前端提示；
- 创建部分失败用 `Promise.allSettled` 聚合（沿用现状）；
- 文档列表请求失败时保留弹窗并提示重试，不静默空列表。

**验收要点**：有权限用户在本页完成"选文档 → 填参数 → 复制链接"闭环；无 `document:document:share` 时按钮不显示。

### FR-2 跨端分享落地页统一（P0）

**描述**：管理端、业务端、APP 生成的分享链接统一指向管理端匿名落地页 `/admin/s/:code`（管理端复制出的为根相对路径，业务端/APP 复制出的为绝对地址）。

**实现口径**：

| 端 | 基址来源 | 生产默认 | 开发默认 | 处理 |
|---|---|---|---|---|
| 管理端 | `import.meta.env.VITE_BASE` | `/admin/` | `/` | 现状已正确，不改 |
| 业务端 | 既有 `VITE_BIZ_ADMIN_ENTRY_URL` | `/admin/` | `http://localhost:5666/` | 相对地址按 `window.location.origin` 解析为绝对地址后拼 `s/{code}` |
| APP（H5） | 既有 `VITE_SHARE_BASE_URL` | 未注入时回退 `/admin/` | 注入 `http://localhost:5666/` | `resolveShareBaseUrl` 回退值由 `/m/` 改为 `/admin/` |
| APP（原生） | `VITE_SHARE_BASE_URL` | 构建注入完整 HTTPS | 注入完整 HTTPS | 未注入时按 API 域名推导 `/admin/`；相对地址直接报错 |

**部署要求**：管理端静态站点对外可达；`VITE_BIZ_ADMIN_ENTRY_URL` / `VITE_SHARE_BASE_URL` 与实际部署一致。业务端 dev 环境改为绝对管理端地址，解决 5667 → 5666 的跨端口链接失效。

**不采纳的备选**：见 §7.5。

### FR-3 分享记录可见性收敛（P1）

**描述**：分享管理列表只展示"当前用户具备文档级 `Share` 动作"的文档对应的分享记录。

**规则**：
- `GetSharePageQueryHandler` 的可见性来源由 `ApplyVisibilityAsync(user, DocumentActions.View)` 改为 `ApplyVisibilityAsync(user, DocumentActions.Share)`。
- 写动作分支返回 `OwnerId == userId || 授予的 Share 资源`，与"创建分享需 Share 权限"口径一致；不叠加部门数据范围。
- 超管仍全量可见（`ApplyVisibilityAsync` 已内置短路）。
- 列表出现的记录因此天然可"续期/取消/删除"，D4 同步消解。
- 语义明确：列表不是部门审计视图；非所有者且 Share 授权被收回的创建人看不到历史分享（写命令同样会被拒绝）。

**影响**：无表结构、无接口签名变化；仓储 `PageVisibleAsync` 入参语义不变（"可见文档 ID 集"）。

### FR-4 行级操作可用性对齐（P1，已随 FR-3 消解）

**结论**：FR-3 收敛后，列表中每一行都满足文档级 Share 动作，按钮显示即合法。**不再新增 `DocumentShareVo.CanManage` 字段**。若未来列表口径放宽（如新增审计视图），必须同时引入行级能力字段并更新契约基线，届时另行评审。

### FR-5 续期有效期上限读取策略（P2）

**描述**：续期弹窗的有效期上限读取 `documentPolicy().shareMaxExpireDays`，默认天数读取 `shareDefaultExpireDays`。

**做法**：
- 分享管理页 `onMounted` 请求一次 `documentPolicy` 并缓存到页面状态；
- 续期弹窗打开时重置为 `shareDefaultExpireDays`；
- 前端对 `> maxDays` 做提示拦截，后端继续以 `DocumentLibraryOptions.ShareMaxExpireDays` 兜底；
- 策略请求失败时回退 365/7，不阻塞续期。

### FR-6 空态与引导（P2）

**描述**：分享列表为空时展示"暂无分享记录，去创建第一个分享吧" + 「新建分享」按钮（复用 FR-1 入口与同一权限判断）。

### FR-7 测试补齐（横向）

见 §11。

---

## 7. 技术方案（架构设计）

### 7.1 总体原则与复用

- **单一创建逻辑来源**：改造现有 `document-share-modal.vue` 为"自选/预置"双模弹窗，文档列表页与分享管理页共用，不复制创建逻辑。
- **复用既有权限裁决**：不新增权限码、不新增动作位；可见性收敛复用 `DocumentActions.Share`。
- **后端最小改动**：仅调整 `GetSharePageQueryHandler` 的可见性 action 参数；读模型仍在模块 `ReadModels`。
- **跨端基址配置化**：共享包 `buildShareUrl` 保持纯函数；基址由各端配置注入并在业务端解析为绝对地址。
- **不造抽象**：不为一次性文档选择新增通用选择器组件；选择视图内聚在分享弹窗内，避免与文档列表页的卡片/表格状态耦合。

### 7.2 后端改造

| 文件 | 改动 | 说明 |
|---|---|---|
| `modules/MudAdmin.Modules.DocumentLibrary/ReadModels/DocumentQueryHandlers.cs` | `GetSharePageQueryHandler.Handle` 中 `ApplyVisibilityAsync(user, DocumentActions.View)` → `ApplyVisibilityAsync(user, DocumentActions.Share)`（L291） | 可见性收敛，D3 |
| `modules/MudAdmin.Modules.DocumentLibrary/Dtos/DocumentDtos.cs` | 不改 | 不新增 `CanManage`，契约面不变 |
| `modules/MudAdmin.Modules.DocumentLibrary/Persistence/DocumentRepositories.cs` | 不改 | `PageVisibleAsync` 入参仍是"可见文档 ID 集" |
| `modules/MudAdmin.Modules.DocumentLibrary/Application/Validators/DocumentValidators.cs` | 不改 | 列表查询无新增入参 |

> 校验：`DocumentAccessChecker.cs:62-68` 的写动作分支不叠加数据范围；`:167-189` `BuildActions` 的 `Share = (privileged || hasShare) && published` 与创建口径一致。

### 7.3 管理端（admin）改造

| 文件 | 改动 |
|---|---|
| `views/document/share/index.vue` | ① 工具栏新增「新建分享」按钮（权限 `document:document:share`），通过 `useVbenModal({ connectedComponent: documentShareModal, onClosed })` 打开弹窗并 `setData({})`；② 续期上限改为 `documentPolicy().shareMaxExpireDays`（FR-5）；③ `VxeGrid` 增加 `#empty` 空态插槽 + 新建按钮（FR-6）；④ 弹窗关闭后刷新列表 |
| `views/document/list/document-share-modal.vue` | 改造为双模：`documents` 为空时进入选择步骤（新增 `documentList` 分页查询、关键字搜索、当前页全选、跨页 `Map` 选择、`allowedActions.includes('share')` 过滤），确认后进入参数步骤；预置模式行为不变；结果步骤保持"逐条链接 + 复制 + 失败红字" |
| `views/document/list/index.vue` | 无需改（继续 `setData({ documents })` 预置模式） |
| `packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/document/share.json` | 新增新建入口、选择步骤、空态、校验提示文案 |
| `views/document/share/__tests__/index.test.ts`、新增弹窗测试 | 见 §11.2 |

> 关键实现要点：
> - 选择步骤请求 `status: 'Published'`，前端只做 `allowedActions` 过滤，不重复实现"文档状态 + 授权"判定；
> - 跨页选择用 `Map<id, DocumentItem>`，翻页/搜索不丢失已选；
> - 结果步骤若全部失败则不进入结果页，保持参数步骤并提示重试。

### 7.4 业务端（home）与 APP（mobile）改造

**业务端**

| 文件 | 改动 |
|---|---|
| `home/src/config.ts` | 新增 `resolveShareBaseUrl(origin)` 纯函数：以 `ENTRY_TARGETS.admin.url` 为基址，相对地址用 `new URL(base, origin)` 解析为绝对地址 |
| `home/src/views/document/components/document-share-modal.vue` | `buildShareUrl(BASE_URL, code)` → `buildShareUrl(resolveShareBaseUrl(window.location.origin), code)` |
| `home/.env.development` | `VITE_BIZ_ADMIN_ENTRY_URL=http://localhost:5666/`（跨端口） |
| `home/.env.production` | 保持 `/admin/` |

**APP**

| 文件 | 改动 |
|---|---|
| `app/src/config.ts` | `resolveShareBaseUrl` 默认回退由 `env.BASE_URL || '/m/'` 改为 `'/admin/'`；原生回退由 `${origin}/m/` 改为 `${origin}/admin/`；保留原生相对地址报错 |
| `app/.env.development` | 新增 `VITE_SHARE_BASE_URL=http://localhost:5666/` |
| `app/README.md` | 更新 `VITE_SHARE_BASE_URL` 说明（默认指向管理端落地页） |

### 7.5 共享包

- `packages/documents/src/share/index.ts`：**不改**（`normalizeShareBaseUrl` / `buildShareUrl` 已支持任意基址）。
- `packages/foundation/src/document/share.ts`：**不改**（`getShareState` / `maskShareCode` 稳定）。

### 7.6 跨端落地页方案对比（决策记录）

| 维度 | 方案A：统一到管理端落地页（采纳） | 方案B：各端自持落地页 | 方案C：后端返回完整链接 |
|---|---|---|---|
| 改动量 | 小：调整基址与配置 | 大：迁组件到共享包 + 三端注册路由 | 中：服务端新增公开基址配置与 VO 字段 |
| 部署依赖 | 管理端公开可达 + 配置正确 | 各端域名各自可达 | 服务端需知道前端静态站点地址，跨环境配置更复杂 |
| 复用/体积 | 复用管理端已有安全落地页 | 移动端引入 PC 预览组件成本高 | 复用现有落地页 |
| 风险 | 配置漏配会拼错基址（默认值 + 开发环境显式值缓解） | 三端行为需保持一致，维护成本上升 | 后端与静态部署强耦合，违反前后端职责边界 |
| 结论 | **采纳** | 备选，暂不实施 | 不采纳 |

### 7.7 数据模型

- 无表结构变更。`document_share`、`document_access_log` 字段不变。
- 无迁移脚本（FreeSql CodeFirst 自动同步；本方案不涉及实体映射变更）。

### 7.8 权限与种子

- **不新增权限码、不新增种子按钮**：FR-1 按钮复用 `document:document:share`；可见性收敛复用 `DocumentActions.Share`。
- **不修改权限目录基线**：无新增接口、无新增权限码、无接口权限特性变更。
- **授权前置**：分享治理角色须同时具备 `document:list` 与 `document:share:*`（§5.2）。

---

## 8. 安全设计

| 关注点 | 处置 |
|---|---|
| 越权可见（D3/S1） | 列表可见性收敛到文档级 Share 动作；仅 View 可见者不返回记录、不可复制完整分享码 |
| 分享码保管 | 完整分享码仅对具备文档级 Share 的用户输出；列表展示脱敏分享码；匿名首屏不泄露元数据 |
| 提取码 | BCrypt 哈希；POST Body 传输；本次不改变 |
| 暴力破解 | 匿名端点维持 IP 限流；提取码错误次数独立限流列为风险项（§13） |
| 跨端链接 | 统一落地页到管理端，避免把落地页暴露在权限更宽的业务端/移动端 |
| 操作审计 | 创建/续期/取消/删除沿用 `[OperLog]`；匿名访问写 `document_access_log`（现状保持） |
| 前端越权显示 | 按钮显隐同时受功能码与（FR-3 后的）列表口径约束，前端不承担授权裁决 |

---

## 9. 兼容性、迁移与回滚

- **兼容性**：项目未发布，无需兼容旧数据；本轮直接采用新口径，不保留 `CanManage` 等过渡字段。
- **接口**：路径与请求体不变；`DocumentShareVo` 字段不变。
- **迁移**：无数据库迁移；前端构建期变量需与部署一致。
- **回滚**：后端为单行 action 切换；前端可按组件回退；配置变量可还原默认值。

---

## 10. 验收标准（AC）

| 编号 | 验收标准 | 验证方式 |
|---|---|---|
| AC-1 | 具备 `document:list` + `document:document:share` 的用户在「分享管理」页可点击「新建分享」，选文档并成功创建、复制链接 | 前端单测 + 手工 |
| AC-2 | 分享管理页空态展示引导与「新建分享」按钮；无创建权限时不显示按钮 | 前端单测 |
| AC-3 | 管理端分享链接为根相对路径 `/admin/s/{code}`（开发为 `/s/{code}`）、业务端为绝对地址 `{origin}/admin/s/{code}`、APP（H5）回退 `/admin/` 且原生要求完整 HTTPS，均可打开落地页 | 纯函数单测 + 手工 |
| AC-4 | 仅 View 可见（含部门范围可见）的用户调用分享列表接口时，不返回其无 Share 动作文档的分享；所有者/Share 协作者/超管可见 | 后端处理器级用例 |
| AC-5 | 列表出现的每一行，续期/取消/删除点击均不因权限报错（Active 才显示取消，Cancelled 不显示续期） | 前端单测 + 手工 |
| AC-6 | 续期有效期上限等于 `documentPolicy().shareMaxExpireDays`，默认天数等于 `shareDefaultExpireDays`，超限前端拦截 | 前端单测 |
| AC-7 | 后端 ArchTests / ContractTests / UnitTests / Modules.DocumentLibrary.Tests / 离线 IntegrationTests 与前端 lint/typecheck/test:unit 全绿 | 本地命令 |

---

## 11. 测试计划

### 11.1 后端

新增/扩展 `backend/tests/MudAdmin.Modules.DocumentLibrary.Tests/DocumentApplicationSecurityTests.cs`（已有 SQLite 基座与真实 `DocumentAccessChecker` 构造）：

- **用例 1：分享管理列表只返回具备 Share 动作的文档**
  - 文档 A（Owner=2，Published）授予用户 1 **ViewBit**；文档 B（Owner=2，Published）授予用户 1 **ShareBit**；两文档各插一条分享；
  - 以用户 1 调用 `GetSharePageQueryHandler`，断言只返回 B 的分享；
  - 断言 A 的 `ShareCode` 不出现在结果中。
- **用例 2：超管可见全部分享**
  - 将当前用户切换为 `IsSuperAdmin = true`，断言 A、B 两条都返回。
- **用例 3：无任何授权的用户返回空页**
  - 断言 `Rows` 为空且 `Total == 0`，不抛异常（避免通过"无权限异常"探测资源存在性）。
- 保持 `DocumentShareSecurityTests.cs` 全绿（提取码哈希、匿名读取、nosniff、限流等）。

### 11.2 前端

**管理端分享管理页** `views/document/share/__tests__/index.test.ts`

- 「新建分享」按钮存在，点击后 `setData({})` 且 `open()` 被调用；
- 无 `document:document:share` 时按钮不渲染（调整 `useAccess` mock 返回值）；
- 空列表渲染空态文案与新建按钮；
- 续期弹窗 `max` 等于 policy 的 `shareMaxExpireDays`，默认值等于 `shareDefaultExpireDays`；
- 续期调用 `documentShareRenew` 且携带 `version`、`expireDays`；
- 删除调用 `documentShareRemove`；
- 复制链接调用 `navigator.clipboard.writeText` 且使用完整分享码。

**管理端创建弹窗** 新增 `views/document/list/__tests__/document-share-modal.test.ts`

- 预置模式：传入 `documents` 直接渲染参数表单，不调用 `documentList`；
- 自选模式：打开后调用 `documentList`，仅展示 `allowedActions` 含 `share` 的行；
- 未选择文档时不能进入参数步骤；选择后进入参数步骤；
- 创建成功展示逐条链接，部分失败展示红字。

**业务端** `home/src/config.test.ts`（新增纯函数测试）

- 相对基址按 origin 解析为绝对地址；
- 绝对基址原样返回；
- 与 `@mud/documents/share` 的 `buildShareUrl` 组合后得到 `{origin}/admin/s/{code}`。

**APP** `app/src/__tests__/config.test.ts`

- H5 未注入 `VITE_SHARE_BASE_URL` 时回退 `/admin/`；
- 原生未注入时按 API 域名推导 `https://host/admin/`；
- 原生注入相对地址时抛错。

### 11.3 手工验收

- 三端各创建一个分享，验证分享链接可打开落地页、提取码正确/错误分支、预览/下载、访问计数与访问日志落库。
- 使用仅 View 权限账号（含部门范围可见）验证分享管理列表不可见他人分享、无复制入口。
- 使用仅授予 `document:share:list` 而未授予 `document:list` 的账号验证：页面可打开但自选模式给出明确的无权限提示（不出现空白弹窗）。

---

## 12. 实施阶段

> 只约束顺序、依赖与门禁；具体排期由团队决定。

| 阶段 | 内容 | 依赖 | 产出 / 门禁 |
|---|---|---|---|
| P0-1 | 后端 FR-3 可见性收敛 + 列表可见性用例 | 无 | 后端改动 + `DocumentApplicationSecurityTests` 全绿 |
| P0-2 | 管理端分享弹窗双模改造（选择步骤 + 参数/结果步骤复用） | 无（前端独立） | 弹窗测试全绿；预置模式不回归 |
| P0-3 | 分享管理页接入新建入口、空态、关闭刷新 | P0-2 | 页面测试全绿 |
| P0-4 | 三端分享基址统一（业务端复用入口地址、APP 回退 `/admin/`、dev 配置） | 无 | 纯函数测试全绿；手工跨端验证 |
| P1-1 | 续期上限读策略（FR-5） | P0-3 | 页面测试覆盖 policy 上限 |
| P1-2 | 测试补齐与门禁联调 | P0/P1 | Arch / Contract / Unit / 模块测试 / 离线集成 + 前端 lint/typecheck/test:unit |

---

## 13. 风险与待确认事项

| 编号 | 风险/待确认 | 处置建议 |
|---|---|---|
| R1 | 管理端静态站点是否对外可达；`VITE_BIZ_ADMIN_ENTRY_URL` 与 `VITE_SHARE_BASE_URL` 取值需运维确认 | 上线前与运维对齐；开发环境使用绝对地址；生产保持同域 `/admin/` |
| R2 | FR-3 后，非所有者且 Share 授权被收回的创建人不再看到自己历史分享 | 产品确认可接受；如需追溯走访问日志 |
| R3 | 提取码错误次数无独立限流 | 评估后决定是否增加"同 shareCode 错误计数 + 退避"；本期仅记录 |
| R4 | 自选模式需要新增文档选择视图，涉及分页、搜索、跨页选择 | 选择视图内聚在弹窗，复用 `documentList` 与 `allowedActions`，不引入通用选择器抽象 |
| R5 | 分享治理角色若漏授 `document:list`，自选模式与策略读取会 403 | 在角色授权说明与页面提示中明确前置权限；测试覆盖无 `document:list` 的提示分支 |
| R6 | 业务端/APP 无法自助撤销分享 | 本期由管理端治理；下一迭代评估"我的分享"（`CreateBy == 当前用户`） |

---

## 14. 附录：关键文件与代码索引

**后端**
- `backend/modules/MudAdmin.Modules.DocumentLibrary/ReadModels/DocumentQueryHandlers.cs:279-332`（`GetSharePageQueryHandler`，改 L291）
- `backend/modules/MudAdmin.Modules.DocumentLibrary/Persistence/DocumentAccessChecker.cs:44-105`（`ApplyVisibilityAsync`）、`:167-189`（`BuildActions`）
- `backend/modules/MudAdmin.Modules.DocumentLibrary/Persistence/DocumentRepositories.cs:282-330`（`PageVisibleAsync`）
- `backend/modules/MudAdmin.Modules.DocumentLibrary/Dtos/DocumentDtos.cs:112-169`（`DocumentShareVo` / BO / Policy）
- `backend/modules/MudAdmin.Modules.DocumentLibrary/Controllers/DocumentController.cs:36-52`（列表/策略权限）、`:270-294`（分享接口与权限）
- `backend/modules/MudAdmin.Modules.DocumentLibrary/Install/DocumentLibraryInstallSeedContributor.cs:87-88,115,127-129`
- `backend/tests/MudAdmin.Modules.DocumentLibrary.Tests/DocumentApplicationSecurityTests.cs`（SQLite + 真实访问检查器）
- `backend/tests/MudAdmin.Modules.DocumentLibrary.Tests/DocumentShareSecurityTests.cs`

**前端 · 管理端**
- `frontend/admin/src/views/document/share/index.vue`（工具栏 / 权限判断 / 复制 / 续期；改造前硬编码续期上限 L353）
- `frontend/admin/src/views/document/list/document-share-modal.vue`（改造前：状态 33-46、打开 56-72、策略 74-85、提交 98-174、模板 177-228）
- `frontend/admin/src/views/document/list/index.vue:420-422,687-697`（弹窗预置模式接线）
- `frontend/admin/src/views/document/shared.ts:9-11`（管理端分享地址）
- `frontend/admin/src/views/document/public-share/index.vue`、`share-preview-modal.vue`
- `frontend/admin/src/router/routes/external/document-share.ts:14`

**前端 · 业务端 / APP**
- `frontend/home/src/config.ts:32-43`（`ENTRY_TARGETS`）
- `frontend/home/src/views/document/components/document-share-modal.vue:74-77`
- `frontend/home/.env.development`、`.env.production`
- `frontend/app/src/config.ts:68-90`（`resolveShareBaseUrl`）
- `frontend/app/src/views/documents/DocumentDetailView.vue:155-199`
- `frontend/app/.env.development`、`app/README.md`

**共享包 / 测试**
- `frontend/packages/documents/src/share/index.ts`
- `frontend/packages/foundation/src/document/share.ts`
- `frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/document/share.json`
- `frontend/admin/src/views/document/share/__tests__/index.test.ts`
- `frontend/admin/src/views/document/__tests__/vxe-grid-stub.ts`、`vben-modal-stub.ts`
- `frontend/app/src/__tests__/config.test.ts`
