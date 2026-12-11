import type { ID } from '@/api/common';

export interface Client {
  id: ID;
  clientId: string;
  clientKey: string;
  clientSecret: string;
  grantTypeList: string[];
  grantType: string;
  deviceType: string;
  activeTimeout: number;
  timeout: number;
  status: string;
  /** 允许访问路径(字符串, 多个规则按换行/逗号/分号分隔) */
  accessPath: string;
  /** 允许访问路径(列表, 后端展示用) */
  accessPathList: string[];
  /** IP白名单(字符串, 多个规则按换行/逗号/分号分隔) */
  ipWhitelist: string;
  /** IP白名单(列表, 后端展示用) */
  ipWhitelistList: string[];
  /** 客户端所属域（admin/biz） */
  domain?: string;
  /** 支持的最低客户端版本 */
  minClientVersion?: string;
}
