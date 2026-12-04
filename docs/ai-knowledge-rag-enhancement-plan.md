# AI 知识库功能完善方案（[RAG.NET](http://RAG.NET) 对标落地）

> 状态：规划中（待评审）  
> 角色：产品经理 + 系统架构师  
> 范围：`backend/modules/MudAdmin.Modules.AiKnowledge`、`backend/framework/MudAdmin.Documents`、`backend/framework/MudAdmin.Ai`、`frontend/admin/src/views/system/ai-knowledge`、相关契约与配置  
> 前置阅读：`ai-knowledge-completion-plan.md`（权限/混合检索/Rerank 收口，已实施）→ `backend/AGENTS.md`（分层/CQRS/模块范式硬约束）→ `ai-maf-integration.md`（模型资产与 MCP）  
> 对标工程：`D:\Repos\Rag.NET`（本地源码，允许直接移植核心算法）  
> 评审状态：**已评审（四视角）**，下文 §0.1 为评审结论与对本方案的修订，正文对应处已同步修正；P0/P1 已实施，P2/P3 见 §9 状态。

* * *

## 0.1 评审结论与修订（四视角，先行落地）

> 本节为评审产出，权威优先于后文原始描述；两者冲突时以本节为准，正文已按此修正。

### 0.1.1 产品经理视角——问题真实性 / 必要性 / 业务闭环

- **问题真实存在（已核实）**：`AiKnowledgeTextChunker.Split` 确为“单层字符窗口 + 单层分隔符回溯、无代理对保护、`EstimateTokens` 为启发式（英文/4 + 非英文/1）”；`PgVectorVectorStore.Sql.BuildEnsureCollection` 只建表 + 两个 btree 索引（无 HNSW）；`AiKnowledgeRetriever` 在 RRF/可选 Rerank 后直接按字符预算拼装上下文，无去重 / 多样性 / 上下文预算 / Lost-in-the-Middle。方案对现状的描述准确，非臆造。
- **必要性成立**：分块质量与规模化检索是本模块进入生产的两处硬伤，P0/P1 是性价比最高的修复。
- **业务逻辑完整性问题（修订）**：
  1.  **F-10（typed 元数据过滤）缺乏消费方**——当前没有任何页面/接口向检索传入元数据过滤条件（`AiVectorFilter` 仅按知识库/文档/代次过滤）。为“未来可能用”在 PgVector/Qdrant/BuiltIn 三后端各写一套 typed 过滤属**过度设计**。→ **降级为 P3“按需”，本轮不做**，待出现真实过滤场景（按标题/时间/标签检索）再实现。
  2.  **知识库级 `chunking_strategy` 覆盖列（§3.5）无驱动需求**——全局配置已足够；单库覆盖会引入“建库后改策略需重建索引”的运营复杂度。→ **不新增该列**，全局策略即可。
  3.  **规模化目标的前提需写明**：`5 万块 P95 < 300ms` 仅在 `Ai:VectorStore:Provider=PgVector` 且启用 HNSW 时成立；默认 `BuiltIn` 仍是内存暴力扫描。目标口径已限定。
  4.  **补充回归验收**：所有增强开关（去重 / 预算 / LostInTheMiddle）关闭时，检索输出必须与现状逐位一致——否则视为回归。

### 0.1.2 系统架构师视角——闭环 / 合理性 / 兼容性

- **分层闭环成立**：算法纯逻辑进 `Application/`，不引 `Rag.NET.*`；ONNX 运行时属适配器层 `framework/MudAdmin.Ai`；模块仅依赖 `SharedKernel/Api.Contracts/Infrastructure.Abstractions`。经核实 `InfrastructureBoundaryTests` 的 `PackageFamilies` 未限制 `Microsoft.ML.Tokenizers` / `Microsoft.ML.OnnxRuntime`，模块引 NuGet 合法。
- **修订 1（关键缺陷）：PostRetrieval 顺序错误**。原文 §4.3 写 `去重 → MMR → LostInTheMiddle → ContextBudget`。这与 RAG.NET `ContextBudgetBehavior` 的显式设计相悖——预算必须**在重排之前**执行，否则 LostInTheMiddle 刻意把弱块放中间，预算将按“位置”而非“排名”丢弃中段块。→ **修正为 `RedundancyFilter → (MMR) → ContextBudget → LostInTheMiddle`**（本文 §4.3 已改）。
- **修订 2：Redundancy/MMR 不应重新 embedding**。RAG.NET 原实现 `Re-embeds all chunks`；本模块 `ai_knowledge_chunk.vector` 已本地持久化，应直接读向量算余弦，**避免重复调用 embedding**。→ 新增仓储端口 `ListChunkVectorsAsync(chunkIds)`，检索侧复用已存向量。
- **修订 3：ContextBudget 用索引期 `TokenCount`**，而非查询期重新 token 化——更省、且与索引分块口径一致。→ 把 `TokenCount` 加入 `AiKnowledgeCitationRow`。
- **修订 4：PgVector `hnsw.iterative_scan` 的 GUC 泄漏风险**。Npgsql 连接池复用物理连接，`SET hnsw.iterative_scan` 为会话级设置会在归还后污染其他请求。→ 必须在同一连接内 `RESET`（`try/finally`），且按扩展版本 `>= 0.8` 与维度 `< 上限` 门控。
- **修订 5：坐标口径澄清**。P0 无结构化解析，`TextChunk.StartPosition/EndPosition` 为**相对全文**的字符区间；P2 引入 `DocumentSection` 后，结构化分块（Hierarchical）仍将块位置回链为**全文坐标**（面包屑只进文本，不改坐标），不采用 section 相对坐标。
- **包版本已核实可用**：`Microsoft.ML.Tokenizers 3.0.0` + `Microsoft.ML.Tokenizers.Data.Cl100kBase 3.0.0`、`Microsoft.ML.OnnxRuntime 1.32.0` 均在离线缓存中，可正常还原。

### 0.1.3 高级程序员视角——重复 / 冗余代码

- 经全仓检索，`RedundancyFilter / MmrSelector / LostInTheMiddle / IChunkingStrategy / TextChunk / RuneBoundary / TokenWindow` 均**无既有实现**，不存在重复造轮子。
- **禁止新旧并存**：不保留旧 `AiKnowledgeTextChunker.Split` 与 `EstimateTokens` 旧路径（未发布，直接替换）；旧启发式仅作 tokenizer 不可用时的兜底保留为私有方法。`AiKnowledgeTextChunker` 演进为注入 `IOptions` 的 `KnowledgeChunker` 门面，并删除静态类与其单测（改测新策略）。
- **避免多后端 typed 过滤冗余**：见 §0.1.1 第 1 条，F-10 不实现，减少三份重复过滤逻辑。

### 0.1.4 质量保障视角——可落地测试方案

- 采用**纯 SQL 形状测试 + 纯函数单测**（无需真实库 / 网络）：
  - 分块：中英文多级分隔符回退、句边界优先、超长无分隔符硬切不越界、**emoji/代理对不产生孤立半代理**、token 模式按 token 上限切且重叠 < 窗口。
  - PgVector：HNSW 索引 SQL 形状（维度 ≤ 上限建、超限跳过）、`iterative_scan` 的 SET/RESET 成对出现、typed 过滤（若实现）。
  - PostRetrieval：近重复块丢弃、按 token 整块丢弃（不中途截断）、LostInTheMiddle 高分段在首尾。
  - 索引/检索端到端：块含位置且随引用返回；**全部开关关闭时输出与基线一致**（回归门禁）。
- 既有 `PgVectorVectorStoreTests.建集合SQL应包含表结构和两个索引…` 断言 3 条语句，将随 HNSW 新增索引更新为 4 条。

### 0.1.5 本轮实施范围裁定

| 阶段 | 项 | 本轮 | 说明 |
| --- | --- | --- | --- |
| P0 | F-01/F-02/F-03/F-04/F-05 | ✅ 实施 | 分块内核（Recursive/RuneBoundary/TokenAware/真实 token）+ PgVector HNSW + iterative_scan |
| P1 | F-06/F-07/F-08/F-09 | ✅ 实施 | 位置元数据 + 余弦去重 + token 上下文预算 + Lost-in-the-Middle |
| P1 | F-10 typed 过滤 | ⏸ 延后 | 无消费方，避免过度设计，并入 P3 |
| P2 | F-11/F-12/F-13/F-14 | ✅ 已实施（第二轮） | 结构化解析 DocumentSection + Hierarchical；父子分块（改采“父块随子块落库”紧凑设计）；MMR 多样性 |
| P2 | F-15 本地 ONNX 重排 | ⏸ 跳过 | 无可用 `.onnx` 模型资产，无法验证，按约定跳过 |
| P3 | F-16 语义分块 | ✅ 已实施 | 句子 embedding 断点分组（复用已存句向量做离线单测）；成本较高、默认关闭 |
| P3 | F-18 OCR | ✅ 已实施 | SimdPaddleOCR + 内置中文模型（纯托管）；图片与扫描件 PDF 内嵌图 OCR；实测识别通过 |
| P3 | F-20 Qdrant | ✅ 已实施(REST) | 修复过滤格式与鉴权头缺陷，对 192.168.90.79:6333 实连往返验证通过；gRPC SDK 暂缓（提供端点为 REST） |
| P3 | F-17 / F-19 | ⏸ 单独立项 | HyDE/MultiQuery 需聊天模型；RAPTOR/GraphRAG 大型项目 |

* * *

## 0\. 约束与前提

1.  **未发布，零兼容包袱**：不保留历史数据迁移、不做双写/灰度。表结构、集合命名、分块模型、`TextChunk` 契约可整体重设计；下线旧 `AiKnowledgeTextChunker` 直接替换，不保留过渡分支。
2.  **允许直接抄 [RAG.NET](http://RAG.NET) 核心代码**：分块策略、`TokenWindowSplitter`、`RuneBoundary`、向量库 HNSW 逻辑、检索后处理（去重/MMR/上下文预算/Lost-in-the-Middle）、ONNX 重排等可**按源码移植**。但必须遵守本仓库分层：
    -   算法/纯逻辑进模块内 `Application/`，依赖本模块领域类型，**禁止引用 `Rag.NET.*` 程序集**（照抄代码而非引包）。
    -   第三方依赖走 NuGet（版本统一写 `backend/Directory.Packages.props`，csproj 用无版本 `<PackageReference>`）。
    -   适配器依赖（如 ONNX 运行时、外部 rerank 服务）放 `framework/MudAdmin.Ai`，模块仅依赖 `Api.Contracts` 端口。
3.  **模块可引用面**：`MudAdmin.Modules.AiKnowledge` 只允许引用 `SharedKernel` / `Api.Contracts` / `Infrastructure.Abstractions`，不得引用任何 `MudAdmin.*` 适配器或组合根（`InfrastructureBoundaryTests` 门禁）。
4.  **保留的核心资产**：资源级授权、引用权限复核、软删/停用清理、操作日志、Quartz 索引/向量同步/删除三类 Job、outbox + tombstone + `IndexGeneration/PublishedTargetId` 的**代次强一致切换**——这些是本项目优于 [RAG.NET](http://RAG.NET) 的部分，本次只在其内部叠加能力，**不做替换**。

* * *

## 1\. 背景与目标

### 1.1 现状一句话

`AiKnowledge` 已具备完整的企业级知识库“系统”能力（CRUD、文档、授权、审计、后台索引、代次强一致、混合检索 + 可选 Rerank），但**检索质量与数据接入**停留在“能用”级别：分块是单层字符窗口且无结构/坐标，PgVector 无 ANN 索引，缺少去重/多样性/上下文预算/父子检索等增强链。

### 1.2 对标差距（源自审查结论，摘要）

| 维度 | 本项目现状 | [RAG.NET](http://RAG.NET) 能力 | 差距定性 |
| --- | --- | --- | --- |
| 分块算法 | 单策略字符窗口 + 单层分隔符，无 rune 保护，token 数为启发式 | Recursive/TokenAware/Semantic/Hierarchical/Proposition/Late 多策略，富 `TextChunk`（位置/元数据/预计算向量） | **质差**，需内核升级 |
| 向量存储 | BuiltIn 暴力扫描；PgVector 无 ANN 索引；仅归属字段过滤；Qdrant 手写 REST | HNSW + iterative\_scan；7 后端；typed 元数据服务端过滤；能力接口拆分；官方 SDK | **质差**，PgVector 索引最紧急 |
| 检索质量 | 向量 + 关键词 RRF + 可选外部 Rerank + 字符级截断 | 去重/MMR/Lost-in-Middle/上下文预算/父子检索/HyDE/MultiQuery/CRAG/RAPTOR/GraphRAG | **面差**，先补高性价比项 |
| 数据接入 | txt/md/csv/json/log/xml/yaml/docx/xlsx/pdf，无 OCR | PDF OCR、HTML、Office、EPUB、EML、ZIP、音频、Vision 等 10+ 解析器 | **面差**，按需补 |
| 系统能力 | 权限/审计/任务/强一致（强） | 无（库不含运营） | **本项目领先，保留** |

### 1.3 产品目标（可量化、可验收）

| 目标 | 度量 | 基线 → 目标 |
| --- | --- | --- |
| 分块质量 | 中文长文档块边界落在句/段落（人工抽检 20 篇） | 句中断裂率下降 ≥ 60% |
| 检索规模化 | 单知识库 5 万块时 P95 检索延迟 | 精确扫描 → HNSW，目标 < 300ms（同规格机） |
| 上下文质量 | 相同 TopK 下重复块占比 | 去重后近重复（cos≥0.95）块占比 < 5% |
| 答案可溯源性 | 引用可定位到原文位置的比例 | 新增 `StartPosition/EndPosition` 后 ≥ 95% |
| Prompt 成本 | 单次问答送入上下文字符数 | 上下文预算裁剪后下降 ≥ 20%（同 TopK） |

* * *

## 2\. 产品功能清单（PM 视角）

> 优先级：P0=本次必做（性能/质量硬伤）；P1=紧随其后（质量增强）；P2=结构升级；P3=按需/场景化。  
> “借鉴来源”指可移植的 [RAG.NET](http://RAG.NET) 源文件。

### 2.1 P0（内核与性能）

| 编号 | 功能 | 用户价值 | 借鉴来源 | 验收 |
| --- | --- | --- | --- | --- |
| F-01 | **递归多级分块**（中文/英文分隔符递归回退，替代单层回溯） | 中文长文块边界自然、检索命中更准 | `Rag.NET/Chunking/RecursiveChunkingStrategy.cs` | 中文文档不再在句子中间硬切 |
| F-02 | **代理对安全切分**（`RuneBoundary`） | 避免 emoji/生僻字切出乱码 | `Rag.NET/Chunking/RuneBoundary.cs` | 含 emoji 文档往返无 `�` |
| F-03 | **Token 感知分块 + 真实 token 统计**（可选按 token 切、按所选模型 tokenizer 统计） | 防超 embedding 模型 token 上限；`TokenCount` 准确 | `Rag.NET.Chunking/TokenAwareChunkingStrategy.cs`、`TokenWindowSplitter.cs` | 500 token 上限下无超长块 |
| F-04 | **PgVector HNSW 索引 + iterative\_scan** | 规模化检索性能从“精确扫描”到“近邻索引” | `Rag.NET.VectorStores.PgVector/PgVectorStore.cs` | 建索引 SQL 生效；过滤查询不空返 |
| F-05 | **可插拔分块策略框架**（`IChunkingStrategy`，知识库级可选策略） | 不同文档类型适配不同策略 | `Rag.NET.Abstractions/Abstractions/IChunkingStrategy.cs` | 切换策略无需改代码 |

### 2.2 P1（检索质量增强，性价比最高）

| 编号 | 功能 | 用户价值 | 借鉴来源 | 验收 |
| --- | --- | --- | --- | --- |
| F-06 | **分块位置与元数据**（`StartPosition/EndPosition/Heading/Page/Metadata`） | 引用可定位、支撑父子检索与过滤 | `Rag.NET.Abstractions/Models/TextChunk.cs` | 引用能回链原文区间 |
| F-07 | **余弦去重（RedundancyFilter）** | 去除近重复上下文，省 token、提相关性 | `Rag.NET/PostRetrieval/RedundancyFilter.cs` | 近重复块被丢弃并记日志 |
| F-08 | **上下文 token 预算（ContextBudget）** | 按模型上下文精确裁剪，按排位丢整块 | `Rag.NET/Retrieval/Behaviors/ContextBudgetBehavior.cs` | 超预算时从低排位整块丢弃 |
| F-09 | **Lost-in-the-Middle 重排** | 高相关块置于上下文首尾，提升注意力 | `Rag.NET/PostRetrieval/LostInTheMiddleReorderer.cs` | 开关开启后顺序两端为高分段 |
| F-10 | ~~typed 元数据过滤~~（**评审降级为 P3**：当前无消费方，避免三后端过度设计） | 按标题/页/时间/标签限定检索范围 | [RAG.NET](http://RAG.NET) 各 store `MetadataFilter` 实现 | 待真实过滤场景再实现 |

### 2.3 P2（结构升级）

| 编号 | 功能 | 用户价值 | 借鉴来源 | 验收 |
| --- | --- | --- | --- | --- |
| F-11 | **结构化解析（heading/page 的 DocumentSection）** | 标题感知分块、页级引用、层级检索前置 | [RAG.NET](http://RAG.NET) `DocumentSection` 模型 + Parsers | docx/md/pdf 输出章节结构 |
| F-12 | **标题树合并分块（Hierarchical）** | 按“标题子树”成块，语义完整 | `Rag.NET.Chunking/HierarchicalMergerChunkingStrategy.cs` | 章节不再被拦腰切断 |
| F-13 | **父子分块检索（Parent Document）** | 小块召回、父块喂上下文，答案更完整 | `Rag.NET` ParentChunkStore + `ParentDocumentRetrievalBehavior.cs` | 命中子块时返回父块文本 |
| F-14 | **MMR 多样性选择** | 降低同质结果，覆盖多角度 | `Rag.NET/PostRetrieval/MmrSelector.cs` | 开启后结果多样性提升 |
| F-15 | **本地 ONNX 重排** | 去外部 rerank 依赖、降本 | `Rag.NET.Reranking.Onnx/*`（含 `BertWordPieceTokenization.cs`） | 无外部端点也能重排 |

### 2.4 P3（按需 / 场景化）

| 编号 | 功能 | 借鉴来源 | 备注 |
| --- | --- | --- | --- |
| F-16 | 语义分块（Semantic，embedding 断点） | `Rag.NET.Chunking/SemanticChunkingStrategy.cs` | 依赖 embedding，成本高，按知识库开启 |
| F-17 | HyDE / MultiQuery / Adaptive 召回 | `Rag.NET/Retrieval/Behaviors/*` | 需 ChatClient 端口，见 §4.6 |
| F-18 | OCR（扫描件 PDF）/ Vision（图片） | `Rag.NET.Parsers.Pdf.AzureDocumentIntelligence`、`Parsers.Vision` | 业务高价值，单独立项 |
| F-19 | RAPTOR / GraphRAG | `Rag.NET.Raptor`、`Rag.NET.GraphRag` | 投入大，按明确场景评估 |
| F-20 | Qdrant 官方 gRPC SDK 替换手写 REST | `Rag.NET.VectorStores.Qdrant` | 健壮性提升，非紧急 |

* * *

## 3\. 总体架构设计

### 3.1 分层落位（模块内）

```
MudAdmin.Modules.AiKnowledge/
├── Domain/                      # 聚合：AiKnowledge / AiKnowledgeDocument / AiKnowledgeChunk(+位置/元数据) / AiKnowledgeParentChunk / VectorTarget / VectorOutbox / VectorDelete
├── Application/
│   ├── Chunking/                # 【新增】IChunkingStrategy + Recursive/TokenAware/Hierarchical + TokenWindowSplitter + RuneBoundary + ChunkingOptions + TextChunk + Resolver
│   ├── Retrieval/               # 【新增】RedundancyFilter / MmrSelector / LostInTheMiddleReorderer / ContextBudget（纯逻辑，移植 RAG.NET）
│   ├── Ports/                   # IAiKnowledgeRepository、IAiVectorStoreResolver、IKnowledgeRetriever、IAiKnowledgeAccessGuard…（+ 新端口）
│   ├── AiKnowledgeIndexer.cs    # 改造：策略选择 → 分块 → embedding → 存块（含位置/元数据/父子）
│   ├── AiKnowledgeRetriever.cs  # 改造：RRF 后接入 PostRetrieval 链路
│   ├── AiKnowledgeCommands.cs / Queries.cs / KeywordSearch.cs
├── Persistence/                 # 仓储（FreeSql）+ 向量库适配（BuiltIn/PgVector/Qdrant）+ 映射
│   ├── PgVectorVectorStore.cs   # 改造：HNSW + iterative_scan + typed 过滤
│   ├── QdrantVectorStore.cs / BuiltInVectorStore.cs
│   ├── AiKnowledgeEntityMappings.cs  # 改造：chunk 新列、parent 表
├── ReadModels/                  # 列表/详情/引用读模型
├── Jobs/                        # 索引/同步/删除 Job（保留）
├── Controllers/                 # 保留；新增“分块预览/检索调试”端点（可选）
└── AiKnowledgeModule.cs         # DI 注册新策略/端口


```

**关键落位原则**：

-   分块与检索后处理是**纯算法**，放 `Application`，只依赖领域类型与 `SharedKernel` 原语，可 100% 复用 [RAG.NET](http://RAG.NET) 代码逻辑（去掉 `Rag.NET.*` 命名空间与依赖接口）。
-   向量库适配器依赖第三方包（`Npgsql`、可选 `Pgvector`/`Qdrant.Client`），仍在本模块 `Persistence`（模块可以引 NuGet；`Npgsql` 已是现有依赖）。
-   ONNX 重排属外部模型运行时，放 `framework/MudAdmin.Ai`，模块通过 `Api.Contracts` 的 `IRerankClient` 端口使用（与现存 `OpenAiRerankClient` 同层）。

### 3.2 新增/调整的核心抽象

```csharp
// Application/Chunking/IChunkingStrategy.cs —— 移植自 RAG.NET，改为同步返回（抽取结果已在内存）
public interface IChunkingStrategy
{
    string Name { get; }
    IReadOnlyList<TextChunk> Chunk(DocumentSection section, ChunkingOptions options);
}

// 跨 section（Hierarchical/Semantic 需要）
public interface IDocumentChunkingStrategy
{
    IReadOnlyList<TextChunk> ChunkDocument(IReadOnlyList<DocumentSection> sections, ChunkingOptions options);
}

// Application/Chunking/TextChunk.cs —— 富模型（移植 RAG.NET TextChunk 的必要字段）
public sealed record TextChunk
{
    public required string Text { get; init; }
    public required int ChunkIndex { get; init; }
    public int StartPosition { get; init; }
    public int EndPosition { get; init; }
    public string? Heading { get; init; }
    public int? Page { get; init; }
    public int TokenCount { get; init; }
    public string? ParentKey { get; init; }              // 父子分块时指向父块
    public IReadOnlyDictionary<string, string> Metadata { get; init; } = new Dictionary<string, string>();
}


```

-   `DocumentSection`（`Api.Contracts/Documents`）：`{ string Text; string? Heading; int? HeadingLevel; int? Page; }`，随 §4.4 结构化解析一起引入。
-   保留现有 `IVectorStore`（`EnsureCollection/Upsert/Delete/DeleteByFilter/Search/IsHealthy`），**扩展**其 `AiVectorFilter` 增加 `Metadata` 字典实现 typed 过滤；不强行拆成多能力接口（当前 3 后端足够，避免过度设计；若后续接 Azure/Pinecone 再拆，见 §10）。

### 3.3 依赖与包（CPM，`backend/Directory.Packages.props`）

| 包 | 用途 | 引入阶段 | 备注 |
| --- | --- | --- | --- |
| `Microsoft.ML.Tokenizers` + `Microsoft.ML.Tokenizers.Data.Cl100kBase`（3.0.0） | 真实 token 化 / TokenAware | P0 | 移植 TokenWindowSplitter/TokenAware |
| `Npgsql`（已存在） | PgVector 适配 | P0 | 无需新增 |
| `Microsoft.ML.OnnxRuntime`（1.32.0） | 本地 ONNX 重排 | P2 | 放 `framework/MudAdmin.Ai` |
| `Qdrant.Client`（1.20.0） | Qdrant gRPC（可选） | P3 | 替换手写 REST |
| OCR/Vision SDK | 解析增强 | P3 | 单独立项 |

> 版本以 [RAG.NET](http://RAG.NET) `Directory.Packages.props` 记录为参考，最终以本仓库 CPM 收敛。

### 3.4 配置项（`Ai:Rag`，`SharedKernel/Options/AiOptions.cs`）

新增（全部需登记 `backend/config.manifest.json` 并写消费方）：

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `ChunkingStrategy` | `Recursive` | `Recursive` / `TokenAware` / `Hierarchical`（P2）/ `Semantic`（P3） |
| `ChunkTargetChars` | 500 | 保留（字符模式） |
| `ChunkOverlapChars` | 80 | 保留（字符模式） |
| `ChunkTargetTokens` | 400 | TokenAware 模式目标 token |
| `ChunkOverlapTokens` | 60 | TokenAware 模式重叠 token |
| `ChunkTokenizerModel` | `gpt-4` | tiktoken 模型名（cl100k\_base） |
| `ParentChildEnabled` | false | P2 父子分块 |
| `ParentChunkTargetChars` | 1500 | P2 父块大小 |
| `EnableRedundancyFilter` | true | P1 去重 |
| `RedundancyThreshold` | 0.95 | P1 去重阈值 |
| `EnableMmr` | false | P2 多样性 |
| `MmrLambda` | 0.5 | P2 |
| `EnableLostInMiddle` | false | P1 上下文重排 |
| `MaxContextTokens` | 0（不限） | P1 上下文预算（token） |
| `PgVectorEnableHnsw` | true | P0 HNSW 索引 |
| `PgVectorHnswDimensionLimit` | 2000 | P0 超限跳过 HNSW |

已有键（`HybridSearch*`、`RerankEnabled`、`RerankCandidateLimit`、`IndexBatchSize` 等）保留。

### 3.5 数据模型变更（未发布，直接改映射；`UseAutoSyncStructure(true)` 自动同步）

| 表 | 变更 | 说明 |
| --- | --- | --- |
| `ai_knowledge_chunk` | 新增 `start_position INT`、`end_position INT`、`heading VARCHAR`、`page INT`、`parent_content TEXT(可空)` | 支撑引用定位与父子检索（设计修订：父块正文随子块落库，见 §14.1；不建独立父块表） |
| `ai_knowledge_parent_chunk` | **不建表** | 原计划的父块表与代次/outbox/tombstone 深耦，改为 `chunk.parent_content` 冗余存储 |
| `ai_knowledge` | **不新增列** | 分块策略为全局部署配置（`Ai:Rag:ChunkingStrategy`），不做知识库级覆盖 |
| `ai_knowledge_vector_target` / `outbox` / `delete` | 不变 | 代次强一致机制保留 |

> 因未发布：删除旧 `ai_knowledge_chunk` 由 CodeFirst 直接同步；无迁移脚本。

* * *

## 4\. 详细设计

### 4.1 分块内核升级（P0：F-01/02/03/05）

**目标**：把 `AiKnowledgeTextChunker.Split` 从“单层字符窗口”升级为“可插拔策略 + 递归回退 + rune 安全 + 可选 token 感知”。

**实现**：

1.  新建 `Application/Chunking/`，移植 [RAG.NET](http://RAG.NET)：
    -   `RuneBoundary.cs`（原样移植，处理代理对边界）。
    -   `TokenWindowSplitter.cs`（原样移植；基于 token 字符偏移，partition/overlap 两模式，避免 byte-level BPE 解码污染）。
    -   `RecursiveChunkingStrategy.cs`（移植，分隔符集改为中英文：`["\n\n","\n","。","！","？","；",". "," "]`，`Pack` 贪心打包 + `HardSplitCore` 兜底，边界用 `RuneBoundary`）。
    -   `TokenAwareChunkingStrategy.cs`（移植，用 `TiktokenTokenizer.CreateForModel`；默认模型 `gpt-4`）。
    -   `ChunkingOptions.cs`（目标字符/重叠、目标 token/重叠、策略、tokenizer 模型）。
    -   `ChunkingStrategyResolver.cs`（按配置返回策略；处理知识库级覆盖）。
2.  `AiKnowledgeTextChunker` 改造成门面：`Split(...)` 委托 Resolver 的默认策略，`EstimateTokens` 改用真实 tokenizer（失败降级原启发式，记 Warning）。
3.  `AiKnowledgeIndexer`：
    -   从 `IOptions<AiRagOptions>` 读策略与尺寸；
    -   抽取结果（将来 §4.4 为 sections）→ 策略 `Chunk` → 得到 `TextChunk` 列表（含位置/heading/page）；
    -   embedding 分批（沿用现有 `IndexBatchSize`）；
    -   组装 `AiKnowledgeChunk`（新增位置/元数据字段）。

**取舍**：

-   P0 只启用 `Recursive` 与 `TokenAware` 两种策略；`Hierarchical/Semantic` 依赖结构化解析与额外 embedding，放 P2/P3。
-   暂不引入 [RAG.NET](http://RAG.NET) 的 `IAsyncEnumerable<TextChunk>`；抽取在内存完成，同步 `List` 更贴合本模块同步索引 Job 形态，降低改造面。
-   `EstimateTokens` 保留旧启发式作为 tokenizer 不可用时的兜底，避免因包缺失阻断索引。

**影响文件**：`Application/AiKnowledgeTextChunker.cs`（改造）、新增 `Application/Chunking/*`、`Application/AiKnowledgeIndexer.cs`、`SharedKernel/Options/AiOptions.cs`、`config.manifest.json`、`MudAdmin.Modules.AiKnowledge.csproj`（+ tokenizer 包）。

### 4.2 向量存储增强（P0：F-04；P1：F-10）

**PgVector HNSW（P0，最高优先）**：

1.  在 `PgVectorVectorStore.Sql.BuildEnsureCollection` 增加：
    
    ```sql
    -- 维度 ≤ 2000 时
    CREATE INDEX IF NOT EXISTS "mud_ai_vector_hnsw_{hash}_idx"
    ON {table} USING hnsw (vector vector_cosine_ops)
    
    
    ```
    
    列已存在（当前建表即有 `vector vector({{dimension}})`），无需改列；维度 > `PgVectorHnswDimensionLimit`（2000）跳过索引（照搬 [RAG.NET](http://RAG.NET) 的 `HnswDimensionLimit` 逻辑）。
    
2.  `SearchAsync` 前探测扩展版本（`SELECT extversion FROM pg_extension WHERE extname='vector'`），≥0.8 时 `SET hnsw.iterative_scan = relaxed_order`，解决“过滤后候选被截断返回 0”；结果按 score 降序二次排序（`RrfMerger` 依赖列表顺序）。逻辑照搬 `Rag.NET.VectorStores.PgVector/PgVectorStore.cs`。
    
3.  保持现有 UNNEST 批量 upsert、`AiVectorFilter` 归属过滤、代次围栏不变。
    

**typed 元数据过滤（P1，F-10）**：

-   `AiVectorFilter` 增加 `IReadOnlyDictionary<string, VectorMetadataValue> Metadata`。
-   PgVector：`metadata @> @filter::jsonb`（chunk 存 JSON）。
-   Qdrant：`meta_*` payload（数字 range / bool / date sentinel / string keyword），照搬 [RAG.NET](http://RAG.NET)。
-   BuiltIn：加载后内存比较（数字/布尔/日期/字符串按类型）。

**BuiltIn**：保留（小规模/单机默认），注明规模上限；可选用 `System.Numerics.Vector` 优化点积（非强制）。**Qdrant gRPC（P3）**：替换手写 REST 为 `Qdrant.Client`，逐接口对齐现有 6 方法。

**影响文件**：`Persistence/PgVectorVectorStore.cs`、`QdrantVectorStore.cs`、`BuiltInVectorStore.cs`、`Api.Contracts/Ai/*Vector*`（`AiVectorFilter` 扩展）、`SharedKernel/Options/AiOptions.cs`。

### 4.3 检索质量增强（P1：F-07/08/09；P2：F-14）

**接入点**：`AiKnowledgeRetriever.RetrieveAsync` 中 RRF `Fuse` 之后、组装 `<knowledge_context>` 之前，插入 PostRetrieval 链（顺序可按配置）：

```
候选(Match+Row) → [RedundancyFilter] → [MMR] → [ContextBudget] → [LostInTheMiddle] → 组装上下文/引用
```

> **顺序修订（评审）**：`ContextBudget` 必须在 `LostInTheMiddle` **之前**。RAG.NET 的 `ContextBudgetBehavior` 明确“先预算后重排”——预算从排名尾部整块丢弃；若先重排，LostInTheMiddle 会把弱块放到中间，预算将按位置丢弃中段块而非最低排名块。

-   移植 `Application/Retrieval/RedundancyFilter.cs`、`MmrSelector.cs`、`LostInTheMiddleReorderer.cs`、`ContextBudget.cs`（纯函数式，输入候选 + 各自向量 + 配置）。
-   **候选向量来源**：`ai_knowledge_chunk.vector` 本地已存，命中的 `chunkId` 可直接读向量做余弦相似度（无需再调 embedding）。`ListReadyCitationRowsAsync` 扩展返回向量或按 chunkId 批量取向量。
-   **ContextBudget**：按 `MaxContextTokens`（tokenizer 计）从最低排位整块丢弃并记日志，替换现有按字符 `MaxContextChars` 逐条截断（保留字符上限作为兜底）。
-   全部默认行为受 `Ai:Rag` 开关控制；关闭时与现状一致。失败降级为融合原顺序（记 Warning）。

**影响文件**：`Application/AiKnowledgeRetriever.cs`、新增 `Application/Retrieval/*`、`Application/Ports/IAiKnowledgeRepository.cs`（引用行带向量）、`Persistence/AiKnowledgeRepository.cs`、`SharedKernel/Options/AiOptions.cs`。

### 4.4 结构化解析与父子分块（P2：F-11/12/13）

**结构化解析**：

-   `Api.Contracts/Documents/IDocumentTextExtractor.cs`：新增 `DocumentSection`（`Text/Heading/HeadingLevel/Page`），`DocumentTextResult` 增加 `IReadOnlyList<DocumentSection> Sections`（未发布可直接改契约；对话附件路径向后兼容地仍可用 `Text`）。
-   `framework/MudAdmin.Documents/Extraction/DocumentTextExtractor.cs`：markdown 按 `#` 级标题、docx 按段落样式/标题、pdf 按页输出 section（PdfPig 逐页）。

**标题树合并（F-12）**：移植 `HierarchicalMergerChunkingStrategy`（标题栈），chunk 元数据带 `heading/heading_level`，成块为“标题 + 正文子树”。

**父子分块（F-13）**：

-   `ParentChildEnabled` 时，先将文档切成较大“父块”（`ParentChunkTargetChars`），父块存 `ai_knowledge_parent_chunk`；再在父块内切子块，子块 `parent_chunk_id` 指向父块，参与 embedding 与向量检索。
-   检索命中子块后，按 `parent_chunk_id` 取父块正文作为上下文（引用仍指向命中的子块区间），实现“小块召回、大块喂养”。
-   移植参考：[RAG.NET](http://RAG.NET) `ParentChunkStore` 思路 + `ParentDocumentRetrievalBehavior.cs`。

**影响文件**：`Api.Contracts/Documents/IDocumentTextExtractor.cs`、`framework/MudAdmin.Documents/Extraction/DocumentTextExtractor.cs`、`Domain/AiKnowledgeParentChunk.cs`（新）、`Domain/AiKnowledgeChunk.cs`、`Persistence/AiKnowledgeEntityMappings.cs`、`Application/Chunking/HierarchicalMergerChunkingStrategy.cs`（新）、`Application/AiKnowledgeIndexer.cs`、`Application/AiKnowledgeRetriever.cs`。

### 4.5 本地 ONNX 重排（P2：F-15）

-   在 `framework/MudAdmin.Ai/Reranking/` 新增 `OnnxReranker`（实现 `IRerankClient`）+ 链接移植 `BertWordPieceTokenization.cs`（来自 `Rag.NET.Reranking.Onnx`）+ `Microsoft.ML.OnnxRuntime` 依赖。
-   模型资产（`sys_ai_model`）新增“本地 ONNX 重排”形态：`type=Rerank` + 本地模型路径/维度配置；`RerankModelKey` 选中后由 `IRerankClient` 工厂按模型配置选择远程还是本地实现。
-   复用现有 `RerankCandidateLimit`、降级逻辑、配额体系。
-   若暂无本地模型需求，可仅保留远程 `IRerankClient`，P2 视运营而定。

### 4.6 高级召回（P3：F-16/17）

-   HyDE/MultiQuery/Adaptive 需要 ChatClient。本模块不得引用 `MudAdmin.Ai`，故在 `Api.Contracts/Ai/` 定义端口：
    -   `IQueryExpander.ExpandAsync(query)`、`IHypotheticalDocumentGenerator.GenerateAsync(query)`、`IQueryComplexityClassifier.ClassifyAsync(query)`。
    -   实现置于 `framework/MudAdmin.Ai`（复用模型资产/配额）。
-   `AiKnowledgeRetriever` 在向量召回前按开关调用，失败降级为原查询。
-   语义分块（F-16）依赖 embedding，可复用现有 `IEmbeddingClient`；按知识库开启。

### 4.7 解析器增强（P3：F-18）

-   **OCR**：`MudAdmin.Documents` 增加 PDF OCR 分支（Azure Document Intelligence 或本地 Tesseract），扫描件不再直接失败。
-   **Vision**：多模态模型描述图片，落为文本 section（依赖模型资产）。
-   单独立项，不在本次 P0-P2 范围。

* * *

## 5\. 数据模型与建表（未发布直接改）

见 §3.5。要点：

-   `AiKnowledgeChunk` 领域实体与映射同步新增列；`Create` 工厂增加位置/heading/page/metadata 参数与校验。
-   新表 `ai_knowledge_parent_chunk`（P2）。
-   因 `UseAutoSyncStructure(true)`，映射改完即自动同步；无需手写 DDL、无迁移脚本。
-   集合命名 `{prefix}_knowledge_{knowledgeId}` **保持不变**（避免无谓变动）；仅 PgVector 表内新增索引。

* * *

## 6\. 配置 / 种子 / 权限清单

-   **配置**：§3.4 全部新增键登记 `backend/config.manifest.json`（`role=base` 条目须有 consumer）；`ConfigConsistencyValidator` 增加组合校验（如 `ChunkingStrategy` 取值、`MaxContextTokens` 与模型上下文关系、`RedundancyThreshold∈[0,1]`）。
-   **种子**：如新增“分块预览/检索调试”端点需权限码，按 §AGENTS 规则新增菜单/权限种子（新模块菜单从 `1761400000000020000` 起；沿用现有知识库菜单权限段不新增也可，直接复用 `ai:knowledge:query`）。`ContractTests` 权限目录允许新增、禁止变更。
-   **权限**：默认不新增动作位；沿用 `AiKnowledgeResourceAccess`（Query/Read/Edit/Manage）。检索调试端点复用 `ai:knowledge:read`。

* * *

## 7\. 前端改动（admin：`views/system/ai-knowledge`）

| 页面/文件 | 改动 |
| --- | --- |
| `knowledge-form-modal.vue` | 新增“分块策略”选择（Recursive/TokenAware），P2 增 Hierarchical；父子检索开关 |
| `knowledge-detail-drawer.vue` | 文档详情展示块数、位置区间、heading/page；块预览（可选） |
| `knowledge-search.vue` | 检索调试：展示分数、去重/重排后顺序、命中位置（可选） |
| `data.tsx` / `api/ai/knowledge/model.d.ts` | 同步新字段（策略、状态、位置、元数据） |
| 系统设置/知识库设置 | 检索开关（去重/MMR/上下文预算/重排）默认值展示（只读或可配） |

> **实施状态（本轮）**：分块策略为**全局部署配置**（`Ai:Rag:ChunkingStrategy`），不新增知识库级覆盖列，故 `knowledge-form-modal.vue` 本轮不改；位置/元数据（`StartPosition/EndPosition/Heading/Page`）已在后端持久化并随内部引用行 `AiKnowledgeCitationRow` 返回；但**会话引用 DTO `AiChatCitation` 本轮不改**，以保持聊天契约与 OpenAPI 基线稳定。引用定位 UI 与「分块预览/检索调试」端点需新增只读端点 + 前端，留待后续里程碑。

* * *

## 8\. 测试与门禁计划

### 8.1 单元/模块测试（`backend/tests/MudAdmin.Modules.AiKnowledge.Tests`）

移植 [RAG.NET](http://RAG.NET) 对应测试并补中文场景：

| 目标 | 用例 |
| --- | --- |
| Recursive | `递归分块应在中英文分隔符回退`、`应在句边界优先断开`、`超长无分隔符应硬切且不超长` |
| RuneBoundary | `含emoji文档不应产生孤立代理对` |
| TokenWindow/Rune | `token窗口字符偏移应精确覆盖原文`、`partition模式应无缝分区` |
| TokenAware | `应按token上限切块`、`overlap应小于window` |
| PgVector | `建集合SQL应包含表结构两个索引与HNSW索引`、`维度超过HNSW上限应跳过索引`、`扩展版本应正确判定是否支持迭代扫描`（typed 过滤用例未实施） |
| Redundancy/MMR/Budget/LostInMiddle | `近重复块应被丢弃`、`MMR应提升多样性`、`超预算应从低排位整块丢弃`、`重排后高分段在两端` |
| ParentChild | `子块应携带父块正文且位置为全文坐标`、`命中子块应以父块正文喂上下文`、`同一父块多子块命中应只喂一次父块正文` |
| Indexer | 接入策略后块含位置；父子模式下 `TokenCount` 按父块正文统计（上下文预算口径） |
| Retriever | 端到端：去重/父子生效；全部后处理开关关闭时保留融合原顺序与全部候选（回归门禁） |

### 8.2 门禁

```powershell
dotnet test backend/tests/MudAdmin.Modules.AiKnowledge.Tests
dotnet test backend/tests/MudAdmin.ArchTests          # 分层/依赖
dotnet test backend/tests/MudAdmin.ContractTests      # OpenAPI baseline + 权限目录（允许新增）
dotnet test backend/tests/MudAdmin.UnitTests
dotnet test backend/tests/MudAdmin.IntegrationTests --filter "FullyQualifiedName~AiKnowledge|FullyQualifiedName~PgVector"
# 前端
pnpm --dir frontend typecheck; pnpm --dir frontend lint


```

-   契约变更（chunk DTO 加字段、如需新端点）需更新 `openapi.baseline.json`，**只加字段/端点，不改旧契约语义**。
-   PgVector 索引 SQL 走“纯 SQL 形状测试”（`PgVectorVectorStoreTests` 已有 `Sql` 内部类可测），无需真实库。

### 8.3 手工冒烟

1.  上传中文长 PDF/markdown，检查块边界落在句/段落（不再拦腰切）。
2.  含 emoji 文档索引后，块文本无 `�`。
3.  5 万块知识库检索，延迟对比改造前（HNSW 生效）。
4.  上传重复段落文档，检索结果近重复块被去重。
5.  大 TopK 时上下文不超 `MaxContextTokens`，从低排位整块丢弃。
6.  P2：docx 章节按标题成块；命中子块返回父块上下文。
7.  P2：本地 ONNX 重排开启后顺序按重排分数变化，关闭外部端点仍可用。

* * *

## 9\. 里程碑与验收

| 里程碑 | 内容 | 交付物 | 验收 |
| --- | --- | --- | --- |
| **M0（1 周）✅ 已实施** | 分块内核框架 + Recursive/RuneBoundary + 真实 token 统计 | `Application/Chunking/*`、Indexer 改造、配置 | 中文分块抽检、模块测试绿 |
| **M1（1 周）✅ 已实施** | PgVector HNSW + iterative\_scan | `PgVectorVectorStore` 改造 | 索引生效、过滤查询不空返、形状测试绿 |
| **M2（1.5 周）✅ 已实施（不含 F-10）** | 位置 + PostRetrieval（去重/预算/Lost-in-Middle） | chunk 加列、`Application/Retrieval/*`、Retriever 改造 | 去重/预算生效、引用可定位、开关关闭回归一致 |
| **M3（2 周）✅ 已实施** | 结构化解析 + Hierarchical + 父子检索 + MMR（F-15 跳过） | DocumentSection 契约、`chunk.parent_content`、策略 | docx/pdf 章节成块、命中返回父块、MMR 多样性 |
| **M4（按需）部分实施** | OCR（F-18）、Qdrant REST 修复（F-20）、语义分块（F-16）已实施；本地 ONNX 重排（F-15，缺模型资产）与 HyDE/MultiQuery/Adaptive（F-17）、RAPTOR/GraphRAG（F-19）延后 | `MudAdmin.Documents` OCR、`QdrantVectorStore`、`SemanticChunker` | 各场景按 §15 验证 |

每里程碑收尾必须五套门禁全绿（Arch/Contract/Unit/模块/Demo或相关），前端 typecheck+lint。

* * *

## 10\. 风险与取舍

| 主题 | 风险/权衡 | 决策 |
| --- | --- | --- |
| 直接移植 [RAG.NET](http://RAG.NET) | 其接口基于 `Rag.NET.Abstractions`，直接引包会污染模块依赖面 | **只抄代码**，改命名空间/接口为模块内类型；不引 `Rag.NET.*` 包 |
| Tokenizer 依赖 | `Microsoft.ML.Tokenizers` 增加包体积/启动开销 | 仅在分块与上下文预算使用；tokenizer 单例缓存；失败降级启发式 |
| PgVector 索引锁 | HNSW 建索引阻塞写、维度>2000 不可建 | 建索引放初始化（可接受，未发布）；超限跳过，保持精确扫描 |
| 父子分块 | 存储膨胀、复杂度上升 | P2 默认关闭，按知识库/全局开关启用 |
| MMR/去重额外计算 | 需候选向量，增加 DB 读取 | 复用本地已存向量；候选数可控（`RerankCandidateLimit`） |
| 语义分块/HyDE | 额外 embedding/LLM 成本 | P3，按知识库显式开启 |
| 能力接口拆分 | 过早抽象 | 暂不拆 `IVectorStore`，仅在 `AiVectorFilter` 扩展 typed 过滤；后续多后端再拆 |

* * *

## 11\. 明确不做 / 遗留

| 事项 | 原因 | 后续 |
| --- | --- | --- |
| 全盘引入 [RAG.NET](http://RAG.NET) 的 74 包/整条 pipeline | 本项目是“企业系统”，[RAG.NET](http://RAG.NET) 是“通用库”；引入会破坏分层与可运营性 | 只移植算法，不引库 |
| CRAG（web 搜索回退） | 依赖外部 web 搜索与合规策略 | 明确业务场景再评估（P3+） |
| RAPTOR / GraphRAG | 投入大、需专门评估 | 单独立项 |
| 数据连接器（Confluence/Notion…） | 属外部数据接入，非本模块核心 | 单独立项 |
| 旧 `AiKnowledgeTextChunker` 兼容 | 未发布，无需兼容 | 直接替换 |
| 历史数据迁移 | 未发布 | 不提供 |

* * *

## 12\. 变更清单（文件级）

> 本表为初始规划清单；实际落地以 §13~§15 为准。P2/P3 中的父子分块改为 `chunk.parent_content`（不建父块表），typed 过滤（F-10）、ONNX 重排（F-15）、HyDE/MultiQuery（F-17）未实施。

| 层 | 文件 | 变更 |
| --- | --- | --- |
| AiKnowledge Application | `Application/Chunking/*`（替代原 `AiKnowledgeTextChunker.cs`） | 门面 + 策略；真实 token 统计 |
| AiKnowledge Application | `Application/Chunking/IChunkingStrategy.cs`(新) | 策略接口 + `IDocumentChunkingStrategy` |
| AiKnowledge Application | `Application/Chunking/RecursiveChunkingStrategy.cs`(新) | 移植，中文多级分隔符 |
| AiKnowledge Application | `Application/Chunking/TokenAwareChunkingStrategy.cs`(新) | 移植，tiktoken |
| AiKnowledge Application | `Application/Chunking/TokenWindowSplitter.cs`(新) / `RuneBoundary.cs`(新) | 移植 |
| AiKnowledge Application | `Application/Chunking/HierarchicalMergerChunkingStrategy.cs`(新,P2) | 移植标题树 |
| AiKnowledge Application | `Application/Chunking/ChunkingOptions.cs`(新) / `TextChunk.cs`(新) / `ChunkingStrategyResolver.cs`(新) | 配置/模型/解析 |
| AiKnowledge Application | `Application/Retrieval/RedundancyFilter.cs` / `MmrSelector.cs` / `LostInTheMiddleReorderer.cs` / `ContextBudget.cs`(新) | 移植后处理 |
| AiKnowledge Application | `Application/AiKnowledgeIndexer.cs` | 策略选择、位置/元数据/父子写入 |
| AiKnowledge Application | `Application/AiKnowledgeRetriever.cs` | PostRetrieval 链接入、父块回填 |
| AiKnowledge Application | `Application/Ports/IAiKnowledgeRepository.cs` | 引用行带向量/父块；新端口 |
| AiKnowledge Domain | `Domain/AiKnowledgeChunk.cs` | 新增位置/heading/page/parent（metadata 未实施） |
| AiKnowledge Domain | `Domain/AiKnowledgeParentChunk.cs`(P2) | **不新增**：父块正文改为子块 `ParentContent` 冗余列 |
| AiKnowledge Persistence | `Persistence/AiKnowledgeEntityMappings.cs` | chunk 新列、parent 表映射 |
| AiKnowledge Persistence | `Persistence/AiKnowledgeRepository.cs` / `.VectorSync.cs` | 读写新字段、父块 |
| AiKnowledge Persistence | `Persistence/PgVectorVectorStore.cs` | HNSW + iterative\_scan + typed 过滤 |
| AiKnowledge Persistence | `Persistence/QdrantVectorStore.cs` / `BuiltInVectorStore.cs` | typed 过滤；Qdrant 可选 gRPC |
| AiKnowledge | `AiKnowledgeModule.cs` | 注册策略/端口 |
| Contracts | `Ai/*Vector*`（`AiVectorFilter`） | **未实施**：typed 元数据过滤（F-10，无消费方，延后） |
| Contracts | `Documents/IDocumentTextExtractor.cs` | 新增 `DocumentSection`/`Sections` |
| Contracts | `Ai/IQueryExpander.cs` 等(P3) | **未实施**：需 ChatClient，单独立项 |
| Documents | `framework/MudAdmin.Documents/Extraction/DocumentTextExtractor.cs` | 结构化 section 输出 |
| Ai | `framework/MudAdmin.Ai/Reranking/OnnxReranker.cs`(P2)、`BertWordPieceTokenization.cs` | **未实施**：缺 `.onnx` 模型资产，F-15 跳过 |
| SharedKernel | `Options/AiOptions.cs` | 新增 `Ai:Rag:*` 配置 |
| Infra | `backend/config.manifest.json` | 登记新配置键 |
| Infra | `Configuration/ConfigConsistencyValidator.cs` | 组合校验 |
| Admin | `views/system/ai-knowledge/*`、`api/ai/knowledge/*` | 策略选择、位置/元数据展示、检索调试 |
| Tests | `tests/MudAdmin.Modules.AiKnowledge.Tests/*` | 分块/向量/后处理/父子/端到端用例 |
| Docs | 本文件 + `ai-knowledge-completion-plan.md`（补“能力增强”引用） | 归档 |

* * *

## 附：与 [RAG.NET](http://RAG.NET) 的核心代码映射（移植清单）

| 本模块目标 | [RAG.NET](http://RAG.NET) 源文件（`D:\Repos\Rag.NET\src\`） |
| --- | --- |
| Recursive 分块 | `Rag.NET/Chunking/RecursiveChunkingStrategy.cs`、`Rag.NET/Chunking/RuneBoundary.cs` |
| Token 感知 | `Rag.NET.Chunking/TokenAwareChunkingStrategy.cs`、`Rag.NET.Chunking/TokenWindowSplitter.cs` |
| 语义/层级/模板（P2-P3） | `Rag.NET.Chunking/SemanticChunkingStrategy.cs`、`HierarchicalMergerChunkingStrategy.cs`、`Rag.NET.Chunking.Templates/*` |
| 向量库 HNSW/iterative\_scan | `Rag.NET.VectorStores.PgVector/PgVectorStore.cs` |
| Qdrant（可选） | `Rag.NET.VectorStores.Qdrant/QdrantVectorStore.cs` |
| 检索后处理 | `Rag.NET/PostRetrieval/RedundancyFilter.cs`、`MmrSelector.cs`、`LostInTheMiddleReorderer.cs`、`Rag.NET/Retrieval/Behaviors/ContextBudgetBehavior.cs` |
| RRF 融合 | `Rag.NET/Search/RrfMerger.cs`（本模块已有 `AiVectorRrf`，对齐权重可选） |
| 父子检索 | `Rag.NET.Storage.Sqlite/SqliteParentChunkStore.cs`、`Rag.NET/Retrieval/Behaviors/ParentDocumentRetrievalBehavior.cs` |
| ONNX 重排（P2） | `Rag.NET.Reranking.Onnx/*`、`Shared/BertWordPieceTokenization.cs` |
| 高级召回（P3） | `Rag.NET/Retrieval/Behaviors/HydeBehavior.cs`、`MultiQueryBehavior.cs`、`AdaptiveRetrievalBehavior.cs` |

> 移植纪律：去掉 `Rag.NET.*` 依赖与 `[Singleton]`/`Microsoft.Extensions.AI` 耦合，改为模块内纯类型；保留算法步骤与注释中的关键不变量（rune 边界、token 偏移、过滤后排序），并补中文用例。

* * *

## 13. 实施记录（本轮，P0 + P1）

### 13.1 已落地文件

| 层 | 文件 | 说明 |
| --- | --- | --- |
| 包 | `backend/Directory.Packages.props`、`MudAdmin.Modules.AiKnowledge.csproj` | 新增 `Microsoft.ML.Tokenizers` 3.0.0 + `...Data.Cl100kBase` 3.0.0（CMP） |
| Application/Chunking | `RuneBoundary.cs`、`TokenWindowSplitter.cs`、`RecursiveChunkingStrategy.cs`、`TokenAwareChunkingStrategy.cs`、`ChunkingOptions.cs`、`TextChunk.cs`、`IChunkingStrategy.cs`、`KnowledgeTokenizer.cs`、`KnowledgeChunker.cs` | 分块内核（F-01/02/03/05）；`KnowledgeChunker` 替代已删除的 `AiKnowledgeTextChunker`（旧启发式仅作 tokenizer 不可用兜底） |
| Application/Retrieval | `RedundancyFilter.cs`、`ContextBudget.cs`、`LostInTheMiddle.cs` | 检索后处理纯函数（F-07/08/09） |
| Application | `AiKnowledgeIndexer.cs` | 改用 `KnowledgeChunker` + 真实 token 统计 + 写位置 |
| Application | `AiKnowledgeRetriever.cs` | 接入后处理链（去重→预算→Lost-in-Middle，开关驱动、异常降级） |
| Application | `AiKnowledgeCommands.cs` | Complete/Prepare 透传位置字段 |
| Domain | `AiKnowledgeChunk.cs` | 新增 `StartPosition/EndPosition/Heading/Page` + 校验 |
| Persistence | `AiKnowledgeEntityMappings.cs` | chunk 表新增位置列（start/end/heading/page） |
| Persistence | `AiKnowledgeRepository.cs` | 引用行带 token/位置 + `ListChunkVectorsAsync` |
| Persistence | `PgVectorVectorStore.cs` | HNSW 索引（维度门控）+ `iterative_scan`（版本门控、SET/RESET 成对，防 GUC 泄漏） |
| Contracts | `AiKnowledgeContracts.cs` | `AiKnowledgeIndexChunk` 增位置/标题/页码/父块正文字段 |
| Application/Ports | `IAiKnowledgeRepository.cs` | `AiKnowledgeCitationRow` 增字段 + 新端口 |
| SharedKernel | `Options/AiOptions.cs` | `Ai:Rag:*` 新增 11 键 |
| Infra | `config.manifest.json`、`appsettings.Shared.json`、`ConfigConsistencyValidator.cs` | 键登记 + 共享配置 + 组合校验 |
| Module | `AiKnowledgeModule.cs` | 注册 `KnowledgeChunker` |
| Tests | `ChunkingStrategyTests.cs`、`RetrievalPostProcessTests.cs`、`PgVectorVectorStoreTests.cs`、`AiKnowledgeIndexerTests.cs`、`AiKnowledgeIndexJobTests.cs`、`AiKnowledgeRetrievalSqliteTests.cs` | 新增/更新；删除旧 `AiKnowledgeTextChunkerTests.cs` |

### 13.2 门禁结果（本轮，均 0 失败）

| 门禁 | 结果 |
| --- | --- |
| `dotnet build MudAdmin.slnx` | 0 error（既有 warning 维持） |
| `MudAdmin.Modules.AiKnowledge.Tests` | 133/133 ×（net10+net11）通过 |
| `MudAdmin.ArchTests` | 88/88 ×（net10+net11）通过（含分层/边界/配置清单/配置消费/种子门禁） |
| `MudAdmin.ContractTests` | 135/135 ×（net10+net11）通过（OpenAPI 基线 + 权限目录 + 黄金报文） |
| `MudAdmin.UnitTests` | 1400/1400 ×（net10+net11）通过 |

### 13.3 仍未做（按 §0.1.5 裁定延后）

- **F-10 typed 元数据过滤**：无消费方，延后并入 P3。
- **P2（F-11~F-15）/ P3（F-16~F-20）**：结构化解析、Hierarchical、父子检索、MMR、本地 ONNX 重排、语义分块、HyDE、OCR、Qdrant gRPC 均单独立项（依赖模型资产、解析器改造或外部服务）。
- **前端引用定位 UI / 分块预览、检索调试端点**：本轮不改 `AiChatCitation` 会话契约，留待后续新增只读端点。

* * *

## 14. 第二轮实施记录（P2 部分：F-11~F-14 已实施，F-15 跳过）

### 14.1 已落地

| 项 | 文件 | 说明 |
| --- | --- | --- |
| F-11 结构化解析 | `MudAdmin.Api.Contracts/Documents/IDocumentTextExtractor.cs`、`MudAdmin.Documents/Extraction/DocumentTextExtractor.cs` | 新增 `DocumentSection(Text,Heading,HeadingLevel,Page)` 与 `DocumentTextResult.Sections`；md 按 `#` 标题、docx 按标题样式、pdf 按页产出片段，其余整体；`Text` 语义不变、保持截断上限 |
| F-12 标题树分块 | `Application/Chunking/HierarchicalMergerChunkingStrategy.cs`、`KnowledgeChunker.cs` | 标题栈面包屑成块，块位置仍为全文坐标；`ChunkingStrategy` 新增 `Hierarchical` |
| F-13 父子分块 | `AiOptions.cs`、`KnowledgeChunker.cs`、`Domain/AiKnowledgeChunk.cs`、`AiKnowledgeContracts.cs`、`Commands`、`Repository`、`Retriever` | **设计修订**：不新增 `ai_knowledge_parent_chunk` 表，改为在 `ai_knowledge_chunk.parent_content` 冗余存父块正文（child 行自带父文本），避免与代次/outbox/tombstone 深耦，天然随代次强一致；命中子块时以父块正文喂上下文，引用仍指向子块；上下文预算按父块正文 token 计量，同一父块的多个子块只喂一次 |
| F-14 MMR | `Application/Retrieval/MmrSelector.cs`、`AiKnowledgeRetriever.cs` | 复用已存向量做 MMR；仅在单一 embedding 模型时启用，多模型混合跳过（向量空间不一致）；开关 `EnableMmr/MmrLambda` |
| F-06 引用定位（预览） | `Dtos/AiKnowledgeDtos.cs`、`AiKnowledgeRetriever.PreviewAsync`、前端 `knowledge-detail-drawer.vue`、`api/ai/knowledge/model.d.ts` | 召回测试项新增 `StartPosition/EndPosition/Heading/Page` 并由前端展示（章节/位置/页码）；复用已存在的 `/ai/knowledge/preview` 端点，不改 `AiChatCitation` 会话契约 |

配置新增：`EnableMmr/MmrLambda/ParentChildEnabled/ParentChunkTargetChars`（已登记 manifest + appsettings + 一致性校验）。

### 14.2 门禁结果（第二轮）

| 门禁 | 结果 |
| --- | --- |
| `MudAdmin.Modules.AiKnowledge.Tests` | 141/141 ×（net10+net11） |
| `MudAdmin.ContractTests` | 135/135 ×（预览新增字段属“仅新增”，基线无需改动） |
| `MudAdmin.ArchTests` | 88/88 ×（net10+net11） |
| `MudAdmin.UnitTests` | 1403/1403 ×（net10+net11） |
| `dotnet build MudAdmin.slnx` | 0 error |
| 前端 `pnpm --dir frontend/admin typecheck` | 退出码 0 |

### 14.3 F-15 本地 ONNX 重排：跳过说明

仓库内不存在可用的 `.onnx` 重排模型文件（仅 Rag.NET 侧存在源码与设计文档）。缺乏模型资产无法做真实推理验证，按约定 **跳过实现**，不引入无法验证的死代码；后续如提供模型文件，再按 §4.5 在 `framework/MudAdmin.Ai/Reranking/` 增加 `OnnxReranker`（依赖已缓存 `Microsoft.ML.OnnxRuntime 1.32.0`）并接入 `IRerankClient` 工厂。

### 14.4 第三轮补充：语义分块（F-16）已实施

| 项 | 文件 | 说明 |
| --- | --- | --- |
| F-16 语义分块 | `Application/Chunking/SemanticChunker.cs`、`KnowledgeChunker.cs`、`AiKnowledgeIndexer.cs`、`AiOptions.cs` | 句子切分 + 相邻句 embedding 相似度分位断点分组；拆分/分组为纯函数（分组接收已算好的句向量，便于离线单测）；索引器在 `ChunkingStrategy=Semantic` 时先对句子取向量再分组，随后对块再 embedding。成本较高，默认关闭（`SemanticBreakpointPercentile` 默认 0.25） |

新增配置 `SemanticBreakpointPercentile`（登记 manifest + appsettings + 一致性校验）。

第三轮门禁：`dotnet build` 0 error；`MudAdmin.Modules.AiKnowledge.Tests` **143/143** ×（net10+net11）；`MudAdmin.ArchTests` **88/88** ×（net10+net11）。

### 14.5 仍未做（P3 其余，均需外部依赖或大型独立项目）

- **F-17 HyDE / MultiQuery / Adaptive**：需聊天模型（ChatClient）在运行期做查询扩展；模块侧可加 `IQueryExpander` 端口并做离线编排测试，但适配器需真实模型验证，建议连同模型配置一并立项。
- **F-18 OCR / Vision**：需 Azure Document Intelligence / Tesseract / 多模态模型与密钥，单独立项。
- **F-19 RAPTOR / GraphRAG**：投入大，需明确业务场景后独立立项。
- **F-20 Qdrant 官方 gRPC SDK**：需运行中的 Qdrant 实例验证，属较大重写，非紧急。
- **F-10 typed 元数据过滤**：仍无消费方，待出现按标题/时间/标签过滤的真实需求再实现。
- **F-15 ONNX 重排**：待提供模型资产。

* * *

## 15. 第四轮实施记录：OCR（F-18）与 Qdrant（F-20）

### 15.1 OCR（F-18，SimdPaddleOCR）

| 项 | 文件 | 说明 |
| --- | --- | --- |
| OCR 引擎 | `MudAdmin.Documents/Extraction/PaddleOcrEngine.cs` | 懒加载 `ChineseV6SmallModels.Default` → `PaddleOcrModelSet.Load`（检测/识别/字典，分类可空）→ `PaddleOcrAll`；SkiaSharp 解码图片为 BGRA8888 后 `Run` 推理；推理加锁；加载/推理失败返回 null 降级 |
| 抽取接线 | `DocumentTextExtractor.cs` | 图片扩展（png/jpg/jpeg/bmp/webp/gif/tif/tiff）走 OCR；扫描件 PDF 无文本层时抽取每页内嵌图片（`PdfPig page.GetImages().TryGetPng`）逐张 OCR；失败仍返回“扫描件需 OCR/上传截图”提示 |
| 依赖 | `Directory.Packages.props` / `MudAdmin.Documents.csproj` | `Sdcb.SimdPaddleOCR 2.0.0` + `.ModelProvider 1.0.0` + `.Models.ChineseV6Small 1.0.0`、`SkiaSharp 3.119.4` + `SkiaSharp.NativeAssets.Win32 3.119.4`（均离线缓存） |

**实测**：受保护冒烟测试（`MUDADMIN_OCR_IMAGE`）对生成图片识别出 `HELLO OCR 2026`，证明模型加载与推理链路可用。

### 15.2 Qdrant（F-20，保留 REST 并修复 + 实连验证）

- **决策**：提供端点为 REST `:6333`，故不改造为 gRPC SDK（`:6334` 虽开放但需额外配置与重写、且无验证收益）；改为**修复现有 REST 适配器**并用真实实例验证。
- **修复的真实缺陷**：
  1. `match.any` 误用 `[{value:x}]`（Qdrant 要求纯值数组 `[10,11]`，否则 400）；
  2. 鉴权头误用 `Authorization: api-key x`（Qdrant 要求 `api-key: x` 请求头）。
- **文件**：`Persistence/QdrantVectorStore.cs`。
- **实连验证**：受保护集成测试（`MUDADMIN_QDRANT_ENDPOINT`/`MUDADMIN_QDRANT_APIKEY`）在 `http://192.168.90.79:6333`（api-key）完成建集合 → 写入 → 带文档/代次过滤检索 → 健康检查 → 按归属删除 → 清理，全通过。

### 15.3 门禁结果（第四轮）

| 门禁 | 结果 |
| --- | --- |
| `dotnet build MudAdmin.slnx` | 0 error |
| `MudAdmin.Modules.AiKnowledge.Tests` | 144/144 ×（net10+net11；Qdrant 实连测试默认跳过） |
| `MudAdmin.ArchTests` | 88/88 × |
| `MudAdmin.UnitTests` | 1404/1404 ×（OCR 冒烟默认跳过） |
| `MudAdmin.ContractTests` | 135/135 × |

> 说明：`AiVectorProviderTests` 中 Qdrant 的旧断言（错误的 `[{value}]` 过滤与 `Authorization` 头）已同步更新为修复后的正确语义。
