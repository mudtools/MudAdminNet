import type { AiKnowledgeDocument } from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';
import type { VxeTableSearchFormInstance } from '@/components/vxe-table';
import type { VxeGridInstance, VxeGridProps } from 'vxe-table';

import type { ComponentPublicInstance, Ref } from 'vue';

import { ref } from 'vue';

import { aiKnowledgeDocuments } from '@/api/ai/knowledge';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';

import { stageParams } from '../utils/document-presenters';

const PAGE_SIZE_OPTIONS = [20, 50, 100];

/** 搜索表单实例：沿用 vxe 统一契约（同步/异步取值），不另立类型 */
export type DocumentSearchFormInstance = VxeTableSearchFormInstance;

/**
 * 列宽按「文件列吃剩余空间、其余列只占内容宽度」分配：
 * 各列宽度合计约 1070px，窄屏下浏览器不会按比例压缩所有列（旧配置合计 ~1450px，
 * 会被等比压缩到文件列只剩一百多像素、「重试」表头被右侧固定列盖住）。
 * 新增「文档编号」列后仍要守住这个预算：重试次数并入处理阶段单元格，索引时间改为两行。
 */
export const documentColumns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 40, fixed: 'left', resizable: false },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 44,
    align: 'center',
    resizable: false,
  },
  {
    title: 'pages.ai.knowledge.columnDocumentCode',
    field: 'code',
    // 文档编号 21 位定长，按等宽字体 12px 完整展示（约 151px + 单元格内边距）
    width: 176,
    align: 'left',
    slots: { default: 'code' },
  },
  {
    title: 'pages.ai.knowledge.columnFile',
    field: 'fileName',
    // 唯一弹性列：文件名是主信息，宽度不足时优先保证这里
    minWidth: 200,
    align: 'left',
    slots: { default: 'fileName' },
  },
  {
    title: 'pages.ai.knowledge.columnSource',
    field: 'sourceDocumentId',
    width: 84,
    slots: { default: 'source' },
  },
  {
    title: 'pages.ai.knowledge.columnStage',
    field: 'status',
    width: 108,
    align: 'center',
    headerAlign: 'center',
    slots: { default: 'stage' },
  },
  {
    title: 'pages.ai.knowledge.columnChunk',
    field: 'chunkCount',
    width: 64,
    align: 'right',
    headerAlign: 'center',
  },
  {
    title: 'pages.ai.knowledge.columnSize',
    field: 'fileSize',
    width: 80,
    align: 'right',
    headerAlign: 'center',
    slots: { default: 'fileSize' },
  },
  {
    title: 'pages.ai.knowledge.columnIndexedAt',
    field: 'indexedAt',
    // 日期与时间分两行，单列只需 104px（整行时间戳需要 150px 以上）
    width: 104,
    slots: { default: 'indexedAt' },
  },
  {
    title: 'pages.common.action',
    field: 'action',
    fixed: 'right',
    // 常驻只有「查看分段」+「更多」，次级操作收进下拉，避免固定列长期占据 400px 空白
    width: 120,
    resizable: false,
    slots: { default: 'action' },
  },
];

export interface DocumentQueryDeps {
  knowledgeId: Ref<ID>;
  searchFormRef: Ref<DocumentSearchFormInstance | undefined>;
  tableRef: Ref<null | VxeGridInstance<AiKnowledgeDocument>>;
}

/** 列表查询、筛选、分页与勾选：表格代理与搜索表单的唯一装配点 */
export function useDocumentQuery(deps: DocumentQueryDeps) {
  const { knowledgeId, searchFormRef, tableRef } = deps;

  /**
   * 表格实例由分区组件经函数 ref 回填：上下文对象经 reactive 包裹，
   * ref 属性读取时会解包，模板 `:ref` 直接绑定拿不到 Ref 本体，只能走回调写入。
   */
  function bindTable(instance: ComponentPublicInstance | Element | null) {
    tableRef.value =
      (instance as null | VxeGridInstance<AiKnowledgeDocument>) ?? null;
  }

  /** 当前查询是否带筛选条件（决定空态展示「无匹配」还是「未上传」） */
  const filtersActive = ref(false);
  const selectedRows = ref<AiKnowledgeDocument[]>([]);

  const gridOptions = withDefaultVxeGridOptions<AiKnowledgeDocument>({
    checkboxConfig: { highlight: true, reserve: false },
    columns: documentColumns,
    height: 'auto',
    id: `ai-knowledge-workspace-documents-${knowledgeId.value}`,
    keepSource: true,
    pagerConfig: { pageSize: 20, pageSizes: PAGE_SIZE_OPTIONS },
    proxyConfig: {
      showLoading: false,
      ajax: {
        query: async ({ page }, formValues) => {
          const values = (await resolveQueryFormValues(
            searchFormRef,
            formValues,
          )) as { keyword?: string; stage?: string };
          filtersActive.value = Boolean(
            values.keyword?.trim() || (values.stage && values.stage !== 'all'),
          );
          return await aiKnowledgeDocuments(knowledgeId.value, {
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            keyword: values.keyword?.trim() || undefined,
            ...stageParams(values.stage),
          });
        },
      },
    },
    rowConfig: { keyField: 'id' },
    toolbarConfig: { slots: { buttons: 'toolbar-left' } },
  });

  /** 查询完成后以表格勾选状态为准，避免刷新后批量按钮作用于旧行 */
  function syncSelectedRows() {
    selectedRows.value = (tableRef.value?.getCheckboxRecords() ??
      []) as AiKnowledgeDocument[];
  }

  const { query: commitQuery, reload: commitReload } = useTableQuery(
    searchFormRef,
    tableRef,
    syncSelectedRows,
  );

  /** 当前页刷新（保留页码，用于摘要变化/操作后） */
  function refresh() {
    void commitQuery();
  }

  /** 条件变化：回到第 1 页 */
  function reload() {
    selectedRows.value = [];
    void commitReload();
  }

  function handleSearchSubmit(data: Record<string, unknown>) {
    selectedRows.value = [];
    void commitReload(data);
  }

  function clearFilter() {
    searchFormRef.value?.resetFields?.();
    reload();
  }

  /** 当前筛选条件；导出与列表共用，空值不下发 */
  function currentFilters() {
    const values = (searchFormRef.value?.getValues() ?? {}) as {
      keyword?: string;
      stage?: string;
    };
    return {
      keyword: values.keyword?.trim() || undefined,
      ...stageParams(values.stage),
    };
  }

  function handleSelectionChange(payload: { records: AiKnowledgeDocument[] }) {
    selectedRows.value = payload.records;
  }

  /** 翻页时清空勾选（`reserve=false` 下表格本身也会清，这里保证批量按钮不会带出上一页的行） */
  function handlePageChange() {
    selectedRows.value = [];
  }

  return {
    bindTable,
    currentFilters,
    filtersActive,
    gridOptions,
    handlePageChange,
    handleSearchSubmit,
    handleSelectionChange,
    refresh,
    reload,
    selectedRows,
    clearFilter,
  };
}

export type DocumentQueryResult = ReturnType<typeof useDocumentQuery>;
