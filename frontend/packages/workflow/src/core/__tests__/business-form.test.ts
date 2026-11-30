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

function encodeSegment(value: string, rounds: number) {
  let encoded = value;
  for (let round = 0; round < rounds; round += 1) {
    encoded = encodeURIComponent(encoded);
  }
  return encoded;
}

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
  it('规范化可信的内部路由并保留 query', () => {
    expect(normalizeBusinessFormPath('/workflow/leave/start?from=start')).toBe(
      '/workflow/leave/start?from=start',
    );
    expect(normalizeBusinessFormPath('workflow/leave/start')).toBe(
      '/workflow/leave/start',
    );
    expect(normalizeBusinessFormPath('/workflow/%6c%65ave/start')).toBe(
      '/workflow/leave/start',
    );
  });

  it.each([
    '',
    ' /workflow/leave/start',
    '/workflow/leave/start ',
    '//evil.example/path',
    '/%2Fevil.example',
    '/%252F%252Fevil.example',
    '/%2525252Fevil',
    '/workflow/%252Fleave',
    '/workflow/%2525255Cleave/start',
    'https://evil.example/path',
    'javascript:alert(1)',
    'file:///etc/passwd',
    'C:\\Windows\\win.ini',
    'C:/Windows/win.ini',
    '/workflow\\leave/start',
    '/workflow/leave/start#fragment',
    '/workflow/leave/start\n',
    '/workflow/leave/start\u0085',
    '/workflow/leave/start\u009f',
    '/workflow/leave/start%C2%85',
    '/workflow/leave/start%85',
    '/workflow/leave/start%25C2%2585',
    '/workflow/%2e%2e/admin',
    '/workflow/%zz',
    '/workflow/%E0%A4%A',
    '/workflow/leave/start%25',
  ])('拒绝不安全路径 %j', (path) => {
    expect(normalizeBusinessFormPath(path)).toBeNull();
  });

  it('最多解码十轮，达到上限仍在变化时拒绝', () => {
    expect(
      normalizeBusinessFormPath(
        `/workflow/${encodeSegment('leave@', 10)}/start`,
      ),
    ).toBe('/workflow/leave@/start');
    expect(
      normalizeBusinessFormPath(
        `/workflow/${encodeSegment('leave@', 11)}/start`,
      ),
    ).toBeNull();
  });

  it('拒绝外域、重定向、404 与路由解析异常', () => {
    const foreign = routerWith({
      matched: [{ meta: { domain: 'admin' } }],
    });
    const redirect = routerWith({
      matched: [{ meta: { domain: 'biz' }, redirect: '/login' }],
    });
    const externalRedirect = routerWith({
      matched: [
        { meta: { domain: 'biz' }, redirect: 'https://evil.example/login' },
      ],
    });
    const notFound = routerWith({ name: 'FallbackNotFound' });
    const broken = routerWith(new Error('resolve failed'));

    for (const { router } of [
      foreign,
      redirect,
      externalRedirect,
      notFound,
      broken,
    ]) {
      expect(
        resolveBusinessFormRoute(router, {
          definitionId: '100',
          formPath: '/workflow/leave/start',
        }),
      ).toBeNull();
    }
  });

  it('拒绝非 Biz 父路由、缺少域声明与无匹配路由', () => {
    const foreignParent = routerWith({
      matched: [{ meta: { domain: 'admin' } }, { meta: { domain: 'biz' } }],
    });
    const missingDomain = routerWith({ matched: [{ meta: {} }] });
    const unmatched = routerWith({ matched: [] });

    for (const { router } of [foreignParent, missingDomain, unmatched]) {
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
