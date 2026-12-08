import { describe, expect, it, vi } from 'vitest';

import { createRuntimeSse } from '../sse.js';

describe('SSE 建连与令牌续期', () => {
  it('首次建连用当前令牌，退避重连前重新取令牌（休眠唤醒后不会被 401 停连）', async () => {
    let token = 'stale-token';
    const requests: { headers?: Record<string, string> }[] = [];
    const sse = createRuntimeSse({
      apiBaseUrl: 'https://api.example.test',
      clientId: 'mud-admin-2026',
      connectionId: 'connection-1',
      enabled: true,
      // 续期成功后本端令牌发生变化（真实实现里由 createTokenRefresher 完成）
      ensureFreshToken: async () => {
        token = 'fresh-token';
        return 'ok';
      },
      getAccessToken: () => token,
    });

    const connection = sse.createConnection({
      fetchImpl: async (_input, init) => {
        requests.push({ headers: init?.headers as Record<string, string> });
        if (requests.length === 1) {
          throw new TypeError('Network Error');
        }
        // 第二次起保持连接打开（不再进入下一轮重连），便于断言请求头
        return await new Promise<Response>(() => {});
      },
      onEvent: () => {},
      // 让出一轮宏任务：否则断流重连会变成纯微任务热循环，waitFor 永远等不到
      sleepImpl: async () => {
        await new Promise((resolve) => {
          setTimeout(resolve, 0);
        });
      },
    });

    await vi.waitFor(() => expect(requests).toHaveLength(2));

    expect(requests[0]?.headers?.Authorization).toBe('Bearer stale-token');
    expect(requests[1]?.headers?.Authorization).toBe('Bearer fresh-token');

    connection.close();
  });
});
