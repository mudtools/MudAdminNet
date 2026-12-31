import type { ID } from '@mud/contracts';

/** 列表项最小契约（与布局的 NotificationItem 结构兼容） */
export interface MergeableNotification {
  id: ID;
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
 * 后端 `messageId` 为雪花 long，SSE 帧与消息盒均以字符串传输；
 * 这里仍统一 `String()` 归一，兼容本地生成的 ID 与历史数字载荷。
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

  const timestamp = (value: string) => {
    const parsed = new Date(value).getTime();
    return Number.isNaN(parsed) ? 0 : parsed;
  };
  return merged.toSorted((a, b) => timestamp(b.date) - timestamp(a.date));
}
