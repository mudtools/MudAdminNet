/* eslint-disable vue/one-component-per-file */
import type { PreferencesExtension } from '../types';

import { createApp } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { MemoryStorageDriver } from '../../cache/index.js';
import { defaultPreferences } from '../config.js';
import { preferenceManagerKey, usePreferenceManager } from '../context.js';
import { PreferenceManager } from '../preferences.js';
import { usePreferences } from '../use-preferences.js';

function createExtension(): PreferencesExtension {
  return {
    fields: [
      { component: 'input', defaultValue: 'a', key: 'nick', label: '昵称' },
      {
        component: 'number',
        componentProps: { max: 10, min: 0, step: 0.5 },
        defaultValue: 1,
        key: 'count',
        label: '数量',
      },
      {
        component: 'select',
        defaultValue: 'x',
        key: 'mode',
        label: '模式',
        options: [
          { label: 'X', value: 'x' },
          { label: 'Y', value: 'y' },
        ],
      },
      { component: 'switch', defaultValue: false, key: 'flag', label: '开关' },
    ],
    tabLabel: '测试',
  } as unknown as PreferencesExtension;
}

describe('usePreferences 响应式与上下文', () => {
  beforeEach(() => {
    localStorage.clear();
  });

  afterEach(() => {
    vi.clearAllTimers();
    vi.useRealTimers();
  });

  it('更新与重置偏好后 app 快照仍保持响应式', async () => {
    vi.useFakeTimers();
    const manager = new PreferenceManager(new MemoryStorageDriver());
    await manager.initPreferences({
      namespace: 'reactive-test',
      overrides: { app: { name: '初始名称' }, theme: { mode: 'light' } },
    });
    const prefs = usePreferences(manager);
    expect(prefs.app.name).toBe('初始名称');
    expect(prefs.isDark.value).toBe(false);

    manager.updatePreferences({
      app: { name: '更新名称', locale: 'en-US' },
      theme: { mode: 'dark' },
    });

    expect(prefs.app.name).toBe('更新名称');
    expect(prefs.locale.value).toBe('en-US');
    expect(prefs.isDark.value).toBe(true);

    await manager.resetPreferences();
    expect(prefs.app.name).toBe('初始名称');
    expect(prefs.theme.value).toBe('light');
    manager.dispose();
  });

  it('初始化晚于 usePreferences 调用时扩展与差异仍可感知', async () => {
    vi.useFakeTimers();
    const manager = new PreferenceManager(new MemoryStorageDriver());
    const prefs = usePreferences(manager);
    expect(prefs.preferencesExtension.value).toBeNull();

    await manager.initPreferences({
      extension: createExtension(),
      namespace: 'late-init-test',
    });
    expect(prefs.preferencesExtension.value?.tabLabel).toBe('测试');

    manager.updatePreferences({ app: { name: '晚初始化后更新' } });
    expect(prefs.app.name).toBe('晚初始化后更新');
    expect(prefs.diffPreference.value).toMatchObject({
      app: { name: '晚初始化后更新' },
    });
    manager.dispose();
  });

  it('全局快捷键开关以只读 ref 形式稳定返回', async () => {
    vi.useFakeTimers();
    const manager = new PreferenceManager(new MemoryStorageDriver());
    await manager.initPreferences({ namespace: 'shortcut-test' });
    const prefs = usePreferences(manager);

    expect(prefs.globalEscapeShortcutKey.value).toBe(false);
    expect(prefs.globalSearchShortcutKey.value).toBe(true);
    expect(prefs.globalLogoutShortcutKey.value).toBe(true);
    expect(prefs.globalLockScreenShortcutKey.value).toBe(true);
    manager.dispose();
  });

  it('usePreferenceManager 从 provide 读取，缺失时给出明确错误', () => {
    const manager = new PreferenceManager(new MemoryStorageDriver());
    const app = createApp({ render: () => null });
    app.provide(preferenceManagerKey, manager);
    expect(app.runWithContext(() => usePreferenceManager())).toBe(manager);

    const emptyApp = createApp({ render: () => null });
    expect(() => emptyApp.runWithContext(() => usePreferenceManager())).toThrow(
      '偏好管理器未由应用组合根提供',
    );
    manager.dispose();
  });

  it('自定义扩展偏好按字段类型校验并丢弃非法值', async () => {
    vi.useFakeTimers();
    const manager = new PreferenceManager(new MemoryStorageDriver());
    await manager.initPreferences({
      extension: createExtension(),
      namespace: 'custom-test',
    });
    expect(manager.getCustomPreferences()).toEqual({
      count: 1,
      flag: false,
      mode: 'x',
      nick: 'a',
    });

    manager.updateCustomPreferences({
      count: 11,
      flag: 'yes',
      mode: 'z',
      nick: 123,
    });
    expect(manager.getCustomPreferences()).toEqual({
      count: 1,
      flag: false,
      mode: 'x',
      nick: 'a',
    });

    manager.updateCustomPreferences({
      count: 2.5,
      flag: true,
      mode: 'y',
      nick: 'b',
    });
    expect(manager.getCustomPreferences()).toEqual({
      count: 2.5,
      flag: true,
      mode: 'y',
      nick: 'b',
    });
    manager.dispose();
  });
});

describe('PreferenceManager 生命周期与缓存健壮性', () => {
  beforeEach(() => {
    localStorage.clear();
  });

  afterEach(() => {
    vi.clearAllTimers();
    vi.useRealTimers();
  });

  it('不污染默认配置，且实例之间的嵌套对象相互隔离', async () => {
    vi.useFakeTimers();
    const admin = new PreferenceManager(new MemoryStorageDriver());
    const biz = new PreferenceManager(new MemoryStorageDriver());
    admin.updatePreferences({ app: { name: '管理端' } });
    biz.updatePreferences({ app: { name: '业务端' } });

    expect(admin.getPreferences().app.name).toBe('管理端');
    expect(biz.getPreferences().app.name).toBe('业务端');
    expect(defaultPreferences.app.name).not.toBe('管理端');
    expect(defaultPreferences.app.name).not.toBe('业务端');
    admin.dispose();
    biz.dispose();
  });

  it('dispose 取消待执行的防抖保存并停止监听', async () => {
    vi.useFakeTimers();
    const driver = new MemoryStorageDriver();
    const manager = new PreferenceManager(driver);
    await manager.initPreferences({ namespace: 'dispose-test' });
    manager.updatePreferences({ theme: { colorPrimary: '#000000' } });
    manager.dispose();
    await vi.advanceTimersByTimeAsync(300);

    const stored = (await driver.getItem(
      'dispose-test-preferences',
    )) as null | {
      value?: { theme?: { colorPrimary?: string } };
    };
    expect(stored?.value?.theme?.colorPrimary).not.toBe('#000000');
  });

  it('并发调用 initPreferences 只初始化一次且不互相覆盖', async () => {
    vi.useFakeTimers();
    const manager = new PreferenceManager(new MemoryStorageDriver());
    const first = manager.initPreferences({
      namespace: 'concurrent-test',
      overrides: { app: { name: '第一次' } },
    });
    const second = manager.initPreferences({
      namespace: 'concurrent-test',
      overrides: { app: { name: '第二次' } },
    });
    await Promise.all([first, second]);

    expect(manager.getPreferences().app.name).toBe('第一次');
    manager.dispose();
  });

  it('缓存损坏时回退默认值且不抛错', async () => {
    vi.useFakeTimers();
    localStorage.setItem('corrupt-preferences', '{not-json');
    const manager = new PreferenceManager();
    await expect(
      manager.initPreferences({ namespace: 'corrupt' }),
    ).resolves.toBeUndefined();
    expect(manager.getPreferences().app.layout).toBe(
      defaultPreferences.app.layout,
    );
    manager.dispose();
  });
});
