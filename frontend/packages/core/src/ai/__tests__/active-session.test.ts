import { describe, expect, it, vi } from 'vitest';

import {
  clearActiveAiSession,
  readActiveAiSession,
  writeActiveAiSession,
} from '../active-session';

function memoryStorage(initial: Record<string, string> = {}) {
  const data = new Map(Object.entries(initial));
  return {
    getItem: (key: string) => data.get(key) ?? null,
    removeItem: (key: string) => {
      data.delete(key);
    },
    setItem: (key: string, value: string) => {
      data.set(key, value);
    },
    data,
  };
}

describe('active ai session snapshot', () => {
  it('写入后可原样读回会话定位与绑定元数据', () => {
    const storage = memoryStorage();
    writeActiveAiSession(
      {
        agentId: 7,
        modelKey: 'm1',
        savedAt: 123,
        scopeId: null,
        scopeKind: 'agent',
        sessionId: 's1',
      },
      storage,
    );

    expect(readActiveAiSession(storage)).toEqual({
      agentId: 7,
      modelKey: 'm1',
      savedAt: 123,
      scopeId: null,
      scopeKind: 'agent',
      sessionId: 's1',
    });
  });

  it('清理后读不到快照', () => {
    const storage = memoryStorage();
    writeActiveAiSession(
      {
        agentId: null,
        modelKey: '',
        savedAt: 1,
        scopeId: null,
        scopeKind: null,
        sessionId: 's1',
      },
      storage,
    );
    clearActiveAiSession(storage);

    expect(readActiveAiSession(storage)).toBeNull();
  });

  it('损坏或缺少 sessionId 的内容按无快照处理', () => {
    expect(
      readActiveAiSession(memoryStorage({ 'mud:ai:active-session': '{bad' })),
    ).toBeNull();
    expect(
      readActiveAiSession(
        memoryStorage({
          'mud:ai:active-session': JSON.stringify({ modelKey: 'm1' }),
        }),
      ),
    ).toBeNull();
    expect(
      readActiveAiSession(
        memoryStorage({
          'mud:ai:active-session': JSON.stringify({ sessionId: '   ' }),
        }),
      ),
    ).toBeNull();
  });

  it('存储读写抛错时静默降级，不阻断对话', () => {
    const storage = {
      getItem: vi.fn(() => {
        throw new Error('denied');
      }),
      removeItem: vi.fn(() => {
        throw new Error('denied');
      }),
      setItem: vi.fn(() => {
        throw new Error('denied');
      }),
    };

    expect(() =>
      writeActiveAiSession(
        {
          agentId: null,
          modelKey: '',
          savedAt: 0,
          scopeId: null,
          scopeKind: null,
          sessionId: 's1',
        },
        storage,
      ),
    ).not.toThrow();
    expect(() => clearActiveAiSession(storage)).not.toThrow();
    expect(readActiveAiSession(storage)).toBeNull();
  });
});
