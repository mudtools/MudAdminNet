# RAG 能力完善方案（PRD-RAG-01）

| 项 | 内容 |
|---|---|
| 文档版本 | v1.1（评审修订版，作为实现基线） |
| 状态 | 评审已通过；按 M1 → M2 → M3 分阶段实施 |
| 适用代码 | `backend/modules/AIKnowledge/*`、`backend/framework/MudAdmin.Ai/*`、`backend/framework/MudAdmin.Documents/*`、`backend/framework/MudAdmin.Api.Contracts/*`、`frontend/admin/src/views/ai-knowledge`、`frontend/packages/{contracts,core}` |
| 前置依据 | 《AI知识库 vs RAGFlow 全链路对比分析》（2026-12 代码级审查）；《需求说明-06-AI知识库》v1.1；本次评审的代码级现状核对（见 §1.4 与附录 D） |
| 约束前提 | **项目未发布**：不做兼容层、不保留过渡方案，允许一次性重构；允许移植 RAGFlow（Apache-2.0）核心算法并转写为 C# |
| 文档定位 | 定义「做什么、怎么验收、按什么顺序做」；工程分层/门禁口径仍以 `AGENTS.md` 与《需求说明-06》为准 |

> 存放说明：本文件目标目录为 `docs/PRD/`，因该目录对当前账户拒绝写入（ACL 受限），暂存 `docs/` 根目录；待权限修复后移入。

---

## 0. 评审结论摘要（四视角）

| 视角 | 结论 |
|---|---|
| 产品经理 | 四条差距（G1~G4）**均属实**，必要性强；但 G2/G3 的部分表述与代码现状不符（候选上限是 const、索引为 300s 轮询）；补充邮件附件规则、评测集来源、Claim Filter 评测方法三项缺口 |
| 系统架构师 | 总体兼容，但有 **5 处必须先行澄清的架构边界**：① 版面端口已换代（`IPdfLayoutAnalyzer` 不存在）；② 事件驱动在分离部署下缺 `IIntegrationEventTransport`，只能退化兜底；③ `MaxRetrievalCandidates` 是 const，改可配需同步 06 文档与配置校验；④ 外部解析器端口的归属层未指定；⑤ 流式答案的句级归因落点会变更 SSE 协议 |
| 高级程序员 | 识别出 **4 处双事实源/冗余风险**：管线模板 vs 库级分块字段、三套融合算法、句级归因与 `AiCitationBinder` 的 marker 写入点、外部解析器与解析缓存键；均在本版给出收敛规则 |
| 质量保障 | 测试基建完备（模块测试 + ArchTests + SQLite 内存库），方案整体可落地；但 **评测集缺失**、阈值未量化、外部解析器缺 fake 通道、事件即时性不可断言，本版已补齐 |

以下各章的「评审修订」标记表示相对 v1.0 的改动点；未标记的条款维持 v1.0 语义。

---

## 1. 背景与目标

### 1.1 审查结论摘要

现有 AiKnowledge 模块在**治理与安全**（四动作位授权、SQL 可见性下推、引用回库校验、发布阻断、outbox 最终一致、digest 复用）上已达到甚至超过 RAGFlow 的公开形态；差距集中在四条：

| 编号 | 差距 | 影响 |
|---|---|---|
| G1 | 解析格式窄（无邮件/Epub；音视频本就不在白名单），外部 SOTA 解析器不可选 | 业务文档覆盖面受限 |
| G2 | 分块预设少（6 种）、无人工切块与自定义流水线；多模态块未建模 | 复杂版面对齐靠人工调参，图片不可作为检索对象 |
| G3 | 索引靠 Quartz 轮询（默认 300s）；embedding 无重试，单点失败即文档失败；检索候选硬上限 100（const） | 大库召回率受限、供应商故障放大、首字节延迟高 |
| G4 | 引用依赖模型标注；无 Agentic 多轮检索与逐句相关性过滤 | 引用覆盖率不足、复杂问题答不准 |

### 1.2 目标

| 目标 | 口径 |
|---|---|
| 效果 | 同一评测集下 TopK 命中率、引用准确率不低于 RAGFlow 同配置基线（基线值以首次 `AiEvalService` 评测链运行入库为准，见 FR-G.3） |
| 广度 | 支持邮件/Epub 等 RAGFlow 同类文档类型（**明确不支持音视频**，上传端直接拒绝），PDF 解析保持现有本地引擎并对齐其逐页自适应分流 |
| 韧性 | 任一模型/向量供应商故障不导致整库索引失败；候选池扩容后召回不稀释 |
| 可治理 | 新增能力全部纳入既有四动作位与配额体系，零新增表级权限模型 |
| 成本可控 | Agentic 等高消耗能力默认关闭，开关粒度到库/智能体；GraphRAG 不再暂缓，由 PRD-35 FR-D 正式立项并按收益闸门灰度（见附录 C） |

### 1.3 设计原则

1. **端口先行**：解析器、切块器、嵌入/重排、向量存储均为既有或新增端口（`IDocumentLayoutAnalyzer`/`IDocumentOcrEngine`/`IChunkingStrategy`/`IEmbeddingClient`/`IRerankClient`/`IVectorStore`/`IExternalDocumentParser`），新增能力只做端口实现与注册，不改调用方契约形态。
2. **模块自包含**：全部落在 `MudAdmin.Modules.AiKnowledge`，引用面仍只有 SharedKernel / Api.Contracts / Infrastructure.Abstractions（ArchTests 白名单）。跨进程/跨适配器能力经 Contracts 端口注入，实现放适配器（详见 §2.3）。
3. **配置集中**：所有新旋钮进 `AiRagOptions` 与 `config.manifest.json`，禁止散落裸读。
4. **一次到位**：digest 升版（v2），旧分段自然失效；提供「全量重建」命令与端点，不做双轨读取。
5. **算法可溯源**：移植算法在文件头标注「对应上游：RAGFlow <路径>」，并在附录登记（满足 Apache-2.0 再分发要求）。
6. **单事实源**（评审新增）：库级分块参数与管线模板不得形成两套生效配置。规则见 FR-B.2。
7. **默认兼容**（评审新增）：任何默认关闭的新能力，开启前后端到端行为与资源消耗不得变化；默认值改动只允许发生在显式列出的护栏常量（如 `MaxRetrievalCandidates`）。

### 1.4 现状锚点（评审核对结论，实施时以此为准）

| 主题 | 现状 | 证据 |
|---|---|---|
| 索引触发 | Quartz `aiKnowledgeIndex`（默认 300s）轮询 `GetPendingAiKnowledgeDocumentIdsQuery`，逐文档独立 scope 执行 `AiKnowledgeIndexer` | `Jobs/AiKnowledgeIndexJob.cs:20,34` |
| 模块集成事件 | **零发布**；唯一事件是消费文档中心的导入请求 | `Core/Events/DocumentImportToKnowledgeRequestedHandler.cs` |
| embedding 客户端 | `OpenAiEmbeddingClient` 一次 HTTP，无重试无退避 | `MudAdmin.Ai/Models/OpenAiEmbeddingClient.cs:49-70` |
| 模型降级 | 仅 Chat 有每模型 `FallbackChain`（≤3），无「故障转移组」实体 | `Domain/System/SysAiModel.cs:55,127`；`AiModelFallbackResolver.cs:18` |
| 候选上限 | `AiRagOptions.MaxRetrievalCandidates` 是 **const = 100**，被关键词/重排候选与启动校验共同引用 | `SharedKernel/Options/AiOptions.cs:330` |
| 向量召回 limit | 由 `RetrievalPlan` 的 topK/limit 传入 `SearchAsync`，无独立粗排池 | `Retrieval/Stages/AiKnowledgeRecallService.cs:41` |
| trace | `RetrievalTraceCollector` 已有骨架，默认 `NoOpRetrievalTraceSink`，仅预览可开 | `Retrieval/IRetrievalTraceSink.cs`；`AiKnowledgeRetriever.cs:14` |
| 版面端口 | 已换代为 `IDocumentLayoutAnalyzer`（光栅进、结构出，失败返回 null） | `Api.Contracts/Documents/IDocumentLayoutAnalyzer.cs:113` |
| 格式抽取器 | 6 类共 20 扩展名；内部端口 `IDocumentFormatExtractor` | `Documents/Extraction/Formats/`；`DocumentFormatExtractorRegistry.cs:39` |
| 解析缓存 | 进程内装饰器，成功 30min/失败 1min，键含 SHA256+limits+流水线版本 | `CachedDocumentTextExtractor.cs:78-95` |
| 向量同步重试 | `VectorSyncRetryPolicy` **硬编码**，未消费 `Ai:Rag:VectorSyncMaxRetries/BaseMs` | `VectorSync/VectorSyncRetryPolicy.cs:21,24` |
| 向量存储实现在知识模块 | BuiltIn/PgVector/Qdrant 均在 `modules/AIKnowledge/Core/Persistence/VectorStores` | `AiKnowledgeModule.cs:51-56` |
| 前端类型分层 | 预览/trace/limits/ops 类型只在 `admin/src/api/ai/knowledge/model.d.ts`，未上提共享包 | `packages/contracts/src/ai/index.ts`（仅 catalog/chunk/chat/citation/quota） |

---

## 2. 总体方案

### 2.1 目标链路

```mermaid
flowchart LR
    A[上传/导入] --> B[摄取队列\n进程内事件+租约\nQuartz 兜底]
    B --> C[解析\n本地引擎+可选外部SOTA]
    C --> D[切块\n策略+预设/管线+DSL]
    D --> E[索引增强\n关键词/问题/摘要/元数据/区域语义/媒体]
    E --> F[向量化\n模型组failover+预算+超窗收缩]
    F --> G[向量同步\noutbox+墓碑]
    G --> H[分层召回\n粗排池→两段融合→MMR→rerank]
    H --> I[问答\n句级归因+claim过滤+可选Agentic]
    I --> J[引用/原文/下载]
```

### 2.2 模块映射（新增/重构落点）

| 链路环节 | 现有落点 | 本方案动作 |
|---|---|---|
| 摄取 | `Jobs/AiKnowledgeIndexJob.cs`、`Commands/AiKnowledgeDocumentCommands.cs` | 重构为事件驱动索引调度 + 运行标识；Job 降为兜底 |
| 解析 | `MudAdmin.Documents` 适配器 + `IndexDocumentPreparer` | 增格式、外部解析器端口、多模态抽取 |
| 切块 | `Application/Chunking/*` | 策略参数模型对齐 RAGFlow GeneralChunker；增 Manual 与 DSL 模板 |
| 增强 | `Stages/IndexEnrichmentPipeline.cs` | 扩字段、预算隔离、块级降级 |
| 向量化 | `Stages/IndexEmbeddingService.cs` | failover 组、超窗处理、批量与限流 |
| 向量同步 | `VectorSync/*`、`Persistence/VectorStores/*` | 保持；重试策略改为消费配置 |
| 召回 | `Retrieval/Stages/*`、`AiKnowledgeRecallOrchestrator` | 分层候选池、KNN 两段融合、trace 扩展 |
| 引用 | `AiCitationBinder`、`RetrievalCitationAssembler` | 句级自动归因（补充校验） |
| 问答 | `MudAdmin.Ai` 的 `AiKnowledgeAugmenter` | 可选 Agentic 循环 + claim filter + compiled knowledge |
| 配置 | `AiOptions.cs`（SharedKernel） | `AiRagOptions` 扩节 + manifest 同步 |

### 2.3 端口归属（评审新增）

| 端口 | 归属 | 实现 | 说明 |
|---|---|---|---|
| `IExternalDocumentParser` | `Api.Contracts/Documents` | `MudAdmin.Documents/Parsing/External/` | URL/令牌部署注入，过 `OutboundPolicyGuard`；模块只依赖契约 |
| `IChunkPipelineInterpreter`（DSL 解释器） | 模块内 `Application/Chunking/` | 模块内纯函数解释器 | 无任意代码执行，静态校验 + 白名单算子 |
| `IMediaRefExtractor` | `Api.Contracts/Documents` | `MudAdmin.Documents` + 视觉描述复用 `IDocumentRegionDescriber` | 产出 UTF-16 偏移锚点 + OSS 缩略图键 |
| `IAiTermSimilarity` | 模块内静态件 | 模块内 | 纯算法，无外部依赖 |
| `AiKnowledgeChunkPipeline` 仓储 | 模块内 `Application/Ports` + `Persistence/Stores` | 模块内 | 库级管线绑定 |

---

## 3. 功能需求

### FR-A 解析与格式扩展

| 编号 | 需求 | 规则 |
|---|---|---|
| FR-A.1 | 格式扩展 | 新增 email（eml/msg）、epub 两类解析器，实现既有 `IDocumentFormatExtractor` 端口；白名单与大小上限走 `limits` 端点下发，前端不硬编码。**明确不支持音视频**（mp3/wav/m4a/mp4/avi/mov 等）：命中即拒绝并提示「不支持音/视频格式」，不进入解析队列。评审补充：白名单不含音视频是既有事实，**新增的是可识别的特判文案**——后端在 `SupportedExtensions` 校验前对音视频扩展名做显式识别并返回专用错误码/文案，避免落入「格式不支持」的笼统提示 |
| FR-A.2 | 邮件与 Epub 处理 | email 解析发件人/主题/时间/正文与会话串，按「主题聚合的会话段」切 section，附件登记对象引用并复用既有抽取器；epub 按 TOC/标题层级（h1~h3）切 section，保留阅读顺序与标题栈，图片走 FR-A.4 多模态块。**评审补充（附件规则）**：① 单封邮件附件数 ≤ 50、单附件 ≤ 20MB，超限跳过并写注记；② 附件统一落 OSS，键前缀 `ai-knowledge-attachment/{knowledgeId}/{documentId}/`，随文档删除级联清理；③ 附件是否参与索引由文档行 `parse_profile` 同级的开关控制（默认参与，失败只跳过该附件）；④ 附件内容指纹（SHA256）进文档 `media_meta_json`，供去重与 digest v2 归因 |
| FR-A.3 | 外部解析器可选档 | 定义 `IExternalDocumentParser` 端口（URL + 令牌由部署注入，键为 `Ai:Rag:ExternalParser:*`），内置 MinerU / Docling 两个 HTTP 适配；文档行新增 `parse_profile`（`local` / `mineru` / `docling`），进入索引 digest；外部档失败自动回落本地引擎并写注记。**评审补充**：① `parse_profile` 记录**实际生效档位**（回落成功后为 `local`），避免回落前后分段复用混乱；② 外部解析器仅在 Web 宿主与 AiWorker 可用（二者都装配 Documents），其他宿主调用按「未装配」降级；③ 每次外部调用计入 `sys_ai_usage`（scene=`Index`） |
| FR-A.4 | 多模态块 | 图片从「区域标记」升级为可检索对象：chunk 携带 `MediaRefs`（图片 UTF-16 偏移锚点 + OSS 缩略图键），图片经视觉模型生成描述文本参与关键词通道；描述不作为可引用正文（沿用区域语义占位块规则）。评审补充：MediaRefs 为 chunk 级 JSON（`media_refs_json`），缩略图生成失败只留原图引用并注记，不阻断索引 |
| FR-A.5 | PDF 逐页自适应 | 现有四级阶梯保留；将「整页 OCR」细化为 RAGFlow 式逐页分流：页面文本质量达标→合并字符层；空/乱码/扫描噪声→整页 OCR；混合页按区块拼接，避免整篇二选一。评审补充：分流判定复用既有 `PdfOcrLadder.IsGarbledPage` 与版面区域结果，**不引入第二套乱码判定**；混合页拼接顺序与版面阅读顺序一致 |
| FR-A.6 | 单文件上限 | 上限提到 128MB（`Ai:Rag:MaxDocumentBytes` 默认值调整），格式白名单同步扩充；超限文案含上限值与允许格式。评审补充：同步更新 `appsettings.Shared.json` 与 `config.manifest.json`（值变化需登记），并复核 OSS 直传超时/分片配置 |

**验收**：同一组邮件/Epub 样本可完成索引并被召回；音视频文件上传被拒且提示明确；外部解析器不可达时本地兜底成功且注记可读、`parse_profile=local`；图片可在召回结果中作为独立候选出现（引用不含 AI 描述）。

### FR-B 分块内核增强

| 编号 | 需求 | 规则 |
|---|---|---|
| FR-B.1 | 参数模型对齐 | 分块参数扩展为 RAGFlow GeneralChunker 语义：`Delimiters`（分隔符列表，支持多字符与 rune 序列）、`OverlappedPercent`（0–50%，同时作用于字符/token 域）、`ChildrenDelimiters`（子块分隔符）、`TableContextSize`/`ImageContextSize`（表格/图片上下文携带长度）；现有「目标−重叠」合并阈值语义保留。评审补充：现有库级 `ChunkOverlapPercent` 字段保留并作为全局默认的库级映射；新增 `Delimiters`/`ChildrenDelimiters` 默认取现有递归策略分隔符表，保证行为不回退 |
| FR-B.2 | 模板扩充与事实源裁决 | 预设从 6 种扩到 12 种：新增 `outline`（按大纲层级）、`summary`（每块附摘要）、`enriched`（关键词+问题+摘要全量）、`picture`（以图为主的页面整页成块）、`email`（按邮件会话串）、`manual`（人工边界）；模板 = 策略组合 + 参数快照，存库于新增 `ai_knowledge_chunk_pipeline` 表。**评审裁决（单事实源）**：① 库绑定管线后，**管线快照是唯一生效配置**，原库级字段（`ChunkTargetChars/Overlap/Preset/AutoQuestions/ParentChild/TableRowsPerChunk`）不再参与 digest 与切块；② 未绑定管线的库沿用现有库级字段（行为不变）；③ 绑定时把当前库级值固化为初始快照，用户可见「已固化 N 项参数」；④ 管线版本递增必须触发全库重建（计入 digest）；⑤ 管理端 UI 需明确标注当前生效来源（管线/库级/全局） |
| FR-B.3 | 人工切块 | `manual` 预设下，用户可对单篇文档提交人工边界（字符区间列表），服务端校验坐标契约（前缀+原文子串）后直接物化为块，跳过自动策略；人工块与自动块共用 `chunk_no` 唯一索引。评审补充：人工边界接口与 DSL 边界接口合并为同一坐标契约校验器，禁止两套校验 |
| FR-B.4 | DSL 切块流水线 | 新增 JSON DSL（算子：`split(sentence/char/paragraph/length)`、`merge(by_heading/by_size)`、`filter(min_len)`、`parent_child(delims)`、`qa_parse`），经 `AiKnowledgeChunkPipelineValidator` 静态校验；模板与版本落库，库级绑定一个管线版本；非法 DSL 拒绝保存。评审补充：解释器必须是**纯白名单算子**（闭集、无循环、无外部 I/O、步数上限），校验器对未识别字段一律拒绝（禁止宽松反序列化） |
| FR-B.5 | 父子块 | 保留隐藏父行机制；父块键改为内容哈希 + 文档 + 父序号（与现有 `parent_key` 一致），`RetrievalByChildren` 提升逻辑不变；DSL 的 `parent_child` 算子复用该实现 |
| FR-B.6 | 重叠护栏 | 重叠上限两条同时生效：绝对值 ≤ 目标一半、百分比 ≤ 50%；超范围启动期拒绝（沿用现有护栏风格） |

**验收**：同一 PDF 分别用 paper/table/outline/manual 出块符合各自语义；DSL 恶意输入（循环引用、空算子、未知字段）被拒；`manual` 边界破坏坐标契约时索引失败并给出原因；绑定管线后修改全局默认不再改变已绑定库的切块。

### FR-C 索引流水线重构（一步到位）

| 编号 | 需求 | 规则 |
|---|---|---|
| FR-C.1 | 事件驱动调度 | 上传/导入/重跑命令落库后发集成事件（复用 mediator + outbox），由新增 `AiKnowledgeIndexDispatcher`（Worker 侧托管服务）即时消费；Quartz Job 保留为兜底扫描（周期拉长，仅拾取超时未派发任务）。**不引入新 MQ**。评审补充（部署形态约束）：① 单宿主形态（Api 与执行端同进程）下 mediator 进程内事件即可即时；② 分离形态（Cluster/ApiOnly）需要 `IIntegrationEventTransport` 跨进程投递，而当前默认注册为空实现且仅 Platform/Messaging 允许实现——**未装配消息传输时，事件驱动退化为 Job 兜底**，首字节延迟回到轮询间隔；③ 因此本期把 Job 兜底周期设为 60s（而非取消），并在运维手册注明「分离部署需装配 messaging 才有即时性」；④ 事件必须幂等（同一文档重复派发只产生一次有效 Run）；⑤ 进程内派发通道必须有界：管理端形态不注册派发服务、通道无消费者，写满时丢弃最旧请求而非无限堆积内存，最终一致性由 60s 兜底扫描保证 |
| FR-C.2 | 运行标识 | 每次索引尝试分配不可变 `RunId`（`AiKnowledgeDocument.LastRunId`）；进度、日志、取消信号均按 RunId 关联；被取代的旧 Run 写入失效（保留现有租约 CAS，仅做 fencing 增强） |
| FR-C.3 | embedding 韧性 | ① 模型目录支持「故障转移组」（同组内逐成员翻转重试，任一组员成功即继续）；② 输入超模型窗口时**递减预算重试**（对超长输入按减半/截断方式重发），禁止整批失败；③ 单块嵌入失败只让该块字段留空 + 注记，文档不整体失败（对齐现有增强预算降级风格）。评审补充：① 故障转移组**只作用于 Embedding 模型**，复用 `SysAiModel` 增加分组字段而非新建实体（Chat 的 `FallbackChain` 语义不动）；② 组内成员必须维度相同，否则拒绝启动（ConfigConsistencyValidator 新增规则）；③ 429/限流按 provider 维度冷却，退避 5s→120s 带抖动；④ 实施口径：超窗判据集中在 `EmbeddingFailureClassifier`（上游端口未定义专用异常类型）；批次被拒后逐块降级为单条嵌入，命中超窗的文本按「保留头部、逐级减半」重发，收缩到下限仍失败才置空该块并注记；非超窗异常（维度不符等配置类错误）保持抛出，避免把配置错误静默成空向量 |
| FR-C.4 | 块级预算 | 索引预算拆为四道：单文档块数、并发、总时长、单块超时；任一耗尽只停止后续派发，已完成结果保留（与《需求说明-06》FR-11.2 一致，扩展到嵌入阶段）。评审补充：新增 `Ai:Rag:EmbedBudgetBlocksPerDocument`/`EmbedBudgetTotalSeconds`，默认沿用 `MaxEnhanceBlocksPerDocument`/400 与 600s；超窗重试计入同一预算；⑤ 实施口径：预算是单次嵌入调用上的显式上限（`EmbeddingBudget`），只覆盖分段向量阶段（句子向量与文件名向量不计入，避免长文先被句子向量耗尽预算）；0 表示不限制该维度，负数启动期拒绝；块数按逻辑块计，截断重发不重复计数 |
| FR-C.5 | digest v2 | digest 输入扩展：解析档（local/mineru/docling）、DSL 管线版本与哈希、新分块参数、媒体引用开关、`parse_profile`；查询期参数不入 digest。升版后全量重建通过新增命令 `RebuildAllAiKnowledgeIndexesCommand` 与管理端按钮触发（权限复用 `document:reprocess`）。评审补充：digest 输入清单必须是**显式枚举**（在 `IndexDigest` 中以常量版本号 + 固定字段序列实现），禁止「把 Options 整个序列化」这类隐式扩张，防止无关配置变更误伤复用 |
| FR-C.6 | 多文档事务边界 | 批量索引维持「单文档一个作用域」；失败逐条留痕；批量入口复用现有部分成功语义 |

**验收**：上传到可召回延迟显著低于轮询间隔（单宿主 ≤ 5s；分离形态以 Job 兜底周期为准并注明）；kill 掉一个 embedding 组成员后索引不失败；单块超长不再拖垮整篇；digest v2 未命中的旧分段全部重建；重复派发同一文档不产生双份分段。

### FR-D 检索召回增强

| 编号 | 需求 | 规则 |
|---|---|---|
| FR-D.1 | 分层候选池 | 检索分两级：粗排池（向量 KNN top 512~1024，可配 `Ai:Rag:CoarseTopK`）→ 精排候选（≤ `MaxRetrievalCandidates`，默认 100 提到 200）；TopK 仍为用户可见返回数（1–100）。评审修订：`MaxRetrievalCandidates` 由 **const 改为实例属性（默认 200）**，同步修改 `AiKnowledgeRetrievalConfigRules` 校验与《需求说明-06》FR-3.9 表述；`CoarseTopK` 取值 64..2000 且启动期强制 ≥ TopK 上限；内置向量存储需保证粗排池扩大后 P95 不超基线（性能用例守护） |
| FR-D.2 | 两段式融合（KNN 复用） | 移植 RAGFlow `RerankWithKNN` 思路：第一段文本召回（BM25/关键词 + 粗排向量融合分），第二段按第一段 ID 集合取精确余弦，融合公式 `sim = tkWeight·tsim + vtWeight·vsim + rankFeatures`；`tkWeight/vtWeight` 由库级 `vector_similarity_weight` 推导（保持与现有 WeightedSum 的兼容换算：`vtWeight = vw`、`tkWeight = 1−vw`），`rankFeatures` 一期只接分页质量分（复用现有 `RankFeature.FirstPage`，默认 0，可后续扩展）。评审补充：`FusionMode` 枚举新增 `Knn`，**默认仍为 `WeightedSum`**；仅库级显式选择 `Knn` 时启用两段融合，避免三种算法并行维护默认路径 |
| FR-D.3 | 词项相似度 | 移植 `TokenSimilarity`：查询词项对块内容的重合度，字段权重 content×1、title×2、important_kwd×5、question_tks×6（映射到本项目的 `keywords/questions` 与标题/坐标字段）；用于融合中的 `tsim`，不再另造关键词归一化口径。评审补充：`tsim` 只允许来自该静态件；现有关键词通道 `Rank` 的分数保持独立，不得混用 |
| FR-D.4 | 保留既有长板 | MMR、LostInTheMiddle、RedundancyFilter、三级空结果降级、查询改写/多查询扩展、trace 全部保留；融合模式仍支持 `WeightedSum`/`Rrf`/`Knn` 显式切换，默认 `WeightedSum` |
| FR-D.5 | trace 扩展 | trace 增字段：粗排池大小、二段 ID 数、词项权重明细（可 `includeTrace=true` 返回）；召回测试页对应展示 |
| FR-D.6 | Agentic 检索（默认关） | 库级/智能体级开关 `Ai:Rag:AgenticRetrievalEnabled`（默认 false）。开启后允许最多 N 轮「检索→阅读命中块→追问子查询」循环（N 默认 3，库级可配），每轮候选与耗时计入预算；循环产物进入 `sys_ai_usage` 与 trace。评审补充：Agentic 编排放 `MudAdmin.Ai` 的对话链路（它持有 prompt/模型/用量），知识模块只提供「带预算的多轮检索会话」端口；每轮检索必须复用同一可见性目标集合，禁止跨轮扩大权限面 |
| FR-D.7 | Graph 召回 | **本期不实施**，设计保留于附录 C，后续评估后再立项 |

**验收**：粗排池扩大后大库 TopK 命中率不下降（评测集回归）；`WeightedSum`/`Rrf`/`Knn` 两种（三种）模式结果可复算；Agentic 开启后 token/耗时增长在预算内且 trace 可见每一轮。

### FR-E 引用与问答

| 编号 | 需求 | 规则 |
|---|---|---|
| FR-E.1 | 句级自动归因（新增，补充而非替换） | 答案流式/完成后处理：分句（保护代码块）→ 句向量 → 与候选 chunk 向量余弦比对；阈值递减 0.63→0.3（×0.8/轮），每句至多 4 条；插入 `[ID:n]`。**所有自动归因仍须经既有 `AiCitationBinder` 回库校验**：越界/不可见/已被删除即剔除，校验不通过则该句不挂引用。评审补充（写入点收敛）：句级归因只产出**候选 marker**，统一交由 `AiCitationBinder` 做校验与最终重写，禁止第二个正则改写点；候选 marker 与模型显式 marker 使用同一语法 `[ID:n]`，冲突时以显式为准（FR-E.2） |
| FR-E.2 | 双通道合并 | 模型显式引用（`[ID:n]`）优先；自动归因填补模型漏标。两者冲突时以显式引用为准并记 Warning（trace 可见） |
| FR-E.3 | Claim Filter（默认关） | 开关 `Ai:Rag:ClaimFilterEnabled`；开启后对答案逐句与证据块做相关性判定（prob 阈值 `Ai:Rag:ClaimThreshold` 默认 0.5，相对阈值回落），低相关句重写为「根据资料无法确认」或删除；仅在 Agentic 模式或库级开关开启时生效。评审补充：判定模型调用的 scene 固定为 `ClaimReview`，计入用量与配额；删除比例超过 30% 时整答案回退为「根据资料无法确认」并记 Warning，避免语义残缺 |
| FR-E.4 | Compiled Knowledge | Agentic 模式下把多轮检索结果编译为结构化证据表（问题-证据-结论）注入 prompt，随答案输出供引用面板展开；一期可用纯 prompt 组装，不落新表 |
| FR-E.5 | 防幻觉底线不变 | 严格/非严格无命中策略、停用降级不抛异常、引用历史复核等既有规则全部保留 |

**评审补充（流式协议，架构师要求）**：句级归因在流式场景下**不得边流边插 marker**。约定：流式回答正常推送原文 → 流结束后由后端对完整文本归因 → 通过 SSE 补发 `event: citations` 帧（携带 `citations` 数组，字段与现有 `AiChatStreamChunk.citations` 一致）；管理端/业务端在流结束后用该帧刷新引用面板。若宿主不支持补帧，则退化为「消息落库时附引用，前端刷新消息体」。该协议变更需前后端同步联调并补契约测试。

**验收**：自动归因把样例集引用覆盖率提升且误挂率低于基线阈值（阈值以首次 `AiEvalService` 评测链入库基线为准）；越权/已删 chunk 永不出现在引用；Claim Filter 开启后明显减少无证据断言，且不得把正常句子误删到语义残缺（抽样人工评估 + 删除比例护栏）。

### FR-F GraphRAG 轻量版（已并入 PRD-35 FR-D，正式立项）

> 边界修订：原「本期暂缓」令解除，GraphRAG 由 PRD-35 FR-D 承接并落地。以下为设计稿（作为 PRD-35 的输入保留），实施口径、表结构、配置键与验收一律以 PRD-35 FR-D 为准；本文不再单列排期。

| 编号 | 需求 | 规则 |
|---|---|---|
| FR-F.1 | 实体抽取 | （设计稿，落地见 PRD-35 FR-D.2/D.3）索引期按库开关（库级 GraphEnabled）；对每篇正文调 LLM 抽「实体-关系-实体」三元组（schema 受控，枚举外丢弃），物理落 `ai_knowledge_entity`/`ai_knowledge_relation`（含审计列，知识库/文档维度替换单元） |
| FR-F.2 | 图谱召回 | （设计稿，落地见 PRD-35 FR-D.4）检索前对用户问题抽种子实体，沿边做 2 跳扩展（上限 200 边），扩展出的块并入粗排池并在 trace 标注图谱来源；图谱不可用自动跳过 |
| FR-F.3 | 权限 | （设计稿，落地见 PRD-35 FR-D.5）图谱产物继承源文档可见性（召回时按同一 `VisibilityPushdown` 谓词过滤），历史引用复核不变 |

**收益闸门**：以 `AiEvalService` 评测链统计多跳问题占比、Agentic 检索增益与构建成本；未达标保持默认关闭（见 PRD-35 FR-D.7）。

### FR-G 配置与可观测

| 编号 | 需求 | 规则 |
|---|---|---|
| FR-G.1 | 配置 | 新增键全部落 `Ai:Rag:*`（CoarseTopK、AgenticRetrievalEnabled/MaxRounds、ClaimFilterEnabled/ClaimThreshold、ParseProfile、MaxDocumentBytes 默认值、ExternalParser:*、EmbedBudget*、CoarseTopK 等；FailoverGroup 由模型目录而非配置）并同步 `config.manifest.json`；启动期校验取值域（如 CoarseTopK ≥ TopK）。GraphRAG 相关键不再暂缓：按库开关由 PRD-35 FR-D 定义并落 `config.manifest.json`（见附录 C） |
| FR-G.2 | 诊断端点 | `GET ai/knowledge/ops/status` 增字段：解析档可用性、Agentic/Claim 开关态、粗排池配置、上次全量重建时间；管理端置顶告警沿用 |
| FR-G.3 | 评测载体 | 复用 `AiOrchestration` 的 `AiEvalService` 评测链：读入样本集（jsonl：问题+期望证据块），输出命中率/引用准确率/延迟分位报告与回放 diff，供版本间回归；不新建独立控制台工具，不作为交付门禁（人工使用）。**评审补充（评测集来源，QA 要求）**：样本集随仓库版本化，位于 `backend/modules/AiOrchestration/samples/*.jsonl`，字段 `{id, question, expectedChunkIds[], expectedDocIds[], tags[]}`；首版规模 ≥ 30 条，覆盖单库直查、多库融合、无命中三类；首次运行把结果写入 `samples/baseline.json` 作为回归基线；RAGFlow 基线数值以手工录入的参考值形式存在于 `samples/README.md`，**不接入自动化门禁**（无法在 CI 运行 RAGFlow） |

---

## 4. 核心算法移植清单（RAGFlow → C#）

> 许可：RAGFlow 采用 Apache-2.0。移植处保留版权归属说明（文件头一行「对应上游：RAGFlow <路径>，Apache-2.0」），不复制其品牌资产。

| # | 算法 | 上游出处 | 要点 | C# 落点 | 工作量 |
|---|---|---|---|---|---|
| ALG-1 | GeneralChunker 参数语义 | `internal/ingestion/component/chunker/general.go:53-99` | delimiter 列表、overlapped_percent、children_delimiters、table/image_context_size；先按分隔符切碎再按 token/字符预算合并 | `RecursiveChunkingStrategy` 参数模型 + `ChunkingOptions` 扩展 | 中 |
| ALG-2 | 父子块物化 | `internal/ingestion/indexdoc/parent_child.go` | 隐藏父行 + `mom_id` 锚定 + 子块提升 | 现有 `ParentChildChunker`/`RetrievalByChildren` 已具备，补 DSL 算子封装 | 小 |
| ALG-3 | RerankWithKNN 两段融合 | `internal/service/nlp/reranker.go:825-945` | PASS1 文本+粗排向量融合；PASS2 按 ID 精确余弦；`sim=tkWeight·tsim+vtWeight·vsim+rankFeatures` | `AiKnowledgeFusionProcessor` 新增 `Knn` 分支；`RankFeature` 已有骨架扩展 | 中 |
| ALG-4 | TokenSimilarity 词项权重 | `reranker.go:843` 及 `buildRerankTokens` | content×1 / title×2 / important_kwd×5 / question_tks×6；查询侧关键字由分词器产出 | 新增 `AiTermSimilarity` 静态件；关键词通道输出供其消费 | 中 |
| ALG-5 | 句级引用归因 | `internal/service/citation.go:92-140` | 分句保代码块、短句丢弃、句向量、阈值递减 0.63→0.3（×0.8）、每句 ≤4、插入 `[ID:n]` | 新增 `AiSentenceCitationAnnotator`，输出接入 `AiCitationBinder` 校验 | 中 |
| ALG-6 | Embedding 超窗递减重试 | `internal/entity/models/embed_limit.go:29-53` | 仅对超窗输入逐级收缩预算重试，禁止整批重发；批量 16 可配 | `IndexEmbeddingService` 批量切分与重试策略 | 小 |
| ALG-7 | 模型组 failover + 429 冷却 | `internal/ingestion/task/embedder.go:254-508` | 组内逐成员翻转；provider 维度共享冷却；退避 5s→120s 带抖动 | 模型目录 + `IndexEmbeddingService`/`IndexVectorPublisher` | 中 |
| ALG-8 | 运行标识 + 进度快照 | `internal/ingestion/.../progress_tracker.go`、`entity/ingestion_task.go:33` | `pipeline_log_id` 不可变；进度单调不回退；旧 run 写入失效 | `IndexProgressReporter` + `RunId` 字段 | 小 |
| ALG-9 | Claim 过滤 | `internal/agentic_rag/decision_filter.go` | 逐句 prob 判定 + 相对阈值 + 决策熔断 | 新增 `AiClaimFilter`，开关控制 | 大 |
| ALG-10 | 图谱 2 跳扩展 | `internal/agentic_rag/kg_service.go:51-57` | 实体种子 → 2 跳 → 证据块 | 由 PRD-35 FR-D 承接（见附录 C） | 大 |

---

## 5. 数据模型变更（CodeFirst 自动同步，无手写 DDL）

| 表 | 变更 | 说明 |
|---|---|---|
| `ai_knowledge_document` | + `last_run_id`、+ `parse_profile`、+ `media_meta_json`；`index_digest` 沿用升版 | 运行标识、解析档、digest v2；`last_run_id` 同时是 fencing 依据 |
| `ai_knowledge_chunk` | + `source_kind`（auto/manual/dsl）、+ `media_refs_json`、+ `pipeline_version_id` | 人工/DSL 块与多模态；`source_kind` 默认 `auto` |
| `ai_knowledge_chunk_pipeline`（新） | 库级管线：`knowledge_id`、名称、种类（template/dsl）、模板快照 JSON、DSL JSON、版本、启用态、审计列全集 | 支撑模板与 DSL 版本化；唯一索引建议 `(knowledge_id, name)`；绑定时写入库级 `pipeline_version_id` |
| `ai_knowledge_entity` / `ai_knowledge_relation`（新） | 实体、关系、本体断言与文档来源、审计列；产物以 `(knowledge_id, document_id)` 为替换单元 | 由 PRD-35 FR-D 落地：按库开关开启后建表并写入，关闭时相关表不写、工具不可见（实施口径以 PRD-35 为准，见附录 C） |
| `ai_knowledge_vector_outbox` 等 | 不变 | 保持 outbox 契约 |

实体映射在 `Persistence/AiKnowledgeEntityMappings.cs` 与新增 contributor 中显式声明；新增表必须含基类审计列全集（ArchTests 会红）。**评审补充**：新列/新表必须在映射中显式声明（漏配启动即失败）；`media_refs_json`/`media_meta_json` 用 `JsonDefaults.Storage` 往返，禁止 `new JsonSerializerOptions`。

---

## 6. 接口契约与权限

- 所有新端点归入既有 OpenAPI 分组（沿用知识库现有分组归属），返回 `R<T>`；写操作与业务 GET 挂 `[OperLog]`。
- 权限码原则上零新增；确需新增仅限管线管理（拟 `ai:knowledge:pipeline:manage`），并同步权限目录用例、契约夹具与前端 `check:permissions`。
- 三端消费契约：`packages/contracts` 增类型（解析档、DSL 模板、媒体引用、trace 明细、Pipeline 摘要），端侧 API 模块跟随；移动端引用面板支持媒体引用预览降级。
- **评审补充（契约上提清单）**：把当前只在 `admin/src/api/ai/knowledge/model.d.ts` 的 `Preview*/Trace/Limits/Ops*` 类型上提到 `@mud/contracts/ai`，否则 home/app 无法类型安全复用；上提时保持既有字段语义不变，只补新增字段。
- **评审补充（SSE 协议）**：句级归因需要新增 `event: citations` 补帧，契约类型 `AiChatCitationsFrame` 一并进 `@mud/contracts/ai`，前端 SSE 客户端解析该帧。

---

## 7. 里程碑与任务分解

| 阶段 | 内容 | 交付门禁 |
|---|---|---|
| M1 基座（P0） | ALG-1/2/6/8 + FR-B.1/B.2(除 DSL)/C.1/C.2/C.3/C.5 + FR-D.1/D.2/D.3 + digest v2 全量重建 | 模块测试 + ArchTests + 召回评测基线 |
| M2 体验（P1） | ALG-5 + FR-E.1/E.2/E.3（开关默认关）、FR-A.1~A.6、FR-B.3/B.4、FR-G.1/G.2 | 契约门禁 + 前端三端联动用例 |
| M3 智能（P2） | ALG-9 + FR-D.6 + FR-E.4 + FR-G.3（Graph 相关 ALG-10 / FR-D.7 由 PRD-35 FR-D 承接，见附录 C） | 评测集回归（命中率/引用准确率对比基线） |

### 7.1 M1 工作包（可独立提交、独立验证）

| 工作包 | 内容 | 主要落点 |
|---|---|---|
| W1 配置地基 | `AiRagOptions` 扩节（CoarseTopK、EmbedBudget*、FusionMode+Knn 枚举准备）、`MaxRetrievalCandidates` const→属性（默认 200）、manifest 与 appsettings 同步、启动校验规则更新 | `SharedKernel/Options/AiOptions.cs`、`config.manifest.json`、`appsettings.Shared.json`、`Hosting/Configuration/Consistency/Rules/AiKnowledgeRetrievalConfigRules.cs` |
| W2 digest v2 + 全量重建 | `IndexDigest` 显式字段枚举升版；新增 `RebuildAllAiKnowledgeIndexesCommand` + 管理端按钮/端点（权限 `document:reprocess`） | `Application/Indexing/IndexDigest.cs`、`Commands/AiKnowledgeOpsCommands.cs`、控制器、前端运维台 |
| W3 运行标识 | `AiKnowledgeDocument.LastRunId`、fencing 增强、进度/日志按 RunId 关联 | `Domain/AiKnowledgeDocument.cs`、`Stages/IndexLeaseCoordinator.cs`、`Stages/IndexProgressReporter.cs` |
| W4 事件驱动调度 | 新增 `AiKnowledgeIndexDispatcher`（Worker 侧 BackgroundService）+ 上传/重跑/批量命令发 mediator 通知；Job 兜底周期调整并显式注释部署形态约束 | `Jobs/`、`Commands/`、`AiKnowledgeModule.cs`、调度切片配置 |
| W5 embedding 韧性 | 超窗递减重试、单块失败降级、批量 16 可配、预算键接入 | `Stages/IndexEmbeddingService.cs`、`IndexingPipeline` |
| W6 分块参数与预设 | `ChunkingOptions` 扩展（Delimiters/OverlappedPercent/ChildrenDelimiters/Table/ImageContextSize）、Recursive 策略参数化、预设扩到 12（除 manual/DSL 先留枚举位）、护栏启动期校验 | `Application/Chunking/*`、`Domain/AiKnowledgeChunkingPresets.cs`、`AiKnowledge.cs` |
| W7 分层候选池与融合 | 粗排池（CoarseTopK）、精排上限 200、`AiTermSimilarity`、`FusionProcessor` 新增 Knn 分支、trace 字段扩展 | `Retrieval/Stages/*`、`AiRerankTermWeighting.cs` 邻近 |
| W8 向量同步重试配置化 | `VectorSyncRetryPolicy` 改为消费 `VectorSyncMaxRetries/BaseMs` | `VectorSync/VectorSyncRetryPolicy.cs` |

每阶段收口：`./tools/gate.ps1` 全绿；新增配置键双向校验通过；涉及模块引用面变动时 ArchTests 白名单同步更新。

---

## 8. 非功能与风险

| 类别 | 要求 |
|---|---|
| 性能 | 粗排池扩大不得使 P95 超出现有指标基线（《需求说明-06》FR-2.17 口径）；句级归因仅对长度 ≤ 8000 字符答案启用；内置向量存储在 CoarseTopK=512 下需有性能回归用例 |
| 安全 | 外部解析器 URL/令牌只走部署注入并过 `OutboundPolicyGuard`；媒体引用缩略图访问鉴权；DSL 解释器纯白名单、无任意代码执行 |
| 一致性 | digest v2 升版必须配套全量重建入口；旧向量目标由墓碑 + 新 digest 代次自然淘汰；事件派发幂等 |
| 风险 | ① 外部解析器依赖网络 → 默认 local，失败必回落；② Agentic 成本 → 默认关 + 预算硬上限；③ DSL 注入 → 静态校验 + 沙箱化解释器；④ 分离部署缺消息传输 → 事件即时性退化为 60s 兜底（需运维手册注明）；⑤ 句级归因变更 SSE 协议 → 需契约测试与三端联调 |

---

## 9. 验收标准（汇总）

1. 格式覆盖对齐 RAGFlow 清单（含邮件/Epub；音视频为明确不支持格式，上传端拦截），本地引擎行为不退化（现有版面/表格/OCR 用例全绿）。
2. 分块参数模型与模板数量达标；DSL 与人工块通过坐标契约回归；管线绑定后库级参数不再生效（单事实源）。
3. 任一模型供应商故障不产生文档级失败；embedding 超窗输入不整批失败。
4. 粗排池 + 两段融合上线后，评测集 TopK 命中率 ≥ 现状基线；引用覆盖率提升且越权/删除块零出现。
5. Agentic/Claim 默认关闭时，系统行为与资源消耗与现状一致。
6. 全量重建命令可在维护窗口完成且幂等；诊断端点字段齐全。
7. **评审新增（量化口径）**：评测基线以 `AiEvalService` 评测链首次运行结果入库；「不低于基线」的判定脚本化输出 diff；误挂率、命中率、P95 延迟三项均需出现在报告中，人工签核。

---

## 附录 A：RAGFlow 参照索引

| 主题 | 路径 |
|---|---|
| 摄取与任务 | `internal/handler/document.go`、`internal/ingestion/service/ingestion_service.go`、`internal/engine/nats/nats.go` |
| 解析/切块 | `internal/parser/parser/pdf_parser_common.go`、`internal/deepdoc/parser/pdf/parser.go`、`internal/ingestion/component/chunker/general.go` |
| 模板 | `internal/ingestion/pipeline/template/*.json` |
| 检索融合 | `internal/service/nlp/retrieval.go`、`internal/service/nlp/reranker.go` |
| 引用 | `internal/service/citation.go` |
| Agentic/图谱 | `internal/agentic_rag/decision_filter.go`、`kg_service.go`、`compiled_knowledge.go` |

## 附录 B：与《需求说明-06》的关系

本方案是 06 的增量完善：FR-1~FR-8 既有规则全部有效；本方案新增的 FR-A~FR-G 作为 06 的增补章节合入，编号不冲突。既有硬约束（四动作位、停用降级、引用校验、发布阻断、digest 语义、权限下推）**不因本方案削弱**。

**评审补充（需同步修订 06 的点）**：
1. FR-3.9 中「TopK/关键词/重排候选上限统一受 `AiRagOptions.MaxRetrievalCandidates`（100）约束」需改为「（默认 200，可配）」并说明 `CoarseTopK` 的新角色。
2. FR-3.2 的 `FusionMode` 需补 `Knn` 取值与两段融合语义。
3. FR-13.1 的 digest 输入清单需与本方案 FR-C.5 对齐（v2 字段序列）。

## 附录 C：边界修订登记（GraphRAG 暂缓令解除）

| 项 | 原口径 | 修订后口径 | 依据 |
|---|---|---|---|
| GraphRAG 轻量版（FR-F、ALG-10、FR-D.7） | 本期暂缓：不实施、不建表、不新增配置键，收益验证后再立项 | 由 PRD-35 FR-D 正式立项并落地：按库开关（GraphEnabled）灰度，实体/关系产物落 `ai_knowledge_entity`/`ai_knowledge_relation`，工具与表写入受可见性与授权约束 | PRD-35 FR-D（含 FR-D.7 收益闸门） |
| 收益评估载体 | `backend/tools/RagEval` 统计多跳问题占比与 Agentic 检索增益 | 复用 `AiOrchestration` 的 `AiEvalService` 评测链（评测集/用例/运行存储 + 回放 diff）；样本集随仓库版本化，基线入库 | PRD-35 R3 |

> 说明：本附录为边界修订记录。上述实施口径、配置键、验收标准一律以 PRD-35 为准；本文其他章节若与 PRD-35 冲突，以 PRD-35 为准。

## 附录 D：评审修订记录（v1.0 → v1.1）

| # | 修订点 | 来源视角 | 影响章节 |
|---|---|---|---|
| 1 | 修正端口名 `IPdfLayoutAnalyzer` → `IDocumentLayoutAnalyzer`；补充端口归属层 | 架构师 | §1.3、§2.3 |
| 2 | 新增「现状锚点」表，校准差距描述（候选上限 const、300s 轮询、零集成事件） | 产品经理 | §1.4 |
| 3 | 事件驱动增加部署形态约束与 60s 兜底周期 | 架构师 | FR-C.1 |
| 4 | `MaxRetrievalCandidates` const→属性（默认 200），同步 06 文档 | 架构师 | FR-D.1、附录 B |
| 5 | `FusionMode` 明确新增 `Knn`、默认仍 `WeightedSum` | 程序员 | FR-D.2 |
| 6 | 管线模板与库级分块字段的单事实源裁决 | 程序员 | FR-B.2 |
| 7 | 句级归因写入点收敛 + 流式 SSE `citations` 补帧协议 | 架构师/程序员 | FR-E.1、§6 |
| 8 | 邮件附件上限/存储/清理/指纹规则 | 产品经理 | FR-A.2 |
| 9 | 评测集来源、规模、基线入库与量化验收 | QA | FR-G.3、§9 |
| 10 | 外部解析器端口归属、实际生效档位、用量计数 | 架构师 | FR-A.3、§2.3 |
| 11 | 新增 W1~W8 M1 工作包拆解 | QA/程序员 | §7.1 |
