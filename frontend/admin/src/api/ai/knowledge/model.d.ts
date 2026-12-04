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
  version?: null | number;
  createTime?: null | string;
  updateTime?: null | string;
}

export interface AiKnowledgePayload {
  name: string;
  description?: null | string;
  embeddingModelKey: string;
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

export interface AiKnowledgePreviewPayload {
  knowledgeIds: AiChatId[];
  query: string;
  topK?: number;
  threshold?: number;
  rerankModelKey?: string;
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

export interface AiKnowledgePreviewResult {
  items: AiKnowledgePreviewItem[];
  elapsedMilliseconds: number;
}

export interface AiKnowledgeLimits {
  maxDocumentBytes: number;
  allowedExtensions: string[];
}
