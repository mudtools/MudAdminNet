import type { AppUser, LoginParams, MobileApi } from '@/api/client';
import type { AppEventBus } from '@/utils/event-bus';
import type {
  ApplicationRuntime,
  LoginNotice,
  RuntimeStorage,
  SessionTeardownStage,
} from '@mud/core';

import type { Router } from 'vue-router';

import { mapUserInfo } from '@/api/client';
import { $t as t } from '@/locales';
import { clearAllTaskIdempotencyIntents } from '@/utils/idempotency';
import { resolveAppRedirect } from '@/utils/route';
import { UnauthorizedException } from '@mud/contracts/http';
import { createSessionTeardown } from '@mud/core';
import { ALL_PERMISSION_CODE, SUPERADMIN_ROLE_KEY } from '@mud/foundation';
import { clearSelectorCache } from '@mud/selectors';
import { useUserStore } from '@mud/stores';
import { defineStore } from 'pinia';

export interface SessionController {
  readonly authenticated: boolean;
  readonly bootstrapped: boolean;
  readonly currentTokenId: null | string;
  readonly deviceId: string;
  readonly loginExpired: boolean;
  readonly loginLoading: boolean;
  readonly ready: boolean;
  readonly refreshExpireIn: null | number;
  readonly refreshToken: null | string;
  readonly userInfo: AppUser | null;
  bootstrap: () => Promise<boolean>;
  clearSession: (reason?: 'expired' | 'logout') => void;
  ensureDeviceId: () => string;
  expireSession: () => void;
  hasPermission: (permission: string) => boolean;
  login: (params: LoginParams, redirect?: string) => Promise<void>;
  logout: () => Promise<void>;
  refresh: () => Promise<boolean>;
}

interface SessionState {
  bootstrapped: boolean;
  loginExpired: boolean;
  loginLoading: boolean;
  ready: boolean;
}

export interface SessionControllerOptions {
  api: MobileApi;
  beforeLogout?: () => Promise<void>;
  eventBus: AppEventBus;
  namespace: string;
  pinia: Parameters<typeof useUserStore>[0];
  router: Router;
  runtime: ApplicationRuntime;
  storage: RuntimeStorage;
}

export function createIdempotencyDeviceId() {
  if (typeof crypto !== 'undefined' && 'randomUUID' in crypto) {
    return crypto.randomUUID();
  }
  return `mud-app-device-${Date.now().toString(36)}-${Math.random().toString(36).slice(2)}`;
}

/** 登出时等待推送解绑的硬上限（毫秒）：超时后本地会话照常清理，解绑继续在后台完成。 */
const LOGOUT_CLEANUP_TIMEOUT = 3000;

function raceWithTimeout(task: Promise<void>, timeout: number) {
  let timer: ReturnType<typeof setTimeout> | undefined;
  const guard = new Promise<void>((resolve) => {
    timer = setTimeout(resolve, timeout);
  });
  return Promise.race([task, guard]).finally(() => {
    if (timer !== undefined) clearTimeout(timer);
  });
}

export function createSessionController(
  options: SessionControllerOptions,
): SessionController {
  const useSessionState = defineStore('app-session', {
    state: (): SessionState => ({
      bootstrapped: false,
      loginExpired: false,
      loginLoading: false,
      ready: false,
    }),
  });
  const state = useSessionState(options.pinia);
  const userStore = useUserStore(options.pinia);
  const deviceKey = 'device-id';
  const refreshTokenKey = 'refresh-token';
  const refreshExpireKey = 'refresh-expire-in';
  let requestVersion = 0;
  let refreshTask: Promise<boolean> | undefined;

  const authenticated = () => Boolean(options.runtime.session.accessToken);
  const notify = () => {
    options.eventBus.emit('session:changed', authenticated());
  };

  /**
   * 刷新令牌剩余有效期（秒）。
   *
   * 后端 `refresh_expire_in` 是时长而非时间戳，直接落时长永远无法判断「是否已过期」；
   * 这里统一存绝对截止时间（毫秒），读取时换算成剩余秒数，0 表示必须重新登录。
   */
  const refreshRemainingSeconds = () => {
    const value = options.storage.getItem(refreshExpireKey);
    if (value === null) return null;
    const deadline = Number(value);
    if (!Number.isFinite(deadline)) return null;
    return Math.max(0, Math.round((deadline - Date.now()) / 1000));
  };

  const writeRefreshExpire = (refreshExpireIn: number) => {
    if (!Number.isFinite(refreshExpireIn) || refreshExpireIn <= 0) return;
    options.storage.setItem(
      refreshExpireKey,
      String(Date.now() + refreshExpireIn * 1000),
    );
  };

  async function performRefresh(): Promise<boolean> {
    const token = options.storage.getItem(refreshTokenKey);
    if (!token) {
      return false;
    }
    // 刷新令牌已过期时不再打一次必失败的请求，直接落到会话过期页。
    const remaining = refreshRemainingSeconds();
    if (remaining !== null && remaining <= 0) {
      return false;
    }
    // 记录发起时的会话版本：期间发生登出/重登则丢弃迟到响应，避免旧令牌回写复活会话。
    const version = requestVersion;
    try {
      const result = await options.api.refreshToken(token);
      if (version !== requestVersion) {
        return false;
      }
      // 服务端轮换：必须一次性替换 access/refresh 两个令牌，旧 refresh token 立即失效
      if (!result?.access_token || !result?.refresh_token) {
        return false;
      }
      // 先写持久化令牌再写内存访问令牌，存储失败不留下只换了一半的会话
      options.storage.setItem(refreshTokenKey, result.refresh_token);
      writeRefreshExpire(result.refresh_expire_in);
      options.runtime.session.setAccessToken(result.access_token);
      return true;
    } catch {
      return false;
    }
  }

  /** 清本端状态（令牌 / store / 状态机）；实时连接由会话清理编排先停 */
  const resetSessionState = (reason: 'expired' | 'logout') => {
    requestVersion += 1;
    refreshTask = undefined;
    options.storage.removeItem(refreshTokenKey);
    options.storage.removeItem(refreshExpireKey);
    options.runtime.session.clear();
    clearSelectorCache();
    // 登出/失效后不得残留任务办理意图，否则下一个账号会复用上一账号的幂等键
    clearAllTaskIdempotencyIntents(options.namespace);
    userStore.setUserInfo(null);
    state.loginExpired = reason === 'expired';
    state.loginLoading = false;
    state.bootstrapped = false;
    state.ready = true;
    notify();
  };

  const teardownOptions = {
    onError: (stage: SessionTeardownStage, error: unknown) => {
      // i18n-ignore 诊断日志，不进入界面
      console.error(
        stage === 'redirect'
          ? '登录页跳转失败，请手动返回登录页。'
          : '清理本地会话状态失败，继续返回登录页。',
        error,
      );
    },
    resetState: (notice?: LoginNotice) =>
      resetSessionState(notice === 'expired' ? 'expired' : 'logout'),
    stopRealtime: () => options.runtime.sse.stopListening(),
  };

  const teardownSession = createSessionTeardown(teardownOptions);

  const clearSession = (reason: 'expired' | 'logout' = 'logout') => {
    // 统一清理顺序在 @mud/core 维护；同步步骤在调用栈内完成，调用方无需等待即已清干净
    void teardownSession(reason === 'expired' ? 'expired' : undefined);
  };

  const controller: SessionController = {
    get authenticated() {
      return authenticated();
    },
    get bootstrapped() {
      return state.bootstrapped;
    },
    get currentTokenId() {
      return options.runtime.session.accessToken;
    },
    get deviceId() {
      return controller.ensureDeviceId();
    },
    get loginExpired() {
      return state.loginExpired;
    },
    get loginLoading() {
      return state.loginLoading;
    },
    get ready() {
      return state.ready;
    },
    get refreshExpireIn() {
      return refreshRemainingSeconds();
    },
    get refreshToken() {
      return options.storage.getItem(refreshTokenKey);
    },
    get userInfo() {
      return (userStore.userInfo as AppUser | null) ?? null;
    },
    async bootstrap() {
      if (!authenticated()) {
        state.bootstrapped = true;
        state.ready = true;
        return false;
      }
      const version = ++requestVersion;
      try {
        const response = await options.api.getInfo();
        if (version !== requestVersion) return false;
        if (!response?.user) {
          clearSession('expired');
          return false;
        }
        userStore.setUserInfo(mapUserInfo(response));
        state.bootstrapped = true;
        state.loginExpired = false;
        return true;
      } catch (error) {
        if (
          version === requestVersion &&
          error instanceof UnauthorizedException
        ) {
          clearSession('expired');
        } else if (version === requestVersion) {
          state.ready = true;
        }
        throw error;
      }
    },
    clearSession,
    ensureDeviceId() {
      const existing = options.storage.getItem(deviceKey);
      if (existing) return existing;
      const id = createIdempotencyDeviceId();
      try {
        options.storage.setItem(deviceKey, id);
      } catch {
        // 存储不可用时仍返回本次会话内的设备 ID：幂等键只要求「同一次办理内稳定」。
      }
      return id;
    },
    expireSession() {
      clearSession('expired');
    },
    async refresh() {
      // 多路 401 共用同一次续期：服务端 refresh_token 一次性轮换，重复请求会让后到者必败。
      if (refreshTask) {
        return refreshTask;
      }
      const task = performRefresh().finally(() => {
        if (refreshTask === task) {
          refreshTask = undefined;
        }
      });
      refreshTask = task;
      return task;
    },
    hasPermission(permission) {
      // 与 PC 两端 use-access 语义对齐：超管持有通配权限码，不因未逐项授权而被拦。
      const info = controller.userInfo;
      if (!info) return false;
      if (info.permissions.includes(ALL_PERMISSION_CODE)) return true;
      if (info.roles.includes(SUPERADMIN_ROLE_KEY)) return true;
      return info.permissions.includes(permission);
    },
    async login(params, redirect) {
      if (state.loginLoading) return;
      state.loginLoading = true;
      let pendingAccessToken = false;
      try {
        const result = await options.api.login(params, controller.deviceId);
        requestVersion += 1;
        refreshTask = undefined;
        options.runtime.session.setAccessToken(result.access_token);
        pendingAccessToken = true;
        options.storage.setItem(refreshTokenKey, result.refresh_token);
        writeRefreshExpire(result.refresh_expire_in);
        state.loginExpired = false;
        const version = requestVersion;
        const info = await options.api.getInfo();
        if (version !== requestVersion) {
          throw new Error(t('pages.app.runtime.session.loginStateChanged'));
        }
        if (!info?.user) {
          throw new Error(t('pages.app.runtime.session.loginUserInfoFailed'));
        }
        userStore.setUserInfo(mapUserInfo(info));
        state.bootstrapped = true;
        state.ready = true;
        pendingAccessToken = false;
        notify();
        // 登录后不得跳回公开页 / 错误页，否则会出现「登录成功又回到登录页」的原地打转。
        await options.router.replace(
          resolveAppRedirect(redirect, '/', options.router),
        );
      } catch (error) {
        let revokeFailure = '';
        const expiredAfterToken =
          pendingAccessToken &&
          (error instanceof UnauthorizedException || !authenticated());
        if (expiredAfterToken) {
          // runtime 已接管 401 清理；半登录会话也不能再发一次服务端 logout。
          clearSession('expired');
        } else if (pendingAccessToken) {
          try {
            await options.api.logout();
          } catch (revokeError) {
            if (!(revokeError instanceof UnauthorizedException)) {
              revokeFailure = t('pages.app.runtime.session.revokeFailedSuffix');
            }
          } finally {
            clearSession('logout');
          }
        }
        userStore.setUserInfo(null);
        state.bootstrapped = false;
        state.ready = true;
        const message = expiredAfterToken
          ? t('pages.app.runtime.session.loginExpired')
          : error instanceof Error
            ? error.message
            : t('pages.app.runtime.session.loginFailed');
        throw new Error(`${message}${revokeFailure}`, { cause: error });
      } finally {
        state.loginLoading = false;
      }
    },
    async logout() {
      let failureMessage = '';
      let pushCleanupFailed = false;
      try {
        // 推送解绑可能因系统权限弹窗 / 弱网一直挂起：登出必须自己走完，不能一直转圈。
        const cleanup = options.beforeLogout?.();
        if (cleanup) await raceWithTimeout(cleanup, LOGOUT_CLEANUP_TIMEOUT);
      } catch {
        pushCleanupFailed = true;
      }
      try {
        await options.api.logout();
      } catch (error) {
        if (!(error instanceof UnauthorizedException)) {
          failureMessage = t('pages.app.runtime.session.revokeFailed');
        }
      } finally {
        await createSessionTeardown({
          ...teardownOptions,
          onError: (stage, error) => {
            if (stage === 'redirect') {
              failureMessage ||= t(
                'pages.app.runtime.session.loginRedirectFailed',
              );
              return;
            }
            teardownOptions.onError(stage, error);
          },
          redirectToLogin: async () => {
            await options.router.replace({ name: 'login' });
          },
        })();
      }
      if (pushCleanupFailed) {
        failureMessage ||= t('pages.app.runtime.session.pushUnregisterFailed');
      }
      if (failureMessage) {
        // 只展示可操作的中文提示，不把服务端错误或令牌写入用户可见消息。
        throw new Error(
          t('pages.app.runtime.session.sessionCleaned', {
            message: failureMessage,
          }),
        );
      }
    },
  };

  state.ready = true;
  return controller;
}
