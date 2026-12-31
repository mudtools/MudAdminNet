import { flushPromises, mount } from '@vue/test-utils';
import { nextTick } from 'vue';

import { Button, Input } from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import AutoTaskTab from '../auto-task-tab.vue';

const api = vi.hoisted(() => ({
  list: vi.fn(),
  pause: vi.fn(),
  remove: vi.fn(),
  resume: vi.fn(),
  trigger: vi.fn(),
}));

const message = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
}));

const state = vi.hoisted(() => ({
  modalApi: {
    open: vi.fn(),
    setData: vi.fn(),
  },
}));

vi.mock('@/api/ai/auto-task', () => ({
  aiAutoTaskList: api.list,
  aiAutoTaskPause: api.pause,
  aiAutoTaskRemove: api.remove,
  aiAutoTaskResume: api.resume,
  aiAutoTaskTrigger: api.trigger,
}));

vi.mock('../auto-task-form-modal.vue', () => ({
  default: { name: 'AutoTaskFormModal', template: '<div />' },
}));

vi.mock('@/utils/dict', () => ({
  dictLabel: (_options: unknown, value: string) => `label:${value}`,
  findDictOption: (_options: unknown, value: string) => ({
    label: value,
    listClass: 'success',
  }),
  getDictOptions: () => [],
}));

vi.mock('@mud/foundation', () => ({
  DictEnum: { AI_AGENT_RUN_STATUS: 'ai_agent_run_status' },
  formatDateTime: (value?: string) => (value ? `fmt:${value}` : ''),
}));

vi.mock('@/components', async () => {
  const { h } = await import('vue');
  return {
    useVbenModal: () => [
      {
        name: 'ModalHost',
        setup: () => () => h('div', { 'data-test': 'modal-host' }),
      },
      state.modalApi,
    ],
  };
});

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    Button: {
      name: 'AntButton',
      props: ['disabled', 'loading', 'type', 'size', 'danger', 'icon'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            {
              disabled: props.disabled,
              onClick: () => {
                if (!props.disabled) {
                  emit('click');
                }
              },
            },
            slots.default?.(),
          );
      },
    },
    Input: {
      name: 'AntInput',
      props: ['value', 'placeholder', 'allowClear'],
      emits: ['update:value', 'change'],
      setup(props: any, { emit }: any) {
        return () =>
          h('input', {
            onInput: (event: Event) => {
              emit('update:value', (event.target as HTMLInputElement).value);
            },
            placeholder: props.placeholder,
            value: props.value ?? '',
          });
      },
    },
    message,
    Select: {
      name: 'AntSelect',
      props: ['value', 'options', 'placeholder', 'allowClear'],
      emits: ['update:value', 'change'],
      setup(props: any) {
        return () =>
          h('div', {
            class: 'ant-select',
            'data-placeholder': props.placeholder,
            'data-value': JSON.stringify(props.value ?? null),
          });
      },
    },
    Space: {
      name: 'AntSpace',
      setup(_: any, { slots }: any) {
        return () => h('div', { class: 'ant-space' }, slots.default?.());
      },
    },
    Table: {
      name: 'AntTable',
      props: ['columns', 'dataSource', 'loading', 'pagination', 'rowKey'],
      setup(props: any, { slots }: any) {
        return () =>
          h('div', { class: 'ant-table' }, [
            ...(props.dataSource ?? []).flatMap((record: any) =>
              (props.columns ?? []).map((column: any) =>
                h(
                  'div',
                  {
                    class: `cell cell-${column.key}`,
                    'data-job': record.jobId,
                  },
                  slots.bodyCell?.({ column, record }) ?? null,
                ),
              ),
            ),
            (props.dataSource ?? []).length === 0
              ? h('div', { class: 'table-empty' }, slots.emptyText?.() ?? null)
              : null,
          ]);
      },
    },
    Tag: {
      name: 'AntTag',
      props: ['color'],
      setup(_: any, { slots }: any) {
        return () => h('span', { class: 'ant-tag' }, slots.default?.() ?? null);
      },
    },
  };
});

const baseTask = {
  agentAvailable: true,
  agentId: '1001',
  agentName: '巡检助手',
  budgetTokens: 0,
  cronExpression: '0 0 9 * * ?',
  jobId: '5001',
  jobName: '每日告警日报',
  lastRun: null,
  manageable: true,
  maxTurns: 10,
  nextFireTime: '2026-01-01 09:00:00',
  ownerUserId: '9001',
  paused: false,
  recipientUserIds: [],
  retryOnFailure: false,
  runIdentity: 'creator',
  schedule: { kind: 'daily', time: '09:00' },
  scheduled: true,
  syncState: 'synced',
  taskPrompt: '汇总昨日告警',
  timeoutSeconds: 600,
  triggerType: 'cron',
  writeToolWhitelist: [],
};

const modalConfirm = vi.fn();

function mountTab() {
  return mount(AutoTaskTab, {
    global: {
      directives: { access: {} },
    },
  });
}

function findButton(wrapper: ReturnType<typeof mount>, text: string) {
  return wrapper
    .findAllComponents(Button)
    .find((item) => item.text().trim().includes(text));
}

beforeEach(() => {
  vi.clearAllMocks();
  modalConfirm.mockReset();
  api.list.mockResolvedValue([]);
  api.pause.mockResolvedValue(true);
  api.resume.mockResolvedValue(true);
  api.trigger.mockResolvedValue(true);
  api.remove.mockResolvedValue(true);
  Object.defineProperty(window, 'modal', {
    configurable: true,
    value: { confirm: modalConfirm },
  });
});

describe('AI 自动任务列表', () => {
  it('空列表展示三步引导与新建入口', async () => {
    const wrapper = mountTab();
    await flushPromises();

    expect(wrapper.text()).toContain('还没有自动任务');
    expect(wrapper.text()).toContain('三步完成');
    const createButton = findButton(wrapper, '新建自动任务');
    expect(createButton).toBeDefined();
    await createButton?.trigger('click');
    expect(state.modalApi.setData).toHaveBeenCalledWith({ record: null });
    expect(state.modalApi.open).toHaveBeenCalled();
  });

  it('渲染任务列：计划人话、状态派生、最近结果与不可用智能体', async () => {
    api.list.mockResolvedValue([
      baseTask,
      {
        ...baseTask,
        agentAvailable: false,
        agentName: '',
        jobId: '5002',
        jobName: '每周汇总',
        lastRun: {
          createTime: '2026-01-01 09:00:00',
          deliveryStatus: 'Failed',
          errorCode: 'MODEL_TIMEOUT',
          id: '7001',
          resultSummary: '日报已生成',
          status: 'Failed',
        },
        schedule: { kind: 'weekly', time: '10:00', weekDay: 3 },
        syncState: 'pending',
      },
      {
        ...baseTask,
        jobId: '5003',
        jobName: '手动巡检',
        nextFireTime: null,
        schedule: { kind: 'manual' },
        triggerType: 'manual',
      },
    ]);

    const wrapper = mountTab();
    await flushPromises();

    const text = wrapper.text();
    expect(text).toContain('每日告警日报');
    expect(text).toContain('巡检助手');
    expect(text).toContain('每天 09:00');
    expect(text).toContain('已启用');
    expect(text).toContain('fmt:2026-01-01 09:00:00');
    expect(text).toContain('尚未运行');
    expect(text).toContain('每周汇总');
    expect(text).toContain('每周三 10:00');
    expect(text).toContain('待收敛');
    expect(text).toContain('智能体已不存在');
    expect(text).toContain('不可用');
    expect(text).toContain('label:Failed');
    expect(text).toContain('日报已生成');
    expect(text).toContain('手动巡检');
    expect(text).toContain('仅手动');
    expect(text).toContain('仅手动触发');
  });

  it('暂停/启用/立即运行调用对应接口并刷新列表', async () => {
    api.list.mockResolvedValue([baseTask]);
    const wrapper = mountTab();
    await flushPromises();

    await findButton(wrapper, '暂停')?.trigger('click');
    await flushPromises();
    expect(api.pause).toHaveBeenCalledWith('5001');
    expect(api.list).toHaveBeenCalledTimes(2);

    await findButton(wrapper, '立即运行')?.trigger('click');
    await flushPromises();
    expect(api.trigger).toHaveBeenCalledWith('5001');

    expect(findButton(wrapper, '启用')).toBeUndefined();

    api.list.mockResolvedValue([{ ...baseTask, paused: true }]);
    const pausedWrapper = mountTab();
    await flushPromises();
    await findButton(pausedWrapper, '启用')?.trigger('click');
    await flushPromises();
    expect(api.resume).toHaveBeenCalledWith('5001');
    expect(findButton(pausedWrapper, '暂停')).toBeUndefined();
    expect(findButton(pausedWrapper, '立即运行')).toBeUndefined();
  });

  it('查看运行记录与编辑分别下钻和打开弹窗', async () => {
    api.list.mockResolvedValue([baseTask]);
    const wrapper = mountTab();
    await flushPromises();

    await findButton(wrapper, '查看运行记录')?.trigger('click');
    expect(wrapper.emitted('viewRuns')?.[0]?.[0]).toEqual({
      jobId: '5001',
      jobName: '每日告警日报',
    });

    await findButton(wrapper, '编辑')?.trigger('click');
    expect(state.modalApi.setData).toHaveBeenCalledWith({
      record: expect.objectContaining({ jobId: '5001' }),
    });
    expect(state.modalApi.open).toHaveBeenCalled();
  });

  it('删除需二次确认后调用删除接口并刷新', async () => {
    api.list.mockResolvedValue([baseTask]);
    const wrapper = mountTab();
    await flushPromises();

    await findButton(wrapper, '删除')?.trigger('click');
    expect(api.remove).not.toHaveBeenCalled();
    expect(modalConfirm).toHaveBeenCalledTimes(1);
    const options = modalConfirm.mock.calls[0]?.[0];
    expect(options.content).toContain('每日告警日报');
    await options.onOk();
    expect(api.remove).toHaveBeenCalledWith('5001');
    expect(api.list).toHaveBeenCalledTimes(2);
  });

  it('关键词筛选在客户端过滤行', async () => {
    api.list.mockResolvedValue([
      baseTask,
      { ...baseTask, jobId: '5002', jobName: '周报生成' },
    ]);
    const wrapper = mountTab();
    await flushPromises();
    expect(wrapper.text()).toContain('每日告警日报');

    const keywordInput = wrapper.findAllComponents(Input)[0];
    if (!keywordInput) {
      throw new Error('未找到关键词输入框');
    }
    keywordInput.vm.$emit('update:value', '周报');
    await nextTick();

    expect(wrapper.text()).toContain('周报生成');
    expect(wrapper.text()).not.toContain('每日告警日报');

    keywordInput.vm.$emit('update:value', '不存在');
    await nextTick();
    expect(wrapper.text()).toContain('没有符合条件的任务');
  });
});
