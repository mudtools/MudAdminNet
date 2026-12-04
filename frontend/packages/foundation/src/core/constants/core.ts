/**
 * @zh_CN 登录页面 url 地址
 */
export const LOGIN_PATH = '/auth/login';

export interface LanguageOption {
  label: string;
  value: 'en-US' | 'zh-CN';
}

/**
 * Supported languages
 */
export const SUPPORT_LANGUAGES: LanguageOption[] = [
  {
    label: '简体中文',
    value: 'zh-CN',
  },
  {
    label: 'English',
    value: 'en-US',
  },
];

/**
 * 业务成功 状态码
 */
export const BUSINESS_SUCCESS_CODE = 200;

/**
 * 未授权 状态码(登录超时)
 */
export const UNAUTHORIZED_CODE = 401;

/**
 * 超管用户ID
 */
export const SUPERADMIN_USER_ID = '1761100000000000001';
export const SUPERADMIN_ROLE_ID = '1761300000000000001';

/**
 * 超管角色key
 */
export const SUPERADMIN_ROLE_KEY = 'superadmin';
/**
 * 全量权限码（超管持有）
 */
export const ALL_PERMISSION_CODE = '*:*:*';
/**
 * 管理员(非超管) 角色key
 */
export const ADMIN_ROLE_KEY = 'admin';

/**
 * 请求超时（毫秒）：三端与 `@mud/core` 的默认值共用同一常量。
 */
export const DEFAULT_REQUEST_TIMEOUT = 10_000;

/**
 * 默认客户端ID（管理端，内置受保护，不可删除/停用）
 */
export const DEFAULT_CLIENT_ID = 'mud-admin-2026';

/**
 * 三端客户端标识（与后端 InstallSeedData 种子一一对应，改一处即可全局生效）
 */
export const CLIENT_IDS = {
  admin: 'mud-admin-2026',
  app: 'mud-app-2026',
  biz: 'mud-biz-2026',
} as const;

/** 菜单域：管理端治理域 / 业务端与 APP 业务域（后端 SysMenuDomains） */
export const MENU_DOMAINS = {
  admin: 'admin',
  biz: 'biz',
} as const;

export type MenuDomain = (typeof MENU_DOMAINS)[keyof typeof MENU_DOMAINS];

/**
 * 对应 字典-S系统开关的状态
 */
export const EnableStatus = {
  Enable: '0',
  Disable: '1',
} as const;

export const YesNo = {
  Yes: 'Y',
  No: 'N',
} as const;
