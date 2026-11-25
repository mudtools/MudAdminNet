import { flushPromises, mount } from '@vue/test-utils';

import { Table } from 'antdv-next';
import { describe, expect, it, vi } from 'vitest';

import HandlerSelectModal from '../handler-select-modal.vue';

// 弹窗外壳依赖全局弹出层上下文，这里只保留「打开后渲染内容 + 触发 onOpened」的最小语义
vi.mock('@/components', async () => {
  const { defineComponent, h, onMounted } = await import('vue');
  return {
    useVbenModal: (options: any) => {
      const api = {
        close: vi.fn(),
        getData: () => ({}),
      };
      const BasicModal = defineComponent({
        name: 'BasicModalStub',
        setup(_, { slots }) {
          onMounted(() => {
            void options.onOpened?.();
          });
          return () => h('div', slots.default?.());
        },
      });
      return [BasicModal, api];
    },
  };
});

vi.mock('@/api/workflow/designer', () => ({
  handlerType: vi.fn(async () => [
    '用户',
    '角色',
    '部门',
    '岗位',
    'SpEL表达式',
  ]),
  handlerResult: vi.fn(async () => ({
    handlerAuths: {
      rows: [
        {
          storageId: 'user:1',
          handlerName: '系统管理员',
          handlerCode: 'admin',
          groupName: '研发部门',
          createTime: '2026-11-24T04:18:28Z',
        },
      ],
      total: 1,
    },
    treeSelections: [
      {
        id: '100',
        name: '研发部门',
        children: [{ id: '101', name: '前端组', children: [] }],
      },
      { id: '200', name: '市场部门', children: [] },
    ],
  })),
}));

async function mountOpened() {
  const wrapper = mount(HandlerSelectModal, { attachTo: document.body });
  await flushPromises();
  await flushPromises();
  return wrapper;
}

describe('handlerSelectModal', () => {
  it('左侧部门树渲染出后端下发的节点', async () => {
    const wrapper = await mountOpened();

    expect(wrapper.find('.ant-tree').exists()).toBe(true);
    expect(wrapper.text()).toContain('研发部门');
    expect(wrapper.text()).toContain('市场部门');

    wrapper.unmount();
  });

  it('每个类型页签都渲染出图标', async () => {
    const wrapper = await mountOpened();

    const tabNodes = wrapper.findAll('.ant-tabs-tab');
    expect(tabNodes.length).toBeGreaterThanOrEqual(5);
    for (const node of tabNodes) {
      expect(node.find('.ant-tabs-tab-icon svg').exists()).toBe(true);
    }

    wrapper.unmount();
  });

  it('表格滚动高度交给容器自适应，而不是写死像素', async () => {
    const wrapper = await mountOpened();

    const table = wrapper.findComponent(Table);
    expect(table.exists()).toBe(true);
    expect(table.props('scroll')).toEqual({ y: '100%' });

    wrapper.unmount();
  });
});
