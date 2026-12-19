import type { MobileAppConfig } from '@/config';
import type { RuntimeMessage } from '@mud/contracts/http';
import type { RuntimeStorage } from '@mud/core';

import { Dialog, showToast } from '@/adapters/mobile-ui';
import { APP_CLIENT_ID } from '@/config';
import { $t, getCurrentLocale } from '@/locales';
import { createRuntime } from '@mud/core';
import { DEFAULT_REQUEST_TIMEOUT } from '@mud/foundation';
import { brandTokens } from '@mud/styles/theme';

/** 移动端提示时长：错误停留更久，便于阅读。 */
const TOAST_DURATION = { error: 3000, success: 1800 } as const;

export function translate(key: string) {
  return $t(key);
}

export function showRuntimeMessage({ message, mode, type }: RuntimeMessage) {
  if (mode === 'modal') {
    void Dialog.alert({
      confirmButtonColor:
        type === 'error' ? brandTokens.danger : brandTokens.primary,
      message,
      title: translate(
        type === 'error'
          ? 'ui.actionMessage.operationFailed'
          : 'ui.actionMessage.operationSuccess',
      ),
    });
    return;
  }
  showToast({
    duration: type === 'error' ? TOAST_DURATION.error : TOAST_DURATION.success,
    message,
    type: type === 'error' ? 'fail' : 'success',
  });
}

export function createMobileRuntime(
  config: MobileAppConfig,
  storage: RuntimeStorage,
) {
  return createRuntime({
    apiBaseUrl: config.apiBaseUrl,
    clientId: APP_CLIENT_ID,
    clientVersion: config.clientVersion,
    encryption: {
      enabled: config.enableEncryption,
      publicKey: config.publicKey,
    },
    getLocale: () => getCurrentLocale(),
    namespace: config.namespace,
    requestTimeout: DEFAULT_REQUEST_TIMEOUT,
    showMessage: showRuntimeMessage,
    sse: {
      enabled: config.sseEnabled,
    },
    storage,
    // 移动端已有自建续期链路（401 → `/auth/refresh` → 重载重放，见 session/controller.ts）。
    // refresh_token 一次性使用，两套机制同时存在会互相"吃掉"令牌，这里明确关闭运行时续期。
    tokenRefresh: false,
    translate,
  });
}

/**
 * 浏览器本地存储。
 *
 * Safari 无痕模式、存储配额耗尽、宿主页禁用 WebView 存储时 `localStorage` 会直接抛
 * `DOMException`；裸访问会让「读一个键」这种最基础的调用把整个应用带崩。
 * 读/删失败按「没有值」处理，写失败抛出可读中文错误，由调用方（如会话控制器）走回滚。
 */
export function createBrowserStorage(namespace: string): RuntimeStorage {
  const prefix = `${namespace}:`;
  return {
    getItem: (key) => {
      try {
        return window.localStorage.getItem(`${prefix}${key}`);
      } catch {
        return null;
      }
    },
    removeItem: (key) => {
      try {
        window.localStorage.removeItem(`${prefix}${key}`);
      } catch {
        // 删除失败只意味着残留旧值，不能打断会话清理与页面跳转。
      }
    },
    setItem: (key, value) => {
      try {
        window.localStorage.setItem(`${prefix}${key}`, value);
      } catch {
        throw new Error($t('pages.app.errors.storageUnavailable'));
      }
    },
  };
}
