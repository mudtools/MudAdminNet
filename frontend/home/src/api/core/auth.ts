import type { AuthEntryConfig, AuthLoginResult } from '@mud/core';

import { BIZ_APP_VERSION, BIZ_CLIENT_ID } from '@/config';
import { runtime } from '@/runtime';
import { createAuthEntryApi } from '@mud/core';
import { resolveDeviceId } from '@mud/foundation';

const entryApi = createAuthEntryApi(runtime.http);

export type { AuthEntryConfig, AuthLoginResult };
export type LoginResult = AuthLoginResult;

export interface LoginParams {
  clientVersion?: string;
  code?: string;
  deviceId?: string;
  deviceType?: string;
  grantType: 'password';
  password: string;
  username: string;
  uuid?: string;
}

export interface CaptchaResponse {
  captchaEnabled: boolean;
  img: string;
  uuid: string;
}

function getLoginDeviceId() {
  return resolveDeviceId(localStorage, BIZ_CLIENT_ID);
}

export function login(data: LoginParams) {
  return runtime.http.post<LoginResult>(
    '/auth/login',
    {
      ...data,
      clientId: BIZ_CLIENT_ID,
      clientVersion: data.clientVersion ?? BIZ_APP_VERSION,
      deviceId: data.deviceId ?? getLoginDeviceId(),
      deviceType: data.deviceType ?? 'pc',
    },
    { encrypt: true, skipUnauthorizedHandler: true, withToken: false },
  );
}

export function authEntryConfig(data: {
  clientId?: string;
  deviceType?: string;
}) {
  return entryApi.getConfig(data);
}

export function exchangeEntryTicket(ticket: string, deviceId?: string) {
  return entryApi.exchange({
    clientVersion: BIZ_APP_VERSION,
    deviceId: deviceId ?? getLoginDeviceId(),
    targetClientId: BIZ_CLIENT_ID,
    ticket,
  });
}

export function captchaImage() {
  return runtime.http.get<CaptchaResponse>('/auth/code', {
    skipUnauthorizedHandler: true,
    withToken: false,
  });
}

export function logout() {
  return runtime.http.post<void>('/auth/logout', undefined, {
    errorMessageMode: 'none',
    skipUnauthorizedHandler: true,
  });
}
