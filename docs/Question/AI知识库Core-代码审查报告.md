# AIKnowledge/Core 代码审查报告

> 审查日期：2026-12-17
> 审查范围：`backend/modules/AIKnowledge/Core`（132 个 `.cs` 文件，约 16,357 行）
> 审查维度：上帝类 / 模块化幻象 / 无架构意识 / 代码膨胀 / 架构腐化
> 审查方式：静态阅读 + 结合 `backend/AGENTS.md`、`InfrastructureBoundaryTests`、`GodClassArchitectureTests` 等既有门禁交叉验证。**本次未修改任何代码。**

---

## 一、总体结论

模块整体架构是**清晰且健康**的：纵向切片、CQRS、端口-适配器、检索流水线拆分（Target 准备 → Embedding → Recall → Fusion → PostProcess → Citation）都做得比较到位，`AiKnowledgeVisibilityPushdown`、`AiKnowledgeAccessGuard`、分块策略 `IChunkingStrategy` 多态也体现了设计意识。

但仍存在若干**结构性隐患**，主要集中在三处：

1. **门禁盲区**：`Application/Chunking`、`Domain`、`ReadModels`、`Application/Commands|Queries`、`Dtos` 均**不在** `GodClassArchitectureTests` 的行预算扫描范围内（只扫 `Indexing/Retrieval/Persistence`），导致 `KnowledgeChunker`(680行)、`AiKnowledgeCommands`(735行)、`AiKnowledgeQueryHandlers`(689行) 等超大文件**绕过了上帝类门禁**。
2. **厂商依赖越界**：模块 `Core.csproj` 直接依赖 `Npgsql` 并 `new NpgsqlConnection`，而 `Npgsql` **未登记进 `InfrastructureBoundaryTests.PackageFamilies`**，属于门禁漏网。
3. **同一职责双套实现**：知识库向量后端（`IVectorStore`）与记忆向量后端（`IAiMemoryVectorStore`）在 `Persistence/` 下存在三对高度重复的厂商实现（PgVector/Qdrant/BuiltIn），职责碎片化。

| 维度       | 风险等级 | 概况                                                                                                   |
| ---------- | -------- | ------------------------------------------------------------------------------------------------------ |
| 上帝类     | 🟠 中高  | `KnowledgeChunker` 职责过载且门禁不可见；`AiKnowledgeCommands`/`QueryHandlers` 为文件级上帝            |
| 模块化幻象 | 🟠 中高  | 向量存储两套并行实现；Chunking 目录"看似拆分实则门面臃肿"；Command 文件聚合偏离"一 Handler 一文件"惯例 |
| 无架构意识 | 🟡 中    | 长参数（`ChunkForIndex` 12 参、`ProcessAsync` 8 参）；长 `Set(...)` 字段耦合                           |
| 代码膨胀   | 🟡 中    | `Update` 命令 20+ 连续 `ChangeXxx`；汇总查询 10 个 `case` 的 switch；分块方法分支密集                  |
| 架构腐化   | 🟠 中高  | Npgsql 未登记白名单；基础设施实现塞进模块 Core；反射组装表达式树强耦合 FreeSql 内部 API                |

---

## 二、逐项问题清单

### 1. 上帝类（职责过载 / 方法过多 / 分支过密）

#### 1.1 【高】`KnowledgeChunker` —— 真正的上帝门面，且门禁扫描不到

`backend/modules/AIKnowledge/Core/Application/Chunking/KnowledgeChunker.cs`（680 行，单类型约 620 有效行）

单个类同时承担**至少 8 类职责**：

- 预设/策略选择：`Resolve`（572-584）
- QA 分块与注记（52-74）
- 全文短路整块（75-79）
- 表格行粒度切分：`ChunkTablePreset`（439-507）
- 父子二次切分：`ChunkParentChild`（280-394）
- 演示/画册分块：`ChunkPresentation`（513-570）
- 区域语义回填：`ApplyRegionSemantics` + 占位块 + 关键词拼装（139-244）
- 坐标回填、契约校验、选项构建（105-134 / 587-620）

`ChunkForIndex`（35-245）一个方法内嵌套了 `Finalize`/`ApplySectionCoordinates`/`ApplyRegionSemantics`/`AppendKeyword`/`CreatePlaceholder`/`RegionKeywordText` **6 个局部函数**，分支密集（`one`/`qa`/短路/`table`/`presentation`/`parentChild` 层层判定）。

**关键问题**：`GodClassArchitectureTests.KnowledgeSliceBudgetSourceFiles()`（`GodClassArchitectureTests.cs:1428-1432`）仅扫描 `Indexing / Retrieval / Persistence` 三个目录，**`Application/Chunking` 完全不在预算范围内**。也就是说这个 600+ 行的门面类，即使超过其他阶段默认 450 行预算也不会触发红。

**建议**：把 `KnowledgeChunker` 拆为薄门面 + 协作者（`TablePresetChunker`、`ParentChildChunker`、`PresentationChunker`、`RegionSemanticApplier`、`ChunkCoordinateFiller`），并将 `Chunking` 目录纳入 `KnowledgeSliceBudgetSourceFiles` 的扫描与预算登记。

#### 1.2 【中】`AiKnowledgeCommands.cs` / `AiKnowledgeQueryHandlers.cs` —— 文件级上帝

- `Application/Commands/AiKnowledgeCommands.cs`：735 行，内含 **30+** 个 `sealed record` Command 与其 Handler（Add/Update/SetStatus/Delete/Upload/Reprocess/Cancel/Complete/PrepareExternal/Claim*/Mark*/Publish*/Fail*/Reset\* 等）。
- `ReadModels/AiKnowledgeQueryHandlers.cs`：689 行，内含 15+ 个 Query Handler + `DecorateAsync` + `AiKnowledgeCatalogAgentDirectory` + `AiKnowledgeDownloadCapability`。

每个 Handler 本身职责单一（这点是好的），但**文件级别已沦为"命令/查询大杂烩"**，且工作流模块的既有惯例是"查询处理器一个 Handler 一文件"（见 `backend/AGENTS.md` §扩展模块范式·工作流），此处与之不一致（见 §3.3 架构腐化）。

**建议**：按聚合/子域拆分文件（如 `AiKnowledgeBasicCommands.cs`、`AiKnowledgeDocumentCommands.cs`、`AiKnowledgeVectorOutboxCommands.cs`），或遵循工作流"一 Handler 一文件"。

#### 1.3 【中】`Add/UpdateAiKnowledgeCommandHandler.Handle` —— 长方法 + 特性嫉妒

`AiKnowledgeCommands.cs:108-174` 的 `UpdateAiKnowledgeCommandHandler.Handle`（约 58 行）连续调用 20 个 `entity.ChangeXxx(...)`，并手工维护 8 个 `bool`（`modelChanged/sizingChanged/schemaChanged/...`）来计算 `requiresReindex`。逻辑内聚性好，但方法过长、对实体内部状态"特性嫉妒"，任何新增库级字段都要同步改 Handler。

**建议**：把"应用一批配置变更并返回 needReindex"收敛为实体侧方法（如 `entity.ApplySettings(SettingsPatch patch)` 返回 `bool`），Handler 只负责鉴权、模型校验与版本提交。

#### 1.4 【中】`GetAiKnowledgePageQueryHandler.DecorateAsync` —— 87 行巨型装配方法

`AiKnowledgeQueryHandlers.cs:58-144`：单方法内 7 次批量查询 + 手工拼 40 余字段 VO，且是多个 Handler 复用的"事实标准装饰器"。

**建议**：抽出 `AiKnowledgeVoAssembler`，把"批量加载上下文（文档计数/模型/引用/能力位/所有者/部门）"与"行→VO 映射"分离。

#### 1.5 【低】`AiKnowledge` 聚合的 Change 方法泛滥

`Domain/AiKnowledge.cs`（349 行）有 20 个 `ChangeXxx`，每个都自带校验与 `changed` 返回。虽符合 DDD 行为内聚，但方法数量本身偏高，且 §1.3 的长方法正是其调用方负担的镜像。

---

### 2. 模块化幻象（拆分是否真实 / 语义是否内聚）

#### 2.1 【高】向量存储存在两套并行实现，职责碎片化

同一 `Persistence/` 目录下并行维护两条几乎同构的向量链路：

| 知识库向量（`IVectorStore`）  | 记忆向量（`IAiMemoryVectorStore`）                           | 重复内容                                                                                      |
| ----------------------------- | ------------------------------------------------------------ | --------------------------------------------------------------------------------------------- |
| `PgVectorVectorStore.cs`(528) | `AiMemoryVectorStore.cs` 内嵌 `PgVectorMemoryStore`(279-492) | `new NpgsqlConnection`、`ExecuteAsync` 样板、`ToPgVectorText`、`UNNEST` 批量写入、向量校验    |
| `QdrantVectorStore.cs`(248)   | 内嵌 `QdrantMemoryStore`(126-276)                            | `CollectionUri`、`CreateClient`（api-key）、`EnsureSuccess`、`PostAsJson /points/search` 解析 |
| `BuiltInVectorStore.cs`(227)  | 内嵌 `BuiltInMemoryStore`(55-123)                            | 余弦相似度计算、进程内字典存储                                                                |

`AiMemoryVectorStore` 一个文件里还塞了 1 个门面 + 3 个实现类（492 行），注释虽解释"两条链路 payload 维度不同、不能混用"——**区分业务语义是对的，但实现不应对同一厂商 API 重复写三遍**。

**建议**：抽取厂商级"低层客户端"（如 `PgVectorConnectionExecutor`、`QdrantHttpClient`）供两条链路复用，仅上层 collection/payload 组装保持区分；`AiMemoryVectorStore.cs` 按 3 个实现拆文件。

#### 2.2 【中】Chunking/Command/Query 目录"看似拆分，实则门禁与组织双重落空"

`Chunking` 目录确实拆出了 `IChunkingStrategy` 及 6 个策略/工具类（这部分是**真实的策略模式拆分**，值得肯定）；但作为入口的 `KnowledgeChunker` 仍把大半算法内聚在自己身上（见 §1.1），形成"策略类在侧、门面仍上帝"的模块化幻象。同时因目录不在行预算门禁内，拆分是否"真"缺乏守护。

#### 2.3 【正面】检索 helper 的拆分是真实的

`Retrieval/` 下的 `MmrSelector`、`RankFeature`、`RedundancyFilter`、`ContextBudget`、`LostInTheMiddle`、`AiRerankScoreNormalizer`、`AiRerankInputBudget`、`AiCitationBinder`、`RetrievalByChildren` 等作为独立纯函数 helper 被 `AiKnowledgePostRetrievalPipeline` 组装，且有 `GodClassArchitectureTests.KnowledgeHelperFiles` 守护"不得复制一套简化算法"。这是**模块化做得最好的部分**，可作为其它目录的标杆。

---

### 3. 无架构意识（长参数 / 靠参数传递而非对象或接口）

#### 3.1 【高】`KnowledgeChunker.ChunkForIndex` 12 个参数

`KnowledgeChunker.cs:35-39`：

```
ChunkForIndex(sections, text, sentenceVectors, sizing, preset, overlapPercent,
              notes, fileName, parentChild, knowledgeId, documentId, tableRowsPerChunk)
```

12 个参数混合了"文档内容(sections/text/fileName)"、"库级配置(preset/overlapPercent/parentChild/tableRowsPerChunk)"、"索引上下文(knowledgeId/documentId)"、"运行输出(notes)"四类语义。调用方（`AiKnowledgeIndexingPipeline`）需要逐项拼装，极易错位。

**建议**：封装 `ChunkRequest`（sections/text/sentenceVectors/knowledgeId/documentId）+ `ChunkPolicy`（preset/sizing/overlapPercent/parentChild/tableRowsPerChunk）+ `ChunkOptions notes`，签名收敛为 `Chunk(ChunkRequest, ChunkPolicy, ICollection<string> notes)`。

#### 3.2 【中】检索流水线各方法长签名、跨阶段散传数据

- `AiKnowledgePostRetrievalPipeline.ProcessAsync`（`:18-22`）：8 个参数 `(plan, candidates, embedding, recall, breakdowns, trace, timeoutToken, ct)`。
- 同文件 `RerankAsync`（`:94-96`）：8 个参数。
- `AiKnowledgeRetrievalPipeline.RetrieveAsync`（`:15-17`）：`(request, expandQueries, trace, breakdowns, ct)`。
- `AiKnowledgeVectorOutboxStore` 各方法普遍 6–9 个标量参数（`:19`, `:73`, `:92`, `:164`, `:285`）。

跨阶段传递的是"散装对象"，而非一个有明确语义的 `RetrievalContext`/`OutboxLease`。**建议**：引入运行上下文对象，把 `(plan, embedding, recall, trace, timeoutToken)` 合并为 `RetrievalRun`，租约类方法用 `OutboxLease(Id, Version, OwnerId, LeaseUntil)` 值对象。

#### 3.3 【中】Command/Query 文件组织偏离既有惯例

模块惯例与工作流一致的做法是"一个 Handler 一文件、查询处理器分开"（`backend/AGENTS.md` §扩展模块范式）。`AiKnowledgeCommands.cs`/`AiKnowledgeQueryHandlers.cs` 把几十个 Handler 堆在单文件，属于"新增代码不复用既有结构范式"。

---

### 4. 代码膨胀（冗长 if-else / 深层嵌套 / 可策略化控制流）

#### 4.1 【中】`GetAiKnowledgeOpsSummaryQueryHandler` 的 10 个 `case` 双 switch

`AiKnowledgeOpsQueryHandlers.cs:201-238`：先遍历分组，再对 `Status` 做 5 分支 switch、对 `VectorSyncStatus` 做 4 分支 switch，累加到 10 个局部 int。新增状态就要同步改两处 switch。

**建议**：状态计数用 `Dictionary<string,int>`（或枚举→累加器映射）一次归类，避免分支爆炸；或抽 `AiKnowledgeOpsTally` 聚合器。

#### 4.2 【中】`KnowledgeChunker.ChunkForIndex` 的控制流

见 §1.1。`preset` 的 `one/qa/table/presentation` + 短路 + `parentChild` 组合判定层层内嵌，是典型的"该用策略/责任链简化"的结构；当前用大 `if` + 局部函数承载。

#### 4.3 【中】`UpdateAiKnowledgeCommandHandler` 的 `requiresReindex` 布尔串

`:166-168` 用 8 个 `||` 的 bool 串联判断是否重建，可读性差、易漏项。**建议**：用 `SettingsChangeSet`（记录哪些维度变化）统一推导，或让实体返回变更位枚举。

#### 4.4 【正面】分块主策略已多态化

`KnowledgeChunkingStrategies.Resolve`（`KnowledgeChunker.cs:649-672`）用 `switch` 表达式按名选择 `Recursive/TokenAware/Hierarchical/Semantic` 策略类，是"多态替代 if-else"的正确示范；`Resolve` 里未知策略直接抛 `DomainException` 而非静默回退，也符合"静默回退比崩溃更坏"的工程取舍。

---

### 5. 架构腐化（破坏既有结构 / 引入冲突依赖）

#### 5.1 【高】模块 Core 直接依赖 `Npgsql`，且该包未登记白名单

- `MudAdmin.Modules.AiKnowledge.Core.csproj:22` 声明 `<PackageReference Include="Npgsql" />`。
- `PgVectorVectorStore.cs` / `AiMemoryVectorStore.cs`（`PgVectorMemoryStore`）直接 `new NpgsqlConnection(...)`、`NpgsqlCommand`、`NpgsqlDbType`。

而 `InfrastructureBoundaryTests.PackageFamilies`（`InfrastructureBoundaryTests.cs:59-95`）**没有 `Npgsql` 条目**；"厂商包只能出现在唯一宿主"校验对未知前缀直接 `continue`（`:243-246`），于是 `Npgsql` **天然漏网**。对比：同文件对 `Microsoft.Extensions.Http`、`Microsoft.Extensions.Diagnostics.HealthChecks` 都明确给了 `MudAdmin.Modules.AiKnowledge.Core` 白名单（`:85`、`:87`），唯独数据库驱动 `Npgsql` 未登记。

这与 `backend/AGENTS.md` §后端硬约束"模块只可引用 SharedKernel / Api.Contracts / Infrastructure.Abstractions；禁止引用适配器、不得自行 new Redis/Excel/MQTT 客户端"直接冲突——向量库驱动同属此类厂商客户端。

**建议**：将向量存储的**厂商实现下沉到适配器**（如 `MudAdmin.Platform.Storage` 或新建 `MudAdmin.AI.VectorStore` 适配器），模块只保留 `IVectorStore` 端口与集合/目标编排；若确需暂留模块内，则必须把 `Npgsql` 登记进 `PackageFamilies` 且 owner 收敛到明确程序集，堵住"任意模块可引任意包"的口子。

#### 5.2 【高】基础设施实现内嵌在纵向切片模块，分层不一致

`IVectorStore`/`IAiMemoryVectorStore` 属于基础设施能力端口，但其 **PgVector/Qdrant/BuiltIn 三套厂商实现全部写在模块 Core 的 `Persistence/` 目录内**，与"模块禁止引用适配器、基础设施放适配器层"的既有分层相悖（见 `backend/AGENTS.md` 架构图与适配器矩阵）。这也直接导致 §5.1 的 Npgsql 越界与 §2.1 的重复实现。

**建议**：把三套 `*VectorStore` 移入适配器程序集，模块通过 Hosting/组合根注入；`AiKnowledgeModule.AddMudAdminAiKnowledgeModule` 里 `AddKeyedScoped<IVectorStore, ...>` 的注册随之迁出。

#### 5.3 【中】反射手工组装表达式树，强耦合 FreeSql 内部 API

`Application/AccessControl/AiKnowledgeVisibilityPushdown.cs:23-52`：通过反射抓取 `IFreeSql.Select`、`ISelect<T>.Where`、`ISelect0<ISelect<T>,T>.Any` 并手工 `Expression.Call` 拼 EXISTS 子查询。注释已说明这是为绕过 FreeSql 3.5.312 的别名绑定 bug，属"无奈但必要"的取舍；但**对 `ISelect0<,,>` 等内部泛型签名的强依赖**，使 FreeSql 升级极易编译期/运行期断裂。

**建议**：将这段适配收敛为单点封装（已基本做到）并**配套升级冒烟用例**（已有 `AiKnowledgeOpsSqliteTests`）；同时把 FreeSql 版本锁定与"升级必须回归此文件"写入适配器层说明。

#### 5.4 【中】`AiKnowledgeIndexPublicationStore` 两处 Ocr 字段拷贝重复

`AiKnowledgeIndexPublicationStore.cs:39-71`（`ReplaceChunksAsync`）与 `123-153`（`PrepareExternalAsync`）几乎逐字段重复拷贝 `OcrApplied/OcrPages/UnreadablePages/.../DegradedReasons` 等 10 余个字段，仅状态与 Stage 不同。新增诊断字段需两处同改，易漏。

**建议**：抽 `BuildDocumentUpdateFromDiagnostics(document)` 复用。

#### 5.5 【低】`AiKnowledgeStore.UpdateAsync` 20+ `.Set(...)` 字段耦合

`AiKnowledgeStore.cs:52-76` 逐字段 `.Set(...)` 写回 21 个属性。新增库级字段必须同步改实体、DTO、Handler、Store 四处（实体 `AiKnowledge.cs`、`AiKnowledgeDtos.cs`、`AiKnowledgeCommands.cs`、本 Store），是"新增字段多点同步"的腐化温床。

**建议**：评估封装为 `fsql.Update<AiKnowledgeRow>().SetSource(entity, 白名单列)` 之类的集中映射，或明确"列白名单"单一来源。

---

## 三、做得好的地方（避免只挑刺）

1. **检索流水线拆分真实**：`Target 准备 → Embedding → Recall → Fusion → PostProcess → Citation` 各阶段职责清晰、依赖注入、`RetrievalTraceSink` 可观测，且有 helper 保留门禁。
2. **策略模式到位**：`IChunkingStrategy` + 多实现 + `KnowledgeChunkingStrategies.Resolve` 用多态 + `switch` 表达式，未知策略显式抛异常。
3. **访问控制集中**：`AiKnowledgeAccessGuard` 单一实现，能力位批量 4 次查询不随行数增长，注释明确拒绝外部 `ISelect` 变量嵌入 `Any` 的坑，并单点封装。
4. **领域模型有真实不变量**：`AiKnowledgeDocument` 的 `Claim/Reclaim/Complete/Cancel/Reprocess` 状态机校验严格，代次/租约 fencing 逻辑严谨。
5. **注释与门禁意识强**：`AGENTS.md` 的硬约束（`TimeProvider`、`JsonDefaults`、`[LoggerMessage]`）在模块内基本遵守（本次 grep 未发现 `DateTime.Now` / `new JsonSerializerOptions(` 违规）。

---

## 四、整改优先级建议

| 优先级 | 事项                                                                                | 涉及位置                                                                                | 预期收益                       |
| ------ | ----------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------- | ------------------------------ |
| P0     | `Npgsql` 登记白名单 or 向量实现下沉适配器                                           | `Core.csproj:22`、`InfrastructureBoundaryTests.cs:59-95`、`Persistence/*VectorStore.cs` | 堵住模块引用厂商驱动的架构缺口 |
| P0     | 将 `Chunking` 目录纳入 `GodClass` 行预算扫描，拆分 `KnowledgeChunker`               | `GodClassArchitectureTests.cs:1428`、`KnowledgeChunker.cs`                              | 消除最大的上帝门面与门禁盲区   |
| P1     | 抽取向量厂商低层客户端，消除 Qdrant/PgVector 双份实现                               | `Persistence/*VectorStore.cs`、`AiMemoryVectorStore.cs`                                 | 降重复、提内聚                 |
| P1     | `ChunkForIndex` / `ProcessAsync` 长参数收敛为请求/上下文对象                        | 见 §3.1、§3.2                                                                           | 提可读性与可维护性             |
| P2     | 拆分 `AiKnowledgeCommands.cs` / `AiKnowledgeQueryHandlers.cs` 为"一 Handler 一文件" | 见 §1.2                                                                                 | 对齐工作流范式、降文件级上帝   |
| P2     | `Update` 命令 `ChangeXxx` 序列 / `requiresReindex` 布尔串收敛到实体方法             | `AiKnowledgeCommands.cs:108-174`                                                        | 降长方法、减少新增字段同步点   |
| P3     | 汇总查询 switch → 计数映射；Publication Store Ocr 字段拷贝去重                      | 见 §4.1、§5.4                                                                           | 降分支/去重                    |

---

## 五、附：关键证据索引

- `Application/Chunking/KnowledgeChunker.cs`（680 行，单类型约 620 行）
- `Application/Commands/AiKnowledgeCommands.cs`（735 行，30+ Handler）
- `ReadModels/AiKnowledgeQueryHandlers.cs`（689 行，`DecorateAsync` 58-144）
- `ReadModels/AiKnowledgeOpsQueryHandlers.cs:201-238`（双 switch）
- `Persistence/AiMemoryVectorStore.cs`（492 行，1 门面 + 3 实现）
- `Persistence/PgVectorVectorStore.cs` / `QdrantVectorStore.cs` / `BuiltInVectorStore.cs`（三套 `IVectorStore`）
- `MudAdmin.Modules.AiKnowledge.Core.csproj:20-23`（`Npgsql` / `Microsoft.Extensions.Http` / `HealthChecks`）
- `tests/MudAdmin.ArchTests/InfrastructureBoundaryTests.cs:59-95`（PackageFamilies 无 Npgsql）、`:243-246`（未知前缀 continue）
- `tests/MudAdmin.ArchTests/GodClassArchitectureTests.cs:1428-1432`（预算扫描仅 Indexing/Retrieval/Persistence）
- `Application/AccessControl/AiKnowledgeVisibilityPushdown.cs:23-52`（反射表达式）
- `Persistence/AiKnowledgeIndexPublicationStore.cs:39-71 / 123-153`（Ocr 字段重复拷贝）
- `Persistence/AiKnowledgeStore.cs:52-76`（20+ `.Set(...)`）

---

## 六、多维方案评审（2026-12-17 复核）

> 复核方式：逐条对照当前源码与门禁实现，不采信报告结论本身。下列判定分「成立 / 部分成立 / 不成立」。

### 6.1 高级程序员视角（真实性 / 必要性 / 业务完整性 / 重复冗余 / 最优解）

| 报告条目                              | 判定                         | 复核证据与意见                                                                                                                                                                                                                                                                                                                       |
| ------------------------------------- | ---------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| 1.1 KnowledgeChunker 上帝门面         | **成立**                     | 实测 680 行；`GodClassArchitectureTests.KnowledgeSliceBudgetSourceFiles()`（`:1529-1533`）确实只拼 Indexing/Retrieval/Persistence，`Application/Chunking` 完全在预算外。局部函数是有意内聚且有注释，但「预设选择 + 三种预设算法 + 区域语义 + 坐标回填 + 契约校验」同处一类，拆分收益真实。                                           |
| 1.2 Commands/QueryHandlers 文件级上帝 | **部分成立**                 | 行数属实（735 / 689）。但「偏离一 Handler 一文件惯例」不准确：工作流自身即多 Handler 同文件（`FlowDefinitionCommands.cs` 8 个 / 452 行、`FlowFormCommands.cs` 9 个 / 520 行）。真问题是**Commands / ReadModels / Domain / Dtos 没有任何行预算门禁覆盖**，属门禁空白，不是组织范式违规。结论：纳管预算即可，不强制一 Handler 一文件。 |
| 1.3 Update Handle 长方法 + 特性嫉妒   | **成立**                     | `AiKnowledgeCommands.cs:116-173`，20 个 `ChangeXxx` + 8 个 bool 串联（`:165-168`）。                                                                                                                                                                                                                                                 |
| 1.4 DecorateAsync 巨型装配            | **成立**                     | `AiKnowledgeQueryHandlers.cs:58-144`，单方法 7 次批量查询 + 40 余字段手工装配，且被 3 个 Handler 复用。                                                                                                                                                                                                                              |
| 1.5 ChangeXxx 泛滥                    | **部分成立**                 | 20 个 `ChangeXxx` 属 DDD 行为内聚，本身不是坏味道；真实成本在其调用方（见 1.3）。单独「治理」ChangeXxx 没有收益。                                                                                                                                                                                                                    |
| 2.1 向量双套实现重复                  | **成立**                     | PgVector/Qdrant/BuiltIn 与 Memory 三对实现重复 `new NpgsqlConnection`、`ExecuteAsync` 样板、`ToPgVectorText`、UNNEST 批量写、余弦计算，属实。                                                                                                                                                                                        |
| 2.2 Chunking 模块化幻象               | **成立**                     | 策略接口是真拆分；门面仍承载大半算法，且目录无门禁守护。                                                                                                                                                                                                                                                                             |
| 3.1 ChunkForIndex 12 参               | **成立**                     | 四类语义混装，调用方易错位。                                                                                                                                                                                                                                                                                                         |
| 3.2 检索流水线长签名                  | **部分成立**                 | `ProcessAsync` 8 参中含 `timeoutToken` 与 `ct` 两个取消令牌，语义重叠确实存在；但均为内部 single-caller 方法，收敛优先级低于 3.1。                                                                                                                                                                                                   |
| 3.3 Command/Query 组织偏离惯例        | **不成立**                   | 见 1.2：工作流同样多 Handler 同文件，无此硬惯例。                                                                                                                                                                                                                                                                                    |
| 4.1 OpsSummary 双 switch              | **成立**                     | `AiKnowledgeOpsQueryHandlers.cs:201-238`，10 分支双 switch。                                                                                                                                                                                                                                                                         |
| 4.3 requiresReindex 布尔串            | **成立**                     | 8 个 `\|\|` 串联，新增字段易漏。                                                                                                                                                                                                                                                                                                     |
| 5.1 Npgsql 未登记白名单               | **成立（但建议方案需修正）** | `PackageFamilies`（`InfrastructureBoundaryTests.cs:59-95`）确无 Npgsql；`:243-246` 对未登记前缀直接 `continue`，导致漏网。但报告首选的「下沉适配器」**不可行**：`BuiltInVectorStore` 依赖 `IFreeSql` 与模块实体 `AiKnowledgeChunk/Document/VectorTarget`，而适配器不得引用模块。见 6.2。                                             |
| 5.2 基础设施实现内嵌模块              | **部分成立**                 | 分层原则正确，但向量端口与 BuiltIn 实现天然属于知识库切片（payload 与模块实体强耦合）。应作为**显式架构例外**登记，而非搬迁。                                                                                                                                                                                                        |
| 5.3 反射表达式树                      | **成立（已有缓解）**         | `AiKnowledgeVisibilityPushdown` 单点封装，`backend/AGENTS.md` 已记录 FreeSql 别名 bug，`AiKnowledgeOpsSqliteTests` 已守护。缺的只是「升级必回归」的显式说明。                                                                                                                                                                        |
| 5.4 PublicationStore Ocr 字段重复拷贝 | **成立**                     | `:39-71` 与 `:123-153` 两段 10 余字段逐字段重复。                                                                                                                                                                                                                                                                                    |
| 5.5 Store 21 个 `.Set(...)`           | **成立**                     | `AiKnowledgeStore.cs:52-76`。                                                                                                                                                                                                                                                                                                        |

**功能重复与冗余结论**：真正需要消除的重复只有三处 —— 向量厂商低层样板（2.1）、PublicationStore 诊断字段拷贝（5.4）、DecorateAsync 的批量加载与行映射（1.4）。其余多为「大而无当」而非重复。

**最优解判断**：

- 5.1 的最优解不是搬迁，而是**登记 Npgsql 所有者 + 堵住「未登记前缀直接放过」的门禁漏洞**：对模块工程要求每个 `PackageReference` 都必须命中 `PackageFamilies`，使「任意模块引任意包」在门禁层不可能再发生。
- 1.1 的最优解是「薄门面 + 协作者 + 预算纳管」，而非仅加预算数字。

### 6.2 系统架构师视角（前后端闭环 / 架构合理性 / 兼容性）

- **前后端闭环**：本模块为纯后端切片，本次审查未涉及前端契约变更；`docs/contracts/*.json` 无相关内容，无前后端联动改造。
- **分层兼容性**：`IVectorStore` / `IAiMemoryVectorStore` 端口在 `Api.Contracts`，模块 Core 持有实现与注册（`AiKnowledgeModule.cs:49-54`）。由于 `BuiltInVectorStore` 直写模块实体表、`AiVectorCodec` 被索引/同步链路共用，向量实现的**归属地就是知识库切片**。报告 5.2 的「移入适配器」会引入模块→适配器或适配器→模块的非法依赖，属方向性错误；正确做法是把该例外写入 `backend/AGENTS.md` 分层说明，并让门禁继续保证「除已登记厂商包外模块不得引适配器」。
- **事务/事件兼容性**：本次不改动 `ITransactionalCommand` 标注、`AggregateEvents.MarkSaved`、发件箱时序，无兼容性风险。
- **一步到位**：项目未发布，无历史数据/过渡方案约束，可按新结构直接重构（本报告同意该前提）。

### 6.3 质量保障视角（可落地测试方案）

已有回归网较完整：`Chunking/`（7 个测试类）、`Retrieval/`（12 个）、`Persistence/*SqliteTests`（6 个）、`VectorStores/`（6 个）、`Module/`（2 个）。重构具备安全网。

尚缺、需随本次补齐：

1. `Application/Chunking` 纳入预算后的新增协作者**金丝雀登记**（防止新增文件绕开预算）。
2. 「模块工程包必须登记」规则的**金丝雀用例**（先证明判据能命中未登记包）。
3. 拆分后各协作者的**定向单测**（ TablePreset / ParentChild / Presentation / RegionSemantic ）——现有测试已间接覆盖，补直接用例用于锁定行为。
4. FreeSql 升级冒烟说明（5.3）写入适配器/模块说明，不新增重量级用例。

---

## 七、修订后的分阶段实施方案

> 与 §四 相比的修订点：5.1/5.2 由「下沉适配器」改为「登记例外 + 门禁堵洞」；1.2 由「一 Handler 一文件」改为「按子域拆文件 + 预算纳管」；新增阶段零（文档）。

### 阶段零：评审定稿

- [x] 逐条复核并写入 §六。
- [x] 修订 §四 优先级为下方阶段计划。

### 阶段一（P0）：门禁堵洞 + 上帝门面拆分

1. `InfrastructureBoundaryTests`：
   - `PackageFamilies` 登记 `("Npgsql", ["MudAdmin.Modules.AiKnowledge.Core"])`；
   - 新增「模块工程的 PackageReference 必须全部登记」用例（含金丝雀），废除模块侧「未登记前缀 `continue`」的漏网路径。
2. `GodClassArchitectureTests`：
   - 新增 `KnowledgeChunkingDir` 并纳入 `KnowledgeSliceBudgetSourceFiles()`；
   - 登记 `KnowledgeChunker` 及拆分后协作者预算，并加「新增协作者必须登记预算」金丝雀。
3. 拆分 `KnowledgeChunker`：
   - 抽出 `TablePresetChunker` / `ParentChildChunker` / `PresentationChunker` / `RegionSemanticApplier` / `ChunkCoordinateFiller`；
   - `ChunkForIndex` 长参数收敛为 `Chunk(ChunkRequest, ChunkPolicy, ICollection<string>? notes)`，门面只保留策略解析、选项构建与出口收口。

### 阶段二（P1）：去重与长参数收敛

1. 向量低层客户端：抽 `PgVectorConnectionExecutor` / `QdrantVectorHttpClient`，供知识库与记忆两条链路复用；`AiMemoryVectorStore.cs` 按实现拆文件。
2. 检索运行上下文：`ProcessAsync` / `RerankAsync` 的 `(plan, embedding, recall, trace, timeoutToken, ct)` 收敛为 `RetrievalRun`。

### 阶段三（P2）：文件级上帝拆分与写命令收敛

1. `AiKnowledgeCommands.cs` 按子域拆为 `AiKnowledgeBasicCommands.cs` / `AiKnowledgeDocumentCommands.cs` / `AiKnowledgeVectorOutboxCommands.cs`。
2. `AiKnowledgeQueryHandlers.cs` 拆出 `AiKnowledgeVoAssembler`（批量上下文加载与行→VO 映射分离）。
3. `UpdateAiKnowledgeCommandHandler` 的变更位收敛为实体侧 `ApplySettings` 返回变更集。

### 阶段四（P3）：分支与拷贝去重

1. `GetAiKnowledgeOpsSummaryQueryHandler` 双 switch → 计数映射 / `AiKnowledgeOpsTally`。
2. `AiKnowledgeIndexPublicationStore` 两处诊断字段拷贝 → `BuildDocumentUpdateFromDiagnostics`。
3. `AiKnowledgeStore.UpdateAsync` 21 个 `.Set(...)` → 列白名单集中映射。

---

## 八、实施记录

### 阶段零：评审定稿

- §六 逐条复核完成；§七 按修订结论重排阶段零～四（5.1/5.2 改「登记例外 + 门禁堵洞」，1.2 改「按子域拆文件 + 预算纳管」）。

### 阶段一：门禁堵洞 + 上帝门面拆分

1. `InfrastructureBoundaryTests`：`PackageFamilies` 登记 `("Npgsql", ["MudAdmin.Modules.AiKnowledge.Core"])`；新增「模块工程的 PackageReference 必须全部登记」用例并带金丝雀（先证明判据能命中未登记包），废除模块侧「未登记前缀直接放过」的漏网路径。
2. `GodClassArchitectureTests`：新增 `KnowledgeChunkingDir` 并纳入 `KnowledgeSliceBudgetSourceFiles()`；登记 `KnowledgeChunker` 及拆分后协作者的行预算，新增「新出现源文件必须登记预算」金丝雀。
3. `Application/Chunking` 拆分：新增 `ChunkRequest` / `ChunkPolicy` / `ChunkCoordinateFiller` / `TablePresetChunker` / `ParentChildChunker` / `PresentationChunker` / `RegionSemanticApplier`；`ChunkForIndex` 的 12 参收敛为 `Chunk(ChunkRequest, ChunkPolicy, ICollection<string>? notes)`，门面只保留策略解析、选项构建与出口收口。

- 验证：`MudAdmin.ArchTests` 全绿；`Chunking/` 测试类随重构同步通过。

### 阶段二：去重与长参数收敛

1. 新增 `Core/Persistence/PgVectorConnectionExecutor.cs`（连接执行 + `ToPgVectorText`）与 `QdrantVectorHttpClient.cs`（客户端、集合 URI、状态校验）；`PgVectorVectorStore` / `QdrantVectorStore` / `AiMemoryVectorStore` 共用，删除各自的私有样板。`AiMemoryVectorStore.cs` 拆为 `BuiltInMemoryStore.cs` / `QdrantMemoryStore.cs` / `PgVectorMemoryStore.cs`。
2. 新增 `RetrievalRun`；`AiKnowledgePostRetrievalPipeline.ProcessAsync` / `RerankAsync` 的 `(plan, embedding, recall, trace, timeoutToken, ct)` 收敛为该上下文 + `ct`。

- 验证：Core 构建 0 警告 0 错误；VectorStores 64 通过 / 1 跳过，Retrieval 199 通过 / 2 跳过（均 net10 + net11）。

### 阶段三：文件级拆分与写命令收敛

1. `AiKnowledgeCommands.cs` 删除，按子域拆为 `AiKnowledgeBasicCommands.cs` / `AiKnowledgeDocumentCommands.cs` / `AiKnowledgeVectorOutboxCommands.cs`。
2. 新增 `ReadModels/AiKnowledgeVoAssembler.cs`（批量加载模型/文档计数/引用摘要/能力位/所有者部门 + 行→VO 映射）；`GetAiKnowledgePageQueryHandler` / `GetAiKnowledgeQueryHandler` / `GetAiKnowledgePreviewTargetsQueryHandler` 统一注入，删除原 `DecorateAsync`；`AiKnowledgeModule` 补 `AiKnowledgeVoAssembler` 的 Scoped 注册。
3. 新增 `Domain/IAiKnowledgeSettings.cs`，`AiKnowledgeBo` / `AiKnowledgeUpdateBo` 隐式实现；实体新增 `ApplySettings` 返回「是否需重建」变更位；Add/Update 处理器改为调用 `ApplySettings`（Update 再以 `modelChanged || rebuildRequired` 决定重建）。

- 验证：Core 构建 0 警告 0 错误；模块测试 674 通过 / 3 跳过（双 TFM）；ArchTests 全绿。

### 阶段四：分支与拷贝去重

1. 新增 `ReadModels/AiKnowledgeOpsTally.cs`（读模型聚合器，不放 Domain 命名空间以免被「领域实体必须显式映射」门禁误报）；`GetAiKnowledgeOpsSummaryQueryHandler` 的双 switch 改为 `tally.Add(...)` + `DocumentCount/VectorCount` 读取。
2. `AiKnowledgeIndexPublicationStore` 新增唯一字段映射 `BuildDocumentUpdateFromDiagnostics`，`ReplaceChunksAsync` 与 `PrepareExternalAsync` 共用（`PublishedTargetId` 因两路径语义不同仍由调用方单独写入）。
3. `AiKnowledgeStore.UpdateAsync` 的 21 个逐列 `.Set(...)` 收敛为单个 `Set(a => new AiKnowledgeRow { ... })` 列映射块，可写列清单集中一处。

- 新增测试：`Domain/AiKnowledgeOpsTallyTests.cs`（双维度累计 / 未知状态 / 非正计数 / 空向量状态 4 例）；`AiKnowledgeOpsSqliteTests` 增「队列总览应按状态与向量状态双维度计数且只统计可见库」。
- 验证：模块测试 679 通过 / 3 跳过（双 TFM）；ArchTests 259 全绿（双 TFM）；ContractTests 173 全绿（net10）。

### 最终门禁

- `./tools/gate.ps1`（Fast / net10.0）：**EXIT=0**。汇总：ArchTests 259 通过；ContractTests 173 通过；AiKnowledge 679 通过 / 3 跳过；Demo 28；DocumentLibrary 132；Workflow 1040；UnitTests 2540 通过 / 2 跳过；IntegrationTests（Category=Component）588 通过 / 1 跳过。
- 补充复跑：ArchTests、AiKnowledge 模块测试在 net10.0 与 net11.0 均全绿。

### 实施期修正记录

- `QdrantVectorHttpClient.EnsureSuccess` 初版误写成 `async Task` + `await Task.Yield()`（无意义异步），改为同步方法。
- `ApplySettings` 初版误置于命令处理器内，与方案「实体侧变更位」不符，已重构为接口 + 实体方法。
- 阶段四暴露两个门禁/装配缺口并修复：① `AiKnowledgeVoAssembler` 未在 `AiKnowledgeModule` 注册（契约测试宿主启动失败）；② tally 原放 Domain 命名空间触发「领域实体必须显式配置映射」，移至 ReadModels。
