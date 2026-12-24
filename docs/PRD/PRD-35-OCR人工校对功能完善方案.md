# PRD-35 OCR 人工校对功能完善方案

| 项 | 内容 |
| --- | --- |
| 文档版本 | v1.1 |
| 日期 | 2026-12-23（v1.1 复评修订） |
| 评审角色 | 产品经理、系统架构师、高级程序员、QA |
| 状态 | 方案定稿并经代码级复评核实（四项产品决策已由用户确认，待实施）；v1.1 依据 §0.2 复评结论就地修正正文并强化测试计划 |
| 交付范围 | 后端 `MudAdmin.Api.Contracts` / `MudAdmin.Documents` / `MudAdmin.Modules.AiKnowledge.*`（Core、Api、Jobs）；管理端 `frontend/admin`；本功能仅面向管理端知识库治理，本期不改 `home` 与移动端 |
| 关联基线 | `docs/需求说明-06-AI知识库.md`（FR-2.10 分段坐标、FR-2.14 引用定位、FR-2.19 分段定位算法、FR-2.24 跨库运维、FR-8.2 索引可观测、FR-9.1 PDF 四级抽取阶梯、FR-9.2 版面阅读顺序、FR-9.6 表格结构识别、FR-9.8 解析缓存与归一、FR-9.9 解析档位与 OCR 诊断、FR-9.10 标题识别护栏、FR-13.1 digest 复用） |
| 重构前提 | **当前项目未发布，不需要兼容老数据、不做双写与迁移兜底，可一步到位重构表结构、契约、索引 digest 口径与发布存储接口；表结构由 CodeFirst 按显式实体映射同步，禁止新增任何 `db/` 下的 SQL 脚本** |

## 0. 评审结论摘要

扫描件 PDF 经本地 OCR 后，竖排编号、边框字符或紧凑区域会被识别引擎拆成逐字独立行（实证现象：`A 6 7 9 5 9 5 4 1 1 N C` 竖排逐字占行）。这些错字、碎行与错误阅读顺序直接进入分块与向量化，污染关键词通道与向量召回，且现有诊断（平均置信度、低置信行数）只告诉用户「识别得不好」，不给用户「修好它」的出口。

经对照源码逐环节核实并四视角评审，结论是：**OCR 人工校对必要、技术可行，且可以在不改动主文档索引状态机的前提下，做成“先机器索引可用、人工校对后非阻断增量更新”的完整闭环**。关键结论（编号 C1~C12）：

| 编号 | 结论 | 核心理由与代码实证 |
| --- | --- | --- |
| C1 | 四项产品决策全部原样落实，作为不可妥协的验收基线 | D1 权限复用 `EditBit` + `ai:knowledge:document:reprocess`；D2 默认非阻断“先机器索引可用、人工校对后增量更新”；D3 源文件未变时常规重跑/换档默认保留人工校正；D4 MVP 为「左原页图（点击行框高亮）+ 右按行编辑（改/并/剔除/补录）」 |
| C2 | 校对增量发布**绝不能调用现有 `ReprocessAsync` / `Claim`**，必须新建非阻断发布通道 | `AiKnowledgeDocument.Reprocess` 会把 `Status` 改为 `Pending`、清空 `ChunkCount` 并把 `VectorSyncStatus` 置 `Pending`；`Claim` 把 `Status` 改为 `Processing`。而检索读取方 `AiKnowledgeDocumentReader`（及 `AiCitationBinder`）强制过滤 `document.Status == Ready`，内置/关键词/外部向量检索强制匹配 `chunk.VectorTargetId == document.PublishedTargetId`。走现有重跑链路会让文档在重识别与重分块期间从召回和引用中消失，直接违背 D2。新通道全程保持 `Status = Ready`、保留旧 `PublishedTargetId` 继续服务召回，待新分段与新向量目标就绪后原子切换 `PublishedTargetId` |
| C3 | 行级校对数据**必须在抽取层导出，不能从 `DocumentSection` 反推** | `DocumentSection` 只保存区域级 `Text` 与首行 `Top/Left`，同一版面区域内的多条 OCR 行会被 `SectionOrderEmitter` 合并成一个 `Section`；`OcrTextLine`（含每行归一化框与 `Score`）只在 `MudAdmin.Documents` 内部流转。方案在 `DocumentTextResult` 尾部新增页级行明细结构，导出每行显示 pt 坐标框与置信度，并显式携带所属基线 Section 序号（`groupIndex`） |
| C4 | 行框统一存**显示页 pt 坐标（左上原点）**，前端画框零旋转矩阵换算 | `OcrTextLine` 是归一化坐标（0..1），`TextSpan.FromOcrLine` 乘页面宽高得到归一化页 pt；页面若经 `PageNormalizer` 旋转/纠偏，须复用 `PdfRegionAssembler.ToOutput`（内部走 `normalized.ToSource`）逆映射回源 PDF 显示坐标系。原页图直接复用 `IDocumentPageRenderer` 渲染（其 `PageWidth/PageHeight` 已按 `/Rotate` 处理），前端框坐标 = `line.left / pageWidth`、`line.top / pageHeight` 百分比定位 |
| C5 | 快照组织成「基线 Section 组 + 组内行列表」，重建时严格满足 `fullText == string.Join("\n", sections.Select(s => s.Text))` | `SectionRegions.Build` 用构造式游标累加（每段后 `+1` 换行）并强校验总长度，`ChunkCoordinateContract` 校验 `chunk.Text == PrefixText + fullText[Start..End]` 且 `StartPosition` 单调不减。校对后只改各组行文本与行序，按组产出一个或多个新 `DocumentSection`，最后统一用 `string.Join("\n", ...)` 生成 `fullText`，坐标契约 100% 构造性成立，不靠 `IndexOf` 猜位置 |
| C6 | 校对载荷存「校正后的行结果快照 + `originLineIds` 归属」，不存操作重放日志 | 前端「改/并/剔/补」直接演算为当前页有序行数组（每行记录来源基线行 ID 集合 `originLineIds`，补录行为空数组）。按页保存草稿、同表保存 `draftLinesJson` 与 `publishedLinesJson` 双载荷。重放与 diff 都是纯函数，逻辑可测、无历史操作重放漂移 |
| C7 | 源文件未变重跑/换档默认保留人工校对：采用**页内 LCS 行对齐 + 人工行所有权合并**，而非整页覆盖或整篇丢弃 | 若换档（如 `Basic` → `Enhanced`）后直接用旧校对全文覆盖新机器文本，会把机器新识别改进也抹掉；若直接丢弃旧校对又违背 D3。合并器以旧快照为 `base`、新机器抽取为 `theirs`、已发布校对行为 `ours`，按页做行级 LCS 对齐得到旧基线行到新基线行的映射：未人工改动的行采用新机器结果；人工改过/合并/剔除的行组按所有权替换匹配到的新机器行；人工补录行按锚点插入。源文件 SHA256 变化时不做自动合并，直接清空旧校对并提示 |
| C8 | 跳 OCR 重分块复用主流水线后半段全部组件，不另写分块/增强/向量化算法 | 校对发布 Runner 从基线快照取出非文本属性（`Html`、`Kind`、`Media` 相关引用等）+ 人工行文本重建 `DocumentTextResult` 与 `MediaRefs`，之后依次复用 `IndexChunkBuilder`（句向量拆分、`ChunkForIndex`、`EnsureBuiltInCapacity`、`BuildIndexChunks`）、`IndexEnrichmentPipeline`（按库既有开关跑分段增强，跳过文档级 `MetaFields` 重抽）、`IndexEmbeddingService`（文件名加权与配额上下文）、静态类 `AiKnowledgeMediaRefBinder` |
| C9 | 内置与外部向量统一「先备后切」：外部向量在 Outbox 表加 `publish_mode = "proofread"` 支持非阻断代次切换 | `PublishVectorOutboxAsync` 现状硬校验 `document.IndexGeneration == outbox.IndexGeneration` 且 `document.Attempts == outbox.Attempts`，成功后切 `PublishedTargetId` 并删除旧 `VectorTargetId` 分段、为旧外部目标写延迟删除墓碑。对 `proofread` 模式跳过上述文档代次/尝试次数强等校验，改为校验 `Status == Ready` + 校对发布任务租约/`LastRunId` CAS 有效，切换时同步把 `document.IndexGeneration` 更新为 `outbox.IndexGeneration`。切换前召回持续走旧 `PublishedTargetId`，零空窗 |
| C10 | 普通重跑 digest 处理：机器 digest 与生效校对载荷哈希分离再合成；有生效校对时跳过预抽取短路 | `IndexDigest` 的 `DigestSchemaVersion` 由 4 升到 5，`DigestInputs` 显式追加 `EffectiveProofreadHash`（未应用人工校对时为常量 `"none"`，应用时为实际投入分块的校对后文本载荷 SHA256）。`IndexDocumentPreparer` 在「存在已生效人工校对且本次请求保留校对」时不走抽取前的 `MatchesPreviousGeneration` 预短路（因为合并结果依赖新机器基线），而是完成抽取与合并后算最终 digest 再判分段复用；校对专用增量发布通道不走 `ReusableChunks` 分支 |
| C11 | `AiKnowledgeChunk.SourceKind` 保持原语义（`auto`/`manual`/`dsl` 切块来源），不拿它表示「人工改过文本」 | `SourceKindManual = "manual"` 对应 `manual` 切块预设，且 `IndexChunkBuilder.BuildIndexChunks` 当前并不传该值（走默认 `"auto"`）。本期不为分段表加列；文档当前索引是否含人工校对统一由 `ai_knowledge_document.proofread_applied_hash`（非空且匹配当前已发布载荷）表达 |
| C12 | 全部新端点复用同一权限码与 `EditBit`，零新增权限码；接口与后台任务严格遵守现有 ArchTests / 注释 / 配置门禁 | 新建 `AiKnowledgeProofreadController`（`[Route("ai/knowledge")]`，自动落入 OpenAPI `resource` 分组与全量 `v1`），所有动作标 `[RequirePermission("ai:knowledge:document:reprocess")]`、命令/查询处理器调 `accessGuard.EnsureAsync(knowledgeId, EditBit)`。权限码集合零新增（`permission-codes.ts` 无新增码），`permissions.baseline.json` 仅新增动作映射键，OpenAPI 基线纯新增 |

## 0.1 四视角评审结论

### 0.1.1 产品经理视角

- **问题真实性**：扫描件/证件表格/竖排公文 OCR 的局部错字与逐字碎行是高频问题。机器 OCR 无法 100% 准确，尤其是截图中的竖排编号区（单字窄框被识别成多行低置信文本）与低对比印章周边文字。当前产品只能「换更高档位重跑碰运气」或「放弃该文档」，没有确定性的人工修正手段。
- **方案必要性**：知识库的价值取决于入库文本质量。OCR 错字一旦进入分段，`Keywords` 抽取、LLM 自动问题/摘要增强、向量语义都会被带偏，且用户在「召回测试」里看到乱七八糟的引用片段却无法治理。提供可视化对照校对，是把 OCR 从「黑盒听天由命」升级为「机器先跑、人工兜底」的核心治理能力。
- **用户心智与操作效率**：
  - 左侧看到原页真实图像，右侧看到按阅读顺序排列的行；点击原页上的框直接定位右侧那一行，点击右侧行原页对应框发光高亮，改哪行看哪行，无需在 PDF 阅读器与记事本之间来回对照。
  - 默认只让需要校对的人看到入口（有 `EditBit` + `reprocess` 权限、本地档 PDF、发生过 OCR 或有不可读页），普通纯文字层 PDF 不增加干扰。
  - 支持「仅看低置信页 / 仅看低置信行」过滤，让校对人员优先处理高问题区域；页码旁标记已修改圆点与「标记本页已校对」勾选，支持几十页文档分批校对。
  - 「保存草稿」与「发布生效」分离：草稿不影响线上检索；点击发布后后台异步更新，期间文档照常可被问答引用，用户不需要守在页面等进度条。
- **边界与异常体验**：
  - 校对发布失败（如 Embedding 服务暂不可用）：文档原有机器索引继续可用，文档行显示「校对同步失败」红标与重试按钮，**绝不把已就绪文档变成「索引失败」**。
  - 别人也在改同一篇校对：草稿 `Version` 冲突时明确提示「他人已修改草稿，请查看最新版本后再保存」，支持一键加载最新草稿（本地未保存输入保留在弹窗中供手动复制，不静默覆盖他人修改）。
  - 源文件被替换/更新：页码与原文已不可比，明确提示「源文件已变更，历史人工校对不适用，已重置为最新机器识别结果」，不拿旧文件坐标框误导用户。
  - 重跑后有人工改动因机器重新识别而找不到对应行：在编辑器内以「待确认位置」黄标提示行数，不静默吞掉人工劳动成果。

### 0.1.2 系统架构师视角

- **分层与 CQRS 归属**：
  - 新增实体（`AiKnowledgeOcrSnapshot`、`AiKnowledgeOcrCorrection`、`AiKnowledgeOcrPublishTask`）放 `MudAdmin.Modules.AiKnowledge.Core/Domain`，继承 `AuditableEntity`（与 `AiKnowledgeChunk` 一致，带 `Version` 乐观锁，无 `DelFlag` 软删列；文档删除时同事务物理清理，避免软删行占用 `document_id` 唯一索引）。
  - 持久化映射在 `Core/Persistence/AiKnowledgeEntityMappings.cs` 显式声明，长 JSON 列沿用 `.StringLength(-1)` 惯例，新列 `Position` 接续当前最大值（`AiKnowledgeDocument` 当前最大 `Position(45)`，新列用 46~49）。文档删除路径（`AiKnowledgeDocumentStore.DeleteDocumentAsync` 及文档清理链路）同事务物理删除三张子表行，防止孤儿数据。
  - 写操作命令全部 `ITransactionalCommand`（具体标记接口以模块现有命令基接口为准，如模块现有命令继承自 `ICommand`/`ITransactionalCommand` 体系，照抄 `ReprocessAiKnowledgeDocumentCommand` 的事务标记方式），处理器在真实事务边界内完成「校对稿 CAS 更新 + 发布任务入队/旧任务取代 + 文档冗余状态更新」，禁止仓储构造注入 `IUnitOfWork`。
  - 校对草稿与快照读取属于「编辑工作台强实时当前态」，Query record 实现 `IQuery<T>`（与 `GetAiKnowledgeDocumentsQuery` 一致），Handler 只放 `ReadModels` 目录（`IQueryHandler` 只允许出现在 `ReadModels` 命名空间），不在 Controller 或 `Application` 根目录直接写 FreeSql `ISelect`。
  - 跨层只经接口与 DTO：Core 模块代码只引用 `SharedKernel`、`Api.Contracts`、`Infrastructure.Abstractions` 与同模块 `Core`，不引用适配器与 `Hosting`。
- **发布一致性（核心架构难点）**：
  - 内置向量：事务内插入新 `target` 快照与新 `VectorTargetId` 的 `AiKnowledgeChunk` 行 → CAS 更新 `AiKnowledgeDocument`（`Version` + `Status == Ready` + `PublishedTargetId == 原TargetId` 乐观校验）写 `PublishedTargetId = newTargetId`、`IndexGeneration = targetGeneration`、`ChunkCount`（可见块数）、`IndexDigest`、`proofread_applied_hash` 与校对状态 → 删除 `VectorTargetId != newTargetId` 的旧分段。提交瞬间检索 SQL 只看到完整的旧代或完整的新代。
  - 外部向量：事务内插入新 target、新分段行与 `AiKnowledgeVectorOutbox`（`publish_mode = 'proofread'`），并把 `document.proofread_sync_status` 更新为同步中（`Status` 仍为 `Ready`，`PublishedTargetId` 仍指旧目标）；既有 `aiKnowledgeVectorSync` 任务完成 upsert 后调 `PublishVectorOutboxAsync` 走校对分支原子切 `PublishedTargetId` 并写旧外部向量删除墓碑。
  - 并发互斥矩阵（见 §4.5）确保「校对发布途中用户点了普通重跑 / 再次发布了更新的校对稿」不会旧盖新：普通重跑会把文档置 `Pending`（令 `Status == Ready` 条件失效），新校对发布会把旧 `pending` 任务置 `superseded`、令进行中的旧任务在最终 CAS 时因任务 `LastRunId`/状态不匹配而失败退出。
- **派发模型**：完全对齐模块现有四件套（`AiKnowledgeIndexRequestedEvent` → `AiKnowledgeIndexRequestHandler` 写 `AiKnowledgeIndexRequestChannel` → `AiKnowledgeIndexDispatcher` 消费 → `AiKnowledgeIndexJob` 每 60s 兜底扫描滞留 Pending 文档）。校对增量发布新建同构四件套：领域/集成事件 `AiKnowledgeOcrProofreadRequestedEvent(long TaskId)` + 进程内 Channel + 消费 HostedService + Quartz 兜底 `AiKnowledgeOcrProofreadJob`（`IntervalSeconds: 60`）。所有入队操作幂等（同一 TaskId 重复入队无害，真正执行靠 DB 租约 CAS 抢占）。

### 0.1.3 高级程序员视角（复用与重复控制）

- **复用而不复制**：校对增量流水线是独立的 `AiKnowledgeOcrProofreadRunner`（放 `Application/Indexing` 下新建子目录或独立 `Application/OcrProofread` 目录），不复制粘贴 `AiKnowledgeIndexingPipeline` 的 275 行主方法，而是直接注入并调用既有的公共协作者：`IndexChunkBuilder`、`IndexEnrichmentPipeline`、`IndexEmbeddingService`、`IndexProgressReporter`（进度写任务表而非文档主进度条，见 §8.2 说明）、`IOptions<AiRagOptions>`。静态方法 `AiChunkVectorText.Resolve`、`AiKnowledgeMediaRefBinder.Apply` 直接调用。
- **需要重构而非打补丁的点**：
  1. `IndexDigest.ComputeIndexDigest` 增加显式参数或输入 record 字段 `EffectiveProofreadHash`，`DigestSchemaVersion` 升 5；禁止把校正文塞进 `OcrProfileDigest` 等抽取内部指纹里混淆语义。
  2. `DocumentTextResult` 尾部新增可选 `init` 属性 `LineSnapshot`（不改动现有主构造函数与 `Ok/Fail` 工厂签名），避免破坏 `MudAdmin.Documents` 既有调用方与缓存序列化。注意 FR-9.8 解析缓存（键 = 内容 SHA256 + 扩展名 + 全部解析上限）缓存对象包含 `DocumentTextResult`，`LineSnapshot` 随结果自然入缓存；`OcrProfileDigest`/流水线版本不变时 30 分钟内缓存命中也能拿到完整行快照。
  3. `AiKnowledgeIndexPublicationStore` 新增非阻断发布方法时，与现有 `ReplaceChunksAsync` 共享 `InsertTargetAsync` / `InsertChunksAsync` 私有 helper（该文件当前 217 行，预算 450 有效代码行，加入两个方法后须用 `GodClassArchitectureTests` 的 `EffectiveCodeLines` 口径实测仍 ≤450，超出则把非阻断发布实现拆为同命名空间下的独立 Store 类）。
- **前端复用**：
  - 校对抽屉左侧原页图若直接用后端单页 PNG 接口渲染，逻辑最简且行框叠加像素级对齐（同一渲染器输出）。普通翻页看原文仍用已落地的 `DocumentPreview`（`@mud/ui/business/document-preview`）；校对编辑器内部不套 `DocumentPreview`（它面向整文档连续滚动预览，不便精确叠加行框与交互拖框），仅复用 `aiKnowledgeDownload` 同款请求封装与 Blob 生命周期管理经验（组件卸载/切页 `URL.revokeObjectURL`）。
  - 纯行编辑演算（改/并/剔/补/移动/撤销栈）收敛为 `proofread-editor-model.ts` 纯函数 reducer，Vue 组件只做渲染与事件转发；不引入新第三方拖拽库，HTML5 原生按钮上下移动 + 原生指针事件画框即可满足 MVP，零新增 `package.json` 依赖（符合 catalog 治理）。

### 0.1.4 QA 视角（可验证性）

- **算法层纯函数单测**：LCS 行对齐合并（机器未变/机器改字/机器插删行/跨页隔离/补录/表格转文本）、`fullText` 拼接与 `ChunkCoordinateContract` 坐标校验、行框坐标归一化与旋转逆映射、媒体引用区间重映射，均写成无 IO 纯函数，单测毫秒级跑完。
- **存储与并发测试**：离线 SQLite / 仓储测试覆盖「草稿按页保存 CAS 冲突」「旧任务被新任务 `superseded` 后迟到完成被拒」「普通重跑进行中拒绝旧校对任务发布」「外部向量 Outbox `proofread` 模式在 `Status=Ready` 下切换 `PublishedTargetId` 并更新 `IndexGeneration`」。
- **非阻断实证**：测试断言在校对任务处于 `pending`/`processing` 以及外部向量 `Syncing` 阶段，`ai_knowledge_document.status` 始终为 `ready`，`published_target_id` 始终指旧目标，`AiKnowledgeDocumentReader` 的可见性过滤条件不被破坏。
- **契约与基线**：`ContractTests` 覆盖新 Controller 落入 OpenAPI 分组、动作权限码存在、动作级 `[OperLog]` 声明齐全；前端权限码仍全部命中基线。

## 0.2 复评核实结论（代码对账，v1.1 新增）

本节记录对 v1.0 全文逐条对照仓库源码（`backend/` 与 `frontend/admin`）后的复评结果，并给出正文就地修正清单。**总体结论：v1.0 的方案主体成立、方向正确，四项产品决策与架构选型无需推翻；但存在 2 处必须补强的关键架构缺口、若干表述与真实代码不符的细节，以及测试计划缺项，已全部在本节列出的修正中处理。**

### 0.2.1 已证实属实的关键断言（抽样核对，均已在源码中定位到行）

| 编号 | PRD 断言 | 代码实证 |
| --- | --- | --- |
| E1 | `Reprocess`/`Claim` 语义、检索读取方强制 `Status == Ready`、分段/召回按 `PublishedTargetId` | `AiKnowledgeDocument.Reprocess`（置 `Pending`+`IndexGeneration++`+清诊断）、`Claim`（Pending/Failed→Processing）；`AiKnowledgeDocumentReader.ListVisibleDocumentsAsync`/`ReadChunkAsync` 过滤 `Status == Ready` |
| E2 | `TextSpan.FromOcrLine` 位置与归一化坐标 | `MudAdmin.Documents/Extraction/Layout/TextSpan.cs:27`，`internal sealed record TextSpan(...)` |
| E3 | 端口方法数、实现构造依赖、类型行预算门禁 | `IAiKnowledgeIndexPublicationStore` 当前仅 2 个方法；`GodClassArchitectureTests` 端口方法 ≤12、实现构造依赖 ≤6、未登记类型默认 450 有效行；`KnowledgeTargetDirs = Indexing + Retrieval`，另扫 `Persistence`/`Chunking` |
| E4 | `IndexDigest.DigestSchemaVersion = 4` 与签名 | `Core/Application/Indexing/IndexDigest.cs` 实测为 4，`ComputeIndexDigest(ReadOnlySpan<byte> content, AiKnowledgeBase, string ocrMode, AiRagOptions, DocumentParseInputs)`，config 匿名对象显式枚举字段 |
| E5 | `ChunkForIndex` 第二个参数为 `AiKnowledgeIndexLease`，仅用 `FileName`/`DocumentId` | `IndexChunkBuilder.ChunkForIndex(knowledge, lease, extracted, sizing, sentenceVectors, chunkNotes)`，内部构造 `ChunkRequest` 只用这两字段 |
| E6 | `SectionRegions.Build`/`ChunkCoordinateContract.Verify` 构造式契约 | 两文件均实测存在且行为与描述一致 |
| E7 | `PublishVectorOutboxAsync` 硬校验 `IndexGeneration`/`Attempts`，成功后切目标+写删除墓碑+删旧分段 | `AiKnowledgeVectorOutboxStore.cs` 对应分支逐行属实 |
| E8 | `MediaRefBinder.Apply` 不读 `Section.Media`，入参为 `(IReadOnlyList<DocumentMediaRef>?, IReadOnlyList<TextChunk>)` | 签名属实 |
| E9 | 实体映射 Position：`AiKnowledgeDocument` 最大 45、`AiKnowledgeVectorOutbox` 最大 17 | `AiKnowledgeEntityMappings.cs` 实测 |
| E10 | 调度四件套模式与 `config.manifest.json` 聚合键登记 | `AiKnowledgeJobsModule` 仅两个注册扩展；`appsettings.Shared.json` 实际路径为 `SchedulingSlices:Ai:Jobs`（非 `Scheduling:Ai:Jobs`）；manifest 按 `Job:Jobs` / `Ai:Jobs` 聚合键登记，数组项不展开叶子 |
| E11 | 抽取缓存键口径 | `CachedDocumentTextExtractor.BuildKey = SHA256(content) + "|" + extension + PipelineVersion + limits…`；`LineSnapshot` 作为 `DocumentTextResult` 固有部分自然入缓存，无需改键（容量估算只按 `Text.Length * 2`，行快照会额外占用内存，低风险可接受） |

### 0.2.2 必须修正的关键缺口（2 处，直接影响方案可实施性）

- **K1｜分段查询当前根本没有按代次过滤，而非阻断发布期间会同时暴露新旧两代分段。**
  `GetAiKnowledgeDocumentChunksQueryHandler`（`Core/ReadModels/AiKnowledgeQueryHandlers.cs`）当前 WHERE 只有 `KnowledgeId + DocumentId + IsVisible`，无 `PublishedTargetId`/`IndexGeneration` 条件。普通索引因切换时同步删除旧分段而恰好只有一代；但校对增量发布期间（新分段已插入、`PublishedTargetId` 尚未切换）抽屉会同时列出新旧两代分段，直接违背「分段与召回严格同源」。**处置：T1 必须把该查询改为按 `document.PublishedTargetId` 过滤（`VectorTargetId == PublishedTargetId`），并补回归测试**。§12.1 已就地改写。
- **K2｜现有 Outbox claim/失败回写路径按文档代次匹配，proofread Outbox 永远不会被 claim。**
  `AiKnowledgeVectorOutboxStore.ClaimVectorOutboxAsync` 取候选后按 `document.IndexGeneration == candidate.IndexGeneration && document.Attempts == candidate.Attempts` 反查文档，查不到就 `continue`；而 proofread Outbox 的 `IndexGeneration = targetGeneration = document.IndexGeneration + 1`，**永远匹配不上，Task 1（§4.3.3 步骤 2）所称「既有 `aiKnowledgeVectorSync` 任务扫描 Outbox 拾取 proofread 行」在当前实现下不可达**。`FailVectorOutboxAsync` 同样按 `IndexGeneration == outbox.IndexGeneration` 更新文档。**处置：为 `ClaimVectorOutboxAsync` 增加 `publish_mode == "proofread"` 分流——按 `documentId + Status == Ready` 匹配文档，并用 `outbox.ProofreadTaskId` 的最新活跃任务做有效性校验；`FailVectorOutboxAsync` 的 proofread 分支写 `proofread_sync_error` 而不动主文档代次**。详见 §4.3.3 修订与 §11.4.1 增补用例。

### 0.2.3 表述性修正（不影响架构，已与正文对齐）

- **F1｜单库 `AiKnowledgeDocumentVo` 没有 `CanReprocess`**：该能力位只存在于跨库运维台 DTO（`AiKnowledgeOpsDtos`）。单库列表的重跑按钮能力来自前端权限码判断。`CanProofread` 应定义为「库级 `CanEditDocuments`（即 `EditBit` 能力）+ PDF + Local + 有快照 + （OCR 页 / 未读出页 / 有校对稿）」，权限码判断留在前端（与重跑按钮写法一致）。§3.1.1 条件 1 已改。
- **F2｜`[RepeatSubmit]` 特性存在但 `AiKnowledgeController` 现有写接口均未使用**：本期不引入该注解，保持与现有控制器风格一致，防重由「确认框 + loading + 后端乐观锁 CAS」承担（CAS 已能挡住并发重复提交）。§7.1 与 §3.6 已改。
- **F3｜调度配置路径定稿为 `SchedulingSlices:Ai:Jobs`**（`appsettings.Shared.json`），且 `config.manifest.json` 以聚合键登记数组、叶子不展开——新增数组项**无需**修改 manifest（若 `SchedulingConfigArchitectureTests` 另有断言再以测试反馈为准）。§8.1 已改。
- **F4｜组件预算门禁不扫 `views/ai-knowledge/components/`**：`component-budgets.json` 的 `watchedRoots` 只含 `workspace|documents|library`，不含 `components`。新组件不受预算门禁约束，靠 §9.1 的自律拆分控制规模即可。§9.1 注记已改。
- **F5｜跨页合并发生在 `MudAdmin.Documents` 程序集内**（`PdfOutcomeMerger` 对归并后的 sections 调 `CrossPageSectionMerger.Merge`），行组归属不能放到 Core 侧事后反推（Core 只见 `LineSnapshot`、见不到页级 outcome）。**修正 §6.1.2：行组必须作为平行结构随 Section 一起被 `CrossPageSectionMerger` 同步合并（扩展其签名为接收行组列表），最终 `SectionGroups` 与合并后 `Sections` 严格一一对应。** 这是相对 v1.0 的实施路径修正，反而更内聚（不需要一对多映射）。
- **F6｜`AiKnowledgeDocumentReader.ReadChunkAsync` 按 `chunkId` 读取不限定 `PublishedTargetId`**：治理端抽屉回退已覆盖（§12.2），Agentic 引用工具侧需明确「旧 chunkId 失效即视为找不到出处」，与 K1 的修复叠加后，发布瞬间不会读到半成品分段。§12.2 已补充说明。
- **F7｜跨库运维台 VO 补 `LowConfidencePages`** 属实（`AiKnowledgeOpsDtos` 目前只有 `LowConfidenceLines`），§3.1.2 保留该项。

### 0.2.4 四视角复评总结

- **产品经理**：问题真实（竖排逐字碎行、无人工出口），D1~D4 决策必要且体验闭环完整；K1/K2 属于工程可达性问题，不影响产品形态，但必须在 T1/T5 修掉，否则「草稿不污染线上」「非阻断零空窗」两条验收承诺无法兑现。
- **系统架构师**：分层/事务/CQRS/非阻断切换设计合理，与现有 `PublicationStore`/Outbox/派发四件套同构；唯一架构性返工是把 Outbox claim 从「文档代次强等」改为「按模式分流的弱校验 + 任务有效性 CAS」，改动收敛在单个 Store 内，不触碰 `index` 分支语义（`index` 分支逐字保留）。
- **高级程序员**：方案复用度高、无明显重复造轮子；需要小心的冗余点是行组收集与跨页合并的耦合（F5）与 `ChunkForIndex` 参数解耦（保留原计划）。`AiKnowledgeIndexPublicationStore` 新增 2 方法后共 4 个，距 ≤12 上限充足；新增 Store 类构造依赖 ≤6 可满足。
- **QA**：测试计划覆盖算法纯函数、并发 CAS、非阻断不变量、契约基线，质量可信；需增补 4 项：分段查询按 `PublishedTargetId` 过滤回归、`ClaimVectorOutboxAsync` proofread 分流、跨页合并行组一致性、抽取缓存命中仍返回完整行快照。已全部写入 §11.4。

---

## 1. 背景与现状实证

### 1.1 问题现象

用户实测一份需要 OCR 的 PDF，完成索引后在知识库中查看到的文本出现竖排逐字拆行噪声段：

```text
A
6
7
9
5
9
5
4
1
1
N
C
```

这类文本进入索引后产生连锁伤害：

1. 逐字短行互相拼接或独立成块，形成大量无意义碎片分段，稀释 Embedding 向量语义。
2. 自动关键词、自动问题（`autoQuestions`）、自动摘要（`autoSummary`）基于噪声文本生成，进一步污染 `Keywords` 与 `Summary`（向量文本拼装 `AiChunkVectorText.Resolve` = `summary + "\n" + content` 或正文拼接关键词，噪声会被二次放大）。
3. 召回命中后，引用片段展示给用户的是乱序单字串，且「查看原文」只能看 PDF 原图，无法修正入库文本。

### 1.2 代码级根因与四个断点

| 环节 | 现有实现（已核实路径） | 现状缺口（断点） |
| --- | --- | --- |
| OCR 行产出 | `backend/framework/MudAdmin.Documents/Extraction/PaddleOcrEngine.cs` 把识别结果转换为 `OcrTextLine(Text, Left, Top, Right, Bottom, Score)`（`Left/Top/Right/Bottom` 为 0..1 归一化坐标） | 竖排编号区检测框窄长逐字切分，引擎本身有物理局限，需要后处理/人工修正 |
| 行框 → 页内片段 | `TextSpan.FromOcrLine(line, pageWidth, pageHeight)` 把行框换算为显示 pt（`backend/framework/MudAdmin.Documents/Extraction/Layout/TextSpan.cs:27`） | `TextSpan` 是 `internal`，且 OCR 行一经 `PdfRegionAssembler` / `SectionOrderEmitter` 组装，多条行合并进一个 `DocumentSection` |
| 结构化片段 | `DocumentSection`（`backend/framework/MudAdmin.Api.Contracts/Documents/DocumentTextContracts.cs:48`）只保留区域 `Text`、`Top`、`Left`、`Kind`、`Confidence`（组平均置信度）；`DocumentExtractionDiagnostics` 只输出 `LowConfidenceLines` 数值与 `LowConfidencePages` 页码 | **断点 1：单行框、单行置信度与行级文本边界在组装成 `DocumentSection` 后不可恢复**，前端无法按行画框联动 |
| 解析后处理 | `IndexDocumentPreparer`（`Core/Application/Indexing/Stages/IndexDocumentPreparer.cs`）执行抽取 → `AiVisionTranscriptionStage.ApplyAsync`（Vision 档仅对 `unreadablePages` 不可读页做视觉转录）→ `attachmentProcessor.ProcessAsync` | **断点 2：有非空错文本的 OCR 低置信页不在 `unreadablePages` 中，换 Vision 档也不会重识别这些页；抽取后没有人工校正插槽** |
| 抽取全文生命周期 | `DocumentTextResult.Text` 与 `Sections` 仅存在于索引期内存（及 FR-9.8 的 30 分钟解析缓存），数据库 `AiKnowledgeDocument` 只存诊断计数与 `IndexDigest`，不存抽取全文/行快照 | **断点 3：无法在不重新 OCR 的前提下对既有文本做编辑、重分块和重放** |
| 重跑与发布 | `ReprocessAsync` → `Reprocess()` 置 `Status=Pending`、清 `ChunkCount`；`Claim` 置 `Processing`；`AiKnowledgeDocumentReader` 要求 `Status == Ready` | **断点 4：现有重跑通道天然是阻断式的，且 digest 短路（`ListReusableChunksAsync`）在内容哈希与配置不变时会直接复用旧分段**，不解决这两点则「人工校正后重跑」要么复用旧错块，要么导致线上召回中断 |

### 1.3 可直接复用的现有资产

| 资产 | 位置 | 本方案复用方式 |
| --- | --- | --- |
| OCR 行框与置信度契约 | `OcrTextLine`、`OcrRecognitionResult.Lines`（`DocumentOcrContracts.cs`） | 抽取侧导出单行坐标与 `Score` 的原始来源 |
| 显示 pt 逆映射 | `PdfRegionAssembler.ToOutput`（内部调用 `normalized.ToSource`）与 `DocumentPageImage`（`PageWidth/PageHeight` 已含 `/Rotate` 交换） | 把 OCR 行框统一输出为显示页 pt 坐标 |
| 页渲染端口 | `IDocumentPageRenderer.RenderPagesAsync(content, pages, dpi, ct)`（流式逐页产出 PNG 与几何，`MudAdmin.Documents/Extraction/PdfPageRenderer.cs` 实现） | 校对左侧原页图按需单页渲染（`dpi` 取 150，坐标用 pt 与 dpi 无关），返回 PNG 流 |
| 分块与坐标契约 | `IndexChunkBuilder`、`KnowledgeChunker`、`SectionRegions`、`ChunkCoordinateContract` | 直接以重建后的 `Sections` + `fullText` 调 `ChunkForIndex`，自动继承标题面包屑、父子块、预设策略与严格坐标自检 |
| 增强与向量化 | `IndexEnrichmentPipeline.EnhanceChunksAsync`、`IndexEmbeddingService.EmbedTextsAsync` / `ApplyFileNameWeightAsync` | 按库现有开关重算分段关键词/问题/摘要与向量，模型配额上下文 `AiUsageContext(document.OwnerId, AiUsageScenes.Index)` 不变 |
| 发布与外部向量 Outbox | `AiKnowledgeIndexPublicationStore`、`AiKnowledgeVectorOutboxWriter`、`AiKnowledgeVectorOutboxStore`、`aiKnowledgeVectorSync` / `aiKnowledgeVectorDelete` 任务 | 扩展支持非阻断模式，旧外部向量删除墓碑与重试/死信机制零成本继承 |
| 异步派发范式 | `AiKnowledgeIndexRequestedEvent` / `AiKnowledgeIndexRequestHandler` / `AiKnowledgeIndexRequestChannel` / `AiKnowledgeIndexDispatcher` / `AiKnowledgeIndexJob`（`backend/modules/AIKnowledge/Jobs/`） | 同构搭建校对发布任务派发与兜底扫描 |
| 访问守卫与能力位 | `IAiKnowledgeAccessGuard.EnsureAsync(knowledgeId, AiKnowledgeResourceAccess.EditBit, ct)`、`CanEditDocuments`（`CanReprocess` 同源能力位） | 接口与行能力位 `CanProofread` 直接复用 |
| 管理端列表与抽屉 | `frontend/admin/src/views/ai-knowledge/`、`frontend/admin/src/api/ai/knowledge/index.ts`（`aiKnowledgeDownload`、`aiKnowledgeReprocess` 等） | 在文档列表行操作与低置信标签处挂「校对」入口，新增独立校对抽屉组件 |

---

## 2. 决策基线、目标与非目标

### 2.1 四项已确认决策的工程化落点

| 决策编号 | 用户确认内容 | 工程化落点 |
| --- | --- | --- |
| D1 | 权限复用现有 `EditBit` + `ai:knowledge:document:reprocess` 权限 | 不新增任何权限码；后端 `AiKnowledgeProofreadController` 全部动作挂 `[RequirePermission("ai:knowledge:document:reprocess")]`，处理器内部一律先 `accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.EditBit, ct)`；文档行 `CanProofread` 能力位与 `CanReprocess` 同源（`CanEditDocuments`）并叠加文档类型/快照条件 |
| D2 | 默认非阻断：“先机器索引可用、人工校对后增量更新” | 首次索引完成即立即可检索；人工校对保存草稿零索引副作用；发布走独立 `AiKnowledgeOcrPublishTask` 队列与 `AiKnowledgeOcrProofreadRunner`，不修改文档主 `Status`（保持 `Ready`），不切空 `PublishedTargetId`，新代次分段与向量全部就绪后原子切换 `PublishedTargetId` |
| D3 | 常规重新索引/换档默认保留人工校正（源文件未变时） | `AiKnowledgeReprocessBo` 与批量重跑增加可选 `KeepProofread`（`bool?`，默认 `null` 视为 `true`）；源文件字节 SHA256 未变时重跑抽取后用 `ProofreadMergeService`（页内 LCS 对齐 + 人工行所有权）合并新旧基线；源文件 SHA256 已变时自动清空旧校对并在 `EnhanceNote` 追加中文注记。校对弹窗与重跑弹窗提供「不保留人工校对」显式选项 |
| D4 | MVP 交互粒度：「左侧原页图（点击行框高亮）+ 右侧按行编辑（改/并/剔除/补录）」 | 独立全屏宽抽屉（宽度 `min(1440px, 92vw)`），左栏单页原页 PNG + 行框叠加层，右栏同页行编辑列表；支持改文本、相邻行合并、剔除（可恢复）、当前页任意位置补录（默认框或左栏拖框）与同页内上下移动；按页自动保存草稿 |

### 2.2 目标与衡量指标

1. **可修正性**：OCR 错字、逐字碎行、漏字（人工补录）导致的召回错误，经人工校对发布后可通过「召回测试」检索到修正后的文本，引用片段不再包含被剔除的噪声行。
2. **非阻断可用性**：校对草稿编辑与增量发布期间，文档召回可用率 100%（`Status` 恒为 `Ready`；外部向量同步期旧 `PublishedTargetId` 持续有效）。
3. **重跑保留准确性**：源文件未变时，普通重跑（含 `Basic` → `Enhanced` 换档）后，已发布的人工修改文本保留率 100%（对匹配到基线锚点的人工行组；未匹配行进入黄标待确认列表而非丢失）。
4. **处理性能**：跳过 OCR 后，单页修改触发的增量发布不执行 PDF 文字层/OCR 抽取（仅做行组装、分块、可选增强、Embedding 与向量发布），百页以内文档的校对增量更新端到端耗时应显著低于同文档全量 OCR 索引（目标 ≥50% 时间节省，Embedding 与 LLM 增强耗时占比除外）。

### 2.3 非目标（本期明确不做）

- 不做 OCR 识别模型的在线再训练、自定义词典热注入或整页调用云端高精度 OCR API 重识别。
- 不做任意多边形旋转框标注（行框仅支持轴对齐矩形，坐标为 `Left/Top/Right/Bottom`）。
- 不做多人实时协同光标编辑（不做 CRDT/OT），只用乐观锁 `Version` 防止静默覆盖。
- 不覆盖 Word/Excel/PPT/txt 等非 PDF 文档的逐行校对；不覆盖 MinerU/Docling 外部解析档（`ParseProfile != Local`）的行框编辑（外部档无本地 OCR 行框）。
- 不做全文任意位置跨页拖动重排（MVP 合并与上下移动限同页内，跨页语序问题用「剔除原行 + 在目标页补录正确句子」组合完成）。
- 不新增 `config.manifest.json` 配置节（页图 DPI、页数与字符上限直接复用 `Ai:Rag` 既有限额常量或 `IndexDigest` 中的 `BasicRenderDpi`/`EnhancedRenderDpi` 口径，不新增裸读配置键）。

### 2.4 一步到位重构声明（无老数据包袱）

因项目未发布，本方案实施时：

- **不写数据迁移脚本、不写旧字段兼容读取分支**：`IndexDigest.DigestSchemaVersion` 直接从 4 改 5；`ai_knowledge_document` 新增列由 CodeFirst 自动同步（项目未发布环境允许直接重建库或自动补列，新列默认值即安全初值：`proofread_status = 'none'`、`proofread_sync_status = 'idle'`）。
- **`AiKnowledgeIndexPublicationStore` 与 `IAiKnowledgeVectorOutboxStore` 接口可直接改签名或加方法**：同步更新全部实现类与测试替身（NSubstitute mock 无需改调用点，但显式 `Fake` 实现类需同步补齐接口成员）。
- **`permissions.baseline.json` 与 OpenAPI 基线同步更新**：新增动作映射与新增端点属纯新增，不删除任何既有权限码与路由。

---

## 3. 产品交互方案（MVP）

### 3.1 入口、能力位与列表状态展示

#### 3.1.1 文档行 `CanProofread` 计算规则

在 `AiKnowledgeDocumentVo`（`Core/Dtos/AiKnowledgeDtos.cs`，类当前约 397 行起）追加以下只读属性：

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `OcrAverageConfidence` | `double?` | 从实体透传（当前单库 VO 漏发，补齐用于展示平均置信度） |
| `LowConfidencePages` | `string?`（或 `IReadOnlyList<int>`，建议数组 `int[]`，后端从逗号串解析） | 低置信页码列表，用于悬浮提示与「校对低置信页」快捷跳页 |
| `ProofreadStatus` | `string` | `none` / `draft` / `active` / `stale`（见 §5.4 常量类） |
| `ProofreadSyncStatus` | `string` | `idle` / `pending` / `processing` / `failed` |
| `ProofreadSyncError` | `string?` | 最近一次校对增量发布失败原因 |
| `HasActiveProofread` | `bool` | 当前已发布索引是否应用了人工校对（`ProofreadAppliedHash != null`） |
| `CanProofread` | `bool` | 是否展示「校对」入口 |

`CanProofread` 必须同时满足：

1. 当前用户对该库具备 `CanEditDocuments`（即 `EditBit`）能力为 `true`（注意：单库 `AiKnowledgeDocumentVo` 并没有 `CanReprocess`，该字段只存在于跨库运维台 DTO；服务端组装 `CanProofread` 时按 `capability?.CanEditDocuments` 取值，不要引用不存在的字段）；前端按钮同时校验功能权限码 `ai:knowledge:document:reprocess`（与现有重跑按钮的权限判断写法保持一致）。
2. 文件为 PDF（按扩展名 `.pdf` 判断，大小写不敏感）。
3. 实际生效解析档为本地档 `AiKnowledgeParseProfile.Local`。
4. 文档已完成至少一次索引并存在 OCR 校对基线快照（后端在组装 VO 时按当前页 `documentIds` 一次 `IN` 查询 `ai_knowledge_ocr_snapshot` 得到 `HashSet<long>`，**禁止逐行 N+1 查询**）。
5. 文档存在 OCR 页（`OcrApplied == true`）或存在未读出页（`UnreadablePages` 非空）或已有未删除校对稿（允许曾开启校对的文档再次进入）。纯文字层且无不可读页的 PDF 不显示校对入口，避免给可正常复制的文本 PDF 增加无谓复杂度。

> 初始上传但仍在 `Pending`/`Processing` 的文档还没有基线快照，`CanProofread = false`，列表提示「首次索引完成后可校对 OCR 文本」，落实「先机器索引可用，再人工校对」。

#### 3.1.2 列表行标签与入口

在管理端知识库文档列表（单库工作区文档页，复用现有 `ocrApplied` / `unreadablePages` 标签所在位置）：

- 保留现有「OCR ×N」「未读出 ×N」标签，在其后追加：
  - 若 `lowConfidencePages` 非空：显示橙/黄色小标签「低置信 X 页」，点击直接打开校对抽屉并跳到首个低置信页。
  - 若 `proofreadStatus == 'active'`：显示绿色/蓝色小标签「已人工校对」；若 `hasActiveProofread` 为 `false` 但 `proofreadStatus == 'active'` 不存在此组合（见状态机定义）。
  - 若 `proofreadStatus == 'draft'`：显示灰色小标签「校对草稿未发布」。
  - 若 `proofreadSyncStatus` 为 `pending`/`processing`：显示蓝色转圈标签「校对更新中」；为 `failed` 时显示红色标签「校对更新失败」（鼠标悬浮展示 `proofreadSyncError`，旁边提供「重试发布」）。
- 操作列在「分段」旁新增「校对」文字按钮：`v-if` / 权限判断同时满足 `record.canProofread` 与 `ai:knowledge:document:reprocess` 权限码。
- 跨库运维台（`FR-2.24` 的「文档与索引」页）：本期只做最小联动——行 VO `AiKnowledgeOpsDtos` 已有 `OcrAverageConfidence` 与 `LowConfidenceLines`，在其 DTO 补 `LowConfidencePages` 并在表格「OCR」列悬浮展示低置信页码；不在跨库页加复杂编辑入口，保持单一工作台聚焦。

### 3.2 校对编辑器布局

打开方式：点击文档行「校对」或「低置信 X 页」标签，弹出独立宽抽屉 `KnowledgeOcrProofreadDrawer`（`Drawer` `size` 设为 `Math.min(1440, Math.floor(window.innerWidth * 0.92))` 或 CSS 宽度，body 采用与 `KnowledgeChunksDrawer` 相同的 flex 纵向布局 `:styles="{ body: { display: 'flex', flexDirection: 'column', minHeight: 0, overflow: 'hidden' } }"`）。

#### 3.2.1 标题栏（`#title` 与 `#extra`）

- `#title`：「OCR 文本校对 · {fileName}」+ 右侧紧跟状态徽章：
  - 机器原文（`proofreadStatus = none`）
  - 草稿未发布（`draft` 或存在本地未保存页修改）
  - 校对已生效（`active` 且 `proofreadSyncStatus = idle`）
  - 校对更新中…（`proofreadSyncStatus = pending/processing`）
- `#extra`（右上角工具区）：
  - 跳页控件：`InputNumber` 当前页 / 总页数 + 上一页/下一页按钮 + 页码跳转下拉（选项分组：「低置信页（N）」「已修改页（N）」「未读出页（N）」，若下拉触发 `check:dict-hardcode` 问题，该下拉为动态页码选项而非业务枚举字典，不属于硬编码枚举选项）。
  - 「全部改动对照」按钮：打开只读 `Modal`，按页列出所有与机器基线不同的行（机器原文删除线 vs 人工新文本），便于发布前整篇复查。
  - 「关闭」由 Drawer 自带关闭按钮承担；存在未保存页修改时点击关闭弹出确认框（已防抖保存到服务端的草稿不丢，仅未落库的内存输入需确认）。

#### 3.2.2 主体左右分栏（`flex: 1, minHeight: 0`）

```text
┌──────────────────────────────────────────────────────────────────────────────┐
│ 标题：OCR 文本校对 · xxx.pdf [草稿未发布]   [页码 5/32] [跳页▼] [改动对照] [×] │
├──────────────────────────────────────────────────────────────────────────────┤
│ 提示条（按需出现）：                                                          │
│ - 重跑后有 N 处人工修改位置需确认 [查看]                                        │
│ - 当前有未发布修改，发布后才会更新知识库检索内容                                  │
├───────────────────────────────┬──────────────────────────────────────────────┤
│ 左栏（flex: 1, overflow: auto）│ 右栏（宽度固定 46%~50%，flex 列布局，独立滚动）│
│ 工具条：缩放[- 100% +] [画框补录]│ 页头：第 5 页 · 机器平均置信度 68%             │
│ 行筛选：[x] 突出低置信行       │       [x] 只显示低置信行（N） [标记本页已校对]   │
│ ┌───────────────────────────┐ │ ┌──────────────────────────────────────────┐ │
│ │                           │ │ │ #1 [0.91] 第 5 章 质量检验标准            │ │
│ │   原页 PNG（img）          │ │ │    [输入框: 第 5 章 质量检验标准        ] │ │
│ │   + 绝对定位行框 overlay   │ │ │    [改] [与下一行合并] [上移][下移] [剔除]│ │
│ │   - 普通行：细灰蓝框       │ │ ├──────────────────────────────────────────┤ │
│ │   - 低置信行：橙色虚线框   │ │ │ #2 [0.42 低置信] A                       │ │
│ │   - 选中行：高亮实心主色框 │ │ │    [输入框: A 6 7 9 5 ... 或合并后文本 ] │ │
│ │   - 已修改行：绿色边框     │ │ │    原识别：A / 6 / 7 / 9 ...（展开可见） │ │
│ │   - 补录行：紫色框         │ │ │    [与下一行合并] [下移] [剔除]          │ │
│ │                           │ │ ├──────────────────────────────────────────┤ │
│ │                           │ │ │ ... 当前页行卡片（仅渲染当前页，无虚拟滚   │ │
│ │                           │ │ │     动依赖；单页超 300 行时启用简易虚拟滚）│ │
│ └───────────────────────────┘ │ └──────────────────────────────────────────┘ │
│ （点击行框 → 右侧滚动到该行并   │ 页底：[+ 在本页末尾补录一行]                    │
│  聚焦输入框；框自动滚动入视口）  │                                              │
├───────────────────────────────┴──────────────────────────────────────────────┤
│ 底栏（吸底，shrink-0）：                                                       │
│ 左：草稿已保存于 14:32:08（或「保存中…」「保存失败，点击重试」）· 本篇累计改动 X 行 │
│ 右：[恢复机器原文] [重置本页] [放弃未发布草稿] [保存草稿] [保存并发布更新]（主按钮）│
└──────────────────────────────────────────────────────────────────────────────┘
```

### 3.3 行级四类编辑操作与数据表达

前端右栏维护「当前页草稿行数组」，元素结构（与后端 JSON 契约一一对应）：

```ts
interface ProofreadDraftLine {
  /** 前端行实例唯一键（拖动/聚焦 DOM key，后端可忽略或回传） */
  clientKey: string;
  /** 来源基线行 ID 列表：改文本保留 1 个；合并含多个；纯补录为空数组 */
  originLineIds: string[];
  /** 当前人工文本（剔除的行不放进 lines 数组，而放进 removedOriginIds 或保留 originLines 对照） */
  text: string;
  /** 显示 pt 坐标框；补录行未指定框时为 null，后端落默认框 */
  box: { left: number; top: number; right: number; bottom: number } | null;
  /** 行来源：ocr（含文字层行，统一走基线行）/ manual（补录） */
  origin: 'baseline' | 'manual';
  /** 该行文本相对基线原文是否发生过人工修改（未改动的基线行用于 LCS 合并时直接取机器新文本） */
  modified: boolean;
}
```

为保证后端 LCS 合并精确知道「哪些基线行被用户刻意删除了」，页面草稿载荷（`ProofreadPageDraftBo`）采用**完整的页内行序列 + 显式 `removedOriginLineIds` 集合**（后端也可通过「基线行 ID 未出现在任何行的 `originLineIds` 中」自动推导剔除集合——**推荐自动推导，减少冗余字段不一致风险**：页基线行 ID 全集 − 当前页所有行的 `originLineIds` 并集 = 被剔除行集合，无需前端单独传 `removed` 列表，撤销剔除只需把行插回数组）。

四类操作语义：

1. **改**：直接编辑当前卡片 `text`；`originLineIds` 不变，置 `modified = true`。文本允许包含空格（如把 `A 6 7 9` 改为正确编号 `A6795` 或中文词组），提交前 `trim` 首尾空白；整行改空等价于提示用户改用「剔除」（后端校验 `text` 非空，拒绝空字符串行进入索引以避免制造空行碎片）。
2. **并（与下一行合并 / 合并选中相邻多行）**：
   - 仅允许当前页内**相邻**行合并（单选按钮为「与下一行合并」，当下一行紧邻时可用；若当前行是页末行则禁用并悬浮提示「跨页合并不支持，可在下一页补录完整句子后剔除本行」）。
   - 拼接规则：对相邻两文本，`left` 末字符与 `right` 首字符均为 ASCII 字母或数字时中间补 1 个空格，否则直接无空格拼接（避免中文词组被插入空格，也避免英文单词 `inter` + `national` 或字母数字断行粘连；若原文本尾/首已带空白则先 trim 再按规则拼）。合并后文本用户可继续手动改。
   - `originLineIds` 为两行的并集（保序去重），`box` 取两行框的几何并集（`min(left/top)`、`max(right/bottom)`），`score` 取字符数加权平均，置 `modified = true`。
3. **剔除**：把该行从当前页 `lines` 数组移除（其 `originLineIds` 不再被引用，自动成为被剔除集合）。前端提供会话内撤销栈（内存栈容量 50 步，快捷键 `Ctrl+Z` 与工具条「撤销」按钮），未保存前可撤销；已保存到草稿的误剔除可通过「重置本页为机器基线」或重新补录恢复。合并后再剔除则同时剔除整组来源行。
4. **补录**：
   - 点击行卡片下方「+ 在下方补录」或页底「在本页末尾补录一行」：插入 `originLineIds = []`、`origin = 'manual'`、`modified = true` 的空白行供输入；`box` 默认取参考行下方（宽 = 页宽 × 0.8，`height = 24pt`，左右留 10% 边距，越界时贴底收敛）。
   - 点击左栏「画框补录」：进入十字光标模式，用户在左栏页图上拖拽画一个矩形，松手后自动在右栏对应阅读位置（按框中心 `top` 坐标找插入点）插入一行并聚焦输入框，框坐标写为该矩形的显示 pt 值。
   - 已存在的任意行框支持在左栏**拖拽移动位置**（可选微调：调整阅读顺序请用右侧上移/下移按钮，拖框只改框的几何位置/展示位置，不自动改行数组顺序，防止误拖导致行序混乱；拖拽行框移动时同时更新该行 `box`）。

**同页排序**：每行卡片提供「上移 / 下移」按钮（MVP 比 HTML5 拖拽更稳、不误触文本选择，也更易自动化测试），交换相邻行位置并标记顺序变更（页内行顺序变化本身不影响 `modified` 文本标记，但会改变重建 Section 内的行序——后端合并器以「行组序列」而非单行 `modified` 判断顺序：只要该页行序列与基线顺序/内容不完全一致，该组即视为人工定制）。为简化后端合并判断，**只要行数组顺序与基线行 `lineId` 顺序不同，前端在该页载荷中标记 `orderChanged: true`**。

### 3.4 表格区域与特殊 Section 的处理规则

PDF 抽取存在几类特殊 `Section`，若不处理会出现「改了行但表格 HTML 没变」或「删了空占位块破坏媒体引用」的问题：

| 基线 Section 类型 | 快照标记 | 编辑器表现与重建规则 |
| --- | --- | --- |
| 普通正文 / 标题 / 竖排文字 / 图注等纯文本 Section（`Html == null` 且非空或普通段落） | `kind`（对应 `DocumentSectionKind`）+ `locked = false` | 组内行全部可改/并/剔/补。重建时该组默认输出 1 个新 `DocumentSection`：组内所有保留行文本以 `"\n"` 拼接作为新 `Text`；若该组被用户拆成多个子组（MVP 不支持拆组，只允许组内行增删改并，一组恒产出一个 `DocumentSection`，简单且无歧义）；`Kind` 沿用原组 `Kind`；`Heading` 若原 `Kind == Title` 则更新为新 `Text` 的第一行文本（`HeadingLevel` 不变），否则保留原 `Heading`；`Top/Left` 取组内首个非空行框坐标 |
| 表格 HTML Section（`Kind == Table` 且 `Html` 非空） | `kind = Table`，`hasTableHtml = true`，`locked = true`（初始锁定） | 右栏该组默认渲染为只读卡片：「表格区域（按结构化表格分块，含 N 行文本）」，下方提供按钮「转为可编辑文本行」。用户点击后，前端将该组解锁并把组内 `lines`（表格区域内的行文本，若抽取时表格行未单独存快照，则用 `Section.Text` 按换行拆分生成的行，框给区域框或 null）展开为普通行列表供编辑；重建时若该组已被编辑/解锁转文本，则**输出 `Kind = Body`、`Html = null` 的普通文本 Section**，使其进入正文分块而不再输出旧表格 HTML。未解锁的表格组原样输出基线 `Text` 与 `Html` |
| 空正文图形/印章/语义占位 Section（`Text` 为空且 `RegionLabel` 非空，或纯语义描述占位） | `locked = true`（恒锁定，不提供行编辑） | 右栏不单独显示行卡片（或显示灰色占位提示条，不可编辑不可删除）；重建时原样保留该 Section 对象（含 `Text`、`Html`、`RegionLabel`、`SemanticDescription`），维持 `ChunkCoordinateContract` 允许的零长区间语义与图形占位能力 |
| 不可读页（`unreadablePages`）或视觉转录页（`Vision` 档转录 Section） | 不可读空页在 `pages` 中列出但无 Section → 前端允许「新增空白页文本组」（`pageGroupIndex = null` 或专用 `newGroups` 字段，见 §5.5 按页保存契约）；视觉转录 Section 以单个整段行（`score = null`）进入快照，`locked = false` | 不可读页右侧显示「本页未识别出文字」，左栏正常显示原页图，用户可直接「补录」或「整页粘贴文本」（提供一个「批量粘贴本页文本」按钮，按换行拆成多行插入，比逐行点补录高效得多！）。重建时新补录组产出一个新的 `Kind = Body`、`Page = 当前页` 的 `DocumentSection`，插入到对应页位置（按页码顺序排在当页已有组之后或按组顺序锚点插入，MVP 统一插入该页末尾） |

> **抽取快照补充要求**：为了表格解锁转文本后仍有行框可用，抽取侧导出快照行时应**包含版面各区域（含表格区域内）的 `TextSpan` 行**，并用 `groupIndex` 指向其所属 `Section`；表格组的行文本在初始未解锁状态下不会单独进入正文 `Section.Text`（表格正文是 `Html`/`Section.Text`），只有解锁转文本时才把组内行文本拼成新 Section 文本。这样表格行也有真实行框可画。

### 3.5 草稿保存、自动保存与并发冲突

- **按页编辑、按页提交**：`PUT /ai/knowledge/{id}/documents/{documentId}/proofread/pages/{page}`，请求体携带：
  - `version`：打开校对或上次保存成功后返回的全文档校对稿 `Version`（乐观锁）；
  - `items`：当前页编辑后的完整有序行数组（见 §3.3）。被剔除集合与基线行 ID 全集由后端比对快照自动推导，前端不传任何额外字段（防伪造）。
- **响应**：返回最新 `version`、`savedAt`、`pageChangedLineCount` 与全篇 `changedPageCount`。
- **自动保存**：用户停止输入/操作 1.5 秒后，若当前页为脏页且请求未在飞，自动调用按页保存接口；保存中继续编辑则在本次返回后紧接着保存最新脏状态（串行队列，同一文档最多一个草稿写请求在飞）。
- **切页**：若当前页有未落库修改，先立即触发保存再切换；若保存失败（如版本冲突）则停留在当前页并弹提示，不丢用户输入。网络断开时顶部显示「离线/保存失败」红条并保留本地脏数据供点击「重试保存」。
- **版本冲突**：后端抛 `ConcurrencyConflictException` 并携带稳定错误码 `PROOFREAD_VERSION_CONFLICT`（草稿 CAS 未命中与「版本号 < 1」两处）；前端按错误码结构化判定，不依赖错误文案（文案可本地化）。命中后弹 `Modal` 提示「校对草稿已被他人更新」，提供两个按钮：「加载最新草稿」（放弃本地未保存部分，重新拉取工作区）与「暂不处理」（保留本地文本供手动复制）。不自动重试覆盖。
- **新页补录组（针对不可读页）**：`PUT .../pages/{page}` 的 `items` 中 `originLineIds` 全为空的行自动归入该页的人工新增行组，后端持久化时按页组织为 `origin = 'manual'` 组，天然支持不可读页从 0 到 1 补录，无需单独的新组接口。

### 3.6 发布、恢复机器原文与进度反馈

- **保存并发布更新**（主按钮）：
  1. 先 flush 当前所有未保存脏页（串行调按页保存接口直到全部落库）；若有任何一页保存失败则中止发布并提示原因。
  2. 弹出确认框：
     - 说明文案：「发布后将跳过 OCR 重新识别，直接使用人工校对后的文本重新分块并更新知识库索引。更新期间当前机器索引照常可用，完成后自动切换为新版内容。」
     - 若知识库开启了自动摘要/自动问题增强：提示「知识库已开启分段增强（自动关键词/问题/摘要），本次将按库配置重新生成受影响分段的增强内容与向量（会产生模型调用）」。
     - 若 `isDirtySincePublished == false`（草稿与上次已发布载荷完全一致且文档 `HasActiveProofread == true`）：提示「当前内容已是最新生效版本，无需重复发布」，主按钮禁用（避免无意义重算向量）。
  3. 调 `POST .../proofread/publish`（body `{ version }`；**不加 `[RepeatSubmit]`**——该特性虽存在于 `SharedKernel/Web/RepeatSubmitAttribute.cs`，但 `AiKnowledgeController` 现有写接口均未使用，本期保持风格一致，防重由确认框 + loading + 后端 `Version` CAS 承担）→ 返回 `{ taskId, proofreadSyncStatus: "pending" }`。
  4. 抽屉内显示顶部蓝色进度条/徽标「校对增量发布排队中 / 分块与向量计算中」；抽屉以 3s 间隔轮询轻量状态接口（`GET .../proofread/status`）或复用工作区详情轮询，页面隐藏或抽屉关闭时停止轮询。
  5. 发布成功（`proofreadSyncStatus == "idle"` 且 `proofread_applied_hash` 更新）：提示 `message.success("人工校对已生效到知识库索引")`，刷新文档列表行与「分段」数据（若分段抽屉处于打开状态）。
  6. 发布失败：红条显示 `proofreadSyncError`，提供「重试发布」（复用 `POST .../proofread/publish` 或专用重试）与「查看详情」。文档主状态与已有分段不受影响。
- **放弃未发布草稿**：调 `POST .../proofread/discard-draft`（body `{ version }`），服务端把 `draftLinesJson` 重置为 `publishedLinesJson`（若从未发布过则重置为机器基线行），`proofreadStatus` 若原先是 `draft` 则恢复为 `active`（已有发布校对）或 `none`（从未发布）。
- **恢复机器原文**（按钮放底栏左侧，危险/次级按钮，二次确认）：调 `POST .../proofread/restore-machine`（body `{ version }`）→ 清空人工校对生效标记（`is_correction_active = false`），并入队一个 `mode = 'restore'` 的非阻断重分块发布任务，用纯机器基线文本重新分块更新索引，发布后 `proofread_applied_hash` 清空、`proofreadStatus` 回到 `draft`（保留草稿供参考）或 `none`（产品建议：恢复机器原文后回到 `none` 并清空草稿行与基线一致，用户最易懂；二次确认文案写明「将移除全部人工修改并恢复为机器识别文本」）。

### 3.7 普通「重新索引」入口联动

现有单条重跑弹窗与批量重跑请求（`AiKnowledgeReprocessBo` 及 `AiKnowledgeBatchReprocessBo`）尾部新增可选字段 `KeepProofread`（`bool?`，默认 `null` 按 `true` 处理）：

- 单条重跑时，若该文档 `hasActiveProofread == true` 或存在未发布草稿：重跑弹窗多出一行勾选框「保留人工校对结果（源文件未变时默认勾选）」，默认勾选；取消勾选则提交 `keepProofread = false`，后端在重跑前把该文档校对记录重置为非生效（`proofread_status = 'none'`，`is_correction_active = false`，草稿行重置为新基线）。
- 批量重跑与跨库批量重跑：不新增弹窗勾选框（批量场景统一默认 `keepProofread = true`，源文件未变时保留，减少批量操作打扰；如需放弃校对可在单篇重跑或校对抽屉内「恢复机器原文」处理），命令对象透传 `KeepProofread = null`（默认保留）。

---

## 4. 总体架构与索引链路设计

### 4.1 两条链路总览

```text
链路 A：首次索引 / 普通重跑（含换档）—— 产机器基线，并按 D3 决定是否合并人工校对
  上传/重跑事件 → AiKnowledgeIndexingPipeline
    → IndexDocumentPreparer.PrepareAsync
        1. Local 档且「无可保留的人工校对」时才走预抽取 digest 复用短路（C10）
        2. 文件字节读取（已有 stored.Content）→ 算 sourceSha256
        3. ResolveExtractionAsync（PDF 抽取内部导出 OCR 行明细 LineSnapshot）或外部档
        4. visionTranscription.ApplyAsync（视觉转录补充不可读页）
        5. attachmentProcessor.ProcessAsync（附件文本与媒体引用处理）
        6. 若本次为本地 PDF 且含 OCR 页/不可读页：
             生成候选机器基线快照 baseline（含每页几何、基线 Section 组与组内行列表）
        7. 若存在已生效人工校对（correction.IsActive）且 keepProofread != false 且 correction.SourceSha256 == sourceSha256：
             merged = ProofreadMergeService.Merge(baseline, correction.PublishedPayload)
             extractedForChunk = ProofreadTextAssembler.Build(baseline.SectionProps, baseline.RefMedia, merged.Groups, correction 标记)
             appliedProofreadHash = merged.PayloadHash
             若 merge 有源文件变化外的孤儿提示，写 EnhanceNote
           否则：
             extractedForChunk = extracted（机器原文）
             appliedProofreadHash = null
        8. 最终 digest = IndexDigest.ComputeIndexDigest(..., effectiveProofreadHash = appliedProofreadHash ?? "none")
           （此处再判一次 post-extraction 分段复用：若未做合并且 digest 与上一代相同，仍可复用旧分段）
    → 后续句向量（若 RequiresSentenceEmbeddings）/ ChunkForIndex / 媒体绑定 / 分段增强 / Embedding
    → IndexVectorPublisher.PublishAsync → IndexLeaseCoordinator.CompleteAsync
        完成事务内原子写入：分段与 PublishedTargetId、文档 IndexDigest / Status=Ready、
        基线快照 Upsert（同代快照）、若本次重新生成了合并结果则同步更新校对稿发布载荷哈希，
        若源文件 SHA256 已变则清空/失效旧校对稿状态
```

```text
链路 B：人工校对发布 / 恢复机器原文 —— 跳 OCR，非阻断增量重分块（本期核心新增）
  用户点击「保存并发布更新」
    → SaveAndPublishProofreadCommand（ITransactionalCommand）
        事务内：
        a. accessGuard.EnsureAsync(knowledgeId, EditBit)
        b. 校验校对稿 Version、当前文档 Status == Ready（处理中/失败/待处理文档不允许发布校对，
           若文档正在普通重跑则提示「文档正在索引，请等待完成后再发布校对」）
        c. 把当前 DraftLinesJson 固化为新的 PublishedLinesJson（或 restore 模式标记），递增载荷版本，
           计算 proofreadPayloadHash
        d. 同文档旧状态为 pending 的任务批量置 superseded；把正在 processing 的旧任务记录为待取代
           （通过新任务的 EnqueueSeq / Id 更大 + 发布 CAS 比对最新任务 Id 拦截）
        e. 插入 AiKnowledgeOcrPublishTask（Status=pending，Mode=correction/restore，
           TargetGeneration = document.IndexGeneration + 1，PayloadHash=...）
        f. 更新文档冗余列 proofread_sync_status = 'pending'（Status 保持 Ready！）
        g. 实体/命令末尾发布 AiKnowledgeOcrProofreadRequestedEvent(taskId)
    → 进程内 Channel 即时消费（同部署形态）或 60s 兜底 Job 跨进程拾取
    → AiKnowledgeOcrProofreadRunner.RunAsync(taskId)
        1. ClaimTaskAsync（CAS 抢占任务：status pending 或 processing 且 lease_until 过期；写 lease/runId，标 processing）
        2. 读取文档、知识库、基线快照、校对稿；校验 task 仍是最新任务（文档当前未进入普通重跑）
        3. 从快照重建机器基线 Sections 元数据与 MediaRefs（零 OCR、零 PDF 解析）
           若 task.Mode == correction：用已发布人工行载荷替换对应组行，产出人工 Sections
           若 task.Mode == restore：直接用机器基线 Sections（校对稿已在发布入队时清空生效标记）
        4. ProofreadTextAssembler 生成 DocumentTextResult（Sections + 同源 fullText）与重映射后的 MediaRefs
        5. 复用句向量拆分（若 RequiresSentenceEmbeddings）→ IndexChunkBuilder.ChunkForIndex
           → AiKnowledgeMediaRefBinder.Apply(mediaRefs, textChunks)
           → IndexEnrichmentPipeline.EnhanceChunksAsync（沿用库配置；不重抽文档级 MetaFields）
           → IndexEmbeddingService.EmbedTextsAsync + ApplyFileNameWeightAsync
           → IndexChunkBuilder.BuildIndexChunks
        6. 非阻断发布（详见 §4.3）：
           - BuiltIn：AiKnowledgeIndexPublicationStore.ReplaceProofreadChunksAsync（事务内原子切 PublishedTargetId）
           - 外部向量：PrepareExternalProofreadAsync 写新 target/chunks/outbox（publish_mode=proofread），
             文档标 proofread_sync_status 同步中，由既有 aiKnowledgeVectorSync 任务 upsert 后调
             PublishVectorOutboxAsync 的 proofread 分支原子切 PublishedTargetId 并清理旧数据
        7. 任务置 succeeded，文档 proofread_sync_status = 'idle'、proofread_status 同步刷新
           任一步骤失败：任务按现有重试策略记 failed（瞬态错误可由兜底 Job 重试或手动重试），
           文档仅写 proofread_sync_status = 'failed' + proofread_sync_error，绝不改 document.Status / LastError
```

### 4.2 为什么非阻断发布不走现有 `ReprocessAsync` / `IndexLeaseCoordinator`

用代码事实固定设计边界，避免实施人员图省事直接复用 `Reprocess` 导致返工：

| 现有方法 | 代码行为 | 对校对非阻断的影响 |
| --- | --- | --- |
| `AiKnowledgeDocumentStore.ReprocessAsync` | 调 `document.Reprocess` 并 Set `Status = Pending`、`ChunkCount = 0`、`VectorSyncStatus = Pending`、`OcrApplied = false`、`IndexedAt = null`、`IndexGeneration++` | 检索方 `AiKnowledgeDocumentReader`（`a.Status == AiKnowledgeDocumentStatus.Ready`）立即把该文档排除；旧分段虽未被删，但因文档状态非 `Ready` 且后续 `PublishedTargetId` 清理逻辑而不可用 |
| `AiKnowledgeDocument.Claim` | 要求 `Status` 为 `Pending` 或 `Failed`，改为 `Processing` | 同上，且要求走 `ClaimAiKnowledgeDocumentCommand` 全局租约体系 |
| `AiKnowledgeIndexPublicationStore.ReplaceChunksAsync` | 入参与 SQL CAS 均要求 `Status == Processing`、`IndexGeneration == target.Generation`、`LeaseUntil` 相等、`LastRunId` 相等 | 若文档保持 `Ready` 直接调用必抛「文档正在索引或代次已变化」；若为了调用它而改 `Status = Processing`，检索立刻中断 |
| `PrepareExternalAsync` / `PublishVectorOutboxAsync` | 前者要求 `Status == Processing` 并把文档置 `Ready + Syncing`；后者要求 `document.IndexGeneration == outbox.IndexGeneration && document.Attempts == outbox.Attempts` | 直接复用会强迫文档进入 `Processing`（破坏 `Ready` 过滤），或提前递增 `document.IndexGeneration`（干扰并行状态判断） |

因此采用**独立任务租约 + 非阻断发布方法**是唯一正确解。普通全量索引状态机与校对增量状态机分离，两者只通过文档表上的 `Status == Ready` 前置校验与 `PublishedTargetId` / `Version` CAS 交汇。

### 4.3 非阻断原子发布详细设计

#### 4.3.1 目标代次 `targetGeneration` 计算

在发布任务真正执行（或准备发布）时计算 `targetGeneration`：

- 查询该文档 `ai_knowledge_chunk` 当前最大 `IndexGeneration` 与 `document.IndexGeneration`，取 `targetGeneration = Math.Max(document.IndexGeneration, maxChunkGeneration ?? 0) + 1`。
- 创建 `AiVectorTargetSnapshot`（`idGenerator.NextId()` 新 `TargetId`，`Generation = targetGeneration`，`Attempts` 传当前文档 `Attempts`，`Provider/Collection/Dimension/EmbeddingModelKey` 与正常索引同口径）。
- 所有新插入 `AiKnowledgeChunk` 行的 `IndexGeneration` 与 `VectorTargetId` 由 `InsertChunksAsync` 按 `target` 写入（与现有私有方法一致）。

#### 4.3.2 内置向量（`Provider == BuiltIn`）发布方法

在 `IAiKnowledgeIndexPublicationStore` 新增（若 `IAiKnowledgeIndexPublicationStore` 只有 2 个方法，新增后共 4 个，远低于 ≤12 门禁）：

```csharp
Task ReplaceProofreadChunksAsync(AiKnowledgeIndexLease leaseLikeOrTaskLease, ...);
```

**不强行复用 `AiKnowledgeIndexLease`**（它的 `Generation`/`LeaseUntil` 绑定文档行租约字段，校对任务租约存在任务表）。定义专用参数 record（放 `Application/Ports/IAiKnowledgeIndexPublicationStore.cs` 或独立模型文件）：

```csharp
public sealed record AiKnowledgeProofreadPublishContext(
    long DocumentId,
    long KnowledgeId,
    long TaskId,
    string TaskRunId,
    long ExpectedBaseTargetId,      // 开始重分块时读到的 document.PublishedTargetId
    int TargetGeneration,
    string SourceSha256);           // 开始重分块时的源文件哈希，防重跑换文件后旧任务落库
```

发布事务步骤（调用方命令 Handler 已开启事务或该方法在既有事务包装内执行，与 `CompleteAiKnowledgeDocumentCommand` 事务边界一致）：

1. 读取文档当前行并校验：`document.Status == Ready`、`document.PublishedTargetId == ExpectedBaseTargetId`（若不为空）、`proofread_sync_status` 处于 `pending/processing`、当前最新非 `superseded`/`cancelled` 的校对任务 ID 等于 `TaskId`（用 `MAX(Id)` 或查询最新活跃任务校验，防止旧任务晚到覆盖新任务）、当前基线快照 `SourceSha256 == SourceSha256`。任一不满足抛 `ConcurrencyConflictException`（任务侧捕获后记为 `superseded`/取消收口，不覆盖新状态）。
2. 插入 `AiKnowledgeVectorTarget` 新目标行（复用 `ValidateTarget` 私有校验规则：维度、库 ID、文档 ID、Collection 合法性）。
3. 插入新 `AiKnowledgeChunk` 行（`VectorTargetId = target.TargetId`，`IndexGeneration = targetGeneration`）。
4. CAS 更新 `AiKnowledgeDocument`：
   - `PublishedTargetId = target.TargetId`
   - `IndexGeneration = targetGeneration`
   - `ChunkCount = 可见分段数`
   - `Status` 显式保持 `Ready`，`VectorSyncStatus = Synced`（内置向量无需外部同步）
   - `IndexStage = StageCompleted`、`IndexProgress = 100`
   - `IndexDigest = 本次校对发布计算出的最终 digest`（见 §4.4）
   - `proofread_applied_hash`：`Mode == correction` 时写 `Task.PayloadHash`，`restore` 时写 `null`
   - `proofread_status`：correction 写 `'active'`，restore 写 `'none'`
   - `proofread_sync_status = 'idle'`、`proofread_sync_error = null`
   - `Version = currentVersion + 1`、`UpdateTime = nowUtc`
   - `WHERE Id = ... AND Version = currentVersion AND Status = 'ready'`（乐观锁保证并发修改安全，冲突抛 `ConcurrencyConflictException`）
5. 删除旧分段：`DELETE ai_knowledge_chunk WHERE document_id = ... AND vector_target_id <> target.TargetId`（沿用现有第 60–62 行逻辑）。
6. 同事务把任务行置 `succeeded`、释放租约。

> 事务隔离保证：步骤 2~6 在同一事务提交，任何时刻其它连接的检索查询不会看到「`PublishedTargetId` 指向新 target 但新分段未插完」或「旧分段已删但新目标未生效」的中间态。

#### 4.3.3 外部向量（PgVector / Qdrant 等非 BuiltIn）发布流程

1. `PrepareExternalProofreadAsync`（`IAiKnowledgeIndexPublicationStore` 新方法）在事务内：
   - 做与 §4.3.2 步骤 1 相同的任务有效性、文档 `Status == Ready`、`ExpectedBaseTargetId`、`SourceSha256` 校验（事务内读取防并发写）。
   - `InsertTargetAsync` 新目标；插入新 `IndexGeneration = targetGeneration` 的分段行；插入 `AiKnowledgeVectorOutbox` 行：
     - `Id = target.TargetId`、`TargetId = target.TargetId`、`IndexGeneration = targetGeneration`、`Attempts = target.Attempts`
     - **新增列 `publish_mode = "proofread"`、`proofread_task_id = TaskId`**（普通索引 Outbox 行这两列默认写 `"index"` / `null`）。
   - 更新文档：`proofread_sync_status` 置为表示同步中的值（复用 `pending` 还是独立值？`AiKnowledgeProofreadSyncStatus` 增加 `'syncing'`，取值集合改为 `idle / pending / processing / syncing / failed`，UI 将 `pending/processing/syncing` 统一展示为「校对更新中」）、`ChunkCount` 暂不改（等 Outbox 切换成功时随 `PublishVectorOutboxAsync` 的 CAS 一并更新为新可见数，发布途中保持旧值）、**分段查询过滤条件已定论**：复评核实 `GetAiKnowledgeDocumentChunksQueryHandler` 当前无代次过滤（K1），T1 强制改为按 `VectorTargetId == document.PublishedTargetId` 过滤；因此切换前用户打开「分段」仍看到旧分段，切后自动看到新分段，与召回严格同源。`IndexGeneration` 此时**不更新**（等 Outbox 发布成功再更新，这样外部检索目标 `IndexGeneration` 与文档保持一致）；`Status` 保持 `Ready`，`VectorSyncStatus` 保持文档当前值（**不要把文档主 `VectorSyncStatus` 改成 `Syncing` 造成运维台误判主索引在同步**——校对向量同步状态由独立的 `proofread_sync_status = 'syncing'` 表达！）。
2. 既有 `AiKnowledgeVectorSyncJob`（`aiKnowledgeVectorSync`）扫描 Outbox 拾取 `proofread` 行，执行 upsert（`LoadVectorRecordsAsync` 按 `target` 加载新分段与向量，与 publish_mode 无关，完全复用）。
   **前置改造（K2，必须与 T5 同批落地）**：现有 `ClaimVectorOutboxAsync` 取候选后按 `document.IndexGeneration == candidate.IndexGeneration && document.Attempts == candidate.Attempts` 反查文档，查不到即跳过；而 proofread Outbox 的 `IndexGeneration = targetGeneration = document.IndexGeneration + 1`，**永远无法被 claim**，本步骤在当前实现下不可达。实施时在 claim 分支前按 `candidate.PublishMode` 分流：
   - `"index"`：逐字保留现有代次强等匹配；
   - `"proofread"`：按 `documentId + Status == Ready` 匹配文档，再校验 `candidate.ProofreadTaskId` 对应任务仍为最新活跃（非 `superseded`/`cancelled`/`failed` 终态），通过则照常 claim；任务已终结则把该 Outbox 行直接置终态（`Failed`，`LastError = "校对发布已被更新的重跑或校对任务取代"`）并 `continue`，避免死信堆积。
   同理 `FailVectorOutboxAsync` 按 `outbox.PublishMode` 分流：`"proofread"` 分支只写文档 `proofread_sync_error`、`proofread_sync_status = 'failed'` 并把任务收口为 `failed`，**不得**用主文档 `IndexGeneration` 做匹配更新（会写坏主索引代次）。
3. `PublishVectorOutboxAsync` 改造（`AiKnowledgeVectorOutboxStore.cs`）：
   - 读取 `outbox` 后按 `outbox.PublishMode` 分支：
     - `"index"`：保持现有全部校验与逻辑一字不动。
     - `"proofread"`：
       - 校验 `document.Status == Ready`（去掉 `document.IndexGeneration == outbox.IndexGeneration` 与 `document.Attempts != outbox.Attempts` 硬等判断）；
       - 校验 `outbox.ProofreadTaskId` 对应的 `AiKnowledgeOcrPublishTask` 行存在、`Status` 为 `processing`（或发布子阶段，保持 `processing` 直到 Outbox 切换成功才收口为 `succeeded`）且其 `LastRunId` 非空未被标记 `superseded`/`cancelled`；
       - CAS 更新文档 `SET PublishedTargetId = outbox.TargetId, IndexGeneration = outbox.IndexGeneration, ChunkCount = (该 target 可见分段数), IndexDigest = task.PublishDigest（在任务行存准备发布时算好的 digest）, proofread_applied_hash = task.PayloadHash（restore 模式置 null）, proofread_status = ..., proofread_sync_status = 'idle', proofread_sync_error = null, Version = Version + 1`，`WHERE Id = ... AND Version = ... AND Status = 'ready' AND proofread_sync_status = 'syncing'`；
       - 更新任务行状态为 `succeeded`、释放租约（若 `documentAffected == 0` 则抛并发异常，Outbox 走重试，重试时若任务已被新任务取代/文档已重跑则任务侧把 Outbox 标记为取消/失败并终止重试，防止无限重试——为防无限重试死循环，Outbox 校验任务状态时发现任务状态已是 `succeeded` 且 `document.PublishedTargetId == outbox.TargetId` 则直接幂等返回成功；发现任务已被取代/文档非 `Ready` 时把 Outbox 状态直接置 `Failed`（终态，不再重试，写 `LastError = "校对发布已被更新的重跑或校对任务取代"`）或新增 `Cancelled` 状态——优先复用现有终态避免改枚举集合，将文档 `Status != Ready` 视为「本次校对代次作废」并把 Outbox 置 `Failed` 终态 + 任务标 `superseded`，不给用户显示误导性的「校对更新失败」红标，因为文档 `proofread_sync_status` 已由新的重跑/新任务接管）。
       - 为旧 `PublishedTargetId` 创建删除墓碑（复用第 128–138 行 `CreateDeleteTombstoneAsync` 代码，提取为私有方法两分支共用）；
       - 删除 `VectorTargetId != outbox.TargetId` 的旧分段行（复用第 159–161 行）。
4. `AiKnowledgeOcrProofreadRunner` 在提交外部向量 `PrepareExternalProofreadAsync` 后把任务标记为 `awaiting_vector_sync`？为避免给任务 `Status` 引入过多值，Runner 在任务处于 `processing` 且 `LastRunId` 有效时正常退出（释放或不释放租约？若不释放租约，兜底 Job 扫描 `processing 且 lease_until 过期` 会重复跑 Runner！）。

   **关键细节修正**：必须防止「外部向量已写 Outbox、Runner 退出后，兜底 Job 因任务仍为 `processing` 而重复执行重分块」！
   解法：给任务表 `Status` 设计 6 个闭合值：
   - `pending`：待执行（兜底 Job 与 Channel 只捞 `pending` 或 `processing` 且租约过期的任务，且后者只在 Runner 崩溃时发生）
   - `processing`：Runner 正在计算分块/向量/准备发布，持有效租约（Runner 每阶段续租约 `lease_until`）
   - `vector_syncing`：外部向量已写好 Outbox，等待 `aiKnowledgeVectorSync` 切换目标（**不续租约、Runner 退出；兜底 Job 不捞此状态**，由 Outbox 发布事务收口为 `succeeded`；若 Outbox 最终死信失败，由校对重试入口把任务重置回 `pending` 重跑）
   - `succeeded`：已切换生效（终态）
   - `failed`：计算或发布失败（终态，可手动点「重试发布」生成新任务）
   - `superseded`：被更新任务或普通重跑取代（终态）

   该状态集合干净闭合，`GodClass` 与字典硬编码门禁均不会把后端内部状态常量当字典枚举（前端展示文案映射沿用现有文档状态映射方式）。

### 4.4 校对增量发布后的 `IndexDigest` 一致性

普通重跑走 `IndexDigest.ComputeIndexDigest`；校对增量发布跳过了 `IndexDocumentPreparer`，也必须算出一个与后续普通重跑口径一致的 `IndexDigest`，否则用户校对完再点「普通重跑」会因 digest 不匹配而走错分支（其实有校对时本来就不走预抽取短路，但 `document.IndexDigest` 落库值仍应保持语义统一）：

- 抽取完成后算 `machineDigest = IndexDigest.ComputeIndexDigest(stored.Content, knowledge, ocrMode, rag, parseInputs)`（其中 `machineDigest` 逻辑保留现有字段序列，`DigestSchemaVersion` 升 5 并把 `EffectiveProofreadHash` 作为第 5 个组成部分）。
- 将 `ComputeIndexDigest` 签名扩展为接收 `string effectiveProofreadHash`（或新增重载，旧重载删除、调用点全改——一步到位重构直接改签名，同步更新所有单测调用点），内部 `config` 匿名对象加 `EffectiveProofreadHash = effectiveProofreadHash`。
- 校对增量发布时，对源文件内容算 SHA256 需要读文件字节吗？**不需要**！基线快照表已存 `SourceSha256`（文件字节 SHA256）。为避免 `ComputeIndexDigest` 每次重算整个 PDF 文件字节哈希（文件本身就在内存读一次也可接受，但跳 OCR 通道追求轻量），把 `ComputeIndexDigest` 拆出核心哈希函数：`ComputeIndexDigestFromSha256(string contentSha256, AiKnowledgeBase knowledge, string ocrMode, AiRagOptions rag, DocumentParseInputs parseInputs, string effectiveProofreadHash)`，原 `ComputeIndexDigest(ReadOnlySpan<byte> content, ...)` 内部先算 content SHA256 再委托它。校对增量发布直接用快照的 `SourceSha256` + 当前库配置（从 DB 读最新 `knowledge` 与 `IOptions<AiRagOptions>`）计算 `effectiveProofreadHash = task.PayloadHash`（restore 时为 `"none"`）得到 `publishDigest`，存入任务表 `publish_digest` 列供发布落库使用。
- 注意：`effectiveProofreadHash` 定义为「**实际投入分块的人工校对后载荷指纹**」：
  - 纯机器文本索引（未应用校对或 restore 后）固定传 `"none"`；
  - 普通重跑合并了人工校对时，传合并结果的规范化哈希 `merged.PayloadHash`；
  - 校对增量发布应用人工载荷时，传 `Task.PayloadHash`（即该次 `PublishedLinesJson` 规范化序列化的 SHA256）。
  这样「同样文件 + 同样配置 + 同样人工校对内容」的普通重跑，与校对增量发布产出的 `IndexDigest` 完全相同，语义严格自洽。同时把 `DigestSchemaVersion = 5` 写进 `IndexDigest` 注释（注释内不写本 PRD 编号与 `§`）。

### 4.5 并发互斥矩阵

| 场景 A（进行中） | 场景 B（新发起） | 处理规则与最终结果 |
| --- | --- | --- |
| 首次索引 `Pending/Processing` | 用户尝试打开校对或发布校对 | `CanProofread = false`（无基线快照）；直接调 API 时校验文档存在快照或 `Status == Ready` 失败，返回中文业务提示「请等待文档首次索引完成后再校对」 |
| 校对草稿编辑中（文档 `Status = Ready`） | 用户/他人发起普通重跑 `Reprocess` | 普通重跑把文档置 `Pending` 并递增 `IndexGeneration`。正在编辑的校对草稿允许继续保存在草稿表（草稿不阻塞重跑），但「发布校对」在文档非 `Ready` 时拒绝并提示「文档正在重新索引，请完成后再发布」。若重跑完成时源文件 SHA256 未变且 `keepProofread=true`，重跑管线已自动合并了**已发布**的人工校对；未发布的草稿保留在草稿区并提示「机器识别已更新，草稿基于旧基线，请核对后决定是否发布」（重算 `baseline_hash` 后若草稿与基线差异可自动 LCS 合并到草稿则合并，MVP 简化：已发布载荷参与自动合并，未发布草稿若 `baseline_hash` 变化则把草稿标记 `stale` 并给出「基于新机器原文重建草稿但保留我改过的行」按钮，内部调用同一个 `ProofreadMergeService.Merge` 重算草稿行——算法复用，成本极低，体验极佳） |
| 校对任务 `pending`/`processing` | 用户再次点击「保存并发布」更新校对 | 命令事务内把旧 `pending` 任务置 `superseded`，插入新任务（更大 `Id`）。旧任务若正在跑，最终发布 CAS 校验「当前文档最新活跃校对任务 ID == 本任务 ID」失败而退出，不覆盖新任务结果。若旧任务已写好外部 Outbox，Outbox 发布分支同样校验任务 ID 是否最新有效，旧 Outbox 目标不会切换 `PublishedTargetId`（直接终态关闭旧 Outbox 并清理未发布分段行——Outbox 取消/失败清理可按现有 `CancelIndexCoreAsync` 思路或简单物理删该 target 分段） |
| 校对任务 `processing` / `vector_syncing` | 用户发起普通重跑 `Reprocess`（或批量重跑、全库重建） | `ReprocessAsync` 在事务内把该文档所有 `pending`/`processing` 状态的校对任务置 `superseded`（`vector_syncing` 的 Outbox 在校验时也会因文档 `Status != Ready` 或最新任务校验失败而作废），随后正常重跑。旧校对任务无法把已重跑文档覆盖回旧文本。重跑完成后按 §4.1 链路 A 决定是否合并已发布校对 |
| 两个用户同时编辑同一篇校对草稿 | 都提交按页保存（携带同一 `Version`） | 先提交者 CAS 成功并 `Version + 1`；后提交者 `WHERE version = oldVersion` 影响行数为 0，抛 `ConcurrencyConflictException`，前端弹冲突提示，绝不后写覆盖先写 |
| 用户编辑草稿的同时，另一用户执行「发布校对」 | 保存页草稿与发布并发 | 两者都要求传 `Version` 且都在更新 `AiKnowledgeOcrCorrection` 行时走 `Version` CAS：发布以**它读取并锁定的 `Version`** 对应的草稿固化为 `PublishedLinesJson`；若保存先到则发布基于新草稿，若发布先到则保存后 `Version` 前进但 `DraftLinesJson` 与 `PublishedLinesJson` 不等 → `proofreadStatus = 'draft'`（提示「发布后有新的草稿修改未生效」）。前端发布前先 flush 草稿拿到最新 `Version` 再调发布，正常单人操作不会撞车 |

---

## 5. 数据模型与表结构重构

### 5.1 通用映射与命名约束

- 三张新表实体均放 `backend/modules/AIKnowledge/Core/Domain/`，`public sealed class Xxx : AuditableEntity`（含 `Id`、`Version`、`CreateBy/CreateTime/UpdateBy/UpdateTime/CreateDept`）。
- 显式映射全部写在 `Core/Persistence/AiKnowledgeEntityMappings.cs`（新增三个 `builder.Entity<Xxx>()` 块），列名 snake_case、显式 `.Name(...)`、`.IsNullable(...)`、`.StringLength(...)`、`.Position(...)`，唯一索引与查询索引显式声明；主键 `Id` 非自增（`IsIdentity(false)`，由 `IIdGenerator` 赋值，与现有实体一致）。
- 不在数据库建跨表外键约束（与项目现有模块风格一致，删除一致性由应用层同事务清理保证）。
- JSON 序列化/反序列化统一 `JsonSerializer.Serialize(value, JsonDefaults.Web)` / `Deserialize`，严禁 `new JsonSerializerOptions(...)`。所有 JSON 载荷用 `System.Text.Json` 源生成上下文还是直接 `JsonDefaults.Web`？模块现有 JSON 处理用 `JsonDefaults.Web`（如 `AiKnowledgeMediaRefBinder` 第 6 行引用），直接沿用 `JsonDefaults.Web`。`long` ID 在实体与内部 record 用 `long`；对外 HTTP DTO 沿用 `AiKnowledgeDocumentVo` 的 `public long Id` 写法（由全局 `MudAdminJsonOptions` 统一把 `long` 序列化为字符串，禁止单独用实验性 `JsonNumberHandling` 配置）。

### 5.2 表 1：`ai_knowledge_ocr_snapshot`（机器抽取基线快照）

一篇文档一行（`document_id` 唯一）。每次真实跑完抽取与后处理（非 `ReusableChunks` 复用分支）后由索引完成链路覆盖写入。

| 列名 | C# 属性 | 类型/长度 | 可空 | Position | 说明 |
| --- | --- | --- | --- | --- | --- |
| `id` | `Id` | bigint | 否 | 1 | 主键，`IIdGenerator` |
| `document_id` | `DocumentId` | bigint | 否 | 2 | 所属文档 ID（唯一索引 `uk_ai_ocr_snapshot_doc`） |
| `knowledge_id` | `KnowledgeId` | bigint | 否 | 3 | 所属知识库 ID（普通索引 `idx_ai_ocr_snapshot_knowledge`） |
| `source_oss_id` | `SourceOssId` | bigint | 否 | 4 | 抽取时源文件 OSS ID |
| `source_sha256` | `SourceSha256` | varchar(64) | 否 | 5 | 抽取时文件字节 SHA256（判断源文件是否变化的唯一依据） |
| `parse_profile` | `ParseProfile` | varchar(16) | 否 | 6 | 实际生效解析档（如 `local`） |
| `ocr_mode` | `OcrMode` | varchar(16) | 否 | 7 | 抽取 OCR 档位（`Basic`/`Enhanced`/`Vision`） |
| `extraction_version` | `ExtractionVersion` | int | 否 | 8 | `DocumentExtractionPipeline.Version`（当前 4） |
| `ocr_profile_digest` | `OcrProfileDigest` | varchar(128) | 是 | 9 | 抽取诊断 `Diagnostics.OcrProfileDigest`（OCR 模型/限额指纹） |
| `page_count` | `PageCount` | int | 否 | 10 | PDF 总页数（含无文本页，上限取 `limits.MaxPdfPages` 口径） |
| `line_count` | `LineCount` | int | 否 | 11 | 基线可编辑行总数（冗余便于统计与容量校验） |
| `baseline_hash` | `BaselineHash` | varchar(64) | 否 | 12 | 对规范化后 `pages_json + groups_json` 计算的 SHA256 |
| `pages_json` | `PagesJson` | long text（`.StringLength(-1)`） | 否 | 13 | 页几何数组 JSON：`[{page, width, height}]`（width/height 为显示 pt） |
| `groups_json` | `GroupsJson` | long text（`.StringLength(-1)`） | 否 | 14 | 基线 Section 组与组内行 JSON（结构见下） |
| `media_refs_json` | `MediaRefsJson` | long text（`.StringLength(-1)`） | 是 | 15 | 抽取阶段产出的 `List<DocumentMediaRef>` JSON（含已落 OSS 的 `ThumbnailOssId`），供跳 OCR 重放时重映射区间 |
| `section_props_json` | `SectionPropsJson` | long text（`.StringLength(-1)`） | 是 | 16 | 跳 OCR 重建非文本属性所需的基线 Section 元数据与只读内容（含未解锁表格 `Html`、占位 Section 元数据、视觉转录标记、不可读页插入锚点等，见下） |
| `version` | `Version` | int | 否 | 17 | 乐观锁 |
| 审计列 | `CreateDept/CreateBy/CreateTime/UpdateBy/UpdateTime` | — | 按基类 | 18~22 | 沿用 `AiKnowledgeChunk` 审计列映射 |

**为什么拆 `groups_json` 与 `section_props_json`**：
`groups_json` 面向编辑器与合并算法（精简、只含行编辑需要的字段），避免每次编辑器打开都序列化大段 `Html`；`section_props_json` 面向 `ProofreadTextAssembler` 重建完整 `DocumentSection`（保存每个基线 Section 的 `Text`（原始）、`Html`、`Kind`、`Heading`、`HeadingLevel`、`Page`、`Top`、`Left`、`Confidence`、`RegionLabel`、`SemanticDescription` 等不含二进制字节的字段——`DocumentSection` 中的 `Media`（PNG 字节）已被抽取阶段转成 `media_refs_json` 中的 `ThumbnailOssId`/`SourceOssId`，重建时 `Media` 传 `null`，因为媒体引用绑定走的是 `MediaRefs` 而非重新抽图，`AiKnowledgeMediaRefBinder.Apply` 只读 `DocumentMediaRef` 不读 `Section.Media`）。

`groups_json` 元素契约（C# record `AiKnowledgeOcrBaselineGroup`）：

```text
groupIndex      : int      // 对应基线 Section 在 Sections 列表中的下标（0..N-1）
page            : int?     // 页码（PDF 页 Section 恒有值；附件追加 Section 无页码或另标记）
sourceKind      : string   // "ocr" | "textLayer" | "vision"（根据该行 Score 非空/OcrPages 归属/视觉转录标记判断）
sectionKind     : string   // DocumentSectionKind 枚举名或字符串值（与 DocumentSection.Kind 一致）
hasTableHtml    : bool     // 是否带结构化表格 Html（前端据此显示「转为可编辑文本行」）
locked          : bool     // 是否不可编辑（空占位 Section 或纯附件追加 Section）
anchorTop       : double?  // 组首行显示 pt Top（补录行排序与前端排序参考）
lines           : [ { lineId: string ("g{groupIndex}l{seq}"), text: string,
                      left: double?, top: double?, right: double?, bottom: double?, score: double? } ]
```

### 5.3 表 2：`ai_knowledge_ocr_correction`（人工校对稿）

一篇文档一行（`document_id` 唯一），同时保存草稿与已发布两份行结果载荷。

| 列名 | C# 属性 | 类型/长度 | 可空 | 说明 |
| --- | --- | --- | --- | --- |
| `id` | `Id` | bigint | 否 | 主键 |
| `document_id` | `DocumentId` | bigint | 否 | 文档 ID（唯一索引 `uk_ai_ocr_correction_doc`） |
| `knowledge_id` | `KnowledgeId` | bigint | 否 | 知识库 ID |
| `snapshot_id` | `SnapshotId` | bigint | 否 | 草稿/发布载荷当前对齐的基线快照 ID |
| `baseline_hash` | `BaselineHash` | varchar(64) | 否 | 草稿所基于的基线哈希（普通重跑后若机器基线变了，可据此判断草稿需合并刷新） |
| `source_sha256` | `SourceSha256` | varchar(64) | 否 | 编辑时源文件 SHA256（与当前快照不一致时禁止发布） |
| `is_active` | `IsActive` | bool | 否 | 是否启用人工校对参与索引（发布后置 `true`；「恢复机器原文」或重跑放弃校对时置 `false`） |
| `draft_json` | `DraftJson` | long text | 否 | 草稿行结果 JSON：结构为页载荷列表 `[{ page: int, orderChanged: bool, lines: [ProofreadDraftLine] }]`（包含所有页？——**只存被人工改过或补录/剔除过的差异页**！未修改页不存，读取草稿时以基线快照该页行初始化，合并时已发布载荷同样只存差异页。300 页文档只改 5 页时，JSON 只有几十 KB，读写飞快！**采用稀疏差异页存储**） |
| `published_json` | `PublishedJson` | long text | 是 | 最近一次发布的差异页载荷（结构同 `draft_json`），首次发布前为 `NULL` |
| `published_hash` | `PublishedHash` | varchar(64) | 是 | `published_json` 规范化序列化的 SHA256（用作 `effectiveProofreadHash` 与 `proofread_applied_hash`） |
| `reviewed_pages` | `ReviewedPages` | varchar(1024) | 是 | 用户手动点「标记本页已校对」的页码集合（逗号分隔升序，复用 `MaxPageListLength` 1024 常量，最多存前若干页或复用上限校验，与 `LowConfidencePages` 格式一致） |
| `version` | `Version` | int | 否 | 乐观锁（每次草稿保存、丢弃、发布、合并刷新均递增） |
| 审计列 | — | — | — | `AuditableEntity` 标准列 |

**稀疏差异页的规范化规则（保证 `published_hash` 稳定）**：
- 只有当一个页的差异行结果与机器基线按该页行规则组装出的文本**不完全相同**（文本不同、行序不同或存在人工新增行），该页才写入 `draft_json`/`published_json`；用户把某页改回与机器原文一字不差且顺序一致时，后端自动把该页从稀疏差异页列表中移除！
- 这样「重置本页」就是把该页从 `draft_json` 移除；全篇恢复基线后 `draft_json` 为 `[]`，`published_json` 为 `[]` 时 `published_hash` 固定为空对象数组哈希（或直接用 `"none"` 语义，统一 `NormalizeEmpty = "none"`），保证 hash 比较等价于内容比较。
- `proofread_status` 计算（文档冗余列）：
  - `!is_active` 且 `draft_json` 为空 → `'none'`
  - `!is_active` 且 `draft_json` 非空 → `'draft'`（仅有草稿/草稿未发布）
  - `is_active` 且 `draft_json` 规范化字符串 == `published_json` 规范化字符串 → `'active'`
  - `is_active` 且草稿与已发布不等 → `'draft'`（表示「已发布生效中，但有未发布新草稿」，前端标签「有未发布校对修改」）

### 5.4 表 3：`ai_knowledge_ocr_publish_task`（非阻断校对发布任务）

| 列名 | C# 属性 | 类型/长度 | 可空 | 说明 |
| --- | --- | --- | --- | --- |
| `id` | `Id` | bigint | 否 | 主键（雪花 ID 单调递增趋势，可直接用 `Id` 大小判断新旧任务！校验最新任务即查 `document_id` 下 `MAX(id)` 且状态未被 supersede） |
| `document_id` | `DocumentId` | bigint | 否 | 文档 ID（索引 `(document_id, id desc)` 或 `(document_id, status)`） |
| `knowledge_id` | `KnowledgeId` | bigint | 否 | 知识库 ID |
| `correction_id` | `CorrectionId` | bigint | 否 | 来源校对稿 ID |
| `correction_version` | `CorrectionVersion` | int | 否 | 触发发布时的校对稿 `Version` |
| `mode` | `Mode` | varchar(16) | 否 | `"correction"`（应用人工校对）/ `"restore"`（恢复机器原文） |
| `status` | `Status` | varchar(24) | 否 | `pending` / `processing` / `vector_syncing` / `succeeded` / `failed` / `superseded`（索引 `(status, update_time)` 供兜底扫描） |
| `payload_hash` | `PayloadHash` | varchar(64) | 否 | 本次投入分块的人工载荷哈希（restore 模式为 `"none"`） |
| `publish_digest` | `PublishDigest` | varchar(64) | 是 | Runner 在准备发布阶段算好的最终 `IndexDigest`（外部向量 Outbox 发布事务落库时直接写入文档，无需读文件重算） |
| `base_target_id` | `BaseTargetId` | bigint | 是 | 任务开始执行时读到的 `document.PublishedTargetId`（非阻断切换 CAS 基准） |
| `target_generation` | `TargetGeneration` | int | 否 | 本次计划产出的新代次 `targetGeneration` |
| `source_sha256` | `SourceSha256` | varchar(64) | 否 | 任务执行时依据的源文件 SHA256 |
| `attempts` | `Attempts` | int | 否 | 执行尝试次数（每次 Claim +1） |
| `max_attempts` | `MaxAttempts` | int | 否 | 最大尝试次数（默认 3，对齐文档索引最大重试语义） |
| `lease_until` | `LeaseUntil` | DateTime? | 是 | UTC 租约到期时间（`TimeProvider.GetUtcNow()` 计算，禁 `DateTime.Now`） |
| `last_run_id` | `LastRunId` | varchar(64) | 是 | 本次运行 GUID（无连字符 32 位），续租与完成校验 |
| `last_error` | `LastError` | varchar(2000) | 是 | 最近失败原因（截断至 `AiKnowledgeDocument.MaxErrorLength`） |
| `version` | `Version` | int | 否 | 乐观锁 |
| 审计列 | — | — | — | 标准审计列（`UpdateTime` 用于判断滞留任务） |

### 5.5 `ai_knowledge_document` 扩展列（Position 46~49）

| 列名 | C# 属性 | 类型/长度 | 可空 | Position | 默认值与说明 |
| --- | --- | --- | --- | --- | --- |
| `proofread_status` | `ProofreadStatus` | varchar(16) | 否 | 46 | 默认 `'none'`；`none` / `draft` / `active` |
| `proofread_sync_status` | `ProofreadSyncStatus` | varchar(16) | 否 | 47 | 默认 `'idle'`；`idle` / `pending` / `processing` / `syncing` / `failed` |
| `proofread_sync_error` | `ProofreadSyncError` | varchar(2000) | 是 | 48 | 默认 `NULL`；最近一次校对发布失败原因 |
| `proofread_applied_hash` | `ProofreadAppliedHash` | varchar(64) | 是 | 49 | 默认 `NULL`；当前已发布索引所应用的人工载荷哈希，`NULL` 表示当前索引为纯机器文本 |

在 `AiKnowledgeDocument` 实体上新增领域行为方法（禁止外部到处裸 set 字符串，字段 setter 保持模块现有风格但状态跃迁走方法）：

- `RequestProofreadSync(DateTime nowUtc)`：前置校验 `Status == AiKnowledgeDocumentStatus.Ready`（否则抛 `DomainException("只有已就绪的文档可以发布 OCR 校对更新")`）；置 `ProofreadSyncStatus = "pending"`、`ProofreadSyncError = null`，更新 `UpdateTime`（若 `TimeProvider` 由 Store 传 `nowUtc` 入参，方法签名带 `nowUtc` 与 `Reprocess(DateTime nowUtc, ...)` 保持一致）。
- `MarkProofreadSyncing(DateTime nowUtc)`：`processing`/`pending` → `syncing`（外部向量已写 Outbox 待切）。
- `CompleteProofreadSync(bool isActive, string? payloadHash, string? statusAfter, string? digest, long publishedTargetId, int generation, int chunkCount, DateTime nowUtc)`：供内置向量或外部向量 Outbox 切换事务调用（更新 `PublishedTargetId`、`IndexGeneration`、`ChunkCount`、`IndexDigest`、`proofread_applied_hash`、`proofread_status`、`proofread_sync_status = "idle"`、`proofread_sync_error = null`、`IndexedAt` 是否更新？**更新 `IndexedAt`** 表示最新内容生效时间，前端有更新感知），全程不改 `Status`（保持 `Ready`）。
- `FailProofreadSync(string errorMessage, DateTime nowUtc)`：仅当 `Status == Ready` 时写 `ProofreadSyncStatus = "failed"` 与截断错误，绝不动 `Status`、`PublishedTargetId`、`LastError`（避免主索引状态被误标失败）。
- `ResetProofreadState(DateTime nowUtc)`：普通重跑 `Reprocess` 内部或被重跑放弃校对时调用，重置校对同步态与冗余标记；若源文件变化或 `keepProofread == false` 由命令层同步删除/重置校对稿表行。

### 5.6 `ai_knowledge_vector_outbox` 扩展列

| 列名 | C# 属性 | 类型/长度 | 可空 | 说明 |
| --- | --- | --- | --- | --- |
| `publish_mode` | `PublishMode` | varchar(16) | 否 | 默认 `'index'`（`AiKnowledgeVectorPublishMode.Index`）/ `'proofread'`（`.Proofread`） |
| `proofread_task_id` | `ProofreadTaskId` | bigint | 是 | `publish_mode = 'proofread'` 时关联的任务 ID |

映射 `Position` 取该实体当前最大 `Position` 之后顺延（实施时以 `AiKnowledgeEntityMappings.cs` 中 `AiKnowledgeVectorOutbox` 段实际最大值为准）。`PublishVectorOutboxAsync` 中所有普通查询/清理逻辑（如 `CreateUnpublishedDeleteTombstonesAsync`）对 `proofread` 模式目标同样适用，无需改动。

### 5.7 领域事件与 Outbox / 删除联动

- 新增领域事件 `AiKnowledgeOcrProofreadRequestedEvent(long TaskId)`（放 `Core/Events/AiKnowledgeOcrProofreadRequestedEvent.cs`，继承 `DomainEvent` 并实现 `IIntegrationEvent`，与 `AiKnowledgeIndexRequestedEvent` 完全同形）与通知 Handler `AiKnowledgeOcrProofreadRequestHandler`（写进程内 `AiKnowledgeOcrProofreadRequestChannel`）。该事件满足「每个领域事件必须有消费者」门禁，且消费天然幂等（重复入队只会在 Runner 的 `ClaimAsync` CAS 上多返回一次 `false`）。
- `AiKnowledgeDocument` 保存后的事件标记沿用模块现有 `AggregateEvents.MarkSaved` 或 `IAiKnowledgeDocumentStore` 现有领域事件发布机制（在 `AiKnowledgeDocumentStore` / 新 Store 实现中照抄相邻代码，保证 Outbox/Inbox 管道正常收集事件）。
- 文档删除命令/Store `DeleteDocumentAsync` 在同一事务内删除该文档的快照、校对稿、发布任务行（以及已被取代但仍残留的未发布新 target 分段行——现有分段清理按文档删除已处理分段，检查是否有按 `DocumentId` 无条件删全部分段的逻辑，补齐保证子表不残留）。

---

## 6. 核心算法设计

### 6.1 抽取侧行快照导出与坐标统一（`MudAdmin.Documents`）

#### 6.1.1 契约新增

在 `MudAdmin.Api.Contracts/Documents` 新增轻量契约文件（或放入 `DocumentTextContracts.cs` 尾部）：

```csharp
/// <summary>单页几何（显示 pt 尺寸，左上角原点）。</summary>
public sealed record DocumentPageGeometry(int Page, double Width, double Height);

/// <summary>用于人工校对导出的单行文本与显示 pt 框（Score 为字符识别置信度，文字层或视觉转录为 null）。</summary>
public sealed record DocumentLineBox(string Text, double? Left, double? Top, double? Right, double? Bottom, double? Score);

/// <summary>一个基线 Section 的行明细；GroupIndex 与 DocumentTextResult.Sections 下标一一对应。</summary>
public sealed record DocumentSectionLineGroup(int GroupIndex, int? Page, IReadOnlyList<DocumentLineBox> Lines);

/// <summary>校对基线原始材料（仅本地 PDF 抽取产出；外部解析档或纯非结构化文本为 null/空）。</summary>
public sealed record DocumentLineSnapshot(
    int PageCount,
    IReadOnlyList<DocumentPageGeometry> Pages,
    IReadOnlyList<DocumentSectionLineGroup> SectionGroups);
```

在 `DocumentTextResult` 类内追加（不影响现有位置参数）：

```csharp
/// <summary>页级行明细快照（仅本地 PDF 抽取填充，供知识库 OCR 人工校对基线使用）。</summary>
public DocumentLineSnapshot? LineSnapshot { get; init; }
```

#### 6.1.2 在 PDF 组装链路中采集行明细

- `TextSpan` 自带 `Text, Left, Top, Right, Bottom, Score`（显示 pt，归一化页坐标系），目前区域装配在 `RegionAssemblyContext` 持有 `Spans`（全部行片段）、`Normalized`（页面归一化信息）、`PageNumber`。
- 难点：一个 `DocumentSection` 是由若干 `TextSpan` 拼出来的，如何知道哪些 `TextSpan` 属于哪个 `Sections[i]`？
  - 方案（不改 `SectionOrderEmitter` 核心拼装逻辑，低侵入且精确，已实现）：`RegionAssemblyDraft` 持有与 `Sections` 同序的平行片段池 `SectionSpanGroups`，由唯一入口 `Add(DocumentSection section, IReadOnlyList<TextSpan>? spans)` 一次写入两个列表（无片段写空列表）；页级处理完成时经 `PdfSectionLines.Attach` 把片段池转成显示 pt 行框并挂到 `PdfPageOutcome.Lines`（`PdfPageLineData(Geometry, SectionLines)`）。
  - 查看现有 `SectionOrderEmitter.Emit(ctx, draft)`：它把各区域 spans 拼成 `draft.Sections` 并决定最终 Section 顺序。最小侵入做法：在 `PdfPageOutcome` 组装完成返回前，用**「构造式游标对齐」**反查归属——不，行拼接可能带空格/换行符处理。最稳妥的做法是**在产出每个 `DocumentSection` 的源头顺手把对应 spans 收集进平行列表**：
    - `TableSectionAssembler.Build`：表格区域对应 `SpansInRegion` 得到的行 spans（表格行列表，供表格解锁转文本用）。
    - `SealSectionAssembler.Build` / `SectionOrderEmitter.Emit`：在产出 `section` 的同一位置调用 `draft.Add(section, sourceSpansForThatSection)`，由 `Add` 维护两列表同步。
    - 强不变量 `SectionSpanGroups.Count == Sections.Count` 由 `Add` 单一入口保证，并在单元测试中断言；对 `AssembleWithoutLayout`（无版面整页单段），片段池即按阅读顺序排序后的 `ctx.Spans` 单元素列表。
  - 对文本层页（`TextSource == TextLayer`）：若页面没有触发 OCR， spans 来自 PDF 文字层 `TextSpan`（Score 为 null）。本方案只对「含 OCR 页或不可读页的 PDF」生成知识库校对快照；在这些页面里混排的文字层行也一并导出（Score 为 null），保证用户在原页图上看到的框覆盖所有可见文字行。
- **坐标逆映射到显示 pt**：
  - 若 `normalized == null || normalized.OrientationDegrees == 0`：行框 `Left/Top/Right/Bottom` 直接作为显示 pt 输出。
  - 若 `OrientationDegrees != 0`（页面经过旋转归一化）：复用 `normalized.ToSourceBounds(left, top, right, bottom)`（内部对四角变换后取 min/max 外接矩形）逆映射回源 PDF 显示 pt，再经 `PdfSectionLines.Clamp` 钳制在 `[0, pageWidth] × [0, pageHeight]` 边界内；该换算在页级装配时一次性完成，跨页合并不再动坐标。
  - 页显示宽高写入 `DocumentPageGeometry(Page, PageWidth, PageHeight)`：与 `IDocumentPageRenderer` 返回的 `PageWidth/PageHeight`（已按 `/Rotate` 处理）一致。实施时用旋转页（如 `/Rotate = 90` 的扫描 PDF）做单元测试验证「行框中心点落在渲染图像素对应位置上」。
- **汇总到 `DocumentTextResult`（含跨页合并同步，F5 修正）**：跨页表格/断词段落合并发生在 `MudAdmin.Documents` 程序集内的 `PdfOutcomeMerger`（对归并后的 sections 调 `CrossPageSectionMerger.Merge`），因此**行组必须作为平行结构在 `CrossPageSectionMerger` 内随 Section 一起合并**：实现为 `Merge(List<DocumentSection> sections, List<IReadOnlyList<DocumentLineBox>>? lineGroups)`，返回 `CrossPageMergeResult(Sections, LineGroups)`；合并前用 `PdfSectionLines.Align` 按段数补齐缺失组，标记 `removed[i]` 时用 `PdfSectionLines.Absorb` 把被吸收段的行**保序追加**进保留组（仅追加，不重排、不改坐标），最终 `LineGroups.Count == Sections.Count`。`GroupIndex` 与 `Page` 不再由各页自行编号，统一由 `PdfSectionLines.BuildSnapshot(sections, pages, lineGroups)` 在最终构建时按合并后下标赋值。Core 侧只做「快照 JSON → 基线 `DocumentSection` 列表 + 行组」的反序列化，不做任何归属反推。同时把不可读页（没有任何 Section 产出的页）在 `DocumentLineSnapshot.Pages` 里完整列出页码与几何，前端按 `Page` 查该页所有 `SectionGroups` 的行；当页没有任何组时前端从空列表开始补录（`page` 由当前页码决定，后端新增人工组归属到对应 `Page` 并按页码序插入新 `Section`）。

> 快照 JSON 中的组主键用 `(groupIndex)`，后端为每个组行分配稳定 `lineId = $"g{groupIndex}l{index}"`（仅在单次快照内唯一即可，跨快照对齐靠 LCS，不依赖 `lineId` 跨版本不变）。行组与 Section 下标的对应关系由 `MudAdmin.Documents` 组装链路（含 `CrossPageSectionMerger` 同步合并）在产出 `DocumentLineSnapshot` 时一次性保证；Core 侧 `AiKnowledgeOcrBaselineBuilder` 只负责把 `LineSnapshot` 连同基线 `Sections` 属性、媒体引用锚点等固化为快照表 JSON，不再做归属计算。

### 6.2 `ProofreadTextAssembler`（按人工行结果重建 `DocumentTextResult`）

职责：输入「基线快照（`section_props_json` 反序列化的基线 `DocumentSection` 列表 + 基线行组）+ 稀疏差异页人工行载荷 + 基线 `MediaRefs` + 文档 `OcrPages`/`UnreadablePages`」，输出新的 `DocumentTextResult`（供 `IndexChunkBuilder.ChunkForIndex`）与新的 `List<DocumentMediaRef>`。

纯函数算法（逐步可测）：

1. **展开全篇组列表（有序 `EffectiveGroup`）**：按页码升序（同页内按 `groupIndex` 升序；纯人工补录组排在对应页已有组之后，保持插入顺序）：
   - 对页码 `p`：先放快照中 `Page == p` 的所有基线组；再放 `draftPayload` 中 `Page == p` 的人工补录行（补录行如何归组？**把同一页的人工补录行按用户在编辑器中的相对位置插入到指定基线组之间**更自然——实现方式：草稿页载荷中的 `lines` 是该页所有可编辑组的展平序列？不，跨组顺序在 MVP 右栏是「按组分区展示行」还是「全页行扁平展示」？
     - 回看 §3.2 原型：右栏显示 `#1 第5章...`、`#2 A...` 是**当前页扁平按阅读顺序排列的行列表**，不强调基线 Section 边界。若按扁平行列表编辑，用户在一组内部合并/改文本后，如何映射回 `Section`？
     - **设计简化（强烈推荐，最贴合 D4 用户心智）**：右栏扁平展示当前页所有可编辑行（按阅读顺序排），每行记录 `originGroupIndex`（它最初属于哪个基线组；补录行 `originGroupIndex = null`，可选记录 `insertBeforeLineId` 或干脆按其所在位置落在相邻行的组内）。
     - 重建时按「相邻行且 `originGroupIndex` 相同」切分为连续段，**每个连续段产出一个新 `DocumentSection`**（即允许一个基线组因中间插入了另一组的行而分裂成多个 `DocumentSection`）！
     - 这样 100% 支持「扁平行编辑 + 补录插在任何两行之间」，重建规则只有一句话：**把当前页最终行序列按 `originGroupIndex` 连续分段，每段生成一个 `DocumentSection`；`originGroupIndex == null` 的连续补录行合并为一个 `DocumentSection`（`Kind = Body`）**。属性来源：若段来自 `groupIndex = g`，从基线 `Sections[g]` 拷贝 `Kind`、`Heading`（`Kind==Title` 时改为段首行文本）、`HeadingLevel`、`Page`、`RegionLabel`、`Confidence`（按行 `score` 加权或保留原值），`Top/Left` 取段首行非空框坐标，`Html`：当该基线组原本 `hasTableHtml == true` 且未被解锁转文本时组为锁定只读不会进入扁平可编辑行 → 锁定的表格 Section 与占位 Section 作为「固定锚点块」按原基线位置保留（在扁平序列中它们的位置用 `lockedSections` 锚点表定位：记录每个锁定 Section 原本在第几个可编辑组之后，重建时按组序把锁定 Section 原样插回对应位置；若可编辑组全被剔除，锁定 Section 仍按基线相对顺序保留在对应页槽位）！
     - 梳理后算法非常干净：
       a. 基线页内槽位 = 按基线顺序排列的槽位列表：普通可编辑组 `G0, G1...` 与锁定 Section `L0, L1...` 按原 `Sections` 下标交错排列。
       b. 重建页输出 = 遍历基线页内槽位：遇到锁定 Section 槽位 → 原样输出基线 `Sections[L]`（不读草稿差异，若页载荷存在也不改它）；遇到普通组槽位 `G` → 取该页草稿 `lines` 中 `originGroupIndex == G` 的所有行（保持草稿中的相对顺序！即用户在扁平列表里把 G 的某行拖到另一组中间时，它仍在 G 的序列位置输出——**等等，用户在扁平列表上移一行越过组边界时，希望的是文本顺序真的变**！若按组聚合输出会把移过界的那行又拉回 G 内部位置，违背用户顺序操作直觉）。
       c. **消除这个矛盾的最终规则**：既然锁定 Section（表格未解锁、空占位）占比很少，前端右栏直接把「锁定 Section 的展示内容」也作为一条特殊的锁定卡片插在扁平行列表里（锁定卡片不可改文本/不可剔除/可前后移动吗？表格卡片允许上下移动位置也行——重建时它就是一段带 `Html` 的输出块）。于是当前页草稿直接存**一个有序数组 `items`**，元素两种类型：
          - `type: "line"`（可编辑行：`originLineIds`、`text`、`box`、`originGroupIndex`、`modified`）
          - `type: "lockedSection"`（锁定块：`groupIndex` 指向基线锁定组，无行文本编辑）
          重建时**严格按 `items` 数组顺序遍历**，连续且 `originGroupIndex` 相同（或同为人工补录且相邻）的 `line` 合并为一个 `DocumentSection` 输出；遇到 `lockedSection` 输出基线原 `DocumentSection`。若用户在扁平列表中把 A 组一行移到 B 组两行中间，顺序变为 `[B1, A1, B2]` → 输出 3 个 Section（B 段、A 段、B 段），`fullText` 与视觉顺序完全一致，绝不违背用户操作！
   - **最终定稿采用 `items` 有序数组模型（`line` + `lockedSection` 混合列表）**。它统一了不可读页补录（基线无组，页草稿 `items` 初始为空，用户补录产生纯 `line` 序列，按顺序插到该页基线槽位之后）、跨组移动保序、锁定表格/占位块原样保留、按连续组聚合减少碎片 Section。模型一句话说得清，测试用例也好写。
2. 各 `DocumentSection` 生成规则：
   - 段落首行非空 `box` 的 `top`/`left` 赋给 `Top`/`Left`（缺框则为 null，沿用基线值）；`Page` 为该页页码（视觉转录组/附件组保留原 Page）。
   - 段内行文本 `string.Join("\n", lines.Select(l => l.text.Trim()).Where(t => t.Length > 0))`；若段内全部行为空则不产该 Section（校验器已拒绝空文本行，此处双保险）。
   - `Kind == Title` 时段 `Heading` 设为段 `Text` 的首行，且遵守 FR-9.10 标题护栏长度上限？若用户故意输入长标题导致误判为非标题——直接保留 `Kind = Title` 但 `Heading` 仅在符合长度（如 ≤64 字符）时写入，否则 `Heading` 沿用原值或 null，避免超长标题进 `PrefixText` 污染坐标。细节：复用抽取侧标题护栏纯函数（若可访问）或简单按 `HeadingLevel` 与原文本长度限制（如 `Heading` 长度 ≤ 200 字符截断/回退 null）。
3. **拼接 `fullText`**：`var fullText = string.Join("\n", sections.Select(s => s.Text));` —— 严格满足 `SectionRegions` 构造式契约（含空 Section 时长度也精确：`SectionRegions` 对空 `Text` 累加 `0 + 1`，`string.Join("\n", ...)` 也在空元素间产生 1 个 `\n`，长度恒相等！）。
4. **构造 `DocumentTextResult`**：`new DocumentTextResult(fullText, false, null) { Sections = sections, OcrPages = 原OcrPages（或按快照 sourceKind 重算，保留原文档 OcrPages 即可，因为校对只改文本不改哪些页用了 OCR 的事实）, UnreadablePages = 重新计算：原本不可读页若在本次校对后产出了非空文本，则从 `UnreadablePages` 中移除并更新文档提示！（加分项：手工补录了不可读页文字后，该页不再属于未读出页，`EnhanceNote` 中旧的「第 X 页未能识别文字」提示应刷新，避免误导——在快照中记录哪些不可读页已被人工填补，重建时算出新 `UnreadablePages` 并清理 `Note` 中的对应页码提示或重写 Note）, OcrFailureKind = None }`。
5. **`DocumentMediaRef` 区间重映射**：
   - 快照 `media_refs_json` 存了抽取后的 `List<DocumentMediaRef>`，每条带原 `StartPosition/EndPosition/AnchorText` 与 `Page`。
   - 在基线快照生成时（此时 `fullText` 与 `Sections` 未改），把每条 `mediaRef` 关联到它所在的基线 Section 下标（`SectionRegions.Build` 求区间包含关系）及 Section 内相对偏移 `relStart = ref.StartPosition - region.Start`、`relLength = ref.EndPosition - ref.StartPosition`，存为快照内部结构 `mediaAnchors`（或直接从 `AnchorText` 重新定位）。
   - 重建时，若对应基线组产出了一个或多个新 Section（取第一个非空新 Section 或按文本包含关系）：在新 Section `Text` 中用 `IndexOf(AnchorText, StringComparison.Ordinal)` 定位锚点原文；找到则新绝对 `Start = newSectionStart + idx`、`End = Start + AnchorText.Length`；找不到（用户删掉了图片锚点行）则退化为定位到该新 Section 起点（`Start = newSectionStart`、`End = Math.Min(newSectionEnd, newSectionStart + Math.Max(1, relLength))`，确保 `End > Start` 满足 `AiKnowledgeMediaRefBinder` 第 27 行 `EndPosition > StartPosition` 过滤）；若该组已无任何非空新 Section（用户整组剔除），则丢弃这条 `mediaRef`。更新后的 `List<DocumentMediaRef>` 传给 `AiKnowledgeMediaRefBinder.Apply`。
6. **长度与容量护栏**：重建出的 `fullText.Length` 不得超过 `limits.MaxDocumentChars`（复用 `AiKnowledgeIndexingPipeline` 现有 `MaxDocumentChars` 校验口径），超过则任务失败并提示「校对后文本超过知识库索引字符上限，请减少补录内容」。

### 6.3 `ProofreadMergeService`（重跑保留人工校对的 LCS 三方合并）

输入：
- `baseLines`：旧基线快照某页的行序列（含 `lineId`、`text`、`box`）；
- `publishedItems`：人工已发布载荷中该页的有序 `items`（含 `line` 的 `originLineIds`/`text`/`modified` 与 `lockedSection`）；
- `theirsLines`：新机器基线快照同页的行序列。

输出：该页合并后的新 `items`（可直接作为新草稿与已发布载荷，保持人工行与新行框对齐）与统计 `{ orphanEditCount }`。

步骤（按页独立执行，不跨页合并）：

1. **LCS 对齐 `baseLines` 与 `theirsLines`**：得到有序匹配对集合 `Map`（`baseLineId -> theirsLineId`）。相似度判定：
   - 完全相等权重 2；
   - 文本相似度高（如 Levenshtein 相似度 ≥ 0.6）权重 1（用于机器识别把某行改好了一点字的情况，避免旧行匹配不上新行）；
   - 不同页或几何框纵向中心距离过远（如相差 > 一行半高度且位置明显不对应）不匹配；
   - 用动态规划求最大权重公共子序列（页内行数一般 < 200，`200 × 200 = 4 万` 次计算，毫秒级；防御上限单页行数 ≤ 1000，超限时退化为纯精确文本哈希对齐）。
2. **把基线行按人工 `publishedItems` 分组为“人工编辑块”**：
   - 遍历 `publishedItems`：
     - 连续出现的 `line` 若它们的 `originLineIds` 互不重叠、均 `modified == false` 且相对顺序与 `baseLines` 一致（即用户没动过这几行）→ 归为「未改机器流片段」；
     - 单行 `modified == true` 或多行共享合并（一个 `line` 有多个 `originLineIds`）→ 每行自身构成一个「人工替换块」，锚定到其 `originLineIds` 覆盖的基线行区间；
     - `originLineIds` 为空（纯人工补录）→ 一个「人工插入块」，锚定到它在 `publishedItems` 中前一个非空 `originLineIds` 的基线行（若前面没有则锚定到后一个基线行的前方位置）；
     - 被剔除的基线行集合 `removedBaseIds = 基线可编辑行全集 − 所有人工 line 的 originLineIds 并集` → 每个连续剔除段构成一个「人工剔除块」（锚定到被剔除的首行 `lineId`）。
     - `lockedSection` 元素：保留其相对位置（锚定到相邻基线组/行位置），新基线若有对应锁定 Section 则替换为**新机器基线产出的锁定 Section**（若机器重跑后该表格仍在原位置附近；若新基线已不存在该锁定组，则跳过丢弃——机器版面已变化，旧 HTML 强插会错位）。
3. **在新机器行序列 `theirsLines` 上重放**：
   - 遍历 `theirsLines` 并消费合并指令：
     - 对某个「人工替换块」：其 `originLineIds` 在 `Map` 中映射到的 `theirs` 行集合记为 `T`（去重保序）。若 `T` 非空：当遍历指针到达 `T` 的第一行时，输出人工行文本（**`box` 取 `T` 中各行框的并集**，`score` 用人工文本对应的原人工 score 或空，`originLineIds` 更新为 `T` 对应的**新基线 `lineId`**！这一步很重要：更新 `originLineIds` 为新基线 ID，使下次再重跑时能继续稳定锚定！）；并跳过/吞掉后续所有属于 `T` 的 `theirs` 行。若 `T` 为空（旧行在新机器结果中消失）：在推算的最近邻位置插入该人工行，`box` 沿用旧框，标记 `needsReview = true`（`orphanEditCount + 1`），`originLineIds` 设为空（下次重跑转为纯人工补录锚点）。
     - 对「人工插入块」：找到锚定基线行映射到的新行位置（锚点在 `Map` 中找不到则取页内最近邻新行位置），在其后插入人工行，`originLineIds = []` 保持不变，`box` 若旧框超出新页尺寸则钳制进页面。
     - 对「人工剔除块」：其被剔除基线行集合 `R` 在 `Map` 中映射到的 `theirs` 行（仅剔除那些**机器文本与旧基线文本基本未变**的映射行；若某行在新机器结果中变成了完全不同的全新文本（相似度 < 0.6 视为新内容而非原错行）则**不剔除**，让新识别内容进来！这是一个非常聪明的产品细节：用户剔除的是 OCR 乱码 `A 6 7`，重跑 Enhanced 后那行变成了正常的「质量检验」，就不该再被旧剔除规则删掉——剔除锚定只匹配 `Map` 中「稳定匹配」的行，非稳定匹配的新文本行放行），到达剔除块锚点时跳过这些 `theirs` 行。
     - 其余未被上述规则消费的 `theirs` 行：原样输出（`originLineIds = [新基线lineId]`、`modified = false`、`text = 新机器文本`）——保证机器新识别出的改进文字自动受益。
4. **稀疏化**：合并结果若与 `theirsLines` 组装出的纯机器行序列完全一致，则从差异页载荷中移除该页；否则写入新的 `published_json` 与 `draft_json`（重跑自动合并同时刷新草稿中**未改动部分**：若用户有未发布草稿，草稿的刷新也走同一 `Merge` 函数，只是把 `ours` 换成 `draft` 页 items，已发布与草稿分别合并互不覆盖）。

### 6.4 校对增量发布的 digest 与分段复用

- 校对增量发布（链路 B）**绝不走 `ReusableChunks`**：每次发布都基于最新生效行载荷执行分块（跳 OCR，但分块本身毫秒级，无需省），确保用户任何细微改动都反映到分段中。
- 分段增强 `EnhanceChunksAsync`：按库开关执行。注意若只改了一页但全篇分块偏移导致后续段落边界微调，全量重跑库配置增强最稳；为节约 LLM 成本，未来二期可加「分段内容哈希未变则复用旧关键词/摘要/问题」优化（非 MVP 必需，列入非目标或后续优化备注）。

---

## 7. 接口契约与控制器设计

### 7.1 控制器与路由总表

新建 `backend/modules/AIKnowledge/Api/Controllers/AiKnowledgeProofreadController.cs`：

- 类声明：`[ApiController]`、`[Route("ai/knowledge")]`、`[Authorize]`、`public sealed class AiKnowledgeProofreadController(IMediator mediator) : ControllerBase`。
- 构造函数只注入 `IMediator`（1 个参数，干净无胖控制器）；路由带 `ai/` 前缀，自动进入 OpenAPI `resource` 分组与全量 `v1`（`PathPrefixDocumentTransformer` 机制），无需手工标分组。
- 全部动作显式标 `[RequirePermission("ai:knowledge:document:reprocess")]` 与 `[OperLog(...)]`（含业务 GET，满足 `OperLogDeclarationArchitectureTests`；不需要把动作加进任何豁免白名单）。
- 写动作**不加 `[RepeatSubmit]`**：该特性存在于 `SharedKernel/Web/RepeatSubmitAttribute.cs`，但 `AiKnowledgeController` 全部现有写接口均未使用（唯一使用点是全库导出）；本期保持风格一致，防重由确认框 + loading + 后端 `Version` CAS 承担，不引入风格不一致的新注解。
- 路径参数与路由小写连字符规范：`{id:long}` 为 `knowledgeId`（与 `AiKnowledgeController` 现有路由命名 `id` 保持一致，URL 模板照抄现有 `{id:long}/documents/{documentId:long}/...` 形式），文件下载/图片端点直接返回 `File(...)`（文件下载豁免 `R<T>`），其余全部显式返回 `R<T>`。

| 动作名（方法名） | HTTP 与路由 | 请求体 / 参数 | 返回 `R<T>` | 说明与 OperLog |
| --- | --- | --- | --- | --- |
| `GetProofreadWorkspace` | `GET {id:long}/documents/{documentId:long}/proofread` | query `page`（可选 `int?`，指定则只返回该页行数据与全篇轻量统计；不传返回全篇元信息 + 默认首低置信页行数据） | `R<AiKnowledgeOcrProofreadWorkspaceVo>` | 获取校对编辑器工作区：基线页信息、低置信页、不可读页、已校对页、文档/校对状态、`draftVersion`、指定页基线行与当前生效草稿行（服务端已把草稿合并好，前端拿到的就是该页最终 `items`，无需前端自己合并基线与稀疏草稿！）。权限码 `reprocess` + `EditBit`。`[OperLog("查询OCR校对内容", BusinessType.Query, Action = "查询", Target = "知识文档校对")]` |
| `GetProofreadPageLines` | 复用 `GetProofreadWorkspace` 传 `?page=N` 即可，不单独建端点 | — | 同上 | 减少端点与权限基线条目：翻页时调同一 GET 带 `page` 参数（服务端按页切片组装 VO，响应小、快） |
| `SaveProofreadPageDraft` | `PUT {id:long}/documents/{documentId:long}/proofread/pages/{page:int}` | body `SaveAiKnowledgeProofreadPageBo`：`{ version: int, items: List<ProofreadItemBo> }` | `R<AiKnowledgeOcrProofreadSaveResultVo>`（`version`、`savedAt`、`changedPageCount`、`proofreadStatus`） | `ITransactionalCommand`；校验行数/文本长度上限；保存该页差异进 `draft_json`，CAS `version`。`[OperLog("保存OCR校对页草稿", BusinessType.Update, Action = "保存草稿", Target = "知识文档校对", IsSaveRequestData = false, IsSaveResponseData = false)]`（不记录整页 JSON 请求体） |
| `SaveAndPublishProofread` | `POST {id:long}/documents/{documentId:long}/proofread/publish` | body `{ version: int }` | `R<AiKnowledgeOcrProofreadPublishVo>`（`taskId`、`proofreadSyncStatus`） | `ITransactionalCommand` + 乐观锁 + `[RepeatSubmit]`；固化发布载荷并入队任务、发事件。`[OperLog("发布OCR人工校对", BusinessType.Update, Action = "发布校对", Target = "知识文档校对")]`（body 只有 `version`，可保留请求记录） |
| `DiscardProofreadDraft` | `POST {id:long}/documents/{documentId:long}/proofread/discard-draft` | body `{ version: int }` | `R<AiKnowledgeOcrProofreadSaveResultVo>` | 丢弃未发布草稿（恢复为已发布载荷或机器基线）。`[OperLog("放弃OCR校对草稿", BusinessType.Update, Action = "放弃草稿", Target = "知识文档校对")]` |
| `RestoreMachineProofread` | `POST {id:long}/documents/{documentId:long}/proofread/restore-machine` | body `{ version: int }` | `R<AiKnowledgeOcrProofreadPublishVo>` | 清空人工校对生效状态并入队 `restore` 任务（非阻断重分块回机器文本）。`[OperLog("恢复OCR机器原文索引", BusinessType.Update, Action = "恢复机器原文", Target = "知识文档校对")]` |
| `MarkProofreadPageReviewed` | `PUT {id:long}/documents/{documentId:long}/proofread/pages/{page:int}/reviewed` | body `{ version: int, reviewed: bool }` | `R<AiKnowledgeOcrProofreadSaveResultVo>` | 标记/取消本页已校对（轻量进度标记，只更新 `reviewed_pages` 与 `version`）。`[OperLog("标记OCR校对页已核对", BusinessType.Update, Action = "标记已核对", Target = "知识文档校对")]` |
| `GetProofreadStatus` | `GET {id:long}/documents/{documentId:long}/proofread/status` | — | `R<AiKnowledgeOcrProofreadStatusVo>`（`proofreadStatus`、`proofreadSyncStatus`、`proofreadSyncError`、`hasActiveProofread`、`latestTaskStatus`、`activeTaskId`） | 供抽屉内 3s 轻量轮询发布进度（Query `IQuery` 强实时直读文档行，不走缓存避免轮询读旧值）。`[OperLog("查询OCR校对发布状态", BusinessType.Query, Action = "查询进度", Target = "知识文档校对", IsSaveResponseData = false)]` |
| `GetProofreadPageImage` | `GET {id:long}/documents/{documentId:long}/proofread/pages/{page:int}/image` | 无 body | 直接 `File(bytes, "image/png")`（豁免 `R<T>`，与原文下载端点一致） | 原页 PNG 渲染：处理器内 `EditBit` 校验 → 读源文件字节（`IStoredFileReader.ReadAsync(document.OssId)`）→ `IDocumentPageRenderer.RenderAsync(content, [page], dpi: 150, ct)` 取对应页（页码越界抛 404/业务异常「页码超出文档页数范围」）。响应头 `Cache-Control: private, no-cache`（浏览器可凭 ETag 缓存当前会话页图，切换文档不串图）。`[OperLog("查看OCR校对原页图", BusinessType.Query, Action = "查看原页图", Target = "知识文档校对", IsSaveResponseData = false)]` |

> **查询权限与入口一致性说明**：按 D1 全部校对端点统一挂 `reprocess` 权限码 + `EditBit`，即使 `GET .../proofread` 与 `GET .../image` 也要求 `reprocess`，避免「只有 `ai:knowledge:read` 的普通查看者能读到内部校对草稿」。前端入口按钮同样以 `reprocess` 权限码 + `CanProofread` 双条件显示。

### 7.2 工作区 VO 与行载荷契约（C# 示意）

```csharp
public sealed record AiKnowledgeOcrProofreadWorkspaceVo
{
    public long KnowledgeId { get; init; }
    public long DocumentId { get; init; }
    public string FileName { get; init; } = "";
    public string ProofreadStatus { get; init; } = "none";
    public string ProofreadSyncStatus { get; init; } = "idle";
    public string? ProofreadSyncError { get; init; }
    public bool HasActiveProofread { get; init; }
    public bool HasUnpublishedDraft { get; init; }
    public int Version { get; init; }                     // 草稿乐观锁版本
    public int PageCount { get; init; }
    public int CurrentPage { get; init; }
    public IReadOnlyList<int> OcrPages { get; init; } = [];
    public IReadOnlyList<int> UnreadablePages { get; init; } = []; // 已扣除被人工补全的不可读页
    public IReadOnlyList<int> LowConfidencePages { get; init; } = [];
    public IReadOnlyList<int> ModifiedPages { get; init; } = [];
    public IReadOnlyList<int> ReviewedPages { get; init; } = [];
    public double? OcrAverageConfidence { get; init; }
    public double PageWidth { get; init; }                // 当前页显示 pt 宽
    public double PageHeight { get; init; }               // 当前页显示 pt 高
    public double LowConfidenceThreshold { get; init; }   // 当前生效低置信阈值（用于前端默认标色）
    public IReadOnlyList<AiKnowledgeOcrProofreadItemVo> Items { get; init; } = [];
}

public sealed record AiKnowledgeOcrProofreadItemVo
{
    public string ItemType { get; init; } = "line";       // "line" | "lockedSection"
    public string? OriginGroupKey { get; init; }          // 基线组标识（如 "g{groupIndex}"）
    public IReadOnlyList<string> OriginLineIds { get; init; } = [];
    public string Text { get; init; } = "";               // 当前行文本（lockedSection 时为只读摘要或空）
    public double? Left { get; init; }
    public double? Top { get; init; }
    public double? Right { get; init; }
    public double? Bottom { get; init; }
    public double? Score { get; init; }                   // 原行置信度
    public string Origin { get; init; } = "baseline";     // "baseline" | "manual"
    public bool Modified { get; init; }
    public bool NeedsReview { get; init; }                // 重跑合并后位置待确认黄标
    public string? LockedKind { get; init; }              // lockedSection 的展示类别（如 Table / Figure）
    public bool ConvertibleTable { get; init; }           // 是否为可解锁转文本的表格锁定块
}
```

前端「转为可编辑文本行」按钮点击时，调用一次轻量转换？不需要额外后端接口！后端返回锁定表格块时，在其 VO 里附带只读的 `tableLines`（组内行文本与框列表，仅表格块附带）——前端点击「转为可编辑文本行」直接把该 `lockedSection` item 在本地 `items` 数组中替换为若干 `type = 'line'`、`originGroupIndex = 原 groupIndex`（标记一个 `tableConverted = true` 或 `originGroupIndex` 用新人工组 key，后端重建时见到 `lockedSection` 消失并出现对应新行段就自然输出 `Kind = Body, Html = null` 的文本 Section）的 `line` 项，然后随该页草稿保存提交服务端！零额外接口、所见即所得。

服务端保存按页草稿（`SaveProofreadPageDraftCommand`）处理逻辑：
1. `accessGuard.EnsureAsync` + 校验文档归属 `knowledgeId`（`Where(d => d.Id == documentId && d.KnowledgeId == knowledgeId)`，查不到按不可见/不存在处理）+ 校验 `Version` 匹配。
2. 校验 `page` 在 `[1, snapshot.PageCount]` 范围内；`items` 行数 ≤ 单页上限（建议 1000）；每条 `line.text` 长度 ≤ 2000 字符、非空白（`lockedSection` 不允许伪造不存在的 `groupIndex`）；`originLineIds` 必须全部属于该页基线快照的行 ID 集合（拒绝跨页/伪造行 ID）。所有校验失败抛 `DomainException` / FluentValidation 校验异常，返回清晰中文文案。
3. 在内存中按 §6.2 的组规则计算该页规范化后的有效差异 items（若与纯基线页组装结果完全一致则从稀疏 `draft_json` 中移除该页，否则替换/插入该页条目并按 `page` 升序排序）。
4. 更新 `draft_json`（若 `source_sha256`/`baseline_hash` 与当前快照不一致，先把草稿整体经 `ProofreadMergeService` 合并到新快照再应用本次页修改，或在入口处已校验当前快照一致——采用入口校验：`SaveDraft` 时若快照 `BaselineHash` 已变（例如刚重跑完），返回特定业务错误码/提示「机器原文已更新，请刷新校对内容后重试」，前端自动重拉工作区并在重拉后用 `ProofreadMergeService` 合并本地未保存改动？服务端直接做合并刷新最稳：Store 在事务内完成「快照变更检测 → 草稿整体合并到新快照 → 应用本页提交」，用户无感知不丢草稿）。**采用服务端事务内自动合并刷新**，前端无需处理 `baseline_hash` 不一致的复杂交互。
5. 重算文档 `proofread_status`（`active`/`draft`/`none`）与 `Version + 1`，落库返回。

### 7.3 FluentValidation 与长度护栏

在 `Core/Application/Commands/AiKnowledgeValidators.cs`（或校对独立 validator 文件）新增各 Command Validator：
- `KnowledgeId > 0`、`DocumentId > 0`、`Version >= 1`、`Page >= 1`；
- `Items.Count` ≤ 1000；每行文本 trim 后非空且 `Length` ≤ 2000（OCR 单行极少超 2000 字符，防异常粘贴整本书进一行）；单行 `originLineIds.Count` ≤ 200（一次合并最多 200 行）；框坐标若提供必须满足 `0 <= left < right <= pageWidth` 与 `0 <= top < bottom <= pageHeight`（后端拿快照页宽高校验，越界坐标钳制或拒绝——越界直接返回中文校验错误更明确）；
- `Publish`/`Discard`/`Restore` 校验 `Version >= 1` 与 ID 范围。

### 7.4 普通重跑 BO 扩展与命令链改动

- `AiKnowledgeReprocessBo`、`AiKnowledgeBatchReprocessBo` 尾部新增 `public bool? KeepProofread { get; set; }`（OpenAPI 新增可选字段，向后兼容且无需迁移）。
- `ReprocessAiKnowledgeDocumentCommand` / `BatchReprocessAiKnowledgeDocumentsCommand` 尾部加 `bool? KeepProofread = null`（record 位置参数带默认值，现有构造调用不破坏；直接全改显式传参更清爽）。
- `ReprocessAiKnowledgeDocumentCommandHandler`：目前先做 `accessGuard.EnsureAsync(..., EditBit)` 再调 `documentStore.ReprocessAsync(...)`。扩展 `ReprocessAsync` 签名加 `bool keepProofread = true`（或传入完整选项 record），在 `AiKnowledgeDocumentStore.ReprocessAsync` 同一事务内：
  - 把该文档 `pending`/`processing` 状态的 `AiKnowledgeOcrPublishTask` 全部置 `superseded`；
  - 读源文件或按当前 `OssId` 记录判定：如果 `keepProofread == false`，删除/重置 `AiKnowledgeOcrCorrection` 行（`is_active = false`、清空 `draft_json`/`published_json`/`published_hash`）并把文档 `proofread_status = 'none'`、`proofread_applied_hash` 按新索引重算前清空逻辑处理（重跑完成时由索引链路写准确值）；
  - 若 `keepProofread == true`：不清校对稿表，把 `proofread_sync_status` 置为 `'idle'`（主索引正在全量重跑，校对子进度条收起），校对是否合并由 `IndexDocumentPreparer` 在抽取后用「当前文件 SHA256 == 校对稿 `source_sha256`」与 `IsActive` 决定。
- 跨库批量重跑 `BatchReprocessAiKnowledgeDocumentsCommand` 内部循环发送 `ReprocessAiKnowledgeDocumentCommand(..., KeepProofread)` 透传即可。

---

## 8. 异步派发、Runner 与索引组件接线

### 8.1 派发四件套（对齐现有模块模式）

1. 事件与通道：
   - `Core/Events/AiKnowledgeOcrProofreadRequestedEvent.cs`：`public sealed record AiKnowledgeOcrProofreadRequestedEvent(long TaskId) : DomainEvent, IIntegrationEvent;`
   - `Core/Events/AiKnowledgeOcrProofreadRequestChannel.cs`：与 `AiKnowledgeIndexRequestChannel` 同构的有界 `Channel<long>`（容量参考现有 channel 常量，满则等待写入或采用无界/合理上限 + 去重集合避免重复 taskId 堆积；直接照抄现有 channel 实现保持风格一致）。
   - `Core/Events/AiKnowledgeOcrProofreadRequestHandler.cs`：`INotificationHandler<AiKnowledgeOcrProofreadRequestedEvent>`，把 `TaskId` 写入 channel。不标 `[SkipInbox]`（除非标 `IIntegrationEvent` 走外部传输导致跨进程重复，幂等已由任务 `Claim` CAS 保证；具体是否标 `[SkipInbox]` 对照 `AiKnowledgeIndexRequestHandler` 的标注保持一致——现有 Handler 未标，则新 Handler 也不标）。
2. 消费与执行宿主（`backend/modules/AIKnowledge/Jobs/`）：
   - `AiKnowledgeOcrProofreadRunner`（放 Core `Application/Indexing/Proofread/` 或 Jobs 调用 Core 入口：参照现有 `AiKnowledgeIndexRunner` 所在程序集——`AiKnowledgeIndexRunner` 在 `Jobs` 项目还是 Core？`AiKnowledgeJobsModule` 中 `services.TryAddTransient<AiKnowledgeIndexRunner>()` 未写 using 其他命名空间（文件顶部只有 `System.Reflection`、`Microsoft.Extensions.DependencyInjection`，namespace `MudAdmin.Modules.AiKnowledge.Jobs`），说明 **`AiKnowledgeIndexRunner` 就在 `Jobs` 项目 `MudAdmin.Modules.AiKnowledge.Jobs` 命名空间下**！）。
   - 因此 `AiKnowledgeOcrProofreadRunner` 也放 `backend/modules/AIKnowledge/Jobs/AiKnowledgeOcrProofreadRunner.cs`（Jobs 项目可引用 Core 内部类型吗？`IndexChunkBuilder` 是 `public`，`KnowledgeChunker` 通过 `IndexChunkBuilder` 公开方法调用；检查 Jobs 项目对 Core 的引用：`AiKnowledgeIndexRunner` 注入的是 `IAiKnowledgeIndexer` 之类的 Core 接口。若 `IndexChunkBuilder` 等类为 `public` 则 Jobs 可直接用；若 Core 内部类型需用 `[InternalsVisibleTo]` 或把编排核心放 Core 的 `Application/Indexing` 中、Jobs 只做薄 Runner 调用 Mediator 命令——**更干净且符合 CQRS 的做法：校对重分块主编排器 `AiKnowledgeOcrProofreadIndexer`（`public sealed class`）放 Core `Application/Indexing/Proofread/AiKnowledgeOcrProofreadIndexer.cs`（与 `AiKnowledgeIndexer` 同层，受默认 450 有效行预算约束），Jobs 的 `AiKnowledgeOcrProofreadRunner` 只做开作用域、调它、异常分类与日志，与 `AiKnowledgeIndexRunner`/`AiKnowledgeIndexer` 分工完全一致**）。
   - `AiKnowledgeOcrProofreadDispatcher`（`BackgroundService` 消费 channel，照抄 `AiKnowledgeIndexDispatcher`）与 `AiKnowledgeOcrProofreadJob`（`[JobExecutor("aiKnowledgeOcrProofread", Group = "mudadmin", Description = "知识库 OCR 校对增量更新兜底")]`，继承 `MudAdminJob`，周期扫描 `pending` 或 `processing` 且 `lease_until < nowUtc` 的任务，批量上限沿用 `IndexBatchSize` 钳制 1..100）。
   - 在 `AiKnowledgeJobsModule` 中补充注册方法或扩展 `AddMudAdminAiKnowledgeIndexRunner` / `AddMudAdminAiKnowledgeIndexDispatcher` 内同时注册校对 Runner 与 Dispatcher（**先检查 `GodClassArchitectureTests` 或其它 ArchTests 是否锁死了 `AiKnowledgeJobsModule` 的方法体字面量**——如果有锁死断言，新增独立扩展方法 `AddMudAdminAiKnowledgeOcrProofread(this IServiceCollection services)` 并在宿主组合根 `WorkerCompositionExtensions.cs` / `ApiCompositionExtensions.cs` 对应位置调用，方案列出两种可能并要求实施时先跑 ArchTests 验证；优先采用**独立扩展方法 + 在现有宿主调用 `AddMudAdminAiKnowledgeIndexDispatcher` 的同一处紧接着调用**，最安全不碰现有字面量断言）。
   - 宿主接线：校对增量计算要调 Embedding 与分段 LLM 增强，与 AI 索引同属一类工作负载。核对现有宿主接线：`AiWorker`（`MudAdmin.AiWorker`）与合并执行端 `Worker`（`MudAdmin.Worker`）是跑 AI 知识库索引的执行端。方案规定：与 `AiKnowledgeIndexDispatcher` 完全相同的宿主范围装配（执行端恒注册，Api 仅在自身执行任务形态 `Scheduling:ManageOnly = false` 时注册——严格照抄 `AiKnowledgeJobsModule` 注释「只在会执行调度的宿主调用」对应的宿主调用点，不要给纯 `ManageOnly=true` 的 Api 进程开启消费循环）。
   - 兜底 Quartz 配置：**路径已核实**为 `backend/appsettings.Shared.json` 的 `SchedulingSlices:Ai:Jobs` 数组（不是 `Scheduling` 节点——后者只有 `InstanceRegistry`/`UseAdoStore`/`Broadcast`），照现有 `ai-knowledge-index` / `aiKnowledgeVectorSync` 条目格式追加：
     ```json
     {
       "Name": "ai-knowledge-ocr-proofread",
       "Type": "aiKnowledgeOcrProofread",
       "IntervalSeconds": 60,
       "Group": "mudadmin"
     }
     ```
     `config.manifest.json` 对调度任务以**聚合键**（如 `Job:Jobs`、`Ai:Jobs`）登记、不展开数组叶子，新增数组项预期无需改 manifest；仍须跑 `ConfigManifestArchitectureTests` 与 `SchedulingConfigArchitectureTests` 复核，以测试反馈为准（若门禁要求登记则补 `level: "wiring"` 条目并写清消费方）。

### 8.2 `AiKnowledgeOcrProofreadIndexer` 执行流程（Core）

构造函数注入（控制在合理参数预算，建议 ≤ 8 个：`IAiKnowledgeDocumentStore`、`IAiKnowledgeOcrSnapshotStore`、`IAiKnowledgeOcrCorrectionStore`、`IAiKnowledgeOcrPublishTaskStore`、`IAiKnowledgeStore`、`IndexChunkBuilder`、`IndexEnrichmentPipeline`、`IndexEmbeddingService` 加上发布端口与 `IOptions` 若超 10 个，把「读取上下文」与「写发布」封装成协调器，或照 `IndexDocumentPreparer` 按阶段拆两个协作类：`ProofreadTextPreparationStage` 与 `ProofreadPublicationStage`）。推荐拆两个内部协作类保持构造函数精简、每个类 < 250 有效行：

1. 上下文加载与任务抢占：`ClaimAsync(taskId, leaseDuration, nowUtc)`（在 Store 内 CAS 更新 `status = 'processing'`、`attempts + 1`、`last_run_id = 新GUID`、`lease_until`）。抢占失败直接返回。
2. 加载文档、知识库、快照、校对稿；校验任务有效性（任务未被 `superseded`、文档 `Status == Ready`、源文件 SHA256 匹配——此处 `SourceSha256` 与快照一致即可，因为快照本身就是该 SHA256 文件抽出来的；同时核对当前文件 OSS 标识或重算一次轻量文件头？为确保文件没被替换而 `OssId` 未变，比对快照 `SourceOssId == document.OssId` 即可，知识库内直传文档 `OssId` 变更必伴随文件替换；若 `OssId` 一致则源文件未变，无需每次读全文件重算 SHA256！把 `source_sha256` 校验简化为 `SourceOssId` 相等 + 快照与文档当前 `OssId` 一致，只有源文件 SHA256 真正变化的场景（如 OSS 同 key 覆盖但 `OssId` 不变）在普通重跑抽取时由重读字节的 SHA256 兜底检测。本地存储 `OssId` 每次上传新生成，所以 `OssId` 相等基本等价源文件未变，成本低且准确）。
3. 行组装：`ProofreadTextAssembler.Build(...)` 产出 `DocumentTextResult extracted` 与重映射后的 `List<DocumentMediaRef>`。
4. 分块前准备（对齐 `AiKnowledgeIndexingPipeline` 第 80~119 行主流程）：
   - 读取库级 `sizing`（照主流水线 `ChunkSizingOverride` 构造方式）；
   - `chunkBuilder.RequiresSentenceEmbeddings(knowledge.ChunkingPreset)` 为 true 时，走 `SplitSentences` 与 `embeddingService` 的句向量嵌入，构造 `sentenceVectors`（照主流水线对应代码段实现，封装为共用小方法避免复制大段——若主流水线该段是私有逻辑，提取一个内部小 helper 供两边调用，或在 indexer 中调 `IndexChunkBuilder` 已有公开方法组合）；
   - `var textChunks = chunkBuilder.ChunkForIndex(knowledge, leaseForBuilder, extracted, sizing, sentenceVectors, chunkNotes)` —— 注意 `ChunkForIndex` 的第二个参数类型是 `AiKnowledgeIndexLease lease`（用到 `lease.FileName`、`lease.DocumentId`）！它不读租约状态，只是 record。为免伪造租约对象误导读者，**一步到位重构 `IndexChunkBuilder.ChunkForIndex` 签名**：把 `AiKnowledgeIndexLease lease` 参数改为 `(long documentId, string fileName)` 或一个精简 record `ChunkSourceContext(long DocumentId, string FileName)`，同步修改 `AiKnowledgeIndexingPipeline` 唯一调用点与测试调用点（编译器全量兜底，改动极小且语义更纯）。同时 `ChunkForIndex` 内部创建 `ChunkRequest` 时 `fullText` 传的是 `extracted.Text` 与 `extracted.Sections`（已同源）。
   - `chunkBuilder.EnsureBuiltInCapacity(textChunks.Count)`；
   - 媒体引用绑定：`textChunks = AiKnowledgeMediaRefBinder.Apply(mediaRefs, textChunks)`（把主流水线中同样调用绑定到局部变量）；
   - 进度报告：校对任务进度写 `ai_knowledge_ocr_publish_task` 的进度字段（MVP 前端只需显示「排队中 / 分块与向量计算中 / 向量同步发布中」三态，对应任务 `status` 或文档 `proofread_sync_status` 即可，无需精确百分比——**不做文档主进度条 `IndexProgress` 的更新**，避免影响文档列表主进度显示）；
   - 分段增强：`var enhanceInput = IndexChunkBuilder.EnhanceInputs(visibleChunks)`；`await enrichmentPipeline.EnhanceChunksAsync(document.Id, document.OwnerId, enhanceInput, limits, qaPreset ? false : knowledge.AutoQuestions, limits.AutoSummary, ct)`。文档级元数据 `MetaFieldsJson` 保留原 `document.MetaFieldsJson` 不重抽（校对只是修字，不改变文档元数据 schema 抽取主体，且省一次 LLM 调用；在方案中明确这一取舍）。
5. 向量化与拼装：`embeddingService.EmbedTextsAsync`（带 `AiUsageContext(document.OwnerId, AiUsageScenes.Index)` 与 `EmbeddingBudget`）→ `ApplyFileNameWeightAsync` → `chunkBuilder.BuildIndexChunks(textChunks, enhancement, vectors)`。`EmbeddingBudget` 的创建方式照抄 `AiKnowledgeIndexingPipeline` 中的创建语句（不另造预算规则）。
6. 发布：
   - 计算 `publishDigest`（用 §4.4 的 `ComputeIndexDigestFromSha256`，传入 `snapshot.SourceSha256`、`knowledge`、当前 `document.OcrMode`、`limits`、`parseInputs`（`snapshot.ParseProfile`、`document.AttachIndexEnabled`）、`effectiveProofreadHash = task.Mode == "restore" ? "none" : task.PayloadHash`）。
   - 先把 `publish_digest` 持久化到任务行（供外部向量 Outbox 切换时写入文档），同时更新任务 `base_target_id` 与 `target_generation`。
   - BuiltIn：发 `CompleteAiKnowledgeProofreadCommand`（`ITransactionalCommand`）调 `IAiKnowledgeIndexPublicationStore.ReplaceProofreadChunksAsync`。
   - 外部：发 `PrepareExternalAiKnowledgeProofreadCommand`（`ITransactionalCommand`）调 `PrepareExternalProofreadAsync`（内部写 Outbox + 文档 `proofread_sync_status = 'syncing'` + 任务 `status = 'vector_syncing'`），Runner 正常结束退出，后续由 `aiKnowledgeVectorSync` 任务接续完成切换。

---

## 9. 前端实现方案（管理端 `frontend/admin`）

### 9.1 文件清单与职责划分

| 文件路径（均在 `frontend/admin/src/` 下） | 新建/修改 | 职责与预算控制 |
| --- | --- | --- |
| `api/ai/knowledge/model.d.ts` | 修改 | 新增 `AiKnowledgeProofreadWorkspace`、`AiKnowledgeProofreadItem`、`SaveAiKnowledgeProofreadPagePayload` 等 TS 类型（ID 字段沿用该文件现有 `ID` 类型）；`AiKnowledgeDocument` 接口补 `canProofread?` 等新字段；`Reprocess` 参数补 `keepProofread?: boolean` |
| `api/ai/knowledge/index.ts` | 修改 | 新增 `aiKnowledgeProofreadWorkspace`、`aiKnowledgeProofreadSavePage`、`aiKnowledgeProofreadPublish`、`aiKnowledgeProofreadDiscardDraft`、`aiKnowledgeProofreadRestoreMachine`、`aiKnowledgeProofreadMarkReviewed`、`aiKnowledgeProofreadStatus`、`aiKnowledgeProofreadPageImage`（沿用该文件现有 `request` 封装与参数拼写；图片接口用 `responseType: 'blob'` 或该文件 `aiKnowledgeDownload` 同款下载配置） |
| `views/ai-knowledge/components/proofread-editor-model.ts` | 新建 | 纯函数 reducer：对当前页 `items` 执行改文本、合并下一行、剔除、下方补录、上移/下移、表格块转文本行、拖框补录生成行、画框/移动框更新 `box`、重置本页；计算脏状态、被剔除基线 ID 集合（辅助显示）、行合并默认空格拼接规则。≤ 350 行（TS 预算），拆出纯文本拼接/框运算工具到 `proofread-box-utils.ts` 防止超 350 |
| `views/ai-knowledge/components/proofread-box-utils.ts` | 新建 | 显示 pt 框转百分比 CSS（`left/top/width/height` 百分数字符串）、两框并集、指针像素坐标相对页图矩形换算为显示 pt 框（`scaleX = pageWidth / imgRect.width`）、默认补录框计算、合并文本空格规则。≤ 150 行 |
| `views/ai-knowledge/components/knowledge-ocr-proofread-drawer.vue` | 新建 | 抽屉壳与编排：加载工作区、切页、按页草稿缓存（`Map<page, PageDraftState>`）、1.5s 防抖自动保存队列与串行 Promise 链、发布前 flush 脏页、发布状态 3s 轮询与页面隐藏暂停、冲突 Modal、底部操作按钮。控制 `<script setup>` ≤ 250 行、SFC ≤ 600 行：把轮询/自动保存 composable 抽到 `use-proofread-draft-sync.ts`（≤ 250 行） |
| `views/ai-knowledge/components/use-proofread-draft-sync.ts` | 新建 | composable：管理页草稿脏标记 Map、自动保存定时器、串行保存 Promise 链、乐观锁版本号同步、冲突回调通知。纯 TS ≤ 250 行 |
| `views/ai-knowledge/components/proofread-page-canvas.vue` | 新建 | 左栏子组件（props：`imageUrl`、`pageWidth`、`pageHeight`、`items`、低置信阈值、选中 `clientKey`、画框模式开关；emit：`select`、`drawBox`、`moveBox`）：渲染 `<img>` + 绝对定位行框层（低置信橙虚线、选中主色、修改绿边、补录紫边、needsReview 黄闪边框），支持缩放与「画框补录」指针拖拽矩形、选中行自动 `scrollIntoView({ block: 'nearest' })`。SFC ≤ 350 行、script ≤ 150 行 |
| `views/ai-knowledge/components/proofread-line-list.vue` | 新建 | 右栏行编辑列表子组件（props：`items`、`lowConfidenceThreshold`、`selectedKey`；emit：`updateText`、`mergeNext`、`remove`、`insertBelow`、`move`、`convertTable`、`select`）：行卡片、置信度 Tag、原文悬浮/展开对照、按钮组与输入框。SFC ≤ 400 行、script ≤ 180 行 |
| `views/ai-knowledge/components/knowledge-ocr-proofread-drawer` 测试与 `proofread-editor-model.test.ts` 等 | 新建（放对应 `__tests__/` 目录） | Vitest 单测（见 §11） |

> 组件结构预算检查：`frontend/scripts/component-budgets.json` 的 `watchedRoots` 只含 `admin/src/views/ai-knowledge/workspace|documents|library`，**不含 `components/`**，因此本期新组件不受预算门禁扫描（v1.0 假设的「若已在受控目录」不成立）。仍按上表的自律行数拆分控制规模；实施后跑 `pnpm check:component-budgets` 确认修改过的受控文件（`documents-panel.vue`、`workspace/index.vue`、`documents/index.vue` 等）未超默认 600/250 预算。

### 9.2 与现有页面的集成点

1. 文档列表页（找到当前承载 `documents-panel.vue` / 知识库文档列表操作列的父组件）：
   - 在操作列「分段」按钮旁加「校对」按钮：`v-if="record.canProofread"` 且复用现有重跑按钮的权限判断（`v-access` 或 `hasAccessByCodes(['ai:knowledge:document:reprocess'])`，照抄相邻「重新索引」按钮的权限指令写法）。
   - 低置信标签点击事件：若 `record.canProofread` 为 true 则打开校对抽屉并传 `initialPage = first(lowConfidencePages)`；若 `canProofread` 为 false（如无编辑权限）则仅悬浮显示低置信页码不弹编辑器。
   - 新增轻量状态标签（「校对更新中」「校对已生效」「校对草稿未发布」「校对更新失败」），仅在有值时渲染，不挤占已有列宽（放在 OCR 标签同一容器内 `flex-wrap`）。
2. `KnowledgeChunksDrawer`（分段抽屉）本期**不改结构**（它刚调好标题栏/下载/双视图且测试完备），避免破坏刚交付的组件与测试；用户要校对走文档列表「校对」入口。校对发布成功后若当前页面同时开着分段抽屉，通过重新触发文档列表刷新即可（若分段抽屉开着可 emit 事件通知父页刷新分段，简单起见提示「索引已更新，重新打开分段查看最新结果」或调用现有分段查询刷新方法——选用低风险的通知/重查，不强改分段抽屉内部状态）。
3. 重跑弹窗（若有独立组件或 `Modal.confirm` 动态内容）：单条重跑且 `record.hasActiveProofread` 时提供「保留人工校对」勾选（默认勾选），提交参数带 `keepProofread`；批量重跑不传该字段（后端默认保留）。

### 9.3 原页图加载与内存安全

- 切页或打开抽屉时用 `aiKnowledgeProofreadPageImage(id, documentId, page)` 拉取 PNG Blob → `URL.createObjectURL(blob)`；写入当前页 ref 前先 `URL.revokeObjectURL(旧url)`；组件 `onBeforeUnmount` 与抽屉 `@close` 时统一 revoke 当前 URL，并取消在飞的图片请求（用 `AbortController` 或自增序号忽略过期响应，与 `citation-source-content.vue` 的防竞态写法一致）。
- 图片加载中用 `Spin` 占位（`classes.container` 保持高度不塌陷），失败显示可点击「重试加载原页图」错误提示（沿用 `DocumentPreview` 风格的中文提示，不弹英文报错）。
- 缩放用外层容器 CSS `width` 百分比或 `transform: scale(...)`（推荐直接调容器像素宽度 `width = pageWidth * zoom`，因为 `<img>` 自适应 100% 宽，行框用百分比定位会随容器同步缩放，**不用 `transform: scale`** 以免行框外框描边粗细变形和影响点击坐标换算——画框时直接用 `getBoundingClientRect()` 实测渲染后 DOM 宽高比例换算，天然准确）。

### 9.4 国际化与字典硬编码门禁

- 所有用户可见文案（标题、按钮、提示、确认框、错误兜底、空态、合并 Tooltip 等）全部走 `vue-i18n` 的 `$t` / `t`，键名放 `pages.ai.knowledge.proofread.*` 命名空间下，补齐管理端中文与英文语言包（具体语言包文件位置照抄现有 `pages.ai.knowledge.downloadFailed` 所在文件），确保 `pnpm check:i18n` 与 `pnpm check:i18n-namespaces` 通过。
- 「校对状态」与「同步状态」映射：沿用现有文档索引状态展示的方式（先看项目是否用 `DictEnum` 字典渲染 `AiKnowledgeDocumentStatus`——若是字典渲染，本期校对不同步后端字典种子、不新增字典类型；属于系统运行状态标签而非业务数据字典，若触发 `pnpm check:dict-hardcode` 则按仓库既有流程在 `frontend/scripts/dict-hardcode-allowlist.json` 登记理由或提取为常量映射文件）。不硬编码 `superadmin`/`admin` 角色码或路由字面量（本功能纯抽屉组件，不新增路由）。
- 权限码字符串 `'ai:knowledge:document:reprocess'` 在 `@mud/foundation` 生成的 `permission-codes.ts` 常量中已存在则优先引用常量，遵循前端权限码规范。

---

## 10. 权限、安全与数据范围合规

1. **防 IDOR（不可见即不存在）**：
   - 所有命令与查询处理器第一步校验知识库 `EditBit`：`await accessGuard.EnsureAsync(knowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);`（Query Handler 同理，只读接口也要求 `EditBit`，因为返回的是内部草稿内容）。
   - 查询文档行时叠加 `documentId` 与 `knowledgeId` 双条件（并注意 `AiKnowledgeDocument` 继承 `LogicalDeleteEntity` 的全局软删过滤器），文档不属于该库时返回「文档不存在」而非越权数据；Store 层可见性沿用 `queryScope.IsVisibleAsync`（参考 `ReprocessAsync` 第 433 行先查 `queryScope.IsVisibleAsync` 的做法）。
   - 原页图接口通过文档行查到 `OssId` 后才调 `IStoredFileReader.ReadAsync`（`OssId` 绝不接受前端传入），杜绝任意 OSS 文件读取。
2. **权限码与契约基线**：
   - 所有动作复用 `ai:knowledge:document:reprocess`。更新基线命令：`./tools/contract-gate.ps1 -UpdateBaseline`（cwd `backend`），人工审查 `openapi` 基线只有新增 schema/路径、`permissions.baseline.json` 只新增 `AiKnowledgeProofreadController.*` 动作键且权限字符串数组值均只有 `["ai:knowledge:document:reprocess"]`。
   - 更新后跑 `./tools/contract-gate.ps1` 全绿；前端跑 `pnpm gen:permissions`（预期 `permission-codes.ts` 无新增权限码、`permission-dependencies.ts` 若有动作映射差异按生成结果提交并审查）与 `pnpm check:permissions`、`pnpm check:api-drift`。
3. **SQL 与 JSON 安全**：
   - 全部经 FreeSql 参数化 LINQ / `Where(a => ...)`，分页与排序不在本功能新写前端自由排序（草稿页行顺序按 JSON 数组顺序，列表 `reviewedPages` 解析在后端内存做）。
   - 不新增裸 JSON Options；快照反序列化失败视为快照损坏并抛业务异常提示「机器基线快照异常，请重新索引文档后再校对」，禁止静默吞异常返回空草稿导致用户覆盖掉原数据。

---

## 11. 性能护栏、可观测性与测试门禁计划

### 11.1 性能与容量护栏

| 护栏项 | 阈值与策略 |
| --- | --- |
| 快照规模 | 仅本地档 PDF 且含 OCR 页或不可读页时生成；`page_count` 不超过抽取限额 `MaxPdfPages`；单页导出文本行数上限 1500 行（极端噪声页超过时按行框高度/面积过滤最小碎片并截断，写诊断注记，防单行号碎片把 JSON 撑爆）；全篇行数超过 50,000 行时截断超出部分的行快照并在 `EnhanceNote` 注明「行快照超容量部分不支持行框编辑」（`fullText` 正文不受影响仍正常索引） |
| 快照与载荷 JSON 大小 | 单字段 `pages_json`/`groups_json`/`draft_json`/`published_json` 序列化后 UTF-8 字节数上限 8 MB（超限抛业务异常拒绝保存草稿并提示精简本页操作；正常 300 页 OCR 文档 `groups_json` 约 3~6 MB，文本 UTF-8 中文每字 3 字节，实测单测覆盖大文档） |
| 草稿请求体积 | 按页提交，单页 `items` ≤ 1000 项、单行文本 ≤ 2000 字符；`AiKnowledgeOcrProofread` 接口不开启巨型 body 特例，沿用框架默认请求体大小限制即可满足单页几十 KB 载荷 |
| 原页图渲染 | 按需单页调用 `IDocumentPageRenderer.RenderAsync(content, [page], dpi: 150, ct)`；150 DPI 下 A4 页 PNG 约 200~600 KB；传递请求 `CancellationToken` 使用户快速翻页时旧渲染立即取消；服务端不做跨请求页图磁盘缓存（避免缓存目录膨胀与清理任务，浏览器会话内 objectURL 切换去重：前端可保留最近访问的 3 页 objectURL LRU 缓存减少来回翻页重载，超出 3 页 revoke 旧 URL） |
| 跳 OCR 重分块耗时 | 跳过 PDF 渲染与 OCR；分块为 CPU 内存操作；主要耗时在分段 LLM 增强（若库开启）与 Embedding。任务运行按现有索引并发隔离机制执行，单文档任务与正常全量索引互斥（文档非 `Ready` 时拒绝启动校对任务） |

### 11.2 可观测性合规

- 指标名称如需新增，必须先登记到 `backend/framework/MudAdmin.SharedKernel/Diagnostics/TelemetryNames.cs`，再由 `AddMudAdminObservability` 全量订阅（`ObservabilityArchitectureTests` 禁止生产代码字面量构造 Meter 名）：
  - `AiKnowledgeOcrProofread.Duration` → 指标名 `ai.knowledge.ocr.proofread.duration`（Histogram，标签 `mode`：`correction`/`restore`，标签 `result`：`success`/`failed`/`conflict`/`superseded`）；
  - `AiKnowledgeOcrProofread.FailedCount` → 指标名 `ai.knowledge.ocr.proofread.failed.count`（Counter，标签 `stage`：`rebuild`/`enhance`/`embed`/`publish`）。
  - 标签值用闭合常量，不把异常消息或文件名放进标签（对齐 `IndexDocumentPreparer`/`AiKnowledgeIndexingPipeline` 的指标纪律）。
- 日志只用 `[LoggerMessage]` 源生成（宿主/Runner 类声明 `partial` 并内置 `private static partial class Log`），禁止 `logger.LogInformation/LogWarning/LogError` 直接调用（CA1848 / LOGGEN 门禁）；错误日志记录 `taskId/documentId/generation` 结构化字段与 `Exception` 对象。
- 索引失败原因分类指标 `AiKnowledgeMetrics.OnIndexingFailed` **不用于校对任务失败**（避免污染主索引失败率监控；校对用上面自己的指标）。

### 11.3 后端架构与注释门禁清单（实施前必读）

| 门禁 | 本方案必须遵守的具体点 |
| --- | --- |
| 端口接口与实现（`GodClassArchitectureTests` G-GOD-6/7/8/9） | - 新端口接口放 `Application/Ports` 且名称以 `IAiKnowledge` 开头（会被 `KnowledgePortInterfaces()` 自动扫描）；每个端口方法数 **1..12**；每个端口在 `MudAdmin.Modules.AiKnowledge.Persistence` **精确命名空间**（含 `Persistence.Search`；文件可放 `Persistence/OcrProofread/` 文件夹，但 `namespace MudAdmin.Modules.AiKnowledge.Persistence;`）必须有至少一个实现类，否则测试报「端口缺少实现」。<br>- 实现类构造函数参数 **≤ 6 个**，且**不能注入其它 `IAiKnowledge*` 端口接口**（需要跨表操作时注入 `IFreeSql` 直接在 SQL 层关联查询，或把跨端口编排放到应用层 Handler/Indexer）。<br>- 在 `AiKnowledgeModule` 中 `services.AddScoped<...>()` 注册（与现有端口一致）。<br>- `IAiKnowledgeIndexPublicationStore` 新增方法后总方法数 ≤12（当前 2 个，新增 2 个共 4 个，安全）。<br>- 不想走上述端口规则的应用内纯计算协作者（纯函数 builder/merger）放 `Application/OcrProofread/` 普通类，不实现 `IAiKnowledge*` 端口。 |
| 类型行数预算（G-GOD-8 相关） | - `KnowledgeTargetDirs`（`Application/Indexing` 递归 + `Application/Retrieval`）与 `Persistence`、`Chunking` 下的类型默认有效代码行 ≤ 450（`KnowledgeTypeBudgets` 显式列出的除外，如 `ChunkCoordinateContract` 仅 70 行）。<br>- **`KnowledgeChunkingDir` 下新增任何类型必须在 `GodClassArchitectureTests.KnowledgeTypeBudgets` 显式登记预算（强制断言）**。因此本期把 `ProofreadTextAssembler`、`ProofreadMergeService`、`AiKnowledgeOcrBaselineBuilder` 统一放在 **`Application/OcrProofread/` 目录**（不在 `Chunking` 目录也不在 `Indexing` 目录，不触发强制登记字典与 450 默认预算扫描），各自保持单文件 ≤ 350~400 行清晰内聚；若选择放 `Indexing` 目录则控制有效行 ≤ 450 并实测。<br>- `KnowledgeTypeBudgets` 中已登记的 `AiKnowledgeIndexPublicationStore`（450）与 `AiKnowledgeDocumentStore`（450）：修改后必须跑 ArchTests 确认有效代码行未超预算；接近上限时把新增方法拆到独立 Store 类。<br>- 绝对**不往 `ChunkCoordinateContract.cs` 塞代码**（它只有 70 行预算且现约 45 行，本方案无需改它！）。 |
| 事务与 CQRS | 写命令实现事务标记接口并在真实事务中执行；Query 实现 `IQuery<T>` 且 Handler 只在 `ReadModels` 目录实现 `IQueryHandler`（或强实时端口查询由 Query Handler 调用 Store 只读方法，Store 内部用 FreeSql 查询——注意 `Application` 命名空间禁止出现 `IQueryHandler` 与 FreeSql `ISelect` 签名，所以 Query Handler 放 `ReadModels`，SQL 查询放 `Persistence` 的 Store 内，Query Handler 注入 Store 接口调用，符合 `GetAiKnowledgeDocumentsQueryHandler` 现有模式）。 |
| 注释卫生（`CommentHygieneArchitectureTests`） | 后端 `.cs` 注释中：<br>- **禁止出现** `PRD-35`（含任何 `PRD-\d+`）、`BUG-\d+`、里程碑 `M\d-\d+`、**`§` 或 `§ 4`**（本方案内部可用 `§`，但代码注释一个字都不能写）！<br>- 禁止 `// ——`、`// ===`、`// ***` 装饰线；连续 `//` ≤ 6 行、连续 `///` ≤ 15 行；单行注释 ≤ 140 字符。<br>- `docs/` 字符串引用每个 `.cs` 文件 ≤ 2 处且只在文件头或类型 `<summary>`；新代码尽量**零 `docs/` 引用**，注释只写非显然约束（例如为什么 `PublishedTargetId` 非阻断切换期间要保持 `Status=Ready`）。 |
| 时间 / JSON / 日志 / 配置 | - 时间注入 `TimeProvider`（`timeProvider.GetUtcNow()`），禁 `DateTime.Now/Today/Offset.Now`。<br>- JSON 统一 `JsonDefaults.Web`。<br>- 日志 `[LoggerMessage]` 源生成 + `partial class Log`。<br>- `long` ID 经全局 JSON 配置输出字符串；若新增 Meter 指标名必须进 `TelemetryNames` 并在 `AddMudAdminObservability` 订阅。<br>- 不新增配置节；`appsettings.Shared.json` 增加 Job 项后同步检查 `config.manifest.json` 并跑 `ConfigManifestArchitectureTests` / `SchedulingConfigArchitectureTests`。<br>- Controller 动作显式权限码 + `[OperLog]` + 文件流端点豁免 `R<T>`；OpenAPI 自动落入 `resource` 与全量 `v1` 分组。 |

### 11.4 测试计划

#### 11.4.1 后端单元与模块测试（`backend/tests/MudAdmin.Modules.AiKnowledge.Tests/` 与 `MudAdmin.UnitTests`）

1. `ProofreadTextAssemblerTests`：
   - 基本改文本/并/剔/补后 `Sections` 与 `fullText` 严格满足 `fullText == string.Join("\n", sections.Select(s => s.Text))`，调用真实 `KnowledgeChunker`（`ChunkCoordinateStrict = true`）分块不抛 `DomainException`。
   - 未改组顺序、跨组移动行导致段拆分（`[B1, A1, B2]` 输出 3 段）、锁定表格未解锁时保留 `Html` 与 `Kind=Table`、解锁转文本后输出 `Kind=Body` 且 `Html == null`。
   - 空正文图形/印章锁定 Section 原样保留（`Text=""`、`RegionLabel` 非空），坐标契约允许零长区间。
   - 不可读页补录后该页从输出 `UnreadablePages` 移除、补录 Section `Page` 正确插入该页位置。
   - `Title` 组改文本后 `Heading` 同步更新且 `HeadingLevel` 不变；正文组 `Heading` 保留。
   - 媒体引用 `DocumentMediaRef` 在文本变长/删除锚点行后重映射区间满足 `EndPosition > StartPosition` 且落在新 `fullText` 内，`AiKnowledgeMediaRefBinder.Apply` 绑定位置正确。
   - 超 `MaxDocumentChars` 时抛出带明确中文文案的异常。
2. `ProofreadMergeServiceTests`（D3 核心保障）：
   - 机器未变：所有人工修改/合并/剔除/补录原样保留，合并后差异载荷与旧 `published_json` 规范化哈希相等（幂等）。
   - 机器改进未改行（`Basic` → `Enhanced` 重识别把周围行改对）：未人工修改的行自动采用新机器文本；人工改过的行保留人工文本，`box` 更新为新机器对应行框并集，`originLineIds` 重指向新基线 ID。
   - 剔除行在新机器结果中已变成完全不同正常文本（相似度低于阈值）时不再被误剔除。
   - 机器新增行/删除行导致 LCS 错位：LCS 仍对齐稳定行，补录行插入锚点后不漂移。
   - 旧行彻底消失导致人工行无法锚定：不静默丢弃，标记 `NeedsReview = true` 并累计 `orphanCount`；连续两次合并幂等（第二次不把 `NeedsReview` 人工行重复插入）。
3. 行快照与坐标测试（`MudAdmin.UnitTests` 文档抽取测试）：构造带 `/Rotate = 90` 的 PDF 与 mock OCR 行框，验证导出的 `DocumentLineSnapshot` 行框已逆映射到显示 pt 且在 `PageWidth/PageHeight` 内；含表格页导出表格组行明细且 `groupIndex` 与 `Sections` 下标对应；构造跨页连续表格的两页输入，断言 `CrossPageSectionMerger` 同步合并后 `SectionGroups` 仍与 `Sections` 一一对应（F5 回归）；断言 `CachedDocumentTextExtractor` 同内容二次抽取（缓存命中）返回的结果仍带完整 `LineSnapshot`（E11 回归）。
4. 存储与事务并发测试（参考模块现有 Store 测试模式，离线 SQLite 或既有测试基建）：
   - 草稿按页保存 CAS 冲突抛 `ConcurrencyConflictException`；把某页改回基线文本后自动从稀疏 `draft_json` 移除。
   - 非阻断内置发布事务：文档初始 `Ready`，发布过程中断言数据库其他连接读取 `Status` 仍为 `Ready` 且 `PublishedTargetId` 仍为旧目标；提交后变为新目标且旧分段已删、`proofread_applied_hash` 正确。
   - 外部向量 `proofread` Outbox 发布：在 `document.IndexGeneration` 不等于 `outbox.IndexGeneration` 的情况下仍能成功切换 `PublishedTargetId` 与 `IndexGeneration`；任务已被新任务 `superseded` 时拒绝切换且不进入死循环重试。
   - `ClaimVectorOutboxAsync` 的 `proofread` 分流：`document.IndexGeneration < outbox.IndexGeneration` 时仍能 claim 成功；`ProofreadTaskId` 指向的任务已 `superseded`/`failed` 时直接终态关闭 Outbox 行，不 claim、不重试（K2 回归）。
   - 分段查询按 `PublishedTargetId` 过滤：构造双 target 数据，断言仅返回当前已发布 target 的分段（K1 回归）。
   - 普通重跑 `ReprocessAsync` 把进行中的校对任务置 `superseded`；`keepProofread=false` 清空校对稿。
5. 命令/查询 Handler 测试：
   - `EditBit` 不足抛越权异常、跨库 `documentId` 查不到、无权限动作拒绝；校验器拒绝空行文本、超长文本、伪造 `originLineIds`。
   - `Publish` 命令事务内同时更新校对稿、任务表与文档 `proofread_sync_status`，并派发 `AiKnowledgeOcrProofreadRequestedEvent`。
6. Runner / Indexer 测试（mock 协作者）：验证不调用 `IDocumentTextExtractor`（跳 OCR）、`Restore` 模式不应用人工行、`EnhanceChunksAsync` 与 `EmbedTextsAsync` 正常调用、异常时只写 `proofread_sync_error` 不污染文档 `Status` 与 `LastError`。

#### 11.4.2 门禁与契约测试

- `backend` 下执行：
  - `./tools/contract-gate.ps1 -UpdateBaseline`（审查 diff 后）→ `./tools/contract-gate.ps1`（确认 OpenAPI/黄金报文/权限基线 + ArchTests 全绿）。
  - `./tools/gate.ps1`（Fast 全量：构建 + 全部测试 + 离线 `Category=Component` 集成测试）。
- 检查确认 `permissions.baseline.json` 中权限字符串集合无新增码；`CommentHygieneArchitectureTests`、`GodClassArchitectureTests`、`InfrastructureBoundaryTests`、`TransactionArchitectureTests`、`AuthorizationArchitectureTests`、`OperLogDeclarationArchitectureTests` 全绿。

#### 11.4.3 前端测试（Vitest + Vue Test Utils）

- `proofread-box-utils.test.ts`：pt → 百分比样式、像素拖拽矩形 → 显示 pt 框（含图片缩放比与左偏移）、两框并集、合并文本中英文空格规则、默认补录框页内收敛。
- `proofread-editor-model.test.ts`：改/并/剔/补/上下移动/重置本页后行序与 `originLineIds` 正确、表格锁定块转文本行后类型与组标识正确、被剔除集合推导正确、脏判定准确。
- `knowledge-ocr-proofread-drawer.test.ts`：
  - mock API 模块：打开后按返回 `items` 渲染行卡片与左页行框数；点击左侧行框触发右侧选中并高亮；编辑触发 1.5s 防抖自动保存（`vi.useFakeTimers()`）并更新 `version`。
  - 点击「保存并发布」先 flush 未保存脏页再调 `publish`，发布中显示进度徽标；服务端返回 `Version` 冲突时弹冲突提示且保留本地输入。
  - 切换页码请求对应 `page` 数据且不重复泄漏旧 objectURL（spy `URL.createObjectURL/revokeObjectURL`）；关闭抽屉清理所有 objectURL。
- 前端命令（cwd `frontend/`）：
  - 定向单测：`pnpm --dir admin exec vitest run src/views/ai-knowledge/components/__tests__/...`
  - 完整门禁：`pnpm lint && pnpm typecheck && pnpm test:unit`（按 AGENTS 交付定义必须全绿；`lint` 内含 `check:boundaries`、`check:i18n`、`check:api-drift`、`check:component-budgets`、`check:dict-hardcode` 等）。

---

## 12. 引用定位、既有契约与需求基线同步

### 12.1 分段查询与 `PublishedTargetId` 一致性（T1 强制改造项）

非阻断切换依赖「分段抽屉查询与召回查询读取的是同一目标代次」。**复评已核实：现状并未按代次过滤**——`GetAiKnowledgeDocumentChunksQueryHandler`（`Core/ReadModels/AiKnowledgeQueryHandlers.cs`）的 WHERE 只有 `KnowledgeId + DocumentId + IsVisible`，无 `PublishedTargetId`/`IndexGeneration` 条件。普通索引因切换时同步删旧分段而恰好只有一代，问题被掩盖；校对增量发布期间（新分段已插入、`PublishedTargetId` 尚未切换）抽屉会同时列出新旧两代分段。因此本节不再是「核对项」，而是 **T1 的强制改造 + 回归测试项**：

- 将 `GetAiKnowledgeDocumentChunksQuery` 的过滤改为 `VectorTargetId == document.PublishedTargetId`（Query Handler 先读文档行取 `PublishedTargetId`，再按该值过滤分段）；关键词搜索同口径叠加。
- 补单测：文档存在两个 `VectorTargetId` 的分段、`PublishedTargetId` 指向其一时，查询只返回指向该 target 的分段。
- 外部向量校对发布期间刻意不改 `document.IndexGeneration`（等 Outbox 切目标时才更新）；配合上述过滤后，发布途中打开「分段」仍看到旧版分段，切换后自动看到新版分段，绝不出现「看到一半未发布新分段」。

### 12.2 历史引用 `chunkId` 失效兜底

- 校对发布与正常索引发布会替换当前 `PublishedTargetId` 并物理删除旧 target 的 `AiKnowledgeChunk` 行，因此历史聊天记录/智能体引用里保存的旧 `chunkId` 在新代次可能查不到。
- 现有 `KnowledgeChunksDrawer.locate` 在 `{chunkId, pageSize: 1}` 查不到时会退化为只加载第 1 页分段。**另核实**：`AiKnowledgeDocumentReader.ReadChunkAsync` 按 `chunkId` 读取时也不限定 `PublishedTargetId`，旧 chunkId 被物理删除后自然返回「找不到出处」，无需改动读取逻辑；与 §12.1 的过滤修复叠加后，发布瞬间不会出现「引用能读到半成品新分段」的窗口。本方案顺手补齐小改（改动局限在分段查询 BO 与 `locate` 回退分支）：
  1. 分段查询参数 `AiKnowledgeChunkQuery`（或 `Chunks` action 入参 BO）尾部新增可选 `string? Keyword = null`（≤ 64 字符，模糊匹配分段正文，走参数化 `LIKE` 或现有 `LikeKeywordSearchDialect` 规则；排序仍固定 `ChunkNo` 并经 `OrderByMapper` 白名单）与 `int? PageNumber = null`（按 PDF 页码过滤）。OpenAPI 属纯新增可选参数。
  2. `KnowledgeChunksDrawer.locate` 在 `{chunkId, pageSize:1}` 未命中时：若引用上下文带 `snippet`，截取 snippet 中一段长度适中的纯文本（如前 24 个连续非空白字符，避开首尾省略号）作为 `keyword` 调分段接口搜索；找到目标段后按现有 `chunkNo` 估算页定位高亮；搜不到且有 `focus.page` 时跳到对应页，否则回退第 1 页并轻提示「原文已更新，引用位置可能已变化」。
  3. 同步补充 `KnowledgeChunksDrawer` 对应 Vitest 用例（保持现有已通过的下载/切换器/图标断言全绿）。

### 12.3 `docs/需求说明-06-AI知识库.md` 同步修改清单（实施同次改动）

按根 `AGENTS.md`「子文档与代码不一致时同次修正文档」要求，代码落地同一 PR 更新需求基线文档：

- FR-2.10：补充「人工 OCR 校对后按行结果重建 `Sections` 与同源 `fullText`，坐标强契约不变」一句。
- FR-2.14 / FR-2.19：补充引用 `chunkId` 因增量发布失效时的 `keyword` 文本搜索与 `page` 回退策略。
- FR-9.9 或新增小节（如 **FR-9.11 OCR 人工校对与非阻断增量更新**）：写明入口条件、权限复用 `EditBit + ai:knowledge:document:reprocess`、基线行快照、`draft/published` 双载荷、非阻断发布通道（`Status` 保持 `Ready`、原子切 `PublishedTargetId`）、源文件未变 LCS 合并保留人工校对、源文件变更重置、不可读页补录后移出未读出页。
- FR-9.8：注明抽取结果新增 `LineSnapshot` 随抽取缓存一并缓存，不改变缓存键口径（行快照是抽取结果固有部分，无需额外改键）。
- FR-13.1：`DigestSchemaVersion` 更新为 `5`，字段序列增加 `EffectiveProofreadHash`（人工生效载荷哈希或未校对常量 `"none"`），并说明「存在已生效人工校对且保留校对时跳过抽取前预短路，改为抽取合并后判 digest」。
- 若新增 Quartz 兜底任务：在 FR-8 或调度说明处补充 `aiKnowledgeOcrProofread` 兜底任务职责（60 秒扫描滞留任务，与事件即时派发互补）。

---

## 13. 实施任务拆解（单次版本内顺序交付，无老数据迁移阶段）

| 序号 | 任务包 | 主要产出 | 完成判定（门禁） |
| --- | --- | --- | --- |
| T1 | 契约与抽取层行快照 + 分段查询对齐改造 | `DocumentTextContracts.cs` 新增行快照 record 与 `DocumentTextResult.LineSnapshot`；`MudAdmin.Documents` 组装链路平行收集 `SectionSpanGroups`（含表格组行），并扩展 `CrossPageSectionMerger.Merge` 同步合并行组（F5）；旋转坐标用 `normalized.ToSource` 逆映射导出显示 pt 框；**强制把 `GetAiKnowledgeDocumentChunksQueryHandler` 改为按 `document.PublishedTargetId` 过滤（K1）**并在分段查询补 `Keyword`/`PageNumber` 可选参数 | `MudAdmin.UnitTests` 抽取行快照/旋转框坐标/跨页合并行组/缓存命中带行快照单测绿；分段查询双 target 过滤回归绿；坐标契约单测不回归 |
| T2 | 领域实体、显式映射与 3 个新 Store 端口 | 3 个 `AuditableEntity` 实体 + 常量类（状态值 PascalCase 常量、字符串值 snake/小写原样）+ `AiKnowledgeDocument` 4 新列与行为方法 + `AiKnowledgeVectorOutbox` 2 新列；`AiKnowledgeEntityMappings.cs` 全部显式映射（Position 不重复）+ 模块删除事务级联物理清理 3 子表；`IAiKnowledgeOcrSnapshotStore` / `IAiKnowledgeOcrCorrectionStore` / `IAiKnowledgeOcrPublishTaskStore` 及 Persistence 实现（遵守精确命名空间、构造 ≤6、不互注端口、方法 ≤12），`AiKnowledgeModule` DI 注册 | `dotnet build MudAdmin.slnx` 绿；`GodClassArchitectureTests`（G-GOD 端口与预算）、映射显式声明 ArchTests 全绿 |
| T3 | 核心纯函数：基线构建、文本重建与 LCS 合并 | `Application/OcrProofread/` 下 `AiKnowledgeOcrBaselineBuilder`、`ProofreadTextAssembler`、`ProofreadMergeService`（纯函数，零 IO、零时间读取、注释无 PRD/§/装饰线） | §11.4.1 中 1、2 两组全部单测绿（含真实 `KnowledgeChunker` 严格坐标验证） |
| T4 | 校对草稿/查询/发布命令与 `AiKnowledgeProofreadController` | `Application/Queries` + `ReadModels` 查询 Handler；草稿保存/丢弃/标记页/发布/恢复机器原文 `ITransactionalCommand` 及 Validators；`AiKnowledgeReprocess` 支持 `KeepProofread` 与重跑互斥取代任务；`AiKnowledgeProofreadController`（全部 `reprocess` 权限码 + `EditBit` + `[OperLog]` + 页图 `File` 返回）；`AiKnowledgeDocumentVo` 补字段与批量快照 `IN` 查询组装 `CanProofread` | 模块测试 Handler/Store 并发用例绿；`AuthorizationArchitectureTests`、`OperLogDeclarationArchitectureTests`、`TransactionArchitectureTests` 绿 |
| T5 | 非阻断索引发布存储与校对增量 Indexer | `IndexDigest` 升 `DigestSchemaVersion = 5` 并支持 `ComputeIndexDigestFromSha256`；`IndexChunkBuilder.ChunkForIndex` 参数解耦为 `(documentId, fileName)` 或 context record；`IAiKnowledgeIndexPublicationStore` 新增 `ReplaceProofreadChunksAsync` / `PrepareExternalProofreadAsync`；`AiKnowledgeVectorOutboxStore` 的 `PublishVectorOutboxAsync` / `ClaimVectorOutboxAsync` / `FailVectorOutboxAsync` 三处按 `PublishMode` 分流支持 `proofread`（K2：claim 按 `documentId + Ready + 任务有效性` 匹配、fail 只写 `proofread_sync_error` 不动主代次，防旧任务切换与死循环重试）；`IndexDocumentPreparer` 接入「保留校对合并 + 生效校对时跳过预抽取短路」；`AiKnowledgeOcrProofreadIndexer` 复用分块/增强/Embedding/媒体绑定 | Indexer 跳 OCR 与失败隔离单测绿、Outbox proofread 分支切换测试绿、digest 复用测试绿 |
| T6 | 异步派发四件套与宿主/配置接线 | `AiKnowledgeOcrProofreadRequestedEvent` + Handler + Channel；Jobs 项目 `AiKnowledgeOcrProofreadRunner` / `Dispatcher` / `AiKnowledgeOcrProofreadJob`（`[JobExecutor("aiKnowledgeOcrProofread", Group = "mudadmin")]`）与独立 DI 扩展方法；Worker / AiWorker / 合并 Worker / Api 组合根按现有索引调度形态接线；`appsettings.Shared.json` 与 `config.manifest.json`（如需）同步 | `ConfigManifestArchitectureTests`、`SchedulingConfigArchitectureTests`、`HostCompositionDiTests`、事件消费者 ArchTests 全绿；离线集成冒烟校对发布从 `pending` 到 `succeeded` |
| T7 | 管理端 API、编辑器组件与列表集成 | `api/ai/knowledge` 类型与函数；纯函数 `proofread-box-utils.ts` / `proofread-editor-model.ts` 与 `use-proofread-draft-sync.ts`；3 个 Vue 组件（`knowledge-ocr-proofread-drawer.vue` 抽屉壳、`proofread-page-canvas.vue` 左栏画布、`proofread-line-list.vue` 右栏行列表）+ 面板入口组合式函数 `use-proofread-entry.ts`；文档列表「校对」按钮、低置信标签入口与校对状态徽章、单条重跑「保留人工校对」勾选；`KnowledgeChunksDrawer.locate` 的 `keyword` 回退；i18n 中英文案 | 前端 Vitest 新用例与 `KnowledgeChunksDrawer` 既有测试全绿；`pnpm lint && pnpm typecheck && pnpm test:unit` 全绿 |
| T8 | 契约基线更新、需求基线文档同步与端到端验收 | 更新并人工审查 `openapi` 与 `permissions.baseline.json`；同步修改 `docs/需求说明-06-AI知识库.md`（§12.3 清单）；启动本地 Api + 执行端跑真实扫描 PDF 验证全链路 | `./tools/contract-gate.ps1` 与 `./tools/gate.ps1` 全绿；§14 验收标准 AC-1~AC-11 逐项人工/自动验收通过 |

> 任务 T1→T8 可在同一开发分支连续提交（按用户后续要求决定是否分批 commit/push），本 PRD 编写阶段只新增本文档，不改任何业务代码、不执行 git 提交。

---

## 14. 验收标准（可逐项核验）

| 编号 | 场景 | 验收标准（对应决策） |
| --- | --- | --- |
| AC-1 | 权限与可见性（D1） | 有 `EditBit` + `ai:knowledge:document:reprocess` 的用户在已完成索引的本地 OCR PDF 行看到「校对」；只有 `ReadBit` 或无 `reprocess` 权限码的用户看不到入口，直接调 API 被 `[RequirePermission]` 或 `accessGuard.EnsureAsync` 拒绝；`permissions.baseline.json` 中权限码字符串集合未新增任何权限码 |
| AC-2 | 机器先可用（D2 前半） | 新上传扫描 PDF 在首次索引完成后立即变为 `Ready` 且能召回原文（尽管包含 OCR 错字），无需等待任何人工校对即可问答引用 |
| AC-3 | 左右联动与四类编辑（D4） | 打开校对抽屉，左栏显示原页高清 PNG 与行框（低置信行橙色标识）；点击左栏行框右栏对应行滚动入视口并聚焦，点击右栏行左栏对应框高亮；支持改文本、与下一行合并（中文无空格直连/英文合理补空格）、剔除、补录（按钮默认框 + 左栏拖框 + 整页粘贴拆行）；修改行在左栏以绿色框区分 |
| AC-4 | 草稿不污染线上（D2） | 修改若干行后仅点「保存草稿」（或等自动保存完成），回到「分段」和「召回测试」检索原文：返回的仍是未改的机器旧文本；`proofreadStatus` 变为 `draft`，`proofreadAppliedHash` 不变 |
| AC-5 | 非阻断增量发布（D2 后半） | 点击「保存并发布更新」后：跳过 OCR 重识别（执行日志与抽取计数无新 OCR 调用）；发布期间文档主 `Status` 始终为 `Ready`、检索召回持续可用；完成后 `PublishedTargetId` 原子切换、`proofread_applied_hash` 更新、分段列表与召回测试返回修正后文本、被剔除的竖排噪声字串不再出现；外部向量存储下 `Syncing` 期间旧向量目标持续可召回，同步完成后切换并生成旧目标删除墓碑 |
| AC-6 | 不可读页人工补录 | 对 `unreadablePages` 中的页，用户通过补录或整页粘贴录入正确文字并发布：该页从文档 `unreadablePages` 提示中移除，录入文本可被检索召回并定位到该页 |
| AC-7 | 重跑默认保留人工校对（D3） | 源文件未变，对已有生效人工校对的文档分别执行「按库默认档位重新索引」与「切换更高档位（如 Enhanced）重新索引」（弹窗默认勾选保留人工校对）：任务完成后，已人工修改的行文本仍保留人工结果（未被机器重新识别覆盖回错字），未被人工修改的行可受益于新档位机器识别结果；`IndexDigest` 与校对增量发布口径一致 |
| AC-8 | 源文件变化不套旧坐标 | 文档源文件发生变更（`source_sha256` 或 `OssId` 变化）并重跑后：旧人工校对不被错误套用到新文件页面上，文档按新文件机器识别结果重建，校对状态重置并附中文说明注记 |
| AC-9 | 并发与重跑互斥安全 | 校对发布进行中发起普通重跑：普通重跑正常执行，旧校对任务最终不能把新索引覆盖回旧文本（任务标记 `superseded` 或发布 CAS 拒绝）；两浏览器同时编辑同一校对草稿，后提交旧 `Version` 者收到冲突提示且不覆盖先提交者 |
| AC-10 | 坐标契约与引用兜底 | 开启 `Ai:Rag:ChunkCoordinateStrict=true` 下，对任意改/并/剔/补组合后的发布，分块坐标契约零违规、索引成功；发布切换后使用旧 `chunkId` 的历史引用打开出处，能通过 `keyword`/`page` 回退定位到更新后的正文而非永远卡在第 1 页 |
| AC-11 | 审计与注释门禁 | 保存页草稿操作日志不包含整页 JSON 请求体、原页图响应不写入操作日志响应体；所有新端点有 `[OperLog]` 与权限码；后端 ArchTests（注释卫生 G-1~G-5、G-GOD 端口/预算/命名空间、事务、CQRS、时间、JSON、日志、配置清单、DI）全部通过 |

---

## 15. 风险登记与应对

| 风险 | 影响 | 缓解与兜底设计 |
| --- | --- | --- |
| 外部向量 `PublishVectorOutboxAsync` 改造影响主索引路径 | 高：改坏会导致正常索引向量无法切换目标 | `PublishVectorOutboxAsync` 入口第一行按 `outbox.PublishMode` 分流，`"index"` 分支逐字保留现有逻辑；为 `"proofread"` 写独立私有方法并补并发/幂等/死信终态单测，禁止两分支交叉执行 |
| 跨页合并表格或视觉转录 Section 使组与 Section 下标映射复杂 | 中：重建 `Sections` 漏组或重复拼文本 | 快照构建器（`AiKnowledgeOcrBaselineBuilder`）在生成快照时把跨页合并的 Section 行组收敛为一组（保证 `groupIndex` 与基线 `Sections` 下标严格一一对应），写专门单测覆盖跨页合并表格页 |
| LCS 对齐在机器重识别结果大改时匹配错位 | 中：人工行替换到错误的新机器行位置 | 相似度权重 + 顺序约束降低错配；匹配不到时标记 `NeedsReview = true` 黄标让用户在编辑器里一眼看到并手动确认/移动，绝不静默删除人工修改；编辑器「改动对照」Modal 可集中检查 |
| 表格行快照与表格 HTML 文本不完全一致 | 低：用户「解锁表格转文本」时看到的内容与预览表格略有差异 | 解锁按钮旁 Tooltip 明确提示「转为纯文本行后将按普通段落分块，不再保留表格 HTML 结构」；锁定状态下原 `Html` 完整保留，不擅自修改 |
| 大文档（如 300 页全部识别成碎字）快照 JSON 偏大 | 中：读写快照耗时增加、DB 单行较大 | 快照只在索引完成/重跑抽取时写一次，校对抽屉按页读取时 Store 反序列化后只投影当前页 `Items`（可配合内存短时缓存或直接把当前页投影逻辑放纯函数，300 页 JSON 反序列化为毫秒级）；8 MB 序列化护栏兜底 |
| 执行端未启动导致校对发布停在 `pending` | 中：用户误以为发布卡死 | 与现有索引一致：执行端（`jobworker+aiworker` 或合并 `mergedworker`）必须运行；前端当任务 `pending` 超过 2 分钟未完成时，在进度提示中追加「若长时间未更新，请确认知识库索引执行端正在运行」（本地部署 `Scheduling:ManageOnly=true` 的典型运维问题） |

---

## 16. 实施结果记录（v1.2）

本方案 T1~T8 已在当前开发分支完成。落地形态与本文档的差异已在正文同次对齐，汇总如下：

- **端点路径**：全部校对端点按 §12 接口表实现为 `/ai/knowledge/{id}/documents/{documentId}/proofread...`，工作区端点不带 `/workspace` 后缀。前端 API 层曾短暂写成 `{id}/proofread/{documentId}` 的错序路径，已修正并纳入 `pnpm check:api-drift` 守护（382 个静态端点全部命中基线）。
- **保存契约**：`SaveAiKnowledgeProofreadPageBo` 仅含 `{ version, items }`；前端不发送 `page`、`orderChanged`、`baseLineIds`，顺序变化与剔除集合由后端比对快照自动推导（§3.5 已按此改写）。
- **版本冲突**：新增共享错误码 `PROOFREAD_VERSION_CONFLICT`（`SharedKernel/Exceptions/ErrorCodes`），草稿 CAS 未命中与非法版本号两处抛出点携带该码；前端以 `isProofreadVersionConflict()` 结构化判定，不匹配错误文案（§3.5 已补）。
- **组件划分**：实际新增 3 个 Vue 组件（`knowledge-ocr-proofread-drawer.vue`、`proofread-page-canvas.vue`、`proofread-line-list.vue`）+ 面板入口组合式函数 `workspace/composables/use-proofread-entry.ts`（文档行「校对」按钮与低置信徽章共用打开动作）；T7 中「4 个 Vue 子组件」为规划口径，以此为准。
- **锁定表格只读行明细**：工作区 VO 附带 `tableLines`（`AiKnowledgeOcrProofreadTableLineVo`），锁定卡片可展示行数与置信度并支持一键转文本行，见 §3.4。
- **页图跟随**：打开工作区时先取 `currentPage` 再拉该页 PNG，避免不指定页码时固定取第 1 页造成图文错位。
- **测试补充**：除 §11.4.3 列出的用例外，新增 `use-proofread-draft-sync.test.ts`（防抖自动保存、`flush` 立即落库、版本回写、冲突错误码判定），并为 `documents-panel.test.ts` / `document-actions.test.ts` 同步「重跑默认保留人工校对」的第 4 参断言。
- **需求基线同步**：`docs/需求说明-06-AI知识库.md` 已按 §12.3 清单同批更新——FR-2.10 补「校对发布后按行结果重建 `Sections` 与同源 `fullText`」，FR-2.14 / FR-2.19 补 `chunkId` 失效时 `keyword` 搜索 + `page` 回退，FR-9.8 注明 `LineSnapshot` 随抽取缓存、不改键口径，FR-13.1 升 `DigestSchemaVersion=5` 并登记 `EffectiveProofreadHash` 及「保留校对跳预短路、合并后再判 digest」，新增 FR-9.11（入口条件、权限复用、基线行快照、双载荷、非阻断发布、LCS 保留/源文件变更重置、不可读页补录移出诊断）与 FR-8.8（`aiKnowledgeOcrProofread` 每 60 秒兜底扫描）。

### 16.1 门禁结果

- 后端：`./tools/contract-gate.ps1 -UpdateBaseline` 重写契约基线——OpenAPI 新增 8 个校对端点（纯新增），`permissions.baseline.json` 登记 `AiKnowledgeProofreadController.*` 8 项且权限码字符串集合未变；复跑 contract-gate 与 `./tools/gate.ps1`（Fast）全部通过（ArchTests 288、ContractTests 180×2、模块/单元/离线集成共 6000+，0 失败；新引入编译告警已清零）。文档同步收尾后再复验：`dotnet build MudAdmin.slnx` 0 错误且无新增告警；`./tools/contract-gate.ps1` 退出码 0；AIKnowledge 校对相关单测 32×2 通过。
- 前端：`pnpm check:api-drift` / `check:permissions` / `check:i18n` / `check:component-budgets` / `check:dict-*` 通过；三端 `vue-tsc` 零错误；admin AI 知识库 211 个用例全绿（含 3 份新增测试文件共 28 个用例）。
- 工作区遗留（非本方案引入，随对应任务收口）：`packages/ai/src/views/components/chat-composer.vue` 与其未跟踪测试的改动造成 app 侧 1 个用例失败及 stylelint/eslint 报错；另有若干历史 CRLF 文件不满足 prettier 检查。本方案涉及的全部文件均已通过 eslint / stylelint / prettier。

### 16.2 验收对照

AC-1~AC-11 中可由自动化覆盖的部分已随上述单测与门禁验证；AC-5 / AC-7 / AC-9 / AC-10 依赖真实扫描 PDF、执行端与双浏览器并发场景，仍需按 §14 在本地起 `MudAdmin.Api` + `MudAdmin.JobWorker` / `MudAdmin.AiWorker` 后逐项人工核验，本记录不代替该步骤。

---

## 附：实施者避坑速查（精简版）

1. 别把校对发布挂到 `ReprocessAsync`/`Claim` 上（会把 `Status` 改非 `Ready`，检索立刻查不到）。
2. 别把 `SourceKind = "manual"` 当「人工改文本」（它是 `manual` 切块预设枚举位）。
3. 行框务必用显示 pt（`ToSource` 逆映射），前端用百分比叠 `<img>`，不要拿归一化像素或 OCR 内部 144 DPI 像素直接画到 150 DPI 页图上。
4. 重建 `fullText` 只用 `string.Join("\n", sections.Select(s => s.Text))`，别手动拼段落 `\n\n` 导致 `SectionRegions` 长度自检抛错。
5. 新 Store 类文件即使在 `Persistence/SubDir/` 下，命名空间也必须写 `namespace MudAdmin.Modules.AiKnowledge.Persistence;`，构造函数参数 ≤6 且不注入其它 `IAiKnowledge*` 端口，接口方法 ≤12。
6. 纯函数放 `Application/OcrProofread/`，别往 `Application/Chunking/` 加未登记进 `KnowledgeTypeBudgets` 的新类，也别给 `ChunkCoordinateContract.cs`（70 行预算）加代码。
7. 后端 `.cs` 注释里绝不写 `PRD-35`、不写 `§`、不写装饰线，不出现 `DateTime.Now`、`new JsonSerializerOptions`、裸 `logger.LogXxx`。
8. 只改本方案列出的范围，不顺手重构无关模块；`KnowledgeChunksDrawer` 已稳定的标题栏/下载布局不动。
