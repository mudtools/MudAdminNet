import { describe, expect, it, vi } from 'vitest';

import { useRemoteSelectSearch } from '../use-remote-select-search';

function deferred<T>() {
  let reject!: (reason?: unknown) => void;
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, reject, resolve };
}

describe('远程下拉搜索竞态收口', () => {
  it('较早的响应不得覆盖较新的选项，加载态由最后一次请求收尾', async () => {
    const slow = deferred<readonly string[]>();
    const fast = deferred<readonly string[]>();
    const onRows = vi.fn();
    const { loading, search } = useRemoteSelectSearch<string>({
      fetchRows: vi
        .fn()
        .mockReturnValueOnce(slow.promise)
        .mockReturnValueOnce(fast.promise),
      onRows,
    });

    const first = search('甲');
    const second = search('乙');
    await Promise.resolve();
    expect(loading.value).toBe(true);

    fast.resolve(['乙结果']);
    await second;
    slow.resolve(['甲结果']);
    await first;

    expect(onRows).toHaveBeenCalledTimes(1);
    expect(onRows).toHaveBeenCalledWith(['乙结果']);
    expect(loading.value).toBe(false);
  });

  it('较早请求失败不打断后续搜索，后续结果正常采纳', async () => {
    const failing = deferred<readonly string[]>();
    const ok = deferred<readonly string[]>();
    const onRows = vi.fn();
    const { search } = useRemoteSelectSearch<string>({
      fetchRows: vi
        .fn()
        .mockReturnValueOnce(failing.promise)
        .mockReturnValueOnce(ok.promise),
      onRows,
    });

    const first = search('甲');
    const second = search('乙');
    await Promise.resolve();

    failing.reject(new Error('boom'));
    await first;
    ok.resolve(['乙结果']);
    await second;

    expect(onRows).toHaveBeenCalledTimes(1);
    expect(onRows).toHaveBeenCalledWith(['乙结果']);
  });

  it('空关键字只清空候选，不发起请求', async () => {
    const onEmptyKeyword = vi.fn();
    const fetchRows = vi.fn();
    const { loading, search } = useRemoteSelectSearch<string>({
      fetchRows,
      onEmptyKeyword,
      onRows: vi.fn(),
    });

    await search('   ');

    expect(onEmptyKeyword).toHaveBeenCalled();
    expect(fetchRows).not.toHaveBeenCalled();
    expect(loading.value).toBe(false);
  });

  it('返回空值时按空列表采纳', async () => {
    const onRows = vi.fn();
    const { search } = useRemoteSelectSearch<string>({
      fetchRows: vi.fn().mockResolvedValue(null),
      onRows,
    });

    await search('无结果');

    expect(onRows).toHaveBeenCalledWith([]);
  });
});
