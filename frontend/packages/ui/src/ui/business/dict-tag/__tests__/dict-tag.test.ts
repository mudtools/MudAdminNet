import type { DictData } from '@mud/contracts';

import { mount } from '@vue/test-utils';

import { describe, expect, it } from 'vitest';

import { DictTag, tagSelectOptions, tagTypes } from '..';

const dicts = [
  { dictLabel: '启用', dictValue: '1', listClass: 'primary' },
  { dictLabel: '停用', dictValue: '0', listClass: 'danger' },
] as DictData[];

describe('DictTag', () => {
  it('命中字典项时显示标签与预设颜色', () => {
    const wrapper = mount(DictTag, {
      props: { dicts, value: '1' },
    });

    expect(wrapper.text()).toContain('启用');
    expect(wrapper.find('.ant-tag').exists()).toBe(true);
  });

  it('loading 且字典为空时显示加载态', () => {
    const wrapper = mount(DictTag, {
      props: { dicts: [], loading: true, value: '1' },
    });

    expect(wrapper.find('.ant-spin').exists()).toBe(true);
  });

  it('空字典且非加载态降级显示 fallback，不再永久 loading', () => {
    const wrapper = mount(DictTag, {
      props: { dicts: [], fallback: '未知', value: '9' },
    });

    expect(wrapper.find('.ant-spin').exists()).toBe(false);
    expect(wrapper.text()).toContain('未知');
  });

  it('有字典但未匹配值时使用 fallback', () => {
    const wrapper = mount(DictTag, {
      props: { dicts, fallback: '未匹配', value: 'missing' },
    });

    expect(wrapper.text()).toContain('未匹配');
  });

  it('fallback 支持函数渲染原值', () => {
    const wrapper = mount(DictTag, {
      props: {
        dicts: [],
        fallback: (value: number | string) => `原值 ${value}`,
        value: 'raw',
      },
    });

    expect(wrapper.text()).toContain('原值 raw');
  });

  it('tagSelectOptions 返回带预设颜色的 Tag VNode', () => {
    const options = tagSelectOptions();
    expect(options.length).toBe(Object.keys(tagTypes).length);

    const primary = options.find((item) => item.value === 'primary');
    expect(primary).toBeDefined();
    const wrapper = mount(primary?.label as never);
    expect(wrapper.find('.ant-tag').exists()).toBe(true);
    expect(wrapper.text()).toContain(tagTypes.primary?.label);
  });
});
