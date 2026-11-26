import type { AppUser, LoginParams, MobileApi } from '@/api/client';
import type { AppEventBus } from '@/utils/event-bus';
import type { ApplicationRuntime, RuntimeStorage } from '@mud/core';

import type { Router } from 'vue-router';

import { mapUserInfo } from '@/api/client';
import { safeRedirect } from '@/utils/route';
import { UnauthorizedException } from '@mud/contracts/http';
import { useUserStore } from '@mud/stores';
import { defineStore } from 'pinia';

export interface SessionController {
  readonly authenticated: boolean;
  readonly bootstrapped: boolean;
  readonly deviceId: string;
  readonly loginExpired: boolean;
  readonly loginLoading: boolean;
  readonly ready: boolean;
  readonly userInfo: AppUser | null;
  bootstrap: () => Promise<boolean>;
  clearSession: (reason?: 'expired' | 'logout') => void;
  ensureDeviceId: () => string;
  expireSession: () => void;
  hasPermission: (permission: string) => boolean;
  login: (params: LoginParams, redirect?: string) => Promise<void>;
  logout: () => Promise<void>;
}

interface SessionState {
  bootstrapped: boolean;
  loginExpired: boolean;
  loginLoading: boolean;
  ready: boolean;
}

export interface SessionControllerOptions {
  api: MobileApi;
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
  const deviceKey = `mud:${options.namespace}:device-id`;
  let requestVersion = 0;

  const authenticated = () => Boolean(options.runtime.session.accessToken);
  const notify = () => {
    options.eventBus.emit('session:changed', authenticated());
  };

  const clearSession = (reason: 'expired' | 'logout' = 'logout') => {
    requestVersion += 1;
    options.runtime.session.clear();
    options.runtime.sse.stopListening();
    userStore.setUserInfo(null);
    state.loginExpired = reason === 'expired';
    state.loginLoading = false;
    state.bootstrapped = false;
    state.ready = true;
    notify();
  };

  const controller: SessionController = {
    get authenticated() {
      return authenticated();
    },
    get bootstrapped() {
      return state.bootstrapped;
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
    hasPermission(permission) {
      return controller.userInfo?.permissions.includes(permission) ?? false;
    },
    async login(params, redirect) {
      if (state.loginLoading) return;
      state.loginLoading = true;
      try {
        const result = await options.api.login(params, controller.deviceId);
        requestVersion += 1;
        options.runtime.session.setAccessToken(result.access_token);
        state.loginExpired = false;
        const version = requestVersion;
        const info = await options.api.getInfo();
        if (version !== requestVersion) return;
        if (!info?.user) {
          clearSession('expired');
          throw new Error('登录成功但未能读取用户信息，请重新登录。');
        }
        userStore.setUserInfo(mapUserInfo(info));
        state.bootstrapped = true;
        state.ready = true;
        notify();
        await options.router.replace(safeRedirect(redirect));
      } catch (error) {
        userStore.setUserInfo(null);
        state.bootstrapped = false;
        state.ready = true;
        throw error;
      } finally {
        state.loginLoading = false;
      }
    },
    async logout() {
      try {
        await options.api.logout();
      } finally {
        clearSession('logout');
        await options.router.replace({ name: 'login' });
      }
    },
  };

  state.ready = true;
  return controller;
}
