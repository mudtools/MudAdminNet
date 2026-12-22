# 后端可观测性 Bug 修复与功能完善方案（PRD-OBS-01）

| 项 | 内容 |
|---|---|
| 文档版本 | v1.0（实施基线） |
| 状态 | 待实施；按 M1 → M2 → M3 分阶段落地 |
| 适用代码 | `backend/framework/MudAdmin.SharedKernel`、`backend/framework/MudAdmin.Api.Contracts`、`backend/framework/MudAdmin.AI`、`backend/framework/MudAdmin.Hosting`、`backend/modules/Workflow`、`backend/modules/AIKnowledge`、四个运行宿主、相关测试与配置文档 |
| 前置依据 | `docs/Question/可观测性-代码审查报告.md`；`docs/需求说明-01-系统基础设施.md` FR-5.10；`docs/需求说明-03-工作流.md` FR-7.6；`docs/需求说明-05-AI.md` 可观测性要求；`docs/需求说明-06-AI知识库.md` FR-8.2 / FR-8.3 |
| 约束前提 | **项目未发布**：不保留兼容层、不做旧数据迁移、不维护双份遥测注册表与新老指标别名；允许一次性重构到目标形态 |
| 交付边界 | 仅后端可观测性；不新增数据库表、不新增配置键、不改变 OpenAPI 契约与前端接口；不修改无关代码 |

---

## 0. 审查结论与方案总览

### 0.1 已确认的现状

审查确认平台可观测性主链路是正确的：四宿主各一次 `AddMudAdminObservability`，只有一个 `AddOpenTelemetry` 入口；Serilog 每宿主一套管道，无多线接入、无重复 sink、无 MEL 与 Serilog 双写。问题集中在**接入的完整性**和**需求覆盖**：

| 编号 | 审查问题 | 等级 | 本质 | 归属工作包 |
|---|---|---|---|---|
| Q1 | `MudAdmin.AIKnowledge` Meter 未被 `AddMeter` 订阅，21 个检索/改写指标生产侧静默丢失 | 严重 | 遥测名称与订阅清单分处两地，缺少单一注册源与防回归门禁 | WP1、WP7 |
| Q2 | `ai.memory.recall`、`ai.chat.first_token` 未实现 | 中 | 需求已列明指标名，但契约层只定义了 `ai.tool.*` | WP3 |
| Q3 | 知识库索引/向量同步缺少 FR-8.2 要求的耗时、失败原因、重试次数指标 | 中 | 索引/同步只有日志与库表状态，未接指标 | WP4 |
| Q4 | `WorkflowTelemetry.MarkFailed` 全仓库零调用，失败 Activity 状态保持 Unset | 中低 | 已有遥测门面但调用侧未接异常语义；触发器链路缺独立 Activity | WP5 |
| Q5 | 请求日志 TraceId 与全局 `TraceIdEnricher` 重复注入 | 低 | 两条路径维护同一属性，当前不产生重复字段 | WP6 |
| Q6 | 草稿预览业务异常 Warning 未带 `sessionId` / `modelKey` / `agentId` | 低 | 预览入口与正式对话入口日志字段口径不一致 | WP6 |
| Q7 | `ObservabilityOptions` 无校验器；测试只断言 Persistence Meter 已订阅 | 低 | 缺少 `IValidateOptions`/`ValidateOnStart` 与全量订阅门禁 | WP1、WP2、WP7 |
| Q8 | 三个执行端未像 Api 一样 `ClearProviders()` | 低/一致性 | 依赖 Serilog 替换 `ILoggerFactory` 的隐式行为；当前探针确认不双写 | WP2 |

### 0.2 目标架构：一个注册表、两条管道、三域指标、四道门禁

- **一个注册表**：`TelemetryNames` 收敛全部自定义 Meter / ActivitySource 名称；生产者只引用常量，`ObservabilityExtensions` 只遍历注册表订阅，禁止再出现手写名称清单或字面量 `new Meter("...")`。
  - 残余风险（评审确认）：注册表成员仍需人工维护，源码扫描门禁只能拦截「字面量新建」与「已知名称漏订阅」，无法自动发现「新建了 Meter 但既未登记也未订阅」。落地时把 `TelemetryNames.Meters`/`ActivitySources` 作为唯一新增入口，并在 Code Review 清单中显式检查「新增 Meter/Source 是否同步登记」，作为自动化之外的补充防线。
- **两条管道**：
  - 日志管道：Serilog + `TraceIdEnricher` + `LoggingLevelBridge` 收敛到宿主共享装配方法；TraceId 单一来源；error 独立文件保持现状。
  - 遥测管道：OpenTelemetry 订阅注册表全量 Meter/Source；导出器继续按 `Enabled` / `ConsoleExporter` / OTLP 端点配置启用。
- **三域指标**：
  - 平台业务 Meter `MudAdmin`：操作日志、AI 工具、AI 对话（新增记忆召回与首 token）、翻译等。
  - 持久化 Meter `MudAdmin.Persistence`：聚合事件/Outbox 既有指标。
  - 域模块 Meter：`MudAdmin.Workflow`（工作流指标）、`MudAdmin.AIKnowledge`（检索/改写 + 新增索引/向量同步指标）。
- **四道门禁**：
  1. `ObservabilityArchitectureTests`：禁止字面量新建 Meter/ActivitySource，注册表与源码双向校验。
  2. 扩展 `ObservabilityTests`：所有注册表 Meter 的 instrument 在 Provider 构建后均为 `Enabled`，所有 ActivitySource 均有监听者。
  3. `ObservabilityOptionsValidator` + 注册期提前校验：非法 OTLP 端点启动即失败并带配置键名。
  4. 业务单测：AI 指标、索引/同步指标、工作流失败 Activity 的埋点行为与防重复计数断言。

---

## 1. 关键架构决策（ADR）

### AD-1 遥测名称集中到 `SharedKernel.Diagnostics.TelemetryNames`

**决策**：新增 `backend/framework/MudAdmin.SharedKernel/Diagnostics/TelemetryNames.cs`，作为 Meter 与 ActivitySource 名称的唯一事实源；`ObservabilityExtensions` 按 `TelemetryNames.Meters` / `TelemetryNames.ActivitySources` 遍历订阅。

建议形态：

```csharp
namespace MudAdmin.SharedKernel.Diagnostics;

/// <summary>平台全部自定义 Meter 与 ActivitySource 名称的唯一注册表，订阅与生产共用。</summary>
public static class TelemetryNames
{
    public const string PlatformMeter = "MudAdmin";
    public const string PlatformActivitySource = "MudAdmin";
    public const string PersistenceMeter = "MudAdmin.Persistence";
    public const string WorkflowMeter = "MudAdmin.Workflow";
    public const string WorkflowActivitySource = "MudAdmin.Workflow";
    public const string AiKnowledgeMeter = "MudAdmin.AIKnowledge";

    public static IReadOnlyList<string> Meters { get; } =
        [PlatformMeter, PersistenceMeter, WorkflowMeter, AiKnowledgeMeter];

    public static IReadOnlyList<string> ActivitySources { get; } =
        [PlatformActivitySource, WorkflowActivitySource];
}
```

**重构范围（一步到位）**：

- 删除 `WorkflowTelemetryNames`，其 `ActivitySourceName` / `MeterName` 改用 `TelemetryNames.Workflow*`；同步更新 `WorkflowTelemetry`、`ObservabilityExtensions` 及测试引用。
- `ObservabilityExtensions` 删除 `ActivitySourceName` / `MeterName` 公开常量（或降为引用 `TelemetryNames.Platform*` 的别名；推荐直接删除并更新 `TranslationMetrics` 等唯一引用），订阅改为：
  - `.AddSource([.. TelemetryNames.ActivitySources])`
  - `.AddMeter([.. TelemetryNames.Meters])`
  - 注释改为「由 TelemetryNames 注册表驱动全量订阅」，不再手写清单。
- 各指标类保留 `MeterName` 常量时，一律写成 `= TelemetryNames.XxxMeter` 的别名，不得再写字面量：
  - `AiToolMetrics`、`OperLogMetrics`、`AiKnowledgeMetrics`、`AggregateEventMetrics`；
  - `TranslationMetrics` 直接改用 `TelemetryNames.PlatformMeter`；
  - `WorkflowTelemetry` 直接使用 `TelemetryNames.WorkflowMeter` / `WorkflowActivitySource`。
- `MudAdmin` 与 `MudAdmin.Workflow` 两个 ActivitySource 均保留登记；`MudAdmin` 目前为平台预留挂载点，无生产者属预期，不删除。

**理由**：本次严重缺陷的直接成因是「AIKnowledge 新建 Meter 时，宿主订阅清单不知道它的存在」。把名称与订阅收敛到同一注册表，并由门禁验证，比单点补一行 `AddMeter` 更能防止下一模块重演。

**约束**：`SharedKernel` 不得依赖任何业务程序集、Web 框架或 `Api.Contracts`；`TelemetryNames` 仅含字符串常量与只读集合，符合依赖边界。

### AD-2 指标契约归属与静态门面

**决策**：

- 新增 `backend/framework/MudAdmin.Api.Contracts/Ai/AiChatMetrics.cs`，承载 `ai.memory.recall`、`ai.chat.first_token`，Meter 使用 `TelemetryNames.PlatformMeter`（`MudAdmin`），与 `AiToolMetrics` 同一挂载点。
- 在既有 `AiKnowledgeMetrics.cs` 扩展索引/向量同步指标，仍使用 `MudAdmin.AIKnowledge` Meter。
- 所有指标类保持 `static` 门面（内部私有 `Meter`/instrument 字段 + 静态记录方法），埋点方直接调用静态方法，**不通过 DI 注入指标服务、不新增构造依赖**。

**理由**：

- `MudAdmin.AI` 的 `AiTurnEngine` / `AiMemoryAugmenter` 受 `AiChatArchitectureTests` 构造依赖预算限制（Turns ≤ 10、Chat ≤ 4），新增指标不能通过构造函数注入，静态门面无此风险，也与 `AiToolMetrics` 现有模式一致。
- 契约层已被 `MudAdmin.AI`、模块与测试引用，指标定义与调用方解耦且零外部依赖，不违反模块边界。

**指标命名与标签纪律**：

- 指标名必须与需求/本方案逐字一致；单位为 `ms`、`{chunk}`、`{time}` 等显式声明。
- 标签只允许低基数、闭合集合的枚举字符串（如 `result` / `reason` / `operation` / `model`）；**禁止**把 `documentId`、`knowledgeId`、`outboxId`、用户输入、异常 `Message`、堆栈等放进指标标签。
- 失败原因分类使用显式映射常量（`IndexFailureClassifier` / `VectorSyncFailureClassifier` 或等价静态方法），不得直接取异常类型全名或消息动态拼标签。

### AD-3 AI 对话指标语义固定（WP3）

`docs/需求说明-05-AI.md` 要求的 5 个指标最终形态：

| 指标 | 类型 / 单位 | 标签 | 精确语义与唯一埋点 |
|---|---|---|---|
| `ai.memory.recall` | `Histogram<double>` / `ms` | `result` ∈ `{hit, miss, failed}` | 仅在 `AiMemoryAugmenter` 实际调用 `IAiAgentMemoryRetriever.RecallAsync` 时用 `Stopwatch.GetTimestamp()` 计时：`recalls.Count > 0` 记 `hit`，`== 0` 记 `miss`，异常（非用户取消）记 `failed`。预览跳过、开关关闭、无用户、无检索器均不记录（无召回行为，避免污染延迟/命中口径）。 |
| `ai.chat.first_token` | `Histogram<double>` / `ms` | `model` = 最终产出模型 `modelKey`；`degraded` = 是否发生模型降级（`true`/`false`） | 在 `AiTurnEngine.ExecuteStreamAsync` 中复用方法入口 `startedAt`：生命周期内首个**非空可见正文增量**交付到输出端时记录一次（含收尾 `mask.Flush()` 的尾部文本；纯 reasoning 增量不计；`NoHitReply` 合成回复不算模型首 token）。首帧前失败并降级时起点仍为最初入口，只记一次，标签取实际产出模型与最终 `DegradedFrom is not null`。非流式 `InvokeAsync` 不记录。 |
| `ai.tool.call` / `ai.tool.duration` / `ai.tool.chars` | 既有实现 | 既有 `tool` / `result` | 保持现状；由 `GuardedAIFunction` 单点记录，不重复埋点。 |

**埋点实现要点**：

- `AiMemoryAugmenter.AugmentAsync` 在进入 `try` 前记录 `startedAt`；成功返回前按命中数量记 `hit`/`miss`，`catch (Exception ex)` 记 `failed` 后再执行原 Warning 日志并返回空集合；用户取消分支不记录。不得在 `finally` 统一记一次以免取消/异常路径重复计数。
- `AiTurnEngine.ExecuteStreamAsync` 增加局部 `firstTokenRecorded` 标记：在 `case AiModelTextDelta` 且 `mask.Push(...)` 返回非空串并交付 `OnTextDeltaAsync` 后，若未记录则调用 `AiChatMetrics.OnFirstToken(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds, plan.Model.ModelKey, plan.DegradedFrom is not null)` 并置位；`mask.Flush()` 尾部交付后同样处理。整个方法生命周期只记录一次，工具调用阶段的 `AiModelToolStarted` 不触发首 token。
- 新增静态类 `AiChatMetrics` 仅提供指标定义与 `OnMemoryRecall` / `OnFirstToken` 方法；测试通过 `MeterListener` 直接断言 `MudAdmin` Meter 下新增 instrument 与记录次数。

### AD-4 知识库索引与向量同步指标（WP4）

在 `AiKnowledgeMetrics` 中追加以下指标（同属 `MudAdmin.AIKnowledge`，修复 Q1 后自动进入导出管道）：

| 指标 | 类型 / 单位 | 标签 | 语义与埋点 |
|---|---|---|---|
| `indexing.duration` | `Histogram<double>` / `ms` | `result` ∈ `{success, reused, failed, transient, canceled, skipped}` | `AiKnowledgeIndexingPipeline.IndexAsync` 成功 claim 后到退出（含处理耗时，不含未 claim 的排队段）的总时长。`reused` 对应复用 chunks 的成功路径；`skipped` 对应 `ConcurrencyConflictException` 等未执行竞争；`canceled` 对应索引取消；`failed` / `transient` 按异常分支区分。 |
| `indexing.failed.count` | `Counter<long>` | `reason` ∈ `{transient, parse, embedding, vector, enrichment, ocr, attempts_exhausted, unknown}` | 索引失败计数：永久失败按最后执行阶段/失败类型归类（`parse`/`embedding`/`vector`/`enrichment`/`ocr`/`unknown`），瞬态基础设施失败记 `transient`；claim 被拒且文档因尝试次数耗尽失败时记 `attempts_exhausted`。分类不得使用异常消息。 |
| `indexing.retry.count` | `Counter<long>` | 无（或固定 `cause=lease_retry`） | **实际重试执行**计数：claim 成功且 `lease.Attempts > 1` 时加 1。这样「失败后安排重试」不会虚增重试次数；最终耗尽由 `indexing.failed.count{reason=attempts_exhausted}` 与日志体现。 |
| `vector_sync.duration` | `Histogram<double>` / `ms` | `operation` ∈ `{upsert, delete}`；`result` ∈ `{success, failed}` | `AiKnowledgeVectorSynchronizer.SynchronizeBatchAsync` / `CleanupBatchAsync` 每条 claim 到的 outbox/墓碑记录从开始处理到完成/失败的耗时；空转 break 不记录。 |
| `vector_sync.failed.count` | `Counter<long>` | `operation`；`reason` ∈ `{transient, permanent, concurrency, unknown}` | 每条处理失败计数：`ConcurrencyConflictException` 记 `concurrency`；`VectorSyncRetryPolicy.IsTransient(ex)` 为真记 `transient`（含重试耗尽后的最终失败）；其余非瞬时配置/维度/集合类错误记 `permanent`；兜底 `unknown`。注意 `SynchronizeBatchAsync` 中 upsert 失败走 `FailVectorOutboxCommand` 后仍按退避重试、无死信上限，故此时不产生 `dead_letter.count`（见上一行口径）。 |
| `vector_sync.retry.count` | `Counter<long>` | `operation` | `ExecuteRemoteWithRetryAsync` 在捕获瞬时错误并实际进入下一次尝试时加 1（原 `Log.VectorSyncRetried` 处）；`operation` 由调用方传入 `upsert` / `delete`。 |
| `vector_sync.dead_letter.count` | `Counter<long>` | `operation=delete`（当前唯一进入死信的分支） | 向量墓碑清理 `FailVectorDeleteCommand` 返回 `deadLettered == true` 时加 1，与 `NotifyDeadLetterAsync` 同点。当前 outbox upsert 失败按退避持续重试、无死信上限，不伪造 upsert 死信样本；若后续为 upsert 引入死信上限，复用同一指标增加 `operation=upsert`。 |

**实现要点**：

- 计时口径：仅 `claim.Claimed == true` 的文档进入计时区间（`LoadAndClaimAsync` 返回未 claim、`FailureNotice` 直接通知失败的路径不产生 `indexing.duration` 样本，避免把「排队/租约被拒」计入处理耗时）。`var startedAt = Stopwatch.GetTimestamp(); var outcome = "failed";` 在 `try` 各返回分支赋值（`ReuseChunksAsync` / `PublishAsync` 返回 `true` 对应 `reused` / `success`，返回 `false` 对应 `failed`），`catch` 中按分类递增 `failed.count`，`finally` 统一记录一次 `indexing.duration.Record(elapsed, result tag)`。取消路径 `catch (IndexCanceledException)` 不计 `failed.count`；用户取消不算失败。
- 失败分类：在 `AiKnowledgeIndexingPipeline` 内维护当前阶段局部变量（解析/切块/增强/向量化/发布），结合 `IndexFailureClassifier.IsTransientInfrastructureFailure(ex)`、`context.OcrFailureKind` 与异常类型映射到闭合枚举；映射集中在私有静态方法，禁止 `ex.Message` 参与标签。
- 向量同步：在 `SynchronizeBatchAsync` / `CleanupBatchAsync` 的每条 `work` 处理块内记录开始时间与 `operation`，`try/catch` 中递增 `failed.count`（`ConcurrencyConflictException` 单独 `concurrency`），`finally` 记录 `vector_sync.duration`。`ExecuteRemoteWithRetryAsync` 增加 `string operation` 参数用于重试计数。
- 与运维台分工：FR-8.2 后半句「跨库队列逐行展示处理阶段、进度、OCR 档位、不可读页数、失败原因、死信字段」已由 `AiKnowledgeOpsController` / 查询读模型满足，本方案只补遥测指标，不新增或改动物理接口。

### AD-5 工作流失败链路（WP5）

**目标**：FR-7.6 不仅要有指标计数，还应能从链路层筛选失败实例发起/办理/事件触发/触发器执行；`WorkflowTelemetry.MarkFailed` 不得继续是死代码。

**设计**：

1. `WorkflowTelemetry` 增加便捷重载（保留现有 `MarkFailed(Activity?, string)`）：
   - `MarkFailed(Activity? activity, Exception ex)`：对非取消异常调用 `SetStatus(ActivityStatusCode.Error, ex.GetType().Name)`（只写稳定异常类型名或业务错误码，不写 `ex.Message`，避免敏感信息进入 span 状态描述）。
   - 取消判定放在调用侧：`ex is OperationCanceledException && ct.IsCancellationRequested` 视为用户/宿主主动取消，不标 Error；上游超时（ct 未取消）按失败标 Error。
2. 四个已有 Activity 入口补齐异常边界（`StartActivity` 调用方法内 `try/catch`，`MarkFailed` 后原样 `throw` 不吞异常）：
   - `WorkflowStartContextLoader`：`workflow.instance.start`（`WorkflowStartContextLoader.cs:27`）
   - `WorkflowAutoStartService`：`workflow.instance.trigger_start`（`WorkflowAutoStartService.cs:155`）
   - `WorkflowTaskCompletionService`：`workflow.task.complete`（`WorkflowTaskCompletionService.cs:29`）
   - `WorkflowEventWaitService`：`workflow.event.fire`（`WorkflowEventWaitService.cs:38`）
3. 补触发器执行链路：`WorkflowTriggerDispatcher.TryExecuteRecordAsync` 中 `mediator.Send(new ExecuteWorkflowTriggerRecordCommand(...))` 外层创建 `workflow.trigger.execute` Activity（`WorkflowTelemetry.StartActivity`，带上来源标签 `workflow.trigger.source` 与记录 ID 标签），成功/失败写 `workflow.trigger.result`（`success` / `failed` / `ignored` 等闭合值，写入 span 标签即可），异常时 `MarkFailed` 并保持原有重试/死信逻辑不变。
4. 既有指标 `workflow.instances.started/finished/duration`、`workflow.tasks.created/completed/auto_passed`、`workflow.triggers.fired`、`workflow.instance.duration.dropped`、`workflow.definition.binding_fallback` 的埋点不变；`WorkflowTriggerDispatcher.Execute.cs:82` 的 `RecordTriggerFired(sourceType, false)` 保持唯一指标计数来源，新增 span 不重复计指标。

### AD-6 日志、TraceId 与执行端装配（WP2、WP6）

**TraceId 单一来源（WP6）**：

- 删除 `hosts/MudAdmin.Api/Program.cs` 中 `UseSerilogRequestLogging` 的 `EnrichDiagnosticContext` 里手动读取 `Activity.Current?.TraceId` 并 `diagnostic.Set("TraceId", ...)` 的分支，只保留 `UserName` 注入。
- 全局 `TraceIdEnricher` 是所有日志（含请求日志）的唯一 TraceId 来源；`AddPropertyIfAbsent` 保证不会出现重复属性。
- 验证请求日志（含 `api-.log` 与 Console）仍带 `TraceId`；若某中间件场景需要请求专属字段，通过 `EnrichDiagnosticContext` 加新字段而不是重复 TraceId。

**AI 业务异常 Warning 字段口径（WP6）**：

- 正式入口 `AiChatController.LogStreamChatBusinessRule` 已含 `code`、`sessionId`、`modelKey`、`agentId`，保持不变。
- 草稿预览入口 `AiAgentController.LogPreviewChatBusinessRule` 调整为与正式入口同构的字段键：`code`、`sessionId`、`modelKey`、`agentId`、`previewAgentVersionId`；调用时 `body.ModelKey` 原样传入，`SessionId` / `AgentId` 因预览语义固定为 `null` 也显式占据模板字段（Serilog 属性存在值为空），不新增虚假业务值。同步在 `docs/需求说明-05-AI.md` 可观测性行下补一句「预览入口无会话/智能体时记录空值，字段键必须齐全」，消除验收歧义。

**Serilog 装配收敛与 `ClearProviders`（WP2）**：

- 在 `MudAdmin.Hosting/Observability` 新增共享扩展（如 `SerilogHostingExtensions.AddMudAdminSerilogLogging(this IHostApplicationBuilder builder, string filePrefix)`），内部固定顺序统一完成（先清空再注册，避免 MEL 默认 provider 残留）：
  - `builder.Logging.ClearProviders()`；
  - `LoggingLevelBridge.Apply(cfg, ...)`；
  - `Enrich.FromLogContext().Enrich.With<TraceIdEnricher>()`；
  - Console + `logs/{filePrefix}-.log` + `logs/{filePrefix}-error-.log`（`Error` 及以上）三个 sink 与原有保留期 30 天。
- 四个宿主（Api `api`、JobWorker `worker`、AiWorker `aiworker`、Worker `worker-merged`）统一调用该扩展，删除各自内联的 Serilog 配置；日志文件名、路径、级别、error 独立文件行为保持完全一致。
- 这样三个执行端天然补上 `ClearProviders()`，与 Api 同一装配范式，不再依赖 `AddSerilog` 替换 `ILoggerFactory` 的隐式行为；单测验证解析出的 `ILoggerFactory` 为 `SerilogLoggerFactory` 且无 MEL 默认 provider 二次输出。

### AD-7 可观测配置校验（WP2）

**配置键不新增**：`Observability:Enabled`、`ServiceName`、`ConsoleExporter`、`OtlpEndpoint` 保持既有定义，`backend/config.manifest.json` 只需在实现后核对 `Observability` 节消费者描述（若文案提到校验行为则更新；无新叶子键，不触发清单结构变化）。

**校验器设计**：

- 在 `MudAdmin.SharedKernel/Options/ObservabilityOptions.cs` 增加纯函数校验入口（单点逻辑，注册期与 `IValidateOptions` 共用）：
  - `TryResolveOtlpEndpoint(out string? endpoint, out string? error)` 或 `TryParseOtlpEndpoint(string? resolved, out Uri? uri, out string? error)`；
  - 规则：`Enabled == false` 时跳过端点校验；端点为空白合法（只采集不导出）；非空时必须为绝对 URI 且 scheme 为 `http` 或 `https`，失败错误信息同时指明 `Observability:OtlpEndpoint` 与 `OTEL_EXPORTER_OTLP_ENDPOINT` 两个来源键。
- 新增 `MudAdmin.Hosting/Configuration/ObservabilityOptionsValidator : IValidateOptions<ObservabilityOptions>`，复用同一校验方法；在 `AddMudAdminObservability` 中注册（合并既有 `services.Configure<ObservabilityOptions>`，避免同选项叠加多个 Configure 描述符）：
  - `services.AddOptions<ObservabilityOptions>().Bind(configuration.GetSection(ObservabilityOptions.SectionName)).ValidateOnStart()`；
  - `services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ObservabilityOptions>, ObservabilityOptionsValidator>())`；
  - 注册期仍用一次性 `configuration.GetSection(...).Get<ObservabilityOptions>()` 读取执行条件注册，但在调用 `new Uri(otlpEndpoint)` 前先走 `TryParse...`，非法时抛带配置键名的 `InvalidOperationException`（fail-fast，错误文案中文）。
- 测试覆盖：显式端点优先、环境变量回退、两者皆空、非法 scheme/相对 URI、`Enabled=false` 时忽略端点、`ValidateOptionsResult` 与注册期抛错信息。

---

## 2. 分阶段实施计划

### 2.1 里程碑

| 阶段 | 优先级 | 范围 | 完成定义（DoD） |
|---|---|---|---|
| M1 基座修复 | P0（阻断验收） | WP1 遥测注册表与订阅收敛；WP2 配置校验与日志装配收敛；WP7 中注册/订阅门禁 | `MudAdmin.AIKnowledge` 指标在 Provider 下全部 `Enabled`；非法 OTLP 启动 fail-fast；四宿主单一日志管道；Fast 门禁全绿 |
| M2 功能补齐 | P1 | WP3 AI 对话 2 指标；WP4 索引/同步 7 指标；WP5 工作流失败语义与触发器链路 | 新指标单测覆盖成功/失败/降级/重试/取消分支；工作流异常 Activity 状态为 Error；模块测试与 ArchTests 全绿 |
| M3 治理验收 | P2 | WP6 TraceId/日志字段；WP7 剩余测试；WP8 文档同步与人工验证 | 日志字段与 TraceId 单一来源；文档/需求口径同步；`gate.ps1 -Coverage` 全绿；四宿主导出与日志人工验收通过 |

> 说明：WP2 的 `ClearProviders` 与配置校验虽是审查中的低风险项，但改动小、与日志基线强相关，随 M1 一次完成；WP6 涉及 Api 请求日志与预览控制器，放 M3 收口，避免与 M1/M2 混改。

### 2.2 工作包清单

| 工作包 | 内容 | 主要落点 |
|---|---|---|
| **WP1 遥测注册表与订阅（P0）** | 新增 `TelemetryNames`；删除 `WorkflowTelemetryNames` 与 `ObservabilityExtensions` 重复名称常量；各指标类改用注册表常量；`AddMudAdminObservability` 按 `Meters`/`ActivitySources` 遍历订阅；更新注释与引用 | `SharedKernel/Diagnostics/TelemetryNames.cs`（新）、`TelemetryNames` 相关旧文件、`Hosting/Observability/ObservabilityExtensions.cs`、`Api.Contracts/Ai/AiKnowledgeMetrics.cs`、`Api.Contracts/Ai/AiToolMetrics.cs`、`SharedKernel/Log/OperLogMetrics.cs`、`SharedKernel/Diagnostics/AggregateEventMetrics.cs`、`modules/Workflow/Core/Application/Observability/WorkflowTelemetry.cs`、`hosts/MudAdmin.Api/Serialization/Translation/TranslationMetrics.cs` |
| **WP2 配置校验与日志装配（P0）** | `ObservabilityOptions` 增加单点校验函数；新增 `ObservabilityOptionsValidator` 并注册 `ValidateOnStart`；`ObservabilityExtensions` 在注册期复用校验并替换裸 `new Uri`；新增共享 Serilog 装配扩展，四宿主统一调用并补齐 `ClearProviders()` | `SharedKernel/Options/ObservabilityOptions.cs`、`Hosting/Configuration/ObservabilityOptionsValidator.cs`（新）、`Hosting/Observability/ObservabilityExtensions.cs`、`Hosting/Observability/SerilogHostingExtensions.cs`（新）、`hosts/MudAdmin.{Api,JobWorker,AiWorker,Worker}/Program.cs` 或 Worker 组合根 |
| **WP3 AI 对话指标（P1）** | 新增 `AiChatMetrics`（`ai.memory.recall`、`ai.chat.first_token`）并挂 `MudAdmin` Meter；`AiMemoryAugmenter` 与 `AiTurnEngine` 单点埋点；补充测试 | `Api.Contracts/Ai/AiChatMetrics.cs`（新）、`framework/MudAdmin.AI/Chat/Turns/AiMemoryAugmenter.cs`、`framework/MudAdmin.AI/Chat/Turns/AiTurnEngine.cs`、既有 AI 测试 |
| **WP4 索引/同步指标（P1）** | 扩展 `AiKnowledgeMetrics` 7 个指标；`AiKnowledgeIndexingPipeline` 记录耗时/失败原因/重试；`AiKnowledgeVectorSynchronizer` 记录 upsert/delete 耗时/失败/重试/死信；分类映射闭合 | `Api.Contracts/Ai/AiKnowledgeMetrics.cs`、`modules/AIKnowledge/Core/Application/Indexing/AiKnowledgeIndexingPipeline.cs`、`modules/AIKnowledge/Core/Application/VectorSync/AiKnowledgeVectorSynchronizer.cs`、相关失败分类辅助类（如有） |
| **WP5 工作流失败链路（P1）** | `WorkflowTelemetry` 增加异常重载与失败原因规范；四个 Activity 入口加异常边界；`WorkflowTriggerDispatcher` 新增 `workflow.trigger.execute` span 与失败标记；测试 `ActivityStatusCode.Error` 与取消不标错 | `modules/Workflow/Core/Application/Observability/WorkflowTelemetry.cs`、`Engine/WorkflowStartContextLoader.cs`、`Engine/WorkflowAutoStartService.cs`、`Engine/WorkflowTaskCompletionService.cs`、`Engine/WorkflowEventWaitService.cs`、`Integration/WorkflowTriggerDispatcher.Execute.cs`、Workflow 模块测试 |
| **WP6 日志字段与 TraceId（P2）** | 删除请求日志手动 TraceId 注入；预览 Warning 模板补齐 5 字段（含空值占位）；更新需求口径 | `hosts/MudAdmin.Api/Program.cs`、`hosts/MudAdmin.Api/Controllers/Ai/AiAgentController.cs`、`docs/需求说明-05-AI.md` |
| **WP7 测试与门禁（贯穿）** | 新增 `ObservabilityArchitectureTests`；扩展 `ObservabilityTests` 为全量 Meter/Source 订阅与配置校验断言；新增 AI/知识库/工作流指标行为测试；Serilog 装配测试；必要时更新 `gate.ps1` 无需改脚本（自动发现） | `tests/MudAdmin.ArchTests/...`、`tests/MudAdmin.IntegrationTests/Web/ObservabilityTests.cs`、`tests/MudAdmin.IntegrationTests/Ai/*`、`tests/MudAdmin.Modules.AiKnowledge.Tests/*`、`tests/MudAdmin.Modules.Workflow.Tests/*` |
| **WP8 文档同步与验收（P2）** | 更新 `backend/AGENTS.md` §13.3/§11.2、根 `AGENTS.md` 后端硬约束、需求文档指标口径；按验收清单做四宿主运行验证；确认 config manifest 无需扩键 | `backend/AGENTS.md`、`AGENTS.md`、`docs/需求说明-0X-*.md`、验收记录 |

---

## 3. 测试与门禁设计

### 3.1 自动化测试矩阵

| 测试 | 类型/位置 | 断言要点 |
|---|---|---|
| `ObservabilityArchitectureTests`（新） | ArchTests 纯源码扫描 | 生产源码禁止 `new Meter("` / `new ActivitySource("` 字面量，必须引用 `TelemetryNames`；`TelemetryNames.Meters` 至少包含 `MudAdmin`、`MudAdmin.Persistence`、`MudAdmin.Workflow`、`MudAdmin.AIKnowledge`，`ActivitySources` 包含 `MudAdmin`、`MudAdmin.Workflow`；可同时扫描 `MeterName` 字面量赋值防止绕过 |
| `启用时应订阅全部注册Meter`（改造既有 `启用时应订阅持久化指标Meter`） | IntegrationTests/Web | 在 `MeterListener` 启动后触达全部指标类静态构造（`OperLogMetrics`、`AiToolMetrics`、`AiChatMetrics`、`AggregateEventMetrics`、`WorkflowTelemetry`、`AiKnowledgeMetrics`、`TranslationMetrics`），构建 `AddMudAdminObservability` Provider（开启 `ConsoleExporter` 确保 reader 存在），断言 `TelemetryNames.Meters` 每个名称都有 instrument 被捕获且全部 `instrument.Enabled == true`；此用例在修复前对 `MudAdmin.AIKnowledge` 必然失败，作为 Q1 回归门禁。**维护要求**：触达清单是显式的，新增指标类必须同步加入本用例的触达列表，否则该类不会纳入断言（建议在该用例注释中写明这一人工约定） |
| `启用时应订阅全部注册ActivitySource` | IntegrationTests/Web | 构建 Provider 后，对 `TelemetryNames.ActivitySources` 逐名创建/触达 `ActivitySource` 并断言 `HasListeners()` 为真（`MudAdmin.Workflow` 复用 `WorkflowTelemetry.ActivitySource`；平台预留源临时实例化后释放） |
| `ObservabilityOptions` 校验用例组 | IntegrationTests/Web | 保留现有优先级用例；新增非法端点（相对 URI、`ftp://`、空白/无 scheme）在注册期抛 `InvalidOperationException` 且消息含配置键；`ObservabilityOptionsValidator.Validate` 对非法端点返回 `Fail`、对合法 http/https 返回 `Success`；`Enabled=false` 时非法端点不阻断注册 |
| Serilog 宿主装配测试 | IntegrationTests/Workers 或 UnitTests | 使用 `Host.CreateApplicationBuilder` + `AddMudAdminSerilogLogging("test")` 构建后解析 `ILoggerFactory` 为 `SerilogLoggerFactory`；确认 `ClearProviders` 生效、Provider 数量唯一；四个宿主启动冒烟测试（`JobWorkerDiSmokeTests`、`AiWorkerDiSmokeTests`、`MergedWorkerDiSmokeTests`、Api 组合测试）继续通过 |
| `AiChatMetrics`/记忆召回/首 token 测试 | IntegrationTests/Ai 或 UnitTests（复用现有 AI 测试桩） | `MeterListener` 订阅 `MudAdmin`：记忆召回命中记 `ai.memory.recall{result=hit}`、空结果 `miss`、异常 `failed`，预览/关闭不记；流式首帧仅在首个非空正文增量记一次 `ai.chat.first_token`，纯工具/空流不记，首帧前降级后仍只记一次且 `model`/`degraded` 正确；同轮多 delta 不重复记录 |
| 索引指标测试 | `MudAdmin.Modules.AiKnowledge.Tests/Indexing/*` | 复用现有 `MetricsRecorder` 或迁移为共享测试辅助：成功记 `indexing.duration{result=success}` 与 reused 分支；失败记 `failed.count{reason=...}` 与 `duration{result=failed/transient}`；`lease.Attempts > 1` 记 `retry.count`；尝试耗尽记 `attempts_exhausted`；取消不计 failed；标签不出现文档 ID/异常消息 |
| 向量同步指标测试 | `MudAdmin.Modules.AiKnowledge.Tests/Persistence` 或新增 `VectorSync/*Tests` | upsert/delete 成功耗时与计数；瞬时重试递增 `retry.count` 且 `operation` 正确；重试耗尽/永久失败 `failed.count{reason}` 分类；墓碑转死信时 `dead_letter.count{operation=delete}` 加 1 且与通知行为一致；空批不产生样本 |
| 工作流失败 Activity 测试 | `MudAdmin.Modules.Workflow.Tests` | 用 `ActivityListener`（`AllDataAndRecorded`）订阅 `MudAdmin.Workflow`：四个入口在业务异常下 span 状态为 `Error` 且异常继续抛出不吞；用户取消（`ct.IsCancellationRequested`）不标 Error；`WorkflowTriggerDispatcher` 产生 `workflow.trigger.execute` 且失败标 Error、成功/忽略结果标签正确；现有 `WorkflowRemediationRegressionTests` 的耗时逻辑保持通过 |
| 预览日志字段测试 | `MudAdmin.IntegrationTests/Api` 或既有控制器测试 | 构造预览业务异常，捕获日志（或检查 `[LoggerMessage]` 模板 + 调用参数）确认 `code`、`sessionId`、`modelKey`、`agentId`、`previewAgentVersionId` 字段键齐全，主对话入口字段不回归 |

### 3.2 交付门禁

- 后端：`cd backend && ./tools/gate.ps1` 全绿；涉及覆盖率新增分支后追加 `./tools/gate.ps1 -Coverage`，关注 `MudAdmin.Hosting`、`MudAdmin.Api.Contracts`、`MudAdmin.AI`、`MudAdmin.Modules.AiKnowledge` 行覆盖率棘轮不下降（新增测试需覆盖新指标分类分支）。
- 架构：`dotnet test tests/MudAdmin.ArchTests`（含新 `ObservabilityArchitectureTests`）与 `dotnet test tests/MudAdmin.IntegrationTests --filter "Category=Component&FullyQualifiedName~Observability"`。
- 注释/命名门禁：新增 C# 代码遵守 `[LoggerMessage]`、注释门禁（G-1~G-5，`docs/` 引用每文件 ≤2 处、不写 `§`/工单号/装饰线）、常量 PascalCase，避免在 `ObservabilityExtensions`/指标类中新增违规注释。
- 无需改前端门禁、OpenAPI 契约基线或 `contract-gate.ps1`（本方案不新增/修改 HTTP 接口与权限）。
- 新增架构门禁后同步更新 `backend/AGENTS.md` §13.3 与根 `AGENTS.md` 的后端硬约束摘要。

---

## 4. 文件级变更清单

| 文件 | 变更 |
|---|---|
| `backend/framework/MudAdmin.SharedKernel/Diagnostics/TelemetryNames.cs` | 新增：全部自定义 Meter/ActivitySource 名称与只读清单 |
| `backend/framework/MudAdmin.SharedKernel/Diagnostics/WorkflowTelemetryNames.cs` | 删除（或仅保留为空壳会违反单一来源，直接删除并更新引用） |
| `backend/framework/MudAdmin.SharedKernel/Options/ObservabilityOptions.cs` | 增加端点校验/解析纯函数；保持既有配置属性与优先级语义 |
| `backend/framework/MudAdmin.Hosting/Observability/ObservabilityExtensions.cs` | 按 `TelemetryNames` 订阅全部 Meter/Source；注册 `ObservabilityOptionsValidator` 与 `ValidateOnStart`；注册期复用端点校验替代裸 `new Uri`；更新注释 |
| `backend/framework/MudAdmin.Hosting/Configuration/ObservabilityOptionsValidator.cs` | 新增 `IValidateOptions<ObservabilityOptions>` |
| `backend/framework/MudAdmin.Hosting/Observability/SerilogHostingExtensions.cs` | 新增共享 Serilog 装配（ClearProviders + Enricher + Console/主文件/error 文件） |
| `backend/framework/MudAdmin.Api.Contracts/Ai/AiChatMetrics.cs` | 新增 `ai.memory.recall`、`ai.chat.first_token` 定义与记录方法（Meter `MudAdmin`） |
| `backend/framework/MudAdmin.Api.Contracts/Ai/AiKnowledgeMetrics.cs` | 追加索引 3 指标与向量同步 4 指标定义；`MeterName` 引用 `TelemetryNames.AiKnowledgeMeter`；更新注释去掉「未接入时仅进程内可读」的过时表述 |
| `backend/framework/MudAdmin.Api.Contracts/Ai/AiToolMetrics.cs` | `MeterName` 引用 `TelemetryNames.PlatformMeter`；更新注释 |
| `backend/framework/MudAdmin.SharedKernel/Log/OperLogMetrics.cs` | `MeterName` 引用 `TelemetryNames.PlatformMeter`；更新注释 |
| `backend/framework/MudAdmin.SharedKernel/Diagnostics/AggregateEventMetrics.cs` | `MeterName` 引用 `TelemetryNames.PersistenceMeter` |
| `backend/framework/MudAdmin.AI/Chat/Turns/AiMemoryAugmenter.cs` | 记忆召回计时与 `result` 标记；调用 `AiChatMetrics` |
| `backend/framework/MudAdmin.AI/Chat/Turns/AiTurnEngine.cs` | `ExecuteStreamAsync` 首 token 单次记录（正文增量 + flush tail） |
| `backend/modules/Workflow/Core/Application/Observability/WorkflowTelemetry.cs` | 引用 `TelemetryNames.Workflow*`；增加 `MarkFailed(Activity?, Exception)` 或等价稳定原因映射；保留既有指标 API |
| `backend/modules/Workflow/Core/Application/Engine/WorkflowStartContextLoader.cs` | `workflow.instance.start` 异常边界标 Error |
| `backend/modules/Workflow/Core/Application/Engine/WorkflowAutoStartService.cs` | `workflow.instance.trigger_start` 异常边界标 Error |
| `backend/modules/Workflow/Core/Application/Engine/WorkflowTaskCompletionService.cs` | `workflow.task.complete` 异常边界标 Error |
| `backend/modules/Workflow/Core/Application/Engine/WorkflowEventWaitService.cs` | `workflow.event.fire` 异常边界标 Error |
| `backend/modules/Workflow/Core/Application/Integration/WorkflowTriggerDispatcher.Execute.cs` | 新增 `workflow.trigger.execute` span、结果标签与失败标记 |
| `backend/modules/AIKnowledge/Core/Application/Indexing/AiKnowledgeIndexingPipeline.cs` | 索引耗时/失败原因/重试指标与闭合分类 |
| `backend/modules/AIKnowledge/Core/Application/VectorSync/AiKnowledgeVectorSynchronizer.cs` | upsert/delete 耗时/失败/重试/死信指标；重试方法增加 operation 参数 |
| `backend/hosts/MudAdmin.Api/Program.cs` | 改为调用共享 Serilog 装配；移除请求日志中手动 TraceId 分支（保留 UserName） |
| `backend/hosts/MudAdmin.JobWorker/Program.cs` | 改为调用共享 Serilog 装配（自动含 `ClearProviders()`） |
| `backend/hosts/MudAdmin.AiWorker/Program.cs` | 同上 |
| `backend/hosts/MudAdmin.Worker/Program.cs` | 同上 |
| `backend/hosts/MudAdmin.Api/Controllers/Ai/AiAgentController.cs` | 预览业务异常 Warning 模板补齐 `sessionId`/`modelKey`/`agentId` 字段（空值占位 + `modelKey` 实值） |
| `backend/hosts/MudAdmin.Api/Serialization/Translation/TranslationMetrics.cs` | 引用 `TelemetryNames.PlatformMeter` |
| `backend/tests/MudAdmin.ArchTests/.../ObservabilityArchitectureTests.cs` | 新增（目录按现有 ArchTests 结构放置，建议 `Observability/` 或 `Conventions/`） |
| `backend/tests/MudAdmin.IntegrationTests/Web/ObservabilityTests.cs` | 扩展全量订阅、ActivitySource、配置校验与注册期失败用例 |
| `backend/tests/MudAdmin.IntegrationTests/Ai/*`、`tests/MudAdmin.Modules.AiKnowledge.Tests/*`、`tests/MudAdmin.Modules.Workflow.Tests/*` | 新增/扩展指标与失败语义测试 |
| `backend/tests/MudAdmin.IntegrationTests/Workers/*` | 补充 Serilog 装配/提供程序单一性断言（或新建聚焦测试类） |
| `backend/AGENTS.md`、`AGENTS.md`、`docs/需求说明-01/05/06*` | 同步门禁速查、后端可观测硬约束与指标口径说明 |

> 说明：`backend/modules/Demo` 与 `DocumentLibrary` 无自定义 Meter/ActivitySource，继续依赖平台横切能力与 `[LoggerMessage]` 日志，本次**不新增**自定义遥测；如未来需要指标，应直接挂 `TelemetryNames.PlatformMeter` 并复用现有门面。

---

## 5. 验收口径

### 5.1 功能验收

1. **订阅完整性**：`AddMudAdminObservability` 构建的 `MeterProvider` 下，`TelemetryNames.Meters` 全部 Meter 的任一 instrument `Enabled == true`；`MudAdmin.AIKnowledge` 的 21 个既有检索/改写指标与新增 7 个索引/同步指标均可被 ConsoleExporter/OTLP 导出；`TelemetryNames.ActivitySources` 全部有监听者。
2. **AI 指标齐备**：`MudAdmin` Meter 下存在且仅存在一份 `ai.tool.call`、`ai.tool.duration`、`ai.tool.chars`、`ai.memory.recall`、`ai.chat.first_token`；各埋点单次调用只记录一次，标签仅包含约定低基数维度。
3. **索引/同步可观测**：FR-8.2 的耗时、失败原因、重试次数在指标中可查询；死信清理可按 operation=delete 观察到；运维台既有队列/死信展示接口保持不变且正常。
4. **工作流可观测**：FR-7.6 的实例/待办/触发器指标保持；四类失败业务路径 span 状态为 Error 且异常仍正确上抛；`workflow.trigger.execute` 可区分 success/failed/ignored；取消不误报 Error。
5. **日志与导出**：四宿主均通过共享装配初始化 Serilog，解析的 `ILoggerFactory` 为 `SerilogLoggerFactory`，无 MEL 默认 provider 二次输出；请求日志与业务日志仅一个 `TraceId` 属性；预览 Warning 字段键与正式入口齐备；非法 OTLP 端点在启动/注册阶段立即失败并提示配置键；`Enabled=false` 仍完全不注册 Provider。
6. **配置与契约**：未新增配置键，`config.manifest.json` 与 `appsettings.Shared.json` 校验通过；未改变 HTTP API/OpenAPI 基线；无需重写契约基线。

### 5.2 人工运行验证（四宿主）

按部署形态各启动一次（可用 `Observability__ConsoleExporter=true` 或注入真实 OTLP 端点）：

- **Api**：调用一次知识库检索/对话流式接口与一次业务异常预览；检查 Console/`logs/api-.log`/`logs/api-error-.log`、`sys_oper_log.TraceId`、导出指标中的 `retrieval.*`、`query.*`、`ai.memory.recall`、`ai.chat.first_token`、`ai.tool.*`；检查日志中 TraceId 仅出现一份属性。
- **AiWorker / Worker**：触发一次索引作业与向量同步作业（含可模拟的远端失败），检查 `indexing.*`、`vector_sync.*`、作业日志与 trace；检查无重复 Serilog/MEL 输出。
- **JobWorker**：触发工作流/文档清理类作业与一次失败路径，检查 `Workflow` 指标/trace 与工作流失败状态、日志无重复。
- **领显式验证配置校验**：在一次性环境用非法 `Observability__OtlpEndpoint=not-a-uri` 启动，确认启动失败文案指出配置键；恢复合法值后通过。

### 5.3 文档同步验收

- `backend/AGENTS.md`：§13.3 增加 `Observability/ObservabilityArchitectureTests` 门禁行；§11.2 或 §14.1 补充 `ObservabilityOptionsValidator` 与共享 Serilog 装配约束。
- 根 `AGENTS.md`：§4 后端硬约束补一条「遥测名称集中在 `TelemetryNames`，新 Meter/ActivitySource 必须登记并由 `AddMudAdminObservability` 订阅；可观测配置经校验器 fail-fast」。
- `docs/需求说明-01-系统基础设施.md` FR-5.10 注明指标注册表与订阅门禁；`docs/需求说明-05-AI.md` 明确 5 个 AI 指标单位/标签与预览 Warn 空值字段口径；`docs/需求说明-06-AI知识库.md` FR-8.2 引用本方案指标清单（或补指标名表），保持需求与实现双向可对账。
- 本方案文档保留为实施基线；审查报告 `docs/Question/可观测性-代码审查报告.md` 作为历史证据不修改。

---

## 6. 风险、边界与实施注意事项

| 风险 | 影响 | 应对 |
|---|---|---|
| `TelemetryNames` 重构触及 10+ 文件 | 编译期全部暴露，风险低但面广 | 按 WP1 一次性替换并跑 `dotnet build MudAdmin.slnx`；同步更新测试中对 `MeterName`/`WorkflowTelemetryNames` 的引用；保留类级别名时一律引用注册表 |
| 新增指标标签基数膨胀 | OTLP/TSDB 存储与查询成本 | 标签集合严格闭合（见 AD-2/3/4）；评审新增标签；禁止 ID/异常消息；单测断言标签值 |
| 索引/同步指标分支遗漏或重复 | 观测口径失真 | `try/finally` 单点记 duration；`failed.count` 只在 catch/耗尽分支递增；测试覆盖成功、复用、瞬态、失败、取消、重试、耗尽、并发 |
| 首 token 口径引发前端/产品歧义 | 指标与用户感知不一致 | 文档固定口径为「引擎执行入口到首个非空可见正文增量」，纯 reasoning/合成 no-hit 不计；埋点单点唯一；测试锁定 |
| 工作流加 try/catch 扩大方法缩进 | diff 增大、可读性下降 | 只在四个入口边界包裹；异常仅补 `MarkFailed` 后原样 throw；不改变业务控制流；必要时使用局部辅助方法封装 catch 逻辑 |
| 共享 Serilog 装配改变宿主日志路径 | 运维日志采集路径失效 | 文件前缀严格沿用 `api` / `worker` / `aiworker` / `worker-merged`；保留 30 天滚动与 error 独立文件；四宿主运行冒烟验证 |
| 启动校验过严 | 已有部署环境变量格式异常导致启动失败 | 规则只要求绝对 http/https URI 且仅在 `Enabled=true` 时校验；错误文案明确配置键与环境变量键；部署文档记录该 fail-fast 行为 |
| 测试用 `MeterListener` 掩盖生产订阅缺失 | 回归重演 Q1 | 业务模块测试只验证埋点行为；生产订阅必须由 `ObservabilityTests` 的 `instrument.Enabled` 断言守护，两者职责分离 |
| 覆盖率棘轮 | `Hosting` / `AiKnowledge` 新增分支拉低阈值 | 新分支全部配单测；M2/M3 交付前跑 `gate.ps1 -Coverage`，不通过不降阈值 |

**实施顺序建议**：先做 WP1 + WP7 中注册/订阅门禁（红→绿验证 Q1 修复），再做 WP2 配置与日志、WP3/WP4/WP5 功能补齐，最后 WP6 与 WP8 收口。每一步保持可独立提交、可独立回滚（项目未发布仍保持清晰提交边界，便于门禁定位）。

---

## 7. 方案评审结论（2026-12-22 多维评审）

> 评审基线：本方案 v1.0 + `docs/Question/可观测性-代码审查报告.md` + 当前代码。结论：**问题真实、方案必要、可作为实施基线；已就地修正 6 处落地细节，并补充门禁残余风险说明。** 下列为各视角核心结论与处置。

### 7.1 产品经理视角

- **问题真实性**：Q1~Q8 均有可复核证据链，且与需求基线逐条对账一致——FR-5.10（自定义指标全部被订阅）、AI 可观测性（5 个指标名）、FR-7.6（触发器结果指标与链路）、FR-8.2（耗时/失败原因/重试次数）、FR-8.3（召回耗时/候选数/命中数/重排降级）均能在 `docs/需求说明-0X` 中定位到原文。**不是伪需求或过度设计。**
- **必要性**：Q1 直接导致 21 个生产指标静默丢失，属阻断级缺陷，必须修；Q2/Q3/Q4 是需求字面缺口，必须补。
- **业务逻辑完整性**：
  - 首 token 口径「引擎入口 → 首个非空可见正文增量」比需求原文更可落地，且明确排除纯 reasoning、工具帧与 `NoHitReply` 合成回复，口径自洽。
  - 预览入口日志字段以「空值占位」对齐正式入口，避免排障时字段缺失，且不伪造会话/智能体语义，合理。
  - `indexing.retry.count` 定义为「实际重试执行」而非「安排重试」，避免虚增，优于直觉口径。
- **最优解评估**：在当前能力下，「一个注册表 + 四道门禁」是低成本、可扩展的最优解；相比引入 Prometheus exporter / OpenTelemetry 自动发现等更重方案，改动面小且直接命中根因。
- **验收口径提醒**：FR-8.2 的「指标」与后半句「跨库队列逐行展示」是两类交付物。前者由本方案 OTel 指标满足，后者由既有运维台读模型满足；建议在验收记录中分别勾选，避免把页面字段误判为「指标已实现」或反之。

### 7.2 系统架构师视角

- **前后端闭环**：本方案不涉及 HTTP/OpenAPI/前端接口，交付边界声明准确；契约测试基线无需重写。
- **分层兼容性**：`TelemetryNames` 置于 `SharedKernel`（零第三方依赖、仅字符串常量），`Api.Contracts` 已引用 `SharedKernel`，模块引用 SharedKernel 合规；不触发 `InfrastructureBoundaryTests` / `DependencyTests`。
- **DI 一致性**：已修正 AD-7，合并既有 `services.Configure<ObservabilityOptions>` 与 `AddOptions<>.Bind().ValidateOnStart()`，避免同选项叠加多个 Configure 描述符；validator 用 `TryAddEnumerable` 单例注册。
- **日志装配**：共享扩展内部固定「先 `ClearProviders()` 再 `AddSerilog`」，三个执行端补齐后与 Api 同一范式，不再依赖隐式替换行为。
- **注册表单点性**：删除 `WorkflowTelemetryNames` 与 `ObservabilityExtensions.MeterName/ActivitySourceName` 后，名称只剩 `TelemetryNames` 一处事实源；平台 ActivitySource `MudAdmin` 保留登记作为预留挂载点（无生产者属预期）。
- **风险**：静态属性集合仍需人工维护，见 §0.2 残余风险。

### 7.3 高级程序员视角（重复与冗余）

- Q5 的 TraceId 双路径确认为冗余实现，收敛到 `TraceIdEnricher` 单点，正确。
- 索引/向量同步的失败分类映射集中为私有静态方法，避免散落到 catch 分支；`AiKnowledgeMetrics` 新增 7 指标与既有 21 指标同处一类，instrument 命名前缀清晰，无同名冲突。
- 保留既有 `MarkFailed(Activity?, string)` 重载并新增异常重载，调用侧只选其一，不产生重复标记。
- 提示：`AiChatMetrics` 放在 `Api.Contracts/Ai` 会使契约层随 AI 能力持续膨胀；但考虑 `MudAdmin.AI` 构造依赖预算与既有 `AiToolMetrics` 模式，维持契约层承载是合理取舍。

### 7.4 质量保障视角

- 测试矩阵覆盖成功/复用/瞬态/失败/取消/重试/耗尽/并发分支，且明确「业务单测验证埋点行为、`ObservabilityTests` 的 `instrument.Enabled` 守护生产订阅」的职责分离，能拦住 Q1 重演。
- 缺口与补强：
  1. `ObservabilityArchitectureTests` 基于源码文本扫描，无法覆盖变量传参/间接创建 Meter 的场景；实施时对 `new Meter(`/`new ActivitySource(` 全量匹配并要求参数为 `TelemetryNames` 成员或同类常量别名。
  2. 全量订阅用例的「触达清单」是显式的，新增指标类必须人工加入，已在 §3.1 标注维护约定。
  3. 首 token 需流式桩，建议复用现有 `AiTurnEngine` 流式测试夹具，避免另起一套。
- 覆盖率：新增分支全部配单测；`gate.ps1 -Coverage` 作为 M2/M3 收口硬门槛，不降阈值。

### 7.5 就地修正清单（已回写本文档）

| # | 位置 | 修正 |
|---|---|---|
| 1 | §0.2 一个注册表 | 补充注册表人工维护的残余风险与 Code Review 补充防线 |
| 2 | AD-4 | 明确仅 `claim.Claimed == true` 进入计时区间；upsert 失败不产生死信样本 |
| 3 | AD-6 | 明确共享 Serilog 装配内部「先 ClearProviders 再 AddSerilog」的固定顺序 |
| 4 | AD-7 | 合并选项注册为 `AddOptions<>.Bind().ValidateOnStart()` + `TryAddEnumerable` validator，去掉重复 Configure |
| 5 | §3.1 | 标注全量订阅用例触达清单的人工维护约定 |
| 6 | §7 | 本评审章节 |
