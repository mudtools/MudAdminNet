import type { Router } from 'vue-router';

import { normalizeBusinessFormPath } from '@mud/workflow/core';

export function safeRedirect(value: unknown, fallback = '/') {
  if (
    typeof value !== 'string' ||
    !value.startsWith('/') ||
    value.startsWith('//') ||
    value.includes('\\') ||
    /^\/[a-z][a-z\d+.-]*:/i.test(value)
  ) {
    return fallback;
  }
  return value;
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
