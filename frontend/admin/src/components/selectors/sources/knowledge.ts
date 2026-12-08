import type { AiKnowledge } from '@/api/ai/knowledge/model';
import type { SelectorItem, SelectorSource } from '@mud/selectors';
import type {
  SelectorColumn,
  SelectorStatusOption,
} from '@mud/ui/business/selector';

import type { TranslateFn } from '../types';

import { aiKnowledgeList } from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';

const SOURCE_ID = 'admin-knowledge';
const RESOLVE_PAGE_SIZE = 500;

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
    available: () => hasAccessByCodes(['ai:knowledge:list']),
    capabilities: { group: false, resolve: true },
    id: SOURCE_ID,
    async resolve(keys) {
      if (keys.length === 0) {
        return [];
      }
      const result = await aiKnowledgeList({
        ids: keys.join(','),
        pageNum: 1,
        pageSize: Math.min(RESOLVE_PAGE_SIZE, Math.max(keys.length, 20)),
      });
      return (result.rows ?? []).map(toItem);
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
