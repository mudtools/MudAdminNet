import type { DocumentCategory } from '@/api/document/model';

import { mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import DocumentCategorySelect from '../document-category-select.vue';

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    TreeSelect: {
      name: 'TreeSelect',
      props: [
        'allowClear',
        'disabled',
        'loading',
        'placeholder',
        'treeData',
        'value',
      ],
      emits: ['update:value'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h('div', { class: 'tree-select-stub' }, [
            h(
              'button',
              {
                class: 'tree-select-trigger',
                onClick: () => emit('update:value', '2'),
              },
              String(props.placeholder ?? ''),
            ),
            h(
              'ul',
              { class: 'tree-nodes' },
              (props.treeData ?? []).map((node: any) =>
                h(
                  'li',
                  { class: 'tree-node' },
                  slots.treeTitleRender
                    ? slots.treeTitleRender(node)
                    : node.label,
                ),
              ),
            ),
          ]);
      },
    },
  };
});

function category(
  id: string,
  parentId: string,
  name: string,
  sort = 1,
  icon?: string,
): DocumentCategory {
  return {
    children: [],
    code: `CODE_${id}`,
    icon,
    id,
    isSystem: true,
    name,
    parentId,
    sort,
    version: 1,
  };
}

const tree: DocumentCategory[] = [
  {
    ...category('1', '0', '办公文档', 1, 'mdi:briefcase-outline'),
    children: [category('2', '1', 'Word', 1, 'mdi:file-word-outline')],
  },
  category('3', '0', '图片', 2, 'mdi:image-outline'),
];

function treeDataOf(wrapper: ReturnType<typeof mount>) {
  return wrapper
    .findComponent({ name: 'TreeSelect' })
    .props('treeData') as Array<Record<string, any>>;
}

describe('文档分类选择器', () => {
  it('filter 模式追加带图标的「全部分类」兜底项', () => {
    const wrapper = mount(DocumentCategorySelect, {
      props: { categories: tree, mode: 'filter' },
    });
    const treeData = treeDataOf(wrapper);

    expect(treeData[0]).toMatchObject({
      icon: 'mdi:folder-multiple-outline',
      label: '全部分类',
      value: 'ALL',
    });
    expect(treeData.map((item) => item.value)).toEqual(['ALL', '1', '3']);
    expect(wrapper.text()).toContain('全部分类');
  });

  it('form 模式只展示分类树并使用表单占位文案', () => {
    const wrapper = mount(DocumentCategorySelect, {
      props: { categories: tree },
    });
    const treeData = treeDataOf(wrapper);

    expect(treeData.map((item) => item.value)).toEqual(['1', '3']);
    expect(wrapper.text()).toContain('请选择分类');
  });

  it('分类图标透传到树节点并渲染', () => {
    const wrapper = mount(DocumentCategorySelect, {
      props: { categories: tree },
    });
    const treeData = treeDataOf(wrapper);

    expect(treeData[0]?.icon).toBe('mdi:briefcase-outline');
    expect(treeData[0]?.children?.[0]?.icon).toBe('mdi:file-word-outline');
    expect(treeData[1]?.icon).toBe('mdi:image-outline');
    expect(wrapper.findAll('.tree-node')).toHaveLength(2);
    expect(wrapper.find('.tree-node svg').exists()).toBe(true);
  });

  it('excludeId 会剔除自身及整棵子树', () => {
    const wrapper = mount(DocumentCategorySelect, {
      props: { categories: tree, excludeId: '1' },
    });

    expect(treeDataOf(wrapper).map((item) => item.value)).toEqual(['3']);
  });

  it('选择后向父级回传新值', async () => {
    const wrapper = mount(DocumentCategorySelect, {
      props: { categories: tree, value: '' },
    });

    await wrapper.find('.tree-select-trigger').trigger('click');

    expect(wrapper.emitted('update:value')).toEqual([['2']]);
  });
});
