import type { AlovaInstanceType } from '@mud/contracts/http';

export interface AuthEntryConfig {
  activeTimeout: number;
  captchaEnabled: boolean;
  clientId: string;
  deviceType: string;
  domain: string;
  enabled: boolean;
  grantTypes: string[];
  minClientVersion?: null | string;
  name: string;
  timeout: number;
}

export interface AuthEntryTicket {
  deviceId: string;
  expiresIn: number;
  targetClientId: string;
  ticket: string;
}

export interface AuthLoginResult {
  access_token: string;
  client_id: string;
  expire_in: number;
  openid?: string;
  refresh_expire_in?: number;
  refresh_token?: string;
  scope?: string;
}

export interface AuthEntryApi {
  exchange: (data: {
    clientVersion?: string;
    deviceId?: string;
    targetClientId?: string;
    ticket?: string;
  }) => Promise<AuthLoginResult>;
  getConfig: (data: {
    clientId?: string;
    deviceType?: string;
  }) => Promise<AuthEntryConfig>;
  issueTicket: (data: {
    clientVersion?: string;
    deviceId?: string;
    targetClientId?: string;
  }) => Promise<AuthEntryTicket>;
}

export function createAuthEntryApi(client: AlovaInstanceType): AuthEntryApi {
  return {
    exchange: (data) =>
      client.post<AuthLoginResult>('/auth/entry/exchange', data, {
        errorMessageMode: 'none',
        skipUnauthorizedHandler: true,
        withToken: false,
      }),
    getConfig: (data) =>
      client.post<AuthEntryConfig>('/auth/entry/config', data, {
        errorMessageMode: 'none',
        skipUnauthorizedHandler: true,
        withToken: false,
      }),
    issueTicket: (data) =>
      client.post<AuthEntryTicket>('/auth/entry/ticket', data, {
        errorMessageMode: 'none',
      }),
  };
}

export function isClientVersionSupported(
  current?: null | string,
  minimum?: null | string,
) {
  if (!minimum?.trim()) {
    return true;
  }
  const actual = parseVersion(current);
  const required = parseVersion(minimum);
  if (!actual || !required) {
    return false;
  }
  for (let index = 0; index < 4; index += 1) {
    const difference = (actual[index] ?? 0) - (required[index] ?? 0);
    if (difference !== 0) {
      return difference > 0;
    }
  }
  return true;
}

function parseVersion(value?: null | string) {
  const normalized = value?.trim().split('+', 1)[0]?.split('-', 1)[0];
  if (!normalized || !/^\d+(?:\.\d+){1,3}$/.test(normalized)) {
    return null;
  }
  return normalized.split('.').map(Number);
}
