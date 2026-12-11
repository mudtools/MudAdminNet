import type { AiChatId } from '@mud/contracts/ai';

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
  /** 库级分块预设（paper/laws/table/presentation/one/qa）；留空沿用全局策略 */
  chunkingPreset?: null | string;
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
  /** 分块预设（paper/laws/table/presentation/one/qa）；留空沿用全局策略 */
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
  /** OCR/解析失败分类（EngineUnavailable / BudgetExhausted / NoTextFound / Unsupported / Corrupted） */
  ocrFailureKind?: null | string;
  /** 解析档位：Basic 基础 / Enhanced 增强 */
  ocrMode?: AiKnowledgeOcrMode;
  /** 文档级元数据（JSON 对象）；`null` 表示未抽取 */
  metaFieldsJson?: null | string;
  /** 索引阶段：0 空闲 / 1 解析 / 2 分段 / 3 向量化 / 4 同步 / 5 完成 / -1 失败 */
  indexStage: number;
  /** 索引进度百分比（0~100） */
  indexProgress: number;
  /** 是否已请求取消；处理中且为 true 时为「取消中」过渡态 */
  cancelRequested: boolean;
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
}

/** 单条元数据过滤条件；value 为逗号分隔字符串（in/not in 按项拆分） */
export interface AiMetadataFilterCondition {
  key: string;
  op: string;
  value?: null | string;
}

/** 元数据过滤组；logic 为 and（默认）或 or */
export interface AiMetadataFilter {
  conditions: AiMetadataFilterCondition[];
  logic?: string;
}

export interface AiKnowledgePreviewPayload {
  knowledgeIds: AiChatId[];
  query: string;
  topK?: number;
  threshold?: number;
  rerankModelKey?: string;
  /** 是否返回召回链路调试信息；默认 false 时响应体与既有调用方逐位一致 */
  includeTrace?: boolean;
  /** 元数据过滤条件（可选）；只收窄当前可见文档范围，绝不放宽权限 */
  metadataFilter?: AiMetadataFilter | null;
  /** 半自动过滤的键集合（可选）；未列出的键不参与求值 */
  metadataKeys?: null | string[];
  /** 是否启用多查询扩展（PRD-25 §4.4）；仅在目标库开启库级开关时可用 */
  enableQueryExpansion?: boolean;
}

/** 命中高亮区间（相对 snippet，后端已合并去重） */
export interface AiHighlightRange {
  start: number;
  end: number;
}

/** 三路相似度分解；仅召回测试（includeTrace=true）返回 */
export interface AiKnowledgeSimilarityBreakdown {
  term: number;
  vector: number;
  hybrid: number;
}

export interface AiKnowledgePreviewItem {
  knowledgeId: AiChatId;
  knowledgeName: string;
  documentId: AiChatId;
  /** 知识库文档业务编码（KBDOC） */
  documentCode: string;
  fileName: string;
  chunkId: AiChatId;
  chunkNo: number;
  snippet: string;
  score: number;
  /** 命中片段在原文中的起始字符偏移（用于引用定位） */
  startPosition: number;
  /** 命中片段在原文中的结束字符偏移（不含） */
  endPosition: number;
  /** 所属标题（结构化解析前为空） */
  heading?: null | string;
  /** 所属页码（分页格式；无分页概念时为空） */
  page?: null | number;
  /** 页内纵坐标（pt，左上原点 y 向下）；缺失时为 null */
  top?: null | number;
  /** 页内横坐标（pt）；缺失时为 null */
  left?: null | number;
  /** 命中高亮区间（相对 snippet）；无命中时为 null */
  highlightRanges?: AiHighlightRange[] | null;
  /** 三路相似度分解；仅 includeTrace=true 时返回 */
  similarityBreakdown?: AiKnowledgeSimilarityBreakdown | null;
}

/** 单条召回通道的命中数；fallbackReason 非空表示该通道降级或未启用 */
export interface AiKnowledgePreviewChannel {
  channel: string;
  hitCount: number;
  fallbackReason?: null | string;
}

/** 单个后处理阶段的候选数变化；note 非空表示该阶段被跳过或降级 */
export interface AiKnowledgePreviewStage {
  stage: string;
  before: number;
  after: number;
  note?: null | string;
}

export interface AiKnowledgePreviewTrace {
  channels: AiKnowledgePreviewChannel[];
  stages: AiKnowledgePreviewStage[];
}

export interface AiKnowledgePreviewResult {
  items: AiKnowledgePreviewItem[];
  elapsedMilliseconds: number;
  /** 仅当请求带 includeTrace=true 时返回 */
  trace?: AiKnowledgePreviewTrace | null;
}

export interface AiKnowledgeLimits {
  maxDocumentBytes: number;
  allowedExtensions: string[];
  /** 召回测试默认召回条数（后端单一来源下发，避免前端硬编码漂移） */
  defaultTopK: number;
  /** 召回测试默认相似度阈值 */
  defaultThreshold: number;
  /** 召回测试同查库数上限（后端单一来源下发，选择器提示与拒绝阈值共用） */
  maxPreviewTargets: number;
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
