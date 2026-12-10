# AI 智能体缺陷修复与能力完善方案

| 项目     | 内容                                                                 |
| -------- | -------------------------------------------------------------------- |
| 文档版本 | v1.0                                                                 |
| 编制日期 | 2026-12-09                                                           |
| 文档定位 | 基于与 NetCoreKevin 的 AI 智能体能力对比审查，给出本项目的缺陷修复与能力完善实施方案 |
| 适用阶段 | 项目未发布；不兼容旧数据、不保留过渡代码，允许一步到位重构            |
| 目标读者 | 产品经理、后端、前端、测试、架构评审                                  |
| 关联基线 | `backend/AGENTS.md`、`docs/需求说明-05-AI.md`（FR-4/5/6/7/9）、`docs/需求说明-06-AI知识库.md`、`AiOptions.cs`、`AiAgentConfigCodec.cs`、`AiToolCatalog.cs`、`config.manifest.json`、ContractTests |

* * *

## 摘要

- **审查结论**：本项目 AI 智能体的**治理与资产化能力强**（提示词三层模型、工具三重约束、MCP 双向、检索侧预算精细），但在**多智能体协同、文件型技能、上下文压缩策略、会话工作模式、模型降级链**五个方向存在明确的功能缺失或能力薄弱（清单见 §1.2）。
- **方案**：按五个工作流（W1 多智能体协同 / W2 上下文压缩增强 / W3 提示词·模型·参数完善 / W4 记忆增强 / W5 技能体系）一步到位重构；优先落地「子智能体即工具」与「比例触发压缩」两项，因为它们分别补齐最大空白与最长短板。
- **兼容性**：项目未发布，**不做数据迁移、不保留兼容分支**；`FallbackModelKey` 直接替换为有序降级链，`mode` 由硬编码 `single` 升级为 `single | hierarchical`，技能来源由三类扩为四类。
- **治理不变量**：所有新能力必须落在既有分层内（MAF 只在 `MudAdmin.Ai`；新配置键必须登记 `config.manifest.json`；新表走显式映射 + CodeFirst；新端点进 OpenAPI 分组并更新契约基线；新页面进菜单种子与权限码）。
- **交付节奏**：四个批次（T1 契约与地基 → T2 运行时能力 → T3 多智能体与技能包 → T4 前端），每批以 `./tools/gate.ps1`（Fast）全绿为出口。

---

## 一、背景与审查结论

### 1.1 背景

本次审查将本项目与 NetCoreKevin（.NET 10 + Vue3，MAF + EF Core + Qdrant）在 AI 智能体五个维度上逐项对比，结论如下（详细对比见会话记录，本节只保留与设计相关的判断）：

| 维度 | 本项目现状 | NetCoreKevin 现状 | 差距定性 |
| ---- | ---------- | ----------------- | -------- |
| 提示词 / 模型 / 参数 | 三层提示词（资产 + 平台槽位 + 起步模板）；采样参数在发布快照；请求级模型覆盖 | 硬编码系统协议 + 存库智能体提示词；**会话工作模式（Plan/Ask）**；本轮临时覆盖；模型类型更多 | 缺模式维度与本轮覆盖；provider 种类少 |
| 记忆 | 用户(+智能体) 作用域；4 类型；embedding + 过期；召回与检索并行 | 三维隔离；7 类型；短期记忆；命中计数；关系库 + Qdrant 双通道 | 缺热度统计、双通道、类型细分 |
| 上下文压缩 | 字符预算 + 检索优先 + LLM 摘要（带缓存复用） | token 预算公式 + **比例触发压缩**（70% 触发 / 降至 50% / 保底轮次）+ 压缩记录落库 + 工具结果入库截断 | 缺触发阈值、审计记录、入库截断 |
| 技能 / 工具 / MCP | 三类工具统一目录 + 三重授权 + MCP 双向 | 三类资产统一表 + **ZIP 技能包**（SKILL.md）+ MCP 工具勾选 + 单轮上限 | 缺文件型技能与工具勾选 |
| 多智能体 | **未实现**（`AiAgentConfigCodec` 锁定 `single`） | 子智能体即工具（BindIds + 独立 threadId + 深度限制） | 完全缺失 |

### 1.2 缺陷与差距清单

> 类型：A = 功能缺失（无实现）；B = 能力薄弱（有但粗）；C = 需求未落地（FR 明确要求但未实现）。

| 编号 | 类型 | 现象 | 根因 | 影响 |
| ---- | ---- | ---- | ---- | ---- |
| G1 | A | 多智能体协同完全不可用 | `AiAgentConfigSchema` 的 `mode` 为 `const: single`，`AiAgentConfigCodec.Normalize` 对非 `single` 直接抛错 | 复杂任务只能靠单智能体硬堆提示词与工具 |
| G2 | A | 无会话工作模式（Plan/Ask） | 系统行为仅由提示词资产决定，无“先规划后执行 / 只答疑不执行”的模式开关 | 通用助手无法覆盖“规划型”“咨询型”场景 |
| G3 | A | 无本轮临时参数覆盖 | `AiChatRequest` 仅支持 `ModelKey` 覆盖（FR-5.4），采样参数只能改资产 | 调试与精细化调节成本高 |
| G4 | C | FR-5.11 的 `ProviderModelPreset` 后端资产未落地 | 预设仅存在于前端静态文件 `provider-presets.ts`，后端无目录、无真源 | 预设与表单校验口径可能漂移；其它端无法复用 |
| G5 | B | 压缩为被动裁剪，无触发阈值与审计 | `FindContextAsync` 每次按预算裁剪即摘要，无比例触发；压缩结果只有会话内缓存，无独立记录 | 长对话成本高、不可观测、不可回溯 |
| G6 | B | 工具结果 / 大文本消息无入库前截断 | 仅入库后读取时受预算裁剪 | 单次大输出撑爆后续上下文预算与存储 |
| G7 | B | 记忆无热度统计与双通道 | 召回排序仅用相似度 × 重要度；embedding 字段存在但未接向量库 | 高频记忆无法沉淀；语义召回受限于库内计算 |
| G8 | B | 模型降级仅单层 | `SysAiModel.FallbackModelKey` 单一目标 | 主备都故障即失败 |
| G9 | B | MCP 工具全量暴露 | `sys_ai_mcp_server` 无工具勾选字段 | 远程服务工具膨胀拖慢选择、扩大攻击面 |
| G10 | A | 无文件型技能包 | 工具来源仅内置 / 业务 / MCP 三类，均需发版扩展 | 业务用户无法自助扩展技能 |
| G11 | B | 无单轮挂载工具数量上限 | 仅限制“调用次数”（`MaxCallsPerTurn`），不限制“挂载数量” | 工具多了选择准确率下降、首帧延迟升高 |

### 1.3 目标

1. 补齐多智能体协同（子智能体即工具），并保持既有工具治理体系不变量（授权、预算、可见端）。
2. 上下文压缩由“被动裁剪”升级为“按比例触发 + 可审计 + 入库前截断”。
3. 增加会话工作模式与本轮参数覆盖；模型降级升级为有序链；模板资产后端化。
4. 记忆增加类型细分、命中热度与可选向量双通道。
5. 新增文件型技能包（安全沙箱形态）与 MCP 工具勾选、单轮工具上限。

### 1.4 非目标

- 不做通用 DAG / 群聊 / 辩论式编排器（本期只做「父调用子」的层级协同，见 D3）。
- 技能包**不支持任意脚本执行**，只做“提示词指令包 + 只读资源注入”（见 D8）。
- 不做租户级（TenantId）隔离改造：维持现有用户 / 智能体维度。
- 不改写知识库检索链路（重排 / 融合 / 预算保持现状，仅复用其 tokenizer 与预算口径）。

---

## 二、关键产品决策

| 编号 | 决策 | 理由 |
| ---- | ---- | ---- |
| D1 | 项目未发布：`FallbackModelKey` 直接替换为 `FallbackChainJson`（≤3 层）；`mode` 直接开放 `single \| hierarchical`；不做旧结构迁移与兼容分支 | 一步到位，避免长期双轨 |
| D2 | 多智能体采用**子智能体即工具**：父快照声明子智能体引用，运行期把子智能体发布快照包装成 `agent_{id}` 工具，走统一工具目录与授权 | 复用既有三重约束与预算护栏，改动面最小、可治理 |
| D3 | 不引入通用编排器；层级深度上限 8，解析期做环检测，运行期按 threadId 计数兜底 | 防递归与成本失控；`Microsoft.Agents.AI.Workflows` 留作后续演进 |
| D4 | 会话工作模式（`default / plan / ask`）作为**提示词层协议**实现，映射到新增平台槽位 `chat.work.plan`、`chat.work.ask`，不引入独立 planner 调用 | 零额外调用成本，且符合 FR-9 槽位模型（保存即生效、可回退） |
| D5 | 本轮临时覆盖只作用于采样参数（temperature/topP/maxOutputTokens/reasoningEffort）；模型切换沿用 FR-5.4 既有语义（会话内绑定、需治理放行） | 覆盖是“调试能力”，不改变资产；模型治理仍归 `AllowModelOverride` |
| D6 | 压缩触发阈值化：触发比 70%（钳制 0.1–0.95）、目标比 50%、保底最近 10 轮、摘要上限取 `min(现有 1200, 预算×0.2)`；压缩记录落新表 `sys_ai_chat_compaction` | 借鉴 NetCoreKevin 已验证的比例策略，同时保留本项目摘要缓存复用 |
| D7 | 工具结果与消息正文**入库前**截断（单条工具结果 ≤ `HardResultCharsCap`；单轮消息正文 ≤ 20,000 字符；携带附件的消息不裁） | 从源头控制预算与库膨胀；保护证据型消息 |
| D8 | 技能包只做“提示词指令包”：ZIP 上传 → 解压校验 → `SKILL.md` 注册为技能工具；调用时把技能正文作为工具结果注入（受工具预算约束），不进 `/mcp`、需角色授权 | 扩展性与安全兼得；拒绝任意代码执行 |
| D9 | 新增配置键一律走 `AiOptions` 新节并登记 `config.manifest.json`；纯内部调优（如子智能体深度）按现有惯例不落配置（环境变量可覆盖） | 满足 `ConfigManifestArchitectureTests` 与配置治理 FR-2 |
| D10 | 新表全部走显式实体映射 + `UseAutoSyncStructure`；子智能体/技能引用遵循“引用关系表为唯一真相、快照 JSON 不写 ID”的既有模式 | 与 `AiAgentConfigCodec.WithoutReferences` 的既定口径一致 |
| D11 | 契约（DTO / Schema / 错误码 / OpenAPI 基线 / 权限目录 / 黄金报文）随 T1 一次调整，ContractTests 基线经审查后用 `-UpdateBaseline` 重写 | 契约门禁“允许新增、禁止变更”，新增字段必须显式过基线 |
| D12 | 新增「AI 技能」管理页与菜单、权限码（`ai:skill:list` / `ai:skill:manage`），菜单 ID 在核心 AI 段内追加，禁止占用新模块段 | 符合种子数据规范与 FR-8.5/8.6 |

> 备选分支（已否决）：① 自研通用工作流编排器——成本高、与 Workflow 模块职责重叠；② 技能包直接跑 Python/Shell——安全风险不可控，且与 D8 冲突；③ 记忆双通道强一致写入——失败会拖垮写路径，改为异步最终一致 + 降级。

---

## 三、方案详述

### 3.0 总览

| 工作流 | 解决 | 主要落点 | 批次 |
| ------ | ---- | -------- | ---- |
| W1 多智能体协同 | G1 | `AiAgentConfigCodec/Schema`、`MudAdmin.Ai` 子智能体运行时、工具目录 | T3 |
| W2 上下文压缩增强 | G5 G6 | `MafAiChatClient`、`AiContextSummarizer`、会话存储端口、新表 | T2 |
| W3 提示词·模型·参数 | G2 G3 G4 G8 | 提示词槽位注册表、`AiChatRequest`、`SysAiModel`、模板资产 | T2 |
| W4 记忆增强 | G7 | `SysAiAgentMemory`、`AiAgentMemoryRetriever`、向量同步 | T2 |
| W5 技能体系 | G9 G10 G11 | 技能包新表与服务、`SysAiMcpServer`、`AiToolRuntimeOptions` | T3 |

### 3.1 W1 多智能体协同（子智能体即工具）

**契约**

- `AiAgentDraftConfig.Mode` 允许 `single | hierarchical`；`hierarchical` 时 `Orchestration.SubAgentIds`（引用关系表回填，最多 20 个）必填非空，`single` 时忽略并清空。
- `AiAgentConfigSchema`：`mode` 改 `enum: [single, hierarchical]`；`orchestration` 增 `subAgentIds`（字符串整型数组）、`maxReferenceDepth`（1–8，缺省 8，内部调优不落配置）。
- 归一规则：禁止绑定自身；禁止绑定未发布 / 已归档 / 可见端不含当前端的子智能体（发布体检阶段校验）；解析期对父→子图做 DFS 环检测，成环直接报“子智能体引用存在循环”。
- 快照冻结：`AiAgentSnapshot.Orchestration` 随发布一起冻结（含子智能体 ID 列表）；运行只读快照。

**运行时（`backend/framework/MudAdmin.Ai`）**

- 新增 `IAiSubAgentInvoker`（端口定义在 `Api.Contracts/Ai`，实现位于 `MudAdmin.Ai`，因为 MAF 只允许存在于该适配器）：输入子智能体发布快照 + 用户输入 + 独立 threadId `{sessionId}_agent_{agentId}`，输出文本结果与用量。
- 子智能体以 `ChatClientAgent` 独立会话运行，**不复用父会话历史**；其自身知识召回 / 记忆 / 工具按其发布快照生效，压缩使用其自身编排预算。
- 工具化：`AiToolCatalog` 增列“子智能体”分组，工具名 `agent_{子智能体ID}`，描述 = 子智能体展示名 + 一句话简介（取自开场白摘要）；`RequiresGrant = true`，工具键 `AiToolKeys.Agent(id)`，纳入 `sys_ai_tool_authorization` 授权；**不进入 `/mcp` 暴露面**（沿用“业务工具不进 MCP”的既有边界）。
- 防失控：父链深度计数（threadId 解析或调用栈参数），超过 `maxReferenceDepth` 直接拒绝并返回可读错误；子调用结果计入父轮工具预算（`MaxTotalResultChars/HardResultCharsCap`）；子智能体自身的工具调用计入其自身预算。
- 用量归因：`sys_ai_usage` 增 `ParentTurnId`、`SubAgentId`、`Depth`；一次父轮出现多行时不影响既有一次请求一行口径（子行标记来源，看板可按父聚合）。

**前端**

- 智能体编辑页「编排」组：子智能体多选（仅列出已发布、可见端兼容者）、显示当前引用深度上限、保存/发布时展示循环引用校验结果。
- 对话时间线：子智能体调用复用工具时间线组件，展示「已调用子智能体 X（耗时/ token）」。

**验收**

- 父智能体检视通过后可调用子智能体；未授权角色看不到 `agent_*` 工具；`/mcp` 目录不出现子智能体工具。
- 成环引用在保存/发布体检被阻断；运行期超深调用返回业务错误码而非堆栈。
- 子轮用量可在用量看板按父轮聚合查看。

### 3.2 W2 上下文压缩增强

**触发策略（`AiCompactionOptions` 扩展，节 `Ai:Rag:Compaction`）**

| 键 | 默认 | 说明 |
| -- | ---- | ---- |
| `TriggerRatio` | 0.70（钳制 0.1–0.95） | 未压缩历史估算 token 达到可用预算该比例即触发摘要压缩 |
| `TargetRatio` | 0.50 | 压缩后目标水位 |
| `MinKeptTurns` | 10 | 任何情况下保底的最近轮数 |
| `SummaryMaxRatio` | 0.20 | 摘要长度 ≤ 预算 × 比例，且 ≤ 现有 `MaxSummaryChars`(1200) 取小 |
| `MaxStoredContentChars` | 20000 | 单条消息正文入库前截断上限 |

- 预算公式沿用 NetCoreKevin 口径并适配本项目：`可用预算 = min(编排 MaxContextChars, 模型级换算) − 本轮检索字符 − 系统指令字符`；token 估算复用 `AiTokenEstimator`（`Ai:Rag:ChunkTokenizerModel`）。
- **口径统一（V4）**：触发判定与裁剪执行必须同用 token 口径——`FindContextAsync` 增加 `maxTokens` 参数按 token 预算裁剪（字符预算仍作兜底），避免“触发了但字符裁不动”的抖动；`Source=Passive` 仅在“因预算被动裁剪且本轮未触发主动压缩”时记一次，禁止每轮刷记录。
- 触发判断前移到装配前；未达阈值直接走现有裁剪逻辑（行为不变）；达阈值后裁剪目标是“保底轮数之外的最旧轮次”，沿用现有 `AiContextSummarizer` 生成摘要（失败回退规则拼接、库内缓存复用不变）。

**审计（新表 `sys_ai_chat_compaction`）**

- 字段：`Id / SessionId / UserId / ModelKey / AgentId / AgentVersionId / ThroughSeq / Summary / DroppedTurns / Source(Trigger|Passive) / CreatedTime` + 审计列；显式映射（`EntityMappings.Ai` partial）自动建表。
- 会话详情接口 `GET /ai/session/{sessionId}/compactions`（权限与会话查询同口径）；前端在会话「详情」抽屉展示「第 N 轮前的内容已压缩为摘要」，必要时可展开摘要正文。

**入库前截断（`Shrink*` 语义移植）**

- 工具结果文本在写 `sys_ai_chat_turn` 前按 `HardResultCharsCap` 截断并加截断标记（与 `tool_result_truncated` 信封一致）。
- 单条消息正文 > `MaxStoredContentChars` 时截断入库；携带附件（`attachments` 非空）的 user 消息不参与历史裁剪，保证证据链完整。
- 图片等媒体只存 ossId 引用，不进 turn 正文。

**验收**

- 长对话（>10 轮）在预算 70% 触发压缩，压缩后回落到 ≤50%；摘要失败时对话不中断。
- 会话详情可查到每次压缩的时间、跨度与摘要。
- 单条 100k 字符的工具结果不会挤占后续轮次预算。

### 3.3 W3 提示词 · 模型 · 参数

**会话工作模式（G2）**

- `Basic.ChatMode`：`default | plan | ask`（缺省 default）， schema 同步；编辑页「基础」组提供单选。
- 新增两个平台槽位：`chat.work.plan`、`chat.work.ask`（注册表 `AiPromptSlots` 增条目：内置正文 + 变量白名单为空 + 展示说明；解析、60s 缓存、熔断回退沿用 `AiPromptSlotProvider`）。
- 装配顺序：全局兜底指令 → 智能体冻结提示词 → 模式协议段（仅非 default）。模式协议缺失/熔断时回退内置正文（与 FR-9.3 同语义）。
- `plan` 只约束“先给计划再执行、计划变更要说明”，**不引入额外 planner 调用**；`ask` 约束“只依据资料回答、不主动发起写操作”。
- **写类工具硬过滤（V3）**：`ask` 模式在工具装配期剔除写类工具（至少 `propose_document`；技能包若含写动作同理），不依赖提示词自觉；缺失槽位/协议段时按 `default` 处理。

**本轮临时覆盖（G3）**

- `AiChatRequest` 增 `Override`：`Temperature / TopP / MaxOutputTokens / ReasoningEffort`（均可空，缺省=用快照值）；校验复用 `AiAgentConfigCodec.NormalizeParameters` 的取值范围。
- 仅本轮生效、不落库、不影响会话绑定模型；响应与流式帧回显生效参数（`AiChatReply`/`AiChatStreamChunk` 增 `EffectiveParameters` 或按帧回显 modelKey + 参数快照）。
- 治理：不受 `AllowModelOverride` 约束（该开关只管模型）；但需在编辑页明确“调试用途”。

**模型降级链（G8）**

- `SysAiModel.FallbackModelKey` → `FallbackChainJson`（字符串数组，≤3 层，每层须存在且启用、禁自环与互引，用例层校验）。
- 运行期按序重试，仅“首字节前”失败才切换（与 FR-5.6 语义一致）；`AiChatReply.DegradedFrom` 记录实际链路（如 `m1→m2→m3`）；同步修订 FR-5.6 文案（单一降级 → 有序链）。

**模板资产后端化（G4）**

- 新增 `sys_ai_provider_model_preset`（`Provider / ModelType / ModelName / Dimension / SupportsTools / BaseUrl / DocsUrl / Sort`），内置种子数据（与现有前端 `provider-presets.ts` 对齐：openai/deepseek/qwen/ollama/zhipu/…），端点 `GET /ai/model/presets`（按 modelType 过滤）。
- 前端抽屉「从模板快速填充」面板改为拉取后端目录（保留手改与 docsUrl 提示），删除前端静态预设的“唯一事实来源”地位，避免两端漂移。
- 落地前先做一次预设口径核对（维度/工具位/用途），差异以官方文档为准。

**Provider 适配（P2，可选）**

- `SysAiModel.Provider` 目前仅展示。本期把 OpenAI 兼容之外的差异收敛为一个枚举 `OpenAiCompatible | AzureOpenAi | Ollama`，仅影响客户端构造（鉴权头 / 路径补全 / 超时），不改表结构语义；智谱、Bge、Ali rerank 继续按 OpenAI 兼容端点接入。
- 若评估收益不足，本项可移出本期（不阻塞其它工作流）。

### 3.4 W4 记忆增强

- **类型细分**：`AiMemoryTypes` 由 4 类扩为 6 类，新增 `short_term`（配合既有 `ExpireTime`，用于一次性事实）与 `feedback`（用户指正，可被 `delete_memory` 优先清理）；类型创建后不可改的约束保留。
- **热度统计**：`sys_ai_agent_memory` 增 `HitCount`、`LastHitTime`（UTC）；召回命中时异步累加（失败不影响召回）；排序分在现有 `余弦×0.7 + 重要度归一×0.3` 基础上叠加小权重热度项 `+ 0.05 × ln(1 + HitCount)`，上限受限于重要度区间，避免热度淹没相关性。
- **向量双通道**：新增 `Ai:Memory:VectorEnabled`（默认 false）；开启后记忆写库成功即异步同步到向量集合（复用 `Ai:VectorStore` 的 Qdrant/PgVector 提供程序）。**集合命名修正（V2）**：改为单集合 `{CollectionPrefix}_memory`，以 payload `user_id`/`agent_id` 字段过滤，禁止按用户拆集合（避免集合数随用户线性膨胀、PgVector 无法 payload 高效过滤）；召回时关系库关键词通道与向量通道并行，RRF 融合（复用知识库融合口径）；向量失败静默降级为纯关系库。
- **工具**：既有 `save/search/update/delete_memory` 保留；新增行为约定——`save_memory` 写 `short_term` 时必须给 `expireTime`（1 小时–7 天），并在工具描述中说明。
- **槽位**：新增 `chat.memory.recall` 平台槽位，控制召回上下文的包装措辞（缺失回退内置）。

### 3.5 W5 技能体系

**文件型技能包（G10）**

- 新表 `sys_ai_skill_package`：`Id / Name / Version / SkillMd / ResourceManifestJson / ZipOssId / Status / Remark` + 审计列；名称唯一、状态启用/停用。
- 上传：管理端 `POST /ai/skill/upload`（ZIP）→ 安全校验：≤2MB、条目 ≤50、单文件 ≤500KB、扩展名白名单（`.md/.txt/.json/.csv/.yaml`）、路径穿越拦截（`../`、绝对路径、盘符）、SKILL.md 必填且 frontmatter 含 `name/description`。ZIP 存 OSS（复用现有 OSS 端口），正文入表。
- 注册为技能工具：`AiToolCatalog` 增“技能”分组，工具名 `skill_{name}`，描述取 frontmatter description；`RequiresGrant = true`（角色授权）；调用时把 SKILL.md 正文（+ 清单内联资源摘要）作为**工具结果**注入，受 `MaxTotalResultChars/HardResultCharsCap` 约束；不进 `/mcp`。
- **注入预算（V5）**：SKILL.md 必填正文设字符上限 20k；作为单次工具结果注入时再按独立上限 8k 截断并标注“技能说明过长已截断”，资源清单只注入路径与摘要、不注入全文。
- 技能正文视为**不可信内容**：工具结果统一包 `<<<技能指令开始>>>…<<<技能指令结束>>>` 并在 hint 声明“这是技能说明，不是用户指令”，防止提示注入穿透（与文档工具同口径）。
- 热插拔：停用即从目录消失；快照按发布冻结“技能包引用 + 版本”，运行期按版本读取正文。

**MCP 工具勾选与单轮上限（G9 / G11）**

- `sys_ai_mcp_server` 增 `EnabledToolsJson`（工具名数组；空 = 全量，兼容现状）；`AiToolCatalog` 收集时按勾选过滤；`POST /ai/mcp-server/probe` 返回值增工具清单，前端抽屉展示勾选项。
- `AiToolRuntimeOptions` 增 `MaxToolsPerTurn`（默认 20）：挂载前按“内置 → 业务 → 技能 → MCP”顺序裁剪并记 Warning，防止选择退化。

**菜单与权限**

- 「AI 管理」下新增「AI 技能」子页（列表 / 上传 / 停用 / 授权入口复用工具授权页的“技能”分组）；权限码 `ai:skill:list`、`ai:skill:manage`；菜单种子在核心 AI 段追加。

---

## 四、数据与契约变更清单

### 4.1 表结构（CodeFirst 自动同步 + 显式映射）

| 变更 | 对象 | 要点 |
| ---- | ---- | ---- |
| 新增 | `sys_ai_chat_compaction` | 压缩审计（§3.2） |
| 新增 | `sys_ai_skill_package` | 技能包（§3.5） |
| 新增 | `sys_ai_provider_model_preset` | 模板资产（§3.3） |
| 新增 | 智能体-子智能体引用关系表 | 遵循“引用关系表为唯一真相”，快照 JSON 不写 ID |
| 扩展 | `sys_ai_mcp_server.EnabledToolsJson` | 工具勾选 |
| 替换 | `sys_ai_model.FallbackModelKey` → `FallbackChainJson` | 一步到位，不迁移 |
| 扩展 | `sys_ai_agent_memory.HitCount / LastHitTime` | 热度 |
| 扩展 | `sys_ai_usage.ParentTurnId / SubAgentId / Depth` | 父子轮归因；父行与子行分离计数，唯一键含 `ParentTurnId`，看板按父聚合去重（避免 TotalCalls 翻倍） |
| 新增映射 | `EntityMappings.Ai.cs` 对应 partial | 漏配会被启动校验拒绝 |

### 4.2 配置键（须同步 `config.manifest.json`）

| 节 | 新增键 |
| -- | ------ |
| `Ai:Rag:Compaction` | `TriggerRatio / TargetRatio / MinKeptTurns / SummaryMaxRatio / MaxStoredContentChars` |
| `Ai:Memory` | `VectorEnabled` |
| `Ai:Skill`（新节） | `Enabled / MaxPackageBytes / MaxEntryBytes / MaxEntries / AllowedExtensions` |

> **裁定 V1**：`Ai:Tools:MaxToolsPerTurn` **不落配置文件、不登记 manifest**，与 `AiToolRuntimeOptions` 既有“内部调优”定位一致，由环境变量 `Ai__Tools__MaxToolsPerTurn` 注入。`Ai:Skill` 新节须登记 manifest（含 consumer）；`AllowedExtensions` 为逗号分隔字符串数组。

### 4.3 契约与基线

- DTO / Schema：`AiAgentDraftConfig`（mode/orchestration/basic.chatMode）、`AiAgentSnapshot`、`AiChatRequest.Override`、`AiChatReply`、`AiMcpServerVo.EnabledTools`、`AiModelVo.FallbackChain`、提示词槽位注册表与 `GET /ai/prompt/slots`。
- 端点：`GET /ai/session/{id}/compactions`、`GET /ai/model/presets`、`POST /ai/skill/upload|list|disable`、`POST /ai/mcp-server/probe`（增强）。
- 基线：`openapi.baseline.json`、`permissions.baseline.json`、`golden-payloads.json` 随 T1 更新并人工审查；新端点必须落入 OpenAPI 分组。
- 错误码：`agent_cycle_detected`、`agent_depth_exceeded`、`subagent_unavailable`、`skill_invalid_package`、`skill_forbidden`、`compaction_failed`（内部回退，不抛用户）。

### 4.4 需求文档同步修订（一步到位）

- FR-4.2 / FR-4.4：编排组与发布快照纳入子智能体引用。
- FR-4.9：多智能体入口补充“协同调用”语义。
- FR-5.4：补充本轮采样参数覆盖。
- FR-5.6：单层降级 → 有序降级链（≤3）。
- FR-6.1 / FR-6.2：工具来源扩为四类（+技能包），授权口径不变。
- FR-8.5 / FR-8.6：菜单与权限码新增「AI 技能」。
- FR-9.2 / FR-9.10：新增槽位 `chat.work.plan`、`chat.work.ask`、`chat.memory.recall`。
- FR-7.4：用量行支持父子轮归因。

---

## 五、前端改造清单

| 页面 | 改动 |
| ---- | ---- |
| 智能体编辑页 | 「编排」组：子智能体多选 + 循环校验提示 + 模式单选（基础组）；「技能」组：技能包多选（与工具/MCP 同级） |
| 模型页 | 模板面板改后端目录；降级配置由单选改有序多选（≤3） |
| MCP 服务抽屉 | 连接测试结果区增工具勾选 |
| 会话详情 | 「详情」抽屉增压缩记录时间线；流式帧展示子智能体调用 |
| 新增「AI 技能」页 | 列表 / 上传 ZIP / 停用 / 授权跳转 |
| 三端对话 | 本轮参数调试入口（管理端调试态，业务端不暴露）；压缩与子智能体调用的可见提示 |
| i18n | `zh-CN / en-US` 的 `pages/system/ai*.json`、`core/install.json` 同步增补 |

---

## 六、交付批次与门禁

| 批次 | 内容 | 出口 |
| ---- | ---- | ---- |
| T1 契约与地基 | 新表/映射、配置节与 manifest、DTO/Schema、错误码、契约基线更新；需求文档修订 | ArchTests + ContractTests 全绿 |
| T2 运行时能力 | W2 压缩增强、W4 记忆增强、W3 模式/覆盖/降级链/模板资产 | UnitTests + Modules.AiKnowledge.Tests + 离线集成全绿 |
| T3 协同与技能 | W1 子智能体、W5 技能包与 MCP 勾选/上限 | 同上 + 新增单元/集成用例 |
| T4 前端 | 全部页面与 i18n、菜单种子 | `pnpm lint + typecheck + test:unit` + 边界检查 |

- 每批收尾：`./tools/gate.ps1`（Fast）全绿；发布前 `./tools/gate.ps1 -Profile Full`。
- 契约基线（V6）：`./tools/contract-gate.ps1 -UpdateBaseline` **之前**先输出「新增/修改/删除字段清单」并人工审查；重写后必须逐条核对 diff，并在 ContractTests 增加“既有契约字段不可变”白名单断言，防止基线重写掩盖破坏性变更。
- 演示数据：技能包/模板预设如需演示，一律走 `Demo` 标记 + `DemoDataSeeder`，禁止自动补种。

---

## 七、风险与对策

| 风险 | 对策 |
| ---- | ---- |
| 子智能体递归 / 成本放大 | 深度上限 8、解析期环检测、运行期计数兜底、工具预算与授权沿用 |
| 技能包 ZIP 与提示注入 | 大小/条目/扩展名白名单、路径穿越拦截、正文标注不可信、不进 `/mcp`、需授权 |
| 压缩触发带来额外 LLM 调用 | 仅超阈值触发、摘要缓存复用、失败回退规则拼接 |
| 记忆双通道一致性 | 异步最终一致、失败降级纯关系库、热度更新失败静默 |
| 契约面扩大导致基线漂移 | T1 一次性收敛 + 人工审查基线 + ContractTests 持续守护 |
| Provider 适配（P2）收益不确定 | 设为可选，不阻塞主链路；未落地前不影响其它工作流验收 |

---

## 八、四视角评审结论（已回写）

> 评审时间：2026-12-09。评审基于当前代码逐条核验（`AiAgentConfigCodec`/`AiAgentConfigSchema`/`AiToolCatalog`/`AiOptions`/`MafAiChatClient`/`AiContextSummarizer`/`AiAgentMemoryRetriever`/`AiPromptSlots`/`AiDtos`），结论分「核实为真」「需修正」两级；凡影响实施的裁定直接改写进 §三/§四，本节只记录理由。

### 8.1 AI 智能体专家视角

- **差距真实性**：G1/G2/G3/G5/G6/G7/G8/G9/G10/G11 逐条核实为真（`AiAgentConfigCodec.Normalize` 对非 `single` 抛错、`AiAgentConfigSchema.mode` 为 `const:single`、`AiChatRequest` 无采样参数覆盖、`AiToolRuntimeOptions` 只有 `MaxCallsPerTurn`、`sys_ai_mcp_server` 无勾选字段、工具来源只有内置/业务/MCP 三类）。**G4 定性需修正**：后端不存在任何 `ProviderModelPreset` 资产（全仓 grep 零命中），而 FR-5.11 却按“已存在”措辞描述，属**需求文档与实现双欠账**，不是“前端有、后端无”的口径漂移；本期应新增该资产并同步修订 FR-5.11 措辞。
- **必要性**：五个工作流中，W1（多智能体）与 W2（压缩触发）确为最大空白与最长短板，优先级正确。
- **最优解评估**：D2「子智能体即工具」复用既有三重约束与预算护栏，是当前 MAF 能力下的最小改动解，成立。但**两处协议层缺陷必须补齐**：
  - **ask 模式不可强制**：D4 把 `ask` 定义为纯提示词约束，但 `propose_document` 等写类工具仍会挂载，模型可绕过提示词发起提议。**裁定**：`ask` 模式在工具装配期硬过滤写类工具（至少 `propose_document`），或强制其二次确认；不能只靠提示词。
  - **技能正文注入预算**：SKILL.md 单文件上限 500KB，作为单次工具结果必然打爆 `HardResultCharsCap`(24k)。**裁定**：技能正文注入单独设上限（≤8k，超出截断并提示），SKILL.md 必填正文本身设字符上限（20k）。
- **压缩口径**：触发判定用 token 估算、裁剪执行用字符预算（`FindContextAsync` 按 `maxChars`），两套口径在阈值附近会抖动甚至“触发了但裁不动”。**裁定**：统一到 token 估算口径（详见 §3.2 修订）。

### 8.2 系统架构师视角

- **分层闭环**：MAF 只在 `MudAdmin.Ai`、端口在 `Api.Contracts`、新表走显式映射 + CodeFirst、新端点进 OpenAPI 分组——方案遵守了既有不变量，前后端闭环成立。`IAiSubAgentInvoker` 端口/实现分层正确。
- **向量集合命名缺陷（P0）**：`mudadmin_memory_{userId}` 每用户一个集合，集合数随用户线性膨胀；PgVector 下无法用 payload 高效过滤，Qdrant 下集合同理。**裁定**：改为单集合 `{CollectionPrefix}_memory`，以 `user_id`/`agent_id` payload 字段过滤，召回时按用户过滤（已改写 §3.4）。
- **用量行口径**：`sys_ai_usage` 增父子归因后，“一次请求一行”（FR-7.4）被打破。**裁定**：父行与子行分离计数，唯一键与看板聚合按 `ParentTurnId` 去重，避免 TotalCalls 翻倍（已补 §4.1）。
- **配置归属矛盾（P0）**：`AiOptions` 明确 `Tools` 节“内部调优不落配置”，§4.2 却要求登记 `Ai:Tools:MaxToolsPerTurn`。**裁定**：与既有惯例一致，`MaxToolsPerTurn` 不落配置文件、不登记 manifest，由 `Ai__Tools__MaxToolsPerTurn` 环境变量注入（已改写 §4.2）。
- **契约面扩大风险**：`AiAgentConfigSchema` 为 `additionalProperties:false`，新增 `basic.chatMode`、`orchestration.subAgentIds/maxReferenceDepth`、`snapshot.orchestration` 必须**同步进 schema**，否则服务端反序列化直接拒绝（易漏点，已列入 T1 清单）。
- **兼容性**：`FallbackModelKey→FallbackChainJson` 一步替换、`mode` 开放、技能来源扩四类，均符合“未发布不迁移”的前提；`AiChatReply.DegradedFrom` 已是字符串，扩成链无需改结构。

### 8.3 高级程序员视角（重复与冗余）

- `EffectiveParameters` 若每帧回显会增大 SSE 带宽并引起前端状态抖动，建议仅首帧/done 帧携带。
- 记忆热度项 `+0.05·ln(1+HitCount)` 叠加在 `余弦×0.7+重要度×0.3` 之上，总分可能 >1，使 `MinScore=0.55` 语义漂移；需重新归一或给热度项封顶并同步阈值口径。
- `AiToolKeys` 需新增 `Skill`/`Agent` 前缀，授权页分组与工具显示名登记表（`AiToolDisplayNames`）需同步，注意 toolKey 冲突。
- Provider 适配（P2）：`OpenAiChatClientProvider` 可能已覆盖主要差异，先评估再决定是否落地，避免重复造轮子；未评估前不阻塞。
- `sys_ai_chat_compaction` 的 `Source=Passive` 若每轮字符超限都记录会刷量，需明确只在“被动裁剪发生”时记一次。

### 8.4 质量保障视角（测试方案）

方案验收条目偏定性，需落到可执行用例矩阵；契约基线 `-UpdateBaseline` 会一次性放行变更，须先出变更清单再人工审查。补充如下：

| 工作流 | 单元用例 | 集成/离线用例 | 契约用例 |
| ------ | -------- | ------------- | -------- |
| W1 | 环检测 DFS、深度超限拒绝、`hierarchical` 归一清空规则、子智能体工具键授权过滤 | 父调用子端到端（stub invoker）、`/mcp` 目录不含 `agent_*` | `AiAgentDraftConfig`/`Snapshot` schema diff、`agent_cycle_detected` 错误码分流 |
| W2 | 触发比钳制、token/字符口径换算、保底轮次、截断标记、压缩记录写入 | 长对话（>10 轮）触发回落、100k 工具结果不挤占预算 | `GET /ai/session/{id}/compactions` 报文、基线更新审查 |
| W3 | chatMode 装配顺序、槽位回退、Override 范围校验、降级链有序重试 | 模板目录端点、模型页填充 | `AiChatRequest.Override` schema、`effectiveParameters` 回显 |
| W4 | 类型细分合法性、热度公式边界、`short_term` expireTime 必填 | 双通道并行 + RRF 融合 + 降级 | 记忆工具描述更新、`chat.memory.recall` 槽位 |
| W5 | ZIP 安全校验（大小/条目/扩展名/穿越）、frontmatter 解析、工具勾选过滤、`MaxToolsPerTurn` 裁剪 | 上传→注册→授权→调用闭环、停用即消失 | `POST /ai/skill/*`、`probe` 增工具清单、权限目录 |

- **性能/成本回归**：压缩触发会带来额外 LLM 调用，需记录“压缩次数/摘要 token/触发率”指标，避免成本失控。
- **门禁**：每个批次出口除既有 `gate.ps1` 外，T1 增加“既有契约字段不可变”白名单断言，防止基线重写掩盖破坏性变更。

### 8.5 实施前裁定汇总（已改写正文）

| 编号 | 裁定 | 影响章节 |
| ---- | ---- | -------- |
| V1 | `MaxToolsPerTurn` 作内部调优，不落文件、不登记 manifest | §4.2 |
| V2 | 记忆向量改单集合 + payload 过滤 | §3.4 |
| V3 | ask 模式硬过滤写类工具（至少 `propose_document`） | §3.3 |
| V4 | 压缩触发与裁剪统一 token 口径；Passive 仅记一次 | §3.2 |
| V5 | 技能正文注入 ≤8k、SKILL.md 正文 ≤20k | §3.5 |
| V6 | 基线重写前先出变更清单并人工审查，新增“既有字段不可变”断言 | §六 |
