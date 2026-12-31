import type { DictData } from '@mud/contracts';

import { UnauthorizedException } from '@mud/contracts/http';
import { createPinia, setActivePinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import {
  DICT_COLOR_PRESETS,
  dictLabel,
  dictToOptions,
  findDictOption,
  isDictPresetColor,
  startDictVersionSync,
  stopDictVersionSync,
  useDictStore,
} from '../dict.js';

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

  it('invalidate 后重新拉取时，迟到旧响应不得覆盖新结果', async () => {
    const store = useDictStore();
    let resolveOld!: (value: DictData[]) => void;
    const oldFetcher = vi.fn(
      () =>
        new Promise<DictData[]>((innerResolve) => {
          resolveOld = innerResolve;
        }),
    );
    const newFetcher = vi.fn().mockResolvedValue(rows('new'));

    store.fetchDictOptions('race', oldFetcher);
    await flush();
    expect(store.isDictLoading('race')).toBe(true);

    // 管理端修改导致失效，随后重新拉取并先返回新数据
    store.invalidateDict('race');
    store.fetchDictOptions('race', newFetcher);
    await flush();
    expect(store.getDictOptions('race').map((item) => item.value)).toEqual([
      'new',
    ]);

    // 旧请求迟到：不得写回缓存或改写状态
    resolveOld(rows('old'));
    await flush();
    expect(store.getDictOptions('race').map((item) => item.value)).toEqual([
      'new',
    ]);
    expect(store.isDictLoading('race')).toBe(false);
  });

  it('批量请求中类型失效并重新拉取后，旧批量结果不覆盖新结果', async () => {
    const store = useDictStore();
    let resolveOldBatch!: (value: Record<string, DictData[]>) => void;
    const oldBatch = vi.fn(
      () =>
        new Promise<Record<string, DictData[]>>((innerResolve) => {
          resolveOldBatch = innerResolve;
        }),
    );
    const newFetcher = vi.fn().mockResolvedValue(rows('new'));

    store.fetchDictOptions('batch-race', vi.fn(), false, oldBatch);
    await flush();
    // 失效后改走单类型请求并先返回
    store.invalidateDict('batch-race');
    store.fetchDictOptions('batch-race', newFetcher);
    await flush();
    expect(
      store.getDictOptions('batch-race').map((item) => item.value),
    ).toEqual(['new']);

    resolveOldBatch({ 'batch-race': rows('old') });
    await flush();
    expect(
      store.getDictOptions('batch-race').map((item) => item.value),
    ).toEqual(['new']);
  });

  it('$reset 清空缓存与加载状态', async () => {
    const store = useDictStore();
    store.setDictInfo('reset', rows('a'));
    store.dictVersion = 9;
    store.$reset();
    expect(store.getDictOptions('reset')).toEqual([]);
    expect(store.dictVersion).toBe(0);
    expect(store.isDictLoading('reset')).toBe(false);
  });

  it('formatNumber 遇到非数字字典值保留原字符串而不是 NaN', () => {
    const options = dictToOptions(rows('1', 'abc'), true);
    expect(options.map((item) => item.value)).toEqual([1, 'abc']);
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

describe('dict 展示语义（共享层）', () => {
  const options = dictToOptions(rows('0', '1'));

  it('预设色判定：名单内为预设，自定义颜色与空值不是', () => {
    for (const name of DICT_COLOR_PRESETS) {
      expect(isDictPresetColor(name)).toBe(true);
    }
    expect(isDictPresetColor('#f50')).toBe(false);
    expect(isDictPresetColor('')).toBe(false);
    expect(isDictPresetColor(undefined)).toBe(false);
  });

  it('按值匹配：字符串与数字口径一致，未命中返回 undefined', () => {
    const numeric = dictToOptions(rows('0', '1'), true);
    expect(findDictOption(numeric, 1)?.label).toBe('标签1');
    expect(findDictOption(options, '1')?.label).toBe('标签1');
    expect(findDictOption(options, 'x')).toBeUndefined();
    expect(findDictOption(options, null)).toBeUndefined();
  });

  it('标签回退：命中取标签，未命中回退原值，空值回退空串', () => {
    expect(dictLabel(options, '1')).toBe('标签1');
    expect(dictLabel(options, 'missing')).toBe('missing');
    expect(dictLabel(options, null)).toBe('');
  });
});

describe('dict store 版本校验', () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    stopDictVersionSync();
    vi.restoreAllMocks();
  });

  afterEach(() => {
    stopDictVersionSync();
  });

  it('applyDictChanged 按类型失效并更新本地版本', () => {
    const store = useDictStore();
    store.setDictInfo('a', rows('a1'));
    store.setDictInfo('b', rows('b1'));

    store.applyDictChanged(['a'], 7);

    expect(store.getDictOptions('a')).toEqual([]);
    expect(store.getDictOptions('b').map((item) => item.value)).toEqual(['b1']);
    expect(store.dictVersion).toBe(7);
  });

  it('applyDictChanged 空类型表示全量刷新', () => {
    const store = useDictStore();
    store.setDictInfo('a', rows('a1'));
    store.setDictInfo('b', rows('b1'));

    store.applyDictChanged([], 9);

    expect(store.getDictOptions('a')).toEqual([]);
    expect(store.getDictOptions('b')).toEqual([]);
    expect(store.dictVersion).toBe(9);
  });

  it('syncDictVersion 版本一致不动缓存，不一致清空缓存', async () => {
    const store = useDictStore();
    // 本地版本未知（0）时先与服务端对齐，避免把首次同步误判为变更
    await store.syncDictVersion(3);
    store.setDictInfo('a', rows('a1'));

    await store.syncDictVersion(3);
    expect(store.dictVersion).toBe(3);
    expect(store.getDictOptions('a').map((item) => item.value)).toEqual(['a1']);

    await store.syncDictVersion(4);
    expect(store.dictVersion).toBe(4);
    expect(store.getDictOptions('a')).toEqual([]);
  });

  it('startDictVersionSync 启动即拉取，版本变化清空缓存', async () => {
    const store = useDictStore();
    store.setDictInfo('a', rows('a1'));
    const fetcher = vi.fn().mockResolvedValue(5);

    startDictVersionSync({ fetcher, intervalMs: 60_000 });
    await flush();

    expect(fetcher).toHaveBeenCalledTimes(1);
    expect(store.dictVersion).toBe(5);
    expect(store.getDictOptions('a')).toEqual([]);
  });

  it('重复启动不叠加轮询，未启用时跳过本轮', async () => {
    const store = useDictStore();
    store.setDictInfo('a', rows('a1'));
    const fetcher = vi.fn().mockResolvedValue(2);
    let enabled = false;

    const firstStop = startDictVersionSync({
      fetcher,
      intervalMs: 60_000,
      isEnabled: () => enabled,
    });
    const secondStop = startDictVersionSync({
      fetcher,
      intervalMs: 60_000,
      isEnabled: () => enabled,
    });
    await flush();

    // 第二次调用复用已有定时器，不会再触发一次立即拉取
    expect(fetcher).not.toHaveBeenCalled();
    expect(secondStop).toBe(firstStop);

    enabled = true;
    secondStop();
    startDictVersionSync({
      fetcher,
      intervalMs: 60_000,
      isEnabled: () => enabled,
    });
    await flush();
    expect(fetcher).toHaveBeenCalledTimes(1);
  });
});
