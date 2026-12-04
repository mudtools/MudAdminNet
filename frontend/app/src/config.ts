import type { ImportMetaEnv } from '@/env';

import { createAppNamespace, resolveAppEnvironment } from '@mud/core';
import { CLIENT_IDS } from '@mud/foundation';

export const APP_CLIENT_ID = CLIENT_IDS.app;
/** 应用版本：构建期由 vite.config.ts 从 package.json 注入，是唯一来源。 */
export const APP_VERSION: string = import.meta.env.VITE_APP_VERSION ?? '';

export interface MobileAppConfig {
  apiBaseUrl: string;
  clientVersion: string;
  enableEncryption: boolean;
  namespace: string;
  publicKey: string;
  sseEnabled: boolean;
}

export function resolveAppConfig(
  env: ImportMetaEnv,
  mode: string,
): MobileAppConfig {
  const clientVersion = APP_VERSION;
  if (!clientVersion) {
    throw new Error(
      '缺少应用版本号：应由 vite.config.ts 从 package.json 注入 VITE_APP_VERSION。',
    );
  }
  const environment = resolveAppEnvironment(env.PROD, mode);
  const apiBaseUrl = env.VITE_API_BASE_URL || '';

  if (!apiBaseUrl) {
    throw new Error('请配置 VITE_API_BASE_URL 后启动移动应用。');
  }
  if (mode === 'native' && !apiBaseUrl.startsWith('https://')) {
    throw new Error('原生构建必须使用完整 HTTPS API 地址。');
  }
  if (env.VITE_API_ENCRYPT === 'true' && !env.VITE_RSA_PUBLIC_KEY) {
    throw new Error('启用接口加密时必须配置 VITE_RSA_PUBLIC_KEY。');
  }

  return {
    apiBaseUrl,
    clientVersion,
    enableEncryption: env.VITE_API_ENCRYPT === 'true',
    namespace: createAppNamespace(
      requireNamespaceBase(env),
      clientVersion,
      environment,
    ),
    publicKey: env.VITE_RSA_PUBLIC_KEY || '',
    sseEnabled: env.VITE_SSE_ENABLED !== 'false',
  };
}

/** 命名空间基名只从 env 读取（`app/.env` 的 `VITE_APP_NAMESPACE`），不在 TS 里内联同值常量 */
function requireNamespaceBase(env: ImportMetaEnv) {
  const base = env.VITE_APP_NAMESPACE?.trim();
  if (!base) {
    throw new Error('缺少 VITE_APP_NAMESPACE：APP 端无法确定存储命名空间。');
  }
  return base;
}

/**
 * 文档分享落地页基址。
 *
 * 原生包没有可用的 Web `origin`，优先使用显式注入的 `VITE_SHARE_BASE_URL`；
 * 未注入时按 API 域名推导同站 H5 地址（生产同域部署 `/m/`），避免拼出 `capacitor://localhost`。
 */
export function resolveShareBaseUrl(env: ImportMetaEnv, mode: string): string {
  const configured = env.VITE_SHARE_BASE_URL?.trim();
  if (configured) {
    if (mode === 'native' && !/^https:\/\//i.test(configured)) {
      throw new Error(
        '原生构建的 VITE_SHARE_BASE_URL 必须是完整 HTTPS 地址（文档分享落地页）。',
      );
    }
    return configured;
  }

  const apiBaseUrl = env.VITE_API_BASE_URL ?? '';
  if (mode === 'native' && /^https:\/\//i.test(apiBaseUrl)) {
    return `${new URL(apiBaseUrl).origin}/m/`;
  }
  return env.BASE_URL || '/m/';
}
