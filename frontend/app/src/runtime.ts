import type { MobileAppConfig } from '@/config';
import type { RuntimeMessage } from '@mud/contracts/http';
import type { RuntimeStorage } from '@mud/core';
import type { LocaleMessages } from '@mud/foundation/i18n';

import { Dialog, showToast } from '@/adapters/mobile-ui';
import { APP_CLIENT_ID } from '@/config';
import { createRuntime } from '@mud/core';
import { DEFAULT_REQUEST_TIMEOUT } from '@mud/foundation';
import { getLocaleMessages, resolveLocaleMessage } from '@mud/foundation/i18n';
import { brandTokens } from '@mud/styles/theme';

/** 移动端提示时长：错误停留更久，便于阅读。 */
const TOAST_DURATION = { error: 3000, success: 1800 } as const;

/**
 * 共享 zh-CN 文案（与 PC 端同源，不在端侧复制）。
 * runtime 的 translate 必须同步返回，因此在应用挂载前预加载一次。
 */
let sharedMessages: LocaleMessages | undefined;

export async function loadRuntimeMessages() {
  sharedMessages = (await getLocaleMessages('zh-CN'))?.default;
}

export function translate(key: string) {
  return resolveLocaleMessage(sharedMessages, key) ?? key;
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
    getLocale: () => 'zh-CN',
    namespace: config.namespace,
    requestTimeout: DEFAULT_REQUEST_TIMEOUT,
    showMessage: showRuntimeMessage,
    sse: {
      enabled: config.sseEnabled,
    },
    storage,
    translate,
  });
}

export function createBrowserStorage(namespace: string): RuntimeStorage {
  const prefix = `${namespace}:`;
  return {
    getItem: (key) => window.localStorage.getItem(`${prefix}${key}`),
    removeItem: (key) => window.localStorage.removeItem(`${prefix}${key}`),
    setItem: (key, value) =>
      window.localStorage.setItem(`${prefix}${key}`, value),
  };
}
