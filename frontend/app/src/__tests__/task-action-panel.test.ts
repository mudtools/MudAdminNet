import type { NetworkMonitor } from '@/composables/network';
import type { MobileProjectionResolver } from '@/services/mobile-projection';
import type { MobileTaskActionResult, MobileTaskDetail } from '@/types/mobile';
import type { ApplicationRuntime } from '@mud/core';

import { createApp, nextTick } from 'vue';

import TaskActionPanel from '@/components/TaskActionPanel.vue';
import { networkKey, projectionKey, runtimeKey } from '@/types/injection';
import { TaskStaleError } from '@/utils/errors';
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
    fieldPermissions: {},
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
  const complete = vi.fn().mockResolvedValue(result);
  const transfer = vi.fn().mockResolvedValue(result);
  const onSuccess = vi.fn();
  const onStale = vi.fn();
  const root = document.createElement('div');
  document.body.append(root);
  const projection = {
    complete,
    transfer,
  } as unknown as MobileProjectionResolver;
  const network = {
    get online() {
      return online;
    },
    refresh: () => online,
    source: 'h5',
    start: async () => undefined,
    stop: async () => undefined,
  } satisfies NetworkMonitor;
  const runtime = {
    session: { namespace: 'task-panel-test' },
  } as unknown as ApplicationRuntime;
  const app = createApp(TaskActionPanel, {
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
    complete,
    onStale,
    onSuccess,
    root,
    setOnline(value: boolean) {
      online = value;
    },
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
    expect(document.getElementById('transfer-title')?.textContent).toBe(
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
      '.transfer-panel .van-button',
    );
    if (!target || !confirm) throw new Error('转办弹窗控件未渲染');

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
});
