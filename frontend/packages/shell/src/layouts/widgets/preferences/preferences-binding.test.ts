import type { Preferences } from '@mud/core/preferences';

import { reactive } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import { createPreferenceBinder } from './preferences-binding';

function createPreferences() {
  const preferences = reactive({
    app: {
      colorGrayMode: false,
      layout: 'sidebar-nav',
      locale: 'zh-CN',
    },
    theme: {
      mode: 'light',
    },
  }) as unknown as Preferences;
  return preferences;
}

describe('createPreferenceBinder', () => {
  it('读取当前偏好，写入时只提交发生变化的字段补丁', () => {
    const preferences = createPreferences();
    const updatePreferences = vi.fn();
    const bind = createPreferenceBinder(preferences, updatePreferences);

    const layout = bind('app', 'layout');
    expect(layout.value).toBe('sidebar-nav');

    layout.value = 'header-mixed-nav';

    expect(updatePreferences).toHaveBeenCalledTimes(1);
    expect(updatePreferences).toHaveBeenCalledWith({
      app: { layout: 'header-mixed-nav' },
    });
  });

  it('偏好对象变化后绑定值同步刷新', () => {
    const preferences = createPreferences();
    const bind = createPreferenceBinder(preferences, vi.fn());
    const mode = bind('theme', 'mode');

    expect(mode.value).toBe('light');
    preferences.theme.mode = 'dark';
    expect(mode.value).toBe('dark');
  });

  it('不同字段绑定互不影响', () => {
    const preferences = createPreferences();
    const updatePreferences = vi.fn();
    const bind = createPreferenceBinder(preferences, updatePreferences);
    const locale = bind('app', 'locale');
    const gray = bind('app', 'colorGrayMode');

    locale.value = 'en-US';
    gray.value = true;

    expect(updatePreferences).toHaveBeenNthCalledWith(1, {
      app: { locale: 'en-US' },
    });
    expect(updatePreferences).toHaveBeenNthCalledWith(2, {
      app: { colorGrayMode: true },
    });
  });
});
