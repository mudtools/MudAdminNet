import type { WorkflowFieldDescriptor } from '@mud/workflow/core';

import { mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { deriveFieldDescriptor } from '@mud/workflow/core';
import { describe, expect, it, vi } from 'vitest';

import FieldReferencePanel from '../FieldReferencePanel.vue';

vi.mock('antdv-next', () => {
  const Input = defineComponent({
    name: 'AntInputStub',
    props: { value: { default: '', type: String } },
    setup(props, { emit }) {
      return () =>
        h('input', {
          value: props.value,
          onInput: (event: Event) =>
            emit('update:value', (event.target as HTMLInputElement).value),
        });
    },
  });
  return { Input };
});

const amount = deriveFieldDescriptor({
  field: 'amount',
  path: 'amount',
  title: '金额',
  type: 'inputNumber',
});
const days = deriveFieldDescriptor({
  field: 'days',
  path: 'days',
  title: '请假天数',
  type: 'inputNumber',
});
days.conditionable = false;

type UsageEntry = {
  assignments: string[];
  conditions: string[];
  permissions: string[];
};

function wrapper(
  descriptors: null | readonly WorkflowFieldDescriptor[],
  usage: Record<string, UsageEntry> = {},
) {
  return mount(FieldReferencePanel, {
    props: { descriptors, usage },
  });
}

describe('FieldReferencePanel', () => {
  it('目录未就绪与就绪为空分别提示', () => {
    expect(wrapper(null).text()).toContain('字段目录未就绪');
    expect(wrapper([]).text()).toContain('暂无可声明字段');
  });

  it('渲染字段标题、路径、能力标记与引用数', () => {
    const view = wrapper([amount, days], {
      amount: { assignments: [], conditions: ['n1'], permissions: [] },
    });
    const text = view.text();
    expect(text).toContain('金额');
    expect(text).toContain('amount');
    expect(text).toContain('可条件');
    expect(text).toContain('可权限');
    expect(view.findAll('button').length).toBe(2);
    // amount 被 1 个节点引用，days 未被引用。
    expect(view.findAll('li')[0]?.text()).toContain('1');
    expect(view.findAll('li')[1]?.text()).toContain('0');
  });

  it('点击字段向外抛出定位事件', async () => {
    const view = wrapper([amount]);
    await view.findAll('button')[0]?.trigger('click');
    expect(view.emitted('select')?.[0]).toEqual(['amount']);
  });

  it('按关键字过滤字段', async () => {
    const view = wrapper([amount, days]);
    await view.find('input').setValue('金额');
    expect(view.text()).toContain('金额');
    expect(view.text()).not.toContain('请假天数');
  });
});
