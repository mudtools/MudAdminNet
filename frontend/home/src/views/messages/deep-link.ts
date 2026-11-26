import type { RouteLocationResolved, Router } from 'vue-router';

import { BIZ_DOMAIN } from '@/config';

export const MESSAGE_LINK_UNAVAILABLE_TEXT = '消息不存在、已失效或无权访问';

const LINK_ORIGIN = 'https://biz.invalid';

function hasControlCharacter(value: string) {
  return Array.from(value).some((character) => {
    const code = character.codePointAt(0) ?? 0;
    return code <= 0x1f || code === 0x7f;
  });
}

export function resolveMessageLink(
  router: Router,
  path?: null | string,
): RouteLocationResolved | undefined {
  if (
    !path ||
    path.trim() !== path ||
    !path.startsWith('/') ||
    path.startsWith('//') ||
    path.includes('\\') ||
    path.includes('#') ||
    /\s/.test(path) ||
    hasControlCharacter(path) ||
    /%(?:2f|5c)/i.test(path)
  ) {
    return undefined;
  }

  try {
    decodeURI(path);
    const url = new URL(path, LINK_ORIGIN);
    if (url.origin !== LINK_ORIGIN || url.pathname !== path.split('?')[0]) {
      return undefined;
    }

    const resolved = router.resolve(path);
    const target = resolved.matched.at(-1);
    const hasForeignDomain = resolved.matched.some(
      (route) => route.meta.domain && route.meta.domain !== BIZ_DOMAIN,
    );
    if (
      !target ||
      target.redirect ||
      hasForeignDomain ||
      resolved.name === 'FallbackNotFound' ||
      target.meta.domain !== BIZ_DOMAIN
    ) {
      return undefined;
    }

    return resolved;
  } catch {
    return undefined;
  }
}
