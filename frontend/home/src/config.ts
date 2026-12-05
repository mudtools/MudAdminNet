import { createAppNamespace, resolveAppEnvironment } from '@mud/core';
import {
  ADMIN_APP_SUFFIX,
  BIZ_APP_NAME,
  MOBILE_APP_SUFFIX,
} from '@mud/core/branding';
import { CLIENT_IDS, MENU_DOMAINS } from '@mud/foundation';

export { BIZ_APP_NAME };

export const BIZ_CLIENT_ID = CLIENT_IDS.biz;
export const BIZ_APP_VERSION = import.meta.env.VITE_APP_VERSION;
export const BIZ_NAMESPACE = createAppNamespace(
  import.meta.env.VITE_APP_NAMESPACE,
  BIZ_APP_VERSION,
  resolveAppEnvironment(import.meta.env.PROD, import.meta.env.MODE),
);
export const BIZ_DOMAIN = MENU_DOMAINS.biz;
export const BIZ_HOME_PATH = '/dashboard';
export const BIZ_LOGIN_PATH = '/auth/login';

export const BIZ_API_BASE_URL =
  import.meta.env.VITE_BIZ_API_URL ??
  (import.meta.env.DEV ? '/dev-api' : '/prod-api');
export const BIZ_ENABLE_ENCRYPT =
  import.meta.env.VITE_BIZ_ENABLE_ENCRYPT === 'true';
/** RSA 公钥：前端只用公钥包裹 AES 会话密钥，私钥只在后端。 */
export const BIZ_RSA_PUBLIC_KEY = import.meta.env.VITE_BIZ_RSA_PUBLIC_KEY ?? '';
export const BIZ_SSE_ENABLE =
  (import.meta.env.VITE_BIZ_SSE_ENABLE ?? 'true') === 'true';

export const ENTRY_TARGETS = {
  admin: {
    clientId: CLIENT_IDS.admin,
    label: ADMIN_APP_SUFFIX,
    url: import.meta.env.VITE_BIZ_ADMIN_ENTRY_URL ?? '/admin/',
  },
  app: {
    clientId: CLIENT_IDS.app,
    label: MOBILE_APP_SUFFIX,
    url: import.meta.env.VITE_BIZ_APP_ENTRY_URL ?? '/m/',
  },
} as const;

export type EntryTargetKey = keyof typeof ENTRY_TARGETS;

/**
 * 文档分享落地页基址。
 *
 * 分享落地页只在管理端注册，业务端生成链接时必须指向管理端公开地址；
 * 相对地址按当前站点 origin 解析为绝对地址，保证复制出的链接可在浏览器外直接打开。
 */
export function resolveShareBaseUrl(origin: string): string {
  return new URL(ENTRY_TARGETS.admin.url, origin).href;
}
