# AI 能力完善方案 PRD

| 项 | 内容 |
|---|---|
| 文档编号 | PRD-AI-ENH-2026 |
| 文档版本 | v2.1（实施完成版） |
| 状态 | M1–M3 已实施，后端 Arch/Contract/Unit/模块/离线集成与前端 typecheck/test:unit 门禁通过 |
| 作者 | 产品经理 / 系统架构师 / 高级程序员 / 质量保障（联合评审） |
| 日期 | 2026-12-05 |
| 适用代码 | `backend/framework/MudAdmin.Ai`、`backend/framework/MudAdmin.Application/Ai`、`backend/framework/MudAdmin.Domain/System`（`SysAi*`）、`backend/framework/MudAdmin.Persistence.FreeSql`、`backend/modules/MudAdmin.Modules.AiKnowledge`、`backend/hosts/MudAdmin.Api/Controllers/Ai`、`frontend/packages/core/src/ai`、`frontend/packages/ai`、`frontend/packages/contracts/src/ai`、`frontend/admin`、`frontend/home`、`frontend/app` |
| 上游输入 | `docs/需求说明-05-AI.md`、`docs/需求说明-06-AI知识库.md`、NetCoreKevin 对比审查结论 |
| 文档定位 | AI 能力"补短板"的产品与架构联合方案：把审查识别出的记忆、上下文用量、思考过程、推荐问题、文件解析、MCP 互操作等能力，转化为可在现有 DDD/CQRS 架构内落地的需求、契约与迭代计划 |
| 不在本文 | 现有对话/会话/智能体/模型/配额/知识库基线（以需求说明 05/06 为准）；写类业务工具与 Shell/Python 执行工具（明确不做） |

---

## 0. 评审结论与修订记录（v2.0）

> 本节是四维评审的结论汇总。v1.0 中与代码事实不符、重复建设或无法落地的条目，已在下文直接修正；本版以"修正后方案"为准。

### 0.1 结论摘要

| 编号 | v1.0 主张 | 评审结论 | v2.0 处理 |
|---|---|---|---|
| R1 | 对话压缩"仅摘要缓存，能力缺失"，需新增 `sys_ai_chat_compaction` | **前提不准 + 重复建设**。`AiChatSessionStore.FindContextAsync` 已实现"字符预算裁剪 + LLM 摘要 + `summary/summary_seq` 持久化复用"；缺的是"用量可视化"而非压缩本身 | 删除新表；改为复用会话摘要，新增上下文用量查询 |
| R2 | 推荐问题"运行时未闭环" | **前提不准**。前端 `chat.ts` 已用独立临时会话二次请求完成生成，属于"闭环但位置错误"：串行阻塞发送锁、创建/删除临时会话、写用量并占用配额 | 迁移到服务端并行生成；删除前端旧实现 |
| R3 | MCP 客户端"仅 Streamable HTTP，缺 SSE" | **事实错误**。MCP C# SDK 2.4.0 的 `HttpClientTransportOptions.TransportMode` 默认 `AutoDetect`，已支持 StreamableHttp 与 SSE | SSE 改为配置项，零新传输类；只做 stdio |
| R4 | 记忆复用 `IRerankClient` | **过度设计**。个人记忆 TopN=3，规模有限，Rerank 的延迟/成本不划算 | 只复用 Embedding + 内存余弦 + 重要度加权 |
| R5 | 远程解析"复用 MudAdmin.Documents 的 DocumentTextExtractor" | **分层违规**。适配器之间禁止互相引用（ArchTests 强制） | 改为经 Contracts 端口 `IDocumentTextExtractor` |
| R6 | 记忆表含 `tenant_id` | **与现状不符**。全仓无租户维度（`SysAiChatSession` 亦无） | 删除租户列与租户规则 |
| R7 | 短期记忆"必须有 ExpireTime"，但类型只有 preference/fact/task/other | **规则内部矛盾**（没有长/短维度） | 取消"短期记忆"概念，`expire_time` 仅作可空保留 |
| R8 | 思考档位自造 `ReasoningOutput` 字符串契约 | **已有框架能力**。M.E.AI 10.11.1 内置 `ChatOptions.Reasoning`、`ReasoningOptions.Effort/Output`、`ReasoningEffort.{None,Low,Medium,High,ExtraHigh}`、`ReasoningOutput.{None,Summary,Full}`、`TextReasoningContent` | 直接映射框架枚举，不自造协议 |
| R9 | 远程图片走视觉模型、音频走转写 | **范围过大**：工具内再起一次模型调用会带来成本、超时与上下文污染 | 本期仅支持可抽取文本文档；图片/音频明确拒绝 |
| R10 | 新增 21 个配置键全部写入 `appsettings.Shared.json` | **违反现有配置治理**。`Rag` 调优参数不落文件，manifest 只登记"运维决策项" | 仅部署决策项落文件并登记，其余给 Options 默认值 |
| R11 | 未提菜单/权限种子 | **交付缺口**。新权限码必须随菜单种子登记，否则 `ArchTests` 报"未在 ID 段分配表登记" | 补充种子与 ID 段方案 |
| R12 | 未提前端旧推荐代码删除 | **遗漏**，会形成双份生成 | 明确删除 `generateQuestionRecommendations` 及临时会话逻辑 |
| R13 | 建议拆分 `MafAiChatClient` | **方向对、方法错**。该类虽长但职责集中；本期破坏性拆分收益低于风险 | 新增能力全部外置为协作者类，`MafAiChatClient` 只增调用；单文件行数门禁另行评估 |

### 0.2 四维评审要点

**产品经理视角**
- 真实痛点：跨会话记忆、深度模型思考可见、远程文件读取。三项成立。
- 修正痛点：对话压缩与推荐问题并非"从无到有"，而是"已有实现位置/可观测性不佳"。
- 指标问题：`记忆召回有效率 ≥70%` 需要用户反馈入口才能采集，本期没有反馈 UI，指标不可测；改为可测代理指标。
- 指标矛盾：`首字节时延 P95 ≤ 现状+200ms` 与"记忆召回独立超时 1.5s"冲突；必须明确记忆召回与知识检索并行，且不阻塞首帧。
- 规则冲突：`FR-4.6 上一轮推荐注入下一轮上下文` 与"每轮只允许 1 条 user 消息"的服务端硬约束冲突，且会污染上下文；删除。

**系统架构师视角**
- 前后端闭环：推荐问题必须"服务端下发 + 前端删除旧生成"，否则双份调用。
- 分层：记忆存储端口在 Application、实现于 Persistence.FreeSql；召回与推荐在 `MudAdmin.Ai`；`MudAdmin.Ai` 不得引用 `MudAdmin.Documents`。
- 记忆向量：不接入 `MudAdmin.Modules.AiKnowledge` 的向量存储（避免核心反向依赖模块）。采用"记忆行内保存 embedding + 进程内余弦"，并按用户记忆总量设上限。
- 契约：`AiChatStreamChunk` 只增字段；推荐问题在 `done` 帧前以独立 chunk 下发；思考内容走 `reasoningDelta`。
- 配置：新增 `AiOptions` 子选项；部署决策键写入 `appsettings.Shared.json` 并同步 `config.manifest.json`；调优项只给默认值。

**高级程序员视角（重复与冗余）**
- 删除 `sys_ai_chat_compaction`（与 `sys_ai_chat_session.summary` 重复）。
- 删除前端推荐生成的二次请求（与服务端推荐重复）。
- 不新建 `AiChatCompactor`；扩展现有 `AiContextSummarizer`。
- 不新增 SSE 传输类；SSE 走 `TransportMode` 配置。
- 不新增 `sys_ai_chat_turn.recommended_questions_json`（推荐是派生内容，不落库）。
- 远程解析复用 `IDocumentTextExtractor` 与 `AiAttachmentOptions` 的体积/字符口径，不另写一套抽取。

**质量保障视角**
- v1.0 只列了"跑哪些门禁"，没有测试方案；v2.0 在 §14 补齐逐需求用例（含越权、降级、契约、前端状态机）。

---

## 1. 背景与问题

### 1.1 审查结论摘要

对 NetCoreKevin 与 MudAdmin.Net 的 AI/RAG 能力逐文件比对后，结论是：**MudAdmin 在"治理、安全、检索深度"上领先，NetCoreKevin 在"执行、记忆、扩展、平台化"上领先**。MudAdmin 不是功能残缺，而是能力结构偏科。

| 维度 | MudAdmin 现状（v2.0 核实） | 差距性质 |
|---|---|---|
| 治理与安全 | 模型运营、发布快照、工具三重授权、配额、用量、审计、敏感词、附件同意、错误码分流 | 优势，保持 |
| RAG 检索 | 混合检索 + RRF + Rerank + MMR + 去重 + Lost-in-the-Middle + token 预算 + 父子分块 + 引用溯源 + 召回测试 | 代际领先，保持 |
| 长期记忆 | 无 | **能力空白（P0）** |
| 上下文压缩/用量 | 已有字符预算裁剪 + LLM 摘要 + 库内摘要复用；无用量接口与可视化 | **可观测性缺失（P0）** |
| 思考过程/推理档位 | 无；但 M.E.AI 已提供原生 `ReasoningOptions` 与 `TextReasoningContent` | **能力空白（P1）** |
| 推荐问题 | 前端已用"临时会话二次请求"实现；无服务端治理、写用量、串行阻塞 | **实现位置错误（P1）** |
| 远程文件解析（Agent 可调） | 仅有附件装载，无远程 URL 解析工具 | **能力空白（P1）** |
| MCP 互操作 | 客户端 SDK 已 `AutoDetect`（StreamableHttp + SSE）；无 stdio | **仅 stdio 缺失（P1）** |
| Skills 技能包 | 无，工具硬编码于 `AiToolCatalog` | 扩展性空白（P2） |
| OpenAI 兼容开放 API | 无 | 平台化空白（P2） |
| 文生图/音频理解/语音 | 无（图片视觉输入已有） | 多模态半程（P2） |
| 执行类工具（Shell/Python/HTTP/联网/定时） | 无（有意不做） | **设计取舍，不纳入本方案** |

### 1.2 问题定义

- **用户侧**：跨会话"从零开始"；长对话后段质量下降且用户不知道上下文用了多少；深度推理模型"思考黑盒"；追问推荐由前端硬编码、体验割裂；对话中无法让 AI 读取用户给出的远程文件。
- **业务侧**：AI 只能"查"不能"做"，难以承接任务型场景；缺少第三方系统集成出口；每加一个能力必须改代码发版。
- **技术侧**：记忆能力缺失；推荐与压缩散落在前后端两侧，缺少统一口径与可观测指标。

### 1.3 为什么现在做

1. 现有 RAG、Embedding 缓存、配额、工具目录、会话摘要已具备，**记忆与上下文用量可低成本复用**。
2. 推荐问题已在前端实现，但位置错误（写用量、占配额、阻塞发送锁），趁早期迁移成本最低。
3. MCP SDK 已原生支持 SSE，stdio 是唯一真实缺口，投入产出比明确。
4. 契约测试与 ArchTests 门禁成熟，新增能力可在受控范围内演进。

---

## 2. 目标与成功指标

### 2.1 产品目标

| 目标 | 说明 |
|---|---|
| 记得住 | 跨会话记住用户偏好、稳定事实与任务约束，可查看/更正/遗忘 |
| 看得见 | 用户可见"上下文用了多少、是否已压缩" |
| 看得懂 | 深度推理模型的思考过程可见、可配置档位，且不污染正式回答 |
| 接得上 | 支持远程文件解析与 stdio MCP，接入真实工具生态 |
| 可扩展 | 把"技能包/开放 API"作为平台化出口（分期评估） |

### 2.2 北极星指标与观测指标

| 指标 | 定义 | 目标（上线后 1 个季度） | 采集方式 |
|---|---|---|---|
| 记忆召回率 | 开启记忆的会话中触发过召回的占比 | ≥ 60% | Meter `ai.memory.recall` |
| 记忆留存率 | 召回记忆未被用户删除的比例 | ≥ 85% | 数据库统计 |
| 长对话成功率 | 轮次 > 20 的会话正常完成率 | ≥ 95% | `sys_ai_usage` |
| 上下文溢出率 | 因超预算失败/质量下降的请求占比 | < 1% | `sys_ai_usage` + 告警 |
| 首字节时延 P95 | 对话首帧时延 | 不高于现状 + 200ms | Meter `ai.chat.first_token` |
| 推荐问题点击率 | 点击推荐问题 / 展示次数 | ≥ 15% | 前端埋点 |
| 工具调用成功率 | 文件解析/MCP 工具成功调用占比 | ≥ 95% | Meter `ai.tool.call` |

> 说明：v1.0 的"记忆召回有效率"需要用户点赞/确认反馈，本期无该 UI，改为可测的召回率与留存率。

### 2.3 非目标

- 不做 Shell/Python/桌面文件/联网搜索等"裸执行"工具（安全与合规底线）。
- 不做多智能体专家路由（需求说明 05 已明确删除）。
- 不在本期做移动端治理页（保持"对话为主"）。
- 不做远程图片视觉理解与音频转写（本期明确拒绝并提示）。

---

## 3. 范围

### 3.1 包含

- P0：智能体长期记忆、上下文用量可观测（复用现有摘要压缩）、思考过程与推理档位、推荐问题服务端闭环。
- P1：远程文件（仅文本类文档）解析工具、MCP 客户端 stdio 传输。
- P2（仅评估）：Skills 技能包、OpenAI 兼容开放 API。

### 3.2 不包含

- 写类业务工具、Shell/Python、联网搜索。
- 用户自选知识库子集（沿用"知识范围由发布快照决定"）。
- 重构统一资源授权体系（只复用）。
- 逐字级前端渲染重构（只做增量扩展）。
- 新增 `sys_ai_chat_compaction` 表（复用现有会话摘要）。

---

## 4. 现状基线（v2.0 核实）

| 能力 | 现状 | 证据（代码/契约） |
|---|---|---|
| 对话/流式/停止/重生成 | 已具备 | `MafAiChatClient`、`AiChatController` |
| 服务端会话历史 | 已具备 | `AiChatSessionStore`、`IAiChatSessionStore` |
| 上下文压缩 | **已具备**：字符预算裁剪 + LLM 摘要 + `summary/summary_seq` 库内复用 | `AiChatSessionStore.FindContextAsync`、`AiContextSummarizer`、`SysAiChatSession` |
| 上下文用量 | **缺失**：无接口、无前端展示 | 全仓无 context-usage 端点 |
| 智能体发布快照/体检/回滚 | 已具备 | `AiAgentContracts`、`AiAgentVersion` |
| 模型运营/密钥加密/降级/多实例失效 | 已具备 | `SysAiModel`、`AiModelRegistry`、`AiModelInvalidationService` |
| 思考过程/推理档位 | **缺失**（但 M.E.AI 原生支持） | `CreateAgent` 未设置 `ChatOptions.Reasoning` |
| 工具目录/三重授权/MCP 客户端 | 已具备；MCP 为 `AutoDetect`（StreamableHttp + SSE） | `AiToolCatalog`、`McpClientToolSource`、`HttpTransportMode` |
| 业务只读工具 | 已具备（部门/用户/字典） | `AiBusinessToolService` |
| 附件（文本/文档/图片视觉） | 已具备 | `AiAttachmentContentLoader`、`SysAiModel.SupportsVision` |
| RAG 混合检索/重排/引用/召回测试 | 已具备 | `AiKnowledgeRetriever`、`AiKnowledgeIndexer` |
| 配额/用量 | 已具备 | `AiQuotaReserver`、`AiUsageQueries` |
| 推荐问题 | **前端已闭环**：回答后二次请求临时会话生成 | `frontend/packages/core/src/ai/chat.ts` 的 `generateQuestionRecommendations` |
| 长期记忆 | **缺失** | 全仓无记忆实体/端口/工具 |
| 远程文件解析工具 | **缺失** | 无 Agent 工具 |
| MCP stdio | **缺失** | `McpClientToolSource` 仅 HTTP 传输 |

---

## 5. 总体方案

### 5.1 设计原则

1. **复用优先**：记忆复用 `IEmbeddingClient` 与 Embedding 缓存；文件解析复用 `IDocumentTextExtractor`；上下文用量复用会话摘要与现有 tokenizer；不新造基础设施。
2. **端口隔离**：`MudAdmin.Ai` 不依赖 FreeSql、不依赖 `MudAdmin.Documents`；新增能力一律"Contracts/Application 定义端口 → 适配器实现"。
3. **失败可降级**：记忆、推荐、思考、解析、MCP 全为"旁路增强"，任一失败不得击穿主回答。
4. **默认安全**：新增工具默认不授权；远程解析受域名白名单与体积上限；stdio 需命令白名单且不继承宿主环境变量。
5. **契约先行**：新增 DTO/端点/SSE 帧先改 Contracts，再同步前端契约包与契约门禁基线。
6. **不重复建设**：已有会话摘要不另建压缩表；已有 MCP HTTP 传输不另写 SSE 类；已有前端推荐实现迁移后必须删除。

### 5.2 分层落点图

```
frontend/packages/core/src/ai/chat.ts        ← 状态机：reasoning / recommendations / contextUsage
frontend/packages/ai/src/views/**            ← 折叠思考区、推荐问题、用量条、记忆管理页
                 ▲ 契约（DTO/SSE 帧）
frontend/packages/contracts/src/ai/index.ts
                 ▲
hosts/MudAdmin.Api/Controllers/Ai/*           ← /ai/chat、/ai/session、/ai/memory
        │
        ├─ MudAdmin.Ai（适配器）
        │    ├─ Chat/MafAiChatClient             ← 编排门面（只增协作调用）
        │    ├─ Memory/AiAgentMemoryRetriever     ← 召回（Embedding + 余弦 + 重要度）
        │    ├─ Memory/AiMemoryToolService        ← 记忆工具
        │    ├─ Recommendation/AiQuestionRecommender
        │    ├─ Usage/AiContextUsageProvider
        │    ├─ Tools/AiRemoteFileParser          ← 经 IDocumentTextExtractor
        │    ├─ Compaction/AiContextSummarizer    ← 扩展现有（不新建 Compactor）
        │    └─ Tools/McpClientToolSource         ← 增加 stdio 分支
        │
        ├─ MudAdmin.Application/Ai（用例 + 端口）
        │    ├─ Ports/IAiAgentMemoryStore、IAiAgentMemoryRetriever
        │    ├─ Ports/IAiQuestionRecommender、IAiContextUsageProvider
        │    ├─ Ports/IAiRemoteFileParser
        │    └─ Commands/Queries（记忆 CRUD）
        │
        ├─ MudAdmin.Domain/System/SysAiAgentMemory     ← 聚合与不变量
        │
        └─ MudAdmin.Persistence.FreeSql
             ├─ Persistence/Repositories/AiAgentMemoryStore
             └─ EntityMappings/AiAssetEntityMappings（新增表/列）
```

### 5.3 新增/改造组件清单

| 层 | 组件 | 类型 | 说明 |
|---|---|---|---|
| Contracts/Ai | `AiMemoryDtos`、`AiContextUsage`、`AiChatStreamChunk.ReasoningDelta/Recommendations`、`AiRemoteFileDtos` | 新增/改造 | 前后端唯一契约 |
| Application/Ai/Ports | `IAiAgentMemoryStore`、`IAiAgentMemoryRetriever`、`IAiQuestionRecommender`、`IAiContextUsageProvider`、`IAiRemoteFileParser` | 端口 | 适配器实现 |
| Application/Ai | `AiMemoryCommands`、`AiMemoryQueries` | 用例 | CQRS |
| Domain/System | `SysAiAgentMemory` | 聚合 | 不变量：归属、内容上限、重要度 0–10 |
| Persistence.FreeSql | `AiAgentMemoryStore` + 映射扩展 | 适配器 | FreeSql |
| MudAdmin.Ai | `Memory/AiAgentMemoryRetriever`、`Memory/AiMemoryToolService`、`Recommendation/AiQuestionRecommender`、`Usage/AiContextUsageProvider`、`Tools/AiRemoteFileParser`、`McpClientToolSource` 扩展 | 适配器 | 复用 Embedding/端口 |
| MudAdmin.Ai | `MafAiChatClient`：注入新端口、reasoning 帧、推荐帧、记忆召回、用量 | 改造 | 只增协作调用，不整体重构 |
| hosts/Ai | `AiMemoryController`、`AiSessionController` 增加 context-usage | 改造 | 权限码与端级放行 |
| frontend | 契约包、`chat.ts`、`chat-message-item.vue`、`chat-header.vue`、管理端记忆页 | 改造/新增 | 三端一致 |
| config | `AiOptions` 子选项 + `config.manifest.json` 登记（仅部署决策项） | 改造 | 门禁强制 |
| Install | 记忆菜单/权限按钮种子 | 改造 | ID 段登记 |

### 5.4 与现有能力复用关系

| 新能力 | 直接复用 |
|---|---|
| 记忆语义检索 | `IEmbeddingClient`、`IEmbeddingCache`、`AiRagOptions.ChunkTokenizerModel` |
| 记忆业务存储 | FreeSql 仓储/映射、`ICurrentUser`、事务管道、`ApplyDataPermissionAsync` |
| 上下文用量 | `IAiChatSessionStore`、`SysAiChatSession.Summary/SummarySeq`、`Microsoft.ML.Tokenizers` |
| 摘要压缩 | `AiContextSummarizer`（扩展，不新建） |
| 思考过程 | M.E.AI `ChatOptions.Reasoning`、`TextReasoningContent`、现有 SSE 帧管线 |
| 推荐问题 | `AiAgentQuestionRecommend` 配置、前端 `recommendedQuestions` 展示位 |
| 文件解析 | Contracts `IDocumentTextExtractor`、`AiAttachmentOptions` 护栏口径 |
| MCP | `McpClientToolSource` 缓存/降级、`HttpTransportMode`、`StdioClientTransport` |
| 授权 | `sys_ai_tool_authorization`、`AiToolCatalog` 三重约束 |

---

## 6. 功能需求

### FR-1 智能体长期记忆（P0）

**目标**：让助手跨会话记住"用户偏好、稳定事实、任务约束"，用户可查看、更正、遗忘；记忆是旁路增强，失败不影响对话。

**用户故事**
- U1：我告诉助手"以后回答用中文、结论先行"，下次新会话它记得。
- U2：我能查看它记住了什么，能改、能删。
- U3：我说"忘掉刚才那条"，它按记忆 Id 删除。

**规则**
| 编号 | 需求 | 规则 |
|---|---|---|
| FR-1.1 | 记忆归属 | 按"用户 + 智能体（可空）"隔离；只能读写本人记忆；管理端可只读审计 |
| FR-1.2 | 记忆类型 | `preference`（偏好）、`fact`（稳定事实）、`task`（任务/约束）、`other`；类型不可改 |
| FR-1.3 | 重要度 | 0–10；召回排序 = 余弦相似度 × 0.7 + 重要度归一 × 0.3 |
| FR-1.4 | 过期 | `expire_time` 可空：空为长期记忆；非空到期后由清理任务分批删除（可审计）。不再区分"长/短期记忆类型" |
| FR-1.5 | 写入 | 内容上限 2000 字符、关键词上限 200；同一用户同类型同 `keywords` 的近似重复走"更新"，否则新增 |
| FR-1.6 | 召回 | 对话前召回 TopN=3、相似度阈值 0.55；寒暄/短查询（<4 字符）跳过；独立超时 1.5s，与知识检索**并行**，失败按无记忆处理 |
| FR-1.7 | 工具 | 部署开启记忆后挂载 `save_memory/search_memory/update_memory/delete_memory`，默认不授权普通角色 |
| FR-1.8 | 开关 | 部署级 `Ai:Memory:Enabled` + 智能体级 `basic.memory.enabled`；两者取 AND |
| FR-1.9 | 隐私 | 记忆内容进模型前过敏感词掩码；不进用量统计；管理端列表脱敏展示 |
| FR-1.10 | 向量 | embedding 随记忆行保存（JSON 浮点数组），召回时按用户加载活跃记忆（上限 500 条）内存计算余弦；无 Embedding 模型时退化为关键词匹配 |

**接口**
- `GET /ai/memory/list`（当前用户分页；权限 `ai:memory:query`）
- `POST /ai/memory`（新增；`ai:memory:edit`）
- `PUT /ai/memory/{id}`（更正；`ai:memory:edit`）
- `DELETE /ai/memory/{id}`（遗忘；`ai:memory:edit`）
- 工具：`save_memory` / `search_memory` / `update_memory` / `delete_memory`

**落点**
- 实体 `MudAdmin.Domain/System/SysAiAgentMemory.cs`
- 映射 `Persistence/EntityMappings/AiAssetEntityMappings.cs`（partial 新增表）
- 端口 `Application/Ai/Ports/IAiAgentMemoryStore.cs`、`IAiAgentMemoryRetriever.cs`
- 实现 `Persistence.FreeSql/Persistence/Repositories/AiAgentMemoryStore.cs`、`MudAdmin.Ai/Memory/AiAgentMemoryRetriever.cs`
- 工具 `MudAdmin.Ai/Memory/AiMemoryToolService.cs`，挂载 `AiToolCatalog`
- 召回调用 `MafAiChatClient.PrepareAsync`（知识召回之后、历史装配之前）
- 控制器 `hosts/MudAdmin.Api/Controllers/Ai/AiMemoryController.cs`
- 前端 `frontend/admin/src/views/ai/memory/index.vue` + 菜单种子

**验收**
- 新会话能召回上一次会话的偏好；用户删除后不再召回。
- 记忆服务不可用时对话正常，不报错、不降级模型。
- 用户 A 无法读取/删除用户 B 的记忆（直传 Id 返回不存在语义）。
- 管理端可见记忆数量，不显示明文敏感内容。

---

### FR-2 上下文用量与压缩增强（P0）

**目标**：长对话在预算内稳定运行；用户与运维能看到"上下文用了多少、是否已压缩"。

**规则**
| 编号 | 需求 | 规则 |
|---|---|---|
| FR-2.1 | 压缩触发 | 沿用现有"字符预算裁剪"：`FindContextAsync` 按 `maxTurns/maxChars` 裁剪，被裁剪即触发摘要 |
| FR-2.2 | 压缩产物 | 沿用 `sys_ai_chat_session.summary/summary_seq`，按"会话 + 上下文代际"归属；命中直接复用 |
| FR-2.3 | 压缩开关 | `Ai:Rag:Compaction:Enabled`（默认 true）：关闭时不调 LLM 摘要，只用规则拼接；不影响裁剪 |
| FR-2.4 | 压缩失败 | 退化为规则摘要，不落库、不阻断回答；记录告警（现状已具备） |
| FR-2.5 | 用量口径 | 未裁剪历史 + 摘要 + 知识上下文 + 记忆上下文，按 `ChunkTokenizerModel` 估算 token；与裁剪口径一致 |
| FR-2.6 | 用量接口 | `GET /ai/session/{sessionId}/context-usage` 返回已用/预算/百分比/是否压缩/摘要 token |
| FR-2.7 | 清理 | 摘要随会话删除清理（现状已具备）；不新增表 |
| FR-2.8 | 手动压缩 | **不做**。压缩是请求期即时行为，管理端只提供"查看用量" |

**契约**
```csharp
public sealed record AiContextUsage(
    int UsedTokens, int BudgetTokens, double Percent,
    bool Compacted, int SummaryTokens, int RetainedTurns, int RetainedMessages);
```

**落点**
- 端口 `Application/Ai/Ports/IAiContextUsageProvider.cs`
- 实现 `MudAdmin.Ai/Usage/AiContextUsageProvider.cs`（读会话 + 摘要 + tokenizer）
- 控制器 `AiSessionController` 增加 `GET {sessionId}/context-usage`
- 前端 `chat.ts` 维护 `contextUsage`，对话头展示进度条
- 扩展 `AiContextSummarizer`：增加 `CompactionEnabled` 判断，不新建 Compactor

**验收**
- 30 轮以上对话不出现"上下文超限"错误；压缩后回答保持关键约束。
- 用量百分比与裁剪阈值一致，不出现"显示已超阈值却未压缩"。
- 压缩失败时对话仍成功，日志有告警。

---

### FR-3 思考过程与推理档位（P1）

**目标**：支持深度推理模型（DeepSeek-R1/QwQ 等）的思考可视化与档位控制，思考内容与正式回答分离。

**规则**
| 编号 | 需求 | 规则 |
|---|---|---|
| FR-3.1 | 推理档位 | 模型/智能体可选 `None/Low/Medium/High/ExtraHigh`；映射到 M.E.AI `ReasoningEffort` |
| FR-3.2 | 输出粒度 | `None/Summary/Full`；映射到 M.E.AI `ReasoningOutput`；默认 `Summary`，`Full` 仅部署开关允许时可选 |
| FR-3.3 | 流式通道 | 思考内容走 `reasoningDelta` 字段与 `phase=reasoning`，不混入 `delta` 正文 |
| FR-3.4 | 展示 | 前端折叠时间线；回答完成后可展开/收起；不参与 Markdown 复制正文 |
| FR-3.5 | 落库 | 默认不落库；`Ai:Reasoning:Persist=true` 时写入 `sys_ai_chat_turn.reasoning_content`（受长度上限） |
| FR-3.6 | 成本 | 上游提供时单列 `reasoning_tokens`；未提供则并入输出 token，不伪造 |
| FR-3.7 | 降级 | 模型不支持思考输出时静默忽略配置，不影响回答 |

**契约变更**
- `SysAiModel` 增加 `ReasoningEffort`、`ReasoningOutput`（可空）
- `AiModelDescriptor` 增加 `ReasoningEffort`、`ReasoningOutput`
- `AiAgentModelParameters` 增加 `ReasoningEffort`、`ReasoningOutput`
- `AiChatStreamChunk` 增加 `reasoningDelta`
- `AiChatReply` 增加 `ReasoningContent`（可空）

**落点**
- `MafAiChatClient`：`CreateAgent` 设置 `ChatOptions.Reasoning`；流式分支处理 `TextReasoningContent`
- 模型/智能体 DTO、Schema、管理端表单、契约基线
- 前端 `chat.ts` 新增 `reasoning` 累加与 `chat-message-item.vue` 折叠区

**验收**
- 开启思考的模型能逐段展示思考内容，停止后已产生内容保留。
- 关闭思考输出时前端不出现空折叠区。
- 思考内容超长按上限截断并标记，不影响正文。

---

### FR-4 推荐问题服务端闭环（P1）

**目标**：把前端"临时会话二次请求"迁移到服务端：回答完成后由服务端并行生成 3 条追问，随 SSE 下发；不写用量、不占配额。

**规则**
| 编号 | 需求 | 规则 |
|---|---|---|
| FR-4.1 | 触发 | 智能体 `basic.questionRecommend.enabled=true` 且本轮回答成功 |
| FR-4.2 | 位置 | 主回答结束后、`done` 帧前生成；不阻塞首帧；超时 2s |
| FR-4.3 | 生成 | 轻量提示词，输出 3 条短问题（≤30 字），去重、去空 |
| FR-4.4 | 成本 | 独立超时 2s；**不写 `sys_ai_usage`、不占配额**；失败静默 |
| FR-4.5 | 下发 | SSE 独立 `recommendations` chunk；非流式在 `AiChatReply.RecommendedQuestions` 返回 |
| FR-4.6 | 指代 | **删除**"上一轮推荐注入下一轮上下文"规则（与单条 user 约束冲突）；点击即作为普通用户消息发送 |
| FR-4.7 | 开关 | 部署级 `Ai:Recommendation:Enabled` + 智能体级；取 AND |
| FR-4.8 | 清理 | 删除前端 `generateQuestionRecommendations`、`recommendationController` 与临时会话逻辑 |

**契约变更**
- `AiChatReply` 增加 `RecommendedQuestions`
- `AiChatStreamChunk` 增加 `recommendations`
- `AiRuntimeInfo` 增加 `RecommendationEnabled`

**落点**
- 端口 `Application/Ai/Ports/IAiQuestionRecommender.cs`
- 实现 `MudAdmin.Ai/Recommendation/AiQuestionRecommender.cs`
- `MafAiChatClient` 在流式/非流式收尾处调用
- 前端删除旧生成逻辑，消费新字段

**验收**
- 回答完成后出现 3 条追问，点击可发送。
- 推荐生成失败不影响回答，不出现空推荐区。
- 关闭开关后不再发起推荐调用（用量看板无额外记录）。

---

### FR-5 远程文件解析工具（P1，仅文本类文档）

**目标**：让模型在对话中解析用户给出的远程文件 URL（PDF/Word/Excel/PPT/HTML/Markdown/文本），复用文档抽取能力。

**规则**
| 编号 | 需求 | 规则 |
|---|---|---|
| FR-5.1 | 工具 | `parse_remote_file(url, fileName?)`，返回解析文本 |
| FR-5.2 | 白名单 | URL 必须命中部署白名单域名；仅允许 HTTPS；禁止内网/回环/链路本地 IP；禁止跟随重定向到非白名单 |
| FR-5.3 | 上限 | 单文件 ≤ `MaxBytes`（默认 20MB）、抽取字符 ≤ `MaxChars`（默认 50000）、PDF 页数 ≤ `MaxPages` |
| FR-5.4 | 文档 | 复用 Contracts `IDocumentTextExtractor` 抽取；不直接引用 `MudAdmin.Documents` |
| FR-5.5 | 图片/音频 | 本期明确拒绝："该文件类型暂不支持远程解析，请上传附件" |
| FR-5.6 | 安全 | 不落库、不缓存原文；失败返回友好文案，不抛原始异常 |
| FR-5.7 | 授权 | 工具默认不授权，按角色授予；调用需 `ai:chat:use` |

**接口**：工具 `parse_remote_file`；配置 `Ai:RemoteFile`（Enabled/MaxBytes/MaxChars/MaxPages/AllowedDomains）

**落点**
- 端口 `Application/Ai/Ports/IAiRemoteFileParser.cs`
- 实现 `MudAdmin.Ai/Tools/AiRemoteFileParser.cs`（`HttpClient` + `IDocumentTextExtractor`）
- 工具注册 `AiToolCatalog`（`RequiresGrant=true`）
- 不新增模型能力位（图片/音频不支持）

**验收**
- 授权用户可让模型总结远程 PDF；未授权用户工具不可见。
- 非白名单 URL、内网 IP、重定向越界均被拒；超限文件明确提示上限。
- 扫描件无文字层时返回"未提取到文本"，不抛异常。

---

### FR-6 MCP 客户端传输补齐（P1）

**目标**：支持 SSE 与 stdio MCP，接入本地/开源 MCP 生态，同时保持安全边界。

**规则**
| 编号 | 需求 | 规则 |
|---|---|---|
| FR-6.1 | 传输类型 | 服务条目可选 `auto`（默认）/`streamable_http`/`sse`/`stdio`；前三者映射 `HttpTransportMode` |
| FR-6.2 | SSE | 复用现有 `HttpClientTransport`，仅设置 `TransportMode`，不新增传输类 |
| FR-6.3 | stdio 安全 | 命令必须在白名单；`InheritEnvironmentVariables=false`；环境变量白名单；超时与进程树回收；禁止继承宿主密钥 |
| FR-6.4 | 发现缓存 | 沿用"服务 + 配置版本"隔离与 10 分钟 TTL；失败回退最近目录 |
| FR-6.5 | 生命周期 | 客户端随服务停用/删除释放；stdio 子进程随客户端释放 |
| FR-6.6 | 管理端 | MCP 服务表单支持传输类型、命令、参数、环境变量（敏感值加密/脱敏） |
| FR-6.7 | 审计 | 新增/修改/测试连接写操作日志，敏感字段排除 |

**落点**
- `MudAdmin.Api.Contracts/Ai/AiMcpServerContracts.cs` 扩展连接模型
- `MudAdmin.Ai/Tools/McpClientToolSource.cs`：HTTP 分支设置 `TransportMode`；stdio 分支使用 `StdioClientTransport`
- 管理端表单与契约基线；配置 `Ai:Mcp:Stdio`（Enabled/AllowedCommands/TimeoutSeconds/MaxProcesses）

**验收**
- 可接入一个 SSE MCP 与一个白名单 stdio MCP，工具出现在目录并可调用。
- 非白名单 stdio 命令被拒绝，服务不可用不影响其他服务。
- 停用服务后工具立即消失，不报 500。

---

### FR-7 Skills 技能包（P2，仅评估）

**目标**：把工具从"硬编码"升级为"可加载技能包"，支持 SKILL.md 声明与用户自助管理。

**说明**：安全面大、工作量大，需单独安全评审；本期只做架构评估，不排期实现。

### FR-8 OpenAI 兼容开放 API（P2，仅评估）

**目标**：对外提供 `/v1/models`、`/v1/chat/completions`，支持流式与 tool_calls 透传。

**说明**：需独立 API Key、配额/审计同口径、工具透传边界；本期仅做可行性设计与接口草案。

---

## 7. 非功能需求

| 类别 | 要求 |
|---|---|
| 性能 | 记忆召回独立超时 1.5s 且与知识检索并行；推荐 2s；文件解析 30s；思考不阻塞首帧 |
| 可靠性 | 所有新能力失败均降级，不击穿主回答；记忆/推荐不占配额 |
| 安全 | 记忆归属隔离；远程解析 HTTPS + 域名白名单 + 内网 IP 拒绝；stdio 命令白名单 + 不继承环境；敏感词双向掩码；日志脱敏 |
| 可观测 | 记忆召回/命中、用量查询、推荐成功率、解析耗时、MCP 工具调用成功率进 Meter |
| 成本 | Embedding 缓存复用；推荐/摘要用轻量调用；思考 token 单列（若上游提供） |
| 兼容 | 新增契约只增不改；旧客户端忽略未知字段；SSE 新帧向后兼容 |
| 可维护 | 新增逻辑走端口与协作者类，`MafAiChatClient` 只做编排 |

---

## 8. 数据与实体设计

### 8.1 `sys_ai_agent_memory`

| 列 | 类型 | 说明 |
|---|---|---|
| id | bigint | 雪花主键 |
| user_id | bigint | 归属用户（必填，所有查询强制过滤） |
| agent_id | bigint? | 关联智能体（可空=全局记忆） |
| memory_type | varchar(16) | preference/fact/task/other |
| content | varchar(2000) | 记忆正文 |
| keywords | varchar(200) | 检索关键词 |
| importance | int | 0–10 |
| embedding | text? | 向量（JSON 浮点数组；无 Embedding 模型时为空） |
| expire_time | datetime? | 可空；非空到期后清理 |
| status | char(1) | 0 正常 / 1 停用 |
| 审计列 | — | create_by/create_time/update_by/update_time/del_flag/version |

索引：`(user_id, status)`、`(expire_time)`。

### 8.2 会话摘要（沿用，不新增表）

复用 `sys_ai_chat_session.summary/summary_seq/context_generation`，不再建 `sys_ai_chat_compaction`。

### 8.3 模型/智能体字段扩展

- `sys_ai_model`：`reasoning_effort varchar(16)?`、`reasoning_output varchar(16)?`
- `sys_ai_agent` 发布快照 `basic`：新增 `memory`、`recommendation` 子配置（保持 `additionalProperties=false` 与 Codec 同步）
- `sys_ai_chat_turn`：`reasoning_content text?`（仅 `Ai:Reasoning:Persist=true` 时写入）

> 所有新表/新列走 FreeSql CodeFirst + 显式映射；表必须含基类审计列全集。

---

## 9. 接口与契约变更

### 9.1 新增端点

| 方法 | 路径 | 权限 | 说明 |
|---|---|---|---|
| GET | `/ai/memory/list` | `ai:memory:query` | 当前用户记忆分页 |
| POST | `/ai/memory` | `ai:memory:edit` | 新增 |
| PUT | `/ai/memory/{id}` | `ai:memory:edit` | 更正 |
| DELETE | `/ai/memory/{id}` | `ai:memory:edit` | 遗忘 |
| GET | `/ai/session/{sessionId}/context-usage` | `ai:chat:use` | 上下文用量 |

### 9.2 契约改造

- `AiChatStreamChunk` 新增：`reasoningDelta`（可空）、`recommendations`（可空，仅推荐帧带）。
- `AiChatReply` 新增：`ReasoningContent`、`RecommendedQuestions`。
- `AiRuntimeInfo` 新增：`MemoryEnabled`、`ReasoningEnabled`、`RecommendationEnabled`。
- 所有新增字段可空且向后兼容；契约基线更新后需审查 diff，禁止改既有字段语义。

### 9.3 前端契约同步

- `frontend/packages/contracts/src/ai/index.ts` 同步类型。
- `frontend/packages/core/src/ai/chat.ts` 状态机新增：`reasoning`、`recommendations`、`contextUsage`；**删除** `generateQuestionRecommendations` 与临时会话逻辑。
- `frontend/packages/ai/src/views/components/chat-message-item.vue` 增加思考折叠区；`chat-composer` 下方增加推荐问题。
- 管理端新增 `frontend/admin/src/views/ai/memory/index.vue`。

---

## 10. 配置项与 manifest 登记

**部署决策项**（写入 `backend/appsettings.Shared.json`，并同步 `backend/config.manifest.json`）：

| 键 | 默认 | 说明 |
|---|---|---|
| `Ai:Memory:Enabled` | false | 记忆总开关 |
| `Ai:Reasoning:Enabled` | false | 思考能力总开关 |
| `Ai:Recommendation:Enabled` | true | 推荐问题总开关 |
| `Ai:RemoteFile:Enabled` | false | 远程解析总开关 |
| `Ai:RemoteFile:AllowedDomains` | 空 | 域名白名单（空=不启用） |
| `Ai:Mcp:Stdio:Enabled` | false | stdio 传输总开关 |
| `Ai:Mcp:Stdio:AllowedCommands` | 空 | stdio 命令白名单 |

**调优项**（只给 Options 默认值，不写配置文件、不进 manifest；可用环境变量 `Ai__*` 覆盖）：

| 键 | 默认 |
|---|---|
| `Ai:Memory:MaxRecall` | 3 |
| `Ai:Memory:MinScore` | 0.55 |
| `Ai:Memory:MaxContentChars` | 2000 |
| `Ai:Memory:MaxItemsPerUser` | 500 |
| `Ai:Memory:RecallTimeoutMs` | 1500 |
| `Ai:Rag:Compaction:Enabled` | true |
| `Ai:Reasoning:AllowFullOutput` | false |
| `Ai:Reasoning:Persist` | false |
| `Ai:Recommendation:TimeoutMs` | 2000 |
| `Ai:RemoteFile:MaxBytes` | 20971520 |
| `Ai:RemoteFile:MaxChars` | 50000 |
| `Ai:RemoteFile:MaxPages` | 100 |
| `Ai:Mcp:Stdio:TimeoutSeconds` | 60 |
| `Ai:Mcp:Stdio:MaxProcesses` | 4 |

> 约束：新增配置节必须新增 `AiOptions` 子类；禁止裸读 `configuration[...]`；启动期 `ConfigConsistencyValidator` 增加"记忆/远程解析开启但依赖缺失"的 Warning。

---

## 11. 权限、菜单与数据范围

| 动作 | 权限码 | 求值 |
|---|---|---|
| 查看本人记忆 | `ai:memory:query` | 本人数据，强制 user_id 过滤 |
| 增改删本人记忆 | `ai:memory:edit` | 本人数据，禁止跨用户 |
| 上下文用量 | `ai:chat:use` | 本人会话 |
| 远程解析工具 | 工具授权 | `sys_ai_tool_authorization` 角色授权 + `ai:chat:use` |
| MCP 传输配置 | 沿用现有 MCP 服务管理权限 | 管理端域 |

**种子与菜单**（必须登记，否则 ArchTests 告警）：
- 在 `InstallSeedData` 的 AI 管理目录下新增"AI 记忆"菜单（`ai/memory/index`，`ai:memory:query`）与按钮 `ai:memory:query`/`ai:memory:edit`。
- ID 取核心 AI 菜单段（`< 1761400000000020000`）内未占用值，并在 `IInstallSeedContributor.IdRange` 登记表中确认无冲突。
- 业务端/APP 不暴露治理页；个人记忆接口按 `ClientAccess("admin,biz","pc,app")` 决定是否放行（本期仅管理端页面，接口三端可放行以便后续扩展）。
- 所有写命令叠加 `ApplyDataPermissionAsync`（用户维度），不可见行等价于不存在。

---

## 12. 降级与异常矩阵

| 场景 | 行为 |
|---|---|
| 记忆服务不可用 | 记 Warning，按"无记忆"继续回答 |
| 记忆向量缺失/Embedding 失败 | 退化为关键词匹配；不影响本轮 |
| 上下文用量查询失败 | 返回空用量，前端隐藏进度条 |
| 摘要调用失败 | 规则摘要兜底，不落库 |
| 推荐生成失败/超时 | 静默，不下发推荐帧 |
| 思考内容超长 | 截断并标记，不影响正文 |
| 远程文件非白名单/超限/内网 IP | 明确拒绝文案，不抛异常 |
| 远程解析超时 | 返回超时提示，对话继续 |
| MCP stdio 启动失败 | 该服务工具缺失，其余服务正常 |
| 新契约字段缺失 | 前端按空值降级，不报错 |

---

## 13. 迁移与灰度

1. **开关默认关闭/保守**：记忆、远程解析、思考默认关闭；推荐默认开启但失败静默。
2. **数据迁移**：新表由 CodeFirst 自动创建；存量会话无需回填；摘要沿用现有列。
3. **契约灰度**：新增字段可空；旧前端忽略未知字段。
4. **按端放行**：管理端全量；业务端仅对话 + 上下文用量；APP 仅对话 + 推荐问题 + 思考折叠。
5. **回滚**：关闭配置开关即回到现状；删除新表不影响既有会话。

---

## 14. 测试方案（可落地）

### 14.1 后端单元/集成

| 需求 | 测试类 | 关键用例 |
|---|---|---|
| FR-1 记忆 | `AiAgentMemoryTests`、`AiMemoryCommandTests`、`AiMemoryRetrieverTests` | 归属隔离（跨用户返回不存在）、内容/重要度校验、近似重复更新、过期清理、无 Embedding 退化、召回阈值、失败降级、工具授权可见性 |
| FR-2 用量 | `AiContextUsageProviderTests` | 已裁剪/未裁剪口径一致、摘要 token 计算、会话不存在返回空、tokenizer 回退 |
| FR-3 思考 | `AiReasoningMappingTests`、`AiChatStreamReasoningTests` | 档位映射到 `ReasoningEffort/Output`、不支持模型静默、`TextReasoningContent` 独立帧、超长截断、停止后保留 |
| FR-4 推荐 | `AiQuestionRecommenderTests`、`AiChatRecommendationTests` | 3 条去重、超时静默、不写 usage、不占配额、关闭开关不调用 |
| FR-5 远程解析 | `AiRemoteFileParserTests` | 白名单/内网 IP/重定向/超限/非文本拒绝/无文字层 |
| FR-6 MCP | `McpClientTransportTests` | `TransportMode` 映射、非白名单命令拒绝、`InheritEnvironmentVariables=false`、进程回收 |

### 14.2 架构与契约门禁

- `ArchTests`：分层（`MudAdmin.Ai` 不引用 `MudAdmin.Documents`/FreeSql）、配置消费、日志源生成、时间源、种子 ID 段。
- `ContractTests`：新增 DTO/端点 schema diff；SSE 黄金报文包含 `reasoningDelta`/`recommendations`；权限目录包含 `ai:memory:*`。
- 配置门禁：`ConfigManifestArchitectureTests` 双向校验。

### 14.3 前端

- `frontend/packages/core/src/ai/__tests__/use-ai-chat.test.ts`：reasoning 累加、recommendations 消费、contextUsage、旧推荐请求已删除。
- `chat-message-list.test.ts`：思考折叠区、空推荐不渲染。
- `pnpm lint` / `pnpm typecheck` / `pnpm test:unit` / `pnpm check:boundaries`。

### 14.4 回归基线

- 关闭全部新开关后，对话/会话/用量行为与现状一致（黄金报文快照）。
- 现有需求说明 05/06 的验收用例不回归。

---

## 15. 实施阶段与任务清单

| 里程碑 | 范围 | 关键文件 | 门禁 |
|---|---|---|---|
| **M1（P0）** | 记忆 + 上下文用量 | `SysAiAgentMemory`、映射、`IAiAgentMemoryStore/Retriever`、`AiAgentMemoryStore`、`AiAgentMemoryRetriever`、`AiMemoryToolService`、`AiMemoryController`、`AiContextUsageProvider`、`AiSessionController`、前端记忆页 | Arch + Contract + Unit |
| **M2（P0）** | 思考 + 推荐 | `SysAiModel` 字段、`AiModelDescriptor`、`AiAgentModelParameters`、`AiAgentConfigSchema/Codec`、`MafAiChatClient`、`AiQuestionRecommender`、`chat.ts`、`chat-message-item.vue` | Unit + Contract + 前端单测 |
| **M3（P1）** | 远程解析 + MCP stdio | `IAiRemoteFileParser`、`AiRemoteFileParser`、`AiToolCatalog`、MCP 连接模型/实体/表单、`McpClientToolSource` | Unit + Integration + Contract |
| **M4（P2）** | Skills / OpenAI 兼容评估 | 仅评估文档 | 评审纪要 |

> 实施约束：新增能力一律落在独立协作者类；不整体重构 `MafAiChatClient`；不新建压缩表；不新建 SSE 传输类。

---

## 16. 验收标准与门禁

1. 需求说明 05/06 的既有验收不回归。
2. 新增 FR-1～FR-6 的验收用例全部通过（单元 + 集成 + 契约）。
3. `dotnet test tests/MudAdmin.ArchTests` 全绿（分层、配置、时间、日志、种子）。
4. `dotnet test tests/MudAdmin.ContractTests`：新增契约基线经审查后更新，黄金报文通过。
5. `dotnet test tests/MudAdmin.UnitTests`、`Modules.AiKnowledge.Tests`（如涉及）通过。
6. 离线 `IntegrationTests` 子集通过；涉及向量库的用例按环境变量跳过。
7. 前端 `pnpm lint`、`pnpm typecheck`、`pnpm test:unit`、`pnpm check:boundaries` 全绿。
8. 三端联调：管理端记忆页、业务端上下文用量、APP 思考折叠与推荐问题闭环可用。
9. 用量看板不因记忆/推荐新增"虚假调用"记录。
10. 关闭全部新开关后，行为与现状逐位一致（回归基线）。
11. 落地后同步更新 `docs/需求说明-05-AI.md`、`docs/需求说明-06-AI知识库.md` 与 `backend/AGENTS.md` 文档索引，避免需求基线与代码漂移。

---

## 附录 A 与 NetCoreKevin 借鉴映射

| NetCoreKevin 能力 | 本方案落地 | 处理方式 |
|---|---|---|
| `AIAgentMemoryService` + `AIQdrantAgentMemoryService` | FR-1 | 借鉴策略，改用 MudAdmin 端口/Embedding/权限 |
| `AIChatMessageStoreCompactionService` + `GetContextUsage` | FR-2 | 只借鉴用量口径；压缩复用现有摘要 |
| `TextReasoningContent` / `ReasoningEffort` | FR-3 | 直接映射 M.E.AI 原生类型 |
| `IsRecommendQuestion` 并行生成 | FR-4 | 迁移到服务端，补齐治理 |
| `AgentFileParseToolsService` / `ModalityContentBuilder` | FR-5 | 复用 `IDocumentTextExtractor`，仅文本类 |
| MCP http/sse/stdio | FR-6 | SSE 配置化；stdio 加安全边界 |
| SKILL.md / ZIP 技能包 | FR-7 | 仅评估，安全沙箱前置 |
| OpenAI 兼容接口 | FR-8 | 仅评估，鉴权与透传前置 |
| Shell/Python/桌面/联网/全匹配自动批准 | 不采纳 | 违背安全底线 |

## 附录 B 术语

| 术语 | 含义 |
|---|---|
| 记忆 | 跨会话可复用的用户偏好/事实/约束 |
| 上下文用量 | 当前送入模型的历史 + 摘要 + 知识 + 记忆 token 估算 |
| 思考过程 | 推理模型产生的 reasoning 内容 |
| 推荐问题 | 回答后给出的可点击追问 |
| stdio MCP | 通过本地进程标准输入输出通信的 MCP |

## 附录 C 需求追踪矩阵

| 需求组 | 主要落点 | 门禁 |
|---|---|---|
| FR-1 记忆 | Domain 实体 + Application 端口/命令 + Persistence 仓储 + Ai 召回/工具 + 控制器/前端 | Unit + Arch + Contract |
| FR-2 用量 | Ai 用量提供器 + 会话控制器 + 前端进度条 | Unit + Contract |
| FR-3 思考 | 模型字段 + 契约帧 + `MafAiChatClient` + 前端折叠 | Unit + Contract |
| FR-4 推荐 | 推荐器 + 契约帧 + 前端消费（删除旧实现） | Unit + Contract |
| FR-5 远程解析 | 端口 + `IDocumentTextExtractor` + 工具目录 + 白名单 | Unit + Integration |
| FR-6 MCP stdio | 连接模型 + `McpClientToolSource` + 管理端表单 | Unit + Integration |
| FR-7/8 评估 | 架构预留 + 安全评审 | 评审纪要 |

> 本方案为产品与架构联合设计参考，具体实施需结合公司合规、安全与法务要求确认。
