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
import { clearAllTaskIdempotencyIntents } from '@/utils/idempotency';
import { safeRedirect } from '@/utils/route';
import { UnauthorizedException } from '@mud/contracts/http';
import { createSessionTeardown } from '@mud/core';
import { ALL_PERMISSION_CODE, SUPERADMIN_ROLE_KEY } from '@mud/foundation';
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

  const authenticated = () => Boolean(options.runtime.session.accessToken);
  const notify = () => {
    options.eventBus.emit('session:changed', authenticated());
  };

  /** 清本端状态（令牌 / store / 状态机）；实时连接由会话清理编排先停 */
  const resetSessionState = (reason: 'expired' | 'logout') => {
    requestVersion += 1;
    options.storage.removeItem(refreshTokenKey);
    options.storage.removeItem(refreshExpireKey);
    options.runtime.session.clear();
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
      const value = options.storage.getItem(refreshExpireKey);
      return value === null ? null : Number(value);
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
      options.storage.setItem(deviceKey, id);
      return id;
    },
    expireSession() {
      clearSession('expired');
    },
    async refresh() {
      const token = options.storage.getItem(refreshTokenKey);
      if (!token) {
        return false;
      }
      try {
        const result = await options.api.refreshToken(token);
        // 服务端轮换：必须一次性替换 access/refresh 两个令牌，旧 refresh token 立即失效
        if (!result?.access_token || !result?.refresh_token) {
          return false;
        }
        options.runtime.session.setAccessToken(result.access_token);
        options.storage.setItem(refreshTokenKey, result.refresh_token);
        options.storage.setItem(
          refreshExpireKey,
          String(result.refresh_expire_in),
        );
        return true;
      } catch {
        return false;
      }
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
        options.runtime.session.setAccessToken(result.access_token);
        pendingAccessToken = true;
        options.storage.setItem(refreshTokenKey, result.refresh_token);
        options.storage.setItem(
          refreshExpireKey,
          String(result.refresh_expire_in),
        );
        state.loginExpired = false;
        const version = requestVersion;
        const info = await options.api.getInfo();
        if (version !== requestVersion) {
          throw new Error('登录状态已变化，请重新登录。');
        }
        if (!info?.user) {
          throw new Error('登录成功但未能读取用户信息，请重新登录。');
        }
        userStore.setUserInfo(mapUserInfo(info));
        state.bootstrapped = true;
        state.ready = true;
        pendingAccessToken = false;
        notify();
        await options.router.replace(safeRedirect(redirect));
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
              revokeFailure =
                '；服务端会话撤销失败，请重新登录后检查在线设备。';
            }
          } finally {
            clearSession('logout');
          }
        }
        userStore.setUserInfo(null);
        state.bootstrapped = false;
        state.ready = true;
        const message = expiredAfterToken
          ? '登录状态已失效，请重新登录。'
          : error instanceof Error
            ? error.message
            : '登录失败。';
        throw new Error(`${message}${revokeFailure}`, { cause: error });
      } finally {
        state.loginLoading = false;
      }
    },
    async logout() {
      let failureMessage = '';
      let pushCleanupFailed = false;
      try {
        await options.beforeLogout?.();
      } catch {
        pushCleanupFailed = true;
      }
      try {
        await options.api.logout();
      } catch (error) {
        if (!(error instanceof UnauthorizedException)) {
          failureMessage = '服务端会话撤销失败，请重新登录后检查在线设备。';
        }
      } finally {
        await createSessionTeardown({
          ...teardownOptions,
          onError: (stage, error) => {
            if (stage === 'redirect') {
              failureMessage ||= '登录页跳转失败，请手动返回登录页。';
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
        failureMessage ||= '设备推送注销失败，请重新打开应用后检查通知权限。';
      }
      if (failureMessage) {
        // 只展示可操作的中文提示，不把服务端错误或令牌写入用户可见消息。
        throw new Error(`${failureMessage} 本端会话已清理。`);
      }
    },
  };

  state.ready = true;
  return controller;
}
