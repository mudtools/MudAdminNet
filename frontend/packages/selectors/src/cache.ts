import type { SelectorItem } from './types.js';

/**
 * 会话级 item 缓存。
 *
 * 唯一一份缓存：查询结果、水合结果、已选项都往这里写，
 * 避免“列表有名字、已选面板却只有 ID”这类分裂状态。
 * 作用域按 `source.id`，同一实体的多个选择器实例共享，接口只被真正需要时访问。
 */
const caches = new Map<string, Map<string, SelectorItem>>();

function cacheOf(sourceId: string) {
  let cache = caches.get(sourceId);
  if (!cache) {
    cache = new Map();
    caches.set(sourceId, cache);
  }
  return cache;
}

export function readCachedItem(
  sourceId: string,
  key: string,
): SelectorItem | undefined {
  return cacheOf(sourceId).get(key);
}

export function cacheItems(sourceId: string, items: readonly SelectorItem[]) {
  const cache = cacheOf(sourceId);
  for (const item of items) {
    if (!item?.key) {
      continue;
    }
    cache.set(item.key, item);
  }
}

/** 清空某个数据源的缓存；账号切换或数据权限变化时调用。 */
export function clearSelectorCache(sourceId?: string) {
  if (sourceId) {
    caches.delete(sourceId);
    return;
  }
  caches.clear();
}
