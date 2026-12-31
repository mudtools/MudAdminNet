import type {
  AllowedDocumentAction,
  DocumentCategory,
  DocumentItem,
} from '@mud/contracts/document';
import type { PermissionCode } from '@mud/foundation';
import type {
  SelectorGroup,
  SelectorItem,
  SelectorSource,
} from '@mud/selectors';
import type {
  SelectorColumn,
  SelectorStatusOption,
} from '@mud/ui/business/selector';

import type { TranslateFn } from '../types';

import { documentCategoryTree, documentList } from '@/api/document';
import { useAccess } from '@/components/access';
import { getDictOptions } from '@/utils/dict';
import { DictEnum } from '@mud/foundation';

import { documentImportState } from '../document-import-state';
import { fetchAllRows, initialResolvePageSize } from '../fetch-all';

const DOCUMENT_LIST_PERMISSION: PermissionCode = 'document:list';

const SOURCE_ID = 'admin-document';
/** 分类未配置图标时统一用文件夹兜底，保证树节点左侧对齐 */
const FALLBACK_CATEGORY_ICON = 'lucide:folder-open';

/**
 * 文档状态筛选选项：展示文案与颜色以字典为准，避免选择器再维护一套状态文案。
 * 模板渲染期调用，字典到达后自动更新。
 */
export function documentStatusOptions(): SelectorStatusOption[] {
  return getDictOptions(DictEnum.DOCUMENT_STATUS).map((item) => ({
    label: item.label,
    value: String(item.value),
  }));
}

/**
 * 前端合成的行状态文案。
 *
 * 这些状态由「目标知识库」或「当前场景所需动作」按行计算，不是服务端可筛选条件，
 * 因此只提供 `statusLabels` 而**不**提供 `statusOptions`。
 */
export function documentStateLabels(t: TranslateFn): Record<string, string> {
  return {
    imported: t('pages.components.documentSelect.stateImported'),
    noEdit: t('pages.components.documentSelect.stateNoEdit'),
    noPermission: t('pages.components.documentSelect.stateNoPermission'),
  };
}

export function documentSelectorColumns(
  t: TranslateFn,
  options: { withImportState?: boolean } = {},
): SelectorColumn[] {
  const columns: SelectorColumn[] = [
    { key: 'label', title: t('pages.components.documentSelect.columnName') },
    {
      key: 'categoryName',
      title: t('pages.components.documentSelect.category'),
      width: 130,
    },
  ];
  if (options.withImportState) {
    columns.push({
      key: 'status',
      title: t('pages.components.documentSelect.columnImportState'),
      width: 120,
    });
  } else {
    columns.push({
      key: 'status',
      title: t('pages.components.documentSelect.columnStatus'),
      width: 80,
    });
  }
  columns.push(
    {
      key: 'fileSize',
      title: t('pages.components.documentSelect.columnSize'),
      width: 80,
    },
    {
      key: 'ownerName',
      title: t('pages.components.documentSelect.columnOwner'),
      width: 100,
    },
  );
  return columns;
}

function toGroups(nodes: DocumentCategory[]): SelectorGroup[] {
  return nodes.map((node) => ({
    children: node.children?.length ? toGroups(node.children) : undefined,
    icon: node.icon || FALLBACK_CATEGORY_ICON,
    key: String(node.id),
    label: node.name,
  }));
}

export interface DocumentSelectorOptions {
  /** 目标知识库：设置后按“已在库/无编辑权限”标记不可选行 */
  knowledgeId?: string;
  /**
   * 场景所需的行内动作：缺少该动作的文档标记为不可选。
   *
   * 权限由后端逐行下发，前端不重复推断，只做展示与置灰。
   */
  requiresAction?: AllowedDocumentAction;
}

/**
 * 把文档行映射成选择器条目。
 *
 * 数据源与调用方（如分享弹窗预置已选、写入会话缓存）共用这一份口径，
 * 避免“列表里的置灰文案”与“调用方自己拼的条目”不一致。
 */
export function toDocumentSelectorItem(
  row: DocumentItem,
  options: DocumentSelectorOptions = {},
): SelectorItem {
  const { knowledgeId, requiresAction } = options;
  // 无上下文的纯文档选择器不带合成状态，`status` 直接用后端返回的文档状态
  const state = knowledgeId
    ? documentImportState(row, knowledgeId)
    : requiresAction && !row.allowedActions?.includes(requiresAction)
      ? 'noPermission'
      : undefined;
  return {
    description: [row.code, row.categoryName, row.ownerName]
      .filter(Boolean)
      .join(' · '),
    disabled: state !== undefined && state !== 'selectable',
    key: String(row.id),
    label: row.name,
    raw: row,
    status: state === 'selectable' ? undefined : (state ?? row.status),
  };
}

/**
 * 管理端文档数据源。
 *
 * - 分组为文档分类树，走 `categoryId` 过滤；
 * - `resolve` 走 `/document/list` 的 `ids` 过滤（同一接口，不新增回显端点）；
 * - 传入 `knowledgeId` / `requiresAction` 时把「已在库 / 无编辑权限 / 无操作权限」
 *   合成到 `status`，交由调用方提供文案。
 */
export function createDocumentSelectorSource(
  options: DocumentSelectorOptions = {},
): SelectorSource {
  const { knowledgeId } = options;
  const { hasAccessByCodes } = useAccess();

  function toItem(row: DocumentItem): SelectorItem {
    return toDocumentSelectorItem(row, options);
  }

  return {
    available: () => hasAccessByCodes([DOCUMENT_LIST_PERMISSION]),
    capabilities: { group: true, resolve: true },
    async groups() {
      return toGroups((await documentCategoryTree()) ?? []);
    },
    id: sourceId(options),
    async resolve(keys) {
      if (keys.length === 0) {
        return [];
      }
      const joined = keys.join(',');
      const rows = await fetchAllRows(
        (pageNum, pageSize) =>
          documentList({
            ids: joined,
            pageNum,
            pageSize,
          }),
        initialResolvePageSize(keys.length),
      );
      return rows.map(toItem);
    },
    async search(query) {
      const result = await documentList({
        categoryId: query.groupId,
        keyword: query.keyword,
        pageNum: query.pageNum,
        pageSize: query.pageSize,
        // 知识库导入场景的「已在库/无编辑」是前端合成的，不能下发成服务端筛选条件；
        // 动作要求（requiresAction）只影响行置灰，文档状态照常可筛
        status:
          knowledgeId || !query.status
            ? undefined
            : (query.status as DocumentItem['status']),
      });
      return {
        rows: (result.rows ?? []).map(toItem),
        total: result.total ?? 0,
      };
    },
  };
}

/** 同一目标库/同一动作要求的缓存互相复用，跨上下文不复用，避免「已在库/无权限」标记串味 */
function sourceId(options: DocumentSelectorOptions): string {
  const suffix = [options.knowledgeId, options.requiresAction]
    .filter(Boolean)
    .join(':');
  return suffix ? `${SOURCE_ID}:${suffix}` : SOURCE_ID;
}
