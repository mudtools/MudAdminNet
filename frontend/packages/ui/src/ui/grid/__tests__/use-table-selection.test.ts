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

function createGrid(
  initialPage: number,
  options: {
    pageSize?: number;
    rowsOf: (page: number) => Row[];
    /** 服务端总记录数，用于模拟代理响应把越界页纠正为最后一页 */
    total?: () => number;
  },
) {
  const pageSize = options.pageSize ?? 10;
  let page = initialPage;
  let rows = options.rowsOf(page);
  const setCurrentPage = vi.fn(async (next: number) => {
    // vxe 的 setCurrentPage 只设置页码，不触发查询
    page = next;
  });
  const commitProxy = vi.fn(async (code: string) => {
    rows = options.rowsOf(page);
    if (options.total && code === 'query') {
      const pageCount = Math.max(Math.ceil(options.total() / pageSize), 1);
      if (page > pageCount) {
        page = pageCount;
      }
    }
  });
  const grid = {
    commitProxy,
    getCurrentPage: () => page,
    getTableData: () => ({ fullData: rows }),
    setCurrentPage,
  };
  return { grid, commitProxy, setCurrentPage };
}

describe('useTableQuery.refreshAfterRemove', () => {
  const searchFormRef = ref<any>({
    getValues: () => ({ keyword: 'ab' }),
    resetFields: vi.fn(),
  });

  it('代理响应把越界页纠正为最后一页后重新拉取该页数据', async () => {
    // 删除前在第 3 页，删除后服务端仅剩两页：代理把页码纠正为 2，
    // 但表格仍是上一次的空数据，必须按纠正后的页码再查询一次。
    const { grid, commitProxy, setCurrentPage } = createGrid(3, {
      pageSize: 10,
      total: () => 15,
      rowsOf: (page) => (page === 2 ? [row('2')] : []),
    });
    const { refreshAfterRemove } = useTableQuery(
      searchFormRef,
      ref(grid) as any,
    );

    await refreshAfterRemove();

    expect(commitProxy).toHaveBeenCalledWith('query', { keyword: 'ab' });
    expect(commitProxy).toHaveBeenCalledTimes(2);
    expect(setCurrentPage).not.toHaveBeenCalled();
    expect(grid.getCurrentPage()).toBe(2);
    expect(grid.getTableData().fullData).toHaveLength(1);
  });

  it('代理未纠正且目标页仍为空时显式回退上一页并重新查询', async () => {
    const { grid, commitProxy, setCurrentPage } = createGrid(2, {
      pageSize: 10,
      total: () => 1000,
      rowsOf: () => [],
    });
    const { refreshAfterRemove } = useTableQuery(
      searchFormRef,
      ref(grid) as any,
    );

    await refreshAfterRemove();

    expect(commitProxy).toHaveBeenCalledTimes(3);
    expect(setCurrentPage).toHaveBeenCalledWith(1);
    expect(grid.getCurrentPage()).toBe(1);
  });

  it('第一页为空时不回退', async () => {
    const { grid, commitProxy, setCurrentPage } = createGrid(1, {
      total: () => 0,
      rowsOf: () => [],
    });
    const { refreshAfterRemove } = useTableQuery(
      searchFormRef,
      ref(grid) as any,
    );

    await refreshAfterRemove();

    expect(commitProxy).toHaveBeenCalledTimes(1);
    expect(setCurrentPage).not.toHaveBeenCalled();
  });

  it('当前页仍有数据时不回退', async () => {
    const { grid, commitProxy, setCurrentPage } = createGrid(2, {
      rowsOf: () => [row('2')],
    });
    const { refreshAfterRemove } = useTableQuery(
      searchFormRef,
      ref(grid) as any,
    );

    await refreshAfterRemove();

    expect(commitProxy).toHaveBeenCalledTimes(1);
    expect(setCurrentPage).not.toHaveBeenCalled();
  });
});
