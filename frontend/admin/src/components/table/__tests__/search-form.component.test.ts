import { config, shallowMount } from '@vue/test-utils';
import { nextTick } from 'vue';

import { FormItem } from 'antdv-next';
import { describe, expect, it } from 'vitest';

import { SearchForm } from '..';
import SearchButtonGroup from '../src/search-button-group.vue';

// shallowMount 默认不渲染子组件插槽，这里需要真实展开 Card/Form 才能检查组内的字段
config.global.renderStubDefaultSlot = true;

const fields = [
  { label: 'A', name: 'a' },
  { label: 'B', name: 'b' },
  { label: 'C', name: 'c' },
];

describe('search-form 折叠逻辑', () => {
  it('折叠后保留首字段，隐藏字段的值仍参与查询', async () => {
    const wrapper = shallowMount(SearchForm, { props: { fields } });
    expect(wrapper.findAllComponents(FormItem)).toHaveLength(3);

    wrapper.vm.setValues({ b: 'hidden-value' });
    await wrapper
      .findComponent(SearchButtonGroup)
      .vm.$emit('update:collapsed', true);
    await nextTick();

    expect(wrapper.findAllComponents(FormItem)).toHaveLength(1);
    expect(wrapper.vm.getValues()).toMatchObject({
      a: undefined,
      b: 'hidden-value',
      c: undefined,
    });
  });

  it('折叠时保留 alwaysVisible 字段', async () => {
    const withAlways = [
      { label: 'A', name: 'a' },
      { alwaysVisible: true, label: 'B', name: 'b' },
      { label: 'C', name: 'c' },
    ];
    const wrapper = shallowMount(SearchForm, {
      props: { fields: withAlways },
    });

    await wrapper
      .findComponent(SearchButtonGroup)
      .vm.$emit('update:collapsed', true);
    await nextTick();

    expect(wrapper.findAllComponents(FormItem)).toHaveLength(2);
  });

  it('可隐藏字段少于两个时不渲染折叠按钮', () => {
    const wrapper = shallowMount(SearchForm, {
      props: { fields: fields.slice(0, 2) },
    });
    expect(wrapper.findComponent(SearchButtonGroup).props('collapsible')).toBe(
      false,
    );
  });
});
