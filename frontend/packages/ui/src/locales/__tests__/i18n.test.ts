// @vitest-environment happy-dom

import { createApp } from 'vue';

import { describe, expect, it } from 'vitest';

import { createLocaleRuntime } from '../i18n';

describe('locale runtime isolation', () => {
  it('keeps messages and locale state independent between applications', async () => {
    const first = createLocaleRuntime();
    const second = createLocaleRuntime();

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
});
