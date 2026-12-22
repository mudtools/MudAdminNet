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

/** 发起幂等键前缀（与任务办理的 `mud-workflow:` 家族保持同一命名空间）。 */
export const START_IDEMPOTENCY_PREFIX = 'mud-workflow:start';

/** 服务端幂等键长度上限，超出会被拒绝。 */
const MAX_IDEMPOTENCY_KEY_LENGTH = 128;

/** 生成一次发起意图的随机部分；测试可注入确定性实现。 */
export function createStartAttemptId(
  random: () => string = defaultAttemptId,
): string {
  return random();
}

/**
 * 发起幂等键：同一 definitionId + 同一 attemptId 必须产出同一键，
 * 这样「网络抖动后重试」不会在服务端被当成第二次发起。
 */
export function createStartIdempotencyKey(
  definitionId: string,
  attemptId: string,
): string {
  const id = String(definitionId).trim();
  const attempt = attemptId.trim();
  if (!id || !attempt) {
    throw new Error('流程定义与发起尝试标识均不能为空');
  }
  const key = `${START_IDEMPOTENCY_PREFIX}:${id}:${attempt}`;
  if (key.length > MAX_IDEMPOTENCY_KEY_LENGTH) {
    throw new Error('发起幂等键不能超过 128 个字符');
  }
  return key;
}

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
