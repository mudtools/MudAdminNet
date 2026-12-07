# PRD · AI 对话智能体可用性修复与模型选择重构

| 项 | 内容 |
|---|---|
| 文档版本 | **v1.0（待评审）** |
| 编制角色 | 产品经理 + 系统架构师（联合视角） |
| 编制日期 | 2026-12-07 |
| 适用代码 | 后端 `framework/MudAdmin.Api.Contracts/Ai/{AiDtos.cs,AiAgentContracts.cs}`；`framework/MudAdmin.Ai/Chat/MafAiChatClient.cs`；`framework/MudAdmin.Ai/Runtime/AiRuntimeInfoProvider.cs`；`hosts/MudAdmin.Api/Controllers/Ai/AiChatController.cs`；前端 `frontend/packages/core/src/ai/chat-error.ts`；`frontend/packages/ai/src/views/{ai-dialog.vue,components/chat-header.vue,components/chat-header.test.ts}` |
| 上游依据 | `docs/需求说明-05-AI.md`（FR-2.5 上下文重置、FR-5.4 模型选择、FR-5.6 降级、FR-5.8 个人默认）；根 `AGENTS.md` 与 `backend/AGENTS.md`（CQRS、[LoggerMessage] 日志门禁、契约门禁、AI 适配器边界） |
| 文档定位 | 「AI 对话」页模型/智能体双选择器冲突的产品定性与重构方案；`model_unavailable` 误导性错误的根因修复；智能体缺失时对话链路的兜底编排 |
| 不在本文 | AI 模型配置页与智能体治理页的表单交互重构；知识库库内问答链路；配额与用量口径；三端中 APP/业务端的适配细节（仅声明契约影响面） |

**变更记录**

| 版本 | 日期 | 变更内容 | 作者 |
|---|---|---|---|
| v1.0 | 2026-12-07 | 首版：3 项缺陷修复（含 1 项架构矛盾）+ 6 项重构项 + 决策点定案 | 产品/架构 |

> **行号说明**：文中 `file:line` 为编制时源码快照，实施以符号（函数/常量/字段名）为准。

---

## 0. 先读：结论与承接关系

本轮审查由一次真实故障引入：AI 对话页发送消息报「当前模型不可用，请稍后重试或切换其他模型」，且后端日志无任何记录。排查结论（见 §1 证据）：

1. **文案误导是错误码复用错位**：智能体缺失/未发布复用了 `model_unavailable` 错误码，前端按固定文案渲染成"模型不可用"，把用户与运维都引向错误方向；
2. **零日志是设计现状而非故障**：流式对话对"已知业务异常"刻意不打日志，导致此类配置问题线上完全不可观测；
3. **深层是一个架构矛盾**：`/ai/config` 的设计声明"已发布智能体是可选增强，不能反过来阻塞对话"（`AiRuntimeInfoProvider.cs:16-19`），但执行链路对智能体解析是强依赖（`MafAiChatClient.cs:740-754` 查不到即抛错）——智能体缺失时对话**必然失败**，与声明相反；
4. **产品层缺陷**：对话页模型下拉静默覆盖智能体绑定的模型，"以哪个为准"是隐藏规则（现状：模型以对话页为准、提示词与参数以智能体为准），UI 完全没有表达。

**约束：项目未发布，无老数据兼容负担，全部按二期目标态一步到位重构，不保留过渡方案。**

| 结论 | 证据 |
|---|---|
| 错误码复用错位 | `MafAiChatClient.cs:750` 智能体缺失抛 `ModelUnavailable`；前端 `chat-error.ts:12` 渲染为模型文案 |
| 业务异常零日志 | `AiChatController.cs:120-135`：仅未知异常走 `LogStreamChatFailed`（Error）；已知业务异常直接下发 SSE error 帧，不落任何日志 |
| 架构矛盾 | `AiRuntimeInfoProvider.cs:16-19` 声明智能体可选 vs `MafAiChatClient.cs:740-754` 强依赖 |
| 模型覆盖是隐藏规则 | 后端优先级 `request.ModelKey > 智能体快照 ModelKey`（`MafAiChatClient.cs:511-512`）；前端选中链 `本地 > 用户偏好 > 系统默认 > 首项`（`ai-dialog.vue:259-266`），无任何来源标注 |
| 契约已具备重构条件 | `/ai/config` 的 `AiAgentOption` 已下发智能体绑定 `ModelKey`（`AiRuntimeInfoProvider.cs:92-100`），前端标注"智能体默认"**零后端契约变更** |

与既有文档的关系：

| 本文项 | 依据 | 处置定位 |
|---|---|---|
| 模型请求级选择、切换重置会话 | FR-5.4、FR-2.5 | 保留语义，UI 显性化 |
| 个人默认模型 | FR-5.8 | 保留"仅初始选中项"定位，不参与覆盖链 |
| 降级链 | FR-5.6 | 不改动；降级已有 `已降级到 X` 标签（`chat-header.vue:99-102`） |
| FR-5.4 条文修订 | 本文 DES 项 | 评审通过后同步改 `需求说明-05-AI.md` |

---

## 1. 复核证据（代码事实盘点）

| # | 事实 | 证据 | 复核 |
|---|---|---|---|
| E1 | 前端按错误码映射固定文案，`model_unavailable` → 「当前模型不可用，请稍后重试或切换其他模型」，已知 code 完全丢弃后端 message | `frontend/packages/core/src/ai/chat-error.ts:9-31` | 成立 |
| E2 | 后端仅两处抛 `model_unavailable`：AI 总开关关闭（`MafAiChatClient.cs:478`）、智能体缺失或未发布（`:750`） | `MafAiChatClient.cs:472-480,740-754` | 成立 |
| E3 | 智能体命中需同时满足：`status=0` + `visible_domains` 含当前域 + 存在 `Published` 版本快照；任一不满足返回 null 即抛错 | `AiAgentRuntimeReader.cs:69-97`（域过滤 `:83-86`，版本状态 `:92-94`） | 成立 |
| E4 | 流式对话 catch 块：`known = ServiceException or DomainException` 时只发 SSE error 帧；仅未知异常记 Error 日志 | `AiChatController.cs:107-136`；日志定义 `:209-213` | 成立 |
| E5 | Serilog 文件 sink 为相对路径 `logs/api-.log`，按进程工作目录解析；error sink 只收 Error/Fatal 且惰性创建 | `hosts/MudAdmin.Api/Program.cs:75-87` | 成立（本次排查"看不到日志"的另一因素，但不改代码，运维文档口径见 §6） |
| E6 | `/ai/config` 已返回每个已发布智能体绑定的 `ModelKey`、`isBuiltIn`、`versionNo`，以及 `defaultAgentId`、`defaultModelKey`、`userDefaultModelKey` | `AiRuntimeInfoProvider.cs:79-105`；契约 `AiDtos.cs:190-229` | 成立（前端标注所需数据已齐备） |
| E7 | 后端模型解析优先级：`request.ModelKey` 非空直接使用，否则用智能体快照 `Config.ModelKey` | `MafAiChatClient.cs:511-512` | 成立 |
| E8 | 提示词优先级：智能体快照 > 模型级 SystemPrompt > 全局 `Ai:SystemPrompt`；采样参数由快照覆盖模型默认 | `MafAiChatClient.cs:513-517,757-765` | 成立（"模型换引擎、人格跟智能体"的混合语义） |
| E9 | 前端模型选中链不含"智能体绑定模型"这一级；`defaultModelKey` 在无智能体时才是"系统默认模型"，有智能体时被后端赋值为智能体绑定模型 | `ai-dialog.vue:259-266,301-309`；`AiRuntimeInfoProvider.cs:69` | 成立（用户偏好会盖过智能体绑定，用户无感知） |
| E10 | 智能体/模型/发布版本任一变化即重置上下文并下发"上下文已重置"提示 | FR-2.5；`MafConversation.ContextReset`（`MafAiChatClient.cs:444`） | 成立 |
| E11 | 头部已有部分状态表达：`仅检索本库`、`已降级到 X`、`当前模型不调用工具` 标签 | `chat-header.vue:98-126` | 成立（重构在既有分层上扩展，不推翻 PRD-08 §6.1 信息分层） |
| E12 | `AiChatRequest` 含 `SessionId/AgentId/ModelKey/KnowledgeBaseId`，智能体与知识库互斥 | `AiDtos.cs:121-133` | 成立 |
| E13 | 发布快照 `AiAgentSnapshot` 开启 `JsonUnmappedMemberHandling.Disallow`，新增字段需同步 Draft/Snapshot/发布链路 | `AiAgentContracts.cs:65-107` | 成立（DES-04 改动面评估依据） |
| E14 | 种子已内置 `system-assistant` 智能体 + 发布版本（受众 `admin,biz,app`），正常安装后存在 | `InstallSeedData.cs:604-630` | 成立（兜底编排仅在种子缺失/被删/未发布时触发） |
| E15 | 契约门禁允许新增、禁止变更；错误码常量非 OpenAPI schema 枚举，新增 code 预期不触发 schema diff，黄金报文需复核 | `backend/AGENTS.md` 契约门禁节 | 成立 |

---

## 2. 问题清单与分级

| 编号 | 等级 | 问题 | 用户影响 |
|---|---|---|---|
| **BUG-01** | P0 | 智能体缺失/未发布复用 `model_unavailable` 错误码，前端文案误导为模型问题 | 用户按"切换模型"自救必然无效；运维被引向模型配置排查 |
| **BUG-02** | P0 | 无已发布智能体时对话必失败，与"智能体是可选增强"的架构声明矛盾 | 开箱/种子缺失/智能体被下线三种场景下对话功能整体不可用 |
| **BUG-03** | P1 | 已知业务异常（模型不可用/智能体缺失/作用域冲突/配额等）零日志 | 线上此类问题完全不可诊断（本次故障实测） |
| **DES-01** | P0 | 模型覆盖不显性：下拉无来源标注，覆盖智能体绑定无提示、无还原入口 | "以哪个为准"靠猜；管理员调好的模型被静默换掉 |
| **DES-02** | P1 | 头部信息架构以模型为主、智能体为辅 | 与"先选谁回答、再选什么引擎"心智相反 |
| **DES-03** | P1 | 能力护栏滞后：智能体依赖工具而所选模型不支持时，仅发送后报错 | 选择阶段无预警（`chat-header.vue:123-126` 仅有一条静态标签） |
| **DES-04** | P1 | 治理型智能体无法锁定模型 | 审批/客服类智能体的模型口径可被任意用户改写 |
| **DES-05** | P2 | 配置职责无解释框架：模型配置页/智能体编辑页/对话页三层职责未在产品文案与需求文档中固化 | 管理员"在哪儿配才生效"困惑 |

---

## 2.1 评审结论

### 2.1.1 产品经理视角

| 评审项 | 结论 | 说明 |
|---|---|---|
| 文案误导（BUG-01） | **成立，独立错误码修复** | 智能体与模型是两个治理对象，错误必须分流；不采用"前端解析 message 兜底"——固定文案 + 准确 code 才是可测试的契约 |
| 对话页模型选择去留 | **保留，定位为会话级临时覆盖** | 真实价值存在（同一助手临时换更强/更便宜引擎）；删除会让个人偏好（FR-5.8）无处安放；问题在表达不在功能 |
| 兜底编排 vs 引导态（BUG-02） | **定案：兜底编排** | 引导态（`enabled=false`）会把"智能体未发布"与"AI 未启用"两种治理问题混为一谈，且违背既有架构声明；兜底编排让对话永远可用，智能体是增强而非门槛 |
| 模型锁定（DES-04） | **成立，默认放开** | 治理型智能体（审批/客服口径）需要锁；通用助手锁模型是过度治理；开关默认 `true`，内置系统助手不锁定 |
| 标注来源三级（智能体默认/我的默认/系统默认） | **成立，收敛为两级展示** | "系统默认"仅在没有智能体作用域时出现；有智能体时只展示"智能体默认 / 我的默认"，避免三级标签认知过载 |
| 切换确认弹窗 | **成立，仅覆盖时弹** | 选中智能体默认模型时不弹（无覆盖语义）；覆盖时弹一次，说明覆盖关系与上下文重置，提供"本次不再提示"记忆（localStorage，按用户维度） |

### 2.1.2 系统架构师视角

| 评审项 | 结论 | 说明 |
|---|---|---|
| 兜底编排实现位置 | **`ResolvePublishedAgentAsync` 内合成快照，不改编排主链** | 未显式指定 `agentId` 且查无已发布智能体时，合成 `AiPublishedAgent`（ModelKey=注册表默认模型、Prompt 空 → 自然回落模型级/全局 SystemPrompt、知识/MCP 为空、参数走模型默认）；显式 `agentId` 查不到仍抛 `agent_unavailable`（深链语义，受众过滤不可绕过） |
| 长期记忆/配额/用量口径 | **不受影响** | 兜底会话 `AgentId=0` 语义等同现有"无智能体"路径；用量按实际服务模型记账（`MafAiChatClient.cs:1082` 注释口径不变） |
| 错误码新增 | **`agent_unavailable` + `model_locked` 两个** | `model_unavailable` 回归唯一语义（AI 未启用/模型解析失败）；新码进 `AiChatErrorCodes`（`AiDtos.cs:12`），前端 `CODE_MESSAGES` 同步 |
| 锁定开关落位 | **快照新增 `AiAgentGovernanceConfig(bool AllowModelOverride = true)`** | 独立配置组而非塞进 Basic：治理语义与交互配置分离；`AiAgentSnapshot`/`AiAgentDraftConfig` 各加一个成员，`Disallow` 序列化要求发布链路同步写入；项目未发布，无快照迁移负担 |
| 校验位置 | **`PrepareAsync` 单点** | 降级重投复用同一入口（`MafAiChatClient.cs:472`），锁定校验天然覆盖降级路径；不另起过滤器 |
| 日志补齐方式 | **已知异常记 Warning（LoggerMessage 源生成）** | 业务异常是配置问题，Warning 量级合适；Unknown 保持 Error；新增日志进 `AiChatController.Log` partial 类，遵循 LOGGEN 门禁 |
| 契约变更面 | **后端仅错误码 + 快照字段；`/ai/config` 零变更** | E6 已确认前端所需数据齐备；这是本方案改动面最小的关键前提 |
| 日志文件位置困惑 | **不改代码，文档口径澄清** | sink 相对路径按进程工作目录解析是既有设计（源端 logback 同款），在运维文档注明"日志在工作目录 `logs/`"即可 |

### 2.1.3 测试负责人视角

| 评审项 | 结论 | 说明 |
|---|---|---|
| 兜底编排用例 | **必须覆盖三态** | ① 无已发布智能体 → 兜底可用且 ModelKey=默认模型；② 显式 agentId 无效 → `agent_unavailable`；③ 显式 agentId 命中但受众不含当前域 → 同 ②（不可见与不存在同语义，沿用现有注释口径 `MafAiChatClient.cs:742-743`） |
| 锁定用例 | **正反 + 降级** | 锁定后 `request.ModelKey` 指定 → `model_locked`；未指定 → 正常；锁定智能体降级重投（fallback 模型 ≠ 快照模型）→ 应放行（降级是治理行为，非用户覆盖）——**此语义需评审确认，见决策点 D2** |
| 错误文案回归 | **前端固定文案表测试** | `chat-error.ts` 的 CODE_MESSAGES 逐码断言，防止再次出现"码改文案没改" |
| 头部交互回归 | **扩展 `chat-header.test.ts`** | 来源标注、覆盖标记、恢复默认事件、锁定禁用四组用例 |
| 门禁 | **五套后端测试 + contract-gate + 前端三件套** | 快照字段变更触发 OpenAPI diff 时按流程 `contract-gate.ps1 -UpdateBaseline` 审查后提交 |

---

## 3. 方案总览

```
目标态信息架构（对话页头部）：

  [智能体选择（主）]  [模型选择（辅，标注来源）]  [状态标签区]

  智能体默认模型：下拉置顶标注「智能体默认」
  用户偏好模型：  标注「我的默认」
  覆盖态：        「已切换模型」标记 + 一键恢复智能体默认
  锁定态：        模型下拉禁用，提示「该智能体已锁定模型」
  兜底态：        无已发布智能体时显示「系统助手 · 默认编排」，对话照常可用
```

职责分层（对管理员与用户的统一解释框架，写入需求文档）：

| 层 | 对象 | 决定什么 | 谁可改 |
|---|---|---|---|
| 平台层 | AI 模型配置页 | 有哪些引擎可用、系统默认、降级链 | 管理员 |
| 资产层 | 智能体编辑/发布 | 该智能体默认绑定哪个引擎 + 参数 + 是否允许用户换模型 | 管理员 |
| 会话层 | 对话页模型下拉 | 本会话临时用什么引擎（不回写资产） | 业务用户 |

---

## 4. 后端改动

### 4.1 BUG-01：错误码分流

1. `AiChatErrorCodes`（`AiDtos.cs:12`）新增：
   - `AgentUnavailable = "agent_unavailable"`（智能体不存在/未发布/受众不可见）；
   - `ModelLocked = "model_locked"`（智能体锁定模型，用户指定了其他模型）。
2. `MafAiChatClient.ResolvePublishedAgentAsync`（`:750`）：改抛 `AgentUnavailable`，文案改为「智能体不可用或尚未发布，请联系管理员检查发布状态与受众配置」。
3. `model_unavailable` 回归唯一语义：AI 总开关关闭（`:478`）。
4. 前端 `chat-error.ts` 同步：

```ts
agent_unavailable: '智能体暂不可用：请联系管理员发布智能体或检查受众配置',
model_locked: '该智能体已锁定模型，如需更换请联系管理员',
```

### 4.2 BUG-02：无智能体时兜底编排

`ResolvePublishedAgentAsync`（`MafAiChatClient.cs:740-754`）调整为：

```text
agentId 显式指定（>0）：
    查不到 → 抛 AgentUnavailable（深链/受众过滤语义不变）
agentId 未指定（系统助手路径）：
    查不到 → 合成兜底快照：
      AgentId = 0，AgentKey = "system-fallback"，Name = "系统助手"
      Config.ModelKey = null（PrepareAsync 现有逻辑自然回落注册表默认模型）
      Config.Prompt.Content = null（回落模型级 / 全局 Ai:SystemPrompt）
      Knowledge/MCP/Skills 为空，Parameters 走模型默认
```

配套：

- `/ai/config` 无需改动——`defaultAgentId` 本就可为 null（`AiRuntimeInfoProvider.cs:101`），前端按 null 渲染"系统助手 · 默认编排"；
- 兜底会话的长期记忆按"无智能体"既有隔离口径执行，不新增分支。

### 4.3 BUG-03：业务异常可观测

`AiChatController.ChatStream` catch 块（`:120-135`）：`known` 分支补一条 Warning 日志（code、sessionId、modelKey、agentId），未知异常保持 Error 不动。日志定义追加进既有 `Log` partial 类（`:209-213`），[LoggerMessage] 源生成，遵循 LOGGEN 门禁（占位符名与形参一致、Exception 紧随 ILogger、不指定 EventId）。

### 4.4 DES-04：模型锁定开关

1. `AiAgentContracts.cs` 新增配置组并挂入快照与草稿：

```csharp
/// <summary>智能体治理配置：会话层覆盖边界。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentGovernanceConfig(bool AllowModelOverride = true);
```

   `AiAgentSnapshot` / `AiAgentDraftConfig` 各追加 `AiAgentGovernanceConfig? Governance = null` 成员（null 视为允许，兼容种子与现有发布快照的反序列化）。
2. `PrepareAsync`（`MafAiChatClient.cs:472`）模型解析前校验：`request.ModelKey` 非空 且 ≠ 快照绑定模型 且 `AllowModelOverride == false` 且**非降级重投**（`model` 参数为 null 即用户路径）→ 抛 `ModelLocked`。降级重投放行（见 D2）。
3. 智能体编辑/发布表单与 `AiAgentOption` 下发 `allowModelOverride` 字段（契约加成员，前端治理页出开关）。

### 4.5 无改动项（明确边界）

- `/ai/config` 聚合逻辑、`AiModelRegistry`、降级链、配额、用量：均不动；
- 数据库：无新表无新列（Governance 随快照 JSON 存储，CodeFirst 不涉及）；
- `config.manifest.json`：无新配置键（AllowModelOverride 是快照字段不是配置键），门禁不受影响。

---

## 5. 前端改动（`@mud/ai` + `@mud/core`）

### 5.1 DES-01/02：头部信息架构与覆盖显性化（`chat-header.vue` + `ai-dialog.vue`）

1. **来源标注**（数据已齐备，E6/E9）：`modelOptions` 组装时比对 `selectedAgent.config.modelKey`：
   - 智能体绑定模型 → label 前缀「智能体默认 · 」并置顶；
   - `userDefaultModelKey` 命中 → 「我的默认 · 」；
   - 无智能体作用域时的 `defaultModelKey` → 「系统默认 · 」。
2. **覆盖态**：`selectedModelKey !== selectedAgent.config.modelKey` 时显示 Tag「已切换模型」（复用现有 Tag 分层，`chat-header.vue:99-102` 同款），旁置「恢复默认」文字按钮，emit `switchModel(智能体默认 modelKey)`；
3. **切换确认**：覆盖场景 emit 前弹 Modal.confirm：「将改用 X 模型（智能体默认为 Y），上下文将重置」+「本次会话不再提示」（localStorage 按用户键）；
4. **选中链修正**（`ai-dialog.vue:259-266`）：有智能体作用域时初始选中改为 `智能体绑定模型 > 用户偏好 > 系统默认`——用户偏好不再静默压过智能体绑定（E9 的语义修正，与"个人偏好只影响无智能体场景"的职责分层一致）；
5. **信息架构**：头部标题区显示当前智能体名（替代固定「AI 助手」），模型下拉宽度收窄移到智能体之后；库内问答锁定作用域的既有逻辑（`scopeName`）不动。

### 5.2 DES-03：能力护栏前置

- 智能体声明了工具/MCP（`config.tools.length > 0` 或 agent skills 非空）且候选模型 `supportsTools === false` → 该选项禁用 + tooltip「该模型不支持工具调用，无法承载此智能体的工具」；
- 现有 `supportsVision` 上传拦截保留，选择阶段仅做视觉标签展示（已有 `· 视觉` 后缀，`ai-dialog.vue:251`）；
- 现有静态标签「当前模型不调用工具」（`chat-header.vue:123-126`）升级为上述联动逻辑的兜底分支。

### 5.3 DES-04 前端：锁定态

- `AiAgentOption` 新增 `allowModelOverride` 后：锁定时模型 Select 禁用 + 提示「该智能体已锁定模型」；
- 锁定与库内问答锁定作用域互斥场景不叠加（库内问答本就不展示智能体下拉）。

### 5.4 BUG-01 前端：错误文案表

- `CODE_MESSAGES`（`chat-error.ts:9-19`）新增两码；`resolveChatError` 机制不变（已知 code 固定文案，后端文案已脱敏，message 不透传的策略维持现状，见 D3）。

### 5.5 前端测试

- `chat-header.test.ts`：来源标注 / 覆盖标记 / 恢复默认事件 / 锁定禁用 / 兜底态标题 五组用例；
- `chat-error` 文案表逐码断言（含旧码回归）。

---

## 6. 文档与运维口径同步

| 对象 | 改动 |
|---|---|
| `docs/需求说明-05-AI.md` FR-5.4 | 补充覆盖语义：「对话页模型选择覆盖智能体绑定模型，覆盖状态须在 UI 显性展示并可一键还原；智能体可通过发布快照锁定模型（`model_locked`）」 |
| `docs/需求说明-05-AI.md` 新增 FR-5.9 | 兜底编排：无已发布智能体时按默认模型 + 全局提示词提供系统助手，对话不因智能体缺失而不可用；显式指定的智能体不可用时报 `agent_unavailable` |
| FR-2.5 验收 | 补一句「恢复智能体默认模型同样触发上下文重置」 |
| 运维文档（部署/排障章节） | 注明：Serilog 文件日志位于**进程工作目录** `logs/api-*.log`，error 日志惰性创建；AI 对话类业务异常以 Warning 级别记录 |
| 契约基线 | 如 OpenAPI diff / 黄金报文因新字段变化，按 `./tools/contract-gate.ps1 -UpdateBaseline` 流程审查后提交（E15） |

---

## 7. 验收标准

| # | 场景 | 预期 |
|---|---|---|
| 1 | 无任何已发布智能体（种子缺失/全被下线） | 对话可用，走兜底编排；头部显示「系统助手 · 默认编排」；`/ai/config` 的 `defaultAgentId=null` |
| 2 | 深链指定不存在的 agentId 发送 | SSE error 帧 `code=agent_unavailable`，文案指向智能体而非模型；后端 Warning 日志含 agentId |
| 3 | 智能体受众不含当前端，直传 agentId | 同 2（不可见与不存在同语义） |
| 4 | 选择器进入有智能体的会话 | 下拉中智能体绑定模型置顶且标注「智能体默认」；初始选中为绑定模型（即使用户偏好是别的模型） |
| 5 | 用户切换到其他模型 | 弹确认（说明覆盖关系与上下文重置）；头部出现「已切换模型」标记与「恢复默认」入口；下一轮下发"上下文已重置" |
| 6 | 点击恢复默认 | 模型回到智能体绑定模型，标记消失；同样提示上下文重置 |
| 7 | 智能体锁定模型 + 用户指定其他模型（前端绕过） | 后端 `model_locked` 拒绝；前端下拉禁用并提示 |
| 8 | 锁定智能体主模型故障降级 | 降级重投**放行**（治理行为），用量按实际服务模型记账 |
| 9 | 智能体带工具 + 候选模型不支持工具 | 该模型选项禁用并给原因，发送前拦截 |
| 10 | AI 总开关关闭 | `model_unavailable` + 「AI 能力未启用」文案，与智能体问题不再混淆 |
| 11 | 上述任一业务异常发生 | `logs/api-*.log`（Warning）可检索到 code/sessionId/modelKey/agentId |

**门禁**：`./tools/gate.ps1` 全绿（Arch/Contract/Unit/Demo/Workflow + 离线集成）；前端 `pnpm lint` + `pnpm typecheck` + `pnpm test:unit` 全绿；`pnpm check:boundaries`（`@mud/ai` 为共享包，禁止读 `import.meta.env`）。

---

## 8. 实施顺序

| 步骤 | 内容 | 依赖 |
|---|---|---|
| S1 | 后端错误码分流 + Warning 日志（BUG-01/03） | 无 |
| S2 | 兜底编排 + 单测三态（BUG-02） | S1 的 AgentUnavailable |
| S3 | Governance 快照字段 + PrepareAsync 校验 + 治理页开关（DES-04） | S1 的 ModelLocked |
| S4 | 契约门禁复核 / 基线更新（E15） | S1–S3 |
| S5 | 前端文案表 + 头部重构 + 护栏 + 锁定态 + 测试（§5） | S1–S3 契约就绪 |
| S6 | 需求文档与运维口径同步（§6）+ 全量门禁 | S5 |

---

## 9. 决策点（评审需确认）

| 编号 | 议题 | 建议定案 |
|---|---|---|
| D1 | BUG-02 采用兜底编排还是引导态 | **兜底编排**（理由见 2.1.1；引导态作为备份方案仅改 `/ai/config` 的 enabled 口径 + 前端引导页） |
| D2 | 锁定智能体是否允许降级链换模型 | **允许**：降级是管理员配置的治理行为，不是用户覆盖；若评审认为"锁定=绝对锁定"，则 PrepareAsync 校验去掉非降级条件，用例 8 改为预期失败 |
| D3 | 前端是否透传后端 message | **维持现状**（已知 code 用固定文案）：后端文案已脱敏且受测试保护，前端透传会让文案回归不受控 |
| D4 | 会话内模型绑定语义 | **维持现状**（切模型即重置上下文，FR-2.5）：不做"同会话静默换引擎"，避免半句话换人 + 计费口径歧义 |
| D5 | `allowModelOverride` 治理页默认值 | **默认放开（true）**；内置系统助手不锁定；治理型智能体由管理员显式锁定 |
