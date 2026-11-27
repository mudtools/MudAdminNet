import type { ID, PageQuery, PageResult } from '@/api/common';

import type {
  AiAgentVersionReference,
  AiKnowledge,
  AiKnowledgeDocument,
  AiKnowledgeEmbeddingModelOption,
  AiKnowledgePayload,
  AiKnowledgeUpdatePayload,
} from './model';

import { ContentTypeEnum } from '@/api/helper';
import { alovaInstance } from '@/utils/http';

enum Api {
  root = '/ai/knowledge',
}

export function aiKnowledgeList(params?: PageQuery) {
  return alovaInstance.get<PageResult<AiKnowledge>>(`${Api.root}/list`, {
    params,
  });
}

export function aiKnowledgeEmbeddingModels() {
  return alovaInstance.get<AiKnowledgeEmbeddingModelOption[]>(
    `${Api.root}/embedding-models`,
  );
}

export function aiKnowledgeInfo(id: ID) {
  return alovaInstance.get<AiKnowledge>(`${Api.root}/${id}`);
}

export function aiKnowledgeAdd(data: AiKnowledgePayload) {
  return alovaInstance.postWithMsg<ID>(Api.root, data);
}

export function aiKnowledgeUpdate(data: AiKnowledgeUpdatePayload) {
  return alovaInstance.putWithMsg<ID>(Api.root, data);
}

export function aiKnowledgeChangeStatus(
  id: ID,
  enabled: boolean,
  version: number,
) {
  return alovaInstance.putWithMsg<ID>(`${Api.root}/${id}/status`, {
    enabled,
    version,
  });
}

export function aiKnowledgeRemove(id: ID, version: number) {
  return alovaInstance.deleteWithMsg<void>(`${Api.root}/${id}`, {
    params: { version },
  });
}

export function aiKnowledgeDocuments(id: ID) {
  return alovaInstance.get<AiKnowledgeDocument[]>(
    `${Api.root}/${id}/documents`,
  );
}

export function aiKnowledgeUpload(id: ID, file: Blob) {
  const formData = new FormData();
  formData.append('file', file);
  return alovaInstance.postWithMsg<AiKnowledgeDocument>(
    `${Api.root}/${id}/documents`,
    formData,
    {
      headers: { 'Content-Type': ContentTypeEnum.FORM_DATA },
      timeout: 5 * 60 * 1000,
    },
  );
}

export function aiKnowledgeReprocess(id: ID, documentId: ID) {
  return alovaInstance.postWithMsg<void>(
    `${Api.root}/${id}/documents/${documentId}/reprocess`,
  );
}

export function aiKnowledgeRemoveDocument(id: ID, documentId: ID) {
  return alovaInstance.deleteWithMsg<void>(
    `${Api.root}/${id}/documents/${documentId}`,
  );
}

export function aiKnowledgeReferences(id: ID) {
  return alovaInstance.get<AiAgentVersionReference[]>(
    `${Api.root}/${id}/references`,
  );
}

export function aiKnowledgeDownload(id: ID, documentId: ID) {
  return alovaInstance.get<Blob>(
    `${Api.root}/${id}/documents/${documentId}/content`,
    {
      isTransformResponse: false,
      responseType: 'blob',
      timeout: 5 * 60 * 1000,
    },
  );
}
