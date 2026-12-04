import type { DeviceIdStorage } from '../storage';

import { describe, expect, it, vi } from 'vitest';

import {
  buildDeviceIdStorageKey,
  buildRememberUsernameStorageKey,
  resolveDeviceId,
} from '../storage';

function createStorage(initial: Record<string, string> = {}): DeviceIdStorage {
  const values = new Map(Object.entries(initial));
  return {
    getItem: (key) => values.get(key) ?? null,
    setItem: (key, value) => {
      values.set(key, value);
    },
  };
}

describe('本机登录存储键', () => {
  it('设备标识按客户端隔离', () => {
    expect(buildDeviceIdStorageKey('mud-admin-2026')).toBe(
      'mud:mud-admin-2026:device-id',
    );
    expect(buildDeviceIdStorageKey('mud-biz-2026')).not.toBe(
      buildDeviceIdStorageKey('mud-admin-2026'),
    );
  });

  it('记住账号按客户端隔离', () => {
    expect(buildRememberUsernameStorageKey('mud-admin-2026')).toBe(
      'mud:mud-admin-2026:remember-username',
    );
  });
});

describe('resolveDeviceId', () => {
  it('复用已存在的设备标识且不重复生成', () => {
    const key = buildDeviceIdStorageKey('mud-admin-2026');
    const storage = createStorage({ [key]: 'pc-cached' });
    const createId = vi.fn(() => 'pc-generated');

    expect(resolveDeviceId(storage, 'mud-admin-2026', createId)).toBe(
      'pc-cached',
    );
    expect(createId).not.toHaveBeenCalled();
    expect(storage.getItem(key)).toBe('pc-cached');
  });

  it('缺失时生成并写回，后续读取复用同一值', () => {
    const key = buildDeviceIdStorageKey('mud-biz-2026');
    const storage = createStorage();

    const first = resolveDeviceId(storage, 'mud-biz-2026');
    expect(first).toMatch(/^pc-/);
    expect(storage.getItem(key)).toBe(first);
    expect(resolveDeviceId(storage, 'mud-biz-2026')).toBe(first);
  });

  it('可注入生成算法，并按 clientId 隔离存储键', () => {
    const storage = createStorage();

    expect(resolveDeviceId(storage, 'mud-admin-2026', () => 'pc-a')).toBe(
      'pc-a',
    );
    expect(resolveDeviceId(storage, 'mud-biz-2026', () => 'pc-b')).toBe('pc-b');
    expect(storage.getItem(buildDeviceIdStorageKey('mud-admin-2026'))).toBe(
      'pc-a',
    );
    expect(storage.getItem(buildDeviceIdStorageKey('mud-biz-2026'))).toBe(
      'pc-b',
    );
  });
});
