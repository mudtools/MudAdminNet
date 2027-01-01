import { mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import RunRecordsIndex from '../index.vue';

const state = vi.hoisted(() => ({
  allowed: new Set<string>(),
  route: {
    path: '/ai-ops/run-records',
    query: {} as Record<string, string | undefined>,
  },
  router: {
    push: vi.fn(),
    replace: vi.fn(),
  },
}));

const access = vi.hoisted(() => ({
  hasAccessByCodes: vi.fn((codes: string[]) =>
    codes.every((code) => state.allowed.has(code)),
  ),
}));

vi.mock('@/components/access', () => ({
  useAccess: () => access,
}));

vi.mock('vue-router', () => ({
  useRoute: () => state.route,
  useRouter: () => state.router,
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
  };
});

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  const Tabs = defineComponent({
    name: 'AntTabs',
    props: ['activeKey'],
    setup:
      (_: unknown, { slots }: any) =>
      () =>
        h('div', { class: 'tabs' }, slots.default?.()),
  });
  const TabPane = defineComponent({
    name: 'AntTabPane',
    props: ['tab'],
    setup:
      (props: any, { slots }: any) =>
      () =>
        h(
          'section',
          { class: 'tab-pane', 'data-tab': props.tab },
          slots.default?.(),
        ),
  });
  return { TabPane, Tabs };
});

vi.mock('../../agent-run/agent-run-records.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      emits: ['changeFilter', 'clearFilter'],
      name: 'AgentRunRecordsStub',
      props: ['jobId', 'jobName'],
      setup:
        (props: any, { emit }: any) =>
        () =>
          h(
            'div',
            {
              class: 'records-stub',
              'data-job': props.jobId ?? '',
              'data-job-name': props.jobName ?? '',
            },
            [
              h('button', {
                class: 'clear-filter',
                onClick: () => emit('clearFilter'),
              }),
              h('button', {
                class: 'change-filter',
                onClick: () => emit('changeFilter', '5002'),
              }),
            ],
          ),
    },
  };
});

vi.mock('../session-ops-tab.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'SessionOpsTabStub',
      setup: () => () => h('div', { class: 'session-tab-stub' }),
    },
  };
});

vi.mock('../workflow-run-ops-tab.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'WorkflowRunOpsTabStub',
      setup: () => () => h('div', { class: 'workflow-tab-stub' }),
    },
  };
});

vi.mock('../eval-run-ops-tab.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'EvalRunOpsTabStub',
      setup: () => () => h('div', { class: 'eval-tab-stub' }),
    },
  };
});

vi.mock('../knowledge-index-tab.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'KnowledgeIndexTabStub',
      setup: () => () => h('div', { class: 'knowledge-tab-stub' }),
    },
  };
});

const ALL_CODES = [
  'ai:agent-run:list',
  'ai:chat-session:list',
  'ai:workflow-run:list',
  'ai:eval:list',
  'ai:knowledge:document:list',
];

function mountPage() {
  return mount(RunRecordsIndex, {
    global: {
      mocks: { $t: (key: string) => key },
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  state.allowed = new Set(ALL_CODES);
  state.route = { path: '/ai-ops/run-records', query: {} };
});

describe('AI 运行记录中心', () => {
  it('默认展示自动任务运行标签，并从路由 query 读取任务预筛', () => {
    state.route = {
      path: '/ai-ops/run-records',
      query: { jobId: '5001', jobName: '每日告警日报' },
    };
    const wrapper = mountPage();
    const records = wrapper.findComponent({ name: 'AgentRunRecordsStub' });

    expect(records.exists()).toBe(true);
    expect(records.props('jobId')).toBe('5001');
    expect(records.props('jobName')).toBe('每日告警日报');
    expect(wrapper.findAll('.tab-pane')).toHaveLength(5);
  });

  it('清除任务预筛时仅移除任务相关 query', async () => {
    state.route = {
      path: '/ai-ops/run-records',
      query: { id: '7001', jobId: '5001', jobName: '每日告警日报' },
    };
    const wrapper = mountPage();

    await wrapper.find('.clear-filter').trigger('click');

    expect(state.router.replace).toHaveBeenCalledWith({
      path: '/ai-ops/run-records',
      query: { id: '7001' },
    });
  });

  it('手动改填任务 ID 时更新 query 并移除旧任务名', async () => {
    state.route = {
      path: '/ai-ops/run-records',
      query: { jobId: '5001', jobName: '每日告警日报' },
    };
    const wrapper = mountPage();

    await wrapper.find('.change-filter').trigger('click');

    expect(state.router.replace).toHaveBeenCalledWith({
      path: '/ai-ops/run-records',
      query: expect.objectContaining({ jobId: '5002' }),
    });
    const query = state.router.replace.mock.calls[0]?.[0]?.query;
    expect(query.jobName).toBeUndefined();
  });

  it('按权限隐藏无权访问的标签页', () => {
    state.allowed = new Set(['ai:agent-run:list', 'ai:eval:list']);
    const wrapper = mountPage();

    expect(wrapper.findAll('.tab-pane')).toHaveLength(2);
    expect(wrapper.find('.workflow-tab-stub').exists()).toBe(false);
  });

  it('路由 query 指定标签页时初始激活对应页签', () => {
    state.route = {
      path: '/ai-ops/run-records',
      query: { tab: 'workflow' },
    };
    const wrapper = mountPage();

    expect(wrapper.find('.workflow-tab-stub').exists()).toBe(true);
    expect(wrapper.find('.records-stub').exists()).toBe(false);
  });

  it('无权访问指定标签页时回退到首个可见页签', () => {
    state.allowed = new Set(['ai:agent-run:list', 'ai:eval:list']);
    state.route = {
      path: '/ai-ops/run-records',
      query: { tab: 'workflow' },
    };
    const wrapper = mountPage();

    expect(wrapper.find('.records-stub').exists()).toBe(true);
  });
});
