import { getCurrentLocale, i18n, loadLocaleMessages } from '@/locales';
import { beforeEach, describe, expect, it, vi } from 'vitest';

const deferred = vi.hoisted(() => ({
  resolvers: new Map<string, () => void>(),
}));

vi.mock('@mud/foundation/i18n', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@mud/foundation/i18n')>();
  return {
    ...actual,
    getLocaleMessages: vi.fn(
      (lang: string) =>
        new Promise((resolve) => {
          deferred.resolvers.set(lang, () =>
            resolve({ default: { demo: lang } }),
          );
        }),
    ),
  };
});

beforeEach(() => {
  deferred.resolvers.clear();
});

describe('语言包并发加载', () => {
  it('先发后到的旧语言包不得覆盖最新选择的语言', async () => {
    const slowFirst = loadLocaleMessages('en-US');
    const fastSecond = loadLocaleMessages('zh-CN');

    deferred.resolvers.get('zh-CN')?.();
    await fastSecond;
    expect(i18n.global.locale.value).toBe('zh-CN');
    expect(getCurrentLocale()).toBe('zh-CN');

    deferred.resolvers.get('en-US')?.();
    await slowFirst;
    expect(i18n.global.locale.value).toBe('zh-CN');
    expect(getCurrentLocale()).toBe('zh-CN');
  });

  it('最新一次加载正常切换语言与 html lang', async () => {
    const task = loadLocaleMessages('en-US');
    deferred.resolvers.get('en-US')?.();
    await task;

    expect(i18n.global.locale.value).toBe('en-US');
    expect(getCurrentLocale()).toBe('en-US');
    expect(document.documentElement.getAttribute('lang')).toBe('en-US');
  });
});
