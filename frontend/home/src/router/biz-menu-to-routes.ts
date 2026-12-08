import type { BizMenu } from '@/api';
import type { RouteRecordStringComponent } from '@mud/shell/router';

import { BIZ_DOMAIN } from '@/config';

const DIRECTORY_COMPONENTS = new Set(['Layout', 'ParentView', 'RootMenu']);

/** 菜单 query 为 JSON 字符串，解析失败时忽略 */
export function parseMenuQuery(query?: null | string) {
  if (!query) {
    return undefined;
  }
  try {
    return JSON.parse(query) as Record<string, unknown>;
  } catch {
    // i18n-ignore：日志按项目约定使用中文
    console.error('菜单 query 不是合法 JSON', query);
    return undefined;
  }
}

/** 去掉路径首尾斜杠，避免拼接出 `//xxx` */
function trimSlashes(path?: string) {
  return (path ?? '').replace(/^\/+|\/+$/g, '');
}

/** 菜单路径 → 路由绝对路径（父级为空时补 `/`） */
function resolvePath(path: string | undefined, parentPath: string) {
  if (path?.startsWith('/')) {
    return path;
  }
  const segment = trimSlashes(path);
  const parent = trimSlashes(parentPath);
  return parent ? `/${parent}/${segment}` : `/${segment}`;
}

/**
 * 业务端菜单树（BizMenu）→ 通用路由描述（RouteRecordStringComponent）。
 *
 * 作用：让业务端也能复用 `@mud/shell/router` 的 `generateAccessible`，
 * 同时保留 domain / businessAppId / mobile / query 等业务元数据。
 */
export function bizMenuToRoutes(
  list: BizMenu[],
  parentPath = '',
): RouteRecordStringComponent[] {
  const result: RouteRecordStringComponent[] = [];

  for (const menu of list) {
    // 服务端 getRouters 只下发目录/菜单（不含按钮），这里只需做域双保险。
    if (menu.domain && menu.domain !== BIZ_DOMAIN) {
      continue;
    }

    // 一级菜单内部跳转：后端（SysMenuPresentation.BuildRouters）会把真实页面放到唯一子节点，
    // 外层 path 固定为 "/" 且 meta 为空。若原样下发，侧栏会把这个外层节点当目录渲染，
    // 标题退化成路由名——即菜单 ID（如 1761400000000000006），视觉上多出一层假目录。
    // 这里与管理端 `backMenuToVbenMenu` 的 RootMenu 处理保持一致：把子菜单提升为一级路由。
    const frameChild =
      menu.path === '/' && menu.children?.length === 1
        ? menu.children[0]
        : undefined;
    if (frameChild) {
      const childRoute = bizMenuToRoutes([frameChild], '')[0];
      if (!childRoute) {
        continue;
      }
      result.push({
        children: [{ ...childRoute, path: '' }],
        component: 'BasicLayout',
        meta: {
          // 侧栏只展示外层这一项，标题/图标取真实页面（子节点）的 meta
          ...childRoute.meta,
          hideChildrenInMenu: true,
        },
        name: menu.name || childRoute.name,
        path: `/${trimSlashes(frameChild.path)}`,
      });
      continue;
    }

    let path = resolvePath(menu.path, parentPath);

    const isDirectory =
      !menu.component || DIRECTORY_COMPONENTS.has(menu.component);

    // 内嵌页面：后端下发 InnerLink + meta.link，需要交给 IFrameView 渲染，
    // 且 path 必须是站内路径（否则 vue-router 会把 http:// 当成非法 path）。
    const isIframe = menu.component === 'InnerLink' && Boolean(menu.meta?.link);
    if (isIframe) {
      path = path
        .replaceAll(/^https?:\/\//g, '')
        .replaceAll('/#/', '')
        .replaceAll('#', '')
        .replaceAll(/[?&]/g, '');
    }

    const children = menu.children?.length
      ? bizMenuToRoutes(menu.children, path)
      : [];

    result.push({
      children: children.length > 0 ? children : undefined,
      component: isDirectory
        ? ''
        : isIframe
          ? 'IFrameView'
          : (menu.component ?? ''),
      meta: {
        activePath: menu.meta?.activeMenu,
        businessAppId: menu.businessAppId,
        domain: menu.domain ?? BIZ_DOMAIN,
        hideInMenu: menu.hidden,
        icon: menu.meta?.icon,
        iframeSrc: isIframe ? menu.meta?.link : undefined,
        keepAlive: !menu.meta?.noCache,
        mobile: menu.mobile,
        query: parseMenuQuery(menu.query),
        // 内置菜单键优先，自定义菜单回退中文展示名；下游统一用 $t 渲染
        title: menu.meta?.i18nKey || (menu.meta?.title ?? ''),
      },
      name: menu.name,
      path,
    });
  }

  return result;
}
