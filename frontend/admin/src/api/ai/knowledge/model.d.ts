import type { AiChatId } from '@mud/contracts/ai';

/*
 * 编译健康 / 召回测试 / 上传限制契约已上提到 @mud/contracts/ai（三端唯一来源）；
 * 此处保留 re-export，避免 admin 内部既有 import 路径全部改写。
 */
export type {
  AiKnowledgeCompileArtifactCounts,
  AiKnowledgeCompileArtifactsVo,
  AiKnowledgeCompileEnqueueResult,
  AiKnowledgeCompileEnqueueStatus,
  AiKnowledgeCompileHealthVo,
  AiKnowledgeCompilePageIndexVo,
  AiKnowledgeCompileSettingsUpdatePayload,
  AiKnowledgeCompileSettingsVo,
  AiKnowledgeCompileStateVo,
  AiKnowledgeCompileStructureNodeVo,
  AiKnowledgeCompileWikiVo,
  AiKnowledgeGraphSummaryVo,
  AiKnowledgeLimits,
  AiKnowledgePreviewChannel,
  AiKnowledgePreviewItem,
  AiKnowledgePreviewPayload,
  AiKnowledgePreviewResult,
  AiKnowledgePreviewStage,
  AiKnowledgePreviewTrace,
  AiKnowledgeSimilarityBreakdown,
  AiMetadataFilter,
  AiMetadataFilterCondition,
} from '@mud/contracts/ai';

export type AiKnowledgeDocumentStatus =
  'Cancelled' | 'Failed' | 'Pending' | 'Processing' | 'Ready';

export type AiKnowledgeVectorSyncStatus =
  'Failed' | 'Pending' | 'Synced' | 'Syncing';

/** 文档解析档位：Basic 基础（轻量 OCR 预算）/ Enhanced 增强（300 页、300s、300DPI）/ Vision 视觉转录（增强 + 不可读页视觉补录） */
export type AiKnowledgeOcrMode = 'Basic' | 'Enhanced' | 'Vision';

export interface AiKnowledgeEmbeddingModelOption {
  modelKey: string;
  displayName: string;
  dimension?: null | number;
  enabled: boolean;
}

/** 库内问答 / 召回测试可选的重排模型；重排无维度概念 */
export interface AiKnowledgeRerankModelOption {
  modelKey: string;
  displayName: string;
  enabled: boolean;
}

/** Vision 档可选的视觉模型（聊天类型且声明支持视觉输入） */
export interface AiKnowledgeVisionModelOption {
  modelKey: string;
  displayName: string;
  enabled: boolean;
}

export interface AiAgentVersionReference {
  agentId: AiChatId;
  agentKey: string;
  agentName: string;
  agentVersionId: AiChatId;
  versionNo: number;
  status: string;
}

export type AiKnowledgeChunkPipelineKind = 'dsl' | 'template';

/** 库内切块管线版本：template=既有预设固化，dsl=闭集白名单算子序列 */
export interface AiKnowledgeChunkPipeline {
  id: AiChatId;
  knowledgeId: AiChatId;
  name: string;
  kind: AiKnowledgeChunkPipelineKind | string;
  /** 库内递增版本号，绑定后参与 digest */
  pipelineVersion: number;
  /** 规范化快照/DSL 的 SHA-256（小写十六进制） */
  pipelineHash: string;
  enabled: boolean;
  /** kind=template 时的策略快照 JSON */
  templateSnapshotJson?: null | string;
  /** kind=dsl 时的 DSL JSON 原文 */
  dslJson?: null | string;
  createTime?: null | string;
  updateTime?: null | string;
}

/**
 * 新建切块管线入参：template 与 dsl 载荷互斥。
 * template 只提交模板字段（manual/dsl 不能固化为模板）；dsl 只提交 dslJson。
 */
export interface AiKnowledgeChunkPipelinePayload {
  name: string;
  kind: AiKnowledgeChunkPipelineKind | string;
  chunkingPreset?: null | string;
  chunkTargetChars?: null | number;
  chunkOverlapChars?: null | number;
  chunkOverlapPercent?: null | number;
  parentChild?: boolean | null;
  tableRowsPerChunk?: null | number;
  dslJson?: null | string;
}

/** 库级管线绑定/解绑：pipelineVersionId 为空表示解绑 */
export interface AiKnowledgePipelineBindingPayload {
  /** 库行乐观并发版本 */
  version: number;
  pipelineVersionId?: AiChatId | null;
}

/** 人工切块边界提交：空串/null 表示清除人工边界 */
export interface AiKnowledgeManualBoundariesPayload {
  boundariesJson?: null | string;
}

export interface AiKnowledge {
  id: AiChatId;
  /** 业务编码（系统内置 AIKB 规则生成，只读） */
  code: string;
  name: string;
  description?: null | string;
  embeddingModelKey: string;
  embeddingModelName: string;
  embeddingDimension: number;
  /** 库级重排模型；留空表示库内问答与召回测试默认不启用重排 */
  rerankModelKey?: null | string;
  /** 0 启用，1 停用 */
  status: '0' | '1';
  ownerId: AiChatId;
  ownerName?: null | string;
  deptName?: null | string;
  documentCount: number;
  readyDocumentCount: number;
  failedDocumentCount: number;
  syncingDocumentCount: number;
  draftReferenceCount: number;
  publishedReferenceCount: number;
  archivedReferenceCount: number;
  draftReferences: AiAgentVersionReference[];
  publishedReferences: AiAgentVersionReference[];
  archivedReferences: AiAgentVersionReference[];
  canQuery: boolean;
  canRead: boolean;
  canEditDocuments: boolean;
  canManage: boolean;
  /** 知识库级分块目标字符数覆盖；留空表示沿用全局值 */
  chunkTargetChars?: null | number;
  /** 知识库级分块重叠字符数覆盖；留空表示沿用全局值 */
  chunkOverlapChars?: null | number;
  /** 库级文档元数据 schema（JSON 字段数组串）；留空表示未声明、不抽取元数据 */
  metadataSchemaJson?: null | string;
  /** 库级分块预设（paper/laws/table/presentation/one/qa/manual）；留空沿用全局策略 */
  chunkingPreset?: null | string;
  /**
   * 切块策略实际生效来源描述；管线绑定时后端以 activePipeline* 为准。
   * dsl 是管线种类而非库级预设，需通过工作台「切块管线」创建并绑定。
   */
  chunkingEffectiveSource?: string;
  /** 生效切块管线版本主键；未绑定为 null */
  activePipelineVersionId?: AiChatId | null;
  /** 生效管线名称；未绑定为空 */
  activePipelineName?: null | string;
  /** 生效管线种类（template/dsl）；未绑定为空 */
  activePipelineKind?: string;
  /** 生效管线快照哈希；未绑定为空 */
  activePipelineHash?: string;
  /** 库级重叠百分比（0-50）；留空沿用固定重叠字符数 */
  chunkOverlapPercent?: null | number;
  /** 库级自动生成问题开关；留空沿用全局开关 */
  autoQuestions?: boolean | null;
  /** 库级父子分块开关；留空沿用全局配置（Ai:Rag:ParentChildEnabled） */
  parentChild?: boolean | null;
  /** 库级向量相似度权重（0-1）；留空沿用全局 Ai:Rag:VectorSimilarityWeight */
  vectorSimilarityWeight?: null | number;
  /** 库级纯向量开关；留空沿用全局混合检索开关 */
  vectorOnly?: boolean | null;
  /** 库级 rank feature 开关；开启后按「融合分 + 标签相似度 + 块重要度」重排 */
  rankFeatureEnabled?: boolean | null;
  /** 库级 Claim Filter 开关；留空沿用全局默认（Ai:Rag:ClaimFilterEnabled） */
  claimFilterEnabled?: boolean | null;
  /** 库级默认解析档位；上传未显式指定时采用（只影响此后上传与显式重置） */
  defaultOcrMode: AiKnowledgeOcrMode;
  /** 库级视觉模型；留空表示 Vision 档取全局默认视觉模型 */
  visualModelKey?: null | string;
  /** 库级查询增强开关；开启后召回测试可选启用多查询扩展 */
  queryExpansionEnabled?: boolean;
  version?: null | number;
  createTime?: null | string;
  updateTime?: null | string;
}

export interface AiKnowledgePayload {
  name: string;
  description?: null | string;
  embeddingModelKey: string;
  /** 库级重排模型；留空表示库内问答与召回测试默认不启用重排 */
  rerankModelKey?: null | string;
  /** 分块目标字符数覆盖；留空表示沿用全局值 */
  chunkTargetChars?: null | number;
  /** 分块重叠字符数覆盖；留空表示沿用全局值 */
  chunkOverlapChars?: null | number;
  /** 元数据 schema（JSON 字段数组串）；留空清除（不再抽取元数据） */
  metadataSchemaJson?: null | string;
  /** 分块预设（paper/laws/table/presentation/one/qa/manual）；dsl 请改用切块管线 */
  chunkingPreset?: null | string;
  /** 重叠百分比（0-50）；留空沿用固定重叠字符数 */
  chunkOverlapPercent?: null | number;
  /** 自动生成问题；留空沿用全局开关 */
  autoQuestions?: boolean | null;
  /** 父子分块；留空沿用全局配置 */
  parentChild?: boolean | null;
  /** 向量相似度权重（0-1）；留空沿用全局值 */
  vectorSimilarityWeight?: null | number;
  /** 纯向量开关；留空沿用全局混合检索开关 */
  vectorOnly?: boolean | null;
  /** rank feature 开关；留空表示关闭 */
  rankFeatureEnabled?: boolean | null;
  /** Claim Filter 开关；留空沿用全局默认 */
  claimFilterEnabled?: boolean | null;
  /** 默认解析档位；留空取系统默认（Enhanced） */
  defaultOcrMode?: AiKnowledgeOcrMode | null;
  /** 视觉模型；留空表示 Vision 档取全局默认视觉模型 */
  visualModelKey?: null | string;
}

export interface AiKnowledgeUpdatePayload extends AiKnowledgePayload {
  id: AiChatId;
  version: number;
}

export interface AiKnowledgeDocument {
  id: AiChatId;
  knowledgeId: AiChatId;
  ossId: AiChatId;
  /** 业务编码（系统内置 KBDOC 规则生成，全局唯一，只读） */
  code: string;
  fileName: string;
  contentType?: null | string;
  fileSize: number;
  /** 来源文档 id；`null`/缺省表示知识库直传（文档中心导入时为源文档 id） */
  sourceDocumentId?: AiChatId | null;
  /** 原文下载能力位：直传恒 true，导入文档取决于源文档下载权限（仅用于按钮显隐，服务端独立复核） */
  canDownloadOriginal?: boolean;
  ownerId: AiChatId;
  status: AiKnowledgeDocumentStatus;
  vectorSyncStatus: AiKnowledgeVectorSyncStatus;
  vectorSyncError?: null | string;
  indexGeneration: number;
  attempts: number;
  leaseUntil?: null | string;
  lastError?: null | string;
  chunkCount: number;
  indexedAt?: null | string;
  /** 抽取/增强注记（不可读页、乱码页、关键词/元数据抽取失败等） */
  enhanceNote?: null | string;
  /** 本次索引是否有 OCR 产出文本（由页清单推导） */
  ocrApplied?: boolean;
  /** OCR 产出文本的页码（逗号分隔，升序）；无 OCR 时为 null */
  ocrPages?: null | string;
  /** 未能识别文字的页码（逗号分隔，升序）；全部可读时为 null */
  unreadablePages?: null | string;
  /** OCR 低置信页码（逗号分隔，升序）；无则 null，用于列表「低置信」标签与校对入口定位 */
  lowConfidencePages?: null | string;
  /** OCR 平均置信度；无 OCR 结果时为 null */
  ocrAverageConfidence?: null | number;
  /** OCR/解析失败分类（EngineUnavailable / BudgetExhausted / NoTextFound / Unsupported / Corrupted） */
  ocrFailureKind?: null | string;
  /** 解析档位：Basic 基础 / Enhanced 增强 */
  ocrMode?: AiKnowledgeOcrMode;
  /** 实际生效的外部解析档：local/mineru/docling（回落本地时为 local） */
  parseProfile?: string;
  /** 用户请求的外部解析档；与 parseProfile 不一致即发生降级 */
  requestedParseProfile?: string;
  /** 索引期降级原因汇总（分号分隔），无则缺省 */
  degradedReasons?: null | string;
  /** 最近一次索引租约标识，用于关联执行端日志 */
  lastRunId?: null | string;
  /** 已提交的人工切块边界 JSON；未提交为 null（manual 预设下需先提交） */
  manualBoundariesJson?: null | string;
  /** 邮件/Epub 附件是否参与索引 */
  attachIndexEnabled?: boolean;
  /** 文档级元数据（JSON 对象）；`null` 表示未抽取 */
  metaFieldsJson?: null | string;
  /** 索引阶段：0 空闲 / 1 解析 / 2 分段 / 3 向量化 / 4 同步 / 5 完成 / -1 失败 */
  indexStage: number;
  /** 索引进度百分比（0~100） */
  indexProgress: number;
  /** 是否已请求取消；处理中且为 true 时为「取消中」过渡态 */
  cancelRequested: boolean;
  /** 是否可进入 OCR 人工校对：存在基线快照且当前用户对库有编辑权限 */
  canProofread?: boolean;
  /** 人工校对生效状态：none / draft / active */
  proofreadStatus?: string;
  /** 校对增量发布同步状态：idle / pending / processing / syncing / failed */
  proofreadSyncStatus?: string;
  proofreadSyncError?: null | string;
  /** 是否存在未终结的校对发布任务（待执行/处理中/向量同步中） */
  hasActiveProofread?: boolean;
  version?: null | number;
  createTime?: null | string;
  updateTime?: null | string;
}

/** 单篇文档的索引进度快照（随工作台轮询下发） */
export interface AiKnowledgeIndexingDocument {
  id: AiChatId;
  fileName: string;
  indexStage: number;
  indexProgress: number;
  cancelRequested: boolean;
}

/** 文档工作台摘要：四类计数与能力位（轻量，可每 5 秒轮询） */
export interface AiKnowledgeWorkspace {
  id: AiChatId;
  /** 业务编码（系统内置 AIKB 规则生成，只读） */
  code: string;
  name: string;
  /** 0 启用，1 停用 */
  status: '0' | '1';
  embeddingModelKey: string;
  embeddingDimension: number;
  /** 库级重排模型；召回测试面板用作下拉默认值 */
  rerankModelKey?: null | string;
  /** 库级默认解析档位；上传对话框据此预选 */
  defaultOcrMode: AiKnowledgeOcrMode;
  /** 库级视觉模型；留空表示 Vision 档取全局默认视觉模型 */
  visualModelKey?: null | string;
  /** 库级元数据 schema JSON（召回测试条件构造器字段来源）；未声明时为空 */
  metadataSchemaJson?: null | string;
  /** 库级查询增强开关；开启后召回测试可选启用多查询扩展 */
  queryExpansionEnabled?: boolean;
  /** 库级分块预设（paper/laws/table/presentation/one/qa/manual）；未绑定管线时参与切块 */
  chunkingPreset?: null | string;
  /** 生效切块管线版本主键；未绑定为 null */
  activePipelineVersionId?: AiChatId | null;
  /** 生效管线名称；未绑定为空 */
  activePipelineName?: null | string;
  /** 生效管线种类（template/dsl）；未绑定为空 */
  activePipelineKind?: string;
  /** 生效管线快照哈希；未绑定为空 */
  activePipelineHash?: string;
  documentCount: number;
  readyDocumentCount: number;
  failedDocumentCount: number;
  syncingDocumentCount: number;
  /** 正在索引（含外部向量同步）的文档进度快照，仅展示用途 */
  indexingDocuments: AiKnowledgeIndexingDocument[];
  canQuery: boolean;
  canRead: boolean;
  canEditDocuments: boolean;
  canManage: boolean;
  version?: null | number;
}

/** 批量操作逐条失败明细 */
export interface AiKnowledgeBatchFailure {
  documentId: AiChatId;
  reason: string;
}

/** 批量操作结果：部分成功语义 */
export interface AiKnowledgeBatchResult {
  succeeded: number;
  failures: AiKnowledgeBatchFailure[];
}

/** 分段查看行：排障用，不含向量本体（只给 hasVector） */
export interface AiKnowledgeChunk {
  id: AiChatId;
  documentId: AiChatId;
  chunkNo: number;
  indexGeneration: number;
  content: string;
  /** 面包屑/重叠前缀；content === prefixText + 原文[startPosition, endPosition) */
  prefixText: string;
  startPosition: number;
  endPosition: number;
  heading?: null | string;
  page?: null | number;
  /** 页内纵坐标（pt，左上原点 y 向下）；缺失时为 null，供 PDF 定位查看器画框 */
  top?: null | number;
  /** 页内横坐标（pt）；缺失时为 null */
  left?: null | number;
  tokenCount: number;
  /** 父子分块的父块键；隐藏父行不返回，子块携带所属父块键 */
  parentKey?: null | string;
  /** 父块正文摘要/重叠片段（子块展示用）；缺省表示非父子分块 */
  parentContent?: null | string;
  hasVector: boolean;
  vectorTargetId?: AiChatId | null;
  /** 语义来源；正文为空时非空（当前仅 region_description），用于区分机器语义占位块 */
  semanticSource?: null | string;
  /** 区域视觉描述（机器生成）：仅供展示，不得当作原文引用 */
  semanticDescription?: null | string;
  /** 切块来源：auto / manual / dsl */
  sourceKind?: string;
  /** 产出本代分块的切块管线版本；库级切分为 null */
  pipelineVersionId?: AiChatId | null;
}

/** 跨库文档队列行（只读运维台）：一行 = 一个文档，带所属库与当前用户能力位 */
export interface AiKnowledgeOpsDocument {
  id: AiChatId;
  knowledgeId: AiChatId;
  knowledgeName: string;
  /** 业务编码（全局唯一，只读） */
  code: string;
  fileName: string;
  status: AiKnowledgeDocumentStatus;
  vectorSyncStatus: AiKnowledgeVectorSyncStatus;
  vectorSyncError?: null | string;
  indexStage: number;
  indexProgress: number;
  ocrApplied?: boolean;
  ocrPages?: null | string;
  unreadablePages?: null | string;
  /** OCR/解析失败分类（EngineUnavailable / BudgetExhausted / NoTextFound / Unsupported / Corrupted） */
  ocrFailureKind?: null | string;
  ocrMode?: AiKnowledgeOcrMode;
  lastError?: null | string;
  chunkCount: number;
  indexedAt?: null | string;
  updateTime?: null | string;
  canReprocess: boolean;
  canRemove: boolean;
}

/** 跨库文档队列顶部计数（只统计当前用户可见的知识库范围） */
export interface AiKnowledgeOpsSummary {
  total: number;
  pending: number;
  processing: number;
  ready: number;
  /** 解析失败（status == Failed） */
  failed: number;
  cancelled: number;
  vectorPending: number;
  vectorSyncing: number;
  vectorSynced: number;
  /** 外部向量清理失败（vectorSyncStatus == Failed） */
  vectorFailed: number;
  /** 向量删除死信数（Tab 2），不计入处理阶段计数 */
  deadLettered: number;
}

/** 运行期诊断快照：只反映启动期配置与引擎可用性，不存在在线修改入口 */
export interface AiKnowledgeOpsStatus {
  provider: string;
  healthy: boolean;
  collectionPrefix: string;
  /** BuiltIn 单库分段数上限；0 表示不限制 */
  builtInMaxChunks: number;
  /** 可见范围内单文档最大分段数 */
  builtInMaxDocumentChunks: number;
  builtInRiskLevel: number;
  engineAvailable: boolean;
  engineUnavailableReason?: null | string;
  visionEnabled: boolean;
  pdfOcrMaxPages: number;
  pdfOcrBudgetSeconds: number;
  visionMaxPages: number;
  visionBudgetSeconds: number;
  maxDocumentBytes: number;
  maxDocumentChars: number;
  chunkingStrategy: string;
  chunkTargetChars: number;
  chunkTargetTokens: number;
  enhanceConcurrency: number;
  vectorSyncMaxRetries: number;
  retrievalTimeoutSeconds: number;
  /** 默认解析档位：local/mineru/docling */
  parseProfile: string;
  /** MinerU 外部档是否已配置可用 */
  minerUAvailable: boolean;
  /** Docling 外部档是否已配置可用 */
  doclingAvailable: boolean;
  /** 向量粗排池大小 */
  coarseTopK: number;
  /** 精排候选规模上限 */
  maxRetrievalCandidates: number;
  /** 单次向量检索允许返回的最大条数 */
  maxSearchResults: number;
  /** Agentic 多轮检索总开关 */
  agenticRetrievalEnabled: boolean;
  /** Claim Filter 全局默认开关 */
  claimFilterEnabled: boolean;
  /** 可见范围内最近一次全量重建时间（UTC）；从未重建过为 null */
  lastFullRebuildAt?: null | string;
  restartRequired: boolean;
}

/** 向量删除死信行（Tab 2）：文档可能已被删除，文件名允许为空 */
export interface AiKnowledgeVectorDelete {
  id: AiChatId;
  knowledgeId: AiChatId;
  knowledgeName: string;
  documentId: AiChatId;
  fileName: string;
  provider: string;
  failureCount: number;
  lastError?: null | string;
  deadLetteredAt?: null | string;
  canReset: boolean;
}

/** 召回测试库选择器项：ReadBit 可见性已收窄，附就绪数与停用/模型状态 */
export interface AiKnowledgePreviewTarget {
  id: AiChatId;
  name: string;
  code: string;
  enabled: boolean;
  readyCount: number;
  rerankModelKey?: null | string;
  metadataSchemaJson?: null | string;
  embeddingModelUnavailable: boolean;
  /** 库级查询增强开关；开启后召回测试可选启用多查询扩展 */
  queryExpansionEnabled?: boolean;
}

/** 校对锁定表格块附带的只读行明细（仅可转换表格块返回） */
export interface AiKnowledgeProofreadTableLine {
  text: string;
  left?: null | number;
  top?: null | number;
  right?: null | number;
  bottom?: null | number;
  score?: null | number;
}

/** 校对编辑行项：可编辑行或锁定只读块 */
export interface AiKnowledgeProofreadItem {
  /** line / lockedSection */
  itemType: string;
  originGroupKey?: null | string;
  originLineIds: string[];
  text: string;
  left?: null | number;
  top?: null | number;
  right?: null | number;
  bottom?: null | number;
  score?: null | number;
  /** baseline / manual */
  origin: string;
  modified: boolean;
  needsReview: boolean;
  /** 锁定块展示类别（如 Table / Figure） */
  lockedKind?: null | string;
  convertibleTable: boolean;
  /** 可转换表格块的组内只读行明细，供「转为可编辑文本行」本地展开 */
  tableLines?: AiKnowledgeProofreadTableLine[] | null;
}

/** OCR 校对工作区：基线元信息 + 当前页生效行（服务端已合并草稿） */
export interface AiKnowledgeProofreadWorkspace {
  knowledgeId: ID;
  documentId: ID;
  fileName: string;
  /** none / draft / active */
  proofreadStatus: string;
  /** idle / pending / processing / syncing / failed */
  proofreadSyncStatus: string;
  proofreadSyncError?: null | string;
  hasActiveProofread: boolean;
  hasUnpublishedDraft: boolean;
  /** 草稿乐观锁版本 */
  version: number;
  pageCount: number;
  currentPage: number;
  ocrPages: number[];
  unreadablePages: number[];
  lowConfidencePages: number[];
  modifiedPages: number[];
  reviewedPages: number[];
  ocrAverageConfidence?: null | number;
  /** 当前页显示 pt 宽高 */
  pageWidth: number;
  pageHeight: number;
  lowConfidenceThreshold: number;
  items: AiKnowledgeProofreadItem[];
}

/** 按页保存草稿请求：整页最终行序列 + 乐观锁版本 */
export interface SaveAiKnowledgeProofreadPagePayload {
  version: number;
  items: AiKnowledgeProofreadItem[];
}

/** 草稿保存结果：新版本号与变更页统计 */
export interface AiKnowledgeProofreadSaveResult {
  version: number;
  savedAt: string;
  changedPageCount: number;
  /** none / draft / active */
  proofreadStatus: string;
}

/** 校对发布结果：任务号与同步态 */
export interface AiKnowledgeProofreadPublishResult {
  taskId: ID;
  proofreadSyncStatus: string;
}

/** 校对发布进度轮询快照 */
export interface AiKnowledgeProofreadStatusResult {
  proofreadStatus: string;
  proofreadSyncStatus: string;
  proofreadSyncError?: null | string;
  hasActiveProofread: boolean;
  latestTaskStatus?: null | string;
  activeTaskId?: ID | null;
}

/** 仅带版本的校对动作请求（发布/放弃/恢复机器原文） */
export interface AiKnowledgeProofreadVersionPayload {
  version: number;
}
