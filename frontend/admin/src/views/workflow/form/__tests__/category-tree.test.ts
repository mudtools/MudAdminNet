import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import CategoryTree from '../category-tree.vue';

const api = vi.hoisted(() => ({
  flowFormCategoryAdd: vi.fn(),
  flowFormCategoryRemove: vi.fn(),
  flowFormCategoryTree: vi.fn(),
  flowFormCategoryUpdate: vi.fn(),
}));

const i18n = vi.hoisted(() => {
  const messages: Record<string, string> = {
    'pages.common.search': '搜索',
    'pages.workflow.category.noMatch': '无匹配分类',
  };
  return { $t: (key: string) => messages[key] ?? key };
});

vi.mock('@/api/workflow/form', () => ({
  flowFormCategoryAdd: api.flowFormCategoryAdd,
  flowFormCategoryRemove: api.flowFormCategoryRemove,
  flowFormCategoryTree: api.flowFormCategoryTree,
  flowFormCategoryUpdate: api.flowFormCategoryUpdate,
}));
vi.mock('@antdv-next/icons', () => ({
  AppstoreOutlined: { name: 'AppstoreOutlined', template: '<span />' },
  FileTextOutlined: { name: 'FileTextOutlined', template: '<span />' },
  FolderOutlined: { name: 'FolderOutlined', template: '<span />' },
}));
vi.mock('antdv-next', async () => {
  const { h: render } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => render('div', slots.default?.());
    },
  });
  return {
    Form: passthrough('AntForm'),
    FormItem: passthrough('AntFormItem'),
    Input: {
      name: 'AntInput',
      props: ['placeholder', 'value'],
      emits: ['update:value'],
      setup: () => () => render('input'),
    },
    InputNumber: passthrough('AntInputNumber'),
    message: { success: vi.fn(), warning: vi.fn() },
    Modal: {
      name: 'AntModal',
      props: ['open'],
      setup: () => () => null,
    },
    Skeleton: passthrough('AntSkeleton'),
    Tree: {
      name: 'AntTree',
      props: ['expandedKeys', 'selectedKeys', 'treeData'],
      setup(props: any, { slots }: any) {
        const renderNodes = (nodes: any[]): any =>
          nodes.map((node) =>
            render('div', { class: 'tree-node' }, [
              slots.titleRender?.(node),
              node.children?.length ? renderNodes(node.children) : null,
            ]),
          );
        return () => render('div', renderNodes(props.treeData ?? []));
      },
    },
    TreeSelect: passthrough('AntTreeSelect'),
  };
});

const categories = [
  { children: [], id: '1', label: 'test', parentId: '0', weight: 1 },
  {
    children: [
      { children: [], id: '3', label: '子表单', parentId: '2', weight: 1 },
    ],
    id: '2',
    label: 'fadas',
    parentId: '0',
    weight: 2,
  },
];

beforeEach(() => {
  vi.clearAllMocks();
  api.flowFormCategoryTree.mockResolvedValue(categories);
});

async function mountTree() {
  const wrapper = mount(CategoryTree, {
    global: {
      directives: { access: () => {} },
      mocks: { $t: i18n.$t },
      stubs: { AButton: true },
    },
  });
  await flushPromises();
  return wrapper;
}

describe('表单分类树图标与搜索', () => {
  it('渲染全部表单根节点，并按层级展示文件夹/文件图标', async () => {
    const wrapper = await mountTree();

    expect(wrapper.text()).toContain('全部表单');
    expect(wrapper.text()).toContain('test');
    expect(wrapper.text()).toContain('fadas');

    expect(wrapper.findComponent({ name: 'AppstoreOutlined' }).exists()).toBe(
      true,
    );
    // fadas 有子节点 → 文件夹；test 与子表单为叶子 → 文件
    expect(wrapper.findComponent({ name: 'FolderOutlined' }).exists()).toBe(
      true,
    );
    expect(wrapper.findAllComponents({ name: 'FileTextOutlined' }).length).toBe(
      2,
    );
  });

  it('搜索关键字过滤树，命中节点保留完整子树', async () => {
    const wrapper = await mountTree();

    wrapper.findComponent({ name: 'AntInput' }).vm.$emit('update:value', 'fad');
    await flushPromises();

    const nodes = wrapper
      .findComponent({ name: 'AntTree' })
      .props('treeData') as any[];
    // 虚拟根仍保留，其下只剩命中的 fadas，且命中节点保留自己的子树
    expect(nodes).toHaveLength(1);
    expect(nodes[0].children).toHaveLength(1);
    expect(nodes[0].children[0].label).toBe('fadas');
    expect(nodes[0].children[0].children[0].label).toBe('子表单');
    expect(wrapper.text()).not.toContain('test');
  });

  it('搜索无命中时隐藏树并展示空态', async () => {
    const wrapper = await mountTree();

    wrapper.findComponent({ name: 'AntInput' }).vm.$emit('update:value', 'zzz');
    await flushPromises();

    expect(wrapper.findComponent({ name: 'AntTree' }).exists()).toBe(false);
    expect(wrapper.text()).toContain('无匹配分类');
  });

  it('分类加载失败时提示错误并结束骨架屏', async () => {
    const error = vi.fn();
    (window as unknown as { message: unknown }).message = { error };
    api.flowFormCategoryTree.mockRejectedValueOnce(new Error('分类加载异常'));

    const wrapper = await mountTree();

    expect(error).toHaveBeenCalledWith('分类加载异常');
    expect(wrapper.text()).toContain('全部表单');
    wrapper.unmount();
  });
});
