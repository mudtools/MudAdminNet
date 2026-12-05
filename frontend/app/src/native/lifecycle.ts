import type { Router } from 'vue-router';

import { showToast } from '@/adapters/mobile-ui';
import { resolveAppDeepLink } from '@/utils/route';
import { App } from '@capacitor/app';
import { Capacitor } from '@capacitor/core';

/** 深链打不开时的统一提示：不顶掉当前页，用户仍停留在原页面 */
const UNSUPPORTED_DEEP_LINK = '该链接在当前端不可打开，请从工作台进入。';
/** 首页两次返回键的间隔窗口 */
const BACK_EXIT_WINDOW = 2000;

export function openMobileDeepLink(
  router: Router,
  input?: null | string,
): void {
  const path = resolveAppDeepLink(input);
  if (!path) {
    showToast(UNSUPPORTED_DEEP_LINK);
    return;
  }
  const destination = router.resolve(path);
  if (!destination.matched.length) {
    showToast(UNSUPPORTED_DEEP_LINK);
    return;
  }
  void router.push(path);
}

export function installNativeLifecycle(router: Router) {
  if (!Capacitor.isNativePlatform()) return async () => undefined;

  const open = (input?: null | string) => openMobileDeepLink(router, input);
  let lastBackAt = 0;
  const url = App.addListener('appUrlOpen', (event) => open(event.url));
  const back = App.addListener('backButton', () => {
    if (router.currentRoute.value.name !== 'home') {
      if (window.history.length > 1) void router.back();
      else void router.replace({ name: 'home' });
      return;
    }
    // 首页再按一次才退出：单次返回直接杀进程会让用户以为应用闪退
    if (Date.now() - lastBackAt < BACK_EXIT_WINDOW) {
      void App.exitApp();
      return;
    }
    lastBackAt = Date.now();
    showToast('再按一次退出应用');
  });
  void App.getLaunchUrl()
    .then((launch) => {
      if (launch?.url) open(launch.url);
    })
    .catch(() => undefined);

  return async () => {
    const handles = await Promise.all([url, back]);
    await Promise.all(handles.map((handle) => handle.remove()));
  };
}
