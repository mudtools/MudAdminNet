import { describe, expect, it } from 'vitest';

import { createMemoryStorage, RuntimeSession } from '../session.js';

describe('RuntimeSession 令牌持久化', () => {
  it('登录结果里的四个字段一起落地并可跨实例恢复', () => {
    const storage = createMemoryStorage();
    const session = new RuntimeSession('admin-1.0.0-dev', storage);

    session.applyLoginResult({
      access_token: 'access-1',
      expire_in: 1800,
      refresh_expire_in: 28800,
      refresh_token: 'refresh-1',
    });

    expect(storage.getItem('mud:admin-1.0.0-dev:access-token')).toBe(
      'access-1',
    );
    expect(storage.getItem('mud:admin-1.0.0-dev:refresh-token')).toBe(
      'refresh-1',
    );
    expect(
      Number(storage.getItem('mud:admin-1.0.0-dev:access-expires-at')),
    ).toBeGreaterThan(Date.now());
    expect(
      Number(storage.getItem('mud:admin-1.0.0-dev:refresh-expires-at')),
    ).toBeGreaterThan(Date.now());

    // 刷新页面 = 新实例读同一份存储
    const restored = new RuntimeSession('admin-1.0.0-dev', storage);
    expect(restored.accessToken).toBe('access-1');
    expect(restored.refreshToken).toBe('refresh-1');
    expect(restored.needsRefresh()).toBe(false);
    expect(restored.hasValidRefreshToken()).toBe(true);
  });

  it('临近过期才需要续期，且提前量与有效期成正比地按毫秒判断', () => {
    const session = new RuntimeSession('ns', createMemoryStorage());
    session.applyLoginResult({
      access_token: 'a',
      expire_in: 30,
      refresh_expire_in: 3600,
      refresh_token: 'r',
    });

    // 30 秒后到期 < 60 秒提前量 → 需要续期
    expect(session.needsRefresh()).toBe(true);
    // 提前量调小到 1 秒后，则还不需要
    expect(session.needsRefresh(Date.now(), 1_000)).toBe(false);
  });

  it('没有 refresh_token 时不续期（等价于旧行为，交给 401 处理）', () => {
    const session = new RuntimeSession('ns', createMemoryStorage());
    session.applyLoginResult({ access_token: 'a', expire_in: 1 });

    expect(session.hasValidRefreshToken()).toBe(false);
    expect(session.needsRefresh()).toBe(false);
  });

  it('有效期未知的老会话不主动续期', () => {
    const storage = createMemoryStorage();
    storage.setItem('mud:ns:access-token', 'legacy');
    storage.setItem('mud:ns:refresh-token', 'legacy-refresh');

    const session = new RuntimeSession('ns', storage);
    expect(session.accessToken).toBe('legacy');
    expect(session.needsRefresh()).toBe(false);
  });

  it('clear 清掉全部令牌键，避免残留旧身份', () => {
    const storage = createMemoryStorage();
    const session = new RuntimeSession('ns', storage);
    session.applyLoginResult({
      access_token: 'a',
      expire_in: 1800,
      refresh_expire_in: 3600,
      refresh_token: 'r',
    });

    session.clear();

    expect(session.accessToken).toBeNull();
    expect(session.refreshToken).toBeNull();
    expect(session.accessExpiresAt).toBeNull();
    expect(storage.getItem('mud:ns:access-token')).toBeNull();
    expect(storage.getItem('mud:ns:refresh-token')).toBeNull();
    expect(storage.getItem('mud:ns:access-expires-at')).toBeNull();
    expect(storage.getItem('mud:ns:refresh-expires-at')).toBeNull();
  });

  it('同一令牌重复回写不会清掉已记录的有效期', () => {
    const session = new RuntimeSession('ns', createMemoryStorage());
    session.applyLoginResult({
      access_token: 'a',
      expire_in: 1800,
      refresh_token: 'r',
      refresh_expire_in: 3600,
    });
    const expiresAt = session.accessExpiresAt;

    session.setAccessToken('a');

    expect(session.accessExpiresAt).toBe(expiresAt);
  });

  it('syncFromStorage 能感知其他标签轮换后的令牌', () => {
    const storage = createMemoryStorage();
    const tabA = new RuntimeSession('ns', storage);
    tabA.applyLoginResult({
      access_token: 'a1',
      expire_in: 1800,
      refresh_expire_in: 3600,
      refresh_token: 'r1',
    });

    const tabB = new RuntimeSession('ns', storage);
    expect(tabB.syncFromStorage()).toBe(false);

    tabA.applyLoginResult({
      access_token: 'a2',
      expire_in: 1800,
      refresh_expire_in: 3600,
      refresh_token: 'r2',
    });

    expect(tabB.syncFromStorage()).toBe(true);
    expect(tabB.accessToken).toBe('a2');
    expect(tabB.refreshToken).toBe('r2');
  });

  it('applyRemoteTokens 覆盖本端令牌且不修改广播内容', () => {
    const storage = createMemoryStorage();
    const session = new RuntimeSession('ns', storage);
    session.applyLoginResult({
      access_token: 'a1',
      expire_in: 1800,
      refresh_expire_in: 3600,
      refresh_token: 'r1',
    });

    session.applyRemoteTokens({
      access_token: 'a2',
      expire_in: 1800,
      refresh_expire_in: 3600,
      refresh_token: 'r2',
    });

    expect(session.accessToken).toBe('a2');
    expect(session.refreshToken).toBe('r2');
    expect(storage.getItem('mud:ns:access-token')).toBe('a2');
    expect(session.needsRefresh()).toBe(false);
  });

  it('非法或非正的有效期不写过期时间（交由服务端裁决）', () => {
    const storage = createMemoryStorage();
    const session = new RuntimeSession('ns', storage);

    session.applyLoginResult({
      access_token: 'a',
      expire_in: -1,
      refresh_expire_in: Number.NaN,
      refresh_token: 'r',
    });

    expect(session.accessExpiresAt).toBeNull();
    expect(session.refreshExpiresAt).toBeNull();
    expect(storage.getItem('mud:ns:access-expires-at')).toBeNull();
    expect(session.needsRefresh()).toBe(false);
    expect(session.hasValidRefreshToken()).toBe(true);
  });

  it('clear 幂等：令牌已为空时仍清掉存储里残留的过期时间', () => {
    const storage = createMemoryStorage();
    storage.setItem('mud:ns:access-expires-at', String(Date.now() + 60_000));
    storage.setItem('mud:ns:refresh-expires-at', String(Date.now() + 60_000));
    const session = new RuntimeSession('ns', storage);
    expect(session.accessToken).toBeNull();
    expect(session.accessExpiresAt).not.toBeNull();

    session.clear();

    expect(session.accessExpiresAt).toBeNull();
    expect(session.refreshExpiresAt).toBeNull();
    expect(storage.getItem('mud:ns:access-expires-at')).toBeNull();
    expect(storage.getItem('mud:ns:refresh-expires-at')).toBeNull();
  });
});
