import type { CategoryTreeAction } from './category-tree.types';

import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import CategoryTree from './category-tree.vue';

const api = vi.hoisted(() => ({
  categoryTree: vi.fn(),
}));

const i18n = vi.hoisted(() => {
  const messages: Record<string, string> = {
    'pages.common.search': '搜索',
    'pages.workflow.category.actions': '更多操作',
    'pages.workflow.category.createChild': '新增子分类',
    'pages.workflow.category.remove': '删除分类',
    'pages.workflow.category.rename': '重命名',
    'pages.workflow.category.startScope': '发起权限',
  };
  return {
    $t: (key: string) => messages[key] ?? key,
  };
});

vi.mock('@/api/workflow/category', () => ({
  categoryTree: api.categoryTree,
}));
vi.mock('@/locales', () => ({
  $t: i18n.$t,
}));
vi.mock('@antdv-next/icons', () => ({
  MoreOutlined: { template: '<span />' },
  SyncOutlined: { template: '<span />' },
}));
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string) => ({
    name,
    setup(_: unknown, { slots }: any) {
      return () => h('div', slots.default?.());
    },
  });
  return {
    Dropdown: {
      name: 'AntDropdown',
      props: ['menu', 'placement', 'trigger'],
      emits: ['menuClick'],
      setup(props: any, { slots }: any) {
        return () =>
          h('div', { class: 'dropdown' }, [
            slots.default?.(),
            h(
              'div',
              { class: 'dropdown-items' },
              (props.menu?.items ?? []).map((item: any) =>
                item.type === 'divider' ? 'divider' : item.label,
              ),
            ),
          ]);
      },
    },
    Input: passthrough('AntInput'),
    Skeleton: passthrough('AntSkeleton'),
    SpaceCompact: passthrough('AntSpaceCompact'),
    Tree: {
      name: 'AntTree',
      props: ['treeData'],
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'div',
            props.treeData.map((node: Record<string, any>) =>
              h('div', { class: 'tree-node' }, slots.titleRender?.(node)),
            ),
          );
      },
    },
  };
});

const treeData = [
  {
    children: [],
    id: '9007199254740993',
    key: '9007199254740993',
    label: '根分类',
    parentId: '0',
    weight: 1,
  },
];

const AButton = {
  emits: ['click'],
  props: ['icon', 'size', 'type'],
  setup(_: unknown, { attrs, emit }: any) {
    return () =>
      h('button', {
        'aria-label': attrs['aria-label'],
        onClick: (event: MouseEvent) => {
          event.stopPropagation();
          emit('click', event);
        },
      });
  },
};

beforeEach(() => {
  vi.clearAllMocks();
  api.categoryTree.mockResolvedValue(treeData);
});

async function mountTree(actions: CategoryTreeAction[] = []) {
  const wrapper = mount(CategoryTree, {
    props: { actions, selectCode: [] },
    global: {
      mocks: { $t: i18n.$t },
      stubs: { AButton },
    },
  });
  await flushPromises();
  return wrapper;
}

describe('流程分类树节点操作菜单', () => {
  it('actions 为空时不渲染「⋯」入口，避免空菜单', async () => {
    const wrapper = await mountTree();

    expect(wrapper.text()).toContain('根分类');
    expect(wrapper.findAllComponents({ name: 'AntDropdown' })).toHaveLength(0);
    expect(wrapper.text()).not.toContain('发起权限');
  });

  it('仅配置发起权限时菜单只有一项，点击回传字符串分类 ID 与名称', async () => {
    const wrapper = await mountTree(['start-scope']);
    const dropdown = wrapper.findComponent({ name: 'AntDropdown' });

    expect(dropdown.exists()).toBe(true);
    expect(dropdown.text()).toContain('发起权限');
    expect(dropdown.text()).not.toContain('删除分类');

    dropdown.vm.$emit('menuClick', { key: 'start-scope' });

    expect(wrapper.emitted('startScope')).toEqual([
      ['9007199254740993', '根分类'],
    ]);
  });

  it('含删除时提供分隔线与危险项，并触发对应事件', async () => {
    const wrapper = await mountTree(['rename', 'create-child', 'remove']);
    const dropdown = wrapper.findComponent({ name: 'AntDropdown' });
    const menu = dropdown.props('menu') as any;
    const labels = menu.items
      .filter((item: any) => item.type !== 'divider')
      .map((item: any) => item.key);

    expect(labels).toEqual(['rename', 'create-child', 'remove']);
    expect(menu.items.some((item: any) => item.type === 'divider')).toBe(true);
    expect(menu.items.find((item: any) => item.key === 'remove').danger).toBe(
      true,
    );

    dropdown.vm.$emit('menuClick', { key: 'rename' });
    dropdown.vm.$emit('menuClick', { key: 'create-child' });
    dropdown.vm.$emit('menuClick', { key: 'remove' });

    expect(wrapper.emitted('rename')).toEqual([['9007199254740993', '根分类']]);
    expect(wrapper.emitted('createChild')).toEqual([
      ['9007199254740993', '根分类'],
    ]);
    expect(wrapper.emitted('remove')).toEqual([['9007199254740993', '根分类']]);
  });

  it('未选中节点时入口默认隐藏，选中后常显', async () => {
    const wrapper = await mountTree(['start-scope']);
    const idleButton = wrapper.get('button[aria-label="更多操作"]');
    expect(idleButton.classes()).toContain('opacity-0');
    expect(idleButton.classes()).toContain('group-hover:opacity-100');

    // 选中分类后入口常显（首次加载会重置选中，故在挂载后设置）
    await wrapper.setProps({ selectCode: ['9007199254740993'] });

    const activeButton = wrapper.get('button[aria-label="更多操作"]');
    expect(activeButton.classes()).toContain('opacity-100');
    expect(activeButton.classes()).not.toContain('opacity-0');
  });

  it('点击入口只展开菜单，不直接执行首个动作', async () => {
    const wrapper = await mountTree(['start-scope']);
    await wrapper.get('button[aria-label="更多操作"]').trigger('click');

    expect(wrapper.emitted('select')).toBeUndefined();
    expect(wrapper.emitted('startScope')).toBeUndefined();
  });
});
