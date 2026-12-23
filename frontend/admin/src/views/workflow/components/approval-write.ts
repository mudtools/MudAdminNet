import type { ID } from '@/api/common';
import type { WorkflowWriteMeta } from '@/api/workflow/write-meta';

import {
  createTaskAttemptId,
  createTaskIdempotencyKey,
} from '@mud/workflow/core';

/** 管理端办理写动作：申请节点办理语义等同 approve。 */
export type ApprovalWriteAction =
  | 'addSignature'
  | 'approve'
  | 'claim'
  | 'delegateTask'
  | 'reductionSignature'
  | 'reject'
  | 'transferTask';

type IdempotencyAction =
  | 'addSignature'
  | 'approve'
  | 'claim'
  | 'reductionSignature'
  | 'reject'
  | 'transfer';

/** createTaskIdempotencyKey 白名单不含 delegateTask/transferTask，统一映射到短动作名。 */
const KEY_ACTION: Record<ApprovalWriteAction, IdempotencyAction> = {
  addSignature: 'addSignature',
  approve: 'approve',
  claim: 'claim',
  delegateTask: 'transfer',
  reductionSignature: 'reductionSignature',
  reject: 'reject',
  transferTask: 'transfer',
};

const keys = new Map<string, string>();

/**
 * 获取当前办理意图的写入元数据：同任务同动作失败重试复用同一幂等键，
 * taskVersion 缺失时不携带期望版本，退化为仅幂等。
 */
export function createApprovalWriteMeta(
  taskId: ID,
  action: ApprovalWriteAction,
  taskVersion?: null | number,
): WorkflowWriteMeta {
  const id = String(taskId);
  const cacheKey = `${id}:${action}`;
  let idempotencyKey = keys.get(cacheKey);
  if (!idempotencyKey) {
    idempotencyKey = createTaskIdempotencyKey(
      id,
      KEY_ACTION[action],
      createTaskAttemptId(),
    );
    keys.set(cacheKey, idempotencyKey);
  }
  return {
    idempotencyKey,
    ...(typeof taskVersion === 'number'
      ? { expectedVersion: taskVersion }
      : {}),
  };
}

/** 办理成功后清除意图缓存，下一次办理生成新键。 */
export function completeApprovalWrite(
  taskId: ID,
  action: ApprovalWriteAction,
): void {
  keys.delete(`${String(taskId)}:${action}`);
}

/** 测试用：清空跨用例的幂等键缓存。 */
export function resetApprovalWriteKeys(): void {
  keys.clear();
}
