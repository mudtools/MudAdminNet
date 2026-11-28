import type {
  AuthEntryConfig,
  AuthEntryTicket,
  AuthLoginResult,
} from '@mud/core';

import { useAppConfig } from '@/hooks';
import { runtime } from '@/runtime';
import { createAuthEntryApi } from '@mud/core';
import { CLIENT_IDS } from '@mud/foundation';

const { clientId } = useAppConfig(import.meta.env, import.meta.env.PROD);
const entryApi = createAuthEntryApi(runtime.http);

export type { AuthEntryConfig, AuthEntryTicket, AuthLoginResult };

/**
 * 登录类型
 * password 密码 | sms 短信 | social 第三方oauth | email 邮箱 | xcx 小程序
 */
export type GrantType = 'email' | 'password' | 'sms' | 'social' | 'xcx';

/**
 * 账号密码登录表单参数
 */
export interface LoginAndRegisterParams {
  clientVersion?: string;
  code?: string;
  deviceId?: string;
  deviceType?: string;
  grantType: GrantType;
  password: string;
  username: string;
  uuid?: string;
}

export namespace AuthApi {
  /**
   * @description: 所有登录类型都需要用到的
   * @param clientId 客户端ID 这里为必填项 但是在loginApi内部处理了 所以为可选
   * @param grantType 授权/登录类型
   */
  export interface BaseLoginParams {
    clientId?: string;
    clientVersion?: string;
    deviceId?: string;
    deviceType?: string;
    grantType: GrantType;
  }

  /**
   * @description: oauth登录需要用到的参数
   * @param socialCode 第三方参数
   * @param socialState 第三方参数
   * @param source 与后端的 justauth.type.xxx的回调地址的source对应
   */
  export interface OAuthLoginParams extends BaseLoginParams {
    socialCode: string;
    socialState: string;
    source: string;
  }

  /**
   * @description: 验证码登录需要用到的参数
   * @param code 验证码 可选(未开启验证码情况)
   * @param uuid 验证码ID 可选(未开启验证码情况)
   * @param username 用户名
   * @param password 密码
   */
  export interface SimpleLoginParams extends BaseLoginParams {
    code?: string;
    uuid?: string;
    username: string;
    password: string;
  }

  export type LoginParams = OAuthLoginParams | SimpleLoginParams;

  // /** 登录接口参数 */
  // export interface LoginParams {
  //   code?: string;
  //   grantType: string;
  //   password: string;
  //   username: string;
  //   uuid?: string;
  // }

  /** 登录接口返回值 */
  export type LoginResult = AuthLoginResult;
}

function getClientDeviceId(client: string) {
  const key = `mud:${client}:device-id`;
  const cached = localStorage.getItem(key);
  if (cached) {
    return cached;
  }
  const suffix =
    typeof crypto.randomUUID === 'function'
      ? crypto.randomUUID()
      : Array.from(crypto.getRandomValues(new Uint8Array(16)), (byte) =>
          byte.toString(16).padStart(2, '0'),
        ).join('');
  const value = `pc-${suffix}`;
  localStorage.setItem(key, value);
  return value;
}

function getLoginDeviceId() {
  return getClientDeviceId(clientId);
}

/**
 * 登录
 */
export async function loginApi(data: AuthApi.LoginParams) {
  return runtime.http.post<AuthApi.LoginResult>(
    '/auth/login',
    {
      ...data,
      clientId,
      clientVersion:
        data.clientVersion ?? (import.meta.env.VITE_APP_VERSION || '1.0.0'),
      deviceId: data.deviceId ?? getLoginDeviceId(),
      deviceType: data.deviceType ?? 'pc',
    },
    {
      encrypt: true,
      skipUnauthorizedHandler: true,
      withToken: false,
    },
  );
}

export function authEntryConfig(data: {
  clientId?: string;
  deviceType?: string;
}) {
  return entryApi.getConfig(data);
}

export function authEntryTicket(data: {
  clientVersion?: string;
  deviceId?: string;
  targetClientId?: string;
}) {
  return entryApi.issueTicket(data);
}

export function authEntryExchange(data: {
  clientVersion?: string;
  deviceId?: string;
  targetClientId?: string;
  ticket?: string;
}) {
  return entryApi.exchange(data);
}

export function issueBizEntryTicket() {
  return authEntryTicket({
    clientVersion: import.meta.env.VITE_APP_VERSION || '1.0.0',
    deviceId: getClientDeviceId(CLIENT_IDS.biz),
    targetClientId: CLIENT_IDS.biz,
  });
}

/**
 * 用户登出
 * @returns void
 */
export function doLogout() {
  return runtime.http.post<void>('/auth/logout', undefined, {
    errorMessageMode: 'none',
    skipUnauthorizedHandler: true,
  });
}

// 说明：/resource/message/close 已下线 —— SSE 由前端 abort 请求关闭，
// 服务端在 RequestAborted 上收口；登出后其他标签页由 session-revoked 广播关闭。

/**
 * 绑定第三方账号
 * @param source 绑定的来源
 * @returns 跳转url
 */
export function authBinding(source: string) {
  return runtime.http.get<string>(`/auth/binding/${source}`, {
    params: {
      domain: window.location.host,
    },
  });
}

/**
 * 取消绑定
 * @param id id
 */
export function authUnbinding(id: string) {
  return runtime.http.deleteWithMsg<void>(`/auth/unlock/${id}`);
}

/**
 * oauth授权回调
 * @param data oauth授权
 * @returns void
 */
export function authCallback(data: AuthApi.OAuthLoginParams) {
  return runtime.http.post<void>('/auth/social/callback', data);
}
