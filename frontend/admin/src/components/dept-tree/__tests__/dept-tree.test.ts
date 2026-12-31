import type { DeptTree } from '@/api/system/user/model';

import type { VNode } from 'vue';

import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import DeptTreeComponent from '../dept-tree.vue';

const harness = vi.hoisted(() => ({
  getDeptTree: vi.fn(),
}));

vi.mock('@/api/system/user', () => ({
  getDeptTree: harness.getDeptTree,
}));

vi.mock('@antdv-next/icons', () => {
  const icon = { name: 'Icon', setup: () => () => null };
  return {
    ApartmentOutlined: icon,
    SyncOutlined: icon,
    TeamOutlined: icon,
  };
});

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');

  const renderTreeNodes = (
    nodes: any[],
    slots: any,
    fieldNames: any,
  ): VNode[] =>
    nodes.map((node) =>
      h('div', { class: 'tree-node', 'data-id': String(node.id) }, [
        slots.titleRender
          ? slots.titleRender({
              children: node.children,
              label: node[fieldNames.title ?? 'label'],
            })
          : String(node[fieldNames.title ?? 'label']),
        node.children?.length
          ? h(
              'div',
              { class: 'tree-children' },
              renderTreeNodes(node.children, slots, fieldNames),
            )
          : null,
      ]),
    );

  return {
    Empty: {
      name: 'EmptyMock',
      props: ['description'],
      setup(props: any) {
        return () => h('div', { class: 'empty-desc' }, props.description);
      },
    },
    Input: {
      name: 'InputMock',
      props: ['value', 'placeholder'],
      emits: ['update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h('input', {
            placeholder: props.placeholder,
            value: props.value,
            onInput: (event: Event) =>
              emit('update:value', (event.target as HTMLInputElement).value),
          });
      },
    },
    Skeleton: {
      name: 'SkeletonMock',
      props: ['active', 'loading', 'paragraph'],
      setup(props: any, { slots }: any) {
        return () =>
          props.loading
            ? h('div', { class: 'skeleton' })
            : h('div', { class: 'skeleton-content' }, slots.default?.());
      },
    },
    SpaceCompact: {
      name: 'SpaceCompactMock',
      setup(_: unknown, { slots }: any) {
        return () => h('div', { class: 'space-compact' }, slots.default?.());
      },
    },
    Tree: {
      name: 'TreeMock',
      props: [
        'checkStrictly',
        'expandedKeys',
        'fieldNames',
        'selectedKeys',
        'treeData',
      ],
      emits: ['select', 'update:selectedKeys'],
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'div',
            { class: 'tree' },
            renderTreeNodes(
              props.treeData ?? [],
              slots,
              props.fieldNames ?? {},
            ),
          );
      },
    },
  };
});

const dept = (
  id: number,
  label: string,
  children: DeptTree[] = [],
): DeptTree => ({
  children,
  id,
  key: String(id),
  label,
  parentId: 0,
  weight: 0,
});

const sampleTree: DeptTree[] = [
  dept(1, '技术中心', [dept(11, '研发一部'), dept(12, '市场部')]),
  dept(2, '综合部'),
];

function mountTree(props: Record<string, unknown> = {}) {
  return mount(DeptTreeComponent, {
    global: {
      components: {
        'a-button': {
          emits: ['click'],
          template: '<button @click="$emit(\'click\')"><slot /></button>',
        },
      },
    },
    props: {
      selectDeptId: [],
      ...props,
    },
  });
}

describe('DeptTree', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    (window as any).message = { error: vi.fn() };
    harness.getDeptTree.mockResolvedValue(sampleTree);
  });

  it('加载后渲染部门树并上报字符串化选中值', async () => {
    const wrapper = mountTree();
    await flushPromises();
    expect(wrapper.find('.skeleton').exists()).toBe(false);
    expect(wrapper.findAll('.tree-node')).toHaveLength(4);

    wrapper.findComponent({ name: 'TreeMock' }).vm.$emit('select', [1, '12']);
    expect(wrapper.emitted('select')?.at(-1)).toEqual([['1', '12']]);
  });

  it('搜索保留命中节点的祖先链并高亮匹配文案', async () => {
    const wrapper = mountTree();
    await flushPromises();
    await wrapper.find('input').setValue('研发');

    const ids = wrapper
      .findAll('.tree-node')
      .map((node) => node.attributes('data-id'));
    expect(ids).toEqual(['1', '11']);
    expect(wrapper.find('.tree').text()).toContain('研发');
  });

  it('加载失败给出提示并回落空态', async () => {
    harness.getDeptTree.mockRejectedValueOnce(new Error('boom'));
    const consoleError = vi
      .spyOn(console, 'error')
      .mockImplementation(() => undefined);
    const wrapper = mountTree();
    await flushPromises();
    expect((window as any).message.error).toHaveBeenCalledTimes(1);
    expect(wrapper.find('.empty-desc').exists()).toBe(true);
    consoleError.mockRestore();
  });

  it('刷新并发时只采纳最新响应', async () => {
    const resolvers: Array<(value: DeptTree[]) => void> = [];
    harness.getDeptTree.mockResolvedValueOnce(sampleTree);
    harness.getDeptTree.mockImplementation(
      () =>
        new Promise<DeptTree[]>((resolve) => {
          resolvers.push(resolve);
        }),
    );
    const wrapper = mountTree();
    await flushPromises();

    const button = wrapper.find('button');
    void button.trigger('click');
    void button.trigger('click');
    await flushPromises();
    expect(resolvers).toHaveLength(2);

    resolvers[1]?.([dept(2, '后发')]);
    await flushPromises();
    resolvers[0]?.([dept(1, '先发旧数据')]);
    await flushPromises();

    expect(wrapper.find('.tree').text()).toContain('后发');
    expect(wrapper.find('.tree').text()).not.toContain('先发旧数据');
    expect(wrapper.emitted('reload')).toHaveLength(2);
  });
});
