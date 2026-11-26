import type { RuntimeMessage } from '@mud/contracts/http';

import { preferences } from '@/core/preferences';
import { useAppConfig } from '@/hooks/use-app-config';
import { $t } from '@/locales';
import { ImpossibleReturn401Exception } from '@mud/contracts/http';
import { createRuntime } from '@mud/core';

import { appNamespace, appStorage } from './runtime-storage';

const appConfig = useAppConfig(import.meta.env, import.meta.env.PROD);

function showRuntimeMessage({ message, mode, type }: RuntimeMessage) {
  if (mode === 'modal') {
    window.modal[type]({
      centered: true,
      content: message,
      okButtonProps: type === 'error' ? { danger: true } : undefined,
      title: $t(type === 'error' ? 'http.errorTip' : 'http.successTip'),
    });
    return;
  }
  if (mode === 'notification') {
    window.notification[type]({
      description: message,
      title: $t(type === 'error' ? 'http.errorTip' : 'http.successTip'),
    });
    return;
  }
  window.message[type](message);
}

export const runtime = createRuntime({
  apiBaseUrl: appConfig.apiURL,
  clientId: appConfig.clientId,
  clientVersion: import.meta.env.VITE_APP_VERSION || '1.0.0',
  encryption: {
    enabled: appConfig.enableEncrypt,
    privateKey: appConfig.rsaPrivateKey,
    publicKey: appConfig.rsaPublicKey,
  },
  getLocale: () => preferences.app.locale,
  namespace: appNamespace,
  onUnauthorizedFailure: (error) => {
    if (import.meta.env.DEV && error instanceof ImpossibleReturn401Exception) {
      window.modal.error({
        centered: true,
        content: '检测到 logout 接口返回 401，请检查后端认证配置。',
        title: '提示',
      });
    }
  },
  requestTimeout: 10_000,
  showMessage: showRuntimeMessage,
  sse: {
    enabled: appConfig.sseEnable,
  },
  storage: appStorage,
  translate: (key) => $t(key),
});

runtime.setUnauthorizedHandler(async () => {
  const { useAuthStore } = await import('@/stores');
  await useAuthStore().logout();
});
