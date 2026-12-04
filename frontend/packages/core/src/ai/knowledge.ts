import type {
  AiKnowledgeCatalogDetail,
  AiKnowledgeCatalogDocument,
  AiKnowledgeCatalogItem,
} from '@mud/contracts/ai';

import type { AiHttp } from './client.js';

export enum AiKnowledgeApiPath {
  Catalog = '/ai/knowledge/catalog',
}

/** 原文下载地址；由各端用自己的 http 适配器以 blob 方式请求。 */
export function aiKnowledgeContentPath(
  knowledgeId: number | string,
  documentId: number | string,
) {
  return `/ai/knowledge/${encodeURIComponent(String(knowledgeId))}/documents/${encodeURIComponent(String(documentId))}/content`;
}

export interface AiKnowledgeApi {
  detail(knowledgeId: number | string): Promise<AiKnowledgeCatalogDetail>;
  documents(
    knowledgeId: number | string,
  ): Promise<AiKnowledgeCatalogDocument[]>;
  list(keyword?: null | string): Promise<AiKnowledgeCatalogItem[]>;
}

/**
 * 业务端只读知识库 API（`@mud/core/ai`）。
 * 只依赖注入的 http 适配器；权限码 `ai:knowledge:apply` + QueryBit 由服务端裁决。
 */
export function createAiKnowledgeApi(http: AiHttp): AiKnowledgeApi {
  return {
    list: async (keyword) =>
      await http.get<AiKnowledgeCatalogItem[]>(AiKnowledgeApiPath.Catalog, {
        params: keyword ? { keyword } : undefined,
      }),
    detail: async (knowledgeId) =>
      await http.get<AiKnowledgeCatalogDetail>(
        `${AiKnowledgeApiPath.Catalog}/${encodeURIComponent(String(knowledgeId))}`,
      ),
    documents: async (knowledgeId) =>
      await http.get<AiKnowledgeCatalogDocument[]>(
        `${AiKnowledgeApiPath.Catalog}/${encodeURIComponent(String(knowledgeId))}/documents`,
      ),
  };
}
