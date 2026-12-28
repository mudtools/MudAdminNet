# PRD-38 · 知识图谱动态建模与结构化数据源入图功能完善方案

> 定位：本仓 AI 知识库的检索主链（摄入、解析/OCR、分块、向量化、混合检索、召回、引用）已按需求基线建成并通过验收，当前短板集中在**图谱的建模深度**与**结构化业务数据的接入通道**两处：图谱实体只是扁平「名词表」，无法承载属性；业务数据库中的事实数据只能在对话里临时查询，无法沉淀为可引用、可检索的知识对象。本方案面向这两处短板做一次到位的功能增强，复用既有邻接表图谱、知识编译链、导航工具、只读数据源通道与收益闸门，不重复已立项能力。

| 项 | 内容 |
| --- | --- |
| 文档版本 | v1.0（2026-12-28） |
| 角色 | 产品经理 + 系统架构师（联合评审待高级程序员 / 质量保障会签） |
| 状态 | 待评审立项 |
| 适用代码 | `backend/modules/AIKnowledge/{Api,Core,Jobs}`、`backend/framework/MudAdmin.Api.Contracts/Ai/*`、`backend/framework/MudAdmin.AI/*`、`backend/framework/MudAdmin.Application/Ai/Ports/*`、`backend/framework/MudAdmin.Persistence.FreeSql/Persistence/Repositories/Ai/*`、`backend/framework/MudAdmin.Domain/AI/SysAiDataSource.cs`、`backend/config.manifest.json`、`backend/appsettings*.json`、前端 `frontend/packages/{contracts,ai,foundation}` 与 `frontend/admin/src/views/ai-knowledge/**` |
| 前置依据 | `PRD-35` v1.1（FR-D 图谱本体）；`PRD-37` v1.1（Claim 语义合并与证据门）；`docs/需求说明-06-AI知识库.md` FR-3/FR-15/FR-16/FR-17/FR-18；`docs/PRD/RAG能力完善方案.md`；本仓源码现状取证（见附录 A） |
| 约束前提 | **项目未发布**：不兼容历史数据、不保留过渡双轨、不维护旧配置键/旧产物；允许 CodeFirst 重建表结构；digest 一次升版并要求全量重编 |

---

## 0. 背景与承接关系

### 0.1 背景结论

本仓知识库已完成「文档 → 分段 → 向量 → 混合检索 → 引用」的完整闭环，并在编译链上提供结构树、页索引、Wiki、实体/关系、本体断言与导航工具。但从代码现状看，仍有两处明确短板：

1. **图谱建模过浅**：实体仅承载名称、类型、别名与描述，没有属性维度，实体类型也是固定枚举语义；图谱能回答「有哪些概念」，不能回答「某实体的金额/日期/状态是什么」，也无法按属性做结构化筛选。
2. **结构化数据未入知识体系**：平台已有只读数据源与 `query_sql` 能力，但结果只在单次对话中消费，没有沉淀为图谱实体/关系或可引用的知识块，「文档知识 + 业务数据」的混合问答缺少一条腿。

这两处短板恰好都可以在既有关系库邻接表图谱与只读数据源通道上补齐，不需要引入重型图数据库，也不需要改动已验收的检索融合主链。

### 0.2 承接关系（避免重复计功）

| 能力 | 归属 | 本文动作 |
| --- | --- | --- |
| 实体/关系邻接表、本体断言、编译状态与 digest、图谱工具（`graph_explore`/`traverse_ontology`/`navigate_tree`）、按库灰度与收益闸门 | PRD-35 FR-D（已验收） | **复用**；本文只扩展实体行的属性承载与 schema 声明面，不改邻接表与工具协议 |
| 实体语义合并（相似候选 + LLM 裁决 + 别名回写）、Claim 原子事实与逐字证据门、编译 LLM 缓存 | PRD-37 FR-3（已实施） | **前置依赖**：结构化来源的证据登记必须挂在 Claim 的 `unverified` 分支下，禁止新开第二套证据口径 |
| 分块、索引流水线、混合检索（WeightedSum/RRF/Knn）、父子提升、权限下推 | PRD-RAG-01 / AI知识库方案 | **不动**；结构化来源若产出合成块，只允许走独立通道进入重排，不参与主融合打分 |
| 动态实体属性 schema（库级类型/属性声明 + JSON 落地 + 脱敏） | **本文 FR-A** | 新增 |
| 结构化数据源映射入图（任务/增量/幂等/运行台账） | **本文 FR-B** | 新增 |
| 抽取任务运行控制台（管理端最小面） | **本文 FR-C** | 新增（依附 FR-B） |

### 0.3 差距清单（全部为代码事实，证据见附录 A）

| 编号 | 类型/优先级 | 差距（代码事实） | 影响 |
| --- | --- | --- | --- |
| G-01 | 建模缺口 / P0 | 实体只有 `name/type/normalized/aliases_json/description/embedding_ref`，无属性承载列；`AiKnowledgeEntityType` 为固定枚举语义，库级无法扩展类型 | 图谱退化为「名词表」，无法回答带属性的问题（如"某客户合同金额/到期日"），检索也无属性维度 |
| G-02 | 建模缺口 / P0 | 无库级「实体类型 → 属性」声明面；抽取结果 schema 不可治理，属性缺失/类型漂移只能靠人工比对 | 属性抽取质量不可控、不可复现，跨库无法对齐口径 |
| G-03 | 能力缺口 / P0 | 结构化业务数据（DB 表/视图）只能经 `query_sql` 在对话中临时查询，无法沉淀为图谱实体/关系，也没有与知识编译、检索消费的任何接线 | 「文档知识 + 业务数据」的混合问答缺一条腿，长程多跳无从谈起 |
| G-04 | 证据缺陷 / P0 | 证据链只接受 `chunkId`；结构化来源没有「来源行引用」概念，若强行复用 `chunkId` 必然伪造引文 | 违反 FR-4「引用三方一致」，破坏可信度底线 |
| G-05 | 可观测缺口 / P1 | 图谱/本体抽取复用 `ai_knowledge_compile_state`，但没有「按来源、按次」的运行台账（行数读/写/跳过/失败、耗时、增量水位） | 结构化任务失败无法归因，运维只能翻日志 |
| G-06 | 安全缺口 / P1 | 数据源通道已具备只读/加密/SSRF，但缺少「属性值敏感级」标记与读取侧统一脱敏约定 | 入库即可能把 PII/商业敏感字段灌进图谱并被检索原样返回 |

---

## 1. 目标与非目标

### 1.1 目标

1. 让图谱实体从「名词」升级为「带类型属性的一阶对象」：库级声明式 schema，写入校验、读取脱敏、检索可用。
2. 打通「业务数据库 → 知识图谱」的只读映射通道，产出实体、关系与可选合成块，纳入编译 digest 与收益闸门。
3. 全程复用既有安全底座：`sys_ai_data_source`（AES 加密凭证、`ReadOnly` 硬门禁、公网地址校验）、权限四动作位、数据范围裁剪。
4. 一步到位：表结构重建、digest 升版、旧路径同窗口删除，无过渡双轨。

### 1.2 非目标（明确不做）

| 不做 | 原因 |
| --- | --- |
| 引入 Neo4j / Nebula / 任何独立图数据库 | 需求 06 FR-17.3 明确「不建重型图数据库」；邻接表 + 语义合并已满足当前规模，收益闸门（FR-17.7）未达标前不引入 |
| 摘要树、超边展开、多引擎检索适配等未立项的图扩展范式 | 与本文范围无关，本期不扩散 |
| 通用 ETL / 数据仓库 / 跨库联邦查询 | 超出知识库边界；只做「只读表/视图 → 图谱行」的单向映射 |
| 改动 WeightedSum/RRF/Knn 主融合公式 | 融合算法已验收；结构化合成块只走独立候选通道 |
| 让结构化来源直接覆盖实体库（全量替换） | 结构化映射是 **upsert 语义**，禁止 truncate/重建库实体；删除只允许软删墓碑 |

---

## 2. 角色与场景（产品经理视角）

| 角色 | 场景 | 本文交付 |
| --- | --- | --- |
| 知识运营 | 「把 CRM 客户表导入知识库，客户带上行业/等级/到期日属性，之后问答能按属性筛选」 | FR-A schema 声明 + FR-B 结构化映射任务 + 管理端控制台 |
| 数据分析师 | 「问『A 客户近 30 天工单』时，答案要能引用到具体业务行，而不是模型编的」 | FR-B.4 证据 `source_ref` + 前端引用渲染 |
| 智能体配置者 | 「只在图谱收益达标后，才允许该库启用结构化合成块参与检索」 | FR-B.7 收益闸门 + 库级开关 |
| 运维 | 「昨天结构化任务失败 200 行，要看到原因和增量水位」 | FR-C 运行台账 + 指标 + 失败分类 |

**价值排序（PM 裁决）**：先补 G-04（证据可信）与 G-03（数据通道），再补 G-01/G-02（建模与治理），最后做 G-05/G-06（可观测与脱敏的产品化打磨）。结构化合成块默认关闭，仅在收益闸门达标后按库开启。

---

## 3. 功能需求（EARS）

### 3.1 FR-A 动态实体属性建模

| 编号 | 需求 | 规则 |
| --- | --- | --- |
| FR-A.1 | 库级实体类型目录 | 新增库级实体类型目录（独立表 `ai_knowledge_graph_entity_type`）：`{type, displayName, description, color}`；`type` 库内唯一、全局不强制唯一；写入实体时 `type` 必须命中目录，未声明类型拒绝写入并记 `unknown_entity_type` 事件 |
| FR-A.2 | 库级属性定义 | 新增表 `ai_knowledge_graph_attribute_def`：`(knowledge_id, entity_type, attr_key)` 唯一；字段含 `data_type`（string/number/date/bool/enum/json）、`required`、`enum_values_json`、`sensitive`、`searchable`、`facetable`、`description`。属性 key 采用 `snake_case` 规范，保存前统一小写归一 |
| FR-A.3 | 实体属性承载 | `ai_knowledge_entity` 增列 `attributes_json`（≤ 32KB）、`source_kind`（text/structured）、`source_ref`（结构化主键哈希，≤128）、`source_task_id`。写入前按 FR-A.2 校验：类型不符 → 该行整行拒绝并计入 `skipped`（不静默丢弃其他行）；未知属性 → 忽略并记 Warning；`sensitive=true` 的值原样入库但读取侧必须掩码 |
| FR-A.4 | 唯一性与幂等 | 唯一键保持 `(knowledge_id, normalized_name, type)`；结构化 upsert 追加 `(knowledge_id, source_ref)` 作为幂等键，二者冲突时**以结构化行为准**（结构化是事实来源），文本抽取产生同名实体时合并属性而非新建 |
| FR-A.5 | 属性参与检索 | `searchable=true` 的属性值进入既有全文索引（SQLite FTS5 trigram / PG pg_trgm / LIKE 方言，复用 FR-11 关键词链路）；`facetable=true` 支持召回测试页与元数据过滤器聚合；属性过滤表达式复用 `AiMetadataFilterValidator` 白名单语法，禁止裸 JSON 路径注入 |
| FR-A.6 | 属性脱敏 | 读取路径统一经 `SensitiveDataMasker`：`sensitive=true` 或命中既有敏感模式（手机/邮箱/身份证/银行卡）的值掩码；掩码后的值仍可用于展示与匹配，但**不得**进入 LLM prompt 原文（复用 PRD-35 §11.2 的脱敏 + 不可信内容边界包裹） |
| FR-A.7 | schema 变更治理 | 新增/删除属性定义或实体类型 → 编译 digest 升版并要求该库全量重编；属性定义本身**不**触发索引 digest（不影响分段） |
| FR-A.8 | 结构化属性抽取 | LLM 抽取端口的实体结果新增 `Attributes`（`IReadOnlyList<KeyValuePair<string,string>>`），实现位于 `MudAdmin.AI`；schema 未声明时仍抽取但不落库（只记 trace），避免脏数据 |

### 3.2 FR-B 结构化数据源入图

| 编号 | 需求 | 规则 |
| --- | --- | --- |
| FR-B.1 | 映射任务实体 | 新增 `ai_knowledge_struct_task`：`knowledge_id`、`data_source_id`（逻辑引用 `sys_ai_data_source`，不建物理外键）、`name`、`target_entity_type`、`mode`（full/incremental）、`incremental_key`（可空）、`watermark`（末次水位）、`query_sql`（SELECT-only，允许命名参数如 `@watermark`）、`pk_columns_json`、`attribute_map_json`（列 → attr_key，附类型转换 hint）、`relation_map_json`（列/子查询 → relation_type + 目标实体列）、`row_filter`（可空谓词模板）、`max_rows_per_run`（≤ 10000）、`enabled`。任务 CRUD 权限复用 `ai:knowledge:edit`；查询复用 `ai:knowledge:query`；**不新增权限码** |
| FR-B.2 | 端口归属 | 新增契约 `AiKnowledgeStructContracts.cs`：`IStructuredGraphIngestExecutor`（执行一次任务，返回 `AiKnowledgeStructRunResult`）、`IAiKnowledgeStructTaskStore`。实现位于 `AIKnowledge.Core`（编排）+ `Jobs`（Quartz 触发）；数据源读取复用 `IAiSqlQueryService`，**禁止**在模块内直连 `sys_ai_data_source` 表 |
| FR-B.3 | 执行安全与门禁 | 每次执行顺序固定：解析任务 → 校验 `dataSourceId` 存在/启用/`ReadOnly=true`（复用 `SysAiDataSource.ReadOnly` 硬门禁）→ `AiSqlGuard.EnsureReadOnly(query_sql)` → 主机公网校验（SSRF）→ 分批（默认 200 行/批）读取 → 逐批映射 → 单事务 upsert 实体/关系/水位。任一批失败：整任务转 `Failed`，已写入批次保留并记 `partial=true`，**禁止**为「干净失败」回滚已写行（幂等重跑可修复） |
| FR-B.4 | 幂等与增量 | 实体幂等键 `(knowledge_id, source_ref)`；`source_ref = SHA256(pk1\x1fpk2…)` 取前 32 位十六进制。增量模式按 `incremental_key > watermark` 过滤，成功后原子推进水位（CAS，冲突则重跑本批）。源行消失处理：`full` 模式下超出行集合的既有实体置 `tombstone=true`（软删，不进检索、不物理删）；`incremental` 模式不推断删除 |
| FR-B.5 | 产物形态 | ①实体行（`attributes_json` + `source_ref`）；②关系行（复用 `ai_knowledge_relation`，两端必须已是实体；无法解析目标实体的关系计入 `skipped_relations`）；③可选合成块：仅当库级 `structured_chunk_enabled=true` 且 `Ai:Rag:Compile:StructSource:SyntheticChunkEnabled=true` 时，按「一行一块」生成 `source_kind=structured` 的分段，**其 evidence 使用 `source_ref`**，且合成块**不进入 WeightedSum/RRF/Knn 主融合**，只作为 `rerank` 阶段的补充候选并由 DecisionJudge 统一裁决 |
| FR-B.6 | 证据与引用 | 检索/导航返回结构化来源时必须携带 `sourceRef` + `sourceTaskId` + 主键值（主键值按 FR-A.6 判断是否脱敏）；前端引用渲染为「来源：{任务名} · 记录 {pk}」，**禁止**渲染成 PDF 页码/原文段落 |
| FR-B.7 | 收益闸门 | 沿用 FR-17.7：`MinMultiHopRatio=0.2`、`MinAnswerQualityLift=0.1`、`MinCitationAccuracy=0.6`；新增 `MinStructCitationAccuracy=0.7`（结构化引用准确率，评测集由 `AiEvalService` 提供）。未达标 → 该库 `structured_chunk_enabled` 保持 `false`，仅保留图谱实体供 `graph_explore` 使用 |
| FR-B.8 | 并发与预算 | 单库并发任务数 ≤ `Ai:Rag:Compile:StructSource:ConcurrentTasks`（默认 2）；单任务墙钟 ≤ `TimeoutSeconds`（默认 300s，超时终止并释放）；单任务行数 ≤ `MaxRowsPerRun`；写入量受既有容量护栏口径约束 |

### 3.3 FR-C 抽取任务控制台（管理端最小面）

| 编号 | 需求 | 规则 |
| --- | --- | --- |
| FR-C.1 | 库级「图谱建模」面板 | 知识库工作台新增 Tab：①实体类型目录 + 属性定义（增删改，变更即时提示"将触发全库重编"）；②结构化任务列表（启停/立即执行/上次结果摘要）；③运行历史分页（开始/结束/耗时/读行数/写行数/跳过/失败/水位） |
| FR-C.2 | 失败可读 | 失败原因使用既有错误码体系（复用 `AiKnowledgeCompileErrorCodes` 风格），区分：SQL 非法 / 数据源不可达 / 主机非公网 / 行映射失败 / 目标实体缺失 / 容量超限；不向用户透底层异常文本 |
| FR-C.3 | 进度与刷新 | 运行中任务展示阶段与百分比（复用 FR-2.22 权重口径），轮询仅在存在运行中任务时启动，页面隐藏暂停；加载失败与真空态可视区分（沿用 FR-2.12 口径） |
| FR-C.4 | 权限与边界 | 面板操作复用 `ai:knowledge:edit`（写）/`ai:knowledge:query`（读）；APP 端不开放；共享包不新增硬编码权限码 |

---

## 4. 系统架构设计

### 4.1 分层落点（严格遵守模块依赖矩阵）

| 层 | 落点 | 内容 |
| --- | --- | --- |
| Contracts | `MudAdmin.Api.Contracts/Ai/AiKnowledgeGraphContracts.cs`（扩展）、新增 `AiKnowledgeStructContracts.cs` | schema VO、任务/运行 VO、`IStructuredGraphIngestExecutor`、`IAiKnowledgeStructTaskStore`、属性抽取结果契约 |
| Domain | `AIKnowledge/Core/Domain/` | `AiKnowledgeEntityTypeCatalog`、`AiKnowledgeAttributeDefinition`、`AiKnowledgeStructTask`、`AiKnowledgeStructRun`、`AiKnowledgeEntity`（扩列）、`AiKnowledgeEntityAttributeSet`（值对象 + 校验） |
| Core/Application | `Application/Compilation/Graph/`、`Application/StructIngest/` | 校验器、映射求值器、upsert 服务、增量水位服务、幂等键计算 |
| Core/ReadModels | `ReadModels/AiKnowledgeOpsQueryHandlers.cs`（扩展） | 任务/运行/schema 查询，权限下推复用 `ApplyDataPermissionAsync` |
| Core/Persistence | `Persistence/AiKnowledgeEntityMappings.cs`（扩展）、新增 struct 映射 | 显式映射，漏配启动失败 |
| Jobs | `AIKnowledge/Jobs/AiKnowledgeStructIngestJob.cs` | Quartz 触发（复用 `Platform.Scheduling`），单飞 + 租约 |
| MudAdmin.AI | `AI/...` | `IAiKnowledgeEntityAttributeExtractor`（属性抽取）、prompt 模板 |
| Persistence.FreeSql | 无需改动（`IAiSqlQueryService` 已实现） | 如需批量读取优化，仅在 `MudAdmin.Application.Ai.Ports` 扩展契约，实现仍在 FreeSql |
| 宿主装配 | `hosts/MudAdmin.Worker/Composition/WorkerCompositionExtensions.cs`、`hosts/MudAdmin.Api/Composition/ApiCompositionExtensions.cs` | 端口→实现注册，Scoped/Singleton 语义遵守 `HostCompositionGuard` |

> 硬约束复述：`AIKnowledge.Core` 不引用 `MudAdmin.AI`（端口在 Contracts，实现经 DI 注入）；模块间只经 Contracts 集成事件通信；不直写他模块表。

### 4.2 数据模型（CodeFirst 自动同步，全部 `AuditableEntity`/`LogicalDeleteEntity`，映射显式登记）

| 表 | 关键字段 | 说明 |
| --- | --- | --- |
| `ai_knowledge_entity`（扩展） | + `attributes_json`、+ `source_kind`（text/structured）、+ `source_ref`、+ `source_task_id`、+ `tombstone` | 唯一键保持 `(knowledge_id, normalized_name, type)`；新增幂等唯一键 `(knowledge_id, source_ref)`（仅 structured 非空） |
| `ai_knowledge_graph_entity_type`（新增） | id, knowledge_id, type, display_name, description, color | 库级实体类型目录；唯一 `(knowledge_id, type)` |
| `ai_knowledge_graph_attribute_def`（新增） | id, knowledge_id, entity_type, attr_key, data_type, required, enum_values_json, sensitive, searchable, facetable, description | 库级属性定义；唯一 `(knowledge_id, entity_type, attr_key)` |
| `ai_knowledge_struct_task`（新增） | id, knowledge_id, data_source_id, name, target_entity_type, mode, incremental_key, watermark, query_sql, pk_columns_json, attribute_map_json, relation_map_json, row_filter, max_rows_per_run, enabled | 结构化映射任务 |
| `ai_knowledge_struct_run`（新增） | id, task_id, knowledge_id, status(running/success/failed/partial/cancelled), started_at, finished_at, rows_read, rows_written, skipped, failed_count, watermark_after, error_code, error_message | 运行台账；单任务并发单飞由状态 CAS 保证 |
| `ai_knowledge_relation`（复用） | 不变 | 结构化关系直接复用邻接表 |
| `ai_knowledge_compile_state`（扩展） | stage 增 `graph_attributes` / `struct_ingest` | 编译状态覆盖新阶段 |

### 4.3 digest 策略

- **编译 digest**（`AiKnowledgeCompileDigest.CurrentVersion`）：由当前版本 **+1**，纳入「属性 schema 版本 + 结构化任务映射版本 + 抽取模型规格」。升版后旧产物自然失效，提供整库重编端点，不做旧产物兼容读取。
- **索引 digest**（`IndexDigest`）：仅当库级 `structured_chunk_enabled=true`（即产出合成块）时纳入结构化来源版本；未启用库**不**升索引 digest，避免无谓重编。
- 与 PRD-37 的 digest 升版串行执行：本方案落地时以最终合并后的版本号一次性发布，避免两次全量重编。

---

## 5. 配置清单（须同步 `backend/config.manifest.json`）

| 配置节/键 | 默认 | level | 说明 |
| --- | --- | --- | --- |
| `Ai:Rag:Compile:GraphAttributes:Enabled` | false | decision | 动态实体 schema 与属性抽取总开关（按库覆盖） |
| `Ai:Rag:Compile:GraphAttributes:MaxTypesPerKnowledge` | 50 | wiring | 单库实体类型上限（防爆） |
| `Ai:Rag:Compile:GraphAttributes:MaxAttributesPerType` | 64 | wiring | 单类型属性上限 |
| `Ai:Rag:Compile:StructSource:Enabled` | false | decision | 结构化入图总开关（按库覆盖） |
| `Ai:Rag:Compile:StructSource:ConcurrentTasks` | 2 | wiring | 单库并发任务数 |
| `Ai:Rag:Compile:StructSource:BatchSize` | 200 | wiring | 单批读取行数 |
| `Ai:Rag:Compile:StructSource:MaxRowsPerRun` | 10000 | wiring | 单任务行数上限（硬拒超限，不静默截断） |
| `Ai:Rag:Compile:StructSource:TimeoutSeconds` | 300 | wiring | 单任务墙钟 |
| `Ai:Rag:Compile:StructSource:SyntheticChunkEnabled` | false | decision | 结构化合成块总开关（须与库级开关 AND） |
| `Ai:Rag:Compile:StructSource:WatermarkConflictRetry` | 3 | wiring | 增量水位 CAS 冲突重试次数 |
| `Ai:Graph:MinStructCitationAccuracy` | 0.7 | wiring | 结构化引用准确率闸门 |

> 落地要求：新键必须出现在 `config.manifest.json` 对应 `entries[].keys`，consumer 写清类名与后果；`appsettings.Shared.json` 只放跨宿主公共键，宿主差异键放各 `appsettings.json`；禁止裸读（`ConfigConsumptionArchitectureTests` 守护）。

---

## 6. 权限与安全

1. **权限码零新增**：面板与端点复用 `ai:knowledge:edit` / `ai:knowledge:query` / `ai:knowledge:document:list`；若确需独立码，先更新 `backend/tests/MudAdmin.ContractTests/Baselines/permissions.baseline.json` 再重新生成前端权限码。
2. **凭证**：连接串复用 `sys_ai_data_source.ConnectionSecret` 的 `[EncryptField(Algorithm=Aes)]` 加密列；任何接口不回传明文（空值表示保持原值的语义沿用）。
3. **执行门禁**：`ReadOnly=false` 的数据源一律拒绝；SQL 仅 SELECT（`AiSqlGuard.EnsureReadOnly` 词法门在最前，非法不产生出站）；网络型数据源必须公网。
4. **数据范围**：任务/运行查询叠加 `ApplyDataPermissionAsync`；越权行等价不存在（防 IDOR）。
5. **脱敏**：`sensitive=true` 属性与命中敏感模式的值，在检索返回、工具 payload、LLM prompt 三处一致掩码。
6. **证据可信**：结构化来源**不得**伪造 `chunkId`；合成块的 evidence 使用 `source_ref`，工具协议新增 `sourceKind/sourceRef` 字段（OpenAPI schema 只增不改）。
7. **出站**：新增出站目标（如将来支持 HTTP 数据源）必须走 `OutboundPolicyGuard`，禁止自建白名单读取。
8. **时间**：所有时间戳用 `TimeProvider`，UTC 持久化；水位比较使用数据库列的类型语义（date/datetime），避免字符串比较。

---

## 7. 一步到位重构策略

1. **表结构**：未发布，直接重建上述新表与扩列；不写迁移脚本、不保留旧列兼容读取。
2. **旧路径删除**：固定实体类型枚举若被目录表替代，同窗口删除枚举定义与引用点；属性抽取的临时字典传递方式收敛为强类型 `AiKnowledgeEntityAttributeSet`。
3. **配置键**：新增键一次到位；废弃键（若有）同窗口从 manifest 与 appsettings 删除，不保留别名。
4. **digest**：编译 digest 升版一次，索引 digest 按需升版；老产物在全量重编完成前，`graph_explore` 等工具对旧产物返回 `not_compiled` 并回退文本检索（沿用既有降级语义，不做双读）。
5. **前端**：新增面板与既有「召回与自验」Tab 共用组件，避免复制实现（`pnpm check:dup` 守护）；视图文件超过组件预算时按既有流程拆分登记。

---

## 8. 实施工作包与顺序

| 工作包 | 交付 | 关键前置 | 独立验证 |
| --- | --- | --- | --- |
| **W1 建模内核** | 实体类型目录 + 属性定义表/领域模型 + 校验器 + 实体扩列 + 映射 + 编译 digest 升版 | 无 | 模块单测（SQLite 内存库）：schema 校验、类型拒绝、未知属性忽略、脱敏 |
| **W2 属性抽取** | `IAiKnowledgeEntityAttributeExtractor`（MudAdmin.AI）+ 编译链接入 + 缓存（复用 PRD-37 编译缓存端口） | W1 | Fake extractor 单测 + 降级不阻断用例 |
| **W3 结构化通道** | 任务实体/端口/Jobs 执行器/增量水位/幂等 upsert/运行台账/合成块（默认关） | W1；`IAiSqlQueryService` 复用 | 集成测试：SQLite 源库 → 图谱实体/关系；幂等重跑；失败分类；超时 |
| **W4 检索消费** | 属性进关键词索引与元数据过滤；`graph_explore` 输出属性；结构化引用协议与渲染；收益闸门评测接线 | W1/W3；PRD-37 Claim 证据分支 | 召回测试页属性筛选；引用三方一致用例；评测集收益报告 |
| **W5 控制台与三端** | 管理端「图谱建模」面板；运行历史；phase 帧；i18n | W1/W3 契约 | 前端单测 + `pnpm check` + 组件预算 |
| **W6 可观测与门禁** | 指标（`TelemetryNames` 集中登记）、manifest、权限基线、需求文档修订 | 各工作包 | `gate.ps1` Fast/Full + `contract-gate.ps1` |

依赖关系：W1 → W2/W3（并行）→ W4 → W5；W6 贯穿。

---

## 9. 测试与验收（DoD）

### 9.1 测试矩阵

| 层 | 用例 |
| --- | --- |
| 单元 | schema 校验（类型/必填/枚举/未知属性/超长）；属性脱敏（四种敏感模式 + 显式 sensitive）；幂等键计算（复合主键顺序稳定）；水位比较（跨时区/类型）；映射求值（列缺失/类型转换失败） |
| 集成（离线 Component） | SQLite 源库端到端：建任务→执行→实体/关系落库→重跑零增量→源行删除→tombstone；数据源 `ReadOnly=false` 拒绝；非法 SQL 拒绝且不产生出站；非公网主机拒绝；超行数硬拒；超时终止；并发任务闸门 |
| 检索 | 属性进入 FTS/trgm 后可被关键词命中；元数据过滤器按属性筛选；结构化合成块不参与主融合（断言融合输入不含 synthetic 块）；越权库属性不可见 |
| 契约 | OpenAPI schema 只增；黄金报文快照更新并人工 diff；权限基线不变（零新增码） |
| 评测 | `AiEvalService` 出收益报告：多跳比/答案质量/引用准确率/结构化引用准确率四项对照基线 |
| 门禁 | `./tools/gate.ps1`（Fast；发布前 `-Profile Full`）、`./tools/contract-gate.ps1`、前端 `pnpm lint && pnpm typecheck && pnpm test:unit`（触共享包/构建产物追加 `pnpm gate`） |

### 9.2 验收标准

1. 库级可声明实体类型与属性；未声明类型写入被拒并留痕；属性类型漂移整行拒绝且其余行不受影响。
2. `sensitive` 属性在检索返回、工具 payload、LLM prompt 三处一致掩码，且不参与引用原文渲染。
3. 结构化任务可执行、可增量、可重跑（幂等）；失败有分类、有部分成功语义、有运行台账；超行数硬拒不静默截断。
4. 结构化来源引用携带 `source_ref`，UI 呈现为「任务名 · 记录」而非伪造的页码/段落。
5. 收益闸门未达标时，结构化合成块不可启用；达标后按库开启且只走独立候选通道。
6. 编译 digest 升版后旧产物被识别为过期并提示重编；重编后属性/结构化产物齐全。
7. 需求基线与 manifest、权限基线、OpenAPI 基线同步更新，门禁全绿。

---

## 10. 风险与开放问题

| 风险/问题 | 影响 | 对策 |
| --- | --- | --- |
| 结构化数据源的「行级权限」与知识库授权模型不一致 | 可能越权暴露业务行 | 本期只做库级授权（复用知识库 ReadBit/EditBit）；行级 ACL 列为开放问题，需先与权限中台对齐口径 |
| 属性值类型推断错误（如日期格式多样） | 属性匹配失效 | 映射配置显式声明 `data_type` + 格式 hint；转换失败整行跳过并计数 |
| 合成块稀释召回精度 | 主链质量下降 | 默认关闭 + 收益闸门 + 独立候选通道 + DecisionJudge 统一裁决 |
| 大表全量抽取占用连接与内存 | 拖垮源库 | `MaxRowsPerRun` 硬上限 + 分批 + 墙钟超时 + 并发闸门；超量提示拆分任务 |
| 与 PRD-37 的 digest 升版撞车 | 两次全量重编 | 两方案落地窗口合并，digest 只升一次 |
| 属性 schema 与文档元数据 schema（`AiKnowledgeMetadataSchema`）概念混淆 | 实现分叉 | 明确分工：文档元数据 schema 服务于分段/文档过滤；图谱属性 schema 服务于实体对象。两者共用序列化默认值与长度护栏，但**不共用存储** |

---

## 11. 与现有需求基线的修订清单（评审通过后同窗口落地）

| 文档 | 修订 |
| --- | --- |
| `docs/需求说明-06-AI知识库.md` | FR-15 增补「实体属性 schema 与动态类型目录」；FR-16 增补 `sourceKind/sourceRef` 引用口径；FR-17 增补结构化数据源映射入图与收益闸门；FR-17.3「不建重型图数据库」口径不变 |
| `docs/需求说明-05-AI.md` | 数据源章节补充「只读数据源的第二消费方：图谱结构化入图」 |
| `docs/PRD/RAG能力完善方案.md` | 附录 C 图谱相关段落指向本方案；标注结构化来源不参与主融合 |
| `docs/PRD/PRD-35-*.md` | §8 数据模型表补新表；§10 配置表补新键；§14 验收补本方案条目（或在本文验收中反向引用） |
| `backend/config.manifest.json` / `appsettings.Shared.json` | 按 §5 登记新键 |
| `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json` / `golden-payloads.json` | 若新增端点/字段，人工审查 diff 后更新 |
| 前端 `packages/foundation/src/core/constants/permission-codes.ts` | 零新增码则无需变更；若新增走 `pnpm gen:permissions` |

---

## 附录 A · 本仓现状证据索引

> 用于支撑 §0.3 差距清单与 §4 落点设计的既有代码位置；行号会随后续改动漂移，以符号名为准。

| 主题 | 代码位置 | 现状要点 |
| --- | --- | --- |
| 只读数据源实体 | `backend/framework/MudAdmin.Domain/AI/SysAiDataSource.cs` | `Providers` 限 sqlite/mysql/postgresql/sqlserver；`[EncryptField(Algorithm=Aes)] ConnectionSecret`；`ReadOnly` 硬门禁；网络型数据源强制账号+口令 |
| 数据源仓储端口 | `backend/framework/MudAdmin.Application/Ai/Ports/IAiDataSourceRepository.cs` | 仅 `GetAsync(long id)` |
| 只读 SQL 执行 | `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/Repositories/Ai/AiSqlQueryService.cs` | `AiSqlGuard.EnsureReadOnly` 最先执行；15s 墙钟；主机公网校验（SSRF）；`MaxRows` 截断；异常不外泄 |
| 图谱抽取契约 | `backend/framework/MudAdmin.Api.Contracts/Ai/AiKnowledgeGraphContracts.cs` | 实体/关系/本体三组请求-结果-端口；实体结果无属性字段 |
| 文档元数据 schema 解析 | `backend/modules/AIKnowledge/Core/Domain/AiKnowledgeMetadataSchema.cs` | 字段数组规范化；与图谱属性 schema 是两套不同关注点 |
| 实体与关系存储 | `ai_knowledge_entity` / `ai_knowledge_relation`（PRD-35 §8） | 邻接表；唯一键 `(knowledge_id, normalized_name, type)`、`(knowledge_id, source, target, relation_type)` |
| 编译状态与 digest | `ai_knowledge_compile_state`、`AiKnowledgeCompileDigest`（PRD-35 §8/§13） | 乐观锁 + CAS；digest 语义为内容 SHA + 编译版本 + 模型规格 + 参数 |
| 索引 digest | `AIKnowledge/Core/Application/Indexing/IndexDigest.cs` | 内容 SHA + 流水线/OCR/版面/方向等生效值 |
| 配置登记 | `backend/config.manifest.json`（`Rag:Compile:GraphMerge:*` 等） | 叶子键双向校验；消费方必须写明 |
| 权限码基线 | `backend/tests/MudAdmin.ContractTests/Baselines/permissions.baseline.json` | 知识库现有动作码集合；新增码须先改基线再生成前端常量 |
