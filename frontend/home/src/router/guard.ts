import type { Router } from 'vue-router';

import { BIZ_DOMAIN } from '@/config';
import { preferences } from '@/core/preferences';
import { accessRoutes, coreRouteNames } from '@/router/routes';
import { useAccessStore, useAuthStore } from '@/stores';
import { LOGIN_PATH } from '@mud/foundation';

import { generateAccess } from './access';

function createRouterGuard(router: Router) {
  router.beforeEach(async (to) => {
    const accessStore = useAccessStore();
    const authStore = useAuthStore();

    if (coreRouteNames.includes(to.name as string)) {
      if (to.name === 'Login') {
        if (accessStore.accessToken) {
          return preferences.app.defaultHomePath;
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
      const [, routeInfo] = await Promise.all([
        authStore.fetchUserInfo(),
        generateAccess({ router, routes: accessRoutes }),
      ]);
      accessStore.setAccessMenus(routeInfo.accessibleMenus);
      accessStore.setAccessRoutes(routeInfo.accessibleRoutes);
      accessStore.setIsAccessChecked(true);
      return {
        ...router.resolve(to.fullPath),
        replace: true,
      };
    }

    return true;
  });
}

export { createRouterGuard };
