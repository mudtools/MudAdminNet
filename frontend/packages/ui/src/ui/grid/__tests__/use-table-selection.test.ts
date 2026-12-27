import type { VxeGridInstance } from 'vxe-table';

import { ref } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import { useTableQuery } from '../use-table-query';
import { dedupeByRowKey, useTableSelection } from '../use-table-selection';

interface Row {
  id: string;
  name: string;
}

function row(id: string): Row {
  return { id, name: `row-${id}` };
}

function createTable(
  current: Row[] = [],
  reserve: Row[] = [],
  overrides: Record<string, any> = {},
) {
  const table = {
    clearCheckboxReserve: vi.fn(),
    clearCheckboxRow: vi.fn(),
    getCheckboxRecords: () => current,
    getCheckboxReserveRecords: () => reserve,
    ...overrides,
  };
  return table as unknown as VxeGridInstance<Row> & {
    clearCheckboxReserve: ReturnType<typeof vi.fn>;
    clearCheckboxRow: ReturnType<typeof vi.fn>;
  };
}

describe('dedupeByRowKey', () => {
  it('按行键去重并保持首次出现顺序，数字与字符串键等价', () => {
    const rows = [
      { id: '1' as number | string },
      { id: 1 as number | string },
      { id: '2' as number | string },
    ];
    expect(dedupeByRowKey(rows, (item) => item.id)).toEqual([
      { id: 1 },
      { id: '2' },
    ]);
  });
});

describe('useTableSelection', () => {
  it('合并当前页与跨页 record 并按行键去重', () => {
    const current = [row('1'), row('2')];
    const reserve = [row('1'), row('3')];
    const table = createTable(current, reserve);
    const selection = useTableSelection<Row>(
      () => table,
      (item) => item.id,
    );

    selection.syncCheckedRows();

    expect(selection.checkedRows.value.map((item) => item.id)).toEqual([
      '1',
      '2',
      '3',
    ]);
  });

  it('表格未挂载时返回空选中且清理不抛错', () => {
    const selection = useTableSelection<Row>(
      () => null,
      (item) => item.id,
    );

    expect(selection.getCheckedRows()).toEqual([]);
    selection.syncCheckedRows();
    expect(selection.checkedRows.value).toEqual([]);
    expect(() => selection.clearSelection()).not.toThrow();
  });

  it('清理选中同时清理当前行与跨页保留并复位状态', () => {
    const table = createTable([row('1')], [row('2')]);
    const selection = useTableSelection<Row>(
      () => table,
      (item) => item.id,
    );
    selection.syncCheckedRows();
    expect(selection.checkedRows.value).toHaveLength(2);

    selection.clearSelection();

    expect(table.clearCheckboxRow).toHaveBeenCalledTimes(1);
    expect(table.clearCheckboxReserve).toHaveBeenCalledTimes(1);
    expect(selection.checkedRows.value).toEqual([]);
  });
});

function createGrid(initialPage: number, rowsOf: (page: number) => Row[]) {
  let page = initialPage;
  let rows = rowsOf(page);
  const setCurrentPage = vi.fn(async (next: number) => {
    page = next;
    rows = rowsOf(page);
  });
  const grid = {
    commitProxy: vi.fn(async () => {
      rows = rowsOf(page);
    }),
    getCurrentPage: () => page,
    getTableData: () => ({ fullData: rows }),
    setCurrentPage,
  };
  return { grid, setCurrentPage };
}

describe('useTableQuery.refreshAfterRemove', () => {
  const searchFormRef = ref<any>({
    getValues: () => ({ keyword: 'ab' }),
    resetFields: vi.fn(),
  });

  it('当前页非第一页且查询结果为空时回退上一页', async () => {
    const { grid, setCurrentPage } = createGrid(3, (page) =>
      page === 3 ? [] : [row(String(page))],
    );
    const { refreshAfterRemove } = useTableQuery(
      searchFormRef,
      ref(grid) as any,
    );

    await refreshAfterRemove();

    expect(grid.commitProxy).toHaveBeenCalledWith('query', { keyword: 'ab' });
    expect(setCurrentPage).toHaveBeenCalledWith(2);
    expect(grid.getCurrentPage()).toBe(2);
  });

  it('第一页为空时不回退', async () => {
    const { grid, setCurrentPage } = createGrid(1, () => []);
    const { refreshAfterRemove } = useTableQuery(
      searchFormRef,
      ref(grid) as any,
    );

    await refreshAfterRemove();

    expect(setCurrentPage).not.toHaveBeenCalled();
  });

  it('当前页仍有数据时不回退', async () => {
    const { grid, setCurrentPage } = createGrid(2, () => [row('2')]);
    const { refreshAfterRemove } = useTableQuery(
      searchFormRef,
      ref(grid) as any,
    );

    await refreshAfterRemove();

    expect(setCurrentPage).not.toHaveBeenCalled();
  });
});
