import type { PageQuery } from '@/api/common';

export type DocumentStatus = 'Archived' | 'Draft' | 'Published';
export type DocumentSubjectType = 'Dept' | 'Role' | 'User';
export type AllowedDocumentAction =
  | 'archive'
  | 'delete'
  | 'download'
  | 'edit'
  | 'grant'
  | 'publish'
  | 'share'
  | 'view';

export interface DocumentTagSummary {
  color: string;
  id: string;
  name: string;
}

export interface DocumentCategory {
  children?: DocumentCategory[];
  code: string;
  color?: null | string;
  createTime?: null | string;
  description?: null | string;
  icon?: null | string;
  id: string;
  isSystem: boolean;
  name: string;
  parentId: string;
  sort: number;
  updateTime?: null | string;
  version: number;
}

export interface DocumentTag {
  color: string;
  createTime?: null | string;
  id: string;
  name: string;
  updateTime?: null | string;
  useCount: number;
}

export interface DocumentKnowledgeImport {
  documentId: string;
  knowledgeId: string;
  knowledgeName: string;
  lastError?: null | string;
  status: string;
}

export interface DocumentItem {
  allowedActions?: AllowedDocumentAction[];
  categoryId: string;
  categoryName?: null | string;
  code: string;
  contentType: string;
  createTime: string;
  fileSize: string;
  fileSuffix: string;
  id: string;
  knowledgeImports: DocumentKnowledgeImport[];
  name: string;
  ownerDeptId?: string;
  ownerId: string;
  ownerName?: null | string;
  status: DocumentStatus;
  tagIds: string[];
  tags: DocumentTagSummary[];
  updateTime?: null | string;
  version: number;
}

export interface DocumentRecycleItem extends DocumentItem {
  deletedByName?: null | string;
  deletedTime: string;
}

export interface DocumentListQuery extends PageQuery {
  categoryId?: string;
  keyword?: string;
  status?: DocumentStatus;
  tagIds?: string[];
}

export interface DocumentUploadPayload {
  categoryId: string;
  file: Blob;
  name?: string;
  tagIds: string[];
}

export interface DocumentUpdatePayload {
  categoryId: string;
  id: string;
  name: string;
  tagIds: string[];
  version: number;
}

export interface DocumentBatchMovePayload {
  categoryId: string;
  ids: string[];
}

export interface DocumentKnowledgeImportPayload {
  knowledgeIds: string[];
}

export interface DocumentCategoryPayload {
  code: string;
  color?: null | string;
  description?: null | string;
  icon?: null | string;
  name: string;
  parentId: string;
  sort: number;
}

export interface DocumentCategoryUpdatePayload extends DocumentCategoryPayload {
  id: string;
  version: number;
}

export interface DocumentTagPayload {
  color: string;
  name: string;
}

export interface DocumentTagUpdatePayload extends DocumentTagPayload {
  id: string;
}

export interface DocumentTagQuery extends PageQuery {
  keyword?: string;
}

export interface DocumentRecycleQuery extends PageQuery {
  categoryId?: string;
  keyword?: string;
}

export interface DocumentPermissionQuery extends PageQuery {
  categoryId?: string;
  keyword?: string;
  status?: DocumentStatus;
}

export interface DocumentShare {
  categoryId: string;
  categoryName?: null | string;
  createByName?: null | string;
  createTime?: null | string;
  documentId: string;
  documentName: string;
  expireTime: string;
  hasPassword: boolean;
  id: string;
  isCancelled: boolean;
  isExhausted: boolean;
  isExpired: boolean;
  maxVisit?: null | string;
  shareCode: string;
  version: number;
  visitCount: string;
}

export type ComputedDocumentShareStatus =
  'Active' | 'Cancelled' | 'Expired' | 'LimitReached';

export interface DocumentShareQuery extends PageQuery {
  categoryId?: string;
  documentName?: string;
  shareCode?: string;
  status?: ComputedDocumentShareStatus;
}

export interface DocumentShareCreatePayload {
  documentId: string;
  expireTime?: null | string;
  maxVisit?: null | string;
  password?: null | string;
}

export interface DocumentShareCreated {
  id: string;
  shareCode: string;
}

export interface DocumentPolicy {
  accessLogRetentionDays: number;
  allowedExtensions: string[];
  batchDownloadMaxBytes: string;
  batchOperationMaxCount: number;
  maxUploadBytes: string;
  recycleRetentionDays: number;
  shareDefaultExpireDays: number;
  shareMaxExpireDays: number;
}

export interface DocumentRecyclePolicy {
  recycleRetentionDays: number;
}

export interface DocumentPublicShare {
  contentType: string;
  expireTime: string;
  fileName: string;
  fileSize: string;
  fileSuffix: string;
  requiresPassword: boolean;
}

export interface DocumentPublicResolvePayload {
  code: string;
  password?: null | string;
}

export interface DocumentPublicContentPayload extends DocumentPublicResolvePayload {
  download: boolean;
}

export interface DocumentReportOverview {
  activeShareCount: number;
  documentCount: number;
  recycleCount: number;
  todayAccessCount: number;
  todayUploadCount: number;
  totalSize: string;
}

export interface DocumentTypeReportItem {
  documentCount: number;
  fileSuffix: string;
  totalSize: string;
}

export interface DocumentCategoryReportItem {
  categoryId: string;
  categoryName: string;
  documentCount: number;
  totalSize: string;
}
