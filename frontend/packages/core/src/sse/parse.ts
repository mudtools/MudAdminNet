import type { DictChangedMessage, SSEMessage } from '@mud/contracts/sse';

/**
 * 一条已解析完成的 SSE 事件帧。
 * `event` 缺省为 `message`（服务端控制帧使用 `kicked` / `revoked`）。
 */
export interface SseEvent {
  /** `id:` 字段（业务消息的 messageId，用于去重；注释帧没有） */
  id?: string;
  /** `event:` 字段，缺省 `message` */
  event: string;
  /** `data:` 字段（多行 data 以 \n 连接） */
  data: string;
}

/**
 * 增量解析 SSE 帧：把缓冲区中"已成帧"的部分解析为事件，返回尚未收完的尾部。
 *
 * 语义要点（WHATWG Event Stream）：
 * - 帧分隔符为 `\n\n`（兼容 CRLF）；
 * - 以 `:` 开头的行是注释（服务端的 connected/heartbeat 走注释帧，无事件产生）；
 * - 没有 `data:` 行的块不构成事件（只有 `id:` 的块按规范也不派发）。
 */
export function parseSseFrames(buffer: string): {
  events: SseEvent[];
  rest: string;
} {
  const normalized = buffer.replaceAll('\r\n', '\n');
  const blocks = normalized.split('\n\n');
  // 最后一段可能尚未收完，留到下一次拼接
  const rest = blocks.pop() ?? '';
  const events: SseEvent[] = [];

  for (const block of blocks) {
    const event = parseBlock(block);
    if (event) {
      events.push(event);
    }
  }

  return { events, rest };
}

function parseBlock(block: string): null | SseEvent {
  if (!block.trim() || block.startsWith(':')) {
    return null;
  }

  let eventName = 'message';
  let id: string | undefined;
  const dataLines: string[] = [];

  for (const line of block.split('\n')) {
    if (!line || line.startsWith(':')) {
      continue;
    }

    const separator = line.indexOf(':');
    const field = separator === -1 ? line : line.slice(0, separator);
    let value = separator === -1 ? '' : line.slice(separator + 1);
    // 规范：字段值可带一个前导空格
    if (value.startsWith(' ')) {
      value = value.slice(1);
    }

    if (field === 'event') {
      eventName = value;
    } else if (field === 'data') {
      dataLines.push(value);
    } else if (field === 'id') {
      id = value;
    }
  }

  return dataLines.length > 0
    ? { event: eventName, data: dataLines.join('\n'), id }
    : null;
}

/**
 * 解析控制帧负载（`event: kicked|revoked` 的 `data`）：取 `reason` 字段。
 * 非 JSON 或缺字段返回 undefined（不抛异常，调用方按缺省语义处理）。
 */
export function parseCloseReason(raw?: null | string): string | undefined {
  const text = raw?.trim();
  if (!text || !text.startsWith('{')) {
    return undefined;
  }

  try {
    const value = JSON.parse(text) as { reason?: unknown };
    return typeof value?.reason === 'string' ? value.reason : undefined;
  } catch {
    return undefined;
  }
}

/**
 * 解析字典变更帧负载（`event: dict-changed`）：仅接受含字符串数组的对象，
 * 非法帧返回 null 而不是抛异常。`version` 保留原始字符串，由调用方决定如何比较。
 */
export function parseDictChangedMessage(
  raw?: null | string,
): DictChangedMessage | null {
  const text = raw?.trim();
  if (!text || !text.startsWith('{')) {
    return null;
  }

  try {
    const value = JSON.parse(text) as { types?: unknown; version?: unknown };
    if (!Array.isArray(value?.types)) {
      return null;
    }

    return {
      types: value.types.filter(
        (item): item is string => typeof item === 'string',
      ),
      version: typeof value.version === 'string' ? value.version : '',
    };
  } catch {
    return null;
  }
}

/** 字典版本号转换：空串或非数字一律视为缺失（undefined）。 */
export function toDictVersionNumber(raw?: null | string): number | undefined {
  if (!raw) {
    return undefined;
  }
  const parsed = Number(raw);
  return Number.isFinite(parsed) ? parsed : undefined;
}

/**
 * 解析业务消息负载：仅接受 JSON 对象且 `type` 为字符串。
 * 非 JSON（历史控制帧、服务端预留的纯文本）返回 null 而不是抛异常 —— 这是控制帧的根因防线。
 */
export function parsePushPayload(raw?: null | string): null | SSEMessage {
  const text = raw?.trim();
  if (!text || !text.startsWith('{')) {
    return null;
  }

  try {
    const value = JSON.parse(text) as SSEMessage;
    return typeof value?.type === 'string' ? value : null;
  } catch {
    return null;
  }
}
