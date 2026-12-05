import type { MobileTaskDetailPayload } from '@/types/mobile';

import {
  createMobileProjectionResolver,
  projectTaskDetail,
} from '@/services/mobile-projection';
import { TaskStaleError } from '@/utils/errors';
import {
  WORKFLOW_TASK_ALREADY_PROCESSED,
  WORKFLOW_TASK_STALE,
  WorkflowTaskActionError,
} from '@mud/workflow/core';
import { describe, expect, it, vi } from 'vitest';

const payload: MobileTaskDetailPayload = {
  actions: [{ code: 'approve', label: '同意', type: 'approve' }],
  availableActions: [{ code: 'approve', label: '同意', type: 'approve' }],
  businessTitle: '移动审批',
  createByName: '申请人',
  definitionId: '9007199254740991',
  flowName: '在线表单流程',
  formCustom: 'Y',
  formPath: '9007199254740995',
  id: '9007199254740993',
  instanceId: '9007199254740994',
  nodeName: '审批节点',
  nodeType: 1,
  taskId: '9007199254740993',
  version: 7,
};

function createGateway() {
  return {
    claim: vi.fn(),
    complete: vi.fn(),
    detail: vi.fn(),
    list: vi.fn(),
    signature: vi.fn(),
    transfer: vi.fn(),
  };
}

describe('移动任务投影', () => {
  it('保留在线表单标识与超出安全整数范围的任务 ID', () => {
    const detail = projectTaskDetail(payload);

    expect(detail.formCustom).toBe('Y');
    expect(detail.formPath).toBe('9007199254740995');
    expect(detail.id).toBe('9007199254740993');
    expect(detail.instanceId).toBe('9007199254740994');
    expect(detail.version).toBe(7);
  });

  it('TASK_STALE 转换为可刷新详情的任务失效错误', async () => {
    const gateway = createGateway();
    gateway.complete.mockRejectedValue(
      new WorkflowTaskActionError(WORKFLOW_TASK_STALE, '任务已被他人办理'),
    );
    const resolver = createMobileProjectionResolver(gateway);
    const write = resolver.complete({
      action: 'approve',
      expectedVersion: 7,
      formCustom: 'Y',
      formPath: '9007199254740995',
      idempotencyKey: 'mud-workflow:approve:9007199254740993:attempt-1',
      taskId: '9007199254740993',
    });

    await expect(write).rejects.toBeInstanceOf(TaskStaleError);
    await expect(write).rejects.toThrow('任务状态已变化，请刷新后重新办理');
  });

  it('TASK_ALREADY_PROCESSED 保留正在办理提示且允许同一幂等键重试', async () => {
    const gateway = createGateway();
    const pending = new WorkflowTaskActionError(
      WORKFLOW_TASK_ALREADY_PROCESSED,
      '相同请求正在办理，请稍后重试',
    );
    gateway.complete.mockRejectedValue(pending);
    const resolver = createMobileProjectionResolver(gateway);

    await expect(
      resolver.complete({
        action: 'reject',
        expectedVersion: 7,
        formCustom: 'Y',
        formPath: '9007199254740995',
        idempotencyKey: 'mud-workflow:reject:9007199254740993:attempt-1',
        taskId: '9007199254740993',
      }),
    ).rejects.toBe(pending);
  });

  it('已完成请求正常返回服务端首次办理结果', async () => {
    const gateway = createGateway();
    gateway.complete.mockResolvedValue(true);
    const resolver = createMobileProjectionResolver(gateway);

    await expect(
      resolver.complete({
        action: 'approve',
        expectedVersion: 7,
        idempotencyKey: 'mud-workflow:approve:9007199254740993:attempt-1',
        taskId: '9007199254740993',
      }),
    ).resolves.toEqual({ message: '办理成功', replayed: false });
  });

  it('服务端下发的加签/减签/认领动作原样投影且不臆造按钮', () => {
    const detail = projectTaskDetail({
      ...payload,
      availableActions: [
        { code: 'claim', enabled: true, label: '认领', type: 'claim' },
        {
          code: 'addSignature',
          enabled: true,
          label: '加签',
          requiredFields: ['userIds'],
          targets: [{ userId: '9007199254740995', userName: '复核人' }],
          type: 'addSignature',
        },
        {
          code: 'reductionSignature',
          enabled: false,
          label: '减签',
          requiredFields: ['userIds'],
          type: 'reductionSignature',
        },
      ],
    });

    expect(detail.actions.map((action) => action.type)).toEqual([
      'claim',
      'addSignature',
    ]);
    expect(detail.actions[1]?.requiredFields).toEqual(['userIds']);
  });

  it('加签缺少目标时不提交，避免服务端必然拒绝的请求', async () => {
    const gateway = createGateway();
    const resolver = createMobileProjectionResolver(gateway);

    await expect(
      resolver.signature({
        expectedVersion: 7,
        idempotencyKey: 'mud-workflow:addSignature:9007199254740993:attempt-1',
        operation: 'addSignature',
        targetUserIds: [],
        taskId: '9007199254740993',
      }),
    ).rejects.toThrow('请选择目标用户。');
    expect(gateway.signature).not.toHaveBeenCalled();
  });
});
