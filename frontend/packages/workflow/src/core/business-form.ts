import { MENU_DOMAINS } from '@mud/foundation';

const LINK_ORIGIN = 'https://biz.invalid';
const MAX_DECODE_ROUNDS = 10;
const UNSAFE_PERCENT_ENCODING = /%(?:2f|5c|00|0a|0d|23|3f)/i;
const ABSOLUTE_URL_SCHEME = /^[A-Za-z][A-Za-z\d+.-]*:/;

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
    const code = character.codePointAt(0) ?? 0;
    return code <= 0x1f || (code >= 0x7f && code <= 0x9f);
  });
}

function hasUnsafePathStructure(value: string): boolean {
  if (
    !value ||
    value.trim() !== value ||
    !value.startsWith('/') ||
    value.startsWith('//') ||
    value.includes('\\') ||
    value.includes('#') ||
    /\s/.test(value) ||
    hasControlCharacters(value) ||
    UNSAFE_PERCENT_ENCODING.test(value) ||
    ABSOLUTE_URL_SCHEME.test(value)
  ) {
    return true;
  }
  try {
    const url = new URL(value, LINK_ORIGIN);
    return url.origin !== LINK_ORIGIN || url.pathname !== value.split('?')[0];
  } catch {
    return true;
  }
}

/**
 * 规范化内部路由；不接受外链、片段、空白、编码绕过或浏览器专有路径写法。
 * 任务页既有裸相对路径统一补根斜杠；每轮解码后立即复核路径结构。
 */
export function normalizeBusinessFormPath(value: string): null | string {
  if (!value || ABSOLUTE_URL_SCHEME.test(value)) {
    return null;
  }
  let current = value.startsWith('/') ? value : `/${value}`;
  for (let round = 0; round <= MAX_DECODE_ROUNDS; round += 1) {
    if (hasUnsafePathStructure(current)) {
      return null;
    }
    let decoded: string;
    try {
      decoded = decodeURIComponent(current);
    } catch {
      return null;
    }
    if (decoded === current) {
      return current;
    }
    if (round === MAX_DECODE_ROUNDS) {
      return null;
    }
    current = decoded;
  }
  return null;
}

/**
 * 路由 meta.domain 是 Biz 域判定真源：叶子必须为 Biz，父路由不得声明外域。
 * 同时拒绝重定向与 404，避免校验通过后仍离开业务域。
 */
export function resolveBusinessFormRoute<
  TResolved extends BusinessFormResolvedRoute,
>(
  router: { resolve(path: string): TResolved },
  target: BusinessFormTarget,
): null | TResolved {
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
