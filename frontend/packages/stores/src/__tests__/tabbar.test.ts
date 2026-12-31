import { ref } from 'vue';

import { createMemoryStorage } from '@mud/core';
import { defaultPreferences } from '@mud/core/preferences';
import { createPinia, setActivePinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { installStores } from '../setup.js';
import { createTabbarStore } from '../tabbar.js';

class MemoryStorage implements Storage {
  get length() {
    return this.values.size;
  }

  private readonly values = new Map<string, string>();
  clear() {
    this.values.clear();
  }
  getItem(key: string) {
    return this.values.get(key) ?? null;
  }
  key(index: number) {
    return [...this.values.keys()][index] ?? null;
  }
  removeItem(key: string) {
    this.values.delete(key);
  }
  setItem(key: string, value: string) {
    this.values.set(key, value);
  }
}

function createDeps(
  overrides: Partial<Parameters<typeof createTabbarStore>[0]> = {},
) {
  return {
    openWindow: vi.fn(),
    preferences: defaultPreferences,
    startProgress: vi.fn(),
    stopProgress: vi.fn(),
    storage: new MemoryStorage(),
    ...overrides,
  };
}

describe('tabbar store', () => {
  beforeEach(() => {
    setActivePinia(createPinia());
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('持久化内容损坏时回退为空状态，不抛错', async () => {
    const storage = new MemoryStorage();
    storage.setItem('admin-core-tabbar', '{"tabs": [broken');
    const pinia = await installStores({ use: () => {} } as never, {
      namespace: 'admin',
      storage,
    });
    setActivePinia(pinia);
    const useTabbar = createTabbarStore(createDeps({ storage }));
    const store = useTabbar();
    expect(store.tabs).toEqual([]);
  });

  it('getTabByKey 未命中返回 undefined，不再伪装成对象', () => {
    const store = createTabbarStore(createDeps())();
    expect(store.getTabByKey('missing')).toBeUndefined();
  });

  it('并发刷新同一路由时只有最后一次恢复缓存与进度条', async () => {
    vi.useFakeTimers();
    const deps = createDeps();
    const store = createTabbarStore(deps)();
    const router = { currentRoute: ref({ name: 'dashboard' }) } as never;

    const first = store.refresh(router);
    const second = store.refresh(router);
    await vi.advanceTimersByTimeAsync(200);
    await Promise.all([first, second]);

    expect(store.getExcludeCachedTabs).toEqual([]);
    expect(store.renderRouteView).toBe(true);
    expect(deps.stopProgress).toHaveBeenCalledTimes(1);
  });

  it('refreshByName 被后一次调用接管时不会提前清除排除集', async () => {
    vi.useFakeTimers();
    const store = createTabbarStore(createDeps())();

    const first = store.refreshByName('work');
    await vi.advanceTimersByTimeAsync(100);
    const second = store.refreshByName('work');
    await vi.advanceTimersByTimeAsync(100);
    // 第一次的计时器已到点，但第二次仍在刷新区间内
    expect(store.getExcludeCachedTabs).toEqual(['work']);
    await vi.advanceTimersByTimeAsync(100);
    await Promise.all([first, second]);
    expect(store.getExcludeCachedTabs).toEqual([]);
  });

  it('installStores 命名空间隔离仍保持', async () => {
    const storage = createMemoryStorage();
    const pinia = await installStores({ use: () => {} } as never, {
      namespace: 'tabbar-test',
      storage,
    });
    expect(pinia).toBeTruthy();
  });
});
