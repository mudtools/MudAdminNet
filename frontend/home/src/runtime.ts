import { ImpossibleReturn401Exception } from '@mud/contracts/http';
import { createRuntime } from '@mud/core';

import {
  BIZ_API_BASE_URL,
  BIZ_APP_VERSION,
  BIZ_CLIENT_ID,
  BIZ_ENABLE_ENCRYPT,
  BIZ_NAMESPACE,
  BIZ_SSE_ENABLE,
} from './config';
import { preferences } from './core/preferences';
import { $t } from './locales';
import { showRuntimeErrorMessage, showRuntimeMessage } from './popup';
import { appStorage } from './runtime-storage';

export const runtime = createRuntime({
  apiBaseUrl: BIZ_API_BASE_URL,
  clientId: BIZ_CLIENT_ID,
  clientVersion: BIZ_APP_VERSION,
  encryption: {
    enabled: BIZ_ENABLE_ENCRYPT,
    privateKey: import.meta.env.VITE_BIZ_RSA_PRIVATE_KEY ?? '',
    publicKey: import.meta.env.VITE_BIZ_RSA_PUBLIC_KEY ?? '',
  },
  getLocale: () => preferences.app.locale,
  namespace: BIZ_NAMESPACE,
  onUnauthorizedFailure: (error) => {
    if (import.meta.env.DEV && error instanceof ImpossibleReturn401Exception) {
      showRuntimeErrorMessage('logout 接口返回 401，请检查后端认证配置。');
    }
  },
  requestTimeout: 10_000,
  showMessage: showRuntimeMessage,
  sse: {
    enabled: BIZ_SSE_ENABLE,
  },
  storage: appStorage,
  translate: (key) => $t(key),
});

runtime.setUnauthorizedHandler(async () => {
  const { useAuthStore } = await import('./stores/auth');
  await useAuthStore().clearExpiredSession();
});
