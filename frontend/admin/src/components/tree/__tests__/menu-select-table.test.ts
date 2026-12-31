import type { MenuOption } from '@/api/system/menu/model';

import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import MenuSelectTable from '../src/menu-select-table.vue';

const gridState = vi.hoisted(() => ({
  checked: [] as any[],
  rows: [] as any[],
  setCheckboxRow: vi.fn(),
}));

vi.mock('@/components/vxe-table', () => ({
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

vi.mock('@/views/system/menu/data', () => ({
  menuTypes: {
    C: { icon: { name: 'Icon', render: () => null }, value: '菜单' },
    F: { icon: { name: 'Icon', render: () => null }, value: '按钮' },
    M: { icon: { name: 'Icon', render: () => null }, value: '目录' },
  },
}));

vi.mock('@mud/ui/icons', () => ({
  VbenIcon: { name: 'VbenIcon', render: () => null },
}));

vi.mock('vxe-table', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    VxeGrid: defineComponent({
      name: 'VxeGridMock',
      props: ['rowClassName'],
      setup(props, { expose, slots }) {
        expose({
          clearCheckboxRow: vi.fn(async () => {
            gridState.checked = [];
          }),
          getCheckboxRecords: vi.fn(() => gridState.checked),
          getData: vi.fn(() => gridState.rows),
          loadData: vi.fn(async (rows: any[]) => {
            gridState.rows = rows;
          }),
          scrollTo: vi.fn(async () => undefined),
          setAllTreeExpand: vi.fn(),
          setCheckboxRow: vi.fn((row: any, checked: boolean) => {
            gridState.setCheckboxRow(row, checked);
            if (checked) {
              if (!gridState.checked.includes(row)) {
                gridState.checked.push(row);
              }
            } else {
              gridState.checked = gridState.checked.filter(
                (item) => item !== row,
              );
            }
          }),
        });
        return () =>
          h('div', { class: 'grid' }, [
            slots['toolbar-left']?.(),
            slots['toolbar-right']?.(),
            props.rowClassName ? '' : '',
          ]);
      },
    }),
  };
});

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  const passthrough = (name: string) =>
    defineComponent({
      name,
      setup(_: unknown, { slots }: any) {
        return () => h('div', { class: name }, slots.default?.());
      },
    });
  return {
    Alert: passthrough('AlertMock'),
    Checkbox: {
      name: 'CheckboxMock',
      props: ['checked'],
      emits: ['update:checked', 'change'],
      setup(_: unknown, { slots }: any) {
        return () => h('label', { class: 'checkbox' }, slots.default?.());
      },
    },
    Input: passthrough('InputMock'),
    RadioGroup: {
      name: 'RadioGroupMock',
      props: ['value', 'options'],
      emits: ['update:value', 'change'],
      setup(props: any, { emit }: any) {
        return () =>
          h(
            'div',
            { class: 'radio-group' },
            (props.options ?? []).map((option: any) =>
              h(
                'button',
                {
                  class: 'radio-option',
                  onClick: () => {
                    emit('update:value', option.value);
                    emit('change', { target: { value: option.value } });
                  },
                },
                option.label,
              ),
            ),
          );
      },
    },
    Space: passthrough('SpaceMock'),
  };
});

const menus: MenuOption[] = [
  {
    children: [
      {
        children: [
          {
            children: [],
            icon: '#',
            id: 3,
            key: '3',
            label: '新增',
            menuType: 'F',
            parentId: 2,
            perms: 'system:user:add',
            weight: 0,
          },
        ],
        icon: '#',
        id: 2,
        key: '2',
        label: '用户管理',
        menuType: 'C',
        parentId: 1,
        perms: 'system:user:list',
        weight: 0,
      },
    ],
    icon: '#',
    id: 1,
    key: '1',
    label: '系统管理',
    menuType: 'M',
    parentId: 0,
    weight: 0,
  },
];

function mountTable(props: Record<string, unknown> = {}) {
  return mount(MenuSelectTable, {
    props: {
      checkedKeys: [],
      menus,
      ...props,
    },
  });
}

describe('MenuSelectTable', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    gridState.checked = [];
    gridState.rows = [];
  });

  it('加载后按 checkedKeys 回显行勾选并上报祖先节点', async () => {
    const wrapper = mountTable({ checkedKeys: [2] });
    await flushPromises();
    expect(gridState.setCheckboxRow).toHaveBeenCalledWith(
      expect.objectContaining({ id: 2 }),
      true,
    );
    expect(wrapper.vm.getCheckedKeys().sort()).toEqual([1, 2]);
  });

  it('按钮权限 id 回显时同步勾选权限并回写行状态', async () => {
    const wrapper = mountTable({ checkedKeys: [3] });
    await flushPromises();
    const keys = wrapper.vm.getCheckedKeys();
    expect(keys).toContain(2);
    expect(keys).toContain(3);
  });

  it('独立模式下合并勾选行与勾选权限', async () => {
    const wrapper = mountTable({ association: false, checkedKeys: [2] });
    await flushPromises();
    expect(wrapper.vm.getCheckedKeys()).toContain(2);
  });

  it('节点关联切换时清空旧勾选并重放选中', async () => {
    const wrapper = mountTable({ checkedKeys: [2] });
    await flushPromises();
    await wrapper.findAll('.radio-option')[1]?.trigger('click');
    await flushPromises();
    expect(wrapper.emitted('update:association')?.at(-1)).toEqual([false]);
  });
});
