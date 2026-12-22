import type { FlowIssue } from '@mud/workflow/core';

import { mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import ProblemDrawer from '../ProblemDrawer.vue';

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
    emits: ['click'],
    setup(_props, { emit, slots }) {
      return () =>
        h('button', { onClick: () => emit('click') }, slots.default?.());
    },
  });
  return { Button, Drawer };
});

const issues: FlowIssue[] = [
  { level: 'error', message: '缺少审批人', anchor: 'flow' },
];

function wrapper(staleCount: number) {
  return mount(ProblemDrawer, {
    props: { issues, open: true, staleCount },
  });
}

describe('ProblemDrawer', () => {
  it('存在失效引用时展示聚合修复入口', async () => {
    const view = wrapper(2);
    const fix = view
      .findAll('button')
      .find((item) => item.text().includes('修复失效引用'));
    expect(fix).toBeTruthy();
    await fix?.trigger('click');
    expect(view.emitted('fix')).toHaveLength(1);
  });

  it('没有失效引用时不展示修复入口', () => {
    const view = wrapper(0);
    expect(
      view
        .findAll('button')
        .some((item) => item.text().includes('修复失效引用')),
    ).toBe(false);
  });
});
