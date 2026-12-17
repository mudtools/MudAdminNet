import type { AiPendingAction } from '@mud/contracts/ai';

import { ref } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import { useAiPendingActions } from '../use-ai-pending-actions';

const mocks = vi.hoisted(() => ({
  confirmDialog: vi.fn(),
  push: vi.fn(),
  toast: vi.fn(),
}));

vi.mock('@/adapters/mobile-ui', () => ({
  Dialog: { confirm: mocks.confirmDialog },
  showToast: mocks.toast,
}));

vi.mock('@/utils/errors', () => ({
  errorMessage: (error: unknown) =>
    error instanceof Error ? error.message : '操作失败',
}));

function pendingAction(
  overrides: Partial<AiPendingAction> = {},
): AiPendingAction {
  return {
    detailsJson: null,
    format: 'docx',
    id: '1',
    summary: '',
    title: '提案',
    ...overrides,
  };
}

function mount(action: AiPendingAction | null) {
  const chat = {
    cancelPendingAction: vi.fn(async () => undefined),
    confirmPendingAction: vi.fn(),
    pendingAction: ref(action),
  };
  const router = { push: mocks.push };
  const flow = useAiPendingActions(chat as never, router);
  return { chat, flow, router };
}

afterEach(() => {
  vi.clearAllMocks();
});

describe('useAiPendingActions', () => {
  it('发起流程卡片按出处顺序生成原话对照行并补未声明变量', () => {
    const action = pendingAction({
      actionKind: 'workflow_start',
      detailsJson: JSON.stringify({
        flowCode: 'F1',
        flowName: '请假',
        sponsorName: '张三',
        variableSources: [{ field: '天数', quote: '请三天假' }],
        variables: { 天数: 3, 事由: '家中有事', 备注: null },
      }),
    });
    const { flow } = mount(action);
    expect(flow.pendingRows(action)).toEqual([
      { field: '天数', quote: '请三天假', value: '3' },
      { field: '事由', quote: '', value: '家中有事' },
      { field: '备注', quote: '', value: '—' },
    ]);
  });

  it('审批卡片只展示动作、意见与下一节点', () => {
    const action = pendingAction({
      actionKind: 'workflow_complete',
      detailsJson: JSON.stringify({
        action: 'REJECT',
        actionLabel: '退回',
        businessTitle: '报销单',
        comment: '金额存疑',
        flowName: '报销',
        targetNode: '部门主管',
      }),
    });
    const { flow } = mount(action);
    expect(flow.pendingRows(action)).toEqual([
      { field: '动作', quote: '', value: '退回' },
      { field: '意见', quote: '', value: '金额存疑' },
      { field: '下一节点', quote: '', value: '部门主管' },
    ]);
  });

  it('详情缺失或 JSON 损坏时降级为无要素行', () => {
    const { flow } = mount(null);
    expect(
      flow.pendingRows(pendingAction({ actionKind: 'workflow_start' })),
    ).toEqual([]);
    expect(
      flow.pendingRows(
        pendingAction({ actionKind: 'workflow_start', detailsJson: '{坏数据' }),
      ),
    ).toEqual([]);
  });

  it('确认按钮文案按提案种类区分', () => {
    const { flow } = mount(null);
    expect(
      flow.pendingConfirmLabel(pendingAction({ actionKind: 'workflow_start' })),
    ).toBe('确认发起');
    expect(
      flow.pendingConfirmLabel(
        pendingAction({ actionKind: 'workflow_complete' }),
      ),
    ).toBe('确认办理');
    expect(flow.pendingConfirmLabel(pendingAction({ format: 'xlsx' }))).toBe(
      '确认生成 Excel',
    );
    expect(flow.pendingConfirmLabel(pendingAction({ format: 'docx' }))).toBe(
      '确认生成 Word',
    );
  });

  it('文档提案成功后询问是否查看文档，确认才跳转', async () => {
    mocks.confirmDialog.mockResolvedValueOnce(undefined);
    const action = pendingAction({ id: '9', format: 'docx' });
    const { chat, flow } = mount(action);
    chat.confirmPendingAction.mockResolvedValueOnce({
      billCode: '9',
      message: '',
      success: true,
    });
    await flow.confirmPending();
    expect(mocks.confirmDialog).toHaveBeenCalledWith(
      expect.objectContaining({ title: '文档已生成' }),
    );
    expect(mocks.push).toHaveBeenCalledWith('/documents/9');
  });

  it('文档提案查看文档被拒绝时不跳转', async () => {
    mocks.confirmDialog.mockRejectedValueOnce(new Error('取消'));
    const action = pendingAction({ id: '9' });
    const { chat, flow } = mount(action);
    chat.confirmPendingAction.mockResolvedValueOnce({
      billCode: '9',
      message: '',
      success: true,
    });
    await flow.confirmPending();
    expect(mocks.push).not.toHaveBeenCalled();
  });

  it('工作流提案成功直接提示已完成', async () => {
    const action = pendingAction({ actionKind: 'workflow_start' });
    const { chat, flow } = mount(action);
    chat.confirmPendingAction.mockResolvedValueOnce({
      billCode: null,
      message: '',
      success: true,
    });
    await flow.confirmPending();
    expect(mocks.toast).toHaveBeenCalledWith({
      message: '已完成',
      type: 'success',
    });
    expect(mocks.confirmDialog).not.toHaveBeenCalled();
  });

  it('执行失败与服务端错误分别提示', async () => {
    const action = pendingAction({ actionKind: 'workflow_start' });
    const { chat, flow } = mount(action);
    chat.confirmPendingAction.mockResolvedValueOnce({
      billCode: null,
      message: '审批链异常',
      success: false,
    });
    await flow.confirmPending();
    expect(mocks.toast).toHaveBeenCalledWith({
      message: '审批链异常',
      type: 'fail',
    });

    chat.confirmPendingAction.mockRejectedValueOnce(new Error('网络炸了'));
    await flow.confirmPending();
    expect(mocks.toast).toHaveBeenCalledWith({
      message: '网络炸了',
      type: 'fail',
    });
  });

  it('结果为空时保持静默；取消提案后提示已取消', async () => {
    const { chat, flow } = mount(pendingAction());
    chat.confirmPendingAction.mockResolvedValueOnce(null);
    await flow.confirmPending();
    expect(mocks.toast).not.toHaveBeenCalled();

    await flow.cancelPending();
    expect(mocks.toast).toHaveBeenCalledWith({ message: '已取消生成' });
  });

  it('取消失败按错误信息提示', async () => {
    const { chat, flow } = mount(pendingAction());
    chat.cancelPendingAction.mockRejectedValueOnce(new Error('断网了'));
    await flow.cancelPending();
    expect(mocks.toast).toHaveBeenCalledWith({
      message: '断网了',
      type: 'fail',
    });
  });
});
