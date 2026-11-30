import type { RouteLocationResolved, Router } from 'vue-router';

import { resolveBusinessFormRoute } from '@mud/workflow/core';

export const MESSAGE_LINK_UNAVAILABLE_TEXT = '消息不存在、已失效或无权访问';

export function resolveMessageLink(
  router: Router,
  path?: null | string,
): RouteLocationResolved | undefined {
  if (!path?.startsWith('/')) {
    return undefined;
  }
  return resolveBusinessFormRoute(router, { formPath: path }) ?? undefined;
}
