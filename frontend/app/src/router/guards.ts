import type { NetworkMonitor } from '@/composables/network';
import type { SessionController } from '@/session/controller';

import type { Router } from 'vue-router';

import { safeRedirect } from '@/utils/route';

export { safeRedirect } from '@/utils/route';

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
    if (!session.authenticated) {
      return {
        name: 'login',
        query: { redirect: safeRedirect(to.fullPath) },
      };
    }
    if (session.loginExpired) {
      return {
        name: 'session-expired',
        query: { redirect: safeRedirect(to.fullPath) },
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
            ? { message: '初始化失败，请重试。' }
            : { redirect: safeRedirect(to.fullPath) },
        };
      }
    }
    return true;
  });
  return removeGuard;
}
