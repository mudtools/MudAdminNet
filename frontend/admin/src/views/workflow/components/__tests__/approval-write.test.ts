import { beforeEach, describe, expect, it } from 'vitest';

import {
  completeApprovalWrite,
  createApprovalWriteMeta,
  resetApprovalWriteKeys,
} from '../approval-write';

beforeEach(() => {
  resetApprovalWriteKeys();
});

describe('管理端办理写入元数据', () => {
  it('同任务同动作失败重试复用同一幂等键并携带期望版本', () => {
    const first = createApprovalWriteMeta('task-1', 'approve', 3);
    const retry = createApprovalWriteMeta('task-1', 'approve', 3);

    expect(retry).toEqual(first);
    expect(first).toEqual({
      expectedVersion: 3,
      idempotencyKey: expect.stringMatching(/^mud-workflow:approve:task-1:.+$/),
    });
  });

  it('不同任务或动作生成不同键，缺失版本不携带 expectedVersion', () => {
    const approve = createApprovalWriteMeta('task-1', 'approve');
    const reject = createApprovalWriteMeta('task-1', 'reject');
    const otherTask = createApprovalWriteMeta('task-2', 'approve');

    expect(approve).not.toHaveProperty('expectedVersion');
    expect(reject.idempotencyKey).not.toBe(approve.idempotencyKey);
    expect(otherTask.idempotencyKey).not.toBe(approve.idempotencyKey);
  });

  it('办理成功后清除缓存，再次办理生成新键', () => {
    const first = createApprovalWriteMeta('task-1', 'approve', 1);
    completeApprovalWrite('task-1', 'approve');
    const next = createApprovalWriteMeta('task-1', 'approve', 2);

    expect(next.idempotencyKey).not.toBe(first.idempotencyKey);
    expect(next.expectedVersion).toBe(2);
  });

  it('委托与转办共用可用动作前缀但缓存互不干扰', () => {
    const delegate = createApprovalWriteMeta('task-1', 'delegateTask', 5);
    const transfer = createApprovalWriteMeta('task-1', 'transferTask', 5);

    expect(delegate.idempotencyKey).toMatch(/^mud-workflow:transfer:task-1:/);
    expect(transfer.idempotencyKey).toMatch(/^mud-workflow:transfer:task-1:/);
    expect(delegate.idempotencyKey).not.toBe(transfer.idempotencyKey);
    expect(createApprovalWriteMeta('task-1', 'delegateTask', 5)).toEqual(
      delegate,
    );
  });
});
