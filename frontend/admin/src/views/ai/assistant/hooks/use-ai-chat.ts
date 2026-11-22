import type { AiChatStreamChunk } from '@/api/ai/chat/model';

import { computed, ref } from 'vue';

import { deleteAiSession, saveAiPreference } from '@/api/ai/chat';
import { handleUnauthorizedLogout } from '@/api/helper';
import { UNAUTHORIZED_CODE } from '@/constants';
import { useAppConfig } from '@/hooks/use-app-config';
import { useAccessStore } from '@/stores';
import { postSseStream, SseStreamError } from '@/utils/sse/post-stream';

import { buildChatRequest } from '../model/chat-request';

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

/** 中止（用户点"停止生成"）不是错误，保留已生成内容即可 */
function isAbort(error: unknown) {
  return error instanceof DOMException && error.name === 'AbortError';
}

/**
 * AI 对话组合式函数（docs v2.0 §5.9 + ai-config-remediation-plan §6.3）：
 * - 流式走 POST + fetch，不复用推送 SSE（推送会自动重连，对话不能重放请求）；
 * - `stop()` 中止底层请求并保留已生成内容；
 * - `clear()` 同时删除服务端会话快照，保证上下文真正丢失；
 * - `switchModel()` 切换模型即清空本地上下文与服务端会话（跨模型复用历史会上下文超限/工具调用失败）；
 * - 登录失效交回全局 401 处理（不单独提示）。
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
  const modelKey = ref<string>('');
  const error = ref<string>('');
  /** 本轮实际发生降级时的原模型标识（空 = 未降级），用于顶部提示 */
  const degradedFrom = ref<string>('');
  /** 本轮实际服务的模型标识（流式首帧回传；未降级时与所选一致） */
  const activeModelKey = ref<string>('');
  let controller: AbortController | null = null;

  const canSend = computed(() => !streaming.value);

  function lastUserContent() {
    return [...messages.value].reverse().find((item) => item.role === 'user')
      ?.content;
  }

  function buildRequest() {
    return buildChatRequest(messages.value, sessionId.value, modelKey.value);
  }

  /**
   * 执行一轮对话；返回 false 表示"没有任何产出就失败了"（限流 / AI 未启用），
   * 页面据此把用户输入放回输入框（docs v2.0 §4.3：限流时保留已输入内容）。
   */
  async function run(text: string, appendUser: boolean): Promise<boolean> {
    if (streaming.value) {
      return true;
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
    degradedFrom.value = '';
    activeModelKey.value = modelKey.value;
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
            if (chunk.degradedFrom) {
              degradedFrom.value = chunk.degradedFrom;
            }
            if (chunk.modelKey) {
              activeModelKey.value = chunk.modelKey;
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
      if (isAbort(caught)) {
        // 用户主动停止：保留已生成内容，不视为错误
      } else if (
        caught instanceof SseStreamError &&
        caught.code === UNAUTHORIZED_CODE
      ) {
        // 登录失效：交回全局 401 处理（登出 + 提示），页面不再重复提示
        try {
          handleUnauthorizedLogout();
        } catch {
          // 全局登出已处理提示与跳转
        }
      } else {
        const message =
          caught instanceof Error ? caught.message : 'AI 服务暂不可用';
        assistant.error = message;
        error.value = message;
      }
    } finally {
      streaming.value = false;
      controller = null;
      if (!assistant.content) {
        // 没有产出：清掉占位气泡，避免空白消息残留
        messages.value = messages.value.filter(
          (item) => item.id !== assistant.id,
        );
        // 首字未产出就失败（限流 / AI 未启用）：连同本轮用户消息一起回滚，
        // 由页面把输入放回输入框（否则重发时同一句问题会出现在历史里两次）
        if (assistant.error && appendUser) {
          const last = [...messages.value]
            .reverse()
            .find((item) => item.role === 'user');
          if (last) {
            messages.value = messages.value.filter(
              (item) => item.id !== last.id,
            );
          }
        }
      }
    }

    // 无任何增量就失败（限流 / AI 未启用 / 登录失效）：调用方应把输入还原
    return assistant.content.length > 0 || !assistant.error;
  }

  /** 发送新消息；返回 false 表示首字未产出即失败（输入内容需要还原） */
  async function send(text: string) {
    const content = text.trim();
    if (!content || streaming.value) {
      return true;
    }
    return await run(content, true);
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

  /** 设置当前模型（引导态初始化默认模型用，不清会话） */
  function setModel(key: string) {
    modelKey.value = key;
  }

  /** 切换模型：先清空本地上下文与服务端快照，再换模型（避免跨模型复用历史），并记住用户偏好 */
  async function switchModel(key: string) {
    if (!key || key === modelKey.value) {
      return;
    }
    await clear();
    modelKey.value = key;
    try {
      // 偏好只是"下次进入时的初始选中项"：保存失败不影响本次使用，也不打断对话
      await saveAiPreference(key);
    } catch {
      // 静默：后端不可用/权限不足时由对话本身报错
    }
  }

  return {
    messages,
    streaming,
    sessionId,
    modelKey,
    error,
    degradedFrom,
    activeModelKey,
    canSend,
    send,
    stop,
    clear,
    setModel,
    switchModel,
    regenerate,
  };
}
