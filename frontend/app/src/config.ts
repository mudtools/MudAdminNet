import type { ImportMetaEnv } from '@/env';

import { CLIENT_IDS } from '@mud/foundation';

export const APP_CLIENT_ID = CLIENT_IDS.app;
export const APP_VERSION = '1.0.0';

export interface MobileAppConfig {
  apiBaseUrl: string;
  clientVersion: string;
  enableEncryption: boolean;
  namespace: string;
  privateKey: string;
  publicKey: string;
  sseEnabled: boolean;
}

export function resolveAppConfig(
  env: ImportMetaEnv,
  mode: string,
): MobileAppConfig {
  const clientVersion = env.VITE_APP_VERSION || APP_VERSION;
  const environment = env.PROD ? 'prod' : mode === 'test' ? 'test' : 'dev';
  const apiBaseUrl = env.VITE_API_BASE_URL || '';

  if (!apiBaseUrl) {
    throw new Error('请配置 VITE_API_BASE_URL 后启动移动应用。');
  }
  if (mode === 'native' && !apiBaseUrl.startsWith('https://')) {
    throw new Error('原生构建必须使用完整 HTTPS API 地址。');
  }
  if (
    env.VITE_API_ENCRYPT === 'true' &&
    (!env.VITE_RSA_PRIVATE_KEY || !env.VITE_RSA_PUBLIC_KEY)
  ) {
    throw new Error(
      '启用接口加密时必须配置 VITE_RSA_PUBLIC_KEY 和 VITE_RSA_PRIVATE_KEY。',
    );
  }

  return {
    apiBaseUrl,
    clientVersion,
    enableEncryption: env.VITE_API_ENCRYPT === 'true',
    namespace: `mud-app-${clientVersion}-${environment}`,
    privateKey: env.VITE_RSA_PRIVATE_KEY || '',
    publicKey: env.VITE_RSA_PUBLIC_KEY || '',
    sseEnabled: env.VITE_SSE_ENABLED !== 'false',
  };
}
