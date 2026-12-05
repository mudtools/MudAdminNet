import type { Router } from 'vue-router';

import { resolveMobileDeepLinkPath } from '@/workspace/entries';
import { resolveSafeRedirect } from '@mud/core';

/** 登录后跳转的安全校验：仅保留对外签名，实现统一由 `@mud/core` 提供。 */
export function safeRedirect(value: unknown, fallback = '/') {
  return resolveSafeRedirect(value, fallback);
}

/**
 * 公开页与错误页路径：登录后绝不能跳回它们，否则会出现「登录成功又回到登录页」
 * 或「跳进 404 / 403 再被守卫弹回」的原地打转。
 */
const RESERVED_REDIRECT_PATHS = new Set([
  '/403',
  '/error',
  '/login',
  '/offline',
  '/session-expired',
]);

/**
 * 登录 / 会话过期后的落地目标。
 *
 * 在 `safeRedirect` 的形状校验之上再过滤公开路由与错误路由；传入 router 时还会
 * 额外拒绝未注册路径（`not-found`），避免把 404 页当成可返回的来源页。
 */
export function resolveAppRedirect(
  value: unknown,
  fallback = '/',
  router?: Pick<Router, 'resolve'>,
) {
  const target = safeRedirect(value, fallback);
  const path = target.split(/[?#]/)[0] ?? '';
  if (!path || RESERVED_REDIRECT_PATHS.has(path)) return fallback;
  const resolve = router?.resolve;
  if (typeof resolve !== 'function') return target;
  try {
    const resolved = resolve.call(router, target);
    if (!resolved.matched.length || resolved.name === 'not-found') {
      return fallback;
    }
  } catch {
    return fallback;
  }
  return target;
}

/**
 * 站内信 / 推送深链的补充白名单。
 *
 * `workspace/entries` 的入口表只覆盖「首页宫格能进」的页面，文档中心与知识库被显式
 * 排除（`deepLink: false`）。但站内信与推送里的文档、知识库、任务详情链接必须能直达，
 * 否则用户点开消息只会看到一句「当前端不可打开」。这里按已发布路由补齐，不放行任何
 * 未注册路径。
 */
const EXTENDED_DEEP_LINK_PATTERNS = [
  /^\/documents$/,
  /^\/documents\/recycle$/,
  /^\/documents\/[^/?#]+$/,
  /^\/knowledge$/,
  /^\/tasks\/(?:wait|copy|done)$/,
  /^\/tasks\/(?:wait|copy|done)\/[^/?#]+$/,
];

/** 控制字符一律视为不可信输入（用码点判断，避免正则里出现控制字符）。 */
function hasControlCharacter(value: string) {
  for (const char of value) {
    const code = char.codePointAt(0) ?? 0;
    if (code < 0x20 || code === 0x7f) return true;
  }
  return false;
}

/** 把原始深链拆成「规范化路径 + 查询串」，解析失败返回 undefined。 */
function splitDeepLink(
  value: string,
): undefined | { path: string; query: string } {
  if (value.includes('\\') || hasControlCharacter(value)) return undefined;
  let path = value;
  let query = '';
  try {
    if (/^[a-z][a-z\d+.-]*:\/\//i.test(value)) {
      const url = new URL(value);
      if (url.hash.includes('/')) {
        path = url.hash.slice(1);
      } else {
        path =
          url.protocol === 'http:' || url.protocol === 'https:'
            ? url.pathname
            : `/${url.host}${url.pathname}`;
        query = url.search;
      }
    } else if (value.includes('#')) {
      path = value.slice(value.indexOf('#') + 1);
    }
  } catch {
    return undefined;
  }

  const separator = path.indexOf('?');
  if (separator >= 0) {
    if (!query) query = path.slice(separator);
    path = path.slice(0, separator);
  }

  path = path
    .replace(/^\/?m\//, '/')
    .replace(/^\/+/, '/')
    .replace(/\/+$/, '');
  if (!path) return undefined;
  return { path, query };
}

/**
 * APP 深链解析：PC 菜单别名 → APP 路由 → 白名单判定，并**保留 query 参数**。
 *
 * 未命中的目标一律返回 undefined，由调用方提示「该链接在当前端不可打开」，避免点开空白页。
 */
export function resolveAppDeepLink(input?: null | string): string | undefined {
  if (!input) return undefined;
  const value = input.trim();
  if (!value) return undefined;
  const parsed = splitDeepLink(value);
  if (!parsed) return undefined;
  const { path, query } = parsed;
  if (path === '/') return '/';

  const resolved =
    resolveMobileDeepLinkPath(path) ??
    (EXTENDED_DEEP_LINK_PATTERNS.some((pattern) => pattern.test(path))
      ? path
      : undefined);
  if (!resolved) return undefined;
  return query ? `${resolved}${query}` : resolved;
}
