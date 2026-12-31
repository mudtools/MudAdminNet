import type { SetAiTurnFeedbackRequest } from '@mud/contracts/ai';

import type { Ref } from 'vue';

import type { AiChatBubble } from './chat.js';
import type { AiApi } from './client.js';

import { getCurrentScope, onScopeDispose, ref } from 'vue';

import { normalizeFeedbackPayload } from './feedback-format.js';

export type { AiTokenSummary } from './feedback-format.js';
export {
  buildCitationCopyText,
  formatDuration,
  formatFullTime,
  formatRelativeTime,
  formatTokenCount,
  formatTokenSummary,
  normalizeFeedbackPayload,
} from './feedback-format.js';

export interface AiFeedbackDeps {
  api: AiApi;
  sessionId: Ref<string>;
  messages: Ref<AiChatBubble[]>;
}

export interface AiFeedbackNotice {
  /** 提交成功提示（「反馈已提交」/「已取消反馈」），自动消退 */
  text: string;
}

/**
 * 回答反馈组合式函数：
 * - 只对助手消息且带 seq 的气泡生效（流式落库失败时无 seq，天然不可反馈）；
 * - 乐观更新 + 失败回滚 + 请求中防重（同一气泡）；
 * - 以服务端返回校准本地（PUT 返回最新反馈，DELETE 返回 null）。
 */
export function useAiFeedback(deps: AiFeedbackDeps) {
  const { api } = deps;
  /**
   * 正在提交反馈的消息 id 集合：同一气泡防重，不同气泡互不阻塞。
   * （单一 id 会让并发提交互相覆盖，导致先发的请求失去防重保护。）
   */
  const pendingIds = ref<Set<string>>(new Set());
  const error = ref('');
  const notice = ref<AiFeedbackNotice | null>(null);
  let noticeTimer: ReturnType<typeof setTimeout> | undefined;

  function showNotice(text: string) {
    notice.value = { text };
    if (noticeTimer !== undefined) {
      clearTimeout(noticeTimer);
    }
    noticeTimer = setTimeout(() => {
      notice.value = null;
      noticeTimer = undefined;
    }, 1500);
  }

  function targetOf(messageId: string): AiChatBubble | undefined {
    return deps.messages.value.find((item) => item.id === messageId);
  }

  /** 可反馈前提：助手消息且服务端已下发 seq（落库成功）。 */
  function canFeedback(
    message: AiChatBubble | undefined,
  ): message is AiChatBubble & { seq: number } {
    return !!message && message.role === 'assistant' && !!message.seq;
  }

  async function setFeedback(
    messageId: string,
    payload: SetAiTurnFeedbackRequest,
  ): Promise<boolean> {
    const message = targetOf(messageId);
    if (!canFeedback(message) || pendingIds.value.has(messageId)) {
      return false;
    }
    const sessionId = deps.sessionId.value;
    if (!sessionId) {
      return false;
    }
    // canFeedback 已保证 seq 存在（类型谓词收窄为 number）
    const seq = message.seq;

    const normalized = normalizeFeedbackPayload(payload);
    const previous = message.feedback;
    pendingIds.value = new Set(pendingIds.value).add(messageId);
    error.value = '';
    message.feedback = {
      rating: normalized.rating,
      reasonTags: [...(normalized.reasonTags ?? [])],
      comment: normalized.comment ?? null,
      updateTime: new Date().toISOString(),
    };

    try {
      const result = await api.setTurnFeedback(sessionId, seq, normalized);
      message.feedback = result
        ? { ...result, reasonTags: [...result.reasonTags] }
        : null;
      showNotice('反馈已提交');
      return true;
    } catch (caught) {
      // 回滚到操作前状态，允许用户重试
      message.feedback = previous;
      error.value =
        caught instanceof Error ? caught.message : '反馈提交失败，请重试';
      return false;
    } finally {
      const next = new Set(pendingIds.value);
      next.delete(messageId);
      pendingIds.value = next;
    }
  }

  async function clearFeedback(messageId: string): Promise<boolean> {
    const message = targetOf(messageId);
    if (!canFeedback(message) || pendingIds.value.has(messageId)) {
      return false;
    }
    const sessionId = deps.sessionId.value;
    if (!sessionId) {
      return false;
    }
    // canFeedback 已保证 seq 存在（类型谓词收窄为 number）
    const seq = message.seq;

    const previous = message.feedback;
    pendingIds.value = new Set(pendingIds.value).add(messageId);
    error.value = '';
    message.feedback = null;

    try {
      const result = await api.clearTurnFeedback(sessionId, seq);
      message.feedback = result
        ? { ...result, reasonTags: [...result.reasonTags] }
        : null;
      showNotice('已取消反馈');
      return true;
    } catch (caught) {
      message.feedback = previous;
      error.value =
        caught instanceof Error ? caught.message : '反馈提交失败，请重试';
      return false;
    } finally {
      const next = new Set(pendingIds.value);
      next.delete(messageId);
      pendingIds.value = next;
    }
  }

  function isPending(messageId: string): boolean {
    return pendingIds.value.has(messageId);
  }

  function clearError() {
    error.value = '';
  }

  /** 手动关闭成功提示（状态条「×」）：同时撤销自动消退计时，避免随后又弹回。 */
  function clearNotice() {
    if (noticeTimer !== undefined) {
      clearTimeout(noticeTimer);
      noticeTimer = undefined;
    }
    notice.value = null;
  }

  if (getCurrentScope()) {
    onScopeDispose(clearNotice);
  }

  return {
    pendingIds,
    error,
    notice,
    setFeedback,
    clearFeedback,
    isPending,
    clearError,
    clearNotice,
  };
}
