import type { AiKnowledge } from '@/api/ai/knowledge/model';

import type { Ref } from 'vue';

import { aiKnowledgeList } from '@/api/ai/knowledge';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';

import { columns } from './data';

export interface LibraryGridOptionsDeps {
  /** 代理查询时把表单原始值解析为接口参数 */
  resolveValues: (formValues: unknown) => Promise<Record<string, unknown>>;
  tableLoading: Ref<boolean>;
}

/** 知识库表格配置：列、代理查询与工具栏插槽的唯一装配点 */
export function createLibraryGridOptions(deps: LibraryGridOptionsDeps) {
  return withDefaultVxeGridOptions<AiKnowledge>({
    columns,
    height: 'auto',
    keepSource: true,
    pagerConfig: { pageSize: 20 },
    proxyConfig: {
      showLoading: false,
      ajax: {
        query: async ({ page }, formValues) => {
          const values = await deps.resolveValues(formValues);
          deps.tableLoading.value = true;
          try {
            return await aiKnowledgeList({
              pageNum: page.currentPage,
              pageSize: page.pageSize,
              ...values,
            });
          } finally {
            deps.tableLoading.value = false;
          }
        },
      },
    },
    rowConfig: { keyField: 'id' },
    id: 'ai-knowledge-library-index',
    toolbarConfig: {
      slots: { buttons: 'toolbar-left' },
    },
  });
}
