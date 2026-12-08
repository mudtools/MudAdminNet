import type { ID, PageQuery, PageResult } from '@/api/common';
import type {
  ResourceGrantConfig,
  SaveResourceGrantsPayload,
} from '@/api/security/resource-grant';

import type {
  AiAgentVersionReference,
  AiKnowledge,
  AiKnowledgeBatchResult,
  AiKnowledgeChunk,
  AiKnowledgeDocument,
  AiKnowledgeDocumentStatus,
  AiKnowledgeEmbeddingModelOption,
  AiKnowledgeLimits,
  AiKnowledgePayload,
  AiKnowledgePreviewPayload,
  AiKnowledgePreviewResult,
  AiKnowledgeRerankModelOption,
  AiKnowledgeUpdatePayload,
  AiKnowledgeVectorSyncStatus,
  AiKnowledgeWorkspace,
} from './model';

import { ContentTypeEnum } from '@/api/helper';
import { runtime } from '@/runtime';

enum Api {
  root = '/ai/knowledge',
}

export function aiKnowledgeList(params?: PageQuery) {
  return runtime.http.get<PageResult<AiKnowledge>>(`${Api.root}/list`, {
    params,
  });
}

export function aiKnowledgeEmbeddingModels() {
  return runtime.http.get<AiKnowledgeEmbeddingModelOption[]>(
    `${Api.root}/embedding-models`,
  );
}

/** 库内问答 / 召回测试可选的重排模型（仅 Rerank 类型） */
export function aiKnowledgeRerankModels() {
  return runtime.http.get<AiKnowledgeRerankModelOption[]>(
    `${Api.root}/rerank-models`,
  );
}

export function aiKnowledgeAdd(data: AiKnowledgePayload) {
  return runtime.http.postWithMsg<ID>(Api.root, data);
}

export function aiKnowledgeUpdate(data: AiKnowledgeUpdatePayload) {
  return runtime.http.putWithMsg<ID>(Api.root, data);
}

export function aiKnowledgeChangeStatus(
  id: ID,
  enabled: boolean,
  version: number,
) {
  return runtime.http.putWithMsg<ID>(`${Api.root}/${id}/status`, {
    enabled,
    version,
  });
}

export function aiKnowledgeRemove(id: ID, version: number) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${id}`, {
    params: { version },
  });
}

export function aiKnowledgeDocuments(
  id: ID,
  params?: PageQuery & {
    keyword?: string;
    onlyFailed?: boolean;
    status?: AiKnowledgeDocumentStatus;
    vectorSyncStatus?: AiKnowledgeVectorSyncStatus;
  },
) {
  return runtime.http.get<PageResult<AiKnowledgeDocument>>(
    `${Api.root}/${id}/documents`,
    { params },
  );
}

/** 知识库文档清单导出：与列表同一组筛选条件，服务端单次上限 10000 行 */
export function aiKnowledgeDocumentExport(
  id: ID,
  params?: {
    keyword?: string;
    onlyFailed?: boolean;
    status?: AiKnowledgeDocumentStatus;
    vectorSyncStatus?: AiKnowledgeVectorSyncStatus;
  },
) {
  return runtime.http.get<Blob>(`${Api.root}/${id}/documents/export`, {
    isTransformResponse: false,
    params,
    responseType: 'blob',
    timeout: 60 * 1000,
  });
}

/** 文档工作台摘要：四类计数与能力位，供首屏与轮询使用 */
export function aiKnowledgeWorkspace(id: ID) {
  return runtime.http.get<AiKnowledgeWorkspace | null>(
    `${Api.root}/${id}/workspace`,
  );
}

/** 批量重新索引：部分成功语义，返回逐条失败原因；enhancedOcr 走增强识别预算 */
export function aiKnowledgeBatchReprocess(
  id: ID,
  documentIds: ID[],
  enhancedOcr = false,
) {
  return runtime.http.postWithMsg<AiKnowledgeBatchResult>(
    `${Api.root}/${id}/documents/batch-reprocess`,
    { documentIds, enhancedOcr },
  );
}

/** 批量删除：部分成功语义，返回逐条失败原因 */
export function aiKnowledgeBatchRemove(id: ID, documentIds: ID[]) {
  return runtime.http.postWithMsg<AiKnowledgeBatchResult>(
    `${Api.root}/${id}/documents/batch-remove`,
    { documentIds },
  );
}

export function aiKnowledgeUpload(id: ID, file: Blob) {
  const formData = new FormData();
  formData.append('file', file);
  return runtime.http.postWithMsg<AiKnowledgeDocument>(
    `${Api.root}/${id}/documents`,
    formData,
    {
      headers: { 'Content-Type': ContentTypeEnum.FORM_DATA },
      timeout: 5 * 60 * 1000,
    },
  );
}

export function aiKnowledgeReprocess(
  id: ID,
  documentId: ID,
  enhancedOcr = false,
) {
  return runtime.http.postWithMsg<void>(
    `${Api.root}/${id}/documents/${documentId}/reprocess`,
    { enhancedOcr },
  );
}

/** 分段查看：按文档分页列出分段（关键词过滤 + 排序白名单），响应不含向量本体 */
export function aiKnowledgeChunks(
  id: ID,
  documentId: ID,
  params?: PageQuery & { chunkId?: ID; keyword?: string },
) {
  return runtime.http.get<PageResult<AiKnowledgeChunk>>(
    `${Api.root}/${id}/documents/${documentId}/chunks`,
    { params },
  );
}

export function aiKnowledgeRemoveDocument(id: ID, documentId: ID) {
  return runtime.http.deleteWithMsg<void>(
    `${Api.root}/${id}/documents/${documentId}`,
  );
}

export function aiKnowledgeReferences(id: ID) {
  return runtime.http.get<AiAgentVersionReference[]>(
    `${Api.root}/${id}/references`,
  );
}

export function aiKnowledgeGrants(id: ID) {
  return runtime.http.get<ResourceGrantConfig>(`${Api.root}/${id}/grants`);
}

export function aiKnowledgeSaveGrants(
  id: ID,
  payload: SaveResourceGrantsPayload,
) {
  return runtime.http.putWithMsg<number>(`${Api.root}/${id}/grants`, payload);
}

export function aiKnowledgeDownload(id: ID, documentId: ID) {
  return runtime.http.get<Blob>(
    `${Api.root}/${id}/documents/${documentId}/content`,
    {
      isTransformResponse: false,
      responseType: 'blob',
      timeout: 5 * 60 * 1000,
    },
  );
}

export function aiKnowledgePreview(payload: AiKnowledgePreviewPayload) {
  return runtime.http.post<AiKnowledgePreviewResult>(
    `${Api.root}/preview`,
    payload,
    { timeout: 60 * 1000 },
  );
}

export function aiKnowledgeLimits() {
  return runtime.http.get<AiKnowledgeLimits>(`${Api.root}/limits`);
}
