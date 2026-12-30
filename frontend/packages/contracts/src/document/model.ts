/** 文档中心契约：状态、动作、查询、DTO 与分享/回收站/报表模型。 */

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

/** 文档列表范围：全部 / 我的 / 共享给我 / 最近访问 / 我的收藏。 */
export type DocumentScope = 'all' | 'favorite' | 'mine' | 'recent' | 'shared';

/** 分页查询基础参数，与后端 PageQuery 对齐。 */
export interface DocumentPageQueryBase {
  isAsc?: string;
  orderByColumn?: string;
  pageNum?: number;
  pageSize?: number;
  [key: string]: any;
}

/** 分页结果，与后端 PageResult 对齐。 */
export interface DocumentPageResult<T> {
  rows: T[];
  total: number;
}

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
  favorite?: boolean;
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

export interface DocumentListQuery extends DocumentPageQueryBase {
  categoryId?: string;
  keyword?: string;
  scope?: DocumentScope;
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

/** 批量导入入参：文档与目标库均为多选，后端按（文档, 库）对做判重。 */
export interface DocumentBatchKnowledgeImportPayload {
  documentIds: string[];
  knowledgeIds: string[];
}

/**
 * 批量导入结果：`submittedDocumentIds` 为至少向一个目标库发起导入的文档，
 * `duplicatedDocumentIds` 为目标库全部已有、整篇跳过的文档。
 */
export interface DocumentBatchKnowledgeImportResult {
  duplicatedDocumentIds: string[];
  submittedDocumentIds: string[];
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

export interface DocumentTagQuery extends DocumentPageQueryBase {
  keyword?: string;
}

export interface DocumentRecycleQuery extends DocumentPageQueryBase {
  categoryId?: string;
  keyword?: string;
}

export interface DocumentPermissionQuery extends DocumentPageQueryBase {
  categoryId?: string;
  keyword?: string;
  status?: DocumentStatus;
}

export interface DocumentGrantItem {
  actions: string;
  subjectId: string;
  subjectType: number;
}

export interface DocumentGrantInheritedGroup {
  groupId: string;
  groupName?: null | string;
  items: DocumentGrantItem[];
}

export interface DocumentGrantConfig {
  resourceType: string;
  resourceId: string;
  version: number;
  items: DocumentGrantItem[];
  inherited: DocumentGrantInheritedGroup[];
}

export interface DocumentSaveGrantsPayload {
  items: DocumentGrantItem[];
  version: number;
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

export interface DocumentShareQuery extends DocumentPageQueryBase {
  categoryId?: string;
  documentName?: string;
  shareCode?: string;
  status?: ComputedDocumentShareStatus;
}

export interface DocumentShareCreatePayload {
  documentId: string;
  /** 按天设置有效期；与 expireTime 二选一，后端优先采用显式时间 */
  expireDays?: null | number;
  expireTime?: null | string;
  maxVisit?: null | string;
  password?: null | string;
}

export interface DocumentShareCreated {
  id: string;
  shareCode: string;
}

export interface DocumentShareRenewPayload {
  expireDays?: null | number;
  expireTime?: null | string;
  maxVisit?: null | string;
  regenerateCode?: boolean;
  version: number;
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

export interface DocumentAccessLogItem {
  action: string;
  createTime: string;
  documentId: string;
  documentName: string;
  fileSuffix: string;
  id: string;
  ip?: null | string;
  userAgent?: null | string;
  userId?: null | string;
  userName?: null | string;
}

export interface DocumentAccessLogQuery extends DocumentPageQueryBase {
  action?: string;
  beginTime?: null | string;
  documentId?: string;
  endTime?: null | string;
  userId?: string;
}

export interface DocumentReportQuery {
  beginTime?: null | string;
  endTime?: null | string;
}

export interface DocumentReportOverview {
  accessCount: number;
  activeShareCount: number;
  documentCount: number;
  recycleCount: number;
  todayAccessCount: number;
  todayUploadCount: number;
  totalSize: string;
  uploadCount: number;
}

export interface DocumentTrendItem {
  accessCount: number;
  date: string;
  uploadCount: number;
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
