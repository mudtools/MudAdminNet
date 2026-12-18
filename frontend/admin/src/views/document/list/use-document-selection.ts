import type { DocumentItem, DocumentPolicy } from '@/api/document/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import type { DocumentTranslator } from './document-list-model';

import { computed, ref } from 'vue';

import { documentPolicy } from '@/api/document';
import { formatFileSize } from '@/views/document/shared';
import { message } from 'antdv-next';

export interface UseDocumentSelectionOptions {
  /** 卡片视图当前页数据，供卡片勾选反查行对象（延迟求值避免组合顺序耦合） */
  getCardRows: () => DocumentItem[];
  getTable: () => null | undefined | VxeGridInstance<DocumentItem>;
  t: DocumentTranslator;
}

/**
 * 文档选择态：表格 / 卡片共享同一份跨页选中集合，负责批量数量与下载体积校验，
 * 并持有批量策略（缺失时回退默认上限）。
 */
export function useDocumentSelection(options: UseDocumentSelectionOptions) {
  const selectedMap = ref<Map<string, DocumentItem>>(new Map());
  const policy = ref<DocumentPolicy>();

  const selectedKeys = computed(() => [...selectedMap.value.keys()]);
  const hasSelection = computed(() => selectedMap.value.size > 0);
  const batchLimit = computed(() => policy.value?.batchOperationMaxCount ?? 50);
  const batchDownloadMaxBytes = computed(
    () => Number(policy.value?.batchDownloadMaxBytes) || 0,
  );

  async function loadPolicy() {
    try {
      policy.value = await documentPolicy();
    } catch {
      // 策略获取失败不阻塞列表；批量操作回退到默认上限。
    }
  }

  function setSelected(record: DocumentItem, checked: boolean) {
    const key = String(record.id);
    const next = new Map(selectedMap.value);
    if (checked) {
      next.set(key, record);
    } else {
      next.delete(key);
    }
    selectedMap.value = next;
  }

  function clearSelection() {
    selectedMap.value = new Map();
    const table = options.getTable();
    table?.clearCheckboxRow();
    table?.clearCheckboxReserve();
  }

  function getSelectedRows() {
    return [...selectedMap.value.values()];
  }

  function syncCheckboxFromSelection() {
    const table = options.getTable();
    if (!table) {
      return;
    }
    for (const row of (table.getData() ?? []) as DocumentItem[]) {
      table.setCheckboxRow(row, selectedMap.value.has(String(row.id)));
    }
  }

  // 卡片/列表共用同一份选中态：切换视图不清空已勾选文档。
  function setCardSelected(id: string, checked: boolean) {
    if (checked) {
      const row = options
        .getCardRows()
        .find((item) => String(item.id) === String(id));
      if (row) {
        setSelected(row, true);
      }
      return;
    }
    const next = new Map(selectedMap.value);
    next.delete(String(id));
    selectedMap.value = next;
  }

  /** 批量操作上限与批量下载体积校验，沿用策略缺省值兜底 */
  function ensureBatchWithinLimit(mode: 'default' | 'download' = 'default') {
    if (selectedKeys.value.length > batchLimit.value) {
      message.warning(
        options.t('pages.document.list.batchLimitExceeded', {
          count: batchLimit.value,
        }),
      );
      return false;
    }
    if (mode === 'download' && batchDownloadMaxBytes.value > 0) {
      const totalSize = getSelectedRows().reduce(
        (sum, row) => sum + (Number(row.fileSize) || 0),
        0,
      );
      if (totalSize > batchDownloadMaxBytes.value) {
        message.warning(
          options.t('pages.document.list.batchDownloadSizeExceeded', {
            size: formatFileSize(batchDownloadMaxBytes.value),
          }),
        );
        return false;
      }
    }
    return true;
  }

  const gridEvents: VxeGridListeners = {
    checkboxAll: (params: { records?: DocumentItem[] }) => {
      const pageRows = (options.getTable()?.getData() ?? []) as DocumentItem[];
      const checked = new Set(
        (params.records ?? []).map((row) => String(row.id)),
      );
      for (const row of pageRows) {
        setSelected(row, checked.has(String(row.id)));
      }
    },
    checkboxChange: (params: { checked?: boolean; row?: DocumentItem }) => {
      if (params.row) {
        setSelected(params.row, Boolean(params.checked));
      }
    },
  };

  return {
    batchDownloadMaxBytes,
    batchLimit,
    clearSelection,
    ensureBatchWithinLimit,
    getSelectedRows,
    gridEvents,
    hasSelection,
    loadPolicy,
    selectedKeys,
    selectedMap,
    setCardSelected,
    setSelected,
    syncCheckboxFromSelection,
  };
}
