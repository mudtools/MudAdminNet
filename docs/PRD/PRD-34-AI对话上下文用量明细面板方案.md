# PRD-34 AI 对话上下文用量明细面板方案

| 项 | 内容 |
| --- | --- |
| 文档版本 | v1.2 |
| 日期 | 2026-12-23 |
| 评审角色 | 产品经理、系统架构师、高级程序员、QA |
| 状态 | 已完成全量实施、二次验收与代码审查修复（代理未执行 git commit） |
| 需求范围 | PC（管理端 `admin` + 业务端 `home`，共用 `@mud/ai`）与移动端 `app` **一起交付**；模型管理端补充「上下文窗口 Token」配置 |
| 关联基线 | `docs/需求说明-05-AI.md`（FR-2.11 上下文用量口径、FR-5.2 模型上下文配置与 PC 输入区指示、FR-8.9 移动端用量弹层） |

## 0. 评审结论摘要

用户提供的参考面板（图 1）包含「上下文用量」标题、大号百分比、`已使用 69.3K / 300.0K`、多色堆叠进度条与带色点的分类估算明细（系统提示词 / 工具及子智能体 / 对话消息 / 连接器及 MCP / 技能）。当前系统 PC 输入框底部已有 `上下文 27% ▂` 指示器，移动端已有上下文用量条和点击弹出的底部抽屉 `AiChatUsageSheet`，但后端 `/ai/session/{sessionId}/context-usage` 返回的 `percent` 按「字符预算占比」计算，`usedTokens` 却把未回传给模型的引用片段也计入分子，且没有任何分类构成数据。

经核实代码并四视角评审，结论为：**问题真实、方案必要、技术上完全可行，PC 与移动端共用同一套后端口径一起实现是当前最优解**。关键结论（编号 C1~C8）：

| 编号 | 结论 | 核心理由 |
| --- | --- | --- |
| C1 | PC 与移动端本期一起交付 | PC 改 `ChatContextUsage` 为点击 Popover，移动端**直接复用已有点击打开的 `AiChatUsageSheet`**（无需新建抽屉组件），两端共用同一 `context-usage` 接口与分类契约 |
| C2 | 分类定为 6 类（比参考图多合并的「知识与记忆」一类） | 本系统 prefetch 模式下会向消息列表注入知识库召回（`knowledgeContext`）与记忆召回（`memoryContext`），二者常常占大头却不属于对话历史；合并为「知识与记忆」一类既保留归因能力，又保持 6 行图例简洁可读 |
| C3 | 采用「轮次快照 JSON 落 `sys_ai_chat_session`」而非实时接口内重算 | 工具清单来自外部目录/MCP/子智能体授权解析，GET 接口实时重算既慢又与当轮实际发送口径漂移；在当轮 `BuildAttemptPlanAsync` 已拼装好全部输入处顺带算一次，随既有 `AppendTurnAsync` 同事务写入会话表，**零新增查询、零额外模型调用、无需 Redis** |
| C4 | 占比与预算统一为 token 口径，修正 `BudgetTokens` 单位错位 | 原接口 `UsedTokens` 是 token、`BudgetTokens` 塞的是字符上限原值、`Percent` 又是字符占比，三字段单位互相矛盾；本次统一：`BudgetTokens = 模型 ContextWindowTokens（>0 时）` 否则 `IAiTokenCounter.CharsToTokens(maxChars)` 折算上界；`Percent = UsedTokens / BudgetTokens` |
| C5 | 模型新增 `context_window_tokens` 配置，默认 0 走回退预算 | 不填不破坏现有部署；配置后按真实模型窗口（如 128K、300K）展示占比。模型窗口与既有「最大历史消息数 `max_context_messages`（条数）」是两个概念，不混用 |
| C6 | 分类统计为「本轮初始拼装上下文估算」，明确标注估算边界 | 基于实际发送的 `ChatMessage` 分段文本与 `AIFunction`（`GuardedAIFunction` 透传）`JsonSchema` 统计；不含多步工具循环中后续工具返回追加的消息，也不含图片视觉 token，UI 统一加 `~` 前缀并在底部注明口径 |
| C7 | 历史无快照会话走回退口径，不报错、不强刷 | 老会话/重置后/首轮落库完成前 `breakdown` 为 `null`，回退到「保留历史+摘要」token 估算，`usedTokens / budgetTokens / percent` 仍正常展示，面板提示「完成本轮对话后展示分类明细」 |
| C8 | 不需要新接口、新权限、新路由或配置键 | 复用既有 GET `/ai/session/{sessionId}/context-usage`（权限 `ai:chat:use`），响应 DTO 尾部新增可选字段 `breakdown`，OpenAPI 契约基线属纯新增，权限基线不变 |

## 0.1 四视角评审结论

### 0.1.1 产品经理视角

- **问题真实性**：用户看到「上下文 27%」无法判断是系统提示词、挂载工具还是历史聊天占得多，也无法判断是否需要开新会话或精简工具。当前 27% 还是「含引用片段的字符数 / 字符上限」，与模型真实上下文窗口（token）不是一回事，存在误导。
- **方案必要性**：上下文耗尽直接表现为遗忘历史、降级压缩或报错；给出分类拆解后，用户可判断是「工具挂太多」还是「聊太久」，运营可在模型管理里按模型真实窗口配置上限。属于高频可见的体验补全，必要性成立。
- **业务逻辑完整性**：
  - 空态（未发送过消息）维持现有逻辑：接口返回 null 或百分比 0，面板/抽屉已有空态分支。
  - 首轮流式进行中：落库发生在终帧后，期间读到上一轮快照或 null 均符合「最近一次已完成轮次的快照」语义，前端文案明确提示。
  - 重置上下文 / 换智能体 / 切模型清空会话：服务端 `ResetContextAsync` 同步清空 `ContextBreakdownJson`，不会残留旧分类；切模型但历史未清时，新轮落库后快照刷新为新模型工具集口径。
  - 降级重投：每次 attempt 重新构建计划并计算快照，最终落库取**实际成功那次 attempt** 的分类快照，与实际发送模型一致。
- **是否当前能力下最优解**：6 分类对齐参考图心智并覆盖 RAG/记忆场景；复用既有 PC 触发器位置与 APP 底部抽屉，不改变用户已有操作路径，最优。

### 0.1.2 系统架构师视角

- **前后端闭环**：后端 `AiTurnPlanner` 计算分类 → `AiTurnAttemptPlan` 透传 → `AiTurnEngine.AppendIfNeededAsync` → `AiChatTurnRecorder` → `AppendAiChatTurnCommand` → `AiChatSessionStore.AppendTurnAsync` 落库；查询经 `AiSessionController.ContextUsage` → `GetAiContextUsageQueryHandler` → `IAiContextUsageProvider.GetAsync` 返回扩展后的 `AiContextUsage`；前端 `@mud/contracts` 类型 → `@mud/core` 纯函数 → PC Popover 与 APP Sheet 消费。全链路闭环，无旁路请求。
- **架构合理性**：
  - 会话实体注释明确「会话实体及上下文摘要落会话表」，分类快照属于会话上下文状态，落 `sys_ai_chat_session` 符合「服务端历史唯一真相」原则；不引入 Redis 会话快照。
  - 写库复用既有 `AppendAiChatTurnCommand`（已标事务）的同一次 `SetSource(session)` 更新，不新增写命令，因此不触碰 `G_AI_3`（`AppendAiChatTurnCommand` / `ResetAiChatContextCommand` 字面量只能出现在 `AiChatTurnRecorder.cs` 的守护）——记录器只新增字段值透传。
  - 纯计算收敛到 `MudAdmin.AI.Usage.AiContextBreakdownCalculator` 静态无状态类，供 `Chat.Turns` 与 `Usage` 共用，避免 `Chat.Turns` 反向依赖接口实现或出现重复算法。
- **与现有架构兼容**：
  - `AiTurnEngine` 构造函数当前已满 11 参（`G_AI_1` 上限 11），**本次绝不改 `AiTurnEngine` 构造函数**，只改私有方法 `AppendIfNeededAsync` 内 `new AiTurnAppend(...)` 的实参。
  - `AiTurnPlanner` 命名空间为 `MudAdmin.AI.Chat.Turns` 且以 `AddScoped<AiTurnPlanner>()` 注册，受 `G_AI_1` 约束；新增第 8 个构造参数 `IAiTokenCounter tokenCounter`（无默认值、非可空类型），8 ≤ 11，合规。
  - `AiContextUsageProvider` 位于 `MudAdmin.AI.Usage`，不受 `Chat.Turns` 11 参规则约束；新增第 7 个构造参数 `IAiTokenCounter tokenCounter` 即可，DI 已注册 `AddSingleton<IAiTokenCounter, AiTokenCounter>()`。
  - `ToolKey` 用 `AiToolKeys` 既有前缀（`mcp:`、`skill:` 含 `SkillResourceRead = "skill:read-resource"`、`agent:`、`builtin:`、`business:`、`retrieval:`）归类，不新增平行常量体系。

### 0.1.3 高级程序员视角（功能重复与冗余代码）

- **可复用现状**：
  - 移动端已有 `AiChatUsageBar` 点击打开 `AiChatUsageSheet` 的完整链路，禁止再新建一个移动端详情弹层；只增强 `AiChatUsageSheet.vue` 内容与 `ai-chat.css` 样式。
  - token 计数复用既有 `TokenCounter`（经 `IAiTokenCounter` 包装，含 cl100k BPE 缓存与启发式回退）与 `IAiTokenCounter.CharsToTokens`，不自写分词器。
  - 前端紧凑格式化与分类颜色/排序收敛到 `@mud/core/ai` 纯函数，PC（Vue antdv Popover）与 APP（MudSheet）各自只写视图模板，避免跨端复制格式化逻辑（`check:dup` 友好）。
  - 工具 Schema token 直接从 `AIFunction.JsonSchema`（`GuardedAIFunction` 已 override 透传内层 Schema）+ `Name` + `Description` 序列化计算，不需要解包或还原原始 `entry.Function`。
- **需要顺手修正而非堆叠的冗余**：
  - `AiContextUsageProvider` 原先把 `snapshot.Citations` 的 snippet 计入 `usedTokens` 和 `usedChars`，但 `BuildTurnMessages` 发送给模型的历史并不包含引用片段（引用片段仅用于前端展示与无命中判定）。无快照回退分支改为只算保留历史+摘要，去掉误导性的 `citationText`。
  - `AiToolsetBuild` 增加 `IReadOnlyList<string> ToolKeys` 与 `Tools` 平行一一对应（同循环写入），避免通过工具 `Name` 反推 `ToolKey` 的脆弱字符串匹配（MCP/技能工具显示名与 `ToolKey` 不一致）。
- **门禁细节**：
  - JSON 序列化/反序列化一律用 `JsonDefaults.Web`，禁止 `new JsonSerializerOptions`。
  - 常量与键名常量类成员用 PascalCase（如 `AiContextUsageCategoryKeys.SystemPrompt = "systemPrompt"`），值保持 camelCase 字符串。
  - 不使用 `using` 类型别名；不使用 `DateTime.Now`（本功能不涉及时间读取）。
  - 注释遵守 `CommentHygieneArchitectureTests`：不写 `PRD-` 编号、`§` 章节号、装饰分隔线，连续 `///` ≤ 15 行、单行 ≤ 140 字符，`docs/` 引用每文件 ≤ 2 处且只在类型 `<summary>`。

### 0.1.4 QA 视角（可落地测试方案）

- **后端单元测试**：
  - 新增 `AiContextBreakdownCalculatorTests`：验证 6 类固定顺序、`mcp:`/`skill:`（含 `skill:read-resource`）/其它前缀归类正确、消息按 `knowledgeCount`/`memoryCount` 精确切分（含摘要前缀与多模态附件文本，`DataContent` 图片字节不计入）、空输入全 0、JSON 往返可反序列化。
  - 扩充 `AiContextUsageProviderTests`：有快照时 `UsedTokens = 各项之和`、`Breakdown` 原样返回、预算取模型 `ContextWindowTokens`；模型窗口为 0 时预算为 `CharsToTokens(maxChars)`；无快照/损坏 JSON 时回退且不计引用片段 token、`Breakdown` 为 null；`Percent` 超 1 截断到 1。
  - `SysAiModel` 领域测试：补充 `contextWindowTokens` 负数钳到 0、超上限钳到 `10_000_000`、正常值透传与 `UpdateDetails` 更新。
  - 持久化测试：若已有 `AiChatSessionStore` 离线 SQLite 测试，补充「AppendTurn 写入快照 → GetUsageSnapshot 读出 → ResetContext 清空」用例；检查仓储/映射 ArchTests 自动覆盖新列显式映射。
- **后端契约与架构门禁**：本地无 pwsh，手动执行 `dotnet build MudAdmin.slnx`、`dotnet test tests/MudAdmin.UnitTests`、`dotnet test tests/MudAdmin.ArchTests`（覆盖 `G_AI_1~5`、注释、JSON、显式映射、DI 守护）、`MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests --filter ...` 更新 OpenAPI 基线后复查 diff 并跑绿 `ContractTests`。权限基线 `permissions.baseline.json` 应保持零 diff。
- **前端测试与门禁**：
  - `@mud/core` 新增 `context-usage.test.ts`：格式化边界（999→`999`、1000→`1K`、4150→`4.15K`、69300→`69.3K`、百万→`M`）、未知 key 过滤、`tokens <= 0` 过滤与固定顺序排序。
  - 更新/新增 `packages/ai` 测试：PC Popover 点击展开后标题、百分比、紧凑已用/预算、堆叠分段宽度与 6 类图例行正确渲染，无 `breakdown` 显示回退提示；检查并同步 `ai-dialog` 相关测试 props 断言。
  - 更新 `app` 的 `AiChatUsageSheet.test.ts`：断言新堆叠条、分类标签与紧凑数值渲染，旧有压缩/95% 警示断言保持通过。
  - 各改动包用 `node node_modules/vitest/vitest.mjs run`（`app` 加 `--dom`）、`vue-tsc --noEmit --skipLibCheck`、eslint/stylelint/prettier 检查，并在 `frontend/` 下用 node 运行 `check-boundaries`、`check-duplicates`、`check-component-budgets`、`check-i18n`、`check-i18n-namespaces`、`check-api-drift` 等脚本。
- **真实浏览器验收**：本地临时 Vite 预览 + 内置 Chromium `evaluateScript`（截图不可用）实测：PC 点击「上下文 xx%」弹出明细面板且 DOM/宽度/图例行正确；APP 容器下点击用量条弹出 Sheet 并展示堆叠条与分类明细。验收后清理临时进程、标签页与目录。

## 1. 现状与代码核实（2026-12-23 实测）

| 位置 | 现状 | 结论 |
| --- | --- | --- |
| `backend/framework/MudAdmin.Api.Contracts/Ai/AiMemoryDtos.cs:52` | `AiContextUsage(int UsedTokens, int BudgetTokens, double Percent, bool Compacted, int SummaryTokens, int RetainedTurns, int RetainedMessages)` | 尾部追加可选参数 `Breakdown` 为 OpenAPI 新增可选字段 |
| `backend/framework/MudAdmin.AI/Usage/AiContextUsageProvider.cs:67-80` | `usedTokens` 加了 `citationText`；`maxChars` 原值传给 `BudgetTokens`；`Percent` 按字符比 | 统一改为 token 分子/分母，去掉 `citationText` |
| `backend/framework/MudAdmin.AI/Chat/Turns/AiTurnMessageComposer.cs:15-35` | 消息顺序：`knowledgeContext` → `memoryContext` → 可选 `summary`（带固定前缀的 user 消息）→ `history` → 本轮 `user`（含附件 TextContent 与 DataContent） | 前 `knowledgeCount + memoryCount` 条即「知识与记忆」，其余全部归「对话消息」；用 `ChatMessage.Text` 天然排除图片二进制 |
| `backend/framework/MudAdmin.AI/Chat/Turns/AiTurnToolsetBuilder.cs:13,107` | `AiToolsetBuild(Tools, Scope)`；`tools` 元素为 `GuardedAIFunction`（包装后 `Name`/`Description`/`JsonSchema` 均透传内层） | 增加平行 `ToolKeys`；按 `ToolKey` 前缀归类，按 `AIFunction` 属性算 Schema token |
| `backend/framework/MudAdmin.AI/Chat/Turns/AiTurnPlanner.cs:17,98` | 7 个构造参数；`BuildAttemptPlanAsync` 同时持有 `resolution.Instructions`、`preparation.KnowledgeContext/MemoryContext`、`history` 与 `messages` | 此处是计算分类的唯一最准位置（含降级重投） |
| `backend/framework/MudAdmin.AI/Chat/Turns/AiTurnEngine.cs:673` | 私有 `AppendIfNeededAsync` 调 `recorder.AppendTurnAsync(new AiTurnAppend(...))` | 追加位置实参 `plan.ContextBreakdownJson`，不改引擎构造函数 |
| `backend/framework/MudAdmin.Application/Ai/Ports/IAiChatSessionStore.cs:49,104` | `AiChatTurnWrite`（末参 `bool IsAutomatedRun = false`）、`AiChatUsageSnapshot`（4 参无默认） | 两 record 尾部各加 `string? ContextBreakdownJson = null`，现有测试位置构造不破 |
| `SystemAiEntityMappings.cs` | `SysAiModel` 已用最大 `Position(31)`；`SysAiChatSession` 已用最大 `Position(24)`（`is_automated_run`） | 新列分别用 `Position(32)`（`context_window_tokens`）与 `Position(25)`（`context_breakdown_json`），CodeFirst 自动补列，不写 SQL 迁移脚本 |
| `frontend/packages/ai/src/views/components/chat-context-usage.vue` | 24 行纯展示小组件，props `{ compacted?, percent }`；挂载于 `ai-dialog.vue:367` `#usage` 插槽 | props 改为 `{ usage: AiContextUsage }`，外层包 antdv-next `Popover`（`trigger="click"`） |
| `frontend/app/src/views/ai/components/AiChatUsageSheet.vue` | 已有点击弹出的 `MudSheet` 底部抽屉，props `{ modelValue, percent, remainPercent, usage? }`，文案走 `pages.app.ai.usage.*` | 保留 props 兼容，内部新增堆叠条、分类明细与估算说明，CSS 放 `ai-chat.css` |

## 2. 已确认决策表与遗留开放项

### 2.1 决策表（已定稿，不再作为开放问题）

| 决策项 | 决策结果 |
| --- | --- |
| 交付范围 | PC（`@mud/ai`，admin/home 同时生效）与移动端 `app` 本期一起交付，共用同一后端接口与分类口径 |
| 分类集合与 key | 固定 6 类，顺序固定：`systemPrompt`（系统提示词）、`knowledge`（知识与记忆）、`tools`（工具及子智能体）、`mcp`（连接器及 MCP）、`skills`（技能）、`messages`（对话消息） |
| ToolKey 归类规则 | `mcp:` 前缀 → `mcp`；`skill:` 前缀（含 `AiToolKeys.SkillResourceRead`）→ `skills`；其余（`builtin:`、`business:`、`retrieval:`、`agent:` 等）→ `tools`；模型不支持工具（`SupportsTools=false`）时三类工具 token 均为 0 |
| 消息归类规则 | 按 `BuildTurnMessages` 顺序切分：前 `KnowledgeContext.Count` 条 + 随后 `MemoryContext.Count` 条 → `knowledge`；剩余全部（含摘要前缀消息、保留历史、本轮 user 与附件文本）→ `messages`；`systemPrompt` 取 `Instructions` 单独计数（`Instructions` 由 agent 工厂作为系统指令传入，不在 `Messages` 里重复计） |
| 工具 token 算法 | 每个工具序列化 `{ name: tool.Name, description: tool.Description, parameters: tool.JsonSchema }`（`JsonDefaults.Web`），用 `tokenCounter.Count(json)` 累加；多模态图片 `DataContent` 不计视觉 token |
| 快照持久化 | `sys_ai_chat_session.context_breakdown_json`（`string?` 长文本，JSON 为 `IReadOnlyList<AiContextUsageCategory>`，`JsonDefaults.Web` 序列化，仅 6 个元素、<500 字符）；`AppendTurnAsync` 写入、`ResetContextAsync` 清空、子智能体线程会话同样适用（其用量接口对外部不可见会话无影响） |
| 预算与占比口径 | `maxChars` 沿用现有智能体 `MaxContextChars`（默认 24000，钳 `[1000, 1000000]`）作为裁剪参数；`BudgetTokens = model?.ContextWindowTokens > 0 ? model.ContextWindowTokens : tokenCounter.CharsToTokens(maxChars)`；`UsedTokens` 有快照取 6 类之和，无快照取保留消息+摘要文本 token（不含引用片段）；`Percent = round(clamp(UsedTokens / BudgetTokens, 0, 1), 4)` |
| 分类展示规则 | 后端始终返回全部 6 类（含 `tokens=0` 的项）供调试与一致性；前端展示时**过滤 `tokens > 0` 的项并按固定顺序排序**。6 项全为 0 或无 `breakdown` 时展示提示「完成本轮对话后展示分类明细」 |
| 百分比与数值格式 | 百分比显示整数 `Math.round(percent * 100)%`（与 PC 原触发器一致）；分类 token 与已用/预算显示 `formatCompactTokens`（`<1000` 整数，`>=1000` 带 `K` 最多 2 位小数去尾零，`>=1,000,000` 带 `M`），图例行前缀 `~` |
| PC 交互 | 保留触发器外观（`上下文 xx%` + 迷你条 + `已压缩`），整体包 `<Popover trigger="click" placement="topLeft">` 点击打开，Esc/点击外部由 Popover 自带行为关闭；不改变对话发送逻辑 |
| APP 交互 | 保留 `AiChatUsageSheet` 及打开方式（点击 `AiChatUsageBar`），在抽屉顶部加入大号百分比 + 紧凑已用/预算 + 多色堆叠条 + 分类明细行；原「已用/预算占用/预算上限」三行改写为紧凑口径说明并保留压缩与 ≥95% 警示 |
| 模型配置字段 | `sys_ai_model.context_window_tokens int not null default 0`，`0` = 未配置走回退预算；范围 `[0, 10_000_000]`，非 Chat 模型同样可存但仅在上下文用量查询按 `modelKey` 命中时读取 |
| 既有字段兼容 | `AiContextUsage` 原有 7 个字段保留名称，尾部新增可空 `breakdown`；`AiChatTurnWrite` / `AiChatUsageSnapshot` / `AiModelDescriptor` / `AiTurnAttemptPlan` 均以尾部默认参数扩展，避免大面积破坏测试位置构造 |

### 2.2 遗留开放项

无阻塞性开放项。非本期目标（记录备查，不影响本次实施）：多步工具循环内中间工具返回消息的实时占比、按具体模型（如 GPT/Claude/Gemini）精确图片视觉 token 计费、模型厂商真实账单 input tokens 对账。

## 3. 后端详细实现方案

项目与程序集关系全部沿用现有工程，不新建 `.csproj`。

### 3.1 契约层 `MudAdmin.Api.Contracts`

**A. `backend/framework/MudAdmin.Api.Contracts/Ai/AiContextUsageDtos.cs`（新建）**

```csharp
namespace MudAdmin.Api.Contracts.Ai;

/// <summary>上下文分类用量键：固定 6 类，前后端共享字符串值。</summary>
public static class AiContextUsageCategoryKeys
{
    public const string SystemPrompt = "systemPrompt";
    public const string Knowledge = "knowledge";
    public const string Tools = "tools";
    public const string Mcp = "mcp";
    public const string Skills = "skills";
    public const string Messages = "messages";
}

/// <summary>上下文单个分类的估算 token 占用。</summary>
public sealed record AiContextUsageCategory(string Key, int Tokens);
```

注意 `CA1707`：常量名 `SystemPrompt` 等 PascalCase，`Mcp`（不写成 `MCP` 亦可，CA1707 只管下划线）。固定顺序数组在 `Usage` 计算器内部定义。

**B. `backend/framework/MudAdmin.Api.Contracts/Ai/AiMemoryDtos.cs`（修改）**

`AiContextUsage` 改为：

```csharp
public sealed record AiContextUsage(
    int UsedTokens,
    int BudgetTokens,
    double Percent,
    bool Compacted,
    int SummaryTokens,
    int RetainedTurns,
    int RetainedMessages,
    IReadOnlyList<AiContextUsageCategory>? Breakdown = null);
```

`<summary>` 注释同步改为：预算为模型上下文窗口 token（未配置模型窗口时按字符预算折算上界），`Breakdown` 为最近一次落库轮次的 6 类拼装 token 估算（首轮前为 null）。

**C. `backend/framework/MudAdmin.Api.Contracts/Dtos/System/SysAiModelDtos.cs`（修改）**

- `SysAiModelVo`（约 39 行 `public int MaxContextMessages { get; set; }` 后）新增：
  `public int ContextWindowTokens { get; set; }`（带中文 `/// <summary>`）。
- 含 `MaxContextMessages` 的请求 DTO（约 129 行 `public int? MaxContextMessages { get; set; }` 所在类）新增：
  `public int? ContextWindowTokens { get; set; }`。
- 实施时先 grep `MaxContextMessages` 确认 `SysAiModelQueryBo` 列表项是否复用 `SysAiModelVo`，若另有投影 VO 一并补字段。

### 3.2 模型注册与领域层

1. `backend/framework/MudAdmin.Application/Ai/Ports/IAiModelRegistry.cs`
   `AiModelDescriptor` 尾部（`string? ReasoningOutput = null` 后）追加 `int ContextWindowTokens = 0`（位置参数带默认值，既有 `new AiModelDescriptor(...)` 位置调用全部无需改动）。
2. `backend/framework/MudAdmin.AI/Models/AiModelRegistry.cs`
   `ToDescriptor(SysAiModel entity)` 末尾追加实参 `entity.ContextWindowTokens`（注意当前末尾是 `entity.ReasoningOutput` 无尾逗号，改为 `entity.ReasoningOutput, entity.ContextWindowTokens`）。
3. `backend/framework/MudAdmin.Domain/AI/SysAiModel.cs`
   - 常量区（`MaxContextMessagesLimit` 附近）加 `public const int MaxContextWindowTokensLimit = 10_000_000;`。
   - `MaxContextMessages` 属性后加 `public int ContextWindowTokens { get; set; }`（含中文 `<summary>`：`模型上下文窗口 token 上限，0 表示未配置、按会话字符预算折算`）。
   - `Create(...)` 参数列表末尾（确认原末参 `string? reasoningOutput = null` 后）加 `int? contextWindowTokens = null`，初始化对象加 `ContextWindowTokens = ClampContextWindowTokens(contextWindowTokens),`。
   - `UpdateDetails(...)` 参数列表末尾加 `int? contextWindowTokens = null`，在 `if (maxContextMessages.HasValue)` 块后加：
     ```csharp
     if (contextWindowTokens.HasValue)
     {
         ContextWindowTokens = ClampContextWindowTokens(contextWindowTokens);
     }
     ```
   - 私有静态方法区加：
     `private static int ClampContextWindowTokens(int? value) => Math.Clamp(value ?? 0, 0, MaxContextWindowTokensLimit);`
4. `backend/framework/MudAdmin.Application/System/AiGovernance/SysAiModelCommands.cs`
   - `AddSysAiModelCommandHandler`：`body.ReasoningEffort, body.ReasoningOutput, contextWindowTokens: body.ContextWindowTokens`（注意 `Create` 既有实参为位置参数，最后两项确认形参名，直接位置传 `body.ContextWindowTokens` 或命名 `contextWindowTokens: body.ContextWindowTokens` 最稳）。
   - `UpdateSysAiModelCommandHandler`：`UpdateDetails(...)` 末尾追加 `contextWindowTokens: body.ContextWindowTokens`。
5. `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/AiGovernance/SysAiModelQueryHandlers.cs`
   第 93 行附近 VO 投影（grep `MaxContextMessages` 的所有投影点，预计 1~2 处）全部补 `ContextWindowTokens = entity.ContextWindowTokens,`。

### 3.3 会话实体、映射与仓储

1. `backend/framework/MudAdmin.Domain/AI/SysAiChatSession.cs`
   `SummarySeq` 后新增：
   ```csharp
   /// <summary>最近一轮拼装上下文分类 token 快照 JSON；重置上下文时清空</summary>
   public string? ContextBreakdownJson { get; set; }
   ```
2. `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/EntityMappings/SystemAiEntityMappings.cs`
   - `SysAiModel` 映射 `DailyTokenLimit`（Position 31）行后加：
     `a.Property(p => p.ContextWindowTokens).Name("context_window_tokens").IsNullable(false).Position(32);`
   - `SysAiChatSession` 映射 `IsAutomatedRun`（Position 24）行后加：
     `a.Property(p => p.ContextBreakdownJson).Name("context_breakdown_json").IsNullable(true).StringLength(-1).Position(25);`
3. `backend/framework/MudAdmin.Application/Ai/Ports/IAiChatSessionStore.cs`
   - `AiChatTurnWrite` 末尾：`bool IsAutomatedRun = false, string? ContextBreakdownJson = null`。
   - `AiChatUsageSnapshot`：移除二次审查确认无人消费的 `Citations`、`DroppedMessages`，调整为 `(RetainedMessages, Compacted, ContextBreakdownJson = null)`（`AiChatHistoryRow.CitationsJson` 同步移除）。
   - 检查 Application 内是否有针对 `AiChatTurnWrite` 的 FluentValidation 校验器；若有，补 `ContextBreakdownJson` 最大长度 2000 规则（无则不新增文件）。
4. `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/Repositories/Ai/AiChatSessionStore.cs`
   - `ResetContextAsync`（67~91 行）：`session.Summary = null;` 附近加 `session.ContextBreakdownJson = null;`（确认该方法用 `SetSource(session)` 落库；若是 `Set(s => ...)` 链式更新则补 `.Set(s => s.ContextBreakdownJson, (string?)null)`，以实际代码为准）。
   - `AppendTurnAsync`（109~187 行）：`SetSource(session)` 前加 `session.ContextBreakdownJson = write.ContextBreakdownJson;`。
   - `GetUsageSnapshotAsync`（475~500 行）：返回 `new AiChatUsageSnapshot(split.Kept, citations, droppedMessages > 0, droppedMessages, session.ContextBreakdownJson)`（确认局部变量名 `session` 与文件一致）。

### 3.4 分类计算器与轮次链路接线

**A. 新建 `backend/framework/MudAdmin.AI/Usage/AiContextBreakdownCalculator.cs`**

- `namespace MudAdmin.AI.Usage;` `internal static class AiContextBreakdownCalculator`
- 方法签名（纯静态、无 DI 依赖）：

```csharp
public static string BuildJson(
    IAiTokenCounter tokenCounter,
    string? instructions,
    IReadOnlyList<ChatMessage> messages,
    int knowledgeCount,
    int memoryCount,
    IReadOnlyList<AITool> tools,
    IReadOnlyList<string> toolKeys)
```

实现要点：

1. 用 `AiContextUsageCategoryKeys` 定义静态只读 `Order` 数组（6 键固定顺序）。
2. 工具遍历 `for (var i = 0; i < tools.Count; i++)`：当 `tools[i] is AIFunction fn` 时，`var key = i < toolKeys.Count ? toolKeys[i] : string.Empty;` 归类到 `mcp` / `skills` / `tools` 桶；序列化 `JsonSerializer.Serialize(new ToolSchemaProbe(fn.Name, fn.Description, fn.JsonSchema), JsonDefaults.Web)` 后 `tokenCounter.Count(...)` 累加（`ToolSchemaProbe` 用 `private sealed record` 或匿名类型 `new { name = fn.Name, description = fn.Description, parameters = fn.JsonSchema }`，匿名类型最简，避免多定义 DTO）。
3. 消息切分（防越界钳制）：
   - `var knowledgeEnd = Math.Clamp(knowledgeCount, 0, messages.Count);`
   - `var memoryEnd = Math.Clamp(knowledgeEnd + memoryCount, knowledgeEnd, messages.Count);`
   - `knowledgeTokens = SumTokens(messages, 0, memoryEnd)`（含知识与记忆两段）；`messagesTokens = SumTokens(messages, memoryEnd, messages.Count)`。
   - `SumTokens` 对区间内每条 `tokenCounter.Count(messages[i].Text)` 累加。
4. 组装固定顺序 6 项 `List<AiContextUsageCategory>`，`JsonSerializer.Serialize(list, JsonDefaults.Web)` 返回。

**B. `AiTurnToolsetBuilder.cs`（`MudAdmin.AI.Chat.Turns`）**

- `AiToolsetBuild` 改为 `internal sealed record AiToolsetBuild(IReadOnlyList<AITool> Tools, AiTurnAttemptScope Scope, IReadOnlyList<string> ToolKeys);`
- `BuildAsync` 内新增 `var toolKeys = new List<string>();`，在 `if (model.SupportsTools)` 内将 `tools.AddRange(...)` 改为 `foreach` 同步 `tools.Add(...)` 与 `toolKeys.Add(entry.ToolKey)`。
- 返回 `new AiToolsetBuild(tools, new AiTurnAttemptScope { ... }, toolKeys)`。

**C. `AiTurnModels.cs` / `AiTurnPlanner.cs`（`MudAdmin.AI.Chat.Turns`）**

- `AiTurnAttemptPlan` 末尾加 `string? ContextBreakdownJson = null`（`DegradedFrom = null` 之后）。
- `AiTurnPlanner` 主构造函数末尾加 `IAiTokenCounter tokenCounter`（共 8 参，符合 `G_AI_1`：无默认、非可空）。补 `using MudAdmin.AI.Usage;` 与 `Microsoft.Extensions.AI`（若需）。
- `BuildAttemptPlanAsync` 返回前计算：
  ```csharp
  var contextBreakdownJson = AiContextBreakdownCalculator.BuildJson(tokenCounter,
      resolution.Instructions, messages, preparation.KnowledgeContext.Count,
      preparation.MemoryContext.Count, toolset.Tools, toolset.ToolKeys);
  ```
  传入 `new AiTurnAttemptPlan(..., toolset.Scope, ContextBreakdownJson: contextBreakdownJson)`。

**D. `AiChatTurnRecorder.cs` / `AiTurnEngine.cs`（`MudAdmin.AI.Chat.Turns`）**

- `AiTurnAppend` 末尾加 `string? ContextBreakdownJson = null`（`IsAutomatedRun = false` 之后）。
- `AiChatTurnRecorder.AppendTurnAsync` 构造 `AiChatTurnWrite` 处加命名实参 `ContextBreakdownJson: append.ContextBreakdownJson`。
- `AiTurnEngine.AppendIfNeededAsync` 的 `new AiTurnAppend(...)` 末尾（`plan.Preparation.AutoRun is not null,` 之后）加 `plan.ContextBreakdownJson`。
- 自检不触碰 `G_AI_2`（`Chat/` 下无 `IServiceProvider` / `GetRequiredService`）、`G_AI_3`（无新增命令字面量、无 `BeginTurn(`）、`G_AI_4`（未新增 MAF Agent 类型，仅使用既有 `ChatMessage`/`AITool`）。

### 3.5 查询侧 `AiContextUsageProvider`

修改 `backend/framework/MudAdmin.AI/Usage/AiContextUsageProvider.cs`：

- 构造函数第 7 个参数：`IAiTokenCounter tokenCounter`（放在 `options` 之后或 `logger` 之前均可，同步改测试 `CreateProvider`）。补 `using System.Text.Json;`、`using MudAdmin.Infrastructure.Abstractions.Text;`（若仍需 `TokenCounter` 算 `SummaryTokens` 可改用 `tokenCounter.Count(summaryText)`，统一用 `tokenCounter.Count` 后删掉未用 using）。
- `maxMessages`/`maxTurns`/`maxChars` 计算保持不变（`GetUsageSnapshotAsync` 裁剪参数不变）。
- 计算逻辑：

```csharp
var summaryTokens = tokenCounter.Count(summaryText);
var breakdown = TryReadBreakdown(snapshot.ContextBreakdownJson);
int usedTokens;
if (breakdown is not null)
{
    usedTokens = breakdown.Sum(item => item.Tokens);
}
else
{
    var retainedText = string.Concat(snapshot.RetainedMessages.Select(message => message.Content));
    usedTokens = tokenCounter.Count(retainedText) + summaryTokens;
}
var budgetTokens = model is { ContextWindowTokens: > 0 }
    ? model.ContextWindowTokens
    : tokenCounter.CharsToTokens(maxChars);
var percent = budgetTokens > 0 ? Math.Clamp((double)usedTokens / budgetTokens, 0, 1) : 0;
return new AiContextUsage(usedTokens, budgetTokens, Math.Round(percent, 4),
    snapshot.Compacted, summaryTokens, (snapshot.RetainedMessages.Count + 1) / 2,
    snapshot.RetainedMessages.Count, breakdown);
```

- `TryReadBreakdown(string? json)`：
  - 空白返回 `null`；`JsonSerializer.Deserialize<List<AiContextUsageCategory>>(json, JsonDefaults.Web)`，`catch (JsonException)` 返回 `null`。
  - 防御性清洗：非空数组时按 6 个合法 key 过滤未知项、合并重复 key 或忽略重复（取每个合法 key 首次出现值，`Tokens` 负值钳 0），仅当至少含 1 个已知 key 时返回固定顺序列表，否则返回 `null`（回退口径）。长度 >2000 直接返回 `null`。

### 3.6 契约基线与需求基线文档

1. OpenAPI：运行
   `MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests --filter "FullyQualifiedName~OpenApi"`（若过滤器未命中则用对应契约快照测试类名，先 `grep` 测试方法确认）。
   更新后 `git diff backend/tests/MudAdmin.ContractTests/Baselines/` 人工核查：只新增 `contextWindowTokens`、`breakdown` 与 `AiContextUsageCategory` schema，删除/改名零出现；`permissions.baseline.json` 不变。
2. `docs/需求说明-05-AI.md` 同次更新：
   - FR-2.11：改写为统一 token 口径、`ContextWindowTokens` 优先与 `CharsToTokens` 回退、6 分类快照落 `context_breakdown_json` 并在重置清空、`breakdown` 为空时的回退规则。
   - FR-5.2：模型配置补充「上下文窗口 Token（`context_window_tokens`，0 表示按会话预算折算）」区别于「最大上下文消息数」；PC 输入区上下文指示补充「点击弹出上下文用量明细面板」。
   - FR-8.9（或移动端上下文用量对应 FR 条目，实施时 grep 定位准确编号）：移动端底部抽屉补充多色堆叠条与 6 分类明细。

## 4. 前端详细实现方案

### 4.1 契约与共享纯函数

1. `frontend/packages/contracts/src/ai/index.ts`
   - 新增导出：
     ```ts
     export interface AiContextUsageCategory {
       key: string;
       tokens: number;
     }
     ```
   - `AiContextUsage` 增加 `/** 最近一次落库轮次的分类 token 估算；首轮完成前为 null */ breakdown?: AiContextUsageCategory[] | null;`，并把 `budgetTokens` 注释改为「token 预算（模型窗口 token 或字符预算折算上界）」。
2. `frontend/packages/core/src/ai/context-usage.ts`（新建）+ 在 `frontend/packages/core/src/ai/index.ts` 导出（先确认 `./ai` 子路径导出指向 `index.ts`）：
   - `export const CONTEXT_USAGE_CATEGORY_ORDER = ['systemPrompt', 'knowledge', 'tools', 'mcp', 'skills', 'messages'] as const;`
   - `export const CONTEXT_USAGE_CATEGORY_COLORS: Record<string, string>`：
     `systemPrompt: '#3b82f6'`（蓝）、`knowledge: '#8b5cf6'`（紫）、`tools: '#22c55e'`（绿）、`mcp: '#06b6d4'`（青）、`skills: '#f59e0b'`（琥珀）、`messages: '#f97316'`（橙）。
   - `formatCompactTokens(tokens: number): string`：
     - 非有限数或 `<= 0` 返回 `'0'`；`< 1000` 返回 `String(Math.round(tokens))`；
     - `< 1_000_000` 返回 `formatUnit(tokens / 1000, 'K')`；否则 `formatUnit(tokens / 1_000_000, 'M')`；
     - `formatUnit` 用 `Number(value.toFixed(2)).toString()` 去尾零（如 `1.00`→`1`、`4.15`→`4.15`、`69.30`→`69.3`）。
   - `resolveContextUsageSegments(breakdown?: AiContextUsageCategory[] | null): { key: string; tokens: number; color: string; ratio: number }[]`（只返回过滤排序后的条目，`ratio` 不在纯函数内算预算占比或提供 `resolveStackedPercents(segments, budgetTokens)`：宽度分母取 `Math.max(budgetTokens, sumTokens, 1)` 且各段宽度 `tokens / denom * 100`，保证堆叠总宽不超 100%）。
   - 新建 `frontend/packages/core/src/ai/__tests__/context-usage.test.ts`（先 ls `packages/core/src/ai` 确认测试放置目录与现有命名风格）。

### 4.2 PC 端 `@mud/ai`（admin / home 同时生效）

1. `frontend/packages/ai/src/views/components/chat-context-usage.vue` 重写：
   - `<script setup lang="ts">`：
     - `import { Popover } from 'antdv-next';`
     - `import { formatCompactTokens, resolveContextUsageSegments, ... } from '@mud/core/ai';`（按 `@mud/ai` 现有从 `@mud/core` 导入的路径习惯，先 grep `from '@mud/core` 在包内的写法；若包内已依赖 `@mud/core` 直接用）。
     - props：`defineProps<{ usage: AiContextUsage }>()`；`const open = ref(false);`
     - `const categories = computed(() => resolveContextUsageSegments(props.usage.breakdown));`
     - `const labels: Record<string, string>`（中文标签：`系统提示词` / `知识与记忆` / `工具及子智能体` / `连接器及 MCP` / `技能` / `对话消息`；若包内 `check:i18n` 要求 i18n 则走包内现有 i18n 机制，实施时检查 `packages/ai` 其它组件写法）。
     - `const percentText = computed(() => Math.round(props.usage.percent * 100));`
     - `const barTotal = computed(() => Math.max(props.usage.budgetTokens, props.usage.usedTokens, 1));`（堆叠宽度 `item.tokens / barTotal * 100`；若无明细，显示单色 `bg-primary` 进度条宽度 `percentText`）。
   - `<template>`：
     `<Popover v-model:open="open" trigger="click" placement="topLeft" :width="320">`
     - 默认插槽：原触发器 `<span>`（加 `cursor-pointer` 与 `role="button"`，内部保留 `上下文 xx%`、迷你条、`已压缩`）。
     - `#content` 插槽：内层 `div.flex.flex-col.gap-3.p-1`：
       - 顶部行：`上下文用量` 标题 + 右侧大号百分比；下一行 `已使用 {{ formatCompactTokens(usage.usedTokens) }} / {{ formatCompactTokens(usage.budgetTokens) }}`（`text-muted-foreground`）。
       - 堆叠条：`div.bg-muted.flex.h-2.w-full.overflow-hidden.rounded-full` → 分段 `<span v-for="item in categories" :key="item.key" :style="{ width: ..., backgroundColor: item.color }" />`；无分类时放单色占位段。
       - 图例列表：`categories` 非空时 `v-for` 渲染行（左侧 8px 色点圆 + 中文标签，右侧 `~{{ formatCompactTokens(item.tokens) }}`）。
       - `v-else`：一行提示「完成本轮对话后展示分类构成明细」。
       - 底部脚注：`usage.compacted` 时显示「历史已压缩，摘要约 {{ usage.summaryTokens }} tokens」+ 一行 `text-muted-foreground text-xs`「按本轮拼装估算，不含工具中间返回与图片视觉 token」。
2. `frontend/packages/ai/src/views/ai-dialog.vue:367`：
   改为 `<ChatContextUsage v-if="contextUsage && sessionId" :usage="contextUsage" />`。
3. 检查 `packages/ai/src` 内是否有引用旧 props 的测试或其它页面（前面 grep 仅 `ai-dialog.vue` 一处），为新组件编写或补充测试文件（mock antdv `Popover` 为简单同时渲染插槽或受控 `open` 组件以便单测断言面板内容，参考 `chat-message-item.test.ts` 的 mock 模式）。
4. 预算检查：`chat-context-usage.vue` 重写后约 120~150 行，远低于子组件 500 行 / script 250 行预算；若受控目录要求登记 `component-budgets.json` 则按脚本输出处理。

### 4.3 移动端 APP

1. `frontend/app/src/views/ai/components/AiChatUsageSheet.vue`：
   - 保留 4 个现有 props（`modelValue`, `percent`, `remainPercent`, `usage`）与 `MudSheet` 结构。
   - `script setup` 引入 `formatCompactTokens`、`resolveContextUsageSegments`（从 `@mud/core/ai` 导入，确认 `app/package.json` 已依赖 `@mud/core` —— 前面已知 APP 走 `@mud/core`，核对 `package.json`）；用 `computed` 得到分类数组与每段宽度（内联 `style` 仅绑定宽度 `%` 与背景色 hex）。
   - 模板 `v-if="usage"` 块内：
     - 顶部新增摘要卡：大号 `{{ percent }}%` + `已使用 {{ formatCompactTokens(usage.usedTokens) }} / {{ formatCompactTokens(usage.budgetTokens) }}`。
     - 多色堆叠条 `<div class="ai-usage-stack">`（`v-if="usage"` 始终显示：有分类画分段，无分类画一段 `width: percent%` 主色兜底）。
     - 分类列表 `<ul v-if="categories.length" class="ai-usage-cats">`：每行 `<li>` 色点 `<span class="ai-usage-cat__dot" :style="{ backgroundColor: item.color }">` + 标签 + `~{{ formatCompactTokens(item.tokens) }}`；无分类时显示 `breakdownPending` 提示文案。
     - 更新 `budgetLimit` 行展示为 `预算上限 ~{{ formatCompactTokens(usage.budgetTokens) }} tokens`（i18n 文案同步去掉「字符」字样），保留 `compacted` 与 `percent >= 95` 警示，底部加一行估算口径小字 `estimateHint`。
   - APP 模板禁 Tailwind、禁新增硬编码中文（全部 `$t('pages.app.ai.usage.xxx')`）。
2. `frontend/app/src/views/ai/ai-chat.css` 在 `.ai-usage-detail` 规则组后追加 `.ai-usage-summary` / `.ai-usage-stack` / `.ai-usage-stack__seg` / `.ai-usage-cats` / `.ai-usage-cat` / `.ai-usage-cat__dot` / `.ai-usage-cat__tokens` / `.ai-usage-meta` 样式，全部使用 `var(--mud-color-*)` / `var(--mud-space-*)` / `var(--mud-font-size-*)` / `var(--mud-radius-*)` token。
3. i18n 文件 `frontend/packages/foundation/src/i18n/langs/zh-CN/pages/app/ai.json` 与 `en-US/pages/app/ai.json` 的 `usage` 对象：
   - 更新 `budgetLimit`（去掉「字符/characters」表述）。
   - 新增键（中英文键集合严格一致）：
     - `used`（直接替换原旧口径的 `used` 键）: `"已使用 {used} / {budget}"` / `"Used {used} / {budget}"`
     - `breakdownPending`: `"完成本轮对话后展示分类明细"` / `"Category details appear after this turn completes"`
     - `estimateHint`: `"按本轮拼装估算，不含工具中间返回与图片视觉 token"` / `"Estimated from assembled prompt; excludes tool loop outputs and image visual tokens"`
     - `catSystemPrompt`（系统提示词 / System prompt）、`catKnowledge`（知识与记忆 / Knowledge & memory）、`catTools`（工具及子智能体 / Tools & sub-agents）、`catMcp`（连接器及 MCP / Connectors & MCP）、`catSkills`（技能 / Skills）、`catMessages`（对话消息 / Messages）。

### 4.4 管理端模型表单

1. `frontend/admin/src/api/ai/model/model.d.ts`
   `AiModel` 接口 `maxContextMessages?: number;` 后加 `contextWindowTokens?: number;`（带中文注释）；grep 同文件内保存请求 DTO（若有独立 `AiModelSaveReq` 之类接口）同步补字段。
2. `frontend/admin/src/views/ai/model/model.ts`
   `createAiModelFormValues()` 内 `maxContextMessages: 0,` 后加 `contextWindowTokens: 0,`；检查 `AiModelFormValues` 类型别名是否 `AiModel` 派生（若是派生自动获得字段，否则在显式接口补字段）。
3. `frontend/admin/src/views/ai/model/components/ModelRuntimeSection.vue`
   在 `name="maxContextMessages"` 的 `FormItem` 后插入：

```vue
<FormItem
  v-if="ctx.isChat"
  :tooltip="$t('pages.ai.model.contextWindowTokensHint')"
  :label="$t('pages.ai.model.contextWindowTokensLabel')"
  name="contextWindowTokens"
>
  <InputNumber
    v-model:value="ctx.form.contextWindowTokens"
    class="w-full"
    :max="10000000"
    :min="0"
  />
</FormItem>
```

4. 找到 `contextMessagesLabel` / `contextMessagesHint` 所在的 i18n JSON（zh-CN 与 en-US 两份，预计 `frontend/packages/foundation/src/i18n/langs/zh-CN/pages/ai/model.json` 或 admin 本地语言包，grep 定位），新增 `contextWindowTokensLabel`（上下文窗口 Token / Context window tokens）与 `contextWindowTokensHint`（`0 表示未配置，按会话预算折算；配置后按模型窗口计算上下文占比` / 对应英文），保证两份 key 一致。
5. 检查 `ModelRuntimeSection.vue` 及模型抽屉 `form` 重置/回填是否用 `Object.assign` 或显式字段映射：grep `maxContextMessages` 于 `frontend/admin/src/views/ai/model/` 下所有文件，凡是显式列字段回填的地方都补 `contextWindowTokens`（后端未返回时默认 `0`）。

## 5. 测试矩阵与门禁清单

| 层 | 测试/门禁 | 验证点 |
| --- | --- | --- |
| 后端单测 | `AiContextBreakdownCalculatorTests`（新增） | 6 键固定顺序；`mcp:` / `skill:` / `skill:read-resource` / `agent:` / `builtin:` 归类；消息分段含摘要与附件文本且不计图片字节；空列表返回 6 项 0 |
| 后端单测 | `AiContextUsageProviderTests`（更新+新增） | 有快照：`UsedTokens`=分类之和、`BudgetTokens` 优先 `ContextWindowTokens`、`Breakdown` 非空；窗口为 0：预算 `CharsToTokens(maxChars)`；无快照/坏 JSON：回退且不含引用片段、`Breakdown` 为 null；超 100% 截断为 1 |
| 后端单测 | `SysAiModel` 测试 + 仓储/映射测试 | `ContextWindowTokens` 边界钳制与 Update 更新；新列映射启动校验（ArchTests / 映射测试） |
| 后端架构与契约 | `dotnet build MudAdmin.slnx` → `dotnet test tests/MudAdmin.ArchTests` → `dotnet test tests/MudAdmin.UnitTests` → `dotnet test tests/MudAdmin.ContractTests`（先用 `MUDADMIN_CONTRACT_UPDATE=1` 更新基线并审查 diff） | `G_AI_1`~`G_AI_5`、注释门禁、JSON 门禁、显式映射、OpenAPI 纯新增、权限基线不变 |
| 前端单测 | `@mud/core` `context-usage.test.ts` | 紧凑格式化各数量级、未知 key/0 值过滤、顺序与堆叠宽度归一 |
| 前端单测 | `@mud/ai` 新增 `chat-context-usage` 测试；按需调整 `ai-dialog` 测试 | Popover 内容含百分比、已用/预算、色点图例；无快照提示文案 |
| 前端单测 | `app` `AiChatUsageSheet.test.ts`（读取后更新） | 抽屉内堆叠条、6 类标签文案、紧凑数值、≥95% 警示仍通过 |
| 前端门禁 | 改动包 `vitest`、`vue-tsc`、eslint/stylelint/prettier；`frontend/` 下 node 跑 `check-boundaries`、`check-duplicates`、`check-component-budgets`、`check-i18n`、`check-i18n-namespaces`、`check-api-drift` | 全绿、无新增警告/超限 |
| 浏览器实测 | 临时 Vite 构建 + Chromium `evaluateScript` | PC Popover 打开及分类渲染；APP Sheet 打开及堆叠条渲染；完成后清理临时产物 |

## 6. 分阶段实施计划

1. **阶段 1：后端全链路** — 契约 DTO 与键常量、模型 `ContextWindowTokens` 全链路（领域/映射/命令/查询 VO/描述符/管理端 VO 投影）、会话快照字段与仓储读写/重置清空、分类计算器、工具集 `ToolKeys` 与计划/引擎/记录器接线、用量提供器统一口径、单测编写并跑绿后端测试与 ArchTests、更新 OpenAPI 基线并复核 diff。
2. **阶段 2：前端三端与管理端表单** — `@mud/contracts` 类型、`@mud/core/ai` 格式化与分段纯函数及单测、PC `ChatContextUsage` Popover 改造与 `ai-dialog` 绑定更新及单测、APP `AiChatUsageSheet` 增强与 `ai-chat.css` 与双语 i18n、admin 模型表单字段/类型/i18n；同步更新 `docs/需求说明-05-AI.md`。
3. **阶段 3：全量门禁、浏览器实测与验收归档** — 前端 vitest/vue-tsc/lint/预算/i18n/边界/API drift 检查全绿，内置 Chromium 实测 PC Popover 与 APP Sheet，清理临时文件，将验收结果追加到本 PRD 文档末尾「实施与验收记录」章节。代码改动交由用户自行提交（代理不执行 git commit）。

## 7. 实施与验收记录

实施日期：2026-12-23，三阶段全部完成，未执行任何 `git commit`。

### 7.1 已落地改动

- **后端**
  - 契约：`MudAdmin.Api.Contracts/Ai/AiContextUsageDtos.cs` 新增 `AiContextUsageCategoryKeys` 6 键常量与 `AiContextUsageCategory(string Key, int Tokens)`；`AiContextUsage` 尾部追加可选 `Breakdown`；`SysAiModelBo` / `SysAiModelVo` 增加 `ContextWindowTokens`。
  - 模型窗口：`SysAiModel.ContextWindowTokens`（0–10,000,000 钳制，`UpdateDetails` 非空才覆盖）+ `EntityMappings`（`context_window_tokens` 列）+ `AiModelDescriptor.ContextWindowTokens` + 命令处理器与查询投影接线。
  - 会话快照：`SysAiChatSession.ContextBreakdownJson`（`context_breakdown_json` 可空长文本列）+ `AiChatTurnWrite` / `AiChatUsageSnapshot` 携带字段；仓储 `AppendTurnAsync` 写入、`ResetContextAsync` 清空，SQLite 仓储测试实测落库与清空生效。
  - 计算与口径：新增 `MudAdmin.AI/Usage/AiContextBreakdownCalculator.cs`（`IAiTokenCounter` 计数、`JsonDefaults.Web` 序列化、`mcp:` / `skill:` 前缀分桶、消息 `[0, knowledge+memory)` 归 `knowledge` 其余归 `messages`、工具 JSON Schema 计数；解析时限制 2000 字符、合并重复键、负值归零、过滤未知键并按固定 6 键顺序输出）；`AiToolsetBuild` 同步产出 `ToolKeys`；`AiTurnPlanner` 注入 `IAiTokenCounter` 生成快照（未改 `AiTurnEngine` 构造函数，符合 G_AI_1）；`AiContextUsageProvider` 统一 token 预算与分子口径并附 `Breakdown`。
- **前端**
  - `@mud/contracts/ai` 同步 `AiContextUsageCategory` 与 `breakdown`；`@mud/core/ai` 新增 `context-usage.ts`（`formatCompactTokens`、`resolveContextUsageSegments`、6 分类固定顺序与配色）并经 barrel 导出。
  - PC：`packages/ai/src/views/components/chat-context-usage.vue` 改为 antdv-next 点击 `Popover`（宽 320），含百分比、`已使用 X / Y`、多色堆叠条（无快照单色回退）、非零分类色点图例行、压缩摘要与估算口径脚注；`ai-dialog.vue` 绑定同步。
  - APP：`app/src/views/ai/components/AiChatUsageSheet.vue` 复用原抽屉，新增摘要头、堆叠条、色点分类明细（全量走 `pages.app.ai.usage.*` i18n，双语词条已同步）、待生成提示与估算口径脚注；`ai-chat.css` 新增 `.ai-usage-*` 样式且全部使用 `--mud-*` 变量，无 Tailwind 原子类。
  - 管理端：模型表单「运行参数」区新增 `contextWindowTokens` 表单项（0–10,000,000）及类型、默认值、双语 i18n。
  - 基线文档：`docs/需求说明-05-AI.md` FR-2.11、FR-5.2、FR-8.9 已同步新口径与交互细则。

### 7.2 门禁与验收结果（全部实测通过）

| 项目 | 结果 |
| --- | --- |
| `dotnet build MudAdmin.slnx`（net10.0） | 成功，0 错误（仅既有基线 warning） |
| `ArchTests`（net10.0） | 288 通过 / 0 失败（含 G_AI_1 构造参数、注释门禁、JSON、显式映射门禁） |
| `UnitTests`（net10.0 全量） | 3175 通过 / 0 失败 / 2 环境依赖显式跳过 |
| `ContractTests`（net10.0 全量，基线已更新并审查） | 180 通过 / 0 失败；OpenAPI diff 纯新增 `breakdown`、`AiContextUsageCategory` 与模型 `contextWindowTokens`，权限基线未变 |
| 前端 `vue-tsc --noEmit --skipLibCheck` | `packages/contracts`、`packages/core`、`packages/ai`、`app`、`admin` 5 包全部通过 |
| 前端 `vitest` | `core` 全量 301 通过；`@mud/ai` 全量 176 通过；`app` AI 目录 150 通过（含 `AiChatUsageSheet` 3 用例）；`admin` 模型目录 54 通过 |
| 前端 ESLint / Stylelint / Prettier（改动文件） | 0 error（测试 mock 仅既有 4 个 warning，与基线一致），Prettier 与 Stylelint 全通过 |
| `frontend/scripts/check-*.mjs` 10 项检查 | boundaries、duplicates、api-drift、permissions、secrets、i18n、i18n-namespaces、component-budgets、dict-hardcode、dict-registry 全部 exit 0；门禁脚本自测抽样 24 用例全过 |
| 内置 Chromium 实测（临时 Vite 构建 + `evaluateScript`） | PC Popover 点击打开：5 个非零分段宽度/颜色正确（`1.38%` `#3b82f6` 等）、5 行图例与紧凑数值 `已使用 69.3K / 300K`、压缩与口径脚注完整；APP Sheet 同时渲染 5 段堆叠条与中文 i18n 图例；控制台 0 error；临时标签页已关闭、静态服务已停止、临时文件已删除 |

### 7.3 遗留说明

- 无阻塞遗留项。`breakdown` 为 `null` 仅限运行时态（首轮尚未落库、手动重置上下文后、快照字段缺失或解析失败），按设计展示单色进度条与待生成提示；模型未配置 `context_window_tokens` 时预算按 `CharsToTokens(maxChars)` 折算并在面板标注口径。

## 8. 二次验收、代码审查与修复记录

实施与首轮验收后由用户合入主干，随后按「全链路验证、代码审查、直接修复，项目未发布不保留老数据兼容或过渡方案」的约束做二次审查与修复（本节改动同样未执行 git commit）。

### 8.1 全链路核对结论

- **文档与任务完成度**：后端 `ContextWindowTokens` 模型配置、会话 `ContextBreakdownJson` 快照落库/重置清空、分类计算器、用量提供器统一 token 口径与 OpenAPI 基线均已落地；PC `AiDialog` → `ChatContextUsage` Popover、APP `AiChatUsageSheet`、管理端模型表单 `contextWindowTokens`（0–10,000,000，仅对话模型展示）与双语 i18n 均已生效。
- **PC 入口覆盖完整性**：管理端助手、智能体预览弹窗、知识库检索验证面板、业务端对话、知识库浏览抽屉 5 处对话面全部复用 `AiDialog`，均走同一 `ChatContextUsage` 弹层，无残留旧版自绘用量指示器。
- **拼装口径核实无误**：`BuildTurnMessages` 消息顺序为 knowledge → memory → summary → history → user，`AiContextBreakdownCalculator` 以 `[0, knowledge+memory)` 归 `knowledge`、其余归 `messages` 与拼装顺序一致；`Instructions` 经 `ChatOptions.Instructions` 单独下发、不计入 `messages`，只在 `systemPrompt` 计一次，不存在重复计数。
- **约束适配未发布前提**：删除上一轮为「老数据」措辞预留的表述，需求基线 FR-2.11 与本文统一为「首轮落库前或快照缺失时 `breakdown` 为 `null`」，不保留任何旧口径字段或过渡映射。

### 8.2 四视角审查发现与已修复问题

#### 产品经理视角
1. **PC / APP 待生成提示文案不一致**：PC 原为「本轮对话后展示分类明细」，APP 为「完成本轮对话后展示分类明细」→ PC 统一为「完成本轮对话后展示分类明细」。
2. **PC 弹层触发器键盘不可操作**：`role="button"` 的 span 仅有点击事件 → 补充 `Enter` / `Space` 切换 Popover 的键盘处理。

#### 系统架构师视角
3. **工具分类前缀硬编码重复**：`AiContextBreakdownCalculator` 私有定义 `"mcp:"` / `"skill:"`，与 `AiToolKeys.Mcp` / `AiToolKeys.Skill` 拼接字面量各自维护 → 在 `AiToolKeys` 新增 `McpKeyPrefix`、`SkillKeyPrefix` 常量并同时供生成与分类解析引用（含 `skill:read-resource` 亦归 `skills`，口径一致）。
4. **barrel 导出冗余**：`@mud/core/ai` 额外导出 `CONTEXT_USAGE_CATEGORY_ORDER` 与 `CONTEXT_USAGE_CATEGORY_COLORS`，外部无消费方且把配色常量固化为公共契约 → 收回为 `context-usage.ts` 模块私有常量，barrel 仅保留 `ContextUsageSegment` 类型与 `formatCompactTokens`、`resolveContextUsageSegments`。
5. **i18n 冗余词条**：上一轮保留的 `usage.used`（旧字符口径文案）已无引用，新文案却另起 `usage.usedCompact` → 删除旧 `used`、将 `usedCompact` 改名回 `used` 并同步中英文语言包与 `AiChatUsageSheet.vue`，无过渡键残留。

#### 高级程序员视角
6. **【真实缺陷】`loadContextUsage` 竞态覆盖（`packages/core/src/ai/chat.ts`）**：原实现无请求序号与会话校验，切换会话/作用域/智能体/重置后，在途请求迟到返回会重新写入已清空的 `contextUsage` 或覆盖新会话结果；同一会话并发加载时旧请求的成功或失败（失败分支会置 `null`）也会覆盖新结果 → 引入单调递增 `contextUsageRequestSeq` 与 `clearContextUsage()`（`resetLocal` / `openSession` / `switchScope` / `switchAgent` 统一走它递增序号并清空），`loadContextUsage` 仅在校验 `seq === contextUsageRequestSeq && sessionId.value === targetSessionId` 时写入成功值或清空失败值。
7. **快照与仓储死代码**：`AiChatUsageSnapshot.Citations`、`AiChatUsageSnapshot.DroppedMessages` 自移除引用 token 计费后无任何消费方，但 `GetUsageSnapshotAsync` 仍为 `Citations` 逐行反序列化 `citations_json` 并多查/多算 `DroppedMessages` → 删除两个 record 字段与反序列化逻辑，`AiChatHistoryRow` 移除未使用的 `CitationsJson` 属性及投影列，`LoadRecentTurnsAsync` 直接复用保留消息列表计算压缩标记。
8. **过时注释**：`use-ai-runtime.ts` 用量注释仍写「字符预算口径」→ 改为 token 预算口径说明（`usageRemainPercent = 100 - round(percent*100)` 与后端 token 占比一致，逻辑本身无需改）。

#### QA 视角（补充回归用例）
- `use-ai-chat.test.ts` 新增 2 个竞态回归用例：① 切换会话后旧会话迟到的用量响应不得覆盖新会话结果；② 同一会话并发加载时旧序号请求的迟到成功或迟到失败（reject）均不得覆盖新结果。`beforeEach` 同步对 `api.contextUsage` mock 做 `mockReset()` 避免跨用例调用残留。
- `context-usage.test.ts` 更新桶导出收窄后的导入，新增反向乱序 6 分类输入校验固定排序及「总和超预算时按总和归一避免堆叠条溢出」断言。
- 后端同步更新 `AiContextUsageProviderTests`、`AiTests` 仓储 fake 与 `AiContextBudgetPlannerTests` 的 3 参快照 / 4 参历史行构造。

### 8.3 审查确认的非缺陷边界（不改代码）

- **工具多轮中间返回、图片视觉 token 未计入初始快照**：快照描述的是「本轮拼装时」发给模型的上下文构成，工具循环后续追加消息不在快照内；面板脚注已明示「不含工具中间返回与图片视觉 token」，属于既定口径而非漏算。
- **引用片段（Citations）不计入分子**：引用仅用于前端展示与溯源，不进入模型消息正文，不计费符合拼装事实。
- **`ContextBreakdownJson` 列长**：实体映射 `StringLength(-1)` 而读取侧限制 2000 字符，写入端固定 6 项键值对（约 300–400 字符）永远不会触达上限，无需收紧列定义。

### 8.4 修复后复验结果（全部实测）

| 项目 | 结果 |
| --- | --- |
| 后端 `ArchTests`（net10.0） | 288 通过 / 0 失败（含注释门禁、JSON、命名等架构约束） |
| 后端 `UnitTests`（net10.0 全量） | 3176 通过 / 0 失败 / 2 环境依赖显式跳过（首次跑发现 `AiContextBudgetPlannerTests` 旧构造未同步，已修复后复跑通过） |
| 后端 `ContractTests`（net10.0 全量） | 180 通过 / 0 失败（接口签名未变，无需更新基线） |
| 后端 `IntegrationTests`（`Category=Component`，net10.0） | 645 通过 / 0 失败 / 2 显式跳过（同时验证 `AiChatSessionStore` 仓储改动编译与落库行为） |
| 前端 `vue-tsc --noEmit --skipLibCheck` | `packages/core`、`packages/ai`、`app` 全部通过（测试 Promise 泛型已显式标注） |
| 前端 `vitest` | `packages/core` 全量 303 通过；`packages/ai` 组件用例通过；`app` `src/views/ai` 全量 150 通过；`foundation` 全量 164 通过（验证 i18n 词条 parity） |
| ESLint / Prettier / Stylelint（本轮改动文件） | 全部 clean |
| `frontend/scripts/check-*.mjs` 10 项 workspace 门禁 | 10/10 全部通过（含边界、重复代码、API drift、i18n、组件预算） |
