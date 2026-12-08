/** 降级判定：只认“明确拒绝”的 401/403，网络与 5xx 不算权限问题。 */
export function defaultShouldDegrade(error: unknown): boolean {
  const status =
    (error as { status?: number })?.status ??
    (error as { response?: { status?: number } })?.response?.status ??
    (error as { code?: number })?.code;
  return status === 401 || status === 403;
}

export function messageOf(error: unknown): string {
  if (error instanceof Error) {
    return error.message;
  }
  if (typeof error === 'string') {
    return error;
  }
  return '';
}

/** 去重 + 转字符串 + 丢空值，保持首次出现顺序。 */
export function uniqueKeys(
  keys: readonly (null | string | undefined)[],
): string[] {
  const result: string[] = [];
  const seen = new Set<string>();
  for (const raw of keys) {
    const key = String(raw ?? '');
    if (!key || seen.has(key)) {
      continue;
    }
    seen.add(key);
    result.push(key);
  }
  return result;
}

export function chunk<T>(list: readonly T[], size: number): T[][] {
  if (size <= 0 || list.length <= size) {
    return list.length > 0 ? [[...list]] : [];
  }
  const result: T[][] = [];
  for (let index = 0; index < list.length; index += size) {
    result.push(list.slice(index, index + size));
  }
  return result;
}

/**
 * 带并发上限的任务队列。
 *
 * 这里不复用 `chunk` 串行：串行会让 250 个 key 变成 3 次串行往返，
 * 而全并发又可能触发服务端限流，4 是经验值。
 */
export function createSemaphore(limit: number) {
  let running = 0;
  const queue: (() => void)[] = [];
  return {
    async run<T>(task: () => Promise<T>): Promise<T> {
      if (running >= limit) {
        await new Promise<void>((resolve) => queue.push(resolve));
      }
      running += 1;
      try {
        return await task();
      } finally {
        running -= 1;
        queue.shift()?.();
      }
    },
  };
}
