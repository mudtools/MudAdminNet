import { defineComponent } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import { resolveRegisteredAppRoute } from '@/utils/route';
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

describe('APP 已注册业务路由', () => {
  it('只开放已发布的业务页面并丢弃原始查询串', () => {
    const router = createTestRouter();

    expect(
      resolveRegisteredAppRoute(
        router,
        '/business/start?source=mobile&definitionId=9007199254740993',
      ),
    ).toBe('/business/start');
  });

  it.each([
    '/login',
    '/old',
    '/missing',
    '//evil.example.com/business/start',
    '/business\\start',
    '/business/start#fragment',
    '/%2Fevil.example.com',
    '/business/%252Fstart',
  ])('拒绝不可信或未发布目标 %s', (path) => {
    expect(resolveRegisteredAppRoute(createTestRouter(), path)).toBeNull();
  });
});
