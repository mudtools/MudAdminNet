import dayjs from 'dayjs';

/** 列表项最小契约（与布局的 NotificationItem 结构兼容） */
export interface MergeableNotification {
  id: number | string;
  date: string;
}

let localSequence = 0;

/**
 * 生成本地通知 ID：未落库消息（LLM 流式回复等）没有 `messageId`，
 * 若直接用 `undefined` 参与去重，第二条起会被当成重复项丢弃。
 */
export function createLocalNotificationId(): string {
  localSequence += 1;
  return `sse-local-${Date.now().toString(36)}-${localSequence}`;
}

/**
 * 按 `id` 去重合并并按时间倒序排列。
 * 后端 `messageId` 为 long：SSE 帧内是数字、消息盒子里是字符串，统一按字符串比较。
 */
export function mergeNotificationItems<T extends MergeableNotification>(
  current: T[],
  incoming: T[],
): T[] {
  if (incoming.length === 0) {
    return current;
  }

  const merged = [...current];
  const known = new Set(merged.map((item) => String(item.id)));
  for (const item of incoming) {
    const id = String(item.id);
    if (known.has(id)) {
      continue;
    }
    known.add(id);
    merged.push(item);
  }

  return merged.toSorted(
    (a, b) => dayjs(b.date).valueOf() - dayjs(a.date).valueOf(),
  );
}
