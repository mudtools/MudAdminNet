export const BIZ_CLIENT_ID = 'mud-biz-2026';
export const BIZ_NAMESPACE = 'mud-biz-dotnet-vben';
export const BIZ_DOMAIN = 'biz';
export const BIZ_APP_NAME = 'MudAdmin 业务工作台';
export const BIZ_HOME_PATH = '/dashboard';
export const BIZ_LOGIN_PATH = '/auth/login';

export const BIZ_API_BASE_URL =
  import.meta.env.VITE_BIZ_API_URL ??
  (import.meta.env.DEV ? '/dev-api' : '/prod-api');
export const BIZ_APP_VERSION =
  import.meta.env.VITE_BIZ_APP_VERSION ?? '1.0.0';
export const BIZ_ENABLE_ENCRYPT =
  import.meta.env.VITE_BIZ_ENABLE_ENCRYPT === 'true';
export const BIZ_SSE_ENABLE =
  (import.meta.env.VITE_BIZ_SSE_ENABLE ?? 'true') === 'true';

export const ENTRY_TARGETS = {
  admin: {
    clientId: 'mud-admin-2026',
    label: '管理端',
    url: import.meta.env.VITE_BIZ_ADMIN_ENTRY_URL ?? '/admin/',
  },
  app: {
    clientId: 'mud-app-2026',
    label: '移动端',
    url: import.meta.env.VITE_BIZ_APP_ENTRY_URL ?? '/m/',
  },
} as const;

export type EntryTargetKey = keyof typeof ENTRY_TARGETS;
