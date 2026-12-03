import type { PageResult } from '@/api/common';

import type {
  DocumentBatchMovePayload,
  DocumentCategory,
  DocumentCategoryPayload,
  DocumentCategoryReportItem,
  DocumentCategoryUpdatePayload,
  DocumentItem,
  DocumentKnowledgeImportPayload,
  DocumentListQuery,
  DocumentPermissionQuery,
  DocumentPublicContentPayload,
  DocumentPublicResolvePayload,
  DocumentPublicShare,
  DocumentRecycleItem,
  DocumentRecycleQuery,
  DocumentReportOverview,
  DocumentShare,
  DocumentShareCreatePayload,
  DocumentShareQuery,
  DocumentTag,
  DocumentTagPayload,
  DocumentTagQuery,
  DocumentTagUpdatePayload,
  DocumentTypeReportItem,
  DocumentUpdatePayload,
  DocumentUploadPayload,
} from './model';

import { ContentTypeEnum } from '@/api/helper';
import type {
  ResourceGrantConfig,
  SaveResourceGrantsPayload,
} from '@/api/security/resource-grant';
import { runtime } from '@/runtime';

enum Api {
  publicShare = '/document/public/share',
  root = '/document',
}

const blobRequestConfig = {
  isTransformResponse: false,
  responseType: 'blob' as const,
  timeout: 5 * 60 * 1000,
};

export function documentList(params?: DocumentListQuery) {
  return runtime.http.get<PageResult<DocumentItem>>(`${Api.root}/list`, {
    params,
  });
}

export function documentUpload(payload: DocumentUploadPayload) {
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
  return runtime.http.postWithMsg<string>(`${Api.root}/upload`, formData, {
    headers: { 'Content-Type': ContentTypeEnum.FORM_DATA },
    timeout: 5 * 60 * 1000,
  });
}

export function documentUpdate(id: string, payload: DocumentUpdatePayload) {
  return runtime.http.putWithMsg<void>(`${Api.root}/${id}`, payload);
}

export function documentPublish(id: string, version: number) {
  return runtime.http.postWithMsg<void>(
    `${Api.root}/${id}/publish`,
    undefined,
    {
      params: { version },
    },
  );
}

export function documentArchive(id: string, version: number, archived = true) {
  return runtime.http.postWithMsg<void>(
    `${Api.root}/${id}/archive`,
    undefined,
    {
      params: { archived, version },
    },
  );
}

export function documentRemove(ids: string[]) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${ids.join(',')}`);
}

export function documentBatchMove(payload: DocumentBatchMovePayload) {
  return runtime.http.postWithMsg<void>(`${Api.root}/batch/move`, payload);
}

export function documentPreview(id: string) {
  return runtime.http.get<Blob>(`${Api.root}/${id}/preview`, blobRequestConfig);
}

export function documentDownload(id: string) {
  return runtime.http.get<Blob>(
    `${Api.root}/${id}/download`,
    blobRequestConfig,
  );
}

export function documentBatchDownload(ids: string[]) {
  return runtime.http.post<Blob>(
    `${Api.root}/batch/download`,
    { ids },
    blobRequestConfig,
  );
}

export function documentCategoryTree() {
  return runtime.http.get<DocumentCategory[]>(`${Api.root}/category/tree`);
}

export function documentCategoryCreate(payload: DocumentCategoryPayload) {
  return runtime.http.postWithMsg<string>(`${Api.root}/category`, payload);
}

export function documentCategoryUpdate(
  id: string,
  payload: DocumentCategoryUpdatePayload,
) {
  return runtime.http.putWithMsg<void>(`${Api.root}/category/${id}`, payload);
}

export function documentCategoryRemove(id: string) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/category/${id}`);
}

export function documentTagList(params?: DocumentTagQuery) {
  return runtime.http.get<PageResult<DocumentTag>>(`${Api.root}/tag`, {
    params,
  });
}

export function documentTagCreate(payload: DocumentTagPayload) {
  return runtime.http.postWithMsg<string>(`${Api.root}/tag`, payload);
}

export function documentTagUpdate(
  id: string,
  payload: DocumentTagUpdatePayload,
) {
  return runtime.http.putWithMsg<void>(`${Api.root}/tag/${id}`, payload);
}

export function documentTagRemove(id: string) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/tag/${id}`);
}

export function documentRecycleList(params?: DocumentRecycleQuery) {
  return runtime.http.get<PageResult<DocumentRecycleItem>>(
    `${Api.root}/recycle/list`,
    { params },
  );
}

export function documentRecycleRestore(ids: string[]) {
  return runtime.http.postWithMsg<void>(`${Api.root}/recycle/restore`, { ids });
}

export function documentRecyclePurge(ids: string[]) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/recycle/purge`, { ids });
}

export function documentRecyclePreview(id: string) {
  return runtime.http.get<Blob>(
    `${Api.root}/recycle/${id}/preview`,
    blobRequestConfig,
  );
}

export function documentRecycleDownload(id: string) {
  return runtime.http.get<Blob>(
    `${Api.root}/recycle/${id}/download`,
    blobRequestConfig,
  );
}

export function documentPermissionList(params?: DocumentPermissionQuery) {
  return runtime.http.get<PageResult<DocumentItem>>(
    `${Api.root}/permission/list`,
    { params },
  );
}

export function documentGrants(id: string) {
  return runtime.http.get<ResourceGrantConfig>(`${Api.root}/${id}/grants`);
}

export function documentSaveGrants(
  id: string,
  payload: SaveResourceGrantsPayload,
) {
  return runtime.http.putWithMsg<number>(`${Api.root}/${id}/grants`, payload);
}

export function documentShareList(params?: DocumentShareQuery) {
  return runtime.http.get<PageResult<DocumentShare>>(`${Api.root}/share/list`, {
    params,
  });
}

export function documentShareCreate(payload: DocumentShareCreatePayload) {
  return runtime.http.postWithMsg<string>(`${Api.root}/share`, {
    ...payload,
    maxVisit: payload.maxVisit == null ? null : String(payload.maxVisit),
  });
}

export function documentShareCancel(id: string, version: number) {
  return runtime.http.putWithMsg<void>(
    `${Api.root}/share/${id}/cancel`,
    undefined,
    {
      params: { version },
    },
  );
}

export function documentShareRemove(id: string) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/share/${id}`);
}

export function documentPublicShareResolve(
  payload: DocumentPublicResolvePayload,
) {
  return runtime.http.post<DocumentPublicShare>(
    `${Api.publicShare}/resolve`,
    { code: payload.code, password: payload.password || null },
    {
      errorMessageMode: 'none',
      skipUnauthorizedHandler: true,
      withToken: false,
    },
  );
}

export function documentPublicShareContent(
  payload: DocumentPublicContentPayload,
) {
  return runtime.http.post<Blob>(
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
}

export function documentKnowledgeImport(
  id: string,
  payload: DocumentKnowledgeImportPayload,
) {
  return runtime.http.postWithMsg<string>(
    `${Api.root}/${id}/knowledge-import`,
    payload,
  );
}

export function documentReportOverview() {
  return runtime.http.get<DocumentReportOverview>(
    `${Api.root}/report/overview`,
  );
}

export function documentReportByType() {
  return runtime.http.get<DocumentTypeReportItem[]>(
    `${Api.root}/report/by-type`,
  );
}

export function documentReportByCategory() {
  return runtime.http.get<DocumentCategoryReportItem[]>(
    `${Api.root}/report/by-category`,
  );
}
