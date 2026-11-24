import { mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import ApprovalCard from '../approval-card.vue';

vi.mock('@/utils/render', () => ({ renderDict: () => 'span' }));

function createInfo(overrides: Record<string, any> = {}) {
  return {
    id: '1',
    active: false,
    businessTitle: '张三的请假',
    createByName: '张三',
    createTime: '2026-11-24 10:00:00',
    flowName: '请假申请',
    flowStatus: '1',
    nodeName: '主管审批',
    updateTime: '2026-11-24 10:00:00',
    ...overrides,
  } as any;
}

describe('ApprovalCard', () => {
  it('非批量模式不渲染选择框，点击整卡抛出行主键', async () => {
    const wrapper = mount(ApprovalCard, { props: { info: createInfo() } });
    expect(wrapper.find('input[type="checkbox"]').exists()).toBe(false);
    await wrapper.trigger('click');
    expect(wrapper.emitted('click')).toEqual([['1']]);
  });

  it('批量模式勾选只抛 toggle，不触发整卡点击', async () => {
    const wrapper = mount(ApprovalCard, {
      props: { info: createInfo(), selectable: true },
    });
    const checkbox = wrapper.get('input[type="checkbox"]');
    await checkbox.trigger('click');
    await checkbox.trigger('change');
    expect(wrapper.emitted('toggle')).toHaveLength(1);
    expect(wrapper.emitted('click')).toBeUndefined();
  });

  it('在线表单节点禁止勾选且点击不抛 toggle', async () => {
    const wrapper = mount(ApprovalCard, {
      props: { info: createInfo(), selectable: true, selectDisabled: true },
    });
    const checkbox = wrapper.get('input[type="checkbox"]');
    expect(checkbox.attributes('disabled')).toBeDefined();
    await checkbox.trigger('click');
    expect(wrapper.emitted('toggle')).toBeUndefined();
  });
});
