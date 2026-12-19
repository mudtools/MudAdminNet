import type { Router } from 'vue-router';

import { showToast } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';
import { resolveAppDeepLink } from '@/utils/route';
import { App } from '@capacitor/app';
import { Capacitor } from '@capacitor/core';

/** 首页两次返回键的间隔窗口 */
const BACK_EXIT_WINDOW = 2000;

export function openMobileDeepLink(
  router: Router,
  input?: null | string,
): void {
  const path = resolveAppDeepLink(input);
  if (!path) {
    showToast(t('pages.app.runtime.deepLink.unsupported'));
    return;
  }
  const destination = router.resolve(path);
  if (!destination.matched.length) {
    showToast(t('pages.app.runtime.deepLink.unsupported'));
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
    showToast(t('pages.app.runtime.lifecycle.exitConfirm'));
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
