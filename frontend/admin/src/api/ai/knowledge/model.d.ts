import type { AiChatId } from '@mud/contracts/ai';

export type AiKnowledgeDocumentStatus =
  'Failed' | 'Pending' | 'Processing' | 'Ready';

export type AiKnowledgeVectorSyncStatus =
  'Failed' | 'Pending' | 'Synced' | 'Syncing';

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
}

export interface AiKnowledgeUpdatePayload extends AiKnowledgePayload {
  id: AiChatId;
  version: number;
}

export interface AiKnowledgeDocument {
  id: AiChatId;
  knowledgeId: AiChatId;
  ossId: AiChatId;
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
  version?: null | number;
  createTime?: null | string;
  updateTime?: null | string;
}

/** 文档工作台摘要：四类计数与能力位（轻量，可每 5 秒轮询） */
export interface AiKnowledgeWorkspace {
  id: AiChatId;
  name: string;
  /** 0 启用，1 停用 */
  status: '0' | '1';
  embeddingModelKey: string;
  embeddingDimension: number;
  /** 库级重排模型；召回测试面板用作下拉默认值 */
  rerankModelKey?: null | string;
  documentCount: number;
  readyDocumentCount: number;
  failedDocumentCount: number;
  syncingDocumentCount: number;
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
  tokenCount: number;
  /** 父子分块的父块正文（已截断到回显上限）；非父子分块为空 */
  parentContent?: null | string;
  hasVector: boolean;
  vectorTargetId?: AiChatId | null;
}

export interface AiKnowledgePreviewPayload {
  knowledgeIds: AiChatId[];
  query: string;
  topK?: number;
  threshold?: number;
  rerankModelKey?: string;
  /** 是否返回召回链路调试信息；默认 false 时响应体与既有调用方逐位一致 */
  includeTrace?: boolean;
}

export interface AiKnowledgePreviewItem {
  knowledgeId: AiChatId;
  knowledgeName: string;
  documentId: AiChatId;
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
}
