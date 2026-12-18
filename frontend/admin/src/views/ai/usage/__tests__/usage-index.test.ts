import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import UsagePage from '../index.vue';

const api = vi.hoisted(() => ({ aiUsageOverview: vi.fn() }));
vi.mock('@/api/ai/usage', () => api);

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

beforeEach(() => {
  vi.clearAllMocks();
  captured.options = null;
  api.aiUsageOverview.mockResolvedValue(overview);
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
});
