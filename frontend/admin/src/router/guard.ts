import type {
  RouteLocationNormalized,
  Router,
  RouteRecordName,
  RouteRecordRaw,
} from 'vue-router';

import { getInstallStatusApi } from '@/api/install';
import { preferences } from '@/core/preferences';
import { accessRoutes, coreRouteNames } from '@/router/routes';
import { useAccessStore, useAuthStore, useUserStore } from '@/stores';
import { startProgress, stopProgress } from '@/utils';
import { isSessionInvalidError, resolveSafeRedirect } from '@mud/core';
import { LOGIN_PATH, MENU_DOMAINS } from '@mud/foundation';

import { generateAccess } from './access';
import { resolveLegacyAiOpsRedirect } from './legacy-redirect';

/** 收集当前账号授权路由及子路由的名称。 */
function authorizedRouteNames(routes: RouteRecordRaw[]) {
  const names = new Set<RouteRecordName>();
  for (const route of routes) {
    if (route.name) {
      names.add(route.name);
    }
    if (route.children) {
      authorizedRouteNames(route.children).forEach((name) => names.add(name));
    }
  }
  return names;
}

/** 已生成路由后仍按当前账号授权集合校验目标，包括子路由。 */
function isTargetAuthorized(
  to: RouteLocationNormalized,
  routes: RouteRecordRaw[],
) {
  if (to.meta.ignoreAccess || to.name === null) {
    return Boolean(to.meta.ignoreAccess);
  }
  return authorizedRouteNames(routes).has(to.name);
}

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
 * 不擅自把人送进安装流程（异常）。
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
    // 旧「AI 管理」下的运营页已迁至「AI 运营」：保留 query/hash 重定向到新地址。
    const legacyAiOpsPath = resolveLegacyAiOpsRedirect(to.path);
    if (legacyAiOpsPath) {
      return {
        path: legacyAiOpsPath,
        query: to.query,
        hash: to.hash,
        replace: true,
      };
    }

    // 匿名分享等外部页面不依赖登录、安装状态或动态菜单，必须在安装门禁前放行。
    if (to.meta.ignoreAccess) {
      return true;
    }

    const accessStore = useAccessStore();
    const userStore = useUserStore();
    const authStore = useAuthStore();

    // 安装向导门禁：未安装 / 安装中 / 安装失败时，访问任意地址都进入初始化向导。
    // 后端未配置数据库与缓存连接时同样处于“未安装”，前端因此能自动切换而不是停在登录页。
    const installStatus = await getInstallStatusCached();
    if (to.name === 'Install') {
      // 已完成安装则安装入口关闭，回到登录页
      if (installStatus?.status === 'installed') {
        return { path: LOGIN_PATH, replace: true };
      }
      return true;
    }
    // 安装状态优先于本地残留令牌：后端已经明确“未安装”时，任何令牌都不可能可用，
    // 放行只会让业务请求反复撞 5xx（历史缺陷：残留令牌绕过门禁，刷新永远停在错误页）。
    // 状态本身可信：InstallService 会按部署连接配置与数据库事实双向校正 installed / notInstalled。
    if (installStatus && installStatus.status !== 'installed') {
      return { path: '/install', replace: true };
    }

    // 基本路由，这些路由不需要进入权限拦截。
    // 但动态路由尚未生成时，404 兜底不能直接放行：它匹配的是「当前路由表里还不存在的地址」，
    // 可能只是首页/菜单尚未注册。未登录（会话超时清理后 token 为空）同样必须继续走鉴权，
    // 否则刷新就会停在全站 404 —— 历史缺陷：超时后一直显示 404 就是这个分支放行的。
    const pendingDynamicRoutes =
      to.name === 'FallbackNotFound' && !accessStore.isAccessChecked;
    if (coreRouteNames.includes(to.name as string) && !pendingDynamicRoutes) {
      if (to.path === LOGIN_PATH && !accessStore.accessToken) {
        return true;
      }

      if (to.path === LOGIN_PATH && accessStore.accessToken) {
        return resolveSafeRedirect(
          to.query?.redirect ?? userStore.userInfo?.homePath,
          preferences.app.defaultHomePath,
        );
      }
      return true;
    }

    if (to.meta.domain && to.meta.domain !== MENU_DOMAINS.admin) {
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
      return isTargetAuthorized(to, accessStore.accessRoutes)
        ? true
        : { path: '/403', replace: true };
    }

    // 生成路由表
    // 当前登录用户拥有的角色标识列表
    try {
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

      const fallbackHome = userInfo.homePath || preferences.app.defaultHomePath;
      const redirectPath = (from.query.redirect ??
        (to.path === preferences.app.defaultHomePath
          ? fallbackHome
          : to.fullPath)) as string;

      const resolved = router.resolve(decodeURIComponent(redirectPath));
      // 重定向目标不在当前账号可访问路由里（如超时前停留的页面已被回收）时回首页，
      // 不把用户直接送进 404 后无法自救。
      if (resolved.name === 'FallbackNotFound') {
        const home = router.resolve(fallbackHome);
        if (home.name !== 'FallbackNotFound') {
          return { ...home, replace: true };
        }
      }

      return { ...resolved, replace: true };
    } catch (error) {
      // 无论哪种失败，都必须先把「半成品」路由状态清干净，避免 token 还在、路由却残缺。
      accessStore.setAccessMenus([]);
      accessStore.setAccessRoutes([]);
      accessStore.setIsAccessChecked(false);

      if (isSessionInvalidError(error)) {
        // 只有明确的未登录 / 会话失效才允许删令牌：否则下次导航还会拿着过期令牌反复打接口。
        console.error('登录会话已失效，清理本端令牌并返回登录页。', error);
        accessStore.setAccessToken(null);
        return {
          path: LOGIN_PATH,
          query:
            to.fullPath === preferences.app.defaultHomePath
              ? {}
              : { redirect: encodeURIComponent(to.fullPath) },
          replace: true,
        };
      }

      // 网络抖动 / 后端重启 / 网关 5xx（开发期改代码时尤其常见）：令牌大概率仍然有效，
      // 这里绝不能清会话——历史缺陷就是"任何失败都当会话失效"，改一次页面就被登出一次。
      // 落到可重试的错误页，用户点刷新即用原令牌重新生成路由。
      console.error(
        '加载菜单与用户信息失败（网络或服务端异常），已保留登录状态。',
        error,
      );
      return {
        name: 'InternalError',
        query: { redirect: encodeURIComponent(to.fullPath) },
        replace: true,
      };
    }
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
