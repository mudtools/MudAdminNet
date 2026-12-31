import type {
  LeaveFormValues,
  LeaveVO,
  StartWorkFlowReqData,
} from '../../../core/index.js';
import type { WorkflowViewContext } from '../../api.js';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useWorkflowLeave } from '../use-workflow-leave.js';

const values: LeaveFormValues = {
  endDate: '2026-12-02',
  leaveDays: 3,
  leaveType: 1,
  startDate: '2026-11-30',
};

function createContext() {
  const add = vi.fn(async (): Promise<LeaveVO> => ({
    ...values,
    applyCode: 'LEAVE-1',
    id: 1,
  }));
  const update = vi.fn(async (data): Promise<LeaveVO> => ({
    ...data,
    applyCode: 'LEAVE-1',
  }));
  const startWorkflow = vi.fn(
    async (
      _request: StartWorkFlowReqData,
      _meta?: { idempotencyKey: string },
    ) => ({
      taskId: 'task-1',
    }),
  );
  let definitionId = '9007199254740992';
  const startContext = vi.fn(async (flowCode: string) => ({
    definitionId,
    designRevision: '0',
    flowCode,
  }));
  const context = {
    api: {
      leave: { add, get: vi.fn(), list: vi.fn(), remove: vi.fn(), update },
      task: { startContext, startWorkflow },
    },
    hasAccess: vi.fn(() => true),
    namespace: 'biz-test',
  } as unknown as WorkflowViewContext;
  return {
    add,
    context,
    setStartDefinitionId: (value: string) => {
      definitionId = value;
    },
    startContext,
    startWorkflow,
    update,
  };
}

beforeEach(() => {
  localStorage.clear();
});

describe('共享请假发起组合式函数', () => {
  it('每次提交读取最新发起上下文，并只记录发起成功的流程', async () => {
    const fakes = createContext();
    let definitionId = '9007199254740992';
    const state = useWorkflowLeave({
      context: fakes.context,
      definitionId: () => definitionId,
    });

    await state.submitAndStart(values);
    definitionId = '9007199254740993';
    fakes.setStartDefinitionId(definitionId);
    await state.submitAndStart(values);

    expect(fakes.startContext).toHaveBeenCalledTimes(2);
    expect(fakes.startWorkflow.mock.calls.map(([request]) => request)).toEqual([
      expect.objectContaining({
        definitionId: '9007199254740992',
        expectedRevision: '0',
      }),
      expect.objectContaining({
        definitionId: '9007199254740993',
        expectedRevision: '0',
      }),
    ]);
    expect(fakes.startWorkflow.mock.calls[0]?.[1]?.idempotencyKey).toMatch(
      /^mud-workflow:start:9007199254740992:.+$/,
    );
    expect(fakes.add).toHaveBeenCalledOnce();
    expect(fakes.update).toHaveBeenCalledOnce();
    expect(
      JSON.parse(localStorage.getItem('biz-test:start:usage') ?? '{}'),
    ).toMatchObject({
      '9007199254740992': { count: 1 },
      '9007199254740993': { count: 1 },
    });
  });

  it('流程发起失败时不记录使用频次', async () => {
    const fakes = createContext();
    fakes.startWorkflow.mockRejectedValueOnce(new Error('无权发起该流程'));
    const state = useWorkflowLeave({
      context: fakes.context,
      definitionId: () => '9007199254740992',
    });

    await expect(state.submitAndStart(values)).rejects.toThrow(
      '无权发起该流程',
    );
    expect(localStorage.getItem('biz-test:start:usage')).toBeNull();
    expect(state.error.value).toBe('无权发起该流程');
  });

  it('同值重试复用同一发起幂等键，表单值变化后换新键', async () => {
    const fakes = createContext();
    fakes.startWorkflow.mockRejectedValueOnce(new Error('网络超时'));
    const state = useWorkflowLeave({
      context: fakes.context,
      definitionId: () => '9007199254740992',
    });

    await expect(state.submitAndStart(values)).rejects.toThrow('网络超时');
    await state.submitAndStart(values);
    await state.submitAndStart({ ...values, leaveDays: 5 });

    const keys = fakes.startWorkflow.mock.calls.map(
      ([, meta]) => meta?.idempotencyKey,
    );
    expect(keys[0]).toBeTruthy();
    expect(keys[1]).toBe(keys[0]);
    expect(keys[2]).not.toBe(keys[0]);
  });

  it('提交进行中再次提交被拒绝，不会重复建单', async () => {
    const fakes = createContext();
    let resolveAdd!: (leave: LeaveVO) => void;
    fakes.add.mockImplementationOnce(
      () =>
        new Promise<LeaveVO>((resolve) => {
          resolveAdd = resolve;
        }),
    );
    const state = useWorkflowLeave({
      context: fakes.context,
      definitionId: () => '9007199254740992',
    });

    const first = state.submitAndStart(values);
    await expect(state.submitAndStart(values)).rejects.toThrow(
      '操作尚未完成，请稍后重试',
    );
    expect(state.submitting.value).toBe(true);
    resolveAdd({ ...values, applyCode: 'LEAVE-1', id: 1 });
    await first;

    expect(fakes.add).toHaveBeenCalledOnce();
    expect(state.submitting.value).toBe(false);
  });

  it('重置后忽略在途详情响应', async () => {
    const fakes = createContext();
    let resolveGet!: (leave: LeaveVO) => void;
    const get = vi.fn(
      () =>
        new Promise<LeaveVO>((resolve) => {
          resolveGet = resolve;
        }),
    );
    (fakes.context.api as unknown as { leave: { get: typeof get } }).leave.get =
      get;
    const state = useWorkflowLeave({ context: fakes.context });

    const loading = state.load(1);
    expect(state.loading.value).toBe(true);
    state.reset();
    resolveGet({ ...values, applyCode: 'LEAVE-1', id: 1 });
    await loading;

    expect(state.leave.value).toBeNull();
    expect(state.loading.value).toBe(false);
  });
});
