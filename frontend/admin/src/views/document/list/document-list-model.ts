import type {
  AllowedDocumentAction,
  DocumentItem,
  DocumentStatus,
  DocumentTag,
} from '@/api/document/model';
import type { MenuProps } from 'antdv-next';

import type { Ref } from 'vue';

import { documentStatusTag } from '@/views/document/shared';
import { formatDateTime } from '@mud/foundation';

export type DocumentTranslator = (
  key: string,
  params?: Record<string, unknown>,
) => string;

/** 列表页各功能码的授权结果，集中计算后分发给选择、批量与行内操作 */
export interface DocumentPermissionFlags {
  canAddCategory: boolean;
  canArchive: boolean;
  canDownload: boolean;
  canEdit: boolean;
  canList: boolean;
  canPreview: boolean;
  canPublish: boolean;
  canRemove: boolean;
  canSetPermission: boolean;
  canShare: boolean;
  canUpload: boolean;
}

export function createDocumentPermissions(
  hasAccessByCodes: (codes: string[]) => boolean,
): DocumentPermissionFlags {
  return {
    canAddCategory: hasAccessByCodes(['document:category:add']),
    canArchive: hasAccessByCodes(['document:document:archive']),
    canDownload: hasAccessByCodes(['document:document:download']),
    canEdit: hasAccessByCodes(['document:document:edit']),
    canList: hasAccessByCodes(['document:list']),
    canPreview: hasAccessByCodes(['document:document:preview']),
    canPublish: hasAccessByCodes(['document:document:publish']),
    canRemove: hasAccessByCodes(['document:document:remove']),
    canSetPermission: hasAccessByCodes(['document:permission:set']),
    canShare: hasAccessByCodes(['document:document:share']),
    canUpload: hasAccessByCodes(['document:document:upload']),
  };
}

/** 卡片操作需要的权限开关，统一透传给操作区组件 */
export function createCardPermissions(flags: DocumentPermissionFlags) {
  return {
    canArchive: flags.canArchive,
    canDownload: flags.canDownload,
    canEdit: flags.canEdit,
    canPreview: flags.canPreview,
    canPublish: flags.canPublish,
    canRemove: flags.canRemove,
    canSetPermission: flags.canSetPermission,
    canShare: flags.canShare,
  };
}

/** 后端逐行返回的动作集合；缺失时回退为功能码判断，避免旧数据直接禁用全部操作。 */
export function isAllowed(
  record: DocumentItem,
  action: AllowedDocumentAction,
): boolean {
  return record.allowedActions?.includes(action) ?? true;
}

const knowledgeStatusMeta: Record<string, { color: string }> = {
  Pending: { color: 'default' },
  Processing: { color: 'processing' },
  Ready: { color: 'success' },
  Failed: { color: 'error' },
};

const knowledgeStatusKeys: Record<string, string> = {
  Pending: 'pages.document.list.knowledgePending',
  Processing: 'pages.document.list.knowledgeProcessing',
  Ready: 'pages.document.list.knowledgeReady',
  Failed: 'pages.document.list.knowledgeFailed',
};

export function knowledgeStatusLabel(status: string, t: DocumentTranslator) {
  const key = knowledgeStatusKeys[status];
  return key ? t(key) : status;
}

export const KNOWLEDGE_STATUS_META = knowledgeStatusMeta;

const documentStatusKeys: Record<string, string> = {
  Archived: 'pages.document.list.statusArchived',
  Draft: 'pages.document.list.statusDraft',
  Published: 'pages.document.list.statusPublished',
};

export function documentStatusLabel(status: string, t: DocumentTranslator) {
  const key = documentStatusKeys[status];
  return key ? t(key) : documentStatusTag(status).label;
}

/** 表格与卡片共用同一份查询参数映射：空值不下发，避免生成空串条件 */
export function buildDocumentQuery(
  values: Record<string, any>,
  page: { pageNum: number; pageSize: number },
) {
  const keyword = String(values.keyword ?? '').trim();
  const tagIds: string[] = Array.isArray(values.tagIds) ? values.tagIds : [];
  return {
    categoryId:
      values.categoryId && values.categoryId !== 'ALL'
        ? values.categoryId
        : undefined,
    keyword: keyword || undefined,
    pageNum: page.pageNum,
    pageSize: page.pageSize,
    status: (values.status || undefined) as DocumentStatus | undefined,
    tagIds: tagIds.length ? tagIds : undefined,
  };
}

/** 列表时间展示：空值统一显示占位符 */
export function formatDocumentTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}

/** 标签与分类字典加载：任一失败仅提示，不阻塞列表 */
export async function loadDocumentLookups(
  loadCategories: () => Promise<unknown>,
  fetchTags: (params: {
    pageNum: number;
    pageSize: number;
  }) => Promise<{ rows?: DocumentTag[] }>,
  tags: Ref<DocumentTag[]>,
  t: DocumentTranslator,
): Promise<string> {
  const [categoryResult, tagResult] = await Promise.allSettled([
    loadCategories(),
    fetchTags({ pageNum: 1, pageSize: 100 }),
  ]);
  if (tagResult.status === 'fulfilled') {
    tags.value = tagResult.value.rows ?? [];
  }
  return categoryResult.status === 'rejected' || tagResult.status === 'rejected'
    ? t('pages.document.list.lookupWarning')
    : '';
}

/** 行内次级操作收进「更多」下拉，保证操作列不被裁切 */
export function getRowActionItems(
  record: DocumentItem,
  flags: DocumentPermissionFlags,
  t: DocumentTranslator,
): NonNullable<MenuProps['items']> {
  const items: NonNullable<MenuProps['items']> = [];
  const canChangeStatus =
    record.status === 'Published'
      ? flags.canArchive && isAllowed(record, 'archive')
      : flags.canPublish && isAllowed(record, 'publish');
  if (canChangeStatus) {
    items.push({
      key: 'status',
      label:
        record.status === 'Draft'
          ? t('pages.document.list.publish')
          : record.status === 'Archived'
            ? t('pages.document.list.republish')
            : t('pages.document.list.archive'),
    });
  }
  if (flags.canShare && isAllowed(record, 'share')) {
    items.push({ key: 'share', label: t('pages.document.list.share') });
  }
  if (flags.canSetPermission && isAllowed(record, 'grant')) {
    items.push({
      key: 'permission',
      label: t('pages.document.list.permission'),
    });
  }
  if (flags.canEdit && isAllowed(record, 'edit')) {
    items.push({
      key: 'knowledge',
      label: t('pages.document.list.knowledgeImport'),
    });
  }
  if (flags.canRemove && isAllowed(record, 'delete')) {
    items.push({
      danger: true,
      key: 'remove',
      label: t('pages.common.delete'),
    });
  }
  return items;
}
