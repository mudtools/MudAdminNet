import { afterEach, describe, expect, it, vi } from 'vitest';

import { MemoryStorageDriver } from '../../cache/index.js';
import { PreferenceManager } from '../preferences.js';

describe('PreferenceManager', () => {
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
});
