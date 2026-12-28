# MudAdmin.AI 代码审查与重构方案

> 审查对象：`backend/framework/MudAdmin.AI`（143 个源文件、约 24,543 行，不含 bin/obj）
> 审查视角：高级程序员 / 系统架构师，聚焦「上帝类、模块化幻象、无架构意识、代码膨胀、架构腐化」
> 事实基线：所有结论均以源码行号为依据，量化口径见文末「附录 A」
> 结论定级：`P0` 阻断交付 / `P1` 高优先 / `P2` 中优先

> **评审状态（已复核）**：四视角评审已完成，事实基线与源码一致，方案总体方向正确、可作为实施依据；
> 但有 4 处需在实施中修订（先补测试、门禁语义加固、终态结果对象承载收尾状态、请求 record 仅限内部方法）。
> 详见文末「附录 B：多维评审结论与实施修订」。

---

## 0. 总体结论

该程序集分层目录（`Chat/Turns`、`Tools/Sources`、`Retrieval`、`Orchestration`、`Quota`、`Middleware`…）的**宏观切分是合理的**，多数类职责单一（如 `AiClaimFilter`、`AiQuotaResolver` 结构清晰、可作正例）。问题高度集中在两处：

1. **对话主链路**：`AiTurnEngine`（含 `partial` 拆分）成为事实上的上帝类，把配额、用量、落库、Push、引用绑定、推荐、合成、降级、掩码、指标、中间件收尾全部塞进一条状态机主流程。
2. **AI 工具服务**：`RetrievalToolSource`、`SchedulingAiToolService`、`WorkflowAiToolService` 三处重复「参数校验 + JSON 信封 + 错误翻译 + 预算截断」职责，靠长参数传递、复制粘贴扩张。

更严重的是，**架构门禁已对这些问题让路**：`AiChatArchitectureTests` 把 Turns 依赖上限从 10 抬到 11（`backend/tests/MudAdmin.ArchTests/Ai/AiChatArchitectureTests.cs:27`），而 `GodClassArchitectureTests` 的预算清单**不含 `framework/MudAdmin.AI`**，导致本程序集成为全仓唯一没有行数/方法数预算约束的重灾区——这正是「架构腐化」的判定依据。

| 维度 | 代表性违规 | 定级 |
| --- | --- | --- |
| 上帝类 | `AiTurnEngine` 1484 行 / 97 个 `if` / 28 方法 / 11 依赖 | P0 |
| 上帝类 | `RetrievalToolSource` 834 行 / `ReadChunkAsync` 245 行 | P1 |
| 模块化幻象 | `AiTurnEngine.cs` + `.Closure.cs` 同一 `partial` 类仅搬不改 | P1 |
| 无架构意识 | `SearchAsync` 10 参、`AiTurnAttemptScope` 20 属性「上帝状态袋」 | P1 |
| 代码膨胀 | `ExecuteStreamAsync` 6 处终帧收尾复制粘贴、10 层嵌套 | P0 |
| 架构腐化 | 门禁上限被抬升 / GodClass 不覆盖 MudAdmin.AI | P0 |

---

## 1. 上帝类：职责过载

### 1.1 `AiTurnEngine` —— P0（最严重）

**事实**

- 物理规模：`Chat/Turns/AiTurnEngine.cs` 1268 行 + `AiTurnEngine.Closure.cs` 216 行 = **1484 行**；文件内 `if/else if` 计数 **97**，方法 28 个，最大缩进 40 空格（约 **10 层嵌套**）（附录 A）。
- 两个巨型方法：
  - `ExecuteNonStreamAsync`：`AiTurnEngine.cs:99`–`403`，约 **305 行**。
  - `ExecuteStreamAsync`：`AiTurnEngine.cs:405`–`984`，约 **580 行**。
- 构造依赖 11 个（`AiTurnEngine.cs:29`–`40`）：`planner, runner, fallbackResolver, ledger, usageWriter, recorder, finalizer, idGenerator, timeProvider, logger, middlewarePipeline`，恰好顶满门禁上限 11。
- 单一流程内同时编排：配额预扣/结算（`ledger`）、用量落库（`usageWriter`）、轮次落库（`recorder`）、Push 心跳/纠偏/停止（`AiTurnEngine.cs:192`–`376`）、引用绑定、推荐、终答合成、模型降级重投（`AiTurnEngine.cs:253`–`281`）、掩码、指标埋点、中间件 AfterAgent 收尾。

**判断**：这是「一条方法承载整轮对话的全部横切关注点」的典型架构缺陷，而非单纯行数过多。任何一个关注点（如 Push 停止语义、降级重投）变更都要改动这条巨型状态机，违反单一职责与开闭原则。

**根因**：`IAiTurnPlanner`、`IAiResponseFinalizer` 等虽已抽出，但**「尝试循环 + 终帧收尾」这一控制流骨架没有被对象化**，只能留在引擎里，于是所有协作对象的调用顺序、异常兜底、配额结算都被迫在引擎内联。

**解决方案**：把「状态机骨架」从「关注点实现」中剥离，拆成 5 个协作对象（均置于 `Chat/Turns/`）：

| 新类 | 职责 | 从引擎迁出的代码 |
| --- | --- | --- |
| `AiTurnAttemptLoop`（非流式） | 单轮尝试循环：降级重投、严格无命中判定、停止判定 | `AiTurnEngine.cs:192`–`348` |
| `AiTurnStreamPump`（流式） | 事件消费 switch、工具帧组装、usage 累加 | `AiTurnEngine.cs:658`–`767` |
| `AiTurnFinalizer`（终帧结算） | 引理绑定→掩码→落库→用量→推荐→AfterAgent→BuildReply→OnCompleted 的**统一终帧管道** | 6 处重复收尾（见 §4.1） |
| `AiTurnQuotaSettlement` | 预扣/提交/归还 + `finally` 结算 | `AiTurnEngine.cs:378`–`402`、`945`–`983` |
| `AiTurnPushCoordinator` | Push 句柄绑定/心跳/纠偏消费/分级停止 | `AiTurnEngine.cs:1175`–`1241` |

拆分后引擎仅保留 `RunAsync/RunStreamAsync/InvokeAsync/ExecuteNonStreamAsync/ExecuteStreamAsync` 的**流程编排**，构造依赖应回落到 ≤ 5。**注意**：拆分必须保持行为等价，`AiTurnEngine` 的 11 依赖是「拆完后能否降到 5」的验收标尺，但**禁止**为了过门禁再把上限往上抬（见 §5.1）。

### 1.2 `RetrievalToolSource` —— P1

**事实**

- `Tools/Sources/RetrievalToolSource.cs` **834 行**、14 方法、8 个构造依赖（`:20`–`28`），`if` 计数 44。
- `ReadChunkAsync` 单方法 `:278`–`523`，约 **245 行**。
- 该文件为 5 个工具（`search_knowledge/read_chunk/list_documents/grep_chunks/search_metadata`）各实现一份：**入参校验 + 同参去重 + 预算判定 + 检索调用 + 脱敏 + 结果序列化 + 指标埋点**（如 `SearchAsync :141`–`276`、`GrepChunksAsync :562`–`672`）。

**判断**：一个类同时是「工具描述工厂、参数校验器、预算守卫、检索编排器、脱敏器、序列化器、指标上报器」。这些职责任一独立演进都会改写同一 800 行文件。

**解决方案**（按工具拆分 + 横切抽出）：
- 每个工具一个 `IAiRetrievalTool`（`SearchKnowledgeTool`、`ReadChunkTool`、`GrepChunksTool`…），各自只持有自身依赖；`RetrievalToolSource` 退化为**注册表**，只做 `Key`/`GetFunctionsAsync` 分发与统一门控（`:52`–`120`）。
- 横切能力抽到 `RetrievalToolSupport` 已有的静态助手基础上，再抽 `AiRetrievalToolEnvelope`（统一 `BlockedEnvelope/Error/Serialize`，`:810`–`815` 已是雏形）与 `AiRetrievalBudgetGuard`（同参去重 `TryBeginSameCall` + `CheckBudget` 多次重复调用的封装）。

### 1.3 `SchedulingAiToolService` / `WorkflowAiToolService` —— P2

**事实**

- `Scheduling/SchedulingAiToolService.cs` **752 行**、25 方法、**约 15 个 `const` 截断阈值**（`:34`–`71`），一个类混 3 类工具域（A 只读诊断 / B 定位与计划 / C 受控动作，见类注释 `:21`–`26`）。
- `Workflow/WorkflowAiToolService.cs` **480 行**、15 方法。

**判断**：两个服务都偏离了自身注释承诺。`SchedulingAiToolService` 注释称「只做参数收敛、JSON 包装、结果预算截断、错误翻译」（`:22`–`24`），但 15 个散落常量 + 25 个方法说明它同时承担了分页、摘要、异常脱敏、权限判定（`CanReadJob` 等 `:88`–`107`）。

**解决方案**：把「结果预算截断 + 摘要截断 + 异常脱敏」抽为 `AiToolResultShaper`（构造注入 `AiDocumentToolOptions` 的阈值），两个服务只保留工具方法本身与权限属性；3 个工具域若继续膨胀，按域拆成 `SchedulingDiagnosticTools` / `SchedulingPlanTools` / `SchedulingActionTools` 三个类。

### 1.4 `AiNodePortAdapters.cs` —— P2

**事实**：`Orchestration/AiNodePortAdapters.cs` **568 行**，单文件定义 **7 个类型**（`AiNodeChatMessages`、`AiNodeStructuredOutputs`、`AiNodeStreamSessions`、`AiNodeModelInvokerAdapter`、`AiNodeAgentRunnerAdapter`、`AiToolInvokerAdapter`、`AiNodeQuotaPortAdapter`、`AiNodeContentMaskPortAdapter`、`UnavailableAiOrchestrationRunner`）。

**判断**：文件级职责聚合（9 个类型挤在一个文件），任何节点端口的改动都在同一文件里产生 diff，且这些类型并非同源语义。**解决方案**：按类型拆文件（每个 adapter 一个 `.cs`），保留文件内 `#region` 已不适合；静态助手 `AiNodeStreamSessions` 独立成文件。

---

## 2. 模块化幻象：文件拆分不真实

### 2.1 `AiTurnEngine` 的 `partial` 伪拆分 —— P1

**事实**：`AiTurnEngine.Closure.cs:19` 声明 `internal sealed partial class AiTurnEngine`，与被拆出的 `AiTurnEngine.cs` 是**同一个类**。Closure 文件装的是终答合成（`TrySynthesizeAnswerAsync :75`）、编译证据探测、引用绑定、掩码落库、推荐、AfterAgent 收尾（`BindCitationsSharedAsync :160`、`MaskAndAppendSharedAsync :169`、`RecommendSharedAsync :182`、`AfterAgentAndBuildSharedAsync :195`）。

**判断**：这是「把方法从一个文件搬到另一个文件」的物理拆分，**类的表观复杂度、可测试性、依赖面完全没变**（仍 1484 行、11 依赖）。它制造了「已经拆分」的错觉，掩盖了上帝类事实——正是模块化幻象。

**解决方案**：这些方法本质是「终帧处理」职责，应迁入 §1.1 提到的 `AiTurnFinalizer` 等**独立类**（有独立构造、可单测），而不是留在 `AiTurnEngine` 的另一个 `partial` 文件里。**删除 `.Closure.cs` 文件**，其内容不回流引擎。

### 2.2 工具服务重复辅助方法 —— P1

**事实**：`SchedulingAiToolService` 与 `WorkflowAiToolService` 各自实现了**同签名**的私有方法：`PickIssueCode`、`DescribeIssues`、`Message(Exception)`、`Error(string,string)`、`Summarize`（见附录 A 方法签名提取）。

**判断**：同一「AI 工具错误信封 + 问题描述」职责被复制两份，改动其一必忘其二，是碎片化散落的典型。**解决方案**：抽 `AiToolErrorEnvelope`（`PickIssueCode/DescribeIssues/Message/Error`）到 `Tools/` 公共助手，两服务改为调用；`Summarize` 并入 §1.3 的 `AiToolResultShaper`。

### 2.3 节点流式循环逐行重复 —— P2

**事实**：`AiNodePortAdapters.cs` 中 `AiNodeModelInvokerAdapter.OpenStreamAsync:159`–`222` 与 `AiNodeAgentRunnerAdapter.RunStreamAsync:263`–`329` 的流循环（`sawUsage` 增量累加、`answerChars` 统计、`EstimateTokens` 回退、`Done:true` 终帧）**几乎逐行相同**。已抽的 `AiNodeStreamSessions` 只覆盖了 `Map`/`DisposeQuietlyAsync`（`:98`–`132`），**偏偏没抽最容易漂移的 token 缓冲逻辑**。

**解决方案**：抽 `AiNodeStreamAccumulator`（`Accept(frame)` 累加 usage/answerChars，`Complete()` 产出终帧），两个 adapter 复用；这同时消除「一处改了另一处漏改导致 token 计费口径分裂」的风险。

---

## 3. 无架构意识：长参数与上帝状态袋

### 3.1 长参数传递 —— P1

**事实**（均为方法签名直接证据）：

- `RetrievalToolSource.SearchAsync(AiTurnToolScope scope, long agentId, long agentVersionId, IReadOnlyList<long> knowledgeIds, AiAgentKnowledgeConfig config, AiAgenticBudget budget, string? question, int? topK, string? intent, CancellationToken ct)` —— **10 个参数**（`:141`–`143`）。
- `ReadChunkAsync(scope, budget, knowledgeIds, documentId, anchorChunkIds, numberNeighbors, raw, intent, ct)` —— **9 个参数**（`:278`–`280`）。
- `SearchMetadataAsync(scope, budget, knowledgeIds, knowledgeId, conditions, logic, limit, intent, ct)` —— **9 个参数**（`:674`–`676`）。
- `SchedulingAiToolService.QueryJobListJsonAsync(string? keyword, string? group, string? source, bool? paused, bool includeUnregistered, CancellationToken ct)` —— 6 个平行标量（`:129`–`130`）。

**判断**：把「一次检索/读取/筛选请求」的全部字段裸传给方法，新增字段要改所有调用点与签名。这不是「参数多」本身，而是**缺少请求对象**：这些字段天然属于一个 `AiRetrievalSearchRequest` / `AiReadChunkRequest` / `AiMetadataFilterRequest` / `AiJobListQuery`。

**解决方案**：引入 `sealed record` 请求对象（`SearchRequest{AgentId,AgentVersionId,KnowledgeIds,Config,Budget,Question,TopK,Intent}` 等），方法只收一个 record + `TurnScope` + `ct`；`QueryJobListJsonAsync` 收一个 `AiJobListQuery{Keyword,Group,Source,Paused,IncludeUnregistered}`。签名即文档化，且 record 便于加默认值与校验。

### 3.2 `AiTurnAttemptScope` 上帝状态袋 —— P1

**事实**：`Chat/Turns/AiTurnModels.cs:132`–`197` 的 `AiTurnAttemptScope` 定义 **20 个属性**：`ToolScope, ToolBudget, ToolTimeout, ToolHardCap, AutoRun, DynamicSearch, SubContext, SubAgentNames, Retrieval, Push, Sink, MaxModelSteps, ForcedFirstRetrieval, MaxParallelReadOnly, ConcurrencyGate, Synthesis, AgenticBudget, ProbeRetriever, ProbeClaimReader, AgenticOptions`。

**判断**：引擎、`AiTurnToolsetBuilder`、中间件、`AiNodeToolsetBuilder` 都直接读写它，它是隐式实现的**全局可变上下文**（比长参数更危险：任何协作者都能改 `Push`/`Sink`/`ConcurrencyGate`）。`Push`/`Sink` 甚至是 `set` 可变字段（`:166`、`:169`），跨异步流传递状态，极易串轮次。

**解决方案**：按内聚性拆分为 3 个小对象：
- `AiTurnAttemptBudget`（`ToolBudget/ToolTimeout/ToolHardCap/MaxModelSteps/MaxParallelReadOnly/ConcurrencyGate/AgenticBudget`）；
- `AiTurnPushBinding`（`Push/Sink`，改为只在引擎侧持有，不放进被多方共享的 scope）；
- `AiTurnRetrievalContext`（`Retrieval/ProbeRetriever/ProbeClaimReader/AgenticOptions/Synthesis`）。
`ToolScope/AutoRun/DynamicSearch/SubContext/SubAgentNames` 归入 `AiTurnToolRuntime`。禁止「一个类型既是配额、又是工具、又是推送的容器」。

---

## 4. 代码膨胀：长分支与深嵌套

### 4.1 终帧收尾 6 处复制粘贴 —— P0

**事实**：非流式有 6 个终帧出口，每个都重复「`finalizer.MaskAsync` → `AppendIfNeededAsync` → `WriteUsageIfNeededAsync` → `middlewarePipeline.AfterAgentAsync` → `BuildReply` → `sink.OnCompletedAsync`」这段 ~20–30 行：

- 探测命中 `AiTurnEngine.cs:120`–`135`
- 无命中 `:144`–`166`
- 直返表 `:169`–`190`
- Agentic 严格无命中 `:284`–`307`
- Push 停止 `:351`–`376`
- 正常完成 `:328`–`347`

流式同样 6 处（`:439`–`489`、`:504`–`532`、`:535`–`566`、`:770`–`808`、`:811`–`840`、`:922`–`943`）。**任一收尾口径（例如「先落库后 done 帧」的 seq 顺序）改动需要同步 12 处**——事实上代码里已出现为绕开重复而写的 `usageRecorded / noHitAppended / turnAppended / quotaSettled / served` 等一堆布尔旗标（`:107`、`:419`–`426`），这些旗标正是「重复结构无法抽象」的副产物。

**判断**：这是典型的长 if-else 分支膨胀，应**用多态/策略替代控制流**。

**解决方案**：定义 `IAiTurnTerminal`（终结策略）与 `AiTurnTerminalContext`，把「探测/无命中/直返/严格无命中/停止/正常」实现为 6 个策略，统一由 `AiTurnFinalizer.SettleAsync(context)` 执行收尾管道；引擎只负责「选定哪个终结策略 + 传参」。策略表化后：布尔旗标全部消失，12 处收尾收敛为 1 段，新增终态（如「鉴权失败结束帧」）只需加一个策略类而不改引擎。

### 4.2 `ResolveToolPhaseText` 6 连 `if` —— P2

**事实**：`AiTurnEngine.cs:1017`–`1050` 连续 6 个 `if (string.Equals(toolName, AiRetrievalToolNames.X))` 返回文案，本质是「工具名 → 阶段文案」的映射。

**解决方案**：改为 `static readonly IReadOnlyDictionary<string,string> PhaseTexts`，或由 `AiToolDisplayNames`（已存在）承载阶段文案；新增工具不再改分支。

### 4.3 `GrepChunksAsync` 双重 switch —— P2

**事实**：`RetrievalToolSource.cs:615`–`628`：先 `result.ErrorCode switch` 得 `mappedCode`，再 `mappedCode switch` 得中文文案——两层 `switch` 套嵌，且第一层三个分支中两个是恒等映射（`RegexUnsupported => RegexUnsupported`）。

**解决方案**：合并为单层 `switch`，恒等分支直接删；错误码 → 文案用字典表，避免「switch 里套 switch」。

### 4.4 `ExecuteStreamAsync` 10 层嵌套 —— P0

**事实**：流式主方法 `:571`–`767`：`while(true)` → `if(plan.AttemptScope.Push is {} )` → `try/catch` → `switch(modelEvent)` → 每个 `case` 内再 `try/catch`（`MoveNextAsync :750`–`765`），最大缩进 40 空格。深嵌套使流式路径的异常语义（immediate 停止 OCE、模型首帧降级、真实取消）极难验证。

**解决方案**：按 §1.1 抽出 `AiTurnStreamPump`，把「开流 → 降级重投」与「事件消费」拆成两个方法，每个方法控制 ≤ 3 层；事件 `switch` 的每个 `case` 抽成 `HandleToolStarted/HandleToolCompleted/HandleTextDelta...` 私有方法（当前 `:667`–`748` 的 case 体可整体外提）。

---

## 5. 架构腐化：对既有结构连贯性与约束的破坏

### 5.1 依赖预算被「抬升」以迁就代码 —— P0

**事实**：`backend/tests/MudAdmin.ArchTests/Ai/AiChatArchitectureTests.cs:26`–`28`：

```csharp
// 结束帧需要可测时钟，引擎已注入 TimeProvider，依赖上限 10 → 11
pair.Value.Namespace == "MudAdmin.AI.Chat" ? 4 : 11
```

且金丝雀 `G_AI_1_构造判据…`（`:44`–`47`）用 **11** 校验 `AiTurnEngine` 必须为空违规。即：**架构门禁的红线为既成代码让路，从 10 改成 11**，而 Turns 命名空间内 `AiTurnEngine`(11)、`AiTurnToolsetBuilder`(11，见 `AiTurnToolsetBuilder.cs:23`–`34`)、`AiTurnPlanner`(10) 三个核心类集体顶格。

**判断**：这是最典型的架构腐化——约束不能随实现膨胀而上调，否则约束失去意义。注释「TimeProvider 导致 +1」是个**合理噪声掩盖结构性膨胀**：真正原因是引擎承担了过多协作对象（配额/用量/落库/推荐/合成/中间件），而非「多了一个时钟」。

**解决方案**：
- 拒绝继续上调。门禁应把 Turns 依赖上限**恢复为硬红线（≤ 10，理想 ≤ 8）**，并补一条**总量约束**：`AiTurnEngine` 构造依赖 > 8 即红、非流式/流式主方法有效行 > 150 即红。
- 引擎按 §1.1 拆分后，`TimeProvider`、`recorder`、`usageWriter`、`ledger` 分别下沉到 `AiTurnQuotaSettlement`/`AiTurnFinalizer`，自然降到上限内——**用重构满足约束，而非用改约束迁就代码**。

### 5.2 上帝类门禁不覆盖 `framework/MudAdmin.AI` —— P0

**事实**：`GodClassArchitectureTests`（`backend/tests/MudAdmin.ArchTests/SourceHygiene/GodClassArchitectureTests.cs`）的覆盖目录常量为 `InstallProjectDir`、`KnowledgeProjectDir`、`DocumentsProjectDir`、`HostingProjectDir`、`SystemSliceDir`、`ApiMiddlewareDir`、`PersistenceFreeSqlProjectDir` 等——**没有任何 `framework\MudAdmin.AI` 的 `Chat/Turns` 或 `Tools/Sources` 条目**。这解释了为什么一个 1484 行、97 个 `if` 的类可以在无门禁状态下增长。

**判断**：门禁存在覆盖缺口，AI 程序集成为「预算免疫区」，腐化无从拦截。

**解决方案**：在 `GodClassArchitectureTests` 增加 `AiTurnsDir = @"framework\MudAdmin.AI\Chat\Turns"`、`AiToolsSourcesDir = @"framework\MudAdmin.AI\Tools\Sources"` 两条预算：
- 单文件有效代码行 ≤ 600（与工作流同口径）；
- 单方法有效行 ≤ 100；
- 每类型构造依赖 ≤ 10（与 §5.1 对齐）；
- 新增类型必须登记（复用现有「新类型必须登记」判据）。
先把现有违规（`AiTurnEngine`、`RetrievalToolSource`）加入**只减不增白名单**，后续重构按 §6 逐步清空——与本仓 `WorkflowStructureArchitectureTests` 的「白名单只减不增」范式一致。

### 5.3 服务定位在 Chat/Tools 之外逃逸 —— P2

**事实**：`AiQuotaResolver` 位于根命名空间 `MudAdmin.AI`（`Quota/AiQuotaResolver.cs:9`），通过 `scopeFactory.CreateAsyncScope()` + `scope.ServiceProvider.GetRequiredService<ISystemDirectory>()`（`:300`–`302`）、`GetRequiredService<IAiQuotaStore>()`（`:356`）取服务。而 `G_AI_2_Chat与Tools生产代码不得服务定位`（`AiChatArchitectureTests.cs:50`–`71`）**只扫 `Chat` 与 `Tools` 两个目录**。

**判断**：这里的服务定位是「单例捕获 Scoped 端口」的既定手法（注释 `:299` 已说明），本身可接受；但**门禁边界只覆盖 Chat/Tools**，一旦 `Quota`/`Retrieval`/`Orchestration` 也照抄，将失去拦截。属于「约束边界与实际架构不匹配」的腐化隐患。

**解决方案**：
- 若维持该手法，收口为 `IScopedPortResolver`（唯一服务定位点，白名单登记），业务类不直接持有 `IServiceScopeFactory`；
- 把 `G_AI_2` 的扫描范围扩到整个 `framework/MudAdmin.AI`，对「允许的 Scoped 解析」显式豁免到 1 个文件。这样新增服务定位会被立刻拦截。

---

## 6. 重构路线图（分阶段、行为等价、每步可门禁验证）

> 原则：先立门禁（红）→ 再重构（转绿），每阶段保持 `./tools/gate.ps1` 与 `pnpm` 无关后端门禁全绿；**禁止顺手改无关 warning、禁止扩大 diff**（AGENTS.md §6）。

**阶段 0（保命，1 天）——补门禁，先红后绿**
1. `GodClassArchitectureTests` 增 `Chat/Turns`、`Tools/Sources` 预算（§5.2），现有违规入只减不增白名单。
2. `AiChatArchitectureTests` 增总量约束：引擎依赖 ≤ 10、主方法有效行 ≤ 150；**不调回 11**。
3. 提交红基线 → 代表缺口已暴露。

**阶段 1（拆引擎，3–5 天）——降低 P0**
1. 建 `AiTurnFinalizer` + `IAiTurnTerminal` 六策略，收编 12 处终帧收尾（§4.1），删除 `usageRecorded/noHitAppended/turnAppended` 等旗标。
2. 建 `AiTurnQuotaSettlement`、`AiTurnPushCoordinator`、`AiTurnStreamPump`（§1.1）。
3. 删除 `AiTurnEngine.Closure.cs`，内容迁入上述类（§2.1）。
4. 引擎依赖降至 ≤ 8，主方法 ≤ 150 行 → 阶段 0 的两条门禁转绿、白名单移除引擎项。

**阶段 2（检索工具对象化，3 天）——降 P1**
1. `SearchAsync/ReadChunkAsync/SearchMetadataAsync` 收 `sealed record` 请求对象（§3.1）。
2. 按工具拆 `IAiRetrievalTool` 实现 + `RetrievalToolSource` 退化为注册表（§1.2），`ReadChunkAsync` 拆到 ≤ 100 行。
3. 白名单移除 `RetrievalToolSource`。

**阶段 3（工具服务信封收敛，2 天）——降 P1/P2**
1. 抽 `AiToolErrorEnvelope`（`PickIssueCode/DescribeIssues/Message/Error`）与 `AiToolResultShaper`（`Summarize` + 15 个截断常量）。
2. `Scheduling/WorkflowAiToolService` 改调用，删除重复私有方法（§2.2、§1.3）。

**阶段 4（节点适配器去重，1–2 天）——降 P2**
1. 拆 `AiNodePortAdapters.cs` 为多文件（§1.4）。
2. 抽 `AiNodeStreamAccumulator` 消除两段流循环重复（§2.3）。
3. `ResolveToolPhaseText` 字典化（§4.2）、`GrepChunksAsync` 双 switch 合并（§4.3）。

**阶段 5（收口服务定位，0.5 天）——降 P2**
- `IScopedPortResolver` 收口 + `G_AI_2` 扫描范围扩至整个 `MudAdmin.AI`（§5.3）。

---

## 7. 验收标准

| 指标 | 现状 | 目标 |
| --- | --- | --- |
| `AiTurnEngine` 总行数 | 1484 | ≤ 400（仅编排） |
| `AiTurnEngine` 构造依赖 | 11 | ≤ 8 |
| 非流式/流式主方法有效行 | 305 / 580 | ≤ 150 / ≤ 150 |
| `AiTurnEngine` 内 `if` 计数 | 97 | ≤ 30 |
| 终帧收尾复制处 | 12 | 1（策略表） |
| `RetrievalToolSource` 行数 / `ReadChunkAsync` | 834 / 245 | ≤ 400 / ≤ 100（已达成：91 / 拆分后单方法 ≤ 100，GodClass 白名单已移除该类型） |
| `GodClass` 预算覆盖 AI | 否 | 是（Turns + Tools/Sources） |
| `AiChatArchitectureTests` Turns 依赖上限 | 11 | ≤ 10（且不回抬） |
| 工具服务重复私有方法 | 5 组 | 0（已达成：两服务的错误码/描述/异常摘要/序列化统一走 `Tools/AiToolErrorEnvelope`，文本摘要与清单截断走 `Tools/AiToolResultShaper`） |

**门禁命令**：每阶段完成后在 `backend/` 执行 `./tools/gate.ps1`（Fast）+ `./tools/contract-gate.ps1`；结构类改动追加 `dotnet test tests/MudAdmin.ArchTests --filter "FullyQualifiedName~GodClassArchitectureTests|FullyQualifiedName~AiChatArchitectureTests"`。行为等价用现有 `MudAdmin.UnitTests`/`MudAdmin.IntegrationTests` 的 AI 用例回归（`tests/.../Ai`）。

---

## 8. 风险与实施注意（遵循 AGENTS.md 硬约束）

- **行为等价优先**：`AiTurnEngine` 拆解是本方案的唯一高风险项。搬迁前必须有覆盖「探测命中 / 无命中 / 直返 / 严格无命中 / Push 分级停止 / 模型降级重投 / 预览不落库」7 条主路径的单测基线（现有代码若缺，先补测试再动刀）。
- **不得借机扩大 diff**：只做本方案列出的重构，不顺手改无关 warning/格式（AGENTS.md §6）。
- **重构中新增代码必须过既有门禁**：注释门禁（`CommentHygieneArchitectureTests`：禁工单号、装饰线、`//` ≤6 行）、命名 PascalCase、`TimeProvider`（禁 `DateTime.Now`）、`JsonDefaults`（禁 `new JsonSerializerOptions`）、`[LoggerMessage]`（禁 `logger.LogXxx`）、单一实现点（`AiChatArchitectureTests` G_AI_3）、MAF 类型只出现在执行器与工厂（G_AI_4）。
- **保留契约**：`IAiTurnEventSink`、`AiChatReply`、`IAiSubAgentInvoker` 等对外端口签名不变；本重构只调整内部协作对象，不触碰 `MudAdmin.Api.Contracts` 与 OpenAPI 基线。
- **单实现点守住**：写命令（`AiChatTurnRecorder`）、配额预扣（`AiQuotaLedger`）、推荐与绑定（`AiResponseFinalizer`）仍各仅一处；拆出的 `AiTurnFinalizer` 只做「编排调用」，真正调用点留在原单实现文件内，避免触发 G_AI_3。

---

## 附录 A：量化口径（脚本统计，排除 bin/obj）

| 文件 | 行数 | if | switch | 类型数 | 方法数 | 最大缩进 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Chat/Turns/AiTurnEngine.cs | 1268 | 97 | 1 | 1 | 28 | 40 |
| Tools/Sources/RetrievalToolSource.cs | 834 | 44 | 0 | 1 | 14 | 24 |
| Scheduling/SchedulingAiToolService.cs | 752 | 23 | 0 | 1 | 25 | 16 |
| Tools/Sources/GraphToolSource.cs | 573 | 33 | 0 | 1 | 9 | 24 |
| Orchestration/AiNodePortAdapters.cs | 568 | 30 | 0 | **7** | 26 | 24 |
| Workflow/WorkflowAiToolService.cs | 481 | 23 | 0 | 1 | 15 | 20 |
| Chat/Turns/AiTurnEngine.Closure.cs | 216 | — | — | （同一 partial 类） | — | — |
| **合计（程序集）** | **24,543** | — | — | 143 文件 | — | — |

构造依赖（人工核对，非脚本泛型逗号计数）：`AiTurnEngine`=11、`AiTurnToolsetBuilder`=11、`AiTurnPlanner`=10、`RetrievalToolSource`=8、`AiNodeAgentRunnerAdapter`=6、`AiNodeModelInvokerAdapter`=5、`AiNodeQuotaPortAdapter`=5。

关键门禁事实：
- `AiChatArchitectureTests.cs:27`：Turns 依赖上限 `10 → 11`；`:46` 金丝雀以 11 校验引擎。
- `GodClassArchitectureTests.cs`：覆盖 Install / AIKnowledge / Documents / Hosting / System / Api，**不含 `framework/MudAdmin.AI`**。

---

## 附录 B：多维评审结论与实施修订

> 评审时间：2026-12（项目未发布，遵循「可一步到位、不留过渡方案」约束）。所有复核均以当前源码为依据。

### B.1 产品经理视角

**问题真实性：成立。** 上帝类、终帧收尾复制粘贴、`partial` 伪拆分、门禁缺口均有直接源码证据（附录 A 口径经脚本复核一致）。

**方案必要性：成立，且应一次到位。** 项目未发布，不存在兼容负担，分阶段只是风险控制手段而非交付妥协；方案保留对外端口与契约基线不变，业务语义零变更，符合「重构不改行为」要求。

**业务逻辑完整性：需锁定以下用户可见行为作为回归清单**，任一项变化即视为行为不等价：

| 行为 | 当前口径 | 回归判据 |
| --- | --- | --- |
| 六种终态文案 | 探测命中 / 无命中 / 直返 / 严格无命中 / Push 分级停止 / 正常完成 | 文案与触发条件逐条对应，不因策略表化而串档 |
| 「先落库后 done 帧」seq 顺序 | 助手 seq 必须先落库再随 done/响应下发 | `AiTurnEngineAppendTimingTests` |
| 预览轮 | 不预扣、不落库、不写用量 | 单测 + `usage.Writes` 为空 |
| 无命中/严格无命中话术 | 自定义优先，其次知识库/通用口径 | `AiKnowledgeAugmenter.ResolveNoHitReply` 同口径 |
| 停止文案 | `已按你的要求停止本轮运行`，保留部分产物 | Push 分级停止路径 |
| 子智能体归因 | 独立 threadId、父子 turnId、`IsSubAgentThread=true` | 并发嵌套轮次用例 |
| 配额结算 | 成功按实返记输出 token；失败/未服务归还；降级跳先归还再重投 | 账本用例 |

**是否最优解：是（在本项目约束下）。** 策略表化 + 请求对象 + 公共信封 + 适配器去重是低风险高收益组合；不建议引入状态机框架或领域事件总线等更重方案。唯一否决项是「把 6 个布尔旗标直接删除」——见 B.5(b)。

### B.2 系统架构师视角

**前后端闭环：成立。** 本方案为纯后端内部重构，不改 OpenAPI schema、权限目录与共享夹具，前端 `pnpm check:api-drift` 与三端均零改动；不触碰 `Api.Contracts` 与基线文件。

**架构合理性与兼容性：整体成立，但需三条硬性守住：**

1. **依赖方向不变**：新类仍置于 `Chat/Turns/`，只能依赖既有端口（`IAiTurnPlanner`/`IAiResponseFinalizer`/`IAiQuotaLedger`/`IAiChatUsageWriter`/`IAiTurnRecorder`/`IAiModelTurnRunner`），不得反向依赖引擎；`AiTurnEngine` 仍是 `IAiSubAgentInvoker` 唯一实现。
2. **DI 注册纳入门禁**：新增 Scoped 协作类必须加入 `AiServiceCollectionExtensions`，否则 `G_AI_1` 的 `RegisteredTurnsTypes()` 不会校验其构造上限；同时新类型须登记 GodClass 预算（只减不增白名单）。
3. **单实现点门禁存在形式化缺陷**：`G_AI_3` 实际按变量名 token 匹配（`recommender.RecommendAsync(`、`binder.BindAsync(`、`quotaReserver.TryReserveAsync(`、`AppendAiChatTurnCommand`）。引擎当前以 `finalizer.` 前缀调用并不触发判据，说明该门禁可被重命名轻易绕过。**实施时必须同步把判据加固为端口方法语义判定**（按接口方法名统计调用点，限定唯一归属文件），否则拆分类后「单一实现点」名存实亡。

**关于 `AiTurnFinalizer` 的职责边界（对原方案的修订）**：原方案让它承担「引用绑定→掩码→落库→用量→推荐→AfterAgent→BuildReply」全管道，这会让它膨胀为新的上帝类（预计 8+ 依赖、200+ 行）。建议收窄为**编排器**：仅决定终态策略、调用既有端口方法、汇总终态结果；具体引用绑定/推荐实现仍留在 `AiResponseFinalizer`（通过其公开方法），落库/用量/预扣仍分别留在 `AiChatTurnRecorder`/`AiChatUsageWriter`/`AiQuotaLedger`。这样既消除 12 处复制粘贴，又不制造新的职责聚合点。

**服务定位收口**：`IScopedPortResolver` 方案合理；扩扫范围至整个 `MudAdmin.AI` 时需把 `AiQuotaResolver` 等既有豁免显式登记，避免误报。

### B.3 高级程序员视角

**功能重复与冗余：确认。**

- 工具服务重复私有方法复核成立：`SchedulingAiToolService` 含 `PickIssueCode/DescribeIssues/Message/Error`，`WorkflowAiToolService` 含同名四项，另 `Summarize` 仅调度侧存在。抽公共信封的收益真实。
- 终帧收尾复制粘贴成立：非流式 6 出口、流式 6 出口，且 `usageRecorded/noHitAppended/turnAppended/quotaSettled/served/firstTokenRecorded` 等旗标确实是重复结构的副产物。
- `partial Closure` 伪拆分成立，应删除文件并把方法迁入独立类。
- `AiNodePortAdapters.cs` 复核为 **567 行、12 个类型**（原文写 7/9，统计口径差异，不影响结论）。

**额外发现（原方案未覆盖，建议纳入阶段 4）：** 两个 adapter 的流循环除 `sawUsage/answerChars/EstimateTokens/Done:true` 外，还需核对异常分支与 `EstimateTokens` 回退口径完全一致，抽 `AiNodeStreamAccumulator` 时必须连异常语义一起收敛，不能只抄 happy path。

**风险提示：** `ResolveToolPhaseText` 的导航文案（浏览目录/图谱/本体/关键词/元数据）与 `AiToolDisplayNames` 职责相邻但不同源，字典化时应由 `AiRetrievalToolNames` + 常量表承载，不要并入展示名映射，避免改展示名顺带改阶段文案。

### B.4 质量保障视角

**现有可复用测试基线：** `AiTurnEngineTests` 已覆盖严格无命中、降级链耗尽、预览旁路、流式事件顺序 golden、首 token 口径、工具阶段帧、子智能体、并发作用域隔离；`AiTurnEngineAppendTimingTests` 覆盖落库/done 时序；`RetrievalToolSourceTests`、`SchedulingAiToolServiceTests` 覆盖工具层。

**测试缺口（动刀前必须补齐，否则不满足方案 §8 的「先补测试再动刀」）：**

| 缺口路径 | 现状 |
| --- | --- |
| Push graceful/immediate 分级停止 | 未见直接单测 |
| 直返表短路（`plan.DirectReply`） | 未见直接单测 |
| 编译证据探测命中（`TryRunCompiledProbeAsync`） | `AiCompiledProbeRunnerTests` 覆盖被调方，引擎侧串联未覆盖 |
| 终答合成启用/失败兜底 | 未见引擎侧用例 |
| 引用绑定失败降级（保留原答案） | `AiResponseFinalizer` 层有用例则复用 |

**验收规则（每批次强制）：**

1. 改动前该批次涉及用例全绿；改动后同一组用例不删减、不放宽断言，且新增覆盖缺口的用例。
2. `./tools/gate.ps1`（Fast）+ `./tools/contract-gate.ps1` 全绿；结构改动追加 `GodClassArchitectureTests`、`AiChatArchitectureTests` 定向回归。
3. 门禁只允许「新增预算条目 + 既有违规入只减不增白名单」，禁止上调既有上限（Turns 依赖上限由 11 恢复 ≤ 10）。
4. 每批次独立提交，提交信息使用中文描述性格式（不含工单号/里程碑/章节号）。

### B.5 对原方案的具体修订意见（实施必须采纳）

**(a) 先补测试再动刀。** 补齐 B.4 表格中的 5 条缺口路径用例，再开始阶段 1；否则引擎拆分的行为等价无法证明。

**(b) 不删除布尔旗标，而是用「终态结果对象」承载。** 流式 `finally` 的 `noHitAppended/turnAppended/served` 是异常路径的幂等保护（防止取消/异常时重复落库或漏结算）。策略表化后应由 `AiTurnTerminalResult`（含 `Appended/UsageRecorded/Served/Completed` 等状态）随控制流单点传递，由 `finally` 统一消费；直接删除旗标会在「中途取消」路径产生重复落库或错误结算。

**(c) `AiTurnFinalizer` 收窄为编排器**（见 B.2），避免用一个大类替换另一个大类。

**(d) 请求 record 化仅限内部方法签名**，不改 `IAiToolSource.GetFunctionsAsync`、不改工具描述符与 OpenAPI 基线；record 可 `sealed`，字段与现有参数一一对应，保持默认值语义。

### B.6 分批提交计划（每批一次提交，最后统一推送）

| 批次 | 内容 | 验收 |
| --- | --- | --- |
| 1 | 评审结论落档（本附录） | 文档 diff 审查 |
| 2 | 阶段 0 门禁增强 + 缺口测试补齐 | ArchTests 定向绿 |
| 3 | 阶段 1 拆引擎（含删 `.Closure.cs`） | 引擎用例 + ArchTests 定向绿 |
| 4 | 阶段 2 检索工具对象化（已完成；Grep 双 switch 随本轮重写提前合并，原属阶段 3 的该项不再单列） | 工具用例 + ArchTests 定向绿（已通过） |
| 5 | 阶段 3 工具服务信封收敛（已完成；中间件侧旧信封并入 Tools 公共实现） | 工具用例 + ArchTests 定向绿（已通过） |
| 6 | 阶段 4 节点适配器去重（已完成：单文件拆为 10 个类型文件，新增 `AiNodeStreamAccumulator` 收口两段流循环，`ResolveToolPhaseText` 改字典表） | 模块测试 + ArchTests 定向绿（已通过） |
| 7 | 阶段 5 服务定位收口（已完成：新增 `IScopedPortResolver`/`ServiceScopePortResolver`，`AiQuotaResolver`/`AiModelRegistry`/`AiMemoryVectorSynchronizer`/`McpClientToolSource` 改为按次解析，删除 `AiMcpDirectoryLookup`；`G_AI_2` 扩扫整个 `framework/MudAdmin.AI`，白名单登记组合根与作用域端口解析器两个文件） | ArchTests 定向绿（已通过） |
| 8 | 全量 `gate.ps1` + `contract-gate.ps1` 复核后推送 | 全绿 |
