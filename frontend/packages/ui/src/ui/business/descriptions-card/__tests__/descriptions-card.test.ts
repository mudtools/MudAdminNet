import { mount } from '@vue/test-utils';
import { createI18n } from 'vue-i18n';

import { ZH_CORE_MESSAGES } from '@mud/foundation/i18n/zh-core-messages';
import { describe, expect, it } from 'vitest';

import { DescriptionsCard } from '..';

const i18n = createI18n({
  legacy: false,
  locale: 'zh-CN',
  messages: { 'zh-CN': ZH_CORE_MESSAGES },
  missingWarn: false,
});
const globalConfig = { plugins: [i18n] };

describe('DescriptionsCard', () => {
  it('渲染标题、描述与详情项', () => {
    const wrapper = mount(DescriptionsCard, {
      global: globalConfig,
      props: {
        column: 1,
        description: '应用基础信息',
        items: [
          { content: '测试应用', key: 'name', label: '应用名称' },
          { content: '已发布', key: 'status', label: '状态' },
        ],
        size: 'small',
        title: '应用详情',
      },
    });

    expect(wrapper.text()).toContain('应用详情');
    expect(wrapper.text()).toContain('应用基础信息');
    expect(wrapper.text()).toContain('应用名称');
    expect(wrapper.text()).toContain('测试应用');
    expect(wrapper.text()).toContain('已发布');
  });

  it('无详情项时展示空态文案', () => {
    const wrapper = mount(DescriptionsCard, {
      global: globalConfig,
      props: { emptyText: '暂无详情' },
    });

    expect(wrapper.text()).toContain('暂无详情');
  });

  it('未传 emptyText 时使用通用空态文案', () => {
    const wrapper = mount(DescriptionsCard, { global: globalConfig });

    expect(wrapper.text()).toContain('暂无数据');
  });

  it('加载时展示加载态而非空态', () => {
    const wrapper = mount(DescriptionsCard, {
      global: globalConfig,
      props: { loading: true },
    });

    expect(wrapper.find('.ant-spin-spinning').exists()).toBe(true);
    expect(wrapper.text()).not.toContain('暂无数据');
  });

  it('加载失败时展示错误而不渲染详情项', () => {
    const wrapper = mount(DescriptionsCard, {
      global: globalConfig,
      props: {
        error: '详情加载失败',
        items: [{ content: '测试应用', key: 'name', label: '应用名称' }],
      },
    });

    expect(wrapper.text()).toContain('详情加载失败');
    expect(wrapper.text()).not.toContain('测试应用');
  });
});
