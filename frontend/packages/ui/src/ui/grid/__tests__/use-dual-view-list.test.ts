import type {
  DualViewListResult,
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

/** 在真实组件上下文中执行组合式函数，保证 onMounted 与 watch 正常工作 */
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

describe('useDualViewList', () => {
  it('挂载时按默认条件加载首屏，并按总数换算出总页数', async () => {
    const fetch = vi.fn().mockResolvedValue(page([{ id: '1', name: 'A' }], 30));
    const api = setup({ fetch });
    await flushPromises();

    expect(fetch).toHaveBeenCalledTimes(1);
    expect(fetch).toHaveBeenCalledWith({ pageNum: 1, pageSize: 12 });
    expect(api.cardRows.value).toHaveLength(1);
    expect(api.cardPage.total).toBe(30);
    expect(api.totalPages.value).toBe(3);
  });

  it('buildQuery 负责把搜索值与分页拼成后端参数，并原样透传筛选结果', async () => {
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

  it('删除末页最后一条时自动回退一页，避免停在空页', async () => {
    /** 第 3 页在删除后变空，其余页仍有数据 */
    let lastPageEmpty = false;
    const fetch = vi.fn(async (query: Record<string, any>) => {
      if (query.pageNum === 3 && lastPageEmpty) {
        return page([], 25);
      }
      return page([{ id: String(query.pageNum), name: 'A' }], 25);
    });
    const api = setup({ fetch });
    await flushPromises();
    expect(api.totalPages.value).toBe(3);

    api.nextPage();
    await flushPromises();
    api.nextPage();
    await flushPromises();
    expect(fetch).toHaveBeenLastCalledWith({ pageNum: 3, pageSize: 12 });
    expect(api.cardPage.pageNum).toBe(3);

    lastPageEmpty = true;
    await api.refresh();
    // 第 3 页已无数据，回退到第 2 页重取
    expect(fetch).toHaveBeenLastCalledWith({ pageNum: 2, pageSize: 12 });
    expect(api.cardPage.pageNum).toBe(2);
  });

  it('不分页时只取一次全量，总页数恒为 1', async () => {
    const fetch = vi.fn().mockResolvedValue({
      rows: [
        { id: '1', name: 'A' },
        { id: '2', name: 'B' },
      ],
    });
    const api = setup({ fetch, paged: false });
    await flushPromises();

    expect(api.cardRows.value).toHaveLength(2);
    expect(api.cardPage.total).toBe(2);
    expect(api.totalPages.value).toBe(1);

    api.nextPage();
    await flushPromises();
    expect(fetch).toHaveBeenCalledTimes(1);
  });

  it('刷新在表格视图走表格回调，在卡片视图走分页请求', async () => {
    const fetch = vi.fn().mockResolvedValue(page([], 0));
    const tableRefresh = vi.fn();
    const api = setup({ fetch, table: { refresh: tableRefresh } });
    await flushPromises();
    expect(fetch).toHaveBeenCalledTimes(1);

    api.viewMode.value = 'table';
    await flushPromises();
    await api.refresh();
    expect(tableRefresh).toHaveBeenCalledTimes(1);
    expect(fetch).toHaveBeenCalledTimes(1);

    // 切回卡片视图会按当前条件重取一次，再刷新又多一次
    api.viewMode.value = 'card';
    await flushPromises();
    expect(fetch).toHaveBeenCalledTimes(2);
    await api.refresh();
    expect(fetch).toHaveBeenCalledTimes(3);
  });

  it('切回卡片视图会按当前筛选条件重取，并触发视图切换回调', async () => {
    const fetch = vi.fn().mockResolvedValue(page([], 0));
    const onViewChange = vi.fn();
    const api = setup({ fetch, onViewChange });
    await flushPromises();

    await api.handleSearchSubmit({ keyword: 'a' });
    const before = fetch.mock.calls.length;

    api.viewMode.value = 'table';
    await flushPromises();
    expect(onViewChange).toHaveBeenCalledWith('table');

    api.viewMode.value = 'card';
    await flushPromises();
    expect(onViewChange).toHaveBeenCalledWith('card');
    expect(fetch.mock.calls.length).toBe(before + 1);
    expect(fetch).toHaveBeenLastCalledWith({
      keyword: 'a',
      pageNum: 1,
      pageSize: 12,
    });
  });

  it('搜索提交会重置到第 1 页并回调 onSearch，取数失败只上报错误', async () => {
    const fetch = vi
      .fn()
      .mockResolvedValueOnce(page([{ id: '1', name: 'A' }], 30))
      .mockRejectedValueOnce(new Error('boom'));
    const onSearch = vi.fn();
    const onError = vi.fn();
    const api = setup({ fetch, onError, onSearch });
    await flushPromises();

    api.nextPage();
    await flushPromises();
    expect(api.cardPage.pageNum).toBe(2);

    await api.handleSearchSubmit({ keyword: 'x' });
    expect(onSearch).toHaveBeenCalledWith({ keyword: 'x' });
    expect(fetch).toHaveBeenLastCalledWith({
      keyword: 'x',
      pageNum: 1,
      pageSize: 12,
    });
    expect(onError).toHaveBeenCalledTimes(1);
  });

  it('传入 persistKey 时记住视图模式，重新进入可恢复', async () => {
    localStorage.clear();
    const api = setup({
      fetch: vi.fn().mockResolvedValue(page([], 0)),
      persistKey: 'ai-model',
    });
    await flushPromises();

    api.viewMode.value = 'table';
    await flushPromises();
    expect(localStorage.getItem('mud:view-mode:ai-model')).toBe('table');

    // 新实例（如刷新页面）应读回上次保存的模式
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
    const api = setup({ fetch: vi.fn().mockResolvedValue(page([], 0)) });
    await flushPromises();

    api.viewMode.value = 'table';
    await flushPromises();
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
    const onLoaded = vi.fn();
    const api = setup({ fetch, onLoaded });
    await flushPromises();

    // 首次请求仍挂起时再次刷新，第二次请求先返回
    await api.refresh();
    expect(api.cardRows.value).toEqual([{ id: '2', name: 'B' }]);

    // 第一次请求迟到返回，不得覆盖新结果
    resolveFirst(page([{ id: '1', name: 'A' }], 24));
    await flushPromises();
    expect(api.cardRows.value).toEqual([{ id: '2', name: 'B' }]);
    expect(api.cardPage.total).toBe(12);
    expect(onLoaded).toHaveBeenCalledTimes(1);
    expect(api.cardLoading.value).toBe(false);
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
    expect(api.cardPage.total).toBe(0);
    expect(api.totalPages.value).toBe(1);
  });
});
