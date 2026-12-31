# AI 知识库缺陷修复与 RAG 链路增强方案

| 项 | 内容 |
| --- | --- |
| 文档版本 | v1.1（v1.0 制定稿 + 四视角评审修订，见 §17） |
| 制定日期 | 2026-12-30 |
| 文档状态 | 部分实施（P0 `KB-P0-01`~`09` 与 WP-4 已落地并过门禁；WP-3 / WP-5 / WP-7 未实施，见文末「实施状态」） |
| 制定视角 | 产品经理（场景、优先级、边界、验收指标、版本节奏）+ 高级后端工程师（源码根因、领域与数据模型、并发一致性、模块边界、门禁） |
| 审查基线 | MudAdmin.Net 当前仓库 HEAD（制定时 `git status --short` 为空，工作区干净）+ `D:\Repos\ragflow\internal`（Ragflow Go 版只读源码） |
| 需求基线关系 | 本文是过程实施方案，**不替代** `docs/需求说明-06-AI知识库.md`；实施时须按本文 §14 同步修订需求基线 |
| 发布前提 | **项目尚未发布：不兼容老数据、不写迁移/回填 SQL、不保留旧字段双读或旧接口重载、不保留新旧逻辑双跑过渡开关；允许直接改表映射、改接口契约、删旧类并全量重建数据与向量集合** |

## 阅读约定

- 文中源码路径均相对仓库根目录 `D:\Repos\MudAdminNet`；行号记录的是方案制定时核查位置，实施时若因前置工作包改动发生漂移，**以类名/方法名等符号定位为准**。
- 文中 `KB-P0-xx` / `KB-P1-xx` / `KB-P2-xx` 是本文档内的需求追踪编号，**禁止写入代码注释或 commit 之外的源码标识符**，以免触碰 `CommentHygieneArchitectureTests` 等注释与命名门禁。
- Ragflow 路径均相对 `D:\Repos\ragflow`，仅作算法与机制参考，不要求在 MudAdmin.Net 中复刻其 ingestion 组件/画布体系。

---

## 1. 执行摘要

### 1.1 一句话结论

MudAdmin.Net 的知识库骨架（索引租约与代次发布、外部向量 outbox、OCR 人工校对三方合并与非阻断发布、细粒度数据权限与引用治理、混合召回与判官证据链、只读旁路知识编译）在**企业级资产治理与发布安全**上整体优于 Ragflow Go 当前默认链路；当前最需要解决的不是“补多少个 Ragflow 模块”，而是：

1. **已有能力的边界正确性缺陷**：Embedding 裁剪向量污染原文缓存键、文件名缓存键被当成模型输入、预算耗尽产生的空向量打挂加权/内置检索/外部同步；digest“复用”分支重新嵌入全部可见块并重新文件名加权。
2. **知识编译的跨进程可靠性与并发写入安全失守**：编译意图只进 `DropOldest` 进程内内存通道且忽略 `TryWrite` 返回值，API 非自执行部署下管理端重编可能投递到无人消费的队列；产物写入“先删后插、最后才 CAS”且不在事务内，旧执行者可在 CAS 失败后覆盖新产物；失败/阶段更新不做执行令牌隔离；编译输入未严格绑定索引代次。
3. **策略事实源分裂与检索计量失真**：切块参数在执行、`IndexDigest`、增强、句向量判断中多处独立推导（`AutoQuestions` 已实锤不一致）；父子提升后喂模型的是父块全文，token 预算却按子块 `TokenCount` 扣减。
4. **版面后处理与需求文档口径落后于代码演进**：双栏文档中无模型 `Order` 的图表/图注按全局 `Top` 盲插槽位，缺少带正文保护护栏的页眉页脚/目录/水印清洗和断词合并；需求说明 06 仍写“不引入 tokenizer”“解析档位 Basic/Enhanced/Vision”“144 DPI 二次渲染”，与代码现状不符。

### 1.2 问题规模与优先级分布

| 级别 | 定义与发布门槛 | 数量 | 编号 |
| --- | --- | --- | --- |
| P0 | 正确性 / 数据污染 / 任务丢失或错写缺陷；**任一未关闭即阻塞发布** | 9 | `KB-P0-01` ~ `KB-P0-09` |
| P1 | 策略同源、检索证据与预算一致性、版面质量、格式边界与基线对齐；**首版交付必须完成** | 8 | `KB-P1-01` ~ `KB-P1-08` |
| P2 | 需真实模型与固定评测集验证收益的增强；**默认关闭或默认不改现有行为，过收益闸门后按库开启** | 3 | `KB-P2-01` ~ `KB-P2-03` |

实施顺序采用 **P0 先行（WP-1、WP-2）→ P1 主体（WP-3 ~ WP-6）→ P2 评测驱动增强（WP-7）**，评测集与基线建设可在 P1 后期并行启动，但不得把未验证收益的 P2 开关默认打开。

### 1.3 产品与技术预期收益

- **索引可用性**：设计上的“预算/超窗降级保留正文与关键词索引”不再被文件名加权或向量写入环节反转为整篇失败；内置向量检索与外部向量 outbox 不再被缺向量分段拖垮。
- **成本确定性**：索引 digest 命中真正复用上一代有效向量，不再因缓存冷或预算参数触发全量重复 Embedding；仅对上一代缺向量分段做补齐计算。
- **编译可信赖**：管理端点击“重新编译”返回的是数据库已持久化的事实，API 宿主无论是否自执行都能被 Worker/AiWorker 消费；重启不丢任务、队列满不丢最旧、多实例与 `force` 并发不再覆盖出半残或跨代产物。
- **证据与预算真实**：模型实际看到的上下文 token 与 `CitationTokenBudget` / `MaxContextTokens` 计量一致，引用卡片定位与模型上下文关系明确。
- **质量提升有纪律**：版面清洗借鉴 Ragflow 严格顺序（先分栏后去重、先排序合并后断词合并），但以“正文保留护栏 + 丢弃审计 + 单页异常回滚”为前置条件；RAPTOR 与 Embedding usage 校准全部默认关闭，用现有评测链说话。

---

## 2. 产品目标、非目标、用户角色与场景

### 2.1 目标（Goals）

- **G1 向量与索引鲁棒性**：任何单块因块数预算、时长预算或模型窗口耗尽未能生成向量时，该块正文照常入库、状态结构化可查，后续向量加权、向量存储写入与检索均只处理有效向量，不再抛错扩散。
- **G2 缓存与输入语义纯净**：缓存键与送入 Embedding 模型的文本严格一一对应；文件名向量计算送入模型的内容就是真实文件名；裁剪候选向量只按裁剪候选本身的内容寻址，绝不挂到未裁剪原文键下。
- **G3 编译任务可靠与状态真实**：编译意图 100% 先落库再异步执行；支持跨宿主消费、多实例租约抢占、崩溃租约过期接管、有限次数重试；旧执行者不能覆盖新执行者的状态或产物。
- **G4 策略与 digest 单一事实源**：一个不可变的 `EffectiveChunkingSpec` 同时驱动实际切块、QA/自动增强门控、句向量需求判断、落库来源标记与 `IndexDigest` 序列化；无关全局参数变化不触发全库误重建。
- **G5 版面质量提升不牺牲正文**：在保持 `RegionOrderer` 唯一排序入口与每页一次光栅渲染的前提下，改善双栏阅读顺序、重复/页眉页脚/目录/水印治理与英文断词；任何清洗可审计、可回滚单页结果。
- **G6 检索上下文预算与证据一致**：父子提升后的模型上下文按实际 `Feed` token 数计量和截断；明确区分“喂模型的段落上下文”与“定位证据子块”，保证证据账本、模型输入与前端引用展示映射清晰。
- **G7 能力声明一致与基线同步**：上传、文档中心导入、远端文件解析与前端文件选择共用同一解析格式能力源；需求说明 06 与代码行为恢复一致。

### 2.2 非目标（Non-Goals）

- **NG1 不引入音视频转写/解析**：延续需求说明 06 非目标边界；`DocumentMediaFormats` 中的媒体能力仅用于文档内多模态引用与展示，不扩展为独立音视频知识库摄取。
- **NG2 本期不补 `.doc/.xls/.ppt` 旧二进制 Office 解析**：不引入不可控的进程内 shell 转换或外部 Office 自动化；默认通过统一格式能力白名单在上传/导入前明确拒绝并给出“转换为 `.docx`/`.xlsx`/`.pptx`”的中文指引（详见 §6.7 与 §16 决策记录）。
- **NG3 不把知识编译塞进主索引同步事务**：编译保持只读旁路，失败/超时/关闭不回滚索引；改变的是“旁路任务如何可靠排队、抢占和原子落产物”，不是把 LLM 调用搬进索引事务。
- **NG4 不照搬 Ragflow pipeline/canvas 组件框架**：不引入 Ragflow 的 ingestion 组件图运行时；已有 DSL/manual 切块管线通过 `EffectiveChunkingSpec` 收敛参数来源即可。
- **NG5 不默认改变编译产物与主召回的关系**：编译产物继续保持只读旁挂与导航/工具专用通道，**不**借鉴 Ragflow 默认 `IncludeCompiledChunks` 把编译产物混进 `search_knowledge` 主融合结果。
- **NG6 不引入独立图数据库或重型原生依赖**：图谱继续用关系表邻接查询；RAPTOR 聚类用纯托管 C# 实现，不新增未经门禁评审的第三方包（CPM 版本只写 `backend/Directory.Packages.props`）。
- **NG7 不做老数据兼容与灰度双轨**：不写历史数据回填任务、不保留旧列名双读、不保留 `AiKnowledgeCompileRequestChannel` 与新 DB 队列双写、不保留 `IndexDigest` v6 兼容读取。

### 2.3 用户角色与核心场景

| 角色 | 典型场景 | 当前痛点（源码实证） | 改造后体验与产品承诺 |
| --- | --- | --- | --- |
| 知识库管理员 | 配置超大 PDF 库并跑批索引，开启文件名加权 | 少数块超窗或触发 400 块预算后，文件名加权直接抛“维度不一致”整篇失败；或向量写入后把内置检索/外部同步打挂 | 文档状态为就绪（带明确降级标识），详情展示“有效向量 X / 可见 Y 块”及原因分布；可一键对缺向量块重试补齐 |
| 知识库管理员 | 在管理端点击“重新编译”或修改编译开关后整库重编 | API 不自执行时请求进本机内存队列无人消费；队列满丢最旧；重启后旧 `Ready` 让人误以为已重编 | 返回“已持久化接收 N 篇、合并 M 篇”；状态立即显示排队/编译中，Worker 离线重启后自动恢复；区分“上一代产物可用”和“目标代次已编译完成” |
| OCR 校对员 | 校对扫描件后触发增量发布 | 校对路径未传块向量降级回调，界面看不到与普通索引一致的预算/超窗降级说明 | 校对发布与普通索引走同一向量计算与诊断服务，降级原因、向量状态完全一致 |
| 业务问答用户 | 开启父子分块后提问，关注引用准确性与回答完整性 | 模型拿到父块长文但系统按子块 token 记预算，可能撑爆上下文预算；卡片片段与上下文块关系不清 | 模型上下文严格受预算约束，引用卡片定位最佳子块且可查看所属父段上下文，`[ID:n]` 与证据账本一一对应 |
| 内容运营 | 上传资料到知识库或从文档中心导入 | `.doc` 等本地不支持格式边界表述分散，可能进入处理后才报错；`limits` 中两类列表用途不清 | 前端 `accept`、拖拽预检与后端校验同源；不支持的旧格式在提交前给出明确格式转换建议 |
| 运维 / 平台管理员 | 排查“为什么这篇文档编译一直不动/状态失败” | 状态行无排队时间、租约持有者、下次重试时间、目标代次；`Compiling` 卡死后只能 force | 健康接口展示目标代次、产物代次、尝试次数、下次重试时间、租约到期时间；过期租约自动回收并计入指标 |

---

## 3. 现状能力地图与 Ragflow 对照决策

### 3.1 状态标签说明

- `[默认执行]`：默认配置与默认代码路径即生效。
- `[条件触发]`：由文档格式、页内容、预设或模型返回条件决定。
- `[默认关闭]`：代码已接线，但默认配置关闭，开启后才执行。
- `[契约漂移]`：代码已有明确实现，但需求基线或部分旁路参数与之不一致。

### 3.2 MudAdmin.Net 现状盘点（基于代码事实，非功能名猜测）

| 链路环节 | 已有能力与源码锚点 | 实际状态 | 本次定位（修复 / 收敛 / 新增） |
| --- | --- | --- | --- |
| 文档上传与导入限制 | `AiKnowledgeController.Limits()` 返回 `MaxDocumentBytes`、`AllowedExtensions`（来自 `IDocumentTextExtractor.SupportedExtensions`）及媒体格式列表 | `[默认执行]` | 统一前端与文档中心导入对该能力源的校验口径（§6.7） |
| 格式抽取注册与分派 | `DocumentFormatExtractorRegistry` 启动时展开 `IDocumentFormatExtractor.Extensions`，拒绝空/重复扩展名；已注册 `.docx/.xlsx/.pptx/.pdf/.epub/.eml/.msg/.html/.htm/.jsonl/.ndjson` 及纯文本、图片抽取器 | `[默认执行]` | 不扩 `.doc/.xls/.ppt`（NG2），强化前置拦截与提示；外部 `mineru/docling` 解析档按既有配置与回落规则执行 |
| PDF 文字层 / OCR / 版面主链 | `PdfPageProcessor` 每页一次光栅；按文字层/乱码/混合页判定；OCR 前检查引擎可用、页预算与页超时；顺序为方向/展平归一 → 整页 OCR → 版面/表格 → 区域装配；低置信页、不可读页、页预算审计与人工校对基线均已实现 | `[默认执行]` + `[条件触发]` | 保留主链，不在索引后重排字符偏移；补齐后处理护栏（§6.6）并修订需求文档漂移 |
| 版面阅读顺序 | `RegionOrderer` 是唯一排序入口：有 `Order` 区域作主脊，无 `Order` 区域按全局 `Top` 插槽（同槽比 `Left`/`Top`），整页无 `Order` 回退 `PdfReadingOrder` XY-cut | `[条件触发]` | 在 `RegionOrderer` 内引入栏归属与邻近栏内锚点，替代全局 `Top` 盲插（§6.6） |
| 分块策略 | `KnowledgeChunker` 支持递归、TokenAware、语义、表格预设、父子隐藏父行、`one`、QA 解析、`manual` 边界、模板/DSL 管线与算子白名单；句向量需求由 `RequiresSentenceEmbeddings` 判定 | `[默认执行]` + `[条件触发]` | 用 `EffectiveChunkingSpec` 统一取值源；QA 回落写 `notes`；坐标契约恒开并显式区分块内容类别（§6.4） |
| 坐标契约 | `ChunkCoordinateContract.Verify` 校验非负边界、`Text == PrefixText + fullText[Start..End]`、起点单调；允许零长语义占位 | `[默认执行]` 但可配置关闭（`ChunkCoordinateStrict` 默认 `true`） | 删除关闭开关、生产路径恒校验；按显式 `ContentKind` 定义零长规则（§6.4） |
| Embedding 窗口与预算 | `IndexEmbeddingService` 已实现 `1 → 0.75 → 0.5 → 0.25 → 0.125` 阶梯、地板 64 token、模型卡 `MaxTokens` 优先（缺省 8191/8192）、块数/时长预算与指标 | `[默认执行]` | **不再把“引入比例阶梯”当新项目**；修缓存键污染、文件名输入污染与空向量下游传播（§6.2） |
| Tokenizer 与输入解析 | `IEmbeddingTokenCounter` + 模型卡 `TokenizerAssetId` 词表资产，fallback 留痕指标；`AiChunkVectorText.Resolve` 统一“摘要+正文 / 关键词回退”向量输入文本 | `[默认执行]` + `[条件触发]` | 需求文档仍写“不引入 tokenizer”，属 `[契约漂移]`，同步修订；向量输入构造逻辑保持单一来源 |
| 索引发布与复用 | `AiKnowledgeIndexer` → `AiKnowledgeIndexingPipeline`（租约抢占 → 模型/tokenizer 解析 → 文档准备 → digest 复用分支或全量路径 → 句向量/增强/块向量 → `IndexVectorPublisher`） | `[默认执行]` | 修 `ReuseChunksAsync` 重复嵌入与预算退化；统一三路径向量计算（§6.2） |
| 向量存储与外部同步 | BuiltIn（SQL 游标 + 最小堆流式余弦打分）、PgVector（`<=>` 余弦距离转 `1 -` 相似度）、Qdrant（强制 `Cosine` 距离并取 `score`）；外部目标经 `PrepareExternal...` + outbox 幂等 upsert 与删除墓碑 | `[默认执行]` | 向量侧维度过滤前移到 SQL/状态列；墓碑 ID 与上传记录查询解耦（§6.2） |
| 召回、融合与重排 | `AiKnowledgeRecallOrchestrator`（关键词+多向量库，`CoarseTopK` 默认 512，空召回放宽阈值/纯向量兜底）、`AiKnowledgeFusionProcessor`（默认 `WeightedSum`，向量权重默认 `0.3`，支持 RRF / Knn）、可选 KNN 精排、`RetrievalRerankPolicy`（总开关 `RerankEnabled=true` 且需库/请求配置有效 `RerankModelKey`，失败退回融合序） | `[默认执行]`（Rerank 模型调用 `[条件触发]`） | 保持默认融合策略，补分数语义与评测基线（§6.8 / WP-7） |
| 后处理、父子提升与引用 | `AiKnowledgePostRetrievalPipeline`（rank feature、分数归一、冗余过滤、MMR、子块 token 预算、Lost-in-the-Middle）+ `RetrievalCitationAssembler`（占位块过滤/降权/占比上限 → 父子提升 → 字符与 token 预算拼装 `<knowledge_context>`）；判官失败/降级保留全部候选 | `[默认执行]` | 修父块提升后 token 预算误用子块 `TokenCount`（§6.5）；统一占位块显式判定 |
| OCR 人工校对发布 | 基线快照、稀疏差异页、LCS 三方合并、6 态任务与 CAS、非阻断增量发布（`AiKnowledgeOcrProofreadIndexer`） | `[条件触发]`（有人工校对任务时） | 向量计算与诊断并入统一服务（§6.2），不改动 LCS 合并语义 |
| 知识编译 | 编译三态开关（库级覆盖/全局默认，`Ai:Rag:Compile:Enabled` 默认 `false`）、`tree → page_index → wiki → claims → graph → ontology` 串行阶段、独立编译 digest、LLM 缓存、Claim 逐字证据门、图谱/本体 FR-17.7 收益闸门 | `[默认关闭]`（库级开启后执行） | 重构为 DB 持久化任务队列 + 租约 + fencing + 原子发布（§6.3）；RAPTOR 作为新可选变体放 P2（§6.9） |

### 3.3 对 Ragflow 的“借鉴 / 不借鉴”决策表

| Ragflow Go 机制（源码位置） | 核查结论 | 本项目决策 | 理由与边界 |
| --- | --- | --- | --- |
| PDF 列识别与阅读后处理（`internal/deepdoc/parser/pdf/layout/`：`combined_column.go` 的 `AssignColumn`、`layout.go` 去重/`FinalReadingOrderMerge`、`toc_header_footer.go`、`dehyphen.go`） | 先 `AssignColumn` 后去重（防跨栏误判重复），最后排序合并后再 `Dehyphenate`；目录过滤结合 outline、引导点与正文保护 | **借鉴算法与顺序约束，加双层护栏落地**（§6.6） | MudAdmin 缺系统性的栏归属去重、跨页页眉页脚与断词治理；但必须保留“整页目录不删、正文比例过低回滚、丢弃审计”护栏，不照搬无条件剔除 |
| `embedder.go` 的 `Encode`：窗口 limiter、`usage` token 校准、比例阶梯、超限比例自学习、异常输入隔离 | 已有比例阶梯；本项目 `IndexEmbeddingService` 已有阶梯但未利用 provider 返回的 token 用量，且裁剪向量写缓存键有缺陷 | **借鉴 usage 校准（P2 默认关）与预裁剪；缓存键按实际输入哈希** | `AiEmbeddingResult` 当前丢弃 provider `PromptTokens`，先扩契约透传，再用 EMA 校准有效窗口；不把裁剪结果写到原文缓存键下 |
| 摄取执行器的规范化与部分失败补偿（`pipeline_executor.go`：`MaterializeParentChunks`、可用状态标记、失败补偿） | 对父块物化与索引写入失败有明确补偿步骤 | **仅借鉴“可用性状态显式落列 + 失败可补偿”思想** | 本项目已有代次发布与 outbox 补偿体系，只补 `vector_status` 等显式列，不引入第二套索引执行器 |
| `Compiler` 组件（`knowledge_compiler/component.go`）与 dirty Wiki 增量重编（`knowledge_compiler_wiring.go`） | 模板驱动 `structure/wiki/tree/mindmap` 变体，产物转成 chunk 合并进引擎索引 | **不照搬组件模型与混排方式；仅吸收“任务合并 + 版本/dirty 标记”** | MudAdmin 编译产物有独立表、权限与证据契约，混成普通 chunk 会绕过可见性与引用口径；dirty 思想落为 `RequestedSeq`/`CompletedSeq` 与代次标记 |
| RAPTOR tree（`knowledge_compiler/tree/raptor.go`、`watershed.go`） | watershed 聚类，`tree_order` 默认 4，摘要 token 默认上限 512，摘要重试与最大错误数有上限；部分投影失败 best-effort | **P2 作为编译旁路可选变体实现，默认关闭**（§6.9） | 现有 `StructureTreeBuilder` 是标题结构树而非语义聚类树；RAPTOR 成本高，必须过收益闸门，不替代结构树与原文召回 |
| 检索参数与融合（`service/dataset/search.go`、`service/nlp/retrieval.go`） | 默认 `vectorSimilarityWeight=0.3`、`similarityThreshold=0.2`、`knnTopK=1024`、`rerankCandidatesCount=64`；融合公式 `sim=(1-vtWeight)*tsim+vtWeight*vsim`；默认允许编译块参与搜索（除非显式排除） | **保留本项目融合与阈值现状；不引入默认编译块混排；借鉴评测对比方法** | 本项目已有加权/RRF/KNN 三模式与评测服务；权重和 TopK 差异应由固定评测集验证，不靠拍脑袋改默认值 |

### 3.4 本次核查纠正的“易误判项”（防止方案误伤已有正确实现）

1. **`TableContextSize` / `ImageContextSize` 并非完全未生效**：它们已在 `TablePresetChunker`（表格前文上下文前缀）与 `PresentationChunker`（图形区域上下文）中消费，并已进入 `IndexDigest`（`IndexDigest.cs:118-119`）。真正的问题是：其他预设/DSL 路径是否消费这些参数缺乏统一声明，且 `IndexDigest` 对绑定管线场景与 `KnowledgeChunker.BuildOptions` 的实际取值来源不完全一致。因此本方案是“收进 `EffectiveChunkingSpec` 并如实声明各策略是否消费”，**不是从零新增表格/图片上下文功能**。
2. **`ChunkCoordinateStrict` 默认值是 `true`**：`backend/framework/MudAdmin.SharedKernel/Options/AiOptions.cs` 明确 `= true`，注释写“关闭仅用于排障”。问题不是“默认不校验”，而是生产正确性契约存在配置关闭通道，以及零长占位块与普通块靠隐式文本长度判断。整改方向是删除该配置项、契约恒开。
3. **三家向量库的向量距离度量本身已统一为余弦相似度**：BuiltIn 手算余弦，PgVector 校验集合距离并返回 `1 - (vector <=> @query_vector)`，Qdrant 创建与连接校验均强制 `Distance == "Cosine"` 并返回 Qdrant 余弦分数。因此 `WeightedSum` 向量通道量纲没有失控；仍需收敛的是：余弦负值被 `AiVectorWeightedFusion` 统一 `Math.Clamp(score, 0, 1)` 截断的策略语义、`AiVectorMatch` 分数来源类型显式化，以及父子提升后 `Feed` token 预算低估。不要把“换融合公式”当作 P0。
4. **“喂父块正文、引用保留子块”本身是有意设计**：`RetrievalByChildren` 类注释明确该契约。缺陷不在引用指向子块，而在 `RetrievalCitationAssembler` 用子块 `row.TokenCount` 去扣减模型实际收到的父块 `feed` 预算（详见 `KB-P1-06`）。
5. **`SourceKind` 不是块内容类型**：`AiKnowledgeChunk.SourceKind` 取值是 `auto` / `manual` / `dsl`，表示“按哪种规则切出来”；块内容类别（正文/表格/占位/隐藏父）当前散落在 `IsVisible`、`SemanticSource`、`Content` 是否为空与 `RegionLabel` 等字段中推断。本方案新增独立的 `ContentKind`，**不篡改 `SourceKind` 既有含义**。

---

## 4. 缺陷与改进总台账

> 每条台账的源码位置均经打开文件核实；测试用例编号在 §10 工作包与 §11 测试矩阵中引用。

### 4.1 P0 缺陷（阻塞发布）

| 编号 | 名称与类型 | 源码证据位置 | 根因与触发条件 | 用户 / 系统影响 | 修复方向摘要 |
| --- | --- | --- | --- | --- | --- |
| `KB-P0-01` | 超窗裁剪向量写入原文缓存键（Bug / 缓存污染） | `backend/modules/AIKnowledge/Core/Application/Indexing/Stages/IndexEmbeddingService.cs:211-241,262-276`（`fresh[batch[k]]` 与 `fresh[texts[index]] = vector`） | `batch`/`texts[index]` 是未裁剪原文，而 `vector` 来自 `EmbedSingleWithLadderAsync` 裁剪后的 `candidate`。裁剪向量被以完整原文为键写入缓存 | 后续任何文档包含完全相同的原文块时，直接从缓存命中残缺向量，**且缓存命中路径不触发 `onDegraded`**，界面无任何裁剪提示，形成跨文档、跨时间的静默检索质量污染 | 缓存接口与键值模型重构：以实际送入模型的文本计算缓存键，`CachedEmbedding` 携带有效 token 数与是否裁剪标记，命中时精确还原状态与降级诊断（§6.2） |
| `KB-P0-02` | 文件名向量把缓存键前缀当嵌入文本（Bug / 输入失真） | 同上文件 `:76-115`：`cacheKey = $"__mud_filename__:{fileName}"`，随后 `EmbedTextsAsync(..., [cacheKey], ...)`（line 101） | 把内部缓存键直接作为 `texts` 传给 `EmbedTextsAsync`，而 `EmbedTextsAsync` 用同一数组既查缓存又调 `embeddingClient.EmbedAsync` | 模型嵌入的是 `"__mud_filename__:报告.pdf"` 而非真实文件名 `"报告.pdf"`，文件名加权向量语义偏移；自定义伪前缀还污染了普通文本缓存键空间 | 拆分 `cacheKeys` 与 `inputTexts` 参数（缓存键用带命名空间哈希），模型输入永远传纯 `fileName`（§6.2） |
| `KB-P0-03` | 缺向量空字节块在加权、内置检索和外部 outbox 三处引爆（Bug / 降级链断裂） | `IndexEmbeddingService.cs:60-64`（`content.Length != dimension` 抛错）；`Persistence/VectorStores/BuiltInVectorStore.cs:178-182`（`vector.Length != expectedLength` 抛 `InvalidOperationException`）；`Persistence/Indexing/AiKnowledgeVectorOutboxWriter.cs:119-134`（不过滤直接 `MemoryMarshal.Cast`）+ `VectorStores/AiVectorCodec.cs:33-46`（维度不符抛错） | 预算耗尽（`offset < pending.Count`）或窗口阶梯耗尽返回 `ReadOnlyMemory<float>.Empty`，落库为 `byte[0]`（`AiKnowledgeChunk.Vector` 默认 `[]`）。下游三处均假设所有可见块必有维度正确的向量 | ① 开启文件名权重时，预算/超窗降级直接变整篇索引失败；② 内置向量库每次游标扫描到该块即抛异常，上层捕获后该向量库/分组召回退化；③ 外部 outbox 装载空向量后远端校验或 upsert 失败，任务反复重试直至失败，发布目标无法收口。另：若直接给 `LoadVectorRecordsAsync` 加过滤而继续让 `LoadVectorIdsAsync` 调它，会缩小墓碑清理集合 | 引入 `vector_status` / `vector_dimension` 显式列；文件名加权跳过无向量块；BuiltIn SQL 只查有效向量；outbox 上传记录只取有效向量，墓碑 ID 独立查询全部可见块 ID（ID 规则 `{TargetId}:{ChunkId}`，多删幂等）（§6.2） |
| `KB-P0-04` | digest“复用”分支重新嵌入全部可见块并重复文件名加权（Bug / 成本与语义失真） | `Application/Indexing/AiKnowledgeIndexingPipeline.cs:254-299`（`ReuseChunksAsync` 调 `EmbedTextsAsync` 传 `embeddingBudget`，再调 `ApplyFileNameWeightAsync`） | 注释声称“复用上一代分段（跳过解析与 LLM 增强）”，实际丢弃上一代已存向量，用 `Content/Keywords/Summary` 重新嵌入并重新加权 | 缓存命中时白跑一遍预算与缓存查询逻辑；缓存被淘汰或预算配置变小时触发大量真实模型调用费用，或把上一代**原本有向量**的块因本次预算耗尽覆盖成空向量；且上一代已含文件名权重语义无法通过只传文本完整继承（虽此处是重算原文，但与“复用”语义完全背离） | digest 命中时直接复用上一代有效向量字节（digest 已含模型 key、tokenizer 资产、文件名权重与输入契约版本），**不再调用 `ApplyFileNameWeightAsync`**；仅对上一代缺向量的可见块调用统一向量服务补齐（§6.2） |
| `KB-P0-05` | 普通索引 / digest 复用 / OCR 校对发布的向量计算与降级诊断口径分裂（设计缺陷） | `AiKnowledgeIndexingPipeline.cs`（全量分支句向量未传预算、块向量传 `onDegraded`；复用分支自行拼接）；`Application/OcrProofread/AiKnowledgeOcrProofreadIndexer.cs`（句向量无预算；块向量未传 `onDegraded`，只汇总 `chunking_fallback`/`tokenizer_fallback`）；`Domain/AiKnowledgeDocument.cs`（`DegradedReasons` 文本） | 三条路径各自编排句向量、增强、向量文本、预算、文件名加权和降级文案；缺向量只有 `ReadOnlyMemory<float>.Empty` 和字符串注记，无结构化每块状态与原因码 | 同一预算耗尽在校对发布后管理端看不到原因；运维无法按原因码统计“多少块因预算未向量化”，也无法对缺向量块做精准重试 | 新建共享 `IndexVectorComputationService` 输出 `ChunkVectorOutcome` 列表与结构化降级汇总，三路径统一调用；`ai_knowledge_chunk` 落 `vector_status`/`vector_reason_code`（§6.2） |
| `KB-P0-06` | 编译队列内存化、`DropOldest` 静默丢任务且跨宿主无消费者（可靠性缺陷） | `Core/Events/AiKnowledgeCompileRequestChannel.cs`（容量 1000、`BoundedChannelFullMode.DropOldest`、`TryWrite` 返回值忽略）；`Application/Compile/AiKnowledgeCompiler.cs:24-77`（入队即返回 `accepted` 和“已投递 N 篇”）；`Application/Indexing/Stages/IndexCompileStage.cs`；`Jobs/AiKnowledgeCompileDispatcher.cs` 与 `Jobs/AiKnowledgeJobsModule.cs`；`Core/AiKnowledgeModule.cs`（注册单例通道）；`hosts/MudAdmin.Api/Composition/ApiCompositionExtensions.cs`（按 API 自执行条件注册索引/编译 dispatcher） | 任务唯一载体是进程内 `Channel`；状态行只在执行阶段 `TryBeginAsync` 才写库，排队期间 DB 无记录；编译 Dispatcher 只在注册 `AddMudAdminAiKnowledgeIndexDispatcher()` 的宿主运行 | ① API 非自执行形态下，管理端重编写进 API 私有内存通道，永远没有消费者；② 队列超 1000 最旧请求被静默挤出，`TryWrite` 结果被忽略；③ 进程退出/重启队列清空，DB 仍是旧 `Ready`，用户误以为新请求已编译 | 删除内存任务通道类，改为数据库单表持久化任务队列（`RequestedSeq`/`Status`/`NextRetryAtUtc` 等）+ 执行端租约抢占；进程内仅保留可丢失的单槽唤醒信号（§6.3） |
| `KB-P0-07` | 编译产物“先删插后 CAS”无事务、`Force` 破互斥、无执行 fencing、租约不超时（并发与事务缺陷） | `Persistence/Compile/AiKnowledgeCompileStore.cs:59-130,132-186,258-270`；`Application/Compile/AiKnowledgeCompileExecutor.cs:147-233` | ① `CompleteAsync` 先 `DeleteArtifactsAsync` + `InsertArtifactsAsync`（多表多批），最后才执行带 `Version` 的 `BuildUpdate`；CAS 失败仅打 `LogCompleteSuperseded` 日志，不抛错也不回滚已执行的删插；② 删除与插入未包在事务管道中（Executor 由 Dispatcher 直接调用，非 `ITransactionalCommand`）；③ `TryBeginAsync` 在 `force=true` 时无视 `Compiling` 直接抢占；④ `FailAsync`/`UpdateStageAsync`/`SkipAsync` 不校验 `digest`/`Version`/令牌，旧执行者失败可把新任务 `Compiling` 行改成 `Failed`；⑤ `Compiling` 无 `LeaseUntil`，进程崩溃后非 force 永远无法再抢占，而 force 又引发双写 | 新任务状态行可能配着旧 digest 的半套或整套产物；插入中途异常导致旧产物已删、新产物残缺；同文档并发编译时互相覆盖；进程崩溃留下永久 `Compiling` 僵尸状态 | 以 `RunToken` + 租约作为执行 fencing；`Complete`/`Fail`/`Skip`/`UpdateStage`/心跳全部走带 `RunToken` 条件的 CAS，并在 `ITransactionalCommand` 事务内**先 CAS 锁定状态行、后删插产物**；过期租约可自动重领；`Force` 只提升优先级并递增 `RequestedSeq`，绝不绕过单执行者租约（§6.3） |
| `KB-P0-08` | 编译输入未绑定索引代次，跨代读取与产物引用悬空（一致性缺陷） | `Persistence/Compile/AiKnowledgeCompileStore.cs:20-32`（`LoadChunksAsync(documentId)` 只过滤 `DocumentId && IsVisible`，**未过滤 `IndexGeneration`**）；`Application/Compile/AiKnowledgeCompileExecutor.cs:101,161-218`（输入无目标代次，完成时不核对文档当前代次）；产物表含 `ChunkRefsJson`、`AnchorChunkIdsJson`、`AiKnowledgeClaim.ChunkId` | 编译请求只有 `(KnowledgeId, DocumentId, Force)`；执行时读取当时可见分段，编译耗时数十秒至数分钟期间若文档重索引发布新代次并清理旧分段，完成时仍把基于旧分段 ID 的产物标为当前 `Ready`；若存在多代次并存窗口还可能混读两代行 | 结构树 `ChunkRefsJson`、页索引 `AnchorChunkIdsJson`、Claim `ChunkId` 指向已删除或不属于当前索引代次的主键；用户点击编译产物引用/导航定位到错误分段或空结果，而健康面板显示 `Ready` | 入队记录 `TargetIndexGeneration`；`LoadChunksAsync` 强制按 `IndexGeneration` 过滤；完成 CAS 校验文档当前代次或记录 `ArtifactIndexGeneration` 并把目标状态保持待办；产物查询/导航按代次一致性判断 `targetReady`（§6.3） |
| `KB-P0-09` | 编译 API 返回契约、TS 类型与前端轮询条件不一致（契约 Bug / 界面假死） | `backend/framework/MudAdmin.Api.Contracts/AI/AiKnowledgeCompileContracts.cs`（`AiKnowledgeCompileEnqueueResult(bool Accepted, string Status, string Message)`，`Status` 实际为 `"accepted"`/`"disabled"`）；`frontend/packages/contracts/src/ai/knowledge-compile.ts:18-19,70-74`（把 `status` 声明为 `AiKnowledgeCompileStatus` = `'compiling'|'failed'|'pending'|'ready'|'skipped'`）；`frontend/admin/src/views/ai-knowledge/workspace/composables/use-compile-health.ts:32-37,88-94` | ① 后端实际返回 `"accepted"`/`"disabled"` 不在 TS 声明的联合类型内；TS `AiKnowledgeCompileArtifactCounts` 缺后端已返回的图谱/本体字段；`AiKnowledgeCompileId` 放宽为 `number \| string`。② `useCompileHealth` 只在 `compilingCount > 0`（仅统计 `status === 'compiling'`）时启动 `setInterval`；投递后尚未 `TryBegin` 或状态为 `pending` 时轮询不启动 | 前端类型系统掩盖非法枚举值；用户点击重编后健康面板不自动刷新，一直显示旧的 `ready`/`pending` 状态，看起来像“点了没反应” | 重构入队结果契约（独立 `status: 'accepted' \| 'disabled'` + `acceptedCount`/`coalescedCount`）与状态 VO（`targetReady`/`artifactAvailable` 等）；轮询条件改为存在 `pending` 或 `compiling`；收敛 `model.d.ts` 与 `@mud/contracts` 类型来源；同步 i18n 与测试（§8） |

### 4.2 P1 改进（首版交付必须完成）

| 编号 | 名称与类型 | 源码证据位置 | 根因与触发条件 | 用户 / 系统影响 | 修复方向摘要 |
| --- | --- | --- | --- | --- | --- |
| `KB-P1-01` | 切块有效参数与 `IndexDigest` 多处独立推导（契约 Bug / 缓存误复用或误失效） | `Application/Indexing/IndexDigest.cs:90-155`（`pipelineBound` 时 `AutoQuestions=false`、`ChunkOverlapPercent=null` 等自行中和，但保留 `rag.ChunkDelimiters`/`rag.ChunkOverlappedPercent` 等）；`Application/Chunking/KnowledgeChunker.cs`（`BuildOptions`、模板管线与 DSL 各自取参）；`Application/OcrProofread/AiKnowledgeOcrProofreadIndexer.cs`（`qaPreset ? false : knowledge.AutoQuestions`） | 执行侧 `KnowledgeChunker`/`IndexChunkBuilder`/增强管线读取 `knowledge.*` 与 `rag.*` 的规则分散，`IndexDigest` 又手写一套中和规则。实锤：绑定模板管线时 `IndexDigest` 把 `AutoQuestions` 写死 `false`，而校对与非 QA 增强路径仍可能传 `knowledge.AutoQuestions` | 改库级 `AutoQuestions` 或相关参数后，出现两类相反错误：① digest 未变导致复用旧分段/旧增强结果（脏复用）；② 全局无关参数变化导致 digest 变化，全库文档白跑昂贵解析与 LLM 增强 | 新建不可变 `EffectiveChunkingSpec` 作为唯一解析结果，执行、句向量需求、增强门控、校对与 `IndexDigest` 全部消费同一实例；digest 升 v7（§6.4） |
| `KB-P1-02` | 非管线 `qa` 预设形态不符只写日志不写降级 `notes`（契约违背） | `Application/Chunking/KnowledgeChunker.cs`（`ChunkByPreset` 中 `one` 整篇成块；`qa` 仅在 `QaChunkParser.IsQaContent(text)` 为真时走 QA，否则约 `:106-108` 仅 `Log.QaShapeFallback` 后回落递归） | 预设 QA 回落分支漏写 `notes`（对比 DSL `qa_parse` 路径会写降级说明，且需求 FR-10 要求回落留痕） | 用户选择了 QA 预设，实际产出普通递归块，文档诊断/界面无降级说明，只能翻服务端日志找原因 | 统一在 `notes` 与文档降级诊断写入 `qa_shape_fallback` 分类与中文说明，预设与 DSL 行为一致（§6.4） |
| `KB-P1-03` | 块类型与占位判定启发式分散、容量护栏口径不一（契约缺陷） | `Chunking/ChunkCoordinateContract.cs:14-25`（用 `Text.Length` 判断零长合法性，且受 `ChunkCoordinateStrict` 开关控制）；`Retrieval/AiKnowledgePlaceholderPolicy.cs:25-28`（`Content` 空白或 `SemanticSource` 非空即占位）；`Indexing/Stages/IndexChunkBuilder.cs`（`EnsureBuiltInCapacity`）与 `AiKnowledgeIndexingPipeline.cs`（全量/校对传 `textChunks.Count`，复用传 `reusable.Count`） | `SourceKind` 只表示 `auto/manual/dsl` 来源；内容类别靠多个字段间接推断，一处带 `PrefixText` 的占位块 `Content` 非空，一处带 `SemanticSource` 的正文块被 `IsPlaceholder` 误判降权；`BuiltInMaxChunks`（默认 5000）本为限制内置向量扫描规模，却把不做向量的隐藏父行也计入 | 占位块判定在索引、坐标契约和检索阶段不一致；开启父子分块后内置向量库实际有效向量只有 3000 条却可能因物理行超 5000 被误拒 | 新增显式 `content_kind` 列与 `ChunkContentKind` 常量；删除 `ChunkCoordinateStrict` 恒校验；坐标与占位策略共用显式类型；`EnsureBuiltInCapacity` 统一按参与向量化的可见块数统计（不含隐藏父行），并在注释与提示文案写明（§6.4） |
| `KB-P1-04` | 父子目标单位混用与包含关系缺少统一前置校验（参数契约缺陷） | `AiOptions.cs`（`ChunkTargetTokens`、`ParentChunkTargetChars` 等并存）、`KnowledgeChunker` 与父子切块实现 | 父目标按字符、子块可按 token，组合参数时未统一换算校验“父目标是否覆盖子块并留有最小上下文余量”，也未在 `EffectiveChunkingSpec` 层固定父区间与子区间几何关系 | 配置不当（如父目标折算后小于或接近子块）时父子提升收益消失，或父子包含关系依赖具体实现巧合 | 在 `EffectiveChunkingSpec` 构建时统一解析父子有效目标与单位，启动/保存/索引前校验父目标下界与父子区间包含不变量（§6.4） |
| `KB-P1-05` | PDF 双栏无 `Order` 区域错位与版面清洗护栏缺失（质量缺口） | `backend/framework/MudAdmin.Documents/Extraction/Layout/RegionOrderer.cs`、`DocumentLayoutAnalyzer.cs`（模型 `Order` 主脊 + 无 `Order` 按全局 `Top` 插槽；整页无 `Order` 回退 XY-cut）；`Pdf/PdfPageProcessor.cs` | 双栏论文中表格/图注/图片模型 `Order` 为 0 或缺失时，只按全局 `Top` 插入主脊槽位，容易插进另一栏正中间；缺少栏约束去重、跨页页眉页脚/水印/目录治理与英文断词合并；混合文字层页文字层与 OCR 行重叠时可能重复 | 双栏文档检索块把左栏句子插进右栏上下文；页眉水印/跨页断词稀释分块语义；直接照搬 Ragflow 无条件过滤又会有删掉整页目录或正文边缘句的风险 | 在 `MudAdmin.Documents` 内增加栏归属分配（通栏切分 + gap/KMeans 辅助）→ 改造 `RegionOrderer` 无 `Order` 按栏内锚点插入 → 受 IoU/同栏约束去重 → 带正文保留率保护、纯目录页保护与审计的清洗 → 最终文本规范化后再断词合并（§6.6） |
| `KB-P1-06` | 父子提升后按子块 `TokenCount` 扣减父块 `Feed` 预算（检索预算与指标失真） | `Retrieval/Stages/AiKnowledgePostRetrievalPipeline.cs`（`ContextBudget.ComputeKeepMask` 用 `Row.TokenCount`，在提升前执行）；`Retrieval/Stages/RetrievalCitationAssembler.cs:116-156`（`context` 拼的是 `feed`（父块全文截断），但 `:128,149` 用 `row.TokenCount` 判断和累加 `contextTokens`）；`Retrieval/RetrievalByChildren.cs:64-65`（`Feed` 设为父块正文） | 提升后 `candidate.Row` 仍是最佳子块（用于定位引用），`candidate.Feed` 已替换为父块全文；组装器未按 `feed` 长度计算 token，而是沿用子块 `row.TokenCount` | 假设子块 100 token、父块 1200 token，`CitationTokenBudget=2000` 可连续放入十余个父块（上万 token）；`AiKnowledgeMetrics.ContextTokens` 上报值同步严重偏低，预算护栏形同虚设 | `ListParentContentsAsync` 一并返回父块 `TokenCount`，`PromotedKnowledgeCandidate` 增加 `FeedTokenCount`；组装器与提升后复核统一按 `FeedTokenCount` 计量；明确 `FeedText` 与 `EvidenceSnippet` 映射契约（§6.5） |
| `KB-P1-07` | 解析格式能力多源展示与旧 Office 边界不清（产品体验与契约缺口） | `AiKnowledgeController.cs`（`Limits()` 同时返回 `AllowedExtensions = textExtractor.SupportedExtensions` 与 `DocumentMediaFormats.All`）；`DocumentFormatExtractorRegistry.cs`（`.docx` 等注册，无 `.doc/.xls/.ppt`）；`framework/MudAdmin.AI/Tools/AiRemoteFileParser.cs`（已按 `SupportedExtensions` 校验） | `AllowedExtensions` 与媒体引用格式列表同时下发，前端若把媒体格式并入文档可上传类型就会放出后端解析器不支持的文件；文档中心导入入口与旧 Office 提示缺少统一前置契约说明 | `.doc/.xls/.ppt` 或误选的媒体后缀进入后端流程后才失败，用户得到技术性解析异常而非可操作的格式指引 | 明确 `AllowedExtensions` 是文档可解析唯一白名单，媒体列表仅用于文档内多模态引用；前端 `accept`、拖拽预检、后端上传与文档中心导入共用该白名单；旧 Office 明确中文提示转换格式（§6.7） |
| `KB-P1-08` | 需求说明 06 与代码多处基线漂移（文档治理缺陷） | `docs/需求说明-06-AI知识库.md`：FR-10.1 写“按字符计量，不引入 tokenizer”；FR-9.9 把解析档位写为 `Basic/Enhanced/Vision`；FR-9.1/9.2 的四级阶梯顺序与“144 DPI 二次渲染”描述；对比 `AiOptions.cs`、`IndexDigest.cs:18-22`（`BasicRenderDpi=150`、`EnhancedRenderDpi=300` 用于抽取预算）、`PdfPageProcessor`（无二次渲染）与 `RegionOrderer` | 代码经历 TokenAware、模型词表资产、`ParseProfile`（`local/mineru/docling`）与 `OcrMode` 解耦、版面模型 `Order` 主脊改造后，需求文档未同步 | 后续开发/测试按过期需求验收，会把正确代码判为缺陷或要求回退；不同团队对“解析档位”和“OCR 档位”沟通歧义 | 实施 WP-6 时按 §14 对照表同步修订 FR-9/10/11/15/18/19/20 及降级矩阵；本文与需求基线口径保持一致（§14） |

### 4.3 P2 增强（评测驱动，默认不开启）

| 编号 | 名称与类型 | 现状与参考源码 | 目标设计 | 开启门槛 |
| --- | --- | --- | --- | --- |
| `KB-P2-01` | Embedding provider `usage` 校准与窗口预裁剪 | 参考 Ragflow `internal/ingestion/task/embedder.go`；本项目 `AiEmbeddingResult`（`IEmbeddingClient.cs`）当前只有 `(ModelKey, Dimension, Vectors)`，不含 `PromptTokens` | WP-1 阶段一次性给 `AiEmbeddingResult` 增加可选 `int? PromptTokens = null` 并解析 provider 返回值（P0 不改决策逻辑，避免二次改接口）；WP-7 阶段基于“provider 实际 token / 本地估算 token”滑动均值（EMA）校准有效输入窗口，超窗批次先按校准预算预裁剪再发送，减少整批 400 重试与阶梯重发成本 | 新增开关 `Ai:Rag:EmbeddingUsageCalibrationEnabled`（默认 `false`）；开启后在评测集上验证不降低 Recall@K 与 MRR、且 400 超窗重试次数显著下降 |
| `KB-P2-02` | RAPTOR / watershed 语义摘要树编译变体 | 参考 Ragflow `knowledge_compiler/tree/raptor.go`、`watershed.go`；本项目现有 `StructureTreeBuilder` 是标题/层级结构树，不是语义聚类树 | 在编译旁路新增可选变体（`tree_kind='raptor'`），复用源块已有有效向量（零额外 Embedding 调用，向量覆盖率过低则跳过并标记），watershed/层次聚类 + 默认 Chat 模型摘要（接入现有编译 LLM 缓存），参数与 prompt 版本进编译 digest | 开关 `Ai:Rag:Compile:RaptorEnabled`（默认 `false`）+ 单库灰度；不进 `search_knowledge` 主融合；必须复用现有评测链达到 FR-17.7 同口径收益闸门后才允许推荐默认开启 |
| `KB-P2-03` | 固定评测集与融合/召回参数基线实验 | 本项目已有评测服务与 FR-17.7 收益闸门（`MinMultiHopRatio=0.2`、`MinAnswerQualityLift=0.1`、`MinCitationAccuracy=0.6` 为图谱推荐默认开启阈值）；检索默认 `WeightedSum`、`VectorSimilarityWeight=0.3`、`CoarseTopK=512`、`RerankCandidateLimit=20` | 建立覆盖中文法规、双栏论文、扫描件、混合文字层、跨页表格、QA、邮件/EPUB 附件的标准评测集；给 `AiVectorMatch` 分数语义补充显式说明/类型标记；系统对比 WeightedSum vs RRF、权重档位、候选池与 Rerank 候选数对 Recall@5/10/20、MRR、nDCG、引用准确率、P95 延迟和 token 成本的影响 | 不预设“一定要改哪个默认值”；只有真实 Embedding + 真实 Rerank 环境评测报告达标并经人工审阅后才调整默认值，报告须留档，不以离线代理结论替代真实实测 |

---

## 5. 目标架构与工程边界总原则

### 5.1 分层与模块落位（严格遵守仓库硬约束）

本次所有改动均落在既有工程结构内，**不新增模块、不新增宿主、不新增测试工程**（避免 `TestSuiteManifestArchitectureTests` 与仓库地图同步负担），不改动 `modules/*` 的三段式结构。

| 改动内容 | 落位项目与目录 | 边界约束说明 |
| --- | --- | --- |
| 向量状态/降级常量、编译契约 DTO、扩展后的 `IEmbeddingCache`/`AiEmbeddingResult` | `backend/framework/MudAdmin.Api.Contracts/AI/` | 契约层不依赖 FreeSql 或任何适配器；超过 JS 安全整数的 ID 输出为字符串，序列化字段名遵循 camelCase |
| 向量计算、统一向量状态服务、`EffectiveChunkingSpec`、编译领域方法、编译 Command/Handler、端口接口 | `backend/modules/AIKnowledge/Core/`（`Application/...`、`Domain/`、`Application/Ports/`） | Core 只引用 `SharedKernel`、`Api.Contracts`、`Infrastructure.Abstractions` 与同模块 Core；**禁止新增对 `MudAdmin.Documents`、`Persistence.FreeSql` 或 `Hosting` 的项目引用** |
| FreeSql 实体映射与仓储实现 | `backend/modules/AIKnowledge/Core/Persistence/`（沿用现有映射文件组织） | 通过 `IEntityMappingContributor` 显式声明全部新字段与索引；**禁止在 `db/` 下新增任何非 Quartz SQL 文件** |
| 读模型查询（状态/健康/产物查询、分段读取投影） | `backend/modules/AIKnowledge/Core/ReadModels/` 及 `Persistence/` 查询实现 | Query Handler 只能在 `ReadModels` 命名空间；`Application` 命名空间禁止出现 `IQueryHandler` 与 FreeSql `ISelect` |
| 编译后台租约轮询派发器 | `backend/modules/AIKnowledge/Jobs/AiKnowledgeCompileDispatcher.cs` | `Jobs` 只引用同模块 `Core`（及现有 Hosting 抽象），**`Jobs` 内不得定义任何消息（Command/Query/Event）与 Handler** |
| PDF 栏归属、去重、护栏清洗、断词合并 | `backend/framework/MudAdmin.Documents/Extraction/Layout/`（及 PDF 装配处） | 在框架抽取层闭环，`AIKnowledge.Core` 只消费 `Api.Contracts.Documents` 中既有的抽取结果与诊断契约；若需向诊断契约增加计数/审计字段，加在 `Api.Contracts.Documents` 的不可变记录可选属性上 |
| 宿主组合根注册 | `hosts/MudAdmin.Api/Composition/ApiCompositionExtensions.cs`、`hosts/MudAdmin.Worker/Composition/WorkerCompositionExtensions.cs`、相关执行端 `Program.cs`/组合扩展 | 真实实现替换 Null 兜底用 `RemoveAll<T>()` 或 `Replace`，不重复注册同服务类型描述符；单例不得解析 Scoped 服务 |
| 横切硬约束 | 全局适用 | 时间一律 `TimeProvider.GetUtcNow().UtcDateTime`；JSON 用 `JsonDefaults.Web/Storage/LocalFile` 或注入的 `MudAdminJsonOptions`；日志只用 `[LoggerMessage]` 源生成 + `partial` 宿主类 + 内置 `private static partial class Log`；出站经 `OutboundPolicyGuard`；自定义指标/ActivitySource 名称集中登记到 `SharedKernel/Diagnostics/TelemetryNames.cs` |

### 5.2 一步到位重构的清理红线

实施过程中**不得**留下以下过渡产物，评审 diff 时发现即打回：

1. 不得保留 `AiKnowledgeCompileRequestChannel` 类、其 DI 单例注册，或新旧队列双写逻辑。
2. 不得保留 `EmbedTextsAsync` 旧签名重载、`IEmbeddingCache` 旧接口默认桥接方法；调用方全部一次性改到新签名。
3. 不得保留 `ChunkCoordinateStrict` 配置属性、配置文件键、manifest 项或 `if (options.ChunkCoordinateStrict)` 分支。
4. 不得保留 `AiKnowledgeCompileState.Digest` 与 `ArtifactDigest` 双字段并存；列直接改为 `artifact_digest` 语义。
5. 不得写 `if (旧格式向量字节/旧状态值) { 兼容转换 }` 的兼容分支；新列由代码在写入时保证非空与闭合集合取值。
6. 所有业务表 DDL 变更只改实体类 + `EntityMappings` / `IEntityMappingContributor`，开发/测试数据库直接重建（见 §12）。

---

## 6. 详细子系统设计

### 6.1 改造后核心数据流总览

```text
【上传 / 文档中心导入】
  → 统一文档格式能力源校验（AllowedExtensions）→ 前置拒绝不支持格式并给中文提示
  → 文档入库 / 触发索引

【索引主链（进程内 / Worker）】
  租约抢占(IndexLeaseCoordinator)
  → 解析模型 / TokenizerAssetId / EffectiveChunkingSpec（唯一分块参数源）
  → 文档抽取（PdfPageProcessor 单次光栅 → OCR/文字层判定 → 栏归属 → RegionOrderer 栏内保序
               → 护栏清洗与审计 → 文本规范化/断词合并 → 输出 fullText 与 sections）
  → 计算 IndexDigest（序列化 EffectiveChunkingSpec 投影，DigestSchemaVersion=7）
  → 若 digest 命中：直接复用上一代有效向量，仅补齐上一代缺向量块
    若未命中：分块（产出 TextChunk + ContentKind）→ 坐标契约恒校验 → 增强 → 统一 IndexVectorComputationService
  → EnsureBuiltInCapacity（按实际向量化可见块数，不含隐藏父行）
  → IndexVectorPublisher 发布（同事务/同流程 upsert 编译 Pending 意图行，记录 TargetIndexGeneration）
  → 外部向量目标：outbox 只装载 vector_status 为有效且 vector_dimension 匹配的向量记录

【知识编译旁路（DB 唯一任务事实源）】
  入队方（索引发布流程 / 管理端 RecompileAiKnowledgeCompileCommand[ITransactionalCommand]）
  → 原子 upsert ai_knowledge_compile_state（RequestedSeq 自增，合并而非丢弃）
  → 本地可选发出“容量 1 唤醒信号”（仅降低延迟，不是任务载体）

  各执行端 AiKnowledgeCompileDispatcher（AiWorker / Worker / 显式开启 DispatchEnabled 的宿主）
  → 被唤醒或按 PollIntervalSeconds（默认 2s）到期
  → 候选查询 + 条件 UPDATE CAS 抢占（写 RunToken、LeaseOwner、LeaseUntil、StartedRunSeq、RunningForce）
  → 加载指定 (DocumentId, IndexGeneration) 的可见分段 → 计算编译 digest → 判断快速复用
  → 执行 tree / page_index / wiki / claims / graph / ontology（及可选 raptor 变体），期间定期心跳续租
  → 发送 CompleteAiKnowledgeCompileCommand[ITransactionalCommand]
       事务内第一步：UPDATE ... WHERE run_token=@runToken AND status='compiling'（同时递增 Version）
       affected==0 → 抛冲突异常使事务回滚（绝不执行删插）
       affected==1 → 删旧产物、插新产物、按 RequestedSeq 是否仍等于 StartedRunSeq 决定 Ready 或继续 Pending
```

### 6.2 向量计算、缓存与缺向量治理（对应 `KB-P0-01` ~ `KB-P0-05`）

#### 6.2.1 每块向量结果与状态模型

新增领域/应用值对象（建议放 `Core/Application/Indexing/Models/` 或 `Stages/` 邻近文件）：

```csharp
// 闭合常量字符串，长度均 <= 32，避免触发列宽截断
public static class AiKnowledgeChunkVectorStatus
{
    public const string Embedded = "embedded";                           // 完整输入嵌入成功（或完整输入缓存命中）
    public const string TruncatedEmbedded = "truncated_embedded";         // 阶梯裁剪后嵌入成功（含缓存命中还原）
    public const string SkippedBlocksBudget = "skipped_blocks_budget";   // 块数预算未派发
    public const string SkippedDurationBudget = "skipped_duration_budget"; // 时长预算耗尽未派发
    public const string FailedWindow = "failed_window";                   // 阶梯到地板仍被上游拒收
    public const string NotApplicableHidden = "not_applicable_hidden";    // 隐藏父行（不参与向量）
}

public sealed record ChunkVectorOutcome(
    int ChunkIndex,                       // 与输入文本数组下标一致
    ReadOnlyMemory<float> Vector,         // 无有效向量时固定 ReadOnlyMemory<float>.Empty
    string Status,                        // AiKnowledgeChunkVectorStatus 常量
    string? ReasonCode,                   // 闭合原因码：blocks_budget / duration_budget / window_exhausted 等，<=32 字符
    int? EffectiveTokens,                 // 实际送入模型的 token 数（可估算/校准）
    bool IsTruncated)                     // 是否经过裁剪
{
    public bool HasVector => !Vector.IsEmpty
        && (Status == AiKnowledgeChunkVectorStatus.Embedded || Status == AiKnowledgeChunkVectorStatus.TruncatedEmbedded);
}
```

在 `AiKnowledgeChunk` 实体与 `AiKnowledgeEntityMappings` 中新增四列（详见 §7.1）：

- `ContentKind` → `content_kind`（`string(16)`，非空，见 §6.4）。
- `VectorStatus` → `vector_status`（`string(24)`，非空，隐藏父行固定 `not_applicable_hidden`；正文块初值或失败时按状态写入，不依赖“空字节猜状态”）。
- `VectorReasonCode` → `vector_reason_code`（`string(32)`，可空；例如 `blocks_budget`、`duration_budget`、`window_exhausted`）。
- `VectorDimension` → `vector_dimension`（`int`，非空，默认 `0`；有有效向量时写 `model.Dimension`，无向量写 `0`）。

**产品语义契约（明确写死）**：

1. `VectorStatus` 为 `embedded` 或 `truncated_embedded` 且 `VectorDimension` 等于目标集合维度的行，才叫“有效向量块”。
2. 缺向量块不丢弃正文、标题、页码与坐标，照常参与：
   - 数据库关键词检索（当库配置了关键词通道且 `HybridSearchEnabled` 允许时）；
   - 精确查找（`grep_chunks` 等工具）、人工校对、结构树与编译旁路（编译使用可见正文分段，不依赖向量存在）。
3. 缺向量块**不进入**向量库 upsert 记录，也**不参与**向量余弦扫描。
   - 在内置向量库 / 关键词+向量混合模式下：该块仍可通过关键词通道被召回（走既有融合公式，向量通道贡献为 0）。
   - 在纯外部向量库且该库/策略无可用关键词通道时：该块不会被语义向量召回，但仍保留在关系库供精确查找与浏览；文档诊断与前端详情必须显著展示“向量覆盖率 X%（缺向量 N 块）”及原因分布，不得伪装成 100% 已向量化。
4. 文档级 `IndexDigest` 与“向量完整度”解耦：digest 描述的是内容/分块/增强/模型身份；向量是否齐全由块级 `VectorStatus` 表达，避免把临时预算耗尽固化进内容身份（见 §6.2.5 复用规则）。

#### 6.2.2 缓存键与模型输入彻底分离（修 `KB-P0-01`、`KB-P0-02`）

改造 `backend/framework/MudAdmin.Api.Contracts/AI/IEmbeddingCache.cs`（一步到位改接口，不留旧重载）：

```csharp
public sealed record CachedEmbedding(
    ReadOnlyMemory<float> Vector,
    int EffectiveTokens,
    bool Truncated);

public interface IEmbeddingCache
{
    Task<IReadOnlyDictionary<string, CachedEmbedding>> GetManyAsync(
        string modelKey, IReadOnlyList<string> cacheKeys, CancellationToken ct = default);

    Task SetManyAsync(
        string modelKey, IReadOnlyDictionary<string, CachedEmbedding> vectors, CancellationToken ct = default);
}
```

- 用 Grep 找出 `IEmbeddingCache` 的**全部**实现类（含 Redis 实现、内存实现、Null 兜底或测试 Fake），同步改方法签名与值序列化；序列化用 `JsonDefaults.Storage`（若是二进制 float 编码实现则同步存 `effectiveTokens` 与 `truncated` 元数据，或编码为固定小信封格式）。
- 新增内部静态工厂 `EmbeddingCacheKeyFactory`（放 `Core/Application/Indexing/`）：
  - 普通输入：`Key(modelKey, tokenizerAssetId, actualInputText)` = `"emb2:" + SHA256_HEX("mud-emb-v2|" + modelKey + "|" + (tokenizerAssetId ?? "") + "|" + actualInputText)`。
  - 文件名输入：`FileNameKey(modelKey, tokenizerAssetId, fileName)` = `"emb2fn:" + SHA256_HEX("mud-emb-filename-v2|" + modelKey + "|" + (tokenizerAssetId ?? "") + "|" + fileName)`。
  - 键中嵌入 `"mud-emb-v2"` / `"mud-emb-filename-v2"` 版本命名空间：即便部署时不清 Redis，旧格式键（含旧的 `__mud_filename__:` 键和旧的原文键污染数据）也**永不命中**，靠 TTL 自然过期或上线时统一清理。
- `IndexEmbeddingService` 内部核心方法签名改为同时接收 `cacheKeys` 与 `inputTexts`（等长且按下标一一对应）：
  - 普通块调用：`inputTexts[i]` 为实际准备送入模型的文本，`cacheKeys[i]` 为按该文本算出的哈希键。
  - **完整输入路径**：只有 `Embedded`（完整输入未裁剪）结果才允许按原文 `cacheKey` 写缓存；若阶梯裁剪后成功，得到 `TruncatedEmbedded`：
    - 选项 A（推荐）：裁剪结果**只按裁剪后候选文本 `candidate` 的哈希键**写缓存（`EffectiveTokens=实际 token, Truncated=true`），原文键**不写**；这样下次遇到完全相同的原文仍会走正常窗口检查/阶梯，不会误以为完整原文只有这么点内容。同时本次请求内该块状态为 `TruncatedEmbedded` 并正常产生降级注记。
    - 若后续（`KB-P2-01`）启用超窗前预裁剪，则一开始就把 `inputTexts[i]` 设为预裁剪后的文本，缓存键也直接按这个预裁剪文本生成——同样满足“键与模型实际输入严格一致”的不变量。
  - **批次缓存写入时机**：把现在“整个循环结束后一次性 `SetManyAsync`”（`IndexEmbeddingService.cs:262-276`）改为**每完成一批（或每 N 批）落一次缓存**。长文档跑到一半进程崩溃时，已完成的批次缓存不丢，重跑能直接命中，减少重复调用费用；缓存写失败仍按现有规则记 Debug 日志、不阻断索引。
  - **文件名嵌入**：`inputTexts` 固定传 `[fileName]`（真实文件名原串，不加任何前缀）；缓存查询与写入使用 `cacheKeys = [EmbeddingCacheKeyFactory.FileNameKey(...)]`。测试用 Fake `IEmbeddingClient` 捕获 `inputs`，断言收到的是纯文件名。
- **检索侧同步改造（评审补充，必须与索引侧同批完成）**：`Application/Retrieval/Stages/QueryEmbeddingService.cs` 同为 `IEmbeddingCache` 消费者（已核实：`EmbedQueriesAsync` 直接以 `queries` 原文读写缓存）。接口签名变更后必须一并改造：查询输入统一改用 `EmbeddingCacheKeyFactory.Key(modelKey, tokenizerAssetId, query)` 生成缓存键，缓存值改用 `CachedEmbedding`。查询路径不走窗口阶梯、无裁剪语义，命中即按完整输入处理；但键的哈希口径必须与索引侧完全一致，避免出现两套键空间与两套截断语义。仅改 `IndexEmbeddingService` 而漏改检索侧视为未完成。

#### 6.2.3 `ApplyFileNameWeightAsync` 改造（修 `KB-P0-03` 加权引爆）

- 签名改为接收与返回 `IReadOnlyList<ChunkVectorOutcome>`（或 `IReadOnlyList<ReadOnlyMemory<float>>` 配一个并行有效掩码，推荐直接用 `ChunkVectorOutcome`，信息完整）。
- 先检查 `weight > 0` 且存在至少一个 `HasVector == true` 的块；若无有效向量块，直接原样返回，不浪费一次文件名 Embedding 调用。
- 文件名向量通过上述新缓存/输入分离逻辑获取；若文件名向量本身嵌入失败（空或维度不符），按现有降级处理：返回未加权的 `contentVectors` 并输出一条结构化降级原因 `filename_embedding_unavailable`（计入文档降级诊断），**不抛异常**。
- 循环合并时：
  - `!item.HasVector`：原样保留该项（`Vector` 仍为空，`Status`/`ReasonCode` 不变，如 `skipped_blocks_budget`），绝不抛 `ServiceException`。
  - `item.HasVector`：校验 `content.Length == dimension`（若有效状态下长度仍不符说明上游或数据损坏，抛异常合理），按原公式 `weight * title[d] + (1 - weight) * content[d]` 计算；保留原 `Status` 与 `IsTruncated`（加权不改变该块是否被裁剪的事实）。
- 余弦相似度对向量正尺度不变，因此线性融合后范数变化不影响余弦检索公式，无需额外强制归一化。

#### 6.2.4 下游向量读取与上传过滤（修 `KB-P0-03` 检索/outbox 引爆）

1. **`BuiltInVectorStore.SearchAsync`（`Persistence/VectorStores/BuiltInVectorStore.cs`）**
   - 在游标分页查询的 `Where` 中直接叠加：
     `(chunk.VectorStatus == AiKnowledgeChunkVectorStatus.Embedded || chunk.VectorStatus == AiKnowledgeChunkVectorStatus.TruncatedEmbedded) && chunk.VectorDimension == expectedDimension`
     （其中 `expectedDimension = query.Length`，C# 局部变量捕获由 FreeSql 参数化）。
   - 保留进程内 `vector.Length == expectedLengthBytes` 防御检查，但**行为从“抛异常中断整个扫描”改为“跳过该行并计防御性告警指标/日志（Debug/Warning 节流）”**：即使运维手工改库造成脏字节，也不会让该知识库向量检索永久报错。
   - 效果：缺向量块根本不会被 SQL 扫描出来，`LastScanChunkCount` 与实际候选量更真实，游标扫描也不再做无用功。
2. **外部向量上传 `AiKnowledgeVectorOutboxWriter.LoadVectorRecordsAsync`**
   - SQL `Where` 叠加同样的有效 `VectorStatus` 与 `VectorDimension == target.Dimension` 条件（`target.Dimension` 来自目标快照）。
   - 只投影构造 `AiVectorRecord` 所需列（`Id, KnowledgeId, DocumentId, IndexGeneration, Vector`），**不再 `ToListAsync` 拉取整行实体**（避免把 `Content`、`Questions`、`MetaFieldsJson`、`EmbeddingInputJson` 等大文本字段全部读进内存）。
   - 转换后用 `AiVectorCodec.Validate(vector, target.Dimension)` 做防御性断言（理论不会失败；若失败说明落库字节损坏，抛出明确业务异常让 outbox 记录可定位的错误，而不是发给远端得到模糊 400）。
   - 外部库缺向量块的清理：因为该块从未被 upsert 成功过（或上一轮旧尝试写过、这一轮缺向量），其清理完全交给下方墓碑/代次取代机制；若同一目标内重试从“有向量”变成“无向量”（极少见，因重试预算只增不减且索引换代会换目标），删除墓碑的 ID 全集兜底见下。
3. **删除墓碑 ID `AiKnowledgeVectorOutboxWriter.LoadVectorIdsAsync`（必须解耦）**
   - **禁止**继续复用 `LoadVectorRecordsAsync`。
   - 改为直接 SQL 投影查询：目标 `(VectorTargetId == target.TargetId && IndexGeneration == target.Generation && IsVisible)` 的全部 `chunk.Id`，在内存按既有规则 `$"{target.TargetId}:{chunkId}"` 生成 ID 字符串。
   - 这样既不读取/反序列化任何向量字节（顺带修掉当前为了取 ID 把全库向量 `Cast` 成 `float[]` 再 `ToArray` 的明显性能浪费），又保证“历史上曾写入远端的任何块 ID 都在墓碑集合里”，缺向量块不会漏清。

#### 6.2.5 统一 `IndexVectorComputationService` 与三路径收敛（修 `KB-P0-04`、`KB-P0-05`）

新建 `Core/Application/Indexing/Stages/IndexVectorComputationService.cs`，作为普通索引、digest 复用补齐、OCR 校对发布**唯一**的向量编排入口：

```csharp
public sealed record IndexVectorRequest(
    AiModelCatalogItem Model,
    string ModelKey,
    string FileName,
    int BatchSize,
    EmbeddingBudget? Budget,
    AiUsageContext Usage,
    IReadOnlyList<ChunkVectorInput> Inputs); // 每项含向量输入文本（AiChunkVectorText.Resolve 结果）、是否需句向量等

public sealed record IndexVectorResult(
    IReadOnlyList<ChunkVectorOutcome> Items,       // 长度与 Inputs 一致；隐藏父行不在此列表（调用方按 IsVisible 映射）
    IReadOnlyDictionary<string, int> DegradedByReason, // 闭合原因码 -> 影响块数
    string? DegradedSummaryText);                  // 兼容现有 EnhanceNote/DegradedReasons 展示的中文汇总
```

统一规则：

- 向量输入文本仍用 `IndexChunkBuilder.ResolveVectorTexts` / `AiChunkVectorText.Resolve(content, keywords, summary)`，确保与落库 `EmbeddingInputJson` 完全一致（`IndexChunkBuilder` 负责把同一份输入序列化到 `EmbeddingInputJson`，禁止服务内部另拼一套字段）。
- 句向量（语义切块用）与普通块向量若共用同一文档预算，需在 `IndexVectorComputationService` 或调用前由同一预算协调器扣减已消耗块数/时长，避免句向量和块向量各自领一份全额 `EmbedBudgetBlocksPerDocument` 导致总预算翻倍。若句向量继续独立先行计算，必须在注释和需求中写明预算作用域；**推荐把块向量预算明确定义为“正文向量派发预算”，句向量单独按语义块实际数量有界计算但同样接入降级注记与指标**，并在方案测试中固定该口径。**评审定稿口径**：句向量与块向量共享同一文档级 `EmbeddingBudget` 协调器（块数按已派发文本条数、时长按累计耗时统一扣减），不允许两者各领一份全额预算；若实现上句向量确需先行计算，其消耗必须在块向量派发前从同一预算中预扣，并计入 `IndexVectorResult.DegradedByReason`。
- 所有 `onDegraded` 回调不再拼散乱长字符串直接塞文档字段，而是回调结构化原因码与计数：`Collect(string reasonCode, int affectedCount, string detailText)`；最终由 `IndexVectorComputationService` 生成：
  1. 写入每个块 `vector_status` / `vector_reason_code`；
  2. 聚合出文档 `DegradedReasons` 中文摘要（如 `嵌入块数预算耗尽：120 块未向量化（降级为关键词检索）；3 块超窗阶梯裁剪成功`），保持与既有运维展示兼容。
- **普通索引路径**（`AiKnowledgeIndexingPipeline` 非复用分支）与 **OCR 校对路径**（`AiKnowledgeOcrProofreadIndexer`）都改调该服务；校对路径原有的 `onDegraded` 缺失问题随之消失，两条路径对相同输入、相同预算产出完全相同的每块状态与诊断。
- **digest 复用路径（`ReuseChunksAsync`）新规则**：
  1. 加载上一代分段（含 `Vector`、`VectorStatus`、`VectorDimension`、`EmbeddingInputJson` 等）。
  2. 对上一代 `HasVector` 等价条件成立的可见块（状态为 `embedded`/`truncated_embedded` 且字节长度等于 `dimension * 4`）：**直接复用 `chunk.Vector` 字节，不调用 `EmbedTextsAsync`，不调用 `ApplyFileNameWeightAsync`**。理由：`IndexDigest` 已包含 `EmbeddingModelKey`、`TokenizerAssetId`、`FileNameEmbdWeight`、`EmbeddingInputContractVersion` 与全部影响向量输入文本的 spec 字段（收敛后严格成立），因此上一代向量与本次目标向量逐字节一致。
  3. 对上一代缺向量的可见块（或状态有效但字节长度异常的异常块）：本次以独立补齐预算（使用当前文档 `embeddingBudget`，不再被无关块占用，因为只派发缺向量块）调 `IndexVectorComputationService` 补齐；补齐后正常计算文件名权重（注意：如果文件名权重只加在部分块上会导致向量空间不一致，所以**补齐块计算时按“补齐块内容向量”与“本次重新获取的同一文件名向量”加权**，与上一代已加权向量的公式相同：`w*title + (1-w)*content`；只要模型与 `FileNameEmbdWeight` 在 digest 内未变，两次独立计算的标题向量来自同一缓存键，完全相等，空间一致）。
  4. 容量检查 `EnsureBuiltInCapacity` 仍在复用前按当前有效可见块数执行；发布时把补齐后的块级状态一并落库，文档 `DegradedReasons` 按本次实际最终向量状态重新汇总（不残留上一代已解决的历史错误文案）。

### 6.3 知识编译持久化任务队列、租约与原子发布（对应 `KB-P0-06` ~ `KB-P0-08`）

#### 6.3.1 单表承载“任务意图 + 执行租约 + 最近生效产物”事实

不新建第二套任务表与状态表做双写，直接扩展 `ai_knowledge_compile_state`（每 `(knowledge_id, document_id)` 一行，保留唯一索引 `uk_ai_knowledge_compile_state_doc`）。字段分四组，职责清晰：

1. **请求/排队事实（调度器关心）**
   - `RequestedSeq`（`long`）：每次入队意图原子 `+1`，单调递增，是“目标代次”的 fencing 序号。
   - `RequestedForce`（`bool`）：排队意图里是否要求忽略 digest 强制重算。
   - `Priority`（`int`）：手动重编/force 优先级高于索引自动入队（例如手动 10、自动 0），调度按 `Priority DESC, UpdateTime ASC, Id ASC` 领取。
   - `TargetIndexGeneration`（`int`）：入队时文档期望编译的索引代次。
   - `NextRetryAtUtc`（`DateTime?`，UTC）：下次允许被领取的时间（退避用）。
   - `AttemptCount`（`int`）：当前目标已连续尝试的次数（每次成功 `Claim` 递增，进入新一轮 `RequestedSeq` 时重置为 0，成功后保留展示最近一次执行尝试数）。
2. **执行租约与 fencing（执行器与存储共同校验）**
   - `RunToken`（`string(32)`，可空）：每次抢占生成的新 GUID（`Guid.NewGuid().ToString("N")`）。
   - `LeaseOwner`（`string(64)`，可空）：宿主实例标识（如 `"{HostName}:{ProcessId}"` 或现有实例 ID 服务值）。
   - `LeaseUntil`（`DateTime?`，UTC）：租约到期时间；默认租约 300s，每 `LeaseSeconds/3` 心跳续期一次。
   - `HeartbeatAtUtc`（`DateTime?`，UTC）：最近一次心跳时间，运维排障可见。
   - `StartedRunSeq`（`long`）：本次执行开始时的 `RequestedSeq` 快照。
   - `RunningForce`（`bool`）：本次执行是否带 force；抢占时把 `RequestedForce` 拷入 `RunningForce` 并将排队侧 `RequestedForce` 清 `false`。
3. **状态与重试控制**
   - `Status`（`string(16)`）：沿用 `AiKnowledgeCompileStatus` 闭合值 `pending` / `compiling` / `ready` / `failed` / `skipped`，但语义精确化：
     - `pending`：**任务意图已持久化在库、等待被领取**（不再只是“一行空状态”）。
     - `compiling`：当前有持有未过期租约的执行者（或租约刚过期待回收，此时健康视图同时显示 `leaseUntil` 供判断）。
     - `ready`：最近一次任务目标已完成，即 `CompletedSeq == RequestedSeq`（若执行期间又有新入队导致 `CompletedSeq < RequestedSeq`，状态绝不写 `ready`，而是保持/回到 `pending`）。
     - `failed`：本次目标尝试达到 `MaxAttempts` 或遇到不可重试业务错误（如无可见分段 `parse_empty`）；人工重编或下一次新目标入队会重新转 `pending`。
     - `skipped`：编译被跳过（如有效编译开关关闭 `compile_disabled`）；重新开启开关或手动 `force` 入队可转为 `pending`。
   - `AttemptCount` 在**每次抢占成功时 `+1`**（进程崩溃导致租约过期被重领同样消耗一次尝试，避免无限崩溃循环）；若 `AttemptCount >= MaxAttempts`（默认 5）仍失败，则落 `failed` 并写错误码 `retry_exhausted`（18 字符，< 32），`NextRetryAtUtc = null`。可重试异常（上游 5xx、超时、网络瞬断）写 `NextRetryAtUtc = now + min(MaxRetryDelay, BaseDelay * 2^(attempt-1)) + jitter`，并把 `Status` 置回 `pending`（使调度器直接按 `Status == pending` 领取，无需再查 failed 重试分支！）。
   - 不可重试错误码维持现有 `AiKnowledgeCompileErrorCodes` 分类（如 `parse_empty`、`model_unavailable` 视是否配置错误而定——模型暂不可用可按退避重试，空内容 `parse_empty` 直接 `failed` 不重试）。
4. **最近已生效产物事实（读取侧关心）**
   - `ArtifactDigest`（列名 `artifact_digest`，由原 `digest` 改名改义，`string(64)` 可空）：当前产物表内实际数据对应的编译 digest。
   - `CompletedSeq`（`long`）：产物对应的 `RequestedSeq`。
   - `ArtifactIndexGeneration`（`int`）：产物输入分段对应的文档 `IndexGeneration`。
   - `ArtifactCountsJson`：保留现有产物计数。
   - `Stage` / `ErrorCode` / `ErrorMessage` / `StartedAtUtc` / `FinishedAtUtc`：保留；`Stage` 是当前/最近一次执行阶段，`ErrorCode`/`ErrorMessage` 记录最近一次执行失败或跳过原因。

**健康视图如何同时表达“旧产物可用”和“新目标未完成”**：

- `artifactAvailable`（bool）：`ArtifactDigest != null && CompletedSeq > 0`（产物表里有本代已发布成果；若有跨代残留，读取时还要结合 `ArtifactIndexGeneration` 与文档当前代次判断展示）。
- `targetReady`（bool，后端算好直接给前端）：`Status == ready && CompletedSeq == RequestedSeq && ArtifactIndexGeneration == document.IndexGeneration && ArtifactIndexGeneration == TargetIndexGeneration`。当文档重新索引换代后，即便旧产物还在表里，只要 `ArtifactIndexGeneration != document.IndexGeneration`，`targetReady` 就是 `false`——导航/工具侧按既有 `not_compiled`/回退逻辑处理，绝不把过期产物当最新产物用（与需求 06 FR-19/结构化来源的“重编完成前回退文本检索、不做双读”原则一致）。

#### 6.3.2 原子入队与合并策略（替代 `DropOldest` 和 `EnqueueAsync`）

在 `IAiKnowledgeCompileStore` 新增入队方法 `RequestAsync(CompileEnqueueIntent intent, CancellationToken ct)`（纯存储操作，由外层事务或单语句原子性保障）：

- `CompileEnqueueIntent(long KnowledgeId, long DocumentId, int TargetIndexGeneration, bool Force, int Priority, string Source)`（`Source` 仅用于内部判断优先级或日志，如 `"index"` / `"manual"`，不落库也可）。
- 执行逻辑：
  1. 查现有行（按 `KnowledgeId + DocumentId`，含 `DelFlag == "0"`）。
  2. 若不存在：`INSERT` 新行，`Status = pending`，`RequestedSeq = 1`，`CompletedSeq = 0`，`TargetIndexGeneration = intent.TargetIndexGeneration`，`RequestedForce = intent.Force`，`Priority = intent.Priority`，`NextRetryAtUtc = now`。并发撞唯一索引 `uk_ai_knowledge_compile_state_doc` 时捕获唯一冲突异常并转入步骤 3（与现有 `TryBeginAsync` 撞唯一索引回落模式一致，但**只捕获唯一约束冲突**，不要像现在 `TryBeginAsync` line 72 `catch (Exception ex) when (ex is not OperationCanceledException)` 那样把数据库连接断开等非唯一冲突也吞进去再查一次掩盖根因——顺手收窄为数据库唯一冲突判定或 FreeSql 的冲突语义处理）。
  3. 若已存在：执行**单条原子 UPDATE**（避免读-改-写在两个并发重编间丢 `RequestedSeq` 增量）：
     - `RequestedSeq = a.RequestedSeq + 1`
     - `RequestedForce = a.RequestedForce || intent.Force`（布尔 OR 用 FreeSql 表达式或 SQL 位运算；若跨方言布尔 OR 翻译不便，则用“读取时 `Version` CAS 重试最多 3 次 + 更新时 `.Set` 显式表达式 `a.RequestedSeq + 1`”保证序号绝不丢增量，CAS 失败重读重算即可）
     - `TargetIndexGeneration = intent.TargetIndexGeneration`（若新旧目标代次不同，取最新文档代次 `max(旧值, 新值)` 或直接用文档当前最新 `IndexGeneration`——入队前已校验文档存在且为 `Ready`，直接以入队时文档当前 `IndexGeneration` 为准）
     - `Priority = Math.Max(现有Priority, intent.Priority)`（用条件 CASE 或先读后写 CAS；推荐“读取 + CAS 更新 + 冲突重试（上限 5 次）”模式，代码可读性最好且 `RequestedSeq` 每次重试基于最新行加 1 不会重复/倒退）
     - `NextRetryAtUtc = now`、`AttemptCount = 0`、`ErrorCode = null`、`ErrorMessage = null`（清空上次失败展示，让用户知道新请求已受理）
     - 若当前 `Status == compiling` 且 `LeaseUntil > now`：**保持 `Status = compiling` 与现有 `RunToken` 不变**（不打断正在跑的任务，只是告诉它完成后还有新目标）；其他状态一律改为 `Status = pending`（包括 `ready`/`failed`/`skipped`）。
  4. 入队方写入后发出“本地唤醒 hint”（见 §6.3.4），立即返回持久化结果（新建还是合并进既有未完成行）：
     - 新建或把非活跃行转为 `pending`：计入 `AcceptedCount`。
     - 合并进已在排队（`pending`）的行：计入 `CoalescedCount`（告诉前端“合并了 M 篇已在排队的请求”）；合并进正在 `compiling` 的行也计入 `CoalescedCount`（语义为“已登记后续重跑目标”）。

**调用方接入点（全部改为写库）**：

1. **管理端手动重编**（`POST /ai/knowledge/{id}/recompile`、`POST /ai/knowledge/{id}/documents/{documentId}/recompile`）：
   - `AiKnowledgeController` 不再直接调 `compiler.RecompileAsync`，改为 `mediator.Send(new RecompileAiKnowledgeCompileCommand(id, documentId, force, ct), ct)`。
   - 新建 `RecompileAiKnowledgeCompileCommand : ITransactionalCommand`，`sealed record` 主构造函数，放 `Core/Application/Commands/`；Handler 也在 `Core/Application/Commands/`。
   - Handler 内：先校验资源编辑权限（`accessGuard.EnsureAsync(knowledgeId, AiKnowledgeResourceAccess.EditBit, ct)`，与原 `RecompileAsync` 一致）→ 校验知识库存在、`CompileEnabled` 有效开启（关闭时返回 `Accepted=false, Status="disabled"`，不入库）→ 单文档校验归属与文档存在（原校验逻辑保留）→ 对 `Ready` 文档逐个 `RequestAsync`。
   - **幂等与批量性能**：整库重编时避免逐行几十次往返查询；`RequestAsync` 内部批量查出现有行（`documentIds.Contains(a.DocumentId)`），再按“新行批量 Insert + 已存在行分批 Update（每批 200 条）”执行，全部在 `ITransactionalCommand` 事务内提交。对于整库上千篇文档，分批 200 条 Upsert 耗时在百毫秒级，完全可接受。
   - 注意：文档当前 `Status != Ready`（例如正在重索引或失败）的文档，手动重编是否接受？保持原口径只处理 `ListReadyDocumentIdsAsync` 的就绪文档；单文档非就绪时返回明确提示或 `Accepted=false` 业务失败（建议沿用现有 `ListReadyDocumentIdsAsync` 只选 `Ready` 的逻辑，返回消息说明跳过未就绪数量，不改动用户既有预期）。
2. **索引完成自动编译**（`IndexCompileStage` / `AiKnowledgeIndexer` 完成流程）：
   - 去掉对 `AiKnowledgeCompileRequestChannel` 的注入与 `EnqueueAsync` 调用，改调 `IAiKnowledgeCompileStore.RequestAsync`。
   - 只有 `CompileEnabled` 有效开启时才写 `Pending` 意图；库级关闭时若存在该文档旧的未终结编译任务，执行器领取时也会因 `CompileEnabled=false` 走 `SkipAsync` 标 `skipped`，不会执行昂贵 LLM 抽取。
   - **与索引发布的一致性**：最佳做法是在索引发布本地事务（或发布成功后的同事务存储方法）中一并 `RequestAsync` 写入编译意图，这样“新索引代次发布成功”与“该代次的编译目标已持久化”原子生效，即使进程在发布后立刻崩溃也不会丢编译意图。实施时先核对 `IndexVectorPublisher` / 索引完成命令的事务边界：
     - 若 `IndexCompileStage` 已在发布提交后运行，则在 `RequestAsync` 之外增加**对账扫描兜底**（见下），保证最终一致。
   - **周期对账兜底（防任何漏投与旧库配置开启后未触发）**：在 `AiKnowledgeCompileDispatcher` 每 N 个轮询周期（默认每 30s，可写死常量或复用轮询间隔倍数）执行一次轻量对账：查出库内 `CompileEnabled` 有效开启且 `Status == Ready` 的文档中，不存在编译行或 `compile_state.ArtifactIndexGeneration != document.IndexGeneration` 且 `compile_state.Status` 不在 `(pending, compiling)` 且 `TargetIndexGeneration != document.IndexGeneration` 的文档（限制每轮最多补偿 200 篇，避免大库首次开启编译时一次 SQL 锁表），调用 `RequestAsync`（`Source="reconcile"`）补登记。这样即便漏了某个入口或管理员直接改库开启编译，也能自愈。

#### 6.3.3 租约领取、心跳、重领与超时（跨数据库方言友好）

不使用特定数据库才支持的 `SELECT ... FOR UPDATE SKIP LOCKED` 语法，统一用**“小批量候选查询 + 条件 UPDATE 乐观 CAS”**，兼容 MySQL / PostgreSQL / SQLite / SQL Server / Oracle：

- `ClaimNextAsync(ownerId, leaseDuration, nowUtc, ct)`：
  1. 查询最多 16 个候选（`ToListAsync` 只投影 `Id` 与 `Version`）：
     - 分支 A（新任务）：`Status == pending && (NextRetryAtUtc == null || NextRetryAtUtc <= now)`，排除 `KnowledgeId` 编译已关闭的行可在 Executor 内二次检查后 `Skip`。
     - 分支 B（崩溃/失联租约回收）：`Status == compiling && LeaseUntil != null && LeaseUntil <= now`。注意：`AttemptCount` 若已达 `MaxAttempts` 的过期租约行，重领时直接 CAS 转 `failed`（错误码 `lease_expired` 或保留最近错误），不再无限重领。
     - 按 `Priority DESC, UpdateTime ASC, Id ASC` 排序取 Top 16。
  2. 逐个候选执行条件 `UPDATE`：
     `SET Status='compiling', RunToken=@newToken, LeaseOwner=@ownerId, LeaseUntil=@leaseUntil, HeartbeatAtUtc=@now, StartedRunSeq=RequestedSeq, RunningForce=RequestedForce, RequestedForce=false, AttemptCount=AttemptCount+1, StartedAtUtc=@now, FinishedAtUtc=null, Stage=null, Version=Version+1, UpdateTime=@now`
     `WHERE Id=@id AND Version=@expectedVersion AND DelFlag='0' AND ((Status='pending' AND (NextRetryAtUtc IS NULL OR NextRetryAtUtc<=@now)) OR (Status='compiling' AND LeaseUntil<=@now))`
     - `affected == 1`：领取成功！**领取完成后立即回读一次该行**（或返回结构化快照），拿到真实的 `AttemptCount`、`StartedRunSeq`、`RunToken`、`RunningForce` 供 Executor 使用。
     - `affected == 0`：被别的实例抢走或状态已变，尝试下一个候选；全部失败则本轮结束，等待下次唤醒/轮询。
- **心跳续租**（`RenewLeaseAsync(knowledgeId, documentId, runToken, ownerId, newLeaseUntil, nowUtc)`）：
  - 后台计时循环（每 `LeaseSeconds/3` 一次，用 `PeriodicTimer` 或可取消 `Task.Delay` 包装，杜绝同步阻塞）执行单语句：
    `UPDATE ... SET LeaseUntil=@newLeaseUntil, HeartbeatAtUtc=@now WHERE DocumentId=@docId AND KnowledgeId=@kbId AND RunToken=@runToken AND LeaseOwner=@ownerId AND Status='compiling'`。
  - 若心跳返回 `affected == 0`：说明租约已被别人接管或任务已被取消/清理，触发当前执行的取消令牌（`CancellationTokenSource.Cancel()`）尽快停止后续 LLM 调用，避免继续做无用功（即便旧执行仍跑完，最终 `Complete` 也会因 `RunToken` 不符被 fencing 拒绝）。
- **优雅停机释放**：`BackgroundService` 停止时取消正在执行的 `ct`；Executor 捕获 `OperationCanceledException`（`ct.IsCancellationRequested`）时，调用 `ReleaseLeaseAsync`（条件 `RunToken` 匹配）把状态置回 `pending`、`NextRetryAtUtc = now`、`LeaseUntil = null`、`RunToken = null`（**不增加退避**，让下次启动立刻重跑）。若进程被强杀（`SIGKILL`），则由 `LeaseUntil` 到期后的分支 B 自动回收。
- **并发度**：`AiKnowledgeCompileDispatcher` 在进程内维护一个容量为 `WorkerConcurrency`（默认 2）的并发循环（每个槽位循环 `ClaimNext` → 开 DI Scope 解析 `AiKnowledgeCompileExecutor` 执行 → 释放）。注意 `AiKnowledgeCompileExecutor` 及其依赖（仓储、`IFreeSql`、HttpClient）若按 Scoped 注册，**每次领取任务必须在 `IServiceScopeFactory.CreateScope()` 内解析执行器并在结束后 `DisposeAsync`**，严禁 Singleton `BackgroundService` 直接注入 Scoped 服务（仓库 `HostCompositionGuard` / DI 测试会拦截，现有 Dispatcher 若直接注入了 Executor 需核对其生命周期并在本次顺手改为 Scope 解析）。

#### 6.3.4 进程内唤醒 hint 的正确用法（保留低延迟，不再承担可靠性）

- 为减少手动点击后平均 1s 的轮询等待，可以保留一个**极小**的进程内信号通道：`Channel<bool>`，容量 `1`，`BoundedChannelFullMode.DropWrite`（注意：这里**只能**用 `DropWrite` 或 `TryWrite` 满则丢弃的信号语义，因为信号量代表“DB 里有活干”，多丢几个信号完全无损，漏掉的活由最多 2s 的兜底轮询保证会被领走）。
- 派发器主循环为 `Task.WhenAny(信号读取任务, Task.Delay(PollInterval, ct))`；任意路径醒来都进入“循环 `ClaimNext` 直到领不到任务为止”的排空逻辑。
- **这与旧 `AiKnowledgeCompileRequestChannel` 的本质区别**：旧通道里装的是**唯一任务请求本体**，丢了就永远没了；新信号里装的只是一个无信息的布尔值，**任务事实永远在数据库里**。且此信号只在同进程内加速，跨进程靠默认 2s 数据库轮询（DB 候选查询走 `status` 索引，空载开销极小）。原 `AiKnowledgeCompileRequestChannel.cs` 文件仍然**删除**，唤醒 hint 用私有内嵌字段实现于 Dispatcher 内或独立的轻量通知器接口中（如果入队发生在 Api 进程、Dispatcher 在 Worker 进程，Api 写入 hint 本就跨不了进程，Worker 靠 ≤2s 轮询感知即可；Api 若自执行开启 Dispatcher 则本地 hint 立即生效）。

#### 6.3.5 Executor 执行与按 `IndexGeneration` 读取输入（修 `KB-P0-08`）

`AiKnowledgeCompileExecutor.CompileAsync` 改为接收执行上下文（含 `KnowledgeId, DocumentId, RunToken, StartedRunSeq, RunningForce, LeaseUntil, TargetIndexGeneration`），流程：

1. 校验知识库与文档存在、编译有效开启（若已关闭调带 `runToken` 的 `SkipAsync` 标 `skipped`/`compile_disabled` 并释放租约）。
2. 校验文档当前 `Status == Ready` 且 `document.IndexGeneration == TargetIndexGeneration`：
   - 若文档当前代次已经推进（`document.IndexGeneration > TargetIndexGeneration`）：说明排队/执行前又发生了重索引，本任务针对的旧代次已过期。**不浪费 LLM 费用编译旧代次**，直接以新代次重新登记目标：调用内部 `SupersedeTargetAsync`（仅当 `RunToken` 匹配时，把 `TargetIndexGeneration` 更新为文档最新 `IndexGeneration`、`RequestedSeq + 1` 或保持 `Status=pending` 并把 `NextRetryAtUtc=now`、释放当前租约），返回 `Superseded` 结果。下一轮领取时按最新代次编译。
   - 若文档状态非 `Ready`（重索引中/失败/取消）：暂缓或失败处理——正在重索引时（`Processing`）将任务退回 `pending` 并设短暂延迟（如 15s 后重试，不消耗业务错误重试计数或按正常退避），等重索引发布新代次后由代次不匹配逻辑刷新目标；若 `Failed`/`Cancelled` 则 `Skip` 或 `Fail`（错误码 `document_not_ready`）。规则写死在 Executor 并在测试中覆盖。
3. `LoadChunksAsync(documentId, indexGeneration, ct)` 必须带上 **`a.DocumentId == documentId && a.IndexGeneration == indexGeneration && a.IsVisible`** 过滤（修掉原方法只过滤 `DocumentId` 的漏洞），按 `ChunkNo` 升序返回编译视图；分段内容取 `Content`（已是 `PrefixText + 正文`），坐标与页码取自同代行。若该代可见分段为空，按不可重试失败落 `parse_empty`。
4. 计算 `AiKnowledgeCompileDigest`（版本升 v5，见 §9.3）与快速复用判定：当 `!RunningForce && ArtifactDigest == digest && CompletedSeq > 0 && ArtifactIndexGeneration == indexGeneration` 时，无需重跑 LLM，直接走事务化 `Complete`（产物无需重写或原样刷新计数——推荐走“复用确认”专用单语句 CAS：把 `CompletedSeq = StartedRunSeq`、按 `RequestedSeq == StartedRunSeq` 决定 `Ready` 或 `Pending`、`Status`/`FinishedAtUtc` 更新，条件 `RunToken` 匹配；若代次/计数已一致则不删插产物，减少写放大）。
5. 正常执行各编译阶段：每个阶段前调用 `UpdateStageAsync(..., runToken, stage)`（带 `RunToken` 条件更新；若返回 false 说明本执行者已失去租约，抛 `OperationCanceledException` 中止后续昂贵 LLM 抽取）。

#### 6.3.6 事务内先 fencing、后替换产物（彻底修 `KB-P0-07`）

将多语句状态与产物写入封装为 `Core/Application/Commands/` 下的显式事务命令，实现 `ITransactionalCommand`（由 Mediator 事务管道提供本地事务边界）：

- `CompleteAiKnowledgeCompileCommand`（参数含 `KnowledgeId, DocumentId, RunToken, StartedRunSeq, Digest, IndexGeneration, Counts, Nodes, Pages, Wiki, Graph, Claims, FinishedAtUtc`）
- 失败/跳过收口命令 `FailAiKnowledgeCompileCommand`（带 `RunToken`、错误码、信息、是否可重试、`NextRetryAtUtc`、当前 `AttemptCount` 是否已达上限）与 `SkipAiKnowledgeCompileCommand`（带 `RunToken`）

`CompleteAiKnowledgeCompileCommandHandler` 在事务管道内严格按以下顺序执行：

1. **第一步：带 fencing 的原子条件更新锁定状态行**
   - 执行条件 UPDATE：`WHERE KnowledgeId=@k AND DocumentId=@d AND RunToken=@runToken AND Status='compiling' AND LeaseUntil > @now`（要求租约尚未过期！过期租约即便还没被别人抢走也不允许落产物，防止卡死旧写者突然复活覆盖）。
   - `.Set` 显式更新：`ArtifactDigest = digest`、`ArtifactIndexGeneration = indexGeneration`、`CompletedSeq = startedRunSeq`、`ArtifactCountsJson = serialized`、`FinishedAtUtc = finishedAtUtc`、`ErrorCode = null`、`ErrorMessage = null`、`LeaseUntil = null`（释放租约）、`LeaseOwner = null`、`HeartbeatAtUtc = null`、`Stage = null`、`RunToken = null`（消费掉本次令牌，一次性防重放！）。
   - `Status` 的值：先查出当前行的 `RequestedSeq`（或在该 SQL 中直接用条件表达式 CASE，FreeSql 支持 `.Set(a => a.Status, ...)` 传条件值不方便时用“先 `SELECT` 当前行校验 `RunToken` 并在同一事务内更新”，因为 SQLite/MySQL InnoDB/PostgreSQL 下对单行的 `SELECT` 后接条件 `UPDATE ... WHERE RunToken=@runToken AND Status='compiling'` 仍然安全：**affected == 1 才说明拿到了本行更新权；后续所有删插都在该事务内，若后续任何一步失败事务整体回滚，包括第一步的状态更新也回滚**）。
     - 逻辑写清：在同一事务内先读 `state`（校验 `state.RunToken == command.RunToken && state.Status == Compiling && state.LeaseUntil > now`），计算 `nextStatus = (state.RequestedSeq == command.StartedRunSeq) ? Ready : Pending`，然后执行 `WHERE Id = @id AND RunToken = @runToken AND Status = 'compiling' AND Version = @state.Version` 的条件 `BuildUpdate`（`Status = nextStatus`，若 `nextStatus == Pending` 同时 `.Set(a => a.NextRetryAtUtc, now)`、`.Set(a => a.LeaseUntil, (DateTime?)null)`、`.Set(a => a.RunToken, (string?)null)` 使下一轮可立刻被任意实例领取）。
     - **若 `affected == 0`：抛 `ConcurrencyConflictException`（或专用 `CompileFencingException`）让事务管道回滚并返回**，调用方（Executor）捕获该异常后只记 Info 日志 `Log.Superseded`，**绝不执行任何产物删除或插入**。
2. **第二步：只有第一步 CAS 成功，才执行 `DeleteArtifactsAsync(documentId)` 和 `InsertArtifactsAsync(...)`**
   - 由于此时本行写锁/版本号已在当前事务内更新，并发事务若要改同一行会被数据库行锁阻塞或版本冲突；且 `RunToken` 已在第一步被置为 `null`（消费掉），任何重复提交或旧消息重放都会在第一步返回 0 行。
   - 删除与插入在同一事务中，外部读者在事务提交前看到的仍是**完整的旧产物**（PostgreSQL/MySQL InnoDB 快照读），不会出现“读到一个节点都没有的中间态”；提交后一次性看到完整的新产物与一致的 `ArtifactDigest`/`ArtifactIndexGeneration`。
   - 注意：`Complete` 写入的 `nodes`/`pages`/`claims` 等对象主键生成策略沿用现有逻辑；`ai_knowledge_page_index` 有唯一索引 `(document_id, page_no)`，同一事务内先 Delete 后 Insert 在 InnoDB/PG 下不会冲突（Delete 立即释放同事务唯一键检查）。
3. `Fail` / `Skip` / `UpdateStage` 同样要求 `WHERE RunToken = @runToken AND Status = 'compiling'`（可放宽 `LeaseUntil` 检查给刚超时的失败收尾，但 `RunToken` 必须匹配；若 `RunToken` 已被新抢占者换掉，则 `affected=0` 静默忽略并打 Debug 日志）。
   - `Fail` 的分支：若错误可重试且 `AttemptCount < MaxAttempts` → `Status = pending`、`NextRetryAtUtc = 退避时间`、释放 `LeaseUntil` 与 `RunToken`；否则 `Status = failed`、释放租约。
   - 不再存在原代码 `if (state.Status is Ready or Skipped) return;` 这种“盲目按状态字段保护”的写法——是否允许写失败只由**执行令牌 `RunToken` 所有权**决定。

### 6.4 唯一分块策略快照、坐标契约与块类型（对应 `KB-P1-01` ~ `KB-P1-04`）

#### 6.4.1 `EffectiveChunkingSpec` 设计（`Core/Application/Chunking/EffectiveChunkingSpec.cs`）

```csharp
public enum ChunkingSizingUnit { Chars, Tokens } // 若对外序列化用 string 常量或存内部枚举均可（不进 HTTP 则内部 enum 合法）

public sealed record EffectiveChunkingSpec(
    string Source,                    // "manual" | "pipeline_dsl" | "pipeline_template" | "library" | "global"
    long? PipelineVersionId,
    string? PipelineHash,
    string Strategy,
    string? ChunkingPreset,
    string SizingUnit,                // "char" | "token"
    int TargetChars,
    int OverlapChars,
    int TargetTokens,
    int OverlapTokens,
    int? ChunkOverlapPercent,
    string? Delimiters,
    string? ChildrenDelimiters,
    int TableContextSize,
    int ImageContextSize,
    int? TableRowsPerChunk,
    bool ParentChildEnabled,
    int ParentTargetChars,            // 统一在 spec 构建时把父目标折算/归一好
    bool AutoKeywords,
    bool AutoQuestions,               // 已是最终有效值：qa 预设强制 false，其余按 spec 规则解析后的结果
    bool AutoSummary,
    string? ManualBoundariesHash,
    string? TokenizerAssetId,
    string? ChunkTokenizerModel,
    double SemanticBreakpointPercentile,
    bool SemanticCrossSectionBreak)
{
    public bool RequiresSentenceEmbeddings { get; } // 由 Strategy/Preset 在构建时一次算好
}
```

- 静态工厂 `EffectiveChunkingSpec.Resolve(AiKnowledgeBase knowledge, AiRagOptions rag, ActivePipelineSnapshot? pipeline, string? manualBoundariesHash, string? tokenizerAssetId)`：
  - 把 `KnowledgeChunker.BuildOptions`、`ChunkByPreset`、`IndexDigest` 的字段中和逻辑与 `IndexChunkBuilder`/`AiKnowledgeIndexingPipeline` 中的 `AutoQuestions` 判断全部收拢到这里。
  - **管线模式优先级明确**：`manual` 人工边界（显式 manual 模式） > 绑定 DSL 管线（`PipelineDsl`） > 模板管线（`PipelineTemplate`） > 库级覆盖（`Library`） > 全局（`Global`）。一旦 `Source` 是管线类，库级与全局中哪些字段生效必须在 spec 字段值上体现，而不是让 `IndexDigest` 猜：
    - 例如 DSL 管线所有切分参数都来自 DSL 节点配置，则 spec 中 `TargetChars/OverlapChars/Strategy/Preset/TableRowsPerChunk` 全部归一化为 DSL 最终生效值；`rag.ChunkDelimiters` 如果 DSL 未显式覆盖时会作为默认值被 `BuildOptions` 使用，那就把 **DSL 最终合并后的分隔符**存进 spec——这样 digest 序列化 spec 时，不管参数来自 DSL 还是全局默认值，只要最终值一样，digest 就一样；库级无关字段根本不在 spec 里出现（或已折叠成最终值）。
  - **`AutoQuestions` 实锤不一致的修正**：spec 中 `AutoQuestions` 计算规则唯一：`preset == qa ? false : (spec 来源允许继承时 (knowledge.AutoQuestions ?? rag.AutoQuestions) : rag.AutoQuestions 或管线定义值)`。关键是：**`AiKnowledgeIndexingPipeline` 全量增强、`AiKnowledgeOcrProofreadIndexer` 增强和 `IndexDigest` 三处全部只读 `spec.AutoQuestions`**，任何一处都不得再写 `qaPreset ? false : knowledge.AutoQuestions` 或 `pipelineBound ? false : ...`。
- `KnowledgeChunker` 改造：
  - `ChunkRequest` 增加 `EffectiveChunkingSpec Spec`（或 `KnowledgeChunker.Chunk(ChunkRequest request, EffectiveChunkingSpec spec)`），删除 `ChunkRequest` 内部再从 `rag`/`knowledge` 各自解析分支的重叠入口。
  - `KnowledgeChunker.RequiresSentenceEmbeddings(ChunkPolicy)` 改为读 `spec.RequiresSentenceEmbeddings`；`AiKnowledgeIndexingPipeline` 和 `AiKnowledgeOcrProofreadIndexer` 句向量预计算前都用同一个 `spec.RequiresSentenceEmbeddings` 判断。
  - `IndexDigest` 改造：
    - 删除 `ComputeIndexDigest` 中逐字段从 `knowledge` 和 `rag` 挑字段并做 `pipelineBound` 中和的写法；改为序列化 `EffectiveChunkingSpec` 的**规范化固定字段投影**（`JsonDefaults.Web`，字段显式匿名对象或专用 `record`，不直接序列化未来可能加非执行字段的 `spec` 整体，防止非执行字段误触发 digest 变化）。
    - 保留非分块输入：`contentSha256`、`knowledge.EmbeddingModelKey`、`DocumentExtractionPipeline.Version`、`OcrMode`、`EffectiveProofreadHash`、`parseInputs.ParseProfile`、`parseInputs.AttachIndexEnabled`、`rag.MediaRefsEnabled`（若媒体引用开关影响分段内容则保留并纳入 spec/非分块输入）、`VisualModelKey`、`VisionTranscriptionEnabled` 等原有非切块输入；同样只保留**真正参与执行的**值。
    - 版本常量一次性升级：`DigestSchemaVersion = 7`、`ChunkKernelVersion = 4`、`EmbeddingInputContractVersion = 2`（注释更新为当前契约说明，去掉过时的“Phase 2 不再升代”历史叙事，改写成“字段语义变更时必须递增版本”约束）。

#### 6.4.2 QA 回落留痕（`KB-P1-02`）

- `KnowledgeChunker` 在 `preset == qa` 但 `!QaChunkParser.IsQaContent(text)` 时，除了 `Log.QaShapeFallback`，向 `notes` 写入一条稳定结构化前缀的中文说明：`"qa_shape_fallback: 未识别到问答结构，已按递归分块策略处理"`。
- `IndexChunkBuilder` / `AiKnowledgeIndexingPipeline` / `AiKnowledgeOcrProofreadIndexer` 汇总文档降级诊断时，识别 `qa_shape_fallback` 前缀并纳入统一降级原因码集合（或单独落 `QaFallback` 布尔到诊断字段——最小改动是沿用现有 `notes`/`DegradedReasons` 汇总机制，确保字符串进入文档可见诊断而不仅是服务端日志）。
- DSL `qa_parse` 节点回落也使用同一个原因标识 `qa_shape_fallback`（若原 notes 文案不同，统一抽常量），测试同时断言预设 QA 与 DSL QA 回落产出一致原因标识。

#### 6.4.3 显式块内容类别 `ContentKind` 与恒开坐标契约（`KB-P1-03`、`KB-P1-04`）

1. 新增 `ChunkContentKind` 常量类（放 `Core/Domain` 或 `Core/Application/Chunking`，实体与契约均可引用；放 `Domain` 便于 `AiKnowledgeChunk` 直接引用）：
   - `Text = "text"`、`Table = "table"`、`Placeholder = "placeholder"`、`HiddenParent = "hidden_parent"`。
   - `TextChunk` 增加 `public string ContentKind { get; init; } = ChunkContentKind.Text;`；各 Chunker/区域装配器按来源区域显式赋值（`DocumentSectionKind.Table` → `table`；隐藏父行 → `hidden_parent` 且 `IsVisible=false`；纯图形/印章/无正文空表等语义占位块 → `placeholder`；其余 → `text`）。`KnowledgeChunkPostProcessor.Stamp` 透传 `ContentKind`（只盖 `SourceKind` 的章，不覆盖内容类型）。
   - `AiKnowledgeChunk` 增加 `ContentKind` 属性与映射列 `content_kind`；`AiKnowledgeIndexChunk` 与 `AiKnowledgeChunk.Create(...)` 构造函数/工厂签名同步增加（一步到位改所有调用点与测试构造器，不留可选默认值掩盖漏传——建议必填参数）。
2. `ChunkCoordinateContract.Verify` 升级规则（按 `ContentKind` 分支，唯一权威）：
   - 公共规则：`StartPosition >= 0`、`EndPosition >= StartPosition`、`EndPosition <= fullText.Length`；第 `i` 块 `StartPosition >= chunks[i-1].StartPosition`（起点单调不降）；`Text == (PrefixText.Length == 0 ? body : PrefixText + body)`。
   - 对 `ContentKind != Placeholder`（含 `HiddenParent`）：必须 `EndPosition > StartPosition` 且正文非空（或 `Text.Length > 0`，严格按 `End > Start` 保证正文区间非空），禁止非零正文块出现零长区间。
   - 对 `ContentKind == Placeholder`：允许锚点零长区间 `StartPosition == EndPosition`，此时 `Text` 只能等于 `PrefixText`（即除前缀外正文切片为空，不允许凭空塞一段不在 `fullText[Start..End]` 里的正文文字，保持坐标可解释）；若产品希望占位块锚定区域原始区间 `[start, end)` 也可以，但**必须选一种固定规则写死**——推荐保留现有“零长占位”语义（`Start == End`），改动面最小且现有 `RegionSemanticsChunkingTests` 已按此验证。
3. **删除 `AiRagOptions.ChunkCoordinateStrict`**：
   - 从 `AiOptions.cs`、`appsettings.Shared.json`（若有）、`backend/config.manifest.json`、`ConfigConsumptionArchitectureTests` 相关白名单/测试、所有测试构造器中删除该属性。
   - `KnowledgeChunker` 返回前（对 `fullText`）与 `IndexChunkBuilder` 组装最终落库分段后**无条件调用** `ChunkCoordinateContract.Verify`（落库前二次校验防御后处理改写坐标，成本为 O(总字符长度) 字符串切片哈希/比较——大文档每次切片 `fullText[Start..End]` 会产生字符串分配，优化实现可用 `fullText.AsSpan(start, len).SequenceEqual(...)` 避免分配，同时检查 `PrefixText` 长度相等与内容相等）。
   - `AiKnowledgePlaceholderPolicy.IsPlaceholder` 改为优先/仅依据 `row.ContentKind == ChunkContentKind.Placeholder`（`AiKnowledgeCitationRow` 查询投影补上 `ContentKind` 列；隐藏父行 `IsVisible=false` 本就进不了 `ListReadyCitationRowsAsync`，无需父行类型）；`AiChunkVectorText.Resolve` 与占位向量回退同样显式基于 `ContentKind == Placeholder`，消除“`SemanticSource` 非空就把有正文块当占位降权 0.8”的误伤。
4. **父子目标单位与包含关系（`KB-P1-04`）**
   - 在 `EffectiveChunkingSpec.Resolve` 中把 `ParentChunkTargetChars` 与子块目标放到统一尺度比较：若子块 `SizingUnit == token`，父目标也按 token 解析（用现有 `ChunkTargetChars` → token 的换算比例或直接增加内部归一字段 `ParentTargetTokens`；最小侵入是 spec 同时存 `ParentTargetTokens` 和 `TargetTokens`，由 spec 工厂保证换算一致，切块器统一按 spec 的 token 目标执行）。
   - 前置校验规则（不合法直接 `ServiceException`/`DomainException` 在提交配置或索引切块前给出中文明确错误，不做静默钳制）：父目标必须 `>= 子目标`（建议推荐至少 `>= 2 * 子目标`，若不满足则在启动自检 `AiKnowledgeConfigRules` 或库级设置校验中提示风险；对于跨配置自由组合的库级参数，**硬约束设为 `ParentTarget >= ChildTarget`**，防止父块比子块还小导致父子模型自相矛盾）。
   - 坐标不变量补充校验：同一 `ParentKey` 下所有可见子块的 `[StartPosition, EndPosition)` 必须落在该隐藏父行 `[StartPosition, EndPosition)` 区间内（`HiddenParent` 坐标区间等于其覆盖子块区间的最小 `Start` 到最大 `End`）。把这条加入 `IndexChunkBuilder` 落库前断言与单元测试，确保“喂父块正文”一定包含命中子块原文。
5. **`BuiltInMaxChunks` 容量口径统一**
   - 产品定义：`BuiltInMaxChunks` 限制的是**单知识库内参与向量检索的可见分段数**（即非隐藏父、且进入向量候选的可见块数量，包含可能产生向量的普通块与占位块），与 `BuiltInVectorStore` 实际扫描的分段规模直接对应。隐藏父行（`IsVisible=false`、`VectorStatus=not_applicable_hidden`）**不计入** `BuiltInMaxChunks`。
   - 调用统一改为 `chunkBuilder.EnsureBuiltInCapacity(visibleChunks.Count)`（全新路径、校对路径、复用路径三处一致，不再传 `textChunks.Count`）。注意：若 `visibleChunks` 里全是某种后续完全不算向量的特殊块，以 `VectorStatus != not_applicable_hidden` 口径定义即可；最直观口径就是 `visibleChunks.Count`，因为可见块默认都要向量化。
   - 更新 `AiOptions.BuiltInMaxChunks` 的 XML 注释与报错提示文案（`IndexChunkBuilder.cs` 中 `$"（本库将产出 {chunkCount} 段）"` 改为 `$"（本库将向量化 {chunkCount} 个可见分段，不含隐藏父块）"`），同步修订需求 06 相应表述与测试断言。

### 6.5 父子提升 token 预算与证据上下文契约（对应 `KB-P1-06`）

1. **父块 `TokenCount` 随父正文一起读出**
   - 修改 `IAiKnowledgeRetrievalReadStore.ListParentContentsAsync` 返回类型：由 `IReadOnlyDictionary<(long DocumentId, string ParentKey), string>` 改为 `IReadOnlyDictionary<(long DocumentId, string ParentKey), ParentChunkContext>`。
   - `ParentChunkContext` 定义：`public sealed record ParentChunkContext(long ChunkId, string Content, int TokenCount);`（可附 `Page`/`Heading` 便于将来展示，一期最小字段即可）。
   - 持久化实现 SQL 必须严格过滤：父行所属文档处于 `Ready`、父行 `IsVisible == false`（或 `ContentKind == HiddenParent`）且**父行 `IndexGeneration` 等于该文档已发布目标/子行所属索引代次**（在现有查询基础上核实并补齐代次条件，防止重跑窗口读到上一代父块或越权/跨代内容）。
2. **`PromotedKnowledgeCandidate` 携带 `FeedTokenCount`**
   - `RetrievalByChildren.Promote` 构造结果时：
     - 提升成功：`Feed = parent.Content`，`FeedTokenCount = parent.TokenCount > 0 ? parent.TokenCount : fallbackEstimate`（`TokenCount` 落库非负，正常 > 0；若为 0 的异常脏数据用字符数保守上界折算防止预算被绕开）。
     - 未提升（无 `ParentKey` 或父缺失）：`Feed = row.Content`，`FeedTokenCount = row.TokenCount`。
3. **预算计算修正（两处）**
   - `RetrievalCitationAssembler.AssembleAsync`（`Retrieval/Stages/RetrievalCitationAssembler.cs:127-150`）：
     - `if (tokenBudget > 0 && citations.Count > 0 && contextTokens + candidate.FeedTokenCount > tokenBudget)` 才触发 `tokenTrimmed` 截断（保留首条保底策略以免长父块导致完全无证据返回，但首条若自身超 `tokenBudget`，在 trace 中写 `"首条父块上下文超过 token 预算，按保底策略保留 1 条"`，让超限可观测而非静默）。
     - `contextTokens += candidate.FeedTokenCount;`（替换原来的 `row.TokenCount`），保证 `AiKnowledgeMetrics.ContextTokens` 与实际送入模型的 token 估算一致。
   - `AiKnowledgePostRetrievalPipeline` 中的 `MaxContextTokens`（`rag.MaxContextTokens`）目前在提升前用子块 `TokenCount` 过滤：保留它做前置粗筛（减少候选数）或调整为只做粗筛参考；**必须在 `AssembleAsync` 拼 `<knowledge_context>` 时同时应用 `effectiveTokenBudget = minPositive(request.CitationTokenBudget ?? rag.CitationContextTokenBudget, rag.MaxContextTokens)`**（即两个预算上限同时生效，取更严格者；当某一项 <=0 表示不限制时跳过该项）。这样不论提升后 `Feed` 膨胀多少倍，最终模型收到的 `<knowledge_context>` 总量都受 `MaxContextTokens` 和 `CitationTokenBudget` 双重硬约束。在 trace 中记录 `context` 阶段丢弃原因与实际 `contextTokens`。
4. **`FeedText` 与 `EvidenceSnippet` 双口径明确化（不误改产品设计）**
   - 产品保留“模型看父段上下文（`body`），引用卡片定位到最佳子块（`snippet`）”的合理体验；`RetrievalByChildren` 的“同父多子合并为一条、分数取组内均值、引用取最高分子块”逻辑不变。
   - 在代码与 DTO 语义中显式固定契约（并在需求说明 06 FR-18.3 / FR-20 写明）：
     - `<knowledge_context>` 中第 `n` 个 `[ID:n]` 对应的是该条候选的 `Feed`（`AiKnowledgeContextBlock(n-1, body)` 中 `body` 就是模型实际看到的上下文正文）。
     - 实施时必须核查**证据账本（Evidence Registry / 工具返回片段）登记的是哪一个字符串**：若工具/检索外层把结果转成模型工具消息时使用的字段与 `contextBlocks[i].Text` 不一致（例如用了 `citations[i].Snippet`），必须统一为同一来源，保证模型在上下文里看到的文字与证据登记文字一致（FR-18.3“模型所见片段集合 ⇔ 证据登记 ⇔ 终帧 citations”的实质是**编号集合一致、每条编号对应同一段证据内容，且定位锚点可溯源**）。
     - 对 `AiChatCitation` 保留的 `Snippet` 字段明确其为“定位子块原文片段”，并给前端引用卡片提供展示所属父段上下文的能力（例如 `AiKnowledgeContextBlock` 已带 `body`，或引用详情接口按 `ParentKey` 拉取父块上下文；前端悬浮卡默认展示子块高亮片段，提供“查看完整上下文段落”展开项，文案走 i18n）。这样既不破坏 `[k] ⇔ citations[k-1]` 的编号绑定，也不让运营困惑“为什么卡片文字比回答依据短”。

### 6.6 PDF 版面分栏、阅读顺序与护栏清洗（对应 `KB-P1-05`）

> 全部实现在 `backend/framework/MudAdmin.Documents` 内部；`AIKnowledge.Core` 只通过既有 `IDocumentTextExtractor` / `Api.Contracts.Documents` 契约消费抽取文本、区域与诊断，不新增跨层引用。所有坐标合并/字符删除都**必须在生成最终 `fullText` 之前完成**，确保分块器拿到的 `fullText` 就是坐标契约校验的最终全文。

#### 6.6.1 严格处理顺序（借鉴 Ragflow 已验证顺序，适配现有主链）

现有 `PdfPageProcessor` 顺序为“单次光栅 → 文字层/乱码/混合判定 → （需 OCR 页：预算与超时检查 → 方向/展平归一 → 整页 OCR）→ 版面/表格 → 区域装配”。在其中插入后处理子管线：

```text
区域检测与表格识别完成（拿到带 BoundingBox/Top/Left/模型 Order/Kind/置信度的区域或行框）
  ↓ (1) 行框准备与混合页去重：OCR 行与文字层行重叠且文本高度相似时去重，避免同一句出两遍
  ↓ (2) 栏归属 ColumnAssigner.Assign(...)：输出每行/区域的 ColumnIndex（0=通栏/跨栏，1..N=所属栏）
  ↓ (3) 栏内保序 RegionOrderer.Order(...)（扩展排序项携带 ColumnIndex）：
        有模型 Order 区域仍为主脊；无 Order 区域按“同栏上下相邻主脊锚点槽位 + 栏号 + Top + Left”插入，
        通栏区域（ColumnIndex=0）按 Y 位置插入跨栏主脊间隔；整页无 Order 时先按栏流切分再做 XY-cut
  ↓ (4) 同页去重 Dedup（必须在分栏之后执行，禁止跨栏仅凭文本相同去重）
  ↓ (5) 受护栏保护的过滤 FilterGuarded（跨页运行页眉页脚 / 水印 / 目录框）：
        单页过滤后正文保留率过低 → 撤销本页过滤结果并记审计 layout_filter_rollback
  ↓ (6) 页序与区域流拼装为最终规范化文本 fullText（记录每个保留区域在 fullText 中的精确起止偏移）
  ↓ (7) 断词合并 Dehyphenator.Merge(...)：放在全文拼装/行合并阶段、分块之前执行；
        删除的软连字符位置做坐标偏移映射（offset map）或直接在拼装 fullText 时完成合并以天然获得准确偏移
```

**关于步骤 (7) 与坐标契约的关系（关键实现约束）**：
- 不要在 `KnowledgeChunker` 产出坐标后再去改 `fullText` 字符串（删一个 `-` 会让后面所有块偏移错位，必然触发坐标契约异常）。
- 正确做法是在 `MudAdmin.Documents` 组装 `DocumentExtractionResult` 的文本与 `DocumentSection` 时，先构建规范化行文本序列，对相邻行做断词合并（若合并成同一段落文本），再顺序拼接出最终 `fullText` 并同步记录每个 `DocumentSection` 的 `Start/End`（若 `DocumentSection` 不带全文偏移，由下游基于规范化后的文本做区间定位，须保证定位用原文片段匹配而非近似匹配）。
- 英文断词触发条件（全部满足才合并）：上一行去掉尾部空白后以 ASCII `-` 或 Unicode 软连字符 `\u00AD` 结尾；`-` 前一个字符为英文字母；下一行去掉前导空白后首字符为英文小写字母；该行对不跨段落标题层级（两侧区域 `HeadingLevel` 相同或均为正文且同属一栏）；拼接时删除连字符与换行直接连接两词（如 `informa-` + `tion` → `information`）。中文相邻字符（CJK）绝不合并删除标点（保留中文破折号、连接号原貌）。全大写缩写跨行（如 `AB-` + `CD`）保守不合并或仅当连字符为小写上下文时处理，避免把代码/型号误并。

#### 6.6.2 栏归属 `ColumnAssigner` 规则（兼顾中文单栏公文与双栏论文）

- 输入：页面宽度 `pageWidth`、文本行/正文区域框（`Left, Right, Top, Bottom, Text, ModelOrder, Kind`）。
- 过滤候选集：排除明显页眉页脚带（首步仅用于列宽估算，不过滤掉它们的排序位置）、排除宽度超过页宽 75% 的跨栏区域（跨栏表格/跨栏图/大标题设为 `ColumnIndex = 0` 通栏）。
- 分栏检测算法：
  1. 水平投影空白沟槽检测：将候选行投影到 X 轴（0..pageWidth 离散化桶），寻找宽度 ≥ `pageWidth * 0.03` 且高度方向上贯穿 ≥ 60% 正文行分布区域的连续空白竖带。
  2. 若找到 1 条稳定中缝 → 双栏（2 列）；找到 2 条符合最小栏宽约束的沟槽 → 三栏（3 列）；找不到则单栏（1 列）。
  3. 用 KMeans（k = 候选列数）对行框水平中心做细化，分配 `ColumnIndex`；最小栏宽校验（每栏平均宽度 ≥ `pageWidth * 0.18`），不满足则降级单栏。CJK 字宽较大、短行多，不能套用英文论文硬编码的固定像素阈值，全部比例化到 `pageWidth`。
- 通栏块（`ColumnIndex = 0`）按纵向位置把页面流切为若干“单栏/多栏流段”：例如顶部跨栏大标题（通栏）→ 下方双栏正文区 → 中部跨栏大图（通栏）→ 下方继续双栏。不同流段之间按 `Top` 顺序排列，流段内部按栏号从左到右（中文竖排/特殊从右到左版式不在本期范围，明确说明按常规从左到右栏序）再按栏内锚点排序，避免跨栏大表把上下栏文字错误串在一起。

#### 6.6.3 改造 `RegionOrderer`（保持唯一排序入口）

- 在 `RegionOrderer` 的输入项（或内部包装结构）增加 `ColumnIndex`（默认 0 兼容非 PDF 或纯单栏调用，不破坏其他调用方编译——内部类型直接改所有构造处即可）。
- **有模型 `Order` 的区域**：继续作为主脊（`Order > 0` 语义保持 `DocumentLayoutAnalyzer` 现状），主脊之间按模型 `Order` 排序。
- **无模型 `Order` 的区域**（替换原“纯按全局 `Top` 算槽位”逻辑）：
  - 若 `ColumnIndex` 属于栏 `c > 0`：在主脊中找出属于同一栏 `c` 且 `Top` 在该区域上方的最近主脊锚点 `prev`、以及下方最近的主脊锚点 `next`：
    - 若 `prev` 和 `next` 都存在且二者在主脊中相邻（或之间只隔着同栏块）：插入到 `prev` 之后（同槽内按 `Top`、`Left` 排）。
    - 若上方无同栏锚点但有下方同栏锚点 `next`：插入到 `next` 所属槽位之前（该栏顶部块应在 `next` 前而非全局页首其他栏之后）。
    - 若同栏一个主脊锚点都没有（例如纯图片/表格栏或无 `Order` 的栏）：以同栏块的最小 `Top` 为基准，映射到主脊上相同 `ColumnIndex == 0`（通栏）或最近栏块的纵向区间槽位，整块跟随栏内同伴，不拆散到别的栏。
  - 若 `ColumnIndex == 0`（通栏块/跨栏块）：按 `Top` 找其上方最近主脊位置插入（保持现有通栏逻辑），不受栏号约束。
- **整页无模型 `Order`**：保持回退 `PdfReadingOrder`（XY-cut），但在调用 XY-cut 前先按 `ColumnIndex` 切分栏流（跨栏块按 Y 断开流段），避免 XY-cut 在稀疏双栏把左右栏同一水平高度的行合并成一个块。

#### 6.6.4 去重规则（分栏之后、过滤之前/之中）

- **混合页 OCR 与文字层去重**：在文字层与 OCR 行都存在的混合页，对归一化文本（去空白、全角转半角、统一大小写后比较）相同或高度包含（相似度 ≥ 0.9）且边界框垂直重叠率 ≥ 0.5 的行对，只保留一路（优先级：置信度高者 > 文字层原始文本（无 OCR 错别字风险）> 信息更完整者），被合并方记入审计 `Reason = "text_layer_ocr_overlap"`。注意保留原文字符串不拼接，避免重复。
- **页内区域去重**（参考 Ragflow `DedupIdenticalText` / `DedupSubstringOverlaps`，但加几何约束）：
  - 两个区域文本归一化后完全相同且非极短（如长度 ≥ 8 字符，极短标签如“图 1”“表 2”不单独因同名去重，除非框也几乎重合），且几何 IoU ≥ 0.5 或一框包含另一框面积 ≥ 80%：去重保留信息更完整（字多/置信度高）的一个。
  - 子串重叠去重：仅当 `A.Text` 是 `B.Text` 的子串且 `A` 框与 `B` 框重叠区域占 `A` 面积 ≥ 0.8（例如 OCR 同时产出了行级框和块级框）时，去掉重复的小框并记审计。
  - **同栏/相邻栏保护**：若两框中心分别落在不同栏（`ColumnIndex` 不同且均 > 0）且框本身不重叠（IoU < 0.05），**即使文本完全一样也绝不删除**（双栏论文左右栏都可能出现同样的公式符号说明、页边注或栏目词）。跨页正文句子不做盲目去重（法律条文、合同条款常有合法重复句）。

#### 6.6.5 页眉页脚、水印、目录治理与三层保护护栏

所有阈值一期作为框架内部命名常量集中定义（如 `LayoutFilterThresholds`），并写清数值理由；若后续需要按租户/库调整再登记配置键（避免一次性膨胀 `config.manifest.json`）。建议默认阈值：

1. **跨页运行页眉页脚**
   - 候选条件：区域中心位于页面顶部 8% 高度内或底部 8% 高度内；归一化文本长度 ≤ 120 字符。
   - 跨页证据：同一文档（PDF 页数 ≥ 3 时才启用跨页统计）中，在 ≥ 3 个不同页面的同一垂直窄带（框中心 Y 差 < 2% 页高）内出现归一化文本相似度 ≥ 0.85 的实例；总页数 < 3 时不做自动页眉删除（样本太少易误杀）。
   - **保护护栏**：
     - 同一文本若同时大量出现在页面中部正文区（如“保密文件”既是水印也是正文引用），或匹配 PDF 书签/章节大标题且位于正文标题位置，不删。
     - 首页大标题保护：首页候选文本若字号/框高显著大于常规页眉（如高度超过常规正文中位行高的 1.8 倍）或与文档名/首章标题一致，首页实例保留，后续页页眉可删。
     - 页码模式（如纯数字 `- 12 -`、`第 12 页`）：单独规则识别页码格式，位于底部窄带且页码值与物理页码接近时判为页脚页码，置信度高。
2. **水印**
   - 高置信水印（同时满足：跨 ≥3 页在相近位置重复出现 + 文本长度适中 + 旋转角明显非水平（若版面信息含角度，如 30°~60°）或框高极大且淡色特征可判定 + 不与正文阅读流对齐）才物理剔除出正文流。
   - 低置信疑似水印（仅重复度高但无旋转/颜色证据，且横跨正文中心）：**默认只打诊断标记 `watermark_suspect`，不删除正文**（宁可保留一个重复短水印串，也不误删一页正文核心句）。保留的水印串在后续分块时若与正文分开成块，自然权重低。
3. **目录（TOC）行**
   - 判定证据分强弱，满足任一强证据或两个中证据才过滤单行：
     - 强证据：存在引导点模式（连续 ≥ 4 个 `.` 或 `…` 或 ≥ 4 个空格）且末尾是有效页码整数（1 ≤ N ≤ 文档总页数）；
     - 强证据：该行文本与 PDF 书签（outline）标题匹配（相似度 ≥ 0.9）且行尾页码等于书签目标页码；
     - 中证据：位于文档前部目录页候选区（如前 10% 页且非正文连续段落）+ 文本以数字/章节号开头且以页码结尾。
   - **整页目录保护（红线）**：计算每页因目录规则拟删除的字符数占该页总字符数的比例。若比例 ≥ 70%（说明这一页本身大概率就是目录页、图表索引页或附录检索页），**放弃删除该页目录文本，原样保留**，并在诊断中记录 `toc_page_retained`（页码 + 原因）。这样一本纯目录文档上传后不会被清洗成空文档。只有“正文页里夹杂少量目录式引导点行”（占比 < 30%）时才执行行级剔除；占比介于 30%~70% 之间属于灰区，**默认保留并记诊断**（保守优先，不删正文）。
4. **单页正文保留与异常回滚护栏（兜底一切规则）**
   - 每页执行完所有过滤规则后统一计算：被剔除字符总数 `removedChars`、页面原始字符总数 `totalChars`、非页眉页脚窄带的“中部正文区被剔除字符数” `bodyZoneRemovedChars`。
   - 若满足任一异常条件：
     - `totalChars > 0` 且剔除后该页保留字符数 `< max(20, totalChars * 0.5)`（对非纯页眉页脚页）；
     - 或中部正文区被剔除字符占该页中部字符 > 40%；
     - 或该页版面检测结果异常（如区域数为 0 但 OCR/文字层有大量文本、或全页只有一个巨大区域却触发多条内部框去重）；
     - **则整页回滚本次版面清洗与去重删除操作**，恢复该页清洗前的区域集合与原始排序结果，并在诊断中记录降级原因 `layout_filter_rollback`（含页码），确保“最坏情况也不比未改造前更差”。
5. **丢弃审计与诊断输出**
   - 抽取诊断契约（检查 `Api.Contracts.Documents` 中现有诊断/DTO 结构，若已有诊断字典或列表则扩展；若需加属性，以带默认值的可选属性追加到不可变 record 末尾，符合 OpenAPI 只增约定——但如果现有契约快照是严格顺序位置参数，则同步更新 ContractTests 快照）新增汇总字段：
     - `LayoutFilteredSpanCount`（int）、`LayoutFilteredCharCount`（int）、`LayoutFilterRollbackPages`（页码列表/字符串）、`TocRetainedPages`（页码列表）、`BodyTextRetentionRatio`（double?，保守估算的非页眉页脚正文保留率）。
   - 内部保留 `LayoutFilterAuditItem` 明细（页码、原因码、框坐标、文本 SHA256 哈希、长度、前 40 字预览），在索引链路把汇总指标合并进文档 `EnhanceNote` / `DegradedReasons`（如 `"版面清洗：剔除跨页页眉页脚 86 处、重叠行 12 处；保留整页目录 2 页"`），明细以 Debug 级别结构化日志输出（按页或按批汇总一条日志，**禁止每个框一条 Info 日志刷屏**）。审计明细若写日志，对可能含敏感信息的原文只记哈希、长度和前 20~40 字摘要，不落完整正文。

### 6.7 格式能力白名单与旧 Office 前置边界（对应 `KB-P1-07`）

1. **后端能力源唯一化**
   - `IDocumentTextExtractor.SupportedExtensions`（底层即 `DocumentFormatExtractorRegistry.SupportedExtensions`）是**文档正文解析能力**的唯一权威白名单（包含 `.docx/.xlsx/.pptx/.pdf/.epub/.eml/.msg/.html/.htm/.jsonl/.ndjson` 及纯文本/图片格式，具体以运行期注册表展开值为准）。
   - `GET /ai/knowledge/limits` 继续返回 `AllowedExtensions`（语义明确为“可作为知识文档正文上传解析的扩展名集合”，值带前导点与小写规范化——检查 `DocumentFormatExtractorRegistry` 存储格式，保持与现有返回值一致，前端统一规范化比较）和 `MediaFormats` / `DocumentMediaFormats.All`（**仅用于文档内多模态媒体引用/图片 OCR 或预览支持说明，不可作为整篇文档上传扩展名**）。
   - 用 Grep 检查后端所有知识库上传、文档中心导入（`DocumentLibrary` 导入接口或集成事件触发处）、批量导入、远端文件拉取（`AiRemoteFileParser` 已用 `textExtractor.SupportedExtensions.Contains`）是否都校验该白名单；若有文档中心导入路径只校验了扩展名非空或用了自己的常量数组，统一改为注入同一白名单校验逻辑。
   - **`.doc/.xls/.ppt` 前置中文拒绝**：在共享的文档格式校验点识别 `.doc`、`.xls`、`.ppt` 三个扩展名，返回明确业务错误文案：
     - `.doc` → `"不支持旧版 Word 格式 .doc，请先转换为 .docx 后上传"`
     - `.xls` → `"不支持旧版 Excel 格式 .xls，请先转换为 .xlsx 后上传"`
     - `.ppt` → `"不支持旧版 PowerPoint 格式 .ppt，请先转换为 .pptx 后上传"`
     - 其他不在 `AllowedExtensions` 内的扩展名 → `"不支持的文件格式 {ext}，支持格式：{supportedList}"`（列表过长时按类别简述并指向完整支持列表）。
   - 不在上传后才进抽取器报错；在 `AiKnowledge` 文档创建/导入命令 Handler（或既有前置校验服务）即拦截，校验发生在文件落 OSS 或入库前则最佳（若现有上传链路先传 OSS 再建知识文档，则在建文档 Handler 拒绝并清理临时 OSS 孤儿文件或复用现有上传限制入口拦截）。
2. **前端同源校验与交互**
   - 定位前端消费 `limits` 的代码（在 `frontend/admin` 与 `frontend/home` 中 Grep `allowedExtensions` / `limits` 及知识库上传组件、文档中心“导入到知识库”入口）：
     - 文件选择框 `accept` 属性由 `limits.allowedExtensions` 动态生成（如 `.pdf,.docx,...`），**禁止**把 `mediaFormats` 合并进去。
     - 拖拽/选择后的本地预检：不在 `allowedExtensions` 内时在弹窗前即给出 `message.warning`（文案走 `t(...)`，放现有 `pages/ai/knowledge.json` 语言包或对应宿主命名空间），不发起上传请求。
     - 组件未挂载完成或 `limits` 接口尚未返回时，`accept` 可先用空/保守值，提交按钮在 `limits` 加载失败时提示重试加载配置（避免用前端写死数组兜底造成漂移）。
   - 管理端知识库上传弹窗/帮助说明中展示当前支持的格式清单（由 `allowedExtensions` 分组友好展示，不必手写一长串静态字符串），并注明旧 Office 需先转换。

### 6.8 检索分数语义、Embedding usage 校准与融合评测（对应 `KB-P2-01`、`KB-P2-03`）

#### 6.8.1 分数语义显式化（先做事实契约化，不轻改公式）

- 已核实向量通道三家存储均为余弦相似度量纲（范围 `[-1, 1]`，实际文本嵌入多在 `[0, 1]`）。`AiVectorWeightedFusion` 对向量分和关键词分统一 `Math.Clamp(score, 0d, 1d)`：
  - 向量余弦负相关被截为 0 对纯相似度排序影响很小（负相关块本就不该排前面），属于可接受设计，**保持默认行为不变**。
  - 需要补齐的是可读性与契约：给 `AiVectorMatch` 的消费文档/`WeightedSum` 注释明确各通道输入分数期望范围（向量余弦相似度、关键词归一化分数），并用单元测试审计关键词存储实现的分数来源是否确实已归一到 `[0,1]`（若关键词 BM25 原始分未归一，`Math.Clamp` 会把几乎所有 >1 的 BM25 分全部截成 1，导致关键词通道失去区分度！**实施 WP-7a 时必须 Grep 关键词查询实现中 `new AiVectorMatch(..., score)` 的 score 计算并核实量纲**——若发现是原始 BM25 未归一，这是一个真实的融合排序缺陷，届时升级到 P1 用 min-max/饱和函数归一化并补测试）。这条作为“已发现的排查点”写入方案，非常严谨，不臆断当前关键词分未归一。
- `AiVectorMatch` 已有 `Source` / `KeywordHit` 字段（`AiKnowledgePlaceholderPolicy` 用到了），梳理 `Source` 取值集合并在注释中明确其语义，消除 `IsKeywordHit` 中“`Source` 非空即视为关键词命中”的模糊兼容分支（若 `Source` 也可能是向量库标识，则 `Source` 非空推断 `KeywordHit` 就是误判！实施时检查所有 `AiVectorMatch` 构造点确认 `Source` 赋值内容；若确认 `Source` 混用，则在 `AiVectorMatch` 显式使用 `KeywordHit` 并清理推断逻辑，同步升检索测试）。

#### 6.8.2 Embedding provider `usage` 校准（`KB-P2-01`）

- **契约先行（WP-1 顺手完成，避免二次接口破坏）**：
  - `backend/framework/MudAdmin.Api.Contracts/AI/IEmbeddingClient.cs` 的 `AiEmbeddingResult` 改为：
    `public sealed record AiEmbeddingResult(string ModelKey, int Dimension, IReadOnlyList<ReadOnlyMemory<float>> Vectors, int? PromptTokens = null);`
  - Grep 所有 `new AiEmbeddingResult(...)` 实现方（OpenAI 兼容 HTTP 客户端、Azure/阿里等 provider 适配器、Fake 客户端），从上游响应 JSON `usage.prompt_tokens`（或 `total_tokens`）解析填入 `PromptTokens`；上游未返回时填 `null`，计费侧 `usage` 记录逻辑保持原样（只影响 token 窗口估算，不篡改计费账本）。
- **P2 校准算法（开关 `Ai:Rag:EmbeddingUsageCalibrationEnabled` 默认 `false`）**：
  - 仅当 provider 返回 `PromptTokens` 且本地 `IEmbeddingTokenCounter` 估算也有值时采样：定义比率样本 `r = promptTokens / max(1, estimatedTokens)`（剔除 `r <= 0` 或异常极大离群值如 `r > 10`）。
  - 按 `(ModelKey)` 维护线程安全的滑动 EMA（如 `alpha = 0.1`，在 `IndexEmbeddingService` 内以有界 `ConcurrentDictionary<string, WindowCalibrationState>` 保存最近窗口比例 `estimatedWindowTokens = modelMaxTokens / max(1, rEma)`，乘安全系数 `0.95`，并设下限 `MinWindowTokens = 64` 与上限 `modelMaxTokens`）。
  - 发送批次前若 `estimatedTokens > effectiveBudgetTokens`：本地先调 `TokenCounter.TruncateToTokenBudget` 预裁剪到 `effectiveBudgetTokens`，再作为实际输入发送；按 §6.2.2 规则缓存键对应预裁剪后文本，返回状态标记 `TruncatedEmbedded` 并写降级注记（避免上游 400 后整批逐块重试 5 次的模型调用放大）。
  - 保留原有 `1/0.75/.../0.125` 阶梯作为预裁剪仍被拒的兜底（例如特殊字符/多语言分词突变导致本地估算偏差），两级防护不冲突。

#### 6.8.3 融合与参数评测实验（`KB-P2-03`）

- 复用项目既有评测服务与评测集运行框架（参照需求 06 FR-17.7 约束：不另建独立评测工具、基线策略与实验策略标签必须不同、单次覆盖“用例数 × 策略数”组合并共用并发闸与事件落库、报告可回放留档）。
- 固定评测集最小规模与构成建议（人工标注 ground truth 证据区间/页码/块 ID）：
  - 中文法规/合同制度 60 问（长条款跨段、精确数字条款）；
  - 双栏学术论文 60 问（含跨栏图表上下文、参考文献干扰）；
  - 纯扫描件 OCR 50 问（含低置信页、印章/旋转页）与混合文字层 PDF 30 问；
  - 跨页表格与 Excel 40 问；QA 问答对文档 30 问；邮件附件与 EPUB 30 问。合计 ≥ 300 问，其中显式标注“多跳/跨段推理”子集占比 ≥ 20%（对齐 FR-17.7 `MinMultiHopRatio` 口径）。
- 对比矩阵：默认基线（现状 `WeightedSum` + `VectorSimilarityWeight=0.3` + `CoarseTopK=512` + `RerankCandidateLimit=20`） vs RRF vs 向量权重 `[0.2, 0.3, 0.5]` vs `CoarseTopK`/`RerankCandidateLimit` 组合。每组记录 Recall@1/5/10/20、MRR、nDCG@10、引用页码准确率、引用区间准确率、误挂率、P50/P95 检索延迟、平均上下文 token、Rerank/Embedding 成本。
- 明确沿用需求 06 原则：离线小样本/启发式代理跑分只作方向参考，**不得代替真实 Embedding/Rerank 部署实测**；未在真实部署达到显著增益前，不修改默认权重与候选参数，也不默认打开 `IncludeCompiledChunks` 类混排。

### 6.9 RAPTOR 语义摘要树旁路变体（对应 `KB-P2-02`）

- **定位与默认状态**：编译旁路中的可选增强变体，开关 `Ai:Rag:Compile:RaptorEnabled`（全局默认 `false`）且建议支持库级覆盖（若加库级字段需改 `AiKnowledgeBase`、映射与编译设置 DTO；为控制 P2 范围，**一期只做全局开关 + 按指定评测库白名单或仅管理端对单库触发编译时临时启用**——更干净的做法是复用库级编译设置模式新增可空 `bool? RaptorEnabled` 到 `AiKnowledgeBase` 和编译 settings Bo/Vo，与 `GraphEnabled`/`OntologyEnabled` 三态开关完全同构！沿用既有三态覆盖模式最符合项目习惯，编译 settings 接口同步加一个字段并更新前端 settings 表单与契约）。
- **执行位置**：`AiKnowledgeCompileExecutor` 在结构树与页索引完成后、Wiki/Claim 之后（或作为独立阶段在 `claims` 之后、`graph` 之前/之后——放在所有主阶段之后、最终 `Complete` 之前最稳妥，避免它的耗时拖延核心结构产物就绪，但它与结构树仍在同一事务一次落库，符合“编译一次原子替换产物”模型）。若 RAPTOR 失败：
  - 按可选增强 best-effort 处理（对齐 FR-17.4 图谱失败不阻断索引的语义）：捕获非取消异常，将 `raptor` 变体标记为跳过（在编译状态/计数或扩展字段记录 `raptor_skipped` 与原因码），**保留已算好的结构树/页索引/Wiki/Claim/图谱正常落库**，不使整个文档编译失败；若是主动取消 `ct.IsCancellationRequested` 则直接向上抛走租约释放流程，绝不吞取消异常。
- **输入与零额外 Embedding 原则**：
  - 直接读取编译开始时加载的该代可见普通块（`ContentKind != placeholder`，且 `IndexGeneration == 本次编译代次`）对应的数据库向量（`VectorStatus` 为 `embedded`/`truncated_embedded` 且 `VectorDimension == model.Dimension`）。
  - 若有效向量覆盖率（有向量块数 / 参与聚类的非占位可见块总数）低于阈值常量（默认 `0.8`，作为内部常量即可）或块数 < `TreeOrder * 2`（块太少无需语义聚类）：跳过 RAPTOR 并记录 `raptor_low_vector_coverage`（26 字符 ≤ 32），不为了凑向量额外调用 Embedding 模型（避免不可控成本与向量空间偏移）。
- **聚类与摘要参数（全部进编译 digest）**
  - `RaptorTreeOrder`（默认 4，对应 `tree_order` 分支因子）、`RaptorMaxLevels`（默认 4）、`RaptorMaxSummaryTokens`（默认 512）。
  - 纯 C# 实现 watershed 聚类（对块向量先做 L2 归一化，按相似度阈值/传播分配聚类簇，层间递归聚合直到达到目标层数或簇数收敛；KMeans 或层次凝聚作为确定性备选，算法选定后用固定种子测试保证可复现）。
  - 摘要调用现有 `IAiModelCatalog` 默认 Chat 模型（与 `AiKnowledgeCompileExecutor` 当前解析 `summarizerKey` 同源），复用 `AiKnowledgeCompileLlmCache`（`Kind` 新增 `"raptor_summary"`，`PromptVersion` 用新的常量如 `"raptor-v1"`，缓存 key 纳入模型、prompt 版本、成员块内容哈希与 `RaptorMaxSummaryTokens`）。
  - 单节点摘要失败最多重试 3 次；单文档累计摘要失败节点数达到 3 个则中止本轮 RAPTOR（按上述 best-effort 跳过本变体）。
- **存储隔离（防污染现有结构树与 Wiki）**
  - `ai_knowledge_structure_node` 表新增 `tree_kind`（`string(16)` 非空，默认 `"structural"`）：现有结构树写 `"structural"`（常量 `TreeKindStructural`），RAPTOR 节点写 `"raptor"`（常量 `TreeKindRaptor`），父子 `ParentId` 只在同 `tree_kind` 内部关联。
  - **强制红线**：Grep 所有查询 `AiKnowledgeStructureNode` 的地方（`navigate_tree` 工具、图谱/编译产物读取器、Wiki 章节关联、运维统计），全部显式加上 `a.TreeKind == AiKnowledgeStructureNode.TreeKindStructural` 条件（除了明确处理 RAPTOR 树的新读取方法）。在 ArchTests 或模块测试加一个守卫测试：常规结构树读取查询结果不得包含 `tree_kind == raptor` 的节点。
  - RAPTOR 的 `ChunkRefsJson` 引用的是**叶子层对应的原始可见分段 ID**（非叶层节点摘要的 `ChunkRefsJson` 存其覆盖的叶子块并集或聚合区间摘要——建议非叶层存其所有后代叶子块 ID 去重后的有序列表并受长度上限保护，或单独在 `Summary` 存摘要、`ChunkRefsJson` 只存直接子节点引用并约定 RAPTOR 树节点类型区分；推荐：`RefId`/`ChunkRefsJson` 语义对 RAPTOR 叶节点存源 chunk ID 列表，内部节点存空或子树节点 ID，前端预览按 `nodeType` 区分）。为避免与现有 `ChunkRefsJson` 消费语义混淆，**RAPTOR 的源块追溯放在节点扩展 JSON 或叶子节点 `ChunkRefsJson` 中，且只通过专用的管理端预览参数读取，不进现有 `navigate_tree` 输出**。
- **检索接入纪律**
  - 本期 RAPTOR 产物只提供管理端只读下钻预览（`GET .../compile/artifacts?treeKind=raptor` 或独立只读预览参数）和评测接口消费；**不改写 `search_knowledge` 主召回、不默认注入 `navigate_tree`**。
  - 评测达标（复用 FR-17.7 评测链与阈值理念，新增独立阈值节如 `Ai:Replay:RaptorBenefit`，含 `MinMultiHopRatio`、`MinAnswerQualityLift`、`MinCitationAccuracy` 三键，全部登记 `config.manifest.json` 并写清 `decision` 级别）后，由产品决定是否开放 `navigate_tree` 对 RAPTOR 树的可选导航；未达标前永远默认关闭。

---

## 7. 数据库实体、映射与持久化设计（CodeFirst 一步到位）

### 7.1 `ai_knowledge_chunk` 变更

映射位置：`backend/modules/AIKnowledge/Core/Persistence/AiKnowledgeEntityMappings.cs`（`Map<AiKnowledgeChunk>` 段）；实体：`Core/Domain/AiKnowledgeChunk.cs`。
注意现有 `Position(n)` 编号：新增属性一律取该表当前未占用的最大 Position 之后顺延（先读映射文件尾部确认 `Position` 最大值，**严禁 Position 重复**，`CasUpdateFieldCoverageArchitectureTests` 与实体映射完整性测试会校验）。

| C# 属性 | 列名 | 类型与约束 | 默认值 / 常量 | 说明 |
| --- | --- | --- | --- | --- |
| `VectorStatus` | `vector_status` | `string`，非空，`StringLength(24)` | 属性初始 `= AiKnowledgeChunkVectorStatus.None`（新增常量 `"none"` 表示尚未尝试/无数据）；落库时按真实结果写入 | 闭合值：`none` / `embedded` / `truncated_embedded` / `skipped_blocks_budget` / `skipped_duration_budget` / `failed_window` / `not_applicable_hidden`（最长值 `not_applicable_hidden` 19 字符、`skipped_duration_budget` 23 字符，`StringLength(24)` 足够；建议放宽到 `StringLength(32)` 留余量） |
| `VectorReasonCode` | `vector_reason_code` | `string?`，可空，`StringLength(32)` | `null` | 缺向量或降级原因码：`blocks_budget` / `duration_budget` / `window_exhausted` 等；正常嵌入为 `null` |
| `VectorDimension` | `vector_dimension` | `int`，非空 | `0` | 有效向量时为模型维度（如 1024/1536），无有效向量固定写 `0`，SQL 过滤直接等值比较 |
| `ContentKind` | `content_kind` | `string`，非空，`StringLength(16)` | `ChunkContentKind.Text` | 闭合值：`text` / `table` / `placeholder` / `hidden_parent` |

索引与查询配合：
- 内置向量扫描现有 `Where` 已按 `IsVisible`、发布目标、`IndexGeneration`、游标 `Id` 过滤；新加 `VectorStatus` 和 `VectorDimension` 条件后行数更少，无需为低基数单列额外建大索引（避免每次分段批量写入拖慢索引）。确认现有 `(document_id, index_generation)` 或目标相关索引存在即可（实施时读 `AiKnowledgeEntityMappings` 中 `AiKnowledgeChunk` 的 `.Index(...)` 列表核对）。
- `AiKnowledgeIndexChunk`（写入模型）与 `AiKnowledgeChunk.Create(...)` 工厂方法签名加入上述字段；`IndexVectorPublisher` / 发布存储构造实体时逐字段传递。所有测试里 `AiKnowledgeChunk.Create(...)` 的调用点同步编译修正（测试辅助方法可集中构造带有效测试向量的默认实体，避免几百处测试手工改——可给测试 helper 集中封装，生产代码工厂参数保持显式必填）。

### 7.2 `ai_knowledge_compile_state` 变更

映射位置：`Persistence/Compile/AiKnowledgeCompileEntityMappings.cs:156-182`（`Map<AiKnowledgeCompileState>` 段）；实体：`Domain/AiKnowledgeCompileState.cs`（继承 `ConcurrencyEntity`，含 `Version`）。
**直接修改列名和语义，不做列重命名迁移脚本，开发/测试库直接重建**：

| C# 属性 | 列名（映射） | 类型 / 长度 | 可空 | 说明 |
| --- | --- | --- | --- | --- |
| `Id` | `id` | `long` PK | 否 | 保留 |
| `KnowledgeId` | `knowledge_id` | `long` | 否 | 保留 |
| `DocumentId` | `document_id` | `long` | 否 | 保留 |
| `Status` | `status` | `string(16)` | 否 | 闭合值不变：`pending/compiling/ready/failed/skipped` |
| `Stage` | `stage` | `string(16)` | 是 | 保留，补充 `raptor` 阶段值（`raptor` 5 字符可放下；若 P2 新增独立 stage 常量同步加） |
| `ArtifactDigest` | `artifact_digest` | `string(64)` | 是 | 替代原 `Digest`/`digest`：当前已落库产物的编译 digest |
| `RequestedSeq` | `requested_seq` | `long` | 否，默认 `0` | 最新入队意图序号，原子递增 |
| `StartedRunSeq` | `started_run_seq` | `long` | 否，默认 `0` | 当前/最近一次执行领取时的 `RequestedSeq` |
| `CompletedSeq` | `completed_seq` | `long` | 否，默认 `0` | 最近一次成功落库产物对应的 `RequestedSeq` |
| `RequestedForce` | `requested_force` | `bool` | 否，默认 `false` | 排队侧是否要求 force（抢占时拷入 `RunningForce` 后清零） |
| `RunningForce` | `running_force` | `bool` | 否，默认 `false` | 当前执行租约的 force 快照 |
| `Priority` | `priority` | `int` | 否，默认 `0` | 手动 10 / 自动 0（常量定义） |
| `TargetIndexGeneration` | `target_index_generation` | `int` | 否，默认 `0` | 请求目标索引代次 |
| `ArtifactIndexGeneration` | `artifact_index_generation` | `int` | 否，默认 `0` | 已生效产物的索引代次 |
| `RunToken` | `run_token` | `string(32)` | 是 | 本次执行唯一 fencing 令牌（Guid "N"） |
| `LeaseOwner` | `lease_owner` | `string(64)` | 是 | 抢占实例标识 |
| `LeaseUntil` | `lease_until` | `DateTime?` | 是（UTC） | 租约到期 UTC 时间；持久化用 UTC |
| `HeartbeatAtUtc` | `heartbeat_at` | `DateTime?` | 是（UTC） | 最近心跳 UTC |
| `NextRetryAtUtc` | `next_retry_at` | `DateTime?` | 是（UTC） | 下次可领取 UTC；立即领取写当前时间或 `null` |
| `AttemptCount` | `attempt_count` | `int` | 否，默认 `0` | 本轮目标已执行尝试次数 |
| `ErrorCode` | `error_code` | `string(48)` | 是 | 原 `StringLength(32)` 扩到 `48`（`MaxErrorCodeLength` 同步改 `48`），容纳 `retry_exhausted` 等分类码 |
| `ErrorMessage` | `error_message` | `string(1024)` | 是 | 保留 `MaxErrorMessageLength` |
| `ArtifactCountsJson` | `artifact_counts_json` | `string(-1)`（长文本） | 是 | 保留 |
| `StartedAtUtc` | `started_at` | `DateTime?` | 是 | 保留（命名与 `HeartbeatAtUtc` 风格对齐问题：保留原列名 `started_at` 与属性 `StartedAtUtc`，不节外生枝） |
| `FinishedAtUtc` | `finished_at` | `DateTime?` | 是 | 保留 |
| `Version` | `version` | `long`/`int`（沿用实体基类原类型） | 否 | 乐观锁，保留 `BuildUpdate` 中 `.Set(a => new AiKnowledgeCompileState { Version = a.Version + 1 })` 模式 |
| 审计与 `DelFlag` | 沿用原列名与 `Position` | 原样 | 原样 | 不删 |

索引调整（在 `mappings.Map` 内 `.Index(...)`）：
- 保留 `uk_ai_knowledge_compile_state_doc`（`knowledge_id,document_id`，唯一）。
- 新增 `idx_ai_knowledge_compile_claim`（`status,priority,next_retry_at`）——服务普通待领取任务扫描；以及 `idx_ai_knowledge_compile_lease`（`status,lease_until`）——服务过期 `compiling` 租约回收查询。索引字段数少、写入开销极低。

**CAS 字段覆盖门禁提醒**：`CasUpdateFieldCoverageArchitectureTests` 会扫描 CAS 更新的显式 `.Set` 是否覆盖全部业务字段。重构 `BuildUpdate` 时必须把上述每一个业务字段（除主键 `Id`、外键不变量字段按门禁豁免规则、审计字段按现有写法、`ImmutableFields` 按实体 XML 注释同步声明）全部 `.Set(...)` 显式列出，**禁止漏掉 `RequestedSeq`/`LeaseUntil`/`ArtifactIndexGeneration` 等新字段导致门禁红或字段未持久化**。实体属性 XML 注释写清哪些字段创建后不可变（若全部可变则无需 `ImmutableFields` 豁免）。

**领域方法重构**：`AiKnowledgeCompileState` 原来无 `runToken` 参数的 `MarkCompiling`/`MarkReady`/`MarkFailed`/`MarkSkipped` 改为与新的租约语义匹配的纯领域方法（如 `RequestNext(...)`、`MarkClaimed(runToken, ownerId, leaseUntil, nowUtc, forceSnapshot)`、`MarkRenewed(leaseUntil, nowUtc)`、`MarkCompleted(startedRunSeq, nextStatus, artifactDigest, indexGeneration, counts, finishedAtUtc)`、`MarkRetryOrFailed(...)`、`MarkReleasedPending(nowUtc)`），每个方法内聚维护字段一致性（例如 `MarkCompleted` 内同时设置 `ArtifactDigest`、`CompletedSeq` 和下一状态），避免调用方漏改某一个派生字段。领域方法中的 `nowUtc` 一律由调用方注入 `TimeProvider.GetUtcNow().UtcDateTime` 传入，实体内部不直接调静态时钟。

### 7.3 编译产物表与 `tree_kind`（为 P1/P2 隔离提前一次加列）

为避免 WP-7 上线 RAPTOR 时再改一次表结构，建议在 WP-2 重构编译表映射时一次性给 `ai_knowledge_structure_node` 加上 `tree_kind` 列（映射 `TreeKind`，`string(16)` 非空，默认 `AiKnowledgeStructureNode.TreeKindStructural` = `"structural"`）：
- WP-2 阶段所有结构树写入固定写 `"structural"`；现有结构树查询在 WP-2 阶段先不改动默认结果（默认列全是 structural），或同步加上 `TreeKind == "structural"` 显式过滤更稳妥。
- 产物读取一致性校验（在 `AiKnowledgeCompileArtifactReader` / 相关 Query Handler / 工具读取处实施）：
  - 读取某文档编译产物时，检查 `state.ArtifactIndexGeneration` 与文档当前 `IndexGeneration` 是否一致（以及 `ArtifactDigest` 非空）；不一致时按未就绪/过期处理：管理端预览返回当前产物但 `Vo` 带 `stale=true`（明确提示“产物基于旧索引代次，重编中”），而 `navigate_tree` 等面向检索/模型的工具在产物代次落后于当前已发布索引代次时按既有 `not_compiled` / 回退文本检索逻辑处理，**绝不把旧代次 `ChunkRefsJson` 拼到新代次分段上**。
- 图谱实体/关系/本体表与 `AiKnowledgeClaim` 的 `ChunkId` 引用同样依赖“编译输入严格按 `indexGeneration` 读取 + 代次落后时工具回退”机制保证，无需每张表再加 `IndexGeneration` 列（若图谱邻接表本身没有文档代次过滤查询且重编采用先删后插，事务内原子替换已保证表内只有一份产物；状态表 `ArtifactIndexGeneration` 是判断其新鲜度的唯一依据）。这一点在 §6.3.5/§6.3.6 闭环，不在多张派生表上冗余加列。

### 7.4 不允许出现的数据库变更形式

- 禁止新增 `db/migrations/*.sql`、`db/seeds/*.sql` 或任何 `.sql` 文件（`db/quartz/` 之外出现 SQL 直接触发 `SeedDataArchitectureTests` 红）。
- 不需要安装向导种子变更：本方案不新增菜单、不新增字典类型（向量状态/块类型等枚举若在管理端仅作标签展示且现有标签映射已豁免，不强行加种子字典；**若新增业务枚举用于下拉筛选或表格标签且触发前端 `check:dict-hardcode`，必须走字典类型并同步种子与 `DictEnum`**——实施时先检查现有分段/编译状态标签是否已有字典或白名单，优先复用现有模式，不制造无谓的新字典种子）。

---

## 8. API、CQRS 消息、契约与前端联动设计（重点覆盖 `KB-P0-09`）

### 8.1 后端 HTTP 路由与权限（尽量保持 URL 与权限码稳定，收敛 DTO）

| 端点 | 当前实现方式 | 改造后实现方式 | 权限与日志要求 |
| --- | --- | --- | --- |
| `POST /ai/knowledge/{id:long}/recompile` | Controller 直接 `compiler.RecompileAsync(id, null, force, ct)` | Controller 改 `mediator.Send(new RecompileAiKnowledgeCompileCommand(id, null, force), ct)`，显式返回 `R<AiKnowledgeCompileEnqueueResult>` | 权限码保持 `ai:knowledge:document:reprocess` 不变；保留现有 `[OperLog("整库重新编译", ...)]`；`RecompileAiKnowledgeCompileCommand` 实现 `ITransactionalCommand` |
| `POST /ai/knowledge/{id:long}/documents/{documentId:long}/recompile` | 同上，传单文档 ID | 同上，传 `documentId` | 权限码与 `[OperLog]` 保持不变 |
| `GET /ai/knowledge/{id:long}/compile/health` | `compiler.GetHealthAsync` → `compileStore.LoadHealthAsync` | 数据源改为重构后的状态行（join 文档 `IndexGeneration`、`Status`），返回扩展后的 `AiKnowledgeCompileHealthVo`；查询若封装为 Query Handler 必须放 `Core/ReadModels` | 权限码保持 `ai:knowledge:document:list`；保留 `[OperLog]`（业务 GET 需声明 `[OperLog]`，沿用现状） |
| `GET /ai/knowledge/{id:long}/compile/settings` 与 `PUT .../compile/settings` | 已有三态开关读写；`UpdateAiKnowledgeCompileSettingsCommand` 当前仅为 `ICommand<...>`（未标 `ITransactionalCommand`），Handler 在 `store.UpdateAsync` 提交后调用 `compiler.RecompileAsync(..., force: true)` 写内存通道（`Application/Commands/AiKnowledgeCompileSettingsCommands.cs`） | P2 若启用 RAPTOR 库级三态开关，`AiKnowledgeCompileSettingsBo`/`Vo` 与设置 Command 末尾追加 `bool? RaptorEnabled`（保持现有位置参数顺序，新参数放最后并带默认值）。`UpdateAiKnowledgeCompileSettingsCommand` 改为实现 `ITransactionalCommand`；Handler 内**不再调用 `compiler.RecompileAsync`**，而是在与 `store.UpdateAsync` 相同的事务内直接调用 `IAiKnowledgeCompileStore.RequestAsync` 持久化整库 `force=true` 任务意图；若有效编译总开关被关闭，在同一事务内把该库处于 `pending` 的任务批量置为 `skipped(compile_disabled)` | 权限与 `[OperLog]` 不变；开关落库与重编任务意图同事务提交，杜绝“开关已改但任务未入队”或“开关已关但旧任务继续排队” |

| `GET /ai/knowledge/{id:long}/documents/{documentId:long}/compile/artifacts` | 返回结构树/页索引/Wiki 聚合 | 增加可选 `[FromQuery] string? treeKind`（默认只返回 `structural`；`raptor` 仅在 P2 实现后可用，非法值抛参数校验错误）；返回 VO 增加 `artifactDigest`、`artifactIndexGeneration`、`stale`、`targetReady` 等明确字段 | 权限码保持 `ai:knowledge:document:list` 不变 |
| `GET /ai/knowledge/limits` | 返回 `MaxDocumentBytes, AllowedExtensions, Media...` | 结构保持，文档注释与前端使用口径按 §6.7 明确 `AllowedExtensions` 为唯一文档解析白名单 | 不变 |

> **已核实的 `AiKnowledgeCompileRequestChannel` 全量引用点（WP-2 必须全部清零，Grep 复核）**：
> - 生产代码 4 处（除通道类自身）：`Core/AiKnowledgeModule.cs`（`AddSingleton<AiKnowledgeCompileRequestChannel>()`）、`Application/Indexing/Stages/IndexCompileStage.cs`（构造注入并写入）、`Application/Compile/AiKnowledgeCompiler.cs`（构造注入，`RecompileAsync` 内循环 `EnqueueAsync`）、`Jobs/AiKnowledgeCompileDispatcher.cs`（构造注入并消费）。
> - 间接调用链 1 处：`Application/Commands/AiKnowledgeCompileSettingsCommands.cs` 的 Handler 调 `IAiKnowledgeCompiler.RecompileAsync(..., force: true)`。
> - 测试组合根 1 处：`backend/tests/MudAdmin.Modules.AiKnowledge.Tests/Testing/AiKnowledgeComposition.cs` 中 `new IndexCompileStage(new AiKnowledgeCompileRequestChannel(), ...)`。
> - `AiKnowledgeBasicCommands.cs` 已核实是**拒绝**通用更新携带 `CompileEnabled` 等编译开关（要求走编译设置入口），该保护逻辑保留，并在新增 `RaptorEnabled` 库级字段时同步加入拒绝列表。

### 8.2 契约 DTO 重构（`backend/framework/MudAdmin.Api.Contracts/AI/AiKnowledgeCompileContracts.cs`）

项目未发布，直接改属性名与类型，不保留 `[Obsolete]` 旧属性：

```csharp
// 重编持久化接收结果：Status 只表达是否接受本次入队请求，与文档编译状态机解耦
public sealed record AiKnowledgeCompileEnqueueResult(
    bool Accepted,
    int AcceptedCount,      // 新写入或从非活跃态转为待执行的任务数
    int CoalescedCount,     // 合并进已有排队/执行中任务的数量
    string Status,          // "accepted" | "disabled"
    string Message);        // 中文摘要，例如 "已登记 12 篇文档编译任务（其中 3 篇合并进排队任务）"

public sealed record AiKnowledgeCompileArtifactCounts(
    int StructureNodes,
    int PageIndexRows,
    int WikiEntries,
    int GraphEntities = 0,
    int GraphRelations = 0,
    int OntologyAssertions = 0,
    bool GraphSkipped = false,
    bool OntologySkipped = false,
    int Claims = 0,
    int SemanticTreeNodes = 0); // 若 P2 计数独立字段则加在最后并带默认值，与实体 GetArtifactCounts 序列化行同步

public sealed record AiKnowledgeCompileStateVo(
    string DocumentId,              // 雪花 ID 直接字符串（也可后端 long + 全局转换器，但此处显式 string 最干净，与前端一致）
    string FileName,
    string Status,                  // 目标调度状态：pending / compiling / ready / failed / skipped
    string? ArtifactDigest,         // 替代原 Digest
    string? Stage,
    string? ErrorCode,
    string? ErrorMessage,
    AiKnowledgeCompileArtifactCounts Counts,
    string RequestedSeq,            // long 转字符串，前端只作相等比较/展示，不 Number() 运算
    string CompletedSeq,
    int TargetIndexGeneration,
    int ArtifactIndexGeneration,
    bool ArtifactAvailable,         // 是否存在已落库的编译产物
    bool TargetReady,               // 当前目标代次编译已就绪（Status==ready && CompletedSeq==RequestedSeq && 代次一致）
    int AttemptCount,
    DateTime? NextRetryAtUtc,
    DateTime? LeaseUntil,
    DateTime? StartedAtUtc,
    DateTime? FinishedAtUtc);

public sealed record AiKnowledgeCompileHealthVo(
    string KnowledgeId,
    bool CompileEnabled,
    bool CompileOverridden,
    bool GlobalCompileEnabled,
    int DocumentCount,
    int ReadyCount,           // 状态为 ready 的行数（兼容汇总）或定义为 TargetReady==true 的文档数——推荐直接定义为 TargetReady 文档数并在注释写明
    int FailedCount,
    int PendingCount,         // 未终结请求总数（pending + compiling），保持现有 PendingCount 汇总范围
    int QueuedCount,          // 新增细分：纯排队 pending 数
    int CompilingCount,       // 新增细分：compiling 数
    int SkippedCount,
    IReadOnlyList<AiKnowledgeCompileStateVo> Details);
```

- `ReadyCount` 口径明确写注释并与前端文案一致：建议 `readyCount` = `targetReady == true` 的文档数（“当前索引代次已完成编译的文档数”），用户看到的数字才不会因为旧代次遗留 `ready` 状态虚高；`details` 中每行另用 `artifactAvailable` 表达是否有旧产物可用。`ArtifactCounts` 的内部私有 `CountRow`（在 `AiKnowledgeCompileState.cs` 中 `[NonPersistentDomainType]`）同步加 `SemanticTreeNodes`（可选，P2 用），序列化用 `JsonDefaults.Storage`（注意 `GetArtifactCounts()` 现在手写 `System.Text.Json.JsonSerializer.Deserialize<CountRow>(..., JsonDefaults.Storage)` 保留即可，不新增 `new JsonSerializerOptions`）。
- 错误码常量 `AiKnowledgeCompileErrorCodes` 新增：`RetryExhausted = "retry_exhausted"`、`LeaseExpired = "lease_expired"`、`DocumentNotReady = "document_not_ready"`（若用于失败分类；长度均 ≤ 32），放在 `MudAdmin.Api.Contracts.AI` 供后端与测试共用。

### 8.3 前端类型与共享契约收敛（`@mud/contracts` 为唯一来源）

已核实 `frontend/packages/contracts/src/ai/knowledge-compile.ts` 文件头声明自己是“三端唯一类型来源”，但 `frontend/admin/src/api/ai/knowledge/model.d.ts` 也命中了 `AiKnowledgeCompileEnqueueResult`。实施时先 Read `model.d.ts` 与 `admin/src/api/ai/knowledge/index.ts` 确认 `model.d.ts` 是 `export type { ... } from '@mud/contracts'` 还是本地重复声明：
- 若是本地重复声明：删除重复 interface，改为从 `@mud/contracts` re-export（或在 API 函数签名中直接引用 `@mud/contracts` 类型），避免“改了一个文件、页面实际用另一个文件类型”的假修复。
- 若已是 re-export：只改 `packages/contracts/src/ai/knowledge-compile.ts` 和必要的调用方适配。

`frontend/packages/contracts/src/ai/knowledge-compile.ts` 具体修改：

```ts
export type AiKnowledgeCompileId = string; // 与后端雪花 ID 字符串契约严格对齐；排查所有把该类型当 number 用的地方

export type AiKnowledgeCompileStatus =
  'compiling' | 'failed' | 'pending' | 'ready' | 'skipped';

/** 重编请求接收状态（后端入队结果 status 字段，与编译状态机分离） */
export type AiKnowledgeCompileEnqueueStatus = 'accepted' | 'disabled';

export type AiKnowledgeCompileErrorCode =
  | 'budget_exhausted'
  | 'compile_disabled'
  | 'document_not_ready'
  | 'failed'
  | 'lease_expired'
  | 'model_unavailable'
  | 'parse_empty'
  | 'retry_exhausted';

export interface AiKnowledgeCompileArtifactCounts {
  structureNodes: number;
  pageIndexRows: number;
  wikiEntries: number;
  claims?: number;
  graphEntities?: number;
  graphRelations?: number;
  ontologyAssertions?: number;
  graphSkipped?: boolean;
  ontologySkipped?: boolean;
  semanticTreeNodes?: number;
}

export interface AiKnowledgeCompileStateVo {
  documentId: string;
  fileName: string;
  status: AiKnowledgeCompileStatus;
  artifactDigest?: null | string;
  stage?: null | string;
  errorCode?: AiKnowledgeCompileErrorCode | null | string;
  errorMessage?: null | string;
  counts: AiKnowledgeCompileArtifactCounts;
  requestedSeq: string;
  completedSeq: string;
  targetIndexGeneration: number;
  artifactIndexGeneration: number;
  artifactAvailable: boolean;
  targetReady: boolean;
  attemptCount: number;
  nextRetryAtUtc?: null | string;
  leaseUntil?: null | string;
  startedAtUtc?: null | string;
  finishedAtUtc?: null | string;
}

export interface AiKnowledgeCompileHealthVo {
  knowledgeId: string;
  compileEnabled: boolean;
  compileOverridden?: boolean;
  globalCompileEnabled?: boolean;
  documentCount: number;
  readyCount: number;
  failedCount: number;
  pendingCount: number;
  queuedCount: number;
  compilingCount: number;
  skippedCount: number;
  details: AiKnowledgeCompileStateVo[];
}

export interface AiKnowledgeCompileEnqueueResult {
  accepted: boolean;
  acceptedCount: number;
  coalescedCount: number;
  status: AiKnowledgeCompileEnqueueStatus;
  message: string;
}
```

- 兼容性连带修改（用 `pnpm typecheck` 一次性暴露全部编译错误，逐点修正，**禁止用 `as any` 绕过类型检查**）：
  - Grep 前端所有用到 `.digest`（编译状态 VO 上的）改为 `.artifactDigest`；用到 `AiKnowledgeCompileEnqueueResult` 的地方改读 `acceptedCount`/`coalescedCount`/`status`（`status === 'accepted'` 表示已落库接收，`'disabled'` 表示编译未启用）。
  - 检查 `@mud/ai` 或 `@mud/core` 是否引用编译契约（文件头注释提到 `@mud/core/ai`、`@mud/ai/views` 引用该文件），若有消费方一并更新。

### 8.4 编译健康轮询与面板交互修正

`frontend/admin/src/views/ai-knowledge/workspace/composables/use-compile-health.ts`：

- 当前问题：`compilingCount` 只统计 `status === 'compiling'`，`restartPolling` 仅在 `compilingCount > 0` 时启动定时器。新队列模型下，入队后状态先是 `pending`（排队可能持续数秒到数十秒），若只盯 `compiling` 会在领取前停止轮询。
- 改为计算 `activeTaskCount`：
  `details.filter(item => item.status === 'pending' || item.status === 'compiling').length`。
- `restartPolling` 条件改为 `activeTaskCount > 0` 才启动 `setInterval`；当没有任何 `pending`/`compiling` 时停止轮询（`failed`/`skipped` 不自动无限重试刷接口，等用户操作或 `refreshToken` 变化触发单次 `load()`）。
- 保留该 composable 已有的优秀实践：5s 默认间隔、`lastRefreshedAt`/`lastRefreshedText` 展示最后更新时间、静默刷新失败保留旧快照不中断盯守、`document.visibilityState === 'hidden'` 暂停轮询、回前台立即补拉、`onActivated`/`onDeactivated` 启停与首挂去重（这些完全符合前端 AGENTS 实时刷新规范，不要推倒重写）。
- `restartPolling` 的 `watch` 源同步改为 `activeTaskCount`；每次手动点击重编接口成功后立即 `await load(true)` 拉一次最新快照（新队列已同步落库为 `pending`，所以这次拉取必定能立刻看到 `pending` 行并触发 `watch` 启动轮询，彻底解决“点完没反应”）。

`frontend/admin/src/views/ai-knowledge/workspace/compile-panel.vue`：

- 顶部汇总区展示：已就绪目标（`readyCount` / `documentCount`）、排队中（`queuedCount`）、编译中（`compilingCount`）、失败（`failedCount`）、跳过（`skippedCount`）；保留最后更新时间与手动刷新按钮。
- 状态列区分展示（不混淆旧产物与目标状态）：
  - 当 `row.targetReady` 为 true：绿色/成功标签“目标已就绪”；
  - 当 `row.status` 为 `pending` 或 `compiling`：显示“排队中”/“编译中”，若 `row.artifactAvailable` 为 true 在副文案或 tooltip 提示“上一代产物可用”（文案走 i18n）；
  - 当 `row.status` 为 `failed`：显示错误码中文说明与 `errorMessage`，若 `nextRetryAtUtc` 非空显示下次自动重试时间（精确到秒）；
  - 详情展开增加：目标索引代次（`targetIndexGeneration`）、产物索引代次（`artifactIndexGeneration`）、尝试次数（`attemptCount`）与最近心跳/租约到期时间（运维排障信息，不挤主表格列，放展开行或详情抽屉，注意组件行数预算）。
- 手动重编点击后提示消息：优先使用后端返回的 `message`（后端已含 `acceptedCount`/`coalescedCount` 中文说明），或前端用 `acceptedCount`/`coalescedCount` 拼 `t('...', { count, coalesced })`（若用 i18n 插值，zh-CN 与 en-US 同步加词条）。
- 组件预算与字典硬编码门禁：
  - 修改 SFC 时若文件接近 `component-budgets.json` 上限（默认 SFC 600 行 / script setup 250 行），把状态标签/详情展开区拆为子组件或提取纯展示 composable，**不要通过改大 `component-budgets.json` 数字掩盖超限**。
  - 业务状态/原因码的中文标签不要新增会触发 `check:dict-hardcode` 的 `*Options` 数组或 `*Keys: Record<string, string>` 映射字面量；沿用面板已有的标签渲染方式，或写 `switch (code)` 函数返回 `t('...')` 分支。若现有面板已有 `Record` 映射且已在白名单，保持原模式并新增对应 i18n 词条。
- 文档上传组件（`admin` 及文档中心 `home` 导入弹窗若有）：
  - 用 `limits.allowedExtensions` 驱动 `accept` 和拖拽本地校验；不支持 `.doc/.xls/.ppt` 时本地提示走 i18n 中文/英文词条。
- 国际化文件同步：
  - 修改/新增词条放在 `frontend/packages/foundation/src/i18n/langs/zh-CN/pages/ai/knowledge.json` 与 `.../en-US/pages/ai/knowledge.json`（沿用既有文件与命名空间，不新建未在 `namespaces.json` 注册的命名空间）。
  - 业务工作台 `home` 若有独立语言包命名空间需求，按 `check:i18n-namespaces` 规则放对应命名空间文件；共享包 `@mud/contracts` 只有类型不含用户文案，无需加语言包。

### 8.5 OpenAPI、权限与共享夹具基线更新顺序

1. 后端先完成 DTO/Controller/Command 变更并编译通过。
2. 权限码未新增（全部复用 `ai:knowledge:document:reprocess`、`ai:knowledge:document:list`、`ai:knowledge:query`、`ai:knowledge:edit` 等已有权限码），因此 `permissions.baseline.json` 不应变化；若评审后确实新增了权限码，必须先更新该基线再执行 `pnpm gen:permissions` 生成前端权限常量（禁止手改生成文件）。
3. 运行 `./tools/contract-gate.ps1` 确认 OpenAPI diff 仅为本次预期变更；审查无误后运行 `./tools/contract-gate.ps1 -UpdateBaseline` 更新 `openapi.baseline.json`，**人工审阅 diff 后再提交**。同时检查 OpenAPI 6 分组归属不变（知识库控制器原有分组不受影响，`ContractTests` 校验各分组并集等于全量 `v1`）。
4. `AiKnowledgeCompileEnqueueResult` 等 DTO 若出现在 `docs/contracts/*.json` 共享夹具或黄金报文快照中，按测试提示同步更新，**绝不移动、改名或删除 `docs/contracts/*.json` 文件**。
5. 前端契约改完后在 `frontend/` 下跑 `pnpm check:api-drift`，确认前端静态端点全部命中新 OpenAPI 基线。
6. 已核实 `frontend/admin/src/api/ai/knowledge/model.d.ts` 对编译相关类型本来就是 `export type { ... }` re-export（注释明确为避免改写 admin 内部 import 路径）。因此 WP-2 只需修改 `packages/contracts/src/ai/knowledge-compile.ts`，并在 `model.d.ts` 的 re-export 列表中按需补上新导出的 `AiKnowledgeCompileEnqueueStatus`；**不要**在 `model.d.ts` 新建平行 interface。`admin/src/api/ai/knowledge/index.ts` 中的接口路径字符串不变（因 URL 未变），所以 `check:api-drift` 主要受后端 OpenAPI 基线更新驱动。

---

## 9. 配置与版本治理（一步到位清理与登记）

### 9.1 删除的配置键与类

| 删除对象 | 位置 | 清理动作与门禁检查 |
| --- | --- | --- |
| `AiRagOptions.ChunkCoordinateStrict` 属性及配置键 `Ai:Rag:ChunkCoordinateStrict` | `backend/framework/MudAdmin.SharedKernel/Options/AiOptions.cs`；`backend/config.manifest.json`（若有叶子键）；`backend/appsettings*.json`；`AiKnowledgeConfigRules`（若引用） | 全部删除；全局 Grep `ChunkCoordinateStrict` 必须为 **0 命中**（测试代码里的赋值一并删除，改为验证恒开行为）；`ConfigManifestArchitectureTests` 会双向校验清单与叶子键，漏删 manifest 或代码属性都会红 |
| `AiKnowledgeCompileRequestChannel` 类及 DI 注册 | `Core/Events/AiKnowledgeCompileRequestChannel.cs`、`Core/AiKnowledgeModule.cs` | 文件物理删除，注册语句删除；内存通道容量参数（构造函数 `capacity = 1000`）随之消失，不设替代内存容量配置 |

### 9.2 新增配置键清单（全部登记 `backend/config.manifest.json`）

配置读取只用 `Configure<T>` + `IOptions<T>`（编译配置放 `AiRagOptions.Compile` 子选项类，Embedding usage 校准开关放 `AiRagOptions` 或对应子节）。禁止 `configuration["..."]` 裸读（`ConfigConsumptionArchitectureTests` 白名单仅 4 个文件，本方案绝不新增裸读文件）。

所有共享默认键写 `backend/appsettings.Shared.json`（宿主差异默认值按 `ConfigConsumptionArchitectureTests` 允许的宿主差异规则写入对应宿主 `appsettings.json`，或统一代码默认值 + 宿主覆盖，实施时先跑 `ConfigConsumptionArchitectureTests` 验证分层合法）：

| 配置键 | 类型 | 默认值 | 范围 / 跨键校验（加入 `AiKnowledgeConfigRules` 或对应 Validator） | `level` | consumer（清单必填） | 生效工作包 |
| --- | --- | --- | --- | --- | --- | --- |
| `Ai:Rag:Compile:DispatchEnabled` | `bool` | `AiWorker` / `Worker` 为 `true`；`Api` 默认 `false`（若 `Single` 部署且 Api 自执行索引，则启动自检要求该值为 `true` 或至少存在自执行消费循环，否则报配置一致性错误提示） | 配合宿主切片检查；无人消费的显式配置风险在自检中提示 | `wiring`（清单注明“由宿主组合根/部署拓扑控制是否启动拉取循环”） | `AiKnowledgeCompileDispatcher` / 组合根扩展 | WP-2 |
| `Ai:Rag:Compile:WorkerConcurrency` | `int` | `2` | `1` ~ `16` | `decision` | `AiKnowledgeCompileDispatcher` | WP-2 |
| `Ai:Rag:Compile:PollIntervalSeconds` | `int` | `2` | `1` ~ `60` | `decision` | `AiKnowledgeCompileDispatcher` | WP-2 |
| `Ai:Rag:Compile:LeaseSeconds` | `int` | `300` | `60` ~ `3600`；必须满足 `LeaseSeconds >= 60` 且大于 3 倍预期单次心跳间隔 | `wiring` | `AiKnowledgeCompileDispatcher` / `IAiKnowledgeCompileStore` | WP-2 |
| `Ai:Rag:Compile:MaxAttempts` | `int` | `5` | `1` ~ `20` | `decision` | `AiKnowledgeCompileExecutor` / `AiKnowledgeCompileStore` | WP-2 |
| `Ai:Rag:Compile:BaseRetryDelaySeconds` | `int` | `15` | `1` ~ `300`，且退避上限建议常量不超过 30 分钟 | `decision` | `AiKnowledgeCompileStore` | WP-2 |
| `Ai:Rag:Compile:RaptorEnabled` | `bool` | `false` | 库级三态开关默认 `null` 继承全局；FR-17 收益闸门未达标不改为 `true` | `decision` | `AiKnowledgeCompileExecutor` | WP-7 |
| `Ai:Rag:Compile:RaptorTreeOrder` | `int` | `4` | `2` ~ `16` | `decision` | RAPTOR 聚类器 | WP-7 |
| `Ai:Rag:Compile:RaptorMaxLevels` | `int` | `4` | `1` ~ `8` | `decision` | RAPTOR 聚类器 | WP-7 |
| `Ai:Rag:Compile:RaptorMaxSummaryTokens` | `int` | `512` | `128` ~ `2048` | `decision` | RAPTOR 摘要器 | WP-7 |
| `Ai:Rag:EmbeddingUsageCalibrationEnabled` | `bool` | `false` | 无额外跨键约束 | `decision` | `IndexEmbeddingService`（P2 阶段接入判断） | WP-7 |

若 P2 新增 `Ai:Replay:RaptorBenefit` 三个收益阈值键（`MinMultiHopRatio` / `MinAnswerQualityLift` / `MinCitationAccuracy`），同样必须逐叶写入 `config.manifest.json`（`level: decision`，consumer 写评测收益判定类全名）并加数值范围校验，否则 `ConfigManifestArchitectureTests` 红。

### 9.3 digest、缓存与契约版本号变更汇总

| 版本锚点 | 现值 | 新值 | 变更原因 | 旧版本兼容策略 |
| --- | --- | --- | --- | --- |
| `IndexDigest.DigestSchemaVersion` | `6` | `7` | 分块配置序列化改为消费 `EffectiveChunkingSpec` 规范化投影，不再手写管线中和规则 | 不读取旧 digest；上线全量重建索引，旧 `IndexDigest` 字段清空后重算 |
| `IndexDigest.ChunkKernelVersion` | `3` | `4` | 显式 `ContentKind` 与 QA 回落、父子区间不变量进入分块产出语义 | 不兼容旧分段，全量重建 |
| `IndexDigest.EmbeddingInputContractVersion` | `1` | `2` | 明确向量文本与 `EmbeddingInputJson` 同源契约版本锚点升代（内容规则本身保持 `AiChunkVectorText` 一致） | 旧 `embedding_input` 不作为复用依据 |
| 编译 digest 版本（`AiKnowledgeCompileDigest` 内部 schema/版本常量，FR-15 现称 v4） | `4`（以代码实际常量名为准） | `5` | 输入严格绑定 `IndexGeneration` 读取；新增 `tree_kind` / 可选 `Raptor` 开关与聚类参数、`PromptVersion` | 不兼容旧编译产物；清表重建后全量重编 |
| Embedding 缓存键命名空间 | 原文裸字符串 / `__mud_filename__:` 前缀 | `"mud-emb-v2"` / `"mud-emb-filename-v2"` 哈希键 | 隔离旧污染缓存键，键与模型实际输入绑定 | 旧 Redis 键不命中，部署时可顺手清缓存前缀，或靠 TTL 自然过期 |
| 索引/编译接口契约 | 现有 VO/DTO 字段集 | 按 §8.2 重构字段集 | 字段语义明确、消除类型漂移 | 直接更新 OpenAPI 基线并人工审 diff，无旧接口双跑 |

---

## 10. 分阶段实施工作包（依赖、文件清单、测试与完成定义）

> 排期说明：以下为单人高级后端/全栈工程师的净工作量估算（单位：人日），团队并行时可按 WP 依赖图压缩日历时间。所有工作包合并完成后执行一次统一的全量清库重建（§12），不需要每个 WP 单独做老数据迁移。

### 10.1 依赖图与里程碑

```text
WP-0（复现测试与基线确认，2d）
  ├─→ WP-1（向量缓存/状态/加权/同步统一，5~7d）──┐
  └─→ WP-2（编译 DB 队列/租约/事务/契约前端，7~9d）┤（WP-1 与 WP-2 在仓储层文件交集小，可并行；IndexDigest/Pipeline 集成点先约定接口）
                                                  ├─→ WP-3（EffectiveChunkingSpec / 坐标 / 容量，4~5d）
                                                  │     └─→ WP-4（父子提升 token 预算，2~3d）
                                                  └─→ WP-5（PDF 分栏与护栏清洗，7~10d，独立框架层可全程并行）
  WP-6（格式白名单前置 + 需求 06 基线同步，2~3d，在 WP-1/2/3 接口稳定后收口）
  WP-7（评测集 + P2 收益增强，10d+，依赖 WP-1/3/4 完成后的稳定链路；默认全关）
```

里程碑建议：
- **M1（P0 正确性闭环）**：WP-0 + WP-1 + WP-2 合入，`gate.ps1` Fast 门禁绿，P0 缺陷复现用例全部转绿。
- **M2（P1 发布候选）**：WP-3 + WP-4 + WP-5 + WP-6 合入，需求 06 同步完成，OpenAPI 基线更新审查完毕，前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿，后端发布前 `./tools/gate.ps1 -Profile Full` 跑完（环境缺失项按规则 `Skip.If`）。
- **M3（评测基线与可选增强）**：WP-7 完成真实环境基线评测报告留档；P2 特性是否调整默认开启由产品依据报告裁决，未达标保持默认关闭。

### 10.2 `WP-0` 复现测试与基线确认（2 人日）

**目标**：在改动前把核心缺陷写成可重复失败的测试，证明根因诊断准确；记录未改代码时的门禁基线（避免把既有 warning/既有失败算到本次头上）。

- 动作：
  1. 在 `backend/` 跑 `./tools/gate.ps1`（或至少 `dotnet build MudAdmin.slnx` + `MudAdmin.Modules.AiKnowledge.Tests` + `MudAdmin.UnitTests`），记录基线结果。
  2. 先写以下最小复现测试（允许先因暴露 bug 失败，随 WP-1/WP-2 一并转绿；若与功能改造同一 PR 提交，可在 PR 描述中附改造前失败截图/日志）：
     - `KB-P0-01`：Fake `IEmbeddingClient` 第一次对长文抛“输入超长”异常、对短候选返回向量；第二次用相同长原文调 `EmbedTextsAsync` 并断言缓存命中时返回向量应与第一次相同——更直接的断言是检查 `IEmbeddingCache.SetManyAsync` 收到的键：**修复前会以未裁剪原文为键收到裁剪向量（断言应不包含原文键，改造前失败）**。
     - `KB-P0-02`：Fake `IEmbeddingClient` 记录收到的 `inputs` 内容，断言文件名向量调用传入的是纯 `"报告.pdf"` 而非 `"__mud_filename__:报告.pdf"`（改造前失败）。
     - `KB-P0-03`：预算 `MaxBlocks=1` 给 3 个可见块嵌入且 `FileNameEmbdWeight=0.2`，断言不抛异常且第 2、3 块状态为 `skipped_blocks_budget`（改造前抛 `ServiceException`）；构造一行 `Vector=[]` 的可见分段跑 BuiltIn 检索，断言不抛且跳过该行（改造前抛 `InvalidOperationException`）。
     - `KB-P0-06`：不启动 Dispatcher，仅调用管理端重编服务，断言数据库 `ai_knowledge_compile_state` 立即出现 `Status=pending` 的记录（改造前无记录，只进内存通道）。
     - `KB-P0-07`：模拟任务 A 领取后，新任务 B 抢先完成；再让 A 调 `Complete`/`Fail`，断言 B 的产物和 `Ready` 状态未被改动（改造前 A 的 `Complete` 先删插产物导致断言失败，`Fail` 在非 Ready 时也会覆盖）。
     - `KB-P0-08`：编译 `LoadChunksAsync` 在不同 `IndexGeneration` 存在数据时只返回指定代次分段（改造前返回全部 `IsVisible` 行）。
     - `KB-P0-09`：前端 `compile-panel.test.ts` / composable 测试：给定详情含 `status='pending'` 文档，断言定时器启动并在间隔后调用健康接口（改造前 `compilingCount===0` 不启动定时器）。

### 10.3 `WP-1` 向量计算、缓存与缺向量治理（5~7 人日，覆盖 `KB-P0-01` ~ `KB-P0-05`）

**前置**：无（可与 WP-2 并行）。注意 `IndexDigest` 版本号统一在 WP-3 升 v7，WP-1 阶段先保持编译可运行，WP-3 一次升版。

**后端改动文件清单（精确到已核实路径）**：

- 契约层（`backend/framework/MudAdmin.Api.Contracts/`）：
  - `AI/IEmbeddingCache.cs`：改为 `GetManyAsync(string modelKey, IReadOnlyList<string> cacheKeys, ...)` 返回 `IReadOnlyDictionary<string, CachedEmbedding>`，新增 `CachedEmbedding` record；删除旧重载。
  - `AI/IEmbeddingClient.cs`：`AiEmbeddingResult` 末尾追加可选 `int? PromptTokens = null`。
- 缓存与模型客户端实现（`backend/framework/MudAdmin.AI/`）：
  - `Caching/DistributedEmbeddingCache.cs`：适配 `CachedEmbedding` 值读写（用 `JsonDefaults.Storage` 或带版本号的小信封格式；确认 Redis 键包含传入 `cacheKey`，若用哈希结构分桶则对 value 序列化加格式版本字节，确保旧值反序列化失败时按未命中处理而非抛异常）。注册处 `AiServiceCollectionExtensions.cs` 已核为 `AddScoped<IEmbeddingCache, DistributedEmbeddingCache>()`，无需改 DI 生命周期。
  - Grep 所有实现 `IEmbeddingClient` 的类（`backend/framework/MudAdmin.AI/` 下 OpenAI 兼容等实现）与 `new AiEmbeddingResult` 位置：解析 `usage.prompt_tokens` 填入 `PromptTokens`（P0 仅透传）。
- `AIKnowledge.Core` 领域/映射/应用：
  - `Domain/AiKnowledgeChunk.cs`：新增 `VectorStatus`、`VectorReasonCode`、`VectorDimension`、`ContentKind`（`ContentKind` 也可提前在 WP-1 一并加列，避免 `AiKnowledgeChunk` 映射改两轮——**推荐 WP-1 一次性加齐这 4 个列**，WP-3 只改各 Chunker 给 `ContentKind` 赋值逻辑，默认先写 `"text"`）。新增 `AiKnowledgeChunkVectorStatus` 与 `ChunkContentKind` 常量类。
  - `Persistence/AiKnowledgeEntityMappings.cs`：显式映射上述 4 列（顺延 `Position`）。
  - `Application/Indexing/Stages/IndexEmbeddingService.cs`：
    - 新增 `EmbeddingCacheKeyFactory`（或独立文件同目录）；
    - 内部批量方法分离 `cacheKeys` 与 `inputTexts`；裁剪向量只按裁剪候选文本哈希键写入缓存（值带 `Truncated=true, EffectiveTokens`），原文键绝不写裁剪结果；批次完成即写缓存；缓存读取命中时校验维度并按 `Truncated` 标志还原 `TruncatedEmbedded` + 对应降级提示回调（避免缓存命中丢诊断）；
    - 文件名向量传纯 `fileName` 作 `inputTexts`，独立文件名命名空间哈希作 `cacheKeys`；
    - `ApplyFileNameWeightAsync` 改操作 `ChunkVectorOutcome`，跳过无向量块与整体无有效向量短路，文件名嵌入失败给结构化降级原因而不抛错。
  - 新建 `Application/Indexing/Stages/IndexVectorComputationService.cs`（按 §6.2.5 输入输出契约聚合块状态与降级原因）。
  - `Application/Indexing/AiKnowledgeIndexingPipeline.cs`：全量路径与 `ReuseChunksAsync` 均接入统一服务；复用路径直接复用上一代有效向量字节（不调 `ApplyFileNameWeightAsync`），仅对上一代缺向量可见块调统一服务补齐；三处（含复用）统一按 `visibleChunks.Count` 调 `EnsureBuiltInCapacity`。
  - `Application/OcrProofread/AiKnowledgeOcrProofreadIndexer.cs`：改为调用统一向量服务，替换手工编排句向量/增强/块向量/文件名权重的代码块；将统一原因码汇总进文档降级诊断与 `EnhanceNote`。
  - `Application/Indexing/Stages/IndexChunkBuilder.cs`：`BuildIndexChunks` 写入 `VectorStatus`/`VectorReasonCode`/`VectorDimension`/`ContentKind`（此时先按块是否有向量与 `IsVisible` 写 `VectorStatus`，`ContentKind` 暂按 `IsVisible ? "text" : "hidden_parent"` 落，WP-3 接入细分占位/表格）；`EnsureBuiltInCapacity` 错误文案同步更新。
  - `Persistence/VectorStores/BuiltInVectorStore.cs`：SQL 过滤有效 `VectorStatus` 与 `VectorDimension == query.Length`；进程内字节长度防御失败改跳过并计节流指标/日志。
  - `Persistence/Indexing/AiKnowledgeVectorOutboxWriter.cs`：`LoadVectorRecordsAsync` 过滤有效向量且只投影必要列 + `AiVectorCodec.Validate`；`LoadVectorIdsAsync` 改为独立 SQL 只查 `Id` 拼接向量 ID，不再调用 `LoadVectorRecordsAsync`。
  - `Core/Indexing` 或发布相关模型（`AiKnowledgeIndexChunk`、`IAiKnowledgeDocumentStore` 中分段插入参数记录——Grep `record AiKnowledgeIndexChunk` 定位）：增加新字段透传。

**测试清单（全部放 `backend/tests/MudAdmin.Modules.AiKnowledge.Tests/`，沿用现有 `Indexing/`、`VectorStores/` 等目录）**：

1. `IndexEmbeddingCacheKeyTests`：裁剪结果不写入原文键；按裁剪候选键可命中并还原 `TruncatedEmbedded` 与降级注记；分批写入缓存（模拟第 2 批抛异常中断后，第 1 批已写入）。
2. 扩展 `AiKnowledgeFileNameWeightTests.cs`：把内嵌 `MemoryEmbeddingCache` 改为实现新接口；断言文件名 `inputs` 为纯文件名；预算截断/窗口失败缺向量块开启权重时不抛错、保持空向量与原因码，有效块正常加权；标题向量服务不可用时返回原有效块并记录原因。
3. `ChunkVectorComputationParityTests`：同一组分块、同一预算设置（分别触发 `blocks_budget`、`duration_budget`、`window_exhausted`）分别跑普通索引流程与 OCR 校对发布向量服务入口，断言每块 `VectorStatus`/`VectorReasonCode` 与文档降级原因集合完全一致。
4. `ReuseChunksVectorTests`：构造上一代含 2 个有效向量块 + 1 个缺向量块，`Fake IEmbeddingClient` 计数调用次数：断言只对 1 个缺向量块发起模型调用，另外 2 块直接复用旧字节；有效块不存在“重复加文件名权重”（断言复用块字节与上一代完全一致）。
5. `BuiltInVectorStoreMissingVectorTests` 与 `AiKnowledgeVectorOutboxWriterTests`：
   - 混合有效向量块与 `Vector=[]`/`VectorDimension=0`/`VectorStatus=skipped_blocks_budget` 块时，BuiltIn 检索只返回有效块且不抛异常；
   - outbox `LoadVectorRecordsAsync` 不含缺向量块，`LoadVectorIdsAsync` 包含目标代次全部可见块 ID（覆盖“曾经传过向量、后来缺向量”的墓碑清理场景），且查询不投影 `Vector` 大字段。

**完成定义（DoD）**：上述测试全绿；全局 Grep `__mud_filename__` 在业务代码中为 0（测试断言“不再出现该前缀”的字符串除外，或改为引用常量）；三路径不再直接调用 `embeddingService.EmbedTextsAsync` 拼块向量与文件名权重（统一收敛到服务）。

### 10.4 `WP-2` 编译持久化队列、租约、原子发布与前后端契约（7~9 人日，覆盖 `KB-P0-06` ~ `KB-P0-09`）

**后端改动文件清单**：

- 删除：`Core/Events/AiKnowledgeCompileRequestChannel.cs`（文件删除）。
- 实体与映射：
  - `Core/Domain/AiKnowledgeCompileState.cs`：按 §7.2 改字段与内聚状态方法（`MaxErrorCodeLength` 改 `48`）；新增/调整编译错误码常量（错误码字符串常量在 `MudAdmin.Api.Contracts/AI/` 的 `AiKnowledgeCompileErrorCodes` 中则改契约文件，保持单一声明处）。
  - `Core/Domain/AiKnowledgeStructureNode.cs`（路径按 Grep 确认）：新增 `TreeKind` 与 `TreeKindStructural`/`TreeKindRaptor` 常量。
  - `Persistence/Compile/AiKnowledgeCompileEntityMappings.cs`：更新 `AiKnowledgeCompileState` 映射（含 `artifact_digest` 列名、新字段、两个新索引、`Position` 重排或顺延核对），给 `AiKnowledgeStructureNode` 加 `tree_kind` 映射。
- 端口与持久化实现：
  - `Application/Ports/IAiKnowledgeCompileStore.cs`：删除 `TryBeginAsync`、无 fencing 的旧 `CompleteAsync`/`FailAsync`/`UpdateStageAsync`/`SkipAsync`；新增 `RequestAsync`（批量原子入队合并）、`ClaimNextAsync`（条件 UPDATE 乐观 CAS 领取）、`RenewLeaseAsync`、`ReleaseLeaseAsync`、`LoadChunksAsync(documentId, indexGeneration)`，以及内部供事务 Handler 调用的带 `runToken` 条件读写方法。`LoadHealthAsync` 返回扩展 VO。
  - `Persistence/Compile/AiKnowledgeCompileStore.cs`：实现上述方法；`BuildUpdate` 显式 `.Set` 覆盖全部业务字段满足 CAS 门禁；`LoadChunksAsync` 加 `IndexGeneration` 过滤；墓碑/清理 `PurgeAsync` 逻辑核对不变。
  - `Persistence/Compile/AiKnowledgeCompileArtifactReader.cs` 与 `Core/ReadModels/` 下相关编译产物/导航查询（用 Grep `AiKnowledgeStructureNode` 找全读取点）：结构树查询统一过滤 `TreeKind == TreeKindStructural`；产物视图带 `stale`/`targetReady` 判断；`navigate_tree` 等工具在 `ArtifactIndexGeneration != document.IndexGeneration` 时按既有 `not_compiled`/文本回退路径处理。
- 应用命令与编排：
  - 新建 `Application/Commands/RecompileAiKnowledgeCompileCommand.cs`（`: ICommand<AiKnowledgeCompileEnqueueResult>, ITransactionalCommand`）及 Handler。
  - 新建 `Application/Commands/CompleteAiKnowledgeCompileCommand.cs`（`: ICommand<...>, ITransactionalCommand`）及 Handler：事务内先按 `RunToken + Status=compiling + LeaseUntil > now + Version` CAS 更新状态行，成功后删插产物并提交；失败抛并发/租约冲突异常回滚。
  - 新建 `FailAiKnowledgeCompileCommand` / `SkipAiKnowledgeCompileCommand`（同样带 `RunToken` 且标 `ITransactionalCommand`，保证与状态读取一致或按单语句条件更新实现）。
  - `Application/Compile/AiKnowledgeCompiler.cs`：移除 `RecompileAsync` 写通道逻辑与 `AiKnowledgeCompileRequestChannel` 依赖；可保留 `GetHealthAsync`（或把健康读取收敛到 Query Handler，Controller 改 `mediator.Send(GetAiKnowledgeCompileHealthQuery)` 更合 CQRS——若改成 Query 需放 `Core/ReadModels`，则 `AiKnowledgeCompiler` 类可整体评估是否还有存在必要，无用则删除，避免留下空壳接口）。检查 `IAiKnowledgeCompiler` 引用点（`AiKnowledgeController`、测试、DI）同步清理。
  - `Application/Compile/AiKnowledgeCompileExecutor.cs`：签名接收带 `RunToken`/`StartedRunSeq`/`RunningForce` 的执行上下文；通过项目统一 Mediator 接口发送事务命令收口 `Complete`/`Fail`/`Skip`；实现代次过期直接刷新目标退重、心跳丢失取消执行、异常分类可重试退避与 `retry_exhausted` 终态；停机取消不吞 `OperationCanceledException`。
  - `Application/Indexing/Stages/IndexCompileStage.cs`：改为注入 `IAiKnowledgeCompileStore` 写 `RequestAsync`（按文档当前 `IndexGeneration` 与有效 `CompileEnabled` 判定）。
  - `Application/Commands/AiKnowledgeCompileSettingsCommands.cs`：`UpdateAiKnowledgeCompileSettingsCommand` 加 `: ITransactionalCommand`，Handler 在同一事务内更新设置并直接调 `RequestAsync`（开启/参数开关变化时整库 `force=true`），关闭编译总开关时同事务批量跳过该库 `pending` 任务；删除 `IAiKnowledgeCompiler` 依赖。
- 作业调度与组合根：
  - `Jobs/AiKnowledgeCompileDispatcher.cs`：重写为基于 DB 租约的循环（`IServiceScopeFactory` 按任务开 Scope 解析 Executor；`PeriodicTimer`/可取消 Delay；并发槽 `WorkerConcurrency`；心跳后台任务；优雅停机释放租约；周期对账兜底扫描；可选容量 1 唤醒信号）。
  - `Jobs/AiKnowledgeJobsModule.cs` 与 `Core/AiKnowledgeModule.cs`：删除内存通道注册；把新编译 Dispatcher 的注册与 `AddMudAdminAiKnowledgeIndexDispatcher` 的关系理顺（建议提供独立注册或保留在该扩展中但内部用 `IOptionsMonitor<AiRagOptions>` 判断 `Compile.DispatchEnabled` 决定是否运行循环，确保 AiWorker/Worker 默认运行）。
  - `backend/hosts/`：核对 `ApiCompositionExtensions.cs`、`WorkerCompositionExtensions.cs` 以及 `MudAdmin.AiWorker` / `MudAdmin.JobWorker` 的注册与配置默认值；若新增 Options 校验或组合根调整，跑四宿主 DI 冒烟测试（`AiWorkerDiSmokeTests`、`MergedWorkerDiSmokeTests` 等）与 `MediatorAssemblyClosureArchitectureTests`。
  - `Core/Options` 或 `AiRagOptions.Compile`（`backend/framework/MudAdmin.SharedKernel/Options/AiOptions.cs`）：增加 §9.2 的编译调度属性；`backend/appsettings.Shared.json` 与 `backend/config.manifest.json` 同步添加。

**接口与契约**：
- `backend/framework/MudAdmin.Api.Contracts/AI/AiKnowledgeCompileContracts.cs`：按 §8.2 改 `AiKnowledgeCompileEnqueueResult`、`AiKnowledgeCompileArtifactCounts`、`AiKnowledgeCompileStateVo`、`AiKnowledgeCompileHealthVo`，补 `AiKnowledgeCompileErrorCodes` 新常量。
- `backend/modules/AIKnowledge/Api/Controllers/AiKnowledgeController.cs`：两个重编端点改 `mediator.Send`；健康与产物端点适配新查询/服务返回；保留权限特性、`[OperLog]` 与 `R<T>` 返回。

**前端改动文件清单**：
- `frontend/packages/contracts/src/ai/knowledge-compile.ts`：按 §8.3 更新。
- `frontend/admin/src/api/ai/knowledge/model.d.ts`：确认 re-export 列表含新增导出类型（如 `AiKnowledgeCompileEnqueueStatus`），不改平行声明。
- `frontend/admin/src/views/ai-knowledge/workspace/composables/use-compile-health.ts`：`activeTaskCount`（`pending`+`compiling`）驱动轮询。
- `frontend/admin/src/views/ai-knowledge/workspace/compile-panel.vue`（及必要时拆出的展示子组件）：汇总列、状态/旧产物双标识、代次/尝试次数/重试时间详情、重编返回消息展示。
- 若 P2 库级 `RaptorEnabled` 设置表单提前在组件中留了占位，本 WP **不加**（等 WP-7 再加，避免暴露无效开关）；编译设置表单本次无需改（现有字段不变）。
- i18n：`frontend/packages/foundation/src/i18n/langs/zh-CN/pages/ai/knowledge.json` 与 `en-US/pages/ai/knowledge.json` 同步补词条。
- 前端测试：
  - `frontend/admin/src/views/ai-knowledge/workspace/__tests__/compile-panel.test.ts`（更新类型与断言）；
  - 新增或扩展 `use-compile-health` 单测（若现有测试文件在其他目录按 Grep 找，放同目录）：覆盖“只有 `pending` 也启动轮询”“全部到达 `ready/failed` 后停止定时器”“KeepAlive `onActivated` 首挂不重复请求、再次激活立即拉一次”“轮询失败保留快照”。
  - 检查 `@mud/contracts` 包自身是否有类型测试/fixture 同步更新。

**核心测试场景（后端模块测试 + 离线 Component 集成测试）**：
1. 多实例竞争领取：同一状态行并发 20 个 `ClaimNextAsync` 调用，有且仅有 1 个成功，且返回的 `RunToken` 各不相同（未成功者均为空）。
2. API 无 Dispatcher 跨宿主消费：仅实例化 Dispatcher 在模拟 Worker 侧运行，API 侧调用重编 Command，断言在限定时间内任务被 Worker 领取并完成（离线测试用共享测试存储/内存 SQLite 或用仓储状态机 Fake，标 `Category=Component`）。
3. 持久化与合并：向 `pending` 任务连续发 3 次手动重编，`RequestedSeq` 净增 3、行数仍为 1；`force=false` 后接 `force=true` 最终 `RequestedForce`/`RunningForce` 不被非 force 覆盖为 false。
4. 执行中又有新入队：任务 A 以 `StartedRunSeq=5` 执行期间，`RequestedSeq` 被推到 6；A 调 `Complete` 成功后，`CompletedSeq=5`、产物完整写入，但 `Status=pending`（而非 `ready`）且可立即被下一轮领取；第 2 轮以 `StartedRunSeq=6` 完成后 `Status=ready`。
5. 旧令牌全面 fencing：任务 A 租约过期，B 领取（新 `RunToken`）后，A 调用 `Complete`、`Fail`、`Skip`、`UpdateStage`、`RenewLease` 全部失败/返回 false；数据库中产物与 `Status=compiling`（属于 B）完全未被 A 修改。
6. 事务回滚原子性：在 `InsertArtifacts` 阶段注入异常（如构造触发 `ai_knowledge_page_index` 唯一约束或测试仓储抛出异常）后，事务回滚，**旧结构树、旧页索引、旧 Wiki 与旧状态行原封不动保留**，不出现“先删后空”。
7. 崩溃租约恢复：模拟持有者不心跳不释放直到 `LeaseUntil` 过期，Dispatcher 自动重领并 `AttemptCount + 1`；达到 `MaxAttempts` 后落 `failed`/`retry_exhausted`，不再无限循环。
8. 优雅停机取消：停机 token 取消正在执行的任务时，不写 `failed`、不覆盖产物，租约释放回 `pending`（`NextRetryAtUtc` 立即可取）。
9. 索引代次切换：任务入队 `TargetIndexGeneration=1`，执行前文档已发布代次 2，Executor 不调用 Chat/LLM 编译旧代次，而是刷新目标到代次 2 后重跑；编译输入 `LoadChunksAsync(docId, 1)` 绝不返回代次 2 的行；产物读取在 `ArtifactIndexGeneration=1` 而文档当前代次为 2 时判定 `targetReady=false`。
10. 编译设置同事务：开关变更触发整库 `force` 任务与设置更新一起提交；模拟任务表写入失败时设置更新也回滚；关闭编译总开关时库内 `pending` 行同事务变 `skipped`。
11. OpenAPI 契约基线更新并人工审 diff；`ContractTests` 全绿。

### 10.5 `WP-3` `EffectiveChunkingSpec` 同源、坐标恒校验与块类型（4~5 人日，覆盖 `KB-P1-01` ~ `KB-P1-04` 及配置删除）

**改动文件清单**：
- 新建 `Core/Application/Chunking/EffectiveChunkingSpec.cs`（含 `Source` 常量与工厂 `Resolve`）。
- 修改：
  - `Core/Application/Chunking/KnowledgeChunker.cs`：接收/使用 `EffectiveChunkingSpec`；QA 回落写 `qa_shape_fallback` notes；删除内部 `BuildOptions` 分散读参（或让 `BuildOptions` 只接收 `spec`）。
  - `Core/Application/Chunking/ChunkingOptions.cs` 与 `KnowledgeChunkingStrategies.cs`：映射改为从 `spec` 填充。
  - `Core/Application/Chunking/ChunkCoordinateContract.cs`：按 `ContentKind` 规则恒校验，用 `Span` 比较减少切片分配；调用方去掉 `if (ChunkCoordinateStrict)` 分支。
  - `Core/Application/Chunking/TextChunk.cs`、`KnowledgeChunkPostProcessor.cs`、各具体 Chunker（递归/TokenAware/语义/表格/父子/manual/QA/DSL 等）：填充与保留 `ContentKind`（表格区域/表格预设产出块标 `table`，纯图形/印章无正文语义占位块标 `placeholder`，隐藏父行标 `hidden_parent`，其余 `text`）。
  - `Core/Application/Indexing/IndexDigest.cs`：签名改为接收 `EffectiveChunkingSpec` 与必要非策略输入（不再自己读 `knowledge`/`rag` 中和），版本升 `DigestSchemaVersion=7`、`ChunkKernelVersion=4`、`EmbeddingInputContractVersion=2`。
  - `Core/Application/Indexing/Stages/IndexChunkBuilder.cs`、`AiKnowledgeIndexingPipeline.cs`、`AiKnowledgeOcrProofreadIndexer.cs`：统一构建一次 `EffectiveChunkingSpec` 并贯穿分块、句向量需求判断、增强 `AutoQuestions` 入参（统一 `spec.AutoQuestions`）、digest 计算和 `content_kind` 落库；删除散落的 `qaPreset ? false : knowledge.AutoQuestions` 表达式。
  - 父子实现（Grep `ParentChunkTargetChars` 找到父块切块器）：接入 spec 归一父目标，保证隐藏父区间覆盖全部子区间。
  - `Application/Retrieval/AiKnowledgePlaceholderPolicy.cs` 与 `AiChunkVectorText.cs`、引用行投影 DTO/仓储查询（`AiKnowledgeCitationRow` 加 `ContentKind`）：占位判定改为基于显式 `ContentKind == placeholder`（`IsKeywordHit` 中 `Source` 推断按 §6.8.1 核实结果一并收敛）。
  - `AiOptions.cs`、`backend/appsettings*.json`、`backend/config.manifest.json`：彻底删除 `ChunkCoordinateStrict`；`AiKnowledgeConfigRules` 如有引用同步删。

**测试清单**：
- `EffectiveChunkingSpecDigestAlignmentTests`（参数化 ≥ 100 组矩阵：库级预设/未设预设、绑定模板管线、绑定 DSL 管线、manual 边界、`AutoQuestions` 开/关、全局分隔符变化）：
  - 断言传给增强器的 `autoQuestions` 等于 `spec.AutoQuestions`；
  - 对任意两个输入，若其影响切块的字段不同则 digest 必不同（或者对 spec 内任一序列化字段逐一变异，digest 全部变化）；修改与生效策略无关的库级/全局字段时 digest 不变；
  - 断言 `IndexDigest` 源码或行为不再对管线场景硬编码 `AutoQuestions=false` 而执行侧另取库值。
- `KnowledgeChunkerQaFallbackTests`：非 QA 文本指定 `qa` 预设，断言回落递归且 `notes` 含 `qa_shape_fallback` 说明并进入文档降级诊断；DSL `qa_parse` 回落原因标识一致。
- `ChunkCoordinateContractTests`（更新原文件）：删除所有 `ChunkCoordinateStrict = true/false` 赋值；验证 `text`/`table`/`hidden_parent` 零长区间拒绝、`placeholder` 零长且 `Text==PrefixText` 放行、任何非 `PrefixText + body` 拼接伪造正文的块恒拒绝（包括带 `PrefixText` 的块）。
- `ContentKindPlaceholderTests`：带 `SemanticSource` 但 `ContentKind=text` 的正文块不被 `AiKnowledgePlaceholderPolicy` 误降权/误剔除；`placeholder` 块按现有 `MaxShare`/`ScorePenalty`/`FilterEmpty` 规则工作；`ContentKind` 与 `SourceKind`（`auto/manual/dsl`）互不覆盖。
- 父子几何不变量测试：随机文本多组父子切块，断言每个子块区间完整包含于同 `ParentKey` 隐藏父行区间；父目标配置小于子目标时抛出明确中文参数异常。
- 容量护栏测试：`BuiltInMaxChunks=5`、文档有 5 个可见子块 + 5 个隐藏父行时索引成功；6 个可见子块时拒绝且消息含“不含隐藏父块”；复用路径与普通路径同口径。

### 10.6 `WP-4` 父子提升 token 预算与证据上下文契约（2~3 人日，覆盖 `KB-P1-06`）

**改动文件清单**：
- `Application/Ports/` 中 `ListParentContentsAsync` 接口定义（Grep `ListParentContentsAsync` 定位接口文件）、`IAiKnowledgeRetrievalReadStore` 及其实现（`Persistence/Retrieval/` 下）：返回 `ParentChunkContext(ChunkId, Content, TokenCount)`，SQL 只过滤已发布 `Ready` 文档、隐藏父行且匹配当前已发布/子行 `IndexGeneration`。
- `Application/Retrieval/RetrievalByChildren.cs`：`PromotedKnowledgeCandidate` 增加 `int FeedTokenCount`，提升与未提升分支正确赋值。
- `Application/Retrieval/Stages/RetrievalCitationAssembler.cs`：token 预算判断与 `contextTokens` 累加改用 `candidate.FeedTokenCount`；同时纳入 `rag.MaxContextTokens` 作为提升后上限；首条保底超限时写 trace 说明；`AiKnowledgeMetrics.ContextTokens` 记录真实 `contextTokens`。
- 检查证据账本/工具消息构建方（Grep `ContextBlocks` / `AiKnowledgeContextBlock` / `AiChatCitation` 消费点，特别是 `@mud` 无关的后端 AI 对话检索工具组装处）：确认模型输入消息、`contextBlocks`、证据登记和 `citations` 编号顺序严格一致；若发现模型看到父块而证据账本记的是子块字符串导致 FR-18.3 口径偏差，按 §6.5 统一证据文本来源为 `contextBlocks` 中同序号正文，同时保留 `citations` 的子块定位字段与前端“展开所属段落上下文”能力。
- 前端引用卡片若需支持展示父段上下文：确认 `AiKnowledgeContextBlock` 或引用详情接口已有字段；仅在契约已有字段内实现，文案同步 i18n（若改动较大且无现成接口，在 WP-4 仅保证后端证据账本与模型上下文一致并在前端 tooltip 展示 `citations` 的定位片段说明，父段全文展示可通过现有原文定位抽屉查看，不为 UI 额外扩表）。

**测试清单**：
- `RetrievalByChildrenBudgetTests`：3 个子块（各 50 token）同父（父块 600 token）合并为 1 条候选，`FeedTokenCount=600`；`CitationTokenBudget=1000` 时只能容纳 1 个该父块，第 2 个触发 `tokenTrimmed`，`contextTokens` 累计值与 `ContextTokens` 指标一致；验证 `<knowledge_context>` 实际内容与 `contextBlocks` 一一对应。
- 父块读取代次与权限测试：文档重新索引后旧代次隐藏父行不会被 `ListParentContentsAsync` 返回；不可见/未 `Ready` 文档的父块不返回。
- 无父行/缺父行回退测试：父块查询失败或字典缺失时退回子块 `Feed=row.Content` 且 `FeedTokenCount=row.TokenCount`（保持现有降级契约）。

### 10.7 `WP-5` PDF 版面分栏与护栏清洗（7~10 人日，覆盖 `KB-P1-05`）

**落位**：`backend/framework/MudAdmin.Documents/Extraction/Layout/`（新增多个高内聚小类，避免撑大 `RegionOrderer`/`PdfPageProcessor` 触发 `GodClassArchitectureTests`——该测试已点名扫描 `RegionOrderer`，实施时先 Read `backend/tests/MudAdmin.ArchTests/SourceHygiene/GodClassArchitectureTests.cs` 查看阈值行数/方法数限制）。

**建议新增类（均控制在数百行以内、职责单一）**：
- `ColumnAssigner.cs`：栏流段切分与 `ColumnIndex` 分配（比例化水平沟槽 + KMeans 细化、通栏块识别）。
- `RegionOrderer.cs`（修改）：输入项携带 `ColumnIndex`；无 `Order` 区域按同栏主脊锚点槽位插入；整页无 `Order` 按栏流段切分后走 `PdfReadingOrder`。把栏内锚点匹配辅助方法拆到 `internal static class ColumnAnchorSlots.cs` 控制主类规模。
- `MixedPageLineDeduplicator.cs` / `LayoutRegionDeduplicator.cs`：混合页 OCR/文字层重叠去重与分栏后页内 IoU/包含关系去重（极短文本与跨栏不相交保护）。
- `LayoutNoiseFilter.cs`（或拆 `RunningHeaderFooterFilter.cs`、`TocLineFilter.cs`、`WatermarkGuard.cs`）：跨页运行页眉页脚、目录引导点/书签判定与纯目录页保护、保守水印处理。
- `LayoutFilterGuard.cs`：单页正文保留率统计、异常页回滚、生成 `LayoutFilterAudit` 汇总；阈值集中放 `internal static class LayoutFilterThresholds`。
- `Dehyphenator.cs`：拉丁断词合并（在生成最终规范化文本与段落区间阶段应用，确保下游 `fullText` 与 `Start/End` 一致）。
- 诊断契约字段：`Api.Contracts.Documents` 中对应抽取诊断/结果 record 按向后兼容的位置参数末尾带默认值方式或项目允许的扩展点增加 §6.6.5 汇总计数；若引发 `ContractTests` 快照变更，人工审 diff 更新。`AIKnowledge` 索引侧把诊断计数映射进 `EnhanceNote`/降级原因（核对 `IndexingText.CombineNotes` 与 `AiKnowledgeExtractionDiagnostics` 的现有传递链）。
- 测试工程：现有 `RegionOrdererTests.cs` 位于 `backend/tests/MudAdmin.UnitTests/Documents/Extraction/Layout/`（PDF 抽取端到端测试若在同工程 `Documents/` 下亦放此处；涉及 `PdfPageProcessor` 的测试找现有同目录 PDF 测试文件）。因此测试全部放 `backend/tests/MudAdmin.UnitTests/Documents/Extraction/Layout/`（纯函数版面框测试可完全离线、不需要真实 OCR 模型文件）与现有 PDF 测试文件。

**测试清单（全部离线构造合成框坐标，确定性高）**：
1. 双栏有主脊插入：左栏模型 `Order` 为 1（y=100）、3（y=300），右栏模型 `Order` 为 2（y=150）、4（y=350）；一个无 `Order` 左栏表格（y=200，`ColumnIndex=1`）插入到左栏 1 与 3 之间（落在模型 1 之后且在同栏），**不**跑到右栏 `Order=2` 之后。
2. 通栏跨栏块打断流段：顶部跨栏大标题（`ColumnIndex=0`）在最前，中部跨栏图插入上下双栏流之间，下方双栏接着排序，不把跨栏块塞入左栏内部。
3. 分栏去重保护：左右栏各有一行完全相同的 `"结论：有效"`，但框不相交、分属不同栏，去重后两行都保留；同栏重叠 IoU>0.7 的重复行去重为 1 行并记审计。
4. 混合文字层页去重：同一行同时存在文字层文本与 OCR 近似文本（1 个字置信差异、框重叠）时只保留 1 行且优先保留清晰文本。
5. 运行页眉剔除与首页标题保护：构造 8 页文档，每页顶部 y=20 有相同 `"XX 公司内部管理制度"`，首页另有居中大标题框；8 页顶部运行页眉被剔除，正文段落零误伤，审计计数准确；仅 2 页文档不启用跨页页眉自动删除。
6. 纯目录页与夹行目录保护：整页都是引导点目录行时 100% 保留（`toc_page_retained` 记录页码）；正文页只有 2 行带明确引导点和有效页码的异常目录行且占比 < 30% 时可剔除，另构造灰区占比 40% 的页面断言**保留不删**。
7. 低置信水印保护：居中重复但无旋转/颜色特征的文本标 `watermark_suspect` 不删除。
8. 单页保留率回滚：构造一页大量正常正文被某条模拟过宽规则命中（或注入测试 filter 删掉 80% 字符），`LayoutFilterGuard` 触发回滚，输出与过滤前一致，降级原因含 `layout_filter_rollback`。
9. 英文断词与 CJK 保护：`informa-` + `tion` 合并为 `information`；中文 `"连接——"` 或 `"中-"` + `"文"` 不做英文去连字符合并；合并后的抽取结果经 `KnowledgeChunker` 切块并调用 `ChunkCoordinateContract.Verify` 全部通过（与 WP-3 联测）。

### 10.8 `WP-6` 格式能力前置与需求基线同步（2~3 人日，覆盖 `KB-P1-07`、`KB-P1-08`）

**改动清单**：
- 后端：Grep 所有知识文档创建/上传/文档中心导入/批量导入扩展名校验点，统一使用 `IDocumentTextExtractor.SupportedExtensions`；增加 `.doc/.xls/.ppt` 专门中文转换提示（放在共用校验方法，勿在每个 Controller 复制 if）；检查 `AiKnowledgeController.Limits()` 的 `AllowedExtensions` 与 `DocumentMediaFormats` 注释/文档说明清晰。
- 前端：Grep `frontend/admin` 与 `frontend/home` 中消费 `allowedExtensions` / `mediaFormats` 的上传/导入组件，统一用 `limits.allowedExtensions` 生成 `accept` 与拖拽预检；提示走 vue-i18n，zh-CN/en-US 语言包同步；补上传预检单测（传 `.doc` 不调 API、提示转换 `.docx`；传 `.docx` 正常放行）。
- 文档：按本文 §14 对照表逐条修订 `docs/需求说明-06-AI知识库.md`（同步检查 §6 状态流转、降级矩阵、配置键清单、非功能指标段落中对 `ChunkCoordinateStrict` 或旧编译入队的引用并一并修正）。
- 文档：根 `AGENTS.md` / `backend/AGENTS.md` 仓库地图和命令均无变化，无需改动；若某条约束因为本次修复失效（例如 backend AGENTS 未提本模块细节，通常不用动），不擅自扩写无关段落。

### 10.9 `WP-7` 评测基线与 P2 增强（10 人日+，覆盖 `KB-P2-01` ~ `KB-P2-03`）

按 §6.8 与 §6.9 落地，拆三个可独立评审的子工作包：

- `WP-7a` 固定评测集与检索分数/融合基线（默认行为零变更）：
  - 核查关键词检索分数是否归一到 `[0,1]`、核查 `AiVectorMatch.Source` 语义与 `IsKeywordHit` 推断（若坐实 `Source` 混用或 BM25 原始分截断，单独以缺陷修复 PR 升级并补归一化测试，不混入默认参数调整）。
  - 构建 ≥ 300 问评测集并跑改造后基线报告（真实 Embedding/Rerank 环境跑一份，离线代理只作对照）；报告经现有评测接口归档留档。
- `WP-7b` Embedding usage 校准（`Ai:Rag:EmbeddingUsageCalibrationEnabled` 默认 `false`）：
  - 实现按模型 EMA 窗口校准与批次预裁剪（缓存键按预裁剪后文本哈希，天然满足 §6.2 不变量）；测试 Fake provider 模拟“本地估算偏低 30%”：关闭开关时发生批次 400 与阶梯重试，开启开关时预裁剪后一次成功且降级状态正确标记、不污染未裁剪原文缓存键。
  - 在评测集对比开启前后 Recall@5/10 与 400 重试次数，报告留档。
- `WP-7c` RAPTOR 可选语义树（默认 `RaptorEnabled=false`）：
  - 改 `ai_knowledge_structure_node` 查询过滤复核、实现 watershed 聚类与摘要缓存、接入编译 digest v5 与执行器可选阶段（失败 best-effort 跳过不影响结构树）。
  - 库级三态 `RaptorEnabled` 加到 `AiKnowledgeBase`、映射、`AiKnowledgeCompileSettingsBo/Vo`（Command 保持 `ITransactionalCommand`）、`AiKnowledgeBasicCommands` 通用更新拒绝列表、编译设置前端表单与 `@mud/contracts` 类型、权限不变、i18n 同步。
  - 实现 `GET .../compile/artifacts?treeKind=raptor` 管理端预览（`treeKind` 为 `raptor` 时只返回 `tree_kind='raptor'` 节点，默认请求不传参只返回 `'structural'`）；管理端产物预览抽屉/页面加树类型切换（用字典或既有下拉模式，注意 `check:dict-hardcode`）。
  - 若新建 `Ai:Replay:RaptorBenefit` 配置节，三个阈值键登记 `config.manifest.json` 并写测试；复用评测服务跑“无 RAPTOR 基线 vs RAPTOR 导航策略”对比，三项阈值同时达标且经产品确认前，`RaptorEnabled` 全局与库级默认均保持关闭/`null`。

---

## 11. 测试策略与架构门禁矩阵

### 11.1 必须过的新增/受影响架构门禁

| 门禁（位置/类名） | 本方案高风险触发点 | 预防与自检动作 |
| --- | --- | --- |
| `CasUpdateFieldCoverageArchitectureTests`（`Persistence/`） | 扩展 `AiKnowledgeCompileState` 后 `BuildUpdate` 漏 `.Set` 新列；`RequestedSeq` 自增更新写法不合规 | 所有 CAS 更新显式 `.Set` 列出全部非豁免业务字段；新增不可变字段（如有）同步在实体 XML 写 `<summary>` 说明并登记 `ImmutableFields`；跑该测试专项验证 |
| `TransactionArchitectureTests` / `DependencyTests` | 用 `IAdo.Transaction(Action)` 包异步代码；仓储注入 `IUnitOfWork`；`Application` 命名空间出现 FreeSql `ISelect` 或 `IQueryHandler` | 事务一律走实现 `ITransactionalCommand` 的 Command 经 Mediator 发送；仓储保持无 `IUnitOfWork` 注入；查询实现放 `Persistence`、Query Handler 放 `ReadModels` |
| `EventOwnershipArchitectureTests` / `MediatorAssemblyClosureArchitectureTests` | 在 `Jobs` 项目里定义 Command/Handler；新建消息程序集不在 Worker 的 `options.Assemblies` 闭包导致源生成 Mediator 静默短路 | 所有新 Command/Handler 放 `AIKnowledge.Core`；`Jobs` 只做循环调度与 Scope 解析执行；跑四宿主 `*DiSmokeTests` 与 Mediator 闭包测试验证 `Jobs` 发送的 Command 确实注册 |
| `InfrastructureBoundaryTests` | `AIKnowledge.Core` 为引用版面清洗逻辑而直接 `ProjectReference` `MudAdmin.Documents` | 版面清洗放 `MudAdmin.Documents` 内部；Core 只依赖 `Api.Contracts.Documents` 契约，**不改 Core 的 csproj 引用列表** |
| `GodClassArchitectureTests` | 往 `RegionOrderer`、`PdfPageProcessor`、`IndexEmbeddingService`、`AiKnowledgeCompileStore` 堆入大量新方法导致超行数/方法数阈值 | 把栏归属、过滤、审计、规格解析、向量计算拆为上述独立小类；先 Read 门禁文件确认具体阈值再写类 |
| `DateTimeArchitectureTests` | 租约/重试时间误用 `DateTime.Now` / `DateTimeOffset.Now` | 全部注入 `TimeProvider.GetUtcNow().UtcDateTime`；测试中时间推进用可手动推进的 Fake `TimeProvider`，不 `Thread.Sleep` 等真实秒级租约过期（缩短等待、消除测试抖动） |
| `JsonSerializationArchitectureTests` | 缓存或状态 JSON 手写 `new JsonSerializerOptions` | 统一 `JsonDefaults.Storage` / `JsonDefaults.Web`；不自定义第三套 Options |
| `UsingAliasArchitectureTests` / `IdentifierNamingArchitectureTests` | 用 `using Foo = ...` 解决类型冲突；常量写 `SCREAMING_SNAKE`；领域类型名与模块命名空间段同名 | 冲突类型用使用点全限定名或 `using static`；常量/枚举成员一律 PascalCase |
| 日志与可观测门禁（CA1848 / LOGGEN / `ObservabilityArchitectureTests`） | 直接 `logger.LogWarning`；字面量 `new Meter("...")`；指标 label 带 `documentId` 高基数 | `[LoggerMessage]` + `partial` 类 + `Log` 嵌套类；新指标名先登记 `SharedKernel/Diagnostics/TelemetryNames.cs` 再订阅；label 只用闭合 reason 枚举值 |
| `CommentHygieneArchitectureTests` | 把 PRD 编号 `KB-P0-01`、`WP-1` 或 `§6.2` 章节号写进代码注释（门禁禁 `§\s*\d`！）；装饰线 `// ====`；超长连续注释块 | 代码注释只写“不看会写错”的并发/契约约束，不写任何方案编号、PRD 章节号或文档引用（单文件 `docs/` 引用 ≤ 2 且仅文件头/类型 summary，本方案实施最好代码注释 0 处 `docs/` 引用）；注释行 ≤ 140 字符 |
| 权限、OperLog 与分组（`AuthorizationArchitectureTests`、`OperLogDeclarationArchitectureTests`、ContractTests） | 改 Controller 返回类型时漏显式权限或返回裸 DTO；新增编译设置字段引发权限/OpenAPI 基线漂移 | 保留原有 `[RequirePermission]`、`[OperLog]`、`R<T>`；只更新预期内的 OpenAPI 基线并人工审 diff |
| 种子与配置门禁（`SeedDataArchitectureTests`、`ConfigManifestArchitectureTests`、`ConfigConsumptionArchitectureTests`） | 在 `db/` 下加 SQL；加配置键不登记 `config.manifest.json`；裸读 `IConfiguration` | 表结构只走 CodeFirst 映射；配置键 100% 进 manifest 并标对 `level`/`consumer`/`wiring`；只用 `IOptions<T>` |

### 11.2 测试分层与禁止事项

- **单元与模块测试**：
  - `backend/tests/MudAdmin.Modules.AiKnowledge.Tests/`：向量、分块、digest、编译队列/状态机/并发 fencing（用 Fake 时钟与可控并发屏障）、父子预算、契约序列化。
  - `backend/tests/MudAdmin.UnitTests/`：`Documents/Extraction/Layout/` 版面纯函数测试、配置校验规则 `AiKnowledgeConfigRulesTests`、缓存键工厂测试。
- **集成测试**（`MudAdmin.IntegrationTests` 或模块测试中需要库的用例）：
  - 离线可跑的 FreeSql + SQLite（内存或临时文件）真实 SQL 测试优先覆盖 SQL `Where` 过滤、CAS `UPDATE` 影响行数、唯一索引冲突与事务回滚——这类测试对验证 `vector_status` 过滤和 `RunToken` CAS 极其关键（Fake 内存仓储测不出 SQL 条件写错），标 `[Trait("Category", "Component")]`。
  - 依赖真实 PostgreSQL / Redis / Qdrant / 外部 Embedding 模型的用例标 `[Trait("Category", "E2E")]` 并加对应 `Requires=...` 标签；环境未就绪必须 `Skip.If(...)` 显式跳过，**严禁 `if (!ready) return;` 冒充通过**。
- **并发测试防抖动写法**：不用固定 `Thread.Sleep(5000)` 等任务跑完；用 `TaskCompletionSource` / `Channel` 信号控制“任务 A 已进入执行并持有租约”这一确切时点后再入队 B，轮询条件等待设合理超时（如 5s 上限，条件满足立即返回）。

### 11.3 交付门禁命令清单

后端（cwd = `backend/`）：

```powershell
# 单项开发自验
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests --filter "FullyQualifiedName~CasUpdateFieldCoverage|FullyQualifiedName~ConfigManifest|FullyQualifiedName~GodClass"
dotnet test tests/MudAdmin.Modules.AiKnowledge.Tests
dotnet test tests/MudAdmin.UnitTests --filter "FullyQualifiedName~Layout|FullyQualifiedName~AiKnowledgeConfig"

# 契约与 Fast 交付门禁
./tools/contract-gate.ps1                         # 先审查 diff
./tools/contract-gate.ps1 -UpdateBaseline         # 确认预期变更后更新，人工再审 diff
./tools/gate.ps1                                  # Fast：构建 + 全部测试 + Category=Component
./tools/gate.ps1 -Profile Full                    # 发布前必跑（含 E2E 层，按规则显式 Skip）
```

前端（cwd = `frontend/`）：

```powershell
pnpm lint && pnpm typecheck && pnpm test:unit
pnpm --dir admin test:unit src/views/ai-knowledge/workspace/__tests__/compile-panel.test.ts
# 若调整了 packages 构建产物或依赖边界，按仓库约定追加（原生构建需 HTTPS VITE_API_BASE_URL）：
# pnpm gate
```

> `pnpm check`（随 `lint`/`test:unit` 执行）包含 `check:api-drift`、`check:permissions`、`check:i18n`、`check:i18n-namespaces`、`check:i18n-keys`、`check:component-budgets`、`check:dict-hardcode`、`check:dict-registry` 等，任何新增词条未同步 en-US 或组件超预算都会在这里直接变红。

---

## 12. 发布、数据重建与回滚方案（项目未发布专章）

### 12.1 原则

- **不写任何兼容迁移代码**：不迁移旧 `ai_knowledge_compile_state` 行、不回填旧 `ai_knowledge_chunk.vector_status`、不转换旧 Redis 缓存值、不做旧 digest 到 v7 的映射。
- 依靠 **CodeFirst 实体映射 + 直接重建开发/测试数据库与向量集合** 一次性切到新结构；代码库中不保留新旧双读或旧表 fallback。

### 12.2 标准升级操作步骤（开发 / 测试 / 演示环境通用）

1. **冻结写入**：停止所有宿主实例（`MudAdmin.Api`、`MudAdmin.JobWorker`、`MudAdmin.AiWorker`、`MudAdmin.Worker`）与外部定时触发器，确认无正在运行的索引/编译进程残留（避免旧二进制继续按旧列结构写新表）。
2. **清理/重建关系库 schema**（二选一，按环境惯例）：
   - 方式 A（最干净，推荐）：直接 drop 重建开发/测试数据库（或清空应用 schema），由启动时的 CodeFirst 同步与安装种子引擎按新映射建表与初始化种子（种子来源仍是 C# `IInstallSeedContributor`，无 SQL 脚本）。
   - 方式 B（保留无关业务数据时）：仅 drop 本模块知识库相关表（分段、索引目标/outbox、编译状态与编译产物、知识文档/知识库表按依赖顺序）后重启由 CodeFirst 重建。注意文档/知识库表内嵌了新映射列，方式 B 需把这些表一并重建，因此方式 A 对未发布环境更省事可靠。
3. **清理向量存储与缓存**：
   - 外部向量库：删除旧的 PgVector 向量表 / Qdrant 知识库 collection（由系统重建时按新目标重新创建并校验 `Cosine` 距离与维度）。
   - 内置向量：随关系表重建已清空。
   - Redis：可删除知识库 Embedding 缓存前缀键（`DistributedEmbeddingCache` 对应前缀）与编译 LLM 缓存（编译表重建后缓存因 digest v5 变化不会误命中，但顺手清理更干净）；即便不删，Embedding 缓存因键含 `"mud-emb-v2"` 命名空间也绝不会读到旧污染条目。
4. **启动验证**：
   - 依次启动 `MudAdmin.AiWorker`（或合并 `Worker`）与 `MudAdmin.Api`；检查日志出现 `StartupLog.HostStarted` 启动完成标记，无实体映射漏配异常、无配置自检 `Error`、无 `ValidateOnBuild` DI 解析失败。
   - 检查数据库表结构包含 `vector_status`/`content_kind` 与 `requested_seq`/`run_token` 等新列。
5. **全量重建索引与编译**：
   - 通过管理端重新导入/上传评测样本与业务文档（或触发批量重跑接口，因为库内已无可用旧索引）。
   - 对需要知识编译的库开启 `CompileEnabled`（通过编译设置入口），确认 `ai_knowledge_compile_state` 出现 `pending` 行并在数秒内被 Worker 领取转为 `compiling` → `ready`（且 `targetReady=true`、`artifactIndexGeneration == targetIndexGeneration`）。
6. **冒烟验证抽样**：
   - 抽 3 类文档（普通文字 PDF、双栏 PDF、含扫描页的 PDF）做问答，核对引用页码/区间可定位到原文，引用片段与上下文一致。
   - 制造一份含少量超窗块或临时调小 `EmbedBudgetBlocksPerDocument` 的文档跑索引：确认文档成功就绪、缺向量块状态为 `skipped_blocks_budget`、关键词检索能命中该块正文、内置向量检索不抛异常、外部向量 outbox 同步成功收口（`VectorSyncStatus` 正常终态）。
   - 在 API 非自执行配置下点击“整库重新编译”，确认 API 日志只记录请求落库、Worker 侧领取执行，全程无需 API 本地消费队列。

### 12.3 回滚策略

- 项目未发布，无生产老数据保护义务：**代码回滚与数据重建绑定**。
- 若新版本上线后出现不可接受回归，直接回滚代码到上一 commit，然后重复 §12.2 的“重建库 schema + 清向量集合 + 全量重导重建”步骤，**禁止**把回滚后的旧代码直接指向新表结构硬跑（旧代码不知道 `vector_status` 等新列语义，且 `requested_seq` 非空字段会导致旧插入失败）。
- 合并前保护：在 `WP-1` / `WP-2` / `WP-3` 每个阶段门禁全绿后再合入主干，降低一次性回滚粒度。

---

## 13. 可观测性、性能、安全与成本护栏

### 13.1 指标与日志（集中登记，低基数标签）

新增/调整指标均走 `AiKnowledgeMetrics`（先检查其现有 Meter 名称是否已登记在 `TelemetryNames.cs`；新增指标名常量在现有注册类中声明，Meter 名称本身引用 `TelemetryNames` 注册表常量）：

| 指标建议名 | 类型 | 标签（只允许闭合低基数） | 用途 |
| --- | --- | --- | --- |
| `mud_ai_kb_embedding_chunks_without_vector`（最终名沿用现有命名前缀风格） | Counter | `reason`（`blocks_budget`/`duration_budget`/`window_exhausted`） | 监控缺向量块数量趋势；配合现有 `OnEmbeddingDegradedBlocks` 去重或合并，避免同一事件重复计两次（实施时若现有指标已覆盖则只补标签口径说明，不重复建同名指标） |
| `mud_ai_kb_embedding_cache_hits`（若已有缓存命中率指标则复用） | Counter | `kind`（`content`/`filename`）、`truncated`（`true`/`false`） | 验证改造后缓存命中行为与成本节省 |
| `mud_ai_kb_compile_queue_depth` | ObservableGauge（周期读取 `pending` 与过期 `compiling` 计数） | `status`（`pending`/`lease_expired_compiling`） | 观察积压与僵尸租约数量 |
| `mud_ai_kb_compile_tasks_claimed` / `mud_ai_kb_compile_tasks_coalesced` / `mud_ai_kb_compile_fencing_rejected` | Counter | `result` / 原因闭合值 | 量化合并节省了多少重复编译、拦截了多少次旧执行者越权写 |
| `mud_ai_kb_layout_filtered_spans` / `mud_ai_kb_layout_filter_rollbacks` | Counter | `reason`（`header_footer`/`toc`/`duplicate_overlap`/`text_layer_ocr_overlap`/`rollback`） | 版面清洗效果与回滚频率监控 |

- 标签红线：`documentId`、`fileName`、`knowledgeId`、`RunToken` **绝不作为指标标签**（高基数会把时序库打爆）；它们只出现在日志字段中。
- 日志规范（全部 `[LoggerMessage]`，中文模板）：
  - 入队合并汇总：Info（整库）/ Debug（单文档自动）；
  - 任务被新请求取代或 fencing 拒绝写入（预期并发）：Info/Debug，不刷 Warning；
  - 租约过期重领、可重试失败进入退避：Warning（含 `KnowledgeId, DocumentId, AttemptCount, RunToken` 字段，不含异常堆栈重复刷屏或全文内容）；
  - 达到最大重试次数转终态失败：Error/Warning（沿用现有 `Log.Failed` 风格）；
  - 版面清洗单页回滚：Warning（页码与保留率）；正常过滤汇总：Debug 或 Info 每文档一条汇总。

### 13.2 性能与资源保护

- **关系库压力**：
  - 编译空载轮询每实例默认 2s 一次，查询走 `(status, priority, next_retry_at)` 索引且 `LIMIT 16` 只取两列；空表/无待办时单次查询毫秒级。多实例部署时 `WorkerConcurrency` 总和决定峰值编译并发，与索引并发分开评估模型配额。
  - 周期对账查询限定每轮最多 200 篇补偿且间隔 ≥30s，不在大库每次轮询做全表 join 扫描（对账 SQL 只选 `Ready` 文档左连编译表，必要时先按库限制或按 `UpdateTime` 游标增量对账——实施时确保对账查询带 `LIMIT 200` 且走索引）。
- **内存与 I/O**：
  - 外部向量墓碑 ID 查询只投影 `Id` 列，不再把向量字节转 `float[]`；上传记录查询不拉 `Content` 等大字段。
  - `Complete` 事务内批量插入沿用现有分批（如 200 条/批）逻辑；单篇文档 `MaxChunksPerDocument` 等既有限制不变。
  - `ChunkCoordinateContract.Verify` 用 `Span` 比较避免每个块额外分配子字符串。
- **LLM / Embedding 成本护栏**：
  - 编译 digest 快速复用在 `RunToken` 保护内以单语句确认完成，不重复消耗 Chat tokens。
  - 编译退避重试带 `MaxAttempts` 硬顶（默认 5），超过即停；队列积压不会无限重试烧 token。
  - `RaptorEnabled` 与 `EmbeddingUsageCalibrationEnabled` 默认关闭，RAPTOR 不重新生成源块向量。

### 13.3 权限与数据安全

- 手动重编仍要求 `AiKnowledgeResourceAccess.EditBit`（与现状一致），健康/产物查询仍要求 `QueryBit` / 对应 `Query` 权限码；改为 `ITransactionalCommand` Handler 后权限校验仍在 Handler 首行显式执行，不能因 Controller 改走 `mediator.Send` 而漏掉资源级鉴权（仅靠 Controller 权限码只能校验功能权限，库级资源 ACL 必须靠 `accessGuard.EnsureAsync`）。
- 编译产物读取（`compile/artifacts`）与 `navigate_tree` 工具必须继续校验文档归属当前用户可读知识库；新增 `ArtifactIndexGeneration` 一致性判断不能绕过原有文档可见性/权限过滤。
- 父块上下文读取 `ListParentContentsAsync` 必须只返回同代次、已发布 `Ready` 且属于原检索授权文档集合的父块，严禁按 `ParentKey` 跨文档误匹配（沿用 `(DocumentId, ParentKey)` 复合键，测试覆盖不同文档出现相同 `ParentKey` 字符串时不串数据）。
- 版面审计日志只记录文本哈希、长度与极短预览片段，不在 Debug 日志里批量倾倒整页原文；错误信息落库前截断到 `MaxErrorMessageLength`，内部异常堆栈只进日志不进 HTTP 响应。

---

## 14. `docs/需求说明-06-AI知识库.md` 同步修订对照表

实施 `WP-3` / `WP-6`（以及 WP-1/2/4/7 对应条目）时，按以下清单直接修改需求基线，做到“代码、PRD 验收、需求说明 06”三者一致。编号级小节标题沿用原文，以下为要点级修订指令（实施时对照原文完整句子改写，保持文档原有表格格式）：

| 目标位置 | 原文要点（当前已核实漂移/缺失） | 修改后的需求口径 | 关联编号 / WP |
| --- | --- | --- | --- |
| FR-9.1 / FR-9.2（PDF 阶梯与渲染） | 按四级阶梯描述顺序，含“144 DPI 二次渲染”表述 | 改为：本地 PDF 每页**一次**光栅渲染，不分第二次 144 DPI 渲染；先判定文字层/乱码/混合页，普通文字层页直接装配不做 OCR；需 OCR 页先检查引擎可用与页预算/超时，执行方向/展平归一（展平受预算约束）→ 整页 OCR → 版面/表格识别 → 区域装配；表格结构预算不足时去掉表格结构保留区域文本并记 `table-budget` 降级。渲染 DPI 参数（如抽取预算档的 150/300 DPI 配置）按实际生效档记录 | `KB-P1-05` / `KB-P1-08` |
| FR-9.9（解析档位） | 把解析档位写成 `Basic/Enhanced/Vision` | 拆成两个正交维度：`ParseProfile`（解析档：`local` / `mineru` / `docling` 等，外部档失败按规则回落 `local` 并记录实际生效档）与 `OcrMode`（OCR 档位：Basic/Enhanced/Vision 等，决定 OCR 预算页数、时长与是否启用视觉转录，具体以 `AiKnowledgeOcrMode` 常量集合为准）；列表中分别列出各自闭合值与作用范围 | `KB-P1-08` |
| FR-9 阅读顺序与版面清洗（新增或修订对应 FR 条目） | 未写 `RegionOrderer` 模型 `Order` 主脊、栏归属及护栏清洗 | 新增明确规则：`RegionOrderer` 为唯一排序入口；有模型 `Order` 区域为主脊；无 `Order` 区域先经 `ColumnAssigner` 归属栏后插入同栏相邻主脊锚点槽位，通栏块按纵向流段插入，整页无 `Order` 先按栏流段切分再 XY-cut。分栏后去重；页眉页脚需跨 ≥3 页重复证据；纯目录页（目录规则命中占比 ≥ 阈值）保护保留；单页正文保留率低于护栏自动回滚该页清洗并记 `layout_filter_rollback`；丢弃写审计计数；英文断词在最终文本拼装阶段完成并保证全文坐标契约成立 | `KB-P1-05` / WP-5 |
| FR-10.1（分块计量单位） | “按字符计量，不引入 tokenizer” | 改为：分块支持字符口径与 TokenAware token 口径，token 计量统一经 `IEmbeddingTokenCounter` 与模型卡 `TokenizerAssetId`（词表资产缺失或加载失败走既有启发式降级并记 `tokenizer_fallback` 指标/诊断）；所有分块与增强有效参数由唯一 `EffectiveChunkingSpec` 解析，切块器、句向量需求、自动问题/摘要增强与 `IndexDigest` 消费同一快照 | `KB-P1-01` / WP-3 |
| FR-10 预设回落 / QA / 坐标契约 / 父子（修订对应条目或补充细则） | QA 回落留痕口径不一；坐标严格模式为可配置项；父子单位与占位类型靠隐式字段 | 补充：① `qa` 预设未识别问答形态回落递归时必须写 `notes`（`qa_shape_fallback`）并进文档降级诊断，与 DSL `qa_parse` 一致；② 坐标契约（区间边界、`Text == PrefixText + fullText[Start..End]`、起点单调）为强制恒校验，不提供关闭开关（删除 `ChunkCoordinateStrict`）；③ 显式 `ContentKind`（`text/table/placeholder/hidden_parent`）区分块内容类别，`SourceKind` 仍表示 `auto/manual/dsl`；占位块允许锚定零长区间，其余块禁止零长正文区间；④ 同 `ParentKey` 子块区间必须全部落在隐藏父行区间内，父有效目标不得小于子目标；⑤ `BuiltInMaxChunks` 约束参与向量化的可见分段数，不含隐藏父行；⑥ `IndexDigest` schema 升至 v7、切块内核 v4，输入契约 v2 | `KB-P1-01`~`04` / WP-3 |
| FR-11（向量生成、预算降级与向量发布/outbox 相关条目） | 有超窗阶梯与模型 failover，但未明确“预算耗尽缺向量块”的结构化状态与下游边界 | 补充：① 块向量结果以 `VectorStatus` + `VectorReasonCode` + `VectorDimension` 结构化落库；缺向量块正文照常入库和参与关键词检索（若当前检索模式含关键词通道），在纯向量通道无关键词时保留正文/精确查找/编译并在文档诊断展示向量覆盖率；② 文件名向量加权只对有效向量块计算，标题向量不可用或内容块缺向量不抛错；③ 缓存键按实际送入模型文本哈希计算，裁剪向量绝不写入未裁剪原文缓存键，文件名嵌入文本为纯文件名；④ 内置向量扫描与外部向量 outbox 只装载 `embedded`/`truncated_embedded` 且维度匹配的向量记录，删除墓碑 ID 按目标全部可见块主键全集生成；⑤ digest 复用直接复用上一代有效向量字节（含既有文件名权重，不二次加权、不重复调用模型），仅补齐上一代缺向量可见块 | `KB-P0-01`~`05` / WP-1 |
| FR-15（知识编译：开关三态、状态机、digest、重编） | 编译状态 `Pending/Compiling/Ready/Failed/Skipped` 与 digest v4；重编投递语义含糊 | 修订为：① 编译任务以 `ai_knowledge_compile_state` 行为唯一持久化事实源，入队即落 `pending`（同事务原子递增 `RequestedSeq`，重复请求合并不丢弃，禁止内存队列 DropOldest）；② 执行端通过数据库租约 CAS 抢占（`RunToken` + `LeaseUntil` + 心跳续租），支持跨宿主消费、崩溃租约过期重领、最多 `MaxAttempts` 次退避重试（耗尽标 `failed`/`retry_exhausted`）；`Force` 通过提升 `RequestedSeq`/优先级合并表达，不并发双写；③ 完成/失败/跳过/阶段更新均校验 `RunToken`，产物替换在 `ITransactionalCommand` 本地事务内先 fencing 后删插，事务失败整体回滚；④ 编译输入按 `IndexGeneration` 读取，`ArtifactIndexGeneration` 与当前文档代次一致且 `CompletedSeq == RequestedSeq` 时 `targetReady=true`；代次落后时导航类工具按未编译回退文本检索、不做双读；⑤ 编译状态 VO 区分 `status`（调度状态）、`artifactAvailable`、`targetReady`，重编返回 `acceptedCount`/`coalescedCount`；⑥ 编译设置变更（开关类）在同一事务内更新设置并登记整库 force 重编任务，关闭编译时同事务跳过排队任务；⑦ 编译 digest 升 v5；⑧ 新增默认关闭的 `RaptorEnabled` 可选语义树变体（若 WP-7 纳入本次交付基线则写明，否则注明保留能力开关默认关闭、过 FR-17 同口径收益闸门后评估启用，产物 `tree_kind=raptor` 与结构树 `structural` 隔离，不进主召回融合） | `KB-P0-06`~`09` / WP-2（及 WP-7） |
| FR-16（导航检索工具 `navigate_tree`） | 结构树读取未提 `tree_kind` 与代次一致性约束 | 补充：`navigate_tree` 只读取 `tree_kind='structural'` 且 `ArtifactIndexGeneration` 等于文档当前已发布索引代次的产物；不一致或缺失时返回既有 `not_compiled` / 回退文本检索，不返回跨代悬空 `ChunkRefsJson` | WP-2 / WP-7 |
| FR-18 / FR-20（引用三方一致、父子提升展示） | 未区分模型上下文 `Feed` 与子块证据片段的计量 | 补充：父子提升后模型看到的段落正文为父块 `Feed`（`body`），token 预算（`CitationTokenBudget` 与 `MaxContextTokens`）与 `ContextTokens` 指标一律按 `Feed` 的实际 token 计量（提升前粗筛后的提升结果须再次满足预算，除首条保底且有显式 trace 标记）；`[ID:n]` 与 `contextBlocks` / 证据登记一一对应；引用卡片 `Snippet` 保留最佳命中子块原文用于精确定位，前端明确支持查看所属上下文段落，编号绑定 `[k] ⇔ citations[k-1]` 不变 | `KB-P1-06` / WP-4 |
| 配置键治理章节 / 附录配置表 | 若列出 `Ai:Rag:ChunkCoordinateStrict` 或旧编译队列参数 | 删除 `ChunkCoordinateStrict`；新增 §9.2 中已落地的 `Ai:Rag:Compile:*` 调度/重试/租约配置键与可选校准/语义树开关，说明各自默认值、范围与 `wiring`/`decision` 属性 | WP-2 / WP-3 |
| 异常与降级矩阵、验收章节 | 缺向量降级、版面回滚、编译重试的验收口径 | 补入本文 §15 对应验收条目（缺向量保留正文与关键词、审计可解释；编译队列积压/重启/多实例接管不丢不错写；版面护栏触发回滚不删正文） | 全部 |

---

## 15. 验收标准汇总（Definition of Done）

### 15.1 P0 硬性验收指标（任一项不达标不得发布）

| 验收维度 | 客观指标 / 判定方法 | 验证方式 |
| --- | --- | --- |
| 缓存键纯净度 | 超窗裁剪向量以未裁剪原文为键写入次数 = **0**；文件名模型输入带 `__mud_filename__` 等前缀次数 = **0**；缓存命中裁剪向量时降级标记还原准确率 = **100%** | 单元测试捕获 `SetManyAsync` 键集合 + Fake 模型 `inputs` 断言 |
| 缺向量下游鲁棒性 | 开启文件名加权时因预算/窗口缺向量导致整篇索引失败次数 = **0**；BuiltIn 检索因缺向量块抛维度异常次数 = **0**；外部 outbox 上传记录中无效维度/空向量记录数 = **0**；墓碑清理漏掉目标可见块 ID 数 = **0** | 模块测试 + SQLite/FreeSql 集成测试 + 真实 PgVector/Qdrant 冒烟（有环境时） |
| 复用与三路径一致 | digest 命中且上一代向量完整时，本次 Embedding 模型调用次数 = **0**，文件名加权重复执行次数 = **0**；普通索引与 OCR 校对发布在相同预算/输入下每块 `VectorStatus` 一致率 = **100%** | `ReuseChunksVectorTests`、`ChunkVectorComputationParityTests` |
| 编译任务零丢失 | 入队返回 `accepted` 的请求 100% 在数据库存在可追踪 `RequestedSeq`（含合并计数）；队列积压 5000 条丢失数 = **0**；执行进程重启/强杀恢复后未完成任务最终被处理率 = **100%**（在 `MaxAttempts` 内可达时） | 并发/重启集成测试 |
| 跨宿主可用性 | API 宿主 `Compile:DispatchEnabled=false`（或自执行关闭）时提交手动重编，由 Worker/AiWorker 在轮询窗口内接管完成率 = **100%** | 多宿主角色模拟测试 + 部署形态冒烟 |
| 编译写 fencing 与原子性 | 过期/失效 `RunToken` 成功修改产物或新执行者状态行的次数 = **0**；`Complete` 注入中途异常后旧产物损坏次数 = **0**；多代次并存时 `LoadChunksAsync` 混入非目标代次行数 = **0** | 事务回滚测试、多线程并发 CAS 测试、跨代查询测试 |
| 前端契约与轮询 | 编译契约 TS 类型与后端 OpenAPI schema 对齐，`pnpm typecheck` 0 错；文档仅处于 `pending` 时健康面板自动启动轮询并在终结态停止 | `vue-tsc` + Vitest 单测 + `check:api-drift` |

### 15.2 P1 验收指标

- 策略同源：参数化矩阵中 `EffectiveChunkingSpec` 任一影响执行字段变化均使 `IndexDigest` 变化（digest 漏字段数 = **0**）；`AutoQuestions` 执行值与 digest 来源值不一致用例数 = **0**；非管线 QA 回落写 `notes` 覆盖率 = **100%**。
- 坐标与块类型：`ChunkCoordinateStrict` 全仓 Grep 残留 = **0**；所有发布分段 100% 通过无条件坐标契约校验；父子子区间越出父区间次数 = **0**；`BuiltInMaxChunks` 在全新/复用/校对路径统计口径一致（隐藏父行不计入）。
- 检索预算：非首条保底场景下，最终送入模型的 `<knowledge_context>` 累计 `FeedTokenCount` 超出 `CitationTokenBudget` 与 `MaxContextTokens` 有效上限的次数 = **0**；指标上报 `contextTokens` 与累加值一致率 = **100%**。
- 版面质量与护栏：
  - 合成双栏测试集中无 `Order` 图表跨栏误插率相比改造前显著下降（既定 20 个跨栏对抗用例全部插入正确栏锚点）；
  - 纯目录页内容保留率 = **100%**（不被目录清洗清空）；触发单页保留率护栏的页面回滚执行率 = **100%**；
  - 在人工抽检样本集上，被清洗剔除的非目标文本中误伤正文的 span 比例 **≤ 1%**（超标则收紧默认阈值，宁保守勿激进）；断词合并后坐标契约 100% 通过。
- 格式边界与需求文档：`.doc/.xls/.ppt` 在知识文档创建前被统一拦截且返回含目标新格式的中文提示；前端 `accept` 与后端 `AllowedExtensions` 一致；需求说明 06 按 §14 完成修订，评审确认无“不引入 tokenizer / 144 DPI 二次渲染 / Basic 解析档”旧表述残留。
- 门禁全绿：§11.3 所列后端 `./tools/gate.ps1`（发布前含 `-Profile Full`）、`contract-gate.ps1` 与前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全部退出码为 0，无通过 `Skip` 掩盖本可运行的离线用例。

### 15.3 P2 验收与开启条件

- `KB-P2-01`：开关关闭时行为与基线完全一致（零 diff）；开启时预裁剪/校准缓存键仍 100% 符合“键随实际模型输入”不变量，且真实评测报告证明 Recall@5 与 MRR 不低于基线、超窗 400 批次重试次数显著下降，方可讨论默认值。
- `KB-P2-02`：`tree_kind='raptor'` 节点混入默认结构树查询或 Wiki `RefId` 的次数 = **0**；RAPTOR 失败不破坏同文档结构树/页索引/Wiki 主产物；零额外源块 Embedding 调用；过 FR-17.7 同口径三项收益阈值（参照 `MinMultiHopRatio=0.2`、`MinAnswerQualityLift=0.1`、`MinCitationAccuracy=0.6`，若独立配置 RAPTOR 阈值节则按其值）且报告留档前，全局与库级默认保持关闭。
- `KB-P2-03`：≥300 问评测集基线报告与对比实验报告归档可回放，策略标签不同、并发与预算口径一致；任何默认权重/候选参数调整都有真实环境数据支撑。

---

## 16. 风险应对与产品默认决策（方案内已给默认结论，无需阻塞开工）

| 决策 / 风险点 | 本方案采用的默认决策（推荐） | 备选方案与触发改变条件 | 风险与缓解 |
| --- | --- | --- | --- |
| `.doc/.xls/.ppt` 旧二进制 Office 支持 | **本期不支持，统一前置拒绝并明确提示转换格式**（NG2） | 若产品上线前确认旧档案导入为刚需，单独立项增加受控转换 sidecar（独立容器内 LibreOffice 无头转换，通过内网 HTTP 调用，URL 纳入 `OutboundPolicyGuard` 与部署编排；绝不在 Api 进程内 `Process.Start` shell 调转换） | 直接拒绝可能影响少量存量用户：前端支持列表和帮助文案明确展示格式对照，报错给出具体替代扩展名，体验可预期 |
| 纯外部向量库且关键词通道不可用时的缺向量块 | **允许部分向量发布**：文档仍 `Ready`（不阻塞正文入库），记录 `vector_status` 与文档向量覆盖率并在详情显示明显告警 | 若后续业务要求某类核心库必须 100% 向量化才准发布，再按库增加“严格向量完整模式”开关（本期不加该开关，避免扩大范围） | 用户可能疑惑“明明上传成功却向量搜不到某段”：文档详情展示向量覆盖率和原因（预算/超窗），并提供调高预算重跑入口 |
| 复用上一代缺向量块的补齐预算 | 补齐调用**共享当前文档补齐预算**，且只对上一代缺向量块派发 | 若运维希望重跑一定补全，可调高 `EmbedBudgetBlocksPerDocument` / `EmbedBudgetTotalSeconds` 后重跑 | 补齐仍失败则保持结构化缺向量状态并如实展示，不伪造向量；文件名权重对补齐全量有效块重算空间一致 |
| 编译执行并发与轮询开销 | 默认 `WorkerConcurrency=2`、租约 300s、心跳间隔 = 租约 1/3、轮询 2s + 本地容量 1 唤醒 hint | 小规格单机把并发调 1；大库积压集群部署增加 AiWorker 副本即可水平扩展 | LLM 抽取是 I/O 密集，单文档长耗时不阻塞其他槽位；租约必须覆盖模型单次超时（`AiKnowledgeConfigRules` 或注释提示租约配置勿小于模型超时） |
| `ai_knowledge_structure_node` 加 `tree_kind` 后的遗漏过滤 | WP-2 一次性给所有既有结构树查询加 `TreeKind == "structural"` 条件，并在模块测试中固定“默认只返回 structural”断言 | 无（这是隔离正确性底线） | 若漏加过滤，RAPTOR 节点会污染 `navigate_tree`；通过代码评审 checklist + Grep 清单 + 测试三重拦截 |
| RAPTOR 收益不达预期 | 默认全局关闭、库级 `null`（跟随全局）；只做管理端预览和评测通道 | 实测多跳占比高且三项阈值达标后，再由产品决定是否推荐按库开启；永不直接替换 `StructureTreeBuilder` 或混入默认关键词/向量融合 | 摘要幻觉风险：沿用现有编译只读旁挂与引用回源约束，不替代原文证据；LLM 缓存键含 PromptVersion 防跨版本串结果 |
| 版面清洗误删正文 | 强护栏：分栏后才去重、纯目录页不删、灰区比例不删、首页大标题保护、低置信水印不删、单页保留率过低整页回滚 | 若某类特殊版式（如极窄边注密集论文）回滚率过高，调窄该类规则适用范围而非放宽正文保护阈值 | 回滚后该页退化为改造前行为，保证“下限不低于现状”，通过指标监控回滚率持续调优 |

---

## 17. 四视角评审结论与修订记录（2026-12-30）

> 本节为评审稿，评审方式：对方案引用的源码锚点逐条只读复核（后端 AIKnowledge / Documents / Api.Contracts / SharedKernel / AiOptions / config.manifest / 实体映射 / 前端 contracts 与编译面板），并结合两份独立代码走查报告交叉验证。评审未修改任何业务代码；本节与正文修订即"审查完成后直接修改原文档"的产物。

### 17.1 评审结论摘要

| 视角 | 结论 | 主要修正 |
| --- | --- | --- |
| 产品经理 | 问题真实、必要性强，方案为当前能力下的最优解；接受"部分向量化可发布"等 5 项行为变更，但必须在界面与需求基线中显式化 | 明确句向量预算作用域；补齐向量覆盖率展示与原因分布的验收条目 |
| 系统架构师 | 分层落位、事务边界、fencing 设计正确且与仓库硬约束兼容；存在 4 处实施级陷阱（诊断 DTO 位置参数、映射 Position 冲突、GodClass 阈值、前端组件预算） | 全部转为实施约束 R1~R4 |
| 高级程序员 | 重复来源判断成立（digest 中和规则、三路径向量编排、占位判定分散）；未发现方案引入的新冗余；有 2 处方案未覆盖的等价缺陷 | 检索侧缓存改造、结构树查询过滤清单 |
| 质量保障 | 测试策略可落地（Fake/Substitute/SQLite 均具备），但并发与租约测试缺少基础设施约定，基线记录未定义 | 补充 R7~R9 |

### 17.2 源码锚点核验（抽查结论）

以下方案断言经只读复核**属实**，可作为实施依据：

- `IndexEmbeddingService` 的裁剪向量写入原文键（KB-P0-01）、`__mud_filename__:` 前缀被当作模型输入（KB-P0-02）、维度不符抛 `ServiceException`（KB-P0-03 之一）、阶梯 `[1,.75,.5,.25,.125]` 与地板 64 token。
- `AiKnowledgeIndexingPipeline.ReuseChunksAsync` 重新嵌入并重新加权（KB-P0-04）；全量分支句向量未传预算、块向量传 `onDegraded`（KB-P0-05 之一）。
- `AiKnowledgeCompileStore.LoadChunksAsync` 仅过滤 `DocumentId && IsVisible`（KB-P0-08）；`CompleteAsync` 先删插后 CAS、CAS 失败仅记日志（KB-P0-07）；`TryBeginAsync` 捕获全部非取消异常、`force` 绕过互斥（KB-P0-07）。
- `AiKnowledgeCompileRequestChannel` 容量 1000 + `DropOldest` + 忽略 `TryWrite`（KB-P0-06）。
- 契约错位（KB-P0-09）：`AiKnowledgeCompileEnqueueResult.Status` 实际取值 `accepted/disabled`，而 TS 侧声明为编译状态联合类型；`useCompileHealth` 仅在 `status === 'compiling'` 时启动轮询。
- 检索计量（KB-P1-06）：`ComputeKeepMask` 传入子块 `Row.TokenCount`、`contextTokens += row.TokenCount`，而 `<knowledge_context>` 正文用 `feed`；`ListParentContentsAsync` 投影不含 `TokenCount`（三处均已逐行核实）。
- 配置事实：`FileNameEmbdWeight=0.1`、`ChunkCoordinateStrict=true`、`CitationContextTokenBudget=4000`、`BuiltInMaxChunks=5000`（位于 `AiVectorStoreOptions` 而非 Rag 节）、`config.manifest.json` 未登记 `ChunkCoordinateStrict`/`FileNameEmbdWeight`。
- 实体映射：`Map<AiKnowledgeChunk>` 位于 `Persistence/AiKnowledgeEntityMappings.cs`（Position 上限 **34**，且**非单调递增**，如 `HeadingLevel=33` 夹在 `Heading=13` 与 `Page=14` 之间）；`Map<AiKnowledgeCompileState>` 位于 `Persistence/Compile/AiKnowledgeCompileEntityMappings.cs`（Position 上限 **18**，与附录 B 描述一致）。
- 版面层：`RegionOrderer.Order` 是唯一排序入口，无 `Order` 区域按全局 `Top` 分桶、**桶内先 Left 后 Top**，整页无 `Order` 才回退 `PdfReadingOrder`；`PdfPageProcessor` 每页只光栅一次，文字层/OCR 混合页已有重叠去重（`PdfMixedPageText`，IoU 0.5）。

### 17.3 产品经理视角

**问题真实性**：抽查的 9 项 P0 中 8 项（KB-P0-01~08）逐条实锤，KB-P0-09 属契约与交互不一致，亦属实。P1 中 KB-P1-01（digest 中和规则与执行侧不一致）、KB-P1-03（占位判定分散、容量把隐藏父行计入）、KB-P1-06（token 计量失真）、KB-P1-07（格式白名单双源）均核实成立。

**必要性**：P0 直接造成跨文档静默检索污染、索引成本浪费、编译任务丢失/串写，属发布阻塞级；P1 影响结果可解释性与版面质量，首版交付必要。方案与"项目未发布、可一步到位重构"的前提匹配，未发现更低成本的等效路径。

**行为变更确认（须写入验收）**：① 预算耗尽从"整篇失败/空向量拖垮检索"改为"缺向量块不参与向量召回、保留正文与关键词通道"；② 开启文件名权重时跳过无向量块而非抛错；③ digest 命中不再重算向量（省成本，且依赖 digest 已含模型/权重/契约版本）；④ 重编点击后即使处于 `pending` 也触发轮询刷新；⑤ 编译输入绑定索引代次，跨代完成时产物标注对应代次而非强行标 `Ready`。以上均需在管理端提示与 §14 需求基线同步中体现，避免用户把"部分向量化"误认为故障。

**最优解评估**：`vector_status`/`reason_code`/`dimension` 三列表达优于"空字节猜状态"，且便于 SQL 过滤与治理统计；编译单表承载"意图 + 租约 + 最近产物"并保留唯一索引，避免双写；两者均为当前能力下的合理选择。唯一需要收紧的是句向量与块向量的预算作用域表述（原文"推荐……固定口径"留有摇摆空间），已在 §6.2.5 定稿。

### 17.4 系统架构师视角

**闭环与兼容性**：后端改动全部落在既有模块与分层内（Core 只引用 SharedKernel / Api.Contracts / Infrastructure.Abstractions），未新增模块、宿主或测试工程；`ITransactionalCommand` 承载 Complete/Fail 的事务边界，先 fencing 后删插的顺序正确；`RunToken` + 租约 + `RequestedSeq` 构成完整 fencing，支持多执行端水平扩展。前端以 `@mud/contracts` 为唯一类型源、`model.d.ts` re-export 自动跟随，契约收敛方向正确。

**实施级陷阱（新增约束）**：

- **R1（诊断契约）**：`DocumentExtractionDiagnostics` 是 positional record，且尾部已有 `DescribedRegionCount`/`SkippedRegionCount` 默认值先例；追加计数字段必须同步更新 `PdfPageRun.ToDiagnostics` 的位置实参（当前为位置构造），否则编译期即可暴露，但易漏改 `PdfOutcomeMerger` 汇总口径。已计数的 `TimeoutPages`/`CorruptedPages` 目前未进 DTO，可一并纳入。
- **R2（映射位置）**：`AiKnowledgeChunk` 新增列 Position 必须从 **35** 起且互不重复（现有 1–34 已占用但非单调）；`ai_knowledge_compile_state` 新队列/租约列从 **19** 起。同时所有新增列必须加入 `BuildUpdate` 的显式 `.Set` 列表与相应读取投影，避免 CAS 回写清空。
- **R3（排序入口容量）**：`RegionOrderer` 受 `GodClassArchitectureTests` LOC 阈值（47）扫描，栏归属与栏内插入若全部塞入该类必然触顶；应新增 `ColumnAssigner`/`LayoutRegionDeduplicator` 等独立类，`RegionOrderer` 只保留"取 Order 主脊 + 调用栏内槽位"的编排，且必须保留"桶内先 Left 后 Top"的既有语义。
- **R4（前端预算）**：`compile-panel.vue` 的 `<script setup>` 已约 239 行，距 `component-budgets` 的 `scriptSetup=250` 仅约 11 行余量；新增逻辑必须落在 composable 或 `utils/compile-presenters.ts`，不得继续膨胀 SFC。

**其他确认**：`IEmbeddingCache` 生产实现唯一（`DistributedEmbeddingCache`，Scoped），无 Null 兜底注册；接口签名改造会波及检索侧（见 R5）。键命名空间 `emb2:`/`emb2fn:` 使旧缓存永不命中，跨版本安全。

### 17.5 高级程序员视角

**重复与冗余排查结论**：方案识别的三处重复（`IndexDigest` 手写中和规则、三条向量路径各自编排、占位/坐标判定分散）均成立，收敛方向正确。未发现方案自身引入的新冗余：`VectorDimension` 列虽可由字节长度派生，但为 SQL 过滤与治理所必需；`CachedEmbedding` 与 `ChunkVectorOutcome` 职责不重叠（前者是缓存信封，后者是每块结果）。

**方案未覆盖的等价缺陷（须补入 WP-1）**：

- **R5（检索侧缓存）**：`QueryEmbeddingService.EmbedQueriesAsync` 直接以 query 原文读写 `IEmbeddingCache`，接口改造会强制其变更；其键必须改用同一 `EmbeddingCacheKeyFactory` 口径（已并入 §6.2.2 正文），否则索引与检索两套键空间长期并存。
- **R6（复用分支的输入一致性）**：`ReuseChunksAsync` 中 `EnsureBuiltInCapacity(reusable.Count)` 与全量分支 `textChunks.Count` 口径不同，需统一为"实际参与向量化的可见块数"（与 WP-3 的容量口径合并处理）。

**可维护性提醒**：仓库注释门禁禁止 `BUG-\d+`/`PRD-\d+`/`§\s*\d` 与装饰线；方案文档通篇使用该类编号，实施时代码注释必须改写为中性描述（如"超窗裁剪结果不得写回原文缓存键"），commit 信息亦不得出现开发代号（用户已明确要求）。

### 17.6 质量保障视角

**可落地性**：测试工程齐备（`MudAdmin.Modules.AiKnowledge.Tests`、`MudAdmin.UnitTests`），已具备 `MemoryEmbeddingCache` Fake、NSubstitute 用法与 SQLite 检索测试基座；KB-P0-01/02/03/04 可用 Fake 客户端捕获模型输入与缓存键做精确断言，KB-P0-09 可做契约序列化快照测试，KB-P1-06 已有"预算 5 / 两块各 3 token"的现成断言可扩展。方案 §11 门禁矩阵与仓库 `tools/gate.ps1`、`tools/contract-gate.ps1` 对齐。

**缺口与补充约束**：

- **R7（并发/租约测试基础设施）**：租约抢占、心跳续租、RunToken fencing 的并发正确性无法用 SQLite 并行写覆盖，需约定一种可重复的验证方式（MySQL/SQLServer 测试库上的并发用例，或确定性单测覆盖 SQL 条件 + 受控进程内并发演练），并写入 WP-2 完成定义。
- **R8（基线记录）**：WP-0 必须记录现有测试总数、耗时与全绿结论，作为后续每批提交的回归对照；否则"未引入回归"无法举证。
- **R9（指标验收）**：`ContextTokens` 计量修正后需新增/更新断言，防止"上下文实际 token 远超预算"再次发生；建议对 `FeedTokenCount` 增加下界保护（避免父块正文为空时计量为 0）。

### 17.7 已并入正文的修订清单

| 编号 | 位置 | 修订内容 |
| --- | --- | --- |
| M1 | 文档头 | 状态更新为"已评审 / 待实施"，版本 v1.1 |
| M2 | §6.2.2 | 新增"检索侧同步改造"段（R5）：`QueryEmbeddingService` 必须同批切换到统一缓存键工厂 |
| M3 | §6.2.5 | 句向量/块向量预算作用域定稿为共享同一 `EmbeddingBudget` 协调器 |
| M4 | §17 | 本章全部内容（评审结论、锚点核验、R1~R9 约束） |

正文其余章节经复核无需修改；附录 B 的行号记录与本次核验一致（个别符号位置漂移以符号名为准，已符合阅读约定）。

### 17.8 遗留存疑项（不阻塞开工）

1. `AiKnowledgeCompileHealthVo` 是否需要独立的 `activeTaskCount` 字段：现有前端以 `compiling` 计数 computed 表达，方案 §8.4 改为 `pending|compiling` 轮询后语义足够；建议不加新字段，避免契约膨胀（实施时按 §8.4 落地，若产品另有所求再议）。
2. 每批缓存落盘频率：方案要求"每完成一批落一次"。按 `EmbeddingBatchSize` 常规规模，额外往返开销可接受且换来崩溃恢复收益；先按每批实施，WP-7 评测阶段如观察到缓存写放大成为热点再降频。
3. `RetrievalCitationAssembler` 现有"第一条候选永不因预算裁剪"（`citations.Count > 0` 条件）是否保留：该行为与"整块丢弃不中途截断"的既有设计一致，建议保留并在测试中固化，避免本次改造顺手改变语义。

---

## 附录 A：关键工程接口签名速查（实施基准）

以下为帮助开发对齐命名与分层的契约草案，具体属性 `Position`、命名空间后缀按周边文件惯例微调，但字段语义与约束不得偏离正文。

### A.1 编译领取上下文与仓储签名

```csharp
public sealed record AiKnowledgeCompileClaim(
    long KnowledgeId,
    long DocumentId,
    int IndexGeneration,
    string RunToken,
    string LeaseOwner,
    DateTime LeaseUntilUtc,
    long StartedRunSeq,
    bool Force,
    int AttemptCount);

public sealed record CompileEnqueueIntent(
    long KnowledgeId,
    long DocumentId,
    int TargetIndexGeneration,
    bool Force,
    int Priority); // 使用常量：ManualPriority = 10, IndexAutoPriority = 0

public interface IAiKnowledgeCompileStore
{
    // 入队与对账：返回该行本次是新建/唤醒（Accepted）还是合并进已有待办（Coalesced）
    Task<CompileRequestOutcome> RequestAsync(CompileEnqueueIntent intent, CancellationToken ct = default);

    Task<AiKnowledgeCompileClaim?> ClaimNextAsync(string leaseOwner, TimeSpan leaseDuration,
        CancellationToken ct = default);

    Task<bool> RenewLeaseAsync(long knowledgeId, long documentId, string runToken, string leaseOwner,
        DateTime newLeaseUntilUtc, CancellationToken ct = default);

    Task<bool> ReleaseLeaseToPendingAsync(long knowledgeId, long documentId, string runToken,
        CancellationToken ct = default);

    Task<IReadOnlyList<AiKnowledgeCompileChunkView>> LoadChunksAsync(long documentId,
        int indexGeneration, CancellationToken ct = default);

    // LoadStateAsync / ListReadyDocumentIdsAsync / LoadHealthAsync / PurgeAsync 等保留并按新 VO 调整
    Task<AiKnowledgeCompileState?> LoadStateAsync(long knowledgeId, long documentId,
        CancellationToken ct = default);
}
```

### A.2 `IndexDigest` 规范化投影要求

- 在 `IndexDigest` 内定义私有 `sealed record ChunkDigestProjection(...)`，字段与 `EffectiveChunkingSpec` 中影响切块产物的字段**一一显式对应**（含 `Source` 或归一后值：注意若库级显式设置与全局默认值恰好解析出完全相同的有效分块参数，digest 是否应相同？**建议按“最终有效执行值”计算 digest 而非 `Source` 标签**——因为切块产物只看有效参数，与参数来自库级还是全局默认值无关；仅 `PipelineVersionId`/`PipelineHash`/`ManualBoundariesHash` 等确实影响溯源/执行的字段才进 digest。这样用户把全局默认值显式写进库级表单也不会触发无意义的全库重建）。这一点比 §6.4 泛述更精确：**digest 序列化最终有效值字段（`SizingUnit, Target, Overlap, Delimiters, OverlapPercent, ContextSize, TableRows, ParentChild, ParentTarget, Auto*, Strategy/Preset（仅当确实改变算法分支）`），不把纯来源标签 `Source` 纳入导致误失效**。
- `PipelineVersionId`/`PipelineHash`：若 `PipelineHash` 已唯一标识管线快照内容，保留 `PipelineVersionId` 亦可（版本 ID 不同即意图重跑），保持显式语义并写注释。

### A.3 编译 Dispatcher 循环骨架（伪代码级约束）

```csharp
// 单槽位循环要点（在 BackgroundService 内）：
// 1. 注入 IServiceScopeFactory + IOptionsMonitor<AiRagOptions> + TimeProvider，不直接注入 Scoped 的 Executor。
// 2. 每轮：
//    - 检查 DispatchEnabled，为 false 则 Delay(PollInterval) 后 continue。
//    - 创建 scope 解析 IAiKnowledgeCompileStore，调用 ClaimNextAsync。
//    - 领到任务：在同一外层或内层 scope 解析 AiKnowledgeCompileExecutor 执行；
//      同时启动心跳 Task（用 linked CTS，主任务结束后 cancel 心跳 Task 并 await 忽略取消异常）。
//    - 领不到任务：跳出内层排空循环，await Task.WhenAny(signalReader, Task.Delay(pollInterval, stoppingToken))。
// 3. ExecuteAsync 捕获 OperationCanceledException when (stoppingToken.IsCancellationRequested)：
//    必须 break 并让 BackgroundService 正常退出（不要当失败记 Failed）。
```

---

## 附录 B：源码证据索引（便于评审快速复核）

> 行号为方案制定时只读核查记录，实施修改后会漂移，以符号名为准。

| 文件（相对仓库根） | 核查要点 |
| --- | --- |
| `backend/modules/AIKnowledge/Core/Application/Indexing/Stages/IndexEmbeddingService.cs` | `:38-116` 文件名加权对非 `dimension` 长度抛异常、`__mud_filename__:` 缓存键被当 `texts` 传入模型；`:136-279` 缓存按 `texts` 读写、预算 `effectiveTotal` 截断、循环外一次性写 `fresh`、裁剪向量写入 `fresh[texts[index]]`；`:289-340` 阶梯 `[1, .75, .5, .25, .125]`、地板 64 token、耗尽返回 `Empty` 与注记 |
| `backend/modules/AIKnowledge/Core/Application/Indexing/AiKnowledgeIndexingPipeline.cs` | `:254-299` `ReuseChunksAsync` 传 `embeddingBudget` 重新 `EmbedTextsAsync` 并调 `ApplyFileNameWeightAsync`、复用 `EnsureBuiltInCapacity(reusable.Count)`；全量分支 `EnsureBuiltInCapacity(textChunks.Count)`（约 `:185` 附近） |
| `backend/modules/AIKnowledge/Core/Application/OcrProofread/AiKnowledgeOcrProofreadIndexer.cs` | `EnhanceInputs` 后块向量调用未传 `onDegraded`、句向量调用无预算、`EnsureBuiltInCapacity(textChunks.Count)`、`qaPreset ? false : knowledge.AutoQuestions` |
| `backend/modules/AIKnowledge/Core/Application/Indexing/IndexDigest.cs` | `:18-42` DPI/版本常量（`DigestSchemaVersion=6`、`ChunkKernelVersion=3`、`EmbeddingInputContractVersion=1`）；`:90-155` `pipelineBound` 自行中和参数、`AutoQuestions` 写死 `false` 与执行侧不一致、`TableContextSize`/`ImageContextSize`/`FileNameEmbdWeight`/`TokenizerAssetId` 已在摘要内 |
| `backend/modules/AIKnowledge/Core/Application/Chunking/KnowledgeChunker.cs` | `ChunkByPreset` 的 `one` 整篇与 `qa` 仅 `IsQaContent` 走 QA、否则约 `:106-108` 只 `Log.QaShapeFallback` 不写 `notes`；DSL 用 `BuildOptions(rag, null, null)` |
| `backend/modules/AIKnowledge/Core/Application/Chunking/ChunkCoordinateContract.cs` | `Verify` 允许零长块但要求非空区间时 `Text` 非空，校验 `PrefixText + body` 与起点单调；被 `ChunkCoordinateStrict` 开关控制（`AiOptions.cs` 默认 `true`） |
| `backend/modules/AIKnowledge/Core/Domain/AiKnowledgeChunk.cs` / `TextChunk.cs` / `AiKnowledgePlaceholderPolicy.cs` | `Vector` 为 `byte[]` 默认 `[]`；`SourceKind` 为 `auto/manual/dsl`；`TextChunk` 已有 `SemanticSource/RegionLabel/Keywords/SemanticDescription`；`IsPlaceholder` 用 `Content` 空白或 `SemanticSource` 非空判定 |
| `backend/modules/AIKnowledge/Core/Persistence/VectorStores/BuiltInVectorStore.cs` | `:109-189` SQL 未过滤向量状态，进程内 `vector.Length != expectedLength` 抛 `InvalidOperationException`；余弦打分 `dot/(queryNorm*norm)` |
| `backend/modules/AIKnowledge/Core/Persistence/VectorStores/PgVectorVectorStore.cs` / `QdrantVectorStore.cs` / `AiVectorCodec.cs` | 均强制集合 `Distance == "Cosine"`；PgVector 分数为 `1 - (<=>)`，Qdrant 直接取 `score`；`AiVectorCodec.Validate` 拒绝维度不符与非有限值 |
| `backend/modules/AIKnowledge/Core/Persistence/Indexing/AiKnowledgeVectorOutboxWriter.cs` | `:116-134` `LoadVectorRecordsAsync` 未过滤空向量且拉整行实体；`LoadVectorIdsAsync` 调用前者并取 ID（连带把所有向量转 `float[]`） |
| `backend/modules/AIKnowledge/Core/Events/AiKnowledgeCompileRequestChannel.cs` | 容量默认 1000、`BoundedChannelFullMode.DropOldest`、`EnqueueAsync` 调 `TryWrite` 忽略结果 |
| `backend/modules/AIKnowledge/Core/Application/Compile/AiKnowledgeCompiler.cs` | `RecompileAsync` 权限 `EditBit`、有效 `CompileEnabled` 校验后循环 `channel.EnqueueAsync`，返回 `AiKnowledgeCompileEnqueueResult(true, "accepted", "已投递...")`；关闭返回 `(false, "disabled", "知识编译未启用")` |
| `backend/modules/AIKnowledge/Core/Persistence/Compile/AiKnowledgeCompileStore.cs` | `:20-32` `LoadChunksAsync` 无 `IndexGeneration` 过滤；`:59-98` `TryBeginAsync` 捕获所有非取消异常当并发首编、`!force && Compiling` 拒绝、`force` 绕过且无 `LeaseUntil`；`:100-130` `CompleteAsync` 先 `DeleteArtifactsAsync`+`InsertArtifactsAsync` 最后 `BuildUpdate` CAS 且失败只打日志；`:132-166` `FailAsync`/`UpdateStageAsync` 无 `RunToken`/digest 校验 |
| `backend/modules/AIKnowledge/Core/Application/Compile/AiKnowledgeCompileExecutor.cs` | `:101-154` 读分段与算 digest 后才 `TryBeginAsync`；`:217-235` 直接 `CompleteAsync`、停机取消不写失败但无租约释放（因原无租约字段）、异常统一 `FailAsync` |
| `backend/modules/AIKnowledge/Core/Persistence/Compile/AiKnowledgeCompileEntityMappings.cs` | `:156-182` `ai_knowledge_compile_state` 映射（`digest` 列、`uk_ai_knowledge_compile_state_doc`）；`:14-40` 结构树无 `tree_kind`；`:185-206` Claim 含 `ChunkId` |
| `backend/modules/AIKnowledge/Jobs/AiKnowledgeCompileDispatcher.cs` / `AiKnowledgeJobsModule.cs` / `Core/AiKnowledgeModule.cs` | Dispatcher 从内存通道单读者消费；`AddMudAdminAiKnowledgeIndexDispatcher` 注册后台服务；`AiKnowledgeModule` 注册通道单例；Api 组合根按自执行条件注册 |
| `backend/modules/AIKnowledge/Core/Application/Commands/AiKnowledgeCompileSettingsCommands.cs` | Command 未实现 `ITransactionalCommand`；更新设置后调用 `compiler.RecompileAsync(force: true)` 写内存队列；通用更新在 `AiKnowledgeBasicCommands.cs` 显式拒绝夹带编译开关 |
| `backend/modules/AIKnowledge/Api/Controllers/AiKnowledgeController.cs` | `Limits()` 返回 `SupportedExtensions` 与 `DocumentMediaFormats.All`；`RecompileDocument`/`Recompile` 直接调 `compiler.RecompileAsync` 返回 `R<AiKnowledgeCompileEnqueueResult>` |
| `backend/framework/MudAdmin.Api.Contracts/AI/AiKnowledgeCompileContracts.cs` / `IEmbeddingCache.cs` / `IEmbeddingClient.cs` | `EnqueueResult.Status` 为 string；`IEmbeddingCache` 以文本为 key 匹配 `ReadOnlyMemory<float>`；`AiEmbeddingResult` 无 `PromptTokens` |
| `backend/framework/MudAdmin.AI/Caching/DistributedEmbeddingCache.cs` | `IEmbeddingCache` 唯一生产实现，`AiServiceCollectionExtensions.cs` 以 `Scoped` 注册 |
| `backend/modules/AIKnowledge/Core/Application/Retrieval/Stages/AiKnowledgePostRetrievalPipeline.cs` / `RetrievalCitationAssembler.cs` / `RetrievalByChildren.cs` | 前处理 `MaxContextTokens` 用子块 `Row.TokenCount`；组装器提升后 `context` 拼父块 `feed`，但 `:128,149` 用 `row.TokenCount` 判断与累加，`contextTokens` 进 `AiKnowledgeMetrics.ContextTokens`；`RetrievalByChildren` 按 `(DocumentId, ParentKey)` 聚合、分数均值、引用最佳子块 |
| `backend/modules/AIKnowledge/Core/Application/Retrieval/Stages/AiKnowledgeFusionProcessor.cs` / `RetrievalModels.cs` / `AiVectorWeightedFusion.cs` | 默认 `WeightedSum`、权重钳 `[0,1]` 缺失通道按 0 加；`RetrievalRerankPolicy` 需 `RerankEnabled` 且配置了 `RerankModelKey`，候选上限按 `RerankCandidateLimit` |
| `backend/framework/MudAdmin.Documents/Extraction/Layout/RegionOrderer.cs` / `DocumentLayoutAnalyzer.cs` / `Pdf/PdfPageProcessor.cs` | 模型 `Order` 主脊、无 `Order` 按全局 `Top` 插槽、整页无 `Order` 走 `PdfReadingOrder`；每页一次光栅不自渲染；`RegionOrderer` 受 `GodClassArchitectureTests` 扫描 |
| `frontend/packages/contracts/src/ai/knowledge-compile.ts` | `AiKnowledgeCompileEnqueueResult.status` 错用 `AiKnowledgeCompileStatus`；`ArtifactCounts` 缺图谱字段；`AiKnowledgeCompileId = number \| string` |
| `frontend/admin/src/api/ai/knowledge/model.d.ts` | 已核实为 `export type { ... }` re-export，非重复声明 |
| `frontend/admin/src/views/ai-knowledge/workspace/composables/use-compile-health.ts` | 已具备 5s 轮询、隐藏暂停、KeepAlive 首挂去重与失败保留快照；但 `compilingCount` 只算 `compiling` 导致 `pending`/未领取状态不轮询 |
| `backend/tests/MudAdmin.UnitTests/Documents/Extraction/Layout/RegionOrdererTests.cs` / `backend/tests/MudAdmin.Modules.AiKnowledge.Tests/Testing/AiKnowledgeComposition.cs` | 版面排序测试所在工程与目录；测试组合根直接 `new AiKnowledgeCompileRequestChannel()` 需随 WP-2 删除 |

---

**方案结束。**

---

## 18. 实施状态（2026-12-31 核验）

> 本节为实施核验记录，正文设计不变；未实施工作包在开工时按正文执行。

### 18.1 已完成

- **WP-0 / WP-1（`KB-P0-01`~`05`）**：缓存键工厂（`EmbeddingCacheKeyFactory`，`mud-emb-v2` / `mud-emb-filename-v2`）、`CachedEmbedding` 裁剪语义、块级 `vector_status`/`vector_reason_code`/`vector_dimension`、`IndexVectorComputationService` 三路径统一、`BuiltInVectorStore`/outbox 缺向量过滤与墓碑解耦、digest 复用直接复用上一代有效字节均已落地并过门禁。本次额外修复文件名加权把有效块误写 `filename_unavailable` 原因码的缺陷，并补齐 outbox 装载查询测试。
- **WP-2（`KB-P0-06`~`09`）**：`AiKnowledgeCompileRequestChannel` 已物理删除，改为 `ai_knowledge_compile_state` 单表任务 + `RequestedSeq`/`RunToken`/租约 CAS + 事务内先 fencing 后删插产物 + `IndexGeneration` 绑定；健康/产物 VO、契约与前端 `pending`/`compiling` 轮询、编译面板字段均已对齐。本次额外修复：索引完成后编译入队失败会反向拖垮索引结果、digest 复用被多余 `Ready` 状态限制、租约候选读取大字段。
- **WP-4（`KB-P1-06`）**：父块 `ParentChunkContext(Content, TokenCount)` 随父正文读出，`PromotedKnowledgeCandidate.FeedTokenCount` 参与预算与 `ContextTokens` 计量，`CitationTokenBudget` 与 `MaxContextTokens` 双重取严，首条超限保底留痕；父块读取补 `Ready` 过滤。
- **WP-6（部分，`KB-P1-07`）**：`.doc/.xls/.ppt` 在知识库上传与文档中心导入前置拦截并给出转换目标文案；前端上传弹窗本地预检与 i18n 同步；`docs/需求说明-06` 按已落地变更同步（向量状态、编译队列/租约/digest v5、解析档拆分、tokenizer 口径、容量口径、引用预算）。
- **WP-3（`KB-P1-01`~`04`）**：新增不可变 `EffectiveChunkingSpec` 作为唯一生效切块快照，主流水线/校对管线/摘要统一消费；显式 `content_kind`（text/table/placeholder/hidden_parent）贯通切块、坐标契约、占位护栏与向量输入；坐标契约恒开并删除 `ChunkCoordinateStrict`，父子父行区间对齐子块并集并校验包含关系；QA 回落统一写 `qa_shape_fallback:` 注记并进文档降级诊断；父子目标下界硬校验；`IndexDigest` 升 v7 / 分块内核 v4 / 嵌入输入契约 v2。

### 18.2 工作包实施状态

- **WP-5（`KB-P1-05`）**：已落地栏缝识别与栏号标记、以栏缝中点初始化的一维 KMeans 栏心细化、通栏分段的栏流排序、同页同栏相同/子串包含文本的几何约束去重、跨页重复页眉页脚/底部页码/夹杂目录行护栏剔除、整页目录保护与正文保留率回滚、英文连字符跨行断词合并、逐框审计明细与单条 Debug 结构化日志，并扩展抽取诊断汇总字段（疑似水印按中部跨页重复短文本计数标记，仅诊断不删除）。
- **WP-7 / P2（`KB-P2-01`~`03`）**：评测集、Embedding usage 校准、RAPTOR 变体；默认关闭项，未开工。

### 18.3 已完成部分的遗留偏差收口记录

1. 句向量与文件名向量不计入块向量预算：核对 `需求说明-06` FR-11 与实现一致（预算只覆盖分段向量阶段），属产品口径决策而非缺陷；是否改为共享预算仍需产品确认，本项维持现状。
2. 命中裁剪缓存时已补齐降级注记回放：缓存命中 `Truncated=true` 的向量时，除还原 `truncated_embedded` 状态与 token 数外，按命中数量与合计 token 回放逐块注记，消除复用路径静默丢诊断（已补回归测试）。
3. `filename_unavailable` 死原因码已移除：文件名加权不可用只记日志与文档级降级注记、不落块级原因码；闭合集合删除该常量与展示分支，并在契约注释中固化「只登记真实会落库的原因码」。
4. 编译健康 `documentCount` 口径已明确：后端契约注释说明其为参与编译的 `Ready` 文档数（非库内全部文档数），前端契约同步注释，面板文案改为「参与编译文档 N」。
5. 版面层护栏收口：页内去重补齐「同栏」约束（分段输出携带栏号，跨栏相同文本一律保留）；正文保留率兜底计入目录行重写损失，触发回滚时整页恢复原文；护栏清洗剔除分段后行框组同步收缩，行快照不再因组数错位被丢弃；栏归属删除只写不读的通栏标记与未使用入参，过窄列护栏改为按栏缝切分后的真实列宽判定。

后续开工建议仍按 `WP-0 → (WP-1 ∥ WP-2) → WP-3 → WP-4 / WP-6`，`WP-5` 独立并行，`WP-7` 评测驱动收尾；每个 WP 完成即以对应测试清单与 §11/§15 门禁作为合入准绳。


