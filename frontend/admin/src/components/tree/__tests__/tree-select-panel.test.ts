import type { TreeDataNode } from 'antdv-next';

import { flushPromises, mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import TreeSelectPanel from '../src/tree-select-panel.vue';

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');

  return {
    Checkbox: {
      name: 'CheckboxMock',
      props: ['checked', 'disabled'],
      emits: ['update:checked', 'change'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            {
              class: 'checkbox',
              'data-checked': String(!!props.checked),
              onClick: () => {
                const next = !props.checked;
                emit('update:checked', next);
                emit('change', { target: { checked: next } });
              },
            },
            slots.default?.(),
          );
      },
    },
    Tree: {
      name: 'TreeMock',
      props: [
        'checkStrictly',
        'checkedKeys',
        'checkable',
        'expandedKeys',
        'fieldNames',
        'selectable',
        'treeData',
      ],
      emits: ['update:checkedKeys', 'update:expandedKeys'],
      setup() {
        return () => h('div', { class: 'tree' });
      },
    },
  };
});

const treeData = [
  {
    children: [{ id: 2, key: 2, title: '子节点' }],
    id: 1,
    key: 1,
    title: '父节点',
  },
] as unknown as TreeDataNode[];

function mountPanel(props: Record<string, unknown> = {}) {
  return mount(TreeSelectPanel, {
    global: {
      components: {
        'a-button': {
          emits: ['click'],
          template:
            '<button class="expand-btn" @click="$emit(\'click\')"><slot /></button>',
        },
      },
    },
    props: {
      checkStrictly: true,
      treeData,
      value: [],
      ...props,
    },
  });
}

describe('TreeSelectPanel', () => {
  it('树回传对象形态勾选时只取 checked，不并入 halfChecked', () => {
    const wrapper = mountPanel();
    wrapper.findComponent({ name: 'TreeMock' }).vm.$emit('update:checkedKeys', {
      checked: [2],
      halfChecked: [1],
    });
    expect(wrapper.emitted('update:value')?.at(-1)).toEqual([[2]]);
  });

  it('全选勾选全部节点，再取消清空', async () => {
    const wrapper = mountPanel();
    const selectAll = wrapper
      .findAll('.checkbox')
      .find((item) => item.text() === '全选/取消全选');
    await selectAll?.trigger('click');
    expect(wrapper.emitted('update:value')?.at(-1)).toEqual([[1, 2]]);
    await wrapper
      .findAll('.checkbox')
      .find((item) => item.text() === '全选/取消全选')
      ?.trigger('click');
    expect(wrapper.emitted('update:value')?.at(-1)).toEqual([[]]);
  });

  it('切换父子关联默认清空已勾选，关闭重置选项时保留', async () => {
    const resetWrapper = mountPanel();
    const strictBox = resetWrapper
      .findAll('.checkbox')
      .find((item) => item.text() === '父子节点关联');
    await strictBox?.trigger('click');
    expect(resetWrapper.emitted('update:checkStrictly')?.at(-1)).toEqual([
      false,
    ]);
    expect(resetWrapper.emitted('update:value')?.at(-1)).toEqual([[]]);

    const keepWrapper = mountPanel({ resetOnStrictlyChange: false });
    await keepWrapper
      .findAll('.checkbox')
      .find((item) => item.text() === '父子节点关联')
      ?.trigger('click');
    expect(keepWrapper.emitted('update:value')).toBeUndefined();
  });

  it('展开全部切换展开键并在初始化时按配置展开', async () => {
    const wrapper = mountPanel();
    await wrapper.find('.expand-btn').trigger('click');
    const tree = wrapper.findComponent({ name: 'TreeMock' });
    expect(tree.props('expandedKeys')).toEqual([1, 2]);
    await wrapper.find('.expand-btn').trigger('click');
    expect(tree.props('expandedKeys')).toEqual([]);

    const initial = mountPanel({ expandAllOnInit: true });
    await flushPromises();
    expect(
      initial.findComponent({ name: 'TreeMock' }).props('expandedKeys'),
    ).toEqual([1, 2]);
  });

  it('关联状态文案随 checkStrictly 变化', () => {
    const linked = mountPanel({ checkStrictly: true });
    expect(linked.text()).toContain('父子节点关联');
    const independent = mountPanel({ checkStrictly: false });
    expect(independent.text()).toContain('父子节点独立');
  });
});
