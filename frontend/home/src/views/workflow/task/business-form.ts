import type { Router } from 'vue-router';

export interface BusinessFormTarget {
  businessId: string;
  formPath: string;
}

function hasControlCharacters(value: string): boolean {
  return Array.from(value).some((character) => {
    const code = character.charCodeAt(0);
    return code <= 0x1f || code === 0x7f;
  });
}

export function normalizeBusinessFormPath(value: string): null | string {
  if (!value || value.includes('\\') || hasControlCharacters(value)) {
    return null;
  }
  const path = value.startsWith('/') ? value : `/${value}`;
  return path.startsWith('//') ? null : path;
}

export async function openBusinessForm(
  router: Pick<Router, 'push' | 'resolve'>,
  target: BusinessFormTarget,
): Promise<boolean> {
  const path = normalizeBusinessFormPath(target.formPath);
  if (!path || !target.businessId) {
    return false;
  }

  let route;
  try {
    route = router.resolve(path);
  } catch {
    return false;
  }
  if (route.matched.length === 0 || route.name === 'FallbackNotFound') {
    return false;
  }

  await router.push({
    path: route.path,
    query: { businessId: target.businessId },
  });
  return true;
}
