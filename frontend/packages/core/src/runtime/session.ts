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

/**
 * 登录 / 续期返回的令牌集合（字段与后端 `LoginVo` 对齐，有效期均为「秒」）。
 *
 * 之所以按后端原始字段命名而不是再造一套 camelCase：
 * 三端（admin / home / app）拿到的都是同一份契约，落盘与刷新链路共用同一个结构，
 * 避免每端各写一遍映射后字段含义逐渐漂移。
 */
export interface RuntimeTokenPayload {
  access_token?: null | string;
  /** access_token 有效期（秒） */
  expire_in?: null | number;
  /** refresh_token 有效期（秒） */
  refresh_expire_in?: null | number;
  refresh_token?: null | string;
}

/** 提前续期阈值：距离过期不足 60 秒即刷新，避免请求发出途中刚好越过 exp */
export const DEFAULT_TOKEN_REFRESH_SKEW_MS = 60_000;

const ACCESS_TOKEN_SUFFIX = 'access-token';
const REFRESH_TOKEN_SUFFIX = 'refresh-token';
const ACCESS_EXPIRES_SUFFIX = 'access-expires-at';
const REFRESH_EXPIRES_SUFFIX = 'refresh-expires-at';

function toExpiresAt(now: number, seconds: null | number | undefined) {
  if (
    typeof seconds !== 'number' ||
    !Number.isFinite(seconds) ||
    seconds <= 0
  ) {
    return null;
  }
  // 只按「相对时长」换算，不解析 JWT exp：服务端与本机时钟偏差不该影响续期时机。
  return now + seconds * 1000;
}

/**
 * 会话令牌（access + refresh）的唯一持有者。
 *
 * 设计要点：
 * - access/refresh 及其过期时间一起持久化，刷新后仍可跨页面重载续期；
 * - 过期时间存的是本地绝对毫秒时间戳（由服务端下发的「秒」换算），
 *   既能让 `needsRefresh` 做 O(1) 判断，也不受多标签之间时钟差异影响；
 * - 多标签场景下其他标签轮换令牌后，本实例经 `applyRemoteTokens` 同步，
 *   不能让某个标签继续拿着已被服务端删掉会话的旧令牌。
 */
export class RuntimeSession {
  /** access_token 过期时间（本地毫秒时间戳）；未知时为 null（老会话或契约未给有效期） */
  accessExpiresAt: null | number;

  accessToken: null | string;

  readonly namespace: string;

  refreshExpiresAt: null | number;

  refreshToken: null | string;

  private readonly accessExpiresKey: string;

  private readonly accessTokenKey: string;

  private readonly refreshExpiresKey: string;

  private readonly refreshTokenKey: string;

  private readonly storage: RuntimeStorage;

  constructor(namespace: string, storage: RuntimeStorage) {
    this.namespace = namespace;
    this.storage = storage;
    this.accessTokenKey = `mud:${namespace}:${ACCESS_TOKEN_SUFFIX}`;
    this.refreshTokenKey = `mud:${namespace}:${REFRESH_TOKEN_SUFFIX}`;
    this.accessExpiresKey = `mud:${namespace}:${ACCESS_EXPIRES_SUFFIX}`;
    this.refreshExpiresKey = `mud:${namespace}:${REFRESH_EXPIRES_SUFFIX}`;
    this.accessToken = storage.getItem(this.accessTokenKey);
    this.refreshToken = storage.getItem(this.refreshTokenKey);
    this.accessExpiresAt = readTimestamp(
      storage.getItem(this.accessExpiresKey),
    );
    this.refreshExpiresAt = readTimestamp(
      storage.getItem(this.refreshExpiresKey),
    );
  }

  /** 登录 / 续期成功后一次性落地全部令牌字段 */
  applyLoginResult(payload: RuntimeTokenPayload) {
    this.setAccessToken(payload.access_token ?? null, payload.expire_in);
    this.setRefreshToken(
      payload.refresh_token ?? null,
      payload.refresh_expire_in,
    );
  }

  /** 其他标签轮换令牌后的同步：直接覆盖本端内存与存储（不再回写广播，避免回声） */
  applyRemoteTokens(payload: RuntimeTokenPayload) {
    this.setAccessToken(payload.access_token ?? null, payload.expire_in);
    this.setRefreshToken(
      payload.refresh_token ?? null,
      payload.refresh_expire_in,
    );
  }

  /** 清空全部会话令牌（登出 / 会话失效 / 账号切换） */
  clear() {
    this.setAccessToken(null);
    this.setRefreshToken(null);
    // 令牌已为空时 setAccessToken 会提前返回，需显式清掉可能残留的过期时间
    this.writeExpiry(this.accessExpiresKey, 'accessExpiresAt', null);
    this.writeExpiry(this.refreshExpiresKey, 'refreshExpiresAt', null);
  }

  /** refresh_token 是否仍然可用（无过期时间时按「可用」处理，交给服务端裁决） */
  hasValidRefreshToken(now = Date.now()) {
    if (!this.refreshToken) {
      return false;
    }
    return this.refreshExpiresAt === null || now < this.refreshExpiresAt;
  }

  /** 是否需要在本次请求前续期 */
  needsRefresh(now = Date.now(), skewMs = DEFAULT_TOKEN_REFRESH_SKEW_MS) {
    if (!this.hasValidRefreshToken(now)) {
      return false;
    }
    if (this.accessExpiresAt === null) {
      // 有效期未知（老版本落盘的令牌）：不主动刷新，由 401 分支决定去留
      return false;
    }
    return now >= this.accessExpiresAt - skewMs;
  }

  setAccessToken(token: null | string, expiresInSeconds?: null | number) {
    if (token !== null && token === this.accessToken && expiresInSeconds === undefined) {
      // 同一令牌重复写入（如 store 状态回写）不得清掉已记录的有效期
      return;
    }
    this.accessToken = token || null;
    if (this.accessToken) {
      this.storage.setItem(this.accessTokenKey, this.accessToken);
    } else {
      this.storage.removeItem(this.accessTokenKey);
    }
    this.writeExpiry(
      this.accessExpiresKey,
      'accessExpiresAt',
      toExpiresAt(Date.now(), expiresInSeconds),
    );
  }

  setRefreshToken(token: null | string, expiresInSeconds?: null | number) {
    this.refreshToken = token || null;
    if (this.refreshToken) {
      this.storage.setItem(this.refreshTokenKey, this.refreshToken);
    } else {
      this.storage.removeItem(this.refreshTokenKey);
    }
    this.writeExpiry(
      this.refreshExpiresKey,
      'refreshExpiresAt',
      toExpiresAt(Date.now(), expiresInSeconds),
    );
  }

  /**
   * 从存储重新读取令牌（多标签 / 老会话兜底）。
   * 返回值表示是否发生了变更，调用方据此决定是否通知端侧重连实时通道。
   */
  syncFromStorage() {
    const accessToken = this.storage.getItem(this.accessTokenKey);
    const refreshToken = this.storage.getItem(this.refreshTokenKey);
    const accessExpiresAt = readTimestamp(
      this.storage.getItem(this.accessExpiresKey),
    );
    const refreshExpiresAt = readTimestamp(
      this.storage.getItem(this.refreshExpiresKey),
    );
    const changed =
      accessToken !== this.accessToken ||
      refreshToken !== this.refreshToken ||
      accessExpiresAt !== this.accessExpiresAt ||
      refreshExpiresAt !== this.refreshExpiresAt;

    this.accessToken = accessToken;
    this.refreshToken = refreshToken;
    this.accessExpiresAt = accessExpiresAt;
    this.refreshExpiresAt = refreshExpiresAt;
    return changed;
  }

  private writeExpiry(
    key: string,
    field: 'accessExpiresAt' | 'refreshExpiresAt',
    value: null | number,
  ) {
    this[field] = value;
    if (value === null) {
      this.storage.removeItem(key);
    } else {
      this.storage.setItem(key, String(value));
    }
  }
}

function readTimestamp(value: null | string): null | number {
  if (!value) {
    return null;
  }
  const parsed = Number(value);
  return Number.isFinite(parsed) && parsed > 0 ? parsed : null;
}
