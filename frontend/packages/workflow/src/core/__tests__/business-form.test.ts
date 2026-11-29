import type {
  BusinessFormResolvedRoute,
  BusinessFormRouter,
} from '../business-form';

import { describe, expect, it, vi } from 'vitest';

import {
  normalizeBusinessFormPath,
  openBusinessForm,
  resolveBusinessFormRoute,
} from '../business-form';

type ResolvedOverride = Omit<Partial<BusinessFormResolvedRoute>, 'matched'> & {
  matched?: Partial<BusinessFormResolvedRoute['matched'][number]>[];
};

function routerWith(
  resolved: Error | ResolvedOverride,
  push = vi.fn().mockResolvedValue(undefined),
) {
  const router = {
    push,
    resolve: vi.fn(() => {
      if (resolved instanceof Error) throw resolved;
      return {
        matched: [{ meta: { domain: 'biz' } }],
        name: 'LeaveStart',
        path: '/workflow/leave/start',
        ...resolved,
      };
    }),
  } as unknown as BusinessFormRouter;
  return { push, router };
}

describe('业务表单路由安全', () => {
  it('仅规范化可信的内部相对路由', () => {
    expect(normalizeBusinessFormPath('/workflow/leave/start?from=start')).toBe(
      '/workflow/leave/start?from=start',
    );
  });

  it.each([
    '',
    ' /workflow/leave/start',
    '/workflow/leave/start ',
    '//evil.example/path',
    'https://evil.example/path',
    '/workflow\\leave/start',
    '/workflow/leave/start#fragment',
    '/workflow/leave/start\n',
    '/%2Fevil.example',
    '/workflow/%252Fleave',
    '/workflow/%2e%2e/admin',
    '/workflow/%zz',
  ])('拒绝不安全路径 %j', (path) => {
    expect(normalizeBusinessFormPath(path)).toBeNull();
  });

  it('拒绝外域、重定向、404 与路由解析异常', () => {
    const foreign = routerWith({
      matched: [{ meta: { domain: 'admin' } }],
    });
    const redirect = routerWith({
      matched: [{ meta: { domain: 'biz' }, redirect: '/login' }],
    });
    const notFound = routerWith({ name: 'FallbackNotFound' });
    const broken = routerWith(new Error('resolve failed'));

    for (const { router } of [foreign, redirect, notFound, broken]) {
      expect(
        resolveBusinessFormRoute(router, {
          definitionId: '100',
          formPath: '/workflow/leave/start',
        }),
      ).toBeNull();
    }
  });

  it('跳转仅追加可信 query，并保持雪花 definitionId 为字符串', async () => {
    const { push, router } = routerWith({});
    const opened = await openBusinessForm(router, {
      businessId: 'leave:12',
      definitionId: '9007199254740992',
      flowCode: 'demo_leave',
      formPath: '/workflow/leave/start?discard=1',
      from: 'start-center',
    });

    expect(opened).toBe(true);
    expect(push).toHaveBeenCalledWith({
      path: '/workflow/leave/start',
      query: {
        businessId: 'leave:12',
        definitionId: '9007199254740992',
        flowCode: 'demo_leave',
        from: 'start-center',
      },
    });
  });

  it('缺少 definitionId/businessId 或导航失败时不报告成功', async () => {
    const { push, router } = routerWith({});
    expect(
      await openBusinessForm(router, { formPath: '/workflow/leave/start' }),
    ).toBe(false);
    expect(push).not.toHaveBeenCalled();

    push.mockRejectedValueOnce(new Error('navigation aborted'));
    expect(
      await openBusinessForm(router, {
        definitionId: '100',
        formPath: '/workflow/leave/start',
      }),
    ).toBe(false);
  });
});
