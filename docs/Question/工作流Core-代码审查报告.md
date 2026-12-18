# Workflow/Core 代码审查报告

> 审查日期：2026-12-17
> 审查范围：`backend/modules/Workflow/Core`（约 322 个 `.cs` 源文件，约 3.8 万行，不含 `obj/` 自动生成文件）
> 审查维度：上帝类 / 模块化幻象 / 无架构意识 / 代码膨胀 / 架构腐化
> 审查方式：静态阅读 + 结合 `backend/AGENTS.md`、`GodClassArchitectureTests`（G_GOD_W1~W3）、`WorkflowStructureArchitectureTests`、`MudAdmin.Modules.Workflow.Core.csproj` 等既有门禁交叉验证。**本次只读审查，未修改任何代码。**

---

## 一、总体结论

工作流 Core 是整个仓库里**重构成熟度最高**的模块之一：`WorkflowEngine` 是纯委派门面（193 行），引擎推进逻辑按职责拆成 `Application/Engine/` 下十余个协作者（`WorkflowInstanceStarter`、`WorkflowNextTaskPlanner`、`WorkflowTaskCompletionService`、`WorkflowAdvancementService`、`WorkflowInterventionService` 等），节点执行用了 `IWorkflowNodeHandler` + `WorkflowNodeHandlerRegistry` 的**策略模式**，表单校验 `Forms/Validation` 与条件表达式 `Domain/Conditions` 也都是**真实的按职责拆分**。模块引用面干净（csproj 只依赖 SharedKernel / Api.Contracts / Infrastructure.Abstractions），没有 `DateTime.Now`、没有裸 `new JsonSerializerOptions`，`ISelect` 只出现在 `Persistence/` 与 `ReadModels/`——这些都**符合或优于**硬约束基线。

但仍存在若干**结构性隐患**，主要集中在四类：

1. **文件级"命令/查询大杂烩"**：`FlowEngineCommands.cs`（21 个 Command + 21 个 Handler）、`FlowFormQueryHandlers.cs`（12 个 Query Handler）、`FlowFormCommands.cs`（9 个）、`FlowDefinitionCommands.cs`（8 个）把大量用例塞进单文件。单个 Handler 虽薄，但**文件级职责过载**，且与 `backend/AGENTS.md` 明文"查询处理器一个 Handler 一文件"的既有惯例冲突。
2. **门禁盲区（最需重视）**：`GodClassArchitectureTests.G_GOD_W1` 的依赖上限只覆盖**组合根里被 `services.AddScoped<Impl>()` 显式注册、且登记进 `DependencyLimits` 的 14 个类型**；`CheckConstructor(name, null)` 对未登记类型**不做依赖数判定**（见金丝雀 `GodClassArchitectureTests.cs:596-599`）。而 **Mediator 源生成注册的 Command/Query Handler 根本不在解析范围内**，`ExecuteFlowFormCommandHandler` 因此带着 **9 个业务协作者（共 10 个构造参数）**越过了依赖上限门禁。
3. **超长方法**：`WorkflowInterventionService.MigrateAsync`（约 220 行）、`FlowDefinitionRules.Structure`（约 190 行）、`WorkflowFormSchemaValidator.ValidateNodes`（约 158 行 + 4 个布尔开关）三段方法内部串行堆叠了十余个校验/写入步骤。
4. **表单校验静态类仅受"单文件行数"约束**：`WorkflowStructureArchitectureTests` 只卡单文件 ≤600 行，`Forms/Validation` 六个 `static` 工具类**不进**任何"单类型有效代码行"预算表；`WorkflowFormSchemaValidator` 恰好 600 行，已顶到文件级上限，但类型/方法复杂度不被守护。

| 维度 | 风险等级 | 概况 |
| --- | --- | --- |
| 上帝类 | 🟡 中 | 文件级上帝（21/12/9 个用例聚合）明显；`MigrateAsync` 超长方法；无"类型级"上帝（引擎已拆净） |
| 模块化幻象 | 🟡 中 | Command/Query 聚合文件违反"一 Handler 一文件"；但 Forms/Validation、Conditions、Engine 拆分真实 |
| 无架构意识 | 🟠 中高 | `ExecuteFlowFormCommandHandler` 9 业务依赖绕过门禁；`CreateAsync` 11 参等长参数、上下文逐层散传 |
| 代码膨胀 | 🟡 中 | `MigrateAsync`/`Structure`/`ValidateNodes` 超长方法；`ChangeHandlersAsync` switch；重复样板 |
| 架构腐化 | 🟢 低 | 引用面干净、时间/JSON/ISelect 合规；扣分仅在聚合文件破坏既有结构连贯性与门禁盲区 |

---

## 二、逐项问题清单

### 1. 上帝类（职责过载 / 方法过多 / 分支过密）

#### 1.1 【中】`FlowEngineCommands.cs` —— 21 个 Command + 21 个 Handler 的单文件

`Application/Runtime/FlowEngineCommands.cs`（483 行）在一个文件里定义了 **21 个 `sealed record ...Command` 与 21 个 `...CommandHandler`**：`StartFlow`、`CompleteFlowTask`、`Terminate`、`Cancel`、`Invalid`、`Activate`、`UpdateVariable`、`FlowTaskOperation`、`Delete*`、`BackProcess`、`UpdateTaskAssignee`、`Urge`、`TakeBack`、`Claim`、`Jump`、`Revive`、`Migrate`、`MarkFlowCcRead`、`BatchApprove` 等。

每个 Handler 都很薄（多数二十行内转发 `WorkflowEngine`），职责单一，这点值得肯定；但**文件本身已成为"办理写侧命令总线"**，任何人查/改一个用例都要在近 500 行里翻找，且新增用例继续堆进来会同步放大。这与模块自己文档化的"查询处理器一个 Handler 一文件"惯例方向相反。

**建议**：按子域/聚合拆分（如 `FlowTaskCommands`〔办理/退回/拿回/认领/协作〕、`FlowInstanceLifecycleCommands`〔终止/撤销/作废/挂起/删除〕、`FlowAdminInterventionCommands`〔跳转/复活/迁移〕、`FlowBatchCommands`），使单文件回落到"一组内聚用例"规模。

#### 1.2 【中】`FlowFormQueryHandlers.cs` —— 12 个 Query Handler 单文件

`ReadModels/FlowFormQueryHandlers.cs`（455 行）内含 **12 个 `IQueryHandler`**（Page/Detail/References/VersionHistory/Fields/VersionDesign/Published/StartableFormDefinitions/StartableDefinitionForm/InstanceForm/RemoteOptionSources/RemoteOptions）。同类问题还有 `FlowIntegrationQueryHandlers.cs`（6 个）、`FlowFormDataQueryHandlers.cs`（4 个）、`FlowDefinitionQueryHandlers.cs`（4 个）、`FlowCategoryQueryHandlers.cs`（4 个）。

**这直接违反 `backend/AGENTS.md`「扩展模块范式 · 工作流」明文**："**查询处理器一个 Handler 一文件**"。当前实态是"复数 Handler 聚合"，属于模块化幻象的一种（见 §2.1）。

**建议**：把 `FlowFormQueryHandlers.cs` 按用例拆成 `GetFlowFormPageQueryHandler.cs`、`GetStartableFormDefinitionsQueryHandler.cs` 等一文件一 Handler；其余聚合文件同样处理。

#### 1.3 【中】`WorkflowInterventionService.MigrateAsync` —— 约 220 行超长方法

`Application/Engine/WorkflowInterventionService.cs:178-401`。单方法内串行完成：运行态/挂起校验 → 定义/目标版本加载与同源校验 → 顺签/令牌/边界等待前置校验 → 节点映射与落点白名单 → 表单绑定一致性 → 任务批量改写 → 旧事件等待取消 → 新等待行登记 → 令牌改写（含 CAS）→ 实例改写 → 单据投影改写 → 历史留痕写入 → 业务状态回写。十几段"读写同一批聚合"的动作挤在一个方法里，读起来负担重、局部变量多（`mapped/tokenTargets/taskTargets/targetBindings` 等）。

**建议**：按"**校验**（纯只读、可单测）→ **构建迁移计划对象**（`MigrationPlan`）→ **应用计划**（逐聚合写入）"三段拆分；校验段可提炼为独立 `WorkflowMigrationValidator` 返回问题清单，`MigrateAsync` 只做计划装配与落库编排。

#### 1.4 【中】`FlowDefinitionRules.Structure` —— 约 190 行顺序校验

`Domain/FlowDefinitionRules.cs:17-207`。一个方法内联了：模型归一、flowCode/节点非空、跳转存在性、单开始节点、节点编码唯一、网关跳转唯一性（内嵌 `switch(node.NodeType)`）、事件节点约束、"同节点不可同时通过/退回到多个中间节点"、目标节点存在性、无用跳转……末尾才转调已抽出的 `EnsureJoinTopology/EnsureDecisionConfigsValid/EnsureExpressionsValid/EnsureAssigneesValid`。首段仍然是**一锅粥式的顺序 if 链**。

**建议**：把首段也拆成 `NormalizeModel`、`ValidateNodes`、`ValidateSkips`、`ValidateEventNodes`、`ValidateBetweenSkipUniqueness` 等命名子步骤，`Structure` 变成顺序调用清单（顺带让每个失败文案可单测）。

#### 1.5 【低-中】`WorkflowFormSchemaValidator.ValidateNodes` —— 递归 + 4 个布尔开关

`Application/Forms/Validation/WorkflowFormSchemaValidator.cs:201-359`，方法约 158 行，带 `allowPrimitives / allowCalculate / insideSubForm / validateControlTargets` 四个布尔开关，内部对 billCode / upload / remoteSelect / control / validate / children / subRule 层层 `if` 处理并递归。这是"一个方法靠开关切换多种走法"的典型膨胀形态（见 §4.1）。

#### 1.6 【低】`WorkflowIntegrationRepository` —— 单仓储承载 3 类聚合

`Persistence/WorkflowIntegrationRepository.cs`（481 行）同时实现 `FlowTrigger`（触发器）、`FlowTriggerRecord`（执行记录）、`FlowConnector`（连接器）三类聚合的读写与清理。仓储方法数量偏多，接口 `IWorkflowIntegrationRepository` 也相应肥大。

**建议**：至少按聚合拆文件（`WorkflowTriggerRepository` / `WorkflowConnectorRepository`，执行记录并入触发器仓储），对外仍可由一个组合接口暴露。

#### 1.7 【正面】引擎协作者职责内聚、门面纯净

`WorkflowEngine`（193 行）全为一行委派，`WorkflowTaskAssignmentService`（"只回答这条待办归谁办"）、`WorkflowNextTaskPlanner`（"生成下一节点待办/等待行"）、`WorkflowAdvancementService`（"关闭待办→生成下一节点后半段")语义边界清晰，`WorkflowTaskWriter`/`WorkflowNotifier` 单一职责。**方法虽多但都是同一职责族**，不构成类型级上帝。这是本模块最健康的部分。

---

### 2. 模块化幻象（文件拆分是否真实 / 语义是否内聚）

#### 2.1 【中】Command/Query "复数 Handler 单文件"背离文档化惯例

如 §1.1、§1.2 所述：`FlowEngineCommands`（21）、`FlowFormQueryHandlers`（12）、`FlowFormCommands`（9）、`FlowDefinitionCommands`（8）等。文件名叫 `...Commands`/`...QueryHandlers`（复数），本质是把"同一子域的用例"聚合成一个文件，而 `backend/AGENTS.md` 只对"查询处理器"要求"一 Handler 一文件"。当前是**"看上去按子域拆了，其实每文件仍是 N 个用例的大杂烩"**，拆分粒度与惯例不一致，属于语义上"看似拆分、实则聚合"的幻象。

**判断依据**：`grep IQueryHandler<` 统计——`FlowFormQueryHandlers.cs=12`、`FlowIntegrationQueryHandlers.cs=6`；`sealed record ...Command(` 统计——`FlowEngineCommands.cs=21`、`FlowFormCommands.cs=9`、`FlowDefinitionCommands.cs=8`。

**建议**：统一到"一 Handler 一文件"或至少"一用例组 ≤3~5 个 Handler"，并在 `WorkflowStructureArchitectureTests` 增加"单文件 Handler 数上限"的软约束（例如 >8 报警）。

#### 2.2 【正面】`Forms/Validation` 六类拆分是真实的

`SchemaValidator`（结构/白名单/schemaVersion）、`ControlRules`（声明式联动求值）、`DataValidator`（提交数据校验）、`FieldAccessor`（字段路径读写/权限应用）、`ValueRules`（值归一/空判定/校验词表）、`CalculationEngine`（公式图/重算）——职责边界清楚且互相只经方法调用，`WorkflowFormRuleValidator`（163 行）是标准薄门面、全部一行转发。**没有发现同一职责双实现**，是模块化做得好的地方。

#### 2.3 【正面】`Domain/Conditions` 与表达式引擎拆分真实

`WorkflowConditionDsl / Lexer / Parser / Ast / Evaluator / Validator / ReferenceExtractor / Path / Value / ValueConverter / Template` 按编译管线拆分，`GodClassArchitectureTests` 的 `WorkflowConditionBudgets` 还为其登记了有效行预算，属于有守护的真实拆分。

#### 2.4 【正面】Engine 协作者真实拆分，但守护不完全

`Application/Engine/` 26 个文件按 12+ 協作职责拆分是真实的；不过其"依赖上限"守护只覆盖 `DependencyLimits` 里登记的 14 个类型（`GodClassArchitectureTests.cs:141-157`），其余 Engine 服务（如 `WorkflowAdvancementService` 8 个业务依赖、`WorkflowInterventionService` 8 个）**未登记即不判依赖数**。

---

### 3. 无架构意识（长参数 / 靠参数传递而非对象或接口）

#### 3.1 【中高】`ExecuteFlowFormCommandHandler` 9 个业务依赖，且绕过依赖上限门禁

`Application/Forms/FlowFormCommands.cs:300-311`：

```
ExecuteFlowFormCommandHandler(
    IWorkflowInstanceFacade facade,   IFlowEngineRepository runtime,
    IFlowDefinitionRepository definitions, IFlowFormRepository forms,
    IFlowFormDataRepository formDataRepository, WorkflowTaskAccessGuard taskGuard,
    WorkflowFormAttachmentGuard attachmentGuard, IBillCodeGenerator billCodes,
    ILogger<...> logger, FlowTaskWriteCoordinator writes)
```

业务协作者 **9 个**（logger 不计）。它承担的编排确实较多（表单版本解析、字段权限、声明式联动、公式重算、取号、数据校验、附件校验、引擎办理、单据投影）。关键在于：**它是 Mediator 源生成的 Command Handler，不出现在 `WorkflowModule.cs` 的 `services.AddScoped<...>()` 列表里，因此被 `G_GOD_W1` 的 `ParseRegisteredImplementationNames(composition)` 完全跳过，依赖上限无从触发。**

**建议**：把"表单提交前处理链"（权限→联动→公式→取号→校验→附件）抽成 `FormSubmissionPreparer`（或复用 §4.2 的步骤链），Handler 仅依赖 `facade + preparer + runtime + formDataRepository + writes`，收敛到 ≤5。

#### 3.2 【中】长参数方法 + 上下文逐层散传

- `WorkflowNextTaskPlanner.CreateAsync`（`WorkflowNextTaskPlanner.cs:37-40`）**11 个参数**：`instance, definition, betweenNodes, allNodes, lastHis, reject, variables, ct, branchKey="", splitNodeCode, parentTokenId`，混合"实例/定义""候选节点集""是否退回""变量""分支谱系"多类语义。
- `WorkflowConditionValidator.ValidateOptionsAsync`（`WorkflowConditionValidator.cs:377-379`）**8 个参数**；`WalkAsync`/`ValidateCompareAsync`/`ValidateExpressionAsync` 均为 **6~7 个参数**，且 `stepId / branchId / issues / cache / ct` 这组"校验上下文"在每一层递归里原样向后传（典型的"靠长参数串上下文，而非封装成上下文对象"）。
- `WorkflowFormDataValidator.ValidateData`（`WorkflowFormDataValidator.cs:21-23`）5 个参数 + 默认值，`hiddenFields / requiredFields / rowControls` 三组数据逐层下钻传递。

**建议**：引入 `ChunkRequest` 式的入参对象——`NextTaskContext`（instance/definition/variables/branchKey/splitNodeCode/parentTokenId）、`ConditionValidationSession`（fields/stepId/branchId/issues/cache/ct）、`FormValidationContext`（hidden/required/rowControls）；把 `WorkflowConditionValidator` 那一长串 `stepId,branchId,ct` 折叠进 `session`，可显著降噪。

#### 3.3 【中】依赖上限门禁的覆盖面不足

见 §3.1 与 §4.3。`G_GOD_W1` 的实际覆盖面 = 组合根显式注册 ∩ 已登记 `DependencyLimits`；Mediator Command/Query Handler、未登记 Engine 服务、`Forms/Validation` 静态类均不在其内。这使"无架构意识"的债务难以被自动发现。

---

### 4. 代码膨胀（长 if-else / 深层嵌套 / 多态化机会）

#### 4.1 【中】`ValidateNodes` 递归 + 布尔开关，宜改访问者/策略

`WorkflowFormSchemaValidator.cs:201-359`：`allowPrimitives/allowCalculate/insideSubForm/validateControlTargets` 四个开关驱动同一递归体的不同分支，内部再按 `type`（billCode/upload/remoteSelect/…）分叉。**可考虑**：把"按控件类型校验"抽成 `IFormNodeRule`（billCode/upload/remoteSelect 各一个实现）注册表，递归主干只负责遍历与层级合并，开关改由传入的 `ValidationProfile` 表达。

#### 4.2 【中】`MigrateAsync` / `Structure` 的超长顺序流水

见 §1.3、§1.4。二者都是"一个方法扛十几段顺序逻辑"，是代码膨胀最典型的形态。多态/策略不是万能，但至少应"分段命名 + 计划对象"。

#### 4.3 【低】`ChangeHandlersAsync` 的 `switch(cooperateType)` 与重复样板

`WorkflowTaskAssignmentService.cs:232-267` 用 `switch (cooperateType)` 处理 `transfer / delegate / add_signer / remove_signer`，四个分支前有大量共享逻辑（加载/权限/归一），分支内各做少量差异校验。目前规模可控（4 分支、共享前置大），硬拆策略反而易碎；**建议保持，但可把 `transfer|delegate` 合并为 `replace-handlers` 语义**减少一档分支。

另 `WorkflowTriggerDispatcher.ExecuteRecordInTransactionAsync`（`WorkflowTriggerDispatcher.Execute.cs:105-127`）存在 **3 处几乎相同的"置 Ignored + 清 LockOwner/LockUntil/NextRetryAt + UpdateClaimedRecord"样板**，可抽 `MarkIgnoredAsync(record, reason, owner, ct)`。

#### 4.4 【正面】整体控制流不膨胀

全模块 `switch (` 命中仅 `WorkflowAssigneeStorage.cs`（3 处）；节点种类分派走 `IWorkflowNodeHandler` 策略（`WorkflowNodeHandlers.cs`），没有出现"巨型 if-else 种类判定"。说明该模块在这一维度基础很好，问题仅集中在上述几个超长方法。

---

### 5. 架构腐化（结构性连贯 / 依赖越界）

#### 5.1 【正面】模块引用面干净，无越界依赖

`MudAdmin.Modules.Workflow.Core.csproj` 只引用 `MudAdmin.SharedKernel / MudAdmin.Api.Contracts / MudAdmin.Infrastructure.Abstractions`，外加 `Microsoft.Extensions.Http`（命名 HttpClient），**不引用任何适配器与组合根**，符合 `InfrastructureBoundaryTests`。没有跨模块直写他模块表、没有自行 new Redis/DB 客户端的迹象。

#### 5.2 【正面】时间 / JSON / 查询实现合规

- 全目录 `DateTime.Now / DateTime.Today / DateTimeOffset.Now` 命中 **0**；时间统一走 `TimeProvider`（如 `WorkflowTaskAssignmentService.cs:92`、`WorkflowInterventionService.cs:395`）。
- `new JsonSerializerOptions(...)` 命中 **0**；用 `JsonDefaults.Web / JsonDefaults.Storage`（如 `WorkflowFormControlRules.cs:30`、`WorkflowTriggerDispatcher.Execute.cs:22`）。
- `ISelect<...>` 命中 21 处，**全部**在 `Persistence/` 与 `ReadModels/`，`Application/` 内无查询实现，符合 CQRS 分工。

#### 5.3 【中】聚合文件破坏既有结构连贯性

§2.1 的"复数 Handler 单文件"违背 `backend/AGENTS.md` 已明确的"查询处理器一 Handler 一文件"。这属于**新增代码未保持既有结构约定**的腐化信号：既有 `ReadModels` 下已有大量"一 Handler 一文件"（`ValidateDesignerDefinitionQueryHandler.cs`、`GetTaskFormQueryHandler.cs` 等），却又并存 `FlowFormQueryHandlers.cs`（12 个）这类聚合——两种风格并存，后来者难判断该照哪个。

#### 5.4 【中】门禁盲区导致约束形变

`WorkflowStructureArchitectureTests.MaxFileLines = 600`（`:14`）且 `SizeWhitelist = []`（`:22`）。当前最大文件 `WorkflowFormSchemaValidator.cs` 正好 **600 行**（顶格不越线），`WorkflowFormControlRules.cs` 570 行、`WorkflowFormDataValidator.cs` 542 行紧随其后。也就是说：**表单校验这一最复杂的子域，只被"单文件行数"这一条粗约束兜底，没有任何"单类型有效代码行/单方法复杂度"守护**（`GodClassArchitectureTests` 的行预算表只登记了 Install 与 Documents 的类型）。一旦后续再往这些文件加逻辑，很容易先在 600 行内"温水式"膨胀。

---

## 三、门禁盲区专项（建议优先补规则）

| 盲区 | 现状 | 后果 | 建议 |
| --- | --- | --- | --- |
| **Command/Query Handler 依赖数不查** | `G_GOD_W1` 只解析 `WorkflowModule.cs` 的 `services.AddScoped<Impl>()`（`GodClassArchitectureTests.cs:505-512`），Handler 由 Mediator 源生成注册，不在解析范围 | `ExecuteFlowFormCommandHandler` 9 业务依赖无告警 | 用反射扫描程序集中所有 `ICommandHandler<,>/IQueryHandler<,>` 实现的构造函数，业务依赖 >8 即红 |
| **未登记类型的依赖数不判** | `CheckConstructor(type, null)` 对未登记 `DependencyLimits` 的类型只守"无默认值/无空引用"，不判上限（金丝雀 `:596-599`） | `WorkflowAdvancementService`(8)、`WorkflowInterventionService`(8) 等 Engine 服务不在预算表 | 为 Engine 全部协作者补登记 `DependencyLimits`，或设默认上限（如统一 8） |
| **表单校验静态类无类型级预算** | 仅受 `WorkflowStructureArchitectureTests` 单文件 ≤600 行约束 | `ValidateNodes`(158 行)、`SchemaValidator`(600 行) 复杂度无守护 | 为 `Forms/Validation` 六类登记有效行预算（参考 `WorkflowConditionBudgets` 做法） |
| **"一 Handler 一文件"未自动校验** | 仅靠人工/惯例 | `FlowFormQueryHandlers.cs` 12 个 Handler 长期存在 | 在 `WorkflowStructureArchitectureTests` 增加"单文件 Handler 实现数 ≤ N"用例 |
| **单方法行数无门禁** | 现有门禁只看文件/类型/依赖，无单方法复杂度 | `MigrateAsync`(220)/`Structure`(190) 无人拦 | 加 CA 规则或自定义测试：单方法 >120 行告警 |

---

## 四、正面亮点（应保持）

1. **引擎纯门面 + 协作者拆分**：`WorkflowEngine` 193 行全委派，`WorkflowStructureArchitectureTests.流程引擎必须保持纯门面` 已守护（禁 `catch/foreach/while/switch/for`、≤300 行）。
2. **节点执行策略模式**：`IWorkflowNodeHandler` + `WorkflowNodeHandlerRegistry`（`WorkflowNodeHandlers.cs`），新增节点种类只加处理器不动推进核心——这是"用多态消除种类 if-else"的正确示范。
3. **表单规则门面/实现分离**：`WorkflowFormRuleValidator`（163 行薄门面）→ `Forms/Validation` 六协作者，且有 `ObsoleteFiles` 确保旧 6 个 partial 不再复活。
4. **条件表达式编译管线**：`Domain/Conditions` 的 Lexer/Parser/Ast/Evaluator 拆分 + 有效行预算，有守护。
5. **合规基线干净**：无时间/JSON/ISelect 越界，模块引用面白名单合规。
6. **子流程构造环处理**：`DeferredSubProcessLauncher` + `IWorkflowSubProcessLauncher` 端口把"引擎→任务创建→引擎"构造环推迟到调用期，注解清晰。

---

## 五、整改优先级建议

| 优先级 | 项 | 动作 | 预期收益 |
| --- | --- | --- | --- |
| P0 | 门禁盲区 §3.3 / 三节表 | 补"Command/Query Handler 依赖上限"反射用例；为 Engine 全協作者登记 `DependencyLimits` | 让 §3.1 这类超依赖不再静默 |
| P1 | §1.3 `MigrateAsync` | 拆"校验器 + MigrationPlan + 应用器"三段 | 220 行方法可测、可读 |
| P1 | §1.4 `Structure` / §1.5 `ValidateNodes` | 首段拆命名子步骤；`ValidateNodes` 收敛开关参数 | 降低单方法复杂度、错误文案可单测 |
| P2 | §1.1/§1.2 聚合文件 | 按子域/用例拆文件，落地"一 Handler 一文件" | 消除文件级上帝与惯例冲突 |
| P2 | §3.2 长参数 | 引入 `NextTaskContext / ConditionValidationSession / FormValidationContext` | 降参、去上下文散传 |
| P3 | §1.6 集成仓储 / §4.3 样板 | 按聚合拆仓储；抽 `MarkIgnoredAsync` | 局部内聚提升 |

> 说明：以上为**只读审查结论**，未对代码做任何改动；建议在动工前先用现有 `./tools/gate.ps1` 确认基线全绿，再按 P0→P3 分批整改并同步补门禁用例，避免"改了却无守护"再次回潮。

---

## 六、多维方案评审结论（本次评审）

> 评审方式：逐项比对源码 + 运行门禁核对。**真实性核验基线**：`dotnet test tests/MudAdmin.ArchTests`（GodClass + WorkflowStructure）105 项全绿；`dotnet test tests/MudAdmin.Modules.Workflow.Tests` 1040 项全绿（双 TFM）。以下行数均为实测。

### 6.1 高级程序员视角（真实性 / 必要性 / 业务完整性 / 冗余）

**真实性核验——报告核心论断全部属实，无夸大**：

| 论断 | 实测结果 | 结论 |
| --- | --- | --- |
| `FlowEngineCommands.cs` 21 命令 + 21 Handler | 483 行，实测 21 record + 21 Handler | ✅ 属实 |
| `FlowFormQueryHandlers.cs` 12 个 Query Handler | 455 行，实测 12 | ✅ 属实 |
| `ExecuteFlowFormCommandHandler` 9 业务依赖 | 构造 10 参（9 业务 + logger） | ✅ 属实 |
| `MigrateAsync` 约 220 行 | 178–401 = 223 行 | ✅ 属实 |
| `FlowDefinitionRules.Structure` 约 190 行 | 17–207 = 190 行 | ✅ 属实 |
| `ValidateNodes` 约 158 行 + 4 布尔开关 | 201–359 = 158 行，4 个 bool | ✅ 属实 |
| `G_GOD_W1` 只解析组合根注册、未登记类型不判依赖数 | 源码 `:492-513`、`:600` 金丝雀确认 | ✅ 属实 |
| `WorkflowFormSchemaValidator.cs` 顶格 600 行 | 实测 600 行 | ✅ 属实 |

**必要性分级（独立判断，不与原报告完全一致）**：

- **必要且优先**：§3.1 依赖收敛（9 业务依赖是真实过载，且绕过门禁使债务不可见）；§1.3 `MigrateAsync` 拆分（当前只有端到端 SQLite 用例，校验逻辑无法单独单测，223 行串行读写是真实维护风险）。
- **必要但收益中等**：§1.4 `Structure` 首段拆分（失败文案可单测是实在收益，但已有 `FlowDefinitionRulesTests` 兜底，属可读性改造）；§3.2 上下文对象（降噪明显，但需评估递归改签面）。
- **方向正确、建议降级实现**：§1.5 `ValidateNodes` **不建议上访问者/策略模式**（报告自身亦用"可考虑"）。四个开关实际是"层级语义"（顶层/布局 children/子表单 props.rule）的投影，用不可变的 `ValidationProfile` 表达即可，引入控件规则注册表属于过度设计，反而放大 diff。
- **方向正确、按文档惯例执行**：§1.1/§1.2 文件拆分。`backend/AGENTS.md`「扩展模块范式 · 工作流」明文"查询处理器一个 Handler 一文件"，**查询侧应严格执行**；命令侧无此明文，可按"一用例组 ≤3~5"折中，避免纯为拆而拆。
- **可做可不做（低优先）**：§1.6 集成仓储按聚合拆、§4.3 `MarkIgnoredAsync` 去重。规模小、收益有限。

**业务逻辑完整性 / 功能重复排查**：

- 未发现同一职责双实现。`Forms/Validation`、`Domain/Conditions`、`Application/Engine` 的拆分是真实的（与 §2.2/§2.3/§1.7 一致）。
- `ExecuteFlowFormCommandHandler` 与 `StartOnlineFormFlowCommandHandler` 都存在"加载定义 → 节点 → 绑定"的相似片段，但**语义不同**（办理按实例固化版本、发起按定义精确版本），强行合并会破坏"历史单据不受后续表单升级影响"的不变量，**不建议合并**。
- `CompleteFlowTaskCommandHandler` 与 `ExecuteFlowFormCommandHandler` 都走 `FlowTaskWriteCoordinator`，复用合理，无冗余。

### 6.2 系统架构师视角（前后端闭环 / 架构兼容性）

- **前后端闭环**：本次审查范围是后端 Core，但表单校验链路与前端 `@mud/workflow/core` 的 form-schema 契约**双向锁定**（`WorkflowFormRuleValidator` 注释 + `docs/contracts/*.json` + 契约测试）。**重构红线**：不得改变 `ValidateSchema/ValidateData` 的对外 JSON 契约、控件白名单、以及 `DomainException` 文案（文案是用户可见且被既有测试断言）。
- **架构兼容性**：所有拟改点都在 `MudAdmin.Modules.Workflow.Core` 程序集内部，不动 csproj 引用面，不触碰 `InfrastructureBoundaryTests` 白名单。Mediator 源生成器按**程序集扫描**注册 Handler，**文件迁移行为中性**——这是"一 Handler 一文件"拆分可安全落地的前提。
- **必须保持的门禁不变量**：① `WorkflowEngine` 纯门面（禁控制流、≤300 行）；② 表单侧零 `WorkflowEngine` 注入（只经 `IWorkflowInstanceFacade`）；③ `FlowEngineRepository` 等 partial 拆分形态；④ `[LoggerMessage]` 源生成；⑤ 时间统一 `TimeProvider`。
- **安全顺序约束（重点）**：`ExecuteFlowFormCommandHandler.ExecuteCoreAsync` 的注释明确"先做只读授权与运行态守卫，确保非办理人不会触发取号、附件查询、公式或投影写入"。抽 `FormSubmissionPreparer` 时**必须原样保留 `taskGuard.EnsureAsync` 先于一切副作用**的顺序，否则会把 IDOR 防线降级。
- **事务边界**：`MigrateAsync` 拆分后仍须整体处于命令事务内（校验先于写入、失败回滚），不得把校验段挪到事务外产生"校验通过但写入基于旧快照"的窗口。

### 6.3 质量保障视角（可落地测试方案）

**现状覆盖充分，重构具备可测性**：

- `FlowEngineSqliteTests.Migrate.cs` 覆盖迁移端到端语义（幂等、映射、顺签拒绝、令牌改写等）；
- `FlowDefinitionRulesTests.cs` 覆盖结构规则各失败分支；
- `WorkflowFormValidationTests.cs` / `WorkflowFormRuleValidatorTests.cs` 覆盖表单结构与数据校验；
- 基线 1040 项全绿，可作为重构的回归网。

**落地测试方案（按批次）**：

1. **门禁用例即测试**：新增的依赖上限/Handler 数/方法行数用例自带金丝雀（参照 `G_GOD_W1_金丝雀` 范式），先证明判据能命中违规样本再断言生产达标。
2. **校验逻辑纯函数化后补单测**：`MigrateAsync` 拆出的 `WorkflowMigrationValidator` 返回问题清单，可对每条拒绝分支写纯单元测试，不再依赖 SQLite。
3. **文案冻结**：重构保持全部 `DomainException` 文案逐字不变，既有断言天然回归。
4. **分批验证节奏**：每批改动后跑 `dotnet test tests/MudAdmin.Modules.Workflow.Tests`（~1 min）+ ArchTests 工作流用例；全部批次完成后跑 `./tools/gate.ps1`。

### 6.4 对原报告的修正与实施排序

| 原优先级 | 项 | 本次评审结论 |
| --- | --- | --- |
| P0 | Handler 依赖门禁 + Engine 登记 | **采纳**，且与 §3.1 修复同批落地（先修后闸） |
| P1 | `MigrateAsync` 三段拆分 | **采纳**，优先 |
| P1 | `Structure` 拆子步骤 | **采纳** |
| P1 | `ValidateNodes` 访问者/策略 | **修正**：降级为 `ValidationProfile`，不上策略注册表 |
| P2 | 聚合文件拆分 | **部分采纳**：查询侧严格"一 Handler 一文件"；命令侧按用例组拆分 |
| P2 | 长参数上下文对象 | **采纳**（`NextTaskContext` / `ConditionValidationSession` / `FormValidationContext`） |
| P3 | 集成仓储拆 / `MarkIgnoredAsync` | **采纳**，低优先收尾 |
| §4.3 | `ChangeHandlersAsync` 硬拆策略 | **不采纳**：维持现状（报告自身亦建议"保持"） |

**实施批次（一步到位重构，项目未发布无需兼容层）**：

- **批次 A**：§3.1 依赖收敛（抽 `FormSubmissionPreparer`）+ P0 依赖门禁与 Engine 登记。
- **批次 B**：§1.3 `MigrateAsync` 拆"校验器 + `MigrationPlan` + 应用器"，补校验器单测。
- **批次 C**：§1.4 `Structure` 首段拆命名子步骤；§1.5 `ValidateNodes` 收敛为 `ValidationProfile`。
- **批次 D**：§3.2 上下文对象（`NextTaskContext` / `ConditionValidationSession` / `FormValidationContext`）。
- **批次 E**：§1.1/§1.2 聚合文件拆分（查询侧一 Handler 一文件，命令侧按用例组）。
- **批次 F**：§1.6 集成仓储 partial 拆分 + §4.3 `MarkIgnoredAsync` 去重。
- **批次 G**：P0 剩余门禁（单文件 Handler 数上限、单方法行数、Forms/Validation 有效行预算）。

> 全部批次完成后以 `./tools/gate.ps1` 全绿作为交付判据。

### 6.5 实施进度回写（已完成 A~G）

| 批次 | 落地内容 | 实测结果 |
| --- | --- | --- |
| A | 抽 `WorkflowFormSubmissionService` 承载表单准备与办理后投影（保留 `taskGuard.EnsureAsync` 先于一切副作用）；Handler 构造依赖门禁 `G_GOD_W4`（参数 >8 红）+ 引擎协作者预算登记门禁 `G_GOD_W5` | 构建 0 error；ArchTests 263 → 269 |
| B | `MigrateAsync` 拆为 `WorkflowMigrationValidator` + `WorkflowMigrationPlan` + `WorkflowMigrationApplier`；补 10 个纯单元测试 | 工作流 1040 → 1050 全绿 |
| C | `FlowDefinitionRules.Structure` 拆六个命名子步骤；`ValidateNodes` 的 4 个 bool 开关收敛为不可变 `ValidationProfile` | 1050 全绿 |
| D | `NextTaskContext` / `ConditionValidationSession` / `FormValidationContext`；表单结构校验器按 partial 拆为 `WorkflowFormSchemaValidator.cs` + `WorkflowFormSchemaValidator.Nodes.cs` | 1050 全绿 |
| E | 聚合文件内 30 个查询 Handler 严格一 Handler 一文件（发起前预览 Handler 独立保留）；命令侧按用例组拆到 `Application/Runtime`（4 文件）、`Application/Forms`（3 文件）、`Application/Definitions`（2 文件） | 单文件 Handler 数最大 8 |
| F | `WorkflowIntegrationRepository` 按聚合 partial 拆 4 文件；`MarkIgnoredAsync` 去重（实测样板 **2** 处，报告写 3 处，已修正口径） | 主文件 481 → 157 行 |
| G | 新增三道门禁（均带金丝雀）：单文件 Handler 数 ≤8；单方法有效行 ≤120 + 白名单棘轮；`Forms/Validation` 六类有效行预算 + 新增类型登记金丝雀 | ArchTests 269 全绿 |

**批次 G 存量债务登记（只减不增）**：单方法上限 120 触发 12 项存量登记（`MethodLengthWhitelist`），最大为 `Persistence/WorkflowEntityMappings.cs#Configure` 504 行、`ReadModels/WorkflowSimulationQueryHandlers.cs#Handle` 207 行；任何一项再增长即红，降到 120 行内必须摘牌。表单六类预算取当前实测值的少量余量：SchemaValidator 560 / ControlRules 540 / DataValidator 520 / FieldAccessor 390 / ValueRules 290 / CalculationEngine 305（当前有效 528 / 498 / 480 / 359 / 264 / 278）。

**最终验证基线**：`./tools/gate.ps1`（Fast）全绿，退出码 0——构建 0 error；ArchTests 269、ContractTests 175、AiKnowledge 679（跳过 3）、Demo 28、DocumentLibrary 132、Workflow 1051、UnitTests 2547（跳过 2）、Integration 588（跳过 1）。其中 Workflow 1051 与 ArchTests 269 另在 net10.0 / net11.0 双框架各跑一遍均全绿。

### 6.6 复核修正（交付前验证）

- 恢复拆分时误删的 `ReadModels/GetStartablePreviewQueryHandler.cs`：`GetStartableFlowPreviewQuery` 在原提交中失去处理器，`GET /workflow/form/startable/{definitionId}/preview`（前端发起预览调用）会在运行期因无 Handler 失败；恢复为一 Handler 一文件并保持原有脱敏逻辑。
- 去除迁移链路的重复日志：`WorkflowMigrationApplier` 不再注入 logger（仅由 `WorkflowInterventionService` 统一记录迁移完成），`DependencyLimits["WorkflowMigrationApplier"]` 同步 7 → 6。
- 同步注释口径：`WorkflowFormSchemaValidator` 的 partial 文件名引用、`NextTaskContext` 的适用调用路径（推进 / 完成回写 / 干预）、`WorkflowFormSubmissionService` 的职责描述（单据编号缺失时仍会取号）。
- 报告回写：批次 A/B/E 的类名、门禁编号（`G_GOD_W4/W5`）与实际落点对齐。

### 6.7 验收复核（全链路，本轮）

**复核方式**：逐项比对源码与 §6.1~§6.5 论断，重跑后端 `./tools/gate.ps1` 与前端工程门禁；工作区中曾被整节删除的 §六 按 HEAD 版本恢复后回填本节。

**批次落地复核**：A~G 均真实落地，类名、文件落点、门禁编号与描述一致；§6.6 记录的 `ReadModels/GetStartablePreviewQueryHandler.cs` 缺失确已修复。未发现同一职责双实现、未生效逻辑或失效注释。

**本轮发现的缺陷与修复**：

| 缺陷 | 触发路径 | 修复 |
| --- | --- | --- |
| 退回目标为子流程节点时待办计划为空，`WorkflowCompletionOutcomeWriter` 访问 `plan.Tasks[0]` 抛 `IndexOutOfRange`（对外即 HTTP 500） | `CompletionTargetStep` 仅按「已办理 / 上游白名单」放行，而 `WorkflowNextTaskPlanner` 对子流程不产生待办 | 退回分支复用 `WorkflowNextTaskPlanner.EnsureApprovalTarget`；补 1 条 SQLite 回归用例 |
| 退回到上游网关会把实例误置终态 | 同一白名单会放行网关祖先节点 | 由上一守卫一并覆盖，补 1 条回归断言 |
| 设计期允许把子流程设为驳回目标，运行期才拒绝 | 前端 `node-validator.ts` 把子流程计入前置可选集合 | 子流程不再进入前置集合，与后端退回口径一致 |

**文档同步**：`docs/PRD/配置治理专项整改方案.md` B-09 中已失效的 `FlowFormDataQueryHandlers.cs:279 / :256-285` 引用，更新为聚合拆分后的 `ReadModels/GetFlowFormDataExportQueryHandler.cs`。

**基线变化**：Workflow 1050 → 1051（新增子流程退回回归用例）；其余套件计数见 §6.5。