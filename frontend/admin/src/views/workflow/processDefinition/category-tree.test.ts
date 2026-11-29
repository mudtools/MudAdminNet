import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import CategoryTree from './category-tree.vue';

const api = vi.hoisted(() => ({
  categoryTree: vi.fn(),
}));

vi.mock('@/api/workflow/category', () => ({
  categoryTree: api.categoryTree,
}));
vi.mock('@/locales', () => ({
  $t: () => '搜索',
}));
vi.mock('@antdv-next/icons', () => ({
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
  props: ['size', 'type'],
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

async function mountTree(showStartScope?: boolean) {
  const wrapper = mount(CategoryTree, {
    props: {
      selectCode: [],
      ...(showStartScope === undefined ? {} : { showStartScope }),
    },
    global: {
      mocks: {
        $t: () => '搜索',
      },
      stubs: { AButton },
    },
  });
  await flushPromises();
  return wrapper;
}

describe('流程分类树发起范围入口', () => {
  it('默认不显示范围操作，避免影响流程实例页', async () => {
    const wrapper = await mountTree();

    expect(wrapper.text()).toContain('根分类');
    expect(wrapper.text()).not.toContain('发起范围');
  });

  it('显示范围操作并以字符串分类 ID 触发配置事件', async () => {
    const wrapper = await mountTree(true);
    const button = wrapper.get('button[aria-label="配置根分类的发起范围"]');

    expect(button.attributes('aria-label')).toBe('配置根分类的发起范围');
    await button.trigger('click');

    expect(wrapper.emitted('startScope')).toEqual([
      ['9007199254740993', '根分类'],
    ]);
  });
});
