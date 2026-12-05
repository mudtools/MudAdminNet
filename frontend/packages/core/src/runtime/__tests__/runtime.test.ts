import type { InternalAxiosRequestConfig } from 'axios';

import { UnauthorizedException } from '@mud/contracts/http';
import { RsaEncryption } from '@mud/foundation';
import axios from 'axios';
import { describe, expect, it, vi } from 'vitest';

import { createRuntime } from '../runtime.js';
import { createMemoryStorage } from '../session.js';

function createAxiosMock(requests: InternalAxiosRequestConfig[]) {
  return axios.create({
    adapter: async (config) => {
      requests.push(config);
      return {
        config,
        data: { code: 200, data: config.url, msg: 'ok' },
        headers: {},
        status: 200,
        statusText: 'OK',
      };
    },
  });
}

function createOptions(
  namespace: string,
  axiosInstance: ReturnType<typeof createAxiosMock>,
) {
  return {
    apiBaseUrl: 'https://api.example.test',
    axiosInstance,
    clientId: namespace,
    clientVersion: `${namespace}-version`,
    getLocale: () => (namespace === 'admin' ? 'zh-CN' : 'en-US'),
    namespace,
    showMessage: vi.fn(),
    storage: createMemoryStorage(),
    translate: (key: string) => key,
  };
}

describe('applicationRuntime', () => {
  it('隔离令牌、客户端标识、版本和语言请求头', async () => {
    const requests: InternalAxiosRequestConfig[] = [];
    const axiosInstance = createAxiosMock(requests);
    const admin = createRuntime(createOptions('admin', axiosInstance));
    const biz = createRuntime(createOptions('biz', axiosInstance));

    admin.session.setAccessToken('admin-token');
    biz.session.setAccessToken('biz-token');

    await admin.http.get('/admin');
    await biz.http.get('/biz');

    expect(admin.clientId).toBe('admin');
    expect(biz.clientId).toBe('biz');
    expect(requests[0]?.headers.get('Authorization')).toBe(
      'Bearer admin-token',
    );
    expect(requests[0]?.headers.get('ClientID')).toBe('admin');
    expect(requests[0]?.headers.get('X-Client-Version')).toBe('admin-version');
    expect(requests[0]?.headers.get('Accept-Language')).toBe('zh-CN');
    expect(requests[0]?.headers.get('Content-Language')).toBe('zh-CN');
    expect(requests[1]?.headers.get('Authorization')).toBe('Bearer biz-token');
    expect(requests[1]?.headers.get('ClientID')).toBe('biz');
    expect(requests[1]?.headers.get('X-Client-Version')).toBe('biz-version');
    expect(requests[1]?.headers.get('Accept-Language')).toBe('en-US');
    expect(requests[1]?.headers.get('Content-Language')).toBe('en-US');
  });

  it('隔离未登录处理器', async () => {
    const requests: InternalAxiosRequestConfig[] = [];
    const axiosInstance = createAxiosMock(requests);
    const admin = createRuntime(createOptions('admin', axiosInstance));
    const biz = createRuntime(createOptions('biz', axiosInstance));
    const handler = vi.fn();

    admin.setUnauthorizedHandler(handler);

    expect(() => admin.handleUnauthorized()).toThrow(UnauthorizedException);
    expect(() => biz.handleUnauthorized()).toThrow(UnauthorizedException);

    await vi.waitFor(() => expect(handler).toHaveBeenCalledTimes(1));
  });

  it('隔离加密配置', async () => {
    const requests: InternalAxiosRequestConfig[] = [];
    const axiosInstance = createAxiosMock(requests);
    const encrypt = vi
      .spyOn(RsaEncryption.prototype, 'encrypt')
      .mockReturnValue('encrypted-key');
    const encrypted = createRuntime({
      ...createOptions('admin', axiosInstance),
      encryption: {
        enabled: true,
        publicKey: 'public-key',
      },
    });
    const plain = createRuntime(createOptions('biz', axiosInstance));

    await encrypted.http.post('/encrypted', { value: 1 }, { encrypt: true });
    await plain.http.post('/plain', { value: 1 }, { encrypt: true });

    expect(requests[0]?.headers.get('encrypt-key')).toBe('encrypted-key');
    expect(typeof requests[0]?.data).toBe('string');
    expect(requests[1]?.headers.get('encrypt-key')).toBeUndefined();
    expect(JSON.parse(requests[1]?.data as string)).toEqual({ value: 1 });
    expect(encrypt).toHaveBeenCalledTimes(1);

    encrypt.mockRestore();
  });

  it('隔离 SSE 地址、令牌和连接标识', () => {
    const requests: { init?: RequestInit; url: string }[] = [];
    const axiosInstance = createAxiosMock([]);
    const admin = createRuntime(createOptions('admin', axiosInstance));
    const biz = createRuntime(createOptions('biz', axiosInstance));
    const fetchImpl = async (input: RequestInfo | URL, init?: RequestInit) => {
      requests.push({ init, url: String(input) });
      return new Response('data: {"type":"message"}\n\n', {
        headers: { 'content-type': 'text/event-stream' },
      });
    };

    admin.session.setAccessToken('admin-token');
    biz.session.setAccessToken('biz-token');
    const adminConnection = admin.sse.createConnection({
      fetchImpl,
      onEvent: vi.fn(),
    });
    const bizConnection = biz.sse.createConnection({
      fetchImpl,
      onEvent: vi.fn(),
    });

    const adminUrl = new URL(requests[0]?.url ?? '');
    const bizUrl = new URL(requests[1]?.url ?? '');
    expect(adminUrl.searchParams.get('clientid')).toBe('admin');
    expect(bizUrl.searchParams.get('clientid')).toBe('biz');
    expect(adminUrl.searchParams.get('connectionId')).toBe(
      admin.sse.connectionId,
    );
    expect(bizUrl.searchParams.get('connectionId')).toBe(biz.sse.connectionId);
    expect(admin.sse.connectionId).not.toBe(biz.sse.connectionId);
    expect(requests[0]?.init?.headers).toMatchObject({
      Authorization: 'Bearer admin-token',
    });
    expect(requests[1]?.init?.headers).toMatchObject({
      Authorization: 'Bearer biz-token',
    });

    adminConnection.close();
    bizConnection.close();
  });

  it('隔离 SSE 停止处理器并在销毁时关闭连接', () => {
    const axiosInstance = createAxiosMock([]);
    const admin = createRuntime(createOptions('admin', axiosInstance));
    const biz = createRuntime(createOptions('biz', axiosInstance));
    const adminStop = vi.fn();
    let signal: AbortSignal | null | undefined;

    admin.sse.registerStopHandler(adminStop);
    biz.sse.stopListening();
    expect(adminStop).not.toHaveBeenCalled();
    admin.sse.stopListening();
    expect(adminStop).toHaveBeenCalledTimes(1);

    const connection = admin.sse.createConnection({
      fetchImpl: async (_input, init) => {
        signal = init?.signal;
        return new Promise<Response>(() => {});
      },
      onEvent: vi.fn(),
    });
    admin.destroy();

    expect(connection.closed).toBe(true);
    expect(signal?.aborted).toBe(true);
  });
});
