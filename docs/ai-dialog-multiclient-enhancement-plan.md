# AI 对话多端能力建设与缺陷整改方案

> 状态：**已评审（三角色验证完成）+ 分阶段实施中**　|　版本：v2.0　|　日期：2026-11-30
> 上游文档：`ai-assistant-remediation-plan.md`（助手对话能力）、`ai-menu-permission-restructure-plan.md`（菜单与权限域）、`ai-maf-integration.md`（MAF/MCP/会话）、`frontend-split-implementation-plan.md`（三端拆分）
> 性质：**缺陷整改（D1~D6）+ 功能完善（改名 / 智能体入口前置 / 三端复用）**
> 项目未发布，**不做老数据兼容**，允许一步到位的破坏性重构。

---

## 0. 评审结论（v2.0 相对 v1.0 的修正）

### 0.1 三角色验证总表

| 视角 | 结论 | 必须修正的点 |
| --- | --- | --- |
| 产品经理 | 问题真实、方向正确，但 **v1.0 把"接口放行"当成唯一阻塞**，实际业务端落地共 **三层门禁**，缺一层都跑不通 | 补 `sys_client.access_path`（D1b）与附件上传通道（D1c）；首屏卡片入口应同时承载"选智能体 + 选开场问题"，摄像头/语音仍不做 |
| 系统架构师 | 分层方向正确，但 **4 处设计与现有架构冲突/不可行** | ① `IClientInfo` 没有 `Domain`，无法"注入 IClientInfo 取域"→ 需新增端口；② 智能体分端只过滤列表是**安全假象**，`/ai/chat` 直传 `agentId` 可绕过；③ 共享视图包用不了 admin 的 `Page`/`useAccess`/`window.modal`，必须改成"视图 + 上下文注入"；④ 新包必须同步 `check-boundaries` 的 `pcPackages` 与 core 纯净度规则，否则门禁形同虚设 |
| 高级程序员 | 无功能重复（三端确无 AI 入口），但 **v1.0 的迁移路径会产生冗余代码** | ① `check-duplicates` 按"归一化内容"查重，**只能移动不能复制**；② `use-ai-chat` 里已有一套 `recommendedQuestions` 自造逻辑，下沉时需要整块迁移而非重写；③ `AiAgentOption.Basic` 已含 `backgroundImg/commands/openQuestions/openScript`，卡片入口零后端成本成立 |

### 0.2 关键修正（相对 v1.0）

1. **阻塞不是一个，是三个**：`[ClientAccess]`（控制器）→ `ClientIdCheckMiddleware` 的 `access_path` 白名单（客户端种子）→ 附件上传端点（`/resource/oss/upload` 仍是 admin/pc + `system:oss:upload`）。业务端要跑通必须三层同时改。
2. **智能体分端必须"双点校验"**：列表过滤只影响可见性，必须在 `MafAiChatClient.ResolvePublishedAgentAsync` 同时校验当前端，否则直传 `agentId` 即越权。
3. **域来源唯一合法实现**：`ICurrentUser.ClientId` → `IClientPolicyReader.GetAsync` → `ClientPolicy.Domain`（`GetRoutersQueryHandler` 已是此口径）。新增 `ICurrentClientDomain` 端口放在 `Api.Contracts`，实现放 `Persistence.FreeSql`；**不要**给 `IClientInfo` 加同步 `Domain` 属性（会引入"同步属性触发异步查库"的坏味道）。
4. **D3 修订**：知识库**不是**无权限的公共资产，已按“所有者 + `sys_resource_grant` 资源授权”模型治理，原“知识库/文档无 owner、谈不上越权”的表述作废。知识库实时检索现已按 `ReadBit` 过滤知识库并在源头裁剪上下文与引用，遗留缺口只剩**内置只读工具**（部门树/用户搜索）未叠加数据范围。按 "P2 安全加固" 处理，不作为上线阻塞。
5. **改名不改路径/权限码**：`ai/assistant/index` 与 `ai:chat:use` 保持不变（改路径要动菜单 `component`、路由映射、`check-api-drift` 白名单，收益为负）。
6. **前端复用形态定稿**：`@mud/ai` 只导出**视图与视图级 composable**，不导出 `Page` 外壳、不读 `@/`、不读 `import.meta.env`、不碰 `window.*` 全局；平台差异（页面外壳、权限判定、确认弹窗、上传实现）通过 `props`/`provide` 注入。`@mud/core/ai` 只放无 UI 的状态机与 HTTP client。

---

## 1. 背景与目标

### 1.1 需求来源（三轮确认结论）

| # | 确认项 | 结论 |
| --- | --- | --- |
| 1 | 复用范围 | 业务端（home）/ APP **都要规划 AI 对话**，主要使用场景面向业务用户 |
| 2 | 命名 | 「AI 助手」→「AI 对话」，概念与「智能体」分层 |
| 3 | 交互形态 | 「首屏智能体卡片」作为主入口，顶部下拉保留为对话内切换 |
| 4 | 兼容性 | 项目未发布，可破坏性重构，不做老数据/老接口兼容 |

### 1.2 产品定位判断

- **用户规模与价值密度**：业务用户（审批人、申请人、一线人员）数量级远大于管理员，AI 对话作为普惠入口在业务端放大；管理端使用者少、频率低。
- **诉求差异**：业务用户任务导向（查制度、问流程、读文档、填表单）；管理端治理导向（模型配置、能力验证）。把管理端聊天框当主场景是错配。
- **流程闭环**：业务工作台已有 `dashboard / entry（发起中心）/ workflow（待办）/ messages`，AI 可嵌入任务流增值，闭环强于管理端孤立聊天页。

### 1.3 目标 / 非目标

**目标**
- 把 AI 对话从"管理端单一能力"升级为"三端可用的业务普惠入口"；
- 修复三层门禁（控制器 / 客户端路径 / 附件上传）、智能体可见性与直连越权、复用性缺陷；
- 统一概念：AI 对话（能力/容器）与智能体（可配置角色）分离。

**非目标（本期不做）**
- 不做通用闲聊型独立客户端；
- 不做 APP 语音/拍照问答（列为后续）；
- 不把对话 UI 抽进 `packages/ui` 或 `mobile-ui`；
- 不为分端引入"业务应用（businessAppId）"维度的智能体归属（见 R2）。

---

## 2. 现状与技术能力基线（逐条代码核查，非推测）

### 2.1 后端现状（已核实）

| 结论 | 证据 |
| --- | --- |
| AI 对话/会话控制器**均未标注** `[ClientAccess]` | `hosts/MudAdmin.Api/Controllers/Ai/AiChatController.cs:24-28`、`AiSessionController.cs:19-24`（仅有 `[ApiController][Route][Authorize][RequirePermission]`） |
| 未标注端点默认只放行 `admin/pc` | `Middleware/ClientIdCheckMiddleware.cs:123-135`（`?? new ClientAccessAttribute("admin","pc")`） |
| 客户端还有**路径白名单**二次门禁，且名单里没有 `/ai` | `Install/InstallSeedData.cs:515-523`（`BizAccessPath` / `AppAccessPath`）、`ClientIdCheckMiddleware.cs:113-118` |
| 业务端附件上传不可用 | `Resource/SysOssController.cs:54-57`：`POST /resource/oss/upload` 无 `[ClientAccess]` + `[RequirePermission("system:oss:upload")]`；`BizAccessPath` 也不含 `/resource/oss`。已有正确范式可参考：`Workflow/WorkflowFormUploadController.cs:20-40`（`[ClientAccess("admin,biz","pc,app")]` + 仅登录 + 落 `sys_oss`） |
| 客户端路径变更可自动生效 | `Install/BuiltInClientAccessPathSynchronizer.cs:10-121` 启动时把种子路径**合并**进内置客户端，保留管理员扩展规则；上限 4000 字符（`SysClient.MaxAccessPathLength`） |
| 智能体无端/场景属性 | `Domain/System/SysAiAgent.cs:12-36`：仅 `AgentKey/Name/Description/Status/IsBuiltIn` |
| 已发布读取只按状态过滤 | `Persistence.FreeSql/ReadModels/System/AiAgentRuntimeReader.cs:32-63` |
| 运行时只按"有可用模型"过滤 | `MudAdmin.Ai/Runtime/AiRuntimeInfoProvider.cs:57-61` |
| **对话执行侧不校验受众** | `MudAdmin.Ai/Chat/MafAiChatClient.cs:525-536`：`GetAsync(agentId)` 命中即用，业务端直传任意 `agentId` 可越权 |
| 知识库检索忽略 `UserId` | `modules/MudAdmin.Modules.AiKnowledge/Application/AiKnowledgeRetriever.cs:20-39`（`request.UserId` 未被使用）；知识库无 owner/部门列，也无 `ApplyDataPermission` |
| 内置只读工具无数据范围 | `MudAdmin.Ai/Tools/AiBusinessToolService.cs:30-57`（`ISystemDirectory` 全量部门树 / 用户搜索，仅靠角色授权 `ai:tool:*` 把关） |
| 三端客户端种子 | `InstallSeedData.cs:525-536`：admin=`admin/pc`、biz=`biz/pc`、app=`biz/app` |
| 权限校验 | `[RequirePermission("ai:chat:use")]` 同时挂在两个控制器；权限码由菜单种子下发（`InstallSeedData.cs:176`），业务角色需被授予该菜单 |
| 菜单种子支持域/移动标记 | `Infrastructure.Abstractions/Install/InstallSeedRecords.cs:5-26`（`Domain`/`BusinessAppId`/`Mobile`）；业务域菜单已有成熟范式：`modules/MudAdmin.Modules.Workflow/Install/WorkflowInstallSeedContributor.cs:62-114`（「我的任务」= `Domain: BizDomain` + `Mobile: true`） |
| 业务端子路由按 `domain=biz` 过滤 | `Persistence.FreeSql/ReadModels/System/SysMenuQueryHandlers.cs`（`GetRoutersQueryHandler` 以 token 的 clientid → `ClientPolicy.Domain` 为真相源） |

### 2.2 前端现状（已核实）

- 页面在 `frontend/admin/src/views/ai/assistant/`：`index.vue`（518 行）+ 11 组件 + 3 hooks + 3 model，已有单元测试 5 个（hooks/model/components）。
- 能力齐备：SSE 流式、会话侧栏、附件上传+同意、知识引用、工具时间线、追问推荐、重新生成/编辑重发。
- **选智能体已实现**：`chat-header.vue:119-128`（下拉）→ `index.vue:229 handleAgentChange` → `use-ai-chat.ts switchAgent`，会话按 Agent 与发布版本隔离。
- **耦合点（下沉必须处理，v1.0 有遗漏）**：

| 耦合 | 位置 | 处理方式 |
| --- | --- | --- |
| `useAppConfig` / `@/runtime` / `@mud/foundation` | `use-ai-chat.ts:16-19` | 工厂注入 `http`/`getBaseUrl`/`getClientId` |
| `useAccessStore` | `use-ai-chat.ts:18`、`index.vue:104-107` | 注入 `hasPermission(code[])` |
| `Page` 容器 | `index.vue:13,390` | **不进共享包**，由各端外壳包裹 |
| `window.modal.confirm` | `index.vue:237,252`、`agent/index.vue` | 注入 `confirm(options): Promise<boolean>` |
| `uploadApi`（固定走 OSS） | `hooks/use-ai-attachments.ts:5,135` | 注入 `upload(file)` |
| `antdv-next` + `@antdv-next/icons` + `@antdv-next/x-markdown` | 11 个组件、`index.vue:32-34` | 允许留在 `@mud/ai`（PC 专用包），APP 不复用 |
| `@/` 别名 | 全部组件 | 迁移为相对导入 |

- 业务端（home）与 APP **当前均无 AI 入口**：`frontend/home/src/views` 仅 `dashboard/entry/messages/profile/workflow`；`frontend/app/src/views` 仅 `auth/dashboard/devices/errors/messages/profile/start/tasks`。
- home 已有"共享包提供页面"的成熟机制：`home/src/router/access.ts:27-35`（`sharedPages['workflow/start/index.vue'] → @mud/workflow/views`）。
- APP 路由**静态**，首页宫格由菜单驱动但组件需显式登记：`app/src/router/index.ts:5-93`、`app/src/workspace/entries.ts:33-57`（未登记的菜单只 warn 不展示）。
- APP 无 `window.modal`（全仓仅 admin 注入），进一步证明共享视图不得依赖全局弹窗。

### 2.3 共享包与门禁基线（已核实）

| 项 | 现状 | 对本方案的影响 |
| --- | --- | --- |
| `@mud/contracts` | 导出 `.`/`./http`/`./sse`/`./workflow` | 新增 `./ai`（含 d.ts + .ts） |
| `@mud/core` | 导出 `.`/`./branding`/`./cache`/`./composables`/`./preferences`/`./sse` | 新增 `./ai` |
| `@mud/workflow` | `./core`（纯逻辑）+ `./views`（PC 视图）+ `./provider` | `@mud/ai` 照此建包 |
| `scripts/check-boundaries.mjs` | `pcPackages` 硬编码（`:8-14`）；`workflow/core` 纯净度规则硬编码（`:155-185`） | **必须**把 `@mud/ai`（至少 `/views`）加入 `pcPackages`，并为 `ai/core` 补同等纯净度规则，否则 APP 可越界引用、门禁失效 |
| `scripts/check-duplicates.mjs` | 按去注释+去空白后的内容哈希跨 Owner 查重 | **只能移动、不能复制**；`__tests__` 不参与查重，但组件/hooks 参与 |
| `pnpm check:api-drift` | 校验接口模块与后端契约漂移 | 新增 `/ai/attachment` 需同步前端 api 模块 |
| `ContractTests` | OpenAPI `openapi.baseline.json` + `permissions.baseline.json` | 新增端点需 `MUDADMIN_CONTRACT_UPDATE=1` 重刷基线并审查；新增权限码禁止（本方案复用 `ai:chat:use`，无需新增） |

---

## 3. 缺陷清单（分级，v2.0 重编）

| 编号 | 等级 | 缺陷 | 影响 | 根因（代码位置） |
| --- | --- | --- | --- | --- |
| **D1a** | 阻塞 P0 | AI 对话/会话控制器默认只放行 `admin/pc` | 业务端/APP 调用返回业务码 403 | 无 `[ClientAccess]` + 中间件默认 `admin/pc`（`AiChatController.cs:24-28`、`ClientIdCheckMiddleware.cs:123-135`） |
| **D1b** | 阻塞 P0 | 内置客户端 `access_path` 白名单不含 `/ai/**` | 即使加了 `[ClientAccess]` 仍被中间件按路径拒绝 | `InstallSeedData.cs:515-523`；校验在 `ClientIdCheckMiddleware.cs:113-118` |
| **D1c** | 阻塞 P0 | 业务端无法上传对话附件 | 附件能力在业务端完全不可用 | `SysOssController.cs:54-57`（admin/pc + `system:oss:upload`）；`use-ai-attachments.ts:135` 固定调 OSS |
| **D2a** | 治理 P1 | 智能体无"适用端" | 业务端可见治理类智能体，体验混乱 | `SysAiAgent.cs:12-36`、`AiAgentRuntimeReader.cs:32-63` |
| **D2b** | 安全 P1 | 对话执行侧不校验智能体受众 | 直传 `agentId` 可越权使用未对外开放的智能体（**v1.0 遗漏**） | `MafAiChatClient.cs:525-536` |
| **D3** | 加固 P2 | 内置只读工具未叠加数据范围（知识库检索已按资源授权过滤，原“丢弃 `UserId`”缺陷已修复） | 授予工具的业务角色可枚举全量部门/用户 | `AiBusinessToolService.cs:30-57` |
| **D4** | 概念 P2 | "AI 助手"既是页面名又指角色 | 多端命名不一致 | `InstallSeedData.cs:176`、`chat-header.vue:71`、两控制器 `[OperLog("AI 助手"...)]` |
| **D5** | 可复用 P2 | hooks 耦合 admin；UI 强绑 antdv、`@/`、`Page`、`window.modal` | 三端重复实现，修一处不同步 | `use-ai-chat.ts:16-19`、`index.vue:13-16,237`、`use-ai-attachments.ts:5` |
| **D6** | 门禁 P2 | 新共享包未纳入边界/纯净度/查重门禁 | 复用包一旦进仓即可能被 APP 越界引用 | `check-boundaries.mjs:8-14,155-185` |

> D1a/D1b/D1c 是业务端上线的硬前置，必须同一批交付（缺一条验收不通过）；D2b 与 D2a 同批；D3 独立加固；D4/D5/D6 为体验与可维护性。

---

## 4. 方案

### 4.1 分端鉴权矩阵（D1）

| 端点 | ClientAccess(domains) | ClientAccess(devices) | 权限码 | 说明 |
| --- | --- | --- | --- | --- |
| `/ai/config`、`/ai/chat`、`/ai/chat/stream`、`/ai/preference`、`/ai/consent`、`/ai/session/**` | `admin,biz` | `pc,app` | `ai:chat:use` | 类级标注，覆盖三端 |
| `/ai/attachment`（**新增**） | `admin,biz` | `pc,app` | `ai:chat:use` | 对话附件上传，复用 `UploadSysOssStreamCommand`，仅登录+AI 权限，不要求 `system:oss:upload` |
| `/ai/agent/**`、`/ai/model/**`、`/ai/prompt/**`、`/ai/tool/**`、`/ai/usage/**`、`/ai/mcp/**` | 保持默认 `admin/pc` | 默认 `pc` | 各自治理码 | 治理面不外放 |
| `/ai/knowledge/**` | 治理端点默认 `admin/pc`；只读消费端点（`catalog`、原文下载）为 `admin,biz` / `pc,app` | 治理默认 `pc`；消费端点 `pc,app` | 治理各自码；消费 `ai:knowledge:apply` / `ai:knowledge:read` | 见 ai-knowledge-remediation-and-completion-plan.md §4.6.2 |

`access_path` 追加（`BizAccessPath` / `AppAccessPath`）：

```
/ai/config,/ai/chat,/ai/chat/**,/ai/preference,/ai/consent,/ai/session/**,/ai/attachment,
/ai/knowledge/catalog,/ai/knowledge/catalog/**,/ai/knowledge/*/documents/*/content
```

> 明确列路径而非 `/ai/**`：路径白名单是纵深防御，不应因类别放宽把治理端点一起放进来。客户端路径变更由 `BuiltInClientAccessPathSynchronizer` 启动合并，无需重装。

### 4.2 改名与概念分层（D4）

- 菜单：一级「AI 助手」→「AI 对话」（`InstallSeedData.cs:176`）；业务域新增同名菜单（见 4.4）。
- 概念口径：**AI 对话** = 能力/页面容器；**智能体（Agent）** = 可配置角色（配置态在「AI 管理 > AI 智能体」）。内置默认智能体沿用「系统助手」。
- 文案：`chat-header.vue:71` 标题、`AiChatController`/`AiSessionController` 的 `[OperLog("AI 助手"...)]` 统一为「AI 对话」。
- **保留不动**：权限码 `ai:chat:use`、组件路径 `ai/assistant/index`、路由映射。
- 同步断言：`UnitTests/Install/InstallSeedValidatorTests.cs:57-62`。

### 4.3 首屏智能体卡片入口

- 新增 `agent-picker.vue`（PC 共享包内）：卡片展示 `name / description / backgroundImg / openQuestions`，点击进入对话；`openQuestions` 选中即作为首条提问（复用 `handleQuickSend`）。
- `index.vue` 增加 `picking` 引导态：无历史会话且未选智能体时展示；顶部下拉保留用于对话内切换。
- **零后端成本**：`AiAgentBasicConfig(OpenScript, OpenQuestions, Commands, QuestionRecommend, BackgroundImg)` 已存在（`Api.Contracts/Ai/AiAgentContracts.cs:51-56`）。
- 多智能体时卡片墙 + 「全部智能体」；单智能体时**跳过**引导态直接进对话（避免单卡片空转）。

### 4.4 智能体分端（D2）

- **领域**：`SysAiAgent` 增 `VisibleDomains`（逗号分隔，取值 `admin/biz/app`，默认 `"admin"` 保持治理侧保守），配套：
  - `static IReadOnlySet<string> NormalizeVisibleDomains(string?)`（去重、排序、非法值抛 `DomainException`、空值回落 `admin`）；
  - `bool AllowsDomain(string? domain)`；
  - `void UpdateVisibleDomains(string? domains)`；
  - `Create(...)` 增加可选参数 `string? visibleDomains = null`。
- **映射**：`Persistence/EntityMappings/AiAssetEntityMappings.cs:32-49` 增列 `visible_domains`（`StringLength(32)`，非空），后续 position 顺延。
- **契约与配置页**：`SysAiAgentVo/Bo` 增 `VisibleDomains`；`SysAiAgentBoValidator` 校验取值集合；`SysAiAgentDraftBo` 也携带（草稿保存时同步资产可见端）；`agent/index.vue` 增列、`agent-draft-modal.vue` 增「适用端」多选。
- **运行时读取**：`AiPublishedAgent` 增 `VisibleDomains`（`IReadOnlySet<string>`）；`AiAgentRuntimeReader.MapAsync` 回填；`ListPublishedAsync(string? domain, ct)` 在 SQL 侧用 `LIKE '%domain%'` 粗筛 + 内存精确判定（避免 JSON/数组函数依赖方言）。
- **强制点（关键）**：
  1. `AiRuntimeInfoProvider.GetAsync` → `ListPublishedAsync(currentDomain, ct)`，`defaultAgent` 从过滤后的集合里选；
  2. `MafAiChatClient.ResolvePublishedAgentAsync` → 解析后再 `agent.AllowsDomain(currentDomain)`，不通过抛 `AiChatException(ModelUnavailable, "智能体不可用或尚未开放")`（与"不存在"同语义，不泄漏存在性）。
- **域来源**：新增 `Api.Contracts/Context/ICurrentClientDomain`（`ValueTask<string?> GetDomainAsync(CancellationToken)`），实现 `Persistence.FreeSql/Directories/CurrentClientDomainAccessor.cs`：`ICurrentUser.ClientId` → `IClientPolicyReader.GetAsync` → `Domain`；Scoped 内只解析一次（`Lazy<Task<string?>>` 语义用私有字段缓存）。未登录/客户端缺失 → 返回 `null`（调用方按"仅 admin 可见"处理）。
- **种子**：内置系统助手 `visible_domains = "admin,biz,app"`；治理类由管理员按需设置。

### 4.5 附件上传通道（D1c）

- 新增 `POST /ai/attachment`（`AiChatController` 内，`[FromForm] IFormFile file`）：校验文件非空 → `UploadSysOssStreamCommand` → 返回 `SysOssUploadVo`；`[OperLog]` + `[RateLimit]`（与对话同档）+ `[ClientAccess]` 随类级。
- 前端 `use-ai-attachments` 改为**注入 `upload`**：admin/home 传各自 `uploadAiAttachment()`（指向 `/ai/attachment`），APP 传移动端实现；`canUpload` 不再依赖 `system:oss:upload`。
- 优点：不再要求业务角色持有文件管理权限；与 `WorkflowFormUploadController` 既有范式一致；附件归属仍由 `sys_oss.create_by` + `AiAttachmentContentLoader` 归属校验保证。

### 4.6 逻辑层下沉 + 依赖注入（D5）

**契约** `@mud/contracts/src/ai/`：`AiChatId/AiChatRole/AiChatAttachment/AiChatCitation/AiChatBubble/AiChatMessage/AiChatRequest/AiChatReply/AiChatStreamChunk/AiModelOption/AiRuntimeInfo/AiAgentOption/AiSessionSummaryItem/AiSessionTurnItem/AiSessionTurnsResult`（自 `api/ai/chat/model.d.ts` 迁移；`AiAgentBasicConfig` 亦迁入，避免 admin agent 页与 chat 页两套类型）。

**逻辑** `@mud/core/src/ai/`：

```ts
export interface AiChatDeps {
  http: { get, post, delete };                    // runtime.http 子集
  buildStreamUrl(): string;                        // baseURL + '/ai/chat/stream'
  getAccessToken(): string | null;
  getClientId(): string;
  hasPermission?(codes: string[]): boolean;        // 追问推荐等可选项
  confirm?(options: AiConfirmOptions): Promise<boolean>;  // 切换智能体/模型
  storage?: { get(key): string | null; set(key, value): void }; // 草稿/上次选择
  fetchImpl?: typeof fetch;                        // 测试注入
}
export function createAiChat(deps: AiChatDeps): AiChatStore;   // 纯状态机，返回 ref 集合与动作
export function createAiSessions(deps): AiSessionsStore;
export function useAiChat(deps): AiChatStore;                  // 组件内薄包装（Vue 生命周期）
```

- `recommendedQuestions`、`parseRecommendedQuestions`、`resolveChatError`、`dedupeAiChatCitations` 整块迁移（**禁止重写**，避免行为漂移）。
- admin 侧：`views/ai/assistant/index.vue` 改为 `useAiChat({ http: runtime.http, ... })`，删除本地 hooks；`model/*` 与 `hooks/__tests__` 随迁。

### 4.7 PC 共享视图包（`@mud/ai`）

```
packages/ai/
├── package.json            # exports: "." | "./views"
└── src/
    ├── index.ts
    └── views/
        ├── index.ts        # AiDialog / AgentPicker
        ├── provider.ts     # AiViewContext（upload/confirm/hasPermission/openModelConfig）
        ├── ai-dialog.vue   # 无 Page 外壳，充满容器
        ├── agent-picker.vue
        └── components/…    # 11 个组件整体搬迁
```

- `AiViewContext` 用 `provide/inject` 注入，默认实现给出安全兜底（`confirm` 回落 `window.confirm`、`hasPermission` 回落 `() => false`）。
- admin 路由页：`views/ai/assistant/index.vue` = `<Page><AiDialog :platform="adminPlatform" /></Page>`。
- home 路由页：`views/ai/dialog/index.vue` = `<Page><AiDialog :platform="bizPlatform" /></Page>`。**无需**改 `router/access.ts`：外壳页在 home 自己的 `views` 目录下，`localPages` 的 `import.meta.glob` 已自动收录（`sharedPages` 只用于"共享包直接把页面当菜单组件"的形态，如 `@mud/workflow/views`）。
- 门禁：`check-boundaries.mjs` 的 `pcPackages` 增 `@mud/ai`、`@mud/ai/views`；为 `packages/ai/src/views` 补一条与 `workflow/core` 对称的"禁止 `import.meta.env`/`@/`"（已有通用规则覆盖）+ `pcPackages` 反向断言。

### 4.8 业务端落地清单（home）

- 菜单：`InstallSeedData` 新增 `AI 对话`（`MenuSeed.BizDomain`，`component = "ai/dialog/index"`，`perms = "ai:chat:use"`，`icon = "lucide:bot"`，`Mobile = true`——APP 页面已同批发布，`InstallSeedValidatorTests` 双向锁定该标记与页面存在性）。
- 授权：业务角色授予该菜单（`ai:chat:use`）；未授予则菜单与接口同时不可用（双层一致）。
- 路由：`sharedPages` 登记 + 页头按业务端规范（图标 + 说明）。

### 4.9 APP 端（M4，独立里程碑）

- 静态路由 `/ai`（`MobileLayout` 子路由）+ 首页宫格 `ENTRY_DEFINITIONS['ai/dialog/index'] = { routeName:'ai', icon:'chat-o' }`；
- 页面用 `mobile-ui`（Vant）+ `@mud/core/ai`，**不依赖** `@mud/ai`/antdv；
- 菜单 `Mobile = true` 与页面同批上线（未实现就置 true 会让首页出现死入口并触发 `APP 入口未映射组件` 告警）。
- 会话历史：左滑 `Popup` 列表（`useAiSessions` 分页 + 打开轮次 + 删除），打开历史前二次确认避免覆盖当前对话；
- 附件：原生 `file input`（移动端直接唤起相机/相册）→ `useAiAttachments` 走 `/ai/attachment`，首次发送前 `Dialog.confirm` 做第三方发送同意（与 PC 共用服务端同意状态）；
- 文本气泡 + 引用标签即可，不引 Markdown/高亮依赖（M4 首版不追求富文本）。

### 4.10 安全加固（D3，M4）

- 工具（已实施）：`ISystemDirectory` 新增 `GetScopedDeptsAsync` / `ListUsersInScopeAsync`（内部复用 `ApplyDeptDataPermissionAsync` / `ApplyDataPermissionAsync`，与后台列表同口径），`AiBusinessToolService` 只调用裁剪版本，权限码取 `ai:chat:use`；超管与无范围角色仍得全量，`SELF` 类范围在"仅部门列"语义下退化为 `1=0`（看不到他人部门，符合预期）。**不注入 `ICurrentUser`**——端口落在 Contracts、实现落在 Persistence.FreeSql，AI 框架不接触数据权限细节。
- 知识库（已实施文档口径）：`AiKnowledgeRetriever` 不存在 `UserId` 参数，"检索丢弃 UserId" 是误判；已在类注释写清"知识库为治理侧公开资产，可问性由智能体绑定 + 启用状态决定，不做行级过滤"，并指明未来若需部门私有库应在资产侧加归属维度。
- 验收用例（已落地）：`AiBusinessToolScopeTests` 断言工具只调用裁剪端口、条数上限收敛到 20、空范围为 `total=0` 而非全量。

---

## 5. 目标架构

### 5.1 分层

```
@mud/contracts/src/ai        ← DTO/类型（三端共享契约，零运行时依赖）
        │
@mud/core/src/ai             ← 对话状态机 + HTTP client（工厂注入，零 UI 依赖）
        │
   ┌────┴──────────────────────────────┐
@mud/ai/src/views (PC, antdv)      app/src/views/ai (mobile-ui)
   ├── admin 包裹 Page                └── 独立实现（复用 core/ai）
   └── home 包裹 Page（domain=biz）
```

> **硬约束（后续任何 AI 相关改动都适用）**：AI 能力必须复用 `@mud/core` 的运行时，不得自建网络层。
> - HTTP：一律用 `@mud/core/ai` 的 `createAiApi(runtime.http)`；禁止 `axios.create`、裸 `fetch`、另起 baseURL/拦截器。
> - 流式：一律走 `@mud/core/sse` 的 `postSseStream`（已处理鉴权头、事件解析、`SseStreamError` 归一）；禁止 `EventSource`（无法带 header、不能 POST）或自写 ReadableStream 解析。
> - 会话/偏好/同意/上传的状态机复用 `useAiChat`/`useAiSessions`/`useAiAttachments`，视图层只做渲染与交互，不复制"每轮一条 user 消息""回滚后重发"等规则。
> - 端差异通过注入表达（`AiChatDeps`/`AiDialogPlatform`/`AiUploader`），不通过 if-else 判断端类型，也不在共享包里读 `import.meta.env`。
> - 新增能力（如语音、富文本、埋点）优先在 `core/ai` 加端口/组合式函数，再由各端视图消费；确需新运行时基座时先扩展 `@mud/core`，而不是在 AI 包内做第二套。

### 5.2 关键扩展点（下沉必须预留）

1. **注入式依赖**：`http / token / clientId / confirm / upload / hasPermission / storage` 全部参数化；`@mud/core` 内禁止引用任何 admin 单例与 `@/`。
2. **上下文注入**：共享视图不持有 `Page` 外壳、不调 `window.modal`、不直连 `uploadApi`。
3. **受众校验双点**：列表过滤（可见性）+ 执行校验（安全性）。
4. **端域来源单一**：`ICurrentClientDomain`（`IClientPolicyReader` 之上），全仓只此一条链路。

### 5.3 与既有架构的一致性

- 后端：领域字段走聚合 + 显式映射 + ArchTests；种子只改 `InstallSeedData`（不新增 SQL）；新端口放 `Api.Contracts`、实现放 `Persistence.FreeSql`（沿用 `IClientPolicyReader` 同一位置）。
- 鉴权：遵守"默认 admin/pc，业务端显式放行"的既有客户端域约定；`access_path` 与 `[ClientAccess]` 双层同步。
- 前端：遵守共享包禁读 `import.meta.env`/`@/`、APP 禁依赖 PC UI 包的边界门禁；新包同步纳入门禁白名单。

---

## 6. 分期实施计划

> 顺序按"后端先通 → 契约下沉 → PC 复用 → 首屏体验 → APP → 安全加固"。每期结束必须门禁全绿才进入下一期。

### M0｜后端打通（D1a/D1b/D1c + D2 全量 + D4 后端部分）

**改动点**
1. `[ClientAccess("admin,biz","pc,app")]` → `AiChatController`、`AiSessionController`。
2. `InstallSeedData`：`BizAccessPath`/`AppAccessPath` 追加 AI 路径；`Clients` 注释更新。
3. 新增 `POST /ai/attachment`（`AiChatController`）+ 前端 api 模块 `uploadAiAttachment`。
4. `SysAiAgent.VisibleDomains` + `Create/UpdateVisibleDomains/AllowsDomain/NormalizeVisibleDomains`；`AiAssetEntityMappings` 增列；`SysAiAgentVo/Bo/SysAiAgentDraftBo` + Validator + `SysAiAssetMapper`；`AiAgentSeed` + `AiAssetSeedService`。
5. `AiPublishedAgent.VisibleDomains`；`AiAgentRuntimeReader.ListPublishedAsync(domain, ct)`；`AiRuntimeInfoProvider` 按域过滤；`MafAiChatClient.ResolvePublishedAgentAsync` 强制校验。
6. 新增 `ICurrentClientDomain` + `CurrentClientDomainAccessor`（`Persistence.FreeSql`）+ DI 注册。
7. 改名：菜单种子 / `[OperLog]` / `InstallSeedValidatorTests`。
8. 新增业务域「AI 对话」菜单种子（`Mobile=false`）。

**验收**：biz/app token 可调 `config`、`chat`、`chat/stream`、`session/**`、`attachment`；治理端点仍 403；`biz` 只拿到 `admin,biz,app` 的智能体；直传 `biz` 不可见 `agentId` 返回"智能体不可用"。

**门禁**：`ArchTests` / `UnitTests` / `ContractTests`（`MUDADMIN_CONTRACT_UPDATE=1` 重刷 OpenAPI 基线并审查）/ 离线 `IntegrationTests`。

### M1｜契约与逻辑下沉（D5 前半）

**改动点**：`contracts/src/ai/*`（含 `./ai` 导出）；`core/src/ai/*`（`createAiChat`/`createAiSessions`/`createAiAttachments` + client）；admin `index.vue` 切换到共享状态机；`hooks/__tests__` 随迁（迁移而非复制）。

**验收**：admin 对话行为零回归（流式/停止/重生成/编辑重发/附件/引用/追问推荐全部一致）；`admin/src/api/ai/chat/model.d.ts` 与 `hooks/use-ai-chat.ts` 删除。

**门禁**：`pnpm check:boundaries`、`typecheck`、`lint`、`test:unit`。

### M2｜PC 共享视图包 + 业务端接入（D6 同步）

**改动点**：新建 `packages/ai`（11 组件 + `agent-picker` 骨架 + `AiViewContext`，**移动**文件）；admin 页面改为包裹 `AiDialog`；home 新增 `views/ai/dialog/index.vue` + `sharedPages` 登记；`check-boundaries` 增 `@mud/ai`。

**验收**：admin / home 跑同一套 `AiDialog`，行为一致；`biz` 端菜单可见、可完整对话、可传附件；无重复文件（`check:dup` 通过）。

**门禁**：`pnpm check`（boundaries/dup/api-drift）、`typecheck`、`lint`、`test:unit`、`build:biz`。

### M3｜首屏体验 + 配置页治理（D4 前端 + D2 配置）

**改动点**：`agent-picker.vue` 卡片墙 + `openQuestions` 直发 + 单智能体跳过引导；`ai-dialog.vue` 引导态；`chat-header` 标题「AI 对话」；`agent/index.vue` 「适用端」列 + `agent-draft-modal.vue` 多选。

**验收**：首次进入先选卡片（多智能体）或直接进对话（单智能体）；配置页可改适用端并即时影响 `config` 返回。

**门禁**：`typecheck`、`lint`、`test:unit`（新增 picker/适用端用例）；后端 `ContractTests`（DTO 增字段）。

### M4｜APP 端 + 安全加固（D3）

**改动点**：APP `/ai` 页面（mobile-ui + `core/ai`）+ `ENTRY_DEFINITIONS` + 菜单 `Mobile=true`；工具/知识库数据范围加固。

**验收**：APP 宫格出现「AI 对话」，可流式对话与查看历史；越权工具用例被拦截。

**门禁**：`build:app:h5`、`check:boundaries`（APP 不得引用 `@mud/ai`）；`IntegrationTests` 越权用例。

---

## 7. 测试与门禁策略（可执行清单）

### 7.1 后端

| 套件 | 新增/调整用例 |
| --- | --- |
| `ArchTests` | 无新增规则；验证新端口落位（Contracts）+ 实现落位（Persistence）不触发分层红线 |
| `UnitTests/Install/InstallSeedValidatorTests` | 菜单名「AI 对话」；业务域 AI 菜单存在且 `Domain == BizDomain` |
| `UnitTests/AiAssetTests` | `SysAiAgent` 可见端规范化（去重/排序/非法值/空值回落 admin）、`AllowsDomain`；`AiPublishedAgent.VisibleDomains` 断言 |
| `ContractTests/SchedulerAiEndpointTests` | 新增 `/ai/attachment` 路由存在 + 匿名 401；重刷 `openapi.baseline.json` |
| `ContractTests/SeedPermissionCoverageTests` | 不变（`ai:chat:use` 复用；AI 目录仍 7 项） |
| 离线 `IntegrationTests/ClientIdCheckMiddlewareTests` | biz/app token 调 `/ai/config` 通过；biz 调 `/ai/model/list` 被拒；biz 调 `/ai/attachment` 通过（无 `system:oss:upload`） |
| 离线 `IntegrationTests`（新增） | `ai/chat` 直传业务端不可见 `agentId` → `ModelUnavailable`；`config` 只返回适用端智能体 |

### 7.2 前端

| 门禁 | 覆盖点 |
| --- | --- |
| `pnpm check:boundaries` | APP/mobile-ui 不得引用 `@mud/ai`；共享包无 `import.meta.env`/`@/` |
| `pnpm check:dup` | 迁移而非复制（组件/hooks 不得与旧路径并存） |
| `pnpm check:api-drift` | `api/ai/*` 与新后端契约一致 |
| `pnpm typecheck` / `lint` | 全量 |
| `pnpm test:unit` | `core/ai` 状态机（流式拼装/停止/降级/回滚重发/追问推荐解析）、`use-ai-attachments`（注入 upload）、`agent-picker`（单/多智能体分支）、admin 页面 smoke |

### 7.3 交付口径

后端五套门禁（Arch/Contract/Unit/Demo 不变/离线 Integration）+ 工作流套件不变全绿；前端 `lint + typecheck + test:unit` 全绿，M2 起追加 `build:biz`，M4 追加 `build:app:h5`。

---

## 8. 风险与待决策

| # | 风险/决策 | 说明 | 结论 |
| --- | --- | --- | --- |
| R1 | D3 数据权限范围 | 知识库无行级模型；工具仅有角色授权 | 降级为 P2：先做工具部门范围裁剪 + 明确知识库口径注释，不阻塞上线 |
| R2 | 分端维度 | 可见端（admin/biz/app）vs 业务应用（businessAppId） | 采用可见端；业务应用维度待业务应用目录成熟后再评估（菜单侧已可由 `BusinessAppId` 约束入口） |
| R3 | 改名波及 OperLog | 审计口径「AI 助手」→「AI 对话」 | 统一改名并同步测试；旧日志不迁移（未发布） |
| R4 | 共享视图包体积/耦合 | 11 个 antdv 组件进包后，admin 主题变量是否可用 | `@mud/ai` 依赖 `@mud/ui` 主题与 tailwind 语义类；构建验证 `build:admin`/`build:biz` |
| R5 | `visible_domains` 存储形态 | 逗号串 vs 关系表 | 逗号串（与 `sys_client.access_path`、`grant_type` 同构），演化为关系表时不影响读模型契约 |
| R6 | 单智能体的引导态 | 卡片墙只有一张卡体验差 | 单智能体直接进对话，卡片墙仅在 ≥2 时出现 |
| R7 | 契约基线更新 | 新增 `/ai/attachment` 与 DTO 字段会改基线 | 用 `MUDADMIN_CONTRACT_UPDATE=1` 重刷后**人工审查 diff**，只允许新增 |
| R8 | `@mud/ai` 与 `@mud/workflow` 的 `pcPackages` 维护 | 硬编码集合易漏 | 本期同步 `@mud/ai`、`@mud/ai/views`；后续可改为读取包 `package.json` 的 `peerDependencies` 标记 |

---

## 9. 影响面清单（文件级）

| 类别 | 位置 | 变更 |
| --- | --- | --- |
| 后端菜单种子 | `Infrastructure/Install/InstallSeedData.cs` | 改名；新增 `domain=biz` 的「AI 对话」菜单；客户端 `access_path` 追加 AI 路径 |
| 后端鉴权 | `Controllers/Ai/AiChatController.cs`、`AiSessionController.cs` | 类级 `[ClientAccess("admin,biz","pc,app")]`；新增加 `POST /ai/attachment` |
| 后端领域/映射 | `Domain/System/SysAiAgent.cs`、`Persistence/EntityMappings/AiAssetEntityMappings.cs` | `VisibleDomains` / `visible_domains` |
| 后端契约 | `Api.Contracts/Ai/AiAgentContracts.cs`（`AiPublishedAgent`、`AiAgentSeed`）、`Dtos/System/AiAssetDtos.cs`、`Context/ICurrentClientDomain.cs`（新） | 可见端字段 + 新端口 |
| 后端用例 | `Application/System/SysAiAgentCommands.cs`、`AiAssetValidators.cs`、`Persistence.FreeSql/ReadModels/System/AiAssetQueryHandlers.cs` | 保存/校验/映射可见端 |
| 后端运行时 | `Persistence.FreeSql/ReadModels/System/AiAgentRuntimeReader.cs`、`MudAdmin.Ai/Runtime/AiRuntimeInfoProvider.cs`、`MudAdmin.Ai/Chat/MafAiChatClient.cs` | 按域过滤 + 执行侧校验 |
| 后端种子服务 | `Persistence.FreeSql/Persistence/Repositories/AiAssetSeedService.cs` | 内置助手 `admin,biz,app` |
| 后端安全 | `MudAdmin.Ai/Tools/AiBusinessToolService.cs`、`Modules.AiKnowledge/Application/AiKnowledgeRetriever.cs` | 工具数据范围；知识库口径 |
| 后端测试 | `UnitTests/Install/InstallSeedValidatorTests.cs`、`UnitTests/AiAssetTests.cs`、`ContractTests/*`、`IntegrationTests/ClientIdCheckMiddlewareTests.cs` | 断言与用例 |
| 前端契约 | `packages/contracts/src/ai/*`（新）+ `package.json` exports | 类型单一来源 |
| 前端逻辑 | `packages/core/src/ai/*`（新）+ `package.json` exports | 工厂注入状态机 |
| 前端共享视图 | `packages/ai/*`（新，移动 admin 11 组件） | PC 对话视图 |
| 前端（admin） | `views/ai/assistant/index.vue`（薄外壳）、`chat-header.vue`、新增 `agent-picker`（包内）、`agent/index.vue`、`agent-draft-modal.vue` | 改名 + 引导态 + 适用端 |
| 前端（home） | `views/ai/dialog/index.vue`（新）、`router/access.ts` | 业务端入口 |
| 前端（app） | `views/ai/*`（新）、`router/index.ts`、`workspace/entries.ts` | 移动端入口 |
| 前端门禁 | `scripts/check-boundaries.mjs` | `pcPackages` 增 `@mud/ai` |
| 文档 | 本文件 + `ai-assistant-remediation-plan.md` / `ai-menu-permission-restructure-plan.md` 交叉引用 | 命名与多端说明 |

---

## 10. 实施进展（v2.1，2026-11-30）

> 完成即记录，未完成项显式标出，避免"文档已写完 = 已交付"的误判。

### 10.1 已完成（M0 + M1 + M2 + M3 + M4）

| 阶段 | 交付内容 | 验证 |
| --- | --- | --- |
| M0 | `AiChatController`/`AiSessionController` 类级 `[ClientAccess("admin,biz","pc,app")]`；客户端种子新增 `AiChatAccessPath`（biz/app 同步合并）；新增 `POST /ai/attachment` 上传端点；`SysAiAgent.VisibleDomains`（领域规范化 + `AllowsDomain`）落地到映射/VO/BO/草稿/种子；`IAiAgentRuntimeReader` 增加带 `domain` 的重载并在 `AiRuntimeInfoProvider`、`MafAiChatClient.ResolvePublishedAgentAsync` 双点强制；新增 `ICurrentClientDomain` + `CurrentClientDomainAccessor`；菜单改名「AI 对话」+ 业务域菜单种子 | `dotnet build -p:TargetFrameworks=net10.0`、`UnitTests`、`ArchTests`(85)、`ContractTests`(135)、`ClientIdCheckMiddlewareTests`(56) 全绿；OpenAPI/权限基线仅新增 `AiChatController.UploadAttachment` |
| M1 | `@mud/contracts/ai`（类型单一来源）；`@mud/core/ai`（`createAiApi`/`useAiChat`/`useAiSessions`/`useAiAttachments`，全部依赖注入）；admin hooks/model/api 迁出并删除 | `core` 19 个测试文件 146 用例通过（含对话状态机 14 个） |
| M2 | 新建 `@mud/ai`（11 组件迁移 + `AiViewContext` 注入 + `AiDialog`/`AgentPicker`）；admin 页改为 `<Page><AiDialog/></Page>` + `platform.ts`；home 新增 `views/ai/dialog/index.vue`；`check-boundaries` 的 `pcPackages` 纳入 `@mud/ai` | `pnpm check`（边界/查重/API 漂移）、`pnpm typecheck`、`pnpm lint`（0 error）、`pnpm test:unit` 全绿 |
| M3 | 首屏智能体卡片墙（多智能体才展示，单智能体直进对话，开场问题可直发）；`chat-header` 标题「AI 对话」；智能体配置页「适用端」列 + 草稿弹窗多选 | `@mud/ai` 组件单测通过；admin/home typecheck 通过 |
| M4 | APP `views/ai/AiChatView.vue`（Vant + `@/adapters/mobile-ui`，复用 `@mud/core/ai`：流式/停止/降级/上下文重置/追问；纯文本气泡 + 引用标签，不引入 x-markdown/prismjs）；静态路由 `/ai`（`MobileLayout` 子路由）；`ENTRY_DEFINITIONS['ai/dialog/index']` 宫格映射（Vant `chat-o`）；业务域菜单 `Mobile=true`；深链别名 `/assistant`、`/ai/assistant/index`、`/ai/dialog/index` → `/ai`，白名单加 `ai`；**会话历史抽屉**（`useAiSessions` 分页/打开/删除 + 切换确认）；**附件链路**（原生 file input → `useAiAttachments` → 首次发送同意 → 随轮次提交；上传进度百分比 + 失败原地重试） | APP 17 个测试文件全过（`ai-chat-view.test.ts` 6 例）；`core/ai` 43 例（新增进度/重试 3 例）；`workspace-entries`/`deep-link` 各补 1 例；`pnpm typecheck`、`pnpm lint`(0 error)、`pnpm check`、`build:app:h5` 全绿；后端 `Modules.Demo.Tests`(27)、`Modules.Workflow.Tests`(1002)、离线 `IntegrationTests` 子集(121) 回归通过 |
| D3 | `ISystemDirectory` 增裁剪读端口（`GetScopedDeptsAsync`/`ListUsersInScopeAsync`，实现内复用数据权限扩展）；`AiBusinessToolService` 只走裁剪端口 + 权限码 `ai:chat:use` + 空范围返回空树；工具描述标注范围语义；`AiKnowledgeRetriever` 补公开资产口径注释 | `AiBusinessToolScopeTests` 3 例；`UnitTests` 1389 全绿 |

### 10.2 未完成（后续排期）

| 项 | 状态 | 说明 |
| --- | --- | --- |
| APP 附件上传（图片/文档） | 已完成 | 原生 `file input` + `useAiAttachments` + 首次同意弹窗；上传失败以红色 chip 保留可移除，不阻塞文本发送 |
| APP 会话历史列表 | 已完成 | `Popup` 左滑抽屉：分页加载、点击回填轮次、删除确认；切换前二次确认 |
| 已部署库的 `visible_domains` 列 | 自动 | `UseAutoSyncStructure(true)` 自动补列，默认值 `admin`（治理侧保守） |
| 移动端/业务端"切换智能体"交互 | MVP 已可用 | APP 用 `Dialog.confirm`、home 用 `window.confirm`；后续可换 ActionSheet，接口 `platform.confirm` 已预留 |
| 附件进度与重试（三端） | 已完成 | `AiUploader` 增可选 `onProgress`（底层透传 `onUploadProgress`，不支持时退化为"上传中…"）；`AiPendingAttachment` 保留原始 `file` 并新增 `retry(uid)`；APP chip 显示百分比、失败点击重传，PC `attachment-chip` 同步（进度 + `RedoOutlined` + 点击重试）。**不做断点续传**：单文件上限 10MB，收益低于复杂度 |
| PC 附件权限文案 | 已修正 | 附件已改走 `/ai/attachment`（只需 `ai:chat:use`），原"缺少 system:oss:upload 权限"提示会误导排障，改为"管理员未开启对话附件" |
