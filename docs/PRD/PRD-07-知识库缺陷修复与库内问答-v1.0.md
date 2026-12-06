# PRD-07 · AI 知识库缺陷修复与库内问答能力完善

| 项 | 内容 |
|---|---|
| 文档版本 | **v2.0（评审后定稿，已按本文实施）** |
| 编制角色 | 产品经理 + 系统架构师（联合视角） |
| 编制日期 | 2026-12-05 |
| 适用代码 | `backend/modules/MudAdmin.Modules.AiKnowledge`、`backend/framework/MudAdmin.Ai`、`backend/framework/MudAdmin.Api.Contracts/Ai`、`backend/framework/MudAdmin.Domain/System`、`backend/framework/MudAdmin.Infrastructure/Install/InstallSeedData.cs`、`frontend/packages/{contracts,core,ai}`、`frontend/home`、`frontend/admin` |
| 上游依据 | 《需求说明 05 · AI》v1.0、《需求说明 06 · AI 知识库》v1.0 |
| 文档定位 | 知识库模块的缺陷处置清单 + 「库内问答」能力设计与落地记录 |
| 不在本文 | 知识库治理本体（CRUD/索引/授权）重构；智能体编排；向量存储选型 |

**变更记录**

| 版本 | 日期 | 变更内容 | 作者 |
|---|---|---|---|
| v1.0 | 2026-12-05 | 首版：10 项缺陷（DK-01~DK-10）+ 作用域化库内问答方案 | 产品/架构 |
| v2.0 | 2026-12-05 | 四视角评审后定稿：复核 10 项缺陷（2 项结论修正、1 项不成立、1 项撤销）；删除无收益范围（多库、参数覆盖、次级入口、Abort）；修正会话隔离与端级放行的错误前提；按代码现状重写架构、接口与测试方案 | 产品/架构/开发/QA |

> **v2.0 修订说明（先读）**
> 1. v1.0 有 4 处与代码不符，已在 §4 逐条更正：DK-05「无 chunks 端点」不成立；§8.4「会话唯一键 `(UserId, SessionId, AgentId)`」不存在；§8.6「需为分段端点追加 seed 放行」不成立（`/ai/knowledge/catalog/**` 已覆盖）；FR-1.4「空则取全局 `AiRagOptions` 默认」没有对应配置项。
> 2. v2.0 删除 4 项范围：多库联合问答、管理端参数覆盖、智能体次级入口、列表请求 AbortController。删除理由见 §5.2、§7.6。
> 3. 项目未发布，**不做存量迁移、不保留过渡开关**：会话作用域列直接加、目录/文档接口直接改为分页返回。

---

## 1. 背景与目标

### 1.1 现状判断（复核后）

RAG 引擎已完整：`IKnowledgeRetriever`（`MudAdmin.Api.Contracts/Ai/AiKnowledgeContracts.cs`）、混合召回 + RRF + 重排、引用溯源、召回测试、资源级四动作位权限，均已落地。

真正缺的是**「知识库作为问答作用域」这一层抽象**：

- `AiChatRequest` 只有 `SessionId / Messages / ModelKey / AgentId`，检索目标 100% 来自 `publishedAgent.KnowledgeIds`（`MudAdmin.Ai/Chat/MafAiChatClient.cs` 的 `RetrieveKnowledgeAsync`）。
- 业务端「用 AI 提问」的实现是 `chatAgents[0]` + 路由跳转到 `/ai?agentId=X`（`frontend/packages/ai/src/views/ai-knowledge-browser.vue`、`frontend/home/src/views/ai/knowledge/index.vue`）。用户以为在问 A 库，实际检索范围是**该智能体绑定库的并集**，且该库未绑定任何已发布智能体时入口直接禁用。

结论：不是引擎缺失，是入口作用域错位 + 无法脱离智能体自验。

### 1.2 本期目标

| 目标 | 可衡量口径 |
|---|---|
| 作用域可控 | 库内问答的引用 100% 来自当前库（服务端丢弃越界引用并计数，不依赖前端约定） |
| 闭环可验 | 库有就绪文档即可提问，不依赖是否被已发布智能体绑定 |
| 单一实现 | 库内问答复用 `IAiChatClient` / `IAiChatStreamClient` 与会话表，不新增对话端点与第二套检索 |
| 缺陷收敛 | DK-01~DK-10 全部有处置结论（修复/降级/关闭），并有对应用例 |
| 零反向依赖 | `MudAdmin.Ai` 不引用 `Modules.AiKnowledge`；作用域经 Contracts 端口注入 |

### 1.3 不做什么

- 不做多库联合问答（等于把「自选子集」换个形式放回来，安全评审难过）。
- 不做知识库内的会话管理页（历史沿用 AI 对话侧栏，按作用域打标）。
- 不重构统一资源授权体系，只复用 `IAiKnowledgeAccessGuard`。
- 不新增第二套检索管线（需求 06 FR-3.11 已明令禁止）。

---

## 2. 名词与术语

| 术语 | 含义 |
|---|---|
| 会话作用域 | 一次会话可检索的知识集合与其召回参数。来源只有两个：智能体发布快照、单个知识库 |
| 智能体作用域 | `ScopeKind=agent`，`ScopeId=AgentId`，知识集合取自发布快照 |
| 知识库作用域 | `ScopeKind=knowledge`，`ScopeId=KnowledgeBaseId`，知识集合恒为单元素「该库」 |
| 引用断言 | 检索返回后逐条校验 `citation.KnowledgeId == ScopeId`，不符即丢弃并计数 |
| 降级（degraded） | 库仍存在且用户有 ReadBit，但库已停用：会话继续可用，本轮按无命中回复 |
| 精确作用域 | 仅指单库作用域；智能体绑定多库时其作用域是该库的超集，不作为主入口 |

---

## 3. 范围

### 3.1 包含

会话作用域抽象（ScopeKind/ScopeId）、知识库作用域解析端口、对话端点复用、会话隔离与侧栏打标、引用断言、业务端就地面板、管理端问答自验、目录与文档分页、搜索结果交互、分段定位端点开放、召回测试权限解耦、指标。

### 3.2 不包含

多库联合作用域；业务端知识治理（上传/授权/索引运维）；智能体绑定关系调整；知识贡献与协作审阅。

> 移动端口径（2026-12-06 修订）：APP 仍不做库内治理与编辑，也**不在知识库页内嵌会话**；但允许「就本库提问」——库里点按钮后跳到 AI 对话页并带上 `knowledgeId` 作用域（PRD-08 v1.3 OA-09）。这样既不影响只读浏览的结论，也补上了移动端追问路径。

---

## 4. 缺陷复核结论

**复核方法**：逐条打开 v1.0 声明的代码位置核对，并检查是否已有等价能力（避免把「已实现」登记成缺陷而重复造轮子）。等级口径沿用：P0 阻断主流程或造成用户误解，P1 明显体验/性能缺陷，P2 可观察项。

| 编号 | 等级 | v1.0 结论 | **v2.0 复核结论** | 处置 |
|---|---|---|---|---|
| DK-01 | P0 | 「用 AI 提问」作用域为超集 | **属实**。`ai-knowledge-browser.vue` 取 `detail.agents[0]` 跳转；`home` 组装 `router.push({path:'/ai', query:{agentId}})` | 修复：改为本页面板 + 服务端单库作用域；删除跳转入口 |
| DK-02 | P0 | 库未被智能体绑定时无法提问 | **属实**。`chatAgent` 为空即按钮 disabled 且提示「联系管理员」 | 修复：库内问答不依赖绑定关系 |
| DK-03 | P1 | 管理端只有召回测试 | **属实**。`knowledge-detail-drawer.vue` 仅有 `runPreview` | 修复：新增「问答自验」页签 |
| DK-04 | P1 | 目录与文档接口无分页 | **属实（范围收窄）**。`GetAiKnowledgeCatalogQuery` / `GetAiKnowledgeCatalogDocumentsQuery` 均返回全量；管理端 `ai/knowledge/{id}/documents` 同为全量但仅管理端使用，不在本期 | 修复：两个业务端接口改服务端分页 |
| DK-05 | P1 | 业务端看不到分段正文，缺 chunks 端点 | **部分不成立**。分段查询已存在：`GetAiKnowledgeDocumentChunksQuery` + `GET ai/knowledge/{id}/documents/{documentId}/chunks`（分页、关键词、`ReadBit`、坐标/前缀齐全）。缺的是**端级放行**（`AiKnowledgeAccessPath` 未含该路径，业务端被中间件拦）与**按 chunkId 精确定位**（现有查询只能按页/关键词翻） | 修复：给查询加 `ChunkId` 过滤；在 catalog 控制器暴露只读端点（`ai/knowledge/catalog/**` 已在放行清单内，**无需改 seed**） |
| DK-06 | P1 | 搜索必须回车才生效 | **属实**。`handleKeywordInput` 仅在清空时 `load()` | 修复：300ms 防抖 + 保留回车即时 + 清空立即重置 |
| DK-07 | P2 | 切库并发请求不取消，靠序号丢弃 | **属实但不处置**。`@mud/core` 的 http 适配器（alova/axios 封装）没有暴露 AbortSignal 通道，跨端补一条取消链路只为「少发几次列表请求」不成比例；现有 `listSeq/detailSeq` 已保证渲染正确 | 关闭：保留序号守卫；额外忽略「点击当前已选中项」的重复加载 |
| DK-08 | P2 | 关键词 `LIKE` 大库扫描成本高 | **不成立为缺陷**。`idx_ai_knowledge_chunk_knowledge(knowledge_id, document_id)` 已存在，查询恒定先按库 + 文档收敛；`LIKE '%kw%'` 只在单文档分段内扫描。v1.0 要求「确认索引存在」已满足 | 降级处理：仅补关键词长度上限 64 字符，避免超长参数打到数据库 |
| DK-09 | P2 | 智能体摘要未按端裁剪、排序不稳 | **属实**。`AiKnowledgeCatalogAgentDirectory.ResolveAsync` 直接从 `GetReferenceSummariesAsync` 取已发布引用，未做 `VisibleDomains` 过滤；排序只按名称，无并列键 | 修复：注入 `IAiAgentRuntimeReader` 取本端可见智能体集合后求交；排序补 `AgentId` 稳定键 |
| DK-10 | P2 | 召回测试与原文下载复用同一权限码 | **属实**。`POST ai/knowledge/preview` 与原文下载同为 `ai:knowledge:read` | 修复：召回测试改用 `ai:knowledge:query`（详情查询码），与下载解耦；不新增权限码 |

### 4.1 已核对为「不是缺陷」的项（沿用并补充）

| 项 | 结论 | 依据 |
|---|---|---|
| 业务端能否调治理端点 | 不能 | `/ai/knowledge/preview`、`/list` 不在 `AiKnowledgeAccessPath`，被 `[ClientAccess]`/access_path 双层拦截 |
| 跨库越权读分段 | 不能 | 分段查询同时限定 `KnowledgeId` 与 `DocumentId` |
| 无权限时的存在性泄露 | 已规避 | 分段查询直接 `EnsureAsync` 抛 403，不返回空列表 |
| 编辑/管理动作叠加部门范围 | 未叠加，符合预期 | `AiKnowledgeAccessGuard` 按 `ResourceActionFallback` 决定是否并入 DataScope |
| 上传大小校验 | 上传期 + 索引期双校验 | `AiKnowledgeCommands` + `AiKnowledgeIndexer` |
| **会话唯一键含 AgentId**（v1.0 §8.4） | **不存在** | 真实唯一索引是 `uk_sys_ai_chat_session_user_session(user_id, session_id)`；`SessionId` 是服务端生成的 GUID，跨作用域天然不会撞键。v1.0 的「换键 + 回填」是伪需求 |

---

## 5. 方案对比与选型

| 维度 | A：影子智能体 | **B：作用域化（采纳）** | C：独立知识库对话页 |
|---|---|---|---|
| 做法 | 每个库自动生成系统内置智能体 | 请求新增单个 `knowledgeBaseId`，服务端解析为知识库作用域 | 新页面 + 新端点 + 新会话表 |
| 改动面 | 中（智能体同步逻辑） | 小（契约 + 解析端口 + 会话列 + 前端面板） | 大（第二套对话） |
| 治理面污染 | 严重（智能体列表被系统条目污染） | 无 | 无 |
| 与「禁止自选集合」约束 | 相容 | 相容（只接受单库 ID，物理上无法传集合） | 相符但违背 FR-3.11 |
| 与 FR-3.11「禁止两套检索」 | 相容 | 相容（复用 `IKnowledgeRetriever`） | 违背 |
| 结论 | 备选 | **采纳** | 否决 |

**为什么 B 只需「加一个来源」**：`IKnowledgeRetriever.RetrieveAsync` 的入参本来就是 `(knowledgeIds, config)`，召回测试 `PreviewAsync` 已在用同一条路径（允许 1-20 库并逐库 `ReadBit`）。对话侧唯一要改的是「组装 `knowledgeIds` 的那一步」，不需要改检索实现。

### 5.1 演进路径

| 阶段 | 内容 | 触发条件 |
|---|---|---|
| 本期 | 单库作用域 + 双端入口 + DK 处置 | 本文评审通过 |
| 后续 1 | 作用域 SDK 对外开放 | 出现第 3 个消费场景 |
| 后续 2 | 多库作用域（管理者预置组合） | 明确诉求 + 安全评审 |

### 5.2 本期明确删除的范围（v1.0 → v2.0）

| 删除项 | 原编号 | 理由 |
|---|---|---|
| 管理端 TopK/阈值/重排参数覆盖 | FR-1.8、FR-2.2 后半 | 该能力召回测试已完整提供（含 `IncludeTrace`）；在对话端点再开一条客户端可调检索参数的通道，收益低、审计面大。自验要的是「答得好不好」，不是「参数怎么调」 |
| 智能体次级入口「在 AI 助手中继续」 | FR-2.4、FR-3.1 的 `KnowledgeCount/IsExclusiveScope` | 就地面板已覆盖需求；再留第二个入口且作用域语义不同，正是 RK-05 的风险本身。计算「是否独占单库」还需新增按智能体聚合知识数的查询，纯为判断一个入口是否展示，不划算 |
| 列表请求 AbortController | FR-3.7 | 见 DK-07 结论 |
| 部署级灰度开关 `KnowledgeScopeChatEnabled` | §12.3 | 项目未发布，无灰度与回滚对象；留着只会产生一条永久为 true 的死配置（还要登记 config.manifest） |

---

## 6. 用户角色与场景

| 角色 | 场景 | 关键诉求 | 本期变化 |
|---|---|---|---|
| 知识库所有者 | 传完文档，就地验证能不能答对 | 不用建智能体、不用切页面 | 详情页直接问，可见命中/无命中与引用 |
| 知识库管理员 | 排障：答错是没召回还是答偏 | 同页对照召回测试与问答 | 召回测试 + 问答自验双页签 |
| 业务用户 | 在业务端查制度，要出处 | 问完能点引用跳回原文定位 | 就地面板 + 引用回跳当前库文档 |
| 安全/合规 | 确认不会串库、不会越权 | 作用域由服务端裁决 | 引用断言 + 越权用例 |

---

## 7. 功能需求

### FR-1 知识库作用域会话（核心）

| 编号 | 需求 | 规则 |
|---|---|---|
| FR-1.1 | 单库入参 | `AiChatRequest` 新增可选 `KnowledgeBaseId`，**只接受单个**；与 `AgentId` 同时提供返回 `scope_conflict`（400 语义），不静默取其一 |
| FR-1.2 | 服务端解析 | 作用域由 `IKnowledgeScopeResolver` 构造：库不存在、用户无 `ReadBit` → `scope_unavailable`，文案统一为「知识库不可用」且不回显库名 |
| FR-1.3 | 会话隔离 | 会话行持久化 `ScopeKind`（`agent`/`knowledge`）+ `ScopeId`；作用域变化即重置上下文（与模型/版本变化同款机制），历史保留可回看 |
| FR-1.4 | 召回参数 | 复用 `AiAgentKnowledgeConfig` 默认值（`TopK=5`、`Threshold=0.2`、`StrictNoHit=false`）。v1.0 所称「全局 `AiRagOptions` 默认」不存在，本期不新增库级召回配置 |
| FR-1.5 | 引用断言 | 检索返回后逐条校验 `citation.KnowledgeId == ScopeId`，不符丢弃并累加 `scope_violation` 计数；全部越界按无命中处理 |
| FR-1.6 | 降级 | 库已停用 → 解析结果标记 `IsDegraded`，本轮按无命中话术回复（「未在本知识库中找到相关内容」），不抛异常、不阻断会话；库重新启用后下一轮自动恢复 |
| FR-1.7 | 上下文重置 | 切换作用域/模型即重置上下文并下发一次「上下文已重置」阶段提示（复用需求 05 FR-2.5） |
| FR-1.8 | 复用智能体骨架 | 知识库作用域下仍以**内置系统助手**的发布快照提供提示词、模型、采样参数与工具集，只把「知识集合 + 召回配置」替换为作用域值。禁止另建一套对话装配 |

**验收**
- Given 用户对 A 库有 ReadBit，When 传 `knowledgeBaseId=A` 提问，Then 引用全部来自 A 库，点击引用可定位到 A 库分段。
- Given 用户对 B 库无任何动作位，When 传 `knowledgeBaseId=B`，Then 返回「知识库不可用」，响应不含 B 的名称与文档数。
- Given `agentId` 与 `knowledgeBaseId` 同时提供，Then 明确报「作用域冲突」。
- Given A 库被停用，When 继续在 `kb:A` 会话提问，Then 不报错，返回无命中话术。
- Given 同一用户在 `kb:A` 与 `agent:X` 各开一个会话，Then 两侧历史互不出现，侧栏按作用域打标。

### FR-2 入口与交互

| 编号 | 需求 | 规则 |
|---|---|---|
| FR-2.1 | 业务端就地面板 | 知识库详情页「向本库提问」打开右侧抽屉面板，不跳页；面板顶部固定显示当前库名与「仅检索本库」标识 |
| FR-2.2 | 管理端自验 | 详情抽屉「召回测试 / 问答自验」双页签；自验复用同一对话链路 |
| FR-2.3 | 引用定位 | 引用点击 → 回跳当前知识库页并定位到该文档（翻页 + 行高亮）；无 `ai:knowledge:read` 时只展示片段不提供定位 |
| FR-2.4 | 入口门禁 | 库未启用、就绪文档为 0、无 `apply`/`chat` 权限时入口禁用，三态文案互不相同，不发必然失败的请求 |
| FR-2.5 | 会话归属 | 库内问答历史进入 AI 对话侧栏，列表项带「知识库」标签；不在知识库页另做历史列表 |

**验收**
- Given 库有 12 篇就绪文档且无任何已发布智能体绑定，When 点「向本库提问」，Then 面板打开并可正常问答。
- Given 就绪文档为 0，Then 按钮禁用并提示「暂无已就绪文档，请等待索引完成」。
- Given 库已停用，Then 按钮禁用并提示「知识库已停用」。
- Given 库内问答产生引用，When 在 AI 对话页点「查看知识库」，Then 跳到该库并高亮对应文档。

### FR-3 缺陷修复项

| 编号 | 对应缺陷 | 修复要求 |
|---|---|---|
| FR-3.1 | DK-01/02 | 以 FR-1 替换跳转逻辑；删除 `openChat(agentId)` 主入口与 `chatAgents[0]` 依赖 |
| FR-3.2 | DK-03 | 管理端问答自验页签（FR-2.2） |
| FR-3.3 | DK-04 | 目录 `GET ai/knowledge/catalog` 改 `PageQuery`，默认 20、上限 100；文档 `GET ai/knowledge/catalog/{id}/documents` 改服务端分页，默认 50、上限 200；前端移除本地切片 |
| FR-3.4 | DK-05 | `GetAiKnowledgeDocumentChunksQuery` 增加可选 `ChunkId` 过滤（按主键 + 库 + 文档三重限定）；catalog 控制器新增只读端点 `GET ai/knowledge/catalog/{id}/documents/{documentId}/chunks`，权限 `ai:knowledge:read` + 服务端 `ReadBit` |
| FR-3.5 | DK-06 | 搜索 300ms 防抖触发；回车即时触发；清空立即重置 |
| FR-3.6 | DK-09 | 智能体摘要先按客户端域取 `IAiAgentRuntimeReader.ListPublishedAsync(domain)` 求交，再按 `(AgentName, AgentId)` 稳定排序 |
| FR-3.7 | DK-10 | 召回测试改用 `ai:knowledge:query`；操作日志已记录调用者，无需另加 |
| FR-3.8 | DK-08 | 分段/文档/目录关键词统一 64 字符上限，超限直接拒绝 |

### FR-4 契约

| 编号 | 需求 | 规则 |
|---|---|---|
| FR-4.1 | 向后兼容 | 不传 `knowledgeBaseId` 时行为与现状一致（智能体作用域） |
| FR-4.2 | 互斥校验 | 两字段同时出现返回 `scope_conflict`，不使用「取其一」的隐式规则 |
| FR-4.3 | 错误码 | 新增 `scope_conflict`、`scope_unavailable`，前端只按码分流（对齐需求 05 FR-1.2） |
| FR-4.4 | 响应扩展 | 流式帧新增 `scopeKind` / `scopeId`（可空，`WhenWritingNull` 忽略），供前端标识与恢复作用域 |

### FR-5 指标

| 编号 | 事件 | 说明 |
|---|---|---|
| FR-5.1 | `retrieval.scope.violation.count` | 越界引用丢弃条数（Meter `MudAdmin.AiKnowledge`） |
| FR-5.2 | 既有指标复用 | 检索耗时、召回条数、无命中率、token 成本已在 `AiKnowledgeMetrics`，不重复埋点 |

> v1.0 的 `kb_chat_send` / `kb_chat_citation_open` / `kb_chat_feedback` 三组前端埋点没有落地载体（仓库无前端埋点 SDK），本期不做；点踩/反馈属于需求 05 的独立能力，不在本文范围。

---

## 8. 架构设计

### 8.1 分层与依赖方向

```
Modules.AiKnowledge（资产 + 检索 + 权限）
        │ 实现端口
        ▼
Api.Contracts/Ai：IKnowledgeRetriever、IKnowledgeScopeResolver、AiChatScope
        ▲ 只依赖契约
        │
MudAdmin.Ai（对话编排 MafAiChatClient）
```

现行模式已在用：`IKnowledgeRetriever` 定义于 `AiKnowledgeContracts.cs`，由 `AiKnowledgeModule` 注册，`MafAiChatClient` 以可选参数注入。`IKnowledgeScopeResolver` 严格沿用同一位置与注册方式，**不新增反向依赖**。

### 8.2 新增端口契约（实际签名）

```csharp
// MudAdmin.Api.Contracts/Ai/AiKnowledgeContracts.cs
public static class AiChatScopeKinds
{
    public const string Agent = "agent";
    public const string Knowledge = "knowledge";
}

/// <summary>服务端构造的检索作用域；KnowledgeIds 对知识库作用域恒为单元素。</summary>
public sealed record AiChatScope(
    string Kind,
    long ScopeId,
    IReadOnlyList<long> KnowledgeIds,
    AiAgentKnowledgeConfig Config,
    bool IsDegraded = false,
    string? Name = null);

public interface IKnowledgeScopeResolver
{
    Task<AiChatScope> ResolveAsync(long knowledgeBaseId, CancellationToken ct = default);
}
```

`KnowledgeIds` 恒为单元素是「不可自选子集」的**物理**保证：入参只有一个 `long`，客户端无法传集合。

### 8.3 运行期时序

```
1. 校验 agentId / knowledgeBaseId 互斥 → scope_conflict
2. 解析智能体骨架：agentId 指定 → 该智能体；未指定 → 内置系统助手
3. 解析作用域：
     Agent      → publishedAgent.KnowledgeIds / Config.Knowledge
     Knowledge  → IKnowledgeScopeResolver（库存在 + ReadBit → 单元素作用域；停用 → IsDegraded）
4. 会话键 = userId + sessionId（GUID，天然全局唯一）+ scopeKind + scopeId（用于重置判定与打标）
5. 上下文装配（最近 N 轮 + 字符预算 + 摘要，沿用现状）
6. 配额预扣（沿用现状）
7. RetrieveKnowledgeAsync(scope.KnowledgeIds, scope.Config) → 同一 IKnowledgeRetriever
8. 引用断言：KnowledgeId ≠ scope.ScopeId 的引用丢弃 + 计数
9. 生成 / 流式 / 落库（写入 scopeKind + scopeId）
```

第 7 步零改造：`RetrieveKnowledgeAsync` 现有签名就是 `(knowledgeIds, config)`，只换数据来源。

### 8.4 会话存储

| 变更 | 内容 |
|---|---|
| 表新增列 | `sys_ai_chat_session.scope_kind`（varchar(16)，默认 `agent`）、`scope_id`（bigint，默认 0） |
| 索引 | 唯一索引保持 `(user_id, session_id)`；新增 `idx_sys_ai_chat_session_user_scope(user_id, scope_kind, scope_id, last_message_at)` 支撑过滤与打标 |
| 重置判定 | `FindContextAsync` 把作用域变化并入现有 reset 条件（模型/智能体/版本/活跃窗口） |
| 列表 | `AiSessionSummaryItem` 增 `ScopeKind` / `ScopeId`，前端据此打标 |

**不新增「会话定位键」**：`SessionId` 由服务端生成 GUID，v1.0 设想的 `(UserId, SessionId, AgentId)` 复合键从未存在；跨作用域篡用同一 `sessionId` 反而会被作用域校验重置，安全边界不依赖键结构。

### 8.5 作用域状态机

```
Active(可检索) ──库停用/删除──▶ Degraded（继续可对话，按无命中；记降级原因）
Degraded ──库重新启用──▶ Active（下一轮自动恢复，无需新建会话）
Active ──切换库/切换模型──▶ 上下文重置（会话保留，历史只读）
```

`Degraded` 是明确要求：库被停用不能让已有会话变成报错页（对齐需求 06 FR-3.7）。

### 8.6 端级放行（零改动）

`AiChatAccessPath` 已含 `/ai/chat` 与 `/ai/chat/**`；`AiKnowledgeAccessPath` 已含 `/ai/knowledge/catalog` 与 `/ai/knowledge/catalog/**`。库内问答复用 `/ai/chat/stream`，分段定位落在 `/ai/knowledge/catalog/**`，**本期不需要任何 seed 变更**（v1.0 的「唯一一处 seed 变更」结论作废）。

### 8.7 权限码（零新增）

- 对话：`ai:chat:use`（已有）。
- 目录/详情/文档：`ai:knowledge:apply`（已有）。
- 分段正文：`ai:knowledge:read`（已有，业务端菜单已授）。
- 召回测试：`ai:knowledge:query`（已有，改为该码）。
- 逐库裁决：服务端 `ReadBit`。

不新增权限码，避免孤儿权限点与 `permissions.baseline.json` 重建。

---

## 9. 非功能需求

| 类别 | 要求 |
|---|---|
| 性能 | 作用域解析 ≤20ms（单库点查 + 一次可见性判定）；引用断言为内存操作；目录分页 P95 < 800ms；分段定位单次 ≤100 条 |
| 兼容 | 不传 `knowledgeBaseId` 行为不变；新增字段全部可选 |
| 可靠性 | 库不可用不阻断会话；断言丢弃不导致空回答（走无命中话术） |
| 安全 | 作用域服务端裁决；不接受客户端知识集合；越权与不存在返回同一文案 |
| 可观测 | `scope_violation` 计数、降级会话可辨识、按库召回耗时（既有指标） |
| 可维护 | 作用域解析单点实现，禁止在控制器内拼装知识集合 |

---

## 10. 权限与安全要求

1. 作用域只能由服务端构造；客户端仅可传单个 `knowledgeBaseId`。
2. 库不存在、无权访问返回同一文案与同一错误码，不泄露存在性；库停用只对**已有 ReadBit** 的用户表现为降级。
3. 引用断言为强制项：`KnowledgeId` 与作用域不符的引用不得进入响应体。
4. 历史引用回看复用 `IAiCitationAccessChecker` 按当前权限复核（需求 06 FR-4.3 不变）。
5. 分段定位端点按主键 + 库 + 文档三重限定，按 `ReadBit` 鉴权，不提供「按库遍历任意分段」的能力。

---

## 11. 异常与边界

| 场景 | 期望行为 |
|---|---|
| 同时传 `agentId` 与 `knowledgeBaseId` | `scope_conflict` |
| 库不存在 / 无 `ReadBit` | `scope_unavailable`，文案「知识库不可用」 |
| 库存在但已停用 | 会话可创建/继续，回答走无命中；面板标注「该知识库已停用」 |
| 库无就绪文档 | 入口禁用（前端门禁）；被直接调用则走无命中 |
| Embedding 模型停用 / 向量服务异常 | 检索异常被捕获 → 无命中降级，不抛给前端 |
| 检索返回越界引用 | 丢弃 + 计数；全部越界按无命中 |
| 会话进行中库被删除 | 解析返回 `scope_unavailable`；本轮报「知识库不可用」，不删除历史 |
| 分段目标文档已删除 | 返回空页，不返回他人/他库内容 |

---

## 12. 交付与验证

### 12.1 依赖就绪度

| 依赖 | 所属 | 状态 | 影响 |
|---|---|---|---|
| 检索器 `IKnowledgeRetriever` | AiKnowledge | 已就绪 | 复用 |
| 四动作位权限 `IAiKnowledgeAccessGuard` | AiKnowledge | 已就绪 | 复用 |
| 引用复核 `IAiCitationAccessChecker` | Ai | 已就绪 | 复用 |
| 会话表新增列 | 持久层 | 本期实现 | FreeSql CodeFirst 自动同步（项目未发布，无回填） |
| 对话视图复用 | packages/ai | 本期实现 | 以 `AiDialog` 的 `knowledgeBaseId` / `embedded` 形态复用，**不复制实现** |

### 12.2 分批交付

| 批次 | 内容 |
|---|---|
| B1（P0） | FR-1 全量、DK-01/02、就地面板、会话作用域 |
| B2（P1） | DK-03/04/05/06、分页与分段定位 |
| B3（P2） | DK-09/10、关键词上限、指标 |

### 12.3 回滚

本期不提供运行时开关（项目未发布）。回滚以回退提交为准；新增列可空，回退代码不会因列存在而失败。

---

## 13. 风险与遗留

| 编号 | 风险 | 等级 | 应对 |
|---|---|---|---|
| RK-01 | 与需求 05/06 现行「禁止自选知识库子集」条款字面冲突 | 高 | 按附录 B 修订两份需求文档，明确「单库作用域」为例外 |
| RK-02 | 作用域与内置系统助手耦合，助手提示词变化影响库内问答语气 | 中 | 提示词由快照提供，与智能体一致；不额外注入库专用系统提示 |
| RK-03 | 引用断言误伤（多模型/多存储导致 `KnowledgeId` 口径不一） | 中 | 单库作用域下断言条件最简单（等于 ScopeId）；先用单测覆盖，联调期观察计数 |
| RK-04 | 库内问答频次上升带动 Embedding 成本 | 中 | 复用配额预扣与 Embedding 缓存 |
| RK-05 | 就地面板与 AI 页并存造成入口混淆 | 中 | 知识库页文案固定为「向本库提问」，AI 页为「AI 助手」；删除智能体跳转入口 |
| RK-06 | 分段端点被当作「拿全文」旁路 | 中 | 只按主键/页返回分段，`ReadBit` 鉴权；原文仍走独立下载端点 |
| RK-07 | 目录分页改造影响业务端既有页面 | 低 | 前端同步改为服务端分页（本期一次性改完） |

**遗留（登记跟踪）**
1. 移动端库内问答（需先解决引用预览与输入体验）。
2. 知识库详情页目录归属（`views/system/ai-knowledge` 与菜单归属不一致）。
3. 多库联合作用域（需安全方案）。
4. 分段表全文索引替换 `LIKE`（单库分段 > 50 万时立项）。

---

## 14. 验收与回归

### 14.1 必过用例

| 用例 | Given | When | Then |
|---|---|---|---|
| UC-01 作用域正确 | 用户对 A 库 ReadBit | 问 A 库 | 所有引用 `KnowledgeId == A` |
| UC-02 越权拒绝 | 用户对 B 库无动作位 | 传 `knowledgeBaseId=B` | `scope_unavailable`，文案不泄露 B 存在 |
| UC-03 会话不串 | 已有 `agent:X` 会话 | 新建 `kb:A` 会话 | 两侧历史互不出现，重置提示正确 |
| UC-04 停用降级 | A 库被停用 | 继续提问 | 不报错，返回无命中话术 |
| UC-05 无智能体可用 | 库无任何已发布引用 | 点「向本库提问」 | 面板打开且可问答 |
| UC-06 兼容 | 不传新字段 | 走原智能体对话 | 行为与改造前一致 |
| UC-07 空库 | 就绪文档 0 | 进入详情 | 按钮禁用 + 明确原因 |
| UC-08 断言生效 | 构造越界引用 | 完成一轮 | 越界引用被丢弃且计数 +1 |

### 14.2 测试落点

| 层 | 用例 |
|---|---|
| 单元（后端） | 作用域解析（存在/停用/无权/非法 ID）；互斥校验；引用断言丢弃与计数；无命中话术按作用域切换；会话作用域持久化与重置 |
| 集成（后端） | 分段按 `ChunkId` 定位；目录/文档分页边界（默认值、上限、越界）；智能体摘要按端裁剪 |
| 契约 | OpenAPI 新增字段/端点纳入基线；权限目录不变（无新码） |
| 前端单元 | `buildChatRequest` 作用域字段与 `agentId` 互斥；`useAiChat` 打开历史会话恢复作用域；目录分页参数 |
| 人工 | 业务端面板问答、引用回跳定位、管理端双页签 |

### 14.3 出稿自检

- [x] 缺陷结论逐条附代码证据，并标注「属实/部分不成立/不成立为缺陷」
- [x] 功能需求逐条编号 + GWT 验收
- [x] 删除范围给出理由（§5.2）
- [x] 权限模型零新增码，并说明码复用关系
- [x] 会话存储变更不含伪需求迁移
- [x] 测试方案覆盖缺陷与新增能力

---

## 15. 落地核验（实施记录）

### 15.1 交付清单

| 层 | 落点 |
|---|---|
| 契约 | `AiDtos.cs`（`KnowledgeBaseId`、`scopeKind/scopeId`、两个错误码）、`AiKnowledgeContracts.cs`（`AiChatScope`/`IKnowledgeScopeResolver`/`AiChatScopeKinds`）、`AiSessionDtos.cs` |
| 对话 | `MafAiChatClient`（互斥校验、作用域解析、引用断言、降级话术、`LogScopeViolation`） |
| 会话 | `SysAiChatSession.ScopeKind/ScopeId`、`EntityMappings.System`、`AiChatSessionStore`、`ResetAiChatContextCommand` |
| 知识模块 | `AiKnowledgeScopeResolver`、`AiKnowledgeQueryGuards`（关键词 ≤64）、catalog 分页与 chunks 端点、`AiKnowledgeCatalogAgentDirectory` 端裁剪 |
| 前端共享层 | `packages/contracts/src/ai`、`packages/core/src/ai`（`buildChatRequest`/`useAiChat`/`switchScope`/`openSession`/知识库 API）、`packages/ai/src/views`（`ai-dialog` 作用域形态、`ai-knowledge-browser` 就地面板、侧栏标签） |
| 前端应用 | `home`（`views/ai/platform.ts` 抽取、知识库页接线）、`admin`（详情抽屉「召回测试 / 问答自验」双页签）、`app`（适配分页返回，保持只读） |

### 15.2 实施中的补充决策

| 决策 | 理由 |
|---|---|
| 入口门禁在「就绪文档 > 0」之后追加 `canRead === false` 一档 | 服务端以 `ReadBit` 构造作用域；可浏览但无 `ReadBit` 的库直接提问只会得到 `scope_unavailable`，前端应提前禁用而不是发必然失败的请求。管理端自验同口径 |
| 作用域面板不展示历史侧栏（`showSessionSidebar=false`） | 历史统一在 AI 页侧栏按「知识库」标签回看（FR-2.5）。若面板内展示侧栏，列表必须按当前作用域过滤，否则点开其它作用域的会话会解除面板锁定 |
| 管理端自验的引用点击打开本抽屉的分段视图 | 自验场景无需跳页；业务端仍走 `?knowledgeId=&documentId=` 路由回跳并翻页高亮 |
| 移动端不新增分页交互 | 目录 100 / 文档 200 一次取满服务端上限，维持只读浏览；分页交互只在 PC 端 |
| 移动端「就本库提问」跳转 AI 页而非页内嵌会话（PRD-08 v1.3） | 页内嵌会话会引入第二套作用域面板与历史侧栏，且与「只读浏览」冲突；跳转复用对话页既有库作用域会话，只新增一个入口，前后端零改造 |
| `switchAgent` 显式清空 `knowledgeBaseId` | 历史会话可能是知识库作用域，切换智能体若不同时清空作用域，下一轮会同时携带两个作用域被服务端拒绝 |
| 场景查询改用服务端分页后，目录「加载更多」按 id 去重 | 深链目标库不在首页时用 `detail` 补占位项，避免「按更新时间分页 + 目标在后面的页」导致定位丢失 |

### 15.3 验证

- 后端：`dotnet build MudAdmin.slnx` 0 error；ArchTests 88/88；ContractTests 136/136（基线已重生成并逐项审查：新增 catalog chunks 端点与分页参数、`knowledgeBaseId`、`scopeKind/scopeId`、`PageResult` 包装；`AiKnowledgeController.Preview` 权限码改为 `ai:knowledge:query`）；UnitTests 1467/1467；Modules.AiKnowledge 281/281；Modules.Demo 27/27；Modules.Workflow 972/972；离线 IntegrationTests 309/309（net10.0 与 net11.0 各一轮）。
- 前端（workspace 依赖已安装，`pnpm` 12.21.0）：`pnpm typecheck` 全 13 个包通过；`pnpm test:unit` 通过（1581 例：contracts 6 / foundation 152 / core 180 / ai 3 / ui 91 / shell 35 / workflow 267 / home 104 / app 324 / admin 397，含 `check` 四项门禁与门禁脚本自测）；`pnpm check:api-drift` 与后端 `openapi.baseline.json` 一致，无需调整 `packages/contracts`。
  - 新增/调整用例：`chat-request` 作用域互斥 3 例、`useAiChat` 作用域恢复与切换 3 例、`chat-error` 作用域文案 1 例、移动端 `ai-chat-view` 补齐 `openSession` 六参数断言并新增「知识库作用域历史会话恢复作用域」1 例、`knowledge-view` 适配分页返回。
  - `pnpm lint`：ESLint 0 error（62 条 warning 均为既有 `vue/require-prop-types` 等规则告警，本次改动文件无新增告警）。唯一失败项是 `prettier . --check` 报 `README.md`、`app/README.md`、`home/README.md` 三个**本轮未改动**文件的既有换行/表格对齐差异，与本次改动无关，未纳入本次 diff。


---

## 附录 A 需求追踪矩阵

| 需求 | 描述 | 落点 |
|---|---|---|
| FR-1.1/1.2/4.2/4.3 | 单库入参、服务端解析、互斥与错误码 | `AiDtos.cs`、`AiKnowledgeContracts.cs`、`AiKnowledgeScopeResolver.cs` |
| FR-1.3/1.7 | 会话作用域与重置 | `SysAiChatSession`、`IAiChatSessionStore`、`AiChatSessionStore`、`AiSessionDtos` |
| FR-1.4/1.5/1.6/1.8 | 召回配置、引用断言、降级、复用骨架 | `MafAiChatClient.PrepareAsync/RetrieveKnowledgeAsync` |
| FR-2.1/2.3/2.4 | 就地面板、引用定位、入口门禁 | `ai-knowledge-browser.vue`、`home/src/views/ai/knowledge/index.vue` |
| FR-2.2 | 管理端自验 | `knowledge-detail-drawer.vue` |
| FR-2.5 | 侧栏打标 | `session-sidebar.vue`、`AiSessionSummaryItem` |
| FR-3.3 | 目录/文档分页 | `AiKnowledgeQueries.cs`、`AiKnowledgeQueryHandlers.cs`、`AiKnowledgeCatalogController` |
| FR-3.4 | 分段定位 | 同上 + catalog chunks 端点 |
| FR-3.5 | 搜索防抖 | `ai-knowledge-browser.vue` |
| FR-3.6 | 摘要端可见性与稳定排序 | `AiKnowledgeCatalogAgentDirectory` |
| FR-3.7/3.8 | 召回测试权限、关键词上限 | `AiKnowledgeController`、查询处理器 |
| FR-5.1 | 越界引用指标 | `AiKnowledgeMetrics` |

## 附录 B 需求文档修订清单

> 已按本表同步修改 `docs/需求说明-05-AI.md` 与 `docs/需求说明-06-AI知识库.md`（2026-12-05）。

| 文件 | 位置 | 现文 | 建议改为 |
|---|---|---|---|
| 需求说明-05-AI.md | §3.2 不包含 | 「用户自选知识库子集（知识范围由智能体发布快照决定）」 | 增例外：知识库作用域会话仅接受**单个**已授权知识库；跨库范围仍只能由发布快照决定 |
| 需求说明-05-AI.md | §8 第 3 条 | 「不得自选知识库子集」 | 「不得提交知识库集合列表；仅可指定单个已授权知识库」 |
| 需求说明-06-AI知识库.md | §3.2 不包含 | 「用户级知识范围覆盖」 | 增例外条款同上 |
| 需求说明-06-AI知识库.md | §5 FR-7 | 业务端只读消费 | 新增 FR-7.7「知识库内问答入口」，口径见本文 FR-1/FR-2 |
| 需求说明-06-AI知识库.md | §5 FR-5 | 四动作位 | 增补：库内问答按 `ReadBit` 逐库裁决，作用域由服务端构造 |

## 附录 C 合规声明

> 本方案为产品设计与技术方案参考，具体实施请结合公司合规与法务要求确认。
