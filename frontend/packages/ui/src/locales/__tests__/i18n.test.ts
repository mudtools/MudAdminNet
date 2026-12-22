// @vitest-environment happy-dom

import { createApp } from 'vue';

import antdEnLocale from 'antdv-next/locale/en_US';
import { describe, expect, it } from 'vitest';

import { createLocaleRuntime } from '../i18n';

describe('locale runtime isolation', () => {
  it('keeps messages and locale state independent between applications', async () => {
    // 本用例只验证运行时隔离，消息由 loadMessages 注入；不加载共享语言包，
    // 否则聚合全部命名空间会超过 5s 超时（与隔离语义无关）。
    const first = createLocaleRuntime({ namespaces: [] });
    const second = createLocaleRuntime({ namespaces: [] });

    await first.setupI18n(createApp({}), {
      defaultLocale: 'en-US',
      loadMessages: async () => ({ label: 'first' }),
      missingWarn: false,
    });
    await second.setupI18n(createApp({}), {
      defaultLocale: 'zh-CN',
      loadMessages: async () => ({ label: 'second' }),
      missingWarn: false,
    });

    expect(first.$t('label')).toBe('first');
    expect(second.$t('label')).toBe('second');
    expect(first.i18n.global.locale.value).toBe('en-US');
    expect(second.i18n.global.locale.value).toBe('zh-CN');

    first.i18n.global.setLocaleMessage('en-US', { label: 'changed' });

    expect(first.$t('label')).toBe('changed');
    expect(second.$t('label')).toBe('second');
  });

  it('自定义 loadMessages 不阻断 Ant Design 语言包联动', async () => {
    const runtime = createLocaleRuntime({ namespaces: [] });

    await runtime.setupI18n(createApp({}), {
      defaultLocale: 'zh-CN',
      loadMessages: async () => ({ label: 'custom' }),
      missingWarn: false,
    });
    expect(runtime.antdLocale.value.locale).not.toBe(antdEnLocale.locale);

    await runtime.loadLocaleMessages('en-US');

    expect(runtime.i18n.global.locale.value).toBe('en-US');
    expect(runtime.antdLocale.value.locale).toBe(antdEnLocale.locale);
    expect(runtime.$t('label')).toBe('custom');
  });
});
