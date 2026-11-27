import type { TaskActionType } from '@/types/mobile';

import {
  createTaskAttemptId,
  createTaskIdempotencyKey,
} from '@mud/workflow/core';

interface TaskIntent {
  fingerprint: string;
  key: string;
}

export interface TaskIntentStorage {
  getItem: (key: string) => null | string;
  removeItem: (key: string) => void;
  setItem: (key: string, value: string) => void;
}

const memoryIntents = new Map<string, TaskIntent>();

function browserStorage(): TaskIntentStorage {
  return {
    getItem: (key) => window.localStorage.getItem(key),
    removeItem: (key) => window.localStorage.removeItem(key),
    setItem: (key, value) => window.localStorage.setItem(key, value),
  };
}

export function resolveTaskIdempotencyKey(
  storage: TaskIntentStorage,
  namespace: string,
  taskId: string,
  action: TaskActionType,
  fingerprint: string,
): string {
  const storageKey = `${namespace}:task-intent:${taskId}`;
  const remembered = memoryIntents.get(storageKey);
  let current: TaskIntent | undefined =
    remembered?.fingerprint === fingerprint ? remembered : undefined;
  try {
    const raw = storage.getItem(storageKey);
    const parsed = raw ? (JSON.parse(raw) as Partial<TaskIntent>) : undefined;
    if (
      parsed?.fingerprint === fingerprint &&
      typeof parsed.key === 'string' &&
      parsed.key.startsWith('mud-workflow:')
    ) {
      current = parsed as TaskIntent;
    }
  } catch {
    try {
      storage.removeItem(storageKey);
    } catch {
      // 存储不可用时继续使用内存中的同一操作意图。
    }
  }

  if (current) {
    memoryIntents.set(storageKey, current);
    return current.key;
  }

  const next: TaskIntent = {
    fingerprint,
    key: createTaskIdempotencyKey(taskId, action, createTaskAttemptId()),
  };
  memoryIntents.set(storageKey, next);
  try {
    storage.setItem(storageKey, JSON.stringify(next));
  } catch {
    // 隐私模式禁用持久化时，至少保证当前页面内重试复用同一意图。
  }
  return next.key;
}

export function clearTaskIdempotencyIntent(
  storage: TaskIntentStorage,
  namespace: string,
  taskId: string,
): void {
  const storageKey = `${namespace}:task-intent:${taskId}`;
  memoryIntents.delete(storageKey);
  try {
    storage.removeItem(storageKey);
  } catch {
    // 清理失败不影响已经成功的服务端办理结果。
  }
}

export function resolveTaskIdempotencyKeyInBrowser(
  namespace: string,
  taskId: string,
  action: TaskActionType,
  fingerprint: string,
): string {
  return resolveTaskIdempotencyKey(
    browserStorage(),
    namespace,
    taskId,
    action,
    fingerprint,
  );
}

export function clearTaskIdempotencyIntentInBrowser(
  namespace: string,
  taskId: string,
): void {
  clearTaskIdempotencyIntent(browserStorage(), namespace, taskId);
}
