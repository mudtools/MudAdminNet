# AI 技能体系能力加强方案

| 项 | 内容 |
|---|---|
| 文档版本 | v1.1 |
| 状态 | 已评审 / 实施中 |
| 适用代码 | `backend/framework/MudAdmin.Ai/**`（`Tools/Sources/SkillToolSource.cs`、`Tools/AiSkillToolBuilder.cs`、`Tools/AiTurnToolScope.cs`、`Tools/AiToolKeys.cs`、`Tools/AiToolCatalog.cs`）、`backend/framework/MudAdmin.Application/System/AiSkills/**`（`AiSkillZipValidator.cs`、`SkillFrontmatterParser`、`SysAiSkillCommands.cs`）、`backend/framework/MudAdmin.Domain/System/SysAiSkillVersion.cs`、`backend/framework/Mudadmin.Persistence.FreeSql/**`（`AiSkillCatalog.cs`、AI 读模型）、`backend/framework/MudAdmin.Api.Contracts/Ai/**`、`backend/framework/MudAdmin.SharedKernel/Options/AiOptions.cs`、`backend/hosts/MudAdmin.Api/Controllers/Ai/AiSkillController.cs`、`frontend/admin/src/views/ai/skill/**` |
| 依据 | 《技能包缺陷修复与能力完善方案》终态（`sys_ai_skill` + `sys_ai_skill_version`）；`docs/需求说明-05-AI.md`；2026-12-18 技能体系能力评估（知识注入器定位、资源不可达、治理语义缺失） |
| 前提 | 不引入脚本/shell 执行环境；技能包仍为「提示词指令包 + 只读资源」；沿用既有工具授权、提案确认、配额与审计口径 |
| 交付定义 | 后端 `./tools/gate.ps1` 全绿；前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿；`backend/config.manifest.json` 同步新增键；`docs/需求说明-05-AI.md` 同步 |

---

## 0. 结论摘要

| 视角 | 结论 |
|---|---|
| 产品经理 | 技能当前只能"告诉模型怎么做"，带不了模板/规则/示例，也无法说明"我需要哪些工具"。本方案补三件事：技能资源可让模型按需读取、技能可声明意图与工具依赖、多技能加载有预算与优先级。模型获得的仍是知识与数据，不是执行力。 |
| 系统架构师 | 根因是技能被建模为「零参数纯文本注入器」（`SkillToolSource.cs:50-62`），资源只在管理端可读（`AiSkillController.ResourceContent`），运行期 `AiPublishedSkill.Resources` 只有路径+摘要。终态把技能升级为「可治理的知识与依赖声明层」：资源读取走独立工具与独立预算；元数据随版本快照冻结；依赖一致性在上传/编辑/发布三处校验。不破坏既有安全边界（nonce 边界、扩展名白名单、不执行脚本均保留）。 |
| 实施负责人 | 五个批次可独立交付：B0 元数据与配置 → B1 `skill_read_resource` → B2 依赖校验与授权推断 → B3 轮级预算/参数化 → B4 可观测与 MCP 声明。每批都有独立退出标准，互不阻塞。 |

---

## 0.1 三视角评审结论（2026-12-19，已并入本方案）

### 高级程序员视角

- **问题真实性**：F-2 / F-3 / F-5 与代码一致（`SkillToolSource.cs:50-62` 确为零参数纯文本函数；`AiPublishedSkill.Resources` 仅 `Path/Bytes/Summary`；`SkillFrontmatterParser` 丢弃 name/description 之外的键），「资源运行期不可达」成立，方案必要。
- **实现级遗漏（必须补）**：`AiSkillZipValidator.RebuildZip` 当前只写 `name/description` 两个 frontmatter 键。若元数据声明在 frontmatter，在线编辑重建 ZIP 会**静默丢弃全部新增元数据**。终态要求 `RebuildZip` 接收完整 frontmatter 并重建，编辑入参变更时以新入参为准合并。
- **冗余核查**：`metadata_json` 与 `resource_manifest_json` 语义不同（技能级声明 vs 文件清单），不是重复建模；`skill:read-resource`（读取通道授权）与 `skill:{name}`（技能可见性授权）是两层不同授权，均必要。
- **修正 1（变量白名单）**：仅保留 `user_name` / `dept_name` / `current_date`。`tenant_name` 无租户体系来源、`report_title` 无会话标题上下文，列入白名单只会落入「未知变量保留」分支，属装饰性字段，删除。
- **修正 2（冲突判定）**：「tags 高度重叠」不可判定、不可测试，量化为 **`intents` 交集非空 且 `tags` 的 Jaccard 相似度 ≥ 0.5**。
- **修正 3（指标存储）**：技能装配/引导事件**不落 `sys_ai_usage`**。该表是模型调用计费口径（Calls / Failures / Token 聚合），混入装配事件会放大 Calls、污染运营看板；改为独立事件表 `sys_ai_skill_event`（项目未发布，无兼容负担，一步到位）。

### 系统架构师视角

- **闭环缺口**：原方案后端链路完整，但编辑链路未承载元数据（入参 / 重建 / 回显三处都要补）；授权页需能稳定列出 `skill:read-resource`；发布体检 Warning 需在智能体发布确认弹窗可读。
- **`skill_read_resource` 采用独立工具来源 `SkillResourceToolSource`**：若挂在 `SkillToolSource` 下，「零启用技能」时授权页不列该工具，角色永远无法授权；独立来源始终注册（受 `Ai:Skill:Enabled` 与 `requiresGrant` 双重约束），授权面稳定。
- **运行时形态**：轮内资源缓存与预算挂 `AiTurnToolScope`（新增 `SkillResourceCache` / `SkillResourceBudget`），生命周期严格等于轮次，与文档读取预算同构分账。
- **校验依赖落地**：`bound_tools` 存在性用 `IAiToolGrantProvider.ListAsync()` 的全量 ToolKey（与 `SkillPublishRule` 同口径）；`required_permissions` 需为 `ISysMenuRepository` 增加「全部启用权限码」查询；`mcp_server_ids` 用 `IAiMcpServerDirectory.ListEnabledAsync()`。三者均为可选端口，未装配时退化为仅结构校验（沿用 `AiCapabilityResolver.SingleOrNone` 模式），不阻断主流程。

### 质量保障视角

- **可落地性**：测试计划方向正确，补充三项必测——回滚复制元数据的等价性用例；编辑后 `RebuildZip` frontmatter 完整性用例；指标查询的时间窗半开区间 `[begin, end)` 用例。
- **断言降级**：ArchTest 断言「bound_tools 必须存在于工具目录快照」需要维护一份工具键快照，成本高且易漂移，降级为单元测试矩阵（真实工具名集合 + 越界样本），ArchTest 只保留 `skill_*` 工具 `requiresGrant=true` 与「资源读取无落盘 IO」两类低成本断言。
- **契约**：新增指标端点落 OpenAPI `tool` 分组；本方案不新增权限码，`permissions.baseline.json` 不应变化（工具键不是权限码）。

---

## 1. 现状基线与问题

| 编号 | 事实 | 证据 |
|---|---|---|
| F-1 | 技能包安全边界：仅允许提示词指令包 + 只读资源；扩展名白名单 `.md/.txt/.json/.csv/.yaml`；校验器注释明确「不支持任意脚本执行」 | `AiOptions.cs:127-154`；`AiSkillZipValidator.cs:23-32` |
| F-2 | 运行期技能工具是**零参数纯文本函数**：返回「元信息 + 资源清单摘要 + 正文」，带 nonce 边界与伪造标记中和 | `SkillToolSource.cs:50-62`；`AiSkillToolBuilder.cs` |
| F-3 | 技能资源**运行期不可达**：仅管理端预览（`GET /ai/skill/versions/{versionId}/resources`）；`AiPublishedSkill.Resources` 仅 `Path/Bytes/Summary` | `AiFoundationDtos.cs:81-85`；`SysAiSkillVersion.cs:187-189`；`AiSkillController.cs:153` |
| F-4 | 资源读取能力已存在且带防护（白名单扩展名、单文件上限、UTF-8 解码、路径匹配），但未服务智能体 | `AiSkillZipValidator.cs:207-242`（`ReadTextResource`） |
| F-5 | frontmatter 只解析 `name` / `description`，无意图、工具依赖、变量等元数据 | `AiSkillZipValidator.ParseSkillMd` → `SkillFrontmatterParser` |
| F-6 | 技能授权键 `skill:{name}` 且 `requiresGrant=true`；工具装配受 ask 模式与自动运行写白名单裁剪 | `AiToolKeys.cs:18-19`；`AiToolDescriptors.cs:23-24`；`AiToolCatalog.cs:194-228` |
| F-7 | 轮级预算已有成功先例：文档读取预算与通用工具预算分账，由 `AiTurnToolScope` 捕获传参 | `AiTurnToolScope.cs:7-18`；`AiDocumentToolService.cs:80-143` |
| F-8 | 版本快照不可变、智能体绑定冻结到版本 ID、发布快照按启用版本读取 | 《技能包缺陷修复与能力完善方案》§4.3 |
| F-9 | 防注入机制完整：每次注入随机 nonce、正文中和伪造边界、单工具注入上限 | `AiSkillToolBuilder.cs` |
| F-10 | AI 用量埋点已有场景常量与记录器 | `AiUsageScenes.cs:10`；`AiUsageRecorder.cs` |
| F-11 | MCP 工具按服务 ID 过滤、跨服务同名隔离、授权键含服务 ID | `McpToolSource.cs` |

**核心问题一句话**：技能管「知道什么」，管不了「能做什么」——L1 只说不做、L2 不能新增能力、L3 不带治理语义、L4 资源不可达、L5 组合编排弱、L6 无长时/异步/外部进程（最后一项为刻意排除）。

---

## 2. 目标与非目标

### 2.1 目标

| 编号 | 目标 | 成功标志 |
|---|---|---|
| G-1 | 技能可携带数据型资源，模型可按需读取（模板、规则表、少样本示例） | `skill_read_resource` 可用；受白名单/预算/授权约束 |
| G-2 | 技能具备结构化元数据（意图、工具依赖、参数变量、优先级）并可被目录与授权页消费 | 元数据随版本快照冻结；上传/编辑可声明 |
| G-3 | 技能声明的工具依赖可校验、可提示、可归因，消除「技能可见但干不了活」的静默失败 | 未知工具键拒发；发布体检给出 `skill_tool_not_granted` |
| G-4 | 多技能加载有轮级预算与确定性优先级，避免上下文挤占 | 超出预算按序裁剪并留痕 |
| G-5 | 技能运营有数据：加载量、涉及会话、引导工具调用可统计 | 只读指标端点可用 |
| G-6 | 文档处理能力按「知识型技能 + 原生工具」双层落地（docx/pdf/pptx） | 方向登记，细节另方案 |

### 2.2 非目标

- 不开放脚本/可执行资源，不支持资源在线编辑或替换（维持《技能包缺陷修复与能力完善方案》的非目标）。
- 不做图灵完备 DSL/表达式求值（参数化仅限白名单变量替换）。
- 不做技能市场/分享、多人协同、分支合并。
- 不让技能授权脱离工具授权（技能依赖工具、工具依赖角色的单向链不变）。
- 不让技能声明直接驱动 MCP 装配（本期只做依赖可见性与体检提示）。
- 不把二进制资源注入模型上下文（只放行文本；二进制走业务工具如文档下载）。

---

## 3. 设计原则

1. **资源是数据，不是代码**：资源永远只读、只进上下文、永不执行、永不落盘为可执行资产。
2. **能力来自一方工具，技能只声明依赖**：技能可以声明"我需要 X 工具"，但不能自己获得 X。
3. **一切可校验**：新增约束必须有门禁（ArchTest / ContractTests / 单测），否则视为未完成。

---

## 4. 功能设计

### 4.1 F1 · `skill_read_resource` 工具（P0）

**定位**：把 F-4 已存在的能力接入运行期，让技能真正"携带"资料。

**工具契约**

| 项 | 值 |
|---|---|
| 工具名 | `skill_read_resource`（满足 `^[a-zA-Z0-9_-]{1,64}$`） |
| 授权键 | `skill:read-resource`（新增，`AiToolKeys`，`requiresGrant: true`） |
| 读写属性 | `WritesData = false`（只读，ask 模式下保留） |
| 入参 | `skillVersionId`（long，对外字符串）、`path`（相对路径）、`offset`（默认 0）、`limit`（默认 2000，硬上限 `Ai:Skill:MaxResourceCharsPerRead`） |
| 出参 | 与正文一致的 nonce 边界包裹：路径、字节数、偏移、本次返回字符数、是否截断、正文（不可信内容提示语沿用现有 hint 口径） |
| 错误码 | `skill_not_bound` / `skill_unavailable` / `skill_resource_forbidden_extension` / `skill_resource_not_found` / `skill_resource_too_large` / `skill_resource_unreadable`（非 UTF-8 文本）/ `tool_budget_exhausted` |

**运行时行为**

1. 校验 `skillVersionId` 属于当前会话技能集（`AiToolSourceContext.SkillRefs` 或 `IncludeAllSkills` 全量），且父技能启用、版本未删除；否则 `skill_not_bound`。技能集解析与 `SkillToolSource` 共用 `AiSkillSelection.ResolveEnabledIdsAsync`，避免两处口径漂移导致越权或漏挂。
2. 工具恒定登记（无启用技能时授权页也能看到并授权）；运行期再按 `skill:{name}` 做技能级授权二次校验，超管绕过；读取 ZIP：`AiSkillPackageStore.ReadZipAsync(version.ZipOssId)`。
3. 解析资源：复用 `AiSkillZipValidator.ReadTextResource`（白名单扩展名、`MaxEntryBytes`、UTF-8 解码、路径大小写不敏感匹配）；路径先经 `NormalizeEntryPath` 归一化，拒绝穿越/绝对路径/盘符。
4. 分页：按 `offset/limit` 切分字符（按 Unicode 标量切分，避免切断代理对）；超单文件上限不整体返回。
5. 包装：复用 `AiSkillToolBuilder` 的 `CreateNonce` / `BuildStartMarker` / `BuildEndMarker` / `NeutralizeMarkers`，把资源正文视为不可信内容。

**轮级预算（新增 `AiTurnToolScope.SkillResourceBudget`）**

| 配置键 | 默认 | 说明 |
|---|---|---|
| `Ai:Skill:MaxResourceReadsPerTurn` | 10 | 单轮资源读取次数 |
| `Ai:Skill:MaxResourceCharsPerTurn` | 20000 | 单轮资源读取总字符 |
| `Ai:Skill:MaxResourceCharsPerRead` | 8000 | 单次调用返回上限 |

与 `DocumentBudget` 分账，互不占用。

**性能**：轮内按 `(skillVersionId, path)` 缓存资源文本（`AiTurnToolScope` 内字典），同一轮重复读取命中缓存，不重复读 OSS/解 ZIP。缓存生命周期严格等于轮次。

**安全**：不写盘、不落临时目录、不进执行路径；仅白名单文本扩展名；单文件 ≤ `MaxEntryBytes`；全链路 nonce 边界；`[OperLog]` 记录调用（工具调用日志沿用现有口径）。

### 4.2 F2 · 技能结构化元数据（P0）

**定位**：让技能从"黑盒文本"变为"可被发现、可推断依赖、可预算编排"的声明式资产。

**frontmatter 扩展（全部可选，兼容旧包）**

```yaml
---
name: contract-review
description: 合同审查技能
version: 1.2.0              # 技能自述版本，仅展示用，区别于平台 version_no
tags: [合同, 法务]          # ≤10
intents: [合同审查, 条款提取] # ≤10，用于路由与冲突检测
priority: 10                # int，默认 0，预算裁剪时的排序依据
bound_tools:                # ≤20，必须是已注册工具键
  - business:query_contract
required_permissions:       # ≤10，必须是已登记权限码
  - document:document:upload
mcp_server_ids: []          # 依赖提示（本期不驱动装配）
variables: [tenant_name, dept_name]  # ≤20，参数化白名单
---
```

**存储**：`sys_ai_skill_version.metadata_json`（longtext null）。常量：`MaxMetadataChars = 8_000`、`MaxTags = 10`、`MaxIntents = 10`、`MaxBoundTools = 20`、`MaxRequiredPermissions = 10`、`MaxMcpServerIds = 10`、`MaxVariables = 20`、`MaxVariableLength = 50`。元数据随版本快照冻结，编辑生成新版本时随正文一起重建。

**解析与校验**：`SkillFrontmatterParser` 扩展为解析可选字段；新增领域记录 `AiSkillMetadata` 承载校验逻辑（未知键、超长、类型错误给出中文诊断）。校验在**上传、在线编辑、回滚**三处统一执行（回滚复制元数据，等价于重新校验）。

**消费方**

- `AiPublishedSkill` 增加 `Metadata`；`SkillToolSource` 注入时在正文头部附「依赖工具：… / 依赖权限：…」一行（计入 `MaxInjectChars`）。
- 授权页与技能详情展示依赖清单。
- 发布体检与运行期诊断使用（见 F3、F4）。

### 4.3 F3 · 依赖一致性校验与授权推断（P0）

| 时机 | 行为 | 级别 |
|---|---|---|
| 上传 / 编辑 / 回滚 | `bound_tools` 含未注册工具键 → 拒绝，提示「技能声明的工具不存在：X」 | 阻断 |
| 上传 / 编辑 / 回滚 | `required_permissions` 含未登记权限码 → 拒绝 | 阻断 |
| 上传 / 编辑 | `mcp_server_ids` 指向不存在/未启用的服务 → 拒绝 | 阻断 |
| 智能体发布体检 | 技能已绑定但 `skill:{name}` 未授权 → 沿用既有 `skill_not_granted` Warning | Warning |
| 智能体发布体检 | 技能声明的 `bound_tools` 中有工具不在角色授权集 → `skill_tool_not_granted` Warning（列出缺失键） | Warning |
| 运行期装配 | 会话实际可用工具缺少技能声明的 `bound_tools` → Info 日志（含技能名与缺失键），不报错 | 日志 |

**设计意图**：把「技能可见但干不了活」的静默失败变为显式信号；同时不把技能变成绕过工具授权的旁路（缺失即提示，不自动放行）。

### 4.4 F4 · 轮级预算与冲突治理（P1）

**新增配置**

| 配置键 | 默认 | 说明 |
|---|---|---|
| `Ai:Skill:MaxTotalInjectCharsPerTurn` | 24000 | 本轮全部技能注入共享预算（含元信息、依赖行、正文） |
| `Ai:Skill:MaxSkillsPerTurn` | 5 | 本轮最多装载技能数 |

**装配顺序**（确定性，避免模型侧随机）：显式 `SkillRefs` 优先 → `priority` 降序 → `version_no` 降序。超预算时按序裁剪，被裁技能记入轮次诊断日志（含技能名、被裁原因：数量/字符）。

**冲突检测**：同 `intents` 交集非空且 `tags` 的 Jaccard 相似度 ≥ 0.5 的技能，在启用/发布时给 Warning（管理端提示「技能 A 与 B 用途重叠」），不阻断（判定式必须可计算、可测试，评审修正 2）。

**可观测**：装配结果（装载了哪些、裁掉哪些）进入轮次诊断，供排障。

### 4.5 F5 · 参数化注入（P1）

- 语法：仅 `{{var}}`；`var` 必须在技能元数据 `variables` 白名单内。
- 取值来源（服务端，禁用 `DateTime.Now`，统一 `TimeProvider`）：`user_name`（按登录态经用户查询端口解析昵称）/ `dept_name`（登录态部门名快照）/ `current_date`（YYYY-MM-DD）。不设 `tenant_name` / `report_title`：项目无租户体系与会话标题上下文，列入白名单只会落入「未知变量保留」分支（评审修正 1）。
- 替换时机：`AiSkillToolBuilder.BuildContent` 内，在 nonce 边界**之后**、预算截断**之前**；未知变量保留原样并记 Warning。
- 明确不支持：条件、循环、表达式、资源引用内联。资源内容一律走 F1 工具（保持单一读取口径与预算）。

### 4.6 F6 · 技能效果可观测（P1）

- 新增事件类型常量（`skill_load` / `skill_trimmed` / `skill_guided_tool`），装配时记录事件（会话 ID、技能版本 ID、注入字符数、是否被裁剪、引导工具名）。事件落独立表 `sys_ai_skill_event`，不进 `sys_ai_usage` 计费口径（评审修正 3）。
- 引导工具调用归因：技能声明的 `bound_tools` 中任一工具在本轮被调用 → 该技能计一次引导调用（按轮去重）。
- 新增只读端点 `GET /ai/skill/{skillId}/metrics`（查询参数 `params[beginTime/endTime]`），返回：加载次数、涉及会话数、引导工具调用数、被裁剪次数。Query 实现放 `*ReadModels`，遵循 CQRS。
- 权限沿用 `ai:skill:list`；端点加 `[OperLog]`。

### 4.7 F7 · MCP 依赖声明（P1）

- 元数据 `mcp_server_ids` 只做**依赖可见性**：发布体检 Warning「技能依赖的 MCP 服务未启用/未授权」。
- 装配来源仍以智能体快照 `McpServerIds` 为准（`McpToolSource` 不变），避免出现"技能声明"与"智能体快照"双重真相。
- 未来若要技能自带 MCP，单独立项并明确优先级规则。

### 4.8 F8 · 文档能力双层路线（P2，方向登记）

- docx/pdf/pptx 的领域知识（格式要点、排版规范、QA 流程）以**纯知识型技能**导入——正文为 `.md`、附带 `.txt/.json/.csv` 资源，天然符合现有白名单与安全边界。
- 执行侧由 `MudAdmin.Documents` 扩展承担（PPT 生成/编辑、PDF 页面操作、docx 结构化编辑），AI 侧仅需把 `propose_document` 的 format 放开，并补生成物渲染检查工具。
- 本方案不展开该部分，另立文档；此处仅确保技能侧预留 `bound_tools` 声明能力（F2/F3 已覆盖）。

---

## 5. 数据模型变更（CodeFirst 自动同步，无手写 DDL）

**`sys_ai_skill_version` 新增**

| 字段 | 类型/长度 | 约束/说明 |
|---|---|---|
| metadata_json | longtext null | 技能元数据（frontmatter 可选字段），随版本快照冻结；上限 `MaxMetadataChars`；旧包为空时消费方按空对象处理 |

**新增 `sys_ai_skill_event`（技能运营事件，CodeFirst 同步）**

| 字段 | 类型/长度 | 约束/说明 |
|---|---|---|
| id | long | 雪花主键 |
| skill_id / skill_version_id | long | 归因技能与版本 |
| session_id | varchar(64) null | 触发会话；预览 / 后台装配为空 |
| event_type | varchar(32) | `skill_load` / `skill_trimmed` / `skill_guided_tool` |
| tool_name | varchar(128) null | 引导调用归因的工具名 |
| chars | int null | 加载 / 裁剪事件记录的注入字符数 |
| user_id / create_time | | 审计口径与用量表一致 |

索引：`(skill_id, create_time)`、`(skill_version_id)`。`chars` / `tool_name` 仅对应事件类型有值，聚合查询按 `event_type` 过滤。

`sys_ai_skill` 与 `ai_agent_skill_ref` 不变。

**领域常量（`SysAiSkillVersion`）**：新增 `MaxMetadataChars = 8_000` 及元数据子项上限（见 §4.2）；`Create` 方法签名扩展 `metadataJson`，并在领域层校验长度与结构（`AiSkillMetadata`）。`AiSkillZipValidator.RebuildZip` 同步扩展为完整 frontmatter 重建（编辑入参含元数据时以新入参为准）。

**新增领域记录**：`AiSkillMetadata`（`[NonPersistentDomainType]`，与 `AiSkillResourceEntry` 同风格），字段：`Version`、`Tags`、`Intents`、`Priority`、`BoundTools`、`RequiredPermissions`、`McpServerIds`、`Variables`；提供 `Validate(...)` 返回中文诊断列表。

**新增 AI 工具与端口**

- `AiToolKeys.SkillResourceRead = "skill:read-resource"`。
- `SkillToolSource` 注册第二个函数 `skill_read_resource`（或拆分为独立 source，实施时按装配复杂度定）。
- 端口：`AiSkillZipValidator.ReadTextResource` 直接复用；OSS 读取经新增 `IAiSkillPackageReader`（由 `AiSkillPackageStore` 实现）复用，避免 AI 适配器依赖应用层具体类导致单装配 DI 不可解析。

---

## 6. 配置项清单（须登记 `config.manifest.json`）

| 键 | 默认 | 消费者 |
|---|---|---|
| `Ai:Skill:MaxResourceReadsPerTurn` | 10 | `AiSkillOptions` → F1 轮级预算 |
| `Ai:Skill:MaxResourceCharsPerTurn` | 20000 | 同上 |
| `Ai:Skill:MaxResourceCharsPerRead` | 8000 | 同上，单次返回上限 |
| `Ai:Skill:MaxTotalInjectCharsPerTurn` | 24000 | F4 装配预算 |
| `Ai:Skill:MaxSkillsPerTurn` | 5 | F4 装配数量上限 |

既有 `Ai:Skill:Enabled / MaxPackageBytes / MaxEntryBytes / MaxEntries / MaxTotalUncompressedBytes / AllowedExtensions / MaxInjectChars` 不变。所有新键由 `ConfigManifestArchitectureTests` 双向校验（叶子键登记 + 键真实存在）。

---

## 7. 安全与治理边界（汇总）

| 边界 | 落实方式 |
|---|---|
| 资源只读、不执行 | 白名单扩展名 + 只读 API + 不落盘 + 无进程抽象 |
| 防注入 | 复用 nonce 边界与伪造标记中和（`AiSkillToolBuilder`） |
| 预算可控 | 轮级次数/字符双预算，与文档预算分账 |
| 授权可控 | `skill:read-resource` 需角色授权；技能依赖工具纳入发布体检 |
| 审计 | 新增端点 `[OperLog]`；资源读取沿用工具调用日志 |
| 内容不可信 | 资源正文按不可信处理（hint + 边界），与正文同口径 |
| 时间 | 参数化 `current_date` 使用 `TimeProvider`，禁止 `DateTime.Now` |

---

## 8. 测试与门禁计划

### 8.1 后端

| 类型 | 用例要点 |
|---|---|
| 单元（解析） | frontmatter 可选字段全缺省/部分/全量；非法 JSON 元数据、超长、类型错误、未知工具键/权限码诊断文案 |
| 单元（F1） | 正常读取与分页（含代理对边界）；非白名单扩展名拒绝；越界 offset/limit；超预算错误码；未绑定技能拒绝；轮内缓存命中 |
| 单元（F3） | 上传/编辑/回滚三处校验矩阵；发布体检 Warning 触发条件 |
| 单元（F4） | 装配排序确定性；超数量/超字符裁剪顺序；冲突 Warning |
| 单元（F5） | 变量替换白名单、未知变量保留、`current_date` 使用 TimeProvider |
| 集成 | 真实 ZIP：上传 → 发布 → 会话绑定 → 工具读取资源 → 停用技能后不可读；缓存在轮次结束失效 |
| 契约 | 新端点落 OpenAPI 分组；权限码与 `permissions.baseline.json` 对齐；工具键进入授权页清单 |
| 架构 | ArchTest：技能元数据引用的工具键必须存在于工具目录快照；`skill_*` 工具 `requiresGrant=true`；技能 ZIP 白名单不含可执行扩展名；资源读取路径无落盘 IO（新增断言或复用既有源码扫描） |

### 8.2 前端

| 位置 | 用例要点 |
|---|---|
| `views/ai/skill/**` | 上传弹窗展示元数据字段（可选）与示例；编辑弹窗支持元数据；详情展示依赖工具/权限/MCP 与依赖缺失提示 |
| 智能体弹窗 | 发布体检出现 `skill_tool_not_granted` 时展示缺失工具并支持跳转授权页 |
| i18n | 新增文案中英同步（`pages/ai/skill.json`） |

### 8.3 门禁

- 后端 `./tools/gate.ps1` 全绿；前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿。
- `config.manifest.json` 新键同步（ConfigManifestArchitectureTests）。
- 缺环境用例必须 `Skip.If(...)` 显式跳过。

---

## 9. 实施批次

| 批次 | 内容 | 退出标准 |
|---|---|---|
| B0 · 模型与配置 | `metadata_json` 字段、`AiSkillMetadata` 解析与常量、5 个配置键登记与 Options 类、实体映射/启动同步 | 构建通过；既有技能上传/编辑用例不回归（旧包无元数据） |
| B1 · F1 资源读取 | `skill_read_resource` 工具、轮级预算与缓存、错误码、工具键与授权页 | 单测/集成全绿；gate.ps1 绿 |
| B2 · F2/F3 依赖校验 | 元数据解析/落库/消费（含 `RebuildZip` 完整 frontmatter）、上传/编辑/回滚三处校验、发布体检 Warning、授权页依赖展示 | 校验矩阵单测全绿；契约基线更新 |
| B3 · F4/F5 编排 | 轮级总预算与装配顺序、冲突 Warning（Jaccard ≥ 0.5）、参数化替换（3 个变量） | 装配与替换单测全绿 |
| B4 · F6/F7 运营 | `sys_ai_skill_event` 事件表与写入、指标查询端点（CQRS ReadModels）、MCP 依赖提示 | 端点契约通过；指标查询 CQRS 归位 |
| B5 · 前端同步 | 技能详情/编辑弹窗元数据回显与编辑、上传示例、智能体发布体检 Warning 文案、i18n 中英同步 | 前端 lint/typecheck/test:unit 全绿 |
| B6 · F8 文档双层 | 另方案（本文件仅登记方向） | — |

---

## 10. 验收清单

1. 上传含元数据的技能：目录/详情可见意图、依赖工具、变量；旧包（无元数据）行为完全不变。
2. `skill_read_resource` 可分页读取技能附带文本资源；非白名单扩展名被拒；未绑定技能被拒；超预算返回 `tool_budget_exhausted`；同轮重复读取命中缓存。
3. 资源正文以 nonce 边界注入，伪造边界被中和。
4. 声明不存在工具键的技能无法上传/编辑/回滚；发布体检对"技能依赖工具未授权"给出 Warning。
5. 多技能超预算时按 `priority → version_no` 确定性裁剪，被裁技能有日志。
6. `{{user_name}}` / `{{dept_name}}` / `{{current_date}}` 在注入前替换；未知变量保留并告警；`current_date` 取自 `TimeProvider`。
7. 指标端点返回加载/会话/引导调用/裁剪计数；Query 位于 ReadModels。
8. 新增配置键均已登记；`./tools/gate.ps1` 与前端三项门禁全绿。

---

## 11. 关键决策与风险

| 决策/风险 | 说明与应对 |
|---|---|
| 为什么资源读取做成独立工具而不是"资源全文注入" | 全文注入会顶爆 `MaxInjectChars` 且无法按需；独立工具 + 分页 + 预算，与文档读取工具同构，复用既有轮级预算范式 |
| 为什么元数据放版本快照而非技能资产层 | 绑定冻结到版本 ID（F-8）；编辑生成新版本时元数据随之演进，回滚即回到旧声明，语义自洽 |
| 未知工具键为什么拒发而非降级 Warning | 与项目"违反即红"的交付定义一致；放行会让技能长期处于"声明了却不存在"的漂移态，运营成本高 |
| 为什么 `{{resource:...}}` 不内联 | 保持资源读取单一入口与统一预算；内联会让正文注入量不可控 |
| ZIP 读取性能 | 每轮首次读取付出 OSS + 解压成本；轮内缓存规避重复；必要时后续可加目录级本地缓存（另立项） |
| 元数据 schema 漂移 | 版本化 schema（`schemaVersion` 字段预留）；解析器对未知字段宽容、对已知字段严格 |
| 指标存储选型 | 独立事件表 `sys_ai_skill_event`（评审修正 3）：`sys_ai_usage` 是模型调用计费口径，混入装配事件会污染 Calls/Token 聚合；项目未发布，无历史数据兼容负担；聚合性能不足时再按日聚合 |
| 与既有技能包方案的关系 | 本方案是《技能包缺陷修复与能力完善方案》终态之上的增量；不改表命名、不改工具名 `skill_{name}`、不改授权键 `skill:{name}` 主口径（仅新增 `skill:read-resource`） |

---

## 12. 文档同步（实施时执行）

- `docs/需求说明-05-AI.md`：FR-6.17 相关段落补充技能元数据、资源读取工具、轮级预算与指标端点；附录「文件型技能包」同步安全边界（资源只读、不执行脚本）不变式。
- `backend/config.manifest.json`：新增 5 个 `Ai:Skill:*` 键及消费者说明。
- 前端：`views/ai/skill/**` 与 `api/ai/skill/**`、i18n（`pages/ai/skill.json`）同步；权限码沿用 `ai:skill:list` / `ai:skill:manage`。
- 若新增指标端点在 ContractTests 基线中产生差异，随批次一并更新并保持评审记录。
