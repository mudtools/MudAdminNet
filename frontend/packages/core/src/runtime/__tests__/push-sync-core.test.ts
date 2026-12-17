import type { ApplicationRuntime } from '../runtime';
import type { RuntimeSseConnectionOptions } from '../sse';

import { describe, expect, it, vi } from 'vitest';

import { createPushSyncCore } from '../push-sync';

type ConnectionOptions = RuntimeSseConnectionOptions;

function createHarness(options: { accessToken?: null | string } = {}) {
  const connections: {
    close: ReturnType<typeof vi.fn>;
    options: ConnectionOptions;
  }[] = [];
  const createConnection = vi.fn((connectionOptions: ConnectionOptions) => {
    const connection = { close: vi.fn(), options: connectionOptions };
    connections.push(connection);
    return connection;
  });
  let stopHandler: (() => void) | null = null;
  const registerStopHandler = vi.fn((handler: (() => void) | null) => {
    stopHandler = handler;
  });
  const session: { accessToken: null | string } = {
    accessToken:
      options.accessToken === undefined ? 'token' : options.accessToken,
  };
  const runtime = {
    session,
    sse: { createConnection, enabled: true, registerStopHandler },
  } as unknown as ApplicationRuntime;
  const onDictChanged = vi.fn();
  const onExpire = vi.fn();
  const onKicked = vi.fn();
  const onMessage = vi.fn();
  const core = createPushSyncCore({
    onDictChanged,
    onExpire,
    onKicked,
    onMessage,
    runtime,
  });

  return {
    connections,
    core,
    createConnection,
    onDictChanged,
    onExpire,
    onKicked,
    onMessage,
    registerStopHandler,
    runtime,
    session,
    stopFromRuntime() {
      stopHandler?.();
    },
  };
}

describe('createPushSyncCore', () => {
  it('缺少访问令牌或已销毁时不建连', () => {
    const harness = createHarness({ accessToken: null });
    harness.core.start();
    expect(harness.createConnection).not.toHaveBeenCalled();

    harness.session.accessToken = 'token';
    harness.core.start();
    expect(harness.createConnection).toHaveBeenCalledOnce();

    harness.core.destroy();
    harness.core.start();
    expect(harness.createConnection).toHaveBeenCalledOnce();
    expect(harness.registerStopHandler).toHaveBeenLastCalledWith(null);
  });

  it('离线时按端侧注入的判断拒绝建连', () => {
    const harness = createHarness();
    let online = false;
    const runtime = {
      session: harness.session,
      sse: {
        createConnection: harness.createConnection,
        enabled: true,
        registerStopHandler: harness.registerStopHandler,
      },
    } as unknown as ApplicationRuntime;
    const core = createPushSyncCore({
      isOnline: () => online,
      onExpire: vi.fn(),
      runtime,
    });

    core.start();
    expect(harness.createConnection).not.toHaveBeenCalled();

    online = true;
    core.start();
    expect(harness.createConnection).toHaveBeenCalledOnce();
    core.destroy();
  });

  it('revoked 只触发一次会话失效清理，并关闭当前连接', () => {
    const harness = createHarness();
    harness.core.start();
    const connection = harness.connections[0];

    connection?.options.onEvent({ data: '{}', event: 'revoked' });
    connection?.options.onEvent({ data: '{}', event: 'revoked' });

    expect(connection?.close).toHaveBeenCalledOnce();
    expect(harness.onExpire).toHaveBeenCalledOnce();
    expect(harness.onKicked).not.toHaveBeenCalled();
    expect(harness.onMessage).not.toHaveBeenCalled();
    harness.core.destroy();
  });

  it('kicked 只停本端连接并透出原因，不触发会话失效', () => {
    const harness = createHarness();
    harness.core.start();
    const connection = harness.connections[0];

    connection?.options.onEvent({
      data: JSON.stringify({ reason: 'connection-replaced' }),
      event: 'kicked',
    });

    expect(connection?.close).toHaveBeenCalledOnce();
    expect(harness.onKicked).toHaveBeenCalledWith('connection-replaced');
    expect(harness.onExpire).not.toHaveBeenCalled();
    expect(harness.session.accessToken).toBe('token');
    harness.core.destroy();
  });

  it('业务帧校验后分发，非 JSON 与未知控制帧丢弃', () => {
    const harness = createHarness();
    harness.core.start();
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
    harness.core.destroy();
  });

  it('字典变更帧解析后分发，非法负载丢弃', () => {
    const harness = createHarness();
    harness.core.start();
    const options = harness.connections[0]?.options;

    options?.onEvent({ data: 'not-json', event: 'dict-changed' });
    options?.onEvent({ data: '{}', event: 'dict-changed' });
    expect(harness.onDictChanged).not.toHaveBeenCalled();

    options?.onEvent({
      data: JSON.stringify({ types: ['sys_normal'], version: '7' }),
      event: 'dict-changed',
    });
    expect(harness.onDictChanged).toHaveBeenCalledWith(['sys_normal'], 7);

    options?.onEvent({
      data: JSON.stringify({ types: [], version: '' }),
      event: 'dict-changed',
    });
    expect(harness.onDictChanged).toHaveBeenLastCalledWith([], undefined);
    harness.core.destroy();
  });

  it('运行时停听钩子关闭连接，connected 反映连接存活', () => {
    const harness = createHarness();
    harness.core.start();
    expect(harness.core.connected()).toBe(true);

    harness.stopFromRuntime();

    expect(harness.connections[0]?.close).toHaveBeenCalledOnce();
    expect(harness.core.connected()).toBe(false);
    expect(harness.session.accessToken).toBe('token');
    harness.core.destroy();
  });
});
