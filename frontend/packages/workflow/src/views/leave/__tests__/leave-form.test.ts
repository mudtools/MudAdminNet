import { mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import LeaveForm from '../LeaveForm.vue';

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(props: any, { slots }: any) {
      return () =>
        h('div', { class: name }, [props.message, slots.default?.()]);
    },
  });
  return {
    Alert: passthrough('AntAlert', ['message']),
    Button: {
      name: 'AntButton',
      setup(_: unknown, { attrs, slots }: any) {
        return () => h('button', attrs, slots.default?.());
      },
    },
    DateRangePicker: {
      name: 'AntDateRangePicker',
      props: ['value', 'disabled'],
      emits: ['change'],
      setup() {
        return () => h('div', { class: 'range-picker' });
      },
    },
    Form: passthrough('AntForm'),
    FormItem: passthrough('AntFormItem'),
    InputNumber: {
      name: 'AntInputNumber',
      props: ['value'],
      setup() {
        return () => h('div', { class: 'input-number' });
      },
    },
    Select: {
      name: 'AntSelect',
      props: ['value', 'options'],
      emits: ['update:value'],
      setup() {
        return () => h('div', { class: 'select' });
      },
    },
    TextArea: {
      name: 'AntTextArea',
      props: ['value'],
      emits: ['update:value'],
      setup() {
        return () => h('div', { class: 'textarea' });
      },
    },
  };
});
vi.mock('@mud/ui/business', async () => {
  const { h } = await import('vue');
  return {
    FormActionBar: {
      name: 'FormActionBar',
      setup(_: unknown, { slots }: any) {
        return () => h('div', { class: 'action-bar' }, slots.default?.());
      },
    },
  };
});

function mountForm(initialValue?: Record<string, unknown>) {
  return mount(LeaveForm, {
    props: {
      initialValue: initialValue as never,
      showFooter: false,
    },
  });
}

describe('请假表单', () => {
  it('清空日期范围时重置起止日期，不残留旧值', async () => {
    const wrapper = mountForm({
      endDate: '2026-12-02',
      leaveDays: 3,
      leaveType: 1,
      startDate: '2026-11-30',
    });
    expect(wrapper.find('.range-picker').exists()).toBe(true);

    await wrapper
      .findComponent({ name: 'AntDateRangePicker' })
      .vm.$emit('change', null, null);
    await wrapper.vm.$nextTick();
    expect(
      wrapper.findComponent({ name: 'AntInputNumber' }).props('value'),
    ).toBeUndefined();

    (wrapper.vm as unknown as { submit: () => void }).submit();
    await wrapper.vm.$nextTick();
    expect(wrapper.emitted('submit')).toBeUndefined();
    expect(wrapper.find('.AntAlert').text()).toContain(
      '请选择有效的请假日期范围',
    );
  });

  it('选择有效日期范围后提交计算天数并去除事由空白', async () => {
    const wrapper = mountForm({ leaveType: 1 });
    await wrapper
      .findComponent({ name: 'AntDateRangePicker' })
      .vm.$emit('change', [], ['2026-11-30', '2026-12-02']);
    await wrapper.vm.$nextTick();

    (wrapper.vm as unknown as { submit: () => void }).submit();
    expect(wrapper.emitted('submit')?.[0]?.[0]).toMatchObject({
      endDate: '2026-12-02',
      leaveDays: 3,
      leaveType: 1,
      startDate: '2026-11-30',
    });
  });

  it('未选择请假类型时提示错误', async () => {
    const wrapper = mountForm({ leaveType: '' });
    (wrapper.vm as unknown as { submit: () => void }).submit();
    await wrapper.vm.$nextTick();

    expect(wrapper.emitted('submit')).toBeUndefined();
    expect(wrapper.find('.AntAlert').text()).toContain('请选择请假类型');
  });
});
