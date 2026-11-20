import { mount } from '@vue/test-utils';

import { describe, expect, it } from 'vitest';

import NodeCardShell from '../NodeCardShell.vue';

describe('NodeCardShell', () => {
  it('选中态与错误态使用语义类', () => {
    const wrapper = mount(NodeCardShell, {
      props: { title: '审批人', selected: true, error: '未配置审批人' },
    });
    expect(wrapper.classes()).toContain('border-primary');
    expect(wrapper.html()).toContain('bg-red-500');
  });

  it('点击卡片与删除按钮分别触发 select/remove', async () => {
    const wrapper = mount(NodeCardShell, {
      props: { title: '审批人', removable: true },
    });
    await wrapper.trigger('click');
    expect(wrapper.emitted('select')).toHaveLength(1);
    await wrapper.get('button[aria-label="删除节点"]').trigger('click');
    expect(wrapper.emitted('remove')).toHaveLength(1);
  });

  it('标题条展示类型色与徽标', () => {
    const wrapper = mount(NodeCardShell, {
      props: { tone: 'applicant', title: '发起人', badge: '谁可以发起' },
    });
    expect(wrapper.text()).toContain('谁可以发起');
    expect(wrapper.html()).toContain('#3B5B9A');
  });
});
