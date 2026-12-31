import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import AgentRunRecords from '../agent-run-records.vue';

const api = vi.hoisted(() => ({
  cancel: vi.fn(),
  info: vi.fn(),
  page: vi.fn(),
  redeliver: vi.fn(),
  remove: vi.fn(),
  retry: vi.fn(),
}));

const state = vi.hoisted(() => ({
  route: { query: {} as Record<string, any> },
  router: { replace: vi.fn() },
  search: { values: {} as Record<string, any> },
}));

vi.mock('@/api/ai/agent-run', () => ({
  aiAgentRunCancel: api.cancel,
  aiAgentRunInfo: api.info,
  aiAgentRunPage: api.page,
  aiAgentRunRedeliver: api.redeliver,
  aiAgentRunRemove: api.remove,
  aiAgentRunRetry: api.retry,
}));

vi.mock('vue-router', () => ({
  useRoute: () => state.route,
  useRouter: () => state.router,
}));

vi.mock('../agent-run-detail-modal.vue', () => ({
  default: { name: 'AgentRunDetailModal', template: '<div />' },
}));

vi.mock('../agent-run-search.vue', async () => {
  const { defineComponent } = await import('vue');
  return {
    default: defineComponent({
      name: 'AgentRunSearch',
      emits: ['reset', 'submit'],
      setup(_: unknown, { expose, slots }: any) {
        expose({
          getValues: () => state.search.values,
          resetFields: () => {
            state.search.values = {};
          },
          setValues: (values: Record<string, any>) => {
            state.search.values = { ...state.search.values, ...values };
          },
        });
        return () => h('div', { class: 'search-form' }, slots.toolbar?.());
      },
    }),
  };
});

vi.mock('@/utils/dict', () => ({
  dictLabel: (_options: unknown, value: string) => `label:${value}`,
  findDictOption: () => ({ label: '', listClass: 'success' }),
  getDictOptions: () => [],
}));

vi.mock('@/utils/modal', () => ({
  confirmDeleteModal: vi.fn(),
}));

vi.mock('@mud/foundation', () => ({
  DictEnum: {
    AI_AGENT_RUN_DELIVERY: 'ai_agent_run_delivery',
    AI_AGENT_RUN_IDENTITY: 'ai_agent_run_identity',
    AI_AGENT_RUN_STATUS: 'ai_agent_run_status',
  },
  dateCell: (value?: string) => value ?? '',
  toDayRangeParam: () => ({ beginTime: undefined, endTime: undefined }),
}));

vi.mock('@/components', async () => {
  const { h: createElement } = await import('vue');
  return {
    useVbenModal: () => [
      {
        name: 'ModalHost',
        setup: () => () => createElement('div'),
      },
      { open: vi.fn(), setData: vi.fn() },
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
      await tableRef.value?.commitProxy('query', { ...formValues, ...params });
    },
    reload: async (params: Record<string, any> = {}) => {
      const formValues = (await searchFormRef.value?.getValues?.()) ?? {};
      await tableRef.value?.commitProxy('reload', { ...formValues, ...params });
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
  const { defineComponent, h: createElement } = await import('vue');
  const icon = (name: string) =>
    defineComponent({
      name,
      setup: () => () => createElement('span'),
    });
  return {
    DeleteOutlined: icon('DeleteOutlined'),
    ReloadOutlined: icon('ReloadOutlined'),
  };
});

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Button: defineComponent({
      name: 'AntButton',
      props: ['icon', 'size', 'type'],
      emits: ['click'],
      setup:
        (props: any, { emit, slots }: any) =>
        () =>
          h(
            'button',
            { disabled: props.disabled, onClick: () => emit('click') },
            slots.default?.(),
          ),
    }),
    Space: defineComponent({
      name: 'AntSpace',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    }),
    Spin: defineComponent({
      name: 'AntSpin',
      props: ['delay', 'size', 'spinning', 'styles'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    }),
    Tag: defineComponent({
      name: 'AntTag',
      props: {
        closable: { default: false, type: Boolean },
        color: String,
      },
      emits: ['close'],
      setup:
        (props: any, { emit, slots }: any) =>
        () =>
          h('span', { class: 'ant-tag' }, [
            slots.default?.(),
            props.closable
              ? h('button', {
                  class: 'tag-close',
                  onClick: () => emit('close'),
                })
              : null,
          ]),
    }),
  };
});

const ActionButtonStub = {
  name: 'ActionButton',
  emits: ['click'],
  setup:
    (_: unknown, { emit, slots }: any) =>
    () =>
      h('button', { onClick: () => emit('click') }, slots.default?.()),
};

function mountRecords(props: { jobId?: string; jobName?: string } = {}) {
  return mount(AgentRunRecords, {
    global: {
      directives: { access: {} },
      stubs: { 'action-button': ActionButtonStub },
    },
    props,
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  state.route = { query: {} };
  state.search.values = {};
  api.page.mockResolvedValue({ rows: [], total: 0 });
});

describe('AI 运行记录列表', () => {
  it('预筛任务以可移除标签展示，关闭后请求清除筛选', async () => {
    const wrapper = mountRecords({ jobId: '5001', jobName: '每日告警日报' });
    await flushPromises();

    expect(wrapper.text()).toContain('任务：每日告警日报');
    expect(api.page).toHaveBeenCalledWith(
      expect.objectContaining({ jobId: '5001' }),
    );

    await wrapper.find('.tag-close').trigger('click');
    expect(wrapper.emitted('clearFilter')).toBeTruthy();
  });

  it('预筛任务无名称时回退展示任务 ID', async () => {
    const wrapper = mountRecords({ jobId: '5001' });
    await flushPromises();

    expect(wrapper.text()).toContain('任务：5001');
  });

  it('提交不同任务 ID 时请求同步预筛而非直接查询', async () => {
    const wrapper = mountRecords({ jobId: '5001', jobName: '每日告警日报' });
    await flushPromises();
    api.page.mockClear();

    state.search.values = { jobId: '5002' };
    wrapper
      .findComponent({ name: 'AgentRunSearch' })
      .vm.$emit('submit', { jobId: '5002' });
    await flushPromises();

    expect(wrapper.emitted('changeFilter')?.[0]).toEqual(['5002']);
    expect(wrapper.emitted('clearFilter')).toBeFalsy();
    expect(api.page).not.toHaveBeenCalled();
  });

  it('清空预筛任务 ID 提交时请求清除筛选', async () => {
    const wrapper = mountRecords({ jobId: '5001', jobName: '每日告警日报' });
    await flushPromises();

    wrapper
      .findComponent({ name: 'AgentRunSearch' })
      .vm.$emit('submit', { jobId: '' });
    await flushPromises();

    expect(wrapper.emitted('clearFilter')).toBeTruthy();
  });

  it('提交与预筛一致的任务 ID 时直接查询', async () => {
    const wrapper = mountRecords({ jobId: '5001', jobName: '每日告警日报' });
    await flushPromises();
    api.page.mockClear();

    state.search.values = { jobId: '5001' };
    wrapper
      .findComponent({ name: 'AgentRunSearch' })
      .vm.$emit('submit', { jobId: '5001' });
    await flushPromises();

    expect(wrapper.emitted('changeFilter')).toBeFalsy();
    expect(wrapper.emitted('clearFilter')).toBeFalsy();
    expect(api.page).toHaveBeenCalledWith(
      expect.objectContaining({ jobId: '5001' }),
    );
  });
});
