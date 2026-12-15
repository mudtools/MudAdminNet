import type { LoginAndRegisterParams } from '@/api';
import type { UserInfo } from '@/types';
import type { LoginNotice } from '@mud/core';

import { ref } from 'vue';
import { useRouter } from 'vue-router';

import { doLogout, getUserInfoApi, loginApi } from '@/api';
import { preferences } from '@/core/preferences';
import { $t } from '@/locales';
import { runtime } from '@/runtime';
import { BusinessException, UnauthorizedException } from '@mud/contracts/http';
import { createSessionTeardown } from '@mud/core';
import { LOGIN_PATH } from '@mud/foundation';
import { clearSelectorCache } from '@mud/selectors';
import { defineStore } from 'pinia';

import { useDictStore } from './dict';
import { useGlobalLoadingStore } from './loading';
import { useAccessStore, useUserStore } from './modules';
import { resetAllStores } from './setup';

export const useAuthStore = defineStore('auth', () => {
  const accessStore = useAccessStore();
  const userStore = useUserStore();
  const router = useRouter();

  const loginLoading = ref(false);

  /**
   * 异步处理登录操作
   * Asynchronously handle the login process
   * @param params 登录表单数据
   */
  async function authLogin(
    params: LoginAndRegisterParams,
    onSuccess?: () => Promise<void> | void,
  ) {
    // 异步处理用户登录操作并获取 accessToken
    let userInfo: null | UserInfo = null;
    let tokenStored = false;
    let initialized = false;
    try {
      loginLoading.value = true;
      const result = await loginApi(params);
      if (!result?.access_token) {
        throw new Error('登录响应缺少访问令牌。');
      }
      if (result.client_id !== runtime.clientId) {
        throw new BusinessException(403, '当前账号无权访问管理端。');
      }

      // access_token 与 refresh_token 必须一起落地：
      // 只保存 access_token 时，令牌到期（客户端 active_timeout）后没有任何续期手段，
      // 表现就是"登录十几/几十分钟后自动退回登录页"。
      accessStore.applyLoginResult(result);
      tokenStored = true;

      // 获取用户信息并存储到 accessStore 中
      userInfo = await fetchUserInfo();
      /**
       * 设置用户信息
       */
      userStore.setUserInfo(userInfo);
      /**
       * 在这里设置权限
       */
      accessStore.setAccessCodes(userInfo.permissions);
      initialized = true;

      if (accessStore.loginExpired) {
        accessStore.setLoginExpired(false);
      } else {
        onSuccess
          ? await onSuccess?.()
          : await router.push(preferences.app.defaultHomePath);
      }

      if (userInfo?.realName) {
        window.notification.success({
          description: `${$t('authentication.loginSuccessDesc')}:${userInfo?.realName}`,
          duration: 3,
          title: $t('authentication.loginSuccess'),
        });
      }
    } catch (error) {
      if (tokenStored && !initialized) {
        runtime.sse.stopListening();
        try {
          await doLogout();
        } catch (revokeError) {
          if (!(revokeError instanceof UnauthorizedException)) {
            console.error('登录初始化失败，服务端会话撤销失败。', revokeError);
            window.notification.warning({
              description:
                '登录初始化失败，服务端会话撤销失败，请重新登录后检查在线设备。',
              duration: 5,
              title: '登录失败',
            });
          }
        } finally {
          await resetAllStores();
          userInfo = null;
        }
      }
      throw error;
    } finally {
      loginLoading.value = false;
    }

    return {
      userInfo,
    };
  }

  const loadingStore = useGlobalLoadingStore();
  async function logout(redirect: boolean = true) {
    let failureMessage = '';
    try {
      loadingStore.globalLoading = true;
      // 先摘除本标签的 SSE 监听：服务端登出会立刻广播 session-revoked，
      // 不断开会在登出过程中收到 revoked 帧，弹出"登录状态已失效"并嵌套触发一次登出。
      // 其他标签页/节点仍由该广播正常关闭（close 语义见 sse/lifecycle.ts）。
      runtime.sse.stopListening();
      await doLogout();
    } catch (error) {
      // 登出返回 401 表示服务端会话已不存在，按已登出继续本端清理。
      if (!(error instanceof UnauthorizedException)) {
        console.error(error);
        failureMessage = '服务端会话撤销失败，请重新登录后检查在线设备。';
      }
    } finally {
      loadingStore.globalLoading = false;
      await resetAllStores();
      accessStore.setLoginExpired(false);

      // 回登陆页带上当前路由地址；已在登录页时不再嵌套 redirect
      const currentRoute = router.currentRoute.value;
      try {
        if (currentRoute.path !== LOGIN_PATH) {
          await router.replace({
            path: LOGIN_PATH,
            query: redirect
              ? {
                  redirect: encodeURIComponent(currentRoute.fullPath),
                }
              : {},
          });
        }
      } catch {
        failureMessage ||= '登录页跳转失败，请手动返回登录页。';
      }
    }
    if (failureMessage) {
      window.notification.error({
        description: `${failureMessage} 本端会话已清理。`,
        duration: 5,
        title: '退出失败',
      });
    }
  }

  async function fetchUserInfo(options?: { resetDictCache?: boolean }) {
    const backUserInfo = await getUserInfoApi();
    /**
     * 登录超时的情况
     */
    if (!backUserInfo) {
      throw new Error('获取用户信息失败.');
    }
    const { permissions = [], roles = [], user } = backUserInfo;
    /**
     * 从后台user -> vben user转换
     */
    const userInfo: UserInfo = {
      avatar: user.avatar ?? '',
      avatarUrl: user.avatarUrl ?? '',
      permissions,
      realName: user.nickName ?? user.userName,
      roles,
      userId: user.userId,
      username: user.userName,
      email: user.email ?? '',
    };
    userStore.setUserInfo(userInfo);
    const { resetDictCache = true } = options ?? {};
    /**
     * 需要重新加载字典
     * 比如退出登录切换到其他租户
     */
    const dictStore = useDictStore();
    if (resetDictCache) {
      dictStore.resetCache();
      clearSelectorCache();
    }

    return userInfo;
  }

  /**
   * 平台级错误（会话被撤销 / 客户端停用 / 版本过低）的统一清理：
   * 只清本端并回登录页，不再请求服务端登出——此时会话往往已经不可用，
   * 再发一次 logout 只会多一次失败提示。
   */
  const teardownSession = createSessionTeardown({
    onError: (stage, error) => {
      if (stage === 'redirect') {
        console.error('登录页跳转失败，请手动返回登录页。', error);
        return;
      }
      console.error('清理本地会话状态失败，继续返回登录页。', error);
    },
    redirectToLogin: async (notice) => {
      await router.replace({
        path: LOGIN_PATH,
        query: notice ? { notice } : {},
      });
    },
    resetState: async (notice) => {
      await resetAllStores();
      accessStore.setLoginExpired(notice === 'expired');
    },
    stopRealtime: () => runtime.sse.stopListening(),
  });

  async function resetSession(notice: LoginNotice) {
    await teardownSession(notice);
  }

  function $reset() {
    loginLoading.value = false;
  }

  return {
    $reset,
    authLogin,
    fetchUserInfo,
    loginLoading,
    logout,
    resetSession,
  };
});
