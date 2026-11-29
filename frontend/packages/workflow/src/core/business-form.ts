import { MENU_DOMAINS } from '@mud/foundation';

const LINK_ORIGIN = 'https://biz.invalid';

export interface BusinessFormTarget {
  /** 任务/详情跳转使用业务主键。 */
  businessId?: string;
  /** 发起中心跳转使用流程定义主键，必须保持字符串。 */
  definitionId?: string;
  formPath: string;
  flowCode?: null | string;
  from?: string;
}

export interface BusinessFormRouteRecord {
  meta: Record<string, unknown>;
  redirect?: unknown;
}

export interface BusinessFormResolvedRoute {
  matched: BusinessFormRouteRecord[];
  name?: unknown;
  path: string;
}

export interface BusinessFormRouter {
  push(target: { path: string; query: Record<string, string> }): unknown;
  resolve(path: string): BusinessFormResolvedRoute;
}

function hasControlCharacters(value: string): boolean {
  return Array.from(value).some((character) => {
    const code = character.charCodeAt(0);
    return code <= 0x1f || (code >= 0x7f && code <= 0x9f);
  });
}

/** 拒绝协议结构字符的编码与双重编码，避免路由解析前被浏览器改写。 */
function hasUnsafeEncoding(value: string): boolean {
  let current = value;
  for (let depth = 0; depth < 3; depth += 1) {
    if (/%(?:2f|5c|00|0a|0d|23|3f)/i.test(current)) {
      return true;
    }
    let decoded: string;
    try {
      decoded = decodeURIComponent(current);
    } catch {
      return true;
    }
    if (decoded === current) {
      break;
    }
    current = decoded;
  }
  return (
    hasControlCharacters(current) ||
    current.includes('\\') ||
    current.startsWith('//')
  );
}

/** 规范化内部路由；不接受外链、片段、空白、编码绕过或浏览器专有路径写法。 */
export function normalizeBusinessFormPath(value: string): null | string {
  if (
    !value ||
    value.trim() !== value ||
    !value.startsWith('/') ||
    value.includes('\\') ||
    value.includes('#') ||
    /\s/.test(value) ||
    hasControlCharacters(value) ||
    hasUnsafeEncoding(value) ||
    /^[A-Za-z][A-Za-z\d+.-]*:/.test(value)
  ) {
    return null;
  }
  const path = value.startsWith('/') ? value : `/${value}`;
  if (path.startsWith('//')) {
    return null;
  }
  try {
    const url = new URL(path, LINK_ORIGIN);
    if (url.origin !== LINK_ORIGIN || url.pathname !== path.split('?')[0]) {
      return null;
    }
  } catch {
    return null;
  }
  return path;
}

/** 解析并校验目标属于 Biz 域，且不是重定向或 404。 */
export function resolveBusinessFormRoute(
  router: Pick<BusinessFormRouter, 'resolve'>,
  target: BusinessFormTarget,
): BusinessFormResolvedRoute | null {
  const path = normalizeBusinessFormPath(target.formPath);
  if (!path) {
    return null;
  }
  try {
    const resolved = router.resolve(path);
    const targetRoute = resolved.matched.at(-1);
    const hasForeignDomain = resolved.matched.some(
      (route) => route.meta.domain && route.meta.domain !== MENU_DOMAINS.biz,
    );
    if (
      !targetRoute ||
      targetRoute.redirect ||
      hasForeignDomain ||
      resolved.name === 'FallbackNotFound' ||
      targetRoute.meta.domain !== MENU_DOMAINS.biz
    ) {
      return null;
    }
    return resolved;
  } catch {
    return null;
  }
}

export async function openBusinessForm(
  router: BusinessFormRouter,
  target: BusinessFormTarget,
): Promise<boolean> {
  const definitionId = target.definitionId?.trim();
  const businessId = target.businessId?.trim();
  if (!definitionId && !businessId) {
    return false;
  }
  const route = resolveBusinessFormRoute(router, target);
  if (!route) {
    return false;
  }
  const query: Record<string, string> = {
    ...(definitionId ? { definitionId } : {}),
    ...(businessId ? { businessId } : {}),
    ...(target.flowCode ? { flowCode: target.flowCode } : {}),
    ...(target.from ? { from: target.from } : {}),
  };
  try {
    await router.push({ path: route.path, query });
    return true;
  } catch {
    return false;
  }
}
