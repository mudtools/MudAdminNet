import type { Router } from 'vue-router';

import { resolveSafeRedirect } from '@mud/core';
import { normalizeBusinessFormPath } from '@mud/workflow/core';

/** 登录后跳转的安全校验：仅保留对外签名，实现统一由 `@mud/core` 提供。 */
export function safeRedirect(value: unknown, fallback = '/') {
  return resolveSafeRedirect(value, fallback);
}

export function resolveRegisteredAppRoute(
  router: Pick<Router, 'resolve'>,
  value: unknown,
): null | string {
  if (typeof value !== 'string') return null;
  const path = normalizeBusinessFormPath(value);
  if (!path) return null;
  try {
    const resolved = router.resolve(path);
    const target = resolved.matched.at(-1);
    if (
      !target ||
      target.redirect ||
      target.meta.public === true ||
      resolved.name === 'not-found'
    ) {
      return null;
    }
    return resolved.path;
  } catch {
    return null;
  }
}
