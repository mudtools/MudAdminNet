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
