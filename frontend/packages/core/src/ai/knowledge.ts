import type {
  AiKnowledgeCatalogDetail,
  AiKnowledgeCatalogDocument,
  AiKnowledgeCatalogItem,
  AiKnowledgeChunk,
  AiPageResult,
} from '@mud/contracts/ai';

import type { AiHttp } from './client.js';

export enum AiKnowledgeApiPath {
  Catalog = '/ai/knowledge/catalog',
}

/** 列表分页入参；省略时由服务端取默认页大小（目录 20 / 文档 50）。 */
export interface AiKnowledgePageQuery {
  pageNum?: number;
  pageSize?: number;
}

/** 原文下载地址；由各端用自己的 http 适配器以 blob 方式请求。 */
export function aiKnowledgeContentPath(
  knowledgeId: number | string,
  documentId: number | string,
) {
  return `/ai/knowledge/${encodeURIComponent(String(knowledgeId))}/documents/${encodeURIComponent(String(documentId))}/content`;
}

/** 分段定位地址（引用回跳与分段浏览共用，服务端按 ReadBit 逐库裁决）。 */
export function aiKnowledgeChunksPath(
  knowledgeId: number | string,
  documentId: number | string,
) {
  return `${AiKnowledgeApiPath.Catalog}/${encodeURIComponent(String(knowledgeId))}/documents/${encodeURIComponent(String(documentId))}/chunks`;
}

export interface AiKnowledgeApi {
  chunks(
    knowledgeId: number | string,
    documentId: number | string,
    options?: AiKnowledgePageQuery & {
      chunkId?: number | string;
      keyword?: string;
    },
  ): Promise<AiPageResult<AiKnowledgeChunk>>;
  detail(knowledgeId: number | string): Promise<AiKnowledgeCatalogDetail>;
  documents(
    knowledgeId: number | string,
    page?: AiKnowledgePageQuery,
  ): Promise<AiPageResult<AiKnowledgeCatalogDocument>>;
  list(
    page?: AiKnowledgePageQuery,
    keyword?: null | string,
  ): Promise<AiPageResult<AiKnowledgeCatalogItem>>;
}

/**
 * 业务端只读知识库 API（`@mud/core/ai`）。
 * 只依赖注入的 http 适配器；权限码 `ai:knowledge:apply` + QueryBit 由服务端裁决。
 */
export function createAiKnowledgeApi(http: AiHttp): AiKnowledgeApi {
  return {
    list: async (page, keyword) =>
      await http.get<AiPageResult<AiKnowledgeCatalogItem>>(
        AiKnowledgeApiPath.Catalog,
        {
          params: {
            ...(page?.pageNum ? { pageNum: page.pageNum } : {}),
            ...(page?.pageSize ? { pageSize: page.pageSize } : {}),
            ...(keyword ? { keyword } : {}),
          },
        },
      ),
    detail: async (knowledgeId) =>
      await http.get<AiKnowledgeCatalogDetail>(
        `${AiKnowledgeApiPath.Catalog}/${encodeURIComponent(String(knowledgeId))}`,
      ),
    documents: async (knowledgeId, page) =>
      await http.get<AiPageResult<AiKnowledgeCatalogDocument>>(
        `${AiKnowledgeApiPath.Catalog}/${encodeURIComponent(String(knowledgeId))}/documents`,
        {
          params: {
            ...(page?.pageNum ? { pageNum: page.pageNum } : {}),
            ...(page?.pageSize ? { pageSize: page.pageSize } : {}),
          },
        },
      ),
    chunks: async (knowledgeId, documentId, options) =>
      await http.get<AiPageResult<AiKnowledgeChunk>>(
        aiKnowledgeChunksPath(knowledgeId, documentId),
        {
          params: {
            ...(options?.pageNum ? { pageNum: options.pageNum } : {}),
            ...(options?.pageSize ? { pageSize: options.pageSize } : {}),
            ...(options?.chunkId !== undefined
              ? { chunkId: options.chunkId }
              : {}),
            ...(options?.keyword ? { keyword: options.keyword } : {}),
          },
        },
      ),
  };
}
