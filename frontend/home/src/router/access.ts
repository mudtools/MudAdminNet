import type { BizMenu } from '@/api';
import type { MenuRecordRaw } from '@mud/stores';

import type { Component } from 'vue';
import type { Router, RouteRecordRaw } from 'vue-router';

import { getRouters } from '@/api';
import { BIZ_DOMAIN } from '@/config';

const localPages = import.meta.glob('../views/**/*.vue') as Record<
  string,
  () => Promise<Component>
>;

const sharedPages: Record<string, () => Promise<Component>> = {
  'workflow/leave/index': async () =>
    (await import('@mud/workflow/views')).LeaveApplicationsView,
  'workflow/start/index': async () =>
    (await import('@mud/workflow/views')).LeaveStartView,
  'workflow/task/myDocument': async () =>
    (await import('@mud/workflow/views')).MyApplicationsView,
  'workflow/task/taskCopyList': async () =>
    (await import('@mud/workflow/views')).TaskCopyView,
  'workflow/task/taskFinish': async () =>
    (await import('@mud/workflow/views')).TaskFinishedView,
  'workflow/task/taskWaiting': async () =>
    (await import('@mud/workflow/views')).TaskWaitingView,
};

const routeRemovers: Array<() => void> = [];

function parseQuery(query?: null | string) {
  if (!query) {
    return undefined;
  }
  try {
    return JSON.parse(query) as Record<string, unknown>;
  } catch {
    console.error('菜单 query 不是合法 JSON', query);
    return undefined;
  }
}

function resolvePage(component: null | string | undefined) {
  if (!component) {
    return undefined;
  }
  const sharedPage = sharedPages[component];
  if (sharedPage) {
    return sharedPage;
  }
  const page = localPages[`../views/${component}.vue`];
  if (page) {
    return page;
  }
  console.error(`业务端未注册菜单组件：${component}`);
  return localPages['../views/_core/fallback/not-found.vue'];
}

function toMenu(menu: BizMenu, parentPath = ''): MenuRecordRaw | null {
  if (menu.menuType === 'F' || (menu.domain && menu.domain !== BIZ_DOMAIN)) {
    return null;
  }
  const path = [
    parentPath.replace(/^\/+|\/+$/g, ''),
    menu.path.replace(/^\/+|\/+$/g, ''),
  ]
    .filter(Boolean)
    .join('/');
  const children = (menu.children ?? [])
    .map((child) => toMenu(child, `/${path}`))
    .filter((child): child is MenuRecordRaw => child !== null);
  return {
    children: children.length > 0 ? children : undefined,
    icon: menu.meta?.icon,
    name: menu.meta?.title ?? menu.menuName,
    path: `/${path}`,
    query: parseQuery(menu.query),
    show: !menu.hidden,
  };
}

function toRoute(menu: BizMenu, parentPath = ''): null | RouteRecordRaw {
  if (menu.menuType === 'F' || (menu.domain && menu.domain !== BIZ_DOMAIN)) {
    return null;
  }
  const segment = menu.path.replace(/^\/+|\/+$/g, '');
  const path = parentPath ? `${parentPath}/${segment}` : `/${segment}`;
  const children = (menu.children ?? [])
    .map((child) => toRoute(child, path))
    .filter((child): child is RouteRecordRaw => child !== null);
  const isDirectory = ['Layout', 'ParentView', 'RootMenu'].includes(
    menu.component ?? '',
  );
  const meta: RouteRecordRaw['meta'] = {
    activePath: menu.meta?.activeMenu,
    businessAppId: menu.businessAppId,
    domain: menu.domain ?? BIZ_DOMAIN,
    hideInMenu: menu.hidden,
    icon: menu.meta?.icon,
    keepAlive: !menu.meta?.noCache,
    mobile: menu.mobile,
    query: parseQuery(menu.query),
    title: menu.meta?.title ?? menu.menuName,
  };
  if (isDirectory) {
    return children.length > 0
      ? { children, meta, name: menu.name, path }
      : null;
  }
  return {
    children: children.length > 0 ? children : undefined,
    component:
      resolvePage(menu.component) ??
      (() => import('@/views/_core/fallback/not-found.vue')),
    meta,
    name: menu.name,
    path,
  };
}

function removeGeneratedRoutes() {
  routeRemovers.splice(0).forEach((remove) => remove());
}

async function generateAccess({
  router,
  routes,
}: {
  router: Router;
  routes: RouteRecordRaw[];
}) {
  removeGeneratedRoutes();
  const menuList = await getRouters();
  const accessibleMenus: MenuRecordRaw[] = [
    {
      icon: 'lucide:layout-dashboard',
      name: '工作台',
      path: '/dashboard',
    },
  ];
  const accessibleRoutes: RouteRecordRaw[] = [];

  for (const route of routes) {
    routeRemovers.push(router.addRoute('Root', route));
    accessibleRoutes.push(route);
  }

  for (const menu of menuList) {
    if (menu.domain !== BIZ_DOMAIN) {
      continue;
    }
    const route = toRoute(menu);
    const accessibleMenu = toMenu(menu);
    if (route) {
      routeRemovers.push(router.addRoute('Root', route));
      accessibleRoutes.push(route);
    }
    if (accessibleMenu) {
      accessibleMenus.push(accessibleMenu);
    }
  }

  return { accessibleMenus, accessibleRoutes };
}

export { generateAccess, removeGeneratedRoutes };
