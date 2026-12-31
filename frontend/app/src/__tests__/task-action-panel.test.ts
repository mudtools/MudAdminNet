import type { NetworkMonitor } from '@/composables/network';
import type { MobileProjectionResolver } from '@/services/mobile-projection';
import type { MobileTaskActionResult, MobileTaskDetail } from '@/types/mobile';
import type { ApplicationRuntime } from '@mud/core';

import { createApp, nextTick } from 'vue';

import TaskActionPanel from '@/components/TaskActionPanel.vue';
import { networkKey, projectionKey, runtimeKey } from '@/types/injection';
import { TaskStaleError } from '@/utils/errors';
import {
  WORKFLOW_TASK_ALREADY_PROCESSED,
  WorkflowTaskActionError,
} from '@mud/workflow/core';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mobileUi = vi.hoisted(() => ({ showToast: vi.fn() }));

vi.mock('@/adapters/mobile-ui', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/adapters/mobile-ui')>();
  return {
    ...actual,
    showToast: mobileUi.showToast,
  };
});

const result: MobileTaskActionResult = {
  message: '办理成功',
  replayed: false,
};

function task(overrides: Partial<MobileTaskDetail> = {}): MobileTaskDetail {
  return {
    actions: [
      { code: 'approve', label: '同意', type: 'approve' },
      { code: 'reject', label: '驳回', type: 'reject' },
      {
        code: 'transfer',
        label: '转办',
        targets: [{ userId: '9007199254740995', userName: '复核人' }],
        type: 'transfer',
      },
    ],
    attachments: [],
    flowName: '请假审批',
    formCustom: 'Y',
    formPath: '9007199254740993',
    formSections: [],
    id: '9007199254740993',
    instanceId: '9007199254740994',
    nodeName: '部门审批',
    readOnly: false,
    timeline: [],
    title: '请假申请',
    unread: false,
    version: 7,
    ...overrides,
  };
}

const mounted: ReturnType<typeof createApp>[] = [];

function mountPanel(taskOverrides: Partial<MobileTaskDetail> = {}) {
  let online = true;
  const claim = vi.fn().mockResolvedValue(result);
  const complete = vi.fn().mockResolvedValue(result);
  const signature = vi.fn().mockResolvedValue(result);
  const transfer = vi.fn().mockResolvedValue(result);
  const onClaimed = vi.fn();
  const onSuccess = vi.fn();
  const onStale = vi.fn();
  const root = document.createElement('div');
  document.body.append(root);
  const projection = {
    claim,
    complete,
    signature,
    transfer,
  } as unknown as MobileProjectionResolver;
  const network = {
    get online() {
      return online;
    },
    source: 'h5',
    start: async () => undefined,
    stop: async () => undefined,
  } satisfies NetworkMonitor;
  const runtime = {
    session: { namespace: 'task-panel-test' },
  } as unknown as ApplicationRuntime;
  const app = createApp(TaskActionPanel, {
    onClaimed,
    onStale,
    onSuccess,
    task: task(taskOverrides),
  });
  app.provide(networkKey, network);
  app.provide(projectionKey, projection);
  app.provide(runtimeKey, runtime);
  app.mount(root);
  mounted.push(app);

  return {
    claim,
    complete,
    onClaimed,
    onStale,
    onSuccess,
    root,
    setOnline(value: boolean) {
      online = value;
    },
    signature,
    transfer,
  };
}

function button(root: HTMLElement, label: string) {
  const element = [...root.querySelectorAll('button')].find(
    (candidate) => candidate.textContent?.trim() === label,
  );
  if (!element) throw new Error(`未找到按钮：${label}`);
  return element;
}

async function flush() {
  await new Promise((resolve) => setTimeout(resolve, 0));
  await nextTick();
}

async function setOpinion(root: HTMLElement, value: string) {
  const field = root.querySelector('textarea');
  if (!field) throw new Error('未找到办理意见输入框');
  field.value = value;
  field.dispatchEvent(new Event('input', { bubbles: true }));
  await nextTick();
}

beforeEach(() => {
  mobileUi.showToast.mockClear();
  window.localStorage.clear();
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('TaskActionPanel', () => {
  it('转办弹窗提供对话框语义、初始焦点与选中态', async () => {
    const panel = mountPanel();
    const trigger = button(panel.root, '转办');
    trigger.focus();
    trigger.click();
    await flush();

    const dialog = document.querySelector('[role="dialog"]');
    expect(dialog?.getAttribute('aria-labelledby')).toBe('transfer-title');
    expect(dialog?.getAttribute('aria-modal')).toBe('true');
    expect(document.getElementById('transfer-title')?.textContent?.trim()).toBe(
      '选择转办人',
    );

    const target = document.querySelector<HTMLButtonElement>('.target');
    expect(target).not.toBeNull();
    expect(document.activeElement).toBe(target);
    expect(target?.getAttribute('aria-pressed')).toBe('false');
    target?.click();
    await nextTick();
    expect(target?.getAttribute('aria-pressed')).toBe('true');
  });

  it('转办弹窗圈定 Tab 焦点、支持 Escape 并归还触发按钮焦点', async () => {
    const panel = mountPanel();
    const trigger = button(panel.root, '转办');
    trigger.focus();
    trigger.click();
    await flush();

    const target = document.querySelector<HTMLButtonElement>('.target');
    const confirm = document.querySelector<HTMLButtonElement>(
      '.target-panel .van-button',
    );
    if (!target || !confirm) throw new Error('转办弹窗控件未渲染');
    // 未选目标时确认按钮禁用、不参与焦点循环，先选中目标再验证圈定
    target.click();
    await nextTick();

    confirm.focus();
    confirm.dispatchEvent(
      new KeyboardEvent('keydown', {
        bubbles: true,
        cancelable: true,
        key: 'Tab',
      }),
    );
    expect(document.activeElement).toBe(target);

    target.dispatchEvent(
      new KeyboardEvent('keydown', {
        bubbles: true,
        cancelable: true,
        key: 'Tab',
        shiftKey: true,
      }),
    );
    expect(document.activeElement).toBe(confirm);

    target.dispatchEvent(
      new KeyboardEvent('keydown', {
        bubbles: true,
        cancelable: true,
        key: 'Escape',
      }),
    );
    await flush();
    expect(document.activeElement).toBe(trigger);
  });

  it('重复点击只发起一次请求并传递在线表单标识与字符串 ID', async () => {
    let resolveComplete: ((value: MobileTaskActionResult) => void) | undefined;
    const panel = mountPanel();
    panel.complete.mockReturnValue(
      new Promise<MobileTaskActionResult>((resolve) => {
        resolveComplete = resolve;
      }),
    );

    const approve = button(panel.root, '同意');
    approve.click();
    approve.click();

    expect(panel.complete).toHaveBeenCalledTimes(1);
    expect(panel.complete).toHaveBeenCalledWith({
      action: 'approve',
      expectedVersion: 7,
      formCustom: 'Y',
      formPath: '9007199254740993',
      idempotencyKey: expect.stringMatching(/^mud-workflow:/),
      message: '',
      taskId: '9007199254740993',
    });
    expect(typeof panel.complete.mock.calls[0]?.[0].taskId).toBe('string');

    resolveComplete?.(result);
    await flush();

    expect(panel.onSuccess).toHaveBeenCalledWith(result);
    expect(panel.onStale).not.toHaveBeenCalled();
    expect(
      window.localStorage.getItem(
        'task-panel-test:task-intent:9007199254740993',
      ),
    ).toBeNull();
  });

  it('断网不提交并保留意见，超时重试复用同一幂等键', async () => {
    const panel = mountPanel();
    const timeout = Object.assign(new Error('timeout'), {
      code: 'ECONNABORTED',
    });
    panel.complete.mockRejectedValueOnce(timeout).mockResolvedValueOnce(result);
    await setOpinion(panel.root, '需要补充复核意见');
    panel.setOnline(false);

    button(panel.root, '驳回').click();
    await flush();

    expect(panel.complete).not.toHaveBeenCalled();
    expect(panel.root.textContent).toContain('网络已断开');
    expect(
      window.localStorage.getItem(
        'task-panel-test:task-intent:9007199254740993',
      ),
    ).toContain('需要补充复核意见');

    panel.setOnline(true);
    button(panel.root, '驳回').click();
    await flush();

    expect(panel.complete).toHaveBeenCalledTimes(1);
    expect(panel.root.textContent).toContain('请求超时');
    expect(panel.root.textContent).toContain('可直接重试');
    const firstKey = panel.complete.mock.calls[0]?.[0].idempotencyKey;

    button(panel.root, '驳回').click();
    await flush();

    expect(panel.complete).toHaveBeenCalledTimes(2);
    expect(panel.complete.mock.calls[1]?.[0].idempotencyKey).toBe(firstKey);
    expect(panel.complete.mock.calls[1]?.[0].message).toBe('需要补充复核意见');
    expect(panel.onSuccess).toHaveBeenCalledWith(result);
  });

  it('TASK_STALE 清理幂等意图且只通知详情刷新', async () => {
    const panel = mountPanel();
    panel.complete.mockRejectedValueOnce(
      new TaskStaleError('任务版本已过期，请刷新。'),
    );

    button(panel.root, '同意').click();
    await flush();

    expect(panel.onStale).toHaveBeenCalledTimes(1);
    expect(panel.onSuccess).not.toHaveBeenCalled();
    expect(mobileUi.showToast).toHaveBeenCalledWith('任务版本已过期，请刷新。');
    expect(
      window.localStorage.getItem(
        'task-panel-test:task-intent:9007199254740993',
      ),
    ).toBeNull();
  });

  it('业务表单办理不附加在线表单执行参数', async () => {
    const panel = mountPanel({ formCustom: 'N', formPath: '/business/leave' });

    button(panel.root, '同意').click();
    await flush();

    expect(panel.complete).toHaveBeenCalledWith({
      action: 'approve',
      expectedVersion: 7,
      formCustom: 'N',
      formPath: '/business/leave',
      idempotencyKey: expect.stringMatching(/^mud-workflow:/),
      message: '',
      taskId: '9007199254740993',
    });
  });

  it('认领成功后通知详情重载而不是跳回列表', async () => {
    const panel = mountPanel({
      actions: [{ code: 'claim', label: '认领', type: 'claim' }],
    });

    button(panel.root, '认领').click();
    await flush();

    expect(panel.claim).toHaveBeenCalledWith({
      expectedVersion: 7,
      idempotencyKey: expect.stringMatching(/^mud-workflow:claim:/),
      taskId: '9007199254740993',
    });
    expect(panel.onClaimed).toHaveBeenCalledWith(result);
    expect(panel.onSuccess).not.toHaveBeenCalled();
  });

  it('加签按 requiredFields 多选目标后一次性提交', async () => {
    const panel = mountPanel({
      actions: [
        {
          code: 'addSignature',
          label: '加签',
          requiredFields: ['userIds'],
          targets: [
            { userId: '1', userName: '甲' },
            { userId: '2', userName: '乙' },
          ],
          type: 'addSignature',
        },
      ],
    });

    button(panel.root, '加签').click();
    await flush();

    const targets = [
      ...document.querySelectorAll<HTMLButtonElement>('.target'),
    ];
    expect(targets).toHaveLength(2);
    targets[0]?.click();
    targets[1]?.click();
    await nextTick();
    expect(
      targets.every((target) => target.getAttribute('aria-pressed') === 'true'),
    ).toBe(true);

    document.querySelector<HTMLButtonElement>('.target-confirm')?.click();
    await flush();

    expect(panel.signature).toHaveBeenCalledWith({
      expectedVersion: 7,
      idempotencyKey: expect.stringMatching(/^mud-workflow:addSignature:/),
      message: '',
      operation: 'addSignature',
      targetUserIds: ['1', '2'],
      taskId: '9007199254740993',
    });
    expect(panel.onSuccess).toHaveBeenCalledWith(result);
  });

  it('未选择目标时确认按钮不可提交', async () => {
    const panel = mountPanel({
      actions: [
        {
          code: 'reductionSignature',
          label: '减签',
          requiredFields: ['userIds'],
          targets: [{ userId: '1', userName: '甲' }],
          type: 'reductionSignature',
        },
      ],
    });

    button(panel.root, '减签').click();
    await flush();

    const confirm =
      document.querySelector<HTMLButtonElement>('.target-confirm');
    expect(confirm?.disabled).toBe(true);
    confirm?.click();
    await flush();

    expect(panel.signature).not.toHaveBeenCalled();
  });

  it('目标弹窗内提交失败时在弹窗内展示错误并保留重试入口', async () => {
    const panel = mountPanel();
    panel.transfer.mockRejectedValueOnce(new Error('服务端拒绝'));
    button(panel.root, '转办').click();
    await flush();

    const target = document.querySelector<HTMLButtonElement>('.target');
    target?.click();
    await nextTick();
    document.querySelector<HTMLButtonElement>('.target-confirm')?.click();
    await flush();

    const error = document.querySelector('.target-error');
    expect(error?.textContent?.trim()).toBeTruthy();
    expect(
      document.querySelector('[role="dialog"]')?.contains(error ?? null),
    ).toBe(true);
    expect(panel.onSuccess).not.toHaveBeenCalled();
  });

  it('办理成功后清空意见与草稿，避免同一任务重载后旧意见被再次提交', async () => {
    const panel = mountPanel();
    await setOpinion(panel.root, '同意办理');
    expect(
      window.localStorage.getItem(
        'task-panel-test:task-draft:9007199254740993',
      ),
    ).toBe('同意办理');

    button(panel.root, '同意').click();
    await flush();

    expect(panel.onSuccess).toHaveBeenCalled();
    expect(panel.root.querySelector('textarea')?.value ?? '').toBe('');
    expect(
      window.localStorage.getItem(
        'task-panel-test:task-draft:9007199254740993',
      ),
    ).toBeNull();
  });

  it('挂载时恢复该任务的本地草稿', async () => {
    window.localStorage.setItem(
      'task-panel-test:task-draft:9007199254740993',
      '上次未提交',
    );
    const panel = mountPanel();
    await flush();

    expect(panel.root.querySelector('textarea')?.value).toBe('上次未提交');
  });

  it('只读或失效任务不渲染办理面板', () => {
    const readOnly = mountPanel({ readOnly: true });
    expect(readOnly.root.querySelector('.action-panel')).toBeNull();

    const invalid = mountPanel({ invalidReason: '流程已撤回' });
    expect(invalid.root.querySelector('.action-panel')).toBeNull();
  });

  it('ALREADY_PROCESSED 提示已处理并清理幂等意图', async () => {
    const panel = mountPanel();
    panel.complete.mockRejectedValueOnce(
      new WorkflowTaskActionError(
        WORKFLOW_TASK_ALREADY_PROCESSED,
        '相同请求正在办理',
      ),
    );

    button(panel.root, '同意').click();
    await flush();

    expect(panel.onStale).toHaveBeenCalledTimes(1);
    expect(panel.onSuccess).not.toHaveBeenCalled();
    expect(
      window.localStorage.getItem(
        'task-panel-test:task-intent:9007199254740993',
      ),
    ).toBeNull();
    expect(mobileUi.showToast).toHaveBeenCalled();
  });
});
