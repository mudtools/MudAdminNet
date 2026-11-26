import { describe, expect, it, vi } from 'vitest';

import {
  createTaskAttemptId,
  createTaskIdempotencyKey,
} from '../idempotency.js';

describe('任务幂等键', () => {
  it('同一次操作意图在重试时保持稳定', () => {
    const first = createTaskIdempotencyKey('123', 'approve', 'attempt-1');
    expect(createTaskIdempotencyKey('123', 'approve', 'attempt-1')).toBe(first);
    expect(first).toBe('mud-workflow:approve:123:attempt-1');
  });

  it('不同任务、动作或新意图生成不同键', () => {
    const key = createTaskIdempotencyKey('123', 'approve', 'attempt-1');
    expect(createTaskIdempotencyKey('124', 'approve', 'attempt-1')).not.toBe(
      key,
    );
    expect(createTaskIdempotencyKey('123', 'reject', 'attempt-1')).not.toBe(
      key,
    );
    expect(createTaskIdempotencyKey('123', 'approve', 'attempt-2')).not.toBe(
      key,
    );
  });

  it('使用注入的随机源，便于测试且不重复生成', () => {
    const random = vi.fn(() => 'fixed-attempt');
    expect(createTaskAttemptId(random)).toBe('fixed-attempt');
    expect(random).toHaveBeenCalledOnce();
  });

  it('拒绝空标识和超长请求头', () => {
    expect(() => createTaskIdempotencyKey('', 'approve', 'a')).toThrow();
    expect(() => createTaskIdempotencyKey('1', 'approve', '')).toThrow();
    expect(() =>
      createTaskIdempotencyKey('1', 'approve', 'x'.repeat(129)),
    ).toThrow('128');
  });
});
