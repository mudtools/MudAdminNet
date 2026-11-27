import type { AppEventBus } from '@/utils/event-bus';

import type { Router } from 'vue-router';

import { mobileDeepLink } from '@/native/deep-link';
import { safeRedirect } from '@/utils/route';
import { App } from '@capacitor/app';
import { Capacitor } from '@capacitor/core';

export function openMobileDeepLink(
  router: Router,
  input?: null | string,
): void {
  const path = mobileDeepLink(input);
  if (!path) {
    void router.replace({ name: 'not-found' });
    return;
  }
  const destination = router.resolve(path);
  if (!destination.matched.length) {
    void router.replace({ name: 'not-found' });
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
