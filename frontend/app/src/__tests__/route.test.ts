import { defineComponent } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import { resolveAppDeepLink, resolveAppRedirect } from '@/utils/route';
import { describe, expect, it } from 'vitest';

function createTestRouter() {
  const view = defineComponent({ render: () => null });
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      {
        path: '/login',
        name: 'login',
        component: view,
        meta: { public: true },
      },
      { path: '/', name: 'home', component: view },
      { path: '/business/start', name: 'business-start', component: view },
      { path: '/old', redirect: '/' },
      { path: '/:pathMatch(.*)*', name: 'not-found', component: view },
    ],
  });
}

describe('登录后跳转目标过滤', () => {
  it.each([
    '/login',
    '/session-expired',
    '/403',
    '/offline',
    '/error',
    '/error?message=初始化失败',
  ])('公开页与错误页 %s 一律回落到首页', (target) => {
    expect(resolveAppRedirect(target)).toBe('/');
  });

  it('保留站内业务路径与查询串', () => {
    expect(resolveAppRedirect('/business/start?definitionId=9')).toBe(
      '/business/start?definitionId=9',
    );
  });

  it('传入 router 时额外拒绝未注册路径', () => {
    const router = createTestRouter();

    expect(resolveAppRedirect('/business/start', '/', router)).toBe(
      '/business/start',
    );
    expect(resolveAppRedirect('/not-registered', '/', router)).toBe('/');
  });

  it('不可信地址仍按共享实现回落', () => {
    expect(resolveAppRedirect('//evil.example.com/business/start')).toBe('/');
  });
});

describe('APP 深链解析', () => {
  it.each([
    ['/documents', '/documents'],
    ['/documents/recycle', '/documents/recycle'],
    ['/documents/9007199254740993', '/documents/9007199254740993'],
    ['/knowledge', '/knowledge'],
    ['/tasks/wait/42', '/tasks/wait/42'],
    ['/tasks/done/42', '/tasks/done/42'],
    ['mudadmin://documents/42', '/documents/42'],
  ])('放行已发布页面 %s', (input, expected) => {
    expect(resolveAppDeepLink(input)).toBe(expected);
  });

  it('保留 query 参数', () => {
    expect(resolveAppDeepLink('/documents?scope=mine&page=2')).toBe(
      '/documents?scope=mine&page=2',
    );
    expect(resolveAppDeepLink('/tasks/wait/42?from=push')).toBe(
      '/tasks/wait/42?from=push',
    );
    expect(
      resolveAppDeepLink('https://app.example.com/m/#/documents/42?tab=info'),
    ).toBe('/documents/42?tab=info');
  });

  it('PC 菜单别名仍然映射到 APP 路由', () => {
    expect(resolveAppDeepLink('/workflow/task/taskWaiting')).toBe(
      '/tasks/wait',
    );
    expect(resolveAppDeepLink('/assistant')).toBe('/ai');
  });

  it.each([
    '/admin/users',
    '/system/user',
    'https://evil.example.com/admin',
    '//evil.example.com/tasks/wait/1',
    '/documents/../../admin',
    '/documents\\42',
  ])('拒绝未注册或不可信目标 %s', (input) => {
    expect(resolveAppDeepLink(input)).toBeUndefined();
  });

  it('空输入返回 undefined', () => {
    expect(resolveAppDeepLink()).toBeUndefined();
    expect(resolveAppDeepLink('   ')).toBeUndefined();
  });
});
