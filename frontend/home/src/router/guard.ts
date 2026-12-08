import type { Router, RouteRecordRaw } from 'vue-router';

import { BIZ_DOMAIN } from '@/config';
import { preferences } from '@/core/preferences';
import { accessRoutes, coreRouteNames } from '@/router/routes';
import { useAccessStore, useAuthStore } from '@/stores';
import { isSessionInvalidError } from '@mud/core';
import { LOGIN_PATH } from '@mud/foundation';

import { generateAccess } from './access';
import { resolveSafeRedirect } from './redirect';

function hasAuthorizedRoute(name: unknown, routes: RouteRecordRaw[]): boolean {
  return routes.some(
    (route) =>
      route.name === name ||
      (route.children ? hasAuthorizedRoute(name, route.children) : false),
  );
}

function createRouterGuard(router: Router) {
  router.beforeEach(async (to, from) => {
    const accessStore = useAccessStore();
    const authStore = useAuthStore();

    if (coreRouteNames.includes(to.name as string)) {
      if (to.name === 'Login') {
        if (accessStore.accessToken) {
          return resolveSafeRedirect(
            to.query.redirect,
            preferences.app.defaultHomePath,
          );
        }
        return true;
      }
      return true;
    }

    if (to.meta.domain && to.meta.domain !== BIZ_DOMAIN) {
      return { path: '/403', replace: true };
    }

    if (!accessStore.accessToken) {
      if (to.meta.ignoreAccess) {
        return true;
      }
      return {
        path: LOGIN_PATH,
        query:
          to.fullPath === preferences.app.defaultHomePath
            ? {}
            : { redirect: encodeURIComponent(to.fullPath) },
        replace: true,
      };
    }

    if (!accessStore.isAccessChecked) {
      try {
        const [, routeInfo] = await Promise.all([
          authStore.fetchUserInfo(),
          generateAccess({ router, routes: accessRoutes }),
        ]);
        accessStore.setAccessMenus(routeInfo.accessibleMenus);
        accessStore.setAccessRoutes(routeInfo.accessibleRoutes);
        accessStore.setIsAccessChecked(true);
      } catch (error) {
        // 先把「半成品」路由状态清干净，避免 token 还在、路由却残缺。
        accessStore.setAccessMenus([]);
        accessStore.setAccessRoutes([]);
        accessStore.setIsAccessChecked(false);

        if (isSessionInvalidError(error)) {
          // 只有明确的未登录 / 会话失效才清会话；否则下次导航还会拿过期令牌反复打接口。
          // i18n-ignore：日志按项目约定使用中文
          console.error('业务端登录会话已失效，清理本地会话。', error);
          await authStore.clearExpiredSession();
          return { path: LOGIN_PATH, replace: true };
        }

        // 网络抖动 / 后端重启 / 网关 5xx：令牌大概率仍然有效，不能清会话——
        // 历史缺陷是"任何失败都当会话失效"，开发期改一次页面就被登出一次。
        // i18n-ignore：日志按项目约定使用中文
        console.error(
          '业务端加载菜单与用户信息失败（网络或服务端异常），已保留登录状态。',
          error,
        );
        return {
          name: 'InternalError',
          query: { redirect: encodeURIComponent(to.fullPath) },
          replace: true,
        };
      }
      return {
        ...router.resolve(to.fullPath),
        replace: true,
      };
    }

    if (to.matched.some((route) => route.meta.businessAppId)) {
      // 只在「进入另一个业务应用」或「目标路由尚未授权」时重建：
      // generateAccessible 内部会先移除旧路由，每次导航都重建会让 keep-alive 失效并放大菜单请求。
      const targetAppId = to.matched.find((route) => route.meta.businessAppId)
        ?.meta.businessAppId;
      const fromAppId = from.matched.find((route) => route.meta.businessAppId)
        ?.meta.businessAppId;
      const resolved = router.resolve(to.fullPath);
      const authorized =
        Boolean(resolved.name) &&
        hasAuthorizedRoute(resolved.name, accessStore.accessRoutes);
      if (targetAppId === fromAppId && authorized) {
        return true;
      }
      try {
        const routeInfo = await generateAccess({
          router,
          routes: accessRoutes,
        });
        accessStore.setAccessMenus(routeInfo.accessibleMenus);
        accessStore.setAccessRoutes(routeInfo.accessibleRoutes);
        const next = router.resolve(to.fullPath);
        if (
          next.matched.some((route) => route.meta.businessAppId) &&
          hasAuthorizedRoute(next.name, routeInfo.accessibleRoutes)
        ) {
          return true;
        }
      } catch {
        return { path: '/403', replace: true };
      }
    }

    if (to.name === 'FallbackNotFound') {
      return true;
    }

    if (!hasAuthorizedRoute(to.name, accessStore.accessRoutes)) {
      return { path: '/403', replace: true };
    }

    return true;
  });
}

export { createRouterGuard };
