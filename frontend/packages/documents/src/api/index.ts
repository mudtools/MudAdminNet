import type { TreeImportPreviewVo, TreeImportResultVo } from '@mud/contracts';
import type {
  DocumentAccessLogItem,
  DocumentAccessLogQuery,
  DocumentBatchKnowledgeImportPayload,
  DocumentBatchKnowledgeImportResult,
  DocumentBatchMovePayload,
  DocumentCategory,
  DocumentCategoryPayload,
  DocumentCategoryReportItem,
  DocumentCategoryUpdatePayload,
  DocumentGrantConfig,
  DocumentItem,
  DocumentListQuery,
  DocumentPageResult,
  DocumentPermissionQuery,
  DocumentPolicy,
  DocumentPublicContentPayload,
  DocumentPublicResolvePayload,
  DocumentPublicShare,
  DocumentRecycleItem,
  DocumentRecyclePolicy,
  DocumentRecycleQuery,
  DocumentReportOverview,
  DocumentReportQuery,
  DocumentSaveGrantsPayload,
  DocumentShare,
  DocumentShareCreated,
  DocumentShareCreatePayload,
  DocumentShareQuery,
  DocumentShareRenewPayload,
  DocumentTag,
  DocumentTagPayload,
  DocumentTagQuery,
  DocumentTagUpdatePayload,
  DocumentTrendItem,
  DocumentTypeReportItem,
  DocumentUpdatePayload,
  DocumentUploadPayload,
} from '@mud/contracts/document';
import type { AlovaInstanceType, NativeResponse } from '@mud/contracts/http';

import { ContentTypeEnum } from '@mud/contracts/http';

enum Api {
  publicShare = '/document/public/share',
  root = '/document',
}

const blobRequestConfig = {
  isTransformResponse: false,
  responseType: 'blob' as const,
  timeout: 5 * 60 * 1000,
};

const exportRequestConfig = {
  ...blobRequestConfig,
  timeout: 60 * 1000,
};

/**
 * 文档中心 API 工厂：三端注入各自的 `runtime.http`，共享同一套 URL 与类型。
 * 写接口不使用 *WithMsg 变体，成功提示由调用方按业务结果给出。
 */
export function createDocumentApi(http: AlovaInstanceType) {
  return {
    documentList(params?: DocumentListQuery) {
      return http.get<DocumentPageResult<DocumentItem>>(`${Api.root}/list`, {
        params,
      });
    },

    /** 文档清单导出：与列表同口径筛选，服务端单次上限 10000 行 */
    documentExport(params?: DocumentListQuery) {
      return http.get<Blob>(`${Api.root}/export`, {
        ...exportRequestConfig,
        params,
      });
    },

    documentDetail(id: string) {
      return http.get<DocumentItem>(`${Api.root}/${id}`);
    },

    documentUpload(
      payload: DocumentUploadPayload,
      onProgress?: (percent: number) => void,
    ) {
      const formData = new FormData();
      const fileName =
        payload.file instanceof File ? payload.file.name : 'document';
      formData.append('file', payload.file, fileName);
      if (payload.name?.trim()) {
        formData.append('name', payload.name.trim());
      }
      formData.append('categoryId', payload.categoryId);
      for (const tagId of payload.tagIds) {
        formData.append('tagIds', tagId);
      }
      return http.post<string>(`${Api.root}/upload`, formData, {
        headers: { 'Content-Type': ContentTypeEnum.FORM_DATA },
        // 底层 axios 适配器支持进度回调；不支持时只是不更新百分比
        onUploadProgress: onProgress
          ? (event: { loaded: number; total?: number }) => {
              if (event.total && event.total > 0) {
                onProgress(
                  Math.min(100, Math.round((event.loaded / event.total) * 100)),
                );
              }
            }
          : undefined,
        timeout: 5 * 60 * 1000,
      });
    },

    documentUpdate(id: string, payload: DocumentUpdatePayload) {
      return http.put<void>(`${Api.root}/${id}`, payload);
    },

    documentPublish(id: string, version: number) {
      return http.post<void>(`${Api.root}/${id}/publish`, undefined, {
        params: { version },
      });
    },

    documentArchive(id: string, version: number) {
      return http.post<void>(`${Api.root}/${id}/archive`, undefined, {
        params: { version },
      });
    },

    documentRemove(ids: string[]) {
      return http.delete<void>(`${Api.root}/${ids.join(',')}`);
    },

    documentBatchMove(payload: DocumentBatchMovePayload) {
      return http.post<void>(`${Api.root}/batch/move`, payload);
    },

    documentPreview(id: string) {
      return http.get<Blob>(`${Api.root}/${id}/preview`, blobRequestConfig);
    },

    documentDownload(id: string) {
      return http.get<Blob>(`${Api.root}/${id}/download`, blobRequestConfig);
    },

    documentBatchDownload(ids: string[]) {
      return http.post<Blob>(
        `${Api.root}/batch/download`,
        { ids },
        blobRequestConfig,
      );
    },

    documentCategoryTree() {
      return http.get<DocumentCategory[]>(`${Api.root}/category/tree`);
    },

    documentCategoryCreate(payload: DocumentCategoryPayload) {
      return http.post<string>(`${Api.root}/category`, payload);
    },

    documentCategoryUpdate(id: string, payload: DocumentCategoryUpdatePayload) {
      return http.put<void>(`${Api.root}/category/${id}`, payload);
    },

    documentCategoryRemove(id: string) {
      return http.delete<void>(`${Api.root}/category/${id}`);
    },

    /** 下载文档分类树导入模板（含填写说明） */
    documentCategoryImportTemplate() {
      return http.get<NativeResponse<Blob>>(
        `${Api.root}/category/import/template`,
        { ...exportRequestConfig, isReturnNativeResponse: true },
      );
    },

    /** 导出当前分类树为可编辑底稿 */
    documentCategoryImportTreeTemplate() {
      return http.get<NativeResponse<Blob>>(
        `${Api.root}/category/import/tree-template`,
        { ...exportRequestConfig, isReturnNativeResponse: true },
      );
    },

    /** 解析分类导入文件，只预览不落库 */
    documentCategoryImportParse(file: File) {
      const formData = new FormData();
      formData.append('file', file);
      return http.post<TreeImportPreviewVo>(
        `${Api.root}/category/import/parse`,
        formData,
        { headers: { 'Content-Type': ContentTypeEnum.FORM_DATA } },
      );
    },

    /** 解析文本粘贴的分类路径 */
    documentCategoryImportParseText(text: string) {
      return http.post<TreeImportPreviewVo>(
        `${Api.root}/category/import/parse-text`,
        { text },
      );
    },

    /** 确认导入分类树：整批事务 */
    documentCategoryImportExcel(file: File) {
      const formData = new FormData();
      formData.append('file', file);
      return http.post<TreeImportResultVo>(
        `${Api.root}/category/import`,
        formData,
        { headers: { 'Content-Type': ContentTypeEnum.FORM_DATA } },
      );
    },

    /** 确认导入文本粘贴的分类路径 */
    documentCategoryImportText(text: string) {
      return http.post<TreeImportResultVo>(`${Api.root}/category/import/text`, {
        text,
      });
    },

    documentTagList(params?: DocumentTagQuery) {
      return http.get<DocumentPageResult<DocumentTag>>(`${Api.root}/tag`, {
        params,
      });
    },

    documentTagCreate(payload: DocumentTagPayload) {
      return http.post<string>(`${Api.root}/tag`, payload);
    },

    documentTagUpdate(id: string, payload: DocumentTagUpdatePayload) {
      return http.put<void>(`${Api.root}/tag/${id}`, payload);
    },

    documentTagRemove(id: string) {
      return http.delete<void>(`${Api.root}/tag/${id}`);
    },

    documentPolicy() {
      return http.get<DocumentPolicy>(`${Api.root}/policy`);
    },

    documentRecyclePolicy() {
      return http.get<DocumentRecyclePolicy>(`${Api.root}/recycle/policy`);
    },

    documentRecycleClear() {
      return http.post<number>(`${Api.root}/recycle/clear`);
    },

    documentRecycleList(params?: DocumentRecycleQuery) {
      return http.get<DocumentPageResult<DocumentRecycleItem>>(
        `${Api.root}/recycle/list`,
        { params },
      );
    },

    documentRecycleRestore(ids: string[]) {
      return http.post<void>(`${Api.root}/recycle/restore`, { ids });
    },

    documentRecyclePurge(ids: string[]) {
      return http.delete<void>(`${Api.root}/recycle/purge`, { ids });
    },

    documentRecyclePreview(id: string) {
      return http.get<Blob>(
        `${Api.root}/recycle/${id}/preview`,
        blobRequestConfig,
      );
    },

    documentRecycleDownload(id: string) {
      return http.get<Blob>(
        `${Api.root}/recycle/${id}/download`,
        blobRequestConfig,
      );
    },

    documentPermissionList(params?: DocumentPermissionQuery) {
      return http.get<DocumentPageResult<DocumentItem>>(
        `${Api.root}/permission/list`,
        { params },
      );
    },

    documentGrants(id: string) {
      return http.get<DocumentGrantConfig>(`${Api.root}/${id}/grants`);
    },

    documentSaveGrants(id: string, payload: DocumentSaveGrantsPayload) {
      return http.put<number>(`${Api.root}/${id}/grants`, payload);
    },

    documentShareList(params?: DocumentShareQuery) {
      return http.get<DocumentPageResult<DocumentShare>>(
        `${Api.root}/share/list`,
        { params },
      );
    },

    documentShareCreate(payload: DocumentShareCreatePayload) {
      return http.post<DocumentShareCreated>(`${Api.root}/share`, {
        ...payload,
        maxVisit: payload.maxVisit == null ? null : String(payload.maxVisit),
      });
    },

    documentShareCancel(id: string, version: number) {
      return http.put<void>(`${Api.root}/share/${id}/cancel`, undefined, {
        params: { version },
      });
    },

    documentShareRenew(id: string, payload: DocumentShareRenewPayload) {
      return http.post<DocumentShareCreated>(
        `${Api.root}/share/${id}/renew`,
        payload,
      );
    },

    documentShareRemove(id: string) {
      return http.delete<void>(`${Api.root}/share/${id}`);
    },

    documentPublicShareResolve(payload: DocumentPublicResolvePayload) {
      return http.post<DocumentPublicShare>(
        `${Api.publicShare}/resolve`,
        { code: payload.code, password: payload.password || null },
        {
          errorMessageMode: 'none',
          skipUnauthorizedHandler: true,
          withToken: false,
        },
      );
    },

    documentPublicShareContent(payload: DocumentPublicContentPayload) {
      return http.post<Blob>(
        `${Api.publicShare}/content`,
        {
          code: payload.code,
          download: payload.download,
          password: payload.password || null,
        },
        {
          ...blobRequestConfig,
          errorMessageMode: 'none',
          skipUnauthorizedHandler: true,
          withToken: false,
        },
      );
    },

    documentBatchKnowledgeImport(payload: DocumentBatchKnowledgeImportPayload) {
      return http.post<DocumentBatchKnowledgeImportResult>(
        `${Api.root}/batch/knowledge-import`,
        payload,
      );
    },

    documentReportOverview(params?: DocumentReportQuery) {
      return http.get<DocumentReportOverview>(`${Api.root}/report/overview`, {
        params,
      });
    },

    documentReportByType(params?: DocumentReportQuery) {
      return http.get<DocumentTypeReportItem[]>(`${Api.root}/report/by-type`, {
        params,
      });
    },

    documentReportByCategory(params?: DocumentReportQuery) {
      return http.get<DocumentCategoryReportItem[]>(
        `${Api.root}/report/by-category`,
        { params },
      );
    },

    documentReportTrend(params?: DocumentReportQuery) {
      return http.get<DocumentTrendItem[]>(`${Api.root}/report/trend`, {
        params,
      });
    },

    documentReportByTypeExport(params?: DocumentReportQuery) {
      return http.get<Blob>(`${Api.root}/report/by-type/export`, {
        ...exportRequestConfig,
        params,
      });
    },

    documentReportByCategoryExport(params?: DocumentReportQuery) {
      return http.get<Blob>(`${Api.root}/report/by-category/export`, {
        ...exportRequestConfig,
        params,
      });
    },

    documentAccessLogList(params?: DocumentAccessLogQuery) {
      return http.get<DocumentPageResult<DocumentAccessLogItem>>(
        `${Api.root}/access-log/list`,
        { params },
      );
    },

    documentAccessLogExport(params?: DocumentAccessLogQuery) {
      return http.get<Blob>(`${Api.root}/access-log/export`, {
        ...exportRequestConfig,
        params,
      });
    },

    documentFavoriteAdd(id: string) {
      return http.post<boolean>(`${Api.root}/${id}/favorite`);
    },

    documentFavoriteRemove(id: string) {
      return http.delete<boolean>(`${Api.root}/${id}/favorite`);
    },
  };
}

export type DocumentApi = ReturnType<typeof createDocumentApi>;
