import { runtime } from '@/runtime';
import { createDocumentApi } from '@mud/documents/api';

/**
 * 文档中心 API：实现下沉到 `@mud/documents/api`，管理端只注入 `runtime.http`。
 * 保留逐个命名导出，避免改动大量既有调用点。
 */
const api = createDocumentApi(runtime.http);

export { api as documentApi };

export const {
  documentAccessLogExport,
  documentAccessLogList,
  documentArchive,
  documentBatchDownload,
  documentBatchKnowledgeImport,
  documentBatchMove,
  documentCategoryCreate,
  documentCategoryImportExcel,
  documentCategoryImportParse,
  documentCategoryImportParseText,
  documentCategoryImportTemplate,
  documentCategoryImportText,
  documentCategoryImportTreeTemplate,
  documentCategoryRemove,
  documentCategoryTree,
  documentCategoryUpdate,
  documentDetail,
  documentDownload,
  documentExport,
  documentFavoriteAdd,
  documentFavoriteRemove,
  documentGrants,
  documentList,
  documentPermissionList,
  documentPolicy,
  documentPreview,
  documentPublicShareContent,
  documentPublicShareResolve,
  documentPublish,
  documentRecycleClear,
  documentRecycleDownload,
  documentRecycleList,
  documentRecyclePolicy,
  documentRecyclePreview,
  documentRecyclePurge,
  documentRecycleRestore,
  documentRemove,
  documentReportByCategory,
  documentReportByCategoryExport,
  documentReportByType,
  documentReportByTypeExport,
  documentReportOverview,
  documentReportTrend,
  documentSaveGrants,
  documentShareCancel,
  documentShareCreate,
  documentShareList,
  documentShareRemove,
  documentShareRenew,
  documentTagCreate,
  documentTagList,
  documentTagRemove,
  documentTagUpdate,
  documentUpdate,
  documentUpload,
} = api;
