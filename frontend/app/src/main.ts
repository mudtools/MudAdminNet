import { createApp } from 'vue';

import { showToast } from '@/adapters/mobile-ui';
import { createMobileApi } from '@/api/client';
import App from '@/App.vue';
import { createNetworkMonitor } from '@/composables/network';
import { destroyAppLocale, initAppLocale } from '@/composables/use-locale';
import {
  destroyAppTheme,
  initAppTheme,
  refreshTheme,
} from '@/composables/use-theme';
import { resolveAppConfig } from '@/config';
import { setupI18n, $t as t } from '@/locales';
import { createPushTokenPayload, getDeviceDescriptor } from '@/native/device';
import { installNativeLifecycle, openMobileDeepLink } from '@/native/lifecycle';
import { registerNativePush } from '@/native/push';
import { createAppProviders } from '@/providers';
import { router } from '@/router';
import { installRouterGuards } from '@/router/guards';
import { createBrowserStorage, createMobileRuntime } from '@/runtime';
import { createMobileProjectionResolver } from '@/services/mobile-projection';
import { createPushSync } from '@/services/push-sync';
import { createRuntimeProjectionGateway } from '@/services/runtime-gateway';
import { createSessionController } from '@/session/controller';
import { fetchDictVersion } from '@/utils/dict';
import { createAppErrorReporter, isChunkLoadError } from '@/utils/errors';
import { createAppEventBus } from '@/utils/event-bus';
import { resolveAppRedirect } from '@/utils/route';
import { App as CapacitorApp } from '@capacitor/app';
import { Capacitor } from '@capacitor/core';
import { Network } from '@capacitor/network';
import { createPlatformErrorHandler } from '@mud/core';
import { startDictVersionSync, useDictStore } from '@mud/stores';
import { createPinia } from 'pinia';

import '@mud/styles/tokens.css';
import '@mud/styles/mobile.css';
import 'vant/lib/index.css';

/** 推送解绑（等待在途上报 + 注销令牌 + 移除监听）的硬上限：会话清理不能被它卡住。 */
const PUSH_CLEANUP_TIMEOUT = 3000;
/** 401 后允许的「刷新令牌 + 重载重放」次数上限：超过即落会话过期页，杜绝无限重载。 */
const REFRESH_RETRY_LIMIT = 2;
/** 前台恢复信号的合并窗口：visibilitychange 与原生 appStateChange 常常同时到达。 */
const RESUME_THROTTLE = 1500;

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
        'padding:var(--mud-space-8) var(--mud-space-6);font-family:system-ui,sans-serif;line-height:var(--mud-line-height-relaxed);color:var(--mud-color-text);background:var(--mud-color-background)';
      const title = document.createElement('h1');
      // i18n-ignore 启动期失败页，此时语言包尚未加载
      title.textContent = '应用启动失败';
      title.style.cssText =
        'font-size:var(--mud-font-size-xl);margin:0 0 var(--mud-space-3)';
      const detail = document.createElement('p');
      detail.textContent =
        error instanceof Error ? error.message : String(error);
      detail.style.cssText =
        'font-size:var(--mud-font-size-md);color:var(--mud-color-danger-text);margin:0';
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
const reportAppError = createAppErrorReporter(eventBus);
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
let lastResumeAt = 0;

const refreshAttemptKey = `${config.namespace}:refresh-attempts`;

function readRefreshAttempts() {
  try {
    const value = Number(window.sessionStorage.getItem(refreshAttemptKey));
    return Number.isFinite(value) && value > 0 ? value : 0;
  } catch {
    return 0;
  }
}

function writeRefreshAttempts(value: number) {
  try {
    window.sessionStorage.setItem(refreshAttemptKey, String(value));
  } catch {
    // 存储不可用时退化为「本次进程内不再重试」，仍然不会无限重载。
  }
}

function withTimeout(task: Promise<unknown>, timeout: number) {
  let timer: ReturnType<typeof setTimeout> | undefined;
  const guard = new Promise((resolve) => {
    timer = setTimeout(resolve, timeout);
  });
  return Promise.race([task, guard]).finally(() => {
    if (timer !== undefined) clearTimeout(timer);
  });
}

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

/**
 * 解绑本机推送。
 *
 * 任何一步失败或超时都不得阻断本地会话清理：本地先清干净，注销在后台继续完成。
 */
async function cleanupNativePush() {
  pushTokenReportsEnabled = false;
  try {
    await withTimeout(
      (async () => {
        await pushSync.waitForPushTokenReport();
        const pushToken = pushSync.getPushToken();
        if (!pushToken) return;
        const descriptor = await getDeviceDescriptor(
          session.deviceId,
          config.clientVersion,
        );
        const payload = createPushTokenPayload(descriptor, pushToken);
        if (payload) await api.unregisterPushToken(payload);
      })(),
      PUSH_CLEANUP_TIMEOUT,
    );
  } catch {
    // 解绑失败只意味着本机可能继续收到推送，不影响「本端已登出」这一事实。
  } finally {
    void disposeNativePush();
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
        message: t('pages.app.runtime.push.initializationFailed'),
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

/** 会话失效的唯一出口：解绑推送 → 清本地会话 → 落会话过期页（保留可返回的来源页）。 */
async function expireToSessionPage() {
  await cleanupNativePush();
  session.expireSession();
  void router.replace({
    name: 'session-expired',
    query: {
      redirect: resolveAppRedirect(
        router.currentRoute.value.fullPath,
        '/',
        router,
      ),
    },
  });
}

// 平台级错误码（维护 / 会话撤销 / 版本过低 / 域不匹配 / 入口无权限）：
// 映射只在 @mud/core 维护；本端只提供「解绑推送 + 清会话 + 跳转」的具体动作
runtime.setPlatformErrorHandler?.(
  createPlatformErrorHandler({
    forbidden: async () => {
      // 域不匹配：继续持有会话只会不断拿到同一个错误，按会话失效处理后再落 403。
      await cleanupNativePush();
      session.expireSession();
      await router.replace({ name: 'forbidden' });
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
  // 次数跨重载累计（sessionStorage），超过上限说明刷新链路本身有问题，直接落会话过期页。
  const attempts = readRefreshAttempts();
  if (attempts < REFRESH_RETRY_LIMIT && (await session.refresh())) {
    writeRefreshAttempts(attempts + 1);
    window.location.reload();
    return;
  }
  writeRefreshAttempts(0);
  await expireToSessionPage();
});

const pushSync = createPushSync({
  eventBus,
  isOnline: () => network.online,
  notify: notifyNativePush,
  onDictChanged: (types, version) => {
    useDictStore().applyDictChanged(types, version);
  },
  onExpire: expireToSessionPage,
  onKicked: () => {
    showToast(t('pages.app.runtime.push.kicked'));
  },
  reportPushToken: reportDevicePushToken,
  runtime,
});

const app = createApp(App);
app.use(pinia);

// 字典版本轻量校验：SSE 广播之外的兜底（断线窗口、广播丢失）
startDictVersionSync({
  fetcher: () => fetchDictVersion(runtime),
  isEnabled: () => Boolean(runtime.session.accessToken),
});
app.use(router);
setupI18n(app);
// 全局渲染错误兜底：不再让一个组件异常把整页静默成白屏，统一走上报入口。
app.config.errorHandler = (error, _instance, info) => {
  reportAppError('render', error, router.currentRoute.value.fullPath);
  if (info) console.warn(`[render] ${info}`);
};

const chunkRetried = new Set<string>();
router.onError((error, to) => {
  reportAppError('router', error, to.fullPath);
  if (!isChunkLoadError(error)) return;
  if (chunkRetried.has(to.fullPath)) {
    chunkRetried.delete(to.fullPath);
    void router.replace({
      name: 'app-error',
      query: {
        message: t('pages.app.errors.chunkLoadFailed'),
        redirect: resolveAppRedirect(to.fullPath, '/', router),
      },
    });
    return;
  }
  chunkRetried.add(to.fullPath);
  void router.replace(to.fullPath);
});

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
const removeLifecycle = installNativeLifecycle(router);
const removePushAction = eventBus.on('push:action', (input) => {
  if (input) openMobileDeepLink(router, input);
});
const removePushRetry = eventBus.on('push:retry', () => {
  if (nativePush) void nativePush.retry();
  else void syncNativePush(true);
  void pushSync.retryPushToken();
});
const removeNativeSession = eventBus.on('session:changed', (enabled) => {
  if (enabled) {
    pushTokenReportsEnabled = true;
    // 新会话的刷新次数重新计数，旧会话的重载预算不能带到新账号。
    writeRefreshAttempts(0);
  }
  syncNativePush(enabled);
});

function stopLocalConnections() {
  pushSync.stop();
  runtime.sse.stopListening();
}

/**
 * 回到前台后的统一恢复入口（H5 `visibilitychange` 与原生 `appStateChange` 共用）。
 *
 * 移动端被系统挂起时 SSE 会被静默断开（浏览器不会触发 error），用户回到前台
 * 看到的还是「已连接」的假象；这里统一重连并重拉未读，避免必须手动刷新。
 * `visibilitychange` 与原生 `appStateChange` 常常在同一时刻各触发一次，
 * 这里按时间窗合并，保证只重建一次连接、只发一次刷新信号。
 * `app:resume` 也只在这里发：H5 与原生口径一致，各页面重载不再依赖原生监听。
 */
function resumeRealtime() {
  if (destroyed || !session.authenticated || !network.online) return;
  const now = Date.now();
  if (now - lastResumeAt < RESUME_THROTTLE) return;
  lastResumeAt = now;
  // 原生端回到前台时 prefers-color-scheme 变化事件可能丢失，重算一次主题
  refreshTheme();
  pushSync.start();
  void pushSync.retryPushToken();
  eventBus.emit('messages:changed', undefined);
  eventBus.emit('app:resume', undefined);
}

function handleVisibilityChange() {
  if (document.visibilityState === 'visible') resumeRealtime();
}

function handleUnhandledRejection(event: PromiseRejectionEvent) {
  reportAppError('runtime', event.reason);
}

async function destroy() {
  if (destroyed) return;
  destroyed = true;
  pushTokenReportsEnabled = false;
  window.removeEventListener('pagehide', stopLocalConnections);
  document.removeEventListener('visibilitychange', handleVisibilityChange);
  window.removeEventListener('unhandledrejection', handleUnhandledRejection);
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
  destroyAppTheme();
  destroyAppLocale();
  await network.stop();
  runtime.destroy();
  app.unmount();
}

async function start() {
  // 主题偏好需在挂载前就位，否则首屏会先渲染浅色再跳暗色
  try {
    await initAppTheme(config.preferenceNamespace);
  } catch (error) {
    // 偏好存储不可用时退化为默认浅色，不能因此永不挂载。
    reportAppError('app', error);
  }
  // 共享语言包需在挂载前就位：runtime 的 translate 是同步查表
  await initAppLocale();
  await network.start();
  window.addEventListener('pagehide', stopLocalConnections);
  document.addEventListener('visibilitychange', handleVisibilityChange);
  window.addEventListener('unhandledrejection', handleUnhandledRejection);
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

void start().catch((error: unknown) => {
  reportAppError('app', error);
  showToast(t('pages.app.errors.appStartFailed'));
});
