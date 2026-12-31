import type { SseEvent } from '../parse';

import { BusinessException, UnauthorizedException } from '@mud/contracts/http';
import { describe, expect, it, vi } from 'vitest';

import { createSseConnection } from '../connection';

/** 构造流式响应替身：所有 chunk 依次进入同一个 ReadableStream */
function streamResponse(
  chunks: string[],
  status = 200,
  contentType = 'text/event-stream; charset=utf-8',
): Response {
  const encoder = new TextEncoder();
  const body = new ReadableStream<Uint8Array>({
    start(controller) {
      for (const chunk of chunks) {
        controller.enqueue(encoder.encode(chunk));
      }
      controller.close();
    },
  });

  return {
    body,
    headers: new Headers({ 'content-type': contentType }),
    ok: status >= 200 && status < 300,
    status,
    text: () => Promise.resolve(chunks.join('')),
  } as unknown as Response;
}

/** 永不 resolve 的退避：避免测试退出后仍有计时器 */
const neverSleep = () => new Promise<void>(() => {});

describe('createSseConnection', () => {
  it('按帧回调事件（跨 chunk 切割也能拼装完整帧）', async () => {
    const received: SseEvent[] = [];
    const connection = createSseConnection({
      fetchImpl: async () =>
        streamResponse([
          'event: mess',
          'age\ndata: {"type":"message","message":"hi"}\n',
          '\n',
        ]),
      onEvent: (event) => received.push(event),
      sleepImpl: neverSleep,
      url: '/resource/message',
    });

    await vi.waitFor(() => {
      expect(received).toHaveLength(1);
    });
    expect(received[0]?.event).toBe('message');
    expect(received[0]?.data).toContain('"hi"');

    connection.close();
    expect(connection.closed).toBe(true);
  });

  it('请求头携带 Authorization 且不在 URL 中', async () => {
    const seen: RequestInit[] = [];
    const connection = createSseConnection({
      fetchImpl: async (_input, init) => {
        seen.push(init ?? {});
        return streamResponse([]);
      },
      headers: { Authorization: 'Bearer token-value' },
      onEvent: () => {},
      sleepImpl: neverSleep,
      url: '/resource/message?clientid=cid',
    });

    await vi.waitFor(() => {
      expect(seen).toHaveLength(1);
    });
    expect(seen[0]?.headers).toMatchObject({
      Accept: 'text/event-stream',
      Authorization: 'Bearer token-value',
    });

    connection.close();
  });

  it('断流后按 1s/2s/4s/8s 指数退避重连', async () => {
    const delays: number[] = [];
    let connection: null | { close: () => void } = null;

    connection = createSseConnection({
      fetchImpl: async () => streamResponse([]),
      onEvent: () => {},
      sleepImpl: async (ms) => {
        delays.push(ms);
        if (delays.length >= 4) {
          connection?.close();
        }
      },
      url: '/resource/message',
    });

    await vi.waitFor(() => {
      expect(delays.length).toBeGreaterThanOrEqual(4);
    });
    expect(delays.slice(0, 4)).toEqual([1000, 2000, 4000, 8000]);
  });

  it('401 抛未登录异常并停止重连', async () => {
    let calls = 0;
    const errors: unknown[] = [];
    const sleep = vi.fn(neverSleep);
    createSseConnection({
      fetchImpl: async () => {
        calls += 1;
        return streamResponse([], 401);
      },
      onError: (error) => errors.push(error),
      onEvent: () => {},
      sleepImpl: sleep,
      url: '/resource/message',
    });

    await vi.waitFor(() => expect(errors).toHaveLength(1));
    expect(errors[0]).toBeInstanceOf(UnauthorizedException);
    expect(calls).toBe(1);
    expect(sleep).not.toHaveBeenCalled();
  });

  it('403 抛业务异常并保留稳定错误码后停止重连', async () => {
    let calls = 0;
    const errors: unknown[] = [];
    const sleep = vi.fn(neverSleep);
    createSseConnection({
      fetchImpl: async () => {
        calls += 1;
        return streamResponse(
          [
            JSON.stringify({
              code: 403,
              errorCode: 'SSE_FORBIDDEN',
              msg: '无权连接',
            }),
          ],
          403,
          'application/json',
        );
      },
      onError: (error) => errors.push(error),
      onEvent: () => {},
      sleepImpl: sleep,
      url: '/resource/message',
    });

    await vi.waitFor(() => expect(errors).toHaveLength(1));
    expect(errors[0]).toBeInstanceOf(BusinessException);
    expect(errors[0]).toMatchObject({
      code: 403,
      errorCode: 'SSE_FORBIDDEN',
      message: '无权连接',
    });
    expect(calls).toBe(1);
    expect(sleep).not.toHaveBeenCalled();
  });

  it('HTTP 200 非事件流中的 401 业务码停止重连', async () => {
    let calls = 0;
    const errors: unknown[] = [];
    const sleep = vi.fn(neverSleep);
    createSseConnection({
      fetchImpl: async () => {
        calls += 1;
        return streamResponse(
          [JSON.stringify({ code: 401, msg: '登录状态已失效' })],
          200,
          'application/json',
        );
      },
      onError: (error) => errors.push(error),
      onEvent: () => {},
      sleepImpl: sleep,
      url: '/resource/message',
    });

    await vi.waitFor(() => expect(errors).toHaveLength(1));
    expect(errors[0]).toBeInstanceOf(UnauthorizedException);
    expect(calls).toBe(1);
    expect(sleep).not.toHaveBeenCalled();
  });

  it('close 后停止发起连接', async () => {
    let calls = 0;
    const connection = createSseConnection({
      fetchImpl: async () => {
        calls += 1;
        return streamResponse([]);
      },
      onEvent: () => {},
      sleepImpl: neverSleep,
      url: '/resource/message',
    });

    connection.close();
    const afterClose = calls;

    await new Promise((resolve) => {
      setTimeout(resolve, 20);
    });
    expect(calls).toBe(afterClose);
    expect(calls).toBeLessThanOrEqual(1);
  });

  it('连接成功时触发 onOpen（用于补拉断线消息）', async () => {
    const onOpen = vi.fn();
    const connection = createSseConnection({
      fetchImpl: async () => streamResponse([]),
      onEvent: () => {},
      onOpen,
      sleepImpl: neverSleep,
      url: '/resource/message',
    });

    await vi.waitFor(() => {
      expect(onOpen).toHaveBeenCalledTimes(1);
    });
    connection.close();
  });

  it('HTTP 200 但非事件流时只告警一次并按退避重试', async () => {
    const errors: Error[] = [];
    const delays: number[] = [];
    const onOpen = vi.fn();
    let calls = 0;
    let connection: null | { close: () => void } = null;

    connection = createSseConnection({
      fetchImpl: async () => {
        calls += 1;
        return streamResponse(
          [
            JSON.stringify({
              code: 500,
              errorCode: 'SSE_DISABLED',
              msg: '推送功能未启用',
            }),
          ],
          200,
          'application/json; charset=utf-8',
        );
      },
      onError: (error) => errors.push(error as Error),
      onEvent: () => {},
      onOpen,
      sleepImpl: async (ms) => {
        delays.push(ms);
        if (delays.length >= 3) {
          connection?.close();
        }
      },
      url: '/resource/message',
    });

    await vi.waitFor(() => {
      expect(delays.length).toBeGreaterThanOrEqual(3);
    });

    // 业务错误体不得当作连接成功，也不重复告警（推送关闭时控制台只出现一条）
    expect(onOpen).not.toHaveBeenCalled();
    expect(errors).toHaveLength(1);
    expect(errors[0]).toBeInstanceOf(BusinessException);
    expect(errors[0]).toMatchObject({
      code: 500,
      errorCode: 'SSE_DISABLED',
      message: '推送功能未启用',
    });
    expect(calls).toBeGreaterThanOrEqual(3);
    expect(delays.slice(0, 3)).toEqual([1000, 2000, 4000]);
  });

  it('只收到心跳注释帧也算连接存活，退避间隔回到初始值', async () => {
    const delays: number[] = [];
    let calls = 0;
    let connection: null | { close: () => void } = null;
    connection = createSseConnection({
      fetchImpl: async () => {
        calls += 1;
        // 第一次无任何数据（视为未成功），第二次仅心跳注释帧
        return calls === 1
          ? streamResponse([])
          : streamResponse([': heartbeat\n\n']);
      },
      onEvent: () => {},
      sleepImpl: async (ms) => {
        delays.push(ms);
        if (delays.length >= 2) {
          connection?.close();
        }
      },
      url: '/resource/message',
    });

    await vi.waitFor(() => {
      expect(delays.length).toBeGreaterThanOrEqual(2);
    });
    expect(delays.slice(0, 2)).toEqual([1000, 1000]);
    connection?.close();
  });

  it('close 会立即清理退避等待，不再遗留休眠定时器', async () => {
    vi.useFakeTimers();
    try {
      let calls = 0;
      const connection = createSseConnection({
        fetchImpl: async () => {
          calls += 1;
          return streamResponse([]);
        },
        initialDelayMs: 10_000,
        onEvent: () => {},
        url: '/resource/message',
      });
      await vi.advanceTimersByTimeAsync(0);
      expect(calls).toBe(1);
      expect(vi.getTimerCount()).toBeGreaterThan(0);

      connection.close();
      expect(vi.getTimerCount()).toBe(0);
      await vi.advanceTimersByTimeAsync(30_000);
      expect(calls).toBe(1);
    } finally {
      vi.useRealTimers();
    }
  });
});
