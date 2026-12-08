# RAG 功能完善方案（v1.0）

| 项 | 内容 |
|---|---|
| 文档编号 | PRD-RAG-ENH-2026 |
| 文档版本 | v1.4（M1–M6 实施完成，文档与实现对齐） |
| 状态 | 已评审 · M1–M6 全部实施（含 A1 版面阅读顺序、A2 表格结构识别） |
| 作者 | 产品经理 / 系统架构师（联合视角） |
| 日期 | 2026-12-07 |
| 适用代码 | `backend/framework/MudAdmin.Documents/**`、`backend/framework/MudAdmin.Ai/Retrieval/**`、`backend/modules/MudAdmin.Modules.AiKnowledge/**`、`backend/framework/MudAdmin.SharedKernel/Options/AiOptions.cs`、`backend/framework/MudAdmin.Api.Contracts/**`、`backend/tests/MudAdmin.Modules.AiKnowledge.Tests/**` |
| 上游输入 | 本轮《RagFlow 对照审查结论》（2026-12-07）、`docs/需求说明-06-AI知识库.md`（FR-2.10 / FR-3.2 / FR-3.3 / FR-3.6 / FR-3.8）、`docs/PRD/PRD-13-扫描件与转曲PDF识别能力完善-v1.0.md`（OCR 四级阶梯基线）、`docs/PRD/AI能力完善方案.md`（配置治理口径 R10） |
| 文档定位 | 以"补齐解析深度、补索引期检索增强字段、拉平召回韧性"为目标的 RAG 专项方案；明确允许**照抄 RagFlow 相关实现并将 Python 转为 C#**（源版本 0.27.x，见附录 B），并给出移植映射与模型资产决策 |
| 不在本文 | 对话/会话/智能体/记忆/推荐/远程文件（需求说明 05 与 AI 能力完善方案）；向量存储新增选型；前端体验改版（仅新增必要交互） |

**变更记录**

| 版本 | 日期 | 变更内容 | 作者 |
|---|---|---|---|
| v1.0 | 2026-12-07 | 首版：基于 RagFlow 逐项对照审查，沉淀 4 个功能域（A 解析深度 / B 分块策略 / C 检索增强字段 / D 召回韧性）、2 项工程增强（E），附移植映射、配置与分期 | 产品/架构 |
| v1.1 | 2026-12-07 | 四视角评审：删除冗余 `keyword_tokens`、收紧 LLM 增强成本预算、明确端口分层与宿主注册、补充可落地测试用例；M1（A3/A4）与 M2（C1/C2/C3/D1）已按评审结论实施 | 产品/架构/开发/QA |
| v1.2 | 2026-12-07 | M3（D2/A5）、M4（B1/B2/B3/B4）、M6（E1）实施完成；M5 落地可插拔端口与整体降级语义，ONNX 模型资产待注入。M4 的“目录剔除/冒号行提升标题/摘要 pivot”等改文规则因与坐标不变量冲突，改为策略+参数组合预设（不改原文） | 产品/架构/开发/QA |
| v1.3 | 2026-12-08 | 验收对齐：修正与实现不符的表述（delimiter 语法、OVER_CAP/UNDER_CAP、token 锚定单测、列类型投票、元数据下推与 `-999` 哨兵、`IndexGeneration` 递增、单库并发、`LayoutGarbageThreshold`、A2 状态）；`IAiQuotaReserver` 改为执行端最小装配注册；`docs/需求说明-06-AI知识库.md` 补齐 FR-9~FR-13 | 产品/架构/开发 |
| v1.4 | 2026-12-08 | M5 全部落地：ONNX 推理接线路由（YOLOv10 端到端版面 + YOLOv8 tsr 表格），递归 XY-cut 阅读顺序、表格网格聚类与 Markdown 输出、逐页/整体降级与旋转页跳过；真模型用例按 `onnx/` 资产存在性跳过；记录 `layout.onnx` AGPL-3.0 授权风险 | 产品/架构/开发 |

> **行号说明**：文中 `file:line` 为审查时源码快照，实施以符号（类/方法名）为准。

---

## 0. 结论摘要

### 0.1 审查定性

对 RagFlow（`D:\Repos\ragflow`）与本项目逐链路对照后的结论：

| 维度 | RagFlow | MudAdmin.Net | 判定 |
|---|---|---|---|
| 文档解析深度 | ONNX 版面识别 + 表格结构识别 + OCR 乱码检测 + MinerU/Docling 等外部后端 | PDF 四级阶梯（文字层→内嵌位图 OCR→整页渲染 OCR→不可读页登记）+ OCR 双预算 + 不可读页不整篇否决 | **RagFlow 版面/表格领先；MudAdmin 的预算与降级语义更严谨** |
| 分块算法 | 16 种 parser；`naive_merge` + parent-child | 4 种策略（含语义分块、坐标契约自检、Markdown 表格感知） | 各有千秋：RagFlow 胜在场景覆盖，MudAdmin 胜在质量护栏 |
| 混合检索 | weighted_sum 下推，无 RRF | 标准 RRF(k=60) + 关键词双通道 | **MudAdmin 领先** |
| 重排/后处理 | 模型分加权融合；空结果降级重试 | Rerank + 输入预算收敛 + 去重/MMR/LITM/token 预算 | 互有侧重，MudAdmin 后处理更完整 |
| 索引期增强 | chunk 级关键词/问题、文档元数据（LLM 抽取 + 过滤通道） | 无 | **RagFlow 明显领先，本方案主要补齐项** |
| 一致性/幂等 | digest 内容寻址 + 双写补偿 | lease/generation/outbox + 版本 CAS | **MudAdmin 更严谨** |

一句话：**召回链路已领先或持平，短板集中在「解析深度」与「索引期检索增强」两处；另有两项低投入高收益的韧性改进（空结果降级、重跑复用）。**

### 0.2 关键决策（评审重点）

| 编号 | 决策 | 理由 |
|---|---|---|
| D1 | **一步到位重构**：不保留旧字段/旧语义过渡分支 | 项目未发布，无存量数据兼容负担（用户约束 1） |
| D2 | **允许照抄 RagFlow 代码转 C#**，但以"算法照抄、工程重写"为边界：Python 逻辑（正则、分组、阈值、prompt）逐行对译并由单测锚定；依赖 ES/Infinity 专有语法的部分按本项目存储重写（内存过滤 + SQL 条件），不做 API 搬运（用户约束 2） |
| D3 | **模型资产走 ONNX Runtime 自包含路线**：版面/表格/OCR 模型以 `.onnx`/`.ort` 资产随 Api 输出目录发布（沿用 `ip2region_v4.xdb` 先例），不引入 Python 进程、不引 MinerU/Docling 外部服务（可插拔适配器列入 P2 评估） |
| D4 | **不降级现有坐标不变量**：新增检索增强字段（关键词/问题/元数据）只进独立列，绝不进入 `Content`/`PrefixText`，`ChunkCoordinateContract` 的"Content == Prefix + 原文区间"契约不动 |
| D5 | **配置治理沿用既有口径**：部署决策项（Enabled/限额类）写入 `appsettings.Shared.json` 并登记 `config.manifest.json`；调优参数只给 `AiOptions` 默认值，可用环境变量 `Ai__Rag__*` 覆盖 |
| D6 | **索引期 LLM 增强默认开启但强制预算**：关键词抽取默认开、问题生成默认关（成本敏感）；单文档块数、并发、总时长与单块超时全部有硬上限，预算耗尽只留空并写文档注记，不阻断索引；元数据抽取按库 schema 声明开启；全部走既有 OpenAI 兼容客户端与配额口径 |
| D7 | **不做 GraphRAG / 知识图谱召回**：本期仅评估（成本高、业务收益未证实）；保留 `ParentContent` 父子结构作为轻量替代 |
| D8 | **关键词/问题字段必须进关键词召回通道**，否则"抽了不用"；同时向量只对 `Content` 做 embedding，保持检索/上下文同源。只保留原始 `keywords`/`questions` 两列，**不再派生 `keyword_tokens`**（分词在召回期按需完成，避免冗余列与双写漂移） |
| D9 | **增强端口放 Contracts、实现放 MudAdmin.Ai**：知识模块只依赖 `IAiKnowledgeChunkEnhancer` 端口；实现使用 `IAiChatClientProvider` + 默认 Chat 模型，并注册到 `AddMudAdminAiEmbedding`，保证 JobWorker 索引链路也能解析 |

### 0.3 分期总览

| 批次 | 内容 | 优先级 | 预估 |
|---|---|---|---|
| M1 | FR-A3 乱码检测、FR-A4 Excel 多级表头（零模型成本先行） | P0 | 3–4 人日 |
| M2 | FR-C1/C2/C3 索引期增强字段 + 关键词通道纳入 + FR-D1 空结果降级 | P0 | 4–6 人日 |
| M3 | FR-D2 元数据过滤通道 + FR-A5 文档元数据抽取 | P1 | 3–4 人日 |
| M4 | FR-B1/B2/B3/B4 分块内核对齐与场景预设 | P1 | 3–4 人日 |
| M5 | FR-A1 版面阅读顺序 + FR-A2 表格结构识别（ONNX 模型资产批次） | P2 | 5–7 人日 |
| M6 | FR-E1 重跑复用、MinerU/Docling 适配器评估 | P2 | 2–3 人日 |

> **实施状态（v1.4 复核）**：M1–M6 全部完成并通过后端全量门禁。M5 已交付 `IPdfLayoutAnalyzer` 端口、`PdfLayoutAnalyzer` 适配器（ONNX Runtime 推理）与降级语义：版面用 YOLOv10 端到端解码（无 NMS，thr=0.08），表格用 YOLOv8 锚点解码 + 逐类 NMS（thr=0.4），行列带聚类还原网格并输出 Markdown 表格段；资产缺失/加载失败/单页异常逐级降级，绝不伪造版面结果。M6 的 digest 命中复用已落地：内容 + 分块/增强配置一致时复用上一代分段，仅重算 embedding。

单人合计约 3–4 周；M1+M2 为最小可见价值集（约占收益 70%）。

### 0.4 评审结论（四视角）

**产品经理视角**

- G1–G8 均有源码级证据，问题真实；但原 FR-C1「默认开启 + 逐块 LLM 调用」成本被低估。修订为：默认开启不变，但增加单文档块数、并发、总时长、单块超时四道预算，预算耗尽留空并写 `enhance_note`，不阻断索引。
- `keyword_tokens` 属于派生列，既未解决召回问题又引入双写一致性与 FTS 列维护成本，**删除**；关键词通道在召回期直接对 `keywords`/`questions` 原始列打分。
- FR-C2 问题字段默认关闭合理；问题只进关键词通道、不进向量与正文，避免污染上下文与坐标契约。
- M1+M2 仍是最小可见价值集；元数据过滤（D2/A5）与分块预设（B）拆到后续批次，不阻塞本次交付。

**系统架构师视角**

- 分层闭环成立：新增列只落在 `ai_knowledge_chunk`/`ai_knowledge_document`，不改 `Content`/`PrefixText`；FTS5/trigram 索引随列扩展重建。
- LLM 增强不能由知识模块直接依赖聊天运行时：端口 `IAiKnowledgeChunkEnhancer` 放 `MudAdmin.Api.Contracts`，实现放 `MudAdmin.Ai/Retrieval`，并注册进 `AddMudAdminAiEmbedding`（Api 与 JobWorker 共用）；`IAiChatClientProvider` 同步移到该最小装配，避免 JobWorker 缺注册。
- 配额预留端口 `IAiQuotaReserver` 注册在执行端最小装配 `AddMudAdminAiEmbedding`（Api 与 JobWorker 共用）：索引期关键词/问题/元数据抽取跑在 JobWorker，缺注册会让这些 LLM 调用逃过配额（见 §6 配额口径）。
- 空结果降级只放宽阈值与 TopK，不改变 RRF→Rerank→后处理主顺序；二次仍空保持 Empty，不伪造命中。
- 元数据过滤、版面分析、库级覆盖（preset/schema/auto_questions）与 M2 解耦，M2 只落全局开关。
- M2 不新增前端交互：`keywords`/`questions` 是召回内部字段，`enhance_note` 是文档诊断字段；两者的管理端展示随 M3 文档详情一并落地，避免本期跨端契约扩散。

**高级程序员视角**

- 删除 `keyword_tokens`，避免三处（实体/索引器/FTS）同步维护。
- `RetrievalTraceCollector` 已能表达通道与阶段，不新增 trace 结构；关键词命中来源以 `keyword:content`/`keyword:keyword`/`keyword:question` 子通道计数呈现。
- FTS5 external-content 表增加列必须同步触发器与 `rebuild`；项目未发布，初始化器直接 DROP 后重建，不做旧表兼容。
- Excel 多级表头只在检测到“前两行合并单元格”时启用层级拼接；普通表格仍按首行表头处理，无表头工作簿回落原逐行输出，避免无差别改变既有文本形态。
- PDF 乱码检测纯算法、无模型依赖；本地 OCR 不可用时保留原文字层并注记，避免“清了文字层又 OCR 不出来”导致整页丢失。

**质量保障视角**

- 新增单测覆盖：乱码字符/文本/子集字体三类判定；Excel 多级表头与无表头回归。
- 新增 SQLite 集成用例：`keywords`/`questions` 可被 FTS5 与 LIKE 通道命中；FTS 触发器随列更新。
- 新增降级用例：首轮空→二次阈值放宽命中；二次仍空不伪造；显式关闭 `EmptyRetryEnabled` 时保持一次成型。
- 列映射必须有 CodeFirst/SQLite 仓库测试覆盖；关键词打分需断言正文优先、关键词/问题按权重参与且来源可观测。

---

## 1. 背景与现状基线

### 1.1 触发输入

本轮完成对 RagFlow 三大主题（文档处理 / 分块策略 / 知识召回）的逐文件对照审查（结论见 §0.1），结合 `需求说明-06` 的现行承诺（FR-2.10 分段坐标、FR-3.2 混合检索、FR-3.3 重排降级、FR-3.6 无命中策略、FR-3.8 召回测试），识别出以下**真实差距**（非推测）：

| # | 差距 | 证据（RagFlow 侧） | 本项目现状 |
|---|---|---|---|
| G1 | PDF 版面/阅读顺序缺失：多栏 PDF、图文混排时 `page.Text` 按绘制顺序拼接，正文交错 | `deepdoc/parser/pdf_parser.py` `_layouts_rec` + `_text_merge`（LayoutRecognizer，11 类标签） | **M5 已补**：`PdfLayoutAnalyzer` 检测区域 + 递归 XY-cut 重排阅读顺序 |
| G2 | 表格结构缺失：扫描件/原生 PDF 中的表格读成散行；Excel 拼纯文本行丢失表头关系 | `TableStructureRecognizer`（tsr 模型）+ `construct_table`；`rag/app/table.py` 多级表头启发式 | Excel 走 NPOI 逐行拼文本（制表符连接），无表头层级；**M5 已补 PDF 表格结构：tsr 网格 → Markdown 表格段** |
| G3 | OCR 乱码检测缺失：字体编码型乱码（子集字体）与 `(cid:N)` 会在正文里留垃圾字符 | `_is_garbled_char` / `_is_garbled_by_font_encoding`（pdf_parser.py） | 文字层直接采纳，无乱码判定 |
| G4 | 索引期检索增强字段空白：chunk 只有正文可检索，专有名词/同义问法命中率低 | `important_kwd` / `question_kwd`（keyword_extraction / question_proposal prompt，task_executor.py:484/521/557 触发） | **M2 已补**：`AiKnowledgeChunk.Keywords/Questions` + 关键词通道双字段打分；向量仍只对 `Content` 做 embedding |
| G5 | 文档元数据过滤空白：无法按"密级/分类/生效日期"在检索前收窄 | `DocMetadataService`（独立元数据索引）+ `apply_meta_data_filter` 三模式（auto/semi_auto/manual） | `AiKnowledgeDocument` 无任何元数据列；过滤仅有 knowledge/document/generation 维度（M3） |
| G6 | 空结果无降级：阈值过滤后命中为空即返回 Empty | `search.py:241-263` 降 min_match/阈值重试 | **M2 已补**：首轮空时阈值×0.6、TopK×2 重试一次；二次仍空保持 Empty |
| G7 | 重跑不复用：文档重处理全量重做（解析+抽取+embedding） | `reuse_prev_task_chunks` 按 digest 跳过未变化任务 | `ReprocessAiKnowledgeDocumentCommand` 全量重跑 |
| G8 | 分块场景预设单一：4 种通用策略覆盖不了论文/法律/QA 对/演示等形态 | `rag/app/*.py` 16 种 parser | 策略选择为全局单值（`Ai:Rag:ChunkingStrategy`），库级只能覆盖目标长度/重叠 |

### 1.2 已有优势（本方案不动）

- 混合检索 + RRF 融合 + Rerank（含输入体积收敛与降级）+ 去重/MMR/Lost-in-the-Middle/预算后处理链；
- 分段坐标契约（`ChunkCoordinateContract`）与严格校验开关；
- 索引 lease/generation/outbox 的最终一致同步、向量存储可插拔（内置/SQLite/PgVector/Qdrant）；
- 权限在检索前收紧、trace 全链路采集、Embedding 缓存；
- OCR 双预算与"部分可读照常索引 + 注记"（PRD-13）。

---

## 2. 目标与非目标

### 2.1 目标

| 目标 | 可衡量口径 |
|---|---|
| 解析更深 | 多栏 PDF 正文顺序正确率提升（版面分析开启 vs 关闭 AB 可测）；Excel 导入的分段带表头层级；乱码页被识别并触发重 OCR |
| 索引更稠 | chunk 关键词/问题字段覆盖率 ≥ 95%（开启 AutoKeywords 的库）；关键词通道命中贡献可观测（trace 来源标记） |
| 过滤更准 | 支持文档元数据过滤（手动条件 + 半自动键集合），过滤条件下检索结果 100% 落在命中集合内 |
| 召回更韧 | 空结果降级重试启用时，原空结果的查询有可观测的二次召回（trace `degraded_retry`），不伪造命中 |
| 算法对齐 | 分块内核按字符域对齐 RagFlow 0.27.x `naive_merge` 的分组与重叠语义（单测锚定，不做 token 域用例），并落地 ≥4 种场景预设 |
| 零回归 | 现有 RRF/rerank/坐标/权限/引用行为逐位不变（回归用例 + 黄金报文） |

### 2.2 非目标

- 不引入 Elasticsearch/Infinity/GaussDB 等专有引擎依赖；不新选型向量库。
- 不做知识图谱/GraphRAG（仅评估）；不内置 MinerU/Docling 服务（P2 评估适配器）。
- 不改检索管线主顺序（向量+关键词 → RRF → rerank → 后处理），增强项一律挂载而非重排。
- 不给对话端点新增客户端可调检索参数（沿用 PRD-07 §5.2 决策）。

---

## 3. 总体设计

### 3.1 设计原则

1. **算法照抄、工程重写**：RagFlow 的正则/阈值/prompt 逐行对译，由单元测试锚定行为；凡涉及 Python 惯用法（`re` 模块差异、`ast.literal_eval`）显式重写而非直译。
2. **契约先行**：新增列/配置/DTO 一次定稿（未发布，无兼容负担）；前端消费随后。
3. **增强挂载**：所有新能力以独立协作者类接入，主链路只做编排；任一增强失败不得击穿索引/检索（降级语义与 PRD-13 一致：成功 + 注记/告警）。
4. **成本可见**：LLM 增强调用计配额（本地缓存命中除外），并在库详情可见"本库累计增强调用次数"指标（读模型）。
5. **资产自包含**：模型资产入仓库输出目录（`.gitignore` 大文件按需 LFS/部署注入），缺失时功能整体降级并启动 Warning。

### 3.2 分层落点图

```
   hosts/MudAdmin.Api/deepdoc-models/*.{onnx,ort}     ← 仓库根 onnx/ 注入，随输出发布（缺失降级）
        │
 framework/MudAdmin.Documents（适配器：文档能力统一入口）
   Extraction/Layout/PdfLayoutAnalyzer          ← FR-A1 版面阅读顺序 + FR-A2 表格推理（ONNX Runtime）
   Extraction/Layout/YoloVision / YoloModelSession ← letterbox、端到端/锚点解码、逐类 NMS
   Extraction/Layout/PdfReadingOrder / PdfTextLines ← 递归 XY-cut 排序与行内合并
   Extraction/Tables/TableGridBuilder / TableMarkdownWriter ← 行列带聚类、Markdown 表格段
   Extraction/PdfGarbledTextDetector            ← FR-A3 乱码检测（纯算法，先行）
   Extraction/DocumentTextExtractor             ← 四级阶梯接入 A1/A3；Excel 表头层级（FR-A4）
        │ 契约（Api.Contracts）
        │   IDocumentTextExtractor（扩展 LayoutApplied/Note）
        │   IAiKnowledgeChunkEnhancer / IAiMetadataExtractor
        ▼
 modules/MudAdmin.Modules.AiKnowledge
   Application/Chunking/**                      ← FR-B 内核对齐 + 预设
   Application/AiKnowledgeKeywordSearch         ← FR-C1/C2/C3 关键词通道对新字段打分与来源标记
   Application/AiKnowledgeIndexer               ← 挂载增强、预算、digest（FR-E1）
   Application/AiKnowledgeRetriever             ← FR-D1 空结果降级、FR-D2 元数据过滤、trace 来源标记
   Persistence（ai_knowledge_chunk / ai_knowledge_document 增列 + FTS 重建）
        │
 framework/MudAdmin.Ai（适配器：OpenAI 兼容客户端）
   Retrieval/ChunkEnhancer / MetadataExtractor  ← FR-C1/C2/A5：prompt + JSON 修复 + 预算/配额
   （关键词通道打分不在此处，位于 AiKnowledge/AiKnowledgeKeywordSearch）
```

### 3.3 RagFlow → C# 移植映射总表

源版本：RagFlow `origin/0.27.x` Python 实现（当前 HEAD 正整体迁移 Go 并删除 `rag/`、`api/`、`deepdoc/` 树，见该仓 AGENTS.md「Go-only target」；行号以 0.27.x blob 为准）。

| # | RagFlow 源（file:line） | 算法/资产 | C# 落点 | 依赖决策 |
|---|---|---|---|---|
| 1 | `rag/nlp/delim.py:88,98-179` | delimiter 字段语法（反引号多字符、最长优先） | **未实现**：库级与全局均无 delimiter 配置面，引入即死代码 | 不做 |
| 2 | `rag/nlp/__init__.py:1419-1509` | OVER_CAP / UNDER_CAP 分组阈值 | `NaiveChunkMerger`：单一阈值「目标 − 重叠」，按字符计量（替换 Recursive 内部分组） | 纯算法 |
| 3 | `rag/nlp/__init__.py:1407-1416,1582-1597` | `_compute_overlap_prefix` / 无条件重叠前置 | 并入 `RecursiveChunkingStrategy`（保留 RuneBoundary 保护） | 纯算法，需与现有前缀语义合并 |
| 4 | `rag/nlp/__init__.py:1630-1696` | `naive_merge` 主流程 | `NaiveChunkMerger.Merge` | 纯算法；本项目按字符计量，无 token 锚定单测 |
| 5 | `rag/nlp/__init__.py:1271-1315,2186-2271` | `tree_merge` + `Node` 层级树 | 评估并入 Hierarchical 策略（可选，P1） | 纯算法 |
| 6 | `rag/app/paper.py:136-259` | 摘要整块 + pivot 合并 + `sec_ids` | 场景预设 `paper`（标题感知合并，不改策略类） | 纯算法 |
| 7 | `rag/app/laws.py:152-262` | 目录剔除、冒号行提升标题、depth=2 树合并 | 场景预设 `laws` | 纯算法 |
| 8 | `rag/app/table.py:172-441` | 多级表头探测/拼接、列类型投票 | Excel 分段生成（`DocumentTextExtractor.FromExcelAsync`）+ 场景预设 `table`；**列类型投票未实现**（元数据取值归一无消费方） | 纯算法 |
| 9 | `rag/app/one.py:71-200`、`presentation.py:129-253` | 整文件一块 / 每页一块 | 场景预设 `one`、`presentation` | 纯算法 |
| 10 | `rag/app/qa.py:339-484` | Q&A 配对成块（只索引问题） | 场景预设 `qa`（P2，需先有 QA 语料导入形态） | 纯算法 |
| 11 | `rag/prompts/generator.py:241-253` + `keyword_prompt.md` | 关键词抽取 prompt | `MudAdmin.Ai/Retrieval/KeywordExtractor`（prompt 全文携带） | 仅需 OpenAI 兼容 LLM |
| 12 | `rag/prompts/generator.py:256-268` + `question_prompt.md` | 问题生成 prompt | `QuestionProposer` | 同上 |
| 13 | `rag/prompts/generator.py:1001-1017` + `meta_data.md` | 元数据抽取 prompt（schema 驱动、枚举强约束、零幻觉） | `MetadataExtractor` | 同上 |
| 14 | `common/metadata_utils.py:30-150,153-277` | 内存三模式过滤（and/or、只收窄） | `MetadataFilterEvaluator`（AiKnowledge，存储无关）；不引入 `-999` 哨兵，缺键按空值集合求值 | 纯算法 |
| 15 | `rag/nlp/search.py:241-263` | 空结果降级重试 | `AiKnowledgeRetriever`（比例放宽，不照抄 0.17 常量） | 无依赖 |
| 16 | `rag/svr/task_service.py:523,566` | digest 复用旧块 | `AiKnowledgeIndexer` 重跑复用（P2） | 需内容哈希基建 |
| 17 | `deepdoc/vision/layout_recognizer.py:33-186` | 版面识别（YOLO 类，letterbox/NMS/类别阈值） | `MudAdmin.Documents/Extraction/Layout/PdfLayoutAnalyzer` | **ONNX 资产**（layout.onnx/.ort） |
| 18 | `deepdoc/vision/table_structure_recognizer.py:30-110` | 表格结构（6 类、行列对齐后处理） | `MudAdmin.Documents/Extraction/Tables/TableGridBuilder` + `TableMarkdownWriter`（由 `PdfLayoutAnalyzer` 驱动） | **ONNX 资产**（tsr.onnx/.ort） |
| 19 | `pdf_parser.py:253-365` | 乱码检测（PUA/FFFD/控制符/`(cid:N)`/子集字体占比） | `Documents/Extraction/PdfGarbledTextDetector` | 纯算法（`char.GetUnicodeCategory` + 自建 Cn/Cs 区间表） |
| 20 | `deepdoc/parser/pdf_parser.py` 图片/VLM | 图片视觉描述 | 复用 PRD-13 视觉兜底（仅附件路径），索引链路不做 | 已有 |
| 21 | MinerU / Docling（`rag/app/naive.py:242-326`） | 外部解析后端 | **不内置**；P2 评估 HTTP 适配器 | 外部服务 |

---

## 4. 功能需求

### FR-A 文档处理深度（M1 / M5）

#### FR-A1 PDF 版面阅读顺序（P0，已实施）

**问题**：`page.Text` 按内容流绘制顺序输出，多栏排版（论文双栏、报纸、报表）会左右栏交错，切片后语义破碎。

**规则**
- 新增 `Ai:Rag:LayoutAnalysisEnabled`（部署决策项，默认 true）+ 模型资产就绪检查；
- 逐页版面分析产出区域序列（title/plain text/abandon/figure/figure_caption/table/table_caption/table_footnote/isolate_formula/formula_caption），递归 XY-cut 阅读顺序排序（先按栏间空白切分，再按行切分，行内从左到右）；
- 排序结果只影响**拼接顺序**与 `Sections` 边界；`DocumentSection` 仍保持"原文子串"契约（排序后的片段各自仍是原文子串，只是出现次序变化）；
- 乱序保护：无法判定的页（低置信/模型缺失/旋转页）退回现有顺序，`DocumentTextResult.LayoutApplied` 标记是否生效；
- `abandon`（页眉/页脚/参考文献）与 `figure` 区域丢弃；`table` 区域交给 FR-A2 处理并从正文摘除。

**推理细节**（已落地）：144 DPI 渲染 → letterbox（114 灰边、/255、CHW RGB）→ ONNX → YOLOv10 端到端输出 `[1,N,6]`（x1,y1,x2,y2,score,class，无 NMS），置信度阈值 0.08；输出像素坐标按 `页面 pt / 位图 px` 换算回页面坐标系。

**验收**：模型缺失时输出与现状逐位一致 + 启动 Warning（用例已覆盖）；双栏样例 PDF 左栏在前的阅读顺序由真模型用例覆盖（`onnx/layout.onnx` 存在时执行，否则跳过）。

#### FR-A2 PDF 表格结构识别（P2，已实施）

- tsr 模型（YOLOv8 640×640，`[1,4+C,anchor]`，逐锚点取最大类 + 逐类 NMS 0.45，置信度阈值 0.4）识别 7 类框（table/column/row/column header/projected row header/spanning cell/grid cell）；
- 对版面命中的 `table` 区域裁剪后推理（每页最多 8 个，按面积降序），坐标按渲染缩放还原到页面 pt；
- 行列带聚类成网格：有 column/row 框用边界，否则用 header/grid cell 边界；窄带剪枝（宽度 < 区域宽度 2%）去掉伪列；spanning/grid cell 按面积降序播种并合成缺失单元格；
- 命中表格区域输出 Markdown 表格（`| 列 | 列 |` + 表头分隔行），作为独立 `DocumentSection`（`heading=null`，`page` 标记），交给 Recursive 的表格感知切片（表头前缀重复）；表格文字从正文行中摘除，避免重复；
- 非表格页不受影响；tsr 资产缺失或推理失败退回纯文本行拼接 + 日志（Information 级，不中断整篇抽取）。

**验收**：含表格的 PDF 产出结构化 Markdown 表格段（真模型用例 `表格PDF应还原为Markdown表格段` 覆盖：`| Name | Age | City |`、`Alice`/`Bob` 行、正文无重复原行）；无表格页零变化。

#### FR-A3 OCR 乱码检测（P0，先行）

**规则**（照抄 `pdf_parser.py` 判定，工程重写）：
- `_CID_PATTERN`（`(cid:N)`）与单字符乱码（PUA `0xE000-0xF8FF`、FFFD、控制符、`0x80-0x9F`、Unicode Cn/Cs）→ 文本级占比 ≥0.5 判乱码；
- 字体编码型：PdfPig 字体资源名匹配 `^[A-Z0-9]{2,6}\+` 的子集字体占比 ≥0.3 且 CJK/假名/谚文 <0.05 且 ASCII 标点 >0.4 → 判乱码；
- 命中乱码的页：清空该页文字层结果并进入四级阶梯的第 3 级（整页渲染 OCR）；`_ocr_can_represent`（字母表覆盖率 ≥0.8）保护非中文OCR无法表达的文字不被误重识；
- `DocumentTextResult` 增注记 `第 X 页检测到字体编码异常，已改用图像识别`。

**验收**：构造 cid 字体 PDF fixture（含正常中文与乱码两个变体），断言检测命中、重 OCR 触发、正文无 `(cid:` 残留。

#### FR-A4 Excel 多级表头结构化（P0，已实施）

- 移植 `table.py` 启发式：合并单元格涉及前两行 → 复杂表头；自第 2 行连续探测表头行；逐列跨表头行取值并用 `-` 连接（如 `地区-城市`）；
- 输出形式：每个数据行 section = `表头层级行 + \n + 列名\t值...`，保证 Recursive 表格感知切片后每片自带表头；
- 列类型投票（int/float/text/datetime/bool）**不做**：FR-A5/FR-D2 的元数据取值按字符串比较 + 数值优先比较求值，投票结果无消费方。

**验收**：三级表头 + 合并单元格的 xlsx fixture，分段正文包含 `一级-二级-三级` 列名；无表头的工作簿行为与现状一致。

#### FR-A5 文档元数据抽取（P1，已实施）

- 库级可选 `metadataSchema`（JSON：键名/类型/枚举/描述），默认 schema：`标题、作者、关键词、分类、生效日期、密级`；
- 索引期对每篇文档正文调 LLM 抽取（prompt 照抄 `meta_data.md`：固定键集、严格证据、枚举过滤、零幻觉输出 `{}`）；
- 结果落 `ai_knowledge_document.meta_fields_json`（JSON 对象），组合值按 `、,|;；` 拆分（照抄 `_split_combined_values`）；
- 抽取失败或未抽到任何字段 → `meta_fields_json` 为空 + 注记，不阻断索引；抽取计入配额（走既有 `IAiQuotaReserver`）。

### FR-B 分块策略增强（M4）

#### FR-B1 `naive_merge` 内核对齐（P1，已实施）

- 新增 `NaiveChunkMerger`（单一分组阈值「目标 − 重叠」+ 无条件重叠），直接替换 `RecursiveChunkingStrategy` 的内部分组内核（项目未发布，不保留并存分支）；delimiter 字段语法不引入（无配置面）；
- 行为锚定：本项目按字符计量，**不翻译** 0.27.x 的 token 锚定用例；单测断言分组阈值与重叠前缀行为；
- **取舍记录**：现有 Recursive 的分隔符链 + RuneBoundary 保护 + 表格感知是 RagFlow 没有的护栏，`Naive` 必须原样保留这些护栏（在 merger 外层包 `RuneBoundary`/表格感知），即"对齐算法、叠加护栏"。

#### FR-B2 场景化预设（P1，已实施）

以**预设（preset）**实现，不新增策略类：预设 = 策略选择 + 参数模板 + 开关组合。

| preset | 组成 | 适用 |
|---|---|---|
| `paper` | Hierarchical（标题感知合并） | 论文/长报告 |
| `laws` | Hierarchical（标题感知合并，与 `paper` 同构） | 法规/制度 |
| `table` | Recursive（表格感知）+ Excel 表头层级 | 报表/台账 |
| `presentation` | 每页一块（保序 + page 标记） | PPT/画册 |
| `one` | 整文件一块 | 短文档/公告 |

库级新增可选 `chunkingPreset`（可空 = 全局策略），与既有 `ChunkTargetChars/ChunkOverlapChars` 同级。

> **实施取舍**：`laws` 的目录剔除/冒号行提升标题、`paper` 的摘要 pivot 都会改写原文，直接违反 D4 坐标不变量。本期预设统一实现为“策略选择 + 参数模板 + 开关组合”（paper/laws → Hierarchical，table → Recursive 表格感知，presentation → 按页，one → 整文件），不修改原文字符串；后续如需这些规则，应在抽取器结构化片段层完成，而非分块层改文。

#### FR-B3 小文档整篇成块（P1，已实施）

全文不超过 1 个目标块（按生效的字符上限）时不切分，直接整篇成块（避免 1 段碎片）。对**所有预设与全局策略**生效（不限于 `one`）；父子模式下该块仍携带父块正文。

#### FR-B4 重叠口径对齐（P1，已实施）

- 库级 `ChunkOverlapChars` 之外新增可选 `ChunkOverlapPercent`（0–50，空 = 用固定值）；
- 分组阈值按「目标 − 重叠」计算；百分比同时作用于字符域与 token 域的重叠长度（写入侧已限定 0–50，落到分块时必然 ≤ 目标一半，无需二次钳位）；
- 重叠前缀**无条件前置**（不因超预算丢弃）；固定重叠字符数仍受既有"重叠 ≤ 目标一半"护栏约束（越界在参数解析期即拒绝）。

### FR-C 索引期检索增强字段（M2，已实施）

#### FR-C1 关键词字段（P0）

- `ai_knowledge_chunk` 增列 `keywords`（varchar(512)，英文逗号分隔）。**不新增 `keyword_tokens`**：分词在召回期由 `AiKnowledgeKeywordSearch` 完成，避免派生列与双写漂移。
- 抽取：索引流水在"切块完成、embedding 之前"对每块正文调 LLM（prompt 照抄 `keyword_prompt.md`，topN=`Ai:Rag:AutoKeywordsTopN` 默认 3，temperature 0.2，结果 `[,，;；、\r\n]+` 拆分）。
- 触发开关：`Ai:Rag:AutoKeywords`（默认 true）；单文档最多增强 `MaxEnhanceBlocksPerDocument` 块，`EnhanceConcurrency` 并发、`EnhanceTimeoutSeconds` 总时长、`EnhancePerChunkTimeoutSeconds` 单块超时共同兜底。
- **通道纳入**：`AiKnowledgeKeywordSearch.Rank` 的打分输入扩展为「正文 + `keywords` + `questions`」；权重 `Ai:Rag:KeywordChannelWeight` 默认 0.8（正文权重恒为 1）。
- FTS5 虚拟表与 PostgreSQL trigram 索引同时包含 `content`/`keywords`/`questions`；SQLite 初始化器 DROP 后重建（未发布，不做旧表兼容），触发器在插入/更新/删除时同步三列。
- 失败降级：LLM 不可用/超时/预算耗尽 → 对应块字段为空 + 文档 `enhance_note` 注记，不影响索引与检索。

#### FR-C2 问题字段（P0 开发、默认关闭）

- `ai_knowledge_chunk` 增列 `questions`（text，每行一条）；
- prompt 照抄 `question_prompt.md`；`Ai:Rag:AutoQuestions`（默认 false）；
- 问题字段**只进关键词通道**，不进向量、不进 `Content`（与 RagFlow `content_ltks` 只索引问题同构）；
- 检索命中问题字段时，引用回链仍指向原块坐标（上下文用 `Content`/`ParentContent`）。

#### FR-C3 命中来源可观测

- `AiVectorMatch` 新增可选 `Source`；关键词通道按贡献最大的字段标记 `keyword_content` / `keyword_keyword` / `keyword_question`。
- trace 保留聚合 `keyword` 通道，并追加 `keyword:content` / `keyword:keyword` / `keyword:question` 子通道计数，供召回测试面板展示"为什么命中"；不新增 trace DTO 结构。

### FR-D 召回韧性（M2 / M3）

#### FR-D1 空结果降级重试（P0，已实施）

- `AiKnowledgeRetriever`：首轮融合候选为空且允许降级（`Ai:Rag:EmptyRetryEnabled` 默认 true）时，以 `threshold × EmptyRetryThresholdFactor`（默认 0.6，下限 0）、`topK × EmptyRetryTopKFactor`（默认 2，上限 100）二次召回；向量与关键词通道同时放宽，最多一次；
- 查询向量只计算一次并复用，不因重试重复调用 embedding；
- trace 增 `AddStage("degraded_retry", ...)` 标注放宽后的阈值与两次候选数；二次仍空则维持 Empty 语义（不伪造命中）；
- 召回测试面板同样生效，便于观察阈值边际；显式关闭 `EmptyRetryEnabled` 时保持一次成型。

#### FR-D2 元数据过滤通道（P1，已实施）

- 检索请求新增可选 `metadataFilters`（条件列表：key/op/value，op 白名单照抄 `meta_filter.md`：contains/in/start with/end with/empty/=/≠/>/< 等）与 `metadataKeys`（半自动键集合）；
- 求值：`MetadataFilterEvaluator` 内存求值（and/or 交并、与可见性目标**只收窄不放宽**），命中结果收窄为文档 ID 集合，并同时作为向量检索与关键词检索的文档过滤条件；不做 `-999` 哨兵与逐存储 payload 下推（否定类多值下推不安全，统一内存求值）；键缺失等价空值——`empty` 命中、其余操作符一律不命中；
- LLM 自动生成条件（auto 模式，照抄 `gen_meta_filter`）列为 P2，先落地 manual/semi-auto；
- 无元数据列的库不受影响（条件恒空 → 行为不变）。

#### FR-D3 保持查询改写优势（P0 回归护栏）

现有 `LlmQueryCondenser` / `LlmQueryExpander`（`MudAdmin.Ai/Retrieval`）能力已强于 RagFlow，本方案不动；新增用例断言 M2 的字段/通道改动不改变凝练/扩展调用时序与超时降级语义。

### FR-E 工程与一致性（M6）

#### FR-E1 重跑复用（P2，已实施）

- 文档重处理时按 `(内容 SHA-256 + 分块配置 + 策略/预设 + 增强开关 + 元数据 schema + Embedding 模型键)` 计算 digest；未变化时复用上一代分段（正文/关键词/问题/父块/坐标/增强注记），不重抽文本、不重调增强 LLM，仅重做 embedding；`IndexGeneration` **必须递增**——新向量目标靠新代次发布，检索按 `published_target_id` 只读已发布代次；
- 仅对"重处理"入口生效；换 Embedding 模型、改分块参数视为配置变化，不复用。

#### FR-E2 预算扩展（已实施）

- `Ai:Rag` 新增增强调用预算（单文档最大块数、并发、总时长、单块超时、单块送入提示词的字符上限）；索引按文档串行执行，**不引入单库分布式并发上限**（无消费方）；
- 预算耗尽 → 剩余块字段留空 + 文档注记，不整篇失败（与 OCR 预算同语义）。

---

## 5. 数据与配置

### 5.1 表结构（全部 CodeFirst 自动同步，无手工 DDL）

| 表 | 新增列 | 批次 | 说明 |
|---|---|---|---|
| `ai_knowledge_chunk` | `keywords varchar(512)?`、`questions text?` | M2 | FR-C1/C2；FTS5/trigram 索引重建纳入关键词通道；**无 `keyword_tokens`** |
| `ai_knowledge_document` | `enhance_note varchar(512)?` | M2 | 抽取/增强注记（不可读页、乱码页、增强失败/预算耗尽） |
| `ai_knowledge_document` | `meta_fields_json text?` | M3 | FR-A5 文档元数据抽取 |
| `ai_knowledge` | `chunking_preset varchar(32)?`、`metadata_schema_json text?`、`auto_questions tinyint` | M3/M4 | 库级可选覆盖（可空=全局默认）；与 M2 解耦 |

### 5.2 配置（`Ai:Rag` 子节）

**部署决策项**（写 `appsettings.Shared.json` + `config.manifest.json`）：

| 键 | 默认 | 说明 |
|---|---|---|
| `Ai:Rag:LayoutAnalysisEnabled` | true | 版面分析总开关（模型缺失时自动失效并 Warning） |
| `Ai:Rag:AutoKeywords` | true | 关键词抽取 |
| `Ai:Rag:AutoQuestions` | false | 问题生成 |
| `Ai:Rag:EmptyRetryEnabled` | true | 空结果降级重试 |
| `Ai:Rag:MetadataFilterEnabled` | true | 元数据过滤通道 |

**调优项**（仅 Options 默认值，`config.manifest.json` 不登记）：

| 键 | 默认 | 说明 |
|---|---|---|
| `Ai:Rag:LayoutModelPath` | `deepdoc-models/layout.onnx` | 版面模型路径（相对宿主输出目录或绝对路径） |
| `Ai:Rag:TableModelPath` | `deepdoc-models/tsr.onnx` | 表格结构模型路径（同上） |
| `Ai:Rag:AutoKeywordsTopN` | 3 | 关键词条数 |
| `Ai:Rag:AutoQuestionsTopN` | 3 | 问题条数 |
| `Ai:Rag:KeywordChannelWeight` | 0.8 | 关键词/问题字段在关键词通道的权重（正文恒为 1） |
| `Ai:Rag:EmptyRetryThresholdFactor` | 0.6 | 降级阈值系数（0~1） |
| `Ai:Rag:EmptyRetryTopKFactor` | 2 | 降级 topK 倍数（1~5） |
| `Ai:Rag:MaxEnhanceBlocksPerDocument` | 400 | 单文档增强块数上限 |
| `Ai:Rag:EnhanceConcurrency` | 4 | 增强 LLM 并发（1~16） |
| `Ai:Rag:EnhanceTimeoutSeconds` | 120 | 单文档增强总时长预算（1~600） |
| `Ai:Rag:EnhancePerChunkTimeoutSeconds` | 20 | 单块增强超时（1~120） |
| `Ai:Rag:EnhanceMaxCharsPerChunk` | 4000 | 单块送入增强提示词的字符上限（200~100000） |

### 5.3 模型资产

| 资产 | 用途 | 建议 |
|---|---|---|
| `layout.onnx`/`.ort` | 版面区域检测 | 必需（FR-A1）；当前使用 `onnx/layout.onnx`（YOLOv10 端到端）；优先 `.ort`（RagFlow Go 移植版同线）。**授权：模型元数据声明 AGPL-3.0（RagFlow/DocLayout-YOLO 血统），分发前需法务确认** |
| `tsr.onnx`/`.ort` | 表格结构 | FR-A2（已实施）；当前使用 `onnx/tsr.onnx`（YOLOv8 锚点式，Apache-2.0） |
| `det/rec/cls` + `ocr.res` | OCR | **已有 PaddleOCR（进程内）**，不重复引入 |
| `updown_concat_xgb.model` | 段落跨页拼接 | 不引入；跨页拼接以启发式替代 |

存放：仓库根 `onnx/`（`.gitignore` 已忽略，部署注入），csproj 在资产存在时复制到宿主输出 `deepdoc-models/`（沿用 `ip2region_v4.xdb` 模式）；推理包 `Microsoft.ML.OnnxRuntime`（CPU 版）。

---

## 6. 权限、菜单与种子影响

- **权限**：无新增权限码；增强配置（preset/schema）复用知识库既有编辑权限（`ai:knowledge:list`）；
- **种子**：无新增菜单/字典/参数；
- **启动自检**：`ConfigConsistencyValidator` 增补两条 Warning——「`LayoutAnalysisEnabled=true` 但模型资产缺失」「`AutoKeywords=true` 但无任何可用 LLM 模型」；
- **配额**：关键词/问题/元数据抽取计入发起用户（系统任务场景记库所有者）的模型配额，与摘要/改写同口径。

---

## 7. 测试方案

### 7.1 后端（`MudAdmin.Modules.AiKnowledge.Tests` / `MudAdmin.UnitTests`）

| 用例组 | 关键断言 |
|---|---|
| T-A1 版面 | `LayoutApplied=false` 时输出与现状逐位一致且不产生用户注记；资产缺失不抛异常；解码/排序/页眉丢弃用纯数据单测覆盖；双栏 fixture 顺序由真模型用例覆盖（资产缺失时跳过） |
| T-A2 表格 | 网格聚类/Markdown 输出纯数据单测；真模型用例覆盖合成网格推理与矢量表格 PDF → Markdown 表格段；无表格页零变化 |
| T-A3 乱码 | cid/PUA/子集字体三类 fixture 命中；重 OCR 触发；`_ocr_can_represent` 保护非中文 |
| T-A4 Excel | 多级表头 fixture 每片含完整列名链；无表头工作簿回归 |
| T-B1 分块对齐 | 分组阈值与重叠前缀行为；RuneBoundary/表格护栏在 Naive 路径仍生效 |
| T-B2 预设 | 5 个 preset 各 fixture 输出符合定义；`one` 短文档不切 |
| T-C1/C2 字段 | 关键词/问题抽取结果落列；LLM 失败/超时/预算耗尽字段空且索引成功；关键词通道对 `keywords`/`questions` 打分可观测；FTS5/LIKE 均能命中仅关键词字段；FTS 触发器随列更新；无 `keyword_tokens` 冗余列 |
| T-D1 降级 | 空结果触发一次重试；二次仍空不伪造命中；`EmptyRetryEnabled=false` 时一次成型；查询向量不重复 embedding；trace 标记 `degraded_retry` |
| T-D2 过滤 | and/or 与只收窄语义；缺键文档仅被 `empty` 命中；元数据缺失/非法按空对象求值 |
| T-E1 复用 | digest 命中跳过重抽；配置变化不复用 |
| T-reg 回归 | 现有 RRF/rerank/坐标/权限/引用用例零修改通过；关闭全部新开关后行为逐位一致 |

### 7.2 门禁

`dotnet build MudAdmin.slnx`、ArchTests、ContractTests（无端点变更时预期不变；若新增 trace 字段则刷新 baseline）、UnitTests、Modules.AiKnowledge.Tests、离线 IntegrationTests；前端仅涉及召回测试面板的来源标记时跑 `typecheck`/`lint`/`test:unit`。

---

## 8. 里程碑与验收清单

| 批次 | 交付 | 验收口径 |
|---|---|---|
| M1（P0，已实施） | A3 乱码 + A4 Excel | 乱码三类判定与 Excel 多级表头用例全绿；无表头工作簿回归；零模型成本 |
| M2（P0，已实施） | C1/C2/C3 + D1 | 关键词/问题落列与通道打分可观测；空结果降级可观测且二次仍空不伪造；回归用例通过 |
| M3（P1，已实施） | D2 + A5 | 内存求值只收窄；schema 驱动抽取零幻觉用例通过 |
| M4（P1，已实施） | B1/B2/B3/B4 | 分组阈值与重叠百分比行为可断言；预设可用 |
| M5（P2，已实施） | A1 版面阅读顺序 + A2 表格结构识别（ONNX 推理接线） | 双栏重排与表格 Markdown 由真模型用例覆盖（资产缺失时跳过）；降级语义与 `LayoutApplied` 可观测 |
| M6（P2，已实施） | E1/E2（外部适配器评估未做） | digest 复用生效；增强预算生效 |

**整体验收清单**

- [x] 全部新增用例通过；既有套件零修改通过
- [x] ArchTests / ContractTests / UnitTests / 模块测试 / 离线集成全绿
- [x] 关闭全部新开关后行为与现状逐位一致
- [x] `config.manifest.json` 已登记部署决策项；启动自检 Warning 生效
- [x] 模型资产缺失场景部署可启动、功能降级、日志可诊断
- [x] 同步更新 `docs/需求说明-06-AI知识库.md`（新增 FR-9~FR-13）
- [x] M5 的 A1 版面阅读顺序与 A2 表格结构识别（真模型用例按资产存在性跳过）

---

## 9. 风险与回滚

| 编号 | 风险 | 等级 | 应对 |
|---|---|---|---|
| RK-01 | ONNX 模型授权/体积/运行时依赖（Linux glibc、CUDA） | 高 | 资产与运行时解耦：缺失即降级；使用 CPU 版运行时；许可证随资产归档。**`layout.onnx` 元数据声明 AGPL-3.0（RagFlow/DocLayout-YOLO 血统），对外分发前必须法务确认或替换为授权兼容模型**（决策点 C-4） |
| RK-02 | 索引期 LLM 增强带来成本与耗时 | 中 | 默认关键词开、问题关；块数/并发/总时长/单块超时预算；预算耗尽留空并注记；库级可关；本地缓存命中不计费 |
| RK-03 | 关键词通道引入近重复命中（关键词字段与正文重复计分） | 中 | 关键词/问题权重默认 0.8 + 去重链既有冗余过滤吸收；trace 子通道可观测；权重可配 |
| RK-07 | 空结果降级把本应"无命中"的查询捞回低分内容 | 中 | 只放宽一次且阈值系数可配；二次仍空保持 Empty；trace `degraded_retry` 可审计；需要严格无命中时关闭 `EmptyRetryEnabled` |
| RK-04 | Naive 内核与现有护栏语义冲突（分隔符丢弃 vs 保留） | 中 | 单测对齐 0.27.x 行为作为"算法事实"，护栏作为"外层包装"分别断言 |
| RK-05 | 元数据过滤口径与存储实现分叉 | 中 | 统一内存求值 + 文档 ID 收窄，不做逐存储 payload 下推 |
| RK-06 | FTS5/trigram 重建导致索引时间上升 | 低 | 仅在 AutoKeywords 开启的库启用新列索引；分批重建 |

**回滚**：新增列可空、新开关默认值即"关闭"时行为等价现状；模型资产删除仅损失对应增强；分批次回退互不牵连。

---

### 9.1 实施记录（M1–M6）

| 需求 | 落点 | 备注 |
|---|---|---|
| FR-A3 | `MudAdmin.Documents/Extraction/PdfGarbledTextDetector.cs`；`DocumentTextExtractor.FromPdfAsync` | 字符级/文本级/子集字体编码三类判定；OCR 可用时清空文字层重识别，不可用时保留原文并注记 |
| FR-A4 | `DocumentTextExtractor.FromExcel` | 合并单元格探测 + 最多 5 行表头探测 + 列名 `-` 连接；普通/无表头/单行工作簿回落逐行输出 |
| FR-C1/C2 | `AiKnowledgeChunk.Keywords/Questions`、`ai_knowledge_chunk` 两列、`AiKnowledgeIndexChunk` | 只进关键词通道，不参与 embedding 与坐标契约 |
| 增强端口 | `AiKnowledgeContracts.IAiKnowledgeChunkEnhancer`；`MudAdmin.Ai/Retrieval/ChunkEnhancer.cs` | 端口在 Contracts、实现在 MudAdmin.Ai；注册进 `AddMudAdminAiEmbedding`，JobWorker 可解析；`IAiChatClientProvider` 同步下沉到最小装配 |
| FR-C3 | `AiKnowledgeKeywordSearch.Rank`；`AiVectorMatch.Source`；`RetrievalTraceCollector` 子通道 | 正文权重 1、关键词/问题默认 0.8；来源 `keyword_content`/`keyword_keyword`/`keyword_question` |
| FR-D1 | `AiKnowledgeRetriever.RetrieveCoreAsync` | 首轮融合为空时阈值×0.6、TopK×2 重试一次；查询向量复用；trace `degraded_retry` |
| 持久化 | FTS5 三列重建 + 触发器；PostgreSQL `keywords`/`questions` trigram 索引 | 初始化器 DROP 后重建（未发布，不做旧表兼容） |
| 配置 | `AiRagOptions` 新键；`appsettings.Shared.json` 三个部署开关；`config.manifest.json` 登记；`ConfigConsistencyValidator` 范围校验 | 调优参数不落文件，可用 `Ai__Rag__*` 注入 |
| 测试 | `PdfGarbledTextDetectorTests`、`PdfLayoutTests`（解码/排序/网格/真模型用例）、Excel 多级表头用例、关键词/问题字段 FTS/LIKE/触发器用例、Rank 来源用例、降级召回/二次仍空用例、索引增强/降级用例 | 既有用例仅调整"阈值空结果"一条以显式关闭降级，其余保持原语义 |
| FR-D2/A5 | `MetadataFilterEvaluator`、`AiKnowledgeRetriever` 文档 ID 收窄、`MudAdmin.Ai/Retrieval/MetadataExtractor` | 内存求值只收窄；缺键按空值集合（仅 `empty` 命中）；抽取输出按声明键 + 枚举白名单二次过滤，组合值按 `、,|;；` 拆分 |
| FR-B1/B2/B3/B4 | `Application/Chunking/NaiveChunkMerger`、`AiKnowledgeChunkingPresets`、`KnowledgeChunker` | 单一分组阈值「目标 − 重叠」；5 个预设（paper/laws/table/presentation/one）；短文档整篇成块（父子模式带父块正文）；重叠百分比同时作用于字符域与 token 域 |
| FR-A1 | `IPdfLayoutAnalyzer` / `PdfLayoutAnalyzer` / `YoloVision` / `YoloModelSession` / `PdfReadingOrder` / `PdfTextLines` | YOLOv10 端到端解码（thr=0.08）+ 递归 XY-cut 重排；旋转页跳过；资产缺失/单页异常降级为原文顺序，绝不伪造版面结果 |
| FR-A2 | `TableGridBuilder` / `TableMarkdownWriter`（`PdfLayoutAnalyzer.DetectTable` 驱动） | YOLOv8 锚点解码 + 逐类 NMS（thr=0.4）；行列带聚类、窄带剪枝、spanning/grid 播种合成；表格输出独立 `DocumentSection` 并从正文摘除 |
| FR-E1/E2 | `AiKnowledgeIndexer` digest 复用、`AiRagOptions` 增强预算 | digest 命中复用上一代分段（正文/关键词/问题/父块/增强注记），仅重算 embedding；预算为块数/并发/总时长/单块超时/单块字符 |
| 索引期配额 | `AddMudAdminAiEmbedding` 注册 `IAiQuotaReserver` | JobWorker 索引期的关键词/问题/元数据抽取同样计入配额，预扣失败即跳过并写注记 |

---

## 附录 A · 移植映射明细（函数级）

见 §3.3 总表。补充实现注记：

- **正则差异**：Python `re.split` 捕获组保留分隔符、`re.DOTALL` → .NET `Regex.Split` + `RegexOptions.Singleline`；命名组语法不同需改写。
- **Unicode 类别**：Python `unicodedata.category` 的 Cn/Cs 在 .NET 用 `char.GetUnicodeCategory` + 区间表近似（Cn 含未分配平面区间，按 Unicode 14 表内置）。
- **tiktoken**：`num_tokens_from_string` 用 cl100k_base；项目已用 `Microsoft.ML.Tokenizers`（`Ai:Rag:ChunkTokenizerModel=gpt-4`），映射为同一 BPE 即可，无需网络下载。
- **`ast.literal_eval`**：元数据值比较改为显式类型强转（数字/日期/字符串三态），禁止引入动态求值。
- **JSON 修复**：RagFlow 用 `json_repair`；C# 侧用既有提示词管线 + 宽松 JSON 解析（`JsonElement` 容错提取），失败即空结果不重试（零幻觉原则）。

## 附录 B · 决策点（待评审）

| 编号 | 决策 | 推荐 |
|---|---|---|
| C-1 | 关键词/问题字段的 LLM 成本口径：计配额 / 不计配额 | **计配额**（与摘要同口径）；本地缓存命中不计 |
| C-2 | `ChunkingStrategy` 是否下沉为库级可选覆盖 | **是**（与 ChunkTargetChars 同级；preset 为组合快捷方式） |
| C-3 | Naive 内核是否替换还是并存 | **直接替换**（未发布，无过渡并存；RuneBoundary/表格护栏作为外层包装保留） |
| C-4 | 模型资产入库方式：git-LFS / 部署注入 / 首次启动下载 | **部署注入 + 仓库保留获取脚本**（许可证与体积可控） |
| C-5 | ONNX 运行时：CPU / GPU(CUDA) / DirectML | **CPU 默认**；GPU 作为部署可选项（JobWorker/异步索引场景受益） |
| C-6 | 元数据 auto 模式（LLM 生成过滤条件）是否本期做 | **否**（P2）；先 manual + semi-auto |
| C-7 | QA 语料导入形态（qa 预设的前提） | **暂缓**（无导入形态前 preset 无意义） |
| C-8 | 是否引入 XGBoost 跨页拼接模型 | **否**（启发式替代） |

## 附录 C · 合规声明

> 本方案为产品设计与系统架构参考，具体实施请结合公司合规、安全与法务要求确认。模型资产移植须核对原始许可证（InfiniFlow deepdoc 系列）后再入库。
