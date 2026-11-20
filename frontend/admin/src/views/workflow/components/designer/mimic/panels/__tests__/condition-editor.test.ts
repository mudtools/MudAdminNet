import { mount } from '@vue/test-utils';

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

  it('修改变量后回写完整 DSL', async () => {
    const wrapper = mount(ConditionEditor, {
      props: { modelValue: 'gt@@amount|1000' },
    });
    const customButton = wrapper
      .findAll('button')
      .find((button) => button.text().includes('自定义'));
    if (!customButton) throw new Error('未找到自定义变量入口');
    await customButton.trigger('click');
    const variableInput = wrapper.find(
      'input[placeholder="如 amount / leaveDays"]',
    );
    if (!variableInput.exists()) throw new Error('未找到变量输入框');
    await variableInput.setValue('leaveDays');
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
});
