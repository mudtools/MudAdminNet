import type { Router } from 'vue-router';

import { mobileDeepLink } from '@/native/deep-link';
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
  it('支持 APP  Scheme、H5 hash 与 /m/ 前缀', () => {
    expect(mobileDeepLink('mudadmin://tasks/wait/42')).toBe('/tasks/wait/42');
    expect(mobileDeepLink('https://app.example.com/m/#/messages')).toBe(
      '/messages',
    );
    expect(mobileDeepLink('/m/tasks/copy/7/')).toBe('/tasks/copy/7');
    expect(mobileDeepLink('#/profile')).toBe('/profile');
  });

  it('后端消息里的 PC 菜单路径映射为 APP 平台路由', () => {
    // 工作流站内信写的是 PC 路径（WorkflowConstants.TaskWaitingPath 等）
    expect(mobileDeepLink('/workflow/task/taskWaiting')).toBe('/tasks/wait');
    expect(mobileDeepLink('/workflow/task/taskFinish')).toBe('/tasks/done');
    expect(mobileDeepLink('/workflow/task/taskCopyList')).toBe('/tasks/copy');
    expect(mobileDeepLink('/workflow/task/start')).toBe('/start');
    // AI 对话：PC 菜单（管理域 /assistant、业务域 ai/dialog/index）都落到 APP 的 /ai
    expect(mobileDeepLink('/ai/assistant/index')).toBe('/ai');
    expect(mobileDeepLink('/assistant')).toBe('/ai');
    expect(
      mobileDeepLink('https://app.example.com/workflow/task/taskWaiting'),
    ).toBe('/tasks/wait');
  });

  it('未映射的 PC 路径不可在 APP 打开（由消息页给出解释）', () => {
    expect(mobileDeepLink('/workflow/task/myDocument')).toBeUndefined();
    expect(mobileDeepLink('/workflow/start/index')).toBeUndefined();
    expect(mobileDeepLink('/system/user')).toBeUndefined();
  });

  it('拒绝外部地址和未注册路径', () => {
    expect(mobileDeepLink('https://evil.example.com/admin')).toBeUndefined();
    expect(mobileDeepLink('/admin/users')).toBeUndefined();
    expect(mobileDeepLink('//evil.example.com/tasks/wait/1')).toBeUndefined();
  });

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
