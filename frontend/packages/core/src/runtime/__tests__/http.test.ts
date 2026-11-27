import type { AxiosAdapter, InternalAxiosRequestConfig } from 'axios';

import { BusinessException, UnauthorizedException } from '@mud/contracts/http';
import axios, { AxiosError } from 'axios';
import { describe, expect, it, vi } from 'vitest';

import { createRuntimeHttp } from '../http.js';
import { createMemoryStorage, RuntimeSession } from '../session.js';

function createHttp(adapter: AxiosAdapter) {
  const showMessage = vi.fn();
  const axiosInstance = axios.create({ adapter });
  const runtime = createRuntimeHttp({
    apiBaseUrl: 'https://api.example.test',
    axiosInstance,
    clientId: 'admin',
    clientVersion: '1.0.0',
    getLocale: () => 'zh-CN',
    session: new RuntimeSession('test', createMemoryStorage()),
    showMessage,
    translate: (key) => key,
  });
  return { ...runtime, showMessage };
}

function successResponse(config: InternalAxiosRequestConfig) {
  return {
    config,
    data: { code: 200, data: config.url, msg: 'ok' },
    headers: {},
    status: 200,
    statusText: 'OK',
  };
}

describe('runtimeHttp', () => {
  it('GET 和写入方法在省略配置时保留请求参数', async () => {
    const requests: InternalAxiosRequestConfig[] = [];
    const { http, showMessage } = createHttp(async (config) => {
      requests.push(config);
      return successResponse(config);
    });
    const body = { name: '单据' };

    await http.get('/get');
    await http.post('/post', body);
    await http.postWithMsg('/post-with-message', body);
    await http.putWithMsg('/put-with-message', body);
    await http.deleteWithMsg('/delete-with-message', body);

    expect(requests.map((request) => request.url)).toEqual([
      '/get',
      '/post',
      '/post-with-message',
      '/put-with-message',
      '/delete-with-message',
    ]);
    expect(
      requests.slice(1).map((request) => JSON.parse(request.data as string)),
    ).toEqual([body, body, body, body]);
    expect(showMessage).toHaveBeenCalledTimes(3);
    expect(showMessage).toHaveBeenCalledWith({
      message: 'ok',
      mode: 'message',
      type: 'success',
    });
  });

  it('将 blob 中的 JSON 业务错误转换为业务异常', async () => {
    const { http, showMessage } = createHttp(async (config) => ({
      config,
      data: new Blob([JSON.stringify({ code: 500, msg: '导出失败' })], {
        type: 'application/json',
      }),
      headers: { 'content-type': 'application/json' },
      status: 200,
      statusText: 'OK',
    }));

    await expect(
      http.get<Blob>('/export', {
        isReturnNativeResponse: true,
        responseType: 'blob',
      }),
    ).rejects.toMatchObject({
      code: 500,
      message: '导出失败',
    });
    expect(showMessage).toHaveBeenCalledWith({
      message: '导出失败',
      mode: 'message',
      type: 'error',
    });
  });

  it('并发 401 只触发一次未登录处理', async () => {
    const { http, setUnauthorizedHandler } = createHttp(async (config) => {
      throw new AxiosError('未登录', undefined, config, undefined, {
        config,
        data: { code: 401, msg: '未登录' },
        headers: {},
        status: 401,
        statusText: 'Unauthorized',
      });
    });
    const handler = vi.fn();
    setUnauthorizedHandler(handler);

    const results = await Promise.allSettled([
      http.get('/first'),
      http.get('/second'),
    ]);

    expect(results).toHaveLength(2);
    for (const result of results) {
      expect(result.status).toBe('rejected');
      if (result.status === 'rejected') {
        expect(result.reason).toBeInstanceOf(UnauthorizedException);
      }
    }
    await vi.waitFor(() => expect(handler).toHaveBeenCalledTimes(1));
  });

  it('业务异常保留服务端错误码和消息', async () => {
    const { http } = createHttp(async (config) => ({
      config,
      data: { code: 4001, msg: '单据已处理' },
      headers: {},
      status: 200,
      statusText: 'OK',
    }));

    await expect(http.post('/submit', {})).rejects.toBeInstanceOf(
      BusinessException,
    );
  });
});
