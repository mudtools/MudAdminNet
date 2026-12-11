/**
 * 文档端点客户端（AI「保存为文档」）。
 * 共享包只允许在 `src/api` 目录承载业务路由字面量，故本文件是 `/document/generate` 的唯一出处。
 */

import type { ID, IDS } from '@mud/contracts';

/** 同时满足 `@mud/core/ai` 的 AiHttp 与各端 http 适配器的最小签名 */
export interface DocumentHttp {
  post<T>(
    url: string,
    data?: unknown,
    config?: Record<string, unknown>,
  ): PromiseLike<T>;
}

/** 生成 xlsx 的工作表（与后端 `DocumentGenerateSheetBo` 同名同形） */
export interface AiDocumentGenerateSheet {
  sheetName: string;
  headers: string[];
  rows: string[][];
}

/**
 * 「保存为文档」请求：内容来自对话，写入由用户显式触发（受控生成，非写类工具）。
 * categoryId 传 0 或省略时由后端回退到默认分类；format=xlsx 时必须提供 tables。
 */
export interface AiDocumentGeneratePayload {
  title: string;
  format: 'docx' | 'xlsx';
  markdown?: string;
  categoryId?: ID;
  tagIds?: IDS;
  tables?: AiDocumentGenerateSheet[];
}

/** 文档生成端点 */
export const DOCUMENT_GENERATE_PATH = '/document/generate';

/** 创建文档 API（三端共用，由各自 `runtime.http` 注入） */
export function createDocumentApi(http: DocumentHttp) {
  return {
    generate: async (payload: AiDocumentGeneratePayload): Promise<number> =>
      await http.post<number>(DOCUMENT_GENERATE_PATH, payload),
  };
}
