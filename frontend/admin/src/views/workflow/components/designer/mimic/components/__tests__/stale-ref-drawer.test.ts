import type { FieldReference } from '@mud/workflow/core';

import { mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { deriveFieldDescriptor } from '@mud/workflow/core';
import { describe, expect, it, vi } from 'vitest';

import StaleRefDrawer from '../StaleRefDrawer.vue';

vi.mock('antdv-next', () => {
  const Drawer = defineComponent({
    name: 'AntDrawerStub',
    props: { open: Boolean },
    setup(props, { slots }) {
      return () => (props.open ? h('div', slots.default?.()) : null);
    },
  });
  const Button = defineComponent({
    name: 'AntButtonStub',
    props: { disabled: Boolean },
    emits: ['click'],
    setup(props, { emit, slots }) {
      return () =>
        h(
          'button',
          {
            disabled: props.disabled,
            onClick: () => emit('click'),
          },
          slots.default?.(),
        );
    },
  });
  const Select = defineComponent({
    name: 'AntSelectStub',
    props: { value: { default: undefined, type: String } },
    setup(props, { emit }) {
      return () =>
        h('input', {
          class: 'target-select',
          value: props.value,
          onInput: (event: Event) =>
            emit('update:value', (event.target as HTMLInputElement).value),
        });
    },
  });
  return { Button, Drawer, Select };
});

const amount = deriveFieldDescriptor({
  field: 'amount',
  path: 'amount',
  title: '金额',
  type: 'inputNumber',
});
const budget = deriveFieldDescriptor({
  field: 'budget',
  path: 'budget',
  title: '预算',
  type: 'inputNumber',
});
const attachment = deriveFieldDescriptor({
  field: 'attachment',
  path: 'attachment',
  title: '附件',
  type: 'upload',
});
attachment.permissionable = false;
attachment.conditionable = false;

const refs: FieldReference[] = [
  { branchId: 'b1', field: 'days', kind: 'condition', stepId: 's1' },
  { branchId: 'b1', field: 'days', kind: 'assignment', stepId: 's1' },
];

function wrapper() {
  return mount(StaleRefDrawer, {
    props: {
      candidates: [amount, budget, attachment],
      open: true,
      refs,
    },
  });
}

function buttonByText(view: ReturnType<typeof wrapper>, text: string) {
  return view.findAll('button').find((item) => item.text().includes(text));
}

/** 单条「删除」按钮（排除顶部「全部删除」）。 */
function removeButton(view: ReturnType<typeof wrapper>) {
  return view
    .findAll('button')
    .find(
      (item) =>
        item.text().includes('删除') && !item.text().includes('全部删除'),
    );
}

describe('StaleRefDrawer', () => {
  it('列出失效引用与候选映射，并按能力过滤候选', async () => {
    const view = wrapper();
    const text = view.text();
    expect(text).toContain('days');
    expect(text).toContain('条件');
    expect(text).toContain('赋值');
    expect(buttonByText(view, '全部删除')).toBeTruthy();
    const inputs = view.findAll('.target-select');
    expect(inputs.length).toBe(2);
    await inputs[0]?.setValue('budget');
    expect(buttonByText(view, '映射')?.attributes('disabled')).toBeUndefined();
  });

  it('逐条删除与定位都向外抛事件', async () => {
    const view = wrapper();
    await removeButton(view)?.trigger('click');
    expect(view.emitted('remove')?.[0]?.[0]).toMatchObject({
      field: 'days',
      kind: 'condition',
    });
    await buttonByText(view, 's1')?.trigger('click');
    expect(view.emitted('locate')?.[0]?.[0]).toMatchObject({ stepId: 's1' });
  });

  it('选择目标后提交映射；无目标时映射按钮禁用', async () => {
    const view = wrapper();
    const mapButton = buttonByText(view, '映射');
    expect(mapButton?.attributes('disabled')).toBeDefined();
    await view.find('.target-select').setValue('budget');
    await mapButton?.trigger('click');
    expect(view.emitted('map')?.[0]).toEqual([
      expect.objectContaining({ kind: 'condition', field: 'days' }),
      'budget',
    ]);
  });

  it('一键清空全部失效引用', async () => {
    const view = wrapper();
    await buttonByText(view, '全部删除')?.trigger('click');
    expect(view.emitted('removeAll')).toHaveLength(1);
  });

  it('无失效引用时显示空态并禁用清空', () => {
    const view = mount(StaleRefDrawer, {
      props: { candidates: [amount], open: true, refs: [] },
    });
    expect(view.text()).toContain('没有失效的字段引用');
    expect(
      buttonByText(view, '全部删除')?.attributes('disabled'),
    ).toBeDefined();
  });
});
