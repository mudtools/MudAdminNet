import { cacheItems, readCachedItem } from '@mud/selectors';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { resetAllStores } from '../setup';

const mocks = vi.hoisted(() => ({
  clearSession: vi.fn(),
  resetPiniaStores: vi.fn(),
  resetRoutes: vi.fn(),
}));

vi.mock('@/runtime', () => ({
  runtime: { session: { clear: mocks.clearSession } },
}));
vi.mock('@/router', () => ({ resetRoutes: mocks.resetRoutes }));
vi.mock('@mud/stores', () => ({
  installStores: vi.fn(),
  resetPiniaStores: mocks.resetPiniaStores,
}));

describe('管理端会话重置', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('清理令牌、动态路由并清空选择器会话缓存', async () => {
    cacheItems('admin-user', [{ key: '1', label: '上一个账号' }]);

    await resetAllStores();

    expect(mocks.clearSession).toHaveBeenCalledOnce();
    expect(mocks.resetRoutes).toHaveBeenCalledOnce();
    expect(mocks.resetPiniaStores).toHaveBeenCalledOnce();
    expect(readCachedItem('admin-user', '1')).toBeUndefined();
  });
});
