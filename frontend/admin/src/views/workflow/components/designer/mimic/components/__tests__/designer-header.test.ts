import { shallowMount } from '@vue/test-utils';

import { describe, expect, it } from 'vitest';

import DesignerHeader from '../DesignerHeader.vue';

describe('DesignerHeader', () => {
  it('工作台固定展示基础、表单、流程、发布四个页签', () => {
    const wrapper = shallowMount(DesignerHeader);
    const tabs = wrapper
      .findAll('button')
      .map((button) => button.text())
      .filter((text) =>
        ['发布设置', '基础设置', '流程设计', '表单设计'].includes(text),
      );

    expect(tabs).toEqual(['基础设置', '表单设计', '流程设计', '发布设置']);
    wrapper.unmount();
  });

  it('操作区单行收纳：占满剩余宽度、右对齐且可横向滚动', () => {
    const wrapper = shallowMount(DesignerHeader, {
      props: { mobile: false },
    });
    const actions = wrapper.find('.designer-header-actions');
    expect(actions.exists()).toBe(true);
    expect(actions.classes()).toEqual(
      expect.arrayContaining(['flex-1', 'justify-end', 'overflow-x-auto']),
    );
    wrapper.unmount();
  });

  it('已发布或失效定义不展示原地发布按钮', async () => {
    const wrapper = shallowMount(DesignerHeader, {
      global: { renderStubDefaultSlot: true },
      props: {
        canEdit: true,
        canPublish: true,
        currentId: '1761400000000011500',
        definitionStatus: 'published',
      },
    });
    const publishButtons = () =>
      wrapper
        .findAll('button')
        .filter((button) => ['发布', '发布流程'].includes(button.text()));
    expect(publishButtons()).toHaveLength(0);
    expect(wrapper.text()).toContain('已发布');

    await wrapper.setProps({ definitionStatus: 'invalid' });
    expect(publishButtons()).toHaveLength(0);
    expect(wrapper.text()).toContain('已失效');
    wrapper.unmount();
  });
});
