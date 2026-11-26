import type { Router } from 'vue-router';

import { createMemoryHistory, createRouter } from 'vue-router';

import { describe, expect, it } from 'vitest';

import { resolveMessageLink } from './deep-link';

const component = { render: () => null };

function createTestRouter(): Router {
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      {
        children: [
          {
            component,
            meta: { domain: 'biz' },
            name: 'BizDashboard',
            path: 'dashboard',
          },
          {
            component,
            meta: { domain: 'biz' },
            name: 'BizProfile',
            path: 'profile',
          },
          {
            component,
            meta: { domain: 'biz' },
            name: 'BizTask',
            path: 'workflow/task/:taskId',
          },
          {
            children: [],
            component,
            meta: { domain: 'biz' },
            name: 'ExternalRedirect',
            path: 'external',
            redirect: 'https://example.com',
          },
        ],
        component,
        name: 'Root',
        path: '/',
        redirect: '/dashboard',
      },
      {
        component,
        meta: { domain: 'admin' },
        name: 'AdminNotice',
        path: '/system/notice',
      },
      {
        component,
        name: 'Login',
        path: '/auth/login',
      },
      {
        component,
        name: 'FallbackNotFound',
        path: '/:path(.*)*',
      },
    ],
  });
}

describe('消息深链判定', () => {
  it('允许已加载的业务路由并保留路径参数与查询参数', () => {
    const router = createTestRouter();

    const link = resolveMessageLink(
      router,
      '/workflow/task/1761400000000020001?from=message',
    );

    expect(link?.name).toBe('BizTask');
    expect(link?.params.taskId).toBe('1761400000000020001');
    expect(link?.query.from).toBe('message');
    expect(resolveMessageLink(router, '/profile')?.name).toBe('BizProfile');
  });

  it.each([
    undefined,
    null,
    '',
    '   ',
    'dashboard',
    '//example.com/path',
    'https://example.com/path',
    'javascript:alert(1)',
    '/dashboard#section',
    '/workflow\\task/1',
    '/workflow/../dashboard',
    '/workflow/%2e%2e/dashboard',
    '/workflow/%2Ftask',
    '/dashboard?noticeId=%',
  ])('拒绝空值或非法路径 %s', (path) => {
    expect(resolveMessageLink(createTestRouter(), path)).toBeUndefined();
  });

  it.each([
    '/system/notice?noticeId=1',
    '/missing',
    '/auth/login',
    '/external',
  ])('拒绝管理端、未识别、认证和外部重定向路由 %s', (path) => {
    expect(resolveMessageLink(createTestRouter(), path)).toBeUndefined();
  });
});
