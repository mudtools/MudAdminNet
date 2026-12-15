import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import ToolPage from '../index.vue';

const api = vi.hoisted(() => ({ getAiToolList: vi.fn() }));

const modals = vi.hoisted(() => ({
  instances: [] as any[],
}));

vi.mock('@/api/ai/tool', () => api);

vi.mock('@/components/vxe-table', () => ({
  withDefaultVxeGridOptions: (options: any) => options,
}));

vi.mock('../tool-search.vue', async () => {
  const { defineComponent, h: render } = await import('vue');
  return {
    default: defineComponent({
      name: 'ToolSearchForm',
      emits: ['reset', 'submit'],
      setup(_: unknown, { expose, slots }: any) {
        expose({
          getValues: () => ({}),
          resetFields: () => {},
        });
        return () => render('div', { class: 'search-form' }, slots.toolbar?.());
      },
    }),
  };
});

vi.mock('vxe-table', async () => {
  const { VxeGridStub } =
    await import('../../../document/__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});

vi.mock('@mud/ui/icons', () => ({
  IconifyIcon: {
    setup: () => () => h('span', { class: 'tool-icon' }),
  },
}));

vi.mock('@/components', async () => {
  const { createVbenModalStub } =
    await import('../../../document/__tests__/vben-modal-stub');
  return {
    Page: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('main', slots.default?.()),
    },
    useVbenModal: createVbenModalStub(modals.instances),
  };
});

vi.mock('antdv-next', async () => {
  const { h: render } = await import('vue');
  const Button = {
    props: ['disabled', 'icon', 'type'],
    emits: ['click'],
    setup(props: any, { emit, slots }: any) {
      return () =>
        render(
          'button',
          { disabled: props.disabled, onClick: () => emit('click') },
          slots.default?.(),
        );
    },
  };
  return {
    Button,
    Card: {
      props: ['size', 'styles'],
      setup:
        (props: any, { slots }: any) =>
        () =>
          render(
            'div',
            { class: props.styles ? 'tool-card' : 'toolbar-card' },
            slots.default?.(),
          ),
    },
    Segmented: {
      props: ['value', 'options'],
      emits: ['update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          render(
            'div',
            { class: 'segmented' },
            (props.options ?? []).map((option: any) =>
              render(
                'button',
                {
                  'data-view': option.value,
                  onClick: () => emit('update:value', option.value),
                },
                option.label,
              ),
            ),
          );
      },
    },
    Spin: {
      props: ['delay', 'size', 'spinning', 'styles'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', slots.default?.()),
    },
    Tag: {
      props: ['color'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('em', slots.default?.()),
    },
    Space: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', { class: 'space' }, slots.default?.()),
    },
  };
});

const roles = [{ id: '2', name: '运营角色' }];

const toolItems = [
  {
    name: 'get_current_user',
    displayName: '当前用户信息',
    description: '获取当前登录用户信息（用户id、用户名、昵称、部门id）',
    source: '内置',
    toolKey: 'builtin:get_current_user',
    requiresGrant: false,
    roleIds: [],
  },
  {
    name: 'search_documents',
    displayName: '文档检索',
    description: '在系统文档库中检索当前用户有权查看的文档',
    source: '业务',
    toolKey: 'business:search_documents',
    requiresGrant: true,
    roleIds: ['2'],
  },
  {
    name: 'weather_query',
    displayName: 'weather_query',
    description: '外部天气查询',
    source: 'MCP',
    toolKey: 'mcp:1:weather_query',
    requiresGrant: true,
    roleIds: [],
  },
];

beforeEach(() => {
  vi.clearAllMocks();
  modals.instances.length = 0;
  api.getAiToolList.mockResolvedValue({ items: toolItems, roles });
});

/** action-button 与 v-access 在真实应用里是全局注册，测试用等价桩替身 */
const ActionButton = {
  props: ['disabled'],
  emits: ['click'],
  setup(props: any, { emit, slots }: any) {
    return () =>
      h(
        'button',
        {
          class: 'action-button',
          disabled: props.disabled,
          onClick: () => emit('click'),
        },
        slots.default?.(),
      );
  },
};

function mountPage() {
  return mount(ToolPage, {
    global: {
      directives: { access: {} },
      stubs: { 'action-button': ActionButton },
    },
  });
}

describe('AI 工具授权页', () => {
  it('默认卡片视图展示工具名称、标识与各自的可见范围', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(api.getAiToolList).toHaveBeenCalledTimes(1);
    const cards = wrapper.findAll('.tool-card');
    expect(cards).toHaveLength(3);

    expect(cards[0]?.text()).toContain('当前用户信息');
    expect(cards[0]?.text()).toContain('get_current_user');
    expect(cards[0]?.text()).toContain('所有登录用户');

    expect(cards[1]?.text()).toContain('文档检索');
    expect(cards[1]?.text()).toContain('search_documents');
    expect(cards[1]?.text()).toContain('运营角色');

    expect(cards[2]?.text()).toContain('仅超级管理员');
    // 外部 MCP 工具没有中文名：名称与标识相同，卡片只展示一次
    expect(cards[2]?.text().match(/weather_query/g)).toHaveLength(1);
  });

  it('内置工具禁用授权入口，业务工具可配置授权', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const cards = wrapper.findAll('.tool-card');
    expect(
      cards[0]?.find('.action-button').attributes('disabled'),
    ).toBeDefined();
    expect(
      cards[1]?.find('.action-button').attributes('disabled'),
    ).toBeUndefined();
  });

  it('配置授权携带工具名称、标识与授权键打开弹窗', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await wrapper
      .findAll('.tool-card')[1]
      ?.find('.action-button')
      ?.trigger('click');

    const modal = modals.instances[0];
    expect(modal?.api.setData).toHaveBeenCalledWith({
      displayName: '文档检索',
      name: 'search_documents',
      roleIds: ['2'],
      roles,
      toolKey: 'business:search_documents',
    });
    expect(modal?.api.open).toHaveBeenCalledTimes(1);
  });

  it('按关键字、来源与是否需要授权筛选工具', async () => {
    const wrapper = mountPage();
    await flushPromises();
    const searchForm = wrapper.findComponent({ name: 'ToolSearchForm' });

    searchForm.vm.$emit('submit', { keyword: '文档' });
    await flushPromises();
    expect(wrapper.findAll('.tool-card').map((card) => card.text())).toEqual([
      expect.stringContaining('文档检索'),
    ]);

    searchForm.vm.$emit('submit', { source: 'mcp' });
    await flushPromises();
    expect(wrapper.findAll('.tool-card').map((card) => card.text())).toEqual([
      expect.stringContaining('weather_query'),
    ]);

    searchForm.vm.$emit('submit', { requiresGrant: 'true' });
    await flushPromises();
    expect(wrapper.findAll('.tool-card')).toHaveLength(2);

    searchForm.vm.$emit('reset');
    await flushPromises();
    expect(wrapper.findAll('.tool-card')).toHaveLength(3);
  });

  it('切换到表格视图后按工具名称与工具标识两列渲染', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await wrapper.find('button[data-view="table"]').trigger('click');
    await flushPromises();

    expect(wrapper.findAll('.tool-card')).toHaveLength(0);
    const rows = wrapper.findAll('.row');
    expect(rows).toHaveLength(3);

    expect(rows[0]?.text()).toContain('当前用户信息');
    expect(rows[0]?.text()).toContain('get_current_user');
    expect(rows[1]?.text()).toContain('文档检索');
    expect(rows[1]?.text()).toContain('search_documents');
    expect(rows[1]?.text()).toContain('运营角色');
  });
});
