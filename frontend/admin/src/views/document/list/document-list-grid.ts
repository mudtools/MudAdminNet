import type { DocumentItem } from '@/api/document/model';
import type { VxeTableSearchFormInstance } from '@/components/vxe-table';

import type { Ref } from 'vue';

import { documentList } from '@/api/document';
import {
  resolveQueryFormValues,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { tablePagerDefaults } from '@mud/ui/grid/use-dual-view-list';

import { columns } from './data';
import { buildDocumentQuery, canBatchSelect } from './document-list-model';

export interface DocumentListGridSource {
  searchFormRef: Ref<undefined | VxeTableSearchFormInstance>;
  /** 查询完成后回填跨页勾选（已包 nextTick） */
  syncChecked: () => void;
  tableLoading: Ref<boolean>;
}

/**
 * vxe 表格配置：代理查询走与卡片同一套筛选映射，空值不下发，
 * 查询成功后按共享选中态回填勾选行。
 */
export function createDocumentListGridOptions(source: DocumentListGridSource) {
  const { searchFormRef, syncChecked, tableLoading } = source;
  return withDefaultVxeGridOptions<DocumentItem>({
    checkboxConfig: {
      // 完全不可参与批量操作的行禁止勾选，避免选中后整批失败
      checkMethod: ({ row }) => canBatchSelect(row),
      highlight: true,
      reserve: true,
    },
    columns,
    height: 'auto',
    keepSource: true,
    pagerConfig: { ...tablePagerDefaults },
    proxyConfig: {
      showLoading: false,
      ajax: {
        query: async ({ page }, formValues) => {
          const values = await resolveQueryFormValues(
            searchFormRef,
            formValues,
          );
          tableLoading.value = true;
          try {
            return await documentList(
              buildDocumentQuery(values, {
                pageNum: page.currentPage,
                pageSize: page.pageSize,
              }),
            );
          } catch {
            // 失败提示由请求层统一给出；返回空结果避免未处理拒绝与表格残留旧数据
            return { rows: [], total: 0 };
          } finally {
            tableLoading.value = false;
          }
        },
        querySuccess: syncChecked,
      },
    },
    rowConfig: {
      keyField: 'id',
    },
    toolbarConfig: {
      slots: {
        buttons: 'toolbar-left',
      },
    },
    id: 'document-list-index',
  });
}
