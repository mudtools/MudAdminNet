import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { MemoryStorageDriver } from '../../cache/index.js';
import { PreferenceManager } from '../preferences.js';

describe('PreferenceManager', () => {
  beforeEach(() => {
    localStorage.clear();
  });

  afterEach(() => {
    vi.clearAllTimers();
    vi.useRealTimers();
  });

  it('不同实例的偏好状态互不影响', () => {
    vi.useFakeTimers();
    const admin = new PreferenceManager(new MemoryStorageDriver());
    const biz = new PreferenceManager(new MemoryStorageDriver());

    admin.updatePreferences({ app: { name: '管理端' } });
    biz.updatePreferences({ app: { name: '业务端' } });

    expect(admin.getPreferences().app.name).toBe('管理端');
    expect(biz.getPreferences().app.name).toBe('业务端');
  });

  it('默认驱动在初始化后读取并持久化浏览器偏好', async () => {
    vi.useFakeTimers();
    const first = new PreferenceManager();

    await first.initPreferences({
      namespace: 'admin-test',
      overrides: { theme: { colorPrimary: '#1677ff' } },
    });
    first.updatePreferences({ theme: { colorPrimary: '#1476ff' } });
    await vi.advanceTimersByTimeAsync(200);

    const second = new PreferenceManager();
    await second.initPreferences({
      namespace: 'admin-test',
      overrides: { theme: { colorPrimary: '#1677ff' } },
    });

    expect(second.getPreferences().theme.colorPrimary).toBe('#1476ff');
    expect(
      JSON.parse(localStorage.getItem('admin-test-preferences') || 'null')
        ?.value.theme.colorPrimary,
    ).toBe('#1476ff');
  });
});
