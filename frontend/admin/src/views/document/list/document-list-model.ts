import type {
  AllowedDocumentAction,
  DocumentItem,
  DocumentStatus,
  DocumentTag,
} from '@/api/document/model';
import type { MenuProps } from 'antdv-next';

import type { Component, Ref } from 'vue';

import { h } from 'vue';

import {
  DeleteOutlined,
  DownloadOutlined,
  EditOutlined,
  EyeOutlined,
  ImportOutlined,
  InboxOutlined,
  SafetyCertificateOutlined,
  SendOutlined,
  ShareAltOutlined,
} from '@antdv-next/icons';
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

/** 批量入口 → 行内动作：必须与后端批量命令的逐行校验动作一致（移动校验 edit、删除校验 delete）。 */
export const BATCH_ROW_ACTION = {
  download: 'download',
  move: 'edit',
  remove: 'delete',
  share: 'share',
} as const satisfies Record<string, AllowedDocumentAction>;

export type BatchActionKey = keyof typeof BATCH_ROW_ACTION;

/** 行是否至少可参与一种批量操作；用于勾选层禁用完全不可操作的行。 */
export function canBatchSelect(record: DocumentItem): boolean {
  return Object.values(BATCH_ROW_ACTION).some((action) =>
    isAllowed(record, action),
  );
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

/** 动作模型需要的权限子集（卡片组件直接透传） */
export type DocumentActionFlags = Pick<
  DocumentPermissionFlags,
  | 'canArchive'
  | 'canDownload'
  | 'canEdit'
  | 'canPreview'
  | 'canPublish'
  | 'canRemove'
  | 'canSetPermission'
  | 'canShare'
>;

export interface DocumentActionItem {
  danger?: boolean;
  icon: Component;
  key: string;
  label: string;
}

/** 表格主操作列直接展示的键，其余动作收进「更多」下拉 */
export const PRIMARY_ACTION_KEYS = ['preview', 'download', 'edit'] as const;

/** 状态切换动作的文案与图标：草稿/归档重新发布，已发布归档。 */
function statusActionMeta(
  status: DocumentStatus,
  t: DocumentTranslator,
): { icon: Component; label: string } {
  if (status === 'Draft') {
    return { icon: SendOutlined, label: t('pages.document.list.publish') };
  }
  if (status === 'Archived') {
    return { icon: SendOutlined, label: t('pages.document.list.republish') };
  }
  return { icon: InboxOutlined, label: t('pages.document.list.archive') };
}

/**
 * 行内动作单一来源：表格与卡片共用同一份“动作列表 + 权限 + 状态标签”求值，
 * 避免两套实现漂移。返回顺序即展示优先级。
 */
export function createDocumentActions(
  record: DocumentItem,
  flags: DocumentActionFlags,
  t: DocumentTranslator,
): DocumentActionItem[] {
  const items: DocumentActionItem[] = [];
  if (flags.canPreview && isAllowed(record, 'view')) {
    items.push({
      icon: EyeOutlined,
      key: 'preview',
      label: t('pages.common.preview'),
    });
  }
  if (flags.canDownload && isAllowed(record, 'download')) {
    items.push({
      icon: DownloadOutlined,
      key: 'download',
      label: t('pages.common.download'),
    });
  }
  if (flags.canEdit && isAllowed(record, 'edit')) {
    items.push({
      icon: EditOutlined,
      key: 'edit',
      label: t('pages.common.edit'),
    });
  }
  const canChangeStatus =
    record.status === 'Published'
      ? flags.canArchive && isAllowed(record, 'archive')
      : flags.canPublish && isAllowed(record, 'publish');
  if (canChangeStatus) {
    const meta = statusActionMeta(record.status, t);
    items.push({ icon: meta.icon, key: 'status', label: meta.label });
  }
  if (flags.canShare && isAllowed(record, 'share')) {
    items.push({
      icon: ShareAltOutlined,
      key: 'share',
      label: t('pages.document.list.share'),
    });
  }
  if (flags.canSetPermission && isAllowed(record, 'grant')) {
    items.push({
      icon: SafetyCertificateOutlined,
      key: 'permission',
      label: t('pages.document.list.permission'),
    });
  }
  if (flags.canEdit && isAllowed(record, 'edit')) {
    items.push({
      icon: ImportOutlined,
      key: 'knowledge',
      label: t('pages.document.list.knowledgeImport'),
    });
  }
  if (flags.canRemove && isAllowed(record, 'delete')) {
    items.push({
      danger: true,
      icon: DeleteOutlined,
      key: 'remove',
      label: t('pages.common.delete'),
    });
  }
  return items;
}

/** 行内次级操作收进「更多」下拉，保证操作列不被裁切；数据源同 createDocumentActions */
export function getRowActionItems(
  record: DocumentItem,
  flags: DocumentPermissionFlags,
  t: DocumentTranslator,
): NonNullable<MenuProps['items']> {
  return createDocumentActions(record, flags, t)
    .filter(
      (item) => !(PRIMARY_ACTION_KEYS as readonly string[]).includes(item.key),
    )
    .map((item) => ({
      danger: item.danger,
      icon: h(item.icon),
      key: item.key,
      label: item.label,
    }));
}
