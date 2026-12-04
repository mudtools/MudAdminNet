import type { TaskIntentStorage } from '@/utils/idempotency';

import {
  clearAllTaskIdempotencyIntents,
  clearTaskIdempotencyIntent,
  resolveTaskIdempotencyKey,
} from '@/utils/idempotency';
import { describe, expect, it } from 'vitest';

/** 与 `createBrowserStorage(namespace)` 同款前缀，测试里用内存 Map 实现同一层存储 */
function createStorage(): TaskIntentStorage {
  const values = new Map<string, string>();
  return {
    getItem: (key) => values.get(key) ?? null,
    removeItem: (key) => {
      values.delete(key);
    },
    setItem: (key, value) => {
      values.set(key, value);
    },
  };
}

describe('任务办理幂等意图', () => {
  it('断网重试与组件重新挂载后复用同一持久化幂等键', () => {
    const storage = createStorage();
    const fingerprint = JSON.stringify(['42', 3, 'approve', '同意']);

    const first = resolveTaskIdempotencyKey(
      storage,
      'app-test',
      '42',
      'approve',
      fingerprint,
    );
    const retry = resolveTaskIdempotencyKey(
      createStorageFromSnapshot(storage, 'task-intent:42'),
      'app-test',
      '42',
      'approve',
      fingerprint,
    );

    expect(retry).toBe(first);
    expect(first).toMatch(/^mud-workflow:approve:42:/);
    expect(JSON.parse(storage.getItem('task-intent:42') ?? '{}')).toEqual(
      expect.objectContaining({ fingerprint, key: first }),
    );
  });

  it('意见或动作变化时创建新意图，成功后清理旧意图', () => {
    const storage = createStorage();
    const first = resolveTaskIdempotencyKey(
      storage,
      'app-test',
      '42',
      'approve',
      '同意',
    );
    const changed = resolveTaskIdempotencyKey(
      storage,
      'app-test',
      '42',
      'approve',
      '补充意见',
    );

    expect(changed).not.toBe(first);
    clearTaskIdempotencyIntent(storage, 'app-test', '42');
    expect(storage.getItem('task-intent:42')).toBeNull();
    expect(
      resolveTaskIdempotencyKey(storage, 'app-test', '42', 'approve', '同意'),
    ).not.toBe(first);
  });

  it('登出后清理该 namespace 的全部意图，不残留也不误删其他前缀', () => {
    const browser = window.localStorage;
    browser.clear();
    browser.setItem(
      'app-test:task-intent:42',
      '{"key":"mud-workflow:approve:42"}',
    );
    browser.setItem(
      'app-test:task-intent:43',
      '{"key":"mud-workflow:reject:43"}',
    );
    browser.setItem('app-test:refresh-token', 'token');
    browser.setItem(
      'other-app:task-intent:42',
      '{"key":"mud-workflow:approve:42"}',
    );

    clearAllTaskIdempotencyIntents('app-test');

    expect(browser.getItem('app-test:task-intent:42')).toBeNull();
    expect(browser.getItem('app-test:task-intent:43')).toBeNull();
    expect(browser.getItem('app-test:refresh-token')).toBe('token');
    expect(browser.getItem('other-app:task-intent:42')).not.toBeNull();
    browser.clear();
  });
});

function createStorageFromSnapshot(
  source: TaskIntentStorage,
  key: string,
): TaskIntentStorage {
  const value = source.getItem(key);
  const storage = createStorage();
  if (value !== null) storage.setItem(key, value);
  return storage;
}
