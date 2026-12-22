import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  backProcess,
  claimTask,
  completeTask,
  startWorkFlow,
  taskOperation,
} from '../index';

const { post, postWithMsg } = vi.hoisted(() => ({
  post: vi.fn(),
  postWithMsg: vi.fn(),
}));

vi.mock('@/runtime', () => ({
  runtime: { http: { post, postWithMsg } },
}));

const meta = {
  expectedVersion: 3,
  idempotencyKey: 'mud-workflow:approve:9:attempt-1',
};

beforeEach(() => {
  post.mockReset();
  postWithMsg.mockReset();
});

describe('工作流任务写入 API 元数据透传', () => {
  it('completeTask 透传幂等键与期望版本，缺省保持原调用', () => {
    const data = { taskId: '9', skipType: 'PASS' as const };
    completeTask(data, meta);
    expect(postWithMsg).toHaveBeenCalledWith(
      '/workflow/task/completeTask',
      data,
      { expectedVersion: 3, idempotencyKey: meta.idempotencyKey },
    );

    postWithMsg.mockClear();
    completeTask(data);
    expect(postWithMsg).toHaveBeenCalledWith(
      '/workflow/task/completeTask',
      data,
    );
  });

  it('backProcess 透传元数据', () => {
    const data = { taskId: '9', message: '退回' };
    backProcess(data, meta);
    expect(postWithMsg).toHaveBeenCalledWith(
      '/workflow/task/backProcess',
      data,
      { expectedVersion: 3, idempotencyKey: meta.idempotencyKey },
    );
  });

  it('claimTask 无请求体时仅透传配置', () => {
    claimTask('9', meta);
    expect(postWithMsg).toHaveBeenCalledWith(
      '/workflow/task/claimTask/9',
      undefined,
      { expectedVersion: 3, idempotencyKey: meta.idempotencyKey },
    );

    postWithMsg.mockClear();
    claimTask('9');
    expect(postWithMsg).toHaveBeenCalledWith('/workflow/task/claimTask/9');
  });

  it('taskOperation 按操作类型拼路径并透传元数据', () => {
    const data = { message: '转办', taskId: '9', userId: '12' };
    taskOperation(data, 'transferTask', meta);
    expect(postWithMsg).toHaveBeenCalledWith(
      '/workflow/task/taskOperation/transferTask',
      data,
      { expectedVersion: 3, idempotencyKey: meta.idempotencyKey },
    );
  });

  it('startWorkFlow 透传元数据且不改变请求体', () => {
    const data = {
      expectedRevision: '0',
      flowCode: 'demo_leave',
      variables: { leaveDays: 1 },
    };
    startWorkFlow(data, meta);
    expect(post).toHaveBeenCalledWith('/workflow/task/startWorkFlow', data, {
      expectedVersion: 3,
      idempotencyKey: meta.idempotencyKey,
    });
  });
});
