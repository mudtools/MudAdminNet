import type { VxeGridInstance } from 'vxe-table';

import type { Ref } from 'vue';

import { ref } from 'vue';

/** 按行键合并去重：后出现的同键记录覆盖前者，并保持首次出现顺序 */
export function dedupeByRowKey<T>(
  rows: T[],
  getRowKey: (row: T) => number | string,
): T[] {
  const map = new Map<string, T>();
  for (const row of rows) {
    map.set(String(getRowKey(row)), row);
  }
  return [...map.values()];
}

/**
 * 通用表格选中态：checkedRows 为唯一真源，合并当前页与跨页 reserve 后按行键去重，
 * 所有勾选/查询/删除入口统一经 syncCheckedRows 或 clearSelection 刷新。
 */
export function useTableSelection<T = any>(
  getTable: () => null | undefined | VxeGridInstance<T>,
  getRowKey: (row: T) => number | string,
) {
  const checkedRows = ref([]) as Ref<T[]>;

  function getCheckedRows(): T[] {
    const table = getTable();
    if (!table) {
      return [];
    }
    return dedupeByRowKey(
      [
        ...(table.getCheckboxRecords() as T[]),
        ...(table.getCheckboxReserveRecords() as T[]),
      ],
      getRowKey,
    );
  }

  function syncCheckedRows() {
    checkedRows.value = getCheckedRows();
  }

  function clearSelection() {
    const table = getTable();
    table?.clearCheckboxRow();
    table?.clearCheckboxReserve();
    checkedRows.value = [];
  }

  return {
    checkedRows,
    getCheckedRows,
    syncCheckedRows,
    clearSelection,
  };
}
