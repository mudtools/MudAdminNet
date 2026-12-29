# AiOrchestration/Core 代码审查与架构重构方案

> 审查对象：`backend/modules/AiOrchestration/Core`（74 个 `.cs`，约 12740 行）
> 审查视角：高级程序员 + 系统架构师，聚焦上帝类、模块化幻象、无架构意识、代码膨胀、架构腐化
> 事实依据：全部结论均以当前源码为唯一依据，每条给出 `文件:行号`；对照基线为 `backend/AGENTS.md`、`docs/需求说明-05-AI.md`（FR-15 / §6 / §657）与既有门禁 `GodClassArchitectureTests`、`AiChatArchitectureTests`、`AiOrchestrationArchitectureTests`

---

## 一、审查范围与方法

1. 逐文件精读 `Runtime/`、`Compile/`、`Persistence/`、`Components/Nodes/` 下全部核心类型；对每类统计：文件行数、方法数（近似签名数）、构造函数依赖数、关键方法的行号区间与参数个数。
2. 以 `backend/tools/gate.ps1` 体系下的架构门禁为“既有架构约束”基准，重点核对本模块是否被纳入治理。
3. 只判断“代码事实可证”的问题；对运行时表现依赖环境的结论一律不臆断。

### 量化总览（核心类型）

| 类型（文件） | 行数 | 方法数 | 构造依赖 | 最长方法（行区间 / 参数数） | 主要职责 |
|---|---|---|---|---|---|
| `AiWorkflowCompiler`（Compile/AiWorkflowCompiler.cs + .Build.cs） | 1041 + 57 | ≈29 | 3 | `Compile` 61–124；`ValidateReachabilityAndCycles` 596–671 | DSL 全量静态校验 + 编译构建 |
| `AiWorkflowRunner`（Runtime/AiWorkflowRunner.cs + .Macros.cs + .Retry.cs） | 773 + 787 + 262 = **1822** | ≈45 | 3 | `ExecuteAsync` **52–497（约 446 行）**；`RunSubgraphPassAsync` 386–546（10 参）；`ExecuteParallelAsync` 242–379（10 参） | DAG 调度 + 宏执行 + 重试 |
| `AiEvalService`（Runtime/AiEvalService.cs） | 726 | ≈23 | **10** | `BatchRunAsync` 109–164；`RunGraphBenefitAsync` 171–245 | 建集/批跑/评判/收益/报告 |
| `AiEventRecordingPorts`（Runtime/AiEventRecordingPorts.cs） | 458 | ≈10 | 0（静态） | 3 个内部装饰器，各约 100 行且互相复制 | 模型/Agent/工具事件录制 |
| `AiOrchestrationRunner`（Runtime/AiOrchestrationRunner.cs） | 483 | ≈14 | **12（含可空 1）** | `TryDispatchStreamAsync` 53–120；`TryDispatchAsync` 123–177（重复） | 编排运行入口/终态收口 |
| `AiCheckpointForkService`（Runtime/AiCheckpointForkService.cs） | 458 | ≈12 | **12（含可空 1）** | `PrepareForkAsync` 115–201；`RunPreparedForkAsync` 204–266 | 检查点摘要/受控分叉 |
| `AiReplayService`（Runtime/AiReplayService.cs） | 216 | ≈8 | 2 | `SnapshotAsync` 77–165 | 回放读取/diff |

> 对照基线：`GodClassArchitectureTests` 对安装/文档/缓存/工作流/知识库切片设定的构造依赖预算为**门面 6、协调器 8**；`docs/需求说明-05-AI.md:657` 对编排类明确要求“**构造函数不得有默认值参数、不得为可空引用类型，参数数 ≤11**”。本模块的 10~12 项依赖、可空默认依赖与 10~12 参数方法均突破上述口径。

---

## 二、问题总览

| 编号 | 类别 | 严重度 | 一句话结论（代码证据） |
|---|---|---|---|
| A1 | 上帝类 | 高 | `AiWorkflowCompiler` 一类承担 18 个 `Validate*` 校验维度（`AiWorkflowCompiler.cs:90-103`） |
| A2 | 上帝类 | 高 | `AiWorkflowRunner` 三个 partial 合为 1822 行、约 45 方法，调度/宏/重试全揽 |
| A3 | 上帝类 | 高 | `AiEvalService` 726 行、23 方法、10 项依赖，建集+批跑+裁判+收益+报告+JSON 解析 |
| A4 | 上帝类 | 高 | 入口类构造依赖 12/12/10 项（`AiOrchestrationRunner:32-44`、`AiCheckpointForkService:48-60`、`AiEvalService:22-32`） |
| B1 | 模块化幻象 | 高 | `AiWorkflowRunner` 用 partial 物理切三文件，仍是同一类共享私有字段/`InFlightOutcome` |
| B2 | 模块化幻象 | 中 | `LlmNodeHandler` 与 `AgentNodeHandler` 的 `RunStreamAsync`/`BuildParameters` 逐字重复 |
| B3 | 模块化幻象 | 中 | `AiEventRecordingPorts` 的 Model/Agent 装饰器 `InvokeAsync`/`StreamCoreAsync` 逐字重复 |
| B4 | 模块化幻象 | 中 | 参数 JSON 手工解析在 5 处重复（Compiler/RetryPolicy/AiNodeParams/ExecutionContext/Macros） |
| C1 | 无架构意识 | 高 | 调度器方法 10~12 个长参数（`RunBranchAsync:499-511` 等），已有 `AiWorkflowRunContext` 未用于收敛 |
| C2 | 无架构意识 | 中 | 编译器 `Validate*` 全部靠 `(nodes, edges, issues)` 三元组长参数传共享可变集合 |
| D1 | 代码膨胀 | 高 | `ExecuteAsync` 单方法约 446 行，内嵌 7 个局部函数 + 多层 `while/if`，终态靠长 `if` 链 |
| D2 | 代码膨胀 | 中 | `BatchRunAsync` 与 `RunGraphBenefitAsync` 前置校验/CAS/收口重复；`TryDispatchStreamAsync` 与 `TryDispatchAsync` 重复 |
| D3 | 代码膨胀 | 中 | 分支门零命中/默认边/剪枝逻辑在 `ApplyGateAsync` 与 `RunSubgraphPassAsync` 双实现；预算判定三处内联 + 两处工具方法 |
| E1 | 架构腐化 | 高 | `GodClassArchitectureTests` 对 AiOrchestration **零覆盖**（`grep -c AiOrchestration` = 0），整模块脱离上帝类治理 |
| E2 | 架构腐化 | 高 | 可空依赖 + 默认值：`IOptions<AiReplayOptions>? replayOptions = null`、`IAiOrchestrationRunContextProvider? contexts = null` |
| E3 | 架构腐化 | 中 | `AiWorkflowRunRecorder` 在 Runner 与 ForkService 两处手工 `new`；`CompileOrThrow/CompileCurrent`、`SeedCanvas/BuildSeedCanvas`、三元组校验、`TryCompleteFailed` 跨类复制 |
| E4 | 架构腐化 | 低 | 编排运行异常复用 `AiChatException`/`AiChatErrorCodes`（7 个文件引用），运行错误与对话错误语义混用 |

---

## 三、问题详述（以代码为唯一事实依据）

### A. 上帝类：职责过载

**A1 `AiWorkflowCompiler` 是“校验全家桶”单一类。**
`AiWorkflowCompiler.cs:90-103` 在 `Compile` 内一次性串起 `ValidateNodes / ValidateEdges / ValidateVariables / ValidateScopes / ValidateBegin / ValidateBranches / ValidateReachabilityAndCycles / ValidateTerminals / ValidateFanPairing / ValidateInputRules / ValidateParamTemplates / ValidateRetryPolicies` 等 12 个维度，加 `ValidateMacroStructure`、`ValidateLoopTermination`、`ValidateGateCondition`、`ValidateCondition`、`ValidateTemplate` 等共约 18 个 `Validate*` 方法（29 个方法、1041 行）。它们同时操作“节点字典、边列表、变量、作用域、问题累积、组件注册表、沙箱选项、编排选项”多类数据，属典型职责过载。任一校验领域的改动都要动同一个 1041 行文件。

**A2 `AiWorkflowRunner` 三 partial 合并为超大类。**
`AiWorkflowRunner.cs`（773）+`AiWorkflowRunner.Macros.cs`（787）+`AiWorkflowRunner.Retry.cs`（262）= **1822 行、约 45 个方法**。它同时承担：DAG 就绪调度、失败/剪枝收敛、宏（Loop/Parallel）子图执行、检查点写入、重试编排、流式候选判定、分支门选路（`AiWorkflowRunner.cs:422-496`）、预算闸门（`AiWorkflowRunner.cs:277-296`）。`partial` 只是把一个大类拆成多文件（见 B1），并未降低单类复杂度。

**A3 `AiEvalService` 集五职责于一身。**
`AiEvalService.cs:66-103` 轨迹转评测集、`109-164` 批跑、`329-366` LLM-as-judge、`171-245` 图谱收益评测、`587-680` 报告构造、`425-466/575-585` JSON 解析与画布恢复，全部落在一个 726 行、23 方法的类里，构造注入 10 项（`AiEvalService.cs:22-32`）。

**A4 入口类构造依赖严重超标。**
- `AiOrchestrationRunner`（`AiOrchestrationRunner.cs:32-44`）：options、compiler、runner、runs、checkpoints、events、idGenerator、clock、contexts、loggerFactory、logger、`replayOptions=null`，共 **12** 项。
- `AiCheckpointForkService`（`AiCheckpointForkService.cs:48-60`）：runs、checkpoints、events、compiler、runner、idGenerator、clock、options、replayOptions、currentUser、loggerFactory、`contexts=null`，共 **12** 项。
- `AiEvalService`（`AiEvalService.cs:22-32`）：共 **10** 项。
以上均超出 `GodClassArchitectureTests` 对协调器“≤8”的预算，也逼近/突破 `需求说明-05-AI.md:657` 的“参数数 ≤11”上限；且依赖过多直接导致 A1/C1 的长参数蔓延。

### B. 模块化幻象：拆分不真实、语义不内聚

**B1 `partial` 拆分是物理切分而非职责隔离。**
`AiWorkflowRunner.Macros.cs:17` 与 `AiWorkflowRunner.Retry.cs:14` 均声明 `public sealed partial class AiWorkflowRunner`，三者共享同一组私有字段（`_options/_clock/_handlers`，`AiWorkflowRunner.cs:33-35`）与同一 `InFlightOutcome` 结构（`AiWorkflowRunner.cs:763-772`）。宏执行、重试、调度仍是同一个对象的方法，无法独立测试/替换，属于“看起来拆了、其实没拆”。

**B2 节点处理器的流式与参数逻辑跨文件重复。**
`LlmNodeHandler.RunStreamAsync`（`Components/Nodes/Basic/LlmNodeHandler.cs:117-150`）与 `AgentNodeHandler.RunStreamAsync`（`AgentNodeHandler.cs:100-133`）逻辑逐字相同（增量聚合 → done 帧取用量 → 零用量回退 → `Quota.CommitAsync`）；`BuildParameters`（`LlmNodeHandler.cs:225-240` 与 `AgentNodeHandler.cs:136-151`）同样是复制。每个 handler 文件拆得很干净，但共享行为没有收敛，是“碎片化散落、语义不内聚”。

**B3 事件录制装饰器三份复制。**
`AiEventRecordingPorts.cs` 内 `AiEventRecordingModelInvoker`（143-246）与 `AiEventRecordingAgentRunner`（248-351）的 `InvokeAsync`/`StreamCoreAsync` 除委托端口与 `ToolCalls` 字段外逐字重复；`AiEventRecordingToolInvoker`（353-457）也大量同构。差异仅在于端口类型与回放事件字段，本可通过泛型/委托统一。

**B4 参数 JSON 解析散落五处。**
`AiCompiledNode.StringParam/IntParam`（`Compile/AiCompiledWorkflow.cs:16-28`）、`AiNodeParams.*`（`Components/Nodes/AiNodeParams.cs:13-60`）、`RetryPolicy.FromNode`（`Runtime/RetryPolicy.cs:47-110`）、`AiNodeExecutionContext.BuildAliasOutputs`（`Runtime/AiNodeExecutionContext.cs:142-165`）、`AiWorkflowCompiler.ValidateNodes`（`Compile/AiWorkflowCompiler.cs:179-190`）都各自手写 `Params is {ValueKind: Object} && TryGetProperty(...)`。同一“读参数”语义被复制到 5 个文件，任一口径调整都会漏改。

### C. 无架构意识：长参数传递、跨数据靠参数堆

**C1 调度器方法参数多达 10~12 个。**
- `RunBranchAsync`（`AiWorkflowRunner.cs:499-511`）：`workflow, node, cursor, main, request, run, resume, resumeTargetNodeId, observer, lazyStreamNodes, ct, suppressFailFast` = **12**。
- `RunBranchesAsync`（558-568）= 10；`RunMacroAsync`（Macros.cs:63-73）= 10；`ExecuteLoopAsync`（Macros.cs:142-152）= 10；`ExecuteParallelAsync`（Macros.cs:242-252）= 10；`RunSubgraphPassAsync`（Macros.cs:386-396）= 10。
- 重试：`ExecuteSingleAttemptAsync`（Retry.cs:16-28）= 12、`ExecuteRetryLoopAsync`（Retry.cs:35-47）= 12、`ExecuteAttemptCoreAsync`（Retry.cs:117-128）= 11。
而 `AiWorkflowRunContext`（`Runtime/AiWorkflowRunModels.cs:140-170`）已封装 run 级事实，`AiNodeExecutionContext`（`AiNodeExecutionContext.cs:13-21`）已封装节点级执行上下文——说明项目本有“上下文对象”范式，却没有用于调度方法，导致 `workflow/request/run/observer/ct` 被一参数一参数地在层间搬运。

**C2 编译器校验全靠三元组长参数传共享集合。**
所有 `Validate*` 都签名为 `(Dictionary<string, AiCompiledNode> nodes, IReadOnlyList<AiCompiledEdge> edges, List<AiOrchestrationCompileIssue> issues)`（如 `AiWorkflowCompiler.cs:199-200、447-448、472-474、596-597、673-674、703-704、800-801`），共享可变 `issues` 列表跨方法累积。这是“跨模块数据靠长参数传递而非合理对象”的典型——应封装 `CompileContext`。

### D. 代码膨胀：超长方法、深层嵌套、重复控制流

**D1 `ExecuteAsync` 约 446 行、7 个嵌套局部函数。**
`AiWorkflowRunner.cs:52-497` 一个方法内定义 `EnqueueReady(180)`、`ResolvePositiveEdges(191)`、`SkipSubtree(211)`、`ResolveNegative(230)`、`ApplyFailureAsync(243)`、`WriteCheckpointAsync(261)`、`ApplyGateAsync(422)` 共 7 个局部函数；主循环内 `while + foreach` 套 5 层分支（预算闸 277-296、挂起 319-336、Loop 截断 338-350、墙钟 352-357、失败 359-370），终态收敛再走 `ResolveFinalStatus`（620-655）长 `if` 链。这种“一个方法一台状态机”的结构难以单测与定位缺陷。

**D2 入口/批跑方法重复前置与收口。**
`TryDispatchStreamAsync`（`AiOrchestrationRunner.cs:53-120`）与 `TryDispatchAsync`（123-177）在总闸检查、`contexts.PrepareAsync`、`CompileOrThrow`、`CreateRunAsync` 上完全重复；`BatchRunAsync`（`AiEvalService.cs:109-164`）与 `RunGraphBenefitAsync`（171-245）在“总闸校验 → set/cases 加载 → CreateRun → TryStart CAS → try/Complete(Failed) 收口”上重复。

**D3 分支门与预算控制流双实现。**
分支门零命中/默认边/负向剪枝在 `AiWorkflowRunner.ApplyGateAsync`（`AiWorkflowRunner.cs:422-496`）与 `Macros.RunSubgraphPassAsync`（`Macros.cs:495-521`）各写一遍；预算判定在 `AiWorkflowRunner.cs:277-296` 内联三处，另在 `Macros.BudgetExceeded/BudgetCode`（`Macros.cs:668-689`）再实现一遍。同一规则多实现，是控制流膨胀且易漂移。

### E. 架构腐化：破坏既有结构连贯性

**E1 整模块游离于上帝类门禁之外（最高优先级腐化）。**
`tests/MudAdmin.ArchTests/SourceHygiene/GodClassArchitectureTests.cs` 覆盖安装、文档、缓存、工作流、知识库、系统应用与宿主切片（文件头 `:19-23`、`DependencyLimits` `:152-185`、`DocumentsTypeBudgets` 等），但全文件对 `AiOrchestration` 的出现次数为 **0**（`grep -c AiOrchestration` = 0）。正因如此，A/B/C/D 中的所有超长方法、超依赖、长参数、可空依赖都**没有门禁拦截**——这是所有其他问题能长期存在的根因。

**E2 可空依赖 + 默认值，违反既定契约。**
`AiOrchestrationRunner`：`IOptions<AiReplayOptions>? replayOptions = null`（`AiOrchestrationRunner.cs:44`），运行期以 `replayOptions?.Value.PayloadMaxBytes ?? 65536`（:50）兜底；`AiCheckpointForkService`：`IAiOrchestrationRunContextProvider? contexts = null`（`AiCheckpointForkService.cs:60`），并在 `:141-143`、`:211-212` 保留“未装配则抛错/分支”。这直接冲突 `需求说明-05-AI.md:657`“不得有默认值参数、不得为可空引用类型”与根 `AGENTS.md` §10.4“AI 用例层不得把可选端口声明为可空或保留缺失分支；Null 实现就位”。

**E3 同一职责在两个类型各写一遍（第二事实来源）。**
`AiWorkflowRunRecorder` 由 `AiOrchestrationRunner.CreateRecorder`（`AiOrchestrationRunner.cs:440-442`）与 `AiCheckpointForkService.RunPreparedForkAsync`（`AiCheckpointForkService.cs:225-226`）**各自手工 `new`**；三元组校验 `EnsureTripleMatched`（Runner :448-462）与 `EnsureTripleAndNode`（Fork :294-311）重复；`SeedCanvas`（Runner :354-376）与 `BuildSeedCanvas`（Fork :376-409）重复；`CompileOrThrow`（Runner :298-310）与 `CompileCurrent`（Fork :281-292）重复；`TryCompleteFailedAsync` 两处各写（Runner :417-438、Fork :411-429）。职责边界因此模糊，改一处极易漏另一处。

**E4 运行语义借用对话语义（轻微）。**
运行入口用 `AiChatException`/`AiChatErrorCodes`（`AiOrchestrationRunner.cs:65,156,162,210,213,308`、`LlmNodeHandler.cs:54`、`AgentNodeHandler.cs:68` 等，共 7 个文件引用）表达编排运行错误。二者定义在 Contracts（`AiChatContracts.cs:10,71`）虽可编译，但“运行失败”与“对话失败”语义耦合，后续错误分类演进存在漂移风险。

---

## 四、解决方案（系统架构师视角）

### 4.0 总体原则

1. **先立门禁，再重构**：E1 是所有问题的根因。任何重构若不先补门禁，都会在下次迭代回流；因此 P0 先把 AiOrchestration 纳入 `GodClassArchitectureTests`（存量超限先“只减不增”登记），形成棘轮。
2. **保持行为等价**：全程以 `MudAdmin.Modules.AiOrchestration.Tests` + `backend/tools/gate.ps1` 回归，按 PR 小步推进，不改变对外契约与运行语义。
3. **上下文对象化，消除长参数**：复用已有 `AiWorkflowRunContext`/`AiNodeExecutionContext` 范式，为调度层新增 `BranchExecution` 上下文，为编译层新增 `CompileContext`。
4. **职责单一 + 单一实现点**：把“校验 / 调度 / 宏 / 重试 / 评测 / 录制 / 生命周期/ 三元组校验”各自收敛到唯一协作者。

### 4.1 P0 —— 止血：把 AiOrchestration 纳入上帝类门禁

在 `GodClassArchitectureTests` 新增 `AiOrchestrationCoreDir = @"modules\AiOrchestration\Core"` 切片，规则与既有切片一致：

- **单类型有效行预算**（同名 partial 合并统计，口径同 `EffectiveCodeLines`）：`AiWorkflowCompiler ≤ 400`、`AiWorkflowRunner ≤ 500`、`AiEvalService ≤ 400`、`AiOrchestrationRunner ≤ 300`、`AiCheckpointForkService ≤ 300`；存量超限先进 `AiOrchestrationTypeWhitelist`（只减不增），重构后再下调。
- **构造依赖预算 + 必选无默认值无空**（复用 `ConstructorDependencyOffenses`）：入口/编排类 ≤ 8，门面类 ≤ 6；显式断言“默认值”“可空引用”违规（可直接抓住 E2 的 `replayOptions=null`/`contexts=null`）。
- **单方法有效行上限 120**（复用 `MethodLengthScan`，与 Documents/Caching 同口径），存量超长方法（`ExecuteAsync` 等）先登记白名单。
- **新增类型必须登记预算**（复用“未登记即红”金丝雀），防止新增大类型逃逸。
- 配套 `AiOrchestration` 的“服务定位 / 运行态可变字段”检查（复用现有判据）。

> 交付：门禁先红（暴露全部存量违规）→ 逐项登记白名单 → 重构时同步下调 → 最终清空白名单。此步骤不改业务代码，风险最低，却锁定后续所有重构的收敛方向。

### 4.2 P1 —— 拆上帝类

**（1）`AiWorkflowCompiler` → 规则链 + 上下文对象**
- 新增 `CompileContext`：`{ Dictionary<string,AiCompiledNode> Nodes; List<AiCompiledEdge> Edges; Dictionary<string,AiWorkflowVariable> Variables; IReadOnlySet<string> AllowedRoots; List<AiOrchestrationCompileIssue> Issues; }`，替代 `(nodes, edges, issues)` 长参数（解决 C2）。
- 把 18 个 `Validate*` 按领域收敛为独立规则类型，统一接口：
  ```csharp
  internal interface IAiCompileRule { void Validate(CompileContext ctx); }
  ```
  分解为：`NodeIdentityRule`（nodes/params）、`EdgeRule`（边语义/自环/重复）、`ScopeRule`（parentId/宏结构/Loop 终止）、`TopologyRule`（Begin/可达性/分层环/终态/fan 配对）、`InputBindingRule`（dataFrom/inputMap）、`TemplateReferenceRule`（模板/条件引用）、`RetryPolicyRule`。`AiWorkflowCompiler` 只保留 `Compile()` 组装 + `BuildExecutable()`，行数目标 ≤400。
- 可达性 BFS 在 `ValidateMacroStructure`（:398-411）与 `ValidateReachabilityAndCycles`（:606-617）重复，抽 `GraphReachability.ComputeReachable(edges, roots)` 单一实现。

**（2）`AiWorkflowRunner` → 调度器只留“就绪推进 + 收口”**
- 宏执行抽为 `IAiMacroExecutor`，`LoopMacroExecutor` / `ParallelMacroExecutor` 各自实现（`ExecuteLoopAsync`→Loop，`ExecuteParallelAsync`→Parallel），承接 `RunMacroAsync` 的分派（Macros.cs:87-91）。
- 重试编排抽为 `AiNodeAttemptExecutor`（承接 Retry.cs），对外暴露 `Task<InFlightOutcome> ExecuteAsync(BranchExecution exec, RetryPolicy policy)`。
- 分支门选路抽为 `AiBranchRouter`（承接 `ApplyGateAsync`、`RunSubgraphPassAsync` 的 gate 段，消除 D3 双实现）。
- 新增 `BranchExecution` 上下文对象封装 `{ AiCompiledWorkflow Workflow; AiWorkflowRunRequest Request; AiWorkflowRunContext Run; AiCanvasState Canvas; int Cursor; bool AllowStreaming; IAiRunObserver? Observer; CancellationToken Ct; }`，替换 10~12 长参数（解决 C1）。`ExecuteAsync` 目标 ≤120 行（仅保留主循环 + `ResolveFinalStatus`），把 D1 的 7 个局部函数迁为私有方法/协作者。

**（3）`AiEvalService` → 门面 + 协作者**
拆为：`AiEvalSetBuilder`（`CreateSetFromRunAsync`/`BuildCaseFromRunAsync`/`ExtractTerminalContent`）、`AiEvalBatchRunner`（`BatchRunAsync` 主体 + `ExecuteAndCompleteAsync` + `RunOneAsync`）、`AiEvalJudge`（`JudgeAsync`/`ParseJudgeResult`/`BuildJudgePrompt`）、`AiEvalReportComposer`（`BuildReport`/`BuildReportWithBenefit`/`BuildNotRecommended`）、`AiEvalJsonCodec`（`ParseInput`/`ParseExpected`/`SerializeInput`/`JsonElementToObject`）。`AiEvalService` 仅做门面编排，依赖数降到 ≤6（每个协作者 2~3 依赖）。

### 4.3 P2 —— 去重与单一实现点

- **节点处理器共享管道**：新增 `AiNodeStreamPump.PumpAsync(...)` 统一“增量聚合 → done 用量 → 零回退 → Commit”（消除 B2 的 `RunStreamAsync` 复制）；新增 `AiNodeModelParameters.Read(AiCompiledNode)` 单点（消除 B2 的 `BuildParameters` 复制）。
- **事件录制装饰器泛型化**：以 `AiEventRecordingDecorator<TInner, TRequest, TResult>` 或委托注入统一 Model/Agent 录制骨架，`StreamCoreAsync` 抽公共基类（消除 B3）。
- **参数解析单一入口**：统一到 `AiNodeParams`（或 `AiCompiledNode` 扩展方法择一），删除其余手写 `TryGetProperty`（消除 B4）。
- **运行生命周期收口**：新增 `AiWorkflowRunLifecycle`（CreateRun/TryStart CAS/Finalize/TryCompleteFailed）与 `AiCompiledWorkflowGuard`（三元组校验），Runner 与 ForkService 共用；`AiWorkflowRunRecorder` 改由 `IAiWorkflowRunRecorderFactory` 注入创建，消除两处 `new` 与重复实现（消除 E3、D2 的入口重复）。
- **修可空依赖**：`replayOptions`、`contexts` 改为必选注入；确实存在“未装配”场景时按根 `AGENTS.md` §8.2 用 `RemoveAll + Add` 提供明确 Null 实现并在必须失败处抛业务异常（消除 E2）。
- **语义净化（可选）**：新增模块内 `AiOrchestrationException` 承接运行错误语义，在编排层边界统一映射到 `AiChatException`（消除 E4 的语义混用），保持对上层契约兼容。

### 4.4 目标结构（重构后）

```
modules/AiOrchestration/Core/
  Compile/
    AiWorkflowCompiler.cs            // 门面：组装规则链 + BuildExecutable（≤400）
    CompileContext.cs                // 校验上下文对象
    Rules/                           // IAiCompileRule 各领域规则（Node/Edge/Scope/Topology/Input/Template/Retry）
    GraphReachability.cs             // 可达性单一实现
  Runtime/
    AiWorkflowRunner.cs              // 调度器（≤500，ExecuteAsync ≤120）
    Scheduling/BranchExecution.cs    // 调度上下文对象
    Scheduling/AiNodeAttemptExecutor.cs // 重试编排
    Macros/IAiMacroExecutor.cs + LoopMacroExecutor + ParallelMacroExecutor
    AiBranchRouter.cs                // 分支门选路单一实现
    Eval/ AiEvalSetBuilder / AiEvalBatchRunner / AiEvalJudge / AiEvalReportComposer / AiEvalJsonCodec
    Lifecycle/AiWorkflowRunLifecycle.cs / AiCompiledWorkflowGuard.cs
  Persistence/ AiWorkflowRunRecorder.cs (+ 工厂)
  Components/Nodes/AiNodeStreamPump.cs / AiNodeModelParameters.cs // 共享管道
```

---

## 五、迁移步骤与验证

| 阶段 | 内容 | 验证 |
|---|---|---|
| P0 | 新增 AiOrchestration GodClass 门禁（含存量白名单） | `dotnet test tests/MudAdmin.ArchTests --filter "FullyQualifiedName~GodClass"` 先红后绿；`backend/tools/gate.ps1` |
| P1-a | 编译器规则链 + `CompileContext` | 编译器单测全绿；删除超长方法白名单项 |
| P1-b | 调度器抽 `BranchExecution`/宏/重试/分支门 | `AiOrchestration.Tests` 回归 + `ExecuteAsync ≤120` 门禁 |
| P1-c | `AiEvalService` 拆协作者 | 评测相关单测（BatchRun/GraphBenefit/Judge）回归 |
| P2 | 去重（流管道/录制装饰器/参数解析/生命周期）+ 修可空依赖 | 全量 `gate.ps1`；可空/默认依赖门禁转绿；白名单清零 |

**回滚与风险**：每阶段独立 PR、行为等价、门禁白名单“只减不增”；对含并发/宏/重试的改动补充特征化测试（characterization test）锁定现有行为后再重构。

---

## 六、结论

AiOrchestration/Core 的算法内核（DSL 编译、DAG 调度、检查点续跑、确定性回放）设计有清晰语义与大量注释，问题不在“功能正确性”，而在**结构治理缺位**：整模块没有纳入既有的上帝类门禁（E1），于是累积出 1041 行的编译器、1822 行的调度大类、446 行的单方法、12 项构造依赖、10~12 参数方法、可空依赖与多处复制实现。推荐的落地路径是“**P0 先补门禁止血（最高性价比、零业务风险）→ P1 按上下文对象与规则/协作者拆解上帝类 → P2 收口重复实现与可空依赖**”，使该模块回到与 Workflow/Knowledge 等切片一致的架构约束之下。

---

## 七、多维方案评审结论

> 评审时间：2026-12-28；评审基线：当前工作区源码（行数经 `[System.IO.File]::ReadAllLines` 复核）、`backend/tests/MudAdmin.ArchTests` 与 `backend/tests/MudAdmin.Modules.AiOrchestration.Tests`（基线：编排用例 277/277 全绿、GodClass 切片 87/87 全绿、solution 构建 0 错误）。以下结论均以本次复核为唯一依据。

### 7.1 产品经理视角

**问题真实性核验。** 逐条抽查 A1–A4、B1–B4、C1–C2、D1–D3、E1–E4：核心类型行数与文档完全一致（`AiWorkflowCompiler.cs` 1041、`AiWorkflowRunner` 773+787+262=1822、`AiEvalService.cs` 726、`AiOrchestrationRunner.cs` 483、`AiCheckpointForkService.cs` 458、`AiEventRecordingPorts.cs` 458）；构造依赖数（12/12/10）、`ExecuteAsync` 约 446 行、`RunBranchAsync` 12 参等关键事实全部复现；`GodClassArchitectureTests` 对 `AiOrchestration` 的命中数经全文件检索仍为 **0**。结论：**问题清单真实，无臆测成分**。

**方案必要性。** 项目未发布、无历史数据兼容负担，本次属于纯内部质量投资，时机最优。风险集中在 DAG 调度内核（宏/重试/检查点续跑），但该内核是内部实现细节，用户可感知面（FR-15 的运行状态码、SSE 事件帧、挂起/恢复体验）由方案“行为等价”原则保护。若继续拖延，该模块会与既有 Workflow/Knowledge 切片形成长期治理落差，后续每次改动都在放大回归成本——**重构必要**。

**业务逻辑完整性。** 编译→运行→检查点/分叉→评测→回放链路完整，未发现需求维度缺失；运行期错误码体系（`AiOrchestrationRunCodes`，含预算类收敛为 `NeedsAttention` 的设计）与人工挂起三动作（工具审批/填表/审批）语义自洽。唯一建议：把对外契约固化进回归基线——`AiNodeExecutionData`/`AiWorkflowRunResult`/`AiCanvasState` 的字段形状、错误码字面量（尤其 `AttentionCodes` 成员）不得在重构中被顺手改写。

**是否当前能力下的最优解。** 是。“P0 门禁 → P1 拆类 → P2 去重”与仓库既有切片治理路径同构，且不依赖任何未就绪能力。两点流程调整建议：（1）P0 首次提交**即携带白名单使门禁转绿**，避免“先红后绿”导致分批提交期间 CI 阻塞；白名单以结构化清单登记并注释“只减不增”，由测试锁定。（2）P1-b（调度器拆分）风险最高，动刀前先补特征化测试（见 7.4），把 277 个既有用例当作唯一安全网。

### 7.2 系统架构师视角

**前后端逻辑闭环。** 对外契约面边界清楚：`framework/MudAdmin.Api.Contracts/Ai/AiOrchestrationPorts.cs` 与 `AiOrchestrationContracts.cs`（含 `IAiOrchestrationRunContextProvider` 等端口）+ `AiOrchestrationStreamObserver`（SSE 转发，`IAiRunObserver.AcceptsStreaming` 判定延迟流式）。本方案全部改动都落在 `modules/AiOrchestration/Core` 内部类型，**契约层与宿主组合根不动即可保证前后端闭环成立**。需在重构中冻结的运行时契约：节点事件回调顺序（started → streaming/finished/retry/failed）、检查点三元组（dsl_hash/schema/compiler）校验语义、`AiNodeExecutionData` 与 `AiWorkflowRunResult` 字段、运行错误码取值。

**架构合理性。** 新增的 `CompileContext`、`BranchExecution`、`IAiCompileRule`/`IAiMacroExecutor`/评测协作者均是仓库既有范式的复用（上下文对象、规则接口、构造注入），不是新发明；目标结构与 Workflow/Knowledge 切片同构，DI 装配只需在 `AiOrchestrationModule` 追加注册，不需要改宿主。拆分后单类职责与行数预算明确，可独立编译/替换/单测，解决 B1“物理切分≠职责隔离”。

**与现有架构的兼容性。** “未发布、可一步到位”的约束成立，已做两项具体核实：其一，`AiReplayOptions` 已由 `AiOrchestrationModule` 的 `services.AddOptions<AiReplayOptions>()` 注册，`replayOptions` 改为必选注入在 DI 上可行；其二，`IAiOrchestrationRunContextProvider` 已在 `framework/MudAdmin.AI/AiServiceCollectionExtensions.cs:192` 注册为 Scoped，因此 `AiCheckpointForkService` 中“`contexts == null` 则报错/走分支”的代码在生产装配下**实际不可达**，改必选并删除死分支不改变线上行为。结论：**兼容成立，E2 修复无隐藏地雷**。

**补充约束。** 建议把“新增内部类型必须登记预算 / 必须在本模块装配注册”写成显式规则，防止拆分过程中产生新的门禁逃逸口（例如新增 300 行大类不在预算表内）。这与 P0 的“未登记即红”金丝雀配套。

### 7.3 高级程序员视角

**重复与冗余确认。** B2、B3、B4、D2、D3、E3 逐条复核成立。补充三点文档未完全展开的量化事实：

- B4 的手写参数 JSON 读取实为 **6 处**而非 5 处：第 6 处是 `AiCompiledWorkflow.StringParam/IntParam`（`Compile/AiCompiledWorkflow.cs:16-28`），收口到 `AiNodeParams` 单一入口时应一并处理。
- D3 的预算/门闩实现实为 **5 份**：`AiWorkflowRunner.ExecuteAsync` 内联 3 处（节点数/token/墙钟）+ `Macros.BudgetExceeded/BudgetCode` 2 处工具方法（`AiWorkflowRunner.Macros.cs:668-689`）；分支门零命中逻辑另有 `ApplyGateAsync` 与 `RunSubgraphPassAsync` 两份。
- E3 的跨类复制共 **5 组 9 处**：`new AiWorkflowRunRecorder` ×2、三元组校验 ×2、种子画布 ×2、编译获取 ×2、失败收口 ×2——这是最典型的“改一处漏另一处”隐患。

**潜在冗余补充。** 两个 Basic 节点处理器的差异仅在注入端口与参数键名，其执行骨架（流式聚合 → done 用量 → 零回退 → Commit）可提取共用管道；事件录制三个装饰器的差异仅在委托端口与回放字段，可提取泛型骨架。另注意 `RetryPolicy.FromNode`（`Runtime/RetryPolicy.cs:47-110`）与编译器重试校验是“同一份 JSON 读两遍、一处解析一处校验”，收口时按“解析一次、结果传递”处理，避免双口径漂移。

**结论。** 冗余真实、收敛收益明确。建议实施顺序按风险递增：先做零行为风险的单点化（参数解析、节点流管道），再做结构性拆分（编译器规则链、调度器协作者），最后做生命周期收口与可空依赖修复。

### 7.4 质量保障视角

**测试资产盘点。** 现有 **277** 个编排用例已覆盖主要行为面（编译器 32 + 宏编译 18、Runner 35 + 宏 16 + 重试 11、编排入口 17、分叉 8、评测 8 + 图谱收益 5、回放 12+5+2、事件录制 5 等）；`GodClassArchitectureTests` 提供构建门禁与 87 个切片用例；`backend/tools/gate.ps1` 分 Fast/Full/Nightly 三档（Fast = 构建 + 全量测试）。基线全绿、耗时可控（277 例约 5s、87 例约 8s），**具备可落地的回归基座**。

**可落地性判断。** 方案整体可落地，但有三处缺口需在实施中补强：

1. **缺状态机级特征化用例。** 现有用例偏节点/分支粒度，`ExecuteAsync` 的终态收敛矩阵没有直接锁定。拆 446 行主循环前，先补：拓扑可达但全部路径被跳过、无任何终态可达、节点数/token/墙钟三类预算越限、人工挂起后恢复、Loop `maxIterations` 截断保留部分结果、并行分支部分失败合并。建议以特征化测试形式先固化现状行为，再重构。
2. **缺“白名单只减不增”的机器化校验。** 否则棘轮形同虚设。建议在 ArchTests 中对白名单做快照断言（条目数或内容哈希），并在 P1/P2 各阶段核减条目。
3. **缺黄金样例锚点。** 建议固定一个含 Begin/LLM/条件门/Loop/Parallel/Message 的 DSL，对 `AiCompiledWorkflow` 关键字段（节点/边/作用域）与运行后的 `AiCanvasState` 快照断言，作为跨阶段“行为等价”的客观证据。

**分阶段最小验证集。** P0：ArchTests GodClass（87 → 增长）；P1-a：编译器 + 宏编译 50 例；P1-b：Runner/宏/重试/编排 79 例；P1-c：评测/图谱收益/回放相关 30 例；P2：全量 277 例 + ArchTests 全量 + `gate.ps1` Fast。任一阶段耗时相对基线（5s/8s）不得显著劣化，白名单条目数不得增加。

### 7.5 评审汇总

| 视角 | 核心结论 | 是否同意按原方案执行 |
|---|---|---|
| 产品经理 | 问题真实、重构必要、时机最优；P0 首提交需带白名单转绿 | 同意，附 1 项流程调整 |
| 系统架构师 | 契约面清晰、DI 可行性已核实、一步到位兼容成立 | 同意 |
| 高级程序员 | 冗余成立；B4 实为 6 处、D3 实为 5 份、E3 实为 5 组 9 处 | 同意，按“低风险单点化优先”排序 |
| 质量保障 | 方案可落地；需补状态机特征化用例、白名单棘轮、黄金样例 | 同意，附 3 项补强 |

**总评**：四视角一致通过。原方案的问题定性、阶段划分与目标结构无需方向性修改，仅需落实上述流程与测试补强项；随后按 P0→P1-a→P1-b→P1-c→P2 分批次实施，每批独立回归、独立提交。

---

## 附录：证据索引（文件:行号）

- 上帝类/依赖：`AiOrchestrationRunner.cs:32-44`、`AiCheckpointForkService.cs:48-60`、`AiEvalService.cs:22-32`、`AiWorkflowCompiler.cs:57-124`、`AiWorkflowRunner.cs:52-497`
- 模块化幻象：`AiWorkflowRunner.Macros.cs:17`、`AiWorkflowRunner.Retry.cs:14`、`LlmNodeHandler.cs:117-240`、`AgentNodeHandler.cs:100-151`、`AiEventRecordingPorts.cs:143-457`、`AiCompiledWorkflow.cs:16-28`
- 长参数：`AiWorkflowRunner.cs:499-511`、`Macros.cs:63-73/142-152/242-252/386-396`、`Retry.cs:16-28/35-47/117-128`、`AiWorkflowCompiler.cs:199-200`
- 代码膨胀：`AiWorkflowRunner.cs:180-496,620-655`、`Macros.cs:495-521,668-689`、`AiEvalService.cs:109-245`、`AiOrchestrationRunner.cs:53-177`
- 架构腐化：`GodClassArchitectureTests.cs:19-185`（无 AiOrchestration）、`AiOrchestrationRunner.cs:44,50`、`AiCheckpointForkService.cs:60,141-143,211-212`、`AiOrchestrationRunner.cs:440-442` vs `AiCheckpointForkService.cs:225-226`、`需求说明-05-AI.md:657`
---

## 八、2026-12-29 实施状态与复验记录

> 实施与复验时间：2026-12-29。§七 中「编排用例 277/277、GodClass 切片 87/87」为 2026-12-28 评审时点快照；P0/P1/P2 落地后编排用例已增至 283，本轮再补 4 例配置回归（见 8.4）；GodClass 切片当前为 97 个用例。

### 8.1 文档任务完成度核对

- P0 门禁：`GodClassArchitectureTests` 的 AiOrchestration 切片已生效，覆盖模块全部 `.cs`（类型行预算、构造依赖预算、单方法 ≤120 行、超长方法白名单只减不增、新增文件未登记即红的金丝雀）。
- P1-a / P1-b / P1-c：编译器规则链 + `CompileContext`、调度器 `BranchExecution`/宏/重试/分支门拆分、评测协作者拆分均已实施；未发布约束下未保留过渡/兼容方案。
- P2：流管道、录制装饰器、参数解析、生命周期去重与可空依赖收口完成。
- 前后端闭环：契约层 `framework/MudAdmin.Api.Contracts/Ai/*` 与前端 `packages/ai/src/views/components/orchestration-pending-card.vue`、`pending-action-card.vue` 的字段口径一致（`title`/`summary`/`formSchemaJson`/`requiredFields`，按 `runId` 分流恢复卡片），未发现后端断链。

### 8.2 当前基线（2026-12-29）

| 验证项 | 结果 |
|---|---|
| `dotnet test MudAdmin.Modules.AiOrchestration.Tests` | 287/287 全绿（net10.0 与 net11.0 双目标） |
| `dotnet test MudAdmin.ArchTests`（全量） | 329/329 全绿（其中 GodClass 切片 97/97） |
| `dotnet build backend/MudAdmin.slnx` | 0 错误（构建输出 26 条存量警告） |

### 8.3 本轮代码审查发现与修复清单

**功能缺陷（7 项）**

1. `AiEventRecordingPorts.ConfirmAsync` 把消费端取消当确认失败，误落 `ProposalConfirmed(Success:false)`：新增带过滤的 `catch`，与工具调用口径一致。
2. 挂起 SSE 帧与待办快照丢失提案明细（Id/Title/Format/DetailsJson/ToolKey）：`AiNodeSuspend` 增加单一转换方法 `ToStreamPendingAction()`，供 `AiOrchestrationStreamObserver.SuspendedAsync` 与 `AiOrchestrationRunner.GetPendingSnapshotAsync` 共用，并删除原有重复的 `MapPendingAction`。
3. `LeaseSeconds` 默认值（120）小于 `NodeTimeoutSeconds`（300）：执行期只在检查点边界续租，长节点会被宿主按失联回收。默认值与 `appsettings.Shared.json` 同步改为 600，并在 `GetValidationError` 增加「租约必须大于节点超时」的启动校验。
4. 评测标题截断 off-by-one：`AiEvalSetBuilder.BuildTitle` 先截到列长再补省略号会写出 201 字符；改为截到 `TitleMaxLength-1` 再补「…」。
5. 策略标签拼接后可能超过 `varchar(128)`：`AiEvalBatchRunner` 两个入口统一经 `BuildStrategyLabel` 截断。
6. `AiEvalController.RunDetail` 在评测集缺失时短路跳过归属校验：改为 `set is null || !CanAccess(set)`，悬垂运行同样拒绝。
7. `AiCompiledWorkflow.Terminals` 无消费者且原口径把宏子节点计入终态，与「顶层无出边」口径不一致：移除该属性及编译器内两处配套死局部。

**冗余与死代码（7 项）**：`AiWorkflowRunner` 构造末尾重复 `_logger = logger;`；`AiVariableTemplateRenderer` 从未读取的 `_timeProvider` 字段；`IAiMacroExecutor.cs` 中无人调用的 `AiMacroSupport.IsMacro` 及连带 using；`SysAiEvalCase.JsonMaxLength`、`SysAiEvalRun.ModelKeyMaxLength` 两个无引用常量；`BranchRule` 中永假的 `!group.Any()` 分支（GroupBy 组恒非空）。

**代码卫生（2 项）**：`AiWorkflowRunSession` 同行双语句拆分；`LlmNodeHandler` 多余缩进一级。

**明确保留**：`TryStartAsync` 等 CAS-miss 分支在生产装配下不可达，但含日志与返回语义，删除会改变对外行为，予以保留；两份前后端核查报告中的其余条目（admin 图谱收益接线、部分字段口径）属前端或低风险项，本轮未改动。

### 8.4 门禁适配与新增强化

本轮功能修复需要新增有效代码行，而 GodClass 切片对五个文件设有行预算且预算只减不增，因此做了等量回收、未调整任何预算：`AiWorkflowRunSession` 取消批处理中间局部；`AiEvalBatchRunner` 的标签截断收成单行表达式；`AiEventRecordingPorts` 的两个 Recorder 改为主构造函数；`AiWorkflowRunModels` 压缩转换方法与若干接口声明；`AiOrchestrationOptions` 合并同组非负校验。最终 GodClass 97/97 全绿，超长方法白名单仍为空。

另新增 `backend/tests/MudAdmin.Modules.AiOrchestration.Tests/Runtime/AiOrchestrationOptionsTests.cs`（4 例）：锁定默认租约大于节点超时、租约不大于节点超时的启动拒绝、非负预算项校验，防止该缺陷复发。
