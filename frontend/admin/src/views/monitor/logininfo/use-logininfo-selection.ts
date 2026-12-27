import type { LoginLog } from '@/api/monitor/logininfo/model';
import type { VxeGridInstance } from 'vxe-table';

import { computed } from 'vue';

import {
  dedupeByRowKey,
  useTableSelection,
} from '@mud/ui/grid/use-table-selection';

/** 合并当前页勾选与跨页 reserve 时按 infoId 去重，避免同一条记录被重复计数 */
export function dedupeLoginLogsById(rows: LoginLog[]): LoginLog[] {
  return dedupeByRowKey(rows, (row) => row.infoId);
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
  const { checkedRows, getCheckedRows, syncCheckedRows, clearSelection } =
    useTableSelection<LoginLog>(getTable, (row) => row.infoId);
  const canUnlock = computed(() => canUnlockLoginLogs(checkedRows.value));

  return {
    checkedRows,
    canUnlock,
    getCheckedRows,
    syncCheckedRows,
    clearSelection,
  };
}
