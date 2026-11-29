import { mount } from '@vue/test-utils';
import { nextTick } from 'vue';

import {
  deriveFieldDescriptor,
  serializeConditionAst,
} from '@mud/workflow/core';
import { InputNumber, Select } from 'antdv-next';
import { describe, expect, it } from 'vitest';

import ConditionEditor from '../ConditionEditor.vue';

describe('ConditionEditor', () => {
  it('回显条件摘要', () => {
    const wrapper = mount(ConditionEditor, {
      props: { modelValue: 'gt@@amount|1000' },
    });
    expect(wrapper.text()).toContain('amount > 1000');
    expect(wrapper.text()).not.toContain('请填写');
    wrapper.unmount();
  });

  it('高级表达式保留旧 DSL 编辑与回写', async () => {
    const wrapper = mount(ConditionEditor, {
      props: { modelValue: 'gt@@amount|1000' },
    });
    await wrapper.find('textarea').setValue('gt@@leaveDays|1000');
    const emitted = wrapper.emitted('update:modelValue');
    expect(emitted).toBeTruthy();
    expect(emitted?.at(-1)?.[0]).toBe('gt@@leaveDays|1000');
    wrapper.unmount();
  });

  it('空条件显示其他情况', () => {
    const wrapper = mount(ConditionEditor, { props: { modelValue: '' } });
    expect(wrapper.text()).toContain('其他情况');
    wrapper.unmount();
  });

  it('系统变量按显式数字类型渲染比较值', () => {
    const wrapper = mount(ConditionEditor, {
      props: {
        modelValue: serializeConditionAst({
          field: 'initiator',
          op: 'compare',
          operator: 'eq',
          value: 1,
        }),
      },
    });
    expect(wrapper.findComponent(InputNumber).exists()).toBe(true);
    expect(wrapper.text()).toContain('可视化单条件');
    wrapper.unmount();
  });

  it('未知 AST 字段显式报错，不降级为文本条件', () => {
    const wrapper = mount(ConditionEditor, {
      props: {
        modelValue: serializeConditionAst({
          field: 'missing',
          op: 'compare',
          operator: 'eq',
          value: 'x',
        }),
      },
    });
    expect(wrapper.text()).toContain('条件字段不存在或不可配置');
    wrapper.unmount();
  });

  it('清空标量比较值时保留未选择状态且不生成条件', async () => {
    const amount = deriveFieldDescriptor({
      field: 'amount',
      title: '金额',
      type: 'inputNumber',
    });
    const wrapper = mount(ConditionEditor, {
      props: {
        fieldDescriptors: [amount],
        modelValue: serializeConditionAst({
          field: 'formData.amount',
          op: 'compare',
          operator: 'gt',
          value: 10,
        }),
      },
    });

    wrapper.findComponent(InputNumber).vm.$emit('update:value', null);
    await nextTick();

    expect(wrapper.emitted('update:modelValue')).toBeUndefined();
    expect(wrapper.text()).toContain('请选择比较值');
    wrapper.unmount();
  });

  it('表单数字字段使用数字控件并拒绝禁用选项', () => {
    const amount = deriveFieldDescriptor({
      field: 'amount',
      title: '金额',
      type: 'inputNumber',
    });
    const wrapper = mount(ConditionEditor, {
      props: {
        fieldDescriptors: [amount],
        modelValue: serializeConditionAst({
          field: 'formData.amount',
          op: 'compare',
          operator: 'gt',
          value: 10,
        }),
      },
    });
    expect(wrapper.findComponent(InputNumber).exists()).toBe(true);
    wrapper.unmount();

    const numericChoice = deriveFieldDescriptor({
      field: 'priority',
      options: [
        { label: '低', value: 1 },
        { label: '高', value: 2 },
      ],
      title: '优先级',
      type: 'select',
    });
    const numeric = mount(ConditionEditor, {
      props: {
        fieldDescriptors: [numericChoice],
        modelValue: serializeConditionAst({
          field: 'formData.priority',
          op: 'compare',
          operator: 'eq',
          value: 2,
        }),
      },
    });
    expect(numeric.findAllComponents(Select).at(-1)?.props('value')).toBe(2);
    numeric.unmount();

    const choice = deriveFieldDescriptor({
      field: 'leaveType',
      options: [
        { label: '年假', value: 'annual' },
        { label: '事假', value: 'personal', disabled: true },
      ],
      title: '请假类型',
      type: 'radio',
    });
    const invalid = mount(ConditionEditor, {
      props: {
        fieldDescriptors: [choice],
        modelValue: serializeConditionAst({
          field: 'formData.leaveType',
          op: 'compare',
          operator: 'eq',
          value: 'personal',
        }),
      },
    });
    expect(invalid.text()).toContain('比较值不在有效静态选项中');
    invalid.unmount();
  });
});
