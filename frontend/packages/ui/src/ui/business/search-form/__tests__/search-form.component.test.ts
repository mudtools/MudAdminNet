import { config, flushPromises, mount, shallowMount } from '@vue/test-utils';
import { defineComponent, h, nextTick } from 'vue';
import { createI18n } from 'vue-i18n';

import { FormItem } from 'antdv-next';
import { describe, expect, it, vi } from 'vitest';

import { SearchForm } from '..';
import { dictOptionsResolverKey } from '../dict-resolver';
import SearchButtonGroup from '../search-button-group.vue';

// shallowMount 默认不渲染子组件插槽，这里需要真实展开 Card/Form 才能检查组内的字段
config.global.renderStubDefaultSlot = true;
// 共享组件通过 useI18n 取文案，测试环境需要安装一个最小 i18n 实例
config.global.plugins = [
  createI18n({
    legacy: false,
    locale: 'zh-CN',
    messages: { 'zh-CN': {} },
    missingWarn: false,
  }),
];

const fields = [
  { label: 'A', name: 'a' },
  { label: 'B', name: 'b' },
  { label: 'C', name: 'c' },
];

describe('search-form 折叠逻辑', () => {
  it('默认收起，展开后展示全部筛选字段', async () => {
    const wrapper = shallowMount(SearchForm, { props: { fields } });
    expect(wrapper.findAllComponents(FormItem)).toHaveLength(0);

    await wrapper
      .findComponent(SearchButtonGroup)
      .vm.$emit('update:collapsed', false);
    await nextTick();

    expect(wrapper.findAllComponents(FormItem)).toHaveLength(3);
  });

  it('收起后隐藏字段的值仍参与查询', async () => {
    const wrapper = shallowMount(SearchForm, { props: { fields } });

    wrapper.vm.setValues({ b: 'hidden-value' });
    await nextTick();

    expect(wrapper.findAllComponents(FormItem)).toHaveLength(0);
    expect(wrapper.vm.getValues()).toMatchObject({
      a: undefined,
      b: 'hidden-value',
      c: undefined,
    });
  });

  it('收起时保留 alwaysVisible 字段', () => {
    const withAlways = [
      { label: 'A', name: 'a' },
      { alwaysVisible: true, label: 'B', name: 'b' },
      { label: 'C', name: 'c' },
    ];
    const wrapper = shallowMount(SearchForm, {
      props: { fields: withAlways },
    });

    expect(wrapper.findAllComponents(FormItem)).toHaveLength(1);
  });

  it('没有筛选字段时不渲染展开按钮', () => {
    const wrapper = shallowMount(SearchForm, { props: { fields: [] } });
    expect(wrapper.findComponent(SearchButtonGroup).props('collapsible')).toBe(
      false,
    );
  });
});

describe('search-form 字典选项', () => {
  it('使用注入的解析器加载字典选项', () => {
    const options = [
      { label: '启用', value: '1' },
      { label: '停用', value: '0' },
    ];
    const resolver = vi.fn(() => options);
    shallowMount(SearchForm, {
      props: {
        fields: [
          {
            alwaysVisible: true,
            dict: 'sys_status',
            label: '状态',
            name: 'status',
            type: 'select',
          },
        ],
      },
      global: {
        provide: {
          [dictOptionsResolverKey as symbol]: resolver,
        },
      },
    });

    expect(resolver).toHaveBeenCalledWith('sys_status');
    expect(resolver).toHaveReturnedWith(options);
  });
});

describe('search-form 通用关键词', () => {
  it('默认包含 keyword 字段并参与取值', () => {
    const wrapper = shallowMount(SearchForm, { props: { fields } });

    wrapper.vm.setValues({ keyword: 'demo' });
    expect(wrapper.vm.getValues()).toMatchObject({ keyword: 'demo' });
  });

  it('支持自定义字段名与默认值', () => {
    const wrapper = shallowMount(SearchForm, {
      props: {
        fields,
        keyword: { defaultValue: '默认', name: 'q' },
      },
    });

    expect(wrapper.vm.getValues()).toMatchObject({ q: '默认' });
  });

  it('keyword=false 时不渲染关键词字段', () => {
    const wrapper = shallowMount(SearchForm, {
      props: { fields, keyword: false },
    });

    expect('keyword' in wrapper.vm.getValues()).toBe(false);
  });
});

describe('search-form 浮层模式', () => {
  const AButtonStub = defineComponent({
    inheritAttrs: false,
    emits: ['click'],
    setup(_, { attrs, emit, slots }) {
      return () =>
        h(
          'button',
          { ...attrs, onClick: () => emit('click') },
          slots.default?.(),
        );
    },
  });

  it('高级字段有值且收起时向展开按钮传递激活数量', async () => {
    const wrapper = shallowMount(SearchForm, {
      props: { advancedMode: 'popover', fields },
    });
    const group = wrapper.findComponent(SearchButtonGroup);
    expect(group.props('activeCount')).toBe(0);

    wrapper.vm.setValues({ keyword: '仅关键词' });
    await nextTick();
    expect(group.props('activeCount')).toBe(0);

    wrapper.vm.setValues({ a: '   ' });
    await nextTick();
    expect(group.props('activeCount')).toBe(0);

    wrapper.vm.setValues({ a: '当前节点', c: '' });
    await nextTick();
    expect(group.props('activeCount')).toBe(1);
  });

  it('展开后聚焦首个高级字段，Esc 收起并把焦点还给展开按钮', async () => {
    const wrapper = mount(SearchForm, {
      attachTo: document.body,
      props: { advancedMode: 'popover', fields, variant: 'plain' },
      global: { components: { AButton: AButtonStub } },
    });
    const group = wrapper.findComponent(SearchButtonGroup);
    const toggle = group.find('button:last-child');
    await toggle.trigger('click');
    await nextTick();

    const firstInput = wrapper.find('.search-advanced input');
    expect(firstInput.exists()).toBe(true);
    expect(document.activeElement).toBe(firstInput.element);

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await nextTick();
    await nextTick();
    expect(
      (wrapper.find('.search-advanced').element as HTMLElement).style.display,
    ).toBe('none');
    expect(document.activeElement).toBe(toggle.element);

    wrapper.unmount();
    document.body.replaceChildren();
  });

  it('展开后渲染浮层，点击外部或按 Esc 收起', async () => {
    const wrapper = shallowMount(SearchForm, {
      props: { advancedMode: 'popover', fields },
    });
    expect(wrapper.classes()).toContain('search-form-popover');

    const group = wrapper.findComponent(SearchButtonGroup);
    group.vm.$emit('update:collapsed', false);
    await nextTick();

    const panel = wrapper.find('.search-advanced');
    expect(panel.classes()).toContain('search-advanced--popover');
    expect((panel.element as HTMLElement).style.display).not.toBe('none');

    document.body.dispatchEvent(new Event('pointerdown', { bubbles: true }));
    await nextTick();
    expect((panel.element as HTMLElement).style.display).toBe('none');

    group.vm.$emit('update:collapsed', false);
    await nextTick();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await nextTick();
    expect((panel.element as HTMLElement).style.display).toBe('none');

    wrapper.unmount();
  });

  it('点击浮层内部或 antd 浮层不收起，提交后收起', async () => {
    const wrapper = mount(SearchForm, {
      props: { advancedMode: 'popover', fields, variant: 'plain' },
      global: { components: { AButton: AButtonStub } },
    });
    const group = wrapper.findComponent(SearchButtonGroup);
    await group.find('button:last-child').trigger('click');

    const panel = wrapper.find('.search-advanced');
    panel.element.dispatchEvent(new Event('pointerdown', { bubbles: true }));
    await nextTick();
    expect((panel.element as HTMLElement).style.display).not.toBe('none');

    const dropdown = document.createElement('div');
    dropdown.className = 'ant-picker-dropdown';
    document.body.append(dropdown);
    dropdown.dispatchEvent(new Event('pointerdown', { bubbles: true }));
    await nextTick();
    expect((panel.element as HTMLElement).style.display).not.toBe('none');
    dropdown.remove();

    await group.find('button:first-child').trigger('click');
    await flushPromises();
    await nextTick();
    expect((panel.element as HTMLElement).style.display).toBe('none');

    wrapper.unmount();
  });
});
