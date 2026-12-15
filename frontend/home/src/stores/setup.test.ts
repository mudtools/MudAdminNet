import { cacheItems, readCachedItem } from '@mud/selectors';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { resetAllStores } from './setup';

const mocks = vi.hoisted(() => ({
  clearSession: vi.fn(),
}));

vi.mock('@/runtime', () => ({
  runtime: { session: { clear: mocks.clearSession } },
}));
vi.mock('@mud/stores', () => ({
  createStoreController: (clearSession: () => void) => ({
    initStores: vi.fn(),
    resetAllStores: clearSession,
  }),
}));

describe('业务端会话重置', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('清理令牌并清空选择器会话缓存', () => {
    cacheItems('admin-user', [{ key: '1', label: '上一个账号' }]);

    resetAllStores();

    expect(mocks.clearSession).toHaveBeenCalledOnce();
    expect(readCachedItem('admin-user', '1')).toBeUndefined();
  });
});
