import { beforeEach, describe, expect, it, vi } from 'vitest';

import { LocalStorageDriver } from '../local-storage-driver';
import { StorageManager } from '../storage-manager';

describe('LocalStorageDriver', () => {
  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
  });

  it('读写、覆盖、删除、枚举与清空', async () => {
    const driver = new LocalStorageDriver();
    await driver.setItem('a', { value: 1 });
    await driver.setItem('b', [1, 2]);
    expect(await driver.getItem('a')).toEqual({ value: 1 });
    expect(await driver.getItem('missing')).toBeNull();

    await driver.setItem('a', { value: 2 });
    expect(await driver.getItem('a')).toEqual({ value: 2 });
    expect((await driver.keys()).sort()).toEqual(['a', 'b']);

    await driver.removeItem('a');
    expect(await driver.getItem('a')).toBeNull();
    await driver.clear();
    expect(await driver.keys()).toEqual([]);
  });

  it('损坏的 JSON 自动清除并返回 null', async () => {
    localStorage.setItem('broken', '{not-json');
    const driver = new LocalStorageDriver();

    expect(await driver.getItem('broken')).toBeNull();
    expect(localStorage.getItem('broken')).toBeNull();
  });

  it('sessionStorage 驱动与 localStorage 隔离', async () => {
    const driver = new LocalStorageDriver({ storageType: 'sessionStorage' });
    await driver.setItem('k', 'v');

    expect(sessionStorage.getItem('k')).toBe('"v"');
    expect(localStorage.getItem('k')).toBeNull();
    expect(await driver.getItem('k')).toBe('v');
  });

  it('非浏览器环境下构造即抛出明确错误', () => {
    vi.stubGlobal('window', undefined);
    try {
      expect(() => new LocalStorageDriver()).toThrow(
        'LocalStorageDriver is not available in non-browser environments',
      );
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it('StorageManager 在无 localStorage 环境回退内存驱动', async () => {
    vi.stubGlobal('window', undefined);
    try {
      const manager = new StorageManager({ prefix: 'fallback' });
      await manager.setItem('k', 1);
      expect(await manager.getItem('k')).toBe(1);
      expect(await manager.keys()).toEqual(['k']);
    } finally {
      vi.unstubAllGlobals();
    }
  });
});
