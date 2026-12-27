import type { LoginLog } from '@/api/monitor/logininfo/model';
import type { VxeGridInstance } from 'vxe-table';

import { describe, expect, it, vi } from 'vitest';

import {
  canUnlockLoginLogs,
  dedupeLoginLogsById,
  useLoginInfoSelection,
} from '../use-logininfo-selection';

function row(infoId: string, status: string): LoginLog {
  return {
    browser: 'Chrome',
    clientKey: 'mud-admin-2026',
    deviceType: 'pc',
    infoId,
    ipaddr: '127.0.0.1',
    loginLocation: '内网IP',
    loginTime: '2026-01-01T00:00:00Z',
    msg: 'log',
    os: 'Windows',
    status,
    userName: `user-${infoId}`,
  };
}

describe('登录日志选择态', () => {
  it('合并当前页与跨页记录时按 infoId 去重', () => {
    const failed = row('1', '1');
    const other = row('2', '1');

    expect(
      dedupeLoginLogsById([failed, failed, other]).map((item) => item.infoId),
    ).toEqual(['1', '2']);
  });

  it('仅单选一条失败记录可解锁', () => {
    expect(canUnlockLoginLogs([])).toBe(false);
    expect(canUnlockLoginLogs([row('1', '1')])).toBe(true);
    expect(canUnlockLoginLogs([row('1', '0')])).toBe(false);
    expect(canUnlockLoginLogs([row('1', '1'), row('2', '1')])).toBe(false);
  });

  it('同步选中时合并当前页与 reserve 并派生 canUnlock', () => {
    const current = [row('1', '1')];
    const reserve = [row('1', '1'), row('2', '0')];
    const table = {
      clearCheckboxReserve: vi.fn(),
      clearCheckboxRow: vi.fn(),
      getCheckboxRecords: () => current,
      getCheckboxReserveRecords: () => reserve,
    } as unknown as VxeGridInstance<LoginLog>;

    const selection = useLoginInfoSelection(() => table);
    selection.syncCheckedRows();
    expect(selection.checkedRows.value).toHaveLength(2);
    expect(selection.canUnlock.value).toBe(false);

    reserve.splice(1, 1);
    selection.syncCheckedRows();
    expect(selection.checkedRows.value.map((item) => item.infoId)).toEqual([
      '1',
    ]);
    expect(selection.canUnlock.value).toBe(true);
  });

  it('清理选中同时清理当前行与跨页保留并复位状态', () => {
    const table = {
      clearCheckboxReserve: vi.fn(),
      clearCheckboxRow: vi.fn(),
      getCheckboxRecords: () => [row('1', '1')],
      getCheckboxReserveRecords: () => [],
    } as unknown as VxeGridInstance<LoginLog>;
    const selection = useLoginInfoSelection(() => table);
    selection.syncCheckedRows();
    expect(selection.canUnlock.value).toBe(true);

    selection.clearSelection();

    expect(table.clearCheckboxRow).toHaveBeenCalledTimes(1);
    expect(table.clearCheckboxReserve).toHaveBeenCalledTimes(1);
    expect(selection.checkedRows.value).toEqual([]);
    expect(selection.canUnlock.value).toBe(false);
  });
});
