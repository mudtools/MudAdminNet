import { mount } from '@vue/test-utils';
import { h } from 'vue';
import { createI18n } from 'vue-i18n';

import { ZH_CORE_MESSAGES } from '@mud/foundation/i18n/zh-core-messages';
import { describe, expect, it, vi } from 'vitest';

import { AppCard } from '..';

const i18n = createI18n({
  legacy: false,
  locale: 'zh-CN',
  messages: { 'zh-CN': ZH_CORE_MESSAGES },
  missingWarn: false,
});
const globalConfig = { plugins: [i18n] };

describe('AppCard', () => {
  it('渲染标题与描述', () => {
    const wrapper = mount(AppCard, {
      props: { description: '应用说明', title: '应用名称' },
      global: globalConfig,
    });

    expect(wrapper.get('h3').text()).toBe('应用名称');
    expect(wrapper.get('p').text()).toBe('应用说明');
  });

  it('禁用态弱化卡片显示', () => {
    const wrapper = mount(AppCard, {
      props: { disabled: true, title: '应用名称' },
      global: globalConfig,
    });
    expect(wrapper.classes()).toContain('opacity-60');
  });

  it('未提供描述时展示占位文案', () => {
    const wrapper = mount(AppCard, {
      props: { title: '应用名称' },
      global: globalConfig,
    });

    expect(wrapper.get('p').text()).toBe('暂无说明');
  });

  it('渲染 action 插槽并保留点击行为', async () => {
    const onClick = vi.fn();
    const wrapper = mount(AppCard, {
      props: { title: '应用名称' },
      global: globalConfig,
      slots: {
        action: () => h('button', { onClick }, '进入应用'),
      },
    });

    await wrapper.get('button').trigger('click');

    expect(onClick).toHaveBeenCalledOnce();
  });
});
