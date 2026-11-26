import { describe, expect, it, vi } from 'vitest';

import { useWorkflowTaskActions } from '../use-workflow-task-actions.js';
import type { FlowTaskInfo } from '../../../core/index.js';
import type { WorkflowViewContext } from '../../api.js';

const task: FlowTaskInfo = {
  applyNode: false,
  buttonList: ['back', 'transfer'],
  ccUnread: false,
  claimable: false,
  definitionId: 'definition-1',
  flowStatus: 'waiting',
  formCustom: 'N',
  id: 'task-1',
  instanceId: 'instance-1',
  nodeType: 1,
  taskVersion: 7,
};

function createContext() {
  const completeTask = vi.fn().mockResolvedValue(undefined);
  const transferTask = vi.fn().mockResolvedValue(undefined);
  const rejectTask = vi.fn().mockResolvedValue(undefined);
  const executeHandle = vi.fn().mockResolvedValue(undefined);
  const claimTask = vi.fn().mockResolvedValue(undefined);
  const context = {
    api: {
      directory: { listUsers: vi.fn() },
      task: {
        claimTask,
        completeTask,
        executeHandle,
        rejectTask,
        transferTask,
      },
    },
    hasAccess: vi.fn(() => true),
  } as unknown as WorkflowViewContext;
  return {
    claimTask,
    completeTask,
    context,
    executeHandle,
    rejectTask,
    transferTask,
  };
}

describe('共享任务办理组合式函数', () => {
  it('失败重试复用幂等键与 expectedVersion，成功后新意图使用新键', async () => {
    const fakes = createContext();
    fakes.completeTask.mockRejectedValueOnce(new Error('网络不可用'));
    const createAttemptId = vi
      .fn()
      .mockReturnValueOnce('attempt-1')
      .mockReturnValueOnce('attempt-2');
    const actions = useWorkflowTaskActions({
      context: fakes.context,
      createAttemptId,
    });

    await expect(
      actions.execute('approve', task, { message: '同意' }),
    ).rejects.toThrow('网络不可用');
    await actions.execute('approve', task, { message: '同意' });
    const firstMeta = fakes.completeTask.mock.calls[0]?.[1];
    const retryMeta = fakes.completeTask.mock.calls[1]?.[1];
    expect(retryMeta).toEqual(firstMeta);
    expect(firstMeta).toEqual({
      expectedVersion: 7,
      idempotencyKey: 'mud-workflow:approve:task-1:attempt-1',
    });
    expect(createAttemptId).toHaveBeenCalledOnce();

    await actions.execute('approve', task);
    expect(fakes.completeTask.mock.calls[2]?.[1]?.idempotencyKey).toContain(
      'attempt-2',
    );
  });

  it('同一操作 pending 时重复点击复用请求，不重复提交', async () => {
    const fakes = createContext();
    let resolve: (() => void) | undefined;
    fakes.completeTask.mockReturnValue(
      new Promise<void>((done) => {
        resolve = done;
      }),
    );
    const actions = useWorkflowTaskActions({ context: fakes.context });
    const first = actions.execute('approve', task);
    const second = actions.execute('approve', task);
    expect(fakes.completeTask).toHaveBeenCalledOnce();
    resolve?.();
    await Promise.all([first, second]);
    expect(fakes.completeTask).toHaveBeenCalledOnce();
  });

  it('无权限时不调用 API，转办必须显式选择人员', async () => {
    const fakes = createContext();
    fakes.context.hasAccess = vi.fn(() => false);
    const actions = useWorkflowTaskActions({ context: fakes.context });
    await expect(actions.execute('approve', task)).rejects.toThrow(
      '无任务办理权限',
    );
    expect(fakes.completeTask).not.toHaveBeenCalled();

    fakes.context.hasAccess = vi.fn(() => true);
    await expect(actions.execute('transfer', task)).rejects.toThrow(
      '请选择转办人员',
    );
    expect(fakes.transferTask).not.toHaveBeenCalled();
  });

  it('在线表单走 executeHandle，业务表单驳回走 backProcess', async () => {
    const fakes = createContext();
    const actions = useWorkflowTaskActions({ context: fakes.context });
    await actions.execute(
      'reject',
      { ...task, formCustom: 'Y' },
      {
        formData: { reason: '资料不全' },
        message: '请补充资料',
        nodeCode: 'apply',
      },
    );
    expect(fakes.executeHandle).toHaveBeenCalledWith(
      expect.objectContaining({
        nodeCode: 'apply',
        skipType: 'REJECT',
        taskId: 'task-1',
      }),
      expect.objectContaining({ formData: { reason: '资料不全' } }),
      expect.objectContaining({ expectedVersion: 7 }),
    );
    expect(fakes.rejectTask).not.toHaveBeenCalled();

    await actions.execute('reject', task, {
      nodeCode: 'apply',
      message: '退回',
    });
    expect(fakes.rejectTask).toHaveBeenCalledWith(
      expect.objectContaining({ nodeCode: 'apply', skipType: undefined }),
      expect.any(Object),
    );
  });

  it('稳定冲突错误映射为统一中文口径', async () => {
    const fakes = createContext();
    fakes.completeTask.mockRejectedValueOnce({
      code: 'TASK_ALREADY_PROCESSED',
    });
    const actions = useWorkflowTaskActions({ context: fakes.context });
    await expect(actions.execute('approve', task)).rejects.toMatchObject({
      code: 'TASK_ALREADY_PROCESSED',
    });
    expect(actions.errorMessage.value).toBe('任务已处理，请刷新后查看最新状态');
  });
});
