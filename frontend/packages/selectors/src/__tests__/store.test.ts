import type {
  SelectorItem,
  SelectorPage,
  SelectorQuery,
  SelectorSource,
} from '../types.js';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { clearSelectorCache } from '../cache.js';
import { createSelectorStore } from '../store.js';

interface FakeSource extends SelectorSource {
  calls: SelectorQuery[];
  resolveCalls: string[][];
}

function item(key: string, label = `label-${key}`): SelectorItem {
  return { key, label };
}

/** 可控数据源：记录查询/水合入参，便于断言批次与竞态。 */
function fakeSource(overrides: Partial<SelectorSource> = {}): FakeSource {
  const calls: SelectorQuery[] = [];
  const resolveCalls: string[][] = [];
  const source: FakeSource = {
    id: 'fake',
    calls,
    resolveCalls,
    async resolve(keys: string[]) {
      resolveCalls.push([...keys]);
      return keys.map((key) => item(key));
    },
    async search(query: SelectorQuery) {
      calls.push({ ...query });
      return { rows: [item('1')], total: 1 } satisfies SelectorPage;
    },
    ...overrides,
  };
  return source;
}

/** 可外部控制的延迟 Promise。 */
function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((res) => {
    resolve = res;
  });
  return { promise, resolve };
}

beforeEach(() => {
  clearSelectorCache();
});

afterEach(() => {
  vi.useRealTimers();
});

describe('createSelectorStore 查询', () => {
  it('丢弃过期响应：先发的请求后返回不覆盖新结果', async () => {
    const first = deferred<SelectorPage>();
    const second = deferred<SelectorPage>();
    const queue = [first, second];
    const source = fakeSource({
      async search() {
        const next = queue.shift();
        if (!next) throw new Error('缺少模拟响应');
        return next.promise;
      },
    });
    const store = createSelectorStore({ source });

    const p1 = store.search();
    const p2 = store.search();
    second.resolve({ rows: [item('B')], total: 1 });
    await p2;
    first.resolve({ rows: [item('A')], total: 1 });
    await p1;

    expect(store.rows.value.map((row) => row.key)).toEqual(['B']);
    expect(store.loading.value).toBe(false);
  });

  it('关键词防抖：连续输入只发一次请求', async () => {
    vi.useFakeTimers();
    const source = fakeSource();
    const store = createSelectorStore({ source, debounceMs: 100 });

    store.setKeyword('a');
    store.setKeyword('ab');
    store.setKeyword('abc');
    await vi.advanceTimersByTimeAsync(150);

    expect(source.calls).toHaveLength(1);
    expect(source.calls[0]?.keyword).toBe('abc');
    expect(source.calls[0]?.pageNum).toBe(1);
  });

  it('运行时 403 触发降级，之后不再请求', async () => {
    const source = fakeSource({
      async search() {
        throw Object.assign(new Error('无权访问'), { status: 403 });
      },
    });
    const store = createSelectorStore({ source });

    await store.search();
    expect(store.sourceState.value).toBe('degraded');
    expect(store.available.value).toBe(false);
    expect(store.error.value).toBe('');

    await store.search();
    expect(source.calls).toHaveLength(0);
  });

  it('网络错误只报错不降级', async () => {
    const source = fakeSource({
      async search() {
        throw new Error('网络异常');
      },
    });
    const store = createSelectorStore({ source });

    await store.search();
    expect(store.sourceState.value).toBe('ready');
    expect(store.error.value).toBe('网络异常');
  });

  it('追加模式：翻页把新一页拼到尾部，并暴露 hasMore', async () => {
    const pages: Record<number, SelectorPage> = {
      1: { rows: [item('1'), item('2')], total: 3 },
      2: { rows: [item('3')], total: 3 },
    };
    const source = fakeSource({
      async search(query) {
        return pages[query.pageNum] ?? { rows: [], total: 0 };
      },
    });
    const store = createSelectorStore({ append: true, source });

    await store.search();
    expect(store.rows.value.map((row) => row.key)).toEqual(['1', '2']);
    expect(store.hasMore.value).toBe(true);

    await store.setPage(2);
    expect(store.rows.value.map((row) => row.key)).toEqual(['1', '2', '3']);
    expect(store.hasMore.value).toBe(false);
  });

  it('非追加模式：翻页只保留当前页', async () => {
    const pages: Record<number, SelectorPage> = {
      1: { rows: [item('1'), item('2')], total: 3 },
      2: { rows: [item('3')], total: 3 },
    };
    const source = fakeSource({
      async search(query) {
        return pages[query.pageNum] ?? { rows: [], total: 0 };
      },
    });
    const store = createSelectorStore({ source });

    await store.search();
    await store.setPage(2);
    expect(store.rows.value.map((row) => row.key)).toEqual(['3']);
  });
});

describe('createSelectorStore 选择', () => {
  it('跨页保留：翻页不清空已选，已选对象仍可取到', async () => {
    const source = fakeSource({
      async search(query) {
        return {
          rows: [item(query.pageNum === 1 ? '1' : '2')],
          total: 2,
        };
      },
    });
    const store = createSelectorStore({ source });

    await store.search();
    store.toggle(item('1'));
    store.setPage(2);
    await vi.waitFor(() => expect(store.rows.value[0]?.key).toBe('2'));

    expect(store.selectedKeys.value).toEqual(['1']);
    expect(store.items.value.map((row) => row.key)).toEqual(['1']);
  });

  it('多选上限：达到上限后拒选且只提示一次', async () => {
    const onLimitReached = vi.fn();
    const store = createSelectorStore({
      maxSelect: 2,
      onLimitReached,
      source: fakeSource(),
    });

    expect(store.toggle(item('1'))).toBe(true);
    expect(store.toggle(item('2'))).toBe(true);
    expect(store.toggle(item('3'))).toBe(false);
    expect(store.toggle(item('4'))).toBe(false);
    expect(store.selectedKeys.value).toEqual(['1', '2']);
    expect(onLimitReached).toHaveBeenCalledTimes(1);

    // 取消一个后可继续选
    store.remove('1');
    expect(store.toggle(item('3'))).toBe(true);
    expect(store.selectedKeys.value).toEqual(['2', '3']);
  });

  it('单选模式第二次选中即替换', () => {
    const store = createSelectorStore({ mode: 'single', source: fakeSource() });

    store.toggle(item('1'));
    store.toggle(item('2'));

    expect(store.selectedKeys.value).toEqual(['2']);
  });

  it('setSelected 去重并保留传入顺序', () => {
    const store = createSelectorStore({ source: fakeSource() });

    store.setSelected(['2', '1', '2']);

    expect(store.selectedKeys.value).toEqual(['2', '1']);
  });

  it('setSelected 遵守多选上限截断超出的 key', () => {
    const store = createSelectorStore({ maxSelect: 2, source: fakeSource() });

    store.setSelected(['1', '2', '3']);

    expect(store.selectedKeys.value).toEqual(['1', '2']);
    expect(store.limitReached.value).toBe(true);
  });
});

describe('createSelectorStore 水合', () => {
  it('按 100 分批', async () => {
    const source = fakeSource();
    const store = createSelectorStore({ source });
    const keys = Array.from({ length: 250 }, (_, index) => String(index + 1));

    store.setSelected(keys);
    await store.resolveMissing();

    expect(source.resolveCalls.map((batch) => batch.length)).toEqual([
      100, 100, 50,
    ]);
    expect(store.items.value).toHaveLength(250);
  });

  it('同一 key 并发只发一次请求', async () => {
    const source = fakeSource();
    const first = createSelectorStore({ source });
    const second = createSelectorStore({ source });

    first.setSelected(['9']);
    second.setSelected(['9']);
    await Promise.all([first.resolveMissing(), second.resolveMissing()]);

    expect(source.resolveCalls).toEqual([['9']]);
    expect(second.items.value.map((row) => row.key)).toEqual(['9']);
  });

  it('命中会话缓存后不再请求', async () => {
    const source = fakeSource();
    const first = createSelectorStore({ source });
    first.setSelected(['7']);
    await first.resolveMissing();

    const second = createSelectorStore({ source });
    second.setSelected(['7']);
    await second.resolveMissing();

    expect(source.resolveCalls).toHaveLength(1);
    expect(second.items.value[0]?.label).toBe('label-7');
  });

  it('水合失败标记未解析但不阻断选择', async () => {
    const source = fakeSource({
      async resolve() {
        throw new Error('服务不可用');
      },
    });
    const store = createSelectorStore({ source });

    store.setSelected(['5']);
    await store.resolveMissing();

    expect(store.items.value).toHaveLength(0);
    expect(store.isUnresolved('5')).toBe(true);
    expect(store.selectedKeys.value).toEqual(['5']);
  });

  it('数据源声明不支持解析时直接标记未解析', async () => {
    const source = fakeSource({ capabilities: { resolve: false } });
    const store = createSelectorStore({ source });

    store.setSelected(['5']);
    await store.resolveMissing();

    expect(source.resolveCalls).toHaveLength(0);
    expect(store.isUnresolved('5')).toBe(true);
  });

  it('initialKeys 在配置时立即回填已选', () => {
    const store = createSelectorStore({
      initialKeys: ['2', '1'],
      source: fakeSource(),
    });

    expect(store.selectedKeys.value).toEqual(['2', '1']);
  });

  it('hydrationBatchSize 透传给分批水合', async () => {
    const source = fakeSource();
    const store = createSelectorStore({
      hydrationBatchSize: 2,
      source,
    });

    store.setSelected(['1', '2', '3', '4', '5']);
    await store.resolveMissing();

    expect(source.resolveCalls.map((batch) => batch.length)).toEqual([2, 2, 1]);
  });

  it('reset 清空未解析标记，允许重试失败的 key', async () => {
    let shouldFail = true;
    const source = fakeSource({
      async resolve(keys) {
        source.resolveCalls.push([...keys]);
        if (shouldFail) {
          throw new Error('服务不可用');
        }
        return keys.map((key) => item(key));
      },
    });
    const store = createSelectorStore({ source });

    store.setSelected(['5']);
    await store.resolveMissing();
    expect(store.isUnresolved('5')).toBe(true);

    shouldFail = false;
    store.reset();
    store.setSelected(['5']);
    await store.resolveMissing();

    expect(store.isUnresolved('5')).toBe(false);
    expect(store.items.value.map((row) => row.key)).toEqual(['5']);
  });

  it('水合并发 403 时共享请求不会吞掉另一个 store 的降级', async () => {
    let rejectResolve!: (error: unknown) => void;
    let resolveCalls = 0;
    const source = fakeSource({
      resolve() {
        resolveCalls += 1;
        return new Promise<SelectorItem[]>((_, reject) => {
          rejectResolve = reject;
        });
      },
    });
    const first = createSelectorStore({ source });
    const second = createSelectorStore({ source });
    first.setSelected(['9']);
    second.setSelected(['9']);
    const pending = Promise.all([
      first.resolveMissing(),
      second.resolveMissing(),
    ]);
    rejectResolve(Object.assign(new Error('无权访问'), { status: 403 }));
    await pending;

    expect(resolveCalls).toBe(1);
    expect(first.sourceState.value).toBe('degraded');
    expect(second.sourceState.value).toBe('degraded');
  });
});

describe('createSelectorStore 分组', () => {
  it('分组加载失败仅记录提示，不降级也不阻塞候选查询', async () => {
    const source = fakeSource({
      async groups() {
        throw new Error('分组服务不可用');
      },
    });
    const store = createSelectorStore({ source });

    await store.loadGroups();

    expect(store.groupsError.value).toBe('分组服务不可用');
    expect(store.groups.value).toBeUndefined();
    expect(store.sourceState.value).toBe('ready');
    expect(store.available.value).toBe(true);
  });

  it('分组加载 403 仍按权限不足降级', async () => {
    const source = fakeSource({
      async groups() {
        throw Object.assign(new Error('无权访问'), { status: 403 });
      },
    });
    const store = createSelectorStore({ source });

    await store.loadGroups();

    expect(store.sourceState.value).toBe('degraded');
    expect(store.groupsError.value).toBe('');
  });

  it('并发 loadGroups 只采用最后一次响应', async () => {
    const first = deferred<SelectorItem[]>();
    const second = deferred<SelectorItem[]>();
    const queue = [first, second];
    const source = fakeSource({
      groups: () => {
        const next = queue.shift();
        if (!next) {
          throw new Error('缺少模拟分组响应');
        }
        return next.promise as never;
      },
    });
    const store = createSelectorStore({ source });

    const p1 = store.loadGroups();
    const p2 = store.loadGroups();
    second.resolve([{ key: 'g2', label: '新分组' }] as never);
    await p2;
    first.resolve([{ key: 'g1', label: '旧分组' }] as never);
    await p1;

    expect(store.groups.value?.map((item) => item.key)).toEqual(['g2']);
    expect(store.groupsLoading.value).toBe(false);
  });

  it('查询降级后作废仍在途的分组请求', async () => {
    const pendingGroups = deferred<SelectorItem[]>();
    const source = fakeSource({
      async search() {
        throw Object.assign(new Error('无权访问'), { status: 403 });
      },
      groups: () => pendingGroups.promise as never,
    });
    const store = createSelectorStore({ source });

    const groupsTask = store.loadGroups();
    await store.search();
    expect(store.sourceState.value).toBe('degraded');
    expect(store.groupsLoading.value).toBe(false);

    pendingGroups.resolve([{ key: 'g1', label: '分组' }] as never);
    await groupsTask;

    expect(store.groups.value).toBeUndefined();
    expect(store.groupsLoading.value).toBe(false);
  });
});

describe('createSelectorStore 查询条件', () => {
  it('筛选与允许/排除范围都会进入查询参数', async () => {
    vi.useFakeTimers();
    const source = fakeSource();
    const store = createSelectorStore({
      allowKeys: ['1', '2'],
      debounceMs: 10,
      defaultStatus: '1',
      excludeKeys: ['2'],
      source,
    });

    await store.search();
    expect(source.calls.at(-1)).toMatchObject({
      allowKeys: ['1', '2'],
      excludeKeys: ['2'],
      status: '1',
    });
    await store.setGroup('g1');
    await store.setStatus('0');
    store.setKeyword('  tom  ');
    await vi.advanceTimersByTimeAsync(20);

    expect(source.calls.at(-1)).toMatchObject({
      allowKeys: ['1', '2'],
      excludeKeys: ['2'],
      groupId: 'g1',
      keyword: 'tom',
      pageNum: 1,
      status: '0',
    });
  });
});
