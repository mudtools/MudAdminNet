import type { SelectorItem, SelectorSource } from './types.js';

import { cacheItems, readCachedItem } from './cache.js';
import {
  chunk,
  createSemaphore,
  defaultShouldDegrade,
  uniqueKeys,
} from './shared.js';

const DEFAULT_BATCH_SIZE = 100;
const DEFAULT_CONCURRENCY = 4;

/** 按 key 记录进行中的水合任务，保证同一 key 并发只发一次请求。 */
interface HydrateBatchOutcome {
  error?: unknown;
  rows: readonly SelectorItem[];
}

/** 按 key 记录进行中的水合任务，保证同一 key 并发只发一次请求。 */
const inflightBySource = new Map<
  string,
  Map<string, Promise<HydrateBatchOutcome>>
>();

function inflightOf(sourceId: string) {
  let map = inflightBySource.get(sourceId);
  if (!map) {
    map = new Map();
    inflightBySource.set(sourceId, map);
  }
  return map;
}

export interface HydrateOptions {
  /** 单次请求的 key 上限，默认 100 */
  batchSize?: number;
  /** 并发请求上限，默认 4 */
  concurrency?: number;
  /** 命中权限类错误时回调（调用方据此把整个数据源降级） */
  onDegrade?: () => void;
  shouldDegrade?: (error: unknown) => boolean;
}

export interface HydrateResult {
  /** 是否触发了降级 */
  degraded: boolean;
  /** 补齐成功的对象（已写入会话缓存） */
  items: SelectorItem[];
  /** 补齐失败或数据源不支持解析的 key */
  missing: string[];
}

/**
 * 按 key 补齐对象：缓存优先、按 key 去重、分批 + 并发上限。
 *
 * 弹窗（已选面板）与字段（只读回显）共用这一份实现，避免各写一套缓存与批次策略。
 */
export async function hydrateSelectorItems(
  source: SelectorSource,
  keys: readonly (null | string | undefined)[],
  options: HydrateOptions = {},
): Promise<HydrateResult> {
  const wanted = uniqueKeys(keys);
  if (wanted.length === 0) {
    return { degraded: false, items: [], missing: [] };
  }
  if (source.capabilities?.resolve === false) {
    return { degraded: false, items: [], missing: wanted };
  }

  const batchSize = Math.max(1, options.batchSize ?? DEFAULT_BATCH_SIZE);
  const concurrency = Math.max(1, options.concurrency ?? DEFAULT_CONCURRENCY);
  const shouldDegrade = options.shouldDegrade ?? defaultShouldDegrade;
  const limiter = createSemaphore(concurrency);
  const inflight = inflightOf(source.id);

  const items: SelectorItem[] = [];
  const waiters: Promise<HydrateBatchOutcome>[] = [];
  const toFetch: string[] = [];
  for (const key of wanted) {
    const cached = readCachedItem(source.id, key);
    if (cached) {
      items.push(cached);
      continue;
    }
    const pending = inflight.get(key);
    if (pending) {
      waiters.push(pending);
    } else {
      toFetch.push(key);
    }
  }

  for (const batch of chunk(toFetch, batchSize)) {
    const promise = limiter.run(async (): Promise<HydrateBatchOutcome> => {
      try {
        const rows = await source.resolve(batch);
        // 不覆盖并发写入的缓存（列表页返回的信息比回显接口更全）
        cacheItems(
          source.id,
          rows.filter((row) => !readCachedItem(source.id, row.key)),
        );
        return { rows };
      } catch (caught) {
        return { error: caught, rows: [] };
      } finally {
        for (const key of batch) {
          inflight.delete(key);
        }
      }
    });
    for (const key of batch) {
      inflight.set(key, promise);
    }
    waiters.push(promise);
  }

  let degraded = false;
  // 共享批次可能由其它调用方发起，降级判定必须按当前调用方自己的口径执行
  for (const outcome of await Promise.all(waiters)) {
    if (outcome.error !== undefined) {
      if (shouldDegrade(outcome.error)) {
        degraded = true;
        options.onDegrade?.();
      }
      continue;
    }
    items.push(...outcome.rows);
  }

  // 以缓存为准判断最终缺口：并发共享的 Promise 可能已在别的调用里落缓存
  const missing: string[] = [];
  for (const key of wanted) {
    const cached = readCachedItem(source.id, key);
    if (cached) {
      if (!items.some((item) => item.key === key)) {
        items.push(cached);
      }
      continue;
    }
    missing.push(key);
  }

  return { degraded, items, missing };
}
