import type { AiChatStreamChunk } from '@/api/ai/chat/model';

import { computed, ref } from 'vue';

import { deleteAiSession } from '@/api/ai/chat';
import { useAppConfig } from '@/hooks/use-app-config';
import { useAccessStore } from '@/stores';
import { postSseStream } from '@/utils/sse/post-stream';

/** 页面级消息（不回写 store：会话随页面生命周期销毁） */
export interface AiChatBubble {
  id: string;
  role: 'assistant' | 'user';
  content: string;
  /** 失败原因（保留已生成内容，允许重试） */
  error?: string;
}

let fallbackId = 0;
function nextId() {
  fallbackId += 1;
  return `ai-${Date.now()}-${fallbackId}`;
}

/**
 * AI 对话组合式函数（docs v2.0 §5.9）：
 * - 流式走 POST + fetch，不复用推送 SSE（推送会自动重连，对话不能重放请求）；
 * - `stop()` 中止底层请求并保留已生成内容；
 * - `clear()` 同时删除服务端会话快照，保证上下文真正丢失。
 */
export function useAiChat() {
  const { apiURL, clientId } = useAppConfig(
    import.meta.env,
    import.meta.env.PROD,
  );
  const accessStore = useAccessStore();

  const messages = ref<AiChatBubble[]>([]);
  const streaming = ref(false);
  const sessionId = ref<string>('');
  const error = ref<string>('');
  let controller: AbortController | null = null;

  const canSend = computed(() => !streaming.value);

  function lastUserContent() {
    return [...messages.value].reverse().find((item) => item.role === 'user')
      ?.content;
  }

  function buildRequest() {
    // 入站历史已包含最新用户消息；失败/空助手消息不下发（后端也会按 MaxMessages 截断）
    return {
      sessionId: sessionId.value || null,
      messages: messages.value
        .filter((item) => (item.role === 'user' || !item.error) && item.content)
        .map((item) => ({ role: item.role, content: item.content })),
    };
  }

  async function run(text: string, appendUser: boolean) {
    if (streaming.value) {
      return;
    }

    if (appendUser) {
      messages.value.push({ id: nextId(), role: 'user', content: text });
    }
    const body = buildRequest();

    const assistant: AiChatBubble = {
      id: nextId(),
      role: 'assistant',
      content: '',
    };
    messages.value.push(assistant);
    streaming.value = true;
    error.value = '';
    controller = new AbortController();

    try {
      await postSseStream({
        url: `${apiURL}/ai/chat/stream`,
        body,
        headers: {
          Authorization: `Bearer ${accessStore.accessToken ?? ''}`,
          ClientID: clientId ?? '',
        },
        signal: controller.signal,
        onEvent: (event) => {
          if (event.event === 'message') {
            const chunk = JSON.parse(event.data) as AiChatStreamChunk;
            if (chunk.sessionId) {
              sessionId.value = chunk.sessionId;
            }
            assistant.content += chunk.delta ?? '';
          } else if (event.event === 'error') {
            const payload = JSON.parse(event.data) as { message?: string };
            assistant.error = payload.message ?? '生成失败';
            error.value = assistant.error;
          }
        },
      });
    } catch (caught) {
      if (caught instanceof DOMException && caught.name === 'AbortError') {
        // 用户主动停止：保留已生成内容，不视为错误
      } else {
        const message =
          caught instanceof Error ? caught.message : 'AI 服务暂不可用';
        assistant.error = message;
        error.value = message;
      }
    } finally {
      streaming.value = false;
      controller = null;
      // 空回复且无错误（极少见）：清掉占位气泡，避免空白消息残留
      if (!assistant.content && !assistant.error) {
        messages.value = messages.value.filter(
          (item) => item.id !== assistant.id,
        );
      }
    }
  }

  /** 发送新消息 */
  async function send(text: string) {
    const content = text.trim();
    if (!content || streaming.value) {
      return;
    }
    await run(content, true);
  }

  /** 重新生成最后一条用户消息 */
  async function regenerate() {
    const content = lastUserContent();
    if (!content || streaming.value) {
      return;
    }
    // 去掉末尾助手消息（含失败的），复用原用户消息（不重复追加）
    while (
      messages.value.length > 0 &&
      messages.value.at(-1)?.role === 'assistant'
    ) {
      messages.value.pop();
    }
    await run(content, false);
  }

  /** 中止生成 */
  function stop() {
    controller?.abort();
  }

  /** 清空页面上下文并删除服务端会话快照 */
  async function clear() {
    const id = sessionId.value;
    messages.value = [];
    error.value = '';
    sessionId.value = '';
    if (id) {
      try {
        await deleteAiSession(id);
      } catch {
        // 会话可能已过期：清理失败不影响前端重开
      }
    }
  }

  return {
    messages,
    streaming,
    sessionId,
    error,
    canSend,
    send,
    stop,
    clear,
    regenerate,
  };
}
