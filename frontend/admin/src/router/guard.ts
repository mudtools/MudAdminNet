import type { Router } from 'vue-router';

import { getInstallStatusApi } from '@/api/install';
import { preferences } from '@/core/preferences';
import { accessRoutes, coreRouteNames } from '@/router/routes';
import { runtime } from '@/runtime';
import { useAccessStore, useAuthStore, useUserStore } from '@/stores';
import { startProgress, stopProgress } from '@/utils';
import { LOGIN_PATH } from '@mud/foundation';

import { generateAccess } from './access';

const ADMIN_CLIENT_ID = 'mud-admin-2026';
const isAdminClient = runtime.clientId === ADMIN_CLIENT_ID;

/** 读取安装状态；后端不可达时不影响正常登录流程 */
async function getInstallStatusSafe() {
  try {
    return await getInstallStatusApi();
  } catch {
    return null;
  }
}

/** 安装状态缓存有效期：未登录访问任意地址都会触发判定，避免每次路由都请求后端 */
const INSTALL_STATUS_TTL_MS = 30_000;
type InstallStatusResult = Awaited<ReturnType<typeof getInstallStatusApi>>;
let installStatusCache: null | {
  at: number;
  status: InstallStatusResult | null;
} = null;

/**
 * 读取安装状态（带缓存）。状态读不到时返回 null，调用方按“无法确认安装状态”处理，
 * 不擅自把人送进安装流程（PRD FR-01 异常）。
 */
async function getInstallStatusCached() {
  const now = Date.now();
  if (
    installStatusCache &&
    now - installStatusCache.at < INSTALL_STATUS_TTL_MS
  ) {
    return installStatusCache.status;
  }

  const status = await getInstallStatusSafe();
  installStatusCache = { at: now, status };
  return status;
}

/** 清空安装状态缓存：安装完成后跳转登录页前调用，避免守卫用旧状态把用户送回向导 */
export function invalidateInstallStatusCache() {
  installStatusCache = null;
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

    // 安装向导门禁（PRD FR-01）：未安装 / 安装中 / 安装失败时，访问任意地址都进入初始化向导。
    // 后端未配置数据库与缓存连接时同样处于“未安装”，前端因此能自动切换而不是停在登录页。
    const installStatus = isAdminClient ? await getInstallStatusCached() : null;
    if (to.name === 'Install') {
      if (!isAdminClient) {
        return { path: LOGIN_PATH, replace: true };
      }
      // 已完成安装则安装入口关闭，回到登录页
      if (installStatus?.status === 'installed') {
        return { path: LOGIN_PATH, replace: true };
      }
      return true;
    }
    // 已登录用户不再受安装状态影响：避免残留的安装状态文件把可正常使用的账号挡在登录页外
    if (
      isAdminClient &&
      !accessStore.accessToken &&
      installStatus &&
      installStatus.status !== 'installed'
    ) {
      return { path: '/install', replace: true };
    }

    // 基本路由，这些路由不需要进入权限拦截
    if (coreRouteNames.includes(to.name as string)) {
      if (to.path === LOGIN_PATH && !accessStore.accessToken) {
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

    if (to.meta.domain && to.meta.domain !== 'admin') {
      return { path: '/403', replace: true };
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
