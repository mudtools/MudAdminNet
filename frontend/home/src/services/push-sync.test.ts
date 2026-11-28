import type { ApplicationRuntime } from '@mud/core';

import { afterEach, describe, expect, it, vi } from 'vitest';

import { createPushSync } from './push-sync';

type ConnectionOptions = Parameters<
  ApplicationRuntime['sse']['createConnection']
>[0];

function createHarness() {
  const connections: {
    close: ReturnType<typeof vi.fn>;
    options: ConnectionOptions;
  }[] = [];
  const createConnection = vi.fn((options: ConnectionOptions) => {
    const connection = { close: vi.fn(), options };
    connections.push(connection);
    return connection;
  });
  let stopHandler: (() => void) | null = null;
  const registerStopHandler = vi.fn((handler: (() => void) | null) => {
    stopHandler = handler;
  });
  const runtime = {
    session: { accessToken: 'biz-token' },
    sse: {
      createConnection,
      enabled: true,
      registerStopHandler,
    },
  } as unknown as ApplicationRuntime;
  const onExpire = vi.fn().mockResolvedValue(undefined);
  const onKicked = vi.fn();
  const onMessage = vi.fn();
  let online = true;
  const sync = createPushSync({
    isOnline: () => online,
    onExpire,
    onKicked,
    onMessage,
    runtime,
  });

  return {
    connections,
    createConnection,
    onExpire,
    onKicked,
    onMessage,
    registerStopHandler,
    runtime,
    setOnline(value: boolean) {
      online = value;
    },
    stopFromRuntime() {
      stopHandler?.();
    },
    sync,
  };
}

const harnesses: ReturnType<typeof createHarness>[] = [];

function setup() {
  const harness = createHarness();
  harnesses.push(harness);
  return harness;
}

afterEach(() => {
  for (const harness of harnesses.splice(0)) harness.sync.destroy();
});

describe('业务端 SSE 生命周期', () => {
  it('登录令牌就绪后建连，主动停听只关闭当前连接', () => {
    const harness = setup();
    harness.runtime.session.accessToken = null;
    harness.sync.start();
    expect(harness.createConnection).not.toHaveBeenCalled();

    harness.runtime.session.accessToken = 'biz-token';
    harness.sync.start();
    expect(harness.createConnection).toHaveBeenCalledOnce();

    harness.stopFromRuntime();
    expect(harness.connections[0]?.close).toHaveBeenCalledOnce();
    expect(harness.runtime.session.accessToken).toBe('biz-token');
  });

  it('kicked 仅停推送并保留会话，不得触发失效清理', () => {
    const harness = setup();
    harness.sync.start();

    harness.connections[0]?.options.onEvent({
      data: JSON.stringify({ reason: 'connection-replaced' }),
      event: 'kicked',
    });

    expect(harness.connections[0]?.close).toHaveBeenCalledOnce();
    expect(harness.onKicked).toHaveBeenCalledWith('connection-replaced');
    expect(harness.onExpire).not.toHaveBeenCalled();
    expect(harness.onMessage).not.toHaveBeenCalled();
    expect(harness.runtime.session.accessToken).toBe('biz-token');
  });

  it('revoked 关闭连接并仅执行本地失效清理', () => {
    const harness = setup();
    harness.sync.start();

    harness.connections[0]?.options.onEvent({
      data: JSON.stringify({ reason: 'token-expired' }),
      event: 'revoked',
    });

    expect(harness.connections[0]?.close).toHaveBeenCalledOnce();
    expect(harness.onExpire).toHaveBeenCalledOnce();
    expect(harness.onKicked).not.toHaveBeenCalled();
  });

  it('业务帧校验后分发，未知控制帧忽略', () => {
    const harness = setup();
    harness.sync.start();
    const options = harness.connections[0]?.options;

    options?.onEvent({ data: 'not-json', event: 'message' });
    options?.onEvent({ data: '{}', event: 'reserved' });
    expect(harness.onMessage).not.toHaveBeenCalled();

    options?.onEvent({
      data: JSON.stringify({
        message: '待办已更新',
        messageId: '1',
        source: 'workflow',
        timestamp: 1,
        type: 'message',
      }),
      event: 'message',
    });
    expect(harness.onMessage).toHaveBeenCalledWith(
      expect.objectContaining({ message: '待办已更新', messageId: '1' }),
    );
  });

  it('连接仍然存活时 pageshow 不重复建连', () => {
    const harness = setup();
    harness.sync.start();
    expect(harness.createConnection).toHaveBeenCalledTimes(1);

    window.dispatchEvent(new Event('pageshow'));

    expect(harness.createConnection).toHaveBeenCalledTimes(1);
  });

  it('断网和页面隐藏停连，恢复后重建，销毁后移除全部监听', () => {
    const harness = setup();
    harness.sync.start();

    harness.setOnline(false);
    window.dispatchEvent(new Event('offline'));
    expect(harness.connections[0]?.close).toHaveBeenCalledOnce();

    harness.setOnline(true);
    window.dispatchEvent(new Event('online'));
    expect(harness.createConnection).toHaveBeenCalledTimes(2);

    window.dispatchEvent(new Event('pagehide'));
    expect(harness.connections[1]?.close).toHaveBeenCalledOnce();
    window.dispatchEvent(new Event('pageshow'));
    expect(harness.createConnection).toHaveBeenCalledTimes(3);

    harness.sync.destroy();
    expect(harness.connections[2]?.close).toHaveBeenCalledOnce();
    expect(harness.registerStopHandler).toHaveBeenLastCalledWith(null);

    window.dispatchEvent(new Event('online'));
    window.dispatchEvent(new Event('pageshow'));
    harness.sync.start();
    expect(harness.createConnection).toHaveBeenCalledTimes(3);
  });
});
