import type { AuthLoginResult, LoginParams } from '@/api';
import type { LoginNotice, SessionTeardownOptions } from '@mud/core';
import type { BasicUserInfo } from '@mud/foundation';

import { ref } from 'vue';
import { useRouter } from 'vue-router';

import { exchangeEntryTicket, getUserInfo, login, logout } from '@/api';
import { preferences } from '@/core/preferences';
import { $t } from '@/locales';
import { removeGeneratedRoutes as resetRoutes } from '@/router/access';
import { resolveSafeRedirect } from '@/router/redirect';
import { runtime } from '@/runtime';
import { BusinessException, UnauthorizedException } from '@mud/contracts/http';
import { createSessionTeardown } from '@mud/core';
import { LOGIN_PATH } from '@mud/foundation';
import { useUserStore } from '@mud/stores';
import { message } from 'antdv-next';
import { defineStore } from 'pinia';

import { useAccessStore } from './modules';
import { resetAllStores } from './setup';

export const useAuthStore = defineStore('auth', () => {
  const accessStore = useAccessStore();
  const userStore = useUserStore();
  const router = useRouter();
  const loginLoading = ref(false);

  /**
   * 会话清理编排（`@mud/core` 统一顺序）：停实时连接 → 重置动态路由 → 清 store → 回登录页。
   * 端侧差异只在参数里注入：跳转目标、以及是否已提前停听（退出登录会先摘监听再撤销服务端会话）。
   */
  function createLocalTeardown(
    overrides: {
      redirectToLogin?: SessionTeardownOptions['redirectToLogin'];
      stopRealtime?: () => void;
    } = {},
  ) {
    return createSessionTeardown({
      onError: (stage, error) => {
        // 兜底：本地清理失败也必须回到登录页，不能把用户卡在已失效的会话里
        // i18n-ignore：日志按项目约定使用中文
        console.error(
          stage === 'redirect'
            ? '登录页跳转失败，请手动返回登录页。'
            : '清理本地会话状态失败，继续返回登录页。',
          error,
        );
      },
      redirectToLogin:
        overrides.redirectToLogin ??
        (async (notice) => {
          await router.replace(
            notice
              ? { path: LOGIN_PATH, query: { notice } }
              : { path: LOGIN_PATH },
          );
        }),
      resetRoutes,
      resetState: () => resetAllStores(),
      ...(overrides.stopRealtime
        ? { stopRealtime: overrides.stopRealtime }
        : {}),
    });
  }

  const expireTeardown = createLocalTeardown({
    stopRealtime: () => runtime.sse.stopListening(),
  });

  async function fetchUserInfo() {
    const response = await getUserInfo();
    if (!response.user) {
      throw new Error($t('pages.home.store.fetchUserInfoFailed'));
    }
    const userInfo: BasicUserInfo = {
      // 与 admin 同口径：`avatar` 取后端头像标识，展示用 `avatarUrl`，昵称统一取 `nickName`
      avatar: response.user.avatar ?? '',
      avatarUrl: response.user.avatarUrl ?? '',
      email: response.user.email ?? '',
      permissions: response.permissions ?? [],
      realName: response.user.nickName ?? response.user.userName,
      roles: response.roles ?? [],
      userId: response.user.userId,
      username: response.user.userName,
    };
    userStore.setUserInfo(userInfo);
    accessStore.setAccessCodes(userInfo.permissions);
    return userInfo;
  }

  async function discardUninitializedSession() {
    runtime.sse.stopListening();
    try {
      await logout();
    } catch (error) {
      if (!(error instanceof UnauthorizedException)) {
        // i18n-ignore：日志按项目约定使用中文
        console.error('登录初始化失败，服务端会话撤销失败。', error);
      }
    } finally {
      resetRoutes();
      resetAllStores();
    }
  }

  async function acceptLoginResult(result: AuthLoginResult) {
    if (!result?.access_token) {
      throw new Error($t('pages.home.store.missingAccessToken'));
    }
    if (result.client_id !== runtime.clientId) {
      throw new BusinessException(403, $t('pages.home.store.clientForbidden'));
    }
    resetRoutes();
    // access_token 与 refresh_token 一起落地：只存 access_token 时，
    // 令牌到期（active_timeout）后没有任何续期手段，会被固定时间踢回登录页。
    accessStore.applyLoginResult(result);
    try {
      await fetchUserInfo();
    } catch (error) {
      // i18n-ignore：日志按项目约定使用中文
      console.error('工作台初始化失败。', error);
      await discardUninitializedSession();
      throw new BusinessException(
        503,
        $t('pages.home.store.workspaceInitFailed'),
      );
    }
    try {
      await router.push(
        resolveSafeRedirect(
          router.currentRoute.value.query.redirect,
          preferences.app.defaultHomePath,
        ),
      );
    } catch (error) {
      console.error(error);
      throw new BusinessException(502, $t('pages.home.store.redirectFailed'));
    }
  }

  async function authLogin(params: LoginParams) {
    loginLoading.value = true;
    try {
      await acceptLoginResult(await login(params));
    } finally {
      loginLoading.value = false;
    }
  }

  async function exchangeLogin(ticket: string, deviceId?: string) {
    loginLoading.value = true;
    try {
      await acceptLoginResult(await exchangeEntryTicket(ticket, deviceId));
    } finally {
      loginLoading.value = false;
    }
  }

  async function clearExpiredSession(notice?: LoginNotice) {
    await expireTeardown(notice);
  }

  async function signOut(redirect = true) {
    // 先摘除本页监听，避免服务端撤销广播再次触发会话失效清理。
    runtime.sse.stopListening();
    let failureMessage = '';
    try {
      await logout();
    } catch (error) {
      if (!(error instanceof UnauthorizedException)) {
        console.error(error);
        failureMessage = $t('pages.home.store.logoutFailed');
      }
    }
    // 服务端撤销失败也必须清理本端：否则用户会停留在「看似已退出但仍持有令牌」的状态。
    await createLocalTeardown({
      redirectToLogin: async () => {
        await router.replace({
          path: LOGIN_PATH,
          query: redirect
            ? {
                redirect: encodeURIComponent(
                  router.currentRoute.value.fullPath,
                ),
              }
            : {},
        });
      },
    })();
    if (failureMessage) {
      message.error(failureMessage);
    }
    return true;
  }

  /**
   * 退出/会话失效时由 resetAllStores 调用。
   * setup 语法 store 不实现 $reset 时 pinia 会抛错并中断整轮重置（退出卡住的主因）。
   */
  function $reset() {
    loginLoading.value = false;
  }

  return {
    $reset,
    authLogin,
    clearExpiredSession,
    exchangeLogin,
    fetchUserInfo,
    loginLoading,
    signOut,
  };
});
