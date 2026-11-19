import type { Router } from 'vue-router';

import { getInstallStatusApi } from '@/api/install';
import { LOGIN_PATH } from '@/constants';
import { preferences } from '@/core/preferences';
import { accessRoutes, coreRouteNames } from '@/router/routes';
import { useAccessStore, useAuthStore, useUserStore } from '@/stores';
import { startProgress, stopProgress } from '@/utils';

import { generateAccess } from './access';

/** 读取安装状态；后端不可达时不影响正常登录流程 */
async function getInstallStatusSafe() {
  try {
    return await getInstallStatusApi();
  } catch {
    return null;
  }
}

/**
 * 通用守卫配置
 * @param router
 */
function setupCommonGuard(router: Router) {
  // 记录已经加载的页面
  const loadedPaths = new Set<string>();

  router.beforeEach((to) => {
    to.meta.loaded = loadedPaths.has(to.path);

    // 页面加载进度条
    if (!to.meta.loaded && preferences.transition.progress) {
      startProgress();
    }
    return true;
  });

  router.afterEach((to) => {
    // 记录页面是否加载,如果已经加载，后续的页面切换动画等效果不在重复执行

    loadedPaths.add(to.path);

    // 关闭页面加载进度条
    if (preferences.transition.progress) {
      stopProgress();
    }
  });
}

/**
 * 权限访问守卫配置
 * @param router
 */
function setupAccessGuard(router: Router) {
  router.beforeEach(async (to, from) => {
    const accessStore = useAccessStore();
    const userStore = useUserStore();
    const authStore = useAuthStore();

    // 基本路由，这些路由不需要进入权限拦截
    if (coreRouteNames.includes(to.name as string)) {
      // 安装页：已完成安装则回到登录页
      if (to.name === 'Install') {
        const installStatus = await getInstallStatusSafe();
        if (installStatus?.status === 'installed') {
          return { path: LOGIN_PATH, replace: true };
        }
        return true;
      }

      if (to.path === LOGIN_PATH && !accessStore.accessToken) {
        // 未安装时登录页无意义，引导到安装向导
        const installStatus = await getInstallStatusSafe();
        if (installStatus && installStatus.status !== 'installed') {
          return { path: '/install', replace: true };
        }
        return true;
      }

      if (to.path === LOGIN_PATH && accessStore.accessToken) {
        return decodeURIComponent(
          (to.query?.redirect as string) ||
            userStore.userInfo?.homePath ||
            preferences.app.defaultHomePath,
        );
      }
      return true;
    }

    // accessToken 检查
    if (!accessStore.accessToken) {
      // 明确声明忽略权限访问权限，则可以访问
      if (to.meta.ignoreAccess) {
        return true;
      }

      // 没有访问权限，跳转登录页面
      if (to.fullPath !== LOGIN_PATH) {
        return {
          path: LOGIN_PATH,
          // 如不需要，直接删除 query
          query:
            to.fullPath === preferences.app.defaultHomePath
              ? {}
              : { redirect: encodeURIComponent(to.fullPath) },
          // 携带当前跳转的页面，登录后重新跳转该页面
          replace: true,
        };
      }
      return to;
    }

    // 是否已经生成过动态路由
    if (accessStore.isAccessChecked) {
      return true;
    }

    // 生成路由表
    // 当前登录用户拥有的角色标识列表
    const [userInfo, routeInfo] = await Promise.all([
      userStore.userInfo || (await authStore.fetchUserInfo()),
      generateAccess({
        // 前端路由模式会需要 后端路由模式不需要
        // roles: userRoles,
        router,
        // 则会在菜单中显示，但是访问会被重定向到403
        routes: accessRoutes,
      }),
    ]);

    // 生成菜单和路由
    const { accessibleMenus, accessibleRoutes } = routeInfo;

    // 保存菜单信息和路由信息
    accessStore.setAccessMenus(accessibleMenus);
    accessStore.setAccessRoutes(accessibleRoutes);
    accessStore.setIsAccessChecked(true);
    const redirectPath = (from.query.redirect ??
      (to.path === preferences.app.defaultHomePath
        ? userInfo.homePath || preferences.app.defaultHomePath
        : to.fullPath)) as string;

    return {
      ...router.resolve(decodeURIComponent(redirectPath)),
      replace: true,
    };
  });
}

/**
 * 项目守卫配置
 * @param router
 */
function createRouterGuard(router: Router) {
  /** 通用 */
  setupCommonGuard(router);
  /** 权限访问 */
  setupAccessGuard(router);
}

export { createRouterGuard };
