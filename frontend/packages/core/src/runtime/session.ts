export interface RuntimeStorage {
  getItem: (key: string) => null | string;
  removeItem: (key: string) => void;
  setItem: (key: string, value: string) => void;
}

export function createMemoryStorage(): RuntimeStorage {
  const values = new Map<string, string>();
  return {
    getItem: (key) => values.get(key) ?? null,
    removeItem: (key) => values.delete(key),
    setItem: (key, value) => values.set(key, value),
  };
}

export class RuntimeSession {
  accessToken: null | string;

  readonly namespace: string;

  private readonly storage: RuntimeStorage;

  private readonly tokenKey: string;

  constructor(namespace: string, storage: RuntimeStorage) {
    this.namespace = namespace;
    this.storage = storage;
    this.tokenKey = `mud:${namespace}:access-token`;
    this.accessToken = storage.getItem(this.tokenKey);
  }

  clear() {
    this.setAccessToken(null);
  }

  setAccessToken(token: null | string) {
    this.accessToken = token;
    if (token) {
      this.storage.setItem(this.tokenKey, token);
    } else {
      this.storage.removeItem(this.tokenKey);
    }
  }
}
