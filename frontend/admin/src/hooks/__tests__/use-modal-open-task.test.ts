import { mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import { useLatestRequest } from '../use-latest-request';
import { useModalOpenTask } from '../use-modal-open-task';

describe('useModalOpenTask', () => {
  it('打开任务期间切换 loading，完成后复位并执行 finally', async () => {
    const setLoading = vi.fn();
    const onFinally = vi.fn();
    const { run } = useModalOpenTask({ onFinally, setLoading });
    let finish!: () => void;
    const task = vi.fn(
      () =>
        new Promise<void>((resolve) => {
          finish = resolve;
        }),
    );

    const pending = run(true, task);
    expect(setLoading).toHaveBeenLastCalledWith(true);

    finish();
    await pending;
    expect(setLoading).toHaveBeenLastCalledWith(false);
    expect(onFinally).toHaveBeenCalledTimes(1);
  });

  it('关闭后过期任务结果被丢弃且不会覆写 loading', async () => {
    const setLoading = vi.fn();
    const onError = vi.fn();
    const onFinally = vi.fn();
    const { run } = useModalOpenTask({ onError, onFinally, setLoading });
    let finish!: () => void;
    let isCurrent!: () => boolean;

    const pending = run(true, async (current) => {
      isCurrent = current;
      await new Promise<void>((resolve) => {
        finish = resolve;
      });
    });
    expect(isCurrent()).toBe(true);

    await run(false, async () => {});
    expect(isCurrent()).toBe(false);
    expect(setLoading).toHaveBeenLastCalledWith(false);

    finish();
    await pending;
    expect(isCurrent()).toBe(false);
    expect(onError).not.toHaveBeenCalled();
    expect(onFinally).not.toHaveBeenCalled();
    expect(setLoading).toHaveBeenLastCalledWith(false);
  });

  it('快速重新打开时只保留最新任务，旧任务失败不提示错误', async () => {
    const onError = vi.fn();
    const { run } = useModalOpenTask({ onError });
    let rejectStale!: (error: Error) => void;
    const stale = run(
      true,
      () =>
        new Promise<void>((_, reject) => {
          rejectStale = reject;
        }),
    );
    let finishLatest!: () => void;
    const latest = run(
      true,
      () =>
        new Promise<void>((resolve) => {
          finishLatest = resolve;
        }),
    );

    rejectStale(new Error('旧请求失败'));
    await stale;
    expect(onError).not.toHaveBeenCalled();

    finishLatest();
    await latest;
  });

  it('当前任务异常交给 onError 收口并恢复 loading', async () => {
    const setLoading = vi.fn();
    const onError = vi.fn();
    const onFinally = vi.fn();
    const { run } = useModalOpenTask({ onError, onFinally, setLoading });
    const error = new Error('加载失败');

    await run(true, async () => {
      throw error;
    });

    expect(onError).toHaveBeenCalledWith(error);
    expect(setLoading).toHaveBeenLastCalledWith(false);
    expect(onFinally).toHaveBeenCalledTimes(1);
  });

  it('组件卸载时使在途任务过期', async () => {
    let isCurrent!: () => boolean;
    let finish!: () => void;
    let taskResult!: ReturnType<typeof useModalOpenTask>;
    const Host = defineComponent({
      setup() {
        taskResult = useModalOpenTask();
        return () => h('div');
      },
    });
    const wrapper = mount(Host);
    const pending = taskResult.run(true, async (current) => {
      isCurrent = current;
      await new Promise<void>((resolve) => {
        finish = resolve;
      });
    });

    wrapper.unmount();
    expect(isCurrent()).toBe(false);
    finish();
    await pending;
  });
});

describe('useLatestRequest', () => {
  it('begin 递增令牌，invalidate 使全部在途请求过期', () => {
    const { begin, invalidate, isLatest } = useLatestRequest();
    const first = begin();
    const second = begin();

    expect(isLatest(first)).toBe(false);
    expect(isLatest(second)).toBe(true);

    invalidate();
    expect(isLatest(second)).toBe(false);
    expect(isLatest(begin())).toBe(true);
  });
});
