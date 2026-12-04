import { createDocumentApi } from '@mud/documents/api';

import { runtime } from '@/runtime';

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
  documentBatchMove,
  documentCategoryCreate,
  documentCategoryRemove,
  documentCategoryTree,
  documentCategoryUpdate,
  documentDetail,
  documentDownload,
  documentFavoriteAdd,
  documentFavoriteRemove,
  documentGrants,
  documentKnowledgeImport,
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
