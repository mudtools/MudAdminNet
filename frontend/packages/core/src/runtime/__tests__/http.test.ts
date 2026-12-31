import type { AxiosAdapter, InternalAxiosRequestConfig } from 'axios';

import type { RuntimeHttpOptions } from '../http.js';

import { BusinessException, UnauthorizedException } from '@mud/contracts/http';
import axios, { AxiosError } from 'axios';
import { describe, expect, it, vi } from 'vitest';

import { createRuntimeHttp } from '../http.js';
import { createMemoryStorage, RuntimeSession } from '../session.js';

function createHttp(
  adapter: AxiosAdapter,
  overrides: Partial<RuntimeHttpOptions> = {},
) {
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
    ...overrides,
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
      data: new Blob(
        [
          JSON.stringify({
            code: 500,
            errorCode: 'EXPORT_FAILED',
            msg: '导出失败',
          }),
        ],
        { type: 'application/json' },
      ),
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
      errorCode: 'EXPORT_FAILED',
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

  it('公开端点返回 401 时不触发全局登出', async () => {
    const { http, setUnauthorizedHandler } = createHttp(async (config) => ({
      config,
      data: { code: 401, data: null, msg: '入口配置不可用' },
      headers: {},
      status: 200,
      statusText: 'OK',
    }));
    const handler = vi.fn();
    setUnauthorizedHandler(handler);

    await expect(
      http.post('/auth/entry/config', {}, { skipUnauthorizedHandler: true }),
    ).rejects.toBeInstanceOf(UnauthorizedException);

    expect(handler).not.toHaveBeenCalled();
  });

  it('业务异常保留服务端错误码、稳定错误码和消息', async () => {
    const { http } = createHttp(async (config) => ({
      config,
      data: { code: 4001, errorCode: 'TASK_STALE', msg: '单据已处理' },
      headers: {},
      status: 200,
      statusText: 'OK',
    }));

    await expect(http.post('/submit', {})).rejects.toMatchObject({
      code: 4001,
      errorCode: 'TASK_STALE',
      message: '单据已处理',
    });
  });

  it('axios 错误响应转换为带稳定错误码的业务异常', async () => {
    const { http, showMessage } = createHttp(async (config) => {
      throw new AxiosError(
        '请求失败，令牌 secret-token',
        undefined,
        config,
        undefined,
        {
          config,
          data: {
            code: 409,
            errorCode: 'TASK_ALREADY_PROCESSED',
            msg: '任务已经处理',
          },
          headers: {},
          status: 409,
          statusText: 'Conflict',
        },
      );
    });

    const error = await http
      .post('/task/complete', {})
      .catch((reason) => reason);

    expect(error).toBeInstanceOf(BusinessException);
    expect(error).toMatchObject({
      code: 409,
      errorCode: 'TASK_ALREADY_PROCESSED',
      message: '任务已经处理',
    });
    expect((error as BusinessException).message).not.toContain('secret-token');
    expect(showMessage).toHaveBeenCalledWith({
      message: '任务已经处理',
      mode: 'message',
      type: 'error',
    });
  });

  it('axios blob 错误响应保留稳定错误码', async () => {
    const { http } = createHttp(async (config) => {
      throw new AxiosError('Request failed', undefined, config, undefined, {
        config,
        data: new Blob(
          [
            JSON.stringify({
              code: 500,
              errorCode: 'EXPORT_FAILED',
              msg: '导出失败',
            }),
          ],
          { type: 'application/json' },
        ),
        headers: { 'content-type': 'application/json' },
        status: 500,
        statusText: 'Internal Server Error',
      });
    });

    await expect(http.get('/export')).rejects.toMatchObject({
      code: 500,
      errorCode: 'EXPORT_FAILED',
      message: '导出失败',
    });
  });

  it('跳过全局 401 处理时仍抛未登录异常且不弹错误消息', async () => {
    const { http, setUnauthorizedHandler, showMessage } = createHttp(
      async (config) => {
        throw new AxiosError('Request failed', undefined, config, undefined, {
          config,
          data: { code: 401, msg: '登录状态已失效' },
          headers: {},
          status: 401,
          statusText: 'Unauthorized',
        });
      },
    );
    const handler = vi.fn();
    setUnauthorizedHandler(handler);

    await expect(
      http.post('/auth/logout', undefined, {
        errorMessageMode: 'none',
        skipUnauthorizedHandler: true,
      }),
    ).rejects.toBeInstanceOf(UnauthorizedException);
    await Promise.resolve();

    expect(handler).not.toHaveBeenCalled();
    expect(showMessage).not.toHaveBeenCalled();
  });

  it('HTTP 403 转换为业务异常并保留稳定错误码', async () => {
    const { http } = createHttp(async (config) => {
      throw new AxiosError('Request failed', undefined, config, undefined, {
        config,
        data: { code: 403, errorCode: 'FORBIDDEN', msg: '没有访问权限' },
        headers: {},
        status: 403,
        statusText: 'Forbidden',
      });
    });

    await expect(http.get('/protected')).rejects.toMatchObject({
      code: 403,
      errorCode: 'FORBIDDEN',
      message: '没有访问权限',
    });
  });

  it('关闭响应转换时仍识别 HTTP 200 业务错误', async () => {
    const { http } = createHttp(async (config) => ({
      config,
      data: { code: 409, errorCode: 'TASK_STALE', msg: '任务已过期' },
      headers: { 'content-type': 'application/json' },
      status: 200,
      statusText: 'OK',
    }));

    await expect(
      http.get('/task', { isTransformResponse: false }),
    ).rejects.toMatchObject({
      code: 409,
      errorCode: 'TASK_STALE',
      message: '任务已过期',
    });
  });

  it('关闭响应转换且成功时原样返回业务载荷', async () => {
    const { http, showMessage } = createHttp(async (config) => ({
      config,
      data: { code: 200, data: { value: 1 }, msg: 'ok' },
      headers: { 'content-type': 'application/json' },
      status: 200,
      statusText: 'OK',
    }));

    await expect(
      http.get('/raw', { isTransformResponse: false }),
    ).resolves.toEqual({ code: 200, data: { value: 1 }, msg: 'ok' });
    expect(showMessage).not.toHaveBeenCalled();
  });

  it('网络错误与超时按提示文案弹出错误消息并保留原始异常', async () => {
    const network = createHttp(async (config) => {
      throw new AxiosError('Network Error', 'ERR_NETWORK', config);
    });
    await expect(network.http.get('/network')).rejects.toBeTruthy();
    expect(network.showMessage).toHaveBeenCalledWith({
      message: 'ui.fallback.http.networkError',
      mode: 'message',
      type: 'error',
    });

    const timeout = createHttp(async (config) => {
      throw new AxiosError(
        'timeout of 1000ms exceeded',
        'ECONNABORTED',
        config,
      );
    });
    await expect(timeout.http.get('/timeout')).rejects.toBeTruthy();
    expect(timeout.showMessage).toHaveBeenCalledWith({
      message: 'ui.fallback.http.requestTimeout',
      mode: 'message',
      type: 'error',
    });
  });

  it('平台级错误交给端侧处理，已处理时不再弹默认提示', async () => {
    const onPlatformError = vi.fn().mockReturnValue(true);
    const { http, showMessage } = createHttp(
      async (config) => ({
        config,
        data: { code: 500, errorCode: 'CLIENT_DISABLED', msg: '客户端已停用' },
        headers: { 'content-type': 'application/json' },
        status: 200,
        statusText: 'OK',
      }),
      { onPlatformError },
    );

    await expect(http.get('/disabled')).rejects.toMatchObject({
      code: 500,
      errorCode: 'CLIENT_DISABLED',
    });
    expect(onPlatformError).toHaveBeenCalledWith({ kind: 'maintenance' });
    expect(showMessage).not.toHaveBeenCalled();

    const unhandled = createHttp(
      async (config) => ({
        config,
        data: { code: 500, errorCode: 'ENTRY_FORBIDDEN', msg: '无入口权限' },
        headers: { 'content-type': 'application/json' },
        status: 200,
        statusText: 'OK',
      }),
      { onPlatformError: vi.fn().mockReturnValue(false) },
    );
    await expect(unhandled.http.get('/entry')).rejects.toMatchObject({
      errorCode: 'ENTRY_FORBIDDEN',
    });
    expect(unhandled.showMessage).toHaveBeenCalledWith({
      message: '无入口权限',
      mode: 'message',
      type: 'error',
    });
  });

  it('setPlatformErrorHandler 可动态替换平台错误处理器', async () => {
    const { http, setPlatformErrorHandler, showMessage } = createHttp(
      async (config) => ({
        config,
        data: { code: 500, errorCode: 'SESSION_REVOKED', msg: '会话被撤销' },
        headers: { 'content-type': 'application/json' },
        status: 200,
        statusText: 'OK',
      }),
    );
    const handler = vi.fn().mockReturnValue(true);
    setPlatformErrorHandler?.(handler);

    await expect(http.get('/revoked')).rejects.toMatchObject({
      errorCode: 'SESSION_REVOKED',
    });
    expect(handler).toHaveBeenCalledWith({ kind: 'clearSession' });
    expect(showMessage).not.toHaveBeenCalled();
  });

  it('原生响应模式成功时返回完整响应，blob 成功时保留原始内容', async () => {
    const { http } = createHttp(async (config) => ({
      config,
      data: { code: 200, data: { id: 1 }, msg: 'ok' },
      headers: { 'content-type': 'application/json' },
      status: 200,
      statusText: 'OK',
    }));
    const native = await http.get('/native', {
      isReturnNativeResponse: true,
    });
    expect(native).toMatchObject({
      data: { code: 200, msg: 'ok' },
      status: 200,
    });

    const blobHttp = createHttp(async (config) => ({
      config,
      data: new Blob([JSON.stringify({ code: 200, data: 'ready' })], {
        type: 'application/json',
      }),
      headers: { 'content-type': 'application/json' },
      status: 200,
      statusText: 'OK',
    }));
    const blobResponse = await blobHttp.http.get('/blob', {
      isReturnNativeResponse: true,
      responseType: 'blob',
    });
    const blob = (blobResponse as { data: Blob }).data;
    await expect(blob.text()).resolves.toBe(
      JSON.stringify({ code: 200, data: 'ready' }),
    );
  });
});
