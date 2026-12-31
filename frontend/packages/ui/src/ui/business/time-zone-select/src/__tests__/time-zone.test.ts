import { mount } from '@vue/test-utils';
import { createI18n } from 'vue-i18n';

import { ZH_CORE_MESSAGES } from '@mud/foundation/i18n/zh-core-messages';
import { Select } from 'antdv-next';
import { describe, expect, it } from 'vitest';

import TimeZoneSelect from '../index.vue';
import { getTimeZoneLabel, getTimeZoneOptions } from '../time-zone';

const i18n = createI18n({
  legacy: false,
  locale: 'zh-CN',
  messages: { 'zh-CN': ZH_CORE_MESSAGES },
  missingWarn: false,
});
const globalConfig = { plugins: [i18n] };
const t = (key: string, params?: Record<string, unknown>) =>
  i18n.global.t(key, params ?? {}) as string;

describe('时区展示文案', () => {
  it('注入翻译函数时拼接本地化简名与偏移', () => {
    expect(getTimeZoneLabel('Asia/Shanghai', t)).toMatch(
      /^上海 · Asia\/Shanghai（UTC\+08:00）$/,
    );
    expect(getTimeZoneLabel('UTC', t)).toBe('协调世界时 · UTC（UTC+00:00）');
  });

  it('未注入翻译函数或未知时区时退化为 IANA 标识与偏移', () => {
    expect(getTimeZoneLabel('Asia/Shanghai')).toMatch(
      /^Asia\/Shanghai（UTC\+08:00）$/,
    );
    expect(getTimeZoneLabel('Mars/Olympus', t)).toBe('Mars/Olympus');
  });

  it('全量选项覆盖兜底清单且按当前语言渲染标签', () => {
    const options = getTimeZoneOptions(t);
    const shanghai = options.find((item) => item.value === 'Asia/Shanghai');

    expect(shanghai?.label).toContain('上海 · Asia/Shanghai');
    expect(options.some((item) => item.value === 'UTC')).toBe(true);
  });

  it('未知历史值单独成组并回显', () => {
    const wrapper = mount(TimeZoneSelect, {
      global: globalConfig,
      props: { modelValue: 'Custom/Zone' },
    });
    const select = wrapper.findComponent(Select);
    const groups = select.props('options') as {
      label: string;
      options: { label: string; value: string }[];
    }[];

    expect(select.props('placeholder')).toBe('跟随系统默认时区');
    expect(groups[0]?.label).toBe('当前值');
    expect(groups[0]?.options[0]?.value).toBe('Custom/Zone');
  });
});
