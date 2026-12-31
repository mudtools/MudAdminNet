import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { IndexedDBDriver } from '../indexeddb-driver';

type Listener = () => void;

class FakeRequest {
  error: unknown = null;
  listeners = new Map<string, Listener[]>();
  result: unknown = undefined;
  addEventListener(type: string, listener: Listener) {
    const list = this.listeners.get(type) ?? [];
    list.push(listener);
    this.listeners.set(type, list);
  }
  fire(type: string) {
    queueMicrotask(() => {
      for (const listener of this.listeners.get(type) ?? []) {
        listener();
      }
    });
  }
}

class FakeTransaction extends FakeRequest {
  constructor(private readonly store: FakeObjectStore) {
    super();
  }
  objectStore() {
    return this.store;
  }
}

class FakeObjectStore {
  data = new Map<string, unknown>();
  clear() {
    this.data.clear();
    return new FakeRequest();
  }
  delete(key: string) {
    this.data.delete(key);
    return new FakeRequest();
  }
  get(key: string) {
    const request = new FakeRequest();
    request.result = this.data.get(key);
    request.fire('success');
    return request;
  }
  getAllKeys() {
    const request = new FakeRequest();
    request.result = [...this.data.keys()];
    request.fire('success');
    return request;
  }
  put(value: unknown, key: string) {
    this.data.set(key, value);
    return new FakeRequest();
  }
}

class FakeIDBFactory {
  databases = new Map<string, FakeObjectStore>();
  failNextOpen = false;

  open(name: string) {
    const request = new FakeRequest();
    const store = this.databases.get(name) ?? new FakeObjectStore();
    this.databases.set(name, store);
    const db = {
      createObjectStore: vi.fn(),
      objectStoreNames: { contains: () => true },
      transaction: () => {
        const tx = new FakeTransaction(store);
        queueMicrotask(() => {
          for (const listener of tx.listeners.get('complete') ?? []) {
            listener();
          }
        });
        return tx;
      },
    };
    queueMicrotask(() => {
      if (this.failNextOpen) {
        this.failNextOpen = false;
        request.error = new Error('open failed');
        for (const listener of request.listeners.get('error') ?? []) {
          listener();
        }
        return;
      }
      request.result = db;
      for (const listener of request.listeners.get('success') ?? []) {
        listener();
      }
    });
    return request;
  }
}

describe('IndexedDBDriver', () => {
  let factory: FakeIDBFactory;

  beforeEach(() => {
    factory = new FakeIDBFactory();
    vi.stubGlobal('indexedDB', factory);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('懒初始化后支持读写、枚举、删除与清空', async () => {
    const driver = new IndexedDBDriver({ dbName: 'test-db' });
    await driver.setItem('k1', { a: 1 });
    await driver.setItem('k2', 'v2');

    expect(await driver.getItem('k1')).toEqual({ a: 1 });
    expect(await driver.getItem('missing')).toBeNull();
    expect((await driver.keys()).sort()).toEqual(['k1', 'k2']);

    await driver.removeItem('k1');
    expect(await driver.getItem('k1')).toBeNull();

    await driver.clear();
    expect(await driver.keys()).toEqual([]);
    expect(factory.databases.get('test-db')?.data.size).toBe(0);
  });

  it('打开数据库失败后下次调用可重试', async () => {
    factory.failNextOpen = true;
    const driver = new IndexedDBDriver({ dbName: 'retry-db' });

    await expect(driver.getItem('k')).rejects.toThrow('open failed');
    await expect(driver.setItem('k', 'v')).resolves.toBeUndefined();
    expect(await driver.getItem('k')).toBe('v');
  });
});
