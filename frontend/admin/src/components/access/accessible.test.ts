import type { RouteRecordRaw } from 'vue-router';

import { createMemoryHistory, createRouter } from 'vue-router';

import { describe, expect, it } from 'vitest';

import { generateAccessible } from './accessible';

const component = { render: () => null };

function createAccessRouter() {
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { name: 'Root', path: '/', component },
      { name: 'Forbidden', path: '/403', component },
      { name: 'FallbackNotFound', path: '/:path(.*)*', component },
    ],
  });
}

describe('generateAccessible', () => {
  it('重新生成时移除上一账号的全部动态路由', async () => {
    const router = createAccessRouter();
    const highRoutes: RouteRecordRaw[] = [
      {
        name: 'HighOnly',
        path: '/high',
        redirect: '/high/child',
        meta: { title: '高权限目录' },
        children: [
          {
            name: 'HighChild',
            path: '/high/child',
            component,
            meta: { title: '高权限页面' },
          },
        ],
      },
      {
        name: 'HighStandalone',
        path: '/high-standalone',
        component,
        meta: { noBasicLayout: true, title: '高权限独立页' },
      },
    ];
    const lowRoutes: RouteRecordRaw[] = [
      {
        name: 'LowOnly',
        path: '/low',
        component,
        meta: { title: '低权限页面' },
      },
    ];

    await generateAccessible({
      router,
      routes: highRoutes,
      fetchMenuListAsync: async () => [],
    });
    expect(router.hasRoute('HighOnly')).toBe(true);
    expect(router.hasRoute('HighChild')).toBe(true);
    expect(router.hasRoute('HighStandalone')).toBe(true);

    await generateAccessible({
      router,
      routes: lowRoutes,
      fetchMenuListAsync: async () => [],
    });

    expect(router.hasRoute('HighOnly')).toBe(false);
    expect(router.hasRoute('HighChild')).toBe(false);
    expect(router.hasRoute('HighStandalone')).toBe(false);
    expect(router.hasRoute('LowOnly')).toBe(true);
    expect(router.resolve('/high/child').name).toBe('FallbackNotFound');
  });
});
