import type { ID, PageQuery, PageResult } from '@/api/common';
import type {
  ResourceGrantConfig,
  SaveResourceGrantsPayload,
} from '@/api/security/resource-grant';

import type {
  AiAgentVersionReference,
  AiKnowledge,
  AiKnowledgeChunk,
  AiKnowledgeDocument,
  AiKnowledgeEmbeddingModelOption,
  AiKnowledgeLimits,
  AiKnowledgePayload,
  AiKnowledgePreviewPayload,
  AiKnowledgePreviewResult,
  AiKnowledgeUpdatePayload,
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

export function aiKnowledgeDocuments(id: ID) {
  return runtime.http.get<AiKnowledgeDocument[]>(`${Api.root}/${id}/documents`);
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

export function aiKnowledgeReprocess(id: ID, documentId: ID) {
  return runtime.http.postWithMsg<void>(
    `${Api.root}/${id}/documents/${documentId}/reprocess`,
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
