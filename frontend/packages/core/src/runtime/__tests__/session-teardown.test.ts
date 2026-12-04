import type { SessionTeardownStage } from '../session-teardown';

import { describe, expect, it, vi } from 'vitest';

import { createSessionTeardown } from '../session-teardown';

function createOrder() {
  const steps: string[] = [];
  const push = (step: string) => {
    steps.push(step);
  };
  return { push, steps };
}

describe('createSessionTeardown', () => {
  it('固定顺序：停实时连接 → 清前准备 → 重置路由 → 清 store → 回登录页', async () => {
    const order = createOrder();
    const teardown = createSessionTeardown({
      beforeReset: () => order.push('beforeReset'),
      redirectToLogin: (notice) => order.push(`redirect:${notice}`),
      resetRoutes: () => order.push('resetRoutes'),
      resetState: () => order.push('resetState'),
      stopRealtime: () => order.push('stopRealtime'),
    });

    await teardown('expired');

    expect(order.steps).toEqual([
      'stopRealtime',
      'beforeReset',
      'resetRoutes',
      'resetState',
      'redirect:expired',
    ]);
  });

  it('清 store 抛错仍回登录页，只上报错误不中断', async () => {
    const order = createOrder();
    const onError = vi.fn();
    const failure = new Error('store reset failed');
    const teardown = createSessionTeardown({
      onError,
      redirectToLogin: () => order.push('redirect'),
      resetState: () => {
        throw failure;
      },
      stopRealtime: () => order.push('stopRealtime'),
    });

    await expect(teardown('maintenance')).resolves.toBeUndefined();

    expect(order.steps).toEqual(['stopRealtime', 'redirect']);
    expect(onError).toHaveBeenCalledWith('resetState', failure);
  });

  it('停实时连接与重置路由失败都不阻断后续清理与跳转', async () => {
    const order = createOrder();
    const stages: SessionTeardownStage[] = [];
    const teardown = createSessionTeardown({
      onError: (stage) => stages.push(stage),
      redirectToLogin: () => order.push('redirect'),
      resetRoutes: () => {
        throw new Error('routes reset failed');
      },
      resetState: () => order.push('resetState'),
      stopRealtime: () => {
        throw new Error('sse stop failed');
      },
    });

    await teardown();

    expect(order.steps).toEqual(['resetState', 'redirect']);
    expect(stages).toEqual(['realtime', 'resetRoutes']);
  });

  it('异步清理（如解绑原生推送）完成后才继续清 store 与跳转', async () => {
    const order = createOrder();
    const teardown = createSessionTeardown({
      beforeReset: async () => {
        await Promise.resolve();
        order.push('beforeReset');
      },
      redirectToLogin: () => order.push('redirect'),
      resetState: () => order.push('resetState'),
    });

    await teardown('upgrade');

    expect(order.steps).toEqual(['beforeReset', 'resetState', 'redirect']);
  });

  it('同步清 store 在调用栈内生效，调用方无需等待即可观察已清理', () => {
    let cleared = false;
    const teardown = createSessionTeardown({
      resetState: () => {
        cleared = true;
      },
    });

    void teardown();

    expect(cleared).toBe(true);
  });
});
