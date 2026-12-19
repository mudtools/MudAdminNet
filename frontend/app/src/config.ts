import type { ImportMetaEnv } from '@/env';

import { resolveAppEnvironment } from '@mud/core';
import { CLIENT_IDS } from '@mud/foundation';

export const APP_CLIENT_ID = CLIENT_IDS.app;
/** 应用版本：构建期由 vite.config.ts 从 package.json 注入，是唯一来源。 */
export const APP_VERSION: string = import.meta.env.VITE_APP_VERSION ?? '';

/** 文档分享匿名落地页固定部署在管理端 `/admin/` 下。 */
const DEFAULT_SHARE_BASE_PATH = '/admin/';

export interface MobileAppConfig {
  apiBaseUrl: string;
  clientVersion: string;
  enableEncryption: boolean;
  namespace: string;
  preferenceNamespace: string;
  publicKey: string;
  sseEnabled: boolean;
}

export function resolveAppConfig(
  env: ImportMetaEnv,
  mode: string,
): MobileAppConfig {
  const clientVersion = APP_VERSION;
  if (!clientVersion) {
    // i18n-ignore 启动期配置校验，语言包尚未加载
    throw new Error(
      '缺少应用版本号：应由 vite.config.ts 从 package.json 注入 VITE_APP_VERSION。',
    );
  }
  const environment = resolveAppEnvironment(env.PROD, mode);
  const apiBaseUrl = env.VITE_API_BASE_URL || '';

  if (!apiBaseUrl) {
    // i18n-ignore 启动期配置校验，语言包尚未加载
    throw new Error('请配置 VITE_API_BASE_URL 后启动移动应用。');
  }
  if (mode === 'native' && !apiBaseUrl.startsWith('https://')) {
    // i18n-ignore 启动期配置校验，语言包尚未加载
    throw new Error('原生构建必须使用完整 HTTPS API 地址。');
  }
  if (env.VITE_API_ENCRYPT === 'true' && !env.VITE_RSA_PUBLIC_KEY) {
    // i18n-ignore 启动期配置校验，语言包尚未加载
    throw new Error('启用接口加密时必须配置 VITE_RSA_PUBLIC_KEY。');
  }

  const namespaceBase = requireNamespaceBase(env);
  // 存储命名空间不含版本号：发版后令牌、主题偏好、设备 ID 与幂等意图都应继续可用，
  // 否则旧键会变成永久残留的孤儿数据，用户每次升级都要重新登录。
  const namespace = `${namespaceBase}-${environment}`;

  return {
    apiBaseUrl,
    clientVersion,
    enableEncryption: env.VITE_API_ENCRYPT === 'true',
    namespace,
    preferenceNamespace: `${namespace}-preferences`,
    publicKey: env.VITE_RSA_PUBLIC_KEY || '',
    sseEnabled: env.VITE_SSE_ENABLED !== 'false',
  };
}

/** 命名空间基名只从 env 读取（`app/.env` 的 `VITE_APP_NAMESPACE`），不在 TS 里内联同值常量 */
function requireNamespaceBase(env: ImportMetaEnv) {
  const base = env.VITE_APP_NAMESPACE?.trim();
  if (!base) {
    // i18n-ignore 启动期配置校验，语言包尚未加载
    throw new Error('缺少 VITE_APP_NAMESPACE：APP 端无法确定存储命名空间。');
  }
  return base;
}

/**
 * 文档分享落地页基址。
 *
 * 匿名落地页只在管理端注册，APP 默认回退到同域管理端地址 `/admin/`；
 * 原生包没有可用的 Web `origin`，优先使用显式注入的 `VITE_SHARE_BASE_URL`，
 * 未注入时按 API 域名推导同站管理端地址，避免拼出 `capacitor://localhost`。
 */
export function resolveShareBaseUrl(env: ImportMetaEnv, mode: string): string {
  const configured = env.VITE_SHARE_BASE_URL?.trim();
  if (configured) {
    if (mode === 'native' && !/^https:\/\//i.test(configured)) {
      // i18n-ignore 启动期配置校验，语言包尚未加载
      throw new Error(
        '原生构建的 VITE_SHARE_BASE_URL 必须是完整 HTTPS 地址（文档分享落地页）。',
      );
    }
    return configured;
  }

  const apiBaseUrl = env.VITE_API_BASE_URL ?? '';
  if (mode === 'native' && /^https:\/\//i.test(apiBaseUrl)) {
    return `${new URL(apiBaseUrl).origin}${DEFAULT_SHARE_BASE_PATH}`;
  }
  return DEFAULT_SHARE_BASE_PATH;
}
