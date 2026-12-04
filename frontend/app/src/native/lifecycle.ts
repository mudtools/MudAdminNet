import type { AppEventBus } from '@/utils/event-bus';

import type { Router } from 'vue-router';

import { showToast } from '@/adapters/mobile-ui';
import { mobileDeepLink } from '@/native/deep-link';
import { safeRedirect } from '@/utils/route';
import { App } from '@capacitor/app';
import { Capacitor } from '@capacitor/core';

/** 深链打不开时的统一提示：不顶掉当前页，用户仍停留在原页面 */
const UNSUPPORTED_DEEP_LINK = '该链接在当前端不可打开，请从工作台进入。';

export function openMobileDeepLink(
  router: Router,
  input?: null | string,
): void {
  const path = mobileDeepLink(input);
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

export function installNativeLifecycle(router: Router, eventBus: AppEventBus) {
  if (!Capacitor.isNativePlatform()) return async () => undefined;

  const open = (input?: null | string) => openMobileDeepLink(router, input);
  const state = App.addListener('appStateChange', (status) => {
    if (status.isActive) eventBus.emit('app:resume', undefined);
  });
  const url = App.addListener('appUrlOpen', (event) => open(event.url));
  const back = App.addListener('backButton', () => {
    if (router.currentRoute.value.name === 'home') return;
    if (window.history.length > 1) void router.back();
    else void router.replace({ name: 'home' });
  });
  void App.getLaunchUrl()
    .then((launch) => {
      if (launch?.url) open(launch.url);
    })
    .catch(() => undefined);

  return async () => {
    const handles = await Promise.all([state, url, back]);
    await Promise.all(handles.map((handle) => handle.remove()));
  };
}

export function nativeRedirect(input?: null | string) {
  return safeRedirect(mobileDeepLink(input));
}
