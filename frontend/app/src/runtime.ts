import type { MobileAppConfig } from '@/config';
import type { RuntimeMessage } from '@mud/contracts/http';
import type { RuntimeStorage } from '@mud/core';

import { Dialog, showToast } from '@/adapters/mobile-ui';
import { APP_CLIENT_ID } from '@/config';
import { createRuntime } from '@mud/core';
import { brandTokens } from '@mud/styles/theme';

const translations: Record<string, string> = {
  'http.apiRequestFailed': '请求失败，请稍后重试',
  'http.operationSuccess': '操作成功',
  'ui.fallback.http.badRequest': '请求参数有误',
  'ui.fallback.http.forbidden': '没有访问权限',
  'ui.fallback.http.internalServerError': '服务暂时不可用',
  'ui.fallback.http.networkError': '网络连接失败，请检查网络',
  'ui.fallback.http.notFound': '请求的资源不存在',
  'ui.fallback.http.requestTimeout': '请求超时，请重试',
  'ui.fallback.http.unauthorized': '登录状态已失效，请重新登录',
};

export function translate(key: string) {
  return translations[key] ?? key;
}

export function showRuntimeMessage({ message, mode, type }: RuntimeMessage) {
  if (mode === 'modal') {
    void Dialog.alert({
      confirmButtonColor:
        type === 'error' ? brandTokens.danger : brandTokens.primary,
      message,
      title: type === 'error' ? '操作失败' : '操作成功',
    });
    return;
  }
  showToast({
    duration: type === 'error' ? 3000 : 1800,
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
      privateKey: config.privateKey,
      publicKey: config.publicKey,
    },
    getLocale: () => 'zh-CN',
    namespace: config.namespace,
    requestTimeout: 15_000,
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
