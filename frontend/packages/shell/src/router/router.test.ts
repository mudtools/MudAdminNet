import type { Router, RouteRecordRaw } from 'vue-router';

import type { ComponentRecordType, RouteRecordStringComponent } from './types';

import { describe, expect, it, vi } from 'vitest';

import {
  generateAccessible,
  removeGeneratedRoutes,
  setObjToUrlParams,
} from './generate-access';
import { generateMenus } from './generate-menus';
import { generateRoutesByBackend } from './generate-routes-backend';
import {
  generateRoutesByFrontend,
  hasAuthority,
} from './generate-routes-frontend';
import { mergeRouteModules } from './merge-route-modules';

function page() {
  return { setup: () => () => null };
}

describe('setObjToUrlParams', () => {
  it('拼接对象参数并正确编码', () => {
    expect(setObjToUrlParams('/a', { x: 1 })).toBe('/a?x=1');
    expect(setObjToUrlParams('/a?y=2', { x: 'a b' })).toBe('/a?y=2&x=a%20b');
  });

  it('跳过空值且无有效参数时保持原地址', () => {
    expect(setObjToUrlParams('/a', { x: undefined, y: null })).toBe('/a');
  });
});

describe('generateMenus', () => {
  it('按路由最终路径生成菜单，并处理隐藏/外链/排序/父子关系', () => {
    const routes = [
      {
        children: [
          { meta: { order: 1, title: 'Child' }, name: 'C', path: '/a/child' },
        ],
        meta: { icon: 'icon-a', order: 2, query: { id: '1' }, title: 'A' },
        name: 'A',
        path: '/a',
      },
      {
        meta: { hideInMenu: true, title: 'Hidden' },
        name: 'H',
        path: '/hidden',
      },
      {
        children: [{ name: 'T', path: '/t' }],
        meta: { hideChildrenInMenu: true, title: 'Redirect' },
        name: 'R',
        redirect: '/t',
        path: '/redirect',
      },
      {
        meta: { link: 'https://example.com', title: 'Link' },
        name: 'L',
        path: '/link',
      },
      { meta: { order: 1, title: 'First' }, name: 'First', path: '/first' },
    ] as unknown as RouteRecordRaw[];
    const router = {
      getRoutes: () => [{ name: 'A', path: '/real-a' }],
    } as never;

    const menus = generateMenus(routes, router);

    expect(menus.map((menu) => menu.name)).toEqual([
      'First',
      'A',
      'Redirect',
      'Link',
    ]);
    const menuA = menus.find((menu) => menu.name === 'A');
    expect(menuA?.path).toBe('/real-a');
    expect(menuA?.query).toEqual({ id: '1' });
    expect(menuA?.children?.[0]?.parents).toEqual(['/real-a']);
    expect(menuA?.children?.[0]?.parent).toBe('/real-a');

    const redirectMenu = menus.find((menu) => menu.name === 'Redirect');
    expect(redirectMenu?.path).toBe('/t');
    expect(redirectMenu?.children).toEqual([]);

    const linkMenu = menus.find((menu) => menu.name === 'Link');
    expect(linkMenu?.path).toBe('https://example.com');
  });
});

describe('generateRoutesByFrontend', () => {
  const roleARoute = {
    meta: { authority: ['role-a'], title: 'Admin' },
    path: '/admin',
  } as unknown as RouteRecordRaw;
  const roleBRoute = {
    meta: { authority: ['role-b'], title: 'Dev' },
    path: '/dev',
  } as unknown as RouteRecordRaw;
  const forbiddenRoute = {
    meta: {
      authority: ['role-b'],
      menuVisibleWithForbidden: true,
      title: 'Forbidden',
    },
    path: '/forbidden',
  } as unknown as RouteRecordRaw;
  const publicRoute = {
    meta: { title: 'Public' },
    path: '/public',
  } as unknown as RouteRecordRaw;
  const routes = [roleARoute, roleBRoute, forbiddenRoute, publicRoute];

  it('hasAuthority 按角色交集判断，支持可见但禁止访问的路由', () => {
    expect(hasAuthority(roleARoute, ['role-a'])).toBe(true);
    expect(hasAuthority(roleARoute, [])).toBe(false);
    expect(hasAuthority(roleBRoute, ['role-b'])).toBe(true);
    expect(hasAuthority(forbiddenRoute, [])).toBe(true);
    expect(hasAuthority(publicRoute, [])).toBe(true);
  });

  it('按角色过滤路由，并把可见但禁止访问的路由替换为 403 组件', async () => {
    const forbidden = page();
    const result = await generateRoutesByFrontend(
      routes,
      ['role-a'],
      forbidden,
    );

    const paths = result.map((route) => route.path);
    expect(paths).toContain('/admin');
    expect(paths).toContain('/public');
    expect(paths).toContain('/forbidden');
    expect(paths).not.toContain('/dev');
    expect(result.find((route) => route.path === '/forbidden')?.component).toBe(
      forbidden,
    );
  });
});

describe('generateRoutesByBackend', () => {
  it('按 layoutMap/pageMap 将字符串组件转换为组件，缺失时回退 NotFound', async () => {
    const layoutComponent = page();
    const pageComponent = page();
    const notFound = page();
    const menuRoutes: RouteRecordStringComponent[] = [
      {
        component: 'BasicLayout',
        meta: { title: 'Root' },
        name: 'Root',
        path: '/',
      },
      {
        component: 'demo/list',
        meta: { title: 'List' },
        name: 'DemoList',
        path: '/demo/list',
      },
      {
        component: 'demo/missing',
        meta: { title: 'Missing' },
        name: 'Missing',
        path: '/demo/missing',
      },
    ];

    const result = await generateRoutesByBackend({
      fetchMenuListAsync: async () => menuRoutes,
      layoutMap: {
        BasicLayout: layoutComponent,
        NotFoundComponent: notFound,
      } as unknown as ComponentRecordType,
      pageMap: {
        '/demo/list': pageComponent,
      } as unknown as ComponentRecordType,
      router: {} as never,
      routes: [],
    });

    expect(result[0]?.component).toBe(layoutComponent);
    expect(result[1]?.component).toBe(pageComponent);
    expect(result[2]?.component).toBe(notFound);
  });

  it('未提供 fetchMenuListAsync 时返回空路由', async () => {
    const result = await generateRoutesByBackend({
      router: {} as never,
      routes: [],
    });
    expect(result).toEqual([]);
  });
});

describe('generateAccessible', () => {
  it('keepAlive 路由在生成层用同名壳包裹组件，且不改写原组件对象', async () => {
    const innerKeep = { setup: () => () => null };
    const innerPlain = { setup: () => () => null };
    const routes: RouteRecordRaw[] = [];
    const router = {
      addRoute(routeOrParent: RouteRecordRaw | string, maybe?: RouteRecordRaw) {
        const route = (maybe ?? routeOrParent) as RouteRecordRaw;
        routes.push(route);
        return () => {
          const index = routes.indexOf(route);
          if (index >= 0) routes.splice(index, 1);
        };
      },
      getRoutes: () => routes,
    } as unknown as Router;

    const result = await generateAccessible({
      fetchMenuListAsync: async () => [
        {
          component: 'demo/keep',
          meta: { keepAlive: true, title: 'Keep' },
          name: 'KeepPage',
          path: '/keep',
        },
        {
          component: 'demo/plain',
          meta: { title: 'Plain' },
          name: 'PlainPage',
          path: '/plain',
        },
      ],
      pageMap: {
        '/demo/keep': innerKeep,
        '/demo/plain': innerPlain,
      } as unknown as ComponentRecordType,
      roles: [],
      router,
      routes: [],
    });

    const keepRoute = routes.find((route) => route.name === 'KeepPage');
    const plainRoute = routes.find((route) => route.name === 'PlainPage');
    expect((keepRoute?.component as { name?: string })?.name).toBe('KeepPage');
    expect((plainRoute?.component as { name?: string })?.name).toBeUndefined();
    expect((innerKeep as { name?: string }).name).toBeUndefined();
    expect(result.accessibleRoutes.map((route) => route.name)).toEqual([
      'KeepPage',
      'PlainPage',
    ]);

    removeGeneratedRoutes(router);
    expect(routes).toHaveLength(0);
  });
});

describe('mergeRouteModules', () => {
  it('合并模块默认导出，忽略无默认导出的模块', () => {
    const consoleError = vi
      .spyOn(console, 'error')
      .mockImplementation(() => {});
    expect(
      mergeRouteModules({
        a: { default: [{ path: '/a' }] },
        b: { default: [{ path: '/b' }] },
        c: {},
      }),
    ).toEqual([{ path: '/a' }, { path: '/b' }]);
    consoleError.mockRestore();
  });
});
