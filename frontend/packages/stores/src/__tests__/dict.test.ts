import type { DictData } from '@mud/contracts';

import { UnauthorizedException } from '@mud/contracts/http';
import { createPinia, setActivePinia } from 'pinia';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useDictStore } from '../dict.js';

const RETRY_COOLDOWN_MS = 30_000;

function rows(...values: string[]): DictData[] {
  return values.map((value, index) => ({
    createBy: '',
    createTime: '',
    cssClass: '',
    default: false,
    dictCode: index + 1,
    dictLabel: `标签${value}`,
    dictSort: index + 1,
    dictType: 'status',
    dictValue: value,
    isDefault: '0',
    listClass: '',
    remark: '',
    status: '0',
  }));
}

async function flush() {
  await new Promise((resolve) => setTimeout(resolve, 0));
}

describe('dict store 取数状态机', () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.restoreAllMocks();
  });

  it('并发调用只请求一次并回填缓存', async () => {
    const store = useDictStore();
    let resolve!: (value: DictData[]) => void;
    const fetcher = vi.fn(
      () =>
        new Promise<DictData[]>((innerResolve) => {
          resolve = innerResolve;
        }),
    );

    store.fetchDictOptions('status', fetcher);
    expect(store.isDictLoading('status')).toBe(true);
    await flush();
    expect(fetcher).toHaveBeenCalledTimes(1);

    store.fetchDictOptions('status', fetcher);
    expect(fetcher).toHaveBeenCalledTimes(1);

    resolve(rows('0', '1'));
    await flush();

    expect(store.isDictLoading('status')).toBe(false);
    expect(store.getDictOptions('status').map((item) => item.value)).toEqual([
      '0',
      '1',
    ]);

    // 已就绪：再次读取走缓存，不再请求
    store.fetchDictOptions('status', fetcher);
    expect(fetcher).toHaveBeenCalledTimes(1);
  });

  it('空列表收敛为 ready，不会每帧重复请求', async () => {
    const store = useDictStore();
    const fetcher = vi.fn().mockResolvedValue([]);

    store.fetchDictOptions('empty', fetcher);
    await flush();
    expect(store.getDictOptions('empty')).toEqual([]);

    store.fetchDictOptions('empty', fetcher);
    store.fetchDictOptions('empty', fetcher);
    await flush();
    expect(fetcher).toHaveBeenCalledTimes(1);
  });

  it('失败进入 error 冷却期，冷却结束后才重试', async () => {
    const store = useDictStore();
    const nowSpy = vi.spyOn(Date, 'now');
    nowSpy.mockReturnValue(1_000);
    const fetcher = vi.fn().mockRejectedValue(new Error('network'));

    store.fetchDictOptions('boom', fetcher);
    await flush();
    expect(fetcher).toHaveBeenCalledTimes(1);

    store.fetchDictOptions('boom', fetcher);
    await flush();
    expect(fetcher).toHaveBeenCalledTimes(1);

    nowSpy.mockReturnValue(1_000 + RETRY_COOLDOWN_MS + 1);
    store.fetchDictOptions('boom', fetcher);
    await flush();
    expect(fetcher).toHaveBeenCalledTimes(2);
  });

  it('401 会话失效清掉状态，允许下次登录后重新拉取', async () => {
    const store = useDictStore();
    const fetcher = vi
      .fn()
      .mockRejectedValue(new UnauthorizedException('session invalid'));

    store.fetchDictOptions('expired', fetcher);
    await flush();

    store.fetchDictOptions('expired', fetcher);
    await flush();
    expect(fetcher).toHaveBeenCalledTimes(2);
  });

  it('invalidateDict 清掉类型缓存与状态，下次读取重新拉取', async () => {
    const store = useDictStore();
    const fetcher = vi.fn().mockResolvedValue(rows('a'));

    store.fetchDictOptions('typed', fetcher);
    await flush();
    expect(store.getDictOptions('typed')).toHaveLength(1);

    store.invalidateDict('typed');
    expect(store.getDictOptions('typed')).toEqual([]);
    expect(store.isDictLoading('typed')).toBe(false);

    store.fetchDictOptions('typed', fetcher);
    await flush();
    expect(fetcher).toHaveBeenCalledTimes(2);
  });
});

describe('dict store 批量取数', () => {
  const RETRY_COOLDOWN_MS = 30_000;

  beforeEach(() => {
    setActivePinia(createPinia());
    vi.restoreAllMocks();
  });

  it('同一事件循环内的多个类型合并为一次批量请求并分别回填', async () => {
    const store = useDictStore();
    const single = vi.fn().mockResolvedValue(rows('x'));
    const batch = vi
      .fn()
      .mockResolvedValue({ a: rows('a1'), b: rows('b1'), c: rows('c1') });

    store.fetchDictOptions('a', single, false, batch);
    store.fetchDictOptions('b', single, false, batch);
    store.fetchDictOptions('c', single, false, batch);
    expect(store.isDictLoading('a')).toBe(true);
    await flush();

    expect(batch).toHaveBeenCalledTimes(1);
    expect(batch).toHaveBeenCalledWith(['a', 'b', 'c']);
    // 单类型加载器不应被触发
    expect(single).not.toHaveBeenCalled();
    expect(store.getDictOptions('a').map((item) => item.value)).toEqual(['a1']);
    expect(store.getDictOptions('b').map((item) => item.value)).toEqual(['b1']);
    expect(store.getDictOptions('c').map((item) => item.value)).toEqual(['c1']);
  });

  it('已缓存的类型不进入批量请求', async () => {
    const store = useDictStore();
    const single = vi.fn().mockResolvedValue(rows('0'));
    const first = vi.fn().mockResolvedValue({ a: rows('a0') });

    store.fetchDictOptions('a', single, false, first);
    await flush();
    expect(first).toHaveBeenCalledTimes(1);

    const batch = vi.fn().mockResolvedValue({ b: rows('b1') });
    store.fetchDictOptions('a', single, false, batch);
    store.fetchDictOptions('b', single, false, batch);
    await flush();

    expect(batch).toHaveBeenCalledTimes(1);
    expect(batch).toHaveBeenCalledWith(['b']);
    expect(store.getDictOptions('a').map((item) => item.value)).toEqual(['a0']);
    expect(store.getDictOptions('b').map((item) => item.value)).toEqual(['b1']);
  });

  it('批量失败整批进入 error 冷却期', async () => {
    const store = useDictStore();
    const nowSpy = vi.spyOn(Date, 'now');
    nowSpy.mockReturnValue(1_000);
    const single = vi.fn();
    const batch = vi.fn().mockRejectedValue(new Error('network'));

    store.fetchDictOptions('a', single, false, batch);
    store.fetchDictOptions('b', single, false, batch);
    await flush();
    expect(batch).toHaveBeenCalledTimes(1);
    expect(store.isDictLoading('a')).toBe(false);

    store.fetchDictOptions('a', single, false, batch);
    await flush();
    expect(batch).toHaveBeenCalledTimes(1);

    nowSpy.mockReturnValue(1_000 + RETRY_COOLDOWN_MS + 1);
    store.fetchDictOptions('a', single, false, batch);
    await flush();
    expect(batch).toHaveBeenCalledTimes(2);
  });

  it('批量 401 会话失效清掉本批状态，允许重新拉取', async () => {
    const store = useDictStore();
    const single = vi.fn();
    const batch = vi
      .fn()
      .mockRejectedValue(new UnauthorizedException('session invalid'));

    store.fetchDictOptions('a', single, false, batch);
    await flush();
    expect(store.isDictLoading('a')).toBe(false);

    store.fetchDictOptions('a', single, false, batch);
    await flush();
    expect(batch).toHaveBeenCalledTimes(2);
  });

  it('批量结果返回前类型被 invalidate 时不写回缓存', async () => {
    const store = useDictStore();
    let resolve!: (value: Record<string, DictData[]>) => void;
    const batch = vi.fn(
      () =>
        new Promise<Record<string, DictData[]>>((innerResolve) => {
          resolve = innerResolve;
        }),
    );

    store.fetchDictOptions('x', vi.fn(), false, batch);
    // 等微任务窗口把批量请求发出去并挂起，再模拟管理端编辑导致的失效
    await flush();
    store.invalidateDict('x');
    resolve({ x: rows('x1') });
    await flush();

    expect(store.getDictOptions('x')).toEqual([]);
    expect(store.isDictLoading('x')).toBe(false);
  });
});
