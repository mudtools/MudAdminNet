import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import FeedbackPanel from '../components/feedback-panel.vue';

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

/** 按下标取列表项，越界即抛错（等价于非空断言的可失败版本） */
function at<T>(list: readonly T[], index: number): T {
  return must(list.at(index));
}

const api = vi.hoisted(() => ({
  aiFeedbackList: vi.fn(),
  aiFeedbackOverview: vi.fn(),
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
  const dayjs = (await import('dayjs')).default;
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => h('div', slots.default?.());
    },
  });
  return {
    Alert: {
      name: 'Alert',
      props: ['message', 'type'],
      setup(props: any) {
        return () => h('div', { class: 'alert' }, props.message);
      },
    },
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
    DateRangePicker: {
      name: 'DateRangePicker',
      props: ['value', 'valueFormat'],
      emits: ['update:value'],
      setup(_: unknown, { emit }: any) {
        return () =>
          h('div', { class: 'date-range' }, [
            h(
              'button',
              {
                'data-range': 'week',
                onClick: () =>
                  emit('update:value', [
                    dayjs('2026-12-15'),
                    dayjs('2026-12-21'),
                  ]),
              },
              '区间',
            ),
            h(
              'button',
              {
                'data-range': 'none',
                onClick: () => emit('update:value', null),
              },
              '清空',
            ),
          ]);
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
  days: 7,
  goodCount: 8,
  badCount: 2,
  likeRate: 0.8,
  ratedCount: 10,
  feedbackRate: 0.5,
  totalAssistantTurns: 20,
};

const rows = [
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

function mountPanel(days = 7) {
  return mount(FeedbackPanel, { props: { days } });
}

function lastListCall() {
  return api.aiFeedbackList.mock.calls.at(-1)?.[0] as Record<string, unknown>;
}

describe('AI 用量 · 回答反馈面板', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    captured.options = null;
    api.aiFeedbackOverview.mockResolvedValue(overview);
    api.aiFeedbackList.mockResolvedValue({ rows, total: 1 });
    optionApi.aiModelList.mockResolvedValue({
      rows: [{ displayName: '模型一', modelKey: 'm1' }],
      total: 1,
    });
    optionApi.aiAgentList.mockResolvedValue({
      rows: [{ id: 1, name: '客服助手' }],
      total: 1,
    });
  });

  it('渲染六张指标卡并按窗口请求指标与明细', async () => {
    const wrapper = mountPanel();
    await flushPromises();

    const cards = wrapper.findAllComponents({ name: 'AiUsageMetricCard' });
    expect(cards.map((card) => card.props('label'))).toEqual([
      '助手回答总数',
      '已评价',
      '好评数',
      '差评数',
      '好评率',
      '反馈覆盖率',
    ]);
    expect(cards.map((card) => card.props('value'))).toEqual([
      20, 10, 8, 2, 80, 50,
    ]);

    expect(api.aiFeedbackOverview).toHaveBeenLastCalledWith(7);
    expect(lastListCall()).toMatchObject({
      days: 7,
      pageNum: 1,
    });
    expect(wrapper.find('.row').text()).toContain('张三');
    expect(wrapper.find('.row').text()).toContain('差评');
    expect(wrapper.find('.row').text()).toContain('内容错误');
  });

  it('比率为空时指标卡显示占位符而非 0%', async () => {
    api.aiFeedbackOverview.mockResolvedValue({
      ...overview,
      likeRate: null,
      feedbackRate: null,
    });
    const wrapper = mountPanel();
    await flushPromises();

    const cards = wrapper.findAllComponents({ name: 'AiUsageMetricCard' });
    expect(cards.at(-2)?.props('value')).toBe('—');
    expect(cards.at(-1)?.props('value')).toBe('—');
    expect(wrapper.text()).toContain('—');
  });

  it('明细分页固定每页 20 条，行键由会话与轮次组成', async () => {
    const wrapper = mountPanel();
    await flushPromises();

    expect(captured.options.pagerConfig.pageSize).toBe(20);
    expect(captured.options.proxyConfig.autoLoad).toBe(false);

    const grid = wrapper.findComponent({ name: 'VxeGrid' });
    expect((grid.vm as any).getData()[0].rowKey).toBe('s1:3');

    const titles = (captured.options.columns as { title: string }[]).map(
      (column) => column.title,
    );
    expect(titles).toEqual([
      '序号',
      '时间',
      '用户',
      '模型',
      '智能体',
      '评级',
      '原因标签',
      '备注',
      '回答摘要',
      '引用数量',
    ]);
  });

  it('筛选条件在点击查询后透传，时间区间优先于页签窗口', async () => {
    const wrapper = mountPanel();
    await flushPromises();

    await wrapper.find('.segmented button[data-scope="bad"]').trigger('click');
    await at(wrapper.findAll('.select'), 0)
      .find('button[data-option="m1"]')
      .trigger('click');
    await at(wrapper.findAll('.select'), 2)
      .find('button[data-option="incorrect"]')
      .trigger('click');
    await wrapper.find('[data-range="week"]').trigger('click');

    const queryButton = wrapper
      .findAll('button')
      .find((node) => node.text().includes('查询'));
    await must(queryButton).trigger('click');
    await flushPromises();

    expect(lastListCall()).toMatchObject({
      agentId: undefined,
      days: 7,
      modelKey: 'm1',
      pageNum: 1,
      rating: 'bad',
      reasonTag: 'incorrect',
    });
    // toDayRangeParam 生成半开区间：起=当日 00:00，止=次日 00:00（本地时区转 ISO）
    const dayjs = (await import('dayjs')).default;
    expect(lastListCall().beginTime).toBe(
      dayjs('2026-12-15').startOf('day').toISOString(),
    );
    expect(lastListCall().endTime).toBe(
      dayjs('2026-12-22').startOf('day').toISOString(),
    );
  });

  it('重置清空全部筛选并回到默认口径', async () => {
    const wrapper = mountPanel();
    await flushPromises();

    await wrapper.find('.segmented button[data-scope="good"]').trigger('click');
    await wrapper.find('[data-range="week"]').trigger('click');
    const resetButton = wrapper
      .findAll('button')
      .find((node) => node.text().includes('重置'));
    await must(resetButton).trigger('click');
    await flushPromises();

    expect(lastListCall()).toMatchObject({
      days: 7,
      pageNum: 1,
    });
    expect(lastListCall().beginTime).toBeUndefined();
    expect(lastListCall().endTime).toBeUndefined();
    expect(lastListCall().rating).toBeUndefined();
  });

  it('无数据时渲染空态文案', async () => {
    api.aiFeedbackList.mockResolvedValue({ rows: [], total: 0 });
    const wrapper = mountPanel();
    await flushPromises();

    expect(wrapper.find('.empty').exists()).toBe(true);
    expect(wrapper.find('.empty').text()).toContain(
      '所选窗口内没有已评价的回答',
    );
    expect(wrapper.find('.row').exists()).toBe(false);
  });

  it('列表或指标失败时展示错误提示且不白屏', async () => {
    api.aiFeedbackOverview.mockRejectedValue(new Error('指标服务异常'));
    api.aiFeedbackList.mockRejectedValue(new Error('列表服务异常'));
    const wrapper = mountPanel();
    await flushPromises();

    const alerts = wrapper.findAll('.alert').map((node) => node.text());
    expect(alerts).toContain('指标服务异常');
    expect(alerts).toContain('列表服务异常');
    // 失败态仍保留指标卡与空态容器
    expect(
      wrapper.findAllComponents({ name: 'AiUsageMetricCard' }),
    ).toHaveLength(6);
    expect(wrapper.find('.empty').exists()).toBe(true);
  });

  it('窗口切换后按新窗口重查指标与明细', async () => {
    const wrapper = mountPanel();
    await flushPromises();

    await wrapper.setProps({ days: 90 });
    await flushPromises();

    expect(api.aiFeedbackOverview).toHaveBeenLastCalledWith(90);
    expect(lastListCall()).toMatchObject({ days: 90, pageNum: 1 });
  });
});
