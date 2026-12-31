import type { AiKnowledge } from '@/api/ai/knowledge/model';
import type { PermissionCode } from '@mud/foundation';
import type { SelectorItem, SelectorSource } from '@mud/selectors';
import type {
  SelectorColumn,
  SelectorStatusOption,
} from '@mud/ui/business/selector';

import type { TranslateFn } from '../types';

import { aiKnowledgeList } from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';

import { fetchAllRows, initialResolvePageSize } from '../fetch-all';

const KNOWLEDGE_LIST_PERMISSION: PermissionCode = 'ai:knowledge:list';

const SOURCE_ID = 'admin-knowledge';

export function knowledgeStatusOptions(t: TranslateFn): SelectorStatusOption[] {
  return [
    { label: t('pages.components.knowledgeSelect.statusEnabled'), value: '0' },
    { label: t('pages.components.knowledgeSelect.statusDisabled'), value: '1' },
  ];
}

export function knowledgeSelectorColumns(t: TranslateFn): SelectorColumn[] {
  return [
    { key: 'label', title: t('pages.components.knowledgeSelect.columnName') },
    {
      key: 'status',
      title: t('pages.components.knowledgeSelect.columnStatus'),
      width: 96,
    },
    {
      key: 'documentCount',
      title: t('pages.components.knowledgeSelect.columnDocuments'),
      width: 100,
    },
  ];
}

function toItem(row: AiKnowledge): SelectorItem {
  return {
    description: row.code,
    key: String(row.id),
    label: row.name,
    raw: row,
    status: row.status,
  };
}

/**
 * 管理端知识库数据源。
 *
 * 知识库没有分组维度，只有启停状态；绑定方（智能体版本等）通常只关心启用中的库，
 * 因此调用方可用 `defaultStatus: '0'` 预置筛选。
 */
export function createKnowledgeSelectorSource(): SelectorSource {
  const { hasAccessByCodes } = useAccess();
  return {
    available: () => hasAccessByCodes([KNOWLEDGE_LIST_PERMISSION]),
    capabilities: { group: false, resolve: true },
    id: SOURCE_ID,
    async resolve(keys) {
      if (keys.length === 0) {
        return [];
      }
      const joined = keys.join(',');
      const rows = await fetchAllRows(
        (pageNum, pageSize) =>
          aiKnowledgeList({
            ids: joined,
            pageNum,
            pageSize,
          }),
        initialResolvePageSize(keys.length),
      );
      return rows.map(toItem);
    },
    async search(query) {
      const result = await aiKnowledgeList({
        keyword: query.keyword,
        pageNum: query.pageNum,
        pageSize: query.pageSize,
        status: query.status,
      });
      return {
        rows: (result.rows ?? []).map(toItem),
        total: result.total ?? 0,
      };
    },
  };
}
