import type { LoginLog } from '@/api/monitor/logininfo/model';
import type { VxeGridInstance } from 'vxe-table';

import { computed, ref } from 'vue';

/** 合并当前页勾选与跨页 reserve 时按 infoId 去重，避免同一条记录被重复计数 */
export function dedupeLoginLogsById(rows: LoginLog[]): LoginLog[] {
  const map = new Map<string, LoginLog>();
  for (const row of rows) {
    map.set(String(row.infoId), row);
  }
  return [...map.values()];
}

/** 仅选中单条登录失败记录时允许解锁 */
export function canUnlockLoginLogs(rows: LoginLog[]): boolean {
  return rows.length === 1 && rows[0]?.status === '1';
}

/**
 * 登录日志选中态：checkedRows 为唯一真源，canUnlock 由它派生，
 * 所有勾选/查询/删除/解锁入口统一经 syncCheckedRows 或 clearSelection 刷新。
 */
export function useLoginInfoSelection(
  getTable: () => null | undefined | VxeGridInstance<LoginLog>,
) {
  const checkedRows = ref<LoginLog[]>([]);
  const canUnlock = computed(() => canUnlockLoginLogs(checkedRows.value));

  function getCheckedRows() {
    const table = getTable();
    if (!table) {
      return [];
    }
    return dedupeLoginLogsById([
      ...(table.getCheckboxRecords() as LoginLog[]),
      ...(table.getCheckboxReserveRecords() as LoginLog[]),
    ]);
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
    canUnlock,
    getCheckedRows,
    syncCheckedRows,
    clearSelection,
  };
}
