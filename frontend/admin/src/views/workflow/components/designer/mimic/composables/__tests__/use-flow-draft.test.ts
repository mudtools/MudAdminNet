import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { clearDraft, draftKey, readDraft, writeDraft } from '../use-flow-draft';

function createStorage() {
  const map = new Map<string, string>();
  return {
    getItem: (key: string) => map.get(key) ?? null,
    removeItem: (key: string) => map.delete(key),
    setItem: (key: string, value: string) => map.set(key, value),
  };
}

describe('use-flow-draft', () => {
  beforeEach(() => {
    vi.stubGlobal('localStorage', createStorage());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('key 优先使用定义 id，其次 flowCode', () => {
    expect(draftKey('100', 'leave')).toBe('workflow-designer:draft:100');
    expect(draftKey(null, 'leave')).toBe('workflow-designer:draft:leave');
    expect(draftKey()).toBe('workflow-designer:draft:new');
  });

  it('写入后可读取，清理后为空', () => {
    const key = draftKey('100');
    writeDraft(key, '{"flowName":"请假"}');
    const draft = readDraft(key);
    expect(draft?.snapshot).toBe('{"flowName":"请假"}');
    expect(draft?.savedAt).toBeGreaterThan(0);
    clearDraft(key);
    expect(readDraft(key)).toBeNull();
  });

  it('损坏内容按无草稿处理', () => {
    const key = draftKey('bad');
    localStorage.setItem(key, 'not-json');
    expect(readDraft(key)).toBeNull();
  });
});
