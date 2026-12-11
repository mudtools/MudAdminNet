# AI 智能体配置弹窗验证分析与完善方案

| 项目     | 内容                                                                 |
| -------- | -------------------------------------------------------------------- |
| 文档版本 | v1.0                                                                 |
| 编制日期 | 2026-12-10                                                           |
| 文档定位 | 针对「未采用系统标准对话组件」「排版混乱、页面过长」两项反馈，对智能体草稿配置弹窗做功能梳理、缺陷与逻辑链路验证，并给出完善方案 |
| 审查对象 | `frontend/admin/src/views/ai/agent/agent-draft-modal.vue`（约 1900 行）及其上下游链路 |
| 关联基线 | `docs/需求说明-05-AI.md` FR-4/FR-9、`docs/PRD/PRD-23-AI智能体缺陷修复与能力完善方案-v1.0.md`、`backend/framework/MudAdmin.Api.Contracts/Ai/AiAgentConfigSchema.cs`、`backend/framework/MudAdmin.Application/System/AiAgentConfigCodec.cs`、`backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/AiAgentRuntimeReader.cs`、`frontend/packages/ai/src/views/**` |
| 目标读者 | 产品经理、前端、后端、测试                                            |

---

## 摘要

- **总体判定**：弹窗的**主业务链路是完整、可用的**（打开加载 → 草稿/发布快照回填 → Schema 驱动校验 → 双乐观锁保存 → 发布体检 → 版本历史/回滚/归档），未发现会导致数据错误或流程中断的硬伤；但存在 **1 处结构性逻辑断层**（配置场景没有对话验证能力，且草稿按设计不参与运行，导致「配置 → 验证」闭环断裂）与 **若干功能缺陷、校验缺口和信息架构问题**。
- **对用户两点反馈的结论**：
  1. 「没有采用标准对话组件」——属实，但根因不是"选错了组件"，而是**该页面根本没有对话能力**。系统已有 `@mud/ai/views` 的标准 `AiDialog`（支持 `embedded` 嵌入形态，管理端 `assistant/platform.ts` 已提供平台适配），但智能体配置页从未接入；且由于运行期只读取**已发布快照**（`AiAgentRuntimeReader` 仅取 `Published` 版本），**即使直接嵌入现有对话组件也无法对草稿试聊**——这是前后端联合的逻辑断层，需要补"草稿预览通道"才能真正闭环。
  2. 「排版混乱、拉得太长」——属实。弹窗容纳 **5 个 Tab、37 个输入字段 + 1 个静态展示行**，行宽 12/12 与 18/6 混排，无分组标题、无折叠、无进度锚点；部分字段归属错位（治理项放进"交互增强"、编排预算放进"技能"），与需求文档 FR-4.2 的八组划分不一致，不符合"配置一个助手"的用户心智。
- **高优先级问题**：F1 草稿无法试聊（逻辑断层）；F2「运行模式」静态文案与实际能力自相矛盾（会误导用户放弃 hierarchical）；F3 引用深度 `maxReferenceDepth` 未暴露（PRD-23 明确要求）；F5 数值类字段缺表单级校验；F6 删除入口缺失。
- **完善方案**：分三批——P0 文案/校验修正（前端独立）、P1 表单信息架构重构（前端）、P2 草稿试聊能力（前后端联合，需产品决策）。详见第七章。

---

## 一、审查方法

1. **全量代码走读**：`agent-draft-modal.vue` script/template 逐段阅读；对照 `agent/index.vue`（列表页）、`agent-version-modal.vue`（版本历史）、`agent-search.vue`、`ai-agent-card.vue`、`data.tsx`。
2. **前后端字段对账**：以前端 `FormData` / `buildConfig()` / `applyConfig()` 为基准，逐一比对后端 DTO（`AiAgentContracts.cs`）、JSON Schema（`AiAgentConfigSchema.cs`）与归一逻辑（`AiAgentConfigCodec.cs`）。
3. **运行链路验证**：确认对话运行期智能体的读取口径（`AiAgentRuntimeReader`），验证"草稿能否被对话使用"。
4. **横切面核查**：i18n 中英 key 一致性（脚本比对，212/212 对齐，modal 引用 145 个 key 无缺失）；权限码与端点映射（`AiAgentController.cs`）；API 层与视图层调用一致性。
5. **需求回溯**：将现状映射到《需求说明-05-AI.md》FR-4 与 PRD-23 验收条款。

---

## 二、功能梳理

### 2.1 页面在系统中的位置

「智能体」是 AI 治理面的资产编辑入口，生命周期为 **草稿 → 发布 → 归档**（FR-4.1）。配置弹窗承担一次"资产定义"的全部输入：

```mermaid
flowchart LR
  A["智能体列表页<br/>agent/index.vue"] -->|"新增/编辑配置"| B["配置弹窗<br/>agent-draft-modal.vue"]
  B -->|"保存草稿 POST/PUT /ai/agent/draft"| C[(sys_ai_agent<br/>sys_ai_agent_version)]
  A -->|"发布"| D["发布体检<br/>publish-check"]
  D -->|"PUT /ai/agent/{id}/publish"| C
  A -->|"版本历史"| E["agent-version-modal.vue<br/>对比/回滚/归档/丢弃草稿"]
  F["AI 对话页<br/>assistant/index.vue"] -->|"嵌入"| G["@mud/ai/views<br/>AiDialog（标准对话组件）"]
  G -->|"运行期只读已发布快照"| C
  H["知识库工作台<br/>verify-panel.vue"] -->|"embedded 嵌入"| G
```

**关键事实**：全前端仅有两处引用标准对话组件 `AiDialog`（`assistant/index.vue:31`、`ai-knowledge/workspace/verify-panel.vue:142`），智能体配置页不在其中。

### 2.2 字段地图（现状）

弹窗共 5 个 Tab、37 个输入字段 + 1 个静态展示行：

| Tab | 字段 | 类型/控件 | 默认值 | 主要联动 |
| --- | --- | --- | --- | --- |
| 基础信息 | agentKey | Input（编辑态禁用） | '' | 失焦唯一性校验（调 list 接口） |
| 基础信息 | name / description / icon | Input / TextArea / IconPicker | '' / '' / '' | — |
| 基础信息 | status / visibleDomains | Select / Select(multiple) | '0' / ['admin'] | 适用端至少一项 |
| 运行配置 | runtimeMode（静态行） | 纯文本 | — | 显示"single" |
| 运行配置 | modelKey / promptKey(+新建) / promptVersion | Select / Select+按钮 / InputNumber | '' / '' / null | 换提示词清空版本号 |
| 运行配置 | temperature / topP / maxOutputTokens / reasoningEffort / reasoningOutput | InputNumber×3 / Select×2 | null / null / null / '' / '' | Schema 区间约束 |
| 知识召回 | knowledgeIds | SelectorField（远程搜索） | [] | 仅启用库 |
| 知识召回 | recallEnabled / strictNoHit | Switch×2 | true / false | 关召回级联禁用下游 |
| 知识召回 | rerankModelKey / topK / threshold / noHitReply | Select / InputNumber×2 / TextArea | '' / 5 / 0.2 / '' | 随召回开关启停 |
| 技能与编排 | mode | Select | 'single' | hierarchical 时可挂子智能体 |
| 技能与编排 | subAgentIds / toolNames / mcpServerIds / skillPackageIds | Select(multiple)×4 | [] | Schema 上限；失效引用占位 |
| 技能与编排 | maxMessages / maxContextChars | InputNumber×2 | 20 / 24000 | Schema 区间 |
| 交互增强 | openScript / backgroundImg(+预览) | TextArea / Input+缩略图 | '' / '' | URL 格式校验 |
| 交互增强 | questionRecommendEnabled / questionRecommendPrompt | Switch / TextArea | true / '' | 开关级联禁用 |
| 交互增强 | openQuestions / commands | Select(tags)×2 | [] | 项数/长度 Schema 校验 |
| 交互增强 | chatMode / memoryEnabled / allowModelOverride | Select / Switch / Switch | 'default' / true / true | ask 模式服务端硬过滤写工具 |

### 2.3 关键链路（现状）

```mermaid
sequenceDiagram
  participant U as 配置者
  participant M as 配置弹窗
  participant S as 服务端
  U->>M: 打开（agentId?）
  M->>S: 并行加载模型/提示词/工具/MCP/技能包/子智能体/Schema
  alt 有草稿版本
    M->>S: 拉取草稿快照 + 关系表引用
  else 有已发布版本（无草稿）
    M->>S: 拉取发布快照，清空提示词锁定版本号
  end
  M-->>U: 回填表单 + 记录 pristine 快照
  U->>M: 编辑并保存
  M->>M: validate()（失败自动切 Tab 并定位首错）
  M->>S: POST/PUT /ai/agent/draft（资产 CAS + 草稿 CAS）
  S-->>M: agentVersionId
  M->>M: markPristine + 关闭 + （新建时）发布引导
  U->>S: 发布体检 → 发布
  Note over U,S: 对话验证只能去「AI 对话」页，且仅已发布版本可用
```

**链路完整性结论**：以上主链无断点；断点在"保存之后如何低成本验证效果"（见 F1）。

---

## 三、验证结论总览

| 编号 | 类别 | 严重度 | 一句话结论 |
| --- | --- | --- | --- |
| F1 | 逻辑断层 | **高** | 配置场景没有对话验证能力；草稿不参与运行，"配置→验证"闭环断裂 |
| F2 | 功能缺陷（文案自相矛盾） | **高** | 「运行配置」静态文案称"仅支持 single"，与 hierarchical 能力直接冲突 |
| F3 | 功能缺失 | 中 | `maxReferenceDepth`（1–8）未在前端暴露，无法配置引用深度 |
| F4 | 校验缺口 | 中 | hierarchical 时子智能体必填未在前端校验，空配可被后端拒绝 |
| F5 | 校验缺口 | 中 | 10 个数值/版本字段无表单级 rules，越界值可提交、由后端报错 |
| F6 | 功能缺失 | 中 | 智能体删除入口缺失（API 已具备，无任何视图调用） |
| F7 | 权限耦合 | 低 | agentKey 唯一性校验依赖 `ai:agent:query`，最小权限新增用户会被误阻断 |
| L1 | 链路脆弱点 | 低 | 关系 ID 以字符串数组提交，依赖 JSON 管线 `AllowReadingFromString` 兜底 |
| L2 | 体验缺陷 | 中 | 失效引用（不可用占位）可继续选中提交，要到发布体检才暴露 |
| L3 | 体验缺陷 | 中 | `ask` 模式硬过滤写类工具无任何前端提示，行为与配置预期不符 |
| L4 | 体验缺陷 | 低 | 选项加载上限 200/500 硬编码，超量静默截断 |
| L5 | 体验缺陷 | 低 | 并发冲突（CAS 失败）仅全局弹错，无重试/刷新引导 |
| P1 | 信息架构 | **高** | 5 Tab / 37 字段平铺，分组与 FR-4.2 不一致，重心后置、行长不齐 |
| P2 | 交互细节 | 中 | 背景图占 18 列、追问开关挤 6 列等行宽随意；无分组标题与折叠 |

---

## 四、对用户提出问题的验证分析

### 4.1 问题一：没有采用系统中标准的对话模型组件

**现象核实**：`agent-draft-modal.vue` 全文无任何 `@mud/ai/views` / `chat-*` 组件引用。系统的标准对话组件位于 `frontend/packages/ai/src/views/`（`ai-dialog.vue` + `chat-message-list/message-item/composer/header/status-bar` 等），支持 `embedded` 嵌入式形态（外层控制高度、可锁作用域、可关侧栏），已有两个成功嵌入样板：

- `admin/src/views/ai/assistant/index.vue:31` —— 整页形态；
- `admin/src/views/ai-knowledge/workspace/verify-panel.vue:142` —— 面板内嵌形态（`embedded` + `knowledge-base-id` + `show-session-sidebar=false`）。

**判定**：这不是"组件选错"，而是**能力缺环**。智能体配置者（需求说明 05 §4 角色表：「建智能体、调提示词、挂知识库与工具、发布前体检——发布前知道会不会坏」）在配置期没有任何验证手段，只能：保存草稿 → 发布 → 去「AI 对话」页面对话 → 不满意再改 → 再发布。而**采样参数、推理档位、chatMode、记忆开关、追问推荐、提示词**恰恰是"只有跑起来才知道好坏"的参数。

**更深一层的逻辑断层（本次验证的关键发现）**：即使现在把 `AiDialog` 嵌进配置页，也**无法对草稿试聊**——

- 运行期智能体读取器只加载**已发布**版本：`AiAgentRuntimeReader.LoadActivePublishedAsync` 仅查询 `v.Status == SysAiAgentVersion.Published`（`AiAgentRuntimeReader.cs:106-110`）；
- `/ai/config` 下发的可选智能体、以及 `/ai/chat/stream` 的智能体解析均走该口径；草稿版本永远不进运行时。

因此"配置页内嵌对话"要真正成立，必须二选一：

| 方案 | 做法 | 代价 |
| --- | --- | --- |
| A（推荐） | 后端新增**草稿预览通道**：流式端点接受 `agentVersionId`（草稿）构造一次性预览会话（独立 sessionId、不落轮次库、不计配额、强制 admin 域、平台debugSampling），前端在配置页以抽屉/分栏嵌入 `AiDialog` 并传入该能力 | 后端新增端点 + 安全边界设计；一次中等改造 |
| B（过渡） | 配置页提供"发布前预检 + 一键发布并跳转对话页"深链（当前发布引导的增强版），验证后回改 | 零后端改动；但草稿验证仍污染线上可见性、版本号膨胀，只算缓解 |

**影响面**：配置效率（每次微调都要走"发布"这一带外动作）、版本治理（验证性发布产生大量无意义版本）、线上体验（验证期间的智能体对所有助手用户可见，违背"草稿"语义）。

### 4.2 问题二：排版混乱、拉得太长，不符合用户心智

**量化事实**：

- 5 个 Tab 共 **37 个输入字段 + 1 个静态展示行**，全部 `force-render` 一次性渲染；
- 弹窗宽度 `min(960px, 94vw)`，字段双列 12/12 为主，但背景图行使用 18/6、部分单字段独占整行（如 openScript/openQuestions/commands/chatMode/memory/allowModelOverride），**行宽体系随意**；
- 无分组小标题、无"高级设置"折叠、无步骤/锚点导航，长表单只能靠滚动；
- Tab 顺序为 基础 → 运行 → 知识 → 技能 → 交互，而 `chatMode`、`memoryEnabled`、`allowModelOverride` 这几个高频治理项被放在**最后一个 Tab**，重心后置。

**与需求基线的不一致**：FR-4.2 要求按 **基础、运行、提示词、采样、知识召回、技能、编排、交互** 八组组织；现状把提示词/采样并入"运行"（尚可接受），但：

- 「运行模式」静态行与「技能与编排」里的 `mode` 选择器**同义重复且互相矛盾**（见 F2）；
- 编排预算（maxMessages/maxContextChars）放在"技能"Tab；
- 治理配置（allowModelOverride）与长期记忆放进了"交互增强"——名不对题，用户找不到"允许用户切换模型"这种治理开关的合理位置。

**心智模型建议**：用户配置一个助手的心智顺序是「它是谁 → 它用什么大脑 → 它知道什么 → 它会什么 → 它怎么协作 → 它怎么说话 → 治理红线」。现状的第 5 个 Tab 混合了"说话方式"和"治理红线"两类截然不同的配置。

---

## 五、功能缺陷与逻辑漏洞清单（逐条证据）

### F1【高·逻辑断层】草稿无法试聊，配置-验证闭环断裂

- **证据**：
  - 前端：`agent-draft-modal.vue` 无对话组件；发布引导只弹确认框（`agent-draft-modal.vue:1070-1078`）；
  - 后端：`AiAgentRuntimeReader.cs:106-110` 仅加载 `Published` 版本；`AiAgentRuntimeReader.ListPublishedAsync` 是唯一运行时来源；
  - 标准组件：`packages/ai/src/views/ai-dialog.vue:52-79` 支持 `embedded`，但未面向草稿场景开放。
- **影响**：配置成本高、验证性发布污染线上、版本膨胀；对采样/推理/记忆等"跑起来才知道"的参数完全无反馈。
- **建议**：见第七章 P2（方案 A 推荐）。

### F2【高·功能缺陷】「运行模式」静态文案与实际能力自相矛盾

- **证据**：
  - `agent-draft-modal.vue:1285-1294` 静态展示「运行模式 = single」，tooltip 为"运行时仅支持 single（单智能体），其它模式会被后端拒绝"（`zh-CN/pages/ai/agent.json:59-61`）；
  - 同文件 `:1575-1593` 又提供 `single | hierarchical` 选择；后端 Schema `mode` 枚举含两者（`AiAgentConfigSchema.cs:16`），`AiAgentConfigCodec.NormalizeOrchestration` 完整支持 hierarchical（`AiAgentConfigCodec.cs:228-256`）。
- **影响**：用户读到"其它模式会被后端拒绝"会直接放弃分层编排能力；属**误导性文案 + 冗余静态行**。
- **建议**：删除该静态行（mode 选择器已在技能 Tab）；若保留则改为展示当前 mode 并联动，文案同步修正。

### F3【中·功能缺失】`maxReferenceDepth` 未暴露、未提交

- **证据**：
  - Schema 声明 `orchestration.maxReferenceDepth`（1–8，可空）（`AiAgentConfigSchema.cs:119`）；
  - 后端归一：`MaxReferenceDepth = orchestration.MaxReferenceDepth ?? 8`（`AiAgentConfigCodec.cs:261`）；PRD-23 §3.1 要求"前端显示当前引用深度上限"；
  - 前端 `FormData` 无该字段、`buildConfig().orchestration` 不含该键（`agent-draft-modal.vue:913-917`）、UI 无输入项。
- **影响**：分层编排的深度护栏不可配置（恒为 8），产品能力打折；用户也无法感知深度限制。
- **建议**：在 hierarchical 选中时展示 1–8 数字输入（默认 8），并随 mode 联动显隐。

### F4【中·校验缺口】hierarchical 子智能体必填未前置校验

- **证据**：后端草稿入参在 hierarchical 且无子智能体时直接抛错"hierarchical 模式必须至少引用一个子智能体"（`AiAgentConfigCodec.cs:242-245`）；前端 `subAgentIds` 规则仅有 maxItems 与自身排除（`agent-draft-modal.vue:655-678`），允许空配保存后被后端拒绝。
- **影响**：即时反馈缺失；错误提示来自全局弹错，用户不知道是哪个字段。
- **建议**：`formRules.subAgentIds` 增加条件必填（`mode==='hierarchical'` 时至少 1 项），与 F3 联动展示。

### F5【中·校验缺口】数值类字段无表单级校验规则

- **证据**：`formRules` 仅覆盖 agentKey/backgroundImg/name/modelKey/promptKey/visibleDomains/openQuestions/commands/toolNames/mcpServerIds/subAgentIds/skillPackageIds，`contextRules` 仅服务 maxContextChars（`agent-draft-modal.vue:564-696`）；以下字段只有组件级 `min/max` 属性（`FormInputNumber` 为 antdv-next InputNumber 的占位符包装，不做表单校验，`packages/ui/src/ui/business/form-controls.ts:49`）：
  - `temperature`（0–2）、`topP`(0,1]、`maxOutputTokens`（1–1000000）、`maxMessages`（1–200）、`topK`（1–50）、`threshold`（0–1）、`promptVersion`（1–2147483647）。
- **影响**：越界值可提交 → 后端 Schema/归一抛错 → 全局弹错；不符合"Schema 约束已在手边（configSchema）就应前置校验"的既有设计（`schemaLimit` 机制已存在，只是覆盖不全）。
- **建议**：复用 `schemaLimit` 为上述字段生成 `{type:'number', min, max}` 规则；`topP` 的 exclusiveMinimum 已有 `topPMin` computed，直接接入规则。

### F6【中·功能缺失】删除入口缺失

- **证据**：API 层已具备 `aiAgentRemove`（`admin/src/api/ai/agent/index.ts:118-122`，注释明确 versions 一一对应强校验）；但 `views/ai/agent/` 下 index/卡片/版本弹窗均无调用（grep 全库仅测试引用）。FR-4.1 约定"停用替代删除（已引用版本存在时不提供删除）"，意味着**无引用场景应可删**。
- **影响**：无效资产只能停用不能清除；列表噪音。
- **建议**：产品确认后，在列表行/卡片增加删除（前端先校验 `publishedVersionId/draftVersionId` 引用状态，或调用轻量预检）。

### F7【低·权限耦合】agentKey 唯一性校验依赖 query 权限

- **证据**：validator 内调用 `aiAgentList(...)`（`agent-draft-modal.vue:573-587`），该端点要求 `ai:agent:query`（`AiAgentController.cs:22-27`），而新增按钮权限是 `ai:agent:add`；只有 add 权限的用户 blur 时请求 403，validator reject 被当作"标识已存在"类校验失败，阻断保存。
- **影响**：最小权限角色无法新增智能体；误报难排查。
- **建议**：改用不依赖列表权限的轻量校验端点（或后端在 add 流程返回明确错误码后由前端转译）；至少对 403 与普通校验失败区分提示。

### L1【低·链路脆弱点】关系 ID 以字符串数组提交

- **证据**：`subAgentOptions`/`skillPackageOptions` 的 value 为 `String(id)`（`:385-412`、`:354-382`），知识库经 `setKnowledgeIds` 归一为字符串数组（`:268-274`）；`buildConfig()` 原样透传（`orchestration.subAgentIds`、`skills.skillPackageIds`、`knowledge.ids`）。后端对应 `IReadOnlyList<long>`（`AiAgentContracts.cs:97,70,55`），依赖 `JsonSerializerDefaults.Web` 的 `AllowReadingFromString`（`JsonDefaults.cs:44-46`）才能反序列化。
- **影响**：当前可工作；但属隐性依赖——契约注释、未来序列化管线收紧或绕过 MVC 的直连调用都会踩坑。
- **建议**：在 `buildConfig` 边界统一 `Number(id)` 归一，或在契约层显式声明字符串兼容语义并加测试锁定。

### L2【中·体验缺陷】失效引用"只占位、不拦截"

- **证据**：`mcpServerOptions`/`skillPackageOptions`/`subAgentOptions` 会为已保存但当前不可用的引用生成"(不可用)"占位项（`:325-351`、`:354-382`、`:385-412`），用户可继续勾选；有效性要等发布体检（`AiAgentPublishValidator.cs:222-257`）才暴露。
- **影响**：保存成功 ≠ 可用；问题暴露在最后一刻。
- **建议**：失效占位项加内联警示图标与说明；提供"一键移除失效引用"；中长期可把发布体检拆出"保存预检"（save-check）即时反馈。

### L3【中·体验缺陷】`ask` 模式的工具硬过滤无提示

- **证据**：需求 FR-9.3/FR-6.2 规定 ask 模式在装配期硬过滤写类工具（至少 `propose_document`）；前端 `chatMode` 选项仅在 tooltip 提一句（`agent.json:185`），未告知"哪些已挂工具会失效"。
- **影响**：用户挂了 propose_document 又选 ask，保存成功但行为与预期不符，且无迹可查。
- **建议**：选中 ask 时，对当前已选写类工具给出内联提示（或置灰）。

### L4【低·健壮性】选项加载上限硬编码

- **证据**：`loadOptions` 固定 pageSize 200/500（`agent-draft-modal.vue:732-738`），超量静默截断；子智能体候选 >500 时会漏掉目标项。
- **建议**：改为滚动加载或按关键字服务端搜索（与 SelectorField 的知识库搜索口径一致）。

### L5【低·体验】并发冲突无引导

- **证据**：CAS 失败（`ConcurrencyConflictException`）时前端仅 `console.error`，靠响应拦截弹全局错误（`:1143-1146`）。
- **影响**：用户不知道"别人改过了"，也不知道该刷新还是重试。
- **建议**：识别并发错误码后提示"配置已被他人更新，请刷新后重试"，并提供刷新当前表单的入口（不丢已填内容地合并）。

### L6【低·交互细节】校验失败滚动定位可能失效

- **证据**：`focusFirstError` 用 `scrollIntoView({block:'center'})` 找 `.ant-form-item-has-error`（`:240-244`）；Tabs `force-render` 保证 DOM 存在，但弹窗内容区的滚动容器不一定是视口，定位可能不准。
- **建议**：滚动 `formBodyRef` 容器而非视口；或直接依赖 antd Tabs 的激活态 + 字段 focus。

---

## 六、前后端逻辑链条完整性评估

**完整、可信的部分**（无需返工）：

1. **加载链**：先复位再加载（失败绝不残留上一实体配置，`:971-972`）；草稿优先、已发布快照兜底并清空提示词锁定版本号（`:1001-1013`），与"引用关系表为唯一真相、快照 JSON 不写 ID"的后端口径一致。
2. **保存链**：资产 CAS（version）+ 草稿 CAS（draftVersion）双锁，缺失时补拉（`refreshLockState`，`:1060-1067`、`:1110-1129`）；后端同事务覆盖替换知识/MCP/子智能体/技能包引用（`SysAiAgentCommands.cs:251-263`）。
3. **发布链**：列表页发布前强制先取草稿版本号再发布（`index.vue:148-190`），与后端"草稿版本乐观锁"语义吻合；新建保存后的发布引导闭环完整。
4. **版本治理链**：版本历史/语义对比/回滚/归档/丢弃草稿齐备（`agent-version-modal.vue`），权限码独立（rollback/archive/remove）。
5. **横切面**：i18n 212/212 对齐、modal 引用 145 key 无缺失；权限码与端点映射齐备；Schema 驱动校验框架（`schemaLimit`/`schemaItemLimit`/`arrayLimitRule`）设计良好，只是覆盖面不足（F5）。

**断点/缺口**（需在完善方案中收口）：

| 断点 | 现状 | 本质 |
| --- | --- | --- |
| 草稿无法试聊（F1） | 运行期只认已发布快照 | 产品能力缺口 + 需后端预览通道 |
| 引用深度不可配（F3） | 恒为默认 8 | 前端未暴露 Schema 已有字段 |
| 删除无入口（F6） | API 有、视图无 | 前端功能未完成 |
| 校验覆盖不全（F4/F5/L2/L3） | 后端兜底、前端无感 | 前置校验机制未覆盖全部字段 |
| ID 序列化隐性依赖（L1） | 字符串→long 靠 AllowReadingFromString | 边界归一缺失 |

---

## 七、完善方案建议（分期）

### P0 · 文案与校验修正（前端独立，约 0.5–1 人日）

1. 删除/改造「运行模式」静态行（F2）：移除静态展示，或改为与 `mode` 选择器联动的只读提示；
2. 补齐 F4/F5 的表单规则：hierarchical 条件必填；数值字段接入 `schemaLimit` 生成 min/max 规则；
3. `ask` 模式工具过滤内联提示（L3）；
4. 并发冲突文案与刷新引导（L5）；校验失败滚动定位修正（L6）。

### P1 · 配置页信息架构重构（前端，约 2–3 人日）

目标：从"5 Tab 平铺 37 字段"改为"符合心智的分组 + 低频折叠"。

建议分组（对齐 FR-4.2 并合并低频项）：

| 分组 | 字段 | 处理方式 |
| --- | --- | --- |
| 身份（基础） | agentKey/name/description/icon/status/visibleDomains | 保持 |
| 大脑（模型与提示词） | modelKey/promptKey/promptVersion/temperature/topP/maxOutputTokens/reasoningEffort/reasoningOutput | 采样与推理收进"高级参数"折叠，默认只显模型/提示词 |
| 知识 | 现状字段保持 | 分组标题 + 说明 |
| 技能 | toolNames/mcpServerIds/skillPackageIds | 现状保持 |
| 编排 | mode/subAgentIds/maxReferenceDepth/maxMessages/maxContextChars | 预算收进"高级"，引用深度上线（F3） |
| 交互 | openScript/backgroundImg/openQuestions/commands/questionRecommend* | 现状保持 |
| 治理 | chatMode/memoryEnabled/allowModelOverride | 独立分组，解决名不对题 |

通用手段：统一双列行宽（12/12，特殊字段整行）；分组小标题 + 一句话用途说明；每 Tab 顶部保留现有"资产字段立即生效/草稿需发布"语义提示；modal 高度自适应、内容区独立滚动。

### P2 · 草稿试聊能力（前后端联合，需产品决策，约 3–5 人日）

**推荐方案 A：草稿预览通道**

- 后端：`/ai/chat/stream`（或新增 `/ai/agent/preview-chat/stream`）接受 `agentVersionId`（草稿），仅限 `ai:agent:edit` 权限 + admin 域；构造一次性预览会话：独立 sessionId、**不落轮次库、不写用量、不参与上下文预算统计**；沿用既有工具授权/附件同意等安全边界。
- 前端：配置页底部或右侧抽屉嵌入 `AiDialog`（`embedded` + `show-session-sidebar=false`），复用 `useAdminAiPlatform()`，新增"调试会话"开关；会话与配置草稿版本绑定，保存后提示"重新开始调试"。
- 备选 B（轻量）：AiDialog 深链到 assistant 页并自动选中该智能体——仅适用于**已发布**版本，草稿仍需发布，只能作为 P2 落地前的过渡体验。

**收益**：采样/推理/提示词/记忆等参数所见即所得；消除验证性发布；配置者与"发布前知道会不会坏"的角色诉求对齐。

### P3 · 其它补齐（按需排期）

- 删除入口（F6）与删除前引用预检；
- 保存预检（把发布体检中的引用有效性/循环检测拆成 save-check，保存即反馈，L2）；
- 选项加载分页/搜索化（L4）；
- ID 边界数值化（L1）。

---

## 八、验收建议（DoD）

1. **门禁**：前端 `pnpm lint && pnpm typecheck && pnpm test:unit`；涉及构建再跑 `pnpm gate`；后端若动预览通道需 `./tools/gate.ps1` 全绿。
2. **功能验收**：
   - 新建/编辑智能体全流程（含内置资产）无回归；
   - hierarchical + 引用深度 + 子智能体必填联动正确；
   - 越界数值在前端即时报错（不依赖后端弹错）；
   - 草稿试聊（P2 落地后）：对话不产生会话记录/用量；跨权限用户不可用预览通道；
   - 失效引用在表单内可见、可一键清理。
3. **交互走查清单**：Tab 顺序符合心智；首屏可见核心字段 ≤ 6 个；无超过一屏的单 Tab；校验失败能定位；长名称/长数组不撑破布局。
4. **回归用例**：补充 modal 的单元测试（rules 生成、buildConfig/applyConfig 往返一致性，尤其 governance/maxReferenceDepth/ID 归一）。

---

## 附录 A：证据索引（文件:行号）

| 结论 | 证据位置 |
| --- | --- |
| 无对话组件 | `admin/src/views/ai/agent/agent-draft-modal.vue` 全文；`admin/src/views/ai/assistant/index.vue:31`；`admin/src/views/ai-knowledge/workspace/verify-panel.vue:142` |
| 运行模式矛盾文案 | `agent-draft-modal.vue:1285-1294`；`zh-CN/pages/ai/agent.json:59-61`；`AiAgentConfigSchema.cs:16`；`AiAgentConfigCodec.cs:228-256` |
| 引用深度缺失 | `AiAgentConfigSchema.cs:119`；`AiAgentConfigCodec.cs:261`；`agent-draft-modal.vue:913-917`（buildConfig 无该键） |
| hierarchical 必填 | `AiAgentConfigCodec.cs:242-245`；`agent-draft-modal.vue:655-678` |
| 数值校验缺口 | `agent-draft-modal.vue:564-696`（formRules 覆盖范围）；`form-controls.ts:49`（FormInputNumber 无校验） |
| 删除入口缺失 | `api/ai/agent/index.ts:118-122`；`views/ai/agent/**` 无调用 |
| 权限耦合 | `agent-draft-modal.vue:573-587`；`AiAgentController.cs:22-27,77-87` |
| ID 字符串依赖 | `agent-draft-modal.vue:268-274,354-412,913-917`；`AiAgentContracts.cs:55,70,97`；`JsonDefaults.cs:44-46` |
| 草稿不参与运行 | `AiAgentRuntimeReader.cs:106-110`；`AiAgentController.cs`（无预览端点） |
| 失效引用占位 | `agent-draft-modal.vue:325-351,354-382,385-412`；`AiAgentPublishValidator.cs:222-257` |
| 语言包一致性 | `zh-CN/en-US pages/ai/agent.json` 各 212 key，差异 ∅；modal 引用 145 key 全命中 |
| 双 CAS 保存 | `agent-draft-modal.vue:1060-1067,1110-1129`；`SysAiAgentCommands.cs:176-188,240-248` |

## 附录 B：字段-分组映射建议（P1 详拆用）

| 现状 Tab | 字段 | 建议去向 |
| --- | --- | --- |
| 运行配置 | runtimeMode 静态行 | 删除（与 mode 选择器合并） |
| 运行配置 | temperature/topP/maxOutputTokens/reasoningEffort/reasoningOutput | 大脑 →「高级参数」折叠 |
| 技能与编排 | maxMessages/maxContextChars | 编排 →「高级」折叠 |
| 交互增强 | chatMode | 治理 |
| 交互增强 | memoryEnabled / allowModelOverride | 治理 |
| 交互增强 | questionRecommendEnabled/Prompt、openQuestions、commands、openScript、backgroundImg | 交互（保留） |
| 技能与编排 | mode / subAgentIds / (新增)maxReferenceDepth | 编排 |

---

## 九、实施记录（v1.1 · 已全部落地）

> 实施时间：2026-12-10。P0–P3 全部完成；下列文件为最终改动面。

### 9.1 落地清单

| 优先级 | 项 | 落地位置 |
| --- | --- | --- |
| P0 | 运行模式误导文案删除（`runtimeMode` 相关三键） | `i18n zh/en pages/ai/agent.json`、模板静态行 |
| P0 | hierarchical 子智能体必填前置校验 | `agent-draft-modal.vue` `formRules.subAgentIds[0]` |
| P0 | 数值字段 Schema 驱动校验（8 类） | `numericRules` + `numberLimitRule()` |
| P0 | agentKey 唯一性校验权限降级（catch 仅吞 409，其余放行） | `formRules.agentKey` |
| P0 | ask 模式工具过滤提示 | 模板 `toolNames` 下方提示条 |
| P0 | 并发冲突（601）保存引导 | `handleConfirm` catch → `saveConflictTip` + 滚动定位 |
| P1 | Tab 重排为 5 组（身份/大脑/知识/运行/技能编排/交互/治理）+ 折叠高级参数 + 132px 行宽 + 表单区滚动 | `agent-draft-modal.vue` 模板与 `FIELD_TAB` |
| P2 | 草稿试聊通道（不落库、忽略 sessionId、跳过用量/记忆/落轮次） | 后端 `AiAgentController.PreviewChatStream` + `AiChatRequest.PreviewAgentVersionId` + `MafAiChatClient` 预览旁路 + `AiAgentRuntimeReader.GetDraftAsync`；前端 `agent-preview-dialog.vue` + `@mud/core/ai` 请求链 + `AiDialog` `previewAgentVersionId/lockAgent/previewAgentBasic` |
| P2 | 权限目录基线更新 | `tests/MudAdmin.ContractTests/Baselines/permissions.baseline.json`（+`AiAgentController.PreviewChatStream` → `ai:agent:edit`） |
| P3 | 引用深度 `maxReferenceDepth` 暴露（默认 8，1–8 联动 hierarchical） | `model.d.ts`、`FormData`、`FIELD_TAB`、`numericRules`、`buildConfig/applyConfig`、模板 |
| P3 | 删除入口（内置/已有版本资产禁用并给出原因，后端 CAS + 引用预检） | `views/ai/agent/index.vue`、`ai-agent-card.vue` |
| P3 | 失效引用可见 + 一键清理 | `invalid*Ids` computed + `clearInvalidReferences()` + skills tab 警示条 |
| P3 | 关系 ID 归一（knowledge/skillPackage/subAgent 统一 Number 后提交/回填） | `applyConfig`、`setKnowledgeIds`、`buildConfig` |

### 9.2 验证结果

| 门禁 | 结果 |
| --- | --- |
| 前端 `pnpm lint` | 0 error（139 warning 为既有基线） |
| 前端 `pnpm typecheck` | 全 workspace 通过 |
| 前端 `pnpm test:unit` | admin 723/723；foundation/ui 单包复跑通过（全量并发下有偶发 5s 超时，与本改动无关） |
| modal 回归用例 | `agent-draft-modal.test.ts` 24/24：rules 生成、buildConfig/applyConfig 往返（含 governance/maxReferenceDepth）、ID 归一、hierarchical 必填、失效引用清理 |
| 后端 build | 0 警告 0 错误 |
| ArchTests | 97/97 ×2 TFM（预览端点补齐 `[OperLog]`；SSE 序列化口径加入白名单） |
| ContractTests | 148/148 ×2 TFM |
| UnitTests | 1815/1815 ×2 TFM（串行口径，xUnit 并行竞态为已知约束） |
| IntegrationTests(Component) | 449/449 ×2 TFM |
| AiKnowledge / Demo / DocumentLibrary | 553 / 27 / 128 全过 |

### 9.3 未自动化覆盖 / 人工走查项

1. 「草稿试聊不产生会话记录与用量」由实现保证（预览链路显式跳过 AppendTurn/RecordUsage/SaveDraft 等），无端到端集成用例；建议联调环境实测一次。
2. 「跨权限用户不可用预览通道」由 `RequirePermission("ai:agent:edit")` + 权限目录基线守护，需账号权限矩阵抽测。
3. 交互走查清单（DoD §3）为人工项：Tab 顺序、首屏字段数、长文本布局。
4. Workflow.Tests 与本次改动无交集，已全量回归：989/989 ×2 TFM（单 TFM 约 6–7 分钟）。
