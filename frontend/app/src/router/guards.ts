import type { NetworkMonitor } from '@/composables/network';
import type { SessionController } from '@/session/controller';

import type { Router } from 'vue-router';

import { $t as t } from '@/locales';
import { resolveAppRedirect, safeRedirect } from '@/utils/route';

const publicNames = new Set([
  'app-error',
  'forbidden',
  'login',
  'not-found',
  'offline',
  'session-expired',
]);

export function installRouterGuards(
  router: Router,
  session: SessionController,
  network: NetworkMonitor,
) {
  const removeGuard = router.beforeEach(async (to) => {
    if (publicNames.has(String(to.name))) {
      if (to.name === 'login' && session.authenticated) {
        return { name: 'home' };
      }
      return true;
    }
    const redirect = resolveAppRedirect(to.fullPath, '/', router);
    if (!session.authenticated) {
      return {
        name: 'login',
        query: { redirect: safeRedirect(to.fullPath) },
      };
    }
    if (session.loginExpired) {
      return {
        name: 'session-expired',
        query: { redirect },
      };
    }
    if (!session.bootstrapped) {
      try {
        if (!(await session.bootstrap())) {
          return {
            name: 'login',
            query: { redirect: safeRedirect(to.fullPath) },
          };
        }
      } catch {
        return {
          name: network.online ? 'app-error' : 'offline',
          query: network.online
            ? { message: t('pages.app.errors.initFailed'), redirect }
            : { redirect },
        };
      }
    }
    // 菜单驱动页面按后端权限码校验：改 hash 或点推送深链都不能越权直达。
    // 四个 Tab 页与公开页不声明 permission，因此不会被这里拦下。
    const permission = to.meta.permission;
    if (typeof permission === 'string' && !session.hasPermission(permission)) {
      return { name: 'forbidden' };
    }
    return true;
  });
  return removeGuard;
}
