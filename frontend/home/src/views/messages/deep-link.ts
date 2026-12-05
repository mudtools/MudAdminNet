import type { RouteLocationResolved, Router } from 'vue-router';

import { resolveBusinessFormRoute } from '@mud/workflow/core';

export function resolveMessageLink(
  router: Router,
  path?: null | string,
): RouteLocationResolved | undefined {
  if (!path?.startsWith('/')) {
    return undefined;
  }
  return resolveBusinessFormRoute(router, { formPath: path }) ?? undefined;
}
