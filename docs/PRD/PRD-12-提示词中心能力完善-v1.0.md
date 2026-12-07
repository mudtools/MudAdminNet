# PRD-12 · AI 提示词中心能力完善（提示词资产 → 提示词中心）

| 项 | 内容 |
|---|---|
| 文档版本 | **v1.1（评审中）** |
| 编制角色 | 产品经理 + 系统架构师（联合视角） |
| 编制日期 | 2026-12-07 |
| 适用代码 | `backend/framework/MudAdmin.Domain/System/SysAiPrompt.cs`；`backend/framework/MudAdmin.Application/System/SysAiPromptCommands.cs`、`AiAgentConfigCodec.cs`、`AiAgentPublishValidator.cs`；`backend/framework/MudAdmin.Persistence.FreeSql/{ReadModels/System/AiAssetQueryHandlers.cs, Persistence/Repositories/SysAiPromptRepository.cs}`；`backend/framework/MudAdmin.Ai/{Chat/MafAiChatClient.cs, Chat/AiContextSummarizer.cs, Retrieval/LlmQueryCondenser.cs, Retrieval/LlmQueryExpander.cs, Recommendation/AiQuestionRecommender.cs}`；`backend/framework/MudAdmin.Infrastructure/Install/InstallSeedData.cs`；`backend/modules/MudAdmin.Modules.AiKnowledge/Application/AiKnowledgeRetriever.cs`；`frontend/admin/src/views/ai/prompt/**`；`frontend/admin/src/api/ai/prompt/*`；`frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/ai/prompt.json` |
| 上游依据 | 《需求说明 05 · AI》FR-4.2 / FR-4.4 / FR-4.6 / FR-5.7 / FR-8.1 / FR-8.6；《需求说明 06 · AI 知识库》FR-3.x；PRD-11（知识库检索重排与配置治理）；PRD-AI模型模板类型化改造 v1.0 |
| 文档定位 | 把「提示词资产」升级为「提示词中心」：**平台隐式指令可治理 + 引用关系可见可拦截 + 起步模板可用**，并明确 RAG / 文档处理类提示词该不该进、进在哪一层 |
| 不在本文 | 提示词 A/B 实验与自动评测；三端对话交互改造；知识库检索管线改造；模型资产改造；APP 端提示词管理 |

**变更记录**

| 版本 | 日期 | 变更内容 | 作者 |
|---|---|---|---|
| v1.0 | 2026-12-07 | 首版：基于仓库快照逐文件复核（提示词资产、发布快照、运行时指令优先级、种子语义、知识引用读模型先例），沉淀 3 项 P0、2 项 P1、2 项 P2，附「RAG / 文档处理提示词取舍」决策记录与零迁移的数据方案 | 产品/架构 |
| v1.1 | 2026-12-07 | **系统默认提示词禁止删除**：评审发现「允许删除槽位/内置助手提示词」与种子生命周期冲突（逻辑删除墓碑占用固定 ID 与唯一键 → 重启补种必然冲突、同名 key 永久无法重建，见 §0.3-7），修订 §5.1.5/§5.1.6/§5.2.3/§7(I-9)/§8/§9/§12/§13 | 产品/架构 |

> **行号说明**：文中 `file:line` 为评审时源码快照，实施以符号（类型/方法/常量名）为准。

---

## 0. 先读：结论、边界与决策记录

### 0.1 一句话结论

当前提示词功能**只兑现了「智能体引用一段正文」这一件事**（且做得不错：快照冻结 + 版本冲突校验），但**没有兑现「提示词是一等治理资产」**：改坏了不能回退、谁在引用看不见、改版会静默打断他人发布、平台自己会调模型的 4 处指令藏在代码里不可调、库里只有 1 条种子导致 RAG 场景全凭手写。

本次按**三层模型**补齐（§4.2）：L1 智能体引用（已完整，补治理）、L2 平台槽位（新增）、L3 起步模板（新增、不落库）。**不动发布快照与运行时优先级**，因此对已发布智能体零行为变化。

### 0.2 对「是否补 RAG 智能体提示词 / 文档处理提示词」的直接回答

| 类别 | 结论 | 落点 | 依据 |
|---|---|---|---|
| RAG 回答策略提示词 | **要，但作为模板 + 智能体引用，不做平台槽位** | L3 模板 `rag.answer` + L1 引用 | `AiAgentPromptSnapshot` 已冻结正文，回答策略本就是智能体提示词的职责；再造一个 RAG 专用槽位会与智能体提示词形成双权威 |
| RAG 检索链路提示词（查询改写 / 扩展 / 上下文摘要） | **要，作为平台槽位资产化** | L2 槽位 | 这 3 处是独立 LLM 调用的指令，写死在 `LlmQueryCondenser` / `LlmQueryExpander` / `AiContextSummarizer`，是检索质量的可调旋钮 |
| 追问推荐提示词 | **要，并入 L2 槽位** | L2 槽位 `chat.followup` | 现状已有智能体级自由文本覆盖（`AiAgentQuestionRecommend.Prompt`），但平台默认值硬编码；槽位化后形成「智能体 → 槽位 → 内置」三级降级 |
| 文档处理提示词（摘要 / 字段抽取 / 分类） | **暂不做资产化与种子**，仅留模板（标注暂缓） | — | `Modules.DocumentLibrary` 无 AI 消费点；对话侧的文档能力是**数据通道**（`AiDocumentToolService` 只做检索 / 读取 / 解析，不消费任何指令文本），因此没有可资产化的槽位；「对文档做摘要/抽取」本质是智能体提示词职责 → 走 L3 模板，不 seed（详见 §0.3-2） |
| 内置「知识问答助手」智能体种子 | **不做** | — | 种子无法绑定知识库（库 ID 是用户数据），一个「开了召回却无库」的内置智能体会误导使用者；改为「创建智能体时推荐 `rag.answer` 模板」 |

### 0.3 明确不做（决策记录，后续评审勿重开）

1. **不资产化 RAG 上下文模板与无命中引导**：`<knowledge_context>` + `[引用N]` + 预算裁剪是「协议结构」（`AiKnowledgeRetriever.cs:244-288`），`NoHitGuidance` 是「协议语」（`MafAiChatClient.cs:76,1014-1026`）。协议类文本资产化只会带来配置漂移与预算错算，收益为零。可配置的应是**风格**（改写策略、摘要长度、追问风格），不是**协议**。
2. **文档处理提示词不进资产库**（详见 §0.2）：对话侧文档工具是数据通道，没有指令文本可资产化；「摘要 / 抽取」属智能体提示词职责。触发条件：出现**平台内建的文档 AI 作业**（批量摘要、结构化抽取、自动分类任一上线）后，再以「模板 + 智能体引用」形态引入，仍不 seed 无消费者的资产。
3. **不建提示词引用关系表**：知识引用关系表 `ai_agent_knowledge_ref` 是**唯一真相**，因为配置 JSON 不写知识 ID；而提示词引用本来就内嵌在 `ConfigJson.Prompt` 里，再建表就是第二真相。引用统计走**派生读模型**（解析 JSON），见 §7 I-5。
4. **不做提示词双人复核 / 审批流**：当前规模（个位数资产）不需要，治理成本大于收益。
5. **不做提示词 A/B 与自动评测**：缺评测集与可观测基线，先补引用与可调性，再谈优化。
6. **不把平台槽位做成「需发布生效」**：槽位没有草稿/版本概念，若强加发布语义等于把智能体版本机制复制一遍；改为「保存即生效 + 60s 缓存 + 部署级熔断」。
7. **系统默认提示词（槽位 + `system.assistant`）不提供删除**（v1.1 修订，取代 v1.0「删除槽位资产回退内置」的验收口径）：运行时回退链（资产缺失 → 内置常量）保留作为兜底，但删除作为用户操作被移除——① 删除是逻辑删除，墓碑行占用固定种子 ID 与唯一键，重启补种（只补缺，按 `GetByKeyAsync` 判缺）必然插入冲突，种子同步每次启动报错且提示词回不来；② `ExistsByKeyAsync` 含墓碑，删除后同名 key 永久无法重建；③ 纠偏手段（编辑正文 / 恢复内置正文 / 熔断 / 版本回滚）已齐备，删除是唯一不可逆且无收益的操作。判定按稳定键派生（`AiSystemPrompts`，槽位注册表 + 内置助手常量），不加列（零迁移）。

### 0.4 现状核查（逐条可复现）

| # | 事实 | 证据（符号） |
|---|---|---|
| F1 | 提示词资产含稳定键 / 名称 / 正文 / 备注 4 段，上限 100/100/100000/500；`PromptKey` 创建后不可改 | `SysAiPrompt` + `SysAiPrompt.UpdateDetails` |
| F2 | 版本号由 CAS 递增，仅用于并发与「引用版本比对」，**不保存历史正文** | `ConcurrencyEntity.Version`；`SysAiPromptRepository.UpdateAsync` |
| F3 | 种子只有 1 条 `system.assistant`，且 bundle 结构是单提示词 | `InstallSeedData.cs:599-630`；`AiAssetSeedBundle(Prompt, Agent, Version)` |
| F4 | 种子语义「只补缺不覆盖」：已有同 key 资产即跳过；有草稿或已发布版本即跳过 | `AiAssetSeedService.SyncAsync` |
| F5 | 智能体配置只存 `(PromptKey, Version?)`，发布时冻结 `(key, version, content)` | `AiAgentPromptReference` / `AiAgentPromptSnapshot` / `AiAgentConfigCodec.Freeze` |
| F6 | 发布体检会拦「提示词不存在」与「版本已更新」两类问题 | `AiAgentPublishValidator.ResolvePromptAsync`（`prompt_missing` / `prompt_version_conflict`） |
| F7 | 运行时指令优先级：**快照正文 → 模型 `system_prompt` → 全局 `Ai:SystemPrompt`**，故资产改版对已发布零影响 | `MafAiChatClient.cs:513-516` |
| F8 | 删除提示词**不校验任何引用**，仅逐行 CAS | `SysAiPromptCommands.cs:57-79` |
| F9 | 平台自己调模型的 4 处指令为代码常量 | `LlmQueryCondenser.Instruction`、`LlmQueryExpander.Instruction`、`AiContextSummarizer.Instruction`、`AiQuestionRecommender.BuildInstructions` |
| F10 | 追问推荐已有智能体级自由文本覆盖（≤2000 字截断），但不是资产引用 | `AiAgentQuestionRecommend.Prompt`；`AiAgentConfigCodec.cs:279` |
| F11 | 提示词 VO 只有 6 个业务字段 + 时间戳；列表仅支持 `promptKey/name/keyword` | `SysAiPromptVo`；`GetSysAiPromptPageQueryHandler` |
| F12 | 知识资产已有「引用汇总」读模型可作参照（draft / published / archived 计数） | `AiAgentKnowledgeStore.GetReferenceSummariesAsync` |
| F13 | 智能体页已支持深链直达草稿/版本，可复用为「去处理引用」的落点 | `agent/index.vue:100-118`（`?agentId=` / `?versionId=`） |
| F14 | 管理端提示词页已具备卡片/表格双模式、关键词检索、批量删除（本次改造交付，作为本 PRD 基线） | `views/ai/prompt/index.vue`、`ai-prompt-card.vue` |
| F15 | 操作审计与权限码已就绪，新增端点无需新权限码 | `AiPromptController`（`OperLog` + `RequirePermission`） |
| F16 | 文档侧已有对话工具（检索 / 读取 / 解析），但属数据通道，无任何指令文本 | `AiDocumentToolService`、`AiDocumentToolOptions` |

---

## 1. 背景与复核方法

### 1.1 触发输入

以产品经理 + 系统架构师双视角复核「提示词功能是否需要补 RAG 智能体提示词、文档处理提示词等常用提示词」，并回答「提示词页双模式之后，提示词能力还缺什么」。

### 1.2 复核方法

沿**一条提示词的完整生命周期**取证：定义（Domain 约束）→ 落库（映射 / 种子）→ 被引用（智能体草稿 JSON）→ 冻结（发布快照）→ 运行消费（指令优先级 / 检索上下文）→ 治理（列表 / 编辑 / 删除 / 体检）。对每一跳找「谁写、谁读、谁校验」，缺哪一跳即登记为问题。

### 1.3 分级口径

沿用 PRD-07/PRD-11：**P0** 功能缺口（已声明或明显错位的能力缺失）；**P1** 治理欠账（不阻断主流程但造成误伤/误导）；**P2** 可观察改进。

---

## 2. 问题清单与分级

| 编号 | 等级 | 问题 | 影响（可复现） |
|---|---|---|---|
| **FIX-01** | P0 | 平台隐式指令不可治理：改写/扩展/摘要/追问 4 处指令写死在代码（F9），调优需改代码发版 | 检索质量与追问风格无法按租户/场景调；运营侧完全没有入口 |
| **FIX-02** | P0 | 引用关系不可见 + 删除不校验 + 改版无影响提示（F8 / F11） | ① 列表无法回答「这条还在用吗」；② 删掉被草稿引用的提示词，该智能体**下次发布才报错**；③ 改正文使版本 +1，锁定旧版本的草稿全部 `prompt_version_conflict`，用户不知为何、也不知去改谁 |
| **FIX-03** | P0 | 无起步模板与分类：库里只有 1 条 `system.assistant`（F3），RAG / 结构化抽取等场景全靠手写 | 新人无法产出可用提示词；「要不要加 RAG 提示词」的诉求本质是「缺模板」，不是「缺空行」 |
| **FIX-04** | P1 | 无版本历史：正文只有当前值（F2），改坏只能凭记忆重写 | 提示词是最易被随手改坏的资产，回滚能力缺失直接抬高试错成本 |
| **FIX-05** | P1 | 长正文不可读、无变量契约：列表截断（≤100k 正文）、无详情页；模板里的占位符无校验，写错静默失效 | 管理员只能盲改；槽位化后未知变量会造成「指令空洞」 |
| **FIX-06** | P2 | 槽位与提示词生效反馈缺失：改了不知道效果，无试跑/对比 | 调优靠猜 |
| **FIX-07** | P2 | 列表无法按「引用中 / 槽位 / 未引用」筛选排序（F11） | 资产数量上来后找不到目标 |

---

## 3. 目标与非目标

### 3.1 目标（可衡量）

| 目标 | 可衡量口径 |
|---|---|
| 平台指令可治理 | 4 个槽位资产化；删除/缺失时**回退内置常量**，对话链路零行为变化（黄金报文不变） |
| 引用可见 | 任一提示词可列出「草稿引用方（含锁定版本）/ 已发布快照引用方」；列表列展示引用数 |
| 误删不再发生 | 存在草稿引用时删除被**后端拦截**（错误码 + 引用清单摘要），前端文案同步 |
| 改版影响可预判 | 保存前提示「N 个草稿锁定旧版本，保存后其发布将报版本冲突」，并可深链跳转处理 |
| 起步可用 | 「从模板新建」≤ 2 步产出可用正文；模板覆盖 RAG 问答、结构化抽取等 4 类场景 |
| 零迁移 | 提示词表**不加列**；新增表仅 1 张（版本历史，M2）；旧数据无需脚本修正 |
| 可熔断 | 部署级开关一键回退全部槽位到内置常量（避免坏提示词扩散） |

### 3.2 非目标

- 不改发布快照结构、不改运行时指令优先级（F7 保持不变）。
- 不新增提示词「发布」流程；槽位保存即生效。
- 不做提示词与知识库/文档的直接绑定（引用仍只发生在智能体侧）。
- 不做跨智能体的提示词批量下发。
- 不改三端对话 UI；不开放提示词管理到业务端/移动端（FR-8.2/8.7 沿用）。

---

## 4. 总体方案

### 4.1 现有架构能力盘点（复用什么，一目了然）

| 能力 | 现有实现 | 本次如何复用 |
|---|---|---|
| 资产 CRUD + 乐观锁 | `SysAiPrompt` + `SysAiPromptRepository`（CAS） | 直接复用，不新增并发路径 |
| 稳定键 + 命名约束 | `KeyPattern ^[a-z][a-z0-9._-]*$` | **当作分类维度**：首段即域（`system` / `rag` / `chat` / `document`），零迁移实现分组 |
| 智能体引用 + 版本校验 | `AiAgentPromptReference` / `AiAgentPublishValidator` | 只补「读取引用」的读模型与文案，不改校验逻辑 |
| 发布快照冻结 | `AiAgentPromptSnapshot` | 保持唯一运行时真相，槽位不参与快照 |
| 引用汇总读模型先例 | `AiAgentKnowledgeStore.GetReferenceSummariesAsync` | 提示词版同构（但解析 JSON，不建关系表，见 I-5） |
| 种子补缺不覆盖 | `AiAssetSeedService.SyncAsync` | 4 个槽位种子沿用同一语义（用户改过就不覆盖） |
| 可选依赖降级 | `AiAgentPublishValidator(IAiKnowledgeCatalog? = null)` | 槽位提供器作可选依赖，缺失即回退内置常量 |
| 深链处理引用 | `agent/index.vue` 支持 `?agentId=` | 引用提示直接跳转该智能体草稿 |
| 权限码与审计 | `AiPromptController`（`OperLog` + `RequirePermission`） | 新端点复用 `ai:prompt:query/edit/remove`，**不新增权限码**（FR-8.6 不膨胀） |

### 4.2 三层模型（本文的骨架）

| 层 | 内容 | 权威位置 | 生效方式 | 本次动作 |
|---|---|---|---|---|
| **L1 智能体提示词** | 智能体绑定的回答策略正文 | 草稿 `AiAgentPromptReference` → 发布冻结 `AiAgentPromptSnapshot` | 发布后生效（FR-4.4） | 补引用可见性与删除/改版治理（FIX-02） |
| **L2 平台槽位** | 平台内部 LLM 调用的指令（改写/扩展/摘要/追问） | 提示词资产（按 `promptKey` 约定） | **保存即生效**（≤60s 缓存） | 槽位化 + 注册表 + 回退 + 熔断（FIX-01） |
| **L3 起步模板** | 场景示例正文 | 前端静态常量（不入库） | 仅「新建时填充」 | 模板集 + 从模板新建（FIX-03） |

**降级链（唯一，写在文档里防止漂移）**

| 消费场景 | 取值顺序 |
|---|---|
| 对话主链路指令 | 快照正文 → 模型 `system_prompt` → `Ai:SystemPrompt`（**不变**） |
| 平台槽位 | 资产正文 →（正文为空 / 资产缺失 / 解析异常 / 熔断 `Ai:PromptSlots:Enabled=false`）内置常量 |
| 追问推荐 | 智能体 `Basic.QuestionRecommend.Prompt` → 槽位 `chat.followup` → 内置常量 |

### 4.3 设计原则

1. **单一权威**：每条链路只读一层，不跨层合并配置。
2. **协议不可配、风格可配**：`<knowledge_context>`、无命中引导等协议文本留在代码（§0.3-1）。
3. **治理不击穿运行时**：槽位解析失败/超时/数据脏 → 回退内置常量并记 Warning，绝不抛到对话。
4. **模板不入库**：模板是「示例」，不是「资产」；入库会产生无消费者僵尸行。
5. **零迁移优先**：能用 key 前缀表达的分类不新增列；引用走派生读模型不建表。

### 4.4 交付里程碑

| 里程碑 | 内容 | 依赖 | 建议节奏 |
|---|---|---|---|
| **M1** | FIX-01 槽位资产化 + FIX-02 引用治理 + FIX-03 模板起步 | 无（互不阻塞，可分 3 个 PR） | 先行，一次版本内交付 |
| **M2** | FIX-04 版本历史与回滚 + FIX-05 详情预览与变量校验 | M1 的槽位变量契约 | M1 上线后 |
| **M3** | FIX-06 试跑 / FIX-07 引用筛选 | M2 的详情页 | 视使用数据再排 |

---

## 5. 详细方案

### 5.1 FIX-01（P0）平台槽位资产化

#### 5.1.1 槽位注册表（唯一清单，前后端共用）

新增 `backend/framework/MudAdmin.Api.Contracts/Ai/AiPromptSlotContracts.cs`：

```csharp
public sealed record AiPromptSlotDefinition(
    string Key,            // 提示词标识，即 sys_ai_prompt.prompt_key
    string DisplayName,    // 中文名（管理端展示）
    string Description,    // 作用说明（编辑弹窗 tooltip）
    IReadOnlyList<string> Variables,   // 允许的 {{变量}} 白名单
    string BuiltInContent);            // 内置正文（回退值 & 「恢复默认」来源）

public static class AiPromptSlots
{
    public static IReadOnlyList<AiPromptSlotDefinition> All { get; } = [ /* 4 项 */ ];
    public static AiPromptSlotDefinition? Find(string promptKey);
}
```

| 槽位 key | 展示名 | 变量 | 现有常量出处 |
|---|---|---|---|
| `rag.query.condense` | 检索查询改写 | —（历史与问题以消息注入） | `LlmQueryCondenser.Instruction` |
| `rag.query.expand` | 检索查询扩展 | — | `LlmQueryExpander.Instruction`（`:30`） |
| `chat.context.summary` | 上下文摘要 | `{{suggestChars}}`（默认 600） | `AiContextSummarizer.Instruction` |
| `chat.followup` | 追问推荐 | `{{maxQuestions}}`、`{{maxChars}}` | `AiQuestionRecommender.BuildInstructions` |

#### 5.1.2 解析端口与实现

```csharp
// Application 层端口（不允许直接依赖仓储实现细节）
public interface IAiPromptSlotProvider
{
    Task<string?> ResolveAsync(string slotKey, CancellationToken ct = default);
}
```

实现 `MudAdmin.Ai/Governance/AiPromptSlotProvider`（Ai 层已依赖 Application，且能复用 `ISysAiPromptRepository`）：

- 读资产 → 正文非空则返回；**缺失/空白/异常/超时一律返回 null**（由调用方回退）。
- 进程内缓存 60s（`IMemoryCache`，key = `ai:slot:{slotKey}`），不做过期回调；文档明确「≤60s 生效」。
- 部署级熔断：`Ai:PromptSlots:Enabled=false` → 恒返回 null（全量回退内置常量）。

#### 5.1.3 消费点改造（4 处，改动都很小）

| 文件 | 改法 |
|---|---|
| `LlmQueryCondenser` | 构造注入 `IAiPromptSlotProvider? slotProvider = null`；`var instruction = await Resolve(Slots.QueryCondense) ?? Instruction;` |
| `LlmQueryExpander` | 同上（`Slots.QueryExpand`） |
| `AiContextSummarizer` | 同上（`Slots.ContextSummary`），并把模板 `{{suggestChars}}` 渲染为 600；`MaxSummaryChars=1200` 仍是硬截断上限（语义不变：建议值 vs 硬上限） |
| `AiQuestionRecommender` | 降级链改为：`request.Prompt` → 槽位 `chat.followup` → 内置常量；`{{maxQuestions}}`/`{{maxChars}}` 由代码注入 |

全部为**可选构造参数**，既有单测与 DI 组合零改动即走内置常量（黄金报文不变）。

#### 5.1.4 变量契约与渲染

新增 `Application/Ai/PromptTemplate.cs`（纯静态，无依赖）：

- `ParseVariables(string content)` → `IReadOnlySet<string>`
- `Render(string content, IReadOnlyDictionary<string,string> values)` → 已知变量替换；**未知变量原样保留**（可观察，不静默吞）
- 保存校验（仅当 key 命中槽位）：正文变量集 ⊄ 槽位变量集 → `ServiceException("槽位提示词只允许使用变量：…")`。普通提示词不做此校验（用户自定义文本可能含 `{{}}` 字面量）。

#### 5.1.5 槽位种子（4 条）

`InstallSeedData.AiAssetInstallSeeds` 扩为集合：`AiAssetSeedBundle(AiPromptSeed Prompt, …)` → `IReadOnlyList<AiPromptSeed> Prompts`，`AiAssetSeedService` 循环「只补缺」。

| 资产 ID | promptKey | 名称 |
|---|---|---|
| `1761400000000020101` | `rag.query.condense` | 检索查询改写 |
| `1761400000000020102` | `rag.query.expand` | 检索查询扩展 |
| `1761400000000020103` | `chat.context.summary` | 上下文摘要 |
| `1761400000000020104` | `chat.followup` | 追问推荐 |

正文 = 现常量原文（照抄，避免上线即行为漂移）；备注统一「平台槽位：保存即生效；系统默认提示词不支持删除，可编辑正文或恢复内置内容」。

#### 5.1.6 管理端呈现

- 列表/卡片对 `promptKey ∈ 槽位清单` 的资产加 `平台槽位` 标签（蓝色），并显示槽位中文名。
- 编辑弹窗对槽位资产显示 amber `Alert`：「保存后立即影响所有使用该槽位的对话（≤60 秒生效），无需发布；系统默认提示词不支持删除。」+ 「恢复内置正文」按钮（取 `slots` 端点的 `builtInContent`）。
- 变量 chips：弹窗底部列出可用变量，点击插入光标处。

### 5.2 FIX-02（P0）引用可见性与影响提示

#### 5.2.1 引用读模型（派生，不建表）

端口（Application）：

```csharp
public sealed record AiPromptReferenceSummary(
    int Draft,            // 草稿引用数
    int DraftPinnedStale, // 草稿锁定旧版本（改版后必然发布失败）
    int Published);       // 已发布/归档快照引用数（已冻结，删除无影响）

public sealed record AiPromptReferenceItem(
    long AgentId, string AgentKey, string AgentName,
    string Scope,          // Draft / Published / Archived
    int? PinnedVersion);

public interface IAiPromptReferenceReader
{
    Task<IReadOnlyDictionary<string, AiPromptReferenceSummary>> GetSummariesAsync(
        IReadOnlyCollection<string> promptKeys, CancellationToken ct = default);
    Task<IReadOnlyList<AiPromptReferenceItem>> GetReferencesAsync(
        string promptKey, CancellationToken ct = default);
}
```

实现（Persistence.FreeSql，`AiAgentConfigCodec` 已是 Application 公共能力）：

1. 一次 `Select<SysAiAgentVersion, SysAiAgent>`（过滤 `DelFlag`，只取 `Id/AgentId/Status/ConfigJson` + 智能体 `AgentKey/Name`）。
2. 已发布/归档：`AiAgentConfigCodec.GetFrozenPrompt(json)` → `PromptKey`（已有，异常返回 null 不抛）。
3. 草稿：新增 `AiAgentConfigCodec.TryGetPromptReference(json, out key, out pinnedVersion)`（复用私有 `DeserializeDraft` 的容错思路，公开一个不抛的重载）。
4. 汇总：`Draft` / `Published`；`DraftPinnedStale` = 草稿 `PinnedVersion != null && != 当前 Version`。
5. **不做缓存**：单次解析行数 = 智能体数 × ~2，实测门槛定为「列表接口 P95 > 20ms 时再引入 60s 缓存」（附录 B-5）。

#### 5.2.2 契约与 UI 增量

| 端点 | 变更 |
|---|---|
| `GET /ai/prompt/list` | `SysAiPromptVo` 增 `ReferenceDraft` / `ReferenceDraftStale` / `ReferencePublished` / `Slots`（`string[]`）+ `IsSystemPrompt`（v1.1），同一请求内批量汇总，无 N+1 |
| `GET /ai/prompt/{id}` | 增 `References: AiPromptReferenceItem[]` |
| `GET /ai/prompt/slots` | **新增**：槽位清单（key / displayName / variables / description / builtInContent） |
| `DELETE /ai/prompt/{ids}` | 新增拦截（见 5.2.3） |

前端（`views/ai/prompt`）：

- 表格新增「引用」列：`已引用 N`（tooltip：草稿 X / 已发布 Y），未引用显示 `-`；卡片信息表补一行。
- 详情/编辑入口带引用计数徽标；点击展开引用列表，每行一个深链 `ai/agent?agentId={id}`（F13 已支持）。
- **编辑保存前**：若 `DraftPinnedStale > 0`，先 `window.modal.confirm`：列出「草稿锁定 vX 的智能体」并说明「保存后版本将变为 vY，这些草稿发布会被拦截」；提供「先处理引用（跳转）」与「仍然保存」两个出口。
- **删除**：后端已拦截时前端直传错误消息；未拦截但 `ReferencePublished > 0` 时 Popconfirm 追加一句「已发布快照不受影响；回滚历史版本时需重建该提示词」。

#### 5.2.3 删除拦截（后端，事务内）

`DeleteSysAiPromptCommandHandler` 注入 `IAiPromptReferenceReader`，删除前依次做两道整批校验（先校验后删，避免删一半失败）：

1. **系统默认提示词拦截（v1.1 新增，优先）**：`promptKey ∈ AiSystemPrompts`（槽位注册表 + `AiBuiltInAgent.SystemAssistantPromptKey`）→ `ServiceException`，消息为「系统默认提示词『…』不支持删除；如需调整，请编辑正文或使用『恢复内置正文』」。理由见 §0.3-7（墓碑与种子补种冲突、同名 key 永久占用）。批量含系统默认提示词时整批拒绝。
2. **草稿引用拦截**：遇到 `Draft > 0` 立即 `ServiceException`，消息含前 5 个智能体名 + 总数。

前端列表/卡片对 `SysAiPromptVo.IsSystemPrompt == true` 的资产**隐藏删除入口**（表格与卡片双模式一致），不给禁用态按钮；批量删除命中时由后端消息兜底。

#### 5.2.4 发布体检文案可读化（顺带修）

`prompt_version_conflict` 消息从「提示词版本已更新，请刷新后重试」改为「提示词『{name}』已更新到 v{current}，草稿锁定 v{pinned}，请刷新或改选『最新版本』」。仅后端中文常量，无前端词条。

### 5.3 FIX-03（P0）模板起步与分类

#### 5.3.1 分类 = promptKey 首段（零迁移）

| 首段 | 分类 | 默认图标（沿用已交付的 `promptIcon` 映射） |
|---|---|---|
| `system` | 系统 | `lucide:settings-2` |
| `rag` | 检索增强 | `lucide:book-open-text` |
| `chat` | 对话体验 | `lucide:notebook-pen` |
| `document` | 文档处理 | `lucide:file-text` |
| 其他 | 自定义 | `lucide:notebook-pen` |

- 后端不加字段；前端按首段分组展示徽标与筛选（筛选在资产 < 10 条时自动隐藏，避免空筛选）。
- 新增提示词时 `promptKey` 输入框提供首段下拉建议（受控词表从 `slots` 端点 + 静态词表合并）。

#### 5.3.2 模板集（前端静态，不入库）

`frontend/admin/src/views/ai/prompt/prompt-templates.ts`：

| 模板 | 目标 key 建议 | 场景 | 要点 |
|---|---|---|---|
| RAG 知识问答 | `rag.answer` | 绑定知识库的智能体 | 引用优先、只答所问、证据不足明说「资料未覆盖」、禁止编造、按 `[引用N]` 标注 |
| 结构化信息抽取 | `extract.structured` | 工单/合同字段抽取 | 给定字段表 + 只输出 JSON + 缺失填 null + 不臆测 |
| 文档摘要 | `document.summary` | 暂缓（见 §0.2） | 仅作示例，标注「文档中心 AI 能力上线后启用」 |
| 客服话术 | `chat.service` | 对外服务 | 语气、边界、转人工条件 |

- 「从模板新建」：模板选择 → 预填 name / promptKey 建议值 / content → 走现有新增弹窗（不新增端点）。
- 模板**不 seed 到库**，避免无消费者行（§4.3-4）。

### 5.4 FIX-04（P1）版本历史与回滚

| 项 | 设计 |
|---|---|
| 新表 | `sys_ai_prompt_version`：`id`、`prompt_id`、`version`、`name`、`content`、`remark`、`create_by`、`create_time`；唯一索引 `(prompt_id, version)`，普通索引 `(prompt_id, version DESC)` |
| 写点 | `UpdateSysAiPromptCommandHandler` 成功后**同事务**插入新版本行（版本号 = 更新后的 `entity.Version`）；`AddSysAiPromptCommandHandler` 插 v1 |
| 回填 | 启动幂等：若某提示词无任何历史行，插入其当前正文为「当前版本」行（后续编辑才有可比历史） |
| 读 | `GET /ai/prompt/{id}/versions`（`ai:prompt:query`）→ 版本列表（版本号 / 字数 / 操作人 / 时间），点选两版左右对比 |
| 回滚 | `POST /ai/prompt/{id}/rollback`（`ai:prompt:edit`）body `{ version }` → 取历史正文执行一次 `UpdateDetails`（版本继续 +1，**不删历史**，禁止物理回退） |
| 边界 | 回滚不触碰已发布快照（I-1）；并发用现有 CAS，冲突报 `ConcurrencyConflictException` |
| 容量 | 正文上限 100k 字，单版约 ≤300KB；保留全量并监控，超 50 版/条的资产在 M3 评估归档策略 |

### 5.5 FIX-05（P1）详情预览与变量校验

- 新增只读抽屉 `prompt-detail-drawer.vue`：Tabs「正文 / 版本历史 / 引用」，正文 `<pre>` 等宽渲染（`whitespace-pre-wrap`，保留原始换行）+ 字数统计 + 复制按钮；长正文内滚动，不撑破页面。
- 槽位资产在正文 Tab 顶部显示变量 chips 与「未知变量」红标（前端正则 `\{\{([a-zA-Z0-9_]+)\}\}` 与 `slots.variables` 对比，仅提示；硬校验在后端）。
- 列表/卡片正文预览保持截断（4 行），完整阅读只走抽屉（避免卡片高度失控）。

### 5.6 FIX-06 / FIX-07（P2，本期只记录）

- 试跑：选模型 + 填样例输入 → 返回模型输出，用于调槽位提示词。**前置**：内部调用不计配额（同 `AiContextSummarizer` 语义）+ 权限 `ai:prompt:edit`；成本与滥用风险待评估。
- 引用筛选/排序：列表增加 `hasReference`、`slot`、`domain` 三个可选筛选，作用于读模型结果（内存过滤即可，不新增查询条件到 SQL）。

---

## 6. 数据模型与契约变更汇总

| 类别 | 变更 | 兼容性 |
|---|---|---|
| 表 | 新增 `sys_ai_prompt_version`（M2） | 新表，`UseAutoSyncStructure` 自动同步；无旧数据依赖 |
| 表 | `sys_ai_prompt` **不加列** | 零迁移 |
| 契约 | `SysAiPromptVo` +5 属性（引用三项 + `Slots` + `IsSystemPrompt`）；`SysAiPromptQueryBo` 不变 | 向后兼容（新增属性） |
| 端点 | 新增 `GET /ai/prompt/slots`；M2 新增 `GET /ai/prompt/{id}/versions`、`POST /ai/prompt/{id}/rollback` | 新增端点，OpenAPI baseline 刷新即可通过（契约门禁允许新增） |
| 权限码 | 全部复用 `ai:prompt:query/edit/remove` | 不新增（FR-8.6） |
| 种子 | 4 条槽位提示词 + `AiAssetSeedBundle.Prompts` 集合化 | 只补缺不覆盖（F4 语义不变） |
| 配置 | 新增 `Ai:PromptSlots:Enabled`（默认 `true`，熔断开关）；按既有嵌套风格落为 `AiOptions.PromptSlots`（`AiPromptSlotOptions`），与 `Ai:Rag` / `Ai:Recommendation` 同构 | 唯一新增配置键 |

---

## 7. 不变量（实施与评审共同遵守）

| 编号 | 不变量 | 违反后果 |
|---|---|---|
| **I-1** | 已发布智能体运行时只读快照；提示词改版/删除/回滚对已发布零影响 | 线上回答风格漂移，且无法用版本追溯 |
| **I-2** | 槽位解析失败必须回退内置常量，不得抛出 | 治理面故障击穿全部对话 |
| **I-3** | 槽位仅覆盖「风格类」指令；协议文本（上下文模板、无命中引导）留代码 | 配置漂移 + 预算错算 |
| **I-4** | 模板只在前端，不入库、不被引用 | 产生无消费者僵尸资产 |
| **I-5** | 提示词引用的唯一真相是 `ConfigJson.Prompt`；引用读模型是派生视图，不得成为删除以外的决策依据 | 双真相漂移 |
| **I-6** | 分类 = `promptKey` 首段；首段来自受控词表 | 分类体系失控，无法分组 |
| **I-7** | 删除拦截只针对**草稿**引用；已发布/归档快照不构成拦截理由 | 提示词事实上不可删 |
| **I-8** | 槽位保存即生效（≤60s），无发布语义 | 出现「改了不生效」的黑盒投诉 |
| **I-9** | 系统默认提示词（槽位 + `system.assistant`）不可删除，判定按稳定键派生不加列；运行时回退链仅作资产缺失的兜底，不作为用户操作暴露 | 种子墓碑与补种冲突、同名 key 永久占用（见 §0.3-7） |

---

## 8. 测试方案

### 8.1 后端

| 编号 | 用例 | 断言 |
|---|---|---|
| T1 | `AiPromptSlotProviderTests` | 命中返回正文；缺失返回 null；仓储抛异常返回 null（不冒泡）；`Enabled=false` 恒 null |
| T2 | `LlmQueryCondenserTests` / `LlmQueryExpanderTests` | 注入槽位后使用资产正文；无槽位时断言与现常量完全一致（防漂移） |
| T3 | `AiContextSummarizerTests` | `{{suggestChars}}` 渲染为 600；空模板回退 |
| T4 | `AiQuestionRecommenderTests` | 三级降级顺序（智能体 → 槽位 → 内置）各一条 |
| T5 | `PromptTemplateTests` | 变量解析、渲染、未知变量原样保留、变量集比较 |
| T6 | `AiPromptReferenceReaderTests` | draft/published/stale 计数正确；畸形 JSON 跳过不抛；无引用返回空字典 |
| T7 | `DeleteSysAiPromptCommandHandlerTests` | 有草稿引用 → ServiceException 且消息含智能体名；仅已发布 → 允许；批量先校验后删；**系统默认提示词（槽位 / `system.assistant`）删除被拦截且批量整批不删** |
| T8 | `AiAgentPublishValidatorTests` | 冲突文案含 current/pinned 版本号 |
| T9 | `AiAssetSeedServiceTests` | 4 条槽位种子幂等；用户改过正文不被覆盖 |
| T10 | `MudAdmin.ContractTests` | baseline 刷新；**黄金报文零变化**（关键回归，证明指令默认值未漂移） |
| T11 | `MudAdmin.ArchTests` | Application 不依赖 Persistence（引用读模型走端口） |

### 8.2 前端

| 编号 | 用例 |
|---|---|
| F1 | `ai-prompt-card.test.ts`：槽位标签、引用计数、未引用显示 `-`；**`isSystemPrompt` 卡片无删除入口、普通卡片保留** |
| F2 | `prompt-modal.test.ts`：槽位 Alert 出现条件、变量 chips、恢复内置正文、stale 引用二次确认文案 |
| F3 | 引用深链：点击引用项路由到 `ai/agent?agentId=` |
| F4 | `pnpm check:i18n`：无硬编码中文（新增文案全部走词条） |

### 8.3 手工回归

| # | 场景 | 期望 |
|---|---|---|
| R1 | 部署默认（无槽位资产）启动对话 | 行为与改造前完全一致 |
| R2 | 把 `rag.query.condense` 改成明显不同表述 → 多轮追问 | ≤60s 后改写结果变化；`trace.condensed` 正常 |
| R3 | 删除槽位资产（直调接口或批量勾选） | 被拦截并提示「不支持删除」；运行时回退链仅在资产真正缺失（如异常数据）时兜底生效 |
| R4 | 删除被草稿引用的提示词 | 被拦截，提示列出的智能体可从深链进入 |
| R5 | 改提示词正文（版本 +1）后发布引用它的草稿 | 拦截消息给出 current/pinned，改选最新后可发布 |
| R6 | 已发布智能体，其提示词被删除/改版 | 回答风格不变（快照生效） |
| R7 | 熔断 `Ai:PromptSlots:Enabled=false` | 全部槽位回退；访谈无异常日志 |

---

## 9. i18n 文案增补清单

`packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/ai/prompt.json`：

| key | zh-CN | en-US |
|---|---|---|
| `slotTag` | 平台槽位 | Platform slot |
| `slotNotice` | 保存后立即影响所有使用该槽位的对话（约 60 秒内生效），无需发布；系统默认提示词不支持删除，可编辑正文或恢复内置内容。 | Changes take effect for all conversations within ~60s, no publishing needed; built-in prompts cannot be deleted — edit the content or restore the built-in text instead. |
| `slotVariables` | 可用变量 | Available variables |
| `restoreBuiltIn` | 恢复内置正文 | Restore built-in content |
| `restoreBuiltInConfirm` | 用内置正文覆盖当前内容？保存后立即生效。 | Overwrite with the built-in content? Applies immediately after save. |
| `referenceColumn` | 引用 | References |
| `referenceDraft` | 草稿引用 | Draft refs |
| `referencePublished` | 已发布引用 | Published refs |
| `referenceNone` | 未引用 | Unused |
| `referenceStaleTip` | {count} 个草稿锁定旧版本，保存后其发布将被拦截 | {count} drafts pin an older version and will fail to publish |
| `saveWithImpactTitle` | 保存将影响引用方 | Saving affects referencing agents |
| `saveWithImpactContent` | 当前有 {count} 个草稿锁定旧版本（如 {names}）。保存后版本变为 v{version}，这些草稿发布时会报版本冲突。 | … |
| `goFixReference` | 去处理 | Fix now |
| `deleteBlockedByDraft` | 该提示词被 {count} 个智能体草稿引用，请先解除引用 | Referenced by {count} agent drafts |
| `templatePickTitle` | 从模板新建 | New from template |
| `templateDocPending` | 文档中心 AI 能力上线后启用 | Available after document AI ships |
| `detailTitle` | 提示词详情 | Prompt details |
| `tabContent` | 正文 | Content |
| `tabVersions` | 版本历史 | Versions |
| `tabReferences` | 引用 | References |
| `rollbackAction` | 回滚到此版本 | Roll back |
| `rollbackConfirm` | 用 v{version} 的正文覆盖当前内容？版本号将继续递增。 | … |
| `unknownVariable` | 未知变量：{names} | Unknown variables: {names} |
| `charCount` | {count} 字 | {count} chars |

---

## 10. 种子、配置与数据影响

| 项 | 影响 |
|---|---|
| 种子 | 新增 4 条提示词（ID 段 `1761400000000020101~0104`，紧跟现有 `…20100`）；`AiAssetSeedBundle` 由单 `Prompt` 改为 `Prompts` 集合，`AiAssetSeedService` 循环补缺；**不新增**智能体种子 |
| 配置 | 新增 `Ai:PromptSlots:Enabled`（默认 `true`）；不新增缓存 TTL 配置（常量 60s） |
| 数据 | 不迁移、不回填（除 M2 版本历史的一次性幂等回填）；旧提示词 `Reference*` 字段按实时计算 |
| 兼容 | 未配槽位资产的部署：4 槽位全部回退内置常量，等同现状 |
| 熔断 | `Ai:PromptSlots:Enabled=false` 一键回退；无需重启 Api（`IOptionsMonitor` 热读） |

---

## 11. 门禁与验证命令

```powershell
# 后端（backend/ 下）
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests      # baseline 允许新增；黄金报文必须零差异
dotnet test tests/MudAdmin.Modules.AiKnowledge.Tests   # 检索链路回归
# 离线集成（沿用 AGENTS.md filter，覆盖 DiSmokeTests / JsonPipelineTests 等）

# 前端（frontend/ 下）
pnpm typecheck
pnpm check            # boundaries / dup / api-drift / secrets / i18n
pnpm --dir admin test:unit
pnpm --dir admin check-offline-icons   # 若新增图标名
pnpm build:admin
```

---

## 12. 风险、取舍与回滚

| 风险 | 影响 | 缓解 | 回滚 |
|---|---|---|---|
| 管理员把槽位正文改成低质内容 | 全局对话质量下降 | 保存二次确认 + 「恢复内置正文」一键还原 + 变量校验 | `Ai:PromptSlots:Enabled=false`（≤1 分钟生效） |
| 引用读模型解析成本 | 列表接口变慢 | 仅一次查询 + 阈值监控（P95 > 20ms 再上缓存） | 关掉 `Reference*` 计算（保留原列表行为，字段置 null） |
| 旧版本 JSON 反序列化失败 | 引用统计漏计 | 容错跳过 + 计数记 Warning，绝不抛 | 同上 |
| 删除拦截误伤（用户只想清理） | 操作受阻 | 错误消息给清单 + 深链直接处理；批量「先校验后删」 | 可配置为警告（附录 B-3） |
| 用户想清理系统默认提示词 | 操作受阻 | 消息给出替代路径（编辑正文 / 恢复内置正文 / 熔断）；运行时回退链兜底资产缺失 | 无需回滚（I-9 为终态决策） |
| 版本历史体积 | 表膨胀 | 正文上限已知（100k）、监控超 50 版的资产 | 停写历史（表保留，功能降级为只读） |
| 造双权威（槽位 vs 智能体提示词） | 用户困惑 | 文档 + UI 明确「槽位是平台内部指令，不进入智能体选择列表」 | 槽位清单与智能体提示词选择器物理分离，不易误用 |

---

## 13. 验收清单

- [ ] 4 个槽位资产化，默认部署（无资产）对话行为与改造前一致（黄金报文零差异）
- [ ] 槽位正文修改后 ≤60s 生效；`Enabled=false` 全量回退；系统默认提示词删除入口隐藏且后端拦截（卡片/表格一致）
- [ ] 提示词列表/卡片展示「引用数」与「平台槽位」标签，无 N+1
- [ ] 存在草稿引用时删除被后端拦截，消息含可跳转的智能体清单
- [ ] 保存槽位提示词有二次确认与「恢复内置正文」
- [ ] 保存/回滚后锁定旧版本的草稿能收到明确冲突提示（文案含 current/pinned）
- [ ] 「从模板新建」可用，4 个模板可选，文档处理模板标注暂缓
- [ ] M2：版本历史可查、可对比、可回滚（版本号继续递增，不物理回退）
- [ ] 只读详情抽屉可完整阅读长正文，未知变量有红标
- [ ] ArchTests / ContractTests / UnitTests / 前端 lint+单测全绿；无新增权限码

---

## 附录 A · 文件级改造清单

| # | 文件 | 动作 | 里程碑 |
|---|---|---|---|
| 1 | `Api.Contracts/Ai/AiPromptSlotContracts.cs` | 新增：槽位定义 + 静态清单 + 内置正文 | M1 |
| 2 | `Application/Ai/PromptTemplate.cs` | 新增：变量解析 / 渲染 / 校验 | M1 |
| 3 | `Application/Ai/Ports/IAiPromptSlotProvider.cs` | 新增端口 | M1 |
| 4 | `Ai/Governance/AiPromptSlotProvider.cs` | 新增实现：读资产 + 60s 缓存 + 熔断 | M1 |
| 5 | `Ai/Retrieval/LlmQueryCondenser.cs`、`LlmQueryExpander.cs`、`Chat/AiContextSummarizer.cs`、`Recommendation/AiQuestionRecommender.cs` | 各加可选依赖与回退（4 处小改） | M1 |
| 6 | `Application/Ai/Ports/IAiPromptReferenceReader.cs` | 新增端口 + 两个 record | M1 |
| 7 | `Persistence.FreeSql/ReadModels/System/AiPromptReferenceReader.cs` | 新增：解析 ConfigJson 汇总引用 | M1 |
| 8 | `Application/System/AiAgentConfigCodec.cs` | 新增 `TryGetPromptReference`（不抛重载） | M1 |
| 9 | `Application/System/SysAiPromptCommands.cs` | 删除拦截；槽位变量校验；M2 历史写入 | M1/M2 |
| 10 | `Application/System/AiAgentPublishValidator.cs` | 冲突文案带版本号 | M1 |
| 11 | `Api.Contracts/Dtos/System/AiAssetDtos.cs` | `SysAiPromptVo` 增字段 | M1 |
| 12 | `Persistence.FreeSql/ReadModels/System/AiAssetQueryHandlers.cs` | 列表/详情回填引用与槽位 | M1 |
| 13 | `hosts/MudAdmin.Api/Controllers/Ai/AiPromptController.cs` | `slots`、`versions`、`rollback` 端点 | M1/M2 |
| 14 | `Infrastructure/Install/InstallSeedData.cs` | bundle 集合化 + 4 条种子 | M1 |
| 15 | `Persistence.FreeSql/Persistence/Repositories/AiAssetSeedService.cs` | 循环补缺 | M1 |
| 16 | `Domain/System/SysAiPromptVersion.cs` + 映射 + 仓储 | 版本历史（M2） | M2 |
| 17 | `frontend/admin/src/api/ai/prompt/{index.ts, model.d.ts}` | 新端点与新字段 | M1/M2 |
| 18 | `views/ai/prompt/{index.vue, ai-prompt-card.vue, prompt-modal.vue, data.tsx}` | 引用列/标签/影响确认/变量 chips | M1 |
| 19 | `views/ai/prompt/prompt-templates.ts` | 新增静态模板集 | M1 |
| 20 | `views/ai/prompt/prompt-detail-drawer.vue` | 新增只读抽屉（正文/历史/引用） | M2 |
| 21 | `packages/foundation/.../pages/ai/prompt.json`（zh/en） | 词条增补 | M1/M2 |
| 22 | `docs/需求说明-05-AI.md` | 修订 FR-4.x：新增「提示词中心」条款（槽位/引用/模板） | M1 |

## 附录 B · 待评审决策点

| # | 决策点 | 建议 | 影响面 |
|---|---|---|---|
| B-1 | 槽位保存是否需二次发布 | 否，保存即生效 + 确认弹窗 + 熔断 | 体验 vs 安全；本文取「可熔断」换「免发布」 |
| B-2 | 摘要建议字数（600）与硬截断（1200）是否统一 | 保持双常量，模板只暴露「建议值」 | 改则影响上下文预算与 token 成本 |
| B-3 | 删除拦截 vs 仅警告 | 先拦截（P0），Observability 允许后续降级为警告 | 误伤概率取决于引用治理使用率 |
| B-4 | 版本历史保留策略 | 全量保留，M3 再评估归档 | 存储成本 |
| B-5 | 引用读模型缓存门槛 | P95 > 20ms 再上 60s 缓存 | 列表性能 |
| B-6 | 槽位清单是否对业务端暴露 | 否，保持管理端域 | FR-8.7 |

## 附录 C · 合规声明

- 提示词正文属**配置数据**，不经过敏感词掩码（掩码会破坏指令语义）；运行时掩码继续只作用于用户输入与模型输出（FR-7.6 不变）。
- 槽位与提示词变更全部经 `AiPromptController` 的 `OperLog` 审计，可追溯到操作人与时间。
- 引用读模型只读取智能体配置 JSON，不跨权限泄露：仅在 `ai:prompt:query` 下返回智能体标识与名称，不返回其配置正文。
- 不引入新的外部依赖；不新增权限码，避免权限面膨胀（FR-8.6）。
