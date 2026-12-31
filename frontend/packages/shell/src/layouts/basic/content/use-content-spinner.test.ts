import { effectScope } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { useContentSpinner } from './use-content-spinner';

type Guard = (to: Record<string, unknown>) => unknown;

const routerMock = vi.hoisted(() => {
  const beforeGuards: Guard[] = [];
  const afterGuards: Guard[] = [];
  return {
    afterGuards,
    beforeGuards,
    router: {
      afterEach(guard: Guard) {
        afterGuards.push(guard);
      },
      beforeEach(guard: Guard) {
        beforeGuards.push(guard);
        return () => {
          const index = beforeGuards.indexOf(guard);
          if (index >= 0) beforeGuards.splice(index, 1);
        };
      },
    },
  };
});

const preferences = vi.hoisted(() => ({
  preferences: {
    transition: { loading: true },
  },
}));

vi.mock('vue-router', () => ({
  useRouter: () => routerMock.router,
}));

vi.mock('@mud/core/preferences', () => ({
  usePreferences: () => preferences,
}));

async function runNavigation(to: Record<string, unknown>) {
  for (const guard of [...routerMock.beforeGuards]) {
    await guard(to);
  }
  for (const guard of [...routerMock.afterGuards]) {
    await guard(to);
  }
}

beforeEach(() => {
  vi.useFakeTimers();
  preferences.preferences.transition.loading = true;
});

afterEach(() => {
  vi.useRealTimers();
});

describe('useContentSpinner', () => {
  it('作用域销毁时注销路由守卫，避免重复注册叠加', async () => {
    const scope = effectScope();
    const hook = scope.run(() => useContentSpinner());
    if (!hook) throw new Error('未创建 spinner 作用域');
    expect(routerMock.beforeGuards).toHaveLength(1);
    expect(routerMock.afterGuards).toHaveLength(1);

    scope.stop();
    expect(routerMock.beforeGuards).toHaveLength(0);
    // afterEach 无法卸载，但函数体内的 disposed 守卫使其失效
    for (const guard of [...routerMock.afterGuards]) {
      await guard({ meta: {} });
    }
    expect(hook.spinning.value).toBe(false);
  });

  it('最小展示时间内保持 loading，并在连续导航时取消旧的隐藏定时器', async () => {
    const scope = effectScope();
    const hook = scope.run(() => useContentSpinner());
    if (!hook) throw new Error('未创建 spinner 作用域');
    const { spinning } = hook;

    await runNavigation({ meta: {} });
    expect(spinning.value).toBe(true);

    // 上一次 after 已排定隐藏定时器；再次导航的 before 必须先取消它
    await runNavigation({ meta: {} });
    expect(spinning.value).toBe(true);

    // 仅触发新一次导航的 before，旧定时器被清除后推进时间不应隐藏
    for (const guard of [...routerMock.beforeGuards]) {
      await guard({ meta: {} });
    }
    await vi.advanceTimersByTimeAsync(600);
    expect(spinning.value).toBe(true);

    for (const guard of [...routerMock.afterGuards]) {
      await guard({ meta: {} });
    }
    await vi.advanceTimersByTimeAsync(600);
    expect(spinning.value).toBe(false);

    await runNavigation({ meta: { loaded: true } });
    expect(spinning.value).toBe(false);
    scope.stop();
  });
});
