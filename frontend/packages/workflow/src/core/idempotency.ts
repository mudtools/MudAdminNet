import type { ID } from '@mud/contracts';

import type { TaskOperationType } from './runtime-types.js';
import type { WorkflowTaskAction } from './task-actions.js';

const TASK_ACTIONS = new Set<string>([
  'addSignature',
  'approve',
  'claim',
  'reductionSignature',
  'reject',
  'transfer',
]);

/** 生成一次用户操作意图的随机部分；测试可注入确定性实现。 */
export function createTaskAttemptId(
  random: () => string = defaultAttemptId,
): string {
  return random();
}

/**
 * 同一次操作意图在重试时复用 attemptId，从而复用幂等键。
 * 成功或用户开始另一项操作时，由视图层清空该意图。
 */
export function createTaskIdempotencyKey(
  taskId: ID,
  action: TaskOperationType | WorkflowTaskAction,
  attemptId: string,
): string {
  const id = String(taskId).trim();
  const attempt = attemptId.trim();
  if (!id || !TASK_ACTIONS.has(action) || !attempt) {
    throw new Error('任务、动作和幂等尝试标识均不能为空');
  }
  const key = `mud-workflow:${action}:${id}:${attempt}`;
  if (key.length > 128) {
    throw new Error('任务幂等键不能超过 128 个字符');
  }
  return key;
}

function defaultAttemptId(): string {
  if (globalThis.crypto?.randomUUID) {
    return globalThis.crypto.randomUUID();
  }
  return `${Date.now().toString(36)}-${Math.random().toString(36).slice(2)}`;
}
