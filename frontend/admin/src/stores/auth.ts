import type { LoginAndRegisterParams } from '@/api';
import type { UserInfo } from '@/types';

import { ref } from 'vue';
import { useRouter } from 'vue-router';

import { doLogout, getUserInfoApi, loginApi } from '@/api';
import { preferences } from '@/core/preferences';
import { $t } from '@/locales';
import { runtime } from '@/runtime';
import {
  BusinessException,
  ImpossibleReturn401Exception,
  UnauthorizedException,
} from '@mud/contracts/http';
import { LOGIN_PATH } from '@mud/foundation';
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
    try {
      loginLoading.value = true;
      const result = await loginApi(params);
      if (!result?.access_token) {
        throw new Error('登录响应缺少访问令牌。');
      }
      if (result.client_id !== runtime.clientId) {
        throw new BusinessException(403, '当前账号无权访问管理端。');
      }

      // 将 accessToken 存储到 accessStore 中
      accessStore.setAccessToken(result.access_token);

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
    } finally {
      loginLoading.value = false;
    }

    return {
      userInfo,
    };
  }

  const loadingStore = useGlobalLoadingStore();
  async function logout(redirect: boolean = true) {
    try {
      loadingStore.globalLoading = true;
      // 先摘除本标签的 SSE 监听：服务端登出会立刻广播 session-revoked，
      // 不断开会在登出过程中收到 revoked 帧，弹出"登录状态已失效"并嵌套触发一次登出。
      // 其他标签页/节点仍由该广播正常关闭（close 语义见 sse/lifecycle.ts）。
      runtime.sse.stopListening();
      await doLogout();
    } catch (error) {
      console.error(error);
      /**
       * 这两个接口按正常逻辑不可能返回401
       * 在微服务版本配置错误的情况下 这里会抛出401
       * 在这里抛出自定义异常供上层处理
       */
      if (error instanceof UnauthorizedException) {
        throw new ImpossibleReturn401Exception(error.message);
      }
    } finally {
      loadingStore.globalLoading = false;
      resetAllStores();
      accessStore.setLoginExpired(false);

      // 回登陆页带上当前路由地址
      await router.replace({
        path: LOGIN_PATH,
        query: redirect
          ? {
              redirect: encodeURIComponent(router.currentRoute.value.fullPath),
            }
          : {},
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
      realName: user.nickName,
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
    }

    return userInfo;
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
  };
});
