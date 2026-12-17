import type {
  AiPendingAction,
  AiPendingActionKind,
  AiSchedulingActionDetails,
} from '@mud/contracts/ai';

import { mount } from '@vue/test-utils';

import { describe, expect, it } from 'vitest';

import ToolActionCard from './tool-action-card.vue';

function build(overrides: Partial<AiPendingAction> = {}): AiPendingAction {
  return {
    id: 'p-1',
    title: '清理过期登录日志',
    format: 'docx',
    summary: '按你的要求整理调度提案。',
    actionKind: 'document',
    detailsJson: null,
    ...overrides,
  };
}

function scheduling(
  actionKind: AiPendingActionKind,
  details: AiSchedulingActionDetails,
  overrides: Partial<AiPendingAction> = {},
) {
  return build({
    actionKind,
    detailsJson: JSON.stringify(details),
    ...overrides,
  });
}

const triggerDetails: AiSchedulingActionDetails = {
  action: 'trigger',
  taskDisplayName: '清理过期登录日志',
  executorName: 'CleanLoginLogExecutor',
  group: 'default',
  jobParams: '{"days":30}',
  wfContext: '{"taskId":9}',
  preview: { nextFireTime: '2026-12-16T02:00:00Z' },
};

describe('ToolActionCard 调度提案', () => {
  it('手动触发：展示目标、参数与下一次计划触发时刻', () => {
    const wrapper = mount(ToolActionCard, {
      props: { action: scheduling('scheduling_trigger', triggerDetails) },
    });

    const text = wrapper.text();
    expect(text).toContain('手动触发');
    expect(text).toContain('清理过期登录日志');
    expect(text).toContain('CleanLoginLogExecutor');
    expect(text).toContain('{"days":30}');
    expect(text).toContain('工作流上下文');
    expect(text).toContain('{"taskId":9}');
    expect(text).toContain('下一次计划触发');
    expect(text).toContain('2026-12-16T02:00:00Z');
    expect(text).toContain('确认触发');
    expect(wrapper.emitted('confirm')).toBeUndefined();
  });

  it('暂停：展示当前触发器状态与是否已排入计划', () => {
    const wrapper = mount(ToolActionCard, {
      props: {
        action: scheduling('scheduling_pause', {
          action: 'pause',
          taskDisplayName: '同步订单数据',
          jobKey: 'sync-order',
          preview: { triggerState: 'PAUSED', scheduled: false },
        }),
      },
    });

    const text = wrapper.text();
    expect(text).toContain('暂停任务');
    expect(text).toContain('PAUSED');
    expect(text).toContain('否');
    expect(text).toContain('确认暂停');
  });

  it('恢复：标签与确认文案区分于暂停', () => {
    const wrapper = mount(ToolActionCard, {
      props: {
        action: scheduling('scheduling_resume', {
          action: 'resume',
          taskDisplayName: '同步订单数据',
          preview: { triggerState: 'NORMAL', scheduled: true },
        }),
      },
    });

    const text = wrapper.text();
    expect(text).toContain('恢复任务');
    expect(text).toContain('是');
    expect(text).toContain('确认恢复');
  });

  it('新建自定义任务：强制暂停态可见，且给出 Cron 表达式', () => {
    const wrapper = mount(ToolActionCard, {
      props: {
        action: scheduling('scheduling_add_job', {
          action: 'add_job',
          body: {
            jobName: '夜间对账',
            executorName: 'ReconcileExecutor',
            triggerType: 'CRON',
            cronExpression: '0 30 2 * * ?',
            jobParams: '{"shopId":"S001"}',
            maxRetryTimes: 3,
            retryInterval: 60,
            description: '每日凌晨对账',
            paused: true,
          },
          preview: { changedFields: ['jobName', 'cronExpression'] },
        }),
      },
    });

    const text = wrapper.text();
    expect(text).toContain('新建任务');
    expect(text).toContain('夜间对账');
    expect(text).toContain('0 30 2 * * ?');
    expect(text).toContain('暂停中');
    expect(text).toContain('变更字段');
    expect(text).toContain('jobName、cronExpression');
    expect(text).toContain('确认新建');
  });

  it('修改自定义任务：展示变更字段与后续触发时刻', () => {
    const wrapper = mount(ToolActionCard, {
      props: {
        action: scheduling('scheduling_update_job', {
          action: 'update_job',
          jobId: '1761900000000000042',
          body: {
            jobName: '夜间对账',
            executorName: 'ReconcileExecutor',
            triggerType: 'INTERVAL',
            intervalSeconds: 3600,
            paused: false,
          },
          preview: {
            changedFields: ['intervalSeconds'],
            nextFireTimes: ['2026-12-16T03:00:00Z'],
          },
        }),
      },
    });

    const text = wrapper.text();
    expect(text).toContain('修改任务');
    expect(text).toContain('3600');
    expect(text).toContain('运行中');
    expect(text).toContain('2026-12-16T03:00:00Z');
    expect(text).toContain('确认修改');
  });

  it('detailsJson 损坏时降级：不渲染要素行，仍保留类型标签与确认入口', () => {
    const wrapper = mount(ToolActionCard, {
      props: {
        action: build({
          actionKind: 'scheduling_trigger',
          detailsJson: '{不是合法 JSON',
        }),
      },
    });

    expect(wrapper.find('ul').exists()).toBe(false);
    expect(wrapper.text()).toContain('手动触发');
    expect(wrapper.text()).toContain('确认触发');
    expect(wrapper.text()).not.toContain('下一次计划触发');
  });

  it('点击取消与确认分别抛出对应事件', async () => {
    const wrapper = mount(ToolActionCard, {
      props: {
        action: scheduling('scheduling_trigger', triggerDetails),
      },
    });

    // antdv-next 的 Button 在 loading 期间会吞掉点击，因此事件断言用非 loading 态
    const buttonWith = (text: string) =>
      wrapper
        .findAll('button')
        .find((node) => node.text().replace(/\s+/g, '').includes(text));

    await buttonWith('取消')?.trigger('click');
    expect(wrapper.emitted('cancel')).toHaveLength(1);
    expect(wrapper.emitted('confirm')).toBeUndefined();

    await buttonWith('确认触发')?.trigger('click');
    expect(wrapper.emitted('confirm')).toHaveLength(1);
  });
});
