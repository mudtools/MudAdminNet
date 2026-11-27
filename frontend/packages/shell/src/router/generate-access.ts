import type { Component, DefineComponent } from 'vue';
import type { Router, RouteRecordRaw } from 'vue-router';

import type { GenerateMenuAndRoutesOptions } from './types';

import { defineComponent, h } from 'vue';

import { isFunction, isString, mapTree } from '@mud/foundation';
import { cloneDeep } from 'lodash-es';

import { generateMenus } from './generate-menus';
import { generateRoutesByBackend } from './generate-routes-backend';
import { generateRoutesByFrontend } from './generate-routes-frontend';

/**
 * 把对象参数拼接到 URL 上。
 * eg: setObjToUrlParams('/a', { x: 1 }) => '/a?x=1'
 */
function setObjToUrlParams(baseUrl: string, obj: Record<string, any>): string {
  let parameters = '';
  for (const key in obj) {
    parameters += `${key}=${encodeURIComponent(obj[key])}&`;
  }
  parameters = parameters.replace(/&$/, '');
  return /\?$/.test(baseUrl)
    ? baseUrl + parameters
    : baseUrl.replace(/\/?$/, '?') + parameters;
}

const routeRemovers = new WeakMap<Router, Array<() => void>>();

/** 移除当前账号上一次生成的动态路由。 */
export function removeGeneratedRoutes(router: Router) {
  routeRemovers
    .get(router)
    ?.splice(0)
    .forEach((remove) => remove());
}

async function generateAccessible(options: GenerateMenuAndRoutesOptions) {
  const { router } = options;

  options.routes = cloneDeep(options.routes);

  // 每次生成前移除旧账号的动态路由，避免切换账号后访问残留地址。
  removeGeneratedRoutes(router);

  // 生成路由
  const accessibleRoutes = await generateRoutes(options);

  const root = router
    .getRoutes()
    .find((item) => item.name === 'Root' && item.path === '/');
  const removers = routeRemovers.get(router) ?? [];
  routeRemovers.set(router, removers);

  // 动态添加到router实例内
  accessibleRoutes.forEach((route) => {
    /**
     * 外链不应该被添加到路由 由menu处理
     */
    if (/^https?:\/\//.test(route.path)) {
      return;
    }
    if (root && !route.meta?.noBasicLayout) {
      // 为了兼容之前的版本用法，如果包含子路由，则将component移除，以免出现多层BasicLayout
      // 如果你的项目已经跟进了本次修改，移除了所有自定义菜单首级的BasicLayout，可以将这段if代码删除
      // TODO: 这里后期需要follow更新
      if (route.children && route.children.length > 0) {
        delete route.component;
      }
      const remove = router.addRoute('Root', route);
      if (remove) {
        removers.push(remove);
      }
    } else {
      const remove = router.addRoute(route);
      if (remove) {
        removers.push(remove);
      }
    }
  });

  // 生成菜单
  const accessibleMenus = generateMenus(accessibleRoutes, options.router);

  return { accessibleMenus, accessibleRoutes };
}

/**
 * Generate routes
 * @param options
 */
async function generateRoutes(options: GenerateMenuAndRoutesOptions) {
  const { forbiddenComponent, roles, routes } = options;

  const [frontendResultRoutes, backendResultRoutes] = await Promise.all([
    generateRoutesByFrontend(routes, roles || [], forbiddenComponent),
    generateRoutesByBackend(options),
  ]);
  let resultRoutes = mergeRoutesByName(
    backendResultRoutes,
    frontendResultRoutes,
  );

  /**
   * 调整路由树，做以下处理：
   * 1. 对未添加redirect的路由添加redirect
   * 2. 将懒加载的组件名称修改为当前路由的名称（如果启用了keep-alive的话）
   */
  resultRoutes = mapTree(resultRoutes, (route) => {
    // 重新包装component，使用与路由名称相同的name以支持keep-alive的条件缓存。
    if (
      route.meta?.keepAlive &&
      isFunction(route.component) &&
      route.name &&
      isString(route.name)
    ) {
      const originalComponent = route.component as () => Promise<{
        default: Component | DefineComponent;
      }>;
      route.component = async () => {
        const component = await originalComponent();
        if (!component.default) {
          return component;
        }
        return defineComponent({
          name: route.name as string,
          setup(props, { attrs, slots }) {
            return () => h(component.default, { ...props, ...attrs }, slots);
          },
        });
      };
    }

    // 如果有redirect或者没有子路由，则直接返回
    if (route.redirect || !route.children || route.children.length === 0) {
      return route;
    }
    const firstChild = route.children[0];

    // 如果子路由不是以/开头，则直接返回,这种情况需要计算全部父级的path才能得出正确的path，这里不做处理
    if (!firstChild?.path || !firstChild.path.startsWith('/')) {
      return route;
    }

    // 第一个路由如果有query参数 需要加上参数
    const fistChildQuery = route.children[0]?.meta?.query;
    // 根目录菜单固定只有一个children 且path为/ 不需要添加redirect
    route.redirect =
      fistChildQuery && route.children.length !== 1 && route.path !== '/'
        ? setObjToUrlParams(firstChild.path, fistChildQuery)
        : firstChild.path;

    return route;
  });

  return resultRoutes;
}

/**
 * 根据 name 合并前后端路由
 * @param baseRoutes 后端路由
 * @param extraRoutes 前端路由
 */
function mergeRoutesByName(
  baseRoutes: RouteRecordRaw[],
  extraRoutes: RouteRecordRaw[],
): RouteRecordRaw[] {
  const result: RouteRecordRaw[] = [];
  const routeMap = new Map<string, RouteRecordRaw>();

  for (const route of baseRoutes) {
    const clone = { ...route } as RouteRecordRaw;
    result.push(clone);
    if (clone.name && isString(clone.name)) {
      routeMap.set(clone.name as string, clone);
    }
  }

  for (const route of extraRoutes) {
    if (
      route.name &&
      isString(route.name) &&
      routeMap.has(route.name as string)
    ) {
      const existing = routeMap.get(route.name as string);
      if (!existing) {
        continue;
      }
      const existingChildren = existing.children ?? [];
      const routeChildren = route.children ?? [];

      const merged = {
        ...route,
        ...existing, // keep backend as base
        meta: {
          ...route.meta,
          ...existing.meta, // backend meta wins on conflicts
        },
      } as RouteRecordRaw;

      if (existingChildren.length > 0 || routeChildren.length > 0) {
        merged.children = mergeRoutesByName(existingChildren, routeChildren);
      }

      Object.assign(existing, merged);
    } else {
      const clone = { ...route } as RouteRecordRaw;
      result.push(clone);
      if (clone.name && isString(clone.name)) {
        routeMap.set(clone.name as string, clone);
      }
    }
  }

  return result;
}

export { generateAccessible, setObjToUrlParams };
