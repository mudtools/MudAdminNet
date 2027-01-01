import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import EvalRunOpsTab from '../eval-run-ops-tab.vue';
import SessionOpsTab from '../session-ops-tab.vue';
import WorkflowRunOpsTab from '../workflow-run-ops-tab.vue';

const api = vi.hoisted(() => ({
  evalPage: vi.fn(),
  orchestrationPage: vi.fn(),
  sessionPage: vi.fn(),
}));

const drawer = vi.hoisted(() => ({
  api: { open: vi.fn(), setData: vi.fn() },
}));

const state = vi.hoisted(() => ({
  search: {} as Record<string, any>,
}));

const range = vi.hoisted(() => ({
  beginTime: '2026-01-01T16:00:00.000Z',
  endTime: '2026-01-02T16:00:00.000Z',
}));

vi.mock('@/api/ai/agent-run', () => ({
  aiChatSessionOpsPage: api.sessionPage,
}));

vi.mock('@/api/ai/orchestration', () => ({
  aiOrchestrationRunOpsPage: api.orchestrationPage,
}));

vi.mock('@/api/ai/eval', () => ({
  aiEvalRunOpsPage: api.evalPage,
}));

vi.mock('@/components', async () => {
  const { defineComponent, h: createElement } = await import('vue');
  return {
    useVbenDrawer: () => [
      defineComponent({
        name: 'DrawerHost',
        setup: () => () => createElement('div'),
      }),
      drawer.api,
    ],
  };
});

vi.mock('@/components/table', async () => {
  const { defineComponent, h: createElement } = await import('vue');
  return {
    SearchForm: defineComponent({
      name: 'SearchForm',
      setup(_: unknown, { expose, slots }: any) {
        expose({ getValues: () => ({ ...state.search }) });
        return () =>
          createElement('div', { class: 'search-form' }, slots.toolbar?.());
      },
    }),
  };
});

vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: async () => ({ ...state.search }),
  useTableQuery: (_search: unknown, table: any) => ({
    reload: async (params: Record<string, any> = {}) => {
      await table.value?.commitProxy('reload', { ...state.search, ...params });
    },
  }),
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

vi.mock('@/utils/dict', () => ({
  dictLabel: (_options: unknown, value: string) => `label:${value}`,
  findDictOption: (_options: unknown, value: string) => ({
    label: value,
    listClass: 'danger',
  }),
  getDictOptions: () => [],
}));

vi.mock('@mud/foundation', () => ({
  dateCell: (value?: string) => value ?? '',
  DictEnum: {
    AI_EVAL_RUN_STATUS: 'ai_eval_run_status',
    AI_WORKFLOW_RUN_SOURCE: 'ai_workflow_run_source',
    AI_WORKFLOW_RUN_STATUS: 'ai_workflow_run_status',
  },
  toDayRangeParam: (value?: unknown) => (value ? range : {}),
}));

vi.mock('vxe-table', async () => {
  const { VxeGridStub } =
    await import('../../../document/__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});

vi.mock('@antdv-next/icons', async () => {
  const { defineComponent, h: createElement } = await import('vue');
  return {
    ReloadOutlined: defineComponent({
      name: 'ReloadOutlined',
      setup: () => () => createElement('span'),
    }),
  };
});

vi.mock('antdv-next', async () => {
  const { defineComponent, h: createElement } = await import('vue');
  const Button = defineComponent({
    name: 'AntButton',
    props: ['icon'],
    emits: ['click'],
    setup:
      (_: unknown, { emit, slots }: any) =>
      () =>
        createElement(
          'button',
          { onClick: () => emit('click') },
          slots.default?.(),
        ),
  });
  const Space = defineComponent({
    name: 'AntSpace',
    setup:
      (_: unknown, { slots }: any) =>
      () =>
        createElement('div', slots.default?.()),
  });
  const Tag = defineComponent({
    name: 'AntTag',
    props: ['color'],
    setup:
      (_: unknown, { slots }: any) =>
      () =>
        createElement('span', slots.default?.()),
  });
  return { Button, Space, Tag };
});

vi.mock('../../eval/eval-report-drawer.vue', async () => {
  const { defineComponent, h: createElement } = await import('vue');
  return {
    default: defineComponent({
      name: 'EvalReportDrawerStub',
      setup: () => () => createElement('div'),
    }),
  };
});

vi.mock('../session-ops-detail-drawer.vue', async () => {
  const { defineComponent, h: createElement } = await import('vue');
  return {
    default: defineComponent({
      name: 'SessionOpsDetailDrawerStub',
      setup: () => () => createElement('div'),
    }),
  };
});

vi.mock('../workflow-run-timeline-drawer.vue', async () => {
  const { defineComponent, h: createElement } = await import('vue');
  return {
    default: defineComponent({
      name: 'WorkflowRunTimelineDrawerStub',
      setup: () => () => createElement('div'),
    }),
  };
});

const ActionButtonStub = {
  name: 'ActionButton',
  emits: ['click'],
  setup:
    (_: unknown, { emit, slots }: any) =>
    () =>
      h(
        'button',
        { onClick: (event: Event) => emit('click', event) },
        slots.default?.(),
      ),
};

function mountTab(component: unknown) {
  return mount(component as any, {
    global: {
      directives: { access: {} },
      mocks: { $t: (key: string) => key },
      stubs: { 'action-button': ActionButtonStub },
    },
  });
}

const sessionRow = {
  agentId: '5',
  agentVersionId: '6',
  createTime: '2026-01-01T00:00:00Z',
  inputTokens: 10,
  lastMessageAt: '2026-01-01T00:00:00Z',
  modelKey: 'gpt-test',
  outputTokens: 20,
  scopeId: '1',
  scopeKind: 'agent',
  sessionId: 's-1',
  title: '日常问答',
  turnCount: 2,
  userId: '1',
  userName: 'zhangsan',
  userNickName: '张三',
};

const workflowRow = {
  agentId: 7,
  agentVersionId: 8,
  budgetNodes: 10,
  budgetTokens: 1000,
  createTime: '2026-01-01T00:00:00Z',
  currentNodeId: null,
  errorCode: null,
  errorMessage: null,
  finishedAt: null,
  forkedFromCheckpointId: null,
  jobId: '5001',
  orchestrationMode: 'graph',
  runId: 'r-1',
  runKey: 'run-1',
  sessionId: null,
  source: 'automation',
  startedAt: '2026-01-01T00:00:00Z',
  status: 'Failed',
  usedNodes: 2,
  usedTokens: 400,
};

const evalRow = {
  avgScore: 0.5,
  createTime: '2026-01-01T00:00:00Z',
  errorCode: null,
  errorMessage: null,
  evalSetId: '12',
  evalSetName: '回归集合',
  finishedAt: null,
  passedCases: 1,
  runId: '101',
  startedAt: '2026-01-01T00:00:00Z',
  status: 'Failed',
  strategyLabel: 'baseline',
  totalCases: 2,
};

beforeEach(() => {
  vi.clearAllMocks();
  state.search = {};
  api.sessionPage.mockResolvedValue({ rows: [], total: 0 });
  api.orchestrationPage.mockResolvedValue({ rows: [], total: 0 });
  api.evalPage.mockResolvedValue({ rows: [], total: 0 });
});

describe('运行记录中心标签页', () => {
  it('对话记录按筛选参数查询并在详情操作时传入会话标识', async () => {
    state.search = {
      agentId: '',
      keyword: ' 张三 ',
      runDate: ['2026-01-01', '2026-01-01'],
    };
    api.sessionPage.mockResolvedValue({ rows: [sessionRow], total: 1 });
    const wrapper = mountTab(SessionOpsTab);
    await flushPromises();

    expect(api.sessionPage).toHaveBeenCalledWith({
      beginUtc: range.beginTime,
      endExclusiveUtc: range.endTime,
      keyword: '张三',
      pageNum: 1,
      pageSize: 10,
    });

    await wrapper.findComponent({ name: 'ActionButton' }).trigger('click');
    expect(drawer.api.setData).toHaveBeenCalledWith({ sessionId: 's-1' });
    expect(drawer.api.open).toHaveBeenCalled();
  });

  it('编排图运行按来源状态与任务查询并在详情操作时传入运行行', async () => {
    state.search = {
      agentId: ' 7 ',
      jobId: '',
      runDate: ['2026-01-01', '2026-01-01'],
      source: 'automation',
      status: 'Failed',
    };
    api.orchestrationPage.mockResolvedValue({
      rows: [workflowRow],
      total: 1,
    });
    const wrapper = mountTab(WorkflowRunOpsTab);
    await flushPromises();

    expect(api.orchestrationPage).toHaveBeenCalledWith({
      agentId: '7',
      beginUtc: range.beginTime,
      endExclusiveUtc: range.endTime,
      pageNum: 1,
      pageSize: 10,
      source: 'automation',
      status: 'Failed',
    });

    await wrapper.findComponent({ name: 'ActionButton' }).trigger('click');
    expect(drawer.api.setData).toHaveBeenCalledWith(
      expect.objectContaining({
        run: expect.objectContaining({ runId: 'r-1' }),
      }),
    );
    expect(drawer.api.open).toHaveBeenCalled();
  });

  it('评测运行按状态与评测集查询并在查看报告时传入运行标识', async () => {
    state.search = {
      evalSetId: ' 12 ',
      runDate: null,
      status: 'Failed',
    };
    api.evalPage.mockResolvedValue({ rows: [evalRow], total: 1 });
    const wrapper = mountTab(EvalRunOpsTab);
    await flushPromises();

    expect(api.evalPage).toHaveBeenCalledWith({
      evalSetId: '12',
      pageNum: 1,
      pageSize: 10,
      status: 'Failed',
    });

    await wrapper.findComponent({ name: 'ActionButton' }).trigger('click');
    expect(drawer.api.setData).toHaveBeenCalledWith({ runId: '101' });
    expect(drawer.api.open).toHaveBeenCalled();
  });
});
