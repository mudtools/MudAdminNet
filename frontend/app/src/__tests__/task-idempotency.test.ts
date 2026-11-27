import type { TaskIntentStorage } from '@/utils/idempotency';

import {
  clearTaskIdempotencyIntent,
  resolveTaskIdempotencyKey,
} from '@/utils/idempotency';
import { describe, expect, it } from 'vitest';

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
      createStorageFromSnapshot(storage, 'app-test:task-intent:42'),
      'app-test',
      '42',
      'approve',
      fingerprint,
    );

    expect(retry).toBe(first);
    expect(first).toMatch(/^mud-workflow:approve:42:/);
    expect(
      JSON.parse(storage.getItem('app-test:task-intent:42') ?? '{}'),
    ).toEqual(expect.objectContaining({ fingerprint, key: first }));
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
    expect(storage.getItem('app-test:task-intent:42')).toBeNull();
    expect(
      resolveTaskIdempotencyKey(storage, 'app-test', '42', 'approve', '同意'),
    ).not.toBe(first);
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
