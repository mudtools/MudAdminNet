import { createApp } from 'vue';

import { showToast } from '@/adapters/mobile-ui';
import { createMobileApi } from '@/api/client';
import App from '@/App.vue';
import { createNetworkMonitor } from '@/composables/network';
import { resolveAppConfig } from '@/config';
import { createPushTokenPayload, getDeviceDescriptor } from '@/native/device';
import { installNativeLifecycle, openMobileDeepLink } from '@/native/lifecycle';
import { registerNativePush } from '@/native/push';
import { createAppProviders } from '@/providers';
import { router } from '@/router';
import { installRouterGuards } from '@/router/guards';
import {
  createBrowserStorage,
  createMobileRuntime,
  loadRuntimeMessages,
} from '@/runtime';
import { createMobileProjectionResolver } from '@/services/mobile-projection';
import { createPushSync } from '@/services/push-sync';
import { createRuntimeProjectionGateway } from '@/services/runtime-gateway';
import { createSessionController } from '@/session/controller';
import { createAppEventBus } from '@/utils/event-bus';
import { safeRedirect } from '@/utils/route';
import { App as CapacitorApp } from '@capacitor/app';
import { Capacitor } from '@capacitor/core';
import { Network } from '@capacitor/network';
import { createPlatformErrorHandler } from '@mud/core';
import { brandTokens } from '@mud/styles/theme';
import { createPinia } from 'pinia';

import '@mud/styles/tokens.css';
import '@mud/styles/mobile.css';
import 'vant/lib/index.css';

document
  .querySelector('meta[name="theme-color"]')
  ?.setAttribute('content', brandTokens.primary);

const config = (() => {
  try {
    return resolveAppConfig(import.meta.env, import.meta.env.MODE);
  } catch (error) {
    // 顶层 throw 只会留下白屏；先渲染可读错误页，再继续抛出便于日志定位
    const root = document.querySelector('#app');
    if (root) {
      root.innerHTML = '';
      const box = document.createElement('div');
      box.style.cssText =
        'padding:48px 24px;font-family:system-ui,sans-serif;line-height:1.6;color:#333';
      const title = document.createElement('h1');
      title.textContent = '应用启动失败';
      title.style.cssText = 'font-size:18px;margin:0 0 12px';
      const detail = document.createElement('p');
      detail.textContent =
        error instanceof Error ? error.message : String(error);
      detail.style.cssText = 'font-size:14px;color:#c0392b;margin:0';
      box.append(title, detail);
      root.append(box);
    }
    throw error;
  }
})();
const storage = createBrowserStorage(config.namespace);
const runtime = createMobileRuntime(config, storage);
const pinia = createPinia();
const eventBus = createAppEventBus();
const native = Capacitor.isNativePlatform();
const network = createNetworkMonitor({
  eventBus,
  source: native ? 'native' : 'h5',
  ...(native
    ? {
        native: {
          getStatus: () => Network.getStatus(),
          addListener: (listener: (status: { connected: boolean }) => void) =>
            Network.addListener('networkStatusChange', listener).then(
              (handle) => () => handle.remove(),
            ),
        },
      }
    : {}),
});
const api = createMobileApi(runtime.http);
let nativePush: Awaited<ReturnType<typeof registerNativePush>> | undefined;
let nativePushQueue = Promise.resolve();
let destroyed = false;
let pushTokenReportsEnabled = true;
let appStateHandle: undefined | { remove: () => Promise<void> | void };

async function disposeNativePush() {
  const current = nativePush;
  nativePush = undefined;
  await current?.destroy();
}

function notifyNativePush(notice: { message: string; type?: 'fail' | 'text' }) {
  showToast({ message: notice.message, type: notice.type ?? 'text' });
}

async function reportDevicePushToken(pushToken: string) {
  const value = pushToken.trim();
  if (!value || !pushTokenReportsEnabled || destroyed) return;
  const descriptor = await getDeviceDescriptor(
    session.deviceId,
    config.clientVersion,
  );
  const payload = createPushTokenPayload(descriptor, value);
  if (!payload) return;
  await api.registerPushToken(payload);
}

async function cleanupNativePush() {
  pushTokenReportsEnabled = false;
  try {
    await pushSync.waitForPushTokenReport();
    const pushToken = pushSync.getPushToken();
    if (!pushToken) return;
    const descriptor = await getDeviceDescriptor(
      session.deviceId,
      config.clientVersion,
    );
    const payload = createPushTokenPayload(descriptor, pushToken);
    if (payload) await api.unregisterPushToken(payload);
  } finally {
    await disposeNativePush();
  }
}

function syncNativePush(enabled: boolean) {
  nativePushQueue = nativePushQueue
    .then(async () => {
      if (!native || destroyed) return;
      if (!enabled) {
        await disposeNativePush();
        return;
      }
      if (!nativePush) {
        nativePush = await registerNativePush({
          eventBus,
          notify: notifyNativePush,
        });
      }
    })
    .catch(() => {
      notifyNativePush({
        message: '原生推送初始化失败，请在“我的”页面重试；站内信仍可使用。',
        type: 'fail',
      });
    });
}

const session = createSessionController({
  api,
  beforeLogout: cleanupNativePush,
  eventBus,
  namespace: config.namespace,
  pinia,
  router,
  runtime,
  storage,
});
const gateway = createRuntimeProjectionGateway(api, runtime.http);
const projection = createMobileProjectionResolver(gateway);

// 平台级错误码（维护 / 会话撤销 / 版本过低 / 域不匹配 / 入口无权限）：
// 映射只在 @mud/core 维护；本端只提供「解绑推送 + 清会话 + 跳转」的具体动作
runtime.setPlatformErrorHandler?.(
  createPlatformErrorHandler({
    forbidden: () => {
      void router.replace({ name: 'forbidden' });
    },
    notify: (message) => showToast({ message, type: 'fail' }),
    signOut: async (notice) => {
      await cleanupNativePush();
      session.expireSession();
      await router.replace({
        name: notice === 'expired' ? 'session-expired' : 'login',
        query: notice === 'expired' ? {} : { notice },
      });
    },
  }),
);

runtime.setUnauthorizedHandler(async () => {
  // access token 过期先尝试 refresh（服务端一次性轮换）；成功后重载当前页面重放数据请求。
  if (await session.refresh()) {
    window.location.reload();
    return;
  }
  // 过期时 access token 仍可被服务端识别，先解绑推送令牌再清本地会话。
  await cleanupNativePush();
  session.expireSession();
  void router.replace({
    name: 'session-expired',
    query: { redirect: safeRedirect(router.currentRoute.value.fullPath) },
  });
});

const pushSync = createPushSync({
  eventBus,
  isOnline: () => network.online,
  notify: notifyNativePush,
  onExpire: async () => {
    await cleanupNativePush();
    session.expireSession();
    void router.replace({
      name: 'session-expired',
      query: { redirect: safeRedirect(router.currentRoute.value.fullPath) },
    });
  },
  onKicked: () => {
    showToast('当前连接已被其他设备替换，已停止本端实时推送；站内信仍可使用。');
  },
  reportPushToken: reportDevicePushToken,
  runtime,
});

const app = createApp(App);
app.use(pinia);
app.use(router);
const providers = createAppProviders({
  api,
  eventBus,
  network,
  projection,
  runtime,
  session,
});
for (const key of Object.getOwnPropertySymbols(providers)) {
  app.provide(key, Reflect.get(providers, key));
}

const removeGuard = installRouterGuards(router, session, network);
const removeLifecycle = installNativeLifecycle(router, eventBus);
const removePushAction = eventBus.on('push:action', (input) => {
  if (input) openMobileDeepLink(router, input);
});
const removePushRetry = eventBus.on('push:retry', () => {
  if (nativePush) void nativePush.retry();
  else void syncNativePush(true);
  void pushSync.retryPushToken();
});
const removeNativeSession = eventBus.on('session:changed', (enabled) => {
  if (enabled) pushTokenReportsEnabled = true;
  syncNativePush(enabled);
});

function stopLocalConnections() {
  pushSync.stop();
  runtime.sse.stopListening();
}

/**
 * 回到前台后的实时通道恢复。
 *
 * 移动端被系统挂起时 SSE 会被静默断开（浏览器不会触发 error），用户回到前台
 * 看到的还是「已连接」的假象；这里统一重连并重拉未读，避免必须手动刷新。
 */
function resumeRealtime() {
  if (destroyed || !session.authenticated || !network.online) return;
  pushSync.start();
  void pushSync.retryPushToken();
  eventBus.emit('messages:changed', undefined);
}

function handleVisibilityChange() {
  if (document.visibilityState === 'visible') resumeRealtime();
}

async function destroy() {
  if (destroyed) return;
  destroyed = true;
  pushTokenReportsEnabled = false;
  window.removeEventListener('pagehide', stopLocalConnections);
  document.removeEventListener('visibilitychange', handleVisibilityChange);
  await appStateHandle?.remove();
  appStateHandle = undefined;
  removeGuard();
  removePushAction();
  removePushRetry();
  removeNativeSession();
  await removeLifecycle();
  await nativePushQueue;
  await disposeNativePush();
  pushSync.destroy();
  await network.stop();
  runtime.destroy();
  app.unmount();
}

async function start() {
  // 共享语言包需在挂载前就位：runtime 的 translate 是同步查表
  await loadRuntimeMessages();
  await network.start();
  window.addEventListener('pagehide', stopLocalConnections);
  document.addEventListener('visibilitychange', handleVisibilityChange);
  if (native) {
    appStateHandle = await CapacitorApp.addListener(
      'appStateChange',
      ({ isActive }) => {
        if (isActive) resumeRealtime();
      },
    );
  }
  if (session.authenticated) pushSync.start();
  syncNativePush(session.authenticated);
  await router.isReady();
  app.mount('#app');
  if (import.meta.hot) import.meta.hot.dispose(() => void destroy());
}

void start().catch(() => {
  showToast('移动应用启动失败，请检查网络后重试。');
});
