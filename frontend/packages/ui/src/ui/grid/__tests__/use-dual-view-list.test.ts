import type {
  DualViewListResult,
  DualViewTableBridge,
  UseDualViewListOptions,
} from '../use-dual-view-list';

import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import { useDualViewList } from '../use-dual-view-list';

interface Row {
  id: string;
  name: string;
}

/** 在真实组件上下文中执行组合式函数，保证 onMounted 与 nextTick 正常工作 */
function setup(options: UseDualViewListOptions<Row>) {
  let api!: DualViewListResult<Row>;
  mount(
    defineComponent({
      setup() {
        api = useDualViewList<Row>(options);
        return () => h('div');
      },
    }),
  );
  return api;
}

function page(rows: Row[], total: number) {
  return { rows, total };
}

function rowsOf(count: number): Row[] {
  return Array.from({ length: count }, (_, index) => ({
    id: String(index + 1),
    name: `R${index + 1}`,
  }));
}

function stubTable(
  extra: Partial<DualViewTableBridge> = {},
): DualViewTableBridge {
  return {
    refresh: vi.fn(),
    search: vi.fn(),
    ...extra,
  };
}

describe('useDualViewList', () => {
  it('挂载时按默认条件加载首屏并记录总数', async () => {
    const fetch = vi.fn().mockResolvedValue(page([{ id: '1', name: 'A' }], 30));
    const api = setup({ fetch });
    await flushPromises();

    expect(fetch).toHaveBeenCalledTimes(1);
    expect(fetch).toHaveBeenCalledWith({ pageNum: 1, pageSize: 12 });
    expect(api.cardRows.value).toHaveLength(1);
    expect(api.cardTotal.value).toBe(30);
    expect(api.status.value).toBe('success');
  });

  it('buildQuery 把搜索值与分页拼成后端参数', async () => {
    const fetch = vi.fn().mockResolvedValue(page([], 0));
    const api = setup({
      buildQuery: (values, p) => ({
        keyword: values.keyword,
        pageNum: p.pageNum,
        pageSize: p.pageSize,
      }),
      fetch,
    });
    await flushPromises();

    await api.handleSearchSubmit({ keyword: ' 报表 ' });
    expect(fetch).toHaveBeenLastCalledWith({
      keyword: ' 报表 ',
      pageNum: 1,
      pageSize: 12,
    });
    expect(api.currentValues.value).toEqual({ keyword: ' 报表 ' });
  });

  it('本地全量模式：翻页、改页大小、筛选与多次切视图只调用一次 listAll', async () => {
    const listAll = vi.fn().mockResolvedValue(rowsOf(30));
    const api = setup({
      listAll,
      localFilter: (rows, values) =>
        values.keyword
          ? rows.filter((row) => row.name.includes(String(values.keyword)))
          : rows,
      pageSize: 2,
      table: stubTable({ queryAtPage: vi.fn() }),
    });
    await flushPromises();

    expect(listAll).toHaveBeenCalledTimes(1);
    expect(api.cardRows.value.map((row) => row.id)).toEqual(['1', '2']);
    expect(api.cardTotal.value).toBe(30);

    await api.setPage(2);
    expect(api.cardRows.value.map((row) => row.id)).toEqual(['3', '4']);

    await api.handleCardPageChange(1, 4);
    expect(api.page.pageSize).toBe(4);
    expect(api.cardRows.value).toHaveLength(4);

    await api.handleSearchSubmit({ keyword: 'R1' });
    expect(api.page.pageNum).toBe(1);
    expect(api.cardRows.value.map((row) => row.id)).toEqual([
      '1',
      '10',
      '11',
      '12',
    ]);

    for (let index = 0; index < 5; index += 1) {
      await api.setViewMode('table');
      await api.setViewMode('card');
    }
    expect(api.viewMode.value).toBe('card');
    expect(listAll).toHaveBeenCalledTimes(1);
  });

  it('本地全量模式：表格切片复用缓存，末页越界时自动收敛页码', async () => {
    const listAll = vi.fn().mockResolvedValue(rowsOf(5));
    const api = setup({
      listAll,
      pageSize: 2,
      table: stubTable(),
    });
    await flushPromises();

    const slice = await api.getLocalPage({ pageNum: 2, pageSize: 2 });
    expect(slice.rows.map((row) => row.id)).toEqual(['3', '4']);
    expect(slice.total).toBe(5);

    await api.setPage(99);
    expect(api.page.pageNum).toBe(3);
    expect(api.cardRows.value.map((row) => row.id)).toEqual(['5']);
    expect(listAll).toHaveBeenCalledTimes(1);
  });

  it('先快照后切换：getPage 在表格卸载回调前读取并保留页码', async () => {
    let tableAlive = true;
    const getPage = vi.fn(() => {
      if (!tableAlive) {
        throw new Error('表格已卸载');
      }
      return { pageNum: 3, pageSize: 12 };
    });
    const onViewChange = vi.fn((mode: string) => {
      if (mode === 'card') {
        tableAlive = false;
      }
    });
    const listAll = vi.fn().mockResolvedValue(rowsOf(48));
    const api = setup({
      defaultView: 'table',
      listAll,
      onViewChange,
      table: stubTable({ getPage }),
    });
    await flushPromises();

    await api.setViewMode('card');
    expect(getPage).toHaveBeenCalledTimes(1);
    expect(onViewChange).toHaveBeenCalledWith('card');
    expect(api.page.pageNum).toBe(3);
    expect(api.cardRows.value.map((row) => row.id)).toEqual(
      rowsOf(48)
        .slice(24, 36)
        .map((row) => row.id),
    );
  });

  it('远端模式切到表格时按共享分页驱动 queryAtPage，并保持选中集合', async () => {
    const queryAtPage = vi.fn();
    const api = setup({
      fetch: vi.fn().mockResolvedValue(page([{ id: '1', name: 'A' }], 30)),
      table: stubTable({ queryAtPage }),
    });
    await flushPromises();

    api.toggleSelection('1', true);
    await api.handleCardPageChange(2);
    await api.setViewMode('table');
    expect(queryAtPage).toHaveBeenLastCalledWith(
      {},
      { pageNum: 2, pageSize: 12 },
    );
    await api.setViewMode('card');
    expect(api.isSelected('1')).toBe(true);
  });

  it('搜索提交会重置到第 1 页，并在失败时上报错误、保留快照', async () => {
    const fetch = vi
      .fn()
      .mockResolvedValueOnce(page([{ id: '1', name: 'A' }], 30))
      .mockResolvedValueOnce(page([{ id: '1', name: 'A' }], 30))
      .mockRejectedValueOnce(new Error('boom'))
      .mockResolvedValueOnce(page([{ id: '2', name: 'B' }], 1));
    const onError = vi.fn();
    const api = setup({ fetch, onError });
    await flushPromises();

    await api.setPage(2);
    expect(api.page.pageNum).toBe(2);

    await api.handleSearchSubmit({ keyword: 'x' });
    expect(api.page.pageNum).toBe(1);
    expect(api.status.value).toBe('error');
    expect(api.cardRows.value).toEqual([{ id: '1', name: 'A' }]);
    expect(onError).toHaveBeenCalledTimes(1);

    await api.refresh();
    expect(api.status.value).toBe('success');
    expect(api.cardRows.value).toEqual([{ id: '2', name: 'B' }]);
  });

  it('刷新在表格视图走表格回调，在卡片视图走分页请求', async () => {
    const fetch = vi.fn().mockResolvedValue(page([], 0));
    const tableRefresh = vi.fn();
    const api = setup({
      fetch,
      table: stubTable({ queryAtPage: vi.fn(), refresh: tableRefresh }),
    });
    await flushPromises();
    expect(fetch).toHaveBeenCalledTimes(1);

    await api.setViewMode('table');
    await api.refresh();
    expect(tableRefresh).toHaveBeenCalledTimes(1);
    expect(fetch).toHaveBeenCalledTimes(1);

    await api.setViewMode('card');
    expect(fetch).toHaveBeenCalledTimes(2);
    await api.refresh();
    expect(fetch).toHaveBeenCalledTimes(3);
  });

  it('远端表格视图切回卡片时按当前条件重取', async () => {
    const fetch = vi.fn().mockResolvedValue(page([], 0));
    const api = setup({ fetch, table: stubTable() });
    await flushPromises();

    await api.handleSearchSubmit({ keyword: 'a' });
    const before = fetch.mock.calls.length;

    await api.setViewMode('table');
    await api.setViewMode('card');
    expect(fetch).toHaveBeenLastCalledWith({
      keyword: 'a',
      pageNum: 1,
      pageSize: 12,
    });
    expect(fetch.mock.calls.length).toBe(before + 1);
  });

  it('传入 persistKey 时通过 setViewMode 记住视图模式并持久化', async () => {
    localStorage.clear();
    const api = setup({
      fetch: vi.fn().mockResolvedValue(page([], 0)),
      persistKey: 'ai-model',
      table: stubTable(),
    });
    await flushPromises();

    await api.setViewMode('table');
    expect(localStorage.getItem('mud:view-mode:ai-model')).toBe('table');

    const restored = setup({
      fetch: vi.fn().mockResolvedValue(page([], 0)),
      persistKey: 'ai-model',
    });
    expect(restored.viewMode.value).toBe('table');
    localStorage.clear();
  });

  it('未提供 persistKey 时不读写本地存储', async () => {
    localStorage.clear();
    const setItem = vi.spyOn(Storage.prototype, 'setItem');
    const api = setup({
      fetch: vi.fn().mockResolvedValue(page([], 0)),
      table: stubTable(),
    });
    await flushPromises();

    await api.setViewMode('table');
    const viewModeKeys = Array.from({ length: localStorage.length }, (_, i) =>
      localStorage.key(i),
    ).filter((key) => key?.startsWith('mud:view-mode:'));
    expect(viewModeKeys).toEqual([]);
    expect(setItem).not.toHaveBeenCalled();
    setItem.mockRestore();
  });

  it('并发取数乱序返回时只采纳最后一次请求', async () => {
    let resolveFirst!: (value: { rows: Row[]; total: number }) => void;
    const fetch = vi
      .fn()
      .mockImplementationOnce(
        () =>
          new Promise<{ rows: Row[]; total: number }>((resolve) => {
            resolveFirst = resolve;
          }),
      )
      .mockResolvedValueOnce(page([{ id: '2', name: 'B' }], 12));
    const api = setup({ fetch });
    await flushPromises();

    await api.refresh();
    expect(api.cardRows.value).toEqual([{ id: '2', name: 'B' }]);

    resolveFirst(page([{ id: '1', name: 'A' }], 24));
    await flushPromises();
    expect(api.cardRows.value).toEqual([{ id: '2', name: 'B' }]);
    expect(api.cardTotal.value).toBe(12);
    expect(api.loading.value).toBe(false);
  });

  it('删除末页最后一条时自动回退一页，避免停在空页', async () => {
    let lastPageEmpty = false;
    const fetch = vi.fn(async (query: Record<string, any>) => {
      if (query.pageNum === 3 && lastPageEmpty) {
        return page([], 25);
      }
      return page([{ id: String(query.pageNum), name: 'A' }], 25);
    });
    const api = setup({ fetch });
    await flushPromises();

    await api.setPage(3);
    expect(fetch).toHaveBeenLastCalledWith({ pageNum: 3, pageSize: 12 });
    expect(api.page.pageNum).toBe(3);

    lastPageEmpty = true;
    await api.refresh();
    expect(fetch).toHaveBeenLastCalledWith({ pageNum: 2, pageSize: 12 });
    expect(api.page.pageNum).toBe(2);
  });

  it('记住表格视图时首屏不预取卡片数据', async () => {
    localStorage.setItem('mud:view-mode:table-first', 'table');
    const fetch = vi.fn().mockResolvedValue(page([], 0));
    const api = setup({ fetch, persistKey: 'table-first' });
    await flushPromises();

    expect(api.viewMode.value).toBe('table');
    expect(fetch).not.toHaveBeenCalled();
    localStorage.clear();
  });

  it('本地存储值非法时回落到卡片视图', () => {
    localStorage.setItem('mud:view-mode:bad', 'grid');
    const api = setup({
      fetch: vi.fn().mockResolvedValue(page([], 0)),
      persistKey: 'bad',
    });

    expect(api.viewMode.value).toBe('card');
    localStorage.clear();
  });

  it('权限不足等场景下 fetch 返回 undefined 视为空页', async () => {
    const api = setup({ fetch: () => undefined });
    await flushPromises();

    expect(api.cardRows.value).toEqual([]);
    expect(api.cardTotal.value).toBe(0);
    expect(api.status.value).toBe('success');
  });
});
