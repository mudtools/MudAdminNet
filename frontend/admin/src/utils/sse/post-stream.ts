import type { SseEvent } from './parse';

import { parseSseFrames } from './parse';

export interface PostSseStreamOptions {
  /** 完整地址（含 baseURL，由调用方拼接） */
  url: string;
  /** 请求体（JSON 序列化） */
  body?: unknown;
  /** 额外请求头（含 Authorization） */
  headers?: Record<string, string>;
  /** 中断信号（"停止生成" / 页面卸载） */
  signal?: AbortSignal;
  /** 每收到一条完整事件回调一次 */
  onEvent: (event: SseEvent) => void;
  /** 测试注入：替代全局 fetch */
  fetchImpl?: typeof fetch;
}

/** 从 `R` 错误体（`{ code, msg }`）取提示语；非 JSON 返回 null */
function readBusinessMessage(raw: string): null | string {
  const text = raw?.trim();
  if (!text || !text.startsWith('{')) {
    return null;
  }

  try {
    const value = JSON.parse(text) as { message?: string; msg?: string };
    return value?.msg ?? value?.message ?? null;
  } catch {
    return null;
  }
}

/**
 * POST 流式 SSE 客户端（AI 对话用）：
 * - 只负责"一次请求读到流结束"，**不重连、不重放 body**（对话请求非幂等，自动重连会重复扣费/重复回答）；
 * - 复用 `parseSseFrames` 的增量分帧，跨 chunk 半帧由内部缓冲；
 * - 后端业务异常（限流、AI 未启用）返回 HTTP 200 + `R` 错误体且 content-type 非 event-stream，
 *   这里统一抛错，调用方展示 `message` 即可；
 * - 中止由调用方的 AbortSignal 控制，`AbortError` 原样抛出。
 */
export async function postSseStream(
  options: PostSseStreamOptions,
): Promise<void> {
  const { url, body, headers = {}, signal, onEvent } = options;
  const doFetch = options.fetchImpl ?? globalThis.fetch;

  const response = await doFetch(url, {
    method: 'POST',
    cache: 'no-store',
    headers: {
      Accept: 'text/event-stream',
      'Content-Type': 'application/json',
      ...headers,
    },
    body: body === undefined ? undefined : JSON.stringify(body),
    signal,
  });

  if (!response.ok) {
    const raw = await response.text().catch(() => '');
    throw new Error(
      readBusinessMessage(raw) ?? `请求失败：HTTP ${response.status}`,
    );
  }

  if (!response.body) {
    throw new Error('当前浏览器不支持流式响应');
  }

  const contentType = response.headers?.get?.('content-type') ?? '';
  if (contentType && !contentType.includes('text/event-stream')) {
    const raw = await response.text().catch(() => '');
    throw new Error(readBusinessMessage(raw) ?? '服务端未返回事件流');
  }

  const reader = response.body.getReader();
  const decoder = new TextDecoder();
  let buffer = '';

  try {
    for (;;) {
      const { done, value } = await reader.read();
      if (done) {
        return;
      }
      if (!value) {
        continue;
      }

      buffer += decoder.decode(value, { stream: true });
      const { events, rest } = parseSseFrames(buffer);
      buffer = rest;
      for (const event of events) {
        onEvent(event);
      }
    }
  } finally {
    try {
      reader.releaseLock();
    } catch {
      // 流已 cancel：忽略
    }
  }
}
