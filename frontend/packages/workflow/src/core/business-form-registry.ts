import { normalizeBusinessFormPath } from './business-form.js';

/**
 * 业务表单注册表：按规范化后的业务路由路径查找渲染组件。
 * 注册与查找统一走 normalizeBusinessFormPath，避免两端各自写键导致漂移。
 */
export interface BusinessFormRegistry<TEntry> {
  /** 未注册或路径不安全时返回 undefined。 */
  get(formPath: string): TEntry | undefined;
  has(formPath: string): boolean;
  /** 已注册的规范化路径，顺序与注册时一致。 */
  keys(): string[];
}

/**
 * 创建业务表单注册表。
 * 注册键在创建时归一化：不安全路径与重复键直接抛错，避免静默覆盖。
 */
export function createBusinessFormRegistry<TEntry>(
  entries: Record<string, TEntry>,
): BusinessFormRegistry<TEntry> {
  const registry = new Map<string, TEntry>();

  for (const [rawPath, entry] of Object.entries(entries)) {
    const path = normalizeBusinessFormPath(rawPath);
    if (!path) {
      throw new Error(`业务表单注册路径不合法：${rawPath}`);
    }
    if (registry.has(path)) {
      throw new Error(`业务表单注册路径重复：${path}`);
    }
    registry.set(path, entry);
  }

  return {
    get(formPath) {
      const path = normalizeBusinessFormPath(formPath);
      return path ? registry.get(path) : undefined;
    },
    has(formPath) {
      const path = normalizeBusinessFormPath(formPath);
      return path ? registry.has(path) : false;
    },
    keys() {
      return [...registry.keys()];
    },
  };
}
