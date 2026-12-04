import type { TaskActionType } from '@/types/mobile';

import { createBrowserStorage } from '@/runtime';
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

/**
 * 意图存储键前缀。真正的 localStorage 键由 `createBrowserStorage(namespace)` 补上
 * `${namespace}:` 前缀，与 runtime 的会话/设备存储共用同一前缀体系。
 */
const INTENT_KEY_PREFIX = 'task-intent:';

const memoryIntents = new Map<string, TaskIntent>();

function intentKey(taskId: string) {
  return `${INTENT_KEY_PREFIX}${taskId}`;
}

export function resolveTaskIdempotencyKey(
  storage: TaskIntentStorage,
  namespace: string,
  taskId: string,
  action: TaskActionType,
  fingerprint: string,
): string {
  const storageKey = intentKey(taskId);
  // 内存去重键带 namespace：同一页面里切换账号时两侧意图不会互相复用
  const memoryKey = `${namespace}:${storageKey}`;
  const remembered = memoryIntents.get(memoryKey);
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
    memoryIntents.set(memoryKey, current);
    return current.key;
  }

  const next: TaskIntent = {
    fingerprint,
    key: createTaskIdempotencyKey(taskId, action, createTaskAttemptId()),
  };
  memoryIntents.set(memoryKey, next);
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
  memoryIntents.delete(`${namespace}:${intentKey(taskId)}`);
  try {
    storage.removeItem(intentKey(taskId));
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
    createBrowserStorage(namespace),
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
  clearTaskIdempotencyIntent(
    createBrowserStorage(namespace),
    namespace,
    taskId,
  );
}

/**
 * 清理该 namespace 下全部任务幂等意图。
 * 登出/会话失效后必须清空：否则下一个登录的账号会复用上一个账号遗留的幂等键。
 */
export function clearAllTaskIdempotencyIntents(namespace: string): void {
  const prefix = `${namespace}:${INTENT_KEY_PREFIX}`;
  for (const key of [...memoryIntents.keys()]) {
    if (key.startsWith(prefix)) {
      memoryIntents.delete(key);
    }
  }
  try {
    const storage = window.localStorage;
    const keys: string[] = [];
    for (let index = 0; index < storage.length; index += 1) {
      const key = storage.key(index);
      if (key?.startsWith(prefix)) {
        keys.push(key);
      }
    }
    for (const key of keys) {
      storage.removeItem(key);
    }
  } catch {
    // 存储不可用时内存中的意图已清理，登出流程不因此中断
  }
}
