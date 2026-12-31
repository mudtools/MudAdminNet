import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import JobLogPanel from '../job-log-panel.vue';

const api = vi.hoisted(() => ({
  clean: vi.fn(),
  delete: vi.fn(),
  export: vi.fn(),
  list: vi.fn(),
}));

const state = vi.hoisted(() => ({
  router: { push: vi.fn() },
  search: {
    setCalls: [] as any[],
    values: {} as Record<string, any>,
  },
}));

vi.mock('@/api/monitor/joblog', () => ({
  jobLogClean: api.clean,
  jobLogDelete: api.delete,
  jobLogExport: api.export,
  jobLogList: api.list,
}));

vi.mock('vue-router', () => ({
  useRouter: () => state.router,
}));

vi.mock('../job-log-columns', () => ({ columns: [] }));

vi.mock('../job-log-detail-drawer.vue', () => ({
  default: { name: 'JobLogDetailDrawer', template: '<div />' },
}));

vi.mock('../job-log-search.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      name: 'JobLogSearchForm',
      emits: ['reset', 'submit'],
      setup(_: unknown, { expose, slots }: any) {
        expose({
          getValues: () => state.search.values,
          resetFields: () => {
            state.search.values = {};
          },
          setJobFilter: (filter?: { jobGroup?: string; jobName?: string }) => {
            state.search.setCalls.push(filter);
            state.search.values = {
              ...state.search.values,
              jobGroup: filter?.jobGroup,
              jobName: filter?.jobName,
            };
          },
        });
        return () => h('div', { class: 'search-form' }, slots.toolbar?.());
      },
    }),
  };
});

vi.mock('@/components', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    ExportButton: defineComponent({
      name: 'ExportButton',
      setup: () => () => h('button', 'export'),
    }),
    useVbenDrawer: () => [
      defineComponent({
        name: 'DrawerHost',
        setup: () => () => h('div'),
      }),
      { open: vi.fn(), setData: vi.fn() },
    ],
  };
});

vi.mock('@/components/vxe-table', () => ({
  addSortParams: vi.fn(),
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
    await import('../../../../document/__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});

vi.mock('@antdv-next/icons', async () => {
  const { defineComponent, h } = await import('vue');
  const icon = (name: string) =>
    defineComponent({
      name,
      setup: () => () => h('span'),
    });
  return {
    ClearOutlined: icon('ClearOutlined'),
    DeleteOutlined: icon('DeleteOutlined'),
    RobotOutlined: icon('RobotOutlined'),
  };
});

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Space: defineComponent({
      name: 'AntSpace',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    }),
    Spin: defineComponent({
      name: 'AntSpin',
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

const AButtonStub = {
  name: 'AButton',
  emits: ['click'],
  setup:
    (_: unknown, { emit, slots }: any) =>
    () =>
      h('button', { onClick: () => emit('click') }, slots.default?.()),
};

function mountPanel(jobFilter?: { jobGroup?: string; jobName?: string }) {
  return mount(JobLogPanel, {
    global: {
      directives: { access: {} },
      stubs: { 'a-button': AButtonStub, 'action-button': ActionButtonStub },
    },
    props: { jobFilter },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  state.search.setCalls = [];
  state.search.values = {};
  api.list.mockResolvedValue({ rows: [], total: 0 });
});

describe('执行历史任务预筛', () => {
  it('带入预筛时写入搜索表单、查询并按任务名与分组展示标签', async () => {
    const wrapper = mountPanel({ jobGroup: 'SYSTEM', jobName: '每日清理' });
    await flushPromises();

    expect(api.list).toHaveBeenCalledWith(
      expect.objectContaining({ jobGroup: 'SYSTEM', jobName: '每日清理' }),
    );
    expect(wrapper.text()).toContain('任务：每日清理（分组：SYSTEM）');
  });

  it('关闭预筛标签时通知父级清除', async () => {
    const wrapper = mountPanel({ jobGroup: 'SYSTEM', jobName: '每日清理' });
    await flushPromises();

    await wrapper.find('.tag-close').trigger('click');
    expect(wrapper.emitted('clearFilter')).toBeTruthy();
  });

  it('改填不同任务条件提交时通知父级同步，而非直接查询', async () => {
    const wrapper = mountPanel({ jobGroup: 'SYSTEM', jobName: '每日清理' });
    await flushPromises();
    api.list.mockClear();

    wrapper
      .findComponent({ name: 'JobLogSearchForm' })
      .vm.$emit('submit', { jobName: '新任务' });
    await flushPromises();

    expect(wrapper.emitted('changeFilter')?.[0]).toEqual([
      { jobGroup: undefined, jobName: '新任务' },
    ]);
    expect(api.list).not.toHaveBeenCalled();
  });

  it('清空任务条件提交或重置时通知父级清除', async () => {
    const wrapper = mountPanel({ jobGroup: 'SYSTEM', jobName: '每日清理' });
    await flushPromises();

    const search = wrapper.findComponent({ name: 'JobLogSearchForm' });
    search.vm.$emit('submit', { jobGroup: '', jobName: '' });
    await flushPromises();
    expect(wrapper.emitted('clearFilter')).toBeTruthy();

    const resetWrapper = mountPanel({
      jobGroup: 'SYSTEM',
      jobName: '每日清理',
    });
    await flushPromises();
    resetWrapper.findComponent({ name: 'JobLogSearchForm' }).vm.$emit('reset');
    await flushPromises();
    expect(resetWrapper.emitted('clearFilter')).toBeTruthy();
  });

  it('提交与预筛一致的条件时直接查询', async () => {
    const wrapper = mountPanel({ jobGroup: 'SYSTEM', jobName: '每日清理' });
    await flushPromises();
    api.list.mockClear();

    wrapper
      .findComponent({ name: 'JobLogSearchForm' })
      .vm.$emit('submit', { jobGroup: 'SYSTEM', jobName: '每日清理' });
    await flushPromises();

    expect(wrapper.emitted('changeFilter')).toBeFalsy();
    expect(wrapper.emitted('clearFilter')).toBeFalsy();
    expect(api.list).toHaveBeenCalledWith(
      expect.objectContaining({ jobGroup: 'SYSTEM', jobName: '每日清理' }),
    );
  });

  it('父级清除预筛时清空表单任务条件并重新查询', async () => {
    const wrapper = mountPanel({ jobGroup: 'SYSTEM', jobName: '每日清理' });
    await flushPromises();
    api.list.mockClear();

    await wrapper.setProps({ jobFilter: undefined });
    await flushPromises();

    expect(state.search.setCalls.at(-1)).toEqual({});
    expect(api.list).toHaveBeenCalled();
    expect(wrapper.text()).not.toContain('任务：每日清理');
  });
});
