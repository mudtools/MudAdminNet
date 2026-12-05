import type { Router } from 'vue-router';

import { openMobileDeepLink } from '@/native/lifecycle';
import { describe, expect, it, vi } from 'vitest';

const mocks = vi.hoisted(() => ({ showToast: vi.fn() }));

vi.mock('@/adapters/mobile-ui', () => ({ showToast: mocks.showToast }));

function createRouter() {
  const router = {
    push: vi.fn(),
    replace: vi.fn(),
    resolve: vi.fn(() => ({ matched: [{}] })),
  };
  return { router: router as unknown as Router, calls: router };
}

describe('移动端深链', () => {
  it('推送动作仅导航到已注册的移动路由', () => {
    const { router, calls } = createRouter();

    openMobileDeepLink(router, '/tasks/wait/42');

    expect(calls.resolve).toHaveBeenCalledWith('/tasks/wait/42');
    expect(calls.push).toHaveBeenCalledWith('/tasks/wait/42');
    expect(calls.replace).not.toHaveBeenCalled();
  });

  it('无效深链只提示并停留当前页，不顶掉页面', () => {
    const { router, calls } = createRouter();

    openMobileDeepLink(router, '/admin');

    expect(calls.push).not.toHaveBeenCalled();
    expect(calls.replace).not.toHaveBeenCalled();
    expect(mocks.showToast).toHaveBeenCalledWith(
      '该链接在当前端不可打开，请从工作台进入。',
    );
  });

  it('目标路由未注册时同样提示并停留', () => {
    const { router, calls } = createRouter();
    calls.resolve.mockReturnValue({ matched: [] });

    openMobileDeepLink(router, '/messages');

    expect(calls.push).not.toHaveBeenCalled();
    expect(calls.replace).not.toHaveBeenCalled();
    expect(mocks.showToast).toHaveBeenCalledTimes(1);
  });
});
