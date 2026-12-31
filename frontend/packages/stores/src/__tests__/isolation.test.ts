import { createApp as createVueApp, nextTick } from 'vue';

import { createMemoryStorage, RuntimeSession } from '@mud/core';
import { defaultPreferences } from '@mud/core/preferences';
import { createPinia, defineStore, setActivePinia } from 'pinia';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { createAccessStore } from '../access.js';
import { useDictStore } from '../dict.js';
import { useGlobalLoadingStore } from '../loading.js';
import { installStores, resetPiniaStores } from '../setup.js';
import { createTabbarStore } from '../tabbar.js';
import { useUserStore } from '../user.js';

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

function createApp() {
  return createVueApp({});
}

function createTab(name: string) {
  return {
    fullPath: `/${name}`,
    matched: [],
    meta: { title: name },
    name,
    path: `/${name}`,
  } as any;
}

describe('shared stores', () => {
  beforeEach(() => {
    setActivePinia(createPinia());
  });

  it('keeps access tokens bound to their runtime sessions', () => {
    const storageA = createMemoryStorage();
    const storageB = createMemoryStorage();
    const sessionA = new RuntimeSession('admin', storageA);
    const sessionB = new RuntimeSession('biz', storageB);
    const useAccessA = createAccessStore(sessionA);
    const useAccessB = createAccessStore(sessionB);

    setActivePinia(createPinia());
    const accessA = useAccessA();
    accessA.setAccessToken('admin-token');

    setActivePinia(createPinia());
    const accessB = useAccessB();

    expect(accessA.accessToken).toBe('admin-token');
    expect(accessB.accessToken).toBeNull();
    expect(storageA.getItem('mud:admin:access-token')).toBe('admin-token');
    expect(storageB.getItem('mud:biz:access-token')).toBeNull();
  });

  it('isolates user, dictionary and loading state between Pinia instances', () => {
    setActivePinia(createPinia());
    const userA = useUserStore();
    const dictA = useDictStore();
    const loadingA = useGlobalLoadingStore();
    userA.setUserRoles(['admin']);
    dictA.setDictInfo('status', []);
    loadingA.globalLoading = true;

    setActivePinia(createPinia());
    const userB = useUserStore();
    const dictB = useDictStore();
    const loadingB = useGlobalLoadingStore();

    expect(userB.userRoles).toEqual([]);
    expect(dictB.getDictOptions('status')).toEqual([]);
    expect(loadingB.globalLoading).toBe(false);
  });

  it('persists global stores under application namespaces', async () => {
    const storage = createMemoryStorage();
    const session = new RuntimeSession('test', storage);
    const useAccess = createAccessStore(session);
    const adminPinia = await installStores(createApp(), {
      namespace: 'admin',
      storage,
    });

    setActivePinia(adminPinia);
    useAccess().setAccessCodes(['admin:read']);
    await nextTick();

    const bizPinia = await installStores(createApp(), {
      namespace: 'biz',
      storage,
    });
    setActivePinia(bizPinia);
    useAccess().setAccessCodes(['biz:read']);
    await nextTick();

    expect(storage.getItem('admin-core-access')).toContain('admin:read');
    expect(storage.getItem('biz-core-access')).toContain('biz:read');
  });

  it('persists tabbar state under application namespaces', async () => {
    const appStorage = createMemoryStorage();
    const tabStorageA = new MemoryStorage();
    const tabStorageB = new MemoryStorage();
    const piniaA = await installStores(createApp(), {
      namespace: 'admin',
      storage: appStorage,
    });
    const useTabbarA = createTabbarStore({
      openWindow: vi.fn(),
      preferences: defaultPreferences,
      startProgress: vi.fn(),
      stopProgress: vi.fn(),
      storage: tabStorageA,
    });

    setActivePinia(piniaA);
    useTabbarA().addTab(createTab('dashboard'));
    await nextTick();

    const piniaB = await installStores(createApp(), {
      namespace: 'biz',
      storage: appStorage,
    });
    const useTabbarB = createTabbarStore({
      openWindow: vi.fn(),
      preferences: defaultPreferences,
      startProgress: vi.fn(),
      stopProgress: vi.fn(),
      storage: tabStorageB,
    });

    setActivePinia(piniaB);
    useTabbarB().addTab(createTab('workspace'));
    await nextTick();

    expect(tabStorageA.getItem('admin-core-tabbar')).toContain('dashboard');
    expect(tabStorageA.getItem('biz-core-tabbar')).toBeNull();
    expect(tabStorageB.getItem('biz-core-tabbar')).toContain('workspace');
    expect(tabStorageB.getItem('admin-core-tabbar')).toBeNull();
  });

  it('锁屏口令即锁屏状态，校验与解锁共用同一数据源', () => {
    const session = new RuntimeSession('lock', createMemoryStorage());
    const useAccess = createAccessStore(session);
    setActivePinia(createPinia());
    const access = useAccess();

    expect(access.isLockScreen).toBe(false);
    access.lockScreen('secret');
    expect(access.isLockScreen).toBe(true);
    expect(access.verifyLockScreenPassword('wrong')).toBe(false);
    expect(access.verifyLockScreenPassword('secret')).toBe(true);
    access.unlockScreen();
    expect(access.isLockScreen).toBe(false);
    expect(access.verifyLockScreenPassword('secret')).toBe(false);
  });

  it('setup store 抛错不得中断整轮重置', async () => {
    const pinia = await installStores(createApp(), {
      namespace: 'probe',
      storage: createMemoryStorage(),
    });
    setActivePinia(pinia);
    // 先注册未实现 $reset 的 setup store：pinia 会对它抛错，后续 store 仍须被重置
    const useBroken = defineStore('probe-setup-without-reset', () => ({
      flag: true,
    }));
    useBroken();
    const useProbe = defineStore('probe-options', {
      state: () => ({ token: 'initial' }),
    });
    const probe = useProbe();
    probe.token = 'changed';

    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {});
    expect(() => resetPiniaStores(pinia)).not.toThrow();
    expect(probe.token).toBe('initial');
    expect(warn).toHaveBeenCalledOnce();
    warn.mockRestore();
  });
});
