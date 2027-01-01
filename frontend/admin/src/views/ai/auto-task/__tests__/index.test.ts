import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import AutoTaskPage from '../index.vue';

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

const modalConfirm = vi.hoisted(() => vi.fn());

vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));

const state = vi.hoisted(() => ({
  modalApi: {
    open: vi.fn(),
    setData: vi.fn(),
  },
  router: {
    push: vi.fn(),
  },
  search: { values: {} as Record<string, any> },
}));

vi.mock('vue-router', () => ({
  useRouter: () => state.router,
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

vi.mock('../auto-task-search.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      name: 'AutoTaskSearchForm',
      emits: ['reset', 'submit'],
      setup(_: unknown, { expose, slots }: any) {
        expose({
          getValues: () => state.search.values,
          resetFields: () => {
            state.search.values = {};
          },
          setValues: (values: Record<string, any>) => {
            state.search.values = values;
          },
        });
        return () => h('div', { class: 'search-form' }, slots.toolbar?.());
      },
    }),
  };
});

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
  dateCell: (value?: string) => value ?? '',
  formatDateTime: (value?: string) => (value ? `fmt:${value}` : ''),
}));

vi.mock('@/components', async () => {
  const { h } = await import('vue');
  return {
    Page: {
      name: 'PageStub',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('main', null, slots.default?.()),
    },
    useVbenModal: () => [
      {
        name: 'ModalHost',
        setup: () => () => h('div', { 'data-test': 'modal-host' }),
      },
      state.modalApi,
    ],
  };
});

vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: async (_ref: unknown, raw?: unknown) => {
    if (raw && typeof raw === 'object' && !(raw instanceof Event)) {
      return { ...(raw as Record<string, any>) };
    }
    return { ...state.search.values };
  },
  useTableQuery: (searchFormRef: any, tableRef: any) => ({
    query: async (params: Record<string, any> = {}) => {
      const formValues = (await searchFormRef.value?.getValues?.()) ?? {};
      await tableRef.value?.commitProxy('query', {
        ...formValues,
        ...params,
      });
    },
    reload: async (params: Record<string, any> = {}) => {
      const formValues = (await searchFormRef.value?.getValues?.()) ?? {};
      await tableRef.value?.commitProxy('reload', {
        ...formValues,
        ...params,
      });
    },
  }),
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

vi.mock('vxe-table', async () => {
  const { VxeGridStub } =
    await import('../../../document/__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});

vi.mock('@antdv-next/icons', async () => {
  const { defineComponent, h } = await import('vue');
  const icon = (name: string) =>
    defineComponent({
      name,
      setup: () => () => h('span', { class: 'icon', 'data-icon': name }),
    });
  return {
    AppstoreOutlined: icon('AppstoreOutlined'),
    BarsOutlined: icon('BarsOutlined'),
    LeftOutlined: icon('LeftOutlined'),
    PlusOutlined: icon('PlusOutlined'),
    ReloadOutlined: icon('ReloadOutlined'),
    RightOutlined: icon('RightOutlined'),
  };
});

vi.mock('@mud/ui/icons', () => ({
  IconifyIcon: {
    name: 'IconifyIcon',
    props: ['icon'],
    setup: () => () => null,
  },
}));

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Button: defineComponent({
      name: 'AntButton',
      props: ['danger', 'disabled', 'icon', 'loading', 'size', 'type'],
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
    }),
    Card: defineComponent({
      name: 'AntCard',
      props: ['size', 'styles'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', { class: 'card-stub' }, slots.default?.()),
    }),
    Dropdown: defineComponent({
      name: 'AntDropdown',
      props: ['menu', 'trigger'],
      setup(props: any) {
        return () =>
          h(
            'div',
            { class: 'dropdown' },
            ((props.menu?.items ?? []) as any[]).map((item: any) =>
              h(
                'button',
                {
                  'data-menu-key': item.key,
                  disabled: item.disabled,
                  onClick: () => props.menu?.onClick?.({ key: item.key }),
                },
                item.label,
              ),
            ),
          );
      },
    }),
    Empty: defineComponent({
      name: 'AntEmpty',
      props: ['description'],
      setup: (props: any) => () =>
        h('div', { class: 'empty' }, props.description),
    }),
    Modal: { confirm: modalConfirm },
    Pagination: defineComponent({
      name: 'AntPagination',
      props: ['current', 'pageSize', 'pageSizeOptions', 'showTotal', 'total'],
      setup: () => () => h('div', { class: 'pagination' }),
    }),
    Popover: defineComponent({
      name: 'AntPopover',
      props: ['trigger'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', { class: 'popover' }, slots.default?.()),
    }),
    Skeleton: defineComponent({
      name: 'AntSkeleton',
      props: ['active', 'paragraph'],
      setup: () => () => h('div', { class: 'skeleton' }),
    }),
    Segmented: defineComponent({
      name: 'AntSegmented',
      props: ['options', 'value'],
      emits: ['update:value', 'change'],
      setup(props: any, { emit }: any) {
        return () =>
          h(
            'div',
            { class: 'segmented' },
            (props.options ?? []).map((option: any) =>
              h(
                'button',
                {
                  'data-view': option.value,
                  onClick: () => {
                    emit('update:value', option.value);
                    emit('change', option.value);
                  },
                },
                option.label,
              ),
            ),
          );
      },
    }),
    Space: defineComponent({
      name: 'AntSpace',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', { class: 'ant-space' }, slots.default?.()),
    }),
    Spin: defineComponent({
      name: 'AntSpin',
      props: ['delay', 'size', 'spinning', 'styles'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', { class: 'spin' }, slots.default?.()),
    }),
    Tag: defineComponent({
      name: 'AntTag',
      props: ['color'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('span', { class: 'ant-tag' }, slots.default?.() ?? null),
    }),
    message,
  };
});

const ActionButton = {
  name: 'ActionButton',
  props: ['danger', 'disabled'],
  emits: ['click'],
  setup(props: any, { emit, slots }: any) {
    return () =>
      h(
        'button',
        {
          class: 'action-button',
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
};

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

function mountTab() {
  return mount(AutoTaskPage, {
    global: {
      directives: { access: {} },
      stubs: { 'action-button': ActionButton },
    },
  });
}

function findButton(wrapper: ReturnType<typeof mount>, text: string) {
  return wrapper
    .findAll('button')
    .find((item) => item.text().trim().includes(text));
}

async function switchToTable(wrapper: ReturnType<typeof mount>) {
  await wrapper.find('[data-view="table"]').trigger('click');
  await flushPromises();
}

beforeEach(() => {
  vi.clearAllMocks();
  modalConfirm.mockReset();
  state.search.values = {};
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

  it('表格视图渲染任务列：计划人话、状态派生、最近结果与不可用智能体', async () => {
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
    await switchToTable(wrapper);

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
    expect(state.router.push).toHaveBeenCalledWith({
      path: '/ai-ops/run-records',
      query: { jobId: '5001', jobName: '每日告警日报' },
    });

    await findButton(wrapper, '编辑')?.trigger('click');
    expect(state.modalApi.setData).toHaveBeenCalledWith({
      record: expect.objectContaining({ jobId: '5001' }),
    });
    expect(state.modalApi.open).toHaveBeenCalled();
  });

  it('删除经卡片动作二次确认后调用删除接口并刷新', async () => {
    api.list.mockResolvedValue([baseTask]);
    const wrapper = mountTab();
    await flushPromises();

    await findButton(wrapper, '删除')?.trigger('click');
    expect(api.remove).not.toHaveBeenCalled();
    expect(modalConfirm).toHaveBeenCalledTimes(1);
    const options = modalConfirm.mock.calls[0]?.[0];
    expect(options.content).toContain('每日告警日报');
    expect(options.okType).toBe('danger');
    await options.onOk();
    await flushPromises();
    expect(api.remove).toHaveBeenCalledWith('5001');
    expect(api.list).toHaveBeenCalledTimes(2);
  });

  it('卡片视图提交关键词后在客户端过滤', async () => {
    api.list.mockResolvedValue([
      baseTask,
      { ...baseTask, jobId: '5002', jobName: '周报生成' },
    ]);
    const wrapper = mountTab();
    await flushPromises();
    expect(wrapper.text()).toContain('每日告警日报');

    const searchForm = wrapper.findComponent({ name: 'AutoTaskSearchForm' });
    state.search.values = { keyword: '周报' };
    searchForm.vm.$emit('submit', { keyword: '周报' });
    await flushPromises();

    expect(wrapper.text()).toContain('周报生成');
    expect(wrapper.text()).not.toContain('每日告警日报');

    state.search.values = { keyword: '不存在' };
    searchForm.vm.$emit('submit', { keyword: '不存在' });
    await flushPromises();
    expect(wrapper.text()).toContain('没有符合条件的任务');
  });

  it('表格视图复用筛选条件，切换视图后保持同一批任务', async () => {
    api.list.mockResolvedValue([
      baseTask,
      { ...baseTask, jobId: '5002', jobName: '周报生成' },
    ]);
    const wrapper = mountTab();
    await flushPromises();
    expect(wrapper.findAll('.card-stub')).toHaveLength(2);

    await switchToTable(wrapper);
    expect(wrapper.findAll('.row')).toHaveLength(2);

    state.search.values = { keyword: '周报' };
    wrapper
      .findComponent({ name: 'AutoTaskSearchForm' })
      .vm.$emit('submit', { keyword: '周报' });
    await flushPromises();
    expect(wrapper.findAll('.row')).toHaveLength(1);
    expect(wrapper.text()).toContain('周报生成');
    expect(wrapper.text()).not.toContain('每日告警日报');

    await wrapper.find('[data-view="card"]').trigger('click');
    await flushPromises();
    expect(wrapper.findAll('.row')).toHaveLength(0);
    expect(wrapper.findAll('.card-stub')).toHaveLength(1);
  });
});
