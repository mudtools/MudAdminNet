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

  it('初始化时应以构建配置覆盖历史品牌缓存', async () => {
    vi.useFakeTimers();
    const first = new PreferenceManager();
    await first.initPreferences({
      namespace: 'brand-test',
      overrides: {
        app: { defaultAvatar: '/old-avatar.svg', name: '旧名称' },
        logo: { source: '' },
        theme: { colorPrimary: '#1677ff' },
      },
    });
    first.updatePreferences({
      app: { defaultAvatar: '/stale-avatar.svg', name: '缓存旧名称' },
      logo: { source: '/old-logo.svg' },
      theme: { colorPrimary: '#1476ff' },
    });
    await vi.advanceTimersByTimeAsync(200);

    const second = new PreferenceManager();
    await second.initPreferences({
      namespace: 'brand-test',
      overrides: {
        app: { defaultAvatar: '/new-avatar.svg', name: 'MudAdmin.net 管理端' },
        logo: { source: '/mud.svg' },
      },
    });

    expect(second.getPreferences().app.name).toBe('MudAdmin.net 管理端');
    // 默认头像是构建期静态资源地址，历史缓存里的旧地址会 404（全站头像裂图）
    expect(second.getPreferences().app.defaultAvatar).toBe('/new-avatar.svg');
    expect(second.getPreferences().logo.source).toBe('/mud.svg');
    expect(second.getPreferences().logo.sourceDark).toBe('/mud.svg');
    expect(second.getPreferences().theme.colorPrimary).toBe('#1476ff');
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
