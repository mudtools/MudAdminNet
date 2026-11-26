import type { FlowTaskInfo } from '../runtime-types.js';

import { describe, expect, it } from 'vitest';

import {
  getEnabledTaskActions,
  getTaskActionAvailability,
  getWorkflowTaskErrorCode,
  getWorkflowTaskErrorMessage,
} from '../task-actions.js';

function task(overrides: Partial<FlowTaskInfo> = {}): FlowTaskInfo {
  return {
    applyNode: false,
    businessId: 'leave:12',
    buttonList: ['back', 'transfer'],
    ccUnread: false,
    claimable: false,
    definitionId: 'definition-1',
    flowStatus: 'waiting',
    id: 'task-1',
    instanceId: 'instance-1',
    nodeType: 1,
    ...overrides,
  };
}

describe('任务动作可用性', () => {
  it('节点按钮只控制展示，编辑权限才控制授权', () => {
    expect(getEnabledTaskActions(task())).toEqual([]);
    expect(
      getEnabledTaskActions(task(), true).map((item) => item.action),
    ).toEqual(['approve', 'reject', 'transfer']);
  });

  it('空 buttonList 使用后端默认值，且不默认开放转办', () => {
    const availability = getTaskActionAvailability(
      task({ buttonList: null }),
      true,
    );
    expect(availability.find((item) => item.action === 'reject')?.enabled).toBe(
      true,
    );
    expect(
      availability.find((item) => item.action === 'transfer')?.enabled,
    ).toBe(false);
  });

  it('仅可认领任务开放认领，已结束任务不开放任何动作', () => {
    expect(
      getEnabledTaskActions(task({ claimable: true }), true).map(
        (item) => item.action,
      ),
    ).toEqual(['approve', 'reject', 'transfer', 'claim']);
    expect(getEnabledTaskActions(task({ flowStatus: 'finish' }), true)).toEqual(
      [],
    );
  });

  it('服务端失效原因优先于本地状态', () => {
    const availability = getTaskActionAvailability(
      task({ invalidReason: 'TASK_ALREADY_PROCESSED' }),
      true,
    );
    expect(availability.every((item) => !item.enabled)).toBe(true);
    expect(availability[0]?.reason).toBe('TASK_ALREADY_PROCESSED');
  });
});

describe('稳定的任务错误口径', () => {
  it('识别服务端错误码并映射中文提示', () => {
    const error = { code: 'TASK_STALE', message: 'stale' };
    expect(getWorkflowTaskErrorCode(error)).toBe('TASK_STALE');
    expect(getWorkflowTaskErrorMessage(error)).toBe(
      '任务状态已变化，请刷新后重新办理',
    );
    expect(
      getWorkflowTaskErrorMessage({ code: 'TASK_ALREADY_PROCESSED' }),
    ).toBe('任务已处理，请刷新后查看最新状态');
  });

  it('非任务冲突错误保留原始错误信息', () => {
    expect(getWorkflowTaskErrorCode(new Error('network'))).toBeUndefined();
    expect(getWorkflowTaskErrorMessage(new Error('网络不可用'))).toBe(
      '网络不可用',
    );
  });
});
