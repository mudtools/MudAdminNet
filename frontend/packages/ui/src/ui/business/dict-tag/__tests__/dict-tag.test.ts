import type { DictData } from '@mud/contracts';

import { mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import { DictTag } from '..';

// data.tsx 含 JSX，本包 vitest 未启用 tsx 转换；DictTag 只需颜色映射，这里打桩避免加载
vi.mock('../data', () => ({
  tagTypes: {
    danger: { color: 'error', label: 'danger' },
    default: { color: 'default', label: 'default' },
    primary: { color: 'processing', label: 'primary' },
  },
}));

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
});
