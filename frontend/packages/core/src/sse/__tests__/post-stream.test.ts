import { describe, expect, it, vi } from 'vitest';

import { postSseStream } from '../post-stream';

const encoder = new TextEncoder();

/** 构造流式响应（按 chunk 顺序下发，模拟半帧跨包） */
function streamResponse(
  chunks: string[],
  status = 200,
  contentType = 'text/event-stream',
) {
  const stream = new ReadableStream<Uint8Array>({
    start(controller) {
      for (const chunk of chunks) {
        controller.enqueue(encoder.encode(chunk));
      }
      controller.close();
    },
  });

  return {
    ok: status >= 200 && status < 300,
    status,
    body: stream,
    headers: new Headers({ 'content-type': contentType }),
    text: async () => chunks.join(''),
  } as unknown as Response;
}

describe('postSseStream', () => {
  it('应以 POST + JSON 请求体发起并跨 chunk 拼帧', async () => {
    const fetchImpl = vi.fn(async (_url: string, init?: RequestInit) => {
      expect(init?.method).toBe('POST');
      expect((init?.headers as Record<string, string>).Accept).toBe(
        'text/event-stream',
      );
      expect((init?.headers as Record<string, string>).Authorization).toBe(
        'Bearer token',
      );
      expect(init?.body).toBe(
        JSON.stringify({
          sessionId: null,
          messages: [{ role: 'user', content: '你好' }],
        }),
      );
      return streamResponse([
        'event: message\ndata: {"sessionId":"s1","delta":"你',
        '好","done":false}\n\nevent: message\ndata: {"sessionId":"s1","delta":"世界","done":false}\n\n',
        'event: done\ndata: [DONE]\n\n',
      ]);
    });

    const events: string[] = [];
    const signal = new AbortController().signal;

    await postSseStream({
      url: '/ai/chat/stream',
      body: { sessionId: null, messages: [{ role: 'user', content: '你好' }] },
      headers: { Authorization: 'Bearer token' },
      signal,
      fetchImpl: fetchImpl as unknown as typeof fetch,
      onEvent: (event) => events.push(event.data),
    });

    expect(events).toEqual([
      '{"sessionId":"s1","delta":"你好","done":false}',
      '{"sessionId":"s1","delta":"世界","done":false}',
      '[DONE]',
    ]);
  });

  it('HTTP 200 但非事件流（限流/未启用）应抛业务错误文案', async () => {
    const fetchImpl = vi.fn(async () =>
      streamResponse(
        [JSON.stringify({ code: 500, msg: '访问过于频繁，请稍候再试' })],
        200,
        'application/json',
      ),
    );

    await expect(
      postSseStream({
        url: '/ai/chat/stream',
        body: {},
        fetchImpl: fetchImpl as unknown as typeof fetch,
        onEvent: () => {},
      }),
    ).rejects.toThrow('访问过于频繁，请稍候再试');
  });

  it('登录失效应带业务码 401 抛出，供调用方交回全局登出', async () => {
    const fetchImpl = vi.fn(async () =>
      streamResponse(
        [JSON.stringify({ code: 401, msg: '未登录或登录已过期' })],
        200,
        'application/json',
      ),
    );

    await expect(
      postSseStream({
        url: '/ai/chat/stream',
        body: {},
        fetchImpl: fetchImpl as unknown as typeof fetch,
        onEvent: () => {},
      }),
    ).rejects.toMatchObject({
      code: 401,
      message: '未登录或登录已过期',
      name: 'SseStreamError',
    });
  });

  it('HTTP 非 2xx 应抛后端 msg，缺失时回落状态码提示', async () => {
    const withMessage = vi.fn(async () =>
      streamResponse(
        [JSON.stringify({ code: 403, msg: '没有访问权限' })],
        403,
        'application/json',
      ),
    );
    await expect(
      postSseStream({
        url: '/ai/chat/stream',
        fetchImpl: withMessage as unknown as typeof fetch,
        onEvent: () => {},
      }),
    ).rejects.toThrow('没有访问权限');

    const withoutMessage = vi.fn(async () =>
      streamResponse([], 502, 'text/plain'),
    );
    await expect(
      postSseStream({
        url: '/ai/chat/stream',
        fetchImpl: withoutMessage as unknown as typeof fetch,
        onEvent: () => {},
      }),
    ).rejects.toThrow('HTTP 502');
  });

  it('中断信号应透传到 fetch（停止生成）', async () => {
    const controller = new AbortController();
    const fetchImpl = vi.fn(
      async (_url: string, init?: RequestInit) =>
        new Promise<Response>((_resolve, reject) => {
          init?.signal?.addEventListener('abort', () => {
            reject(
              new DOMException('The operation was aborted.', 'AbortError'),
            );
          });
        }),
    );

    const task = postSseStream({
      url: '/ai/chat/stream',
      signal: controller.signal,
      fetchImpl: fetchImpl as unknown as typeof fetch,
      onEvent: () => {},
    });

    controller.abort();

    await expect(task).rejects.toMatchObject({ name: 'AbortError' });
  });

  it('响应缺少 content-type 时仍按事件流读取', async () => {
    const events: string[] = [];
    const fetchImpl = vi.fn(async () =>
      streamResponse(['data: {"done":true}\n\n'], 200, ''),
    );

    await postSseStream({
      url: '/ai/chat/stream',
      fetchImpl: fetchImpl as unknown as typeof fetch,
      onEvent: (event) => events.push(event.data),
    });
    expect(events).toEqual(['{"done":true}']);
  });

  it('无响应体时抛出当前浏览器不支持流式响应', async () => {
    const fetchImpl = vi.fn(
      async () =>
        ({
          body: null,
          headers: new Headers({ 'content-type': 'text/event-stream' }),
          ok: true,
          status: 200,
          text: async () => '',
        }) as unknown as Response,
    );

    await expect(
      postSseStream({
        url: '/ai/chat/stream',
        fetchImpl: fetchImpl as unknown as typeof fetch,
        onEvent: () => {},
      }),
    ).rejects.toThrow('当前浏览器不支持流式响应');
  });

  it('非事件流响应且无 JSON 错误体时给出兜底提示', async () => {
    const fetchImpl = vi.fn(async () =>
      streamResponse(['<html>gateway</html>'], 200, 'text/html'),
    );

    await expect(
      postSseStream({
        url: '/ai/chat/stream',
        fetchImpl: fetchImpl as unknown as typeof fetch,
        onEvent: () => {},
      }),
    ).rejects.toMatchObject({
      code: undefined,
      message: '服务端未返回事件流',
      name: 'SseStreamError',
    });
  });

  it('网络失败原样抛出异常', async () => {
    const fetchImpl = vi.fn(async () => {
      throw new TypeError('failed to fetch');
    });

    await expect(
      postSseStream({
        url: '/ai/chat/stream',
        fetchImpl: fetchImpl as unknown as typeof fetch,
        onEvent: () => {},
      }),
    ).rejects.toThrow('failed to fetch');
  });
});
