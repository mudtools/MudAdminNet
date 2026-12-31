import type { ApplicationRuntime } from '@mud/core';

import { createPushSync } from '@/services/push-sync';
import { createAppEventBus } from '@/utils/event-bus';
import { describe, expect, it, vi } from 'vitest';

describe('SSE 会话事件', () => {
  it('kicked 只停止本端连接并提示，不触发登出', () => {
    const close = vi.fn();
    const createConnection = vi.fn(
      (
        _options: Parameters<ApplicationRuntime['sse']['createConnection']>[0],
      ) => ({
        close,
      }),
    );
    const runtime = {
      session: { accessToken: 'token' },
      sse: {
        createConnection,
        enabled: true,
        registerStopHandler: vi.fn(),
      },
    } as unknown as ApplicationRuntime;
    const onExpire = vi.fn();
    const onKicked = vi.fn();
    const sync = createPushSync({
      eventBus: createAppEventBus(),
      onExpire,
      onKicked,
      runtime,
    });

    sync.start();
    const options = createConnection.mock.calls[0]?.[0];
    options?.onEvent({
      data: '{}',
      event: 'kicked',
    } as Parameters<NonNullable<typeof options>['onEvent']>[0]);

    expect(close).toHaveBeenCalledTimes(1);
    expect(onKicked).toHaveBeenCalledTimes(1);
    expect(onExpire).not.toHaveBeenCalled();
    expect(runtime.session.accessToken).toBe('token');
    sync.destroy();
  });

  it('revoked 才触发会话失效处理', () => {
    const createConnection = vi.fn(
      (
        _options: Parameters<ApplicationRuntime['sse']['createConnection']>[0],
      ) => ({
        close: vi.fn(),
      }),
    );
    const runtime = {
      session: { accessToken: 'token' },
      sse: {
        createConnection,
        enabled: true,
        registerStopHandler: vi.fn(),
      },
    } as unknown as ApplicationRuntime;
    const onExpire = vi.fn();
    const sync = createPushSync({
      eventBus: createAppEventBus(),
      onExpire,
      runtime,
    });

    sync.start();
    const options = createConnection.mock.calls[0]?.[0];
    options?.onEvent({
      data: '{}',
      event: 'revoked',
    } as Parameters<NonNullable<typeof options>['onEvent']>[0]);

    expect(onExpire).toHaveBeenCalledTimes(1);
    sync.destroy();
  });

  it('push:token 接入设备令牌上报且成功后可清理待重试令牌', async () => {
    const reportPushToken = vi.fn().mockResolvedValue(undefined);
    const notify = vi.fn();
    const runtime = {
      session: { accessToken: 'token' },
      sse: {
        createConnection: vi.fn(() => ({ close: vi.fn() })),
        enabled: true,
        registerStopHandler: vi.fn(),
      },
    } as unknown as ApplicationRuntime;
    const eventBus = createAppEventBus();
    const sync = createPushSync({
      eventBus,
      isOnline: () => true,
      notify,
      onExpire: vi.fn(),
      reportPushToken,
      runtime,
    });

    eventBus.emit('push:token', ' native-push-token ');
    await sync.retryPushToken();
    await sync.retryPushToken();

    expect(reportPushToken).toHaveBeenCalledTimes(1);
    expect(reportPushToken).toHaveBeenCalledWith('native-push-token');
    expect(sync.getPushToken()).toBe('native-push-token');
    expect(notify).not.toHaveBeenCalled();
    expect(window.localStorage.length).toBe(0);
    sync.destroy();
    expect(sync.getPushToken()).toBeUndefined();
  });

  it('断网时保留令牌，联网上报失败后重试同一令牌且提示不泄露令牌', async () => {
    let online = false;
    const reportPushToken = vi
      .fn()
      .mockRejectedValueOnce(new Error('上报失败 native-push-token'))
      .mockResolvedValueOnce(undefined);
    const notify = vi.fn();
    const runtime = {
      session: { accessToken: 'token' },
      sse: {
        createConnection: vi.fn(() => ({ close: vi.fn() })),
        enabled: true,
        registerStopHandler: vi.fn(),
      },
    } as unknown as ApplicationRuntime;
    const eventBus = createAppEventBus();
    const sync = createPushSync({
      eventBus,
      isOnline: () => online,
      notify,
      onExpire: vi.fn(),
      reportPushToken,
      runtime,
    });

    eventBus.emit('push:token', 'native-push-token');
    await sync.retryPushToken();
    expect(reportPushToken).not.toHaveBeenCalled();

    online = true;
    eventBus.emit('network:change', true);
    await sync.retryPushToken();
    expect(reportPushToken).toHaveBeenCalledTimes(1);
    expect(notify).toHaveBeenCalledWith({
      message: '设备推送令牌上报失败，已保留待重试；站内信仍可使用。',
      type: 'fail',
    });
    expect(JSON.stringify(notify.mock.calls)).not.toContain(
      'native-push-token',
    );

    await sync.retryPushToken();
    await sync.retryPushToken();
    expect(reportPushToken).toHaveBeenCalledTimes(2);
    expect(reportPushToken.mock.calls[1]?.[0]).toBe('native-push-token');
    sync.destroy();
  });

  it('未登录时延迟上报，登录后继续使用内存中的真实令牌', async () => {
    const accessToken = { value: null as null | string };
    const reportPushToken = vi.fn().mockResolvedValue(undefined);
    const runtime = {
      session: {
        get accessToken() {
          return accessToken.value;
        },
      },
      sse: {
        createConnection: vi.fn(() => ({ close: vi.fn() })),
        enabled: true,
        registerStopHandler: vi.fn(),
      },
    } as unknown as ApplicationRuntime;
    const eventBus = createAppEventBus();
    const sync = createPushSync({
      eventBus,
      isOnline: () => true,
      onExpire: vi.fn(),
      reportPushToken,
      runtime,
    });

    eventBus.emit('push:token', '   ');
    eventBus.emit('push:token', ' native-push-token ');
    await sync.retryPushToken();

    expect(reportPushToken).not.toHaveBeenCalled();
    expect(sync.getPushToken()).toBe('native-push-token');

    accessToken.value = 'token';
    eventBus.emit('session:changed', true);
    await sync.retryPushToken();

    expect(reportPushToken).toHaveBeenCalledTimes(1);
    expect(reportPushToken).toHaveBeenCalledWith('native-push-token');
    sync.destroy();
  });

  it('退出等待在途上报结束，避免注销后令牌又被登记', async () => {
    let finishReport: (() => void) | undefined;
    const reportPushToken = vi.fn(
      () =>
        new Promise<void>((resolve) => {
          finishReport = resolve;
        }),
    );
    const runtime = {
      session: { accessToken: 'token' },
      sse: {
        createConnection: vi.fn(() => ({ close: vi.fn() })),
        enabled: true,
        registerStopHandler: vi.fn(),
      },
    } as unknown as ApplicationRuntime;
    const eventBus = createAppEventBus();
    const sync = createPushSync({
      eventBus,
      onExpire: vi.fn(),
      reportPushToken,
      runtime,
    });

    eventBus.emit('push:token', 'native-push-token');
    const waiting = sync.waitForPushTokenReport();
    let completed = false;
    void waiting.then(() => {
      completed = true;
    });
    await Promise.resolve();

    expect(completed).toBe(false);
    finishReport?.();
    await waiting;
    expect(completed).toBe(true);
    sync.destroy();
  });

  it('会话关闭时丢弃待上报令牌，避免跨账号上报', async () => {
    let online = false;
    const reportPushToken = vi.fn().mockResolvedValue(undefined);
    const runtime = {
      session: { accessToken: 'token' },
      sse: {
        createConnection: vi.fn(() => ({ close: vi.fn() })),
        enabled: true,
        registerStopHandler: vi.fn(),
      },
    } as unknown as ApplicationRuntime;
    const eventBus = createAppEventBus();
    const sync = createPushSync({
      eventBus,
      isOnline: () => online,
      onExpire: vi.fn(),
      reportPushToken,
      runtime,
    });

    eventBus.emit('push:token', 'old-account-token');
    expect(sync.getPushToken()).toBe('old-account-token');
    eventBus.emit('session:changed', false);
    expect(sync.getPushToken()).toBeUndefined();
    online = true;
    eventBus.emit('session:changed', true);
    await sync.retryPushToken();

    expect(reportPushToken).not.toHaveBeenCalled();
    sync.destroy();
  });

  it('上报在途期间到达的新令牌会继续补发，不被旧任务吞掉', async () => {
    let finishFirst: (() => void) | undefined;
    const reportPushToken = vi
      .fn()
      .mockImplementationOnce(
        () =>
          new Promise<void>((resolve) => {
            finishFirst = resolve;
          }),
      )
      .mockResolvedValueOnce(undefined);
    const runtime = {
      session: { accessToken: 'token' },
      sse: {
        createConnection: vi.fn(() => ({ close: vi.fn() })),
        enabled: true,
        registerStopHandler: vi.fn(),
      },
    } as unknown as ApplicationRuntime;
    const eventBus = createAppEventBus();
    const sync = createPushSync({
      eventBus,
      isOnline: () => true,
      onExpire: vi.fn(),
      reportPushToken,
      runtime,
    });

    eventBus.emit('push:token', 'token-1');
    await Promise.resolve();
    expect(reportPushToken).toHaveBeenCalledTimes(1);
    expect(reportPushToken).toHaveBeenCalledWith('token-1');

    eventBus.emit('push:token', 'token-2');
    expect(sync.getPushToken()).toBe('token-2');
    expect(reportPushToken).toHaveBeenCalledTimes(1);

    finishFirst?.();
    await new Promise((resolve) => setTimeout(resolve, 0));

    expect(reportPushToken).toHaveBeenCalledTimes(2);
    expect(reportPushToken).toHaveBeenNthCalledWith(2, 'token-2');
    expect(sync.getPushToken()).toBe('token-2');
    await sync.retryPushToken();
    expect(reportPushToken).toHaveBeenCalledTimes(2);
    sync.destroy();
  });
});
