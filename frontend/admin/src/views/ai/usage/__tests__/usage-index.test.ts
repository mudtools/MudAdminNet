import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import UsagePage from '../index.vue';

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

const api = vi.hoisted(() => ({
  aiFeedbackList: vi.fn(),
  aiFeedbackOverview: vi.fn(),
  aiUsageOverview: vi.fn(),
}));
vi.mock('@/api/ai/usage', () => api);

const optionApi = vi.hoisted(() => ({
  aiAgentList: vi.fn(),
  aiModelList: vi.fn(),
}));
vi.mock('@/api/ai/agent', () => optionApi);
vi.mock('@/api/ai/model', () => optionApi);

const captured = vi.hoisted(() => ({
  options: null as any,
}));

vi.mock('@/components/vxe-table', () => ({
  withDefaultVxeGridOptions: (options: unknown) => {
    captured.options = options;
    return options;
  },
}));

vi.mock('vxe-table', async () => {
  const { VxeGridStub } =
    await import('../../../document/__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});

vi.mock('@/components', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Page: defineComponent({
      name: 'MockPage',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('main', slots.default?.()),
    }),
  };
});

vi.mock('../components/usage-detail-modal.vue', async () => {
  const { defineComponent } = await import('vue');
  return {
    default: defineComponent({
      name: 'UsageDetailModal',
      props: [
        'days',
        'deptId',
        'deptName',
        'dimension',
        'modelKey',
        'modelName',
        'open',
        'scene',
        'summary',
        'userId',
        'userName',
      ],
      emits: ['update:open'],
      setup: () => () => null,
    }),
  };
});

vi.mock('@antdv-next/icons', () => ({ ReloadOutlined: {} }));

// 字典链路依赖运行时网络；聚合维度标签由后端字典下发，这里按种子文案替身
const dictOptions = vi.hoisted(() => ({
  ai_usage_dimension: [
    { label: '按模型', value: 'model' },
    { label: '按用户', value: 'user' },
    { label: '按部门', value: 'dept' },
  ],
}));
vi.mock('@/utils/dict', () => {
  const find = (
    options: { label: string; value: string }[],
    value?: null | number | string,
  ) =>
    value === undefined || value === null
      ? undefined
      : options.find((item) => String(item.value) === String(value));
  return {
    getDictOptions: (name: string) =>
      (dictOptions as Record<string, { label: string; value: string }[]>)[
        name
      ] ?? [],
    findDictOption: find,
    dictLabel: (
      options: { label: string; value: string }[],
      value?: null | number | string,
    ) => find(options, value)?.label ?? String(value ?? ''),
  };
});

vi.mock('@mud/ui/adapter', async () => {
  const { h } = await import('vue');
  return {
    VbenCountToAnimator: {
      name: 'VbenCountToAnimator',
      props: ['decimals', 'duration', 'endVal', 'suffix'],
      setup(props: any) {
        return () =>
          h(
            'span',
            { class: 'animator' },
            `${Number(props.endVal).toFixed(props.decimals ?? 0)}${props.suffix ?? ''}`,
          );
      },
    },
  };
});

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => h('div', slots.default?.());
    },
  });
  return {
    Button: {
      name: 'Button',
      props: ['icon', 'loading', 'size', 'type'],
      emits: ['click'],
      setup(_: unknown, { emit, slots }: any) {
        return () =>
          h(
            'button',
            { onClick: (event: MouseEvent) => emit('click', event) },
            slots.default?.(),
          );
      },
    },
    Empty: {
      name: 'Empty',
      props: ['description', 'imageSize'],
      setup(props: any) {
        return () => h('div', { class: 'empty' }, props.description);
      },
    },
    Segmented: {
      name: 'Segmented',
      props: ['options', 'value'],
      emits: ['change', 'update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h(
            'div',
            { class: 'segmented' },
            (props.options ?? []).map((option: any) =>
              h(
                'button',
                {
                  'data-scope': option.value,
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
    },
    Alert: {
      name: 'Alert',
      props: ['message', 'type'],
      setup(props: any) {
        return () => h('div', { class: 'alert' }, props.message);
      },
    },
    DateRangePicker: passthrough('DateRangePicker', ['value', 'valueFormat']),
    Select: {
      name: 'Select',
      props: ['allowClear', 'options', 'placeholder', 'value'],
      emits: ['update:value', 'change'],
      setup(props: any, { emit }: any) {
        return () =>
          h(
            'div',
            { class: 'select' },
            (props.options ?? []).map((option: any) =>
              h(
                'button',
                {
                  'data-option': String(option.value),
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
    },
    Spin: passthrough('Spin', ['delay', 'size', 'spinning', 'styles']),
    Tag: {
      name: 'Tag',
      props: ['color'],
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'span',
            { class: 'tag', 'data-color': props.color },
            slots.default?.(),
          );
      },
    },
  };
});

const overview = {
  avgDurationMs: 6761,
  days: 7,
  degradedCalls: 0,
  failures: 1,
  inputTokens: 3_306_499,
  items: [
    {
      avgDurationMs: 6761,
      calls: 12,
      failures: 1,
      inputTokens: 3_306_499,
      modelKey: 'm1',
      modelName: 'm1-pro',
      outputTokens: 702_595,
      scene: 'chat',
    },
  ],
  outputTokens: 702_595,
  successRate: 0.9167,
  totalCalls: 12,
};

const feedbackOverview = {
  days: 7,
  goodCount: 8,
  badCount: 2,
  likeRate: 0.8,
  ratedCount: 10,
  feedbackRate: 0.5,
  totalAssistantTurns: 20,
};

const feedbackRows = [
  {
    agentId: 1,
    agentName: '客服助手',
    citationCount: 2,
    comment: '回答有误',
    contentSnippet: '摘要内容',
    degradedFrom: null,
    feedbackTime: '2026-12-21T10:00:00Z',
    modelKey: 'm1',
    modelName: 'm1-pro',
    rating: 'bad',
    reasonTags: ['incorrect'],
    seq: 3,
    sessionId: 's1',
    userId: '42',
    userName: '张三',
  },
];

beforeEach(() => {
  vi.clearAllMocks();
  captured.options = null;
  api.aiUsageOverview.mockResolvedValue(overview);
  api.aiFeedbackOverview.mockResolvedValue(feedbackOverview);
  api.aiFeedbackList.mockResolvedValue({ rows: feedbackRows, total: 1 });
  optionApi.aiModelList.mockResolvedValue({
    rows: [{ displayName: '模型一', modelKey: 'm1' }],
    total: 1,
  });
  optionApi.aiAgentList.mockResolvedValue({
    rows: [{ id: 1, name: '客服助手' }],
    total: 1,
  });
});

function mountPage() {
  return mount(UsagePage);
}

describe('AI 用量分析页', () => {
  it('汇总区渲染标题与提示，Token 和耗时紧凑换算并保留精确值悬浮提示', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(captured.options.toolbarConfig).toEqual({
      slots: { buttons: 'toolbar-left' },
    });
    expect(captured.options.rowClassName).toBe('hover:cursor-pointer');
    // 列标题与维度切换项都必须经 t() 翻译，页面不得渲染裸 i18n key
    expect(captured.options.columns.map((column: any) => column.title)).toEqual(
      [
        '序号',
        '模型',
        '场景',
        '调用',
        '失败',
        '成功率',
        'Token（入 / 出）',
        '平均耗时',
        '操作',
      ],
    );
    expect(
      wrapper
        .find('.grid-toolbar')
        .findAll('.segmented button')
        .map((node) => node.text()),
    ).toEqual(['按模型', '按用户', '按部门']);
    const toolbar = wrapper.find('.grid-toolbar');
    expect(toolbar.text()).toContain('按模型与场景汇总');
    expect(toolbar.text()).toContain('点击汇总行');

    const tokenCard = wrapper
      .findAll('.card-box')
      .find((node) => node.text().includes('Token'));
    expect(tokenCard?.text()).toContain('3.31M / 702.6K');
    const tokenValue = tokenCard?.find('[title="3,306,499 / 702,595"]');
    expect(tokenValue?.exists()).toBe(true);
    expect(tokenValue?.text()).toContain('3.31M / 702.6K');

    const durationCard = wrapper
      .findAll('.card-box')
      .find((node) => node.text().includes('平均耗时'));
    expect(durationCard?.text()).toContain('6.8 s');
    expect(durationCard?.find('[title="6,761 ms"]').exists()).toBe(true);

    const row = wrapper.find('.row');
    expect(row.text()).toContain('3.31M');
    expect(row.text()).toContain('702.6K');
    expect(row.find('[title="3,306,499"]').exists()).toBe(true);
    expect(row.find('[title="702,595"]').exists()).toBe(true);
    expect(row.find('[title="6,761 ms"]').exists()).toBe(true);
  });

  it('点击明细按钮或汇总行打开明细弹窗并冻结当前统计窗口', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(api.aiUsageOverview).toHaveBeenLastCalledWith({
      days: 7,
      dimension: 'model',
    });

    const modal = wrapper.findComponent({ name: 'UsageDetailModal' });
    expect(modal.props('open')).toBe(false);

    await wrapper.find('.segmented button[data-scope="30"]').trigger('click');
    await flushPromises();
    expect(api.aiUsageOverview).toHaveBeenLastCalledWith({
      days: 30,
      dimension: 'model',
    });

    await wrapper.find('.row').trigger('click');
    await flushPromises();
    expect(modal.props('open')).toBe(true);
    expect(modal.props('days')).toBe(30);
    expect(modal.props('dimension')).toBe('model');
    expect(modal.props('modelKey')).toBe('m1');
    expect(modal.props('modelName')).toBe('m1-pro');
    expect(modal.props('scene')).toBe('chat');
    expect(modal.props('summary')).toMatchObject({ calls: 12, failures: 1 });

    modal.vm.$emit('update:open', false);
    await flushPromises();
    expect(modal.props('open')).toBe(false);

    const detailButton = wrapper
      .find('.row')
      .findAll('button')
      .find((node) => node.text().includes('明细'));
    await detailButton?.trigger('click');
    await flushPromises();
    expect(modal.props('open')).toBe(true);
  });

  it('切换聚合维度后首列改为目标列，并携带维度重新拉取总览', async () => {
    api.aiUsageOverview.mockResolvedValue({
      ...overview,
      items: [
        {
          avgDurationMs: 6761,
          calls: 12,
          deptId: '30',
          deptName: '研发部',
          dimension: 'dept',
          failures: 1,
          inputTokens: 3_306_499,
          outputTokens: 702_595,
          scene: 'chat',
        },
      ],
    });
    const wrapper = mountPage();
    await flushPromises();

    await wrapper.find('.segmented button[data-scope="dept"]').trigger('click');
    await flushPromises();

    expect(api.aiUsageOverview).toHaveBeenLastCalledWith({
      days: 7,
      dimension: 'dept',
    });
    expect(captured.options.columns[1]).toMatchObject({
      field: 'deptId',
      slots: { default: 'target' },
    });
    expect(wrapper.text()).toContain('按部门与场景汇总');

    await wrapper.find('.row').trigger('click');
    await flushPromises();
    const modal = wrapper.findComponent({ name: 'UsageDetailModal' });
    expect(modal.props('dimension')).toBe('dept');
    expect(modal.props('deptId')).toBe('30');
    expect(modal.props('deptName')).toBe('研发部');
  });

  it('切换到回答反馈页签后渲染指标卡与明细，窗口变化同步刷新反馈口径', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(
      wrapper.findComponent({ name: 'AiUsageFeedbackPanel' }).exists(),
    ).toBe(false);

    await wrapper
      .find('.segmented button[data-scope="feedback"]')
      .trigger('click');
    await flushPromises();

    const panel = wrapper.findComponent({ name: 'AiUsageFeedbackPanel' });
    expect(panel.exists()).toBe(true);
    expect(panel.props('days')).toBe(7);
    expect(api.aiFeedbackOverview).toHaveBeenLastCalledWith(7);
    expect(api.aiFeedbackList).toHaveBeenCalledWith(
      expect.objectContaining({ days: 7, pageNum: 1 }),
    );

    // 六张指标卡：总数/已评价/好评/差评/好评率/覆盖率
    const labels = panel
      .findAllComponents({ name: 'AiUsageMetricCard' })
      .map((card) => card.props('label'));
    expect(labels).toEqual([
      '助手回答总数',
      '已评价',
      '好评数',
      '差评数',
      '好评率',
      '反馈覆盖率',
    ]);
    expect(panel.text()).toContain('80.0%');
    expect(panel.text()).toContain('50.0%');

    // 明细行携带 rowKey 映射，避免反馈记录无唯一 id 时复选异常
    expect(panel.find('.row').text()).toContain('张三');
    expect(panel.find('.row').text()).toContain('客服助手');

    await wrapper.find('.segmented button[data-scope="30"]').trigger('click');
    await flushPromises();
    // 用量总览只请求一次，反馈指标与明细跟随页签窗口重查
    expect(api.aiUsageOverview).toHaveBeenCalledTimes(1);
    expect(api.aiFeedbackOverview).toHaveBeenLastCalledWith(30);
    expect(api.aiFeedbackList).toHaveBeenLastCalledWith(
      expect.objectContaining({ days: 30 }),
    );
    expect(panel.props('days')).toBe(30);
  });

  it('反馈页签点击刷新只重载面板明细，不重复拉取用量总览', async () => {
    const wrapper = mountPage();
    await flushPromises();
    await wrapper
      .find('.segmented button[data-scope="feedback"]')
      .trigger('click');
    await flushPromises();
    expect(api.aiUsageOverview).toHaveBeenCalledTimes(1);

    const refreshButton = wrapper
      .findAll('button')
      .find((node) => node.text().includes('刷新'));
    expect(refreshButton).toBeDefined();
    await must(refreshButton).trigger('click');
    await flushPromises();
    expect(api.aiUsageOverview).toHaveBeenCalledTimes(1);
    expect(api.aiFeedbackList).toHaveBeenLastCalledWith(
      expect.objectContaining({ days: 7 }),
    );
  });
});
